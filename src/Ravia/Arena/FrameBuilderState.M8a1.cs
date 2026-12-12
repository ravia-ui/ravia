namespace Ravia;

internal unsafe partial struct FrameBuilderState
{
    internal SliverViewportFrame OpenSliverScrollViewport(
        in Style inputStyle,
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
        out SliverHeaderMetrics headerMetrics)
    {
        EnsureActive();
        Style style = inputStyle;
        ApplyDiagnosticsOverrideIfAny(componentId, stableKey, ref style);

        int scrollSlotIdx = -1;
        float rawScrollY = 0f;
        bool isAnimating = false;
        float pullOffsetPx = 0f;
        float pullThresholdPx = ScrollStateTable.DefaultPullToRefreshThresholdPx;
        float vpW = _arena.LogicalWidth;
        float vpH = _arena.LogicalHeight;
        float contentH = 0f;
        float scrollbarOpacity = scrollbarVisibility == ScrollbarVisibility.Always ? 1f : 0f;
        uint currentFrame = _componentHost?.CurrentFrame ?? 0u;

        if (_componentHost is not null && componentId != 0 && stableKey != 0)
        {
            scrollSlotIdx = _componentHost.ScrollStates.UseScrollState(
                new ComponentId(componentId),
                stableKey,
                ScrollDirection.Vertical,
                _arena.LogicalWidth,
                _arena.LogicalHeight,
                currentFrame,
                out _,
                out rawScrollY,
                out isAnimating,
                scrollToEndKey: 0,
                anchorBottom: false);
            _componentHost.ScrollStates.ConfigureScrollbarVisibility(
                scrollSlotIdx,
                scrollbarVisibility,
                out scrollbarOpacity);
            _componentHost.ScrollStates.ConfigureRefreshAndPaging(
                scrollSlotIdx,
                eventSlotId,
                enablePullToRefresh,
                isRefreshing,
                pullToRefreshThreshold,
                hasEndReachedHandler,
                endReachedThreshold,
                out pullOffsetPx,
                out pullThresholdPx);
            _componentHost.ScrollStates.AttachController(scrollSlotIdx, controller, _componentHost);
            _ = _componentHost.ScrollStates.TryGetMetrics(
                scrollSlotIdx,
                out _,
                out _,
                out vpW,
                out vpH,
                out _,
                out contentH);
        }

        // Closed-form HeaderPinned x HeaderStretch equations (Plan §3 Fork 1).
        float expandedH = float.IsFinite(headerExpandedHeight) && headerExpandedHeight > 0f ? headerExpandedHeight : 0f;
        float collapsedH = headerPinned && float.IsFinite(headerCollapsedHeight)
            ? Math.Clamp(headerCollapsedHeight, 0f, expandedH)
            : 0f;
        float collapseRange = expandedH - collapsedH;
        float stretchPx = headerStretch
            ? MathF.Max(0f, -rawScrollY) + (enablePullToRefresh ? pullOffsetPx : 0f)
            : 0f;
        float clampedCollapse = Math.Clamp(rawScrollY, 0f, collapseRange);
        float collapseProgress = collapseRange > 0f ? clampedCollapse / collapseRange : 1f;
        float currentHeaderH = MathF.Max(0f, expandedH - clampedCollapse + stretchPx);

        headerMetrics = new SliverHeaderMetrics(
            CollapseProgress: collapseProgress,
            CurrentHeight: currentHeaderH,
            ExpandedHeight: expandedH,
            CollapsedHeight: collapsedH,
            StretchOffsetPx: stretchPx,
            IsPinned: headerPinned,
            IsCollapsed: collapseProgress >= 0.999f);

        Style outerStyle = style;
        outerStyle.Direction = FlexDirection.Column;
        outerStyle.JustifyContent = JustifyContent.FlexStart;
        outerStyle.AlignItems = AlignItems.Stretch;
        outerStyle.FlexWrap = FlexWrap.NoWrap;
        outerStyle.Padding = Edges.Zero;
        outerStyle.GapRow = 0f;
        outerStyle.GapColumn = 0f;
        outerStyle.Overflow = OverflowMode.Clip;
        outerStyle.OverflowY = OverflowAxis.Clip;
        outerStyle.Flags = (outerStyle.Flags & ~(StyleFlags.DisplayGrid | StyleFlags.GridAutoFit)) | StyleFlags.RoleScrollArea;

        InteractionFlags outerFlags = interaction | InteractionFlags.Scrollable;
        uint viewportIdx = OpenContainer(in outerStyle, componentId, stableKey, outerFlags, eventSlotId, skipDiagnosticsPatch: true);

        Style headerBandStyle = Style.Default with
        {
            Direction = FlexDirection.Column,
            FlexGrow = 0f,
            FlexShrink = 0f,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(currentHeaderH),
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
            Flags = currentHeaderH <= 0.01f ? StyleFlags.DisplayNone : StyleFlags.None,
        };
        _ = OpenContainer(in headerBandStyle, 0, 0, InteractionFlags.None, ElementNode.NoEventSlot);

        return new SliverViewportFrame(
            scrollSlotIdx,
            viewportIdx,
            rawScrollY,
            vpW,
            vpH,
            contentH,
            pullOffsetPx,
            pullThresholdPx,
            scrollbarOpacity,
            isAnimating,
            currentFrame);
    }

