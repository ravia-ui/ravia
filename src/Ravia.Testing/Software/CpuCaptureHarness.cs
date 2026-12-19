using System.Diagnostics;
using Ravia.Gpu;

namespace Ravia.Testing;

/// <summary>
/// Result of capturing a single frame through <see cref="CpuCaptureHarness.CaptureFramePng"/> (<c>M14</c> <c>E7a</c>).
/// </summary>
/// <param name="Result">Structured CPU capture result containing status, renderer metadata, stats, and straight-sRGB image.</param>
/// <param name="PngBytes">Deterministic PNG-encoded bytes when <see cref="CpuCaptureResult.Status"/> is <see cref="RaviaStatus.Ok"/>, or <c>null</c> on failure.</param>
public readonly record struct CpuPngCaptureResult(
    CpuCaptureResult Result,
    byte[]? PngBytes);

/// <summary>
/// Concrete single-buffer <see cref="ICpuCaptureHarness"/> (<c>M14</c> <c>E7a</c>) driving any
/// <see cref="ICpuPixelProducer"/> (defaulting to <see cref="SyntheticCpuPixelProducer"/> in Wave 7A and
/// swapping to <see cref="RaviaSoftwareRenderer"/> via <see cref="CreateNativeSoftware"/> post-merge)
/// without ever initializing <c>wgpu</c> or graphics drivers.
/// </summary>
/// <remarks>
/// <see cref="CaptureFrameInto"/> and <see cref="RenderFrameTimed"/> allocate <c>0 B</c> on the managed GC heap
/// in steady state. Only a single active pixel buffer is retained (<see cref="ActivePixelBufferCount"/> is at most <c>1</c>).
/// </remarks>
public sealed class CpuCaptureHarness : ICpuCaptureHarness
{
    private readonly Func<uint, uint, ICpuPixelProducer> _producerFactory;
    private readonly RaviaGpuContext _context;
    private readonly bool _ownsContext;
    private ICpuPixelProducer? _producer;
    private RaviaRendererInfo _rendererInfo;
    private int _capturedFrameCount;
    private ulong _lastEstimatedBufferBytes;
    private bool _disposed;

    /// <summary>
    /// Creates a headless CPU capture harness backed by <paramref name="producerFactory"/>.
    /// </summary>
    /// <param name="producerFactory">Factory invoked lazily to create the <see cref="ICpuPixelProducer"/> at initial capture dimensions.</param>
    /// <param name="sharedContext">Optional caller-owned <see cref="RaviaGpuContext"/> for layout computation; if <c>null</c>, the harness owns a private context.</param>
    public CpuCaptureHarness(
        Func<uint, uint, ICpuPixelProducer> producerFactory,
        RaviaGpuContext? sharedContext = null)
        : this(
            producerFactory,
            sharedContext,
            RaviaSoftwareRenderer.QueryNativeCapabilities().IsSoftwareCompiled)
    {
    }

    private CpuCaptureHarness(
        Func<uint, uint, ICpuPixelProducer> producerFactory,
        RaviaGpuContext? sharedContext,
        bool softwareCompiledHint)
    {
        ArgumentNullException.ThrowIfNull(producerFactory);
        _producerFactory = producerFactory;
        _context = sharedContext ?? new RaviaGpuContext();
        _ownsContext = sharedContext is null;
        _rendererInfo = new RaviaRendererInfo(
            RequestedMode: RaviaRendererMode.SoftwareOnly,
            ActiveBackend: RaviaRendererBackendKind.BuiltInCpu,
            ActiveCapabilities: RenderCapabilities.None,
            SoftwareCompiled: softwareCompiledHint,
            WgpuInitialized: false);
    }

    /// <summary>
    /// Creates a deterministic Wave 7A <see cref="CpuCaptureHarness"/> backed by <see cref="SyntheticCpuPixelProducer"/>
    /// (zero <c>wgpu</c> initialization, single pixel buffer).
    /// </summary>
    /// <param name="nativePixelFormat">Native pixel format simulated by the synthetic producer.</param>
    /// <param name="softwareCompiled">Reported <see cref="RaviaRendererInfo.SoftwareCompiled"/> flag.</param>
    /// <param name="sharedContext">Optional caller-owned <see cref="RaviaGpuContext"/>.</param>
    public static CpuCaptureHarness CreateSynthetic(
        RaviaCpuPixelFormat nativePixelFormat = RaviaCpuPixelFormat.Rgba8Premul,
        bool softwareCompiled = true,
        RaviaGpuContext? sharedContext = null) =>
        new(
            (width, height) => new SyntheticCpuPixelProducer(width, height, nativePixelFormat, softwareCompiled),
            sharedContext,
            softwareCompiled);

