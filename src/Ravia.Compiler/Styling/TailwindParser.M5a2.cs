using System.Globalization;

namespace Ravia.Compiler.Styling;

internal static partial class TailwindParser
{
    private static readonly Dictionary<string, float> RotatePresetsDeg = new(StringComparer.Ordinal)
    {
        ["0"] = 0f,
        ["1"] = 1f,
        ["2"] = 2f,
        ["3"] = 3f,
        ["6"] = 6f,
        ["12"] = 12f,
        ["45"] = 45f,
        ["90"] = 90f,
        ["180"] = 180f,
    };

    private static bool TryApplyM5a2Token(
        string token,
        StyleDelta d,
        CustomThemeModel customTheme,
        out string? malformedReason)
    {
        malformedReason = null;

        // 1. Arbitrary float aspect ratio: aspect-[w/h] or aspect-[float]
        if (TryMatchPrefix(token, "aspect-", out string aspectVal) &&
            aspectVal.StartsWith("[", StringComparison.Ordinal) &&
            aspectVal.EndsWith("]", StringComparison.Ordinal))
        {
            if (TryParseArbitraryAspectRatio(aspectVal, out float ratio, out malformedReason))
            {
                d.CustomAspectRatio = ratio;
                d.CustomAspectRatioCleared = false;
                d.AspectRatio = "None";
                return true;
            }

            return false;
        }

        // 2. Rotation tokens: rotate-*, -rotate-*, rotate-[<angle>]
        if (token.StartsWith("--rotate-", StringComparison.Ordinal))
        {
            malformedReason = "double-negated rotate utility is not allowed";
            return false;
        }

        if (TryMatchPrefix(token, "-rotate-", out string negRotVal))
        {
            if (negRotVal.StartsWith("[-", StringComparison.Ordinal))
            {
                malformedReason = "double-negated arbitrary rotate value is not allowed; use 'rotate-[-15deg]' or '-rotate-[15deg]'";
                return false;
            }

            if (TryParseRotateRadians(negRotVal, out float rad, out malformedReason))
            {
                d.RotationRadians = -rad;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "rotate-", out string rotVal))
        {
            if (TryParseRotateRadians(rotVal, out float rad, out malformedReason))
            {
                d.RotationRadians = rad;
                return true;
            }

            return false;
        }

        // 3. Negative-scale reflection flips: -scale-*, -scale-x-*, -scale-y-*
        if (token.StartsWith("--scale-", StringComparison.Ordinal))
        {
            malformedReason = "double-negated scale utility is not allowed";
            return false;
        }

        if (TryMatchPrefix(token, "-scale-x-", out string negSxVal))
        {
            if (TryParseNegatedScale(negSxVal, out float sx, out malformedReason))
            {
                d.ScaleX = sx;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "-scale-y-", out string negSyVal))
        {
            if (TryParseNegatedScale(negSyVal, out float sy, out malformedReason))
            {
                d.ScaleY = sy;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "-scale-", out string negSVal))
        {
            if (TryParseNegatedScale(negSVal, out float s, out malformedReason))
            {
                d.ScaleX = s;
                d.ScaleY = s;
                return true;
            }

            return false;
        }

        // 4. Analytical GPU gradients: bg-none, bg-radial, bg-gradient-to-*, bg-gradient-[<angle>]
        switch (token)
        {
            case "bg-none":
                d.GradientCleared = true;
                d.GradientKind = 0;
                return true;
            case "bg-radial":
                d.GradientKind = 2;
                d.GradientCleared = false;
                return true;
            case "bg-gradient-to-t":
                SetLinearGradientAngle(d, 0f);
                return true;
            case "bg-gradient-to-tr":
                SetLinearGradientAngle(d, 45f);
                return true;
            case "bg-gradient-to-r":
                SetLinearGradientAngle(d, 90f);
                return true;
            case "bg-gradient-to-br":
                SetLinearGradientAngle(d, 135f);
                return true;
            case "bg-gradient-to-b":
                SetLinearGradientAngle(d, 180f);
                return true;
            case "bg-gradient-to-bl":
                SetLinearGradientAngle(d, 225f);
                return true;
            case "bg-gradient-to-l":
                SetLinearGradientAngle(d, 270f);
                return true;
            case "bg-gradient-to-tl":
                SetLinearGradientAngle(d, 315f);
                return true;
        }

        if (TryMatchPrefix(token, "bg-gradient-", out string gradVal) &&
            gradVal.StartsWith("[", StringComparison.Ordinal) &&
            gradVal.EndsWith("]", StringComparison.Ordinal))
        {
            if (TryParseArbitraryAngleDegrees(gradVal, out float deg, out malformedReason))
            {
                SetLinearGradientAngle(d, deg);
                return true;
            }

            return false;
        }

        // 5. Gradient stops & positions: from-*, via-*, to-*
        if (TryMatchPrefix(token, "from-", out string fromVal))
        {
            if (TryParseGradientStopPercent(fromVal, out float pct, out malformedReason))
            {
                d.GradientFromPos = pct;
                return true;
            }

            if (malformedReason is not null)
            {
                return false;
            }

            if (TailwindColorTable.TryParseColor(fromVal, ColorChannelKind.Background, out TailwindColor c, out malformedReason, customTheme))
            {
                d.GradientFrom = c;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "via-", out string viaVal))
        {
            if (TryParseGradientStopPercent(viaVal, out float pct, out malformedReason))
            {
                d.GradientViaPos = pct;
                return true;
            }

            if (malformedReason is not null)
            {
                return false;
            }

            if (TailwindColorTable.TryParseColor(viaVal, ColorChannelKind.Background, out TailwindColor c, out malformedReason, customTheme))
            {
                d.GradientVia = c;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "to-", out string toVal))
        {
            if (TryParseGradientStopPercent(toVal, out float pct, out malformedReason))
            {
                d.GradientToPos = pct;
                return true;
            }

            if (malformedReason is not null)
            {
                return false;
            }

            if (TailwindColorTable.TryParseColor(toVal, ColorChannelKind.Background, out TailwindColor c, out malformedReason, customTheme))
            {
                d.GradientTo = c;
                return true;
            }

            return false;
        }

        return false;
    }

