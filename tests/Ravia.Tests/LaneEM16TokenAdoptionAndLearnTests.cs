using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Ravia.Cli;
using Ravia.Cli.Commands;
using Ravia.Controls;
using Ravia.Diagnostics;
using Ravia.Host;
using Ravia.Samples.M16.LaneE;
using Ravia.Samples.M16.Shared;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Wave 9E Lane E (<c>E9b</c> / <c>M16h</c>) blocking verification suite covering <c>E9b-MF1</c>–<c>E9b-MF8</c>:
/// generated non-color <c>@theme</c> tokens, three complete design systems (<c>Default</c>/<c>Glass</c>/<c>Compact</c>),
/// <c>T1</c> property-level oracle + focus retention + <c>0</c>-layout-solve palette swap + Web CSS emission,
/// <c>T8</c> absent-styles zero-overhead preservation, standalone <c>dotnet new raviastyled</c> template,
/// <c>ravia styles init</c> &amp; <c>ravia schema</c> CLI extensions, <see cref="LaneEShowcasePage"/> token parity
/// and <c>VisualLinter</c> zero-clip headroom, compile-checked Learn snippets, and <c>RAV090</c>–<c>RAV099</c> / LOC gates.
/// </summary>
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

    private const string OracleViewRazor = """
        @namespace E9bOracleApp
        @using Ravia.Controls

        <Col Class="w-full h-full p-4 gap-3">
            <Toolbar TestId="oracle-toolbar">
                <Button TestId="base-btn" OnClick="NoOp">Base</Button>
                <Button TestId="primary-btn" Variant="primary" OnClick="NoOp">Primary</Button>
                <Button TestId="local-px5-btn" Class="px-5" OnClick="NoOp">LocalPx5</Button>
            </Toolbar>
            <Panel TestId="oracle-panel">
                <StyleScope Name="editor">
                    <Button TestId="editor-primary-px5-btn" Variant="primary" Class="px-5" OnClick="NoOp">Apply</Button>
                </StyleScope>
                <Box TestId="surface-box" Class="surface rounded-xl">
                    <Text TestId="body-text">Body copy</Text>
                </Box>
                <Button TestId="clear-glass-border-btn" Class="backdrop-glass-none border-0" OnClick="NoOp">ClearGlass</Button>
                <Button TestId="clear-all-fx-btn" Class="backdrop-glass-none border-0 shadow-inner-none" OnClick="NoOp">ClearAll</Button>
                <Button TestId="unstyled-px5-btn" Unstyled="true" Class="px-5" OnClick="NoOp">Unstyled</Button>
                <Chip TestId="pill-chip" Variant="ChipVariant.Filled" StyleVariant="pill" Label="Pill" />
                <Slider TestId="accent-slider" Value="50" Min="0" Max="100" />
            </Panel>
        </Col>
        @code {
            private void NoOp() { }
        }
        """;

    // =========================================================================
    // E9b-MF1 (T1): Generated tokens, 3-system oracle, focus retention,
    //               0-layout-solve palette swap, RTL, emitWeb: true, 0 B GC
    // =========================================================================

    [Fact]
    public async Task E9b_MF1_GeneratedTokensThreeSystemsOracleFocusRetentionZeroLayoutPaletteSwapAndWebEmission()
    {
        // Append an RTL logical-edge rule to verify isRtl flipping in addition to the canonical §2.2 rules.
        string defaultRtlCss = CanonicalDefaultCss + "\nBox.rtl-box { padding-inline-start: 12px; }\n";
        string glassRtlCss = CanonicalGlassCss + "\nBox.rtl-box { padding-inline-start: 12px; }\n";
        string compactRtlCss = CanonicalCompactCss + "\nBox.rtl-box { padding-inline-start: 12px; }\n";

        // 1. Compile with emitWeb: true and assert clean RaviaWebDesignSystemCss.g.cs + 0 diagnostics.
        CompiledStyleAssembly webBuild = CompileInMemory(
            "E9bOracleWebApp",
            [("Controls.cs", OracleControlsSource.Replace("namespace E9bOracleApp;", "namespace E9bOracleWebApp;", StringComparison.Ordinal))],
            [
                ("/e9b/ravia.theme.css", CanonicalThemeCss),
                ("/e9b/Styles/Default.ravia.css", defaultRtlCss),
                ("/e9b/Styles/Glass.ravia.css", glassRtlCss),
                ("/e9b/Styles/Compact.ravia.css", compactRtlCss),
                ("/e9b/E9bOracleView.ravia", OracleViewRazor.Replace("@namespace E9bOracleApp", "@namespace E9bOracleWebApp", StringComparison.Ordinal)),
            ],
            emitWeb: true);
        using (webBuild)
        {
            Assert.Empty(webBuild.GeneratorErrors);
            Assert.True(webBuild.GeneratedFiles.TryGetValue("RaviaWebDesignSystemCss.g.cs", out string? webCss));
            Assert.Contains("surface", webCss!, StringComparison.Ordinal);
            Assert.Contains("pill", webCss!, StringComparison.Ordinal);
            Assert.Contains("thumb", webCss!, StringComparison.Ordinal);
        }

        // 2. Compile with emitWeb: false (native path) and verify tokens, oracle, focus, 0-layout palette swap & 0 B GC.
        using CompiledStyleAssembly nativeBuild = CompileInMemory(
            "E9bOracleApp",
            [("Controls.cs", OracleControlsSource)],
            [
                ("/e9b/ravia.theme.css", CanonicalThemeCss),
                ("/e9b/Styles/Default.ravia.css", defaultRtlCss),
                ("/e9b/Styles/Glass.ravia.css", glassRtlCss),
                ("/e9b/Styles/Compact.ravia.css", compactRtlCss),
                ("/e9b/E9bOracleView.ravia", OracleViewRazor),
            ],
            emitWeb: false);

        Assert.Empty(nativeBuild.GeneratorErrors);
        Assert.False(nativeBuild.GeneratedFiles.ContainsKey("RaviaWebDesignSystemCss.g.cs"));

        Assembly asm = nativeBuild.Assembly;
        Type themeTokensType = asm.GetType("E9bOracleApp.RaviaThemeTokens", throwOnError: true)!;
        Type styleTokensType = asm.GetType("E9bOracleApp.RaviaStyleTokens", throwOnError: true)!;
        Type providersType = asm.GetType("E9bOracleApp.RaviaStyleProviders", throwOnError: true)!;
        Type designSystemsType = asm.GetType("E9bOracleApp.DesignSystems", throwOnError: true)!;
        Type viewType = asm.GetType("E9bOracleApp.E9bOracleView", throwOnError: true)!;

        // Verify root @theme non-color tokens (§2.1 canonical table).
        Assert.Equal(8f, ReadTokenFloat(themeTokensType, "Spacing", "Control"));
        Assert.Equal(16f, ReadTokenFloat(themeTokensType, "Spacing", "Card"));
        Assert.Equal(8f, ReadTokenFloat(themeTokensType, "Spacing", "Toolbar"));
        Assert.Equal(8f, ReadTokenFloat(themeTokensType, "Radius", "Control"));
        Assert.Equal(12f, ReadTokenFloat(themeTokensType, "Radius", "Card"));
        Assert.Equal(14f, ReadTokenFloat(themeTokensType, "FontSize", "Body"));
        Assert.Equal(18f, ReadTokenFloat(themeTokensType, "FontSize", "Title"));

        // Verify per-system RaviaStyleTokens.{Default,Glass,Compact} (including re-resolved var(--spacing-control)).
        AssertSystemTokens(styleTokensType, "Default", 8f, 16f, 8f, 8f, 12f, 14f, 18f);
        AssertSystemTokens(styleTokensType, "Glass", 10f, 16f, 10f, 12f, 14f, 14f, 18f);
        AssertSystemTokens(styleTokensType, "Compact", 4f, 10f, 4f, 4f, 6f, 13f, 16f);

        // Verify RTL logical edge flipping via CreateDefault(1u, isRtl: true) vs LTR.
        MethodInfo createDefaultMethod = providersType.GetMethod("CreateDefault", [typeof(uint), typeof(bool)])!;
        var defaultLtr = (ImmutableStyleProvider)createDefaultMethod.Invoke(null, [1u, false])!;
        var defaultRtl = (ImmutableStyleProvider)createDefaultMethod.Invoke(null, [1u, true])!;
        StyleVariantId rtlBoxVariant = StyleVariantId.FromName("rtl-box");
        StyleTargetId boxTarget = StyleTargetId.ForPrimitive("Box");
        StyleScopeChain emptyScopes = StyleScopeChain.Empty;
        StyleOverride ltrBox = new ComponentStyleContext(defaultLtr, boxTarget, rtlBoxVariant, false, StyleConditionFlags.None, StyleBreakpointBucket.None, in emptyScopes)
            .ResolveRoot(StyleOverride.None, StyleOverride.None);
        StyleOverride rtlBox = new ComponentStyleContext(defaultRtl, boxTarget, rtlBoxVariant, false, StyleConditionFlags.None, StyleBreakpointBucket.None, in emptyScopes)
            .ResolveRoot(StyleOverride.None, StyleOverride.None);
        Style ltrStyle = Style.Default;
        ltrBox.ApplyTo(ref ltrStyle);
        Style rtlStyle = Style.Default;
        rtlBox.ApplyTo(ref rtlStyle);
        Assert.Equal(12f, ltrStyle.Padding.Left);
        Assert.Equal(0f, ltrStyle.Padding.Right);
        Assert.Equal(0f, rtlStyle.Padding.Left);
        Assert.Equal(12f, rtlStyle.Padding.Right);

        // Mount in RaviaTestHost with UseTheme + UseStyleProviders + UseDesignSystem(Glass) + UseColorScheme(Dark).
        var lightPalette = (ThemePalette)themeTokensType.GetProperty("Light")!.GetValue(null)!;
        var darkPalette = (ThemePalette)themeTokensType.GetProperty("Dark")!.GetValue(null)!;
        var pDefault = (ImmutableStyleProvider)providersType.GetProperty("Default")!.GetValue(null)!;
        var pGlass = (ImmutableStyleProvider)providersType.GetProperty("Glass")!.GetValue(null)!;
        var pCompact = (ImmutableStyleProvider)providersType.GetProperty("Compact")!.GetValue(null)!;
        var defaultId = (DesignSystemId)designSystemsType.GetProperty("Default")!.GetValue(null)!;
        var glassId = (DesignSystemId)designSystemsType.GetProperty("Glass")!.GetValue(null)!;
        var compactId = (DesignSystemId)designSystemsType.GetProperty("Compact")!.GetValue(null)!;

        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseTheme(light: lightPalette, dark: darkPalette)
            .UseStyleProviders(pDefault, pGlass, pCompact)
            .UseDesignSystem(glassId)
            .UseColorScheme(ColorScheme.Dark)
            .UseRoot<RaviaComponent>(_ => (RaviaComponent)Activator.CreateInstance(viewType)!);

        using RaviaTestHost host = RaviaTestHost.Create(
            builder,
            new RaviaTestHostOptions { LogicalWidth = 960f, LogicalHeight = 640f, DpiScale = 1f });

        await host.WaitForSettledAsync();

        // =====================================================================
        // Full 4-button style-resolution.md oracle under Glass:
        // =====================================================================
        ElementNode glassToolbar = FindNodeByKey(host, "oracle-toolbar");
        Assert.Equal(10f, glassToolbar.Style.GapColumn);
        Assert.Equal(14f, FindNodeByKey(host, "body-text").Style.FontSize);

        ColorToken brandToken = ColorToken.FromThemeSlot(24);
        ColorToken contentToken = ColorToken.FromThemeSlot(25);
        ColorToken onBrandToken = ColorToken.FromThemeSlot(26);
        ColorToken glassBg = ColorToken.FromHexRgba(0xFFFFFF20u);

        UiElementRef glassBaseRef = FindRefByKey(host, "base-btn");
        UiElementRef glassPrimaryRef = FindRefByKey(host, "primary-btn");
        UiElementRef glassLocalPx5Ref = FindRefByKey(host, "local-px5-btn");
        UiElementRef glassEditorRef = FindRefByKey(host, "editor-primary-px5-btn");
        UiElementRef glassSurfaceRef = FindRefByKey(host, "surface-box");

        ElementNode glassBase = host.Arena.ActiveNodes[(int)glassBaseRef.NodeIndex];
        ElementNode glassPrimary = host.Arena.ActiveNodes[(int)glassPrimaryRef.NodeIndex];
        ElementNode glassLocalPx5 = host.Arena.ActiveNodes[(int)glassLocalPx5Ref.NodeIndex];
        ElementNode glassEditorBtn = host.Arena.ActiveNodes[(int)glassEditorRef.NodeIndex];
        ElementNode surfaceBox = host.Arena.ActiveNodes[(int)glassSurfaceRef.NodeIndex];

        // All 4 Glass buttons carry backdrop-glass, min-width: 96px, rounded-xl (14px);
        // base buttons use --color-content (slot 25) and primary buttons use WCAG AA --color-on-brand (slot 26)
        Assert.True(HasNodeBackdropGlass(host.Arena, glassBaseRef.NodeIndex));
        Assert.True(HasNodeBackdropGlass(host.Arena, glassPrimaryRef.NodeIndex));
        Assert.True(HasNodeBackdropGlass(host.Arena, glassLocalPx5Ref.NodeIndex));
        Assert.True(HasNodeBackdropGlass(host.Arena, glassEditorRef.NodeIndex));
        Assert.True(HasNodeBackdropGlass(host.Arena, glassSurfaceRef.NodeIndex));

        Assert.Equal(Dimension.Px(96f), glassBase.Style.MinWidth);
        Assert.Equal(Dimension.Px(96f), glassPrimary.Style.MinWidth);
        Assert.Equal(Dimension.Px(96f), glassLocalPx5.Style.MinWidth);
        Assert.Equal(Dimension.Px(96f), glassEditorBtn.Style.MinWidth);

        Assert.Equal(14f, glassBase.Style.BorderRadius.TopLeft);
        Assert.Equal(14f, glassPrimary.Style.BorderRadius.TopLeft);
        Assert.Equal(14f, glassLocalPx5.Style.BorderRadius.TopLeft);
        Assert.Equal(14f, glassEditorBtn.Style.BorderRadius.TopLeft);

        Assert.Equal(contentToken, glassBase.Style.TextColor);
        Assert.Equal(onBrandToken, glassPrimary.Style.TextColor);
        Assert.Equal(contentToken, glassLocalPx5.Style.TextColor);
        Assert.Equal(onBrandToken, glassEditorBtn.Style.TextColor);

        // Button 1 (base-btn / Cancel): padding 8/16, translucent glass bg
        Assert.Equal(8f, glassBase.Style.Padding.Top);
        Assert.Equal(16f, glassBase.Style.Padding.Left);
        Assert.Equal(16f, glassBase.Style.Padding.Right);
        Assert.Equal(glassBg, glassBase.Style.Background);

        // Button 2 (primary-btn / Save): padding 8/16, brand slot 24 bg
        Assert.Equal(8f, glassPrimary.Style.Padding.Top);
        Assert.Equal(16f, glassPrimary.Style.Padding.Left);
        Assert.Equal(16f, glassPrimary.Style.Padding.Right);
        Assert.Equal(brandToken, glassPrimary.Style.Background);

        // Button 3 (local-px5-btn / Settings): vertical 8, local horizontal 20, translucent glass bg
        Assert.Equal(8f, glassLocalPx5.Style.Padding.Top);
        Assert.Equal(20f, glassLocalPx5.Style.Padding.Left);
        Assert.Equal(20f, glassLocalPx5.Style.Padding.Right);
        Assert.Equal(glassBg, glassLocalPx5.Style.Background);

        // Button 4 (editor-primary-px5-btn / Apply): editor vertical 4, local horizontal 20, brand slot 24 bg
        Assert.Equal(4f, glassEditorBtn.Style.Padding.Top);
        Assert.Equal(20f, glassEditorBtn.Style.Padding.Left);
        Assert.Equal(20f, glassEditorBtn.Style.Padding.Right);
        Assert.Equal(brandToken, glassEditorBtn.Style.Background);

        // - Local backdrop-glass-none border-0 clears glass + border but keeps shadow-inner; + shadow-inner-none clears both!
        UiElementRef? clearGlassRef = await host.FindByKeyAsync("clear-glass-border-btn");
        Assert.NotNull(clearGlassRef);
        ElementNode clearGlassNode = host.Arena.ActiveNodes[(int)clearGlassRef!.NodeIndex];
        Assert.Equal(0f, clearGlassNode.Style.BorderWidth);
        Assert.False(HasNodeBackdropGlass(host.Arena, clearGlassRef.NodeIndex));
        Assert.True(host.Arena.GetNodeInnerShadows(clearGlassRef.NodeIndex).Length > 0);

        UiElementRef? clearAllRef = await host.FindByKeyAsync("clear-all-fx-btn");
        Assert.NotNull(clearAllRef);
        Assert.False(HasNodeBackdropGlass(host.Arena, clearAllRef!.NodeIndex));
        Assert.Equal(0, host.Arena.GetNodeInnerShadows(clearAllRef.NodeIndex).Length);

        // - Unstyled="true" Class="px-5": drops Glass backdrop/min-width, preserves local px-5 = 20px!
        UiElementRef? unstyledRef = await host.FindByKeyAsync("unstyled-px5-btn");
        Assert.NotNull(unstyledRef);
        ElementNode unstyledNode = host.Arena.ActiveNodes[(int)unstyledRef!.NodeIndex];
        Assert.Equal(20f, unstyledNode.Style.Padding.Left);
        Assert.Equal(20f, unstyledNode.Style.Padding.Right);
        Assert.False(HasNodeBackdropGlass(host.Arena, unstyledRef.NodeIndex));

        // - Chip.pill (StyleVariant="pill" preserving ChipVariant.Filled): border-radius = 999px
        ElementNode pillChip = FindNodeByKey(host, "pill-chip");
        Assert.Equal(999f, pillChip.Style.BorderRadius.TopLeft);

        // - Surface box under Glass: backdrop-glass active, border-width 1px, local rounded-xl (14px)
        Assert.Equal(1f, surfaceBox.Style.BorderWidth);
        Assert.Equal(14f, surfaceBox.Style.BorderRadius.TopLeft);

        // - Slider @part thumb carries bg-brand (slot 24)
        bool foundBrandSliderThumb = false;
        ReadOnlySpan<ElementNode> activeNodes = host.Arena.ActiveNodes;
        for (int i = 0; i < activeNodes.Length; i++)
        {
            if (activeNodes[i].Style.Background == brandToken &&
                activeNodes[i].Style.BorderRadius.TopLeft >= 999f)
            {
                foundBrandSliderThumb = true;
                break;
            }
        }

        Assert.True(foundBrandSliderThumb, "Expected Slider @part thumb to resolve @apply rounded-full bg-brand.");

        // Focus local-px5-btn under Glass via tap/focus, then switch Glass -> Compact and assert
        // focus retention + full 4-button Compact oracle + clearing of Glass backdrop-glass & min-width: 96px!
        await host.TapAsync(UiTarget.ByKey("local-px5-btn"));
        _ = host.PumpAndSettle();
        UiElementRef? px5Before = await host.FindByKeyAsync("local-px5-btn");
        Assert.NotNull(px5Before);
        Assert.True(px5Before!.IsFocused, "Expected local-px5-btn to be focused under Glass before switching.");

        Assert.True(host.Appearance!.SetDesignSystem(compactId));
        _ = host.PumpAndSettle();

        UiElementRef compactBaseRef = FindRefByKey(host, "base-btn");
        UiElementRef compactPrimaryRef = FindRefByKey(host, "primary-btn");
        UiElementRef px5After = FindRefByKey(host, "local-px5-btn");
        UiElementRef compactEditorRef = FindRefByKey(host, "editor-primary-px5-btn");
        UiElementRef compactSurfaceRef = FindRefByKey(host, "surface-box");

        ElementNode compactBase = host.Arena.ActiveNodes[(int)compactBaseRef.NodeIndex];
        ElementNode compactPrimary = host.Arena.ActiveNodes[(int)compactPrimaryRef.NodeIndex];
        ElementNode px5NodeAfter = host.Arena.ActiveNodes[(int)px5After.NodeIndex];
        ElementNode compactEditor = host.Arena.ActiveNodes[(int)compactEditorRef.NodeIndex];
        ElementNode compactSurface = host.Arena.ActiveNodes[(int)compactSurfaceRef.NodeIndex];

        // Glass-only backdrop-glass and min-width: 96px MUST be cleared on all 4 buttons and surface-box!
        Assert.False(HasNodeBackdropGlass(host.Arena, compactBaseRef.NodeIndex));
        Assert.False(HasNodeBackdropGlass(host.Arena, compactPrimaryRef.NodeIndex));
        Assert.False(HasNodeBackdropGlass(host.Arena, px5After.NodeIndex));
        Assert.False(HasNodeBackdropGlass(host.Arena, compactEditorRef.NodeIndex));
        Assert.False(HasNodeBackdropGlass(host.Arena, compactSurfaceRef.NodeIndex));

        Assert.NotEqual(Dimension.Px(96f), compactBase.Style.MinWidth);
        Assert.NotEqual(Dimension.Px(96f), compactPrimary.Style.MinWidth);
        Assert.NotEqual(Dimension.Px(96f), px5NodeAfter.Style.MinWidth);
        Assert.NotEqual(Dimension.Px(96f), compactEditor.Style.MinWidth);

        // Compact width: 120px, radius: 4px (--radius-control), text-color: slot 25 (base) / slot 26 (primary)
        Assert.Equal(Dimension.Px(120f), compactBase.Style.Width);
        Assert.Equal(Dimension.Px(120f), compactPrimary.Style.Width);
        Assert.Equal(Dimension.Px(120f), px5NodeAfter.Style.Width);
        Assert.Equal(Dimension.Px(120f), compactEditor.Style.Width);
        Assert.Equal(4f, compactBase.Style.BorderRadius.TopLeft);
        Assert.Equal(4f, compactPrimary.Style.BorderRadius.TopLeft);
        Assert.Equal(4f, px5NodeAfter.Style.BorderRadius.TopLeft);
        Assert.Equal(4f, compactEditor.Style.BorderRadius.TopLeft);
        Assert.Equal(contentToken, compactBase.Style.TextColor);
        Assert.Equal(onBrandToken, compactPrimary.Style.TextColor);
        Assert.Equal(contentToken, px5NodeAfter.Style.TextColor);
        Assert.Equal(onBrandToken, compactEditor.Style.TextColor);

        // Compact padding & background oracle across all 4 buttons
        Assert.Equal(4f, compactBase.Style.Padding.Top);
        Assert.Equal(8f, compactBase.Style.Padding.Left);
        Assert.Equal(8f, compactBase.Style.Padding.Right);
        Assert.NotEqual(brandToken, compactBase.Style.Background);
        Assert.NotEqual(glassBg, compactBase.Style.Background);

        Assert.Equal(4f, compactPrimary.Style.Padding.Top);
        Assert.Equal(8f, compactPrimary.Style.Padding.Left);
        Assert.Equal(8f, compactPrimary.Style.Padding.Right);
        Assert.Equal(brandToken, compactPrimary.Style.Background);

        Assert.Equal(4f, px5NodeAfter.Style.Padding.Top);
        Assert.Equal(20f, px5NodeAfter.Style.Padding.Left);
        Assert.Equal(20f, px5NodeAfter.Style.Padding.Right);
        Assert.True(px5After.IsFocused, "Expected focus to remain on local-px5-btn after Glass -> Compact switch.");
        Assert.Equal(px5Before.ComponentId, px5After.ComponentId);
        Assert.Equal(px5Before.StableKey, px5After.StableKey);

        Assert.Equal(2f, compactEditor.Style.Padding.Top);
        Assert.Equal(20f, compactEditor.Style.Padding.Left);
        Assert.Equal(20f, compactEditor.Style.Padding.Right);
        Assert.Equal(brandToken, compactEditor.Style.Background);

        // Compact surface-box: clears backdrop-glass, border-width: 0px, keeps local rounded-xl (14px) over Compact 6px
        Assert.Equal(0f, compactSurface.Style.BorderWidth);
        Assert.Equal(14f, compactSurface.Style.BorderRadius.TopLeft);

        ElementNode compactToolbar = FindNodeByKey(host, "oracle-toolbar");
        Assert.Equal(4f, compactToolbar.Style.GapColumn);
        ElementNode compactBody = FindNodeByKey(host, "body-text");
        Assert.Equal(13f, compactBody.Style.FontSize);

        // Dark -> Light palette swap must incur 0 additional layout solves (cached palette redraw).
        long layoutSolvesBefore = host.ComponentHost.StyleInvalidationStats.LayoutSolves;
        int cachedRedrawsBefore = host.Controller.CachedRedrawCount;
        Assert.True(host.Appearance.SetColorScheme(ColorScheme.Light));
        _ = host.PumpAndSettle();
        Assert.Equal(layoutSolvesBefore, host.ComponentHost.StyleInvalidationStats.LayoutSolves);
        Assert.Equal(cachedRedrawsBefore + 1, host.Controller.CachedRedrawCount);

        // =====================================================================
        // Switch Compact -> Default and verify full 4-button Default oracle:
        // =====================================================================
        Assert.True(host.Appearance.SetDesignSystem(defaultId));
        _ = host.PumpAndSettle();

        UiElementRef defBaseRef = FindRefByKey(host, "base-btn");
        UiElementRef defPrimaryRef = FindRefByKey(host, "primary-btn");
        UiElementRef defLocalPx5Ref = FindRefByKey(host, "local-px5-btn");
        UiElementRef defEditorRef = FindRefByKey(host, "editor-primary-px5-btn");
        UiElementRef defSurfaceRef = FindRefByKey(host, "surface-box");

        ElementNode defBase = host.Arena.ActiveNodes[(int)defBaseRef.NodeIndex];
        ElementNode defPrimary = host.Arena.ActiveNodes[(int)defPrimaryRef.NodeIndex];
        ElementNode defLocalPx5 = host.Arena.ActiveNodes[(int)defLocalPx5Ref.NodeIndex];
        ElementNode defEditor = host.Arena.ActiveNodes[(int)defEditorRef.NodeIndex];
        ElementNode defSurface = host.Arena.ActiveNodes[(int)defSurfaceRef.NodeIndex];

        Assert.Equal(8f, FindNodeByKey(host, "oracle-toolbar").Style.GapColumn);
        Assert.Equal(14f, FindNodeByKey(host, "body-text").Style.FontSize);
        Assert.False(HasNodeBackdropGlass(host.Arena, defBaseRef.NodeIndex));
        Assert.False(HasNodeBackdropGlass(host.Arena, defSurfaceRef.NodeIndex));

        // Compact width: 120px and Glass min-width: 96px both cleared under Default; radius = 8px (--radius-control)
        Assert.NotEqual(Dimension.Px(120f), defBase.Style.Width);
        Assert.NotEqual(Dimension.Px(96f), defBase.Style.MinWidth);
        Assert.Equal(8f, defBase.Style.BorderRadius.TopLeft);
        Assert.Equal(8f, defPrimary.Style.BorderRadius.TopLeft);
        Assert.Equal(8f, defLocalPx5.Style.BorderRadius.TopLeft);
        Assert.Equal(8f, defEditor.Style.BorderRadius.TopLeft);
        Assert.Equal(contentToken, defBase.Style.TextColor);
        Assert.Equal(onBrandToken, defPrimary.Style.TextColor);
        Assert.Equal(contentToken, defLocalPx5.Style.TextColor);
        Assert.Equal(onBrandToken, defEditor.Style.TextColor);

        Assert.Equal(8f, defBase.Style.Padding.Top);
        Assert.Equal(16f, defBase.Style.Padding.Left);
        Assert.Equal(8f, defPrimary.Style.Padding.Top);
        Assert.Equal(16f, defPrimary.Style.Padding.Left);
        Assert.Equal(brandToken, defPrimary.Style.Background);
        Assert.Equal(8f, defLocalPx5.Style.Padding.Top);
        Assert.Equal(20f, defLocalPx5.Style.Padding.Left);
        Assert.Equal(6f, defEditor.Style.Padding.Top);
        Assert.Equal(20f, defEditor.Style.Padding.Left);
        Assert.Equal(brandToken, defEditor.Style.Background);
        Assert.Equal(1f, defSurface.Style.BorderWidth);
        Assert.Equal(14f, defSurface.Style.BorderRadius.TopLeft);

        // Steady-state 0 B GC across repeated frames and live system switches!
        host.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 20, label: "E9bMF1SteadyState");
        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                _ = host.Appearance.SetDesignSystem(glassId);
                _ = host.StepFrame();
                _ = host.Appearance.SetDesignSystem(compactId);
                _ = host.StepFrame();
            },
            warmupIterations: 3,
            measuredIterations: 12,
            label: "E9bMF1SystemSwitchZeroGc");
    }

    // =========================================================================
    // E9b-MF2 (T8): Absent styles preserve existing applications
    // =========================================================================

    [Fact]
    public void E9b_MF2_AbsentStylesPreserveExistingApplications()
    {
        const string simpleRazor = """
            @namespace UnstyledApp
            <Col Class="p-4 gap-2">
                <Button Class="px-4 py-2">Hello</Button>
                <Text>Plain text</Text>
            </Col>
            """;

        // (a) 0 Styles/*.ravia.css and 0 ravia.theme.* -> 0 M16 generated trees, zero-style .ravia.g.cs fast path, 0 B GC.
        using (CompiledStyleAssembly unstyled = CompileInMemory(
            "UnstyledApp",
            [],
            [("/unstyled/SimpleView.ravia", simpleRazor)],
            emitWeb: true))
        {
            Assert.Empty(unstyled.GeneratorErrors);
            Assert.False(unstyled.GeneratedFiles.ContainsKey("RaviaStyleProviders.g.cs"));
            Assert.False(unstyled.GeneratedFiles.ContainsKey("RaviaStyleManifest.g.cs"));
            Assert.False(unstyled.GeneratedFiles.ContainsKey("RaviaStyleSelectors.g.cs"));
            Assert.False(unstyled.GeneratedFiles.ContainsKey("RaviaThemeTokens.g.cs"));
            Assert.False(unstyled.GeneratedFiles.ContainsKey("RaviaWebDesignSystemCss.g.cs"));

            string generatedRazor = unstyled.GeneratedFiles.First(static kv => kv.Key.EndsWith("SimpleView.ravia.g.cs", StringComparison.Ordinal)).Value;
            Assert.DoesNotContain("GetComponentStyle", generatedRazor, StringComparison.Ordinal);
            Assert.DoesNotContain("ComponentStyleContext", generatedRazor, StringComparison.Ordinal);

            Type viewType = unstyled.Assembly.GetType("UnstyledApp.SimpleView", throwOnError: true)!;
            using RaviaTestHost<RaviaComponent> host = RaviaTestHost.Create(
                (RaviaComponent)Activator.CreateInstance(viewType)!,
                new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 400f });
            _ = host.PumpAndSettle();
            host.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 20, label: "E9bMF2UnstyledFastPath");
        }

        // (b) Existing ravia.theme.css with custom colors only (0 Styles/*.ravia.css):
        //     emits RaviaThemeTokens.g.cs with [assembly: RaviaThemeTokensAttribute], zero M16 style trees, zero-style fast path.
        const string colorOnlyTheme = """
            @theme { --color-brand: #0D9488; }
            @theme dark { --color-brand: #2DD4BF; }
            """;
        using (CompiledStyleAssembly colorOnly = CompileInMemory(
            "UnstyledApp",
            [],
            [
                ("/coloronly/ravia.theme.css", colorOnlyTheme),
                ("/coloronly/SimpleView.ravia", simpleRazor),
            ],
            emitWeb: true))
        {
            Assert.Empty(colorOnly.GeneratorErrors);
            Assert.True(colorOnly.GeneratedFiles.TryGetValue("RaviaThemeTokens.g.cs", out string? themeSource));
            Assert.Contains("RaviaThemeTokensAttribute", themeSource!, StringComparison.Ordinal);
            Assert.False(colorOnly.GeneratedFiles.ContainsKey("RaviaStyleProviders.g.cs"));
            Assert.False(colorOnly.GeneratedFiles.ContainsKey("RaviaStyleManifest.g.cs"));
            Assert.False(colorOnly.GeneratedFiles.ContainsKey("RaviaStyleSelectors.g.cs"));
            Assert.False(colorOnly.GeneratedFiles.ContainsKey("RaviaWebDesignSystemCss.g.cs"));
            string generatedRazor = colorOnly.GeneratedFiles.First(static kv => kv.Key.EndsWith("SimpleView.ravia.g.cs", StringComparison.Ordinal)).Value;
            Assert.DoesNotContain("GetComponentStyle", generatedRazor, StringComparison.Ordinal);
        }

        // (c) Non-color-only ravia.theme.css (0 colors, 0 Styles/*.ravia.css):
        //     emits Spacing/Radius/FontSize and MUST NOT emit [assembly: RaviaThemeTokensAttribute].
        const string nonColorOnlyTheme = """
            @theme {
                --spacing-control: 8px;
                --radius-card: 12px;
                --font-size-body: 14px;
            }
            """;
        using (CompiledStyleAssembly nonColorOnly = CompileInMemory(
            "UnstyledApp",
            [],
            [
                ("/noncolor/ravia.theme.css", nonColorOnlyTheme),
                ("/noncolor/SimpleView.ravia", simpleRazor),
            ],
            emitWeb: false))
        {
            Assert.Empty(nonColorOnly.GeneratorErrors);
            Assert.True(nonColorOnly.GeneratedFiles.TryGetValue("RaviaThemeTokens.g.cs", out string? themeSource));
            Assert.Contains("public static partial class Spacing", themeSource!, StringComparison.Ordinal);
            Assert.Contains("public static partial class Radius", themeSource!, StringComparison.Ordinal);
            Assert.Contains("public static partial class FontSize", themeSource!, StringComparison.Ordinal);
            Assert.DoesNotContain("RaviaThemeTokensAttribute", themeSource!, StringComparison.Ordinal);
            Assert.False(nonColorOnly.GeneratedFiles.ContainsKey("RaviaStyleProviders.g.cs"));
        }

        // (d) Untouched ravia-app starter across RaviaStarterApp/, Split/, and Web/.
        string repoRoot = FindRepoRoot();
        string raviaAppRoot = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-app");
        foreach (string sub in new[] { "RaviaStarterApp", "Split", "Web" })
        {
            string dir = Path.Combine(raviaAppRoot, sub);
            Assert.True(Directory.Exists(dir), $"Expected template directory '{dir}'.");
            Assert.Empty(Directory.GetDirectories(dir, "Styles", SearchOption.AllDirectories));
            Assert.Empty(Directory.GetFiles(dir, "ravia.theme.*", SearchOption.AllDirectories));
            Assert.Empty(Directory.GetFiles(dir, "*.ravia.css", SearchOption.AllDirectories));
        }
    }

    // =========================================================================
    // E9b-MF3: Standalone dotnet new raviastyled template (hyphenated multi-TFM
    //          + Release build + DesignSystemTests + --desktop-only)
    // =========================================================================

    [Fact]
    public void E9b_MF3_StandaloneTemplate_RaviaStyled_MultiTfmHyphenatedAndDesktopOnly()
    {
        string repoRoot = FindRepoRoot();
        string templateRoot = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-styled");
        string templateJsonPath = Path.Combine(templateRoot, ".template.config", "template.json");
        Assert.True(File.Exists(templateJsonPath));

        using (JsonDocument tplDoc = JsonDocument.Parse(File.ReadAllText(templateJsonPath)))
        {
            JsonElement symbols = tplDoc.RootElement.GetProperty("symbols");
            Assert.Equal("0.1.0-alpha.6", symbols.GetProperty("ravia-version").GetProperty("defaultValue").GetString());
            Assert.Equal("__RAVIA_SAFE_NAMESPACE__", symbols.GetProperty("safeNamespaceName").GetProperty("replaces").GetString());
        }

        // Zero Microsoft.Maui.Controls anywhere under content/ravia-styled/
        foreach (string file in Directory.GetFiles(templateRoot, "*", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain("Microsoft.Maui.Controls", File.ReadAllText(file), StringComparison.OrdinalIgnoreCase);
        }

        string tempRoot = Path.Combine(GetCanonicalTempRoot(), "ravia-e9b-tpl-" + Guid.NewGuid().ToString("N"));
        string hiveDir = Path.Combine(tempRoot, "hive");
        string multiDir = Path.Combine(tempRoot, "My-Styled-App");
        string desktopDir = Path.Combine(tempRoot, "StyledDesktop");
        try
        {
            Directory.CreateDirectory(hiveDir);

            // Hermetic NuGet.Config inside tempRoot so dead machine-level feeds (e.g. localhost:5556) cannot stall restore.
            File.WriteAllText(
                Path.Combine(tempRoot, "NuGet.Config"),
                """
                <?xml version="1.0" encoding="utf-8"?>
                <configuration>
                  <packageSources>
                    <clear />
                    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
                  </packageSources>
                </configuration>
                """);

            RunDotnet(repoRoot, $"new install \"{templateRoot}\" --debug:custom-hive \"{hiveDir}\"");

            // 1. Default multi-TFM with hyphenated name: My-Styled-App -> safe namespace My_Styled_App
            RunDotnet(
                repoRoot,
                $"new raviastyled -n My-Styled-App --ravia-repo \"{repoRoot}\" -o \"{multiDir}\" --debug:custom-hive \"{hiveDir}\"");

            string appCs = File.ReadAllText(Path.Combine(multiDir, "My-Styled-App", "App.cs"));
            string mainView = File.ReadAllText(Path.Combine(multiDir, "My-Styled-App", "MainView.ravia"));
            string appCsproj = File.ReadAllText(Path.Combine(multiDir, "My-Styled-App", "My-Styled-App.csproj"));
            Assert.Contains("namespace My_Styled_App;", appCs, StringComparison.Ordinal);
            Assert.Contains("@namespace My_Styled_App", mainView, StringComparison.Ordinal);
            Assert.Contains("<RootNamespace>My_Styled_App</RootNamespace>", appCsproj, StringComparison.Ordinal);

            // Release build (PublishAot=false to stay fast & parallel-safe while verifying Release codegen + 0 warnings)
            RunDotnet(
                multiDir,
                $"build \"{Path.Combine(multiDir, "My-Styled-App", "My-Styled-App.csproj")}\" -c Release -p:RaviaTargets=desktop -p:PublishAot=false -p:TreatWarningsAsErrors=true -p:NuGetAudit=false -nr:false");

            // Run scaffolded DesignSystemTests (verifies UseTheme + ColorScheme.System slot swaps, 3 systems, px-5, 0 B GC)
            RunDotnet(
                multiDir,
                $"test \"{Path.Combine(multiDir, "My-Styled-App.Tests", "My-Styled-App.Tests.csproj")}\" -p:RaviaTargets=desktop -p:NuGetAudit=false -nr:false");

            // 2. --desktop-only instantiation
            RunDotnet(
                repoRoot,
                $"new raviastyled -n StyledDesktop --desktop-only --ravia-repo \"{repoRoot}\" -o \"{desktopDir}\" --debug:custom-hive \"{hiveDir}\"");

            string desktopCsproj = File.ReadAllText(Path.Combine(desktopDir, "StyledDesktop", "StyledDesktop.csproj"));
            Assert.Contains("<TargetFramework>net11.0</TargetFramework>", desktopCsproj, StringComparison.Ordinal);
            Assert.DoesNotContain("net11.0-ios", desktopCsproj, StringComparison.Ordinal);
            Assert.DoesNotContain("net11.0-android", desktopCsproj, StringComparison.Ordinal);

            RunDotnet(
                desktopDir,
                $"test \"{Path.Combine(desktopDir, "StyledDesktop.Tests", "StyledDesktop.Tests.csproj")}\" -p:NuGetAudit=false -nr:false");
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    // =========================================================================
    // E9b-MF4: ravia styles init safety guards & AddFeatureCatalog preservation
    // =========================================================================

    [Fact]
    public async Task E9b_MF4_CliStylesInit_ScaffoldsSafetyGuardsAndPreservesAddFeatureCatalog()
    {
        Assert.Equal(17, AddFeatureCatalog.All.Count);

        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia-e9b-styles-cli-" + Guid.NewGuid().ToString("N"));
        try
        {
            // 1. Single-project app where App.cs namespace differs from <RootNamespace> + companion .Web project!
            string appDir = Path.Combine(tempRoot, "AcmeApp");
            string webDir = Path.Combine(tempRoot, "AcmeApp.Web");
            Directory.CreateDirectory(appDir);
            Directory.CreateDirectory(webDir);

            string appCsprojPath = Path.Combine(appDir, "AcmeApp.csproj");
            File.WriteAllText(appCsprojPath, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>Acme.CustomRoot</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(webDir, "AcmeApp.Web.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk.WebAssembly">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            string appCsPath = Path.Combine(appDir, "App.cs");
            const string initialAppCs = """
                using Ravia;

                namespace Acme.Bootstrap;

                public sealed class MainRoot : RaviaComponent
                {
                    public override void Render(scoped ref FrameBuilder b) { }
                }

                public static class App
                {
                    public static void Configure(RaviaAppBuilder builder)
                    {
                        builder
                            .UseWindowTitle("Acme")
                            .UseRoot<MainRoot>();
                    }
                }
                """;
            File.WriteAllText(appCsPath, initialAppCs);

            // Dry-run JSON via top-level RaviaCliApp router ("styles" dispatch): exit 0, valid StylesInitReport, zero files written!
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            int dryCode = await RaviaCliApp.RunAsync(
                ["styles", "init", "--project", appDir, "--dry-run", "--json"],
                stdout,
                stderr);
            Assert.Equal(0, dryCode);
            Assert.Empty(stderr.ToString());
            Assert.False(File.Exists(Path.Combine(appDir, "ravia.theme.css")));
            Assert.False(Directory.Exists(Path.Combine(appDir, "Styles")));
            Assert.Equal(initialAppCs, File.ReadAllText(appCsPath));

            using (JsonDocument dryDoc = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.Equal("1.0", dryDoc.RootElement.GetProperty("schemaVersion").GetString());
                Assert.True(dryDoc.RootElement.GetProperty("dryRun").GetBoolean());
                Assert.True(dryDoc.RootElement.GetProperty("modified").GetBoolean());
                Assert.Equal(5, dryDoc.RootElement.GetProperty("files").GetArrayLength());
            }

            // Real run JSON: creates files, wires App.cs with global::Acme.CustomRoot.* qualification + sibling .Web note!
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            int realCode = await StylesCommand.RunAsync(
                ["init", "--project", appDir, "--json"],
                stdout,
                stderr,
                workingDirectory: tempRoot);
            Assert.Equal(0, realCode);
            Assert.Empty(stderr.ToString());
            Assert.True(File.Exists(Path.Combine(appDir, "ravia.theme.css")));
            Assert.True(File.Exists(Path.Combine(appDir, "Styles", "Default.ravia.css")));
            Assert.True(File.Exists(Path.Combine(appDir, "Styles", "Glass.ravia.css")));
            Assert.True(File.Exists(Path.Combine(appDir, "Styles", "Compact.ravia.css")));

            string wiredAppCs = File.ReadAllText(appCsPath);
            Assert.Contains("global::Acme.CustomRoot.RaviaThemeTokens.Light", wiredAppCs, StringComparison.Ordinal);
            Assert.Contains("global::Acme.CustomRoot.RaviaStyleProviders.Default", wiredAppCs, StringComparison.Ordinal);
            Assert.Contains("global::Acme.CustomRoot.DesignSystems.Glass", wiredAppCs, StringComparison.Ordinal);

            using (JsonDocument realDoc = JsonDocument.Parse(stdout.ToString()))
            {
                string notesText = realDoc.RootElement.GetProperty("notes").GetRawText();
                Assert.Contains("AcmeApp.Web.csproj", notesText, StringComparison.Ordinal);
            }

            // Compile the scaffolded files + wired App.cs via Roslyn to prove 0 errors / 0 RAV094 / 0 RAV096!
            using (CompiledStyleAssembly compiled = CompileInMemory(
                "Acme.CustomRoot",
                [("App.cs", wiredAppCs)],
                [
                    ("/acme/ravia.theme.css", File.ReadAllText(Path.Combine(appDir, "ravia.theme.css"))),
                    ("/acme/Styles/Default.ravia.css", File.ReadAllText(Path.Combine(appDir, "Styles", "Default.ravia.css"))),
                    ("/acme/Styles/Glass.ravia.css", File.ReadAllText(Path.Combine(appDir, "Styles", "Glass.ravia.css"))),
                    ("/acme/Styles/Compact.ravia.css", File.ReadAllText(Path.Combine(appDir, "Styles", "Compact.ravia.css"))),
                ],
                emitWeb: false))
            {
                Assert.Empty(compiled.GeneratorErrors);
            }

            // Conflict guard: re-run without --force -> exit 2, zero mutation!
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            int conflictCode = await StylesCommand.RunAsync(
                ["init", "--project", appDir],
                stdout,
                stderr,
                workingDirectory: tempRoot);
            Assert.Equal(2, conflictCode);
            Assert.Contains("--force", stderr.ToString(), StringComparison.Ordinal);

            // 2. Existing ravia.theme.json guard + existing UseTheme(...) guard + --systems glass subset guard.
            string guardDir = Path.Combine(tempRoot, "GuardApp");
            Directory.CreateDirectory(guardDir);
            File.WriteAllText(Path.Combine(guardDir, "GuardApp.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                </Project>
                """);
            string themeJsonPath = Path.Combine(guardDir, "ravia.theme.json");
            const string themeJsonContent = "{ \"colors\": { \"accent-custom\": { \"light\": \"#112233\", \"dark\": \"#445566\" } } }";
            File.WriteAllText(themeJsonPath, themeJsonContent);

            string guardAppCsPath = Path.Combine(guardDir, "App.cs");
            File.WriteAllText(guardAppCsPath, """
                using Ravia;

                namespace GuardApp;

                public static class App
                {
                    public static void Configure(RaviaAppBuilder builder)
                    {
                        builder
                            .UseTheme(light: ThemePalettes.Light, dark: ThemePalettes.Dark);
                    }
                }
                """);

            // Without --force -> exit 2 with migration guidance
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            int jsonGuardCode = await StylesCommand.RunAsync(
                ["init", "--project", guardDir, "--systems", "glass"],
                stdout,
                stderr,
                workingDirectory: tempRoot);
            Assert.Equal(2, jsonGuardCode);
            Assert.Contains("ravia.theme.json", stderr.ToString(), StringComparison.Ordinal);
            Assert.Contains("RAV034", stderr.ToString(), StringComparison.Ordinal);

            // With --force + --systems glass -> exit 0, keeps ravia.theme.json untouched, preserves existing UseTheme,
            // registers RaviaStyleProviders.Default alongside Glass, sets DesignSystems.Glass, emits RAV034 & RAV096 notes!
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            int forcedCode = await StylesCommand.RunAsync(
                ["init", "--project", guardDir, "--systems", "glass", "--force", "--json"],
                stdout,
                stderr,
                workingDirectory: tempRoot);
            Assert.Equal(0, forcedCode);
            Assert.Equal(themeJsonContent, File.ReadAllText(themeJsonPath));

            string guardAppCsAfter = File.ReadAllText(guardAppCsPath);
            Assert.Single(Regex.Matches(guardAppCsAfter, @"\.UseTheme\("));
            Assert.Contains("UseStyleProviders(RaviaStyleProviders.Default, RaviaStyleProviders.Glass)", guardAppCsAfter, StringComparison.Ordinal);
            Assert.Contains("UseDesignSystem(DesignSystems.Glass)", guardAppCsAfter, StringComparison.Ordinal);

            using (JsonDocument forceDoc = JsonDocument.Parse(stdout.ToString()))
            {
                string notesText = forceDoc.RootElement.GetProperty("notes").GetRawText();
                Assert.Contains("RAV034", notesText, StringComparison.Ordinal);
                Assert.Contains("RAV096", notesText, StringComparison.Ordinal);
                Assert.Contains("Preserved existing UseTheme", notesText, StringComparison.Ordinal);
            }

            // 3. Regression: commented // builder.UseTheme(...), verbatim @"C:\App\}" inside Configure,
            //    existing UseColorScheme(ColorScheme.Dark) preservation, and ReadRootNamespace MSBuild/digit handling.
            string trickyDir = Path.Combine(tempRoot, "1st.2nd-App");
            Directory.CreateDirectory(trickyDir);
            string trickyCsproj = Path.Combine(trickyDir, "1st.2nd-App.csproj");
            File.WriteAllText(trickyCsproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>$(MSBuildProjectName)</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);
            Assert.Equal("_1st._2nd_App", AddCommand.ReadRootNamespace(trickyCsproj));

            string trickyAppCs = Path.Combine(trickyDir, "App.cs");
            File.WriteAllText(trickyAppCs, """
                using Ravia;

                namespace _1st._2nd_App;

                public static class App
                {
                    public static void Configure(RaviaAppBuilder builder)
                    {
                        // builder.UseTheme(light: ThemePalettes.Light, dark: ThemePalettes.Dark);
                        string? env = null;
                        string pathHint = @"C:\App\}";
                        string multi = $@"Title {env ?? "Dev"}
                }}";
                        string falseHint = $"Hint {env ?? ".UseTheme("}";
                        _ = (pathHint, multi, falseHint);
                        builder
                            .UseWindowTitle($"Acme {env ?? "}"}")
                            .UseColorScheme(ColorScheme.Dark);
                    }
                }
                """);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            int trickyCode = await StylesCommand.RunAsync(
                ["init", "--project", trickyDir, "--json"],
                stdout,
                stderr,
                workingDirectory: tempRoot);
            Assert.Equal(0, trickyCode);
            Assert.Empty(stderr.ToString());

            string trickyAfter = File.ReadAllText(trickyAppCs);
            // Resulting App.cs MUST parse as completely valid C# with zero syntax errors.
            SyntaxTree parsedAfter = CSharpSyntaxTree.ParseText(trickyAfter, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview));
            Assert.DoesNotContain(parsedAfter.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);

            // Commented UseTheme and interpolated ".UseTheme(" literal must NOT prevent real UseTheme injection;
            // verbatim @"C:\App\}", interpolated $"Acme {env ?? "}"}", and multiline $@"Title {env ?? "Dev"}\n}}" must NOT corrupt Configure().
            Assert.Contains("builder.UseTheme(light: RaviaThemeTokens.Light, dark: RaviaThemeTokens.Dark);", trickyAfter, StringComparison.Ordinal);
            Assert.Contains("builder.UseStyleProviders(RaviaStyleProviders.Default, RaviaStyleProviders.Glass, RaviaStyleProviders.Compact)", trickyAfter, StringComparison.Ordinal);
            // Existing UseColorScheme(ColorScheme.Dark) MUST be preserved without injecting a duplicate UseColorScheme(ColorScheme.System).
            Assert.Single(Regex.Matches(trickyAfter, @"\.UseColorScheme\("));
            Assert.DoesNotContain("UseColorScheme(ColorScheme.System)", trickyAfter, StringComparison.Ordinal);

            using (JsonDocument trickyDoc = JsonDocument.Parse(stdout.ToString()))
            {
                string notesText = trickyDoc.RootElement.GetProperty("notes").GetRawText();
                Assert.Contains("Preserved existing UseColorScheme", notesText, StringComparison.Ordinal);
            }
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    // =========================================================================
    // E9b-MF5: ravia schema solution-dir lookup & additive styling export
    // =========================================================================

    [Fact]
    public async Task E9b_MF5_CliSchema_SolutionDirLookupAndAdditiveStylingExport()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia-e9b-schema-" + Guid.NewGuid().ToString("N"));
        try
        {
            // (a) Unstyled project -> SchemaVersion == "1.0", styleProperties present, customThemeTokens & designSystems omitted.
            string unstyledDir = Path.Combine(tempRoot, "PlainApp");
            Directory.CreateDirectory(unstyledDir);
            File.WriteAllText(Path.Combine(unstyledDir, "PlainApp.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");

            var stdout = new StringWriter();
            var stderr = new StringWriter();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--format", "json", "--project", unstyledDir], stdout, stderr));
            Assert.Empty(stderr.ToString());

            using (JsonDocument plainDoc = JsonDocument.Parse(stdout.ToString()))
            {
                JsonElement root = plainDoc.RootElement;
                Assert.Equal("1.0", root.GetProperty("schemaVersion").GetString());
                Assert.Equal(49, root.GetProperty("styleProperties").GetArrayLength());
                string stylePropsText = root.GetProperty("styleProperties").GetRawText();
                Assert.Contains("\"padding-inline-start\"", stylePropsText, StringComparison.Ordinal);
                Assert.Contains("\"@apply:backdrop-glass\"", stylePropsText, StringComparison.Ordinal);
                Assert.False(root.TryGetProperty("customThemeTokens", out _));
                Assert.False(root.TryGetProperty("designSystems", out _));
            }

            // (b) Solution root directory (MyDesignApp/MyDesignApp.slnx -> MyDesignApp/MyDesignApp.csproj + ravia.theme.css + Styles/*)
            string slnDir = Path.Combine(tempRoot, "MyDesignApp");
            string projDir = Path.Combine(slnDir, "MyDesignApp");
            string stylesDir = Path.Combine(projDir, "Styles");
            Directory.CreateDirectory(stylesDir);

            File.WriteAllText(Path.Combine(slnDir, "MyDesignApp.slnx"), """
                <Solution>
                  <Project Path="MyDesignApp/MyDesignApp.csproj" />
                </Solution>
                """);
            File.WriteAllText(Path.Combine(projDir, "MyDesignApp.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            File.WriteAllText(Path.Combine(projDir, "ravia.theme.css"), CanonicalThemeCss);
            File.WriteAllText(Path.Combine(stylesDir, "Default.ravia.css"), StylesTemplates.DefaultSystemCss);
            File.WriteAllText(Path.Combine(stylesDir, "Glass.ravia.css"), StylesTemplates.GlassSystemCss);
            File.WriteAllText(Path.Combine(stylesDir, "Compact.ravia.css"), StylesTemplates.CompactSystemCss);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", slnDir, "--format", "json"], stdout, stderr));
            Assert.Empty(stderr.ToString());

            using (JsonDocument styledDoc = JsonDocument.Parse(stdout.ToString()))
            {
                JsonElement root = styledDoc.RootElement;
                Assert.Equal("1.0", root.GetProperty("schemaVersion").GetString());
                Assert.Equal(3, root.GetProperty("customThemeColors").GetArrayLength());
                Assert.Equal(7, root.GetProperty("customThemeTokens").GetArrayLength());
                JsonElement systems = root.GetProperty("designSystems");
                Assert.Equal(3, systems.GetArrayLength());

                string rawSystems = systems.GetRawText();
                Assert.Contains("\"normalizedName\": \"default\"", rawSystems, StringComparison.Ordinal);
                Assert.Contains("\"normalizedName\": \"glass\"", rawSystems, StringComparison.Ordinal);
                Assert.Contains("\"normalizedName\": \"compact\"", rawSystems, StringComparison.Ordinal);
                Assert.Contains("\"surface\"", rawSystems, StringComparison.Ordinal);
                Assert.Contains("\"editor\"", rawSystems, StringComparison.Ordinal);
                Assert.Contains("\"primary\"", rawSystems, StringComparison.Ordinal);
            }

            // Markdown export includes all 3 new headings
            stdout.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "all", "--project", slnDir, "--format", "markdown"], stdout, stderr));
            string md = stdout.ToString();
            Assert.Contains("## Stylesheet Properties", md, StringComparison.Ordinal);
            Assert.Contains("## Project Custom Theme Tokens", md, StringComparison.Ordinal);
            Assert.Contains("## Project Design Systems", md, StringComparison.Ordinal);

            // (c) Broken stylesheet: error-tolerant, never crashes!
            File.WriteAllText(Path.Combine(stylesDir, "Broken.ravia.css"), "Button { padding: ???; /* unterminated");
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", slnDir, "--format", "json"], stdout, stderr));
            Assert.Empty(stderr.ToString());
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    // =========================================================================
    // E9b-MF6: LaneEShowcasePage token parity, VisualLinter zero-clip, 0 B GC
    // =========================================================================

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

    // =========================================================================
    // E9b-MF7: Learn snippets dual-backend Native + Web compile & regions
    // =========================================================================

    [Fact]
    public void E9b_MF7_LearnSnippets_DualBackendNativeAndWebCompileAndRegions()
    {
        string repoRoot = FindRepoRoot();
        string snippetsDir = Path.Combine(repoRoot, "learn", "snippets", "Ravia.Learn.Snippets");
        string themePath = Path.Combine(snippetsDir, "ravia.theme.css");
        string defaultPath = Path.Combine(snippetsDir, "Styles", "Default.ravia.css");
        string glassPath = Path.Combine(snippetsDir, "Styles", "Glass.ravia.css");
        string compactPath = Path.Combine(snippetsDir, "Styles", "Compact.ravia.css");
        string razorPath = Path.Combine(snippetsDir, "M16StyledExample.ravia");
        string snippetsPath = Path.Combine(snippetsDir, "M16Snippets.cs");

        Assert.True(File.Exists(themePath));
        Assert.True(File.Exists(defaultPath));
        Assert.True(File.Exists(glassPath));
        Assert.True(File.Exists(compactPath));
        Assert.True(File.Exists(razorPath));
        Assert.True(File.Exists(snippetsPath));

        string snippetsSrc = File.ReadAllText(snippetsPath);
        Assert.Contains("RaviaThemeTokens", snippetsSrc, StringComparison.Ordinal);
        Assert.Contains("RaviaStyleTokens", snippetsSrc, StringComparison.Ordinal);
        Assert.Contains("DesignSystems", snippetsSrc, StringComparison.Ordinal);
        Assert.Contains("RaviaStyleProviders", snippetsSrc, StringComparison.Ordinal);
        Assert.Contains("RaviaStyleClasses", snippetsSrc, StringComparison.Ordinal);
        Assert.Contains("RaviaStyleTargets", snippetsSrc, StringComparison.Ordinal);
        Assert.Contains("EffectiveStyleInspector", snippetsSrc, StringComparison.Ordinal);
        Assert.Contains("#if DEBUG || RAVIA_DIAGNOSTICS", snippetsSrc, StringComparison.Ordinal);

        // Dual-backend Roslyn verification: both RaviaStyleProviders.g.cs AND RaviaWebDesignSystemCss.g.cs emit cleanly with 0 errors!
        using (CompiledStyleAssembly dual = CompileInMemory(
            "Ravia.Learn.Snippets",
            [("M16Snippets.cs", snippetsSrc)],
            [
                ("/snippets/ravia.theme.css", File.ReadAllText(themePath)),
                ("/snippets/Styles/Default.ravia.css", File.ReadAllText(defaultPath)),
                ("/snippets/Styles/Glass.ravia.css", File.ReadAllText(glassPath)),
                ("/snippets/Styles/Compact.ravia.css", File.ReadAllText(compactPath)),
                ("/snippets/M16StyledExample.ravia", File.ReadAllText(razorPath)),
            ],
            emitWeb: true))
        {
            Assert.Empty(dual.GeneratorErrors);
            Assert.True(dual.GeneratedFiles.ContainsKey("RaviaStyleProviders.g.cs"));
            Assert.True(dual.GeneratedFiles.ContainsKey("RaviaWebDesignSystemCss.g.cs"));
            Assert.True(dual.GeneratedFiles.ContainsKey("RaviaStyleSelectors.g.cs"));
        }

        // Verify every [!code-*] directive in global-styling-and-design-systems.md resolves to an existing file & #region!
        string docPath = Path.Combine(repoRoot, "learn", "src", "content", "docs", "styling", "global-styling-and-design-systems.md");
        Assert.True(File.Exists(docPath));
        string docDir = Path.GetDirectoryName(docPath)!;
        string docText = File.ReadAllText(docPath);

        MatchCollection directives = Regex.Matches(docText, @"\[!code-[a-z0-9_-]+\[[^\]]*\]\(([^)]+)\)\]");
        Assert.True(directives.Count >= 8, $"Expected >= 8 embedded code directives in {docPath}, found {directives.Count}.");

        foreach (Match m in directives)
        {
            string spec = m.Groups[1].Value.Trim();
            string[] parts = spec.Split('#', 2);
            string targetFile = Path.GetFullPath(Path.Combine(docDir, parts[0]));
            Assert.True(File.Exists(targetFile), $"Broken snippet link '{spec}' -> '{targetFile}'.");

            if (parts.Length == 2 && !string.IsNullOrWhiteSpace(parts[1]))
            {
                string regionName = parts[1].Trim();
                string content = File.ReadAllText(targetFile);
                Assert.Contains($"#region {regionName}", content, StringComparison.Ordinal);
                Assert.Contains("#endregion", content, StringComparison.Ordinal);
            }
        }
    }

    // =========================================================================
    // E9b-MF8: Learn RAV090-RAV099 docs, cross-links & <= 1,000 LOC budget
    // =========================================================================

    [Fact]
    public void E9b_MF8_LearnDiagnosticsCrossLinksAndLocBudget()
    {
        string repoRoot = FindRepoRoot();

        // 1. compiler-diagnostics.md documents RAV090-RAV099 (incl. RAV091 var(--color-*) and RAV098 disabled:).
        string diagDoc = File.ReadAllText(Path.Combine(repoRoot, "learn", "src", "content", "docs", "reference", "compiler-diagnostics.md"));
        for (int code = 90; code <= 99; code++)
        {
            Assert.Contains($"RAV0{code}", diagDoc, StringComparison.Ordinal);
        }

        Assert.Contains("var(--color-*)", diagDoc, StringComparison.Ordinal);
        Assert.Contains("disabled:", diagDoc, StringComparison.Ordinal);
        Assert.Contains("<Box Class=\"surface\" />", diagDoc, StringComparison.Ordinal);

        string stylingDoc = File.ReadAllText(Path.Combine(repoRoot, "learn", "src", "content", "docs", "styling", "global-styling-and-design-systems.md"));
        Assert.Contains("RaviaStyleSelectors", stylingDoc, StringComparison.Ordinal);
        Assert.Contains("[RaviaStyleTarget]", stylingDoc, StringComparison.Ordinal);
        Assert.Contains("Class=\"...\"", stylingDoc, StringComparison.Ordinal);

        // 2. Sidebar + cross-links in theming.md, theming-di-localization.md, templates-preview-cli.md.
        string astroConfig = File.ReadAllText(Path.Combine(repoRoot, "learn", "astro.config.mjs"));
        Assert.Contains("styling/global-styling-and-design-systems", astroConfig, StringComparison.Ordinal);

        string themingDoc = File.ReadAllText(Path.Combine(repoRoot, "learn", "src", "content", "docs", "styling", "theming.md"));
        Assert.Contains("global-styling-and-design-systems", themingDoc, StringComparison.Ordinal);

        string themingDiDoc = File.ReadAllText(Path.Combine(repoRoot, "learn", "src", "content", "docs", "fundamentals", "theming-di-localization.md"));
        Assert.Contains("global-styling-and-design-systems", themingDiDoc, StringComparison.Ordinal);
        Assert.Contains("RAV092", themingDiDoc, StringComparison.Ordinal);

        string templatesCliDoc = File.ReadAllText(Path.Combine(repoRoot, "learn", "src", "content", "docs", "fundamentals", "templates-preview-cli.md"));
        Assert.Contains("raviastyled", templatesCliDoc, StringComparison.Ordinal);
        Assert.Contains("ravia styles init", templatesCliDoc, StringComparison.Ordinal);

        // 3. Every added/modified non-test source file in E9b is strictly <= 1,000 LOC.
        string[] nonTestFiles =
        [
            "samples/Ravia.Samples.M16/LaneE/LaneEShowcasePage.cs",
            "samples/Ravia.Samples.M16/LaneE/LaneEShowcasePage.Providers.cs",
            "samples/Ravia.Samples.M16/LaneE/LaneEShowcasePage.Tokens.cs",
            "src/Ravia.Cli/Commands/StylesCommand.cs",
            "src/Ravia.Cli/Commands/StylesAppWiring.cs",
            "src/Ravia.Cli/Commands/StylesProjectConfig.cs",
            "src/Ravia.Cli/Commands/StylesTemplates.cs",
            "src/Ravia.Cli/Commands/SchemaExporter.Styling.cs",
            "src/Ravia.Cli/Commands/SchemaExporter.cs",
            "src/Ravia.Cli/Commands/SchemaDto.cs",
            "src/Ravia.Cli/Program.cs",
            "src/Ravia.Cli/Commands/AddCommand.Workspace.cs",
        ];

        for (int i = 0; i < nonTestFiles.Length; i++)
        {
            string abs = Path.Combine(repoRoot, nonTestFiles[i]);
            Assert.True(File.Exists(abs), $"Expected E9b source file '{abs}'.");
            int lineCount = File.ReadAllLines(abs).Length;
            Assert.True(lineCount <= 1000, $"File '{nonTestFiles[i]}' has {lineCount} lines (must be <= 1,000 LOC).");
        }
    }

    // =========================================================================
    // Round 1 Cross-Model Review Regression Tests (H7, M15, M16, M17, M18, M19, L7)
    // =========================================================================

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
    public async Task M15_CliStylesInitAndSchema_RespectExcludedStylesheetsAndCaseCollisions()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia-m15-" + Guid.NewGuid().ToString("N"));
        try
        {
            // (a) EnableDefaultRaviaStylesheetItems=false with no explicit includes:
            //     ravia styles init declines before writing ANY files, and ravia schema exports 0 designSystems.
            string disabledDir = Path.Combine(tempRoot, "DisabledStylesApp");
            Directory.CreateDirectory(disabledDir);
            string disabledCsproj = Path.Combine(disabledDir, "DisabledStylesApp.csproj");
            File.WriteAllText(disabledCsproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <EnableDefaultRaviaStylesheetItems>false</EnableDefaultRaviaStylesheetItems>
                  </PropertyGroup>
                </Project>
                """);
            string disabledAppCsPath = Path.Combine(disabledDir, "App.cs");
            const string disabledAppCs = """
                using Ravia;

                namespace DisabledStylesApp;

                public static class App
                {
                    public static void Configure(RaviaAppBuilder builder)
                    {
                        builder.UseWindowTitle("Disabled");
                    }
                }
                """;
            File.WriteAllText(disabledAppCsPath, disabledAppCs);

            var stdout = new StringWriter();
            var stderr = new StringWriter();
            int initCode = await StylesCommand.RunAsync(["init", "--project", disabledDir], stdout, stderr);
            Assert.Equal(2, initCode);
            Assert.Contains("EnableDefaultRaviaStylesheetItems", stderr.ToString(), StringComparison.Ordinal);
            Assert.False(File.Exists(Path.Combine(disabledDir, "ravia.theme.css")));
            Assert.False(Directory.Exists(Path.Combine(disabledDir, "Styles")));
            Assert.Equal(disabledAppCs, File.ReadAllText(disabledAppCsPath));

            // Even if stylesheets exist on disk, ravia schema respects EnableDefaultRaviaStylesheetItems=false!
            string disabledStylesDir = Path.Combine(disabledDir, "Styles");
            Directory.CreateDirectory(disabledStylesDir);
            File.WriteAllText(Path.Combine(disabledDir, "ravia.theme.css"), StylesTemplates.ThemeCss);
            File.WriteAllText(Path.Combine(disabledStylesDir, "Default.ravia.css"), StylesTemplates.DefaultSystemCss);
            File.WriteAllText(Path.Combine(disabledStylesDir, "Glass.ravia.css"), StylesTemplates.GlassSystemCss);
            File.WriteAllText(Path.Combine(disabledStylesDir, "Compact.ravia.css"), StylesTemplates.CompactSystemCss);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", disabledDir, "--format", "json"], stdout, stderr));
            Assert.Empty(stderr.ToString());
            using (JsonDocument disabledSchema = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.False(disabledSchema.RootElement.TryGetProperty("designSystems", out _));
            }

            // (b) EnableDefaultRaviaStylesheetItems=false + explicit <AdditionalFiles Include="Styles\Glass.ravia.css" />:
            //     ravia schema exports ONLY Glass, and ravia styles init --systems glass --force succeeds!
            File.WriteAllText(disabledCsproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <EnableDefaultRaviaStylesheetItems>false</EnableDefaultRaviaStylesheetItems>
                  </PropertyGroup>
                  <ItemGroup>
                    <AdditionalFiles Include="Styles\Glass.ravia.css" />
                  </ItemGroup>
                </Project>
                """);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", disabledDir, "--format", "json"], stdout, stderr));
            using (JsonDocument explicitSchema = JsonDocument.Parse(stdout.ToString()))
            {
                JsonElement systems = explicitSchema.RootElement.GetProperty("designSystems");
                Assert.Equal(1, systems.GetArrayLength());
                Assert.Equal("glass", systems[0].GetProperty("normalizedName").GetString());
            }

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await StylesCommand.RunAsync(["init", "--project", disabledDir, "--systems", "glass", "--force"], stdout, stderr));
            Assert.Empty(stderr.ToString());
            Assert.Contains("UseStyleProviders(RaviaStyleProviders.Default, RaviaStyleProviders.Glass)", File.ReadAllText(disabledAppCsPath), StringComparison.Ordinal);

            // (c) Default enabled + <AdditionalFiles Remove="Styles\Compact.ravia.css" /> still projects Compact from RaviaStylesheet;
            //     only <RaviaStylesheet Remove="Styles\Compact.ravia.css" /> excludes a default stylesheet!
            File.WriteAllText(disabledCsproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                  </PropertyGroup>
                  <ItemGroup>
                    <AdditionalFiles Remove="Styles\Compact.ravia.css" />
                  </ItemGroup>
                </Project>
                """);
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", disabledDir, "--format", "json"], stdout, stderr));
            using (JsonDocument additionalRemovedSchema = JsonDocument.Parse(stdout.ToString()))
            {
                JsonElement systems = additionalRemovedSchema.RootElement.GetProperty("designSystems");
                Assert.Equal(3, systems.GetArrayLength());
            }

            File.WriteAllText(disabledCsproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaStylesheet Remove="Styles\Compact.ravia.css" />
                  </ItemGroup>
                </Project>
                """);
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", disabledDir, "--format", "json"], stdout, stderr));
            using (JsonDocument removedSchema = JsonDocument.Parse(stdout.ToString()))
            {
                JsonElement systems = removedSchema.RootElement.GetProperty("designSystems");
                Assert.Equal(2, systems.GetArrayLength());
                string raw = systems.GetRawText();
                Assert.Contains("\"default\"", raw, StringComparison.Ordinal);
                Assert.Contains("\"glass\"", raw, StringComparison.Ordinal);
                Assert.DoesNotContain("\"compact\"", raw, StringComparison.Ordinal);
            }

            // (d) Case-insensitive filename collision preflight: existing Styles/glass.ravia.css blocks Styles/Glass.ravia.css
            //     before writing ravia.theme.css or App.cs (both with and without --force).
            string collisionDir = Path.Combine(tempRoot, "CollisionApp");
            string collisionStylesDir = Path.Combine(collisionDir, "Styles");
            Directory.CreateDirectory(collisionStylesDir);
            File.WriteAllText(Path.Combine(collisionDir, "CollisionApp.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            string collisionAppCsPath = Path.Combine(collisionDir, "App.cs");
            const string collisionAppCs = "using Ravia;\nnamespace CollisionApp;\npublic static class App { public static void Configure(RaviaAppBuilder builder) { } }\n";
            File.WriteAllText(collisionAppCsPath, collisionAppCs);
            File.WriteAllText(Path.Combine(collisionStylesDir, "glass.ravia.css"), "Button { padding: 4px; }\n");

            foreach (string[] extraArgs in new[] { Array.Empty<string>(), ["--force"] })
            {
                stdout.GetStringBuilder().Clear();
                stderr.GetStringBuilder().Clear();
                string[] cmdArgs = ["init", "--project", collisionDir, .. extraArgs];
                int colCode = await StylesCommand.RunAsync(cmdArgs, stdout, stderr);
                Assert.Equal(2, colCode);
                Assert.Contains("RAV093", stderr.ToString(), StringComparison.Ordinal);
                Assert.Contains("Styles/glass.ravia.css", stderr.ToString(), StringComparison.Ordinal);
                Assert.False(File.Exists(Path.Combine(collisionDir, "ravia.theme.css")));
                Assert.Equal(collisionAppCs, File.ReadAllText(collisionAppCsPath));
            }
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task M16_CliStylesInit_PreservesVerbatimParamGlobalUsingHeaderAndGuardsTerminalReturn()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia-m16-" + Guid.NewGuid().ToString("N"));
        try
        {
            // (a) #define + global using System; (NO 'using Ravia;') + verbatim parameter '@class'
            string verbatimDir = Path.Combine(tempRoot, "VerbatimApp");
            Directory.CreateDirectory(verbatimDir);
            File.WriteAllText(Path.Combine(verbatimDir, "VerbatimApp.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            string verbatimAppCsPath = Path.Combine(verbatimDir, "App.cs");
            const string verbatimAppCs = """
                #define CUSTOM_BUILD_FLAG
                global using System;

                namespace VerbatimApp;

                public sealed class MainRoot : global::Ravia.RaviaComponent
                {
                    public override void Render(scoped ref global::Ravia.FrameBuilder b) { }
                }

                public static class App
                {
                    public static void Configure(global::Ravia.RaviaAppBuilder @class)
                    {
                        @class
                            .UseWindowTitle("Verbatim")
                            .UseRoot<MainRoot>();
                    }
                }
                """;
            File.WriteAllText(verbatimAppCsPath, verbatimAppCs);

            var stdout = new StringWriter();
            var stderr = new StringWriter();
            Assert.Equal(0, await StylesCommand.RunAsync(["init", "--project", verbatimDir], stdout, stderr));
            Assert.Empty(stderr.ToString());

            string wired = File.ReadAllText(verbatimAppCsPath);
            Assert.StartsWith("#define CUSTOM_BUILD_FLAG", wired, StringComparison.Ordinal);
            Assert.Contains("@class.UseTheme(light: RaviaThemeTokens.Light, dark: RaviaThemeTokens.Dark);", wired, StringComparison.Ordinal);
            Assert.Contains("@class.UseStyleProviders(RaviaStyleProviders.Default, RaviaStyleProviders.Glass, RaviaStyleProviders.Compact)", wired, StringComparison.Ordinal);
            Assert.Contains("global::Ravia.ColorScheme.System", wired, StringComparison.Ordinal);
            Assert.DoesNotContain("using Ravia;", wired, StringComparison.Ordinal);

            using (CompiledStyleAssembly compiled = CompileInMemory(
                "VerbatimApp",
                [("App.cs", wired)],
                [
                    ("/verbatim/ravia.theme.css", File.ReadAllText(Path.Combine(verbatimDir, "ravia.theme.css"))),
                    ("/verbatim/Styles/Default.ravia.css", File.ReadAllText(Path.Combine(verbatimDir, "Styles", "Default.ravia.css"))),
                    ("/verbatim/Styles/Glass.ravia.css", File.ReadAllText(Path.Combine(verbatimDir, "Styles", "Glass.ravia.css"))),
                    ("/verbatim/Styles/Compact.ravia.css", File.ReadAllText(Path.Combine(verbatimDir, "Styles", "Compact.ravia.css"))),
                ],
                emitWeb: false))
            {
                Assert.Empty(compiled.GeneratorErrors);
            }

            // (b) Terminal return inside Configure -> declines automatic wiring cleanly with zero unreachable code!
            string returnDir = Path.Combine(tempRoot, "TerminalReturnApp");
            Directory.CreateDirectory(returnDir);
            File.WriteAllText(Path.Combine(returnDir, "TerminalReturnApp.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            string returnAppCsPath = Path.Combine(returnDir, "App.cs");
            const string returnAppCs = """
                using Ravia;

                namespace TerminalReturnApp;

                public static class App
                {
                    public static void Configure(RaviaAppBuilder builder)
                    {
                        builder.UseWindowTitle("EarlyReturn");
                        return;
                    }
                }
                """;
            File.WriteAllText(returnAppCsPath, returnAppCs);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await StylesCommand.RunAsync(["init", "--project", returnDir, "--json"], stdout, stderr));
            Assert.Empty(stderr.ToString());
            Assert.Equal(returnAppCs, File.ReadAllText(returnAppCsPath));

            using (JsonDocument returnDoc = JsonDocument.Parse(stdout.ToString()))
            {
                string notesText = returnDoc.RootElement.GetProperty("notes").GetRawText();
                Assert.Contains("terminating control-flow", notesText, StringComparison.Ordinal);
            }
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task M17_CliStylesInit_SelectsAppConfigureUnambiguouslyAndIgnoresUnrelatedReceivers()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia-m17-" + Guid.NewGuid().ToString("N"));
        try
        {
            // (a) Decoy helper Configure(RaviaAppBuilder) declared BEFORE App.Configure, plus unrelated
            //     other.UseTheme(...) / lambda callback / local function inside App.Configure.
            string decoyDir = Path.Combine(tempRoot, "DecoyApp");
            Directory.CreateDirectory(decoyDir);
            File.WriteAllText(Path.Combine(decoyDir, "DecoyApp.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            string decoyAppCsPath = Path.Combine(decoyDir, "App.cs");
            const string decoyAppCs = """
                using Ravia;

                namespace DecoyApp;

                public sealed class MainRoot : RaviaComponent
                {
                    public override void Render(scoped ref FrameBuilder b) { }
                }

                internal static class DecoyHelper
                {
                    public static void Configure(RaviaAppBuilder decoyBuilder)
                    {
                        decoyBuilder
                            .UseTheme(light: ThemePalettes.Light, dark: ThemePalettes.Dark)
                            .UseStyleProviders(RaviaStyleProviders.Default);
                    }
                }

                public static class App
                {
                    public static void Configure(RaviaAppBuilder realBuilder)
                    {
                        RaviaAppBuilder other = RaviaAppBuilder.Create();
                        other.UseTheme(light: ThemePalettes.Light, dark: ThemePalettes.Dark);
                        static void LocalHelper(RaviaAppBuilder realBuilder)
                        {
                            realBuilder.UseStyleProviders(RaviaStyleProviders.Default);
                        }

                        Action<RaviaAppBuilder> keepLocal = LocalHelper;
                        _ = keepLocal;
                        realBuilder
                            .UseWindowTitle("RealApp")
                            .UseRoot<MainRoot>(_ =>
                            {
                                RaviaAppBuilder inner = RaviaAppBuilder.Create();
                                inner.UseTheme(light: ThemePalettes.Light, dark: ThemePalettes.Dark);
                                inner.UseColorScheme(ColorScheme.Dark);
                                return new MainRoot();
                            });
                    }
                }
                """;
            File.WriteAllText(decoyAppCsPath, decoyAppCs);

            var stdout = new StringWriter();
            var stderr = new StringWriter();
            Assert.Equal(0, await StylesCommand.RunAsync(["init", "--project", decoyDir], stdout, stderr));
            Assert.Empty(stderr.ToString());

            string wired = File.ReadAllText(decoyAppCsPath);
            Assert.Contains("realBuilder.UseTheme(light: RaviaThemeTokens.Light, dark: RaviaThemeTokens.Dark);", wired, StringComparison.Ordinal);
            Assert.Contains("realBuilder.UseStyleProviders(RaviaStyleProviders.Default, RaviaStyleProviders.Glass, RaviaStyleProviders.Compact)", wired, StringComparison.Ordinal);
            Assert.Contains("global::Ravia.ColorScheme.System", wired, StringComparison.Ordinal);
            Assert.DoesNotContain("decoyBuilder.UseDesignSystem", wired, StringComparison.Ordinal);

            using (CompiledStyleAssembly compiled = CompileInMemory(
                "DecoyApp",
                [("App.cs", wired)],
                [
                    ("/decoy/ravia.theme.css", File.ReadAllText(Path.Combine(decoyDir, "ravia.theme.css"))),
                    ("/decoy/Styles/Default.ravia.css", File.ReadAllText(Path.Combine(decoyDir, "Styles", "Default.ravia.css"))),
                    ("/decoy/Styles/Glass.ravia.css", File.ReadAllText(Path.Combine(decoyDir, "Styles", "Glass.ravia.css"))),
                    ("/decoy/Styles/Compact.ravia.css", File.ReadAllText(Path.Combine(decoyDir, "Styles", "Compact.ravia.css"))),
                ],
                emitWeb: false))
            {
                Assert.Empty(compiled.GeneratorErrors);
            }

            // (b) Ambiguous non-App Configure declarations -> declines wiring without mutating App.cs.
            string ambigDir = Path.Combine(tempRoot, "AmbigApp");
            Directory.CreateDirectory(ambigDir);
            File.WriteAllText(Path.Combine(ambigDir, "AmbigApp.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            string ambigAppCsPath = Path.Combine(ambigDir, "App.cs");
            const string ambigAppCs = """
                using Ravia;

                namespace AmbigApp;

                public static class BootstrapA
                {
                    public static void Configure(RaviaAppBuilder a) => a.UseWindowTitle("A");
                }

                public static class BootstrapB
                {
                    public static void Configure(RaviaAppBuilder b) => b.UseWindowTitle("B");
                }
                """;
            File.WriteAllText(ambigAppCsPath, ambigAppCs);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await StylesCommand.RunAsync(["init", "--project", ambigDir, "--json"], stdout, stderr));
            Assert.Equal(ambigAppCs, File.ReadAllText(ambigAppCsPath));
            using (JsonDocument ambigDoc = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.Contains("ambiguous", ambigDoc.RootElement.GetProperty("notes").GetRawText(), StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task M18_StyledStarter_UpdatesLabelOnOsSchemeSwitchAndReflectsLiveTokensWithZeroGc()
    {
        string repoRoot = FindRepoRoot();
        string starterAppDir = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-styled", "RaviaStyledApp");
        const string ns = "StyledStarterM18";

        string ReadTemplate(string relativePath) =>
            File.ReadAllText(Path.Combine(starterAppDir, relativePath))
                .Replace("__RAVIA_SAFE_NAMESPACE__", ns, StringComparison.Ordinal);

        string appSrc = ReadTemplate("App.cs");
        string mainViewRazor = ReadTemplate("MainView.ravia");
        string mainViewCs = ReadTemplate("MainView.ravia.cs");
        string panelSrc = ReadTemplate(Path.Combine("Controls", "Panel.cs"));
        string toolbarSrc = ReadTemplate(Path.Combine("Controls", "Toolbar.cs"));
        string themeCss = ReadTemplate("ravia.theme.css");
        string defaultCss = ReadTemplate(Path.Combine("Styles", "Default.ravia.css"));
        string glassCss = ReadTemplate(Path.Combine("Styles", "Glass.ravia.css"));
        string compactCss = ReadTemplate(Path.Combine("Styles", "Compact.ravia.css"));

        // Static guard: MainView.ravia.cs must not freeze token summaries in static readonly strings.
        Assert.DoesNotContain("static readonly string", mainViewCs, StringComparison.Ordinal);
        Assert.DoesNotContain("string.Create", mainViewCs, StringComparison.Ordinal);

        using CompiledStyleAssembly compiled = CompileInMemory(
            ns,
            [
                ("App.cs", appSrc),
                ("MainView.ravia.cs", mainViewCs),
                ("Panel.cs", panelSrc),
                ("Toolbar.cs", toolbarSrc),
            ],
            [
                ("/m18/ravia.theme.css", themeCss),
                ("/m18/Styles/Default.ravia.css", defaultCss),
                ("/m18/Styles/Glass.ravia.css", glassCss),
                ("/m18/Styles/Compact.ravia.css", compactCss),
                ("/m18/MainView.ravia", mainViewRazor),
            ],
            emitWeb: false);
        Assert.Empty(compiled.GeneratorErrors);

        // 1. OS-driven Light -> Dark -> Light switch updates "System (Light)" <-> "System (Dark)" with 0 B steady-state GC.
        RaviaAppBuilder builder = RaviaAppBuilder.Create();
        MethodInfo configure = compiled.Assembly.GetType($"{ns}.App", throwOnError: true)!.GetMethod("Configure", BindingFlags.Public | BindingFlags.Static)!;
        _ = configure.Invoke(null, [builder]);

        using (RaviaTestHost host = RaviaTestHost.Create(
            builder,
            new RaviaTestHostOptions
            {
                LogicalWidth = 1024f,
                LogicalHeight = 680f,
                DpiScale = 1f,
                InitialAccessibilityPreferences = new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Light),
            }))
        {
            await host.WaitForSettledAsync();

            UiElementRef statusLight = FindRefByKey(host, "active-status");
            Assert.Contains("Scheme: System (Light)", statusLight.Text ?? string.Empty, StringComparison.Ordinal);
            Assert.Equal("Glass: toolbar=10px · radius=14px · body=14px", FindRefByKey(host, "token-readout").Text);

            var osDark = new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Dark);
            _ = host.SetAccessibilityPreferences(in osDark);
            _ = host.PumpAndSettle();
            Assert.Contains("Scheme: System (Dark)", FindRefByKey(host, "active-status").Text ?? string.Empty, StringComparison.Ordinal);

            var osLight = new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Light);
            _ = host.SetAccessibilityPreferences(in osLight);
            _ = host.PumpAndSettle();
            Assert.Contains("Scheme: System (Light)", FindRefByKey(host, "active-status").Text ?? string.Empty, StringComparison.Ordinal);

            host.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 20, label: "M18StarterSteadyState");
        }

        // 2. Live Debug Hot Reload token value change simulation:
        //    replace generated Glass Spacing.Toolbar / Radius.Card / FontSize.Body with mutable static properties,
        //    recompile the exact MainView + generated .g.cs, mutate live values, and verify token-readout updates with 0 B GC!
        var liveSources = new List<(string FileName, string Source)>
        {
            ("App.cs", appSrc),
            ("MainView.ravia.cs", mainViewCs),
            ("Panel.cs", panelSrc),
            ("Toolbar.cs", toolbarSrc),
        };
        foreach (KeyValuePair<string, string> gen in compiled.GeneratedFiles)
        {
            string src = gen.Value;
            if (string.Equals(gen.Key, "RaviaStyleProviders.g.cs", StringComparison.Ordinal))
            {
                src = Regex.Replace(
                    src,
                    @"public static float (Toolbar|Card|Body) => ([0-9.]+f);",
                    "public static float $1 { get; set; } = $2;");
                src = Regex.Replace(
                    src,
                    @"public const float (Toolbar|Card|Body) = ([0-9.]+f);",
                    "public static float $1 { get; set; } = $2;");
            }

            liveSources.Add((gen.Key, src));
        }

        using CompiledStyleAssembly liveBuild = CompilePlainCSharpInMemory(ns + "_Live", liveSources);
        RaviaAppBuilder liveBuilder = RaviaAppBuilder.Create();
        MethodInfo liveConfigure = liveBuild.Assembly.GetType($"{ns}.App", throwOnError: true)!.GetMethod("Configure", BindingFlags.Public | BindingFlags.Static)!;
        _ = liveConfigure.Invoke(null, [liveBuilder]);

        using RaviaTestHost liveHost = RaviaTestHost.Create(
            liveBuilder,
            new RaviaTestHostOptions
            {
                LogicalWidth = 1024f,
                LogicalHeight = 680f,
                DpiScale = 1f,
                InitialAccessibilityPreferences = new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Light),
            });
        await liveHost.WaitForSettledAsync();
        Assert.Equal("Glass: toolbar=10px · radius=14px · body=14px", FindRefByKey(liveHost, "token-readout").Text);

        Type glassTokensType = liveBuild.Assembly.GetType($"{ns}.RaviaStyleTokens+Glass", throwOnError: true)!;
        glassTokensType.GetNestedType("Spacing", BindingFlags.Public)!.GetProperty("Toolbar", BindingFlags.Public | BindingFlags.Static)!.SetValue(null, 22f);
        glassTokensType.GetNestedType("Radius", BindingFlags.Public)!.GetProperty("Card", BindingFlags.Public | BindingFlags.Static)!.SetValue(null, 18f);
        glassTokensType.GetNestedType("FontSize", BindingFlags.Public)!.GetProperty("Body", BindingFlags.Public | BindingFlags.Static)!.SetValue(null, 16f);

        liveHost.ComponentHost.MarkComponentDirty(liveHost.ComponentHost.RootId);
        _ = liveHost.PumpAndSettle();
        Assert.Equal("Glass: toolbar=22px · radius=18px · body=16px", FindRefByKey(liveHost, "token-readout").Text);

        liveHost.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 20, label: "M18LiveTokenReadoutZeroGc");
    }

    [Fact]
    public void M19_PrimaryButtonContrast_MeetsWcagAaNormalAndHoverLightAndDarkAcrossAllSystems()
    {
        string repoRoot = FindRepoRoot();
        string starterDir = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-styled", "RaviaStyledApp");
        string snippetsDir = Path.Combine(repoRoot, "learn", "snippets", "Ravia.Learn.Snippets");

        (string SourceLabel, string ThemeCss, string DefaultCss, string GlassCss, string CompactCss, bool NeedsControls)[] sources =
        [
            (
                "raviastyled",
                File.ReadAllText(Path.Combine(starterDir, "ravia.theme.css")),
                File.ReadAllText(Path.Combine(starterDir, "Styles", "Default.ravia.css")),
                File.ReadAllText(Path.Combine(starterDir, "Styles", "Glass.ravia.css")),
                File.ReadAllText(Path.Combine(starterDir, "Styles", "Compact.ravia.css")),
                true),
            (
                "StylesTemplates",
                StylesTemplates.ThemeCss,
                StylesTemplates.DefaultSystemCss,
                StylesTemplates.GlassSystemCss,
                StylesTemplates.CompactSystemCss,
                false),
            (
                "LearnSnippets",
                File.ReadAllText(Path.Combine(snippetsDir, "ravia.theme.css")),
                File.ReadAllText(Path.Combine(snippetsDir, "Styles", "Default.ravia.css")),
                File.ReadAllText(Path.Combine(snippetsDir, "Styles", "Glass.ravia.css")),
                File.ReadAllText(Path.Combine(snippetsDir, "Styles", "Compact.ravia.css")),
                true),
        ];

        StyleTargetId buttonTarget = StyleTargetId.ForPrimitive("Button");
        StyleVariantId primaryVariant = StyleVariantId.FromName("primary");
        StyleScopeChain emptyScopes = StyleScopeChain.Empty;
        ThemeColorRgba pureWhite = ThemeColorRgba.FromHexRgba(0xFFFFFFFFu);
        ThemeColorRgba pureBlack = ThemeColorRgba.FromHexRgba(0x000000FFu);

        for (int s = 0; s < sources.Length; s++)
        {
            var src = sources[s];
            string ns = $"M19Contrast_{src.SourceLabel}";
            var csFiles = src.NeedsControls
                ? new List<(string FileName, string Source)>
                {
                    ("Controls.cs", OracleControlsSource.Replace("namespace E9bOracleApp;", $"namespace {ns};", StringComparison.Ordinal)),
                }
                : new List<(string FileName, string Source)>();

            using CompiledStyleAssembly compiled = CompileInMemory(
                ns,
                csFiles,
                [
                    ("/m19/ravia.theme.css", src.ThemeCss),
                    ("/m19/Styles/Default.ravia.css", src.DefaultCss),
                    ("/m19/Styles/Glass.ravia.css", src.GlassCss),
                    ("/m19/Styles/Compact.ravia.css", src.CompactCss),
                ],
                emitWeb: false);
            Assert.Empty(compiled.GeneratorErrors);

            Type themeType = compiled.Assembly.GetType($"{ns}.RaviaThemeTokens", throwOnError: true)!;
            Type providersType = compiled.Assembly.GetType($"{ns}.RaviaStyleProviders", throwOnError: true)!;
            var lightPalette = (ThemePalette)themeType.GetProperty("Light")!.GetValue(null)!;
            var darkPalette = (ThemePalette)themeType.GetProperty("Dark")!.GetValue(null)!;

            string[] systemNames = ["Default", "Glass", "Compact"];
            StyleVariantId[] variants = [StyleVariantId.None, primaryVariant];
            StyleConditionFlags[] states = [StyleConditionFlags.None, StyleConditionFlags.Hover];

            for (int sysIdx = 0; sysIdx < systemNames.Length; sysIdx++)
            {
                string sysName = systemNames[sysIdx];
                var provider = (ImmutableStyleProvider)providersType.GetProperty(sysName)!.GetValue(null)!;

                for (int varIdx = 0; varIdx < variants.Length; varIdx++)
                {
                    StyleVariantId variant = variants[varIdx];
                    string variantLabel = variant == StyleVariantId.None ? "Base" : "primary";

                    for (int stIdx = 0; stIdx < states.Length; stIdx++)
                    {
                        StyleConditionFlags cond = states[stIdx];
                        var ctx = new ComponentStyleContext(
                            provider,
                            buttonTarget,
                            variant,
                            isUnstyled: false,
                            activeConditions: cond,
                            breakpoint: StyleBreakpointBucket.None,
                            scopes: in emptyScopes);
                        StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, StyleOverride.None);
                        Style btnStyle = FrameBuilder.ButtonDefaultStyle;
                        resolved.ApplyTo(ref btnStyle);

                        // Light mode contrast (against both Light AppBackground and worst-case pure white)
                        double lightRatioApp = ComputeWcagContrastRatio(
                            lightPalette.Resolve(btnStyle.TextColor),
                            AlphaCompositeOver(lightPalette.Resolve(btnStyle.Background), lightPalette.GetColor(ThemeColorId.AppBackground)));
                        double lightRatioWhite = ComputeWcagContrastRatio(
                            lightPalette.Resolve(btnStyle.TextColor),
                            AlphaCompositeOver(lightPalette.Resolve(btnStyle.Background), pureWhite));
                        Assert.True(
                            lightRatioApp >= 4.5 && lightRatioWhite >= 4.5,
                            $"{src.SourceLabel}/{sysName}/{variantLabel}/{cond}/Light contrast failed WCAG AA: overApp={lightRatioApp:F2}, overWhite={lightRatioWhite:F2} (must be >= 4.5).");

                        // Dark mode contrast (against both Dark AppBackground and worst-case pure black)
                        double darkRatioApp = ComputeWcagContrastRatio(
                            darkPalette.Resolve(btnStyle.TextColor),
                            AlphaCompositeOver(darkPalette.Resolve(btnStyle.Background), darkPalette.GetColor(ThemeColorId.AppBackground)));
                        double darkRatioBlack = ComputeWcagContrastRatio(
                            darkPalette.Resolve(btnStyle.TextColor),
                            AlphaCompositeOver(darkPalette.Resolve(btnStyle.Background), pureBlack));
                        Assert.True(
                            darkRatioApp >= 4.5 && darkRatioBlack >= 4.5,
                            $"{src.SourceLabel}/{sysName}/{variantLabel}/{cond}/Dark contrast failed WCAG AA: overApp={darkRatioApp:F2}, overBlack={darkRatioBlack:F2} (must be >= 4.5).");
                    }
                }
            }
        }
    }

    [Fact]
    public async Task L7_CliStylesInit_BlockingStylesFileFailsCleanlyWithoutPartialWritesAndRetries()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia-l7-" + Guid.NewGuid().ToString("N"));
        try
        {
            string appDir = Path.Combine(tempRoot, "BlockedStylesApp");
            Directory.CreateDirectory(appDir);
            File.WriteAllText(Path.Combine(appDir, "BlockedStylesApp.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            string appCsPath = Path.Combine(appDir, "App.cs");
            const string initialAppCs = """
                using Ravia;

                namespace BlockedStylesApp;

                public static class App
                {
                    public static void Configure(RaviaAppBuilder builder)
                    {
                        builder.UseWindowTitle("Blocked");
                    }
                }
                """;
            File.WriteAllText(appCsPath, initialAppCs);

            // Place a regular file at 'Styles' where the Styles/ directory needs to be created.
            string blockingStylesFile = Path.Combine(appDir, "Styles");
            File.WriteAllText(blockingStylesFile, "not a directory");

            var stdout = new StringWriter();
            var stderr = new StringWriter();
            int failCode = await StylesCommand.RunAsync(["init", "--project", appDir], stdout, stderr);
            Assert.Equal(2, failCode);
            Assert.Contains("regular file", stderr.ToString(), StringComparison.OrdinalIgnoreCase);

            // Must fail BEFORE writing ravia.theme.css or mutating App.cs!
            Assert.False(File.Exists(Path.Combine(appDir, "ravia.theme.css")));
            Assert.Equal(initialAppCs, File.ReadAllText(appCsPath));
            Assert.Equal("not a directory", File.ReadAllText(blockingStylesFile));

            // Remove the blocking file and retry -> succeeds cleanly!
            File.Delete(blockingStylesFile);
            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            int retryCode = await StylesCommand.RunAsync(["init", "--project", appDir], stdout, stderr);
            Assert.Equal(0, retryCode);
            Assert.Empty(stderr.ToString());
            Assert.True(File.Exists(Path.Combine(appDir, "ravia.theme.css")));
            Assert.True(File.Exists(Path.Combine(appDir, "Styles", "Default.ravia.css")));
            Assert.True(File.Exists(Path.Combine(appDir, "Styles", "Glass.ravia.css")));
            Assert.True(File.Exists(Path.Combine(appDir, "Styles", "Compact.ravia.css")));
            Assert.Contains("builder.UseTheme(light: RaviaThemeTokens.Light, dark: RaviaThemeTokens.Dark);", File.ReadAllText(appCsPath), StringComparison.Ordinal);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    // =========================================================================
    // Round 2 Cross-Model Review Regression Tests (H7, M15-CLI, M16, M17, M25, L9)
    // =========================================================================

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
    public async Task M15_Round2_CliStylesInitAndSchema_MatchRealRaviaCompilerPropsAndConditions()
    {
        string repoRoot = FindRepoRoot();
        string compilerPropsPath = Path.Combine(repoRoot, "src", "Ravia.Compiler", "buildTransitive", "Ravia.Compiler.props");
        Assert.True(File.Exists(compilerPropsPath));

        string tempRoot = Path.Combine(GetCanonicalTempRoot(), "ravia-m15-r2-" + Guid.NewGuid().ToString("N"));
        try
        {
            string appDir = Path.Combine(tempRoot, "PropsFixtureApp");
            string stylesDir = Path.Combine(appDir, "Styles");
            Directory.CreateDirectory(stylesDir);

            string csprojPath = Path.Combine(appDir, "PropsFixtureApp.csproj");
            string appCsPath = Path.Combine(appDir, "App.cs");
            const string initialAppCs = """
                using Ravia;

                namespace PropsFixtureApp;

                public static class App
                {
                    public static void Configure(RaviaAppBuilder builder)
                    {
                        builder.UseWindowTitle("PropsFixture");
                    }
                }
                """;
            File.WriteAllText(appCsPath, initialAppCs);
            File.WriteAllText(Path.Combine(appDir, "ravia.theme.css"), StylesTemplates.ThemeCss);
            File.WriteAllText(Path.Combine(stylesDir, "Default.ravia.css"), StylesTemplates.DefaultSystemCss);
            File.WriteAllText(Path.Combine(stylesDir, "Glass.ravia.css"), StylesTemplates.GlassSystemCss);
            File.WriteAllText(Path.Combine(stylesDir, "Compact.ravia.css"), StylesTemplates.CompactSystemCss);

            HashSet<string> EvaluateRealMsBuildAdditionalFiles()
            {
                string json = RunDotnetCapture(
                    appDir,
                    $"msbuild \"{csprojPath}\" -t:CoreCompile -getItem:AdditionalFiles -nologo -nr:false");
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using JsonDocument doc = JsonDocument.Parse(json);
                JsonElement items = doc.RootElement.GetProperty("Items").GetProperty("AdditionalFiles");
                for (int i = 0; i < items.GetArrayLength(); i++)
                {
                    string fullPath = items[i].GetProperty("FullPath").GetString() ?? string.Empty;
                    if (!string.IsNullOrEmpty(fullPath))
                    {
                        names.Add(Path.GetRelativePath(appDir, fullPath).Replace('\\', '/'));
                    }
                }

                return names;
            }

            var stdout = new StringWriter();
            var stderr = new StringWriter();

            // 1. Excluded ravia.theme.css via <AdditionalFiles Remove="ravia.theme.css" />:
            //    Real MSBuild omits ravia.theme.css -> ravia schema omits theme tokens -> ravia styles init declines with exit 2 BEFORE writing!
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                  </PropertyGroup>
                  <ItemGroup>
                    <AdditionalFiles Remove="ravia.theme.css" />
                  </ItemGroup>
                  <Target Name="CoreCompile" />
                </Project>
                """);

            HashSet<string> msbuildNoTheme = EvaluateRealMsBuildAdditionalFiles();
            Assert.DoesNotContain("ravia.theme.css", msbuildNoTheme);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", appDir, "--format", "json"], stdout, stderr));
            using (JsonDocument noThemeSchema = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.False(noThemeSchema.RootElement.TryGetProperty("customThemeTokens", out _));
            }

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            int noThemeInitCode = await StylesCommand.RunAsync(["init", "--project", appDir, "--force"], stdout, stderr);
            Assert.Equal(2, noThemeInitCode);
            Assert.Contains("ravia.theme.css", stderr.ToString(), StringComparison.Ordinal);
            Assert.Equal(initialAppCs, File.ReadAllText(appCsPath));

            // 2. <AdditionalFiles Remove="Styles\Glass.ravia.css" /> does NOT exclude default RaviaStylesheet in real Ravia.Compiler.props!
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                  </PropertyGroup>
                  <ItemGroup>
                    <AdditionalFiles Remove="Styles\Glass.ravia.css" />
                  </ItemGroup>
                  <Target Name="CoreCompile" />
                </Project>
                """);

            HashSet<string> msbuildAdditionalRemove = EvaluateRealMsBuildAdditionalFiles();
            Assert.Contains("Styles/Glass.ravia.css", msbuildAdditionalRemove);
            Assert.Contains("ravia.theme.css", msbuildAdditionalRemove);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", appDir, "--format", "json"], stdout, stderr));
            using (JsonDocument addRemSchema = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.Contains("\"glass\"", addRemSchema.RootElement.GetProperty("designSystems").GetRawText(), StringComparison.Ordinal);
            }

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await StylesCommand.RunAsync(["init", "--project", appDir, "--systems", "glass", "--force", "--dry-run"], stdout, stderr));
            Assert.Empty(stderr.ToString());

            // 3. <RaviaStylesheet Remove="Styles\Glass.ravia.css" /> DOES exclude Glass in real Ravia.Compiler.props!
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaStylesheet Remove="Styles\Glass.ravia.css" />
                  </ItemGroup>
                  <Target Name="CoreCompile" />
                </Project>
                """);

            HashSet<string> msbuildStylesheetRemove = EvaluateRealMsBuildAdditionalFiles();
            Assert.DoesNotContain("Styles/Glass.ravia.css", msbuildStylesheetRemove);
            Assert.Contains("Styles/Default.ravia.css", msbuildStylesheetRemove);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", appDir, "--format", "json"], stdout, stderr));
            using (JsonDocument ssRemSchema = JsonDocument.Parse(stdout.ToString()))
            {
                string raw = ssRemSchema.RootElement.GetProperty("designSystems").GetRawText();
                Assert.DoesNotContain("\"glass\"", raw, StringComparison.Ordinal);
                Assert.Contains("\"default\"", raw, StringComparison.Ordinal);
            }

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(2, await StylesCommand.RunAsync(["init", "--project", appDir, "--systems", "glass", "--force"], stdout, stderr));
            Assert.Contains("Glass", stderr.ToString(), StringComparison.Ordinal);

            // 4. EnableDefaultRaviaStylesheetItems=false + Condition="false" includes + dynamic Condition include:
            //    Real MSBuild excludes Condition="false"; CLI treats both false and dynamic includes conservatively!
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <EnableDefaultRaviaStylesheetItems>false</EnableDefaultRaviaStylesheetItems>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaStylesheet Include="Styles\Glass.ravia.css" Condition="false" />
                    <AdditionalFiles Include="Styles\Compact.ravia.css" Condition="false" />
                    <RaviaStylesheet Include="Styles\Default.ravia.css" Condition="'$(OptionalDefault)' == 'true'" />
                  </ItemGroup>
                  <Target Name="CoreCompile" />
                </Project>
                """);

            HashSet<string> msbuildCondFalse = EvaluateRealMsBuildAdditionalFiles();
            Assert.DoesNotContain("Styles/Glass.ravia.css", msbuildCondFalse);
            Assert.DoesNotContain("Styles/Compact.ravia.css", msbuildCondFalse);
            Assert.DoesNotContain("Styles/Default.ravia.css", msbuildCondFalse);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", appDir, "--format", "json"], stdout, stderr));
            using (JsonDocument condFalseSchema = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.False(condFalseSchema.RootElement.TryGetProperty("designSystems", out _));
            }

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(2, await StylesCommand.RunAsync(["init", "--project", appDir, "--systems", "glass", "--force"], stdout, stderr));
            Assert.Equal(initialAppCs, File.ReadAllText(appCsPath));

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(2, await StylesCommand.RunAsync(["init", "--project", appDir, "--systems", "default", "--force"], stdout, stderr));
            Assert.Equal(initialAppCs, File.ReadAllText(appCsPath));
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task M16_Round2_CliStylesInit_DeclinesTerminalReturnFollowedByLocalFunctionWithoutCs0162()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia-m16-r2-" + Guid.NewGuid().ToString("N"));
        try
        {
            string appDir = Path.Combine(tempRoot, "LocalFnReturnApp");
            Directory.CreateDirectory(appDir);
            File.WriteAllText(Path.Combine(appDir, "LocalFnReturnApp.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");

            string appCsPath = Path.Combine(appDir, "App.cs");
            const string appCs = """
                using Ravia;

                namespace LocalFnReturnApp;

                public static class App
                {
                    public static void Configure(RaviaAppBuilder builder)
                    {
                        ConfigureRoot();
                        return;

                        void ConfigureRoot()
                        {
                            builder.UseWindowTitle("Demo");
                        }
                    }
                }
                """;
            File.WriteAllText(appCsPath, appCs);

            var stdout = new StringWriter();
            var stderr = new StringWriter();
            Assert.Equal(0, await StylesCommand.RunAsync(["init", "--project", appDir, "--json"], stdout, stderr));
            Assert.Empty(stderr.ToString());

            // Must decline wiring cleanly so unreachable statements (CS0162) are never appended!
            string after = File.ReadAllText(appCsPath);
            Assert.Equal(appCs, after);
            using (JsonDocument doc = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.Contains("terminating control-flow", doc.RootElement.GetProperty("notes").GetRawText(), StringComparison.Ordinal);
            }

            // Compile with TreatWarningsAsErrors via Roslyn CSharpCompilation -> 0 errors and 0 warnings (no CS0162)!
            var parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
            SyntaxTree tree = CSharpSyntaxTree.ParseText(after, parseOpts, path: "/mem/App.cs");
            CSharpCompilation comp = CSharpCompilation.Create(
                "LocalFnReturnApp_Check",
                [tree],
                CollectMetadataReferences(),
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: NullableContextOptions.Enable,
                    generalDiagnosticOption: ReportDiagnostic.Error));
            using var pe = new MemoryStream();
            Microsoft.CodeAnalysis.Emit.EmitResult emit = comp.Emit(pe);
            Assert.True(emit.Success, "Unexpected diagnostics:\n" + string.Join(Environment.NewLine, emit.Diagnostics));
            Assert.Empty(emit.Diagnostics);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task M17_Round2_CliStylesInit_ResolvesBuilderAliasAndNeverFallsBackFromAppConfigureToHelper()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia-m17-r2-" + Guid.NewGuid().ToString("N"));
        try
        {
            // (a) using Builder = Ravia.RaviaAppBuilder; -> App.Configure(Builder app) is wired, Helper is untouched!
            string aliasDir = Path.Combine(tempRoot, "AliasApp");
            Directory.CreateDirectory(aliasDir);
            File.WriteAllText(Path.Combine(aliasDir, "AliasApp.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            string aliasAppCsPath = Path.Combine(aliasDir, "App.cs");
            const string aliasAppCs = """
                using Ravia;
                using Builder = Ravia.RaviaAppBuilder;

                namespace AliasApp;

                public sealed class MainRoot : RaviaComponent
                {
                    public override void Render(scoped ref FrameBuilder b) { }
                }

                internal static class Helper
                {
                    public static void Configure(RaviaAppBuilder other)
                    {
                        other.UseWindowTitle("Helper");
                    }
                }

                public static class App
                {
                    public static void Configure(Builder app)
                    {
                        app.UseWindowTitle("AliasedApp").UseRoot<MainRoot>();
                    }
                }
                """;
            File.WriteAllText(aliasAppCsPath, aliasAppCs);

            var stdout = new StringWriter();
            var stderr = new StringWriter();
            Assert.Equal(0, await StylesCommand.RunAsync(["init", "--project", aliasDir], stdout, stderr));
            Assert.Empty(stderr.ToString());

            string wiredAlias = File.ReadAllText(aliasAppCsPath);
            Assert.Contains("app.UseTheme(light: RaviaThemeTokens.Light, dark: RaviaThemeTokens.Dark);", wiredAlias, StringComparison.Ordinal);
            Assert.Contains("app.UseStyleProviders(RaviaStyleProviders.Default, RaviaStyleProviders.Glass, RaviaStyleProviders.Compact)", wiredAlias, StringComparison.Ordinal);
            Assert.DoesNotContain("other.UseTheme", wiredAlias, StringComparison.Ordinal);
            Assert.DoesNotContain("other.UseStyleProviders", wiredAlias, StringComparison.Ordinal);

            using (CompiledStyleAssembly compiled = CompileInMemory(
                "AliasApp",
                [("App.cs", wiredAlias)],
                [
                    ("/alias/ravia.theme.css", File.ReadAllText(Path.Combine(aliasDir, "ravia.theme.css"))),
                    ("/alias/Styles/Default.ravia.css", File.ReadAllText(Path.Combine(aliasDir, "Styles", "Default.ravia.css"))),
                    ("/alias/Styles/Glass.ravia.css", File.ReadAllText(Path.Combine(aliasDir, "Styles", "Glass.ravia.css"))),
                    ("/alias/Styles/Compact.ravia.css", File.ReadAllText(Path.Combine(aliasDir, "Styles", "Compact.ravia.css"))),
                ],
                emitWeb: false))
            {
                Assert.Empty(compiled.GeneratorErrors);
            }

            // (b) App.Configure(CustomWrapper w) + Helper.Configure(RaviaAppBuilder other) -> declines without touching Helper!
            string wrapperDir = Path.Combine(tempRoot, "WrapperApp");
            Directory.CreateDirectory(wrapperDir);
            File.WriteAllText(Path.Combine(wrapperDir, "WrapperApp.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            string wrapperAppCsPath = Path.Combine(wrapperDir, "App.cs");
            const string wrapperAppCs = """
                using Ravia;

                namespace WrapperApp;

                public sealed class CustomWrapper { }

                internal static class Helper
                {
                    public static void Configure(RaviaAppBuilder other)
                    {
                        other.UseWindowTitle("Helper");
                    }
                }

                public static class App
                {
                    public static void Configure(CustomWrapper w)
                    {
                        _ = w;
                    }
                }
                """;
            File.WriteAllText(wrapperAppCsPath, wrapperAppCs);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await StylesCommand.RunAsync(["init", "--project", wrapperDir, "--json"], stdout, stderr));
            Assert.Empty(stderr.ToString());
            Assert.Equal(wrapperAppCs, File.ReadAllText(wrapperAppCsPath));

            using (JsonDocument doc = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.Contains("declined falling back", doc.RootElement.GetProperty("notes").GetRawText(), StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task M25_Round2_CliStylesInit_IgnoresSiblingNamespaceUsingAndQualifiesGeneratedTypes()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia-m25-r2-" + Guid.NewGuid().ToString("N"));
        try
        {
            string appDir = Path.Combine(tempRoot, "Demo");
            Directory.CreateDirectory(appDir);
            File.WriteAllText(Path.Combine(appDir, "Demo.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>Demo</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);

            string appCsPath = Path.Combine(appDir, "App.cs");
            const string appCs = """
                using Ravia;

                namespace Other
                {
                    using Demo;

                    internal static class SiblingHolder
                    {
                        public static string Describe() => nameof(RaviaThemeTokens);
                    }
                }

                namespace Startup
                {
                    public sealed class MainRoot : RaviaComponent
                    {
                        public override void Render(scoped ref FrameBuilder b) { }
                    }

                    public static class App
                    {
                        public static void Configure(RaviaAppBuilder builder)
                        {
                            builder.UseWindowTitle("M25").UseRoot<MainRoot>();
                        }
                    }
                }
                """;
            File.WriteAllText(appCsPath, appCs);

            var stdout = new StringWriter();
            var stderr = new StringWriter();
            Assert.Equal(0, await StylesCommand.RunAsync(["init", "--project", appDir], stdout, stderr));
            Assert.Empty(stderr.ToString());

            string wired = File.ReadAllText(appCsPath);
            Assert.Contains("global::Demo.RaviaThemeTokens.Light", wired, StringComparison.Ordinal);
            Assert.Contains("global::Demo.RaviaStyleProviders.Default", wired, StringComparison.Ordinal);
            Assert.Contains("global::Demo.DesignSystems.Glass", wired, StringComparison.Ordinal);

            using CompiledStyleAssembly compiled = CompileInMemory(
                "Demo",
                [("App.cs", wired)],
                [
                    ("/demo/ravia.theme.css", File.ReadAllText(Path.Combine(appDir, "ravia.theme.css"))),
                    ("/demo/Styles/Default.ravia.css", File.ReadAllText(Path.Combine(appDir, "Styles", "Default.ravia.css"))),
                    ("/demo/Styles/Glass.ravia.css", File.ReadAllText(Path.Combine(appDir, "Styles", "Glass.ravia.css"))),
                    ("/demo/Styles/Compact.ravia.css", File.ReadAllText(Path.Combine(appDir, "Styles", "Compact.ravia.css"))),
                ],
                emitWeb: false);
            Assert.Empty(compiled.GeneratorErrors);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public void L9_Round2_CliStylesCommand_RollbackReportsFailedRestorationsClearly()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia-l9-r2-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempRoot);
            string stylesDir = Path.Combine(tempRoot, "Styles");
            Directory.CreateDirectory(stylesDir);

            string goodOverwritePath = Path.Combine(tempRoot, "App.cs");
            File.WriteAllText(goodOverwritePath, "mutated content");

            string createdFilePath = Path.Combine(stylesDir, "Glass.ravia.css");
            File.WriteAllText(createdFilePath, "created content");

            // Place a directory at the unrestorable path so File.WriteAllBytes fails deterministically on all platforms.
            string unrestorablePath = Path.Combine(tempRoot, "Unrestorable.cs");
            Directory.CreateDirectory(unrestorablePath);

            List<string> failed = StylesCommand.RollbackWrites(
                committedWrites:
                [
                    new StylesCommand.CommittedWrite(
                        goodOverwritePath,
                        OriginalBytes: Encoding.UTF8.GetBytes("original content"),
                        WrittenBytes: Encoding.UTF8.GetBytes("mutated content")),
                    new StylesCommand.CommittedWrite(
                        unrestorablePath,
                        OriginalBytes: Encoding.UTF8.GetBytes("cannot restore into dir"),
                        WrittenBytes: Encoding.UTF8.GetBytes("mutated")),
                    new StylesCommand.CommittedWrite(
                        createdFilePath,
                        OriginalBytes: null,
                        WrittenBytes: Encoding.UTF8.GetBytes("created content")),
                ],
                stylesDir: stylesDir,
                stylesDirExistedBefore: false);

            Assert.Single(failed);
            Assert.Contains(unrestorablePath, failed[0], StringComparison.Ordinal);
            Assert.Equal("original content", File.ReadAllText(goodOverwritePath));
            Assert.False(File.Exists(createdFilePath));
            Assert.False(Directory.Exists(stylesDir));

            string partialMsg = StylesCommand.FormatWriteFailureMessage("simulated disk full", failed);
            Assert.Contains("simulated disk full", partialMsg, StringComparison.Ordinal);
            Assert.Contains(unrestorablePath, partialMsg, StringComparison.Ordinal);
            Assert.DoesNotContain("all partial changes were rolled back", partialMsg, StringComparison.OrdinalIgnoreCase);

            // Clean rollback case reports clean restoration.
            List<string> cleanFailed = StylesCommand.RollbackWrites([], stylesDir, stylesDirExistedBefore: true);
            Assert.Empty(cleanFailed);
            string cleanMsg = StylesCommand.FormatWriteFailureMessage("simulated disk full", cleanFailed);
            Assert.Contains("all partial changes were rolled back", cleanMsg, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    // =========================================================================
    // Round 3 Cross-Model Review Regression Tests (M15, M16, M29, M30, L9, L12)
    // =========================================================================

    [Fact]
    public async Task M15_Round3_CliStylesInitAndSchema_TwoPassPropertiesChooseAndEnableDefaultItemsMatchRealMsBuild()
    {
        string repoRoot = FindRepoRoot();
        string compilerPropsPath = Path.Combine(repoRoot, "src", "Ravia.Compiler", "buildTransitive", "Ravia.Compiler.props");
        Assert.True(File.Exists(compilerPropsPath));

        string tempRoot = Path.Combine(GetCanonicalTempRoot(), "ravia-m15-r3-" + Guid.NewGuid().ToString("N"));
        try
        {
            string appDir = Path.Combine(tempRoot, "TwoPassPropsApp");
            string stylesDir = Path.Combine(appDir, "Styles");
            Directory.CreateDirectory(stylesDir);

            string csprojPath = Path.Combine(appDir, "TwoPassPropsApp.csproj");
            string appCsPath = Path.Combine(appDir, "App.cs");
            const string initialAppCs = """
                using Ravia;

                namespace TwoPassPropsApp;

                public static class App
                {
                    public static void Configure(RaviaAppBuilder builder)
                    {
                        builder.UseWindowTitle("TwoPassProps");
                    }
                }
                """;
            File.WriteAllText(appCsPath, initialAppCs);
            File.WriteAllText(Path.Combine(appDir, "ravia.theme.css"), StylesTemplates.ThemeCss);
            File.WriteAllText(Path.Combine(stylesDir, "Default.ravia.css"), StylesTemplates.DefaultSystemCss);
            File.WriteAllText(Path.Combine(stylesDir, "Glass.ravia.css"), StylesTemplates.GlassSystemCss);
            File.WriteAllText(Path.Combine(stylesDir, "Compact.ravia.css"), StylesTemplates.CompactSystemCss);

            HashSet<string> EvaluateRealMsBuildAdditionalFiles()
            {
                string json = RunDotnetCapture(
                    appDir,
                    $"msbuild \"{csprojPath}\" -t:CoreCompile -getItem:AdditionalFiles -nologo -nr:false");
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using JsonDocument doc = JsonDocument.Parse(json);
                JsonElement items = doc.RootElement.GetProperty("Items").GetProperty("AdditionalFiles");
                for (int i = 0; i < items.GetArrayLength(); i++)
                {
                    string fullPath = items[i].GetProperty("FullPath").GetString() ?? string.Empty;
                    if (!string.IsNullOrEmpty(fullPath))
                    {
                        names.Add(Path.GetRelativePath(appDir, fullPath).Replace('\\', '/'));
                    }
                }

                return names;
            }

            var stdout = new StringWriter();
            var stderr = new StringWriter();

            // 1. Two-pass property-then-item evaluation + EnableDefaultItems=false:
            //    <ItemGroup> precedes <PropertyGroup><SkipTheme>true</SkipTheme></PropertyGroup>, and
            //    <EnableDefaultItems>false</EnableDefaultItems> MUST NOT disable Ravia's Styles/*.ravia.css defaults!
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <ItemGroup>
                    <AdditionalFiles Remove="ravia.theme.css" Condition="'$(SkipTheme)' == 'true'" />
                  </ItemGroup>
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <EnableDefaultItems>false</EnableDefaultItems>
                    <SkipTheme>true</SkipTheme>
                  </PropertyGroup>
                  <Target Name="CoreCompile" />
                </Project>
                """);

            HashSet<string> msbuildSkipTheme = EvaluateRealMsBuildAdditionalFiles();
            Assert.DoesNotContain("ravia.theme.css", msbuildSkipTheme);
            Assert.Contains("Styles/Default.ravia.css", msbuildSkipTheme);
            Assert.Contains("Styles/Glass.ravia.css", msbuildSkipTheme);
            Assert.Contains("Styles/Compact.ravia.css", msbuildSkipTheme);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", appDir, "--format", "json"], stdout, stderr));
            using (JsonDocument skipThemeSchema = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.False(skipThemeSchema.RootElement.TryGetProperty("customThemeTokens", out _));
                Assert.Equal(3, skipThemeSchema.RootElement.GetProperty("designSystems").GetArrayLength());
            }

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(2, await StylesCommand.RunAsync(["init", "--project", appDir, "--force"], stdout, stderr));
            Assert.Contains("ravia.theme.css", stderr.ToString(), StringComparison.Ordinal);
            Assert.Equal(initialAppCs, File.ReadAllText(appCsPath));

            // 2. <Choose> with a true <When> and a conflicting <Otherwise>:
            //    <When> matches (sets SkipCompact=true & removes Default), <Otherwise> MUST BE SKIPPED
            //    (must NOT overwrite SkipCompact=false, must NOT remove Glass or ravia.theme.css)!
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Mode>glass-only</Mode>
                  </PropertyGroup>
                  <Choose>
                    <When Condition="'$(Mode)' == 'glass-only' and Exists('ravia.theme.css')">
                      <PropertyGroup>
                        <SkipCompact>true</SkipCompact>
                      </PropertyGroup>
                      <ItemGroup>
                        <RaviaStylesheet Remove="Styles\Default.ravia.css" />
                      </ItemGroup>
                    </When>
                    <Otherwise>
                      <PropertyGroup>
                        <SkipCompact>false</SkipCompact>
                      </PropertyGroup>
                      <ItemGroup>
                        <RaviaStylesheet Remove="Styles\Glass.ravia.css" />
                        <AdditionalFiles Remove="ravia.theme.css" />
                      </ItemGroup>
                    </Otherwise>
                  </Choose>
                  <ItemGroup>
                    <RaviaStylesheet Remove="Styles\Compact.ravia.css" Condition="'$(SkipCompact)' == 'true'" />
                  </ItemGroup>
                  <Target Name="CoreCompile" />
                </Project>
                """);

            HashSet<string> msbuildChooseWhen = EvaluateRealMsBuildAdditionalFiles();
            Assert.Contains("ravia.theme.css", msbuildChooseWhen);
            Assert.Contains("Styles/Glass.ravia.css", msbuildChooseWhen);
            Assert.DoesNotContain("Styles/Default.ravia.css", msbuildChooseWhen);
            Assert.DoesNotContain("Styles/Compact.ravia.css", msbuildChooseWhen);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", appDir, "--format", "json"], stdout, stderr));
            using (JsonDocument chooseWhenSchema = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.True(chooseWhenSchema.RootElement.TryGetProperty("customThemeTokens", out _));
                JsonElement systems = chooseWhenSchema.RootElement.GetProperty("designSystems");
                Assert.Equal(1, systems.GetArrayLength());
                Assert.Equal("glass", systems[0].GetProperty("normalizedName").GetString());
            }

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await StylesCommand.RunAsync(["init", "--project", appDir, "--systems", "glass", "--force", "--dry-run"], stdout, stderr));
            Assert.Empty(stderr.ToString());

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(2, await StylesCommand.RunAsync(["init", "--project", appDir, "--systems", "compact", "--force"], stdout, stderr));
            Assert.Contains("Compact", stderr.ToString(), StringComparison.Ordinal);

            // 3. <Choose> where all <When> branches are strictly false -> <Otherwise> IS taken!
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Mode>other</Mode>
                  </PropertyGroup>
                  <Choose>
                    <When Condition="'$(Mode)' == 'glass-only'">
                      <ItemGroup>
                        <RaviaStylesheet Remove="Styles\Default.ravia.css" />
                      </ItemGroup>
                    </When>
                    <Otherwise>
                      <ItemGroup>
                        <RaviaStylesheet Remove="Styles\Compact.ravia.css" />
                      </ItemGroup>
                    </Otherwise>
                  </Choose>
                  <Target Name="CoreCompile" />
                </Project>
                """);

            HashSet<string> msbuildChooseOtherwise = EvaluateRealMsBuildAdditionalFiles();
            Assert.Contains("Styles/Default.ravia.css", msbuildChooseOtherwise);
            Assert.Contains("Styles/Glass.ravia.css", msbuildChooseOtherwise);
            Assert.DoesNotContain("Styles/Compact.ravia.css", msbuildChooseOtherwise);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", appDir, "--format", "json"], stdout, stderr));
            using (JsonDocument chooseOtherwiseSchema = JsonDocument.Parse(stdout.ToString()))
            {
                string raw = chooseOtherwiseSchema.RootElement.GetProperty("designSystems").GetRawText();
                Assert.Contains("\"default\"", raw, StringComparison.Ordinal);
                Assert.Contains("\"glass\"", raw, StringComparison.Ordinal);
                Assert.DoesNotContain("\"compact\"", raw, StringComparison.Ordinal);
            }
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task M16_Round3_CliStylesInit_DeclinesConstantIfTrueAndDoReturnWhileFalseWithoutCs0162()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia-m16-r3-" + Guid.NewGuid().ToString("N"));
        try
        {
            (string Name, string Body)[] unreachableCases =
            [
                (
                    "IfTrueReturnApp",
                    """
                        builder.UseWindowTitle("IfTrue");
                        if (true) return;
                    """),
                (
                    "DoReturnWhileFalseApp",
                    """
                        builder.UseWindowTitle("DoReturn");
                        do
                        {
                            return;
                        }
                        while (false);
                    """),
            ];

            var parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
            List<MetadataReference> refs = CollectMetadataReferences();

            for (int i = 0; i < unreachableCases.Length; i++)
            {
                string name = unreachableCases[i].Name;
                string appDir = Path.Combine(tempRoot, name);
                Directory.CreateDirectory(appDir);
                File.WriteAllText(Path.Combine(appDir, $"{name}.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");

                string appCsPath = Path.Combine(appDir, "App.cs");
                string appCs = $$"""
                    using Ravia;

                    namespace {{name}};

                    public static class App
                    {
                        public static void Configure(RaviaAppBuilder builder)
                        {
                    {{unreachableCases[i].Body}}
                        }
                    }
                    """;
                File.WriteAllText(appCsPath, appCs);

                var stdout = new StringWriter();
                var stderr = new StringWriter();
                Assert.Equal(0, await StylesCommand.RunAsync(["init", "--project", appDir, "--json"], stdout, stderr));
                Assert.Empty(stderr.ToString());

                string after = File.ReadAllText(appCsPath);
                Assert.Equal(appCs, after);

                using (JsonDocument doc = JsonDocument.Parse(stdout.ToString()))
                {
                    Assert.Contains("terminating control-flow", doc.RootElement.GetProperty("notes").GetRawText(), StringComparison.Ordinal);
                }

                SyntaxTree tree = CSharpSyntaxTree.ParseText(after, parseOpts, path: $"/mem/{name}/App.cs");
                CSharpCompilation comp = CSharpCompilation.Create(
                    $"{name}_Check",
                    [tree],
                    refs,
                    new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary,
                        nullableContextOptions: NullableContextOptions.Enable,
                        generalDiagnosticOption: ReportDiagnostic.Error));
                using var pe = new MemoryStream();
                Microsoft.CodeAnalysis.Emit.EmitResult emit = comp.Emit(pe);
                Assert.True(emit.Success, $"{name} unexpected diagnostics:\n" + string.Join(Environment.NewLine, emit.Diagnostics));
                Assert.Empty(emit.Diagnostics);
            }

            // Positive control: do { if (...) break; return; } while (false); IS reachable and wires cleanly!
            string reachableDir = Path.Combine(tempRoot, "ReachableDoBreakApp");
            Directory.CreateDirectory(reachableDir);
            File.WriteAllText(Path.Combine(reachableDir, "ReachableDoBreakApp.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            string reachableAppCsPath = Path.Combine(reachableDir, "App.cs");
            const string reachableAppCs = """
                using Ravia;

                namespace ReachableDoBreakApp;

                public sealed class MainRoot : RaviaComponent
                {
                    public override void Render(scoped ref FrameBuilder b) { }
                }

                public static class App
                {
                    public static void Configure(RaviaAppBuilder builder)
                    {
                        do
                        {
                            if (builder.GetHashCode() != 0)
                            {
                                break;
                            }

                            return;
                        }
                        while (false);

                        builder.UseWindowTitle("Reachable").UseRoot<MainRoot>();
                    }
                }
                """;
            File.WriteAllText(reachableAppCsPath, reachableAppCs);

            var rOut = new StringWriter();
            var rErr = new StringWriter();
            Assert.Equal(0, await StylesCommand.RunAsync(["init", "--project", reachableDir], rOut, rErr));
            Assert.Empty(rErr.ToString());
            string wiredReachable = File.ReadAllText(reachableAppCsPath);
            Assert.Contains("builder.UseTheme(light: RaviaThemeTokens.Light, dark: RaviaThemeTokens.Dark);", wiredReachable, StringComparison.Ordinal);

            using CompiledStyleAssembly compiledReachable = CompileInMemory(
                "ReachableDoBreakApp",
                [("App.cs", wiredReachable)],
                [
                    ("/reach/ravia.theme.css", File.ReadAllText(Path.Combine(reachableDir, "ravia.theme.css"))),
                    ("/reach/Styles/Default.ravia.css", File.ReadAllText(Path.Combine(reachableDir, "Styles", "Default.ravia.css"))),
                    ("/reach/Styles/Glass.ravia.css", File.ReadAllText(Path.Combine(reachableDir, "Styles", "Glass.ravia.css"))),
                    ("/reach/Styles/Compact.ravia.css", File.ReadAllText(Path.Combine(reachableDir, "Styles", "Compact.ravia.css"))),
                ],
                emitWeb: false);
            Assert.Empty(compiledReachable.GeneratorErrors);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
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
    public async Task L9_Round3_CliStylesCommand_CancellationReportsFailedRollbackPathsToStderrAndPropagates()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia-l9-r3-" + Guid.NewGuid().ToString("N"));
        try
        {
            // (a) Cancellation after writing file 1 where rollback fails on file 1 -> stderr reports failed path & OCE propagates!
            string failDir = Path.Combine(tempRoot, "CancelRollbackFail");
            string failStylesDir = Path.Combine(failDir, "Styles");
            Directory.CreateDirectory(failDir);
            string themePath = Path.Combine(failDir, "ravia.theme.css");
            string defaultCssPath = Path.Combine(failStylesDir, "Default.ravia.css");
            File.WriteAllText(themePath, "/* original theme */");

            using var failCts = new CancellationTokenSource();
            var failStderr = new StringWriter();
            var failFiles = new List<StylesInitFileEntry>();
            List<StylesCommand.PlannedWrite> planned =
            [
                new(themePath, "/* overwritten theme */", "overwrite", File.ReadAllBytes(themePath)),
                new(defaultCssPath, "Button { padding: 4px; }", "create"),
            ];

            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await StylesCommand.CommitPlannedWritesAsync(
                    planned,
                    failStylesDir,
                    failFiles,
                    failStderr,
                    failCts.Token,
                    onAfterFileWrite: writtenPath =>
                    {
                        // Replace overwritten themePath with a directory so RollbackWrites cannot restore it, then cancel!
                        File.Delete(writtenPath);
                        Directory.CreateDirectory(writtenPath);
                        failCts.Cancel();
                        return Task.CompletedTask;
                    }));

            string errText = failStderr.ToString();
            Assert.Contains("Operation canceled", errText, StringComparison.Ordinal);
            Assert.Contains(themePath, errText, StringComparison.Ordinal);
            Assert.False(File.Exists(defaultCssPath));

            // (b) Clean cancellation where rollback succeeds -> OCE still propagates, file restored, stderr stays empty!
            string cleanDir = Path.Combine(tempRoot, "CancelRollbackClean");
            string cleanStylesDir = Path.Combine(cleanDir, "Styles");
            Directory.CreateDirectory(cleanDir);
            string cleanThemePath = Path.Combine(cleanDir, "ravia.theme.css");
            string cleanDefaultPath = Path.Combine(cleanStylesDir, "Default.ravia.css");
            File.WriteAllText(cleanThemePath, "/* original clean */");

            using var cleanCts = new CancellationTokenSource();
            var cleanStderr = new StringWriter();
            var cleanFiles = new List<StylesInitFileEntry>();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await StylesCommand.CommitPlannedWritesAsync(
                    [
                        new(cleanThemePath, "/* updated clean */", "overwrite", File.ReadAllBytes(cleanThemePath)),
                        new(cleanDefaultPath, "Button { padding: 4px; }", "create"),
                    ],
                    cleanStylesDir,
                    cleanFiles,
                    cleanStderr,
                    cleanCts.Token,
                    onAfterFileWrite: _ =>
                    {
                        cleanCts.Cancel();
                        return Task.CompletedTask;
                    }));

            Assert.Empty(cleanStderr.ToString());
            Assert.Equal("/* original clean */", File.ReadAllText(cleanThemePath));
            Assert.False(File.Exists(cleanDefaultPath));
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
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

    // =========================================================================
    // Round 4 Cross-Model Review Regression Tests (H14, M15-CLI, M41, M42, H13, M43)
    // =========================================================================

    [Fact]
    public async Task H14_Round4_CliStylesCommand_ExclusiveCreateNewRefusesConcurrentOverwriteAndRollsBackCleanly()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia-h14-r4-" + Guid.NewGuid().ToString("N"));
        try
        {
            // (a) Planned create #1 succeeds, then external actor creates planned create #2 right after #1 is written:
            //     CommitPlannedWritesAsync MUST fail cleanly, leave #2's external bytes untouched, and roll back #1!
            string dirA = Path.Combine(tempRoot, "ConcurrentCreate");
            string stylesDirA = Path.Combine(dirA, "Styles");
            Directory.CreateDirectory(dirA);
            string firstPath = Path.Combine(dirA, "ravia.theme.css");
            string secondPath = Path.Combine(stylesDirA, "Default.ravia.css");
            const string externalSentinel = "/* externally created after preflight — must survive untouched */";

            var stderrA = new StringWriter();
            var filesA = new List<StylesInitFileEntry>();
            List<StylesCommand.PlannedWrite> plannedA =
            [
                new(firstPath, StylesTemplates.ThemeCss + "\n", "create"),
                new(secondPath, StylesTemplates.DefaultSystemCss + "\n", "create"),
            ];

            (bool okA, bool modA) = await StylesCommand.CommitPlannedWritesAsync(
                plannedA,
                stylesDirA,
                filesA,
                stderrA,
                CancellationToken.None,
                onAfterFileWrite: writtenPath =>
                {
                    if (string.Equals(writtenPath, firstPath, StringComparison.Ordinal))
                    {
                        Directory.CreateDirectory(stylesDirA);
                        File.WriteAllText(secondPath, externalSentinel);
                    }

                    return Task.CompletedTask;
                },
                forceOverwrite: false);

            Assert.False(okA);
            Assert.False(modA);
            string errA = stderrA.ToString();
            Assert.Contains("--force", errA, StringComparison.Ordinal);
            Assert.Contains(secondPath, errA, StringComparison.Ordinal);
            Assert.False(File.Exists(firstPath)); // Rolled back cleanly!
            Assert.True(File.Exists(secondPath)); // Externally created file survived!
            Assert.Equal(externalSentinel, File.ReadAllText(secondPath));

            // (b) Existing file #1 overwritten/updated, then planned create #2 appears concurrently:
            //     File #1 is restored to its original bytes AND external file #2 survives untouched!
            string dirB = Path.Combine(tempRoot, "ConcurrentCreateWithUpdate");
            string stylesDirB = Path.Combine(dirB, "Styles");
            Directory.CreateDirectory(dirB);
            string appCsPath = Path.Combine(dirB, "App.cs");
            string themePathB = Path.Combine(dirB, "ravia.theme.css");
            const string originalAppCs = "// original App.cs";
            File.WriteAllText(appCsPath, originalAppCs);

            var stderrB = new StringWriter();
            var filesB = new List<StylesInitFileEntry>();
            (bool okB, bool modB) = await StylesCommand.CommitPlannedWritesAsync(
                [
                    new(appCsPath, "// updated App.cs", "update", File.ReadAllBytes(appCsPath)),
                    new(themePathB, StylesTemplates.ThemeCss + "\n", "create"),
                ],
                stylesDirB,
                filesB,
                stderrB,
                CancellationToken.None,
                onAfterFileWrite: writtenPath =>
                {
                    if (string.Equals(writtenPath, appCsPath, StringComparison.Ordinal))
                    {
                        File.WriteAllText(themePathB, externalSentinel);
                    }

                    return Task.CompletedTask;
                },
                forceOverwrite: false);

            Assert.False(okB);
            Assert.False(modB);
            Assert.Contains("--force", stderrB.ToString(), StringComparison.Ordinal);
            Assert.Equal(originalAppCs, File.ReadAllText(appCsPath));
            Assert.Equal(externalSentinel, File.ReadAllText(themePathB));
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task M15_M41_H13_Round4_CliStylesProjectConfig_ChooseSelfMutationExpandBeforeSplitAndBareBoolMatchRealMsBuild()
    {
        string repoRoot = FindRepoRoot();
        string compilerPropsPath = Path.Combine(repoRoot, "src", "Ravia.Compiler", "buildTransitive", "Ravia.Compiler.props");
        Assert.True(File.Exists(compilerPropsPath));

        string tempRoot = Path.Combine(GetCanonicalTempRoot(), "ravia-r4-msbuild-" + Guid.NewGuid().ToString("N"));
        try
        {
            string appDir = Path.Combine(tempRoot, "MsBuildParityR4");
            string stylesDir = Path.Combine(appDir, "Styles");
            Directory.CreateDirectory(stylesDir);

            string csprojPath = Path.Combine(appDir, "MsBuildParityR4.csproj");
            File.WriteAllText(Path.Combine(appDir, "ravia.theme.css"), StylesTemplates.ThemeCss);
            File.WriteAllText(Path.Combine(stylesDir, "Default.ravia.css"), StylesTemplates.DefaultSystemCss);
            File.WriteAllText(Path.Combine(stylesDir, "Glass.ravia.css"), StylesTemplates.GlassSystemCss);
            File.WriteAllText(Path.Combine(stylesDir, "Compact.ravia.css"), StylesTemplates.CompactSystemCss);

            HashSet<string> EvaluateRealMsBuildAdditionalFiles()
            {
                string json = RunDotnetCapture(
                    appDir,
                    $"msbuild \"{csprojPath}\" -t:CoreCompile -getItem:AdditionalFiles -nologo -nr:false");
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using JsonDocument doc = JsonDocument.Parse(json);
                JsonElement items = doc.RootElement.GetProperty("Items").GetProperty("AdditionalFiles");
                for (int i = 0; i < items.GetArrayLength(); i++)
                {
                    string fullPath = items[i].GetProperty("FullPath").GetString() ?? string.Empty;
                    if (!string.IsNullOrEmpty(fullPath))
                    {
                        names.Add(Path.GetRelativePath(appDir, fullPath).Replace('\\', '/'));
                    }
                }

                return names;
            }

            void AssertMatchesMsBuild(string scenario)
            {
                HashSet<string> expected = EvaluateRealMsBuildAdditionalFiles();
                StylesProjectConfig actual = StylesProjectConfig.Load(csprojPath, appDir);
                Assert.True(
                    expected.Contains("ravia.theme.css") == actual.IsThemeFileIncluded("ravia.theme.css"),
                    $"{scenario}: ravia.theme.css mismatch (MSBuild={expected.Contains("ravia.theme.css")}, CLI={actual.IsThemeFileIncluded("ravia.theme.css")})");

                string[] sheets = ["Styles/Default.ravia.css", "Styles/Glass.ravia.css", "Styles/Compact.ravia.css"];
                for (int i = 0; i < sheets.Length; i++)
                {
                    string rel = sheets[i];
                    Assert.True(
                        expected.Contains(rel) == actual.IsStylesheetIncluded(rel),
                        $"{scenario}: {rel} mismatch (MSBuild={expected.Contains(rel)}, CLI={actual.IsStylesheetIncluded(rel)})");
                }
            }

            // 1. M15-CLI: <Choose> whose <When> mutates its own condition selector property (Mode: first -> second).
            //    Pass 2 MUST reuse the Pass-1 selected <When> branch and MUST NOT flip to <Otherwise>!
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Mode>first</Mode>
                  </PropertyGroup>
                  <Choose>
                    <When Condition="'$(Mode)' == 'first'">
                      <PropertyGroup>
                        <Mode>second</Mode>
                      </PropertyGroup>
                      <ItemGroup>
                        <RaviaStylesheet Remove="Styles\Default.ravia.css" />
                      </ItemGroup>
                    </When>
                    <Otherwise>
                      <ItemGroup>
                        <RaviaStylesheet Remove="Styles\Glass.ravia.css" />
                        <AdditionalFiles Remove="ravia.theme.css" />
                      </ItemGroup>
                    </Otherwise>
                  </Choose>
                  <Target Name="CoreCompile" />
                </Project>
                """);

            AssertMatchesMsBuild("M15 Choose self-mutation");
            StylesProjectConfig m15Cfg = StylesProjectConfig.Load(csprojPath, appDir);
            Assert.True(m15Cfg.IsThemeFileIncluded("ravia.theme.css"));
            Assert.False(m15Cfg.IsStylesheetIncluded("Styles/Default.ravia.css"));
            Assert.True(m15Cfg.IsStylesheetIncluded("Styles/Glass.ravia.css"));
            Assert.True(m15Cfg.IsStylesheetIncluded("Styles/Compact.ravia.css"));

            // 2a. M41: Multi-item property expansion BEFORE ';' split in Remove.
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Hidden>Styles/Glass.ravia.css;Styles/Compact.ravia.css</Hidden>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaStylesheet Remove="$(Hidden)" />
                  </ItemGroup>
                  <Target Name="CoreCompile" />
                </Project>
                """);
            AssertMatchesMsBuild("M41 Remove $(Hidden)");
            StylesProjectConfig m41RemoveCfg = StylesProjectConfig.Load(csprojPath, appDir);
            Assert.True(m41RemoveCfg.IsStylesheetIncluded("Styles/Default.ravia.css"));
            Assert.False(m41RemoveCfg.IsStylesheetIncluded("Styles/Glass.ravia.css"));
            Assert.False(m41RemoveCfg.IsStylesheetIncluded("Styles/Compact.ravia.css"));

            // 2b. M41: Multi-item property expansion BEFORE ';' split in Include.
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <EnableDefaultRaviaStylesheetItems>false</EnableDefaultRaviaStylesheetItems>
                    <Hidden>Styles/Glass.ravia.css;Styles/Compact.ravia.css</Hidden>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaStylesheet Include="$(Hidden)" />
                  </ItemGroup>
                  <Target Name="CoreCompile" />
                </Project>
                """);
            AssertMatchesMsBuild("M41 Include $(Hidden)");
            StylesProjectConfig m41IncludeCfg = StylesProjectConfig.Load(csprojPath, appDir);
            Assert.False(m41IncludeCfg.IsStylesheetIncluded("Styles/Default.ravia.css"));
            Assert.True(m41IncludeCfg.IsStylesheetIncluded("Styles/Glass.ravia.css"));
            Assert.True(m41IncludeCfg.IsStylesheetIncluded("Styles/Compact.ravia.css"));

            // 2c. M41: Multi-item property expansion BEFORE ';' split in Exclude.
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <EnableDefaultRaviaStylesheetItems>false</EnableDefaultRaviaStylesheetItems>
                    <Hidden>Styles/Glass.ravia.css;Styles/Compact.ravia.css</Hidden>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaStylesheet Include="Styles/*.ravia.css" Exclude="$(Hidden)" />
                  </ItemGroup>
                  <Target Name="CoreCompile" />
                </Project>
                """);
            AssertMatchesMsBuild("M41 Exclude $(Hidden)");
            StylesProjectConfig m41ExcludeCfg = StylesProjectConfig.Load(csprojPath, appDir);
            Assert.True(m41ExcludeCfg.IsStylesheetIncluded("Styles/Default.ravia.css"));
            Assert.False(m41ExcludeCfg.IsStylesheetIncluded("Styles/Glass.ravia.css"));
            Assert.False(m41ExcludeCfg.IsStylesheetIncluded("Styles/Compact.ravia.css"));

            // 3. H13 CLI parity: bare boolean Condition="$(SkipTheme)" and negated Condition="!$(KeepCompact)"!
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <SkipTheme>true</SkipTheme>
                    <KeepCompact>false</KeepCompact>
                    <KeepGlass>true</KeepGlass>
                  </PropertyGroup>
                  <ItemGroup>
                    <AdditionalFiles Remove="ravia.theme.css" Condition="$(SkipTheme)" />
                    <RaviaStylesheet Remove="Styles\Compact.ravia.css" Condition="!$(KeepCompact)" />
                    <RaviaStylesheet Remove="Styles\Glass.ravia.css" Condition="!$(KeepGlass)" />
                  </ItemGroup>
                  <Target Name="CoreCompile" />
                </Project>
                """);
            AssertMatchesMsBuild("H13 bare & negated boolean property conditions");
            StylesProjectConfig h13Cfg = StylesProjectConfig.Load(csprojPath, appDir);
            Assert.False(h13Cfg.IsThemeFileIncluded("ravia.theme.css"));
            Assert.False(h13Cfg.IsStylesheetIncluded("Styles/Compact.ravia.css"));
            Assert.True(h13Cfg.IsStylesheetIncluded("Styles/Glass.ravia.css"));
            Assert.True(h13Cfg.IsStylesheetIncluded("Styles/Default.ravia.css"));

            // Also verify via live ravia schema JSON output on H13 project.
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", appDir, "--format", "json"], stdout, stderr));
            using JsonDocument schemaDoc = JsonDocument.Parse(stdout.ToString());
            Assert.False(schemaDoc.RootElement.TryGetProperty("customThemeTokens", out _));
            string dsRaw = schemaDoc.RootElement.GetProperty("designSystems").GetRawText();
            Assert.Contains("\"default\"", dsRaw, StringComparison.Ordinal);
            Assert.Contains("\"glass\"", dsRaw, StringComparison.Ordinal);
            Assert.DoesNotContain("\"compact\"", dsRaw, StringComparison.Ordinal);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task M42_Round4_CliStylesInit_PreflightsPostWriteExistsConditionsWhileSchemaReadsDiskState()
    {
        string tempRoot = Path.Combine(GetCanonicalTempRoot(), "ravia-m42-r4-" + Guid.NewGuid().ToString("N"));
        try
        {
            // Fresh project: ravia.theme.css and Styles/ do NOT exist on disk yet!
            string appDir = Path.Combine(tempRoot, "FreshExistsGuardApp");
            Directory.CreateDirectory(appDir);
            string csprojPath = Path.Combine(appDir, "FreshExistsGuardApp.csproj");
            string appCsPath = Path.Combine(appDir, "App.cs");
            const string initialAppCs = """
                using Ravia;

                namespace FreshExistsGuardApp;

                public static class App
                {
                    public static void Configure(RaviaAppBuilder builder)
                    {
                        builder.UseWindowTitle("FreshExistsGuard");
                    }
                }
                """;
            File.WriteAllText(appCsPath, initialAppCs);
            File.WriteAllText(csprojPath, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                  </PropertyGroup>
                  <ItemGroup>
                    <AdditionalFiles Remove="ravia.theme.css" Condition="Exists('ravia.theme.css')" />
                  </ItemGroup>
                </Project>
                """);

            // 1. Current disk state (ravia schema / StylesProjectConfig.Load without assumed files):
            //    ravia.theme.css is absent on disk, so Exists('ravia.theme.css') is false!
            StylesProjectConfig diskConfig = StylesProjectConfig.Load(csprojPath, appDir);
            Assert.True(diskConfig.IsThemeFileIncluded("ravia.theme.css"));

            var schemaOut = new StringWriter();
            var schemaErr = new StringWriter();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", appDir, "--format", "json"], schemaOut, schemaErr));
            Assert.Empty(schemaErr.ToString());

            // 2. ravia styles init preflights the POST-WRITE state (passing planned ravia.theme.css & Styles/*):
            //    Exists('ravia.theme.css') evaluates TRUE -> declines cleanly with exit code 2 BEFORE writing App.cs or any files!
            var initOut = new StringWriter();
            var initErr = new StringWriter();
            Assert.Equal(2, await StylesCommand.RunAsync(["init", "--project", appDir], initOut, initErr));
            Assert.Contains("ravia.theme.css", initErr.ToString(), StringComparison.Ordinal);
            Assert.Equal(initialAppCs, File.ReadAllText(appCsPath));
            Assert.False(File.Exists(Path.Combine(appDir, "ravia.theme.css")));
            Assert.False(Directory.Exists(Path.Combine(appDir, "Styles")));

            // 3. Also verify directory Exists('Styles') post-write preflight on a fresh project!
            File.WriteAllText(csprojPath, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaStylesheet Remove="Styles\Glass.ravia.css" Condition="Exists('Styles')" />
                  </ItemGroup>
                </Project>
                """);

            StylesProjectConfig diskDirConfig = StylesProjectConfig.Load(csprojPath, appDir);
            Assert.True(diskDirConfig.IsStylesheetIncluded("Styles/Glass.ravia.css"));

            initOut.GetStringBuilder().Clear();
            initErr.GetStringBuilder().Clear();
            Assert.Equal(2, await StylesCommand.RunAsync(["init", "--project", appDir], initOut, initErr));
            Assert.Contains("Glass", initErr.ToString(), StringComparison.Ordinal);
            Assert.Equal(initialAppCs, File.ReadAllText(appCsPath));
            Assert.False(Directory.Exists(Path.Combine(appDir, "Styles")));
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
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

    // =========================================================================
    // Round 5 Cross-Model Review Regression Tests (H15, H16, M50, M47)
    // =========================================================================

    [Fact]
    public async Task H15_Round5_CliStylesCommand_AtomicPreflightRevisionCheckAbortsOnExternalEditOrDeleteOfAppCs()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia-h15-r5-" + Guid.NewGuid().ToString("N"));
        try
        {
            // (a) External save modifies App.cs after first stylesheet create -> aborts cleanly without overwriting
            //     user's intervening App.cs edit AND rolls back earlier created files!
            string dirEdit = Path.Combine(tempRoot, "ExternalEditAppCs");
            string stylesDirEdit = Path.Combine(dirEdit, "Styles");
            Directory.CreateDirectory(dirEdit);
            string themeEditPath = Path.Combine(dirEdit, "ravia.theme.css");
            string defaultEditPath = Path.Combine(stylesDirEdit, "Default.ravia.css");
            string appCsEditPath = Path.Combine(dirEdit, "App.cs");
            const string originalAppCs = "// preflight App.cs";
            const string userSavedAppCs = "// user saved intervening edit to App.cs — MUST SURVIVE";
            File.WriteAllText(appCsEditPath, originalAppCs);
            byte[] preflightEditBytes = File.ReadAllBytes(appCsEditPath);

            var stderrEdit = new StringWriter();
            var filesEdit = new List<StylesInitFileEntry>();
            (bool okEdit, bool modEdit) = await StylesCommand.CommitPlannedWritesAsync(
                [
                    new(themeEditPath, StylesTemplates.ThemeCss + "\n", "create"),
                    new(defaultEditPath, StylesTemplates.DefaultSystemCss + "\n", "create"),
                    new(appCsEditPath, "// wired App.cs from stale preflight", "update", preflightEditBytes),
                ],
                stylesDirEdit,
                filesEdit,
                stderrEdit,
                CancellationToken.None,
                onAfterFileWrite: writtenPath =>
                {
                    if (string.Equals(writtenPath, themeEditPath, StringComparison.Ordinal))
                    {
                        File.WriteAllText(appCsEditPath, userSavedAppCs);
                    }

                    return Task.CompletedTask;
                });

            Assert.False(okEdit);
            Assert.False(modEdit);
            string errEdit = stderrEdit.ToString();
            Assert.Contains("modified externally", errEdit, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(appCsEditPath, errEdit, StringComparison.Ordinal);
            Assert.Equal(userSavedAppCs, File.ReadAllText(appCsEditPath));
            Assert.False(File.Exists(themeEditPath));
            Assert.False(File.Exists(defaultEditPath));
            Assert.False(Directory.Exists(stylesDirEdit));

            // (b) External deletion removes App.cs after first stylesheet create -> aborts cleanly without
            //     recreating deleted App.cs AND rolls back earlier created files!
            string dirDelete = Path.Combine(tempRoot, "ExternalDeleteAppCs");
            string stylesDirDelete = Path.Combine(dirDelete, "Styles");
            Directory.CreateDirectory(dirDelete);
            string themeDeletePath = Path.Combine(dirDelete, "ravia.theme.css");
            string defaultDeletePath = Path.Combine(stylesDirDelete, "Default.ravia.css");
            string appCsDeletePath = Path.Combine(dirDelete, "App.cs");
            File.WriteAllText(appCsDeletePath, originalAppCs);
            byte[] preflightDeleteBytes = File.ReadAllBytes(appCsDeletePath);

            var stderrDelete = new StringWriter();
            var filesDelete = new List<StylesInitFileEntry>();
            (bool okDelete, bool modDelete) = await StylesCommand.CommitPlannedWritesAsync(
                [
                    new(themeDeletePath, StylesTemplates.ThemeCss + "\n", "create"),
                    new(defaultDeletePath, StylesTemplates.DefaultSystemCss + "\n", "create"),
                    new(appCsDeletePath, "// wired App.cs must NOT recreate deleted file", "update", preflightDeleteBytes),
                ],
                stylesDirDelete,
                filesDelete,
                stderrDelete,
                CancellationToken.None,
                onAfterFileWrite: writtenPath =>
                {
                    if (string.Equals(writtenPath, themeDeletePath, StringComparison.Ordinal))
                    {
                        File.Delete(appCsDeletePath);
                    }

                    return Task.CompletedTask;
                });

            Assert.False(okDelete);
            Assert.False(modDelete);
            string errDelete = stderrDelete.ToString();
            Assert.Contains("deleted after preflight", errDelete, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(appCsDeletePath, errDelete, StringComparison.Ordinal);
            Assert.False(File.Exists(appCsDeletePath));
            Assert.False(File.Exists(themeDeletePath));
            Assert.False(File.Exists(defaultDeletePath));
            Assert.False(Directory.Exists(stylesDirDelete));
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task H16_Round5_CliStylesCommand_RevisionVerifiedRollbackPreservesExternalReplacementAndReportsFailure()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia-h16-r5-" + Guid.NewGuid().ToString("N"));
        try
        {
            // (a) After first write creates file 1, external actor replaces file 1's bytes AND creates conflicting file 2:
            //     rollback MUST leave external replacement of file 1 intact and report file 1 in stderr (never clean rollback)!
            string dirA = Path.Combine(tempRoot, "ReplacedCreatedFile");
            string stylesDirA = Path.Combine(dirA, "Styles");
            Directory.CreateDirectory(dirA);
            string file1Path = Path.Combine(dirA, "ravia.theme.css");
            string file2Path = Path.Combine(stylesDirA, "Default.ravia.css");
            const string externalReplacement1 = "/* externally replaced file 1 — rollback must NOT delete */";
            const string externalConflict2 = "/* externally created conflicting file 2 */";

            var stderrA = new StringWriter();
            var filesA = new List<StylesInitFileEntry>();
            (bool okA, bool modA) = await StylesCommand.CommitPlannedWritesAsync(
                [
                    new(file1Path, StylesTemplates.ThemeCss + "\n", "create"),
                    new(file2Path, StylesTemplates.DefaultSystemCss + "\n", "create"),
                ],
                stylesDirA,
                filesA,
                stderrA,
                CancellationToken.None,
                onAfterFileWrite: writtenPath =>
                {
                    if (string.Equals(writtenPath, file1Path, StringComparison.Ordinal))
                    {
                        File.WriteAllText(file1Path, externalReplacement1);
                        Directory.CreateDirectory(stylesDirA);
                        File.WriteAllText(file2Path, externalConflict2);
                    }

                    return Task.CompletedTask;
                },
                forceOverwrite: false);

            Assert.False(okA);
            Assert.False(modA);
            string errA = stderrA.ToString();
            Assert.Contains(file1Path, errA, StringComparison.Ordinal);
            Assert.Contains("externally modified", errA, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("all partial changes were rolled back", errA, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(file1Path));
            Assert.Equal(externalReplacement1, File.ReadAllText(file1Path));
            Assert.Equal(externalConflict2, File.ReadAllText(file2Path));

            // (b) Overwritten/updated file 1 is externally edited after our write, then file 2 collides:
            //     rollback MUST preserve external edit on file 1 and report file 1 in stderr!
            string dirB = Path.Combine(tempRoot, "ReplacedUpdatedFile");
            string stylesDirB = Path.Combine(dirB, "Styles");
            Directory.CreateDirectory(dirB);
            string appCsPath = Path.Combine(dirB, "App.cs");
            string themePath = Path.Combine(dirB, "ravia.theme.css");
            const string originalApp = "// original App.cs";
            const string externalAfterWriteApp = "// externally edited right after styles init wrote App.cs";
            File.WriteAllText(appCsPath, originalApp);
            byte[] preflightBytes = File.ReadAllBytes(appCsPath);

            var stderrB = new StringWriter();
            var filesB = new List<StylesInitFileEntry>();
            (bool okB, bool modB) = await StylesCommand.CommitPlannedWritesAsync(
                [
                    new(appCsPath, "// styles init updated App.cs", "update", preflightBytes),
                    new(themePath, StylesTemplates.ThemeCss + "\n", "create"),
                ],
                stylesDirB,
                filesB,
                stderrB,
                CancellationToken.None,
                onAfterFileWrite: writtenPath =>
                {
                    if (string.Equals(writtenPath, appCsPath, StringComparison.Ordinal))
                    {
                        File.WriteAllText(appCsPath, externalAfterWriteApp);
                        File.WriteAllText(themePath, externalConflict2);
                    }

                    return Task.CompletedTask;
                },
                forceOverwrite: false);

            Assert.False(okB);
            Assert.False(modB);
            string errB = stderrB.ToString();
            Assert.Contains(appCsPath, errB, StringComparison.Ordinal);
            Assert.Contains("externally modified", errB, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("all partial changes were rolled back", errB, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(externalAfterWriteApp, File.ReadAllText(appCsPath));
            Assert.Equal(externalConflict2, File.ReadAllText(themePath));
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public void M50_Round5_CliStylesProjectConfig_AssumedExistingFilesRespectCaseSensitivity()
    {
        string tempRoot = Path.Combine(GetCanonicalTempRoot(), "ravia-m50-r5-" + Guid.NewGuid().ToString("N"));
        try
        {
            string appDir = Path.Combine(tempRoot, "CaseSensitivePreflightApp");
            Directory.CreateDirectory(appDir);
            string csprojPath = Path.Combine(appDir, "CaseSensitivePreflightApp.csproj");
            string themePath = Path.Combine(appDir, "ravia.theme.css");
            File.WriteAllText(csprojPath, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                  </PropertyGroup>
                  <ItemGroup>
                    <AdditionalFiles Remove="ravia.theme.css" Condition="!Exists('RAVIA.THEME.CSS')" />
                  </ItemGroup>
                </Project>
                """);

            // Case-sensitive filesystem (e.g. case-sensitive APFS or Linux ext4):
            // planned lower-case 'ravia.theme.css' MUST NOT satisfy Exists('RAVIA.THEME.CSS'),
            // so !Exists('RAVIA.THEME.CSS') is TRUE and the removal fires!
            var assumedSensitive = new HashSet<string>(StringComparer.Ordinal) { themePath };
            StylesProjectConfig sensitiveCfg = StylesProjectConfig.Load(
                csprojPath,
                appDir,
                assumedExistingFiles: assumedSensitive,
                forceCaseSensitive: true);
            Assert.False(sensitiveCfg.IsThemeFileIncluded("ravia.theme.css"));

            // Case-insensitive filesystem (e.g. Windows NTFS or default macOS APFS):
            // planned lower-case 'ravia.theme.css' DOES satisfy Exists('RAVIA.THEME.CSS'),
            // so !Exists('RAVIA.THEME.CSS') is FALSE and ravia.theme.css stays included!
            var assumedInsensitive = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { themePath };
            StylesProjectConfig insensitiveCfg = StylesProjectConfig.Load(
                csprojPath,
                appDir,
                assumedExistingFiles: assumedInsensitive,
                forceCaseSensitive: false);
            Assert.True(insensitiveCfg.IsThemeFileIncluded("ravia.theme.css"));

            // Verify zero-write probe matches actual host filesystem behavior on the test directory.
            bool detected = StylesProjectConfig.DetectDirectoryCaseSensitivity(appDir, csprojPath);
            string toggledCsproj = Path.Combine(appDir, "caseSensitivePreflightApp.csproj");
            Assert.Equal(!File.Exists(toggledCsproj), detected);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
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

    [Fact]
    public async Task M53_M59_Round6_CliPreflightReadErrorReturnsExit2AndSeedsFullPathAndExtension()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia-r6-cli-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempRoot);
            string csprojPath = Path.Combine(tempRoot, "Demo.csproj");
            File.WriteAllText(csprojPath, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                  <ItemGroup>
                    <AdditionalFiles Remove="ravia.theme.css" Condition="'$(MSBuildProjectExtension)' == '.csproj' and Exists('$(MSBuildProjectFullPath)')" />
                  </ItemGroup>
                </Project>
                """);

            // M59: MSBuildProjectFullPath and MSBuildProjectExtension evaluate cleanly.
            StylesProjectConfig cfg = StylesProjectConfig.Load(csprojPath, tempRoot);
            Assert.False(cfg.IsThemeFileIncluded("ravia.theme.css"));

            // M53: locked existing theme file returns exit code 2 instead of throwing unhandled IOException.
            string appDir = Path.Combine(tempRoot, "LockedApp");
            Directory.CreateDirectory(appDir);
            File.WriteAllText(Path.Combine(appDir, "LockedApp.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            string appCsPath = Path.Combine(appDir, "App.cs");
            File.WriteAllText(appCsPath, "public static class App { public static void Configure(Ravia.RaviaAppBuilder b) { } }");
            string themePath = Path.Combine(appDir, "ravia.theme.css");
            File.WriteAllText(themePath, "@theme { --color-brand: #2563EB; }");

            using var themeLock = new FileStream(themePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();

            // Without --force: collision check succeeds without reading the locked file and returns exit 2.
            int codeNoForce = await StylesCommand.RunAsync(["init", "--project", appDir], stdout, stderr);
            Assert.Equal(2, codeNoForce);
            Assert.Contains("Refusing to overwrite", stderr.ToString(), StringComparison.Ordinal);

            // With --force: locked file read failure returns exit 2 cleanly (never escapes as IOException).
            using var stdout2 = new StringWriter();
            using var stderr2 = new StringWriter();
            int codeForce = await StylesCommand.RunAsync(["init", "--project", appDir, "--force"], stdout2, stderr2);
            Assert.Equal(2, codeForce);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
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

    private static CompiledStyleAssembly CompilePlainCSharpInMemory(
        string assemblyName,
        IReadOnlyList<(string FileName, string Source)> csharpSources)
    {
        var parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        var trees = new List<SyntaxTree>(csharpSources.Count + 1)
        {
            CSharpSyntaxTree.ParseText(
                "global using System;\nglobal using System.Collections.Generic;\nglobal using System.Linq;\nglobal using System.Threading;\nglobal using System.Threading.Tasks;\nglobal using Ravia;\n",
                parseOpts,
                path: "/mem/GlobalUsings.g.cs"),
        };
        for (int i = 0; i < csharpSources.Count; i++)
        {
            trees.Add(CSharpSyntaxTree.ParseText(csharpSources[i].Source, parseOpts, path: "/mem/" + csharpSources[i].FileName));
        }

        List<MetadataReference> refs = CollectMetadataReferences();
        CSharpCompilation compilation = CSharpCompilation.Create(
            assemblyName: assemblyName,
            syntaxTrees: trees,
            references: refs,
            options: new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                allowUnsafe: true,
                nullableContextOptions: NullableContextOptions.Enable));

        using var peStream = new MemoryStream();
        var emitResult = compilation.Emit(peStream);
        Assert.True(emitResult.Success, "EMIT DIAGS:\n" + string.Join(Environment.NewLine, emitResult.Diagnostics));

        peStream.Position = 0;
        var appAlc = new AssemblyLoadContext("E9bPlain_" + Guid.NewGuid().ToString("N"), isCollectible: true);
        Assembly appAsm = appAlc.LoadFromStream(peStream);
        return new CompiledStyleAssembly(appAlc, appAsm, new Dictionary<string, string>(StringComparer.Ordinal), ImmutableArray<Diagnostic>.Empty);
    }

    private static UiElementRef FindRefByKey(RaviaTestHost host, string testId)
    {
        UiElementRef? found = host.FindByKeyAsync(testId).GetAwaiter().GetResult();
        Assert.NotNull(found);
        return found!;
    }

    private static ElementNode FindNodeByKey(RaviaTestHost host, string testId)
    {
        UiElementRef found = FindRefByKey(host, testId);
        return host.Arena.ActiveNodes[(int)found.NodeIndex];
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

    private static void AssertSystemTokens(
        Type styleTokensType,
        string systemName,
        float spacingControl,
        float spacingCard,
        float spacingToolbar,
        float radiusControl,
        float radiusCard,
        float fontSizeBody,
        float fontSizeTitle)
    {
        Assert.Equal(spacingControl, ReadNestedTokenFloat(styleTokensType, systemName, "Spacing", "Control"));
        Assert.Equal(spacingCard, ReadNestedTokenFloat(styleTokensType, systemName, "Spacing", "Card"));
        Assert.Equal(spacingToolbar, ReadNestedTokenFloat(styleTokensType, systemName, "Spacing", "Toolbar"));
        Assert.Equal(radiusControl, ReadNestedTokenFloat(styleTokensType, systemName, "Radius", "Control"));
        Assert.Equal(radiusCard, ReadNestedTokenFloat(styleTokensType, systemName, "Radius", "Card"));
        Assert.Equal(fontSizeBody, ReadNestedTokenFloat(styleTokensType, systemName, "FontSize", "Body"));
        Assert.Equal(fontSizeTitle, ReadNestedTokenFloat(styleTokensType, systemName, "FontSize", "Title"));
    }

    private static void RunDotnet(string workingDirectory, string arguments, int timeoutMs = 180_000) =>
        _ = RunDotnetCapture(workingDirectory, arguments, timeoutMs);

    private static string RunDotnetCapture(string workingDirectory, string arguments, int timeoutMs = 180_000)
    {
        var psi = new ProcessStartInfo("dotnet", arguments)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start dotnet {arguments}");
        Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = proc.StandardError.ReadToEndAsync();

        if (!proc.WaitForExit(timeoutMs))
        {
            string? killFailure = null;
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            catch (Exception ex)
            {
                killFailure = $"{ex.GetType().Name}: {ex.Message}";
            }

            bool exitedAfterKill = proc.WaitForExit(10_000);
            DrainProcessStreamsBounded(proc, stdoutTask, stderrTask, graceMs: 5_000);
            string partialOut = TryGetCompletedOutput(stdoutTask);
            string partialErr = TryGetCompletedOutput(stderrTask);
            string killSummary = killFailure is null ? "ok" : $"failed ({killFailure})";
            Assert.Fail(
                $"Timed out after {timeoutMs}ms running: dotnet {arguments} " +
                $"(kill: {killSummary}, exitedAfterKill: {exitedAfterKill})\nSTDOUT:\n{partialOut}\nSTDERR:\n{partialErr}");
        }

        bool exitedCleanly = proc.WaitForExit(10_000);
        DrainProcessStreamsBounded(proc, stdoutTask, stderrTask, graceMs: 5_000);
        string stdout = TryGetCompletedOutput(stdoutTask);
        string stderr = TryGetCompletedOutput(stderrTask);
        Assert.True(
            exitedCleanly && proc.ExitCode == 0,
            $"dotnet {arguments} failed (exit {(exitedCleanly ? proc.ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) : "unknown/hung")}):\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
        return stdout;
    }

    private static void DrainProcessStreamsBounded(
        Process proc,
        Task<string> stdoutTask,
        Task<string> stderrTask,
        int graceMs)
    {
        try
        {
            if (Task.WhenAll(stdoutTask, stderrTask).Wait(graceMs))
            {
                return;
            }
        }
        catch
        {
            return;
        }

        // Pipes remained held (e.g. orphaned grandchild process): close stream handles so reads abort cleanly.
        try { proc.StandardOutput.Close(); } catch { }
        try { proc.StandardError.Close(); } catch { }
        try { _ = Task.WhenAll(stdoutTask, stderrTask).Wait(1_000); } catch { }
    }

    private static string TryGetCompletedOutput(Task<string> streamTask)
    {
        if (streamTask.IsCompletedSuccessfully)
        {
            return streamTask.Result;
        }

        if (streamTask.IsFaulted)
        {
            return $"<stream read error: {streamTask.Exception?.GetBaseException().Message}>";
        }

        return "<stream remained open after grace timeout>";
    }

    private static string GetCanonicalTempRoot()
    {
        string raw = Path.GetFullPath(Path.GetTempPath());
        // macOS links /tmp and /var to /private. MSBuild mixes the two spellings, which hides ravia.theme.css from the generator.
        if (OperatingSystem.IsMacOS()
            && (raw.StartsWith("/tmp/", StringComparison.Ordinal) || raw.StartsWith("/var/", StringComparison.Ordinal)))
        {
            string privatePath = "/private" + raw;
            if (Directory.Exists(privatePath))
            {
                return privatePath;
            }
        }

        return raw;
    }

    private static void TryDeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Best-effort cleanup of temp directory.
        }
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

    private static string FindCompilerAssemblyPath()
    {
        string repoRoot = FindRepoRoot();
#if DEBUG
        string[] configs = ["Debug", "Release"];
#else
        string[] configs = ["Release", "Debug"];
#endif
        for (int i = 0; i < configs.Length; i++)
        {
            string candidate = Path.Combine(repoRoot, "src", "Ravia.Compiler", "bin", configs[i], "netstandard2.0", "Ravia.Compiler.dll");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("Could not locate Ravia.Compiler.dll under src/Ravia.Compiler/bin/.");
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
        string compilerDllPath = FindCompilerAssemblyPath();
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
            typeof(Ravia.Web.RaviaWebCssRegistry),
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
