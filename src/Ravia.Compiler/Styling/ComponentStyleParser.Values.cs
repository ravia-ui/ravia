using System.Globalization;

namespace Ravia.Compiler.Styling;

internal static partial class ComponentStyleParser
{
    private const NumberStyles StrictCssNumberStyle =
        NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;

    private static bool TryParsePropertyValue(
        StylePropertySchemaEntry entry,
        string rawValue,
        out ParsedStyleValue value,
        out string diagId,
        out string errorMessage)
    {
        value = default;
        diagId = "RAV091";
        errorMessage = string.Empty;

        string trimmed = rawValue.Trim();
        if (trimmed.Length == 0)
        {
            errorMessage = $"missing value for property '{entry.CanonicalName}'";
            return false;
        }

        switch (entry.ValueKind)
        {
            case StylePropertyValueKind.DimensionPxPercentAuto:
                return TryParseDimensionValue(entry, trimmed, out value, out diagId, out errorMessage);

            case StylePropertyValueKind.NonNegativeSpacingShorthand:
                return TryParseSpacingShorthand(entry, trimmed, allowNegative: false, out value, out diagId, out errorMessage);

            case StylePropertyValueKind.SignedSpacingShorthand:
                return TryParseSpacingShorthand(entry, trimmed, allowNegative: true, out value, out diagId, out errorMessage);

            case StylePropertyValueKind.NonNegativeLengthPx:
                return TryParseSingleLengthPx(entry, trimmed, allowNegative: false, requirePositive: false, out value, out diagId, out errorMessage);

            case StylePropertyValueKind.SignedLengthPx:
                return TryParseSingleLengthPx(entry, trimmed, allowNegative: true, requirePositive: false, out value, out diagId, out errorMessage);

            case StylePropertyValueKind.PositiveLengthPx:
                return TryParseSingleLengthPx(entry, trimmed, allowNegative: false, requirePositive: true, out value, out diagId, out errorMessage);

            case StylePropertyValueKind.FlexDirectionEnum:
                return TryParseFlexDirection(trimmed, out value, out errorMessage);

            case StylePropertyValueKind.AlignItemsEnum:
                return TryParseAlignItems(trimmed, out value, out errorMessage);

            case StylePropertyValueKind.JustifyContentEnum:
                return TryParseJustifyContent(trimmed, out value, out errorMessage);

            case StylePropertyValueKind.FontWeightEnum:
                return TryParseFontWeight(trimmed, out value, out errorMessage);

            case StylePropertyValueKind.LineHeightValue:
                return TryParseLineHeight(entry, trimmed, out value, out diagId, out errorMessage);

            case StylePropertyValueKind.ColorValue:
                return TryParseColorValue(entry, trimmed, out value, out diagId, out errorMessage);

            case StylePropertyValueKind.RadiusShorthand:
                return TryParseRadiusShorthand(entry, trimmed, out value, out diagId, out errorMessage);

            default:
                errorMessage = $"unsupported value grammar for '{entry.CanonicalName}'";
                return false;
        }
    }

    private static ThemeTokenKind GetExpectedTokenKind(StylePropertySchemaEntry entry)
    {
        if (entry.Family == StylePropertyFamily.Paint)
        {
            return ThemeTokenKind.Color;
        }

        if (entry.Family == StylePropertyFamily.Text)
        {
            return ThemeTokenKind.FontSize;
        }

        if (entry.Family == StylePropertyFamily.Outline &&
            (string.Equals(entry.CanonicalName, "border-radius", StringComparison.Ordinal) ||
             entry.CanonicalName.EndsWith("-radius", StringComparison.Ordinal)))
        {
            return ThemeTokenKind.Radius;
        }

        return ThemeTokenKind.Spacing;
    }

