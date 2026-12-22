using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests.Mobile;

public sealed class SafeAreaAndLifecycleTests
{
    [Fact]
    public void SafeAreaInsets_SanitizesAndComputesEffectiveBottom()
    {
        SafeAreaInsets sanitized = SafeAreaInsets.Sanitize(-5f, float.NaN, 34f, float.PositiveInfinity, 300f);
        Assert.Equal(0f, sanitized.Top);
        Assert.Equal(0f, sanitized.Right);
        Assert.Equal(34f, sanitized.Bottom);
        Assert.Equal(0f, sanitized.Left);
        Assert.Equal(300f, sanitized.KeyboardBottom);
        Assert.Equal(300f, sanitized.EffectiveBottom);
        Assert.False(sanitized.IsZero);

        SafeAreaInsets chromeOnly = SafeAreaInsets.Sanitize(59f, 0f, 34f, 0f, 0f);
        Assert.Equal(34f, chromeOnly.EffectiveBottom);
        Assert.True(SafeAreaInsets.Zero.IsZero);
        Assert.True(chromeOnly.ApproximatelyEquals(new SafeAreaInsets(59.005f, 0f, 34f, 0f, 0f)));
        Assert.False(chromeOnly.ApproximatelyEquals(new SafeAreaInsets(59f, 0f, 34f, 0f, 12f)));
    }

    [Fact]
    public void SafeAreaOnlyChange_SkipsSwapchainResize_AndInvalidatesMemoizedChildrenAcrossSettle()
    {
        var root = new SafeAreaRootComponent();
        var scene = new ComponentScene<SafeAreaRootComponent>(root);
        using var arena = new FrameArena();
        var renderer = new TrackingRenderer();
        var metrics = ViewportMetrics.FromLogical(390f, 844f, 3f, new SafeAreaInsets(Top: 59f, Bottom: 34f));
        var controller = new FrameLoopController(scene, arena, renderer, metrics);

        // Initial frame with settle pass exercises double-BeginFrame while preserving SafeAreaEpoch.
        FrameStepResult r1 = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, r1.Kind);
        Assert.Equal(1, root.SafeChild!.RenderCount);
        Assert.Equal(59f, root.SafeChild.LastSeenSafeArea.Top);
        Assert.Equal(34f, root.SafeChild.LastSeenSafeArea.EffectiveBottom);
        Assert.Equal(0, renderer.ResizeCount);

