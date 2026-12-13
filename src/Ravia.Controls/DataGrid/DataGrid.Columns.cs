namespace Ravia.Controls;

/// <summary>
/// Column order and widths (D12–D14): grid-owned display→data permutation (<see cref="ColumnOrder"/>), data-indexed
/// width overlay re-seeded when the app's <see cref="ColumnWidths"/> change, geometric resize zones inside the header
/// strip (±4 pt pointer / ±12 pt touch), 2-frame auto-fit probes, and header drag-to-reorder with a GPU ghost,
/// insertion bar and horizontal edge auto-scroll. All arrays follow the D20 growth rule (0 B below the high-water mark).
/// </summary>
public sealed partial class DataGrid
{
    private const float PointerResizeZonePt = 4f;
    private const float TouchResizeZonePt = 12f;
    private const float AutoFitPaddingPt = 16f;
    private const float KeyResizeStepPt = 16f;
    private const uint ProbeSalt = 0x4447_5052u; // 'DGPR'

    private int[] _colOrder = [];
    private int[] _colOrderInv = [];
    private int _colOrderCount = -1;
    private bool _hasColOrder;
    private int _colOrderVersion;
    private int _builtColOrderVersion = -1;
    private int _colGeometryVersion;
    private DataGridColumnOrderView? _colOrderView;
    private float[] _widthOverlay = [];
    private float[] _appWidthSnapshot = [];
    private int _widthArraysCount;

    private int _hoverResizeDisplayCol = -1;
    private bool _headerPressed;
    private bool _pressInResizeZone;
    private bool _suppressHeaderClick;
    private float _headerPressX;
    private int _headerPressDisplayCol = -1;
    private bool _resizing;
    private bool _resizeMoved;
    private int _resizeDataCol = -1;
    private float _resizeStartW;
    private bool _reorderActive;
    private int _reorderFromDisplay = -1;
    private float _reorderPointerX;
    private float _reorderGrabOffset;

    private int _autoFitDataCol = -1;
    private int _autoFitPhase;
    private int _probeFirstRow;
    private int _probeLastRow = -1;
    private int _autoFitWaitFrames;

    /// <summary>True while the user drags a column edge.</summary>
    public bool IsResizingColumn => _resizing && _resizeMoved;

    /// <summary>True while the user drags a column header to reorder it.</summary>
    public bool IsReorderingColumn => _reorderActive;

    private float SafeMinColumnWidth => float.IsFinite(MinColumnWidth) && MinColumnWidth >= MinCellDimensionPt ? MinColumnWidth : 48f;

    private float SafeMaxColumnWidth => float.IsFinite(MaxColumnWidth) && MaxColumnWidth >= SafeMinColumnWidth ? MaxColumnWidth : 960f;

    private bool HeaderIsInteractive => CanResizeColumns || CanReorderColumns;

    /// <summary>Data column shown at display position <paramref name="displayCol"/>.</summary>
    private int DataColAt(int displayCol) =>
        _hasColOrder && (uint)displayCol < (uint)_colOrderCount ? _colOrder[displayCol] : displayCol;

    /// <summary>Display position of data column <paramref name="dataCol"/>.</summary>
    private int DisplayColOf(int dataCol) =>
        _hasColOrder && (uint)dataCol < (uint)_colOrderCount ? _colOrderInv[dataCol] : dataCol;

    /// <summary>Ensures the order arrays cover <paramref name="cols"/> and applies a bound foreign <see cref="ColumnOrder"/>.</summary>
    private void EnsureColumnOrder(int cols)
    {
        if (cols != _colOrderCount)
        {
            if (_colOrder.Length < cols)
            {
                int cap = DataGridRowLayout.GrowCapacity(cols);
                _colOrder = new int[cap];
                _colOrderInv = new int[cap];
            }

            for (int i = 0; i < cols; i++)
            {
                _colOrder[i] = i;
                _colOrderInv[i] = i;
            }

            _colOrderCount = cols;
            _hasColOrder = false;
            _colOrderVersion++;
        }

        IReadOnlyList<int>? bound = ColumnOrder;
        if (bound is null || ReferenceEquals(bound, _colOrderView) || bound.Count != cols || cols == 0)
        {
            return;
        }

        bool same = true;
        for (int d = 0; d < cols; d++)
        {
            if (bound[d] != _colOrder[d])
            {
                same = false;
                break;
            }
        }

        if (same || !IsPermutation(bound, cols))
        {
            return;
        }

        CommitEditIfOpen();
        for (int d = 0; d < cols; d++)
        {
            _colOrder[d] = bound[d];
        }

        RebuildColumnInverse(cols);
        ReexpandSelectionAfterPermutation();
    }

