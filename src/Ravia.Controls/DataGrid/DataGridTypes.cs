namespace Ravia.Controls;

/// <summary>
/// Zero-GC cell text provider interface implemented by pages or view models to supply plain text
/// for <see cref="DataGrid"/> TSV clipboard export (<c>Cmd/Ctrl+C</c>) without per-render delegate allocations.
/// </summary>
public interface IDataGridCellTextProvider
{
    /// <summary>Returns the plain-text value for data cell (<paramref name="rowIndex"/>, <paramref name="columnIndex"/>).</summary>
    string? GetCellText(int rowIndex, int columnIndex);
}

/// <summary>Selection behavior mode for <see cref="DataGrid"/>.</summary>
public enum DataGridSelectionMode : byte
{
    /// <summary>Cell selection is disabled.</summary>
    None = 0,

    /// <summary>Only a single cell may be selected at a time.</summary>
    SingleCell = 1,

    /// <summary>Rectangular multi-cell range selection (drag, <c>Shift+Click</c>, <c>Shift+Arrow</c>, header clicks, <c>Cmd/Ctrl+A</c>).</summary>
    CellRange = 2,
}

/// <summary>Structural quadrant within a <see cref="DataGrid"/>.</summary>
public enum DataGridRegion : byte
{
    /// <summary>Scrollable 2D data cell body (<c>0..RowCount-1 × 0..ColumnCount-1</c>).</summary>
    Body = 0,

    /// <summary>Sticky top column header strip (<c>0..ColumnCount-1</c>).</summary>
    ColumnHeader = 1,

    /// <summary>Sticky left row header gutter (<c>0..RowCount-1</c>, visible when <see cref="DataGrid.RowHeaderWidth"/> &gt; 0).</summary>
    RowHeader = 2,

    /// <summary>Sticky top-left corner cell above the row header gutter.</summary>
    Corner = 3,
}

/// <summary>Zero-based (<see cref="RowIndex"/>, <see cref="ColumnIndex"/>) data cell coordinate inside <see cref="DataGrid"/>.</summary>
/// <param name="RowIndex">Zero-based row index (<c>-1</c> when invalid/empty).</param>
/// <param name="ColumnIndex">Zero-based data column index (<c>-1</c> when invalid/empty).</param>
public readonly record struct DataGridCell(int RowIndex, int ColumnIndex)
{
    /// <summary>Sentinel empty cell coordinate (<c>-1, -1</c>).</summary>
    public static DataGridCell None => new(-1, -1);

    /// <summary>True when both <see cref="RowIndex"/> and <see cref="ColumnIndex"/> are non-negative.</summary>
    public bool IsValid => RowIndex >= 0 && ColumnIndex >= 0;
}

