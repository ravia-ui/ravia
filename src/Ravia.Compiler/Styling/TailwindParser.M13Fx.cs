using System.Globalization;

namespace Ravia.Compiler.Styling;

internal static partial class TailwindParser
{
    internal const ushort GpuFxFlagChromaticDispersion = 1 << 3;
    internal const ushort GpuFxFlagFresnelRim = 1 << 4;
    internal const ushort GpuFxFlagThemeAwareFallback = 1 << 5;
    internal const ushort LiquidGlassDefaultFlags = GpuFxFlagChromaticDispersion | GpuFxFlagFresnelRim | GpuFxFlagThemeAwareFallback;
    internal const ushort FlutedGlassDefaultFlags = GpuFxFlagFresnelRim | GpuFxFlagThemeAwareFallback;
    internal const uint DefaultShimmerColorRgba8 = 0xFFFFFF44u;
    internal const float DefaultShimmerAngleRad = 0.45f;

    private const float MaxGlassBevelPx = 128f;
    private const float MinFlutedFrequency = 1f;
    private const float MaxFlutedFrequency = 256f;
    private const float MaxShimmerSpeed = 10f;
    private const float MaxRingGlowRadiusPx = 64f;

    private static bool TryApplyM13FxToken(
        string token,
        StyleDelta d,
        CustomThemeModel customTheme,
        out string? fxErrorReason)
    {
        fxErrorReason = null;

        // 1. Liquid Glass: backdrop-glass*
        if (string.Equals(token, "backdrop-glass", StringComparison.Ordinal) ||
            token.StartsWith("backdrop-glass-", StringComparison.Ordinal))
        {
            return TryApplyLiquidGlassToken(token, d, out fxErrorReason);
        }

        // 2. Fluted Glass: backdrop-fluted*
        if (string.Equals(token, "backdrop-fluted", StringComparison.Ordinal) ||
            token.StartsWith("backdrop-fluted-", StringComparison.Ordinal))
        {
            return TryApplyFlutedGlassToken(token, d, out fxErrorReason);
        }

        // 3. Analytic Gaussian Inner Shadow: shadow-inner*
        if (string.Equals(token, "shadow-inner", StringComparison.Ordinal) ||
            token.StartsWith("shadow-inner-", StringComparison.Ordinal))
        {
            return TryApplyInnerShadowToken(token, d, customTheme, out fxErrorReason);
        }

        // 4. Anti-banding IGN Dither: bg-dither*
        if (string.Equals(token, "bg-dither", StringComparison.Ordinal))
        {
            d.DitherEnabled = true;
            return true;
        }

        if (string.Equals(token, "bg-dither-none", StringComparison.Ordinal))
        {
            d.DitherEnabled = false;
            return true;
        }

        // 5. Procedural Film Grain: bg-grain*
        if (string.Equals(token, "bg-grain", StringComparison.Ordinal) ||
            token.StartsWith("bg-grain-", StringComparison.Ordinal))
        {
            return TryApplyGrainToken(token, d, out fxErrorReason);
        }

        // 6. Specular Shimmer: animate-shimmer* & shimmer-<color>
        if (string.Equals(token, "animate-shimmer", StringComparison.Ordinal) ||
            token.StartsWith("animate-shimmer-", StringComparison.Ordinal))
        {
            return TryApplyShimmerPresetToken(token, d, out fxErrorReason);
        }

        if (token.StartsWith("shimmer-", StringComparison.Ordinal))
        {
            return TryApplyShimmerColorToken(token, d, customTheme, out fxErrorReason);
        }

        // 7. Outer SDF Ring Glow: ring-glow*
        if (string.Equals(token, "ring-glow", StringComparison.Ordinal) ||
            token.StartsWith("ring-glow-", StringComparison.Ordinal))
        {
            return TryApplyRingGlowToken(token, d, customTheme, out fxErrorReason);
        }

        return false;
    }

    private static bool TryApplyLiquidGlassToken(string token, StyleDelta d, out string? fxErrorReason)
    {
        fxErrorReason = null;
        switch (token)
        {
            case "backdrop-glass-none":
                d.ClearBackdropGlassFields();
                return true;
            case "backdrop-glass-sm":
                return TrySetLiquidGlass(d, 10f, 0.22f, 0.06f, 0.30f, out fxErrorReason);
            case "backdrop-glass":
            case "backdrop-glass-md":
                return TrySetLiquidGlass(d, 14f, 0.35f, 0.12f, 0.45f, out fxErrorReason);
            case "backdrop-glass-lg":
                return TrySetLiquidGlass(d, 20f, 0.50f, 0.18f, 0.65f, out fxErrorReason);
            case "backdrop-glass-xl":
                return TrySetLiquidGlass(d, 28f, 0.68f, 0.24f, 0.85f, out fxErrorReason);
        }

        if (token.StartsWith("backdrop-glass-[", StringComparison.Ordinal) && token.EndsWith("]", StringComparison.Ordinal))
        {
            string bracketed = token.Substring("backdrop-glass-".Length);
            if (!TailwindTokenTables.TryParseArbitraryPixels(bracketed, out float bevelPx, out string? pxErr))
            {
                fxErrorReason = pxErr ?? $"expected bevel pixel width in [0px, 128px] inside '{bracketed}'";
                return false;
            }

            if (bevelPx > MaxGlassBevelPx)
            {
                fxErrorReason = $"arbitrary liquid glass bevel '{bracketed}' must be between 0px and 128px";
                return false;
            }

            if (bevelPx <= 0f)
            {
                d.ClearBackdropGlassFields();
                return true;
            }

            return TrySetLiquidGlass(d, bevelPx, 0.35f, 0.12f, 0.45f, out fxErrorReason);
        }

        return false;
    }

