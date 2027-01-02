using System.Runtime.InteropServices;
using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Testing;

/// <summary>
/// Lazy, resizable <see cref="IFrameRenderer"/> bridging <see cref="RaviaGpuContext"/> (fast layout-only mode)
/// and <see cref="RaviaHeadlessRenderer"/> (on-demand <c>Rgba8Unorm</c> GPU readback) with a reusable
/// unmanaged <see cref="NativeMemory"/> slab so steady-state GPU frames allocate <c>0 B</c> on the managed heap.
/// </summary>
internal sealed unsafe class TestFrameRenderer : IFrameRenderer, IDisposable
{
    private const int MaxStartupAttempts = 8;

    private static readonly bool s_nativeSoftwareCompiled =
        RaviaSoftwareRenderer.QueryNativeCapabilities().IsSoftwareCompiled;

    private readonly RaviaGpuContext _context;
    private readonly ulong _maxImageCacheBytes;
    private readonly ulong _maxViewportBytes;
    private readonly ulong _maxVideoBytes;
    private readonly RaviaRendererResolution _resolution;
    private readonly Func<uint, uint, ICpuPixelProducer>? _cpuProducerFactory;
    private readonly List<RaviaRendererAttemptRecord> _startupAttempts = new(MaxStartupAttempts);

    private RaviaHeadlessRenderer? _headless;
    private ICpuPixelProducer? _cpuProducer;
    private RaviaRendererBackendKind _activeBackend;
    private RaviaRendererFailureStage _lastFailureStage;
    private RaviaRendererFailureInfo? _lastFailure;
    private bool _startupCompleted;
    private bool _pendingAutoFallbackCapabilityDowngrade;
    private long _cpuFrameGeneration;
    private GpuViewportManager? _viewportManager;
    private VideoManager? _videoManager;
    private uint _physicalWidth;
    private uint _physicalHeight;
    private ThemePalette _activePalette;
    private bool _hasPalette;
    private bool _hasValidReadback;
    private bool _disposed;

    private byte* _readbackPtr;
    private int _readbackCapacity;
    private TestFxOverrideState _fxOverride;
    private (float TimeSeconds, float Seed)[]? _fxRestoreScratch;
    private int _lastAppliedFxPatchedCount;
    private float _lastAppliedFxTimeSeconds;
    private float _lastAppliedFxSeed;

    public TestFrameRenderer(
        RaviaGpuContext context,
        uint physicalWidth,
        uint physicalHeight,
        in ThemePalette initialPalette,
        ulong maxImageCacheBytes,
        ulong maxViewportBytes,
        ulong maxVideoBytes,
        RaviaRendererMode rendererMode = RaviaRendererMode.Auto,
        bool forceSystemSoftwareAdapter = false,
        Func<uint, uint, ICpuPixelProducer>? cpuProducerFactory = null,
        string? rendererEnvironmentOverride = null)
    {
        _context = context;
        _physicalWidth = Math.Max(1u, physicalWidth);
        _physicalHeight = Math.Max(1u, physicalHeight);
        _activePalette = initialPalette;
        _hasPalette = true;
        _maxImageCacheBytes = maxImageCacheBytes;
        _maxViewportBytes = maxViewportBytes;
        _maxVideoBytes = maxVideoBytes;
        _resolution = RaviaRendererPolicyResolver.Resolve(
            rendererMode,
            rendererEnvironmentOverride,
            forceSystemSoftwareAdapter);
        _cpuProducerFactory = cpuProducerFactory;
    }

    public bool IsGpuActive => _headless is not null;

    public bool IsCpuActive => _cpuProducer is not null;

    public bool HasValidReadback => _hasValidReadback && (_headless is not null || _cpuProducer is not null);

    public RaviaRendererResolution Resolution => _resolution;

    public IReadOnlyList<RaviaRendererAttemptRecord> StartupAttempts => _startupAttempts;

    public RaviaRendererFailureInfo? LastFailure => _lastFailure;

    public int ActivePixelBufferCount => _cpuProducer is not null ? (_readbackPtr != null ? 2 : 1) : 0;

    /// <inheritdoc />
    int IFrameRenderer.ActiveCpuPixelBufferCount => ActivePixelBufferCount;

