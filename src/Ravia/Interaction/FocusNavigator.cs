using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Zero-GC iterative document-order keyboard focus navigator (<c>Tab</c> / <c>Shift+Tab</c>),
/// supporting both full-document traversal and focus-trapped overlay subtree traversal.
/// </summary>
public static class FocusNavigator
{
    /// <summary>
    /// Computes the next or previous <see cref="InteractionFlags.Focusable"/> node in pre-order DFS
    /// document order, wrapping cleanly at both ends with zero heap allocation.
    /// </summary>
    public static HitTestMatch StepFocus(
        ReadOnlySpan<ElementNode> nodes,
        uint rootNodeIndex,
        uint currentComponentId,
        uint currentStableKey,
        bool reverse) =>
        StepFocusCore(nodes, rootNodeIndex, currentComponentId, currentStableKey, reverse, followRootSiblings: true);

    /// <summary>
    /// Computes the next or previous <see cref="InteractionFlags.Focusable"/> node strictly inside
    /// <paramref name="subtreeRootIndex"/> (for <see cref="StyleFlags.OverlayFocusTrap"/> popovers).
    /// Returns <see cref="HitTestMatch.None"/> when the subtree contains zero focusable descendants
    /// so <c>Tab</c> never escapes to the background.
    /// </summary>
    public static HitTestMatch StepFocusInSubtree(
        ReadOnlySpan<ElementNode> nodes,
        uint subtreeRootIndex,
        uint currentComponentId,
        uint currentStableKey,
        bool reverse) =>
        StepFocusCore(nodes, subtreeRootIndex, currentComponentId, currentStableKey, reverse, followRootSiblings: false);

    /// <summary>Finds the first <see cref="InteractionFlags.Focusable"/> node inside <paramref name="subtreeRootIndex"/>.</summary>
    public static HitTestMatch FindFirstFocusableInSubtree(
        ReadOnlySpan<ElementNode> nodes,
        uint subtreeRootIndex) =>
        StepFocusCore(nodes, subtreeRootIndex, 0u, 0u, reverse: false, followRootSiblings: false, metadata: null);

    /// <summary>
    /// Computes the next or previous non-disabled <see cref="InteractionFlags.Focusable"/> node strictly inside
    /// <paramref name="subtreeRootIndex"/> (used by inline <c>&lt;FocusScope Trap="true"&gt;</c>) with 0 B GC.
    /// </summary>
    public static HitTestMatch StepFocusInSubtree(
        ReadOnlySpan<ElementNode> nodes,
        uint subtreeRootIndex,
        uint currentComponentId,
        uint currentStableKey,
        bool reverse,
        AccessibilityMetadataTable? metadata) =>
        StepFocusCore(nodes, subtreeRootIndex, currentComponentId, currentStableKey, reverse, followRootSiblings: false, metadata: metadata);

