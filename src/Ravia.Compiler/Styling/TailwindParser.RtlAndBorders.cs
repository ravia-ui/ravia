using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Styling;

internal static partial class TailwindParser
{
    private static bool TryApplyRtlAndBorderToken(
        string token,
        StyleDelta d,
        bool isInteractiveVariant,
        bool resolveLogicalAsRtl,
        out string? malformedReason)
    {
        malformedReason = null;

        // 1. Directionality tokens: dir-ltr | dir-rtl | dir-auto (allowed on base, conditional, responsive; rejected on interactive).
        if (token is "dir-ltr" or "dir-rtl" or "dir-auto")
        {
            if (isInteractiveVariant)
            {
                malformedReason = "directionality tokens ('dir-ltr', 'dir-rtl', 'dir-auto') cannot be used with interactive state variants ('hover:', 'focus:', 'active:')";
                return false;
            }

            d.TextDirection = token switch
            {
                "dir-ltr" => "Ltr",
                "dir-rtl" => "Rtl",
                _ => "Auto",
            };
            return true;
        }

        // 2. Logical safe-area padding: ps-safe | pe-safe.
        if (token is "ps-safe" or "pe-safe")
        {
            if (isInteractiveVariant)
            {
                malformedReason = "safe-area padding tokens cannot be used with interactive state variants ('hover:', 'focus:', 'active:')";
                return false;
            }

            d.HasLogicalDirectionTokens = true;
            bool isStart = string.Equals(token, "ps-safe", StringComparison.Ordinal);
            bool targetsLeft = isStart ? !resolveLogicalAsRtl : resolveLogicalAsRtl;
            if (targetsLeft) d.SafePaddingLeft = true;
            else d.SafePaddingRight = true;
            return true;
        }

        // 3. Logical padding: ps-<val> | pe-<val>.
        if (TryMatchPrefix(token, "ps-", out string val))
        {
            if (TailwindTokenTables.TryParseSpacingValue(val, out float px, out malformedReason))
            {
                d.HasLogicalDirectionTokens = true;
                if (resolveLogicalAsRtl) d.PaddingRight = px;
                else d.PaddingLeft = px;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "pe-", out val))
        {
            if (TailwindTokenTables.TryParseSpacingValue(val, out float px, out malformedReason))
            {
                d.HasLogicalDirectionTokens = true;
                if (resolveLogicalAsRtl) d.PaddingLeft = px;
                else d.PaddingRight = px;
                return true;
            }

            return false;
        }

        // 4. Logical & physical negated margin / inset tokens (-m-*, -ms-*, -me-*, -start-*, -end-*, -top-*, etc.).
        if (token.Length > 2 && token[0] == '-')
        {
            if (TryApplyNegatedMarginOrInsetToken(token, d, resolveLogicalAsRtl, out malformedReason))
            {
                return true;
            }

            if (malformedReason is not null)
            {
                return false;
            }
        }

        // 5. Logical positive margin: ms-<val> | me-<val> (including ms-auto / me-auto).
        if (TryMatchPrefix(token, "ms-", out val))
        {
            if (TailwindTokenTables.TryParseSpacingValue(val, out float px, out malformedReason, allowNegative: true, allowAuto: true))
            {
                d.HasLogicalDirectionTokens = true;
                if (resolveLogicalAsRtl) d.MarginRight = px;
                else d.MarginLeft = px;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "me-", out val))
        {
            if (TailwindTokenTables.TryParseSpacingValue(val, out float px, out malformedReason, allowNegative: true, allowAuto: true))
            {
                d.HasLogicalDirectionTokens = true;
                if (resolveLogicalAsRtl) d.MarginLeft = px;
                else d.MarginRight = px;
                return true;
            }

            return false;
        }

        // 6. Logical positive inset: start-<val> | end-<val> (including start-auto / end-auto).
        if (TryMatchPrefix(token, "start-", out val))
        {
            if (TailwindTokenTables.TryParseSpacingValue(val, out float px, out malformedReason, allowNegative: true, allowAuto: true))
            {
                d.HasLogicalDirectionTokens = true;
                if (resolveLogicalAsRtl) d.InsetRight = px;
                else d.InsetLeft = px;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "end-", out val))
        {
            if (TailwindTokenTables.TryParseSpacingValue(val, out float px, out malformedReason, allowNegative: true, allowAuto: true))
            {
                d.HasLogicalDirectionTokens = true;
                if (resolveLogicalAsRtl) d.InsetLeft = px;
                else d.InsetRight = px;
                return true;
            }

            return false;
        }

        // 7. Logical border radius: rounded-s|e|ss|se|es|ee[-size].
        if (TryApplyLogicalRoundedToken(token, d, resolveLogicalAsRtl, out malformedReason))
        {
            return true;
        }

        if (malformedReason is not null)
        {
            return false;
        }

        // 8. Per-side physical & logical border widths: border-t|r|b|l|x|y|s|e[-0|-2|-4|-8|-[Npx]].
        if (TryApplyPerSideBorderToken(token, d, resolveLogicalAsRtl, out malformedReason))
        {
            return true;
        }

        return false;
    }

