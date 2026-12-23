using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Host.MacOS;
using Ravia.Samples.M14.Shared;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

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
    private sealed class ViewportRootWrapper(M14SharedFormScene child) : RaviaComponent
    {
        private readonly M14SharedFormScene _child = child;

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenCol(in root, selfId.Value, stableKey: 1u);
            if (!b.TryGetChild(selfId, callSiteId: 1u, stableKey: 2u, out M14SharedFormScene? mounted, out ComponentId childId))
            {
                mounted = _child;
                childId = b.MountChild(selfId, callSiteId: 1u, stableKey: 2u, mounted);
            }

            b.RenderChild(mounted, childId, paramsChanged: false);
            b.CloseCol();
        }
    }

    private sealed class RecordingFailureReporter : IRendererFailureReporter
    {
        public int CallCount { get; private set; }
        public RaviaRendererFailureInfo LastFailure { get; private set; }
        public RaviaRendererAttemptRecord[] LastAttempts { get; private set; } = Array.Empty<RaviaRendererAttemptRecord>();
        public bool LastInteractiveSession { get; private set; }
        public List<string>? OrderLog { get; set; }

        public void ReportTerminalFailure(
            in RaviaRendererFailureInfo failure,
            ReadOnlySpan<RaviaRendererAttemptRecord> attempts,
            bool isInteractiveSession)
        {
            CallCount++;
            LastFailure = failure;
            LastAttempts = attempts.ToArray();
            LastInteractiveSession = isInteractiveSession;
            OrderLog?.Add("report-failure");
        }
    }

    private sealed class DelegateStartupProbe(
        bool isSoftwareCompiled,
        int maxHardwareAttempts,
        Func<int, bool, RaviaStartupProbeOutcome> hardware,
        Func<RaviaStartupProbeOutcome> systemSoftware,
        Func<uint, uint, ulong, RaviaStartupProbeOutcome> builtInCpu,
        Func<uint, uint, float, RaviaStartupProbeOutcome> presenter,
        Action? onDispose = null) : IRendererStartupProbe, IDisposable
    {
        public bool IsSoftwareCompiled => isSoftwareCompiled;
        public int MaxHardwareAttempts => maxHardwareAttempts;
        public RaviaStartupProbeOutcome TryCreateHardware(int attemptIndex, bool disallowSystemSoftwareAdapter) =>
            hardware(attemptIndex, disallowSystemSoftwareAdapter);
        public RaviaStartupProbeOutcome TryCreateSystemSoftware() => systemSoftware();
        public RaviaStartupProbeOutcome TryCreateBuiltInCpu(uint physicalWidth, uint physicalHeight, ulong maxImageCacheBytes) =>
            builtInCpu(physicalWidth, physicalHeight, maxImageCacheBytes);
        public RaviaStartupProbeOutcome TryCreateCpuPresenter(uint physicalWidth, uint physicalHeight, float dpiScale) =>
            presenter(physicalWidth, physicalHeight, dpiScale);
        public void Dispose() => onDispose?.Invoke();
    }

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public void MF1_CliPolicyResolution_Precedence_Handoff_And_ZeroGc()
    {
        // TryParseArgs matrix (valid, case-insensitive, last-wins, invalid, missing).
        RaviaRendererCliParseResult none = RaviaRendererCli.TryParseArgs(["--tab=d", "--smoke-check"]);
        Assert.False(none.Found);
        Assert.False(none.IsValid);
        Assert.Null(none.RawValue);

        RaviaRendererCliParseResult sw = RaviaRendererCli.TryParseArgs(["--renderer=hardware", "--renderer=software"]);
        Assert.True(sw.Found);
        Assert.True(sw.IsValid);
        Assert.Equal(RaviaRendererMode.SoftwareOnly, sw.Mode);
        Assert.False(sw.ForceSystemSoftwareAdapter);
        Assert.Equal("--renderer=software", sw.RawValue);

        RaviaRendererCliParseResult sysSw = RaviaRendererCli.TryParseArgs(["--renderer=SYSTEM-SOFTWARE"]);
        Assert.True(sysSw.Found);
        Assert.True(sysSw.IsValid);
        Assert.Equal(RaviaRendererMode.Auto, sysSw.Mode);
        Assert.True(sysSw.ForceSystemSoftwareAdapter);

        RaviaRendererCliParseResult bogus = RaviaRendererCli.TryParseArgs(["--renderer=bogus"]);
        Assert.True(bogus.Found);
        Assert.False(bogus.IsValid);

        // Explicit app HardwareOnly / SoftwareOnly never downgrade or upgrade.
        RaviaRendererResolution hwLocked = RaviaRendererCli.ResolvePolicy(
            RaviaRendererMode.HardwareOnly,
            ["--renderer=software"],
            environmentValue: "software",
            forceSystemSoftwareAdapter: true);
        Assert.Equal(RaviaRendererMode.HardwareOnly, hwLocked.RequestedMode);
        Assert.Equal(RaviaRendererMode.HardwareOnly, hwLocked.EffectiveMode);
        Assert.Equal(RaviaRendererPreferenceSource.AppPolicy, hwLocked.Source);
        Assert.False(hwLocked.PreferSystemSoftwareAdapter);
        Assert.True(hwLocked.IgnoredEnvironmentOverride);

        RaviaRendererResolution swLocked = RaviaRendererCli.ResolvePolicy(
            RaviaRendererMode.SoftwareOnly,
            ["--renderer=hardware"],
            environmentValue: "hardware",
            forceSystemSoftwareAdapter: true);
        Assert.Equal(RaviaRendererMode.SoftwareOnly, swLocked.EffectiveMode);
        Assert.Equal(RaviaRendererPreferenceSource.AppPolicy, swLocked.Source);
        Assert.True(swLocked.IgnoredEnvironmentOverride);

        // Auto + forceSystemSoftwareAdapter wins over CLI & env.
        RaviaRendererResolution testOverride = RaviaRendererCli.ResolvePolicy(
            RaviaRendererMode.Auto,
            ["--renderer=software"],
            environmentValue: "hardware",
            forceSystemSoftwareAdapter: true);
        Assert.Equal(RaviaRendererMode.Auto, testOverride.EffectiveMode);
        Assert.Equal(RaviaRendererPreferenceSource.TestOverride, testOverride.Source);
        Assert.True(testOverride.PreferSystemSoftwareAdapter);

        // Auto + valid CLI flag wins over RAVIA_RENDERER and records IgnoredEnvironmentOverride.
        RaviaRendererResolution cliWins = RaviaRendererCli.ResolvePolicy(
            RaviaRendererMode.Auto,
            ["--renderer=system-software"],
            environmentValue: "software");
        Assert.Equal(RaviaRendererMode.Auto, cliWins.RequestedMode);
        Assert.Equal(RaviaRendererMode.Auto, cliWins.EffectiveMode);
        Assert.Equal(RaviaRendererPreferenceSource.EnvironmentOverride, cliWins.Source);
        Assert.True(cliWins.PreferSystemSoftwareAdapter);
        Assert.True(cliWins.IgnoredEnvironmentOverride);
        Assert.True(cliWins.IsEnvironmentValueValid);

        // Auto + --renderer=auto overrides conflicting env var cleanly with Source = Default.
        RaviaRendererResolution cliAuto = RaviaRendererCli.ResolvePolicy(
            RaviaRendererMode.Auto,
            ["--renderer=auto"],
            environmentValue: "software");
        Assert.Equal(RaviaRendererMode.Auto, cliAuto.EffectiveMode);
        Assert.Equal(RaviaRendererPreferenceSource.Default, cliAuto.Source);
        Assert.False(cliAuto.PreferSystemSoftwareAdapter);
        Assert.True(cliAuto.IgnoredEnvironmentOverride);

        // Auto + invalid --renderer=bogus falls back to RAVIA_RENDERER.
        RaviaRendererResolution bogusFallback = RaviaRendererCli.ResolvePolicy(
            RaviaRendererMode.Auto,
            ["--renderer=bogus"],
            environmentValue: "software");
        Assert.Equal(RaviaRendererMode.SoftwareOnly, bogusFallback.EffectiveMode);
        Assert.Equal(RaviaRendererPreferenceSource.EnvironmentOverride, bogusFallback.Source);
        Assert.True(bogusFallback.IsEnvironmentValueValid);

        // InheritedPolicyResolution handoff with InheritedBackend == null preserves exact SW1 metadata.
        bool hardwareCalled = false;
        bool sysSwCalled = false;
        var probe = new DelegateStartupProbe(
            isSoftwareCompiled: true,
            maxHardwareAttempts: 1,
            hardware: (_, _) =>
            {
                hardwareCalled = true;
                return RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.HardwareGpu, "Mock HW");
            },
            systemSoftware: () =>
            {
                sysSwCalled = true;
                return RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.SystemSoftwareGpu, "Mock SysSW", isFallbackAdapter: true);
            },
            builtInCpu: (_, _, _) => RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu),
            presenter: (_, _, _) => RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu));

        var handoffReq = new RaviaRendererSelectionRequest(
            AppRequestedMode: cliWins.RequestedMode,
            PhysicalWidth: 640u,
            PhysicalHeight: 480u,
            DpiScale: 1f,
            RequireCpuPresenter: true,
            InheritedBackend: null,
            InheritedPolicyResolution: cliWins);
        Span<RaviaRendererAttemptRecord> attempts = stackalloc RaviaRendererAttemptRecord[RaviaRendererSelector.MaxTotalAttempts];
        RaviaRendererSelectionResult handoffRes = RaviaRendererSelector.Select(probe, in handoffReq, attempts, out int count);
        Assert.True(handoffRes.Succeeded);
        Assert.False(hardwareCalled);
        Assert.True(sysSwCalled);
        Assert.Equal(1, count);
        Assert.Equal(RaviaRendererBackendKind.SystemSoftwareGpu, handoffRes.RendererInfo.ActiveBackend);
        Assert.Equal(RaviaRendererMode.Auto, handoffRes.PolicyResolution.RequestedMode);
        Assert.True(handoffRes.PolicyResolution.PreferSystemSoftwareAdapter);
        Assert.True(handoffRes.PolicyResolution.IgnoredEnvironmentOverride);

        // Builder extensions store explicit args and custom failure reporter.
        var reporter = new RecordingFailureReporter();
        string[] customArgs = ["--renderer=software"];
        RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
            .UseRendererArgs(customArgs)
            .UseRendererFailureReporter(reporter)
            .BuildConfiguration();
        Assert.Same(customArgs, cfg.ResolveCommandLineArgs());
        Assert.Same(reporter, cfg.ResolveFailureReporter(isInteractiveSession: true));

        // 0 B GC gate on TryParseArgs and ResolvePolicy.
        string[] gcArgs = ["--tab=d", "--renderer=system-software"];
        _ = RaviaRendererCli.TryParseArgs(gcArgs);
        _ = RaviaRendererCli.ResolvePolicy(RaviaRendererMode.Auto, gcArgs, "software");
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            RaviaRendererCliParseResult p = RaviaRendererCli.TryParseArgs(gcArgs);
            RaviaRendererResolution r = RaviaRendererCli.ResolvePolicy(RaviaRendererMode.Auto, gcArgs, "software");
            Assert.True(p.IsValid);
            Assert.True(r.PreferSystemSoftwareAdapter);
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - gcBefore);
    }

    [Fact]
    [Trait(RaviaTestTraits.BackendCategory, RaviaTestTraits.CpuOnly)]
    public void MF2_LiveMacOs_SoftwareOnly_ZeroMetalLayer_ZeroWgpu_And_PreWindowFastFail()
    {
        // Part A: Pre-window uncompiled SoftwareOnly fast-fail (0 windows created).
        RaviaRendererResolution swResolution = RaviaRendererCli.ResolvePolicy(
            RaviaRendererMode.SoftwareOnly,
            Array.Empty<string>(),
            environmentValue: null);
        var reporter = new RecordingFailureReporter();
        int backendCreations = 0;
        bool ok = MacOsWindowManager.TryRunPrimaryStartupSequence(
            in swResolution,
            isSoftwareCompiled: false,
            reporter,
            createBackend: _ =>
            {
                backendCreations++;
                return new object();
            },
            disposeUnattachedBackend: _ => { },
            createProbe: _ => throw new InvalidOperationException("Probe must not be created on pre-window fast-fail."),
            getMetrics: _ => ViewportMetrics.FromLogical(320f, 240f, 1f),
            maxImageCacheBytes: CpuPixelBufferBounds.DefaultImageCacheBytes,
            out object? created,
            out _);
        Assert.False(ok);
        Assert.Null(created);
        Assert.Equal(0, backendCreations);
        Assert.Equal(1, reporter.CallCount);
        Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, reporter.LastFailure.FailureStage);
        Assert.Single(reporter.LastAttempts);
        Assert.Equal(RaviaRendererFailureStage.UnsupportedMode, reporter.LastAttempts[0].FailureStage);

        // Part B: Real macOS SoftwareOnly startup via MacOsRendererStartupProbe + RaviaSoftwareRenderer + MacOsCpuBitmapPresenter
        // (detached CALayer avoids off-main-thread NSWindow creation in xUnit; live NSWindow is verified via --renderer=software --smoke-check).
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        var options = new WindowOptions(
            Title: "MF2 SoftwareOnly Window",
            LogicalWidth: 320f,
            LogicalHeight: 240f,
            SmokeCheckMode: true,
            RendererMode: RaviaRendererMode.SoftwareOnly);

        ViewportMetrics metrics = ViewportMetrics.FromLogical(320f, 240f, 1f);
        bool hasMetalLayer = false;
        bool gpuSurfaceFactoryCalled = false;
        using var gpuContext = new RaviaGpuContext();
        using var probe = new MacOsRendererStartupProbe(
            options,
            metrics,
            hasMetalLayer: () => hasMetalLayer,
            getNativeSurfaceHandle: () => 0,
            createCpuPresenter: () => MacOsCpuBitmapPresenter.CreateDetached(metrics.PhysicalWidth, metrics.PhysicalHeight, metrics.DpiScale),
            surfaceFactory: (in RaviaSurfaceDesc _, Span<RaviaAdapterAttemptInfo> _, out RaviaGpuSelectionReport report, out RaviaGpuSurface? surface) =>
            {
                gpuSurfaceFactoryCalled = true;
                report = default;
                surface = null;
                return RaviaStatus.GpuInitFailed;
            });

        var req = new RaviaRendererSelectionRequest(
            AppRequestedMode: RaviaRendererMode.SoftwareOnly,
            PhysicalWidth: metrics.PhysicalWidth,
            PhysicalHeight: metrics.PhysicalHeight,
            DpiScale: metrics.DpiScale,
            MaxImageCacheBytes: options.MaxImageCacheBytes,
            RequireCpuPresenter: true,
            InheritedPolicyResolution: swResolution);

        Span<RaviaRendererAttemptRecord> attempts = stackalloc RaviaRendererAttemptRecord[RaviaRendererSelector.MaxTotalAttempts];
        RaviaRendererSelectionResult selection = RaviaRendererSelector.Select(probe, in req, attempts, out int count);
        Assert.True(selection.Succeeded);
        Assert.False(selection.WgpuProbed);
        Assert.False(gpuSurfaceFactoryCalled);
        Assert.False(hasMetalLayer);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, selection.RendererInfo.ActiveBackend);
        Assert.False(selection.RendererInfo.WgpuInitialized);
        Assert.Equal(RenderCapabilities.None, selection.RendererInfo.ActiveCapabilities);
        Assert.Equal(2, count);

        using MacOsWindowRendererSession session = probe.TakeSession(gpuContext, in selection, metrics.DpiScale);
        Assert.True(session.IsBuiltInCpu);
        Assert.Null(session.GpuSurface);
        Assert.NotNull(session.SoftwareRenderer);
        Assert.NotNull(session.CpuPresenter);

        _ = RaviaGoldenFont.EnsureRegistered();
        using var arena = new FrameArena();
        var root = new ViewportRootWrapper(new M14SharedFormScene());
        var scene = new ComponentScene<ViewportRootWrapper>(root);
        var controller = new FrameLoopController(scene, arena, session.FrameRenderer, metrics);
        _ = controller.SetRenderCapabilities(RenderCapabilities.None);

        // Warmup frames.
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        root.MarkDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        // Idle frame verification.
        int framesBeforeIdle = controller.TotalPresentedFrames;
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);
        Assert.Equal(framesBeforeIdle, controller.TotalPresentedFrames);

        // Steady-state 0 B GC gate across live macOS CPU window presentation.
        bool allFullRender = true;
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5; i++)
        {
            root.MarkDirty();
            FrameStepResult step = controller.StepIfDirty();
            allFullRender &= step.Kind == FrameStepKind.FullRender;
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        Assert.True(allFullRender);
        Assert.Equal(0L, gcDelta);
    }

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
    public void MF5_CpuWindowLifecycle_ResizeClamp_Dpi_Expose_Sw2ThemeSwap_And_ZeroGc()
    {
        // Resize clamp verification across oversized and fractional DPI dimensions.
        ViewportMetrics oversized = ViewportMetrics.FromLogical(12000f, 12000f, 2f);
        ViewportMetrics clamped = DesktopRendererStartupCoordinator.ClampMetricsForCpuResize(oversized);
        Assert.True(CpuPixelBufferBounds.TryComputeBufferLength(clamped.PhysicalWidth, clamped.PhysicalHeight, out ulong clampedBytes, out bool exceeds));
        Assert.False(exceeds);
        Assert.True(clampedBytes <= CpuPixelBufferBounds.MaxBufferBytes);

        ViewportMetrics fractionalOversized = ViewportMetrics.FromLogical(6000f, 6000f, 1.5f);
        ViewportMetrics clampedFractional = DesktopRendererStartupCoordinator.ClampMetricsForCpuResize(fractionalOversized);
        Assert.True(CpuPixelBufferBounds.TryComputeBufferLength(clampedFractional.PhysicalWidth, clampedFractional.PhysicalHeight, out _, out _));

        // Verify CPU smoke gates evaluator.
        var okCpuStep = new FrameStepResult(FrameStepKind.FullRender, new RaviaRenderStats(1u, 4u, 2u, 0u));
        Assert.Equal(0, RaviaApp.EvaluateCpuSmokeGates(RaviaRendererInfo.DefaultBuiltInCpu, hasMetalLayer: false, okCpuStep, idleFrames: 0, themeSwapOk: true, gcDeltaBytes: 0, residentImageBytes: 0, maxImageCacheBytes: 48UL * 1024 * 1024, trimOk: true));
        Assert.Equal(1, RaviaApp.EvaluateCpuSmokeGates(RaviaRendererInfo.DefaultBuiltInCpu, hasMetalLayer: true, okCpuStep, idleFrames: 0, themeSwapOk: true, gcDeltaBytes: 0, residentImageBytes: 0, maxImageCacheBytes: 48UL * 1024 * 1024, trimOk: true));
        Assert.Equal(1, RaviaApp.EvaluateCpuSmokeGates(RaviaRendererInfo.DefaultHardware, hasMetalLayer: false, okCpuStep, idleFrames: 0, themeSwapOk: true, gcDeltaBytes: 0, residentImageBytes: 0, maxImageCacheBytes: 48UL * 1024 * 1024, trimOk: true));
        Assert.Equal(1, RaviaApp.EvaluateCpuSmokeGates(RaviaRendererInfo.DefaultBuiltInCpu, hasMetalLayer: false, okCpuStep, idleFrames: 1, themeSwapOk: true, gcDeltaBytes: 0, residentImageBytes: 0, maxImageCacheBytes: 48UL * 1024 * 1024, trimOk: true));
        Assert.Equal(1, RaviaApp.EvaluateCpuSmokeGates(RaviaRendererInfo.DefaultBuiltInCpu, hasMetalLayer: false, okCpuStep, idleFrames: 0, themeSwapOk: false, gcDeltaBytes: 0, residentImageBytes: 0, maxImageCacheBytes: 48UL * 1024 * 1024, trimOk: true));
        Assert.Equal(1, RaviaApp.EvaluateCpuSmokeGates(RaviaRendererInfo.DefaultBuiltInCpu, hasMetalLayer: false, okCpuStep, idleFrames: 0, themeSwapOk: true, gcDeltaBytes: 32, residentImageBytes: 0, maxImageCacheBytes: 48UL * 1024 * 1024, trimOk: true));

        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        using var context = new RaviaGpuContext();
        _ = RaviaGoldenFont.EnsureRegistered();
        var swOpts = new RaviaSoftwareRendererOptions
        {
            Width = 320u,
            Height = 240u,
            PreferredFormat = RaviaCpuPixelFormat.Bgra8Premul,
            Flags = 0u,
            MaxImageCacheBytes = CpuPixelBufferBounds.DefaultImageCacheBytes,
        };
        using var software = new RaviaSoftwareRenderer(in swOpts);
        using MacOsCpuBitmapPresenter presenter = MacOsCpuBitmapPresenter.CreateDetached(320u, 240u, dpiScale: 1f);
        using var cpuRenderer = new CpuFrameRenderer(context, software, presenter, RaviaRendererMode.SoftwareOnly, initialDpiScale: 1f);
        using var arena = new FrameArena();
        var root = new ViewportRootWrapper(new M14SharedFormScene());
        var scene = new ComponentScene<ViewportRootWrapper>(root);
        var controller = new FrameLoopController(scene, arena, cpuRenderer, ViewportMetrics.FromLogical(320f, 240f, 1f));
        _ = controller.SetRenderCapabilities(RenderCapabilities.None);

        // Initial render.
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(RenderCapabilities.None, controller.RendererInfo.ActiveCapabilities);

        // Resize + DPI switch 1x -> 2x -> 1x (HandleResize renders synchronously).
        Assert.Equal(FrameStepKind.FullRender, controller.HandleResize(ViewportMetrics.FromLogical(240f, 180f, 2f)).Kind);
        Assert.Equal(480u, presenter.PresentedWidth);
        Assert.Equal(360u, presenter.PresentedHeight);
        Assert.Equal(2f, presenter.DpiScale);

        Assert.Equal(FrameStepKind.FullRender, controller.HandleResize(ViewportMetrics.FromLogical(320f, 240f, 1f)).Kind);
        Assert.Equal(1f, presenter.DpiScale);

        // Expose invalidation + text input.
        cpuRenderer.InvalidatePresenter();
        controller.MarkDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        _ = controller.HandleTextInput("a"u8);

        // SW2 theme swap stage on BuiltInCpu -> FullRender (not CachedThemeRedraw).
        int fullBeforeSwap = controller.FullRenderCount;
        int cachedBeforeSwap = controller.CachedRedrawCount;
        Assert.True(RaviaApp.RunSmokeThemeSwapStage(controller, enableThemeToggleKey: false, out FrameStepResult swapStep));
        Assert.Equal(FrameStepKind.FullRender, swapStep.Kind);
        Assert.Equal(fullBeforeSwap + 1, controller.FullRenderCount);
        Assert.Equal(cachedBeforeSwap, controller.CachedRedrawCount);

        // Idle check: 0 frames.
        int framesBeforeIdle = controller.TotalPresentedFrames;
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);
        Assert.Equal(framesBeforeIdle, controller.TotalPresentedFrames);

        // Warmup + steady-state 0 B GC check.
        root.MarkDirty();
        _ = controller.StepIfDirty();
        bool allFullRender = true;
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 4; i++)
        {
            root.MarkDirty();
            FrameStepResult step = controller.StepIfDirty();
            allFullRender &= step.Kind == FrameStepKind.FullRender;
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        Assert.True(allFullRender);
        Assert.Equal(0L, gcDelta);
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
