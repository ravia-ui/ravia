namespace Ravia.Controls;

/// <summary>
/// Unified multi-section virtualized scroll container backed by a single <see cref="ScrollStateTable"/>
/// physics slot (shared wheel/trackpad momentum, Apple rubber-band overscroll, Android spline fling,
/// <see cref="RaviaScrollController"/>, <c>PageUp</c>/<c>PageDown</c>, pull-to-refresh, and
/// <c>OnEndReached</c>) supporting a collapsing/stretching <see cref="Header"/>, sticky
/// <see cref="SliverSection"/> headers with zero interactive overlap, and mixed 1D/2D virtualization
/// (<see cref="SliverList{TItem}"/> and <see cref="VirtualizeGrid{TItem}"/>) at 0 B steady-state GC.
/// </summary>
/// <remarks>
/// Because the lexical page component (not <see cref="CustomScrollView"/>) owns components rendered inside
/// <see cref="Header"/> and <see cref="ChildContent"/> fragments, Razor-generated <c>.ravia</c> call sites
/// automatically pass <c>forceRender: true</c>. Direct C# callers rendering <see cref="CustomScrollView"/>
/// via <see cref="FrameBuilder.RenderChild"/> MUST pass <c>forceRender: true</c> so hover/click state changes
/// inside pinned headers or sticky bands are never skipped by subtree memoization.
/// </remarks>
[RaviaStyleTarget("CustomScrollView")]
public sealed class CustomScrollView : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.CustomScrollView;

    private const uint ViewportKey = 0x4353_5650u; // 'CSVP'
    private const uint HeaderMetricsCascadeSite = 1u;
    private const uint ScrollContextCascadeSite = 2u;
    private const uint CoordinatorCascadeSite = 3u;
    private const ushort ViewportSlotId = 1;

    private readonly SliverScrollCoordinator _coordinator = new();
    private uint _contextGeneration;
    private SliverScrollContext _lastContext;
    private bool _hasLastContext;
    private uint _lastPredictedStickyKey;
    private float _lastActualStickyHeight;

    /// <summary>Optional imperative scroll controller bound to this sliver scroll viewport.</summary>
    [Parameter]
    public RaviaScrollController? Controller { get; set; }

    /// <summary>Expanded height of the collapsing header band in logical points (default <c>0</c>).</summary>
    [Parameter]
    public float HeaderExpandedHeight { get; set; }

    /// <summary>Collapsed pinned height of the header band in logical points when <see cref="HeaderPinned"/> is <c>true</c>.</summary>
    [Parameter]
    public float HeaderCollapsedHeight { get; set; }

    /// <summary>When <c>true</c> (default), pins the header at <see cref="HeaderCollapsedHeight"/> once collapsed; when <c>false</c>, collapses all the way to <c>0 pt</c>.</summary>
    [Parameter]
    public bool HeaderPinned { get; set; } = true;

    /// <summary>When <c>true</c> (default), stretches the header on downward overscroll or pull-to-refresh.</summary>
    [Parameter]
    public bool HeaderStretch { get; set; } = true;

    /// <summary>Optional templated header fragment receiving live <see cref="SliverHeaderMetrics"/>.</summary>
    [Parameter]
    public RenderFragment<SliverHeaderMetrics>? Header { get; set; }

    /// <summary>Sliver children rendered inside the scrolling body (<see cref="SliverSection"/>, <see cref="SliverList{TItem}"/>, <see cref="VirtualizeGrid{TItem}"/>, <see cref="SliverBox"/>).</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Overlay scrollbar visibility policy (default <see cref="ScrollbarVisibility.Auto"/>).</summary>
    [Parameter]
    public ScrollbarVisibility ScrollbarVisibility { get; set; } = ScrollbarVisibility.Auto;

    /// <summary>When <c>true</c>, enables top pull-to-refresh gesture handling.</summary>
    [Parameter]
    public bool EnablePullToRefresh { get; set; }

    /// <summary>Controlled refreshing indicator state when <see cref="EnablePullToRefresh"/> is enabled.</summary>
    [Parameter]
    public bool IsRefreshing { get; set; }

    /// <summary>Downward pull distance in logical points required to trigger <see cref="OnRefresh"/>.</summary>
    [Parameter]
    public float PullToRefreshThreshold { get; set; } = ScrollStateTable.DefaultPullToRefreshThresholdPx;

    /// <summary>Zero-GC callback invoked when a pull-to-refresh gesture passes <see cref="PullToRefreshThreshold"/>.</summary>
    [Parameter]
    public RaviaCallback OnRefresh { get; set; }

    /// <summary>Zero-GC callback invoked when scrolling enters <see cref="EndReachedThreshold"/> of the bottom.</summary>
    [Parameter]
    public RaviaCallback OnEndReached { get; set; }

    /// <summary>Remaining distance from the bottom in logical points that triggers <see cref="OnEndReached"/> (default <c>120 pt</c>).</summary>
    [Parameter]
    public float EndReachedThreshold { get; set; } = ScrollStateTable.DefaultEndReachedThresholdPx;

    /// <summary>Optional explicit accessibility label for the scroll area.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant for global component stylesheets.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class applied after target and variant rules.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips default visual chrome and global target stylesheet rules.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>Latest resolved collapsing/stretching header metrics from the most recent render pass.</summary>
    public SliverHeaderMetrics CurrentHeaderMetrics { get; private set; }

    /// <summary>Latest active pinned sticky section key (<c>0</c> when no sticky section is pinned).</summary>
    public uint ActivePinnedSectionKey { get; private set; }

    /// <summary>Latest visible sticky band height in logical points (<c>0</c> when no sticky section is pinned).</summary>
    public float ActiveStickyHeight => _lastActualStickyHeight;

    /// <summary>Most recent scroll context cascaded to descendants (diagnostics and tests).</summary>
    internal SliverScrollContext CurrentScrollContext => _lastContext;

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style structuralOuter = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(0f),
            Width = Dimension.Percent(100f),
        };
        StyleOverride visualOuter = StyleOverride.None;
        Style outerStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralOuter,
            in visualOuter,
            Style,
            StyleVariant,
            PublicClass,
            Unstyled,
            StyleConditionFlags.None,
            suppressGlobalRules: false,
            attachVisualEffect: true,
            out StyleOverride resolvedOuter);

        // Extract content padding & vertical gap so outer viewport stays tight/clipped while contentNode applies them.
        Edges contentPadding = outerStyle.Padding;
        float contentGapRow = outerStyle.GapRow;

        bool hasEventHandlers = OnRefresh.HasValue || OnEndReached.HasValue;
        ushort eventSlot = hasEventHandlers ? ViewportSlotId : ElementNode.NoEventSlot;

        SliverViewportFrame vp = b.OpenSliverScrollViewport(
            in outerStyle,
            HeaderExpandedHeight,
            HeaderCollapsedHeight,
            HeaderPinned,
            HeaderStretch,
            selfId.Value,
            ViewportKey,
            InteractionFlags.None,
            eventSlot,
            ScrollbarVisibility,
            EnablePullToRefresh,
            IsRefreshing,
            PullToRefreshThreshold,
            OnEndReached.HasValue,
            EndReachedThreshold,
            Controller,
            out SliverHeaderMetrics headerMetrics);
        ControlRootStyleHelper.ApplyChannels(ref b, vp.ViewportNodeIndex, in resolvedOuter);

        CurrentHeaderMetrics = headerMetrics;

        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(vp.ViewportNodeIndex, selfId.Value, ViewportKey, AriaLabel);
        }

        b.SetTestId(vp.ViewportNodeIndex, selfId.Value, ViewportKey, TestId);

        _coordinator.BeginFrame(vp.CurrentFrame);

        // Emit Header fragment inside headerBand opened by OpenSliverScrollViewport.
        if (Header.HasValue && headerMetrics.CurrentHeight > 0.01f)
        {
            using (b.PushCascadingValue(selfId, HeaderMetricsCascadeSite, 0u, in headerMetrics, name: null, isFixed: false))
            {
                Header.Value.Invoke(ref b, in headerMetrics);
            }
        }

        float collapseRange = headerMetrics.ExpandedHeight - headerMetrics.CollapsedHeight;
        float predictedBodyScrollY = MathF.Max(0f, vp.RawScrollY - collapseRange);
        _coordinator.PredictActiveSticky(
            predictedBodyScrollY,
            out uint predictedStickyKey,
            out float predictedStickyH,
            out float predictedPinTop);

        uint contentIdx = b.OpenSliverScrollBody(
            in vp,
            in headerMetrics,
            predictedStickyH,
            in contentPadding,
            contentGapRow,
            out float bodyScrollY,
            out float contentScrollY,
            out float bodyVpH);

        SliverScrollContext ctx = BuildContext(
            vp.ScrollSlotIndex,
            vp.RawScrollY,
            bodyScrollY,
            contentScrollY,
            vp.ViewportWidth,
            vp.ViewportHeight,
            bodyVpH,
            predictedStickyKey,
            predictedPinTop);

        // Emit BodyClip -> ContentNode 1st inside FlexDirection.ColumnReverse bodyAreaNode so every
        // mounted <SliverSection> stamps VisitedFrame = vp.CurrentFrame before sticky resolution runs.
        SliverScrollCoordinator coord = _coordinator;
        using (b.PushCascadingValue(selfId, ScrollContextCascadeSite, 0u, in ctx, name: null, isFixed: false))
        using (b.PushCascadingValue(selfId, CoordinatorCascadeSite, 0u, in coord, name: null, isFixed: true))
        {
            if (ChildContent.HasValue)
            {
                ChildContent.Invoke(ref b);
            }
        }

        // Reconcile against the LIVE post-ChildContent scroll offset so an in-render EnsureVisibleIndex jump
        // (or anchor settle) inside a <SliverList>/<VirtualizeGrid> is never clobbered by the stale pre-jump value.
        float liveBodyScrollY = b.GetLiveSliverBodyScrollY(in vp, in headerMetrics, bodyScrollY);
        bool scrollMutatedInRender = MathF.Abs(liveBodyScrollY - bodyScrollY) > 0.01f;

        bool hasSticky = _coordinator.ResolveActiveStickyForCurrentFrame(
            vp.CurrentFrame,
            liveBodyScrollY,
            out uint actualStickyKey,
            out float actualStickyH,
            out float actualPinTop,
            out RenderFragment stickyFrag,
            out _,
            out _);

        float resolvedStickyH = hasSticky && actualStickyH > 0.01f && stickyFrag.HasValue ? actualStickyH : 0f;
        ActivePinnedSectionKey = resolvedStickyH > 0f ? actualStickyKey : 0u;
        _lastActualStickyHeight = resolvedStickyH;

        b.CloseSliverScrollBody(in vp, in headerMetrics, contentIdx, liveBodyScrollY, resolvedStickyH);

        // Emit StickyBand 2nd inside ColumnReverse bodyAreaNode (visually pinned above BodyClip, 0 overlap)
        // strictly ONLY when resolved from a section whose VisitedFrame == currentFrame.
        if (resolvedStickyH > 0.01f)
        {
            _ = b.OpenSliverStickyBand(resolvedStickyH, actualPinTop);
            stickyFrag.Invoke(ref b);
            b.CloseSliverStickyBand();
        }

        b.CloseSliverScrollView(in vp, selfId.Value, ViewportKey, IsRefreshing);

        // Bounded 1-frame settle if predicted sticky handoff differed from current-frame resolved owner
        // (e.g., immediately after Frame-1 layout settle or an @if-guarded section mount/unmount), or when a
        // child mutated the scroll offset mid-render (header band/scrollbar still reflect the pre-jump offset).
        if (scrollMutatedInRender)
        {
            _lastPredictedStickyKey = actualStickyKey;
            StateHasChanged();
        }
        else if (actualStickyKey != predictedStickyKey && actualStickyKey != _lastPredictedStickyKey)
        {
            _lastPredictedStickyKey = actualStickyKey;
            StateHasChanged();
        }
        else
        {
            _lastPredictedStickyKey = actualStickyKey;
        }
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId != ViewportSlotId)
        {
            return;
        }

        if (e.Kind == UiEventKind.ScrollRefresh)
        {
            OnRefresh.Invoke();
        }
        else if (e.Kind == UiEventKind.ScrollEndReached)
        {
            OnEndReached.Invoke();
        }
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _coordinator.Clear();
    }

    private SliverScrollContext BuildContext(
        int scrollSlotIndex,
        float rawScrollY,
        float bodyScrollY,
        float contentScrollY,
        float vpW,
        float vpH,
        float bodyVpH,
        uint activeStickyKey,
        float activeStickyOffsetY)
    {
        var candidate = new SliverScrollContext(
            scrollSlotIndex,
            rawScrollY,
            bodyScrollY,
            contentScrollY,
            vpW,
            vpH,
            bodyVpH,
            activeStickyKey,
            activeStickyOffsetY,
            _contextGeneration);

        if (!_hasLastContext || !SameMetrics(in _lastContext, in candidate))
        {
            _contextGeneration++;
            candidate = candidate with { Generation = _contextGeneration };
            _lastContext = candidate;
            _hasLastContext = true;
        }

        return _lastContext;
    }

    private static bool SameMetrics(in SliverScrollContext a, in SliverScrollContext b) =>
        a.ScrollSlotIndex == b.ScrollSlotIndex &&
        a.ActivePinnedSectionKey == b.ActivePinnedSectionKey &&
        MathF.Abs(a.RawScrollY - b.RawScrollY) <= 0.01f &&
        MathF.Abs(a.BodyScrollY - b.BodyScrollY) <= 0.01f &&
        MathF.Abs(a.ContentScrollY - b.ContentScrollY) <= 0.01f &&
        MathF.Abs(a.ViewportWidth - b.ViewportWidth) <= 0.1f &&
        MathF.Abs(a.ViewportHeight - b.ViewportHeight) <= 0.1f &&
        MathF.Abs(a.BodyViewportHeight - b.BodyViewportHeight) <= 0.1f &&
        MathF.Abs(a.ActivePinnedOffsetY - b.ActivePinnedOffsetY) <= 0.01f;
}
