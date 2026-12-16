namespace Ravia.Three;

internal sealed partial class PointerDispatcher
{
    internal void Stop(long epoch)
    {
        if (epoch != 0 && epoch == _epoch) _stopped = true;
    }

    internal void Capture(long epoch, bool acquire)
    {
        if (epoch == 0 || epoch != _epoch || !_pressed || _cancel || _terminating) return;
        if (!acquire && _capture == _current) _capture = -1;
        if (acquire && !_cameraDrag && _capture < 0 && Registry.Slots[_current].Hit.Object != null)
        {
            _capture = _current;
            _last = Registry.Slots[_current].Hit;
            _claimed = true;
        }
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
        _pressed = _claimed = _context = _dragged = _cameraDrag = false;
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
