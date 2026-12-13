using Ravia.Controls;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>Lane C3b (M8a.2b) Pass 2: MF8 (c, f, g) steady-state 0 B GC and the pass-2 lint-gate scenes.</summary>
public sealed partial class LaneCW3bZeroGcAndLintTests
{
    private static readonly byte[] s_typed = "123"u8.ToArray();

    // (c) Viewer pinch / pan + inertia / Ctrl+wheel.
    private static async Task AssertViewerZeroGcAsync()
    {
        var scene = new LaneCW3bViewerTests.ViewerScene { Constrained = false, ContentW = 800f, ContentH = 600f };
        using RaviaTestHost<LaneCW3bViewerTests.ViewerScene> host = RaviaTestHost.Create(scene, new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 800f });
        _ = host.PumpAndSettle();
        UiElementRef vp = (await host.FindByKeyAsync("viewer"))!;
        float fx = vp.Bounds.X + 200f;
        float fy = vp.Bounds.Y + 150f;

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            _ = host.Controller.HandlePinchEvent(new PinchInputEvent(GesturePhase.Began, fx, fy, 1f, modality: InputModality.Pointer));
            _ = host.Controller.HandlePinchEvent(new PinchInputEvent(GesturePhase.Changed, fx, fy, 1.25f, modality: InputModality.Pointer));
            _ = host.Pump();
            _ = host.Controller.HandlePinchEvent(new PinchInputEvent(GesturePhase.Changed, fx, fy, 0.8f, deltaX: 3f, modality: InputModality.Pointer));
            _ = host.Pump();
            _ = host.Controller.HandlePinchEvent(new PinchInputEvent(GesturePhase.Ended, fx, fy, 1f, modality: InputModality.Pointer));
            _ = host.Pump();
        }, warmupIterations: Warmup, measuredIterations: Measured);

        scene.Controller.ZoomTo(2f, animated: false);
        _ = host.PumpAndSettle();
        int dir = 0;
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            float s = (dir++ & 1) == 0 ? -1f : 1f;
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, fx, fy, PointerButton.Primary));
            _ = host.Pump();
            for (int i = 1; i <= 4; i++)
            {
                _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, fx + (s * 30f * i), fy, PointerButton.Primary));
                _ = host.Pump();
            }

            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, fx + (s * 120f), fy, PointerButton.Primary));
            for (int f = 0; f < 30; f++)
            {
                _ = host.AdvanceTime(1f / 60f);
            }
        }, warmupIterations: Warmup, measuredIterations: Measured);

        int wheel = 0;
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            float dy = (wheel++ & 1) == 0 ? 40f : -40f;
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Scroll, fx, fy, PointerButton.None, KeyModifiers.Control, 0f, dy));
            _ = host.Pump();
        }, warmupIterations: Warmup, measuredIterations: Measured);
        Assert.InRange(scene.ViewerRef!.Transform.Scale, 1f, 4f);
    }

    // (f) Grid resize, header reorder, sort toggle with permutation rebuild, Measured scrolling, editor open → type → Esc.
    private static void AssertGridZeroGc()
    {
        const float headerY = 19f;
        var scene = new GridV2Scene(2000, 8);
        using (RaviaTestHost<GridV2Scene> host = LaneCW3bDataGridV2Tests.CreateHost(scene))
        {
            float edge = 101f;
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, edge, headerY, PointerButton.Primary));
            _ = host.Pump();
            int step = 0;
            ZeroGcAssert.AssertZeroAllocations(() =>
            {
                float d = ((step++ & 3) - 1.5f) * 12f;
                _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, edge + 20f + d, headerY, PointerButton.Primary));
                _ = host.Pump();
            }, warmupIterations: Warmup, measuredIterations: Measured);
            Assert.True(scene.Grid!.IsResizingColumn);
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, edge + 20f, headerY, PointerButton.Primary));
            _ = host.PumpAndSettle();

            float hx = 1f + scene.Grid.DataColumnWidth(0) + 50f;
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, hx, headerY, PointerButton.Primary));
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, hx + 20f, headerY, PointerButton.Primary));
            _ = host.Pump();
            Assert.True(scene.Grid.IsReorderingColumn);
            step = 0;
            ZeroGcAssert.AssertZeroAllocations(() =>
            {
                float x = hx + 60f + ((step++ & 3) * 70f);
                _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, x, headerY, PointerButton.Primary));
                _ = host.Pump();
            }, warmupIterations: Warmup, measuredIterations: Measured);
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, hx, headerY, PointerButton.Primary));
            _ = host.PumpAndSettle();

            int rebuilds = scene.Grid.SortRebuildCount;
            ZeroGcAssert.AssertZeroAllocations(() =>
            {
                LaneCW3bDataGridV2Tests.Click(host, 50f, headerY);
            }, warmupIterations: Warmup, measuredIterations: Measured);
            Assert.True(scene.Grid.SortRebuildCount > rebuilds);
        }

        var editing = new GridV2Scene(200, 5) { EditTriggers = DataGridEditTrigger.Standard };
        using (RaviaTestHost<GridV2Scene> host = LaneCW3bDataGridV2Tests.CreateHost(editing))
        {
            LaneCW3bDataGridV2Tests.Click(host, LaneCW3bDataGridV2Tests.ColCenterX(1), LaneCW3bDataGridV2Tests.RowCenterY(1));
            ZeroGcAssert.AssertZeroAllocations(() =>
            {
                _ = host.Controller.HandleKeyDown(KeyCode.F2, KeyModifiers.None);
                _ = host.PumpAndSettle();
                _ = host.Controller.HandleTextInput(s_typed);
                _ = host.Pump();
                _ = host.Controller.HandleKeyDown(KeyCode.Escape, KeyModifiers.None);
                _ = host.PumpAndSettle();
            }, warmupIterations: Warmup, measuredIterations: Measured);
            Assert.False(editing.Grid!.IsEditing);
            Assert.Empty(editing.Edits);
        }

        var measured = new GridV2Scene(10_000, 4) { HeightMode = DataGridRowHeightMode.Measured, MeasuredColumn = 2 };
        using (RaviaTestHost<GridV2Scene> host = LaneCW3bDataGridV2Tests.CreateHost(measured))
        {
            float cx = LaneCW3bDataGridV2Tests.ColCenterX(1);
            float cy = LaneCW3bDataGridV2Tests.RowCenterY(2);
            ZeroGcAssert.AssertZeroAllocations(() =>
            {
                _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Scroll, cx, cy, PointerButton.None, KeyModifiers.None, 0f, -90f));
                _ = host.Pump();
                _ = host.Pump();
            }, warmupIterations: Warmup, measuredIterations: Measured);
            Assert.True(measured.Grid!.RenderedScrollY > 300f);
        }
    }

    // (g) RowCount 10,000 → 12,000 (growth frame excluded) → 11,000 → 12,000 → 9,000 → re-sort, all 0 B.
    private static void AssertRowCountChangeZeroGc(DataGridRowHeightMode mode)
    {
        var scene = new GridV2Scene(10_000, 4, capacityRows: 12_000) { HeightMode = mode, MeasuredColumn = mode == DataGridRowHeightMode.Measured ? 1 : -1 };
        using RaviaTestHost<GridV2Scene> host = LaneCW3bDataGridV2Tests.CreateHost(scene);
        LaneCW3bDataGridV2Tests.Click(host, 50f, 19f);
        Assert.True(scene.Grid!.HasSortPermutation);
        scene.Rows = 12_000;
        scene.Rerender();
        _ = host.PumpAndSettle();

        int[] counts = [11_000, 12_000, 9_000];
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            foreach (int count in counts)
            {
                scene.Rows = count;
                scene.Rerender();
                _ = host.Pump();
            }

            scene.SortVersion++;
            scene.Rerender();
            _ = host.Pump();
            scene.Rows = 12_000;
            scene.Rerender();
            _ = host.Pump();
        }, warmupIterations: Warmup, measuredIterations: Measured);
        Assert.Equal(12_000, scene.Grid.GetDisplayRowIndex(scene.Grid.GetDataRowIndex(11_999)) + 1);
    }

    /// <summary>Pass-2 lint scenes: zoomed viewer, grid editor with an error, grid under RTL.</summary>
    private static async Task LintPass2ScenesAsync(
        (float W, float H, InputModality Mod)[] viewports,
        RaviaThemeMode[] themes,
        VisualLintOptions rules)
    {
        var viewer = new LaneCW3bViewerTests.ViewerScene { ViewerWidth = 360f };
        using (RaviaTestHost<LaneCW3bViewerTests.ViewerScene> host = RaviaTestHost.Create(viewer, new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 800f }))
        {
            _ = host.PumpAndSettle();
            viewer.Controller.ZoomTo(2f, animated: false);
            _ = host.PumpAndSettle();
            Assert.Equal(2f, viewer.ViewerRef!.Transform.Scale, 2);
            await LintAcrossAsync(host, "zoomed viewer", viewports, themes, rules);
        }

        var editor = new GridV2Scene(100, 5) { EditTriggers = DataGridEditTrigger.Standard, HeaderH = 44f };
        using (RaviaTestHost<GridV2Scene> host = LaneCW3bDataGridV2Tests.CreateHost(editor, 640f, 600f))
        {
            DataGrid grid = editor.Grid!;
            Assert.True(grid.BeginEdit(1, 3));
            _ = host.PumpAndSettle();
            _ = host.Controller.HandleTextInput("abc"u8.ToArray());
            _ = host.Controller.HandleKeyDown(KeyCode.Enter, KeyModifiers.None);
            _ = host.PumpAndSettle();
            Assert.True(grid.IsEditing);
            Assert.NotNull(grid.EditError);
            await LintAcrossAsync(host, "grid editor with error", viewports, themes, rules);
            Assert.True(grid.IsEditing);
        }

        var rtl = new GridV2Scene(100, 6) { Direction = TextDirection.Rtl, HeaderH = 44f, CanResize = true, CanReorder = true };
        using (RaviaTestHost<GridV2Scene> host = LaneCW3bDataGridV2Tests.CreateHost(rtl, 640f, 600f))
        {
            LaneCW3bDataGridV2Tests.Click(host, 50f, 23f);
            Assert.True(rtl.Grid!.HasSortPermutation);
            await LintAcrossAsync(host, "grid under RTL", viewports, themes, rules);
        }
    }
}
