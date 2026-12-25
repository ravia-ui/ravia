using Ravia.Host;
using Xunit;

namespace Ravia.Three.Tests.Interaction;

/// <summary>F3b-3 matrix 1: who gets a press, a hold, the wheel and the hover while an editor is mounted.</summary>
public sealed class EditRoutingTests
{
    [Fact]
    public void AHandleTakesThePressFromTheMeshBehindItAndFromTheCamera()
    {
        using var rig = new EditorRig(static p => p.ShowTransform = p.ShowOrbit = p.ShowWall = true);
        Vector3 camera = rig.State.Camera.Position;
        rig.DragTo(EditorRig.OnX, 100, 159, 100);
        Assert.Equal(2, rig.Cube.Position.X, 3);
        Assert.Equal((0f, 0f), (rig.Cube.Position.Y, rig.Cube.Position.Z));
        Assert.Equal(camera, rig.State.Camera.Position);
        Assert.Equal(["start", "end"], rig.Trace);

        rig.DragTo(20, 20, 60, 20);
        Assert.NotEqual(camera, rig.State.Camera.Position);
    }

    [Fact]
    public void ATapOnADraggableMeshIsOneClick()
    {
        using var rig = new EditorRig(static p => p.ShowDrag = p.Listen = true);
        rig.Mouse(PointerEventKind.Down, 100);
        rig.Mouse(PointerEventKind.Move, 103);
        rig.Mouse(PointerEventKind.Up, 103);
        Assert.Equal(["over", "down", "up", "click"], rig.Trace);
        Assert.Equal(default, rig.Cube.Position);
    }

