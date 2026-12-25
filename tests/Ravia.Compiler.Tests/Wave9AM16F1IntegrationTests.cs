using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;
using Xunit;
using CompilerHash = Ravia.Compiler.Styling.StyleIdentityHash;
using RuntimeHash = Ravia.StyleIdentityHash;

namespace Ravia.Compiler.Tests;

/// <summary>
/// Wave 9A Milestone Integration Proof <c>F1</c> (<c>A9a + B9a</c>):
/// verifies end-to-end contract parity between the Lane B stylesheet parser/resolver
/// (<see cref="ComponentStyleParser"/>, <see cref="ComponentStyleResolver"/>, <see cref="CustomThemeParser"/>)
/// and the Lane A typed style runtime (<see cref="StyleOverride"/>, <see cref="ImmutableStyleProvider"/>,
/// <see cref="ComponentStyleContext"/>, <see cref="StyleImpactClassifier"/>) before Wave 9B codegen emits C#.
/// </summary>
public sealed class Wave9AM16F1IntegrationTests
{
    private const string RootThemeCss = """
        @theme {
          --color-surface: #1e293b;
          --color-accent: #3b82f6;
          --color-accent-hover: #2563eb;
          --color-text: #f8fafc;
          --color-border: #334155;
          --spacing-control: 8px;
          --spacing-pad: var(--spacing-control);
          --radius-control: 8px;
          --font-size-body: 14px;
        }
        """;

    [Fact]
    public void F1_IdentityHashParity_MatchesByteForByteAcrossAllDomains()
    {
        (string Prefix, string Name, bool Lower)[] cases =
        [
            ("system:", "Default", true),
            ("system:", "Glass", true),
            ("system:", "Compact", true),
            ("target:ravia/", "Button", false),
            ("target:ravia/", "Card", false),
            ("target:", "Acme/Meter", false),
            ("part:", "thumb", false),
            ("part:", "track", false),
            ("scope:", "editor", false),
            ("variant:", "primary", false),
            ("class:", "surface", false),
        ];

        foreach ((string prefix, string name, bool lower) in cases)
        {
            ulong compilerId = CompilerHash.Compute(prefix, name, lower);
            ulong runtimeId = RuntimeHash.Compute(prefix.AsSpan(), name.AsSpan(), lower);
            Assert.NotEqual(0UL, compilerId);
            Assert.Equal(runtimeId, compilerId);
        }

        // Cross-check typed runtime ID wrappers directly.
        Assert.Equal(DesignSystemId.FromName("Compact").Value, CompilerHash.Compute("system:", "compact", asciiLowercase: true));
        Assert.Equal(StyleTargetId.ForPrimitive("Button").Value, CompilerHash.Compute("target:ravia/", "Button", asciiLowercase: false));
        Assert.Equal(StyleTargetId.ForQualified("Acme/Meter").Value, CompilerHash.Compute("target:", "Acme/Meter", asciiLowercase: false));
        Assert.Equal(StylePartId.FromName("thumb").Value, CompilerHash.Compute("part:", "thumb", asciiLowercase: false));
        Assert.Equal(StyleScopeId.FromName("editor").Value, CompilerHash.Compute("scope:", "editor", asciiLowercase: false));
        Assert.Equal(StyleVariantId.FromName("primary").Value, CompilerHash.Compute("variant:", "primary", asciiLowercase: false));
        Assert.Equal(StyleClassId.FromName("surface").Value, CompilerHash.Compute("class:", "surface", asciiLowercase: false));
    }

    [Fact]
    public void F1_NonColorAliases_ReEvaluatePerDesignSystemAndResolveThroughImmutableProvider()
    {
        CustomThemeModel theme = ParseRootTheme(RootThemeCss);
        Assert.True(theme.Diagnostics.IsEmpty);

        const string defaultCss = """
            Button {
              padding: var(--spacing-pad);
              border-radius: var(--radius-control);
              font-size: var(--font-size-body);
              background: var(--color-accent);
              color: var(--color-text);
            }
            """;

        const string compactCss = """
            @theme {
              --spacing-control: 4px;
              --radius-control: 4px;
              --font-size-body: 12px;
            }
            Button {
              padding: var(--spacing-pad);
              border-radius: var(--radius-control);
              font-size: var(--font-size-body);
              background: var(--color-accent);
              color: var(--color-text);
            }
            """;

        const string glassCss = """
            @theme {
              --radius-control: 16px;
            }
            Button {
              padding: var(--spacing-pad);
              border-radius: var(--radius-control);
              font-size: var(--font-size-body);
              @apply backdrop-glass-md shadow-inner;
            }
            """;

        ResolvedStylesheetCatalog catalog = ResolveCatalog(
            theme,
            new StylesheetSourceFile("Styles/Default.ravia.css", "Default", defaultCss),
            new StylesheetSourceFile("Styles/Compact.ravia.css", "Compact", compactCss),
            new StylesheetSourceFile("Styles/Glass.ravia.css", "Glass", glassCss));

        Assert.True(catalog.Diagnostics.IsEmpty);

        ImmutableStyleProvider defaultProvider = BuildProvider(catalog, "Default");
        ImmutableStyleProvider compactProvider = BuildProvider(catalog, "Compact");
        ImmutableStyleProvider glassProvider = BuildProvider(catalog, "Glass");

        StyleTargetId buttonTarget = StyleTargetId.ForPrimitive("Button");
        StyleOverride resolvedDefault = ResolveRoot(defaultProvider, buttonTarget);
        StyleOverride resolvedCompact = ResolveRoot(compactProvider, buttonTarget);
        StyleOverride resolvedGlass = ResolveRoot(glassProvider, buttonTarget);

        Assert.Equal(Edges.All(8f), resolvedDefault.Values.Padding);
        Assert.Equal(Corners.All(8f), resolvedDefault.Values.BorderRadius);
        Assert.Equal(14f, resolvedDefault.Values.FontSize);

        // Per-system @theme override of --spacing-control re-evaluated root alias --spacing-pad: var(--spacing-control) -> 4px!
        Assert.Equal(Edges.All(4f), resolvedCompact.Values.Padding);
        Assert.Equal(Corners.All(4f), resolvedCompact.Values.BorderRadius);
        Assert.Equal(12f, resolvedCompact.Values.FontSize);

        // Glass inherited root --spacing-pad (8px) while overriding --radius-control (16px) and attaching LiquidGlass + InnerShadow.
        Assert.Equal(Edges.All(8f), resolvedGlass.Values.Padding);
        Assert.Equal(Corners.All(16f), resolvedGlass.Values.BorderRadius);
        Assert.True(resolvedGlass.HasFxPatch);
        Assert.Equal(GpuFxKind.LiquidGlass, resolvedGlass.FxPatch.BackdropFxKind);
        Assert.True((resolvedGlass.FxPatch.Mask & NodeFxPatchMask.InnerShadow) != 0);

        // Provider switch between Default and Compact carries Metrics | Layout | Paint (font-size, padding, radius/colors).
        StyleImpact switchImpact = StyleImpactClassifier.ClassifyProviderSwitch(defaultProvider, compactProvider);
        Assert.True((switchImpact & StyleImpact.Metrics) != 0);
        Assert.True((switchImpact & StyleImpact.Layout) != 0);
        Assert.True((switchImpact & StyleImpact.Paint) != 0);
        Assert.Equal(StyleImpact.None, StyleImpactClassifier.ClassifyProviderSwitch(defaultProvider, defaultProvider));
    }

