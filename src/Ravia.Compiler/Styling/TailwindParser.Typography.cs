using System.Globalization;

namespace Ravia.Compiler.Styling;

internal static partial class TailwindParser
{
    private static bool TryApplyTypographyToken(
        string token,
        StyleDelta d,
        out string? malformedReason)
    {
        malformedReason = null;

        switch (token)
        {
            case "italic":
                d.Italic = true;
                return true;
            case "not-italic":
                d.Italic = false;
                return true;
            case "underline":
                d.Underline = true;
                return true;
            case "no-underline":
                d.Underline = false;
                return true;
            case "line-through":
                d.Strikethrough = true;
                return true;
            case "no-line-through":
                d.Strikethrough = false;
                return true;
            case "tabular-nums":
                d.TabularNums = true;
                return true;
            case "normal-nums":
                d.TabularNums = false;
                return true;
            case "text-left":
                d.TextAlign = "Start";
                d.TextAlignPhysical = true;
                return true;
            case "text-start":
                d.TextAlign = "Start";
                d.TextAlignPhysical = false;
                return true;
            case "text-center":
                d.TextAlign = "Center";
                d.TextAlignPhysical = false;
                return true;
            case "text-right":
                d.TextAlign = "End";
                d.TextAlignPhysical = true;
                return true;
            case "text-end":
                d.TextAlign = "End";
                d.TextAlignPhysical = false;
                return true;
            case "text-fade":
                d.TextOverflow = "Fade";
                d.Overflow = "Clip";
                return true;
            case "text-scale-none":
                d.IgnoreTextScale = true;
                return true;
            case "font-sans":
                d.FontFamily = "sans";
                return true;
            case "tracking-tighter":
                d.LetterSpacingPx = -0.8f;
                return true;
            case "tracking-tight":
                d.LetterSpacingPx = -0.4f;
                return true;
            case "tracking-normal":
                d.LetterSpacingPx = 0f;
                return true;
            case "tracking-wide":
                d.LetterSpacingPx = 0.4f;
                return true;
            case "tracking-wider":
                d.LetterSpacingPx = 0.8f;
                return true;
            case "tracking-widest":
                d.LetterSpacingPx = 1.6f;
                return true;
        }

        if (token.StartsWith("font-[", StringComparison.Ordinal))
        {
            if (!token.EndsWith("]", StringComparison.Ordinal) || token.Length <= 7)
            {
                malformedReason = "expected non-empty font family name inside 'font-[Family_Name]'.";
                return false;
            }

            string rawFamily = token.Substring(6, token.Length - 7).Trim();
            if (rawFamily.Length == 0)
            {
                malformedReason = "font family name inside 'font-[...]' cannot be empty.";
                return false;
            }

            for (int i = 0; i < rawFamily.Length; i++)
            {
                char c = rawFamily[i];
                if (c == '"' || c == '\'' || c == '|' || c == '\\' || char.IsControl(c))
                {
                    malformedReason = "font family name inside 'font-[...]' contains an invalid character.";
                    return false;
                }
            }

            d.FontFamily = rawFamily.Replace('_', ' ');
            return true;
        }

        if (token.StartsWith("tracking-[", StringComparison.Ordinal))
        {
            if (!token.EndsWith("]", StringComparison.Ordinal) || token.Length <= 11)
            {
                malformedReason = "expected pixel or em value inside 'tracking-[Npx]' or 'tracking-[Nem]'.";
                return false;
            }

            string inner = token.Substring(10, token.Length - 11).Trim();
            if (inner.EndsWith("px", StringComparison.OrdinalIgnoreCase))
            {
                string num = inner.Substring(0, inner.Length - 2).Trim();
                if (float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out float px) &&
                    !float.IsNaN(px) && !float.IsInfinity(px))
                {
                    d.LetterSpacingPx = px;
                    return true;
                }
            }
            else if (inner.EndsWith("em", StringComparison.OrdinalIgnoreCase))
            {
                string num = inner.Substring(0, inner.Length - 2).Trim();
                if (float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out float em) &&
                    !float.IsNaN(em) && !float.IsInfinity(em))
                {
                    d.LetterSpacingPx = em * 16f;
                    return true;
                }
            }

            malformedReason = "expected finite 'px' or 'em' value in 'tracking-[...]' (for example 'tracking-[0.5px]' or 'tracking-[0.04em]').";
            return false;
        }

        return false;
    }
}
