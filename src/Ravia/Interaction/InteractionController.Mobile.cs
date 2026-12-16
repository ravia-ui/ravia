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
        bool hadPan = CancelViews() | CancelSecondaryPan(host, modifiers) | CancelEdgePan(host) | CancelHorizontalPan(host) | CancelM5b1Gestures(null, host, modifiers);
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

    private IPredictiveBackHandler? _activePredictiveBackHandler;
    private PredictiveBackState _predictiveBackState;

    /// <summary>Current zero-GC snapshot of an active Android API 34+ continuous predictive-back gesture.</summary>
    public PredictiveBackState PredictiveBackState => _predictiveBackState;

    /// <summary>Returns <c>true</c> when at least one registered <see cref="IPredictiveBackHandler"/> can handle back (0 B GC).</summary>
    public bool CanHandlePredictiveBack(ComponentHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return host.AccessibilityMetadata.HasActivePredictiveBackHandler();
    }

    /// <summary>
    /// Commits the topmost active <see cref="IPredictiveBackHandler"/> as a discrete back fallback
    /// (used on Android API 28–33 or hardware back keys when no <c>IBackHandler</c>/overlay handled back).
    /// </summary>
    public bool TryCommitPredictiveBack(ComponentHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (host.AccessibilityMetadata.TryGetTopPredictiveBackHandler(out _, out IPredictiveBackHandler? handler) &&
            handler is not null)
        {
            _activePredictiveBackHandler = null;
            _predictiveBackState = default;
            return handler.OnPredictiveBackCommitted();
        }

        return false;
    }

    /// <summary>
    /// Zero-GC dispatcher for Android API 34+ <c>IOnBackAnimationCallback</c> continuous predictive-back events
    /// (<see cref="PredictiveBackPhase.Started"/> -&gt; <see cref="PredictiveBackPhase.Progressed"/> -&gt;
    /// <see cref="PredictiveBackPhase.Committed"/> / <see cref="PredictiveBackPhase.Cancelled"/>).
    /// Suppresses background predictive-back animations when IME preedit is active or a topmost
    /// <see cref="StyleFlags.OverlayPortal"/> does not contain the handler's owner component, falling through
    /// cleanly to <see cref="HandleBack"/> on commit.
    /// </summary>
    public bool HandlePredictiveBack(FrameArena arena, ComponentHost host, in PredictiveBackEvent e)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);

        bool blockedByIme = HasActiveImePreedit(host);
        HitTestMatch topOverlay = default;
        bool hasTopOverlay = arena.HasOverlays &&
            (HitTester.TryFindTopmostOverlay(arena, StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap, out topOverlay) ||
             HitTester.TryFindTopmostOverlay(arena, StyleFlags.OverlayPortal | StyleFlags.OverlayDismissOnOutsideClick, out topOverlay) ||
             HitTester.TryFindTopmostOverlay(arena, StyleFlags.OverlayPortal | StyleFlags.OverlayOccludesPointer, out topOverlay));

        switch (e.Phase)
        {
            case PredictiveBackPhase.Started:
                {
                    _activePredictiveBackHandler = null;
                    _predictiveBackState = default;
                    if (blockedByIme)
                    {
                        return false;
                    }

                    if (!host.AccessibilityMetadata.TryGetTopPredictiveBackHandler(out ComponentId ownerId, out IPredictiveBackHandler? handler) ||
                        handler is null)
                    {
                        return false;
                    }

                    if (hasTopOverlay && !IsOwnerInsideSubtree(arena.ActiveNodes, topOverlay.NodeIndex, ownerId.Value))
                    {
                        // Modal/topmost overlay takes z-order priority; suppress background handler animation.
                        return false;
                    }

                    _activePredictiveBackHandler = handler;
                    _predictiveBackState = new PredictiveBackState(true, e.Progress, e.TouchX, e.TouchY, e.Edge);
                    handler.OnPredictiveBackStarted(in e);
                    return true;
                }

            case PredictiveBackPhase.Progressed:
                {
                    IPredictiveBackHandler? handler = _activePredictiveBackHandler;
                    if (handler is null)
                    {
                        return false;
                    }

                    _predictiveBackState = new PredictiveBackState(true, e.Progress, e.TouchX, e.TouchY, e.Edge);
                    handler.OnPredictiveBackProgressed(in e);
                    return true;
                }

            case PredictiveBackPhase.Cancelled:
                {
                    IPredictiveBackHandler? handler = _activePredictiveBackHandler;
                    _activePredictiveBackHandler = null;
                    _predictiveBackState = default;
                    if (handler is null)
                    {
                        return false;
                    }

                    handler.OnPredictiveBackCancelled();
                    return true;
                }

            case PredictiveBackPhase.Committed:
                {
                    IPredictiveBackHandler? handler = _activePredictiveBackHandler;
                    _activePredictiveBackHandler = null;
                    _predictiveBackState = default;

                    // Always let IME preedit or topmost dismissible/modal overlay handle back first without double-popping.
                    // If a non-dismissible overlay was present (HandleBack returns false) and IME preedit is not active,
                    // fall back to TryCommitPredictiveBack so AndroidRaviaActivity does not prematurely Finish().
                    if (blockedByIme || hasTopOverlay)
                    {
                        if (handler is null)
                        {
                            return HandleBack(arena, host) || (!blockedByIme && TryCommitPredictiveBack(host));
                        }
                    }

                    if (handler is not null)
                    {
                        return handler.OnPredictiveBackCommitted();
                    }

                    return HandleBack(arena, host) || TryCommitPredictiveBack(host);
                }

            default:
                return false;
        }
    }

    private bool HasActiveImePreedit(ComponentHost host)
    {
        TextInputStateTable.TextInputSlot? slot = TryGetFocusedTextInputSlot(host);
        return slot is not null && slot.Buffer.HasMarkedText;
    }

    /// <summary>
    /// Ownership rule: returns <c>true</c> only when <paramref name="ownerCompId"/> is a distinct child component
    /// mounted inside the overlay portal's subtree. A background host component that renders its own
    /// <see cref="StyleFlags.OverlayPortal"/> shares <c>overlayRoot.ComponentId</c> and therefore yields to its
    /// overlay first; a modal dialog/wizard that wants its own continuous predictive-back animation inside an
    /// overlay should be hosted as a child component inside the overlay portal.
    /// </summary>
    private static bool IsOwnerInsideSubtree(ReadOnlySpan<ElementNode> nodes, uint subtreeRootIdx, uint ownerCompId)
    {
        if (ownerCompId == 0 || subtreeRootIdx >= (uint)nodes.Length)
        {
            return false;
        }

        // A component that itself owns the overlay portal node is a background host rendering a modal overlay,
        // NOT a child component nested inside the overlay; only distinct child components inside the overlay
        // may animate predictive-back while the overlay is open.
        ref readonly ElementNode overlayRoot = ref nodes[(int)subtreeRootIdx];
        if (overlayRoot.ComponentId == ownerCompId)
        {
            return false;
        }

        uint child = overlayRoot.FirstChildIndex;
        return child != ElementNode.NoneIndex && SubtreeContainsOwner(nodes, child, ownerCompId, depth: 0);
    }

    private static bool SubtreeContainsOwner(ReadOnlySpan<ElementNode> nodes, uint firstChildIdx, uint ownerCompId, int depth)
    {
        if (depth >= FrameBuilder.MaxDepth)
        {
            return false;
        }

        uint idx = firstChildIdx;
        while (idx != ElementNode.NoneIndex && idx < (uint)nodes.Length)
        {
            ref readonly ElementNode n = ref nodes[(int)idx];
            if (n.ComponentId == ownerCompId)
            {
                return true;
            }

            if (n.FirstChildIndex != ElementNode.NoneIndex &&
                SubtreeContainsOwner(nodes, n.FirstChildIndex, ownerCompId, depth + 1))
            {
                return true;
            }

            idx = n.NextSiblingIndex;
        }

        return false;
    }
}

