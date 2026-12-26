using Acme.Controls;
using Ravia.Controls;

namespace Ravia.Samples.M16.LaneC;

/// <summary>
/// Lane C <c>C9b</c>/<c>C9c</c> <see cref="ImmutableStyleProvider"/> design systems (<c>Default</c>, <c>Glass</c>,
/// <c>Compact</c>) targeting adopted <c>Ravia.Controls/*</c> roots, all 12 published composite <c>@part</c>s,
/// custom <c>LaneC/Knob</c>, packaged <c>Acme/Meter</c>, public <c>.surface</c> classes (including interactive
/// <c>hover:</c> states), <c>@scope editor</c>, <c>.primary</c> variants, and <c>md:</c> responsive rules (<c>0 B</c> GC).
/// </summary>
public static partial class LaneCControlStyleProviders
{
    /// <summary>Default design system identifier matching <see cref="M16FakeStyleProviders.DefaultId"/>.</summary>
    public static readonly DesignSystemId DefaultId = M16FakeStyleProviders.DefaultId;

    /// <summary>Glass design system identifier matching <see cref="M16FakeStyleProviders.GlassId"/>.</summary>
    public static readonly DesignSystemId GlassId = M16FakeStyleProviders.GlassId;

    /// <summary>Compact design system identifier matching <see cref="M16FakeStyleProviders.CompactId"/>.</summary>
    public static readonly DesignSystemId CompactId = M16FakeStyleProviders.CompactId;

