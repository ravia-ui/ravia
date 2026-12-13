using System.Runtime.CompilerServices;

namespace Ravia.Host;

/// <summary>Axis-aligned logical rectangle used by the overlay occlusion scan and input router.</summary>
public readonly struct OverlayRect
{
    /// <summary>Left edge.</summary>
    public readonly float X;

    /// <summary>Top edge.</summary>
    public readonly float Y;

    /// <summary>Width.</summary>
    public readonly float Width;

    /// <summary>Height.</summary>
    public readonly float Height;

    /// <summary>Creates an <see cref="OverlayRect"/>.</summary>
    public OverlayRect(float x, float y, float width, float height)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }

    /// <summary>True when the rectangle has a positive area.</summary>
    public bool IsEmpty => !(Width > 0f) || !(Height > 0f);

    /// <summary>Half-open containment test.</summary>
    public bool Contains(float x, float y) => x >= X && y >= Y && x < X + Width && y < Y + Height;

    /// <summary>Strict positive-area intersection test.</summary>
    public bool Intersects(in OverlayRect other) =>
        !IsEmpty && !other.IsEmpty &&
        X < other.X + other.Width && other.X < X + Width &&
        Y < other.Y + other.Height && other.Y < Y + Height;
}

/// <summary>One <see cref="ElementKind.NativeHost"/> node found by <see cref="NativeOverlayOcclusion.Compute(ReadOnlySpan{ElementNode}, ReadOnlySpan{LayoutBox}, ReadOnlySpan{VisualEffect}, Span{OverlayOcclusionEntry}, Span{OverlayRect}, out int, out int)"/>.</summary>
public struct OverlayOcclusionEntry
{
    /// <summary>Arena node index of the native host.</summary>
    public uint NodeIndex;

    /// <summary><c>NativeHostSlotTable</c> host id (equals the backend's <c>hostId</c>).</summary>
    public uint HostId;

    /// <summary><c>((ulong)ComponentId &lt;&lt; 32) | StableKey</c> of the node.</summary>
    public ulong NodeKey;

    /// <summary>Node layout box.</summary>
    public OverlayRect Bounds;

    /// <summary>Arena index of the innermost enclosing <c>OverlayPortal</c>, or <c>-1</c> for the base tree.</summary>
    public int EnclosingPortalIndex;

    /// <summary>Bit <c>j</c> set when blocker <c>j</c> is drawn above this host (index greater than its enclosing portal).</summary>
    public ushort BlockerMask;

    /// <summary>True when the host intersects at least one of its blockers (or the blocker table overflowed).</summary>
    public bool Occluded;
}

/// <summary>
/// Pure, allocation-free arena scan implementing the D25 occlusion rule: an <c>OverlayPortal</c> root (modal, sheet,
/// menu, picker) is a blocker for a native host when its node index is greater than the host's enclosing portal (or the
/// base tree), it is not an ancestor of the host, and it is visible (non-zero box, opacity and scale &gt; 0).
/// A host intersecting one of its blockers is occluded. Overflowing the blocker table occludes every host.
/// </summary>
public static class NativeOverlayOcclusion
{
    /// <summary>Default blocker capacity used by platform backends.</summary>
    public const int MaxBlockers = 16;

    /// <summary>Default host capacity used by platform backends.</summary>
    public const int MaxEntries = 8;

