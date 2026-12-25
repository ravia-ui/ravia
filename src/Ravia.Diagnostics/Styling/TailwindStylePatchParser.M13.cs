using System.Globalization;

namespace Ravia.Diagnostics;

public static partial class TailwindStylePatchParser
{
    private const float MaxGlassBevelPx = 128f;
    private const float MinFlutedFrequency = 1f;
    private const float MaxFlutedFrequency = 256f;
    private const float MaxShimmerSpeed = 10f;
    private const float MaxRingGlowRadiusPx = 64f;
    private const float DefaultShimmerAngleRad = 0.45f;
    private const uint DefaultShimmerColorRgba8 = 0xFFFFFF44u;

    private static readonly GpuFxFlags LiquidGlassDefaultFlags =
        GpuFxFlags.ChromaticDispersion | GpuFxFlags.FresnelRim | GpuFxFlags.ThemeAwareFallback;

    private static readonly GpuFxFlags FlutedGlassDefaultFlags =
        GpuFxFlags.FresnelRim | GpuFxFlags.ThemeAwareFallback;

    private static bool TryApplyM13FxToken(string token, ref NodeFxPatch fxPatch)
    {
        if (string.Equals(token, "backdrop-glass", StringComparison.Ordinal) ||
            token.StartsWith("backdrop-glass-", StringComparison.Ordinal))
        {
            return TryApplyLiquidGlassDiagToken(token, ref fxPatch);
        }

        if (string.Equals(token, "backdrop-fluted", StringComparison.Ordinal) ||
            token.StartsWith("backdrop-fluted-", StringComparison.Ordinal))
        {
            return TryApplyFlutedGlassDiagToken(token, ref fxPatch);
        }

        if (string.Equals(token, "shadow-inner", StringComparison.Ordinal) ||
            token.StartsWith("shadow-inner-", StringComparison.Ordinal))
        {
            return TryApplyInnerShadowDiagToken(token, ref fxPatch);
        }

        if (string.Equals(token, "bg-dither", StringComparison.Ordinal))
        {
            var delta = new NodeFxPatch(NodeFxPatchMask.Dither);
            fxPatch = NodeFxPatch.Merge(in fxPatch, in delta);
            return true;
        }

        if (string.Equals(token, "bg-dither-none", StringComparison.Ordinal))
        {
            var delta = new NodeFxPatch(NodeFxPatchMask.ClearDither);
            fxPatch = NodeFxPatch.Merge(in fxPatch, in delta);
            return true;
        }

        if (string.Equals(token, "bg-grain", StringComparison.Ordinal) ||
            token.StartsWith("bg-grain-", StringComparison.Ordinal))
        {
            return TryApplyGrainDiagToken(token, ref fxPatch);
        }

        if (string.Equals(token, "animate-shimmer", StringComparison.Ordinal) ||
            token.StartsWith("animate-shimmer-", StringComparison.Ordinal))
        {
            return TryApplyShimmerPresetDiagToken(token, ref fxPatch);
        }

        if (token.StartsWith("shimmer-", StringComparison.Ordinal))
        {
            return TryApplyShimmerColorDiagToken(token, ref fxPatch);
        }

        if (string.Equals(token, "ring-glow", StringComparison.Ordinal) ||
            token.StartsWith("ring-glow-", StringComparison.Ordinal))
        {
            return TryApplyRingGlowDiagToken(token, ref fxPatch);
        }

        return false;
    }

    private static bool TryApplyLiquidGlassDiagToken(string token, ref NodeFxPatch fxPatch)
    {
        switch (token)
        {
            case "backdrop-glass-none":
                return MergeClearGlass(ref fxPatch);
            case "backdrop-glass-sm":
                return MergeLiquidGlass(ref fxPatch, 10f, 0.22f, 0.06f, 0.30f);
            case "backdrop-glass":
            case "backdrop-glass-md":
                return MergeLiquidGlass(ref fxPatch, 14f, 0.35f, 0.12f, 0.45f);
            case "backdrop-glass-lg":
                return MergeLiquidGlass(ref fxPatch, 20f, 0.50f, 0.18f, 0.65f);
            case "backdrop-glass-xl":
                return MergeLiquidGlass(ref fxPatch, 28f, 0.68f, 0.24f, 0.85f);
        }

        if (token.StartsWith("backdrop-glass-[", StringComparison.Ordinal) &&
            token.EndsWith("]", StringComparison.Ordinal) &&
            TryParseBracketPx(token.Substring("backdrop-glass-".Length), out float bevelPx) &&
            bevelPx >= 0f &&
            bevelPx <= MaxGlassBevelPx)
        {
            return bevelPx <= 0f
                ? MergeClearGlass(ref fxPatch)
                : MergeLiquidGlass(ref fxPatch, bevelPx, 0.35f, 0.12f, 0.45f);
        }

        return false;
    }

