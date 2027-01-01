using Ravia.Host;
using Ravia.Samples.M10.Shared;
using Ravia.Three.Tests.Components;
using Xunit;

namespace Ravia.Samples.M10.Tests.Interaction;

public sealed class InteractiveCubesTests
{
    [Fact]
    public void SelectOrbitSwitchToMapPanPinchAndReset()
    {
        var page = new InteractiveCubes();
        using var rig = new CanvasTestRig<InteractiveCubes>(page, 480, 640);
        rig.RunUntilIdle();
        Assert.Equal(-1, page.Selected);
        Assert.True(rig.IsIdle);
        var arena = rig.Harness.Arena;
        bool found = false;
        for (int i = 0; i < arena.NodeCount; i++)
        {
            if (arena.ActiveNodes[i].Kind != ElementKind.GpuViewport) continue;
            found = true;
            var box = arena.ActiveLayoutBoxes[i];
            float x = box.X + box.Width / 2, y = box.Y + box.Height / 2;
            rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary));
            rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary));
            Assert.Equal(1, page.Selected);
            var state = page.Canvas!.State!;
            Assert.IsType<Ravia.Three.Addons.Components.OrbitControls>(state.Control);
            var start = state.Camera.Position;
            rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary));
            rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, x + 36, y, PointerButton.Primary));
            rig.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x + 36, y, PointerButton.Primary));
            state.Advance(100000);
            Assert.NotEqual(start, state.Camera.Position);
            page.Switch();
            Assert.Equal(FrameStepKind.FullRender, rig.Frame());
            var map = Assert.IsType<Ravia.Three.Addons.Components.MapControls>(state.Control);
            state.Advance(100050);
            Assert.False(state.Control!.Pending);
            var position = state.Camera.Position;
            var direction = state.Camera.Quaternion;
            var touch = new TouchScrollGestureRecognizer(rig.Controller);
            touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, x, y, 1));
            touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, x + 20, y, 1.01));
            state.Advance(100100);
            Assert.True(state.Camera.Position.DistanceTo(position) > .001f);
            Assert.True(MathF.Abs(state.Camera.Quaternion.Dot(direction)) > .99999f);
            touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 2, x + 80, y, 1.02));
            Assert.True(touch.IsPinching);
            Assert.False(state.Control.Pending);
            var center = map.CurrentTarget;
            float radius = state.Camera.Position.DistanceTo(center);
            touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 2, x + 100, y, 1.03));
            touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 2, x + 100, y, 1.04));
            state.Advance(100150);
            Assert.True(state.Camera.Position.DistanceTo(center) < radius - .001f);
            Assert.Equal(center, map.CurrentTarget);
            Assert.Equal(1, page.Selected);
            page.Reset();
            Assert.Equal(start, state.Camera.Position);
            break;
        }
        Assert.True(found);
        Assert.NotNull(page.Canvas);
        Assert.Equal(-1, page.Selected);
        rig.RunUntilIdle();
        Assert.True(rig.IsIdle);
        rig.Harness.Scene.UnmountScene();
        Assert.Null(rig.Harness.Scene.Host.Routes);
    }

    [Fact]
    public void CameraClaimSurvivesCrossingAndReplacementEndsIt()
    {
        long before = global::Ravia.Three.Loaders.F3Admission.Interaction.Used;
        var page = new InteractiveCubes();
        using var rig = new CanvasTestRig<InteractiveCubes>(page, 480, 640);
        try
        {
            rig.RunUntilIdle();
            var state = page.Canvas!.State!;
            var route = rig.Harness.Scene.Host.Routes!;
            var box = rig.Harness.Arena.ActiveLayoutBoxes[(int)route.Node];
            float x = box.X + box.Width / 2, y = box.Y + box.Height / 2;
            var trace = new List<string>();
            state.EnsureInput().Registry.Add(state.Scene, route.Owner, default(PointerHandlers) with
            {
                PointerMove = new(trace, static (o, e) =>
                {
                    var moves = (List<string>)o;
                    if (moves.Count > 0) e.StopPropagation();
                    moves.Add("move");
                }),
                PointerCancel = new(trace, static (o, _) => ((List<string>)o).Add("cancel"))
            });
            void Send(PointerEventKind kind, float dx) =>
                rig.Controller.HandlePointerEvent(new PointerInputEvent(kind, x + dx, y, PointerButton.Primary));
            Send(PointerEventKind.Down, 0);
            Send(PointerEventKind.Move, 6);
            Send(PointerEventKind.Move, 0);
            Assert.True(rig.Controller.HasRawPointerMoveCapture);
            Assert.Equal(new[] { "move", "cancel" }, trace);
            var replacement = new PerspectiveCamera { Position = (0, 0, 6) };
            state.PushDefaultCamera(replacement, true);
            state.Advance(100000);
            Assert.False(rig.Controller.HasRawPointerMoveCapture);
            Assert.False(state.Control!.Pending);
            Send(PointerEventKind.Up, 0);
            Assert.Equal(-1, page.Selected);
            Send(PointerEventKind.Down, 0);
            Send(PointerEventKind.Move, 10);
            Assert.True(rig.Controller.HasRawPointerMoveCapture);
            Send(PointerEventKind.Up, 10);
        }
        finally
        {
            rig.Harness.Scene.UnmountScene();
        }

        Assert.Equal(before, global::Ravia.Three.Loaders.F3Admission.Interaction.Used);
    }

    [Fact]
    public void EmptyHoldLeavesOrbitAvailableAndCancelledPinchDropsDamping()
    {
        long before = global::Ravia.Three.Loaders.F3Admission.Interaction.Used;
        var page = new InteractiveCubes();
        using var rig = new CanvasTestRig<InteractiveCubes>(page, 480, 640);
        try
        {
            rig.RunUntilIdle();
            var state = page.Canvas!.State!;
            var dispatcher = state.EnsureInput();
            // A 2x transform halves the local displacement while recognition uses screen points.
            ViewInput input = new()
            {
                Action = ViewAction.Down,
                Touch = true,
                Width = 100,
                Height = 100,
                X = 1,
                Y = 1,
                Routed = true,
                ScreenX = 2,
                ScreenY = 2
            };
            dispatcher.Dispatch(ref input);
            input.Action = ViewAction.Hold;
            dispatcher.Dispatch(ref input);
            Assert.False(input.Claim);
            input.Action = ViewAction.Move;
            input.Dx = 2.5f;
            input.X += 2.5f;
            input.ScreenX += 5;
            dispatcher.Dispatch(ref input);
            Assert.True(input.Claim);
            dispatcher.Cancel();
            var route = rig.Harness.Scene.Host.Routes!;
            var box = rig.Harness.Arena.ActiveLayoutBoxes[(int)route.Node];
            float x = box.X + box.Width / 2, y = box.Y + box.Height / 2;
            rig.Controller.HandlePinchEvent(new PinchInputEvent(GesturePhase.Began, x, y, 1.1f));
            Assert.True(state.Control!.Pending);
            rig.Controller.HandlePinchEvent(new PinchInputEvent(GesturePhase.Cancelled, x, y));
            Assert.False(state.Control.Pending);
        }
        finally
        {
            rig.Harness.Scene.UnmountScene();
        }

        Assert.Equal(before, global::Ravia.Three.Loaders.F3Admission.Interaction.Used);
    }
}
