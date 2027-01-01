using Ravia.Host;
using Ravia.Tests;
using Xunit;

namespace Ravia.Portable.Tests;

public sealed class ThreeInteractionRoutingTests
{
    [Fact]
    public void OrdinaryUpWithNoRouteDoesNotPoisonRemount()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var controller = new InteractionController();
        var first = new ViewPage { Interactive = false };
        void Mount(ViewPage page)
        {
            var id = host.MountRoot(page);
            host.BeginRenderFrame();
            var b = arena.BeginFrame(200, 200, 1);
            b.AttachContext(default, host);
            host.RenderRoot(ref b, id);
            page.RenderFrame(arena);
        }
        Mount(first);
        ViewInput down = new() { Action = ViewAction.Down };
        Assert.False(controller.RouteView(arena, host, 20, 20, ref down));
        host.Clear();
        ViewInput up = new() { Action = ViewAction.Up };
        Assert.False(controller.RouteView(arena, host, 20, 20, ref up));
        var second = new ViewPage();
        Mount(second);
        Assert.True(controller.RouteView(arena, host, 20, 20, ref down));
        Assert.True(controller.RouteView(arena, host, 20, 20, ref up));
        Assert.Equal(1, second.Ups);
        host.Clear();
    }

    [Fact]
    public void SuspendClearsCapturedPressAndDeadline()
    {
        using var arena = new FrameArena();
        var page = new ViewPage();
        var loop = page.Create(arena);
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 20, 20, PointerButton.Primary, modality: InputModality.Touch));
        Assert.True(loop.NextGestureTimerDelaySeconds >= 0);
        loop.SuspendSurface();
        Assert.True(loop.NextGestureTimerDelaySeconds < 0);
        Assert.Equal(1, page.Resets);
    }

    [Fact]
    public void RouteSurvivesOutsideMotionAndDropsOnBlur()
    {
        using var arena = new FrameArena();
        var page = new ViewPage();
        var loop = page.Create(arena);
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 20, 20, PointerButton.Primary));
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 160, 20, PointerButton.Primary));
        Assert.True(loop.HasRawPointerMoveCapture);
        Assert.Equal(1, page.Moves);
        loop.HandleWindowResignKey();
        Assert.False(loop.HasRawPointerMoveCapture);
        Assert.Equal(1, page.Resets);
        page.Interactive = false;
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 30, 20));
        Assert.Equal(1, page.Moves);
    }

    [Fact]
    public void OnlyOriginButtonEndsPressAndNestedInputIsIgnored()
    {
        using var arena = new FrameArena();
        var page = new ViewPage();
        var loop = page.Nested = page.Create(arena);
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 20, 20, PointerButton.Primary));
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 160, 20, PointerButton.Secondary));
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 20, 20, PointerButton.Secondary));
        Assert.Equal(0, page.Ups);
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 20, 20, PointerButton.Primary));
        Assert.Equal(1, page.Ups);
    }

    [Fact]
    public void ReloadAndRollbackDropOwnership()
    {
        using var arena = new FrameArena();
        var page = new ViewPage();
        var host = new ComponentHost();
        var id = host.MountRoot(page);
        host.BeginRenderFrame();
        var b = arena.BeginFrame(200, 200, 2);
        b.AttachContext(default, host);
        var scope = host.BeginErrorBoundaryTry(0);
        host.RenderRoot(ref b, id);
        page.RenderFrame(arena);
        var controller = new InteractionController();
        ViewInput down = new() { Action = ViewAction.Down };
        Assert.True(controller.RouteView(arena, host, 20, 20, ref down));
        Assert.Equal(1, host.InvalidateForHotReload(null));
        Assert.False(controller.PendingView);
        host.RollbackErrorBoundaryTry(in scope, null, default);
        Assert.Null(host.Routes);
        host.Clear();
    }

    [Fact]
    public void ChangedCannotAcquirePinchAndSecondaryOwnsItsOwnTerminal()
    {
        using var arena = new FrameArena();
        var page = new ViewPage();
        var loop = page.Create(arena);
        loop.HandlePinchEvent(new PinchInputEvent(GesturePhase.Changed, 20, 20, 1.2f));
        Assert.Equal(0, page.Pinches);
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 20, 20, PointerButton.Secondary));
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 20, 20, PointerButton.Primary));
        Assert.Equal(0, page.Ups);
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 20, 20, PointerButton.Secondary));
        Assert.Equal(1, page.Ups);
    }

    [Fact]
    public void ThrowingResetStillSuspendsSurface()
    {
        using var arena = new FrameArena();
        var page = new ViewPage { Throw = true };
        var loop = page.Create(arena);
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 20, 20, PointerButton.Primary));
        Assert.Throws<InvalidOperationException>(loop.SuspendSurface);
        Assert.False(loop.IsSurfaceAttached);
        Assert.False(loop.HasRawPointerMoveCapture);
    }
}
