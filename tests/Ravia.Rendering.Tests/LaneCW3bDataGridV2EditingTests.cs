using Ravia.Controls;
using Ravia.Testing;
using Ravia.Tests;
using Xunit;

namespace Ravia.Rendering.Tests;

/// <summary>C3b pass 2 — <c>&lt;DataGrid&gt;</c> inline editing + the <see cref="IOverlayTabHandler"/> seam (MF7).</summary>
public sealed class LaneCW3bDataGridV2EditingTests
{
    private static float X(int displayCol) => LaneCW3bDataGridV2Tests.ColCenterX(displayCol);

    private static float Y(int displayRow) => LaneCW3bDataGridV2Tests.RowCenterY(displayRow);

    private static bool IsFocused<TScene>(RaviaTestHost<TScene> host, string testId)
        where TScene : RaviaComponent =>
        LaneCW3bReorderSwipeTests.Flatten(host.GetTree().Roots).Any(n => n.TestId == testId && n.IsFocused);

    private static void Key<TScene>(RaviaTestHost<TScene> host, KeyCode key, KeyModifiers mods = KeyModifiers.None)
        where TScene : RaviaComponent
    {
        _ = host.Controller.HandleKeyDown(key, mods);
        _ = host.PumpAndSettle();
    }

    private static void Type<TScene>(RaviaTestHost<TScene> host, string text)
        where TScene : RaviaComponent
    {
        Assert.True(host.Controller.HandleTextInput(System.Text.Encoding.UTF8.GetBytes(text)));
        _ = host.PumpAndSettle();
    }

    private static void ReplaceText<TScene>(RaviaTestHost<TScene> host, string text)
        where TScene : RaviaComponent
    {
        Key(host, KeyCode.A, KeyModifiers.Control);
        Key(host, KeyCode.Backspace);
        Type(host, text);
    }

    [Fact]
    public void DataGridV2_Editing_EnterTabEsc_Validation_FocusRestore()
    {
        // Default EditTriggers = None: double-click is the legacy callback, no editor.
        var plain = new GridV2Scene(20, 5);
        using (RaviaTestHost<GridV2Scene> host = Ravia.Tests.LaneCW3bDataGridV2Tests.CreateHost(plain))
        {
            _ = host.DoubleTapAsync(UiTarget.At(X(1), Y(1)));
            _ = host.PumpAndSettle();
            Assert.Single(plain.DoubleClicks);
            Assert.False(plain.Grid!.IsEditing);
            Key(host, KeyCode.F2);
            Assert.False(plain.Grid.IsEditing);
        }

        var scene = new GridV2Scene(30, 5) { EditTriggers = DataGridEditTrigger.Standard };
        using RaviaTestHost<GridV2Scene> h = Ravia.Tests.LaneCW3bDataGridV2Tests.CreateHost(scene);
        DataGrid grid = scene.Grid!;

        // F2 opens the editor over the active cell with focus inside (select-all on focus ⇒ typing replaces).
        Ravia.Tests.LaneCW3bDataGridV2Tests.Click(h, X(3), Y(0));
        Key(h, KeyCode.F2);
        Assert.True(grid.IsEditing);
        Assert.Equal(new DataGridCell(0, 3), grid.EditingCell);
        Assert.True(IsFocused(h, "datagrid-editor"));
        UiTreeNode editor = LaneCW3bReorderSwipeTests.Flatten(h.GetTree().Roots).First(n => n.TestId == "datagrid-editor");
        Assert.True(editor.OverlayLayer > 0 || editor.IsOverlay || LaneCW3bReorderSwipeTests.Flatten(h.GetTree().Roots).Any(n => n.IsOverlay));
        Assert.InRange(editor.Bounds.X, X(3) - 51f, X(3) - 49f);

        // Invalid value: Enter keeps the editor open with the error (Danger border + text).
        Type(h, "abc");
        Key(h, KeyCode.Enter);
        Assert.True(grid.IsEditing);
        Assert.Equal("Must be a number", grid.EditError);
        Assert.Contains(LaneCW3bReorderSwipeTests.Flatten(h.GetTree().Roots), n => n.Text == "Must be a number");
        Assert.Empty(scene.Edits);

        // Valid value: Enter validates, commits (Reason=Enter), moves down, focus returns to the grid.
        ReplaceText(h, "42");
        Assert.Null(grid.EditError);
        Key(h, KeyCode.Enter);
        Assert.False(grid.IsEditing);
        DataGridCellEditEvent e1 = Assert.Single(scene.Edits);
        Assert.Equal(DataGridEditCommitReason.Enter, e1.Reason);
        Assert.Equal("42", e1.NewText);
        Assert.Equal((0, 3), (e1.RowIndex, e1.ColumnIndex));
        Assert.Equal(42, scene.Value(0, 3));
        Assert.Equal(new DataGridCell(1, 3), scene.Selection.Active);
        Assert.True(IsFocused(h, "v2-grid"));

        // Tab commits and moves right; at the last column it wraps to the next row; Shift+Tab goes back.
        Key(h, KeyCode.F2);
        ReplaceText(h, "7");
        Key(h, KeyCode.Tab);
        Assert.Equal(DataGridEditCommitReason.Tab, scene.Edits[^1].Reason);
        Assert.Equal(new DataGridCell(1, 4), scene.Selection.Active);
        Key(h, KeyCode.F2);
        Assert.True(grid.IsEditing);
        Key(h, KeyCode.Tab);
        Assert.Equal(new DataGridCell(2, 0), scene.Selection.Active);
        Key(h, KeyCode.Enter);
        Assert.True(grid.IsEditing);
        Key(h, KeyCode.Tab, KeyModifiers.Shift);
        Assert.Equal(DataGridEditCommitReason.ShiftTab, scene.Edits[^1].Reason);
        Assert.Equal(new DataGridCell(1, 4), scene.Selection.Active);

        // Escape cancels.
        int edits = scene.Edits.Count;
        Key(h, KeyCode.F2);
        ReplaceText(h, "999");
        Key(h, KeyCode.Escape);
        Assert.False(grid.IsEditing);
        Assert.Equal(edits, scene.Edits.Count);
        Assert.True(IsFocused(h, "v2-grid"));

        // Outside click commits (Close keyCode 0, CommitOnClickOutside default).
        Ravia.Tests.LaneCW3bDataGridV2Tests.Click(h, X(3), Y(3));
        Key(h, KeyCode.F2);
        ReplaceText(h, "5");
        Ravia.Tests.LaneCW3bDataGridV2Tests.Click(h, X(0), Y(6));
        Assert.False(grid.IsEditing);
        Assert.Equal(DataGridEditCommitReason.ClickOutside, scene.Edits[^1].Reason);
        Assert.Equal(5, scene.Value(3, 3));

        // A sort while editing commits first (Programmatic) — the edit lands on the captured data cell.
        Ravia.Tests.LaneCW3bDataGridV2Tests.Click(h, X(3), Y(4));
        Key(h, KeyCode.F2);
        ReplaceText(h, "11");
        grid.SetSort(0, DataGridSortDirection.Ascending);
        _ = h.PumpAndSettle();
        Assert.False(grid.IsEditing);
        Assert.Equal(DataGridEditCommitReason.Programmatic, scene.Edits[^1].Reason);
        Assert.Equal((4, 3), (scene.Edits[^1].RowIndex, scene.Edits[^1].ColumnIndex));
        Assert.Equal(11, scene.Value(4, 3));

        // Double-click opens too (Standard) on the sorted grid, targeting the DATA row under the pointer.
        _ = h.DoubleTapAsync(UiTarget.At(X(1), Y(0)));
        _ = h.PumpAndSettle();
        Assert.True(grid.IsEditing);
        DataGridCellEvent tapped = scene.Clicks[^1];
        Assert.Equal(tapped.RowIndex, grid.EditingCell.RowIndex);
        Assert.Equal(tapped.DisplayRowIndex, grid.GetDisplayRowIndex(grid.EditingCell.RowIndex));
        Assert.Equal(tapped.RowIndex, grid.GetDataRowIndex(tapped.DisplayRowIndex));
        grid.CancelEdit();
        _ = h.PumpAndSettle();
        Assert.False(grid.IsEditing);
    }