    private static bool TryApplyNegatedMarginOrInsetToken(
        string token,
        StyleDelta d,
        bool resolveLogicalAsRtl,
        out string? malformedReason)
    {
        malformedReason = null;
        string rest = token.Substring(1);
        string? prefix = null;
        string val = string.Empty;

        string[] prefixes =
        {
            "inset-x-", "inset-y-", "inset-",
            "mx-", "my-", "mt-", "mr-", "mb-", "ml-", "ms-", "me-", "m-",
            "top-", "right-", "bottom-", "left-", "start-", "end-",
        };

        for (int i = 0; i < prefixes.Length; i++)
        {
            if (TryMatchPrefix(rest, prefixes[i], out val))
            {
                prefix = prefixes[i];
                break;
            }
        }

        if (prefix is null)
        {
            return false;
        }

        if (string.Equals(val, "auto", StringComparison.Ordinal))
        {
            malformedReason = $"negated token '{token}' cannot use 'auto'";
            return false;
        }

        if (val.StartsWith("[-", StringComparison.Ordinal))
        {
            malformedReason = $"double-negated arbitrary length '{token}' is not allowed";
            return false;
        }

        if (!TailwindTokenTables.TryParseSpacingValue(val, out float rawPx, out malformedReason, allowNegative: false, allowAuto: false))
        {
            return false;
        }

        float px = -rawPx;
        switch (prefix)
        {
            case "m-": d.MarginTop = d.MarginRight = d.MarginBottom = d.MarginLeft = px; return true;
            case "mx-": d.MarginLeft = d.MarginRight = px; return true;
            case "my-": d.MarginTop = d.MarginBottom = px; return true;
            case "mt-": d.MarginTop = px; return true;
            case "mr-": d.MarginRight = px; return true;
            case "mb-": d.MarginBottom = px; return true;
            case "ml-": d.MarginLeft = px; return true;
            case "ms-":
                d.HasLogicalDirectionTokens = true;
                if (resolveLogicalAsRtl) d.MarginRight = px;
                else d.MarginLeft = px;
                return true;
            case "me-":
                d.HasLogicalDirectionTokens = true;
                if (resolveLogicalAsRtl) d.MarginLeft = px;
                else d.MarginRight = px;
                return true;
            case "inset-": d.InsetTop = d.InsetRight = d.InsetBottom = d.InsetLeft = px; return true;
            case "inset-x-": d.InsetLeft = d.InsetRight = px; return true;
            case "inset-y-": d.InsetTop = d.InsetBottom = px; return true;
            case "top-": d.InsetTop = px; return true;
            case "right-": d.InsetRight = px; return true;
            case "bottom-": d.InsetBottom = px; return true;
            case "left-": d.InsetLeft = px; return true;
            case "start-":
                d.HasLogicalDirectionTokens = true;
                if (resolveLogicalAsRtl) d.InsetRight = px;
                else d.InsetLeft = px;
                return true;
            case "end-":
                d.HasLogicalDirectionTokens = true;
                if (resolveLogicalAsRtl) d.InsetLeft = px;
                else d.InsetRight = px;
                return true;
            default:
                return false;
        }
    }