    /// <summary>
    /// Zero-GC 2D geometric directional focus navigation (<c>Up</c>/<c>Down</c>/<c>Left</c>/<c>Right</c>) inside
    /// <paramref name="subtreeRootIndex"/>. Prefers candidates whose orthogonal projection overlaps the current
    /// element's lane, excludes zero-size, <see cref="StyleFlags.DisplayNone"/>, <see cref="AccessibilityStates.Disabled"/>,
    /// and invisible post-layout <see cref="VisualEffect"/> nodes, breaks exact distance ties deterministically by
    /// pre-order <c>nodeIdx</c>, and optionally wraps around to the opposite edge when <paramref name="wrap"/> is <c>true</c>.
    /// </summary>
    public static HitTestMatch StepFocusDirectional(
        FrameArena arena,
        uint subtreeRootIndex,
        uint currentComponentId,
        uint currentStableKey,
        FocusDirection direction,
        bool wrap,
        AccessibilityMetadataTable? metadata = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        ReadOnlySpan<VisualEffect> effects = arena.ActiveVisualEffects;
        if (nodes.IsEmpty || boxes.Length < nodes.Length || subtreeRootIndex >= (uint)nodes.Length)
        {
            return HitTestMatch.None;
        }

        // First locate the current focused node's laid-out rect inside the subtree.
        bool hasCurrent = currentComponentId != 0 && currentStableKey != 0;
        uint currentNodeIdx = ElementNode.NoneIndex;
        LayoutBox currentBox = default;

        NodeIndexStack stack = default;
        TransformStack transformStack = default;
        int depth = 0;
        stack[depth] = subtreeRootIndex;
        transformStack[depth] = Transform2D.Identity;
        depth++;
        bool atRoot = true;

        HitTestMatch firstEligible = HitTestMatch.None;

        while (depth > 0)
        {
            int top = depth - 1;
            uint nodeIdx = stack[top];
            Transform2D parentTx = transformStack[top];
            if (nodeIdx >= (uint)nodes.Length)
            {
                depth--;
                atRoot = false;
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)nodeIdx];
            stack[top] = atRoot ? ElementNode.NoneIndex : node.NextSiblingIndex;
            atRoot = false;

            if ((node.Style.Flags & StyleFlags.DisplayNone) != 0)
            {
                continue;
            }

            ref readonly LayoutBox rawBox = ref boxes[(int)nodeIdx];
            Transform2D nodeTx = effects.IsEmpty ? parentTx : parentTx.ComposeNode(in node, in rawBox, effects);
            if (!effects.IsEmpty && (nodeTx.IsInvisible || nodeTx.IsCollapsed))
            {
                continue;
            }

            bool isCurrent = hasCurrent && node.ComponentId == currentComponentId && node.StableKey == currentStableKey;
            if (isCurrent)
            {
                currentNodeIdx = nodeIdx;
                currentBox = ComputeEffectiveBox(in rawBox, in nodeTx);
            }

            if (IsDirectionalCandidate(in node, in rawBox, in nodeTx, nodeIdx, metadata) && !firstEligible.Found)
            {
                firstEligible = new HitTestMatch(nodeIdx, node.ComponentId, node.StableKey, node.EventSlotId, node.InteractionFlags);
            }

            if (node.FirstChildIndex != ElementNode.NoneIndex && depth < FrameBuilder.MaxDepth + 1)
            {
                stack[depth] = node.FirstChildIndex;
                transformStack[depth] = nodeTx;
                depth++;
            }
        }

        if (!firstEligible.Found)
        {
            return HitTestMatch.None;
        }

        if (currentNodeIdx == ElementNode.NoneIndex || currentBox.Width <= 0f || currentBox.Height <= 0f)
        {
            return firstEligible;
        }

        float curCenterX = currentBox.X + currentBox.Width * 0.5f;
        float curCenterY = currentBox.Y + currentBox.Height * 0.5f;
        float curLeft = currentBox.X;
        float curRight = currentBox.X + currentBox.Width;
        float curTop = currentBox.Y;
        float curBottom = currentBox.Y + currentBox.Height;

        HitTestMatch bestForward = HitTestMatch.None;
        bool bestForwardLaneOverlap = false;
        float bestForwardScore = float.PositiveInfinity;
        uint bestForwardIdx = uint.MaxValue;

        HitTestMatch bestWrap = HitTestMatch.None;
        bool bestWrapLaneOverlap = false;
        float bestWrapScore = float.PositiveInfinity;
        uint bestWrapIdx = uint.MaxValue;

        // Second zero-GC DFS pass scoring all eligible candidates in pre-order.
        depth = 0;
        stack[depth] = subtreeRootIndex;
        transformStack[depth] = Transform2D.Identity;
        depth++;
        atRoot = true;

        while (depth > 0)
        {
            int top = depth - 1;
            uint nodeIdx = stack[top];
            Transform2D parentTx = transformStack[top];
            if (nodeIdx >= (uint)nodes.Length)
            {
                depth--;
                atRoot = false;
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)nodeIdx];
            stack[top] = atRoot ? ElementNode.NoneIndex : node.NextSiblingIndex;
            atRoot = false;

            if ((node.Style.Flags & StyleFlags.DisplayNone) != 0)
            {
                continue;
            }

