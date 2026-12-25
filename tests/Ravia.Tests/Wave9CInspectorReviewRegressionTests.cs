using System.Text;
using Ravia.Controls;
using Ravia.Diagnostics;
using Ravia.Host;
using Ravia.Samples.M16.LaneE;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Regression tests for Wave 9C external code review &amp; follow-up findings on <c>Ravia.Diagnostics</c>:
/// R2 (live diagnostics override wins over hover/focus/responsive buckets),
/// R3 (live target inference for button text, button inside styled component, Switch, and AccordionItem header),
/// R4 (Disabled only inferred for non-primitive components),
/// R8 (unobserved live cascade inputs surfaced explicitly),
/// R9 (4-combination Glass/Blur capability fallback &amp; BackdropFallbackSolid parity),
/// R10 (requested provider palette resolution including fallback to app/window palette when provider has no override),
/// R11 &amp; R16 (shadow focus-ring replacement &amp; focus: suppression restricted to shadow-ring primitives; FilterChip keeps stylesheet shadow),
/// R14 (flex-col over grid-cols-3 reports resolved 1-column grid),
/// R15 (oversized RawClass token-boundary truncation surfaces dropped tokens),
/// R18 (built-in primitive list parity between compiler and diagnostics inspector),
/// R19 (LaneEShowcasePage reflects light and dark live appearance).
/// </summary>
[Collection("M4d1DiagnosticsNonParallel")]
public sealed class Wave9CInspectorReviewRegressionTests
{
    private static readonly StyleTargetId ButtonTarget = StyleTargetId.ForPrimitive("Button");
    private static readonly StyleTargetId BoxTarget = StyleTargetId.ForPrimitive("Box");
    private static readonly StyleTargetId ProbeCardTarget = StyleTargetId.ForQualified("Probe/Card");

    private sealed class InlineSyncDispatcher : IDiagnosticsHostDispatcher
    {
        public bool IsLiveClockHost => false;
        public bool IsUiThread => true;
        public bool CanResizeWindow => true;

        public bool TryPost(Action callback)
        {
            callback();
            return true;
        }
    }