/// <summary>Lifecycle phase of an Android API 34+ continuous predictive-back gesture.</summary>
public enum PredictiveBackPhase : byte
{
    /// <summary>Edge-back swipe gesture started.</summary>
    Started = 0,

    /// <summary>Continuous finger progress update (<see cref="PredictiveBackEvent.Progress"/> in <c>0..1</c>).</summary>
    Progressed = 1,

    /// <summary>User released past the commit threshold; perform the back navigation.</summary>
    Committed = 2,

    /// <summary>User aborted the gesture; snap back to resting state.</summary>
    Cancelled = 3,
}

/// <summary>Screen edge from which a predictive-back swipe originated.</summary>
public enum PredictiveBackEdge : byte
{
    /// <summary>Left screen edge.</summary>
    Left = 0,

    /// <summary>Right screen edge.</summary>
    Right = 1,
}

/// <summary>Zero-GC value payload describing an Android API 34+ continuous predictive-back update in logical points.</summary>
public readonly record struct PredictiveBackEvent(
    PredictiveBackPhase Phase,
    float Progress = 0f,
    float TouchX = 0f,
    float TouchY = 0f,
    PredictiveBackEdge Edge = PredictiveBackEdge.Left);

/// <summary>Zero-GC snapshot of the active continuous predictive-back gesture state.</summary>
public readonly record struct PredictiveBackState(
    bool IsActive,
    float Progress,
    float TouchX,
    float TouchY,
    PredictiveBackEdge Edge);

/// <summary>
/// Zero-GC handler contract for Android API 34+ continuous predictive-back gestures (with automatic
/// discrete <see cref="OnPredictiveBackCommitted"/> fallback on Android API 28–33).
/// Register on a mounted component via <see cref="RaviaPredictiveBack.Register"/>.
/// </summary>
public interface IPredictiveBackHandler
{
    /// <summary>True when this handler currently wants to intercept system back gestures (0 B GC).</summary>
    bool CanHandlePredictiveBack { get; }

    /// <summary>Called once when an edge-back gesture starts.</summary>
    void OnPredictiveBackStarted(in PredictiveBackEvent e);

    /// <summary>Called per frame as the user drags (<see cref="PredictiveBackEvent.Progress"/> in <c>0..1</c>; 0 B GC).</summary>
    void OnPredictiveBackProgressed(in PredictiveBackEvent e);

    /// <summary>Called when the user cancels the edge-back gesture without committing.</summary>
    void OnPredictiveBackCancelled();

    /// <summary>Called when the user commits the back gesture; return <c>true</c> if handled.</summary>
    bool OnPredictiveBackCommitted();
}