    private static bool TrySetLiquidGlass(
        StyleDelta d,
        float bevelPx,
        float refraction,
        float dispersion,
        float fresnel,
        out string? fxErrorReason)
    {
        if (string.Equals(d.BackdropFxKind, "FlutedGlass", StringComparison.Ordinal))
        {
            fxErrorReason = "cannot combine 'backdrop-glass*' and 'backdrop-fluted*' in the same style bucket; override across responsive or interactive variants instead";
            return false;
        }

        fxErrorReason = null;
        d.BackdropFxKind = "LiquidGlass";
        d.BackdropFxFlags = LiquidGlassDefaultFlags;
        d.GlassParam0 = bevelPx;
        d.GlassParam1 = refraction;
        d.GlassParam2 = dispersion;
        d.GlassParam3 = fresnel;
        d.BackdropGlassCleared = false;
        return true;
    }

    private static bool TryApplyFlutedGlassToken(string token, StyleDelta d, out string? fxErrorReason)
    {
        fxErrorReason = null;
        switch (token)
        {
            case "backdrop-fluted-none":
                d.ClearBackdropGlassFields();
                return true;
            case "backdrop-fluted-sm":
                return TrySetFlutedGlass(d, 16f, 0.18f, 0f, 0.20f, out fxErrorReason);
            case "backdrop-fluted":
            case "backdrop-fluted-md":
                return TrySetFlutedGlass(d, 24f, 0.25f, 0f, 0.25f, out fxErrorReason);
            case "backdrop-fluted-lg":
                return TrySetFlutedGlass(d, 36f, 0.35f, 0f, 0.35f, out fxErrorReason);
            case "backdrop-fluted-h":
                return TrySetFlutedGlass(d, 24f, 0.25f, (float)(Math.PI * 0.5), 0.25f, out fxErrorReason);
        }

        if (token.StartsWith("backdrop-fluted-[", StringComparison.Ordinal) && token.EndsWith("]", StringComparison.Ordinal))
        {
            string bracketed = token.Substring("backdrop-fluted-".Length);
            if (!TryParseBoundedFloat(bracketed, MinFlutedFrequency, MaxFlutedFrequency, "fluted glass frequency in [1, 256] (e.g., backdrop-fluted-[32])", out float freq, out fxErrorReason))
            {
                return false;
            }

            return TrySetFlutedGlass(d, freq, 0.25f, 0f, 0.25f, out fxErrorReason);
        }

        return false;
    }

    private static bool TrySetFlutedGlass(
        StyleDelta d,
        float frequency,
        float amplitude,
        float angleRad,
        float fresnel,
        out string? fxErrorReason)
    {
        if (string.Equals(d.BackdropFxKind, "LiquidGlass", StringComparison.Ordinal))
        {
            fxErrorReason = "cannot combine 'backdrop-glass*' and 'backdrop-fluted*' in the same style bucket; override across responsive or interactive variants instead";
            return false;
        }

        fxErrorReason = null;
        d.BackdropFxKind = "FlutedGlass";
        d.BackdropFxFlags = FlutedGlassDefaultFlags;
        d.GlassParam0 = frequency;
        d.GlassParam1 = amplitude;
        d.GlassParam2 = angleRad;
        d.GlassParam3 = fresnel;
        d.BackdropGlassCleared = false;
        return true;
    }

