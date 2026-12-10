namespace Ravia;

public sealed partial class InteractionController
{
    private bool TryDeferMobileTextInputFocus(FrameArena arena, ComponentHost host, in HitTestMatch focusHit)
    {
        if (host.TextInputStates.UseNativeTextInputOverlay &&
            host.TextInputStates.SuppressNativeOverlayActivation &&
            focusHit.Found &&
            focusHit.NodeIndex < (uint)arena.ActiveNodes.Length &&
            (arena.ActiveNodes[(int)focusHit.NodeIndex].Style.Flags & StyleFlags.RoleTextInput) != 0 &&
            (focusHit.ComponentId != _snapshot.FocusedComponentId || focusHit.StableKey != _snapshot.FocusedStableKey))
        {
            _deferredFocusComponentId = focusHit.ComponentId;
            _deferredFocusStableKey = focusHit.StableKey;
            _deferredFocusEventSlotId = focusHit.EventSlotId;
            _deferredFocusNodeIndex = focusHit.NodeIndex;
            return true;
        }

        ClearDeferredTouchFocus();
        return false;
    }

    private void ClearDeferredTouchFocus()
    {
        _deferredFocusComponentId = 0;
        _deferredFocusStableKey = 0;
        _deferredFocusEventSlotId = 0;
        _deferredFocusNodeIndex = ElementNode.NoneIndex;
    }

    /// <summary>
    /// Cancels active pointer capture, hover, and press state without firing <see cref="UiEventKind.Click"/>
    /// or blurring keyboard focus (used when a mobile touch crosses touch slop into a scroll drag).
    /// </summary>
    public bool HandlePointerCancel(ComponentHost host, KeyModifiers modifiers = KeyModifiers.None)
    {
        ArgumentNullException.ThrowIfNull(host);
        bool hadPan = CancelSecondaryPan(host, modifiers) | CancelEdgePan(host) | CancelHorizontalPan(host) | CancelM5b1Gestures(null, host, modifiers);
        return CancelPointerPressAndCapture(host, modifiers) || hadPan;
    }

    private bool CancelPointerPressAndCapture(ComponentHost host, KeyModifiers modifiers, bool isGestureTakeover = false)
    {
        host.Ripples.ReleaseAllHeld(host);
        bool hadDeferred = _deferredFocusComponentId != 0;
        ClearDeferredTouchFocus();

        bool hadAny = hadDeferred ||
            HasPointerCapture ||
            _snapshot.HoveredComponentId != 0 ||
            _snapshot.PressedComponentId != 0;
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
        InteractionFlags prevCapturedFlags = _capturedFlags;

        _capturedComponentId = 0;
        _capturedStableKey = 0;
        _capturedEventSlotId = 0;
        _capturedFlags = InteractionFlags.None;
        _suppressTextDragSelection = false;
        host.ScrollStates.EndThumbDrag();
        _hoveredEventSlotId = 0;

        UpdateSnapshotAndDirty(
            host,
            new InteractionSnapshot(
                hoveredComponentId: 0u,
                hoveredStableKey: 0u,
                pressedComponentId: 0u,
                pressedStableKey: 0u,
                focusedComponentId: _snapshot.FocusedComponentId,
                focusedStableKey: _snapshot.FocusedStableKey,
                isKeyboardFocus: _snapshot.IsKeyboardFocus));

        if (prevCapturedComp != 0 &&
            prevCapturedSlot != 0 &&
            (prevCapturedFlags & InteractionFlags.PointerCapture) != 0)
        {
            _ = host.DispatchEvent(
                new ComponentId(prevCapturedComp),
                prevCapturedSlot,
                new UiEvent(UiEventKind.PointerCancel, modifiers: (byte)modifiers, stableKey: prevCapturedKey));
        }

        if (prevHoveredComp != 0 && prevHoveredSlot != 0)
        {
            _ = host.DispatchEvent(
                new ComponentId(prevHoveredComp),
                prevHoveredSlot,
                new UiEvent(UiEventKind.PointerLeave, modifiers: (byte)modifiers, stableKey: prevHoveredKey, isRepeat: isGestureTakeover));
        }

        return true;
    }

