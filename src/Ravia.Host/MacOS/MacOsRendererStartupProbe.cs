using System.Globalization;
using System.Text;
using Ravia.Gpu;

namespace Ravia.Host.MacOS;

/// <summary>
/// Owned per-window renderer session produced by <see cref="MacOsRendererStartupProbe.TakeSession"/>
/// (<c>M14</c> <c>D7b</c>), abstracting GPU swapchain vs built-in CPU presentation behind a single
/// <see cref="IFrameRenderer"/> with deterministic reverse teardown.
/// </summary>
internal sealed class MacOsWindowRendererSession : IDisposable
{
    private int _disposedFlag;

    internal MacOsWindowRendererSession(
        RaviaRendererSelectionResult selection,
        RaviaGpuSurface? gpuSurface,
        RaviaSoftwareRenderer? softwareRenderer,
        MacOsCpuBitmapPresenter? cpuPresenter,
        IFrameRenderer frameRenderer)
    {
        Selection = selection;
        GpuSurface = gpuSurface;
        SoftwareRenderer = softwareRenderer;
        CpuPresenter = cpuPresenter;
        FrameRenderer = frameRenderer;
    }

    public RaviaRendererSelectionResult Selection { get; }
    public RaviaGpuSurface? GpuSurface { get; }
    public RaviaSoftwareRenderer? SoftwareRenderer { get; }
    public MacOsCpuBitmapPresenter? CpuPresenter { get; }
    public IFrameRenderer FrameRenderer { get; }
    public bool IsBuiltInCpu => Selection.RendererInfo.ActiveBackend == RaviaRendererBackendKind.BuiltInCpu;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposedFlag, 1) != 0)
        {
            return;
        }

        if (FrameRenderer is IDisposable disposableRenderer)
        {
            disposableRenderer.Dispose();
        }

        CpuPresenter?.Dispose();
        SoftwareRenderer?.Dispose();
        GpuSurface?.Dispose();
    }
}

/// <summary>
/// Delegate matching <see cref="RaviaGpuSurface.TryCreateWithReport"/> for deterministic fault injection in tests.
/// </summary>
internal delegate RaviaStatus MacOsSurfaceCreateWithReportDelegate(
    in RaviaSurfaceDesc desc,
    Span<RaviaAdapterAttemptInfo> attemptsOut,
    out RaviaGpuSelectionReport report,
    out RaviaGpuSurface? surface);

/// <summary>
/// Production and fault-injectable <see cref="IRendererStartupProbe"/> for macOS desktop windows (<c>M14</c> <c>D7b</c>).
/// Consumes <see cref="RaviaGpuSurface.TryCreateWithReport"/>, <see cref="RaviaSoftwareRenderer.TryCreate"/>,
/// and <see cref="MacOsWindowBackend.CreateCpuBitmapPresenter"/>, retaining <c>A7b</c> native adapter-attempt
/// details on failure and deterministically disposing any unclaimed handles on partial failure.
/// </summary>
internal sealed class MacOsRendererStartupProbe : IRendererStartupProbe, IDisposable
{
    private const uint WgpuDeviceTypeCpu = 4u;

    private readonly MacOsWindowBackend? _backend;
    private readonly Func<bool>? _hasMetalLayer;
    private readonly Func<nint>? _getNativeSurfaceHandle;
    private readonly Func<MacOsCpuBitmapPresenter>? _createCpuPresenter;
    private readonly WindowOptions _options;
    private readonly ViewportMetrics _initialMetrics;
    private readonly bool _isSoftwareCompiled;
    private readonly int _maxHardwareAttempts;
    private readonly MacOsSurfaceCreateWithReportDelegate? _surfaceFactory;
    private readonly Func<int, bool, RaviaStartupProbeOutcome>? _hardwareAttempt;
    private readonly Func<RaviaStartupProbeOutcome>? _systemSoftwareAttempt;
    private readonly Func<uint, uint, ulong, RaviaStartupProbeOutcome>? _builtInCpuAttempt;
    private readonly Func<uint, uint, float, RaviaStartupProbeOutcome>? _presenterAttempt;
    private readonly Action? _disposeUnclaimed;

    private RaviaGpuSurface? _surface;
    private RaviaSoftwareRenderer? _softwareRenderer;
    private MacOsCpuBitmapPresenter? _cpuPresenter;
    private RaviaGpuSelectionReport _lastGpuReport;
    private bool _disposed;

