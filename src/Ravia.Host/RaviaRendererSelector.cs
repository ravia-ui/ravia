using Ravia.Gpu;

namespace Ravia.Host;

/// <summary>
/// Input parameters for bounded renderer startup selection (<c>M14</c> <c>SW1</c>).
/// </summary>
/// <param name="AppRequestedMode">Mode explicitly configured by the application.</param>
/// <param name="EnvironmentValue">Optional raw <c>RAVIA_RENDERER</c> environment variable value.</param>
/// <param name="ForceSystemSoftwareAdapter">True when test/CLI policy prefers a system software GPU adapter first under <see cref="RaviaRendererMode.Auto"/>.</param>
/// <param name="PhysicalWidth">Target physical framebuffer width in pixels (must be <c>&gt;= 1</c>).</param>
/// <param name="PhysicalHeight">Target physical framebuffer height in pixels (must be <c>&gt;= 1</c>).</param>
/// <param name="DpiScale">Target logical-to-physical DPI scale factor (must be finite and <c>&gt; 0</c>).</param>
/// <param name="MaxImageCacheBytes">Bounded CPU image cache budget in bytes.</param>
/// <param name="RequireCpuPresenter">True when built-in CPU selection must also initialize a native OS bitmap presenter.</param>
/// <param name="InheritedBackend">Optional backend inherited from the primary window so secondary windows never silently diverge.</param>
/// <param name="InheritedPolicyResolution">Optional policy resolution snapshot preserved from the primary window.</param>
public readonly record struct RaviaRendererSelectionRequest(
    RaviaRendererMode AppRequestedMode = RaviaRendererMode.Auto,
    string? EnvironmentValue = null,
    bool ForceSystemSoftwareAdapter = false,
    uint PhysicalWidth = 960u,
    uint PhysicalHeight = 620u,
    float DpiScale = 1f,
    ulong MaxImageCacheBytes = CpuPixelBufferBounds.DefaultImageCacheBytes,
    bool RequireCpuPresenter = true,
    RaviaRendererBackendKind? InheritedBackend = null,
    RaviaRendererResolution? InheritedPolicyResolution = null)
{
    /// <summary>
    /// Creates a selection request reading <c>RAVIA_RENDERER</c> from the current process environment.
    /// </summary>
    public static RaviaRendererSelectionRequest FromEnvironment(
        RaviaRendererMode appRequestedMode,
        uint physicalWidth,
        uint physicalHeight,
        float dpiScale,
        ulong maxImageCacheBytes = CpuPixelBufferBounds.DefaultImageCacheBytes,
        bool forceSystemSoftwareAdapter = false,
        bool requireCpuPresenter = true) =>
        new(
            AppRequestedMode: appRequestedMode,
            EnvironmentValue: Environment.GetEnvironmentVariable(RaviaRendererPolicyResolver.EnvironmentVariableName),
            ForceSystemSoftwareAdapter: forceSystemSoftwareAdapter,
            PhysicalWidth: physicalWidth,
            PhysicalHeight: physicalHeight,
            DpiScale: dpiScale,
            MaxImageCacheBytes: maxImageCacheBytes,
            RequireCpuPresenter: requireCpuPresenter);

    /// <summary>
    /// Creates a secondary-window selection request inheriting the primary window's resolved backend
    /// and <see cref="RaviaRendererResolution"/> policy metadata without re-probing <c>wgpu</c> when
    /// the primary window selected <see cref="RaviaRendererBackendKind.BuiltInCpu"/>.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="primaryResult"/> failed or resolved to <see cref="RaviaRendererBackendKind.Unknown"/>.
    /// </exception>
    public static RaviaRendererSelectionRequest CreateForSecondaryWindow(
        in RaviaRendererSelectionResult primaryResult,
        uint physicalWidth,
        uint physicalHeight,
        float dpiScale,
        ulong maxImageCacheBytes = CpuPixelBufferBounds.DefaultImageCacheBytes,
        bool requireCpuPresenter = true)
    {
        if (!primaryResult.Succeeded || primaryResult.RendererInfo.ActiveBackend == RaviaRendererBackendKind.Unknown)
        {
            throw new ArgumentException(
                "Cannot create a secondary-window selection request from a failed or unknown primary selection result.",
                nameof(primaryResult));
        }

        return new RaviaRendererSelectionRequest(
            AppRequestedMode: primaryResult.PolicyResolution.RequestedMode,
            EnvironmentValue: null,
            ForceSystemSoftwareAdapter: primaryResult.PolicyResolution.PreferSystemSoftwareAdapter,
            PhysicalWidth: physicalWidth,
            PhysicalHeight: physicalHeight,
            DpiScale: dpiScale,
            MaxImageCacheBytes: maxImageCacheBytes,
            RequireCpuPresenter: requireCpuPresenter,
            InheritedBackend: primaryResult.RendererInfo.ActiveBackend,
            InheritedPolicyResolution: primaryResult.PolicyResolution);
    }
}

