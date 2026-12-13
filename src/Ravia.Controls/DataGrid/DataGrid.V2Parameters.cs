namespace Ravia.Controls;

/// <summary>
/// <c>&lt;DataGrid&gt;</c> v2 parameters (C3b): sorting, column resize / reorder, variable row heights and inline
/// editing, plus the D10 data↔display index mappings.
/// </summary>
/// <remarks>
/// <para><b>Index contract (D10).</b> Every index the grid exposes or accepts is a <b>data</b> index (cells, selection
/// corners, contexts, events, providers, <see cref="ColumnWidths"/>, <see cref="BeginEdit"/>, <see cref="SetSort"/>).
/// Display positions appear only in the <c>Display*</c> init properties and in <see cref="GetDataRowIndex"/>,
/// <see cref="GetDisplayRowIndex"/>, <see cref="GetDataColumnIndex"/> and <see cref="GetDisplayColumnIndex"/>.</para>
/// <para><b>LTR-only.</b> In C3b the grid always lays out left-to-right, also under RTL layout direction.</para>
/// </remarks>
public sealed partial class DataGrid
{
    /// <summary>Header-click sorting behavior (default <see cref="DataGridSortMode.None"/>: header clicks select the column).</summary>
    [Parameter]
    public DataGridSortMode SortMode { get; set; }

    /// <summary>Maximum number of simultaneous sort columns in <see cref="DataGridSortMode.Multiple"/> (default <c>3</c>, capped at 8).</summary>
    [Parameter]
    public int MaxSortColumns { get; set; } = 3;

    /// <summary>
    /// Bindable sort descriptors (supports <c>@bind-SortDescriptors</c>). The grid raises
    /// <see cref="SortDescriptorsChanged"/> with a grid-owned, reused <see cref="DataGridSortState"/>
    /// (<b>copy it if retained</b>); binding that instance back is a no-op.
    /// </summary>
    [Parameter]
    public IReadOnlyList<DataGridSortDescriptor>? SortDescriptors { get; set; }

    /// <summary>Zero-GC callback invoked with the grid-owned sort state after a header click or <see cref="SetSort"/>.</summary>
    [Parameter]
    public RaviaCallback<IReadOnlyList<DataGridSortDescriptor>> SortDescriptorsChanged { get; set; }

    /// <summary>
    /// Optional row comparer: when set and descriptors exist the grid shows a sorted display permutation (O(N log N) per
    /// change; ~12 B per row). Leave <c>null</c> to sort the data yourself (remote / very large data).
    /// </summary>
    [Parameter]
    public IDataGridRowComparer? RowComparer { get; set; }

    /// <summary>
    /// App-owned data version. <b>Bump it after <see cref="OnCellEdit"/> or any data mutation that keeps
    /// <see cref="RowCount"/> unchanged</b> so the sorted permutation is rebuilt (the active cell and selection follow
    /// their records).
    /// </summary>
    [Parameter]
    public int SortVersion { get; set; }

    /// <summary>Optional predicate deciding whether data column <c>c</c> participates in header-click sorting.</summary>
    [Parameter]
    public Func<int, bool>? IsColumnSortable { get; set; }

    /// <summary>Enables column-edge resizing (±4 pt pointer / ±12 pt touch zones), <c>Alt+Shift+←/→</c> and double-click auto-fit.</summary>
    [Parameter]
    public bool CanResizeColumns { get; set; }

    /// <summary>Minimum interactive column width in points (default <c>48</c>).</summary>
    [Parameter]
    public float MinColumnWidth { get; set; } = 48f;

    /// <summary>Maximum interactive column width in points (default <c>960</c>).</summary>
    [Parameter]
    public float MaxColumnWidth { get; set; } = 960f;

    /// <summary>Zero-GC callback invoked while a column is resized (<see cref="DataGridColumnResizeEvent.IsFinal"/> on release).</summary>
    [Parameter]
    public RaviaCallback<DataGridColumnResizeEvent> OnColumnResize { get; set; }

    /// <summary>Enables header drag-to-reorder and <c>Ctrl/Cmd+Alt+←/→</c> column moves.</summary>
    [Parameter]
    public bool CanReorderColumns { get; set; }

    /// <summary>
    /// Bindable display→data column order (supports <c>@bind-ColumnOrder</c>). The grid raises
    /// <see cref="ColumnOrderChanged"/> with a grid-owned, reused <see cref="DataGridColumnOrderView"/>
    /// (<b>copy it if retained</b>); binding that instance back is a no-op.
    /// </summary>
    [Parameter]
    public IReadOnlyList<int>? ColumnOrder { get; set; }

    /// <summary>Zero-GC callback invoked with the grid-owned column order after a reorder.</summary>
    [Parameter]
    public RaviaCallback<IReadOnlyList<int>> ColumnOrderChanged { get; set; }