    [Fact]
    public void F1_PropertyMasksAndExplicitClears_MatchBitForBitAcrossCompilerAndRuntime()
    {
        CustomThemeModel theme = ParseRootTheme(RootThemeCss);
        Assert.True(theme.Diagnostics.IsEmpty);

        const string css = """
            Card {
              @apply px-5 p-4;
            }
            Card.uniform {
              @apply px-5;
              padding: 16px;
            }
            Box {
              padding: 4px 8px;
              padding-left: 0px;
              border-color: var(--color-border);
              @apply border-0;
            }
            Box.topBorder {
              @apply border-0 border-t-2;
            }
            Panel {
              @apply backdrop-glass-md shadow-inner shadow-md ring-2;
            }
            Panel.noGlass {
              @apply backdrop-glass-none;
            }
            Panel.noInner {
              @apply shadow-inner-none;
            }
            Panel.noOuter {
              @apply shadow-none;
            }
            Badge {
              background: var(--color-surface);
            }
            """;

        ResolvedStylesheetCatalog catalog = ResolveCatalog(
            theme,
            new StylesheetSourceFile("Styles/Default.ravia.css", "Default", css));
        Assert.True(catalog.Diagnostics.IsEmpty);

        // 1. Verify bit-for-bit StyleOverrideMask parity on every resolved rule patch.
        Assert.True(catalog.TryGetSystem("Default", out ResolvedStyleSystem sys));
        foreach (ResolvedStyleRule rule in sys.Rules)
        {
            foreach (ResolvedStyleBucket bucket in rule.Buckets)
            {
                StyleOverride runtimePatch = TranslatePatch(bucket.Patch);
                Assert.Equal(bucket.Patch.StyleOverrideMaskBits, (ulong)runtimePatch.Mask);
            }
        }

        ImmutableStyleProvider provider = BuildProvider(catalog, "Default");

        // 2. Utility cascade rank (r0 p-4 < r1 px-5 => py=16, px=20 regardless of token order)
        //    vs. source-order direct CSS declaration after @apply (padding: 16px overrides px-5).
        StyleTargetId cardTarget = StyleTargetId.ForPrimitive("Card");
        StyleOverride cardBase = ResolveRoot(provider, cardTarget);
        Assert.Equal(new Edges(16f, 20f, 16f, 20f), cardBase.Values.Padding);

        StyleOverride cardUniform = ResolveRoot(provider, cardTarget, StyleVariantId.FromName("uniform"));
        Assert.Equal(new Edges(16f, 16f, 16f, 16f), cardUniform.Values.Padding);

        // 3. Explicit per-edge padding clear + border-0 clearing base uniform & per-side borders while keeping border-color.
        //    Apply uniform border first, then per-side overrides, and assert per-side widths are seeded BEFORE resolution!
        StyleOverride baseWithPerSideBorders = StyleOverride.Empty
            .WithPadding(Edges.All(12f))
            .WithBorderWidth(2f)
            .WithBorderTop(3f)
            .WithBorderBottom(3f);
        Assert.Equal(NodeLayoutExt.EncodePx16(3f), baseWithPerSideBorders.LayoutPatch.BorderTopPx16);
        Assert.Equal(NodeLayoutExt.EncodePx16(3f), baseWithPerSideBorders.LayoutPatch.BorderBottomPx16);
        Assert.Equal(NodeLayoutPatchMask.None, baseWithPerSideBorders.LayoutPatch.Mask & NodeLayoutPatchMask.ClearPerSideBorders);

        StyleTargetId boxTarget = StyleTargetId.ForPrimitive("Box");
        StyleOverride boxResolved = ResolveRoot(provider, boxTarget, visualDefaults: baseWithPerSideBorders);
        Assert.Equal(new Edges(4f, 8f, 4f, 0f), boxResolved.Values.Padding);
        Assert.Equal(0f, boxResolved.Values.BorderWidth);
        Assert.True((boxResolved.LayoutPatch.Mask & NodeLayoutPatchMask.ClearPerSideBorders) != 0);
        Assert.Equal(0, boxResolved.LayoutPatch.BorderTopPx16);
        Assert.Equal(0, boxResolved.LayoutPatch.BorderBottomPx16);
        Assert.True((boxResolved.Mask & StyleOverrideMask.BorderColor) != 0);

        // border-0 followed by border-t-2 restores only top border (2px = 32 in Q12.4) while zeroing other sides.
        StyleOverride boxTopBorder = ResolveRoot(provider, boxTarget, StyleVariantId.FromName("topBorder"), visualDefaults: baseWithPerSideBorders);
        Assert.Equal(NodeLayoutExt.EncodePx16(2f), boxTopBorder.LayoutPatch.BorderTopPx16);
        Assert.Equal(0, boxTopBorder.LayoutPatch.BorderBottomPx16);

        // 4. FX and shadow clears stay strictly isolated across channels.
        StyleTargetId panelTarget = StyleTargetId.ForPrimitive("Panel");
        StyleOverride panelNoGlass = ResolveRoot(provider, panelTarget, StyleVariantId.FromName("noGlass"));
        Assert.True((panelNoGlass.FxPatch.Mask & NodeFxPatchMask.ClearBackdropGlass) != 0);
        Assert.Equal(NodeFxPatchMask.None, panelNoGlass.FxPatch.Mask & NodeFxPatchMask.BackdropGlass);
        Assert.True((panelNoGlass.FxPatch.Mask & NodeFxPatchMask.InnerShadow) != 0);

        StyleOverride panelNoInner = ResolveRoot(provider, panelTarget, StyleVariantId.FromName("noInner"));
        Assert.True((panelNoInner.FxPatch.Mask & NodeFxPatchMask.ClearInnerShadow) != 0);
        Assert.Equal(NodeFxPatchMask.None, panelNoInner.FxPatch.Mask & NodeFxPatchMask.InnerShadow);
        Assert.True((panelNoInner.FxPatch.Mask & NodeFxPatchMask.BackdropGlass) != 0);

        StyleOverride panelNoOuter = ResolveRoot(provider, panelTarget, StyleVariantId.FromName("noOuter"));
        Assert.Equal(0f, panelNoOuter.Values.ShadowBlur);
        Assert.Equal(ColorToken.Transparent, panelNoOuter.Values.ShadowColor);
        Assert.True((panelNoOuter.Effects.Mask & NodeEffectPatchMask.ClearExtraShadows) != 0);
        Assert.True((panelNoOuter.Effects.Mask & NodeEffectPatchMask.RingShadow) != 0);
        Assert.True((panelNoOuter.FxPatch.Mask & NodeFxPatchMask.InnerShadow) != 0);

        // 5. Solid background clears any base GradientSpec.
        StyleOverride baseWithGradient = StyleOverride.Empty.WithGradient(
            GradientSpec.Linear(90f, ColorToken.FromHexRgba(0xFF0000FFu), ColorToken.FromHexRgba(0x00FF00FFu)));
        StyleOverride badgeResolved = ResolveRoot(provider, StyleTargetId.ForPrimitive("Badge"), visualDefaults: baseWithGradient);
        Assert.True(badgeResolved.GradientCleared);
        Assert.False(badgeResolved.Gradient.IsActive);
        Assert.Equal(StyleImpact.Paint, StyleImpactClassifier.Classify(in badgeResolved));
    }

