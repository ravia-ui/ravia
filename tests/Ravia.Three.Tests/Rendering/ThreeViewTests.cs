using Ravia.Host;
using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary><see cref="ThreeView"/> (plan F1b B9/B10, F1b-1 scope): sizing, aspect, frame loop and ticks.</summary>
public sealed class ThreeViewTests
{
    private static Scene GreenBox()
    {
        var scene = new Scene();
        scene.Add(new Mesh(new BoxGeometry(1, 1, 1), new MeshBasicMaterial { Color = new Color(0x00ff00) }));
        return scene;
    }

    [Fact]
    public void AutoSizeAndAutoAspect_FollowLayout_PixelRatioCappedAtTwo()
    {
        var camera = new PerspectiveCamera(75, 1, 0.1f, 100);
        using var rig = new ThreeTestRig(96, 48, dpi: 3f, camera: camera);
        _ = rig.Harness.Controller.StepIfDirty();
        Vector2 size = default;
        rig.Renderer.GetSize(ref size);
        Assert.Equal(32f, size.X);
        Assert.Equal(16f, size.Y);
        Assert.Equal(2f, rig.Renderer.GetPixelRatio());
        Assert.Equal(2f, camera.Aspect);
        rig.Renderer.GetDrawingBufferSize(ref size);
        Assert.Equal(64f, size.X);
    }

    [Fact]
    public void Dpr_OverridesThePixelRatioCap_AndOrthographicIsUntouched()
    {
        var ortho = new OrthographicCamera();
        using var rig = new ThreeTestRig(64, 32, dpi: 2f, camera: ortho);
        rig.View.Dpr = 1.5f;
        _ = rig.Harness.Controller.StepIfDirty();
        Assert.Equal(1.5f, rig.Renderer.GetPixelRatio());
        Assert.Equal(1f, ortho.Right);
    }

    [Fact]
    public void AutoSizeOff_LeavesTheRendererSize()
    {
        var camera = new PerspectiveCamera();
        using var rig = new ThreeTestRig(64, 32, camera: camera);
        rig.View.AutoSize = false;
        rig.View.AutoAspect = false;
        _ = rig.Harness.Controller.StepIfDirty();
        Vector2 size = default;
        rig.Renderer.GetSize(ref size);
        Assert.Equal(0f, size.X);
        Assert.Equal(1f, camera.Aspect);
    }

    [Fact]
    public void LoopException_ClearsTheLoop_AndSetsLoopFaulted()
    {
        using var rig = new ThreeTestRig();
        int calls = 0;
        rig.Renderer.SetAnimationLoop(_ =>
        {
            calls++;
            throw new InvalidOperationException("boom");
        });
        _ = rig.Harness.Controller.StepIfDirty();
        Assert.Equal(1, calls);
        Assert.False(rig.Renderer.HasAnimationLoop);
        Assert.True(rig.Renderer.Info.Render.LoopFaulted);
        rig.Frame();
        Assert.Equal(1, calls);
    }

    [Fact]
    public void WantsAnimationTick_FollowsFrameLoopAndLoop()
    {
        using var rig = new ThreeTestRig();
        IGpuViewport vp = rig.Viewport;
        Assert.False(vp.WantsAnimationTick);
        _ = rig.Harness.Controller.StepIfDirty();
        Assert.False(vp.WantsAnimationTick);

        rig.Renderer.SetAnimationLoop(static _ => { });
        Assert.True(vp.WantsAnimationTick);
        rig.View.FrameLoop = FrameLoop.Never;
        Assert.False(vp.WantsAnimationTick);
        rig.Renderer.SetAnimationLoop(null);
        rig.View.FrameLoop = FrameLoop.Always;
        Assert.True(vp.WantsAnimationTick);
        rig.Renderer.Dispose();
        Assert.False(vp.WantsAnimationTick);
    }

    [Fact]
    public void Tick_RunsTheLoopEveryFrame_AndNeverSkipsIt()
    {
        using var rig = new ThreeTestRig();
        int calls = 0;
        rig.Renderer.SetAnimationLoop(_ => calls++);
        _ = rig.Harness.Controller.StepIfDirty();
        for (int i = 0; i < 3; i++)
        {
            _ = rig.Harness.Controller.TickAnimations(1f / 60);
            _ = rig.Harness.Controller.StepIfDirty();
        }

        Assert.Equal(4, calls);
        Assert.Equal(4, rig.Renderer.Info.Frame);

        rig.View.FrameLoop = FrameLoop.Never;
        rig.Frame();
        Assert.Equal(4, calls);
    }

    [Fact]
    public void RenderOutsideTheLoop_RequestsARedraw_InDemandMode()
    {
        var camera = new PerspectiveCamera(75, 1, 0.1f, 100);
        camera.Position.Z = 2;
        using var rig = new ThreeTestRig(camera: camera);
        _ = rig.Harness.Controller.StepIfDirty();
        Scene scene = GreenBox();
        rig.Renderer.Render(scene, camera);
        _ = rig.Harness.Controller.StepIfDirty();
        rig.Renderer.Render(scene, camera);
        Assert.NotEqual(FrameStepKind.Idle, rig.Harness.Controller.StepIfDirty().Kind);
        Assert.Equal([0, 255, 0, 255], rig.Centre);
    }

    [Fact]
    public void DisposedRenderer_KeepsTheLastFrame()
    {
        var camera = new PerspectiveCamera(75, 1, 0.1f, 100);
        camera.Position.Z = 2;
        using var rig = new ThreeTestRig(camera: camera);
        rig.RenderWarm(GreenBox(), camera);
        Assert.Equal([0, 255, 0, 255], rig.Centre);
        rig.Renderer.Dispose();
        Assert.Throws<ObjectDisposedException>(() => rig.Renderer.Render(new Scene(), camera));
        rig.Harness.Pixels.AsSpan().Clear();
        rig.Frame();
        Assert.Equal([0, 255, 0, 255], rig.Centre);
    }

    [Fact]
    public void SecondViewOfTheSameRenderer_ShowsNothing()
    {
        var camera = new PerspectiveCamera(75, 1, 0.1f, 100);
        camera.Position.Z = 2;
        using var rig = new ThreeTestRig(camera: camera);
        rig.RenderWarm(GreenBox(), camera);
        var second = new ThreeView { Renderer = rig.Renderer };
        using var other = new HeadlessHarness((RaviaComponent)second, 32, 32);
        _ = other.Controller.StepIfDirty();
        Assert.Equal([0, 0, 0, 0], other.Pixel(16, 16));
    }

    [Fact]
    public void ViewWithoutRenderer_ClearsTransparent()
    {
        var view = new ThreeView();
        using var harness = new HeadlessHarness((RaviaComponent)view, 16, 16);
        _ = harness.Controller.StepIfDirty();
        Assert.Equal([0, 0, 0, 0], harness.Pixel(8, 8));
        view.Invalidate();
    }
}
