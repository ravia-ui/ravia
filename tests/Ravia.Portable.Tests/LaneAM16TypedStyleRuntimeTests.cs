using Acme.Controls;
using Xunit;
using static Ravia.Tests.LaneAM16TypedStyleRuntimeTestsSupport;

namespace Ravia.Portable.Tests;

/// <summary>
/// Portable <c>ManagedOnly</c> blocking must-fail tests (<c>A9a-MF1</c>, <c>A9a-MF8</c>) comparing the <c>M16a.1</c> typed
/// style runtime with <c>M16FakeStyleProviders</c>. The cases without the fixture library are in <c>Ravia.Runtime.Tests</c>.
/// </summary>
public sealed class LaneAM16TypedStyleRuntimeTests
{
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
}
