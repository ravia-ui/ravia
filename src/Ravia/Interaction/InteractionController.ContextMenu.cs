namespace Ravia;

public sealed partial class InteractionController
{
    private const int MaxContextMenuChain = 32;

    private bool _secondaryPanActive;
    private uint _secondaryPanComponentId;
    private uint _secondaryPanStableKey;
    private ushort _secondaryPanEventSlotId;
    private uint _secondaryPanNodeIndex;
    private float _secondaryPanLastX;
    private float _secondaryPanLastY;

    /// <summary>
    /// Handles a secondary pointer button press (right-click or macOS <c>Control+Click</c>) with 0 B GC:
    /// dismisses any outside-click overlay when clicked outside, enforces non-dismissible
    /// <see cref="StyleFlags.OverlayFocusTrap"/> confinement, bubbles <see cref="UiEventKind.ContextMenu"/>
    /// to the innermost target whose component reports <see cref="IRaviaComponent.AcceptsContextMenu"/>,
    /// and otherwise captures any <see cref="GestureCapabilities.SecondaryPan"/> target for right-drag gestures.
    /// </summary>
    public bool HandleSecondaryPointerDown(
        FrameArena arena,
        ComponentHost host,
        float x,
        float y,
        KeyModifiers modifiers = KeyModifiers.None)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);

        bool dismissedOutside = TryDismissOverlayOnOutsideClick(arena, host, x, y, modifiers);

        uint confinedStartNode = ElementNode.NoneIndex;
        if (arena.HasOverlays &&
            HitTester.TryFindTopmostOverlay(
                arena,
                StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap,
                out HitTestMatch activeTrap,
                requireEventSlot: false,
                excludedOverlayFlags: StyleFlags.OverlayDismissOnOutsideClick))
        {
            if (!HitTester.IsPointInsideOverlayOrAnchor(arena, activeTrap.NodeIndex, x, y))
            {
                return dismissedOutside;
            }

            confinedStartNode = activeTrap.NodeIndex;
        }

        Span<HitTestMatch> chain = stackalloc HitTestMatch[MaxContextMenuChain];
        int count = HitTester.HitTestEventSlotChain(arena, x, y, chain, confinedStartNode);
        for (int i = 0; i < count; i++)
        {
            HitTestMatch match = chain[i];
            var compId = new ComponentId(match.ComponentId);
            if (host.TryGetComponent(compId, out RaviaComponent? comp) &&
                comp.AcceptsContextMenu(match.EventSlotId))
            {
                _ = host.DispatchEvent(
                    compId,
                    match.EventSlotId,
                    new UiEvent(
                        UiEventKind.ContextMenu,
                        pointerX: x,
                        pointerY: y,
                        modifiers: (byte)modifiers,
                        nodeIndex: match.NodeIndex,
                        stableKey: match.StableKey));
                return true;
            }
        }

        if (TryFindGestureTargetAt(arena, host, x, y, GestureCapabilities.SecondaryPan, out GestureTargetTable.Entry secTarget))
        {
            _secondaryPanActive = true;
            _secondaryPanComponentId = secTarget.ComponentId;
            _secondaryPanStableKey = secTarget.StableKey;
            _secondaryPanEventSlotId = secTarget.EventSlotId;
            _secondaryPanNodeIndex = secTarget.NodeIndex;
            _secondaryPanLastX = x;
            _secondaryPanLastY = y;

            _ = host.DispatchEvent(
                new ComponentId(secTarget.ComponentId),
                secTarget.EventSlotId,
                new UiEvent(
                    UiEventKind.SecondaryPanStart,
                    pointerX: x,
                    pointerY: y,
                    modifiers: (byte)modifiers,
                    nodeIndex: secTarget.NodeIndex,
                    stableKey: secTarget.StableKey));
            return true;
        }

        return dismissedOutside;
    }

    /// <summary>
    /// Handles a secondary pointer button release: ends any active <see cref="GestureCapabilities.SecondaryPan"/>
    /// drag capture, and is a no-op for context menus so menus opened on press remain open (0 B GC).
    /// </summary>
    public bool HandleSecondaryPointerUp(
        FrameArena arena,
        ComponentHost host,
        float x,
        float y,
        KeyModifiers modifiers = KeyModifiers.None)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);
        if (!_secondaryPanActive)
        {
            return false;
        }

        uint compId = _secondaryPanComponentId;
        ushort slotId = _secondaryPanEventSlotId;
        uint nodeIdx = _secondaryPanNodeIndex;
        uint stableKey = _secondaryPanStableKey;
        ClearSecondaryPanState();

        _ = host.DispatchEvent(
            new ComponentId(compId),
            slotId,
            new UiEvent(
                UiEventKind.SecondaryPanEnd,
                pointerX: x,
                pointerY: y,
                modifiers: (byte)modifiers,
                nodeIndex: nodeIdx,
                stableKey: stableKey));
        return true;
    }

    private bool TryProcessSecondaryPanMove(ComponentHost host, float x, float y, KeyModifiers modifiers)
    {
        if (!_secondaryPanActive)
        {
            return false;
        }

        float dx = x - _secondaryPanLastX;
        float dy = y - _secondaryPanLastY;
        _secondaryPanLastX = x;
        _secondaryPanLastY = y;

        _ = host.DispatchEvent(
            new ComponentId(_secondaryPanComponentId),
            _secondaryPanEventSlotId,
            new UiEvent(
                UiEventKind.SecondaryPanUpdate,
                pointerX: x,
                pointerY: y,
                modifiers: (byte)modifiers,
                nodeIndex: _secondaryPanNodeIndex,
                stableKey: _secondaryPanStableKey,
                deltaX: dx,
                deltaY: dy));
        return true;
    }

    private bool CancelSecondaryPan(ComponentHost host, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (!_secondaryPanActive)
        {
            return false;
        }

        uint compId = _secondaryPanComponentId;
        ushort slotId = _secondaryPanEventSlotId;
        uint nodeIdx = _secondaryPanNodeIndex;
        uint stableKey = _secondaryPanStableKey;
        float lastX = _secondaryPanLastX;
        float lastY = _secondaryPanLastY;
        ClearSecondaryPanState();

        _ = host.DispatchEvent(
            new ComponentId(compId),
            slotId,
            new UiEvent(
                UiEventKind.SecondaryPanEnd,
                pointerX: lastX,
                pointerY: lastY,
                modifiers: (byte)modifiers,
                nodeIndex: nodeIdx,
                stableKey: stableKey,
                isRepeat: true));
        return true;
    }

    private void ClearSecondaryPanState()
    {
        _secondaryPanActive = false;
        _secondaryPanComponentId = 0;
        _secondaryPanStableKey = 0;
        _secondaryPanEventSlotId = 0;
        _secondaryPanNodeIndex = ElementNode.NoneIndex;
    }
}
