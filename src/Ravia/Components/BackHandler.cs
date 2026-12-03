namespace Ravia;

/// <summary>
/// Zero-GC system Back / Escape navigation interceptor registered on <see cref="IComponentHost"/>
/// in LIFO priority order and automatically detached when the owning component unmounts.
/// </summary>
public interface IBackHandler
{
    /// <summary>True when this handler currently has state to pop or dismiss on Back.</summary>
    bool CanHandleBack { get; }

    /// <summary>
    /// When <c>true</c>, pressing desktop <see cref="KeyCode.Escape"/> also invokes this handler
    /// after IME and open <see cref="StyleFlags.OverlayPortal"/> dismissal (defaults to <c>false</c>).
    /// </summary>
    bool HandlesEscape => false;

    /// <summary>Attempts to consume a Back or Escape action, returning <c>true</c> if handled.</summary>
    bool HandleBack();
}

/// <summary>
/// Zero-GC directional leading-edge pan gesture handler (e.g., iOS swipe-back on <c>&lt;NavHost&gt;</c>)
/// registered on <see cref="IComponentHost"/> and automatically detached on unmount.
/// </summary>
public interface IEdgePanHandler
{
    /// <summary>
    /// Returns <c>true</c> when a pointer press at (<paramref name="logicalX"/>, <paramref name="logicalY"/>)
    /// falls inside this handler's active edge zone and may promote into an edge pan.
    /// </summary>
    bool CanBeginEdgePan(float logicalX, float logicalY);

    /// <summary>Delivers horizontal drag progress (<paramref name="deltaX"/> in logical points) and smoothed velocity (pt/s).</summary>
    void OnEdgePanUpdate(float deltaX, float velocityX);

    /// <summary>Completes or cancels an active edge pan with final <paramref name="deltaX"/> and smoothed <paramref name="velocityX"/>.</summary>
    void OnEdgePanEnd(float deltaX, float velocityX, bool cancelled);
}

/// <summary>
/// Zero-GC bidirectional horizontal pan gesture handler (e.g., <c>&lt;PagerView&gt;</c> / <c>&lt;Carousel&gt;</c>)
/// registered on <see cref="IComponentHost"/> and automatically detached on unmount.
/// </summary>
public interface IHorizontalPanHandler
{
    /// <summary>
    /// Returns <c>true</c> when a pointer press at (<paramref name="logicalX"/>, <paramref name="logicalY"/>)
    /// falls inside this handler's visible, unclipped viewport in <paramref name="arena"/> and may promote into a horizontal pan.
    /// </summary>
    bool CanBeginHorizontalPan(FrameArena arena, float logicalX, float logicalY);

    /// <summary>Delivers signed horizontal drag progress (<paramref name="deltaX"/> in logical points) and smoothed velocity (pt/s).</summary>
    void OnHorizontalPanUpdate(float deltaX, float velocityX);

    /// <summary>Completes or cancels an active horizontal pan with final signed <paramref name="deltaX"/> and smoothed <paramref name="velocityX"/>.</summary>
    void OnHorizontalPanEnd(float deltaX, float velocityX, bool cancelled);
}

internal sealed class BackHandlerStack
{
    private struct Entry
    {
        public ComponentId OwnerId;
        public IBackHandler Handler;
    }

    private Entry[] _entries = new Entry[16];
    private int _count;

    public void Register(ComponentId ownerId, IBackHandler handler)
    {
        if (!ownerId.IsValid || handler is null)
        {
            return;
        }

        for (int i = 0; i < _count; i++)
        {
            if (_entries[i].OwnerId.Value == ownerId.Value && ReferenceEquals(_entries[i].Handler, handler))
            {
                return;
            }
        }

        if (_count == _entries.Length)
        {
            Array.Resize(ref _entries, _entries.Length * 2);
        }

        _entries[_count++] = new Entry { OwnerId = ownerId, Handler = handler };
    }

    public void Unregister(ComponentId ownerId, IBackHandler handler)
    {
        if (handler is null || _count == 0)
        {
            return;
        }

        for (int i = _count - 1; i >= 0; i--)
        {
            if (_entries[i].OwnerId.Value == ownerId.Value && ReferenceEquals(_entries[i].Handler, handler))
            {
                RemoveAt(i);
                return;
            }
        }
    }

    public void ReleaseForComponent(ComponentId ownerId)
    {
        if (!ownerId.IsValid || _count == 0)
        {
            return;
        }

        for (int i = _count - 1; i >= 0; i--)
        {
            if (_entries[i].OwnerId.Value == ownerId.Value)
            {
                RemoveAt(i);
            }
        }
    }

    public bool CanHandle(bool isEscape, ComponentHost host)
    {
        for (int i = _count - 1; i >= 0; i--)
        {
            if (host.IsComponentInteractionSuppressed(_entries[i].OwnerId))
            {
                continue;
            }

            IBackHandler handler = _entries[i].Handler;
            if ((!isEscape || handler.HandlesEscape) && handler.CanHandleBack)
            {
                return true;
            }
        }

        return false;
    }

    public bool TryHandle(bool isEscape, ComponentHost host)
    {
        for (int i = _count - 1; i >= 0; i--)
        {
            if (host.IsComponentInteractionSuppressed(_entries[i].OwnerId))
            {
                continue;
            }

            IBackHandler handler = _entries[i].Handler;
            if ((!isEscape || handler.HandlesEscape) && handler.CanHandleBack && handler.HandleBack())
            {
                return true;
            }
        }

        return false;
    }

