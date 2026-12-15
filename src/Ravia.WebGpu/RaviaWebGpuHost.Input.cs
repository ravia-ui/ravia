namespace Ravia.WebGpu;

public sealed partial class RaviaWebGpuHost
{
    /// <summary>Routes a primary pointer press at logical coordinates through <see cref="InteractionController"/> (0 B GC).</summary>
    public bool DispatchPointerDown(
        float logicalX,
        float logicalY,
        KeyModifiers modifiers = KeyModifiers.None,
        byte clickCount = 1)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot || _arena.NodeCount == 0)
        {
            return false;
        }

        bool handled = _interaction.HandlePointerDown(_arena, _componentHost, logicalX, logicalY, modifiers, clickCount);
        SyncCursorAt(logicalX, logicalY);
        SyncImeOverlay();
        SyncGestureTimerSchedule();
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Updates hover, pointer capture, drag, and CSS cursor at (<paramref name="logicalX"/>, <paramref name="logicalY"/>) (0 B GC).</summary>
    public bool DispatchPointerMove(float logicalX, float logicalY) =>
        DispatchPointerMove(logicalX, logicalY, KeyModifiers.None);

    /// <summary>Updates hover, pointer capture, drag, and CSS cursor with <paramref name="modifiers"/> (0 B GC).</summary>
    public bool DispatchPointerMove(float logicalX, float logicalY, KeyModifiers modifiers)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot || _arena.NodeCount == 0)
        {
            return false;
        }

        bool wasDragging = _componentHost.DragSession.IsDragging;
        bool handled = _interaction.HandlePointerMove(_arena, _componentHost, logicalX, logicalY, modifiers);
        if (wasDragging || _componentHost.DragSession.IsDragging)
        {
            _dragOverlayDirty = true;
        }
        SyncCursorAt(logicalX, logicalY);
        SyncGestureTimerSchedule();
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Routes a primary pointer release at logical coordinates through <see cref="InteractionController"/> (0 B GC).</summary>
    public bool DispatchPointerUp(float logicalX, float logicalY, KeyModifiers modifiers = KeyModifiers.None)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot || _arena.NodeCount == 0)
        {
            return false;
        }

        bool wasDragging = _componentHost.DragSession.IsDragging;
        bool handled = _interaction.HandlePointerUp(_arena, _componentHost, logicalX, logicalY, modifiers);
        if (wasDragging || _componentHost.DragSession.IsDragging)
        {
            _dragOverlayDirty = true;
        }
        SyncCursorAt(logicalX, logicalY);
        SyncImeOverlay();
        SyncGestureTimerSchedule();
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Cancels active pointer capture, thumb drag, and pending gestures (0 B GC).</summary>
    public bool DispatchPointerCancel(KeyModifiers modifiers = KeyModifiers.None)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot)
        {
            return false;
        }

        bool wasDragging = _componentHost.DragSession.IsDragging;
        bool handled = _interaction.HandlePointerCancel(_componentHost, modifiers);
        if (wasDragging || _componentHost.DragSession.IsDragging)
        {
            _dragOverlayDirty = true;
        }
        SetCursorIfChanged(CursorStyle.Default);
        SyncImeOverlay();
        SyncGestureTimerSchedule();
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Clears hover state and resets cursor when the pointer leaves the WebGPU canvas (0 B GC).</summary>
    public bool DispatchPointerLeave(KeyModifiers modifiers = KeyModifiers.None)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot)
        {
            return false;
        }

        bool handled = _interaction.HandlePointerLeave(_componentHost, modifiers);
        SetCursorIfChanged(CursorStyle.Default);
        SyncGestureTimerSchedule();
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>
    /// Dispatches a synthetic primary click (<c>PointerDown</c> + <c>PointerUp</c>) at logical coordinates
    /// with 0 B GC. Returns <c>true</c> strictly when an outside-click overlay was dismissed or a clickable
    /// target handled the click (returning <c>false</c> on empty-background blur or non-clickable hit).
    /// </summary>
    public bool DispatchPointerClick(float logicalX, float logicalY)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot || _arena.NodeCount == 0)
        {
            return false;
        }

        bool wouldDismissOverlay = _arena.HasOverlays &&
            HitTester.TryFindTopmostOverlay(
                _arena,
                StyleFlags.OverlayPortal | StyleFlags.OverlayDismissOnOutsideClick,
                out HitTestMatch dismissOverlay) &&
            !HitTester.IsPointInsideOverlayOrAnchor(_arena, dismissOverlay.NodeIndex, logicalX, logicalY);

        HitTestMatch clickTarget = HitTester.HitTest(_arena, logicalX, logicalY, InteractionFlags.Clickable);
        bool hasClickableTarget = clickTarget.Found && clickTarget.EventSlotId != 0;

        bool downHandled = _interaction.HandlePointerDown(_arena, _componentHost, logicalX, logicalY);
        if (wouldDismissOverlay && downHandled)
        {
            SyncCursorAt(logicalX, logicalY);
            SyncImeOverlay();
            SyncGestureTimerSchedule();
            if (NeedsFrame)
            {
                NotifyWakeup();
            }

            return true;
        }

        bool upHandled = _interaction.HandlePointerUp(_arena, _componentHost, logicalX, logicalY);
        SyncCursorAt(logicalX, logicalY);
        SyncImeOverlay();
        SyncGestureTimerSchedule();
        if (NeedsFrame)
        {
            NotifyWakeup();
        }

        return hasClickableTarget && (downHandled || upHandled);
    }

    /// <summary>Routes a secondary pointer press (right-click / <c>Control+Click</c>) for <c>&lt;ContextMenu&gt;</c> or secondary pan (0 B GC).</summary>
    public bool DispatchSecondaryPointerDown(float logicalX, float logicalY, KeyModifiers modifiers = KeyModifiers.None)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot || _arena.NodeCount == 0)
        {
            return false;
        }

        bool handled = _interaction.HandleSecondaryPointerDown(_arena, _componentHost, logicalX, logicalY, modifiers);
        SyncCursorAt(logicalX, logicalY);
        SyncImeOverlay();
        SyncGestureTimerSchedule();
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Routes a secondary pointer release (0 B GC).</summary>
    public bool DispatchSecondaryPointerUp(float logicalX, float logicalY, KeyModifiers modifiers = KeyModifiers.None)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot || _arena.NodeCount == 0)
        {
            return false;
        }

        bool handled = _interaction.HandleSecondaryPointerUp(_arena, _componentHost, logicalX, logicalY, modifiers);
        SyncCursorAt(logicalX, logicalY);
        SyncGestureTimerSchedule();
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Routes wheel/trackpad scroll deltas through nested <c>&lt;ScrollView&gt;</c> chaining and physics (0 B GC).</summary>
    public bool DispatchWheel(
        float logicalX,
        float logicalY,
        float deltaX,
        float deltaY,
        KeyModifiers modifiers = KeyModifiers.None,
        ScrollPhase phase = ScrollPhase.None,
        bool precise = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot || _arena.NodeCount == 0)
        {
            return false;
        }

        bool handled = _interaction.HandleScroll(_arena, _componentHost, logicalX, logicalY, deltaX, deltaY, modifiers, phase, precise);
        SyncImeOverlay();
        SyncGestureTimerSchedule();
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Injects touch fling velocity into the enclosing <c>&lt;ScrollView&gt;</c> (0 B GC).</summary>
    public bool DispatchTouchFling(float logicalX, float logicalY, float velocityX, float velocityY)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot || _arena.NodeCount == 0)
        {
            return false;
        }

        bool handled = _interaction.HandleTouchFling(_arena, _componentHost, logicalX, logicalY, velocityX, velocityY);
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Stops active scroll fling momentum when a finger touches down on a scrolling <c>&lt;ScrollView&gt;</c> (0 B GC).</summary>
    public bool DispatchTouchDownStopScrollMomentum(float logicalX, float logicalY)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot || _arena.NodeCount == 0)
        {
            return false;
        }

        bool handled = _interaction.HandleTouchDownStopScrollMomentum(_arena, _componentHost, logicalX, logicalY);
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Routes a 2-finger pinch/scale/rotation or Ctrl+Wheel zoom gesture (0 B GC).</summary>
    public bool DispatchPinch(
        GesturePhase phase,
        float focalX,
        float focalY,
        float scale,
        float rotationRadians,
        float deltaX,
        float deltaY,
        KeyModifiers modifiers = KeyModifiers.None)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot || _arena.NodeCount == 0)
        {
            return false;
        }

        bool handled = _interaction.HandlePinch(_arena, _componentHost, phase, focalX, focalY, scale, rotationRadians, deltaX, deltaY, modifiers);
        SyncGestureTimerSchedule();
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>
    /// Routes a key-down event matching <c>ComponentScene.OnKeyDown</c> precedence:
    /// trapped <c>&lt;FocusScope&gt;</c> Tab -> <see cref="InteractionController.HandleKeyDown(FrameArena, ComponentHost, KeyCode, KeyModifiers, bool)"/>
    /// -> 2D directional focus when no text input is focused (0 B GC).
    /// </summary>
    public bool DispatchKeyDown(KeyCode key, KeyModifiers modifiers = KeyModifiers.None, bool isRepeat = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot || _arena.NodeCount == 0)
        {
            return false;
        }

        bool wasDragging = _componentHost.DragSession.IsDragging;
        bool handled = false;
        if (key == KeyCode.Tab &&
            (modifiers & ~KeyModifiers.Shift) == KeyModifiers.None &&
            _interaction.TryHandleTrappedScopeTab(_arena, _componentHost, modifiers))
        {
            handled = true;
        }
        else if (_interaction.HandleKeyDown(_arena, _componentHost, key, modifiers, isRepeat))
        {
            handled = true;
        }

        if (wasDragging || _componentHost.DragSession.IsDragging)
        {
            _dragOverlayDirty = true;
        }

        if (!handled && !_interaction.IsTextInputFocused(_componentHost) &&
                 modifiers == KeyModifiers.None &&
                 _interaction.TryHandleDirectionalFocus(_arena, _componentHost, key))
        {
            handled = true;
        }

        SyncImeOverlay();
        SyncGestureTimerSchedule();
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Routes a key-up event through <see cref="InteractionController"/> (0 B GC).</summary>
    public bool DispatchKeyUp(KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot || _arena.NodeCount == 0)
        {
            return false;
        }

        bool handled = _interaction.HandleKeyUp(_arena, _componentHost, key, modifiers);
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Updates held modifier keys and notifies registered <see cref="IModifierObserver"/>s (0 B GC).</summary>
    public bool DispatchModifiersChanged(KeyModifiers modifiers)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot)
        {
            return false;
        }

        bool handled = _interaction.HandleModifiersChanged(_componentHost, modifiers);
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>
    /// Routes non-composing UTF-8 character input into the focused <c>&lt;TextInput&gt;</c> or <c>&lt;TextArea&gt;</c>
    /// (including <c>IsPassword="true"</c> fields, 0 B GC).
    /// </summary>
    public bool DispatchTextInput(ReadOnlySpan<byte> utf8)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot || utf8.IsEmpty)
        {
            return false;
        }

        bool handled = _interaction.HandleTextInput(_arena, _componentHost, utf8);
        SyncImeOverlay();
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Resigns window focus, clearing pointer capture/hover/focus and hiding the browser IME proxy (0 B GC).</summary>
    public bool DispatchWindowBlur()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot)
        {
            return false;
        }

        bool handled = _interaction.HandleWindowResignKey(_componentHost);
        SetCursorIfChanged(CursorStyle.Default);
        SyncImeOverlay();
        SyncGestureTimerSchedule();
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Advances demand-driven gesture timers (<c>OnLongPress</c>, long-press drag, etc.) by <paramref name="deltaTimeSeconds"/> (0 B GC).</summary>
    public bool TickGestureTimers(float deltaTimeSeconds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot || _arena.NodeCount == 0)
        {
            return false;
        }

        bool handled = _interaction.TickGestureTimers(_arena, _componentHost, deltaTimeSeconds);
        // One-shot backend timer just fired; clear cached delay when a follow-up timer is due so an equal delay re-arms cleanly.
        if (_interaction.NextGestureTimerDelaySeconds >= 0f)
        {
            _lastScheduledGestureDelay = -1f;
        }

        SyncGestureTimerSchedule();
        if (handled || NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Resolves the effective <see cref="CursorStyle"/> at logical coordinates via <see cref="HitTester.ResolveCursorAt"/> (0 B GC).</summary>
    public CursorStyle ResolveCursor(float logicalX, float logicalY)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot || _arena.NodeCount == 0)
        {
            return CursorStyle.Default;
        }

        return HitTester.ResolveCursorAt(_arena, _componentHost, logicalX, logicalY);
    }

    /// <summary>Finds the topmost interactive node matching <paramref name="requiredFlag"/> at logical coordinates (0 B GC).</summary>
    public bool TryHitTest(
        float logicalX,
        float logicalY,
        InteractionFlags requiredFlag,
        out uint componentId,
        out uint stableKey,
        out ushort eventSlotId,
        out uint nodeIndex)
    {
        if (!_hasMountedRoot || _arena.NodeCount == 0)
        {
            componentId = 0u;
            stableKey = 0u;
            eventSlotId = 0;
            nodeIndex = ElementNode.NoneIndex;
            return false;
        }

        HitTestMatch match = HitTester.HitTest(_arena, logicalX, logicalY, requiredFlag);
        if (!match.Found || (requiredFlag != InteractionFlags.Hoverable && match.EventSlotId == 0))
        {
            componentId = 0u;
            stableKey = 0u;
            eventSlotId = 0;
            nodeIndex = ElementNode.NoneIndex;
            return false;
        }

        componentId = match.ComponentId;
        stableKey = match.StableKey;
        eventSlotId = match.EventSlotId;
        nodeIndex = match.NodeIndex;
        return true;
    }

    private void SyncCursorAt(float logicalX, float logicalY)
    {
        CursorStyle next = ResolveCursor(logicalX, logicalY);
        SetCursorIfChanged(next);
    }

    private void SetCursorIfChanged(CursorStyle next)
    {
        if (next != _lastCursor)
        {
            _lastCursor = next;
            _backend.SetCursor(next);
        }
    }

    private void SyncGestureTimerSchedule()
    {
        float delay = (_isHidden || _isDeviceLost) ? -1f : _interaction.NextGestureTimerDelaySeconds;
        bool wasActive = _lastScheduledGestureDelay >= 0f;
        bool isActive = delay >= 0f;
        if (!wasActive && !isActive)
        {
            return;
        }

        if (wasActive != isActive || MathF.Abs(delay - _lastScheduledGestureDelay) > 0.005f)
        {
            _lastScheduledGestureDelay = isActive ? delay : -1f;
            _backend.ScheduleGestureTimer(_lastScheduledGestureDelay);
        }
    }
}
