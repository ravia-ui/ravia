using System.Globalization;

namespace Ravia.Compiler.Styling;

internal static partial class TailwindParser
{
    private static readonly Dictionary<string, float> OpacityScale = new(StringComparer.Ordinal)
    {
        ["0"] = 0f,
        ["5"] = 0.05f,
        ["10"] = 0.1f,
        ["15"] = 0.15f,
        ["20"] = 0.2f,
        ["25"] = 0.25f,
        ["30"] = 0.3f,
        ["35"] = 0.35f,
        ["40"] = 0.4f,
        ["45"] = 0.45f,
        ["50"] = 0.5f,
        ["55"] = 0.55f,
        ["60"] = 0.6f,
        ["65"] = 0.65f,
        ["70"] = 0.7f,
        ["75"] = 0.75f,
        ["80"] = 0.8f,
        ["85"] = 0.85f,
        ["90"] = 0.9f,
        ["95"] = 0.95f,
        ["100"] = 1f,
    };

    private static readonly Dictionary<string, float> ScaleValues = new(StringComparer.Ordinal)
    {
        ["0"] = 0f,
        ["50"] = 0.5f,
        ["75"] = 0.75f,
        ["90"] = 0.9f,
        ["95"] = 0.95f,
        ["100"] = 1f,
        ["105"] = 1.05f,
        ["110"] = 1.1f,
        ["125"] = 1.25f,
        ["150"] = 1.5f,
    };

    private static readonly Dictionary<string, float> DurationScaleMs = new(StringComparer.Ordinal)
    {
        ["0"] = 0f,
        ["75"] = 0.075f,
        ["100"] = 0.1f,
        ["150"] = 0.15f,
        ["200"] = 0.2f,
        ["300"] = 0.3f,
        ["500"] = 0.5f,
        ["700"] = 0.7f,
        ["1000"] = 1.0f,
    };

    private static bool TryApplyMotionToken(
        string token,
        StyleDelta d,
        bool isVariant,
        out string? malformedReason)
    {
        malformedReason = null;

        // 1. Motion directives (base + conditional ternaries only; rejected under variant prefixes with RAV012).
        if (TryApplyMotionDirectiveToken(token, d, isVariant, out malformedReason) || malformedReason is not null)
        {
            return malformedReason is null;
        }

        // 2. Post-layout GPU VisualEffect tokens (allowed in base, responsive, interactive variants, and custom components).
        if (TryMatchPrefix(token, "opacity-", out string val))
        {
            if (OpacityScale.TryGetValue(val, out float op))
            {
                d.Opacity = op;
                return true;
            }

            if (TryParseArbitraryUnitless(val, 0f, 1f, "opacity in [0, 1] (e.g., opacity-[0.35])", out float arbOp, out malformedReason))
            {
                d.Opacity = arbOp;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "scale-x-", out val))
        {
            if (TryParseScaleValue(val, out float sx, out malformedReason))
            {
                d.ScaleX = sx;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "scale-y-", out val))
        {
            if (TryParseScaleValue(val, out float sy, out malformedReason))
            {
                d.ScaleY = sy;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "scale-", out val))
        {
            if (TryParseScaleValue(val, out float s, out malformedReason))
            {
                d.ScaleX = s;
                d.ScaleY = s;
                return true;
            }

            return false;
        }

        if (token.StartsWith("--translate-x-", StringComparison.Ordinal) ||
            token.StartsWith("--translate-y-", StringComparison.Ordinal))
        {
            malformedReason = "double-negated translate utility is not allowed";
            return false;
        }

        if (TryMatchPrefix(token, "-translate-x-", out val))
        {
            if (TryParseNegatedTranslate(val, out float tx, out malformedReason))
            {
                d.TranslateX = tx;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "-translate-y-", out val))
        {
            if (TryParseNegatedTranslate(val, out float ty, out malformedReason))
            {
                d.TranslateY = ty;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "translate-x-", out val))
        {
            if (TailwindTokenTables.TryParseSpacingValue(val, out float tx, out malformedReason, allowNegative: true))
            {
                d.TranslateX = tx;
                return true;
            }

            return false;
        }

        if (TryMatchPrefix(token, "translate-y-", out val))
        {
            if (TailwindTokenTables.TryParseSpacingValue(val, out float ty, out malformedReason, allowNegative: true))
            {
                d.TranslateY = ty;
                return true;
            }

            return false;
        }

        switch (token)
        {
            case "origin-center": d.OriginX = 0.5f; d.OriginY = 0.5f; return true;
            case "origin-top": d.OriginX = 0.5f; d.OriginY = 0f; return true;
            case "origin-top-right": d.OriginX = 1f; d.OriginY = 0f; return true;
            case "origin-right": d.OriginX = 1f; d.OriginY = 0.5f; return true;
            case "origin-bottom-right": d.OriginX = 1f; d.OriginY = 1f; return true;
            case "origin-bottom": d.OriginX = 0.5f; d.OriginY = 1f; return true;
            case "origin-bottom-left": d.OriginX = 0f; d.OriginY = 1f; return true;
            case "origin-left": d.OriginX = 0f; d.OriginY = 0.5f; return true;
            case "origin-top-left": d.OriginX = 0f; d.OriginY = 0f; return true;
        }

        return false;
    }

