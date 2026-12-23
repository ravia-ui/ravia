namespace Ravia.Compiler.Styling;

/// <summary>Authorable <c>@theme</c> custom property families frozen for <c>M16</c>.</summary>
internal enum ThemeTokenKind : byte
{
    Color = 0,
    Spacing = 1,
    Radius = 2,
    FontSize = 3,
}

/// <summary>Property family grouping matching <c>doc/roadmap/design/m16/stylesheet-language.md</c>.</summary>
internal enum StylePropertyFamily : byte
{
    Dimensions = 0,
    Spacing = 1,
    Flex = 2,
    Text = 3,
    Paint = 4,
    Outline = 5,
    Effects = 6,
}

/// <summary>Authorable value grammar accepted for a single stylesheet property.</summary>
internal enum StylePropertyValueKind : byte
{
    DimensionPxPercentAuto = 0,
    NonNegativeSpacingShorthand = 1,
    SignedSpacingShorthand = 2,
    NonNegativeLengthPx = 3,
    SignedLengthPx = 4,
    PositiveLengthPx = 5,
    FlexDirectionEnum = 6,
    AlignItemsEnum = 7,
    JustifyContentEnum = 8,
    FontWeightEnum = 9,
    LineHeightValue = 10,
    ColorValue = 11,
    RadiusShorthand = 12,
    EffectUtilityGroup = 13,
}

/// <summary>Target categories eligible for a given stylesheet property.</summary>
[Flags]
internal enum StylePropertyLegalTargets : byte
{
    None = 0,
    Container = 1 << 0,
    TextCapable = 1 << 1,
    Leaf = 1 << 2,
    All = Container | TextCapable | Leaf,
}

/// <summary>Invalidation impact mirrored from <c>Ravia.StyleImpact</c> for compiler codegen.</summary>
[Flags]
internal enum StylePropertyImpactKind : uint
{
    None = 0u,
    PaletteOnly = 1u << 0,
    Paint = 1u << 1,
    Metrics = 1u << 2,
    Layout = 1u << 3,
}

/// <summary>Optional renderer capability required to render an effect without opaque fallback.</summary>
internal enum StylePropertyCapability : byte
{
    None = 0,
    BackdropGlass = 1,
    InnerShadow = 2,
    Shadow = 3,
}

/// <summary>Reset/clear semantics for explicit zero or <c>*-none</c> property overrides.</summary>
internal enum StylePropertyResetKind : byte
{
    ReplaceField = 0,
    ClearEdges = 1,
    ClearPerSideBorders = 2,
    ClearOuterShadow = 3,
    ClearInnerShadow = 4,
    ClearBackdropGlass = 5,
    ClearGradient = 6,
}

/// <summary>Single authoritative schema row shared by parser, completions, managed lowering, and Web CSS.</summary>
internal readonly struct StylePropertySchemaEntry
{
    public readonly string CanonicalName;
    public readonly string? Alias;
    public readonly StylePropertyFamily Family;
    public readonly StylePropertyValueKind ValueKind;
    public readonly StylePropertyLegalTargets LegalTargets;
    public readonly ulong StyleOverrideMaskBits;
    public readonly StylePropertyResetKind ResetKind;
    public readonly StylePropertyCapability Capability;
    public readonly StylePropertyImpactKind Impact;
    public readonly string WebCssProperty;

    public StylePropertySchemaEntry(
        string canonicalName,
        string? alias,
        StylePropertyFamily family,
        StylePropertyValueKind valueKind,
        StylePropertyLegalTargets legalTargets,
        ulong styleOverrideMaskBits,
        StylePropertyResetKind resetKind,
        StylePropertyCapability capability,
        StylePropertyImpactKind impact,
        string webCssProperty)
    {
        CanonicalName = canonicalName;
        Alias = alias;
        Family = family;
        ValueKind = valueKind;
        LegalTargets = legalTargets;
        StyleOverrideMaskBits = styleOverrideMaskBits;
        ResetKind = resetKind;
        Capability = capability;
        Impact = impact;
        WebCssProperty = webCssProperty;
    }
}

