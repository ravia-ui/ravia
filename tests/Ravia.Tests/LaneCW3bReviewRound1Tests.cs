using Ravia.Bridge;
using Ravia.Controls;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>C3b review round 1 regressions (template editor text, deferred commits, measured-height invalidation, folds, keyboard sort, …).</summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCW3bReviewRound1Tests
{
    private const float HeaderY = 19f;

    private static float X(int displayCol) => LaneCW3bDataGridV2Tests.ColCenterX(displayCol);

    private static float Y(int displayRow) => LaneCW3bDataGridV2Tests.RowCenterY(displayRow);

    private static void Key<TScene>(RaviaTestHost<TScene> host, KeyCode key, KeyModifiers mods = KeyModifiers.None)
        where TScene : RaviaComponent
    {
        _ = host.Controller.HandleKeyDown(key, mods);
        _ = host.PumpAndSettle();
    }

    private static void ReplaceText<TScene>(RaviaTestHost<TScene> host, string text)
        where TScene : RaviaComponent
    {
        Key(host, KeyCode.A, KeyModifiers.Control);
        Key(host, KeyCode.Backspace);
        Assert.True(host.Controller.HandleTextInput(System.Text.Encoding.UTF8.GetBytes(text)));
        _ = host.PumpAndSettle();
    }

    private static void Settle<TScene>(RaviaTestHost<TScene> host, int passes = 4)
        where TScene : RaviaComponent
    {
        for (int i = 0; i < passes; i++)
        {
            _ = host.PumpAndSettle();
        }
    }

    // H1: a custom EditorTemplate stages its text with SetEditText; Tab keeps default in-trap cycling.
    [Fact]
    public void DataGrid_TemplateEditor_StagedTextCommitsOnClickOutsideAndProgrammatic_TabDoesNotCommit()
    {
        var scene = new GridV2Scene(30, 5) { EditTriggers = DataGridEditTrigger.Standard, UseTemplateEditor = true };
        using RaviaTestHost<GridV2Scene> h = LaneCW3bDataGridV2Tests.CreateHost(scene);
        DataGrid grid = scene.Grid!;

        LaneCW3bDataGridV2Tests.Click(h, X(1), Y(2));
        Key(h, KeyCode.F2);
        Assert.True(grid.IsEditing);
        Assert.True(scene.TemplateEditorRenders > 0);

        Key(h, KeyCode.Tab);
        Assert.True(grid.IsEditing);
        Assert.Empty(scene.Edits);

        grid.SetEditText("77");
        LaneCW3bDataGridV2Tests.Click(h, X(0), Y(6));
        Assert.False(grid.IsEditing);
        DataGridCellEditEvent outside = Assert.Single(scene.Edits);
        Assert.Equal(DataGridEditCommitReason.ClickOutside, outside.Reason);
        Assert.Equal("77", outside.NewText);
        Assert.Equal(77, scene.Value(2, 1));

        LaneCW3bDataGridV2Tests.Click(h, X(1), Y(3));
        Key(h, KeyCode.F2);
        grid.SetEditText("88");
        grid.SetSort(0, DataGridSortDirection.Ascending);
        _ = h.PumpAndSettle();
        Assert.False(grid.IsEditing);
        Assert.Equal(DataGridEditCommitReason.Programmatic, scene.Edits[^1].Reason);
        Assert.Equal("88", scene.Edits[^1].NewText);
        Assert.Equal(88, scene.Value(3, 1));
    }

    // M3: BeginEdit(B) while A is open — the app's SortVersion bump for A must not commit / close B.
    [Fact]
    public void DataGrid_BeginEditWhileEditing_SortVersionBumpForPreviousEdit_KeepsNewEditorOpen()
    {
        var scene = new GridV2Scene(30, 5) { EditTriggers = DataGridEditTrigger.Standard, RerenderOnEdit = true };
        using RaviaTestHost<GridV2Scene> h = LaneCW3bDataGridV2Tests.CreateHost(scene);
        DataGrid grid = scene.Grid!;

        LaneCW3bDataGridV2Tests.Click(h, X(3), Y(0));
        Key(h, KeyCode.F2);
        ReplaceText(h, "42");
        Assert.True(grid.BeginEdit(5, 1));
        Settle(h);

        Assert.True(grid.IsEditing);
        Assert.Equal(new DataGridCell(5, 1), grid.EditingCell);
        DataGridCellEditEvent first = Assert.Single(scene.Edits);
        Assert.Equal((0, 3, "42"), (first.RowIndex, first.ColumnIndex, first.NewText));
    }

    // M2: render-time commits / selection re-expansion run after the frame, never re-entrantly inside Render.
    [Fact]
    public void DataGrid_RenderTimeCommitAndSelectionReexpansion_AreDeferredOutOfRender()
    {
        var scene = new GridV2Scene(500, 5) { EditTriggers = DataGridEditTrigger.Standard };
        using RaviaTestHost<GridV2Scene> h = LaneCW3bDataGridV2Tests.CreateHost(scene);
        DataGrid grid = scene.Grid!;

        LaneCW3bDataGridV2Tests.Click(h, X(3), Y(0));
        Key(h, KeyCode.F2);
        ReplaceText(h, "31");
        scene.CallbackInRender = false;
        grid.ScrollCellIntoView(200, 3);
        Settle(h);
        Assert.False(grid.IsEditing);
        Assert.Equal(DataGridEditCommitReason.Programmatic, scene.Edits[^1].Reason);
        Assert.Equal(("31", 0, 3), (scene.Edits[^1].NewText, scene.Edits[^1].RowIndex, scene.Edits[^1].ColumnIndex));
        Assert.False(scene.CallbackInRender, "OnCellEdit ran inside DataGrid.Render.");

        // Column select (Cmd/Ctrl+header click) spans every row; a re-sort re-expands it after the frame.
        grid.ScrollCellIntoView(0, 0);
        Settle(h);
        LaneCW3bDataGridV2Tests.Click(h, X(1), HeaderY, KeyModifiers.Meta);
        scene.CallbackInRender = false;
        grid.SetSort(0, DataGridSortDirection.Ascending);
        Settle(h);
        Assert.False(scene.CallbackInRender, "SelectionChanged ran inside DataGrid.Render.");
        Assert.Equal(grid.CurrentSelection, scene.Selection);
        Assert.True(grid.IsCellSelected(grid.GetDataRowIndex(0), 1));
        Assert.True(grid.IsCellSelected(grid.GetDataRowIndex(499), 1));
    }

    // M1: a full-row selection stays full after a keyboard column move and a bound (foreign) ColumnOrder.
    [Fact]
    public void DataGrid_ColumnReorder_ReexpandsFullRowSelection()
    {
        var scene = new GridV2Scene(20, 5);
        using RaviaTestHost<GridV2Scene> h = LaneCW3bDataGridV2Tests.CreateHost(scene);
        DataGrid grid = scene.Grid!;

        LaneCW3bDataGridV2Tests.Click(h, X(4), Y(2));
        scene.Selection = new DataGridCellRange(new DataGridCell(2, 0), new DataGridCell(2, 4));
        scene.Rerender();
        Settle(h, 2);

        Key(h, KeyCode.Left, KeyModifiers.Control | KeyModifiers.Alt);
        Assert.Equal(3, grid.GetDisplayColumnIndex(4));
        AssertRowFullySelected(grid, 2);
        scene.Rerender();
        Settle(h, 2);
        AssertRowFullySelected(grid, 2);

        scene.ColumnOrder = new[] { 4, 0, 1, 2, 3 };
        scene.Rerender();
        Settle(h, 2);
        Assert.Equal(0, grid.GetDisplayColumnIndex(4));
        AssertRowFullySelected(grid, 2);
        Assert.Equal(grid.CurrentSelection, scene.Selection);
    }

    private static void AssertRowFullySelected(DataGrid grid, int dataRow)
    {
        for (int c = 0; c < 5; c++)
        {
            Assert.True(grid.IsCellSelected(dataRow, c), $"data cell ({dataRow}, {c}) lost from the full-row selection");
        }
    }

    // M4: measured heights are invalidated explicitly, after an edit and after a column resize.
    [Fact]
    public void DataGrid_MeasuredHeights_InvalidateRow_Edit_ColumnResize()
    {
        var scene = new GridV2Scene(200, 5) { HeightMode = DataGridRowHeightMode.Measured, MeasuredColumn = 1, EditTriggers = DataGridEditTrigger.Standard };
        using RaviaTestHost<GridV2Scene> h = LaneCW3bDataGridV2Tests.CreateHost(scene);
        DataGrid grid = scene.Grid!;
        Settle(h);
        float H(int dataRow) => grid.RowLayout.GetHeight(grid.GetDisplayRowIndex(dataRow));
        Assert.Equal(GridV2Scene.MeasuredHeight(2) + 2f, H(2), 0.5f);

        // Content grows: the cache keeps the stale height until the app invalidates the row.
        scene.BoostRow = 2;
        scene.MeasuredBoost = 40f;
        scene.Rerender();
        Settle(h);
        Assert.Equal(GridV2Scene.MeasuredHeight(2) + 2f, H(2), 0.5f);
        grid.InvalidateRowHeight(2);
        Settle(h);
        Assert.Equal(GridV2Scene.MeasuredHeight(2) + 2f + 40f, H(2), 0.5f);

        // A committed edit invalidates its row automatically.
        scene.BoostRow = 4;
        scene.Rerender();
        Settle(h);
        Assert.Equal(GridV2Scene.MeasuredHeight(4) + 2f, H(4), 0.5f);
        Assert.True(grid.BeginEdit(4, 3));
        _ = h.PumpAndSettle();
        ReplaceText(h, "5");
        Key(h, KeyCode.Enter);
        Assert.False(grid.IsEditing);
        Settle(h);
        Assert.Equal(GridV2Scene.MeasuredHeight(4) + 2f + 40f, H(4), 0.5f);

        // A column resize re-measures every realized row (row 3 was measured before its content grew).
        grid.ScrollCellIntoView(0, 0);
        Settle(h);
        scene.BoostRow = 3;
        scene.Rerender();
        Settle(h);
        Assert.Equal(GridV2Scene.MeasuredHeight(3) + 2f, H(3), 0.5f);
        LaneCW3bDataGridV2Tests.Click(h, X(3), Y(0));
        int resizes = scene.Resizes.Count;
        Key(h, KeyCode.Right, KeyModifiers.Alt | KeyModifiers.Shift);
        Settle(h);
        Assert.Equal(resizes + 1, scene.Resizes.Count);
        Assert.Equal(GridV2Scene.MeasuredHeight(3) + 2f + 40f, H(3), 0.5f);
    }

    // M4 (0 B): horizontal scrolling across column ranges re-measures grow-only without allocating.
    [Fact]
    public void DataGrid_MeasuredHorizontalScroll_ColumnRangeInvalidation_ZeroGc()
    {
        var scene = new GridV2Scene(2000, 12) { HeightMode = DataGridRowHeightMode.Measured, MeasuredColumn = 1 };
        using RaviaTestHost<GridV2Scene> h = LaneCW3bDataGridV2Tests.CreateHost(scene);
        DataGrid grid = scene.Grid!;
        Settle(h);
        int flip = 0;
        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                grid.ScrollCellIntoView(3, (flip++ & 1) == 0 ? 11 : 0);
                _ = h.Pump();
                _ = h.Pump();
                _ = h.Pump();
            },
            warmupIterations: 4,
            measuredIterations: 10);

        // Grow-only: a row never shrinks below its measurement with the wrapping column realized.
        grid.ScrollCellIntoView(0, 0);
        Settle(h);
        Assert.Equal(GridV2Scene.MeasuredHeight(2) + 2f, grid.RowLayout.GetHeight(grid.GetDisplayRowIndex(2)), 0.5f);
    }

    // M6: Alt+S cycles the active column's sort; Alt+Shift+S appends.
    [Fact]
    public void DataGrid_KeyboardSortChord()
    {
        var scene = new GridV2Scene(30, 5);
        using RaviaTestHost<GridV2Scene> h = LaneCW3bDataGridV2Tests.CreateHost(scene);
        DataGrid grid = scene.Grid!;

        LaneCW3bDataGridV2Tests.Click(h, X(2), Y(1));
        Key(h, KeyCode.S, KeyModifiers.Alt);
        Assert.Equal(new DataGridSortDescriptor(2, DataGridSortDirection.Ascending), Assert.Single(grid.CurrentSortDescriptors));
        Assert.True(grid.HasSortPermutation);
        Key(h, KeyCode.S, KeyModifiers.Alt);
        Assert.Equal(DataGridSortDirection.Descending, grid.CurrentSortDescriptors[0].Direction);

        Key(h, KeyCode.Right);
        Key(h, KeyCode.S, KeyModifiers.Alt | KeyModifiers.Shift);
        Assert.Equal(2, grid.CurrentSortDescriptors.Count);
        Assert.Equal(new DataGridSortDescriptor(3, DataGridSortDirection.Ascending), grid.CurrentSortDescriptors[1]);

        Key(h, KeyCode.S, KeyModifiers.Alt);
        Assert.Equal(new DataGridSortDescriptor(3, DataGridSortDirection.Descending), Assert.Single(grid.CurrentSortDescriptors));
        Assert.Equal(grid.CurrentSortDescriptors.Count, scene.Sort!.Count);
    }

    // L9 + L10: extreme comparer results under Descending; a bound list with None/duplicates does not re-sort every render.
    [Fact]
    public void DataGrid_Sort_ExtremeComparerDescending_AndFilteredBoundListStable()
    {
        var scene = new GridV2Scene(60, 4) { ExtremeCompare = true };
        using RaviaTestHost<GridV2Scene> h = LaneCW3bDataGridV2Tests.CreateHost(scene);
        DataGrid grid = scene.Grid!;
        scene.Sort = new[]
        {
            new DataGridSortDescriptor(0, DataGridSortDirection.Descending),
            new DataGridSortDescriptor(1, DataGridSortDirection.None),
            new DataGridSortDescriptor(0, DataGridSortDirection.Ascending),
            new DataGridSortDescriptor(9, DataGridSortDirection.Ascending),
        };
        scene.Rerender();
        Settle(h, 2);
        int[] expected = Enumerable.Range(0, 60).OrderByDescending(r => scene.Value(r, 0)).ThenBy(r => r).ToArray();
        Assert.Equal(expected, Enumerable.Range(0, 60).Select(grid.GetDataRowIndex).ToArray());
        Assert.Equal(new DataGridSortDescriptor(0, DataGridSortDirection.Descending), Assert.Single(grid.CurrentSortDescriptors));

        int rebuilds = grid.SortRebuildCount;
        for (int i = 0; i < 3; i++)
        {
            scene.Rerender();
            _ = h.PumpAndSettle();
        }

        Assert.Equal(rebuilds, grid.SortRebuildCount);
    }

    // L1: the hand-rolled introsort matches a reference sort and allocates nothing.
    [Fact]
    public void DataGridRowSort_MatchesReference_AndAllocatesZeroBytes()
    {
        var rng = new Random(1234);
        foreach (int n in new[] { 0, 1, 2, 3, 15, 16, 17, 100, 1000, 5000 })
        {
            foreach (int distinct in new[] { 1, 3, 50, int.MaxValue })
            {
                int[] values = Enumerable.Range(0, n).Select(_ => rng.Next(0, Math.Min(distinct, 1_000_000))).ToArray();
                int[] keys = Enumerable.Range(0, n).ToArray();
                var cmp = new TieBreakComparer(values);
                DataGridRowSort.Sort(keys.AsSpan(), ref cmp);
                int[] expected = Enumerable.Range(0, n).OrderBy(i => values[i]).ThenBy(i => i).ToArray();
                Assert.Equal(expected, keys);
            }
        }

        int[] sorted = Enumerable.Range(0, 4096).ToArray();
        int[] scratch = new int[4096];
        var c2 = new TieBreakComparer(sorted.Select(v => 4096 - v).ToArray());
        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                for (int i = 0; i < scratch.Length; i++)
                {
                    scratch[i] = i;
                }

                DataGridRowSort.Sort(scratch.AsSpan(), ref c2);
            },
            warmupIterations: 4,
            measuredIterations: 10);
        Assert.Equal(4095, scratch[0]);
    }

    private readonly struct TieBreakComparer(int[] values) : IComparer<int>
    {
        public int Compare(int x, int y)
        {
            int c = values[x].CompareTo(values[y]);
            return c != 0 ? c : x.CompareTo(y);
        }
    }

    // M5: a vertical display fold pins a resizable horizontal split to the hinge and hides the divider.
    [Fact]
    public async Task SplitView_Resizable_VerticalFold_PinsToHingeAndHidesDivider()
    {
        var scene = new LaneCW3bSplitColorTests.SplitScene { Resizable = true };
        using RaviaTestHost<LaneCW3bSplitColorTests.SplitScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 1280f, LogicalHeight = 800f });
        _ = host.PumpAndSettle();
        Assert.NotNull(await host.FindByAriaLabelAsync("Resize side pane"));

        _ = host.SetDisplayFeatures([new DisplayFeatureRect(600f, 0f, 24f, 800f, DisplayFeatureKind.Hinge)]);
        Settle(host, 2);
        Assert.Null(await host.FindByAriaLabelAsync("Resize side pane"));
        UiElementRef detail = (await host.FindByTextAsync("Detail pane"))!;
        Assert.True(detail.Bounds.X >= 624f, $"Detail pane must start right of the hinge (x={detail.Bounds.X}).");
        UiElementRef master = (await host.FindByTextAsync("Master pane"))!;
        Assert.True(master.Bounds.X < 600f);

        _ = host.SetDisplayFeatures([]);
        Settle(host, 2);
        Assert.NotNull(await host.FindByAriaLabelAsync("Resize side pane"));
    }

    // M7 (MF2 clause): a mostly-vertical drag on a SwipeableRow inside a ScrollView scrolls the parent; the row stays closed.
    [Fact]
    public async Task Swipe_MostlyVerticalDrag_InScrollView_ScrollsParent_RowStaysClosed()
    {
        var scene = new SwipeScrollScene();
        using RaviaTestHost<SwipeScrollScene> host = RaviaTestHost.Create(scene, new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 400f });
        await host.SetViewportAsync(400f, 400f, modality: InputModality.Touch);
        _ = host.PumpAndSettle();
        UiElementRef row = (await host.FindByTextAsync("Scroll row 3"))!;
        float x = 200f;
        float y = row.Bounds.Y + 10f;
        Assert.Equal(0f, scene.ScrollY());
        await host.DragAsync(new UiPoint(x, y), new UiPoint(x + 16f, y - 160f), steps: 8);
        _ = host.PumpAndSettle();
        Assert.True(scene.ScrollY() > 50f, $"Parent ScrollView did not scroll (scrollY={scene.ScrollY()}).");
        foreach (SwipeableRow? r in scene.Rows)
        {
            Assert.Equal(0f, r!.CurrentOffset, 0.01f);
        }
    }

    // L4: tapping the foreground of an open row closes the tray.
    [Fact]
    public async Task Swipe_TapForegroundWhileOpen_Closes()
    {
        var scene = new LaneCW3bReorderSwipeTests.SwipeScene();
        using RaviaTestHost<LaneCW3bReorderSwipeTests.SwipeScene> host = RaviaTestHost.Create(scene, new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();
        float y = (await host.FindByTextAsync("Row 2"))!.Bounds.Y + 10f;
        LaneCW3bReorderSwipeTests.Swipe(host, 350f, y, -120f);
        _ = host.PumpAndSettle();
        Assert.Equal(SwipeRevealState.Trailing, scene.Revealed[2]);
        await host.TapAsync(UiTarget.At(60f, y));
        _ = host.PumpAndSettle();
        Assert.Equal(SwipeRevealState.Closed, scene.Revealed[2]);
        Assert.Equal(0f, scene.Rows[2]!.CurrentOffset, 0.5f);
    }

    // L13: Dismissible is keyboard-dismissable (Delete) and honors ConfirmDismiss.
    [Fact]
    public async Task Dismissible_DeleteKey_DismissesWithConfirm()
    {
        var scene = new LaneCW3bReorderSwipeTests.TabSwipeScene();
        using RaviaTestHost<LaneCW3bReorderSwipeTests.TabSwipeScene> host = RaviaTestHost.Create(scene, new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();
        await host.TapAsync(UiTarget.ByText("Dismiss me"));
        _ = host.PumpAndSettle();
        Assert.Equal(scene.DismissibleRef!.Id.Value, host.Scene.Interaction.FocusedComponentId);
        LaneCW3bReviewRound2Tests.TabTo(host, scene.DismissibleRef.Id.Value); // round 2: Delete needs keyboard focus
        scene.AllowDismiss = false;
        Key(host, KeyCode.Delete);
        Assert.False(scene.DismissibleRef.IsDismissing);
        scene.AllowDismiss = true;
        Key(host, KeyCode.Delete);
        Assert.True(scene.DismissibleRef.IsDismissing);
        for (int f = 0; f < 90; f++)
        {
            _ = host.AdvanceTime(1f / 60f);
        }

        Assert.Equal(1, scene.Dismissed);
    }

    // L5: reduced motion snaps animated viewer zooms.
    [Fact]
    public void InteractiveViewer_ReducedMotion_SnapsAnimatedZoom()
    {
        var scene = new LaneCW3bViewerTests.ViewerScene { Constrained = true };
        using RaviaTestHost<LaneCW3bViewerTests.ViewerScene> host = RaviaTestHost.Create(scene, new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();
        _ = host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersReducedMotion: true));
        _ = host.PumpAndSettle();
        scene.Controller.ZoomTo(2f, animated: true);
        _ = host.Pump();
        _ = host.Pump();
        Assert.Equal(2f, scene.ViewerRef!.Transform.Scale, 3);
        Assert.False(scene.ViewerRef.IsAnimating);
    }

    // L7: background tap → clickable-child tap → background tap is not a double tap.
    [Fact]
    public async Task DoubleTapSeam_ChildTapBreaksPendingFirstTap()
    {
        var scene = new LaneCW3bViewerTests.ViewerScene { Constrained = true };
        using RaviaTestHost<LaneCW3bViewerTests.ViewerScene> host = RaviaTestHost.Create(scene, new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();
        InteractiveViewer viewer = scene.ViewerRef!;
        UiElementRef vp = (await host.FindByKeyAsync("viewer"))!;
        float bgX = vp.Bounds.X + 30f;
        float bgY = vp.Bounds.Y + 30f;
        float bx = vp.Bounds.X + 100f + 30f; // child box at content (100, 100) 60×44, scale 1
        float by = vp.Bounds.Y + 100f + 22f;

        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Down, bgX, bgY);
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Up, bgX, bgY);
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Down, bx, by);
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Up, bx, by);
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Down, bgX, bgY);
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Up, bgX, bgY);
        _ = host.PumpAndSettle();
        Assert.Equal(1, scene.Clicks);
        Assert.Equal(1f, viewer.Transform.Scale, 3);
    }

    // L14: disabling a compact ColorPicker closes its open popover even when Value is unchanged.
    [Fact]
    public void ColorPicker_DisableWhileCompactOpen_ClosesPopover()
    {
        var scene = new LaneCW3bSplitColorTests.ColorScene { Variant = ColorPickerVariant.Compact, Value = new RgbaColor(10, 20, 30, 255) };
        using RaviaTestHost<LaneCW3bSplitColorTests.ColorScene> host = RaviaTestHost.Create(scene, new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 700f });
        _ = host.PumpAndSettle();
        scene.PickerRef!.Open();
        _ = host.PumpAndSettle();
        Assert.True(scene.PickerRef.IsOpen);
        scene.Disabled = true;
        scene.MarkDirty();
        _ = host.PumpAndSettle();
        Assert.False(scene.PickerRef.IsOpen);
    }

    // L2: once the drag pointer leaves the list, edge auto-scroll stops instead of running on a stale pointer Y.
    [Fact]
    public async Task ReorderableList_PointerLeavesList_StopsAutoScroll()
    {
        var scene = new LaneCW3bReorderSwipeTests.ReorderScene(400);
        using RaviaTestHost<LaneCW3bReorderSwipeTests.ReorderScene> host = RaviaTestHost.Create(scene, new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();
        ReorderableList<LaneCW3bReorderSwipeTests.ReorderItem> list = scene.ListRef!;
        UiElementRef row3 = (await host.FindByTextAsync("Item 3"))!;
        UiElementRef viewport = (await host.FindByKeyAsync("reorder-list"))!;
        float hx = viewport.Bounds.X + viewport.Bounds.Width - 15f;
        float hy = row3.Bounds.Y + (row3.Bounds.Height * 0.5f);
        float vpBottom = viewport.Bounds.Y + viewport.Bounds.Height;
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Down, hx, hy);
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Move, hx, hy + 10f);
        Assert.True(list.IsDragging);
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Move, hx, vpBottom - 20f);
        for (int f = 0; f < 10; f++)
        {
            _ = host.AdvanceTime(1f / 60f);
        }

        Assert.True(list.ScrollOffsetForTest > 0f);
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Move, hx, vpBottom + 400f);
        _ = host.AdvanceTime(1f / 60f);
        _ = host.AdvanceTime(1f / 60f);
        float held = list.ScrollOffsetForTest;
        for (int f = 0; f < 30; f++)
        {
            _ = host.AdvanceTime(1f / 60f);
        }

        Assert.Equal(held, list.ScrollOffsetForTest, 0.5f);
        Assert.True(list.IsDragging);
    }

    /// <summary>Twelve swipeable rows inside a vertical ScrollView (M7).</summary>
    private sealed class SwipeScrollScene : RaviaComponent
    {
        private const int RowCount = 12;
        private const uint ScrollKey = 0x5353_4352u;
        private static readonly SwipeAction[] s_flag = [new("flag", "Flag")];
        private static readonly byte[][] s_labels = Enumerable.Range(0, RowCount).Select(i => System.Text.Encoding.UTF8.GetBytes($"Scroll row {i}")).ToArray();

        private static readonly RenderFragmentDelegate s_content = static (o, ref b, id, _) =>
        {
            var binding = (RowIndex)o;
            _ = b.OpenBox(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(56f), Padding = Edges.All(10f), Background = ColorToken.FromTheme(ThemeColorId.Surface) });
            _ = b.Text(Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) }, s_labels[binding.Index]);
            b.CloseBox();
        };

        private readonly RowIndex[] _bindings = Enumerable.Range(0, RowCount).Select(i => new RowIndex(i)).ToArray();

        public SwipeableRow?[] Rows { get; } = new SwipeableRow?[RowCount];

        public float ScrollY() => TryGetScrollMetrics(ScrollKey, out _, out float oy, out _, out _, out _, out _) ? oy : 0f;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f), Direction = FlexDirection.Column };
            _ = b.OpenBox(in root);
            Style scroll = Style.Default with { Width = Dimension.Percent(100f), FlexGrow = 1f, MinHeight = Dimension.Px(0f) };
            _ = b.OpenScrollView(in scroll, ScrollDirection.Vertical, showScrollbar: true, selfId.Value, ScrollKey);
            Style content = Style.Default with { Width = Dimension.Percent(100f), Direction = FlexDirection.Column, FlexShrink = 0f };
            _ = b.OpenBox(in content);
            for (int i = 0; i < RowCount; i++)
            {
                if (!b.TryGetChild(selfId, 1u, (uint)i + 1u, out SwipeableRow? row, out ComponentId id))
                {
                    row = new SwipeableRow();
                    id = b.MountChild(selfId, 1u, (uint)i + 1u, row);
                }

                Rows[i] = row;
                row.ChildContent = new RenderFragment(_bindings[i], selfId, s_content);
                row.TrailingActions = s_flag;
                row.AriaLabel = "Scroll swipe row";
                b.RenderChild(row, id, paramsChanged: true, forceRender: true);
            }

            b.CloseBox();
            b.CloseScrollView();
            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
        }

        private sealed record RowIndex(int Index);
    }
}