    private bool IsPermutation(IReadOnlyList<int> order, int cols)
    {
        // Reuse the inverse array as a visited marker (rebuilt right after on success).
        Span<int> marks = _colOrderInv.AsSpan(0, cols);
        marks.Fill(-1);
        for (int d = 0; d < cols; d++)
        {
            int v = order[d];
            if ((uint)v >= (uint)cols || marks[v] >= 0)
            {
                RebuildColumnInverse(cols);
                return false;
            }

            marks[v] = d;
        }

        return true;
    }

    private void RebuildColumnInverse(int cols)
    {
        bool identity = true;
        for (int d = 0; d < cols; d++)
        {
            _colOrderInv[_colOrder[d]] = d;
            identity &= _colOrder[d] == d;
        }

        _hasColOrder = !identity;
        _colOrderVersion++;
    }

    /// <summary>
    /// Ensures <see cref="_colLefts"/> holds exact <b>display-order</b> prefix sums using an indexed <c>O(C)</c> scan that
    /// re-seeds the user width overlay for columns whose app width changed (0 B steady-state GC).
    /// </summary>
    private void EnsureColumnPrefixSums(int colCount, float defaultColWidth, IReadOnlyList<float>? columnWidths)
    {
        if (colCount <= 0)
        {
            _cachedColCount = 0;
            _colLefts[0] = 0f;
            return;
        }

        EnsureColumnOrder(colCount);
        bool overlayChanged = SyncWidthOverlay(colCount, columnWidths);
        int required = colCount + 1;
        if (_colLefts.Length < required)
        {
            _colLefts = new float[DataGridRowLayout.GrowCapacity(required)];
            _cachedColCount = -1;
        }

        bool needsRebuild = overlayChanged ||
            _cachedColCount != colCount ||
            _builtColOrderVersion != _colOrderVersion ||
            MathF.Abs(_cachedDefaultColWidth - defaultColWidth) > 0.001f;

        int explicitCount = columnWidths?.Count ?? 0;
        if (!needsRebuild)
        {
            for (int d = 0; d < colCount; d++)
            {
                float expected = ResolveDataColumnWidth(DataColAt(d), defaultColWidth, columnWidths, explicitCount);
                float cached = _colLefts[d + 1] - _colLefts[d];
                if (MathF.Abs(cached - expected) > 0.001f)
                {
                    needsRebuild = true;
                    break;
                }
            }
        }

        if (!needsRebuild)
        {
            return;
        }

        float acc = 0f;
        _colLefts[0] = 0f;
        for (int d = 0; d < colCount; d++)
        {
            acc += ResolveDataColumnWidth(DataColAt(d), defaultColWidth, columnWidths, explicitCount);
            _colLefts[d + 1] = acc;
        }

        _cachedColCount = colCount;
        _cachedDefaultColWidth = defaultColWidth;
        _builtColOrderVersion = _colOrderVersion;
        _colGeometryVersion++;
    }

    private bool SyncWidthOverlay(int cols, IReadOnlyList<float>? appWidths)
    {
        if (_widthOverlay.Length < cols)
        {
            int cap = DataGridRowLayout.GrowCapacity(cols);
            float[] overlay = new float[cap];
            float[] snapshot = new float[cap];
            Array.Fill(overlay, float.NaN);
            Array.Fill(snapshot, float.NaN);
            Array.Copy(_widthOverlay, overlay, _widthArraysCount);
            Array.Copy(_appWidthSnapshot, snapshot, _widthArraysCount);
            _widthOverlay = overlay;
            _appWidthSnapshot = snapshot;
        }

        _widthArraysCount = Math.Max(_widthArraysCount, cols);
        int appCount = appWidths?.Count ?? 0;
        bool changed = false;
        for (int c = 0; c < cols; c++)
        {
            float app = appWidths is not null && c < appCount ? appWidths[c] : float.NaN;
            float snap = _appWidthSnapshot[c];
            if (BitConverter.SingleToInt32Bits(app) != BitConverter.SingleToInt32Bits(snap))
            {
                // The app changed this column's width: its new value wins over a previous user resize.
                _appWidthSnapshot[c] = app;
                if (!float.IsNaN(_widthOverlay[c]))
                {
                    _widthOverlay[c] = float.NaN;
                    changed = true;
                }
            }
        }

        return changed;
    }

