namespace Ravia.Controls;

/// <summary>
/// Hybrid sorting (D11): the grid owns the sort UI state (tri-state cycle, <c>Shift</c> append, indicators,
/// bindable <see cref="SortDescriptors"/>). With a <see cref="RowComparer"/> it builds a display→data permutation by
/// sorting a scratch buffer with a struct comparer (<see cref="DataGridRowSort"/>, constrained generic, 0 B also under
/// NativeAOT) and swapping it in on success, keeping the
/// previous order if the comparer throws. No descriptors ⇒ no permutation (identity math, no arrays).
/// </summary>
public sealed partial class DataGrid
{
    private DataGridSortState? _sortState;
    private DataGridSortDescriptor[] _sortSnapshot = new DataGridSortDescriptor[4];
    private int _sortSnapshotCount;
    private int[]? _rowOrder;
    private int[]? _rowOrderInv;
    private int[]? _rowOrderScratch;
    private bool _hasRowOrder;
    private bool _rowOrderDirty = true;
    private int _builtRowCount = -1;
    private int _builtSortVersion = int.MinValue;
    private IDataGridRowComparer? _builtComparer;
    private int _rowOrderVersion;
    private int _anchorRowOrderVersion;
    private int _anchorActiveDataRow = -1;
    private float _anchorActiveViewportY;
    private bool _anchorActiveVisible;
    private bool _inRender;

    /// <summary>Number of permutation rebuilds performed (each a full O(N log N) sort; diagnostics / tests).</summary>
    public int SortRebuildCount { get; private set; }

    /// <summary>True while a sorted display permutation is active (descriptors + <see cref="RowComparer"/>).</summary>
    public bool HasSortPermutation => _hasRowOrder;

    /// <summary>Current grid-owned sort state (copy if retained).</summary>
    public IReadOnlyList<DataGridSortDescriptor> CurrentSortDescriptors => SortState;

    private const int SortStateCapacity = 8;

    private DataGridSortState SortState => _sortState ??= new DataGridSortState(SortStateCapacity);

    private int SafeMaxSortColumns => Math.Clamp(MaxSortColumns, 1, SortState.Capacity);

    /// <summary>Returns the display row of <paramref name="dataRow"/> (identity when unsorted).</summary>
    private int DisplayRowOf(int dataRow) =>
        _hasRowOrder && (uint)dataRow < (uint)_builtRowCount ? _rowOrderInv![dataRow] : dataRow;

    /// <summary>Returns the data row shown at <paramref name="displayRow"/> (identity when unsorted).</summary>
    private int DataRowAt(int displayRow) =>
        _hasRowOrder && (uint)displayRow < (uint)_builtRowCount ? _rowOrder![displayRow] : displayRow;

    private ReadOnlySpan<int> RowOrderSpan => _hasRowOrder ? _rowOrder.AsSpan(0, _builtRowCount) : ReadOnlySpan<int>.Empty;

    /// <summary>Applies a bound <see cref="SortDescriptors"/> list (no-op for the grid's own view instance).</summary>
    private void SyncBoundSortDescriptors()
    {
        IReadOnlyList<DataGridSortDescriptor>? bound = SortDescriptors;
        if (bound is null || ReferenceEquals(bound, _sortState))
        {
            return;
        }

        DataGridSortState state = SortState;
        int max = SafeMaxSortColumns;
        if (MatchesFilteredBound(state, bound, max))
        {
            return;
        }

        CommitEditIfOpen();
        state.Clear();
        int n = Math.Min(bound.Count, max);
        for (int i = 0; i < n; i++)
        {
            DataGridSortDescriptor d = bound[i];
            if (IsApplicableDescriptor(d) && state.IndexOf(d.ColumnIndex) < 0)
            {
                state.Add(d);
            }
        }

        _rowOrderDirty = true;
    }

    private bool IsApplicableDescriptor(DataGridSortDescriptor d) =>
        d.Direction != DataGridSortDirection.None && (uint)d.ColumnIndex < (uint)SafeColumnCount;

    /// <summary>
    /// True when <paramref name="state"/> already equals <paramref name="bound"/> after the same filtering the sync applies
    /// (drops <c>None</c>, out-of-range and duplicate columns), so a bound list holding such entries does not trigger a
    /// full re-sort on every parent render.
    /// </summary>
    private bool MatchesFilteredBound(DataGridSortState state, IReadOnlyList<DataGridSortDescriptor> bound, int max)
    {
        int n = Math.Min(bound.Count, max);
        int k = 0;
        for (int i = 0; i < n; i++)
        {
            DataGridSortDescriptor d = bound[i];
            if (!IsApplicableDescriptor(d) || IndexOfColumn(state, k, d.ColumnIndex) >= 0)
            {
                continue;
            }

            if (k >= state.Count || state[k] != d)
            {
                return false;
            }

            k++;
        }

        return k == state.Count;
    }