    internal uint OpenSliverScrollBody(
        in SliverViewportFrame viewport,
        in SliverHeaderMetrics headerMetrics,
        float predictedStickyHeight,
        in Edges contentPadding,
        float contentGapRow,
        out float bodyScrollY,
        out float contentScrollY,
        out float bodyViewportHeight)
    {
        EnsureActive();

        // Close headerBand opened by OpenSliverScrollViewport.
        CloseContainer();

        float safeSticky = float.IsFinite(predictedStickyHeight) && predictedStickyHeight > 0f ? predictedStickyHeight : 0f;
        float collapseRange = headerMetrics.ExpandedHeight - headerMetrics.CollapsedHeight;
        bodyScrollY = MathF.Max(0f, viewport.RawScrollY - collapseRange);
        contentScrollY = MathF.Max(0f, bodyScrollY + safeSticky);
        float appliedScrollY = MathF.Max(0f, contentScrollY - viewport.PullOffsetPx);
        bodyViewportHeight = MathF.Max(0f, viewport.ViewportHeight - headerMetrics.CurrentHeight - safeSticky);

        if (viewport.ScrollSlotIndex >= 0 && _componentHost is not null)
        {
            _componentHost.ScrollStates.ConfigureSliverHeader(
                viewport.ScrollSlotIndex,
                headerMetrics.ExpandedHeight,
                headerMetrics.CollapsedHeight,
                headerMetrics.IsPinned,
                safeSticky,
                contentScrollY,
                bodyViewportHeight);
        }

        // BodyArea uses FlexDirection.ColumnReverse so BodyClip is emitted 1st (executing ChildContent
        // and stamping VisitedFrame on mounted SliverSections) while StickyBand is emitted 2nd and laid
        // out visually ABOVE BodyClip with zero interactive overlap.
        Style bodyAreaStyle = Style.Default with
        {
            Direction = FlexDirection.ColumnReverse,
            FlexGrow = 1f,
            FlexShrink = 1f,
            Width = Dimension.Percent(100f),
            MinHeight = Dimension.Px(0f),
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
        };
        _ = OpenContainer(in bodyAreaStyle, 0, 0, InteractionFlags.None, ElementNode.NoEventSlot);

        Style bodyClipStyle = Style.Default with
        {
            Direction = FlexDirection.Column,
            FlexGrow = 1f,
            FlexShrink = 1f,
            Width = Dimension.Percent(100f),
            MinHeight = Dimension.Px(0f),
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Scroll,
        };
        _ = OpenContainer(in bodyClipStyle, 0, 0, InteractionFlags.None, ElementNode.NoEventSlot);

        // MinHeight = Dimension.Auto prevents phantom ContentHeight feedback oscillation on short pages.
        Style contentStyle = Style.Default with
        {
            Direction = FlexDirection.Column,
            FlexGrow = 0f,
            FlexShrink = 0f,
            Width = Dimension.Percent(100f),
            Height = Dimension.Auto,
            MinHeight = Dimension.Auto,
            Padding = contentPadding,
            GapRow = float.IsFinite(contentGapRow) && contentGapRow > 0f ? contentGapRow : 0f,
            Overflow = OverflowMode.Visible,
            OverflowY = OverflowAxis.Scroll,
            Flags = viewport.IsAnimating ? StyleFlags.ActiveMotionNoSnap : StyleFlags.None,
        };
        uint contentIdx = OpenContainer(
            in contentStyle,
            componentId: 0,
            stableKey: 0,
            interaction: InteractionFlags.None,
            eventSlotId: ElementNode.NoEventSlot,
            scrollOffsetX: 0f,
            scrollOffsetY: appliedScrollY);

        if (viewport.ScrollSlotIndex >= 0 && _componentHost is not null)
        {
            _componentHost.ScrollStates.BindNodes(viewport.ScrollSlotIndex, viewport.ViewportNodeIndex, contentIdx);
        }

        if (_scrollDepth < MaxScrollDepth)
        {
            _scrollStack[_scrollDepth++] = new ScrollScopeEntry(
                viewport.ScrollSlotIndex,
                ownerComponentId: 0u,
                ownerStableKey: 0u,
                contentIdx,
                ScrollDirection.Vertical,
                viewport.ScrollbarOpacity,
                offsetX: 0f,
                offsetY: contentScrollY,
                viewportWidth: viewport.ViewportWidth,
                viewportHeight: bodyViewportHeight,
                contentWidth: viewport.ViewportWidth,
                contentHeight: viewport.ContentHeight,
                gapRow: contentStyle.GapRow,
                gapColumn: 0f,
                pullOffsetPx: viewport.PullOffsetPx,
                pullThresholdPx: viewport.PullThresholdPx,
                isRefreshing: false);
        }
        else
        {
            _scrollOverflowDepth++;
        }

        return contentIdx;
    }