    private static bool TryParseDimensionValue(
        StylePropertySchemaEntry entry,
        string raw,
        out ParsedStyleValue value,
        out string diagId,
        out string errorMessage)
    {
        value = default;
        diagId = "RAV091";
        errorMessage = string.Empty;

        if (!TrySplitValueTokens(raw, out List<string> tokens, out errorMessage) || tokens.Count != 1)
        {
            if (errorMessage.Length == 0)
            {
                errorMessage = $"expected a single dimension value (px, %, auto, or var(--spacing-*)) for '{entry.CanonicalName}', got '{raw}'";
            }

            return false;
        }

        string tok = tokens[0];
        if (string.Equals(tok, "auto", StringComparison.Ordinal))
        {
            value = ParsedStyleValue.FromScalar(ParsedScalarValue.Auto);
            return true;
        }

        if (TryHandleVarToken(tok, entry, out ParsedScalarValue varScalar, out bool isVar, out diagId, out errorMessage))
        {
            value = ParsedStyleValue.FromScalar(varScalar);
            return true;
        }

        if (isVar)
        {
            return false;
        }

        if (tok.EndsWith("%", StringComparison.Ordinal))
        {
            string numStr = tok.Substring(0, tok.Length - 1);
            if (!TryParseStrictFiniteFloat(numStr, out float pct) || pct < 0f)
            {
                errorMessage = $"invalid percentage '{tok}' for '{entry.CanonicalName}' (expected finite non-negative '<number>%')";
                return false;
            }

            value = ParsedStyleValue.FromScalar(ParsedScalarValue.Pct(pct));
            return true;
        }

        if (TryParseStrictLogicalPx(tok, out float px) && px >= 0f)
        {
            value = ParsedStyleValue.FromScalar(ParsedScalarValue.Px(px));
            return true;
        }

        errorMessage = $"invalid dimension '{tok}' for '{entry.CanonicalName}' (expected non-negative '<number>px', '0', '<number>%', 'auto', or 'var(--spacing-*)')";
        return false;
    }

    private static bool TryParseSingleLengthPx(
        StylePropertySchemaEntry entry,
        string raw,
        bool allowNegative,
        bool requirePositive,
        out ParsedStyleValue value,
        out string diagId,
        out string errorMessage)
    {
        value = default;
        diagId = "RAV091";
        errorMessage = string.Empty;

        if (!TrySplitValueTokens(raw, out List<string> tokens, out errorMessage) || tokens.Count != 1)
        {
            if (errorMessage.Length == 0)
            {
                errorMessage = $"expected a single logical px length for '{entry.CanonicalName}', got '{raw}'";
            }

            return false;
        }

        if (!TryParseLengthScalar(tokens[0], entry, allowNegative, requirePositive, out ParsedScalarValue scalar, out diagId, out errorMessage))
        {
            return false;
        }

        value = ParsedStyleValue.FromScalar(scalar);
        return true;
    }

    private static bool TryParseSpacingShorthand(
        StylePropertySchemaEntry entry,
        string raw,
        bool allowNegative,
        out ParsedStyleValue value,
        out string diagId,
        out string errorMessage)
    {
        value = default;
        diagId = "RAV091";
        errorMessage = string.Empty;

        if (!TrySplitValueTokens(raw, out List<string> tokens, out errorMessage))
        {
            return false;
        }

        if (tokens.Count < 1 || tokens.Count > 4)
        {
            errorMessage = $"'{entry.CanonicalName}' accepts 1 to 4 logical px values (got {tokens.Count})";
            return false;
        }

        var parsed = new ParsedScalarValue[tokens.Count];
        for (int i = 0; i < tokens.Count; i++)
        {
            if (!TryParseLengthScalar(tokens[i], entry, allowNegative, requirePositive: false, out parsed[i], out diagId, out errorMessage))
            {
                return false;
            }
        }

        ParsedScalarValue top;
        ParsedScalarValue right;
        ParsedScalarValue bottom;
        ParsedScalarValue left;
        switch (parsed.Length)
        {
            case 1:
                top = right = bottom = left = parsed[0];
                break;
            case 2:
                top = bottom = parsed[0];
                right = left = parsed[1];
                break;
            case 3:
                top = parsed[0];
                right = left = parsed[1];
                bottom = parsed[2];
                break;
            default:
                top = parsed[0];
                right = parsed[1];
                bottom = parsed[2];
                left = parsed[3];
                break;
        }

        value = ParsedStyleValue.FromFourEdges(top, right, bottom, left);
        return true;
    }