        // Re-render root with unchanged safe area: clean child hits memoization fast path!
        root.ForceDirty();
        FrameStepResult r2 = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, r2.Kind);
        Assert.Equal(1, root.SafeChild.RenderCount);
        Assert.True(scene.Host.MemoizedSubtreeHitCount >= 1);

        // Software keyboard slides up -> safe-area-only change must NOT call renderer.Resize,
        // and MUST invalidate memoized child so it sees the new KeyboardBottom!
        FrameStepResult r3 = controller.HandleSafeAreaChanged(new SafeAreaInsets(Top: 59f, Bottom: 34f, KeyboardBottom: 310f));
        Assert.Equal(FrameStepKind.FullRender, r3.Kind);
        Assert.Equal(0, renderer.ResizeCount);
        Assert.Equal(2, root.SafeChild.RenderCount);
        Assert.Equal(310f, root.SafeChild.LastSeenSafeArea.EffectiveBottom);

        // Identical safe area is a no-op (Idle).
        FrameStepResult r4 = controller.HandleSafeAreaChanged(new SafeAreaInsets(Top: 59f, Bottom: 34f, KeyboardBottom: 310f));
        Assert.Equal(FrameStepKind.Idle, r4.Kind);
        Assert.Equal(0, renderer.ResizeCount);

        // Actual physical size change DOES call renderer.Resize.
        FrameStepResult r5 = controller.HandleResize(ViewportMetrics.FromLogical(844f, 390f, 3f, new SafeAreaInsets(Left: 59f, Right: 59f, Bottom: 21f)));
        Assert.Equal(FrameStepKind.FullRender, r5.Kind);
        Assert.Equal(1, renderer.ResizeCount);
        Assert.Equal(3, root.SafeChild.RenderCount);
    }

    [Fact]
    public void LifecycleBackground_MemoryPressure_AndSurfaceSuspendResume_EnforceTrimAndDrawGuards()
    {
        var root = new SafeAreaRootComponent();
        var scene = new ComponentScene<SafeAreaRootComponent>(root);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var imageManager = new ImageCacheManager(gpu);

        int nonAggressiveTrims = 0;
        int aggressiveTrims = 0;
        imageManager.SetTrimGpuCacheHandler(aggressive =>
        {
            if (aggressive)
            {
                aggressiveTrims++;
            }
            else
            {
                nonAggressiveTrims++;
            }
        });
        scene.AttachPlatformServices(gpu, clipboard: null, imageManager);

        var renderer1 = new TrackingRenderer();
        var controller = new FrameLoopController(scene, arena, renderer1, ViewportMetrics.FromLogical(390f, 844f, 3f));

        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(1, renderer1.RenderCount);

        // Warning memory pressure -> non-aggressive trim + component callback.
        controller.HandleMemoryPressure(MemoryPressureLevel.Warning);
        Assert.Equal(1, nonAggressiveTrims);
        Assert.Equal(0, aggressiveTrims);
        Assert.Equal(MemoryPressureLevel.Warning, root.LastMemoryPressure);

        // Critical memory pressure -> aggressive trim + component callback.
        controller.HandleMemoryPressure(MemoryPressureLevel.Critical);
        Assert.Equal(1, aggressiveTrims);
        Assert.Equal(MemoryPressureLevel.Critical, root.LastMemoryPressure);

        // Start a spring animation, then enter Background -> aggressive trim, animations paused, StepIfDirty blocked!
        root.TriggerSpring();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(controller.HasActiveAnimations);

        controller.HandleLifecycleChanged(AppLifecycleState.Background);
        Assert.Equal(AppLifecycleState.Background, controller.CurrentLifecycleState);
        Assert.Equal(AppLifecycleState.Background, root.LastLifecycleState);
        Assert.Equal(2, aggressiveTrims);
        Assert.False(controller.HasActiveAnimations);
        Assert.False(controller.IsDirty);
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);

        // Android SurfaceDestroyed -> SuspendSurface blocks rendering even after returning Active.
        controller.SuspendSurface();
        Assert.False(controller.IsSurfaceAttached);
        controller.HandleLifecycleChanged(AppLifecycleState.Active);
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);

        // Android SurfaceCreated -> ResumeSurface rebinds a fresh renderer and immediately repaints dirty scene.
        var renderer2 = new TrackingRenderer();
        controller.ResumeSurface(renderer2);
        Assert.True(controller.IsSurfaceAttached);
        Assert.True(controller.IsDirty);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(1, renderer2.RenderCount);
        Assert.True(renderer2.ThemeSetCount >= 1);
    }

    private sealed class SafeAreaRootComponent : RaviaComponent
    {
        private bool _springActive;

        public SafeAreaChildComponent? SafeChild { get; private set; }
        public AppLifecycleState? LastLifecycleState { get; private set; }
        public MemoryPressureLevel? LastMemoryPressure { get; private set; }

        public void ForceDirty() => StateHasChanged();

        public void TriggerSpring()
        {
            _springActive = !_springActive;
            StateHasChanged();
        }

        protected override void OnLifecycleChanged(AppLifecycleState state) => LastLifecycleState = state;
        protected override void OnMemoryPressure(MemoryPressureLevel level) => LastMemoryPressure = level;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = UseSpring(ref b, 1u, _springActive ? 100f : 0f);
            b.OpenScrollView(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) }, ScrollDirection.Vertical, true, selfId.Value, 1u);

            if (!b.TryGetChild(selfId, 1u, 0u, out SafeAreaChildComponent? child, out ComponentId childId))
            {
                child = new SafeAreaChildComponent();
                childId = b.MountChild(selfId, 1u, 0u, child);
            }

            SafeChild = child;
            b.RenderChild(child, childId, paramsChanged: false);
            b.CloseScrollView();
        }
    }

    private sealed class SafeAreaChildComponent : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public SafeAreaInsets LastSeenSafeArea { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            LastSeenSafeArea = b.SafeAreaInsets;
            b.OpenBox(Style.Default with
            {
                Padding = new Edges(b.SafeAreaInsets.Top, b.SafeAreaInsets.Right, b.SafeAreaInsets.EffectiveBottom, b.SafeAreaInsets.Left),
            }, selfId.Value, 10u);
            b.CloseBox();
        }
    }

    private sealed class TrackingRenderer : IFrameRenderer
    {
        public int ResizeCount { get; private set; }
        public int RenderCount { get; private set; }
        public int ThemeSetCount { get; private set; }

        public void Resize(uint physicalWidth, uint physicalHeight) => ResizeCount++;
        public void SetTheme(in ThemePalette palette) => ThemeSetCount++;
        public bool ComputeLayoutOnly(FrameArena arena) => true;

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            RenderCount++;
            return new RaviaRenderStats(1, arena.NodeCount, 0, 0);
        }

        public RaviaRenderStats RedrawCached() => new(1, 1, 0, 0);
    }
}
