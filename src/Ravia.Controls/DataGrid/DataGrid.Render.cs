namespace Ravia.Controls;

public sealed partial class DataGrid
{
    private const uint HeaderRowKey = 0x4447_4852u; // 'DGHR'
    private const uint BodyRowSalt = 0x4447_4252u; // 'DGBR'
    private const uint BodyCellSalt = 0x4447_4243u; // 'DGBC'

    private static readonly StyleOverride s_rootVisualDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
        .WithBorderRadius(Corners.All(6f));

    private static readonly StyleOverride s_headerPlainDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated));

    private static readonly StyleOverride s_headerGridlineDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated))
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle));

    private static readonly StyleOverride s_cellSurfacePlainDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface));

    private static readonly StyleOverride s_cellSurfaceGridlineDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle));

    private static readonly StyleOverride s_cellTransparentPlainDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.Transparent);

    private static readonly StyleOverride s_cellTransparentGridlineDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.Transparent)
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle));

    /// <summary>Stack-only pre-resolved composite part patches computed once per <see cref="RenderCore"/> frame (0 B GC).</summary>
    private readonly ref struct DataGridPartStyles
    {
        public readonly StyleOverride Header;
        public readonly StyleOverride Row;
        public readonly StyleOverride Cell;
        public readonly bool HeaderHasCustomSurface;
        public readonly bool HasRowFill;
        public readonly bool Unstyled;

        public DataGridPartStyles(
            scoped in StyleOverride header,
            scoped in StyleOverride row,
            scoped in StyleOverride cell,
            bool headerHasCustomSurface,
            bool hasRowFill,
            bool unstyled)
        {
            Header = header;
            Row = row;
            Cell = cell;
            HeaderHasCustomSurface = headerHasCustomSurface;
            HasRowFill = hasRowFill;
            Unstyled = unstyled;
        }
    }

    private static ref readonly StyleOverride SelectCellVisualDefaults(bool hasRowFill, bool showGridLines)
    {
        if (hasRowFill)
        {
            return ref (showGridLines ? ref s_cellTransparentGridlineDefaults : ref s_cellTransparentPlainDefaults);
        }

        return ref (showGridLines ? ref s_cellSurfaceGridlineDefaults : ref s_cellSurfacePlainDefaults);
    }

    private static Style ApplyPartStyle(scoped ref FrameBuilder b, in Style structural, in StyleOverride resolved) =>
        resolved.HasVisualEffect ? b.BuildStyle(in structural, in resolved) : resolved.Apply(in structural);

    private static bool HasCustomSurfaceFill(
        in StyleOverride resolved,
        bool ignoreDefaultBackground,
        ColorToken defaultBackground)
    {
        bool hasBg = (resolved.Mask & StyleOverrideMask.Background) != 0 &&
            (ignoreDefaultBackground
                ? !resolved.Values.Background.Equals(defaultBackground)
                : resolved.Values.Background.IsVisible);
        bool hasGrad = resolved.HasGradient &&
            !resolved.GradientCleared &&
            resolved.Gradient.Kind != GradientKind.None;
        bool hasGlass = (resolved.FxPatch.Mask & NodeFxPatchMask.BackdropGlass) != 0 &&
            resolved.FxPatch.BackdropFxKind != GpuFxKind.None;
        bool hasBlur = (resolved.Effects.Mask & NodeEffectPatchMask.BackdropBlur) != 0 &&
            resolved.Effects.BackdropBlurPx > 0f;
        return hasBg || hasGrad || hasGlass || hasBlur;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        _inRender = true;
        ReleaseStaleDeferredDrainLatch();
        try
        {
            // C3b: the grid is LTR-only — it renders left-to-right also under an RTL layout direction.
            using (b.PushDirection(TextDirection.Ltr))
            {
                RenderCore(ref b, selfId);
            }
        }
        finally
        {
            _inRender = false;
        }
    }

    private void RenderCore(scoped ref FrameBuilder b, ComponentId selfId)
    {
        int rowCount = SafeRowCount;
        int colCount = SafeColumnCount;
        float headerHeight = SafeHeaderHeight;
        float rowHeaderW = SafeRowHeaderWidth;
        float defaultColW = SafeDefaultColumnWidth;
        int overscanRows = Math.Clamp(OverscanRows, 0, 8);
        int overscanCols = Math.Clamp(OverscanColumns, 0, 4);
        _measureRequestsThisFrame = 0;

        EnsureColumnPrefixSums(colCount, defaultColW, ColumnWidths);
        if (_autoFitPhase == 2)
        {
            ResolveAutoFitProbes();
            EnsureColumnPrefixSums(colCount, defaultColW, ColumnWidths);
        }

        if (TryGetSettledLayoutBox(out LayoutBox settledBody, BodyScrollKey) &&
            settledBody.Width > 0.5f &&
            settledBody.Height > 0.5f)
        {
            _settledBodyBox = settledBody;
        }

        InteractionState rootInteraction = b.GetInteraction(GridRootKey);
        bool isFocused = rootInteraction.IsFocused;
        bool showFocusRing = rootInteraction.ShowFocusRing;
        StyleConditionFlags rootConditions = StyleConditionFlagsHelper.FromInteraction(in rootInteraction) & ~StyleConditionFlags.Active;

        Style structuralRoot = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            FlexGrow = 1f,
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(0f),
            Overflow = OverflowMode.Clip,
        };
        StyleOverride localStyle = Style ?? StyleOverride.None;
        Style rootStyle = ControlRootStyleHelper.ResolveRootWithContext(
            ref b,
            in structuralRoot,
            in s_rootVisualDefaults,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            rootConditions,
            suppressGlobalRules: false,
            attachVisualEffect: true,
            out StyleOverride resolvedRoot,
            out ComponentStyleContext rootCtx);

        // Resolve @part header, @part row, and @part cell ONCE per frame in idle condition (O(1) regardless of visible cells).
        ComponentStyleContext idlePartCtx = ControlRootStyleHelper.WithPartConditions(in rootCtx, StyleConditionFlags.None);
        ref readonly StyleOverride headerDefaults = ref (ShowGridLines ? ref s_headerGridlineDefaults : ref s_headerPlainDefaults);
        StyleOverride resolvedHeader = idlePartCtx.ResolvePart(
            RaviaControlStyleTargets.DataGridHeader,
            in headerDefaults,
            StyleOverride.None,
            out _);
        StyleOverride resolvedRow = idlePartCtx.ResolvePart(
            RaviaControlStyleTargets.DataGridRow,
            StyleOverride.None,
            StyleOverride.None,
            out _);
        bool hasRowFill = !Unstyled && HasCustomSurfaceFill(in resolvedRow, ignoreDefaultBackground: false, defaultBackground: default);
        ref readonly StyleOverride cellVisualDefaults = ref SelectCellVisualDefaults(hasRowFill, ShowGridLines);
        StyleOverride resolvedCell = idlePartCtx.ResolvePart(
            RaviaControlStyleTargets.DataGridCell,
            in cellVisualDefaults,
            StyleOverride.None,
            out _);
        bool headerHasCustomSurface = !Unstyled &&
            HasCustomSurfaceFill(in resolvedHeader, ignoreDefaultBackground: true, defaultBackground: ColorToken.FromTheme(ThemeColorId.SurfaceElevated));
        var parts = new DataGridPartStyles(
            in resolvedHeader,
            in resolvedRow,
            in resolvedCell,
            headerHasCustomSurface,
            hasRowFill,
            Unstyled);

        float scrollX = 0f;
        float scrollY = 0f;
        float bodyVpW = _settledBodyBox.Width > 0f ? _settledBodyBox.Width : MathF.Max(0f, b.ViewportWidth - rowHeaderW);
        float bodyVpH = _settledBodyBox.Height > 0f ? _settledBodyBox.Height : UnsettledBodyHeight(b.ViewportHeight, headerHeight, in rootStyle);
        if (b.TryGetScrollMetrics(selfId, BodyScrollKey, out float ox, out float oy, out float vw, out float vh, out _, out _))
        {
            scrollX = ox;
            scrollY = oy;
            if (vw > 0.5f) bodyVpW = vw;
            if (vh > 0.5f) bodyVpH = vh;
        }

        // Sorted permutation (rebuilt only on descriptor / RowCount / SortVersion / comparer change) + row layout.
        if (EnsureRowOrder())
        {
            OnRowOrderChanged();
        }

        EnsureRowLayout(rowCount);
        scrollY = ApplyRowOrderAnchor(scrollX, scrollY, bodyVpH, rowCount);
        if (IsMeasuredMode && _rowLayoutActive)
        {
            float delta = ConsumeRowMeasurements(RowAtY(scrollY, rowCount));
            if (MathF.Abs(delta) > 0.01f)
            {
                scrollY = MathF.Max(0f, scrollY + delta);
                SetScrollOffset(BodyScrollKey, scrollX, scrollY);
            }
        }

        _lastRenderedScrollX = scrollX;
        _lastRenderedScrollY = scrollY;
        _lastRenderedBodyVpW = bodyVpW;
        _lastRenderedBodyVpH = bodyVpH;

        // While edge auto-scrolling during drag-selection, keep Active cell synced to the scrolled pointer position.
        if (_isDragSelecting &&
            SelectionMode == DataGridSelectionMode.CellRange &&
            TryHitTestBodyCell(
                _lastDragPointerX,
                _lastDragPointerY,
                in _settledBodyBox,
                scrollX,
                scrollY,
                rowCount,
                colCount,
                clampToBounds: true,
                out int autoRow,
                out int autoCol))
        {
            var nextActive = new DataGridCell(DataRowAt(autoRow), DataColAt(autoCol));
            if (!_selection.IsEmpty && _selection.Active != nextActive)
            {
                _selection = new DataGridCellRange(_selection.Anchor, nextActive);
                UpdateSelectionExtentFlags();
                _deferredSelectionChanged = true; // raised from the post-frame drain, never mid-render
            }
        }

        ComputeVisibleRowRange(scrollY, bodyVpH, rowCount, overscanRows, out int firstRow, out int lastRow);
        ComputeVisibleColumnRange(scrollX, bodyVpW, colCount, overscanCols, out int firstCol, out int lastCol);
        if (IsMeasuredMode && _rowLayoutActive)
        {
            InvalidateMeasuredRowsOnColumnChange(firstCol, lastCol);
        }

        CommitIfEditedCellScrolledOut(scrollX, scrollY, bodyVpW, bodyVpH);

        if (showFocusRing)
        {
            ControlRootStyleHelper.ApplyFocusRingBorder(ref rootStyle, minWidth: 1.5f);
        }

        // Outer GridRootKey: Focusable | KeyInput | Hoverable + ShortcutScope (NO RoleScrollArea, NO Clickable).
        uint rootIdx = b.BeginShortcutScope(
            in rootStyle,
            handler: this,
            active: isFocused,
            componentId: selfId.Value,
            stableKey: GridRootKey,
            interaction: InteractionFlags.Focusable | InteractionFlags.KeyInput | InteractionFlags.Hoverable,
            eventSlotId: RootSlotId);
        ControlRootStyleHelper.ApplyChannels(ref b, rootIdx, in resolvedRoot, clearPerSideBorders: showFocusRing);

        int rowOffset = headerHeight > 0f ? 1 : 0;
        int colOffset = rowHeaderW > 0f ? 1 : 0;
        b.SetAccessibilityRole(rootIdx, selfId.Value, GridRootKey, AccessibilityRole.Table);
        b.SetAccessibilityTableInfo(
            rootIdx,
            selfId.Value,
            GridRootKey,
            new AccessibilityTableCellInfo(
                RowCount: rowCount + rowOffset,
                ColumnCount: colCount + colOffset));
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(rootIdx, selfId.Value, GridRootKey, AriaLabel);
        }

        EmitAccessibilitySelectionValue(ref b, rootIdx, selfId.Value);
        b.SetTestId(rootIdx, selfId.Value, GridRootKey, TestId);

        // 1. Top Header Row (Corner + Sticky Column Headers).
        if (headerHeight > 0f)
        {
            Style headerRowStyle = global::Ravia.Style.Default with
            {
                Direction = FlexDirection.Row,
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(headerHeight),
                FlexShrink = 0f,
                Overflow = OverflowMode.Clip,
                Background = parts.Unstyled || parts.HeaderHasCustomSurface
                    ? ColorToken.Transparent
                    : ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            };
            uint headerRowIdx = b.OpenBox(in headerRowStyle, selfId.Value, HeaderRowKey);
            b.SetAccessibilityRole(headerRowIdx, selfId.Value, HeaderRowKey, AccessibilityRole.TableRow);
            b.SetAccessibilityTableInfo(
                headerRowIdx,
                selfId.Value,
                HeaderRowKey,
                new AccessibilityTableCellInfo(RowIndex: 0));

            if (rowHeaderW > 0f)
            {
                RenderCorner(ref b, selfId, rowHeaderW, headerHeight, in parts);
            }

            RenderStickyColumnHeaders(ref b, selfId, firstCol, lastCol, scrollX, headerHeight, colOffset, in parts);
            b.CloseBox();
        }

        // 2. Main Body Row (Sticky Row Header Gutter + 2D Scrollable Body).
        Style bodyRowStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            FlexGrow = 1f,
            Width = Dimension.Percent(100f),
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(0f),
            Overflow = OverflowMode.Clip,
        };
        _ = b.OpenBox(in bodyRowStyle);

        if (rowHeaderW > 0f)
        {
            RenderStickyRowHeaders(ref b, selfId, firstRow, lastRow, scrollY, rowHeaderW, rowOffset, in parts);
        }

        RenderScrollableBody(ref b, selfId, rowCount, colCount, firstRow, lastRow, firstCol, lastCol, rowOffset, colOffset, in parts);

        b.CloseBox();
        RenderEditor(ref b, selfId, scrollX, scrollY);
        b.EndShortcutScope();

        if (_autoFitPhase == 1)
        {
            _probeFirstRow = firstRow;
            _probeLastRow = lastRow;
            _autoFitPhase = 2;
        }

        LastFrameMeasureRequests = _measureRequestsThisFrame;
        PeakFrameMeasureRequests = Math.Max(PeakFrameMeasureRequests, _measureRequestsThisFrame);
        RecordActiveRowAnchor(scrollY, bodyVpH);
        QueueDeferredWork(ref b);
    }

    private void RenderScrollableBody(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        int rowCount,
        int colCount,
        int firstRow,
        int lastRow,
        int firstCol,
        int lastCol,
        int rowOffset,
        int colOffset,
        scoped in DataGridPartStyles parts)
    {
        Style scrollStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(0f),
            Height = Dimension.Percent(100f),
            Background = parts.Unstyled || parts.HasRowFill
                ? ColorToken.Transparent
                : ColorToken.FromTheme(ThemeColorId.Surface),
        };

        uint bodyViewportIdx = b.OpenScrollView(
            in scrollStyle,
            ScrollDirection.Both,
            showScrollbar: ShowScrollbars,
            componentId: selfId.Value,
            stableKey: BodyScrollKey,
            interaction: InteractionFlags.Scrollable);
        b.RegisterLayoutSettleWaiter(selfId, bodyViewportIdx, _settledBodyBox.Width, _settledBodyBox.Height, BodyScrollKey);

        float contentW = TotalScrollableWidth;
        float contentH = TotalRowsHeight(rowCount);

        InteractionFlags surfaceFlags = _viewport.InputModality == InputModality.Touch
            ? InteractionFlags.Clickable
            : InteractionFlags.Clickable | InteractionFlags.PointerCapture | InteractionFlags.PointerMove;

        Style canvasStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(contentW),
            Height = Dimension.Px(contentH),
            FlexShrink = 0f,
            Position = PositionMode.Relative,
        };
        uint surfaceIdx = b.OpenBox(
            in canvasStyle,
            selfId.Value,
            BodySurfaceKey,
            surfaceFlags,
            BodySlotId);
        b.SetAccessibilityRole(surfaceIdx, selfId.Value, BodySurfaceKey, AccessibilityRole.Group);
        b.RegisterGestureTarget(selfId.Value, BodySurfaceKey, surfaceIdx, BodySlotId, GestureCapabilities.DoubleTap);

        bool hasSelection = !_selection.IsEmpty && rowCount > 0 && colCount > 0;
        int selMinR = 0, selMaxR = -1, selMinC = 0, selMaxC = -1, actR = -1, actC = -1;
        if (hasSelection)
        {
            GetDisplaySelectionRect(out selMinR, out selMaxR, out selMinC, out selMaxC);
            GetActiveDisplayCell(out actR, out actC);
        }

        bool measured = IsMeasuredMode && _rowLayoutActive;
        int probeCol = _autoFitPhase == 1 ? DisplayColOf(_autoFitDataCol) : -1;
        float estimate = SafeEstimatedRowHeight;
        RenderFragment<DataGridCellContext> cellTpl = CellTemplate;
        int maxRealizedCols = firstCol <= lastCol ? lastCol - firstCol + 1 : 0;
        float rowLeft = firstCol <= lastCol ? GetColumnLeft(firstCol) : 0f;
        float rowW = firstCol <= lastCol ? GetColumnLeft(lastCol) + GetColumnWidth(lastCol) - rowLeft : 0f;
        for (int r = firstRow; r <= lastRow; r++)
        {
            int dataRow = DataRowAt(r);
            float rowTop = RowTop(r);
            float rowH = RowHeightAt(r);
            uint rowKey = RaviaKeys.Combine(BodyRowSalt, (uint)(r - firstRow + 1));
            uint rowIdx;
            if (measured)
            {
                bool measure = TryClaimRowMeasurement(dataRow, out float cached);
                Style rowStructural = global::Ravia.Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(rowTop, float.NaN, float.NaN, rowLeft),
                    Width = Dimension.Px(rowW),
                    Height = measure ? Dimension.Auto : Dimension.Px(cached > 0f ? cached : rowH),
                    MinHeight = Dimension.Px(estimate),
                    Direction = FlexDirection.Row,
                    AlignItems = AlignItems.Stretch,
                };
                Style rowStyle = ApplyPartStyle(ref b, in rowStructural, in parts.Row);
                rowStyle.Position = PositionMode.Absolute;
                rowStyle.Inset = new Edges(rowTop, float.NaN, float.NaN, rowLeft);
                rowStyle.Width = Dimension.Px(rowW);
                rowStyle.Height = measure ? Dimension.Auto : Dimension.Px(cached > 0f ? cached : rowH);
                rowStyle.MinHeight = Dimension.Px(estimate);
                rowStyle.Direction = FlexDirection.Row;
                rowStyle.AlignItems = AlignItems.Stretch;
                rowStyle.JustifyContent = JustifyContent.FlexStart;
                rowStyle.FlexWrap = FlexWrap.NoWrap;
                rowStyle.GapColumn = 0f;
                rowStyle.Padding = Edges.Zero;
                rowStyle.Margin = Edges.Zero;
                float uniformRowBorder = rowStyle.BorderWidth;
                rowStyle.BorderWidth = 0f;
                rowIdx = b.OpenBox(in rowStyle, selfId.Value, rowKey);
                ControlRootStyleHelper.ApplyPartChannels(ref b, rowIdx, in parts.Row, glassFallbackColor: ThemeColorId.Surface);
                NeutralizeHorizontalRowBordersIfNeeded(ref b, rowIdx, in parts.Row, uniformRowBorder);
                if (measure)
                {
                    b.RegisterLayoutSettleWaiter(selfId, rowIdx, rowW, estimate, RaviaKeys.Combine(RowMeasureSalt, (uint)dataRow));
                }
            }
            else
            {
                Style rowStructural = global::Ravia.Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(rowTop, float.NaN, float.NaN, rowLeft),
                    Width = Dimension.Px(rowW),
                    Height = Dimension.Px(rowH),
                    Direction = FlexDirection.Row,
                    AlignItems = AlignItems.Stretch,
                };
                Style rowStyle = ApplyPartStyle(ref b, in rowStructural, in parts.Row);
                rowStyle.Position = PositionMode.Absolute;
                rowStyle.Inset = new Edges(rowTop, float.NaN, float.NaN, rowLeft);
                rowStyle.Width = Dimension.Px(rowW);
                rowStyle.Height = Dimension.Px(rowH);
                rowStyle.Direction = FlexDirection.Row;
                rowStyle.AlignItems = AlignItems.Stretch;
                rowStyle.JustifyContent = JustifyContent.FlexStart;
                rowStyle.FlexWrap = FlexWrap.NoWrap;
                rowStyle.GapColumn = 0f;
                rowStyle.Padding = Edges.Zero;
                rowStyle.Margin = Edges.Zero;
                float uniformRowBorder = rowStyle.BorderWidth;
                rowStyle.BorderWidth = 0f;
                rowIdx = b.OpenBox(in rowStyle, selfId.Value, rowKey);
                ControlRootStyleHelper.ApplyPartChannels(ref b, rowIdx, in parts.Row, glassFallbackColor: ThemeColorId.Surface);
                NeutralizeHorizontalRowBordersIfNeeded(ref b, rowIdx, in parts.Row, uniformRowBorder);
            }

            b.SetAccessibilityRole(rowIdx, selfId.Value, rowKey, AccessibilityRole.TableRow);
            b.SetAccessibilityTableInfo(
                rowIdx,
                selfId.Value,
                rowKey,
                new AccessibilityTableCellInfo(RowIndex: r + rowOffset));

            for (int c = firstCol; c <= lastCol; c++)
            {
                int dataCol = DataColAt(c);
                bool isSelected = hasSelection && r >= selMinR && r <= selMaxR && c >= selMinC && c <= selMaxC;
                bool isActive = r == actR && c == actC;
                float colW = GetColumnWidth(c);
                Style cellStructural = global::Ravia.Style.Default with
                {
                    Position = PositionMode.Relative,
                    Width = Dimension.Px(colW),
                    Height = measured ? Dimension.Auto : Dimension.Px(rowH),
                    FlexShrink = 0f,
                    Direction = FlexDirection.Row,
                    AlignItems = AlignItems.Center,
                    Overflow = OverflowMode.Clip,
                };
                Style cellStyle = ApplyPartStyle(ref b, in cellStructural, in parts.Cell);
                cellStyle.Position = PositionMode.Relative;
                cellStyle.Width = Dimension.Px(colW);
                cellStyle.Height = measured ? Dimension.Auto : Dimension.Px(rowH);
                cellStyle.FlexShrink = 0f;
                cellStyle.Direction = FlexDirection.Row;
                cellStyle.AlignItems = AlignItems.Center;
                cellStyle.Overflow = OverflowMode.Clip;
                cellStyle.Margin = Edges.Zero;
                if (isSelected && !parts.Unstyled)
                {
                    cellStyle.Background = ColorToken.FromTheme(ThemeColorId.Selection);
                }

                uint cellKey = RaviaKeys.Combine(
                    BodyCellSalt,
                    (uint)((r - firstRow) * maxRealizedCols + (c - firstCol) + 1));
                uint cellIdx = b.OpenBox(in cellStyle, selfId.Value, cellKey);
                ControlRootStyleHelper.ApplyPartChannels(
                    ref b,
                    cellIdx,
                    in parts.Cell,
                    glassFallbackColor: ThemeColorId.Surface,
                    clearGradient: isSelected && !parts.Unstyled);
                b.SetAccessibilityRole(cellIdx, selfId.Value, cellKey, AccessibilityRole.TableCell);
                b.SetAccessibilityTableInfo(
                    cellIdx,
                    selfId.Value,
                    cellKey,
                    new AccessibilityTableCellInfo(
                        RowIndex: r + rowOffset,
                        ColumnIndex: c + colOffset,
                        IsHeader: false));
                b.SetAccessibilityState(
                    cellIdx,
                    selfId.Value,
                    cellKey,
                    isSelected ? AccessibilityStates.Selected : AccessibilityStates.None);

                if (cellTpl.HasValue)
                {
                    var ctx = new DataGridCellContext(dataRow, dataCol, isSelected, isActive)
                    {
                        DisplayRowIndex = r,
                        DisplayColumnIndex = c,
                    };
                    uint itemKey = PackFragmentItemKey(DataGridRegion.Body, dataRow, dataCol);
                    if (c == probeCol)
                    {
                        RenderProbe(ref b, selfId, (uint)(r + 2), in ctx, cellTpl, itemKey);
                    }
                    else
                    {
                        cellTpl.Invoke(ref b, in ctx, itemKey);
                    }
                }

                b.CloseBox();
            }

            b.CloseBox();
        }

        // Contiguous display-space selection border + active cell cursor outline (at most +2 nodes total).
        if (hasSelection)
        {
            float selLeft = GetColumnLeft(selMinC);
            float selRight = GetColumnLeft(selMaxC) + GetColumnWidth(selMaxC);
            float selTop = RowTop(selMinR);
            float selBottom = RowTop(selMaxR) + RowHeightAt(selMaxR);

            Style rangeOutlineStyle = global::Ravia.Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(selTop, float.NaN, float.NaN, selLeft),
                Width = Dimension.Px(MathF.Max(0f, selRight - selLeft)),
                Height = Dimension.Px(MathF.Max(0f, selBottom - selTop)),
                Background = ColorToken.Transparent,
                BorderWidth = 1.5f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.Accent),
            };
            _ = b.Box(in rangeOutlineStyle);

            if (selMaxR > selMinR || selMaxC > selMinC)
            {
                Style activeOutlineStyle = global::Ravia.Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(RowTop(actR), float.NaN, float.NaN, GetColumnLeft(actC)),
                    Width = Dimension.Px(GetColumnWidth(actC)),
                    Height = Dimension.Px(RowHeightAt(actR)),
                    Background = ColorToken.Transparent,
                    BorderWidth = 2f,
                    BorderColor = ColorToken.FromTheme(ThemeColorId.FocusRing),
                };
                _ = b.Box(in activeOutlineStyle);
            }
        }

        b.CloseBox();
        b.CloseScrollView();
    }

    private void EmitAccessibilitySelectionValue(scoped ref FrameBuilder b, uint rootIdx, uint compId)
    {
        if (_selection.IsEmpty)
        {
            b.SetAccessibilityValue(rootIdx, compId, GridRootKey, ReadOnlySpan<byte>.Empty);
            return;
        }

        GetDisplaySelectionRect(out int minR, out int maxR, out int minC, out int maxC);
        GetActiveDisplayCell(out int actR, out int actC);
        Span<byte> buf = stackalloc byte[64];
        int pos = 0;
        if (minR == maxR && minC == maxC)
        {
            if (AppendAscii(buf, ref pos, "Row "u8) &&
                AppendInt(buf, ref pos, actR + 1) &&
                AppendAscii(buf, ref pos, ", Col "u8) &&
                AppendInt(buf, ref pos, actC + 1))
            {
                b.SetAccessibilityValue(rootIdx, compId, GridRootKey, buf[..pos]);
            }
        }
        else if (AppendAscii(buf, ref pos, "R"u8) &&
            AppendInt(buf, ref pos, minR + 1) &&
            AppendAscii(buf, ref pos, ":C"u8) &&
            AppendInt(buf, ref pos, minC + 1) &&
            AppendAscii(buf, ref pos, "-R"u8) &&
            AppendInt(buf, ref pos, maxR + 1) &&
            AppendAscii(buf, ref pos, ":C"u8) &&
            AppendInt(buf, ref pos, maxC + 1))
        {
            b.SetAccessibilityValue(rootIdx, compId, GridRootKey, buf[..pos]);
        }
    }

    private static bool AppendAscii(Span<byte> dst, ref int pos, ReadOnlySpan<byte> literal)
    {
        if (pos + literal.Length > dst.Length)
        {
            return false;
        }

        literal.CopyTo(dst[pos..]);
        pos += literal.Length;
        return true;
    }

    private static bool AppendInt(Span<byte> dst, ref int pos, int value)
    {
        Span<byte> tmp = stackalloc byte[16];
        int cursor = tmp.Length;
        bool neg = value < 0;
        uint mag = neg ? unchecked((uint)(-(value + 1)) + 1u) : (uint)value;
        do
        {
            uint q = mag / 10u;
            tmp[--cursor] = (byte)('0' + (int)(mag - (q * 10u)));
            mag = q;
        }
        while (mag != 0u);

        if (neg)
        {
            tmp[--cursor] = (byte)'-';
        }

        int len = tmp.Length - cursor;
        if (pos + len > dst.Length)
        {
            return false;
        }

        tmp.Slice(cursor, len).CopyTo(dst[pos..]);
        pos += len;
        return true;
    }

    private static uint PackFragmentItemKey(DataGridRegion region, int row, int col)
    {
        uint h = RaviaKeys.Combine((uint)region + 1u, (uint)(row + 1));
        return RaviaKeys.Combine(h, (uint)(col + 1));
    }

    private static void NeutralizeHorizontalRowBordersIfNeeded(
        ref FrameBuilder b,
        uint rowIdx,
        in StyleOverride rowPart,
        float uniformRowBorder)
    {
        NodeLayoutPatchMask existingMask = rowPart.HasLayoutPatch ? rowPart.LayoutPatch.Mask : NodeLayoutPatchMask.None;
        bool hasExplicitHoriz = (existingMask & (NodeLayoutPatchMask.BorderLeft | NodeLayoutPatchMask.BorderRight)) != 0;
        if (!hasExplicitHoriz && uniformRowBorder <= 0f)
        {
            return;
        }

        var patch = new NodeLayoutPatch
        {
            Mask = NodeLayoutPatchMask.BorderLeft | NodeLayoutPatchMask.BorderRight,
            BorderLeftPx16 = 0,
            BorderRightPx16 = 0,
        };

        if (uniformRowBorder > 0f)
        {
            ushort uniformPx16 = NodeLayoutExt.EncodePx16(uniformRowBorder);
            if ((existingMask & NodeLayoutPatchMask.BorderTop) == 0)
            {
                patch.Mask |= NodeLayoutPatchMask.BorderTop;
                patch.BorderTopPx16 = uniformPx16;
            }

            if ((existingMask & NodeLayoutPatchMask.BorderBottom) == 0)
            {
                patch.Mask |= NodeLayoutPatchMask.BorderBottom;
                patch.BorderBottomPx16 = uniformPx16;
            }
        }

        b.ApplyNodeLayoutPatch(rowIdx, in patch);
    }

    /// <summary>
    /// First-frame (unsettled) body height: a fixed <c>px</c> root height from the resolved root style
    /// (stylesheet or local <see cref="Style"/>, e.g. <c>h-[300px]</c>) bounds the realized rows to what
    /// can actually show; otherwise the viewport height minus the header.
    /// </summary>
    private static float UnsettledBodyHeight(float viewportHeight, float headerHeight, in Style rootStyle)
    {
        float fallback = MathF.Max(0f, viewportHeight - headerHeight);
        return rootStyle.Height.Unit == DimensionUnit.Pixels && float.IsFinite(rootStyle.Height.Value)
            ? MathF.Min(fallback, MathF.Max(0f, rootStyle.Height.Value - headerHeight - 2f))
            : fallback;
    }
}
