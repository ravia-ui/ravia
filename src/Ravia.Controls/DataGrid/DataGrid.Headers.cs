namespace Ravia.Controls;

/// <summary>
/// Sticky header rendering: corner, column headers (display order, sort indicator + header-node a11y sort value,
/// resize cursor, reorder ghost + insertion bar, auto-fit probes) and the row-header gutter.
/// </summary>
public sealed partial class DataGrid
{
    private const uint HeaderCellSalt = 0x4447_4843u; // 'DGHC'
    private const uint RowHeaderCellSalt = 0x4447_5243u; // 'DGRC'
    private const uint ReorderGhostKey = 0x4447_4748u; // 'DGGH'
    private const float SortIndicatorWidthPt = 22f;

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
        uint cornerIdx = b.OpenBox(
            in cornerStyle,
            selfId.Value,
            CornerKey,
            InteractionFlags.Clickable,
            CornerSlotId);
        b.SetAccessibilityRole(cornerIdx, selfId.Value, CornerKey, AccessibilityRole.TableCell);
        b.SetAccessibilityTableInfo(
            cornerIdx,
            selfId.Value,
            CornerKey,
            new AccessibilityTableCellInfo(RowIndex: 0, ColumnIndex: 0, IsHeader: true));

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
        float headerHeight,
        int colOffset)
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
        InteractionFlags stripFlags = HeaderIsInteractive
            ? InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.PointerMove | InteractionFlags.PointerCapture
            : InteractionFlags.Clickable;
        uint stripIdx = b.OpenBox(
            in stripStyle,
            selfId.Value,
            ColHeaderBarKey,
            stripFlags,
            ColHeaderSlotId);
        b.SetAccessibilityRole(stripIdx, selfId.Value, ColHeaderBarKey, AccessibilityRole.Group);
        if (CanResizeColumns)
        {
            b.RegisterGestureTarget(selfId.Value, ColHeaderBarKey, stripIdx, ColHeaderSlotId, GestureCapabilities.DoubleTap);
        }

        if (_reorderActive)
        {
            _ = b.TryAttachCursorStyle(stripIdx, CursorStyle.Grabbing);
        }
        else if (_resizing || _hoverResizeDisplayCol >= 0)
        {
            _ = b.TryAttachCursorStyle(stripIdx, CursorStyle.ResizeEw);
        }

        bool hasSelection = !_selection.IsEmpty;
        int selMinC = 0;
        int selMaxC = -1;
        if (hasSelection)
        {
            GetDisplaySelectionRect(out _, out _, out selMinC, out selMaxC);
        }

        RenderFragment<DataGridHeaderContext> colTpl = ColumnHeaderTemplate;
        Span<byte> value = stackalloc byte[48];
        bool sorting = SortMode != DataGridSortMode.None;
        int sortCount = _sortState?.Count ?? 0;
        for (int c = firstCol; c <= lastCol; c++)
        {
            int dataCol = DataColAt(c);
            bool highlighted = hasSelection && c >= selMinC && c <= selMaxC;
            float colX = GetColumnLeft(c) - scrollX;
            float colW = GetColumnWidth(c);
            DataGridSortDirection dir = GetSortInfo(dataCol, out int priority);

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
                Padding = dir != DataGridSortDirection.None ? new Edges(0f, SortIndicatorWidthPt, 0f, 0f) : default,
            };
            uint headerKey = RaviaKeys.Combine(HeaderCellSalt, (uint)(c - firstCol + 1));
            uint cellIdx = b.OpenBox(in cellStyle, selfId.Value, headerKey);
            b.SetAccessibilityRole(cellIdx, selfId.Value, headerKey, AccessibilityRole.TableCell);
            b.SetAccessibilityTableInfo(
                cellIdx,
                selfId.Value,
                headerKey,
                new AccessibilityTableCellInfo(
                    RowIndex: 0,
                    ColumnIndex: c + colOffset,
                    IsHeader: true));
            b.SetAccessibilityState(
                cellIdx,
                selfId.Value,
                headerKey,
                highlighted ? AccessibilityStates.Selected : AccessibilityStates.None);
            if (sorting)
            {
                int len = FormatSortValue(value, dir, priority);
                b.SetAccessibilityValue(cellIdx, selfId.Value, headerKey, value[..len]);
            }
            else
            {
                b.SetAccessibilityValue(cellIdx, selfId.Value, headerKey, ReadOnlySpan<byte>.Empty);
            }

            if (colTpl.HasValue)
            {
                var ctx = new DataGridHeaderContext(-1, dataCol, DataGridRegion.ColumnHeader, highlighted)
                {
                    DisplayIndex = c,
                    SortDirection = dir,
                    SortPriority = priority,
                };
                if (IsProbing(c))
                {
                    RenderProbe(ref b, selfId, 1u, in ctx, colTpl, PackFragmentItemKey(DataGridRegion.ColumnHeader, 0, dataCol));
                }
                else
                {
                    colTpl.Invoke(ref b, in ctx, PackFragmentItemKey(DataGridRegion.ColumnHeader, 0, dataCol));
                }
            }

            if (dir != DataGridSortDirection.None)
            {
                RenderSortIndicator(ref b, dir, sortCount > 1 ? priority : 0);
            }

            b.CloseBox();
        }

        if (_reorderActive && _reorderFromDisplay >= 0 && _reorderFromDisplay < _cachedColCount)
        {
            RenderReorderFeedback(ref b, selfId, scrollX, headerHeight, colTpl);
        }

        b.CloseBox();
    }

    private void RenderProbe<TContext>(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        uint probeIndex,
        in TContext ctx,
        RenderFragment<TContext> template,
        uint itemKey)
    {
        // Wide absolute host (never affects the cell's layout) holding a FlexShrink=0 auto-width probe.
        Style hostStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(0f, float.NaN, 0f, 0f),
            Width = Dimension.Px(SafeMaxColumnWidth),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
        };
        _ = b.OpenBox(in hostStyle);
        Style probeStyle = global::Ravia.Style.Default with
        {
            FlexShrink = 0f,
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
        };
        uint probeKey = RaviaKeys.Combine(ProbeSalt, probeIndex);
        uint probeIdx = b.OpenBox(in probeStyle);
        b.RegisterLayoutSettleWaiter(selfId, probeIdx, -1f, -1f, probeKey);
        template.Invoke(ref b, in ctx, itemKey);
        b.CloseBox();
        b.CloseBox();
    }

    private static void RenderSortIndicator(scoped ref FrameBuilder b, DataGridSortDirection dir, int priority)
    {
        Style boxStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(0f, 4f, 0f, float.NaN),
            Width = Dimension.Px(SortIndicatorWidthPt - 4f),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
        };
        _ = b.OpenBox(in boxStyle);
        Style iconStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(12f),
            Height = Dimension.Px(12f),
            FlexShrink = 0f,
            TextColor = ColorToken.FromTheme(ThemeColorId.Accent),
        };
        _ = b.Icon(in iconStyle, dir == DataGridSortDirection.Ascending ? RaviaIcon.ArrowUp : RaviaIcon.ArrowDown);
        if (priority is > 0 and < 10)
        {
            Style digitStyle = global::Ravia.Style.Default with
            {
                FontSize = 9f,
                LineHeight = 12f,
                Flags = StyleFlags.TextNoWrap,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            };
            Span<byte> digit = [(byte)('0' + priority)];
            _ = b.Text(in digitStyle, digit);
        }

        b.CloseBox();
    }

    private void RenderReorderFeedback(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        float scrollX,
        float headerHeight,
        RenderFragment<DataGridHeaderContext> colTpl)
    {
        int from = _reorderFromDisplay;
        int dataCol = DataColAt(from);
        float colW = GetColumnWidth(from);
        float originX = GetColumnLeft(from) - scrollX;
        float pointerContentX = _reorderPointerX - _settledBodyBox.X + scrollX;
        float ghostX = pointerContentX - _reorderGrabOffset - scrollX;

        // Insertion bar (2 pt Accent) at the target edge; moves only when the edge changes.
        int edge = ComputeReorderInsertEdge(scrollX);
        float barX = Math.Clamp(GetColumnLeft(edge) - scrollX - 1f, 0f, MathF.Max(0f, _settledBodyBox.Width - 2f));
        Style barStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(0f, float.NaN, float.NaN, barX),
            Width = Dimension.Px(2f),
            Height = Dimension.Px(headerHeight),
            Background = ColorToken.FromTheme(ThemeColorId.Accent),
        };
        _ = b.Box(in barStyle);

        // GPU ghost: laid out at the source column, translated by a VisualEffect (no relayout while dragging).
        Style ghostStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(0f, float.NaN, float.NaN, originX),
            Width = Dimension.Px(colW),
            Height = Dimension.Px(headerHeight),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            Overflow = OverflowMode.Clip,
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            BorderWidth = 1.5f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.Accent),
            BorderRadius = Corners.All(4f),
        };
        b.AttachVisualEffect(ref ghostStyle, new VisualEffect(ghostX - originX, 0f, 1f, 1f, 0.85f));
        _ = b.OpenBox(in ghostStyle, selfId.Value, ReorderGhostKey);
        if (colTpl.HasValue)
        {
            var ctx = new DataGridHeaderContext(-1, dataCol, DataGridRegion.ColumnHeader, IsHighlighted: true) { DisplayIndex = from };
            colTpl.Invoke(ref b, in ctx, RaviaKeys.Combine(ReorderGhostKey, (uint)(dataCol + 1)));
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
        int rowOffset)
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
        uint gutterIdx = b.OpenBox(
            in gutterStyle,
            selfId.Value,
            RowHeaderBarKey,
            InteractionFlags.Clickable,
            RowHeaderSlotId);
        b.SetAccessibilityRole(gutterIdx, selfId.Value, RowHeaderBarKey, AccessibilityRole.Group);

        bool hasSelection = !_selection.IsEmpty;
        int selMinR = 0;
        int selMaxR = -1;
        if (hasSelection)
        {
            GetDisplaySelectionRect(out selMinR, out selMaxR, out _, out _);
        }

        RenderFragment<DataGridHeaderContext> rowTpl = RowHeaderTemplate;
        for (int r = firstRow; r <= lastRow; r++)
        {
            int dataRow = DataRowAt(r);
            bool highlighted = hasSelection && r >= selMinR && r <= selMaxR;
            float rowY = RowTop(r) - scrollY;

            Style cellStyle = global::Ravia.Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(rowY, float.NaN, float.NaN, 0f),
                Width = Dimension.Px(rowHeaderW),
                Height = Dimension.Px(RowHeightAt(r)),
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                Overflow = OverflowMode.Clip,
                Background = ColorToken.FromTheme(highlighted ? ThemeColorId.AccentMuted : ThemeColorId.SurfaceElevated),
                BorderWidth = ShowGridLines ? 1f : 0f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            };
            uint rowHeaderKey = RaviaKeys.Combine(RowHeaderCellSalt, (uint)(r - firstRow + 1));
            uint cellIdx = b.OpenBox(in cellStyle, selfId.Value, rowHeaderKey);
            b.SetAccessibilityRole(cellIdx, selfId.Value, rowHeaderKey, AccessibilityRole.TableCell);
            b.SetAccessibilityTableInfo(
                cellIdx,
                selfId.Value,
                rowHeaderKey,
                new AccessibilityTableCellInfo(
                    RowIndex: r + rowOffset,
                    ColumnIndex: 0,
                    IsHeader: true));
            b.SetAccessibilityState(
                cellIdx,
                selfId.Value,
                rowHeaderKey,
                highlighted ? AccessibilityStates.Selected : AccessibilityStates.None);

            if (rowTpl.HasValue)
            {
                var ctx = new DataGridHeaderContext(dataRow, -1, DataGridRegion.RowHeader, highlighted) { DisplayIndex = r };
                rowTpl.Invoke(ref b, in ctx, PackFragmentItemKey(DataGridRegion.RowHeader, dataRow, 0));
            }

            b.CloseBox();
        }

        b.CloseBox();
    }
}