    /// <summary>Scans the arena of <paramref name="arena"/> (0 B GC).</summary>
    public static int Compute(
        FrameArena arena,
        Span<OverlayOcclusionEntry> entries,
        Span<OverlayRect> blockers,
        out int blockerCount,
        out int relevantBlockerMask)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return Compute(
            arena.ActiveNodes,
            arena.ActiveLayoutBoxes,
            arena.ActiveVisualEffects,
            entries,
            blockers,
            out blockerCount,
            out relevantBlockerMask);
    }

    /// <summary>
    /// Walks the arena once from the root and fills <paramref name="entries"/> with every native host and
    /// <paramref name="blockers"/> with every visible portal (0 B GC, fixed capacity).
    /// </summary>
    /// <returns>The number of entries written.</returns>
    public static int Compute(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> boxes,
        ReadOnlySpan<VisualEffect> effects,
        Span<OverlayOcclusionEntry> entries,
        Span<OverlayRect> blockers,
        out int blockerCount,
        out int relevantBlockerMask)
    {
        blockerCount = 0;
        relevantBlockerMask = 0;
        if (nodes.IsEmpty)
        {
            return 0;
        }

        Span<int> blockerIndex = stackalloc int[MaxBlockers];
        int blockerCap = Math.Min(blockers.Length, MaxBlockers);
        bool overflow = false;
        int entryCount = 0;

        // Explicit DFS stack of (node index, enclosing portal index).
        Span<uint> stack = stackalloc uint[FrameBuilder.MaxDepth + 4];
        Span<int> portalStack = stackalloc int[FrameBuilder.MaxDepth + 4];
        int sp = 0;
        stack[sp] = 0;
        portalStack[sp] = -1;
        sp++;

        while (sp > 0)
        {
            sp--;
            uint idx = stack[sp];
            int enclosing = portalStack[sp];
            if (idx >= (uint)nodes.Length)
            {
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)idx];
            if (node.NextSiblingIndex != ElementNode.NoneIndex && sp < stack.Length)
            {
                stack[sp] = node.NextSiblingIndex;
                portalStack[sp] = enclosing;
                sp++;
            }

            if ((node.Style.Flags & StyleFlags.DisplayNone) != 0)
            {
                continue;
            }

            int childEnclosing = enclosing;
            if (idx != 0 && (node.Style.Flags & StyleFlags.OverlayPortal) != 0)
            {
                childEnclosing = (int)idx;
                if (TryGetVisibleRect(nodes, boxes, effects, idx, out OverlayRect rect))
                {
                    if (blockerCount < blockerCap)
                    {
                        blockers[blockerCount] = rect;
                        blockerIndex[blockerCount] = (int)idx;
                        blockerCount++;
                    }
                    else
                    {
                        overflow = true;
                    }
                }
            }
            else if (node.Kind == ElementKind.NativeHost && entryCount < entries.Length && idx < (uint)boxes.Length)
            {
                ref readonly LayoutBox b = ref boxes[(int)idx];
                entries[entryCount++] = new OverlayOcclusionEntry
                {
                    NodeIndex = idx,
                    HostId = node.NativeHostId,
                    NodeKey = ((ulong)node.ComponentId << 32) | node.StableKey,
                    Bounds = new OverlayRect(b.X, b.Y, b.Width, b.Height),
                    EnclosingPortalIndex = enclosing,
                };
            }

            if (node.FirstChildIndex != ElementNode.NoneIndex && sp < stack.Length)
            {
                stack[sp] = node.FirstChildIndex;
                portalStack[sp] = childEnclosing;
                sp++;
            }
        }

        for (int i = 0; i < entryCount; i++)
        {
            ref OverlayOcclusionEntry e = ref entries[i];
            ushort mask = 0;
            bool occluded = overflow;
            for (int j = 0; j < blockerCount; j++)
            {
                // Ancestor portals of the host always have an index <= its innermost enclosing portal.
                if (blockerIndex[j] > e.EnclosingPortalIndex && blockerIndex[j] != (int)e.NodeIndex)
                {
                    mask |= (ushort)(1 << j);
                    if (e.Bounds.Intersects(in blockers[j]))
                    {
                        occluded = true;
                    }
                }
            }

            e.BlockerMask = mask;
            e.Occluded = occluded;
            relevantBlockerMask |= mask;
        }

        return entryCount;
    }

    /// <summary>Finds the entry for <paramref name="hostId"/> in <paramref name="entries"/>, or <c>-1</c>.</summary>
    public static int IndexOfHost(ReadOnlySpan<OverlayOcclusionEntry> entries, uint hostId)
    {
        for (int i = 0; i < entries.Length; i++)
        {
            if (entries[i].HostId == hostId)
            {
                return i;
            }
        }

        return -1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryGetVisibleRect(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> boxes,
        ReadOnlySpan<VisualEffect> effects,
        uint idx,
        out OverlayRect rect)
    {
        rect = default;
        if (idx >= (uint)boxes.Length)
        {
            return false;
        }

        ref readonly LayoutBox b = ref boxes[(int)idx];
        if (!(b.Width > 0f) || !(b.Height > 0f))
        {
            return false;
        }

        float left = b.X;
        float top = b.Y;
        float width = b.Width;
        float height = b.Height;
        uint fxIdx = nodes[(int)idx].Style.VisualEffectIndex;
        if (fxIdx > 0 && fxIdx <= (uint)effects.Length)
        {
            ref readonly VisualEffect fx = ref effects[(int)(fxIdx - 1)];
            if (fx.Opacity <= 0.001f || MathF.Abs(fx.ScaleX) <= 0.001f || MathF.Abs(fx.ScaleY) <= 0.001f)
            {
                return false;
            }

            float sx = MathF.Abs(fx.ScaleX);
            float sy = MathF.Abs(fx.ScaleY);
            float pivotX = b.X + (b.Width * fx.OriginX);
            float pivotY = b.Y + (b.Height * fx.OriginY);
            float cx = pivotX + (((b.X + (b.Width * 0.5f)) - pivotX) * sx) + fx.TranslateX;
            float cy = pivotY + (((b.Y + (b.Height * 0.5f)) - pivotY) * sy) + fx.TranslateY;
            width = b.Width * sx;
            height = b.Height * sy;
            left = cx - (width * 0.5f);
            top = cy - (height * 0.5f);
        }

        rect = new OverlayRect(left, top, width, height);
        return true;
    }
}
