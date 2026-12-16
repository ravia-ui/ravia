using System.Diagnostics;

namespace Ravia;

public sealed partial class InteractionController
{
    private const float GestureSlopPx = 8f;
    private const float DoubleTapMaxDelaySeconds = 0.35f;
    private const float DoubleTapMaxDistancePx = 16f;
    private const float DefaultLongPressDurationSeconds = 0.50f;

    private float _longPressDurationSeconds = DefaultLongPressDurationSeconds;
    private double _gestureClockSeconds;
    private long _lastMonotonicTicks = Stopwatch.GetTimestamp();
    private bool _useManualGestureClock;
    private ComponentHost? _attachedHost;

    // Active Pinch state (highest precedence).
    private bool _pinchActive;
    private GestureTargetTable.Entry _pinchTarget;

    // Pending / Active 2D Pan state.
    private bool _panPending;
    private bool _panActive;
    private bool _panIsEager;
    private GestureTargetTable.Entry _panTarget;
    private float _panStartX;
    private float _panStartY;
    private float _panLastX;
    private float _panLastY;
    private double _panLastTimeSeconds;
    private float _panVelX;
    private float _panVelY;

    // Pending <Draggable> state.
    private bool _dragPending;
    private bool _dragPendingLongPress;
    private GestureTargetTable.Entry _dragTarget;
    private float _dragStartX;
    private float _dragStartY;

    // Demand-driven LongPress timer state (0% idle CPU when unarmed).
    private bool _longPressArmed;
    private bool _longPressFired;
    private double _longPressFireAtSeconds;
    private float _longPressStartX;
    private float _longPressStartY;
    private KeyModifiers _longPressModifiers;
    private GestureTargetTable.Entry _longPressTarget;

    // DoubleTap recognition state.
    private byte _pendingClickCount;
    private bool _doubleTapCandidate;
    private float _doubleTapStartX;
    private float _doubleTapStartY;
    private GestureTargetTable.Entry _doubleTapTarget;
    private uint _lastTapComponentId;
    private uint _lastTapStableKey;
    private float _lastTapX;
    private float _lastTapY;
    private double _lastTapTimeSeconds = -10.0;

    /// <summary>Configurable sustained-hold threshold (in seconds) for <c>OnLongPress</c> and <see cref="DragTrigger.LongPress"/>.</summary>
    public float LongPressDurationSeconds
    {
        get => _longPressDurationSeconds;
        set => _longPressDurationSeconds = float.IsFinite(value) && value > 0.01f ? value : DefaultLongPressDurationSeconds;
    }

    /// <summary>True when a pending 2D pan gesture has <c>GestureEager</c> enabled and should win over enclosing <c>&lt;ScrollView&gt;</c>s.</summary>
    public bool HasPendingEagerPan => _panPending && _panIsEager;

    /// <summary>True while a 2D pan gesture is actively tracking pointer/touch movement.</summary>
    public bool HasActivePan => _panActive;

    /// <summary>True while a <c>&lt;Draggable&gt;</c> source is armed and awaiting drag slop or long-press activation.</summary>
    public bool HasPendingDrag => _dragPending;

    /// <summary>True while a 2-finger pinch/scale/rotate gesture is active.</summary>
    public bool HasActivePinch => _pinchActive;

    /// <summary>
    /// When <c>true</c>, gesture clocks advance strictly via explicit <see cref="TickGestureTimers"/>
    /// calls (deterministic virtual-clock testing); when <c>false</c> (live hosts), clocks sync to
    /// monotonic <see cref="Stopwatch"/> timestamps on input events so idle double-tap windows and
    /// pan velocities remain accurate at <c>0.0%</c> idle CPU.
    /// </summary>
    public bool UseManualGestureClock
    {
        get => _useManualGestureClock;
        set
        {
            _useManualGestureClock = value;
            if (!value)
            {
                _lastMonotonicTicks = Stopwatch.GetTimestamp();
            }
        }
    }

    /// <summary>
    /// Attaches <paramref name="host"/> so <see cref="NextGestureTimerDelaySeconds"/> automatically
    /// includes visible animated image frame deadlines (<c>0.0%</c> idle CPU when none are playing).
    /// </summary>
    public void AttachHost(ComponentHost? host) => _attachedHost = host;