    private static int IndexOfColumn(DataGridSortState state, int count, int dataCol)
    {
        for (int i = 0; i < count; i++)
        {
            if (state[i].ColumnIndex == dataCol)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Header-click sort cycle on data column <paramref name="dataCol"/>: None → Ascending → Descending → None;
    /// <c>Shift</c> (Multiple mode) appends / cycles that column without clearing the others.
    /// </summary>
    private void CycleSort(int dataCol, bool append)
    {
        if (SortMode == DataGridSortMode.None || (IsColumnSortable is { } sortable && !sortable(dataCol)))
        {
            return;
        }

        DataGridSortState state = SortState;
        int idx = state.IndexOf(dataCol);
        DataGridSortDirection current = idx >= 0 ? state[idx].Direction : DataGridSortDirection.None;
        DataGridSortDirection next = current switch
        {
            DataGridSortDirection.None => DataGridSortDirection.Ascending,
            DataGridSortDirection.Ascending => DataGridSortDirection.Descending,
            _ => DataGridSortDirection.None,
        };
        SetSortCore(dataCol, next, append && SortMode == DataGridSortMode.Multiple);
    }

    private void SetSortCore(int dataCol, DataGridSortDirection direction, bool append)
    {
        CommitEditIfOpen();
        DataGridSortState state = SortState;
        int idx = state.IndexOf(dataCol);
        if (!append)
        {
            state.Clear();
            if (direction != DataGridSortDirection.None)
            {
                state.Add(new DataGridSortDescriptor(dataCol, direction));
            }
        }
        else if (idx >= 0)
        {
            if (direction == DataGridSortDirection.None)
            {
                state.RemoveAt(idx);
            }
            else
            {
                state.SetAt(idx, new DataGridSortDescriptor(dataCol, direction));
            }
        }
        else if (direction != DataGridSortDirection.None && state.Count < SafeMaxSortColumns)
        {
            state.Add(new DataGridSortDescriptor(dataCol, direction));
        }

        _rowOrderDirty = true;
        SortDescriptorsChanged.Invoke(state);
        StateHasChanged();
    }

    /// <summary>
    /// Rebuilds the display permutation only when the descriptors, <see cref="RowCount"/>, <see cref="SortVersion"/>
    /// or <see cref="RowComparer"/> changed. Returns <c>true</c> when the order changed.
    /// </summary>
    private bool EnsureRowOrder()
    {
        int rows = SafeRowCount;
        bool descriptorsChanged = SnapshotSortIfChanged();
        if (!_rowOrderDirty &&
            !descriptorsChanged &&
            rows == _builtRowCount &&
            SortVersion == _builtSortVersion &&
            ReferenceEquals(RowComparer, _builtComparer))
        {
            return false;
        }

        _rowOrderDirty = false;
        bool hadOrder = _hasRowOrder;
        _builtSortVersion = SortVersion;
        _builtComparer = RowComparer;
        if (_sortSnapshotCount == 0 || RowComparer is null || rows <= 0)
        {
            _hasRowOrder = false;
            _builtRowCount = rows;
            _rowOrderVersion++;
            return hadOrder || descriptorsChanged;
        }

        int cap = DataGridRowLayout.GrowCapacity(rows);
        if (_rowOrderScratch is null || _rowOrderScratch.Length < rows)
        {
            _rowOrderScratch = new int[cap];
        }

        Span<int> scratch = _rowOrderScratch.AsSpan(0, rows);
        for (int i = 0; i < rows; i++)
        {
            scratch[i] = i;
        }

        var comparer = new RowOrderComparer(RowComparer, _sortSnapshot, _sortSnapshotCount);
        try
        {
            DataGridRowSort.Sort(scratch, ref comparer);
        }
        catch
        {
            // Fault path: keep the previous order intact (the scratch buffer absorbed the partial sort) and do not retry
            // until the descriptors / RowCount / SortVersion / comparer change again. A stale order that no longer covers
            // RowCount falls back to identity.
            if (rows != _builtRowCount)
            {
                _hasRowOrder = false;
                _builtRowCount = rows;
                _rowOrderVersion++;
            }

            throw;
        }

        // Success: swap scratch ↔ order, rebuild the inverse.
        (_rowOrder, _rowOrderScratch) = (_rowOrderScratch, _rowOrder);
        if (_rowOrderInv is null || _rowOrderInv.Length < rows)
        {
            _rowOrderInv = new int[cap];
        }

        int[] order = _rowOrder!;
        int[] inv = _rowOrderInv;
        for (int d = 0; d < rows; d++)
        {
            inv[order[d]] = d;
        }

        _hasRowOrder = true;
        _builtRowCount = rows;
        _rowOrderVersion++;
        SortRebuildCount++;
        return true;
    }

    private bool SnapshotSortIfChanged()
    {
        if (_sortState is null)
        {
            bool had = _sortSnapshotCount != 0;
            _sortSnapshotCount = 0;
            return had;
        }

        ReadOnlySpan<DataGridSortDescriptor> live = _sortState.AsSpan();
        if (live.SequenceEqual(_sortSnapshot.AsSpan(0, _sortSnapshotCount)))
        {
            return false;
        }

        if (_sortSnapshot.Length < live.Length)
        {
            _sortSnapshot = new DataGridSortDescriptor[Math.Max(4, live.Length)];
        }

        live.CopyTo(_sortSnapshot);
        _sortSnapshotCount = live.Length;
        return true;
    }

    /// <summary>Re-expands full-extent selections after a row permutation change.</summary>
    private void OnRowOrderChanged() => ReexpandSelectionAfterPermutation();

    /// <summary>
    /// Scroll anchoring after a permutation rebuild: when the active cell was visible last frame its viewport Y is
    /// preserved; otherwise the offset is kept (clamped). Returns the scroll Y to render with.
    /// </summary>
    private float ApplyRowOrderAnchor(float scrollX, float scrollY, float bodyVpH, int rows)
    {
        if (_rowOrderVersion == _anchorRowOrderVersion)
        {
            return scrollY;
        }

        _anchorRowOrderVersion = _rowOrderVersion;
        float maxY = MathF.Max(0f, TotalRowsHeight(rows) - bodyVpH);
        float target = Math.Clamp(scrollY, 0f, maxY);
        if (_anchorActiveVisible &&
            !_selection.IsEmpty &&
            _selection.Active.RowIndex == _anchorActiveDataRow &&
            (uint)_anchorActiveDataRow < (uint)rows)
        {
            target = Math.Clamp(RowTop(DisplayRowOf(_anchorActiveDataRow)) - _anchorActiveViewportY, 0f, maxY);
        }

        if (MathF.Abs(target - scrollY) > 0.01f)
        {
            SetScrollOffset(BodyScrollKey, scrollX, target);
        }

        return target;
    }

    /// <summary>Records the active row's viewport Y at the end of each render (consumed by <see cref="ApplyRowOrderAnchor"/>).</summary>
    private void RecordActiveRowAnchor(float scrollY, float bodyVpH)
    {
        _anchorRowOrderVersion = _rowOrderVersion;
        if (_selection.IsEmpty || (uint)_selection.Active.RowIndex >= (uint)SafeRowCount)
        {
            _anchorActiveVisible = false;
            return;
        }

        int displayRow = DisplayRowOf(_selection.Active.RowIndex);
        float y = RowTop(displayRow) - scrollY;
        _anchorActiveDataRow = _selection.Active.RowIndex;
        _anchorActiveViewportY = y;
        _anchorActiveVisible = y + RowHeightAt(displayRow) > 0f && y < bodyVpH;
    }

    /// <summary>Sort direction and 1-based priority of data column <paramref name="dataCol"/> (0 when unsorted).</summary>
    private DataGridSortDirection GetSortInfo(int dataCol, out int priority)
    {
        if (_sortState is { Count: > 0 } state)
        {
            int idx = state.IndexOf(dataCol);
            if (idx >= 0)
            {
                priority = idx + 1;
                return state[idx].Direction;
            }
        }

        priority = 0;
        return DataGridSortDirection.None;
    }

    /// <summary>Writes the header a11y sort value (e.g. "sorted ascending, priority 1"; empty when unsorted) into <paramref name="dst"/>.</summary>
    private static int FormatSortValue(Span<byte> dst, DataGridSortDirection dir, int priority)
    {
        // Unsorted headers carry an EMPTY value: the metadata slot (and its value buffer) stays alive while the column
        // is visible, so toggling a column's sort never re-allocates the value buffer (0 B steady state).
        int pos = 0;
        if (dir == DataGridSortDirection.None)
        {
            return 0;
        }

        bool ok = AppendAscii(dst, ref pos, dir == DataGridSortDirection.Ascending ? "sorted ascending, priority "u8 : "sorted descending, priority "u8) &&
            AppendInt(dst, ref pos, priority);
        return ok ? pos : 0;
    }

    /// <summary>Struct comparer over data row indices: descriptors in priority order, then a data-index tiebreak (total order).</summary>
    private readonly struct RowOrderComparer(IDataGridRowComparer comparer, DataGridSortDescriptor[] descriptors, int count) : IComparer<int>
    {
        public int Compare(int x, int y)
        {
            for (int i = 0; i < count; i++)
            {
                DataGridSortDescriptor d = descriptors[i];
                int c = comparer.Compare(x, y, d.ColumnIndex);
                if (c != 0)
                {
                    // Normalized sign: negating int.MinValue would overflow.
                    return d.Direction == DataGridSortDirection.Descending ? (c < 0 ? 1 : -1) : c;
                }
            }

            return x.CompareTo(y);
        }
    }
}
