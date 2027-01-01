using Ravia.Host;
using Xunit;
using static Ravia.Tests.Mobile.SafeAreaAndLifecycleTestsSupport;

namespace Ravia.Portable.Tests.Mobile;

public sealed class SafeAreaAndLifecycleTests
{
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
}
