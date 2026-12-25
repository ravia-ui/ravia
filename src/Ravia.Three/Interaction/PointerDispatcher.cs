using Ravia.Three.Components;
using static Ravia.Three.PointerAction;

namespace Ravia.Three;

internal sealed partial class PointerDispatcher : IDisposable
{
    private const int Budget = 768 * 1024;
    private readonly ThreeState _state;
    internal readonly InteractionRegistry Registry;
    private ViewInput _input;
    private bool _busy, _disposed, _released, _pressed, _dragged, _claimed, _context, _stopped, _cancel;
    private float _x, _y;
    private int _current, _capture = -1;
    private long _sequence, _epoch;
    private Intersection _last;
    private readonly int[] _removed;
    private int _pending;
    private readonly Hover[] _hover;
    private int _hoverCount;

    internal PointerDispatcher(ThreeState state)
    {
        if (StorageBytes > Budget || !PickingBudget.TryScratch(Budget))
            throw new InvalidOperationException("Interaction scratch budget exhausted.");
        try
        {
            _state = state;
            Registry = new();
            _removed = new int[InteractionRegistry.Limit];
            _hover = new Hover[256];
        }
        catch { PickingBudget.ReturnScratch(Budget); throw; }
    }

    internal static int StorageBytes => 40960 + 1024 * (System.Runtime.CompilerServices.Unsafe.SizeOf<InteractionRegistry.Registration>() + 8)
        + 256 * System.Runtime.CompilerServices.Unsafe.SizeOf<Hover>();

    internal void Dispatch(ref ViewInput input)
    {
        if (_busy || _disposed) return;
        _busy = true;
        _input = input;
        _stopped = false;
        Exception? failure = null;
        try
        {
            Process();
            input = _input;
            input.Claim = _cameraDrag || _claimed || _capture >= 0;
            input.Stop = _stopped;
            input.Aborted = _cancel;
        }
        catch (Exception ex) { _cancel = true; failure = ex; }
        finally
        {
            if (input.Action == ViewAction.Up && !_cancel) Release();
            Drain(failure);
        }
    }

