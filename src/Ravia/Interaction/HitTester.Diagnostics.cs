using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Zero-GC hit-test match produced by <see cref="HitTester.HitTestAnyVisibleNode"/> for <c>Ravia.Diagnostics</c>
/// Tap-to-Pick inspection, pairing the topmost painted <see cref="NodeIndex"/> with its nearest owning
/// <c>.ravia</c> component/element identity (<see cref="OwnerNodeIndex"/>, <see cref="ComponentId"/>, <see cref="StableKey"/>).
/// </summary>
public readonly record struct DiagnosticsHitMatch(
    uint NodeIndex,
    uint OwnerNodeIndex,
    uint ComponentId,
    uint StableKey,
    ElementKind Kind)
{
    /// <summary>Empty sentinel indicating no visible element matched.</summary>
    public static readonly DiagnosticsHitMatch None = new(ElementNode.NoneIndex, ElementNode.NoneIndex, 0, 0, ElementKind.Container);

    /// <summary><c>true</c> when a visible non-sentinel node matched.</summary>
    public bool IsMatch => NodeIndex != ElementNode.NoneIndex;
}

public static partial class HitTester
{
    /// <summary>
    /// Performs a zero-GC clip-aware, overlay-aware, and <see cref="VisualEffect"/> transform-aware
    /// hit-test matching the topmost visible painted node at (<paramref name="logicalX"/>, <paramref name="logicalY"/>),
    /// including non-interactive <c>&lt;Row&gt;</c>, <c>&lt;Col&gt;</c>, <c>&lt;Box&gt;</c>, <c>&lt;Text&gt;</c>,
    /// <c>&lt;Icon&gt;</c>, and <c>&lt;Image&gt;</c> primitives while skipping <see cref="DiagnosticsOverlayIds.SentinelComponentId"/>.
    /// </summary>
    public static DiagnosticsHitMatch HitTestAnyVisibleNode(
        FrameArena arena,
        float logicalX,
        float logicalY)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        ReadOnlySpan<VisualEffect> effects = arena.ActiveVisualEffects;
        uint rootIdx = arena.RootNodeIndex;
        if (!float.IsFinite(logicalX) ||
            !float.IsFinite(logicalY) ||
            nodes.IsEmpty ||
            boxes.Length < nodes.Length ||
            rootIdx >= (uint)nodes.Length)
        {
            return DiagnosticsHitMatch.None;
        }

        var rootClip = new ClipRect(0f, 0f, MathF.Max(0f, arena.LogicalWidth), MathF.Max(0f, arena.LogicalHeight));
        if (!rootClip.Contains(logicalX, logicalY))
        {
            return DiagnosticsHitMatch.None;
        }

        OverlayQueue overlays = default;
        int overlayCount = 0;
        DiagnosticsHitMatch best = DiagnosticsHitMatch.None;

        WalkAnyVisibleSubtree(
            nodes,
            boxes,
            effects,
            rootIdx,
            rootClip,
            logicalX,
            logicalY,
            arena.HasOverlays,
            allowRootOverlay: false,
            followRootSiblings: true,
            inheritedOwnerNode: ElementNode.NoneIndex,
            inheritedComponentId: 0,
            inheritedStableKey: 0,
            ref overlays,
            ref overlayCount,
            ref best);

        for (int i = 0; i < overlayCount; i++)
        {
            uint ovIdx = overlays[i];
            WalkAnyVisibleSubtree(
                nodes,
                boxes,
                effects,
                ovIdx,
                rootClip,
                logicalX,
                logicalY,
                hasOverlays: true,
                allowRootOverlay: true,
                followRootSiblings: false,
                inheritedOwnerNode: ElementNode.NoneIndex,
                inheritedComponentId: 0,
                inheritedStableKey: 0,
                ref overlays,
                ref overlayCount,
                ref best);
        }

