using System.Globalization;
using System.Text;
using Ravia.Controls;

namespace Ravia.Tests;

/// <summary>Shared <c>&lt;DataGrid&gt;</c> v2 test scene (sorting, resize/reorder, row heights, editing).</summary>
internal sealed class GridV2Scene : RaviaComponent, IDataGridRowComparer, IDataGridCellTextProvider, IDataGridRowHeightProvider
{
    public const float GridHeight = 300f;

    private static readonly string[] s_numbers = Enumerable.Range(0, 1000).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray();

    private int[][] _data;
    private Func<DataGridCellEditEvent, string?>? _validate;
    private byte[][] _colNames;

    public GridV2Scene(int rows, int cols, int capacityRows = 0)
    {
        Rows = rows;
        Cols = cols;
        _data = Build(Math.Max(rows, capacityRows), cols);
        _colNames = new byte[cols][];
        for (int c = 0; c < cols; c++)
        {
            _colNames[c] = Encoding.UTF8.GetBytes($"D{c}");
        }
    }

    public int Rows { get; set; }
    public int Cols { get; }
    public DataGridSortMode SortMode { get; set; } = DataGridSortMode.Multiple;
    public bool UseComparer { get; set; } = true;
    public bool ThrowOnCompare { get; set; }
    public int SortVersion { get; set; }
    public IReadOnlyList<DataGridSortDescriptor>? Sort { get; set; }
    public IReadOnlyList<int>? ColumnOrder { get; set; }
    public bool CanResize { get; set; } = true;
    public bool CanReorder { get; set; } = true;
    public float RowHeaderW { get; set; }
    public DataGridRowHeightMode HeightMode { get; set; }
    public int MeasuredColumn { get; set; } = -1;
    public int MeasureBudget { get; set; } = 24;
    public TextDirection Direction { get; set; } = TextDirection.Ltr;
    public float HeaderH { get; set; } = 36f;
    public DataGridEditTrigger EditTriggers { get; set; }
    public int NumericColumn { get; set; } = 3;
    public bool AutoFitBoxesInColumn1 { get; set; }
    public int CompareCount;
    public bool UseTemplateEditor { get; set; }
    public bool ExtremeCompare { get; set; }
    public bool RerenderOnEdit { get; set; }
    public int BoostRow { get; set; } = -1;
    public float MeasuredBoost { get; set; }
    public bool CallbackInRender;
    public int TemplateEditorRenders;

    public DataGrid? Grid { get; private set; }
    public List<DataGridCellEvent> Clicks { get; } = new(1024);
    public List<DataGridCellEvent> DoubleClicks { get; } = new(256);
    public List<DataGridColumnResizeEvent> Resizes { get; } = new(1024);
    public List<DataGridColumnReorderEvent> Reorders { get; } = new(256);
    public List<DataGridCellEditEvent> Edits { get; } = new(256);
    public int SortChanges;
    public DataGridCellRange Selection { get; set; } = DataGridCellRange.Empty;
    public DataGridCellContext LastTopLeftContext;

    public int Value(int row, int col) => _data[row][col];

    public void SetValue(int row, int col, int value) => _data[row][col] = value;

    public void Grow(int rows)
    {
        if (rows > _data.Length)
        {
            _data = Build(rows, Cols);
        }

        Rows = rows;
        StateHasChanged();
    }

    public void Rerender() => StateHasChanged();

    public int Compare(int dataRowA, int dataRowB, int dataColumnIndex)
    {
        CompareCount++;
        if (ThrowOnCompare)
        {
            throw new InvalidOperationException("comparer failure");
        }

        int c = _data[dataRowA][dataColumnIndex].CompareTo(_data[dataRowB][dataColumnIndex]);
        return ExtremeCompare && c != 0 ? (c < 0 ? int.MinValue : int.MaxValue) : c;
    }

    public string? GetCellText(int rowIndex, int columnIndex)
    {
        int v = _data[rowIndex][columnIndex];
        return (uint)v < (uint)s_numbers.Length ? s_numbers[v] : v.ToString(CultureInfo.InvariantCulture);
    }

