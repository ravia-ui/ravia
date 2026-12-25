using Ravia.Host;
using Ravia.Three.Components;
using Ravia.Three.Tests.Components;

namespace Ravia.Three.Tests.Interaction;

/// <summary>Mounts <see cref="EditorScene"/> on a 200 x 200 view and drives it through the real host input path.</summary>
internal sealed class EditorRig : IDisposable
{
    /// <summary>On the X arrow of a move control on an object at the origin, clear of the centre handle.</summary>
    internal const float OnX = 119;

    internal readonly EditorScene Page = new();
    internal readonly CanvasTestRig<EditorScene> Rig;
    private double _touchTime = 1;

    internal EditorRig(Action<EditorScene>? setup = null)
    {
        setup?.Invoke(Page);
        Rig = new CanvasTestRig<EditorScene>(Page, 200, 240) { UnmountOnDispose = true };
        Rig.RunUntilIdle();
        Page.Set(static p =>
        {
            p.Target = p.Dragged = p.Cube!.Object;
            p.DragObjects ??= [p.Cube.Object];
        });
        Settle();
        Touch = new TouchScrollGestureRecognizer(Controller);
    }

    internal ThreeState State => Page.Canvas!.State!;

    internal FrameLoopController Controller => Rig.Controller;

    internal Object3D Cube => Page.Cube!.Object;

    internal List<string> Trace => Page.Trace;

    internal TouchScrollGestureRecognizer Touch { get; }

    internal void Set(Action<EditorScene> change)
    {
        Page.Set(change);
        Settle();
    }

    internal void Settle() => Rig.RunUntilIdle(400);

    internal bool Mouse(PointerEventKind kind, float x, float y = 100, PointerButton button = PointerButton.Primary) =>
        Controller.HandlePointerEvent(new PointerInputEvent(kind, x, y, button));

    /// <summary>Presses at a point and moves there in steps, with a frame after each event.</summary>
    internal void DragTo(float x0, float y0, float x1, float y1, bool release = true)
    {
        Mouse(PointerEventKind.Move, x0, y0);
        Mouse(PointerEventKind.Down, x0, y0);
        Settle();
        for (int i = 1; i <= 4; i++)
        {
            Mouse(PointerEventKind.Move, x0 + ((x1 - x0) * i / 4), y0 + ((y1 - y0) * i / 4));
            Settle();
        }

        if (!release) return;
        Mouse(PointerEventKind.Up, x1, y1);
        Settle();
    }

    internal void Finger(TouchEventKind kind, int id, float x, float y = 100) =>
        Touch.ProcessTouch(new TouchInputEvent(kind, id, x, y, _touchTime += .01));

    internal bool Escape() => Controller.HandleKeyDown(KeyCode.Escape);

    internal int Count(string name) => Trace.Count(n => n == name);

    public void Dispose() => Rig.Dispose();
}
