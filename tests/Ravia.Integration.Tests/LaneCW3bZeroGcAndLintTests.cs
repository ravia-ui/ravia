using System.Reflection;
using Ravia.Controls;
using Ravia.Host;
using Ravia.Testing;
using Ravia.Tests;
using Ravia.Tests.Fixtures;
using Xunit;

namespace Ravia.Integration.Tests;

/// <summary>Lane C3b (M8a.2b): MF8 (a–g) steady-state 0 B GC and the AGENTS.md visual-lint / AOT self-check gate.</summary>
[Collection("GlobalRegistryAndZeroGc")]
[Trait("Group", "apps-m4b")]
[Trait("Requires", "M4b")]
public sealed class LaneCW3bZeroGcAndLintTests
{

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
        Assembly m4bAsm = Assembly.LoadFrom(BuiltFixtures.Get("M4b").AssemblyPath);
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
}