    private static void SetLinearGradientAngle(StyleDelta d, float angleDeg)
    {
        d.GradientKind = 1;
        d.GradientAngleDeg = angleDeg;
        d.GradientCleared = false;
    }

    private static bool TryParseArbitraryAspectRatio(string bracketed, out float ratio, out string? malformedReason)
    {
        ratio = 0f;
        malformedReason = null;
        string inner = bracketed.Substring(1, bracketed.Length - 2).Trim();
        if (inner.Length == 0)
        {
            malformedReason = "expected positive ratio inside 'aspect-[...]' (e.g., aspect-[21/9] or aspect-[1.414])";
            return false;
        }

        int slash = inner.IndexOf('/');
        if (slash >= 0)
        {
            if (inner.IndexOf('/', slash + 1) >= 0)
            {
                malformedReason = $"malformed aspect ratio '{bracketed}'; expected 'w/h' (e.g., aspect-[21/9])";
                return false;
            }

            string left = inner.Substring(0, slash).Trim();
            string right = inner.Substring(slash + 1).Trim();
            if (!float.TryParse(left, NumberStyles.Float, CultureInfo.InvariantCulture, out float w) ||
                !float.TryParse(right, NumberStyles.Float, CultureInfo.InvariantCulture, out float h) ||
                float.IsNaN(w) || float.IsInfinity(w) || w <= 0f ||
                float.IsNaN(h) || float.IsInfinity(h) || h <= 0f)
            {
                malformedReason = $"expected positive finite numerator and denominator inside '{bracketed}'";
                return false;
            }

            ratio = w / h;
        }
        else
        {
            if (!float.TryParse(inner, NumberStyles.Float, CultureInfo.InvariantCulture, out ratio) ||
                float.IsNaN(ratio) || float.IsInfinity(ratio) || ratio <= 0f)
            {
                malformedReason = $"expected positive finite aspect ratio inside '{bracketed}'";
                return false;
            }
        }

        if (float.IsNaN(ratio) || float.IsInfinity(ratio) || ratio <= 0f)
        {
            malformedReason = $"aspect ratio '{bracketed}' must evaluate to a positive finite number";
            return false;
        }

        return true;
    }

