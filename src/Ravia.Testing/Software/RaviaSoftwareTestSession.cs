using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Testing;

/// <summary>
/// Standard xUnit <c>[Trait]</c> constants separating CPU-only suites (zero <c>wgpu</c> / adapter dependency)
/// from GPU-required and CPU-vs-GPU parity suites (<c>M14</c> <c>E7a</c>).
/// </summary>
public static class RaviaTestTraits
{
    /// <summary>Trait category key (<c>"RendererBackend"</c>).</summary>
    public const string BackendCategory = "RendererBackend";

    /// <summary>CPU-only tests that never initialize <c>wgpu</c> or require a graphics adapter.</summary>
    public const string CpuOnly = "CpuOnly";

    /// <summary>Tests requiring a live headless GPU renderer (<c>wgpu</c>).</summary>
    public const string GpuRequired = "GpuRequired";

    /// <summary>Tests comparing live GPU reference output against CPU software rendering output.</summary>
    public const string CpuGpuParity = "CpuGpuParity";
}

/// <summary>
/// Deterministic result of simulating <c>M14</c> <c>SW1</c> startup renderer selection over an
/// <see cref="IRendererStartupProbe"/>.
/// </summary>
/// <param name="Succeeded">True when a permitted backend (and CPU presenter when applicable) started cleanly.</param>
/// <param name="Resolution">Resolved renderer policy from <see cref="RaviaRendererPolicyResolver"/>.</param>
/// <param name="RendererInfo">Resulting active renderer metadata snapshot.</param>
/// <param name="Attempts">Ordered bounded startup attempts recorded during selection.</param>
/// <param name="Failure">Structured terminal failure info when <paramref name="Succeeded"/> is <c>false</c>, or <c>null</c>.</param>
/// <param name="WgpuProbeInvoked">True when any hardware or system-software <c>wgpu</c> probe method was called.</param>
public sealed record RendererStartupSimulationResult(
    bool Succeeded,
    RaviaRendererResolution Resolution,
    RaviaRendererInfo RendererInfo,
    IReadOnlyList<RaviaRendererAttemptRecord> Attempts,
    RaviaRendererFailureInfo? Failure,
    bool WgpuProbeInvoked);

/// <summary>
/// Non-throwing result returned by <see cref="RaviaSoftwareTestSession.RunCpuGpuParityAsync{TScene}"/> pairing
/// GPU and CPU renderer identities, startup attempts, layout parity, and pixel parity reports.
/// </summary>
/// <param name="GpuInfo">Active GPU host <see cref="RaviaRendererInfo"/>.</param>
/// <param name="CpuInfo">Active CPU host <see cref="RaviaRendererInfo"/>.</param>
/// <param name="GpuAttempts">GPU host startup attempts.</param>
/// <param name="CpuAttempts">CPU host startup attempts.</param>
/// <param name="LayoutReport">Lockstep <see cref="LayoutParityReport"/> verifying <c>0</c> layout-rect drift.</param>
/// <param name="PixelReport">Evaluated <see cref="PixelParityReport"/> (callers may inspect or call <see cref="PixelParityReport.ThrowIfFailed"/>).</param>
public sealed record CpuGpuComparisonSessionResult(
    RaviaRendererInfo GpuInfo,
    RaviaRendererInfo CpuInfo,
    IReadOnlyList<RaviaRendererAttemptRecord> GpuAttempts,
    IReadOnlyList<RaviaRendererAttemptRecord> CpuAttempts,
    LayoutParityReport LayoutReport,
    PixelParityReport PixelReport);

/// <summary>
/// Deterministic startup-selection simulator and paired CPU-vs-GPU test session runner (<c>M14</c> <c>E7a</c>).
/// </summary>
public static class RaviaSoftwareTestSession
{
    private const int MaxHardwareAttemptCap = 8;