    private void Process()
    {
        var control = _state.Control;
        var kind = _input.Action;
        if (kind == ViewAction.Exit)
        {
            // A handle that is held stays marked while the pointer is outside.
            if (!_editing) HoverEditors(false);
            FlushHover();
            return;
        }

        if (kind == ViewAction.PinchEnd)
        {
            if (_input.PinchCancelled) control?.Cancel();
            return;
        }
        if (kind == ViewAction.Pinch)
        {
            if (control != null)
            {
                bool moved = (_input.Dx != 0 || _input.Dy != 0) && control.Drag(_input.Dx, _input.Dy, _input.Width, _input.Height, true);
                if (control.Zoom(1000 * MathF.Log(_input.Scale)) != 0 || moved) _state.Invalidate();
            }
            return;
        }

        if (_cameraDrag && kind is ViewAction.Move or ViewAction.Up or ViewAction.Refresh)
        {
            if (kind == ViewAction.Move && control?.Drag(_input.Dx, _input.Dy, _input.Width, _input.Height, _input.Secondary) == true)
                _state.Invalidate();
            return;
        }
        // Measure slop in host logical points, independently of viewport transforms.
        float x = _input.Routed ? _input.ScreenX : _input.X;
        float y = _input.Routed ? _input.ScreenY : _input.Y;
        if (kind == ViewAction.Down)
        {
            _pressed = true;
            _x = x;
            _y = y;
        }
        if (_pressed && kind is ViewAction.Move or ViewAction.Up)
        {
            float dx = x - _x, dy = y - _y;
            _dragged |= dx * dx + dy * dy > 16;
        }
        if (RouteEdit(kind)) return;
        Registry.Begin();
        if (!_input.Outside && Registry.Count > 0)
            _state.Picking.CollectUi(_state.Scene, _state.Camera,
                new Vector2(2 * _input.X / _input.Width - 1, 1 - 2 * _input.Y / _input.Height), Registry);
        Registry.Sort();
        int direct = Registry.Length;
        if (_capture >= 0 && kind != ViewAction.Refresh)
            Registry.Offer(_last, Registry.Slots[_capture].Target);
        if (Registry.Overflow || direct > _hover.Length && kind is ViewAction.Move or ViewAction.Down or ViewAction.Refresh)
        {
            _cancel = true;
            return;
        }

        if (kind is ViewAction.Move or ViewAction.Refresh or ViewAction.Down)
            Reconcile(Boundary(direct));
        if (kind == ViewAction.Refresh || _cancel) return;
        if (kind == ViewAction.Hold && (!_pressed || _dragged || _context)) return;

        var action = kind switch
        {
            ViewAction.Down => PointerDown,
            ViewAction.Up => PointerUp,
            ViewAction.Wheel => Wheel,
            ViewAction.Hold => ContextMenu,
            _ => PointerMove
        };
        int end = Boundary(direct);
        int delivered = Deliver(action, direct, end < direct ? end : Registry.Length);
        if (kind == ViewAction.Move && !_stopped && !_overStop && _block >= 0)
        {
            // A conditional stop lifted. Admit the previously blocked suffix once.
            _block = -1;
            Reconcile(direct);
            end = Boundary(direct);
            delivered = Deliver(action, direct, end < direct ? end : Registry.Length, delivered);
        }
        if (_stopped && delivered > 0 && delivered <= direct && kind is ViewAction.Move or ViewAction.Down)
        {
            int index = Registry.Order[delivered - 1];
            if (_block != index) _overStop = false;
            _block = index;
            Trim(delivered);
        }
        if (_cancel) return;
        if (kind == ViewAction.Hold && _context)
        {
            // The menu wins over a drag that has not started.
            _claimed = true;
            EndEdit(cancelled: false);
        }
        if (kind == ViewAction.Up)
        {
            if (_pressed && !_dragged && !_context)
            {
                _stopped = false;
                Deliver(_input.Secondary ? ContextMenu : Click, direct, Math.Min(delivered, direct), common: true);
            }
            if (_input.Touch) FlushHover();
            return;
        }
        if (kind == ViewAction.Wheel)
        {
            if (!_stopped && control != null && (_input.WheelUsed = control.Zoom(_input.Dy)) != 0) _state.Invalidate();
            return;
        }
        if (!_pressed) return;
        _claimed |= _stopped || _capture >= 0;
        if (!_claimed && _dragged && kind == ViewAction.Move && control != null && control.Drag(_input.Dx, _input.Dy, _input.Width, _input.Height, _input.Secondary))
        {
            _cameraDrag = true;
            FlushHover();
            for (int i = 0; i < Registry.Slots.Length; i++) Terminate(i);
            _state.Invalidate();
        }
    }

    private bool _cameraDrag, _terminating, _keyboard;
    private int Deliver(PointerAction action, int direct, int n, int i = 0, bool common = false)
    {
        for (; i < n && !_stopped && !_cancel; i++)
        {
            int index = Registry.Order[i];
            ref var slot = ref Registry.Slots[index];
            if (slot.Removed || ((common || action == ContextMenu) && slot.Down.Object == null)) continue;
            if (action == PointerDown) slot.Down = slot.Hit;
            if (index == _capture && i < direct) _last = slot.Hit;
            Invoke(index, action, slot.Hit, i < direct);
            if (action == Click && !slot.Removed)
            {
                if (slot.LastClick >= 0 && _input.Time - slot.LastClick <= .300)
                {
                    slot.LastClick = -1;
                    Invoke(index, DoubleClick, slot.Hit, true);
                }
                else slot.LastClick = _input.Time;
            }
        }
        return i;
    }

    private void Invoke(int i, PointerAction action, in Intersection hit, bool live)
    {
        ref var slot = ref Registry.Slots[i];
        if (slot.Removed && action is not (PointerOut or PointerLeave or PointerCancel)) return;
        var callback = slot.Handlers.Get(action);
        if (!callback.Live) return;
        if (action == ContextMenu) _context = true;
        _current = i;
        _epoch = ++_sequence;
        try { callback.Invoke(new ThreePointerEvent(this, _epoch, _input, hit, slot.Target!, live, _keyboard)); }
        finally { _epoch = 0; }
    }
}