/// <summary>
/// Rectangular cell selection range inside <see cref="DataGrid"/> defined by its
/// <see cref="Anchor"/> cell (selection start) and <see cref="Active"/> cell (cursor / focus corner).
/// </summary>
/// <remarks>
/// Both corners are <b>data</b> cell identities (row/column indices into the app's data). When the grid displays a
/// permutation (sorting via <see cref="DataGrid.RowComparer"/> or user column reordering), the selected set is the
/// <b>display-space</b> rectangle spanned by the corners' current display positions; query it with
/// <see cref="DataGrid.IsCellSelected"/> or <see cref="DataGridCellContext.IsSelected"/>. <see cref="MinRow"/>,
/// <see cref="MaxRow"/>, <see cref="MinColumn"/>, <see cref="MaxColumn"/>, <see cref="Contains"/>,
/// <see cref="IntersectsRow"/> and <see cref="IntersectsColumn"/> describe that set only under identity order.
/// </remarks>
/// <param name="Anchor">Starting corner of the selection range.</param>
/// <param name="Active">Active / moving corner of the selection range.</param>
public readonly record struct DataGridCellRange(DataGridCell Anchor, DataGridCell Active)
{
    /// <summary>Empty (unselected) range.</summary>
    public static DataGridCellRange Empty => new(DataGridCell.None, DataGridCell.None);

    /// <summary>Creates a single-cell selection at (<paramref name="rowIndex"/>, <paramref name="columnIndex"/>).</summary>
    public static DataGridCellRange Single(int rowIndex, int columnIndex)
    {
        var cell = new DataGridCell(rowIndex, columnIndex);
        return new DataGridCellRange(cell, cell);
    }

    /// <summary>True when either corner is invalid.</summary>
    public bool IsEmpty => !Anchor.IsValid || !Active.IsValid;

    /// <summary>Minimum inclusive row index in this range (<c>-1</c> when empty).</summary>
    public int MinRow => IsEmpty ? -1 : Math.Min(Anchor.RowIndex, Active.RowIndex);

    /// <summary>Maximum inclusive row index in this range (<c>-1</c> when empty).</summary>
    public int MaxRow => IsEmpty ? -1 : Math.Max(Anchor.RowIndex, Active.RowIndex);

    /// <summary>Minimum inclusive column index in this range (<c>-1</c> when empty).</summary>
    public int MinColumn => IsEmpty ? -1 : Math.Min(Anchor.ColumnIndex, Active.ColumnIndex);

    /// <summary>Maximum inclusive column index in this range (<c>-1</c> when empty).</summary>
    public int MaxColumn => IsEmpty ? -1 : Math.Max(Anchor.ColumnIndex, Active.ColumnIndex);

    /// <summary>Number of rows spanned by this range (<c>0</c> when empty).</summary>
    public int RowSpan => IsEmpty ? 0 : (MaxRow - MinRow) + 1;

    /// <summary>Number of columns spanned by this range (<c>0</c> when empty).</summary>
    public int ColumnSpan => IsEmpty ? 0 : (MaxColumn - MinColumn) + 1;

    /// <summary>Returns <c>true</c> when (<paramref name="rowIndex"/>, <paramref name="columnIndex"/>) lies inside this range.</summary>
    public bool Contains(int rowIndex, int columnIndex) =>
        !IsEmpty &&
        rowIndex >= MinRow &&
        rowIndex <= MaxRow &&
        columnIndex >= MinColumn &&
        columnIndex <= MaxColumn;

    /// <summary>Returns <c>true</c> when any cell in <paramref name="rowIndex"/> belongs to this range.</summary>
    public bool IntersectsRow(int rowIndex) => !IsEmpty && rowIndex >= MinRow && rowIndex <= MaxRow;

    /// <summary>Returns <c>true</c> when any cell in <paramref name="columnIndex"/> belongs to this range.</summary>
    public bool IntersectsColumn(int columnIndex) => !IsEmpty && columnIndex >= MinColumn && columnIndex <= MaxColumn;
}

/// <summary>Zero-GC context passed to <see cref="DataGrid.CellTemplate"/>.</summary>
/// <param name="RowIndex">Zero-based data row index.</param>
/// <param name="ColumnIndex">Zero-based data column index.</param>
/// <param name="IsSelected">True when this cell falls within the current (display-space) selection rectangle.</param>
/// <param name="IsActiveCell">True when this cell is the active cursor cell of the selection.</param>
public readonly record struct DataGridCellContext(
    int RowIndex,
    int ColumnIndex,
    bool IsSelected,
    bool IsActiveCell)
{
    /// <summary>Zero-based display (visual) row position of this cell (equals <see cref="RowIndex"/> under identity order).</summary>
    public int DisplayRowIndex { get; init; }

    /// <summary>Zero-based display (visual) column position of this cell (equals <see cref="ColumnIndex"/> under identity order).</summary>
    public int DisplayColumnIndex { get; init; }

    /// <summary>
    /// Equality over the positional members only (pre-C3b semantics): the init-only <see cref="DisplayRowIndex"/> /
    /// <see cref="DisplayColumnIndex"/> are derived from the data identity and the current permutation and do not participate.
    /// </summary>
    public bool Equals(DataGridCellContext other) =>
        RowIndex == other.RowIndex && ColumnIndex == other.ColumnIndex && IsSelected == other.IsSelected && IsActiveCell == other.IsActiveCell;

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(RowIndex, ColumnIndex, IsSelected, IsActiveCell);
}