    public MacOsRendererStartupProbe(
        MacOsWindowBackend backend,
        WindowOptions options,
        ViewportMetrics initialMetrics)
        : this(
            backend,
            options,
            initialMetrics,
            surfaceFactory: null,
            presenterOverride: null,
            softwareCompiledOverride: null)
    {
    }

    internal MacOsRendererStartupProbe(
        MacOsWindowBackend backend,
        WindowOptions options,
        ViewportMetrics initialMetrics,
        MacOsSurfaceCreateWithReportDelegate? surfaceFactory,
        Func<uint, uint, float, RaviaStartupProbeOutcome>? presenterOverride = null,
        bool? softwareCompiledOverride = null)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _backend = backend;
        _hasMetalLayer = () => backend.HasMetalLayer;
        _getNativeSurfaceHandle = () => backend.NativeSurfaceHandle;
        _createCpuPresenter = backend.CreateCpuBitmapPresenter;
        _options = options;
        _initialMetrics = initialMetrics;
        _surfaceFactory = surfaceFactory ?? RaviaGpuSurface.TryCreateWithReport;
        _presenterAttempt = presenterOverride;
        _isSoftwareCompiled = softwareCompiledOverride ?? RaviaApp.QueryIsSoftwareCompiledSafe();
        _maxHardwareAttempts = 1;
    }

    internal MacOsRendererStartupProbe(
        WindowOptions options,
        ViewportMetrics initialMetrics,
        Func<bool> hasMetalLayer,
        Func<nint> getNativeSurfaceHandle,
        Func<MacOsCpuBitmapPresenter> createCpuPresenter,
        MacOsSurfaceCreateWithReportDelegate? surfaceFactory = null,
        Func<uint, uint, float, RaviaStartupProbeOutcome>? presenterOverride = null,
        bool? softwareCompiledOverride = null)
    {
        ArgumentNullException.ThrowIfNull(hasMetalLayer);
        ArgumentNullException.ThrowIfNull(getNativeSurfaceHandle);
        ArgumentNullException.ThrowIfNull(createCpuPresenter);
        _hasMetalLayer = hasMetalLayer;
        _getNativeSurfaceHandle = getNativeSurfaceHandle;
        _createCpuPresenter = createCpuPresenter;
        _options = options;
        _initialMetrics = initialMetrics;
        _surfaceFactory = surfaceFactory ?? RaviaGpuSurface.TryCreateWithReport;
        _presenterAttempt = presenterOverride;
        _isSoftwareCompiled = softwareCompiledOverride ?? RaviaApp.QueryIsSoftwareCompiledSafe();
        _maxHardwareAttempts = 1;
    }

    internal MacOsRendererStartupProbe(
        bool isSoftwareCompiled,
        int maxHardwareAttempts,
        Func<int, bool, RaviaStartupProbeOutcome> hardwareAttempt,
        Func<RaviaStartupProbeOutcome> systemSoftwareAttempt,
        Func<uint, uint, ulong, RaviaStartupProbeOutcome> builtInCpuAttempt,
        Func<uint, uint, float, RaviaStartupProbeOutcome> presenterAttempt,
        Action? disposeUnclaimed = null)
    {
        ArgumentNullException.ThrowIfNull(hardwareAttempt);
        ArgumentNullException.ThrowIfNull(systemSoftwareAttempt);
        ArgumentNullException.ThrowIfNull(builtInCpuAttempt);
        ArgumentNullException.ThrowIfNull(presenterAttempt);

        _isSoftwareCompiled = isSoftwareCompiled;
        _maxHardwareAttempts = Math.Clamp(maxHardwareAttempts, 1, RaviaRendererSelector.MaxHardwareAttemptsCap);
        _hardwareAttempt = hardwareAttempt;
        _systemSoftwareAttempt = systemSoftwareAttempt;
        _builtInCpuAttempt = builtInCpuAttempt;
        _presenterAttempt = presenterAttempt;
        _disposeUnclaimed = disposeUnclaimed;
    }

    public bool IsSoftwareCompiled => _isSoftwareCompiled;

    public int MaxHardwareAttempts => _maxHardwareAttempts;

    public RaviaGpuSelectionReport LastGpuReport => _lastGpuReport;

    internal bool HasUnclaimedResources =>
        _surface is not null || _softwareRenderer is not null || _cpuPresenter is not null;

    public RaviaStartupProbeOutcome TryCreateHardware(int attemptIndex, bool disallowSystemSoftwareAdapter)
    {
        if (_hardwareAttempt is not null)
        {
            return _hardwareAttempt(attemptIndex, disallowSystemSoftwareAdapter);
        }

        if (_hasMetalLayer is null || !_hasMetalLayer())
        {
            return RaviaStartupProbeOutcome.Fail(
                RaviaRendererBackendKind.HardwareGpu,
                RaviaRendererFailureStage.SurfaceCreation,
                RaviaStatus.InvalidHandle,
                "Metal layer not active.");
        }

        RaviaSurfaceFlags flags = MacOsMaterialPolicy.ResolveSurfaceFlags(_options.EnableEdr, edrCapabilityEnabled: true);
        if (disallowSystemSoftwareAdapter)
        {
            flags |= RaviaSurfaceFlags.DisallowSystemSoftwareAdapter;
        }

        return TryCreateGpuSurface(flags, isSystemSoftwareProbe: false);
    }

    public RaviaStartupProbeOutcome TryCreateSystemSoftware()
    {
        if (_systemSoftwareAttempt is not null)
        {
            return _systemSoftwareAttempt();
        }

        if (_hasMetalLayer is null || !_hasMetalLayer())
        {
            return RaviaStartupProbeOutcome.Fail(
                RaviaRendererBackendKind.SystemSoftwareGpu,
                RaviaRendererFailureStage.SurfaceCreation,
                RaviaStatus.InvalidHandle,
                "Metal layer not active.",
                isFallbackAdapter: true);
        }

        RaviaSurfaceFlags flags =
            (MacOsMaterialPolicy.ResolveSurfaceFlags(_options.EnableEdr, edrCapabilityEnabled: true) &
             ~RaviaSurfaceFlags.DisallowSystemSoftwareAdapter) |
            RaviaSurfaceFlags.ForceSystemSoftwareAdapter;

        return TryCreateGpuSurface(flags, isSystemSoftwareProbe: true);
    }

    public RaviaStartupProbeOutcome TryCreateBuiltInCpu(
        uint physicalWidth,
        uint physicalHeight,
        ulong maxImageCacheBytes)
    {
        if (_builtInCpuAttempt is not null)
        {
            return _builtInCpuAttempt(physicalWidth, physicalHeight, maxImageCacheBytes);
        }

        // Release any previously created/rejected GPU surface immediately before allocating CPU backing.
        DisposeUnclaimedSurface();
        DisposeUnclaimedSoftware();

        if (!_isSoftwareCompiled)
        {
            return RaviaStartupProbeOutcome.Fail(
                RaviaRendererBackendKind.BuiltInCpu,
                RaviaRendererFailureStage.UnsupportedMode,
                RaviaStatus.Unsupported,
                "Built-in CPU software renderer is not compiled into this build.");
        }

        var opts = new RaviaSoftwareRendererOptions
        {
            Width = physicalWidth,
            Height = physicalHeight,
            PreferredFormat = RaviaCpuPixelFormat.Bgra8Premul,
            Flags = 0u,
            MaxImageCacheBytes = maxImageCacheBytes > 0UL
                ? maxImageCacheBytes
                : CpuPixelBufferBounds.DefaultImageCacheBytes,
        };

        RaviaStatus status = RaviaSoftwareRenderer.TryCreate(in opts, out RaviaSoftwareRenderer? software);
        if (status != RaviaStatus.Ok || software is null)
        {
            RaviaRendererFailureStage stage = status == RaviaStatus.Unsupported
                ? RaviaRendererFailureStage.UnsupportedMode
                : RaviaRendererFailureStage.SoftwareInit;
            return RaviaStartupProbeOutcome.Fail(
                RaviaRendererBackendKind.BuiltInCpu,
                stage,
                status,
                $"ravia_software_create failed ({status}).");
        }

        _softwareRenderer = software;
        return RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu);
    }

    public RaviaStartupProbeOutcome TryCreateCpuPresenter(
        uint physicalWidth,
        uint physicalHeight,
        float dpiScale)
    {
        if (_presenterAttempt is not null)
        {
            return _presenterAttempt(physicalWidth, physicalHeight, dpiScale);
        }

        DisposeUnclaimedPresenter();

        if (_createCpuPresenter is null)
        {
            return RaviaStartupProbeOutcome.Fail(
                RaviaRendererBackendKind.BuiltInCpu,
                RaviaRendererFailureStage.PresenterInit,
                RaviaStatus.InvalidHandle,
                "macOS window backend unavailable for CPU presentation.");
        }

        MacOsCpuBitmapPresenter? presenter = null;
        try
        {
            presenter = _createCpuPresenter();
            if (presenter.PresentedWidth != physicalWidth ||
                presenter.PresentedHeight != physicalHeight ||
                MathF.Abs(presenter.DpiScale - dpiScale) > 0.001f)
            {
                presenter.Resize(physicalWidth, physicalHeight, dpiScale);
            }

            _cpuPresenter = presenter;
            return RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu);
        }
        catch (Exception ex)
        {
            presenter?.Dispose();
            return RaviaStartupProbeOutcome.Fail(
                RaviaRendererBackendKind.BuiltInCpu,
                RaviaRendererFailureStage.PresenterInit,
                RaviaStatus.RenderFailed,
                ex.Message);
        }
    }

    public MacOsWindowRendererSession TakeSession(
        RaviaGpuContext gpuContext,
        in RaviaRendererSelectionResult selection,
        float initialDpiScale)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(gpuContext);
        if (!selection.Succeeded)
        {
            throw new InvalidOperationException("Cannot take a renderer session from a failed selection result.");
        }

        if (selection.RendererInfo.ActiveBackend == RaviaRendererBackendKind.BuiltInCpu)
        {
            if (_softwareRenderer is null || _cpuPresenter is null)
            {
                throw new InvalidOperationException("Built-in CPU renderer and macOS bitmap presenter must both be initialized before TakeSession.");
            }

            DisposeUnclaimedSurface();
            RaviaSoftwareRenderer software = _softwareRenderer;
            MacOsCpuBitmapPresenter presenter = _cpuPresenter;
            _softwareRenderer = null;
            _cpuPresenter = null;

            var cpuRenderer = new CpuFrameRenderer(
                gpuContext,
                software,
                presenter,
                selection.RendererInfo,
                initialDpiScale,
                ownsProducer: false,
                ownsPresenter: false);

            return new MacOsWindowRendererSession(
                selection,
                gpuSurface: null,
                software,
                presenter,
                cpuRenderer);
        }

        if (_surface is null)
        {
            throw new InvalidOperationException("GPU swapchain surface must be initialized before TakeSession.");
        }

        DisposeUnclaimedPresenter();
        DisposeUnclaimedSoftware();
        RaviaGpuSurface surface = _surface;
        _surface = null;

        surface.SetImageCacheBudget(_options.MaxImageCacheBytes);
        surface.SetViewportBudget(_options.MaxViewportBytes);
        surface.SetVideoBudget(_options.MaxVideoBytes);

        var gpuRenderer = new RaviaApp.SurfaceFrameRenderer(gpuContext, surface, selection.RendererInfo);
        return new MacOsWindowRendererSession(
            selection,
            surface,
            softwareRenderer: null,
            cpuPresenter: null,
            gpuRenderer);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DisposeUnclaimedPresenter();
        DisposeUnclaimedSoftware();
        DisposeUnclaimedSurface();
        _disposeUnclaimed?.Invoke();
    }

    internal static bool IsFallbackGpuReport(
        in RaviaGpuSelectionReport report,
        ReadOnlySpan<RaviaAdapterAttemptInfo> nativeAttempts)
    {
        if (report.SelectedBackend == RaviaRendererBackendKind.SystemSoftwareGpu ||
            report.SelectedWgpuDeviceType == WgpuDeviceTypeCpu)
        {
            return true;
        }

        int count = Math.Min((int)report.AttemptCount, nativeAttempts.Length);
        for (int i = 0; i < count; i++)
        {
            RaviaAdapterAttemptFlags flags = nativeAttempts[i].Flags;
            if ((flags & RaviaAdapterAttemptFlags.Succeeded) != 0 &&
                (flags & RaviaAdapterAttemptFlags.FallbackAdapter) != 0)
            {
                return true;
            }
        }

        return false;
    }

    internal static string FormatNativeFailureDetail(
        in RaviaGpuSelectionReport report,
        ReadOnlySpan<RaviaAdapterAttemptInfo> nativeAttempts,
        RaviaStatus status)
    {
        int count = Math.Min((int)report.AttemptCount, nativeAttempts.Length);
        if (count <= 0)
        {
            return $"Native GPU probe failed ({report.TerminalFailureStage}, status={status}).";
        }

        var sb = new StringBuilder(192);
        sb.Append("Native GPU attempts (")
            .Append(report.AttemptCount.ToString(CultureInfo.InvariantCulture))
            .Append("): ");
        for (int i = 0; i < count; i++)
        {
            if (i > 0)
            {
                sb.Append("; ");
            }

            RaviaAdapterAttemptInfo attempt = nativeAttempts[i];
            sb.Append('#').Append(attempt.AttemptIndex.ToString(CultureInfo.InvariantCulture))
                .Append(' ').Append((RaviaRendererBackendKind)attempt.BackendKind)
                .Append(" stage=").Append((RaviaRendererFailureStage)attempt.FailureStage)
                .Append(" status=").Append(attempt.Status)
                .Append(" devType=").Append(attempt.WgpuDeviceType.ToString(CultureInfo.InvariantCulture));
            if (attempt.VendorId != 0 || attempt.DeviceId != 0)
            {
                sb.Append(" pci=0x").Append(attempt.VendorId.ToString("X4", CultureInfo.InvariantCulture))
                    .Append(":0x").Append(attempt.DeviceId.ToString("X4", CultureInfo.InvariantCulture));
            }

            if ((attempt.Flags & RaviaAdapterAttemptFlags.FallbackAdapter) != 0)
            {
                sb.Append(" [fallback]");
            }
        }

        return sb.ToString();
    }

    private RaviaStartupProbeOutcome TryCreateGpuSurface(RaviaSurfaceFlags flags, bool isSystemSoftwareProbe)
    {
        var desc = new RaviaSurfaceDesc
        {
            NativeHandlePrimary = _getNativeSurfaceHandle!(),
            NativeHandleSecondary = 0,
            Kind = _backend?.SurfaceKind ?? RaviaSurfaceKind.CoreAnimationLayer,
            PresentMode = RaviaPresentMode.FifoVsync,
            PhysicalWidth = _initialMetrics.PhysicalWidth,
            PhysicalHeight = _initialMetrics.PhysicalHeight,
            DpiScale = _initialMetrics.DpiScale,
            Flags = flags,
        };

        Span<RaviaAdapterAttemptInfo> nativeAttempts = stackalloc RaviaAdapterAttemptInfo[RaviaRendererSelector.MaxTotalAttempts];
        RaviaStatus status;
        RaviaGpuSelectionReport report;
        RaviaGpuSurface? surface;
        if (_backend is not null)
        {
            using (_backend.EnterAutoreleasePool())
            {
                status = _surfaceFactory!(in desc, nativeAttempts, out report, out surface);
            }
        }
        else
        {
            status = _surfaceFactory!(in desc, nativeAttempts, out report, out surface);
        }

        _lastGpuReport = report;
        if (status == RaviaStatus.Ok && surface is not null)
        {
            DisposeUnclaimedSurface();
            _surface = surface;
            bool isFallback = isSystemSoftwareProbe || IsFallbackGpuReport(in report, nativeAttempts);
            return RaviaStartupProbeOutcome.Ok(
                isFallback ? RaviaRendererBackendKind.SystemSoftwareGpu : RaviaRendererBackendKind.HardwareGpu,
                adapterName: isFallback ? "System Software GPU" : "Metal GPU",
                isFallbackAdapter: isFallback);
        }

        surface?.Dispose();
        RaviaRendererFailureStage stage = report.TerminalFailureStage != RaviaRendererFailureStage.None
            ? report.TerminalFailureStage
            : RaviaRendererFailureStage.SurfaceCreation;
        string detail = FormatNativeFailureDetail(in report, nativeAttempts, status);
        return RaviaStartupProbeOutcome.Fail(
            isSystemSoftwareProbe ? RaviaRendererBackendKind.SystemSoftwareGpu : RaviaRendererBackendKind.HardwareGpu,
            stage,
            status,
            detail,
            isFallbackAdapter: isSystemSoftwareProbe);
    }

    private void DisposeUnclaimedPresenter()
    {
        if (_cpuPresenter is not null)
        {
            _cpuPresenter.Dispose();
            _cpuPresenter = null;
        }
    }

    private void DisposeUnclaimedSoftware()
    {
        if (_softwareRenderer is not null)
        {
            _softwareRenderer.Dispose();
            _softwareRenderer = null;
        }
    }

    private void DisposeUnclaimedSurface()
    {
        if (_surface is not null)
        {
            _surface.Dispose();
            _surface = null;
        }
    }
}