    /// <summary>
    /// Remaining seconds until the next demand-driven gesture timer (<c>OnLongPress</c> / long-press drag)
    /// or visible animated image frame deadline fires, or <c>-1</c> when idle (<c>0.0%</c> idle CPU).
    /// </summary>
    public float NextGestureTimerDelaySeconds
    {
        get
        {
            ImageCacheManager? images = _attachedHost?.Images;
            bool hasAnimated = images is { HasAnyAnimatedImages: true };
            if (!_longPressArmed && !hasAnimated && _holdAt == 0)
            {
                return -1f;
            }

            SyncLiveGestureClock();
            float delay = _longPressArmed
                ? MathF.Max(0f, (float)(_longPressFireAtSeconds - _gestureClockSeconds))
                : -1f;

            if (_holdAt > 0) delay = Math.Min(delay < 0 ? float.MaxValue : delay, (float)Math.Max(0, _holdAt - _gestureClockSeconds));
            if (hasAnimated && images is not null)
            {
                float animDelay = images.GetNextAnimatedDelaySeconds(_gestureClockSeconds);
                if (animDelay >= 0f && (delay < 0f || animDelay < delay))
                {
                    delay = animDelay;
                }
            }

            return delay;
        }
    }

    private void SyncLiveGestureClock()
    {
        if (_useManualGestureClock)
        {
            return;
        }

        long nowTicks = Stopwatch.GetTimestamp();
        double elapsed = Stopwatch.GetElapsedTime(_lastMonotonicTicks, nowTicks).TotalSeconds;
        _lastMonotonicTicks = nowTicks;
        if (elapsed > 0.0 && double.IsFinite(elapsed))
        {
            _gestureClockSeconds += elapsed;
        }
    }

