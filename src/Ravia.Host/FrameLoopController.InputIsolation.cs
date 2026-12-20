namespace Ravia.Host;

internal interface ISurfaceInputCancellation
{
    NativeHostManager? NativeHosts { get; }
    void CancelForSurfaceFailure();
    void RestorePreparedProducers(bool viewports, bool videos);
}

internal interface ISurfaceFailureSink
{
    void SetSurfaceHidden(bool hidden);
}

public sealed partial class FrameLoopController
{
    private readonly HeldSet _contacts = new(32);
    private readonly HeldSet _keys = new(256);
    private int _buttons;
    private KeyModifiers _heldModifiers;
    private bool HasHeldInput => _contacts.Active || _keys.Active || _buttons != 0 || _heldModifiers != KeyModifiers.None;
    private bool _draining;
    internal uint IsolationGeneration { get; private set; }
    internal bool InputBlocked => _isolated || _draining;
    internal Action? SuspendEditor { get; set; }
    internal Action? IsolationChanged { get; set; }
    internal NativeHostManager? HostNativeHosts { get; set; }
    private NativeHostManager? PlacementManager => HostNativeHosts ?? (_scene as ISurfaceInputCancellation)?.NativeHosts;

    private sealed class HeldSet(int capacity)
    {
        private readonly long[] _ids = new long[capacity];
        private int _count;
        private bool _overflow;
        internal bool Active => _count != 0 || _overflow;

        internal bool Update(long id, bool down)
        {
            int index = _ids.AsSpan(0, _count).IndexOf(id);
            if (down)
            {
                // A repeat may be the first event after a focus transfer.
                if (index >= 0) return false;
                if (_count == _ids.Length)
                {
                    // Unknown releases cannot safely drain unidentified holds. Wait
                    // for the host's focus reset (or an all-contact cancellation).
                    _overflow = true;
                    return false;
                }

                _ids[_count++] = id;
                return true;
            }

            if (index >= 0) _ids[index] = _ids[--_count];
            return false;
        }

        internal void Clear()
        {
            _count = 0;
            _overflow = false;
        }
    }

    internal void NotifyAttachmentChanged()
    {
        // A retained iOS view can move directly between windows while still isolated.
        // Retire the old retry element and its cached projection before accepting input.
        if (_isolated)
        {
            IsolationGeneration++;
            BumpAccessibilityVersion();
        }

        AttachmentChanged?.Invoke();
    }

    private void EnterInputIsolation()
    {
        IsolationGeneration++;
        _draining = HasHeldInput;
        _blockedBack |= _predictiveStarted;
        // A failed user callback must not leave the remaining native views interactive.
        Exception? failure = null;
        SceneInvalidation invalidation = default;
        try { SuspendEditor?.Invoke(); }
        catch (Exception ex) { failure ??= ex; }
        try { (_scene as ISurfaceInputCancellation)?.CancelForSurfaceFailure(); }
        catch (Exception ex) { failure ??= ex; }
        try { _scene.OnPointerCancel(ref invalidation); }
        catch (Exception ex) { failure ??= ex; }
        try { _scene.OnWindowResignKey(ref invalidation); }
        catch (Exception ex) { failure ??= ex; }
        try { MergeInvalidation(in invalidation); }
        catch (Exception ex) { failure ??= ex; }
        // Blocked releases bypass diagnostics, including the three-finger hold timer.
        if (RaviaDiagnosticsRegistry.IsSupported && _diagnosticsSession is { } session)
        {
            try { session.OnPointerCancel(); }
            catch (Exception ex) { failure ??= ex; }
            try { session.InterceptTouchEvent(new TouchInputEvent(TouchEventKind.Cancel, 0, 0, 0, 0), this); }
            catch (Exception ex) { failure ??= ex; }
        }
        try { _activeTouchRecognizer?.Reset(); }
        catch (Exception ex) { failure ??= ex; }
        try { ResetCursorToDefault(); }
        catch (Exception ex) { failure ??= ex; }
        try { (NativeOverlaySink as ISurfaceFailureSink)?.SetSurfaceHidden(true); }
        catch (Exception ex) { failure ??= ex; }
        try { _scene.HideNativeHosts(); }
        catch (Exception ex) { failure ??= ex; }
        try { BumpAccessibilityVersion(); }
        catch (Exception ex) { failure ??= ex; }
        try { IsolationChanged?.Invoke(); }
        catch (Exception ex) { failure ??= ex; }
        try { SyncCanHandleBack(force: true); }
        catch (Exception ex) { failure ??= ex; }
        try { _a11yNotify?.Invoke(AccessibilityNotificationKind.LayoutChanged); }
        catch (Exception ex) { failure ??= ex; }
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private void ExitInputIsolation()
    {
        IsolationChanged?.Invoke();
        SyncCanHandleBack(force: true);
    }

    internal void ResetHeldInput()
    {
        bool release = _draining && !_isolated;
        _contacts.Clear();
        _keys.Clear();
        _buttons = 0;
        _heldModifiers = KeyModifiers.None;
        _draining = false;
        bool refreshBack = _blockedBack;
        _predictiveStarted = _blockedBack = false;
        if (refreshBack) SyncCanHandleBack(force: true);
        if (release) ReleaseInput();
    }

    private void ReleaseInput()
    {
        (NativeOverlaySink as ISurfaceFailureSink)?.SetSurfaceHidden(false);
        if (_surfaceAttached) _afterRenderSync?.Invoke();
    }

    private bool ConsumeHeld(bool fresh)
    {
        if (!InputBlocked) return false;
        bool wasDraining = _draining;
        _draining = HasHeldInput;
        if (fresh) RequestSurfaceProbe();
        if (wasDraining && !InputBlocked) ReleaseInput();
        return true;
    }

    // AppKit sends a combined flags snapshot, including on staggered releases.
    internal bool FilterModifiers(KeyModifiers modifiers)
    {
        _heldModifiers = modifiers;
        return ConsumeHeld(false);
    }

    internal bool FilterHardwareKey(long identity, bool down, bool repeat)
    {
        bool fresh = _keys.Update(identity, down);
        return ConsumeHeld(fresh && !repeat);
    }

    // Android ACTION_CANCEL terminates the entire gesture. UIKit cancels individual IDs.
    internal void CancelAllTouches()
    {
        _contacts.Clear();
        ConsumeHeld(false);
    }

    internal bool FilterTouch(in TouchInputEvent e)
    {
        bool fresh = false;
        if (e.Kind is TouchEventKind.Down or TouchEventKind.Up or TouchEventKind.Cancel)
            fresh = _contacts.Update(e.PointerId, e.Kind == TouchEventKind.Down);
        return ConsumeHeld(fresh);
    }

    internal bool FilterPointer(PointerEventKind kind, PointerButton button)
    {
        int mask = 1 << (int)button;
        bool fresh = kind == PointerEventKind.Down && (_buttons & mask) == 0;
        if (kind == PointerEventKind.Down) _buttons |= mask;
        else if (kind == PointerEventKind.Up) _buttons &= ~mask;
        return ConsumeHeld(fresh);
    }
}

// UIKit may deliver system buttons and keyboard events in either order in one set.
internal struct HardwarePressBatch
{
    internal bool Consumed { get; private set; }
    internal bool HasSystemPress { get; private set; }

    internal void Observe(FrameLoopController loop, long? key, bool down, bool repeat)
    {
        if (key is long id) Consumed |= loop.FilterHardwareKey(id, down, repeat);
        else HasSystemPress = true;
    }
}