    internal void CloseSliverScrollBody(
        in SliverViewportFrame viewport,
        in SliverHeaderMetrics headerMetrics,
        uint contentNodeIndex,
        float bodyScrollY,
        float actualStickyHeight)
    {
        EnsureActive();

        // Close contentNode and bodyClipNode; bodyAreaNode remains open for StickyBand.
        CloseContainer();
        CloseContainer();

        float safeSticky = float.IsFinite(actualStickyHeight) && actualStickyHeight > 0f ? actualStickyHeight : 0f;
        float contentScrollY = MathF.Max(0f, bodyScrollY + safeSticky);
        float appliedScrollY = MathF.Max(0f, contentScrollY - viewport.PullOffsetPx);
        float bodyVpH = MathF.Max(0f, viewport.ViewportHeight - headerMetrics.CurrentHeight - safeSticky);

        // Reconcile contentNode.ScrollOffsetY immediately if current-frame sticky height changed
        // (e.g., an @if-guarded active sticky section unmounted on this frame).
        if (contentNodeIndex < _nodeCount)
        {
            (_nodes + contentNodeIndex)->ScrollOffsetY = appliedScrollY;
        }

        if (viewport.ScrollSlotIndex >= 0 && _componentHost is not null)
        {
            _componentHost.ScrollStates.ConfigureSliverHeader(
                viewport.ScrollSlotIndex,
                headerMetrics.ExpandedHeight,
                headerMetrics.CollapsedHeight,
                headerMetrics.IsPinned,
                safeSticky,
                contentScrollY,
                bodyVpH);
        }
    }

    /// <summary>
    /// Returns the sliver body scroll offset derived from the scroll slot's LIVE raw offset after child content
    /// rendered, so an in-render <c>EnsureVisibleIndex</c> jump is never clobbered by the stale pre-jump value.
    /// </summary>
    internal float GetLiveSliverBodyScrollY(
        in SliverViewportFrame viewport,
        in SliverHeaderMetrics headerMetrics,
        float fallbackBodyScrollY)
    {
        if (viewport.ScrollSlotIndex < 0 ||
            _componentHost is null ||
            !_componentHost.ScrollStates.TryGetMetrics(viewport.ScrollSlotIndex, out _, out float liveRawY, out _, out _, out _, out _) ||
            !float.IsFinite(liveRawY) ||
            MathF.Abs(liveRawY - viewport.RawScrollY) <= 0.01f)
        {
            return fallbackBodyScrollY;
        }

        float collapseRange = MathF.Max(0f, headerMetrics.ExpandedHeight - headerMetrics.CollapsedHeight);
        return MathF.Max(0f, liveRawY - collapseRange);
    }