    private static bool TryParseRadiusShorthand(
        StylePropertySchemaEntry entry,
        string raw,
        out ParsedStyleValue value,
        out string diagId,
        out string errorMessage)
    {
        value = default;
        diagId = "RAV091";
        errorMessage = string.Empty;

        if (raw.IndexOf('/') >= 0)
        {
            errorMessage = "elliptical 'border-radius' ('/') is not supported; use 1 to 4 non-negative logical px values";
            return false;
        }

        if (!TrySplitValueTokens(raw, out List<string> tokens, out errorMessage))
        {
            return false;
        }

        if (tokens.Count < 1 || tokens.Count > 4)
        {
            errorMessage = $"'border-radius' accepts 1 to 4 non-negative logical px values (got {tokens.Count})";
            return false;
        }

        var parsed = new ParsedScalarValue[tokens.Count];
        for (int i = 0; i < tokens.Count; i++)
        {
            if (!TryParseLengthScalar(tokens[i], entry, allowNegative: false, requirePositive: false, out parsed[i], out diagId, out errorMessage))
            {
                return false;
            }
        }

        ParsedScalarValue tl;
        ParsedScalarValue tr;
        ParsedScalarValue br;
        ParsedScalarValue bl;
        switch (parsed.Length)
        {
            case 1:
                tl = tr = br = bl = parsed[0];
                break;
            case 2:
                tl = br = parsed[0];
                tr = bl = parsed[1];
                break;
            case 3:
                tl = parsed[0];
                tr = bl = parsed[1];
                br = parsed[2];
                break;
            default:
                tl = parsed[0];
                tr = parsed[1];
                br = parsed[2];
                bl = parsed[3];
                break;
        }

        value = ParsedStyleValue.FromFourCorners(tl, tr, br, bl);
        return true;
    }

    private static bool TryParseLineHeight(
        StylePropertySchemaEntry entry,
        string raw,
        out ParsedStyleValue value,
        out string diagId,
        out string errorMessage)
    {
        value = default;
        diagId = "RAV091";
        errorMessage = string.Empty;

        if (!TrySplitValueTokens(raw, out List<string> tokens, out errorMessage) || tokens.Count != 1)
        {
            if (errorMessage.Length == 0)
            {
                errorMessage = $"expected positive '<number>px', 'normal', or 'var(--font-size-*)' for 'line-height', got '{raw}'";
            }

            return false;
        }

        string tok = tokens[0];
        if (string.Equals(tok, "normal", StringComparison.Ordinal))
        {
            value = ParsedStyleValue.FromScalar(ParsedScalarValue.Normal);
            return true;
        }

        if (TryHandleVarToken(tok, entry, out ParsedScalarValue varScalar, out bool isVar, out diagId, out errorMessage))
        {
            value = ParsedStyleValue.FromScalar(varScalar);
            return true;
        }

        if (isVar)
        {
            return false;
        }

        // Strict positive <number>px only (unitless multipliers like 1.5 and 0px are rejected).
        if (!tok.EndsWith("px", StringComparison.Ordinal) ||
            !TryParseStrictFiniteFloat(tok.Substring(0, tok.Length - 2), out float px) ||
            px <= 0f)
        {
            errorMessage = $"invalid 'line-height' value '{tok}' (expected strictly positive '<number>px', 'normal', or 'var(--font-size-*)')";
            return false;
        }

        value = ParsedStyleValue.FromScalar(ParsedScalarValue.Px(px));
        return true;
    }