    [Fact]
    public void R2_LiveDiagnosticsOverride_WinsOverMatchingHoverAndResponsiveRules()
    {
        StyleOverride baseBg = StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(0x111111FFu));
        StyleOverride hoverBg = StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(0x222222FFu));
        StyleOverride mdHoverBg = StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(0x333333FFu));
        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("R2Sys"),
            "R2Sys",
            rules:
            [
                new StyleRuleEntry(new StyleRuleLookupKey(ButtonTarget), in baseBg),
                new StyleRuleEntry(new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Hover), in hoverBg),
                new StyleRuleEntry(new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Hover, Breakpoint: StyleBreakpointBucket.Md), in mdHoverBg),
            ]);

        StyleOverride liveRed = StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(0xFF0000FFu));
        DiagnosticsEffectiveStyleInspection report = EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
        {
            Provider = provider,
            Target = ButtonTarget,
            ActiveConditions = StyleConditionFlags.Hover,
            Breakpoint = StyleBreakpointBucket.Md,
            LiveContext = new EffectiveStyleLiveContext
            {
                LiveDiagnosticsOverride = liveRed,
            },
        });

        Assert.True(report.TryGetProperty("background", out DiagnosticsStylePropertyEntry? bg));
        Assert.Equal("#FF0000", bg!.EffectiveValue);
        Assert.Equal("diagnostics.setStyleOverride", bg.Winner!.SelectorText);
        Assert.Equal(3, bg.Discarded.Length);
        Assert.Contains(bg.Discarded, static d => d.State == StyleConditionBucket.Hover && d.Breakpoint == StyleBreakpointBucket.Md && d.Status == StyleDeclarationStatus.Overridden);
    }

    [Fact]
    public async Task R3_LiveTargetInference_ButtonText_ButtonInsideStyledComponent_Switch_AndAccordionHeader()
    {
        StyleOverride btnRule = StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(0x111111FFu));
        StyleOverride cardRule = StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(0xABCDEFFFu));
        StyleOverride switchRule = StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(0x224466FFu));
        StyleOverride accRule = StyleOverride.Empty.WithBorderWidth(2f);

        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("R3Live"),
            "R3Live",
            rules:
            [
                new StyleRuleEntry(new StyleRuleLookupKey(ButtonTarget), in btnRule),
                new StyleRuleEntry(new StyleRuleLookupKey(ProbeCardTarget), in cardRule),
                new StyleRuleEntry(new StyleRuleLookupKey(RaviaControlStyleTargets.Switch), in switchRule),
                new StyleRuleEntry(new StyleRuleLookupKey(RaviaControlStyleTargets.AccordionItem), in accRule),
            ]);

        var scene = new LiveTargetInferenceScene();
        using RaviaTestHost<LiveTargetInferenceScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 500f, LogicalHeight = 460f });
        host.ComponentHost.AttachStyleProvider(provider);
        _ = host.PumpAndSettle();

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions(Port: 0, ApplicationTitle: "R3Test"));
        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);

        // 1. Inspecting inner <Text> inside a <Button> reports target "Button" (from owner node) and button's RawClass!
        DiagnosticsEffectiveStyleInspection? btnTextReport = await driver.InspectEffectiveStyleAsync(UiTarget.ByText("SaveLabel"));
        Assert.NotNull(btnTextReport);
        Assert.Equal("Button", btnTextReport!.TargetName);
        Assert.Equal(ButtonTarget.Value, btnTextReport.TargetId);
        Assert.True(btnTextReport.TryGetProperty("padding-left", out DiagnosticsStylePropertyEntry? btnPad));
        Assert.Equal("20px", btnPad!.EffectiveValue);
        Assert.True(btnTextReport.TryGetProperty("background", out DiagnosticsStylePropertyEntry? btnBg));
        Assert.Equal("#111111", btnBg!.EffectiveValue);

        // 2. Inspecting a <Button> rendered inside a component with its own StyleTarget ("Probe/Card")
        //    MUST report Button's id, name, and #111111 rule — NOT Probe/Card's #ABCDEF rule!
        DiagnosticsEffectiveStyleInspection? innerBtnReport = await driver.InspectEffectiveStyleAsync(UiTarget.ByKey("r3-card-btn"));
        Assert.NotNull(innerBtnReport);
        Assert.Equal("Button", innerBtnReport!.TargetName);
        Assert.Equal(ButtonTarget.Value, innerBtnReport.TargetId);
        Assert.True(innerBtnReport.TryGetProperty("background", out DiagnosticsStylePropertyEntry? innerBtnBg));
        Assert.Equal("#111111", innerBtnBg!.EffectiveValue);

        // 3. Inspecting <Switch> root resolves Ravia.Controls/Switch and surfaces Ravia.Controls/Switch rules!
        DiagnosticsEffectiveStyleInspection? switchReport = await driver.InspectEffectiveStyleAsync(UiTarget.ByKey("r3-switch"));
        Assert.NotNull(switchReport);
        Assert.Equal("Ravia.Controls/Switch", switchReport!.TargetName);
        Assert.Equal(RaviaControlStyleTargets.Switch.Value, switchReport.TargetId);
        Assert.True(switchReport.TryGetProperty("background", out DiagnosticsStylePropertyEntry? swBg));
        Assert.Equal("#224466", swBg!.EffectiveValue);

        // 4. Inspecting <AccordionItem> inner header (which carries RoleButton and is NOT the control's outer card root)
        //    returns no target (0 / null) and leaks neither Button rules nor root-only AccordionItem border-width: 2px,
        //    while surfacing OwnerStyleTargetName + StyledRootNodeIndex so callers can inspect the styled root directly!
        DiagnosticsEffectiveStyleInspection? accReport = await driver.InspectEffectiveStyleAsync(UiTarget.ByKey("r3-accordion"));
        Assert.NotNull(accReport);
        Assert.Equal(0UL, accReport!.TargetId);
        Assert.Null(accReport.TargetName);
        Assert.False(accReport.TryGetProperty("background", out _));
        Assert.False(accReport.TryGetProperty("border-width", out _));
        Assert.Equal(RaviaControlStyleTargets.AccordionItem.Value, accReport.OwnerStyleTargetId);
        Assert.Equal("Ravia.Controls/AccordionItem", accReport.OwnerStyleTargetName);
        Assert.True(accReport.StyledRootNodeIndex.HasValue);

        DiagnosticsEffectiveStyleInspection? accRootReport = await driver.InspectEffectiveStyleAsync(
            new UiTarget(UiTargetKind.Element, NodeIndex: accReport.StyledRootNodeIndex!.Value));
        Assert.NotNull(accRootReport);
        Assert.Equal(RaviaControlStyleTargets.AccordionItem.Value, accRootReport!.TargetId);
        Assert.Equal("Ravia.Controls/AccordionItem", accRootReport.TargetName);
        Assert.True(accRootReport.TryGetProperty("border-width", out DiagnosticsStylePropertyEntry? accBw));
        Assert.Equal("2px", accBw!.EffectiveValue);
    }

    [Fact]
    public async Task R3_LibraryControls_All16StyledRoots_AndTestIdNavigation_ResolveTargetAndRules()
    {
        (StyleTargetId Target, string Name, uint HexRgba, string HexCss)[] specs =
        [
            (RaviaControlStyleTargets.AccordionItem, "Ravia.Controls/AccordionItem", 0x102131FFu, "#102131"),
            (RaviaControlStyleTargets.AdaptiveScaffold, "Ravia.Controls/AdaptiveScaffold", 0x112232FFu, "#112232"),
            (RaviaControlStyleTargets.Chip, "Ravia.Controls/Chip", 0x122333FFu, "#122333"),
            (RaviaControlStyleTargets.DatePicker, "Ravia.Controls/DatePicker", 0x132434FFu, "#132434"),
            (RaviaControlStyleTargets.DateRangePicker, "Ravia.Controls/DateRangePicker", 0x142535FFu, "#142535"),
            (RaviaControlStyleTargets.DateTimePicker, "Ravia.Controls/DateTimePicker", 0x152636FFu, "#152636"),
            (RaviaControlStyleTargets.Expander, "Ravia.Controls/Expander", 0x162737FFu, "#162737"),
            (RaviaControlStyleTargets.Menu, "Ravia.Controls/Menu", 0x172838FFu, "#172838"),
            (RaviaControlStyleTargets.NavigationDrawer, "Ravia.Controls/NavigationDrawer", 0x182939FFu, "#182939"),
            (RaviaControlStyleTargets.RangeSlider, "Ravia.Controls/RangeSlider", 0x192A3AFFu, "#192A3A"),
            (RaviaControlStyleTargets.SearchBar, "Ravia.Controls/SearchBar", 0x1A2B3BFFu, "#1A2B3B"),
            (RaviaControlStyleTargets.Select, "Ravia.Controls/Select", 0x1B2C3CFFu, "#1B2C3C"),
            (RaviaControlStyleTargets.Slider, "Ravia.Controls/Slider", 0x1C2D3DFFu, "#1C2D3D"),
            (RaviaControlStyleTargets.SliverAppBar, "Ravia.Controls/SliverAppBar", 0x1D2E3EFFu, "#1D2E3E"),
            (RaviaControlStyleTargets.SliverHeader, "Ravia.Controls/SliverHeader", 0x1E2F3FFFu, "#1E2F3F"),
            (RaviaControlStyleTargets.TimePicker, "Ravia.Controls/TimePicker", 0x1F3040FFu, "#1F3040"),
            (RaviaControlStyleTargets.NumericField, "Ravia.Controls/NumericField", 0x203141FFu, "#203141"),
            (RaviaControlStyleTargets.TagInput, "Ravia.Controls/TagInput", 0x213242FFu, "#213242"),
        ];

        var rules = new StyleRuleEntry[specs.Length];
        for (int i = 0; i < specs.Length; i++)
        {
            StyleOverride bg = StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(specs[i].HexRgba));
            rules[i] = new StyleRuleEntry(new StyleRuleLookupKey(specs[i].Target), in bg);
        }

        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("R3All18"),
            "R3All18",
            rules: rules);

        var scene = new All18StyledControlsScene();
        using RaviaTestHost<All18StyledControlsScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 900f, LogicalHeight = 1400f });
        host.ComponentHost.AttachStyleProvider(provider);
        _ = host.PumpAndSettle();

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions(Port: 0, ApplicationTitle: "R3All18Test"));
        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);

        // 1. Inspect the exact ElementNode that painted each control's styled background (even unkeyed / non-first roots).
        ReadOnlySpan<ElementNode> activeNodes = host.Controller.Arena.ActiveNodes;
        var paintedIndices = new uint[specs.Length];
        for (int i = 0; i < specs.Length; i++)
        {
            uint foundIdx = ElementNode.NoneIndex;
            ColorToken expectedToken = ColorToken.FromHexRgba(specs[i].HexRgba);
            for (int n = 0; n < activeNodes.Length; n++)
            {
                if (activeNodes[n].Style.Background == expectedToken)
                {
                    foundIdx = (uint)n;
                    break;
                }
            }

            Assert.NotEqual(ElementNode.NoneIndex, foundIdx);
            paintedIndices[i] = foundIdx;
        }

        for (int i = 0; i < specs.Length; i++)
        {
            DiagnosticsEffectiveStyleInspection? report = await driver.InspectEffectiveStyleAsync(
                new UiTarget(UiTargetKind.Element, NodeIndex: paintedIndices[i]));
            Assert.NotNull(report);
            Assert.Equal(specs[i].Target.Value, report!.TargetId);
            Assert.Equal(specs[i].Name, report.TargetName);
            Assert.Equal(specs[i].Name, report.OwnerStyleTargetName);
            Assert.Equal(paintedIndices[i], report.StyledRootNodeIndex);
            Assert.True(report.TryGetProperty("background", out DiagnosticsStylePropertyEntry? bg));
            Assert.Equal(specs[i].HexCss, bg!.EffectiveValue);
        }

        // 2. NavigationDrawer's TestId is directly on the styled panel root (non-first node after scrim).
        DiagnosticsEffectiveStyleInspection? drawerKeyReport = await driver.InspectEffectiveStyleAsync(UiTarget.ByKey("r3-ctl-drawer"));
        Assert.NotNull(drawerKeyReport);
        Assert.Equal(RaviaControlStyleTargets.NavigationDrawer.Value, drawerKeyReport!.TargetId);
        Assert.Equal("Ravia.Controls/NavigationDrawer", drawerKeyReport.TargetName);
        Assert.True(drawerKeyReport.TryGetProperty("background", out DiagnosticsStylePropertyEntry? drawerBg));
        Assert.Equal("#182939", drawerBg!.EffectiveValue);

        // Close modal overlays (Menu + NavigationDrawer) so page controls are not modal-occluded for TestId lookup.
        scene.SetOverlaysOpen(false);
        _ = host.PumpAndSettle();

        // 3. Inspecting Chip, Slider, Select, NumericField, and TagInput by TestId leads directly to their styled root.
        (string TestId, StyleTargetId Target, string Name, string HexCss)[] byKeyIndirect =
        [
            ("r3-ctl-chip", RaviaControlStyleTargets.Chip, "Ravia.Controls/Chip", "#122333"),
            ("r3-ctl-slider", RaviaControlStyleTargets.Slider, "Ravia.Controls/Slider", "#1C2D3D"),
            ("r3-ctl-select", RaviaControlStyleTargets.Select, "Ravia.Controls/Select", "#1B2C3C"),
            ("r3-ctl-numeric", RaviaControlStyleTargets.NumericField, "Ravia.Controls/NumericField", "#203141"),
            ("r3-ctl-taginput", RaviaControlStyleTargets.TagInput, "Ravia.Controls/TagInput", "#213242"),
        ];

        for (int i = 0; i < byKeyIndirect.Length; i++)
        {
            DiagnosticsEffectiveStyleInspection? keyReport = await driver.InspectEffectiveStyleAsync(UiTarget.ByKey(byKeyIndirect[i].TestId));
            Assert.NotNull(keyReport);
            Assert.Equal(0UL, keyReport!.TargetId);
            Assert.Null(keyReport.TargetName);
            Assert.Equal(byKeyIndirect[i].Target.Value, keyReport.OwnerStyleTargetId);
            Assert.Equal(byKeyIndirect[i].Name, keyReport.OwnerStyleTargetName);
            Assert.True(keyReport.StyledRootNodeIndex.HasValue);

            DiagnosticsEffectiveStyleInspection? rootReport = await driver.InspectEffectiveStyleAsync(
                new UiTarget(UiTargetKind.Element, NodeIndex: keyReport.StyledRootNodeIndex!.Value));
            Assert.NotNull(rootReport);
            Assert.Equal(byKeyIndirect[i].Target.Value, rootReport!.TargetId);
            Assert.Equal(byKeyIndirect[i].Name, rootReport.TargetName);
            Assert.True(rootReport.TryGetProperty("background", out DiagnosticsStylePropertyEntry? bg));
            Assert.Equal(byKeyIndirect[i].HexCss, bg!.EffectiveValue);
        }

        // 4. Memoization rebase preserves CachedStyledRootNodeIndex when a preceding sibling shifts arena node indices!
        scene.SetExtraHeaderBoxes(3);
        _ = host.PumpAndSettle();

        DiagnosticsEffectiveStyleInspection? rebasedChipKey = await driver.InspectEffectiveStyleAsync(UiTarget.ByKey("r3-ctl-chip"));
        Assert.NotNull(rebasedChipKey);
        Assert.True(rebasedChipKey!.StyledRootNodeIndex.HasValue);
        DiagnosticsEffectiveStyleInspection? rebasedChipRoot = await driver.InspectEffectiveStyleAsync(
            new UiTarget(UiTargetKind.Element, NodeIndex: rebasedChipKey.StyledRootNodeIndex!.Value));
        Assert.NotNull(rebasedChipRoot);
        Assert.Equal(RaviaControlStyleTargets.Chip.Value, rebasedChipRoot!.TargetId);
        Assert.Equal("Ravia.Controls/Chip", rebasedChipRoot.TargetName);
        Assert.True(rebasedChipRoot.TryGetProperty("background", out DiagnosticsStylePropertyEntry? rebasedBg));
        Assert.Equal("#122333", rebasedBg!.EffectiveValue);
    }

    [Fact]
    public async Task R21_LiveSwappedPalette_PreservedWhenInspectingActiveSystem_WithAppearanceAttached()
    {
        StyleOverride btnAccentBg = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));

        ThemePalette glassDark = ThemePalettes.Dark;
        glassDark.SetColor(ThemeColorId.Accent, new ThemeColorRgba(0.95f, 0.15f, 0.25f, 1f)); // #F22640

        ImmutableStyleProvider defaultProvider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("Default"),
            "Default",
            rules: [new StyleRuleEntry(new StyleRuleLookupKey(ButtonTarget), in btnAccentBg)]);
        ImmutableStyleProvider glassProvider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("Glass"),
            "Glass",
            rules: [new StyleRuleEntry(new StyleRuleLookupKey(ButtonTarget), in btnAccentBg)],
            darkPaletteOverride: glassDark);

        var coordinator = new HostAppearanceCoordinator(
            [defaultProvider, glassProvider],
            initialSystem: defaultProvider.Id,
            initialColorScheme: ColorScheme.Dark,
            lightPalette: ThemePalettes.Light,
            darkPalette: ThemePalettes.Dark);

        var scene = new LiveTargetInferenceScene();
        using RaviaTestHost<LiveTargetInferenceScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 500f, LogicalHeight = 300f });
        using IWindowAppearanceHandle handle = coordinator.AttachWindow(host.Controller);
        _ = host.PumpAndSettle();

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions(Port: 0, ApplicationTitle: "R21Test"));
        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);

        // 1. Live SwapThemePalette to custom green accent -> inspecting active system (omitted or explicit name) reports #00FF00!
        ThemePalette greenAccent = ThemePalettes.Dark;
        greenAccent.SetColor(ThemeColorId.Accent, new ThemeColorRgba(0f, 1f, 0f, 1f));
        host.Controller.SwapThemePalette(in greenAccent);
        _ = host.PumpAndSettle();

        DiagnosticsEffectiveStyleInspection? activeDefault = await driver.InspectEffectiveStyleAsync(
            new DiagnosticsInspectEffectiveStyleParams { TargetName = "Button" });
        Assert.NotNull(activeDefault);
        Assert.True(activeDefault!.TryGetProperty("background", out DiagnosticsStylePropertyEntry? greenBg));
        Assert.Contains("#00FF00", greenBg!.EffectiveValue, StringComparison.OrdinalIgnoreCase);

        DiagnosticsEffectiveStyleInspection? explicitActive = await driver.InspectEffectiveStyleAsync(
            new DiagnosticsInspectEffectiveStyleParams { TargetName = "Button", DesignSystemName = "Default" });
        Assert.NotNull(explicitActive);
        Assert.True(explicitActive!.TryGetProperty("background", out DiagnosticsStylePropertyEntry? explicitGreenBg));
        Assert.Contains("#00FF00", explicitGreenBg!.EffectiveValue, StringComparison.OrdinalIgnoreCase);

        // 2. Live SwapThemePalette to ThemePalettes.Light -> inspecting active system reports Light accent (#0284C7)!
        ThemePalette lightPalette = ThemePalettes.Light;
        host.Controller.SwapThemePalette(in lightPalette);
        _ = host.PumpAndSettle();

        DiagnosticsEffectiveStyleInspection? activeLight = await driver.InspectEffectiveStyleAsync(
            new DiagnosticsInspectEffectiveStyleParams { TargetName = "Button" });
        Assert.NotNull(activeLight);
        Assert.True(activeLight!.TryGetProperty("background", out DiagnosticsStylePropertyEntry? lightBg));
        Assert.Contains("#0284C7", lightBg!.EffectiveValue, StringComparison.OrdinalIgnoreCase);

        // 3. Inspecting a DIFFERENT design system ("Glass") still resolves via host precedence (Glass's dark override #F22640).
        DiagnosticsEffectiveStyleInspection? glassReport = await driver.InspectEffectiveStyleAsync(
            new DiagnosticsInspectEffectiveStyleParams { TargetName = "Button", DesignSystemName = "Glass" });
        Assert.NotNull(glassReport);
        Assert.True(glassReport!.TryGetProperty("background", out DiagnosticsStylePropertyEntry? glassBg));
        Assert.Contains("#F22640", glassBg!.EffectiveValue, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task R4_LiveInspector_DisabledInferredForLibraryControl_NotBuiltInPrimitive()
    {
        StyleOverride switchDisabledRule = StyleOverride.Empty.WithOpacity(0.4f);
        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("R4Live"),
            "R4Live",
            rules:
            [
                new StyleRuleEntry(new StyleRuleLookupKey(RaviaControlStyleTargets.Switch, State: StyleConditionBucket.Disabled), in switchDisabledRule),
            ]);

        var scene = new LiveTargetInferenceScene();
        using RaviaTestHost<LiveTargetInferenceScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 500f, LogicalHeight = 460f });
        host.ComponentHost.AttachStyleProvider(provider);
        _ = host.PumpAndSettle();

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions(Port: 0, ApplicationTitle: "R4Test"));
        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);

        // Disabled Switch (non-primitive control) infers StyleConditionFlags.Disabled and activates disabled: rule.
        DiagnosticsEffectiveStyleInspection? switchReport = await driver.InspectEffectiveStyleAsync(UiTarget.ByKey("r3-switch"));
        Assert.NotNull(switchReport);
        Assert.True(switchReport!.ActiveConditions.HasFlag(StyleConditionFlags.Disabled));
        Assert.True(switchReport.TryGetProperty("opacity", out DiagnosticsStylePropertyEntry? swOp));
        Assert.Equal(StyleConditionBucket.Disabled, swOp!.Winner!.State);

        // Disabled built-in Button primitive must NOT infer StyleConditionFlags.Disabled.
        DiagnosticsEffectiveStyleInspection? disBtnReport = await driver.InspectEffectiveStyleAsync(UiTarget.ByKey("r4-disabled-btn"));
        Assert.NotNull(disBtnReport);
        Assert.Equal("Button", disBtnReport!.TargetName);
        Assert.False(disBtnReport.ActiveConditions.HasFlag(StyleConditionFlags.Disabled));
    }

    [Fact]
    public async Task R8_LiveInspector_SurfacesUnobservedInputs_AndClearsWhenExplicitlySupplied()
    {
        StyleOverride btnRule = StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(0x111111FFu));
        StyleOverride btnScopedRule = StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(0x00FF00FFu));
        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("R8Live"),
            "R8Live",
            rules:
            [
                new StyleRuleEntry(new StyleRuleLookupKey(ButtonTarget), in btnRule),
                new StyleRuleEntry(new StyleRuleLookupKey(ButtonTarget, Scope: StyleScopeId.FromName("editor")), in btnScopedRule),
            ]);

        var scene = new LiveTargetInferenceScene();
        using RaviaTestHost<LiveTargetInferenceScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 500f, LogicalHeight = 460f });
        host.ComponentHost.AttachStyleProvider(provider);
        _ = host.PumpAndSettle();

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions(Port: 0, ApplicationTitle: "R8Test"));
        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);

        // Omitting scopes/variant/unstyled/visualDefaults reports all 4 as unobserved.
        DiagnosticsEffectiveStyleInspection? omittedReport = await driver.InspectEffectiveStyleAsync(UiTarget.ByText("SaveLabel"));
        Assert.NotNull(omittedReport);
        Assert.NotNull(omittedReport!.UnobservedLiveInputs);
        Assert.Contains("scopes", omittedReport.UnobservedLiveInputs!);
        Assert.Contains("variant", omittedReport.UnobservedLiveInputs!);
        Assert.Contains("unstyled", omittedReport.UnobservedLiveInputs!);
        Assert.Contains("visualDefaults", omittedReport.UnobservedLiveInputs!);

        // Supplying all 4 inputs explicitly clears UnobservedLiveInputs to null and resolves the scoped rule.
        DiagnosticsEffectiveStyleInspection? explicitReport = await driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            Target = UiTarget.ByText("SaveLabel"),
            ScopeNames = ["editor"],
            VariantName = "primary",
            IsUnstyled = false,
            VisualDefaultsPatch = new StyleOverridePatch(),
        });
        Assert.NotNull(explicitReport);
        Assert.Null(explicitReport!.UnobservedLiveInputs);
        Assert.True(explicitReport.TryGetProperty("background", out DiagnosticsStylePropertyEntry? scopedBg));
        Assert.Equal("#00FF00", scopedBg!.EffectiveValue);
    }

    [Theory]
    [InlineData(true, true, false, false, false)]
    [InlineData(false, true, true, false, false)]
    [InlineData(true, false, false, true, false)]
    [InlineData(false, false, true, true, true)]
    public void R9_GlassAndBlurCapabilityCombinations_MatchRendererFallbackPolicy(
        bool hasGlassCap,
        bool hasBlurCap,
        bool expectGlassDemoted,
        bool expectBlurDemoted,
        bool expectOpaqueBgSubstituted)
    {
        StyleOverride combined = StyleOverride.Empty
            .WithLiquidGlass(12f, 0.3f, 0.1f, 0.4f)
            .WithBackdropBlur(12f)
            .WithBackground(ColorToken.FromHexRgba(0x20202080u));

        RenderCapabilities caps = RenderCapabilities.None;
        if (hasGlassCap) caps |= RenderCapabilities.LiquidGlass;
        if (hasBlurCap) caps |= RenderCapabilities.BackdropBlur;

        DiagnosticsEffectiveStyleInspection report = EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
        {
            Target = BoxTarget,
            LocalClassOverride = combined,
            LiveContext = new EffectiveStyleLiveContext
            {
                ActiveCapabilities = caps,
                Palette = ThemePalettes.Dark,
            },
        });

        Assert.True(report.TryGetProperty("backdrop-glass", out DiagnosticsStylePropertyEntry? glassProp));
        Assert.Equal(expectGlassDemoted, glassProp!.HasSafetyOverride);
        Assert.Equal(expectGlassDemoted ? null : StyleOrigin.LocalClass, glassProp.Winner?.Origin);

        Assert.True(report.TryGetProperty("backdrop-blur", out DiagnosticsStylePropertyEntry? blurProp));
        Assert.Equal(expectBlurDemoted, blurProp!.HasSafetyOverride);
        Assert.Equal(expectBlurDemoted ? null : StyleOrigin.LocalClass, blurProp.Winner?.Origin);

        Assert.True(report.TryGetProperty("background", out DiagnosticsStylePropertyEntry? bgProp));
        Assert.Equal(expectOpaqueBgSubstituted, bgProp!.HasSafetyOverride);
        Assert.Equal(expectOpaqueBgSubstituted ? StyleOrigin.Safety : StyleOrigin.LocalClass, bgProp.Winner!.Origin);
    }

    [Fact]
    public void R9_BackdropFallbackSolid_DemotesBothEffectsAndSubstitutesOpaqueBackground()
    {
        StyleOverride solidFallback = StyleOverride.Empty
            .WithLiquidGlass(12f, 0.3f, 0.1f, 0.4f)
            .WithBackdropBlur(12f)
            .WithBackdropFallbackColor(ColorToken.FromTheme(ThemeColorId.Surface), forceSolid: true)
            .WithBackground(ColorToken.FromHexRgba(0x20202080u));

        DiagnosticsEffectiveStyleInspection report = EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
        {
            Target = BoxTarget,
            LocalClassOverride = solidFallback,
            LiveContext = new EffectiveStyleLiveContext
            {
                ActiveCapabilities = RenderCapabilities.LiquidGlass | RenderCapabilities.BackdropBlur,
                Palette = ThemePalettes.Dark,
            },
        });

        Assert.True(report.TryGetProperty("backdrop-glass", out DiagnosticsStylePropertyEntry? glassProp));
        Assert.True(glassProp!.HasSafetyOverride);
        Assert.True(report.TryGetProperty("backdrop-blur", out DiagnosticsStylePropertyEntry? blurProp));
        Assert.True(blurProp!.HasSafetyOverride);
        Assert.True(report.TryGetProperty("background", out DiagnosticsStylePropertyEntry? bgProp));
        Assert.True(bgProp!.HasSafetyOverride);
        Assert.Equal(StyleOrigin.Safety, bgProp.Winner!.Origin);
    }

    [Fact]
    public async Task R10_InspectingAnotherDesignSystem_ResolvesProviderOverrideOrFallsBackToAppWindowPalette()
    {
        ThemePalette appDark = ThemePalettes.Dark;
        appDark.SetColor(ThemeColorId.Accent, new ThemeColorRgba(0.10f, 0.40f, 0.90f, 1f)); // #1A66E6

        ThemePalette activeOverrideDark = ThemePalettes.Dark;
        activeOverrideDark.SetColor(ThemeColorId.Accent, new ThemeColorRgba(1.00f, 0.00f, 0.00f, 1f)); // #FF0000

        ThemePalette glassOverrideDark = ThemePalettes.Dark;
        glassOverrideDark.SetColor(ThemeColorId.Accent, new ThemeColorRgba(0.95f, 0.15f, 0.25f, 1f)); // #F22640

        StyleOverride accentBg = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));

        ImmutableStyleProvider activeWithOverride = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("Crimson"),
            "Crimson",
            rules: [new StyleRuleEntry(new StyleRuleLookupKey(ButtonTarget), in accentBg)],
            darkPaletteOverride: activeOverrideDark);
        ImmutableStyleProvider plainWithoutOverride = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("Plain"),
            "Plain",
            rules: [new StyleRuleEntry(new StyleRuleLookupKey(ButtonTarget), in accentBg)]);
        ImmutableStyleProvider glassWithOverride = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("Glass"),
            "Glass",
            rules: [new StyleRuleEntry(new StyleRuleLookupKey(ButtonTarget), in accentBg)],
            darkPaletteOverride: glassOverrideDark);

        var scene = new LiveTargetInferenceScene();
        using RaviaTestHost<LiveTargetInferenceScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f });
        var appearance = new HostAppearanceCoordinator(
            [activeWithOverride, plainWithoutOverride, glassWithOverride],
            initialSystem: activeWithOverride.Id,
            initialColorScheme: ColorScheme.Dark,
            darkPalette: appDark);
        using IWindowAppearanceHandle handle = appearance.AttachWindow(host.Controller);
        _ = host.PumpAndSettle();

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions(Port: 0, ApplicationTitle: "R10Test"));
        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);

        // Active system is Crimson (#FF0000).
        DiagnosticsEffectiveStyleInspection? activeReport = await driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            DesignSystemName = "Crimson",
            TargetName = "Button",
        });
        Assert.NotNull(activeReport);
        Assert.True(activeReport!.TryGetProperty("background", out DiagnosticsStylePropertyEntry? activeBg));
        Assert.Contains("#FF0000", activeBg!.EffectiveValue, StringComparison.OrdinalIgnoreCase);

        // Inspecting Plain (no palette override of its own) MUST resolve via app/window palette (#1A66E6), NOT Crimson's #FF0000!
        DiagnosticsEffectiveStyleInspection? plainReport = await driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            DesignSystemName = "Plain",
            TargetName = "Button",
        });
        Assert.NotNull(plainReport);
        Assert.True(plainReport!.TryGetProperty("background", out DiagnosticsStylePropertyEntry? plainBg));
        Assert.DoesNotContain("#FF0000", plainBg!.EffectiveValue, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("#1A66E6", plainBg.EffectiveValue, StringComparison.OrdinalIgnoreCase);

        // Inspecting Glass (its own override #F22640) resolves via Glass.DarkPaletteOverride.
        DiagnosticsEffectiveStyleInspection? glassReport = await driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            DesignSystemName = "Glass",
            TargetName = "Button",
        });
        Assert.NotNull(glassReport);
        Assert.True(glassReport!.TryGetProperty("background", out DiagnosticsStylePropertyEntry? glassBg));
        Assert.Contains("#F22640", glassBg!.EffectiveValue, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void R11_AutomaticFocusRing_SuppressedByActiveFocusRule_AndWinsShadowWhenActive_OnButton()
    {
        StyleOverride baseShadow = StyleOverride.Empty.WithShadows(new ShadowLayer(0f, 10f, 15f, -3f, ColorToken.FromHexRgba(0x00000040u)));
        StyleOverride focusBg = StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(0x3366CCFFu));

        // 1. Focused Button WITHOUT any focus: rule + stylesheet shadow -> FocusRing active AND Safety wins "shadow"!
        ImmutableStyleProvider noFocusProvider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("NoFocusRule"),
            "NoFocusRule",
            rules: [new StyleRuleEntry(new StyleRuleLookupKey(ButtonTarget), in baseShadow)]);

        DiagnosticsEffectiveStyleInspection withRing = EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
        {
            Provider = noFocusProvider,
            Target = ButtonTarget,
            ActiveConditions = StyleConditionFlags.Focus,
            LiveContext = new EffectiveStyleLiveContext
            {
                IsFocused = true,
                IsKeyboardFocus = true,
                FocusRingMode = FocusRingMode.KeyboardOnly,
            },
        });

        Assert.Contains(withRing.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.FocusRing);
        Assert.True(withRing.TryGetProperty("shadow", out DiagnosticsStylePropertyEntry? shadowProp));
        Assert.True(shadowProp!.HasSafetyOverride);
        Assert.Equal(StyleOrigin.Safety, shadowProp.Winner!.Origin);
        Assert.Single(shadowProp.Discarded);
        Assert.Equal(StyleOrigin.GlobalBase, shadowProp.Discarded[0].Origin);
        Assert.Equal(StyleDeclarationStatus.Overridden, shadowProp.Discarded[0].Status);

        // 2. Focused Button WITH a matching focus: rule -> automatic focus ring suppressed, stylesheet shadow remains winner!
        ImmutableStyleProvider withFocusProvider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("WithFocusRule"),
            "WithFocusRule",
            rules:
            [
                new StyleRuleEntry(new StyleRuleLookupKey(ButtonTarget), in baseShadow),
                new StyleRuleEntry(new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Focus), in focusBg),
            ]);

        DiagnosticsEffectiveStyleInspection noRing = EffectiveStyleInspector.Inspect(new EffectiveStyleInspectionRequest
        {
            Provider = withFocusProvider,
            Target = ButtonTarget,
            ActiveConditions = StyleConditionFlags.Focus,
            LiveContext = new EffectiveStyleLiveContext
            {
                IsFocused = true,
                IsKeyboardFocus = true,
                FocusRingMode = FocusRingMode.KeyboardOnly,
            },
        });

        Assert.DoesNotContain(noRing.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.FocusRing);
        Assert.True(noRing.TryGetProperty("shadow", out DiagnosticsStylePropertyEntry? preservedShadow));
        Assert.False(preservedShadow!.HasSafetyOverride);
        Assert.Equal(StyleOrigin.GlobalBase, preservedShadow.Winner!.Origin);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task R16_LiveFocusedFilterChip_PreservesStylesheetShadow_WithAndWithoutFocusRule(bool includeFocusRule)
    {
        StyleOverride baseShadow = StyleOverride.Empty.WithShadows(new ShadowLayer(0f, 10f, 15f, 0f, ColorToken.FromHexRgba(0x00000040u)));
        StyleOverride focusBg = StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(0x225599FFu));
        StyleRuleEntry[] rules = includeFocusRule
            ? [
                new StyleRuleEntry(new StyleRuleLookupKey(RaviaControlStyleTargets.FilterChip), in baseShadow),
                new StyleRuleEntry(new StyleRuleLookupKey(RaviaControlStyleTargets.FilterChip, State: StyleConditionBucket.Focus), in focusBg),
            ]
            : [new StyleRuleEntry(new StyleRuleLookupKey(RaviaControlStyleTargets.FilterChip), in baseShadow)];

        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("R16FilterChip"),
            "R16FilterChip",
            rules: rules);

        var scene = new FocusedFilterChipScene();
        using RaviaTestHost<FocusedFilterChipScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 200f });
        host.ComponentHost.AttachStyleProvider(provider);
        host.ComponentHost.FocusRingMode = FocusRingMode.KeyboardOnly;
        _ = host.PumpAndSettle();

        // Tab to focus FilterChip via keyboard so runtime applies ApplyFocusRingBorder while preserving outer shadow.
        await host.SendKeyAsync(KeyCode.Tab);
        _ = host.PumpAndSettle();

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions(Port: 0, ApplicationTitle: "R16Test"));
        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);

        DiagnosticsEffectiveStyleInspection? report = await driver.InspectEffectiveStyleAsync(UiTarget.ByKey("r16-chip"));
        Assert.NotNull(report);
        Assert.Equal("Ravia.Controls/FilterChip", report!.TargetName);
        Assert.True(report.ActiveConditions.HasFlag(StyleConditionFlags.Focus));

        // Stylesheet outer shadow MUST remain the winner (FilterChip draws its focus ring on border, not shadow!).
        Assert.True(report.TryGetProperty("shadow", out DiagnosticsStylePropertyEntry? shadowProp));
        Assert.False(shadowProp!.HasSafetyOverride);
        Assert.Equal(StyleOrigin.GlobalBase, shadowProp.Winner!.Origin);
        Assert.Contains("10px 15px", shadowProp.EffectiveValue, StringComparison.Ordinal);

        // Border-ring controls still report the FocusRing safety note even when a focus: rule applies.
        Assert.Contains(report.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.FocusRing);
    }

    [Fact]
    public void R14_FlexColOverGridCols3_ReportsResolvedSingleColumnGrid()
    {
        StyleOverride grid3 = StyleOverride.Empty.WithGridColumns(3);
        StyleOverride flexCol = StyleOverride.Empty.WithDirection(FlexDirection.Column);
        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("GridOverwrite"),
            "GridOverwrite",
            rules: [new StyleRuleEntry(new StyleRuleLookupKey(BoxTarget), in grid3)]);

        DiagnosticsEffectiveStyleInspection report = EffectiveStyleInspector.Inspect(
            new EffectiveStyleInspectionRequest
            {
                Provider = provider,
                Target = BoxTarget,
                LocalClassOverride = flexCol,
            },
            out StyleOverride resolved);

        Assert.True(resolved.Values.IsGrid);
        Assert.Equal((byte)1, resolved.Values.GridColumns);
        Assert.True(report.TryGetProperty("grid-template-columns", out DiagnosticsStylePropertyEntry? gridProp));
        Assert.Equal("repeat(1, minmax(0, 1fr))", gridProp!.EffectiveValue);
        Assert.Equal(StyleOrigin.LocalClass, gridProp.Winner!.Origin);
        Assert.Single(gridProp.Discarded);
        Assert.Equal("repeat(3, minmax(0, 1fr))", gridProp.Discarded[0].FormattedValue);
    }

    [Fact]
    public async Task R15_OversizedRawClass_TruncatesAtTokenBoundaryAndSurfacesDroppedTokens()
    {
        var sb = new StringBuilder(9000);
        sb.Append("px-5");
        const string longValidToken = " shadow-[0_10px_15px_-3px_rgba(0,0,0,0.2)]";
        int tokenCount = 1;
        while (sb.Length + longValidToken.Length < 8185)
        {
            sb.Append(longValidToken);
            tokenCount++;
        }

        while (sb.Length < 8180)
        {
            sb.Append(" py-2");
            tokenCount++;
        }

        sb.Append(" straddling-token-123456 dropped-tail-token");
        Assert.True(sb.Length > 8192);
        Assert.True(tokenCount < 250, $"Expected < 250 tokens before 8192 boundary, got {tokenCount}");

        var scene = new OversizedRawClassScene(sb.ToString());
        using RaviaTestHost<OversizedRawClassScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 200f });
        _ = host.PumpAndSettle();

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions(Port: 0, ApplicationTitle: "R15Test"));
        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);

        DiagnosticsEffectiveStyleInspection? report = await driver.InspectEffectiveStyleAsync(UiTarget.ByKey("r15-btn"));
        Assert.NotNull(report);
        Assert.True(report!.TryGetProperty("padding-left", out DiagnosticsStylePropertyEntry? pl));
        Assert.Equal("20px", pl!.EffectiveValue);
        Assert.NotNull(report.UnparsedRawClassTokens);
        Assert.Contains("straddling-token-123456", report.UnparsedRawClassTokens!);
        Assert.Contains("dropped-tail-token", report.UnparsedRawClassTokens!);
        Assert.DoesNotContain(report.UnparsedRawClassTokens!, static t => t.StartsWith("straddling-", StringComparison.Ordinal) && t != "straddling-token-123456");
    }

    [Fact]
    public void R18_BuiltInPrimitiveNames_MatchCompilerManifestTable()
    {
        string[] compilerPrims = global::Ravia.Compiler.Styling.StyleManifestTable.BuiltInPrimitiveNamesForTest.OrderBy(static s => s, StringComparer.Ordinal).ToArray();
        string[] diagnosticsPrims = RaviaDiagnosticsAgent.BuiltInPrimitiveNamesForTest.OrderBy(static s => s, StringComparer.Ordinal).ToArray();
        Assert.Equal(compilerPrims, diagnosticsPrims);
    }

    [Fact]
    public void R19_LaneEShowcasePage_UpdatesCachedReadoutOnLightAndDarkSchemeChange_WithZeroSteadyStateGc()
    {
        var page = new LaneEShowcasePage();
        Assert.True(page.SyncShellAppearance(ColorScheme.Dark, SystemColorScheme.Dark));
        Assert.False(page.SyncShellAppearance(ColorScheme.Dark, SystemColorScheme.Dark));

        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId rootId = host.MountRoot(page);
        InteractionSnapshot snap = default;

        host.BeginRenderFrame();
        FrameBuilder fbDark = arena.BeginFrame(904f, 470f, 1f, in snap, host);
        host.RenderRoot(ref fbDark, rootId);
        host.PruneUnvisitedChildren();
        string darkAllText = ExtractAllText(arena);

        Assert.Contains("Scheme: Dark", darkAllText, StringComparison.Ordinal);

        // Switch to Light scheme -> cached readout refreshes with Light scheme & Light palette resolved tokens!
        Assert.True(page.SyncShellAppearance(ColorScheme.Light, SystemColorScheme.Light));
        host.MarkComponentDirty(rootId);
        host.BeginRenderFrame();
        FrameBuilder fbLight = arena.BeginFrame(904f, 470f, 1f, in snap, host);
        host.RenderRoot(ref fbLight, rootId);
        host.PruneUnvisitedChildren();
        string lightAllText = ExtractAllText(arena);

        Assert.Contains("Scheme: Light", lightAllText, StringComparison.Ordinal);
        Assert.NotEqual(darkAllText, lightAllText);

        // Warm steady-state render allocates 0 B GC!
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            host.MarkComponentDirty(rootId);
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
        }, warmupIterations: 3, measuredIterations: 10);
    }

    private static string ExtractAllText(FrameArena arena)
    {
        var sb = new StringBuilder();
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<byte> utf8 = arena.ActiveUtf8Bytes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Text && nodes[i].TextUtf8Length > 0)
            {
                sb.Append(Encoding.UTF8.GetString(utf8.Slice((int)nodes[i].TextUtf8Offset, (int)nodes[i].TextUtf8Length))).Append('\n');
            }
        }

        return sb.ToString();
    }

    private sealed class ProbeCardComponent : RaviaComponent
    {
        private const uint InnerBtnKey = 0x5043_0001u;

        public override StyleTargetId StyleTarget => ProbeCardTarget;

        public override bool TryResolveSourceLocation(uint stableKey, out RaviaSourceLocation location)
        {
            if (stableKey == InnerBtnKey)
            {
                location = new RaviaSourceLocation("ProbeCard.ravia", 5, 5, "Button", string.Empty);
                return true;
            }

            return base.TryResolveSourceLocation(stableKey, out location);
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), Padding = Edges.All(4f) });
            Style btnStyle = FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(100f), Height = Dimension.Px(44f) };
            uint idx = b.OpenButton(in btnStyle, selfId.Value, InnerBtnKey);
            b.SetTestId(idx, selfId.Value, InnerBtnKey, "r3-card-btn");
            _ = b.Text(Style.Default, "InsideCard"u8);
            b.CloseButton();
            b.CloseCol();
        }
    }

    private sealed class LiveTargetInferenceScene : RaviaComponent
    {
        private const uint BtnKey = 0x5233_0001u;
        private const uint DisabledBtnKey = 0x5233_0002u;

        public override bool TryResolveSourceLocation(uint stableKey, out RaviaSourceLocation location)
        {
            if (stableKey == BtnKey)
            {
                location = new RaviaSourceLocation("LiveTargetInferenceScene.ravia", 10, 5, "Button", "px-5");
                return true;
            }

            if (stableKey == DisabledBtnKey)
            {
                location = new RaviaSourceLocation("LiveTargetInferenceScene.ravia", 12, 5, "Button", string.Empty);
                return true;
            }

            return base.TryResolveSourceLocation(stableKey, out location);
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f), GapRow = 8f, Padding = Edges.All(8f) });

            using (b.PushStyleScope(StyleScopeId.FromName("editor")))
            {
                Style btnStyle = FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(120f), Height = Dimension.Px(44f) };
                _ = b.OpenButton(in btnStyle, selfId.Value, BtnKey);
                _ = b.Text(Style.Default with { FontSize = 14f }, "SaveLabel"u8);
                b.CloseButton();
            }

            Style disBtnStyle = FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(120f), Height = Dimension.Px(44f) };
            uint disIdx = b.OpenButton(in disBtnStyle, selfId.Value, DisabledBtnKey, InteractionFlags.None, ElementNode.NoEventSlot);
            b.SetTestId(disIdx, selfId.Value, DisabledBtnKey, "r4-disabled-btn");
            b.SetAccessibilityState(disIdx, selfId.Value, DisabledBtnKey, AccessibilityStates.Disabled);
            _ = b.Text(Style.Default, "DisabledBtn"u8);
            b.CloseButton();

            if (!b.TryGetChild(selfId, 1u, 1u, out ProbeCardComponent? card, out ComponentId cardId))
            {
                card = new ProbeCardComponent();
                cardId = b.MountChild(selfId, 1u, 1u, card);
            }

            b.RenderChild(card, cardId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 1u, out Switch? sw, out ComponentId swId))
            {
                sw = new Switch { Label = "Dark Mode", Disabled = true, TestId = "r3-switch" };
                swId = b.MountChild(selfId, 2u, 1u, sw);
            }

            b.RenderChild(sw, swId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 1u, out AccordionItem? acc, out ComponentId accId))
            {
                acc = new AccordionItem
                {
                    Key = "sec1",
                    Header = "Section 1",
                    TestId = "r3-accordion",
                    ChildContent = new RenderFragment(this, selfId, static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _) => _ = fb.Text(Style.Default, "Body"u8)),
                };
                accId = b.MountChild(selfId, 3u, 1u, acc);
            }

            b.RenderChild(acc, accId, paramsChanged: true);

            b.CloseCol();
        }
    }

    private sealed class All18StyledControlsScene : RaviaComponent
    {
        private int _extraHeaderBoxes;
        private bool _overlaysOpen = true;

        public void SetExtraHeaderBoxes(int count)
        {
            _extraHeaderBoxes = count;
            StateHasChanged();
        }

        public void SetOverlaysOpen(bool open)
        {
            _overlaysOpen = open;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f), GapRow = 4f });

            for (int i = 0; i < _extraHeaderBoxes; i++)
            {
                _ = b.Box(Style.Default with { Width = Dimension.Px(10f), Height = Dimension.Px(4f) });
            }

            RenderChildStable(ref b, selfId, 1u, static () => new AccordionItem { Key = "a1", Header = "Acc", TestId = "r3-ctl-accordion" });
            RenderChildStable(ref b, selfId, 2u, static () => new AdaptiveScaffold());
            RenderChildStable(ref b, selfId, 3u, static () => new Chip { Label = "All", TestId = "r3-ctl-chip" });
            RenderChildStable(ref b, selfId, 4u, static () => new DatePicker { TestId = "r3-ctl-datepicker" });
            RenderChildStable(ref b, selfId, 5u, static () => new DateRangePicker { TestId = "r3-ctl-daterange" });
            RenderChildStable(ref b, selfId, 6u, static () => new DateTimePicker { TestId = "r3-ctl-datetime" });
            RenderChildStable(ref b, selfId, 7u, static () => new Expander { Header = "Exp", TestId = "r3-ctl-expander" });
            if (!b.TryGetChild(selfId, 8u, 1u, out Menu? menu, out ComponentId menuId))
            {
                menu = new Menu
                {
                    TestId = "r3-ctl-menu",
                    Items = [new RaviaMenuItem("m1", "Copy")],
                };
                menuId = b.MountChild(selfId, 8u, 1u, menu);
            }

            bool menuChanged = menu.IsOpen != _overlaysOpen;
            menu.IsOpen = _overlaysOpen;
            b.RenderChild(menu, menuId, paramsChanged: menuChanged);

            if (!b.TryGetChild(selfId, 9u, 1u, out NavigationDrawer? drawer, out ComponentId drawerId))
            {
                drawer = new NavigationDrawer { TestId = "r3-ctl-drawer" };
                drawerId = b.MountChild(selfId, 9u, 1u, drawer);
            }

            bool drawerChanged = drawer.IsOpen != _overlaysOpen;
            drawer.IsOpen = _overlaysOpen;
            b.RenderChild(drawer, drawerId, paramsChanged: drawerChanged);
            RenderChildStable(ref b, selfId, 10u, static () => new RangeSlider { TestId = "r3-ctl-rangeslider" });
            RenderChildStable(ref b, selfId, 11u, static () => new SearchBar { TestId = "r3-ctl-searchbar" });
            RenderChildStable(ref b, selfId, 12u, static () => new Select { TestId = "r3-ctl-select", Options = [new SelectOption("a", "Alpha")] });
            RenderChildStable(ref b, selfId, 13u, static () => new Slider { TestId = "r3-ctl-slider" });
            RenderChildStable(ref b, selfId, 14u, static () => new SliverAppBar { Title = "AppBar" });
            RenderChildStable(ref b, selfId, 15u, static () => new SliverHeader { Title = "Header" });
            RenderChildStable(ref b, selfId, 16u, static () => new TimePicker { TestId = "r3-ctl-timepicker" });
            RenderChildStable(ref b, selfId, 17u, static () => new NumericField { TestId = "r3-ctl-numeric" });
            RenderChildStable(ref b, selfId, 18u, static () => new TagInput { TestId = "r3-ctl-taginput" });

            b.CloseCol();
        }

        private static void RenderChildStable<T>(scoped ref FrameBuilder b, ComponentId selfId, uint callSiteId, Func<T> factory)
            where T : RaviaComponent
        {
            if (!b.TryGetChild(selfId, callSiteId, 1u, out T? child, out ComponentId childId))
            {
                child = factory();
                childId = b.MountChild(selfId, callSiteId, 1u, child);
            }

            b.RenderChild(child, childId, paramsChanged: false);
        }
    }

    [Fact]
    public async Task R3_NestedControlsInsideUnchangedMemoizedComponent_SurviveParentRerender()
    {
        (StyleTargetId Target, string Name, string TestId, uint HexRgba, string HexCss)[] specs =
        [
            (RaviaControlStyleTargets.Chip, "Ravia.Controls/Chip", "r3n-chip", 0x314151FFu, "#314151"),
            (RaviaControlStyleTargets.Slider, "Ravia.Controls/Slider", "r3n-slider", 0x324252FFu, "#324252"),
            (RaviaControlStyleTargets.Select, "Ravia.Controls/Select", "r3n-select", 0x334353FFu, "#334353"),
            (RaviaControlStyleTargets.Expander, "Ravia.Controls/Expander", "r3n-expander", 0x344454FFu, "#344454"),
        ];

        var rules = new StyleRuleEntry[specs.Length];
        for (int i = 0; i < specs.Length; i++)
        {
            StyleOverride bg = StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(specs[i].HexRgba));
            rules[i] = new StyleRuleEntry(new StyleRuleLookupKey(specs[i].Target), in bg);
        }

        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("R3Nested"),
            "R3Nested",
            rules: rules);

        var scene = new OuterParentWithMemoizedWrapperScene();
        using RaviaTestHost<OuterParentWithMemoizedWrapperScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 600f });
        host.ComponentHost.AttachStyleProvider(provider);
        _ = host.PumpAndSettle();

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions(Port: 0, ApplicationTitle: "R3NestedTest"));
        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);

        async Task VerifyAllAsync()
        {
            ReadOnlySpan<ElementNode> activeNodes = host.Controller.Arena.ActiveNodes;
            var paintedIndices = new uint[specs.Length];
            for (int i = 0; i < specs.Length; i++)
            {
                uint found = ElementNode.NoneIndex;
                ColorToken expected = ColorToken.FromHexRgba(specs[i].HexRgba);
                for (int n = 0; n < activeNodes.Length; n++)
                {
                    if (activeNodes[n].Style.Background == expected)
                    {
                        found = (uint)n;
                        break;
                    }
                }

                Assert.NotEqual(ElementNode.NoneIndex, found);
                paintedIndices[i] = found;
            }

            for (int i = 0; i < specs.Length; i++)
            {
                // Direct styled-root inspection
                DiagnosticsEffectiveStyleInspection? direct = await driver.InspectEffectiveStyleAsync(
                    new UiTarget(UiTargetKind.Element, NodeIndex: paintedIndices[i]));
                Assert.NotNull(direct);
                Assert.Equal(specs[i].Target.Value, direct!.TargetId);
                Assert.Equal(specs[i].Name, direct.TargetName);
                Assert.True(direct.TryGetProperty("background", out DiagnosticsStylePropertyEntry? directBg));
                Assert.Equal(specs[i].HexCss, directBg!.EffectiveValue);

                // Follow StyledRootNodeIndex from TestId
                DiagnosticsEffectiveStyleInspection? viaKey = await driver.InspectEffectiveStyleAsync(UiTarget.ByKey(specs[i].TestId));
                Assert.NotNull(viaKey);
                Assert.Equal(specs[i].Name, viaKey!.OwnerStyleTargetName);
                Assert.Equal(paintedIndices[i], viaKey.StyledRootNodeIndex);

                DiagnosticsEffectiveStyleInspection? followed = await driver.InspectEffectiveStyleAsync(
                    new UiTarget(UiTargetKind.Element, NodeIndex: viaKey.StyledRootNodeIndex!.Value));
                Assert.NotNull(followed);
                Assert.Equal(specs[i].Target.Value, followed!.TargetId);
                Assert.Equal(specs[i].Name, followed.TargetName);
                Assert.True(followed.TryGetProperty("background", out DiagnosticsStylePropertyEntry? followedBg));
                Assert.Equal(specs[i].HexCss, followedBg!.EffectiveValue);
            }
        }

        // Before parent re-render
        await VerifyAllAsync();

        // Re-render outer parent while inner wrapper stays unchanged (memoized -> descendants rebased without VisitedFrame bump!)
        long hitsBefore = host.ComponentHost.MemoizedSubtreeHitCount;
        scene.SetHeaderCount(4);
        _ = host.PumpAndSettle();
        Assert.True(host.ComponentHost.MemoizedSubtreeHitCount > hitsBefore);

        // After parent re-render
        await VerifyAllAsync();
    }

    [Fact]
    public async Task R3_StyledWrapperContainingPlainChildWithButton_DoesNotClaimChildsButton()
    {
        StyleTargetId wrapperTarget = StyleTargetId.ForQualified("Probe/PassthroughWrapper");
        StyleOverride btnRule = StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(0x112233FFu));
        StyleOverride wrapperRule = StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(0x998877FFu));

        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("R3Wrapper"),
            "R3Wrapper",
            rules:
            [
                new StyleRuleEntry(new StyleRuleLookupKey(ButtonTarget), in btnRule),
                new StyleRuleEntry(new StyleRuleLookupKey(wrapperTarget), in wrapperRule),
            ]);

        var scene = new StyledPassthroughWrapperScene(wrapperTarget);
        using RaviaTestHost<StyledPassthroughWrapperScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 200f });
        host.ComponentHost.AttachStyleProvider(provider);
        _ = host.PumpAndSettle();

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions(Port: 0, ApplicationTitle: "R3WrapperTest"));
        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);

        DiagnosticsEffectiveStyleInspection? byKey = await driver.InspectEffectiveStyleAsync(UiTarget.ByKey("r3-passthrough-btn"));
        Assert.NotNull(byKey);
        Assert.Equal(ButtonTarget.Value, byKey!.TargetId);
        Assert.Equal("Button", byKey.TargetName);
        Assert.True(byKey.TryGetProperty("background", out DiagnosticsStylePropertyEntry? byKeyBg));
        Assert.Equal("#112233", byKeyBg!.EffectiveValue);

        Assert.True(byKey.LiveNodeIndex.HasValue);
        DiagnosticsEffectiveStyleInspection? byIndex = await driver.InspectEffectiveStyleAsync(
            new UiTarget(UiTargetKind.Element, NodeIndex: byKey.LiveNodeIndex!.Value));
        Assert.NotNull(byIndex);
        Assert.Equal(ButtonTarget.Value, byIndex!.TargetId);
        Assert.Equal("Button", byIndex.TargetName);
        Assert.True(byIndex.TryGetProperty("background", out DiagnosticsStylePropertyEntry? byIdxBg));
        Assert.Equal("#112233", byIdxBg!.EffectiveValue);
    }

    [Fact]
    public async Task R22_StyledRoot_ReportsActiveHoverFocusDisabledStateAndBackground()
    {
        StyleTargetId[] targets =
        [
            RaviaControlStyleTargets.Chip,
            RaviaControlStyleTargets.Select,
            RaviaControlStyleTargets.Slider,
            RaviaControlStyleTargets.TagInput,
            RaviaControlStyleTargets.ColorPicker,
            RaviaControlStyleTargets.Tabs,
            RaviaControlStyleTargets.AccordionItem,
            RaviaControlStyleTargets.Expander,
        ];

        const uint baseHex = 0x111111FFu;
        const uint hoverHex = 0x22AA22FFu;
        const uint focusHex = 0x2266EEFFu;
        const uint disabledHex = 0x666666FFu;

        StyleOverride baseBg = StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(baseHex));
        StyleOverride hoverBg = StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(hoverHex));
        StyleOverride focusBg = StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(focusHex));
        StyleOverride disabledBg = StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(disabledHex));

        var rules = new List<StyleRuleEntry>(targets.Length * 4);
        for (int i = 0; i < targets.Length; i++)
        {
            rules.Add(new StyleRuleEntry(new StyleRuleLookupKey(targets[i]), in baseBg));
            rules.Add(new StyleRuleEntry(new StyleRuleLookupKey(targets[i], State: StyleConditionBucket.Hover), in hoverBg));
            rules.Add(new StyleRuleEntry(new StyleRuleLookupKey(targets[i], State: StyleConditionBucket.Focus), in focusBg));
            rules.Add(new StyleRuleEntry(new StyleRuleLookupKey(targets[i], State: StyleConditionBucket.Disabled), in disabledBg));
        }

        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("R22States"),
            "R22States",
            rules: rules.ToArray());

        var scene = new R22StateProbeScene();
        using RaviaTestHost<R22StateProbeScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 700f, LogicalHeight = 900f });
        host.ComponentHost.AttachStyleProvider(provider);
        _ = host.PumpAndSettle();

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions(Port: 0, ApplicationTitle: "R22Test"));
        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);

        async Task<uint> ResolveStyledRootAsync(string testId)
        {
            DiagnosticsEffectiveStyleInspection? r = await driver.InspectEffectiveStyleAsync(UiTarget.ByKey(testId));
            Assert.NotNull(r);
            Assert.True(r!.StyledRootNodeIndex.HasValue);
            return r.StyledRootNodeIndex!.Value;
        }

        // 1. Hover state on Chip, Select, Slider, TagInput, ColorPicker, AccordionItem, Expander
        string[] interactiveIds =
        [
            "r22-chip",
            "r22-select",
            "r22-slider",
            "r22-taginput",
            "r22-colorpicker",
            "r22-accordion",
            "r22-expander",
        ];

        for (int i = 0; i < interactiveIds.Length; i++)
        {
            string id = interactiveIds[i];
            UiElementRef? el = await driver.FindByKeyAsync(id);
            Assert.NotNull(el);
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, el!.Bounds.CenterX, el.Bounds.CenterY));
            _ = host.PumpAndSettle();

            uint rootIdx = await ResolveStyledRootAsync(id);
            ColorToken painted = host.Controller.Arena.ActiveNodes[(int)rootIdx].Style.Background;
            Assert.Equal(ColorToken.FromHexRgba(hoverHex), painted);

            DiagnosticsEffectiveStyleInspection? report = await driver.InspectEffectiveStyleAsync(
                new UiTarget(UiTargetKind.Element, NodeIndex: rootIdx));
            Assert.NotNull(report);
            Assert.True(report!.ActiveConditions.HasFlag(StyleConditionFlags.Hover), $"Expected Hover on {id}");
            Assert.True(report.TryGetProperty("background", out DiagnosticsStylePropertyEntry? bg));
            Assert.Equal("#22AA22", bg!.EffectiveValue);
        }

        // Move pointer off all controls before testing focus
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, -50f, -50f));
        _ = host.PumpAndSettle();

        // 2. Focus state (via keyboard/accessibility focus on each interactive control's keyed part)
        for (int i = 0; i < interactiveIds.Length; i++)
        {
            string id = interactiveIds[i];
            UiElementRef? el = await driver.FindByKeyAsync(id);
            Assert.NotNull(el);
            Assert.True(
                host.Controller.Scene.DiagnosticsInteractionController!.TryPerformAccessibilityFocus(
                    host.Arena,
                    host.ComponentHost,
                    el!.ComponentId,
                    el.StableKey),
                $"TryPerformAccessibilityFocus failed for {id} (comp={el.ComponentId}, key={el.StableKey}, node={el.NodeIndex})");
            _ = host.PumpAndSettle();

            uint rootIdx = await ResolveStyledRootAsync(id);
            ColorToken painted = host.Controller.Arena.ActiveNodes[(int)rootIdx].Style.Background;
            Assert.Equal(ColorToken.FromHexRgba(focusHex), painted);

            DiagnosticsEffectiveStyleInspection? report = await driver.InspectEffectiveStyleAsync(
                new UiTarget(UiTargetKind.Element, NodeIndex: rootIdx));
            Assert.NotNull(report);
            Assert.True(report!.ActiveConditions.HasFlag(StyleConditionFlags.Focus), $"Expected Focus on {id}");
            Assert.True(report.TryGetProperty("background", out DiagnosticsStylePropertyEntry? bg));
            Assert.Equal("#2266EE", bg!.EffectiveValue);

            // Explicit caller ActiveConditions override MUST still override recorded conditions.
            DiagnosticsEffectiveStyleInspection? overridden = await driver.InspectEffectiveStyleAsync(
                new DiagnosticsInspectEffectiveStyleParams
                {
                    Target = new UiTarget(UiTargetKind.Element, NodeIndex: rootIdx),
                    ActiveConditions = StyleConditionFlags.None,
                });
            Assert.NotNull(overridden);
            Assert.Equal(StyleConditionFlags.None, overridden!.ActiveConditions);
            Assert.True(overridden.TryGetProperty("background", out DiagnosticsStylePropertyEntry? baseOverrideBg));
            Assert.Equal("#111111", baseOverrideBg!.EffectiveValue);
        }

        // 3. Disabled state on all 8 controls (including Tabs!)
        scene.SetAllDisabled(true);
        _ = host.PumpAndSettle();

        string[] allIds =
        [
            "r22-chip",
            "r22-select",
            "r22-slider",
            "r22-taginput",
            "r22-colorpicker",
            "r22-tabs",
            "r22-accordion",
            "r22-expander",
        ];

        for (int i = 0; i < allIds.Length; i++)
        {
            string id = allIds[i];
            uint rootIdx = await ResolveStyledRootAsync(id);
            ColorToken painted = host.Controller.Arena.ActiveNodes[(int)rootIdx].Style.Background;
            Assert.Equal(ColorToken.FromHexRgba(disabledHex), painted);

            DiagnosticsEffectiveStyleInspection? report = await driver.InspectEffectiveStyleAsync(
                new UiTarget(UiTargetKind.Element, NodeIndex: rootIdx));
            Assert.NotNull(report);
            Assert.True(report!.ActiveConditions.HasFlag(StyleConditionFlags.Disabled), $"Expected Disabled on {id}");
            Assert.True(report.TryGetProperty("background", out DiagnosticsStylePropertyEntry? bg));
            Assert.Equal("#666666", bg!.EffectiveValue);
        }
    }

    private sealed class FocusedFilterChipScene : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f), Padding = Edges.All(12f) });
            if (!b.TryGetChild(selfId, 1u, 1u, out FilterChip? chip, out ComponentId chipId))
            {
                chip = new FilterChip { Label = "Active", TestId = "r16-chip" };
                chipId = b.MountChild(selfId, 1u, 1u, chip);
            }

            b.RenderChild(chip, chipId, paramsChanged: true);
            b.CloseCol();
        }
    }

    private sealed class OversizedRawClassScene : RaviaComponent
    {
        private const uint BtnKey = 0x5215_0001u;
        private readonly string _rawClass;

        public OversizedRawClassScene(string rawClass) => _rawClass = rawClass;

        public override bool TryResolveSourceLocation(uint stableKey, out RaviaSourceLocation location)
        {
            if (stableKey == BtnKey)
            {
                location = new RaviaSourceLocation("OversizedRawClassScene.ravia", 1, 1, "Button", _rawClass);
                return true;
            }

            return base.TryResolveSourceLocation(stableKey, out location);
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) });
            Style btnStyle = FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(100f), Height = Dimension.Px(44f) };
            uint idx = b.OpenButton(in btnStyle, b.OwnerId.Value, BtnKey);
            b.SetTestId(idx, b.OwnerId.Value, BtnKey, "r15-btn");
            _ = b.Text(Style.Default, "Long"u8);
            b.CloseButton();
            b.CloseCol();
        }
    }

    private sealed class OuterParentWithMemoizedWrapperScene : RaviaComponent
    {
        private int _headerCount;

        public void SetHeaderCount(int count)
        {
            _headerCount = count;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f), GapRow = 6f });
            for (int i = 0; i < _headerCount; i++)
            {
                _ = b.Box(Style.Default with { Width = Dimension.Px(16f), Height = Dimension.Px(8f) });
            }

            if (!b.TryGetChild(selfId, 1u, 1u, out UnchangedControlsWrapper? wrapper, out ComponentId wrapperId))
            {
                wrapper = new UnchangedControlsWrapper();
                wrapperId = b.MountChild(selfId, 1u, 1u, wrapper);
            }

            b.RenderChild(wrapper, wrapperId, paramsChanged: false);
            b.CloseCol();
        }
    }

    private sealed class UnchangedControlsWrapper : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), GapRow = 6f });

            if (!b.TryGetChild(selfId, 1u, 1u, out Chip? chip, out ComponentId chipId))
            {
                chip = new Chip { Label = "Nested", TestId = "r3n-chip" };
                chipId = b.MountChild(selfId, 1u, 1u, chip);
            }

            b.RenderChild(chip, chipId, paramsChanged: false);

            if (!b.TryGetChild(selfId, 2u, 1u, out Slider? slider, out ComponentId sliderId))
            {
                slider = new Slider { TestId = "r3n-slider" };
                sliderId = b.MountChild(selfId, 2u, 1u, slider);
            }

            b.RenderChild(slider, sliderId, paramsChanged: false);

            if (!b.TryGetChild(selfId, 3u, 1u, out Select? select, out ComponentId selectId))
            {
                select = new Select { TestId = "r3n-select", Options = [new SelectOption("a", "Alpha")] };
                selectId = b.MountChild(selfId, 3u, 1u, select);
            }

            b.RenderChild(select, selectId, paramsChanged: false);

            if (!b.TryGetChild(selfId, 4u, 1u, out Expander? exp, out ComponentId expId))
            {
                exp = new Expander { Header = "NestedExp", TestId = "r3n-expander" };
                expId = b.MountChild(selfId, 4u, 1u, exp);
            }

            b.RenderChild(exp, expId, paramsChanged: false);

            b.CloseCol();
        }
    }

    private sealed class StyledPassthroughWrapperScene : RaviaComponent
    {
        private readonly StyleTargetId _wrapperTarget;

        public StyledPassthroughWrapperScene(StyleTargetId wrapperTarget) => _wrapperTarget = wrapperTarget;

        public override StyleTargetId StyleTarget => _wrapperTarget;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 1u, out PlainButtonChild? child, out ComponentId childId))
            {
                child = new PlainButtonChild();
                childId = b.MountChild(selfId, 1u, 1u, child);
            }

            b.RenderChild(child, childId, paramsChanged: false);
        }
    }

    private sealed class PlainButtonChild : RaviaComponent
    {
        private const uint BtnKey = 0x5042_0001u;

        public override bool TryResolveSourceLocation(uint stableKey, out RaviaSourceLocation location)
        {
            if (stableKey == BtnKey)
            {
                location = new RaviaSourceLocation("PlainButtonChild.ravia", 3, 5, "Button", string.Empty);
                return true;
            }

            return base.TryResolveSourceLocation(stableKey, out location);
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            Style btnStyle = FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(120f), Height = Dimension.Px(44f) };
            uint idx = b.OpenButton(in btnStyle, b.OwnerId.Value, BtnKey);
            b.SetTestId(idx, b.OwnerId.Value, BtnKey, "r3-passthrough-btn");
            _ = b.Text(Style.Default, "PlainBtn"u8);
            b.CloseButton();
        }
    }

    private sealed class R22StateProbeScene : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate s_noopClick = static _ => { };
        private readonly RaviaCallback _noopCallback;
        private bool _disabled;

        public R22StateProbeScene() => _noopCallback = new RaviaCallback(this, s_noopClick);

        public void SetAllDisabled(bool disabled)
        {
            _disabled = disabled;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f), Padding = Edges.All(16f), GapRow = 10f });

            if (!b.TryGetChild(selfId, 1u, 1u, out Chip? chip, out ComponentId chipId))
            {
                chip = new Chip { Label = "Tag", OnClick = _noopCallback, TestId = "r22-chip" };
                chipId = b.MountChild(selfId, 1u, 1u, chip);
            }

            bool chipChanged = chip.Disabled != _disabled;
            chip.Disabled = _disabled;
            b.RenderChild(chip, chipId, paramsChanged: chipChanged);

            if (!b.TryGetChild(selfId, 2u, 1u, out Select? sel, out ComponentId selId))
            {
                sel = new Select { TestId = "r22-select", Options = [new SelectOption("a", "Alpha")] };
                selId = b.MountChild(selfId, 2u, 1u, sel);
            }

            bool selChanged = sel.Disabled != _disabled;
            sel.Disabled = _disabled;
            b.RenderChild(sel, selId, paramsChanged: selChanged);

            if (!b.TryGetChild(selfId, 3u, 1u, out Slider? slider, out ComponentId sliderId))
            {
                slider = new Slider { TestId = "r22-slider" };
                sliderId = b.MountChild(selfId, 3u, 1u, slider);
            }

            bool sliderChanged = slider.Disabled != _disabled;
            slider.Disabled = _disabled;
            b.RenderChild(slider, sliderId, paramsChanged: sliderChanged);

            if (!b.TryGetChild(selfId, 4u, 1u, out TagInput? tagInput, out ComponentId tagId))
            {
                tagInput = new TagInput { TestId = "r22-taginput" };
                tagId = b.MountChild(selfId, 4u, 1u, tagInput);
            }

            bool tagChanged = tagInput.Disabled != _disabled;
            tagInput.Disabled = _disabled;
            b.RenderChild(tagInput, tagId, paramsChanged: tagChanged);

            if (!b.TryGetChild(selfId, 5u, 1u, out ColorPicker? picker, out ComponentId pickerId))
            {
                picker = new ColorPicker { Variant = ColorPickerVariant.Compact, TestId = "r22-colorpicker" };
                pickerId = b.MountChild(selfId, 5u, 1u, picker);
            }

            bool pickerChanged = picker.Disabled != _disabled;
            picker.Disabled = _disabled;
            b.RenderChild(picker, pickerId, paramsChanged: pickerChanged);

            if (!b.TryGetChild(selfId, 6u, 1u, out Tabs? tabs, out ComponentId tabsId))
            {
                tabs = new Tabs
                {
                    TestId = "r22-tabs",
                    Items = [new TabItem("t1", "One"), new TabItem("t2", "Two")],
                };
                tabsId = b.MountChild(selfId, 6u, 1u, tabs);
            }

            bool tabsChanged = tabs.Disabled != _disabled;
            tabs.Disabled = _disabled;
            b.RenderChild(tabs, tabsId, paramsChanged: tabsChanged);

            if (!b.TryGetChild(selfId, 7u, 1u, out AccordionItem? acc, out ComponentId accId))
            {
                acc = new AccordionItem { Key = "r22a", Header = "Item", TestId = "r22-accordion" };
                accId = b.MountChild(selfId, 7u, 1u, acc);
            }

            bool accChanged = acc.Disabled != _disabled;
            acc.Disabled = _disabled;
            b.RenderChild(acc, accId, paramsChanged: accChanged);

            if (!b.TryGetChild(selfId, 8u, 1u, out Expander? exp, out ComponentId expId))
            {
                exp = new Expander { Header = "Exp", TestId = "r22-expander" };
                expId = b.MountChild(selfId, 8u, 1u, exp);
            }

            bool expChanged = exp.Disabled != _disabled;
            exp.Disabled = _disabled;
            b.RenderChild(exp, expId, paramsChanged: expChanged);

            b.CloseCol();
        }
    }
}