    public void Clear()
    {
        Array.Clear(_entries, 0, _count);
        _count = 0;
    }

    private void RemoveAt(int index)
    {
        int tail = _count - index - 1;
        if (tail > 0)
        {
            Array.Copy(_entries, index + 1, _entries, index, tail);
        }

        _entries[--_count] = default;
    }
}

internal sealed class EdgePanHandlerStack
{
    private struct Entry
    {
        public ComponentId OwnerId;
        public IEdgePanHandler Handler;
    }

    private Entry[] _entries = new Entry[8];
    private int _count;

    public void Register(ComponentId ownerId, IEdgePanHandler handler)
    {
        if (!ownerId.IsValid || handler is null)
        {
            return;
        }

        for (int i = 0; i < _count; i++)
        {
            if (_entries[i].OwnerId.Value == ownerId.Value && ReferenceEquals(_entries[i].Handler, handler))
            {
                return;
            }
        }

        if (_count == _entries.Length)
        {
            Array.Resize(ref _entries, _entries.Length * 2);
        }

        _entries[_count++] = new Entry { OwnerId = ownerId, Handler = handler };
    }

    public void Unregister(ComponentId ownerId, IEdgePanHandler handler)
    {
        if (handler is null || _count == 0)
        {
            return;
        }

        for (int i = _count - 1; i >= 0; i--)
        {
            if (_entries[i].OwnerId.Value == ownerId.Value && ReferenceEquals(_entries[i].Handler, handler))
            {
                RemoveAt(i);
                return;
            }
        }
    }

    public void ReleaseForComponent(ComponentId ownerId)
    {
        if (!ownerId.IsValid || _count == 0)
        {
            return;
        }

        for (int i = _count - 1; i >= 0; i--)
        {
            if (_entries[i].OwnerId.Value == ownerId.Value)
            {
                RemoveAt(i);
            }
        }
    }

    public IEdgePanHandler? TryFindAt(float logicalX, float logicalY, ComponentHost host)
    {
        for (int i = _count - 1; i >= 0; i--)
        {
            if (host.IsComponentInteractionSuppressed(_entries[i].OwnerId))
            {
                continue;
            }

            IEdgePanHandler handler = _entries[i].Handler;
            if (handler.CanBeginEdgePan(logicalX, logicalY))
            {
                return handler;
            }
        }

        return null;
    }

    public bool Contains(IEdgePanHandler handler)
    {
        for (int i = 0; i < _count; i++)
        {
            if (ReferenceEquals(_entries[i].Handler, handler))
            {
                return true;
            }
        }

        return false;
    }

    public void Clear()
    {
        Array.Clear(_entries, 0, _count);
        _count = 0;
    }

    private void RemoveAt(int index)
    {
        int tail = _count - index - 1;
        if (tail > 0)
        {
            Array.Copy(_entries, index + 1, _entries, index, tail);
        }

        _entries[--_count] = default;
    }
}

internal sealed class HorizontalPanHandlerStack
{
    private struct Entry
    {
        public ComponentId OwnerId;
        public IHorizontalPanHandler Handler;
    }

    private Entry[] _entries = new Entry[8];
    private int _count;

    public void Register(ComponentId ownerId, IHorizontalPanHandler handler)
    {
        if (!ownerId.IsValid || handler is null)
        {
            return;
        }

        for (int i = 0; i < _count; i++)
        {
            if (_entries[i].OwnerId.Value == ownerId.Value && ReferenceEquals(_entries[i].Handler, handler))
            {
                return;
            }
        }

        if (_count == _entries.Length)
        {
            Array.Resize(ref _entries, _entries.Length * 2);
        }

        _entries[_count++] = new Entry { OwnerId = ownerId, Handler = handler };
    }

    public void Unregister(ComponentId ownerId, IHorizontalPanHandler handler)
    {
        if (handler is null || _count == 0)
        {
            return;
        }

        for (int i = _count - 1; i >= 0; i--)
        {
            if (_entries[i].OwnerId.Value == ownerId.Value && ReferenceEquals(_entries[i].Handler, handler))
            {
                RemoveAt(i);
                return;
            }
        }
    }

    public void ReleaseForComponent(ComponentId ownerId)
    {
        if (!ownerId.IsValid || _count == 0)
        {
            return;
        }

        for (int i = _count - 1; i >= 0; i--)
        {
            if (_entries[i].OwnerId.Value == ownerId.Value)
            {
                RemoveAt(i);
            }
        }
    }

    public IHorizontalPanHandler? TryFindAt(FrameArena arena, float logicalX, float logicalY, ComponentHost host)
    {
        for (int i = _count - 1; i >= 0; i--)
        {
            if (host.IsComponentInteractionSuppressed(_entries[i].OwnerId))
            {
                continue;
            }

            IHorizontalPanHandler handler = _entries[i].Handler;
            if (handler.CanBeginHorizontalPan(arena, logicalX, logicalY))
            {
                return handler;
            }
        }

        return null;
    }

    public bool Contains(IHorizontalPanHandler handler)
    {
        for (int i = 0; i < _count; i++)
        {
            if (ReferenceEquals(_entries[i].Handler, handler))
            {
                return true;
            }
        }

        return false;
    }

    public void Clear()
    {
        Array.Clear(_entries, 0, _count);
        _count = 0;
    }

    private void RemoveAt(int index)
    {
        int tail = _count - index - 1;
        if (tail > 0)
        {
            Array.Copy(_entries, index + 1, _entries, index, tail);
        }

        _entries[--_count] = default;
    }
}
