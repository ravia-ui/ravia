using Acme.Controls;
using Xunit;

namespace Ravia.Portable.Tests;

/// <summary>
/// Portable <c>ManagedOnly</c> blocking must-fail tests (<c>A9a-MF1</c>–<c>A9a-MF6</c>, <c>A9a-MF8</c>)
/// verifying the <c>M16a.1</c> typed style runtime strictly over public APIs.
/// </summary>
public sealed class LaneAM16TypedStyleRuntimeTests
{
    private readonly struct LocalHoverOverrideBuckets(in StyleOverride basePatch, in StyleOverride hoverPatch) : ILocalStyleBuckets
    {
        private readonly StyleOverride _base = basePatch;
        private readonly StyleOverride _hover = hoverPatch;

        public void ApplyLocalBucket(StyleConditionBucket condition, StyleBreakpointBucket breakpoint, ref StyleOverride target)
        {
            if (breakpoint != StyleBreakpointBucket.None)
            {
                return;
            }

            if (condition == StyleConditionBucket.Base && _base.HasAny)
            {
                target = StyleOverride.Merge(in target, in _base);
            }
            else if (condition == StyleConditionBucket.Hover && _hover.HasAny)
            {
                target = StyleOverride.Merge(in target, in _hover);
            }
        }
    }

    private static ImmutableStyleProvider CreateGlassProvider(bool includeDebug = false)
    {
        StyleOverride glassSurface = StyleOverride.Empty
            .WithLiquidGlass(bevelWidthPx: 14f, refractionStrength: 0.35f, dispersion: 0.12f, fresnelIntensity: 0.45f)
            .WithInnerShadow(new InnerShadow(0f, 1f, 6f, 0f, ColorToken.FromHexRgba(0xFFFFFF30u)))
            .WithBackground(ColorToken.FromHexRgba(0xFFFFFF20u))
            .WithBackdropFallbackColor(ColorToken.FromTheme(ThemeColorId.Surface))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromHexRgba(0xFFFFFF40u));

