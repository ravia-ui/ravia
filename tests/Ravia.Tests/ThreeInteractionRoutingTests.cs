using Ravia.Gpu;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

internal sealed class ViewPage : RaviaComponent, IViewTarget, IFrameRenderer
{
    internal ViewRoute? Route;
    internal int Moves, Ups, Resets, Pinches;
    internal bool Claim = true;
    internal bool Throw, Rotate;
    internal float LocalX, LocalY;
    internal FrameLoopController? Nested;
    public bool Interactive { get; set; } = true;
    public bool Navigable => true;
    public void ResetInput()
    {
        Resets++;
        if (Throw) throw new InvalidOperationException("reset");
    }
    public RaviaRenderStats RedrawCached() => default;
    public void Resize(uint physicalWidth, uint physicalHeight) { }
    public void SetTheme(in ThemePalette palette) { }
    public unsafe RaviaRenderStats RenderFrame(FrameArena arena)
    {
        arena.GetActiveLayoutBoxesPointer()[0] = new LayoutBox(0, 0, 120, 120, 120, 120);
        return default;
    }

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        var style = Style.Default with { Width = Dimension.Px(100), Height = Dimension.Px(100) };
        if (Rotate) b.AttachVisualEffect(ref style, VisualEffect.Identity with { RotationRadians = MathF.PI / 2, OriginX = .5f, OriginY = .5f });
        uint node = b.Box(in style, selfId.Value, 42, eventSlotId: 1);
        b.RegisterView(Route ??= new(this), selfId, node, 42);
    }

    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        ref var input = ref Route!.Input;
        LocalX = input.X;
        LocalY = input.Y;
        if (input.Action == ViewAction.Wheel) input.WheelUsed = input.Dy / 2;
        if (input.Action == ViewAction.Move) { Moves++; input.Claim = Claim; }
        if (input.Action == ViewAction.Pinch) Pinches++;
        if (input.Action == ViewAction.Down) Nested?.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 20, 20, PointerButton.Primary));
        if (input.Action == ViewAction.Up) Ups++;
    }

    internal FrameLoopController Create(FrameArena arena)
    {
        var loop = new FrameLoopController(new ComponentScene<ViewPage>(this), arena, this, ViewportMetrics.FromLogical(200, 200, 1));
        loop.StepIfDirty();
        return loop;
    }
}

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

    private sealed class Pair : RaviaComponent
    {
        internal readonly ViewPage First = new() { Rotate = true }, Second = new();
        internal bool Suppress, Prefix, Remove, Modal;
        internal void Change() => StateHasChanged();
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            var style = Style.Default with { Width = Dimension.Px(300), Height = Dimension.Px(100) };
            b.OpenRow(in style, selfId.Value, 1);
            if (Prefix) b.Box(Style.Default, selfId.Value, 77);
            for (uint key = 1; key <= 2 && !Remove; key++)
            {
                if (!b.TryGetChild(selfId, 5, key, out ViewPage? view, out ComponentId id))
                {
                    view = key == 1 ? First : Second;
                    id = b.MountChild(selfId, 5, key, view);
                }
                if (Suppress)
                {
                    using var scope = b.PushSuppressInteraction();
                    b.RenderChild(view, id, paramsChanged: false);
                }
                else b.RenderChild(view, id, paramsChanged: false);
            }
            style.Width = Dimension.Px(100);
            b.Box(in style, selfId.Value, 88, InteractionFlags.PointerCapture | InteractionFlags.PointerMove | InteractionFlags.Clickable, 2);
            if (Modal)
            {
                style.Position = PositionMode.Absolute;
                style.Inset = new Edges(0, 0, 0, 0);
                style.Flags = StyleFlags.OverlayPortal | StyleFlags.OverlayOccludesPointer | StyleFlags.OverlayFocusTrap;
                b.Box(in style, selfId.Value, 99);
            }
            b.CloseRow();
        }
    }

    [Fact]
    public void RebasedTwoViewsRespectRotationSliderAndSuppression()
    {
        var pair = new Pair();
        using var host = RaviaTestHost.Create(pair, new RaviaTestHostOptions { LogicalWidth = 300, LogicalHeight = 100 });
        void Send(PointerEventKind kind, float x) => host.Controller.HandlePointerEvent(new PointerInputEvent(kind, x, 50, PointerButton.Primary));
        Send(PointerEventKind.Move, 25);
        Assert.Equal(50, pair.First.LocalX, 2);
        Assert.Equal(75, pair.First.LocalY, 2);
        uint old = pair.Second.Route!.Node;
        pair.Prefix = true;
        pair.Change();
        host.Pump();
        Assert.Equal(old + 1, pair.Second.Route.Node);
        Send(PointerEventKind.Down, 20);
        Send(PointerEventKind.Move, 150);
        Send(PointerEventKind.Up, 250);
        Assert.Equal(1, pair.First.Ups);
        Assert.Equal(0, pair.Second.Moves);
        Send(PointerEventKind.Down, 250);
        Send(PointerEventKind.Move, 150);
        Send(PointerEventKind.Up, 150);
        Assert.Equal(0, pair.Second.Ups);
        Send(PointerEventKind.Down, 150);
        Send(PointerEventKind.Move, 155);
        Assert.True(host.Controller.HasRawPointerMoveCapture);
        pair.Suppress = true;
        pair.Change();
        host.Pump();
        Assert.Null(host.ComponentHost.Routes);
        Assert.False(host.Controller.HasRawPointerMoveCapture);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ThrowingResetStillReleasesBothViews(bool prune)
    {
        var pair = new Pair();
        using var host = RaviaTestHost.Create(pair, new RaviaTestHostOptions { LogicalWidth = 300, LogicalHeight = 100 });
        var id = pair.First.Route!.Owner;
        pair.First.Throw = true;
        if (prune)
        {
            pair.Remove = true;
            pair.Change();
            Assert.Throws<InvalidOperationException>(() => host.Pump());
        }
        else Assert.Throws<InvalidOperationException>(() => host.ComponentHost.Clear());
        Assert.False(host.ComponentHost.IsMounted(id));
        Assert.Null(host.ComponentHost.Routes);
        Assert.Equal(1, pair.Second.Resets);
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

    private sealed class Nested : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            var style = Style.Default with { Width = Dimension.Px(100), Height = Dimension.Px(80) };
            b.OpenScrollView(in style, ScrollDirection.Vertical, false, selfId.Value, 10);
            style.Height = Dimension.Px(60);
            b.OpenScrollView(in style, ScrollDirection.Vertical, false, selfId.Value, 20);
            var view = new ViewPage();
            b.RenderChild(view, b.MountChild(selfId, 1, 2, view), paramsChanged: true);
            b.CloseScrollView();
            style.Height = Dimension.Px(200);
            b.Box(in style, selfId.Value, 30);
            b.CloseScrollView();
        }
    }

    [Fact]
    public void WheelResidualReachesNestedParentsOnce()
    {
        using var host = RaviaTestHost.Create(new Nested(), new RaviaTestHostOptions { LogicalWidth = 100, LogicalHeight = 80 });
        var h = host.ComponentHost;
        host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Scroll, 30, 30, scrollDeltaY: -120, scrollPhase: ScrollPhase.Began, precise: true));
        host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Scroll, 30, 30, scrollPhase: ScrollPhase.Ended, precise: true));
        Assert.True(h.ScrollStates.TryGetMetrics(h.RootId, 20, out _, out float inner, out _, out _, out _, out _));
        Assert.True(h.ScrollStates.TryGetMetrics(h.RootId, 10, out _, out float outer, out _, out _, out _, out _));
        Assert.Equal(40, inner, 1);
        Assert.Equal(20, outer, 1);
    }

    [Fact]
    public void FocusTrapCancelsEvenInsideModalBounds()
    {
        var pair = new Pair();
        using var host = RaviaTestHost.Create(pair, new RaviaTestHostOptions { LogicalWidth = 300, LogicalHeight = 100 });
        var loop = host.Controller;
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 20, 20, PointerButton.Primary));
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 25, 20));
        Assert.True(loop.HasRawPointerMoveCapture);
        pair.Modal = true;
        pair.Change();
        host.Pump();
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 25, 20, PointerButton.Primary));
        Assert.False(loop.HasRawPointerMoveCapture);
        Assert.Equal(0, pair.First.Ups);
        Assert.Equal(1, pair.First.Resets);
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

    [Fact]
    public void StationaryTouchCannotHoldThroughModal()
    {
        var pair = new Pair();
        using var host = RaviaTestHost.Create(pair, new RaviaTestHostOptions { LogicalWidth = 300, LogicalHeight = 100 });
        var loop = host.Controller;
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 20, 20, PointerButton.Primary, modality: InputModality.Touch));
        Assert.True(loop.NextGestureTimerDelaySeconds >= 0);
        pair.Modal = true;
        pair.Change();
        host.Pump();
        Assert.True(loop.NextGestureTimerDelaySeconds < 0);
        loop.TickGestureTimers(1);
        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 20, 20, PointerButton.Primary, modality: InputModality.Touch));
        Assert.Equal(0, pair.First.Ups);
        Assert.Equal(1, pair.First.Resets);
    }
}
