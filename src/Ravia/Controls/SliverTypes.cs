namespace Ravia;

/// <summary>
/// Per-frame collapsing/stretching header metrics cascaded by <c>&lt;CustomScrollView&gt;</c> into its
/// <c>Header</c> template and consumed by <c>&lt;SliverAppBar&gt;</c> (0 B GC).
/// </summary>
/// <param name="CollapseProgress">Normalized collapse progress in <c>[0, 1]</c> (<c>0</c> = fully expanded, <c>1</c> = fully collapsed).</param>
/// <param name="CurrentHeight">Current rendered header band height in logical points (including overscroll stretch).</param>
/// <param name="ExpandedHeight">Configured expanded header height in logical points.</param>
/// <param name="CollapsedHeight">Effective collapsed height in logical points (<c>0</c> when <paramref name="IsPinned"/> is <c>false</c>).</param>
/// <param name="StretchOffsetPx">Additional overscroll/pull stretch height in logical points (<c>&gt;= 0</c>).</param>
/// <param name="IsPinned">Whether the collapsed header remains pinned at the top of the viewport.</param>
/// <param name="IsCollapsed">True when <paramref name="CollapseProgress"/> has reached <c>1</c> (within epsilon).</param>
public readonly record struct SliverHeaderMetrics(
    float CollapseProgress,
    float CurrentHeight,
    float ExpandedHeight,
    float CollapsedHeight,
    float StretchOffsetPx,
    bool IsPinned,
    bool IsCollapsed);

/// <summary>
/// Cascaded zero-GC scroll context emitted by <c>&lt;CustomScrollView&gt;</c> for descendant slivers
/// (<c>&lt;SliverSection&gt;</c>, <c>&lt;SliverList&gt;</c>, <c>&lt;VirtualizeGrid&gt;</c>, <c>&lt;SliverBox&gt;</c>).
/// </summary>
/// <param name="ScrollSlotIndex">Active <see cref="ScrollStateTable"/> slot index driving this sliver scroll view.</param>
/// <param name="RawScrollY">Raw vertical scroll offset in <see cref="ScrollStateTable"/> space (may be negative during rubber-band overscroll).</param>
/// <param name="BodyScrollY">Vertical scroll offset past the header collapse range (<c>max(0, RawScrollY - collapseRange)</c>).</param>
/// <param name="ContentScrollY">Effective vertical scroll offset applied to <c>contentNode</c> (<c>max(0, BodyScrollY + visibleStickyH - pullOffsetPx)</c>).</param>
/// <param name="ViewportWidth">Outer sliver scroll viewport inner width in logical points.</param>
/// <param name="ViewportHeight">Outer sliver scroll viewport inner height in logical points.</param>
/// <param name="BodyViewportHeight">Clipped <c>bodyClipNode</c> viewport height in logical points (<c>max(0, ViewportHeight - currentHeaderH - visibleStickyH)</c>).</param>
/// <param name="ActivePinnedSectionKey">Stable key of the section whose sticky header is currently hoisted into the sticky band (<c>0</c> when none).</param>
/// <param name="ActivePinnedOffsetY">Vertical push-out translation (<c>&lt;= 0</c>) of the hoisted sticky header.</param>
/// <param name="Generation">Monotonic frame/scroll generation counter for fine-grained cascading invalidation.</param>
public readonly record struct SliverScrollContext(
    int ScrollSlotIndex,
    float RawScrollY,
    float BodyScrollY,
    float ContentScrollY,
    float ViewportWidth,
    float ViewportHeight,
    float BodyViewportHeight,
    uint ActivePinnedSectionKey,
    float ActivePinnedOffsetY,
    uint Generation);