    private static bool TryApplyInnerShadowToken(
        string token,
        StyleDelta d,
        CustomThemeModel customTheme,
        out string? fxErrorReason)
    {
        fxErrorReason = null;
        switch (token)
        {
            case "shadow-inner-none":
                d.ClearInnerShadowFields();
                return true;
            case "shadow-inner-sm":
                SetInnerShadowPreset(d, 0f, 1f, 3f, 0f);
                return true;
            case "shadow-inner":
                SetInnerShadowPreset(d, 0f, 2f, 6f, 0f);
                return true;
            case "shadow-inner-md":
                SetInnerShadowPreset(d, 0f, 3f, 10f, 0f);
                return true;
            case "shadow-inner-lg":
                SetInnerShadowPreset(d, 0f, 5f, 16f, 1f);
                return true;
        }

        if (token.StartsWith("shadow-inner-", StringComparison.Ordinal))
        {
            string val = token.Substring("shadow-inner-".Length);
            if (TailwindColorTable.TryParseColor(val, ColorChannelKind.Shadow, out TailwindColor color, out string? colorErr, customTheme))
            {
                d.InnerShadowColor = color;
                d.InnerShadowColorExplicit = true;
                d.InnerShadowCleared = false;
                return true;
            }

            if (colorErr is not null)
            {
                fxErrorReason = colorErr;
            }
        }

        return false;
    }

    private static void SetInnerShadowPreset(StyleDelta d, float ox, float oy, float blur, float spread)
    {
        d.InnerShadowOffsetX = ox;
        d.InnerShadowOffsetY = oy;
        d.InnerShadowBlur = blur;
        d.InnerShadowSpread = spread;
        d.HasInnerShadowPreset = true;
        d.InnerShadowCleared = false;
    }

    private static bool TryApplyGrainToken(string token, StyleDelta d, out string? fxErrorReason)
    {
        fxErrorReason = null;
        switch (token)
        {
            case "bg-grain-none":
                d.GrainIntensity = null;
                d.GrainCleared = true;
                return true;
            case "bg-grain-sm":
                d.GrainIntensity = 0.03f;
                d.GrainCleared = false;
                return true;
            case "bg-grain":
                d.GrainIntensity = 0.06f;
                d.GrainCleared = false;
                return true;
            case "bg-grain-md":
                d.GrainIntensity = 0.08f;
                d.GrainCleared = false;
                return true;
            case "bg-grain-lg":
                d.GrainIntensity = 0.14f;
                d.GrainCleared = false;
                return true;
        }

        if (token.StartsWith("bg-grain-[", StringComparison.Ordinal) && token.EndsWith("]", StringComparison.Ordinal))
        {
            string bracketed = token.Substring("bg-grain-".Length);
            if (!TryParseBoundedFloat(bracketed, 0f, 1f, "film grain intensity in [0, 1] (e.g., bg-grain-[0.08])", out float val, out fxErrorReason))
            {
                return false;
            }

            if (val <= 1e-4f)
            {
                d.GrainIntensity = null;
                d.GrainCleared = true;
            }
            else
            {
                d.GrainIntensity = val;
                d.GrainCleared = false;
            }

            return true;
        }

        return false;
    }

    private static bool TryApplyShimmerPresetToken(string token, StyleDelta d, out string? fxErrorReason)
    {
        fxErrorReason = null;
        switch (token)
        {
            case "animate-shimmer-none":
                d.ClearShimmerFields();
                return true;
            case "animate-shimmer-slow":
                SetShimmerPreset(d, 0.5f, DefaultShimmerAngleRad);
                return true;
            case "animate-shimmer":
                SetShimmerPreset(d, 1.0f, DefaultShimmerAngleRad);
                return true;
            case "animate-shimmer-fast":
                SetShimmerPreset(d, 2.0f, DefaultShimmerAngleRad);
                return true;
        }

        if (token.StartsWith("animate-shimmer-[", StringComparison.Ordinal) && token.EndsWith("]", StringComparison.Ordinal))
        {
            string bracketed = token.Substring("animate-shimmer-".Length);
            if (!TryParseBoundedFloat(bracketed, 0f, MaxShimmerSpeed, "shimmer speed multiplier in [0, 10] (e.g., animate-shimmer-[1.5])", out float speed, out fxErrorReason))
            {
                return false;
            }

            if (speed <= 0f)
            {
                d.ClearShimmerFields();
            }
            else
            {
                SetShimmerPreset(d, speed, DefaultShimmerAngleRad);
            }

            return true;
        }

        return false;
    }

    private static void SetShimmerPreset(StyleDelta d, float speed, float angleRad)
    {
        d.ShimmerSpeed = speed;
        d.ShimmerAngleRad = angleRad;
        d.HasShimmerPreset = true;
        d.ShimmerCleared = false;
    }

    private static bool TryApplyShimmerColorToken(
        string token,
        StyleDelta d,
        CustomThemeModel customTheme,
        out string? fxErrorReason)
    {
        fxErrorReason = null;
        string val = token.Substring("shimmer-".Length);
        if (TailwindColorTable.TryParseColor(val, ColorChannelKind.Background, out TailwindColor color, out string? colorErr, customTheme))
        {
            d.ShimmerColor = color;
            d.ShimmerColorExplicit = true;
            d.ShimmerCleared = false;
            return true;
        }

        if (colorErr is not null)
        {
            fxErrorReason = colorErr;
        }

        return false;
    }

