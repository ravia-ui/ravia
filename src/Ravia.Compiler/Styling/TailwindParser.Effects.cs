using System.Globalization;

namespace Ravia.Compiler.Styling;

internal static partial class TailwindParser
{
    private static bool TryApplyEffectsToken(
        string token,
        StyleDelta d,
        CustomThemeModel customTheme,
        out string? malformedReason)
    {
        malformedReason = null;

        // Dedicated ring-* slot (separate from shadow-* across base, responsive, and interactive variants).
        switch (token)
        {
            case "ring":
                ApplyRingSpread(d, 2f);
                return true;
            case "ring-0":
                d.RingSpread = 0f;
                d.RingColor = TailwindColor.FromTheme("Transparent");
                d.RingColorExplicit = false;
                d.HasRingPreset = false;
                d.RingCleared = true;
                return true;
            case "ring-1":
                ApplyRingSpread(d, 1f);
                return true;
            case "ring-2":
                ApplyRingSpread(d, 2f);
                return true;
            case "ring-4":
                ApplyRingSpread(d, 4f);
                return true;

            // Foreground full-subtree blur-* (Tailwind v4 scale).
            case "blur-none":
                d.ForegroundBlurPx = 0f;
                return true;
            case "blur-xs":
                d.ForegroundBlurPx = 4f;
                return true;
            case "blur-sm":
            case "blur":
                d.ForegroundBlurPx = 8f;
                return true;
            case "blur-md":
                d.ForegroundBlurPx = 12f;
                return true;
            case "blur-lg":
                d.ForegroundBlurPx = 16f;
                return true;
            case "blur-xl":
                d.ForegroundBlurPx = 24f;
                return true;
            case "blur-2xl":
                d.ForegroundBlurPx = 40f;
                return true;
            case "blur-3xl":
                d.ForegroundBlurPx = 64f;
                return true;

            // Dual-Kawase BackdropFilter blur scale.
            case "backdrop-blur-none":
                d.BackdropBlurPx = 0f;
                d.BackdropCleared = true;
                d.ClearBackdropGlassFields();
                return true;
            case "backdrop-blur-xs":
                d.BackdropBlurPx = 4f;
                d.BackdropCleared = false;
                return true;
            case "backdrop-blur-sm":
            case "backdrop-blur":
                d.BackdropBlurPx = 8f;
                d.BackdropCleared = false;
                return true;
            case "backdrop-blur-md":
                d.BackdropBlurPx = 12f;
                d.BackdropCleared = false;
                return true;
            case "backdrop-blur-lg":
                d.BackdropBlurPx = 16f;
                d.BackdropCleared = false;
                return true;
            case "backdrop-blur-xl":
                d.BackdropBlurPx = 24f;
                d.BackdropCleared = false;
                return true;
            case "backdrop-blur-2xl":
                d.BackdropBlurPx = 40f;
                d.BackdropCleared = false;
                return true;
            case "backdrop-blur-3xl":
                d.BackdropBlurPx = 64f;
                d.BackdropCleared = false;
                return true;

            // CSS Rec. 709 backdrop-saturate-* presets.
            case "backdrop-saturate-0":
                d.BackdropSaturation = 0f;
                d.BackdropCleared = false;
                return true;
            case "backdrop-saturate-50":
                d.BackdropSaturation = 0.5f;
                d.BackdropCleared = false;
                return true;
            case "backdrop-saturate-100":
                d.BackdropSaturation = 1.0f;
                d.BackdropCleared = false;
                return true;
            case "backdrop-saturate-125":
                d.BackdropSaturation = 1.25f;
                d.BackdropCleared = false;
                return true;
            case "backdrop-saturate-150":
                d.BackdropSaturation = 1.5f;
                d.BackdropCleared = false;
                return true;
            case "backdrop-saturate-200":
                d.BackdropSaturation = 2.0f;
                d.BackdropCleared = false;
                return true;
        }

        if (token.StartsWith("ring-", StringComparison.Ordinal))
        {
            string val = token.Substring(5);
            if (TailwindColorTable.TryParseColor(val, ColorChannelKind.Border, out TailwindColor color, out malformedReason, customTheme))
            {
                d.RingColor = color;
                d.RingColorExplicit = true;
                d.RingCleared = false;
                return true;
            }

            return false;
        }

        if (token.StartsWith("blur-[", StringComparison.Ordinal) && token.EndsWith("]", StringComparison.Ordinal))
        {
            string arb = token.Substring(5);
            if (TailwindTokenTables.TryParseArbitraryPixels(arb, out float px, out malformedReason))
            {
                d.ForegroundBlurPx = px;
                return true;
            }

            return false;
        }

        if (token.StartsWith("backdrop-blur-[", StringComparison.Ordinal) && token.EndsWith("]", StringComparison.Ordinal))
        {
            string arb = token.Substring(14);
            if (TailwindTokenTables.TryParseArbitraryPixels(arb, out float px, out malformedReason))
            {
                d.BackdropBlurPx = px;
                d.BackdropCleared = px <= 0f;
                if (px <= 0f)
                {
                    d.ClearBackdropGlassFields();
                }
                return true;
            }

            return false;
        }

        if (token.StartsWith("backdrop-saturate-[", StringComparison.Ordinal) && token.EndsWith("]", StringComparison.Ordinal))
        {
            string inner = token.Substring(19, token.Length - 20).Trim();
            if (TryParseBackdropSaturationArbitrary(inner, out float factor, out malformedReason))
            {
                d.BackdropSaturation = factor;
                d.BackdropCleared = false;
                return true;
            }

            return false;
        }

        return false;
    }

    private static void ApplyRingSpread(StyleDelta d, float spreadPx)
    {
        d.RingSpread = spreadPx;
        d.HasRingPreset = true;
        d.RingCleared = false;
    }

    private static bool TryParseBackdropSaturationArbitrary(
        string inner,
        out float factor,
        out string? malformedReason)
    {
        factor = 1f;
        malformedReason = null;
        if (string.IsNullOrEmpty(inner))
        {
            malformedReason = "Empty arbitrary backdrop-saturate value; expected a non-negative number or percentage (e.g., backdrop-saturate-[1.5] or backdrop-saturate-[150%]).";
            return false;
        }

        bool isPercent = inner.EndsWith("%", StringComparison.Ordinal);
        string numPart = isPercent ? inner.Substring(0, inner.Length - 1).Trim() : inner;
        if (!float.TryParse(numPart, NumberStyles.Float, CultureInfo.InvariantCulture, out float raw) ||
            float.IsNaN(raw) ||
            float.IsInfinity(raw) ||
            raw < 0f)
        {
            malformedReason = $"Invalid arbitrary backdrop-saturate value '[{inner}]'; expected a non-negative finite number or percentage (e.g., backdrop-saturate-[1.5]).";
            return false;
        }

        factor = isPercent ? raw / 100f : raw;
        return true;
    }

    private static void FinalizeRingColorOnDelta(
        StyleDelta d,
        TailwindColor? baseRingColor = null,
        bool baseHasVisibleRingColor = false,
        bool earlierClearedRing = false)
    {
        if (d.HasRingPreset && !d.RingColorExplicit)
        {
            if (!baseHasVisibleRingColor)
            {
                d.RingColor = TailwindColor.FromTheme("FocusRing");
            }
            else if (earlierClearedRing)
            {
                d.RingColor = baseRingColor ?? TailwindColor.FromTheme("FocusRing");
            }
            else
            {
                d.RingColor = null;
            }
        }
    }
}