    [Fact]
    public void ADragTakesThePressAfterTheSlopWithoutAJump()
    {
        using var rig = new EditorRig(static p => p.ShowDrag = p.Listen = p.ShowOrbit = true);
        Vector3 camera = rig.State.Camera.Position;
        rig.Mouse(PointerEventKind.Down, 104);
        rig.Mouse(PointerEventKind.Move, 107);
        Assert.Equal(default, rig.Cube.Position);
        rig.Mouse(PointerEventKind.Move, 124);
        rig.Mouse(PointerEventKind.Move, 144);
        Assert.Equal(2, rig.Cube.Position.X, 3);
        rig.Mouse(PointerEventKind.Up, 144);
        Assert.Equal(["over", "down", "out", "cancel", "start", "end"], rig.Trace);
        Assert.Equal(2, rig.Page.Changes);
        rig.Settle();
        Assert.Equal(camera, rig.State.Camera.Position);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void TurningOrbitOffInOnStartKeepsTheEdit(bool unmount, bool drag)
    {
        using var rig = new EditorRig(p =>
        {
            p.ShowOrbit = true;
            p.ShowDrag = drag;
            p.ShowTransform = !drag;
            p.Started = () => p.Set(unmount ? static s => s.ShowOrbit = false : static s => s.OrbitEnabled = false);
            p.Ended = () => p.Set(unmount ? static s => s.ShowOrbit = true : static s => s.OrbitEnabled = true);
        });
        float x = drag ? 100 : EditorRig.OnX;
        rig.DragTo(x, 100, x + 40, 100);
        Assert.Equal(["start", "end"], rig.Trace);
        Assert.Equal(2, rig.Cube.Position.X, 3);
        Vector3 camera = rig.State.Camera.Position;
        rig.DragTo(20, 20, 60, 20);
        Assert.NotEqual(camera, rig.State.Camera.Position);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnEditorAloneMakesTheCanvasInteractive(bool drag)
    {
        using var rig = new EditorRig(p => { p.ShowDrag = drag; p.ShowTransform = !drag; });
        float x = drag ? 100 : EditorRig.OnX;
        rig.DragTo(x, 100, x + 20, 100);
        Assert.Equal(1, rig.Cube.Position.X, 3);
    }

    [Fact]
    public void ALongPressOnAHandleDoesNothing()
    {
        using var rig = new EditorRig(static p => p.ShowTransform = p.ShowWall = true);
        rig.Finger(TouchEventKind.Down, 1, EditorRig.OnX);
        Hold(rig);
        rig.Finger(TouchEventKind.Move, 1, 139);
        rig.Finger(TouchEventKind.Up, 1, 139);
        Assert.Equal(["start", "end"], rig.Trace);
        Assert.Equal(1, rig.Cube.Position.X, 3);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALongPressOpensTheMenuOfADraggableMeshInsteadOfDragging(bool menu)
    {
        using var rig = new EditorRig(p => { p.ShowDrag = p.Listen = true; p.Menu = menu; });
        rig.Finger(TouchEventKind.Down, 1, 100);
        Hold(rig);
        rig.Finger(TouchEventKind.Move, 1, 120);
        rig.Finger(TouchEventKind.Up, 1, 120);
        Assert.Equal(menu ? 1 : 0, rig.Count("menu"));
        Assert.Equal(menu ? 0 : 1, rig.Count("start"));
        Assert.Equal(menu ? 0 : 1, rig.Cube.Position.X, 3);
        Assert.Equal(0, rig.Count("click"));
    }

    [Fact]
    public void TheWheelNeitherZoomsNorScrollsDuringAnEdit()
    {
        using var rig = new EditorRig(static p => p.ShowTransform = p.ShowOrbit = true);
        Vector3 camera = rig.State.Camera.Position;
        rig.DragTo(EditorRig.OnX, 100, 139, 100, release: false);
        float top = Top(rig);
        Assert.True(rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Scroll, 139, 100, scrollDeltaY: 40)));
        rig.Settle();
        Assert.Equal(camera, rig.State.Camera.Position);
        Assert.Equal(top, Top(rig));
        rig.Mouse(PointerEventKind.Up, 139);
        rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Scroll, 139, 100, scrollDeltaY: 40));
        rig.Settle();
        Assert.NotEqual(camera, rig.State.Camera.Position);
    }

    [Fact]
    public void AHoveredHandleHidesTheMeshesBehindIt()
    {
        using var rig = new EditorRig(static p => p.ShowTransform = p.ShowWall = true);
        rig.Mouse(PointerEventKind.Move, 40);
        Assert.Equal(["wall over"], rig.Trace);
        long frames = rig.State.FrameCount;
        rig.Mouse(PointerEventKind.Move, EditorRig.OnX);
        rig.Settle();
        Assert.Equal(["wall over", "wall out"], rig.Trace);
        Assert.Equal(frames + 1, rig.State.FrameCount);
        rig.Mouse(PointerEventKind.Move, EditorRig.OnX + 1);
        Assert.True(rig.Rig.IsIdle);
        rig.Mouse(PointerEventKind.Move, 40);
        Assert.Equal(["wall over", "wall out", "wall over"], rig.Trace);
        rig.Mouse(PointerEventKind.Down, 40);
        rig.Mouse(PointerEventKind.Up, 40);
        Assert.Equal(1, rig.Count("wall"));
    }

    [Fact]
    public void OnlyThePrimaryButtonEdits()
    {
        using var rig = new EditorRig(static p => p.ShowTransform = p.ShowDrag = true);
        foreach (float x in new[] { EditorRig.OnX, 100 })
        {
            rig.Mouse(PointerEventKind.Down, x, button: PointerButton.Secondary);
            rig.Mouse(PointerEventKind.Move, x + 40, button: PointerButton.Secondary);
            rig.Mouse(PointerEventKind.Up, x + 40, button: PointerButton.Secondary);
        }

        Assert.Empty(rig.Trace);
        Assert.Equal(default, rig.Cube.Position);
    }

    [Fact]
    public void HandlesGoBeforeDraggableObjects()
    {
        using var rig = new EditorRig(static p => p.ShowTransform = p.ShowDrag = true);
        // Inside the cube and inside the centre handle, which moves freely as the drag would, but starts at once.
        rig.Mouse(PointerEventKind.Down, 100);
        Assert.Equal(["start"], rig.Trace);
        rig.Mouse(PointerEventKind.Up, 100);
        Assert.Equal(["start", "end"], rig.Trace);
    }

    private static void Hold(EditorRig rig)
    {
        Thread.Sleep(700);
        rig.Controller.TickGestureTimers(.7f);
    }

    private static float Top(EditorRig rig)
    {
        for (int i = 0; i < rig.Rig.Harness.Arena.NodeCount; i++)
            if (rig.Rig.Harness.Arena.ActiveNodes[i].Kind == ElementKind.GpuViewport) return rig.Rig.Harness.Arena.ActiveLayoutBoxes[i].Y;
        throw new InvalidOperationException("No viewport.");
    }
}