    [Fact]
    public void F1_ConditionalBucketsRtlPeersAndImpactParity_WithZeroGcLookup()
    {
        CustomThemeModel theme = ParseRootTheme(RootThemeCss);
        Assert.True(theme.Diagnostics.IsEmpty);

        const string css = """
            Acme/Button {
              @apply ps-4 pe-2;
              background: var(--color-accent);
              @apply sm:hover:bg-[#2563eb] disabled:opacity-50;
            }
            """;

        ResolvedStylesheetCatalog catalog = ResolveCatalog(
            theme,
            new StylesheetSourceFile("Styles/Default.ravia.css", "Default", css));
        Assert.True(catalog.Diagnostics.IsEmpty);

        Assert.True(catalog.TryGetSystem("Default", out ResolvedStyleSystem sys));
        Assert.True(sys.TryGetRule("Acme/Button", null, null, null, out ResolvedStyleRule btnRule));
        Assert.True(btnRule.TryGetBucket(StyleConditionBucketKind.Base, StyleBreakpointBucketKind.None, out ResolvedStyleBucket baseBucket));

        // Verify logical inline padding produces exact LTR and RTL peer StyleOverrides.
        Assert.NotNull(baseBucket.RtlPeer);
        StyleOverride ltrPatch = TranslatePatch(baseBucket.Patch);
        StyleOverride rtlPatch = TranslatePatch(baseBucket.RtlPeer!);
        Assert.Equal(16f, ltrPatch.Values.Padding.Left);
        Assert.Equal(8f, ltrPatch.Values.Padding.Right);
        Assert.Equal(8f, rtlPatch.Values.Padding.Left);
        Assert.Equal(16f, rtlPatch.Values.Padding.Right);
        Assert.Equal(ltrPatch.Mask, rtlPatch.Mask);

        // Verify ColorToken-only patch classifies as Paint (never PaletteOnly).
        StyleOverride colorOnly = StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent));
        Assert.Equal(StyleImpact.Paint, StyleImpactClassifier.Classify(in colorOnly));
        Assert.True(StylePropertySchema.TryGetProperty("background", out StylePropertySchemaEntry desc));
        Assert.Equal(StylePropertyImpactKind.Paint, desc.Impact);

        ImmutableStyleProvider provider = BuildProvider(catalog, "Default");
        StyleTargetId buttonTarget = StyleTargetId.ForQualified("Acme/Button");

        // Verify sm:hover: resolves over base and disabled: resolves over sm:hover: in LVHFA order.
        StyleOverride smHover = new ComponentStyleContext(
            provider, buttonTarget, StyleVariantId.None, false, StyleConditionFlags.Hover, StyleBreakpointBucket.Sm, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None, StyleClassId.None, out StyleImpact hoverImpact);
        Assert.Equal(ColorToken.FromHexRgba(0x2563EBFFu), smHover.Values.Background);
        Assert.Equal(StyleImpact.Layout | StyleImpact.Paint, hoverImpact);

        StyleOverride smHoverDisabled = new ComponentStyleContext(
            provider, buttonTarget, StyleVariantId.None, false, StyleConditionFlags.Hover | StyleConditionFlags.Disabled, StyleBreakpointBucket.Sm, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(0.5f, smHoverDisabled.VisualEffect.Opacity, precision: 3);
        Assert.Equal(ColorToken.FromHexRgba(0x2563EBFFu), smHoverDisabled.Values.Background);

        // Warmed steady-state 0 B GC proof across the translated provider.
        var ctx = new ComponentStyleContext(
            provider, buttonTarget, StyleVariantId.None, false, StyleConditionFlags.Hover, StyleBreakpointBucket.Sm, StyleScopeChain.Empty);
        _ = ctx.ResolveRoot(in StyleOverride.None, in StyleOverride.None, StyleClassId.None, out _);

        long before = GC.GetAllocatedBytesForCurrentThread();
        StyleOverride steady = default;
        StyleImpact steadyImpact = StyleImpact.None;
        for (int i = 0; i < 64; i++)
        {
            steady = ctx.ResolveRoot(in StyleOverride.None, in StyleOverride.None, StyleClassId.None, out StyleImpact imp);
            steadyImpact |= imp;
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
        Assert.Equal(ColorToken.FromHexRgba(0x2563EBFFu), steady.Values.Background);
        Assert.Equal(StyleImpact.Layout | StyleImpact.Paint, steadyImpact);
    }

    [Fact]
    public void F1_CanonicalTargetMergeStandaloneShadowsBlurAndBgNone_PreserveExactMasks()
    {
        CustomThemeModel theme = ParseRootTheme(RootThemeCss + "\n@theme { --color-brand: #ec4899; }\n");
        Assert.True(theme.Diagnostics.IsEmpty);

        const string css = """
            Button {
              padding: 4px;
              @apply ring-2 ring-brand hover:ring-4;
            }
            ravia/Button {
              padding-left: 12px;
            }
            Card {
              @apply shadow-md;
            }
            Card.tinted {
              @apply shadow-brand;
            }
            Card.blurred {
              @apply backdrop-blur-md backdrop-saturate-150 blur-sm;
            }
            Card.noBg {
              @apply bg-none;
            }
            """;

        ResolvedStylesheetCatalog catalog = ResolveCatalog(
            theme,
            new StylesheetSourceFile("Styles/Default.ravia.css", "Default", css));
        Assert.True(catalog.Diagnostics.IsEmpty);

        // Verify bit-for-bit mask parity on standalone shadow-md, shadow-brand, blur, bg-none, and merged Button.
        Assert.True(catalog.TryGetSystem("Default", out ResolvedStyleSystem sys));
        foreach (ResolvedStyleRule rule in sys.Rules)
        {
            foreach (ResolvedStyleBucket bucket in rule.Buckets)
            {
                StyleOverride translated = TranslatePatch(bucket.Patch);
                Assert.Equal(bucket.Patch.StyleOverrideMaskBits, (ulong)translated.Mask);
            }
        }

        // Building ImmutableStyleProvider must NOT throw duplicate key for Button + ravia/Button.
        ImmutableStyleProvider provider = BuildProvider(catalog, "Default");

        // Button + ravia/Button merged in source order: padding=(4,4,4,12), and hover:ring-4 preserves ring-brand!
        StyleOverride btnHover = new ComponentStyleContext(
            provider, StyleTargetId.ForPrimitive("Button"), StyleVariantId.None, false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(new Edges(4f, 4f, 4f, 12f), btnHover.Values.Padding);
        Assert.Equal(4f, btnHover.Effects.RingShadow.SpreadPx);
        Assert.False(btnHover.Effects.RingShadow.Color.IsLiteral);
        Assert.True(btnHover.Effects.RingShadow.Color.PaletteIndex >= 24);
        Assert.NotEqual(ColorToken.FromTheme(ThemeColorId.FocusRing), btnHover.Effects.RingShadow.Color);

        // Standalone shadow-md must NOT set StyleOverrideMask.Effects; color-only shadow-brand must only set ShadowColor!
        StyleTargetId cardTarget = StyleTargetId.ForPrimitive("Card");
        StyleOverride cardShadow = ResolveRoot(provider, cardTarget);
        Assert.Equal(StyleOverrideMask.None, cardShadow.Mask & StyleOverrideMask.Effects);
        Assert.True(cardShadow.Values.ShadowBlur > 0f);

        StyleOverride cardTinted = ResolveRoot(provider, cardTarget, StyleVariantId.FromName("tinted"));
        Assert.True(cardTinted.Values.ShadowBlur > 0f); // inherited geometry preserved
        Assert.False(cardTinted.Values.ShadowColor.IsLiteral);
        Assert.True(cardTinted.Values.ShadowColor.PaletteIndex >= 24); // brand color applied

        // Blur channels translate accurately.
        StyleOverride cardBlurred = ResolveRoot(provider, cardTarget, StyleVariantId.FromName("blurred"));
        Assert.True(cardBlurred.Effects.BackdropBlurPx > 0f);
        Assert.Equal(1.5f, cardBlurred.Effects.BackdropSaturation, precision: 3);
        Assert.True(cardBlurred.Effects.ForegroundBlurPx > 0f);

        // Standalone @apply bg-none clears base gradient without touching solid Background mask.
        StyleOverride baseWithGradient = StyleOverride.Empty.WithGradient(
            GradientSpec.Linear(90f, ColorToken.FromHexRgba(0xFF0000FFu), ColorToken.FromHexRgba(0x00FF00FFu)));
        StyleOverride cardNoBg = ResolveRoot(provider, cardTarget, StyleVariantId.FromName("noBg"), visualDefaults: baseWithGradient);
        Assert.True(cardNoBg.GradientCleared);
        Assert.False(cardNoBg.Gradient.IsActive);
    }

    [Fact]
    public void F1_FollowUpReviewRegressions_BreakpointCascadeHelpersFxChannelsAndResets()
    {
        CustomThemeModel theme = ParseRootTheme(RootThemeCss + "\n@theme { --color-brand: #ec4899; }\n");
        Assert.True(theme.Diagnostics.IsEmpty);

        const string css = """
            .interactive {
              @apply ring-2 ring-brand hover:ring-4;
            }
            Button.bpBrand {
              @apply hover:ring-0 sm:ring-2 sm:ring-brand sm:hover:ring-4;
            }
            Button.bpClear {
              @apply hover:ring-2 hover:ring-brand sm:ring-0 sm:hover:ring-4;
            }
            Button.helperCleared {
              @apply interactive;
              @apply ring-0;
            }
            Button.shadowResetPreset {
              @apply shadow-none;
              @apply shadow-md;
            }
            Button.ringClearThenTint {
              @apply ring-2;
              @apply hover:ring-0;
              @apply hover:ring-brand;
            }
            Button.innerInherit {
              @apply shadow-inner shadow-inner-brand hover:shadow-inner-lg;
            }
            Button.fxShimmerGlow {
              @apply animate-shimmer ring-glow;
            }
            Button.fxClearGlow {
              @apply animate-shimmer ring-glow;
              @apply hover:ring-glow-none;
            }
            """;

        ResolvedStylesheetCatalog catalog = ResolveCatalog(
            theme,
            new StylesheetSourceFile("Styles/Default.ravia.css", "Default", css));
        Assert.True(catalog.Diagnostics.IsEmpty);

        ImmutableStyleProvider provider = BuildProvider(catalog, "Default");
        StyleTargetId btn = StyleTargetId.ForPrimitive("Button");

        // Finding 1a (State-outer, Breakpoint-inner): Base(None..Sm) [sm:ring-2 sm:ring-brand] -> Hover(None) [hover:ring-0 clears brand]
        // -> Hover(Sm) [sm:hover:ring-4 restores visible FocusRing default]; and when base clears instead (ring-0 sm:ring-2 sm:ring-brand),
        // sm:hover:ring-4 preserves brand!
        StyleOverride bpBrand = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("bpBrand"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.Sm, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(4f, bpBrand.Effects.RingShadow.SpreadPx);
        Assert.True(bpBrand.Effects.RingShadow.Color.IsVisible);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), bpBrand.Effects.RingShadow.Color);

        // Finding 1b: hover:ring-2 hover:ring-brand sm:ring-0 sm:hover:ring-4 -> at (Hover, Sm),
        // Base(Sm) sm:ring-0 runs BEFORE Hover(None) hover:ring-2 hover:ring-brand -> Hover(Sm) sm:hover:ring-4 preserves brand!
        StyleOverride bpClear = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("bpClear"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.Sm, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(4f, bpClear.Effects.RingShadow.SpreadPx);
        Assert.True(bpClear.Effects.RingShadow.Color.IsVisible);
        Assert.True(!bpClear.Effects.RingShadow.Color.IsLiteral && bpClear.Effects.RingShadow.Color.PaletteIndex >= 24);

        // Finding 2: .interactive + ring-0 -> Hover keeps visible FocusRing default!
        StyleOverride helperCleared = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("helperCleared"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(4f, helperCleared.Effects.RingShadow.SpreadPx);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), helperCleared.Effects.RingShadow.Color);

        // Finding 5: shadow-none followed by shadow-md translates without mask mismatch and clears extra shadows!
        StyleOverride shadowResetPreset = ResolveRoot(provider, btn, StyleVariantId.FromName("shadowResetPreset"));
        Assert.True(shadowResetPreset.Values.ShadowBlur > 0f);
        Assert.True((shadowResetPreset.Effects.Mask & NodeEffectPatchMask.ClearExtraShadows) != 0);

        // Finding 6: ring-2 + hover:ring-0 + hover:ring-brand clears hover ring geometry (SpreadPx == 0)!
        StyleOverride ringClearThenTint = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("ringClearThenTint"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(0f, ringClearThenTint.Effects.RingShadow.SpreadPx);

        // Finding 7: shadow-inner shadow-inner-brand hover:shadow-inner-lg preserves brand color end-to-end!
        StyleOverride innerBase = ResolveRoot(provider, btn, StyleVariantId.FromName("innerInherit"));
        StyleOverride innerHover = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("innerInherit"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.True(innerBase.FxPatch.InnerShadow.Color.IsVisible);
        Assert.True(innerHover.FxPatch.InnerShadow.Color.IsVisible);
        Assert.Equal(innerBase.FxPatch.InnerShadow.Color, innerHover.FxPatch.InnerShadow.Color);
        Assert.True(innerHover.FxPatch.InnerShadow.BlurPx > innerBase.FxPatch.InnerShadow.BlurPx);

        // Finding 8: animate-shimmer + ring-glow + ring-glow-none translate with full FxPatch mask validation!
        StyleOverride fxOn = ResolveRoot(provider, btn, StyleVariantId.FromName("fxShimmerGlow"));
        Assert.True((fxOn.FxPatch.Mask & NodeFxPatchMask.Shimmer) != 0);
        Assert.True((fxOn.FxPatch.Mask & NodeFxPatchMask.RingGlow) != 0);
        StyleOverride fxHoverClear = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("fxClearGlow"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.True((fxHoverClear.FxPatch.Mask & NodeFxPatchMask.Shimmer) != 0);
        Assert.Equal(NodeFxPatchMask.None, fxHoverClear.FxPatch.Mask & NodeFxPatchMask.RingGlow);
        Assert.True((fxHoverClear.FxPatch.Mask & NodeFxPatchMask.ClearRingGlow) != 0);
    }

    [Fact]
    public void F1_Round3Regressions_SimultaneousStatesResetThenTintBackdropResetAndTintOnlyFx()
    {
        CustomThemeModel theme = ParseRootTheme(RootThemeCss + "\n@theme { --color-brand: #ec4899; }\n");
        Assert.True(theme.Diagnostics.IsEmpty);

        const string css = """
            Button.simStates {
              @apply ring-2 ring-brand hover:ring-0 focus:ring-4;
            }
            Button.crossBpHoverClear {
              @apply ring-2 ring-brand hover:ring-0 sm:ring-4;
            }
            Button.ringClearThenTintBase {
              @apply ring-0;
              @apply ring-brand;
              @apply hover:ring-4;
            }
            Button.innerClearThenTintBase {
              @apply shadow-inner-none;
              @apply shadow-inner-brand;
              @apply hover:shadow-inner-lg;
            }
            Button.backdropResetHover {
              @apply backdrop-saturate-150;
              @apply hover:backdrop-blur-none;
              @apply hover:backdrop-blur-md;
            }
            Button.tintOnlyInner {
              @apply shadow-inner hover:shadow-inner-brand;
            }
            Button.tintOnlyShimmerGlow {
              @apply animate-shimmer ring-glow hover:shimmer-brand hover:ring-glow-brand;
            }
            """;

        ResolvedStylesheetCatalog catalog = ResolveCatalog(
            theme,
            new StylesheetSourceFile("Styles/Default.ravia.css", "Default", css));
        Assert.True(catalog.Diagnostics.IsEmpty);

        ImmutableStyleProvider provider = BuildProvider(catalog, "Default");
        StyleTargetId btn = StyleTargetId.ForPrimitive("Button");

        // Finding 1a: Focus-only preserves brand; Hover + Focus (where hover:ring-0 cleared brand) restores visible FocusRing (never invisible!).
        StyleOverride focusOnly = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("simStates"), false, StyleConditionFlags.Focus, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(4f, focusOnly.Effects.RingShadow.SpreadPx);
        Assert.True(!focusOnly.Effects.RingShadow.Color.IsLiteral && focusOnly.Effects.RingShadow.Color.PaletteIndex >= 24);

        StyleOverride hoverFocus = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("simStates"), false, StyleConditionFlags.Hover | StyleConditionFlags.Focus, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(4f, hoverFocus.Effects.RingShadow.SpreadPx);
        Assert.True(hoverFocus.Effects.RingShadow.Color.IsVisible);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), hoverFocus.Effects.RingShadow.Color);

        // Finding 1b (State-outer, Breakpoint-inner): Sm-only preserves brand (4px); Sm + Hover applies hover:ring-0 AFTER sm:ring-4 (cleared!).
        StyleOverride smOnly = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("crossBpHoverClear"), false, StyleConditionFlags.None, StyleBreakpointBucket.Sm, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(4f, smOnly.Effects.RingShadow.SpreadPx);
        Assert.True(!smOnly.Effects.RingShadow.Color.IsLiteral && smOnly.Effects.RingShadow.Color.PaletteIndex >= 24);

        StyleOverride smHover = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("crossBpHoverClear"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.Sm, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(0f, smHover.Effects.RingShadow.SpreadPx);

        // Finding 3a & 3b: Clear -> explicit color in base -> geometry restored on hover preserves brand!
        StyleOverride ringRestored = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("ringClearThenTintBase"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(4f, ringRestored.Effects.RingShadow.SpreadPx);
        Assert.True(!ringRestored.Effects.RingShadow.Color.IsLiteral && ringRestored.Effects.RingShadow.Color.PaletteIndex >= 24);

        StyleOverride innerRestored = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("innerClearThenTintBase"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.True(innerRestored.FxPatch.InnerShadow.Color.IsVisible);
        Assert.True(!innerRestored.FxPatch.InnerShadow.Color.IsLiteral && innerRestored.FxPatch.InnerShadow.Color.PaletteIndex >= 24);

        // Finding 4: BackdropBlurResetPrior resets inherited saturation (1.5 -> 1.0) when hover sets blur-md!
        StyleOverride bdHover = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("backdropResetHover"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(12f, bdHover.Effects.BackdropBlurPx);
        Assert.Equal(1f, bdHover.Effects.BackdropSaturation, precision: 3);

        // Finding 5: Tint-only hover updates on InnerShadow, Shimmer, and RingGlow preserve geometry + apply brand color!
        StyleOverride tintInner = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("tintOnlyInner"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.True((tintInner.FxPatch.Mask & NodeFxPatchMask.InnerShadow) != 0);
        Assert.True(tintInner.FxPatch.InnerShadow.BlurPx > 0f);
        Assert.True(!tintInner.FxPatch.InnerShadow.Color.IsLiteral && tintInner.FxPatch.InnerShadow.Color.PaletteIndex >= 24);

        StyleOverride tintFx = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("tintOnlyShimmerGlow"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.True((tintFx.FxPatch.Mask & NodeFxPatchMask.Shimmer) != 0);
        Assert.True(!tintFx.FxPatch.ShimmerColor.IsLiteral && tintFx.FxPatch.ShimmerColor.PaletteIndex >= 24);
        Assert.True((tintFx.FxPatch.Mask & NodeFxPatchMask.RingGlow) != 0);
        Assert.True(!tintFx.FxPatch.RingGlowColor.IsLiteral && tintFx.FxPatch.RingGlowColor.PaletteIndex >= 24);
    }

    [Fact]
    public void F1_Round4ArchitecturalInvariants_AllEightInvariantsAndExactReproductions()
    {
        CustomThemeModel theme = ParseRootTheme(RootThemeCss + "\n@theme { --color-brand: #ec4899; }\n");
        Assert.True(theme.Diagnostics.IsEmpty);

        const string css = """
            Button.r4RingBp {
              @apply ring-2;
              @apply hover:ring-0;
              @apply hover:ring-brand;
              @apply sm:hover:ring-4;
            }
            Card {
              @apply ring-2;
            }
            Card.primary {
              @apply ring-0;
              @apply ring-brand;
              @apply hover:ring-4;
            }
            Button.r4TintHoverFocus {
              @apply shadow-inner hover:shadow-inner-lg focus:shadow-inner-brand;
            }
            Button.r4TintClearedPersist {
              @apply shadow-inner hover:shadow-inner-none focus:shadow-inner-brand;
            }
            Acme/Button.r4InactiveWithout {
              @apply ring-2 ring-brand hover:ring-accent sm:ring-4;
            }
            Acme/Button.r4InactiveWithDisabled {
              @apply ring-2 ring-brand hover:ring-accent disabled:ring-0 sm:ring-4;
            }
            Button.r4OuterShadowResetTint {
              @apply shadow-none;
              @apply shadow-brand;
              @apply hover:shadow-md;
            }
            Button.r4BackdropClearSat {
              @apply backdrop-blur-md;
              @apply hover:backdrop-blur-none;
              @apply hover:backdrop-saturate-150;
            }
            Button.r4BackdropClearBlur {
              @apply backdrop-saturate-150;
              @apply hover:backdrop-blur-none;
              @apply hover:backdrop-blur-md;
            }
            """;

        ResolvedStylesheetCatalog catalog = ResolveCatalog(
            theme,
            new StylesheetSourceFile("Styles/Default.ravia.css", "Default", css));
        Assert.True(catalog.Diagnostics.IsEmpty);

        ImmutableStyleProvider provider = BuildProvider(catalog, "Default");
        StyleTargetId btn = StyleTargetId.ForPrimitive("Button");
        StyleTargetId card = StyleTargetId.ForPrimitive("Card");

        // Finding 1a: ring-2 + hover:ring-0 + hover:ring-brand + sm:hover:ring-4 -> visible 4px brand ring!
        StyleOverride r4RingBp = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("r4RingBp"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.Sm, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(4f, r4RingBp.Effects.RingShadow.SpreadPx);
        Assert.True(r4RingBp.Effects.RingShadow.Color.IsVisible);
        Assert.True(!r4RingBp.Effects.RingShadow.Color.IsLiteral && r4RingBp.Effects.RingShadow.Color.PaletteIndex >= 24);

        // Finding 1b: Card (ring-2) + Card.primary (ring-0; ring-brand; hover:ring-4) -> visible 4px brand ring!
        StyleOverride cardHover = new ComponentStyleContext(
            provider, card, StyleVariantId.FromName("primary"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(4f, cardHover.Effects.RingShadow.SpreadPx);
        Assert.True(cardHover.Effects.RingShadow.Color.IsVisible);
        Assert.True(!cardHover.Effects.RingShadow.Color.IsLiteral && cardHover.Effects.RingShadow.Color.PaletteIndex >= 24);

        // Finding 2a (Tint isolation): shadow-inner hover:shadow-inner-lg focus:shadow-inner-brand
        //   Hover + Focus preserves Hover's 16px blur AND applies Focus's brand color!
        StyleOverride innerHoverFocus = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("r4TintHoverFocus"), false, StyleConditionFlags.Hover | StyleConditionFlags.Focus, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(16f, innerHoverFocus.FxPatch.InnerShadow.BlurPx);
        Assert.True(!innerHoverFocus.FxPatch.InnerShadow.Color.IsLiteral && innerHoverFocus.FxPatch.InnerShadow.Color.PaletteIndex >= 24);

        // Finding 2b (Clear persistence): shadow-inner hover:shadow-inner-none focus:shadow-inner-brand
        //   Hover + Focus does NOT reactivate cleared inner shadow!
        StyleOverride innerClearedFocus = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("r4TintClearedPersist"), false, StyleConditionFlags.Hover | StyleConditionFlags.Focus, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(NodeFxPatchMask.None, innerClearedFocus.FxPatch.Mask & NodeFxPatchMask.InnerShadow);
        Assert.True((innerClearedFocus.FxPatch.Mask & NodeFxPatchMask.ClearInnerShadow) != 0);

        // Finding 3 (Inactive-condition independence): adding inactive disabled:ring-0 MUST NOT change Sm+Hover accent ring!
        StyleTargetId acmeBtn = StyleTargetId.ForQualified("Acme/Button");
        StyleOverride withoutDisabled = new ComponentStyleContext(
            provider, acmeBtn, StyleVariantId.FromName("r4InactiveWithout"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.Sm, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        StyleOverride withInactiveDisabled = new ComponentStyleContext(
            provider, acmeBtn, StyleVariantId.FromName("r4InactiveWithDisabled"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.Sm, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), withoutDisabled.Effects.RingShadow.Color);
        Assert.Equal(withoutDisabled.Effects.RingShadow, withInactiveDisabled.Effects.RingShadow);
        // And when Disabled IS active alongside Hover at Sm, disabled:ring-0 overrides sm:ring-4 and hover:ring-accent (cleared!).
        StyleOverride withActiveDisabled = new ComponentStyleContext(
            provider, acmeBtn, StyleVariantId.FromName("r4InactiveWithDisabled"), false, StyleConditionFlags.Hover | StyleConditionFlags.Disabled, StyleBreakpointBucket.Sm, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(0f, withActiveDisabled.Effects.RingShadow.SpreadPx);

        // Finding 4: shadow-none; shadow-brand; hover:shadow-md -> visible brand outer shadow on Hover!
        StyleOverride outerRestored = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("r4OuterShadowResetTint"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.True(outerRestored.Values.ShadowBlur > 0f);
        Assert.True(outerRestored.Values.ShadowColor.IsVisible);
        Assert.True(!outerRestored.Values.ShadowColor.IsLiteral && outerRestored.Values.ShadowColor.PaletteIndex >= 24);

        // Finding 5: Backdrop reset followed by saturation-only clears blur to 0; reset followed by blur-only clears saturation to 1!
        StyleOverride bdClearSat = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("r4BackdropClearSat"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(0f, bdClearSat.Effects.BackdropBlurPx);
        Assert.Equal(NodeEffectPatchMask.None, bdClearSat.Effects.Mask & NodeEffectPatchMask.BackdropBlur);
        Assert.Equal(1.5f, bdClearSat.Effects.BackdropSaturation, precision: 3);
        Assert.True((bdClearSat.Effects.Mask & NodeEffectPatchMask.BackdropSaturation) != 0);

        StyleOverride bdClearBlur = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("r4BackdropClearBlur"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(12f, bdClearBlur.Effects.BackdropBlurPx);
        Assert.Equal(1f, bdClearBlur.Effects.BackdropSaturation, precision: 3);
        Assert.Equal(NodeEffectPatchMask.None, bdClearBlur.Effects.Mask & NodeEffectPatchMask.BackdropSaturation);
    }

    [Fact]
    public void F1_Round5Regressions_FluentBuilderFallbackAndResetThenPresetAllChannels()
    {
        CustomThemeModel theme = ParseRootTheme("""
            @theme {
              --color-brand: #0ea5e9;
            }
            """);

        const string css = """
            Button.r5ShadowOpacity {
              @apply shadow-md shadow-brand hover:shadow-lg hover:opacity-50;
            }
            Button.r5ShadowRing {
              @apply shadow-md shadow-brand hover:shadow-lg hover:ring-2;
            }
            Button.r5ResetRing {
              @apply ring-2 ring-brand;
              @apply hover:ring-0;
              @apply hover:ring-4;
            }
            Button.r5ResetShadow {
              @apply shadow-md shadow-brand;
              @apply hover:shadow-none;
              @apply hover:shadow-lg;
            }
            Button.r5ResetInner {
              @apply shadow-inner shadow-inner-brand;
              @apply hover:shadow-inner-none;
              @apply hover:shadow-inner-lg;
            }
            Button.r5ResetShimmer {
              @apply animate-shimmer shimmer-brand;
              @apply hover:animate-shimmer-none;
              @apply hover:animate-shimmer;
            }
            Button.r5ResetGlow {
              @apply ring-glow ring-glow-brand;
              @apply hover:ring-glow-none;
              @apply hover:ring-glow;
            }
            """;

        ResolvedStylesheetCatalog catalog = ResolveCatalog(
            theme,
            new StylesheetSourceFile("Styles/Default.ravia.css", "Default", css));
        Assert.True(catalog.Diagnostics.IsEmpty);

        ImmutableStyleProvider provider = BuildProvider(catalog, "Default");
        StyleTargetId btn = StyleTargetId.ForPrimitive("Button");

        // Finding 1: Adding unrelated hover:opacity-50 or hover:ring-2 preserves outer-shadow fallback inheritance of Brand!
        StyleOverride shadowOpacity = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("r5ShadowOpacity"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(0.5f, shadowOpacity.VisualEffect.Opacity, precision: 3);
        Assert.True(!shadowOpacity.Values.ShadowColor.IsLiteral && shadowOpacity.Values.ShadowColor.PaletteIndex >= 24);

        StyleOverride shadowRing = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("r5ShadowRing"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(2f, shadowRing.Effects.RingShadow.SpreadPx);
        Assert.True(!shadowRing.Values.ShadowColor.IsLiteral && shadowRing.Values.ShadowColor.PaletteIndex >= 24);

        // Finding 4: Explicit reset-then-preset across all 5 channels restores preset defaults instead of leaking prior Brand color!
        StyleOverride resetRing = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("r5ResetRing"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(4f, resetRing.Effects.RingShadow.SpreadPx);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), resetRing.Effects.RingShadow.Color);

        StyleOverride resetShadow = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("r5ResetShadow"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Shadow), resetShadow.Values.ShadowColor);

        StyleOverride resetInner = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("r5ResetInner"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(16f, resetInner.FxPatch.InnerShadow.BlurPx);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Shadow), resetInner.FxPatch.InnerShadow.Color);

        StyleOverride resetShimmer = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("r5ResetShimmer"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(ColorToken.FromHexRgba(0xFFFFFF44u), resetShimmer.FxPatch.ShimmerColor);

        StyleOverride resetGlow = new ComponentStyleContext(
            provider, btn, StyleVariantId.FromName("r5ResetGlow"), false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty)
            .ResolveRoot(in StyleOverride.None, in StyleOverride.None);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), resetGlow.FxPatch.RingGlowColor);
    }

    private static CustomThemeModel ParseRootTheme(string css) =>
        CustomThemeParser.Parse(EquatableArray<ThemeSourceFile>.FromList([new ThemeSourceFile("ravia.theme.css", css, isCss: true)]));

    private static ResolvedStylesheetCatalog ResolveCatalog(CustomThemeModel theme, params StylesheetSourceFile[] files)
    {
        var parsed = new List<ParsedStylesheetDocument>(files.Length);
        foreach (StylesheetSourceFile file in files)
        {
            parsed.Add(ComponentStyleParser.Parse(file));
        }

        return ComponentStyleResolver.Resolve(EquatableArray<ParsedStylesheetDocument>.FromList(parsed), theme);
    }

    private static StyleOverride ResolveRoot(
        ImmutableStyleProvider provider,
        StyleTargetId target,
        StyleVariantId variant = default,
        StyleOverride visualDefaults = default)
    {
        var ctx = new ComponentStyleContext(
            provider,
            target,
            variant,
            isUnstyled: false,
            activeConditions: StyleConditionFlags.None,
            breakpoint: StyleBreakpointBucket.None,
            scopes: StyleScopeChain.Empty);
        return ctx.ResolveRoot(in visualDefaults, in StyleOverride.None);
    }

    private static ImmutableStyleProvider BuildProvider(ResolvedStylesheetCatalog catalog, string systemName)
    {
        Assert.True(catalog.TryGetSystem(systemName, out ResolvedStyleSystem system));
        var ruleEntries = new List<StyleRuleEntry>();
        foreach (ResolvedStyleRule rule in system.Rules)
        {
            foreach (ResolvedStyleBucket bucket in rule.Buckets)
            {
                var key = new StyleRuleLookupKey(
                    new StyleTargetId(rule.IdentityHash),
                    new StylePartId(rule.PartHash),
                    new StyleScopeId(rule.ScopeHash),
                    new StyleVariantId(rule.VariantHash),
                    (StyleConditionBucket)bucket.Condition,
                    (StyleBreakpointBucket)bucket.Breakpoint);
                StyleOverride patch = TranslatePatch(bucket.Patch);
                ruleEntries.Add(new StyleRuleEntry(key, in patch));
            }
        }

        var classEntries = new List<StylePublicClassEntry>();
        foreach (ResolvedStyleRule cls in system.Classes)
        {
            foreach (ResolvedStyleBucket bucket in cls.Buckets)
            {
                StyleOverride patch = TranslatePatch(bucket.Patch);
                classEntries.Add(new StylePublicClassEntry(
                    new StyleClassId(cls.IdentityHash),
                    (StyleConditionBucket)bucket.Condition,
                    (StyleBreakpointBucket)bucket.Breakpoint,
                    in patch));
            }
        }

        return ImmutableStyleProvider.Create(
            new DesignSystemId(system.SystemIdHash),
            system.Name,
            version: 1u,
            rules: ruleEntries.ToArray(),
            publicClasses: classEntries.ToArray());
    }

    private static StyleOverride TranslatePatch(ResolvedStylePatch p)
    {
        StyleOverride o = StyleOverride.Empty;
        var m = (StyleOverrideMask)p.StyleOverrideMaskBits;

        if ((m & StyleOverrideMask.PaddingTop) != 0) o = o.WithPaddingTop(p.PaddingTop);
        if ((m & StyleOverrideMask.PaddingRight) != 0) o = o.WithPaddingRight(p.PaddingRight);
        if ((m & StyleOverrideMask.PaddingBottom) != 0) o = o.WithPaddingBottom(p.PaddingBottom);
        if ((m & StyleOverrideMask.PaddingLeft) != 0) o = o.WithPaddingLeft(p.PaddingLeft);

        if ((m & StyleOverrideMask.MarginTop) != 0) o = o.WithMarginTop(p.MarginTop);
        if ((m & StyleOverrideMask.MarginRight) != 0) o = o.WithMarginRight(p.MarginRight);
        if ((m & StyleOverrideMask.MarginBottom) != 0) o = o.WithMarginBottom(p.MarginBottom);
        if ((m & StyleOverrideMask.MarginLeft) != 0) o = o.WithMarginLeft(p.MarginLeft);

        if ((m & StyleOverrideMask.RadiusTopLeft) != 0) o = o.WithRadiusTopLeft(p.RadiusTopLeft);
        if ((m & StyleOverrideMask.RadiusTopRight) != 0) o = o.WithRadiusTopRight(p.RadiusTopRight);
        if ((m & StyleOverrideMask.RadiusBottomRight) != 0) o = o.WithRadiusBottomRight(p.RadiusBottomRight);
        if ((m & StyleOverrideMask.RadiusBottomLeft) != 0) o = o.WithRadiusBottomLeft(p.RadiusBottomLeft);

        if ((m & StyleOverrideMask.BorderWidth) != 0) o = o.WithBorderWidth(p.BorderWidth);
        if ((m & StyleOverrideMask.FontSize) != 0) o = o.WithFontSize(p.FontSize);
        if ((m & StyleOverrideMask.LineHeight) != 0) o = o.WithLineHeight(p.LineHeight);
        if ((m & StyleOverrideMask.FontWeight) != 0) o = o.WithFontWeight(p.FontWeight);

        if ((m & StyleOverrideMask.Background) != 0)
        {
            ColorToken bg = TranslateColor(p.Background);
            o = (p.EffectFlags & ResolvedNodeEffectFlags.GradientCleared) != 0
                ? o.WithSolidBackground(bg)
                : o.WithBackground(bg);
        }

        if ((m & StyleOverrideMask.BorderColor) != 0) o = o.WithBorderColor(TranslateColor(p.BorderColor));
        if ((m & StyleOverrideMask.TextColor) != 0) o = o.WithTextColor(TranslateColor(p.TextColor));

        if ((p.EffectFlags & ResolvedNodeEffectFlags.GradientCleared) != 0 && (m & StyleOverrideMask.Background) == 0)
        {
            GradientSpec none = GradientSpec.None;
            Style curValues = o.Values;
            o = new StyleOverride(
                in curValues,
                o.Mask | StyleOverrideMask.Gradient,
                in o.VisualEffect,
                in o.NodeExt,
                in none,
                gradientCleared: true,
                in o.Effects,
                in o.LayoutPatch,
                in o.FxPatch);
        }

        if ((p.EffectFlags & ResolvedNodeEffectFlags.ShadowCleared) != 0)
        {
            o = o.ClearOuterShadow();
            if ((p.EffectFlags & ResolvedNodeEffectFlags.ShadowColorExplicit) != 0)
            {
                Style sv = o.Values;
                sv.ShadowColor = TranslateColor(p.ShadowColor);
                o = new StyleOverride(
                    in sv,
                    o.Mask | StyleOverrideMask.ShadowColor,
                    in o.VisualEffect,
                    in o.NodeExt,
                    in o.Gradient,
                    o.GradientCleared,
                    in o.Effects,
                    in o.LayoutPatch,
                    in o.FxPatch);
            }
        }
        else
        {
            if ((p.EffectFlags & ResolvedNodeEffectFlags.ShadowResetPrior) != 0)
            {
                var clearExtra = new NodeEffectPatch(NodeEffectPatchMask.ClearExtraShadows);
                o = o.WithEffectPatch(in clearExtra);
            }

            const StyleOverrideMask shadowMask =
                StyleOverrideMask.ShadowOffsetX | StyleOverrideMask.ShadowOffsetY |
                StyleOverrideMask.ShadowBlur | StyleOverrideMask.ShadowSpread | StyleOverrideMask.ShadowColor;
            StyleOverrideMask activeShadowBits = m & shadowMask;
            if (activeShadowBits != StyleOverrideMask.None)
            {
                Style sv = o.Values;
                if ((activeShadowBits & StyleOverrideMask.ShadowOffsetX) != 0) sv.ShadowOffsetX = p.ShadowOffsetX;
                if ((activeShadowBits & StyleOverrideMask.ShadowOffsetY) != 0) sv.ShadowOffsetY = p.ShadowOffsetY;
                if ((activeShadowBits & StyleOverrideMask.ShadowBlur) != 0) sv.ShadowBlur = p.ShadowBlur;
                if ((activeShadowBits & StyleOverrideMask.ShadowSpread) != 0) sv.ShadowSpread = p.ShadowSpread;
                if ((activeShadowBits & StyleOverrideMask.ShadowColor) != 0) sv.ShadowColor = TranslateColor(p.ShadowColor);
                bool shadowFallback = (activeShadowBits & StyleOverrideMask.ShadowColor) != 0 &&
                                      (p.EffectFlags & (ResolvedNodeEffectFlags.ShadowColorExplicit | ResolvedNodeEffectFlags.ShadowResetPrior)) == 0;
                o = new StyleOverride(
                    in sv,
                    o.Mask | activeShadowBits,
                    in o.VisualEffect,
                    in o.NodeExt,
                    in o.Gradient,
                    o.GradientCleared,
                    in o.Effects,
                    in o.LayoutPatch,
                    in o.FxPatch);
                if (shadowFallback)
                {
                    o = o.WithShadowColorFallback(true);
                }
            }
        }

        if ((m & StyleOverrideMask.Opacity) != 0) o = o.WithOpacity(p.Opacity);

        // Effects (Ring, BackdropBlur, BackdropSaturation, ForegroundBlur)
        if ((p.EffectFlags & ResolvedNodeEffectFlags.RingCleared) != 0)
        {
            NodeEffectPatchMask ringMask = NodeEffectPatchMask.RingShadow;
            ColorToken ringColor = default;
            if ((p.EffectFlags & ResolvedNodeEffectFlags.RingColorSet) != 0)
            {
                ringMask |= (p.EffectFlags & ResolvedNodeEffectFlags.RingColorExplicit) != 0
                    ? NodeEffectPatchMask.RingColor
                    : NodeEffectPatchMask.RingColorFallback;
                ringColor = TranslateColor(p.RingColor);
            }

            var ringClear = new NodeEffectPatch(ringMask, ringShadow: new ExtraShadow(0f, 0f, 0f, 0f, ringColor));
            o = o.WithEffectPatch(in ringClear);
        }
        else if ((p.EffectFlags & ResolvedNodeEffectFlags.RingSet) != 0)
        {
            NodeEffectPatchMask ringMask = NodeEffectPatchMask.RingShadow;
            ColorToken ringColor = default;
            if ((p.EffectFlags & ResolvedNodeEffectFlags.RingColorSet) != 0)
            {
                ringMask |= (p.EffectFlags & (ResolvedNodeEffectFlags.RingColorExplicit | ResolvedNodeEffectFlags.RingResetPrior)) != 0
                    ? NodeEffectPatchMask.RingColor
                    : NodeEffectPatchMask.RingColorFallback;
                ringColor = TranslateColor(p.RingColor);
            }

            var ringDelta = new NodeEffectPatch(ringMask, ringShadow: new ExtraShadow(0f, 0f, 0f, p.RingSpreadPx, ringColor));
            o = o.WithEffectPatch(in ringDelta);
        }
        else if ((p.EffectFlags & ResolvedNodeEffectFlags.RingColorSet) != 0)
        {
            var ringColorOnly = new NodeEffectPatch(
                NodeEffectPatchMask.RingColor,
                ringShadow: new ExtraShadow(0f, 0f, 0f, 0f, TranslateColor(p.RingColor)));
            o = o.WithEffectPatch(in ringColorOnly);
        }

        bool bdClear = (p.EffectFlags & (ResolvedNodeEffectFlags.BackdropBlurCleared | ResolvedNodeEffectFlags.BackdropBlurResetPrior)) != 0;
        bool bdBlur = (p.EffectFlags & ResolvedNodeEffectFlags.BackdropBlurCleared) == 0 && (p.EffectFlags & ResolvedNodeEffectFlags.BackdropBlurPxSet) != 0;
        bool bdSat = (p.EffectFlags & ResolvedNodeEffectFlags.BackdropBlurCleared) == 0 && (p.EffectFlags & ResolvedNodeEffectFlags.BackdropSaturationSet) != 0;
        if (bdClear || bdBlur || bdSat)
        {
            NodeEffectPatchMask bdMask = NodeEffectPatchMask.None;
            if (bdClear) bdMask |= NodeEffectPatchMask.ClearBackdrop;
            if (bdBlur) bdMask |= NodeEffectPatchMask.BackdropBlur;
            if (bdSat) bdMask |= NodeEffectPatchMask.BackdropSaturation;
            var bdDelta = new NodeEffectPatch(
                bdMask,
                backdropBlurPx: bdBlur ? p.BackdropBlurPx : 0f,
                backdropSaturation: bdSat ? p.BackdropSaturation : 1f);
            o = o.WithEffectPatch(in bdDelta);
        }

        if ((p.EffectFlags & ResolvedNodeEffectFlags.ForegroundBlurSet) != 0)
        {
            o = o.WithBlur(p.ForegroundBlurPx);
        }

        // LayoutPatch (direction, text-align-physical, per-side borders & clear)
        if (p.LayoutPatch.Mask != ResolvedNodeLayoutPatchMask.None)
        {
            if ((p.LayoutPatch.Mask & ResolvedNodeLayoutPatchMask.TextDirection) != 0 &&
                p.LayoutPatch.TextDirection is not null &&
                Enum.TryParse<TextDirection>(p.LayoutPatch.TextDirection, ignoreCase: false, out TextDirection parsedDir))
            {
                o = o.WithTextDirection(parsedDir);
            }

            if ((p.LayoutPatch.Mask & ResolvedNodeLayoutPatchMask.TextAlignPhysical) != 0)
            {
                o = o.WithTextAlignPhysical(p.LayoutPatch.TextAlignPhysical);
            }

            if ((p.LayoutPatch.Mask & ResolvedNodeLayoutPatchMask.ClearPerSideBorders) != 0)
            {
                var clearLayout = new NodeLayoutPatch { Mask = NodeLayoutPatchMask.ClearPerSideBorders };
                o = o.WithLayoutPatch(in clearLayout);
            }

            if ((p.LayoutPatch.Mask & ResolvedNodeLayoutPatchMask.BorderTop) != 0) o = o.WithBorderTop(p.LayoutPatch.BorderTopPx);
            if ((p.LayoutPatch.Mask & ResolvedNodeLayoutPatchMask.BorderRight) != 0) o = o.WithBorderRight(p.LayoutPatch.BorderRightPx);
            if ((p.LayoutPatch.Mask & ResolvedNodeLayoutPatchMask.BorderBottom) != 0) o = o.WithBorderBottom(p.LayoutPatch.BorderBottomPx);
            if ((p.LayoutPatch.Mask & ResolvedNodeLayoutPatchMask.BorderLeft) != 0) o = o.WithBorderLeft(p.LayoutPatch.BorderLeftPx);
        }

        // FxPatch (Liquid/Fluted Glass, InnerShadow, Dither, Grain, Shimmer, RingGlow + clears)
        if (p.FxPatch.Mask != ResolvedNodeFxPatchMask.None)
        {
            ResolvedNodeFxPatch fx = p.FxPatch;
            if ((fx.Mask & ResolvedNodeFxPatchMask.ClearBackdropGlass) != 0) o = o.ClearBackdropGlass();
            if ((fx.Mask & ResolvedNodeFxPatchMask.BackdropGlass) != 0)
            {
                if (string.Equals(fx.BackdropFxKind, "FlutedGlass", StringComparison.Ordinal))
                {
                    o = o.WithFlutedGlass(fx.GlassParam0, fx.GlassParam1, fx.GlassParam2, fx.GlassParam3 > 0f);
                }
                else
                {
                    o = o.WithLiquidGlass(fx.GlassParam0, fx.GlassParam1, fx.GlassParam2, fx.GlassParam3);
                }
            }

            if ((fx.Mask & (ResolvedNodeFxPatchMask.ClearInnerShadow | ResolvedNodeFxPatchMask.InnerShadow | ResolvedNodeFxPatchMask.InnerShadowColor)) != 0)
            {
                NodeFxPatchMask innerMask = NodeFxPatchMask.None;
                if ((fx.Mask & ResolvedNodeFxPatchMask.ClearInnerShadow) != 0) innerMask |= NodeFxPatchMask.ClearInnerShadow;
                if ((fx.Mask & ResolvedNodeFxPatchMask.InnerShadow) != 0) innerMask |= NodeFxPatchMask.InnerShadow;
                if ((fx.Mask & ResolvedNodeFxPatchMask.InnerShadowColor) != 0)
                {
                    innerMask |= (p.EffectFlags & (ResolvedNodeEffectFlags.InnerShadowColorExplicit | ResolvedNodeEffectFlags.InnerShadowResetPrior)) != 0
                        ? NodeFxPatchMask.InnerShadowColor
                        : NodeFxPatchMask.InnerShadowColorFallback;
                }

                var innerDelta = new NodeFxPatch(
                    innerMask,
                    innerShadow: new InnerShadow(
                        fx.InnerShadowOffsetX,
                        fx.InnerShadowOffsetY,
                        fx.InnerShadowBlur,
                        fx.InnerShadowSpread,
                        TranslateColor(fx.InnerShadowColor)));
                o = o.WithFxPatch(in innerDelta);
            }

            if ((fx.Mask & ResolvedNodeFxPatchMask.ClearDither) != 0) o = o.WithDither(false);
            else if ((fx.Mask & ResolvedNodeFxPatchMask.Dither) != 0) o = o.WithDither(true);

            if ((fx.Mask & ResolvedNodeFxPatchMask.ClearGrain) != 0) o = o.WithGrain(0f);
            else if ((fx.Mask & ResolvedNodeFxPatchMask.Grain) != 0) o = o.WithGrain(fx.GrainIntensity);

            if ((fx.Mask & (ResolvedNodeFxPatchMask.ClearShimmer | ResolvedNodeFxPatchMask.Shimmer | ResolvedNodeFxPatchMask.ShimmerColor)) != 0)
            {
                NodeFxPatchMask shimmerMask = NodeFxPatchMask.None;
                if ((fx.Mask & ResolvedNodeFxPatchMask.ClearShimmer) != 0) shimmerMask |= NodeFxPatchMask.ClearShimmer;
                if ((fx.Mask & ResolvedNodeFxPatchMask.Shimmer) != 0) shimmerMask |= NodeFxPatchMask.Shimmer;
                if ((fx.Mask & ResolvedNodeFxPatchMask.ShimmerColor) != 0)
                {
                    shimmerMask |= (p.EffectFlags & (ResolvedNodeEffectFlags.ShimmerColorExplicit | ResolvedNodeEffectFlags.ShimmerResetPrior)) != 0
                        ? NodeFxPatchMask.ShimmerColor
                        : NodeFxPatchMask.ShimmerColorFallback;
                }

                var shimmerDelta = new NodeFxPatch(
                    shimmerMask,
                    shimmerSpeed: fx.ShimmerSpeed,
                    shimmerAngleRad: fx.ShimmerAngleRad,
                    shimmerColor: TranslateColor(fx.ShimmerColor));
                o = o.WithFxPatch(in shimmerDelta);
            }

            if ((fx.Mask & (ResolvedNodeFxPatchMask.ClearRingGlow | ResolvedNodeFxPatchMask.RingGlow | ResolvedNodeFxPatchMask.RingGlowColor)) != 0)
            {
                NodeFxPatchMask glowMask = NodeFxPatchMask.None;
                if ((fx.Mask & ResolvedNodeFxPatchMask.ClearRingGlow) != 0) glowMask |= NodeFxPatchMask.ClearRingGlow;
                if ((fx.Mask & ResolvedNodeFxPatchMask.RingGlow) != 0) glowMask |= NodeFxPatchMask.RingGlow;
                if ((fx.Mask & ResolvedNodeFxPatchMask.RingGlowColor) != 0)
                {
                    glowMask |= (p.EffectFlags & (ResolvedNodeEffectFlags.RingGlowColorExplicit | ResolvedNodeEffectFlags.RingGlowResetPrior)) != 0
                        ? NodeFxPatchMask.RingGlowColor
                        : NodeFxPatchMask.RingGlowColorFallback;
                }

                var glowDelta = new NodeFxPatch(
                    glowMask,
                    ringGlowRadiusPx: fx.RingGlowRadiusPx,
                    ringGlowIntensity: fx.RingGlowIntensity,
                    ringGlowColor: TranslateColor(fx.RingGlowColor));
                o = o.WithFxPatch(in glowDelta);
            }
        }

        // Fail loudly if the compiler produced any mask bit (StyleOverride, LayoutPatch, or FxPatch) not handled by this translator.
        if ((ulong)o.Mask != p.StyleOverrideMaskBits)
        {
            throw new NotSupportedException(
                $"F1 translator StyleOverrideMask mismatch: compiler=0x{p.StyleOverrideMaskBits:X16}, runtime=0x{(ulong)o.Mask:X16}.");
        }

        // StyleOverride normalizes (BorderWidth + ClearPerSideBorders + partial side) into BorderSidesAll.
        uint expectedLayoutMask = (uint)p.LayoutPatch.Mask;
        uint actualLayoutMask = (uint)o.LayoutPatch.Mask;
        if ((m & StyleOverrideMask.BorderWidth) != 0 &&
            (p.LayoutPatch.Mask & ResolvedNodeLayoutPatchMask.ClearPerSideBorders) != 0 &&
            (p.LayoutPatch.Mask & ResolvedNodeLayoutPatchMask.BorderSidesAll) != 0)
        {
            expectedLayoutMask = (expectedLayoutMask & ~(uint)ResolvedNodeLayoutPatchMask.ClearPerSideBorders) | (uint)NodeLayoutPatchMask.BorderSidesAll;
        }

        if (actualLayoutMask != expectedLayoutMask)
        {
            throw new NotSupportedException(
                $"F1 translator LayoutPatch mask mismatch: compiler=0x{expectedLayoutMask:X8}, runtime=0x{actualLayoutMask:X8}.");
        }

        // Validate full 18-bit FxPatch mask parity (including ClearBackdrop -> ClearBackdropGlass propagation and explicit vs fallback color bits).
        NodeFxPatchMask expectedFx = (NodeFxPatchMask)((uint)p.FxPatch.Mask & 0x0FFFu);
        if (bdClear && (p.FxPatch.Mask & ResolvedNodeFxPatchMask.BackdropGlass) == 0)
        {
            expectedFx |= NodeFxPatchMask.ClearBackdropGlass;
        }

        if ((p.FxPatch.Mask & ResolvedNodeFxPatchMask.InnerShadowColor) != 0)
        {
            expectedFx |= (p.EffectFlags & (ResolvedNodeEffectFlags.InnerShadowColorExplicit | ResolvedNodeEffectFlags.InnerShadowResetPrior)) != 0
                ? NodeFxPatchMask.InnerShadowColor
                : NodeFxPatchMask.InnerShadowColorFallback;
        }

        if ((p.FxPatch.Mask & ResolvedNodeFxPatchMask.ShimmerColor) != 0)
        {
            expectedFx |= (p.EffectFlags & (ResolvedNodeEffectFlags.ShimmerColorExplicit | ResolvedNodeEffectFlags.ShimmerResetPrior)) != 0
                ? NodeFxPatchMask.ShimmerColor
                : NodeFxPatchMask.ShimmerColorFallback;
        }

        if ((p.FxPatch.Mask & ResolvedNodeFxPatchMask.RingGlowColor) != 0)
        {
            expectedFx |= (p.EffectFlags & (ResolvedNodeEffectFlags.RingGlowColorExplicit | ResolvedNodeEffectFlags.RingGlowResetPrior)) != 0
                ? NodeFxPatchMask.RingGlowColor
                : NodeFxPatchMask.RingGlowColorFallback;
        }

        if (o.FxPatch.Mask != expectedFx)
        {
            throw new NotSupportedException(
                $"F1 translator FxPatch mask mismatch: compiler=0x{(uint)expectedFx:X8}, runtime=0x{(uint)o.FxPatch.Mask:X8}.");
        }

        return o;
    }

    private static ColorToken TranslateColor(TailwindColor c)
    {
        if (c.IsLiteral)
        {
            return ColorToken.FromHexRgba(c.LiteralRgba8);
        }

        if (c.CustomSlotIndex.HasValue)
        {
            return ColorToken.FromThemeSlot(c.CustomSlotIndex.Value, c.AlphaScale ?? 255);
        }

        if (c.ThemeEnumMember is not null &&
            Enum.TryParse<ThemeColorId>(c.ThemeEnumMember, ignoreCase: false, out ThemeColorId token))
        {
            return c.AlphaScale.HasValue ? ColorToken.FromTheme(token, c.AlphaScale.Value) : ColorToken.FromTheme(token);
        }

        return ColorToken.Transparent;
    }
}
