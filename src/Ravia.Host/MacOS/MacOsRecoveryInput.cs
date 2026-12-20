namespace Ravia.Host.MacOS;

internal enum MacPointerRoute { Normal, AppKit, Consume }

internal struct MacPointerRouting
{
    // Physical ownership survives isolation and recovery, unlike component capture.
    private int _contentButtons;

    internal void HandOffWindowDrag(FrameLoopController loop)
    {
        // AppKit consumes the primary up. Retire only that physical button, without a scene click.
        _ = Route(loop, PointerEventKind.Up, PointerButton.Primary, content: false);
    }

    internal MacPointerRoute Route(FrameLoopController loop, PointerEventKind kind, PointerButton button, bool content)
    {
        if (button == PointerButton.None)
        {
            if (!content) return MacPointerRoute.AppKit;
        }
        else
        {
            int mask = 1 << (int)button;
            if (kind == PointerEventKind.Down)
            {
                if (content) _contentButtons |= mask;
                else _contentButtons &= ~mask;
            }

            if ((_contentButtons & mask) == 0) return MacPointerRoute.AppKit;
            if (kind == PointerEventKind.Up) _contentButtons &= ~mask;
        }

        return loop.FilterPointer(kind, button) ? MacPointerRoute.Consume : MacPointerRoute.Normal;
    }
}

// AppKit main thread. A detached element keeps only an opaque number in its former
// stable-id slot. All elements from one isolation share one entry, never a native handle.
internal sealed class MacProxyRecovery
{
    private static MacProxyRecovery? s_head;
    private MacProxyRecovery? _next;
    private MacProxyRecovery? _previous;
    private uint _generation;
    private static ulong s_sequence;
    private FrameLoopController? _loop;
    private ulong _token;

    internal void Bind(FrameLoopController? loop)
    {
        if (_loop == loop) return;
        Invalidate();
        if (_loop is not null)
        {
            _loop.AttachmentChanged -= Invalidate;
            _loop.IsolationChanged -= OnIsolationChanged;
        }

        _loop = loop;
        if (loop is not null)
        {
            loop.AttachmentChanged += Invalidate;
            loop.IsolationChanged += OnIsolationChanged;
        }
    }

    // A reentrant accessibility query can already have detached this generation's
    // proxies when the isolation notification reaches us.
    private void OnIsolationChanged()
    {
        if (_loop is not { IsSurfaceIsolated: true } || _generation != _loop.IsolationGeneration)
            Invalidate();
    }

    private void Invalidate()
    {
        if (_token == 0) return;
        if (_previous is null) s_head = _next;
        else _previous._next = _next;
        if (_next is not null) _next._previous = _previous;
        _previous = _next = null;
        _token = 0;
    }

    internal ulong DetachToken
    {
        get
        {
            if (_loop is not { IsSurfaceIsolated: true }) return 0;
            if (_generation != _loop.IsolationGeneration) Invalidate();
            if (_token == 0)
            {
                _generation = _loop.IsolationGeneration;
                _token = checked(++s_sequence);
                _next = s_head;
                if (_next is not null) _next._previous = this;
                s_head = this;
            }

            return _token;
        }
    }

    internal static bool Press(ulong token)
    {
        for (MacProxyRecovery? route = s_head; route is not null; route = route._next)
        {
            if (route._token == token && route._loop is { SurfaceEligible: true, IsSurfaceIsolated: true } loop &&
                route._generation == loop.IsolationGeneration)
                return loop.RequestSurfaceProbe();
        }

        return false;
    }
}