/// <summary>Zero-GC context passed to <see cref="DataGrid.ColumnHeaderTemplate"/>, <see cref="DataGrid.RowHeaderTemplate"/>, and <see cref="DataGrid.CornerTemplate"/>.</summary>
/// <param name="RowIndex">Zero-based row index for <see cref="DataGridRegion.RowHeader"/>, or <c>-1</c> otherwise.</param>
/// <param name="ColumnIndex">Zero-based column index for <see cref="DataGridRegion.ColumnHeader"/>, or <c>-1</c> otherwise.</param>
/// <param name="Region">Header quadrant being rendered.</param>
/// <param name="IsHighlighted">True when the active selection intersects this row or column header.</param>
public readonly record struct DataGridHeaderContext(
    int RowIndex,
    int ColumnIndex,
    DataGridRegion Region,
    bool IsHighlighted)
{
    /// <summary>Zero-based display position of this header (row or column; equals the data index under identity order).</summary>
    public int DisplayIndex { get; init; }

    /// <summary>Sort direction of this column header (<see cref="DataGridSortDirection.None"/> when unsorted or not a column header).</summary>
    public DataGridSortDirection SortDirection { get; init; }

    /// <summary>1-based sort priority of this column header (<c>0</c> when unsorted).</summary>
    public int SortPriority { get; init; }

    /// <summary>
    /// Equality over the positional members plus <see cref="SortDirection"/> and <see cref="SortPriority"/> (independent
    /// state a header renders, so a memoized header refreshes after a sort change); the derived
    /// <see cref="DisplayIndex"/> does not participate.
    /// </summary>
    public bool Equals(DataGridHeaderContext other) =>
        RowIndex == other.RowIndex &&
        ColumnIndex == other.ColumnIndex &&
        Region == other.Region &&
        IsHighlighted == other.IsHighlighted &&
        SortDirection == other.SortDirection &&
        SortPriority == other.SortPriority;

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(RowIndex, ColumnIndex, Region, IsHighlighted, SortDirection, SortPriority);
}

/// <summary>Zero-GC payload emitted by <see cref="DataGrid.OnCellClick"/> and <see cref="DataGrid.OnCellDoubleClick"/>.</summary>
/// <param name="RowIndex">Zero-based data row index.</param>
/// <param name="ColumnIndex">Zero-based data column index.</param>
/// <param name="Modifiers">Keyboard modifier keys held during the event.</param>
public readonly record struct DataGridCellEvent(
    int RowIndex,
    int ColumnIndex,
    KeyModifiers Modifiers)
{
    /// <summary>Zero-based display (visual) row position of the cell (equals <see cref="RowIndex"/> under identity order).</summary>
    public int DisplayRowIndex { get; init; }

    /// <summary>Zero-based display (visual) column position of the cell (equals <see cref="ColumnIndex"/> under identity order).</summary>
    public int DisplayColumnIndex { get; init; }

    /// <summary>
    /// Equality over the positional members only (pre-C3b semantics): the init-only <see cref="DisplayRowIndex"/> /
    /// <see cref="DisplayColumnIndex"/> are derived from the data identity and the current permutation and do not participate.
    /// </summary>
    public bool Equals(DataGridCellEvent other) =>
        RowIndex == other.RowIndex && ColumnIndex == other.ColumnIndex && Modifiers == other.Modifiers;

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(RowIndex, ColumnIndex, Modifiers);
}

/// <summary>
/// Zero-GC payload emitted by <see cref="DataGrid.OnContextMenu"/> with viewport coordinates directly
/// consumable by <see cref="OverlayController.ShowContextMenuAsync"/>.
/// </summary>
/// <param name="Region">Grid quadrant right-clicked by the user.</param>
/// <param name="RowIndex">Target row index (<c>-1</c> for column headers or corner).</param>
/// <param name="ColumnIndex">Target column index (<c>-1</c> for row headers or corner).</param>
/// <param name="Selection">Active selection range after context-menu target normalization.</param>
/// <param name="PointerX">Logical viewport X coordinate of the secondary click.</param>
/// <param name="PointerY">Logical viewport Y coordinate of the secondary click.</param>
public readonly record struct DataGridContextMenuEvent(
    DataGridRegion Region,
    int RowIndex,
    int ColumnIndex,
    DataGridCellRange Selection,
    float PointerX,
    float PointerY);
