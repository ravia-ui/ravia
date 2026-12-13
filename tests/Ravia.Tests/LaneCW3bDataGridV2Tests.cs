using Ravia.Controls;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>C3b pass 2 — <c>&lt;DataGrid&gt;</c> v2: sorting, column resize / reorder, D10 index contract, row heights (MF5, MF6).</summary>
public sealed class LaneCW3bDataGridV2Tests
{
    // Grid at (0,0): 1 pt border, 36 pt header, 100 pt default columns, 36 pt fixed rows.
    private const float HeaderY = 1f + 18f;
    private const float BodyTop = 1f + 36f;

    internal static float ColCenterX(int displayCol) => 1f + (100f * displayCol) + 50f;

    internal static float RowCenterY(int displayRow) => BodyTop + (36f * displayRow) + 18f;

    internal static RaviaTestHost<GridV2Scene> CreateHost(GridV2Scene scene, float width = 640f, float height = 400f)
    {
        RaviaTestHost<GridV2Scene> host = RaviaTestHost.Create(scene, new RaviaTestHostOptions { LogicalWidth = width, LogicalHeight = height });
        _ = host.PumpAndSettle();
        _ = host.PumpAndSettle();
        return host;
    }

    internal static void Click(RaviaTestHost<GridV2Scene> host, float x, float y, KeyModifiers mods = KeyModifiers.None)
    {
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, x, y, PointerButton.None, mods));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary, mods));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary, mods));
        _ = host.PumpAndSettle();
    }

    private static int[] ExpectedOrder(GridV2Scene scene, int col, bool descending)
    {
        IOrderedEnumerable<int> q = descending
            ? Enumerable.Range(0, scene.Rows).OrderByDescending(r => scene.Value(r, col))
            : Enumerable.Range(0, scene.Rows).OrderBy(r => scene.Value(r, col));
        return q.ThenBy(r => r).ToArray();
    }

    private static int[] DisplayOrder(DataGrid grid, int rows) =>
        Enumerable.Range(0, rows).Select(grid.GetDataRowIndex).ToArray();

    private static UiTreeNode? HeaderNode(RaviaTestHost<GridV2Scene> host, string? valuePrefix = null) =>
        LaneCW3bReorderSwipeTests.Flatten(host.GetTree().Roots)
            .FirstOrDefault(n => n.Role == AccessibilityRole.TableCell && n.Value is { } v && (valuePrefix is null || v.StartsWith(valuePrefix, StringComparison.Ordinal)));

    [Fact]
    public void MemoryExtensions_SortWithStructComparer_AllocatesZeroBytes_P2a()
    {
        int[] values = new int[4096];
        int[] scratch = new int[4096];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = (int)((uint)(i + 1) * 2654435761u % 10007u);
        }

        var cmp = new KeyComparer(values);
        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                for (int i = 0; i < scratch.Length; i++)
                {
                    scratch[i] = i;
                }

                MemoryExtensions.Sort(scratch.AsSpan(), cmp);
            },
            warmupIterations: 4,
            measuredIterations: 10);
        for (int i = 1; i < scratch.Length; i++)
        {
            Assert.True(values[scratch[i - 1]] <= values[scratch[i]]);
        }
    }

    [Fact]
    public void DataGridV2_SortPermutation_ScratchSwap_Gating()
    {
        var scene = new GridV2Scene(60, 6);
        using RaviaTestHost<GridV2Scene> host = CreateHost(scene);
        DataGrid grid = scene.Grid!;

        // No descriptors ⇒ no permutation buffers, identity mapping.
        Assert.False(grid.HasAllocatedRowOrder);
        Assert.Equal(7, grid.GetDataRowIndex(7));

        // Tri-state cycle on column 0.
        Click(host, ColCenterX(0), HeaderY);
        Assert.Single(scene.Sort!);
        Assert.Equal(new DataGridSortDescriptor(0, DataGridSortDirection.Ascending), scene.Sort![0]);
        Assert.True(grid.HasSortPermutation);
        Assert.Equal(ExpectedOrder(scene, 0, descending: false), DisplayOrder(grid, scene.Rows));
        Assert.Equal("sorted ascending, priority 1", HeaderNode(host, "sorted")!.Value);
        Assert.True(scene.Selection.IsEmpty);
        int rebuilds = grid.SortRebuildCount;

        // Re-render without any change: no rebuild.
        scene.Rerender();
        _ = host.PumpAndSettle();
        Assert.Equal(rebuilds, grid.SortRebuildCount);

        Click(host, ColCenterX(0), HeaderY);
        Assert.Equal(DataGridSortDirection.Descending, scene.Sort![0].Direction);
        Assert.Equal(ExpectedOrder(scene, 0, descending: true), DisplayOrder(grid, scene.Rows));
        Assert.Equal(rebuilds + 1, grid.SortRebuildCount);

        // Shift+click appends column 2 with priority 2 (indicator digits shown, a11y on header node).
        Click(host, ColCenterX(2), HeaderY, KeyModifiers.Shift);
        Assert.Equal(2, scene.Sort!.Count);
        Assert.Equal(new DataGridSortDescriptor(2, DataGridSortDirection.Ascending), scene.Sort![1]);
        Assert.NotNull(HeaderNode(host, "sorted ascending, priority 2"));
        int[] expectedMulti = Enumerable.Range(0, scene.Rows)
            .OrderByDescending(r => scene.Value(r, 0)).ThenBy(r => scene.Value(r, 2)).ThenBy(r => r).ToArray();
        Assert.Equal(expectedMulti, DisplayOrder(grid, scene.Rows));

        // SortVersion bump after a data mutation rebuilds; RowCount change rebuilds.
        int before = grid.SortRebuildCount;
        scene.SetValue(DisplayOrder(grid, scene.Rows)[^1], 0, 5000);
        scene.SortVersion++;
        scene.Rerender();
        _ = host.PumpAndSettle();
        Assert.Equal(before + 1, grid.SortRebuildCount);
        Assert.Equal(5000, scene.Value(grid.GetDataRowIndex(0), 0));
        scene.Rows = 50;
        scene.Rerender();
        _ = host.PumpAndSettle();
        Assert.Equal(before + 2, grid.SortRebuildCount);

        // A plain click on the Descending column 0 replaces the multi-sort and cycles it to None.
        Click(host, ColCenterX(0), HeaderY);
        Assert.Empty(scene.Sort!);
        Assert.False(grid.HasSortPermutation);
        Assert.Equal(3, grid.GetDataRowIndex(3));

        // Cmd/Ctrl+click selects the column instead of sorting.
        Click(host, ColCenterX(1), HeaderY, KeyModifiers.Meta);
        Assert.Empty(scene.Sort!);
        Assert.Equal(0, scene.Selection.MinRow);
        Assert.Equal(scene.Rows - 1, scene.Selection.MaxRow);
        Assert.Equal(1, scene.Selection.Active.ColumnIndex);
    }

    [Fact]
    public void DataGridV2_Sort_NoComparer_NoPermutation_ThrowingComparerKeepsOrder_LegacyModeSelects()
    {
        var scene = new GridV2Scene(40, 4) { UseComparer = false };
        using (RaviaTestHost<GridV2Scene> host = CreateHost(scene))
        {
            Click(host, ColCenterX(1), HeaderY);
            Assert.Single(scene.Sort!);
            Assert.False(scene.Grid!.HasAllocatedRowOrder);
            Assert.Equal(5, scene.Grid.GetDataRowIndex(5));
        }

        var legacy = new GridV2Scene(40, 4) { SortMode = DataGridSortMode.None };
        using (RaviaTestHost<GridV2Scene> host = CreateHost(legacy))
        {
            Click(host, ColCenterX(2), HeaderY);
            Assert.Null(legacy.Sort);
            Assert.Equal(2, legacy.Selection.Anchor.ColumnIndex);
            Assert.Equal(legacy.Rows - 1, legacy.Selection.MaxRow);
            Assert.Null(HeaderNode(host));
        }

        var faulty = new GridV2Scene(40, 4);
        using (RaviaTestHost<GridV2Scene> host = CreateHost(faulty))
        {
            Click(host, ColCenterX(0), HeaderY);
            DataGrid grid = faulty.Grid!;
            int[] order = DisplayOrder(grid, faulty.Rows);
            faulty.ThrowOnCompare = true;
            grid.SortVersion = faulty.SortVersion + 1;
            _ = Assert.Throws<InvalidOperationException>(() => grid.GetDataRowIndex(0));
            faulty.ThrowOnCompare = false;
            Assert.Equal(order, DisplayOrder(grid, faulty.Rows));
            faulty.SortVersion++;
            faulty.Rerender();
            _ = host.PumpAndSettle();
            Assert.Equal(order, DisplayOrder(grid, faulty.Rows));
        }
    }

    [Fact]
    public void DataGridV2_ColumnResizeAutoFitReorder()
    {
        var scene = new GridV2Scene(30, 8) { AutoFitBoxesInColumn1 = true };
        using RaviaTestHost<GridV2Scene> host = CreateHost(scene);
        DataGrid grid = scene.Grid!;
        float edge0 = 1f + 100f;

        // Hover the edge ⇒ ResizeEw; away ⇒ not.
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Move, edge0 + 2f, HeaderY);
        Assert.Equal(CursorStyle.ResizeEw, host.Scene.ResolveCursor(host.Arena, edge0 + 2f, HeaderY));
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Move, ColCenterX(0), HeaderY);
        Assert.NotEqual(CursorStyle.ResizeEw, host.Scene.ResolveCursor(host.Arena, ColCenterX(0), HeaderY));

        // Drag the edge +60 ⇒ 160 with live + final events; no sort / selection from the press.
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Move, edge0, HeaderY);
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Down, edge0, HeaderY);
        Assert.False(grid.IsResizingColumn); // pressed, not yet moved
        for (int i = 1; i <= 6; i++)
        {
            LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Move, edge0 + (10f * i), HeaderY);
            Assert.True(grid.IsResizingColumn);
        }

        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Up, edge0 + 60f, HeaderY);
        _ = host.PumpAndSettle();
        Assert.Equal(160f, grid.DataColumnWidth(0), 2);
        Assert.Contains(scene.Resizes, e => !e.IsFinal);
        Assert.True(scene.Resizes[^1].IsFinal);
        Assert.Equal(160f, scene.Resizes[^1].Width, 2);
        Assert.Null(scene.Sort);

        // Clamp to MinColumnWidth (48).
        float edge0b = 1f + 160f;
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Down, edge0b, HeaderY);
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Move, edge0b - 100f, HeaderY);
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Move, edge0b - 300f, HeaderY);
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Up, edge0b - 300f, HeaderY);
        _ = host.PumpAndSettle();
        Assert.Equal(48f, grid.DataColumnWidth(0), 2);

        // Auto-fit column 1 = widest visible probe (cells 50 + 3·row over rows 0..lastRendered) + 16.
        grid.AutoFitColumn(1);
        _ = host.PumpAndSettle();
        _ = host.PumpAndSettle();
        float fitted = grid.DataColumnWidth(1);
        int lastRow = (int)MathF.Floor((fitted - 16f - 50f) / 3f);
        Assert.InRange(lastRow, 6, 12);
        Assert.Equal(16f + 50f + (3f * lastRow), fitted, 2);
        Assert.True(scene.Resizes[^1].IsFinal);

        // Double-click the edge of column 1 also auto-fits (keeps the same fitted width).
        float edge1 = 1f + 48f + fitted;
        _ = host.DoubleTapAsync(UiTarget.At(edge1, HeaderY));
        _ = host.PumpAndSettle();
        _ = host.PumpAndSettle();
        Assert.Equal(fitted, grid.DataColumnWidth(1), 2);

        // Header drag: display column 1 → after column 4 ⇒ [0, 2, 3, 4, 1, 5, 6, 7]; the click after the drag is suppressed.
        var reset = new GridV2Scene(30, 8);
        using RaviaTestHost<GridV2Scene> h2 = CreateHost(reset);
        float startX = ColCenterX(1);
        LaneCW3bReorderSwipeTests.Pointer(h2, PointerEventKind.Down, startX, HeaderY);
        for (int i = 1; i <= 10; i++)
        {
            LaneCW3bReorderSwipeTests.Pointer(h2, PointerEventKind.Move, startX + (31f * i), HeaderY);
        }

        Assert.True(reset.Grid!.IsReorderingColumn);
        Assert.Equal(CursorStyle.Grabbing, h2.Scene.ResolveCursor(h2.Arena, startX + 310f, HeaderY));
        LaneCW3bReorderSwipeTests.Pointer(h2, PointerEventKind.Up, startX + 310f, HeaderY);
        _ = h2.PumpAndSettle();
        Assert.Equal(new[] { 0, 2, 3, 4, 1, 5, 6, 7 }, reset.ColumnOrder!.ToArray());
        Assert.Equal(new DataGridColumnReorderEvent(1, 1, 4), reset.Reorders.Single());
        Assert.Null(reset.Sort);
        Assert.True(reset.Selection.IsEmpty);
        Assert.Equal(4, reset.Grid.GetDisplayColumnIndex(1));

        // Keyboard chord: Ctrl/Cmd+Alt+← moves the active column back one slot.
        Click(h2, ColCenterX(4), RowCenterY(0));
        _ = h2.SendKeyAsync(KeyCode.Left, KeyModifiers.Meta | KeyModifiers.Alt);
        _ = h2.PumpAndSettle();
        Assert.Equal(3, reset.Grid.GetDisplayColumnIndex(1));
        Assert.Equal(new[] { 0, 2, 3, 1, 4, 5, 6, 7 }, reset.ColumnOrder!.ToArray());

        // Alt+Shift+→ widens the active column by 16.
        float w = reset.Grid.DataColumnWidth(1);
        _ = h2.SendKeyAsync(KeyCode.Right, KeyModifiers.Alt | KeyModifiers.Shift);
        _ = h2.PumpAndSettle();
        Assert.Equal(w + 16f, reset.Grid.DataColumnWidth(1), 2);
    }

    [Fact]
    public void DataGridV2_DataIndexContract_SelectionIdentity_SortVersion()
    {
        var scene = new GridV2Scene(200, 5) { RowHeaderW = 0f };
        using RaviaTestHost<GridV2Scene> host = CreateHost(scene);
        DataGrid grid = scene.Grid!;
        Click(host, ColCenterX(0), HeaderY);
        Assert.True(grid.HasSortPermutation);

        // Round trip and contexts report DATA indices.
        for (int i = 0; i < scene.Rows; i++)
        {
            Assert.Equal(i, grid.GetDisplayRowIndex(grid.GetDataRowIndex(i)));
        }

        int top = grid.GetDataRowIndex(0);
        Assert.Equal(top, scene.LastTopLeftContext.RowIndex);
        Assert.Equal(0, scene.LastTopLeftContext.DisplayRowIndex);

        Click(host, ColCenterX(1), RowCenterY(0));
        DataGridCellEvent click = scene.Clicks[^1];
        Assert.Equal(top, click.RowIndex);
        Assert.Equal(0, click.DisplayRowIndex);
        Assert.Equal(1, click.ColumnIndex);

        // Shift-extend to display row 2; TSV walks display order and emits data values.
        Click(host, ColCenterX(0), RowCenterY(2), KeyModifiers.Shift);
        string tsv = grid.FormatSelectionAsTsv();
        string expected = string.Join('\n', Enumerable.Range(0, 3).Select(d => $"{scene.Value(grid.GetDataRowIndex(d), 0)}\t{scene.Value(grid.GetDataRowIndex(d), 1)}"));
        Assert.Equal(expected, tsv);

        // Corners follow their records across a re-sort (descending).
        int anchorData = scene.Selection.Anchor.RowIndex;
        Click(host, ColCenterX(0), HeaderY);
        Assert.Equal(anchorData, scene.Selection.Anchor.RowIndex);
        Assert.True(grid.IsCellSelected(anchorData, 1));
        Assert.Equal(scene.Rows - 1, grid.GetDisplayRowIndex(anchorData));

        // Column select (Cmd+click) spans all rows and is re-expanded after the permutation changes.
        Click(host, ColCenterX(2), HeaderY, KeyModifiers.Meta);
        Click(host, ColCenterX(0), HeaderY);
        Click(host, ColCenterX(0), HeaderY);
        for (int d = 0; d < scene.Rows; d++)
        {
            Assert.True(grid.IsCellSelected(grid.GetDataRowIndex(d), 2), $"display row {d}");
        }

        // Sorted ascending; scroll to the middle, activate a visible row, move its record via SortVersion.
        Assert.Equal(DataGridSortDirection.Ascending, scene.Sort![0].Direction);
        grid.ScrollCellIntoView(grid.GetDataRowIndex(60), 0);
        _ = host.PumpAndSettle();
        int firstVisible = grid.FirstVisibleDisplayRow;
        Click(host, ColCenterX(1), BodyTop + (36f * (firstVisible + 2)) - grid.RenderedScrollY + 18f);
        int activeData = scene.Selection.Active.RowIndex;
        float vpYBefore = grid.DisplayRowTop(grid.GetDisplayRowIndex(activeData)) - grid.RenderedScrollY;
        int medianValue = scene.Value(grid.GetDataRowIndex(120), 0);
        scene.SetValue(activeData, 0, medianValue);
        scene.SortVersion++;
        scene.Rerender();
        _ = host.PumpAndSettle();
        Assert.Equal(activeData, scene.Selection.Active.RowIndex);
        int newDisplay = grid.GetDisplayRowIndex(activeData);
        Assert.InRange(newDisplay, 110, 125);
        float vpYAfter = grid.DisplayRowTop(newDisplay) - grid.RenderedScrollY;
        Assert.Equal(vpYBefore, vpYAfter, 0.5f);
    }

    [Fact]
    public void DataGridV2_ProvidedAndMeasuredHeights()
    {
        var provided = new GridV2Scene(400, 4) { HeightMode = DataGridRowHeightMode.Provided };
        using (RaviaTestHost<GridV2Scene> host = CreateHost(provided))
        {
            DataGrid grid = provided.Grid!;
            for (int r = 0; r < 40; r++)
            {
                float expectedTop = (r / 2 * 96f) + ((r & 1) == 1 ? 32f : 0f);
                Assert.Equal(expectedTop, grid.DisplayRowTop(r), 3);
            }

            // Hit test: row 3 spans [128, 192).
            Click(host, ColCenterX(0), BodyTop + 150f);
            Assert.Equal(3, provided.Clicks[^1].RowIndex);

            // Scroll-into-view aligns row 50's bottom with the viewport bottom exactly.
            grid.ScrollCellIntoView(50, 0);
            _ = host.PumpAndSettle();
            Assert.Equal(grid.DisplayRowTop(51) - grid.RenderedBodyViewportHeight, grid.RenderedScrollY, 1);
        }

        var measured = new GridV2Scene(10_000, 4) { HeightMode = DataGridRowHeightMode.Measured, MeasuredColumn = 2 };
        using (RaviaTestHost<GridV2Scene> host = CreateHost(measured))
        {
            DataGrid grid = measured.Grid!;
            for (int i = 0; i < 6; i++)
            {
                Assert.InRange(grid.LastFrameMeasureRequests, 0, 24);
                _ = host.PumpAndSettle();
            }

            for (int r = 0; r < 8; r++)
            {
                Assert.Equal(GridV2Scene.MeasuredHeight(r) + 2f, grid.RowLayout.GetHeight(r), 1); // + 1 pt cell borders
            }

            // Jump to the middle: anchor row keeps its viewport Y within ±0.5 pt while rows above settle.
            grid.ScrollCellIntoView(5000, 0);
            _ = host.Pump();
            int anchor = grid.FirstVisibleDisplayRow;
            float anchorVp = grid.DisplayRowTop(anchor) - grid.RenderedScrollY;
            for (int i = 0; i < 8; i++)
            {
                _ = host.Pump();
                Assert.InRange(grid.LastFrameMeasureRequests, 0, 24);
                Assert.Equal(anchorVp, grid.DisplayRowTop(anchor) - grid.RenderedScrollY, 0.5f);
            }

            Assert.InRange(grid.PeakFrameMeasureRequests, 1, 24);
            int nodes = LaneCW3bReorderSwipeTests.Flatten(host.GetTree().Roots).Count();
            Assert.True(nodes < 400, $"nodes={nodes}");

            // Cache is keyed by data row: re-sorting back to identity re-measures nothing.
            grid.ScrollCellIntoView(0, 0);
            _ = host.PumpAndSettle();
            _ = host.PumpAndSettle();
            Click(host, ColCenterX(0), HeaderY);
            _ = host.PumpAndSettle();
            Click(host, ColCenterX(0), HeaderY);
            _ = host.PumpAndSettle();
            Click(host, ColCenterX(0), HeaderY);
            _ = host.PumpAndSettle();
            Assert.False(grid.HasSortPermutation);
            Assert.Equal(0, grid.LastFrameMeasureRequests);
            Assert.Equal(GridV2Scene.MeasuredHeight(1) + 2f, grid.RowLayout.GetHeight(1), 1);
        }

        // Budget: only N new waiters per frame; the rest render at the estimate and are picked up later.
        var budgeted = new GridV2Scene(10_000, 4) { HeightMode = DataGridRowHeightMode.Measured, MeasuredColumn = 2, MeasureBudget = 4 };
        using (RaviaTestHost<GridV2Scene> host = RaviaTestHost.Create(budgeted, new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 400f }))
        {
            DataGrid grid = budgeted.Grid!;
            grid.ScrollCellIntoView(6000, 0);
            _ = host.Pump();
            int max = grid.LastFrameMeasureRequests;
            for (int i = 0; i < 12; i++)
            {
                _ = host.Pump();
                Assert.InRange(grid.LastFrameMeasureRequests, 0, 4);
                max = Math.Max(max, grid.LastFrameMeasureRequests);
            }

            Assert.Equal(4, grid.PeakFrameMeasureRequests);
            Assert.True(max >= 1);

            int first = grid.FirstVisibleDisplayRow;
            for (int r = first; r <= first + 5; r++)
            {
                Assert.Equal(GridV2Scene.MeasuredHeight(r) + 2f, grid.RowLayout.GetHeight(r), 1);
            }
        }
    }

    private readonly struct KeyComparer(int[] keys) : IComparer<int>
    {
        public int Compare(int x, int y)
        {
            int c = keys[x].CompareTo(keys[y]);
            return c != 0 ? c : x.CompareTo(y);
        }
    }
}