    internal uint OpenSliverStickyBand(float visibleStickyHeight, float pinTopOffsetY)
    {
        EnsureActive();
        float safeH = float.IsFinite(visibleStickyHeight) && visibleStickyHeight > 0f ? visibleStickyHeight : 0f;
        Style bandStyle = Style.Default with
        {
            Direction = FlexDirection.Column,
            FlexGrow = 0f,
            FlexShrink = 0f,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(safeH),
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
        };
        uint bandIdx = OpenContainer(in bandStyle, 0, 0, InteractionFlags.None, ElementNode.NoEventSlot);

        Style innerStyle = Style.Default with
        {
            Direction = FlexDirection.Column,
            FlexGrow = 0f,
            FlexShrink = 0f,
            Width = Dimension.Percent(100f),
        };
        if (float.IsFinite(pinTopOffsetY) && MathF.Abs(pinTopOffsetY) > 0.01f)
        {
            var fx = new VisualEffect(0f, pinTopOffsetY, 1f, 1f, 1f);
            AttachVisualEffect(ref innerStyle, in fx);
        }

        _ = OpenContainer(in innerStyle, 0, 0, InteractionFlags.None, ElementNode.NoEventSlot);
        return bandIdx;
    }

    internal void CloseSliverStickyBand()
    {
        EnsureActive();
        CloseContainer(); // inner push-out wrapper
        CloseContainer(); // stickyBand
    }

    internal void CloseSliverScrollView(
        in SliverViewportFrame viewport,
        uint componentId,
        uint stableKey,
        bool isRefreshing)
    {
        EnsureActive();

        // Close bodyAreaNode.
        CloseContainer();

        if (_scrollOverflowDepth > 0)
        {
            _scrollOverflowDepth--;
        }
        else if (_scrollDepth > 0)
        {
            _scrollDepth--;
        }

        if (viewport.PullOffsetPx > 2f || isRefreshing)
        {
            EmitPullToRefreshIndicator(
                componentId,
                stableKey,
                viewport.ViewportWidth,
                viewport.PullOffsetPx,
                viewport.PullThresholdPx,
                isRefreshing);
        }

        if (viewport.ScrollbarOpacity > 0.001f)
        {
            var thumbScope = new ScrollScopeEntry(
                viewport.ScrollSlotIndex,
                componentId,
                stableKey,
                ElementNode.NoneIndex,
                ScrollDirection.Vertical,
                viewport.ScrollbarOpacity,
                offsetX: 0f,
                offsetY: viewport.RawScrollY,
                viewportWidth: viewport.ViewportWidth,
                viewportHeight: viewport.ViewportHeight,
                contentWidth: viewport.ViewportWidth,
                contentHeight: viewport.ContentHeight,
                gapRow: 0f,
                gapColumn: 0f,
                pullOffsetPx: viewport.PullOffsetPx,
                pullThresholdPx: viewport.PullThresholdPx,
                isRefreshing: isRefreshing);
            EmitScrollbarThumbs(in thumbScope);
        }

        // Close outer viewportNode.
        CloseContainer();
    }

