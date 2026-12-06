namespace Ravia.Controls;

public sealed partial class DataGrid
{
    private const float DragSlopPx = 6f;

    /// <inheritdoc />
    public bool HasMatchingShortcut(
        KeyCode key,
        KeyModifiers modifiers,
        bool isRepeat,
        bool isTextInputFocused,
        KeyModifiers primaryModifier)
    {
        if (isRepeat || isTextInputFocused)
        {
            return false;
        }

        if (modifiers == primaryModifier)
        {
            if (key == KeyCode.A)
            {
                return SelectionMode == DataGridSelectionMode.CellRange &&
                    SafeRowCount > 0 &&
                    SafeColumnCount > 0;
            }

            if (key == KeyCode.C)
            {
                return !_selection.IsEmpty && CellTextProvider is not null;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public bool TryHandleShortcut(
        KeyCode key,
        KeyModifiers modifiers,
        bool isRepeat,
        bool isTextInputFocused,
        KeyModifiers primaryModifier)
    {
        if (!HasMatchingShortcut(key, modifiers, isRepeat, isTextInputFocused, primaryModifier))
        {
            return false;
        }

        if (key == KeyCode.A)
        {
            SelectAll();
            return true;
        }

        if (key == KeyCode.C)
        {
            string tsv = FormatSelectionAsTsv();
            Bridge.Clipboard.SetText(tsv);
            OnCopy.Invoke(_selection);
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        switch (slotId)
        {
            case RootSlotId:
                HandleRootEvent(in e);
                break;
            case BodySlotId:
                HandleBodyEvent(in e);
                break;
            case CornerSlotId:
                HandleCornerEvent(in e);
                break;
            case ColHeaderSlotId:
                HandleColumnHeaderEvent(in e);
                break;
            case RowHeaderSlotId:
                HandleRowHeaderEvent(in e);
                break;
        }
    }

    private void HandleRootEvent(in UiEvent e)
    {
        if (e.Kind == UiEventKind.Blur)
        {
            StopDragAutoScroll();
            return;
        }

        if (e.Kind == UiEventKind.KeyDown)
        {
            HandleGridKeyDown((KeyCode)e.KeyCode, (KeyModifiers)e.Modifiers);
        }
    }

    private void HandleBodyEvent(in UiEvent e)
    {
        int rowCount = SafeRowCount;
        int colCount = SafeColumnCount;
        float rowHeight = SafeRowHeight;
        KeyModifiers modifiers = (KeyModifiers)e.Modifiers;

        switch (e.Kind)
        {
            case UiEventKind.PointerDown:
                {
                    if (rowCount == 0 || colCount == 0)
                    {
                        return;
                    }

                    EnsureColumnPrefixSums(colCount, SafeDefaultColumnWidth, ColumnWidths);
                    LayoutBox bodyBox = GetLiveBodyBox();
                    GetLiveBodyScroll(out float scrollX, out float scrollY);
                    if (!TryHitTestBodyCell(
                        e.PointerX,
                        e.PointerY,
                        in bodyBox,
                        scrollX,
                        scrollY,
                        rowCount,
                        colCount,
                        rowHeight,
                        clampToBounds: false,
                        out int row,
                        out int col))
                    {
                        return;
                    }

                    _dragStartPointerX = e.PointerX;
                    _dragStartPointerY = e.PointerY;
                    _lastDragPointerX = e.PointerX;
                    _lastDragPointerY = e.PointerY;
                    _didDragMove = false;

                    bool shift = (modifiers & KeyModifiers.Shift) != 0;
                    if (SelectionMode == DataGridSelectionMode.CellRange && shift && !_selection.IsEmpty)
                    {
                        ApplySelection(new DataGridCellRange(_selection.Anchor, new DataGridCell(row, col)));
                    }
                    else if (SelectionMode != DataGridSelectionMode.None)
                    {
                        ApplySelection(DataGridCellRange.Single(row, col));
                    }

                    if (_viewport.InputModality == InputModality.Pointer &&
                        SelectionMode == DataGridSelectionMode.CellRange)
                    {
                        _isDragSelecting = true;
                    }

                    break;
                }

            case UiEventKind.PointerMove:
                {
                    if (!_isDragSelecting || rowCount == 0 || colCount == 0)
                    {
                        return;
                    }

                    _lastDragPointerX = e.PointerX;
                    _lastDragPointerY = e.PointerY;
                    float dx = e.PointerX - _dragStartPointerX;
                    float dy = e.PointerY - _dragStartPointerY;
                    if ((dx * dx) + (dy * dy) > DragSlopPx * DragSlopPx)
                    {
                        _didDragMove = true;
                    }

                    EnsureColumnPrefixSums(colCount, SafeDefaultColumnWidth, ColumnWidths);
                    LayoutBox bodyBox = GetLiveBodyBox();
                    GetLiveBodyScroll(out float scrollX, out float scrollY);
                    if (TryHitTestBodyCell(
                        e.PointerX,
                        e.PointerY,
                        in bodyBox,
                        scrollX,
                        scrollY,
                        rowCount,
                        colCount,
                        rowHeight,
                        clampToBounds: true,
                        out int row,
                        out int col) && !_selection.IsEmpty)
                    {
                        ApplySelection(new DataGridCellRange(_selection.Anchor, new DataGridCell(row, col)));
                    }

                    ComputeEdgeAutoScrollVelocity(e.PointerX, e.PointerY, in bodyBox, out float vx, out float vy);
                    SetScrollAutoVelocity(BodyScrollKey, vx, vy);
                    break;
                }

            case UiEventKind.PointerUp:
            case UiEventKind.PointerCancel:
                {
                    StopDragAutoScroll();
                    break;
                }

            case UiEventKind.Click:
                {
                    if (_didDragMove || rowCount == 0 || colCount == 0)
                    {
                        return;
                    }

                    EnsureColumnPrefixSums(colCount, SafeDefaultColumnWidth, ColumnWidths);
                    LayoutBox bodyBox = GetLiveBodyBox();
                    GetLiveBodyScroll(out float scrollX, out float scrollY);
                    if (TryHitTestBodyCell(
                        e.PointerX,
                        e.PointerY,
                        in bodyBox,
                        scrollX,
                        scrollY,
                        rowCount,
                        colCount,
                        rowHeight,
                        clampToBounds: false,
                        out int row,
                        out int col))
                    {
                        _lastTappedCell = new DataGridCell(row, col);
                        OnCellClick.Invoke(new DataGridCellEvent(row, col, modifiers));
                    }

                    break;
                }

            case UiEventKind.DoubleTap:
                {
                    if (_didDragMove || rowCount == 0 || colCount == 0)
                    {
                        return;
                    }

                    EnsureColumnPrefixSums(colCount, SafeDefaultColumnWidth, ColumnWidths);
                    LayoutBox bodyBox = GetLiveBodyBox();
                    GetLiveBodyScroll(out float scrollX, out float scrollY);
                    if (TryHitTestBodyCell(
                        e.PointerX,
                        e.PointerY,
                        in bodyBox,
                        scrollX,
                        scrollY,
                        rowCount,
                        colCount,
                        rowHeight,
                        clampToBounds: false,
                        out int row,
                        out int col))
                    {
                        var cell = new DataGridCell(row, col);
                        if (_lastTappedCell.IsValid && _lastTappedCell != cell)
                        {
                            _lastTappedCell = cell;
                            return;
                        }

                        _lastTappedCell = cell;
                        OnCellDoubleClick.Invoke(new DataGridCellEvent(row, col, modifiers));
                    }

                    break;
                }

            case UiEventKind.ContextMenu:
                {
                    StopDragAutoScroll();
                    if (rowCount == 0 || colCount == 0)
                    {
                        OnContextMenu.Invoke(new DataGridContextMenuEvent(
                            DataGridRegion.Body,
                            -1,
                            -1,
                            _selection,
                            e.PointerX,
                            e.PointerY));
                        return;
                    }

                    EnsureColumnPrefixSums(colCount, SafeDefaultColumnWidth, ColumnWidths);
                    LayoutBox bodyBox = GetLiveBodyBox();
                    GetLiveBodyScroll(out float scrollX, out float scrollY);
                    if (TryHitTestBodyCell(
                        e.PointerX,
                        e.PointerY,
                        in bodyBox,
                        scrollX,
                        scrollY,
                        rowCount,
                        colCount,
                        rowHeight,
                        clampToBounds: false,
                        out int row,
                        out int col))
                    {
                        if (SelectionMode != DataGridSelectionMode.None && !_selection.Contains(row, col))
                        {
                            ApplySelection(DataGridCellRange.Single(row, col));
                        }

                        OnContextMenu.Invoke(new DataGridContextMenuEvent(
                            DataGridRegion.Body,
                            row,
                            col,
                            _selection,
                            e.PointerX,
                            e.PointerY));
                    }

                    break;
                }
        }
    }

    private void HandleCornerEvent(in UiEvent e)
    {
        if (e.Kind == UiEventKind.Click)
        {
            SelectAll();
        }
        else if (e.Kind == UiEventKind.ContextMenu)
        {
            OnContextMenu.Invoke(new DataGridContextMenuEvent(
                DataGridRegion.Corner,
                -1,
                -1,
                _selection,
                e.PointerX,
                e.PointerY));
        }
    }

    private void HandleColumnHeaderEvent(in UiEvent e)
    {
        int rowCount = SafeRowCount;
        int colCount = SafeColumnCount;
        EnsureColumnPrefixSums(colCount, SafeDefaultColumnWidth, ColumnWidths);
        LayoutBox bodyBox = GetLiveBodyBox();
        GetLiveBodyScroll(out float scrollX, out _);

        if (!TryHitTestColumnHeader(e.PointerX, in bodyBox, scrollX, colCount, out int col))
        {
            return;
        }

        if (e.Kind == UiEventKind.Click)
        {
            if (SelectionMode == DataGridSelectionMode.CellRange && rowCount > 0)
            {
                bool shift = ((KeyModifiers)e.Modifiers & KeyModifiers.Shift) != 0;
                int anchorCol = shift && !_selection.IsEmpty ? _selection.Anchor.ColumnIndex : col;
                ApplySelection(new DataGridCellRange(
                    new DataGridCell(0, anchorCol),
                    new DataGridCell(rowCount - 1, col)));
            }
        }
        else if (e.Kind == UiEventKind.ContextMenu)
        {
            OnContextMenu.Invoke(new DataGridContextMenuEvent(
                DataGridRegion.ColumnHeader,
                -1,
                col,
                _selection,
                e.PointerX,
                e.PointerY));
        }
    }

    private void HandleRowHeaderEvent(in UiEvent e)
    {
        int rowCount = SafeRowCount;
        int colCount = SafeColumnCount;
        LayoutBox bodyBox = GetLiveBodyBox();
        GetLiveBodyScroll(out _, out float scrollY);

        if (!TryHitTestRowHeader(e.PointerY, in bodyBox, scrollY, rowCount, SafeRowHeight, out int row))
        {
            return;
        }

        if (e.Kind == UiEventKind.Click)
        {
            if (SelectionMode == DataGridSelectionMode.CellRange && colCount > 0)
            {
                bool shift = ((KeyModifiers)e.Modifiers & KeyModifiers.Shift) != 0;
                int anchorRow = shift && !_selection.IsEmpty ? _selection.Anchor.RowIndex : row;
                ApplySelection(new DataGridCellRange(
                    new DataGridCell(anchorRow, 0),
                    new DataGridCell(row, colCount - 1)));
            }
        }
        else if (e.Kind == UiEventKind.ContextMenu)
        {
            OnContextMenu.Invoke(new DataGridContextMenuEvent(
                DataGridRegion.RowHeader,
                row,
                -1,
                _selection,
                e.PointerX,
                e.PointerY));
        }
    }

    private void HandleGridKeyDown(KeyCode key, KeyModifiers modifiers)
    {
        int rowCount = SafeRowCount;
        int colCount = SafeColumnCount;
        if (rowCount == 0 || colCount == 0 || SelectionMode == DataGridSelectionMode.None)
        {
            return;
        }

        if (key is KeyCode.Enter or KeyCode.Space)
        {
            if (!_selection.IsEmpty)
            {
                OnCellClick.Invoke(new DataGridCellEvent(_selection.Active.RowIndex, _selection.Active.ColumnIndex, modifiers));
            }

            return;
        }

        bool shift = (modifiers & KeyModifiers.Shift) != 0;
        bool primary = (modifiers & (KeyModifiers.Meta | KeyModifiers.Control)) != 0;

        int curRow = _selection.IsEmpty ? 0 : _selection.Active.RowIndex;
        int curCol = _selection.IsEmpty ? 0 : _selection.Active.ColumnIndex;
        int nextRow = curRow;
        int nextCol = curCol;

        float rowHeight = SafeRowHeight;
        int pageRows = Math.Max(1, (int)MathF.Floor((_lastRenderedBodyVpH > 0f ? _lastRenderedBodyVpH : 360f) / rowHeight) - 1);

        switch (key)
        {
            case KeyCode.Up:
                nextRow = Math.Max(0, curRow - 1);
                break;
            case KeyCode.Down:
                nextRow = Math.Min(rowCount - 1, curRow + 1);
                break;
            case KeyCode.Left:
                nextCol = Math.Max(0, curCol - 1);
                break;
            case KeyCode.Right:
                nextCol = Math.Min(colCount - 1, curCol + 1);
                break;
            case KeyCode.Home:
                nextCol = 0;
                if (primary) nextRow = 0;
                break;
            case KeyCode.End:
                nextCol = colCount - 1;
                if (primary) nextRow = rowCount - 1;
                break;
            case KeyCode.PageUp:
                nextRow = Math.Max(0, curRow - pageRows);
                break;
            case KeyCode.PageDown:
                nextRow = Math.Min(rowCount - 1, curRow + pageRows);
                break;
            default:
                return;
        }

        var nextActive = new DataGridCell(nextRow, nextCol);
        DataGridCell nextAnchor = shift && SelectionMode == DataGridSelectionMode.CellRange && !_selection.IsEmpty
            ? _selection.Anchor
            : nextActive;

        ApplySelection(new DataGridCellRange(nextAnchor, nextActive));
        ScrollCellIntoView(nextRow, nextCol);
    }

    private LayoutBox GetLiveBodyBox()
    {
        if (TryGetSettledLayoutBox(out LayoutBox liveBox, BodyScrollKey) &&
            liveBox.Width > 0.5f &&
            liveBox.Height > 0.5f)
        {
            _settledBodyBox = liveBox;
            return liveBox;
        }

        return _settledBodyBox;
    }

    private void GetLiveBodyScroll(out float scrollX, out float scrollY)
    {
        if (TryGetScrollMetrics(BodyScrollKey, out float ox, out float oy, out _, out _, out _, out _))
        {
            scrollX = ox;
            scrollY = oy;
        }
        else
        {
            scrollX = _lastRenderedScrollX;
            scrollY = _lastRenderedScrollY;
        }
    }

    private void StopDragAutoScroll()
    {
        _isDragSelecting = false;
        SetScrollAutoVelocity(BodyScrollKey, 0f, 0f);
    }
}
