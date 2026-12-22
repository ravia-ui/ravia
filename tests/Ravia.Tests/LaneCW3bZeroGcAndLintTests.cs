using System.Reflection;
using Ravia.Controls;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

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
        var scene = new LaneCW3bReorderSwipeTests.ReorderScene(1000);
        using RaviaTestHost<LaneCW3bReorderSwipeTests.ReorderScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();
        ReorderableList<LaneCW3bReorderSwipeTests.ReorderItem> list = scene.ListRef!;

        UiElementRef viewport = (await host.FindByKeyAsync("reorder-list"))!;
        UiElementRef row3 = (await host.FindByTextAsync("Item 3"))!;
        float hx = viewport.Bounds.X + viewport.Bounds.Width - 15f;
        float hy = row3.Bounds.Y + (row3.Bounds.Height * 0.5f);
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Down, hx, hy);
        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Move, hx, hy + 10f);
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

        LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Up, hx, holdY);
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
            LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Down, 300f, 28f);
            for (int i = 1; i <= 4; i++)
            {
                LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Move, 300f - (i * 12f), 28f);
            }

            Thread.Sleep(90);
            LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Up, 300f - 48f, 28f);
            for (int f = 0; f < 40; f++)
            {
                _ = host.AdvanceTime(1f / 60f);
            }
        }, warmupIterations: Warmup, measuredIterations: Measured);
        Assert.Equal(0, scene.DismissCount);

        // Full swipe past 60 % of the width: slide-out, collapse, OnDismissed. Collapsed rows keep the next row at y = 0.
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Down, 380f, 28f);
            for (int i = 1; i <= 6; i++)
            {
                LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Move, 380f - (i * 50f), 28f);
            }

            Thread.Sleep(90);
            LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Up, 80f, 28f);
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
        var scene = new LaneCW3bSplitColorTests.SplitScene { Resizable = true, Orientation = orientation };
        using RaviaTestHost<LaneCW3bSplitColorTests.SplitScene> host = RaviaTestHost.Create(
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
        var scene = new LaneCW3bSplitColorTests.ColorScene { Value = new RgbaColor(0x25, 0x63, 0xEB), ShowRgb = true };
        using RaviaTestHost<LaneCW3bSplitColorTests.ColorScene> host = RaviaTestHost.Create(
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

    // ───────────────────────────── Lint gate (all scenes) ─────────────────────────────
    [Fact]
    public async Task LaneCW3b_VisualLinter_ZeroIssues_AndAotSelfCheck()
    {
        VisualLintOptions allRules = new() { Rules = VisualLintRule.All };
        (float W, float H, InputModality Mod)[] viewports =
        [
            (390f, 844f, InputModality.Touch),
            (768f, 1024f, InputModality.Touch),
            (1280f, 800f, InputModality.Pointer),
        ];
        RaviaThemeMode[] themes = [RaviaThemeMode.Light, RaviaThemeMode.Dark];

        // Open swipe row.
        var swipe = new LaneCW3bReorderSwipeTests.SwipeScene();
        using (RaviaTestHost<LaneCW3bReorderSwipeTests.SwipeScene> host = RaviaTestHost.Create(swipe, new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 600f }))
        {
            _ = host.PumpAndSettle();
            swipe.Revealed[0] = SwipeRevealState.Trailing;
            swipe.MarkDirty();
            _ = host.PumpAndSettle();
            await LintAcrossAsync(host, "open swipe row", viewports, themes, allRules);
        }

        // Mid-drag reorder.
        var reorder = new LaneCW3bReorderSwipeTests.ReorderScene(200);
        using (RaviaTestHost<LaneCW3bReorderSwipeTests.ReorderScene> host = RaviaTestHost.Create(reorder, new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 600f }))
        {
            _ = host.PumpAndSettle();
            UiElementRef viewport = (await host.FindByKeyAsync("reorder-list"))!;
            UiElementRef row3 = (await host.FindByTextAsync("Item 3"))!;
            float hx = viewport.Bounds.X + viewport.Bounds.Width - 15f;
            float hy = row3.Bounds.Y + (row3.Bounds.Height * 0.5f);
            LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Down, hx, hy);
            LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Move, hx, hy + 70f);
            _ = host.AdvanceTime(1f / 60f);
            Assert.True(reorder.ListRef!.IsDragging);

            // Displaced rows are intentional transient GPU translations out of their virtualize slots.
            VisualLintOptions dragRules = new() { Rules = VisualLintRule.All, IgnoreNode = static n => n.HasActiveTransform && !n.IsOverlay };
            foreach (RaviaThemeMode theme in themes)
            {
                await host.SetThemeAsync(theme);
                _ = host.AdvanceTime(1f / 60f);
                VisualLintReport report = host.RunVisualLint(dragRules);
                Assert.False(report.HasViolations, $"Mid-drag reorder failed VisualLinter ({theme}):\n{report.FormatSummary()}");
            }

            LaneCW3bReorderSwipeTests.Pointer(host, PointerEventKind.Up, hx, hy + 70f);
        }

        // Collapsed horizontal and vertical splits.
        foreach (SplitOrientation orientation in (SplitOrientation[])[SplitOrientation.Horizontal, SplitOrientation.Vertical])
        {
            var split = new LaneCW3bSplitColorTests.SplitScene { Resizable = true, Collapsible = true, Collapsed = true, Orientation = orientation };
            using RaviaTestHost<LaneCW3bSplitColorTests.SplitScene> host = RaviaTestHost.Create(split, new RaviaTestHostOptions { LogicalWidth = 1280f, LogicalHeight = 800f });
            _ = host.PumpAndSettle();
            Assert.Equal(0f, split.SplitRef!.CurrentMasterExtent, 1);
            await LintAcrossAsync(host, $"collapsed {orientation} split", viewports, themes, allRules);
        }

        // Compact color popover (open).
        var color = new LaneCW3bSplitColorTests.ColorScene { Value = new RgbaColor(0x25, 0x63, 0xEB), Variant = ColorPickerVariant.Compact };
        using (RaviaTestHost<LaneCW3bSplitColorTests.ColorScene> host = RaviaTestHost.Create(color, new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 700f }))
        {
            _ = host.PumpAndSettle();
            color.PickerRef!.Open();
            _ = host.PumpAndSettle();
            Assert.True(color.PickerRef.IsOpen);
            await LintAcrossAsync(host, "compact color popover", viewports, themes, allRules);
        }

        // Pass-2 scenes: zoomed viewer, grid editor with an error, grid under RTL.
        await LintPass2ScenesAsync(viewports, themes, allRules);

        // Live M4b showcase: full page, wired 18-destination shell and the AOT self-check.
        string? repoRoot = TryFindRepoRoot();
        Assert.NotNull(repoRoot);
        string debugDll = Path.Combine(repoRoot, "samples", "Ravia.Samples.M4b", "bin", "Debug", "net11.0", "Ravia.Samples.M4b.dll");
        string releaseDll = Path.Combine(repoRoot, "samples", "Ravia.Samples.M4b", "bin", "Release", "net11.0", "Ravia.Samples.M4b.dll");
        string? m4bDll = File.Exists(debugDll) && File.Exists(releaseDll)
            ? (File.GetLastWriteTimeUtc(debugDll) >= File.GetLastWriteTimeUtc(releaseDll) ? debugDll : releaseDll)
            : File.Exists(debugDll) ? debugDll : File.Exists(releaseDll) ? releaseDll : null;
        Assert.True(m4bDll is not null, $"Build samples/Ravia.Samples.M4b before running the C3b lint gate (missing '{debugDll}').");

        Assembly m4bAsm = Assembly.LoadFrom(m4bDll);
        Type selfCheckType = m4bAsm.GetType("Ravia.Samples.M4b.M8a2bInteractiveListsGridSelfCheck", throwOnError: true)!;
        selfCheckType.GetMethod("RunAotSelfCheck", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null);

        Type previewsType = m4bAsm.GetType("Ravia.Samples.M4b.M4bPreviews", throwOnError: true)!;
        var page = (RaviaComponent)previewsType.GetMethod("CreateInteractiveListsGridPreview", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null)!;
        using (RaviaTestHost<RaviaComponent> pageHost = RaviaTestHost.Create(page, new RaviaTestHostOptions { LogicalWidth = 1280f, LogicalHeight = 800f }))
        {
            _ = pageHost.PumpAndSettle();
            await LintAcrossAsync(pageHost, "M8a2bInteractiveListsGridPage", viewports, themes, allRules);
        }

        // The wired shell itself is linted by LaneCW2's showcase gate; here we pin at least the 18th destination.
        Type shellType = m4bAsm.GetType("Ravia.Samples.M4b.M4bDemoShell", throwOnError: true)!;
        var destinations = (Array)shellType.GetField("_destinations", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        Assert.True(destinations.Length >= 18, $"Expected at least 18 M4bDemoShell destinations, found {destinations.Length}.");
    }

    private static async Task LintAcrossAsync<TScene>(
        RaviaTestHost<TScene> host,
        string name,
        (float W, float H, InputModality Mod)[] viewports,
        RaviaThemeMode[] themes,
        VisualLintOptions rules)
        where TScene : RaviaComponent
    {
        foreach ((float w, float h, InputModality mod) in viewports)
        {
            await host.SetViewportAsync(w, h, modality: mod);
            foreach (RaviaThemeMode theme in themes)
            {
                await host.SetThemeAsync(theme);
                _ = host.PumpAndSettle();
                VisualLintReport report = host.RunVisualLint(rules);
                Assert.False(report.HasViolations, $"{name} failed VisualLinter at {w}x{h} ({mod}, {theme}):\n{report.FormatSummary()}");
            }
        }
    }

    private static string? TryFindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Path.GetDirectoryName(dir);
        }

        return null;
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