    private static bool TryParseColorValue(
        StylePropertySchemaEntry entry,
        string raw,
        out ParsedStyleValue value,
        out string diagId,
        out string errorMessage)
    {
        value = default;
        diagId = "RAV091";
        errorMessage = string.Empty;

        if (!TrySplitValueTokens(raw, out List<string> tokens, out errorMessage) || tokens.Count != 1)
        {
            if (errorMessage.Length == 0)
            {
                errorMessage = $"expected '#RGB', '#RRGGBB', '#RRGGBBAA', 'transparent', or 'var(--color-*)' for '{entry.CanonicalName}'";
            }

            return false;
        }

        string tok = tokens[0];
        if (string.Equals(tok, "transparent", StringComparison.Ordinal))
        {
            value = ParsedStyleValue.FromTransparentColor();
            return true;
        }

        if (tok.StartsWith("#", StringComparison.Ordinal))
        {
            if (TailwindColorTable.TryParseHexRgbaPublic(tok.Substring(1), out uint rgba8))
            {
                value = ParsedStyleValue.FromHexColor(rgba8);
                return true;
            }

            errorMessage = $"invalid hex color '{tok}' for '{entry.CanonicalName}' (expected 3, 6, or 8 hexadecimal digits)";
            return false;
        }

        if (tok.StartsWith("var(", StringComparison.Ordinal))
        {
            if (!TryExtractVarName(tok, out string cssVar))
            {
                diagId = "RAV092";
                errorMessage = $"malformed var() expression '{tok}' for '{entry.CanonicalName}'";
                return false;
            }

            if (!StylePropertySchema.TryClassifyThemeToken(cssVar, out ThemeTokenKind kind, out string tokenName))
            {
                diagId = "RAV092";
                errorMessage = $"unsupported token reference '{cssVar}' for '{entry.CanonicalName}' (expected '--color-*')";
                return false;
            }

            if (kind != ThemeTokenKind.Color)
            {
                diagId = "RAV092";
                errorMessage = $"token kind mismatch: '{entry.CanonicalName}' expects '--color-*', got '{cssVar}' ({kind})";
                return false;
            }

            value = ParsedStyleValue.FromColorVar(tokenName);
            return true;
        }

        errorMessage = $"invalid color value '{tok}' for '{entry.CanonicalName}' (expected '#RGB', '#RRGGBB', '#RRGGBBAA', 'transparent', or 'var(--color-*)')";
        return false;
    }

    private static bool TryParseFlexDirection(string raw, out ParsedStyleValue value, out string errorMessage)
    {
        errorMessage = string.Empty;
        string? mapped = raw switch
        {
            "row" => "Row",
            "column" => "Column",
            "row-reverse" => "RowReverse",
            "column-reverse" => "ColumnReverse",
            _ => null,
        };
        if (mapped is null)
        {
            value = default;
            errorMessage = $"invalid 'flex-direction' value '{raw}' (expected 'row', 'column', 'row-reverse', or 'column-reverse')";
            return false;
        }

        value = ParsedStyleValue.FromEnum(mapped);
        return true;
    }

    private static bool TryParseAlignItems(string raw, out ParsedStyleValue value, out string errorMessage)
    {
        errorMessage = string.Empty;
        string? mapped = raw switch
        {
            "stretch" => "Stretch",
            "flex-start" or "start" => "FlexStart",
            "flex-end" or "end" => "FlexEnd",
            "center" => "Center",
            _ => null,
        };
        if (mapped is null)
        {
            value = default;
            errorMessage = $"invalid 'align-items' value '{raw}' (expected 'stretch', 'flex-start', 'flex-end', or 'center')";
            return false;
        }

        value = ParsedStyleValue.FromEnum(mapped);
        return true;
    }

    private static bool TryParseJustifyContent(string raw, out ParsedStyleValue value, out string errorMessage)
    {
        errorMessage = string.Empty;
        string? mapped = raw switch
        {
            "flex-start" or "start" => "FlexStart",
            "flex-end" or "end" => "FlexEnd",
            "center" => "Center",
            "space-between" => "SpaceBetween",
            "space-around" => "SpaceAround",
            "space-evenly" => "SpaceEvenly",
            _ => null,
        };
        if (mapped is null)
        {
            value = default;
            errorMessage = $"invalid 'justify-content' value '{raw}' (expected 'flex-start', 'flex-end', 'center', 'space-between', 'space-around', or 'space-evenly')";
            return false;
        }

        value = ParsedStyleValue.FromEnum(mapped);
        return true;
    }

    private static bool TryParseFontWeight(string raw, out ParsedStyleValue value, out string errorMessage)
    {
        errorMessage = string.Empty;
        ushort weight = raw switch
        {
            "100" or "thin" => 100,
            "200" or "extralight" => 200,
            "300" or "light" => 300,
            "400" or "normal" => 400,
            "500" or "medium" => 500,
            "600" or "semibold" => 600,
            "700" or "bold" => 700,
            "800" or "extrabold" => 800,
            "900" or "black" => 900,
            _ => 0,
        };
        if (weight == 0)
        {
            value = default;
            errorMessage = $"invalid 'font-weight' value '{raw}' (expected 100..900 step 100 or keyword 'normal'/'medium'/'semibold'/'bold')";
            return false;
        }

        value = ParsedStyleValue.FromFontWeight(weight);
        return true;
    }

