namespace Ravia;

public sealed partial class InteractionController
{
    private ViewRoute? _pressView, _overView, _pinchView;
    private bool _dispatching, _touchOrigin, _discardPress, _discardPinch;
    private bool _ordinaryPress, _viewClaimed, _mouseKnown, _secondary;
    private float _lastViewX, _lastViewY, _downViewX, _downViewY;
    private double _holdAt;

    internal bool PendingView => _pressView != null && !_viewClaimed;

    internal void Forget(ViewRoute view)
    {
        if (_pressView == view)
        {
            _discardPress = true;
            _pressView = null;
            _viewClaimed = false;
            _holdAt = 0;
        }
        if (_overView == view) _overView = null;
        if (_wheelOrigin == view) _wheelOrigin = null;
        if (_pinchView == view) { _pinchView = null; _discardPinch = true; }
    }

    private bool CancelViews()
    {
        bool any = _pressView != null || _overView != null || _pinchView != null;
        _ordinaryPress = _mouseKnown = false;
        _pressView?.Reset();
        _overView?.Reset();
        _pinchView?.Reset();
        _discardPress = _discardPinch = false;
        return any;
    }

    private static ViewRoute? FindView(FrameArena arena, ComponentHost host, float x, float y)
    {
        Span<uint> nodes = stackalloc uint[64];
        int n = HitTester.CollectChain(arena, x, y, nodes, out bool overflow);
        if (overflow) return null;
        foreach (uint index in nodes[..n])
        {
            ref readonly var node = ref arena.ActiveNodes[(int)index];
            for (var r = host.Routes; r != null; r = r.Next)
                if (node.EventSlotId == 1 && r.Node == index && r.Owner.Value == node.ComponentId && r.Key == node.StableKey && r.Target.Interactive)
                    return r;
            if (node.InteractionFlags != InteractionFlags.None || (node.Style.Flags & StyleFlags.OverlayOccludesPointer) != 0) break;
        }
        return null;
    }

    private bool Send(ViewRoute view, FrameArena arena, ComponentHost host, float x, float y, ref ViewInput input)
    {
        if (view.Sending) return false;
        if (!view.Owner.IsValid || view.Node >= arena.NodeCount ||
            arena.ActiveNodes[(int)view.Node].EventSlotId != 1 ||
            arena.ActiveNodes[(int)view.Node].ComponentId != view.Owner.Value ||
            arena.ActiveNodes[(int)view.Node].StableKey != view.Key ||
            !HitTester.TryGlobalToLocal(arena, view.Node, x, y, out input.X, out input.Y))
        {
            view.Reset();
            return false;
        }
        var box = arena.ActiveLayoutBoxes[(int)view.Node];
        if (!(box.Width > 0 && box.Height > 0)) { view.Reset(); return false; }
        input.Routed = true;
        input.ScreenX = x;
        input.ScreenY = y;
        input.Width = box.Width;
        input.Height = box.Height;
        if (input.Action == ViewAction.Move || input.Action == ViewAction.Pinch)
        {
            bool pinch = input.Action == ViewAction.Pinch;
            if (!HitTester.TryGlobalToLocal(arena, view.Node, pinch ? x - input.Dx : _lastViewX,
                pinch ? y - input.Dy : _lastViewY, out float px, out float py)) { view.Reset(); return false; }
            input.Dx = input.X - px;
            input.Dy = input.Y - py;
        }
        SyncLiveGestureClock();
        input.Time = _gestureClockSeconds;
        view.Controller = this;
        view.Input = input;
        view.Sending = _dispatching = true;
        try
        {
            bool sent = host.DispatchEvent(view.Owner, 1, new UiEvent(UiEventKind.PointerMove, stableKey: view.Key));
            input = view.Input;
            return sent;
        }
        catch
        {
            try { view.Reset(); }
            catch (Exception) { /* Preserve the original dispatch failure. */ }
            throw;
        }
        finally { view.Sending = _dispatching = false; view.Input = default; }
    }

