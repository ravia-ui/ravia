using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;

namespace Ravia.Gpu;

/// <summary>Callback building a single offscreen frame directly into <see cref="FrameBuilder"/>.</summary>
public delegate void OffscreenFrameBuilder(ref FrameBuilder builder);

/// <summary>
/// High-resolution app-level offscreen GPU renderer (e.g., 300 DPI print/photo-book export,
/// social cards, thumbnails, and server-side snapshots) with isolated <see cref="RaviaGpuContext"/>,
/// <see cref="FrameArena"/>, synchronous image/SVG staging (zero Frame-1 placeholders), and zero-LOH
/// native RGBA8 / PNG / JPEG export.
/// </summary>
public sealed unsafe class RaviaOffscreenRenderer : IDisposable
{
    private const int MaxLayoutSettlePasses = 5;

    private readonly RaviaHeadlessRenderer? _headless;
    private readonly RaviaSoftwareRenderer? _software;
    private readonly RaviaGpuContext _context;
    private readonly FrameArena _arena;
    private readonly ImageCacheManager _images;
    private readonly GpuViewportManager _viewportManager;
    private readonly ComponentHost _host;
    private readonly List<ImageHandle> _stagedHandles = new(8);
    private ThemePalette _theme;
    private byte* _readbackScratch;
    private nuint _readbackScratchBytes;
    private bool _disposed;

    private RaviaOffscreenRenderer(
        RaviaHeadlessRenderer headless,
        OffscreenRenderOptions options,
        in RaviaRendererResolution resolution)
    {
        _headless = headless;
        _software = null;
        _context = new RaviaGpuContext();
        _arena = new FrameArena();
        _images = new ImageCacheManager(_context) { SynchronousMode = true };
        _viewportManager = new GpuViewportManager(_headless);
        _host = new ComponentHost
        {
            OsTextScale = float.IsFinite(options.OsTextScale) && options.OsTextScale > 0f
                ? options.OsTextScale
                : 1f,
        };
        _host.AttachPlatformServices(_context, clipboard: null, _images);
        _host.AttachViewportManager(_viewportManager);

        DpiScale = ValidateDpi(options.DpiScale);
        _theme = options.Theme ?? ThemePalettes.Light;

        if (options.MaxImageCacheBytes > 0)
        {
            _headless.SetImageCacheBudget(options.MaxImageCacheBytes);
        }

        _images.SetTrimGpuCacheHandler(aggressive => _headless.TrimImageCache(_context, aggressive));

        GpuSelectionReport = _headless.SelectionReport;
        RaviaRendererBackendKind activeBackend = _headless.ActiveBackend != RaviaRendererBackendKind.Unknown
            ? _headless.ActiveBackend
            : RaviaRendererBackendKind.HardwareGpu;
        RaviaNativeRendererCapabilities caps = RaviaSoftwareRenderer.QueryNativeCapabilities();
        RendererInfo = new RaviaRendererInfo(
            RequestedMode: options.RendererMode,
            ActiveBackend: activeBackend,
            ActiveCapabilities: RenderCapabilities.AllGpu,
            SoftwareCompiled: caps.IsSoftwareCompiled,
            WgpuInitialized: true,
            PreferSystemSoftwareAdapter: resolution.PreferSystemSoftwareAdapter,
            IgnoredEnvironmentOverride: resolution.IgnoredEnvironmentOverride);
    }

    private RaviaOffscreenRenderer(
        RaviaSoftwareRenderer software,
        OffscreenRenderOptions options,
        in RaviaGpuSelectionReport gpuSelectionReport,
        RaviaRendererFailureStage lastFailureStage,
        in RaviaRendererResolution resolution)
    {
        _headless = null;
        _software = software;
        _context = new RaviaGpuContext();
        _arena = new FrameArena();
        _arena.SetRenderCapabilities(RenderCapabilities.None);
        _images = new ImageCacheManager(_context) { SynchronousMode = true };
        _viewportManager = new GpuViewportManager(backend: null);
        _host = new ComponentHost
        {
            OsTextScale = float.IsFinite(options.OsTextScale) && options.OsTextScale > 0f
                ? options.OsTextScale
                : 1f,
        };
        _host.AttachPlatformServices(_context, clipboard: null, _images);
        _host.AttachViewportManager(_viewportManager);

        DpiScale = ValidateDpi(options.DpiScale);
        _theme = options.Theme ?? ThemePalettes.Light;

        _images.SetTrimGpuCacheHandler(aggressive => _software.TrimImageCache(_context, aggressive));
        GpuSelectionReport = gpuSelectionReport;
        RendererInfo = _software.RendererInfo with
        {
            RequestedMode = options.RendererMode,
            PreferSystemSoftwareAdapter = resolution.PreferSystemSoftwareAdapter,
            IgnoredEnvironmentOverride = resolution.IgnoredEnvironmentOverride,
            LastFailureStage = lastFailureStage,
        };
    }

