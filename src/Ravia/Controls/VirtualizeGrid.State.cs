namespace Ravia;

public sealed partial class VirtualizeStateTable
{
    /// <summary>
    /// Computes a section-offset-aware visible item/row window in <c>O(log N)</c> strictly in
    /// <c>contentNode</c>-space coordinates (<paramref name="contentScrollOffset"/>, <paramref name="bodyViewportExtent"/>)
    /// with <c>0 B</c> steady-state GC allocation. Completely off-screen sections collapse to an
    /// <c>O(1)</c> empty window (<c>[0, 0)</c>) with a single spacer equal to total section extent.
    /// </summary>
    internal VirtualizeWindow BeginSectionWindow(
        ComponentId ownerId,
        uint stableKey,
        int itemCount,
        float estimatedItemSize,
        int overscan,
        int resetKey,
        int enclosingScrollSlotIndex,
        float contentScrollOffset,
        float bodyViewportExtent,
        float gap,
        float estimatedSectionStartOffset,
        uint containerNodeIndex,
        uint currentFrame,
        Orientation orientation,
        int ensureVisibleIndex,
        float ensureVisibleMargin,
        int ensureVisibleKey,
        ScrollStateTable? scrollStates,
        out bool scrollOffsetAdjusted,
        out float adjustedContentScrollOffset,
        out float totalSectionExtent)
    {
        scrollOffsetAdjusted = false;
        adjustedContentScrollOffset = contentScrollOffset;
        totalSectionExtent = 0f;

        float safeEstimated = float.IsFinite(estimatedItemSize) && estimatedItemSize > 1f ? estimatedItemSize : 40f;
        int safeCount = Math.Max(0, itemCount);
        int safeOverscan = Math.Clamp(overscan, 0, 64);
        float safeGap = float.IsFinite(gap) && gap > 0f ? gap : 0f;
        float safeScroll = float.IsFinite(contentScrollOffset) && contentScrollOffset > 0f ? contentScrollOffset : 0f;
        float safeViewport = float.IsFinite(bodyViewportExtent) && bodyViewportExtent > 0f
            ? bodyViewportExtent
            : safeEstimated * 10f;
        float safeMargin = float.IsFinite(ensureVisibleMargin) && ensureVisibleMargin > 0f ? ensureVisibleMargin : 0f;

        int slotIdx = FindOrAllocate(ownerId, stableKey);
        VirtualizeSlot slot = _slots[slotIdx]!;
        slot.VisitedFrame = currentFrame;
        slot.LastTouchSeq = ++_touchSeq;
        slot.ScrollSlotIndex = enclosingScrollSlotIndex;
        slot.Gap = safeGap;
        slot.VisibleCount = 0;
        slot.IsSectionMode = true;
        slot.ContainerNodeIndex = containerNodeIndex;

        bool needsReset =
            slot.ItemCount != safeCount ||
            slot.ResetKey != resetKey ||
            slot.Orientation != orientation ||
            MathF.Abs(slot.EstimatedItemSize - safeEstimated) > 0.01f;

        if (needsReset)
        {
            slot.Reset(safeCount, safeEstimated, resetKey, orientation);
        }

        if (!slot.HasInitialMeasurement &&
            slot.SectionStartOffset <= 0f &&
            float.IsFinite(estimatedSectionStartOffset) &&
            estimatedSectionStartOffset > 0f)
        {
            slot.SectionStartOffset = estimatedSectionStartOffset;
        }

        float sectionStart = slot.SectionStartOffset;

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
            totalExtent = MathF.Max(0f, totalExtent - safeGap);
        }

        totalSectionExtent = totalExtent;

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