    /// <summary>
    /// Simulates the complete <c>M14</c> <c>SW1</c> startup selection state machine against <paramref name="probe"/>
    /// across all modes (<see cref="RaviaRendererMode.Auto"/>, <see cref="RaviaRendererMode.HardwareOnly"/>,
    /// <see cref="RaviaRendererMode.SoftwareOnly"/>), <c>RAVIA_RENDERER</c> overrides, and system-software adapter
    /// preferences without touching real OS graphics drivers.
    /// </summary>
    public static RendererStartupSimulationResult SimulateStartup(
        RaviaRendererMode requestedMode,
        IRendererStartupProbe probe,
        uint physicalWidth = 960u,
        uint physicalHeight = 620u,
        float dpiScale = 1f,
        string? environmentOverride = null,
        bool forceSystemSoftwareAdapter = false,
        ulong maxImageCacheBytes = CpuPixelBufferBounds.DefaultImageCacheBytes)
    {
        ArgumentNullException.ThrowIfNull(probe);
        if (!float.IsFinite(dpiScale) || dpiScale <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(dpiScale), "dpiScale must be finite and positive.");
        }

        RaviaRendererResolution resolution = RaviaRendererPolicyResolver.Resolve(
            requestedMode,
            environmentOverride,
            forceSystemSoftwareAdapter);
        var attempts = new List<RaviaRendererAttemptRecord>(10);

        if (resolution.EffectiveMode == RaviaRendererMode.SoftwareOnly)
        {
            return RunBuiltInCpuStartup(
                probe,
                resolution,
                physicalWidth,
                physicalHeight,
                dpiScale,
                maxImageCacheBytes,
                attempts,
                lastGpuFailureStage: RaviaRendererFailureStage.None,
                fromAutoFallback: false,
                wgpuProbeInvoked: false);
        }

        if (resolution.EffectiveMode == RaviaRendererMode.HardwareOnly)
        {
            return RunHardwareOnlyStartup(probe, resolution, attempts);
        }

        // Auto mode
        if (resolution.PreferSystemSoftwareAdapter)
        {
            RaviaStartupProbeOutcome sysOut = probe.TryCreateSystemSoftware();
            RaviaRendererFailureStage sysStage = sysOut.Succeeded
                ? RaviaRendererFailureStage.None
                : (sysOut.FailureStage != RaviaRendererFailureStage.None
                    ? sysOut.FailureStage
                    : RaviaRendererFailureStage.AdapterEnumeration);
            attempts.Add(new RaviaRendererAttemptRecord(
                AttemptIndex: (uint)attempts.Count,
                BackendKind: RaviaRendererBackendKind.SystemSoftwareGpu,
                FailureStage: sysStage,
                StatusCode: (uint)sysOut.Status,
                Succeeded: sysOut.Succeeded,
                IsFallbackAdapter: true));

            if (sysOut.Succeeded)
            {
                return new RendererStartupSimulationResult(
                    Succeeded: true,
                    Resolution: resolution,
                    RendererInfo: new RaviaRendererInfo(
                        RequestedMode: resolution.RequestedMode,
                        ActiveBackend: RaviaRendererBackendKind.SystemSoftwareGpu,
                        ActiveCapabilities: RenderCapabilities.AllGpu,
                        SoftwareCompiled: probe.IsSoftwareCompiled,
                        WgpuInitialized: true,
                        PreferSystemSoftwareAdapter: true,
                        IgnoredEnvironmentOverride: resolution.IgnoredEnvironmentOverride,
                        LastFailureStage: RaviaRendererFailureStage.None,
                        AdapterName: sysOut.AdapterName),
                    Attempts: attempts,
                    Failure: null,
                    WgpuProbeInvoked: true);
            }

            // Auto + PreferSystemSoftwareAdapter: do NOT retry TryCreateHardware; fall directly to BuiltInCpu.
            return RunBuiltInCpuStartup(
                probe,
                resolution,
                physicalWidth,
                physicalHeight,
                dpiScale,
                maxImageCacheBytes,
                attempts,
                lastGpuFailureStage: sysStage,
                fromAutoFallback: true,
                wgpuProbeInvoked: true);
        }

