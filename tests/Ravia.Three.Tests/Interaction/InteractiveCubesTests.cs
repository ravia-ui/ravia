using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Three.Tests.Interaction;

public sealed class InteractiveCubesTests
{
    private sealed class FailingRenderer(Rendering.ReadbackRenderer renderer) : IFrameRenderer
    {
        internal bool Fail;
        public void Resize(uint width, uint height) => renderer.Resize(width, height);
        public void SetTheme(in ThemePalette palette) => renderer.SetTheme(palette);
        public RaviaRenderStats RenderFrame(FrameArena arena) => renderer.RenderFrame(arena);
        public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long generation)
            => renderer.RenderFrame(arena, palette, out generation);
        public RaviaRenderStats RedrawCached() => renderer.RedrawCached();
        public bool TryRedrawCached(long generation, in ThemePalette palette, out RaviaRenderStats stats)
        {
            if (Fail) throw new InvalidOperationException("cached");
            return renderer.TryRedrawCached(generation, palette, out stats);
        }
    }

    [Fact]
    public void StationaryHoverWaitsForSuccessfulCachedPresentation()
    {
        using var r = new PointerRig();
        var trace = new List<string>();
        r.Add(r.Cube, default(PointerHandlers) with
        {
            PointerEnter = new(trace, static (o, _) => ((List<string>)o).Add("enter")),
            PointerLeave = new(trace, static (o, _) => ((List<string>)o).Add("leave"))
        });
        var view = r.State.View = new ThreeView { Renderer = r.State.Renderer, Camera = r.Camera, OwnerState = r.State };
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var display = new RaviaHeadlessRenderer(64, 64);
        using var manager = new GpuViewportManager(display);
        var scene = new ComponentScene<ThreeView>(view);
        scene.AttachViewportManager(manager);
        var renderer = new FailingRenderer(new Rendering.ReadbackRenderer(gpu, display, new byte[display.RequiredBufferLength]));
        var loop = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(64, 64, 1));
        loop.StepIfDirty();
        r.State.Advance(0);
        loop.StepIfDirty();
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 32, 32));
        r.Cube.Visible = false;
        r.State.Advance(16);
        renderer.Fail = true;
        Assert.Throws<InvalidOperationException>(() => loop.StepIfDirty());
        Assert.Equal(new[] { "enter" }, trace);
        renderer.Fail = false;
        Assert.Equal(FrameStepKind.CachedViewportRedraw, loop.StepIfDirty().Kind);
        r.Cube.Visible = true;
        r.State.Advance(32);
        Assert.Equal(FrameStepKind.CachedViewportRedraw, loop.StepIfDirty().Kind);
        Assert.Equal(new[] { "enter", "leave", "enter" }, trace);
        Assert.Equal(FrameStepKind.Idle, loop.StepIfDirty().Kind);
        scene.UnmountScene();
    }
}
