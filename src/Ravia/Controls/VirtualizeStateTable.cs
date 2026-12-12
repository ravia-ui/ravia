namespace Ravia;

/// <summary>
/// Computed visible item range and leading/trailing spacer extents returned by
/// <see cref="VirtualizeStateTable.BeginWindow"/> with 0 B GC allocation.
/// </summary>
public readonly struct VirtualizeWindow
{
    /// <summary>Internal slot index used when recording rendered item wrapper nodes.</summary>
    public readonly int SlotIndex;

    /// <summary>Inclusive first visible item index (<c>0..ItemCount</c>).</summary>
    public readonly int StartIndex;

    /// <summary>Exclusive last visible item index (<c>StartIndex..ItemCount</c>).</summary>
    public readonly int EndIndex;

    /// <summary>Logical extent of the leading spacer (height when vertical, width when horizontal) emitted before <see cref="StartIndex"/>.</summary>
    public readonly float TopSpacerPx;

    /// <summary>Logical extent of the trailing spacer (height when vertical, width when horizontal) emitted after <see cref="EndIndex"/>.</summary>
    public readonly float BottomSpacerPx;

    /// <summary>Axis along which this virtualized window lays out items and spacers.</summary>
    public readonly Orientation Orientation;

    /// <summary>Axis-neutral alias for <see cref="TopSpacerPx"/> (top height when vertical, left width when horizontal).</summary>
    public float LeadingSpacerPx => TopSpacerPx;

    /// <summary>Axis-neutral alias for <see cref="BottomSpacerPx"/> (bottom height when vertical, right width when horizontal).</summary>
    public float TrailingSpacerPx => BottomSpacerPx;

    /// <summary>Creates a vertical <see cref="VirtualizeWindow"/>.</summary>
    public VirtualizeWindow(int slotIndex, int startIndex, int endIndex, float topSpacerPx, float bottomSpacerPx)
        : this(slotIndex, startIndex, endIndex, topSpacerPx, bottomSpacerPx, Orientation.Vertical)
    {
    }

    /// <summary>Creates a <see cref="VirtualizeWindow"/> with an explicit <paramref name="orientation"/>.</summary>
    public VirtualizeWindow(
        int slotIndex,
        int startIndex,
        int endIndex,
        float topSpacerPx,
        float bottomSpacerPx,
        Orientation orientation)
    {
        SlotIndex = slotIndex;
        StartIndex = startIndex;
        EndIndex = endIndex;
        TopSpacerPx = topSpacerPx;
        BottomSpacerPx = bottomSpacerPx;
        Orientation = orientation;
    }
}

/// <summary>
/// Pooled variable-height <c>&lt;Virtualize&gt;</c> prefix-sum table owned by <see cref="ComponentHost"/>.
/// Uses a delta-encoded Fenwick tree (<c>prefixSum(k) = k * estimated + fenwick(k)</c>) for O(log N)
/// windowing and dynamic post-layout height updates with 0 B steady-state GC allocation.
/// </summary>
public sealed partial class VirtualizeStateTable
{
    private const int InitialSlots = 8;
    private const int MaxVisibleTrackedItems = 256;
    private const float HeightUpdateEpsilon = 0.25f;

    private VirtualizeSlot?[] _slots = new VirtualizeSlot?[InitialSlots];
    private ulong _touchSeq;

    internal ulong CurrentTouchSeq => _touchSeq;

