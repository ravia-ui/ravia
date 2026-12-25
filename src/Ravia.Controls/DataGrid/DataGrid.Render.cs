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
        Style rootStyle = ControlRootStyleHelper.ResolveRoot(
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
            out StyleOverride resolvedRoot);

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
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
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
                RenderCorner(ref b, selfId, rowHeaderW, headerHeight);
            }

            RenderStickyColumnHeaders(ref b, selfId, firstCol, lastCol, scrollX, headerHeight, colOffset);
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
            RenderStickyRowHeaders(ref b, selfId, firstRow, lastRow, scrollY, rowHeaderW, rowOffset);
        }

        RenderScrollableBody(ref b, selfId, rowCount, colCount, firstRow, lastRow, firstCol, lastCol, rowOffset, colOffset);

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
        int colOffset)
    {
        Style scrollStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(0f),
            Height = Dimension.Percent(100f),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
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
                Style rowStyle = global::Ravia.Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(rowTop, float.NaN, float.NaN, rowLeft),
                    Width = Dimension.Px(rowW),
                    Height = measure ? Dimension.Auto : Dimension.Px(cached > 0f ? cached : rowH),
                    MinHeight = Dimension.Px(estimate),
                    Direction = FlexDirection.Row,
                    AlignItems = AlignItems.Stretch,
                };
                rowIdx = b.OpenBox(in rowStyle, selfId.Value, rowKey);
                if (measure)
                {
                    b.RegisterLayoutSettleWaiter(selfId, rowIdx, rowW, estimate, RaviaKeys.Combine(RowMeasureSalt, (uint)dataRow));
                }
            }
            else
            {
                Style rowStyle = global::Ravia.Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(rowTop, float.NaN, float.NaN, rowLeft),
                    Width = Dimension.Px(rowW),
                    Height = Dimension.Px(rowH),
                    Direction = FlexDirection.Row,
                    AlignItems = AlignItems.Stretch,
                };
                rowIdx = b.OpenBox(in rowStyle, selfId.Value, rowKey);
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
                Style cellStyle = global::Ravia.Style.Default with
                {
                    Width = Dimension.Px(colW),
                    FlexShrink = 0f,
                    Direction = FlexDirection.Row,
                    AlignItems = AlignItems.Center,
                    Overflow = OverflowMode.Clip,
                    Background = ColorToken.FromTheme(isSelected ? ThemeColorId.Selection : ThemeColorId.Surface),
                    BorderWidth = ShowGridLines ? 1f : 0f,
                    BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                };
                if (!measured)
                {
                    cellStyle.Height = Dimension.Px(rowH);
                }

                uint cellKey = RaviaKeys.Combine(
                    BodyCellSalt,
                    (uint)((r - firstRow) * maxRealizedCols + (c - firstCol) + 1));
                uint cellIdx = b.OpenBox(in cellStyle, selfId.Value, cellKey);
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