    /// <summary>Zero-GC callback invoked after a column moved.</summary>
    [Parameter]
    public RaviaCallback<DataGridColumnReorderEvent> OnColumnReorder { get; set; }

    /// <summary>Row height strategy (default <see cref="DataGridRowHeightMode.Fixed"/>).</summary>
    [Parameter]
    public DataGridRowHeightMode RowHeightMode { get; set; }

    /// <summary>Per-row height provider for <see cref="DataGridRowHeightMode.Provided"/> (bump <see cref="RowHeightVersion"/> when heights change).</summary>
    [Parameter]
    public IDataGridRowHeightProvider? RowHeightProvider { get; set; }

    /// <summary>Estimated (and minimum) row height for <see cref="DataGridRowHeightMode.Measured"/> (default <c>36</c>).</summary>
    [Parameter]
    public float EstimatedRowHeight { get; set; } = 36f;

    /// <summary>
    /// App-owned version; bump it to re-query provided heights or discard measured heights (all rows, O(N)). The cache is
    /// keyed by data row, so bump it after inserting / deleting rows (re-keying). A single changed row only needs
    /// <see cref="InvalidateRowHeight"/>; edited rows and column width / order / visible-range changes are invalidated
    /// automatically.
    /// </summary>
    [Parameter]
    public int RowHeightVersion { get; set; }

    /// <summary>Maximum number of new rows measured per frame in <see cref="DataGridRowHeightMode.Measured"/> (default <c>24</c>).</summary>
    [Parameter]
    public int MaxRowMeasurementsPerFrame { get; set; } = 24;

    /// <summary>Gestures opening the inline cell editor (default <see cref="DataGridEditTrigger.None"/>).</summary>
    [Parameter]
    public DataGridEditTrigger EditTriggers { get; set; }

    /// <summary>Optional custom editor rendered inside the editor overlay (call <see cref="CommitEdit(string)"/> / <see cref="CancelEdit"/>).</summary>
    [Parameter]
    public RenderFragment<DataGridEditorContext> EditorTemplate { get; set; }

    /// <summary>Zero-GC callback invoked with the committed text (bump <see cref="SortVersion"/> after applying it to sorted data).</summary>
    [Parameter]
    public RaviaCallback<DataGridCellEditEvent> OnCellEdit { get; set; }

    /// <summary>Optional validator; a non-<c>null</c> result keeps the editor open with that error message.</summary>
    [Parameter]
    public Func<DataGridCellEditEvent, string?>? ValidateCellEdit { get; set; }

    /// <summary>Optional predicate deciding whether data cell (row, column) can be edited.</summary>
    [Parameter]
    public Func<int, int, bool>? IsCellEditable { get; set; }

    /// <summary>When <c>true</c> (default), a pointer press outside the editor commits; otherwise it cancels.</summary>
    [Parameter]
    public bool CommitOnClickOutside { get; set; } = true;

    /// <summary>Returns the data row shown at display row <paramref name="displayRow"/>.</summary>
    public int GetDataRowIndex(int displayRow)
    {
        EnsurePermutationsForQuery();
        return DataRowAt(displayRow);
    }

    /// <summary>Returns the display row of data row <paramref name="dataRow"/>.</summary>
    public int GetDisplayRowIndex(int dataRow)
    {
        EnsurePermutationsForQuery();
        return DisplayRowOf(dataRow);
    }

    /// <summary>Returns the data column shown at display column <paramref name="displayColumn"/>.</summary>
    public int GetDataColumnIndex(int displayColumn)
    {
        EnsurePermutationsForQuery();
        return DataColAt(displayColumn);
    }

    /// <summary>Returns the display column of data column <paramref name="dataColumn"/>.</summary>
    public int GetDisplayColumnIndex(int dataColumn)
    {
        EnsurePermutationsForQuery();
        return DisplayColOf(dataColumn);
    }

    /// <summary>Sets (or with <paramref name="append"/> adds / updates / removes) the sort of data column <paramref name="dataColumn"/>.</summary>
    public void SetSort(int dataColumn, DataGridSortDirection direction, bool append = false)
    {
        if ((uint)dataColumn >= (uint)SafeColumnCount)
        {
            return;
        }

        SetSortCore(dataColumn, direction, append);
    }

    /// <summary>
    /// Auto-sizes data column <paramref name="dataColumn"/> to its widest <b>visible</b> cell / header over two frames
    /// (clamped to <see cref="MinColumnWidth"/>..<see cref="MaxColumnWidth"/>).
    /// </summary>
    public void AutoFitColumn(int dataColumn)
    {
        if ((uint)dataColumn >= (uint)SafeColumnCount)
        {
            return;
        }

        _autoFitDataCol = dataColumn;
        _autoFitPhase = 1;
        _autoFitWaitFrames = 0;
        StateHasChanged();
    }
}
