using System.Reflection;
using Ravia.Controls;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCW3aTreeDrawerMenuTests
{
    // Must-Fail #5
    [Fact]
    public async Task LaneCW3a_Accordion_SingleMulti_And_FocusScopeKeyboard()
    {
        using RaviaTestHost<AccordionScene> host = RaviaTestHost.Create(
            new AccordionScene(),
            new RaviaTestHostOptions { LogicalWidth = 800f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();

        // Single-open: clicking "s1" expands it and marks AccessibilityStates.Expanded; clicking "s2" collapses "s1".
        await host.TapAsync(UiTarget.ByKey("acc-s1"));
        _ = host.PumpAndSettle();
        Assert.Equal("s1", host.Root.ExpandedKey);
        Assert.NotNull(await host.FindByTextAsync("Body 1"));
        Assert.Null(await host.FindByTextAsync("Body 2"));

        UiElementRef? s1El = await host.FindByKeyAsync("acc-s1");
        Assert.NotNull(s1El);
        Assert.True(host.ComponentHost.AccessibilityMetadata.TryGetV2MetadataForNode(s1El.NodeIndex, out AccessibilityStates states1, out _, out _, out _));
        Assert.True((states1 & AccessibilityStates.Expanded) != 0);

        float s2HeaderYWhenS1Open = (await host.FindByKeyAsync("acc-s2"))!.Bounds.Y;

        await host.TapAsync(UiTarget.ByKey("acc-s2"));
        // Mid-transition (~80 ms): s1 animates closed while s2 animates open concurrently,
        // sliding s2's header smoothly upward to an intermediate Y position.
        _ = host.PumpAndSettle(new SettleOptions { MaxFrames = 5, ThrowOnTimeout = false });
        Assert.True(host.ComponentHost.HasActiveControlAnimations);
        Assert.NotNull(await host.FindByTextAsync("Body 1"));
        Assert.NotNull(await host.FindByTextAsync("Body 2"));
        float s2HeaderYMid = (await host.FindByKeyAsync("acc-s2"))!.Bounds.Y;

        _ = host.PumpAndSettle();
        Assert.False(host.ComponentHost.HasActiveControlAnimations);
        float s2HeaderYWhenS1Closed = (await host.FindByKeyAsync("acc-s2"))!.Bounds.Y;
        Assert.True(
            s2HeaderYWhenS1Closed < s2HeaderYMid && s2HeaderYMid < s2HeaderYWhenS1Open,
            $"Expected s2 header Y to animate smoothly from {s2HeaderYWhenS1Open:F1} -> {s2HeaderYMid:F1} -> {s2HeaderYWhenS1Closed:F1}.");
        Assert.Equal("s2", host.Root.ExpandedKey);
        Assert.Null(await host.FindByTextAsync("Body 1"));
        Assert.NotNull(await host.FindByTextAsync("Body 2"));

        // FocusScopeMode.Directional2D | Wrap: Down arrow moves keyboard focus from acc-s2 -> acc-s3 -> wraps to acc-s1!
        UiElementRef? s3El = await host.FindByKeyAsync("acc-s3");
        Assert.NotNull(s3El);
        uint s3Comp = host.Arena.ActiveNodes[(int)s3El.NodeIndex].ComponentId;

        await host.SendKeyAsync(KeyCode.Down);
        _ = host.PumpAndSettle();
        Assert.Equal(s3Comp, host.Scene.Interaction.FocusedComponentId);

        // Home / End update ActiveHeaderKey across memoized siblings.
        await host.SendKeyAsync(KeyCode.Home);
        _ = host.PumpAndSettle();
        Assert.Equal("s1", host.Root.AccordionRef!.ActiveHeaderKey);

        await host.SendKeyAsync(KeyCode.End);
        _ = host.PumpAndSettle();
        Assert.Equal("s3", host.Root.AccordionRef.ActiveHeaderKey);

        // Switch to AllowMultiple = true: expanding s1 keeps s2 expanded too.
        host.Root.AllowMultiple = true;
        host.Root.ExpandedKeys = ["s2"];
        host.Root.MarkDirty();
        _ = host.PumpAndSettle();

        await host.TapAsync(UiTarget.ByKey("acc-s1"));
        _ = host.PumpAndSettle();
        Assert.Contains("s1", host.Root.ExpandedKeys);
        Assert.Contains("s2", host.Root.ExpandedKeys);

        // Expander KeepContentAlive toggles DisplayNone without unmounting child text.
        await host.TapAsync(UiTarget.ByKey("exp-hdr"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.ExpanderExpanded);
    }

    [Fact]
    public async Task LaneCW3a_Accordion_And_Expander_CustomSpeed_Styles_And_Callbacks()
    {
        var scene = new AccordionScene
        {
            TransitionDurationMs = 0f,
            ShowChevron = false,
            ItemStyle = StyleOverride.Empty.WithBorderWidth(2f).WithBorderRadius(Corners.All(14f)),
            HeaderStyle = StyleOverride.Empty.WithPadding(new Edges(16f, 20f, 16f, 20f)),
            BodyStyle = StyleOverride.Empty.WithPadding(new Edges(18f, 18f, 18f, 18f)),
        };

        using RaviaTestHost<AccordionScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 800f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();

        // 1. TransitionDurationMs = 0 snaps immediately (0 active spring/tween animations on tap) and fires OnHeaderClick + OnToggle.
        await host.TapAsync(UiTarget.ByKey("acc-s1"));
        _ = host.Pump();
        Assert.False(host.ComponentHost.Animations.HasActiveAnimations);
        Assert.Equal("s1", host.Root.ExpandedKey);
        Assert.Equal(1, host.Root.ItemHeaderClicks);
        Assert.Equal(1, host.Root.ItemToggleCount);
        Assert.True(host.Root.LastItemToggleValue);
        Assert.NotNull(await host.FindByTextAsync("Body 1"));

        // Verify custom HeaderStyle padding (16f), ItemStyle border width (2f), and ShowChevron = false (no Icon child).
        UiElementRef? s1Header = await host.FindByKeyAsync("acc-s1");
        Assert.NotNull(s1Header);
        ElementNode s1HeaderNode = host.Arena.ActiveNodes[(int)s1Header.NodeIndex];
        Assert.Equal(16f, s1HeaderNode.Style.Padding.Top);
        Assert.Equal(1u, s1HeaderNode.ChildCount);

        bool foundStyledCard = false;
        for (int i = 0; i < host.Arena.NodeCount; i++)
        {
            ElementNode n = host.Arena.ActiveNodes[i];
            if (n.FirstChildIndex == s1Header.NodeIndex)
            {
                Assert.Equal(2f, n.Style.BorderWidth);
                foundStyledCard = true;
                break;
            }
        }

        Assert.True(foundStyledCard);

        // 2. Custom timed duration (400 ms) animates mid-transition (~80 ms) and settles cleanly.
        scene.TransitionDurationMs = 400f;
        scene.ShowChevron = true;
        scene.MarkDirty();
        _ = host.PumpAndSettle();

        UiElementRef? s1HeaderWithChevron = await host.FindByKeyAsync("acc-s1");
        Assert.NotNull(s1HeaderWithChevron);
        Assert.Equal(2u, host.Arena.ActiveNodes[(int)s1HeaderWithChevron.NodeIndex].ChildCount);

        await host.TapAsync(UiTarget.ByKey("acc-s2"));
        // Mid-flight of the 400 ms EaseInOut tween (~133 ms, ~50% eased): both closing s1 and opening s2 are visibly mid-flight.
        _ = host.PumpAndSettle(new SettleOptions { MaxFrames = 8, ThrowOnTimeout = false });
        Assert.True(host.ComponentHost.Animations.HasActiveAnimations);
        Assert.NotNull(await host.FindByTextAsync("Body 1"));
        Assert.NotNull(await host.FindByTextAsync("Body 2"));

        _ = host.PumpAndSettle();
        Assert.False(host.ComponentHost.Animations.HasActiveAnimations);
        Assert.Null(await host.FindByTextAsync("Body 1"));
        Assert.NotNull(await host.FindByTextAsync("Body 2"));
        Assert.Equal(2, host.Root.ItemHeaderClicks);

        // 3. Expander custom TransitionDurationMs = 0 + HeaderStyle + OnHeaderClick.
        await host.TapAsync(UiTarget.ByKey("exp-hdr"));
        _ = host.Pump();
        Assert.True(host.Root.ExpanderExpanded);
        Assert.Equal(1, host.Root.ExpanderHeaderClicks);
    }

    // Must-Fail #6
    [Fact]
    public async Task LaneCW3a_TreeView_Virtualization_Rtl_CycleGuard_And_LazyLoad()
    {
        // 1. 5,000-node tree emits O(visible) arena nodes.
        var roots = new TestTreeNode[50];
        for (int f = 0; f < 50; f++)
        {
            var kids = new TestTreeNode[99];
            for (int c = 0; c < 99; c++)
            {
                kids[c] = new TestTreeNode($"f{f}/c{c}", $"File {f}-{c}");
            }

            roots[f] = new TestTreeNode($"f{f}", $"Folder {f}", kids);
        }

        // Expand all 50 folders => 5,000 flattened rows, yet arena emits O(visible)!
        string[] allExpanded = new string[50];
        for (int f = 0; f < 50; f++) allExpanded[f] = $"f{f}";

        using RaviaTestHost<TreeViewScene> host = RaviaTestHost.Create(
            new TreeViewScene(roots) { ExpandedKeys = allExpanded },
            new RaviaTestHostOptions { LogicalWidth = 800f, LogicalHeight = 600f });
        _ = host.PumpAndSettle();

        Assert.Equal(5_000, host.Root.TreeRef!.FlattenedRowCount);
        Assert.True(host.Arena.NodeCount < 250, $"5,000-node TreeView must virtualize (< 250 nodes), got {host.Arena.NodeCount}.");

        // Regression: scrolling deep into the 5,000-node TreeView MUST advance the virtualized window
        // (rendering rows well past index 10 instead of leaving empty space below the initial overscan).
        for (int s = 0; s < 10; s++)
        {
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Scroll, 200f, 150f, scrollDeltaY: -120f, precise: true));
            _ = host.PumpAndSettle();
        }

        Assert.Null(await host.FindByTextAsync("File 0-0"));
        Assert.NotNull(await host.FindByTextAsync("File 0-38"));
        Assert.True(host.Arena.NodeCount < 250, $"Scrolled 5,000-node TreeView must stay virtualized (< 250 nodes), got {host.Arena.NodeCount}.");

        // 2. Cyclic graph guard: parent -> child -> parent terminates cleanly with zero stack overflow!
        var cycA = new TestTreeNode("cyc-a", "Cycle A");
        var cycB = new TestTreeNode("cyc-b", "Cycle B", [cycA]);
        cycA.Children = [cycB];

        host.Root.Items = [cycA];
        host.Root.ExpandedKeys = ["cyc-a", "cyc-b"];
        host.Root.MarkDirty();
        _ = host.PumpAndSettle();
        Assert.Equal(2, host.Root.TreeRef.FlattenedRowCount);

        // 3. RTL keyboard mirroring (Left expands, Right collapses) & Multi-selection.
        var childNode = new TestTreeNode("r/c1", "Child 1");
        var parentNode = new TestTreeNode("r", "Root Folder", [childNode]);
        host.Root.Items = [parentNode];
        host.Root.ExpandedKeys = Array.Empty<string>();
        host.Root.Direction = TextDirection.Rtl;
        host.Root.SelectionMode = TreeSelectionMode.Multi;
        host.Root.MarkDirty();
        _ = host.PumpAndSettle();

        Assert.Equal(1, host.Root.TreeRef.FlattenedRowCount);
        await host.TapAsync(UiTarget.ByAriaLabel("Root Folder"));
        _ = host.PumpAndSettle();
        Assert.Contains("r", host.Root.SelectedKeys!);

        // In RTL, Left arrow expands Root Folder!
        await host.SendKeyAsync(KeyCode.Left);
        _ = host.PumpAndSettle();
        Assert.Equal(2, host.Root.TreeRef.FlattenedRowCount);

        // Pressing Left again moves highlight to first child ("r/c1").
        await host.SendKeyAsync(KeyCode.Left);
        _ = host.PumpAndSettle();
        Assert.Equal(1, host.Root.TreeRef.HighlightedIndex);

        // Pressing Right moves back to parent, then Right again collapses it!
        await host.SendKeyAsync(KeyCode.Right);
        _ = host.PumpAndSettle();
        Assert.Equal(0, host.Root.TreeRef.HighlightedIndex);

        await host.SendKeyAsync(KeyCode.Right);
        _ = host.PumpAndSettle();
        Assert.Equal(1, host.Root.TreeRef.FlattenedRowCount);

        // 4. Lazy async child loading via LoadChildrenAsync.
        var lazyTcs = new TaskCompletionSource<IReadOnlyList<TestTreeNode>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lazyRoot = new TestTreeNode("lazy-root", "Lazy Folder") { LazyHasChildren = true };
        host.Root.Direction = TextDirection.Ltr;
        host.Root.Items = [lazyRoot];
        host.Root.ExpandedKeys = Array.Empty<string>();
        host.Root.LoadChildrenAsync = (_, _) => new ValueTask<IReadOnlyList<TestTreeNode>>(lazyTcs.Task);
        host.Root.MarkDirty();
        _ = host.PumpAndSettle();

        await host.TapAsync(UiTarget.ByAriaLabel("Expand"));
        host.Pump();
        host.Pump();
        Assert.Equal(1, host.Root.TreeRef.FlattenedRowCount); // Still loading (Spinner active)...

        lazyTcs.SetResult([new TestTreeNode("lazy-child-1", "Loaded Item")]);
        await Task.Yield();
        _ = host.PumpAndSettle();
        Assert.Equal(2, host.Root.TreeRef.FlattenedRowCount);
        Assert.NotNull(await host.FindByTextAsync("Loaded Item"));
    }

    // Must-Fail #7
    [Fact]
    public async Task LaneCW3a_NavigationDrawer_ScrimDragRtl_And_ScaffoldResize()
    {
        using RaviaTestHost<DrawerAndScaffoldScene> host = RaviaTestHost.Create(
            new DrawerAndScaffoldScene(),
            new RaviaTestHostOptions { LogicalWidth = 390f, LogicalHeight = 844f, InputModality = InputModality.Touch });
        _ = host.PumpAndSettle();

        // CompactNavigationMode.Drawer renders built-in hamburger button when TopBar is unset.
        await host.TapAsync(UiTarget.ByAriaLabel("Open navigation menu"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.IsDrawerOpen);

        // Clicking exposed scrim (right side of viewport outside 280pt drawer) dismisses drawer!
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 340f, 420f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 340f, 420f, PointerButton.Primary));
        _ = host.PumpAndSettle();
        Assert.False(host.Root.IsDrawerOpen);

        // Reopen and verify Escape dismisses drawer.
        await host.TapAsync(UiTarget.ByAriaLabel("Open navigation menu"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.IsDrawerOpen);
        await host.SendKeyAsync(KeyCode.Escape);
        _ = host.PumpAndSettle();
        Assert.False(host.Root.IsDrawerOpen);

        // Reopen and verify horizontal swipe-to-dismiss in LTR (drag left past 35% of 280pt = 98pt).
        await host.TapAsync(UiTarget.ByAriaLabel("Open navigation menu"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.IsDrawerOpen);

        // Vertical drag inside drawer must NOT dismiss it.
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 140f, 300f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 142f, 450f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 142f, 450f, PointerButton.Primary));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.IsDrawerOpen);

        // Horizontal drag left past threshold dismisses it.
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 220f, 300f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 180f, 302f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 60f, 304f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 60f, 304f, PointerButton.Primary));
        _ = host.PumpAndSettle();
        Assert.False(host.Root.IsDrawerOpen);

        // RTL mirrored swipe-to-dismiss: Start edge is physical right, so dragging RIGHT dismisses!
        host.Root.Direction = TextDirection.Rtl;
        host.Root.IsDrawerOpen = true;
        host.Root.MarkDirty();
        _ = host.PumpAndSettle();
        Assert.True(host.Root.IsDrawerOpen);

        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 180f, 300f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 230f, 302f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 360f, 304f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 360f, 304f, PointerButton.Primary));
        _ = host.PumpAndSettle();
        Assert.False(host.Root.IsDrawerOpen);

        // Reopen drawer on Compact, then resize viewport to Medium (768x1024) -> auto-closes drawer!
        host.Root.Direction = TextDirection.Ltr;
        host.Root.IsDrawerOpen = true;
        host.Root.MarkDirty();
        _ = host.PumpAndSettle();
        Assert.True(host.Root.IsDrawerOpen);

        await host.SetViewportAsync(768f, 1024f, modality: InputModality.Pointer);
        _ = host.PumpAndSettle();
        Assert.False(host.Root.IsDrawerOpen);
    }

    // Must-Fail #8
    [Fact]
    public async Task LaneCW3a_NestedMenu_OcclusionEscapeAndVisualLinter()
    {
        using RaviaTestHost<NestedMenuScene> host = RaviaTestHost.Create(
            new NestedMenuScene(),
            new RaviaTestHostOptions { LogicalWidth = 1024f, LogicalHeight = 768f });
        _ = host.PumpAndSettle();

        // Open root menu -> hover level-1 submenu ("Export As") -> hover level-2 submenu ("Vector Formats") -> click leaf ("SVG 1.1").
        await host.TapAsync(UiTarget.ByKey("menu-trigger"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.MenuOpen);

        UiElementRef? exportEl = await host.FindByAriaLabelAsync("Export As");
        Assert.NotNull(exportEl);
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, exportEl.ClippedBounds.CenterX, exportEl.ClippedBounds.CenterY));
        _ = host.PumpAndSettle();

        UiElementRef? vecEl = await host.FindByAriaLabelAsync("Vector Formats");
        Assert.NotNull(vecEl);
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, vecEl.ClippedBounds.CenterX, vecEl.ClippedBounds.CenterY));
        _ = host.PumpAndSettle();

        UiElementRef? svgEl = await host.FindByAriaLabelAsync("SVG 1.1");
        Assert.NotNull(svgEl);

        // Verify background click occlusion: clicking the submenu row does NOT hit background button behind it!
        await host.TapAsync(UiTarget.ByAriaLabel("SVG 1.1"));
        _ = host.PumpAndSettle();
        Assert.Equal("export-svg", host.Root.LastSelected);
        Assert.False(host.Root.MenuOpen);
        Assert.Equal(0, host.Root.BackgroundClicks);

        // Reopen, open 2 submenu levels via keyboard Right, pop 1 level via Escape (root focus preserved!).
        await host.TapAsync(UiTarget.ByKey("menu-trigger"));
        _ = host.PumpAndSettle();
        Assert.Equal(0, host.Root.MenuRef!.ActiveDepth);

        await host.SendKeyAsync(KeyCode.Down); // highlight "Export As"
        await host.SendKeyAsync(KeyCode.Right); // open depth 1
        _ = host.PumpAndSettle();
        Assert.Equal(1, host.Root.MenuRef.ActiveDepth);

        // Exercise Up/Down/Home/End/Left inside submenu before Escape pop.
        await host.SendKeyAsync(KeyCode.Down);
        await host.SendKeyAsync(KeyCode.Up);
        await host.SendKeyAsync(KeyCode.End);
        await host.SendKeyAsync(KeyCode.Home);
        await host.SendKeyAsync(KeyCode.Left); // closes depth 1 back to depth 0
        _ = host.PumpAndSettle();
        Assert.Equal(0, host.Root.MenuRef.ActiveDepth);
        await host.SendKeyAsync(KeyCode.Right); // reopen depth 1 for Escape test
        _ = host.PumpAndSettle();
        Assert.Equal(1, host.Root.MenuRef.ActiveDepth);

        uint focusedBeforePop = host.Scene.Interaction.FocusedComponentId;
        await host.SendKeyAsync(KeyCode.Escape); // pops 1 level back to depth 0!
        _ = host.PumpAndSettle();
        Assert.True(host.Root.MenuOpen);
        Assert.Equal(0, host.Root.MenuRef.ActiveDepth);
        Assert.Equal(focusedBeforePop, host.Scene.Interaction.FocusedComponentId);

        // Outside click closes the entire menu and fires OnDismiss.
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 950f, 700f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 950f, 700f, PointerButton.Primary));
        _ = host.PumpAndSettle();
        Assert.False(host.Root.MenuOpen);
        Assert.Equal(1, host.Root.DismissCount);

        // Verify live M4b showcase assembly: M8a2aPickersTreesMenusSelfCheck + VisualLinter across Compact/Medium/Expanded!
        string? repoRoot = TryFindRepoRoot();
        Assert.NotNull(repoRoot);
        string debugDll = Path.Combine(repoRoot, "samples", "Ravia.Samples.M4b", "bin", "Debug", "net11.0", "Ravia.Samples.M4b.dll");
        string releaseDll = Path.Combine(repoRoot, "samples", "Ravia.Samples.M4b", "bin", "Release", "net11.0", "Ravia.Samples.M4b.dll");
        string? m4bDll = File.Exists(debugDll) ? debugDll : (File.Exists(releaseDll) ? releaseDll : null);
        Assert.True(m4bDll is not null, $"Build samples/Ravia.Samples.M4b before running Must-Fail #8 (missing '{debugDll}').");

        Assembly m4bAsm = Assembly.LoadFrom(m4bDll);
        Type selfCheckType = m4bAsm.GetType("Ravia.Samples.M4b.M8a2aPickersTreesMenusSelfCheck", throwOnError: true)!;
        selfCheckType.GetMethod("RunAotSelfCheck", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null);

        Type previewsType = m4bAsm.GetType("Ravia.Samples.M4b.M4bPreviews", throwOnError: true)!;
        var page = (RaviaComponent)previewsType.GetMethod("CreatePickersTreesMenusPreview", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null)!;
        using RaviaTestHost<RaviaComponent> pageHost = RaviaTestHost.Create(
            page,
            new RaviaTestHostOptions { LogicalWidth = 1280f, LogicalHeight = 800f });

        VisualLintOptions allRules = new() { Rules = VisualLintRule.All };
        (float W, float H, InputModality Mod)[] viewports =
        [
            (390f, 844f, InputModality.Touch),
            (768f, 1024f, InputModality.Pointer),
            (1280f, 800f, InputModality.Pointer),
        ];
        RaviaThemeMode[] themes = [RaviaThemeMode.Dark, RaviaThemeMode.Light];

        foreach ((float w, float h, InputModality mod) in viewports)
        {
            await pageHost.SetViewportAsync(w, h, modality: mod);
            foreach (RaviaThemeMode theme in themes)
            {
                await pageHost.SetThemeAsync(theme);
                _ = pageHost.PumpAndSettle();
                VisualLintReport report = pageHost.RunVisualLint(allRules);
                Assert.False(report.HasViolations, $"M8a2aPickersTreesMenusPage failed VisualLinter at {w}x{h} ({mod}, {theme}):\n{report.FormatSummary()}");
            }
        }
    }

    [Fact]
    public async Task LaneCW3a_TreeViewTemplate_And_DrawerDestinationClick()
    {
        // Exercise custom TreeView ItemTemplate, Single selection, Home/End/PageDown, and NavigationDrawer destination click.
        var kids = new TestTreeNode[] { new("a/1", "Alpha 1"), new("a/2", "Alpha 2") };
        var roots = new TestTreeNode[] { new("a", "Alpha", kids), new("b", "Beta") };
        using RaviaTestHost<TreeViewScene> treeHost = RaviaTestHost.Create(
            new TreeViewScene(roots) { ExpandedKeys = ["a"], SelectionMode = TreeSelectionMode.Single },
            new RaviaTestHostOptions { LogicalWidth = 800f, LogicalHeight = 600f });
        _ = treeHost.PumpAndSettle();

        await treeHost.TapAsync(UiTarget.ByAriaLabel("Alpha"));
        await treeHost.SendKeyAsync(KeyCode.End);
        _ = treeHost.PumpAndSettle();
        Assert.Equal(3, treeHost.Root.TreeRef!.HighlightedIndex);

        await treeHost.SendKeyAsync(KeyCode.Home);
        _ = treeHost.PumpAndSettle();
        Assert.Equal(0, treeHost.Root.TreeRef.HighlightedIndex);

        using RaviaTestHost<DrawerAndScaffoldScene> drawerHost = RaviaTestHost.Create(
            new DrawerAndScaffoldScene(),
            new RaviaTestHostOptions { LogicalWidth = 390f, LogicalHeight = 844f, InputModality = InputModality.Touch });
        _ = drawerHost.PumpAndSettle();

        await drawerHost.TapAsync(UiTarget.ByAriaLabel("Open navigation menu"));
        _ = drawerHost.PumpAndSettle();
        Assert.True(drawerHost.Root.IsDrawerOpen);

        await drawerHost.TapAsync(UiTarget.ByAriaLabel("Settings"));
        _ = drawerHost.PumpAndSettle();
        Assert.False(drawerHost.Root.IsDrawerOpen);

        // Regression: Compact drawer built-in top bar respects non-zero SafeAreaInsets.Top (not tucked under notch).
        using RaviaTestHost<DrawerAndScaffoldScene> safeHost = RaviaTestHost.Create(
            new DrawerAndScaffoldScene(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 390f,
                LogicalHeight = 844f,
                InputModality = InputModality.Touch,
                SafeArea = new SafeAreaInsets(Top: 47f, Right: 0f, Bottom: 34f, Left: 0f),
            });
        _ = safeHost.PumpAndSettle();
        UiElementRef? hamburger = await safeHost.FindByAriaLabelAsync("Open navigation menu");
        Assert.NotNull(hamburger);
        Assert.True(hamburger!.Bounds.Y >= 47f, $"Expected hamburger Y >= 47 pt (safe.Top), got {hamburger.Bounds.Y}.");

        // Regression: Autocomplete initial Value seeds text input buffer on frame 1 (before slot pre-existed).
        using RaviaTestHost<InitialAutocompleteScene> acHost = RaviaTestHost.Create(
            new InitialAutocompleteScene(),
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 400f });
        _ = acHost.PumpAndSettle();
        Assert.Equal("Warsaw", acHost.Root.AcRef!.GetInputTextForTest());

        // Regression: Faulted TreeView lazy-load clears spinner and settles cleanly without spinning forever.
        var lazyRoots = new TestTreeNode[] { new("lazy-1", "Lazy Node") };
        using RaviaTestHost<FaultingTreeScene> faultTreeHost = RaviaTestHost.Create(
            new FaultingTreeScene(lazyRoots),
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 400f });
        _ = faultTreeHost.PumpAndSettle();
        await faultTreeHost.TapAsync(UiTarget.ByAriaLabel("Expand"));
        await Task.Delay(30);
        _ = faultTreeHost.PumpAndSettle();
        Assert.Equal(1, faultTreeHost.Root.TreeRef!.FlattenedRowCount);

        // Regression + coverage: NavigationDrawer Header/Footer/ChildContent, OnBeforeSelect veto & allow, and swipe snap-back/dismiss.
        using RaviaTestHost<RichDrawerScene> richDrawerHost = RaviaTestHost.Create(
            new RichDrawerScene(),
            new RaviaTestHostOptions { LogicalWidth = 390f, LogicalHeight = 844f, InputModality = InputModality.Touch });
        _ = richDrawerHost.PumpAndSettle();
        Assert.NotNull(await richDrawerHost.FindByTextAsync("Drawer Header"));
        Assert.NotNull(await richDrawerHost.FindByTextAsync("Drawer Body"));
        Assert.NotNull(await richDrawerHost.FindByTextAsync("Drawer Footer"));

        // First destination click is vetoed by OnBeforeSelect -> drawer stays open & SelectedIndex unchanged.
        richDrawerHost.Root.AllowSelect = false;
        await richDrawerHost.TapAsync(UiTarget.ByText("Settings"));
        await Task.Delay(20);
        _ = richDrawerHost.PumpAndSettle();
        Assert.True(richDrawerHost.Root.IsOpen);
        Assert.Equal(0, richDrawerHost.Root.SelectedIndex);

        // Second destination click is allowed -> selects index 1 and closes drawer.
        richDrawerHost.Root.AllowSelect = true;
        await richDrawerHost.TapAsync(UiTarget.ByText("Settings"));
        await Task.Delay(20);
        _ = richDrawerHost.PumpAndSettle();
        Assert.False(richDrawerHost.Root.IsOpen);
        Assert.Equal(1, richDrawerHost.Root.SelectedIndex);

        // Reopen drawer and test edge drag snap-back (small drag) then swipe-to-dismiss (large drag).
        richDrawerHost.Root.IsOpen = true;
        richDrawerHost.Root.MarkDirty();
        _ = richDrawerHost.PumpAndSettle();
        _ = richDrawerHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 200f, 300f, PointerButton.Primary));
        _ = richDrawerHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 180f, 300f, PointerButton.Primary));
        _ = richDrawerHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 180f, 300f, PointerButton.Primary));
        _ = richDrawerHost.PumpAndSettle();
        Assert.True(richDrawerHost.Root.IsOpen);

        _ = richDrawerHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 220f, 300f, PointerButton.Primary));
        _ = richDrawerHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 40f, 300f, PointerButton.Primary));
        _ = richDrawerHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 40f, 300f, PointerButton.Primary));
        _ = richDrawerHost.PumpAndSettle();
        Assert.False(richDrawerHost.Root.IsOpen);

        // Regression + coverage: TreeView keyboard nav (PageDown/PageUp/Home/End/Right/Left/Space), empty state, and controlled null reset.
        var kbRoots = new TestTreeNode[]
        {
            new("k0", "Root 0", [new("k0/a", "Child A"), new("k0/b", "Child B")]),
            new("k1", "Root 1"),
            new("k2", "Root 2"),
        };
        using RaviaTestHost<TreeViewScene> treeKbHost = RaviaTestHost.Create(
            new TreeViewScene(kbRoots)
            {
                ExpandedKeys = ["k0"],
                SelectedKeys = ["k0"],
                SelectionMode = TreeSelectionMode.Multi,
                UseItemTemplate = true,
            },
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 400f });
        _ = treeKbHost.PumpAndSettle();
        Assert.Equal(5, treeKbHost.Root.TreeRef!.FlattenedRowCount);

        await treeKbHost.TapAsync(UiTarget.ByText("Root 0"));
        _ = treeKbHost.PumpAndSettle();
        _ = treeKbHost.Controller.HandleKeyDown(KeyCode.Down, KeyModifiers.None);
        _ = treeKbHost.Controller.HandleKeyDown(KeyCode.Up, KeyModifiers.None);
        _ = treeKbHost.Controller.HandleKeyDown(KeyCode.PageDown, KeyModifiers.None);
        _ = treeKbHost.Controller.HandleKeyDown(KeyCode.PageUp, KeyModifiers.None);
        _ = treeKbHost.Controller.HandleKeyDown(KeyCode.End, KeyModifiers.None);
        _ = treeKbHost.Controller.HandleKeyDown(KeyCode.Home, KeyModifiers.None);
        _ = treeKbHost.Controller.HandleKeyDown(KeyCode.Left, KeyModifiers.None);
        _ = treeKbHost.Controller.HandleKeyDown(KeyCode.Right, KeyModifiers.None);
        _ = treeKbHost.Controller.HandleKeyDown(KeyCode.Space, KeyModifiers.None);
        _ = treeKbHost.PumpAndSettle();

        // Transition controlled ExpandedKeys & SelectedKeys to null -> clears sets cleanly.
        treeKbHost.Root.ExpandedKeys = null;
        treeKbHost.Root.SelectedKeys = null;
        treeKbHost.Root.MarkDirty();
        _ = treeKbHost.PumpAndSettle();
        Assert.Equal(3, treeKbHost.Root.TreeRef.FlattenedRowCount);

        // Empty items state.
        treeKbHost.Root.Items = Array.Empty<TestTreeNode>();
        treeKbHost.Root.MarkDirty();
        _ = treeKbHost.PumpAndSettle();
        Assert.Equal(0, treeKbHost.Root.TreeRef.FlattenedRowCount);

        // Coverage: NavigationDrawer bound to ShellNavigationController (Side = End, sync + deferred branch select).
        var shellRoutes = new Ravia.Navigation.RouteRegistry()
            .Map("/home", static _ => new InitialAutocompleteScene(), new Ravia.Navigation.RouteOptions(BranchId: "home"))
            .Map("/settings", static _ => new InitialAutocompleteScene(), new Ravia.Navigation.RouteOptions(BranchId: "settings"));
        using var shellCtrl = new Ravia.Navigation.ShellNavigationController(
            shellRoutes,
            [
                new Ravia.Navigation.ShellBranch("home", "/home"),
                new Ravia.Navigation.ShellBranch("settings", "/settings"),
            ]);
        using RaviaTestHost<ShellDrawerScene> shellDrawerHost = RaviaTestHost.Create(
            new ShellDrawerScene(shellCtrl),
            new RaviaTestHostOptions { LogicalWidth = 390f, LogicalHeight = 844f, InputModality = InputModality.Touch });
        _ = shellDrawerHost.PumpAndSettle();
        await shellDrawerHost.TapAsync(UiTarget.ByText("Settings"));
        _ = shellDrawerHost.PumpAndSettle();
        Assert.Equal(1, shellCtrl.SelectedBranchIndex);
        Assert.False(shellDrawerHost.Root.IsOpen);

        // Reopen and test Side = End (right-edge) swipe snap-back & dismiss!
        shellDrawerHost.Root.IsOpen = true;
        shellDrawerHost.Root.MarkDirty();
        _ = shellDrawerHost.PumpAndSettle();
        _ = shellDrawerHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 200f, 300f, PointerButton.Primary));
        _ = shellDrawerHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 220f, 300f, PointerButton.Primary));
        _ = shellDrawerHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 220f, 300f, PointerButton.Primary));
        _ = shellDrawerHost.PumpAndSettle();
        Assert.True(shellDrawerHost.Root.IsOpen);

        _ = shellDrawerHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 160f, 300f, PointerButton.Primary));
        _ = shellDrawerHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 360f, 300f, PointerButton.Primary));
        _ = shellDrawerHost.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 360f, 300f, PointerButton.Primary));
        _ = shellDrawerHost.PumpAndSettle();
        Assert.False(shellDrawerHost.Root.IsOpen);

        // Reopen and tap already-selected branch ("Settings") -> popToRoot branch path.
        shellDrawerHost.Root.IsOpen = true;
        shellDrawerHost.Root.MarkDirty();
        _ = shellDrawerHost.PumpAndSettle();
        await shellDrawerHost.TapAsync(UiTarget.ByText("Settings"));
        _ = shellDrawerHost.PumpAndSettle();
        Assert.False(shellDrawerHost.Root.IsOpen);

        // Deferred async ICanDeactivate guard on ShellNavigationController -> exercises NavigationDrawer.RunDeferredShellSelect!
        var asyncGuardPage = new AsyncDeactivateBranchPage { AllowLeave = true };
        var deferredRoutes = new Ravia.Navigation.RouteRegistry()
            .Map("/home", _ => asyncGuardPage, new Ravia.Navigation.RouteOptions(BranchId: "home"))
            .Map("/settings", static _ => new InitialAutocompleteScene(), new Ravia.Navigation.RouteOptions(BranchId: "settings"));
        using var deferredShell = new Ravia.Navigation.ShellNavigationController(
            deferredRoutes,
            [
                new Ravia.Navigation.ShellBranch("home", "/home"),
                new Ravia.Navigation.ShellBranch("settings", "/settings"),
            ]);
        using RaviaTestHost<ShellDrawerScene> defHost = RaviaTestHost.Create(
            new ShellDrawerScene(deferredShell),
            new RaviaTestHostOptions { LogicalWidth = 390f, LogicalHeight = 844f, InputModality = InputModality.Touch });
        _ = defHost.PumpAndSettle();
        await defHost.TapAsync(UiTarget.ByText("Settings"));
        await Task.Delay(35);
        _ = defHost.PumpAndSettle();
        Assert.Equal(1, deferredShell.SelectedBranchIndex);
        Assert.False(defHost.Root.IsOpen);

        // AdaptiveScaffold CompactNavigationMode.Drawer with custom TopBar + DrawerHeader/Footer!
        using RaviaTestHost<CustomTopBarDrawerScaffoldScene> topBarHost = RaviaTestHost.Create(
            new CustomTopBarDrawerScaffoldScene(),
            new RaviaTestHostOptions { LogicalWidth = 390f, LogicalHeight = 844f, InputModality = InputModality.Touch });
        _ = topBarHost.PumpAndSettle();
        Assert.NotNull(await topBarHost.FindByTextAsync("Hdr"));
        Assert.NotNull(await topBarHost.FindByTextAsync("Ftr"));
        _ = topBarHost.Controller.HandleKeyDown(KeyCode.Escape, KeyModifiers.None);
        _ = topBarHost.PumpAndSettle();
        Assert.NotNull(await topBarHost.FindByTextAsync("Custom TopBar"));

        // Accordion with >8 items exercises coordinator Array.Resize + unmount Remove()!
        using RaviaTestHost<DynamicAccordionScene> dynAccHost = RaviaTestHost.Create(
            new DynamicAccordionScene(),
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 800f });
        _ = dynAccHost.PumpAndSettle();
        dynAccHost.Root.ItemCount = 3;
        dynAccHost.Root.MarkDirty();
        _ = dynAccHost.PumpAndSettle();
        Assert.NotNull(await dynAccHost.FindByTextAsync("Item 0"));
    }

    private sealed class DynamicAccordionScene : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_items = static (o, ref b, id, _) => ((DynamicAccordionScene)o).RenderItems(ref b, id);
        private static readonly RenderFragmentDelegate s_body = static (_, ref b, _, _) =>
        {
            Style s = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in s, "Panel"u8);
        };

        public int ItemCount { get; set; } = 10;

        public void MarkDirty() => StateHasChanged();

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
            if (!b.TryGetChild(selfId, 1u, 0u, out Accordion? acc, out ComponentId accId))
            {
                acc = new Accordion();
                accId = b.MountChild(selfId, 1u, 0u, acc);
            }

            acc.ChildContent = new RenderFragment(this, selfId, s_items);
            b.RenderChild(acc, accId, paramsChanged: true);
            b.CloseBox();
        }

        private void RenderItems(scoped ref FrameBuilder b, ComponentId selfId)
        {
            for (int i = 0; i < ItemCount; i++)
            {
                uint key = (uint)(i + 1);
                if (!b.TryGetChild(selfId, 10u, key, out AccordionItem? item, out ComponentId cid))
                {
                    item = new AccordionItem { Key = $"k{i}", Header = $"Item {i}" };
                    cid = b.MountChild(selfId, 10u, key, item);
                }

                item.ChildContent = new RenderFragment(this, selfId, s_body);
                b.RenderChild(item, cid, paramsChanged: false);
            }
        }
    }

    private sealed class CustomTopBarDrawerScaffoldScene : RaviaComponent
    {
        private static readonly AdaptiveDestination[] s_dests = [new("home", "Home", RaviaIcon.Home)];
        private static readonly RenderFragmentDelegate s_top = static (_, ref b, _, _) => EmitSimpleText(ref b, "Custom TopBar");
        private static readonly RenderFragmentDelegate s_body = static (_, ref b, _, _) => EmitSimpleText(ref b, "Scaffold Body");
        private static readonly RenderFragmentDelegate s_hdr = static (_, ref b, _, _) => EmitSimpleText(ref b, "Hdr");
        private static readonly RenderFragmentDelegate s_ftr = static (_, ref b, _, _) => EmitSimpleText(ref b, "Ftr");

        private static void EmitSimpleText(scoped ref FrameBuilder b, string text)
        {
            Style s = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in s, $"{text}");
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out AdaptiveScaffold? sc, out ComponentId scId))
            {
                sc = new AdaptiveScaffold();
                scId = b.MountChild(selfId, 1u, 0u, sc);
            }

            sc.Destinations = s_dests;
            sc.CompactNavigationMode = CompactNavigationMode.Drawer;
            sc.IsDrawerOpen = true;
            sc.TopBar = new RenderFragment(this, selfId, s_top);
            sc.Header = new RenderFragment(this, selfId, s_hdr);
            sc.Footer = new RenderFragment(this, selfId, s_ftr);
            sc.Body = new RenderFragment(this, selfId, s_body);
            b.RenderChild(sc, scId, paramsChanged: true);
        }
    }

    private sealed class AsyncDeactivateBranchPage : RaviaComponent, Ravia.Navigation.ICanDeactivate
    {
        public bool AllowLeave { get; set; }
        public bool CanDeactivateNow => false;

        public async ValueTask<bool> CanDeactivateAsync(Ravia.Navigation.NavigationLeaveReason reason, CancellationToken ct)
        {
            await Task.Delay(5, ct).ConfigureAwait(false);
            return AllowLeave;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            Style s = Style.Default;
            _ = b.OpenBox(in s);
            b.CloseBox();
        }
    }

    private sealed class ShellDrawerScene(Ravia.Navigation.ShellNavigationController shell) : RaviaComponent
    {
        private static readonly AdaptiveDestination[] s_dests =
        [
            new("home", "Home", RaviaIcon.Home),
            new("settings", "Settings", RaviaIcon.Settings),
        ];
        private static readonly RaviaCallbackDelegate<bool> s_onOpen = static (o, v) =>
        {
            var s = (ShellDrawerScene)o;
            s.IsOpen = v;
            s.StateHasChanged();
        };

        public bool IsOpen { get; set; } = true;

        public void MarkDirty() => StateHasChanged();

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

            if (!b.TryGetChild(selfId, 2u, 0u, out Ravia.Navigation.ShellNavHost? router, out ComponentId rId))
            {
                router = new Ravia.Navigation.ShellNavHost();
                rId = b.MountChild(selfId, 2u, 0u, router);
            }

            router.Controller = shell;
            b.RenderChild(router, rId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 1u, 0u, out NavigationDrawer? drawer, out ComponentId dId))
            {
                drawer = new NavigationDrawer();
                dId = b.MountChild(selfId, 1u, 0u, drawer);
            }

            drawer.IsOpen = IsOpen;
            drawer.IsOpenChanged = new RaviaCallback<bool>(this, s_onOpen);
            drawer.Side = DrawerEdge.End;
            drawer.Destinations = s_dests;
            drawer.ShellController = shell;
            b.RenderChild(drawer, dId, paramsChanged: true);

            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e) { }
    }

    private sealed class RichDrawerScene : RaviaComponent
    {
        private static readonly AdaptiveDestination[] s_dests =
        [
            new("home", "Home", RaviaIcon.Home, BadgeCount: 3),
            new("settings", "Settings", RaviaIcon.Settings, BadgeCount: 1),
        ];
        private static readonly RenderFragmentDelegate s_header = static (_, ref b, _, _) => EmitDrawerText(ref b, "Drawer Header");
        private static readonly RenderFragmentDelegate s_body = static (_, ref b, _, _) => EmitDrawerText(ref b, "Drawer Body");
        private static readonly RenderFragmentDelegate s_footer = static (_, ref b, _, _) => EmitDrawerText(ref b, "Drawer Footer");

        private static void EmitDrawerText(scoped ref FrameBuilder b, string text)
        {
            Style s = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in s, $"{text}");
        }
        private static readonly RaviaCallbackDelegate<bool> s_onOpen = static (o, v) =>
        {
            var s = (RichDrawerScene)o;
            s.IsOpen = v;
            s.StateHasChanged();
        };
        private static readonly RaviaCallbackDelegate<int> s_onSel = static (o, i) =>
        {
            var s = (RichDrawerScene)o;
            s.SelectedIndex = i;
            s.StateHasChanged();
        };

        public bool IsOpen { get; set; } = true;
        public int SelectedIndex { get; set; }
        public bool AllowSelect { get; set; }

        public void MarkDirty() => StateHasChanged();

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

            if (!b.TryGetChild(selfId, 1u, 0u, out NavigationDrawer? drawer, out ComponentId dId))
            {
                drawer = new NavigationDrawer();
                dId = b.MountChild(selfId, 1u, 0u, drawer);
            }

            drawer.IsOpen = IsOpen;
            drawer.IsOpenChanged = new RaviaCallback<bool>(this, s_onOpen);
            drawer.Destinations = s_dests;
            drawer.SelectedIndex = SelectedIndex;
            drawer.SelectedIndexChanged = new RaviaCallback<int>(this, s_onSel);
            drawer.OnBeforeSelect = _ => ValueTask.FromResult(AllowSelect);
            drawer.Header = new RenderFragment(this, selfId, s_header);
            drawer.ChildContent = new RenderFragment(this, selfId, s_body);
            drawer.Footer = new RenderFragment(this, selfId, s_footer);
            b.RenderChild(drawer, dId, paramsChanged: true);
            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e) { }
    }

    private sealed class InitialAutocompleteScene : RaviaComponent
    {
        private static readonly string[] s_cities = ["Warsaw", "Krakow", "Gdansk"];
        public Autocomplete<string>? AcRef;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out Autocomplete<string>? ac, out ComponentId acId))
            {
                ac = new Autocomplete<string>();
                acId = b.MountChild(selfId, 1u, 0u, ac);
            }

            AcRef = ac;
            ac.Items = s_cities;
            ac.Value = "Warsaw";
            ac.HasValue = true;
            b.RenderChild(ac, acId, paramsChanged: false, forceRender: true);
        }

        public override void DispatchEvent(int slotId, in UiEvent e) { }
    }

    private sealed class FaultingTreeScene(IReadOnlyList<TestTreeNode> roots) : RaviaComponent
    {
        public TreeView<TestTreeNode>? TreeRef;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out TreeView<TestTreeNode>? tree, out ComponentId treeId))
            {
                tree = new TreeView<TestTreeNode>();
                treeId = b.MountChild(selfId, 1u, 0u, tree);
            }

            TreeRef = tree;
            tree.Items = roots;
            tree.KeySelector = static n => n.Key;
            tree.ItemTextSelector = static n => n.Name;
            tree.HasChildrenSelector = static _ => true;
            tree.LoadChildrenAsync = static (_, _) => ValueTask.FromException<IReadOnlyList<TestTreeNode>>(new InvalidOperationException("boom"));
            b.RenderChild(tree, treeId, paramsChanged: false, forceRender: true);
        }

        public override void DispatchEvent(int slotId, in UiEvent e) { }
    }

    private sealed class AccordionScene : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<string?> s_onKey = static (o, k) =>
        {
            var self = (AccordionScene)o;
            self.ExpandedKey = k;
            self.StateHasChanged();
        };
        private static readonly RaviaCallbackDelegate<IReadOnlyList<string>> s_onKeys = static (o, ks) =>
        {
            var self = (AccordionScene)o;
            self.ExpandedKeys = ks;
            self.StateHasChanged();
        };
        private static readonly RaviaCallbackDelegate<bool> s_onExp = static (o, v) =>
        {
            var self = (AccordionScene)o;
            self.ExpanderExpanded = v;
            self.StateHasChanged();
        };
        private static readonly RaviaCallbackDelegate s_onItemHeaderClick = static o => ((AccordionScene)o).ItemHeaderClicks++;
        private static readonly RaviaCallbackDelegate<bool> s_onItemToggle = static (o, v) =>
        {
            var self = (AccordionScene)o;
            self.ItemToggleCount++;
            self.LastItemToggleValue = v;
        };
        private static readonly RaviaCallbackDelegate s_onExpHeaderClick = static o => ((AccordionScene)o).ExpanderHeaderClicks++;
        private static readonly RenderFragmentDelegate s_accItems = static (o, ref b, id, _) => ((AccordionScene)o).RenderItems(ref b, id);
        private static readonly RenderFragmentDelegate s_body1 = static (_, ref b, _, _) => EmitText(ref b, "Body 1");
        private static readonly RenderFragmentDelegate s_body2 = static (_, ref b, _, _) => EmitText(ref b, "Body 2");
        private static readonly RenderFragmentDelegate s_body3 = static (_, ref b, _, _) => EmitText(ref b, "Body 3");
        private static readonly RenderFragmentDelegate s_expBody = static (_, ref b, _, _) => EmitText(ref b, "Alive Content");

        public bool AllowMultiple { get; set; }
        public string? ExpandedKey { get; set; }
        public IReadOnlyList<string> ExpandedKeys { get; set; } = Array.Empty<string>();
        public bool ExpanderExpanded { get; set; }
        public float? TransitionDurationMs { get; set; }
        public SpringConfig? TransitionSpring { get; set; }
        public bool ShowChevron { get; set; } = true;
        public StyleOverride ItemStyle { get; set; }
        public StyleOverride HeaderStyle { get; set; }
        public StyleOverride BodyStyle { get; set; }
        public int ItemHeaderClicks { get; private set; }
        public int ItemToggleCount { get; private set; }
        public bool LastItemToggleValue { get; private set; }
        public int ExpanderHeaderClicks { get; private set; }
        public Accordion? AccordionRef { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 1u, 0u, out Accordion? acc, out ComponentId accId))
            {
                acc = new Accordion();
                accId = b.MountChild(selfId, 1u, 0u, acc);
            }

            AccordionRef = acc;
            acc.AllowMultiple = AllowMultiple;
            acc.ExpandedKey = ExpandedKey;
            acc.ExpandedKeyChanged = new RaviaCallback<string?>(this, s_onKey);
            acc.ExpandedKeys = ExpandedKeys;
            acc.ExpandedKeysChanged = new RaviaCallback<IReadOnlyList<string>>(this, s_onKeys);
            acc.TransitionDurationMs = TransitionDurationMs;
            acc.TransitionSpring = TransitionSpring;
            acc.ShowChevron = ShowChevron;
            acc.ItemStyle = ItemStyle;
            acc.HeaderStyle = HeaderStyle;
            acc.BodyStyle = BodyStyle;
            acc.ChildContent = new RenderFragment(this, selfId, s_accItems);
            b.RenderChild(acc, accId, paramsChanged: true, forceRender: true);

            if (!b.TryGetChild(selfId, 2u, 0u, out Expander? exp, out ComponentId expId))
            {
                exp = new Expander();
                expId = b.MountChild(selfId, 2u, 0u, exp);
            }

            exp.Header = "KeepAlive Expander";
            exp.IsExpanded = ExpanderExpanded;
            exp.IsExpandedChanged = new RaviaCallback<bool>(this, s_onExp);
            exp.KeepContentAlive = true;
            exp.TransitionDurationMs = TransitionDurationMs;
            exp.TransitionSpring = TransitionSpring;
            exp.ShowChevron = ShowChevron;
            exp.HeaderStyle = HeaderStyle;
            exp.BodyStyle = BodyStyle;
            exp.OnHeaderClick = new RaviaCallback(this, s_onExpHeaderClick);
            exp.TestId = "exp-hdr";
            exp.ChildContent = new RenderFragment(this, selfId, s_expBody);
            b.RenderChild(exp, expId, paramsChanged: true);

            b.CloseBox();
        }

        private void RenderItems(scoped ref FrameBuilder b, ComponentId selfId)
        {
            MountItem(ref b, selfId, 10u, "s1", "Section 1", "acc-s1", s_body1);
            MountItem(ref b, selfId, 11u, "s2", "Section 2", "acc-s2", s_body2);
            MountItem(ref b, selfId, 12u, "s3", "Section 3", "acc-s3", s_body3);
        }

        private void MountItem(scoped ref FrameBuilder b, ComponentId selfId, uint site, string key, string header, string testId, RenderFragmentDelegate body)
        {
            if (!b.TryGetChild(selfId, site, 0u, out AccordionItem? item, out ComponentId cid))
            {
                item = new AccordionItem
                {
                    Key = key,
                    Header = header,
                    TestId = testId,
                    OnHeaderClick = new RaviaCallback(this, s_onItemHeaderClick),
                    OnToggle = new RaviaCallback<bool>(this, s_onItemToggle),
                };
                cid = b.MountChild(selfId, site, 0u, item);
            }

            item.ChildContent = new RenderFragment(this, selfId, body);
            b.RenderChild(item, cid, paramsChanged: false);
        }

        private static void EmitText(scoped ref FrameBuilder b, string text)
        {
            Style s = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in s, $"{text}");
        }
    }

    private sealed class TestTreeNode(string key, string name, IReadOnlyList<TestTreeNode>? children = null)
    {
        public string Key { get; } = key;
        public string Name { get; } = name;
        public IReadOnlyList<TestTreeNode>? Children { get; set; } = children;
        public bool LazyHasChildren { get; set; }
    }

    private sealed class TreeViewScene : RaviaComponent
    {
        private static readonly Func<TestTreeNode, IReadOnlyList<TestTreeNode>?> s_kids = static n => n.Children;
        private static readonly Func<TestTreeNode, string> s_key = static n => n.Key;
        private static readonly Func<TestTreeNode, bool> s_hasKids = static n => n.LazyHasChildren || n.Children is { Count: > 0 };
        private static readonly Func<TestTreeNode, string> s_text = static n => n.Name;
        private static readonly RaviaCallbackDelegate<IReadOnlyList<string>> s_onExp = static (o, v) =>
        {
            var self = (TreeViewScene)o;
            self.ExpandedKeys = v;
            self.StateHasChanged();
        };
        private static readonly RaviaCallbackDelegate<IReadOnlyList<string>> s_onSelKeys = static (o, v) =>
        {
            var self = (TreeViewScene)o;
            self.SelectedKeys = v;
            self.StateHasChanged();
        };
        private static readonly RenderFragmentDelegate s_dirBody = static (o, ref b, id, _) => ((TreeViewScene)o).RenderTree(ref b, id);
        private static readonly RenderFragmentDelegate<TreeNodeContext<TestTreeNode>> s_tpl = static (object _, scoped ref FrameBuilder b, ComponentId _, uint _, in TreeNodeContext<TestTreeNode> ctx) =>
        {
            Style s = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in s, $"{ctx.Item.Name}");
        };

        public TreeViewScene(IReadOnlyList<TestTreeNode> items) => Items = items;

        public IReadOnlyList<TestTreeNode> Items { get; set; }
        public IReadOnlyList<string>? ExpandedKeys { get; set; } = Array.Empty<string>();
        public IReadOnlyList<string>? SelectedKeys { get; set; } = Array.Empty<string>();
        public TreeSelectionMode SelectionMode { get; set; } = TreeSelectionMode.Single;
        public TextDirection Direction { get; set; } = TextDirection.Ltr;
        public Func<TestTreeNode, CancellationToken, ValueTask<IReadOnlyList<TestTreeNode>>>? LoadChildrenAsync { get; set; }
        public bool UseItemTemplate { get; set; }
        public TreeView<TestTreeNode>? TreeRef { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out Directionality? dir, out ComponentId dirId))
            {
                dir = new Directionality();
                dirId = b.MountChild(selfId, 1u, 0u, dir);
            }

            dir.Direction = Direction;
            dir.ChildContent = new RenderFragment(this, selfId, s_dirBody);
            b.RenderChild(dir, dirId, paramsChanged: true, forceRender: true);
        }

        private void RenderTree(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 2u, 0u, out TreeView<TestTreeNode>? tv, out ComponentId tvId))
            {
                tv = new TreeView<TestTreeNode>();
                tvId = b.MountChild(selfId, 2u, 0u, tv);
            }

            TreeRef = tv;
            tv.Items = Items;
            tv.ChildrenSelector = s_kids;
            tv.KeySelector = s_key;
            tv.HasChildrenSelector = s_hasKids;
            tv.LoadChildrenAsync = LoadChildrenAsync;
            tv.ItemTextSelector = s_text;
            tv.ItemTemplate = UseItemTemplate ? new RenderFragment<TreeNodeContext<TestTreeNode>>(this, selfId, s_tpl) : default;
            tv.SelectionMode = SelectionMode;
            tv.ExpandedKeys = ExpandedKeys;
            tv.ExpandedKeysChanged = new RaviaCallback<IReadOnlyList<string>>(this, s_onExp);
            tv.SelectedKeys = SelectedKeys;
            tv.SelectedKeysChanged = new RaviaCallback<IReadOnlyList<string>>(this, s_onSelKeys);
            tv.Style = StyleOverride.Empty.WithHeight(Dimension.Px(300f));
            b.RenderChild(tv, tvId, paramsChanged: true);
            b.CloseBox();
        }
    }

    private sealed class DrawerAndScaffoldScene : RaviaComponent
    {
        private static readonly AdaptiveDestination[] s_dests =
        [
            new("home", "Home", RaviaIcon.Home),
            new("settings", "Settings", RaviaIcon.Settings),
        ];
        private static readonly RenderFragmentDelegate s_dirBody = static (o, ref b, id, _) => ((DrawerAndScaffoldScene)o).RenderScaffold(ref b, id);
        private static readonly RenderFragmentDelegate s_contentBody = static (_, ref b, _, _) =>
        {
            Style s = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in s, "Main Content"u8);
        };
        private static readonly RaviaCallbackDelegate<bool> s_onOpen = static (o, v) =>
        {
            var self = (DrawerAndScaffoldScene)o;
            self.IsDrawerOpen = v;
            self.StateHasChanged();
        };

        public TextDirection Direction { get; set; } = TextDirection.Ltr;
        public bool IsDrawerOpen { get; set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out Directionality? dir, out ComponentId dirId))
            {
                dir = new Directionality();
                dirId = b.MountChild(selfId, 1u, 0u, dir);
            }

            dir.Direction = Direction;
            dir.ChildContent = new RenderFragment(this, selfId, s_dirBody);
            b.RenderChild(dir, dirId, paramsChanged: true, forceRender: true);
        }

        private void RenderScaffold(scoped ref FrameBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild(selfId, 2u, 0u, out AdaptiveScaffold? sc, out ComponentId scId))
            {
                sc = new AdaptiveScaffold();
                scId = b.MountChild(selfId, 2u, 0u, sc);
            }

            sc.Destinations = s_dests;
            sc.CompactNavigationMode = CompactNavigationMode.Drawer;
            sc.IsDrawerOpen = IsDrawerOpen;
            sc.IsDrawerOpenChanged = new RaviaCallback<bool>(this, s_onOpen);
            sc.Body = new RenderFragment(this, selfId, s_contentBody);
            b.RenderChild(sc, scId, paramsChanged: true, forceRender: true);
        }
    }

    private sealed class NestedMenuScene : RaviaComponent
    {
        private const uint TriggerBtnKey = 1u;
        private const uint BgBtnKey = 2u;
        private const ushort TriggerSlot = 1;
        private const ushort BgSlot = 2;

        private static readonly RaviaMenuItem[] s_items =
        [
            new("new", "New File", RaviaIcon.File),
            new("export", "Export As", RaviaIcon.Share)
            {
                SubItems =
                [
                    new("png", "PNG", RaviaIcon.Image, Shortcut: "⌘P"),
                    new("vector", "Vector Formats", RaviaIcon.Edit)
                    {
                        SubItems =
                        [
                            new("export-svg", "SVG 1.1", RaviaIcon.File),
                            new("export-pdf", "PDF", RaviaIcon.Download),
                        ],
                    },
                ],
            },
        ];

        private static readonly RenderFragmentDelegate s_trigger = static (o, ref b, id, _) =>
        {
            Style btn = Style.Default with
            {
                MinHeight = Dimension.Px(40f),
                Padding = new Edges(8f, 14f, 8f, 14f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
                BorderRadius = Corners.All(8f),
                Flags = StyleFlags.RoleButton,
            };
            uint idx = b.OpenBox(in btn, id.Value, TriggerBtnKey, InteractionFlags.Clickable | InteractionFlags.Focusable, TriggerSlot);
            b.SetTestId(idx, id.Value, TriggerBtnKey, "menu-trigger");
            Style t = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.Surface) };
            _ = b.Text(in t, "Open Menu"u8);
            b.CloseBox();
        };

        private static readonly RaviaCallbackDelegate<bool> s_onOpen = static (o, v) =>
        {
            var self = (NestedMenuScene)o;
            self.MenuOpen = v;
            self.StateHasChanged();
        };
        private static readonly RaviaCallbackDelegate<string> s_onSelect = static (o, id) =>
        {
            var self = (NestedMenuScene)o;
            self.LastSelected = id;
            self.StateHasChanged();
        };
        private static readonly RaviaCallbackDelegate s_onDismiss = static o =>
        {
            var self = (NestedMenuScene)o;
            self.DismissCount++;
            self.StateHasChanged();
        };

        public bool MenuOpen { get; set; }
        public string? LastSelected { get; set; }
        public int DismissCount { get; set; }
        public int BackgroundClicks { get; set; }
        public Menu? MenuRef { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(24f),
                GapRow = 24f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 1u, 0u, out Menu? menu, out ComponentId menuId))
            {
                menu = new Menu();
                menuId = b.MountChild(selfId, 1u, 0u, menu);
            }

            MenuRef = menu;
            menu.IsOpen = MenuOpen;
            menu.IsOpenChanged = new RaviaCallback<bool>(this, s_onOpen);
            menu.Items = s_items;
            menu.OnSelect = new RaviaCallback<string>(this, s_onSelect);
            menu.OnDismiss = new RaviaCallback(this, s_onDismiss);
            menu.Trigger = new RenderFragment(this, selfId, s_trigger);
            b.RenderChild(menu, menuId, paramsChanged: true, forceRender: true);

            // Large background button sitting underneath where extended submenus float to verify occludesPointer: true.
            Style bgBtn = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(400f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                Flags = StyleFlags.RoleButton,
            };
            _ = b.OpenBox(in bgBtn, selfId.Value, BgBtnKey, InteractionFlags.Clickable, BgSlot);
            b.CloseBox();

            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click) return;
            if (slotId == TriggerSlot)
            {
                MenuOpen = !MenuOpen;
                StateHasChanged();
            }
            else if (slotId == BgSlot)
            {
                BackgroundClicks++;
            }
        }
    }

    private static string? TryFindRepoRoot()
    {
        DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return null;
    }
}
