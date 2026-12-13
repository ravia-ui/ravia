using System.Collections;

namespace Ravia.Controls;

/// <summary>Sort direction of a <see cref="DataGrid"/> column.</summary>
public enum DataGridSortDirection : byte
{
    /// <summary>Not sorted.</summary>
    None = 0,

    /// <summary>Ascending (smallest first).</summary>
    Ascending = 1,

    /// <summary>Descending (largest first).</summary>
    Descending = 2,
}

/// <summary>Header-click sorting behavior of a <see cref="DataGrid"/>.</summary>
public enum DataGridSortMode : byte
{
    /// <summary>Header clicks select the column (legacy behavior); no sort UI.</summary>
    None = 0,

    /// <summary>Header clicks cycle a single sort column (None → Ascending → Descending → None).</summary>
    Single = 1,

    /// <summary>Like <see cref="Single"/>; <c>Shift</c>+click appends/cycles additional sort columns (up to <see cref="DataGrid.MaxSortColumns"/>).</summary>
    Multiple = 2,
}

/// <summary>One sort key of a <see cref="DataGrid"/> (a <b>data</b> column index and its direction).</summary>
/// <param name="ColumnIndex">Zero-based data column index.</param>
/// <param name="Direction">Sort direction.</param>
public readonly record struct DataGridSortDescriptor(int ColumnIndex, DataGridSortDirection Direction);

/// <summary>
/// Zero-GC row comparer used by <see cref="DataGrid"/> to build its sorted display permutation. Arguments are
/// <b>data</b> row indices; return a negative, zero or positive value like <see cref="IComparer{T}.Compare"/> for an
/// ascending order of the given data column (the grid applies the direction and a data-index tiebreak).
/// </summary>
public interface IDataGridRowComparer
{
    /// <summary>Compares data rows <paramref name="dataRowA"/> and <paramref name="dataRowB"/> by data column <paramref name="dataColumnIndex"/>.</summary>
    int Compare(int dataRowA, int dataRowB, int dataColumnIndex);
}

/// <summary>Row height strategy of a <see cref="DataGrid"/>.</summary>
public enum DataGridRowHeightMode : byte
{
    /// <summary>Every row uses <see cref="DataGrid.RowHeight"/> (O(1) geometry, default).</summary>
    Fixed = 0,

    /// <summary>Heights come from <see cref="DataGrid.RowHeightProvider"/> (exact; Fenwick-tree offsets).</summary>
    Provided = 1,

    /// <summary>
    /// Rows are measured after layout (budgeted per frame, cached per data row) starting from
    /// <see cref="DataGrid.EstimatedRowHeight"/>; heights reflect the materialized columns.
    /// </summary>
    Measured = 2,
}

/// <summary>Zero-GC per-row height provider for <see cref="DataGridRowHeightMode.Provided"/> (argument is a <b>data</b> row index).</summary>
public interface IDataGridRowHeightProvider
{
    /// <summary>Returns the height in logical points of data row <paramref name="dataRowIndex"/>.</summary>
    float GetRowHeight(int dataRowIndex);
}

/// <summary>Gestures that open the inline cell editor of a <see cref="DataGrid"/>.</summary>
[Flags]
public enum DataGridEditTrigger : byte
{
    /// <summary>Inline editing is off (default; <see cref="DataGrid.OnCellDoubleClick"/> behaves as before).</summary>
    None = 0,

    /// <summary>Double-click / double-tap a cell.</summary>
    DoubleClick = 1,

    /// <summary><c>Enter</c> on the active cell.</summary>
    Enter = 2,

    /// <summary><c>F2</c> on the active cell.</summary>
    F2 = 4,

    /// <summary><see cref="DoubleClick"/> | <see cref="Enter"/> | <see cref="F2"/>.</summary>
    Standard = DoubleClick | Enter | F2,
}