    private static bool TryApplyFlutedGlassDiagToken(string token, ref NodeFxPatch fxPatch)
    {
        switch (token)
        {
            case "backdrop-fluted-none":
                return MergeClearGlass(ref fxPatch);
            case "backdrop-fluted-sm":
                return MergeFlutedGlass(ref fxPatch, 16f, 0.18f, 0f, 0.20f);
            case "backdrop-fluted":
            case "backdrop-fluted-md":
                return MergeFlutedGlass(ref fxPatch, 24f, 0.25f, 0f, 0.25f);
            case "backdrop-fluted-lg":
                return MergeFlutedGlass(ref fxPatch, 36f, 0.35f, 0f, 0.35f);
            case "backdrop-fluted-h":
                return MergeFlutedGlass(ref fxPatch, 24f, 0.25f, (float)(Math.PI * 0.5), 0.25f);
        }

        if (token.StartsWith("backdrop-fluted-[", StringComparison.Ordinal) &&
            token.EndsWith("]", StringComparison.Ordinal) &&
            TryParseBracketBoundedFloat(token.Substring("backdrop-fluted-".Length), MinFlutedFrequency, MaxFlutedFrequency, out float freq))
        {
            return MergeFlutedGlass(ref fxPatch, freq, 0.25f, 0f, 0.25f);
        }

        return false;
    }

    private static bool TryApplyInnerShadowDiagToken(string token, ref NodeFxPatch fxPatch)
    {
        switch (token)
        {
            case "shadow-inner-none":
                {
                    var delta = new NodeFxPatch(NodeFxPatchMask.ClearInnerShadow);
                    fxPatch = NodeFxPatch.Merge(in fxPatch, in delta);
                    return true;
                }
            case "shadow-inner-sm":
                return MergeInnerShadowPreset(ref fxPatch, 0f, 1f, 3f, 0f);
            case "shadow-inner":
                return MergeInnerShadowPreset(ref fxPatch, 0f, 2f, 6f, 0f);
            case "shadow-inner-md":
                return MergeInnerShadowPreset(ref fxPatch, 0f, 3f, 10f, 0f);
            case "shadow-inner-lg":
                return MergeInnerShadowPreset(ref fxPatch, 0f, 5f, 16f, 1f);
        }

        if (token.StartsWith("shadow-inner-", StringComparison.Ordinal) &&
            TryParseColorSpec(token.Substring("shadow-inner-".Length), ColorUsage.Border, out ColorToken color))
        {
            var delta = new NodeFxPatch(
                NodeFxPatchMask.InnerShadowColor,
                innerShadow: new InnerShadow(0f, 0f, 0f, 0f, color));
            fxPatch = NodeFxPatch.Merge(in fxPatch, in delta);
            return true;
        }

        return false;
    }

    private static bool TryApplyGrainDiagToken(string token, ref NodeFxPatch fxPatch)
    {
        switch (token)
        {
            case "bg-grain-none":
                return MergeClearGrain(ref fxPatch);
            case "bg-grain-sm":
                return MergeGrain(ref fxPatch, 0.03f);
            case "bg-grain":
                return MergeGrain(ref fxPatch, 0.06f);
            case "bg-grain-md":
                return MergeGrain(ref fxPatch, 0.08f);
            case "bg-grain-lg":
                return MergeGrain(ref fxPatch, 0.14f);
        }

        if (token.StartsWith("bg-grain-[", StringComparison.Ordinal) &&
            token.EndsWith("]", StringComparison.Ordinal) &&
            TryParseBracketBoundedFloat(token.Substring("bg-grain-".Length), 0f, 1f, out float val))
        {
            return val <= 1e-4f ? MergeClearGrain(ref fxPatch) : MergeGrain(ref fxPatch, val);
        }

        return false;
    }

