using System.Runtime.CompilerServices;

namespace Ravia;

public static partial class HitTester
{
    private const int MaxNodeChainCapacity = 64;

    /// <summary>
    /// Converts a viewport-space logical coordinate (<paramref name="globalX"/>, <paramref name="globalY"/>)
    /// into <paramref name="nodeIndex"/>'s local coordinate space (origin at the node's top-left corner),
    /// inverting any accumulated ancestor and self <see cref="VisualEffect"/> affine transforms (0 B GC).
    /// </summary>
    public static bool TryGlobalToLocal(
        FrameArena arena,
        uint nodeIndex,
        float globalX,
        float globalY,
        out float localX,
        out float localY)
    {
        ArgumentNullException.ThrowIfNull(arena);
        localX = 0f;
        localY = 0f;

        if (!float.IsFinite(globalX) ||
            !float.IsFinite(globalY) ||
            arena.NodeCount == 0 ||
            arena.RootNodeIndex >= arena.NodeCount ||
            nodeIndex >= arena.NodeCount)
        {
            return false;
        }

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        ReadOnlySpan<VisualEffect> effects = arena.ActiveVisualEffects;
        if (boxes.Length < nodes.Length)
        {
            return false;
        }

        if (!TryResolveNodeTransform(nodes, boxes, effects, arena.RootNodeIndex, nodeIndex, out Transform2D transform))
        {
            return false;
        }

        ref readonly LayoutBox box = ref boxes[(int)nodeIndex];
        if (!float.IsFinite(box.X) || !float.IsFinite(box.Y))
        {
            return false;
        }

        if (transform.IsGeometricIdentity)
        {
            localX = globalX - box.X;
            localY = globalY - box.Y;
            return true;
        }

        if (!transform.TryInverseTransformPoint(globalX, globalY, out float layoutX, out float layoutY))
        {
            return false;
        }

        localX = layoutX - box.X;
        localY = layoutY - box.Y;
        return float.IsFinite(localX) && float.IsFinite(localY);
    }

    /// <summary>
    /// Converts a node-local logical coordinate (<paramref name="localX"/>, <paramref name="localY"/>)
    /// into viewport-space logical coordinates, applying accumulated ancestor and self
    /// <see cref="VisualEffect"/> affine transforms (0 B GC).
    /// </summary>
    public static bool TryLocalToGlobal(
        FrameArena arena,
        uint nodeIndex,
        float localX,
        float localY,
        out float globalX,
        out float globalY)
    {
        ArgumentNullException.ThrowIfNull(arena);
        globalX = 0f;
        globalY = 0f;

        if (!float.IsFinite(localX) ||
            !float.IsFinite(localY) ||
            arena.NodeCount == 0 ||
            arena.RootNodeIndex >= arena.NodeCount ||
            nodeIndex >= arena.NodeCount)
        {
            return false;
        }

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        ReadOnlySpan<VisualEffect> effects = arena.ActiveVisualEffects;
        if (boxes.Length < nodes.Length)
        {
            return false;
        }

        if (!TryResolveNodeTransform(nodes, boxes, effects, arena.RootNodeIndex, nodeIndex, out Transform2D transform))
        {
            return false;
        }

        ref readonly LayoutBox box = ref boxes[(int)nodeIndex];
        if (!float.IsFinite(box.X) || !float.IsFinite(box.Y))
        {
            return false;
        }

        float layoutX = box.X + localX;
        float layoutY = box.Y + localY;
        if (transform.IsGeometricIdentity)
        {
            globalX = layoutX;
            globalY = layoutY;
            return true;
        }

        transform.TransformPoint(layoutX, layoutY, out globalX, out globalY);
        return float.IsFinite(globalX) && float.IsFinite(globalY);
    }

    /// <summary>
    /// Collects all visible, unclipped, non-occluded node indices under (<paramref name="logicalX"/>,
    /// <paramref name="logicalY"/>) ordered innermost-to-outermost (front-to-back across Pass-2 overlays
    /// and Pass-1 base tree), respecting <see cref="StyleFlags.OverlayOccludesPointer"/>, clipping, and
    /// <see cref="VisualEffect"/> transforms with 0 B GC.
    /// </summary>
    public static int HitTestNodeChain(
        FrameArena arena,
        float logicalX,
        float logicalY,
        Span<uint> outNodeIndices,
        uint startNodeIndex = ElementNode.NoneIndex)
    {
        return CollectChain(arena, logicalX, logicalY, outNodeIndices, out _, startNodeIndex);
    }