/// <summary>Why a <see cref="DataGrid"/> cell edit was committed.</summary>
public enum DataGridEditCommitReason : byte
{
    /// <summary><c>Enter</c> (moves down).</summary>
    Enter = 0,

    /// <summary><c>Shift+Enter</c> (moves up).</summary>
    ShiftEnter = 1,

    /// <summary><c>Tab</c> (moves right, wrapping).</summary>
    Tab = 2,

    /// <summary><c>Shift+Tab</c> (moves left, wrapping).</summary>
    ShiftTab = 3,

    /// <summary>Pointer press outside the editor (<see cref="DataGrid.CommitOnClickOutside"/>).</summary>
    ClickOutside = 4,

    /// <summary>API call, or a sort / reorder / <see cref="DataGrid.SortVersion"/> change / scroll-out while editing.</summary>
    Programmatic = 5,
}

/// <summary>Payload of <see cref="DataGrid.OnCellEdit"/> and <see cref="DataGrid.ValidateCellEdit"/> (data indices).</summary>
/// <param name="RowIndex">Zero-based data row index.</param>
/// <param name="ColumnIndex">Zero-based data column index.</param>
/// <param name="NewText">Edited text.</param>
/// <param name="OldText">Text supplied by <see cref="DataGrid.CellTextProvider"/> when the editor opened.</param>
/// <param name="Reason">Commit reason.</param>
public readonly record struct DataGridCellEditEvent(
    int RowIndex,
    int ColumnIndex,
    string NewText,
    string? OldText,
    DataGridEditCommitReason Reason)
{
    /// <summary>Display row position of the edited cell when the edit was committed.</summary>
    public int DisplayRowIndex { get; init; }

    /// <summary>Display column position of the edited cell when the edit was committed.</summary>
    public int DisplayColumnIndex { get; init; }
}

/// <summary>Context passed to <see cref="DataGrid.EditorTemplate"/>.</summary>
/// <param name="RowIndex">Zero-based data row index being edited.</param>
/// <param name="ColumnIndex">Zero-based data column index being edited.</param>
/// <param name="InitialText">Text supplied by <see cref="DataGrid.CellTextProvider"/> when the editor opened.</param>
/// <param name="Grid">Owning grid (call <see cref="DataGrid.CommitEdit(string)"/> / <see cref="DataGrid.CancelEdit"/>).</param>
public readonly record struct DataGridEditorContext(int RowIndex, int ColumnIndex, string? InitialText, DataGrid Grid);

/// <summary>Payload of <see cref="DataGrid.OnColumnResize"/>.</summary>
/// <param name="ColumnIndex">Zero-based data column index.</param>
/// <param name="Width">New width in logical points.</param>
/// <param name="IsFinal"><c>true</c> on release, keyboard step or auto-fit; <c>false</c> for live drag updates.</param>
public readonly record struct DataGridColumnResizeEvent(int ColumnIndex, float Width, bool IsFinal);

/// <summary>Payload of <see cref="DataGrid.OnColumnReorder"/>.</summary>
/// <param name="ColumnIndex">Zero-based data column index that moved.</param>
/// <param name="OldDisplayIndex">Previous display position.</param>
/// <param name="NewDisplayIndex">New display position (after-removal semantics).</param>
public readonly record struct DataGridColumnReorderEvent(int ColumnIndex, int OldDisplayIndex, int NewDisplayIndex);

/// <summary>
/// Grid-owned, reused view of the current sort descriptors passed to <see cref="DataGrid.SortDescriptorsChanged"/>
/// (0 B GC). <b>Copy it if you retain it: its contents change on the next interaction.</b> Binding the same instance
/// back to <see cref="DataGrid.SortDescriptors"/> is recognized by reference and costs nothing.
/// </summary>
public sealed class DataGridSortState : IReadOnlyList<DataGridSortDescriptor>
{
    private readonly DataGridSortDescriptor[] _items;
    private int _count;

