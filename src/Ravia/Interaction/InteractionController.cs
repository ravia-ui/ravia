namespace Ravia;

/// <summary>
/// Zero-GC stateful pointer capture, hover, scroll chaining, overlay dismissal/focus-trap,
/// desktop text-input editing, and keyboard focus coordinator updating <see cref="InteractionSnapshot"/>
/// and dispatching <see cref="UiEvent"/>s into <see cref="ComponentHost"/>.
/// </summary>
public sealed partial class InteractionController
{
    private const int MaxScrollChain = 16;
    private const int MaxFocusTrapDepth = 8;

    private InteractionSnapshot _snapshot;
    private uint _capturedComponentId;
    private uint _capturedStableKey;
    private ushort _capturedEventSlotId;
    private ushort _hoveredEventSlotId;
    private ushort _focusedEventSlotId;
    private uint _deferredFocusComponentId;
    private uint _deferredFocusStableKey;
    private ushort _deferredFocusEventSlotId;
    private uint _deferredFocusNodeIndex = ElementNode.NoneIndex;
    private bool _suppressTextDragSelection;

    private FocusTrapStack _focusTrapStack;
    private int _focusTrapDepth;

    /// <summary>Current immutable hover/press/focus snapshot applied during <c>Render</c>.</summary>
    public InteractionSnapshot Snapshot => _snapshot;

    /// <summary>True while a primary pointer press capture is active.</summary>
    public bool HasPointerCapture => _capturedComponentId != 0 && _capturedStableKey != 0;

    /// <summary>True when the currently focused node belongs to a mounted <c>&lt;TextInput&gt;</c>.</summary>
    public bool IsTextInputFocused(ComponentHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return _snapshot.FocusedComponentId != 0 &&
            _snapshot.FocusedStableKey != 0 &&
            host.TextInputStates.Contains(_snapshot.FocusedComponentId, _snapshot.FocusedStableKey);
    }

    /// <summary>
    /// Replaces the active <see cref="InteractionSnapshot"/> directly (used by tests or custom hosts),
    /// dirtying both old and new hovered/pressed/focused components on <paramref name="host"/>.
    /// </summary>
    public void SetSnapshot(ComponentHost host, in InteractionSnapshot next)
    {
        ArgumentNullException.ThrowIfNull(host);
        InteractionSnapshot prev = _snapshot;
        if (prev == next)
        {
            return;
        }

        _snapshot = next;
        _capturedComponentId = next.PressedComponentId;
        _capturedStableKey = next.PressedStableKey;
        _capturedEventSlotId = 0;
        _capturedFlags = InteractionFlags.None;
        _hoveredEventSlotId = 0;
        _focusedEventSlotId = 0;

        DirtySnapshotDiff(host, in prev, in next);
    }

