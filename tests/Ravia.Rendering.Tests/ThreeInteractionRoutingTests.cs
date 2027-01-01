using Ravia.Host;
using Ravia.Testing;
using Ravia.Tests;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class ThreeInteractionRoutingTests
{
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