        StyleOverride buttonBase = StyleOverride.Merge(
            glassSurface,
            StyleOverride.Empty
                .WithPadding(8f, 16f)
                .WithBorderRadius(Corners.All(12f))
                .WithMinWidth(Dimension.Px(96f))
                .WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary)));

        StyleRuleEntry[] rules =
        [
            new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget), in buttonBase),
            new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, State: StyleConditionBucket.Hover), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover))),
            new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, Variant: M16FakeStyleProviders.PrimaryVariant), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
            new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, Scope: M16FakeStyleProviders.EditorScope), StyleOverride.Empty.WithPadding(4f, 8f)),
            new(new StyleRuleLookupKey(M16FakeStyleProviders.TextTarget), StyleOverride.Empty.WithFontSize(14f)),
            new(new StyleRuleLookupKey(M16FakeStyleProviders.PanelTarget), StyleOverride.Merge(in glassSurface, StyleOverride.Empty.WithPadding(Edges.All(16f)))),
            new(new StyleRuleLookupKey(M16FakeStyleProviders.ToolbarTarget), StyleOverride.Merge(in glassSurface, StyleOverride.Empty.WithGap(8f))),
            new(new StyleRuleLookupKey(M16FakeStyleProviders.SliderTarget, Part: M16FakeStyleProviders.SliderThumbPart), StyleOverride.Empty.WithBorderRadius(Corners.All(9999f)).WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
            new(new StyleRuleLookupKey(M16FakeStyleProviders.AcmeButtonTarget), StyleOverride.Merge(in glassSurface, StyleOverride.Empty.WithPadding(8f, 16f))),
            new(new StyleRuleLookupKey(M16FakeStyleProviders.AcmeMeterTarget), StyleOverride.Empty.WithWidth(Dimension.Px(120f))),
            new(new StyleRuleLookupKey(M16FakeStyleProviders.AcmeMeterTarget, Part: M16FakeStyleProviders.MeterFillPart), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
        ];

        StylePublicClassEntry[] classes =
        [
            new(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in glassSurface),
        ];

        StyleRuleDebugEntry[] debug = includeDebug
            ? [
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget), new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 8, 1, "Button")),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, State: StyleConditionBucket.Hover), new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Hover, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 12, 5, "Button { @apply hover:bg-brand/80; }")),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, Scope: M16FakeStyleProviders.EditorScope), new StyleRuleDebugInfo(StyleOrigin.Scope, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 19, 1, "@scope editor { Button }")),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.AcmeMeterTarget, Part: M16FakeStyleProviders.MeterFillPart), new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 25, 1, "Acme/Meter::part(fill)")),
            ]
            : [];

        StylePublicClassDebugEntry[] classDebug = includeDebug
            ? [
                new(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, new StyleRuleDebugInfo(StyleOrigin.PublicClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 3, 1, ".surface")),
            ]
            : [];

        return ImmutableStyleProvider.Create(
            id: M16FakeStyleProviders.GlassId,
            name: "Glass",
            version: 1u,
            rules: rules,
            publicClasses: classes,
            debugEntries: debug,
            publicClassDebugEntries: classDebug);
    }

    [Fact]
    public void A9a_MF1_ImmutableProviderOracleParityAndMaskedStyleOverrideEquality()
    {
        // Masked Equals & GetHashCode parity: StyleOverride.Empty (default(Style)) == M16FakeStyleProviders (Style.Default).
        StyleOverride a = StyleOverride.Empty.WithPaddingX(20f);
        StyleOverride b = M16FakeStyleProviders.PaddingX(20f);
        Assert.True(a == b);
        Assert.False(a != b);
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());

        // Different unmasked fields must not affect equality; different masked fields must compare unequal.
        StyleOverride symA = StyleOverride.Empty.WithPadding(8f, 16f);
        StyleOverride symB = M16FakeStyleProviders.PaddingSymmetric(8f, 16f);
        Assert.Equal(symA, symB);
        Assert.Equal(symA.GetHashCode(), symB.GetHashCode());
        Assert.NotEqual(StyleOverride.Empty.WithPaddingX(20f), StyleOverride.Empty.WithPaddingX(16f));

        // Packed Style.Flags masked equality: ImageFit, AspectRatio, TextNoWrap, TextEllipsis, DisplayNone, GridLayout, GridSpans.
        Style s1 = Style.Default with { ImageFit = ImageFit.Cover, FontSize = 10f };
        Style s2 = default;
        s2.ImageFit = ImageFit.Cover;
        var o1 = new StyleOverride(in s1, StyleOverrideMask.ImageFit);
        var o2 = new StyleOverride(in s2, StyleOverrideMask.ImageFit);
        Assert.Equal(o1, o2);
        Assert.Equal(o1.GetHashCode(), o2.GetHashCode());
        Assert.NotEqual(o1, StyleOverride.Empty.WithImageFit(ImageFit.Contain));

        StyleOverride gridA = StyleOverride.Empty.WithGridColumns(3);
        Style sGrid = Style.Default;
        sGrid.GridColumns = 3;
        var gridB = new StyleOverride(in sGrid, StyleOverrideMask.GridLayout);
        Assert.Equal(gridA, gridB);
        Assert.Equal(gridA.GetHashCode(), gridB.GetHashCode());
        Assert.NotEqual(gridA, StyleOverride.Empty.WithGridColumns(4));
        Assert.NotEqual(gridA, StyleOverride.Empty.WithGridAutoFit(160));

        // 4-button oracle + @part fill + .surface exact field-for-field parity against M16FakeStyleProviders.Glass.
        ImmutableStyleProvider immGlass = CreateGlassProvider();
        StyleScopeChain noneScope = StyleScopeChain.Empty;
        StyleScopeChain editorScope = StyleScopeChain.Empty.Push(M16FakeStyleProviders.EditorScope);
        StyleOverride px5 = StyleOverride.Empty.WithPaddingX(20f);

        AssertParity(immGlass, M16FakeStyleProviders.Glass, M16FakeStyleProviders.ButtonTarget, default, in noneScope, StyleOverride.None);
        AssertParity(immGlass, M16FakeStyleProviders.Glass, M16FakeStyleProviders.ButtonTarget, M16FakeStyleProviders.PrimaryVariant, in noneScope, StyleOverride.None);
        AssertParity(immGlass, M16FakeStyleProviders.Glass, M16FakeStyleProviders.ButtonTarget, default, in noneScope, in px5);
        AssertParity(immGlass, M16FakeStyleProviders.Glass, M16FakeStyleProviders.ButtonTarget, M16FakeStyleProviders.PrimaryVariant, in editorScope, in px5);

        // @part fill
        StyleOverride immFill = new ComponentStyleContext(immGlass, M16FakeStyleProviders.AcmeMeterTarget, default, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in noneScope)
            .ResolvePart(M16FakeStyleProviders.MeterFillPart, StyleOverride.None, StyleOverride.None, out StyleImpact immFillImpact);
        StyleOverride fakeFill = new ComponentStyleContext(M16FakeStyleProviders.Glass, M16FakeStyleProviders.AcmeMeterTarget, default, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in noneScope)
            .ResolvePart(M16FakeStyleProviders.MeterFillPart, StyleOverride.None, StyleOverride.None, out StyleImpact fakeFillImpact);
        Assert.Equal(fakeFill, immFill);
        Assert.Equal(fakeFillImpact, immFillImpact);

        // .surface public class
        StyleOverride immSurface = new ComponentStyleContext(immGlass, M16FakeStyleProviders.BoxTarget, default, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in noneScope)
            .ResolveRoot(StyleOverride.None, StyleOverride.None, M16FakeStyleProviders.SurfaceClass, out StyleImpact immSurfImpact);
        StyleOverride fakeSurface = new ComponentStyleContext(M16FakeStyleProviders.Glass, M16FakeStyleProviders.BoxTarget, default, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in noneScope)
            .ResolveRoot(StyleOverride.None, StyleOverride.None, M16FakeStyleProviders.SurfaceClass, out StyleImpact fakeSurfImpact);
        Assert.Equal(fakeSurface, immSurface);
        Assert.Equal(fakeSurfImpact, immSurfImpact);
    }

    private static void AssertParity(
        IStyleProvider actual,
        IStyleProvider expected,
        StyleTargetId target,
        StyleVariantId variant,
        in StyleScopeChain scopes,
        in StyleOverride local)
    {
        StyleOverride actualRes = new ComponentStyleContext(actual, target, variant, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in scopes)
            .ResolveRoot(StyleOverride.None, in local, StyleClassId.None, out StyleImpact actualImpact);
        StyleOverride expectedRes = new ComponentStyleContext(expected, target, variant, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in scopes)
            .ResolveRoot(StyleOverride.None, in local, StyleClassId.None, out StyleImpact expectedImpact);
        Assert.Equal(expectedRes, actualRes);
        Assert.Equal(expectedImpact, actualImpact);
    }

    [Fact]
    public void A9a_MF2_PerEdgeSpacingMarginRadiusAndRtlComposition()
    {
        // p-4 + px-5 preserves Top=16, Bottom=16 while updating Left=20, Right=20.
        StyleOverride p4 = StyleOverride.Empty.WithPadding(Edges.All(16f));
        StyleOverride px5 = StyleOverride.Empty.WithPaddingX(20f);
        StyleOverride merged = StyleOverride.Merge(in p4, in px5);
        Assert.Equal(new Edges(16f, 20f, 16f, 20f), merged.Values.Padding);

        // Explicit PaddingLeft=0 resets only Left while preserving Right=20.
        StyleOverride pl0 = StyleOverride.Empty.WithPaddingLeft(0f);
        StyleOverride mergedPl0 = StyleOverride.Merge(in merged, in pl0);
        Assert.Equal(new Edges(16f, 20f, 16f, 0f), mergedPl0.Values.Padding);

        // Per-edge padding, margin, and corner radius builders preserve untouched sides/corners.
        StyleOverride edges = StyleOverride.Empty
            .WithPaddingY(6f)
            .WithPaddingRight(14f)
            .WithPaddingTop(10f)
            .WithPaddingBottom(12f);
        Assert.Equal(new Edges(10f, 14f, 12f, 0f), edges.Values.Padding);
        Assert.True((edges.Mask & StyleOverrideMask.PaddingLeft) == 0);

        StyleOverride margin = StyleOverride.Merge(
            StyleOverride.Empty.WithMargin(4f, 8f),
            StyleOverride.Empty.WithMarginX(12f).WithMarginBottom(2f));
        Assert.Equal(new Edges(4f, 12f, 2f, 12f), margin.Values.Margin);

        StyleOverride marginSingle = StyleOverride.Empty.WithMarginY(5f).WithMarginLeft(7f).WithMarginRight(9f).WithMarginTop(3f);
        Assert.Equal(new Edges(3f, 9f, 5f, 7f), marginSingle.Values.Margin);

        StyleOverride corners = StyleOverride.Merge(
            StyleOverride.Empty.WithRadiusTop(8f),
            StyleOverride.Empty.WithRadiusBottomRight(12f));
        Assert.Equal(8f, corners.Values.BorderRadius.TopLeft);
        Assert.Equal(8f, corners.Values.BorderRadius.TopRight);
        Assert.Equal(12f, corners.Values.BorderRadius.BottomRight);
        Assert.True((corners.Mask & StyleOverrideMask.RadiusBottomLeft) == 0);

        StyleOverride moreCorners = StyleOverride.Empty
            .WithRadiusLeft(4f)
            .WithRadiusRight(6f)
            .WithRadiusBottom(10f)
            .WithRadiusTopLeft(2f)
            .WithRadiusTopRight(3f)
            .WithRadiusBottomLeft(5f);
        Assert.Equal(new Corners(2f, 3f, 10f, 5f), moreCorners.Values.BorderRadius);

        // RTL: WithPaddingStart(..., isRtl: true) targets physical Right; local WithPadding(Edges.All(8f)) overrides all 4.
        StyleOverride rtlStart = StyleOverride.Empty.WithPaddingStart(24f, isRtl: true);
        StyleOverride baseAll = StyleOverride.Empty.WithPadding(Edges.All(8f));
        StyleOverride baseWithRtlStart = StyleOverride.Merge(in baseAll, in rtlStart);
        Assert.Equal(new Edges(8f, 24f, 8f, 8f), baseWithRtlStart.Values.Padding);

        StyleOverride rtlThenLocalAll = StyleOverride.Merge(in rtlStart, in baseAll);
        Assert.Equal(new Edges(8f, 8f, 8f, 8f), rtlThenLocalAll.Values.Padding);
    }

    [Fact]
    public void A9a_MF3_ExactClearAndSolidBackgroundContracts()
    {
        // 1. ClearBorder() clears both uniform and per-side borders while preserving BorderColor, Radius, Padding, FX.
        StyleOverride withBorders = StyleOverride.Empty
            .WithBorderWidth(2f)
            .WithBorderTop(4f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithBorderRadius(Corners.All(8f))
            .WithPadding(Edges.All(12f))
            .WithLiquidGlass()
            .WithInnerShadow(new InnerShadow(0f, 1f, 4f, 0f, ColorToken.FromHexRgba(0x00000040u)));

        StyleOverride borderCleared = StyleOverride.Merge(in withBorders, StyleOverride.Empty.ClearBorder());
        Assert.Equal(0f, borderCleared.Values.BorderWidth);
        Assert.True((borderCleared.LayoutPatch.Mask & NodeLayoutPatchMask.ClearPerSideBorders) != 0);
        Assert.True((borderCleared.LayoutPatch.Mask & NodeLayoutPatchMask.BorderSidesAll) == 0);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), borderCleared.Values.BorderColor);
        Assert.Equal(Corners.All(8f), borderCleared.Values.BorderRadius);
        Assert.Equal(Edges.All(12f), borderCleared.Values.Padding);
        Assert.True((borderCleared.FxPatch.Mask & NodeFxPatchMask.InnerShadow) != 0);
        Assert.True((borderCleared.FxPatch.Mask & NodeFxPatchMask.BackdropGlass) != 0);

        // 2. ClearBackdropGlass() + ClearBorder() preserves InnerShadow until ClearInnerShadow().
        StyleOverride noGlassOrBorder = StyleOverride.Merge(in withBorders, StyleOverride.Empty.ClearBackdropGlass().ClearBorder());
        Assert.True((noGlassOrBorder.FxPatch.Mask & NodeFxPatchMask.BackdropGlass) == 0);
        Assert.True((noGlassOrBorder.FxPatch.Mask & NodeFxPatchMask.InnerShadow) != 0);
        StyleOverride noInnerEither = StyleOverride.Merge(in noGlassOrBorder, StyleOverride.Empty.ClearInnerShadow());
        Assert.True((noInnerEither.FxPatch.Mask & NodeFxPatchMask.InnerShadow) == 0);

        // 3. ClearOuterShadow() clears multi-shadow WithShadows(s0, s1) while preserving RingShadow, BackdropBlur, ForegroundBlur, InnerShadow, BackdropGlass.
        var ringPatch = new NodeEffectPatch(
            NodeEffectPatchMask.RingShadow | NodeEffectPatchMask.RingColor,
            ringShadow: new ExtraShadow(0f, 0f, 0f, 2f, ColorToken.FromTheme(ThemeColorId.FocusRing)));
        StyleOverride shadowed = StyleOverride.Empty
            .WithShadows(
                new ShadowLayer(0f, 4f, 12f, 2f, ColorToken.FromHexRgba(0x00000050u)),
                new ShadowLayer(0f, 1f, 3f, 0f, ColorToken.FromHexRgba(0x00000030u)))
            .WithEffectPatch(in ringPatch)
            .WithBackdropBlur(10f)
            .WithBlur(4f)
            .WithLiquidGlass()
            .WithInnerShadow(new InnerShadow(0f, 1f, 4f, 0f, ColorToken.FromHexRgba(0xFFFFFF20u)));

        StyleOverride outerShadowCleared = StyleOverride.Merge(in shadowed, StyleOverride.Empty.ClearOuterShadow());
        Assert.Equal(0f, outerShadowCleared.Values.ShadowOffsetX);
        Assert.Equal(0f, outerShadowCleared.Values.ShadowOffsetY);
        Assert.Equal(0f, outerShadowCleared.Values.ShadowBlur);
        Assert.Equal(0f, outerShadowCleared.Values.ShadowSpread);
        Assert.Equal(ColorToken.Transparent, outerShadowCleared.Values.ShadowColor);
        Assert.Equal((byte)0, outerShadowCleared.Effects.ExtraShadowCount);
        Assert.True((outerShadowCleared.Effects.Mask & NodeEffectPatchMask.ClearExtraShadows) != 0);
        Assert.True((outerShadowCleared.Effects.Mask & NodeEffectPatchMask.ExtraShadows) == 0);
        Assert.True((outerShadowCleared.Effects.Mask & NodeEffectPatchMask.RingShadow) != 0);
        Assert.Equal(2f, outerShadowCleared.Effects.RingShadow.SpreadPx);
        Assert.Equal(10f, outerShadowCleared.Effects.BackdropBlurPx);
        Assert.Equal(4f, outerShadowCleared.Effects.ForegroundBlurPx);
        Assert.True((outerShadowCleared.FxPatch.Mask & NodeFxPatchMask.InnerShadow) != 0);
        Assert.True((outerShadowCleared.FxPatch.Mask & NodeFxPatchMask.BackdropGlass) != 0);

        // 4. WithSolidBackground & ClearBackground clear a base WithGradient(...), and a higher WithGradient(...) beats WithSolidBackground.
        GradientSpec baseGrad = GradientSpec.Linear(90f, ColorToken.FromTheme(ThemeColorId.Accent), ColorToken.FromTheme(ThemeColorId.Surface));
        GradientSpec topGrad = GradientSpec.Linear(180f, ColorToken.FromTheme(ThemeColorId.AccentHover), ColorToken.FromTheme(ThemeColorId.Surface));
        StyleOverride withGrad = StyleOverride.Empty.WithGradient(in baseGrad);

        StyleOverride solidOverGrad = StyleOverride.Merge(in withGrad, StyleOverride.Empty.WithSolidBackground(ColorToken.FromTheme(ThemeColorId.Surface)));
        Assert.True(solidOverGrad.HasGradient);
        Assert.True(solidOverGrad.GradientCleared);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Surface), solidOverGrad.Values.Background);

        StyleOverride clearedBg = StyleOverride.Merge(in withGrad, StyleOverride.Empty.ClearBackground());
        Assert.True(clearedBg.HasGradient);
        Assert.True(clearedBg.GradientCleared);
        Assert.Equal(ColorToken.Transparent, clearedBg.Values.Background);

        StyleOverride gradOverSolid = StyleOverride.Merge(in solidOverGrad, StyleOverride.Empty.WithGradient(in topGrad));
        Assert.True(gradOverSolid.HasGradient);
        Assert.False(gradOverSolid.GradientCleared);
        Assert.Equal(topGrad, gradOverSolid.Gradient);

        // 5. ClearBorderRadius, ClearWidth/Height/Min*/Max*, ClearFontWeight, ClearLineHeight exact reset values.
        StyleOverride sized = StyleOverride.Empty
            .WithBorderRadius(Corners.All(16f))
            .WithWidth(Dimension.Px(200f))
            .WithHeight(Dimension.Px(80f))
            .WithMinWidth(Dimension.Px(50f))
            .WithMaxWidth(Dimension.Px(300f))
            .WithMinHeight(Dimension.Px(20f))
            .WithMaxHeight(Dimension.Px(120f))
            .WithFontWeight(700)
            .WithLineHeight(24f);

        StyleOverride reset = StyleOverride.Merge(
            in sized,
            StyleOverride.Empty
                .ClearBorderRadius()
                .ClearWidth()
                .ClearHeight()
                .ClearMinWidth()
                .ClearMaxWidth()
                .ClearMinHeight()
                .ClearMaxHeight()
                .ClearFontWeight()
                .ClearLineHeight());

        Assert.Equal(Corners.Zero, reset.Values.BorderRadius);
        Assert.Equal(Dimension.Auto, reset.Values.Width);
        Assert.Equal(Dimension.Auto, reset.Values.Height);
        Assert.Equal(Dimension.Auto, reset.Values.MinWidth);
        Assert.Equal(Dimension.Auto, reset.Values.MaxWidth);
        Assert.Equal(Dimension.Auto, reset.Values.MinHeight);
        Assert.Equal(Dimension.Auto, reset.Values.MaxHeight);
        Assert.Equal((ushort)400, reset.Values.FontWeight);
        Assert.Equal(0f, reset.Values.LineHeight);
    }

    [Fact]
    public void A9a_MF4_SimultaneousStatesBreakpointsAndLocalBucketPrecedence()
    {
        ColorToken baseBg = ColorToken.FromHexRgba(0x101010FFu);
        ColorToken hoverBg = ColorToken.FromHexRgba(0x202020FFu);
        ColorToken focusBorder = ColorToken.FromHexRgba(0x303030FFu);
        ColorToken activeBg = ColorToken.FromHexRgba(0x404040FFu);
        ColorToken disabledBg = ColorToken.FromHexRgba(0x505050FFu);
        ColorToken smPadBg = ColorToken.FromHexRgba(0x606060FFu);
        ColorToken lgBg = ColorToken.FromHexRgba(0x707070FFu);
        ColorToken localBaseBg = ColorToken.FromHexRgba(0x808080FFu);
        ColorToken localHoverBg = ColorToken.FromHexRgba(0x909090FFu);

        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("CascadeTest"),
            "CascadeTest",
            1u,
            rules: [
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, State: StyleConditionBucket.Base, Breakpoint: StyleBreakpointBucket.None), StyleOverride.Empty.WithBackground(baseBg)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, State: StyleConditionBucket.Hover, Breakpoint: StyleBreakpointBucket.None), StyleOverride.Empty.WithBackground(hoverBg)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, State: StyleConditionBucket.Focus, Breakpoint: StyleBreakpointBucket.None), StyleOverride.Empty.WithBorderColor(focusBorder)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, State: StyleConditionBucket.Active, Breakpoint: StyleBreakpointBucket.None), StyleOverride.Empty.WithBackground(activeBg)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, State: StyleConditionBucket.Disabled, Breakpoint: StyleBreakpointBucket.None), StyleOverride.Empty.WithBackground(disabledBg)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, State: StyleConditionBucket.Base, Breakpoint: StyleBreakpointBucket.Sm), StyleOverride.Empty.WithPadding(Edges.All(10f)).WithBackground(smPadBg)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, State: StyleConditionBucket.Base, Breakpoint: StyleBreakpointBucket.Lg), StyleOverride.Empty.WithBackground(lgBg)),
            ]);

        StyleScopeChain empty = StyleScopeChain.Empty;

        // Simultaneous Hover | Focus keeps both Hover background and Focus border; local Base does NOT suppress global Hover.
        StyleOverride localBase = StyleOverride.Empty.WithBackground(localBaseBg);
        StyleOverride hoverFocus = new ComponentStyleContext(
            provider, M16FakeStyleProviders.ButtonTarget, default, false,
            StyleConditionFlags.Hover | StyleConditionFlags.Focus, StyleBreakpointBucket.None, in empty)
            .ResolveRoot(StyleOverride.None, in localBase);
        Assert.Equal(hoverBg, hoverFocus.Values.Background);
        Assert.Equal(focusBorder, hoverFocus.Values.BorderColor);

        // Local Hover beats global Hover within the Hover bucket.
        var localBuckets = new LocalHoverOverrideBuckets(localBase, StyleOverride.Empty.WithBackground(localHoverBg));
        StyleOverride localHoverWins = new ComponentStyleContext(
            provider, M16FakeStyleProviders.ButtonTarget, default, false,
            StyleConditionFlags.Hover | StyleConditionFlags.Focus, StyleBreakpointBucket.None, in empty)
            .ResolveRoot(StyleOverride.None, ref localBuckets, StyleClassId.None, out _);
        Assert.Equal(localHoverBg, localHoverWins.Values.Background);
        Assert.Equal(focusBorder, localHoverWins.Values.BorderColor);

        // LVHFA: Active beats Hover; Disabled beats Active.
        StyleOverride activeRes = new ComponentStyleContext(
            provider, M16FakeStyleProviders.ButtonTarget, default, false,
            StyleConditionFlags.Hover | StyleConditionFlags.Focus | StyleConditionFlags.Active, StyleBreakpointBucket.None, in empty)
            .ResolveRoot(StyleOverride.None, StyleOverride.None);
        Assert.Equal(activeBg, activeRes.Values.Background);

        StyleOverride disabledRes = new ComponentStyleContext(
            provider, M16FakeStyleProviders.ButtonTarget, default, false,
            StyleConditionFlags.Hover | StyleConditionFlags.Focus | StyleConditionFlags.Active | StyleConditionFlags.Disabled, StyleBreakpointBucket.None, in empty)
            .ResolveRoot(StyleOverride.None, StyleOverride.None);
        Assert.Equal(disabledBg, disabledRes.Values.Background);

        // Mobile-first breakpoints: Lg applies None -> Sm -> Md -> Lg (inherits Sm padding, Lg background overrides Sm background).
        StyleOverride lgRes = new ComponentStyleContext(
            provider, M16FakeStyleProviders.ButtonTarget, default, false,
            StyleConditionFlags.None, StyleBreakpointBucket.Lg, in empty)
            .ResolveRoot(StyleOverride.None, StyleOverride.None);
        Assert.Equal(10f, lgRes.Values.Padding.Top);
        Assert.Equal(lgBg, lgRes.Values.Background);
    }

    [Fact]
    public void A9a_MF5_NullProviderFastPathUnstyledAndColdStyleResolverTrace()
    {
        StyleScopeChain empty = StyleScopeChain.Empty;
        StyleScopeChain editor = StyleScopeChain.Empty.Push(M16FakeStyleProviders.EditorScope);

        // 1. Provider is null fast path: StyleImpact.None, retains visualDefaults + local only.
        StyleOverride visualDefaults = StyleOverride.Empty.WithPadding(Edges.All(8f)).WithBackground(ColorToken.FromTheme(ThemeColorId.Surface));
        StyleOverride local = StyleOverride.Empty.WithPaddingX(20f);
        var nullCtx = new ComponentStyleContext(null, M16FakeStyleProviders.ButtonTarget, default, isUnstyled: false, StyleConditionFlags.Hover, StyleBreakpointBucket.Lg, in editor);
        StyleOverride nullResolved = nullCtx.ResolveRoot(in visualDefaults, in local, StyleClassId.None, out StyleImpact nullImpact);
        Assert.Equal(StyleImpact.None, nullImpact);
        Assert.Equal(new Edges(8f, 20f, 8f, 20f), nullResolved.Values.Padding);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Surface), nullResolved.Values.Background);

        StyleResolutionTrace nullTrace = StyleResolver.TraceRoot(in nullCtx, in visualDefaults, in local);
        Assert.Equal(nullResolved, nullTrace.Resolved);
        Assert.Equal(StyleImpact.None, nullTrace.Impact);
        Assert.True(nullTrace.TryGetOrigin("padding-left", out StylePropertyOriginRecord padLeftOrigin));
        Assert.Equal(StyleOrigin.LocalStyle, padLeftOrigin.Origin);
        Assert.True(nullTrace.TryGetOrigin("background", out StylePropertyOriginRecord bgOrigin));
        Assert.Equal(StyleOrigin.VisualDefault, bgOrigin.Origin);

        // 2. Unstyled=true strips visualDefaults and provider rules while keeping localOverride.
        ImmutableStyleProvider glass = CreateGlassProvider(includeDebug: true);
        var unstyledCtx = new ComponentStyleContext(glass, M16FakeStyleProviders.ButtonTarget, M16FakeStyleProviders.PrimaryVariant, isUnstyled: true, StyleConditionFlags.Hover, StyleBreakpointBucket.None, in editor);
        StyleOverride unstyledResolved = unstyledCtx.ResolveRoot(in visualDefaults, in local);
        Assert.Equal(local, unstyledResolved);
        Assert.True((unstyledResolved.Mask & StyleOverrideMask.Background) == 0);

        // 3. TraceRoot with scope + hover + public class reports exact winning origins & debug metadata.
        var traceCtx = new ComponentStyleContext(glass, M16FakeStyleProviders.ButtonTarget, default, isUnstyled: false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, in editor);
        StyleResolutionTrace rootTrace = StyleResolver.TraceRoot(in traceCtx, StyleOverride.None, in local, M16FakeStyleProviders.SurfaceClass);
        StyleOverride directRoot = traceCtx.ResolveRoot(StyleOverride.None, in local, M16FakeStyleProviders.SurfaceClass, out StyleImpact directImpact);
        Assert.Equal(directRoot, rootTrace.Resolved);
        Assert.Equal(directImpact, rootTrace.Impact);

        // background won by GlobalBase Hover rule ("Styles/Glass.ravia.css" line 12).
        Assert.True(rootTrace.TryGetOrigin("background", out StylePropertyOriginRecord hoverBgRec));
        Assert.Equal(StyleOrigin.GlobalBase, hoverBgRec.Origin);
        Assert.Equal(StyleConditionBucket.Hover, hoverBgRec.State);
        Assert.True(hoverBgRec.DebugInfo.HasValue);
        Assert.Equal("Styles/Glass.ravia.css", hoverBgRec.DebugInfo.Value.SourceFile);
        Assert.Equal(12, hoverBgRec.DebugInfo.Value.Line);

        // padding-top won by @scope editor rule (line 19); padding-left won by localOverride.
        Assert.True(rootTrace.TryGetOrigin("padding-top", out StylePropertyOriginRecord scopePadRec));
        Assert.Equal(StyleOrigin.Scope, scopePadRec.Origin);
        Assert.Equal(M16FakeStyleProviders.EditorScope, scopePadRec.ScopeId);
        Assert.True(scopePadRec.DebugInfo.HasValue);
        Assert.Equal(19, scopePadRec.DebugInfo.Value.Line);

        Assert.True(rootTrace.TryGetOrigin("padding-left", out StylePropertyOriginRecord localPadRec));
        Assert.Equal(StyleOrigin.LocalStyle, localPadRec.Origin);

        // border-width won by .surface PublicClass (line 3) with StyleClassId populated.
        Assert.True(rootTrace.TryGetOrigin("border-width", out StylePropertyOriginRecord surfaceRec));
        Assert.Equal(StyleOrigin.PublicClass, surfaceRec.Origin);
        Assert.Equal(M16FakeStyleProviders.SurfaceClass, surfaceRec.ClassId);
        Assert.True(surfaceRec.DebugInfo.HasValue);
        Assert.Equal(".surface", surfaceRec.DebugInfo.Value.SelectorText);

        // 4. TracePart for Acme/Meter @part fill.
        var partCtx = new ComponentStyleContext(glass, M16FakeStyleProviders.AcmeMeterTarget, default, false, StyleConditionFlags.None, StyleBreakpointBucket.None, in empty);
        StyleResolutionTrace partTrace = StyleResolver.TracePart(in partCtx, M16FakeStyleProviders.MeterFillPart, StyleOverride.None, StyleOverride.None);
        Assert.True(partTrace.TryGetOrigin("background", out StylePropertyOriginRecord partBgRec));
        Assert.Equal(StyleOrigin.GlobalBase, partBgRec.Origin);
        Assert.True(partBgRec.DebugInfo.HasValue);
        Assert.Equal("Acme/Meter::part(fill)", partBgRec.DebugInfo.Value.SelectorText);
    }

    [Fact]
    public void A9a_MF6_ImmutableProviderValidationUnknownLookupsAndOmittedDebug()
    {
        // Empty singleton returns false for all lookups and carries no debug metadata.
        ImmutableStyleProvider empty = ImmutableStyleProvider.Empty;
        Assert.Equal(0, empty.RuleCount);
        Assert.Equal(0, empty.PublicClassCount);
        Assert.False(empty.HasDebugMetadata);
        Assert.False(empty.HasTarget(M16FakeStyleProviders.ButtonTarget));
        Assert.False(empty.HasPublicClass(M16FakeStyleProviders.SurfaceClass));
        StyleOverride acc = StyleOverride.None;
        StyleImpact imp = StyleImpact.None;
        var btnKey = new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget);
        Assert.False(empty.TryApplyRule(in btnKey, ref acc, ref imp));
        Assert.False(empty.TryApplyPublicClass(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, ref acc, ref imp));
        Assert.False(empty.TryGetDebugMetadata(in btnKey, out _));
        Assert.False(empty.TryGetPublicClassDebugMetadata(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, out _));

        // Omitted debug metadata -> HasDebugMetadata == false and lookups return false.
        ImmutableStyleProvider noDebug = CreateGlassProvider(includeDebug: false);
        Assert.False(noDebug.HasDebugMetadata);
        Assert.False(noDebug.TryGetDebugMetadata(in btnKey, out _));
        Assert.False(noDebug.TryGetPublicClassDebugMetadata(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, out _));
        Assert.False(noDebug.HasTarget(StyleTargetId.ForQualified("Unknown/Widget")));
        Assert.False(noDebug.HasPublicClass(StyleClassId.FromName("missing-class")));

        // Strict Create validation.
        DesignSystemId validId = DesignSystemId.FromName("Valid");
        Assert.Throws<ArgumentNullException>(() => ImmutableStyleProvider.Create(validId, null!));
        Assert.Throws<ArgumentException>(() => ImmutableStyleProvider.Create(validId, "   "));
        Assert.Throws<ArgumentException>(() => ImmutableStyleProvider.Create(DesignSystemId.None, "Valid"));
        Assert.Throws<ArgumentException>(() => ImmutableStyleProvider.Create(validId, "Valid", version: 0u));

        // Invalid rule Target, out-of-range State/Breakpoint, duplicate rule key.
        Assert.Throws<ArgumentException>(() => ImmutableStyleProvider.Create(validId, "Valid", 1u, rules: [new(new StyleRuleLookupKey(StyleTargetId.None), StyleOverride.Empty)]));
        Assert.Throws<ArgumentException>(() => ImmutableStyleProvider.Create(validId, "Valid", 1u, rules: [new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, State: (StyleConditionBucket)99), StyleOverride.Empty)]));
        Assert.Throws<ArgumentException>(() => ImmutableStyleProvider.Create(validId, "Valid", 1u, rules: [new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, Breakpoint: (StyleBreakpointBucket)99), StyleOverride.Empty)]));
        Assert.Throws<ArgumentException>(() => ImmutableStyleProvider.Create(validId, "Valid", 1u, rules: [
            new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget), StyleOverride.Empty.WithPaddingX(4f)),
            new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget), StyleOverride.Empty.WithPaddingX(8f)),
        ]));

        // Invalid public class ID, out-of-range enum, duplicate public class key.
        Assert.Throws<ArgumentException>(() => ImmutableStyleProvider.Create(validId, "Valid", 1u, publicClasses: [new(StyleClassId.None, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty)]));
        Assert.Throws<ArgumentException>(() => ImmutableStyleProvider.Create(validId, "Valid", 1u, publicClasses: [new(M16FakeStyleProviders.SurfaceClass, (StyleConditionBucket)50, StyleBreakpointBucket.None, StyleOverride.Empty)]));
        Assert.Throws<ArgumentException>(() => ImmutableStyleProvider.Create(validId, "Valid", 1u, publicClasses: [
            new(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty),
            new(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty),
        ]));

        // Duplicate debug & public class debug keys.
        var dbgInfo = new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Base, StyleBreakpointBucket.None, "a.css", 1, 1, "Button");
        Assert.Throws<ArgumentException>(() => ImmutableStyleProvider.Create(validId, "Valid", 1u, debugEntries: [
            new(btnKey, dbgInfo),
            new(btnKey, dbgInfo),
        ]));
        Assert.Throws<ArgumentException>(() => ImmutableStyleProvider.Create(validId, "Valid", 1u, publicClassDebugEntries: [
            new(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, dbgInfo),
            new(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, dbgInfo),
        ]));
    }

    [Fact]
    public void A9a_MF8_StyleImpactClassifierSchemaParityAndProviderSwitchClassification()
    {
        // Empty patch -> None.
        Assert.Equal(StyleImpact.None, StyleImpactClassifier.Classify(StyleOverride.None));

        // ColorToken.FromTheme AND literal ColorToken -> Paint (NEVER PaletteOnly).
        Assert.Equal(StyleImpact.Paint, StyleImpactClassifier.Classify(StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))));
        Assert.Equal(StyleImpact.Paint, StyleImpactClassifier.Classify(StyleOverride.Empty.WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary))));
        Assert.Equal(StyleImpact.Paint, StyleImpactClassifier.Classify(StyleOverride.Empty.WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))));
        Assert.Equal(StyleImpact.Paint, StyleImpactClassifier.Classify(StyleOverride.Empty.WithBackground(ColorToken.FromHexRgba(0x112233FFu))));
        Assert.Equal(StyleImpact.Paint, StyleImpactClassifier.Classify(StyleOverride.Empty.WithSolidBackground(ColorToken.FromTheme(ThemeColorId.Surface))));

        // Typography -> Metrics | Layout.
        Assert.Equal(StyleImpact.Metrics | StyleImpact.Layout, StyleImpactClassifier.Classify(StyleOverride.Empty.WithFontSize(16f)));
        Assert.Equal(StyleImpact.Metrics | StyleImpact.Layout, StyleImpactClassifier.Classify(StyleOverride.Empty.WithFontWeight(700)));
        Assert.Equal(StyleImpact.Metrics | StyleImpact.Layout, StyleImpactClassifier.Classify(StyleOverride.Empty.WithLineHeight(22f)));
        Assert.Equal(StyleImpact.Metrics | StyleImpact.Layout, StyleImpactClassifier.Classify(StyleOverride.Empty.WithFontFamilyId(2)));
        Assert.Equal(StyleImpact.Metrics | StyleImpact.Layout, StyleImpactClassifier.Classify(StyleOverride.Empty.WithItalic(true)));
        Assert.Equal(StyleImpact.Metrics | StyleImpact.Layout, StyleImpactClassifier.Classify(StyleOverride.Empty.WithTabularNums(true)));
        Assert.Equal(StyleImpact.Metrics | StyleImpact.Layout, StyleImpactClassifier.Classify(StyleOverride.Empty.WithIgnoreTextScale(true)));
        Assert.Equal(StyleImpact.Metrics | StyleImpact.Layout, StyleImpactClassifier.Classify(StyleOverride.Empty.WithLetterSpacing(1.5f)));

        // Borders & TextDirection -> Layout | Paint.
        Assert.Equal(StyleImpact.Layout | StyleImpact.Paint, StyleImpactClassifier.Classify(StyleOverride.Empty.WithBorderWidth(1f)));
        Assert.Equal(StyleImpact.Layout | StyleImpact.Paint, StyleImpactClassifier.Classify(StyleOverride.Empty.ClearBorder()));
        Assert.Equal(StyleImpact.Layout | StyleImpact.Paint, StyleImpactClassifier.Classify(StyleOverride.Empty.WithBorderTop(2f)));
        Assert.Equal(StyleImpact.Layout | StyleImpact.Paint, StyleImpactClassifier.Classify(StyleOverride.Empty.WithTextDirection(TextDirection.Rtl)));

        // Layout-only channels.
        Assert.Equal(StyleImpact.Layout, StyleImpactClassifier.Classify(StyleOverride.Empty.WithWidth(Dimension.Px(100f))));
        Assert.Equal(StyleImpact.Layout, StyleImpactClassifier.Classify(StyleOverride.Empty.WithPaddingX(16f)));
        Assert.Equal(StyleImpact.Layout, StyleImpactClassifier.Classify(StyleOverride.Empty.WithGap(8f)));
        Assert.Equal(StyleImpact.Layout, StyleImpactClassifier.Classify(StyleOverride.Empty.WithGridColumns(3)));
        Assert.Equal(StyleImpact.Layout, StyleImpactClassifier.Classify(StyleOverride.Empty.WithAspectRatio(1.5f)));

        // Paint / FX / non-shaping NodeExt channels.
        Assert.Equal(StyleImpact.Paint, StyleImpactClassifier.Classify(StyleOverride.Empty.WithBorderRadius(Corners.All(8f))));
        Assert.Equal(StyleImpact.Paint, StyleImpactClassifier.Classify(StyleOverride.Empty.WithOpacity(0.5f)));
        Assert.Equal(StyleImpact.Paint, StyleImpactClassifier.Classify(StyleOverride.Empty.WithLiquidGlass()));
        Assert.Equal(StyleImpact.Paint, StyleImpactClassifier.Classify(StyleOverride.Empty.ClearOuterShadow()));
        Assert.Equal(StyleImpact.Paint, StyleImpactClassifier.Classify(StyleOverride.Empty.WithUnderline(true)));
        Assert.Equal(StyleImpact.Paint, StyleImpactClassifier.Classify(StyleOverride.Empty.WithCursor(CursorStyle.Pointer)));
        Assert.Equal(StyleImpact.Paint, StyleImpactClassifier.Classify(StyleOverride.Empty.WithTextAlign(TextAlign.Center, physical: true)));

        // ClassifyProviderSwitch: identical -> None; palette-only diff -> PaletteOnly; rule diff -> combined rule impact.
        ImmutableStyleProvider pBase = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("SysA"), "SysA", 1u,
            rules: [new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget), StyleOverride.Empty.WithPaddingX(12f))],
            lightPaletteOverride: ThemePalettes.Light);

        ImmutableStyleProvider pSameContent = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("SysA"), "SysA", 2u,
            rules: [new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget), StyleOverride.Empty.WithPaddingX(12f))],
            lightPaletteOverride: ThemePalettes.Light);

        ImmutableStyleProvider pPaletteOnly = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("SysA"), "SysA", 3u,
            rules: [new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget), StyleOverride.Empty.WithPaddingX(12f))],
            lightPaletteOverride: ThemePalettes.Dark);

        ImmutableStyleProvider pRuleChanged = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("SysB"), "SysB", 1u,
            rules: [new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget), StyleOverride.Empty.WithPaddingX(16f).WithFontSize(15f))],
            lightPaletteOverride: ThemePalettes.Light);

        Assert.Equal(StyleImpact.None, StyleImpactClassifier.ClassifyProviderSwitch(null, null));
        Assert.Equal(StyleImpact.None, StyleImpactClassifier.ClassifyProviderSwitch(pBase, pBase));
        Assert.Equal(StyleImpact.None, StyleImpactClassifier.ClassifyProviderSwitch(pBase, pSameContent));
        Assert.Equal(StyleImpact.PaletteOnly, StyleImpactClassifier.ClassifyProviderSwitch(pBase, pPaletteOnly));
        Assert.Equal(StyleImpact.Metrics | StyleImpact.Layout, StyleImpactClassifier.ClassifyProviderSwitch(pBase, pRuleChanged));
        Assert.Equal(StyleImpact.Layout | StyleImpact.PaletteOnly, StyleImpactClassifier.ClassifyProviderSwitch(null, pBase));
        Assert.Equal(StyleImpact.Layout | StyleImpact.PaletteOnly, StyleImpactClassifier.ClassifyProviderSwitch(pBase, null));
        Assert.Equal(StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint, StyleImpactClassifier.ClassifyProviderSwitch(M16FakeStyleProviders.Default, M16FakeStyleProviders.Glass));

        // DarkPaletteOverride only diff -> PaletteOnly; public-class diff -> class impact.
        ImmutableStyleProvider pDarkA = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("DarkA"), "DarkA", 1u,
            publicClasses: [new(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBorderRadius(Corners.All(4f)), StyleImpact.Paint)],
            darkPaletteOverride: ThemePalettes.Dark);
        ImmutableStyleProvider pDarkB = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("DarkA"), "DarkA", 2u,
            publicClasses: [new(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBorderRadius(Corners.All(4f)), StyleImpact.Paint)],
            darkPaletteOverride: ThemePalettes.Light);
        ImmutableStyleProvider pDarkClassDiff = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("DarkA"), "DarkA", 3u,
            publicClasses: [new(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithBorderRadius(Corners.All(12f)), StyleImpact.Paint)],
            darkPaletteOverride: ThemePalettes.Dark);
        Assert.Equal(StyleImpact.PaletteOnly, StyleImpactClassifier.ClassifyProviderSwitch(pDarkA, pDarkB));
        Assert.Equal(StyleImpact.Paint, StyleImpactClassifier.ClassifyProviderSwitch(pDarkA, pDarkClassDiff));
        Assert.Equal(ThemePalettes.Dark, pDarkA.DarkPaletteOverride);
    }

    [Fact]
    public void A9a_Coverage_MaskedEqualityAllChannelsUnsortedSortingAndTraceChannels()
    {
        // 1. Exercise MaskedValuesEquals & AddMaskedValuesHash across all remaining StyleOverrideMask channels (equal + unequal).
        AssertMaskedPair(StyleOverride.Empty.WithDirection(FlexDirection.Column), StyleOverride.Empty.WithDirection(FlexDirection.Row), StyleOverrideMask.Direction);
        AssertMaskedPair(StyleOverride.Empty.WithJustifyContent(JustifyContent.Center), StyleOverride.Empty.WithJustifyContent(JustifyContent.FlexEnd), StyleOverrideMask.JustifyContent);
        AssertMaskedPair(StyleOverride.Empty.WithAlignItems(AlignItems.Center), StyleOverride.Empty.WithAlignItems(AlignItems.FlexStart), StyleOverrideMask.AlignItems);
        AssertMaskedPair(StyleOverride.Empty.WithFlexWrap(FlexWrap.Wrap), StyleOverride.Empty.WithFlexWrap(FlexWrap.NoWrap), StyleOverrideMask.FlexWrap);
        AssertMaskedPair(StyleOverride.Empty.WithPosition(PositionMode.Absolute), StyleOverride.Empty.WithPosition(PositionMode.Relative), StyleOverrideMask.Position);
        AssertMaskedPair(StyleOverride.Empty.WithOverflow(OverflowMode.Clip), StyleOverride.Empty.WithOverflow(OverflowMode.Scroll), StyleOverrideMask.Overflow);
        AssertMaskedPair(StyleOverride.Empty.WithOverflowY(OverflowAxis.Scroll), StyleOverride.Empty.WithOverflowY(OverflowAxis.Clip), StyleOverrideMask.OverflowY);
        AssertMaskedPair(StyleOverride.Empty.WithFontWeight(600), StyleOverride.Empty.WithFontWeight(700), StyleOverrideMask.FontWeight);
        AssertMaskedPair(StyleOverride.Empty.WithWidth(Dimension.Px(50f)), StyleOverride.Empty.WithWidth(Dimension.Px(60f)), StyleOverrideMask.Width);
        AssertMaskedPair(StyleOverride.Empty.WithHeight(Dimension.Px(30f)), StyleOverride.Empty.WithHeight(Dimension.Px(40f)), StyleOverrideMask.Height);
        AssertMaskedPair(StyleOverride.Empty.WithMinWidth(Dimension.Px(10f)), StyleOverride.Empty.WithMinWidth(Dimension.Px(20f)), StyleOverrideMask.MinWidth);
        AssertMaskedPair(StyleOverride.Empty.WithMinHeight(Dimension.Px(10f)), StyleOverride.Empty.WithMinHeight(Dimension.Px(20f)), StyleOverrideMask.MinHeight);
        AssertMaskedPair(StyleOverride.Empty.WithMaxWidth(Dimension.Px(100f)), StyleOverride.Empty.WithMaxWidth(Dimension.Px(200f)), StyleOverrideMask.MaxWidth);
        AssertMaskedPair(StyleOverride.Empty.WithMaxHeight(Dimension.Px(100f)), StyleOverride.Empty.WithMaxHeight(Dimension.Px(200f)), StyleOverrideMask.MaxHeight);
        AssertMaskedPair(StyleOverride.Empty.WithMargin(Edges.All(4f)), StyleOverride.Empty.WithMargin(Edges.All(8f)), StyleOverrideMask.MarginAll);
        AssertMaskedPair(StyleOverride.Empty.WithInset(Edges.All(2f)), StyleOverride.Empty.WithInset(Edges.All(6f)), StyleOverrideMask.InsetAll);
        AssertMaskedPair(StyleOverride.Empty.WithFlexGrow(1f), StyleOverride.Empty.WithFlexGrow(2f), StyleOverrideMask.FlexGrow);
        AssertMaskedPair(StyleOverride.Empty.WithFlexShrink(0f), StyleOverride.Empty.WithFlexShrink(1f), StyleOverrideMask.FlexShrink);
        AssertMaskedPair(StyleOverride.Empty.WithFlexBasis(Dimension.Px(80f)), StyleOverride.Empty.WithFlexBasis(Dimension.Px(90f)), StyleOverrideMask.FlexBasis);
        AssertMaskedPair(StyleOverride.Empty.WithGapRow(4f), StyleOverride.Empty.WithGapRow(8f), StyleOverrideMask.GapRow);
        AssertMaskedPair(StyleOverride.Empty.WithGapColumn(4f), StyleOverride.Empty.WithGapColumn(8f), StyleOverrideMask.GapColumn);
        AssertMaskedPair(StyleOverride.Empty.WithBorderRadius(Corners.All(4f)), StyleOverride.Empty.WithBorderRadius(Corners.All(8f)), StyleOverrideMask.RadiusAll);
        AssertMaskedPair(StyleOverride.Empty.WithBorderWidth(1f), StyleOverride.Empty.WithBorderWidth(2f), StyleOverrideMask.BorderWidth);
        AssertMaskedPair(StyleOverride.Empty.WithFontSize(14f), StyleOverride.Empty.WithFontSize(18f), StyleOverrideMask.FontSize);
        AssertMaskedPair(StyleOverride.Empty.WithLineHeight(20f), StyleOverride.Empty.WithLineHeight(24f), StyleOverrideMask.LineHeight);
        AssertMaskedPair(StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent)), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Surface)), StyleOverrideMask.Background);
        AssertMaskedPair(StyleOverride.Empty.WithBorderColor(ColorToken.FromTheme(ThemeColorId.Accent)), StyleOverride.Empty.WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle)), StyleOverrideMask.BorderColor);
        AssertMaskedPair(StyleOverride.Empty.WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary)), StyleOverride.Empty.WithTextColor(ColorToken.FromTheme(ThemeColorId.TextSecondary)), StyleOverrideMask.TextColor);
        AssertMaskedPair(
            StyleOverride.Empty.WithShadows(new ShadowLayer(1f, 2f, 3f, 4f, ColorToken.FromHexRgba(0x11223344u))),
            StyleOverride.Empty.WithShadows(new ShadowLayer(2f, 2f, 3f, 4f, ColorToken.FromHexRgba(0x11223344u))),
            StyleOverrideMask.ShadowOffsetX);
        AssertMaskedPair(StyleOverride.Empty.WithAspectRatio(AspectRatioPreset.Square), StyleOverride.Empty.WithAspectRatio(AspectRatioPreset.Video), StyleOverrideMask.AspectRatio);
        AssertMaskedPair(StyleOverride.Empty.WithTextNoWrap(true), StyleOverride.Empty.WithTextNoWrap(false), StyleOverrideMask.TextNoWrap);
        AssertMaskedPair(StyleOverride.Empty.WithTextEllipsis(true), StyleOverride.Empty.WithTextEllipsis(false), StyleOverrideMask.TextEllipsis);
        AssertMaskedPair(StyleOverride.Empty.WithDisplayNone(true), StyleOverride.Empty.WithDisplayNone(false), StyleOverrideMask.DisplayNone);
        AssertMaskedPair(StyleOverride.Empty.WithGridAutoFit(120), StyleOverride.Empty.WithGridAutoFit(160), StyleOverrideMask.GridLayout);
        AssertMaskedPair(StyleOverride.Empty.WithGridColSpan(2), StyleOverride.Empty.WithGridColSpan(3), StyleOverrideMask.GridColSpan);
        AssertMaskedPair(StyleOverride.Empty.WithGridRowSpan(2), StyleOverride.Empty.WithGridRowSpan(3), StyleOverrideMask.GridRowSpan);

        // Non-grid GridLayout clear vs grid.
        Style flexStyle = Style.Default;
        var flexGridClear = new StyleOverride(in flexStyle, StyleOverrideMask.GridLayout);
        Assert.NotEqual(flexGridClear, StyleOverride.Empty.WithGridColumns(2));
        Assert.Equal(flexGridClear, new StyleOverride(default, StyleOverrideMask.GridLayout));

        // 2. Unsorted multi-entry sorting for rules, publicClasses, debugEntries, and publicClassDebugEntries.
        StyleClassId c1 = StyleClassId.FromName("alpha");
        StyleClassId c2 = StyleClassId.FromName("beta");
        StyleClassId c3 = StyleClassId.FromName("gamma");
        StyleClassId c4 = StyleClassId.FromName("delta");
        var dbg = new StyleRuleDebugInfo(StyleOrigin.PublicClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, "app.css", 1, 1, ".cls");

        ImmutableStyleProvider unsorted = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("Unsorted"),
            "Unsorted",
            1u,
            rules: [
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, Breakpoint: StyleBreakpointBucket.Xl), StyleOverride.Empty.WithPaddingTop(1f), StyleImpact.Layout),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, State: StyleConditionBucket.Disabled), StyleOverride.Empty.WithOpacity(0.5f), StyleImpact.Paint),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, Variant: M16FakeStyleProviders.PrimaryVariant, Scope: M16FakeStyleProviders.EditorScope), StyleOverride.Empty.WithPaddingBottom(3f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.TextTarget), StyleOverride.Empty.WithFontSize(15f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.BoxTarget), StyleOverride.Empty.WithBorderTop(2f)),
            ],
            publicClasses: [
                new(c4, StyleConditionBucket.Hover, StyleBreakpointBucket.Sm, StyleOverride.Empty.WithOpacity(0.8f)),
                new(c2, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithPaddingLeft(4f)),
                new(c3, StyleConditionBucket.Base, StyleBreakpointBucket.None, StyleOverride.Empty.WithPaddingRight(6f)),
                new(c1, StyleConditionBucket.Focus, StyleBreakpointBucket.Md, StyleOverride.Empty.WithBorderColor(ColorToken.FromTheme(ThemeColorId.FocusRing))),
            ],
            debugEntries: [
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, Variant: M16FakeStyleProviders.PrimaryVariant, Scope: M16FakeStyleProviders.EditorScope), new StyleRuleDebugInfo(StyleOrigin.Variant, StyleConditionBucket.Base, StyleBreakpointBucket.None, "app.css", 10, 1, "@scope editor { Button.primary }")),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.BoxTarget), new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Base, StyleBreakpointBucket.None, "app.css", 2, 1, "Box")),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.TextTarget), new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Base, StyleBreakpointBucket.None, "app.css", 5, 1, "Text")),
            ],
            publicClassDebugEntries: [
                new(c4, StyleConditionBucket.Hover, StyleBreakpointBucket.Sm, dbg),
                new(c2, StyleConditionBucket.Base, StyleBreakpointBucket.None, dbg),
                new(c3, StyleConditionBucket.Base, StyleBreakpointBucket.None, dbg),
                new(c1, StyleConditionBucket.Focus, StyleBreakpointBucket.Md, dbg),
            ]);

        Assert.True(unsorted.HasDebugMetadata);
        Assert.Equal(5, unsorted.RuleCount);
        Assert.Equal(4, unsorted.PublicClassCount);
        Assert.True(unsorted.TryGetPublicClassDebugMetadata(c2, StyleConditionBucket.Base, StyleBreakpointBucket.None, out _));
        Assert.False(unsorted.TryGetPublicClassDebugMetadata(c2, StyleConditionBucket.Active, StyleBreakpointBucket.None, out _));

        // Invalid debug entry validation.
        Assert.Throws<ArgumentException>(() => ImmutableStyleProvider.Create(DesignSystemId.FromName("BadDbg"), "BadDbg", 1u, debugEntries: [new(new StyleRuleLookupKey(StyleTargetId.None), dbg)]));
        Assert.Throws<ArgumentException>(() => ImmutableStyleProvider.Create(DesignSystemId.FromName("BadClsDbg"), "BadClsDbg", 1u, publicClassDebugEntries: [new(StyleClassId.None, StyleConditionBucket.Base, StyleBreakpointBucket.None, dbg)]));

        // 3. TraceRoot multi-class + scoped variant + NodeExt/Effects/LayoutPatch/FxPatch origin attribution + TracePart local buckets.
        StyleScopeChain editorScope = StyleScopeChain.Empty.Push(M16FakeStyleProviders.EditorScope);
        StyleOverride richLocal = StyleOverride.Empty
            .WithFontFamilyId(2)
            .WithItalic(true)
            .WithTabularNums(true)
            .WithIgnoreTextScale(true)
            .WithTextAlign(TextAlign.Center, physical: true)
            .WithTextOverflow(TextOverflow.Ellipsis)
            .WithUnderline(true)
            .WithStrikethrough(true)
            .WithLetterSpacing(1f)
            .WithAspectRatio(1.5f)
            .WithCursor(CursorStyle.Pointer)
            .WithBackdropBlur(8f)
            .WithBlur(2f)
            .ClearOuterShadow()
            .WithTextDirection(TextDirection.Rtl)
            .WithBorderTop(2f)
            .WithBorderRight(2f)
            .WithBorderBottom(2f)
            .WithBorderLeft(2f)
            .WithDither(true)
            .WithGrain(0.05f)
            .WithShimmer(1f)
            .WithRingGlow(6f);

        var scopedCtx = new ComponentStyleContext(
            unsorted, M16FakeStyleProviders.ButtonTarget, M16FakeStyleProviders.PrimaryVariant,
            isUnstyled: false, StyleConditionFlags.None, StyleBreakpointBucket.None, in editorScope);
        StyleResolutionTrace richTrace = StyleResolver.TraceRoot(in scopedCtx, StyleOverride.Empty.WithBorderTop(3f), in richLocal, [c2, c3]);
        Assert.True(richTrace.TryGetOrigin("padding-bottom", out StylePropertyOriginRecord scopedVarRec));
        Assert.Equal(StyleOrigin.Variant, scopedVarRec.Origin);
        Assert.Equal(M16FakeStyleProviders.EditorScope, scopedVarRec.ScopeId);
        Assert.Equal(M16FakeStyleProviders.PrimaryVariant, scopedVarRec.VariantId);
        Assert.True(richTrace.TryGetOrigin("font-family", out _));
        Assert.True(richTrace.TryGetOrigin("backdrop-blur", out _));
        Assert.True(richTrace.TryGetOrigin("direction", out _));
        Assert.True(richTrace.TryGetOrigin("ring-glow", out _));
        Assert.False(richTrace.TryGetOrigin("nonexistent-prop", out _));
        Assert.False(richTrace.TryGetOrigin(string.Empty, out _));

        // ClearPerSideBorders updates winning origin on previously set per-side border.
        StyleResolutionTrace clearBorderTrace = StyleResolver.TraceRoot(
            new ComponentStyleContext(unsorted, M16FakeStyleProviders.BoxTarget, default, false, StyleConditionFlags.None, StyleBreakpointBucket.None, StyleScopeChain.Empty),
            StyleOverride.Empty.WithBorderSides(1f, 2f, 3f, 4f),
            StyleOverride.Empty.ClearBorder());
        Assert.True(clearBorderTrace.TryGetOrigin("border-top-width", out StylePropertyOriginRecord clearedTopRec));
        Assert.Equal(StyleOrigin.LocalStyle, clearedTopRec.Origin);

        // TracePart with local bucket hook.
        var localHover = new LocalHoverOverrideBuckets(StyleOverride.Empty.WithWidth(Dimension.Px(50f)), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent)));
        var partNullCtx = new ComponentStyleContext(null, M16FakeStyleProviders.AcmeMeterTarget, default, false, StyleConditionFlags.Hover, StyleBreakpointBucket.None, StyleScopeChain.Empty);
        StyleResolutionTrace partTrace = StyleResolver.TracePart(in partNullCtx, M16FakeStyleProviders.MeterFillPart, StyleOverride.None, ref localHover);
        Assert.True(partTrace.TryGetOrigin("background", out StylePropertyOriginRecord partLocalRec));
        Assert.Equal(StyleOrigin.LocalStyle, partLocalRec.Origin);
        Assert.Equal(StyleConditionBucket.Hover, partLocalRec.State);

        // Finding 2: TextEllipsis & NodeExt.TextOverflow affect native layout min-content/measured width -> Layout | Paint.
        StyleOverride ellipsisPatch = StyleOverride.Empty.WithTextEllipsis(true);
        Assert.Equal(StyleImpact.Layout | StyleImpact.Paint, StyleImpactClassifier.Classify(in ellipsisPatch));
        StyleOverride fadeOverflowPatch = StyleOverride.Empty.WithTextOverflow(TextOverflow.Fade);
        Assert.Equal(StyleImpact.Layout | StyleImpact.Paint, StyleImpactClassifier.Classify(in fadeOverflowPatch));
        StyleOverride clipOverflowPatch = StyleOverride.Empty.WithTextOverflow(TextOverflow.Default);
        Assert.Equal(StyleImpact.Layout | StyleImpact.Paint, StyleImpactClassifier.Classify(in clipOverflowPatch));

        // Finding 9: TraceRoot reconciles mutually exclusive overrides (FlexBasis vs GridColSpan, GridLayout vs FlexDirection/Wrap, ClearBackdrop -> backdrop-glass).
        var nullCtxMutEx = new ComponentStyleContext(null, M16FakeStyleProviders.BoxTarget, default, false, StyleConditionFlags.None, StyleBreakpointBucket.None, StyleScopeChain.Empty);
        StyleResolutionTrace gridWinsOverFlexBasis = StyleResolver.TraceRoot(
            in nullCtxMutEx,
            StyleOverride.Empty.WithFlexBasis(Dimension.Px(30f)),
            StyleOverride.Empty.WithGridColSpan(2));
        Assert.False(gridWinsOverFlexBasis.TryGetOrigin("flex-basis", out _));
        Assert.True(gridWinsOverFlexBasis.TryGetOrigin("grid-column", out StylePropertyOriginRecord colSpanRec));
        Assert.Equal(StyleOrigin.LocalStyle, colSpanRec.Origin);

        StyleResolutionTrace flexBasisWinsOverGrid = StyleResolver.TraceRoot(
            in nullCtxMutEx,
            StyleOverride.Empty.WithGridColSpan(2).WithGridRowSpan(3),
            StyleOverride.Empty.WithFlexBasis(Dimension.Px(40f)));
        Assert.True(flexBasisWinsOverGrid.TryGetOrigin("flex-basis", out _));
        Assert.False(flexBasisWinsOverGrid.TryGetOrigin("grid-column", out _));
        Assert.False(flexBasisWinsOverGrid.TryGetOrigin("grid-row", out _));

        StyleResolutionTrace gridContainerClearsFlexDir = StyleResolver.TraceRoot(
            in nullCtxMutEx,
            StyleOverride.Empty.WithDirection(FlexDirection.Row).WithFlexWrap(FlexWrap.Wrap),
            StyleOverride.Empty.WithGridColumns(3));
        Assert.True(gridContainerClearsFlexDir.TryGetOrigin("grid-template-columns", out _));
        Assert.False(gridContainerClearsFlexDir.TryGetOrigin("flex-direction", out _));
        Assert.False(gridContainerClearsFlexDir.TryGetOrigin("flex-wrap", out _));

        StyleResolutionTrace clearBackdropClearsGlass = StyleResolver.TraceRoot(
            in nullCtxMutEx,
            StyleOverride.Empty.WithLiquidGlass(),
            StyleOverride.Empty.WithBackdropBlur(0f));
        Assert.True(clearBackdropClearsGlass.TryGetOrigin("backdrop-glass", out StylePropertyOriginRecord glassClearedRec));
        Assert.Equal(StyleOrigin.LocalStyle, glassClearedRec.Origin);

        // Round 4 runtime merge invariants: fallback colors, tint-only FX isolation, clear persistence, backdrop reset+restore, 0 B GC.
        ColorToken brand = ColorToken.FromThemeSlot(24);
        ColorToken focusRing = ColorToken.FromTheme(ThemeColorId.FocusRing);
        var ringBase = new NodeEffectPatch(NodeEffectPatchMask.RingShadow | NodeEffectPatchMask.RingColor, ringShadow: new ExtraShadow(0f, 0f, 0f, 2f, brand));
        var ringClearAndBrand = new NodeEffectPatch(NodeEffectPatchMask.RingShadow | NodeEffectPatchMask.RingColor, ringShadow: new ExtraShadow(0f, 0f, 0f, 0f, brand));
        var ringFallback4 = new NodeEffectPatch(NodeEffectPatchMask.RingShadow | NodeEffectPatchMask.RingColorFallback, ringShadow: new ExtraShadow(0f, 0f, 0f, 4f, focusRing));
        NodeEffectPatch mergedRingClearTint = NodeEffectPatch.Merge(in ringBase, in ringClearAndBrand);
        Assert.Equal(0f, mergedRingClearTint.RingShadow.SpreadPx);
        Assert.Equal(brand, mergedRingClearTint.RingShadow.Color);
        NodeEffectPatch mergedRingRestored = NodeEffectPatch.Merge(in mergedRingClearTint, in ringFallback4);
        Assert.Equal(4f, mergedRingRestored.RingShadow.SpreadPx);
        Assert.Equal(brand, mergedRingRestored.RingShadow.Color);

        // Backdrop ClearBackdrop + Saturation clears inherited blur while keeping saturation.
        var bdBase = new NodeEffectPatch(NodeEffectPatchMask.BackdropBlur, backdropBlurPx: 12f);
        var bdResetSat = new NodeEffectPatch(NodeEffectPatchMask.ClearBackdrop | NodeEffectPatchMask.BackdropSaturation, backdropSaturation: 1.5f);
        NodeEffectPatch bdMerged = NodeEffectPatch.Merge(in bdBase, in bdResetSat);
        Assert.Equal(0f, bdMerged.BackdropBlurPx);
        Assert.Equal(NodeEffectPatchMask.None, bdMerged.Mask & NodeEffectPatchMask.BackdropBlur);
        Assert.Equal(1.5f, bdMerged.BackdropSaturation, precision: 3);

        // NodeFxPatch tint-only update preserves active geometry and does not reactivate cleared geometry.
        var innerLg = new NodeFxPatch(NodeFxPatchMask.InnerShadow | NodeFxPatchMask.InnerShadowColorFallback, innerShadow: new InnerShadow(0f, 5f, 16f, 1f, ColorToken.FromTheme(ThemeColorId.Shadow)));
        var innerBrandOnly = new NodeFxPatch(NodeFxPatchMask.InnerShadowColor, innerShadow: new InnerShadow(0f, 0f, 0f, 0f, brand));
        NodeFxPatch innerTinted = NodeFxPatch.Merge(in innerLg, in innerBrandOnly);
        Assert.Equal(16f, innerTinted.InnerShadow.BlurPx);
        Assert.Equal(brand, innerTinted.InnerShadow.Color);
        var innerCleared = new NodeFxPatch(NodeFxPatchMask.ClearInnerShadow);
        NodeFxPatch innerStillCleared = NodeFxPatch.Merge(in innerCleared, in innerBrandOnly);
        Assert.Equal(NodeFxPatchMask.None, innerStillCleared.Mask & NodeFxPatchMask.InnerShadow);
        Assert.True((innerStillCleared.Mask & NodeFxPatchMask.ClearInnerShadow) != 0);
        Assert.Equal(brand, innerStillCleared.InnerShadow.Color);
    }

    [Fact]
    public void A9a_Round5_FluentFallbackPreservation_AndDirectFrameApplicationParity()
    {
        ColorToken brand = ColorToken.FromThemeSlot(24);
        ColorToken accent = ColorToken.FromTheme(ThemeColorId.Accent);
        ColorToken shadowDefault = ColorToken.FromTheme(ThemeColorId.Shadow);
        ColorToken focusRing = ColorToken.FromTheme(ThemeColorId.FocusRing);

        // 1. Finding 1: Fluent builders preserve ShadowColorIsFallback (Merge + ApplyTo), while explicit shadow replacement/clear resets it.
        Style baseShadowVals = default;
        baseShadowVals.ShadowOffsetY = 4f;
        baseShadowVals.ShadowBlur = 12f;
        baseShadowVals.ShadowColor = brand;
        const StyleOverrideMask shadowMask =
            StyleOverrideMask.ShadowOffsetX | StyleOverrideMask.ShadowOffsetY |
            StyleOverrideMask.ShadowBlur | StyleOverrideMask.ShadowSpread | StyleOverrideMask.ShadowColor;
        var baseBrandShadow = new StyleOverride(in baseShadowVals, shadowMask);

        Style lgShadowVals = default;
        lgShadowVals.ShadowOffsetY = 10f;
        lgShadowVals.ShadowBlur = 24f;
        lgShadowVals.ShadowColor = shadowDefault;
        StyleOverride fallbackLg = new StyleOverride(in lgShadowVals, shadowMask)
            .WithShadowColorFallback(true)
            .WithPaddingX(4f)
            .WithOpacity(0.5f)
            .WithBorderTop(2f)
            .WithFontWeight(600)
            .WithTextOverflow(TextOverflow.Ellipsis)
            .WithSolidBackground(accent)
            .WithEffectPatch(new NodeEffectPatch(NodeEffectPatchMask.RingShadow | NodeEffectPatchMask.RingColorFallback, ringShadow: new ExtraShadow(0f, 0f, 0f, 2f, focusRing)))
            .WithFxPatch(new NodeFxPatch(NodeFxPatchMask.Dither));

        StyleOverride mergedShadow = StyleOverride.Merge(in baseBrandShadow, in fallbackLg);
        Assert.Equal(24f, mergedShadow.Values.ShadowBlur);
        Assert.Equal(brand, mergedShadow.Values.ShadowColor);
        Assert.Equal(0.5f, mergedShadow.VisualEffect.Opacity, precision: 3);

        // ApplyTo directly on a base Style with visible ShadowColor also preserves Brand when ShadowColorIsFallback is set.
        Style directStyle = Style.Default;
        directStyle.ShadowColor = brand;
        fallbackLg.ApplyTo(ref directStyle);
        Assert.Equal(24f, directStyle.ShadowBlur);
        Assert.Equal(brand, directStyle.ShadowColor);

        // Explicit WithShadows / ClearOuterShadow intentionally clear ShadowColorIsFallback.
        StyleOverride explicitReplace = fallbackLg.WithShadows(new ShadowLayer(0f, 8f, 16f, 0f, shadowDefault));
        Assert.Equal(shadowDefault, StyleOverride.Merge(in baseBrandShadow, in explicitReplace).Values.ShadowColor);
        StyleOverride clearedShadow = fallbackLg.ClearOuterShadow();
        Assert.Equal(ColorToken.Transparent, StyleOverride.Merge(in baseBrandShadow, in clearedShadow).Values.ShadowColor);

        // 2. Findings 2 & 3: Direct sequential FrameBuilder application matches pre-merged patch application in FrameArena buffers.
        var ring2Brand = new NodeEffectPatch(NodeEffectPatchMask.RingShadow | NodeEffectPatchMask.RingColor, ringShadow: new ExtraShadow(0f, 0f, 0f, 2f, brand));
        var ring4Fallback = new NodeEffectPatch(NodeEffectPatchMask.RingShadow | NodeEffectPatchMask.RingColorFallback, ringShadow: new ExtraShadow(0f, 0f, 0f, 4f, focusRing));
        NodeEffectPatch mergedRing = NodeEffectPatch.Merge(in ring2Brand, in ring4Fallback);

        var innerBase = new NodeFxPatch(NodeFxPatchMask.InnerShadow | NodeFxPatchMask.InnerShadowColorFallback, innerShadow: new InnerShadow(0f, 2f, 6f, 0f, shadowDefault));
        var innerBrandTint = new NodeFxPatch(NodeFxPatchMask.InnerShadowColor, innerShadow: new InnerShadow(0f, 0f, 0f, 0f, brand));
        var innerLgFallback = new NodeFxPatch(NodeFxPatchMask.InnerShadow | NodeFxPatchMask.InnerShadowColorFallback, innerShadow: new InnerShadow(0f, 5f, 16f, 1f, shadowDefault));
        var innerClear = new NodeFxPatch(NodeFxPatchMask.ClearInnerShadow);
        NodeFxPatch mergedInnerTint = NodeFxPatch.Merge(in innerBase, in innerBrandTint);
        NodeFxPatch mergedInnerGeom = NodeFxPatch.Merge(in mergedInnerTint, in innerLgFallback);

        var shimmerBase = new NodeFxPatch(NodeFxPatchMask.Shimmer | NodeFxPatchMask.ShimmerColorFallback, shimmerSpeed: 1f, shimmerAngleRad: 0.45f, shimmerColor: ColorToken.FromHexRgba(0xFFFFFF44u));
        var shimmerBrandTint = new NodeFxPatch(NodeFxPatchMask.ShimmerColor, shimmerColor: brand);
        var shimmerFastFallback = new NodeFxPatch(NodeFxPatchMask.Shimmer | NodeFxPatchMask.ShimmerColorFallback, shimmerSpeed: 2.5f, shimmerAngleRad: 0.9f, shimmerColor: ColorToken.FromHexRgba(0xFFFFFF44u));
        var shimmerClear = new NodeFxPatch(NodeFxPatchMask.ClearShimmer);
        NodeFxPatch mergedShimmerTint = NodeFxPatch.Merge(in shimmerBase, in shimmerBrandTint);

        var glowBase = new NodeFxPatch(NodeFxPatchMask.RingGlow | NodeFxPatchMask.RingGlowColorFallback, ringGlowRadiusPx: 8f, ringGlowIntensity: 1f, ringGlowColor: focusRing);
        var glowBrandTint = new NodeFxPatch(NodeFxPatchMask.RingGlowColor, ringGlowColor: brand);
        var glowBigFallback = new NodeFxPatch(NodeFxPatchMask.RingGlow | NodeFxPatchMask.RingGlowColorFallback, ringGlowRadiusPx: 14f, ringGlowIntensity: 1.5f, ringGlowColor: focusRing);
        var glowClear = new NodeFxPatch(NodeFxPatchMask.ClearRingGlow);
        NodeFxPatch mergedGlowTint = NodeFxPatch.Merge(in glowBase, in glowBrandTint);

        using var seqArena = new FrameArena();
        using var mergedArena = new FrameArena();
        FrameBuilder seq = seqArena.BeginFrame(800f, 600f, 1f);
        FrameBuilder merged = mergedArena.BeginFrame(800f, 600f, 1f);

        Style boxStyle = Style.Default;
        _ = seq.OpenCol(in boxStyle);
        _ = merged.OpenCol(in boxStyle);

        // Node 0: Ring fallback parity (sequential vs pre-merged).
        uint seqRingNode = seq.OpenBox(in boxStyle);
        seq.ApplyNodeEffectPatch(seqRingNode, in ring2Brand);
        seq.ApplyNodeEffectPatch(seqRingNode, in ring4Fallback);
        seq.CloseBox();

        uint mergedRingNode = merged.OpenBox(in boxStyle);
        merged.ApplyNodeEffectPatch(mergedRingNode, in mergedRing);
        merged.CloseBox();

        // Node 1: Standalone fallback ring with no prior ring uses FocusRing default.
        uint seqDefaultRingNode = seq.OpenBox(in boxStyle);
        seq.ApplyNodeEffectPatch(seqDefaultRingNode, in ring4Fallback);
        seq.CloseBox();

        // Node 2: InnerShadow tint-only parity (sequential vs pre-merged).
        uint seqInnerNode = seq.OpenBox(in boxStyle);
        seq.ApplyNodeFxPatch(seqInnerNode, in innerBase);
        seq.ApplyNodeFxPatch(seqInnerNode, in innerBrandTint);
        seq.CloseBox();

        uint mergedInnerNode = merged.OpenBox(in boxStyle);
        merged.ApplyNodeFxPatch(mergedInnerNode, in mergedInnerTint);
        merged.CloseBox();

        // Node 3: InnerShadow fallback geometry preserves existing Brand color.
        uint seqInnerGeomNode = seq.OpenBox(in boxStyle);
        seq.ApplyNodeFxPatch(seqInnerGeomNode, in innerBase);
        seq.ApplyNodeFxPatch(seqInnerGeomNode, in innerBrandTint);
        seq.ApplyNodeFxPatch(seqInnerGeomNode, in innerLgFallback);
        seq.CloseBox();

        uint mergedInnerGeomNode = merged.OpenBox(in boxStyle);
        merged.ApplyNodeFxPatch(mergedInnerGeomNode, in mergedInnerGeom);
        merged.CloseBox();

        // Node 4: Cleared InnerShadow + tint-only does NOT reactivate inner shadow.
        uint seqClearedInner = seq.OpenBox(in boxStyle);
        seq.ApplyNodeFxPatch(seqClearedInner, in innerBase);
        seq.ApplyNodeFxPatch(seqClearedInner, in innerClear);
        seq.ApplyNodeFxPatch(seqClearedInner, in innerBrandTint);
        seq.CloseBox();

        // Node 5: Shimmer + RingGlow tint-only parity (sequential vs pre-merged).
        uint seqFxNode = seq.OpenBox(in boxStyle);
        seq.ApplyNodeFxPatch(seqFxNode, in shimmerBase);
        seq.ApplyNodeFxPatch(seqFxNode, in shimmerBrandTint);
        seq.ApplyNodeFxPatch(seqFxNode, in glowBase);
        seq.ApplyNodeFxPatch(seqFxNode, in glowBrandTint);
        seq.CloseBox();

        uint mergedFxNode = merged.OpenBox(in boxStyle);
        merged.ApplyNodeFxPatch(mergedFxNode, in mergedShimmerTint);
        merged.ApplyNodeFxPatch(mergedFxNode, in mergedGlowTint);
        merged.CloseBox();

        // Node 6: Shimmer & RingGlow fallback geometry preserve existing Brand color.
        uint seqFxFallbackNode = seq.OpenBox(in boxStyle);
        seq.ApplyNodeFxPatch(seqFxFallbackNode, in shimmerBase);
        seq.ApplyNodeFxPatch(seqFxFallbackNode, in shimmerBrandTint);
        seq.ApplyNodeFxPatch(seqFxFallbackNode, in shimmerFastFallback);
        seq.ApplyNodeFxPatch(seqFxFallbackNode, in glowBase);
        seq.ApplyNodeFxPatch(seqFxFallbackNode, in glowBrandTint);
        seq.ApplyNodeFxPatch(seqFxFallbackNode, in glowBigFallback);
        seq.CloseBox();

        // Node 7: Cleared Shimmer & RingGlow + tint-only stay cleared (never reactivate).
        uint seqFxClearedNode = seq.OpenBox(in boxStyle);
        seq.ApplyNodeFxPatch(seqFxClearedNode, in shimmerBase);
        seq.ApplyNodeFxPatch(seqFxClearedNode, in shimmerClear);
        seq.ApplyNodeFxPatch(seqFxClearedNode, in shimmerBrandTint);
        seq.ApplyNodeFxPatch(seqFxClearedNode, in glowBase);
        seq.ApplyNodeFxPatch(seqFxClearedNode, in glowClear);
        seq.ApplyNodeFxPatch(seqFxClearedNode, in glowBrandTint);
        seq.CloseBox();

        seq.CloseCol();
        merged.CloseCol();

        Assert.True(seqArena.TryGetNodeEffect(seqRingNode, out NodeEffectExt seqRingFx));
        Assert.True(mergedArena.TryGetNodeEffect(mergedRingNode, out NodeEffectExt mergedRingFx));
        ExtraShadow[] seqRingShadows = seqArena.ActiveExtraShadows.Slice(seqRingFx.ExtraShadowStart, seqRingFx.ExtraShadowCount).ToArray();
        ExtraShadow[] mergedRingShadows = mergedArena.ActiveExtraShadows.Slice(mergedRingFx.ExtraShadowStart, mergedRingFx.ExtraShadowCount).ToArray();
        Assert.Single(seqRingShadows);
        Assert.Single(mergedRingShadows);
        Assert.Equal(mergedRingShadows[0], seqRingShadows[0]);
        Assert.Equal(4f, seqRingShadows[0].SpreadPx);
        Assert.Equal(brand, seqRingShadows[0].Color);

        Assert.True(seqArena.TryGetNodeEffect(seqDefaultRingNode, out NodeEffectExt seqDefaultRingFx));
        ExtraShadow[] seqDefaultRingShadows = seqArena.ActiveExtraShadows.Slice(seqDefaultRingFx.ExtraShadowStart, seqDefaultRingFx.ExtraShadowCount).ToArray();
        Assert.Single(seqDefaultRingShadows);
        Assert.Equal(4f, seqDefaultRingShadows[0].SpreadPx);
        Assert.Equal(focusRing, seqDefaultRingShadows[0].Color);

        Assert.Equal(mergedArena.GetNodeInnerShadows(mergedInnerNode).ToArray(), seqArena.GetNodeInnerShadows(seqInnerNode).ToArray());
        Assert.Equal(6f, seqArena.GetNodeInnerShadows(seqInnerNode)[0].BlurPx);
        Assert.Equal(brand, seqArena.GetNodeInnerShadows(seqInnerNode)[0].Color);

        Assert.Equal(mergedArena.GetNodeInnerShadows(mergedInnerGeomNode).ToArray(), seqArena.GetNodeInnerShadows(seqInnerGeomNode).ToArray());
        Assert.Equal(16f, seqArena.GetNodeInnerShadows(seqInnerGeomNode)[0].BlurPx);
        Assert.Equal(brand, seqArena.GetNodeInnerShadows(seqInnerGeomNode)[0].Color);

        Assert.Empty(seqArena.GetNodeInnerShadows(seqClearedInner).ToArray());

        Assert.Equal(mergedArena.GetNodeFxDescriptors(mergedFxNode).ToArray(), seqArena.GetNodeFxDescriptors(seqFxNode).ToArray());
        Assert.Contains(seqArena.GetNodeFxDescriptors(seqFxNode).ToArray(), d => d.Kind == GpuFxKind.Shimmer && d.Color0 == brand && MathF.Abs(d.Param2 - 1f) < 1e-4f);
        Assert.Contains(seqArena.GetNodeFxDescriptors(seqFxNode).ToArray(), d => d.Kind == GpuFxKind.RingGlow && d.Color0 == brand && MathF.Abs(d.Param0 - 8f) < 1e-4f);

        GpuFxDescriptor[] fbDescs = seqArena.GetNodeFxDescriptors(seqFxFallbackNode).ToArray();
        Assert.Equal(2, fbDescs.Length);
        Assert.Contains(fbDescs, d => d.Kind == GpuFxKind.Shimmer && d.Color0 == brand && MathF.Abs(d.Param2 - 2.5f) < 1e-4f);
        Assert.Contains(fbDescs, d => d.Kind == GpuFxKind.RingGlow && d.Color0 == brand && MathF.Abs(d.Param0 - 14f) < 1e-4f);

        Assert.Empty(seqArena.GetNodeFxDescriptors(seqFxClearedNode).ToArray());
    }

    [Fact]
    public void A9a_Round6_AssociativeResetAndCompositionMatrix_AllFiveEffectChannels_ZeroGc()
    {
        ColorToken brand = ColorToken.FromThemeSlot(24);
        ColorToken shadowDefault = ColorToken.FromTheme(ThemeColorId.Shadow);
        ColorToken focusRing = ColorToken.FromTheme(ThemeColorId.FocusRing);
        ColorToken shimmerDefault = ColorToken.FromHexRgba(0xFFFFFF44u);

        // 1. Outer shadow (StyleOverride): exact Round 6 grouped-reset repro + full {G, T, C, E} associativity matrix.
        Style brandedStyle = Style.Default;
        brandedStyle.ShadowOffsetY = 4f;
        brandedStyle.ShadowBlur = 12f;
        brandedStyle.ShadowColor = brand;

        StyleOverride sReset = StyleOverride.Empty.ClearOuterShadow();
        StyleOverride sFallback = StyleOverride.Empty
            .WithShadows(new ShadowLayer(0f, 1f, 6f, 0f, shadowDefault))
            .WithShadowColorFallback(true);
        StyleOverride sExplicit = StyleOverride.Empty
            .WithShadows(new ShadowLayer(0f, 4f, 12f, 0f, brand));
        Style tintStyle = default;
        tintStyle.ShadowColor = brand;
        var sTint = new StyleOverride(in tintStyle, StyleOverrideMask.ShadowColor);

        Style seqApply = sReset.Apply(in brandedStyle);
        sFallback.ApplyTo(ref seqApply);
        Style groupedApply = StyleOverride.Merge(in sReset, in sFallback).Apply(in brandedStyle);
        Assert.Equal(shadowDefault, seqApply.ShadowColor);
        Assert.Equal(shadowDefault, groupedApply.ShadowColor);

        StyleOverride sECGLeft = StyleOverride.Merge(StyleOverride.Merge(in sExplicit, in sReset), in sFallback);
        StyleOverride sECGRight = StyleOverride.Merge(in sExplicit, StyleOverride.Merge(in sReset, in sFallback));
        Assert.Equal(shadowDefault, sECGLeft.Values.ShadowColor);
        Assert.Equal(sECGLeft.Values.ShadowColor, sECGRight.Values.ShadowColor);

        StyleOverride sECTGLeft = StyleOverride.Merge(StyleOverride.Merge(StyleOverride.Merge(in sExplicit, in sReset), in sTint), in sFallback);
        StyleOverride sECTGRight = StyleOverride.Merge(in sExplicit, StyleOverride.Merge(in sReset, StyleOverride.Merge(in sTint, in sFallback)));
        Assert.Equal(brand, sECTGLeft.Values.ShadowColor);
        Assert.Equal(sECTGLeft.Values.ShadowColor, sECTGRight.Values.ShadowColor);
        Assert.Equal(brand, StyleOverride.Merge(in sTint, in sFallback).Values.ShadowColor);
        Assert.Equal(brand, StyleOverride.Merge(in sFallback, in sTint).Values.ShadowColor);
        Assert.Equal(brand, StyleOverride.Merge(in sExplicit, in sFallback).Values.ShadowColor);
        Assert.Equal(ColorToken.Transparent, StyleOverride.Merge(in sExplicit, in sReset).Values.ShadowColor);

        // 2. Ring (NodeEffectPatch): all 8 {G, T, C, E} sequences with left vs right associativity.
        var rG = new NodeEffectPatch(NodeEffectPatchMask.RingShadow | NodeEffectPatchMask.RingColorFallback, ringShadow: new ExtraShadow(0f, 0f, 0f, 4f, focusRing));
        var rT = new NodeEffectPatch(NodeEffectPatchMask.RingColor, ringShadow: new ExtraShadow(0f, 0f, 0f, 0f, brand));
        var rC = new NodeEffectPatch(NodeEffectPatchMask.RingShadow, ringShadow: default);
        var rE = new NodeEffectPatch(NodeEffectPatchMask.RingShadow | NodeEffectPatchMask.RingColor, ringShadow: new ExtraShadow(0f, 0f, 0f, 2f, brand));

        Assert.Equal(brand, NodeEffectPatch.Merge(in rG, in rT).RingShadow.Color);
        Assert.Equal(brand, NodeEffectPatch.Merge(in rT, in rG).RingShadow.Color);
        Assert.Equal(brand, NodeEffectPatch.Merge(in rE, in rG).RingShadow.Color);
        Assert.Equal(0f, NodeEffectPatch.Merge(in rE, in rC).RingShadow.SpreadPx);
        NodeEffectPatch rECGLeft = NodeEffectPatch.Merge(NodeEffectPatch.Merge(in rE, in rC), in rG);
        NodeEffectPatch rECGRight = NodeEffectPatch.Merge(in rE, NodeEffectPatch.Merge(in rC, in rG));
        Assert.Equal(focusRing, rECGLeft.RingShadow.Color);
        Assert.Equal(rECGLeft, rECGRight);
        Assert.Equal(0f, NodeEffectPatch.Merge(NodeEffectPatch.Merge(in rE, in rC), in rT).RingShadow.SpreadPx);
        NodeEffectPatch rECTGLeft = NodeEffectPatch.Merge(NodeEffectPatch.Merge(NodeEffectPatch.Merge(in rE, in rC), in rT), in rG);
        NodeEffectPatch rECTGRight = NodeEffectPatch.Merge(in rE, NodeEffectPatch.Merge(in rC, NodeEffectPatch.Merge(in rT, in rG)));
        Assert.Equal(brand, rECTGLeft.RingShadow.Color);
        Assert.Equal(rECTGLeft, rECTGRight);
        Assert.Equal(brand, NodeEffectPatch.Merge(NodeEffectPatch.Merge(in rG, in rT), in rG).RingShadow.Color);
        Assert.Equal(NodeEffectPatch.Merge(NodeEffectPatch.Merge(in rG, in rT), in rG), NodeEffectPatch.Merge(in rG, NodeEffectPatch.Merge(in rT, in rG)));

        // 3. InnerShadow, Shimmer, RingGlow (NodeFxPatch): all 8 {G, T, C, E} sequences with left vs right associativity.
        AssertFxAssociativity(
            g: new NodeFxPatch(NodeFxPatchMask.InnerShadow | NodeFxPatchMask.InnerShadowColorFallback, innerShadow: new InnerShadow(0f, 4f, 12f, 0f, shadowDefault)),
            t: new NodeFxPatch(NodeFxPatchMask.InnerShadowColor, innerShadow: new InnerShadow(0f, 0f, 0f, 0f, brand)),
            c: new NodeFxPatch(NodeFxPatchMask.ClearInnerShadow),
            e: new NodeFxPatch(NodeFxPatchMask.InnerShadow | NodeFxPatchMask.InnerShadowColor, innerShadow: new InnerShadow(0f, 2f, 6f, 0f, brand)),
            geomBit: NodeFxPatchMask.InnerShadow,
            getColor: static p => p.InnerShadow.Color,
            expectedBrand: brand,
            expectedDefault: shadowDefault);

        AssertFxAssociativity(
            g: new NodeFxPatch(NodeFxPatchMask.Shimmer | NodeFxPatchMask.ShimmerColorFallback, shimmerSpeed: 1.5f, shimmerAngleRad: 0.45f, shimmerColor: shimmerDefault),
            t: new NodeFxPatch(NodeFxPatchMask.ShimmerColor, shimmerColor: brand),
            c: new NodeFxPatch(NodeFxPatchMask.ClearShimmer),
            e: new NodeFxPatch(NodeFxPatchMask.Shimmer | NodeFxPatchMask.ShimmerColor, shimmerSpeed: 1f, shimmerAngleRad: 0.45f, shimmerColor: brand),
            geomBit: NodeFxPatchMask.Shimmer,
            getColor: static p => p.ShimmerColor,
            expectedBrand: brand,
            expectedDefault: shimmerDefault);

        AssertFxAssociativity(
            g: new NodeFxPatch(NodeFxPatchMask.RingGlow | NodeFxPatchMask.RingGlowColorFallback, ringGlowRadiusPx: 12f, ringGlowIntensity: 1.2f, ringGlowColor: focusRing),
            t: new NodeFxPatch(NodeFxPatchMask.RingGlowColor, ringGlowColor: brand),
            c: new NodeFxPatch(NodeFxPatchMask.ClearRingGlow),
            e: new NodeFxPatch(NodeFxPatchMask.RingGlow | NodeFxPatchMask.RingGlowColor, ringGlowRadiusPx: 8f, ringGlowIntensity: 1f, ringGlowColor: brand),
            geomBit: NodeFxPatchMask.RingGlow,
            getColor: static p => p.RingGlowColor,
            expectedBrand: brand,
            expectedDefault: focusRing);

        // 4. Steady-state 0 B GC across grouped merges on all 3 structs.
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            _ = StyleOverride.Merge(in sExplicit, StyleOverride.Merge(in sReset, in sFallback));
            _ = NodeEffectPatch.Merge(in rE, NodeEffectPatch.Merge(in rC, in rG));
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - gcBefore);
    }

    private static void AssertFxAssociativity(
        NodeFxPatch g,
        NodeFxPatch t,
        NodeFxPatch c,
        NodeFxPatch e,
        NodeFxPatchMask geomBit,
        Func<NodeFxPatch, ColorToken> getColor,
        ColorToken expectedBrand,
        ColorToken expectedDefault)
    {
        Assert.Equal(expectedBrand, getColor(NodeFxPatch.Merge(in g, in t)));
        Assert.Equal(expectedBrand, getColor(NodeFxPatch.Merge(in t, in g)));
        Assert.Equal(expectedBrand, getColor(NodeFxPatch.Merge(in e, in g)));
        Assert.Equal(NodeFxPatchMask.None, NodeFxPatch.Merge(in e, in c).Mask & geomBit);

        NodeFxPatch ecgLeft = NodeFxPatch.Merge(NodeFxPatch.Merge(in e, in c), in g);
        NodeFxPatch ecgRight = NodeFxPatch.Merge(in e, NodeFxPatch.Merge(in c, in g));
        Assert.Equal(expectedDefault, getColor(ecgLeft));
        Assert.Equal(ecgLeft, ecgRight);

        NodeFxPatch ectLeft = NodeFxPatch.Merge(NodeFxPatch.Merge(in e, in c), in t);
        NodeFxPatch ectRight = NodeFxPatch.Merge(in e, NodeFxPatch.Merge(in c, in t));
        Assert.Equal(NodeFxPatchMask.None, ectLeft.Mask & geomBit);
        Assert.Equal(ectLeft, ectRight);

        NodeFxPatch ectgLeft = NodeFxPatch.Merge(ectLeft, in g);
        NodeFxPatch ectgRight = NodeFxPatch.Merge(in e, NodeFxPatch.Merge(in c, NodeFxPatch.Merge(in t, in g)));
        Assert.Equal(expectedBrand, getColor(ectgLeft));
        Assert.Equal(ectgLeft, ectgRight);

        NodeFxPatch gtgLeft = NodeFxPatch.Merge(NodeFxPatch.Merge(in g, in t), in g);
        NodeFxPatch gtgRight = NodeFxPatch.Merge(in g, NodeFxPatch.Merge(in t, in g));
        Assert.Equal(expectedBrand, getColor(gtgLeft));
        Assert.Equal(gtgLeft, gtgRight);
    }

    [Fact]
    public void A9a_Round7_ExhaustiveLegacyAndExplicitAssociativityMatrices_ZeroGc()
    {
        ColorToken brand = ColorToken.FromThemeSlot(24);
        ColorToken accent = ColorToken.FromTheme(ThemeColorId.Accent);
        ColorToken shadowDefault = ColorToken.FromTheme(ThemeColorId.Shadow);
        ColorToken focusRing = ColorToken.FromTheme(ThemeColorId.FocusRing);
        ColorToken shimmerDefault = ColorToken.FromHexRgba(0xFFFFFF44u);

        // 1. Exact Round 7 public fluent-builder reproductions via StyleOverride.Merge: Merge(Merge(A, B), C) == Merge(A, Merge(B, C)).
        StyleOverride innerA = StyleOverride.Empty.WithInnerShadow(new InnerShadow(0f, 2f, 6f, 0f, brand));
        StyleOverride innerB = StyleOverride.Empty.WithInnerShadow(new InnerShadow(0f, 3f, 8f, 0f, accent));
        StyleOverride innerC = StyleOverride.Empty.WithFxPatch(new NodeFxPatch(
            NodeFxPatchMask.InnerShadow | NodeFxPatchMask.InnerShadowColorFallback,
            innerShadow: new InnerShadow(0f, 5f, 16f, 1f, shadowDefault)));
        Assert.Equal(accent, StyleOverride.Merge(StyleOverride.Merge(in innerA, in innerB), in innerC).FxPatch.InnerShadow.Color);
        Assert.Equal(accent, StyleOverride.Merge(in innerA, StyleOverride.Merge(in innerB, in innerC)).FxPatch.InnerShadow.Color);

        StyleOverride shimmerA = StyleOverride.Empty.WithShimmer(1f, 0.45f, brand);
        StyleOverride shimmerB = StyleOverride.Empty.WithShimmer(1.5f, 0.5f, accent);
        StyleOverride shimmerC = StyleOverride.Empty.WithFxPatch(new NodeFxPatch(
            NodeFxPatchMask.Shimmer | NodeFxPatchMask.ShimmerColorFallback,
            shimmerSpeed: 2f,
            shimmerAngleRad: 0.7f,
            shimmerColor: shimmerDefault));
        Assert.Equal(accent, StyleOverride.Merge(StyleOverride.Merge(in shimmerA, in shimmerB), in shimmerC).FxPatch.ShimmerColor);
        Assert.Equal(accent, StyleOverride.Merge(in shimmerA, StyleOverride.Merge(in shimmerB, in shimmerC)).FxPatch.ShimmerColor);

        StyleOverride glowA = StyleOverride.Empty.WithRingGlow(8f, 1f, brand);
        StyleOverride glowB = StyleOverride.Empty.WithRingGlow(10f, 1.2f, accent);
        StyleOverride glowC = StyleOverride.Empty.WithFxPatch(new NodeFxPatch(
            NodeFxPatchMask.RingGlow | NodeFxPatchMask.RingGlowColorFallback,
            ringGlowRadiusPx: 14f,
            ringGlowIntensity: 1.5f,
            ringGlowColor: focusRing));
        Assert.Equal(accent, StyleOverride.Merge(StyleOverride.Merge(in glowA, in glowB), in glowC).FxPatch.RingGlowColor);
        Assert.Equal(accent, StyleOverride.Merge(in glowA, StyleOverride.Merge(in glowB, in glowC)).FxPatch.RingGlowColor);

        // 2. Exhaustive 7x7x7 = 343 triple associativity matrix for InnerShadow, Shimmer, and RingGlow (1,029 triples).
        NodeFxPatch[] innerOps =
        [
            default,
            new NodeFxPatch(NodeFxPatchMask.InnerShadow | NodeFxPatchMask.InnerShadowColorFallback, innerShadow: new InnerShadow(0f, 4f, 12f, 0f, shadowDefault)),
            new NodeFxPatch(NodeFxPatchMask.InnerShadowColor, innerShadow: new InnerShadow(0f, 0f, 0f, 0f, brand)),
            new NodeFxPatch(NodeFxPatchMask.ClearInnerShadow),
            new NodeFxPatch(NodeFxPatchMask.InnerShadow | NodeFxPatchMask.InnerShadowColor, innerShadow: new InnerShadow(0f, 2f, 6f, 0f, brand)),
            innerA.FxPatch,
            innerB.FxPatch,
        ];
        AssertExhaustiveFxMatrix(innerOps, innerOps[4], innerOps[1], NodeFxPatchMask.InnerShadow, static p => p.InnerShadow.Color);

        NodeFxPatch[] shimmerOps =
        [
            default,
            shimmerC.FxPatch,
            new NodeFxPatch(NodeFxPatchMask.ShimmerColor, shimmerColor: brand),
            new NodeFxPatch(NodeFxPatchMask.ClearShimmer),
            new NodeFxPatch(NodeFxPatchMask.Shimmer | NodeFxPatchMask.ShimmerColor, shimmerSpeed: 1f, shimmerAngleRad: 0.45f, shimmerColor: brand),
            shimmerA.FxPatch,
            shimmerB.FxPatch,
        ];
        AssertExhaustiveFxMatrix(shimmerOps, shimmerOps[4], shimmerOps[1], NodeFxPatchMask.Shimmer, static p => p.ShimmerColor);

        NodeFxPatch[] glowOps =
        [
            default,
            glowC.FxPatch,
            new NodeFxPatch(NodeFxPatchMask.RingGlowColor, ringGlowColor: brand),
            new NodeFxPatch(NodeFxPatchMask.ClearRingGlow),
            new NodeFxPatch(NodeFxPatchMask.RingGlow | NodeFxPatchMask.RingGlowColor, ringGlowRadiusPx: 8f, ringGlowIntensity: 1f, ringGlowColor: brand),
            glowA.FxPatch,
            glowB.FxPatch,
        ];
        AssertExhaustiveFxMatrix(glowOps, glowOps[4], glowOps[1], NodeFxPatchMask.RingGlow, static p => p.RingGlowColor);

        // 3. Exhaustive 7x7x7 = 343 triple associativity matrix for Ring (including legacy colored & spread-only RingShadow).
        NodeEffectPatch[] ringOps =
        [
            default,
            new NodeEffectPatch(NodeEffectPatchMask.RingShadow | NodeEffectPatchMask.RingColorFallback, ringShadow: new ExtraShadow(0f, 0f, 0f, 4f, focusRing)),
            new NodeEffectPatch(NodeEffectPatchMask.RingColor, ringShadow: new ExtraShadow(0f, 0f, 0f, 0f, brand)),
            new NodeEffectPatch(NodeEffectPatchMask.RingShadow, ringShadow: default),
            new NodeEffectPatch(NodeEffectPatchMask.RingShadow | NodeEffectPatchMask.RingColor, ringShadow: new ExtraShadow(0f, 0f, 0f, 2f, brand)),
            new NodeEffectPatch(NodeEffectPatchMask.RingShadow, ringShadow: new ExtraShadow(0f, 0f, 0f, 3f, accent)),
            new NodeEffectPatch(NodeEffectPatchMask.RingShadow, ringShadow: new ExtraShadow(0f, 0f, 0f, 5f, default)),
        ];
        for (int i = 0; i < ringOps.Length; i++)
        {
            for (int j = 0; j < ringOps.Length; j++)
            {
                for (int k = 0; k < ringOps.Length; k++)
                {
                    NodeEffectPatch left = NodeEffectPatch.Merge(NodeEffectPatch.Merge(in ringOps[i], in ringOps[j]), in ringOps[k]);
                    NodeEffectPatch right = NodeEffectPatch.Merge(in ringOps[i], NodeEffectPatch.Merge(in ringOps[j], in ringOps[k]));
                    Assert.Equal(left.RingShadow, right.RingShadow);
                    // Also assert observational equivalence under both a preceding explicit ring and a trailing fallback ring.
                    Assert.Equal(
                        NodeEffectPatch.Merge(in ringOps[4], in left).RingShadow,
                        NodeEffectPatch.Merge(in ringOps[4], in right).RingShadow);
                    Assert.Equal(
                        NodeEffectPatch.Merge(in left, in ringOps[1]).RingShadow,
                        NodeEffectPatch.Merge(in right, in ringOps[1]).RingShadow);
                }
            }
        }
    }

    private static void AssertExhaustiveFxMatrix(
        NodeFxPatch[] ops,
        NodeFxPatch leadingExplicit,
        NodeFxPatch trailingFallback,
        NodeFxPatchMask geomBit,
        Func<NodeFxPatch, ColorToken> getColor)
    {
        for (int i = 0; i < ops.Length; i++)
        {
            for (int j = 0; j < ops.Length; j++)
            {
                for (int k = 0; k < ops.Length; k++)
                {
                    NodeFxPatch left = NodeFxPatch.Merge(NodeFxPatch.Merge(in ops[i], in ops[j]), in ops[k]);
                    NodeFxPatch right = NodeFxPatch.Merge(in ops[i], NodeFxPatch.Merge(in ops[j], in ops[k]));
                    Assert.Equal(left.Mask & geomBit, right.Mask & geomBit);
                    Assert.Equal(getColor(left), getColor(right));
                    // Observational equivalence under both a leading explicit patch and a trailing fallback patch.
                    NodeFxPatch leadL = NodeFxPatch.Merge(in leadingExplicit, in left);
                    NodeFxPatch leadR = NodeFxPatch.Merge(in leadingExplicit, in right);
                    Assert.Equal(leadL.Mask & geomBit, leadR.Mask & geomBit);
                    Assert.Equal(getColor(leadL), getColor(leadR));
                    NodeFxPatch trailL = NodeFxPatch.Merge(in left, in trailingFallback);
                    NodeFxPatch trailR = NodeFxPatch.Merge(in right, in trailingFallback);
                    Assert.Equal(trailL.Mask & geomBit, trailR.Mask & geomBit);
                    Assert.Equal(getColor(trailL), getColor(trailR));
                }
            }
        }
    }

    [Fact]
    public void A9a_Round8_FrameLevelRingClearAndSpreadOnlyParity_125Triples()
    {
        ColorToken brand = ColorToken.FromThemeSlot(24);
        ColorToken accent = ColorToken.FromTheme(ThemeColorId.Accent);
        ColorToken focusRing = ColorToken.FromTheme(ThemeColorId.FocusRing);

        var clear = new NodeEffectPatch(NodeEffectPatchMask.RingShadow);
        var spread5 = new NodeEffectPatch(NodeEffectPatchMask.RingShadow, ringShadow: new ExtraShadow(0f, 0f, 0f, 5f, default));
        var spread7 = new NodeEffectPatch(NodeEffectPatchMask.RingShadow, ringShadow: new ExtraShadow(0f, 0f, 0f, 7f, default));
        var brandRing = new NodeEffectPatch(NodeEffectPatchMask.RingShadow | NodeEffectPatchMask.RingColor, ringShadow: new ExtraShadow(0f, 0f, 0f, 2f, brand));
        var legacyAccent = new NodeEffectPatch(NodeEffectPatchMask.RingShadow, ringShadow: new ExtraShadow(0f, 0f, 0f, 3f, accent));
        var fallbackGeom = new NodeEffectPatch(NodeEffectPatchMask.RingShadow | NodeEffectPatchMask.RingColorFallback, ringShadow: new ExtraShadow(0f, 0f, 0f, 4f, focusRing));
        var explicitTransparent = new NodeEffectPatch(NodeEffectPatchMask.RingColor, ringShadow: new ExtraShadow(0f, 0f, 0f, 0f, ColorToken.Transparent));

        // 1. Clear -> spread-only restores visible FocusRing (sequential == merged).
        ExtraShadow[] clearSpreadSeq = ApplyRingPatchesToArena(clear, spread5);
        ExtraShadow[] clearSpreadMerged = ApplyRingPatchesToArena(NodeEffectPatch.Merge(in clear, in spread5));
        Assert.Single(clearSpreadSeq);
        Assert.Equal(new ExtraShadow(0f, 0f, 0f, 5f, focusRing), clearSpreadSeq[0]);
        Assert.Equal(clearSpreadSeq, clearSpreadMerged);

        // 2. Brand -> Clear -> spread-only restores visible FocusRing (sequential == left-merged == right-merged).
        ExtraShadow[] bcsSeq = ApplyRingPatchesToArena(brandRing, clear, spread5);
        ExtraShadow[] bcsLeft = ApplyRingPatchesToArena(NodeEffectPatch.Merge(NodeEffectPatch.Merge(in brandRing, in clear), in spread5));
        ExtraShadow[] bcsRight = ApplyRingPatchesToArena(NodeEffectPatch.Merge(in brandRing, NodeEffectPatch.Merge(in clear, in spread5)));
        Assert.Single(bcsSeq);
        Assert.Equal(new ExtraShadow(0f, 0f, 0f, 5f, focusRing), bcsSeq[0]);
        Assert.Equal(bcsSeq, bcsLeft);
        Assert.Equal(bcsSeq, bcsRight);

        // 3. Clear -> spread-only -> spread-only restores visible FocusRing at latest spread.
        ExtraShadow[] cssSeq = ApplyRingPatchesToArena(clear, spread5, spread7);
        ExtraShadow[] cssLeft = ApplyRingPatchesToArena(NodeEffectPatch.Merge(NodeEffectPatch.Merge(in clear, in spread5), in spread7));
        ExtraShadow[] cssRight = ApplyRingPatchesToArena(NodeEffectPatch.Merge(in clear, NodeEffectPatch.Merge(in spread5, in spread7)));
        Assert.Single(cssSeq);
        Assert.Equal(new ExtraShadow(0f, 0f, 0f, 7f, focusRing), cssSeq[0]);
        Assert.Equal(cssSeq, cssLeft);
        Assert.Equal(cssSeq, cssRight);

        // 4. Clear -> explicit transparent color -> spread-only preserves intentional transparency (distinct from omitted color).
        ExtraShadow[] ctsLeft = ApplyRingPatchesToArena(NodeEffectPatch.Merge(NodeEffectPatch.Merge(in clear, in explicitTransparent), in spread5));
        ExtraShadow[] ctsRight = ApplyRingPatchesToArena(NodeEffectPatch.Merge(in clear, NodeEffectPatch.Merge(in explicitTransparent, in spread5)));
        Assert.Empty(ctsLeft);
        Assert.Empty(ctsRight);

        // 5. Full 5x5x5 = 125 triple frame-level matrix: sequential == left-merged == right-merged in actual FrameArena buffers.
        NodeEffectPatch[] ops = [legacyAccent, clear, spread5, fallbackGeom, brandRing];
        for (int i = 0; i < ops.Length; i++)
        {
            for (int j = 0; j < ops.Length; j++)
            {
                for (int k = 0; k < ops.Length; k++)
                {
                    ExtraShadow[] seq = ApplyRingPatchesToArena(ops[i], ops[j], ops[k]);
                    ExtraShadow[] left = ApplyRingPatchesToArena(NodeEffectPatch.Merge(NodeEffectPatch.Merge(in ops[i], in ops[j]), in ops[k]));
                    ExtraShadow[] right = ApplyRingPatchesToArena(NodeEffectPatch.Merge(in ops[i], NodeEffectPatch.Merge(in ops[j], in ops[k])));
                    Assert.Equal(seq, left);
                    Assert.Equal(seq, right);
                }
            }
        }
    }

    private static ExtraShadow[] ApplyRingPatchesToArena(params NodeEffectPatch[] patches)
    {
        using var arena = new FrameArena();
        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f);
        Style boxStyle = Style.Default;
        uint node = b.OpenBox(in boxStyle);
        for (int i = 0; i < patches.Length; i++)
        {
            b.ApplyNodeEffectPatch(node, in patches[i]);
        }

        b.CloseBox();
        return arena.TryGetNodeEffect(node, out NodeEffectExt fx) && fx.ExtraShadowCount > 0
            ? arena.ActiveExtraShadows.Slice(fx.ExtraShadowStart, fx.ExtraShadowCount).ToArray()
            : [];
    }

    private static void AssertMaskedPair(StyleOverride a, StyleOverride b, StyleOverrideMask expectedMaskBit)
    {
        Assert.True((a.Mask & expectedMaskBit) != 0);
        // Build an equivalent patch starting from Style.Default instead of default(Style).
        Style copy = Style.Default;
        a.ApplyTo(ref copy);
        var fromDefault = new StyleOverride(in copy, a.Mask, in a.VisualEffect, in a.NodeExt, in a.Gradient, a.GradientCleared, in a.Effects, in a.LayoutPatch, in a.FxPatch);
        Assert.Equal(a, fromDefault);
        Assert.Equal(a.GetHashCode(), fromDefault.GetHashCode());
        Assert.NotEqual(a, b);
    }
}