    public RaviaRendererInfo RendererInfo
    {
        get
        {
            RaviaRendererBackendKind backend = _activeBackend != RaviaRendererBackendKind.Unknown
                ? _activeBackend
                : (_resolution.EffectiveMode == RaviaRendererMode.SoftwareOnly
                    ? RaviaRendererBackendKind.BuiltInCpu
                    : RaviaRendererBackendKind.Unknown);
            RenderCapabilities capabilities = backend == RaviaRendererBackendKind.BuiltInCpu
                ? RenderCapabilities.None
                : RenderCapabilities.AllGpu;
            return new RaviaRendererInfo(
                RequestedMode: _resolution.RequestedMode,
                ActiveBackend: backend,
                ActiveCapabilities: capabilities,
                SoftwareCompiled: _cpuProducer?.RendererInfo.SoftwareCompiled ?? s_nativeSoftwareCompiled,
                WgpuInitialized: _headless is not null,
                PreferSystemSoftwareAdapter: _resolution.PreferSystemSoftwareAdapter,
                IgnoredEnvironmentOverride: _resolution.IgnoredEnvironmentOverride,
                LastFailureStage: _lastFailureStage);
        }
    }

    public bool ConsumeAutoFallbackCapabilityDowngrade()
    {
        if (!_pendingAutoFallbackCapabilityDowngrade)
        {
            return false;
        }

        _pendingAutoFallbackCapabilityDowngrade = false;
        return true;
    }

    public uint PhysicalWidth => _physicalWidth;

    public uint PhysicalHeight => _physicalHeight;

    public RaviaHeadlessRenderer? CurrentHeadless => _headless;

    public int LastAppliedFxPatchedCount => _lastAppliedFxPatchedCount;

    public float LastAppliedFxTimeSeconds => _lastAppliedFxTimeSeconds;

    public float LastAppliedFxSeed => _lastAppliedFxSeed;

    public void SetFxOverride(in TestFxOverrideState state) => _fxOverride = state;

    public void ClearFxOverride() => _fxOverride = default;

    public void InvalidateReadback() => _hasValidReadback = false;

    public void AttachResourceManagers(GpuViewportManager? viewports, VideoManager? videos)
    {
        _viewportManager = viewports;
        _videoManager = videos;
    }

    /// <summary>
    /// Dynamically routes GPU image cache trims to whichever <see cref="RaviaHeadlessRenderer"/> is currently active
    /// (safe no-op in layout-only mode; never captures a disposed renderer across resizes).
    /// </summary>
    public void TrimImageCache(bool aggressive)
    {
        if (_disposed)
        {
            return;
        }

        if (_cpuProducer is not null)
        {
            _cpuProducer.TrimImageCache(_context, aggressive);
            return;
        }

        if (_headless is not null)
        {
            _headless.TrimImageCache(_context, aggressive);
        }
    }

    /// <summary>
    /// Lazily activates <see cref="RaviaHeadlessRenderer"/> or the configured <see cref="ICpuPixelProducer"/>
    /// (never initializing <c>wgpu</c> in <see cref="RaviaRendererMode.SoftwareOnly"/>), returning
    /// <c>true</c> in <paramref name="newlyActivated"/> when the caller must force a dirty full render.
    /// </summary>
    public void EnsureGpuRenderer(out bool newlyActivated)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        // Short-circuit when CPU producer is already active so Auto -> BuiltInCpu never re-probes wgpu.
        if (_cpuProducer is not null)
        {
            EnsureCpuProducer(_physicalWidth, _physicalHeight, out newlyActivated, recordStartupAttempts: false, fromAutoFallback: false);
            return;
        }

        bool recordStartupAttempts = !_startupCompleted;
        if (recordStartupAttempts)
        {
            _startupAttempts.Clear();
        }

        if (_resolution.EffectiveMode == RaviaRendererMode.SoftwareOnly)
        {
            EnsureCpuProducer(_physicalWidth, _physicalHeight, out newlyActivated, recordStartupAttempts, fromAutoFallback: false);
            _startupCompleted = true;
            return;
        }

        if (_headless is not null &&
            _headless.Width == _physicalWidth &&
            _headless.Height == _physicalHeight)
        {
            newlyActivated = false;
            return;
        }