/// <summary>
/// Single authoritative M16 style property &amp; <c>@theme</c> token schema shared across
/// <c>Ravia.Compiler</c>, <c>Ravia.LanguageServer</c>, managed lowering, and <c>Ravia.Web</c>.
/// </summary>
internal static class StylePropertySchema
{
    // Exact bit positions matching Ravia.StyleOverrideMask (verified by PreWave9M16SchemaTests).
    private const ulong MaskDirection = 1UL << 0;
    private const ulong MaskJustifyContent = 1UL << 1;
    private const ulong MaskAlignItems = 1UL << 2;
    private const ulong MaskFontWeight = 1UL << 7;
    private const ulong MaskWidth = 1UL << 8;
    private const ulong MaskHeight = 1UL << 9;
    private const ulong MaskMinWidth = 1UL << 10;
    private const ulong MaskMinHeight = 1UL << 11;
    private const ulong MaskMaxWidth = 1UL << 12;
    private const ulong MaskMaxHeight = 1UL << 13;
    private const ulong MaskPaddingTop = 1UL << 14;
    private const ulong MaskPaddingRight = 1UL << 15;
    private const ulong MaskPaddingBottom = 1UL << 16;
    private const ulong MaskPaddingLeft = 1UL << 17;
    private const ulong MaskPaddingAll = MaskPaddingTop | MaskPaddingRight | MaskPaddingBottom | MaskPaddingLeft;
    private const ulong MaskMarginTop = 1UL << 18;
    private const ulong MaskMarginRight = 1UL << 19;
    private const ulong MaskMarginBottom = 1UL << 20;
    private const ulong MaskMarginLeft = 1UL << 21;
    private const ulong MaskMarginAll = MaskMarginTop | MaskMarginRight | MaskMarginBottom | MaskMarginLeft;
    private const ulong MaskGapRow = 1UL << 29;
    private const ulong MaskGapColumn = 1UL << 30;
    private const ulong MaskRadiusTopLeft = 1UL << 31;
    private const ulong MaskRadiusTopRight = 1UL << 32;
    private const ulong MaskRadiusBottomRight = 1UL << 33;
    private const ulong MaskRadiusBottomLeft = 1UL << 34;
    private const ulong MaskRadiusAll = MaskRadiusTopLeft | MaskRadiusTopRight | MaskRadiusBottomRight | MaskRadiusBottomLeft;
    private const ulong MaskBorderWidth = 1UL << 35;
    private const ulong MaskFontSize = 1UL << 36;
    private const ulong MaskLineHeight = 1UL << 37;
    private const ulong MaskBackground = 1UL << 38;
    private const ulong MaskBorderColor = 1UL << 39;
    private const ulong MaskTextColor = 1UL << 40;
    private const ulong MaskShadowAll = (1UL << 41) | (1UL << 42) | (1UL << 43) | (1UL << 44) | (1UL << 45);
    private const ulong MaskEffects = 1UL << 63;