    private static bool TryApplyRingGlowToken(
        string token,
        StyleDelta d,
        CustomThemeModel customTheme,
        out string? fxErrorReason)
    {
        fxErrorReason = null;
        switch (token)
        {
            case "ring-glow-none":
                d.ClearRingGlowFields();
                return true;
            case "ring-glow-sm":
                SetRingGlowPreset(d, 4f, 0.75f);
                return true;
            case "ring-glow":
            case "ring-glow-md":
                SetRingGlowPreset(d, 8f, 1.0f);
                return true;
            case "ring-glow-lg":
                SetRingGlowPreset(d, 14f, 1.35f);
                return true;
            case "ring-glow-xl":
                SetRingGlowPreset(d, 20f, 1.75f);
                return true;
        }

        if (token.StartsWith("ring-glow-[", StringComparison.Ordinal) && token.EndsWith("]", StringComparison.Ordinal))
        {
            string bracketed = token.Substring("ring-glow-".Length);
            if (!bracketed.StartsWith("[#", StringComparison.Ordinal))
            {
                if (!TailwindTokenTables.TryParseArbitraryPixels(bracketed, out float radiusPx, out string? pxErr))
                {
                    fxErrorReason = pxErr ?? $"expected ring glow pixel radius in [0px, 64px] inside '{bracketed}'";
                    return false;
                }

                if (radiusPx > MaxRingGlowRadiusPx)
                {
                    fxErrorReason = $"arbitrary ring glow radius '{bracketed}' must be between 0px and 64px";
                    return false;
                }

                if (radiusPx <= 0f)
                {
                    d.ClearRingGlowFields();
                }
                else
                {
                    SetRingGlowPreset(d, radiusPx, 1.0f);
                }

                return true;
            }
        }

        if (token.StartsWith("ring-glow-", StringComparison.Ordinal))
        {
            string val = token.Substring("ring-glow-".Length);
            if (TailwindColorTable.TryParseColor(val, ColorChannelKind.Border, out TailwindColor color, out string? colorErr, customTheme))
            {
                d.RingGlowColor = color;
                d.RingGlowColorExplicit = true;
                d.RingGlowCleared = false;
                return true;
            }

            if (colorErr is not null)
            {
                fxErrorReason = colorErr;
            }
        }

        return false;
    }

    private static void SetRingGlowPreset(StyleDelta d, float radiusPx, float intensity)
    {
        d.RingGlowRadiusPx = radiusPx;
        d.RingGlowIntensity = intensity;
        d.HasRingGlowPreset = true;
        d.RingGlowCleared = false;
    }