        ActivateHeadlessOrFallback(_physicalWidth, _physicalHeight, recordStartupAttempts, out newlyActivated);
    }

    private void EnsureCpuProducer(
        uint width,
        uint height,
        out bool newlyActivated,
        bool recordStartupAttempts,
        bool fromAutoFallback)
    {
        if (_cpuProducer is not null)
        {
            if (_cpuProducer.PhysicalWidth != width || _cpuProducer.PhysicalHeight != height)
            {
                RaviaStatus resizeStatus = _cpuProducer.Resize(width, height);
                RaviaNativeException.ThrowIfFailed("ravia_software_resize", resizeStatus);
                _hasValidReadback = false;
                newlyActivated = true;
                return;
            }

            newlyActivated = false;
            return;
        }

        if (_cpuProducerFactory is null)
        {
            RaviaSoftwareRendererPolicyState policy = RaviaSoftwareRendererPolicy.Current;
            bool isAllowed = fromAutoFallback
                ? policy.IsHostAutomaticFallbackAllowed
                : policy.IsDirectCreationAllowed;
            if (!isAllowed)
            {
                if (recordStartupAttempts)
                {
                    RecordStartupAttempt(new RaviaRendererAttemptRecord(
                        AttemptIndex: (uint)_startupAttempts.Count,
                        BackendKind: RaviaRendererBackendKind.BuiltInCpu,
                        FailureStage: RaviaRendererFailureStage.UnsupportedMode,
                        StatusCode: (uint)RaviaStatus.Unsupported,
                        Succeeded: false));
                }

                RaviaRendererFailureStage terminalStage = fromAutoFallback
                    ? RaviaRendererFailureStage.AllBackendsFailed
                    : RaviaRendererFailureStage.UnsupportedMode;
                string policyDetail = s_nativeSoftwareCompiled
                    ? RaviaSoftwareRendererPolicy.FormatDisabledDetail(policy, forHostAutomaticFallback: fromAutoFallback)
                    : "Built-in CPU software renderer is not compiled into this build (IsSoftwareCompiled == false).";
                _lastFailureStage = terminalStage;
                _lastFailure = new RaviaRendererFailureInfo(
                    RequestedMode: _resolution.RequestedMode,
                    FailureStage: terminalStage,
                    StatusCode: (uint)RaviaStatus.Unsupported,
                    AttemptCount: _startupAttempts.Count,
                    Summary: fromAutoFallback
                        ? "GPU initialization failed and built-in CPU fallback is disabled by managed configuration."
                        : RaviaSoftwareRendererPolicy.FormatDisabledSummary(policy, forHostAutomaticFallback: false),
                    Detail: $"{policyDetail} (SoftwareCompiled={s_nativeSoftwareCompiled})");
                throw new RaviaRendererSelectionException(_lastFailure.Value);
            }
        }

        ICpuPixelProducer? created;
        try
        {
            created = _cpuProducerFactory is not null
                ? _cpuProducerFactory(width, height)
                : new RaviaSoftwareRenderer(new RaviaSoftwareRendererOptions
                {
                    Width = width,
                    Height = height,
                    PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
                    Flags = 0u,
                    MaxImageCacheBytes = _maxImageCacheBytes,
                });
        }
        catch (RaviaNativeException ex)
        {
            RaviaRendererFailureStage attemptStage = ex.Status == RaviaStatus.Unsupported
                ? RaviaRendererFailureStage.UnsupportedMode
                : RaviaRendererFailureStage.SoftwareInit;
            if (recordStartupAttempts)
            {
                RecordStartupAttempt(new RaviaRendererAttemptRecord(
                    AttemptIndex: (uint)_startupAttempts.Count,
                    BackendKind: RaviaRendererBackendKind.BuiltInCpu,
                    FailureStage: attemptStage,
                    StatusCode: (uint)ex.Status,
                    Succeeded: false));
            }

            RaviaRendererFailureStage terminalStage = fromAutoFallback
                ? RaviaRendererFailureStage.AllBackendsFailed
                : attemptStage;
            _lastFailureStage = terminalStage;
            _lastFailure = new RaviaRendererFailureInfo(
                RequestedMode: _resolution.RequestedMode,
                FailureStage: terminalStage,
                StatusCode: (uint)ex.Status,
                AttemptCount: _startupAttempts.Count,
                Summary: fromAutoFallback
                    ? "GPU initialization failed and built-in CPU fallback could not start."
                    : "Built-in CPU software renderer initialization failed.",
                Detail: ex.Message);
            throw new RaviaRendererSelectionException(_lastFailure.Value, ex);
        }

        if (created is null)
        {
            if (recordStartupAttempts)
            {
                RecordStartupAttempt(new RaviaRendererAttemptRecord(
                    AttemptIndex: (uint)_startupAttempts.Count,
                    BackendKind: RaviaRendererBackendKind.BuiltInCpu,
                    FailureStage: RaviaRendererFailureStage.SoftwareInit,
                    StatusCode: (uint)RaviaStatus.RenderFailed,
                    Succeeded: false));
            }

            RaviaRendererFailureStage terminalStage = fromAutoFallback
                ? RaviaRendererFailureStage.AllBackendsFailed
                : RaviaRendererFailureStage.SoftwareInit;
            _lastFailureStage = terminalStage;
            _lastFailure = new RaviaRendererFailureInfo(
                RequestedMode: _resolution.RequestedMode,
                FailureStage: terminalStage,
                StatusCode: (uint)RaviaStatus.RenderFailed,
                AttemptCount: _startupAttempts.Count,
                Summary: "CpuPixelProducerFactory returned null.",
                Detail: "Configured CPU pixel producer factory must return a non-null ICpuPixelProducer instance.");
            throw new RaviaRendererSelectionException(_lastFailure.Value);
        }

        _cpuProducer = created;
        _activeBackend = RaviaRendererBackendKind.BuiltInCpu;
        _lastFailure = null;
        if (recordStartupAttempts)
        {
            RecordStartupAttempt(new RaviaRendererAttemptRecord(
                AttemptIndex: (uint)_startupAttempts.Count,
                BackendKind: RaviaRendererBackendKind.BuiltInCpu,
                FailureStage: RaviaRendererFailureStage.None,
                StatusCode: (uint)RaviaStatus.Ok,
                Succeeded: true));
        }

        _hasValidReadback = false;
        newlyActivated = true;
    }

    public RgbaImage CopyReadbackImage()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if ((_headless is null && _cpuProducer is null) || !_hasValidReadback || _readbackPtr == null)
        {
            throw new InvalidOperationException("No valid readback frame is available.");
        }

        uint width = _headless is not null ? _headless.Width : _cpuProducer!.PhysicalWidth;
        uint height = _headless is not null ? _headless.Height : _cpuProducer!.PhysicalHeight;
        int byteCount = checked((int)((ulong)width * height * 4UL));
        byte[] managed = new byte[byteCount];
        new ReadOnlySpan<byte>(_readbackPtr, byteCount).CopyTo(managed);
        return new RgbaImage((int)width, (int)height, managed);
    }

    public void Resize(uint physicalWidth, uint physicalHeight)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        uint nextW = Math.Max(1u, physicalWidth);
        uint nextH = Math.Max(1u, physicalHeight);
        if (nextW == _physicalWidth && nextH == _physicalHeight)
        {
            return;
        }

        if (_cpuProducer is not null)
        {
            RaviaStatus status = _cpuProducer.Resize(nextW, nextH);
            RaviaNativeException.ThrowIfFailed("ravia_software_resize", status);
            _physicalWidth = _cpuProducer.PhysicalWidth;
            _physicalHeight = _cpuProducer.PhysicalHeight;
            _hasValidReadback = false;
            return;
        }

        if (_headless is not null)
        {
            ActivateHeadlessOrFallback(nextW, nextH, recordStartupAttempts: false, out _);
        }

        _physicalWidth = nextW;
        _physicalHeight = nextH;
        _hasValidReadback = false;
    }

    public void SetTheme(in ThemePalette palette)
    {
        _activePalette = palette;
        _hasPalette = true;
    }

    public RaviaRenderStats RenderFrame(FrameArena arena) => RenderFrame(arena, out _);

    public RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int restoreCount = ApplyDeterministicFxOverride(arena);
        try
        {
            if (_cpuProducer is not null)
            {
                RaviaStatus status = _hasPalette
                    ? _cpuProducer.RenderFrame(_context, arena, in _activePalette, out RaviaRenderStats cpuStats)
                    : _cpuProducer.RenderFrame(_context, arena, out cpuStats);
                RaviaNativeException.ThrowIfFailed("ravia_software_render_frame", status);

                int requiredBytes = checked((int)((ulong)_cpuProducer.PhysicalWidth * _cpuProducer.PhysicalHeight * 4UL));
                Span<byte> cpuReadback = GetReadbackSpan(requiredBytes);
                RaviaStatus copyStatus = _cpuProducer.CopyRgba8Straight(cpuReadback, out _, out _);
                RaviaNativeException.ThrowIfFailed("ravia_software_copy_rgba8", copyStatus);
                _hasValidReadback = true;
                cachedFrameGeneration = ++_cpuFrameGeneration;
                return cpuStats;
            }

            if (_headless is null)
            {
                _context.ComputeLayout(arena);
                cachedFrameGeneration = 0;
                return new RaviaRenderStats(0u, arena.NodeCount, 0u, 0u);
            }

            Span<byte> readback = GetReadbackSpan(_headless.RequiredBufferLength);
            RaviaRenderStats stats = _hasPalette
                ? _headless.RenderFrame(_context, arena, in _activePalette, out cachedFrameGeneration, readback)
                : _headless.RenderFrame(_context, arena, out cachedFrameGeneration, readback);
            _hasValidReadback = true;
            return stats;
        }
        finally
        {
            if (restoreCount > 0)
            {
                RestoreDeterministicFxOverride(arena, restoreCount);
            }
        }
    }

    public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
    {
        _activePalette = palette;
        _hasPalette = true;
        return RenderFrame(arena, out cachedFrameGeneration);
    }

    public bool ComputeLayoutOnly(FrameArena arena)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _context.ComputeLayout(arena);
        return true;
    }

    public RaviaRenderStats RedrawCached()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_headless is null)
        {
            return default;
        }

        Span<byte> readback = GetReadbackSpan(_headless.RequiredBufferLength);
        RaviaRenderStats stats = _headless.SetThemeAndRedraw(in _activePalette, readback);
        _hasValidReadback = true;
        return stats;
    }

    public bool TryRedrawCached(out RaviaRenderStats stats) =>
        TryRedrawCachedCore(checkGeneration: false, expectedFrameGeneration: 0, out stats);

    public bool TryRedrawCached(long expectedFrameGeneration, out RaviaRenderStats stats) =>
        TryRedrawCachedCore(checkGeneration: true, expectedFrameGeneration, out stats);

    public bool TryRedrawCached(long expectedFrameGeneration, in ThemePalette palette, out RaviaRenderStats stats)
    {
        _activePalette = palette;
        _hasPalette = true;
        return TryRedrawCachedCore(checkGeneration: true, expectedFrameGeneration, out stats);
    }

    public void GetConfiguredDimensions(out uint physicalWidth, out uint physicalHeight)
    {
        physicalWidth = _physicalWidth;
        physicalHeight = _physicalHeight;
    }

    public RaviaStatus TryCaptureRgba8(
        Span<byte> rgbaOutput,
        out uint physicalWidth,
        out uint physicalHeight,
        out RaviaRenderStats stats)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        EnsureGpuRenderer(out bool newlyActivated);
        physicalWidth = _physicalWidth;
        physicalHeight = _physicalHeight;
        stats = default;

        if (newlyActivated || (_headless is null && _cpuProducer is null) || !_hasValidReadback || _readbackPtr == null)
        {
            return RaviaStatus.CacheInvalidated;
        }

        int required = _headless is not null
            ? _headless.RequiredBufferLength
            : checked((int)((ulong)_cpuProducer!.PhysicalWidth * _cpuProducer.PhysicalHeight * 4UL));
        if (rgbaOutput.Length < required)
        {
            return RaviaStatus.OutOfMemory;
        }

        new ReadOnlySpan<byte>(_readbackPtr, required).CopyTo(rgbaOutput);
        return RaviaStatus.Ok;
    }

    private bool TryRedrawCachedCore(bool checkGeneration, long expectedFrameGeneration, out RaviaRenderStats stats)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_resolution.EffectiveMode == RaviaRendererMode.SoftwareOnly || _cpuProducer is not null)
        {
            // SW2: BuiltInCpu intentionally falls back to a full CPU redraw on theme swap.
            stats = default;
            return false;
        }

        if (_headless is null)
        {
            stats = default;
            return true;
        }

        Span<byte> readback = GetReadbackSpan(_headless.RequiredBufferLength);
        bool ok = checkGeneration
            ? _headless.TrySetThemeAndRedraw(in _activePalette, expectedFrameGeneration, out stats, readback)
            : _headless.TrySetThemeAndRedraw(in _activePalette, out stats, readback);
        if (ok)
        {
            _hasValidReadback = true;
        }

        return ok;
    }

    public bool TryGetImageCacheStats(out RaviaImageCacheStats stats)
    {
        if (_disposed)
        {
            stats = default;
            return false;
        }

        if (_cpuProducer is not null)
        {
            return _cpuProducer.TryGetImageCacheStats(out stats);
        }

        if (_headless is null)
        {
            stats = default;
            return false;
        }

        stats = _headless.GetImageCacheStats();
        return true;
    }

    private void ActivateHeadlessOrFallback(
        uint width,
        uint height,
        bool recordStartupAttempts,
        out bool newlyActivated)
    {
        RaviaSurfaceFlags flags = _resolution.EffectiveMode == RaviaRendererMode.HardwareOnly
            ? RaviaSurfaceFlags.DisallowSystemSoftwareAdapter
            : (_resolution.PreferSystemSoftwareAdapter
                ? RaviaSurfaceFlags.ForceSystemSoftwareAdapter
                : RaviaSurfaceFlags.None);

        Span<RaviaAdapterAttemptInfo> attemptsBuffer = stackalloc RaviaAdapterAttemptInfo[MaxStartupAttempts];
        RaviaStatus status = RaviaHeadlessRenderer.TryCreateWithReport(
            width,
            height,
            flags,
            attemptsBuffer,
            out RaviaGpuSelectionReport report,
            out RaviaHeadlessRenderer? next);

        if (recordStartupAttempts)
        {
            int count = (int)Math.Min(report.AttemptCount, (uint)attemptsBuffer.Length);
            for (int i = 0; i < count; i++)
            {
                RecordStartupAttempt(attemptsBuffer[i].ToPortableRecord());
            }

            if (count == 0)
            {
                RaviaRendererBackendKind fallbackKind = _resolution.PreferSystemSoftwareAdapter
                    ? RaviaRendererBackendKind.SystemSoftwareGpu
                    : RaviaRendererBackendKind.HardwareGpu;
                RaviaRendererFailureStage recordedStage = status == RaviaStatus.Ok
                    ? RaviaRendererFailureStage.None
                    : (report.TerminalFailureStage != RaviaRendererFailureStage.None
                        ? report.TerminalFailureStage
                        : RaviaRendererFailureStage.AdapterEnumeration);
                RecordStartupAttempt(new RaviaRendererAttemptRecord(
                    AttemptIndex: (uint)_startupAttempts.Count,
                    BackendKind: status == RaviaStatus.Ok && report.SelectedBackend != RaviaRendererBackendKind.Unknown
                        ? report.SelectedBackend
                        : fallbackKind,
                    FailureStage: recordedStage,
                    StatusCode: (uint)status,
                    Succeeded: status == RaviaStatus.Ok,
                    IsFallbackAdapter: _resolution.PreferSystemSoftwareAdapter));
            }
        }

        if (status == RaviaStatus.Ok && next is not null)
        {
            RaviaHeadlessRenderer? old = _headless;
            try
            {
                next.SetImageCacheBudget(_maxImageCacheBytes);
                next.SetViewportBudget(_maxViewportBytes);
                next.SetVideoBudget(_maxVideoBytes);
                _ = GetReadbackSpan(next.RequiredBufferLength);

                _viewportManager?.RebindBackend(next);
                _videoManager?.RebindBackend(next);
                _headless = next;
                _hasValidReadback = false;
            }
            catch
            {
                _viewportManager?.RebindBackend(old);
                _videoManager?.RebindBackend(old);
                next.Dispose();
                throw;
            }

            if (old is not null)
            {
                old.Dispose();
                _viewportManager?.NotifyBackendDisposed(old);
            }

            _activeBackend = report.SelectedBackend != RaviaRendererBackendKind.Unknown
                ? report.SelectedBackend
                : (_resolution.PreferSystemSoftwareAdapter
                    ? RaviaRendererBackendKind.SystemSoftwareGpu
                    : RaviaRendererBackendKind.HardwareGpu);
            _lastFailure = null;
            _startupCompleted = true;
            newlyActivated = true;
            return;
        }

        RaviaRendererFailureStage gpuStage = report.TerminalFailureStage != RaviaRendererFailureStage.None
            ? report.TerminalFailureStage
            : RaviaRendererFailureStage.AdapterEnumeration;
        _lastFailureStage = gpuStage;

        bool autoFallbackAllowedByPolicy = _cpuProducerFactory is not null ||
            (s_nativeSoftwareCompiled && RaviaSoftwareRendererPolicy.IsHostFallbackAllowed);
        if (_resolution.EffectiveMode == RaviaRendererMode.Auto && autoFallbackAllowedByPolicy)
        {
            if (_headless is not null)
            {
                RaviaHeadlessRenderer stale = _headless;
                _headless = null;
                _activeBackend = RaviaRendererBackendKind.Unknown;
                _viewportManager?.RebindBackend(null);
                _videoManager?.RebindBackend(null);
                stale.Dispose();
                _viewportManager?.NotifyBackendDisposed(stale);
            }

            EnsureCpuProducer(width, height, out newlyActivated, recordStartupAttempts, fromAutoFallback: true);
            _lastFailureStage = gpuStage;
            _pendingAutoFallbackCapabilityDowngrade = true;
            _startupCompleted = true;
            return;
        }

        bool cpuBlockedByPolicy = _resolution.EffectiveMode == RaviaRendererMode.Auto &&
            _cpuProducerFactory is null &&
            s_nativeSoftwareCompiled &&
            !RaviaSoftwareRendererPolicy.IsHostFallbackAllowed;
        if (recordStartupAttempts &&
            _resolution.EffectiveMode == RaviaRendererMode.Auto &&
            _cpuProducerFactory is null &&
            (!s_nativeSoftwareCompiled || !RaviaSoftwareRendererPolicy.IsHostFallbackAllowed))
        {
            RecordStartupAttempt(new RaviaRendererAttemptRecord(
                AttemptIndex: (uint)_startupAttempts.Count,
                BackendKind: RaviaRendererBackendKind.BuiltInCpu,
                FailureStage: RaviaRendererFailureStage.UnsupportedMode,
                StatusCode: (uint)RaviaStatus.Unsupported,
                Succeeded: false));
        }

        RaviaRendererFailureStage terminalStage = _resolution.EffectiveMode == RaviaRendererMode.Auto
            ? RaviaRendererFailureStage.AllBackendsFailed
            : gpuStage;
        _lastFailureStage = terminalStage;
        _lastFailure = new RaviaRendererFailureInfo(
            RequestedMode: _resolution.RequestedMode,
            FailureStage: terminalStage,
            StatusCode: cpuBlockedByPolicy ? (uint)RaviaStatus.Unsupported : (uint)status,
            AttemptCount: _startupAttempts.Count,
            Summary: _resolution.EffectiveMode == RaviaRendererMode.HardwareOnly
                ? "HardwareOnly GPU renderer initialization failed."
                : (cpuBlockedByPolicy
                    ? "All permitted GPU renderers failed and built-in CPU fallback is disabled by managed configuration."
                    : "All permitted GPU and CPU renderer backends failed."),
            Detail: cpuBlockedByPolicy
                ? $"Final stage UnsupportedMode: {RaviaSoftwareRendererPolicy.FormatDisabledDetail(RaviaSoftwareRendererPolicy.Current, forHostAutomaticFallback: true)} (SoftwareCompiled=true, GpuStatus={status})"
                : $"EffectiveMode={_resolution.EffectiveMode}, Flags={flags}, Status={status}");
        throw new RaviaRendererSelectionException(_lastFailure.Value);
    }

    private void RecordStartupAttempt(in RaviaRendererAttemptRecord attempt)
    {
        if (_startupAttempts.Count < MaxStartupAttempts)
        {
            _startupAttempts.Add(attempt);
        }
    }

    private int ApplyDeterministicFxOverride(FrameArena arena)
    {
        if (!_fxOverride.Active)
        {
            return 0;
        }

        FramePacket packet = arena.BuildPacket();
        int count = Math.Min((int)packet.FxDescriptorCount, FrameArena.MaxFxDescriptors);
        if (count <= 0 || packet.FxDescriptors == null)
        {
            _lastAppliedFxPatchedCount = 0;
            return 0;
        }

        _fxRestoreScratch ??= new (float TimeSeconds, float Seed)[FrameArena.MaxFxDescriptors];
        int patched = 0;
        for (int i = 0; i < count; i++)
        {
            GpuFxDescriptor* desc = packet.FxDescriptors + i;
            _fxRestoreScratch[i] = (desc->TimeSeconds, desc->Seed);

            bool touched = false;
            if (_fxOverride.OverrideTime &&
                ((desc->Flags & GpuFxFlags.TimeAnimated) != 0 || IsTimeVaryingFxKind(desc->Kind)))
            {
                desc->TimeSeconds = _fxOverride.TimeSeconds;
                touched = true;
            }

            // Preserve Seed on LiquidGlass/FlutedGlass because Seed packs grainIntensity ([0, 1]).
            if (_fxOverride.OverrideSeed &&
                desc->Kind is not (GpuFxKind.None or GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass))
            {
                desc->Seed = _fxOverride.Seed;
                touched = true;
            }

            if (touched)
            {
                patched++;
            }
        }

        _lastAppliedFxPatchedCount = patched;
        _lastAppliedFxTimeSeconds = _fxOverride.TimeSeconds;
        _lastAppliedFxSeed = _fxOverride.Seed;
        return count;
    }

    private void RestoreDeterministicFxOverride(FrameArena arena, int count)
    {
        if (_fxRestoreScratch is null || count <= 0)
        {
            return;
        }

        FramePacket packet = arena.BuildPacket();
        int safeCount = Math.Min(count, Math.Min((int)packet.FxDescriptorCount, _fxRestoreScratch.Length));
        if (packet.FxDescriptors == null)
        {
            return;
        }

        for (int i = 0; i < safeCount; i++)
        {
            GpuFxDescriptor* desc = packet.FxDescriptors + i;
            (float origTime, float origSeed) = _fxRestoreScratch[i];
            desc->TimeSeconds = origTime;
            desc->Seed = origSeed;
        }
    }

    internal static bool IsTimeVaryingFxKind(GpuFxKind kind) =>
        kind is GpuFxKind.Shimmer or GpuFxKind.BorderBeam
        || ((byte)kind >= (byte)GpuFxKind.LiquidMetal
            && (byte)kind <= (byte)GpuFxKind.Sparkles
            && kind is not (GpuFxKind.Halftone or GpuFxKind.Plastic));

    private Span<byte> GetReadbackSpan(int requiredBytes)
    {
        if (_readbackPtr == null || _readbackCapacity < requiredBytes)
        {
            byte* nextPtr = (byte*)NativeMemory.Alloc((nuint)requiredBytes);
            if (_readbackPtr != null)
            {
                NativeMemory.Free(_readbackPtr);
            }

            _readbackPtr = nextPtr;
            _readbackCapacity = requiredBytes;
        }

        return new Span<byte>(_readbackPtr, requiredBytes);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        RaviaHeadlessRenderer? old = _headless;
        ICpuPixelProducer? oldCpu = _cpuProducer;
        _headless = null;
        _cpuProducer = null;
        _hasValidReadback = false;

        try
        {
            _viewportManager?.RebindBackend(null);
            _videoManager?.RebindBackend(null);
        }
        finally
        {
            try
            {
                oldCpu?.Dispose();
            }
            finally
            {
                try
                {
                    if (old is not null)
                    {
                        old.Dispose();
                        _viewportManager?.NotifyBackendDisposed(old);
                    }
                }
                finally
                {
                    if (_readbackPtr != null)
                    {
                        NativeMemory.Free(_readbackPtr);
                        _readbackPtr = null;
                        _readbackCapacity = 0;
                    }
                }
            }
        }
    }
}
