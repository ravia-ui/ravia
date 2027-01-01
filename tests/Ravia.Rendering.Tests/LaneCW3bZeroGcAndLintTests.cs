using Ravia.Controls;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

/// <summary>Lane C3b (M8a.2b): MF8 (a–g) steady-state 0 B GC and the AGENTS.md visual-lint / AOT self-check gate.</summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed partial class LaneCW3bZeroGcAndLintTests
{
    private const int Warmup = 4;
    private const int Measured = 10;

    // ───────────────────────────── MF8 (Pass 1) ─────────────────────────────
    [Fact]
    public async Task LaneCW3b_SteadyState_ZeroGcAllocations()
    {
        await AssertReorderZeroGcAsync();
        AssertSwipeZeroGc();
        await AssertSplitZeroGcAsync(SplitOrientation.Horizontal, "Resize side pane");
        await AssertSplitZeroGcAsync(SplitOrientation.Vertical, "Resize top pane");
        await AssertColorZeroGcAsync();
        await AssertViewerZeroGcAsync();
        AssertGridZeroGc();
        AssertRowCountChangeZeroGc(DataGridRowHeightMode.Provided);
        AssertRowCountChangeZeroGc(DataGridRowHeightMode.Measured);
    }

    // (a) Reorder drag + displacement + edge auto-scroll + keyboard step.
    private static async Task AssertReorderZeroGcAsync()
    {
        var scene = new Ravia.Tests.LaneCW3bReorderSwipeTests.ReorderScene(1000);
        using RaviaTestHost<Ravia.Tests.LaneCW3bReorderSwipeTests.ReorderScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();
        ReorderableList<Ravia.Tests.LaneCW3bReorderSwipeTests.ReorderItem> list = scene.ListRef!;

        UiElementRef viewport = (await host.FindByKeyAsync("reorder-list"))!;
        UiElementRef row3 = (await host.FindByTextAsync("Item 3"))!;
        float hx = viewport.Bounds.X + viewport.Bounds.Width - 15f;
        float hy = row3.Bounds.Y + (row3.Bounds.Height * 0.5f);
        Ravia.Tests.LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Down, hx, hy);
        Ravia.Tests.LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Move, hx, hy + 10f);
        Assert.True(list.IsDragging);

        // Displacement: alternate the pointer across neighbouring rows (target changes each frame).
        int step = 0;
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            float y = hy + 40f + ((step++ & 3) * 50f);
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, hx, y, PointerButton.Primary));
            _ = host.AdvanceTime(1f / 60f);
        }, warmupIterations: Warmup, measuredIterations: Measured);

        // Edge auto-scroll: hold in the bottom zone (rows virtualize in/out while the source stays alive).
        float holdY = viewport.Bounds.Y + viewport.Bounds.Height - 20f;
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, hx, holdY, PointerButton.Primary));
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            for (int f = 0; f < 4; f++)
            {
                _ = host.AdvanceTime(1f / 60f);
            }
        }, warmupIterations: Warmup, measuredIterations: Measured);
        Assert.True(list.IsDragging);

        Ravia.Tests.LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Up, hx, holdY);
        _ = host.PumpAndSettle();
        Assert.False(list.IsDragging);

        // Keyboard step: grab a visible row, then alternate Down/Up (each a single-step commit).
        list.CancelDrag();
        scene.MarkDirty();
        _ = host.PumpAndSettle();
        UiElementRef first = (await host.FindByAriaLabelAsync("Reorderable items"))!;
        Assert.NotNull(first);
        UiElementRef? anyRow = null;
        foreach (UiTreeNode node in LaneCW3bReorderSwipeTests.Flatten(host.GetTree().Roots))
        {
            if (node.Text is { Length: > 5 } t && t.StartsWith("Item ", StringComparison.Ordinal) && node.Bounds.Y > viewport.Bounds.Y + 60f)
            {
                anyRow = await host.FindByTextAsync(t);
                break;
            }
        }

        Assert.NotNull(anyRow);
        await host.TapAsync(UiTarget.At(anyRow!.Bounds.X + 4f, anyRow.Bounds.Y + 4f));
        await host.SendKeyAsync(KeyCode.Space);
        _ = host.PumpAndSettle();
        int baseline = scene.ReorderCount;
        int keyStep = 0;

        // The in-memory announcer test double records into a List; clearing each step keeps its capacity (the
        // control's own "Moved to position N of M." strings are cached per position, so steady steps are 0 B).
        var announcer = host.ComponentHost.Bridge.AccessibilityAnnouncer as Ravia.Bridge.InMemoryAccessibilityAnnouncer;
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            announcer?.Clear();
            KeyCode k = (keyStep++ & 1) == 0 ? KeyCode.Down : KeyCode.Up;
            _ = host.Controller.HandleKeyDown(k);
            _ = host.AdvanceTime(1f / 60f);
        }, warmupIterations: Warmup, measuredIterations: Measured);
        Assert.Equal(baseline + Warmup + Measured, scene.ReorderCount);
    }

    // (b) Swipe pan, settle, full-swipe dismiss slide and collapse (one fresh row per iteration).
    private static void AssertSwipeZeroGc()
    {
        var scene = new DismissStackScene(Warmup + Measured + 4);
        using RaviaTestHost<DismissStackScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 1200f });
        _ = host.PumpAndSettle();

        // Pan + settle-back on the top row (below the open threshold, zero velocity after the hold).
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            Ravia.Tests.LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Down, 300f, 28f);
            for (int i = 1; i <= 4; i++)
            {
                Ravia.Tests.LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Move, 300f - (i * 12f), 28f);
            }

            Thread.Sleep(90);
            Ravia.Tests.LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Up, 300f - 48f, 28f);
            for (int f = 0; f < 40; f++)
            {
                _ = host.AdvanceTime(1f / 60f);
            }
        }, warmupIterations: Warmup, measuredIterations: Measured);
        Assert.Equal(0, scene.DismissCount);

        // Full swipe past 60 % of the width: slide-out, collapse, OnDismissed. Collapsed rows keep the next row at y = 0.
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            Ravia.Tests.LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Down, 380f, 28f);
            for (int i = 1; i <= 6; i++)
            {
                Ravia.Tests.LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Move, 380f - (i * 50f), 28f);
            }

            Thread.Sleep(90);
            Ravia.Tests.LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Up, 80f, 28f);
            for (int f = 0; f < 60; f++)
            {
                _ = host.AdvanceTime(1f / 60f);
            }
        }, warmupIterations: Warmup, measuredIterations: Measured);
        Assert.Equal(Warmup + Measured, scene.DismissCount);
        Assert.Equal(0, host.ComponentHost.Animations.ActiveCount);
    }

    // (d) SplitView drag + keys, horizontal and vertical.
    private static async Task AssertSplitZeroGcAsync(SplitOrientation orientation, string dividerLabel)
    {
        var scene = new Ravia.Tests.LaneCW3bSplitColorTests.SplitScene { Resizable = true, Orientation = orientation };
        using RaviaTestHost<Ravia.Tests.LaneCW3bSplitColorTests.SplitScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 1280f, LogicalHeight = 800f });
        _ = host.PumpAndSettle();

        UiElementRef divider = (await host.FindByAriaLabelAsync(dividerLabel))!;
        Assert.NotNull(divider);
        float cx = divider.Bounds.X + (divider.Bounds.Width * 0.5f);
        float cy = divider.Bounds.Y + (divider.Bounds.Height * 0.5f);
        bool vertical = orientation == SplitOrientation.Vertical;
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, cx, cy, PointerButton.Primary));
        _ = host.Pump();
        int step = 0;
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            float d = ((step++ & 3) - 1.5f) * 12f;
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(
                PointerEventKind.Move, vertical ? cx : cx + d, vertical ? cy + d : cy, PointerButton.Primary));
            _ = host.Pump();
        }, warmupIterations: Warmup, measuredIterations: Measured);
        Assert.True(scene.SplitRef!.IsResizing);
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, cx, cy, PointerButton.Primary));
        _ = host.PumpAndSettle();

        await host.TapAsync(UiTarget.At(cx, cy));
        int keyStep = 0;
        KeyCode inc = vertical ? KeyCode.Down : KeyCode.Right;
        KeyCode dec = vertical ? KeyCode.Up : KeyCode.Left;
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            _ = host.Controller.HandleKeyDown((keyStep++ & 1) == 0 ? inc : dec);
            _ = host.Pump();
        }, warmupIterations: Warmup, measuredIterations: Measured);
    }

    // (e) ColorPicker SV / hue / alpha drags and compact popover open / close / re-open.
    private static async Task AssertColorZeroGcAsync()
    {
        var scene = new Ravia.Tests.LaneCW3bSplitColorTests.ColorScene { Value = new RgbaColor(0x25, 0x63, 0xEB), ShowRgb = true };
        using RaviaTestHost<Ravia.Tests.LaneCW3bSplitColorTests.ColorScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 360f, LogicalHeight = 480f });
        _ = host.PumpAndSettle();

        foreach (string label in (string[])["Saturation and brightness", "Hue", "Opacity"])
        {
            UiElementRef surface = (await host.FindByAriaLabelAsync(label))!;
            Assert.NotNull(surface);
            float x0 = surface.Bounds.X + 10f;
            float y0 = surface.Bounds.Y + (surface.Bounds.Height * 0.5f);
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x0, y0, PointerButton.Primary));
            _ = host.Pump();
            int step = 0;
            ZeroGcAssert.AssertZeroAllocations(() =>
            {
                float x = x0 + ((step & 3) * 20f);
                float y = y0 + (((step++ >> 1) & 1) * 4f);
                _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, x, y, PointerButton.Primary));
                _ = host.Pump();
            }, warmupIterations: Warmup, measuredIterations: Measured);
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x0, y0, PointerButton.Primary));
            _ = host.PumpAndSettle();
        }

        scene.Variant = ColorPickerVariant.Compact;
        scene.MarkDirty();
        _ = host.PumpAndSettle();
        ColorPicker picker = scene.PickerRef!;
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            picker.Open();
            for (int f = 0; f < 3; f++)
            {
                _ = host.AdvanceTime(1f / 60f);
            }

            picker.Close();
            for (int f = 0; f < 3; f++)
            {
                _ = host.AdvanceTime(1f / 60f);
            }
        }, warmupIterations: Warmup, measuredIterations: Measured);
        Assert.False(picker.IsOpen);
    }

    /// <summary>Column of full-swipe-dismissable rows (one consumed per MF8b iteration).</summary>
    private sealed class DismissStackScene(int count) : RaviaComponent
    {
        private static readonly SwipeAction[] s_delete = [new("delete", "Delete", RaviaIcon.None, SwipeActionTone.Destructive)];

        private static readonly RenderFragmentDelegate s_content = static (o, ref b, id, _) =>
        {
            Style box = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(56f),
                Padding = Edges.All(10f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.OpenBox(in box);
            Style t = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in t, "Mail row"u8);
            b.CloseBox();
        };

        private static readonly RaviaCallbackDelegate<SwipeEdge> s_dismissed = static (o, _) => ((DismissStackScene)o).DismissCount++;

        public int DismissCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);
            for (int i = 0; i < count; i++)
            {
                if (!b.TryGetChild(selfId, 1u, (uint)i + 1u, out SwipeableRow? row, out ComponentId id))
                {
                    row = new SwipeableRow();
                    id = b.MountChild(selfId, 1u, (uint)i + 1u, row);
                }

                row.ChildContent = new RenderFragment(this, selfId, s_content);
                row.TrailingActions = s_delete;
                row.FullSwipeEdges = SwipeDismissEdges.Trailing;
                row.OnDismissed = new RaviaCallback<SwipeEdge>(this, s_dismissed);
                row.AriaLabel = "Mail row";
                b.RenderChild(row, id, paramsChanged: true, forceRender: true);
            }

            b.CloseBox();
        }
    }
}
