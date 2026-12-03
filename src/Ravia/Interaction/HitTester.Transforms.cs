using System.Runtime.CompilerServices;

namespace Ravia;

public static partial class HitTester
{
    /// <summary>
    /// Performs a zero-GC clip-aware, overlay-aware, and <see cref="VisualEffect"/> transform-aware
    /// hit-test over explicit node, layout, and visual-effect spans.
    /// </summary>
    public static HitTestMatch HitTest(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> layoutBoxes,
        ReadOnlySpan<VisualEffect> visualEffects,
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
            visualEffects,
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
                visualEffects,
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
    /// Finds the topmost (last in Pass-2 DFS order) visible <see cref="StyleFlags.OverlayPortal"/>
    /// node in <paramref name="arena"/> carrying all flags in <paramref name="requiredOverlayFlags"/>,
    /// culling overlays hidden by <c>DisplayNone</c>, <c>opacity &lt;= 0.001</c>, or zero scale.
    /// </summary>
    public static bool TryFindTopmostOverlay(
        FrameArena arena,
        StyleFlags requiredOverlayFlags,
        out HitTestMatch match,
        bool requireEventSlot = false,
        StyleFlags excludedOverlayFlags = StyleFlags.None)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return TryFindTopmostOverlay(
            arena.ActiveNodes,
            arena.ActiveLayoutBoxes,
            arena.ActiveVisualEffects,
            arena.RootNodeIndex,
            requiredOverlayFlags,
            out match,
            requireEventSlot,
            excludedOverlayFlags);
    }

    /// <summary>
    /// Finds the topmost visible <see cref="StyleFlags.OverlayPortal"/> node using explicit spans,
    /// culling overlays inside invisible or collapsed <see cref="VisualEffect"/> ancestors.
    /// </summary>
    public static bool TryFindTopmostOverlay(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> layoutBoxes,
        ReadOnlySpan<VisualEffect> visualEffects,
        uint rootNodeIndex,
        StyleFlags requiredOverlayFlags,
        out HitTestMatch match,
        bool requireEventSlot = false,
        StyleFlags excludedOverlayFlags = StyleFlags.None)
    {
        match = HitTestMatch.None;
        if (nodes.IsEmpty || rootNodeIndex >= (uint)nodes.Length)
        {
            return false;
        }

        OverlayQueue overlays = default;
        int overlayCount = 0;
        CollectOverlaysInOrder(nodes, layoutBoxes, visualEffects, rootNodeIndex, followRootSiblings: true, ref overlays, ref overlayCount);

        for (int i = 0; i < overlayCount; i++)
        {
            uint idx = overlays[i];
            ref readonly ElementNode node = ref nodes[(int)idx];
            if ((node.Style.Flags & requiredOverlayFlags) == requiredOverlayFlags &&
                (excludedOverlayFlags == StyleFlags.None || (node.Style.Flags & excludedOverlayFlags) == 0) &&
                (!requireEventSlot || (node.ComponentId != 0 && node.EventSlotId != 0)))
            {
                match = new HitTestMatch(idx, node.ComponentId, node.StableKey, node.EventSlotId, node.InteractionFlags);
            }
        }

        return match.Found;
    }

    /// <summary>
    /// Returns <c>true</c> when <paramref name="overlayNodeIndex"/> is reachable from the root without
    /// crossing a <c>DisplayNone</c>, <c>opacity &lt;= 0.001</c>, or zero-scale ancestor or self effect.
    /// </summary>
    public static bool IsOverlayVisible(FrameArena arena, uint overlayNodeIndex)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        if (nodes.IsEmpty || arena.RootNodeIndex >= (uint)nodes.Length || overlayNodeIndex >= (uint)nodes.Length)
        {
            return false;
        }

        OverlayQueue overlays = default;
        int overlayCount = 0;
        CollectOverlaysInOrder(
            nodes,
            arena.ActiveLayoutBoxes,
            arena.ActiveVisualEffects,
            arena.RootNodeIndex,
            followRootSiblings: true,
            ref overlays,
            ref overlayCount);