    private static readonly StyleOverride s_glassChrome = StyleOverride.Empty
        .WithBackdropBlur(12f)
        .WithBackdropSaturation(1.35f)
        .WithBackdropFallbackColor(ColorToken.FromTheme(ThemeColorId.Surface), forceSolid: false)
        .WithLiquidGlass(bevelWidthPx: 18f, refractionStrength: 0.55f, dispersion: 0.28f, fresnelIntensity: 0.78f)
        .WithInnerShadow(new InnerShadow(0f, 1f, 6f, 0f, ColorToken.FromHexRgba(0xFFFFFF48u)))
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderStrong))
        .WithBorderRadius(Corners.All(12f));

    private static readonly StyleOverride s_glassSurfaceHover = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceHover));

    private static readonly StyleOverride s_defaultSurface = StyleOverride.Empty
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
        .WithBorderRadius(Corners.All(8f));

    private static readonly StyleOverride s_compactSurface = StyleOverride.Empty
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
        .WithBorderRadius(Corners.All(4f));

    private static readonly StyleOverride s_primaryTint = StyleOverride.Empty
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.Accent))
        .WithBorderWidth(1.5f);

    private static readonly StyleOverride s_editorPad = M16FakeStyleProviders.PaddingSymmetric(4f, 10f);
    private static readonly StyleOverride s_mdMinWidth = StyleOverride.Empty.WithMinWidth(Dimension.Px(140f));

    /// <summary>Default design system targeting adopted <c>Ravia.Controls</c>.</summary>
    public static ImmutableStyleProvider Default { get; } = BuildDefault();

    /// <summary>Glass design system applying <c>LiquidGlass</c> + <c>InnerShadow</c> to adopted <c>Ravia.Controls</c>.</summary>
    public static ImmutableStyleProvider Glass { get; } = BuildGlass();

    /// <summary>Compact design system applying tighter radii, padding, and typography to adopted <c>Ravia.Controls</c>.</summary>
    public static ImmutableStyleProvider Compact { get; } = BuildCompact();

    /// <summary>All three Lane C <c>C9b</c> control design systems in shell order (<c>Default</c>, <c>Glass</c>, <c>Compact</c>).</summary>
    public static IStyleProvider[] All { get; } = [Default, Glass, Compact];

    private static StyleRuleEntry Rule(
        StyleTargetId target,
        in StyleOverride patch,
        StyleScopeId scope = default,
        StyleVariantId variant = default,
        StyleConditionBucket state = StyleConditionBucket.Base,
        StyleBreakpointBucket breakpoint = StyleBreakpointBucket.None) =>
        new(new StyleRuleLookupKey(target, StylePartId.None, scope, variant, state, breakpoint), in patch);

    private static ImmutableStyleProvider BuildDefault()
    {
        StyleOverride chipBase = StyleOverride.Empty.WithBorderRadius(Corners.All(999f));
        StyleOverride cardBase = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
            .WithBorderRadius(Corners.All(8f));
        StyleOverride sliderBase = StyleOverride.Empty.WithPadding(new Edges(2f, 4f, 2f, 4f));
        StyleOverride gridBase = StyleOverride.Empty.WithBorderRadius(Corners.All(6f));
        StyleOverride buttonBase = StyleOverride.Merge(
            M16FakeStyleProviders.PaddingSymmetric(8f, 16f),
            StyleOverride.Empty.WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary)));
        StyleOverride textBase = StyleOverride.Empty.WithFontSize(14f);

        StyleRuleEntry[] rules =
        [
            Rule(RaviaControlStyleTargets.Button, in buttonBase),
            Rule(RaviaControlStyleTargets.Button, in s_editorPad, scope: M16FakeStyleProviders.EditorScope),
            Rule(RaviaControlStyleTargets.Button, in s_primaryTint, variant: M16FakeStyleProviders.PrimaryVariant),
            Rule(RaviaControlStyleTargets.Text, in textBase),
            Rule(RaviaControlStyleTargets.Slider, in sliderBase),
            Rule(RaviaControlStyleTargets.Slider, in s_mdMinWidth, breakpoint: StyleBreakpointBucket.Md),
            Rule(RaviaControlStyleTargets.NumericField, in cardBase),
            Rule(RaviaControlStyleTargets.NumericField, in s_primaryTint, variant: M16FakeStyleProviders.PrimaryVariant),
            Rule(RaviaControlStyleTargets.Chip, in chipBase),
            Rule(RaviaControlStyleTargets.Chip, in s_primaryTint, variant: M16FakeStyleProviders.PrimaryVariant),
            Rule(RaviaControlStyleTargets.Chip, in s_editorPad, scope: M16FakeStyleProviders.EditorScope),
            Rule(RaviaControlStyleTargets.FilterChip, in chipBase),
            Rule(RaviaControlStyleTargets.Checkbox, StyleOverride.Empty.WithBorderRadius(Corners.All(8f))),
            Rule(RaviaControlStyleTargets.Switch, StyleOverride.Empty.WithBorderRadius(Corners.All(8f))),
            Rule(RaviaControlStyleTargets.DataGrid, in gridBase),
            Rule(RaviaControlStyleTargets.TreeView, in cardBase),
            Rule(RaviaControlStyleTargets.ProgressBar, StyleOverride.Empty.WithBorderRadius(Corners.All(4f))),
            Rule(RaviaControlStyleTargets.SearchBar, in cardBase),
            Rule(RaviaControlStyleTargets.SegmentedControl, StyleOverride.Empty.WithBorderRadius(Corners.All(10f))),
            Rule(RaviaControlStyleTargets.TabBar, StyleOverride.Empty.WithBorderRadius(Corners.All(10f))),
            Rule(RaviaControlStyleTargets.Select, StyleOverride.Empty.WithBorderRadius(Corners.All(8f))),
        ];

        StylePublicClassEntry[] classes =
        [
            new(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in s_defaultSurface),
            new(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Hover, StyleBreakpointBucket.None, in s_glassSurfaceHover),
        ];

        return ImmutableStyleProvider.Create(DefaultId, "Default", version: 1u, rules: ConcatRules(rules, BuildDefaultPartRules()), publicClasses: classes);
    }

    private static ImmutableStyleProvider BuildGlass()
    {
        ColorToken glassSurfaceTint = ColorToken.FromThemeOpacity(ThemeColorId.Surface, 26);
        StyleOverride glassCard = StyleOverride.Merge(
            in s_glassChrome,
            StyleOverride.Empty.WithBackground(glassSurfaceTint));
        StyleOverride glassChip = StyleOverride.Merge(
            in s_glassChrome,
            StyleOverride.Empty.WithBorderRadius(Corners.All(999f)));
        StyleOverride glassSlider = StyleOverride.Merge(
            in s_glassChrome,
            StyleOverride.Empty.WithPadding(new Edges(2f, 6f, 2f, 6f)));
        StyleOverride glassButton = StyleOverride.Merge(
            in s_glassChrome,
            StyleOverride.Merge(
                M16FakeStyleProviders.PaddingSymmetric(8f, 16f),
                StyleOverride.Empty
                    .WithBackground(glassSurfaceTint)
                    .WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary))));
        StyleOverride textBase = StyleOverride.Empty.WithFontSize(14f);

        StyleRuleEntry[] rules =
        [
            Rule(RaviaControlStyleTargets.Button, in glassButton),
            Rule(RaviaControlStyleTargets.Button, in s_glassSurfaceHover, state: StyleConditionBucket.Hover),
            Rule(RaviaControlStyleTargets.Button, in s_editorPad, scope: M16FakeStyleProviders.EditorScope),
            Rule(RaviaControlStyleTargets.Button, in s_primaryTint, variant: M16FakeStyleProviders.PrimaryVariant),
            Rule(RaviaControlStyleTargets.Text, in textBase),
            Rule(RaviaControlStyleTargets.Slider, in glassSlider),
            Rule(RaviaControlStyleTargets.Slider, in s_mdMinWidth, breakpoint: StyleBreakpointBucket.Md),
            Rule(RaviaControlStyleTargets.NumericField, in glassCard),
            Rule(RaviaControlStyleTargets.NumericField, in s_primaryTint, variant: M16FakeStyleProviders.PrimaryVariant),
            Rule(RaviaControlStyleTargets.Chip, in glassChip),
            Rule(RaviaControlStyleTargets.Chip, in s_glassSurfaceHover, state: StyleConditionBucket.Hover),
            Rule(RaviaControlStyleTargets.Chip, in s_primaryTint, variant: M16FakeStyleProviders.PrimaryVariant),
            Rule(RaviaControlStyleTargets.FilterChip, in glassChip),
            Rule(RaviaControlStyleTargets.Checkbox, in glassCard),
            Rule(RaviaControlStyleTargets.Switch, in glassCard),
            Rule(RaviaControlStyleTargets.DataGrid, in glassCard),
            Rule(RaviaControlStyleTargets.TreeView, in glassCard),
            Rule(RaviaControlStyleTargets.ProgressBar, in glassCard),
            Rule(RaviaControlStyleTargets.SearchBar, in glassCard),
            Rule(RaviaControlStyleTargets.SegmentedControl, in glassCard),
            Rule(RaviaControlStyleTargets.TabBar, in glassCard),
            Rule(RaviaControlStyleTargets.Select, in glassCard),
        ];

        StylePublicClassEntry[] classes =
        [
            new(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in glassCard),
            new(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Hover, StyleBreakpointBucket.None, in s_glassSurfaceHover),
        ];

        return ImmutableStyleProvider.Create(GlassId, "Glass", version: 1u, rules: ConcatRules(rules, BuildGlassPartRules()), publicClasses: classes);
    }

    private static ImmutableStyleProvider BuildCompact()
    {
        StyleOverride compactCard = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
            .WithBorderRadius(Corners.All(4f))
            .WithFontSize(13f);
        StyleOverride compactChip = StyleOverride.Merge(
            M16FakeStyleProviders.PaddingX(8f),
            StyleOverride.Empty
                .WithBorderRadius(Corners.All(6f))
                .WithFontSize(12f));
        StyleOverride compactSlider = StyleOverride.Empty.WithPadding(Edges.Zero).WithFontSize(12f);
        StyleOverride compactButton = StyleOverride.Merge(
            M16FakeStyleProviders.PaddingSymmetric(4f, 8f),
            StyleOverride.Empty
                .WithBorderRadius(Corners.All(4f))
                .WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary)));
        StyleOverride textBase = StyleOverride.Empty.WithFontSize(13f);

        StyleRuleEntry[] rules =
        [
            Rule(RaviaControlStyleTargets.Button, in compactButton),
            Rule(RaviaControlStyleTargets.Button, in s_editorPad, scope: M16FakeStyleProviders.EditorScope),
            Rule(RaviaControlStyleTargets.Button, in s_primaryTint, variant: M16FakeStyleProviders.PrimaryVariant),
            Rule(RaviaControlStyleTargets.Text, in textBase),
            Rule(RaviaControlStyleTargets.Slider, in compactSlider),
            Rule(RaviaControlStyleTargets.Slider, in s_mdMinWidth, breakpoint: StyleBreakpointBucket.Md),
            Rule(RaviaControlStyleTargets.NumericField, in compactCard),
            Rule(RaviaControlStyleTargets.NumericField, in s_primaryTint, variant: M16FakeStyleProviders.PrimaryVariant),
            Rule(RaviaControlStyleTargets.Chip, in compactChip),
            Rule(RaviaControlStyleTargets.Chip, in s_primaryTint, variant: M16FakeStyleProviders.PrimaryVariant),
            Rule(RaviaControlStyleTargets.FilterChip, in compactChip),
            Rule(RaviaControlStyleTargets.Checkbox, in compactCard),
            Rule(RaviaControlStyleTargets.Switch, in compactCard),
            Rule(RaviaControlStyleTargets.DataGrid, in compactCard),
            Rule(RaviaControlStyleTargets.TreeView, in compactCard),
            Rule(RaviaControlStyleTargets.ProgressBar, StyleOverride.Empty.WithBorderRadius(Corners.All(2f))),
            Rule(RaviaControlStyleTargets.SearchBar, in compactCard),
            Rule(RaviaControlStyleTargets.SegmentedControl, in compactCard),
            Rule(RaviaControlStyleTargets.TabBar, in compactCard),
            Rule(RaviaControlStyleTargets.Select, in compactCard),
        ];

        StylePublicClassEntry[] classes =
        [
            new(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in s_compactSurface),
            new(M16FakeStyleProviders.SurfaceClass, StyleConditionBucket.Hover, StyleBreakpointBucket.None, in s_glassSurfaceHover),
        ];

        return ImmutableStyleProvider.Create(CompactId, "Compact", version: 1u, rules: ConcatRules(rules, BuildCompactPartRules()), publicClasses: classes);
    }
}