    private static bool TryParseRotateRadians(string val, out float radians, out string? malformedReason)
    {
        radians = 0f;
        malformedReason = null;
        if (RotatePresetsDeg.TryGetValue(val, out float presetDeg))
        {
            radians = presetDeg * ((float)Math.PI / 180f);
            return true;
        }

        if (val.StartsWith("[", StringComparison.Ordinal) && val.EndsWith("]", StringComparison.Ordinal))
        {
            if (TryParseArbitraryAngleDegrees(val, out float deg, out malformedReason))
            {
                radians = deg * ((float)Math.PI / 180f);
                return true;
            }

            return false;
        }

        return false;
    }

    private static bool TryParseArbitraryAngleDegrees(string bracketed, out float degrees, out string? malformedReason)
    {
        degrees = 0f;
        malformedReason = null;
        string inner = bracketed.Substring(1, bracketed.Length - 2).Trim();
        if (inner.EndsWith("deg", StringComparison.OrdinalIgnoreCase))
        {
            string num = inner.Substring(0, inner.Length - 3);
            if (float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out degrees) &&
                !float.IsNaN(degrees) && !float.IsInfinity(degrees))
            {
                return true;
            }
        }
        else if (inner.EndsWith("rad", StringComparison.OrdinalIgnoreCase))
        {
            string num = inner.Substring(0, inner.Length - 3);
            if (float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out float rad) &&
                !float.IsNaN(rad) && !float.IsInfinity(rad))
            {
                degrees = rad * (180f / (float)Math.PI);
                return true;
            }
        }
        else if (inner.EndsWith("turn", StringComparison.OrdinalIgnoreCase))
        {
            string num = inner.Substring(0, inner.Length - 4);
            if (float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out float turns) &&
                !float.IsNaN(turns) && !float.IsInfinity(turns))
            {
                degrees = turns * 360f;
                return true;
            }
        }

        malformedReason = $"expected angle with 'deg', 'rad', or 'turn' unit inside '{bracketed}' (e.g., [45deg] or [0.5turn])";
        return false;
    }

    private static bool TryParseNegatedScale(string val, out float scale, out string? malformedReason)
    {
        scale = 1f;
        malformedReason = null;
        if (val.StartsWith("[-", StringComparison.Ordinal))
        {
            malformedReason = "double-negated arbitrary scale value is not allowed; use 'scale-x-[-1]' or '-scale-x-100'";
            return false;
        }

        if (ScaleValues.TryGetValue(val, out float positive))
        {
            scale = -positive;
            return true;
        }

        if (TryParseArbitraryUnitless(val, 0f, 1000f, "positive scale factor inside '-scale-[...]'", out float arb, out malformedReason))
        {
            scale = -arb;
            return true;
        }

        return false;
    }

    private static bool TryParseGradientStopPercent(string val, out float normalized, out string? malformedReason)
    {
        normalized = 0f;
        malformedReason = null;
        if (val.EndsWith("%", StringComparison.Ordinal))
        {
            string num = val.Substring(0, val.Length - 1);
            if (float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out float pct) &&
                !float.IsNaN(pct) && !float.IsInfinity(pct) && pct >= 0f && pct <= 100f)
            {
                normalized = pct / 100f;
                return true;
            }

            malformedReason = $"gradient stop percentage '{val}' must be between 0% and 100%";
            return false;
        }

        if (val.StartsWith("[", StringComparison.Ordinal) && val.EndsWith("%]", StringComparison.Ordinal))
        {
            string num = val.Substring(1, val.Length - 3).Trim();
            if (float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out float pct) &&
                !float.IsNaN(pct) && !float.IsInfinity(pct) && pct >= 0f && pct <= 100f)
            {
                normalized = pct / 100f;
                return true;
            }

            malformedReason = $"gradient stop percentage '{val}' must be between 0% and 100%";
            return false;
        }

        return false;
    }
}