        // Auto normal: hardware attempts -> system software GPU -> built-in CPU + presenter.
        int maxHw = Math.Clamp(probe.MaxHardwareAttempts, 1, MaxHardwareAttemptCap);
        RaviaRendererFailureStage lastStage = RaviaRendererFailureStage.None;
        for (int i = 0; i < maxHw; i++)
        {
            RaviaStartupProbeOutcome hwOut = probe.TryCreateHardware(i, disallowSystemSoftwareAdapter: false);
            RaviaRendererFailureStage stage = hwOut.Succeeded
                ? RaviaRendererFailureStage.None
                : (hwOut.FailureStage != RaviaRendererFailureStage.None
                    ? hwOut.FailureStage
                    : RaviaRendererFailureStage.AdapterEnumeration);
            attempts.Add(new RaviaRendererAttemptRecord(
                AttemptIndex: (uint)attempts.Count,
                BackendKind: RaviaRendererBackendKind.HardwareGpu,
                FailureStage: stage,
                StatusCode: (uint)hwOut.Status,
                Succeeded: hwOut.Succeeded,
                IsFallbackAdapter: hwOut.IsFallbackAdapter));

            if (hwOut.Succeeded)
            {
                return new RendererStartupSimulationResult(
                    Succeeded: true,
                    Resolution: resolution,
                    RendererInfo: new RaviaRendererInfo(
                        RequestedMode: resolution.RequestedMode,
                        ActiveBackend: RaviaRendererBackendKind.HardwareGpu,
                        ActiveCapabilities: RenderCapabilities.AllGpu,
                        SoftwareCompiled: probe.IsSoftwareCompiled,
                        WgpuInitialized: true,
                        PreferSystemSoftwareAdapter: false,
                        IgnoredEnvironmentOverride: resolution.IgnoredEnvironmentOverride,
                        LastFailureStage: lastStage,
                        AdapterName: hwOut.AdapterName),
                    Attempts: attempts,
                    Failure: null,
                    WgpuProbeInvoked: true);
            }

            lastStage = stage;
        }

        RaviaStartupProbeOutcome fallbackSysOut = probe.TryCreateSystemSoftware();
        RaviaRendererFailureStage fallbackSysStage = fallbackSysOut.Succeeded
            ? RaviaRendererFailureStage.None
            : (fallbackSysOut.FailureStage != RaviaRendererFailureStage.None
                ? fallbackSysOut.FailureStage
                : RaviaRendererFailureStage.AdapterEnumeration);
        attempts.Add(new RaviaRendererAttemptRecord(
            AttemptIndex: (uint)attempts.Count,
            BackendKind: RaviaRendererBackendKind.SystemSoftwareGpu,
            FailureStage: fallbackSysStage,
            StatusCode: (uint)fallbackSysOut.Status,
            Succeeded: fallbackSysOut.Succeeded,
            IsFallbackAdapter: true));

        if (fallbackSysOut.Succeeded)
        {
            return new RendererStartupSimulationResult(
                Succeeded: true,
                Resolution: resolution,
                RendererInfo: new RaviaRendererInfo(
                    RequestedMode: resolution.RequestedMode,
                    ActiveBackend: RaviaRendererBackendKind.SystemSoftwareGpu,
                    ActiveCapabilities: RenderCapabilities.AllGpu,
                    SoftwareCompiled: probe.IsSoftwareCompiled,
                    WgpuInitialized: true,
                    PreferSystemSoftwareAdapter: false,
                    IgnoredEnvironmentOverride: resolution.IgnoredEnvironmentOverride,
                    LastFailureStage: lastStage,
                    AdapterName: fallbackSysOut.AdapterName),
                Attempts: attempts,
                Failure: null,
                WgpuProbeInvoked: true);
        }

