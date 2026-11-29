namespace Ravia;

public sealed partial class InteractionController
{
    private bool TryDismissOverlayOnOutsideClick(
        FrameArena arena,
        ComponentHost host,
        float x,
        float y,
        KeyModifiers modifiers)
    {
        if (!arena.HasOverlays)
        {
            return false;
        }

        if (!HitTester.TryFindTopmostOverlay(
            arena.ActiveNodes,
            arena.RootNodeIndex,
            StyleFlags.OverlayPortal | StyleFlags.OverlayDismissOnOutsideClick,
            out HitTestMatch overlay))
        {
            return false;
        }

        if (HitTester.IsPointInsideOverlayOrAnchor(arena, overlay.NodeIndex, x, y))
        {
            return false;
        }

        if (overlay.ComponentId != 0 && overlay.EventSlotId != 0)
        {
            _ = host.DispatchEvent(
                new ComponentId(overlay.ComponentId),
                overlay.EventSlotId,
                new UiEvent(
                    UiEventKind.Close,
                    pointerX: x,
                    pointerY: y,
                    modifiers: (byte)modifiers,
                    nodeIndex: overlay.NodeIndex,
                    stableKey: overlay.StableKey));
            return true;
        }

        return false;
    }

    private bool TryDismissOverlayOnEscape(
        FrameArena arena,
        ComponentHost host,
        KeyModifiers modifiers)
    {
        if (!arena.HasOverlays)
        {
            return false;
        }

        if (!HitTester.TryFindTopmostOverlay(
            arena.ActiveNodes,
            arena.RootNodeIndex,
            StyleFlags.OverlayPortal,
            out HitTestMatch overlay,
            requireEventSlot: true))
        {
            return false;
        }

        if (overlay.ComponentId == 0 || overlay.EventSlotId == 0)
        {
            return false;
        }

        return host.DispatchEvent(
            new ComponentId(overlay.ComponentId),
            overlay.EventSlotId,
            new UiEvent(
                UiEventKind.Close,
                keyCode: (ushort)KeyCode.Escape,
                modifiers: (byte)modifiers,
                nodeIndex: overlay.NodeIndex,
                stableKey: overlay.StableKey));
    }

    private bool HandleTabFocus(FrameArena arena, ComponentHost host, KeyModifiers modifiers)
    {
        bool reverse = (modifiers & KeyModifiers.Shift) != 0;

        if (arena.HasOverlays &&
            HitTester.TryFindTopmostOverlay(
                arena.ActiveNodes,
                arena.RootNodeIndex,
                StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap,
                out HitTestMatch trappedOverlay))
        {
            HitTestMatch trappedNext = FocusNavigator.StepFocusInSubtree(
                arena.ActiveNodes,
                trappedOverlay.NodeIndex,
                _snapshot.FocusedComponentId,
                _snapshot.FocusedStableKey,
                reverse);

            if (!trappedNext.Found)
            {
                // Zero-focusable-child no-op trap: consume Tab so focus never escapes to background.
                return true;
            }

            return ApplyFocusTarget(
                host,
                trappedNext.ComponentId,
                trappedNext.StableKey,
                trappedNext.EventSlotId,
                trappedNext.NodeIndex,
                modifiers);
        }

        HitTestMatch next = FocusNavigator.StepFocus(
            arena.ActiveNodes,
            arena.RootNodeIndex,
            _snapshot.FocusedComponentId,
            _snapshot.FocusedStableKey,
            reverse);

        if (!next.Found)
        {
            return false;
        }

        return ApplyFocusTarget(host, next.ComponentId, next.StableKey, next.EventSlotId, next.NodeIndex, modifiers);
    }

    private bool ReconcileOverlayFocusTraps(FrameArena arena, ComponentHost host)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        uint root = arena.RootNodeIndex;
        bool changed = false;

        // Pop any trapped overlays that closed and restore saved focus cleanly.
        while (_focusTrapDepth > 0)
        {
            ref readonly FocusTrapEntry top = ref _focusTrapStack[_focusTrapDepth - 1];
            bool stillOpen = arena.HasOverlays &&
                HitTester.TryFindNodeByKey(nodes, root, top.OverlayComponentId, top.OverlayStableKey, out HitTestMatch m) &&
                (nodes[(int)m.NodeIndex].Style.Flags & (StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap)) ==
                    (StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap);
            if (stillOpen)
            {
                break;
            }

            FocusTrapEntry popped = top;
            _focusTrapDepth--;

            if (popped.SavedFocusComponentId != 0 &&
                popped.SavedFocusStableKey != 0 &&
                HitTester.TryFindNodeByKey(nodes, root, popped.SavedFocusComponentId, popped.SavedFocusStableKey, out HitTestMatch restored))
            {
                changed |= ApplyFocusTarget(
                    host,
                    restored.ComponentId,
                    restored.StableKey,
                    restored.EventSlotId,
                    restored.NodeIndex,
                    KeyModifiers.None);
            }
        }

        // Check whether a new focus-trapped overlay opened on top.
        if (arena.HasOverlays &&
            HitTester.TryFindTopmostOverlay(
                nodes,
                root,
                StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap,
                out HitTestMatch activeTrap) &&
            activeTrap.ComponentId != 0 &&
            activeTrap.StableKey != 0)
        {
            bool alreadyTracked = false;
            for (int i = 0; i < _focusTrapDepth; i++)
            {
                if (_focusTrapStack[i].OverlayComponentId == activeTrap.ComponentId &&
                    _focusTrapStack[i].OverlayStableKey == activeTrap.StableKey)
                {
                    alreadyTracked = true;
                    break;
                }
            }

            if (!alreadyTracked && _focusTrapDepth < MaxFocusTrapDepth)
            {
                _focusTrapStack[_focusTrapDepth++] = new FocusTrapEntry
                {
                    OverlayComponentId = activeTrap.ComponentId,
                    OverlayStableKey = activeTrap.StableKey,
                    SavedFocusComponentId = _snapshot.FocusedComponentId,
                    SavedFocusStableKey = _snapshot.FocusedStableKey,
                    SavedFocusEventSlotId = _focusedEventSlotId,
                };

                HitTestMatch firstInTrap = FocusNavigator.FindFirstFocusableInSubtree(nodes, activeTrap.NodeIndex);
                if (firstInTrap.Found)
                {
                    changed |= ApplyFocusTarget(
                        host,
                        firstInTrap.ComponentId,
                        firstInTrap.StableKey,
                        firstInTrap.EventSlotId,
                        firstInTrap.NodeIndex,
                        KeyModifiers.None);
                }
                else
                {
                    // Blur background focus while a 0-focusable-child modal trap is active so background
                    // controls cannot receive typing or Enter/Space activation; SavedFocus restores on close.
                    changed |= ApplyFocusTarget(
                        host,
                        0u,
                        0u,
                        ElementNode.NoEventSlot,
                        ElementNode.NoneIndex,
                        KeyModifiers.None);
                }
            }
        }

        return changed;
    }
}