    /// <summary>
    /// Launches a mobile touch fling velocity against the deepest scrollable <c>&lt;ScrollView&gt;</c>
    /// at (<paramref name="x"/>, <paramref name="y"/>) with 0 B GC.
    /// </summary>
    public bool HandleTouchFling(
        FrameArena arena,
        ComponentHost host,
        float x,
        float y,
        float velocityX,
        float velocityY)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);

        Span<HitTestMatch> chain = stackalloc HitTestMatch[MaxScrollChain];
        int count = HitTester.HitTestChain(arena, x, y, InteractionFlags.Scrollable, chain);
        for (int i = 0; i < count; i++)
        {
            HitTestMatch target = chain[i];
            if (host.ScrollStates.ApplyTouchFling(target.ComponentId, target.StableKey, velocityX, velocityY, host))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Arrests any active scroll fling, deceleration, auto-scroll, or rubber-band momentum on scrollable
    /// containers under (<paramref name="x"/>, <paramref name="y"/>) upon touch-down (0 B GC).
    /// Returns <c>true</c> if at least one actively moving scroll container was stopped.
    /// </summary>
    public bool HandleTouchDownStopScrollMomentum(
        FrameArena arena,
        ComponentHost host,
        float x,
        float y)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);

        if (!host.ScrollStates.HasActiveAnimations)
        {
            return false;
        }

        Span<HitTestMatch> chain = stackalloc HitTestMatch[MaxScrollChain];
        int count = HitTester.HitTestChain(arena, x, y, InteractionFlags.Scrollable, chain);
        bool stopped = false;
        for (int i = 0; i < count; i++)
        {
            HitTestMatch target = chain[i];
            if (host.ScrollStates.TryStopMomentum(target.ComponentId, target.StableKey, host))
            {
                stopped = true;
            }
        }

        return stopped;
    }

    /// <summary>
    /// Queries the zero-GC <see cref="NativeTextInputOverlaySpec"/> for the currently focused
    /// <c>&lt;TextInput&gt;</c>, returning <c>false</c> when unfocused, read-only, clipped, occluded,
    /// or when native mobile overlay mode is disabled.
    /// </summary>
    public bool TryGetNativeTextInputOverlaySpec(
        ComponentHost host,
        in ThemePalette palette,
        out NativeTextInputOverlaySpec spec)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (_snapshot.FocusedComponentId == 0 || _snapshot.FocusedStableKey == 0)
        {
            spec = default;
            return false;
        }

        return host.TextInputStates.TryGetNativeOverlaySpec(
            _snapshot.FocusedComponentId,
            _snapshot.FocusedStableKey,
            in palette,
            out spec);
    }

    /// <summary>
    /// Decodes the focused <c>&lt;TextInput&gt;</c>'s current text and optional placeholder string.
    /// Invoked strictly on overlay target switch or <see cref="NativeTextInputOverlaySpec.TextRevision"/>
    /// mismatch — never on steady-state frames.
    /// </summary>
    public bool TryGetFocusedTextInputTextAndPlaceholder(
        ComponentHost host,
        out string text,
        out string? placeholder)
    {
        ArgumentNullException.ThrowIfNull(host);
        TextInputStateTable.TextInputSlot? slot = TryGetFocusedTextInputSlot(host);
        if (slot is null)
        {
            text = string.Empty;
            placeholder = null;
            return false;
        }

        text = slot.Buffer.GetString();
        placeholder = null;
        if (slot.ContainerNodeIndex != ElementNode.NoneIndex &&
            host.AccessibilityMetadata.TryGetMetadataForNode(slot.ContainerNodeIndex, out _, out string? ph))
        {
            placeholder = ph;
        }

        return true;
    }

    /// <summary>
    /// Applies a text/selection update originating from the pooled native mobile <c>UITextField</c> /
    /// <c>EditText</c> overlay with 0 B GC, returning <c>true</c> if the target matched and updated.
    /// </summary>
    public bool HandleNativeOverlayEdit(
        ComponentHost host,
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> utf8,
        int selectionStartUtf16,
        int selectionLengthUtf16,
        out uint newRevision)
    {
        ArgumentNullException.ThrowIfNull(host);
        newRevision = 0;

        TextInputStateTable.TextInputSlot? slot = host.TextInputStates.TryGetSlot(componentId, stableKey);
        if (slot is null || slot.IsReadOnly)
        {
            return false;
        }

        uint prevRev = slot.Buffer.TextRevision;
        bool changed = slot.Buffer.ApplyNativeOverlayUtf8(utf8, selectionStartUtf16, selectionLengthUtf16);
        newRevision = slot.Buffer.TextRevision;
        if (!changed)
        {
            return false;
        }

        host.MarkComponentDirty(slot.OwnerId);
        if (newRevision != prevRev && slot.EventSlotId != 0)
        {
            _ = host.DispatchEvent(
                slot.OwnerId,
                slot.EventSlotId,
                new UiEvent(
                    UiEventKind.Input,
                    nodeIndex: slot.ContainerNodeIndex,
                    stableKey: slot.StableKey));
        }

        return true;
    }

    /// <summary>
    /// Handles a native overlay blur (<c>textFieldDidEndEditing</c> / Android focus loss) scoped strictly
    /// to (<paramref name="componentId"/>, <paramref name="stableKey"/>) so tapping another control never
    /// clears focus on the newly focused target.
    /// </summary>
    public bool HandleNativeOverlayBlur(ComponentHost host, uint componentId, uint stableKey)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (componentId == 0 ||
            stableKey == 0 ||
            _snapshot.FocusedComponentId != componentId ||
            _snapshot.FocusedStableKey != stableKey)
        {
            return false;
        }

        uint prevFocusedComp = _snapshot.FocusedComponentId;
        uint prevFocusedKey = _snapshot.FocusedStableKey;
        ushort prevFocusedSlot = _focusedEventSlotId;
        _focusedEventSlotId = 0;

        UpdateSnapshotAndDirty(
            host,
            new InteractionSnapshot(
                _snapshot.HoveredComponentId,
                _snapshot.HoveredStableKey,
                _snapshot.PressedComponentId,
                _snapshot.PressedStableKey,
                focusedComponentId: 0u,
                focusedStableKey: 0u));

        FlushTextInputBlurChange(host, prevFocusedComp, prevFocusedKey, prevFocusedSlot, KeyModifiers.None);
        if (prevFocusedSlot != 0)
        {
            _ = host.DispatchEvent(
                new ComponentId(prevFocusedComp),
                prevFocusedSlot,
                new UiEvent(UiEventKind.Blur, stableKey: prevFocusedKey));
        }

        return true;
    }

    /// <summary>
    /// Handles native mobile soft-keyboard submit (<c>Return</c> / <c>IME_ACTION_DONE</c>) for
    /// (<paramref name="componentId"/>, <paramref name="stableKey"/>), flushing <see cref="UiEventKind.Change"/>
    /// if dirty and dispatching <see cref="UiEventKind.Submit"/>.
    /// </summary>
    public bool HandleNativeOverlaySubmit(ComponentHost host, uint componentId, uint stableKey)
    {
        ArgumentNullException.ThrowIfNull(host);
        TextInputStateTable.TextInputSlot? slot = host.TextInputStates.TryGetSlot(componentId, stableKey);
        if (slot is null || slot.IsReadOnly)
        {
            return false;
        }

        if (slot.Buffer.IsDirtySinceFocus)
        {
            slot.Buffer.IsDirtySinceFocus = false;
            if (slot.EventSlotId != 0)
            {
                _ = host.DispatchEvent(
                    slot.OwnerId,
                    slot.EventSlotId,
                    new UiEvent(UiEventKind.Change, nodeIndex: slot.ContainerNodeIndex, stableKey: slot.StableKey));
            }
        }

        if (slot.EventSlotId != 0)
        {
            _ = host.DispatchEvent(
                slot.OwnerId,
                slot.EventSlotId,
                new UiEvent(UiEventKind.Submit, nodeIndex: slot.ContainerNodeIndex, stableKey: slot.StableKey));
        }

        return true;
    }
}
