using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.LaneDW7bLiveStartupAndDialogTestsSupport;

namespace Ravia.Host.MacOS.Tests;

/// <summary>
/// Lane D Wave 7B (<c>D7b</c> / <c>M14d.2</c>) tests covering Must-Fail Matrix rows
/// <c>MF1</c>–<c>MF6</c>: CLI <c>--renderer=</c> + <c>RAVIA_RENDERER</c> <c>SW1</c> precedence,
/// live macOS <see cref="RaviaRendererMode.SoftwareOnly"/> startup (zero <c>CAMetalLayer</c> / zero <c>wgpu</c>),
/// GPU surface rollback + <c>A7b</c> attempt detail retention + partial-failure cleanup,
/// secondary-window inheritance &amp; non-modal failure, CPU window lifecycle/resize/theme-swap (<c>0 B</c> GC),
/// and single-owner terminal failure reporting / <c>NSAlert</c> suppression seam.
/// </summary>
public sealed class LaneDW7bLiveStartupAndDialogTests
{
    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public void MF3_FailedGpuSurfaceRollback_A7bAttemptDetail_And_PartialFailureCleanup()
    {
        // Unit verification of IsFallbackGpuReport & FormatNativeFailureDetail (cross-platform).
        var nativeAttempts = new RaviaAdapterAttemptInfo[2];
        nativeAttempts[0] = CreateAttemptInfo(0u, RaviaRendererBackendKind.HardwareGpu, RaviaRendererFailureStage.SurfaceCreation, RaviaStatus.GpuInitFailed, 2u, 0x106Bu, 0x0001u, RaviaAdapterAttemptFlags.None);
        nativeAttempts[1] = CreateAttemptInfo(1u, RaviaRendererBackendKind.SystemSoftwareGpu, RaviaRendererFailureStage.None, RaviaStatus.Ok, 4u, 0x0000u, 0x0000u, RaviaAdapterAttemptFlags.Succeeded | RaviaAdapterAttemptFlags.FallbackAdapter);
        RaviaGpuSelectionReport fallbackReport = CreateSelectionReport(
            RaviaRendererBackendKind.SystemSoftwareGpu,
            RaviaRendererFailureStage.None,
            attemptCount: 2u,
            deviceType: 4u);
        Assert.True(MacOsRendererStartupProbe.IsFallbackGpuReport(in fallbackReport, nativeAttempts));

        RaviaGpuSelectionReport failReport = CreateSelectionReport(
            RaviaRendererBackendKind.Unknown,
            RaviaRendererFailureStage.SurfaceCreation,
            attemptCount: 1u,
            deviceType: 0u);
        string detail = MacOsRendererStartupProbe.FormatNativeFailureDetail(in failReport, nativeAttempts, RaviaStatus.GpuInitFailed);
        Assert.Contains("SurfaceCreation", detail, StringComparison.Ordinal);
        Assert.Contains("0x106B:0x0001", detail, StringComparison.Ordinal);

        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        // Rollback verification: start with Metal layer active, inject SurfaceCreation failure with A7b native attempts,
        // verify automatic rollback detaches Metal layer, disables SystemMaterial/EDR, and succeeds on BuiltInCpu.
        var options = new WindowOptions(
            Title: "MF3 Rollback Window",
            LogicalWidth: 320f,
            LogicalHeight: 240f,
            SmokeCheckMode: true,
            Material: WindowMaterial.Sidebar,
            EnableEdr: true,
            RendererMode: RaviaRendererMode.Auto);

        ViewportMetrics metrics = ViewportMetrics.FromLogical(320f, 240f, 1f);
        bool metalLayerActive = true;
        bool cpuLayerActivated = false;
        using (var gpuContext = new RaviaGpuContext())
        using (var probe = new MacOsRendererStartupProbe(
            options,
            metrics,
            hasMetalLayer: () => metalLayerActive,
            getNativeSurfaceHandle: () => 0x1234,
            createCpuPresenter: () =>
            {
                metalLayerActive = false;
                cpuLayerActivated = true;
                return MacOsCpuBitmapPresenter.CreateDetached(metrics.PhysicalWidth, metrics.PhysicalHeight, metrics.DpiScale);
            },
            surfaceFactory: (in RaviaSurfaceDesc _, Span<RaviaAdapterAttemptInfo> outAttempts, out RaviaGpuSelectionReport report, out RaviaGpuSurface? surface) =>
            {
                if (outAttempts.Length > 0)
                {
                    outAttempts[0] = nativeAttempts[0];
                }

                report = failReport;
                surface = null;
                return RaviaStatus.GpuInitFailed;
            }))
        {
            var req = new RaviaRendererSelectionRequest(
                AppRequestedMode: RaviaRendererMode.Auto,
                PhysicalWidth: metrics.PhysicalWidth,
                PhysicalHeight: metrics.PhysicalHeight,
                DpiScale: metrics.DpiScale,
                MaxImageCacheBytes: options.MaxImageCacheBytes,
                RequireCpuPresenter: true);

            Span<RaviaRendererAttemptRecord> attempts = stackalloc RaviaRendererAttemptRecord[RaviaRendererSelector.MaxTotalAttempts];
            RaviaRendererSelectionResult selection = RaviaRendererSelector.Select(probe, in req, attempts, out int count);
            Assert.True(selection.Succeeded);
            Assert.True(selection.WgpuProbed);
            Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, selection.RendererInfo.ActiveBackend);
            Assert.Equal(RaviaRendererFailureStage.SurfaceCreation, selection.RendererInfo.LastFailureStage);
            Assert.Equal(4, count);
            Assert.Equal(failReport, probe.LastGpuReport);
            Assert.False(metalLayerActive);
            Assert.True(cpuLayerActivated);

            using MacOsWindowRendererSession session = probe.TakeSession(gpuContext, in selection, metrics.DpiScale);
            Assert.True(session.IsBuiltInCpu);
            Assert.False(probe.HasUnclaimedResources);
        }

