using System.Runtime.CompilerServices;
using System.Text;

namespace Ravia;

internal unsafe partial struct FrameBuilderState
{
    internal uint OpenScrollView(
        in Style inputStyle,
        ScrollDirection direction,
        bool showScrollbar,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction,
        ushort eventSlotId,
        int scrollToEndKey = 0,
        bool enablePullToRefresh = false,
        bool isRefreshing = false,
        float pullToRefreshThreshold = ScrollStateTable.DefaultPullToRefreshThresholdPx,
        bool hasEndReachedHandler = false,
        float endReachedThreshold = ScrollStateTable.DefaultEndReachedThresholdPx,
        RaviaScrollController? controller = null,
        ScrollbarVisibility? scrollbarVisibility = null)
    {
        EnsureActive();
        Style style = inputStyle;
        ApplyDiagnosticsOverrideIfAny(componentId, stableKey, ref style);
        ScrollbarVisibility effectiveScrollbarVisibility = scrollbarVisibility ??
            (showScrollbar ? ScrollbarVisibility.Always : ScrollbarVisibility.Never);

        // Inner scroll-content direction is computed upfront so vertical/2D `flex-col-reverse`
        // scroll views opt into native bottom-anchored scroll physics; CSS Grid containers preserve
        // their packed grid column template on the inner content node while clearing grid flags on the outer clip viewport.
        bool isGridContent = style.IsGrid;
        FlexDirection innerDirection = isGridContent
            ? style.Direction
            : direction switch
            {
                ScrollDirection.Horizontal => style.Direction == FlexDirection.RowReverse
                    ? FlexDirection.RowReverse
                    : FlexDirection.Row,
                ScrollDirection.Vertical => style.Direction == FlexDirection.ColumnReverse
                    ? FlexDirection.ColumnReverse
                    : FlexDirection.Column,
                _ => style.Direction is FlexDirection.ColumnReverse or FlexDirection.RowReverse
                    ? style.Direction
                    : FlexDirection.Column,
            };
        bool anchorBottom = !isGridContent &&
            innerDirection == FlexDirection.ColumnReverse &&
            direction is ScrollDirection.Vertical or ScrollDirection.Both;

        int scrollSlotIdx = -1;
        float offsetX = 0f;
        float offsetY = 0f;
        bool isAnimating = false;
        float pullOffsetPx = 0f;
        float pullThresholdPx = ScrollStateTable.DefaultPullToRefreshThresholdPx;
        float vpW = _arena.LogicalWidth;
        float vpH = _arena.LogicalHeight;
        float contentW = 0f;
        float contentH = 0f;
        float scrollbarOpacity = effectiveScrollbarVisibility == ScrollbarVisibility.Always ? 1f : 0f;

        if (_componentHost is not null && componentId != 0 && stableKey != 0)
        {
            scrollSlotIdx = _componentHost.ScrollStates.UseScrollState(
                new ComponentId(componentId),
                stableKey,
                direction,
                _arena.LogicalWidth,
                _arena.LogicalHeight,
                _componentHost.CurrentFrame,
                out offsetX,
                out offsetY,
                out isAnimating,
                scrollToEndKey,
                anchorBottom);
            _componentHost.ScrollStates.ConfigureScrollbarVisibility(
                scrollSlotIdx,
                effectiveScrollbarVisibility,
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
                out contentW,
                out contentH);
        }

        // 2-node <ScrollView>: outer viewport holds border/bg/clip + scrollbar thumb sibling (`ScrollOffset = 0`).
        Style outerStyle = style;
        outerStyle.Direction = direction == ScrollDirection.Horizontal ? FlexDirection.Row : FlexDirection.Column;
        outerStyle.JustifyContent = JustifyContent.FlexStart;
        outerStyle.AlignItems = direction == ScrollDirection.Both ? AlignItems.FlexStart : AlignItems.Stretch;
        outerStyle.FlexWrap = FlexWrap.NoWrap;
        outerStyle.Padding = Edges.Zero;
        outerStyle.GapRow = 0f;
        outerStyle.GapColumn = 0f;
        outerStyle.Overflow = direction is ScrollDirection.Horizontal or ScrollDirection.Both
            ? OverflowMode.Scroll
            : OverflowMode.Clip;
        outerStyle.OverflowY = direction is ScrollDirection.Vertical or ScrollDirection.Both
            ? OverflowAxis.Scroll
            : OverflowAxis.Clip;
        outerStyle.Flags = (outerStyle.Flags & ~(StyleFlags.DisplayGrid | StyleFlags.GridAutoFit)) | StyleFlags.RoleScrollArea;

        InteractionFlags outerFlags = interaction | InteractionFlags.Scrollable;
        uint viewportIdx = OpenContainer(in outerStyle, componentId, stableKey, outerFlags, eventSlotId, skipDiagnosticsPatch: true);

        // Inner scroll-content node has `FlexShrink = 0`, unconstrained main axis, user padding/gap, and scroll offsets.
        StyleFlags innerFlags = isAnimating ? StyleFlags.ActiveMotionNoSnap : StyleFlags.None;
        if (isGridContent)
        {
            innerFlags |= style.Flags & (StyleFlags.DisplayGrid | StyleFlags.GridAutoFit);
        }

        Style innerStyle = Style.Default with
        {
            Direction = innerDirection,
            JustifyContent = style.JustifyContent,
            AlignItems = style.AlignItems,
            FlexWrap = style.FlexWrap,
            FlexGrow = 0f,
            FlexShrink = 0f,
            Width = direction == ScrollDirection.Vertical ? Dimension.Percent(100f) : Dimension.Auto,
            Height = direction == ScrollDirection.Horizontal ? Dimension.Percent(100f) : Dimension.Auto,
            MinWidth = direction is ScrollDirection.Horizontal or ScrollDirection.Both ? Dimension.Percent(100f) : Dimension.Auto,
            MinHeight = direction is ScrollDirection.Vertical or ScrollDirection.Both ? Dimension.Percent(100f) : Dimension.Auto,
            Padding = style.Padding,
            GapRow = style.GapRow,
            GapColumn = style.GapColumn,
            Overflow = OverflowMode.Visible,
            OverflowY = OverflowAxis.Inherit,
            Flags = innerFlags,
        };

        uint contentIdx = OpenContainer(
            in innerStyle,
            componentId: 0,
            stableKey: 0,
            interaction: InteractionFlags.None,
            eventSlotId: ElementNode.NoEventSlot,
            scrollOffsetX: offsetX,
            scrollOffsetY: offsetY - pullOffsetPx);

        if (scrollSlotIdx >= 0 && _componentHost is not null)
        {
            _componentHost.ScrollStates.BindNodes(scrollSlotIdx, viewportIdx, contentIdx);
        }

        bool effectivePullToRefresh = enablePullToRefresh && direction != ScrollDirection.Horizontal && !anchorBottom;
        if (_scrollDepth < MaxScrollDepth)
        {
            _scrollStack[_scrollDepth++] = new ScrollScopeEntry(
                scrollSlotIdx,
                componentId,
                stableKey,
                contentIdx,
                direction,
                scrollbarOpacity,
                offsetX,
                offsetY,
                vpW,
                vpH,
                contentW,
                contentH,
                style.GapRow,
                style.GapColumn,
                pullOffsetPx,
                pullThresholdPx,
                effectivePullToRefresh && isRefreshing);
        }
        else
        {
            _scrollOverflowDepth++;
        }

        return viewportIdx;
    }