    /// <summary>
    /// Creates an isolated <see cref="RaviaOffscreenRenderer"/> sharing <paramref name="liveSurface"/>'s
    /// GPU device and queue (zero second GPU device allocation). Throws <see cref="ArgumentException"/>
    /// when <paramref name="options"/> requests <see cref="RaviaRendererMode.SoftwareOnly"/>.
    /// </summary>
    public static RaviaOffscreenRenderer CreateShared(RaviaGpuSurface liveSurface, OffscreenRenderOptions options)
    {
        ArgumentNullException.ThrowIfNull(liveSurface);
        ValidateOptions(options);
        if (options.RendererMode == RaviaRendererMode.SoftwareOnly)
        {
            throw new ArgumentException(
                "CreateShared requires a GPU-backed offscreen renderer; use CreateStandalone for SoftwareOnly mode.",
                nameof(options));
        }

        RaviaRendererResolution resolution = RaviaRendererPolicyResolver.ResolveFromEnvironment(
            options.RendererMode,
            options.ForceSystemSoftwareAdapter);
        RaviaHeadlessRenderer headless = liveSurface.CreateSharedHeadless(options.Width, options.Height);
        try
        {
            return new RaviaOffscreenRenderer(headless, options, in resolution);
        }
        catch
        {
            headless.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Creates an isolated <see cref="RaviaOffscreenRenderer"/> of <paramref name="widthPx"/> ×
    /// <paramref name="heightPx"/> physical pixels sharing <paramref name="liveSurface"/>'s GPU device and queue.
    /// </summary>
    public static RaviaOffscreenRenderer CreateShared(
        RaviaGpuSurface liveSurface,
        uint widthPx,
        uint heightPx,
        OffscreenRenderOptions? options = null) =>
        CreateShared(liveSurface, MergeDimensions(widthPx, heightPx, options));

    /// <summary>
    /// Creates a standalone <see cref="RaviaOffscreenRenderer"/> respecting <see cref="OffscreenRenderOptions.RendererMode"/>
    /// and <c>RAVIA_RENDERER</c> policy (<c>SoftwareOnly</c> bypasses <c>wgpu</c> completely; <c>HardwareOnly</c>
    /// enforces <see cref="RaviaSurfaceFlags.DisallowSystemSoftwareAdapter"/>; <c>Auto</c> probes hardware/system-software
    /// adapters and falls back cleanly to <see cref="RaviaRendererBackendKind.BuiltInCpu"/>).
    /// </summary>
    public static RaviaOffscreenRenderer CreateStandalone(OffscreenRenderOptions options)
    {
        ValidateOptions(options);
        RaviaRendererResolution resolution = RaviaRendererPolicyResolver.ResolveFromEnvironment(
            options.RendererMode,
            options.ForceSystemSoftwareAdapter);
        if (resolution.EffectiveMode == RaviaRendererMode.SoftwareOnly)
        {
            RaviaGpuSelectionReport emptyReport = default;
            return CreateStandaloneCpu(
                options,
                in resolution,
                in emptyReport,
                RaviaRendererFailureStage.None,
                priorAttempts: 0,
                isFallbackAfterGpuFailure: false);
        }

        Span<RaviaAdapterAttemptInfo> attempts = stackalloc RaviaAdapterAttemptInfo[8];
        RaviaSurfaceFlags probeFlags = resolution.EffectiveMode == RaviaRendererMode.HardwareOnly
            ? RaviaSurfaceFlags.DisallowSystemSoftwareAdapter
            : (resolution.PreferSystemSoftwareAdapter
                ? RaviaSurfaceFlags.ForceSystemSoftwareAdapter
                : RaviaSurfaceFlags.None);

        RaviaStatus gpuStatus = RaviaHeadlessRenderer.TryCreateWithReport(
            options.Width,
            options.Height,
            probeFlags,
            attempts,
            out RaviaGpuSelectionReport gpuReport,
            out RaviaHeadlessRenderer? headless);

        if (gpuStatus == RaviaStatus.Ok && headless is not null)
        {
            try
            {
                return new RaviaOffscreenRenderer(headless, options, in resolution);
            }
            catch
            {
                headless.Dispose();
                throw;
            }
        }

        int gpuAttempts = (int)Math.Max(1u, gpuReport.AttemptCount);
        RaviaRendererFailureStage gpuFailureStage = gpuReport.TerminalFailureStage != RaviaRendererFailureStage.None
            ? gpuReport.TerminalFailureStage
            : RaviaRendererFailureStage.AdapterEnumeration;

        if (resolution.EffectiveMode == RaviaRendererMode.HardwareOnly)
        {
            throw new RaviaRendererSelectionException(new RaviaRendererFailureInfo(
                RequestedMode: options.RendererMode,
                FailureStage: gpuFailureStage,
                StatusCode: (uint)gpuStatus,
                AttemptCount: gpuAttempts,
                Summary: "Hardware GPU initialization failed under HardwareOnly offscreen policy.",
                Detail: $"status={gpuStatus}, attempts={gpuAttempts}, stage={gpuFailureStage}"));
        }

        return CreateStandaloneCpu(
            options,
            in resolution,
            in gpuReport,
            gpuFailureStage,
            priorAttempts: gpuAttempts,
            isFallbackAfterGpuFailure: true);
    }

    private static RaviaOffscreenRenderer CreateStandaloneCpu(
        OffscreenRenderOptions options,
        in RaviaRendererResolution resolution,
        in RaviaGpuSelectionReport gpuReport,
        RaviaRendererFailureStage lastFailureStage,
        int priorAttempts,
        bool isFallbackAfterGpuFailure)
    {
        RaviaSoftwareRendererPolicyState policy = RaviaSoftwareRendererPolicy.Current;
        bool policyAllows = isFallbackAfterGpuFailure
            ? policy.IsHostAutomaticFallbackAllowed
            : policy.IsDirectCreationAllowed;
        if (!policyAllows)
        {
            bool compiled = RaviaSoftwareRenderer.QueryNativeCapabilities().IsSoftwareCompiled;
            RaviaRendererFailureStage policyTerminalStage = isFallbackAfterGpuFailure
                ? RaviaRendererFailureStage.AllBackendsFailed
                : RaviaRendererFailureStage.UnsupportedMode;
            string policySummary = isFallbackAfterGpuFailure
                ? "All GPU offscreen backends failed and built-in CPU fallback is disabled by managed configuration."
                : RaviaSoftwareRendererPolicy.FormatDisabledSummary(policy, forHostAutomaticFallback: false);
            string policyDetail = compiled
                ? RaviaSoftwareRendererPolicy.FormatDisabledDetail(policy, forHostAutomaticFallback: isFallbackAfterGpuFailure)
                : "Built-in CPU software renderer is not compiled into this build (IsSoftwareCompiled == false).";
            throw new RaviaRendererSelectionException(new RaviaRendererFailureInfo(
                RequestedMode: options.RendererMode,
                FailureStage: policyTerminalStage,
                StatusCode: (uint)RaviaStatus.Unsupported,
                AttemptCount: priorAttempts + 1,
                Summary: policySummary,
                Detail: $"{policyDetail} (softwareCompiled={compiled}, width={options.Width}, height={options.Height})"));
        }

        ulong cpuImageCacheBytes = ResolveCpuImageCacheBytes(options.MaxImageCacheBytes);
        var swOpts = new RaviaSoftwareRendererOptions
        {
            Width = options.Width,
            Height = options.Height,
            PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
            Flags = 0,
            MaxImageCacheBytes = cpuImageCacheBytes,
        };
        RaviaStatus swStatus = RaviaSoftwareRenderer.TryCreate(in swOpts, out RaviaSoftwareRenderer? software);
        if (swStatus != RaviaStatus.Ok || software is null)
        {
            RaviaRendererFailureStage terminalStage = isFallbackAfterGpuFailure
                ? RaviaRendererFailureStage.AllBackendsFailed
                : (swStatus == RaviaStatus.Unsupported
                    ? RaviaRendererFailureStage.UnsupportedMode
                    : RaviaRendererFailureStage.SoftwareInit);
            throw new RaviaRendererSelectionException(new RaviaRendererFailureInfo(
                RequestedMode: options.RendererMode,
                FailureStage: terminalStage,
                StatusCode: (uint)swStatus,
                AttemptCount: priorAttempts + 1,
                Summary: isFallbackAfterGpuFailure
                    ? "All GPU and built-in CPU offscreen renderer backends failed."
                    : "Built-in CPU offscreen renderer initialization failed.",
                Detail: $"softwareStatus={swStatus}, width={options.Width}, height={options.Height}"));
        }

        try
        {
            return new RaviaOffscreenRenderer(software, options, in gpuReport, lastFailureStage, in resolution);
        }
        catch
        {
            software.Dispose();
            throw;
        }
    }

    private static ulong ResolveCpuImageCacheBytes(ulong requestedBytes) =>
        requestedBytes == 0 || requestedBytes > CpuPixelBufferBounds.DefaultImageCacheBytes
            ? CpuPixelBufferBounds.DefaultImageCacheBytes
            : requestedBytes;

    /// <summary>
    /// Creates a standalone <see cref="RaviaOffscreenRenderer"/> of <paramref name="widthPx"/> ×
    /// <paramref name="heightPx"/> physical pixels.
    /// </summary>
    public static RaviaOffscreenRenderer CreateStandalone(
        uint widthPx,
        uint heightPx,
        OffscreenRenderOptions? options = null) =>
        CreateStandalone(MergeDimensions(widthPx, heightPx, options));

    /// <summary>Static backend identity and capability metadata for this offscreen renderer.</summary>
    public RaviaRendererInfo RendererInfo { get; }

    /// <summary>Bounded GPU adapter selection report captured during standalone or shared GPU probing (<c>default</c> when <c>SoftwareOnly</c> bypassed <c>wgpu</c>).</summary>
    public RaviaGpuSelectionReport GpuSelectionReport { get; }

    /// <summary>Output render target width in physical pixels.</summary>
    public uint PhysicalWidth => _software is not null ? _software.PhysicalWidth : _headless!.Width;

    /// <summary>Output render target height in physical pixels.</summary>
    public uint PhysicalHeight => _software is not null ? _software.PhysicalHeight : _headless!.Height;

    /// <summary>Configured DPI scale factor (<c>Physical / Logical</c>).</summary>
    public float DpiScale { get; private set; }

    /// <summary>Logical viewport width passed to Flexbox layout (<c>PhysicalWidth / DpiScale</c>).</summary>
    public float LogicalWidth => PhysicalWidth / DpiScale;

    /// <summary>Logical viewport height passed to Flexbox layout (<c>PhysicalHeight / DpiScale</c>).</summary>
    public float LogicalHeight => PhysicalHeight / DpiScale;

    /// <summary>Required tight RGBA8 output span length in bytes (<c>PhysicalWidth × PhysicalHeight × 4</c>).</summary>
    public int RequiredRgba8ByteLength =>
        _software is not null ? _software.RequiredRgba8ByteLength : _headless!.RequiredBufferLength;

    /// <summary>Updates the active <see cref="ThemePalette"/> used for subsequent renders.</summary>
    public void SetTheme(in ThemePalette palette)
    {
        ThrowIfDisposed();
        _theme = palette;
    }

    /// <summary>Queries the active GPU or CPU image cache telemetry for this offscreen renderer.</summary>
    public bool TryGetImageCacheStats(out RaviaImageCacheStats stats)
    {
        ThrowIfDisposed();
        if (_software is not null)
        {
            return _software.TryGetImageCacheStats(out stats);
        }

        stats = _headless!.GetImageCacheStats();
        return true;
    }

    /// <summary>
    /// Resizes the offscreen target in-place (preserving compiled pipelines and cached textures)
    /// and optionally updates <see cref="DpiScale"/>.
    /// </summary>
    public void Resize(uint physicalWidth, uint physicalHeight, float? dpiScale = null)
    {
        ThrowIfDisposed();
        float nextDpi = dpiScale.HasValue ? ValidateDpi(dpiScale.Value) : DpiScale;
        if (_software is not null)
        {
            RaviaStatus status = _software.Resize(physicalWidth, physicalHeight);
            RaviaNativeException.ThrowIfFailed("ravia_software_resize", status);
        }
        else
        {
            _headless!.Resize(physicalWidth, physicalHeight);
        }

        DpiScale = nextDpi;
    }

    /// <summary>
    /// Stages caller-supplied straight-alpha <c>RGBA8</c> pixels directly into this offscreen
    /// renderer's isolated context (zero disk/codec round-trip). Bind via
    /// <see cref="ImageSource.FromHandle"/>.
    /// </summary>
    public ImageHandle UploadDecodedRgba8(ReadOnlySpan<byte> rgba8, uint width, uint height)
    {
        ThrowIfDisposed();
        ImageHandle handle = _context.StageRawRgba8(rgba8, width, height);
        _stagedHandles.Add(handle);
        return handle;
    }

    /// <summary>
    /// Synchronously decodes PNG/JPEG/WebP/SVG bytes into this offscreen renderer's isolated context.
    /// Pass <paramref name="maxTargetPx"/> <c>0</c> to default to the longest output target edge.
    /// </summary>
    public ImageHandle DecodeAndUploadSync(ReadOnlySpan<byte> encodedBytes, uint maxTargetPx = 0)
    {
        ThrowIfDisposed();
        uint effectiveMax = ResolveTargetPx(maxTargetPx);
        _context.SyncRegisteredFontsIfNeeded();
        if (!_context.TryDecodeOffThread(encodedBytes, effectiveMax, out nint decodedPtr, out _))
        {
            throw new RaviaNativeException("ravia_image_decode", RaviaStatus.ImageDecodeFailed);
        }

        if (!_context.TryStageOnUiThread(decodedPtr, out ImageHandle handle) || !handle.IsValid)
        {
            throw new RaviaNativeException("ravia_image_stage", RaviaStatus.ImageDecodeFailed);
        }

        _stagedHandles.Add(handle);
        return handle;
    }

    /// <summary>
    /// Synchronously rasterizes UTF-8 SVG bytes via <c>resvg</c> (syncing registered custom
    /// <c>&lt;RaviaFont&gt;</c> families first) and stages the texture into this renderer's context.
    /// </summary>
    public ImageHandle RasterizeSvgSync(ReadOnlySpan<byte> svgUtf8Bytes, uint maxTargetPx = 0)
    {
        ThrowIfDisposed();
        uint effectiveMax = ResolveTargetPx(maxTargetPx);
        _context.SyncRegisteredFontsIfNeeded();
        if (!_context.TryRasterizeSvgOffThread(svgUtf8Bytes, effectiveMax, out nint decodedPtr, out _))
        {
            throw new RaviaNativeException("ravia_svg_rasterize", RaviaStatus.ImageDecodeFailed);
        }

        if (!_context.TryStageOnUiThread(decodedPtr, out ImageHandle handle) || !handle.IsValid)
        {
            throw new RaviaNativeException("ravia_image_stage", RaviaStatus.ImageDecodeFailed);
        }

        _stagedHandles.Add(handle);
        return handle;
    }

    /// <summary>
    /// Synchronously rasterizes UTF-8 SVG bytes fitted inside asymmetric
    /// (<paramref name="targetWidthPx"/>, <paramref name="targetHeightPx"/>) physical bounds while
    /// preserving <c>viewBox</c> aspect ratio.
    /// </summary>
    public ImageHandle RasterizeSvgSync(ReadOnlySpan<byte> svgUtf8Bytes, uint targetWidthPx, uint targetHeightPx)
    {
        ThrowIfDisposed();
        _context.SyncRegisteredFontsIfNeeded();
        if (!_context.TryRasterizeSvgFitOffThread(svgUtf8Bytes, targetWidthPx, targetHeightPx, out nint decodedPtr, out _))
        {
            throw new RaviaNativeException("ravia_svg_rasterize_fit", RaviaStatus.ImageDecodeFailed);
        }

        if (!_context.TryStageOnUiThread(decodedPtr, out ImageHandle handle) || !handle.IsValid)
        {
            throw new RaviaNativeException("ravia_image_stage", RaviaStatus.ImageDecodeFailed);
        }

        _stagedHandles.Add(handle);
        return handle;
    }

    /// <summary>Synchronously rasterizes UTF-16 SVG markup via <c>resvg</c> and stages it into this context.</summary>
    public ImageHandle RasterizeSvgSync(string svgMarkup, uint maxTargetPx = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(svgMarkup);
        int exactBytes = Encoding.UTF8.GetByteCount(svgMarkup);
        byte[] rented = ArrayPool<byte>.Shared.Rent(exactBytes);
        try
        {
            int written = Encoding.UTF8.GetBytes(svgMarkup, rented);
            return RasterizeSvgSync(rented.AsSpan(0, written), maxTargetPx);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <summary>
    /// Synchronously rasterizes UTF-16 SVG markup fitted inside asymmetric
    /// (<paramref name="targetWidthPx"/>, <paramref name="targetHeightPx"/>) physical bounds.
    /// </summary>
    public ImageHandle RasterizeSvgSync(string svgMarkup, uint targetWidthPx, uint targetHeightPx)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(svgMarkup);
        int exactBytes = Encoding.UTF8.GetByteCount(svgMarkup);
        byte[] rented = ArrayPool<byte>.Shared.Rent(exactBytes);
        try
        {
            int written = Encoding.UTF8.GetBytes(svgMarkup, rented);
            return RasterizeSvgSync(rented.AsSpan(0, written), targetWidthPx, targetHeightPx);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <summary>
    /// Synchronously decodes/rasterizes and caches <paramref name="source"/> in this offscreen
    /// renderer's <see cref="ImageCacheManager"/> so <c>&lt;Image&gt;</c> / <c>&lt;SvgImage&gt;</c>
    /// references to <paramref name="source"/> resolve immediately on Frame 1.
    /// </summary>
    public ImageHandle PreloadImageSync(in ImageSource source, ushort maxTargetPx = 0)
    {
        ThrowIfDisposed();
        _context.SyncRegisteredFontsIfNeeded();
        ushort effectiveMax = maxTargetPx == 0
            ? (ushort)Math.Clamp(Math.Max(PhysicalWidth, PhysicalHeight), 1u, 16384u)
            : Math.Min(maxTargetPx, (ushort)16384);
        if (!_images.TryPreloadSync(in source, effectiveMax, out ImageHandle handle, out _))
        {
            throw new RaviaNativeException("ravia_offscreen_preload", RaviaStatus.ImageDecodeFailed);
        }

        return handle;
    }

    /// <summary>Releases a manually staged <see cref="ImageHandle"/> on this offscreen renderer.</summary>
    public void ReleaseImage(ImageHandle handle)
    {
        ThrowIfDisposed();
        _ = _stagedHandles.Remove(handle);
        _context.ReleaseImage(handle);
    }

    /// <summary>Releases all manually staged image handles and aggressively trims this offscreen renderer's GPU image cache.</summary>
    public void ReleaseAllImages()
    {
        ThrowIfDisposed();
        for (int i = 0; i < _stagedHandles.Count; i++)
        {
            _context.ReleaseImage(_stagedHandles[i]);
        }

        _stagedHandles.Clear();
        if (_software is not null)
        {
            _software.TrimImageCache(_context, aggressive: true);
        }
        else
        {
            _headless!.TrimImageCache(_context, aggressive: true);
        }

        _ = _images.DrainEvictionsOnUiThread(_host);
    }

    /// <summary>Builds a frame via <paramref name="buildFrame"/> and renders straight-alpha <c>RGBA8</c> into <paramref name="rgbaOutput"/>.</summary>
    public RaviaRenderStats RenderToRgba8(OffscreenFrameBuilder buildFrame, Span<byte> rgbaOutput)
    {
        ArgumentNullException.ThrowIfNull(buildFrame);
        ThrowIfDisposed();
        EnsureOutputSpanCapacity(rgbaOutput);

        _context.SyncRegisteredFontsIfNeeded();
        try
        {
            InteractionSnapshot interaction = default;
            for (int pass = 0; pass < MaxLayoutSettlePasses; pass++)
            {
                _host.BeginRenderFrame();
                FrameBuilder builder = _arena.BeginFrame(LogicalWidth, LogicalHeight, DpiScale, in interaction, _host);
                buildFrame(ref builder);

                if (pass < MaxLayoutSettlePasses - 1 &&
                    (_host.ImageSlots.HasAnySlots || _host.HasPendingLayoutSettleWaiters))
                {
                    _context.ComputeLayout(_arena);
                    bool upgraded = _host.ImageSlots.HasAnySlots &&
                        _host.ImageSlots.SyncFromLayoutAndReportUpgrades(_arena, _host, _host.CurrentFrame);
                    bool settledDirtied = _host.HasPendingLayoutSettleWaiters &&
                        _host.SyncLayoutSettleWaiters(_arena);
                    if (upgraded || settledDirtied || HasPendingPostLayoutUpgrade() || _host.HasDirtyComponents)
                    {
                        continue;
                    }
                }

                break;
            }

            if (_software is null && _host.ViewportSlots.HasAnySlots)
            {
                _context.ComputeLayout(_arena);
                _viewportManager.PrepareViewports(_arena, _host.ViewportSlots);
            }

            return RenderArenaToRgba8(rgbaOutput);
        }
        finally
        {
            _host.ViewportSlots.Clear();
            _host.ImageSlots.Clear();
            _host.ClearControlStates();
        }
    }

    /// <summary>Builds a frame via <paramref name="buildFrame"/> and encodes lossless PNG bytes with zero LOH allocations.</summary>
    public RaviaEncodedImage RenderToPng(OffscreenFrameBuilder buildFrame)
    {
        ArgumentNullException.ThrowIfNull(buildFrame);
        ThrowIfDisposed();
        Span<byte> scratch = AcquireReadbackScratch();
        _ = RenderToRgba8(buildFrame, scratch);
        return EncodePng(scratch, PhysicalWidth, PhysicalHeight);
    }

    /// <summary>Builds a frame via <paramref name="buildFrame"/> and encodes baseline JPEG bytes at <paramref name="quality"/> (<c>1..=100</c>).</summary>
    public RaviaEncodedImage RenderToJpeg(OffscreenFrameBuilder buildFrame, byte quality = 90)
    {
        ArgumentNullException.ThrowIfNull(buildFrame);
        ThrowIfDisposed();
        Span<byte> scratch = AcquireReadbackScratch();
        _ = RenderToRgba8(buildFrame, scratch);
        return EncodeJpeg(scratch, PhysicalWidth, PhysicalHeight, quality);
    }

    /// <summary>
    /// Mounts <paramref name="root"/> on an isolated host, settles all synchronous image/SVG slots
    /// (zero Frame-1 placeholders), renders <c>RGBA8</c> into <paramref name="rgbaOutput"/>, and
    /// deterministically unmounts <paramref name="root"/>.
    /// </summary>
    public RaviaRenderStats RenderComponentToRgba8(RaviaComponent root, Span<byte> rgbaOutput)
    {
        ArgumentNullException.ThrowIfNull(root);
        ThrowIfDisposed();
        EnsureOutputSpanCapacity(rgbaOutput);

        _context.SyncRegisteredFontsIfNeeded();
        _host.Clear();
        ComponentId rootId = _host.MountRoot(root);
        try
        {
            InteractionSnapshot interaction = default;
            for (int pass = 0; pass < MaxLayoutSettlePasses; pass++)
            {
                _host.BeginRenderFrame();
                FrameBuilder builder = _arena.BeginFrame(LogicalWidth, LogicalHeight, DpiScale, in interaction, _host);
                _host.RenderRoot(ref builder, rootId);
                _host.PruneUnvisitedChildren();

                if (pass < MaxLayoutSettlePasses - 1 &&
                    (_host.ImageSlots.HasAnySlots || _host.HasPendingLayoutSettleWaiters))
                {
                    _context.ComputeLayout(_arena);
                    bool upgraded = _host.ImageSlots.HasAnySlots &&
                        _host.ImageSlots.SyncFromLayoutAndReportUpgrades(_arena, _host, _host.CurrentFrame);
                    bool settledDirtied = _host.HasPendingLayoutSettleWaiters &&
                        _host.SyncLayoutSettleWaiters(_arena);
                    if (upgraded || settledDirtied || _host.HasDirtyComponents)
                    {
                        continue;
                    }
                }

                break;
            }

            if (_software is null && _host.ViewportSlots.HasAnySlots)
            {
                _context.ComputeLayout(_arena);
                _viewportManager.PrepareViewports(_arena, _host.ViewportSlots);
            }

            return RenderArenaToRgba8(rgbaOutput);
        }
        finally
        {
            _host.Clear();
        }
    }

    /// <summary>Renders <paramref name="root"/> into a zero-LOH unmanaged PNG <see cref="RaviaEncodedImage"/>.</summary>
    public RaviaEncodedImage RenderComponentToPng(RaviaComponent root)
    {
        ArgumentNullException.ThrowIfNull(root);
        ThrowIfDisposed();
        Span<byte> scratch = AcquireReadbackScratch();
        _ = RenderComponentToRgba8(root, scratch);
        return EncodePng(scratch, PhysicalWidth, PhysicalHeight);
    }

    /// <summary>Renders <paramref name="root"/> into a zero-LOH unmanaged JPEG <see cref="RaviaEncodedImage"/> at <paramref name="quality"/> (<c>1..=100</c>).</summary>
    public RaviaEncodedImage RenderComponentToJpeg(RaviaComponent root, byte quality = 90)
    {
        ArgumentNullException.ThrowIfNull(root);
        ThrowIfDisposed();
        Span<byte> scratch = AcquireReadbackScratch();
        _ = RenderComponentToRgba8(root, scratch);
        return EncodeJpeg(scratch, PhysicalWidth, PhysicalHeight, quality);
    }

    /// <summary>Renders <paramref name="root"/> directly to a PNG file on disk with zero LOH allocations.</summary>
    public void RenderComponentToPngFile<T>(T root, string filePath)
        where T : RaviaComponent
    {
        using RaviaEncodedImage encoded = RenderComponentToPng(root);
        encoded.SaveToFile(filePath);
    }

    /// <summary>Renders <paramref name="root"/> directly to a JPEG file on disk at <paramref name="quality"/> (<c>1..=100</c>) with zero LOH allocations.</summary>
    public void RenderComponentToJpegFile<T>(T root, string filePath, byte quality = 90)
        where T : RaviaComponent
    {
        using RaviaEncodedImage encoded = RenderComponentToJpeg(root, quality);
        encoded.SaveToFile(filePath);
    }

    /// <summary>Encodes straight-alpha <c>RGBA8</c> pixels into a zero-LOH unmanaged PNG <see cref="RaviaEncodedImage"/>.</summary>
    public static RaviaEncodedImage EncodePng(ReadOnlySpan<byte> rgba8, uint width, uint height)
    {
        RaviaEncodedBytes encoded = default;
        fixed (byte* ptr = rgba8)
        {
            RaviaStatus status = NativeMethods.EncodePng(ptr, (nuint)rgba8.Length, width, height, &encoded);
            RaviaNativeException.ThrowIfFailed("ravia_encode_png", status);
        }

        return new RaviaEncodedImage(encoded, width, height, RaviaImageFormat.Png);
    }

    /// <summary>Encodes straight-alpha <c>RGBA8</c> pixels into a zero-LOH unmanaged JPEG <see cref="RaviaEncodedImage"/> (<paramref name="quality"/> in <c>1..=100</c>).</summary>
    public static RaviaEncodedImage EncodeJpeg(ReadOnlySpan<byte> rgba8, uint width, uint height, byte quality = 90)
    {
        RaviaEncodedBytes encoded = default;
        fixed (byte* ptr = rgba8)
        {
            RaviaStatus status = NativeMethods.EncodeJpeg(ptr, (nuint)rgba8.Length, width, height, quality, &encoded);
            RaviaNativeException.ThrowIfFailed("ravia_encode_jpeg", status);
        }

        return new RaviaEncodedImage(encoded, width, height, RaviaImageFormat.Jpeg);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_readbackScratch != null)
        {
            NativeMemory.Free(_readbackScratch);
            _readbackScratch = null;
            _readbackScratchBytes = 0;
        }

        _host.Clear();
        _viewportManager.Dispose();
        _images.Dispose();
        _arena.Dispose();
        _context.Dispose();
        _software?.Dispose();
        _headless?.Dispose();
    }

    private RaviaRenderStats RenderArenaToRgba8(Span<byte> rgbaOutput)
    {
        if (_software is not null)
        {
            RaviaStatus renderStatus = _software.RenderFrame(_context, _arena, in _theme, out RaviaRenderStats stats);
            RaviaNativeException.ThrowIfFailed("ravia_software_render_frame", renderStatus);
            RaviaStatus copyStatus = _software.CopyRgba8Straight(rgbaOutput, out _, out _);
            RaviaNativeException.ThrowIfFailed("ravia_software_copy_rgba8", copyStatus);
            return stats;
        }

        return _headless!.RenderFrame(_context, _arena, in _theme, rgbaOutput);
    }

    private bool HasPendingPostLayoutUpgrade()
    {
        // When an OffscreenFrameBuilder emitted Percent/Auto <Image> nodes with ComponentId 0,
        // check whether any active node still lacked a valid handle on the pass that just ran.
        ReadOnlySpan<ElementNode> nodes = _arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Image && !nodes[i].ImageHandle.IsValid)
            {
                return true;
            }
        }

        return false;
    }

    private Span<byte> AcquireReadbackScratch()
    {
        int required = RequiredRgba8ByteLength;
        nuint requiredBytes = (nuint)required;
        if (_readbackScratch == null || _readbackScratchBytes < requiredBytes)
        {
            if (_readbackScratch != null)
            {
                NativeMemory.Free(_readbackScratch);
                _readbackScratch = null;
                _readbackScratchBytes = 0;
            }

            _readbackScratch = (byte*)NativeMemory.Alloc(requiredBytes);
            _readbackScratchBytes = requiredBytes;
        }

        return new Span<byte>(_readbackScratch, required);
    }

    private uint ResolveTargetPx(uint maxTargetPx) =>
        maxTargetPx == 0
            ? Math.Clamp(Math.Max(PhysicalWidth, PhysicalHeight), 1u, 16384u)
            : Math.Min(maxTargetPx, 16384u);

    private void EnsureOutputSpanCapacity(Span<byte> rgbaOutput)
    {
        int required = RequiredRgba8ByteLength;
        if (rgbaOutput.Length < required)
        {
            throw new ArgumentException(
                $"Output RGBA8 buffer length ({rgbaOutput.Length}) is smaller than required ({required} bytes for {PhysicalWidth}×{PhysicalHeight}).",
                nameof(rgbaOutput));
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private static OffscreenRenderOptions MergeDimensions(uint widthPx, uint heightPx, OffscreenRenderOptions? options)
    {
        OffscreenRenderOptions resolved = options ?? new OffscreenRenderOptions(widthPx, heightPx);
        return resolved with { Width = widthPx, Height = heightPx };
    }

    private static void ValidateOptions(OffscreenRenderOptions options)
    {
        if (options.Width == 0 || options.Height == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Offscreen Width and Height must be greater than zero.");
        }

        _ = ValidateDpi(options.DpiScale);
    }

    private static float ValidateDpi(float dpiScale)
    {
        if (!float.IsFinite(dpiScale) || dpiScale <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(dpiScale), "DpiScale must be a finite positive number.");
        }

        return dpiScale;
    }
}
