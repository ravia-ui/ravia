namespace Ravia;

public sealed partial class ScrollStateTable
{
    private SliverSlotMeta[] _sliverMeta = new SliverSlotMeta[InitialCapacity];
    private ContentLayoutOrigin[] _contentOrigins = new ContentLayoutOrigin[InitialCapacity];

    /// <summary>Number of currently active <c>&lt;ScrollView&gt;</c> / <c>&lt;CustomScrollView&gt;</c> slots in this table.</summary>
    public int ActiveSlotCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].InUse)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>
    /// Configures sliver collapsing-header and sticky-band metadata for <paramref name="slotIndex"/> on the
    /// active frame with 0 B steady-state GC allocation.
    /// </summary>
    internal void ConfigureSliverHeader(
        int slotIndex,
        float expandedHeightY,
        float collapsedHeightY,
        bool headerPinned,
        float activeStickyHeightY,
        float contentScrollOffsetY,
        float bodyViewportHeightY)
    {
        if ((uint)slotIndex >= (uint)_slots.Length || !_slots[slotIndex].InUse)
        {
            return;
        }

        EnsureSliverMetaCapacity(slotIndex);
        float safeExpanded = float.IsFinite(expandedHeightY) && expandedHeightY > 0f ? expandedHeightY : 0f;
        float safeCollapsed = headerPinned && float.IsFinite(collapsedHeightY)
            ? Math.Clamp(collapsedHeightY, 0f, safeExpanded)
            : 0f;
        float safeSticky = float.IsFinite(activeStickyHeightY) && activeStickyHeightY > 0f ? activeStickyHeightY : 0f;
        float safeContentScroll = float.IsFinite(contentScrollOffsetY) && contentScrollOffsetY > 0f ? contentScrollOffsetY : 0f;
        float safeBodyVp = float.IsFinite(bodyViewportHeightY) && bodyViewportHeightY > 0f ? bodyViewportHeightY : 0f;

        _sliverMeta[slotIndex] = new SliverSlotMeta
        {
            IsSliver = true,
            ExtraContentHeightY = safeExpanded,
            ExpandedHeightY = safeExpanded,
            CollapsedHeightY = safeCollapsed,
            HeaderPinned = headerPinned,
            ActiveStickyHeightY = safeSticky,
            ContentScrollOffsetY = safeContentScroll,
            BodyViewportHeightY = safeBodyVp,
        };
    }

    /// <summary>Resets any sliver metadata associated with <paramref name="slotIndex"/> so plain <c>&lt;ScrollView&gt;</c>s never inherit stale state.</summary>
    internal void ResetSliverMeta(int slotIndex)
    {
        if ((uint)slotIndex < (uint)_sliverMeta.Length)
        {
            _sliverMeta[slotIndex] = default;
        }
    }

    /// <summary>Clears all sliver metadata slots.</summary>
    internal void ClearSliverMeta()
    {
        Array.Clear(_sliverMeta);
        Array.Clear(_contentOrigins);
    }

    /// <summary>Records the laid-out content box origin and applied scroll offsets from the most recent <see cref="SyncFromLayout"/> pass.</summary>
    internal void RecordContentLayoutOrigin(int slotIndex, in LayoutBox contentBox, in ElementNode contentNode)
    {
        if ((uint)slotIndex >= (uint)_slots.Length)
        {
            return;
        }

        if (slotIndex >= _contentOrigins.Length)
        {
            Array.Resize(ref _contentOrigins, Math.Max(_slots.Length, slotIndex + 1));
        }

        _contentOrigins[slotIndex] = new ContentLayoutOrigin
        {
            HasLayout = true,
            ContentBox = contentBox,
            AppliedScrollX = contentNode.ScrollOffsetX,
            AppliedScrollY = contentNode.ScrollOffsetY,
        };
    }

    /// <summary>
    /// Converts a previously settled descendant <see cref="LayoutBox"/> into true scroll-content-space coordinates
    /// using the exact <c>contentBox</c> and applied <c>ScrollOffset</c> from the same layout pass (0 B GC).
    /// </summary>
    public bool TryComputeSettledContentSpaceBounds(
        int slotIndex,
        in LayoutBox settledChildBox,
        out float contentX,
        out float contentY,
        out float width,
        out float height)
    {
        if ((uint)slotIndex < (uint)_contentOrigins.Length && _contentOrigins[slotIndex].HasLayout)
        {
            ref readonly ContentLayoutOrigin origin = ref _contentOrigins[slotIndex];
            var refContentNode = new ElementNode
            {
                ScrollOffsetX = origin.AppliedScrollX,
                ScrollOffsetY = origin.AppliedScrollY,
            };
            ComputeContentSpaceBounds(
                in settledChildBox,
                in origin.ContentBox,
                in refContentNode,
                out contentX,
                out contentY,
                out width,
                out height);
            return true;
        }

        contentX = 0f;
        contentY = 0f;
        width = MathF.Max(0f, settledChildBox.Width);
        height = MathF.Max(0f, settledChildBox.Height);
        return false;
    }

    /// <summary>Returns the extra header extent contributed by a sliver scroll slot to total scroll content height.</summary>
    internal float GetSliverExtraContentHeightY(int slotIndex) =>
        (uint)slotIndex < (uint)_sliverMeta.Length && _sliverMeta[slotIndex].IsSliver
            ? _sliverMeta[slotIndex].ExtraContentHeightY
            : 0f;

    /// <summary>Reads sliver header/sticky metadata for <paramref name="slotIndex"/> if active.</summary>
    internal bool TryGetSliverMeta(int slotIndex, out SliverSlotMeta meta)
    {
        if ((uint)slotIndex < (uint)_sliverMeta.Length && _sliverMeta[slotIndex].IsSliver)
        {
            meta = _sliverMeta[slotIndex];
            return true;
        }

        meta = default;
        return false;
    }

    /// <summary>
    /// Reads the <c>contentNode</c>-space vertical scroll offset and clipped body viewport height for a sliver slot.
    /// </summary>
    internal bool TryGetSliverContentMetrics(int slotIndex, out float contentScrollOffsetY, out float bodyViewportHeightY)
    {
        if ((uint)slotIndex < (uint)_sliverMeta.Length && _sliverMeta[slotIndex].IsSliver)
        {
            ref readonly SliverSlotMeta meta = ref _sliverMeta[slotIndex];
            contentScrollOffsetY = meta.ContentScrollOffsetY;
            bodyViewportHeightY = meta.BodyViewportHeightY;
            return true;
        }

        contentScrollOffsetY = 0f;
        bodyViewportHeightY = 0f;
        return false;
    }

    /// <summary>
    /// Computes the target scroll offset keeping <c>[itemStart - margin, itemEnd + margin]</c> visible
    /// (expressed in <c>contentNode</c> space), mapping vertical targets through <c>pinnedTop = C + visibleStickyH</c>
    /// and <c>ExpandedHeightY</c> when <paramref name="slotIndex"/> is a sliver <c>&lt;CustomScrollView&gt;</c>.
    /// </summary>
    internal float ComputeEnsureVisibleOffsetForSlot(
        int slotIndex,
        bool isHorizontal,
        float itemStart,
        float itemEnd,
        float margin,
        float maxOffset)
    {
        if ((uint)slotIndex >= (uint)_slots.Length || !_slots[slotIndex].InUse)
        {
            return 0f;
        }

        ref readonly ScrollSlot slot = ref _slots[slotIndex];
        if (!isHorizontal &&
            TryGetSliverMeta(slotIndex, out SliverSlotMeta meta) &&
            (meta.ExpandedHeightY > 0f || meta.ActiveStickyHeightY > 0f))
        {
            float collapsedH = meta.HeaderPinned ? meta.CollapsedHeightY : 0f;
            float pinnedTop = collapsedH + meta.ActiveStickyHeightY;
            float effectiveVpH = MathF.Max(1f, slot.ViewportHeight - pinnedTop);
            float rawItemStart = itemStart + meta.ExpandedHeightY - pinnedTop;
            float rawItemEnd = itemEnd + meta.ExpandedHeightY - pinnedTop;
            return ComputeEnsureVisibleOffset(slot.OffsetY, effectiveVpH, rawItemStart, rawItemEnd, margin, maxOffset);
        }

        float current = isHorizontal ? slot.OffsetX : slot.OffsetY;
        float vp = isHorizontal ? slot.ViewportWidth : slot.ViewportHeight;
        return ComputeEnsureVisibleOffset(current, vp, itemStart, itemEnd, margin, maxOffset);
    }

    /// <summary>
    /// Converts a sliver slot's <c>rawScrollY</c> offset back into <c>contentNode</c>-space scroll offset.
    /// For non-sliver slots returns <paramref name="rawScrollY"/> clamped to <c>&gt;= 0</c>.
    /// </summary>
    internal float ConvertRawToContentScrollY(int slotIndex, float rawScrollY)
    {
        if (!TryGetSliverMeta(slotIndex, out SliverSlotMeta meta))
        {
            return MathF.Max(0f, rawScrollY);
        }

        float collapsedH = meta.HeaderPinned ? meta.CollapsedHeightY : 0f;
        float collapseRange = MathF.Max(0f, meta.ExpandedHeightY - collapsedH);
        float bodyScrollY = MathF.Max(0f, rawScrollY - collapseRange);
        return MathF.Max(0f, bodyScrollY + meta.ActiveStickyHeightY);
    }

    /// <summary>
    /// Marks both the scroll container owner and any bound <see cref="VirtualizeStateTable"/> slots dirty
    /// whenever a scroll offset mutates (wheel, fling, drag, keyboard page scroll, or programmatic jump).
    /// </summary>
    internal void NotifyScrollOffsetMutated(int slotIndex, IComponentHost? host)
    {
        if (host is null || (uint)slotIndex >= (uint)_slots.Length || !_slots[slotIndex].InUse)
        {
            return;
        }

        host.MarkComponentDirty(_slots[slotIndex].OwnerId);
        host.VirtualizeStates.MarkScrollSlotDirty(slotIndex, host);
    }

    private void EnsureSliverMetaCapacity(int slotIndex)
    {
        if (slotIndex < _sliverMeta.Length)
        {
            return;
        }

        int nextLen = Math.Max(_slots.Length, slotIndex + 1);
        Array.Resize(ref _sliverMeta, nextLen);
    }

    internal struct SliverSlotMeta
    {
        public bool IsSliver;
        public float ExtraContentHeightY;
        public float ExpandedHeightY;
        public float CollapsedHeightY;
        public bool HeaderPinned;
        public float ActiveStickyHeightY;
        public float ContentScrollOffsetY;
        public float BodyViewportHeightY;
    }

    private struct ContentLayoutOrigin
    {
        public bool HasLayout;
        public LayoutBox ContentBox;
        public float AppliedScrollX;
        public float AppliedScrollY;
    }
}