    private static bool TryApplyShimmerPresetDiagToken(string token, ref NodeFxPatch fxPatch)
    {
        switch (token)
        {
            case "animate-shimmer-none":
                {
                    var delta = new NodeFxPatch(NodeFxPatchMask.ClearShimmer);
                    fxPatch = NodeFxPatch.Merge(in fxPatch, in delta);
                    return true;
                }
            case "animate-shimmer-slow":
                return MergeShimmerPreset(ref fxPatch, 0.5f);
            case "animate-shimmer":
                return MergeShimmerPreset(ref fxPatch, 1.0f);
            case "animate-shimmer-fast":
                return MergeShimmerPreset(ref fxPatch, 2.0f);
        }

        if (token.StartsWith("animate-shimmer-[", StringComparison.Ordinal) &&
            token.EndsWith("]", StringComparison.Ordinal) &&
            TryParseBracketBoundedFloat(token.Substring("animate-shimmer-".Length), 0f, MaxShimmerSpeed, out float speed))
        {
            if (speed <= 0f)
            {
                var delta = new NodeFxPatch(NodeFxPatchMask.ClearShimmer);
                fxPatch = NodeFxPatch.Merge(in fxPatch, in delta);
                return true;
            }

            return MergeShimmerPreset(ref fxPatch, speed);
        }

        return false;
    }

    private static bool TryApplyShimmerColorDiagToken(string token, ref NodeFxPatch fxPatch)
    {
        if (TryParseColorSpec(token.Substring("shimmer-".Length), ColorUsage.Background, out ColorToken color))
        {
            var delta = new NodeFxPatch(NodeFxPatchMask.ShimmerColor, shimmerColor: color);
            fxPatch = NodeFxPatch.Merge(in fxPatch, in delta);
            return true;
        }

        return false;
    }

    private static bool TryApplyRingGlowDiagToken(string token, ref NodeFxPatch fxPatch)
    {
        switch (token)
        {
            case "ring-glow-none":
                {
                    var delta = new NodeFxPatch(NodeFxPatchMask.ClearRingGlow);
                    fxPatch = NodeFxPatch.Merge(in fxPatch, in delta);
                    return true;
                }
            case "ring-glow-sm":
                return MergeRingGlowPreset(ref fxPatch, 4f, 0.75f);
            case "ring-glow":
            case "ring-glow-md":
                return MergeRingGlowPreset(ref fxPatch, 8f, 1.0f);
            case "ring-glow-lg":
                return MergeRingGlowPreset(ref fxPatch, 14f, 1.35f);
            case "ring-glow-xl":
                return MergeRingGlowPreset(ref fxPatch, 20f, 1.75f);
        }

        if (token.StartsWith("ring-glow-[", StringComparison.Ordinal) &&
            token.EndsWith("]", StringComparison.Ordinal))
        {
            string bracketed = token.Substring("ring-glow-".Length);
            if (!bracketed.StartsWith("[#", StringComparison.Ordinal) &&
                TryParseBracketPx(bracketed, out float radiusPx) &&
                radiusPx >= 0f &&
                radiusPx <= MaxRingGlowRadiusPx)
            {
                if (radiusPx <= 0f)
                {
                    var clearDelta = new NodeFxPatch(NodeFxPatchMask.ClearRingGlow);
                    fxPatch = NodeFxPatch.Merge(in fxPatch, in clearDelta);
                    return true;
                }

                return MergeRingGlowPreset(ref fxPatch, radiusPx, 1.0f);
            }
        }

        if (token.StartsWith("ring-glow-", StringComparison.Ordinal) &&
            TryParseColorSpec(token.Substring("ring-glow-".Length), ColorUsage.Border, out ColorToken color))
        {
            var delta = new NodeFxPatch(NodeFxPatchMask.RingGlowColor, ringGlowColor: color);
            fxPatch = NodeFxPatch.Merge(in fxPatch, in delta);
            return true;
        }

        return false;
    }

