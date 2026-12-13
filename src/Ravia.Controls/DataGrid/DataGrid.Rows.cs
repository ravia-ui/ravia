namespace Ravia.Controls;

/// <summary>
/// Variable row heights (D16): <see cref="DataGridRowHeightMode.Provided"/> / <see cref="DataGridRowHeightMode.Measured"/>
/// geometry through <see cref="DataGridRowLayout"/>, budgeted settled-key measurement and above-viewport anchor
/// compensation. <see cref="DataGridRowHeightMode.Fixed"/> keeps the O(1) arithmetic and allocates nothing here.
/// </summary>
public sealed partial class DataGrid
{
    private const uint RowMeasureSalt = 0x4447_524Du; // 'DGRM'

    private readonly DataGridRowLayout _rowLayout = new();
    private bool _rowLayoutActive;
    private DataGridRowHeightMode _builtRowMode;
    private int _builtLayoutOrderVersion = -1;
    private int _builtLayoutRowCount = -1;
    private int _builtRowHeightVersion = int.MinValue;
    private float _builtEstimate = -1f;
    private IDataGridRowHeightProvider? _builtHeightProvider;
    private int[] _pendingMeasureRows = [];
    private int _pendingMeasureCount;
    private int _measureRequestsThisFrame;
    private int _measuredColGeometryVersion = -1;
    private int _measuredFirstCol = -1;
    private int _measuredLastCol = -1;

    /// <summary>New row-measurement waiters registered in the last rendered frame (Measured mode; tests / diagnostics).</summary>
    internal int LastFrameMeasureRequests { get; private set; }

    /// <summary>Peak <see cref="LastFrameMeasureRequests"/> over the grid's lifetime (tests / diagnostics).</summary>
    internal int PeakFrameMeasureRequests { get; private set; }

    /// <summary>Row layout (tests / diagnostics).</summary>
    internal DataGridRowLayout RowLayout => _rowLayout;

    /// <summary>True once a sorted permutation buffer was allocated (tests: no descriptors ⇒ never).</summary>
    internal bool HasAllocatedRowOrder => _rowOrder is not null;

    /// <summary>Body scroll Y used by the last render (tests / diagnostics).</summary>
    internal float RenderedScrollY => _lastRenderedScrollY;

    /// <summary>Body viewport height used by the last render (tests / diagnostics).</summary>
    internal float RenderedBodyViewportHeight => _lastRenderedBodyVpH;

    /// <summary>Display row containing the last rendered scroll Y (tests / diagnostics).</summary>
    internal int FirstVisibleDisplayRow => RowAtY(_lastRenderedScrollY, SafeRowCount);

    /// <summary>Content top of display row <paramref name="displayRow"/> (tests / diagnostics).</summary>
    internal float DisplayRowTop(int displayRow) => RowTop(displayRow);

    /// <summary>True while the grid's <c>Render</c> runs (tests: app callbacks must never observe it).</summary>
    internal bool IsInRenderForTest => _inRender;

    /// <summary>Current width of data column <paramref name="dataColumn"/> (tests / diagnostics).</summary>
    internal float DataColumnWidth(int dataColumn) => GetColumnWidth(DisplayColOf(dataColumn));

    private float SafeEstimatedRowHeight =>
        float.IsFinite(EstimatedRowHeight) && EstimatedRowHeight >= MinCellDimensionPt ? EstimatedRowHeight : 36f;

    private int SafeMeasureBudget => Math.Clamp(MaxRowMeasurementsPerFrame, 1, 256);

    private bool IsMeasuredMode => RowHeightMode == DataGridRowHeightMode.Measured;

    /// <summary>Rebuilds the row layout on mode / permutation / count / version / estimate / provider change (O(N)).</summary>
    private void EnsureRowLayout(int rows)
    {
        DataGridRowHeightMode mode = RowHeightMode;
        IDataGridRowHeightProvider? provider = mode == DataGridRowHeightMode.Provided ? RowHeightProvider : null;
        if (mode == DataGridRowHeightMode.Fixed || (mode == DataGridRowHeightMode.Provided && provider is null))
        {
            _rowLayoutActive = false;
            _builtRowMode = DataGridRowHeightMode.Fixed;
            _pendingMeasureCount = 0;
            return;
        }

        float estimate = mode == DataGridRowHeightMode.Measured ? SafeEstimatedRowHeight : SafeRowHeight;
        if (RowHeightVersion != _builtRowHeightVersion || mode != _builtRowMode)
        {
            _rowLayout.ClearCache();
            _pendingMeasureCount = 0;
        }

        if (_rowLayoutActive &&
            mode == _builtRowMode &&
            rows == _builtLayoutRowCount &&
            _rowOrderVersion == _builtLayoutOrderVersion &&
            RowHeightVersion == _builtRowHeightVersion &&
            MathF.Abs(estimate - _builtEstimate) < 0.001f &&
            ReferenceEquals(provider, _builtHeightProvider))
        {
            return;
        }

        _rowLayout.Rebuild(rows, RowOrderSpan, estimate, provider);
        _rowLayoutActive = true;
        _builtRowMode = mode;
        _builtLayoutRowCount = rows;
        _builtLayoutOrderVersion = _rowOrderVersion;
        _builtRowHeightVersion = RowHeightVersion;
        _builtEstimate = estimate;
        _builtHeightProvider = provider;
    }

