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
/// Pure C#, zero-GC, clip-aware pointer hit-tester operating directly over
/// <see cref="FrameArena.ActiveNodes"/> and <see cref="FrameArena.ActiveLayoutBoxes"/>.
/// </summary>
public static class HitTester
{
    /// <summary>
    /// Performs a single-pass iterative forward painter-order DFS hit-test matching
    /// <c>ravia_native</c>'s <see cref="OverflowMode.Clip"/> inner padding-box clipping.
    /// </summary>
    /// <param name="arena">Active frame arena with laid-out <see cref="LayoutBox"/> bounds.</param>
    /// <param name="logicalX">Pointer logical X coordinate relative to viewport top-left.</param>
    /// <param name="logicalY">Pointer logical Y coordinate relative to viewport top-left.</param>
    /// <param name="requiredFlags">At least one flag in this bitmask must be present on the matched node.</param>
    /// <returns>The topmost matching node in painter order, or <see cref="HitTestMatch.None"/>.</returns>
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
            requiredFlags);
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
        InteractionFlags requiredFlags)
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

        HitTestStack stack = default;
        int depth = 0;
        stack[depth++] = new TraversalFrame(rootNodeIndex, rootClip);
        HitTestMatch best = HitTestMatch.None;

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

            // Advance this level's cursor to its next sibling before potentially descending into children.
            frame.CurrentNodeIndex = node.NextSiblingIndex;

            if (box.Width > 0f && box.Height > 0f &&
                float.IsFinite(box.X) && float.IsFinite(box.Y) &&
                float.IsFinite(box.Width) && float.IsFinite(box.Height))
            {
                var outerBox = new ClipRect(box.X, box.Y, box.X + box.Width, box.Y + box.Height);
                ClipRect selfRect = incomingClip.Intersect(outerBox);
                if (selfRect.Contains(logicalX, logicalY) &&
                    (node.InteractionFlags & requiredFlags) != 0 &&
                    node.ComponentId != 0 &&
                    node.StableKey != 0)
                {
                    best = new HitTestMatch(nodeIdx, node.ComponentId, node.StableKey, node.EventSlotId, node.InteractionFlags);
                }
            }

            if (node.FirstChildIndex != ElementNode.NoneIndex && depth < FrameBuilder.MaxDepth + 1)
            {
                ClipRect contentClip = incomingClip;
                if (node.Style.Overflow == OverflowMode.Clip)
                {
                    float border = float.IsFinite(node.Style.BorderWidth) && node.Style.BorderWidth > 0f
                        ? node.Style.BorderWidth
                        : 0f;
                    float left = box.X + border;
                    float top = box.Y + border;
                    float right = MathF.Max(left, box.X + box.Width - border);
                    float bottom = MathF.Max(top, box.Y + box.Height - border);
                    contentClip = incomingClip.Intersect(new ClipRect(left, top, right, bottom));
                }

                if (contentClip.Contains(logicalX, logicalY))
                {
                    stack[depth++] = new TraversalFrame(node.FirstChildIndex, contentClip);
                }
            }
        }

        return best;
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

        public TraversalFrame(uint currentNodeIndex, ClipRect clip)
        {
            CurrentNodeIndex = currentNodeIndex;
            Clip = clip;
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
}
