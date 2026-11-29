namespace Ravia;

/// <summary>
/// Computed visible item range and top/bottom spacer heights returned by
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

    /// <summary>Logical height of the top spacer emitted before <see cref="StartIndex"/>.</summary>
    public readonly float TopSpacerPx;

    /// <summary>Logical height of the bottom spacer emitted after <see cref="EndIndex"/>.</summary>
    public readonly float BottomSpacerPx;

    /// <summary>Creates a <see cref="VirtualizeWindow"/>.</summary>
    public VirtualizeWindow(int slotIndex, int startIndex, int endIndex, float topSpacerPx, float bottomSpacerPx)
    {
        SlotIndex = slotIndex;
        StartIndex = startIndex;
        EndIndex = endIndex;
        TopSpacerPx = topSpacerPx;
        BottomSpacerPx = bottomSpacerPx;
    }
}

/// <summary>
/// Pooled variable-height <c>&lt;Virtualize&gt;</c> prefix-sum table owned by <see cref="ComponentHost"/>.
/// Uses a delta-encoded Fenwick tree (<c>prefixSum(k) = k * estimated + fenwick(k)</c>) for O(log N)
/// windowing and dynamic post-layout height updates with 0 B steady-state GC allocation.
/// </summary>
public sealed class VirtualizeStateTable
{
    private const int InitialSlots = 8;
    private const int MaxVisibleTrackedItems = 256;
    private const float HeightUpdateEpsilon = 0.25f;

    private VirtualizeSlot?[] _slots = new VirtualizeSlot?[InitialSlots];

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