    internal void CloseScrollView()
    {
        EnsureActive();

        // Close inner scroll-content node first.
        CloseContainer();

        if (_scrollOverflowDepth > 0)
        {
            _scrollOverflowDepth--;
        }
        else if (_scrollDepth > 0)
        {
            ScrollScopeEntry scope = _scrollStack[--_scrollDepth];
            if (scope.PullOffsetPx > 2f || scope.IsRefreshing)
            {
                EmitPullToRefreshIndicator(
                    scope.OwnerComponentId,
                    scope.OwnerStableKey,
                    scope.ViewportWidth,
                    scope.PullOffsetPx,
                    scope.PullThresholdPx,
                    scope.IsRefreshing);
            }

            if (scope.ScrollbarOpacity > 0.001f)
            {
                EmitScrollbarThumbs(in scope);
            }
        }

        // Close outer viewport container.
        CloseContainer();
    }

    internal VirtualizeWindow BeginVirtualize(
        uint componentId,
        uint stableKey,
        int itemCount,
        float estimatedItemSize,
        int overscan,
        int resetKey,
        Orientation orientation = Orientation.Vertical,
        int ensureVisibleIndex = -1,
        float ensureVisibleMargin = 0f,
        int ensureVisibleKey = 0)
    {
        EnsureActive();

        bool isHorizontal = orientation == Orientation.Horizontal;
        int scrollSlotIdx = -1;
        float scrollOffset = 0f;
        float viewportExtent = isHorizontal ? _arena.LogicalWidth : _arena.LogicalHeight;
        float gap = 0f;
        bool hasScope = _scrollOverflowDepth == 0 && _scrollDepth > 0;

        if (hasScope)
        {
            ScrollScopeEntry scope = _scrollStack[_scrollDepth - 1];
            scrollSlotIdx = scope.ScrollSlotIndex;
            if (isHorizontal)
            {
                scrollOffset = scope.OffsetX;
                viewportExtent = scope.ViewportWidth > 0f ? scope.ViewportWidth : _arena.LogicalWidth;
                gap = scope.GapColumn;
            }
            else
            {
                scrollOffset = scope.OffsetY;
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
            window = _componentHost.VirtualizeStates.BeginWindowCore(
                new ComponentId(componentId),
                stableKey,
                itemCount,
                estimatedItemSize,
                overscan,
                resetKey,
                scrollSlotIdx,
                scrollOffset,
                viewportExtent,
                gap,
                _componentHost.CurrentFrame,
                orientation,
                ensureVisibleIndex,
                ensureVisibleMargin,
                ensureVisibleKey,
                _componentHost.ScrollStates,
                out bool scrollOffsetAdjusted,
                out float adjustedScrollOffset);

            if (scrollOffsetAdjusted && hasScope)
            {
                ScrollScopeEntry prev = _scrollStack[_scrollDepth - 1];
                if (prev.ContentNodeIndex < _nodeCount)
                {
                    if (isHorizontal)
                    {
                        (_nodes + prev.ContentNodeIndex)->ScrollOffsetX = adjustedScrollOffset;
                    }
                    else
                    {
                        (_nodes + prev.ContentNodeIndex)->ScrollOffsetY = adjustedScrollOffset - prev.PullOffsetPx;
                    }
                }

                _scrollStack[_scrollDepth - 1] = isHorizontal
                    ? prev.WithOffsetX(adjustedScrollOffset)
                    : prev.WithOffsetY(adjustedScrollOffset);
            }
        }
        else
        {
            int clamped = Math.Max(0, itemCount);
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

    internal uint BeginVirtualizeItem(int slotIndex, int itemIndex, Orientation orientation = Orientation.Vertical)
    {
        EnsureActive();
        Style wrapperStyle = orientation == Orientation.Horizontal
            ? Style.Default with
            {
                Direction = FlexDirection.Row,
                Height = Dimension.Percent(100f),
                FlexShrink = 0f,
            }
            : Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                FlexShrink = 0f,
            };
        uint wrapperIdx = OpenContainer(in wrapperStyle, 0, 0, InteractionFlags.None, ElementNode.NoEventSlot);
        if (slotIndex >= 0 && wrapperIdx != ElementNode.NoneIndex && _componentHost is not null)
        {
            _componentHost.VirtualizeStates.RecordItemNode(slotIndex, itemIndex, wrapperIdx);
        }

        return wrapperIdx;
    }

    internal void EndVirtualizeItem() => CloseContainer();

    internal void EndVirtualize(in VirtualizeWindow window)
    {
        EnsureActive();
        if (window.BottomSpacerPx > 0.01f)
        {
            Style trailingSpacer = window.Orientation == Orientation.Horizontal
                ? Style.Default with
                {
                    Width = Dimension.Px(window.BottomSpacerPx),
                    Height = Dimension.Percent(100f),
                    FlexShrink = 0f,
                }
                : Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Px(window.BottomSpacerPx),
                    FlexShrink = 0f,
                };
            _ = Box(in trailingSpacer);
        }
    }

    internal uint TextInput(
        in Style style,
        string? value,
        bool hasControlledValue,
        ReadOnlySpan<byte> placeholderUtf8,
        bool isPassword,
        bool isReadOnly,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction,
        ushort eventSlotId,
        bool applyDefaultFocusRing,
        uint userKey = 0,
        AutofillContentType autofill = AutofillContentType.None) =>
        TextInputCore(
            in style,
            value,
            hasControlledValue,
            syncUtf8: ReadOnlySpan<byte>.Empty,
            applySyncUtf8: false,
            placeholderUtf8,
            isPassword,
            isReadOnly,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            applyDefaultFocusRing,
            userKey,
            autofill);

    internal uint TextInputCore(
        in Style inputStyle,
        string? value,
        bool hasControlledValue,
        ReadOnlySpan<byte> syncUtf8,
        bool applySyncUtf8,
        ReadOnlySpan<byte> placeholderUtf8,
        bool isPassword,
        bool isReadOnly,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction,
        ushort eventSlotId,
        bool applyDefaultFocusRing,
        uint userKey = 0,
        AutofillContentType autofill = AutofillContentType.None)
    {
        EnsureActive();
        Style style = inputStyle;
        ApplyDiagnosticsOverrideIfAny(componentId, stableKey, ref style);

        bool focused = IsFocused(componentId, stableKey);
        Style outerStyle = style;
        outerStyle.Direction = FlexDirection.Row;
        outerStyle.AlignItems = AlignItems.Center;
        outerStyle.Flags |= StyleFlags.RoleTextInput;
        if (outerStyle.MinWidth.Unit == DimensionUnit.Auto)
        {
            // Allow flex-1 / constrained inputs to shrink cleanly below placeholder or typed text width
            // instead of pushing sibling buttons outside the viewport (preserves explicit `min-w-*`).
            outerStyle.MinWidth = Dimension.Px(0f);
        }

        if (applyDefaultFocusRing && focused && ShouldShowFocusRing(componentId, stableKey))
        {
            outerStyle.ShadowOffsetX = 0f;
            outerStyle.ShadowOffsetY = 0f;
            outerStyle.ShadowBlur = 0f;
            outerStyle.ShadowSpread = 2f;
            outerStyle.ShadowColor = ColorToken.FromTheme(ThemeColorId.FocusRing);
        }

        float fontSize = float.IsFinite(style.FontSize) && style.FontSize > 0f ? style.FontSize : 14f;
        float lineHeight = float.IsFinite(style.LineHeight) && style.LineHeight > 0f
            ? style.LineHeight
            : MathF.Ceiling(fontSize * 1.35f);
        ushort fontWeight = style.FontWeight > 0 ? style.FontWeight : (ushort)400;

        TextInputStateTable.TextInputSlot? slot = null;
        if (_componentHost is not null && componentId != 0 && stableKey != 0)
        {
            slot = applySyncUtf8
                ? _componentHost.TextInputStates.AcquireForRenderWithUtf8Sync(
                    new ComponentId(componentId),
                    stableKey,
                    syncUtf8,
                    applySyncUtf8: true,
                    isPassword,
                    isReadOnly,
                    eventSlotId,
                    fontSize,
                    lineHeight,
                    fontWeight,
                    _arena.DpiScale,
                    _componentHost.CurrentFrame,
                    userKey,
                    autofill)
                : _componentHost.TextInputStates.AcquireForRender(
                    new ComponentId(componentId),
                    stableKey,
                    value,
                    hasControlledValue,
                    isPassword,
                    isReadOnly,
                    eventSlotId,
                    fontSize,
                    lineHeight,
                    fontWeight,
                    _arena.DpiScale,
                    _componentHost.CurrentFrame,
                    userKey,
                    isMultiline: false,
                    autofill);
        }

        InteractionFlags flags = interaction |
            InteractionFlags.Clickable |
            InteractionFlags.Hoverable |
            InteractionFlags.Focusable |
            InteractionFlags.KeyInput |
            InteractionFlags.PointerCapture;

        uint containerIdx = OpenContainer(in outerStyle, componentId, stableKey, flags, eventSlotId, skipDiagnosticsPatch: true);

        bool hasHostlessText = slot is null && ((applySyncUtf8 && !syncUtf8.IsEmpty) || !string.IsNullOrEmpty(value));
        bool showingPlaceholder = (slot is null || slot.Buffer.LengthBytes == 0) &&
            !hasHostlessText &&
            !placeholderUtf8.IsEmpty;
        float scrollX = showingPlaceholder ? 0f : (slot?.Buffer.HorizontalScrollX ?? 0f);
        Style innerStyle = Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            Height = Dimension.Px(lineHeight),
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
        };
        _ = OpenContainer(
            in innerStyle,
            0,
            0,
            InteractionFlags.None,
            ElementNode.NoEventSlot,
            scrollOffsetX: scrollX,
            scrollOffsetY: 0f);

        ITextMetricsProvider? metrics = _componentHost?.TextMetrics;
        bool suppressGpuText = focused && !isReadOnly &&
            (_componentHost?.TextInputStates.ShouldSuppressGpuTextForNativeOverlay(slot) ?? false);
        if (slot is not null)
        {
            slot.WasFocusedDuringRender = focused;
            slot.WasGpuTextSuppressed = suppressGpuText;
        }

        uint textIdx = ElementNode.NoneIndex;
        if (!suppressGpuText)
        {
            // Selection highlight quad behind text when focused and selection is non-empty.
            if (focused && slot is not null && slot.Buffer.HasSelection)
            {
                float selStartX = TextInputStateTable.MeasureCaretX(slot, slot.Buffer.SelectionStart, metrics);
                float selEndX = TextInputStateTable.MeasureCaretX(slot, slot.Buffer.SelectionEnd, metrics);
                float selW = MathF.Max(2f, selEndX - selStartX);
                Style selStyle = Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(0f, float.NaN, float.NaN, selStartX),
                    Width = Dimension.Px(selW),
                    Height = Dimension.Px(lineHeight),
                    Background = ColorToken.FromTheme(ThemeColorId.Selection),
                    BorderRadius = Corners.All(2f),
                };
                _ = Box(in selStyle);
            }

            // Single-line text leaf (`StyleFlags.TextNoWrap`).
            Style textStyle = Style.Default with
            {
                FontSize = fontSize,
                LineHeight = lineHeight,
                FontWeight = fontWeight,
                TextColor = style.TextColor,
                Flags = StyleFlags.TextNoWrap,
                FlexShrink = 0f,
            };

            if (slot is not null && slot.Buffer.LengthBytes > 0)
            {
                if (isPassword)
                {
                    int maskLen = slot.Buffer.GetPasswordMaskByteLength();
                    if (maskLen <= 512)
                    {
                        Span<byte> maskBuf = stackalloc byte[maskLen];
                        int written = slot.Buffer.WritePasswordMaskUtf8(maskBuf);
                        textIdx = Text(in textStyle, maskBuf[..written]);
                    }
                    else
                    {
                        textIdx = EmitPasswordTextDirect(in textStyle, slot.Buffer);
                    }
                }
                else
                {
                    textIdx = Text(in textStyle, slot.Buffer.Utf8Span);
                }
            }
            else if (slot is null && applySyncUtf8 && !syncUtf8.IsEmpty)
            {
                textIdx = Text(in textStyle, syncUtf8);
            }
            else if (slot is null && !string.IsNullOrEmpty(value))
            {
                Span<byte> stackUtf8 = stackalloc byte[256];
                int count = Encoding.UTF8.GetByteCount(value);
                if (count <= stackUtf8.Length)
                {
                    int written = Encoding.UTF8.GetBytes(value, stackUtf8);
                    textIdx = Text(in textStyle, stackUtf8[..written]);
                }
                else
                {
                    textIdx = Text(in textStyle, Encoding.UTF8.GetBytes(value));
                }
            }
            else if (!placeholderUtf8.IsEmpty)
            {
                Style placeholderStyle = textStyle with
                {
                    TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted),
                    Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
                    Overflow = OverflowMode.Clip,
                    FlexShrink = 1f,
                    MinWidth = Dimension.Px(0f),
                };
                textIdx = Text(in placeholderStyle, placeholderUtf8);
            }
            else
            {
                textIdx = Text(in textStyle, ReadOnlySpan<byte>.Empty);
            }

