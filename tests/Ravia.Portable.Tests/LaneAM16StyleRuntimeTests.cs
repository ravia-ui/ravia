using Acme.Controls;
using Xunit;

namespace Ravia.Portable.Tests;

/// <summary>
/// Full-suite <c>A9a</c> runtime tests covering <c>M16FakeStyleProviders</c> parity across all 3 systems
/// (<c>A9a-MF1</c>) and non-test LOC gates (<c>A9a-MF8</c>).
/// </summary>
public sealed class LaneAM16StyleRuntimeTests
{
    private static ImmutableStyleProvider CreateDefaultProvider()
    {
        StyleOverride surface = StyleOverride.Empty.WithBorderWidth(1f).WithBorderRadius(Corners.All(8f));
        return ImmutableStyleProvider.Create(
            M16FakeStyleProviders.DefaultId,
            "Default",
            1u,
            rules: [
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget), StyleOverride.Empty.WithPadding(8f, 16f).WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary))),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, Scope: M16FakeStyleProviders.EditorScope), StyleOverride.Empty.WithPadding(6f, 12f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, Variant: M16FakeStyleProviders.PrimaryVariant), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.TextTarget), StyleOverride.Empty.WithFontSize(14f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.PanelTarget), in surface),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ToolbarTarget), StyleOverride.Empty.WithGap(8f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.AcmeButtonTarget), StyleOverride.Empty.WithPadding(8f, 16f).WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.AcmeMeterTarget), StyleOverride.Empty.WithWidth(Dimension.Px(120f))),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.AcmeMeterTarget, Part: M16FakeStyleProviders.MeterFillPart), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
            ],
            publicClasses: [
                new(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in surface),
            ]);
    }

    private static ImmutableStyleProvider CreateCompactProvider()
    {
        StyleOverride surface = StyleOverride.Empty.WithBorderWidth(0f);
        return ImmutableStyleProvider.Create(
            M16FakeStyleProviders.CompactId,
            "Compact",
            1u,
            rules: [
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget), StyleOverride.Empty.WithPadding(4f, 8f).WithWidth(Dimension.Px(120f)).WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary))),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, Scope: M16FakeStyleProviders.EditorScope), StyleOverride.Empty.WithPadding(2f, 6f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget, Variant: M16FakeStyleProviders.PrimaryVariant), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.TextTarget), StyleOverride.Empty.WithFontSize(13f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.PanelTarget), in surface),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.ToolbarTarget), StyleOverride.Empty.WithGap(4f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.AcmeButtonTarget), StyleOverride.Empty.WithPadding(4f, 8f)),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.AcmeMeterTarget), StyleOverride.Empty.WithWidth(Dimension.Px(100f))),
                new(new StyleRuleLookupKey(M16FakeStyleProviders.AcmeMeterTarget, Part: M16FakeStyleProviders.MeterFillPart), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
            ],
            publicClasses: [
                new(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in surface),
            ]);
    }

    [Fact]
    public void A9a_MF1_DefaultAndCompactOracleParityWithM16FakeStyleProviders()
    {
        (IStyleProvider Actual, IStyleProvider Expected)[] pairs =
        [
            (CreateDefaultProvider(), M16FakeStyleProviders.Default),
            (CreateCompactProvider(), M16FakeStyleProviders.Compact),
        ];

        StyleScopeChain noneScope = StyleScopeChain.Empty;
        StyleScopeChain editorScope = StyleScopeChain.Empty.Push(M16FakeStyleProviders.EditorScope);
        StyleOverride px5 = StyleOverride.Empty.WithPaddingX(20f);

        foreach ((IStyleProvider actual, IStyleProvider expected) in pairs)
        {
            StyleOverride[] locals = [StyleOverride.None, StyleOverride.None, px5, px5];
            StyleVariantId[] variants = [StyleVariantId.None, M16FakeStyleProviders.PrimaryVariant, StyleVariantId.None, M16FakeStyleProviders.PrimaryVariant];
            StyleScopeChain[] scopes = [noneScope, noneScope, noneScope, editorScope];

            for (int i = 0; i < 4; i++)
            {
                StyleOverride aRes = new ComponentStyleContext(actual, M16FakeStyleProviders.ButtonTarget, variants[i], false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in scopes[i])
                    .ResolveRoot(StyleOverride.None, in locals[i], StyleClassId.None, out StyleImpact aImp);
                StyleOverride eRes = new ComponentStyleContext(expected, M16FakeStyleProviders.ButtonTarget, variants[i], false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in scopes[i])
                    .ResolveRoot(StyleOverride.None, in locals[i], StyleClassId.None, out StyleImpact eImp);
                Assert.Equal(eRes, aRes);
                Assert.Equal(eImp, aImp);
            }

            StyleOverride aFill = new ComponentStyleContext(actual, M16FakeStyleProviders.AcmeMeterTarget, default, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in noneScope)
                .ResolvePart(M16FakeStyleProviders.MeterFillPart, StyleOverride.None, StyleOverride.None, out StyleImpact aFillImp);
            StyleOverride eFill = new ComponentStyleContext(expected, M16FakeStyleProviders.AcmeMeterTarget, default, false, StyleConditionBucket.Base, StyleBreakpointBucket.None, in noneScope)
                .ResolvePart(M16FakeStyleProviders.MeterFillPart, StyleOverride.None, StyleOverride.None, out StyleImpact eFillImp);
            Assert.Equal(eFill, aFill);
            Assert.Equal(eFillImp, aFillImp);
        }
    }
}
