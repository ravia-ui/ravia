using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Zero-GC result returned by <see cref="HitTester"/> and <see cref="FocusNavigator"/>.
/// </summary>
public readonly struct HitTestMatch : IEquatable<HitTestMatch>
{
    /// <summary>Sentinel value indicating no matching node was found.</summary>
    public static HitTestMatch None => default;

    /// <summary>Matched <see cref="ElementNode"/> index in the active <see cref="FrameArena"/>.</summary>
    public readonly uint NodeIndex;

    /// <summary>Owning <see cref="ComponentId.Value"/> of the matched node.</summary>
    public readonly uint ComponentId;

    /// <summary>Reconciliation <see cref="ElementNode.StableKey"/> of the matched node.</summary>
    public readonly uint StableKey;

    /// <summary>Component-local 1-based <see cref="ElementNode.EventSlotId"/> (or <c>0</c> if none).</summary>
    public readonly ushort EventSlotId;

    /// <summary>Capability flags recorded on the matched node.</summary>
    public readonly InteractionFlags Flags;

    /// <summary><c>true</c> when a matching node was found; otherwise <c>false</c>.</summary>
    public readonly bool Found;

    /// <summary>Creates a found <see cref="HitTestMatch"/>.</summary>
    public HitTestMatch(
        uint nodeIndex,
        uint componentId,
        uint stableKey,
        ushort eventSlotId,
        InteractionFlags flags)
    {
        NodeIndex = nodeIndex;
        ComponentId = componentId;
        StableKey = stableKey;
        EventSlotId = eventSlotId;
        Flags = flags;
        Found = true;
    }

    /// <inheritdoc />
    public bool Equals(HitTestMatch other) =>
        Found == other.Found &&
        NodeIndex == other.NodeIndex &&
        ComponentId == other.ComponentId &&
        StableKey == other.StableKey &&
        EventSlotId == other.EventSlotId &&
        Flags == other.Flags;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is HitTestMatch other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Found, NodeIndex, ComponentId, StableKey, EventSlotId, Flags);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(HitTestMatch left, HitTestMatch right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(HitTestMatch left, HitTestMatch right) => !left.Equals(right);
}

/// <summary>
/// Pure C#, zero-GC, clip-aware, overlay-aware pointer hit-tester operating directly over
/// <see cref="FrameArena.ActiveNodes"/> and <see cref="FrameArena.ActiveLayoutBoxes"/>.
/// </summary>
public static class HitTester
{
    private const int MaxOverlayQueue = 32;

