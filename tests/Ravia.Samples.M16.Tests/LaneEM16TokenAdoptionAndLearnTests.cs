using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Ravia.Controls;
using Ravia.Diagnostics;
using Ravia.Host;
using Ravia.Samples.M16.LaneE;
using Ravia.Samples.M16.Shared;
using Ravia.Testing;
using Ravia.Tests.Fixtures;
using Xunit;

namespace Ravia.Samples.M16.Tests;

/// <summary>
/// Wave 9E Lane E (<c>E9b</c> / <c>M16h</c>) M16 showcase verification suite for
/// <see cref="LaneEShowcasePage"/> token parity, <see cref="VisualLinter"/> zero-clip headroom,
/// zero-GC inspector switching, safety degradation, WCAG AA hover contrast, and debug metadata stripping.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneEM16TokenAdoptionAndLearnTests
{
    private const string CanonicalThemeCss = """
        @theme {
            --color-brand: #2563EB;
            --color-content: #18181B;
            --color-on-brand: #FFFFFF;
            --spacing-control: 8px;
            --spacing-card: 16px;
            --spacing-toolbar: var(--spacing-control);
            --radius-control: 8px;
            --radius-card: 12px;
            --font-size-body: 14px;
            --font-size-title: 18px;
        }

        @theme dark {
            --color-brand: #60A5FA;
            --color-content: #F4F4F5;
            --color-on-brand: #09090B;
        }
        """;

    private const string CanonicalDefaultCss = """
        .surface {
            border-width: 1px;
            border-radius: var(--radius-card);
            padding: var(--spacing-card);
        }

        Button {
            @apply px-4 py-2;
            border-radius: var(--radius-control);
            text-color: var(--color-content);
        }

        Button.primary {
            background: var(--color-brand);
            text-color: var(--color-on-brand);
        }

        Chip.pill {
            border-radius: 999px;
        }

        Text {
            font-size: var(--font-size-body);
        }

        Panel {
            @apply surface;
        }

        Toolbar {
            gap: var(--spacing-toolbar);
        }

        Slider {
            @part thumb {
                @apply rounded-full bg-brand;
            }
        }

        @scope editor {
            Button {
                padding: 6px 12px;
            }
        }
        """;

    private const string CanonicalGlassCss = """
        @theme {
            --spacing-control: 10px;
            --radius-control: 12px;
            --radius-card: 14px;
        }

        .glass {
            @apply backdrop-glass-md shadow-inner;
            background: #FFFFFF20;
            border-width: 1px;
            border-color: #FFFFFF40;
        }

        .surface {
            @apply glass;
            border-radius: var(--radius-card);
            padding: var(--spacing-card);
        }

        Button {
            @apply glass px-4 py-2 rounded-xl;
            min-width: 96px;
            text-color: var(--color-content);
            @apply hover:bg-brand/95 hover:text-on-brand;
        }

        Button.primary {
            background: var(--color-brand);
            text-color: var(--color-on-brand);
            @apply hover:bg-brand/95 hover:text-on-brand;
        }

        Chip.pill {
            @apply glass;
            border-radius: 999px;
        }

        Text {
            font-size: var(--font-size-body);
        }

        Panel {
            @apply glass p-4;
            border-radius: var(--radius-card);
        }

        Toolbar {
            @apply glass;
            gap: var(--spacing-toolbar);
        }

        Slider {
            @part thumb {
                @apply rounded-full bg-brand;
            }
        }

        @scope editor {
            Button {
                padding: 4px 8px;
            }
        }
        """;

    private const string CanonicalCompactCss = """
        @theme {
            --spacing-control: 4px;
            --spacing-card: 10px;
            --radius-control: 4px;
            --radius-card: 6px;
            --font-size-body: 13px;
            --font-size-title: 16px;
        }

        .surface {
            border-width: 0px;
            border-radius: var(--radius-card);
            padding: var(--spacing-card);
        }

        Button {
            padding: 4px 8px;
            width: 120px;
            border-radius: var(--radius-control);
            text-color: var(--color-content);
        }

        Button.primary {
            background: var(--color-brand);
            text-color: var(--color-on-brand);
        }

        Chip.pill {
            border-radius: 999px;
            padding: 2px 8px;
        }

        Text {
            font-size: var(--font-size-body);
        }

        Panel {
            @apply surface;
        }

        Toolbar {
            gap: var(--spacing-toolbar);
        }

        Slider {
            @part thumb {
                @apply rounded-full bg-brand;
            }
        }

        @scope editor {
            Button {
                padding: 2px 6px;
            }
        }
        """;

    private const string OracleControlsSource = """
        using Ravia;

        namespace E9bOracleApp;

        [RaviaStyleTarget("Panel")]
        public sealed class Panel : RaviaComponent
        {
            public override StyleTargetId StyleTarget => RaviaStyleTargets.Panel;
            [Parameter] public RenderFragment ChildContent { get; set; }
            [Parameter] public StyleOverride Style { get; set; }
            [Parameter] public StyleVariantId StyleVariant { get; set; }
            [Parameter] public StyleClassId PublicClass { get; set; }
            [Parameter] public bool Unstyled { get; set; }
            [Parameter] public string? TestId { get; set; }

            public override void Render(scoped ref FrameBuilder b)
            {
                ComponentStyleContext ctx = b.GetComponentStyle(StyleVariant, Unstyled);
                StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, Style, PublicClass);
                Style st = b.BuildStyle(global::Ravia.Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Percent(100f) }, in resolved);
                uint idx = b.OpenCol(in st, componentId: b.OwnerId.Value, stableKey: 1u);
                b.MarkStyledRootNode(idx);
                b.ApplyStyleChannels(idx, in resolved);
                if (!string.IsNullOrEmpty(TestId)) b.SetTestId(idx, b.OwnerId.Value, 1u, TestId);
                if (ChildContent.HasValue) ChildContent.Invoke(ref b);
                b.CloseCol();
            }
        }

        [RaviaStyleTarget("Toolbar")]
        public sealed class Toolbar : RaviaComponent
        {
            public override StyleTargetId StyleTarget => RaviaStyleTargets.Toolbar;
            [Parameter] public RenderFragment ChildContent { get; set; }
            [Parameter] public StyleOverride Style { get; set; }
            [Parameter] public StyleVariantId StyleVariant { get; set; }
            [Parameter] public StyleClassId PublicClass { get; set; }
            [Parameter] public bool Unstyled { get; set; }
            [Parameter] public string? TestId { get; set; }

            public override void Render(scoped ref FrameBuilder b)
            {
                ComponentStyleContext ctx = b.GetComponentStyle(StyleVariant, Unstyled);
                StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, Style, PublicClass);
                Style st = b.BuildStyle(global::Ravia.Style.Default with { Direction = FlexDirection.Row, Width = Dimension.Percent(100f) }, in resolved);
                uint idx = b.OpenRow(in st, componentId: b.OwnerId.Value, stableKey: 1u);
                b.MarkStyledRootNode(idx);
                b.ApplyStyleChannels(idx, in resolved);
                if (!string.IsNullOrEmpty(TestId)) b.SetTestId(idx, b.OwnerId.Value, 1u, TestId);
                if (ChildContent.HasValue) ChildContent.Invoke(ref b);
                b.CloseRow();
            }
        }
        """;

    [Fact]
    public void E9b_MF6_LaneEShowcasePage_TokenParityVisualLinterAndZeroGc()
    {
        // 1. Compile canonical §2.2 stylesheets via Roslyn and assert bit-for-bit parity with LaneEShowcasePage tokens.
        using CompiledStyleAssembly compiled = CompileInMemory(
            "E9bParityApp",
            [("Controls.cs", OracleControlsSource.Replace("namespace E9bOracleApp;", "namespace E9bParityApp;", StringComparison.Ordinal))],
            [
                ("/p/ravia.theme.css", CanonicalThemeCss),
                ("/p/Styles/Default.ravia.css", CanonicalDefaultCss),
                ("/p/Styles/Glass.ravia.css", CanonicalGlassCss),
                ("/p/Styles/Compact.ravia.css", CanonicalCompactCss),
            ],
            emitWeb: false);
        Assert.Empty(compiled.GeneratorErrors);
        Type styleTokensType = compiled.Assembly.GetType("E9bParityApp.RaviaStyleTokens", throwOnError: true)!;

        var host = new ComponentHost();
        var page = new LaneEShowcasePage();
        ComponentId pageId = host.MountRoot(page);

        (uint Key, string SysName)[] systems =
        [
            (LaneEShowcasePage.SystemDefaultKey, "Default"),
            (LaneEShowcasePage.SystemGlassKey, "Glass"),
            (LaneEShowcasePage.SystemCompactKey, "Compact"),
        ];

        for (int i = 0; i < systems.Length; i++)
        {
            host.DispatchEvent(pageId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: systems[i].Key));
            string sysName = systems[i].SysName;
            Assert.Equal(ReadNestedTokenFloat(styleTokensType, sysName, "Spacing", "Control"), page.ActiveSpacingControl);
            Assert.Equal(ReadNestedTokenFloat(styleTokensType, sysName, "Spacing", "Card"), page.ActiveSpacingCard);
            Assert.Equal(ReadNestedTokenFloat(styleTokensType, sysName, "Spacing", "Toolbar"), page.ActiveSpacingToolbar);
            Assert.Equal(ReadNestedTokenFloat(styleTokensType, sysName, "Radius", "Control"), page.ActiveRadiusControl);
            Assert.Equal(ReadNestedTokenFloat(styleTokensType, sysName, "Radius", "Card"), page.ActiveRadiusCard);
            Assert.Equal(ReadNestedTokenFloat(styleTokensType, sysName, "FontSize", "Body"), page.ActiveFontSizeBody);
            Assert.Equal(ReadNestedTokenFloat(styleTokensType, sysName, "FontSize", "Title"), page.ActiveFontSizeTitle);
            Assert.True(page.ActiveTokenSummaryUtf8.Length > 0);
        }

        // 2. Mount M16ShowcaseShell on Lane E tab (tab 5) at 960x620 (clipped 904x470 body):
        //    assert VisualLinter reports 0 clipped/overflow issues across all 3 systems, Safety: stays inside bounds,
        //    0 idle frames, and 0 B steady-state GC!
        var shell = new M16ShowcaseShell(initialTab: 5);
        using RaviaTestHost<M16ShowcaseShell> testHost = RaviaTestHost.Create(
            shell,
            new RaviaTestHostOptions { LogicalWidth = 960f, LogicalHeight = 620f, DpiScale = 1f });
        shell.AttachHost(testHost.ComponentHost);
        testHost.ComponentHost.AttachStyleProvider(Acme.Controls.M16FakeStyleProviders.Default);
        _ = testHost.PumpAndSettle();

        uint[] shellSystemKeys = [200u, 201u, 202u]; // Default, Glass, Compact on M16ShowcaseShell
        for (int s = 0; s < shellSystemKeys.Length; s++)
        {
            testHost.ComponentHost.DispatchEvent(
                testHost.ComponentHost.RootId,
                ElementNode.SimpleEventSlot,
                new UiEvent(UiEventKind.Click, stableKey: shellSystemKeys[s]));
            _ = testHost.PumpAndSettle();

            VisualLintReport lintReport = testHost.RunVisualLint(new VisualLintOptions
            {
                Rules = VisualLintRule.ChildOverflow | VisualLintRule.TextTruncation,
            });
            Assert.Empty(lintReport.Violations);

            // Verify the Safety: row is present and fits within the 904x470 clipped body bounds.
            UiTreeSnapshot tree = testHost.GetTree();
            UiTreeNode? safetyNode = FindNodeByTextPrefix(tree.Roots, "Safety:");
            Assert.NotNull(safetyNode);
            Assert.True(
                safetyNode!.Bounds.Y + safetyNode.Bounds.Height <= 604f,
                $"Safety row bottom {safetyNode.Bounds.Y + safetyNode.Bounds.Height} exceeded body clip.");
        }

        // Idle check: clean host produces 0 idle frames.
        Assert.Equal(FrameStepKind.Idle, testHost.Controller.StepIfDirty().Kind);

        // Steady-state 0 B GC gate on LaneEShowcasePage inside M16ShowcaseShell.
        testHost.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 20, label: "E9bMF6LaneEShowcaseShell");
    }

    [Fact]
    public void H7_LaneEShowcasePage_LiveSystemSwitchesAndInspectorClicksAllocateZeroBytes()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(Acme.Controls.M16FakeStyleProviders.Default);

        var page = new LaneEShowcasePage();
        ComponentId rootId = host.MountRoot(page);
        InteractionSnapshot empty = default;

        void RenderOnce()
        {
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in empty, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
            Assert.False(fb.Truncated);
        }

        uint[] toggles =
        [
            LaneEShowcasePage.ToggleEditorScopeKey,
            LaneEShowcasePage.TogglePrimaryVariantKey,
            LaneEShowcasePage.TogglePx5Key,
            LaneEShowcasePage.ToggleHoverKey,
            LaneEShowcasePage.ToggleFocusKey,
        ];

        void RunSwitchAndToggleCycle()
        {
            // Live system switches via click: Default -> Glass -> Compact -> Default
            host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.SystemDefaultKey));
            RenderOnce();
            host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.SystemGlassKey));
            RenderOnce();
            host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.SystemCompactKey));
            RenderOnce();
            host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.SystemDefaultKey));
            RenderOnce();

            // Redundant click on already-active system
            host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.SystemDefaultKey));
            RenderOnce();

            // Host provider synchronization during Render
            host.AttachStyleProvider(Acme.Controls.M16FakeStyleProviders.Glass);
            RenderOnce();
            host.AttachStyleProvider(Acme.Controls.M16FakeStyleProviders.Compact);
            RenderOnce();
            host.AttachStyleProvider(Acme.Controls.M16FakeStyleProviders.Default);
            RenderOnce();

            // Inspector flag toggles (on and back off) + Render
            for (int i = 0; i < toggles.Length; i++)
            {
                host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: toggles[i]));
                RenderOnce();
                host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: toggles[i]));
                RenderOnce();
            }

            // Read precomputed UTF-8 token summary directly
            Assert.True(page.ActiveTokenSummaryUtf8.Length > 0);
        }

        // Warm up JIT and memoized inspector snapshots
        for (int w = 0; w < 3; w++)
        {
            RunSwitchAndToggleCycle();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int m = 0; m < 8; m++)
        {
            RunSwitchAndToggleCycle();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }

    [Fact]
    public void H7_Round2_LaneEShowcasePage_Over300UnseenStateCombinationsAllocateZeroBytes()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(Acme.Controls.M16FakeStyleProviders.Default);

        var page = new LaneEShowcasePage();
        ComponentId rootId = host.MountRoot(page);
        InteractionSnapshot empty = default;

        void RenderOnce()
        {
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in empty, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
            Assert.False(fb.Truncated);
            Assert.True(page.CachedLineCount > 0);
        }

        uint[] systemKeys =
        [
            LaneEShowcasePage.SystemDefaultKey,
            LaneEShowcasePage.SystemGlassKey,
            LaneEShowcasePage.SystemCompactKey,
        ];

        uint[] allTenToggles =
        [
            LaneEShowcasePage.ToggleEditorScopeKey,
            LaneEShowcasePage.TogglePrimaryVariantKey,
            LaneEShowcasePage.TogglePx5Key,
            LaneEShowcasePage.ToggleClearGlassBorderKey,
            LaneEShowcasePage.ToggleClearInnerShadowKey,
            LaneEShowcasePage.ToggleUnstyledKey,
            LaneEShowcasePage.ToggleHoverKey,
            LaneEShowcasePage.ToggleFocusKey,
            LaneEShowcasePage.ToggleReducedTranspCpuKey,
            LaneEShowcasePage.ToggleStripDebugKey,
        ];

        // Warm JIT & FrameArena only on 2 boundary states (mask 0 on Default and mask 0x3FF on Glass),
        // leaving 380+ distinct unseen state combinations (exceeding the old 256 cache cap) for the 0 B GC measurement.
        _ = page.SyncShellAppearance(ColorScheme.Light, SystemColorScheme.Light);
        RenderOnce();
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.SystemGlassKey));
        _ = page.SyncShellAppearance(ColorScheme.Dark, SystemColorScheme.Dark);
        for (int bit = 0; bit < allTenToggles.Length; bit++)
        {
            host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: allTenToggles[bit]));
        }

        RenderOnce();
        for (int bit = 0; bit < allTenToggles.Length; bit++)
        {
            host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: allTenToggles[bit]));
        }

        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.SystemDefaultKey));
        RenderOnce();

        // Cycle through 384 distinct combinations (382+ previously unseen, well above 300 and the old 256 cap),
        // exercising all 10 toggles, all 3 design systems, and both Light & Dark schemes with 0 B GC!
        int currentMask = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int sysIdx = 0; sysIdx < systemKeys.Length; sysIdx++)
        {
            host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: systemKeys[sysIdx]));
            for (int schemeIdx = 0; schemeIdx < 2; schemeIdx++)
            {
                ColorScheme req = schemeIdx == 0 ? ColorScheme.Light : ColorScheme.Dark;
                SystemColorScheme eff = schemeIdx == 0 ? SystemColorScheme.Light : SystemColorScheme.Dark;
                _ = page.SyncShellAppearance(req, eff);

                // 64 distinct toggle combinations per (system, scheme) => 3 * 2 * 64 = 384 combinations;
                // strides across the full 10-bit toggle space so all 10 flags toggle repeatedly.
                for (int step = 1; step <= 64; step++)
                {
                    int targetMask = ((step * 17) + (sysIdx * 7) + (schemeIdx * 3)) & 0x3FF;
                    if (targetMask == 0 || targetMask == 0x3FF)
                    {
                        targetMask ^= 0x055;
                    }

                    int diff = currentMask ^ targetMask;
                    for (int bit = 0; bit < allTenToggles.Length; bit++)
                    {
                        if ((diff & (1 << bit)) != 0)
                        {
                            host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: allTenToggles[bit]));
                        }
                    }

                    currentMask = targetMask;
                    RenderOnce();
                }
            }
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }

    [Fact]
    public void M29_Round3_LaneEShowcasePage_ZeroGcInspectorMatchesEffectiveStyleInspectorOnSafetyAndUnstyled()
    {
        static string[] ReadCachedLines(LaneEShowcasePage page)
        {
            var lines = new string[page.CachedLineCount];
            for (int i = 0; i < lines.Length; i++)
            {
                lines[i] = Encoding.UTF8.GetString(page.GetCachedInspectorLineUtf8(i));
            }

            return lines;
        }

        static DiagnosticsEffectiveStyleInspection InspectReference(
            ImmutableStyleProvider provider,
            bool useEditorScope,
            bool usePrimaryVariant,
            bool useLocalPx5,
            bool useUnstyled,
            bool simulateHover,
            bool simulateReducedTranspCpu)
        {
            StyleScopeChain scopes = useEditorScope
                ? StyleScopeChain.Empty.Push(Acme.Controls.M16FakeStyleProviders.EditorScope)
                : StyleScopeChain.Empty;
            StyleVariantId variant = usePrimaryVariant
                ? Acme.Controls.M16FakeStyleProviders.PrimaryVariant
                : StyleVariantId.None;
            StyleConditionFlags conds = simulateHover ? StyleConditionFlags.Hover : StyleConditionFlags.None;
            StyleOverride local = useLocalPx5 ? StyleOverride.Empty.WithPaddingX(20f) : StyleOverride.None;

            return EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
            {
                Provider = provider,
                Target = Acme.Controls.M16FakeStyleProviders.ButtonTarget,
                Scopes = scopes,
                Variant = variant,
                IsUnstyled = useUnstyled,
                ActiveConditions = conds,
                Breakpoint = StyleBreakpointBucket.None,
                LocalClassOverride = local,
                LiveContext = new EffectiveStyleLiveContext
                {
                    Palette = provider.DarkPaletteOverride ?? ThemePalettes.Dark,
                    RequestedColorScheme = ColorScheme.System,
                    EffectiveColorScheme = SystemColorScheme.Dark,
                    ActiveCapabilities = simulateReducedTranspCpu ? RenderCapabilities.None : RenderCapabilities.StandardGpu,
                    ActiveBackend = simulateReducedTranspCpu ? RaviaRendererBackendKind.BuiltInCpu : RaviaRendererBackendKind.HardwareGpu,
                    AccessibilityPreferences = simulateReducedTranspCpu
                        ? new AccessibilityPreferences(prefersReducedTransparency: true)
                        : AccessibilityPreferences.Default,
                    FocusRingMode = FocusRingMode.KeyboardOnly,
                    IsInteractive = true,
                },
            });
        }

        // (a) Glass + CPU/RedTransp (no primary, no hover):
        //     Safety substitutes opaque Surface background (#181C26FF), demotes backdrop-glass & inner-shadow to SkippedByCapability!
        {
            var host = new ComponentHost();
            var page = new LaneEShowcasePage();
            ComponentId rootId = host.MountRoot(page);
            host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.ToggleReducedTranspCpuKey));

            DiagnosticsEffectiveStyleInspection expected = InspectReference(
                page.ActiveInspectorProvider,
                useEditorScope: false,
                usePrimaryVariant: false,
                useLocalPx5: false,
                useUnstyled: false,
                simulateHover: false,
                simulateReducedTranspCpu: true);

            Assert.True(expected.TryGetProperty("background", out DiagnosticsStylePropertyEntry? expBg));
            Assert.Equal(StyleOrigin.Safety, expBg!.Winner!.Origin);
            Assert.Contains("#181C26FF", expBg.EffectiveValue, StringComparison.Ordinal);
            Assert.Equal(StyleDeclarationStatus.Overridden, expBg.Discarded[0].Status);

            Assert.True(expected.TryGetProperty("backdrop-glass", out DiagnosticsStylePropertyEntry? expGlass));
            Assert.Null(expGlass!.Winner);
            Assert.Equal("none (degraded fallback)", expGlass.EffectiveValue);
            Assert.Equal(StyleDeclarationStatus.SkippedByCapability, expGlass.Discarded[0].Status);

            Assert.True(expected.TryGetProperty("inner-shadow", out DiagnosticsStylePropertyEntry? expInner));
            Assert.Null(expInner!.Winner);
            Assert.Equal("none (skipped by capability)", expInner.EffectiveValue);
            Assert.Equal(StyleDeclarationStatus.SkippedByCapability, expInner.Discarded[0].Status);

            string[] actual = ReadCachedLines(page);
            Assert.Contains(actual, static l => l.Contains("background: #181C26FF", StringComparison.Ordinal) && l.Contains("<- Safety/Base", StringComparison.Ordinal));
            Assert.Contains(actual, static l => l.Contains("discarded: [Overridden] GlobalBase/Base = #181C2642", StringComparison.Ordinal));
            Assert.Contains(actual, static l => l.Contains("backdrop-glass: none (degraded fallback)", StringComparison.Ordinal) && l.Contains("(no active winner)", StringComparison.Ordinal));
            Assert.Contains(actual, static l => l.Contains("discarded: [SkippedByCapability] GlobalBase/Base = liquid-glass", StringComparison.Ordinal));
            Assert.Contains(actual, static l => l.Contains("inner-shadow: none (skipped by capability)", StringComparison.Ordinal) && l.Contains("(no active winner)", StringComparison.Ordinal));
            Assert.Contains(actual, static l => l.Contains("discarded: [SkippedByCapability] GlobalBase/Base = inner-shadow", StringComparison.Ordinal));
            Assert.Contains(actual, static l => l.StartsWith("Safety: [ReducedTransparencyFallback]", StringComparison.Ordinal));
        }

        // (b) Glass + Unstyled="true" + local px-5:
        //     Records StrippedByUnstyled history for skipped target layers while local px-5 wins padding-left!
        {
            var host = new ComponentHost();
            var page = new LaneEShowcasePage();
            ComponentId rootId = host.MountRoot(page);
            host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.ToggleUnstyledKey));
            host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.TogglePx5Key));

            DiagnosticsEffectiveStyleInspection expected = InspectReference(
                page.ActiveInspectorProvider,
                useEditorScope: false,
                usePrimaryVariant: false,
                useLocalPx5: true,
                useUnstyled: true,
                simulateHover: false,
                simulateReducedTranspCpu: false);

            Assert.True(expected.TryGetProperty("padding-left", out DiagnosticsStylePropertyEntry? expPadLeft));
            Assert.Equal("20px", expPadLeft!.EffectiveValue);
            Assert.Equal(StyleOrigin.LocalClass, expPadLeft.Winner!.Origin);
            Assert.Equal(StyleDeclarationStatus.StrippedByUnstyled, expPadLeft.Discarded[0].Status);

            Assert.True(expected.TryGetProperty("padding-top", out DiagnosticsStylePropertyEntry? expPadTop));
            Assert.Null(expPadTop!.Winner);
            Assert.Equal("(stripped by Unstyled)", expPadTop.EffectiveValue);
            Assert.Equal(StyleDeclarationStatus.StrippedByUnstyled, expPadTop.Discarded[0].Status);

            string[] actual = ReadCachedLines(page);
            Assert.Contains(actual, static l => l.Contains("padding-left: 20px", StringComparison.Ordinal) && l.Contains("<- LocalClass/Base", StringComparison.Ordinal));
            Assert.Contains(actual, static l => l.Contains("discarded: [StrippedByUnstyled] GlobalBase/Base = 16px", StringComparison.Ordinal));
            Assert.Contains(actual, static l => l.Contains("padding-top: (stripped by Unstyled)", StringComparison.Ordinal) && l.Contains("(no active winner)", StringComparison.Ordinal));
            Assert.Contains(actual, static l => l.Contains("discarded: [StrippedByUnstyled] GlobalBase/Base = 8px", StringComparison.Ordinal));
            Assert.Contains(actual, static l => l.Contains("background: (stripped by Unstyled)", StringComparison.Ordinal));
            Assert.Contains(actual, static l => l.Contains("backdrop-glass: (stripped by Unstyled)", StringComparison.Ordinal));
        }

        // (c) Glass + primary + hover: + @scope editor:
        //     Scope beats GlobalBase on padding; Hover (95% canonical --color-brand #60A5FAF2) beats Variant (#38BDF8FF) and GlobalBase (+1 more)!
        {
            var host = new ComponentHost();
            var page = new LaneEShowcasePage();
            ComponentId rootId = host.MountRoot(page);
            host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.TogglePrimaryVariantKey));
            host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.ToggleHoverKey));
            host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.ToggleEditorScopeKey));

            DiagnosticsEffectiveStyleInspection expected = InspectReference(
                page.ActiveInspectorProvider,
                useEditorScope: true,
                usePrimaryVariant: true,
                useLocalPx5: false,
                useUnstyled: false,
                simulateHover: true,
                simulateReducedTranspCpu: false);

            Assert.True(expected.TryGetProperty("padding-left", out DiagnosticsStylePropertyEntry? expPadLeft));
            Assert.Equal("8px", expPadLeft!.EffectiveValue);
            Assert.Equal(StyleOrigin.Scope, expPadLeft.Winner!.Origin);
            Assert.Equal(StyleDeclarationStatus.Overridden, expPadLeft.Discarded[0].Status);

            Assert.True(expected.TryGetProperty("background", out DiagnosticsStylePropertyEntry? expBg));
            Assert.Equal(StyleOrigin.GlobalBase, expBg!.Winner!.Origin);
            Assert.Equal(StyleConditionBucket.Hover, expBg.Winner.State);
            Assert.Contains("#60A5FAF2", expBg.EffectiveValue, StringComparison.Ordinal);
            Assert.Equal(2, expBg.Discarded.Length);
            Assert.Equal(StyleOrigin.Variant, expBg.Discarded[0].Origin);
            Assert.Equal(StyleDeclarationStatus.Overridden, expBg.Discarded[0].Status);

            string[] actual = ReadCachedLines(page);
            Assert.Contains(actual, static l => l.Contains("padding-left: 8px", StringComparison.Ordinal) && l.Contains("<- Scope/Base", StringComparison.Ordinal));
            Assert.Contains(actual, static l => l.Contains("discarded: [Overridden] GlobalBase/Base = 16px", StringComparison.Ordinal));
            Assert.Contains(actual, static l => l.Contains("background: #60A5FAF2", StringComparison.Ordinal) && l.Contains("<- GlobalBase/Hover", StringComparison.Ordinal));
            Assert.Contains(actual, static l => l.Contains("discarded: [Overridden] Variant/Base = #38BDF8FF", StringComparison.Ordinal) && l.Contains("(+1 more)", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void M30_Round3_LaneEShowcasePage_StrippedDebugModeEmitsReleaseNoticeAndZeroSourcePaths()
    {
        static string[] ReadCachedLines(LaneEShowcasePage page)
        {
            var lines = new string[page.CachedLineCount];
            for (int i = 0; i < lines.Length; i++)
            {
                lines[i] = Encoding.UTF8.GetString(page.GetCachedInspectorLineUtf8(i));
            }

            return lines;
        }

        var host = new ComponentHost();
        var page = new LaneEShowcasePage();
        ComponentId rootId = host.MountRoot(page);

        // If debug metadata is present initially (Debug / RAVIA_DIAGNOSTICS build), verify debug path first,
        // then toggle StripDebug to exercise the stripped-metadata path.
        if (!page.StripDebugMetadata)
        {
            Assert.True(page.EffectiveHasDebugMetadata);
            string[] debugLines = ReadCachedLines(page);
            Assert.Contains(debugLines, static l => l.Contains("DebugMeta: yes", StringComparison.Ordinal));
            Assert.Contains(debugLines, static l => l.Contains("Styles/Glass.ravia.css", StringComparison.Ordinal));
            Assert.DoesNotContain(debugLines, static l => l.Contains("Debug metadata stripped", StringComparison.Ordinal));

            host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.ToggleStripDebugKey));
        }

        // Stripped-metadata mode: emits accurate stripped notice (does NOT falsely claim discarded history is omitted)
        // and ZERO .ravia.css source paths!
        Assert.True(page.StripDebugMetadata);
        Assert.False(page.EffectiveHasDebugMetadata);
        string[] strippedLines = ReadCachedLines(page);
        Assert.Contains(strippedLines, static l => l.Contains("DebugMeta: no (stripped)", StringComparison.Ordinal));
        Assert.Contains(strippedLines, static l => l.Contains("Debug metadata stripped — source file locations omitted (layers & values shown)", StringComparison.Ordinal));
        Assert.DoesNotContain(strippedLines, static l => l.Contains("showing winning layers & values only", StringComparison.Ordinal));
        Assert.DoesNotContain(strippedLines, static l => l.Contains(".ravia.css", StringComparison.OrdinalIgnoreCase));

        // Verify compile-time #if DEBUG || RAVIA_DIAGNOSTICS gating in both showcase files and that Release
        // wraps the interactive StripDebug chip with a non-interactive status pill (InteractionFlags.None).
        string repoRoot = FindRepoRoot();
        string pageCs = File.ReadAllText(Path.Combine(repoRoot, "samples", "Ravia.Samples.M16", "LaneE", "LaneEShowcasePage.cs"));
        string providersCs = File.ReadAllText(Path.Combine(repoRoot, "samples", "Ravia.Samples.M16", "LaneE", "LaneEShowcasePage.Providers.cs"));
        Assert.Contains("#if DEBUG || RAVIA_DIAGNOSTICS", pageCs, StringComparison.Ordinal);
        Assert.Contains("#if DEBUG || RAVIA_DIAGNOSTICS", providersCs, StringComparison.Ordinal);
        Assert.Matches(
            @"#if DEBUG \|\| RAVIA_DIAGNOSTICS\s+RenderChip\(ref b, ""StripDebug""u8, _stripDebugMetadata, ToggleStripDebugKey, 259u\);\s+#else\s+RenderStatusPill\(ref b, ""Release \(No DebugMeta\)""u8, ToggleStripDebugKey, 259u\);\s+#endif",
            pageCs);
        Assert.Contains("interaction: InteractionFlags.None", pageCs, StringComparison.Ordinal);
    }

    [Fact]
    public void L12_Round3_LaneEShowcasePage_GlassHoverPatchMatchesDebugMetadataSelector()
    {
        var page = new LaneEShowcasePage();
        Assert.Equal(1, page.SelectedSystemIndex); // Glass
        ImmutableStyleProvider glassProvider = page.ActiveInspectorProvider;

        var kHover = new StyleRuleLookupKey(
            Acme.Controls.M16FakeStyleProviders.ButtonTarget,
            State: StyleConditionBucket.Hover);
        StyleOverride hoverPatch = StyleOverride.None;
        StyleImpact impact = StyleImpact.None;
        Assert.True(glassProvider.TryApplyRule(in kHover, ref hoverPatch, ref impact));

        // Canonical custom @theme color slots: slot 24 (--color-brand @ 95%) & slot 26 (--color-on-brand).
        Assert.True((hoverPatch.Mask & StyleOverrideMask.Background) != 0);
        Assert.Equal(ColorToken.FromThemeSlotOpacity(24, 95), hoverPatch.Values.Background);
        Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.AccentHover), hoverPatch.Values.Background);
        Assert.True((hoverPatch.Mask & StyleOverrideMask.TextColor) != 0);
        Assert.Equal(ColorToken.FromThemeSlot(26), hoverPatch.Values.TextColor);

        Assert.True(glassProvider.LightPaletteOverride.HasValue);
        Assert.True(glassProvider.DarkPaletteOverride.HasValue);
        ThemePalette lightPalette = glassProvider.LightPaletteOverride!.Value;
        ThemePalette darkPalette = glassProvider.DarkPaletteOverride!.Value;

        // Verify exact canonical RGBA hex in Light (#2563EB @ 95% + #FFFFFF) and Dark (#60A5FA @ 95% + #09090B).
        ThemeColorRgba lightBg = lightPalette.Resolve(hoverPatch.Values.Background);
        ThemeColorRgba lightFg = lightPalette.Resolve(hoverPatch.Values.TextColor);
        Assert.Equal(0x2563EBF2u, lightBg.ToHexRgba());
        Assert.Equal(0xFFFFFFFFu, lightFg.ToHexRgba());

        ThemeColorRgba darkBg = darkPalette.Resolve(hoverPatch.Values.Background);
        ThemeColorRgba darkFg = darkPalette.Resolve(hoverPatch.Values.TextColor);
        Assert.Equal(0x60A5FAF2u, darkBg.ToHexRgba());
        Assert.Equal(0x09090BFFu, darkFg.ToHexRgba());

        // Composited WCAG AA contrast ratio >= 4.5 in BOTH Light (over AppBackground & pure white) and Dark (over AppBackground & black)!
        ThemeColorRgba lightCompositedOverWhite = AlphaCompositeOver(lightBg, ThemeColorRgba.FromHexRgba(0xFFFFFFFFu));
        ThemeColorRgba lightCompositedOverAppBg = AlphaCompositeOver(lightBg, lightPalette.GetColor(ThemeColorId.AppBackground));
        Assert.True(ComputeWcagContrastRatio(lightFg, lightCompositedOverWhite) >= 4.5);
        Assert.True(ComputeWcagContrastRatio(lightFg, lightCompositedOverAppBg) >= 4.5);

        ThemeColorRgba darkCompositedOverBlack = AlphaCompositeOver(darkBg, ThemeColorRgba.FromHexRgba(0x000000FFu));
        ThemeColorRgba darkCompositedOverAppBg = AlphaCompositeOver(darkBg, darkPalette.GetColor(ThemeColorId.AppBackground));
        Assert.True(ComputeWcagContrastRatio(darkFg, darkCompositedOverBlack) >= 4.5);
        Assert.True(ComputeWcagContrastRatio(darkFg, darkCompositedOverAppBg) >= 4.5);

        // Also verify the rendered preview button (stableKey: 300u) in hover mode resolves to those exact canonical hexes!
        var host = new ComponentHost();
        ComponentId rootId = host.MountRoot(page);
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.ToggleHoverKey));
        using var arena = new FrameArena();
        InteractionSnapshot snap = default;

        static ElementNode RenderAndFindPreviewButton(ComponentHost h, ComponentId root, FrameArena a, in InteractionSnapshot s)
        {
            h.MarkComponentDirty(root);
            h.BeginRenderFrame();
            FrameBuilder fb = a.BeginFrame(904f, 470f, 1f, in s, h);
            h.RenderRoot(ref fb, root);
            h.PruneUnvisitedChildren();
            ReadOnlySpan<ElementNode> nodes = a.ActiveNodes;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].StableKey == 300u)
                {
                    return nodes[i];
                }
            }

            throw new InvalidOperationException("Preview button node (stableKey: 300u) was not found.");
        }

        page.SyncShellAppearance(ColorScheme.Light, SystemColorScheme.Light);
        ElementNode lightPreviewBtn = RenderAndFindPreviewButton(host, rootId, arena, in snap);
        Assert.Equal(0x2563EBF2u, lightPalette.Resolve(lightPreviewBtn.Style.Background).ToHexRgba());
        Assert.Equal(0xFFFFFFFFu, lightPalette.Resolve(lightPreviewBtn.Style.TextColor).ToHexRgba());

        page.SyncShellAppearance(ColorScheme.Dark, SystemColorScheme.Dark);
        ElementNode darkPreviewBtn = RenderAndFindPreviewButton(host, rootId, arena, in snap);
        Assert.Equal(0x60A5FAF2u, darkPalette.Resolve(darkPreviewBtn.Style.Background).ToHexRgba());
        Assert.Equal(0x09090BFFu, darkPalette.Resolve(darkPreviewBtn.Style.TextColor).ToHexRgba());

        if (glassProvider.HasDebugMetadata)
        {
            Assert.True(glassProvider.TryGetDebugMetadata(in kHover, out StyleRuleDebugInfo dbg));
            Assert.Contains("hover:bg-brand/95", dbg.SelectorText, StringComparison.Ordinal);
            Assert.Contains("hover:text-on-brand", dbg.SelectorText, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void M43_Round4_LaneEShowcasePage_PreviewButtonAppliesExactSafetyDegradationInCpuRedTranspMode()
    {
        var host = new ComponentHost();
        var page = new LaneEShowcasePage();
        Assert.Equal(1, page.SelectedSystemIndex); // Glass
        ComponentId rootId = host.MountRoot(page);
        using var arena = new FrameArena();
        InteractionSnapshot snap = default;

        static (uint NodeIndex, ElementNode Node) RenderAndLocatePreviewButton(
            ComponentHost h,
            ComponentId root,
            FrameArena a,
            in InteractionSnapshot s)
        {
            h.MarkComponentDirty(root);
            h.BeginRenderFrame();
            FrameBuilder fb = a.BeginFrame(904f, 470f, 1f, in s, h);
            h.RenderRoot(ref fb, root);
            h.PruneUnvisitedChildren();

            ReadOnlySpan<ElementNode> nodes = a.ActiveNodes;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].StableKey == 300u)
                {
                    return ((uint)i, nodes[i]);
                }
            }

            throw new InvalidOperationException("Preview button node (stableKey: 300u) was not found.");
        }

        // 1. GPU mode: preview button has translucent Surface/26 background, BackdropGlass FX, InnerShadow, and backdrop blur.
        (uint gpuNodeIdx, ElementNode gpuNode) = RenderAndLocatePreviewButton(host, rootId, arena, in snap);
        ThemePalette darkPalette = page.ActiveInspectorProvider.DarkPaletteOverride ?? ThemePalettes.Dark;
        Assert.Equal(ColorToken.FromThemeOpacity(ThemeColorId.Surface, 26), gpuNode.Style.Background);
        Assert.False(FxFallbackPolicy.IsOpaque(gpuNode.Style.Background, in darkPalette));
        Assert.True(HasNodeBackdropGlass(arena, gpuNodeIdx));
        Assert.Equal(1, arena.GetNodeInnerShadows(gpuNodeIdx).Length);
        Assert.True(arena.TryGetNodeEffect(gpuNodeIdx, out NodeEffectExt gpuFx));
        Assert.True(gpuFx.BackdropBlurPx > 0f);

        // 2. Toggle CPU/RedTransp mode: preview button MUST render opaque Safety/Base Surface fill and clear
        //    BackdropGlass, InnerShadow, and backdrop blur (matching inspector readout verbatim)!
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.ToggleReducedTranspCpuKey));
        (uint cpuNodeIdx, ElementNode cpuNode) = RenderAndLocatePreviewButton(host, rootId, arena, in snap);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Surface), cpuNode.Style.Background);
        Assert.True(FxFallbackPolicy.IsOpaque(cpuNode.Style.Background, in darkPalette));
        Assert.False(HasNodeBackdropGlass(arena, cpuNodeIdx));
        Assert.True(arena.GetNodeInnerShadows(cpuNodeIdx).IsEmpty);
        bool hasCpuFx = arena.TryGetNodeEffect(cpuNodeIdx, out NodeEffectExt cpuFx);
        Assert.True(!hasCpuFx || (cpuFx.BackdropBlurPx == 0f && (cpuFx.Flags & NodeEffectFlags.BackdropActive) == 0));

        // 3. Steady-state render in CPU/RedTransp mode allocates 0 B GC!
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            host.MarkComponentDirty(rootId);
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
        }, warmupIterations: 3, measuredIterations: 10, label: "LaneEShowcasePage CPU/RedTransp preview safety degradation");
    }

    [Fact]
    public void M47_Round5_LaneEShowcasePage_GlassHoverCpuRedTranspPreservesWcagAaAndZeroGc()
    {
        var host = new ComponentHost();
        var page = new LaneEShowcasePage();
        Assert.Equal(1, page.SelectedSystemIndex); // Glass
        ComponentId rootId = host.MountRoot(page);
        using var arena = new FrameArena();
        InteractionSnapshot snap = default;

        // Enable hover: + CPU/RedTransp on Glass.
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.ToggleHoverKey));
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.ToggleReducedTranspCpuKey));

        static (ElementNode ButtonNode, ElementNode TextNode) RenderAndLocatePreviewNodes(
            ComponentHost h,
            ComponentId root,
            FrameArena a,
            in InteractionSnapshot s)
        {
            h.MarkComponentDirty(root);
            h.BeginRenderFrame();
            FrameBuilder fb = a.BeginFrame(904f, 470f, 1f, in s, h);
            h.RenderRoot(ref fb, root);
            h.PruneUnvisitedChildren();

            ReadOnlySpan<ElementNode> nodes = a.ActiveNodes;
            int btnIdx = -1;
            int txtIdx = -1;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].StableKey == 300u) btnIdx = i;
                else if (nodes[i].StableKey == 301u) txtIdx = i;
            }

            Assert.True(btnIdx >= 0, "Preview button node (300u) was not found.");
            Assert.True(txtIdx >= 0, "Preview button text node (301u) was not found.");
            return (nodes[btnIdx], nodes[txtIdx]);
        }

        static string[] ReadCachedLines(LaneEShowcasePage p)
        {
            var lines = new string[p.CachedLineCount];
            for (int i = 0; i < lines.Length; i++)
            {
                lines[i] = Encoding.UTF8.GetString(p.GetCachedInspectorLineUtf8(i));
            }

            return lines;
        }

        ImmutableStyleProvider glassProvider = page.ActiveInspectorProvider;
        ThemePalette lightPalette = glassProvider.LightPaletteOverride ?? ThemePalettes.Light;
        ThemePalette darkPalette = glassProvider.DarkPaletteOverride ?? ThemePalettes.Dark;

        // 1. Light scheme: opaque --color-brand (#2563EBFF) + --color-on-brand (#FFFFFFFF) -> WCAG AA >= 4.5 (5.17:1)!
        page.SyncShellAppearance(ColorScheme.Light, SystemColorScheme.Light);
        (ElementNode lightBtn, ElementNode lightTxt) = RenderAndLocatePreviewNodes(host, rootId, arena, in snap);
        ThemeColorRgba lightBg = lightPalette.Resolve(lightBtn.Style.Background);
        ThemeColorRgba lightFg = lightPalette.Resolve(lightTxt.Style.TextColor);
        uint lightBgHex = lightBg.ToHexRgba();
        Assert.Equal(255u, lightBgHex & 0xFFu);
        Assert.Equal(0x2563EBFFu, lightBgHex);
        Assert.Equal(0xFFFFFFFFu, lightFg.ToHexRgba());
        Assert.True(
            ComputeWcagContrastRatio(lightFg, lightBg) >= 4.5,
            $"Light Glass+hover+CPU/RedTransp contrast {ComputeWcagContrastRatio(lightFg, lightBg):F2} fell below WCAG AA 4.5.");
        string[] lightLines = ReadCachedLines(page);
        Assert.Contains(lightLines, static l => l.Contains("background: #2563EBFF", StringComparison.Ordinal) && l.Contains("<- Safety/Base", StringComparison.Ordinal));
        Assert.Contains(lightLines, static l => l.Contains("Degraded backdrop to opaque #2563EBFF", StringComparison.Ordinal));

        // 2. Dark scheme: opaque --color-brand (#60A5FAFF) + --color-on-brand (#09090BFF) -> WCAG AA >= 4.5 (~7.83:1)!
        page.SyncShellAppearance(ColorScheme.Dark, SystemColorScheme.Dark);
        (ElementNode darkBtn, ElementNode darkTxt) = RenderAndLocatePreviewNodes(host, rootId, arena, in snap);
        ThemeColorRgba darkBg = darkPalette.Resolve(darkBtn.Style.Background);
        ThemeColorRgba darkFg = darkPalette.Resolve(darkTxt.Style.TextColor);
        uint darkBgHex = darkBg.ToHexRgba();
        Assert.Equal(255u, darkBgHex & 0xFFu);
        Assert.Equal(0x60A5FAFFu, darkBgHex);
        Assert.Equal(0x09090BFFu, darkFg.ToHexRgba());
        Assert.True(
            ComputeWcagContrastRatio(darkFg, darkBg) >= 4.5,
            $"Dark Glass+hover+CPU/RedTransp contrast {ComputeWcagContrastRatio(darkFg, darkBg):F2} fell below WCAG AA 4.5.");
        string[] darkLines = ReadCachedLines(page);
        Assert.Contains(darkLines, static l => l.Contains("background: #60A5FAFF", StringComparison.Ordinal) && l.Contains("<- Safety/Base", StringComparison.Ordinal));
        Assert.Contains(darkLines, static l => l.Contains("Degraded backdrop to opaque #60A5FAFF", StringComparison.Ordinal));

        // 3. Steady-state 0 B GC across Light & Dark renders in Glass + hover: + CPU/RedTransp!
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            page.SyncShellAppearance(ColorScheme.Light, SystemColorScheme.Light);
            host.MarkComponentDirty(rootId);
            host.BeginRenderFrame();
            FrameBuilder fbLight = arena.BeginFrame(904f, 470f, 1f, in snap, host);
            host.RenderRoot(ref fbLight, rootId);
            host.PruneUnvisitedChildren();

            page.SyncShellAppearance(ColorScheme.Dark, SystemColorScheme.Dark);
            host.MarkComponentDirty(rootId);
            host.BeginRenderFrame();
            FrameBuilder fbDark = arena.BeginFrame(904f, 470f, 1f, in snap, host);
            host.RenderRoot(ref fbDark, rootId);
            host.PruneUnvisitedChildren();
        }, warmupIterations: 3, measuredIterations: 10, label: "LaneEShowcasePage Glass+hover+CPU/RedTransp Light+Dark");

        // 4. M57: EffectiveStyleInspector agrees with LaneEShowcasePage on opaque --color-brand Safety fallback in both Light & Dark!
        DiagnosticsEffectiveStyleInspection lightInsp = EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
        {
            Provider = glassProvider,
            Target = Acme.Controls.M16FakeStyleProviders.ButtonTarget,
            Scopes = StyleScopeChain.Empty,
            Variant = StyleVariantId.None,
            IsUnstyled = false,
            ActiveConditions = StyleConditionFlags.Hover,
            Breakpoint = StyleBreakpointBucket.None,
            LocalClassOverride = StyleOverride.None,
            LiveContext = new EffectiveStyleLiveContext
            {
                Palette = lightPalette,
                RequestedColorScheme = ColorScheme.Light,
                EffectiveColorScheme = SystemColorScheme.Light,
                ActiveCapabilities = RenderCapabilities.None,
                ActiveBackend = RaviaRendererBackendKind.BuiltInCpu,
                AccessibilityPreferences = new AccessibilityPreferences(prefersReducedTransparency: true),
                FocusRingMode = FocusRingMode.KeyboardOnly,
                IsInteractive = true,
            },
        });
        Assert.True(lightInsp.TryGetProperty("background", out DiagnosticsStylePropertyEntry? lightBgProp));
        Assert.Equal(StyleOrigin.Safety, lightBgProp!.Winner!.Origin);
        Assert.Contains("#2563EBFF", lightBgProp.EffectiveValue, StringComparison.Ordinal);

        DiagnosticsEffectiveStyleInspection darkInsp = EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
        {
            Provider = glassProvider,
            Target = Acme.Controls.M16FakeStyleProviders.ButtonTarget,
            Scopes = StyleScopeChain.Empty,
            Variant = StyleVariantId.None,
            IsUnstyled = false,
            ActiveConditions = StyleConditionFlags.Hover,
            Breakpoint = StyleBreakpointBucket.None,
            LocalClassOverride = StyleOverride.None,
            LiveContext = new EffectiveStyleLiveContext
            {
                Palette = darkPalette,
                RequestedColorScheme = ColorScheme.Dark,
                EffectiveColorScheme = SystemColorScheme.Dark,
                ActiveCapabilities = RenderCapabilities.None,
                ActiveBackend = RaviaRendererBackendKind.BuiltInCpu,
                AccessibilityPreferences = new AccessibilityPreferences(prefersReducedTransparency: true),
                FocusRingMode = FocusRingMode.KeyboardOnly,
                IsInteractive = true,
            },
        });
        Assert.True(darkInsp.TryGetProperty("background", out DiagnosticsStylePropertyEntry? darkBgProp));
        Assert.Equal(StyleOrigin.Safety, darkBgProp!.Winner!.Origin);
        Assert.Contains("#60A5FAFF", darkBgProp.EffectiveValue, StringComparison.Ordinal);
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    private static ThemeColorRgba AlphaCompositeOver(ThemeColorRgba fg, ThemeColorRgba bg)
    {
        float a = Math.Clamp(fg.A, 0f, 1f);
        float inv = 1f - a;
        return new ThemeColorRgba(
            (fg.R * a) + (bg.R * inv),
            (fg.G * a) + (bg.G * inv),
            (fg.B * a) + (bg.B * inv),
            1f);
    }

    private static double ComputeWcagContrastRatio(ThemeColorRgba foreground, ThemeColorRgba background)
    {
        ThemeColorRgba fgOpaque = AlphaCompositeOver(foreground, background);
        double l1 = ComputeRelativeLuminance(fgOpaque);
        double l2 = ComputeRelativeLuminance(background);
        double lighter = Math.Max(l1, l2);
        double darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double ComputeRelativeLuminance(ThemeColorRgba c)
    {
        static double Linearize(double channel) =>
            channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);

        return (0.2126 * Linearize(Math.Clamp(c.R, 0f, 1f))) +
               (0.7152 * Linearize(Math.Clamp(c.G, 0f, 1f))) +
               (0.0722 * Linearize(Math.Clamp(c.B, 0f, 1f)));
    }

    private static bool HasNodeBackdropGlass(FrameArena arena, uint nodeIndex)
    {
        ReadOnlySpan<GpuFxDescriptor> fxs = arena.GetNodeFxDescriptors(nodeIndex);
        for (int i = 0; i < fxs.Length; i++)
        {
            if (fxs[i].Kind is GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass)
            {
                return true;
            }
        }

        return false;
    }

    private static UiTreeNode? FindNodeByTextPrefix(IReadOnlyList<UiTreeNode> nodes, string prefix)
    {
        for (int i = 0; i < nodes.Count; i++)
        {
            UiTreeNode? hit = FindNodeByTextPrefix(nodes[i], prefix);
            if (hit is not null)
            {
                return hit;
            }
        }

        return null;
    }

    private static UiTreeNode? FindNodeByTextPrefix(UiTreeNode? node, string prefix)
    {
        if (node is null)
        {
            return null;
        }

        if (!string.IsNullOrEmpty(node.Text) && node.Text.StartsWith(prefix, StringComparison.Ordinal))
        {
            return node;
        }

        for (int i = 0; i < node.Children.Count; i++)
        {
            UiTreeNode? hit = FindNodeByTextPrefix(node.Children[i], prefix);
            if (hit is not null)
            {
                return hit;
            }
        }

        return null;
    }

    private static float ReadTokenFloat(Type container, string groupName, string memberName)
    {
        Type group = container.GetNestedType(groupName, BindingFlags.Public)!;
        FieldInfo? field = group.GetField(memberName, BindingFlags.Public | BindingFlags.Static);
        if (field is not null)
        {
            return (float)field.GetValue(null)!;
        }

        PropertyInfo prop = group.GetProperty(memberName, BindingFlags.Public | BindingFlags.Static)!;
        return (float)prop.GetValue(null)!;
    }

    private static float ReadNestedTokenFloat(Type styleTokensType, string systemName, string groupName, string memberName)
    {
        Type sysType = styleTokensType.GetNestedType(systemName, BindingFlags.Public)!;
        return ReadTokenFloat(sysType, groupName, memberName);
    }

    private static string FindRepoRoot()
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

        throw new DirectoryNotFoundException("Could not locate RaviaUi repository root.");
    }

    private sealed class CompiledStyleAssembly : IDisposable
    {
        private readonly AssemblyLoadContext _alc;

        public CompiledStyleAssembly(
            AssemblyLoadContext alc,
            Assembly assembly,
            IReadOnlyDictionary<string, string> generatedFiles,
            ImmutableArray<Diagnostic> generatorErrors)
        {
            _alc = alc;
            Assembly = assembly;
            GeneratedFiles = generatedFiles;
            GeneratorErrors = generatorErrors;
        }

        public Assembly Assembly { get; }
        public IReadOnlyDictionary<string, string> GeneratedFiles { get; }
        public ImmutableArray<Diagnostic> GeneratorErrors { get; }

        public void Dispose() => _alc.Unload();
    }

    private static CompiledStyleAssembly CompileInMemory(
        string rootNamespace,
        IReadOnlyList<(string FileName, string Source)> csharpSources,
        IReadOnlyList<(string Path, string Content)> additionalFiles,
        bool emitWeb)
    {
        string compilerDllPath = BuiltFixtures.Get("Ravia.Compiler").AssemblyPath;
        var compilerAlc = new AssemblyLoadContext("E9bCompilerLoader_" + Guid.NewGuid().ToString("N"), isCollectible: true);
        try
        {
            Assembly compilerAsm = compilerAlc.LoadFromAssemblyPath(compilerDllPath);
            IIncrementalGenerator stylesheetGen = (IIncrementalGenerator)Activator.CreateInstance(
                compilerAsm.GetType("Ravia.Compiler.Styling.RaviaStylesheetGenerator", throwOnError: true)!)!;
            IIncrementalGenerator razorGen = (IIncrementalGenerator)Activator.CreateInstance(
                compilerAsm.GetType("Ravia.Compiler.RaviaRazorGenerator", throwOnError: true)!)!;

            var parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
            var trees = new List<SyntaxTree>(Math.Max(2, csharpSources.Count + 1))
            {
                CSharpSyntaxTree.ParseText(
                    "global using System;\nglobal using System.Collections.Generic;\nglobal using System.Linq;\nglobal using System.Threading;\nglobal using System.Threading.Tasks;\nglobal using Ravia;\n",
                    parseOpts,
                    path: "/mem/GlobalUsings.g.cs"),
            };
            if (csharpSources.Count == 0)
            {
                trees.Add(CSharpSyntaxTree.ParseText($"namespace {rootNamespace};", parseOpts, path: "/mem/Empty.cs"));
            }
            else
            {
                for (int i = 0; i < csharpSources.Count; i++)
                {
                    trees.Add(CSharpSyntaxTree.ParseText(csharpSources[i].Source, parseOpts, path: "/mem/" + csharpSources[i].FileName));
                }
            }

            List<MetadataReference> refs = CollectMetadataReferences();
            CSharpCompilation compilation = CSharpCompilation.Create(
                assemblyName: rootNamespace,
                syntaxTrees: trees,
                references: refs,
                options: new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    allowUnsafe: true,
                    nullableContextOptions: NullableContextOptions.Enable));

            string projectDir = additionalFiles.Count > 0
                ? Path.GetDirectoryName(additionalFiles[0].Path) ?? "/mem"
                : "/mem";
            if (projectDir.EndsWith("/Styles", StringComparison.OrdinalIgnoreCase) ||
                projectDir.EndsWith("\\Styles", StringComparison.OrdinalIgnoreCase))
            {
                projectDir = Path.GetDirectoryName(projectDir) ?? "/mem";
            }

            ImmutableArray<AdditionalText> texts = additionalFiles
                .Select(static f => (AdditionalText)new InMemoryAdditionalText(f.Path, f.Content))
                .ToImmutableArray();

            GeneratorDriver driver = CSharpGeneratorDriver.Create(
                generators: [stylesheetGen.AsSourceGenerator(), razorGen.AsSourceGenerator()],
                additionalTexts: texts,
                parseOptions: parseOpts,
                optionsProvider: new E9bOptionsProvider(rootNamespace, projectDir, emitWeb));

            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation outputCompilation, out ImmutableArray<Diagnostic> genDiags);
            ImmutableArray<Diagnostic> errors = genDiags.Where(static d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray();

            var generatedFiles = new Dictionary<string, string>(StringComparer.Ordinal);
            GeneratorDriverRunResult runResult = driver.GetRunResult();
            foreach (GeneratorRunResult gr in runResult.Results)
            {
                foreach (GeneratedSourceResult gs in gr.GeneratedSources)
                {
                    generatedFiles[gs.HintName] = gs.SourceText.ToString();
                }
            }

            using var peStream = new MemoryStream();
            var emitResult = outputCompilation.Emit(peStream);
            Assert.True(
                emitResult.Success,
                "GENERATOR DIAGS:\n" + string.Join(Environment.NewLine, genDiags) +
                "\nEMIT DIAGS:\n" + string.Join(Environment.NewLine, emitResult.Diagnostics));

            peStream.Position = 0;
            var appAlc = new AssemblyLoadContext("E9bApp_" + Guid.NewGuid().ToString("N"), isCollectible: true);
            Assembly appAsm = appAlc.LoadFromStream(peStream);
            return new CompiledStyleAssembly(appAlc, appAsm, generatedFiles, errors);
        }
        finally
        {
            compilerAlc.Unload();
        }
    }

    private static List<MetadataReference> CollectMetadataReferences()
    {
        var refs = new List<MetadataReference>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
        {
            foreach (string path in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string fileName = Path.GetFileName(path);
                if (fileName.Equals("Ravia.M16.FixtureLib.dll", StringComparison.OrdinalIgnoreCase) ||
                    fileName.Equals("Ravia.Tests.dll", StringComparison.OrdinalIgnoreCase) ||
                    fileName.StartsWith("Ravia.Samples.", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (File.Exists(path) && seen.Add(path))
                {
                    refs.Add(MetadataReference.CreateFromFile(path));
                }
            }
        }

        Type[] anchorTypes =
        [
            typeof(ComponentHost),
            typeof(Chip),
            typeof(RaviaTestHost),
            typeof(Ravia.Diagnostics.EffectiveStyleInspector),
        ];
        for (int i = 0; i < anchorTypes.Length; i++)
        {
            string loc = anchorTypes[i].Assembly.Location;
            if (!string.IsNullOrEmpty(loc) && File.Exists(loc) && seen.Add(loc))
            {
                refs.Add(MetadataReference.CreateFromFile(loc));
            }
        }

        return refs;
    }

    private sealed class InMemoryAdditionalText(string path, string content) : AdditionalText
    {
        private readonly SourceText _text = SourceText.From(content);
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => _text;
    }

    private sealed class DictOptions(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);
    }

    private sealed class E9bOptionsProvider(string rootNamespace, string projectDir, bool emitWeb) : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _global = new DictOptions(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.RootNamespace"] = rootNamespace,
            ["build_property.ProjectDir"] = projectDir,
            ["build_property.RaviaEmitWeb"] = emitWeb ? "true" : "false",
        });

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _global;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _global;
    }
}