        return best;
    }

    private static void WalkAnyVisibleSubtree(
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
        uint inheritedOwnerNode,
        uint inheritedComponentId,
        uint inheritedStableKey,
        ref OverlayQueue overlays,
        ref int overlayCount,
        ref DiagnosticsHitMatch best)
    {
        bool hasEffects = !visualEffects.IsEmpty;
        DiagnosticsHitStack stack = default;
        int depth = 0;
        stack[depth++] = new DiagnosticsTraversalFrame(
            startNodeIndex,
            initialClip,
            Transform2D.Identity,
            clippedOut: false,
            isRootFrame: true,
            inheritedOwnerNode,
            inheritedComponentId,
            inheritedStableKey);

        while (depth > 0)
        {
            ref DiagnosticsTraversalFrame frame = ref stack[depth - 1];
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
            uint curOwnerNode = frame.OwnerNodeIndex;
            uint curOwnerComp = frame.OwnerComponentId;
            uint curOwnerKey = frame.OwnerStableKey;

            frame.CurrentNodeIndex = isRootFrame && !followRootSiblings
                ? ElementNode.NoneIndex
                : node.NextSiblingIndex;
            frame.IsRootFrame = false;

            if ((node.Style.Flags & StyleFlags.DisplayNone) != 0 ||
                node.ComponentId == DiagnosticsOverlayIds.SentinelComponentId)
            {
                continue;
            }

            if (node.ComponentId != 0)
            {
                curOwnerNode = nodeIdx;
                curOwnerComp = node.ComponentId;
                curOwnerKey = node.StableKey;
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

            // Active modal focus trap occludes everything rendered beneath it.
            if (isRootFrame && allowRootOverlay &&
                (node.Style.Flags & StyleFlags.OverlayFocusTrap) != 0 &&
                !IsNodeSelfCulled(in node, in box, visualEffects))
            {
                best = DiagnosticsHitMatch.None;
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
                    best = DiagnosticsHitMatch.None;
                }

                if (insideSelf)
                {
                    uint resolvedOwner = curOwnerNode != ElementNode.NoneIndex ? curOwnerNode : nodeIdx;
                    best = new DiagnosticsHitMatch(nodeIdx, resolvedOwner, curOwnerComp, curOwnerKey, node.Kind);
                }
            }

            if (node.FirstChildIndex != ElementNode.NoneIndex && depth < FrameBuilder.MaxDepth + 1)
            {
                ClipRect contentClip = ComputeContentClip(in incomingClip, in node.Style, in box, in nodeTransform);
                bool childClippedOut = clippedOut || !contentClip.Contains(logicalX, logicalY);
                if (!childClippedOut || hasOverlays)
                {
                    stack[depth++] = new DiagnosticsTraversalFrame(
                        node.FirstChildIndex,
                        contentClip,
                        nodeTransform,
                        childClippedOut,
                        isRootFrame: false,
                        curOwnerNode,
                        curOwnerComp,
                        curOwnerKey);
                }
            }
        }
    }

    private struct DiagnosticsTraversalFrame
    {
        public uint CurrentNodeIndex;
        public ClipRect Clip;
        public Transform2D Transform;
        public bool ClippedOut;
        public bool IsRootFrame;
        public uint OwnerNodeIndex;
        public uint OwnerComponentId;
        public uint OwnerStableKey;

        public DiagnosticsTraversalFrame(
            uint currentNodeIndex,
            ClipRect clip,
            Transform2D transform,
            bool clippedOut,
            bool isRootFrame,
            uint ownerNodeIndex,
            uint ownerComponentId,
            uint ownerStableKey)
        {
            CurrentNodeIndex = currentNodeIndex;
            Clip = clip;
            Transform = transform;
            ClippedOut = clippedOut;
            IsRootFrame = isRootFrame;
            OwnerNodeIndex = ownerNodeIndex;
            OwnerComponentId = ownerComponentId;
            OwnerStableKey = ownerStableKey;
        }
    }

    [InlineArray(FrameBuilder.MaxDepth + 1)]
    private struct DiagnosticsHitStack
    {
        private DiagnosticsTraversalFrame _element0;
    }
}
