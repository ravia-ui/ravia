using System.Runtime.CompilerServices;

namespace Ravia;

public sealed partial class InteractionController
{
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
            _snapshot = new InteractionSnapshot(hovComp, hovKey, prsComp, prsKey, focComp, focKey, focComp != 0 && _snapshot.IsKeyboardFocus);
        }

        changed |= ReconcileOverlayFocusTraps(arena, host);
        return changed;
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
                _snapshot.FocusedStableKey,
                _snapshot.IsKeyboardFocus));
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
        KeyModifiers modifiers,
        bool isKeyboardFocus = false)
    {
        bool effectiveKeyboard = nextComp != 0 && nextKey != 0 && isKeyboardFocus;
        if (_snapshot.FocusedComponentId == nextComp && _snapshot.FocusedStableKey == nextKey)
        {
            _focusedEventSlotId = nextSlot;
            if (_snapshot.IsKeyboardFocus == effectiveKeyboard)
            {
                return false;
            }

            UpdateSnapshotAndDirty(
                host,
                new InteractionSnapshot(
                    _snapshot.HoveredComponentId,
                    _snapshot.HoveredStableKey,
                    _snapshot.PressedComponentId,
                    _snapshot.PressedStableKey,
                    nextComp,
                    nextKey,
                    effectiveKeyboard));
            return true;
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
                nextKey,
                effectiveKeyboard));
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
            host.ScrollStates.UpdateHoveredThumb(next.HoveredComponentId, next.HoveredStableKey, host);
            MarkIfValid(host, prev.HoveredComponentId);
            MarkIfValid(host, next.HoveredComponentId);
        }

        if (prev.PressedComponentId != next.PressedComponentId || prev.PressedStableKey != next.PressedStableKey)
        {
            MarkIfValid(host, prev.PressedComponentId);
            MarkIfValid(host, next.PressedComponentId);
        }

        if (prev.FocusedComponentId != next.FocusedComponentId ||
            prev.FocusedStableKey != next.FocusedStableKey ||
            prev.IsKeyboardFocus != next.IsKeyboardFocus)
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
        public bool SavedFocusWasKeyboard;
    }

    [InlineArray(MaxFocusTrapDepth)]
    private struct FocusTrapStack
    {
        private FocusTrapEntry _element0;
    }
}
