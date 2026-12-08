using System.Globalization;

namespace Ravia.Diagnostics;

public static partial class TailwindStylePatchParser
{
    private struct EffectsAccumulator
    {
        public NodeEffectPatchMask Mask;
        public float BackdropBlurPx;
        public float BackdropSaturation;
        public float ForegroundBlurPx;
        public float RingSpreadPx;
        public ColorToken RingColor;
        public bool HasRingColor;

        public readonly bool HasAny => Mask != NodeEffectPatchMask.None;

        public readonly NodeEffectPatch Build()
        {
            bool hasSpread = (Mask & NodeEffectPatchMask.RingShadow) != 0;
            bool hasColor = (Mask & NodeEffectPatchMask.RingColor) != 0;
            ExtraShadow ringShadow = (hasSpread && RingSpreadPx > 0f) || hasColor
                ? new ExtraShadow(0f, 0f, 0f, hasSpread ? RingSpreadPx : 0f, HasRingColor ? RingColor : default)
                : default;
            return new NodeEffectPatch(
                Mask,
                backdropBlurPx: BackdropBlurPx,
                backdropSaturation: BackdropSaturation,
                backdropFallbackColor: default,
                backdropFallbackSolid: false,
                foregroundBlurPx: ForegroundBlurPx,
                ringShadow: ringShadow);
        }
    }