    private static bool TryParseLengthScalar(
        string tok,
        StylePropertySchemaEntry entry,
        bool allowNegative,
        bool requirePositive,
        out ParsedScalarValue scalar,
        out string diagId,
        out string errorMessage)
    {
        scalar = default;
        diagId = "RAV091";
        errorMessage = string.Empty;

        if (TryHandleVarToken(tok, entry, out scalar, out bool isVar, out diagId, out errorMessage))
        {
            return true;
        }

        if (isVar)
        {
            return false;
        }

        if (!TryParseStrictLogicalPx(tok, out float px))
        {
            errorMessage = $"invalid logical px length '{tok}' for '{entry.CanonicalName}' (expected finite '<number>px' or '0')";
            return false;
        }

        if (requirePositive)
        {
            if (px <= 0f)
            {
                errorMessage = $"property '{entry.CanonicalName}' requires a strictly positive logical px length (got '{tok}')";
                return false;
            }
        }
        else if (!allowNegative && px < 0f)
        {
            errorMessage = $"property '{entry.CanonicalName}' requires a non-negative logical px length (got '{tok}')";
            return false;
        }

        scalar = ParsedScalarValue.Px(px);
        return true;
    }

    private static bool TryHandleVarToken(
        string tok,
        StylePropertySchemaEntry entry,
        out ParsedScalarValue scalar,
        out bool isVarExpression,
        out string diagId,
        out string errorMessage)
    {
        scalar = default;
        diagId = "RAV091";
        errorMessage = string.Empty;
        isVarExpression = tok.StartsWith("var(", StringComparison.Ordinal);
        if (!isVarExpression)
        {
            return false;
        }

        ThemeTokenKind expectedKind = GetExpectedTokenKind(entry);
        if (!TryExtractVarName(tok, out string cssVar))
        {
            diagId = "RAV092";
            errorMessage = $"malformed var() token reference '{tok}' for '{entry.CanonicalName}'";
            return false;
        }

        if (!StylePropertySchema.TryClassifyThemeToken(cssVar, out ThemeTokenKind actualKind, out string tokenName))
        {
            diagId = "RAV092";
            errorMessage = $"unsupported token reference '{cssVar}' for '{entry.CanonicalName}' (expected '{StylePropertySchema.GetThemeTokenPrefix(expectedKind)}*')";
            return false;
        }

        if (actualKind != expectedKind)
        {
            diagId = "RAV092";
            errorMessage = $"token kind mismatch: '{entry.CanonicalName}' expects '{StylePropertySchema.GetThemeTokenPrefix(expectedKind)}*' ({expectedKind}), got '{cssVar}' ({actualKind})";
            return false;
        }

        scalar = ParsedScalarValue.Var(actualKind, tokenName, cssVar);
        return true;
    }

    private static bool TryExtractVarName(string raw, out string cssVarName)
    {
        cssVarName = string.Empty;
        if (!raw.StartsWith("var(", StringComparison.Ordinal) || !raw.EndsWith(")", StringComparison.Ordinal))
        {
            return false;
        }

        string inner = raw.Substring(4, raw.Length - 5).Trim();
        if (inner.Length == 0 || inner.IndexOf(',') >= 0)
        {
            return false;
        }

        for (int i = 0; i < inner.Length; i++)
        {
            if (char.IsWhiteSpace(inner[i]))
            {
                return false;
            }
        }

        cssVarName = inner;
        return true;
    }

    private static bool TryParseStrictLogicalPx(string tok, out float px)
    {
        px = 0f;
        if (string.IsNullOrEmpty(tok))
        {
            return false;
        }

        if (string.Equals(tok, "0", StringComparison.Ordinal) ||
            string.Equals(tok, "+0", StringComparison.Ordinal) ||
            string.Equals(tok, "-0", StringComparison.Ordinal))
        {
            px = 0f;
            return true;
        }

        if (!tok.EndsWith("px", StringComparison.Ordinal))
        {
            return false;
        }

        string numPart = tok.Substring(0, tok.Length - 2);
        return TryParseStrictFiniteFloat(numPart, out px);
    }