    /// <summary>
    /// Creates a <see cref="CpuCaptureHarness"/> backed directly by the native <see cref="RaviaSoftwareRenderer"/>
    /// (<c>tiny-skia</c> backend, 1-line post-merge Wave 7A/7B switch).
    /// </summary>
    /// <param name="preferredFormat">Preferred native CPU pixel buffer layout.</param>
    /// <param name="maxImageCacheBytes">Bounded CPU image cache byte budget (defaults to <see cref="CpuPixelBufferBounds.DefaultImageCacheBytes"/> = <c>48 MiB</c>).</param>
    /// <param name="sharedContext">Optional caller-owned <see cref="RaviaGpuContext"/>.</param>
    public static CpuCaptureHarness CreateNativeSoftware(
        RaviaCpuPixelFormat preferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
        ulong maxImageCacheBytes = CpuPixelBufferBounds.DefaultImageCacheBytes,
        RaviaGpuContext? sharedContext = null) =>
        new(
            (width, height) => new RaviaSoftwareRenderer(new RaviaSoftwareRendererOptions
            {
                Width = width,
                Height = height,
                PreferredFormat = preferredFormat,
                Flags = 0u,
                MaxImageCacheBytes = maxImageCacheBytes,
            }),
            sharedContext);

    /// <inheritdoc />
    public RaviaRendererInfo RendererInfo => _rendererInfo;

    /// <summary>Total number of frames successfully rendered by this harness.</summary>
    public int CapturedFrameCount => _capturedFrameCount;

    /// <summary>
    /// Number of active CPU pixel buffers held by this harness (<c>1</c> when a producer is active, <c>0</c> before
    /// first capture or after <see cref="Dispose"/>).
    /// </summary>
    public int ActivePixelBufferCount => _producer is not null && !_disposed ? 1 : 0;

    /// <summary>Estimated active framebuffer byte footprint (<c>PhysicalWidth * PhysicalHeight * 4</c>), or <c>0</c> when inactive.</summary>
    public ulong LastEstimatedBufferBytes => _disposed ? 0UL : _lastEstimatedBufferBytes;

    /// <inheritdoc />
    public CpuCaptureResult CaptureFrame(
        FrameArena arena,
        in ThemePalette palette,
        uint physicalWidth,
        uint physicalHeight)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (!EnsureProducer(physicalWidth, physicalHeight, out ulong requiredBytes, out RaviaStatus ensureStatus))
        {
            return new CpuCaptureResult(ensureStatus, _rendererInfo, default, null, 0.0);
        }

