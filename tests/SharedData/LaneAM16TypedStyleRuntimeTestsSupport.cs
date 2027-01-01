namespace Ravia.Tests;

/// <summary>
/// Style identifiers and the immutable Glass provider of the <c>LaneAM16TypedStyleRuntimeTests</c> cases, used by more than one suite.
/// Each identifier is built with the expression that <c>M16FakeStyleProviders</c> and the <c>Acme</c> controls use, so the values are equal.
/// </summary>
internal static class LaneAM16TypedStyleRuntimeTestsSupport
{
    internal static readonly StyleTargetId ButtonTarget = StyleTargetId.ForPrimitive("Button");
    internal static readonly StyleTargetId TextTarget = StyleTargetId.ForPrimitive("Text");
    internal static readonly StyleTargetId BoxTarget = StyleTargetId.ForPrimitive("Box");
    internal static readonly StyleTargetId SliderTarget = StyleTargetId.ForQualified("Ravia.Controls/Slider");
    internal static readonly StyleTargetId PanelTarget = StyleTargetId.ForQualified("Acme/Panel");
    internal static readonly StyleTargetId ToolbarTarget = StyleTargetId.ForQualified("Acme/Toolbar");
    internal static readonly StyleTargetId AcmeButtonTarget = StyleTargetId.ForQualified("Acme/Button");
    internal static readonly StyleTargetId AcmeMeterTarget = StyleTargetId.ForQualified("Acme/Meter");
    internal static readonly StylePartId SliderThumbPart = StylePartId.FromName("thumb");
    internal static readonly StylePartId MeterFillPart = StylePartId.FromName("fill");
    internal static readonly StyleScopeId EditorScope = StyleScopeId.FromName("editor");
    internal static readonly StyleVariantId PrimaryVariant = StyleVariantId.FromName("primary");
    internal static readonly StyleClassId SurfaceClass = StyleClassId.FromName("surface");
    internal static readonly DesignSystemId GlassId = DesignSystemId.FromName("Glass");

    internal static ImmutableStyleProvider CreateGlassProvider(bool includeDebug = false)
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
            new(new StyleRuleLookupKey(ButtonTarget), in buttonBase),
            new(new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Hover), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.AccentHover))),
            new(new StyleRuleLookupKey(ButtonTarget, Variant: PrimaryVariant), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
            new(new StyleRuleLookupKey(ButtonTarget, Scope: EditorScope), StyleOverride.Empty.WithPadding(4f, 8f)),
            new(new StyleRuleLookupKey(TextTarget), StyleOverride.Empty.WithFontSize(14f)),
            new(new StyleRuleLookupKey(PanelTarget), StyleOverride.Merge(in glassSurface, StyleOverride.Empty.WithPadding(Edges.All(16f)))),
            new(new StyleRuleLookupKey(ToolbarTarget), StyleOverride.Merge(in glassSurface, StyleOverride.Empty.WithGap(8f))),
            new(new StyleRuleLookupKey(SliderTarget, Part: SliderThumbPart), StyleOverride.Empty.WithBorderRadius(Corners.All(9999f)).WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
            new(new StyleRuleLookupKey(AcmeButtonTarget), StyleOverride.Merge(in glassSurface, StyleOverride.Empty.WithPadding(8f, 16f))),
            new(new StyleRuleLookupKey(AcmeMeterTarget), StyleOverride.Empty.WithWidth(Dimension.Px(120f))),
            new(new StyleRuleLookupKey(AcmeMeterTarget, Part: MeterFillPart), StyleOverride.Empty.WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))),
        ];

        StylePublicClassEntry[] classes =
        [
            new(SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, in glassSurface),
        ];

        StyleRuleDebugEntry[] debug = includeDebug
            ? [
                new(new StyleRuleLookupKey(ButtonTarget), new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 8, 1, "Button")),
                new(new StyleRuleLookupKey(ButtonTarget, State: StyleConditionBucket.Hover), new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Hover, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 12, 5, "Button { @apply hover:bg-brand/80; }")),
                new(new StyleRuleLookupKey(ButtonTarget, Scope: EditorScope), new StyleRuleDebugInfo(StyleOrigin.Scope, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 19, 1, "@scope editor { Button }")),
                new(new StyleRuleLookupKey(AcmeMeterTarget, Part: MeterFillPart), new StyleRuleDebugInfo(StyleOrigin.GlobalBase, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 25, 1, "Acme/Meter::part(fill)")),
            ]
            : [];

        StylePublicClassDebugEntry[] classDebug = includeDebug
            ? [
                new(SurfaceClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, new StyleRuleDebugInfo(StyleOrigin.PublicClass, StyleConditionBucket.Base, StyleBreakpointBucket.None, "Styles/Glass.ravia.css", 3, 1, ".surface")),
            ]
            : [];

        return ImmutableStyleProvider.Create(
            id: GlassId,
            name: "Glass",
            version: 1u,
            rules: rules,
            publicClasses: classes,
            debugEntries: debug,
            publicClassDebugEntries: classDebug);
    }
}