        for (int i = 0; i < overlayCount; i++)
        {
            if (overlays[i] == overlayNodeIndex)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns <c>true</c> when (<paramref name="logicalX"/>, <paramref name="logicalY"/>) lies inside
    /// the transformed bounds of any visible <see cref="StyleFlags.OverlayPortal"/> carrying
    /// <see cref="StyleFlags.OverlayOccludesPointer"/> (0 B GC).
    /// </summary>
    public static bool IsPointInOccludingOverlay(FrameArena arena, float logicalX, float logicalY)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        ReadOnlySpan<VisualEffect> effects = arena.ActiveVisualEffects;
        if (nodes.IsEmpty || arena.RootNodeIndex >= (uint)nodes.Length)
        {
            return false;
        }

        OverlayQueue overlays = default;
        int overlayCount = 0;
        CollectOverlaysInOrder(
            nodes,
            boxes,
            effects,
            arena.RootNodeIndex,
            followRootSiblings: true,
            ref overlays,
            ref overlayCount);

        const StyleFlags required = StyleFlags.OverlayPortal | StyleFlags.OverlayOccludesPointer;
        for (int i = 0; i < overlayCount; i++)
        {
            uint idx = overlays[i];
            if (idx >= (uint)boxes.Length || (nodes[(int)idx].Style.Flags & required) != required)
            {
                continue;
            }

            if (TryResolveNodeTransform(nodes, boxes, effects, arena.RootNodeIndex, idx, out Transform2D transform) &&
                TransformedBoxContains(in boxes[(int)idx], in transform, logicalX, logicalY))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryResolveNodeTransform(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> boxes,
        ReadOnlySpan<VisualEffect> visualEffects,
        uint rootNodeIndex,
        uint targetNodeIndex,
        out Transform2D resolved)
    {
        resolved = Transform2D.Identity;
        if (nodes.IsEmpty || boxes.Length < nodes.Length || rootNodeIndex >= (uint)nodes.Length || targetNodeIndex >= (uint)nodes.Length)
        {
            return false;
        }

        bool hasEffects = !visualEffects.IsEmpty;
        TransformStack stack = default;
        int depth = 0;
        stack[depth++] = new TransformTraversalFrame(rootNodeIndex, Transform2D.Identity, isRootFrame: true);

        while (depth > 0)
        {
            ref TransformTraversalFrame frame = ref stack[depth - 1];
            uint nodeIdx = frame.CurrentNodeIndex;
            if (nodeIdx >= (uint)nodes.Length)
            {
                depth--;
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)nodeIdx];
            Transform2D incoming = frame.Transform;
            bool isRoot = frame.IsRootFrame;
            frame.CurrentNodeIndex = node.NextSiblingIndex;
            frame.IsRootFrame = false;

            if ((node.Style.Flags & StyleFlags.DisplayNone) != 0)
            {
                continue;
            }

            bool isOverlay = (node.Style.Flags & StyleFlags.OverlayPortal) != 0;
            Transform2D baseTransform = isOverlay && !isRoot ? Transform2D.Identity : incoming;
            Transform2D nodeTransform = hasEffects
                ? baseTransform.ComposeNode(in node, in boxes[(int)nodeIdx], visualEffects)
                : baseTransform;

            if (nodeIdx == targetNodeIndex)
            {
                resolved = nodeTransform;
                return !nodeTransform.IsInvisible && !nodeTransform.IsCollapsed;
            }

            if (hasEffects && (nodeTransform.IsInvisible || nodeTransform.IsCollapsed))
            {
                continue;
            }

            if (node.FirstChildIndex != ElementNode.NoneIndex && depth < FrameBuilder.MaxDepth + 1)
            {
                stack[depth++] = new TransformTraversalFrame(node.FirstChildIndex, nodeTransform, isRootFrame: false);
            }
        }

        return false;
    }

    private static void WalkSubtree(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> layoutBoxes,
        ReadOnlySpan<VisualEffect> visualEffects,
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
        bool hasEffects = !visualEffects.IsEmpty;
        HitTestStack stack = default;
        int depth = 0;
        stack[depth++] = new TraversalFrame(startNodeIndex, initialClip, Transform2D.Identity, clippedOut: false, isRootFrame: true);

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
            Transform2D incomingTransform = frame.Transform;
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
                if (overlayCount < MaxOverlayQueue && !IsNodeSelfCulled(in node, in box, visualEffects))
                {
                    overlays[overlayCount++] = nodeIdx;
                }

                continue;
            }

            Transform2D nodeTransform = hasEffects
                ? incomingTransform.ComposeNode(in node, in box, visualEffects)
                : incomingTransform;
            if (hasEffects && (nodeTransform.IsInvisible || nodeTransform.IsCollapsed))
            {
                continue;
            }

            if (!clippedOut && HasValidBox(in box))
            {
                bool insideSelf = incomingClip.Contains(logicalX, logicalY) &&
                    TransformedBoxContains(in box, in nodeTransform, logicalX, logicalY, node.Kind == ElementKind.NativeHost);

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
                ClipRect contentClip = ComputeContentClip(in incomingClip, in node.Style, in box, in nodeTransform);
                bool childClippedOut = clippedOut || !contentClip.Contains(logicalX, logicalY);
                if (!childClippedOut || hasOverlays)
                {
                    stack[depth++] = new TraversalFrame(node.FirstChildIndex, contentClip, nodeTransform, childClippedOut, isRootFrame: false);
                }
            }
        }
    }

    private static void WalkChainSubtree(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> layoutBoxes,
        ReadOnlySpan<VisualEffect> visualEffects,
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
        ref int matchCount,
        bool matchAnyEventSlot = false)
    {
        bool hasEffects = !visualEffects.IsEmpty;
        HitTestStack stack = default;
        int depth = 0;
        stack[depth++] = new TraversalFrame(startNodeIndex, initialClip, Transform2D.Identity, clippedOut: false, isRootFrame: true);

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
            Transform2D incomingTransform = frame.Transform;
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
                if (overlayCount < MaxOverlayQueue && !IsNodeSelfCulled(in node, in box, visualEffects))
                {
                    overlays[overlayCount++] = nodeIdx;
                }

                continue;
            }

            Transform2D nodeTransform = hasEffects
                ? incomingTransform.ComposeNode(in node, in box, visualEffects)
                : incomingTransform;
            if (hasEffects && (nodeTransform.IsInvisible || nodeTransform.IsCollapsed))
            {
                continue;
            }

            if (!clippedOut && HasValidBox(in box))
            {
                bool insideSelf = incomingClip.Contains(logicalX, logicalY) &&
                    TransformedBoxContains(in box, in nodeTransform, logicalX, logicalY, node.Kind == ElementKind.NativeHost);

                if (isRootFrame && allowRootOverlay && insideSelf &&
                    (node.Style.Flags & StyleFlags.OverlayOccludesPointer) != 0)
                {
                    matchCount = 0;
                }

                bool targetMatches = matchAnyEventSlot
                    ? node.ComponentId != 0 && node.EventSlotId != 0
                    : (node.InteractionFlags & requiredFlags) != 0 && node.ComponentId != 0 && node.StableKey != 0;
                if (insideSelf &&
                    targetMatches &&
                    matchCount < MaxOverlayQueue)
                {
                    matches[matchCount++] = new HitTestMatch(nodeIdx, node.ComponentId, node.StableKey, node.EventSlotId, node.InteractionFlags);
                }
            }

            if (node.FirstChildIndex != ElementNode.NoneIndex && depth < FrameBuilder.MaxDepth + 1)
            {
                ClipRect contentClip = ComputeContentClip(in incomingClip, in node.Style, in box, in nodeTransform);
                bool childClippedOut = clippedOut || !contentClip.Contains(logicalX, logicalY);
                if (!childClippedOut || hasOverlays)
                {
                    stack[depth++] = new TraversalFrame(node.FirstChildIndex, contentClip, nodeTransform, childClippedOut, isRootFrame: false);
                }
            }
        }
    }

    private static void CollectOverlaysInOrder(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> layoutBoxes,
        ReadOnlySpan<VisualEffect> visualEffects,
        uint startNodeIndex,
        bool followRootSiblings,
        ref OverlayQueue overlays,
        ref int overlayCount)
    {
        CollectFromNode(nodes, layoutBoxes, visualEffects, startNodeIndex, allowRootOverlay: false, followRootSiblings, ref overlays, ref overlayCount);
        for (int i = 0; i < overlayCount; i++)
        {
            uint ovIdx = overlays[i];
            uint child = nodes[(int)ovIdx].FirstChildIndex;
            if (child != ElementNode.NoneIndex)
            {
                CollectFromNode(nodes, layoutBoxes, visualEffects, child, allowRootOverlay: false, followRootSiblings: true, ref overlays, ref overlayCount);
            }
        }
    }

    private static void CollectFromNode(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> layoutBoxes,
        ReadOnlySpan<VisualEffect> visualEffects,
        uint startNodeIndex,
        bool allowRootOverlay,
        bool followRootSiblings,
        ref OverlayQueue overlays,
        ref int overlayCount)
    {
        bool hasEffects = !visualEffects.IsEmpty;
        bool hasBoxes = layoutBoxes.Length >= nodes.Length;
        TransformStack stack = default;
        int depth = 0;
        stack[depth++] = new TransformTraversalFrame(startNodeIndex, Transform2D.Identity, isRootFrame: true);

        while (depth > 0)
        {
            ref TransformTraversalFrame frame = ref stack[depth - 1];
            uint nodeIdx = frame.CurrentNodeIndex;
            if (nodeIdx >= (uint)nodes.Length)
            {
                depth--;
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)nodeIdx];
            Transform2D incomingTransform = frame.Transform;
            bool curIsRoot = frame.IsRootFrame;
            frame.CurrentNodeIndex = curIsRoot && !followRootSiblings ? ElementNode.NoneIndex : node.NextSiblingIndex;
            frame.IsRootFrame = false;

            if ((node.Style.Flags & StyleFlags.DisplayNone) != 0)
            {
                continue;
            }

            LayoutBox box = hasBoxes ? layoutBoxes[(int)nodeIdx] : default;

            if ((node.Style.Flags & StyleFlags.OverlayPortal) != 0 && !(curIsRoot && allowRootOverlay))
            {
                if (overlayCount < MaxOverlayQueue && (!hasEffects || !IsNodeSelfCulled(in node, in box, visualEffects)))
                {
                    overlays[overlayCount++] = nodeIdx;
                }

                continue;
            }

            Transform2D nodeTransform = hasEffects
                ? incomingTransform.ComposeNode(in node, in box, visualEffects)
                : incomingTransform;
            if (hasEffects && (nodeTransform.IsInvisible || nodeTransform.IsCollapsed))
            {
                continue;
            }

            if (node.FirstChildIndex != ElementNode.NoneIndex && depth < FrameBuilder.MaxDepth + 1)
            {
                stack[depth++] = new TransformTraversalFrame(node.FirstChildIndex, nodeTransform, isRootFrame: false);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsNodeSelfCulled(in ElementNode node, in LayoutBox box, ReadOnlySpan<VisualEffect> visualEffects)
    {
        if (visualEffects.IsEmpty)
        {
            return false;
        }

        Transform2D self = Transform2D.Identity.ComposeNode(in node, in box, visualEffects);
        return self.IsInvisible || self.IsCollapsed;
    }

    private static ClipRect ComputeContentClip(in ClipRect incoming, in Style style, in LayoutBox box, in Transform2D transform)
    {
        bool clipX = style.EffectiveOverflowX != OverflowMode.Visible;
        bool clipY = style.EffectiveOverflowY != OverflowMode.Visible;
        if (!clipX && !clipY)
        {
            return incoming;
        }

        float border = float.IsFinite(style.BorderWidth) && style.BorderWidth > 0f ? style.BorderWidth : 0f;
        float bx = box.X;
        float by = box.Y;
        float bw = box.Width;
        float bh = box.Height;
        float scaledBorder = border;
        if (!transform.IsGeometricIdentity)
        {
            transform.TransformRect(bx, by, bw, bh, out bx, out by, out bw, out bh);
            scaledBorder = border * MathF.Min(transform.ScaleX, transform.ScaleY);
        }

        float minX = incoming.MinX;
        float maxX = incoming.MaxX;
        float minY = incoming.MinY;
        float maxY = incoming.MaxY;

        if (clipX)
        {
            float left = bx + scaledBorder;
            float right = MathF.Max(left, bx + bw - scaledBorder);
            minX = MathF.Max(minX, left);
            maxX = MathF.Max(minX, MathF.Min(maxX, right));
        }

        if (clipY)
        {
            float top = by + scaledBorder;
            float bottom = MathF.Max(top, by + bh - scaledBorder);
            minY = MathF.Max(minY, top);
            maxY = MathF.Max(minY, MathF.Min(maxY, bottom));
        }

        return new ClipRect(minX, minY, maxX, maxY);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TransformedBoxContains(
        in LayoutBox box,
        in Transform2D transform,
        float x,
        float y,
        bool unrotatedAxisAligned = false)
    {
        if (!HasValidBox(in box) || transform.IsInvisible || transform.IsCollapsed)
        {
            return false;
        }

        if (transform.IsGeometricIdentity)
        {
            return x >= box.X && x < box.X + box.Width &&
                   y >= box.Y && y < box.Y + box.Height;
        }

        if (unrotatedAxisAligned)
        {
            transform.TransformUnrotatedBox(box.X, box.Y, box.Width, box.Height, out float tx, out float ty, out float tw, out float th);
            return tw > 0f && th > 0f &&
                   x >= tx && x < tx + tw &&
                   y >= ty && y < ty + th;
        }

        if (transform.IsAxisAligned)
        {
            transform.TransformRect(box.X, box.Y, box.Width, box.Height, out float tx, out float ty, out float tw, out float th);
            return tw > 0f && th > 0f &&
                   x >= tx && x < tx + tw &&
                   y >= ty && y < ty + th;
        }

        if (!transform.TryInverseTransformPoint(x, y, out float localX, out float localY))
        {
            return false;
        }

        return localX >= box.X && localX < box.X + box.Width &&
               localY >= box.Y && localY < box.Y + box.Height;
    }

    private struct TraversalFrame
    {
        public uint CurrentNodeIndex;
        public ClipRect Clip;
        public Transform2D Transform;
        public bool ClippedOut;
        public bool IsRootFrame;

        public TraversalFrame(uint currentNodeIndex, ClipRect clip, Transform2D transform, bool clippedOut, bool isRootFrame)
        {
            CurrentNodeIndex = currentNodeIndex;
            Clip = clip;
            Transform = transform;
            ClippedOut = clippedOut;
            IsRootFrame = isRootFrame;
        }
    }

    private struct TransformTraversalFrame
    {
        public uint CurrentNodeIndex;
        public Transform2D Transform;
        public bool IsRootFrame;

        public TransformTraversalFrame(uint currentNodeIndex, Transform2D transform, bool isRootFrame)
        {
            CurrentNodeIndex = currentNodeIndex;
            Transform = transform;
            IsRootFrame = isRootFrame;
        }
    }

    [InlineArray(FrameBuilder.MaxDepth + 1)]
    private struct TransformStack
    {
        private TransformTraversalFrame _element0;
    }
}