        // Partial failure cleanup: SoftwareInit succeeds (real RaviaSoftwareRenderer), PresenterInit fails ->
        // probe.Dispose() releases software handle cleanly (0 leaks).
        {
            var probe = new MacOsRendererStartupProbe(
                options,
                metrics,
                hasMetalLayer: () => false,
                getNativeSurfaceHandle: () => 0,
                createCpuPresenter: () => MacOsCpuBitmapPresenter.CreateDetached(metrics.PhysicalWidth, metrics.PhysicalHeight, metrics.DpiScale),
                surfaceFactory: null,
                presenterOverride: (_, _, _) => RaviaStartupProbeOutcome.Fail(
                    RaviaRendererBackendKind.BuiltInCpu,
                    RaviaRendererFailureStage.PresenterInit,
                    RaviaStatus.RenderFailed,
                    "Simulated presenter init error"));

            var req = new RaviaRendererSelectionRequest(
                AppRequestedMode: RaviaRendererMode.SoftwareOnly,
                PhysicalWidth: metrics.PhysicalWidth,
                PhysicalHeight: metrics.PhysicalHeight,
                DpiScale: metrics.DpiScale,
                MaxImageCacheBytes: options.MaxImageCacheBytes,
                RequireCpuPresenter: true);

            Span<RaviaRendererAttemptRecord> attempts = stackalloc RaviaRendererAttemptRecord[RaviaRendererSelector.MaxTotalAttempts];
            RaviaRendererSelectionResult failed = RaviaRendererSelector.Select(probe, in req, attempts, out _);
            Assert.False(failed.Succeeded);
            Assert.Equal(RaviaRendererFailureStage.PresenterInit, failed.Failure?.FailureStage);
            Assert.True(probe.HasUnclaimedResources);
            probe.Dispose();
            Assert.False(probe.HasUnclaimedResources);
        }
    }

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public void MF4_SecondaryWindowInheritance_ZeroWgpu_And_NonModalFailure()
    {
        var primarySelection = new RaviaRendererSelectionResult(
            Succeeded: true,
            PolicyResolution: RaviaRendererCli.ResolvePolicy(RaviaRendererMode.Auto, ["--renderer=software"], null),
            RendererInfo: RaviaRendererInfo.DefaultBuiltInCpu,
            Failure: null,
            TotalAttempts: 2,
            WgpuProbed: false);

        // Secondary failure exercises MacOsWindowManager.RunSecondaryStartupSequence on a real
        // MacOsWindowManager instance configured with UseRendererFailureReporter(modalReporter),
        // sharing the exact startup helper used by CreateSecondaryBackendAndSession:
        // verifies createMetalLayer == false, zero GPU probes, unattached secondary backend disposal,
        // typed RaviaRendererSelectionException, and zero invocation of the configured modal reporter.
        var modalReporter = new RecordingFailureReporter();
        RaviaAppConfiguration managerConfig = RaviaAppBuilder.Create()
            .UseRendererFailureReporter(modalReporter)
            .BuildConfiguration();
        var primaryOpts = new WindowOptions("MF4 Primary", 800f, 600f, RendererMode: RaviaRendererMode.Auto);
        var secondaryOpts = new WindowOptions(
            Title: "MF4 Secondary",
            LogicalWidth: 640f,
            LogicalHeight: 480f,
            RendererMode: RaviaRendererMode.Auto,
            MaxImageCacheBytes: CpuPixelBufferBounds.DefaultImageCacheBytes);

        using var manager = new MacOsWindowManager(primaryOpts, managerConfig);
        manager.RecordPrimaryRendererSelection(in primarySelection);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, manager.PrimaryRendererSelection.RendererInfo.ActiveBackend);

        bool? createdWithMetal = null;
        int secondaryDisposals = 0;
        int probeDisposals = 0;

        RaviaRendererSelectionException ex = Assert.Throws<RaviaRendererSelectionException>(() =>
            manager.RunSecondaryStartupSequence(
                secondaryOpts,
                createBackend: withMetal =>
                {
                    createdWithMetal = withMetal;
                    return new object();
                },
                disposeUnattachedBackend: _ => secondaryDisposals++,
                getMetrics: _ => ViewportMetrics.FromLogical(640f, 480f, 1f),
                createProbe: (_, _) => new DelegateStartupProbe(
                    isSoftwareCompiled: true,
                    maxHardwareAttempts: 1,
                    hardware: (_, _) => throw new InvalidOperationException("Secondary BuiltInCpu must never probe hardware GPU."),
                    systemSoftware: () => throw new InvalidOperationException("Secondary BuiltInCpu must never probe system software GPU."),
                    builtInCpu: (_, _, _) => RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu),
                    presenter: (_, _, _) => RaviaStartupProbeOutcome.Fail(
                        RaviaRendererBackendKind.BuiltInCpu,
                        RaviaRendererFailureStage.PresenterInit,
                        RaviaStatus.RenderFailed,
                        "Secondary presenter failed"),
                    onDispose: () => probeDisposals++),
                takeSession: (_, _, _) => new object(),
                out _,
                out _));

        Assert.False(createdWithMetal);
        Assert.Equal(1, secondaryDisposals);
        Assert.Equal(1, probeDisposals);
        Assert.Equal(RaviaRendererFailureStage.PresenterInit, ex.Failure.FailureStage);
        Assert.Equal(0, modalReporter.CallCount);

        // Secondary success via the same instance helper keeps createMetalLayer == false, zero GPU probes,
        // and zero modal reporter calls.
        bool? okWithMetal = null;
        int okDisposals = 0;
        int okProbeDisposals = 0;
        object secCreated = manager.RunSecondaryStartupSequence(
            secondaryOpts,
            createBackend: withMetal =>
            {
                okWithMetal = withMetal;
                return new object();
            },
            disposeUnattachedBackend: _ => okDisposals++,
            getMetrics: _ => ViewportMetrics.FromLogical(640f, 480f, 1f),
            createProbe: (_, _) => new DelegateStartupProbe(
                isSoftwareCompiled: true,
                maxHardwareAttempts: 1,
                hardware: (_, _) => throw new InvalidOperationException("Secondary BuiltInCpu must never probe hardware GPU."),
                systemSoftware: () => throw new InvalidOperationException("Secondary BuiltInCpu must never probe system software GPU."),
                builtInCpu: (_, _, _) => RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu),
                presenter: (_, _, _) => RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu),
                onDispose: () => okProbeDisposals++),
            takeSession: (_, _, _) => new object(),
            out object secToken,
            out RaviaRendererSelectionResult okSel);
        Assert.NotNull(secCreated);
        Assert.NotNull(secToken);
        Assert.False(okWithMetal);
        Assert.Equal(0, okDisposals);
        Assert.Equal(1, okProbeDisposals);
        Assert.True(okSel.Succeeded);
        Assert.False(okSel.WgpuProbed);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, okSel.RendererInfo.ActiveBackend);
        Assert.Equal(0, modalReporter.CallCount);

        // Secondary exception during takeSession still disposes probe & unattached backend and never invokes modalReporter.
        int throwDisposals = 0;
        int throwProbeDisposals = 0;
        _ = Assert.Throws<InvalidOperationException>(() =>
            manager.RunSecondaryStartupSequence(
                secondaryOpts,
                createBackend: _ => new object(),
                disposeUnattachedBackend: _ => throwDisposals++,
                getMetrics: _ => ViewportMetrics.FromLogical(640f, 480f, 1f),
                createProbe: (_, _) => new DelegateStartupProbe(
                    isSoftwareCompiled: true,
                    maxHardwareAttempts: 1,
                    hardware: (_, _) => throw new InvalidOperationException("No GPU"),
                    systemSoftware: () => throw new InvalidOperationException("No SysSW"),
                    builtInCpu: (_, _, _) => RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu),
                    presenter: (_, _, _) => RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu),
                    onDispose: () => throwProbeDisposals++),
                takeSession: (_, _, _) => throw new InvalidOperationException("Simulated TakeSession failure"),
                out object _,
                out _));
        Assert.Equal(1, throwDisposals);
        Assert.Equal(1, throwProbeDisposals);
        Assert.Equal(0, modalReporter.CallCount);

        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        // Secondary window inheriting BuiltInCpu (no Metal layer, zero wgpu probes).
        var secOptions = new WindowOptions(
            Title: "MF4 Secondary CPU Window",
            LogicalWidth: 320f,
            LogicalHeight: 200f,
            SmokeCheckMode: true,
            Material: WindowMaterial.HudWindow,
            EnableEdr: true,
            RendererMode: RaviaRendererMode.Auto);

        ViewportMetrics metrics = ViewportMetrics.FromLogical(320f, 200f, 1f);
        RaviaRendererSelectionRequest secReq = RaviaRendererSelectionRequest.CreateForSecondaryWindow(
            in primarySelection,
            metrics.PhysicalWidth,
            metrics.PhysicalHeight,
            metrics.DpiScale,
            secOptions.MaxImageCacheBytes,
            requireCpuPresenter: true);

        bool gpuProbed = false;
        using var secContext = new RaviaGpuContext();
        using var secProbe = new MacOsRendererStartupProbe(
            secOptions,
            metrics,
            hasMetalLayer: () => false,
            getNativeSurfaceHandle: () => 0,
            createCpuPresenter: () => MacOsCpuBitmapPresenter.CreateDetached(metrics.PhysicalWidth, metrics.PhysicalHeight, metrics.DpiScale),
            surfaceFactory: (in RaviaSurfaceDesc _, Span<RaviaAdapterAttemptInfo> _, out RaviaGpuSelectionReport report, out RaviaGpuSurface? surface) =>
            {
                gpuProbed = true;
                report = default;
                surface = null;
                return RaviaStatus.GpuInitFailed;
            });
        Span<RaviaRendererAttemptRecord> secAttempts = stackalloc RaviaRendererAttemptRecord[RaviaRendererSelector.MaxTotalAttempts];
        RaviaRendererSelectionResult secSel = RaviaRendererSelector.Select(secProbe, in secReq, secAttempts, out _);
        Assert.True(secSel.Succeeded);
        Assert.False(secSel.WgpuProbed);
        Assert.False(gpuProbed);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, secSel.RendererInfo.ActiveBackend);

        using MacOsWindowRendererSession secSession = secProbe.TakeSession(secContext, in secSel, metrics.DpiScale);
        Assert.True(secSession.IsBuiltInCpu);
    }

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public void MF6_SingleOwnerFailureReporting_AttemptTrace_DialogSuppression_And_WarmupSkip()
    {
        // 1. Single-owner sequencing: unattached backend is disposed STRICTLY BEFORE failure reporter runs,
        //    and reporter receives the full attempts slice exactly once.
        var order = new List<string>();
        var reporter = new RecordingFailureReporter { OrderLog = order };
        RaviaRendererResolution autoRes = RaviaRendererCli.ResolvePolicy(RaviaRendererMode.Auto, Array.Empty<string>(), null);

        bool started = MacOsWindowManager.TryRunPrimaryStartupSequence(
            in autoRes,
            isSoftwareCompiled: true,
            reporter,
            createBackend: _ =>
            {
                order.Add("create-backend");
                return new object();
            },
            disposeUnattachedBackend: _ => order.Add("dispose-backend"),
            createProbe: _ => new DelegateStartupProbe(
                isSoftwareCompiled: true,
                maxHardwareAttempts: 1,
                hardware: (_, _) => RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.HardwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.GpuInitFailed, "No HW GPU"),
                systemSoftware: () => RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.SystemSoftwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.Unsupported, "No SysSW GPU"),
                builtInCpu: (_, _, _) => RaviaStartupProbeOutcome.Fail(RaviaRendererBackendKind.BuiltInCpu, RaviaRendererFailureStage.SoftwareInit, RaviaStatus.OutOfMemory, "CPU OOM"),
                presenter: (_, _, _) => RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu),
                onDispose: () => order.Add("dispose-probe")),
            getMetrics: _ => ViewportMetrics.FromLogical(800f, 600f, 1f),
            maxImageCacheBytes: CpuPixelBufferBounds.DefaultImageCacheBytes,
            out object? backend,
            out RaviaRendererSelectionResult sel);

        Assert.False(started);
        Assert.Null(backend);
        Assert.Equal(1, reporter.CallCount);
        Assert.True(reporter.LastInteractiveSession);
        Assert.Equal(sel.TotalAttempts, reporter.LastAttempts.Length);
        Assert.Equal(3, reporter.LastAttempts.Length);
        int disposeBackendIdx = order.IndexOf("dispose-backend");
        int reportIdx = order.IndexOf("report-failure");
        Assert.True(disposeBackendIdx >= 0 && reportIdx > disposeBackendIdx);

        // 2. Formatter includes requested mode, stage, status, attempt trace, detail, and stage-specific remediation.
        RaviaRendererFailureInfo lastFailure = reporter.LastFailure;
        RaviaRendererFailureMessage formatted = RaviaRendererFailureFormatter.Format(in lastFailure, reporter.LastAttempts);
        Assert.Contains("Auto", formatted.InformativeText, StringComparison.Ordinal);
        Assert.Contains("AllBackendsFailed", formatted.InformativeText, StringComparison.Ordinal);
        Assert.Contains("OutOfMemory", formatted.InformativeText, StringComparison.Ordinal);
        Assert.Contains("BuiltInCpu", formatted.InformativeText, StringComparison.Ordinal);
        Assert.Contains("CPU OOM", formatted.InformativeText, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(formatted.Remediation));
        Assert.Contains(formatted.Remediation, formatted.ConsoleSummary, StringComparison.Ordinal);

        // Stage-specific remediation coverage across stages.
        RaviaRendererFailureStage[] stages =
        [
            RaviaRendererFailureStage.UnsupportedMode,
            RaviaRendererFailureStage.EnvironmentPolicyConflict,
            RaviaRendererFailureStage.AdapterEnumeration,
            RaviaRendererFailureStage.SurfaceCreation,
            RaviaRendererFailureStage.SoftwareInit,
            RaviaRendererFailureStage.PresenterInit,
            RaviaRendererFailureStage.AllBackendsFailed,
        ];
        foreach (RaviaRendererFailureStage stage in stages)
        {
            var info = new RaviaRendererFailureInfo(RaviaRendererMode.HardwareOnly, stage, (uint)RaviaStatus.GpuInitFailed, 1, "Summary", "Detail");
            RaviaRendererFailureMessage msg = RaviaRendererFailureFormatter.Format(in info, ReadOnlySpan<RaviaRendererAttemptRecord>.Empty);
            Assert.False(string.IsNullOrWhiteSpace(msg.Remediation));
            Assert.Contains(stage.ToString(), msg.InformativeText, StringComparison.Ordinal);
        }

        // 3. Non-blocking ConsoleRendererFailureReporter writes formatted summary cleanly.
        using var sw = new StringWriter();
        var consoleReporter = new ConsoleRendererFailureReporter(sw);
        consoleReporter.ReportTerminalFailure(in lastFailure, reporter.LastAttempts, isInteractiveSession: false);
        Assert.Contains("Renderer Startup Failed", sw.ToString(), StringComparison.Ordinal);

        // 4. Native dialog suppression matrix.
        Assert.True(RaviaRendererFailureFormatter.ShouldSuppressNativeDialog(isInteractiveSession: false, smokeCheckMode: false, suppressDialogEnvValue: null));
        Assert.True(RaviaRendererFailureFormatter.ShouldSuppressNativeDialog(isInteractiveSession: true, smokeCheckMode: true, suppressDialogEnvValue: null));
        Assert.True(RaviaRendererFailureFormatter.ShouldSuppressNativeDialog(isInteractiveSession: true, smokeCheckMode: false, suppressDialogEnvValue: "1"));
        Assert.True(RaviaRendererFailureFormatter.ShouldSuppressNativeDialog(isInteractiveSession: true, smokeCheckMode: false, suppressDialogEnvValue: " true "));
        Assert.True(RaviaRendererFailureFormatter.ShouldSuppressNativeDialog(isInteractiveSession: true, smokeCheckMode: false, suppressDialogEnvValue: "YES"));
        Assert.False(RaviaRendererFailureFormatter.ShouldSuppressNativeDialog(isInteractiveSession: true, smokeCheckMode: false, suppressDialogEnvValue: null));
        Assert.False(RaviaRendererFailureFormatter.ShouldSuppressNativeDialog(isInteractiveSession: true, smokeCheckMode: false, suppressDialogEnvValue: "0"));

        // 5. WarmupShaderCache SW1 skip check.
        Assert.True(RaviaApp.ShouldSkipShaderWarmup(RaviaRendererMode.SoftwareOnly, Array.Empty<string>(), null));
        Assert.True(RaviaApp.ShouldSkipShaderWarmup(RaviaRendererMode.Auto, ["--renderer=software"], null));
        Assert.True(RaviaApp.ShouldSkipShaderWarmup(RaviaRendererMode.Auto, Array.Empty<string>(), "software"));
        Assert.False(RaviaApp.ShouldSkipShaderWarmup(RaviaRendererMode.HardwareOnly, ["--renderer=software"], "software"));
        Assert.Equal(0, RaviaApp.WarmupShaderCache(scene: null, RaviaRendererMode.SoftwareOnly));

        // 6. Shared finishLaunching single-fire latch (isolated ref latch, never mutating static process state)
        //    & exception-path backend disposal & fail-closed trim/budget normalization.
        int testLatch = 0;
        Assert.True(MacOsWindowBackend.TryClaimSingleLaunch(ref testLatch));
        Assert.False(MacOsWindowBackend.TryClaimSingleLaunch(ref testLatch));
        Assert.False(MacOsWindowBackend.TryClaimSingleLaunch(ref testLatch));

        // Exception-path cleanup in TryRunPrimaryStartupSequence disposes unattached backend before rethrowing.
        int exceptionPathDisposals = 0;
        var exceptionReporter = new RecordingFailureReporter();
        _ = Assert.Throws<InvalidOperationException>(() =>
            MacOsWindowManager.TryRunPrimaryStartupSequence(
                in autoRes,
                isSoftwareCompiled: true,
                exceptionReporter,
                createBackend: _ => new object(),
                disposeUnattachedBackend: _ => exceptionPathDisposals++,
                createProbe: _ => throw new InvalidOperationException("Simulated probe init exception"),
                getMetrics: _ => ViewportMetrics.FromLogical(800f, 600f, 1f),
                maxImageCacheBytes: CpuPixelBufferBounds.DefaultImageCacheBytes,
                out _,
                out _));
        Assert.Equal(1, exceptionPathDisposals);
        Assert.Equal(0, exceptionReporter.CallCount);

        // Fail-closed aggressive image trim & MaxImageCacheBytes == 0 normalization.
        Assert.Equal(CpuPixelBufferBounds.DefaultImageCacheBytes, RaviaApp.ResolveEffectiveCpuImageCacheBudget(0UL));
        Assert.Equal(16UL * 1024 * 1024, RaviaApp.ResolveEffectiveCpuImageCacheBudget(16UL * 1024 * 1024));
        Assert.True(RaviaApp.EvaluateAggressiveImageTrim(verifyAggressiveTrim: false, hasInitialStats: false, hasPostTrimStats: false, postTrimResidentBytes: 123UL));
        Assert.False(RaviaApp.EvaluateAggressiveImageTrim(verifyAggressiveTrim: true, hasInitialStats: false, hasPostTrimStats: true, postTrimResidentBytes: 0UL));
        Assert.False(RaviaApp.EvaluateAggressiveImageTrim(verifyAggressiveTrim: true, hasInitialStats: true, hasPostTrimStats: false, postTrimResidentBytes: 0UL));
        Assert.False(RaviaApp.EvaluateAggressiveImageTrim(verifyAggressiveTrim: true, hasInitialStats: true, hasPostTrimStats: true, postTrimResidentBytes: 4096UL));
        Assert.True(RaviaApp.EvaluateAggressiveImageTrim(verifyAggressiveTrim: true, hasInitialStats: true, hasPostTrimStats: true, postTrimResidentBytes: 0UL));

        var okCpuStep = new FrameStepResult(FrameStepKind.FullRender, new RaviaRenderStats(1u, 4u, 2u, 0u));
        Assert.Equal(0, RaviaApp.EvaluateCpuSmokeGates(
            RaviaRendererInfo.DefaultBuiltInCpu,
            hasMetalLayer: false,
            okCpuStep,
            idleFrames: 0,
            themeSwapOk: true,
            gcDeltaBytes: 0,
            residentImageBytes: 1024UL,
            maxImageCacheBytes: 0UL,
            trimOk: true));

        // TryCreateCpuPresenter failure catches exceptions cleanly without leaking.
        var presenterFailProbe = new MacOsRendererStartupProbe(
            new WindowOptions("PresenterFail", 320f, 240f, SmokeCheckMode: true),
            ViewportMetrics.FromLogical(320f, 240f, 1f),
            hasMetalLayer: () => false,
            getNativeSurfaceHandle: () => 0,
            createCpuPresenter: () => throw new InvalidOperationException("Simulated presenter creation exception"));
        RaviaStartupProbeOutcome presenterFailOutcome = presenterFailProbe.TryCreateCpuPresenter(320u, 240u, 1f);
        Assert.False(presenterFailOutcome.Succeeded);
        Assert.Equal(RaviaRendererFailureStage.PresenterInit, presenterFailOutcome.FailureStage);
        Assert.False(presenterFailProbe.HasUnclaimedResources);
        presenterFailProbe.Dispose();
    }

    private static unsafe RaviaAdapterAttemptInfo CreateAttemptInfo(
        uint attemptIndex,
        RaviaRendererBackendKind backend,
        RaviaRendererFailureStage stage,
        RaviaStatus status,
        uint deviceType,
        uint vendorId,
        uint deviceId,
        RaviaAdapterAttemptFlags flags)
    {
        uint* words = stackalloc uint[8];
        words[0] = attemptIndex;
        words[1] = (uint)backend;
        words[2] = (uint)stage;
        words[3] = (uint)status;
        words[4] = deviceType;
        words[5] = vendorId;
        words[6] = deviceId;
        words[7] = (uint)flags;
        return *(RaviaAdapterAttemptInfo*)words;
    }

    private static unsafe RaviaGpuSelectionReport CreateSelectionReport(
        RaviaRendererBackendKind selectedBackend,
        RaviaRendererFailureStage failureStage,
        uint attemptCount,
        uint deviceType)
    {
        uint* words = stackalloc uint[6];
        words[0] = (uint)selectedBackend;
        words[1] = (uint)failureStage;
        words[2] = attemptCount;
        words[3] = deviceType;
        words[4] = 0u;
        words[5] = 0u;
        return *(RaviaGpuSelectionReport*)words;
    }
}