    private static bool TryApplyLogicalRoundedToken(
        string token,
        StyleDelta d,
        bool resolveLogicalAsRtl,
        out string? malformedReason)
    {
        malformedReason = null;
        if (!token.StartsWith("rounded-", StringComparison.Ordinal))
        {
            return false;
        }

        string rest = token.Substring("rounded-".Length);
        int dashIdx = rest.IndexOf('-');
        string head = dashIdx >= 0 ? rest.Substring(0, dashIdx) : rest;
        if (head is not ("s" or "e" or "ss" or "se" or "es" or "ee"))
        {
            return false;
        }

        string sizeSuffix = dashIdx >= 0 ? rest.Substring(dashIdx + 1) : string.Empty;
        if (dashIdx >= 0 && sizeSuffix.Length == 0)
        {
            return false;
        }

        float r;
        if (TailwindTokenTables.RadiusSuffixScale.TryGetValue(sizeSuffix, out float scaleRadius))
        {
            r = scaleRadius;
        }
        else if (TailwindTokenTables.TryParseArbitraryPixels(sizeSuffix, out float arbRadius, out malformedReason))
        {
            r = arbRadius;
        }
        else
        {
            return false;
        }

        d.HasLogicalDirectionTokens = true;
        switch (head)
        {
            case "s":
                if (resolveLogicalAsRtl) { d.RadiusTopRight = r; d.RadiusBottomRight = r; }
                else { d.RadiusTopLeft = r; d.RadiusBottomLeft = r; }
                return true;
            case "e":
                if (resolveLogicalAsRtl) { d.RadiusTopLeft = r; d.RadiusBottomLeft = r; }
                else { d.RadiusTopRight = r; d.RadiusBottomRight = r; }
                return true;
            case "ss":
                if (resolveLogicalAsRtl) d.RadiusTopRight = r;
                else d.RadiusTopLeft = r;
                return true;
            case "se":
                if (resolveLogicalAsRtl) d.RadiusTopLeft = r;
                else d.RadiusTopRight = r;
                return true;
            case "es":
                if (resolveLogicalAsRtl) d.RadiusBottomRight = r;
                else d.RadiusBottomLeft = r;
                return true;
            case "ee":
                if (resolveLogicalAsRtl) d.RadiusBottomLeft = r;
                else d.RadiusBottomRight = r;
                return true;
            default:
                return false;
        }
    }

    private static bool TryApplyPerSideBorderToken(
        string token,
        StyleDelta d,
        bool resolveLogicalAsRtl,
        out string? malformedReason)
    {
        malformedReason = null;
        if (!token.StartsWith("border-", StringComparison.Ordinal))
        {
            return false;
        }

        string rest = token.Substring("border-".Length);
        int dashIdx = rest.IndexOf('-');
        string side = dashIdx >= 0 ? rest.Substring(0, dashIdx) : rest;
        if (side is not ("t" or "r" or "b" or "l" or "x" or "y" or "s" or "e"))
        {
            return false;
        }

        string suffix = dashIdx >= 0 ? rest.Substring(dashIdx + 1) : string.Empty;
        if (dashIdx >= 0 && suffix.Length == 0)
        {
            return false;
        }

        float width;
        switch (suffix)
        {
            case "": width = 1f; break;
            case "0": width = 0f; break;
            case "2": width = 2f; break;
            case "4": width = 4f; break;
            case "8": width = 8f; break;
            default:
                // Allow arbitrary pixel lengths `border-b-[3px]`, while letting color names like `border-s-brand` fall through!
                if (suffix.StartsWith("[", StringComparison.Ordinal) &&
                    suffix.EndsWith("]", StringComparison.Ordinal) &&
                    !suffix.StartsWith("[#", StringComparison.Ordinal))
                {
                    if (!TailwindTokenTables.TryParseArbitraryPixels(suffix, out width, out malformedReason, allowNegative: false))
                    {
                        return false;
                    }

                    break;
                }

                return false;
        }

        // Preserve intra-delta CSS cascade: `border border-b-4` seeds unset sides from uniform `border` width.
        d.SeedPerSideBordersFromUniformIfUnset();

        switch (side)
        {
            case "t": d.BorderTopPx = width; return true;
            case "r": d.BorderRightPx = width; return true;
            case "b": d.BorderBottomPx = width; return true;
            case "l": d.BorderLeftPx = width; return true;
            case "x": d.BorderLeftPx = width; d.BorderRightPx = width; return true;
            case "y": d.BorderTopPx = width; d.BorderBottomPx = width; return true;
            case "s":
                d.HasLogicalDirectionTokens = true;
                if (resolveLogicalAsRtl) d.BorderRightPx = width;
                else d.BorderLeftPx = width;
                return true;
            case "e":
                d.HasLogicalDirectionTokens = true;
                if (resolveLogicalAsRtl) d.BorderLeftPx = width;
                else d.BorderRightPx = width;
                return true;
            default:
                return false;
        }
    }

    private static void ReplayRtlPeerIfLogical(
        CompiledStyleSpec ltrSpec,
        string tokenList,
        SourceSpan attrSpan,
        int baseCharOffset,
        string fullRawValue,
        CustomThemeModel customTheme)
    {
        if (!ltrSpec.AnyDeltaHasLogicalTokens())
        {
            return;
        }

        var rtlSpec = new CompiledStyleSpec();
        ApplyTokenListWithSpans(tokenList, rtlSpec, attrSpan, baseCharOffset, fullRawValue, diagnostics: null, customTheme, resolveLogicalAsRtl: true);
        FinalizeShadowColors(rtlSpec);
        ltrSpec.RtlPeer = rtlSpec;
    }
}