    internal VirtualizeWindow BeginSliverVirtualize(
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
        out float totalSectionExtent)
    {
        EnsureActive();
        totalSectionExtent = 0f;

        bool isHorizontal = orientation == Orientation.Horizontal;
        int scrollSlotIdx = -1;
        float contentScrollOffset = 0f;
        float viewportExtent = isHorizontal ? _arena.LogicalWidth : _arena.LogicalHeight;
        float gap = 0f;
        bool hasScope = _scrollOverflowDepth == 0 && _scrollDepth > 0;

        if (hasScope)
        {
            ScrollScopeEntry scope = _scrollStack[_scrollDepth - 1];
            scrollSlotIdx = scope.ScrollSlotIndex;
            if (isHorizontal)
            {
                contentScrollOffset = scope.OffsetX;
                viewportExtent = scope.ViewportWidth > 0f ? scope.ViewportWidth : _arena.LogicalWidth;
                gap = scope.GapColumn;
            }
            else
            {
                contentScrollOffset = scope.OffsetY;
                viewportExtent = scope.ViewportHeight > 0f ? scope.ViewportHeight : _arena.LogicalHeight;
                gap = scope.GapRow;
            }
        }

        if (_depth > 0)
        {
            Style* parentStyle = &(_nodes + _stack[_depth - 1].NodeIndex)->Style;
            float parentGap = isHorizontal ? parentStyle->GapColumn : parentStyle->GapRow;
            gap = float.IsFinite(parentGap) && parentGap > 0f ? parentGap : 0f;
        }

        VirtualizeWindow window;
        if (_componentHost is not null && componentId != 0 && stableKey != 0)
        {
            window = _componentHost.VirtualizeStates.BeginSectionWindow(
                new ComponentId(componentId),
                stableKey,
                itemCount,
                estimatedItemSize,
                overscan,
                resetKey,
                scrollSlotIdx,
                contentScrollOffset,
                viewportExtent,
                gap,
                estimatedSectionStartOffset,
                containerNodeIndex,
                _componentHost.CurrentFrame,
                orientation,
                ensureVisibleIndex,
                ensureVisibleMargin,
                ensureVisibleKey,
                _componentHost.ScrollStates,
                out bool scrollOffsetAdjusted,
                out float adjustedContentScroll,
                out totalSectionExtent);

            if (scrollOffsetAdjusted && hasScope)
            {
                ScrollScopeEntry prev = _scrollStack[_scrollDepth - 1];
                if (prev.ContentNodeIndex < _nodeCount)
                {
                    if (isHorizontal)
                    {
                        (_nodes + prev.ContentNodeIndex)->ScrollOffsetX = adjustedContentScroll;
                    }
                    else
                    {
                        (_nodes + prev.ContentNodeIndex)->ScrollOffsetY = MathF.Max(0f, adjustedContentScroll - prev.PullOffsetPx);
                    }
                }

                _scrollStack[_scrollDepth - 1] = isHorizontal
                    ? prev.WithOffsetX(adjustedContentScroll)
                    : prev.WithOffsetY(adjustedContentScroll);

                // EnsureVisibleIndex jumps mutate the enclosing scroll slot mid-render: dirty its owner
                // (<ScrollView>/<CustomScrollView>) so header collapse, sticky band, and scrollbar re-settle
                // on the next demand-driven frame even under ScrollbarVisibility.Never/Always.
                _componentHost.ScrollStates.NotifyScrollOffsetMutated(scrollSlotIdx, _componentHost);
            }
        }
        else
        {
            int clamped = Math.Max(0, itemCount);
            float safeEst = float.IsFinite(estimatedItemSize) && estimatedItemSize > 1f ? estimatedItemSize : 40f;
            totalSectionExtent = clamped > 0 ? (clamped * safeEst) + ((clamped - 1) * gap) : 0f;
            window = new VirtualizeWindow(-1, 0, Math.Min(clamped, 64), 0f, 0f, orientation);
        }

        if (window.TopSpacerPx > 0.01f)
        {
            Style leadingSpacer = isHorizontal
                ? Style.Default with
                {
                    Width = Dimension.Px(window.TopSpacerPx),
                    Height = Dimension.Percent(100f),
                    FlexShrink = 0f,
                }
                : Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Px(window.TopSpacerPx),
                    FlexShrink = 0f,
                };
            _ = Box(in leadingSpacer);
        }

        return window;
    }

    internal bool TryGetEnclosingScrollMetrics(
        out int scrollSlotIndex,
        out uint contentNodeIndex,
        out float offsetX,
        out float offsetY,
        out float viewportWidth,
        out float viewportHeight)
    {
        if (_scrollOverflowDepth == 0 && _scrollDepth > 0)
        {
            ScrollScopeEntry scope = _scrollStack[_scrollDepth - 1];
            scrollSlotIndex = scope.ScrollSlotIndex;
            contentNodeIndex = scope.ContentNodeIndex;
            offsetX = scope.OffsetX;
            offsetY = scope.OffsetY;
            viewportWidth = scope.ViewportWidth;
            viewportHeight = scope.ViewportHeight;
            return true;
        }

        scrollSlotIndex = -1;
        contentNodeIndex = ElementNode.NoneIndex;
        offsetX = 0f;
        offsetY = 0f;
        viewportWidth = _arena.LogicalWidth;
        viewportHeight = _arena.LogicalHeight;
        return false;
    }

    internal bool TryComputeSettledContentSpaceBounds(
        int scrollSlotIndex,
        in LayoutBox settledChildBox,
        out float contentX,
        out float contentY,
        out float width,
        out float height)
    {
        if (_componentHost is not null && scrollSlotIndex >= 0)
        {
            return _componentHost.ScrollStates.TryComputeSettledContentSpaceBounds(
                scrollSlotIndex,
                in settledChildBox,
                out contentX,
                out contentY,
                out width,
                out height);
        }

        contentX = 0f;
        contentY = 0f;
        width = MathF.Max(0f, settledChildBox.Width);
        height = MathF.Max(0f, settledChildBox.Height);
        return false;
    }
}