    [Fact]
    public void DataGridV2_Editing_SeamOptInOnly_PlainTrappedOverlayStillCyclesTab()
    {
        var scene = new TrapScene();
        using RaviaTestHost<TrapScene> host = RaviaTestHost.Create(scene, new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f });
        _ = host.PumpAndSettle();
        _ = host.PumpAndSettle();
        Assert.True(IsFocused(host, "trap-a"));
        Key(host, KeyCode.Tab);
        Assert.True(IsFocused(host, "trap-b"));
        Key(host, KeyCode.Tab);
        Assert.True(IsFocused(host, "trap-a"));
        Key(host, KeyCode.Tab, KeyModifiers.Shift);
        Assert.True(IsFocused(host, "trap-b"));
        Assert.Equal(3, scene.HandlerCalls);
    }

    /// <summary>A trapped overlay whose owner implements <see cref="IOverlayTabHandler"/> but declines (returns false).</summary>
    private sealed class TrapScene : RaviaComponent, IOverlayTabHandler
    {
        public int HandlerCalls;

        public bool TryHandleOverlayTab(uint overlayStableKey, KeyModifiers modifiers)
        {
            HandlerCalls++;
            return false;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.OpenCol(in root, selfId.Value, 1u);
            Style portal = Style.Default with { Inset = new Edges(40f, float.NaN, float.NaN, 40f), Direction = FlexDirection.Column, GapRow = 8f };
            _ = b.OpenOverlay(in portal, OverlayPlacement.ViewportPoint, 0, dismissOnOutsideClick: false, trapFocus: true, occludesPointer: true, componentId: selfId.Value, stableKey: 2u, eventSlotId: 1);
            Style btn = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(44f), Background = ColorToken.FromTheme(ThemeColorId.Accent) };
            uint a = b.OpenButton(in btn, selfId.Value, 3u, eventSlotId: 2);
            b.SetTestId(a, selfId.Value, 3u, "trap-a");
            b.CloseButton();
            uint bb = b.OpenButton(in btn, selfId.Value, 4u, eventSlotId: 3);
            b.SetTestId(bb, selfId.Value, 4u, "trap-b");
            b.CloseButton();
            b.CloseOverlay();
            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
        }
    }
}