/// <summary>
/// Zero-GC outcome returned by <see cref="RaviaRendererSelector.Select"/>.
/// </summary>
/// <param name="Succeeded">True when a permitted backend (and presenter, if required) initialized cleanly.</param>
/// <param name="PolicyResolution">Resolved policy precedence metadata.</param>
/// <param name="RendererInfo">Active renderer identity and capability snapshot.</param>
/// <param name="Failure">Structured terminal failure payload when <paramref name="Succeeded"/> is <c>false</c>; otherwise <c>null</c>.</param>
/// <param name="TotalAttempts">Total number of bounded startup probe attempts executed.</param>
/// <param name="WgpuProbed">True if any hardware or system-software <c>wgpu</c> probe was invoked.</param>
public readonly record struct RaviaRendererSelectionResult(
    bool Succeeded,
    RaviaRendererResolution PolicyResolution,
    RaviaRendererInfo RendererInfo,
    RaviaRendererFailureInfo? Failure,
    int TotalAttempts,
    bool WgpuProbed)
{
    /// <summary>
    /// Throws <see cref="RaviaRendererSelectionException"/> carrying <see cref="Failure"/> when
    /// <see cref="Succeeded"/> is <c>false</c>.
    /// </summary>
    public void ThrowIfFailed()
    {
        if (Succeeded)
        {
            return;
        }

        RaviaRendererFailureInfo failure = Failure ?? new RaviaRendererFailureInfo(
            RequestedMode: PolicyResolution.RequestedMode,
            FailureStage: RaviaRendererFailureStage.AllBackendsFailed,
            StatusCode: (uint)RaviaStatus.GpuInitFailed,
            AttemptCount: TotalAttempts,
            Summary: "Renderer startup failed.");
        throw new RaviaRendererSelectionException(failure);
    }
}

/// <summary>
/// Cold-path wrapper pairing <see cref="RaviaRendererSelectionResult"/> with a materialized list
/// of <see cref="RaviaRendererAttemptRecord"/> entries for diagnostics, showcases, and error dialogs.
/// </summary>
public sealed class RaviaRendererSelectionReport
{
    /// <summary>Creates a selection report from a selection result and attempt trace.</summary>
    public RaviaRendererSelectionReport(
        RaviaRendererSelectionResult result,
        IReadOnlyList<RaviaRendererAttemptRecord> attempts)
    {
        ArgumentNullException.ThrowIfNull(attempts);
        Result = result;
        Attempts = attempts;
    }

    /// <summary>Outcome of the startup selection state machine.</summary>
    public RaviaRendererSelectionResult Result { get; }

    /// <summary>Ordered bounded trace of probe attempts recorded during startup selection.</summary>
    public IReadOnlyList<RaviaRendererAttemptRecord> Attempts { get; }
}

/// <summary>
/// Deterministic, bounded startup renderer selection coordinator over <see cref="IRendererStartupProbe"/>
/// (<c>M14</c> <c>SW1</c>).
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Select"/> allocates <c>0 B</c> on the managed heap on every successful startup path by writing
/// bounded attempt telemetry into the caller-provided <see cref="Span{T}"/>.
/// </para>
/// <para>
/// <b>Partial-failure cleanup contract:</b> Because <see cref="IRendererStartupProbe"/> does not define a rollback
/// callback, whenever <see cref="Select"/> returns <see cref="RaviaRendererSelectionResult.Succeeded"/> == <c>false</c>
/// (for example, <see cref="IRendererStartupProbe.TryCreateBuiltInCpu"/> succeeded and
/// <see cref="IRendererStartupProbe.TryCreateCpuPresenter"/> subsequently failed, or
/// <see cref="RaviaRendererMode.HardwareOnly"/> rejected a fallback adapter returned with <c>Succeeded == true</c>),
/// the caller or probe implementation MUST dispose any partially initialized native resources.
/// </para>
/// </remarks>
public static class RaviaRendererSelector
{
    /// <summary>Hard upper bound on total startup probe attempts across all stages (5 HW + 1 SysSW + 1 CPU + 1 Presenter).</summary>
    public const int MaxTotalAttempts = 8;

    /// <summary>Hard upper bound on hardware GPU adapter/device startup attempts.</summary>
    public const int MaxHardwareAttemptsCap = 5;