            ref readonly LayoutBox rawBox = ref boxes[(int)nodeIdx];
            Transform2D nodeTx = effects.IsEmpty ? parentTx : parentTx.ComposeNode(in node, in rawBox, effects);
            if (!effects.IsEmpty && (nodeTx.IsInvisible || nodeTx.IsCollapsed))
            {
                continue;
            }

            if (nodeIdx != currentNodeIdx && IsDirectionalCandidate(in node, in rawBox, in nodeTx, nodeIdx, metadata))
            {
                LayoutBox candBox = ComputeEffectiveBox(in rawBox, in nodeTx);
                float candCx = candBox.X + candBox.Width * 0.5f;
                float candCy = candBox.Y + candBox.Height * 0.5f;
                float dx = candCx - curCenterX;
                float dy = candCy - curCenterY;

                float primaryDelta;
                float orthoDelta;
                bool laneOverlap;
                switch (direction)
                {
                    case FocusDirection.Right:
                        primaryDelta = dx;
                        orthoDelta = MathF.Abs(dy);
                        laneOverlap = candBox.Y < curBottom && (candBox.Y + candBox.Height) > curTop;
                        break;
                    case FocusDirection.Left:
                        primaryDelta = -dx;
                        orthoDelta = MathF.Abs(dy);
                        laneOverlap = candBox.Y < curBottom && (candBox.Y + candBox.Height) > curTop;
                        break;
                    case FocusDirection.Down:
                        primaryDelta = dy;
                        orthoDelta = MathF.Abs(dx);
                        laneOverlap = candBox.X < curRight && (candBox.X + candBox.Width) > curLeft;
                        break;
                    default: // FocusDirection.Up
                        primaryDelta = -dy;
                        orthoDelta = MathF.Abs(dx);
                        laneOverlap = candBox.X < curRight && (candBox.X + candBox.Width) > curLeft;
                        break;
                }

                const float Epsilon = 0.5f;
                if (primaryDelta > Epsilon)
                {
                    float score = primaryDelta * primaryDelta + orthoDelta * orthoDelta;
                    if (IsBetterCandidate(laneOverlap, score, nodeIdx, bestForward.Found, bestForwardLaneOverlap, bestForwardScore, bestForwardIdx))
                    {
                        bestForward = new HitTestMatch(nodeIdx, node.ComponentId, node.StableKey, node.EventSlotId, node.InteractionFlags);
                        bestForwardLaneOverlap = laneOverlap;
                        bestForwardScore = score;
                        bestForwardIdx = nodeIdx;
                    }
                }
                else if (wrap)
                {
                    // Wrap target: prefer same lane, farthest opposite edge along primary axis (most negative primaryDelta).
                    float wrapScore = primaryDelta + orthoDelta * 0.01f;
                    if (IsBetterCandidate(laneOverlap, wrapScore, nodeIdx, bestWrap.Found, bestWrapLaneOverlap, bestWrapScore, bestWrapIdx))
                    {
                        bestWrap = new HitTestMatch(nodeIdx, node.ComponentId, node.StableKey, node.EventSlotId, node.InteractionFlags);
                        bestWrapLaneOverlap = laneOverlap;
                        bestWrapScore = wrapScore;
                        bestWrapIdx = nodeIdx;
                    }
                }
            }