    /// <summary>
    /// Performs a two-pass iterative painter-order DFS hit-test matching <c>ravia_native</c>'s
    /// independent X/Y axis inner padding-box clipping and Pass-2 <see cref="StyleFlags.OverlayPortal"/>
    /// layering (with <see cref="StyleFlags.OverlayOccludesPointer"/> blocking base hits underneath).
    /// </summary>
    public static HitTestMatch HitTest(
        FrameArena arena,
        float logicalX,
        float logicalY,
        InteractionFlags requiredFlags)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return HitTest(
            arena.ActiveNodes,
            arena.ActiveLayoutBoxes,
            arena.RootNodeIndex,
            arena.LogicalWidth,
            arena.LogicalHeight,
            logicalX,
            logicalY,
            requiredFlags,
            arena.HasOverlays);
    }

    /// <summary>
    /// Performs a zero-GC clip-aware hit-test over explicit node and layout spans.
    /// </summary>
    public static HitTestMatch HitTest(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> layoutBoxes,
        uint rootNodeIndex,
        float viewportWidth,
        float viewportHeight,
        float logicalX,
        float logicalY,
        InteractionFlags requiredFlags) =>
        HitTest(
            nodes,
            layoutBoxes,
            rootNodeIndex,
            viewportWidth,
            viewportHeight,
            logicalX,
            logicalY,
            requiredFlags,
            hasOverlays: ScanHasOverlays(nodes));

    /// <summary>
    /// Performs a zero-GC clip-aware and overlay-aware hit-test over explicit node and layout spans.
    /// </summary>
    public static HitTestMatch HitTest(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> layoutBoxes,
        uint rootNodeIndex,
        float viewportWidth,
        float viewportHeight,
        float logicalX,
        float logicalY,
        InteractionFlags requiredFlags,
        bool hasOverlays)
    {
        if (requiredFlags == InteractionFlags.None ||
            !float.IsFinite(logicalX) ||
            !float.IsFinite(logicalY) ||
            nodes.IsEmpty ||
            layoutBoxes.Length < nodes.Length ||
            rootNodeIndex >= (uint)nodes.Length)
        {
            return HitTestMatch.None;
        }

        var rootClip = new ClipRect(0f, 0f, MathF.Max(0f, viewportWidth), MathF.Max(0f, viewportHeight));
        if (!rootClip.Contains(logicalX, logicalY))
        {
            return HitTestMatch.None;
        }

        OverlayQueue overlays = default;
        int overlayCount = 0;
        HitTestMatch best = HitTestMatch.None;

        WalkSubtree(
            nodes,
            layoutBoxes,
            rootNodeIndex,
            rootClip,
            logicalX,
            logicalY,
            requiredFlags,
            hasOverlays,
            allowRootOverlay: false,
            followRootSiblings: true,
            ref overlays,
            ref overlayCount,
            ref best);

        // Pass 2: Drain collected `OverlayPortal` roots (including nested overlays) with full viewport clip.
        for (int i = 0; i < overlayCount; i++)
        {
            uint overlayIdx = overlays[i];
            WalkSubtree(
                nodes,
                layoutBoxes,
                overlayIdx,
                rootClip,
                logicalX,
                logicalY,
                requiredFlags,
                hasOverlays: true,
                allowRootOverlay: true,
                followRootSiblings: false,
                ref overlays,
                ref overlayCount,
                ref best);
        }

        return best;
    }

    /// <summary>
    /// Collects matching nodes along the hit chain ordered innermost-to-outermost (respecting
    /// <see cref="StyleFlags.OverlayOccludesPointer"/> so scrolling over a <c>&lt;Popover&gt;</c>
    /// does not leak into background scroll views).
    /// </summary>
    public static int HitTestChain(
        FrameArena arena,
        float logicalX,
        float logicalY,
        InteractionFlags requiredFlags,
        Span<HitTestMatch> outChain)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (outChain.IsEmpty ||
            requiredFlags == InteractionFlags.None ||
            !float.IsFinite(logicalX) ||
            !float.IsFinite(logicalY) ||
            arena.NodeCount == 0 ||
            arena.RootNodeIndex >= arena.NodeCount)
        {
            return 0;
        }

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> layoutBoxes = arena.ActiveLayoutBoxes;
        var rootClip = new ClipRect(0f, 0f, MathF.Max(0f, arena.LogicalWidth), MathF.Max(0f, arena.LogicalHeight));
        if (!rootClip.Contains(logicalX, logicalY))
        {
            return 0;
        }

        OverlayQueue overlays = default;
        int overlayCount = 0;
        ChainBuffer forwardMatches = default;
        int matchCount = 0;

        WalkChainSubtree(
            nodes,
            layoutBoxes,
            arena.RootNodeIndex,
            rootClip,
            logicalX,
            logicalY,
            requiredFlags,
            arena.HasOverlays,
            allowRootOverlay: false,
            followRootSiblings: true,
            ref overlays,
            ref overlayCount,
            ref forwardMatches,
            ref matchCount);

        for (int i = 0; i < overlayCount; i++)
        {
            WalkChainSubtree(
                nodes,
                layoutBoxes,
                overlays[i],
                rootClip,
                logicalX,
                logicalY,
                requiredFlags,
                hasOverlays: true,
                allowRootOverlay: true,
                followRootSiblings: false,
                ref overlays,
                ref overlayCount,
                ref forwardMatches,
                ref matchCount);
        }

        int written = 0;
        for (int i = matchCount - 1; i >= 0 && written < outChain.Length; i--)
        {
            outChain[written++] = forwardMatches[i];
        }

        return written;
    }

    /// <summary>
    /// Iteratively searches <paramref name="nodes"/> in pre-order DFS for the node matching
    /// (<paramref name="componentId"/>, <paramref name="stableKey"/>) with zero GC allocation.
    /// </summary>
    public static bool TryFindNodeByKey(
        ReadOnlySpan<ElementNode> nodes,
        uint rootNodeIndex,
        uint componentId,
        uint stableKey,
        out HitTestMatch match)
    {
        match = HitTestMatch.None;
        if (componentId == 0 || stableKey == 0 || nodes.IsEmpty || rootNodeIndex >= (uint)nodes.Length)
        {
            return false;
        }

        NodeIndexStack stack = default;
        int depth = 0;
        stack[depth++] = rootNodeIndex;

        while (depth > 0)
        {
            uint nodeIdx = stack[depth - 1];
            if (nodeIdx >= (uint)nodes.Length)
            {
                depth--;
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)nodeIdx];
            stack[depth - 1] = node.NextSiblingIndex;

            if ((node.Style.Flags & StyleFlags.DisplayNone) != 0)
            {
                continue;
            }

            if (node.ComponentId == componentId && node.StableKey == stableKey)
            {
                match = new HitTestMatch(nodeIdx, node.ComponentId, node.StableKey, node.EventSlotId, node.InteractionFlags);
                return true;
            }

            if (node.FirstChildIndex != ElementNode.NoneIndex && depth < FrameBuilder.MaxDepth + 1)
            {
                stack[depth++] = node.FirstChildIndex;
            }
        }

        return false;
    }

    /// <summary>
    /// Finds the topmost (last in Pass-2 DFS order) <see cref="StyleFlags.OverlayPortal"/> node carrying
    /// all flags in <paramref name="requiredOverlayFlags"/>.
    /// </summary>
    public static bool TryFindTopmostOverlay(
        ReadOnlySpan<ElementNode> nodes,
        uint rootNodeIndex,
        StyleFlags requiredOverlayFlags,
        out HitTestMatch match,
        bool requireEventSlot = false)
    {
        match = HitTestMatch.None;
        if (nodes.IsEmpty || rootNodeIndex >= (uint)nodes.Length)
        {
            return false;
        }

        OverlayQueue overlays = default;
        int overlayCount = 0;
        CollectOverlaysInOrder(nodes, rootNodeIndex, followRootSiblings: true, ref overlays, ref overlayCount);

        for (int i = 0; i < overlayCount; i++)
        {
            uint idx = overlays[i];
            ref readonly ElementNode node = ref nodes[(int)idx];
            if ((node.Style.Flags & requiredOverlayFlags) == requiredOverlayFlags &&
                (!requireEventSlot || (node.ComponentId != 0 && node.EventSlotId != 0)))
            {
                match = new HitTestMatch(idx, node.ComponentId, node.StableKey, node.EventSlotId, node.InteractionFlags);
            }
        }

        return match.Found;
    }

    /// <summary>
    /// Collects all <see cref="InteractionFlags.Scrollable"/> ancestors enclosing (or equal to)
    /// <paramref name="targetNodeIndex"/> within <paramref name="rootNodeIndex"/>, ordered innermost-to-outermost.
    /// </summary>
    public static int FindEnclosingScrollables(
        ReadOnlySpan<ElementNode> nodes,
        uint rootNodeIndex,
        uint targetNodeIndex,
        Span<HitTestMatch> results)
    {
        if (nodes.IsEmpty || results.IsEmpty || rootNodeIndex >= (uint)nodes.Length || targetNodeIndex >= (uint)nodes.Length)
        {
            return 0;
        }

        NodeIndexStack curStack = default;
        NodeIndexStack nextStack = default;
        int depth = 0;
        curStack[depth] = ElementNode.NoneIndex;
        nextStack[depth] = rootNodeIndex;
        depth++;

        while (depth > 0)
        {
            uint idx = nextStack[depth - 1];
            if (idx >= (uint)nodes.Length)
            {
                depth--;
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)idx];
            curStack[depth - 1] = idx;
            nextStack[depth - 1] = depth == 1 ? ElementNode.NoneIndex : node.NextSiblingIndex;

            if (idx == targetNodeIndex)
            {
                int found = 0;
                for (int d = depth - 1; d >= 0 && found < results.Length; d--)
                {
                    uint anc = curStack[d];
                    if (anc >= (uint)nodes.Length)
                    {
                        continue;
                    }

                    ref readonly ElementNode ancNode = ref nodes[(int)anc];
                    if ((ancNode.InteractionFlags & InteractionFlags.Scrollable) != 0 &&
                        ancNode.ComponentId != 0 &&
                        ancNode.StableKey != 0)
                    {
                        results[found++] = new HitTestMatch(anc, ancNode.ComponentId, ancNode.StableKey, ancNode.EventSlotId, ancNode.InteractionFlags);
                    }
                }

                return found;
            }

            if (node.FirstChildIndex != ElementNode.NoneIndex && depth < FrameBuilder.MaxDepth + 1)
            {
                curStack[depth] = ElementNode.NoneIndex;
                nextStack[depth] = node.FirstChildIndex;
                depth++;
            }
        }

        return 0;
    }

    /// <summary>Returns <c>true</c> if <paramref name="candidateIndex"/> is <paramref name="ancestorIndex"/> or one of its descendants.</summary>
    public static bool IsNodeDescendantOf(
        ReadOnlySpan<ElementNode> nodes,
        uint ancestorIndex,
        uint candidateIndex)
    {
        if (nodes.IsEmpty || ancestorIndex >= (uint)nodes.Length || candidateIndex >= (uint)nodes.Length)
        {
            return false;
        }

        if (ancestorIndex == candidateIndex)
        {
            return true;
        }

        NodeIndexStack stack = default;
        int depth = 0;
        uint firstChild = nodes[(int)ancestorIndex].FirstChildIndex;
        if (firstChild == ElementNode.NoneIndex)
        {
            return false;
        }

        stack[depth++] = firstChild;
        while (depth > 0)
        {
            uint idx = stack[depth - 1];
            if (idx >= (uint)nodes.Length)
            {
                depth--;
                continue;
            }

            if (idx == candidateIndex)
            {
                return true;
            }

            ref readonly ElementNode node = ref nodes[(int)idx];
            stack[depth - 1] = node.NextSiblingIndex;
            if (node.FirstChildIndex != ElementNode.NoneIndex && depth < FrameBuilder.MaxDepth + 1)
            {
                stack[depth++] = node.FirstChildIndex;
            }
        }

        return false;
    }

    /// <summary>
    /// Checks geometrically whether (<paramref name="logicalX"/>, <paramref name="logicalY"/>) lies
    /// inside <paramref name="overlayNodeIndex"/>'s <see cref="LayoutBox"/>, any nested overlay inside
    /// it, or its anchor node's <see cref="LayoutBox"/>.
    /// </summary>
    public static bool IsPointInsideOverlayOrAnchor(
        FrameArena arena,
        uint overlayNodeIndex,
        float logicalX,
        float logicalY)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        if (overlayNodeIndex >= (uint)nodes.Length || overlayNodeIndex >= (uint)boxes.Length)
        {
            return false;
        }

        if (BoxContains(in boxes[(int)overlayNodeIndex], logicalX, logicalY))
        {
            return true;
        }

        uint anchorIdx = nodes[(int)overlayNodeIndex].OverlayAnchorIndex;
        if (anchorIdx != ElementNode.NoneIndex &&
            anchorIdx < (uint)boxes.Length &&
            BoxContains(in boxes[(int)anchorIdx], logicalX, logicalY))
        {
            return true;
        }

        // Check any nested overlays hosted inside this overlay subtree.
        OverlayQueue nested = default;
        int nestedCount = 0;
        uint firstChild = nodes[(int)overlayNodeIndex].FirstChildIndex;
        if (firstChild != ElementNode.NoneIndex)
        {
            CollectOverlaysInOrder(nodes, firstChild, followRootSiblings: true, ref nested, ref nestedCount);
            for (int i = 0; i < nestedCount; i++)
            {
                if (BoxContains(in boxes[(int)nested[i]], logicalX, logicalY))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void WalkSubtree(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> layoutBoxes,
        uint startNodeIndex,
        ClipRect initialClip,
        float logicalX,
        float logicalY,
        InteractionFlags requiredFlags,
        bool hasOverlays,
        bool allowRootOverlay,
        bool followRootSiblings,
        ref OverlayQueue overlays,
        ref int overlayCount,
        ref HitTestMatch best)
    {
        HitTestStack stack = default;
        int depth = 0;
        stack[depth++] = new TraversalFrame(startNodeIndex, initialClip, clippedOut: false, isRootFrame: true);

        while (depth > 0)
        {
            ref TraversalFrame frame = ref stack[depth - 1];
            uint nodeIdx = frame.CurrentNodeIndex;
            if (nodeIdx >= (uint)nodes.Length)
            {
                depth--;
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)nodeIdx];
            ref readonly LayoutBox box = ref layoutBoxes[(int)nodeIdx];
            ClipRect incomingClip = frame.Clip;
            bool clippedOut = frame.ClippedOut;
            bool isRootFrame = frame.IsRootFrame;

            frame.CurrentNodeIndex = isRootFrame && !followRootSiblings
                ? ElementNode.NoneIndex
                : node.NextSiblingIndex;
            frame.IsRootFrame = false;

            if ((node.Style.Flags & StyleFlags.DisplayNone) != 0)
            {
                continue;
            }

            bool isOverlayPortal = (node.Style.Flags & StyleFlags.OverlayPortal) != 0;
            if (isOverlayPortal && !(isRootFrame && allowRootOverlay))
            {
                if (overlayCount < MaxOverlayQueue)
                {
                    overlays[overlayCount++] = nodeIdx;
                }

                continue;
            }

            if (!clippedOut && HasValidBox(in box))
            {
                var outerBox = new ClipRect(box.X, box.Y, box.X + box.Width, box.Y + box.Height);
                ClipRect selfRect = incomingClip.Intersect(in outerBox);
                bool insideSelf = selfRect.Contains(logicalX, logicalY);

                // Interactive overlays (<Popover>) occlude all Pass-1 hits underneath their bounds.
                if (isRootFrame && allowRootOverlay && insideSelf &&
                    (node.Style.Flags & StyleFlags.OverlayOccludesPointer) != 0)
                {
                    best = HitTestMatch.None;
                }

                if (insideSelf &&
                    (node.InteractionFlags & requiredFlags) != 0 &&
                    node.ComponentId != 0 &&
                    node.StableKey != 0)
                {
                    best = new HitTestMatch(nodeIdx, node.ComponentId, node.StableKey, node.EventSlotId, node.InteractionFlags);
                }
            }

            if (node.FirstChildIndex != ElementNode.NoneIndex && depth < FrameBuilder.MaxDepth + 1)
            {
                ClipRect contentClip = ComputeContentClip(in incomingClip, in node.Style, in box);
                bool childClippedOut = clippedOut || !contentClip.Contains(logicalX, logicalY);
                if (!childClippedOut || hasOverlays)
                {
                    stack[depth++] = new TraversalFrame(node.FirstChildIndex, contentClip, childClippedOut, isRootFrame: false);
                }
            }
        }
    }

    private static void WalkChainSubtree(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> layoutBoxes,
        uint startNodeIndex,
        ClipRect initialClip,
        float logicalX,
        float logicalY,
        InteractionFlags requiredFlags,
        bool hasOverlays,
        bool allowRootOverlay,
        bool followRootSiblings,
        ref OverlayQueue overlays,
        ref int overlayCount,
        ref ChainBuffer matches,
        ref int matchCount)
    {
        HitTestStack stack = default;
        int depth = 0;
        stack[depth++] = new TraversalFrame(startNodeIndex, initialClip, clippedOut: false, isRootFrame: true);

        while (depth > 0)
        {
            ref TraversalFrame frame = ref stack[depth - 1];
            uint nodeIdx = frame.CurrentNodeIndex;
            if (nodeIdx >= (uint)nodes.Length)
            {
                depth--;
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)nodeIdx];
            ref readonly LayoutBox box = ref layoutBoxes[(int)nodeIdx];
            ClipRect incomingClip = frame.Clip;
            bool clippedOut = frame.ClippedOut;
            bool isRootFrame = frame.IsRootFrame;

            frame.CurrentNodeIndex = isRootFrame && !followRootSiblings
                ? ElementNode.NoneIndex
                : node.NextSiblingIndex;
            frame.IsRootFrame = false;

            if ((node.Style.Flags & StyleFlags.DisplayNone) != 0)
            {
                continue;
            }

            bool isOverlayPortal = (node.Style.Flags & StyleFlags.OverlayPortal) != 0;
            if (isOverlayPortal && !(isRootFrame && allowRootOverlay))
            {
                if (overlayCount < MaxOverlayQueue)
                {
                    overlays[overlayCount++] = nodeIdx;
                }

                continue;
            }

            if (!clippedOut && HasValidBox(in box))
            {
                var outerBox = new ClipRect(box.X, box.Y, box.X + box.Width, box.Y + box.Height);
                ClipRect selfRect = incomingClip.Intersect(in outerBox);
                bool insideSelf = selfRect.Contains(logicalX, logicalY);

                if (isRootFrame && allowRootOverlay && insideSelf &&
                    (node.Style.Flags & StyleFlags.OverlayOccludesPointer) != 0)
                {
                    matchCount = 0;
                }

                if (insideSelf &&
                    (node.InteractionFlags & requiredFlags) != 0 &&
                    node.ComponentId != 0 &&
                    node.StableKey != 0 &&
                    matchCount < MaxOverlayQueue)
                {
                    matches[matchCount++] = new HitTestMatch(nodeIdx, node.ComponentId, node.StableKey, node.EventSlotId, node.InteractionFlags);
                }
            }

            if (node.FirstChildIndex != ElementNode.NoneIndex && depth < FrameBuilder.MaxDepth + 1)
            {
                ClipRect contentClip = ComputeContentClip(in incomingClip, in node.Style, in box);
                bool childClippedOut = clippedOut || !contentClip.Contains(logicalX, logicalY);
                if (!childClippedOut || hasOverlays)
                {
                    stack[depth++] = new TraversalFrame(node.FirstChildIndex, contentClip, childClippedOut, isRootFrame: false);
                }
            }
        }
    }

    private static void CollectOverlaysInOrder(
        ReadOnlySpan<ElementNode> nodes,
        uint startNodeIndex,
        bool followRootSiblings,
        ref OverlayQueue overlays,
        ref int overlayCount)
    {
        CollectFromNode(nodes, startNodeIndex, allowRootOverlay: false, followRootSiblings, ref overlays, ref overlayCount);
        for (int i = 0; i < overlayCount; i++)
        {
            uint ovIdx = overlays[i];
            uint child = nodes[(int)ovIdx].FirstChildIndex;
            if (child != ElementNode.NoneIndex)
            {
                CollectFromNode(nodes, child, allowRootOverlay: false, followRootSiblings: true, ref overlays, ref overlayCount);
            }
        }
    }

    private static void CollectFromNode(
        ReadOnlySpan<ElementNode> nodes,
        uint startNodeIndex,
        bool allowRootOverlay,
        bool followRootSiblings,
        ref OverlayQueue overlays,
        ref int overlayCount)
    {
        NodeIndexStack stack = default;
        int depth = 0;
        stack[depth++] = startNodeIndex;
        bool isRoot = true;

        while (depth > 0)
        {
            uint nodeIdx = stack[depth - 1];
            if (nodeIdx >= (uint)nodes.Length)
            {
                depth--;
                isRoot = false;
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)nodeIdx];
            stack[depth - 1] = isRoot && !followRootSiblings ? ElementNode.NoneIndex : node.NextSiblingIndex;
            bool curIsRoot = isRoot;
            isRoot = false;

            if ((node.Style.Flags & StyleFlags.DisplayNone) != 0)
            {
                continue;
            }

            if ((node.Style.Flags & StyleFlags.OverlayPortal) != 0 && !(curIsRoot && allowRootOverlay))
            {
                if (overlayCount < MaxOverlayQueue)
                {
                    overlays[overlayCount++] = nodeIdx;
                }

                continue;
            }

            if (node.FirstChildIndex != ElementNode.NoneIndex && depth < FrameBuilder.MaxDepth + 1)
            {
                stack[depth++] = node.FirstChildIndex;
            }
        }
    }

    private static ClipRect ComputeContentClip(in ClipRect incoming, in Style style, in LayoutBox box)
    {
        bool clipX = style.EffectiveOverflowX != OverflowMode.Visible;
        bool clipY = style.EffectiveOverflowY != OverflowMode.Visible;
        if (!clipX && !clipY)
        {
            return incoming;
        }

        float border = float.IsFinite(style.BorderWidth) && style.BorderWidth > 0f ? style.BorderWidth : 0f;
        float minX = incoming.MinX;
        float maxX = incoming.MaxX;
        float minY = incoming.MinY;
        float maxY = incoming.MaxY;

        if (clipX)
        {
            float left = box.X + border;
            float right = MathF.Max(left, box.X + box.Width - border);
            minX = MathF.Max(minX, left);
            maxX = MathF.Max(minX, MathF.Min(maxX, right));
        }

        if (clipY)
        {
            float top = box.Y + border;
            float bottom = MathF.Max(top, box.Y + box.Height - border);
            minY = MathF.Max(minY, top);
            maxY = MathF.Max(minY, MathF.Min(maxY, bottom));
        }

        return new ClipRect(minX, minY, maxX, maxY);
    }

    private static bool HasValidBox(in LayoutBox box) =>
        box.Width > 0f && box.Height > 0f &&
        float.IsFinite(box.X) && float.IsFinite(box.Y) &&
        float.IsFinite(box.Width) && float.IsFinite(box.Height);

    private static bool BoxContains(in LayoutBox box, float x, float y) =>
        HasValidBox(in box) &&
        x >= box.X && x < box.X + box.Width &&
        y >= box.Y && y < box.Y + box.Height;

    private static bool ScanHasOverlays(ReadOnlySpan<ElementNode> nodes)
    {
        for (int i = 0; i < nodes.Length; i++)
        {
            if ((nodes[i].Style.Flags & StyleFlags.OverlayPortal) != 0)
            {
                return true;
            }
        }

        return false;
    }

    private readonly struct ClipRect
    {
        public readonly float MinX;
        public readonly float MinY;
        public readonly float MaxX;
        public readonly float MaxY;

        public ClipRect(float minX, float minY, float maxX, float maxY)
        {
            MinX = minX;
            MinY = minY;
            MaxX = maxX;
            MaxY = maxY;
        }

        public bool Contains(float x, float y) =>
            MaxX > MinX && MaxY > MinY &&
            x >= MinX && x < MaxX &&
            y >= MinY && y < MaxY;

        public ClipRect Intersect(in ClipRect other)
        {
            float minX = MathF.Max(MinX, other.MinX);
            float minY = MathF.Max(MinY, other.MinY);
            float maxX = MathF.Max(minX, MathF.Min(MaxX, other.MaxX));
            float maxY = MathF.Max(minY, MathF.Min(MaxY, other.MaxY));
            return new ClipRect(minX, minY, maxX, maxY);
        }
    }

    private struct TraversalFrame
    {
        public uint CurrentNodeIndex;
        public ClipRect Clip;
        public bool ClippedOut;
        public bool IsRootFrame;

        public TraversalFrame(uint currentNodeIndex, ClipRect clip, bool clippedOut, bool isRootFrame)
        {
            CurrentNodeIndex = currentNodeIndex;
            Clip = clip;
            ClippedOut = clippedOut;
            IsRootFrame = isRootFrame;
        }
    }

    [InlineArray(FrameBuilder.MaxDepth + 1)]
    private struct HitTestStack
    {
        private TraversalFrame _element0;
    }

    [InlineArray(FrameBuilder.MaxDepth + 1)]
    private struct NodeIndexStack
    {
        private uint _element0;
    }

    [InlineArray(MaxOverlayQueue)]
    private struct OverlayQueue
    {
        private uint _element0;
    }

    [InlineArray(MaxOverlayQueue)]
    private struct ChainBuffer
    {
        private HitTestMatch _element0;
    }
}
