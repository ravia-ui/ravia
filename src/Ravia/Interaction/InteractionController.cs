using System.Runtime.CompilerServices;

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

        if (HasPointerCapture)
        {
            if (host.ScrollStates.TryUpdateThumbDrag(x, y, host))
            {
                return true;
            }

            bool suppressDesktopTextDrag = host.TextInputStates.UseNativeTextInputOverlay &&
                (_deferredFocusComponentId != 0 || host.TextInputStates.SuppressNativeOverlayActivation);
            if (!suppressDesktopTextDrag && TryHandleTextInputDrag(host, x))
            {
                return true;
            }

            HitTestMatch hit = HitTester.HitTest(arena, x, y, InteractionFlags.Clickable | InteractionFlags.PointerCapture);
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
                    _snapshot.FocusedStableKey));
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

        HitTestMatch clickHit = HitTester.HitTest(arena, x, y, InteractionFlags.Clickable | InteractionFlags.PointerCapture);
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

            return changed;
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
                    _snapshot.FocusedStableKey));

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
            _ = ApplyFocusTarget(
                host,
                focusHit.Found ? focusHit.ComponentId : 0u,
                focusHit.Found ? focusHit.StableKey : 0u,
                focusHit.Found ? focusHit.EventSlotId : ElementNode.NoEventSlot,
                focusHit.Found ? focusHit.NodeIndex : ElementNode.NoneIndex,
                modifiers);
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
                _snapshot.FocusedStableKey));

        if (!host.ScrollStates.TryBeginThumbDrag(clickHit.ComponentId, clickHit.StableKey, x, y) &&
            !(host.TextInputStates.UseNativeTextInputOverlay &&
              (_deferredFocusComponentId != 0 || host.TextInputStates.SuppressNativeOverlayActivation)))
        {
            _ = TryHandleTextInputPointerDown(host, clickHit.ComponentId, clickHit.StableKey, x, modifiers, clickCount);
        }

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

        if (!HasPointerCapture)
        {
            ClearDeferredTouchFocus();
            return UpdateHoverAt(arena, host, x, y, modifiers);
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

        HitTestMatch hit = HitTester.HitTest(arena, x, y, InteractionFlags.Clickable | InteractionFlags.PointerCapture);
        bool insideCaptured = hit.Found && hit.ComponentId == capturedComp && hit.StableKey == capturedKey;

        UpdateSnapshotAndDirty(
            host,
            new InteractionSnapshot(
                _snapshot.HoveredComponentId,
                _snapshot.HoveredStableKey,
                0u,
                0u,
                _snapshot.FocusedComponentId,
                _snapshot.FocusedStableKey));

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

            if (insideCaptured && (capturedFlags & InteractionFlags.Clickable) != 0)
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
                _snapshot.FocusedStableKey));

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
        bool hadAny = HasPointerCapture ||
            _snapshot.HoveredComponentId != 0 ||
            _snapshot.PressedComponentId != 0 ||
            _snapshot.FocusedComponentId != 0;
        if (!hadAny)
        {
            return false;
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
                new UiEvent(UiEventKind.PointerUp, stableKey: prevCapturedKey));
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
        bool precise = false)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);

        Span<HitTestMatch> chain = stackalloc HitTestMatch[MaxScrollChain];
        int count = HitTester.HitTestChain(arena, x, y, InteractionFlags.Scrollable, chain);
        if (count == 0)
        {
            return false;
        }

        bool anyHandled = false;
        for (int i = 0; i < count; i++)
        {
            HitTestMatch target = chain[i];
            bool scrolled = host.ScrollStates.ApplyWheelDelta(
                target.ComponentId,
                target.StableKey,
                deltaX,
                deltaY,
                phase,
                precise,
                host,
                out bool consumed);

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
                        scrollDeltaX: deltaX,
                        scrollDeltaY: deltaY,
                        modifiers: (byte)modifiers,
                        nodeIndex: target.NodeIndex,
                        stableKey: target.StableKey));
            }

            anyHandled |= scrolled || dispatched;
            if (consumed)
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
        KeyModifiers modifiers)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);

        if (key == KeyCode.Escape && TryCancelImeOnEscape(host))
        {
            return true;
        }

        if (key == KeyCode.Escape && TryDismissOverlayOnEscape(arena, host, modifiers))
        {
            return true;
        }

        if (key == KeyCode.Tab)
        {
            return HandleTabFocus(arena, host, modifiers);
        }

        if (key is KeyCode.PageUp or KeyCode.PageDown && TryHandlePageScroll(arena, host, key))
        {
            return true;
        }

        if (_snapshot.FocusedComponentId == 0 || _snapshot.FocusedStableKey == 0)
        {
            return false;
        }

        if (!HitTester.TryFindNodeByKey(
            arena.ActiveNodes,
            arena.RootNodeIndex,
            _snapshot.FocusedComponentId,
            _snapshot.FocusedStableKey,
            out HitTestMatch focusedNode))
        {
            return false;
        }

        // Focused <TextInput> intercepts editing/shortcut keys and suppresses Button Enter/Space click activation.
        if (host.TextInputStates.TryGetSlot(focusedNode.ComponentId, focusedNode.StableKey) is { } textSlot)
        {
            return HandleTextInputKeyDown(host, textSlot, focusedNode, key, modifiers);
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
                    stableKey: focusedNode.StableKey));
        }

        if ((key == KeyCode.Enter || key == KeyCode.Space) &&
            modifiers == KeyModifiers.None &&
            (focusedNode.Flags & InteractionFlags.Clickable) != 0 &&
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

    /// <summary>
    /// Clears stale hovered, pressed, captured, or focused targets that vanished from the newly rendered frame
    /// without marking components dirty (Frame N already excluded them), and reconciles focus-trapped overlays.
    /// </summary>
    public bool ReconcileAfterRender(FrameArena arena, ComponentHost host)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        uint root = arena.RootNodeIndex;
        bool changed = false;

        uint hovComp = _snapshot.HoveredComponentId;
        uint hovKey = _snapshot.HoveredStableKey;
        if (hovComp != 0)
        {
            if (HitTester.TryFindNodeByKey(nodes, root, hovComp, hovKey, out HitTestMatch m))
            {
                _hoveredEventSlotId = m.EventSlotId;
            }
            else
            {
                hovComp = 0;
                hovKey = 0;
                _hoveredEventSlotId = 0;
                changed = true;
            }
        }

        uint prsComp = _snapshot.PressedComponentId;
        uint prsKey = _snapshot.PressedStableKey;
        if (_capturedComponentId != 0)
        {
            if (HitTester.TryFindNodeByKey(nodes, root, _capturedComponentId, _capturedStableKey, out HitTestMatch m))
            {
                _capturedEventSlotId = m.EventSlotId;
                _capturedFlags = m.Flags;
            }
            else
            {
                _capturedComponentId = 0;
                _capturedStableKey = 0;
                _capturedEventSlotId = 0;
                _capturedFlags = InteractionFlags.None;
                prsComp = 0;
                prsKey = 0;
                changed = true;
            }
        }
        else if (prsComp != 0 && !HitTester.TryFindNodeByKey(nodes, root, prsComp, prsKey, out _))
        {
            prsComp = 0;
            prsKey = 0;
            changed = true;
        }

        uint focComp = _snapshot.FocusedComponentId;
        uint focKey = _snapshot.FocusedStableKey;
        if (focComp != 0)
        {
            if (HitTester.TryFindNodeByKey(nodes, root, focComp, focKey, out HitTestMatch m))
            {
                _focusedEventSlotId = m.EventSlotId;
            }
            else
            {
                focComp = 0;
                focKey = 0;
                _focusedEventSlotId = 0;
                changed = true;
            }
        }

        if (changed)
        {
            _snapshot = new InteractionSnapshot(hovComp, hovKey, prsComp, prsKey, focComp, focKey);
        }

        changed |= ReconcileOverlayFocusTraps(arena, host);
        return changed;
    }

    private bool TryHandlePageScroll(FrameArena arena, ComponentHost host, KeyCode key)
    {
        float sign = key == KeyCode.PageDown ? 1f : -1f;
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;

        HitTestMatch trappedOverlay = HitTestMatch.None;
        bool hasFocusTrap = arena.HasOverlays && HitTester.TryFindTopmostOverlay(
            nodes,
            arena.RootNodeIndex,
            StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap,
            out trappedOverlay);
        uint searchRoot = hasFocusTrap ? trappedOverlay.NodeIndex : arena.RootNodeIndex;

        uint targetComp = _snapshot.FocusedComponentId != 0 ? _snapshot.FocusedComponentId : _snapshot.HoveredComponentId;
        uint targetKey = _snapshot.FocusedComponentId != 0 ? _snapshot.FocusedStableKey : _snapshot.HoveredStableKey;

        if (targetComp != 0 &&
            targetKey != 0 &&
            HitTester.TryFindNodeByKey(nodes, arena.RootNodeIndex, targetComp, targetKey, out HitTestMatch targetNode) &&
            (!hasFocusTrap || HitTester.IsNodeDescendantOf(nodes, searchRoot, targetNode.NodeIndex)))
        {
            Span<HitTestMatch> scrollChain = stackalloc HitTestMatch[16];
            int scrollCount = HitTester.FindEnclosingScrollables(nodes, searchRoot, targetNode.NodeIndex, scrollChain);
            if (scrollCount > 0)
            {
                for (int i = 0; i < scrollCount; i++)
                {
                    if (host.ScrollStates.ScrollByPage(scrollChain[i].ComponentId, scrollChain[i].StableKey, sign, host))
                    {
                        return true;
                    }
                }

                // Target lives inside an explicit ScrollView (already at limit or non-vertical):
                // never fall through to unrelated sibling ScrollViews.
                return hasFocusTrap;
            }
        }

        // Fall back to the first scrollable node (strictly inside the active focus trap if one is open).
        for (int i = 0; i < nodes.Length; i++)
        {
            if ((nodes[i].InteractionFlags & InteractionFlags.Scrollable) != 0 &&
                nodes[i].ComponentId != 0 &&
                nodes[i].StableKey != 0 &&
                (!hasFocusTrap || HitTester.IsNodeDescendantOf(nodes, searchRoot, (uint)i)) &&
                host.ScrollStates.ScrollByPage(nodes[i].ComponentId, nodes[i].StableKey, sign, host))
            {
                return true;
            }
        }

        // When focus-trapped without an inner ScrollView, consume PageUp/PageDown so background never scrolls.
        return hasFocusTrap;
    }

    private bool UpdateHoverAt(FrameArena arena, ComponentHost host, float x, float y, KeyModifiers modifiers)
    {
        HitTestMatch hoverHit = HitTester.HitTest(arena, x, y, InteractionFlags.Hoverable);
        uint nextComp = hoverHit.Found ? hoverHit.ComponentId : 0u;
        uint nextKey = hoverHit.Found ? hoverHit.StableKey : 0u;
        ushort nextSlot = hoverHit.Found ? hoverHit.EventSlotId : ElementNode.NoEventSlot;

        if (_snapshot.HoveredComponentId == nextComp && _snapshot.HoveredStableKey == nextKey)
        {
            _hoveredEventSlotId = nextSlot;
            return false;
        }

        uint prevComp = _snapshot.HoveredComponentId;
        uint prevKey = _snapshot.HoveredStableKey;
        ushort prevSlot = _hoveredEventSlotId;

        UpdateSnapshotAndDirty(
            host,
            new InteractionSnapshot(
                nextComp,
                nextKey,
                _snapshot.PressedComponentId,
                _snapshot.PressedStableKey,
                _snapshot.FocusedComponentId,
                _snapshot.FocusedStableKey));
        _hoveredEventSlotId = nextSlot;

        if (prevComp != 0 && prevSlot != 0)
        {
            _ = host.DispatchEvent(
                new ComponentId(prevComp),
                prevSlot,
                new UiEvent(UiEventKind.PointerLeave, pointerX: x, pointerY: y, modifiers: (byte)modifiers, stableKey: prevKey));
        }

        if (nextComp != 0 && nextSlot != 0)
        {
            _ = host.DispatchEvent(
                new ComponentId(nextComp),
                nextSlot,
                new UiEvent(UiEventKind.PointerEnter, pointerX: x, pointerY: y, modifiers: (byte)modifiers, nodeIndex: hoverHit.NodeIndex, stableKey: nextKey));
        }

        return true;
    }

    private bool ApplyFocusTarget(
        ComponentHost host,
        uint nextComp,
        uint nextKey,
        ushort nextSlot,
        uint nextNodeIndex,
        KeyModifiers modifiers)
    {
        if (_snapshot.FocusedComponentId == nextComp && _snapshot.FocusedStableKey == nextKey)
        {
            _focusedEventSlotId = nextSlot;
            return false;
        }

        uint prevComp = _snapshot.FocusedComponentId;
        uint prevKey = _snapshot.FocusedStableKey;
        ushort prevSlot = _focusedEventSlotId;

        UpdateSnapshotAndDirty(
            host,
            new InteractionSnapshot(
                _snapshot.HoveredComponentId,
                _snapshot.HoveredStableKey,
                _snapshot.PressedComponentId,
                _snapshot.PressedStableKey,
                nextComp,
                nextKey));
        _focusedEventSlotId = nextSlot;

        FlushTextInputBlurChange(host, prevComp, prevKey, prevSlot, modifiers);

        if (prevComp != 0 && prevSlot != 0)
        {
            _ = host.DispatchEvent(
                new ComponentId(prevComp),
                prevSlot,
                new UiEvent(UiEventKind.Blur, modifiers: (byte)modifiers, stableKey: prevKey));
        }

        if (nextComp != 0 && nextSlot != 0)
        {
            _ = host.DispatchEvent(
                new ComponentId(nextComp),
                nextSlot,
                new UiEvent(UiEventKind.Focus, modifiers: (byte)modifiers, nodeIndex: nextNodeIndex, stableKey: nextKey));
        }

        return true;
    }

    private void UpdateSnapshotAndDirty(ComponentHost host, in InteractionSnapshot next)
    {
        InteractionSnapshot prev = _snapshot;
        if (prev == next)
        {
            return;
        }

        _snapshot = next;
        DirtySnapshotDiff(host, in prev, in next);
    }

    private static void DirtySnapshotDiff(ComponentHost host, in InteractionSnapshot prev, in InteractionSnapshot next)
    {
        if (prev.HoveredComponentId != next.HoveredComponentId || prev.HoveredStableKey != next.HoveredStableKey)
        {
            MarkIfValid(host, prev.HoveredComponentId);
            MarkIfValid(host, next.HoveredComponentId);
        }

        if (prev.PressedComponentId != next.PressedComponentId || prev.PressedStableKey != next.PressedStableKey)
        {
            MarkIfValid(host, prev.PressedComponentId);
            MarkIfValid(host, next.PressedComponentId);
        }

        if (prev.FocusedComponentId != next.FocusedComponentId || prev.FocusedStableKey != next.FocusedStableKey)
        {
            MarkIfValid(host, prev.FocusedComponentId);
            MarkIfValid(host, next.FocusedComponentId);
        }
    }

    private static void MarkIfValid(ComponentHost host, uint rawComponentId)
    {
        if (rawComponentId != 0)
        {
            host.MarkComponentDirty(new ComponentId(rawComponentId));
        }
    }

    private struct FocusTrapEntry
    {
        public uint OverlayComponentId;
        public uint OverlayStableKey;
        public uint SavedFocusComponentId;
        public uint SavedFocusStableKey;
        public ushort SavedFocusEventSlotId;
    }

    [InlineArray(MaxFocusTrapDepth)]
    private struct FocusTrapStack
    {
        private FocusTrapEntry _element0;
    }
}