            if (node.FirstChildIndex != ElementNode.NoneIndex && depth < FrameBuilder.MaxDepth + 1)
            {
                stack[depth] = node.FirstChildIndex;
                transformStack[depth] = nodeTx;
                depth++;
            }
        }

        if (bestForward.Found)
        {
            return bestForward;
        }

        return wrap ? bestWrap : HitTestMatch.None;
    }

    private static bool IsDirectionalCandidate(
        in ElementNode node,
        in LayoutBox rawBox,
        in Transform2D nodeTx,
        uint nodeIdx,
        AccessibilityMetadataTable? metadata)
    {
        if ((node.InteractionFlags & InteractionFlags.Focusable) == 0 ||
            node.ComponentId == 0 ||
            node.StableKey == 0)
        {
            return false;
        }

        if (metadata is not null && metadata.IsNodeDisabled(nodeIdx))
        {
            return false;
        }

        LayoutBox box = ComputeEffectiveBox(in rawBox, in nodeTx);
        return float.IsFinite(box.Width) && float.IsFinite(box.Height) && box.Width > 0f && box.Height > 0f;
    }

    private static LayoutBox ComputeEffectiveBox(in LayoutBox rawBox, in Transform2D tx)
    {
        if (tx.IsGeometricIdentity)
        {
            return rawBox;
        }

        tx.TransformRect(rawBox.X, rawBox.Y, rawBox.Width, rawBox.Height, out float x, out float y, out float w, out float h);
        return new LayoutBox(x, y, w, h, rawBox.ContentWidth, rawBox.ContentHeight);
    }

    private static bool IsBetterCandidate(
        bool laneOverlap,
        float score,
        uint nodeIdx,
        bool hasBest,
        bool bestLaneOverlap,
        float bestScore,
        uint bestNodeIdx)
    {
        if (!hasBest)
        {
            return true;
        }

        if (laneOverlap != bestLaneOverlap)
        {
            return laneOverlap;
        }

        const float TieEpsilon = 0.001f;
        if (score < bestScore - TieEpsilon)
        {
            return true;
        }

        if (MathF.Abs(score - bestScore) <= TieEpsilon)
        {
            return nodeIdx < bestNodeIdx;
        }

        return false;
    }

    private static HitTestMatch StepFocusCore(
        ReadOnlySpan<ElementNode> nodes,
        uint rootNodeIndex,
        uint currentComponentId,
        uint currentStableKey,
        bool reverse,
        bool followRootSiblings,
        AccessibilityMetadataTable? metadata = null)
    {
        if (nodes.IsEmpty || rootNodeIndex >= (uint)nodes.Length)
        {
            return HitTestMatch.None;
        }

        NodeIndexStack stack = default;
        int depth = 0;
        stack[depth++] = rootNodeIndex;
        bool atRoot = true;

        HitTestMatch first = HitTestMatch.None;
        HitTestMatch last = HitTestMatch.None;
        HitTestMatch prevBeforeCurrent = HitTestMatch.None;
        HitTestMatch nextAfterCurrent = HitTestMatch.None;
        bool hasCurrent = currentComponentId != 0 && currentStableKey != 0;
        bool foundCurrent = false;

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

            if ((node.InteractionFlags & InteractionFlags.Focusable) != 0 &&
                node.ComponentId != 0 &&
                node.StableKey != 0 &&
                (metadata is null || !metadata.IsNodeDisabled(nodeIdx)))
            {
                var candidate = new HitTestMatch(
                    nodeIdx,
                    node.ComponentId,
                    node.StableKey,
                    node.EventSlotId,
                    node.InteractionFlags);

                if (!first.Found)
                {
                    first = candidate;
                }

                if (hasCurrent && !foundCurrent &&
                    node.ComponentId == currentComponentId &&
                    node.StableKey == currentStableKey)
                {
                    foundCurrent = true;
                    prevBeforeCurrent = last;
                }
                else if (foundCurrent && !nextAfterCurrent.Found)
                {
                    nextAfterCurrent = candidate;
                }

                last = candidate;
            }

            if (node.FirstChildIndex != ElementNode.NoneIndex && depth < FrameBuilder.MaxDepth + 1)
            {
                stack[depth++] = node.FirstChildIndex;
            }
        }

        if (!first.Found)
        {
            return HitTestMatch.None;
        }

        if (!hasCurrent || !foundCurrent)
        {
            return reverse ? last : first;
        }

        if (reverse)
        {
            return prevBeforeCurrent.Found ? prevBeforeCurrent : last;
        }

        return nextAfterCurrent.Found ? nextAfterCurrent : first;
    }

    [InlineArray(FrameBuilder.MaxDepth + 1)]
    private struct NodeIndexStack
    {
        private uint _element0;
    }

    [InlineArray(FrameBuilder.MaxDepth + 1)]
    private struct TransformStack
    {
        private Transform2D _element0;
    }
}