    private static bool MergeClearGlass(ref NodeFxPatch fxPatch)
    {
        var delta = new NodeFxPatch(NodeFxPatchMask.ClearBackdropGlass);
        fxPatch = NodeFxPatch.Merge(in fxPatch, in delta);
        return true;
    }

    private static bool MergeLiquidGlass(ref NodeFxPatch fxPatch, float bevelPx, float refraction, float dispersion, float fresnel)
    {
        var delta = new NodeFxPatch(
            NodeFxPatchMask.BackdropGlass,
            backdropFxKind: GpuFxKind.LiquidGlass,
            backdropFxFlags: LiquidGlassDefaultFlags,
            glassParam0: bevelPx,
            glassParam1: refraction,
            glassParam2: dispersion,
            glassParam3: fresnel);
        fxPatch = NodeFxPatch.Merge(in fxPatch, in delta);
        return true;
    }

    private static bool MergeFlutedGlass(ref NodeFxPatch fxPatch, float freq, float amp, float angleRad, float fresnel)
    {
        var delta = new NodeFxPatch(
            NodeFxPatchMask.BackdropGlass,
            backdropFxKind: GpuFxKind.FlutedGlass,
            backdropFxFlags: FlutedGlassDefaultFlags,
            glassParam0: freq,
            glassParam1: amp,
            glassParam2: angleRad,
            glassParam3: fresnel);
        fxPatch = NodeFxPatch.Merge(in fxPatch, in delta);
        return true;
    }

    private static bool MergeInnerShadowPreset(ref NodeFxPatch fxPatch, float ox, float oy, float blur, float spread)
    {
        var delta = new NodeFxPatch(
            NodeFxPatchMask.InnerShadow | NodeFxPatchMask.InnerShadowColorFallback,
            innerShadow: new InnerShadow(ox, oy, blur, spread, ColorToken.FromTheme(ThemeColorId.Shadow)));
        fxPatch = NodeFxPatch.Merge(in fxPatch, in delta);
        return true;
    }

    private static bool MergeClearGrain(ref NodeFxPatch fxPatch)
    {
        var delta = new NodeFxPatch(NodeFxPatchMask.ClearGrain);
        fxPatch = NodeFxPatch.Merge(in fxPatch, in delta);
        return true;
    }

    private static bool MergeGrain(ref NodeFxPatch fxPatch, float intensity)
    {
        var delta = new NodeFxPatch(NodeFxPatchMask.Grain, grainIntensity: intensity);
        fxPatch = NodeFxPatch.Merge(in fxPatch, in delta);
        return true;
    }

    private static bool MergeShimmerPreset(ref NodeFxPatch fxPatch, float speed)
    {
        var delta = new NodeFxPatch(
            NodeFxPatchMask.Shimmer | NodeFxPatchMask.ShimmerColorFallback,
            shimmerSpeed: speed,
            shimmerAngleRad: DefaultShimmerAngleRad,
            shimmerColor: ColorToken.FromHexRgba(DefaultShimmerColorRgba8));
        fxPatch = NodeFxPatch.Merge(in fxPatch, in delta);
        return true;
    }

    private static bool MergeRingGlowPreset(ref NodeFxPatch fxPatch, float radiusPx, float intensity)
    {
        var delta = new NodeFxPatch(
            NodeFxPatchMask.RingGlow | NodeFxPatchMask.RingGlowColorFallback,
            ringGlowRadiusPx: radiusPx,
            ringGlowIntensity: intensity,
            ringGlowColor: ColorToken.FromTheme(ThemeColorId.FocusRing));
        fxPatch = NodeFxPatch.Merge(in fxPatch, in delta);
        return true;
    }

    private static bool TryParseBracketBoundedFloat(string bracketed, float min, float max, out float result)
    {
        result = 0f;
        if (bracketed.Length < 3 || bracketed[0] != '[' || bracketed[^1] != ']')
        {
            return false;
        }

        string inner = bracketed.Substring(1, bracketed.Length - 2).Trim();
        if (!float.TryParse(inner, NumberStyles.Float, CultureInfo.InvariantCulture, out float raw) ||
            !float.IsFinite(raw) ||
            raw < min ||
            raw > max)
        {
            return false;
        }

        result = raw;
        return true;
    }
}