    /// <summary>
    /// Routes a 2-finger touch or trackpad pinch/scale/rotation gesture (highest disambiguator precedence; 0 B GC).
    /// </summary>
    public bool HandlePinch(
        FrameArena arena,
        ComponentHost host,
        GesturePhase phase,
        float focalX,
        float focalY,
        float scale,
        float rotationRadians,
        float deltaX,
        float deltaY,
        KeyModifiers modifiers = KeyModifiers.None)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);

        if (phase == GesturePhase.None)
        {
            return false;
        }

        float safeScale = float.IsFinite(scale) && scale > 0f ? scale : 1f;
        float safeRot = float.IsFinite(rotationRadians) ? rotationRadians : 0f;
        float safeDx = float.IsFinite(deltaX) ? deltaX : 0f;
        float safeDy = float.IsFinite(deltaY) ? deltaY : 0f;

        if (phase == GesturePhase.Began || (!_pinchActive && phase == GesturePhase.Changed))
        {
            if (!TryFindGestureTargetAt(arena, host, focalX, focalY, GestureCapabilities.Pinch, out GestureTargetTable.Entry target))
            {
                _pinchActive = false;
                _pinchTarget = default;
                return false;
            }

            CancelCompetingGesturesForPinch(arena, host, modifiers);

            _pinchActive = true;
            _pinchTarget = target;
            if (target.EventSlotId != ElementNode.NoEventSlot)
            {
                _ = host.DispatchEvent(
                    new ComponentId(target.ComponentId),
                    target.EventSlotId,
                    new UiEvent(
                        UiEventKind.PinchStart,
                        pointerX: focalX,
                        pointerY: focalY,
                        modifiers: (byte)modifiers,
                        nodeIndex: target.NodeIndex,
                        stableKey: target.StableKey,
                        scale: safeScale,
                        rotationRadians: safeRot,
                        deltaX: safeDx,
                        deltaY: safeDy));
            }

            if (phase == GesturePhase.Changed && target.EventSlotId != ElementNode.NoEventSlot)
            {
                _ = host.DispatchEvent(
                    new ComponentId(target.ComponentId),
                    target.EventSlotId,
                    new UiEvent(
                        UiEventKind.PinchUpdate,
                        pointerX: focalX,
                        pointerY: focalY,
                        modifiers: (byte)modifiers,
                        nodeIndex: target.NodeIndex,
                        stableKey: target.StableKey,
                        scale: safeScale,
                        rotationRadians: safeRot,
                        deltaX: safeDx,
                        deltaY: safeDy));
            }

            return true;
        }

        if (!_pinchActive)
        {
            return false;
        }

        GestureTargetTable.Entry active = _pinchTarget;
        if (phase == GesturePhase.Changed)
        {
            if (active.EventSlotId != ElementNode.NoEventSlot)
            {
                _ = host.DispatchEvent(
                    new ComponentId(active.ComponentId),
                    active.EventSlotId,
                    new UiEvent(
                        UiEventKind.PinchUpdate,
                        pointerX: focalX,
                        pointerY: focalY,
                        modifiers: (byte)modifiers,
                        nodeIndex: active.NodeIndex,
                        stableKey: active.StableKey,
                        scale: safeScale,
                        rotationRadians: safeRot,
                        deltaX: safeDx,
                        deltaY: safeDy));
            }

            return true;
        }

        // Ended or Cancelled.
        _pinchActive = false;
        _pinchTarget = default;
        if (active.EventSlotId != ElementNode.NoEventSlot)
        {
            _ = host.DispatchEvent(
                new ComponentId(active.ComponentId),
                active.EventSlotId,
                new UiEvent(
                    UiEventKind.PinchEnd,
                    pointerX: focalX,
                    pointerY: focalY,
                    modifiers: (byte)modifiers,
                    nodeIndex: active.NodeIndex,
                    stableKey: active.StableKey,
                    scale: safeScale,
                    rotationRadians: safeRot,
                    deltaX: safeDx,
                    deltaY: safeDy,
                    isRepeat: phase == GesturePhase.Cancelled));
        }

        return true;
    }

    /// <summary>
    /// Advances demand-driven gesture timers (<c>OnLongPress</c>, <see cref="DragTrigger.LongPress"/>)
    /// and internal gesture clocks by <paramref name="deltaTimeSeconds"/> (0 B GC).
    /// </summary>
    public bool TickGestureTimers(FrameArena arena, ComponentHost host, float deltaTimeSeconds)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);
        _attachedHost = host;

        if (_useManualGestureClock)
        {
            if (!float.IsFinite(deltaTimeSeconds) || deltaTimeSeconds <= 0f)
            {
                return false;
            }

            _gestureClockSeconds += deltaTimeSeconds;
        }
        else
        {
            SyncLiveGestureClock();
        }

        bool animAdvanced = host.Images is { HasAnyAnimatedImages: true } imgs &&
                            imgs.TickAnimatedImages(host, _gestureClockSeconds);

        if (_holdAt > 0 && _gestureClockSeconds >= _holdAt)
        {
            _holdAt = 0;
            if (ValidateHeldView(arena) && _pressView is { } view && FindView(arena, host, _lastViewX, _lastViewY) == view)
            {
                ViewInput hold = new() { Action = ViewAction.Hold, Touch = true };
                animAdvanced |= Send(view, arena, host, _lastViewX, _lastViewY, ref hold);
                if (hold.Aborted) Forget(view);
                else if (_pressView == view) _viewClaimed |= hold.Claim;
            }
        }
        if (!_longPressArmed)
        {
            return animAdvanced;
        }

        if (_gestureClockSeconds + 1e-6 < _longPressFireAtSeconds)
        {
            return animAdvanced;
        }

        _longPressArmed = false;
        _longPressFired = true;

        bool startedDrag = false;
        if (_dragPending && _dragPendingLongPress)
        {
            GestureTargetTable.Entry dragSrc = _dragTarget;
            _dragPending = false;
            _dragPendingLongPress = false;
            _panPending = false;
            _ = CancelPointerPressAndCapture(host, _longPressModifiers);
            _ = CancelEdgePan(host);
            _ = CancelHorizontalPan(host);
            startedDrag = host.DragSession.BeginDrag(
                arena,
                host,
                in dragSrc,
                _longPressStartX,
                _longPressStartY,
                _longPressStartX,
                _longPressStartY,
                _longPressModifiers);
        }

        bool firedLongPress = false;
        if (_longPressTarget.ComponentId != 0 && _longPressTarget.EventSlotId != ElementNode.NoEventSlot)
        {
            GestureTargetTable.Entry lp = _longPressTarget;
            _panPending = false;
            _ = CancelPointerPressAndCapture(host, _longPressModifiers);
            _ = host.DispatchEvent(
                new ComponentId(lp.ComponentId),
                lp.EventSlotId,
                new UiEvent(
                    UiEventKind.LongPress,
                    pointerX: _longPressStartX,
                    pointerY: _longPressStartY,
                    modifiers: (byte)_longPressModifiers,
                    nodeIndex: lp.NodeIndex,
                    stableKey: lp.StableKey));
            firedLongPress = true;
        }

        return startedDrag || firedLongPress || animAdvanced;
    }

    private void ArmM5b1GesturesOnPointerDown(
        FrameArena arena,
        ComponentHost host,
        float x,
        float y,
        KeyModifiers modifiers,
        byte clickCount)
    {
        SyncLiveGestureClock();
        _panPending = false;
        _panActive = false;
        _panIsEager = false;
        _panTarget = default;
        _dragPending = false;
        _dragPendingLongPress = false;
        _dragTarget = default;
        _longPressArmed = false;
        _longPressFired = false;
        _longPressTarget = default;
        _doubleTapCandidate = false;
        _doubleTapTarget = default;
        _pendingClickCount = clickCount;

        if (host.GestureTargets.Count == 0)
        {
            return;
        }

        Span<uint> chain = stackalloc uint[32];
        int count = HitTester.HitTestNodeChain(arena, x, y, chain);
        if (count == 0)
        {
            return;
        }

        bool foundPan = false;
        bool foundDrag = false;
        bool foundLongPress = false;
        bool foundDoubleTap = false;

        for (int i = 0; i < count; i++)
        {
            uint nodeIdx = chain[i];
            if (!host.GestureTargets.TryFindByNode(nodeIdx, (GestureCapabilities)0xFFFF, out GestureTargetTable.Entry entry) ||
                host.IsComponentInteractionSuppressed(new ComponentId(entry.ComponentId)))
            {
                continue;
            }

            if (!foundPan && (entry.Capabilities & GestureCapabilities.Pan) != 0)
            {
                foundPan = true;
                _panPending = true;
                _panIsEager = (entry.Capabilities & GestureCapabilities.PanEager) != 0;
                _panTarget = entry;
                _panStartX = x;
                _panStartY = y;
                _panLastX = x;
                _panLastY = y;
                _panLastTimeSeconds = _gestureClockSeconds;
                _panVelX = 0f;
                _panVelY = 0f;
            }

            if (!foundDrag && (entry.Capabilities & GestureCapabilities.Draggable) != 0)
            {
                foundDrag = true;
                _dragPending = true;
                _dragPendingLongPress = (entry.Capabilities & GestureCapabilities.DraggableLongPress) != 0;
                _dragTarget = entry;
                _dragStartX = x;
                _dragStartY = y;
            }

            if (!foundLongPress && (entry.Capabilities & GestureCapabilities.LongPress) != 0)
            {
                foundLongPress = true;
                _longPressTarget = entry;
            }

            if (!foundDoubleTap && (entry.Capabilities & GestureCapabilities.DoubleTap) != 0)
            {
                foundDoubleTap = true;
                _doubleTapCandidate = true;
                _doubleTapStartX = x;
                _doubleTapStartY = y;
                _doubleTapTarget = entry;
            }
        }

        if (foundLongPress || (_dragPending && _dragPendingLongPress))
        {
            _longPressArmed = true;
            _longPressFireAtSeconds = _gestureClockSeconds + _longPressDurationSeconds;
            _longPressStartX = x;
            _longPressStartY = y;
            _longPressModifiers = modifiers;
        }
    }

    private bool TryProcessM5b1PriorityMove(
        FrameArena arena,
        ComponentHost host,
        float x,
        float y,
        KeyModifiers modifiers)
    {
        if (host.DragSession.IsDragging)
        {
            host.DragSession.UpdateDrag(arena, host, x, y, modifiers);
            return true;
        }

        if (_longPressArmed)
        {
            float dx = x - _longPressStartX;
            float dy = y - _longPressStartY;
            if ((dx * dx) + (dy * dy) > GestureSlopPx * GestureSlopPx)
            {
                _longPressArmed = false;
            }
        }

        if (_doubleTapCandidate)
        {
            float dx = x - _doubleTapStartX;
            float dy = y - _doubleTapStartY;
            if ((dx * dx) + (dy * dy) > GestureSlopPx * GestureSlopPx)
            {
                _doubleTapCandidate = false;
            }
        }

        if (_panActive)
        {
            SyncLiveGestureClock();
            float dx = x - _panLastX;
            float dy = y - _panLastY;
            double now = _gestureClockSeconds;
            float dt = (float)Math.Max(0.008, now - _panLastTimeSeconds);
            _panVelX = (_panVelX * 0.4f) + ((dx / dt) * 0.6f);
            _panVelY = (_panVelY * 0.4f) + ((dy / dt) * 0.6f);
            _panLastX = x;
            _panLastY = y;
            _panLastTimeSeconds = now;

            if (_panTarget.EventSlotId != ElementNode.NoEventSlot)
            {
                _ = host.DispatchEvent(
                    new ComponentId(_panTarget.ComponentId),
                    _panTarget.EventSlotId,
                    new UiEvent(
                        UiEventKind.PanUpdate,
                        pointerX: x,
                        pointerY: y,
                        modifiers: (byte)modifiers,
                        nodeIndex: _panTarget.NodeIndex,
                        stableKey: _panTarget.StableKey,
                        deltaX: dx,
                        deltaY: dy,
                        velocityX: _panVelX,
                        velocityY: _panVelY));
            }

            return true;
        }

        return false;
    }

    private bool TryProcessM5b1EagerOrDragMove(
        FrameArena arena,
        ComponentHost host,
        float x,
        float y,
        KeyModifiers modifiers)
    {
        // Eager pan wins before horizontal pan / scroll view, after edge pan.
        if (_panPending && _panIsEager && !HasActiveEdgePan)
        {
            float dx = x - _panStartX;
            float dy = y - _panStartY;
            if ((dx * dx) + (dy * dy) > GestureSlopPx * GestureSlopPx)
            {
                ActivatePan(host, x, y, dx, dy, modifiers);
                return true;
            }
        }

        if (_dragPending && !_dragPendingLongPress)
        {
            float dx = x - _dragStartX;
            float dy = y - _dragStartY;
            if ((dx * dx) + (dy * dy) > GestureSlopPx * GestureSlopPx)
            {
                GestureTargetTable.Entry dragSrc = _dragTarget;
                _dragPending = false;
                _panPending = false;
                _longPressArmed = false;
                _ = CancelPointerPressAndCapture(host, modifiers);
                _ = CancelEdgePan(host);
                _ = CancelHorizontalPan(host);
                if (host.DragSession.BeginDrag(arena, host, in dragSrc, _dragStartX, _dragStartY, x, y, modifiers))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool TryProcessM5b1DeferredPanMove(
        ComponentHost host,
        float x,
        float y,
        KeyModifiers modifiers)
    {
        if (_panPending && !_panIsEager && !HasActiveEdgePan && !HasActiveHorizontalPan)
        {
            float dx = x - _panStartX;
            float dy = y - _panStartY;
            if ((dx * dx) + (dy * dy) > GestureSlopPx * GestureSlopPx)
            {
                ActivatePan(host, x, y, dx, dy, modifiers);
                return true;
            }
        }

        return false;
    }

    private void DisarmPendingM5b1Gestures()
    {
        _panPending = false;
        _dragPending = false;
        _dragPendingLongPress = false;
        _longPressArmed = false;
        _doubleTapCandidate = false;
    }

    private void ActivatePan(ComponentHost host, float x, float y, float dx, float dy, KeyModifiers modifiers)
    {
        _panActive = true;
        _panPending = false;
        _dragPending = false;
        _longPressArmed = false;
        _panLastX = x;
        _panLastY = y;
        _panLastTimeSeconds = _gestureClockSeconds;
        _panVelX = 0f;
        _panVelY = 0f;

        _ = CancelPointerPressAndCapture(host, modifiers, isGestureTakeover: true);
        _ = CancelHorizontalPan(host);

        if (_panTarget.EventSlotId != ElementNode.NoEventSlot)
        {
            _ = host.DispatchEvent(
                new ComponentId(_panTarget.ComponentId),
                _panTarget.EventSlotId,
                new UiEvent(
                    UiEventKind.PanStart,
                    pointerX: _panStartX,
                    pointerY: _panStartY,
                    modifiers: (byte)modifiers,
                    nodeIndex: _panTarget.NodeIndex,
                    stableKey: _panTarget.StableKey));
            _ = host.DispatchEvent(
                new ComponentId(_panTarget.ComponentId),
                _panTarget.EventSlotId,
                new UiEvent(
                    UiEventKind.PanUpdate,
                    pointerX: x,
                    pointerY: y,
                    modifiers: (byte)modifiers,
                    nodeIndex: _panTarget.NodeIndex,
                    stableKey: _panTarget.StableKey,
                    deltaX: dx,
                    deltaY: dy));
        }
    }

    private bool TryCompleteM5b1PointerUp(
        FrameArena arena,
        ComponentHost host,
        float x,
        float y,
        KeyModifiers modifiers,
        out bool suppressClick)
    {
        suppressClick = false;
        _longPressArmed = false;
        _dragPending = false;
        _dragPendingLongPress = false;

        if (host.DragSession.IsDragging)
        {
            _panPending = false;
            _panActive = false;
            _longPressFired = false;
            _doubleTapCandidate = false;
            _ = host.DragSession.CompleteDrag(arena, host, x, y, modifiers, cancelled: false);
            return true;
        }

        if (_panActive)
        {
            GestureTargetTable.Entry activePan = _panTarget;
            float vx = _panVelX;
            float vy = _panVelY;
            _panActive = false;
            _panPending = false;
            _panTarget = default;
            _longPressFired = false;
            _doubleTapCandidate = false;

            if (activePan.EventSlotId != ElementNode.NoEventSlot)
            {
                _ = host.DispatchEvent(
                    new ComponentId(activePan.ComponentId),
                    activePan.EventSlotId,
                    new UiEvent(
                        UiEventKind.PanEnd,
                        pointerX: x,
                        pointerY: y,
                        modifiers: (byte)modifiers,
                        nodeIndex: activePan.NodeIndex,
                        stableKey: activePan.StableKey,
                        velocityX: vx,
                        velocityY: vy));
            }

            return true;
        }

        _panPending = false;
        if (_longPressFired)
        {
            _longPressFired = false;
            _doubleTapCandidate = false;
            suppressClick = true;
            return false;
        }

        if (_doubleTapCandidate)
        {
            SyncLiveGestureClock();
            GestureTargetTable.Entry dtTarget = _doubleTapTarget;
            _doubleTapCandidate = false;
            _doubleTapTarget = default;

            bool sameTarget = TryFindGestureTargetAt(arena, host, x, y, GestureCapabilities.DoubleTap, out GestureTargetTable.Entry upTarget) &&
                upTarget.ComponentId == dtTarget.ComponentId &&
                upTarget.StableKey == dtTarget.StableKey;
            if (sameTarget && IsDoubleTapOnClickableChild(arena, in upTarget, x, y))
            {
                // A tap on a clickable child breaks any pending first tap: background → child → background is not a double tap.
                _lastTapComponentId = 0;
                _lastTapStableKey = 0;
            }
            else if (sameTarget)
            {
                double elapsed = _gestureClockSeconds - _lastTapTimeSeconds;
                float ddx = x - _lastTapX;
                float ddy = y - _lastTapY;
                bool isSecondTap = _pendingClickCount >= 2 ||
                    (_lastTapComponentId == dtTarget.ComponentId &&
                     _lastTapStableKey == dtTarget.StableKey &&
                     elapsed >= 0.0 &&
                     elapsed <= DoubleTapMaxDelaySeconds &&
                     ((ddx * ddx) + (ddy * ddy)) <= DoubleTapMaxDistancePx * DoubleTapMaxDistancePx);

                if (isSecondTap)
                {
                    _lastTapComponentId = 0;
                    _lastTapStableKey = 0;
                    _lastTapTimeSeconds = -10.0;
                    if (upTarget.EventSlotId != ElementNode.NoEventSlot)
                    {
                        _ = host.DispatchEvent(
                            new ComponentId(upTarget.ComponentId),
                            upTarget.EventSlotId,
                            new UiEvent(
                                UiEventKind.DoubleTap,
                                pointerX: x,
                                pointerY: y,
                                modifiers: (byte)modifiers,
                                nodeIndex: upTarget.NodeIndex,
                                stableKey: upTarget.StableKey));
                    }
                }
                else
                {
                    _lastTapComponentId = dtTarget.ComponentId;
                    _lastTapStableKey = dtTarget.StableKey;
                    _lastTapX = x;
                    _lastTapY = y;
                    _lastTapTimeSeconds = _gestureClockSeconds;
                }
            }
        }

        return false;
    }

    private bool CancelM5b1Gestures(FrameArena? arena, ComponentHost host, KeyModifiers modifiers)
    {
        bool hadAny = _panPending || _panActive || _dragPending || _longPressArmed || _pinchActive || host.DragSession.IsDragging;

        _longPressArmed = false;
        _longPressFired = false;
        _dragPending = false;
        _dragPendingLongPress = false;
        _doubleTapCandidate = false;
        _panPending = false;

        if (_panActive)
        {
            GestureTargetTable.Entry activePan = _panTarget;
            _panActive = false;
            _panTarget = default;
            if (activePan.EventSlotId != ElementNode.NoEventSlot)
            {
                _ = host.DispatchEvent(
                    new ComponentId(activePan.ComponentId),
                    activePan.EventSlotId,
                    new UiEvent(
                        UiEventKind.PanEnd,
                        pointerX: _panLastX,
                        pointerY: _panLastY,
                        modifiers: (byte)modifiers,
                        nodeIndex: activePan.NodeIndex,
                        stableKey: activePan.StableKey,
                        isRepeat: true));
            }
        }

        if (_pinchActive)
        {
            GestureTargetTable.Entry activePinch = _pinchTarget;
            _pinchActive = false;
            _pinchTarget = default;
            if (activePinch.EventSlotId != ElementNode.NoEventSlot)
            {
                _ = host.DispatchEvent(
                    new ComponentId(activePinch.ComponentId),
                    activePinch.EventSlotId,
                    new UiEvent(
                        UiEventKind.PinchEnd,
                        modifiers: (byte)modifiers,
                        nodeIndex: activePinch.NodeIndex,
                        stableKey: activePinch.StableKey,
                        scale: 1f,
                        isRepeat: true));
            }
        }

        if (host.DragSession.IsDragging)
        {
            _ = host.DragSession.CompleteDrag(arena, host, host.DragSession.FeedbackX, host.DragSession.FeedbackY, modifiers, cancelled: true);
        }

        return hadAny;
    }

    private void CancelCompetingGesturesForPinch(FrameArena arena, ComponentHost host, KeyModifiers modifiers)
    {
        CancelViews();
        _longPressArmed = false;
        _longPressFired = false;
        _dragPending = false;
        _dragPendingLongPress = false;
        _doubleTapCandidate = false;
        _panPending = false;

        if (_panActive)
        {
            GestureTargetTable.Entry activePan = _panTarget;
            _panActive = false;
            _panTarget = default;
            if (activePan.EventSlotId != ElementNode.NoEventSlot)
            {
                _ = host.DispatchEvent(
                    new ComponentId(activePan.ComponentId),
                    activePan.EventSlotId,
                    new UiEvent(
                        UiEventKind.PanEnd,
                        pointerX: _panLastX,
                        pointerY: _panLastY,
                        modifiers: (byte)modifiers,
                        nodeIndex: activePan.NodeIndex,
                        stableKey: activePan.StableKey,
                        isRepeat: true));
            }
        }

        if (host.DragSession.IsDragging)
        {
            _ = host.DragSession.CompleteDrag(arena, host, host.DragSession.FeedbackX, host.DragSession.FeedbackY, modifiers, cancelled: true);
        }

        _ = CancelPointerPressAndCapture(host, modifiers, isGestureTakeover: true);
        _ = CancelEdgePan(host);
        _ = CancelHorizontalPan(host);
    }

    private static bool TryFindGestureTargetAt(
        FrameArena arena,
        ComponentHost host,
        float x,
        float y,
        GestureCapabilities required,
        out GestureTargetTable.Entry match)
    {
        if (host.GestureTargets.Count == 0)
        {
            match = default;
            return false;
        }

        Span<uint> chain = stackalloc uint[32];
        int count = HitTester.HitTestNodeChain(arena, x, y, chain);
        for (int i = 0; i < count; i++)
        {
            if (host.GestureTargets.TryFindByNode(chain[i], required, out GestureTargetTable.Entry entry) &&
                !host.IsComponentInteractionSuppressed(new ComponentId(entry.ComponentId)))
            {
                match = entry;
                return true;
            }
        }

        match = default;
        return false;
    }
}
