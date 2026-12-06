using System.Buffers.Text;

namespace Ravia.Controls;

public sealed partial class DataGrid
{
    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        int rowCount = SafeRowCount;
        int colCount = SafeColumnCount;
        float rowHeight = SafeRowHeight;
        float headerHeight = SafeHeaderHeight;
        float rowHeaderW = SafeRowHeaderWidth;
        float defaultColW = SafeDefaultColumnWidth;
        int overscanRows = Math.Clamp(OverscanRows, 0, 8);
        int overscanCols = Math.Clamp(OverscanColumns, 0, 4);

        EnsureColumnPrefixSums(colCount, defaultColW, ColumnWidths);

        if (TryGetSettledLayoutBox(out LayoutBox settledBody, BodyScrollKey) &&
            settledBody.Width > 0.5f &&
            settledBody.Height > 0.5f)
        {
            _settledBodyBox = settledBody;
        }

        float scrollX = 0f;
        float scrollY = 0f;
        float bodyVpW = _settledBodyBox.Width > 0f ? _settledBodyBox.Width : MathF.Max(0f, b.ViewportWidth - rowHeaderW);
        float bodyVpH = _settledBodyBox.Height > 0f ? _settledBodyBox.Height : MathF.Max(0f, b.ViewportHeight - headerHeight);
        if (b.TryGetScrollMetrics(selfId, BodyScrollKey, out float ox, out float oy, out float vw, out float vh, out _, out _))
        {
            scrollX = ox;
            scrollY = oy;
            if (vw > 0.5f) bodyVpW = vw;
            if (vh > 0.5f) bodyVpH = vh;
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
                rowHeight,
                clampToBounds: true,
                out int autoRow,
                out int autoCol))
        {
            var nextActive = new DataGridCell(autoRow, autoCol);
            if (!_selection.IsEmpty && _selection.Active != nextActive)
            {
                _selection = new DataGridCellRange(_selection.Anchor, nextActive);
                SelectionChanged.Invoke(_selection);
            }
        }

        ComputeVisibleRowRange(scrollY, bodyVpH, rowCount, rowHeight, overscanRows, out int firstRow, out int lastRow);
        ComputeVisibleColumnRange(scrollX, bodyVpW, colCount, overscanCols, out int firstCol, out int lastCol);

        bool isFocused = b.IsFocused(selfId.Value, GridRootKey);
        bool showFocusRing = b.ShouldShowFocusRing(selfId.Value, GridRootKey);

        Style rootStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            FlexGrow = 1f,
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(0f),
            Overflow = OverflowMode.Clip,
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            BorderWidth = showFocusRing ? 1.5f : 1f,
            BorderColor = ColorToken.FromTheme(showFocusRing ? ThemeColorId.FocusRing : ThemeColorId.BorderSubtle),
            BorderRadius = Corners.All(6f),
        };
        Style?.ApplyTo(ref rootStyle);

        // Outer GridRootKey: Focusable | KeyInput + ShortcutScope (NO RoleScrollArea, NO Clickable).
        uint rootIdx = b.BeginShortcutScope(
            in rootStyle,
            handler: this,
            active: isFocused,
            componentId: selfId.Value,
            stableKey: GridRootKey,
            interaction: InteractionFlags.Focusable | InteractionFlags.KeyInput,
            eventSlotId: RootSlotId);

        b.SetAccessibilityRole(rootIdx, selfId.Value, GridRootKey, AccessibilityRole.Group);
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
            _ = b.OpenBox(in headerRowStyle);

            if (rowHeaderW > 0f)
            {
                RenderCorner(ref b, selfId, rowHeaderW, headerHeight);
            }

            RenderStickyColumnHeaders(ref b, selfId, firstCol, lastCol, scrollX, headerHeight);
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
            RenderStickyRowHeaders(ref b, selfId, firstRow, lastRow, scrollY, rowHeaderW, rowHeight);
        }

        RenderScrollableBody(ref b, selfId, rowCount, colCount, firstRow, lastRow, firstCol, lastCol, rowHeight);

        b.CloseBox();
        b.EndShortcutScope();
    }

    private void RenderCorner(scoped ref FrameBuilder b, ComponentId selfId, float width, float height)
    {
        Style cornerStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(width),
            Height = Dimension.Px(height),
            FlexShrink = 0f,
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            Overflow = OverflowMode.Clip,
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            BorderWidth = ShowGridLines ? 1f : 0f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        };
        _ = b.OpenBox(
            in cornerStyle,
            selfId.Value,
            CornerKey,
            InteractionFlags.Clickable,
            CornerSlotId);

        if (CornerTemplate.HasValue)
        {
            var ctx = new DataGridHeaderContext(-1, -1, DataGridRegion.Corner, IsHighlighted: !_selection.IsEmpty);
            CornerTemplate.Invoke(ref b, in ctx, PackFragmentItemKey(DataGridRegion.Corner, 0, 0));
        }

        b.CloseBox();
    }

    private void RenderStickyColumnHeaders(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        int firstCol,
        int lastCol,
        float scrollX,
        float headerHeight)
    {
        Style stripStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            MinWidth = Dimension.Px(0f),
            Height = Dimension.Px(headerHeight),
            Position = PositionMode.Relative,
            Overflow = OverflowMode.Scroll,
            OverflowY = OverflowAxis.Clip,
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
        };
        _ = b.OpenBox(
            in stripStyle,
            selfId.Value,
            ColHeaderBarKey,
            InteractionFlags.Clickable,
            ColHeaderSlotId);

        RenderFragment<DataGridHeaderContext> colTpl = ColumnHeaderTemplate;
        for (int c = firstCol; c <= lastCol; c++)
        {
            bool highlighted = _selection.IntersectsColumn(c);
            float colX = GetColumnLeft(c) - scrollX;
            float colW = GetColumnWidth(c);

            Style cellStyle = global::Ravia.Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(0f, float.NaN, float.NaN, colX),
                Width = Dimension.Px(colW),
                Height = Dimension.Px(headerHeight),
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                Overflow = OverflowMode.Clip,
                Background = ColorToken.FromTheme(highlighted ? ThemeColorId.AccentMuted : ThemeColorId.SurfaceElevated),
                BorderWidth = ShowGridLines ? 1f : 0f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            };
            _ = b.OpenBox(in cellStyle);

            if (colTpl.HasValue)
            {
                var ctx = new DataGridHeaderContext(-1, c, DataGridRegion.ColumnHeader, highlighted);
                colTpl.Invoke(ref b, in ctx, PackFragmentItemKey(DataGridRegion.ColumnHeader, 0, c));
            }

            b.CloseBox();
        }

        b.CloseBox();
    }

    private void RenderStickyRowHeaders(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        int firstRow,
        int lastRow,
        float scrollY,
        float rowHeaderW,
        float rowHeight)
    {
        Style gutterStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(rowHeaderW),
            FlexShrink = 0f,
            Height = Dimension.Percent(100f),
            Position = PositionMode.Relative,
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Scroll,
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
        };
        _ = b.OpenBox(
            in gutterStyle,
            selfId.Value,
            RowHeaderBarKey,
            InteractionFlags.Clickable,
            RowHeaderSlotId);

        RenderFragment<DataGridHeaderContext> rowTpl = RowHeaderTemplate;
        for (int r = firstRow; r <= lastRow; r++)
        {
            bool highlighted = _selection.IntersectsRow(r);
            float rowY = (r * rowHeight) - scrollY;

            Style cellStyle = global::Ravia.Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(rowY, float.NaN, float.NaN, 0f),
                Width = Dimension.Px(rowHeaderW),
                Height = Dimension.Px(rowHeight),
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                Overflow = OverflowMode.Clip,
                Background = ColorToken.FromTheme(highlighted ? ThemeColorId.AccentMuted : ThemeColorId.SurfaceElevated),
                BorderWidth = ShowGridLines ? 1f : 0f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            };
            _ = b.OpenBox(in cellStyle);

            if (rowTpl.HasValue)
            {
                var ctx = new DataGridHeaderContext(r, -1, DataGridRegion.RowHeader, highlighted);
                rowTpl.Invoke(ref b, in ctx, PackFragmentItemKey(DataGridRegion.RowHeader, r, 0));
            }

            b.CloseBox();
        }

        b.CloseBox();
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
        float rowHeight)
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
        float contentH = rowCount * rowHeight;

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
        b.RegisterGestureTarget(selfId.Value, BodySurfaceKey, surfaceIdx, BodySlotId, GestureCapabilities.DoubleTap);

        RenderFragment<DataGridCellContext> cellTpl = CellTemplate;
        for (int r = firstRow; r <= lastRow; r++)
        {
            float rowTop = r * rowHeight;
            for (int c = firstCol; c <= lastCol; c++)
            {
                bool isSelected = _selection.Contains(r, c);
                bool isActive = !_selection.IsEmpty && _selection.Active.RowIndex == r && _selection.Active.ColumnIndex == c;
                float colLeft = GetColumnLeft(c);
                float colW = GetColumnWidth(c);

                ThemeColorId bg = isSelected
                    ? ThemeColorId.Selection
                    : ThemeColorId.Surface;

                Style cellStyle = global::Ravia.Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(rowTop, float.NaN, float.NaN, colLeft),
                    Width = Dimension.Px(colW),
                    Height = Dimension.Px(rowHeight),
                    Direction = FlexDirection.Row,
                    AlignItems = AlignItems.Center,
                    Overflow = OverflowMode.Clip,
                    Background = ColorToken.FromTheme(bg),
                    BorderWidth = ShowGridLines ? 1f : 0f,
                    BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                };
                _ = b.OpenBox(in cellStyle);

                if (cellTpl.HasValue)
                {
                    var ctx = new DataGridCellContext(r, c, isSelected, isActive);
                    cellTpl.Invoke(ref b, in ctx, PackFragmentItemKey(DataGridRegion.Body, r, c));
                }

                b.CloseBox();
            }
        }

        // Contiguous rectangular selection border + active cell cursor outline (at most +2 nodes total).
        if (!_selection.IsEmpty && rowCount > 0 && colCount > 0)
        {
            float selLeft = GetColumnLeft(_selection.MinColumn);
            float selRight = GetColumnLeft(_selection.MaxColumn) + GetColumnWidth(_selection.MaxColumn);
            float selTop = _selection.MinRow * rowHeight;
            float selBottom = (_selection.MaxRow + 1) * rowHeight;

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

            if (_selection.RowSpan > 1 || _selection.ColumnSpan > 1)
            {
                float actLeft = GetColumnLeft(_selection.Active.ColumnIndex);
                float actW = GetColumnWidth(_selection.Active.ColumnIndex);
                float actTop = _selection.Active.RowIndex * rowHeight;

                Style activeOutlineStyle = global::Ravia.Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(actTop, float.NaN, float.NaN, actLeft),
                    Width = Dimension.Px(actW),
                    Height = Dimension.Px(rowHeight),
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

        Span<byte> buf = stackalloc byte[64];
        int pos = 0;
        if (_selection.RowSpan == 1 && _selection.ColumnSpan == 1)
        {
            if (AppendAscii(buf, ref pos, "Row "u8) &&
                AppendInt(buf, ref pos, _selection.Active.RowIndex + 1) &&
                AppendAscii(buf, ref pos, ", Col "u8) &&
                AppendInt(buf, ref pos, _selection.Active.ColumnIndex + 1))
            {
                b.SetAccessibilityValue(rootIdx, compId, GridRootKey, buf[..pos]);
            }
        }
        else if (AppendAscii(buf, ref pos, "R"u8) &&
            AppendInt(buf, ref pos, _selection.MinRow + 1) &&
            AppendAscii(buf, ref pos, ":C"u8) &&
            AppendInt(buf, ref pos, _selection.MinColumn + 1) &&
            AppendAscii(buf, ref pos, "-R"u8) &&
            AppendInt(buf, ref pos, _selection.MaxRow + 1) &&
            AppendAscii(buf, ref pos, ":C"u8) &&
            AppendInt(buf, ref pos, _selection.MaxColumn + 1))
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
        if (!Utf8Formatter.TryFormat(value, dst[pos..], out int written))
        {
            return false;
        }

        pos += written;
        return true;
    }

    private static uint PackFragmentItemKey(DataGridRegion region, int row, int col)
    {
        uint h = RaviaKeys.Combine((uint)region + 1u, (uint)(row + 1));
        return RaviaKeys.Combine(h, (uint)(col + 1));
    }
}
