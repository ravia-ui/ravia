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
        _attachedHost = host;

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

    /// <summary>
    /// Pre-<c>HandleKeyDown</c> <c>Tab</c> / <c>Shift+Tab</c> trap for inline <c>&lt;FocusScope Trap="true"&gt;</c>
    /// containers (0 B GC). Yields automatically when a topmost <see cref="StyleFlags.OverlayFocusTrap"/> modal overlay
    /// is active so modal dialogs keep priority.
    /// </summary>
    public bool TryHandleTrappedScopeTab(FrameArena arena, ComponentHost host, KeyModifiers modifiers)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);

        if ((modifiers & ~KeyModifiers.Shift) != KeyModifiers.None ||
            host.AccessibilityMetadata.FocusScopeCount == 0)
        {
            return false;
        }

        // Topmost modal OverlayFocusTrap takes precedence over inline <FocusScope Trap="true">.
        if (arena.HasOverlays && HitTester.TryFindTopmostOverlay(
            arena,
            StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap,
            out _))
        {
            return false;
        }

        if (!TryFindEnclosingFocusScope(
            arena,
            host.AccessibilityMetadata,
            _snapshot.FocusedComponentId,
            _snapshot.FocusedStableKey,
            FocusScopeMode.Trap,
            out uint scopeRootIdx,
            out _))
        {
            return false;
        }

        bool reverse = (modifiers & KeyModifiers.Shift) != 0;
        HitTestMatch next = FocusNavigator.StepFocusInSubtree(
            arena.ActiveNodes,
            scopeRootIdx,
            _snapshot.FocusedComponentId,
            _snapshot.FocusedStableKey,
            reverse,
            host.AccessibilityMetadata);

        if (!next.Found)
        {
            // Confine Tab strictly inside the trapped scope even if 0 focusable descendants exist.
            return true;
        }

        _ = ApplyFocusTarget(
            host,
            next.ComponentId,
            next.StableKey,
            next.EventSlotId,
            next.NodeIndex,
            modifiers,
            isKeyboardFocus: true);
        return true;
    }

    /// <summary>
    /// Post-<c>HandleKeyDown</c> 2D directional arrow-key (<c>Up</c>/<c>Down</c>/<c>Left</c>/<c>Right</c>)
    /// focus traversal inside an enclosing <c>&lt;FocusScope Directional2D="true"&gt;</c> (0 B GC).
    /// Honors active <see cref="StyleFlags.OverlayFocusTrap"/> boundaries and excludes disabled nodes.
    /// </summary>
    public bool TryHandleDirectionalFocus(FrameArena arena, ComponentHost host, KeyCode key)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(host);

        FocusDirection direction;
        switch (key)
        {
            case KeyCode.Up:
                direction = FocusDirection.Up;
                break;
            case KeyCode.Down:
                direction = FocusDirection.Down;
                break;
            case KeyCode.Left:
                direction = FocusDirection.Left;
                break;
            case KeyCode.Right:
                direction = FocusDirection.Right;
                break;
            default:
                return false;
        }

        if (host.AccessibilityMetadata.FocusScopeCount == 0)
        {
            return false;
        }

        uint searchRoot = arena.RootNodeIndex;
        if (arena.HasOverlays && HitTester.TryFindTopmostOverlay(
            arena,
            StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap,
            out HitTestMatch trapOverlay))
        {
            searchRoot = trapOverlay.NodeIndex;
        }

        if (!TryFindEnclosingFocusScope(
            arena,
            host.AccessibilityMetadata,
            _snapshot.FocusedComponentId,
            _snapshot.FocusedStableKey,
            FocusScopeMode.Directional2D,
            out uint scopeRootIdx,
            out FocusScopeMode scopeMode,
            searchRoot))
        {
            return false;
        }

        bool wrap = (scopeMode & FocusScopeMode.Wrap) != 0;
        HitTestMatch next = FocusNavigator.StepFocusDirectional(
            arena,
            scopeRootIdx,
            _snapshot.FocusedComponentId,
            _snapshot.FocusedStableKey,
            direction,
            wrap,
            host.AccessibilityMetadata);

        if (!next.Found)
        {
            return false;
        }

        _ = ApplyFocusTarget(
            host,
            next.ComponentId,
            next.StableKey,
            next.EventSlotId,
            next.NodeIndex,
            KeyModifiers.None,
            isKeyboardFocus: true);
        return true;
    }

    private static bool TryFindEnclosingFocusScope(
        FrameArena arena,
        AccessibilityMetadataTable metadata,
        uint focusedCompId,
        uint focusedStableKey,
        FocusScopeMode requiredFlag,
        out uint scopeRootIndex,
        out FocusScopeMode scopeMode,
        uint searchRoot = ElementNode.NoneIndex)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        uint root = searchRoot != ElementNode.NoneIndex ? searchRoot : arena.RootNodeIndex;
        if (nodes.IsEmpty || root >= (uint)nodes.Length)
        {
            scopeRootIndex = ElementNode.NoneIndex;
            scopeMode = FocusScopeMode.None;
            return false;
        }

        bool hasFocus = focusedCompId != 0 && focusedStableKey != 0;

        // Iterative zero-GC DFS tracking the active ancestor scope stack.
        ScopeFrameStack stack = default;
        int depth = 0;
        stack[depth++] = new ScopeFrame
        {
            NodeIndex = root,
            EnclosingScopeIdx = ElementNode.NoneIndex,
            EnclosingScopeMode = FocusScopeMode.None,
            AtRoot = true,
        };

        uint firstMatchingScope = ElementNode.NoneIndex;
        FocusScopeMode firstMatchingMode = FocusScopeMode.None;

        while (depth > 0)
        {
            ref ScopeFrame top = ref stack[depth - 1];
            uint nodeIdx = top.NodeIndex;
            uint parentScopeIdx = top.EnclosingScopeIdx;
            FocusScopeMode parentScopeMode = top.EnclosingScopeMode;
            bool atRoot = top.AtRoot;

            if (nodeIdx >= (uint)nodes.Length)
            {
                depth--;
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)nodeIdx];
            top.NodeIndex = atRoot ? ElementNode.NoneIndex : node.NextSiblingIndex;
            top.AtRoot = false;

            if ((node.Style.Flags & StyleFlags.DisplayNone) != 0)
            {
                continue;
            }

            uint currentScopeIdx = parentScopeIdx;
            FocusScopeMode currentScopeMode = parentScopeMode;
            if (metadata.TryGetFocusScopeForNode(nodeIdx, out FocusScopeMode nodeMode) &&
                (nodeMode & requiredFlag) != 0)
            {
                currentScopeIdx = nodeIdx;
                currentScopeMode = nodeMode;
                if (firstMatchingScope == ElementNode.NoneIndex)
                {
                    firstMatchingScope = nodeIdx;
                    firstMatchingMode = nodeMode;
                }
            }

            if (hasFocus && node.ComponentId == focusedCompId && node.StableKey == focusedStableKey)
            {
                if (currentScopeIdx != ElementNode.NoneIndex)
                {
                    scopeRootIndex = currentScopeIdx;
                    scopeMode = currentScopeMode;
                    return true;
                }

                // Focused element is outside any matching scope.
                scopeRootIndex = ElementNode.NoneIndex;
                scopeMode = FocusScopeMode.None;
                return false;
            }

            if (node.FirstChildIndex != ElementNode.NoneIndex && depth < FrameBuilder.MaxDepth + 1)
            {
                stack[depth++] = new ScopeFrame
                {
                    NodeIndex = node.FirstChildIndex,
                    EnclosingScopeIdx = currentScopeIdx,
                    EnclosingScopeMode = currentScopeMode,
                    AtRoot = false,
                };
            }
        }

        // If nothing is currently focused and we are looking for a Directional2D scope (not Trap),
        // allow arrows to enter the first matching Directional2D scope cleanly.
        if (!hasFocus && requiredFlag == FocusScopeMode.Directional2D && firstMatchingScope != ElementNode.NoneIndex)
        {
            scopeRootIndex = firstMatchingScope;
            scopeMode = firstMatchingMode;
            return true;
        }

        scopeRootIndex = ElementNode.NoneIndex;
        scopeMode = FocusScopeMode.None;
        return false;
    }

    private struct ScopeFrame
    {
        public uint NodeIndex;
        public uint EnclosingScopeIdx;
        public FocusScopeMode EnclosingScopeMode;
        public bool AtRoot;
    }

    [InlineArray(FrameBuilder.MaxDepth + 1)]
    private struct ScopeFrameStack
    {
        private ScopeFrame _element0;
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