    /// <summary>
    /// Reads the settled heights of rows measured last frame (keyed by data row), updates the cache and Fenwick tree,
    /// and returns the summed height change of rows above display row <paramref name="anchorRow"/>.
    /// </summary>
    private float ConsumeRowMeasurements(int anchorRow)
    {
        float delta = 0f;
        int n = _pendingMeasureCount;
        _pendingMeasureCount = 0;
        if (!IsMeasuredMode || !_rowLayoutActive)
        {
            return 0f;
        }

        int rows = _rowLayout.Count;
        for (int i = 0; i < n; i++)
        {
            int dataRow = _pendingMeasureRows[i];
            if ((uint)dataRow >= (uint)rows ||
                !TryGetSettledLayoutBox(out LayoutBox box, RaviaKeys.Combine(RowMeasureSalt, (uint)dataRow)) ||
                box.Height < 0.5f)
            {
                continue;
            }

            int displayRow = DisplayRowOf(dataRow);
            float old = _rowLayout.GetHeight(displayRow);
            float h = MathF.Max(SafeEstimatedRowHeight, box.Height);
            if (_rowLayout.IsGrowOnlyRemeasure(dataRow))
            {
                h = MathF.Max(h, old);
            }

            _rowLayout.SetCachedHeight(dataRow, h);
            if (MathF.Abs(old - h) < 0.01f)
            {
                continue;
            }

            if (displayRow < anchorRow)
            {
                delta += h - old;
            }

            _rowLayout.SetDisplayRowHeight(displayRow, h);
        }

        return delta;
    }

    /// <summary>
    /// Invalidates the height of data row <paramref name="dataRow"/>: <see cref="DataGridRowHeightMode.Measured"/> rows
    /// are re-measured when next realized (the current height is kept until then, so nothing jumps);
    /// <see cref="DataGridRowHeightMode.Provided"/> rows re-query <see cref="RowHeightProvider"/> (O(log N) point update).
    /// Called automatically for a committed edit; no-op in <see cref="DataGridRowHeightMode.Fixed"/> mode.
    /// </summary>
    public void InvalidateRowHeight(int dataRow)
    {
        if (!_rowLayoutActive || (uint)dataRow >= (uint)_rowLayout.Count)
        {
            return;
        }

        if (_builtRowMode == DataGridRowHeightMode.Measured)
        {
            // Exact re-measure (also overrides a pending grow-only pass for this row); the last height stays in layout.
            _rowLayout.MarkForExactRemeasure(dataRow);
        }
        else if (_builtHeightProvider is { } provider)
        {
            float h = provider.GetRowHeight(dataRow);
            _rowLayout.SetDisplayRowHeight(DisplayRowOf(dataRow), float.IsFinite(h) && h > 0f ? h : SafeRowHeight);
        }

        if (!_inRender)
        {
            StateHasChanged();
        }
    }

    /// <summary>
    /// Measured mode: a measured row's height depends on the realized columns and their widths. A width / order change
    /// flags every cached row for an exact re-measure; a different realized column range (horizontal scroll) re-measures
    /// grow-only, so a wrapping column that was off-screen at measurement time can only enlarge its rows — without
    /// downgrading a row still awaiting an exact re-measure. Rows keep their last height (also across a rebuild) until
    /// re-measured within the per-frame budget (no jump). Perf note: each range change is an O(N) flag pass (0 B).
    /// </summary>
    private void InvalidateMeasuredRowsOnColumnChange(int firstCol, int lastCol)
    {
        bool geometryChanged = _colGeometryVersion != _measuredColGeometryVersion;
        if (!geometryChanged && firstCol == _measuredFirstCol && lastCol == _measuredLastCol)
        {
            return;
        }

        if (_measuredColGeometryVersion >= 0)
        {
            _rowLayout.MarkAllForRemeasure(exact: geometryChanged);
        }

        _measuredColGeometryVersion = _colGeometryVersion;
        _measuredFirstCol = firstCol;
        _measuredLastCol = lastCol;
    }

    /// <summary>
    /// Measured mode row styling: returns <c>true</c> when <paramref name="dataRow"/> should be measured this frame
    /// (unknown height and budget left; records it as pending) and outputs the row's height dimension.
    /// </summary>
    private bool TryClaimRowMeasurement(int dataRow, out float cachedHeight)
    {
        cachedHeight = _rowLayout.GetCachedHeight(dataRow);
        if (cachedHeight > 0f || _measureRequestsThisFrame >= SafeMeasureBudget)
        {
            return false;
        }

        if (_pendingMeasureRows.Length < SafeMeasureBudget)
        {
            _pendingMeasureRows = new int[DataGridRowLayout.GrowCapacity(SafeMeasureBudget)];
        }

        _pendingMeasureRows[_pendingMeasureCount++] = dataRow;
        _measureRequestsThisFrame++;
        return true;
    }
}