/// <summary>
/// Lightweight frame metrics returned by <see cref="FrameBuilder.OpenSliverScrollViewport"/> describing
/// the active single-slot <see cref="ScrollStateTable"/> state for <c>&lt;CustomScrollView&gt;</c>.
/// </summary>
public readonly struct SliverViewportFrame
{
    /// <summary>Active <see cref="ScrollStateTable"/> slot index (<c>-1</c> when hostless).</summary>
    public readonly int ScrollSlotIndex;

    /// <summary>Emitted outer viewport <see cref="ElementNode"/> index.</summary>
    public readonly uint ViewportNodeIndex;

    /// <summary>Current raw vertical scroll offset in logical points (may be negative during rubber-band stretch).</summary>
    public readonly float RawScrollY;

    /// <summary>Measured outer viewport inner width in logical points.</summary>
    public readonly float ViewportWidth;

    /// <summary>Measured outer viewport inner height in logical points.</summary>
    public readonly float ViewportHeight;

    /// <summary>Measured total scroll content height in logical points (including header expanded extent).</summary>
    public readonly float ContentHeight;

    /// <summary>Active pull-to-refresh downward offset in logical points.</summary>
    public readonly float PullOffsetPx;

    /// <summary>Configured pull-to-refresh trigger threshold in logical points.</summary>
    public readonly float PullThresholdPx;

    /// <summary>Current overlay scrollbar opacity in <c>[0, 1]</c>.</summary>
    public readonly float ScrollbarOpacity;

    /// <summary>True while the scroll slot has active momentum, fling, rubber-band, or pull animation.</summary>
    public readonly bool IsAnimating;

    /// <summary>Current host frame number (used to gate current-frame sticky header ownership).</summary>
    public readonly uint CurrentFrame;

    /// <summary>Creates a <see cref="SliverViewportFrame"/> snapshot.</summary>
    public SliverViewportFrame(
        int scrollSlotIndex,
        uint viewportNodeIndex,
        float rawScrollY,
        float viewportWidth,
        float viewportHeight,
        float contentHeight,
        float pullOffsetPx,
        float pullThresholdPx,
        float scrollbarOpacity,
        bool isAnimating,
        uint currentFrame)
    {
        ScrollSlotIndex = scrollSlotIndex;
        ViewportNodeIndex = viewportNodeIndex;
        RawScrollY = rawScrollY;
        ViewportWidth = viewportWidth;
        ViewportHeight = viewportHeight;
        ContentHeight = contentHeight;
        PullOffsetPx = pullOffsetPx;
        PullThresholdPx = pullThresholdPx;
        ScrollbarOpacity = scrollbarOpacity;
        IsAnimating = isAnimating;
        CurrentFrame = currentFrame;
    }
}

/// <summary>
/// Registration payload submitted by each <c>&lt;SliverSection&gt;</c> into its enclosing
/// <see cref="SliverScrollCoordinator"/> on every frame (0 B GC).
/// </summary>
public readonly struct SliverSectionRegistration
{
    /// <summary>Deterministic unique section key within the enclosing <c>&lt;CustomScrollView&gt;</c>.</summary>
    public readonly uint SectionKey;

    /// <summary>Component ID of the registering <c>&lt;SliverSection&gt;</c>.</summary>
    public readonly ComponentId OwnerId;

    /// <summary>Header render fragment hoisted into the sticky band while pinned.</summary>
    public readonly RenderFragment HeaderFragment;

    /// <summary>Logical height of the section header in points.</summary>
    public readonly float HeaderHeight;

    /// <summary>Whether this section pins its header at the top of the body area while scrolling through it.</summary>
    public readonly bool Sticky;

    /// <summary>Settled content-space top Y coordinate of the section (<see cref="float.NaN"/> before first layout settle).</summary>
    public readonly float MeasuredStartY;

    /// <summary>Settled content-space bottom Y coordinate of the section (<see cref="float.NaN"/> before first layout settle).</summary>
    public readonly float MeasuredEndY;

    /// <summary>Creates a <see cref="SliverSectionRegistration"/>.</summary>
    public SliverSectionRegistration(
        uint sectionKey,
        ComponentId ownerId,
        RenderFragment headerFragment,
        float headerHeight,
        bool sticky,
        float measuredStartY,
        float measuredEndY)
    {
        SectionKey = sectionKey;
        OwnerId = ownerId;
        HeaderFragment = headerFragment;
        HeaderHeight = headerHeight;
        Sticky = sticky;
        MeasuredStartY = measuredStartY;
        MeasuredEndY = measuredEndY;
    }
}