    /// <summary>Handles pointer movement in logical viewport coordinates.</summary>
    /// <returns><c>true</c> if interaction state changed or an event was dispatched.</returns>
    public bool HandlePointerMove(
        FrameArena arena,
        ComponentHost host,
        float x,
        float y,
        KeyModifiers modifiers = KeyModifiers.None)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);

        if (TryProcessSecondaryPanMove(host, x, y, modifiers))
        {
            return true;
        }

        if (TryProcessM5b1PriorityMove(arena, host, x, y, modifiers))
        {
            return true;
        }

        if (TryProcessEdgePanMove(host, x, y, modifiers))
        {
            _pendingHorizontalPan = null;
            DisarmPendingM5b1Gestures();
            return true;
        }

        if (TryProcessM5b1EagerOrDragMove(arena, host, x, y, modifiers))
        {
            return true;
        }

        if (TryProcessHorizontalPanMove(host, x, y, modifiers))
        {
            DisarmPendingM5b1Gestures();
            return true;
        }

        if (TryProcessM5b1DeferredPanMove(host, x, y, modifiers))
        {
            return true;
        }

        if (TryHandleSelectionPointerMove(arena, host, x, y))
        {
            return true;
        }

        if (HasPointerCapture)
        {
            if (host.ScrollStates.TryUpdateThumbDrag(x, y, host))
            {
                return true;
            }

            bool suppressDesktopTextDrag = host.TextInputStates.UseNativeTextInputOverlay &&
                (_deferredFocusComponentId != 0 || host.TextInputStates.SuppressNativeOverlayActivation);
            if (!suppressDesktopTextDrag && TryHandleTextInputDrag(arena, host, x, y))
            {
                return true;
            }

            HitTestMatch hit = HitTester.HitTest(
                arena,
                x,
                y,
                InteractionFlags.Clickable | InteractionFlags.PointerCapture | InteractionFlags.Ripple);
            bool insideCaptured = hit.Found &&
                hit.ComponentId == _capturedComponentId &&
                hit.StableKey == _capturedStableKey;
            bool hoverCaptured = insideCaptured && (hit.Flags & InteractionFlags.Hoverable) != 0;

            uint nextPressedComp = insideCaptured ? _capturedComponentId : 0u;
            uint nextPressedKey = insideCaptured ? _capturedStableKey : 0u;
            uint nextHoveredComp = hoverCaptured ? _capturedComponentId : 0u;
            uint nextHoveredKey = hoverCaptured ? _capturedStableKey : 0u;
            ushort nextHoveredSlot = hoverCaptured ? hit.EventSlotId : ElementNode.NoEventSlot;

            bool hoverChanged =
                _snapshot.HoveredComponentId != nextHoveredComp ||
                _snapshot.HoveredStableKey != nextHoveredKey;
            bool pressChanged =
                _snapshot.PressedComponentId != nextPressedComp ||
                _snapshot.PressedStableKey != nextPressedKey;

            if (!hoverChanged && !pressChanged)
            {
                return DispatchCapturedPointerMove(
                    host,
                    x,
                    y,
                    modifiers,
                    insideCaptured ? hit.NodeIndex : ElementNode.NoneIndex);
            }

            uint prevHoveredComp = _snapshot.HoveredComponentId;
            uint prevHoveredKey = _snapshot.HoveredStableKey;
            ushort prevHoveredSlot = _hoveredEventSlotId;

            UpdateSnapshotAndDirty(
                host,
                new InteractionSnapshot(
                    nextHoveredComp,
                    nextHoveredKey,
                    nextPressedComp,
                    nextPressedKey,
                    _snapshot.FocusedComponentId,
                    _snapshot.FocusedStableKey,
                    _snapshot.IsKeyboardFocus));
            _hoveredEventSlotId = nextHoveredSlot;

            if (hoverChanged)
            {
                if (prevHoveredComp != 0 && prevHoveredSlot != 0)
                {
                    _ = host.DispatchEvent(
                        new ComponentId(prevHoveredComp),
                        prevHoveredSlot,
                        new UiEvent(UiEventKind.PointerLeave, pointerX: x, pointerY: y, modifiers: (byte)modifiers, stableKey: prevHoveredKey));
                }

                if (nextHoveredComp != 0 && nextHoveredSlot != 0)
                {
                    _ = host.DispatchEvent(
                        new ComponentId(nextHoveredComp),
                        nextHoveredSlot,
                        new UiEvent(UiEventKind.PointerEnter, pointerX: x, pointerY: y, modifiers: (byte)modifiers, nodeIndex: hit.NodeIndex, stableKey: nextHoveredKey));
                }
            }

            _ = DispatchCapturedPointerMove(
                host,
                x,
                y,
                modifiers,
                insideCaptured ? hit.NodeIndex : ElementNode.NoneIndex);
            return true;
        }

        bool hoverHandled = UpdateHoverAt(arena, host, x, y, modifiers);
        bool moveHandled = DispatchHoveredPointerMove(arena, host, x, y, modifiers);
        return hoverHandled || moveHandled;
    }

    /// <summary>Handles a primary pointer button press in logical viewport coordinates.</summary>
    public bool HandlePointerDown(
        FrameArena arena,
        ComponentHost host,
        float x,
        float y,
        KeyModifiers modifiers = KeyModifiers.None,
        byte clickCount = 1)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);

        if (TryDismissOverlayOnOutsideClick(arena, host, x, y, modifiers))
        {
            return true;
        }

        TryArmEdgePan(arena, host, x, y);
        ArmM5b1GesturesOnPointerDown(arena, host, x, y, modifiers, clickCount);

        HitTestMatch clickHit = HitTester.HitTest(
            arena,
            x,
            y,
            InteractionFlags.Clickable | InteractionFlags.PointerCapture | InteractionFlags.Ripple);
        HitTestMatch focusHit = HitTester.HitTest(arena, x, y, InteractionFlags.Focusable);

        if (!clickHit.Found)
        {
            bool changed = UpdateHoverAt(arena, host, x, y, modifiers);
            if (!TryDeferMobileTextInputFocus(arena, host, in focusHit))
            {
                changed |= ApplyFocusTarget(
                    host,
                    focusHit.Found ? focusHit.ComponentId : 0u,
                    focusHit.Found ? focusHit.StableKey : 0u,
                    focusHit.Found ? focusHit.EventSlotId : ElementNode.NoEventSlot,
                    focusHit.Found ? focusHit.NodeIndex : ElementNode.NoneIndex,
                    modifiers);
            }

            changed |= TryHandleSelectionPointerDown(arena, host, x, y, modifiers, clickCount);
            TryArmHorizontalPan(arena, host, x, y);
            return changed;
        }

        // Clicking an interactive control (e.g. a Button) clears any active read-only text selection.
        if (host.SelectionAreas.ClearAllSelections(host))
        {
            host.SelectionAreas.EmitHighlightsToArena(arena);
        }

        bool hoverCaptured = (clickHit.Flags & InteractionFlags.Hoverable) != 0;
        uint nextHoveredComp = hoverCaptured ? clickHit.ComponentId : 0u;
        uint nextHoveredKey = hoverCaptured ? clickHit.StableKey : 0u;
        ushort nextHoveredSlot = hoverCaptured ? clickHit.EventSlotId : ElementNode.NoEventSlot;

        uint prevHoveredComp = _snapshot.HoveredComponentId;
        uint prevHoveredKey = _snapshot.HoveredStableKey;
        ushort prevHoveredSlot = _hoveredEventSlotId;
        bool hoverChanged = prevHoveredComp != nextHoveredComp || prevHoveredKey != nextHoveredKey;
        _hoveredEventSlotId = nextHoveredSlot;

        if (hoverChanged)
        {
            UpdateSnapshotAndDirty(
                host,
                new InteractionSnapshot(
                    nextHoveredComp,
                    nextHoveredKey,
                    _snapshot.PressedComponentId,
                    _snapshot.PressedStableKey,
                    _snapshot.FocusedComponentId,
                    _snapshot.FocusedStableKey,
                    _snapshot.IsKeyboardFocus));

            if (prevHoveredComp != 0 && prevHoveredSlot != 0)
            {
                _ = host.DispatchEvent(
                    new ComponentId(prevHoveredComp),
                    prevHoveredSlot,
                    new UiEvent(UiEventKind.PointerLeave, pointerX: x, pointerY: y, modifiers: (byte)modifiers, stableKey: prevHoveredKey));
            }

            if (nextHoveredComp != 0 && nextHoveredSlot != 0)
            {
                _ = host.DispatchEvent(
                    new ComponentId(nextHoveredComp),
                    nextHoveredSlot,
                    new UiEvent(UiEventKind.PointerEnter, pointerX: x, pointerY: y, modifiers: (byte)modifiers, nodeIndex: clickHit.NodeIndex, stableKey: nextHoveredKey));
            }
        }

        if (!TryDeferMobileTextInputFocus(arena, host, in focusHit))
        {
            // Preserve existing focus ONLY when the non-focusable click target explicitly opted in via FrameBuilder.MarkPreserveFocus.
            if (focusHit.Found || !arena.IsPreserveFocus(clickHit.NodeIndex))
            {
                _ = ApplyFocusTarget(
                    host,
                    focusHit.Found ? focusHit.ComponentId : 0u,
                    focusHit.Found ? focusHit.StableKey : 0u,
                    focusHit.Found ? focusHit.EventSlotId : ElementNode.NoEventSlot,
                    focusHit.Found ? focusHit.NodeIndex : ElementNode.NoneIndex,
                    modifiers);
            }
        }

        _capturedComponentId = clickHit.ComponentId;
        _capturedStableKey = clickHit.StableKey;
        _capturedEventSlotId = clickHit.EventSlotId;
        _capturedFlags = clickHit.Flags;

        UpdateSnapshotAndDirty(
            host,
            new InteractionSnapshot(
                _snapshot.HoveredComponentId,
                _snapshot.HoveredStableKey,
                clickHit.ComponentId,
                clickHit.StableKey,
                _snapshot.FocusedComponentId,
                _snapshot.FocusedStableKey,
                _snapshot.IsKeyboardFocus));

        if ((clickHit.Flags & InteractionFlags.Ripple) != 0)
        {
            TriggerRippleAtPointer(arena, host, in clickHit, x, y);
        }

        if (!host.ScrollStates.TryBeginThumbDrag(clickHit.ComponentId, clickHit.StableKey, x, y) &&
            !(host.TextInputStates.UseNativeTextInputOverlay &&
              (_deferredFocusComponentId != 0 || host.TextInputStates.SuppressNativeOverlayActivation)))
        {
            _ = TryHandleTextInputPointerDown(host, clickHit.ComponentId, clickHit.StableKey, x, y, modifiers, clickCount);
        }

        TryArmHorizontalPan(arena, host, x, y);

        if (clickHit.EventSlotId != 0)
        {
            _ = host.DispatchEvent(
                new ComponentId(clickHit.ComponentId),
                clickHit.EventSlotId,
                new UiEvent(
                    UiEventKind.PointerDown,
                    pointerX: x,
                    pointerY: y,
                    modifiers: (byte)modifiers,
                    nodeIndex: clickHit.NodeIndex,
                    stableKey: clickHit.StableKey));
        }

        return true;
    }

    /// <summary>Handles a primary pointer button release, firing <see cref="UiEventKind.Click"/> iff inside the captured element.</summary>
    public bool HandlePointerUp(
        FrameArena arena,
        ComponentHost host,
        float x,
        float y,
        KeyModifiers modifiers = KeyModifiers.None)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);

        host.Ripples.ReleaseAllHeld(host);

        if (TryCompleteM5b1PointerUp(arena, host, x, y, modifiers, out bool suppressClick))
        {
            ClearDeferredTouchFocus();
            _ = UpdateHoverAt(arena, host, x, y, modifiers);
            return true;
        }

        if (TryCompletePanUp(host, x))
        {
            ClearDeferredTouchFocus();
            return true;
        }

        if (!HasPointerCapture)
        {
            ClearDeferredTouchFocus();
            bool selUp = TryHandleSelectionPointerUp(arena, host, x, y, modifiers);
            return UpdateHoverAt(arena, host, x, y, modifiers) || selUp;
        }

        uint capturedComp = _capturedComponentId;
        uint capturedKey = _capturedStableKey;
        ushort capturedSlot = _capturedEventSlotId;
        InteractionFlags capturedFlags = _capturedFlags;

        _capturedComponentId = 0;
        _capturedStableKey = 0;
        _capturedEventSlotId = 0;
        _capturedFlags = InteractionFlags.None;
        _suppressTextDragSelection = false;
        host.ScrollStates.EndThumbDrag();

        HitTestMatch hit = HitTester.HitTest(
            arena,
            x,
            y,
            InteractionFlags.Clickable | InteractionFlags.PointerCapture | InteractionFlags.Ripple);
        bool insideCaptured = hit.Found && hit.ComponentId == capturedComp && hit.StableKey == capturedKey;

        UpdateSnapshotAndDirty(
            host,
            new InteractionSnapshot(
                _snapshot.HoveredComponentId,
                _snapshot.HoveredStableKey,
                0u,
                0u,
                _snapshot.FocusedComponentId,
                _snapshot.FocusedStableKey,
                _snapshot.IsKeyboardFocus));

        if (capturedSlot != 0)
        {
            uint hitNodeIdx = insideCaptured ? hit.NodeIndex : ElementNode.NoneIndex;
            _ = host.DispatchEvent(
                new ComponentId(capturedComp),
                capturedSlot,
                new UiEvent(
                    UiEventKind.PointerUp,
                    pointerX: x,
                    pointerY: y,
                    modifiers: (byte)modifiers,
                    nodeIndex: hitNodeIdx,
                    stableKey: capturedKey));

            if (insideCaptured && !suppressClick && (capturedFlags & InteractionFlags.Clickable) != 0)
            {
                _ = host.DispatchEvent(
                    new ComponentId(capturedComp),
                    capturedSlot,
                    new UiEvent(
                        UiEventKind.Click,
                        pointerX: x,
                        pointerY: y,
                        modifiers: (byte)modifiers,
                        nodeIndex: hitNodeIdx,
                        stableKey: capturedKey));
            }
        }

        uint deferredFocusComp = _deferredFocusComponentId;
        uint deferredFocusKey = _deferredFocusStableKey;
        ushort deferredFocusSlot = _deferredFocusEventSlotId;
        uint deferredFocusNode = _deferredFocusNodeIndex;
        ClearDeferredTouchFocus();

        if (deferredFocusComp != 0 && insideCaptured)
        {
            _ = ApplyFocusTarget(host, deferredFocusComp, deferredFocusKey, deferredFocusSlot, deferredFocusNode, modifiers);
        }

        _ = UpdateHoverAt(arena, host, x, y, modifiers);
        return true;
    }

    /// <summary>Handles the pointer exiting the window content area.</summary>
    public bool HandlePointerLeave(ComponentHost host, KeyModifiers modifiers = KeyModifiers.None)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (_snapshot.HoveredComponentId == 0 && _snapshot.PressedComponentId == 0)
        {
            return false;
        }

        uint prevHoveredComp = _snapshot.HoveredComponentId;
        uint prevHoveredKey = _snapshot.HoveredStableKey;
        ushort prevHoveredSlot = _hoveredEventSlotId;
        _hoveredEventSlotId = 0;

        UpdateSnapshotAndDirty(
            host,
            new InteractionSnapshot(
                0u,
                0u,
                0u,
                0u,
                _snapshot.FocusedComponentId,
                _snapshot.FocusedStableKey,
                _snapshot.IsKeyboardFocus));

        if (prevHoveredComp != 0 && prevHoveredSlot != 0)
        {
            _ = host.DispatchEvent(
                new ComponentId(prevHoveredComp),
                prevHoveredSlot,
                new UiEvent(UiEventKind.PointerLeave, modifiers: (byte)modifiers, stableKey: prevHoveredKey));
        }

        return true;
    }

    /// <summary>Cancels active pointer capture, hover, and focus when the host window resigns key focus.</summary>
    public bool HandleWindowResignKey(ComponentHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        host.Ripples.ReleaseAllHeld(host);
        ClearPendingSelectionAndLinkState();
        bool hadPan = CancelViews() | CancelSecondaryPan(host) | CancelEdgePan(host) | CancelHorizontalPan(host) | CancelM5b1Gestures(null, host, KeyModifiers.None);
        bool hadMods = host.SetHeldModifiers(KeyModifiers.None);
        bool hadAny = HasPointerCapture ||
            _snapshot.HoveredComponentId != 0 ||
            _snapshot.PressedComponentId != 0 ||
            _snapshot.FocusedComponentId != 0;
        if (!hadAny)
        {
            return hadPan || hadMods;
        }

        uint prevHoveredComp = _snapshot.HoveredComponentId;
        uint prevHoveredKey = _snapshot.HoveredStableKey;
        ushort prevHoveredSlot = _hoveredEventSlotId;

        uint prevCapturedComp = _capturedComponentId;
        uint prevCapturedKey = _capturedStableKey;
        ushort prevCapturedSlot = _capturedEventSlotId;

        uint prevFocusedComp = _snapshot.FocusedComponentId;
        uint prevFocusedKey = _snapshot.FocusedStableKey;
        ushort prevFocusedSlot = _focusedEventSlotId;

        _capturedComponentId = 0;
        _capturedStableKey = 0;
        _capturedEventSlotId = 0;
        _capturedFlags = InteractionFlags.None;
        _suppressTextDragSelection = false;
        host.ScrollStates.EndThumbDrag();
        _hoveredEventSlotId = 0;
        _focusedEventSlotId = 0;

        UpdateSnapshotAndDirty(host, default);

        if (prevCapturedComp != 0 && prevCapturedSlot != 0)
        {
            _ = host.DispatchEvent(
                new ComponentId(prevCapturedComp),
                prevCapturedSlot,
                new UiEvent(UiEventKind.PointerUp, stableKey: prevCapturedKey, isRepeat: true));
        }

        if (prevHoveredComp != 0 && prevHoveredSlot != 0)
        {
            _ = host.DispatchEvent(
                new ComponentId(prevHoveredComp),
                prevHoveredSlot,
                new UiEvent(UiEventKind.PointerLeave, stableKey: prevHoveredKey));
        }

        FlushTextInputBlurChange(host, prevFocusedComp, prevFocusedKey, prevFocusedSlot, KeyModifiers.None);

        if (prevFocusedComp != 0 && prevFocusedSlot != 0)
        {
            _ = host.DispatchEvent(
                new ComponentId(prevFocusedComp),
                prevFocusedSlot,
                new UiEvent(UiEventKind.Blur, stableKey: prevFocusedKey));
        }

        return true;
    }

    /// <summary>Routes a scroll-wheel or trackpad gesture delta with nested <c>&lt;ScrollView&gt;</c> chaining.</summary>
    public bool HandleScroll(
        FrameArena arena,
        ComponentHost host,
        float x,
        float y,
        float deltaX,
        float deltaY,
        KeyModifiers modifiers = KeyModifiers.None,
        ScrollPhase phase = ScrollPhase.None,
        bool precise = false) =>
        ScrollCore(arena, host, x, y, deltaX, deltaY, modifiers, phase, precise, null);

    private bool ScrollCore(FrameArena arena, ComponentHost host, float x, float y, float deltaX, float deltaY,
        KeyModifiers modifiers, ScrollPhase phase, bool precise, ViewRoute? origin)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);

        Span<HitTestMatch> chain = stackalloc HitTestMatch[MaxScrollChain];
        int count = HitTester.HitTestChain(arena, x, y, InteractionFlags.Scrollable, chain);
        if (origin != null)
        {
            int kept = 0;
            for (int i = 0; i < count; i++)
                if (HitTester.IsNodeDescendantOf(arena.ActiveNodes, chain[i].NodeIndex, origin.Node))
                    chain[kept++] = chain[i];
            count = kept;
        }
        if (count == 0) return false;

        bool anyHandled = false;
        float remX = deltaX;
        float remY = deltaY;
        for (int i = 0; i < count; i++)
        {
            HitTestMatch target = chain[i];
            if (host.TextInputStates.ApplyMultilineWheelDelta(
                target.ComponentId,
                target.StableKey,
                remY,
                host,
                out bool textConsumed))
            {
                anyHandled |= textConsumed;
                if (textConsumed)
                {
                    break;
                }

                continue;
            }

            if (target.EventSlotId != 0 &&
                host.TryGetComponent(new ComponentId(target.ComponentId), out RaviaComponent? wheelComponent) &&
                wheelComponent.AcceptsWheel(target.EventSlotId, modifiers))
            {
                bool wheelHandled = host.DispatchEvent(
                    new ComponentId(target.ComponentId),
                    target.EventSlotId,
                    new UiEvent(
                        UiEventKind.Wheel,
                        pointerX: x,
                        pointerY: y,
                        scrollDeltaX: remX,
                        scrollDeltaY: remY,
                        modifiers: (byte)modifiers,
                        nodeIndex: target.NodeIndex,
                        stableKey: target.StableKey));
                anyHandled |= wheelHandled;
                break;
            }

            bool hasOuterX = false;
            bool hasOuterY = false;
            for (int j = i + 1; j < count; j++)
            {
                host.ScrollStates.QueryAxisScrollCapacity(
                    chain[j].ComponentId,
                    chain[j].StableKey,
                    remX,
                    remY,
                    out bool outerCanX,
                    out bool outerCanY);
                hasOuterX |= outerCanX;
                hasOuterY |= outerCanY;
                if (hasOuterX && hasOuterY)
                {
                    break;
                }
            }

            bool scrolled = host.ScrollStates.ApplyWheelDeltaWithResidual(
                target.ComponentId,
                target.StableKey,
                remX,
                remY,
                phase,
                precise,
                hasOuterX,
                hasOuterY,
                host,
                out float nextRemX,
                out float nextRemY,
                out bool consumed);

            bool scrollHooksDispatched = host.ScrollStates.DrainPendingEvents(host);

            bool dispatched = false;
            if (target.EventSlotId != 0)
            {
                dispatched = host.DispatchEvent(
                    new ComponentId(target.ComponentId),
                    target.EventSlotId,
                    new UiEvent(
                        UiEventKind.Scroll,
                        pointerX: x,
                        pointerY: y,
                        scrollDeltaX: remX,
                        scrollDeltaY: remY,
                        modifiers: (byte)modifiers,
                        nodeIndex: target.NodeIndex,
                        stableKey: target.StableKey));
            }

            anyHandled |= scrolled || scrollHooksDispatched || dispatched;
            remX = nextRemX;
            remY = nextRemY;
            if (phase is not (ScrollPhase.Ended or ScrollPhase.Cancelled or ScrollPhase.MomentumEnded) &&
                (consumed || (MathF.Abs(remX) <= 0.01f && MathF.Abs(remY) <= 0.01f)))
            {
                break;
            }
        }

        return anyHandled;
    }

    /// <summary>
    /// Handles keyboard traversal (<c>Tab</c>/<c>Shift+Tab</c> with overlay focus trapping),
    /// <c>Escape</c> overlay dismissal, <c>&lt;TextInput&gt;</c> editing/shortcuts, <c>PageUp</c>/<c>PageDown</c>
    /// scrolling, focused <see cref="InteractionFlags.KeyInput"/> dispatch, and <c>Enter</c>/<c>Space</c> activation.
    /// </summary>
    public bool HandleKeyDown(
        FrameArena arena,
        ComponentHost host,
        KeyCode key,
        KeyModifiers modifiers) =>
        HandleKeyDown(arena, host, key, modifiers, isRepeat: false);

    /// <summary>
    /// Handles keyboard traversal, <c>Escape</c> drag/IME/overlay dismissal, <c>&lt;TextInput&gt;</c>
    /// editing, window/route-scoped <c>&lt;ShortcutScope&gt;</c> dispatch, <c>PageUp</c>/<c>PageDown</c>
    /// scrolling, focused <see cref="InteractionFlags.KeyInput"/> dispatch, and <c>Enter</c>/<c>Space</c> activation.
    /// </summary>
    public bool HandleKeyDown(
        FrameArena arena,
        ComponentHost host,
        KeyCode key,
        KeyModifiers modifiers,
        bool isRepeat)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);

        _ = host.SetHeldModifiers(modifiers);

        if (key == KeyCode.Escape && host.DragSession.IsDragging)
        {
            return host.DragSession.CompleteDrag(
                arena,
                host,
                host.DragSession.FeedbackX,
                host.DragSession.FeedbackY,
                modifiers,
                cancelled: true);
        }

        if (key == KeyCode.NavigateBack)
        {
            return HandleBack(arena, host, modifiers);
        }

        if (key == KeyCode.Escape && TryCancelImeOnEscape(host))
        {
            return true;
        }

        if (key == KeyCode.Escape && TryDismissOverlayOnEscape(arena, host, modifiers))
        {
            return true;
        }

        if (key == KeyCode.Escape && host.TryHandleBack(isEscape: true))
        {
            return true;
        }

        if (key == KeyCode.Tab)
        {
            return HandleTabFocus(arena, host, modifiers);
        }

        bool focusedAcceptsTextInput = _snapshot.FocusedComponentId != 0 &&
            _snapshot.FocusedStableKey != 0 &&
            host.TryGetComponent(new ComponentId(_snapshot.FocusedComponentId), out RaviaComponent? focusedTextComp) &&
            focusedTextComp.AcceptsTextInput(_snapshot.FocusedStableKey);

        bool focusedIsMultilineText = focusedAcceptsTextInput ||
            (_snapshot.FocusedComponentId != 0 &&
             _snapshot.FocusedStableKey != 0 &&
             host.TextInputStates.TryGetSlot(_snapshot.FocusedComponentId, _snapshot.FocusedStableKey) is { IsMultiline: true });

        if (key is KeyCode.PageUp or KeyCode.PageDown &&
            !focusedIsMultilineText &&
            !ShouldBypassPageScrollForFocusedKeyInput(arena) &&
            TryHandlePageScroll(arena, host, key))
        {
            return true;
        }

        HitTestMatch focusedNode = default;
        bool hasFocusedNode = _snapshot.FocusedComponentId != 0 &&
            _snapshot.FocusedStableKey != 0 &&
            HitTester.TryFindNodeByKey(
                arena.ActiveNodes,
                arena.RootNodeIndex,
                _snapshot.FocusedComponentId,
                _snapshot.FocusedStableKey,
                out focusedNode);

        // Focused <TextInput> intercepts editing/shortcut keys BEFORE <ShortcutScope> and <SelectionArea>.
        if (hasFocusedNode &&
            host.TextInputStates.TryGetSlot(focusedNode.ComponentId, focusedNode.StableKey) is { } textSlot)
        {
            if (HandleTextInputKeyDown(host, textSlot, focusedNode, key, modifiers))
            {
                return true;
            }

            return TryDispatchShortcut(arena, host, key, modifiers, isRepeat, isTextInputFocused: true);
        }

        // Window/route-scoped <ShortcutScope> runs before <SelectionArea> and focused element KeyDown.
        if (TryDispatchShortcut(arena, host, key, modifiers, isRepeat, isTextInputFocused: focusedAcceptsTextInput))
        {
            return true;
        }

        // Non-Focusable <SelectionArea> shortcuts (Cmd/Ctrl+C, Cmd/Ctrl+A, Escape) run after <TextInput>
        // and custom AcceptsTextInput editors, and before the FocusedComponentId == 0 early return.
        if (!focusedAcceptsTextInput && TryHandleSelectionKeyDown(arena, host, key, modifiers))
        {
            return true;
        }

        if (!hasFocusedNode)
        {
            return false;
        }

        bool dispatched = false;
        if ((focusedNode.Flags & InteractionFlags.KeyInput) != 0 && focusedNode.EventSlotId != 0)
        {
            dispatched |= host.DispatchEvent(
                new ComponentId(focusedNode.ComponentId),
                focusedNode.EventSlotId,
                new UiEvent(
                    UiEventKind.KeyDown,
                    keyCode: (ushort)key,
                    modifiers: (byte)modifiers,
                    nodeIndex: focusedNode.NodeIndex,
                    stableKey: focusedNode.StableKey,
                    isRepeat: isRepeat));
        }

        if ((key == KeyCode.Enter || key == KeyCode.Space) &&
            modifiers == KeyModifiers.None)
        {
            if ((focusedNode.Flags & InteractionFlags.Ripple) != 0)
            {
                TriggerRippleCentered(arena, host, in focusedNode);
                dispatched = true;
            }

            if ((focusedNode.Flags & InteractionFlags.Clickable) != 0 &&
                focusedNode.EventSlotId != 0)
            {
                dispatched |= host.DispatchEvent(
                    new ComponentId(focusedNode.ComponentId),
                    focusedNode.EventSlotId,
                    new UiEvent(
                        UiEventKind.Click,
                        keyCode: (ushort)key,
                        modifiers: (byte)modifiers,
                        nodeIndex: focusedNode.NodeIndex,
                        stableKey: focusedNode.StableKey));
            }
        }

        return dispatched;
    }

    /// <summary>Backward-compatible M1b overload forwarding raw key codes to <see cref="HandleKeyDown(FrameArena, ComponentHost, KeyCode, KeyModifiers)"/>.</summary>
    public bool HandleKeyDown(
        FrameArena arena,
        ComponentHost host,
        ushort keyCode,
        KeyModifiers modifiers,
        ushort tabKeyCode,
        ushort enterKeyCode,
        ushort spaceKeyCode)
    {
        KeyCode mapped = keyCode == tabKeyCode
            ? KeyCode.Tab
            : keyCode == enterKeyCode
                ? KeyCode.Enter
                : keyCode == spaceKeyCode
                    ? KeyCode.Space
                    : (KeyCode)keyCode;
        return HandleKeyDown(arena, host, mapped, modifiers);
    }
}