    internal static int CollectChain(FrameArena arena, float logicalX, float logicalY, Span<uint> outNodeIndices,
        out bool overflow, uint startNodeIndex = ElementNode.NoneIndex)
    {
        overflow = false;
        ArgumentNullException.ThrowIfNull(arena);
        if (outNodeIndices.IsEmpty ||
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
        if (layoutBoxes.Length < nodes.Length)
        {
            return 0;
        }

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
        NodeChainBuffer forwardMatches = default;
        int matchCount = 0;

        WalkNodeChainSubtree(
            nodes,
            layoutBoxes,
            visualEffects,
            walkRoot,
            rootClip,
            logicalX,
            logicalY,
            arena.HasOverlays,
            allowRootOverlay: confined,
            followRootSiblings: !confined,
            ref overlays,
            ref overlayCount,
            ref forwardMatches,
            ref matchCount);

        for (int i = 0; i < overlayCount; i++)
        {
            WalkNodeChainSubtree(
                nodes,
                layoutBoxes,
                visualEffects,
                overlays[i],
                rootClip,
                logicalX,
                logicalY,
                hasOverlays: true,
                allowRootOverlay: true,
                followRootSiblings: false,
                ref overlays,
                ref overlayCount,
                ref forwardMatches,
                ref matchCount);
        }

        overflow = matchCount > MaxNodeChainCapacity;
        int written = 0;
        for (int i = Math.Min(matchCount, MaxNodeChainCapacity) - 1; i >= 0 && written < outNodeIndices.Length; i--)
        {
            outNodeIndices[written++] = forwardMatches[i];
        }

        return written;
    }

    /// <summary>
    /// Resolves the effective <see cref="CursorStyle"/> at (<paramref name="logicalX"/>, <paramref name="logicalY"/>)
    /// by walking the hit chain innermost-to-outermost with 0 B GC:
    /// active drag session overrides (<see cref="CursorStyle.NotAllowed"/> / <see cref="CursorStyle.Grabbing"/>),
    /// then explicit non-<see cref="CursorStyle.Auto"/> <see cref="NodeExt.CursorStyle"/>,
    /// then implicit control defaults (<c>&lt;TextInput&gt;</c> -> <c>Text</c>, <c>&lt;Draggable&gt;</c> -> <c>Grab</c>,
    /// clickable -> <c>Pointer</c>), falling back to <see cref="CursorStyle.Default"/>.
    /// </summary>
    public static CursorStyle ResolveCursorAt(
        FrameArena arena,
        ComponentHost? host,
        float logicalX,
        float logicalY,
        uint startNodeIndex = ElementNode.NoneIndex)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (host is not null && host.DragSession.IsDragging)
        {
            return host.DragSession.IsHoveredTargetRejected
                ? CursorStyle.NotAllowed
                : CursorStyle.Grabbing;
        }

        Span<uint> chain = stackalloc uint[MaxNodeChainCapacity];
        int count = HitTestNodeChain(arena, logicalX, logicalY, chain, startNodeIndex);
        if (count == 0)
        {
            return CursorStyle.Default;
        }

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<NodeExt> nodeExts = arena.ActiveNodeExts;
        ReadOnlySpan<ushort> nodeExtIndices = arena.ActiveNodeExtIndices;
        for (int i = 0; i < count; i++)
        {
            uint nodeIdx = chain[i];
            if (nodeIdx >= (uint)nodes.Length)
            {
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)nodeIdx];
            ushort extIdx = nodeIdx < (uint)nodeExtIndices.Length ? nodeExtIndices[(int)nodeIdx] : (ushort)0;
            if (extIdx != 0 && extIdx <= (uint)nodeExts.Length)
            {
                CursorStyle explicitCursor = nodeExts[extIdx - 1].CursorStyle;
                if (explicitCursor != CursorStyle.Auto)
                {
                    return explicitCursor;
                }
            }

            if ((node.Style.Flags & StyleFlags.RoleTextInput) != 0 && (node.InteractionFlags & InteractionFlags.Focusable) != 0)
            {
                return CursorStyle.Text;
            }

            if (host is not null &&
                host.GestureTargets.TryFindByNode(nodeIdx, GestureCapabilities.Draggable, out GestureTargetTable.Entry dragEntry) &&
                !host.IsComponentInteractionSuppressed(new ComponentId(dragEntry.ComponentId)))
            {
                return CursorStyle.Grab;
            }

            if ((node.InteractionFlags & InteractionFlags.Clickable) != 0)
            {
                return CursorStyle.Pointer;
            }
        }

        return CursorStyle.Default;
    }

    private static void WalkNodeChainSubtree(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> layoutBoxes,
        ReadOnlySpan<VisualEffect> visualEffects,
        uint startNodeIndex,
        ClipRect initialClip,
        float logicalX,
        float logicalY,
        bool hasOverlays,
        bool allowRootOverlay,
        bool followRootSiblings,
        ref OverlayQueue overlays,
        ref int overlayCount,
        ref NodeChainBuffer matches,
        ref int matchCount)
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

                if (insideSelf && matchCount < MaxNodeChainCapacity)
                {
                    matches[matchCount++] = nodeIdx;
                }
                else if (insideSelf) matchCount = MaxNodeChainCapacity + 1;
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

    [InlineArray(MaxNodeChainCapacity)]
    private struct NodeChainBuffer
    {
        private uint _element0;
    }
}
