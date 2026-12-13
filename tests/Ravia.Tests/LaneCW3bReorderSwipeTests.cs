using Ravia.Controls;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>Lane C3b (M8a.2b) Pass 1: <see cref="ReorderableList{TItem}"/> (MF1) and <see cref="SwipeableRow"/>/<see cref="Dismissible"/> (MF2).</summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed partial class LaneCW3bReorderSwipeTests
{
    // ───────────────────────────── MF1: ReorderableList ─────────────────────────────
    [Fact]
    public async Task ReorderableList_VirtualizedDrag_TargetUnderPointer_KeepAlive()
    {
        var scene = new ReorderScene(1000);
        using RaviaTestHost<ReorderScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();
        ReorderableList<ReorderItem> list = scene.ListRef!;

        UiElementRef row3 = (await host.FindByTextAsync("Item 3"))!;
        Assert.NotNull(row3);
        UiElementRef viewport = (await host.FindByKeyAsync("reorder-list"))!;
        float vpBottom = viewport.Bounds.Y + viewport.Bounds.Height;

        // Grip handle (trailing, 28 pt on pointer) is vertically centred on the row.
        float hx = viewport.Bounds.X + viewport.Bounds.Width - 15f;
        float hy = row3.Bounds.Y + (row3.Bounds.Height * 0.5f);
        Assert.Equal(CursorStyle.Grab, host.Scene.ResolveCursor(host.Arena, hx, hy));
        float scrollBeforeDown = list.ScrollOffsetForTest;
        Pointer(host, PointerEventKind.Down, hx, hy);
        Pointer(host, PointerEventKind.Move, hx, hy + 10f);
        Assert.True(list.IsDragging);
        Assert.Equal(scrollBeforeDown, list.ScrollOffsetForTest, 0.5f); // no scroll jump at drag start
        Assert.Equal(3, list.DragIndex);
        Assert.Equal(1, scene.StartCount);

        // Move into the bottom 48 pt auto-scroll zone and hold for 120 frames (forcing an app re-render midway).
        float holdY = vpBottom - 20f;
        for (int i = 1; i <= 4; i++)
        {
            Pointer(host, PointerEventKind.Move, hx, hy + 10f + ((holdY - hy - 10f) * i / 4f));
        }

        float scrollStart = list.ScrollOffsetForTest;
        for (int frame = 0; frame < 120; frame++)
        {
            if (frame == 60)
            {
                scene.MarkDirty();
            }

            _ = host.AdvanceTime(1f / 60f);
        }

        float scrollHeld = list.ScrollOffsetForTest;
        Assert.True(scrollHeld > scrollStart + 400f, $"Edge auto-scroll did not advance (start={scrollStart}, held={scrollHeld}).");
        Assert.True(list.IsDragging, "Drag must survive the source row virtualizing out.");
        Assert.Equal(0, scene.CancelCount);
        // P1-c: the ViewportPoint proxy honours its Inset anchor (left edge of the list viewport), in an overlay layer.
        UiElementRef? proxy = await host.FindByTextAsync("Item 3");
        Assert.NotNull(proxy);
        Assert.True(proxy!.OverlayLayer > 0, "Only the drag proxy (overlay) renders the source item.");
        Assert.InRange(proxy.Bounds.X, viewport.Bounds.X, viewport.Bounds.X + 40f);
        Assert.True(list.FirstWindowIndexForTest > 3, "The source row virtualized out of the mounted window.");

        // Leave the edge zone so scrolling stops, then resolve the item under the pointer.
        float dropY = viewport.Bounds.Y + (viewport.Bounds.Height * 0.5f);
        Pointer(host, PointerEventKind.Move, hx, dropY);
        _ = host.AdvanceTime(1f / 60f);
        _ = host.AdvanceTime(1f / 60f);
        int target = list.TargetIndex;
        Assert.True(target > 20, $"Target {target} should be far below the source after auto-scroll.");
        string underPointer = ItemTextAt(host, dropY);
        Assert.Equal($"Item {scene.Items[target].Id}", underPointer);

        float scrollAtDrop = list.ScrollOffsetForTest;
        Pointer(host, PointerEventKind.Up, hx, dropY);
        _ = host.PumpAndSettle();

        Assert.False(list.IsDragging);
        Assert.Equal(1, scene.ReorderCount);
        Assert.Equal(new ReorderEvent(3, target), scene.LastReorder);
        Assert.Equal("3", scene.Items[target].Id);
        Assert.InRange(list.ScrollOffsetForTest, scrollAtDrop - 80f, scrollAtDrop + 80f);
        UiElementRef dropped = (await host.FindByTextAsync("Item 3"))!;
        Assert.NotNull(dropped);
        Assert.InRange(dropped.Bounds.Y + (dropped.Bounds.Height * 0.5f), dropY - 80f, dropY + 80f);
        Assert.False(list.IsSettling);
        Assert.Equal(0, host.ComponentHost.Animations.ActiveCount);
        Assert.False(host.ComponentHost.HasActiveControlAnimations);
    }

    [Fact]
    public async Task ReorderableList_VirtualizedDrag_TargetUnderPointer_KeepAlive_KeyboardReorder()
    {
        var scene = new ReorderScene(40);
        using RaviaTestHost<ReorderScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();
        ReorderableList<ReorderItem> list = scene.ListRef!;

        await host.TapAsync(UiTarget.ByText("Item 2"));
        _ = host.PumpAndSettle();
        Assert.Equal(list.Id.Value, host.Scene.Interaction.FocusedComponentId);
        uint focusedKey = host.Scene.Interaction.FocusedStableKey;

        await host.SendKeyAsync(KeyCode.Space);
        Assert.Equal(2, list.DragIndex);
        await host.SendKeyAsync(KeyCode.Down);
        _ = host.PumpAndSettle();
        await host.SendKeyAsync(KeyCode.Down);
        _ = host.PumpAndSettle();
        Assert.Equal(2, scene.ReorderCount);
        Assert.Equal(new ReorderEvent(3, 4), scene.LastReorder);
        Assert.Equal("2", scene.Items[4].Id);
        Assert.Equal(4, list.DragIndex);
        Assert.Equal(focusedKey, host.Scene.Interaction.FocusedStableKey); // focus follows the item key

        await host.SendKeyAsync(KeyCode.Escape);
        _ = host.PumpAndSettle();
        Assert.Equal("2", scene.Items[2].Id);
        Assert.Equal(1, scene.CancelCount);
        Assert.Equal(-1, list.DragIndex);

        // Alt+Up moves one step without grabbing; Space/Enter grab-drop.
        await host.SendKeyAsync(KeyCode.Up, KeyModifiers.Alt);
        _ = host.PumpAndSettle();
        Assert.Equal("2", scene.Items[1].Id);
        await host.SendKeyAsync(KeyCode.Enter);
        await host.SendKeyAsync(KeyCode.Up);
        _ = host.PumpAndSettle();
        await host.SendKeyAsync(KeyCode.Enter);
        _ = host.PumpAndSettle();
        Assert.Equal("2", scene.Items[0].Id);
        Assert.Equal(-1, list.DragIndex);
        await host.SendKeyAsync(KeyCode.Up, KeyModifiers.Alt); // already first: no-op
        _ = host.PumpAndSettle();
        Assert.Equal("2", scene.Items[0].Id);

        // CanDrag=false rows refuse keyboard moves; CancelDrag() ends a keyboard grab.
        scene.LockFirst = true;
        scene.MarkDirty();
        _ = host.PumpAndSettle();
        int before = scene.ReorderCount;
        await host.SendKeyAsync(KeyCode.Down, KeyModifiers.Alt);
        _ = host.PumpAndSettle();
        Assert.Equal(before, scene.ReorderCount);
        scene.LockFirst = false;
        scene.MarkDirty();
        _ = host.PumpAndSettle();
        await host.SendKeyAsync(KeyCode.Space);
        Assert.Equal(0, list.DragIndex);
        list.CancelDrag();
        _ = host.PumpAndSettle();
        Assert.Equal(-1, list.DragIndex);

        Assert.Empty(host.RunVisualLint(new VisualLintOptions { Rules = VisualLintRule.All }).Violations);
    }

    [Fact]
    public async Task ReorderableList_TouchLongPress_DropOnSelf_AndCancelAnimatesBack()
    {
        // Mouse-driven test input flips the host to Pointer modality, so pin the whole-row long-press trigger.
        var scene = new ReorderScene(30) { Trigger = ReorderTrigger.LongPress };
        using RaviaTestHost<ReorderScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 390f, LogicalHeight = 700f, InputModality = InputModality.Touch });
        _ = host.PumpAndSettle();
        ReorderableList<ReorderItem> list = scene.ListRef!;

        // Whole-row long-press drag on touch, released on itself → no reorder.
        UiElementRef row1 = (await host.FindByTextAsync("Item 1"))!;
        float x = row1.Bounds.X + 40f;
        float y = row1.Bounds.Y + (row1.Bounds.Height * 0.5f);
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary));
        Assert.True(host.Controller.TickGestureTimers(0.55f));
        _ = host.Pump();
        Pointer(host, PointerEventKind.Move, x, y + 2f);
        Assert.True(list.IsDragging);
        Pointer(host, PointerEventKind.Up, x, y + 2f);
        _ = host.PumpAndSettle();
        Assert.Equal(0, scene.ReorderCount);
        Assert.Equal("1", scene.Items[1].Id);

        // Escape cancels mid-drag: OnReorderCancel fires and rows animate back.
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary));
        Assert.True(host.Controller.TickGestureTimers(0.55f));
        _ = host.Pump();
        Pointer(host, PointerEventKind.Move, x, y + 140f);
        Assert.True(list.IsDragging);
        Assert.True(list.TargetIndex > 1);
        await host.SendKeyAsync(KeyCode.Escape);
        _ = host.PumpAndSettle();
        Pointer(host, PointerEventKind.Up, x, y + 140f);
        _ = host.PumpAndSettle();
        Assert.False(list.IsDragging);
        Assert.Equal(1, scene.CancelCount);
        Assert.Equal(0, scene.ReorderCount);
        Assert.Equal(0, host.ComponentHost.Animations.ActiveCount);

        // ReorderEvent helpers.
        var data = new List<int> { 0, 1, 2, 3 };
        new ReorderEvent(0, 3).ApplyTo(data);
        Assert.Equal(new[] { 1, 2, 3, 0 }, data);
        new ReorderEvent(9, 0).ApplyTo(data);
        Assert.False(new ReorderEvent(2, 2).IsMove);
    }

    // ───────────────────────────── MF2: SwipeableRow / Dismissible ─────────────────────────────
    [Fact]
    public async Task Swipe_Thresholds_Fling_Rtl_Collapse()
    {
        var scene = new SwipeScene();
        using RaviaTestHost<SwipeScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 700f });
        _ = host.PumpAndSettle();

        SwipeableRow row0 = scene.Rows[0]!;
        float y0 = (await host.FindByTextAsync("Row 0"))!.Bounds.Y + 10f;

        // Closed rows emit no action nodes.
        Assert.Null(await host.FindByAriaLabelAsync("Archive"));

        // 30 % of the 160 pt trailing tray closes; 55 % opens (default OpenThreshold 0.5).
        Swipe(host, 300f, y0, -48f);
        Assert.Equal(0f, row0.CurrentOffset, 0.5f);
        Swipe(host, 300f, y0, -88f);
        Assert.Equal(-160f, row0.CurrentOffset, 0.5f);
        Assert.Equal(SwipeRevealState.Trailing, scene.Revealed[0]);
        Assert.NotNull(await host.FindByAriaLabelAsync("Archive"));

        // Activating an action fires OnAction and closes.
        await host.TapAsync(UiTarget.ByAriaLabel("Archive"));
        _ = host.PumpAndSettle();
        Assert.Equal(new SwipeActionEvent("archive", SwipeEdge.Trailing), scene.LastAction);
        Assert.Equal(0f, row0.CurrentOffset, 0.5f);
        Assert.Equal(SwipeRevealState.Closed, scene.Revealed[0]);

        // Row 1 uses OpenThreshold 0.4: 45 % opens.
        SwipeableRow row1 = scene.Rows[1]!;
        float y1 = (await host.FindByTextAsync("Row 1"))!.Bounds.Y + 10f;
        Swipe(host, 300f, y1, -36f);
        Assert.Equal(-80f, row1.CurrentOffset, 0.5f);
        row1.Close(animated: false);
        _ = host.PumpAndSettle();
        Assert.Equal(0f, row1.CurrentOffset, 0.5f);

        // Fling resolution (pure): a short 30 pt flick at ≥ 800 pt/s dismisses a dismissable row; below the bar it closes.
        Assert.Equal(SwipeResolution.DismissTrailing, SwipeGestureState.Resolve(-30f, -850f, 400f, 0f, 80f, 0.5f, 0.6f, 800f, false, true));
        Assert.Equal(SwipeResolution.Close, SwipeGestureState.Resolve(-30f, -700f, 400f, 0f, 80f, 0.5f, 0.6f, 800f, false, true));
        Assert.Equal(SwipeResolution.DismissLeading, SwipeGestureState.Resolve(30f, 900f, 400f, 80f, 0f, 0.5f, 0.6f, 800f, true, false));
        Assert.Equal(SwipeResolution.OpenTrailing, SwipeGestureState.Resolve(-30f, -850f, 400f, 0f, 80f, 0.5f, 0.6f, 800f, false, false));

        // A fast short fling opens the tray (row 1 cannot dismiss).
        Swipe(host, 300f, y1, -30f, steps: 3, stepMs: 5, holdMs: 0);
        Assert.Equal(-80f, row1.CurrentOffset, 0.5f);
        // Fling the other way closes.
        Swipe(host, 200f, y1, 30f, steps: 3, stepMs: 5, holdMs: 0);
        Assert.Equal(0f, row1.CurrentOffset, 0.5f);

        // Rubber band toward an empty side (row 1 has no leading actions): capped at 24 pt while dragging.
        Pointer(host, PointerEventKind.Down, 100f, y1);
        for (int i = 1; i <= 6; i++)
        {
            Pointer(host, PointerEventKind.Move, 100f + (30f * i), y1);
        }

        Assert.InRange(row1.CurrentOffset, 1f, SwipeGestureState.EmptySideRubberCapPt);
        Thread.Sleep(100);
        Pointer(host, PointerEventKind.Up, 280f, y1);
        _ = host.PumpAndSettle();
        Assert.Equal(0f, row1.CurrentOffset, 0.5f);

        // Full swipe (65 % of 400 pt) on row 0 dismisses: GPU slide-out then one-row height collapse (≤ 14 solves).
        float row2YBefore = (await host.FindByTextAsync("Row 2"))!.Bounds.Y;
        Pointer(host, PointerEventKind.Down, 360f, y0);
        for (int i = 1; i <= 8; i++)
        {
            Pointer(host, PointerEventKind.Move, 360f - (32.5f * i), y0);
        }

        Thread.Sleep(100);
        Pointer(host, PointerEventKind.Up, 100f, y0);
        Assert.True(row0.IsDismissing);
        int guard = 0;
        while (row0.Phase != SwipePhase.Collapsing && guard++ < 120)
        {
            _ = host.AdvanceTime(1f / 60f);
        }

        Assert.Equal(SwipePhase.Collapsing, row0.Phase);
        ulong solvesBefore = host.GetFrameMetrics().LayoutSolveCount;
        _ = host.PumpAndSettle();
        ulong collapseSolves = host.GetFrameMetrics().LayoutSolveCount - solvesBefore;
        Assert.InRange(collapseSolves, 1UL, 14UL);
        Assert.Equal(1, scene.DismissCount);
        Assert.Equal(SwipeEdge.Trailing, scene.LastDismissEdge);
        float row2YAfter = (await host.FindByTextAsync("Row 2"))!.Bounds.Y;
        Assert.Equal(row2YBefore - 56f, row2YAfter, 1);
        Assert.Equal(0, host.ComponentHost.Animations.ActiveCount);

        // Keyboard on row 1: Alt+→ (LTR) reveals the leading side (none → closed), Alt+← reveals trailing, Escape closes.
        await host.TapAsync(UiTarget.ByText("Row 1"));
        await host.SendKeyAsync(KeyCode.Left, KeyModifiers.Alt);
        _ = host.PumpAndSettle();
        Assert.Equal(-80f, row1.CurrentOffset, 0.5f);
        await host.SendKeyAsync(KeyCode.Escape);
        _ = host.PumpAndSettle();
        Assert.Equal(0f, row1.CurrentOffset, 0.5f);

        // Row 3 (Dismissible-like full swipe both ways, CollapseOnDismiss=false): Delete key dismisses; OnDismissed right after the slide.
        float row4Y = (await host.FindByTextAsync("Row 4"))!.Bounds.Y;
        await host.TapAsync(UiTarget.ByText("Row 3"));
        await host.SendKeyAsync(KeyCode.Delete);
        _ = host.PumpAndSettle();
        Assert.Equal(2, scene.DismissCount);
        Assert.True(scene.Rows[3]!.IsDismissing);
        Assert.Equal(row4Y, (await host.FindByTextAsync("Row 4"))!.Bounds.Y, 1); // no collapse: the app removes the item

        // RTL: a physical rightward drag on row 4 reveals its logical trailing tray.
        scene.Direction = TextDirection.Rtl;
        scene.MarkDirty();
        _ = host.PumpAndSettle();
        SwipeableRow row4 = scene.Rows[4]!;
        float y4 = (await host.FindByTextAsync("Row 4"))!.Bounds.Y + 10f;
        Swipe(host, 100f, y4, 100f);
        Assert.Equal(-160f, row4.CurrentOffset, 0.5f);
        Assert.Equal(SwipeRevealState.Trailing, scene.Revealed[4]);
        UiElementRef archive = (await host.FindByAriaLabelAsync("Archive"))!;
        Assert.True(archive.Bounds.X < 200f, "RTL trailing tray sits on the physical left.");
        await host.SendKeyAsync(KeyCode.Escape);
        row4.Close();
        _ = host.PumpAndSettle();
        Assert.Equal(0f, row4.CurrentOffset, 0.5f);
        Assert.Equal(SwipeRevealState.Closed, scene.Revealed[4]);
        Assert.Empty(host.RunVisualLint(new VisualLintOptions { Rules = VisualLintRule.All }).Violations);
    }

    [Fact]
    public async Task Swipe_Thresholds_Fling_Rtl_Collapse_NestedTabViewArbitration()
    {
        var scene = new TabSwipeScene();
        using RaviaTestHost<TabSwipeScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();

        // The inner row (registered after the TabView) wins the horizontal pan.
        float yRow = (await host.FindByTextAsync("Swipe me"))!.Bounds.Y + 10f;
        Swipe(host, 350f, yRow, -120f);
        Assert.Equal(0, scene.SelectedIndex);
        Assert.Equal(-80f, scene.Row!.CurrentOffset, 0.5f);
        scene.Row.Close(animated: false);
        _ = host.PumpAndSettle();

        // A disabled row declines, so the same gesture pages the TabView.
        float yDisabled = (await host.FindByTextAsync("Disabled row"))!.Bounds.Y + 10f;
        Swipe(host, 360f, yDisabled, -260f, steps: 8);
        Assert.Equal(1, scene.SelectedIndex);
        Assert.Equal(0f, scene.DisabledRow!.CurrentOffset, 0.01f);

        // Dismissible: ConfirmDismiss veto springs back; allowed swipe dismisses (end-to-start only).
        scene.SelectedIndex = 0;
        scene.MarkDirty();
        _ = host.PumpAndSettle();
        float yDis = (await host.FindByTextAsync("Dismiss me"))!.Bounds.Y + 10f;
        scene.AllowDismiss = false;
        Swipe(host, 360f, yDis, -220f);
        Assert.Equal(0f, scene.DismissibleRef!.CurrentOffset, 0.5f);
        Assert.Equal(0, scene.Dismissed);
        Swipe(host, 40f, yDis, 200f); // start-to-end not allowed: rubber band only
        Assert.Equal(0f, scene.DismissibleRef.CurrentOffset, 0.5f);
        Assert.Equal(0, scene.SelectedIndex);
        scene.AllowDismiss = true;
        Swipe(host, 360f, yDis, -220f);
        Assert.Equal(1, scene.Dismissed);
        Assert.True(scene.DismissibleRef.IsDismissing);
    }

    internal static void Pointer<TScene>(RaviaTestHost<TScene> host, PointerEventKind kind, float x, float y)
        where TScene : RaviaComponent
    {
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(kind, x, y, PointerButton.Primary));
        _ = host.Pump();
    }

    /// <summary>Horizontal swipe; real-time sleeps feed the Stopwatch-based pan velocity (hold ≥ 80 ms ⇒ zero velocity).</summary>
    internal static void Swipe<TScene>(RaviaTestHost<TScene> host, float x, float y, float dx, int steps = 6, int stepMs = 0, int holdMs = 120)
        where TScene : RaviaComponent
    {
        Pointer(host, PointerEventKind.Down, x, y);
        for (int i = 1; i <= steps; i++)
        {
            if (stepMs > 0)
            {
                Thread.Sleep(stepMs);
            }

            Pointer(host, PointerEventKind.Move, x + (dx * i / steps), y);
        }

        if (holdMs > 0)
        {
            Thread.Sleep(holdMs);
        }

        Pointer(host, PointerEventKind.Up, x + dx, y);
        _ = host.PumpAndSettle();
    }

    /// <summary>Text of the (undisplaced, layout-space) row slot containing <paramref name="y"/>: the last row label starting at or above it.</summary>
    private static string ItemTextAt<TScene>(RaviaTestHost<TScene> host, float y)
        where TScene : RaviaComponent
    {
        string? best = null;
        float bestY = float.NegativeInfinity;
        foreach (UiTreeNode node in Flatten(host.GetTree().Roots))
        {
            if (node.Text is { } text && text.StartsWith("Item ", StringComparison.Ordinal) && !node.IsOverlay &&
                node.OverlayLayer == 0 && node.Bounds.Y - ReorderScene.LabelInsetPt <= y && node.Bounds.Y > bestY)
            {
                best = text;
                bestY = node.Bounds.Y;
            }
        }

        return best ?? string.Empty;
    }

    internal static IEnumerable<UiTreeNode> Flatten(IReadOnlyList<UiTreeNode> nodes)
    {
        foreach (UiTreeNode n in nodes)
        {
            yield return n;
            foreach (UiTreeNode c in Flatten(n.Children))
            {
                yield return c;
            }
        }
    }
}
