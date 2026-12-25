namespace Ravia.Three;

internal sealed partial class PointerDispatcher
{
    internal void Stop(long epoch)
    {
        if (epoch != 0 && epoch == _epoch) _stopped = true;
    }

    internal void Capture(long epoch, bool acquire)
    {
        if (epoch == 0 || epoch != _epoch || !_pressed || _cancel || _terminating || _keyboard) return;
        if (!acquire && _capture == _current) _capture = -1;
        if (acquire && !_cameraDrag && !_editing && _capture < 0 && Registry.Slots[_current].Hit.Object != null)
        {
            _capture = _current;
            _last = Registry.Slots[_current].Hit;
            _claimed = true;
        }
    }

    /// <summary>
    /// Clicks an object without a pointer: calls its <c>OnClick</c>, then its ancestors', until one stops the event. A press
    /// that is held at the same time is left alone. Returns whether a handler ran.
    /// </summary>
    internal bool DispatchKeyboardClick(Object3D target, KeyModifiers modifiers)
    {
        if (_busy || _disposed) return false;
        _busy = _keyboard = true;
        _stopped = false;
        ViewInput pointer = _input;
        _input = new ViewInput { Modifiers = modifiers };
        bool handled = false;
        Exception? failure = null;
        try
        {
            // The recipients are fixed first: a handler may move or remove the object.
            Registry.Begin();
            Registry.Offer(new Intersection { Object = target }, target);
            for (int i = 0; i < Registry.Length && !_stopped && !_cancel && !Registry.Overflow; i++)
            {
                int index = Registry.Order[i];
                ref var slot = ref Registry.Slots[index];
                if (slot.Removed || !slot.Handlers.Click.Live) continue;
                handled = true;
                Invoke(index, PointerAction.Click, slot.Hit, false);
            }
        }
        catch (Exception ex) { failure = ex; }
        finally
        {
            Registry.Begin();
            _input = pointer;
            _keyboard = false;
            Drain(failure);
        }

        return handled;
    }

    internal void Remove(int slot)
    {
        if (_released || Registry.Slots[slot].Removed || Registry.Slots[slot].Target == null) return;
        Registry.Slots[slot].Removed = true;
        _removed[_pending++] = slot;
        if (!_busy) Drain();
    }

    internal void Cancel()
    {
        if (_released) return;
        _cancel = true;
        if (!_busy) Drain();
    }

    private void Release()
    {
        _pressed = _claimed = _context = _dragged = _cameraDrag = _refused = false;
        _capture = -1;
        _last = default;
        for (int i = 0; i < Registry.Slots.Length; i++) Registry.Slots[i].Down = default;
    }

    private void Terminate(int i)
    {
        ref var slot = ref Registry.Slots[i];
        var hit = _capture == i ? _last : slot.Down;
        slot.Down = default;
        if (_capture == i) _capture = -1;
        if (hit.Object != null) Invoke(i, PointerAction.PointerCancel, hit, false);
    }

    private void Drain(Exception? error = null)
    {
        _busy = true;
        _terminating = true;
        try
        {
            while (_pending > 0 || _cancel)
            {
                if (_cancel)
                {
                    _cancel = false;
                    try { EndEdit(cancelled: true); }
                    catch (Exception ex) { error ??= ex; }
                    HoverEditors(false);
                    while (_hoverCount > 0)
                    {
                        try { Exit(_hoverCount - 1); }
                        catch (Exception ex) { error ??= ex; }
                    }
                    for (int i = 0; i < Registry.Slots.Length; i++)
                    {
                        Registry.Slots[i].LastClick = -1;
                        try { Terminate(i); }
                        catch (Exception ex) { error ??= ex; }
                    }
                    Registry.Begin();
                    Release();
                    _state.Control?.Cancel();
                }
                while (_pending > 0)
                {
                    int i = _removed[--_pending];
                    for (int j = _hoverCount - 1; j >= 0; j--)
                    {
                        if (_hover[j].Index != i) continue;
                        try { Exit(j); }
                        catch (Exception ex) { error ??= ex; }
                    }
                    try { Terminate(i); }
                    catch (Exception ex) { error ??= ex; }
                    Registry.Erase(i);
                }
            }
        }
        finally
        {
            _terminating = false;
            _busy = false;
            if (_disposed && !_released)
            {
                _released = true;
                PickingBudget.ReturnScratch(Budget);
            }
        }
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
    }

    public void Dispose()
    {
        _disposed = true;
        Cancel();
    }
}
