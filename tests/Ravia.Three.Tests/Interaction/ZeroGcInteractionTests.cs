using Ravia.Host;
using Xunit;

namespace Ravia.Three.Tests.Interaction;

public sealed class ZeroGcInteractionTests
{
    private int _moves;

    [Fact]
    public void MixedInput()
    {
        using var r = new PointerRig();
        var view = r.State.View = new ThreeView { OwnerState = r.State, Renderer = r.State.Renderer, Camera = r.Camera };
        using var display = new Rendering.HeadlessHarness((RaviaComponent)view, 64, 64);
        display.Controller.StepIfDirty();
        r.State.Advance(0);
        display.Controller.StepIfDirty();
        Assert.InRange(PointerDispatcher.StorageBytes, 1, 768 * 1024);
        r.Add(r.Cube, default(PointerHandlers) with
        {
            PointerDown = new(this, static (_, e) => e.SetPointerCapture()),
            PointerMove = new(this, static (owner, e) =>
            {
                ((ZeroGcInteractionTests)owner)._moves++;
                e.StopPropagation();
            })
        });
        using var controls = new Addons.Controls.OrbitControls(r.Camera) { EnableDamping = true };
        for (int i = 0; i < 1024; i++) Cycle(r, controls, display.Controller);
        _moves = 0;
        long frames = r.State.FrameCount;
        long submitted = r.State.Renderer.SubmitCount;
        long before = GC.GetAllocatedBytesForCurrentThread();
        int redraws = 0;
        for (int i = 0; i < 10000; i++) if (Cycle(r, controls, display.Controller)) redraws++;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(submitted + 10000, r.State.Renderer.SubmitCount);
        Assert.Equal(0, bytes);
        Assert.Equal(10000, _moves);
        Assert.Equal(10000, redraws);
        Assert.Equal(frames + 10000, r.State.FrameCount);
    }

    private static bool Cycle(PointerRig rig, Addons.Controls.OrbitControls controls, FrameLoopController loop)
    {
        controls.Drag(2, 1, 100, false);
        controls.Update(.016);
        rig.State.Advance(rig.State.FrameCount * 16);
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 32, 32, PointerButton.Primary));
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 110, 32, PointerButton.Primary));
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 32, 32, PointerButton.Primary));
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Leave));
        return loop.StepIfDirty().Kind == FrameStepKind.CachedViewportRedraw;
    }
}
