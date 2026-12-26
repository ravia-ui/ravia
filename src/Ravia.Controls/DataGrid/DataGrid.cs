using System.Text;

namespace Ravia.Controls;

/// <summary>
/// 2D virtualized sticky-header data grid (<c>O(visible rows × visible cols)</c> nodes, <c>0 B</c>
/// steady-state GC) with a sticky top column-header strip, optional sticky left row-header gutter
/// (<see cref="RowHeaderWidth"/>), rectangular cell range selection, keyboard navigation,
/// <c>Cmd/Ctrl+C</c> TSV clipboard copy, demand-driven edge auto-scroll, and right-click context menus.
/// </summary>
/// <remarks>
/// Named style parts (<c>@part header</c>, <c>@part row</c>, <c>@part cell</c>) are resolved once per frame
/// in the idle condition for O(1) virtualized grid performance: interactive state selectors (<c>hover:</c>,
/// <c>focus:</c>, <c>active:</c>) on these parts are intentionally not evaluated per cell. Typography
/// utilities (<c>text-*</c>, <c>font-*</c>) on <c>@part header</c> and <c>@part cell</c> are ignored because
/// caller-supplied <see cref="ColumnHeaderTemplate"/>, <see cref="RowHeaderTemplate"/>, and
/// <see cref="CellTemplate"/> fragments own text rendering. Horizontal borders on <c>@part row</c> are
/// neutralized so body cells stay aligned with sticky column headers.
/// </remarks>
[RaviaStyleTarget("DataGrid")]
[RaviaStylePart("header")]
[RaviaStylePart("row")]
[RaviaStylePart("cell")]
public sealed partial class DataGrid : RaviaComponent, IShortcutHandler
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.DataGrid;

    private const uint GridRootKey = 0x4447_5254u; // 'DGRT'
    private const uint BodyScrollKey = 0x4447_5343u; // 'DGSC'
    private const uint BodySurfaceKey = 0x4447_4253u; // 'DGBS'
    private const uint CornerKey = 0x4447_434Eu; // 'DGCN'
    private const uint ColHeaderBarKey = 0x4447_4348u; // 'DGCH'
    private const uint RowHeaderBarKey = 0x4447_5248u; // 'DGRH'

    private const ushort BodySlotId = 1;
    private const ushort CornerSlotId = 2;
    private const ushort ColHeaderSlotId = 3;
    private const ushort RowHeaderSlotId = 4;
    private const ushort RootSlotId = 5;

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private LayoutBox _settledBodyBox;
    private DataGridCellRange _selection = DataGridCellRange.Empty;
    private DataGridCellRange _lastBoundSelection = DataGridCellRange.Empty;
    private bool _hasBoundSelection;

    private bool _isDragSelecting;
    private bool _didDragMove;
    private float _dragStartPointerX;
    private float _dragStartPointerY;
    private float _lastDragPointerX;
    private float _lastDragPointerY;
    private DataGridCell _lastTappedCell = DataGridCell.None;
    private float _lastRenderedScrollX;
    private float _lastRenderedScrollY;
    private float _lastRenderedBodyVpW;
    private float _lastRenderedBodyVpH;
    private StringBuilder? _tsvBuilder;

    /// <summary>Total number of data rows (<c>0..RowCount-1</c>).</summary>
    [Parameter]
    public int RowCount { get; set; }

    /// <summary>Total number of data columns (<c>0..ColumnCount-1</c>).</summary>
    [Parameter]
    public int ColumnCount { get; set; }

    /// <summary>
    /// Width in logical points of the optional sticky left row-header gutter (outside <c>0..ColumnCount-1</c>).
    /// Set to <c>0</c> (default) to omit the row-header gutter.
    /// </summary>
    [Parameter]
    public float RowHeaderWidth { get; set; }

    /// <summary>When <c>true</c> (default), renders the sticky top column-header row.</summary>
    [Parameter]
    public bool ShowColumnHeaders { get; set; } = true;

    /// <summary>Height in logical points of the sticky top column-header row (default <c>36</c>).</summary>
    [Parameter]
    public float HeaderHeight { get; set; } = 36f;

    /// <summary>Uniform height in logical points of each data row (default <c>36</c>).</summary>
    [Parameter]
    public float RowHeight { get; set; } = 36f;

    /// <summary>Default column width in logical points when <see cref="ColumnWidths"/> does not specify a column (default <c>120</c>).</summary>
    [Parameter]
    public float DefaultColumnWidth { get; set; } = 120f;

    /// <summary>Optional per-column width overrides indexed <c>0..ColumnCount-1</c> (iterated via indexed <c>for</c> loops, 0 B GC).</summary>
    [Parameter]
    public IReadOnlyList<float>? ColumnWidths { get; set; }

    /// <summary>Extra rows rendered above and below the visible viewport (default <c>2</c>).</summary>
    [Parameter]
    public int OverscanRows { get; set; } = 2;

    /// <summary>Extra columns rendered left and right of the visible viewport (default <c>1</c>).</summary>
    [Parameter]
    public int OverscanColumns { get; set; } = 1;

    /// <summary>Cell selection mode (default <see cref="DataGridSelectionMode.CellRange"/>).</summary>
    [Parameter]
    public DataGridSelectionMode SelectionMode { get; set; } = DataGridSelectionMode.CellRange;

    /// <summary>Current cell selection range (supports two-way <c>@bind-Selection</c>).</summary>
    [Parameter]
    public DataGridCellRange Selection { get; set; } = DataGridCellRange.Empty;

    /// <summary>Zero-GC callback invoked whenever the cell selection changes.</summary>
    [Parameter]
    public RaviaCallback<DataGridCellRange> SelectionChanged { get; set; }

    /// <summary>Zero-GC TSV cell text provider used by <c>Cmd/Ctrl+C</c> and <see cref="FormatSelectionAsTsv"/>.</summary>
    [Parameter]
    public IDataGridCellTextProvider? CellTextProvider { get; set; }

    /// <summary>Template rendering each visible data cell (<c>0..RowCount-1 × 0..ColumnCount-1</c>).</summary>
    [Parameter]
    public RenderFragment<DataGridCellContext> CellTemplate { get; set; }

    /// <summary>Template rendering each visible sticky column header (<c>0..ColumnCount-1</c>).</summary>
    [Parameter]
    public RenderFragment<DataGridHeaderContext> ColumnHeaderTemplate { get; set; }

    /// <summary>Template rendering each visible sticky row header (<c>0..RowCount-1</c>) when <see cref="RowHeaderWidth"/> &gt; 0.</summary>
    [Parameter]
    public RenderFragment<DataGridHeaderContext> RowHeaderTemplate { get; set; }

    /// <summary>Template rendering the sticky top-left corner cell when <see cref="RowHeaderWidth"/> &gt; 0 and <see cref="ShowColumnHeaders"/> is <c>true</c>.</summary>
    [Parameter]
    public RenderFragment<DataGridHeaderContext> CornerTemplate { get; set; }

    /// <summary>Zero-GC callback invoked when a body cell is clicked or activated via <c>Enter</c>/<c>Space</c>.</summary>
    [Parameter]
    public RaviaCallback<DataGridCellEvent> OnCellClick { get; set; }

    /// <summary>Zero-GC callback invoked when a body cell is double-clicked or double-tapped without dragging.</summary>
    [Parameter]
    public RaviaCallback<DataGridCellEvent> OnCellDoubleClick { get; set; }

    /// <summary>Zero-GC callback invoked on right-click / secondary press over any grid quadrant.</summary>
    [Parameter]
    public RaviaCallback<DataGridContextMenuEvent> OnContextMenu { get; set; }

    /// <summary>Zero-GC callback invoked after <c>Cmd/Ctrl+C</c> copies the selected range as TSV.</summary>
    [Parameter]
    public RaviaCallback<DataGridCellRange> OnCopy { get; set; }

    /// <summary>When <c>true</c> (default), draws subtle 1 pt structural cell gridlines.</summary>
    [Parameter]
    public bool ShowGridLines { get; set; } = true;

    /// <summary>When <c>true</c> (default), renders 2D scrollbars strictly inside the scrollable body quadrant.</summary>
    [Parameter]
    public bool ShowScrollbars { get; set; } = true;

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride? Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>DataGrid.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>Optional accessibility label for assistive technologies.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Effective current selection range (clamped to valid grid bounds).</summary>
    public DataGridCellRange CurrentSelection => _selection;

    private int SafeRowCount => Math.Max(0, RowCount);

    private int SafeColumnCount => Math.Max(0, ColumnCount);

    private float SafeRowHeight => float.IsFinite(RowHeight) && RowHeight >= MinCellDimensionPt ? RowHeight : 36f;

    private float SafeHeaderHeight =>
        ShowColumnHeaders && float.IsFinite(HeaderHeight) && HeaderHeight >= MinCellDimensionPt
            ? HeaderHeight
            : 0f;

    private float SafeRowHeaderWidth =>
        float.IsFinite(RowHeaderWidth) && RowHeaderWidth >= MinCellDimensionPt
            ? RowHeaderWidth
            : 0f;

    private float SafeDefaultColumnWidth =>
        float.IsFinite(DefaultColumnWidth) && DefaultColumnWidth >= MinCellDimensionPt
            ? DefaultColumnWidth
            : 120f;

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out ViewportInfo next) && !_viewport.Equals(next))
        {
            _viewport = next;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        SyncBoundSortDescriptors();
        CommitEditOnSortVersionChange();
        if (_editing && ((uint)_editDataRow >= (uint)SafeRowCount || (uint)_editDataCol >= (uint)SafeColumnCount))
        {
            CloseEditor();
        }

        if (!_hasBoundSelection || Selection != _lastBoundSelection)
        {
            _lastBoundSelection = Selection;
            _hasBoundSelection = true;
            _selection = ClampSelection(Selection);
        }
        else
        {
            _selection = ClampSelection(_selection);
        }

        if (SafeColumnCount > 0)
        {
            EnsureColumnOrder(SafeColumnCount);
        }

        UpdateSelectionExtentFlags();
    }

    /// <inheritdoc />
    public override bool AcceptsContextMenu(int slotId) =>
        OnContextMenu.HasValue &&
        slotId is BodySlotId or CornerSlotId or ColHeaderSlotId or RowHeaderSlotId;

    /// <inheritdoc />
    public override void OnUnmount()
    {
        StopDragAutoScroll();
        CloseEditor();
    }

    /// <summary>Selects every cell in <c>0..RowCount-1 × 0..ColumnCount-1</c> when <see cref="SelectionMode"/> is <see cref="DataGridSelectionMode.CellRange"/>.</summary>
    public void SelectAll()
    {
        int rows = SafeRowCount;
        int cols = SafeColumnCount;
        if (SelectionMode != DataGridSelectionMode.CellRange || rows == 0 || cols == 0)
        {
            return;
        }

        EnsurePermutationsForQuery();
        ApplySelection(FromDisplay(0, 0, rows - 1, cols - 1));
    }

    /// <summary>Clears the current selection range.</summary>
    public void ClearSelection()
    {
        ApplySelection(DataGridCellRange.Empty);
    }

    /// <summary>Scrolls the body viewport minimally so data cell (<paramref name="rowIndex"/>, <paramref name="columnIndex"/>) is fully visible.</summary>
    public void ScrollCellIntoView(int rowIndex, int columnIndex)
    {
        int rows = SafeRowCount;
        int cols = SafeColumnCount;
        if (rows == 0 || cols == 0)
        {
            return;
        }

        EnsureColumnPrefixSums(cols, SafeDefaultColumnWidth, ColumnWidths);
        EnsurePermutationsForQuery();
        EnsureRowLayout(rows);
        int clampedRow = DisplayRowOf(Math.Clamp(rowIndex, 0, rows - 1));
        int clampedCol = DisplayColOf(Math.Clamp(columnIndex, 0, cols - 1));

        float scrollX = _lastRenderedScrollX;
        float scrollY = _lastRenderedScrollY;
        float vpW = _lastRenderedBodyVpW;
        float vpH = _lastRenderedBodyVpH;
        if (TryGetScrollMetrics(BodyScrollKey, out float ox, out float oy, out float vw, out float vh, out _, out _))
        {
            scrollX = ox;
            scrollY = oy;
            if (vw > 0f) vpW = vw;
            if (vh > 0f) vpH = vh;
        }

        ComputeScrollIntoView(clampedRow, clampedCol, scrollX, scrollY, vpW, vpH, out float nextX, out float nextY);
        if (MathF.Abs(nextX - scrollX) > 0.01f || MathF.Abs(nextY - scrollY) > 0.01f)
        {
            SetScrollOffset(BodyScrollKey, nextX, nextY);
        }
    }

    private static void AppendSanitizedTsvCell(StringBuilder sb, string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch == '\t' || ch == '\r' || ch == '\n')
            {
                sb.Append(' ');
            }
            else
            {
                sb.Append(ch);
            }
        }
    }

    private DataGridCellRange ClampSelection(DataGridCellRange range)
    {
        int rows = SafeRowCount;
        int cols = SafeColumnCount;
        if (range.IsEmpty || rows == 0 || cols == 0 || SelectionMode == DataGridSelectionMode.None)
        {
            return DataGridCellRange.Empty;
        }

        var anchor = new DataGridCell(
            Math.Clamp(range.Anchor.RowIndex, 0, rows - 1),
            Math.Clamp(range.Anchor.ColumnIndex, 0, cols - 1));
        var active = new DataGridCell(
            Math.Clamp(range.Active.RowIndex, 0, rows - 1),
            Math.Clamp(range.Active.ColumnIndex, 0, cols - 1));
        return SelectionMode == DataGridSelectionMode.SingleCell
            ? new DataGridCellRange(active, active)
            : new DataGridCellRange(anchor, active);
    }

    private void ApplySelection(DataGridCellRange next)
    {
        DataGridCellRange clamped = ClampSelection(next);
        if (clamped == _selection)
        {
            return;
        }

        _selection = clamped;
        UpdateSelectionExtentFlags();
        SelectionChanged.Invoke(clamped);
        StateHasChanged();
    }
}