    public static readonly StylePropertySchemaEntry[] Entries =
    {
        // 1. Dimensions
        new("width", null, StylePropertyFamily.Dimensions, StylePropertyValueKind.DimensionPxPercentAuto, StylePropertyLegalTargets.All, MaskWidth, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "width"),
        new("height", null, StylePropertyFamily.Dimensions, StylePropertyValueKind.DimensionPxPercentAuto, StylePropertyLegalTargets.All, MaskHeight, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "height"),
        new("min-width", null, StylePropertyFamily.Dimensions, StylePropertyValueKind.DimensionPxPercentAuto, StylePropertyLegalTargets.All, MaskMinWidth, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "min-width"),
        new("max-width", null, StylePropertyFamily.Dimensions, StylePropertyValueKind.DimensionPxPercentAuto, StylePropertyLegalTargets.All, MaskMaxWidth, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "max-width"),
        new("min-height", null, StylePropertyFamily.Dimensions, StylePropertyValueKind.DimensionPxPercentAuto, StylePropertyLegalTargets.All, MaskMinHeight, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "min-height"),
        new("max-height", null, StylePropertyFamily.Dimensions, StylePropertyValueKind.DimensionPxPercentAuto, StylePropertyLegalTargets.All, MaskMaxHeight, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "max-height"),

        // 2. Spacing
        new("padding", null, StylePropertyFamily.Spacing, StylePropertyValueKind.NonNegativeSpacingShorthand, StylePropertyLegalTargets.All, MaskPaddingAll, StylePropertyResetKind.ClearEdges, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "padding"),
        new("padding-top", null, StylePropertyFamily.Spacing, StylePropertyValueKind.NonNegativeLengthPx, StylePropertyLegalTargets.All, MaskPaddingTop, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "padding-top"),
        new("padding-right", null, StylePropertyFamily.Spacing, StylePropertyValueKind.NonNegativeLengthPx, StylePropertyLegalTargets.All, MaskPaddingRight, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "padding-right"),
        new("padding-bottom", null, StylePropertyFamily.Spacing, StylePropertyValueKind.NonNegativeLengthPx, StylePropertyLegalTargets.All, MaskPaddingBottom, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "padding-bottom"),
        new("padding-left", null, StylePropertyFamily.Spacing, StylePropertyValueKind.NonNegativeLengthPx, StylePropertyLegalTargets.All, MaskPaddingLeft, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "padding-left"),
        new("padding-inline", null, StylePropertyFamily.Spacing, StylePropertyValueKind.NonNegativeLengthPx, StylePropertyLegalTargets.All, MaskPaddingLeft | MaskPaddingRight, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "padding-inline"),
        new("padding-block", null, StylePropertyFamily.Spacing, StylePropertyValueKind.NonNegativeLengthPx, StylePropertyLegalTargets.All, MaskPaddingTop | MaskPaddingBottom, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "padding-block"),
        new("padding-inline-start", null, StylePropertyFamily.Spacing, StylePropertyValueKind.NonNegativeLengthPx, StylePropertyLegalTargets.All, MaskPaddingLeft, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "padding-inline-start"),
        new("padding-inline-end", null, StylePropertyFamily.Spacing, StylePropertyValueKind.NonNegativeLengthPx, StylePropertyLegalTargets.All, MaskPaddingRight, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "padding-inline-end"),
        new("margin", null, StylePropertyFamily.Spacing, StylePropertyValueKind.SignedSpacingShorthand, StylePropertyLegalTargets.All, MaskMarginAll, StylePropertyResetKind.ClearEdges, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "margin"),
        new("margin-top", null, StylePropertyFamily.Spacing, StylePropertyValueKind.SignedLengthPx, StylePropertyLegalTargets.All, MaskMarginTop, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "margin-top"),
        new("margin-right", null, StylePropertyFamily.Spacing, StylePropertyValueKind.SignedLengthPx, StylePropertyLegalTargets.All, MaskMarginRight, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "margin-right"),
        new("margin-bottom", null, StylePropertyFamily.Spacing, StylePropertyValueKind.SignedLengthPx, StylePropertyLegalTargets.All, MaskMarginBottom, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "margin-bottom"),
        new("margin-left", null, StylePropertyFamily.Spacing, StylePropertyValueKind.SignedLengthPx, StylePropertyLegalTargets.All, MaskMarginLeft, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "margin-left"),
        new("margin-inline", null, StylePropertyFamily.Spacing, StylePropertyValueKind.SignedLengthPx, StylePropertyLegalTargets.All, MaskMarginLeft | MaskMarginRight, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "margin-inline"),
        new("margin-block", null, StylePropertyFamily.Spacing, StylePropertyValueKind.SignedLengthPx, StylePropertyLegalTargets.All, MaskMarginTop | MaskMarginBottom, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "margin-block"),
        new("margin-inline-start", null, StylePropertyFamily.Spacing, StylePropertyValueKind.SignedLengthPx, StylePropertyLegalTargets.All, MaskMarginLeft, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "margin-inline-start"),
        new("margin-inline-end", null, StylePropertyFamily.Spacing, StylePropertyValueKind.SignedLengthPx, StylePropertyLegalTargets.All, MaskMarginRight, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "margin-inline-end"),
        new("gap", null, StylePropertyFamily.Spacing, StylePropertyValueKind.NonNegativeLengthPx, StylePropertyLegalTargets.Container, MaskGapRow | MaskGapColumn, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "gap"),
        new("row-gap", null, StylePropertyFamily.Spacing, StylePropertyValueKind.NonNegativeLengthPx, StylePropertyLegalTargets.Container, MaskGapRow, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "row-gap"),
        new("column-gap", null, StylePropertyFamily.Spacing, StylePropertyValueKind.NonNegativeLengthPx, StylePropertyLegalTargets.Container, MaskGapColumn, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "column-gap"),

        // 3. Flex
        new("flex-direction", null, StylePropertyFamily.Flex, StylePropertyValueKind.FlexDirectionEnum, StylePropertyLegalTargets.Container, MaskDirection, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "flex-direction"),
        new("align-items", null, StylePropertyFamily.Flex, StylePropertyValueKind.AlignItemsEnum, StylePropertyLegalTargets.Container, MaskAlignItems, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "align-items"),
        new("justify-content", null, StylePropertyFamily.Flex, StylePropertyValueKind.JustifyContentEnum, StylePropertyLegalTargets.Container, MaskJustifyContent, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout, "justify-content"),

        // 4. Text
        new("font-size", null, StylePropertyFamily.Text, StylePropertyValueKind.PositiveLengthPx, StylePropertyLegalTargets.Container | StylePropertyLegalTargets.TextCapable, MaskFontSize, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Metrics | StylePropertyImpactKind.Layout, "font-size"),
        new("font-weight", null, StylePropertyFamily.Text, StylePropertyValueKind.FontWeightEnum, StylePropertyLegalTargets.Container | StylePropertyLegalTargets.TextCapable, MaskFontWeight, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Metrics | StylePropertyImpactKind.Layout, "font-weight"),
        new("line-height", null, StylePropertyFamily.Text, StylePropertyValueKind.LineHeightValue, StylePropertyLegalTargets.Container | StylePropertyLegalTargets.TextCapable, MaskLineHeight, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Metrics | StylePropertyImpactKind.Layout, "line-height"),

        // 5. Paint
        new("background", "background-color", StylePropertyFamily.Paint, StylePropertyValueKind.ColorValue, StylePropertyLegalTargets.All, MaskBackground, StylePropertyResetKind.ClearGradient, StylePropertyCapability.None, StylePropertyImpactKind.Paint, "background-color"),
        new("text-color", "color", StylePropertyFamily.Paint, StylePropertyValueKind.ColorValue, StylePropertyLegalTargets.Container | StylePropertyLegalTargets.TextCapable, MaskTextColor, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Paint, "color"),
        new("border-color", null, StylePropertyFamily.Paint, StylePropertyValueKind.ColorValue, StylePropertyLegalTargets.All, MaskBorderColor, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Paint, "border-color"),

        // 6. Outline (per-side border widths live on NodeLayoutPatch, not StyleOverrideMask.BorderWidth)
        new("border-width", null, StylePropertyFamily.Outline, StylePropertyValueKind.NonNegativeLengthPx, StylePropertyLegalTargets.All, MaskBorderWidth, StylePropertyResetKind.ClearPerSideBorders, StylePropertyCapability.None, StylePropertyImpactKind.Layout | StylePropertyImpactKind.Paint, "border-width"),
        new("border-top-width", null, StylePropertyFamily.Outline, StylePropertyValueKind.NonNegativeLengthPx, StylePropertyLegalTargets.All, 0UL, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout | StylePropertyImpactKind.Paint, "border-top-width"),
        new("border-right-width", null, StylePropertyFamily.Outline, StylePropertyValueKind.NonNegativeLengthPx, StylePropertyLegalTargets.All, 0UL, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout | StylePropertyImpactKind.Paint, "border-right-width"),
        new("border-bottom-width", null, StylePropertyFamily.Outline, StylePropertyValueKind.NonNegativeLengthPx, StylePropertyLegalTargets.All, 0UL, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout | StylePropertyImpactKind.Paint, "border-bottom-width"),
        new("border-left-width", null, StylePropertyFamily.Outline, StylePropertyValueKind.NonNegativeLengthPx, StylePropertyLegalTargets.All, 0UL, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Layout | StylePropertyImpactKind.Paint, "border-left-width"),
        new("border-radius", null, StylePropertyFamily.Outline, StylePropertyValueKind.RadiusShorthand, StylePropertyLegalTargets.All, MaskRadiusAll, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Paint, "border-radius"),
        new("border-top-left-radius", null, StylePropertyFamily.Outline, StylePropertyValueKind.NonNegativeLengthPx, StylePropertyLegalTargets.All, MaskRadiusTopLeft, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Paint, "border-top-left-radius"),
        new("border-top-right-radius", null, StylePropertyFamily.Outline, StylePropertyValueKind.NonNegativeLengthPx, StylePropertyLegalTargets.All, MaskRadiusTopRight, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Paint, "border-top-right-radius"),
        new("border-bottom-right-radius", null, StylePropertyFamily.Outline, StylePropertyValueKind.NonNegativeLengthPx, StylePropertyLegalTargets.All, MaskRadiusBottomRight, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Paint, "border-bottom-right-radius"),
        new("border-bottom-left-radius", null, StylePropertyFamily.Outline, StylePropertyValueKind.NonNegativeLengthPx, StylePropertyLegalTargets.All, MaskRadiusBottomLeft, StylePropertyResetKind.ReplaceField, StylePropertyCapability.None, StylePropertyImpactKind.Paint, "border-bottom-left-radius"),

        // 7. Effects (authored through validated @apply utility groups)
        new("@apply:backdrop-glass", null, StylePropertyFamily.Effects, StylePropertyValueKind.EffectUtilityGroup, StylePropertyLegalTargets.All, 0UL, StylePropertyResetKind.ClearBackdropGlass, StylePropertyCapability.BackdropGlass, StylePropertyImpactKind.Paint, "backdrop-filter"),
        new("@apply:shadow-inner", null, StylePropertyFamily.Effects, StylePropertyValueKind.EffectUtilityGroup, StylePropertyLegalTargets.All, 0UL, StylePropertyResetKind.ClearInnerShadow, StylePropertyCapability.InnerShadow, StylePropertyImpactKind.Paint, "box-shadow"),
        new("@apply:shadow", null, StylePropertyFamily.Effects, StylePropertyValueKind.EffectUtilityGroup, StylePropertyLegalTargets.All, MaskShadowAll | MaskEffects, StylePropertyResetKind.ClearOuterShadow, StylePropertyCapability.Shadow, StylePropertyImpactKind.Paint, "box-shadow"),
    };