    private float ResolveDataColumnWidth(int dataCol, float defaultColWidth, IReadOnlyList<float>? columnWidths, int explicitCount)
    {
        if ((uint)dataCol < (uint)_widthArraysCount && !float.IsNaN(_widthOverlay[dataCol]))
        {
            return _widthOverlay[dataCol];
        }

        return ResolveColumnWidth(dataCol, defaultColWidth, columnWidths, explicitCount);
    }

    private static float ResolveColumnWidth(int columnIndex, float defaultColWidth, IReadOnlyList<float>? columnWidths, int explicitCount)
    {
        if (columnWidths is not null && columnIndex < explicitCount)
        {
            float w = columnWidths[columnIndex];
            if (float.IsFinite(w) && w >= MinCellDimensionPt)
            {
                return w;
            }
        }

        return defaultColWidth;
    }

    /// <summary>Sets a user width for data column <paramref name="dataCol"/> (clamped) and raises <see cref="OnColumnResize"/>.</summary>
    private void SetUserColumnWidth(int dataCol, float width, bool isFinal)
    {
        int cols = SafeColumnCount;
        if ((uint)dataCol >= (uint)cols)
        {
            return;
        }

        EnsureColumnPrefixSums(cols, SafeDefaultColumnWidth, ColumnWidths);
        float w = Math.Clamp(width, SafeMinColumnWidth, SafeMaxColumnWidth);
        float current = GetColumnWidth(DisplayColOf(dataCol));
        if (MathF.Abs(w - current) > 0.01f)
        {
            _widthOverlay[dataCol] = w;
        }

        if (MathF.Abs(w - current) > 0.01f || isFinal)
        {
            OnColumnResize.Invoke(new DataGridColumnResizeEvent(dataCol, w, isFinal));
            if (!_inRender)
            {
                StateHasChanged();
            }
        }
    }

    /// <summary>Display column whose right edge lies within the resize zone at viewport X (<c>-1</c> when none).</summary>
    private int HitResizeZone(float pointerX)
    {
        int cols = SafeColumnCount;
        LayoutBox bodyBox = GetLiveBodyBox();
        if (!CanResizeColumns || cols == 0 || bodyBox.Width <= 0f)
        {
            return -1;
        }

        GetLiveBodyScroll(out float scrollX, out _);
        float contentX = pointerX - bodyBox.X + scrollX;
        float zone = _viewport.InputModality == InputModality.Touch ? TouchResizeZonePt : PointerResizeZonePt;
        int d = FindColumnAtX(MathF.Max(0f, contentX), cols);
        if (MathF.Abs(contentX - _colLefts[d + 1]) <= zone)
        {
            return d;
        }

        if (d > 0 && MathF.Abs(contentX - _colLefts[d]) <= zone)
        {
            return d - 1;
        }

        return -1;
    }