    private bool ValidateHeldView(FrameArena arena)
    {
        if ((_pressView ?? _pinchView) is not { } held) return true;
        if (held.Node < arena.NodeCount && arena.ActiveNodes[(int)held.Node].EventSlotId == 1 &&
            arena.ActiveLayoutBoxes[(int)held.Node] is { Width: > 0, Height: > 0 } &&
            HitTester.TryGlobalToLocal(arena, held.Node, _lastViewX, _lastViewY, out _, out _) &&
            (!arena.HasOverlays || !HitTester.TryFindTopmostOverlay(arena,
                StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap, out HitTestMatch modal) ||
                HitTester.IsNodeDescendantOf(arena.ActiveNodes, modal.NodeIndex, held.Node))) return true;
        held.Reset();
        return false;
    }

    internal void RefreshView(FrameArena arena, ComponentHost host)
    {
        if (!ValidateHeldView(arena)) return;
        if (!_mouseKnown || _ordinaryPress || _pinchView != null) return;
        ViewInput refresh = new() { Action = ViewAction.Refresh };
        RouteView(arena, host, _lastViewX, _lastViewY, ref refresh);
    }

    internal bool RouteView(FrameArena arena, ComponentHost host, float x, float y, ref ViewInput input)
    {
        var kind = input.Action;
        if (_dispatching) { input.Stop = true; return true; }
        if ((_pressView != null || _ordinaryPress) && (kind == ViewAction.Down ||
            kind == ViewAction.Up && (input.Secondary != _secondary || input.Touch != _touchOrigin))) return true;
        if (kind == ViewAction.Down)
        {
            _discardPress = false;
            _touchOrigin = input.Touch;
            _secondary = input.Secondary;
        }
        if (_discardPress && kind is ViewAction.Up or ViewAction.Move)
        {
            if (kind == ViewAction.Up) _discardPress = false;
            return true;
        }
        if (input.PinchStart) _discardPinch = false;
        if (_discardPinch && kind is ViewAction.Pinch or ViewAction.PinchEnd)
        {
            if (kind == ViewAction.PinchEnd) _discardPinch = false;
            return true;
        }
        if (host.Routes == null)
        {
            if (kind == ViewAction.Up) _ordinaryPress = false;
            return false;
        }
        uint modalRoot = uint.MaxValue;
        if (arena.HasOverlays && HitTester.TryFindTopmostOverlay(arena,
            StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap, out HitTestMatch modal))
        {
            modalRoot = modal.NodeIndex;
            if ((_pressView ?? _pinchView) is { } held && !HitTester.IsNodeDescendantOf(arena.ActiveNodes, modalRoot, held.Node))
            {
                CancelViews();
                return true;
            }
            if (!HitTester.IsPointInsideOverlayOrAnchor(arena, modalRoot, x, y))
            {
                CancelViews();
                return false;
            }
        }
        if (kind == ViewAction.Down && arena.HasOverlays &&
            HitTester.TryFindTopmostOverlay(arena, StyleFlags.OverlayPortal | StyleFlags.OverlayDismissOnOutsideClick,
                out HitTestMatch popup, requireEventSlot: true) &&
            !HitTester.IsPointInsideOverlayOrAnchor(arena, popup.NodeIndex, x, y))
        {
            _ordinaryPress = true;
            return false;
        }
        if (kind == ViewAction.Exit) _mouseKnown = false;
        if (_ordinaryPress || HasPointerCapture || _snapshot.PressedComponentId != 0)
        {
            if (kind == ViewAction.Up) _ordinaryPress = false;
            return false;
        }
        var hit = kind == ViewAction.Exit ? null : FindView(arena, host, x, y);
        if (modalRoot != uint.MaxValue && hit != null && !HitTester.IsNodeDescendantOf(arena.ActiveNodes, modalRoot, hit.Node)) hit = null;
        if (kind is ViewAction.Pinch or ViewAction.PinchEnd)
        {
            if (_pinchActive) return false;
            if (_pinchView == null && input.PinchStart)
            {
                var target = _pressView ?? hit;
                if (target?.Target.Navigable != true) return false;
                _pressView?.Reset();
                _discardPress = false;
                _pinchView = target;
            }
            if (_pinchView is not { } pair) return false;
            if (kind == ViewAction.PinchEnd) _pinchView = null;
            return Send(pair, arena, host, x, y, ref input);
        }
        if (kind == ViewAction.Down && hit == null)
            _ordinaryPress = true;
        if (kind != ViewAction.Wheel && _overView != null && _overView != hit)
        {
            var old = _overView;
            _overView = null;
            ViewInput exit = new() { Action = ViewAction.Exit };
            Send(old, arena, host, x, y, ref exit);
        }
        if (kind == ViewAction.Exit || _ordinaryPress) return false;
        if (hit != null && _snapshot.HoveredComponentId != 0) HandlePointerLeave(host, input.Modifiers);
        if (kind == ViewAction.Up && _pressView == null) return false;
        if (kind == ViewAction.Down && _pressView != null) return true;
        if (kind == ViewAction.Down)
        {
            _pressView = hit;
            _downViewX = x;
            _downViewY = y;
            _secondary = input.Secondary;
        }
        var route = kind == ViewAction.Wheel ? hit : _pressView ?? hit;
        if (kind != ViewAction.Wheel)
        {
            _mouseKnown = !input.Touch;
            _overView = hit == route ? hit : null;
        }
        try
        {
            if (route == null) return false;
            input.Outside = route != hit;
            if (_pressView != null) input.Secondary = _secondary;
            if (kind == ViewAction.Wheel) input.WheelRoute = route;
            if (!Send(route, arena, host, x, y, ref input)) return false;
            if (input.Aborted)
            {
                Forget(route);
                return true;
            }
            if (_pressView != null)
            {
                _viewClaimed |= input.Claim;
                if (kind == ViewAction.Down && input.Touch) _holdAt = input.Time + _longPressDurationSeconds;
                float dx = x - _downViewX, dy = y - _downViewY;
                if (dx * dx + dy * dy > 16) _holdAt = 0;
            }
            return true;
        }
        finally
        {
            if (kind != ViewAction.Wheel) { _lastViewX = x; _lastViewY = y; }
            if (kind == ViewAction.Up)
            {
                _discardPress = false;
                _pressView = null;
                _holdAt = 0;
                _viewClaimed = false;
                if (input.Touch) _overView = null;
            }
        }
    }

    private ViewRoute? _wheelOrigin;
    private float _wheelX, _wheelY;
    internal bool RouteWheelResidual(FrameArena arena, ComponentHost host, float x, float y, in ViewInput packet, ScrollPhase phase, bool precise)
    {
        if (_dispatching) return true;
        bool terminal = phase is ScrollPhase.Ended or ScrollPhase.Cancelled or ScrollPhase.MomentumEnded;
        var origin = packet.WheelRoute;
        if (terminal && _wheelOrigin != null)
        {
            origin = _wheelOrigin;
            x = _wheelX;
            y = _wheelY;
            _wheelOrigin = null;
        }
        else if (packet.Stop || (packet.Dx == 0 && packet.Dy == packet.WheelUsed)) return false;
        if (origin == null || !origin.Owner.IsValid) return false;
        if (!terminal && precise && phase != ScrollPhase.None)
        {
            _wheelOrigin = origin;
            _wheelX = x;
            _wheelY = y;
        }
        _ = ScrollCore(arena, host, x, y, packet.Stop ? 0 : packet.Dx, packet.Stop ? 0 : packet.Dy - packet.WheelUsed,
            packet.Modifiers, phase, precise, origin);
        return true;
    }
}
