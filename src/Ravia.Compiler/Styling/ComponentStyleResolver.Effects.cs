namespace Ravia.Compiler.Styling;

internal static partial class ComponentStyleResolver
{
    private static bool ValidateUtilityDelta(
        string filePath,
        ParsedApplyToken tok,
        StyleDelta ltrDelta,
        StyleDelta? rtlDelta,
        CustomThemeModel customTheme,
        List<StylesheetDiagnostic> diagnostics)
    {
        if (!ValidateSingleUtilityDelta(filePath, tok, ltrDelta, customTheme, diagnostics))
        {
            return false;
        }

        if (rtlDelta is not null && !ValidateSingleUtilityDelta(filePath, tok, rtlDelta, customTheme, diagnostics))
        {
            return false;
        }

        return true;
    }

    private static bool ValidateSingleUtilityDelta(
        string filePath,
        ParsedApplyToken tok,
        StyleDelta d,
        CustomThemeModel customTheme,
        List<StylesheetDiagnostic> diagnostics)
    {
        if (d.FontSize is { } fontSize && (float.IsNaN(fontSize) || float.IsInfinity(fontSize) || fontSize <= 0f))
        {
            diagnostics.Add(new StylesheetDiagnostic(
                "RAV091",
                filePath,
                tok.Span,
                tok.RawToken,
                $"utility '{tok.RawToken}' produces non-positive font-size '{fontSize}px' (expected > 0px)"));
            return false;
        }

        if (d.LineHeight is { } lineHeight && (float.IsNaN(lineHeight) || float.IsInfinity(lineHeight) || lineHeight <= 0f))
        {
            diagnostics.Add(new StylesheetDiagnostic(
                "RAV091",
                filePath,
                tok.Span,
                tok.RawToken,
                $"utility '{tok.RawToken}' produces non-positive line-height '{lineHeight}px' (expected > 0px; use 'line-height: normal' for auto)"));
            return false;
        }

        return ValidateUtilityColorChannel(filePath, tok, d.Background, customTheme, diagnostics) &&
               ValidateUtilityColorChannel(filePath, tok, d.BorderColor, customTheme, diagnostics) &&
               ValidateUtilityColorChannel(filePath, tok, d.TextColor, customTheme, diagnostics) &&
               ValidateUtilityColorChannel(filePath, tok, d.ShadowColor, customTheme, diagnostics) &&
               ValidateUtilityColorChannel(filePath, tok, d.RingColor, customTheme, diagnostics) &&
               ValidateUtilityColorChannel(filePath, tok, d.InnerShadowColor, customTheme, diagnostics) &&
               ValidateUtilityColorChannel(filePath, tok, d.ShimmerColor, customTheme, diagnostics) &&
               ValidateUtilityColorChannel(filePath, tok, d.RingGlowColor, customTheme, diagnostics);
    }

    private static bool ValidateUtilityColorChannel(
        string filePath,
        ParsedApplyToken tok,
        TailwindColor? color,
        CustomThemeModel customTheme,
        List<StylesheetDiagnostic> diagnostics)
    {
        if (!color.HasValue || !color.Value.CustomSlotIndex.HasValue)
        {
            return true;
        }

        ushort slot = color.Value.CustomSlotIndex.Value;
        for (int i = 0; i < customTheme.Colors.Length; i++)
        {
            CustomThemeColorEntry entry = customTheme.Colors[i];
            if (entry.SlotIndex == slot)
            {
                if (!entry.HasExplicitLight)
                {
                    diagnostics.Add(new StylesheetDiagnostic(
                        "RAV091",
                        filePath,
                        tok.Span,
                        tok.RawToken,
                        $"custom color '--color-{entry.TokenName}' used by '{tok.RawToken}' is defined only inside '@theme dark' and has no light-scheme fallback"));
                    return false;
                }

                return true;
            }
        }

        return true;
    }
}