    private static readonly Dictionary<string, int> NameIndex = BuildIndex();

    private static Dictionary<string, int> BuildIndex()
    {
        var map = new Dictionary<string, int>(Entries.Length + 4, StringComparer.Ordinal);
        for (int i = 0; i < Entries.Length; i++)
        {
            map[Entries[i].CanonicalName] = i;
            if (Entries[i].Alias is { } alias)
            {
                map[alias] = i;
            }
        }

        return map;
    }

    public static bool TryGetProperty(string name, out StylePropertySchemaEntry entry)
    {
        if (!string.IsNullOrEmpty(name) && NameIndex.TryGetValue(name, out int idx))
        {
            entry = Entries[idx];
            return true;
        }

        entry = default;
        return false;
    }

    public static bool TryClassifyThemeToken(
        string cssPropertyName,
        out ThemeTokenKind kind,
        out string tokenName)
    {
        if (cssPropertyName.StartsWith("--color-", StringComparison.Ordinal))
        {
            kind = ThemeTokenKind.Color;
            tokenName = cssPropertyName.Substring("--color-".Length);
            return tokenName.Length > 0;
        }

        if (cssPropertyName.StartsWith("--spacing-", StringComparison.Ordinal))
        {
            kind = ThemeTokenKind.Spacing;
            tokenName = cssPropertyName.Substring("--spacing-".Length);
            return tokenName.Length > 0;
        }

        if (cssPropertyName.StartsWith("--radius-", StringComparison.Ordinal))
        {
            kind = ThemeTokenKind.Radius;
            tokenName = cssPropertyName.Substring("--radius-".Length);
            return tokenName.Length > 0;
        }

        if (cssPropertyName.StartsWith("--font-size-", StringComparison.Ordinal))
        {
            kind = ThemeTokenKind.FontSize;
            tokenName = cssPropertyName.Substring("--font-size-".Length);
            return tokenName.Length > 0;
        }

        kind = default;
        tokenName = string.Empty;
        return false;
    }

    public static string GetThemeTokenPrefix(ThemeTokenKind kind) => kind switch
    {
        ThemeTokenKind.Color => "--color-",
        ThemeTokenKind.Spacing => "--spacing-",
        ThemeTokenKind.Radius => "--radius-",
        ThemeTokenKind.FontSize => "--font-size-",
        _ => "--",
    };
}
