using Ravia.Controls;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>C3b review round 2 regressions (deferred-commit invalidation, drain latch, safe Dismissible keys, header equality, …).</summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCW3bReviewRound2Tests
{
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

    private static bool HasEditorOverlay<TScene>(RaviaTestHost<TScene> host)
        where TScene : RaviaComponent =>
        LaneCW3bReorderSwipeTests.Flatten(host.GetTree().Roots).Any(n => n.TestId == "datagrid-editor");

    /// <summary>Tabs until keyboard focus rests on <paramref name="componentId"/>.</summary>
    internal static void TabTo<TScene>(RaviaTestHost<TScene> host, uint componentId)
        where TScene : RaviaComponent
    {
        for (int i = 0; i < 40; i++)
        {
            if (host.Scene.Interaction.FocusedComponentId == componentId && host.Scene.Interaction.IsKeyboardFocus)
            {
                return;
            }

            Key(host, KeyCode.Tab);
        }

        Assert.Fail("Tab never reached the component.");
    }

    // A-M1: a deferred programmatic commit that fails with the *same* error still removes the editor overlay.
    [Fact]
    public void DataGrid_DeferredCommit_RepeatedValidationError_RemovesEditorOverlay()
    {
        var scene = new GridV2Scene(500, 5) { EditTriggers = DataGridEditTrigger.Standard };
        using RaviaTestHost<GridV2Scene> h = LaneCW3bDataGridV2Tests.CreateHost(scene);
        DataGrid grid = scene.Grid!;

        LaneCW3bDataGridV2Tests.Click(h, X(3), Y(0));
        Key(h, KeyCode.F2);
        ReplaceText(h, "abc");
        Key(h, KeyCode.Enter); // "Must be a number" — the editor stays open with the error.
        Assert.True(grid.IsEditing);
        Assert.True(HasEditorOverlay(h));

        Assert.False(h.ComponentHost.IsComponentDirty(grid.Id));

        // Post-frame drain of a deferred programmatic commit (e.g. the edited cell scrolled out) → same error → discarded.
        grid.RunDeferredCommitDrainForTest();
        Assert.False(grid.IsEditing);
        Assert.True(h.ComponentHost.IsComponentDirty(grid.Id), "The discarded edit did not invalidate the grid.");
        _ = h.Pump();
        Assert.False(HasEditorOverlay(h), "The closed editor's overlay stayed on screen.");
        Assert.Empty(scene.Edits);
    }

    // A-M2: a post-prune enqueue that was dropped (no host / full queue) must not latch deferred work forever.
    [Fact]
    public void DataGrid_DroppedDeferredDrainEnqueue_IsRequeuedOnNextRender()
    {
        var scene = new GridV2Scene(500, 5) { EditTriggers = DataGridEditTrigger.Standard };
        using RaviaTestHost<GridV2Scene> h = LaneCW3bDataGridV2Tests.CreateHost(scene);
        DataGrid grid = scene.Grid!;

        LaneCW3bDataGridV2Tests.Click(h, X(3), Y(0));
        Key(h, KeyCode.F2);
        ReplaceText(h, "31");
        grid.DropDeferredDrainEnqueueForTest = true;
        grid.ScrollCellIntoView(200, 3);
        Settle(h);
        scene.Rerender();
        Settle(h);

        Assert.False(grid.DropDeferredDrainEnqueueForTest);
        Assert.False(grid.IsEditing);
        DataGridCellEditEvent edit = Assert.Single(scene.Edits);
        Assert.Equal((DataGridEditCommitReason.Programmatic, "31"), (edit.Reason, edit.NewText));

        // Later deferred work still flows (selection re-expansion after a sort).
        grid.ScrollCellIntoView(0, 0);
        Settle(h);
        LaneCW3bDataGridV2Tests.Click(h, X(1), 19f, KeyModifiers.Meta);
        grid.SetSort(0, DataGridSortDirection.Ascending);
        Settle(h);
        Assert.Equal(grid.CurrentSelection, scene.Selection);
    }

    // B-L3: drag-selection edge auto-scroll raises SelectionChanged after the frame, never inside Render.
    [Fact]
    public void DataGrid_DragSelectAutoScroll_RaisesSelectionChangedOutOfRender()
    {
        var scene = new GridV2Scene(200, 12);
        using RaviaTestHost<GridV2Scene> h = LaneCW3bDataGridV2Tests.CreateHost(scene);
        DataGrid grid = scene.Grid!;

        _ = h.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, X(0), Y(0), PointerButton.Primary));
        _ = h.Pump();
        _ = h.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 630f, 335f, PointerButton.Primary));
        _ = h.Pump();
        scene.CallbackInRender = false;
        _ = h.AdvanceTime(0.4f, stepSeconds: 1f / 60f);
        _ = h.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 630f, 335f, PointerButton.Primary));
        Settle(h);

        Assert.True(grid.CurrentSelection.MaxRow > 6, $"auto-scroll did not extend the selection ({grid.CurrentSelection})");
        Assert.Equal(grid.CurrentSelection, scene.Selection);
        Assert.False(scene.CallbackInRender, "SelectionChanged ran inside DataGrid.Render.");
    }

    // A-L1: a sort while an off-screen row awaits its exact re-measure keeps the row's last height (no estimate jump).
    [Fact]
    public void DataGrid_MeasuredRowAwaitingRemeasure_KeepsHeightAcrossSort()
    {
        var scene = new GridV2Scene(200, 5) { HeightMode = DataGridRowHeightMode.Measured, MeasuredColumn = 1 };
        using RaviaTestHost<GridV2Scene> h = LaneCW3bDataGridV2Tests.CreateHost(scene);
        DataGrid grid = scene.Grid!;
        float H(int dataRow) => grid.RowLayout.GetHeight(grid.GetDisplayRowIndex(dataRow));

        grid.ScrollCellIntoView(151, 0);
        Settle(h);
        grid.ScrollCellIntoView(0, 0);
        Settle(h);
        Assert.Equal(GridV2Scene.MeasuredHeight(151) + 2f, H(151), 0.5f);

        grid.InvalidateRowHeight(151);
        Settle(h);
        grid.SetSort(2, DataGridSortDirection.Ascending);
        Settle(h);
        Assert.True(grid.HasSortPermutation);
        Assert.Equal(GridV2Scene.MeasuredHeight(151) + 2f, H(151), 0.5f);
    }

    // A-L2: a horizontal range change never downgrades a pending exact re-measure to grow-only.
    [Fact]
    public void DataGrid_MeasuredExactRemeasure_SurvivesHorizontalRangeChange()
    {
        var scene = new GridV2Scene(200, 12) { HeightMode = DataGridRowHeightMode.Measured, MeasuredColumn = 1 };
        using RaviaTestHost<GridV2Scene> h = LaneCW3bDataGridV2Tests.CreateHost(scene);
        DataGrid grid = scene.Grid!;
        float H(int dataRow) => grid.RowLayout.GetHeight(grid.GetDisplayRowIndex(dataRow));

        // Row 151 measured with grown content, then scrolled away.
        scene.BoostRow = 151;
        scene.MeasuredBoost = 40f;
        scene.Rerender();
        grid.ScrollCellIntoView(151, 0);
        Settle(h);
        Assert.Equal(GridV2Scene.MeasuredHeight(151) + 2f + 40f, H(151), 0.5f);
        grid.ScrollCellIntoView(0, 0);
        Settle(h);

        // Content shrinks and the app invalidates the row (exact); a horizontal scroll follows before it is realized.
        scene.MeasuredBoost = 0f;
        scene.Rerender();
        grid.InvalidateRowHeight(151);
        Settle(h);
        grid.ScrollCellIntoView(0, 11);
        Settle(h);
        grid.ScrollCellIntoView(151, 0);
        Settle(h);
        Assert.Equal(GridV2Scene.MeasuredHeight(151) + 2f, H(151), 0.5f);
    }

    // B-L1: Alt+S without an active cell is a no-op (it used to sort column 0).
    [Fact]
    public void DataGrid_SortChord_WithoutActiveCell_IsNoOp()
    {
        var scene = new GridV2Scene(30, 5);
        using RaviaTestHost<GridV2Scene> h = LaneCW3bDataGridV2Tests.CreateHost(scene);
        DataGrid grid = scene.Grid!;

        LaneCW3bDataGridV2Tests.Click(h, X(2), Y(1));
        scene.Selection = DataGridCellRange.Empty;
        scene.Rerender();
        Settle(h, 2);
        Assert.True(grid.CurrentSelection.IsEmpty);
        Key(h, KeyCode.S, KeyModifiers.Alt);
        Assert.Empty(grid.CurrentSortDescriptors);
        Assert.False(grid.HasSortPermutation);
    }

    // B-M1: only an unmodified Delete with keyboard focus dismisses; click focus, Backspace and chords never do.
    [Fact]
    public async Task Dismissible_OnlyUnmodifiedDeleteWithKeyboardFocus_Dismisses()
    {
        var scene = new LaneCW3bReorderSwipeTests.TabSwipeScene { AllowDismiss = true };
        using RaviaTestHost<LaneCW3bReorderSwipeTests.TabSwipeScene> host = RaviaTestHost.Create(scene, new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();
        Dismissible dismissible = scene.DismissibleRef!;

        // Click focus (pointer modality): Delete does nothing.
        await host.TapAsync(UiTarget.ByText("Dismiss me"));
        _ = host.PumpAndSettle();
        Assert.Equal(dismissible.Id.Value, host.Scene.Interaction.FocusedComponentId);
        Key(host, KeyCode.Delete);
        Assert.False(dismissible.IsDismissing);

        TabTo(host, dismissible.Id.Value);
        Key(host, KeyCode.Backspace);
        Key(host, KeyCode.Delete, KeyModifiers.Shift);
        Key(host, KeyCode.Delete, KeyModifiers.Meta);
        Key(host, KeyCode.Delete, KeyModifiers.Control);
        Assert.False(dismissible.IsDismissing);
        Key(host, KeyCode.Delete);
        Assert.True(dismissible.IsDismissing);
    }

    // B-L4 + B-L5: the tap-to-close foreground is a Button; Dismissible always exposes a labelled Group.
    [Fact]
    public async Task SwipeRows_AccessibilityRolesAndDefaultLabels()
    {
        var scene = new LaneCW3bReorderSwipeTests.TabSwipeScene();
        using RaviaTestHost<LaneCW3bReorderSwipeTests.TabSwipeScene> host = RaviaTestHost.Create(scene, new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();
        uint dismissId = scene.DismissibleRef!.Id.Value;
        UiTreeNode group = LaneCW3bReorderSwipeTests.Flatten(host.GetTree().Roots).First(n => n.ComponentId == dismissId && n.Role == AccessibilityRole.Group);
        Assert.Equal("Dismissible item", group.AriaLabel);

        float yRow = (await host.FindByTextAsync("Swipe me"))!.Bounds.Y + 10f;
        LaneCW3bReorderSwipeTests.Swipe(host, 350f, yRow, -120f);
        _ = host.PumpAndSettle();
        Assert.Equal(-80f, scene.Row!.CurrentOffset, 0.5f);
        uint rowId = scene.Row.Id.Value;
        UiTreeNode close = LaneCW3bReorderSwipeTests.Flatten(host.GetTree().Roots).First(n => n.ComponentId == rowId && n.AriaLabel == "Close actions");
        Assert.Equal(AccessibilityRole.Button, close.Role);
    }

    // B-M2: header equality includes the independent sort state; display indices stay excluded everywhere.
    [Fact]
    public void DataGridContexts_EqualitySemantics()
    {
        var header = new DataGridHeaderContext(-1, 2, DataGridRegion.ColumnHeader, false) { DisplayIndex = 2 };
        Assert.Equal(header, header with { DisplayIndex = 5 });
        Assert.Equal(header.GetHashCode(), (header with { DisplayIndex = 5 }).GetHashCode());
        Assert.NotEqual(header, header with { SortDirection = DataGridSortDirection.Ascending });
        Assert.NotEqual(header, header with { SortPriority = 1 });
        Assert.NotEqual(
            header with { SortDirection = DataGridSortDirection.Ascending, SortPriority = 1 },
            header with { SortDirection = DataGridSortDirection.Descending, SortPriority = 1 });
        Assert.NotEqual(header, header with { IsHighlighted = true });

        var cell = new DataGridCellContext(3, 1, true, false) { DisplayRowIndex = 3, DisplayColumnIndex = 1 };
        Assert.Equal(cell, cell with { DisplayRowIndex = 9, DisplayColumnIndex = 0 });
        Assert.Equal(cell.GetHashCode(), (cell with { DisplayRowIndex = 9 }).GetHashCode());
        Assert.NotEqual(cell, cell with { IsActiveCell = true });

        var evt = new DataGridCellEvent(3, 1, KeyModifiers.None) { DisplayRowIndex = 3, DisplayColumnIndex = 1 };
        Assert.Equal(evt, evt with { DisplayRowIndex = 7, DisplayColumnIndex = 4 });
        Assert.Equal(evt.GetHashCode(), (evt with { DisplayColumnIndex = 4 }).GetHashCode());
        Assert.NotEqual(evt, evt with { Modifiers = KeyModifiers.Shift });
    }
}
