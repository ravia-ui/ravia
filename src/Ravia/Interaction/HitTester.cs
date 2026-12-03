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
/// Pure C#, zero-GC, clip-aware, overlay-aware, transform-aware pointer hit-tester operating directly over
/// <see cref="FrameArena.ActiveNodes"/>, <see cref="FrameArena.ActiveLayoutBoxes"/>, and <see cref="FrameArena.ActiveVisualEffects"/>.
/// </summary>
public static partial class HitTester
{
    private const int MaxOverlayQueue = 32;

    /// <summary>
    /// Performs a two-pass iterative painter-order DFS hit-test matching <c>ravia_native</c>'s
    /// independent X/Y axis inner padding-box clipping, <see cref="VisualEffect"/> transforms/opacity culling,
    /// and Pass-2 <see cref="StyleFlags.OverlayPortal"/> layering (with <see cref="StyleFlags.OverlayOccludesPointer"/> blocking base hits underneath).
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
            arena.ActiveVisualEffects,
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
            ReadOnlySpan<VisualEffect>.Empty,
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
        bool hasOverlays) =>
        HitTest(
            nodes,
            layoutBoxes,
            ReadOnlySpan<VisualEffect>.Empty,
            rootNodeIndex,
            viewportWidth,
            viewportHeight,
            logicalX,
            logicalY,
            requiredFlags,
            hasOverlays);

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
        ReadOnlySpan<VisualEffect> visualEffects = arena.ActiveVisualEffects;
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
            visualEffects,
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
                visualEffects,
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
    /// Collects matching event-bound nodes (<see cref="ElementNode.ComponentId"/> != 0 and
    /// <see cref="ElementNode.EventSlotId"/> != 0) along the hit chain ordered innermost-to-outermost,
    /// respecting clips, <see cref="VisualEffect"/> transforms, and Pass-2 overlay occlusion (0 B GC).
    /// When <paramref name="startNodeIndex"/> is specified (e.g., an active non-dismissible focus trap),
    /// hits are confined strictly to that subtree.
    /// </summary>
    public static int HitTestEventSlotChain(
        FrameArena arena,
        float logicalX,
        float logicalY,
        Span<HitTestMatch> outChain,
        uint startNodeIndex = ElementNode.NoneIndex)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (outChain.IsEmpty ||
            !float.IsFinite(logicalX) ||
            !float.IsFinite(logicalY) ||
            arena.NodeCount == 0 ||
            arena.RootNodeIndex >= arena.NodeCount)
        {
            return 0;
        }

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> layoutBoxes = arena.ActiveLayoutBoxes;
        ReadOnlySpan<VisualEffect> visualEffects = arena.ActiveVisualEffects;
        var rootClip = new ClipRect(0f, 0f, MathF.Max(0f, arena.LogicalWidth), MathF.Max(0f, arena.LogicalHeight));
        if (!rootClip.Contains(logicalX, logicalY))
        {
            return 0;
        }

        bool confined = startNodeIndex != ElementNode.NoneIndex;
        uint walkRoot = confined ? startNodeIndex : arena.RootNodeIndex;
        if (walkRoot >= (uint)nodes.Length)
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
            visualEffects,
            walkRoot,
            rootClip,
            logicalX,
            logicalY,
            InteractionFlags.None,
            arena.HasOverlays,
            allowRootOverlay: confined,
            followRootSiblings: !confined,
            ref overlays,
            ref overlayCount,
            ref forwardMatches,
            ref matchCount,
            matchAnyEventSlot: true);

        for (int i = 0; i < overlayCount; i++)
        {
            WalkChainSubtree(
                nodes,
                layoutBoxes,
                visualEffects,
                overlays[i],
                rootClip,
                logicalX,
                logicalY,
                InteractionFlags.None,
                hasOverlays: true,
                allowRootOverlay: true,
                followRootSiblings: false,
                ref overlays,
                ref overlayCount,
                ref forwardMatches,
                ref matchCount,
                matchAnyEventSlot: true);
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
        bool requireEventSlot = false) =>
        TryFindTopmostOverlay(
            nodes,
            ReadOnlySpan<LayoutBox>.Empty,
            ReadOnlySpan<VisualEffect>.Empty,
            rootNodeIndex,
            requiredOverlayFlags,
            out match,
            requireEventSlot);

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
    /// inside <paramref name="overlayNodeIndex"/>'s transformed bounds, any visible nested overlay inside
    /// it, or its anchor node's transformed bounds (culling invisible or zero-scale targets).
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
        ReadOnlySpan<VisualEffect> effects = arena.ActiveVisualEffects;
        if (overlayNodeIndex >= (uint)nodes.Length || overlayNodeIndex >= (uint)boxes.Length)
        {
            return false;
        }

        if (!TryResolveNodeTransform(nodes, boxes, effects, arena.RootNodeIndex, overlayNodeIndex, out Transform2D overlayTransform))
        {
            return false;
        }

        if (TransformedBoxContains(in boxes[(int)overlayNodeIndex], in overlayTransform, logicalX, logicalY))
        {
            return true;
        }

        uint anchorIdx = nodes[(int)overlayNodeIndex].OverlayAnchorIndex;
        if (anchorIdx != ElementNode.NoneIndex && anchorIdx < (uint)boxes.Length)
        {
            if (TryResolveNodeTransform(nodes, boxes, effects, arena.RootNodeIndex, anchorIdx, out Transform2D anchorTransform) &&
                TransformedBoxContains(in boxes[(int)anchorIdx], in anchorTransform, logicalX, logicalY, nodes[(int)anchorIdx].Kind == ElementKind.NativeHost))
            {
                return true;
            }
        }

        // Check any visible nested overlays hosted inside this overlay subtree.
        OverlayQueue nested = default;
        int nestedCount = 0;
        uint firstChild = nodes[(int)overlayNodeIndex].FirstChildIndex;
        if (firstChild != ElementNode.NoneIndex)
        {
            CollectOverlaysInOrder(nodes, boxes, effects, firstChild, followRootSiblings: true, ref nested, ref nestedCount);
            for (int i = 0; i < nestedCount; i++)
            {
                uint nestedIdx = nested[i];
                Transform2D nestedTransform = effects.IsEmpty
                    ? Transform2D.Identity
                    : Transform2D.Identity.ComposeNode(in nodes[(int)nestedIdx], in boxes[(int)nestedIdx], effects);
                if (TransformedBoxContains(in boxes[(int)nestedIdx], in nestedTransform, logicalX, logicalY))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Returns <c>true</c> when (<paramref name="logicalX"/>, <paramref name="logicalY"/>) lies inside the
    /// visible, unclipped, non-occluded bounds of the node matching (<paramref name="componentId"/>,
    /// <paramref name="stableKey"/>) (0 B GC).
    /// </summary>
    public static bool IsPointInsideClippedNode(
        FrameArena arena,
        uint componentId,
        uint stableKey,
        float logicalX,
        float logicalY)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (componentId == 0 ||
            stableKey == 0 ||
            !float.IsFinite(logicalX) ||
            !float.IsFinite(logicalY) ||
            arena.NodeCount == 0 ||
            arena.RootNodeIndex >= arena.NodeCount)
        {
            return false;
        }

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> layoutBoxes = arena.ActiveLayoutBoxes;
        ReadOnlySpan<VisualEffect> visualEffects = arena.ActiveVisualEffects;
        if (layoutBoxes.Length < nodes.Length)
        {
            return false;
        }

        var rootClip = new ClipRect(0f, 0f, MathF.Max(0f, arena.LogicalWidth), MathF.Max(0f, arena.LogicalHeight));
        if (!rootClip.Contains(logicalX, logicalY))
        {
            return false;
        }

        OverlayQueue overlays = default;
        int overlayCount = 0;
        bool matched = WalkClippedNodeSubtree(
            nodes,
            layoutBoxes,
            visualEffects,
            arena.RootNodeIndex,
            in rootClip,
            componentId,
            stableKey,
            logicalX,
            logicalY,
            allowRootOverlay: false,
            followRootSiblings: true,
            ref overlays,
            ref overlayCount);

        for (int i = 0; i < overlayCount; i++)
        {
            uint ovIdx = overlays[i];
            if (ovIdx >= (uint)nodes.Length)
            {
                continue;
            }

            ref readonly ElementNode ovNode = ref nodes[(int)ovIdx];
            bool occludes = (ovNode.Style.Flags & StyleFlags.OverlayOccludesPointer) != 0;
            Transform2D ovTransform = visualEffects.IsEmpty
                ? Transform2D.Identity
                : Transform2D.Identity.ComposeNode(in ovNode, in layoutBoxes[(int)ovIdx], visualEffects);
            if (occludes &&
                !(ovTransform.IsInvisible || ovTransform.IsCollapsed) &&
                TransformedBoxContains(in layoutBoxes[(int)ovIdx], in ovTransform, logicalX, logicalY))
            {
                matched = false;
            }

            if (WalkClippedNodeSubtree(
                nodes,
                layoutBoxes,
                visualEffects,
                ovIdx,
                in rootClip,
                componentId,
                stableKey,
                logicalX,
                logicalY,
                allowRootOverlay: true,
                followRootSiblings: false,
                ref overlays,
                ref overlayCount))
            {
                matched = true;
            }
        }

        return matched;
    }

    private static bool WalkClippedNodeSubtree(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> layoutBoxes,
        ReadOnlySpan<VisualEffect> visualEffects,
        uint startNodeIndex,
        in ClipRect initialClip,
        uint componentId,
        uint stableKey,
        float logicalX,
        float logicalY,
        bool allowRootOverlay,
        bool followRootSiblings,
        ref OverlayQueue overlays,
        ref int overlayCount)
    {
        if (startNodeIndex >= (uint)nodes.Length)
        {
            return false;
        }

        HitTestStack stack = default;
        int depth = 0;
        stack[depth++] = new TraversalFrame(startNodeIndex, initialClip, Transform2D.Identity, clippedOut: false, isRootFrame: true);
        bool matched = false;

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
            bool isRootFrame = frame.IsRootFrame;
            ClipRect parentClip = frame.Clip;
            Transform2D parentTransform = frame.Transform;
            frame.CurrentNodeIndex = isRootFrame && !followRootSiblings ? ElementNode.NoneIndex : node.NextSiblingIndex;
            frame.IsRootFrame = false;

            if ((node.Style.Flags & StyleFlags.DisplayNone) != 0)
            {
                continue;
            }

            if ((node.Style.Flags & StyleFlags.OverlayPortal) != 0 && !(isRootFrame && allowRootOverlay))
            {
                if (overlayCount < MaxOverlayQueue)
                {
                    overlays[overlayCount++] = nodeIdx;
                }

                continue;
            }

            ref readonly LayoutBox box = ref layoutBoxes[(int)nodeIdx];
            Transform2D nodeTransform = visualEffects.IsEmpty
                ? parentTransform
                : parentTransform.ComposeNode(in node, in box, visualEffects);
            if (nodeTransform.IsInvisible || nodeTransform.IsCollapsed)
            {
                continue;
            }

            bool insideNode = parentClip.Contains(logicalX, logicalY) &&
                TransformedBoxContains(in box, in nodeTransform, logicalX, logicalY);
            if (insideNode && node.ComponentId == componentId && node.StableKey == stableKey)
            {
                matched = true;
            }

            if (node.FirstChildIndex != ElementNode.NoneIndex && depth < FrameBuilder.MaxDepth + 1)
            {
                ClipRect childClip = ComputeContentClip(in parentClip, in node.Style, in box, in nodeTransform);
                if (childClip.Contains(logicalX, logicalY))
                {
                    stack[depth++] = new TraversalFrame(node.FirstChildIndex, childClip, nodeTransform, clippedOut: false, isRootFrame: false);
                }
                else
                {
                    CollectOverlaysInOrder(nodes, layoutBoxes, visualEffects, node.FirstChildIndex, followRootSiblings: true, ref overlays, ref overlayCount);
                }
            }
        }

        return matched;
    }

    private static bool HasValidBox(in LayoutBox box) =>
        box.Width > 0f && box.Height > 0f &&
        float.IsFinite(box.X) && float.IsFinite(box.Y) &&
        float.IsFinite(box.Width) && float.IsFinite(box.Height);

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
