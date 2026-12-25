namespace Ravia.Host.MacOS;

/// <summary>The system calls behind a mouse capture, so that tests never touch the real cursor.</summary>
internal interface IMacOsCursor
{
    /// <summary>A clock that never goes back, in milliseconds.</summary>
    long Now { get; }

    /// <summary>Lets the mouse move the cursor, or not.</summary>
    bool Connect(bool connected);

    bool Hide();

    void Show();
}

/// <summary>What the capture needs to know about a window.</summary>
internal interface IMacOsLockWindow
{
    /// <summary>Whether the window is open and in use, with the cursor over its content.</summary>
    bool CanLock { get; }

    /// <summary>Whether the left button (Ctrl+click included) went down in the content and is still down.</summary>
    bool LeftHeld { get; }

    bool RightHeld { get; }

    /// <summary>Tells the scene that the cursor left.</summary>
    void ClearHover();
}

/// <summary>
/// The mouse capture of this process (plan m10d F3b-3 E15/E16): one owner, one hidden cursor, and every way out gives the
/// cursor back exactly once. The frozen cursor still lies over whatever started the capture, so no event of the mouse may reach
/// the scene meanwhile. AppKit main thread only.
/// </summary>
internal sealed class MacOsRelativePointer(IMacOsCursor cursor)
{
    internal const ulong LeftDown = 1, LeftUp = 2, RightDown = 3, RightUp = 4, Moved = 5, LeftDragged = 6, RightDragged = 7,
        KeyDown = 10, KeyUp = 11, Rotate = 18, Scroll = 22, OtherDown = 25, OtherUp = 26, OtherDragged = 27, Magnify = 30;

    internal const ushort EscapeKey = 53;

    /// <summary>A capture has to follow something the user did in the window.</summary>
    internal const long InputWindowMs = 1000;

    private IRelativePointerTarget? _target;
    private IMacOsLockWindow? _window, _inputWindow;
    private long _inputAt;
    private Owner _left, _right;
    private bool _leftIsSecondary, _leavePending, _escapeHeld;

    /// <summary>Who hears of the release of a button: the scene it was pressed in, or the capture.</summary>
    private enum Owner { None, Scene, Capture }

    /// <summary>The capture of this process. Replaced by tests only.</summary>
    internal static MacOsRelativePointer Shared { get; set; } = new(new MacOsSystemCursor());

    internal bool IsLocked => _target != null;

    internal bool TryLock(IMacOsLockWindow window, IRelativePointerTarget target)
    {
        if (_target != null || !ReferenceEquals(_inputWindow, window) || cursor.Now - _inputAt > InputWindowMs || !window.CanLock) return false;
        if (!cursor.Connect(false)) return false;
        if (!cursor.Hide())
        {
            _ = cursor.Connect(true);
            return false;
        }

        _target = target;
        _window = window;

        // A button that is still down from the capture before stays with the capture.
        if (_left != Owner.Capture) _left = window.LeftHeld ? Owner.Scene : Owner.None;
        if (_right != Owner.Capture) _right = window.RightHeld ? Owner.Scene : Owner.None;
        _leavePending = true;
        return true;
    }

    /// <summary>The owner lets go.</summary>
    internal void Release(IRelativePointerTarget target)
    {
        if (ReferenceEquals(_target, target)) _ = GiveBack();
    }

    /// <summary>The window is left, blocked or closed: gives the cursor back, then tells the owner.</summary>
    internal void End(IMacOsLockWindow window)
    {
        if (ReferenceEquals(_inputWindow, window)) _inputWindow = null;
        if (ReferenceEquals(_window, window)) GiveBack()?.Lost();
    }

    /// <summary>
    /// Looks at an event before the window does. <paramref name="window"/> is the window that received it, which may lie over
    /// the one that owns the capture. Returns whether the event is used up.
    /// </summary>
    internal bool Filter(IMacOsLockWindow window, ulong type, float dx, float dy, KeyModifiers modifiers, ushort key, bool repeat)
    {
        if (key == EscapeKey && type is KeyDown or KeyUp) return Escape(type == KeyDown, repeat);
        if (type is LeftDown or LeftUp or RightDown or RightUp or OtherDown or OtherUp or KeyDown)
        {
            _inputWindow = window;
            _inputAt = cursor.Now;
        }

        // Not inside the click that started the capture: leaving would cancel that click.
        if (_leavePending && _left != Owner.Scene && _right != Owner.Scene)
        {
            _leavePending = false;
            _window!.ClearHover();
        }

        switch (type)
        {
            case Moved or LeftDragged or RightDragged or OtherDragged when _target != null:
                _target.Move(dx, dy);
                return true;
            case LeftDragged:
                return _left == Owner.Capture;
            case RightDragged:
                return _right == Owner.Capture;
            case LeftDown:
                if (_target != null)
                    _leftIsSecondary = (modifiers & (KeyModifiers.Control | KeyModifiers.Meta | KeyModifiers.Alt)) == KeyModifiers.Control;
                return Press(ref _left, _leftIsSecondary, modifiers);
            case RightDown:
                return Press(ref _right, secondary: true, modifiers);
            case LeftUp:
                return Lift(ref _left, _leftIsSecondary, modifiers);
            case RightUp:
                return Lift(ref _right, secondary: true, modifiers);
            default:
                return _target != null && type is OtherDown or OtherUp or Scroll or Magnify or Rotate;
        }
    }

    private bool Press(ref Owner button, bool secondary, KeyModifiers modifiers)
    {
        bool used = _target != null;
        button = used ? Owner.Capture : Owner.None;
        _target?.Button(secondary, down: true, modifiers);
        return used;
    }

    private bool Lift(ref Owner button, bool secondary, KeyModifiers modifiers)
    {
        Owner owner = button;
        button = Owner.None;
        if (owner == Owner.Scene) return false;
        bool used = _target != null || owner == Owner.Capture;
        if (owner == Owner.Capture) _target?.Button(secondary, down: false, modifiers);
        return used;
    }

    /// <summary>Escape ends the capture and nothing else, however long it is held.</summary>
    private bool Escape(bool down, bool repeat)
    {
        bool ours = _escapeHeld && (!down || repeat);
        _escapeHeld = down && (ours || _target != null);
        if (!down || _target == null) return ours;
        _inputWindow = null;
        GiveBack()!.Lost();
        return true;
    }

    private IRelativePointerTarget? GiveBack()
    {
        IRelativePointerTarget? target = _target;
        if (target == null) return null;
        _target = null;
        _window = null;
        _leavePending = false;

        // A button pressed during the capture stays with it until it is up; the scene never saw it go down.
        if (_left == Owner.Scene) _left = Owner.None;
        if (_right == Owner.Scene) _right = Owner.None;
        try { _ = cursor.Connect(true); }
        finally { cursor.Show(); }
        return target;
    }
}