    private static bool TryParseStrictFiniteFloat(string numPart, out float value)
    {
        value = 0f;
        if (string.IsNullOrEmpty(numPart))
        {
            return false;
        }

        if (!float.TryParse(numPart, StrictCssNumberStyle, CultureInfo.InvariantCulture, out float parsed))
        {
            return false;
        }

        if (float.IsNaN(parsed) || float.IsInfinity(parsed))
        {
            return false;
        }

        value = StyleFloatBits.Canonicalize(parsed);
        return true;
    }

    private static bool TrySplitValueTokens(string raw, out List<string> tokens, out string errorMessage)
    {
        tokens = new List<string>(4);
        errorMessage = string.Empty;
        int i = 0;
        int len = raw.Length;

        while (i < len)
        {
            while (i < len && char.IsWhiteSpace(raw[i]))
            {
                i++;
            }

            if (i >= len)
            {
                break;
            }

            int start = i;
            if (i + 4 <= len && string.Compare(raw, i, "var(", 0, 4, StringComparison.Ordinal) == 0)
            {
                i += 4;
                int depth = 1;
                while (i < len && depth > 0)
                {
                    if (raw[i] == '(') depth++;
                    else if (raw[i] == ')') depth--;
                    i++;
                }

                if (depth != 0)
                {
                    errorMessage = $"unterminated 'var(...)' expression in '{raw}'";
                    return false;
                }

                tokens.Add(raw.Substring(start, i - start));
                continue;
            }

            while (i < len && !char.IsWhiteSpace(raw[i]))
            {
                i++;
            }

            tokens.Add(raw.Substring(start, i - start));
        }

        return tokens.Count > 0;
    }

    private static bool TryParseTargetSelector(
        string selector,
        out string? libraryAlias,
        out string localTarget,
        out string? variantName)
    {
        libraryAlias = null;
        localTarget = string.Empty;
        variantName = null;
        if (string.IsNullOrEmpty(selector)) return false;

        for (int i = 0; i < selector.Length; i++)
        {
            char c = selector[i];
            if (char.IsWhiteSpace(c) || c is '>' or '+' or '~' or ',' or ':' or '[' or ']' or '#' or '*' or '(' or ')' or '@' or ';')
            {
                return false;
            }
        }

        string rest = selector;
        int slashIdx = rest.IndexOf('/');
        if (slashIdx >= 0)
        {
            if (rest.IndexOf('/', slashIdx + 1) >= 0) return false;
            string aliasPart = rest.Substring(0, slashIdx);
            if (!IsValidLibraryAlias(aliasPart)) return false;
            libraryAlias = aliasPart;
            rest = rest.Substring(slashIdx + 1);
        }

        int dotIdx = rest.IndexOf('.');
        if (dotIdx >= 0)
        {
            if (rest.IndexOf('.', dotIdx + 1) >= 0) return false;
            localTarget = rest.Substring(0, dotIdx);
            variantName = rest.Substring(dotIdx + 1);
            return IsValidSimpleIdentifier(localTarget) && IsValidSimpleIdentifier(variantName);
        }

        localTarget = rest;
        return IsValidSimpleIdentifier(localTarget);
    }

    internal static bool IsValidLibraryAlias(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        int start = 0;
        while (start < text.Length)
        {
            int dot = text.IndexOf('.', start);
            string segment = dot < 0 ? text.Substring(start) : text.Substring(start, dot - start);
            if (!IsValidSimpleIdentifier(segment)) return false;
            if (dot < 0) return true;
            start = dot + 1;
            if (start == text.Length) return false;
        }

        return true;
    }

    internal static bool IsValidSimpleIdentifier(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        char first = text[0];
        if (!(char.IsLetter(first) || first == '_')) return false;
        for (int i = 1; i < text.Length; i++)
        {
            char c = text[i];
            if (!(char.IsLetterOrDigit(c) || c == '_' || c == '-')) return false;
        }

        return true;
    }

    private static bool IsValidClassName(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        char first = text[0];
        if (!(char.IsLetter(first) || first == '_' || first == '-')) return false;
        for (int i = 1; i < text.Length; i++)
        {
            char c = text[i];
            if (!(char.IsLetterOrDigit(c) || c == '_' || c == '-')) return false;
        }

        return true;
    }
}