    private void HandleColumnHeaderEvent(in UiEvent e)
    {
        int rowCount = SafeRowCount;
        int colCount = SafeColumnCount;
        EnsureColumnPrefixSums(colCount, SafeDefaultColumnWidth, ColumnWidths);
        switch (e.Kind)
        {
            case UiEventKind.PointerDown:
                _suppressHeaderClick = false;
                _headerPressed = true;
                _headerPressX = e.PointerX;
                _headerPressDisplayCol = TryHitTestColumnHeader(e.PointerX, GetLiveBodyBox(), LiveScrollX(), colCount, out int pd) ? pd : -1;
                int zone = HitResizeZone(e.PointerX);
                _pressInResizeZone = zone >= 0;
                if (zone >= 0)
                {
                    _resizing = true;
                    _resizeMoved = false;
                    _resizeDataCol = DataColAt(zone);
                    _resizeStartW = GetColumnWidth(zone);
                    StateHasChanged();
                }

                return;

            case UiEventKind.PointerMove:
                HandleHeaderPointerMove(e.PointerX);
                return;

            case UiEventKind.PointerUp:
                if (_resizing)
                {
                    bool moved = _resizeMoved;
                    _resizing = false;
                    _resizeMoved = false;
                    if (moved)
                    {
                        SetUserColumnWidth(_resizeDataCol, GetColumnWidth(DisplayColOf(_resizeDataCol)), isFinal: true);
                    }

                    StateHasChanged();
                }

                if (_reorderActive)
                {
                    FinishColumnReorder(commit: true);
                    _suppressHeaderClick = true;
                }

                _headerPressed = false;
                return;

            case UiEventKind.PointerCancel:
            case UiEventKind.PointerLeave:
                if (e.Kind == UiEventKind.PointerCancel || !_headerPressed)
                {
                    CancelHeaderGestures();
                }

                return;

            case UiEventKind.DoubleTap:
                int fitZone = HitResizeZone(e.PointerX);
                if (fitZone >= 0)
                {
                    AutoFitColumn(DataColAt(fitZone));
                }

                return;
        }

        if (!TryHitTestColumnHeader(e.PointerX, GetLiveBodyBox(), LiveScrollX(), colCount, out int col))
        {
            return;
        }

        int dataCol = DataColAt(col);
        if (e.Kind == UiEventKind.Click)
        {
            if (_suppressHeaderClick || _pressInResizeZone)
            {
                _suppressHeaderClick = false;
                _pressInResizeZone = false;
                return;
            }

            KeyModifiers mods = (KeyModifiers)e.Modifiers;
            bool primary = (mods & (KeyModifiers.Meta | KeyModifiers.Control)) != 0;
            bool shift = (mods & KeyModifiers.Shift) != 0;
            if (SortMode != DataGridSortMode.None && !primary)
            {
                CycleSort(dataCol, append: shift);
            }
            else if (SelectionMode == DataGridSelectionMode.CellRange && rowCount > 0)
            {
                int anchorDisplayCol = shift && !_selection.IsEmpty ? DisplayColOf(_selection.Anchor.ColumnIndex) : col;
                ApplySelection(new DataGridCellRange(
                    new DataGridCell(DataRowAt(0), DataColAt(anchorDisplayCol)),
                    new DataGridCell(DataRowAt(rowCount - 1), dataCol)));
            }
        }
        else if (e.Kind == UiEventKind.ContextMenu)
        {
            OnContextMenu.Invoke(new DataGridContextMenuEvent(DataGridRegion.ColumnHeader, -1, dataCol, _selection, e.PointerX, e.PointerY));
        }
    }

    private void HandleHeaderPointerMove(float pointerX)
    {
        if (_resizing)
        {
            float dx = pointerX - _headerPressX;
            if (!_resizeMoved && MathF.Abs(dx) < 1f)
            {
                return;
            }

            _resizeMoved = true;
            SetUserColumnWidth(_resizeDataCol, _resizeStartW + dx, isFinal: false);
            return;
        }

        if (_headerPressed && CanReorderColumns && !_pressInResizeZone && _headerPressDisplayCol >= 0)
        {
            if (!_reorderActive && MathF.Abs(pointerX - _headerPressX) > DragSlopPx)
            {
                CommitEditIfOpen();
                _reorderActive = true;
                _reorderFromDisplay = _headerPressDisplayCol;
                float contentX = _headerPressX - GetLiveBodyBox().X + LiveScrollX();
                _reorderGrabOffset = contentX - GetColumnLeft(_reorderFromDisplay);
            }

            if (_reorderActive)
            {
                _reorderPointerX = pointerX;
                LayoutBox bodyBox = GetLiveBodyBox();
                ComputeEdgeAutoScrollVelocity(pointerX, bodyBox.Y + (bodyBox.Height * 0.5f), in bodyBox, out float vx, out _);
                SetScrollAutoVelocity(BodyScrollKey, vx, 0f);
                StateHasChanged();
            }

            return;
        }

        int zone = _headerPressed ? -1 : HitResizeZone(pointerX);
        if (zone != _hoverResizeDisplayCol)
        {
            _hoverResizeDisplayCol = zone;
            StateHasChanged();
        }
    }

    private void CancelHeaderGestures()
    {
        bool any = _resizing || _reorderActive || _hoverResizeDisplayCol >= 0;
        _resizing = false;
        _resizeMoved = false;
        _headerPressed = false;
        _hoverResizeDisplayCol = -1;
        if (_reorderActive)
        {
            FinishColumnReorder(commit: false);
        }

        if (any)
        {
            StateHasChanged();
        }
    }

    /// <summary>Insertion edge (0..C, pre-removal) for the current reorder pointer position.</summary>
    private int ComputeReorderInsertEdge(float scrollX)
    {
        int cols = SafeColumnCount;
        float contentX = _reorderPointerX - _settledBodyBox.X + scrollX;
        int d = FindColumnAtX(MathF.Max(0f, contentX), cols);
        float mid = (_colLefts[d] + _colLefts[d + 1]) * 0.5f;
        return contentX < mid ? d : d + 1;
    }