    public float GetRowHeight(int dataRowIndex) => (dataRowIndex & 1) == 0 ? 32f : 64f;

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        using (b.PushDirection(Direction))
        {
            RenderGrid(ref b, selfId);
        }
    }

    private void RenderGrid(scoped ref FrameBuilder b, ComponentId selfId)
    {
        Style root = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f), Direction = FlexDirection.Column };
        _ = b.OpenCol(in root, selfId.Value, 1u);
        if (!b.TryGetChild(selfId, callSiteId: 10u, stableKey: 1u, out DataGrid? grid, out ComponentId gridId))
        {
            grid = new DataGrid();
            gridId = b.MountChild(selfId, callSiteId: 10u, stableKey: 1u, grid);
        }

        Grid = grid;
        grid.RowCount = Rows;
        grid.ColumnCount = Cols;
        grid.RowHeaderWidth = RowHeaderW;
        grid.HeaderHeight = HeaderH;
        grid.RowHeight = 36f;
        grid.DefaultColumnWidth = 100f;
        grid.SortMode = SortMode;
        grid.RowComparer = UseComparer ? this : null;
        grid.SortVersion = SortVersion;
        grid.SortDescriptors = Sort;
        grid.SortDescriptorsChanged = new RaviaCallback<IReadOnlyList<DataGridSortDescriptor>>(this, static (o, s) =>
        {
            var h = (GridV2Scene)o;
            h.Sort = s;
            h.SortChanges++;
        });
        grid.ColumnOrder = ColumnOrder;
        grid.ColumnOrderChanged = new RaviaCallback<IReadOnlyList<int>>(this, static (o, v) => ((GridV2Scene)o).ColumnOrder = v);
        grid.CanResizeColumns = CanResize;
        grid.CanReorderColumns = CanReorder;
        grid.OnColumnResize = new RaviaCallback<DataGridColumnResizeEvent>(this, static (o, e) => ((GridV2Scene)o).Resizes.Add(e));
        grid.OnColumnReorder = new RaviaCallback<DataGridColumnReorderEvent>(this, static (o, e) => ((GridV2Scene)o).Reorders.Add(e));
        grid.RowHeightMode = HeightMode;
        grid.RowHeightProvider = this;
        grid.EstimatedRowHeight = 36f;
        grid.MaxRowMeasurementsPerFrame = MeasureBudget;
        grid.EditTriggers = EditTriggers;
        grid.CellTextProvider = this;
        grid.ValidateCellEdit = _validate ??= ValidateEdit;
        grid.OnCellEdit = new RaviaCallback<DataGridCellEditEvent>(this, static (o, e) =>
        {
            var h = (GridV2Scene)o;
            h.Edits.Add(e);
            if (int.TryParse(e.NewText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
            {
                h._data[e.RowIndex][e.ColumnIndex] = v;
            }

            h.SortVersion++;
            h.CallbackInRender |= h.Grid!.IsInRenderForTest;
            if (h.RerenderOnEdit)
            {
                h.StateHasChanged();
            }
        });
        grid.Selection = Selection;
        grid.SelectionChanged = new RaviaCallback<DataGridCellRange>(this, static (o, r) =>
        {
            var h = (GridV2Scene)o;
            h.Selection = r;
            h.CallbackInRender |= h.Grid!.IsInRenderForTest;
        });
        grid.EditorTemplate = UseTemplateEditor
            ? new RenderFragment<DataGridEditorContext>(
                this,
                selfId,
                static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint scopeKey, in DataGridEditorContext ctx) =>
                {
                    ((GridV2Scene)owner).TemplateEditorRenders++;
                    _ = fb.Box(Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(30f) });
                })
            : default;
        grid.OnCellClick = new RaviaCallback<DataGridCellEvent>(this, static (o, e) => ((GridV2Scene)o).Clicks.Add(e));
        grid.OnCellDoubleClick = new RaviaCallback<DataGridCellEvent>(this, static (o, e) => ((GridV2Scene)o).DoubleClicks.Add(e));
        grid.AriaLabel = "V2 grid";
        grid.TestId = "v2-grid";
        Style fixedH = Style.Default with { Height = Dimension.Px(GridHeight), FlexGrow = 0f, FlexShrink = 0f };
        grid.Style = new StyleOverride(in fixedH, StyleOverrideMask.Height | StyleOverrideMask.FlexGrow | StyleOverrideMask.FlexShrink);
        grid.ColumnHeaderTemplate = new RenderFragment<DataGridHeaderContext>(
            this,
            selfId,
            static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint scopeKey, in DataGridHeaderContext ctx) =>
            {
                var h = (GridV2Scene)owner;
                if (h.AutoFitBoxesInColumn1 && ctx.ColumnIndex == 1)
                {
                    _ = fb.Box(Style.Default with { Width = Dimension.Px(20f), Height = Dimension.Px(12f), FlexShrink = 0f });
                    return;
                }

                _ = fb.Text(Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary), Padding = new Edges(0f, 4f, 0f, 4f) }, h._colNames[ctx.ColumnIndex]);
            });
        grid.CellTemplate = new RenderFragment<DataGridCellContext>(
            this,
            selfId,
            static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint scopeKey, in DataGridCellContext ctx) =>
            {
                var h = (GridV2Scene)owner;
                if (ctx.DisplayRowIndex == 0 && ctx.DisplayColumnIndex == 0)
                {
                    h.LastTopLeftContext = ctx;
                }

                if (h.AutoFitBoxesInColumn1 && ctx.ColumnIndex == 1)
                {
                    _ = fb.Box(Style.Default with { Width = Dimension.Px(50f + (3f * ctx.RowIndex)), Height = Dimension.Px(12f), FlexShrink = 0f });
                    return;
                }

                if (ctx.ColumnIndex == h.MeasuredColumn)
                {
                    float boost = ctx.RowIndex == h.BoostRow ? h.MeasuredBoost : 0f;
                    _ = fb.Box(Style.Default with { Width = Dimension.Px(20f), Height = Dimension.Px(MeasuredHeight(ctx.RowIndex) + boost), FlexShrink = 0f });
                    return;
                }

                _ = fb.Text(Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary), Padding = new Edges(0f, 4f, 0f, 4f) }, $"{h._data[ctx.RowIndex][ctx.ColumnIndex]}");
            });
        b.RenderChild(grid, gridId, paramsChanged: true);
        b.CloseCol();
    }

    public override void DispatchEvent(int slotId, in UiEvent e)
    {
    }

    /// <summary>Content height of a Measured-mode cell (data-row keyed, 36 / 56 / 76 pt).</summary>
    public static float MeasuredHeight(int dataRow) => 36f + (20f * (dataRow % 3));

    private string? ValidateEdit(DataGridCellEditEvent e) =>
        e.ColumnIndex == NumericColumn && !int.TryParse(e.NewText, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
            ? "Must be a number"
            : null;

    private static int[][] Build(int rows, int cols)
    {
        var data = new int[rows][];
        for (int r = 0; r < rows; r++)
        {
            data[r] = new int[cols];
            for (int c = 0; c < cols; c++)
            {
                data[r][c] = (int)(((uint)(r + 1) * 2654435761u + ((uint)c * 40503u)) % 1000u);
            }
        }

        return data;
    }
}
