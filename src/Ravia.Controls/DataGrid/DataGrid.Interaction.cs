namespace Ravia.Controls;

public sealed partial class DataGrid
{
    private const float DragSlopPx = 6f;
    private const string ColumnNotSortableAnnouncement = "Column not sortable.";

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
            case EditorSlotId:
                HandleEditorEvent(in e);
                break;
            case EditorInputSlotId:
                HandleEditorInputEvent(in e);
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
                    var cell = new DataGridCell(DataRowAt(row), DataColAt(col));
                    if (SelectionMode == DataGridSelectionMode.CellRange && shift && !_selection.IsEmpty)
                    {
                        ApplySelection(new DataGridCellRange(_selection.Anchor, cell));
                    }
                    else if (SelectionMode != DataGridSelectionMode.None)
                    {
                        ApplySelection(new DataGridCellRange(cell, cell));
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
                        clampToBounds: true,
                        out int row,
                        out int col) && !_selection.IsEmpty)
                    {
                        ApplySelection(new DataGridCellRange(_selection.Anchor, new DataGridCell(DataRowAt(row), DataColAt(col))));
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
                        clampToBounds: false,
                        out int row,
                        out int col))
                    {
                        _lastTappedCell = new DataGridCell(DataRowAt(row), DataColAt(col));
                        OnCellClick.Invoke(CellEvent(row, col, modifiers));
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
                        clampToBounds: false,
                        out int row,
                        out int col))
                    {
                        var cell = new DataGridCell(DataRowAt(row), DataColAt(col));
                        if (_lastTappedCell.IsValid && _lastTappedCell != cell)
                        {
                            _lastTappedCell = cell;
                            return;
                        }

                        _lastTappedCell = cell;
                        OnCellDoubleClick.Invoke(CellEvent(row, col, modifiers));
                        if (HasEditTrigger(DataGridEditTrigger.DoubleClick))
                        {
                            _ = BeginEdit(cell.RowIndex, cell.ColumnIndex);
                        }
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
                        clampToBounds: false,
                        out int row,
                        out int col))
                    {
                        int dataRow = DataRowAt(row);
                        int dataCol = DataColAt(col);
                        if (SelectionMode != DataGridSelectionMode.None && !IsCellSelected(dataRow, dataCol))
                        {
                            ApplySelection(DataGridCellRange.Single(dataRow, dataCol));
                        }

                        OnContextMenu.Invoke(new DataGridContextMenuEvent(
                            DataGridRegion.Body,
                            dataRow,
                            dataCol,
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

    private void HandleRowHeaderEvent(in UiEvent e)
    {
        int rowCount = SafeRowCount;
        int colCount = SafeColumnCount;
        LayoutBox bodyBox = GetLiveBodyBox();
        GetLiveBodyScroll(out _, out float scrollY);

        if (!TryHitTestRowHeader(e.PointerY, in bodyBox, scrollY, rowCount, out int row))
        {
            return;
        }

        if (e.Kind == UiEventKind.Click)
        {
            if (SelectionMode == DataGridSelectionMode.CellRange && colCount > 0)
            {
                bool shift = ((KeyModifiers)e.Modifiers & KeyModifiers.Shift) != 0;
                int anchorRow = shift && !_selection.IsEmpty ? DisplayRowOf(_selection.Anchor.RowIndex) : row;
                ApplySelection(FromDisplay(anchorRow, 0, row, colCount - 1));
            }
        }
        else if (e.Kind == UiEventKind.ContextMenu)
        {
            OnContextMenu.Invoke(new DataGridContextMenuEvent(
                DataGridRegion.RowHeader,
                DataRowAt(row),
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
        if (rowCount == 0 || colCount == 0)
        {
            return;
        }

        bool shift = (modifiers & KeyModifiers.Shift) != 0;
        bool alt = (modifiers & KeyModifiers.Alt) != 0;
        bool primary = (modifiers & (KeyModifiers.Meta | KeyModifiers.Control)) != 0;
        if (alt && (key is KeyCode.Left or KeyCode.Right) && TryHandleColumnChord(key, shift, primary))
        {
            return;
        }

        if (alt && !primary && key == KeyCode.S && TryHandleSortChord(shift))
        {
            return;
        }

        if (SelectionMode == DataGridSelectionMode.None)
        {
            return;
        }

        if (!_selection.IsEmpty &&
            ((key == KeyCode.Enter && HasEditTrigger(DataGridEditTrigger.Enter)) ||
             (key == KeyCode.F2 && HasEditTrigger(DataGridEditTrigger.F2))) &&
            BeginEdit(_selection.Active.RowIndex, _selection.Active.ColumnIndex))
        {
            return;
        }

        if (key is KeyCode.Enter or KeyCode.Space)
        {
            if (!_selection.IsEmpty)
            {
                GetActiveDisplayCell(out int ar, out int ac);
                OnCellClick.Invoke(CellEvent(ar, ac, modifiers));
            }

            return;
        }

        GetActiveDisplayCell(out int curRow, out int curCol);
        int nextRow = curRow;
        int nextCol = curCol;

        float pageH = _lastRenderedBodyVpH > 0f ? _lastRenderedBodyVpH : 360f;
        int pageRows = UsesRowLayout
            ? Math.Max(1, RowAtY(RowTop(curRow) + pageH, rowCount) - curRow - 1)
            : Math.Max(1, (int)MathF.Floor(pageH / SafeRowHeight) - 1);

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

        var nextActive = new DataGridCell(DataRowAt(nextRow), DataColAt(nextCol));
        DataGridCell nextAnchor = shift && SelectionMode == DataGridSelectionMode.CellRange && !_selection.IsEmpty
            ? _selection.Anchor
            : nextActive;

        ApplySelection(new DataGridCellRange(nextAnchor, nextActive));
        ScrollCellIntoView(nextActive.RowIndex, nextActive.ColumnIndex);
    }

    /// <summary><c>Ctrl/Cmd+Alt+←/→</c> moves the active column; <c>Alt+Shift+←/→</c> resizes it (both announced).</summary>
    private bool TryHandleColumnChord(KeyCode key, bool shift, bool primary)
    {
        int cols = SafeColumnCount;
        EnsureColumnPrefixSums(cols, SafeDefaultColumnWidth, ColumnWidths);
        GetActiveDisplayCell(out _, out int displayCol);
        int step = key == KeyCode.Right ? 1 : -1;
        if (primary && !shift && CanReorderColumns)
        {
            int to = Math.Clamp(displayCol + step, 0, cols - 1);
            if (to != displayCol)
            {
                MoveColumn(displayCol, to, announce: true);
                ScrollCellIntoView(_selection.IsEmpty ? 0 : _selection.Active.RowIndex, DataColAt(to));
            }

            return true;
        }

        if (shift && !primary && CanResizeColumns)
        {
            int dataCol = DataColAt(displayCol);
            SetUserColumnWidth(dataCol, GetColumnWidth(displayCol) + (step * KeyResizeStepPt), isFinal: true);
            EnsureColumnPrefixSums(cols, SafeDefaultColumnWidth, ColumnWidths);
            Announce(DataGridAnnouncement.ColumnWidth, (int)MathF.Round(GetColumnWidth(DisplayColOf(dataCol))), 0);
            return true;
        }

        return false;
    }

    /// <summary>
    /// <c>Alt+S</c> cycles the sort of the active cell's column (None → Ascending → Descending → None), <c>Alt+Shift+S</c>
    /// appends it in <see cref="DataGridSortMode.Multiple"/> mode — the keyboard equivalent of a header (Shift-)click.
    /// A no-op without an active cell (empty selection / <see cref="DataGridSelectionMode.None"/>).
    /// </summary>
    private bool TryHandleSortChord(bool append)
    {
        if (SortMode == DataGridSortMode.None || _selection.IsEmpty || SafeColumnCount == 0)
        {
            return false;
        }

        EnsureColumnOrder(SafeColumnCount);
        GetActiveDisplayCell(out _, out int displayCol);
        int dataCol = DataColAt(displayCol);
        if (IsColumnSortable is { } sortable && !sortable(dataCol))
        {
            if (Bridge.AccessibilityAnnouncer is { IsSupported: true } notSortable)
            {
                notSortable.Announce(ColumnNotSortableAnnouncement);
            }

            return true;
        }

        CycleSort(dataCol, append);
        if (Bridge.AccessibilityAnnouncer is { IsSupported: true } announcer)
        {
            announcer.Announce(GetSortInfo(dataCol, out _) switch
            {
                DataGridSortDirection.Ascending => "Sorted ascending.",
                DataGridSortDirection.Descending => "Sorted descending.",
                _ => "Sort cleared.",
            });
        }

        return true;
    }

    private DataGridCellEvent CellEvent(int displayRow, int displayCol, KeyModifiers modifiers) =>
        new(DataRowAt(displayRow), DataColAt(displayCol), modifiers)
        {
            DisplayRowIndex = displayRow,
            DisplayColumnIndex = displayCol,
        };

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
