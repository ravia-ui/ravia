namespace Ravia;

public sealed partial class InteractionController
{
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

        // Fall back to the first visible (non-DisplayNone) scrollable node in DFS order within searchRoot.
        if (TryScrollFirstVisibleScrollable(nodes, searchRoot, followRootSiblings: !hasFocusTrap, sign, host))
        {
            return true;
        }

        // When focus-trapped without an inner ScrollView, consume PageUp/PageDown so background never scrolls.
        return hasFocusTrap;
    }

    private static bool TryScrollFirstVisibleScrollable(
        ReadOnlySpan<ElementNode> nodes,
        uint startNodeIndex,
        bool followRootSiblings,
        float sign,
        ComponentHost host)
    {
        if (nodes.IsEmpty || startNodeIndex >= (uint)nodes.Length)
        {
            return false;
        }

        Span<uint> stack = stackalloc uint[FrameBuilder.MaxDepth + 4];
        int depth = 0;
        stack[depth++] = startNodeIndex;
        bool atRoot = true;

        while (depth > 0)
        {
            uint nodeIdx = stack[depth - 1];
            if (nodeIdx >= (uint)nodes.Length)
            {
                depth--;
                atRoot = false;
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)nodeIdx];
            stack[depth - 1] = atRoot && !followRootSiblings ? ElementNode.NoneIndex : node.NextSiblingIndex;
            atRoot = false;

            if ((node.Style.Flags & StyleFlags.DisplayNone) != 0)
            {
                continue;
            }

            if ((node.InteractionFlags & InteractionFlags.Scrollable) != 0 &&
                node.ComponentId != 0 &&
                node.StableKey != 0 &&
                host.ScrollStates.ScrollByPage(node.ComponentId, node.StableKey, sign, host))
            {
                return true;
            }

            if (node.FirstChildIndex != ElementNode.NoneIndex && depth < stack.Length)
            {
                stack[depth++] = node.FirstChildIndex;
            }
        }

        return false;
    }
}