    private static bool TryApplyMotionDirectiveToken(
        string token,
        StyleDelta d,
        bool isVariant,
        out string? malformedReason)
    {
        malformedReason = null;
        const string VariantRejection =
            "motion directives ('transition*', 'duration-*', 'ease-*', 'animate-*') cannot be scoped under responsive or state variant prefixes; place them in the base Class or a conditional ternary instead";

        switch (token)
        {
            case "transition":
                if (isVariant) { malformedReason = VariantRejection; return false; }
                d.TransitionPropertyMask = (ushort)((d.TransitionPropertyMask ?? 0) | 0x0Fu);
                return true;
            case "transition-none":
                if (isVariant) { malformedReason = VariantRejection; return false; }
                d.TransitionPropertyMask = 0;
                d.TransitionPropertyReset = true;
                return true;
            case "transition-all":
                if (isVariant) { malformedReason = VariantRejection; return false; }
                d.TransitionPropertyMask = (ushort)((d.TransitionPropertyMask ?? 0) | 0x1Fu);
                return true;
            case "transition-colors":
                if (isVariant) { malformedReason = VariantRejection; return false; }
                d.TransitionPropertyMask = (ushort)((d.TransitionPropertyMask ?? 0) | 0x01u);
                return true;
            case "transition-opacity":
                if (isVariant) { malformedReason = VariantRejection; return false; }
                d.TransitionPropertyMask = (ushort)((d.TransitionPropertyMask ?? 0) | 0x02u);
                return true;
            case "transition-transform":
                if (isVariant) { malformedReason = VariantRejection; return false; }
                d.TransitionPropertyMask = (ushort)((d.TransitionPropertyMask ?? 0) | 0x04u);
                return true;
            case "transition-shadow":
                if (isVariant) { malformedReason = VariantRejection; return false; }
                d.TransitionPropertyMask = (ushort)((d.TransitionPropertyMask ?? 0) | 0x08u);
                return true;
            case "transition-layout":
                if (isVariant) { malformedReason = VariantRejection; return false; }
                d.TransitionPropertyMask = (ushort)((d.TransitionPropertyMask ?? 0) | 0x20u);
                return true;

            case "ease-linear":
                if (isVariant) { malformedReason = VariantRejection; return false; }
                d.TransitionEasing = "Linear";
                d.TransitionUseSpring = false;
                d.TransitionHasExplicitTiming = true;
                return true;
            case "ease-in":
                if (isVariant) { malformedReason = VariantRejection; return false; }
                d.TransitionEasing = "EaseIn";
                d.TransitionUseSpring = false;
                d.TransitionHasExplicitTiming = true;
                return true;
            case "ease-out":
                if (isVariant) { malformedReason = VariantRejection; return false; }
                d.TransitionEasing = "EaseOut";
                d.TransitionUseSpring = false;
                d.TransitionHasExplicitTiming = true;
                return true;
            case "ease-in-out":
                if (isVariant) { malformedReason = VariantRejection; return false; }
                d.TransitionEasing = "EaseInOut";
                d.TransitionUseSpring = false;
                d.TransitionHasExplicitTiming = true;
                return true;
            case "ease-spring":
                if (isVariant) { malformedReason = VariantRejection; return false; }
                d.TransitionEasing = "EaseInOut";
                d.TransitionUseSpring = true;
                return true;

            case "animate-none":
                if (isVariant) { malformedReason = VariantRejection; return false; }
                d.PresetAnimation = "None";
                d.ClearShimmerFields();
                return true;
            case "animate-spin":
                if (isVariant) { malformedReason = VariantRejection; return false; }
                d.PresetAnimation = "Spin";
                return true;
            case "animate-pulse":
                if (isVariant) { malformedReason = VariantRejection; return false; }
                d.PresetAnimation = "Pulse";
                return true;
            case "animate-bounce":
                if (isVariant) { malformedReason = VariantRejection; return false; }
                d.PresetAnimation = "Bounce";
                return true;
            case "animate-ping":
                if (isVariant) { malformedReason = VariantRejection; return false; }
                d.PresetAnimation = "Ping";
                return true;
        }

        if (TryMatchPrefix(token, "duration-", out string durVal))
        {
            if (DurationScaleMs.TryGetValue(durVal, out float durSec))
            {
                if (isVariant)
                {
                    malformedReason = VariantRejection;
                    return false;
                }

                d.TransitionDurationSeconds = durSec;
                d.TransitionHasExplicitTiming = true;
                return true;
            }

            if (durVal.StartsWith("[", StringComparison.Ordinal) && durVal.EndsWith("]", StringComparison.Ordinal))
            {
                if (TryParseArbitraryDurationSeconds(durVal, out float arbSec, out malformedReason))
                {
                    if (isVariant)
                    {
                        malformedReason = VariantRejection;
                        return false;
                    }

                    d.TransitionDurationSeconds = arbSec;
                    d.TransitionHasExplicitTiming = true;
                    return true;
                }

                return false;
            }
        }

        return false;
    }

