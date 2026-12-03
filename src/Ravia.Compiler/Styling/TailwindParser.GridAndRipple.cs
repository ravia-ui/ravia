using System.Globalization;

namespace Ravia.Compiler.Styling;

internal static partial class TailwindParser
{
    private static bool TryApplyGridOrRippleToken(
        string token,
        StyleDelta d,
        bool isPrefixed,
        out string? malformedReason)
    {
        malformedReason = null;

        // Ripple tokens (base / conditional ternary only; rejected under variants/breakpoints with RAV012).
        switch (token)
        {
            case "ripple":
            case "ripple-accent":
            case "ripple-none":
                if (isPrefixed)
                {
                    malformedReason = $"'{token}' cannot be used under a state or responsive variant prefix; apply it directly in base or conditional Class";
                    return false;
                }

                d.RippleMode = token switch
                {
                    "ripple-accent" => "Accent",
                    "ripple-none" => "None",
                    _ => "Auto",
                };
                return true;
        }

        // CSS Grid container tokens (allowed in base, responsive sm..xl, and ternaries).
        if (string.Equals(token, "grid", StringComparison.Ordinal))
        {
            d.DisplayNone = false;
            d.DisplayGrid = true;
            return true;
        }

        if (TryMatchPrefix(token, "grid-cols-", out string colsVal))
        {
            if (int.TryParse(colsVal, NumberStyles.None, CultureInfo.InvariantCulture, out int cols) &&
                cols is >= 1 and <= 12)
            {
                d.DisplayNone = false;
                d.DisplayGrid = true;
                d.GridColumns = (byte)cols;
                d.GridAutoFitMinPx = null;
                return true;
            }

            malformedReason = $"expected grid column count 1..12 in '{token}' (e.g., grid-cols-3)";
            return false;
        }

        if (TryMatchPrefix(token, "grid-auto-fit-", out string fitVal))
        {
            ushort? minPx = fitVal switch
            {
                "xs" => (ushort)120,
                "sm" => (ushort)160,
                "md" => (ushort)220,
                "lg" => (ushort)280,
                "xl" => (ushort)340,
                _ => null,
            };

            if (!minPx.HasValue && fitVal.StartsWith("[", StringComparison.Ordinal) && fitVal.EndsWith("]", StringComparison.Ordinal))
            {
                string inner = fitVal.Substring(1, fitVal.Length - 2);
                if (inner.EndsWith("px", StringComparison.Ordinal))
                {
                    inner = inner.Substring(0, inner.Length - 2);
                }

                if (int.TryParse(inner, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedPx) &&
                    parsedPx is >= 1 and <= 4096)
                {
                    minPx = (ushort)parsedPx;
                }
            }

            if (minPx.HasValue)
            {
                d.DisplayNone = false;
                d.DisplayGrid = true;
                d.GridAutoFitMinPx = minPx.Value;
                d.GridColumns = null;
                return true;
            }

            malformedReason = $"expected preset (xs|sm|md|lg|xl) or [Npx] (1..4096) in '{token}'";
            return false;
        }

        // CSS Grid item span tokens.
        if (TryMatchPrefix(token, "col-span-", out string colSpanVal))
        {
            if (string.Equals(colSpanVal, "full", StringComparison.Ordinal))
            {
                d.GridColSpan = 255;
                d.FlexBasis = null;
                d.ClearGridItemSpan = false;
                return true;
            }

            if (int.TryParse(colSpanVal, NumberStyles.None, CultureInfo.InvariantCulture, out int span) &&
                span is >= 1 and <= 12)
            {
                d.GridColSpan = (byte)span;
                d.FlexBasis = null;
                d.ClearGridItemSpan = false;
                return true;
            }

            malformedReason = $"expected column span 1..12 or 'full' in '{token}'";
            return false;
        }

        if (TryMatchPrefix(token, "row-span-", out string rowSpanVal))
        {
            if (int.TryParse(rowSpanVal, NumberStyles.None, CultureInfo.InvariantCulture, out int span) &&
                span is >= 1 and <= 12)
            {
                d.GridRowSpan = (byte)span;
                d.FlexBasis = null;
                d.ClearGridItemSpan = false;
                return true;
            }

            malformedReason = $"expected row span 1..12 in '{token}'";
            return false;
        }

        return false;
    }
}