    internal DataGridSortState(int capacity) => _items = new DataGridSortDescriptor[Math.Max(1, capacity)];

    /// <inheritdoc />
    public int Count => _count;

    internal int Capacity => _items.Length;

    /// <inheritdoc />
    public DataGridSortDescriptor this[int index] =>
        (uint)index < (uint)_count ? _items[index] : throw new ArgumentOutOfRangeException(nameof(index));

    /// <summary>Returns the 0-based priority of data column <paramref name="dataColumn"/> or <c>-1</c> when unsorted.</summary>
    public int IndexOf(int dataColumn)
    {
        for (int i = 0; i < _count; i++)
        {
            if (_items[i].ColumnIndex == dataColumn)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Returns a struct enumerator (0 B GC).</summary>
    public Enumerator GetEnumerator() => new(this);

    IEnumerator<DataGridSortDescriptor> IEnumerable<DataGridSortDescriptor>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    internal ReadOnlySpan<DataGridSortDescriptor> AsSpan() => _items.AsSpan(0, _count);

    internal void Clear() => _count = 0;

    internal void Add(DataGridSortDescriptor d)
    {
        if (_count < _items.Length)
        {
            _items[_count++] = d;
        }
    }

    internal void SetAt(int index, DataGridSortDescriptor d) => _items[index] = d;

    internal void RemoveAt(int index)
    {
        for (int i = index; i < _count - 1; i++)
        {
            _items[i] = _items[i + 1];
        }

        _count--;
    }

    /// <summary>Allocation-free enumerator.</summary>
    public struct Enumerator : IEnumerator<DataGridSortDescriptor>
    {
        private readonly DataGridSortState _owner;
        private int _index;

        internal Enumerator(DataGridSortState owner)
        {
            _owner = owner;
            _index = -1;
        }

        /// <inheritdoc />
        public readonly DataGridSortDescriptor Current => _owner._items[_index];

        readonly object IEnumerator.Current => Current;

        /// <inheritdoc />
        public bool MoveNext() => ++_index < _owner._count;

        /// <inheritdoc />
        public void Reset() => _index = -1;

        /// <inheritdoc />
        public readonly void Dispose()
        {
        }
    }
}

/// <summary>
/// Grid-owned, reused display→data column order passed to <see cref="DataGrid.ColumnOrderChanged"/> (0 B GC):
/// <c>view[displayIndex] = dataColumnIndex</c>. <b>Copy it if you retain it: its contents change on the next
/// interaction.</b> Binding the same instance back to <see cref="DataGrid.ColumnOrder"/> is recognized by reference.
/// </summary>
public sealed class DataGridColumnOrderView : IReadOnlyList<int>
{
    private int[] _order = [];
    private int _count;

    /// <inheritdoc />
    public int Count => _count;

    /// <inheritdoc />
    public int this[int index] =>
        (uint)index < (uint)_count ? _order[index] : throw new ArgumentOutOfRangeException(nameof(index));

    /// <summary>Returns a struct enumerator (0 B GC).</summary>
    public Enumerator GetEnumerator() => new(this);

    IEnumerator<int> IEnumerable<int>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    internal void Bind(int[] order, int count)
    {
        _order = order;
        _count = count;
    }

    /// <summary>Allocation-free enumerator.</summary>
    public struct Enumerator : IEnumerator<int>
    {
        private readonly DataGridColumnOrderView _owner;
        private int _index;

        internal Enumerator(DataGridColumnOrderView owner)
        {
            _owner = owner;
            _index = -1;
        }

        /// <inheritdoc />
        public readonly int Current => _owner._order[_index];

        readonly object IEnumerator.Current => Current;

        /// <inheritdoc />
        public bool MoveNext() => ++_index < _owner._count;

        /// <inheritdoc />
        public void Reset() => _index = -1;

        /// <inheritdoc />
        public readonly void Dispose()
        {
        }
    }
}
