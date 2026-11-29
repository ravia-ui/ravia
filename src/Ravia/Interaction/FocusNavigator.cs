using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Zero-GC iterative document-order keyboard focus navigator (<c>Tab</c> / <c>Shift+Tab</c>).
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
        bool reverse)
    {
        if (nodes.IsEmpty || rootNodeIndex >= (uint)nodes.Length)
        {
            return HitTestMatch.None;
        }

        NodeIndexStack stack = default;
        int depth = 0;
        stack[depth++] = rootNodeIndex;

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
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)nodeIdx];
            stack[depth - 1] = node.NextSiblingIndex;

            if ((node.InteractionFlags & InteractionFlags.Focusable) != 0 &&
                node.ComponentId != 0 &&
                node.StableKey != 0)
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
}
