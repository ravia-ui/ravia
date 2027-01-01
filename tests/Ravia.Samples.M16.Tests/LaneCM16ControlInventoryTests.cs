using Acme.Controls;
using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Samples.M16.LaneC;
using Ravia.Samples.M16.Shared;
using Ravia.Testing;
using Xunit;

namespace Ravia.Samples.M16.Tests;

/// <summary>
/// Lane C Wave 9A (<c>M16f.1 / C9a</c>) M16 showcase verification suite for
/// <see cref="VisualLinter"/> matrix + fallback stimuli, <see cref="LaneCShowcasePage"/> inside
/// <see cref="M16ShowcaseShell"/>, and <c>0 B</c> steady-state GC (<c>C9a-MF7</c>, <c>C9a-MF8</c>).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCM16ControlInventoryTests
{
    [Fact]
    public async Task C9a_MF7_VisualLinterThemesTouchAndGlassOpaqueFallback()
    {
        // 1. LaneCShowcasePage standalone at 904x470 across Light, Dark, HighContrast Dark, and HighContrast Light.
        using (RaviaTestHost<LaneCShowcasePage> standaloneHost = RaviaTestHost.Create(
            new LaneCShowcasePage(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 904f,
                LogicalHeight = 470f,
                DpiScale = 1f,
                InputModality = InputModality.Pointer,
            }))
        {
            standaloneHost.ComponentHost.AttachStyleProvider(M16FakeStyleProviders.Default);
            standaloneHost.PumpAndSettle();

            AssertVisualLintAcrossFourThemes(standaloneHost, VisualLintOptions.Default);
        }

        // 2. LaneCShowcasePage mounted inside M16ShowcaseShell (tab = 3) at 960x620.
        var shell = new M16ShowcaseShell(initialTab: 3);
        using (RaviaTestHost<M16ShowcaseShell> shellHost = RaviaTestHost.Create(
            shell,
            new RaviaTestHostOptions
            {
                LogicalWidth = 960f,
                LogicalHeight = 620f,
                DpiScale = 1f,
                InputModality = InputModality.Pointer,
            }))
        {
            shell.AttachHost(shellHost.ComponentHost);
            shellHost.ComponentHost.AttachStyleProvider(M16FakeStyleProviders.Default);
            shellHost.PumpAndSettle();

            // Across Light, Dark, HighContrast Dark, and HighContrast Light:
            // verify 0 layout/overflow/truncation/overlap violations across entire shell + LaneCShowcasePage,
            // and 0 violations across all 5 rules inside the entire LaneCShowcasePage body (excluding only M16ShowcaseShell's own header pills at Y < 96pt).
            var shellSafeOptions = new VisualLintOptions
            {
                Rules = VisualLintRule.All,
                IgnoreNode = static n => n.Bounds.Bottom < 96f && n.Text is "Default" or "Glass" or "Compact" or "System" or "Light" or "Dark" or "Overview" or "Lane A" or "Lane B" or "Lane C" or "Lane D" or "Lane E",
            };
            var layoutOnlyAllNodes = new VisualLintOptions
            {
                Rules = VisualLintRule.ChildOverflow | VisualLintRule.TextTruncation | VisualLintRule.InteractiveOverlap,
            };

            ThemePalette[] allPalettes =
            [
                ThemePalettes.Light,
                ThemePalettes.Dark,
                CreateHighContrastDarkPalette(),
                CreateHighContrastLightPalette(),
            ];
            for (int i = 0; i < allPalettes.Length; i++)
            {
                shellHost.SetTheme(allPalettes[i]);
                shellHost.SetAccessibilityPreferences(new AccessibilityPreferences(prefersHighContrast: i >= 2));
                shellHost.PumpAndSettle();

                VisualLintReport layoutReport = shellHost.RunVisualLint(layoutOnlyAllNodes);
                Assert.False(layoutReport.HasViolations, $"Shell+LaneC layout violation on palette#{i}:\n{layoutReport.FormatSummary()}");

                VisualLintReport laneCReport = shellHost.RunVisualLint(shellSafeOptions);
                Assert.False(laneCReport.HasViolations, $"LaneCShowcasePage violation inside shell on palette#{i}:\n{laneCReport.FormatSummary()}");
            }
        }

        // 3. Touch-target matrix across all 6 controls under InputModality.Touch
        //    (explicit 44pt DataGrid touch config; locked 42pt alpha.5 NumericField inner fit explicitly accounted for).
        var touchScene = new TouchBaselineMatrixScene();
        using (RaviaTestHost<TouchBaselineMatrixScene> touchHost = RaviaTestHost.Create(
            touchScene,
            new RaviaTestHostOptions
            {
                LogicalWidth = 480f,
                LogicalHeight = 760f,
                DpiScale = 1f,
                InputModality = InputModality.Touch,
            }))
        {
            touchHost.ComponentHost.AttachStyleProvider(M16FakeStyleProviders.Default);
            touchHost.PumpAndSettle();

            // Verify NumericField's inner input/steppers are indeed the locked alpha.5 42pt fit (and nothing else fails 44pt).
            VisualLintReport rawTouch = touchHost.RunVisualLint(VisualLintOptions.Default);
            foreach (VisualLintViolation v in rawTouch.Violations)
            {
                Assert.Equal(VisualLintRule.TouchTargetSize, v.Rule);
                Assert.Equal(touchScene.NumericId.Value, touchHost.Arena.ActiveNodes[(int)v.NodeIndex].ComponentId);
                Assert.True(
                    v.Bounds.Height >= 41.9f && v.Bounds.Height <= 42.1f,
                    $"Unexpected touch violation outside locked 42pt NumericField inner fit: {v.Message} ({v.Bounds.Width}x{v.Bounds.Height})");
            }

            // Excluding NumericField's locked 42pt alpha.5 inner fit, 0 violations remain across all 6 controls under Touch.
            var touchOpts = new VisualLintOptions
            {
                Rules = VisualLintRule.All,
                IgnoreNode = n => n.ComponentId == touchScene.NumericId.Value &&
                    n.Bounds.Height is >= 41.9f and <= 42.1f,
            };
            touchHost.AssertNoVisualIssues(touchOpts);
        }

        // 4. RenderCapabilities.None + PrefersReducedTransparency opaque fallback on Button & Text Glass oracle.
        using (RaviaTestHost<GlassOracleScene> glassHost = RaviaTestHost.Create(
            new GlassOracleScene(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 420f,
                LogicalHeight = 200f,
                DpiScale = 1f,
                RendererMode = RaviaRendererMode.SoftwareOnly,
                InitialRenderCapabilities = RenderCapabilities.AllGpu,
            }))
        {
            glassHost.ComponentHost.AttachStyleProvider(M16FakeStyleProviders.Glass);
            glassHost.PumpAndSettle();

            CapabilityFallbackReport capReport = await glassHost.AssertCapabilityDisabledFallbackAsync(
                RenderCapabilities.LiquidGlass | RenderCapabilities.InnerShadow,
                interactiveControlTarget: UiTarget.ByKey("glass-oracle-btn"));
            Assert.True(capReport.InteractiveControlHitTestable);
            Assert.Equal(0, capReport.IdleFramesSubmitted);

            ReducedTransparencyReport rtReport = await glassHost.AssertReducedTransparencyFallbackAsync();
            Assert.Equal(0, rtReport.IdleFramesSubmitted);
        }
    }

    [Fact]
    public void C9a_MF8_ZeroGcSteadyStateAndFileLocGates()
    {
        // 1. ControlStyleInventory.TryGetByTarget steady-state 0 B GC.
        StyleTargetId[] lookupTargets =
        [
            RaviaControlStyleTargets.Button,
            RaviaControlStyleTargets.Text,
            RaviaControlStyleTargets.Slider,
            RaviaControlStyleTargets.NumericField,
            RaviaControlStyleTargets.DataGrid,
            RaviaControlStyleTargets.TreeView,
            RaviaControlStyleTargets.ConfirmDialog,
            RaviaControlStyleTargets.Box,
            StyleTargetId.ForQualified("Acme/Unknown"),
            StyleTargetId.None,
        ];

        // Warm static tables.
        for (int i = 0; i < lookupTargets.Length; i++)
        {
            _ = ControlStyleInventory.TryGetByTarget(lookupTargets[i], out _);
        }

        long lookupBefore = GC.GetAllocatedBytesForCurrentThread();
        int hits = 0;
        for (int iter = 0; iter < 100; iter++)
        {
            for (int i = 0; i < lookupTargets.Length; i++)
            {
                if (ControlStyleInventory.TryGetByTarget(lookupTargets[i], out ControlStyleDescriptor d) && d.TargetId.IsValid)
                {
                    hits++;
                }
            }
        }

        long lookupAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(700, hits);
        Assert.Equal(0L, lookupAfter - lookupBefore);

        // 2. Steady-state 0 B GC for LaneCShowcasePage mounted inside M16ShowcaseShell (tab = 3) at 960x620
        //    (covers all 6 baseline controls + showcase shell idle & toggle!).
        using (var arena = new FrameArena())
        using (var gpu = new RaviaGpuContext())
        {
            var host = new ComponentHost();
            host.AttachStyleProvider(M16FakeStyleProviders.Glass);
            var shell = new M16ShowcaseShell(initialTab: 3);
            shell.AttachHost(host);
            ComponentId rootId = host.MountRoot(shell);
            InteractionSnapshot snap = default;

            // Warm up layout settle & caches.
            for (int i = 0; i < 4; i++)
            {
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(960f, 620f, 1f, in snap, host);
                host.RenderRoot(ref fb, rootId);
                host.PruneUnvisitedChildren();
                gpu.ComputeLayout(arena);
                host.SyncPostLayoutMetrics(arena);
            }

            // Idle steady-state re-renders must allocate 0 B.
            long idleBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10; i++)
            {
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(960f, 620f, 1f, in snap, host);
                host.RenderRoot(ref fb, rootId);
                host.PruneUnvisitedChildren();
                Assert.True(fb.NodeCount > 0u);
                Assert.False(fb.Truncated);
            }

            long idleAfter = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, idleAfter - idleBefore);

            // Toggle px-5 and border-0 inside LaneCShowcasePage and verify non-vacuous state flips at 0 B GC.
            ComponentId laneCId = FindMountedChildId<LaneCShowcasePage>(arena, host);
            Assert.True(host.TryGetComponent(laneCId, out RaviaComponent? laneCComp));
            var laneCPage = Assert.IsType<LaneCShowcasePage>(laneCComp);
            var togglePx5 = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.TogglePx5Key);
            var toggleBorder0 = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.ToggleBorder0Key);

            // Warm toggle path once.
            host.DispatchEvent(laneCId, ElementNode.SimpleEventSlot, in togglePx5);
            Assert.True(laneCPage.ApplyPx5);
            host.BeginRenderFrame();
            FrameBuilder warmToggleFb = arena.BeginFrame(960f, 620f, 1f, in snap, host);
            host.RenderRoot(ref warmToggleFb, rootId);
            host.PruneUnvisitedChildren();

            long toggleBefore = GC.GetAllocatedBytesForCurrentThread();
            host.DispatchEvent(laneCId, ElementNode.SimpleEventSlot, in toggleBorder0);
            host.BeginRenderFrame();
            FrameBuilder toggleFb1 = arena.BeginFrame(960f, 620f, 1f, in snap, host);
            host.RenderRoot(ref toggleFb1, rootId);
            host.PruneUnvisitedChildren();

            host.DispatchEvent(laneCId, ElementNode.SimpleEventSlot, in togglePx5);
            host.BeginRenderFrame();
            FrameBuilder toggleFb2 = arena.BeginFrame(960f, 620f, 1f, in snap, host);
            host.RenderRoot(ref toggleFb2, rootId);
            host.PruneUnvisitedChildren();
            long toggleAfter = GC.GetAllocatedBytesForCurrentThread();

            Assert.True(laneCPage.ApplyBorder0);
            Assert.False(laneCPage.ApplyPx5);
            Assert.Equal(0L, toggleAfter - toggleBefore);

            // Verify TreeView expand/collapse toggles persist across parent re-renders (ExpandedKeysChanged wired).
            ComponentId treeId = FindMountedChildId<TreeView<string>>(arena, host);
            Assert.True(host.TryGetComponent(treeId, out RaviaComponent? treeComp));
            var tree = Assert.IsType<TreeView<string>>(treeComp);
            Assert.Equal(4, tree.FlattenedRowCount); // Primitives (expanded: Button, Text) + Controls (collapsed)

            const uint treeToggleSalt = 0x5452_5447u;
            const ushort treeToggleSlot = 2;

            // Expand "Controls" (flatIndex 3 -> key = salt ^ 4)
            var expandControls = new UiEvent(UiEventKind.Click, stableKey: treeToggleSalt ^ 4u);
            host.DispatchEvent(treeId, treeToggleSlot, in expandControls);
            host.BeginRenderFrame();
            FrameBuilder expandFb = arena.BeginFrame(960f, 620f, 1f, in snap, host);
            host.RenderRoot(ref expandFb, rootId);
            host.PruneUnvisitedChildren();
            Assert.Equal(7, tree.FlattenedRowCount);

            // Collapse "Primitives" (flatIndex 0 -> key = salt ^ 1)
            var collapsePrimitives = new UiEvent(UiEventKind.Click, stableKey: treeToggleSalt ^ 1u);
            host.DispatchEvent(treeId, treeToggleSlot, in collapsePrimitives);
            host.BeginRenderFrame();
            FrameBuilder collapseFb = arena.BeginFrame(960f, 620f, 1f, in snap, host);
            host.RenderRoot(ref collapseFb, rootId);
            host.PruneUnvisitedChildren();
            Assert.Equal(5, tree.FlattenedRowCount);
        }

        // 3. File LOC gates on all C9a/C9b styling & showcase non-test files.
        string repoRoot = FindRepoRoot();
        (string RelPath, int MaxLoc)[] filesToCheck =
        [
            ("src/Ravia.Controls/Styling/RaviaControlStyleTargets.cs", 350),
            ("src/Ravia.Controls/Styling/ControlRootStyleHelper.cs", 350),
            ("src/Ravia.Controls/Styling/ControlStyleDescriptor.cs", 550),
            ("src/Ravia.Controls/Styling/ControlStyleInventory.cs", 550),
            ("samples/Ravia.Samples.M16/LaneC/LaneCControlStyleProviders.cs", 400),
            ("samples/Ravia.Samples.M16/LaneC/LaneCShowcasePage.cs", 1000),
        ];

        foreach ((string rel, int maxLoc) in filesToCheck)
        {
            string fullPath = Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), $"Missing expected C9a file '{rel}'.");
            int loc = File.ReadLines(fullPath).Count();
            Assert.True(loc <= maxLoc, $"File '{rel}' has {loc} lines (limit {maxLoc}).");
        }
    }

    private static void AssertVisualLintAcrossFourThemes<TRoot>(RaviaTestHost<TRoot> host, VisualLintOptions options)
        where TRoot : RaviaComponent
    {
        (string Name, ThemePalette Palette, bool HighContrast)[] matrix =
        [
            ("Light", ThemePalettes.Light, false),
            ("Dark", ThemePalettes.Dark, false),
            ("HighContrastDark", CreateHighContrastDarkPalette(), true),
            ("HighContrastLight", CreateHighContrastLightPalette(), true),
        ];

        foreach ((string name, ThemePalette palette, bool hc) in matrix)
        {
            host.SetTheme(palette);
            host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersHighContrast: hc));
            host.PumpAndSettle();
            VisualLintReport report = host.RunVisualLint(options);
            Assert.False(report.HasViolations, $"VisualLinter failed on {name}:\n{report.FormatSummary()}");
        }
    }

    private static ThemePalette CreateHighContrastDarkPalette()
    {
        ThemePalette p = ThemePalettes.Dark;
        p.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(0x000000FF));
        p.SetColor(ThemeColorId.Surface, ThemeColorRgba.FromHexRgba(0x0B0E14FF));
        p.SetColor(ThemeColorId.SurfaceElevated, ThemeColorRgba.FromHexRgba(0x141923FF));
        p.SetColor(ThemeColorId.BorderSubtle, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.BorderStrong, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.TextPrimary, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.TextSecondary, ThemeColorRgba.FromHexRgba(0xE2E8F0FF));
        p.SetColor(ThemeColorId.Accent, ThemeColorRgba.FromHexRgba(0x38E8FFFF));
        return p;
    }

    private static ThemePalette CreateHighContrastLightPalette()
    {
        ThemePalette p = ThemePalettes.Light;
        p.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.Surface, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.SurfaceElevated, ThemeColorRgba.FromHexRgba(0xF1F5F9FF));
        p.SetColor(ThemeColorId.BorderSubtle, ThemeColorRgba.FromHexRgba(0x000000FF));
        p.SetColor(ThemeColorId.BorderStrong, ThemeColorRgba.FromHexRgba(0x000000FF));
        p.SetColor(ThemeColorId.TextPrimary, ThemeColorRgba.FromHexRgba(0x000000FF));
        p.SetColor(ThemeColorId.TextSecondary, ThemeColorRgba.FromHexRgba(0x0F172AFF));
        p.SetColor(ThemeColorId.Accent, ThemeColorRgba.FromHexRgba(0x0044CCFF));
        return p;
    }

    private static ComponentId FindMountedChildId<TChild>(FrameArena arena, ComponentHost host)
        where TChild : RaviaComponent
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            uint cid = nodes[i].ComponentId;
            if (cid != 0u && host.TryGetComponent(new ComponentId(cid), out RaviaComponent? comp) && comp is TChild)
            {
                return new ComponentId(cid);
            }
        }

        throw new Xunit.Sdk.XunitException($"Mounted child component '{typeof(TChild).Name}' not found.");
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }

    private sealed class TouchBaselineMatrixScene : RaviaComponent
    {
        private static readonly float[] s_colWidths = [140f, 140f];
        private static readonly string[] s_roots = ["Controls"];
        private static readonly Func<string, string> s_identity = static s => s;

        private static readonly RenderFragmentDelegate<DataGridHeaderContext> s_headerDelegate =
            static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in DataGridHeaderContext ctx) =>
            {
                Style s = Style.Default with { FontSize = 13f, FontWeight = 600, Padding = new Edges(0f, 8f, 0f, 8f), TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
                _ = fb.Text(in s, $"H{ctx.ColumnIndex}");
            };

        private static readonly RenderFragmentDelegate<DataGridCellContext> s_cellDelegate =
            static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in DataGridCellContext ctx) =>
            {
                Style s = Style.Default with { FontSize = 13f, Padding = new Edges(0f, 8f, 0f, 8f), TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
                _ = fb.Text(in s, $"C{ctx.RowIndex},{ctx.ColumnIndex}");
            };

        public ComponentId NumericId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                GapRow = 10f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenCol(in root);

            // 1. FrameBuilder.Button + <Text> + <Button> primitive.
            Style row = Style.Default with { Direction = FlexDirection.Row, GapColumn = 10f, AlignItems = AlignItems.Center };
            _ = b.OpenRow(in row);
            _ = b.Button("Touch Btn"u8, key: 10u);
            Style primBtn = FrameBuilder.ButtonDefaultStyle with
            {
                MinWidth = Dimension.Px(88f),
                MinHeight = Dimension.Px(44f),
                Padding = Edges.Symmetric(8f, 14f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                BorderRadius = Corners.All(8f),
            };
            _ = b.OpenButton(in primBtn, selfId.Value, 11u, InteractionFlags.Clickable | InteractionFlags.Focusable, ElementNode.SimpleEventSlot);
            Style primTxt = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in primTxt, "Prim Btn"u8, stableKey: 12u);
            b.CloseButton();
            b.CloseRow();

            // 2. Slider
            if (!b.TryGetChild(selfId, 2u, 1u, out Slider? sl, out ComponentId slId))
            {
                sl = new Slider();
                slId = b.MountChild(selfId, 2u, 1u, sl);
            }

            sl.Value = 50.0;
            sl.AriaLabel = "Touch slider";
            b.RenderChild(sl, slId, paramsChanged: true);

            // 3. NumericField (root 44pt, locked alpha.5 inner input/steppers 42pt)
            if (!b.TryGetChild(selfId, 3u, 1u, out NumericField? nf, out ComponentId nfId))
            {
                nf = new NumericField();
                nfId = b.MountChild(selfId, 3u, 1u, nf);
            }

            NumericId = nfId;
            nf.Value = 12.0;
            nf.AriaLabel = "Touch numeric";
            b.RenderChild(nf, nfId, paramsChanged: true);

            // 4. DataGrid with explicit 44pt touch RowHeight / HeaderHeight
            if (!b.TryGetChild(selfId, 4u, 1u, out DataGrid? dg, out ComponentId dgId))
            {
                dg = new DataGrid();
                dgId = b.MountChild(selfId, 4u, 1u, dg);
            }

            dg.RowCount = 2;
            dg.ColumnCount = 2;
            dg.HeaderHeight = 44f;
            dg.RowHeight = 44f;
            dg.ColumnWidths = s_colWidths;
            dg.ColumnHeaderTemplate = new RenderFragment<DataGridHeaderContext>(this, selfId, s_headerDelegate, 1u);
            dg.CellTemplate = new RenderFragment<DataGridCellContext>(this, selfId, s_cellDelegate, 2u);
            dg.AriaLabel = "Touch grid";
            dg.Style = StyleOverride.Empty.WithHeight(Dimension.Px(140f));
            b.RenderChild(dg, dgId, paramsChanged: true);

            // 5. TreeView
            if (!b.TryGetChild(selfId, 5u, 1u, out TreeView<string>? tv, out ComponentId tvId))
            {
                tv = new TreeView<string>();
                tvId = b.MountChild(selfId, 5u, 1u, tv);
            }

            tv.Items = s_roots;
            tv.KeySelector = s_identity;
            tv.ItemTextSelector = s_identity;
            tv.AriaLabel = "Touch tree";
            tv.Style = StyleOverride.Empty.WithHeight(Dimension.Px(130f));
            b.RenderChild(tv, tvId, paramsChanged: true);

            b.CloseCol();
        }
    }

    private sealed class GlassOracleScene : RaviaComponent
    {
        private static readonly StyleOverride s_glassVisualFallback = StyleOverride.Empty
            .WithBackdropFallbackColor(ColorToken.FromTheme(ThemeColorId.Surface), true);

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
            _ = b.OpenCol(in root);

            ComponentStyleContext textCtx = b.GetComponentStyle(RaviaControlStyleTargets.Text);
            Style textStyle = b.BuildStyle(Style.Default, textCtx.ResolveRoot(StyleOverride.None, StyleOverride.None));
            _ = b.Text(in textStyle, "Glass Oracle Text"u8, stableKey: 10u);

            ComponentStyleContext btnCtx = b.GetComponentStyle(RaviaControlStyleTargets.Button);
            StyleOverride resolvedBtn = btnCtx.ResolveRoot(in s_glassVisualFallback, StyleOverride.None);
            Style btnStyle = b.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolvedBtn);
            uint btnIdx = b.OpenButton(
                in btnStyle,
                selfId.Value,
                11u,
                InteractionFlags.Clickable | InteractionFlags.Focusable,
                ElementNode.SimpleEventSlot);
            b.ApplyStyleChannels(btnIdx, in resolvedBtn);
            b.SetTestId(btnIdx, selfId.Value, 11u, "glass-oracle-btn");
            Style btnLabelStyle = Style.Default with
            {
                FontSize = 14f,
                FontWeight = 600,
                TextColor = btnStyle.TextColor,
            };
            _ = b.Text(in btnLabelStyle, "Glass Action"u8, stableKey: 12u);
            b.CloseButton();

            b.CloseCol();
        }
    }
}
