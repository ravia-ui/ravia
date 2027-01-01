using Ravia.Gpu;
using Ravia.Host;
using Xunit;
using static Ravia.Tests.Mobile.SafeAreaAndLifecycleTestsSupport;

namespace Ravia.Rendering.Tests.Mobile;

public sealed class SafeAreaAndLifecycleTests
{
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
}