        lastStage = fallbackSysStage;
        return RunBuiltInCpuStartup(
            probe,
            resolution,
            physicalWidth,
            physicalHeight,
            dpiScale,
            maxImageCacheBytes,
            attempts,
            lastGpuFailureStage: lastStage,
            fromAutoFallback: true,
            wgpuProbeInvoked: true);
    }

    /// <summary>
    /// Runs <paramref name="sceneFactory"/> side by side in eagerly activated <see cref="RaviaRendererMode.HardwareOnly"/>
    /// and <see cref="RaviaRendererMode.SoftwareOnly"/> hosts with bundled <see cref="RaviaGoldenFont"/>, returning
    /// layout and pixel parity reports without throwing on pixel mismatch (callers may inspect or call
    /// <see cref="PixelParityReport.ThrowIfFailed"/>).
    /// </summary>
    public static async Task<CpuGpuComparisonSessionResult> RunCpuGpuParityAsync<TScene>(
        Func<TScene> sceneFactory,
        float logicalWidth = 960f,
        float logicalHeight = 620f,
        float dpiScale = 1f,
        PixelParityBudget? budget = null,
        Func<uint, uint, ICpuPixelProducer>? cpuPixelProducerFactory = null,
        bool autoCollectGpuFxExclusions = true,
        Func<RaviaTestHost<TScene>, CancellationToken, Task>? prepareSceneAsync = null,
        CancellationToken ct = default)
        where TScene : RaviaComponent
    {
        ArgumentNullException.ThrowIfNull(sceneFactory);
        if (!float.IsFinite(logicalWidth) || logicalWidth <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(logicalWidth), "logicalWidth must be finite and positive.");
        }

        if (!float.IsFinite(logicalHeight) || logicalHeight <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(logicalHeight), "logicalHeight must be finite and positive.");
        }

        if (!float.IsFinite(dpiScale) || dpiScale <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(dpiScale), "dpiScale must be finite and positive.");
        }

        ct.ThrowIfCancellationRequested();

        using RaviaTestHost<TScene> gpuHost = RaviaTestHost.CreateHardwareOnly(
            sceneFactory(),
            logicalWidth,
            logicalHeight,
            dpiScale,
            useDeterministicTestFont: true,
            eagerActivate: true);
        using RaviaTestHost<TScene> cpuHost = RaviaTestHost.CreateSoftwareOnly(
            sceneFactory(),
            logicalWidth,
            logicalHeight,
            dpiScale,
            cpuPixelProducerFactory: cpuPixelProducerFactory,
            useDeterministicTestFont: true,
            eagerActivate: true);

        if (prepareSceneAsync is not null)
        {
            await prepareSceneAsync(gpuHost, ct).ConfigureAwait(false);
            await prepareSceneAsync(cpuHost, ct).ConfigureAwait(false);
        }

        _ = gpuHost.PumpAndSettle(new SettleOptions { ThrowOnTimeout = false }, ct);
        _ = cpuHost.PumpAndSettle(new SettleOptions { ThrowOnTimeout = false }, ct);

        RgbaImage gpuImage = await gpuHost.CaptureScreenshotAsync(ct).ConfigureAwait(false);
        RgbaImage cpuImage = await cpuHost.CaptureScreenshotAsync(ct).ConfigureAwait(false);
        UiTreeSnapshot gpuTree = gpuHost.GetTree();
        UiTreeSnapshot cpuTree = cpuHost.GetTree();

        PixelParityBudget effectiveBudget = budget ?? PixelParityBudget.Sw3Default;
        if (autoCollectGpuFxExclusions)
        {
            IReadOnlyList<ParityExclusionRegion> autoExclusions =
                CpuGpuParityComparer.CollectGpuOnlyFxExclusions(gpuHost.Arena, gpuTree);
            if (autoExclusions.Count > 0)
            {
                var merged = new List<ParityExclusionRegion>(
                    (effectiveBudget.ExclusionRegions?.Count ?? 0) + autoExclusions.Count);
                if (effectiveBudget.ExclusionRegions is not null)
                {
                    merged.AddRange(effectiveBudget.ExclusionRegions);
                }

                merged.AddRange(autoExclusions);
                effectiveBudget = effectiveBudget with { ExclusionRegions = merged };
            }
        }

        LayoutParityReport layoutReport = LayoutParityComparer.Compare(gpuTree, cpuTree, maxRectDriftPx: 0f);
        PixelParityReport pixelReport = CpuGpuParityComparer.Compare(gpuImage, cpuImage, effectiveBudget, dpiScale);

        return new CpuGpuComparisonSessionResult(
            GpuInfo: gpuHost.RendererInfo,
            CpuInfo: cpuHost.RendererInfo,
            GpuAttempts: [.. gpuHost.RendererStartupAttempts],
            CpuAttempts: [.. cpuHost.RendererStartupAttempts],
            LayoutReport: layoutReport,
            PixelReport: pixelReport);
    }

    private static RendererStartupSimulationResult RunHardwareOnlyStartup(
        IRendererStartupProbe probe,
        RaviaRendererResolution resolution,
        List<RaviaRendererAttemptRecord> attempts)
    {
        int maxHw = Math.Clamp(probe.MaxHardwareAttempts, 1, MaxHardwareAttemptCap);
        RaviaRendererFailureStage lastStage = RaviaRendererFailureStage.AdapterEnumeration;
        RaviaStatus lastStatus = RaviaStatus.GpuInitFailed;
        string? lastDetail = null;

        for (int i = 0; i < maxHw; i++)
        {
            RaviaStartupProbeOutcome hwOut = probe.TryCreateHardware(i, disallowSystemSoftwareAdapter: true);
            RaviaRendererFailureStage stage = hwOut.Succeeded
                ? RaviaRendererFailureStage.None
                : (hwOut.FailureStage != RaviaRendererFailureStage.None
                    ? hwOut.FailureStage
                    : RaviaRendererFailureStage.AdapterEnumeration);
            attempts.Add(new RaviaRendererAttemptRecord(
                AttemptIndex: (uint)attempts.Count,
                BackendKind: RaviaRendererBackendKind.HardwareGpu,
                FailureStage: stage,
                StatusCode: (uint)hwOut.Status,
                Succeeded: hwOut.Succeeded,
                IsFallbackAdapter: hwOut.IsFallbackAdapter));

            if (hwOut.Succeeded)
            {
                return new RendererStartupSimulationResult(
                    Succeeded: true,
                    Resolution: resolution,
                    RendererInfo: new RaviaRendererInfo(
                        RequestedMode: resolution.RequestedMode,
                        ActiveBackend: RaviaRendererBackendKind.HardwareGpu,
                        ActiveCapabilities: RenderCapabilities.AllGpu,
                        SoftwareCompiled: probe.IsSoftwareCompiled,
                        WgpuInitialized: true,
                        PreferSystemSoftwareAdapter: false,
                        IgnoredEnvironmentOverride: resolution.IgnoredEnvironmentOverride,
                        LastFailureStage: i > 0 ? lastStage : RaviaRendererFailureStage.None,
                        AdapterName: hwOut.AdapterName),
                    Attempts: attempts,
                    Failure: null,
                    WgpuProbeInvoked: true);
            }

            lastStage = stage;
            lastStatus = hwOut.Status;
            lastDetail = hwOut.Detail;
        }

        var failure = new RaviaRendererFailureInfo(
            RequestedMode: resolution.RequestedMode,
            FailureStage: lastStage,
            StatusCode: (uint)lastStatus,
            AttemptCount: attempts.Count,
            Summary: "HardwareOnly GPU initialization failed across all permitted hardware adapter attempts.",
            Detail: lastDetail);
        return new RendererStartupSimulationResult(
            Succeeded: false,
            Resolution: resolution,
            RendererInfo: new RaviaRendererInfo(
                RequestedMode: resolution.RequestedMode,
                ActiveBackend: RaviaRendererBackendKind.Unknown,
                ActiveCapabilities: RenderCapabilities.None,
                SoftwareCompiled: probe.IsSoftwareCompiled,
                WgpuInitialized: false,
                PreferSystemSoftwareAdapter: false,
                IgnoredEnvironmentOverride: resolution.IgnoredEnvironmentOverride,
                LastFailureStage: lastStage),
            Attempts: attempts,
            Failure: failure,
            WgpuProbeInvoked: true);
    }

    private static RendererStartupSimulationResult RunBuiltInCpuStartup(
        IRendererStartupProbe probe,
        RaviaRendererResolution resolution,
        uint physicalWidth,
        uint physicalHeight,
        float dpiScale,
        ulong maxImageCacheBytes,
        List<RaviaRendererAttemptRecord> attempts,
        RaviaRendererFailureStage lastGpuFailureStage,
        bool fromAutoFallback,
        bool wgpuProbeInvoked)
    {
        if (!probe.IsSoftwareCompiled)
        {
            attempts.Add(new RaviaRendererAttemptRecord(
                AttemptIndex: (uint)attempts.Count,
                BackendKind: RaviaRendererBackendKind.BuiltInCpu,
                FailureStage: RaviaRendererFailureStage.UnsupportedMode,
                StatusCode: (uint)RaviaStatus.Unsupported,
                Succeeded: false));

            RaviaRendererFailureStage terminalStage = fromAutoFallback
                ? RaviaRendererFailureStage.AllBackendsFailed
                : RaviaRendererFailureStage.UnsupportedMode;
            var failure = new RaviaRendererFailureInfo(
                RequestedMode: resolution.RequestedMode,
                FailureStage: terminalStage,
                StatusCode: (uint)RaviaStatus.Unsupported,
                AttemptCount: attempts.Count,
                Summary: fromAutoFallback
                    ? "All GPU backends failed and built-in CPU software renderer is not compiled into this build."
                    : "SoftwareOnly mode requested, but the built-in CPU software renderer is not compiled into this build.");
            return new RendererStartupSimulationResult(
                Succeeded: false,
                Resolution: resolution,
                RendererInfo: new RaviaRendererInfo(
                    RequestedMode: resolution.RequestedMode,
                    ActiveBackend: RaviaRendererBackendKind.Unknown,
                    ActiveCapabilities: RenderCapabilities.None,
                    SoftwareCompiled: false,
                    WgpuInitialized: false,
                    PreferSystemSoftwareAdapter: resolution.PreferSystemSoftwareAdapter,
                    IgnoredEnvironmentOverride: resolution.IgnoredEnvironmentOverride,
                    LastFailureStage: terminalStage),
                Attempts: attempts,
                Failure: failure,
                WgpuProbeInvoked: wgpuProbeInvoked);
        }

        RaviaSoftwareRendererPolicyState softwarePolicy = probe is ISoftwareRendererPolicySource policySource
            ? policySource.SoftwarePolicy
            : RaviaSoftwareRendererPolicy.Current;
        bool isSoftwareAllowed = fromAutoFallback
            ? softwarePolicy.IsHostAutomaticFallbackAllowed
            : softwarePolicy.IsDirectCreationAllowed;
        if (!isSoftwareAllowed)
        {
            attempts.Add(new RaviaRendererAttemptRecord(
                AttemptIndex: (uint)attempts.Count,
                BackendKind: RaviaRendererBackendKind.BuiltInCpu,
                FailureStage: RaviaRendererFailureStage.UnsupportedMode,
                StatusCode: (uint)RaviaStatus.Unsupported,
                Succeeded: false));

            RaviaRendererFailureStage terminalStage = fromAutoFallback
                ? RaviaRendererFailureStage.AllBackendsFailed
                : RaviaRendererFailureStage.UnsupportedMode;
            string policyDetail = RaviaSoftwareRendererPolicy.FormatDisabledDetail(
                softwarePolicy,
                forHostAutomaticFallback: fromAutoFallback);
            var failure = new RaviaRendererFailureInfo(
                RequestedMode: resolution.RequestedMode,
                FailureStage: terminalStage,
                StatusCode: (uint)RaviaStatus.Unsupported,
                AttemptCount: attempts.Count,
                Summary: fromAutoFallback
                    ? "All permitted GPU renderers failed and built-in CPU fallback is disabled by managed configuration."
                    : RaviaSoftwareRendererPolicy.FormatDisabledSummary(softwarePolicy, forHostAutomaticFallback: false),
                Detail: fromAutoFallback
                    ? $"Final stage UnsupportedMode: {policyDetail}"
                    : policyDetail);
            return new RendererStartupSimulationResult(
                Succeeded: false,
                Resolution: resolution,
                RendererInfo: new RaviaRendererInfo(
                    RequestedMode: resolution.RequestedMode,
                    ActiveBackend: RaviaRendererBackendKind.Unknown,
                    ActiveCapabilities: RenderCapabilities.None,
                    SoftwareCompiled: true,
                    WgpuInitialized: false,
                    PreferSystemSoftwareAdapter: resolution.PreferSystemSoftwareAdapter,
                    IgnoredEnvironmentOverride: resolution.IgnoredEnvironmentOverride,
                    LastFailureStage: terminalStage),
                Attempts: attempts,
                Failure: failure,
                WgpuProbeInvoked: wgpuProbeInvoked);
        }

        RaviaStartupProbeOutcome cpuOut = probe.TryCreateBuiltInCpu(physicalWidth, physicalHeight, maxImageCacheBytes);
        RaviaRendererFailureStage cpuStage = cpuOut.Succeeded
            ? RaviaRendererFailureStage.None
            : (cpuOut.FailureStage != RaviaRendererFailureStage.None
                ? cpuOut.FailureStage
                : RaviaRendererFailureStage.SoftwareInit);
        attempts.Add(new RaviaRendererAttemptRecord(
            AttemptIndex: (uint)attempts.Count,
            BackendKind: RaviaRendererBackendKind.BuiltInCpu,
            FailureStage: cpuStage,
            StatusCode: (uint)cpuOut.Status,
            Succeeded: cpuOut.Succeeded));

        if (!cpuOut.Succeeded)
        {
            RaviaRendererFailureStage terminalStage = fromAutoFallback
                ? RaviaRendererFailureStage.AllBackendsFailed
                : cpuStage;
            var failure = new RaviaRendererFailureInfo(
                RequestedMode: resolution.RequestedMode,
                FailureStage: terminalStage,
                StatusCode: (uint)cpuOut.Status,
                AttemptCount: attempts.Count,
                Summary: fromAutoFallback
                    ? "All GPU backends failed and built-in CPU software renderer failed to initialize."
                    : "Built-in CPU software renderer failed to initialize.",
                Detail: cpuOut.Detail);
            return new RendererStartupSimulationResult(
                Succeeded: false,
                Resolution: resolution,
                RendererInfo: new RaviaRendererInfo(
                    RequestedMode: resolution.RequestedMode,
                    ActiveBackend: RaviaRendererBackendKind.Unknown,
                    ActiveCapabilities: RenderCapabilities.None,
                    SoftwareCompiled: true,
                    WgpuInitialized: false,
                    PreferSystemSoftwareAdapter: resolution.PreferSystemSoftwareAdapter,
                    IgnoredEnvironmentOverride: resolution.IgnoredEnvironmentOverride,
                    LastFailureStage: terminalStage),
                Attempts: attempts,
                Failure: failure,
                WgpuProbeInvoked: wgpuProbeInvoked);
        }

        RaviaStartupProbeOutcome presOut = probe.TryCreateCpuPresenter(physicalWidth, physicalHeight, dpiScale);
        RaviaRendererFailureStage presStage = presOut.Succeeded
            ? RaviaRendererFailureStage.None
            : (presOut.FailureStage != RaviaRendererFailureStage.None
                ? presOut.FailureStage
                : RaviaRendererFailureStage.PresenterInit);
        attempts.Add(new RaviaRendererAttemptRecord(
            AttemptIndex: (uint)attempts.Count,
            BackendKind: RaviaRendererBackendKind.BuiltInCpu,
            FailureStage: presStage,
            StatusCode: (uint)presOut.Status,
            Succeeded: presOut.Succeeded));

        if (!presOut.Succeeded)
        {
            RaviaRendererFailureStage terminalStage = fromAutoFallback
                ? RaviaRendererFailureStage.AllBackendsFailed
                : presStage;
            var failure = new RaviaRendererFailureInfo(
                RequestedMode: resolution.RequestedMode,
                FailureStage: terminalStage,
                StatusCode: (uint)presOut.Status,
                AttemptCount: attempts.Count,
                Summary: fromAutoFallback
                    ? "All GPU backends failed and native OS CPU bitmap presenter failed to initialize."
                    : "Native OS CPU bitmap presenter failed to initialize.",
                Detail: presOut.Detail);
            return new RendererStartupSimulationResult(
                Succeeded: false,
                Resolution: resolution,
                RendererInfo: new RaviaRendererInfo(
                    RequestedMode: resolution.RequestedMode,
                    ActiveBackend: RaviaRendererBackendKind.Unknown,
                    ActiveCapabilities: RenderCapabilities.None,
                    SoftwareCompiled: true,
                    WgpuInitialized: false,
                    PreferSystemSoftwareAdapter: resolution.PreferSystemSoftwareAdapter,
                    IgnoredEnvironmentOverride: resolution.IgnoredEnvironmentOverride,
                    LastFailureStage: terminalStage),
                Attempts: attempts,
                Failure: failure,
                WgpuProbeInvoked: wgpuProbeInvoked);
        }

        return new RendererStartupSimulationResult(
            Succeeded: true,
            Resolution: resolution,
            RendererInfo: new RaviaRendererInfo(
                RequestedMode: resolution.RequestedMode,
                ActiveBackend: RaviaRendererBackendKind.BuiltInCpu,
                ActiveCapabilities: RenderCapabilities.None,
                SoftwareCompiled: true,
                WgpuInitialized: false,
                PreferSystemSoftwareAdapter: resolution.PreferSystemSoftwareAdapter,
                IgnoredEnvironmentOverride: resolution.IgnoredEnvironmentOverride,
                LastFailureStage: lastGpuFailureStage,
                AdapterName: cpuOut.AdapterName),
            Attempts: attempts,
            Failure: null,
            WgpuProbeInvoked: wgpuProbeInvoked);
    }
}