                if (hasMeasuredLayout &&
                    safeViewport > 0f &&
                    scrollStates.TryGetMetrics(
                        enclosingScrollSlotIndex,
                        out _,
                        out _,
                        out float vpW,
                        out float vpH,
                        out float contentW,
                        out float contentH))
                {
                    float itemStart = sectionStart + slot.GetPrefixExtent(ensureVisibleIndex, safeGap);
                    float itemEnd = itemStart + slot.GetItemExtent(ensureVisibleIndex);
                    float sliverExtra = isHorizontal ? 0f : scrollStates.GetSliverExtraContentHeightY(enclosingScrollSlotIndex);
                    float minContentFloor = MathF.Max(
                        isHorizontal ? contentW : contentH,
                        sectionStart + totalExtent + sliverExtra);
                    float fullVp = isHorizontal ? vpW : vpH;
                    float maxOff = MathF.Max(0f, minContentFloor - fullVp);
                    float targetRaw = scrollStates.ComputeEnsureVisibleOffsetForSlot(
                        enclosingScrollSlotIndex,
                        isHorizontal,
                        itemStart,
                        itemEnd,
                        safeMargin,
                        maxOff);

                    float? tx = isHorizontal ? targetRaw : null;
                    float? ty = isHorizontal ? null : targetRaw;
                    float minW = isHorizontal ? minContentFloor : 0f;
                    float minH = isHorizontal ? 0f : minContentFloor;
                    if (scrollStates.TrySetOffsetImmediate(
                            enclosingScrollSlotIndex,
                            tx,
                            ty,
                            minW,
                            minH,
                            out float appliedX,
                            out float appliedY))
                    {
                        safeScroll = isHorizontal
                            ? appliedX
                            : scrollStates.ConvertRawToContentScrollY(enclosingScrollSlotIndex, appliedY);
                        scrollOffsetAdjusted = true;
                        adjustedContentScrollOffset = safeScroll;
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

        float overscanExtent = safeOverscan * (safeEstimated + safeGap);
        float sectionEnd = sectionStart + totalExtent;
        if (sectionEnd < safeScroll - overscanExtent || sectionStart > safeScroll + safeViewport + overscanExtent)
        {
            // Section lies completely outside the overscan window: collapse to O(1) single placeholder spacer.
            return new VirtualizeWindow(slotIdx, 0, 0, totalExtent, 0f, orientation);
        }

        float localScroll = MathF.Max(0f, safeScroll - sectionStart);
        float localEnd = MathF.Max(0f, (safeScroll + safeViewport) - sectionStart);

        int firstVisible = slot.FindIndexForOffset(localScroll, safeGap);
        int lastVisible = slot.FindIndexForOffset(localEnd, safeGap);
        int start = Math.Max(0, firstVisible - safeOverscan);
        int end = Math.Min(safeCount, lastVisible + 1 + safeOverscan);

        if (end - start > MaxVisibleTrackedItems)
        {
            end = start + MaxVisibleTrackedItems;
        }

        float leadingOffset = slot.GetPrefixExtent(start, safeGap);
        float endOffset = slot.GetPrefixExtent(end, safeGap);
        float leadingSpacer = start > 0 ? MathF.Max(0f, leadingOffset - safeGap) : 0f;
        float trailingRaw = MathF.Max(0f, totalExtent - (end > 0 ? MathF.Max(0f, endOffset - safeGap) : 0f));
        float trailingSpacer = end < safeCount ? MathF.Max(0f, trailingRaw - safeGap) : 0f;

        return new VirtualizeWindow(slotIdx, start, end, leadingSpacer, trailingSpacer, orientation);
    }

    /// <summary>Updates the recorded container <see cref="ElementNode"/> index for a section-mode virtualized slot.</summary>
    internal void SetSectionContainerNode(int slotIndex, uint containerNodeIndex)
    {
        if ((uint)slotIndex < (uint)_slots.Length && _slots[slotIndex] is { InUse: true } slot)
        {
            slot.ContainerNodeIndex = containerNodeIndex;
        }
    }

    /// <summary>Reads the last settled <see cref="VirtualizeSlot.ContainerNodeIndex"/> for testing and diagnostics.</summary>
    internal bool TryGetSectionState(
        ComponentId ownerId,
        uint stableKey,
        out uint containerNodeIndex,
        out float sectionStartOffset)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            VirtualizeSlot? s = _slots[i];
            if (s is { InUse: true } && s.OwnerId.Value == ownerId.Value && s.StableKey == stableKey)
            {
                containerNodeIndex = s.ContainerNodeIndex;
                sectionStartOffset = s.SectionStartOffset;
                return true;
            }
        }

        containerNodeIndex = ElementNode.NoneIndex;
        sectionStartOffset = 0f;
        return false;
    }

    private static bool SyncSectionContainerOffset(
        VirtualizeSlot slot,
        FrameArena arena,
        ReadOnlySpan<LayoutBox> boxes,
        ScrollStateTable scrollStates,
        bool isHorizontal)
    {
        if (!slot.IsSectionMode ||
            slot.ContainerNodeIndex == ElementNode.NoneIndex ||
            slot.ContainerNodeIndex >= (uint)boxes.Length ||
            slot.ScrollSlotIndex < 0 ||
            !scrollStates.TryGetSlotLayoutInfo(slot.ScrollSlotIndex, out _, out uint contentIdx, out _, out _, out _))
        {
            return false;
        }

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        if (contentIdx >= (uint)nodes.Length || contentIdx >= (uint)boxes.Length)
        {
            return false;
        }

        if (slot.ContainerNodeIndex == contentIdx)
        {
            // The scroll content node itself is the unshifted content-space origin (0f);
            // passing it into ComputeContentSpaceBounds would add +ScrollOffset and pin localScroll to 0.
            if (MathF.Abs(slot.SectionStartOffset) > 0.5f)
            {
                slot.SectionStartOffset = 0f;
                return true;
            }

            return false;
        }

        ref readonly LayoutBox containerBox = ref boxes[(int)slot.ContainerNodeIndex];
        ref readonly LayoutBox contentBox = ref boxes[(int)contentIdx];
        if ((nodes[(int)slot.ContainerNodeIndex].Style.Flags & StyleFlags.DisplayNone) != 0 ||
            (containerBox.Width <= 0f && containerBox.Height <= 0f &&
             contentBox.Width <= 0f && contentBox.Height <= 0f))
        {
            // Preserve estimated/settled section offsets while the sliver host sits inside a DisplayNone
            // subtree (e.g., an inactive <ShellNavHost> branch or hidden <TabView> slide) to avoid an
            // infinite re-render ping-pong loop at idle.
            return false;
        }

        ScrollStateTable.ComputeContentSpaceBounds(
            in containerBox,
            in contentBox,
            in nodes[(int)contentIdx],
            out float secX,
            out float secY,
            out _,
            out _);

        float measured = MathF.Max(0f, isHorizontal ? secX : secY);
        if (MathF.Abs(measured - slot.SectionStartOffset) > 0.5f)
        {
            slot.SectionStartOffset = measured;
            return true;
        }

        return false;
    }
}