            // IME preedit underline quads when composing (0 B GC).
            if (focused && !isPassword && slot is not null && slot.Buffer.HasMarkedText)
            {
                float markedStartX = TextInputStateTable.MeasureCaretX(slot, slot.Buffer.MarkedStartByte, metrics);
                float markedEndX = TextInputStateTable.MeasureCaretX(slot, slot.Buffer.MarkedEndByte, metrics);
                float markedW = MathF.Max(2f, markedEndX - markedStartX);
                float underlineTop = MathF.Max(0f, lineHeight - 2f);
                Style markedUnderline = Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(underlineTop, float.NaN, float.NaN, markedStartX),
                    Width = Dimension.Px(markedW),
                    Height = Dimension.Px(1.5f),
                    Background = ColorToken.FromTheme(ThemeColorId.TextMuted),
                };
                _ = Box(in markedUnderline);

                if (slot.Buffer.MarkedSelectedLengthByte > 0)
                {
                    int clauseStart = slot.Buffer.MarkedStartByte + slot.Buffer.MarkedSelectedOffsetByte;
                    int clauseEnd = clauseStart + slot.Buffer.MarkedSelectedLengthByte;
                    float clauseStartX = TextInputStateTable.MeasureCaretX(slot, clauseStart, metrics);
                    float clauseEndX = TextInputStateTable.MeasureCaretX(slot, clauseEnd, metrics);
                    float clauseW = MathF.Max(2f, clauseEndX - clauseStartX);
                    Style clauseUnderline = Style.Default with
                    {
                        Position = PositionMode.Absolute,
                        Inset = new Edges(MathF.Max(0f, lineHeight - 2.5f), float.NaN, float.NaN, clauseStartX),
                        Width = Dimension.Px(clauseW),
                        Height = Dimension.Px(2f),
                        Background = ColorToken.FromTheme(ThemeColorId.Accent),
                    };
                    _ = Box(in clauseUnderline);
                }
            }

            // Solid focused caret quad (`0` timers -> 0.0% idle CPU).
            if (focused && !isReadOnly && slot is not null)
            {
                float caretX = TextInputStateTable.MeasureCaretX(slot, slot.Buffer.CaretByteIndex, metrics);
                Style caretStyle = Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(0f, float.NaN, float.NaN, caretX),
                    Width = Dimension.Px(1.5f),
                    Height = Dimension.Px(lineHeight),
                    Background = ColorToken.FromTheme(ThemeColorId.Accent),
                };
                _ = Box(in caretStyle);
            }
        }

        CloseContainer(); // inner clipped box
        CloseContainer(); // outer text input container

        if (slot is not null)
        {
            slot.ContainerNodeIndex = containerIdx;
            slot.TextNodeIndex = textIdx;
            slot.TextColor = style.TextColor;
        }

        if (_componentHost is not null && containerIdx != ElementNode.NoneIndex &&
            (!placeholderUtf8.IsEmpty || _componentHost.AccessibilityMetadata.Count > 0))
        {
            _componentHost.AccessibilityMetadata.SetPlaceholderUtf8(
                new ComponentId(componentId),
                stableKey,
                containerIdx,
                placeholderUtf8,
                _componentHost.CurrentFrame);
        }

        return containerIdx;
    }

    internal uint OpenOverlay(
        in Style style,
        OverlayPlacement placement,
        short offsetPx,
        bool dismissOnOutsideClick,
        bool trapFocus,
        bool occludesPointer,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction,
        ushort eventSlotId)
    {
        EnsureActive();

        uint anchorIdx = placement == OverlayPlacement.ViewportPoint
            ? ElementNode.NoneIndex
            : _depth > 0
                ? _stack[_depth - 1].NodeIndex
                : ElementNode.NoneIndex;
        StyleFlags flags = style.Flags | StyleFlags.OverlayPortal;
        if (dismissOnOutsideClick)
        {
            flags |= StyleFlags.OverlayDismissOnOutsideClick;
        }

        if (trapFocus)
        {
            flags |= StyleFlags.OverlayFocusTrap;
        }

        if (occludesPointer)
        {
            flags |= StyleFlags.OverlayOccludesPointer;
        }

        Style overlayStyle = style with
        {
            Flags = flags,
            OverlayPlacement = placement,
            OverlayOffsetPx = offsetPx,
        };

        return OpenContainer(
            in overlayStyle,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            scrollOffsetX: 0f,
            scrollOffsetY: 0f,
            overlayAnchorIndex: anchorIdx);
    }

    internal void CloseOverlay() => CloseContainer();

    private void EmitScrollbarThumbs(in ScrollScopeEntry scope)
    {
        const float ThumbThickness = 8f;
        const float TrackMargin = 2f;
        const float MinThumbLength = 24f;
        const InteractionFlags ThumbFlags =
            InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.PointerCapture;

        bool vertical = scope.Direction is ScrollDirection.Vertical or ScrollDirection.Both;
        if (vertical && scope.ViewportHeight > 12f && scope.ContentHeight > scope.ViewportHeight + 0.5f)
        {
            float trackH = MathF.Max(1f, scope.ViewportHeight - (TrackMargin * 2f));
            float ratio = Math.Clamp(scope.ViewportHeight / scope.ContentHeight, 0f, 1f);
            float thumbH = Math.Clamp(trackH * ratio, MathF.Min(MinThumbLength, trackH), trackH);
            float maxScroll = MathF.Max(1f, scope.ContentHeight - scope.ViewportHeight);
            float progress = Math.Clamp(scope.OffsetY / maxScroll, 0f, 1f);
            float thumbTop = TrackMargin + ((trackH - thumbH) * progress);

            Style thumbStyle = Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(thumbTop, TrackMargin, float.NaN, float.NaN),
                Width = Dimension.Px(ThumbThickness),
                Height = Dimension.Px(thumbH),
                BorderRadius = Corners.All(ThumbThickness * 0.5f),
                Background = ColorToken.FromTheme(ThemeColorId.ScrollbarThumb),
            };
            if (scope.ScrollbarOpacity < 0.999f)
            {
                VisualEffect fadeFx = VisualEffect.Identity with { Opacity = scope.ScrollbarOpacity };
                AttachVisualEffect(ref thumbStyle, in fadeFx);
            }

            uint vThumbKey = ScrollStateTable.GetVerticalThumbKey(scope.OwnerStableKey);
            _ = Box(in thumbStyle, scope.OwnerComponentId, vThumbKey, vThumbKey != 0 ? ThumbFlags : InteractionFlags.None);
        }

        bool horizontal = scope.Direction is ScrollDirection.Horizontal or ScrollDirection.Both;
        if (horizontal && scope.ViewportWidth > 12f && scope.ContentWidth > scope.ViewportWidth + 0.5f)
        {
            float trackW = MathF.Max(1f, scope.ViewportWidth - (TrackMargin * 2f));
            float ratio = Math.Clamp(scope.ViewportWidth / scope.ContentWidth, 0f, 1f);
            float thumbW = Math.Clamp(trackW * ratio, MathF.Min(MinThumbLength, trackW), trackW);
            float maxScroll = MathF.Max(1f, scope.ContentWidth - scope.ViewportWidth);
            float progress = Math.Clamp(scope.OffsetX / maxScroll, 0f, 1f);
            float thumbLeft = TrackMargin + ((trackW - thumbW) * progress);

            Style thumbStyle = Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(float.NaN, float.NaN, TrackMargin, thumbLeft),
                Width = Dimension.Px(thumbW),
                Height = Dimension.Px(ThumbThickness),
                BorderRadius = Corners.All(ThumbThickness * 0.5f),
                Background = ColorToken.FromTheme(ThemeColorId.ScrollbarThumb),
            };
            if (scope.ScrollbarOpacity < 0.999f)
            {
                VisualEffect fadeFx = VisualEffect.Identity with { Opacity = scope.ScrollbarOpacity };
                AttachVisualEffect(ref thumbStyle, in fadeFx);
            }

            uint hThumbKey = ScrollStateTable.GetHorizontalThumbKey(scope.OwnerStableKey);
            _ = Box(in thumbStyle, scope.OwnerComponentId, hThumbKey, hThumbKey != 0 ? ThumbFlags : InteractionFlags.None);
        }
    }

    private uint EmitPasswordTextDirect(in Style textStyle, TextInputBuffer buffer)
    {
        if (_skippedDepth > 0 || (_depth == 0 && _rootNodeIndex != ElementNode.NoneIndex))
        {
            _truncated = true;
            return ElementNode.NoneIndex;
        }

        int maskLen = buffer.GetPasswordMaskByteLength();
        uint remaining = (uint)FrameArena.Utf8CapacityBytes - _utf8ByteCount;
        if ((uint)maskLen > remaining)
        {
            _truncated = true;
            return ElementNode.NoneIndex;
        }

        uint offset = _utf8ByteCount;
        int written = buffer.WritePasswordMaskUtf8(new Span<byte>(_utf8Base + offset, maskLen));
        _utf8ByteCount = offset + (uint)written;
        uint nodeIdx = EmitNode(ElementKind.Text, in textStyle, offset, (uint)written, 0, 0, InteractionFlags.None, ElementNode.NoEventSlot);
        if (nodeIdx == ElementNode.NoneIndex)
        {
            _utf8ByteCount = offset;
            _arena.SyncCounts(_nodeCount, _utf8ByteCount, _rootNodeIndex, _hasOverlays);
        }

        return nodeIdx;
    }

    private readonly struct ScrollScopeEntry
    {
        public readonly int ScrollSlotIndex;
        public readonly uint OwnerComponentId;
        public readonly uint OwnerStableKey;
        public readonly uint ContentNodeIndex;
        public readonly ScrollDirection Direction;
        public readonly float ScrollbarOpacity;
        public readonly float OffsetX;
        public readonly float OffsetY;
        public readonly float ViewportWidth;
        public readonly float ViewportHeight;
        public readonly float ContentWidth;
        public readonly float ContentHeight;
        public readonly float GapRow;
        public readonly float GapColumn;
        public readonly float PullOffsetPx;
        public readonly float PullThresholdPx;
        public readonly bool IsRefreshing;

        public ScrollScopeEntry(
            int scrollSlotIndex,
            uint ownerComponentId,
            uint ownerStableKey,
            uint contentNodeIndex,
            ScrollDirection direction,
            float scrollbarOpacity,
            float offsetX,
            float offsetY,
            float viewportWidth,
            float viewportHeight,
            float contentWidth,
            float contentHeight,
            float gapRow,
            float gapColumn,
            float pullOffsetPx,
            float pullThresholdPx,
            bool isRefreshing)
        {
            ScrollSlotIndex = scrollSlotIndex;
            OwnerComponentId = ownerComponentId;
            OwnerStableKey = ownerStableKey;
            ContentNodeIndex = contentNodeIndex;
            Direction = direction;
            ScrollbarOpacity = scrollbarOpacity;
            OffsetX = offsetX;
            OffsetY = offsetY;
            ViewportWidth = viewportWidth;
            ViewportHeight = viewportHeight;
            ContentWidth = contentWidth;
            ContentHeight = contentHeight;
            GapRow = gapRow;
            GapColumn = gapColumn;
            PullOffsetPx = pullOffsetPx;
            PullThresholdPx = pullThresholdPx;
            IsRefreshing = isRefreshing;
        }

        public ScrollScopeEntry WithOffsetX(float nextOffsetX) => new(
            ScrollSlotIndex,
            OwnerComponentId,
            OwnerStableKey,
            ContentNodeIndex,
            Direction,
            ScrollbarOpacity,
            nextOffsetX,
            OffsetY,
            ViewportWidth,
            ViewportHeight,
            ContentWidth,
            ContentHeight,
            GapRow,
            GapColumn,
            PullOffsetPx,
            PullThresholdPx,
            IsRefreshing);

        public ScrollScopeEntry WithOffsetY(float nextOffsetY) => new(
            ScrollSlotIndex,
            OwnerComponentId,
            OwnerStableKey,
            ContentNodeIndex,
            Direction,
            ScrollbarOpacity,
            OffsetX,
            nextOffsetY,
            ViewportWidth,
            ViewportHeight,
            ContentWidth,
            ContentHeight,
            GapRow,
            GapColumn,
            PullOffsetPx,
            PullThresholdPx,
            IsRefreshing);
    }

    [InlineArray(MaxScrollDepth)]
    private struct ScrollScopeStack
    {
        private ScrollScopeEntry _element0;
    }
}