    private static bool TryApplyM6cEffectToken(string token, ref EffectsAccumulator effects)
    {
        switch (token)
        {
            case "ring-0":
                effects.RingSpreadPx = 0f;
                effects.HasRingColor = false;
                effects.Mask |= NodeEffectPatchMask.RingShadow | NodeEffectPatchMask.RingColor;
                return true;
            case "ring":
            case "ring-2":
                effects.RingSpreadPx = 2f;
                effects.Mask |= NodeEffectPatchMask.RingShadow;
                return true;
            case "ring-1":
                effects.RingSpreadPx = 1f;
                effects.Mask |= NodeEffectPatchMask.RingShadow;
                return true;
            case "ring-4":
                effects.RingSpreadPx = 4f;
                effects.Mask |= NodeEffectPatchMask.RingShadow;
                return true;

            case "blur-none":
                effects.ForegroundBlurPx = 0f;
                effects.Mask = (effects.Mask & ~NodeEffectPatchMask.ForegroundBlur) | NodeEffectPatchMask.ClearForegroundBlur;
                return true;
            case "blur-xs": return SetFgBlur(ref effects, 4f);
            case "blur-sm":
            case "blur": return SetFgBlur(ref effects, 8f);
            case "blur-md": return SetFgBlur(ref effects, 12f);
            case "blur-lg": return SetFgBlur(ref effects, 16f);
            case "blur-xl": return SetFgBlur(ref effects, 24f);
            case "blur-2xl": return SetFgBlur(ref effects, 40f);
            case "blur-3xl": return SetFgBlur(ref effects, 64f);

            case "backdrop-blur-none":
                effects.BackdropBlurPx = 0f;
                effects.BackdropSaturation = 1f;
                effects.Mask = (effects.Mask & ~(NodeEffectPatchMask.BackdropBlur | NodeEffectPatchMask.BackdropSaturation)) | NodeEffectPatchMask.ClearBackdrop;
                return true;
            case "backdrop-blur-xs": return SetBackdropBlur(ref effects, 4f);
            case "backdrop-blur-sm":
            case "backdrop-blur": return SetBackdropBlur(ref effects, 8f);
            case "backdrop-blur-md": return SetBackdropBlur(ref effects, 12f);
            case "backdrop-blur-lg": return SetBackdropBlur(ref effects, 16f);
            case "backdrop-blur-xl": return SetBackdropBlur(ref effects, 24f);
            case "backdrop-blur-2xl": return SetBackdropBlur(ref effects, 40f);
            case "backdrop-blur-3xl": return SetBackdropBlur(ref effects, 64f);

            case "backdrop-saturate-0": return SetBackdropSaturation(ref effects, 0f);
            case "backdrop-saturate-50": return SetBackdropSaturation(ref effects, 0.5f);
            case "backdrop-saturate-100": return SetBackdropSaturation(ref effects, 1.0f);
            case "backdrop-saturate-125": return SetBackdropSaturation(ref effects, 1.25f);
            case "backdrop-saturate-150": return SetBackdropSaturation(ref effects, 1.5f);
            case "backdrop-saturate-200": return SetBackdropSaturation(ref effects, 2.0f);
        }

        if (token.StartsWith("ring-", StringComparison.Ordinal) &&
            TryParseColorSpec(token.Substring(5), ColorUsage.Border, out ColorToken ringColor))
        {
            effects.RingColor = ringColor;
            effects.HasRingColor = true;
            effects.Mask |= NodeEffectPatchMask.RingColor;
            return true;
        }

        if (token.StartsWith("blur-[", StringComparison.Ordinal) &&
            token.EndsWith("]", StringComparison.Ordinal) &&
            TryParseBracketPx(token.Substring(5), out float fgPx) &&
            fgPx >= 0f)
        {
            return fgPx <= 0f
                ? ClearFgBlur(ref effects)
                : SetFgBlur(ref effects, fgPx);
        }

        if (token.StartsWith("backdrop-blur-[", StringComparison.Ordinal) &&
            token.EndsWith("]", StringComparison.Ordinal) &&
            TryParseBracketPx(token.Substring(14), out float bdPx) &&
            bdPx >= 0f)
        {
            if (bdPx <= 0f)
            {
                effects.BackdropBlurPx = 0f;
                effects.Mask = (effects.Mask & ~NodeEffectPatchMask.BackdropBlur) | NodeEffectPatchMask.ClearBackdrop;
                return true;
            }

            return SetBackdropBlur(ref effects, bdPx);
        }

        if (token.StartsWith("backdrop-saturate-[", StringComparison.Ordinal) &&
            token.EndsWith("]", StringComparison.Ordinal))
        {
            string inner = token.Substring(19, token.Length - 20).Trim();
            bool isPercent = inner.EndsWith("%", StringComparison.Ordinal);
            string numPart = isPercent ? inner.Substring(0, inner.Length - 1).Trim() : inner;
            if (float.TryParse(numPart, NumberStyles.Float, CultureInfo.InvariantCulture, out float raw) &&
                float.IsFinite(raw) &&
                raw >= 0f)
            {
                return SetBackdropSaturation(ref effects, isPercent ? raw / 100f : raw);
            }
        }

        return false;
    }

    private static bool ClearFgBlur(ref EffectsAccumulator effects)
    {
        effects.ForegroundBlurPx = 0f;
        effects.Mask = (effects.Mask & ~NodeEffectPatchMask.ForegroundBlur) | NodeEffectPatchMask.ClearForegroundBlur;
        return true;
    }

    private static bool SetFgBlur(ref EffectsAccumulator effects, float px)
    {
        effects.ForegroundBlurPx = px;
        effects.Mask = (effects.Mask & ~NodeEffectPatchMask.ClearForegroundBlur) | NodeEffectPatchMask.ForegroundBlur;
        return true;
    }

    private static bool SetBackdropBlur(ref EffectsAccumulator effects, float px)
    {
        effects.BackdropBlurPx = px;
        effects.Mask = (effects.Mask & ~NodeEffectPatchMask.ClearBackdrop) | NodeEffectPatchMask.BackdropBlur;
        return true;
    }

    private static bool SetBackdropSaturation(ref EffectsAccumulator effects, float factor)
    {
        effects.BackdropSaturation = factor;
        effects.Mask = (effects.Mask & ~NodeEffectPatchMask.ClearBackdrop) | NodeEffectPatchMask.BackdropSaturation;
        return true;
    }
}