    /// <summary>True when at least one <c>&lt;Virtualize&gt;</c> slot is mounted in this table.</summary>
    public bool HasAnySlots
    {
        get
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i] is { InUse: true })
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>True when at least one <c>&lt;Virtualize&gt;</c> slot has a pending scroll-into-view settle pass.</summary>
    public bool HasPendingEnsureVisible
    {
        get
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i] is { InUse: true, PendingEnsureVisibleIndex: >= 0, PendingEnsureVisiblePassesRemaining: > 0 })
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Marks owners of any <c>&lt;Virtualize&gt;</c> slots bound to <paramref name="scrollSlotIndex"/> dirty.</summary>
    internal void MarkScrollSlotDirty(int scrollSlotIndex, IComponentHost host)
    {
        if (scrollSlotIndex < 0)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            VirtualizeSlot? slot = _slots[i];
            if (slot is { InUse: true } && slot.ScrollSlotIndex == scrollSlotIndex)
            {
                host.MarkComponentDirty(slot.OwnerId);
            }
        }
    }

    /// <summary>
    /// Computes the visible item window and leading/trailing spacer extents for a <c>&lt;Virtualize&gt;</c>
    /// instance along <paramref name="orientation"/> in O(log N) with 0 B steady-state GC allocation.
    /// </summary>
    public VirtualizeWindow BeginWindow(
        ComponentId ownerId,
        uint stableKey,
        int itemCount,
        float estimatedItemSize,
        int overscan,
        int resetKey,
        int enclosingScrollSlotIndex,
        float scrollOffset,
        float viewportExtent,
        float gap,
        uint currentFrame,
        Orientation orientation = Orientation.Vertical) =>
        BeginWindowCore(
            ownerId,
            stableKey,
            itemCount,
            estimatedItemSize,
            overscan,
            resetKey,
            enclosingScrollSlotIndex,
            scrollOffset,
            viewportExtent,
            gap,
            currentFrame,
            orientation,
            ensureVisibleIndex: -1,
            ensureVisibleMargin: 0f,
            ensureVisibleKey: 0,
            scrollStates: null,
            out _,
            out _);

    internal VirtualizeWindow BeginWindowCore(
        ComponentId ownerId,
        uint stableKey,
        int itemCount,
        float estimatedItemSize,
        int overscan,
        int resetKey,
        int enclosingScrollSlotIndex,
        float scrollOffset,
        float viewportExtent,
        float gap,
        uint currentFrame,
        Orientation orientation,
        int ensureVisibleIndex,
        float ensureVisibleMargin,
        int ensureVisibleKey,
        ScrollStateTable? scrollStates,
        out bool scrollOffsetAdjusted,
        out float adjustedScrollOffset)
    {
        scrollOffsetAdjusted = false;
        adjustedScrollOffset = scrollOffset;

        float safeEstimated = float.IsFinite(estimatedItemSize) && estimatedItemSize > 1f ? estimatedItemSize : 40f;
        int safeCount = Math.Max(0, itemCount);
        int safeOverscan = Math.Clamp(overscan, 0, 64);
        float safeGap = float.IsFinite(gap) && gap > 0f ? gap : 0f;
        float safeScroll = float.IsFinite(scrollOffset) && scrollOffset > 0f ? scrollOffset : 0f;
        float safeViewport = float.IsFinite(viewportExtent) && viewportExtent > 0f ? viewportExtent : safeEstimated * 10f;
        float safeMargin = float.IsFinite(ensureVisibleMargin) && ensureVisibleMargin > 0f ? ensureVisibleMargin : 0f;

        int slotIdx = FindOrAllocate(ownerId, stableKey);
        VirtualizeSlot slot = _slots[slotIdx]!;
        slot.VisitedFrame = currentFrame;
        slot.LastTouchSeq = ++_touchSeq;
        slot.ScrollSlotIndex = enclosingScrollSlotIndex;
        slot.Gap = safeGap;
        slot.VisibleCount = 0;
        slot.IsSectionMode = false;
        slot.SectionStartOffset = 0f;
        slot.ContainerNodeIndex = ElementNode.NoneIndex;

        bool needsReset =
            slot.ItemCount != safeCount ||
            slot.ResetKey != resetKey ||
            slot.Orientation != orientation ||
            MathF.Abs(slot.EstimatedItemSize - safeEstimated) > 0.01f;

        if (needsReset)
        {
            slot.Reset(safeCount, safeEstimated, resetKey, orientation);
        }

        if (safeCount == 0)
        {
            slot.LastScrollOffset = safeScroll;
            slot.LastViewportExtent = safeViewport;
            slot.LastEnsureVisibleIndex = ensureVisibleIndex;
            slot.LastEnsureVisibleKey = ensureVisibleKey;
            slot.PendingEnsureVisibleIndex = -1;
            slot.PendingEnsureVisiblePassesRemaining = 0;
            return new VirtualizeWindow(slotIdx, 0, 0, 0f, 0f, orientation);
        }

        float totalExtent = slot.GetPrefixExtent(safeCount, safeGap);
        if (safeCount > 0 && safeGap > 0f)
        {
            // Prefix extent includes trailing gap per item; remove final trailing gap.
            totalExtent = MathF.Max(0f, totalExtent - safeGap);
        }

        bool isHorizontal = orientation == Orientation.Horizontal;
        bool ensureRequested =
            ensureVisibleIndex >= 0 &&
            ensureVisibleIndex < safeCount &&
            (ensureVisibleIndex != slot.LastEnsureVisibleIndex ||
             ensureVisibleKey != slot.LastEnsureVisibleKey ||
             needsReset);

        slot.LastEnsureVisibleIndex = ensureVisibleIndex;
        slot.LastEnsureVisibleKey = ensureVisibleKey;

        if (ensureRequested &&
            enclosingScrollSlotIndex >= 0 &&
            scrollStates is not null &&
            scrollStates.TryGetSlotLayoutInfo(
                enclosingScrollSlotIndex,
                out _,
                out _,
                out bool hasMeasuredLayout,
                out bool allowsX,
                out bool allowsY))
        {
            bool axisAllowed = isHorizontal ? allowsX : allowsY;
            if (axisAllowed)
            {
                slot.PendingEnsureVisibleIndex = ensureVisibleIndex;
                slot.PendingEnsureVisibleMargin = safeMargin;
                slot.PendingEnsureVisiblePassesRemaining = 2;

                if (hasMeasuredLayout && safeViewport > 0f)
                {
                    float itemStart = slot.GetPrefixExtent(ensureVisibleIndex, safeGap);
                    float itemEnd = itemStart + slot.GetItemExtent(ensureVisibleIndex);
                    float maxOff = MathF.Max(0f, totalExtent - safeViewport);
                    float target = ScrollStateTable.ComputeEnsureVisibleOffset(
                        safeScroll,
                        safeViewport,
                        itemStart,
                        itemEnd,
                        safeMargin,
                        maxOff);

                    if (MathF.Abs(target - safeScroll) > 0.5f)
                    {
                        float? tx = isHorizontal ? target : null;
                        float? ty = isHorizontal ? null : target;
                        float minW = isHorizontal ? totalExtent : 0f;
                        float minH = isHorizontal ? 0f : totalExtent;
                        if (scrollStates.TrySetOffsetImmediate(
                                enclosingScrollSlotIndex,
                                tx,
                                ty,
                                minW,
                                minH,
                                out float appliedX,
                                out float appliedY))
                        {
                            safeScroll = isHorizontal ? appliedX : appliedY;
                            scrollOffsetAdjusted = true;
                            adjustedScrollOffset = safeScroll;
                        }
                    }
                }
            }
            else
            {
                slot.PendingEnsureVisibleIndex = -1;
                slot.PendingEnsureVisiblePassesRemaining = 0;
            }
        }
        else if (ensureVisibleIndex < 0 || ensureVisibleIndex >= safeCount)
        {
            slot.PendingEnsureVisibleIndex = -1;
            slot.PendingEnsureVisiblePassesRemaining = 0;
        }

        slot.LastScrollOffset = safeScroll;
        slot.LastViewportExtent = safeViewport;

        int firstVisible = slot.FindIndexForOffset(safeScroll, safeGap);
        int lastVisible = slot.FindIndexForOffset(safeScroll + safeViewport, safeGap);
        int start = Math.Max(0, firstVisible - safeOverscan);
        int end = Math.Min(safeCount, lastVisible + 1 + safeOverscan);

        // Enforce fixed per-frame tracking cap so extremely small estimated extents never overflow the visible record table.
        if (end - start > MaxVisibleTrackedItems)
        {
            end = start + MaxVisibleTrackedItems;
        }

        float leadingOffset = slot.GetPrefixExtent(start, safeGap);
        float endOffset = slot.GetPrefixExtent(end, safeGap);
        // Compensate for Taffy inserting gap between a non-zero spacer and the adjacent item.
        float leadingSpacer = start > 0 ? MathF.Max(0f, leadingOffset - safeGap) : 0f;
        float trailingRaw = MathF.Max(0f, totalExtent - (end > 0 ? MathF.Max(0f, endOffset - safeGap) : 0f));
        float trailingSpacer = end < safeCount ? MathF.Max(0f, trailingRaw - safeGap) : 0f;

        return new VirtualizeWindow(slotIdx, start, end, leadingSpacer, trailingSpacer, orientation);
    }

    /// <summary>Records the emitted wrapper <see cref="ElementNode"/> index for <paramref name="itemIndex"/>.</summary>
    public void RecordItemNode(int slotIndex, int itemIndex, uint wrapperNodeIndex)
    {
        if ((uint)slotIndex >= (uint)_slots.Length)
        {
            return;
        }

        VirtualizeSlot? slot = _slots[slotIndex];
        if (slot is null || !slot.InUse || slot.VisibleCount >= MaxVisibleTrackedItems)
        {
            return;
        }

        slot.VisibleItems[slot.VisibleCount++] = new VisibleItemRecord(itemIndex, wrapperNodeIndex);
    }

    /// <summary>
    /// Reads measured <see cref="LayoutBox.Height"/> values for rendered items, updates the delta Fenwick
    /// tree in O(log N), applies above-viewport scroll-anchor compensation, and marks components dirty when
    /// heights or enclosing scroll viewport metrics changed.
    /// </summary>
    public void SyncFromLayout(FrameArena arena, ScrollStateTable scrollStates, IComponentHost host, uint currentFrame = 0)
    {
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        int boxCount = boxes.Length;

        for (int i = 0; i < _slots.Length; i++)
        {
            VirtualizeSlot? slot = _slots[i];
            if (slot is null || !slot.InUse || (currentFrame != 0 && slot.VisitedFrame != currentFrame))
            {
                continue;
            }

            bool isHorizontal = slot.Orientation == Orientation.Horizontal;
            bool dirty = SyncSectionContainerOffset(slot, arena, boxes, scrollStates, isHorizontal);
            float scrollDeltaCompensation = 0f;
            float cumulativeDelta = 0f;

            for (int v = 0; v < slot.VisibleCount; v++)
            {
                VisibleItemRecord rec = slot.VisibleItems[v];
                if (rec.ItemIndex < 0 || rec.ItemIndex >= slot.ItemCount || rec.NodeIndex >= (uint)boxCount)
                {
                    continue;
                }

                LayoutBox itemBox = boxes[(int)rec.NodeIndex];
                float measuredExtent = isHorizontal ? itemBox.Width : itemBox.Height;
                if (!float.IsFinite(measuredExtent) || measuredExtent <= 0f)
                {
                    continue;
                }

                float prevExtent = slot.GetItemExtent(rec.ItemIndex);
                float delta = measuredExtent - prevExtent;
                if (MathF.Abs(delta) > HeightUpdateEpsilon)
                {
                    // Subtract cumulative deltas already applied to earlier indices in this ascending pass
                    // so every item is classified against its pre-mutation leading offset cleanly.
                    float origLeading = slot.GetPrefixExtent(rec.ItemIndex, slot.Gap) - cumulativeDelta;
                    slot.UpdateItemExtent(rec.ItemIndex, measuredExtent);
                    cumulativeDelta += delta;
                    if (slot.SectionStartOffset + origLeading + prevExtent <= slot.LastScrollOffset + 0.5f)
                    {
                        scrollDeltaCompensation += delta;
                    }

                    // Only force an immediate re-render on initial Frame-1 settle; during steady scrolling,
                    // off-screen trailing overscan extent updates are absorbed silently into the Fenwick tree
                    // unless a pre-viewport item shifted the scroll anchor.
                    if (!slot.HasInitialMeasurement)
                    {
                        dirty = true;
                    }
                }
            }

            if (slot.VisibleCount > 0)
            {
                slot.HasInitialMeasurement = true;
            }

            if (slot.ScrollSlotIndex >= 0 &&
                scrollStates.TryGetMetrics(
                    slot.ScrollSlotIndex,
                    out float actualOffX,
                    out float actualOffY,
                    out float actualVpW,
                    out float actualVpH,
                    out float actualContentW,
                    out float actualContentH))
            {
                if (MathF.Abs(scrollDeltaCompensation) > 0.01f)
                {
                    if (isHorizontal)
                    {
                        scrollStates.CompensateOffsetX(slot.ScrollSlotIndex, scrollDeltaCompensation);
                        actualOffX = MathF.Max(0f, actualOffX + scrollDeltaCompensation);
                    }
                    else
                    {
                        scrollStates.CompensateOffsetY(slot.ScrollSlotIndex, scrollDeltaCompensation);
                        actualOffY = MathF.Max(0f, actualOffY + scrollDeltaCompensation);
                    }

                    // Anchor compensation mutates the enclosing scroll offset: dirty the scroll owner
                    // (<ScrollView>/<CustomScrollView>) too so contentNode.ScrollOffset is re-emitted.
                    scrollStates.NotifyScrollOffsetMutated(slot.ScrollSlotIndex, host);
                    dirty = true;
                }

                float actualVpExtent = isHorizontal ? actualVpW : actualVpH;
                float compareVpExtent = actualVpExtent;
                if (!isHorizontal &&
                    scrollStates.TryGetSliverContentMetrics(slot.ScrollSlotIndex, out _, out float sliverBodyVpH) &&
                    sliverBodyVpH > 0f)
                {
                    compareVpExtent = sliverBodyVpH;
                }

                if (compareVpExtent > 0f && MathF.Abs(compareVpExtent - slot.LastViewportExtent) > 1f)
                {
                    dirty = true;
                }

                if (slot.PendingEnsureVisibleIndex >= 0 &&
                    SettlePendingEnsureVisible(
                        slot,
                        arena,
                        boxes,
                        scrollStates,
                        isHorizontal,
                        actualOffX,
                        actualOffY,
                        actualVpExtent,
                        isHorizontal ? actualContentW : actualContentH))
                {
                    scrollStates.NotifyScrollOffsetMutated(slot.ScrollSlotIndex, host);
                    dirty = true;
                }
            }
            else if (slot.PendingEnsureVisibleIndex >= 0)
            {
                slot.PendingEnsureVisibleIndex = -1;
                slot.PendingEnsureVisiblePassesRemaining = 0;
            }

            if (dirty)
            {
                host.MarkComponentDirty(slot.OwnerId);
            }
        }
    }

    /// <summary>Rebases tracked item wrapper node indices for a memoized component subtree.</summary>
    public void RebaseForComponent(ComponentId ownerId, long nodeDelta, uint currentFrame)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            VirtualizeSlot? slot = _slots[i];
            if (slot is null || !slot.InUse || slot.OwnerId.Value != ownerId.Value)
            {
                continue;
            }

            slot.VisitedFrame = currentFrame;
            if (slot.ContainerNodeIndex != ElementNode.NoneIndex)
            {
                slot.ContainerNodeIndex = (uint)((long)slot.ContainerNodeIndex + nodeDelta);
            }

            for (int v = 0; v < slot.VisibleCount; v++)
            {
                uint prev = slot.VisibleItems[v].NodeIndex;
                if (prev != ElementNode.NoneIndex)
                {
                    slot.VisibleItems[v] = new VisibleItemRecord(
                        slot.VisibleItems[v].ItemIndex,
                        (uint)((long)prev + nodeDelta));
                }
            }
        }
    }

    /// <summary>Prunes conditionally unrendered virtualization slots whose <c>VisitedFrame</c> differs from <paramref name="currentFrame"/>.</summary>
    public void PruneUnvisited(uint currentFrame)
    {
        if (currentFrame == 0)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            VirtualizeSlot? slot = _slots[i];
            if (slot is not null && slot.InUse && slot.VisitedFrame != currentFrame)
            {
                slot.Release();
                _slots[i] = null;
            }
        }
    }

    /// <summary>Releases all virtualization slots (and their Fenwick buffers) owned by an unmounted component.</summary>
    public void ReleaseForComponent(ComponentId ownerId)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            VirtualizeSlot? slot = _slots[i];
            if (slot is not null && slot.InUse && slot.OwnerId.Value == ownerId.Value)
            {
                slot.Release();
                _slots[i] = null;
            }
        }
    }

    /// <summary>Rolls back virtualization slots touched after <paramref name="touchSeqBefore"/> inside a failed <see cref="ErrorBoundary"/> try.</summary>
    internal void RollbackFromTouchSeq(ulong touchSeqBefore)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            VirtualizeSlot? slot = _slots[i];
            if (slot is not null && slot.InUse && slot.LastTouchSeq > touchSeqBefore)
            {
                slot.Release();
                _slots[i] = null;
            }
        }
    }

    /// <summary>Clears all virtualization state.</summary>
    public void Clear()
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            _slots[i]?.Release();
            _slots[i] = null;
        }
    }

    private static bool SettlePendingEnsureVisible(
        VirtualizeSlot slot,
        FrameArena arena,
        ReadOnlySpan<LayoutBox> boxes,
        ScrollStateTable scrollStates,
        bool isHorizontal,
        float actualOffX,
        float actualOffY,
        float actualVpExtent,
        float actualContentExtent)
    {
        int targetIdx = slot.PendingEnsureVisibleIndex;
        if (targetIdx < 0 ||
            targetIdx >= slot.ItemCount ||
            slot.PendingEnsureVisiblePassesRemaining <= 0 ||
            actualVpExtent <= 0f ||
            !scrollStates.TryGetSlotLayoutInfo(
                slot.ScrollSlotIndex,
                out _,
                out uint contentNodeIdx,
                out bool hasMeasuredLayout,
                out bool allowsX,
                out bool allowsY))
        {
            slot.PendingEnsureVisibleIndex = -1;
            slot.PendingEnsureVisiblePassesRemaining = 0;
            return false;
        }

        bool axisAllowed = isHorizontal ? allowsX : allowsY;
        if (!axisAllowed || !hasMeasuredLayout)
        {
            slot.PendingEnsureVisibleIndex = -1;
            slot.PendingEnsureVisiblePassesRemaining = 0;
            return false;
        }

        slot.PendingEnsureVisiblePassesRemaining--;
        float currentOffset = isHorizontal ? actualOffX : actualOffY;
        float margin = slot.PendingEnsureVisibleMargin;

        // Stage 1 / 2: if target item is currently rendered, refine using its exact laid-out
        // content-space bounds (accounting for prefix siblings, padding, and variable sizes).
        uint renderedNodeIdx = ElementNode.NoneIndex;
        for (int v = 0; v < slot.VisibleCount; v++)
        {
            if (slot.VisibleItems[v].ItemIndex == targetIdx)
            {
                renderedNodeIdx = slot.VisibleItems[v].NodeIndex;
                break;
            }
        }

        float itemStart;
        float itemEnd;
        float minContentFloor = actualContentExtent;
        bool wasRendered = false;

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        if (renderedNodeIdx != ElementNode.NoneIndex &&
            renderedNodeIdx < (uint)boxes.Length &&
            contentNodeIdx < (uint)nodes.Length &&
            contentNodeIdx < (uint)boxes.Length)
        {
            wasRendered = true;
            ScrollStateTable.ComputeContentSpaceBounds(
                in boxes[(int)renderedNodeIdx],
                in boxes[(int)contentNodeIdx],
                in nodes[(int)contentNodeIdx],
                out float cx,
                out float cy,
                out float cw,
                out float ch);
            itemStart = isHorizontal ? cx : cy;
            itemEnd = itemStart + (isHorizontal ? cw : ch);
        }
        else
        {
            float fenwickTotal = slot.GetPrefixExtent(slot.ItemCount, slot.Gap);
            if (slot.ItemCount > 0 && slot.Gap > 0f)
            {
                fenwickTotal = MathF.Max(0f, fenwickTotal - slot.Gap);
            }

            float sectionOffset = slot.IsSectionMode ? slot.SectionStartOffset : 0f;
            float sliverExtra = isHorizontal ? 0f : scrollStates.GetSliverExtraContentHeightY(slot.ScrollSlotIndex);
            minContentFloor = MathF.Max(actualContentExtent, sectionOffset + fenwickTotal + sliverExtra);
            itemStart = sectionOffset + slot.GetPrefixExtent(targetIdx, slot.Gap);
            itemEnd = itemStart + slot.GetItemExtent(targetIdx);
        }

        float maxOff = MathF.Max(0f, minContentFloor - actualVpExtent);
        float targetOffset = scrollStates.ComputeEnsureVisibleOffsetForSlot(
            slot.ScrollSlotIndex,
            isHorizontal,
            itemStart,
            itemEnd,
            margin,
            maxOff);

        bool moved = false;
        if (MathF.Abs(targetOffset - currentOffset) > 0.5f)
        {
            float? tx = isHorizontal ? targetOffset : null;
            float? ty = isHorizontal ? null : targetOffset;
            float minW = isHorizontal ? minContentFloor : 0f;
            float minH = isHorizontal ? 0f : minContentFloor;
            moved = scrollStates.TrySetOffsetImmediate(
                slot.ScrollSlotIndex,
                tx,
                ty,
                minW,
                minH,
                out _,
                out _);
        }

        if ((wasRendered && !moved) || slot.PendingEnsureVisiblePassesRemaining <= 0)
        {
            slot.PendingEnsureVisibleIndex = -1;
            slot.PendingEnsureVisiblePassesRemaining = 0;
        }

        return moved;
    }

    private int FindOrAllocate(ComponentId ownerId, uint stableKey)
    {
        int freeIdx = -1;
        for (int i = 0; i < _slots.Length; i++)
        {
            VirtualizeSlot? s = _slots[i];
            if (s is not null && s.InUse && s.OwnerId.Value == ownerId.Value && s.StableKey == stableKey)
            {
                return i;
            }

            if (freeIdx < 0 && (s is null || !s.InUse))
            {
                freeIdx = i;
            }
        }

        if (freeIdx < 0)
        {
            freeIdx = _slots.Length;
            Array.Resize(ref _slots, _slots.Length * 2);
        }

        VirtualizeSlot slot = _slots[freeIdx] ?? new VirtualizeSlot();
        slot.InUse = true;
        slot.OwnerId = ownerId;
        slot.StableKey = stableKey;
        slot.ItemCount = -1;
        _slots[freeIdx] = slot;
        return freeIdx;
    }

    private readonly struct VisibleItemRecord
    {
        public readonly int ItemIndex;
        public readonly uint NodeIndex;

        public VisibleItemRecord(int itemIndex, uint nodeIndex)
        {
            ItemIndex = itemIndex;
            NodeIndex = nodeIndex;
        }
    }

    private sealed class VirtualizeSlot
    {
        public bool InUse;
        public ComponentId OwnerId;
        public uint StableKey;
        public int ItemCount = -1;
        public int ResetKey;
        public Orientation Orientation;
        public float EstimatedItemSize = 40f;
        public int ScrollSlotIndex = -1;
        public float SectionStartOffset;
        public uint ContainerNodeIndex = ElementNode.NoneIndex;
        public bool IsSectionMode;
        public float LastScrollOffset;
        public float LastViewportExtent;
        public float Gap;
        public uint VisitedFrame;
        public ulong LastTouchSeq;
        public int VisibleCount;
        public bool HasInitialMeasurement;
        public int LastEnsureVisibleIndex = -1;
        public int LastEnsureVisibleKey;
        public int PendingEnsureVisibleIndex = -1;
        public float PendingEnsureVisibleMargin;
        public int PendingEnsureVisiblePassesRemaining;
        public readonly VisibleItemRecord[] VisibleItems = new VisibleItemRecord[MaxVisibleTrackedItems];

        private float[] _measuredExtents = Array.Empty<float>();
        private float[] _fenwick = Array.Empty<float>();

        public void Reset(int itemCount, float estimatedItemSize, int resetKey, Orientation orientation)
        {
            ItemCount = itemCount;
            EstimatedItemSize = estimatedItemSize;
            ResetKey = resetKey;
            Orientation = orientation;
            HasInitialMeasurement = false;

            if (itemCount > _measuredExtents.Length)
            {
                int cap = Math.Max(64, itemCount);
                _measuredExtents = new float[cap];
                _fenwick = new float[cap + 1];
            }
            else if (itemCount > 0)
            {
                Array.Clear(_measuredExtents, 0, itemCount);
                Array.Clear(_fenwick, 0, itemCount + 1);
            }
        }

        public float GetItemExtent(int index)
        {
            float m = _measuredExtents[index];
            return m > 0f ? m : EstimatedItemSize;
        }

        public void UpdateItemExtent(int index, float newExtent)
        {
            float oldExtent = GetItemExtent(index);
            float delta = newExtent - oldExtent;
            _measuredExtents[index] = newExtent;
            FenwickAdd(index + 1, delta);
        }

        /// <summary>Returns cumulative extent of items <c>[0 .. count)</c> including <paramref name="gap"/> per item.</summary>
        public float GetPrefixExtent(int count, float gap)
        {
            if (count <= 0)
            {
                return 0f;
            }

            int clamped = Math.Min(count, ItemCount);
            return (clamped * (EstimatedItemSize + gap)) + FenwickQuery(clamped);
        }

        /// <summary>Binary-searches the first item index whose trailing edge exceeds <paramref name="offset"/> in O(log N).</summary>
        public int FindIndexForOffset(float offset, float gap)
        {
            if (ItemCount <= 0 || offset <= 0f)
            {
                return 0;
            }

            int lo = 0;
            int hi = ItemCount - 1;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                float midEnd = GetPrefixExtent(mid + 1, gap);
                if (midEnd <= offset)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid;
                }
            }

            return lo;
        }

        public void Release()
        {
            InUse = false;
            VisibleCount = 0;
            ItemCount = -1;
            LastEnsureVisibleIndex = -1;
            LastEnsureVisibleKey = 0;
            PendingEnsureVisibleIndex = -1;
            PendingEnsureVisibleMargin = 0f;
            PendingEnsureVisiblePassesRemaining = 0;
            SectionStartOffset = 0f;
            ContainerNodeIndex = ElementNode.NoneIndex;
            IsSectionMode = false;
            _measuredExtents = Array.Empty<float>();
            _fenwick = Array.Empty<float>();
        }

        private void FenwickAdd(int oneBasedIdx, float delta)
        {
            int n = ItemCount;
            for (int i = oneBasedIdx; i <= n; i += i & -i)
            {
                _fenwick[i] += delta;
            }
        }

        private float FenwickQuery(int oneBasedCount)
        {
            float sum = 0f;
            for (int i = oneBasedCount; i > 0; i -= i & -i)
            {
                sum += _fenwick[i];
            }

            return sum;
        }
    }
}