    private static bool TryParseScaleValue(string val, out float scale, out string? malformedReason)
    {
        malformedReason = null;
        if (ScaleValues.TryGetValue(val, out scale))
        {
            return true;
        }

        return TryParseArbitraryUnitless(val, -1000f, 1000f, "finite scale factor (e.g., scale-[1.03] or scale-[-1])", out scale, out malformedReason);
    }

    private static bool TryParseNegatedTranslate(string val, out float pixels, out string? malformedReason)
    {
        pixels = 0f;
        malformedReason = null;

        if (val.StartsWith("[-", StringComparison.Ordinal) && val.EndsWith("]", StringComparison.Ordinal))
        {
            malformedReason = "double-negated arbitrary translate value is not allowed; use 'translate-x-[-12px]' or '-translate-x-[12px]'";
            return false;
        }

        if (TailwindTokenTables.TryParseSpacingValue(val, out float positivePx, out malformedReason, allowNegative: false))
        {
            pixels = -positivePx;
            return true;
        }

        return false;
    }

    private static bool TryParseArbitraryUnitless(
        string bracketed,
        float min,
        float max,
        string expectedDescription,
        out float value,
        out string? malformedReason)
    {
        value = 0f;
        malformedReason = null;
        if (!bracketed.StartsWith("[", StringComparison.Ordinal) || !bracketed.EndsWith("]", StringComparison.Ordinal))
        {
            return false;
        }

        string inner = bracketed.Substring(1, bracketed.Length - 2);
        if (!float.TryParse(inner, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
            float.IsNaN(value) || float.IsInfinity(value) ||
            value < min || value > max)
        {
            malformedReason = $"expected {expectedDescription} inside '{bracketed}'";
            return false;
        }

        return true;
    }

    private static bool TryParseArbitraryDurationSeconds(
        string bracketed,
        out float seconds,
        out string? malformedReason)
    {
        seconds = 0f;
        malformedReason = null;
        string inner = bracketed.Substring(1, bracketed.Length - 2);
        if (!inner.EndsWith("ms", StringComparison.Ordinal))
        {
            malformedReason = $"arbitrary duration '{bracketed}' must end with 'ms' (e.g., duration-[250ms])";
            return false;
        }

        string num = inner.Substring(0, inner.Length - 2);
        if (!float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out float ms) ||
            float.IsNaN(ms) || float.IsInfinity(ms) || ms < 0f)
        {
            malformedReason = $"expected non-negative millisecond duration inside '{bracketed}'";
            return false;
        }

        seconds = ms / 1000f;
        return true;
    }
}
