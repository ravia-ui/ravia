namespace Ravia;

public ref partial struct FrameBuilder
{
    /// <summary>
    /// Opens a single-slot sliver scroll viewport (<c>StyleFlags.RoleScrollArea</c> +
    /// <see cref="InteractionFlags.Scrollable"/>) and its collapsing/stretching header band (0 B GC).
    /// Must be paired with <see cref="OpenSliverScrollBody"/>, <see cref="CloseSliverScrollBody"/>,
    /// and <see cref="CloseSliverScrollView"/>.
    /// </summary>
    public SliverViewportFrame OpenSliverScrollViewport(
        in Style style,
        float headerExpandedHeight,
        float headerCollapsedHeight,
        bool headerPinned,
        bool headerStretch,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction,
        ushort eventSlotId,
        ScrollbarVisibility scrollbarVisibility,
        bool enablePullToRefresh,
        bool isRefreshing,
        float pullToRefreshThreshold,
        bool hasEndReachedHandler,
        float endReachedThreshold,
        RaviaScrollController? controller,
        out SliverHeaderMetrics headerMetrics) =>
        _state.OpenSliverScrollViewport(
            in style,
            headerExpandedHeight,
            headerCollapsedHeight,
            headerPinned,
            headerStretch,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            scrollbarVisibility,
            enablePullToRefresh,
            isRefreshing,
            pullToRefreshThreshold,
            hasEndReachedHandler,
            endReachedThreshold,
            controller,
            out headerMetrics);

    /// <summary>
    /// Closes the sliver header band and opens the <c>FlexDirection.ColumnReverse</c> body area,
    /// clipped body viewport, and <c>MinHeight = Auto</c> scrolling content node (0 B GC).
    /// </summary>
    public uint OpenSliverScrollBody(
        in SliverViewportFrame viewport,
        in SliverHeaderMetrics headerMetrics,
        float predictedStickyHeight,
        in Edges contentPadding,
        float contentGapRow,
        out float bodyScrollY,
        out float contentScrollY,
        out float bodyViewportHeight) =>
        _state.OpenSliverScrollBody(
            in viewport,
            in headerMetrics,
            predictedStickyHeight,
            in contentPadding,
            contentGapRow,
            out bodyScrollY,
            out contentScrollY,
            out bodyViewportHeight);

    /// <summary>
    /// Closes the sliver scrolling content node and clipped body viewport, patching
    /// <c>contentNode.ScrollOffsetY</c> and <see cref="ScrollStateTable"/> sliver metadata with the
    /// current-frame resolved <paramref name="actualStickyHeight"/> before the sticky band is emitted (0 B GC).
    /// </summary>
    public void CloseSliverScrollBody(
        in SliverViewportFrame viewport,
        in SliverHeaderMetrics headerMetrics,
        uint contentNodeIndex,
        float bodyScrollY,
        float actualStickyHeight) =>
        _state.CloseSliverScrollBody(
            in viewport,
            in headerMetrics,
            contentNodeIndex,
            bodyScrollY,
            actualStickyHeight);

    /// <summary>
    /// Returns the sliver body scroll offset derived from the scroll slot's live raw offset after
    /// <c>ChildContent</c> rendered (e.g., following an in-render <c>EnsureVisibleIndex</c> jump), falling back to
    /// <paramref name="fallbackBodyScrollY"/> when the offset did not change (0 B GC).
    /// </summary>
    public float GetLiveSliverBodyScrollY(
        in SliverViewportFrame viewport,
        in SliverHeaderMetrics headerMetrics,
        float fallbackBodyScrollY) =>
        _state.GetLiveSliverBodyScrollY(in viewport, in headerMetrics, fallbackBodyScrollY);

    /// <summary>
    /// Opens the sticky section header band emitted second inside the <c>FlexDirection.ColumnReverse</c>
    /// body area (visually pinned above the clipped body viewport with <c>0</c> interactive overlap).
    /// </summary>
    public uint OpenSliverStickyBand(float visibleStickyHeight, float pinTopOffsetY) =>
        _state.OpenSliverStickyBand(visibleStickyHeight, pinTopOffsetY);

    /// <summary>Closes the sticky section header band opened by <see cref="OpenSliverStickyBand"/>.</summary>
    public void CloseSliverStickyBand() => _state.CloseSliverStickyBand();

    /// <summary>
    /// Closes the sliver body area, emits optional pull-to-refresh and overlay scrollbar thumbs,
    /// and closes the outer sliver viewport container (0 B GC).
    /// </summary>
    public void CloseSliverScrollView(
        in SliverViewportFrame viewport,
        uint componentId,
        uint stableKey,
        bool isRefreshing) =>
        _state.CloseSliverScrollView(in viewport, componentId, stableKey, isRefreshing);

    /// <summary>
    /// Begins a section-offset-aware virtualized window strictly in <c>contentNode</c>-space coordinates
    /// (<c>O(log N)</c> visible windowing and <c>O(1)</c> off-screen spacer collapse, 0 B GC).
    /// Works both inside <c>&lt;CustomScrollView&gt;</c> and standalone inside <c>&lt;ScrollView&gt;</c>.
    /// </summary>
    public VirtualizeWindow BeginSliverVirtualize(
        uint componentId,
        uint stableKey,
        int itemCount,
        float estimatedItemSize,
        int overscan,
        int resetKey,
        float estimatedSectionStartOffset,
        uint containerNodeIndex,
        Orientation orientation,
        int ensureVisibleIndex,
        float ensureVisibleMargin,
        int ensureVisibleKey,
        out float totalSectionExtent) =>
        _state.BeginSliverVirtualize(
            componentId,
            stableKey,
            itemCount,
            estimatedItemSize,
            overscan,
            resetKey,
            estimatedSectionStartOffset,
            containerNodeIndex,
            orientation,
            ensureVisibleIndex,
            ensureVisibleMargin,
            ensureVisibleKey,
            out totalSectionExtent);

    /// <summary>
    /// Reads the enclosing scroll container's active metrics (<c>contentNode</c>-space offset and viewport)
    /// from the builder's scroll scope stack (0 B GC).
    /// </summary>
    public bool TryGetEnclosingScrollMetrics(
        out int scrollSlotIndex,
        out uint contentNodeIndex,
        out float offsetX,
        out float offsetY,
        out float viewportWidth,
        out float viewportHeight) =>
        _state.TryGetEnclosingScrollMetrics(
            out scrollSlotIndex,
            out contentNodeIndex,
            out offsetX,
            out offsetY,
            out viewportWidth,
            out viewportHeight);

    /// <summary>
    /// Converts a settled descendant <see cref="LayoutBox"/> into true scroll-content-space bounds
    /// relative to <paramref name="scrollSlotIndex"/> using <see cref="ScrollStateTable.ComputeContentSpaceBounds"/> (0 B GC).
    /// </summary>
    public bool TryComputeSettledContentSpaceBounds(
        int scrollSlotIndex,
        in LayoutBox settledChildBox,
        out float contentX,
        out float contentY,
        out float width,
        out float height) =>
        _state.TryComputeSettledContentSpaceBounds(
            scrollSlotIndex,
            in settledChildBox,
            out contentX,
            out contentY,
            out width,
            out height);
}