    /// <summary>
    /// Computes the visible item window and spacer heights for a <c>&lt;Virtualize&gt;</c> instance in O(log N)
    /// with 0 B steady-state GC allocation.
    /// </summary>
    public VirtualizeWindow BeginWindow(
        ComponentId ownerId,
        uint stableKey,
        int itemCount,
        float estimatedItemSize,
        int overscan,
        int resetKey,
        int enclosingScrollSlotIndex,
        float scrollOffsetY,
        float viewportHeight,
        float gapRow,
        uint currentFrame)
    {
        float safeEstimated = float.IsFinite(estimatedItemSize) && estimatedItemSize > 1f ? estimatedItemSize : 40f;
        int safeCount = Math.Max(0, itemCount);
        int safeOverscan = Math.Clamp(overscan, 0, 64);
        float safeGap = float.IsFinite(gapRow) && gapRow > 0f ? gapRow : 0f;
        float safeScrollY = float.IsFinite(scrollOffsetY) && scrollOffsetY > 0f ? scrollOffsetY : 0f;
        float safeViewportH = float.IsFinite(viewportHeight) && viewportHeight > 0f ? viewportHeight : safeEstimated * 10f;

        int slotIdx = FindOrAllocate(ownerId, stableKey);
        VirtualizeSlot slot = _slots[slotIdx]!;
        slot.VisitedFrame = currentFrame;
        slot.ScrollSlotIndex = enclosingScrollSlotIndex;
        slot.LastScrollOffsetY = safeScrollY;
        slot.LastViewportHeight = safeViewportH;
        slot.GapRow = safeGap;
        slot.VisibleCount = 0;

        bool needsReset =
            slot.ItemCount != safeCount ||
            slot.ResetKey != resetKey ||
            MathF.Abs(slot.EstimatedItemSize - safeEstimated) > 0.01f;

        if (needsReset)
        {
            slot.Reset(safeCount, safeEstimated, resetKey);
        }

        if (safeCount == 0)
        {
            return new VirtualizeWindow(slotIdx, 0, 0, 0f, 0f);
        }

        float rowStep = safeEstimated + safeGap;
        int firstVisible = slot.FindIndexForOffset(safeScrollY, safeGap);
        int lastVisible = slot.FindIndexForOffset(safeScrollY + safeViewportH, safeGap);
        int start = Math.Max(0, firstVisible - safeOverscan);
        int end = Math.Min(safeCount, lastVisible + 1 + safeOverscan);

        // Enforce fixed per-frame tracking cap so extremely small estimated heights never overflow the visible record table.
        if (end - start > MaxVisibleTrackedItems)
        {
            end = start + MaxVisibleTrackedItems;
        }

        float totalHeight = slot.GetPrefixHeight(safeCount, safeGap);
        if (safeCount > 0 && safeGap > 0f)
        {
            // Prefix height includes trailing gap per row; remove final trailing gap.
            totalHeight = MathF.Max(0f, totalHeight - safeGap);
        }

        float topOffset = slot.GetPrefixHeight(start, safeGap);
        float endOffset = slot.GetPrefixHeight(end, safeGap);
        // Compensate for Taffy inserting `gapRow` between a non-zero spacer and the adjacent item.
        float topSpacer = start > 0 ? MathF.Max(0f, topOffset - safeGap) : 0f;
        float bottomRaw = MathF.Max(0f, totalHeight - (end > 0 ? MathF.Max(0f, endOffset - safeGap) : 0f));
        float bottomSpacer = end < safeCount ? MathF.Max(0f, bottomRaw - safeGap) : 0f;
        _ = rowStep;

        return new VirtualizeWindow(slotIdx, start, end, topSpacer, bottomSpacer);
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

            bool dirty = false;
            float scrollDeltaCompensation = 0f;
            float cumulativeDelta = 0f;

            for (int v = 0; v < slot.VisibleCount; v++)
            {
                VisibleItemRecord rec = slot.VisibleItems[v];
                if (rec.ItemIndex < 0 || rec.ItemIndex >= slot.ItemCount || rec.NodeIndex >= (uint)boxCount)
                {
                    continue;
                }

                float measuredH = boxes[(int)rec.NodeIndex].Height;
                if (!float.IsFinite(measuredH) || measuredH <= 0f)
                {
                    continue;
                }

                float prevH = slot.GetItemHeight(rec.ItemIndex);
                float delta = measuredH - prevH;
                if (MathF.Abs(delta) > HeightUpdateEpsilon)
                {
                    // Subtract cumulative deltas already applied to earlier indices in this ascending pass
                    // so every item is classified against its pre-mutation top offset cleanly.
                    float origTop = slot.GetPrefixHeight(rec.ItemIndex, slot.GapRow) - cumulativeDelta;
                    slot.UpdateItemHeight(rec.ItemIndex, measuredH);
                    cumulativeDelta += delta;
                    if (origTop + prevH <= slot.LastScrollOffsetY + 0.5f)
                    {
                        scrollDeltaCompensation += delta;
                    }

                    // Only force an immediate re-render on initial Frame-1 settle; during steady scrolling,
                    // off-screen bottom overscan height updates are absorbed silently into the Fenwick tree
                    // unless an above-viewport item shifted the scroll anchor.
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
                scrollStates.TryGetMetrics(slot.ScrollSlotIndex, out _, out _, out _, out float actualVpH, out _, out _))
            {
                if (MathF.Abs(scrollDeltaCompensation) > 0.01f)
                {
                    scrollStates.CompensateOffsetY(slot.ScrollSlotIndex, scrollDeltaCompensation);
                    dirty = true;
                }

                if (actualVpH > 0f && MathF.Abs(actualVpH - slot.LastViewportHeight) > 1f)
                {
                    dirty = true;
                }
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

    /// <summary>Clears all virtualization state.</summary>
    public void Clear()
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            _slots[i]?.Release();
            _slots[i] = null;
        }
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
        public float EstimatedItemSize = 40f;
        public int ScrollSlotIndex = -1;
        public float LastScrollOffsetY;
        public float LastViewportHeight;
        public float GapRow;
        public uint VisitedFrame;
        public int VisibleCount;
        public bool HasInitialMeasurement;
        public readonly VisibleItemRecord[] VisibleItems = new VisibleItemRecord[MaxVisibleTrackedItems];

        private float[] _measuredHeights = Array.Empty<float>();
        private float[] _fenwick = Array.Empty<float>();

        public void Reset(int itemCount, float estimatedItemSize, int resetKey)
        {
            ItemCount = itemCount;
            EstimatedItemSize = estimatedItemSize;
            ResetKey = resetKey;
            HasInitialMeasurement = false;

            if (itemCount > _measuredHeights.Length)
            {
                int cap = Math.Max(64, itemCount);
                _measuredHeights = new float[cap];
                _fenwick = new float[cap + 1];
            }
            else if (itemCount > 0)
            {
                Array.Clear(_measuredHeights, 0, itemCount);
                Array.Clear(_fenwick, 0, itemCount + 1);
            }
        }

        public float GetItemHeight(int index)
        {
            float m = _measuredHeights[index];
            return m > 0f ? m : EstimatedItemSize;
        }

        public void UpdateItemHeight(int index, float newHeight)
        {
            float oldHeight = GetItemHeight(index);
            float delta = newHeight - oldHeight;
            _measuredHeights[index] = newHeight;
            FenwickAdd(index + 1, delta);
        }

        /// <summary>Returns cumulative height of items <c>[0 .. count)</c> including <paramref name="gapRow"/> per item.</summary>
        public float GetPrefixHeight(int count, float gapRow)
        {
            if (count <= 0)
            {
                return 0f;
            }

            int clamped = Math.Min(count, ItemCount);
            return (clamped * (EstimatedItemSize + gapRow)) + FenwickQuery(clamped);
        }

        /// <summary>Binary-searches the first item index whose bottom exceeds <paramref name="offsetY"/> in O(log N).</summary>
        public int FindIndexForOffset(float offsetY, float gapRow)
        {
            if (ItemCount <= 0 || offsetY <= 0f)
            {
                return 0;
            }

            int lo = 0;
            int hi = ItemCount - 1;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                float midEnd = GetPrefixHeight(mid + 1, gapRow);
                if (midEnd <= offsetY)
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
            _measuredHeights = Array.Empty<float>();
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
