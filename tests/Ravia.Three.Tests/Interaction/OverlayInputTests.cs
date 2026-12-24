using Ravia.Host;
using Xunit;

namespace Ravia.Three.Tests.Interaction;

/// <summary>F3b-4 matrix 4: proxies and labels never take the pointer from the 3D view unless asked to.</summary>
public sealed class OverlayInputTests
{
    [Fact]
    public void OneMouseClickOverAProxyIsOneMeshClick()
    {
        using var rig = new LabelRig(static p => { p.ShowA = false; p.StopAtPump = true; });
        Assert.NotNull(rig.Proxy("Pump"));
        rig.Click(100, 100);
        ThreePointerEvent click = Assert.Single(rig.Page.Clicks);
        Assert.False(click.IsKeyboard);
        Assert.True(click.HasIntersection);
        Assert.Equal(1, click.PointerId);
        rig.Settle();
        Assert.Single(rig.Page.Clicks);
    }

    [Fact]
    public void ALabelOnAMeshKeepsTheOrdinaryCursor()
    {
        using var rig = new LabelRig(static p => p.ShowA = false);
        Assert.NotNull(rig.Proxy("Pump"));
        LayoutBox view = rig.View;
        Assert.Equal(CursorStyle.Default, HitTester.ResolveCursorAt(rig.Arena, rig.Rig.Harness.Scene.Host, view.X + 100, view.Y + 100));
        Assert.Equal(CursorStyle.Pointer, HitTester.ResolveCursorAt(rig.Arena, rig.Rig.Harness.Scene.Host, view.X + 10, view.Y + 210));
    }

    [Fact]
    public void HoverOverAProxyReachesTheMesh()
    {
        using var rig = new LabelRig(static p => p.ShowA = false);
        Assert.NotNull(rig.Proxy("Pump"));
        rig.Mouse(PointerEventKind.Move, 20, 20);
        Assert.Equal((0, 0), (rig.Page.Overs, rig.Page.Outs));
        rig.Mouse(PointerEventKind.Move, 100, 100);
        rig.Mouse(PointerEventKind.Move, 104, 98);
        Assert.Equal((1, 0), (rig.Page.Overs, rig.Page.Outs));
        rig.Settle();
        rig.Mouse(PointerEventKind.Move, 20, 20);
        Assert.Equal((1, 1), (rig.Page.Overs, rig.Page.Outs));
    }

    [Fact]
    public void DragWheelAndPinchOverAProxyMoveTheCamera()
    {
        using var rig = new LabelRig(static p => p.Orbit = true);
        Assert.NotNull(rig.Proxy("Pump"));
        var camera = rig.State.Camera;
        Vector3 start = camera.Position;
        rig.Mouse(PointerEventKind.Down, 100, 100);
        rig.Mouse(PointerEventKind.Move, 130, 100);
        rig.Mouse(PointerEventKind.Up, 130, 100);
        rig.Settle();
        Assert.True(camera.Position.DistanceTo(start) > .1f);
        Assert.Empty(rig.Page.Clicks);

        rig.Page.Canvas!.State!.Camera.Position.Set(0, 0, 5);
        rig.State.Invalidate();
        rig.Settle();
        LayoutBox view = rig.View;
        float distance = camera.Position.DistanceTo(default);
        rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Scroll, view.X + 100, view.Y + 100, scrollDeltaY: 60));
        rig.Settle();
        float wheeled = camera.Position.DistanceTo(default);
        Assert.NotEqual(distance, wheeled, .001f);

        var touch = new TouchScrollGestureRecognizer(rig.Controller);
        touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, view.X + 95, view.Y + 100, 1));
        touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 2, view.X + 105, view.Y + 100, 1.01));
        Assert.True(touch.IsPinching);
        touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 2, view.X + 145, view.Y + 100, 1.02));
        touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 2, view.X + 145, view.Y + 100, 1.03));
        touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 1, view.X + 95, view.Y + 100, 1.04));
        rig.Settle();
        Assert.True(camera.Position.DistanceTo(default) < wheeled - .001f);
        Assert.Empty(rig.Page.Clicks);
    }

    [Fact]
    public void FortyEightStackedProxiesStillRouteToTheView()
    {
        var page = new ManyLabels { Meshes = 48, Stacked = true };
        using var rig = new Components.CanvasTestRig<ManyLabels>(page, 200, 200) { UnmountOnDispose = true };
        rig.RunUntilIdle();
        Assert.Equal(48, page.Canvas!.State!.Overlay!.ProxyCount);
        Assert.Equal(48, rig.Controller.BuildAccessibilityTree().Nodes.ToArray().Count(static n => n.Role == AccessibilityRole.Button));
        rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 100, 100, PointerButton.Primary));
        rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 100, 100, PointerButton.Primary));
        Assert.Equal(1, page.Clicks);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyAnInteractiveLabelTakesTheClick(bool interactive)
    {
        using var rig = new LabelRig(p =>
        {
            p.StopAtPump = true;
            p.APosition = new(0, 0, 1);
            p.Interactive = interactive;
        });
        Assert.Equal((80f, 90f, true), (rig.Label("label-a").X, rig.Label("label-a").Y, rig.Shows("label-a")));
        rig.Click(100, 100);
        Assert.Equal(interactive ? 1 : 0, rig.Page.Presses);
        Assert.Equal(interactive ? 0 : 1, rig.Page.Clicks.Count);
    }

    [Fact]
    public void AnOccludedInteractiveLabelLetsTheClickThrough()
    {
        using var rig = new LabelRig(static p =>
        {
            p.Interactive = p.Occlude = p.ShowBlocker = p.StopAtPump = true;
            // Over the pump, behind a blocker that takes no clicks but stands beside the pointer's line.
            p.APosition = new(0, 0, 1);
            p.BlockerPosition = new(0, 0, 3);
            p.BlockerGeometry = new BoxGeometry(.05f, .05f, .05f);
        });
        Assert.True(rig.Node("label-a") >= 0);
        Assert.False(rig.Shows("label-a"));
        rig.Click(108, 100);
        Assert.Equal(0, rig.Page.Presses);
        Assert.Single(rig.Page.Clicks);
    }
}
