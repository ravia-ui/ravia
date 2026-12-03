namespace Ravia;

public sealed partial class InteractionController
{
    private const int MaxContextMenuChain = 32;

    /// <summary>
    /// Handles a secondary pointer button press (right-click or macOS <c>Control+Click</c>) with 0 B GC:
    /// dismisses any outside-click overlay when clicked outside, enforces non-dismissible
    /// <see cref="StyleFlags.OverlayFocusTrap"/> confinement, and bubbles <see cref="UiEventKind.ContextMenu"/>
    /// to the innermost target whose component reports <see cref="IRaviaComponent.AcceptsContextMenu"/>.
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

        return dismissedOutside;
    }

    /// <summary>
    /// Handles a secondary pointer button release (no-op so menus opened on secondary press stay open; 0 B GC).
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
        _ = x;
        _ = y;
        _ = modifiers;
        return false;
    }
}