    private static bool TryParseBoundedFloat(
        string bracketed,
        float min,
        float max,
        string expectedDescription,
        out float value,
        out string? fxErrorReason)
    {
        value = 0f;
        fxErrorReason = null;
        string inner = bracketed.Substring(1, bracketed.Length - 2).Trim();
        if (!float.TryParse(inner, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
            float.IsNaN(value) || float.IsInfinity(value) ||
            value < min || value > max)
        {
            fxErrorReason = $"expected {expectedDescription} inside '{bracketed}'";
            return false;
        }

        return true;
    }

    private struct FxColorCascadeState
    {
        public TailwindColor? BaseInnerColor;
        public bool BaseHasInnerColor;
        public bool EarlierClearedInner;

        public TailwindColor? BaseShimmerColor;
        public bool BaseHasShimmerColor;
        public bool EarlierClearedShimmer;

        public TailwindColor? BaseRingGlowColor;
        public bool BaseHasRingGlowColor;
        public bool EarlierClearedRingGlow;
    }

    private struct MultiSegmentFxChannelState
    {
        public TailwindColor? ConcreteColor;
        public bool AnyVisible;
        public bool Cleared;
    }

    private static void FinalizeFxColors(CompiledStyleSpec spec)
    {
        FinalizeBaseFxColorsOnDelta(spec.Base);

        TailwindColor? curInner = spec.Base.InnerShadowColor;
        TailwindColor? curShimmer = spec.Base.ShimmerColor;
        TailwindColor? curRingGlow = spec.Base.RingGlowColor;
        bool respClearedInner = false, respClearedShimmer = false, respClearedRingGlow = false;

        // Responsive base deltas are monotonically nested (base -> sm -> md -> lg -> xl):
        // resolve inherited colors explicitly so both primitive cascade AND custom-component StyleOverride.Merge preserve colors.
        TailwindBreakpoint[] bps = { TailwindBreakpoint.Sm, TailwindBreakpoint.Md, TailwindBreakpoint.Lg, TailwindBreakpoint.Xl };
        for (int i = 0; i < bps.Length; i++)
        {
            ResponsiveBucket? b = spec.GetBreakpoint(bps[i]);
            if (b is not null)
            {
                FinalizeResponsiveBaseFxDelta(
                    b.Base,
                    ref curInner,
                    ref curShimmer,
                    ref curRingGlow,
                    ref respClearedInner,
                    ref respClearedShimmer,
                    ref respClearedRingGlow);
            }
        }

        var state = new FxColorCascadeState
        {
            BaseInnerColor = spec.Base.InnerShadowColor,
            BaseHasInnerColor = IsVisibleShadowColor(spec.Base.InnerShadowColor) || IsVisibleShadowColor(curInner),
            EarlierClearedInner = respClearedInner,
            BaseShimmerColor = spec.Base.ShimmerColor,
            BaseHasShimmerColor = IsVisibleShadowColor(spec.Base.ShimmerColor) || IsVisibleShadowColor(curShimmer),
            EarlierClearedShimmer = respClearedShimmer,
            BaseRingGlowColor = spec.Base.RingGlowColor,
            BaseHasRingGlowColor = IsVisibleShadowColor(spec.Base.RingGlowColor) || IsVisibleShadowColor(curRingGlow),
            EarlierClearedRingGlow = respClearedRingGlow,
        };

        FinalizeStateFxColors(spec, static s => s.Hover, static b => b.Hover, ref state);
        FinalizeStateFxColors(spec, static s => s.Focus, static b => b.Focus, ref state);
        FinalizeStateFxColors(spec, static s => s.Active, static b => b.Active, ref state);
    }

    private static void FinalizeResponsiveBaseFxDelta(
        StyleDelta d,
        ref TailwindColor? curInner,
        ref TailwindColor? curShimmer,
        ref TailwindColor? curRingGlow,
        ref bool clearedInner,
        ref bool clearedShimmer,
        ref bool clearedRingGlow)
    {
        FinalizeOneResponsiveBaseFxChannel(
            d.HasInnerShadowPreset, d.InnerShadowColorExplicit, d.InnerShadowCleared, ref d.InnerShadowColor,
            ref curInner, ref clearedInner, TailwindColor.FromTheme("Shadow"));
        FinalizeOneResponsiveBaseFxChannel(
            d.HasShimmerPreset, d.ShimmerColorExplicit, d.ShimmerCleared, ref d.ShimmerColor,
            ref curShimmer, ref clearedShimmer, TailwindColor.FromHexRgba(DefaultShimmerColorRgba8));
        FinalizeOneResponsiveBaseFxChannel(
            d.HasRingGlowPreset, d.RingGlowColorExplicit, d.RingGlowCleared, ref d.RingGlowColor,
            ref curRingGlow, ref clearedRingGlow, TailwindColor.FromTheme("FocusRing"));
    }

    private static void FinalizeOneResponsiveBaseFxChannel(
        bool hasPreset,
        bool colorExplicit,
        bool cleared,
        ref TailwindColor? color,
        ref TailwindColor? current,
        ref bool earlierCleared,
        TailwindColor defaultColor)
    {
        if (cleared)
        {
            current = null;
            earlierCleared = true;
            return;
        }

        if (colorExplicit)
        {
            current = color;
            if (!IsVisibleShadowColor(color))
            {
                earlierCleared = true;
            }

            return;
        }

        if (hasPreset)
        {
            color = IsVisibleShadowColor(current) ? current : defaultColor;
            current = color;
        }
    }

    private static void FinalizeMultiSegmentFxColors(List<ClassSegment> segments)
    {
        MultiSegmentFxChannelState inner = default;
        MultiSegmentFxChannelState shimmer = default;
        MultiSegmentFxChannelState ringGlow = default;

        var segTrueInner = new TailwindColor?[segments.Count];
        var segTrueShimmer = new TailwindColor?[segments.Count];
        var segTrueRingGlow = new TailwindColor?[segments.Count];
        var segFalseInner = new TailwindColor?[segments.Count];
        var segFalseShimmer = new TailwindColor?[segments.Count];
        var segFalseRingGlow = new TailwindColor?[segments.Count];

        // 1. Base segments pass (tracks concrete color + AnyVisible + Cleared across branches).
        for (int i = 0; i < segments.Count; i++)
        {
            ClassSegment seg = segments[i];
            if (!seg.IsConditional)
            {
                FinalizeMultiSegmentDelta(seg.Primary.Base, ref inner, ref shimmer, ref ringGlow);
                segTrueInner[i] = inner.ConcreteColor;
                segTrueShimmer[i] = shimmer.ConcreteColor;
                segTrueRingGlow[i] = ringGlow.ConcreteColor;
            }
            else
            {
                MultiSegmentFxChannelState tIn = inner, tSh = shimmer, tRg = ringGlow;
                FinalizeMultiSegmentDelta(seg.Primary.Base, ref tIn, ref tSh, ref tRg);
                MultiSegmentFxChannelState fIn = inner, fSh = shimmer, fRg = ringGlow;
                if (seg.FalseBranch is not null)
                {
                    FinalizeMultiSegmentDelta(seg.FalseBranch.Base, ref fIn, ref fSh, ref fRg);
                }

                segTrueInner[i] = tIn.ConcreteColor;
                segTrueShimmer[i] = tSh.ConcreteColor;
                segTrueRingGlow[i] = tRg.ConcreteColor;
                segFalseInner[i] = fIn.ConcreteColor;
                segFalseShimmer[i] = fSh.ConcreteColor;
                segFalseRingGlow[i] = fRg.ConcreteColor;

                inner = JoinMultiSegmentChannel(tIn, fIn);
                shimmer = JoinMultiSegmentChannel(tSh, fSh);
                ringGlow = JoinMultiSegmentChannel(tRg, fRg);
            }
        }

        // 2. Monotonic responsive base pass (sm -> md -> lg -> xl):
        // preserves concrete colors for custom components AND tracks dynamic sm: -> md: colors for primitives.
        TailwindBreakpoint[] bps = { TailwindBreakpoint.Sm, TailwindBreakpoint.Md, TailwindBreakpoint.Lg, TailwindBreakpoint.Xl };
        for (int b = 0; b < bps.Length; b++)
        {
            for (int i = 0; i < segments.Count; i++)
            {
                ClassSegment seg = segments[i];
                if (!seg.IsConditional)
                {
                    ResponsiveBucket? tb = seg.Primary.GetBreakpoint(bps[b]);
                    if (tb is not null)
                    {
                        FinalizeMultiSegmentDelta(tb.Base, ref inner, ref shimmer, ref ringGlow);
                    }
                }
                else
                {
                    MultiSegmentFxChannelState tIn = inner, tSh = shimmer, tRg = ringGlow;
                    if (IsVisibleShadowColor(segTrueInner[i])) { tIn.ConcreteColor = segTrueInner[i]; tIn.AnyVisible = true; }
                    if (IsVisibleShadowColor(segTrueShimmer[i])) { tSh.ConcreteColor = segTrueShimmer[i]; tSh.AnyVisible = true; }
                    if (IsVisibleShadowColor(segTrueRingGlow[i])) { tRg.ConcreteColor = segTrueRingGlow[i]; tRg.AnyVisible = true; }
                    ResponsiveBucket? tb = seg.Primary.GetBreakpoint(bps[b]);
                    if (tb is not null)
                    {
                        FinalizeMultiSegmentDelta(tb.Base, ref tIn, ref tSh, ref tRg);
                    }

                    MultiSegmentFxChannelState fIn = inner, fSh = shimmer, fRg = ringGlow;
                    if (IsVisibleShadowColor(segFalseInner[i])) { fIn.ConcreteColor = segFalseInner[i]; fIn.AnyVisible = true; }
                    if (IsVisibleShadowColor(segFalseShimmer[i])) { fSh.ConcreteColor = segFalseShimmer[i]; fSh.AnyVisible = true; }
                    if (IsVisibleShadowColor(segFalseRingGlow[i])) { fRg.ConcreteColor = segFalseRingGlow[i]; fRg.AnyVisible = true; }
                    ResponsiveBucket? fb = seg.FalseBranch?.GetBreakpoint(bps[b]);
                    if (fb is not null)
                    {
                        FinalizeMultiSegmentDelta(fb.Base, ref fIn, ref fSh, ref fRg);
                    }

                    inner = JoinMultiSegmentChannel(tIn, fIn);
                    shimmer = JoinMultiSegmentChannel(tSh, fSh);
                    ringGlow = JoinMultiSegmentChannel(tRg, fRg);
                }
            }
        }

        // 3. Interactive state pass (hover -> focus -> active).
        var state = new FxColorCascadeState
        {
            BaseInnerColor = inner.ConcreteColor,
            BaseHasInnerColor = inner.AnyVisible,
            EarlierClearedInner = inner.Cleared,
            BaseShimmerColor = shimmer.ConcreteColor,
            BaseHasShimmerColor = shimmer.AnyVisible,
            EarlierClearedShimmer = shimmer.Cleared,
            BaseRingGlowColor = ringGlow.ConcreteColor,
            BaseHasRingGlowColor = ringGlow.AnyVisible,
            EarlierClearedRingGlow = ringGlow.Cleared,
        };

        FinalizeMultiSegmentStateFx(segments, segTrueInner, segTrueShimmer, segTrueRingGlow, segFalseInner, segFalseShimmer, segFalseRingGlow, static s => s.Hover, static b => b.Hover, ref state);
        FinalizeMultiSegmentStateFx(segments, segTrueInner, segTrueShimmer, segTrueRingGlow, segFalseInner, segFalseShimmer, segFalseRingGlow, static s => s.Focus, static b => b.Focus, ref state);
        FinalizeMultiSegmentStateFx(segments, segTrueInner, segTrueShimmer, segTrueRingGlow, segFalseInner, segFalseShimmer, segFalseRingGlow, static s => s.Active, static b => b.Active, ref state);
    }

    private static MultiSegmentFxChannelState JoinMultiSegmentChannel(MultiSegmentFxChannelState a, MultiSegmentFxChannelState b) =>
        new()
        {
            ConcreteColor = Nullable.Equals(a.ConcreteColor, b.ConcreteColor) ? a.ConcreteColor : null,
            AnyVisible = a.AnyVisible || b.AnyVisible,
            Cleared = a.Cleared || b.Cleared,
        };

    private static void FinalizeMultiSegmentDelta(
        StyleDelta d,
        ref MultiSegmentFxChannelState inner,
        ref MultiSegmentFxChannelState shimmer,
        ref MultiSegmentFxChannelState ringGlow)
    {
        FinalizeOneMultiSegmentChannel(
            d.HasInnerShadowPreset, d.InnerShadowColorExplicit, d.InnerShadowCleared, ref d.InnerShadowColor,
            ref inner, TailwindColor.FromTheme("Shadow"));
        FinalizeOneMultiSegmentChannel(
            d.HasShimmerPreset, d.ShimmerColorExplicit, d.ShimmerCleared, ref d.ShimmerColor,
            ref shimmer, TailwindColor.FromHexRgba(DefaultShimmerColorRgba8));
        FinalizeOneMultiSegmentChannel(
            d.HasRingGlowPreset, d.RingGlowColorExplicit, d.RingGlowCleared, ref d.RingGlowColor,
            ref ringGlow, TailwindColor.FromTheme("FocusRing"));
    }

    private static void FinalizeOneMultiSegmentChannel(
        bool hasPreset,
        bool colorExplicit,
        bool cleared,
        ref TailwindColor? color,
        ref MultiSegmentFxChannelState state,
        TailwindColor defaultColor)
    {
        if (cleared)
        {
            state.ConcreteColor = null;
            state.Cleared = true;
            return;
        }

        if (colorExplicit)
        {
            state.ConcreteColor = color;
            if (IsVisibleShadowColor(color))
            {
                state.AnyVisible = true;
            }
            else
            {
                state.Cleared = true;
            }

            return;
        }

        if (hasPreset)
        {
            if (IsVisibleShadowColor(state.ConcreteColor))
            {
                // Single concrete inherited color -> stamp explicitly so custom components (StyleOverride.Merge) preserve it too!
                color = state.ConcreteColor;
            }
            else if (!state.AnyVisible)
            {
                color = defaultColor;
                state.ConcreteColor = defaultColor;
                state.AnyVisible = true;
            }
            else
            {
                // Multiple/branch-dependent visible colors exist -> leave null so runtime primitive cascade preserves the active branch color.
                color = null;
            }
        }
    }

    private static void FinalizeSegmentVariantFx(
        StyleDelta v,
        TailwindColor? branchInner,
        TailwindColor? branchShimmer,
        TailwindColor? branchRingGlow,
        ref FxColorCascadeState state)
    {
        FxColorCascadeState effective = state;
        if (IsVisibleShadowColor(branchInner))
        {
            effective.BaseInnerColor = branchInner;
            effective.BaseHasInnerColor = true;
            effective.EarlierClearedInner = false;
        }

        if (IsVisibleShadowColor(branchShimmer))
        {
            effective.BaseShimmerColor = branchShimmer;
            effective.BaseHasShimmerColor = true;
            effective.EarlierClearedShimmer = false;
        }

        if (IsVisibleShadowColor(branchRingGlow))
        {
            effective.BaseRingGlowColor = branchRingGlow;
            effective.BaseHasRingGlowColor = true;
            effective.EarlierClearedRingGlow = false;
        }

        FinalizeVariantFxColorsOnDelta(v, ref effective);
        state.EarlierClearedInner = effective.EarlierClearedInner;
        state.EarlierClearedShimmer = effective.EarlierClearedShimmer;
        state.EarlierClearedRingGlow = effective.EarlierClearedRingGlow;
    }

    private static void FinalizeMultiSegmentStateFx(
        List<ClassSegment> segments,
        TailwindColor?[] segTrueInner,
        TailwindColor?[] segTrueShimmer,
        TailwindColor?[] segTrueRingGlow,
        TailwindColor?[] segFalseInner,
        TailwindColor?[] segFalseShimmer,
        TailwindColor?[] segFalseRingGlow,
        Func<CompiledStyleSpec, StyleDelta> selectUnscoped,
        Func<ResponsiveBucket, StyleDelta> selectResponsive,
        ref FxColorCascadeState state)
    {
        for (int i = 0; i < segments.Count; i++)
        {
            ClassSegment seg = segments[i];
            FinalizeSegmentVariantFx(selectUnscoped(seg.Primary), segTrueInner[i], segTrueShimmer[i], segTrueRingGlow[i], ref state);
            if (seg.FalseBranch is not null)
            {
                FinalizeSegmentVariantFx(selectUnscoped(seg.FalseBranch), segFalseInner[i], segFalseShimmer[i], segFalseRingGlow[i], ref state);
            }
        }

        TailwindBreakpoint[] bps = { TailwindBreakpoint.Sm, TailwindBreakpoint.Md, TailwindBreakpoint.Lg, TailwindBreakpoint.Xl };
        for (int b = 0; b < bps.Length; b++)
        {
            for (int i = 0; i < segments.Count; i++)
            {
                ClassSegment seg = segments[i];
                ResponsiveBucket? tb = seg.Primary.GetBreakpoint(bps[b]);
                if (tb is not null)
                {
                    FinalizeSegmentVariantFx(selectResponsive(tb), segTrueInner[i], segTrueShimmer[i], segTrueRingGlow[i], ref state);
                }

                ResponsiveBucket? fb = seg.FalseBranch?.GetBreakpoint(bps[b]);
                if (fb is not null)
                {
                    FinalizeSegmentVariantFx(selectResponsive(fb), segFalseInner[i], segFalseShimmer[i], segFalseRingGlow[i], ref state);
                }
            }
        }
    }

    private static void FinalizeBaseFxColorsOnDelta(StyleDelta d)
    {
        if (d.HasInnerShadowPreset && !d.InnerShadowColorExplicit)
        {
            d.InnerShadowColor = TailwindColor.FromTheme("Shadow");
        }

        if (d.HasShimmerPreset && !d.ShimmerColorExplicit)
        {
            d.ShimmerColor = TailwindColor.FromHexRgba(DefaultShimmerColorRgba8);
        }

        if (d.HasRingGlowPreset && !d.RingGlowColorExplicit)
        {
            d.RingGlowColor = TailwindColor.FromTheme("FocusRing");
        }
    }

    private static void FinalizeStateFxColors(
        CompiledStyleSpec spec,
        Func<CompiledStyleSpec, StyleDelta> selectUnscoped,
        Func<ResponsiveBucket, StyleDelta> selectResponsive,
        ref FxColorCascadeState state)
    {
        FinalizeVariantFxColorsOnDelta(selectUnscoped(spec), ref state);
        TailwindBreakpoint[] bps = { TailwindBreakpoint.Sm, TailwindBreakpoint.Md, TailwindBreakpoint.Lg, TailwindBreakpoint.Xl };
        for (int i = 0; i < bps.Length; i++)
        {
            ResponsiveBucket? b = spec.GetBreakpoint(bps[i]);
            if (b is not null)
            {
                FinalizeVariantFxColorsOnDelta(selectResponsive(b), ref state);
            }
        }
    }

    private static void FinalizeVariantFxColorsOnDelta(StyleDelta v, ref FxColorCascadeState state)
    {
        FinalizeOneFxChannel(
            v.HasInnerShadowPreset,
            v.InnerShadowColorExplicit,
            v.InnerShadowCleared,
            ref v.InnerShadowColor,
            state.BaseInnerColor,
            state.BaseHasInnerColor,
            ref state.EarlierClearedInner,
            TailwindColor.FromTheme("Shadow"));

        FinalizeOneFxChannel(
            v.HasShimmerPreset,
            v.ShimmerColorExplicit,
            v.ShimmerCleared,
            ref v.ShimmerColor,
            state.BaseShimmerColor,
            state.BaseHasShimmerColor,
            ref state.EarlierClearedShimmer,
            TailwindColor.FromHexRgba(DefaultShimmerColorRgba8));

        FinalizeOneFxChannel(
            v.HasRingGlowPreset,
            v.RingGlowColorExplicit,
            v.RingGlowCleared,
            ref v.RingGlowColor,
            state.BaseRingGlowColor,
            state.BaseHasRingGlowColor,
            ref state.EarlierClearedRingGlow,
            TailwindColor.FromTheme("FocusRing"));
    }

    private static void FinalizeOneFxChannel(
        bool hasPreset,
        bool colorExplicit,
        bool cleared,
        ref TailwindColor? color,
        TailwindColor? baseColor,
        bool baseHasVisibleColor,
        ref bool earlierCleared,
        TailwindColor defaultColor)
    {
        if (hasPreset && !colorExplicit)
        {
            if (!baseHasVisibleColor)
            {
                color = defaultColor;
            }
            else if (earlierCleared)
            {
                color = baseColor ?? defaultColor;
            }
            else
            {
                color = null;
            }
        }

        if (cleared || (color.HasValue && !IsVisibleShadowColor(color)))
        {
            earlierCleared = true;
        }
    }
}
