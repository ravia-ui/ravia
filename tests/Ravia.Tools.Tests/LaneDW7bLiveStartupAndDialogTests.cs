using Ravia.Gpu;
using Ravia.Host;
using Ravia.Host.MacOS;
using Ravia.Samples.M14.Shared;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.LaneDW7bLiveStartupAndDialogTestsSupport;

namespace Ravia.Tools.Tests;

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
}