        try
        {
            long startTicks = Stopwatch.GetTimestamp();
            RaviaStatus renderStatus = _producer!.RenderFrame(_context, arena, in palette, out RaviaRenderStats stats);
            double durationMs = Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds;
            if (renderStatus != RaviaStatus.Ok)
            {
                SetFailureStage(renderStatus == RaviaStatus.Unsupported
                    ? RaviaRendererFailureStage.UnsupportedMode
                    : RaviaRendererFailureStage.SoftwareInit);
                return new CpuCaptureResult(renderStatus, _rendererInfo, stats, null, durationMs);
            }

            byte[] managed = new byte[checked((int)requiredBytes)];
            RaviaStatus copyStatus = _producer.CopyRgba8Straight(managed, out uint actualW, out uint actualH);
            if (copyStatus != RaviaStatus.Ok)
            {
                SetFailureStage(RaviaRendererFailureStage.SoftwareInit);
                return new CpuCaptureResult(copyStatus, _rendererInfo, stats, null, durationMs);
            }

            if (actualW != physicalWidth || actualH != physicalHeight)
            {
                SetFailureStage(RaviaRendererFailureStage.SoftwareInit);
                return new CpuCaptureResult(RaviaStatus.RenderFailed, _rendererInfo, stats, null, durationMs);
            }

            _capturedFrameCount++;
            SetFailureStage(RaviaRendererFailureStage.None);
            return new CpuCaptureResult(
                RaviaStatus.Ok,
                _rendererInfo,
                stats,
                new RgbaImage((int)actualW, (int)actualH, managed),
                durationMs);
        }
        catch (ObjectDisposedException)
        {
            SetFailureStage(RaviaRendererFailureStage.SoftwareInit);
            return new CpuCaptureResult(RaviaStatus.InvalidHandle, _rendererInfo, default, null, 0.0);
        }
    }

    /// <summary>
    /// Renders <paramref name="arena"/> at (<paramref name="physicalWidth"/>, <paramref name="physicalHeight"/>) and
    /// encodes deterministic straight-sRGB PNG bytes on success.
    /// </summary>
    public CpuPngCaptureResult CaptureFramePng(
        FrameArena arena,
        in ThemePalette palette,
        uint physicalWidth,
        uint physicalHeight)
    {
        CpuCaptureResult result = CaptureFrame(arena, in palette, physicalWidth, physicalHeight);
        if (result.Status != RaviaStatus.Ok || result.Image is null)
        {
            return new CpuPngCaptureResult(result, null);
        }

        return new CpuPngCaptureResult(result, PngCodec.EncodeRgba8(result.Image));
    }

    /// <summary>
    /// Renders <paramref name="arena"/> and copies tightly packed straight-sRGB <c>RGBA8</c> pixels directly into
    /// <paramref name="straightRgbaOutput"/> with <c>0 B</c> steady-state managed GC allocation.
    /// </summary>
    /// <remarks>
    /// Returns <see cref="RaviaStatus.OutOfMemory"/> when <paramref name="straightRgbaOutput"/> is smaller than
    /// <c>physicalWidth * physicalHeight * 4</c> bytes (including <see cref="Span{T}.Empty"/>).
    /// </remarks>
    public RaviaStatus CaptureFrameInto(
        FrameArena arena,
        in ThemePalette palette,
        uint physicalWidth,
        uint physicalHeight,
        Span<byte> straightRgbaOutput,
        out RaviaRenderStats stats,
        out double renderDurationMs)
    {
        ArgumentNullException.ThrowIfNull(arena);
        stats = default;
        renderDurationMs = 0.0;

        if (_disposed)
        {
            return RaviaStatus.InvalidHandle;
        }

        if (!CpuPixelBufferBounds.TryComputeBufferLength(
                physicalWidth,
                physicalHeight,
                out _,
                out ulong requiredBytes,
                out bool exceedsBudget))
        {
            SetFailureStage(RaviaRendererFailureStage.SoftwareInit);
            return exceedsBudget ? RaviaStatus.BudgetExceeded : RaviaStatus.InvalidArgument;
        }

        if ((ulong)straightRgbaOutput.Length < requiredBytes)
        {
            return RaviaStatus.OutOfMemory;
        }

        if (!EnsureProducer(physicalWidth, physicalHeight, out _, out RaviaStatus ensureStatus))
        {
            return ensureStatus;
        }

        try
        {
            long startTicks = Stopwatch.GetTimestamp();
            RaviaStatus renderStatus = _producer!.RenderFrame(_context, arena, in palette, out stats);
            renderDurationMs = Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds;
            if (renderStatus != RaviaStatus.Ok)
            {
                SetFailureStage(renderStatus == RaviaStatus.Unsupported
                    ? RaviaRendererFailureStage.UnsupportedMode
                    : RaviaRendererFailureStage.SoftwareInit);
                return renderStatus;
            }

            RaviaStatus copyStatus = _producer.CopyRgba8Straight(straightRgbaOutput, out uint actualW, out uint actualH);
            if (copyStatus != RaviaStatus.Ok)
            {
                SetFailureStage(RaviaRendererFailureStage.SoftwareInit);
                return copyStatus;
            }

            if (actualW != physicalWidth || actualH != physicalHeight)
            {
                SetFailureStage(RaviaRendererFailureStage.SoftwareInit);
                return RaviaStatus.RenderFailed;
            }

            _capturedFrameCount++;
            SetFailureStage(RaviaRendererFailureStage.None);
            return RaviaStatus.Ok;
        }
        catch (ObjectDisposedException)
        {
            SetFailureStage(RaviaRendererFailureStage.SoftwareInit);
            return RaviaStatus.InvalidHandle;
        }
    }

    /// <summary>
    /// Renders <paramref name="arena"/> without copying pixels out of the producer, returning wall-clock render
    /// duration in milliseconds with <c>0 B</c> steady-state managed GC allocation.
    /// </summary>
    public RaviaStatus RenderFrameTimed(
        FrameArena arena,
        in ThemePalette palette,
        uint physicalWidth,
        uint physicalHeight,
        out RaviaRenderStats stats,
        out double renderDurationMs)
    {
        ArgumentNullException.ThrowIfNull(arena);
        stats = default;
        renderDurationMs = 0.0;

        if (!EnsureProducer(physicalWidth, physicalHeight, out _, out RaviaStatus ensureStatus))
        {
            return ensureStatus;
        }

        try
        {
            long startTicks = Stopwatch.GetTimestamp();
            RaviaStatus renderStatus = _producer!.RenderFrame(_context, arena, in palette, out stats);
            renderDurationMs = Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds;
            if (renderStatus != RaviaStatus.Ok)
            {
                SetFailureStage(renderStatus == RaviaStatus.Unsupported
                    ? RaviaRendererFailureStage.UnsupportedMode
                    : RaviaRendererFailureStage.SoftwareInit);
                return renderStatus;
            }

            _capturedFrameCount++;
            SetFailureStage(RaviaRendererFailureStage.None);
            return RaviaStatus.Ok;
        }
        catch (ObjectDisposedException)
        {
            SetFailureStage(RaviaRendererFailureStage.SoftwareInit);
            return RaviaStatus.InvalidHandle;
        }
    }

    /// <summary>Queries bounded CPU image cache statistics from the active producer when initialized.</summary>
    public bool TryGetImageCacheStats(out RaviaImageCacheStats stats)
    {
        if (_disposed || _producer is null)
        {
            stats = default;
            return false;
        }

        return _producer.TryGetImageCacheStats(out stats);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ICpuPixelProducer? producer = _producer;
        _producer = null;
        _lastEstimatedBufferBytes = 0UL;

        try
        {
            producer?.Dispose();
        }
        finally
        {
            if (_ownsContext)
            {
                _context.Dispose();
            }
        }
    }

    private bool EnsureProducer(
        uint physicalWidth,
        uint physicalHeight,
        out ulong requiredBytes,
        out RaviaStatus failureStatus)
    {
        if (_disposed)
        {
            requiredBytes = 0UL;
            failureStatus = RaviaStatus.InvalidHandle;
            return false;
        }

        if (!CpuPixelBufferBounds.TryComputeBufferLength(
                physicalWidth,
                physicalHeight,
                out _,
                out requiredBytes,
                out bool exceedsBudget))
        {
            SetFailureStage(RaviaRendererFailureStage.SoftwareInit);
            failureStatus = exceedsBudget ? RaviaStatus.BudgetExceeded : RaviaStatus.InvalidArgument;
            return false;
        }

        if (_producer is null)
        {
            ICpuPixelProducer? created;
            try
            {
                created = _producerFactory(physicalWidth, physicalHeight);
            }
            catch (RaviaNativeException ex)
            {
                SetFailureStage(ex.Status == RaviaStatus.Unsupported
                    ? RaviaRendererFailureStage.UnsupportedMode
                    : RaviaRendererFailureStage.SoftwareInit);
                failureStatus = ex.Status;
                return false;
            }

            if (created is null)
            {
                SetFailureStage(RaviaRendererFailureStage.SoftwareInit);
                failureStatus = RaviaStatus.RenderFailed;
                return false;
            }

            _producer = created;
            _rendererInfo = new RaviaRendererInfo(
                RequestedMode: RaviaRendererMode.SoftwareOnly,
                ActiveBackend: RaviaRendererBackendKind.BuiltInCpu,
                ActiveCapabilities: RenderCapabilities.None,
                SoftwareCompiled: created.RendererInfo.SoftwareCompiled,
                WgpuInitialized: false,
                LastFailureStage: RaviaRendererFailureStage.None);
            _lastEstimatedBufferBytes = requiredBytes;
            failureStatus = RaviaStatus.Ok;
            return true;
        }

        if (_producer.PhysicalWidth != physicalWidth || _producer.PhysicalHeight != physicalHeight)
        {
            RaviaStatus resizeStatus = _producer.Resize(physicalWidth, physicalHeight);
            if (resizeStatus != RaviaStatus.Ok)
            {
                SetFailureStage(RaviaRendererFailureStage.SoftwareInit);
                failureStatus = resizeStatus;
                return false;
            }

            _lastEstimatedBufferBytes = requiredBytes;
        }

        failureStatus = RaviaStatus.Ok;
        return true;
    }

    private void SetFailureStage(RaviaRendererFailureStage stage)
    {
        if (_rendererInfo.LastFailureStage != stage)
        {
            _rendererInfo = _rendererInfo with { LastFailureStage = stage };
        }
    }
}