    private void FinishColumnReorder(bool commit)
    {
        int from = _reorderFromDisplay;
        int edge = ComputeReorderInsertEdge(LiveScrollX());
        _reorderActive = false;
        _reorderFromDisplay = -1;
        SetScrollAutoVelocity(BodyScrollKey, 0f, 0f);
        if (commit && from >= 0)
        {
            MoveColumn(from, edge > from ? edge - 1 : edge, announce: false);
        }

        StateHasChanged();
    }

    /// <summary>Moves the column at display <paramref name="from"/> to display <paramref name="to"/> (after-removal index).</summary>
    private void MoveColumn(int from, int to, bool announce)
    {
        int cols = SafeColumnCount;
        to = Math.Clamp(to, 0, cols - 1);
        if ((uint)from >= (uint)cols || from == to)
        {
            return;
        }

        CommitEditIfOpen();
        EnsureColumnOrder(cols);
        int dataCol = _colOrder[from];
        if (from < to)
        {
            Array.Copy(_colOrder, from + 1, _colOrder, from, to - from);
        }
        else
        {
            Array.Copy(_colOrder, to, _colOrder, to + 1, from - to);
        }

        _colOrder[to] = dataCol;
        RebuildColumnInverse(cols);
        ReexpandSelectionAfterPermutation();
        _colOrderView ??= new DataGridColumnOrderView();
        _colOrderView.Bind(_colOrder, cols);
        ColumnOrderChanged.Invoke(_colOrderView);
        OnColumnReorder.Invoke(new DataGridColumnReorderEvent(dataCol, from, to));
        if (announce)
        {
            Announce(DataGridAnnouncement.ColumnMoved, to + 1, cols);
        }

        StateHasChanged();
    }

    /// <summary>Phase 2 of auto-fit: reads the settled probe widths registered in the previous frame.</summary>
    private void ResolveAutoFitProbes()
    {
        if (_autoFitPhase != 2)
        {
            return;
        }

        float max = 0f;
        bool any = false;
        if (TryGetSettledLayoutBox(out LayoutBox header, RaviaKeys.Combine(ProbeSalt, 1u)))
        {
            max = header.Width;
            any = true;
        }

        for (int r = _probeFirstRow; r <= _probeLastRow; r++)
        {
            if (TryGetSettledLayoutBox(out LayoutBox cell, RaviaKeys.Combine(ProbeSalt, (uint)(r + 2))))
            {
                max = MathF.Max(max, cell.Width);
                any = true;
            }
        }

        if (!any && ++_autoFitWaitFrames < 3)
        {
            // Nothing settled: re-emit the probes in this frame (phase 1 → 2 at the end of Render); their settle waiters
            // request the next frame. Only probe attempts count, not unrelated renders.
            _autoFitPhase = 1;
            return;
        }

        int dataCol = _autoFitDataCol;
        _autoFitPhase = 0;
        _autoFitDataCol = -1;
        if (any)
        {
            SetUserColumnWidth(dataCol, max + AutoFitPaddingPt, isFinal: true);
        }
    }

    private bool IsProbing(int displayCol) => _autoFitPhase == 1 && DisplayColOf(_autoFitDataCol) == displayCol;

    private enum DataGridAnnouncement : byte
    {
        ColumnMoved,
        ColumnWidth,
    }

    private string?[] _movedAnnouncements = [];

    /// <summary>Discrete (event-time) screen-reader announcement; "moved" strings are cached per position.</summary>
    private void Announce(DataGridAnnouncement kind, int value, int count)
    {
        if (Bridge.AccessibilityAnnouncer is not { IsSupported: true } announcer)
        {
            return;
        }

        string message;
        if (kind == DataGridAnnouncement.ColumnMoved)
        {
            if (_movedAnnouncements.Length != count)
            {
                _movedAnnouncements = count > 0 ? new string?[count] : [];
            }

            message = (uint)(value - 1) < (uint)_movedAnnouncements.Length
                ? _movedAnnouncements[value - 1] ??= $"Column moved to position {value} of {count}."
                : $"Column moved to position {value} of {count}.";
        }
        else
        {
            message = $"Column width {value} points.";
        }

        announcer.Announce(message);
    }

    private float LiveScrollX()
    {
        GetLiveBodyScroll(out float sx, out _);
        return sx;
    }
}