    /// <summary>
    /// Executes the bounded <c>M14</c> startup selection state machine against <paramref name="probe"/>,
    /// recording up to <paramref name="attemptsBuffer"/>.Length attempt entries with <c>0 B</c> managed GC on success.
    /// </summary>
    public static RaviaRendererSelectionResult Select(
        IRendererStartupProbe probe,
        in RaviaRendererSelectionRequest request,
        Span<RaviaRendererAttemptRecord> attemptsBuffer,
        out int attemptCount)
    {
        ArgumentNullException.ThrowIfNull(probe);

        if (request.PhysicalWidth == 0u)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "PhysicalWidth must be >= 1.");
        }

        if (request.PhysicalHeight == 0u)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "PhysicalHeight must be >= 1.");
        }

        if (!float.IsFinite(request.DpiScale) || request.DpiScale <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "DpiScale must be finite and > 0.");
        }

        if (request.InheritedBackend is { } inherited and not RaviaRendererBackendKind.Unknown)
        {
            ValidateInheritedBackend(inherited, request.AppRequestedMode);
        }

        RaviaRendererResolution resolution = request.InheritedPolicyResolution
            ?? RaviaRendererPolicyResolver.Resolve(
                request.AppRequestedMode,
                request.EnvironmentValue,
                request.ForceSystemSoftwareAdapter);

        int totalAttempts = 0;
        RaviaRendererSelectionResult result;

        if (request.InheritedBackend is { } inheritedBackend and not RaviaRendererBackendKind.Unknown)
        {
            result = SelectInheritedBackend(probe, in request, in resolution, inheritedBackend, attemptsBuffer, ref totalAttempts);
        }
        else if (resolution.EffectiveMode == RaviaRendererMode.SoftwareOnly)
        {
            result = SelectBuiltInCpu(
                probe,
                in request,
                in resolution,
                attemptsBuffer,
                ref totalAttempts,
                wgpuProbed: false,
                lastNonFatalStage: RaviaRendererFailureStage.None,
                wrapFailureAsAllBackendsFailed: false);
        }
        else if (resolution.EffectiveMode == RaviaRendererMode.HardwareOnly)
        {
            result = SelectHardwareOnly(probe, in resolution, attemptsBuffer, ref totalAttempts);
        }
        else
        {
            result = SelectAuto(probe, in request, in resolution, attemptsBuffer, ref totalAttempts);
        }

        attemptCount = Math.Min(totalAttempts, attemptsBuffer.Length);
        return result;
    }

    /// <summary>
    /// Executes <see cref="Select"/> into a stack-allocated buffer and materializes a
    /// <see cref="RaviaRendererSelectionReport"/> containing the full attempt trace.
    /// </summary>
    public static RaviaRendererSelectionReport SelectWithReport(
        IRendererStartupProbe probe,
        in RaviaRendererSelectionRequest request)
    {
        Span<RaviaRendererAttemptRecord> buffer = stackalloc RaviaRendererAttemptRecord[MaxTotalAttempts];
        RaviaRendererSelectionResult result = Select(probe, in request, buffer, out int count);
        RaviaRendererAttemptRecord[] copy = count == 0
            ? Array.Empty<RaviaRendererAttemptRecord>()
            : buffer[..count].ToArray();
        return new RaviaRendererSelectionReport(result, copy);
    }

    private static void ValidateInheritedBackend(RaviaRendererBackendKind inherited, RaviaRendererMode appRequestedMode)
    {
        if (inherited is not (RaviaRendererBackendKind.HardwareGpu
            or RaviaRendererBackendKind.SystemSoftwareGpu
            or RaviaRendererBackendKind.BuiltInCpu))
        {
            throw new ArgumentOutOfRangeException(
                nameof(inherited),
                inherited,
                "InheritedBackend must be HardwareGpu, SystemSoftwareGpu, BuiltInCpu, or Unknown.");
        }

        if (appRequestedMode == RaviaRendererMode.HardwareOnly && inherited != RaviaRendererBackendKind.HardwareGpu)
        {
            throw new ArgumentException(
                $"AppRequestedMode HardwareOnly contradicts InheritedBackend {inherited}.");
        }

        if (appRequestedMode == RaviaRendererMode.SoftwareOnly && inherited != RaviaRendererBackendKind.BuiltInCpu)
        {
            throw new ArgumentException(
                $"AppRequestedMode SoftwareOnly contradicts InheritedBackend {inherited}.");
        }
    }

    private static RaviaRendererSelectionResult SelectInheritedBackend(
        IRendererStartupProbe probe,
        in RaviaRendererSelectionRequest request,
        in RaviaRendererResolution resolution,
        RaviaRendererBackendKind inheritedBackend,
        Span<RaviaRendererAttemptRecord> attemptsBuffer,
        ref int totalAttempts)
    {
        return inheritedBackend switch
        {
            RaviaRendererBackendKind.BuiltInCpu => SelectBuiltInCpu(
                probe,
                in request,
                in resolution,
                attemptsBuffer,
                ref totalAttempts,
                wgpuProbed: false,
                lastNonFatalStage: RaviaRendererFailureStage.None,
                wrapFailureAsAllBackendsFailed: false),
            RaviaRendererBackendKind.SystemSoftwareGpu => SelectSystemSoftwareOnly(
                probe,
                in resolution,
                attemptsBuffer,
                ref totalAttempts),
            RaviaRendererBackendKind.HardwareGpu => SelectHardwareOnly(
                probe,
                in resolution,
                attemptsBuffer,
                ref totalAttempts),
            _ => throw new ArgumentOutOfRangeException(nameof(inheritedBackend), inheritedBackend, null),
        };
    }

    private static RaviaRendererSelectionResult SelectHardwareOnly(
        IRendererStartupProbe probe,
        in RaviaRendererResolution resolution,
        Span<RaviaRendererAttemptRecord> attemptsBuffer,
        ref int totalAttempts)
    {
        int maxHw = Math.Clamp(probe.MaxHardwareAttempts, 1, MaxHardwareAttemptsCap);
        RaviaRendererFailureStage lastStage = RaviaRendererFailureStage.AdapterEnumeration;
        RaviaStatus lastStatus = RaviaStatus.GpuInitFailed;
        string? lastDetail = null;

        for (int attempt = 0; attempt < maxHw; attempt++)
        {
            RaviaStartupProbeOutcome outcome = probe.TryCreateHardware(attempt, disallowSystemSoftwareAdapter: true);
            if (outcome.Succeeded &&
                (outcome.IsFallbackAdapter || outcome.BackendKind == RaviaRendererBackendKind.SystemSoftwareGpu))
            {
                const RaviaRendererFailureStage rejectedStage = RaviaRendererFailureStage.AdapterEnumeration;
                const RaviaStatus rejectedStatus = RaviaStatus.Unsupported;
                RecordAttempt(
                    attemptsBuffer,
                    ref totalAttempts,
                    RaviaRendererBackendKind.HardwareGpu,
                    rejectedStage,
                    rejectedStatus,
                    succeeded: false,
                    isFallbackAdapter: true);
                lastStage = rejectedStage;
                lastStatus = rejectedStatus;
                lastDetail = "HardwareOnly policy rejected a system software fallback adapter.";
                break;
            }

            if (outcome.Succeeded)
            {
                RecordAttempt(
                    attemptsBuffer,
                    ref totalAttempts,
                    RaviaRendererBackendKind.HardwareGpu,
                    RaviaRendererFailureStage.None,
                    RaviaStatus.Ok,
                    succeeded: true,
                    isFallbackAdapter: false);
                return CreateSuccessResult(
                    in resolution,
                    activeBackend: RaviaRendererBackendKind.HardwareGpu,
                    activeCapabilities: RenderCapabilities.AllGpu,
                    softwareCompiled: probe.IsSoftwareCompiled,
                    wgpuInitialized: true,
                    wgpuProbed: true,
                    lastFailureStage: totalAttempts > 1 ? lastStage : RaviaRendererFailureStage.None,
                    adapterName: outcome.AdapterName,
                    totalAttempts: totalAttempts);
            }

            RaviaRendererFailureStage stage = outcome.FailureStage != RaviaRendererFailureStage.None
                ? outcome.FailureStage
                : RaviaRendererFailureStage.DeviceCreation;
            RaviaStatus status = outcome.Status != RaviaStatus.Ok ? outcome.Status : RaviaStatus.GpuInitFailed;
            RecordAttempt(
                attemptsBuffer,
                ref totalAttempts,
                RaviaRendererBackendKind.HardwareGpu,
                stage,
                status,
                succeeded: false,
                isFallbackAdapter: outcome.IsFallbackAdapter);
            lastStage = stage;
            lastStatus = status;
            lastDetail = outcome.Detail;

            if (stage == RaviaRendererFailureStage.AdapterEnumeration)
            {
                break;
            }
        }

        return CreateFailureResult(
            in resolution,
            softwareCompiled: probe.IsSoftwareCompiled,
            wgpuProbed: true,
            failureStage: lastStage,
            status: lastStatus,
            totalAttempts: totalAttempts,
            summary: "Hardware GPU initialization failed and fallback is disallowed by policy.",
            detail: lastDetail);
    }

    private static RaviaRendererSelectionResult SelectSystemSoftwareOnly(
        IRendererStartupProbe probe,
        in RaviaRendererResolution resolution,
        Span<RaviaRendererAttemptRecord> attemptsBuffer,
        ref int totalAttempts)
    {
        RaviaStartupProbeOutcome outcome = probe.TryCreateSystemSoftware();
        if (outcome.Succeeded)
        {
            RecordAttempt(
                attemptsBuffer,
                ref totalAttempts,
                RaviaRendererBackendKind.SystemSoftwareGpu,
                RaviaRendererFailureStage.None,
                RaviaStatus.Ok,
                succeeded: true,
                isFallbackAdapter: true);
            return CreateSuccessResult(
                in resolution,
                activeBackend: RaviaRendererBackendKind.SystemSoftwareGpu,
                activeCapabilities: RenderCapabilities.AllGpu,
                softwareCompiled: probe.IsSoftwareCompiled,
                wgpuInitialized: true,
                wgpuProbed: true,
                lastFailureStage: RaviaRendererFailureStage.None,
                adapterName: outcome.AdapterName,
                totalAttempts: totalAttempts);
        }

        RaviaRendererFailureStage stage = outcome.FailureStage != RaviaRendererFailureStage.None
            ? outcome.FailureStage
            : RaviaRendererFailureStage.AdapterEnumeration;
        RaviaStatus status = outcome.Status != RaviaStatus.Ok ? outcome.Status : RaviaStatus.GpuInitFailed;
        RecordAttempt(
            attemptsBuffer,
            ref totalAttempts,
            RaviaRendererBackendKind.SystemSoftwareGpu,
            stage,
            status,
            succeeded: false,
            isFallbackAdapter: true);

        return CreateFailureResult(
            in resolution,
            softwareCompiled: probe.IsSoftwareCompiled,
            wgpuProbed: true,
            failureStage: stage,
            status: status,
            totalAttempts: totalAttempts,
            summary: "Inherited system software GPU adapter initialization failed.",
            detail: outcome.Detail);
    }

    private static RaviaRendererSelectionResult SelectAuto(
        IRendererStartupProbe probe,
        in RaviaRendererSelectionRequest request,
        in RaviaRendererResolution resolution,
        Span<RaviaRendererAttemptRecord> attemptsBuffer,
        ref int totalAttempts)
    {
        RaviaRendererFailureStage lastNonFatalStage = RaviaRendererFailureStage.None;

        if (!resolution.PreferSystemSoftwareAdapter)
        {
            // Stage 1: Bounded hardware GPU adapter retries.
            int maxHw = Math.Clamp(probe.MaxHardwareAttempts, 1, MaxHardwareAttemptsCap);
            for (int attempt = 0; attempt < maxHw; attempt++)
            {
                RaviaStartupProbeOutcome outcome = probe.TryCreateHardware(attempt, disallowSystemSoftwareAdapter: true);
                if (outcome.Succeeded)
                {
                    bool isFallback = outcome.IsFallbackAdapter || outcome.BackendKind == RaviaRendererBackendKind.SystemSoftwareGpu;
                    RaviaRendererBackendKind backend = isFallback
                        ? RaviaRendererBackendKind.SystemSoftwareGpu
                        : RaviaRendererBackendKind.HardwareGpu;
                    RecordAttempt(
                        attemptsBuffer,
                        ref totalAttempts,
                        backend,
                        RaviaRendererFailureStage.None,
                        RaviaStatus.Ok,
                        succeeded: true,
                        isFallbackAdapter: isFallback);
                    return CreateSuccessResult(
                        in resolution,
                        activeBackend: backend,
                        activeCapabilities: RenderCapabilities.AllGpu,
                        softwareCompiled: probe.IsSoftwareCompiled,
                        wgpuInitialized: true,
                        wgpuProbed: true,
                        lastFailureStage: lastNonFatalStage,
                        adapterName: outcome.AdapterName,
                        totalAttempts: totalAttempts);
                }

                RaviaRendererFailureStage hwStage = outcome.FailureStage != RaviaRendererFailureStage.None
                    ? outcome.FailureStage
                    : RaviaRendererFailureStage.DeviceCreation;
                RaviaStatus hwStatus = outcome.Status != RaviaStatus.Ok ? outcome.Status : RaviaStatus.GpuInitFailed;
                RecordAttempt(
                    attemptsBuffer,
                    ref totalAttempts,
                    RaviaRendererBackendKind.HardwareGpu,
                    hwStage,
                    hwStatus,
                    succeeded: false,
                    isFallbackAdapter: outcome.IsFallbackAdapter);
                lastNonFatalStage = hwStage;

                if (hwStage == RaviaRendererFailureStage.AdapterEnumeration)
                {
                    break;
                }
            }
        }

        // Stage 2: System software GPU adapter (WARP / Lavapipe) via wgpu.
        RaviaStartupProbeOutcome sysOutcome = probe.TryCreateSystemSoftware();
        if (sysOutcome.Succeeded)
        {
            RecordAttempt(
                attemptsBuffer,
                ref totalAttempts,
                RaviaRendererBackendKind.SystemSoftwareGpu,
                RaviaRendererFailureStage.None,
                RaviaStatus.Ok,
                succeeded: true,
                isFallbackAdapter: true);
            return CreateSuccessResult(
                in resolution,
                activeBackend: RaviaRendererBackendKind.SystemSoftwareGpu,
                activeCapabilities: RenderCapabilities.AllGpu,
                softwareCompiled: probe.IsSoftwareCompiled,
                wgpuInitialized: true,
                wgpuProbed: true,
                lastFailureStage: lastNonFatalStage,
                adapterName: sysOutcome.AdapterName,
                totalAttempts: totalAttempts);
        }

        RaviaRendererFailureStage sysStage = sysOutcome.FailureStage != RaviaRendererFailureStage.None
            ? sysOutcome.FailureStage
            : RaviaRendererFailureStage.AdapterEnumeration;
        RaviaStatus sysStatus = sysOutcome.Status != RaviaStatus.Ok ? sysOutcome.Status : RaviaStatus.GpuInitFailed;
        RecordAttempt(
            attemptsBuffer,
            ref totalAttempts,
            RaviaRendererBackendKind.SystemSoftwareGpu,
            sysStage,
            sysStatus,
            succeeded: false,
            isFallbackAdapter: true);
        lastNonFatalStage = sysStage;

        // Stage 3: Built-in CPU renderer + native OS bitmap presenter.
        return SelectBuiltInCpu(
            probe,
            in request,
            in resolution,
            attemptsBuffer,
            ref totalAttempts,
            wgpuProbed: true,
            lastNonFatalStage: lastNonFatalStage,
            wrapFailureAsAllBackendsFailed: true);
    }

    private static RaviaRendererSelectionResult SelectBuiltInCpu(
        IRendererStartupProbe probe,
        in RaviaRendererSelectionRequest request,
        in RaviaRendererResolution resolution,
        Span<RaviaRendererAttemptRecord> attemptsBuffer,
        ref int totalAttempts,
        bool wgpuProbed,
        RaviaRendererFailureStage lastNonFatalStage,
        bool wrapFailureAsAllBackendsFailed)
    {
        if (!probe.IsSoftwareCompiled)
        {
            RecordAttempt(
                attemptsBuffer,
                ref totalAttempts,
                RaviaRendererBackendKind.BuiltInCpu,
                RaviaRendererFailureStage.UnsupportedMode,
                RaviaStatus.Unsupported,
                succeeded: false,
                isFallbackAdapter: false);

            RaviaRendererFailureStage terminalStage = wrapFailureAsAllBackendsFailed
                ? RaviaRendererFailureStage.AllBackendsFailed
                : RaviaRendererFailureStage.UnsupportedMode;
            string summary = wrapFailureAsAllBackendsFailed
                ? "All permitted hardware, system-software, and built-in CPU renderers failed."
                : "Built-in CPU software renderer is not compiled into this build.";
            string detail = wrapFailureAsAllBackendsFailed
                ? "Final stage UnsupportedMode: Built-in CPU software renderer is not compiled into this build."
                : "Built-in CPU software renderer feature is disabled (IsSoftwareCompiled == false).";

            return CreateFailureResult(
                in resolution,
                softwareCompiled: false,
                wgpuProbed: wgpuProbed,
                failureStage: terminalStage,
                status: RaviaStatus.Unsupported,
                totalAttempts: totalAttempts,
                summary: summary,
                detail: detail);
        }

        RaviaSoftwareRendererPolicyState softwarePolicy = probe is ISoftwareRendererPolicySource policySource
            ? policySource.SoftwarePolicy
            : RaviaSoftwareRendererPolicy.Current;
        bool isSoftwareAllowed = wrapFailureAsAllBackendsFailed
            ? softwarePolicy.IsHostAutomaticFallbackAllowed
            : softwarePolicy.IsDirectCreationAllowed;
        if (!isSoftwareAllowed)
        {
            RecordAttempt(
                attemptsBuffer,
                ref totalAttempts,
                RaviaRendererBackendKind.BuiltInCpu,
                RaviaRendererFailureStage.UnsupportedMode,
                RaviaStatus.Unsupported,
                succeeded: false,
                isFallbackAdapter: false);

            RaviaRendererFailureStage terminalStage = wrapFailureAsAllBackendsFailed
                ? RaviaRendererFailureStage.AllBackendsFailed
                : RaviaRendererFailureStage.UnsupportedMode;
            string policyDetail = RaviaSoftwareRendererPolicy.FormatDisabledDetail(
                softwarePolicy,
                forHostAutomaticFallback: wrapFailureAsAllBackendsFailed);
            string summary = wrapFailureAsAllBackendsFailed
                ? "All permitted GPU renderers failed and built-in CPU fallback is disabled by managed configuration."
                : RaviaSoftwareRendererPolicy.FormatDisabledSummary(softwarePolicy, forHostAutomaticFallback: false);
            string detail = wrapFailureAsAllBackendsFailed
                ? $"Final stage UnsupportedMode: {policyDetail}"
                : policyDetail;

            return CreateFailureResult(
                in resolution,
                softwareCompiled: true,
                wgpuProbed: wgpuProbed,
                failureStage: terminalStage,
                status: RaviaStatus.Unsupported,
                totalAttempts: totalAttempts,
                summary: summary,
                detail: detail);
        }

        RaviaStartupProbeOutcome cpuOutcome = probe.TryCreateBuiltInCpu(
            request.PhysicalWidth,
            request.PhysicalHeight,
            request.MaxImageCacheBytes);
        if (!cpuOutcome.Succeeded)
        {
            RaviaRendererFailureStage cpuStage = cpuOutcome.FailureStage != RaviaRendererFailureStage.None
                ? cpuOutcome.FailureStage
                : RaviaRendererFailureStage.SoftwareInit;
            RaviaStatus cpuStatus = cpuOutcome.Status != RaviaStatus.Ok ? cpuOutcome.Status : RaviaStatus.RenderFailed;
            RecordAttempt(
                attemptsBuffer,
                ref totalAttempts,
                RaviaRendererBackendKind.BuiltInCpu,
                cpuStage,
                cpuStatus,
                succeeded: false,
                isFallbackAdapter: false);

            RaviaRendererFailureStage terminalStage = wrapFailureAsAllBackendsFailed
                ? RaviaRendererFailureStage.AllBackendsFailed
                : cpuStage;
            string summary = wrapFailureAsAllBackendsFailed
                ? "All permitted hardware, system-software, and built-in CPU renderers failed."
                : "Built-in CPU software renderer initialization failed.";
            string? detail = wrapFailureAsAllBackendsFailed
                ? FormatFinalFailureDetail(cpuStage, cpuOutcome.Detail)
                : cpuOutcome.Detail;

            return CreateFailureResult(
                in resolution,
                softwareCompiled: true,
                wgpuProbed: wgpuProbed,
                failureStage: terminalStage,
                status: cpuStatus,
                totalAttempts: totalAttempts,
                summary: summary,
                detail: detail);
        }

        RecordAttempt(
            attemptsBuffer,
            ref totalAttempts,
            RaviaRendererBackendKind.BuiltInCpu,
            RaviaRendererFailureStage.None,
            RaviaStatus.Ok,
            succeeded: true,
            isFallbackAdapter: false);

        if (request.RequireCpuPresenter)
        {
            RaviaStartupProbeOutcome presenterOutcome = probe.TryCreateCpuPresenter(
                request.PhysicalWidth,
                request.PhysicalHeight,
                request.DpiScale);
            if (!presenterOutcome.Succeeded)
            {
                RaviaRendererFailureStage presenterStage = presenterOutcome.FailureStage != RaviaRendererFailureStage.None
                    ? presenterOutcome.FailureStage
                    : RaviaRendererFailureStage.PresenterInit;
                RaviaStatus presenterStatus = presenterOutcome.Status != RaviaStatus.Ok
                    ? presenterOutcome.Status
                    : RaviaStatus.RenderFailed;
                RecordAttempt(
                    attemptsBuffer,
                    ref totalAttempts,
                    RaviaRendererBackendKind.BuiltInCpu,
                    presenterStage,
                    presenterStatus,
                    succeeded: false,
                    isFallbackAdapter: false);

                RaviaRendererFailureStage terminalStage = wrapFailureAsAllBackendsFailed
                    ? RaviaRendererFailureStage.AllBackendsFailed
                    : presenterStage;
                string summary = wrapFailureAsAllBackendsFailed
                    ? "All permitted hardware, system-software, and built-in CPU renderers failed."
                    : "Native OS CPU bitmap presenter initialization failed.";
                string? detail = wrapFailureAsAllBackendsFailed
                    ? FormatFinalFailureDetail(presenterStage, presenterOutcome.Detail)
                    : presenterOutcome.Detail;

                return CreateFailureResult(
                    in resolution,
                    softwareCompiled: true,
                    wgpuProbed: wgpuProbed,
                    failureStage: terminalStage,
                    status: presenterStatus,
                    totalAttempts: totalAttempts,
                    summary: summary,
                    detail: detail);
            }

            RecordAttempt(
                attemptsBuffer,
                ref totalAttempts,
                RaviaRendererBackendKind.BuiltInCpu,
                RaviaRendererFailureStage.None,
                RaviaStatus.Ok,
                succeeded: true,
                isFallbackAdapter: false);
        }

        return CreateSuccessResult(
            in resolution,
            activeBackend: RaviaRendererBackendKind.BuiltInCpu,
            activeCapabilities: RenderCapabilities.None,
            softwareCompiled: true,
            wgpuInitialized: false,
            wgpuProbed: wgpuProbed,
            lastFailureStage: lastNonFatalStage,
            adapterName: null,
            totalAttempts: totalAttempts);
    }

    private static void RecordAttempt(
        Span<RaviaRendererAttemptRecord> buffer,
        ref int totalAttempts,
        RaviaRendererBackendKind backendKind,
        RaviaRendererFailureStage failureStage,
        RaviaStatus status,
        bool succeeded,
        bool isFallbackAdapter)
    {
        int index = totalAttempts++;
        if ((uint)index < (uint)buffer.Length)
        {
            buffer[index] = new RaviaRendererAttemptRecord(
                AttemptIndex: (uint)index,
                BackendKind: backendKind,
                FailureStage: succeeded ? RaviaRendererFailureStage.None : failureStage,
                StatusCode: (uint)status,
                Succeeded: succeeded,
                IsFallbackAdapter: isFallbackAdapter);
        }
    }

    private static RaviaRendererSelectionResult CreateSuccessResult(
        in RaviaRendererResolution resolution,
        RaviaRendererBackendKind activeBackend,
        RenderCapabilities activeCapabilities,
        bool softwareCompiled,
        bool wgpuInitialized,
        bool wgpuProbed,
        RaviaRendererFailureStage lastFailureStage,
        string? adapterName,
        int totalAttempts)
    {
        var info = new RaviaRendererInfo(
            RequestedMode: resolution.RequestedMode,
            ActiveBackend: activeBackend,
            ActiveCapabilities: activeCapabilities,
            SoftwareCompiled: softwareCompiled,
            WgpuInitialized: wgpuInitialized,
            PreferSystemSoftwareAdapter: resolution.PreferSystemSoftwareAdapter,
            IgnoredEnvironmentOverride: resolution.IgnoredEnvironmentOverride,
            LastFailureStage: lastFailureStage,
            AdapterName: adapterName);

        return new RaviaRendererSelectionResult(
            Succeeded: true,
            PolicyResolution: resolution,
            RendererInfo: info,
            Failure: null,
            TotalAttempts: totalAttempts,
            WgpuProbed: wgpuProbed);
    }

    private static RaviaRendererSelectionResult CreateFailureResult(
        in RaviaRendererResolution resolution,
        bool softwareCompiled,
        bool wgpuProbed,
        RaviaRendererFailureStage failureStage,
        RaviaStatus status,
        int totalAttempts,
        string summary,
        string? detail)
    {
        var info = new RaviaRendererInfo(
            RequestedMode: resolution.RequestedMode,
            ActiveBackend: RaviaRendererBackendKind.Unknown,
            ActiveCapabilities: RenderCapabilities.None,
            SoftwareCompiled: softwareCompiled,
            WgpuInitialized: false,
            PreferSystemSoftwareAdapter: resolution.PreferSystemSoftwareAdapter,
            IgnoredEnvironmentOverride: resolution.IgnoredEnvironmentOverride,
            LastFailureStage: failureStage,
            AdapterName: null);

        var failure = new RaviaRendererFailureInfo(
            RequestedMode: resolution.RequestedMode,
            FailureStage: failureStage,
            StatusCode: (uint)status,
            AttemptCount: totalAttempts,
            Summary: summary,
            Detail: detail);

        return new RaviaRendererSelectionResult(
            Succeeded: false,
            PolicyResolution: resolution,
            RendererInfo: info,
            Failure: failure,
            TotalAttempts: totalAttempts,
            WgpuProbed: wgpuProbed);
    }

    private static string FormatFinalFailureDetail(RaviaRendererFailureStage finalStage, string? detail) =>
        string.IsNullOrEmpty(detail)
            ? $"Final stage {finalStage}."
            : $"Final stage {finalStage}: {detail}";
}
