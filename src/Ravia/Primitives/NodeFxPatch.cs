namespace Ravia;

/// <summary>Field mask identifying which Tier-1 <see cref="NodeFxPatch"/> channels are explicitly specified.</summary>
[Flags]
public enum NodeFxPatchMask : uint
{
    /// <summary>No M13 visual-FX fields patched.</summary>
    None = 0u,

    /// <summary>Sets Liquid or Fluted Glass backdrop refraction.</summary>
    BackdropGlass = 1u << 0,

    /// <summary>Clears Liquid/Fluted Glass backdrop refraction.</summary>
    ClearBackdropGlass = 1u << 1,

    /// <summary>Sets an analytic Gaussian inner shadow.</summary>
    InnerShadow = 1u << 2,

    /// <summary>Clears inner shadows (<c>shadow-inner-none</c>).</summary>
    ClearInnerShadow = 1u << 3,

    /// <summary>Enables 8-bit anti-banding IGN dither (<c>bg-dither</c>).</summary>
    Dither = 1u << 4,

    /// <summary>Clears anti-banding dither (<c>bg-dither-none</c>).</summary>
    ClearDither = 1u << 5,

    /// <summary>Enables procedural film grain (<c>bg-grain*</c>).</summary>
    Grain = 1u << 6,

    /// <summary>Clears procedural film grain (<c>bg-grain-none</c>).</summary>
    ClearGrain = 1u << 7,

    /// <summary>Enables instanced specular shimmer overlay (<c>animate-shimmer*</c>).</summary>
    Shimmer = 1u << 8,

    /// <summary>Clears shimmer overlay.</summary>
    ClearShimmer = 1u << 9,

    /// <summary>Enables outer SDF ring glow (<c>ring-glow*</c>).</summary>
    RingGlow = 1u << 10,

    /// <summary>Clears outer SDF ring glow (<c>ring-glow-none</c>).</summary>
    ClearRingGlow = 1u << 11,

    /// <summary>Sets only the <see cref="NodeFxPatch.InnerShadow"/> color without modifying or reactivating geometry.</summary>
    InnerShadowColor = 1u << 12,

    /// <summary>Sets only <see cref="NodeFxPatch.ShimmerColor"/> without modifying or reactivating shimmer geometry.</summary>
    ShimmerColor = 1u << 13,

    /// <summary>Sets only <see cref="NodeFxPatch.RingGlowColor"/> without modifying or reactivating ring-glow geometry.</summary>
    RingGlowColor = 1u << 14,

    /// <summary>Marks <see cref="NodeFxPatch.InnerShadow"/>'s color as an implicit preset fallback (preserves visible base color).</summary>
    InnerShadowColorFallback = 1u << 15,

    /// <summary>Marks <see cref="NodeFxPatch.ShimmerColor"/> as an implicit preset fallback (preserves visible base color).</summary>
    ShimmerColorFallback = 1u << 16,

    /// <summary>Marks <see cref="NodeFxPatch.RingGlowColor"/> as an implicit preset fallback (preserves visible base color).</summary>
    RingGlowColorFallback = 1u << 17,
}

/// <summary>
/// Compact zero-GC Tier-1 visual-FX patch carried on <see cref="StyleOverride"/> (<c>~80</c> bytes)
/// for compile-time Tailwind visual-FX utilities (<c>backdrop-glass*</c>, <c>backdrop-fluted</c>,
/// <c>shadow-inner*</c>, <c>bg-dither</c>, <c>bg-grain</c>, <c>animate-shimmer</c>, <c>ring-glow</c>).
/// </summary>
/// <remarks>
/// Tier-2 procedural <c>Ravia.Fx</c> shaders and 2D Mesh Gradients attach directly via
/// <see cref="FrameBuilder.AttachFxDescriptor"/> so non-FX controls pay zero extra <see cref="StyleOverride"/> bloat.
/// </remarks>
public readonly struct NodeFxPatch : IEquatable<NodeFxPatch>
{
    /// <summary>Empty visual-FX patch.</summary>
    public static readonly NodeFxPatch Empty;

    /// <summary>Bitmask of explicitly patched channels.</summary>
    public readonly NodeFxPatchMask Mask;

    /// <summary>Backdrop glass kind (<see cref="GpuFxKind.LiquidGlass"/> or <see cref="GpuFxKind.FlutedGlass"/>).</summary>
    public readonly GpuFxKind BackdropFxKind;

    /// <summary>Backdrop glass feature flags (<see cref="GpuFxFlags.ChromaticDispersion"/>, <see cref="GpuFxFlags.FresnelRim"/>, <see cref="GpuFxFlags.ThemeAwareFallback"/>).</summary>
    public readonly GpuFxFlags BackdropFxFlags;

    /// <summary>Glass parameter 0 (Liquid bevel width px / Fluted frequency).</summary>
    public readonly float GlassParam0;

    /// <summary>Glass parameter 1 (Liquid refraction strength / Fluted amplitude).</summary>
    public readonly float GlassParam1;

    /// <summary>Glass parameter 2 (Liquid dispersion / Fluted angle radians).</summary>
    public readonly float GlassParam2;

    /// <summary>Glass parameter 3 (Liquid/Fluted Fresnel bevel rim intensity, <c>[0, 2]</c>).</summary>
    public readonly float GlassParam3;

    /// <summary>Analytic Gaussian inner shadow specification.</summary>
    public readonly InnerShadow InnerShadow;

    /// <summary>Film grain intensity (<c>[0, 1]</c>).</summary>
    public readonly float GrainIntensity;

    /// <summary>Shimmer animation speed multiplier.</summary>
    public readonly float ShimmerSpeed;

    /// <summary>Shimmer sweep angle in radians.</summary>
    public readonly float ShimmerAngleRad;

    /// <summary>Shimmer highlight color token.</summary>
    public readonly ColorToken ShimmerColor;

    /// <summary>Ring glow radius in logical points.</summary>
    public readonly float RingGlowRadiusPx;

    /// <summary>Ring glow intensity (<c>[0, 4]</c>).</summary>
    public readonly float RingGlowIntensity;

    /// <summary>Ring glow color token.</summary>
    public readonly ColorToken RingGlowColor;

    /// <summary>True when any Tier-1 visual-FX channel or clear bit is set.</summary>
    public bool HasAny => Mask != NodeFxPatchMask.None;

    /// <summary>Creates a <see cref="NodeFxPatch"/>.</summary>
    public NodeFxPatch(
        NodeFxPatchMask mask,
        GpuFxKind backdropFxKind = GpuFxKind.None,
        GpuFxFlags backdropFxFlags = GpuFxFlags.None,
        float glassParam0 = 0f,
        float glassParam1 = 0f,
        float glassParam2 = 0f,
        float glassParam3 = 0f,
        InnerShadow innerShadow = default,
        float grainIntensity = 0f,
        float shimmerSpeed = 1f,
        float shimmerAngleRad = 0.45f,
        ColorToken shimmerColor = default,
        float ringGlowRadiusPx = 0f,
        float ringGlowIntensity = 1f,
        ColorToken ringGlowColor = default)
    {
        Mask = mask;
        bool hasGlass = (mask & NodeFxPatchMask.BackdropGlass) != 0;
        BackdropFxKind = hasGlass && backdropFxKind is GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass
            ? backdropFxKind
            : GpuFxKind.None;
        BackdropFxFlags = hasGlass
            ? backdropFxFlags & (GpuFxFlags.ChromaticDispersion | GpuFxFlags.FresnelRim | GpuFxFlags.ThemeAwareFallback)
            : GpuFxFlags.None;
        GlassParam0 = hasGlass ? SanitizeFinite(glassParam0) : 0f;
        GlassParam1 = hasGlass ? SanitizeFinite(glassParam1) : 0f;
        GlassParam2 = hasGlass ? SanitizeFinite(glassParam2) : 0f;
        GlassParam3 = hasGlass ? Math.Clamp(SanitizeFinite(glassParam3), 0f, 2f) : 0f;
        bool hasInnerGeom = (mask & NodeFxPatchMask.InnerShadow) != 0;
        bool hasInnerColor = (mask & (NodeFxPatchMask.InnerShadowColor | NodeFxPatchMask.InnerShadowColorFallback)) != 0;
        InnerShadow = hasInnerGeom
            ? innerShadow
            : (hasInnerColor ? new InnerShadow(0f, 0f, 0f, 0f, innerShadow.Color) : default);
        GrainIntensity = (mask & NodeFxPatchMask.Grain) != 0 ? Math.Clamp(SanitizeFinite(grainIntensity), 0f, 1f) : 0f;
        bool hasShimmer = (mask & NodeFxPatchMask.Shimmer) != 0;
        bool hasShimmerColor = (mask & (NodeFxPatchMask.ShimmerColor | NodeFxPatchMask.ShimmerColorFallback)) != 0;
        ShimmerSpeed = hasShimmer ? MathF.Max(0f, SanitizeFinite(shimmerSpeed)) : 0f;
        ShimmerAngleRad = hasShimmer ? SanitizeFinite(shimmerAngleRad) : 0f;
        ShimmerColor = hasShimmer || hasShimmerColor ? shimmerColor : default;
        bool hasRingGlow = (mask & NodeFxPatchMask.RingGlow) != 0;
        bool hasRingGlowColor = (mask & (NodeFxPatchMask.RingGlowColor | NodeFxPatchMask.RingGlowColorFallback)) != 0;
        RingGlowRadiusPx = hasRingGlow ? MathF.Max(0f, SanitizeFinite(ringGlowRadiusPx)) : 0f;
        RingGlowIntensity = hasRingGlow ? Math.Clamp(SanitizeFinite(ringGlowIntensity), 0f, GpuFxDescriptor.MaxIntensity) : 0f;
        RingGlowColor = hasRingGlow || hasRingGlowColor ? ringGlowColor : default;
    }

    /// <summary>Merges <paramref name="top"/> onto <paramref name="basePatch"/> with lossless clears (0 B GC).</summary>
    public static NodeFxPatch Merge(in NodeFxPatch basePatch, in NodeFxPatch top)
    {
        if (!basePatch.HasAny)
        {
            return top;
        }

        if (!top.HasAny)
        {
            return basePatch;
        }

        NodeFxPatchMask mask = basePatch.Mask | top.Mask;

        GpuFxKind glassKind = basePatch.BackdropFxKind;
        GpuFxFlags glassFlags = basePatch.BackdropFxFlags;
        float gp0 = basePatch.GlassParam0;
        float gp1 = basePatch.GlassParam1;
        float gp2 = basePatch.GlassParam2;
        float gp3 = basePatch.GlassParam3;
        if ((top.Mask & NodeFxPatchMask.ClearBackdropGlass) != 0)
        {
            glassKind = GpuFxKind.None;
            glassFlags = GpuFxFlags.None;
            gp0 = 0f;
            gp1 = 0f;
            gp2 = 0f;
            gp3 = 0f;
            mask &= ~NodeFxPatchMask.BackdropGlass;
        }
        else if ((top.Mask & NodeFxPatchMask.BackdropGlass) != 0)
        {
            glassKind = top.BackdropFxKind;
            glassFlags = top.BackdropFxFlags;
            gp0 = top.GlassParam0;
            gp1 = top.GlassParam1;
            gp2 = top.GlassParam2;
            gp3 = top.GlassParam3;
            mask &= ~NodeFxPatchMask.ClearBackdropGlass;
        }

        // Inner shadow: decouple geometry (InnerShadow / ClearInnerShadow) from color (InnerShadowColor / Fallback).
        InnerShadow innerShadow = basePatch.InnerShadow;
        bool topClearInner = (top.Mask & NodeFxPatchMask.ClearInnerShadow) != 0;
        bool topInnerGeom = (top.Mask & NodeFxPatchMask.InnerShadow) != 0;
        bool topInnerExplicitColor = (top.Mask & NodeFxPatchMask.InnerShadowColor) != 0;
        bool topInnerFallbackColor = (top.Mask & NodeFxPatchMask.InnerShadowColorFallback) != 0;
        if (topClearInner || topInnerGeom || topInnerExplicitColor || topInnerFallbackColor)
        {
            float ox = innerShadow.OffsetX, oy = innerShadow.OffsetY, blur = innerShadow.BlurPx, spread = innerShadow.SpreadPx;
            if (topClearInner)
            {
                ox = oy = blur = spread = 0f;
                mask &= ~NodeFxPatchMask.InnerShadow;
            }
            else if (topInnerGeom)
            {
                ox = top.InnerShadow.OffsetX;
                oy = top.InnerShadow.OffsetY;
                blur = top.InnerShadow.BlurPx;
                spread = top.InnerShadow.SpreadPx;
                mask &= ~NodeFxPatchMask.ClearInnerShadow;
            }

            ColorToken innerCol = MergeFxColor(
                basePatch.InnerShadow.Color,
                (basePatch.Mask & NodeFxPatchMask.InnerShadow) != 0,
                (basePatch.Mask & NodeFxPatchMask.InnerShadowColor) != 0,
                (basePatch.Mask & NodeFxPatchMask.InnerShadowColorFallback) != 0,
                (basePatch.Mask & NodeFxPatchMask.ClearInnerShadow) != 0,
                top.InnerShadow.Color,
                topClearInner,
                topInnerGeom,
                topInnerExplicitColor,
                topInnerFallbackColor,
                NodeFxPatchMask.InnerShadowColor,
                NodeFxPatchMask.InnerShadowColorFallback,
                ref mask);
            innerShadow = new InnerShadow(ox, oy, blur, spread, innerCol);
        }

        if ((top.Mask & NodeFxPatchMask.ClearDither) != 0)
        {
            mask &= ~NodeFxPatchMask.Dither;
        }
        else if ((top.Mask & NodeFxPatchMask.Dither) != 0)
        {
            mask &= ~NodeFxPatchMask.ClearDither;
        }

        float grain = basePatch.GrainIntensity;
        if ((top.Mask & NodeFxPatchMask.ClearGrain) != 0)
        {
            grain = 0f;
            mask &= ~NodeFxPatchMask.Grain;
        }
        else if ((top.Mask & NodeFxPatchMask.Grain) != 0)
        {
            grain = top.GrainIntensity;
            mask &= ~NodeFxPatchMask.ClearGrain;
        }

        float shimmerSpeed = basePatch.ShimmerSpeed;
        float shimmerAngle = basePatch.ShimmerAngleRad;
        ColorToken shimmerColor = basePatch.ShimmerColor;
        bool topClearShimmer = (top.Mask & NodeFxPatchMask.ClearShimmer) != 0;
        bool topShimmerGeom = (top.Mask & NodeFxPatchMask.Shimmer) != 0;
        bool topShimmerExplicitColor = (top.Mask & NodeFxPatchMask.ShimmerColor) != 0;
        bool topShimmerFallbackColor = (top.Mask & NodeFxPatchMask.ShimmerColorFallback) != 0;
        if (topClearShimmer || topShimmerGeom || topShimmerExplicitColor || topShimmerFallbackColor)
        {
            if (topClearShimmer)
            {
                shimmerSpeed = 0f;
                shimmerAngle = 0f;
                mask &= ~NodeFxPatchMask.Shimmer;
            }
            else if (topShimmerGeom)
            {
                shimmerSpeed = top.ShimmerSpeed;
                shimmerAngle = top.ShimmerAngleRad;
                mask &= ~NodeFxPatchMask.ClearShimmer;
            }

            shimmerColor = MergeFxColor(
                basePatch.ShimmerColor,
                (basePatch.Mask & NodeFxPatchMask.Shimmer) != 0,
                (basePatch.Mask & NodeFxPatchMask.ShimmerColor) != 0,
                (basePatch.Mask & NodeFxPatchMask.ShimmerColorFallback) != 0,
                (basePatch.Mask & NodeFxPatchMask.ClearShimmer) != 0,
                top.ShimmerColor,
                topClearShimmer,
                topShimmerGeom,
                topShimmerExplicitColor,
                topShimmerFallbackColor,
                NodeFxPatchMask.ShimmerColor,
                NodeFxPatchMask.ShimmerColorFallback,
                ref mask);
        }

        float ringRadius = basePatch.RingGlowRadiusPx;
        float ringIntensity = basePatch.RingGlowIntensity;
        ColorToken ringColor = basePatch.RingGlowColor;
        bool topClearGlow = (top.Mask & NodeFxPatchMask.ClearRingGlow) != 0;
        bool topGlowGeom = (top.Mask & NodeFxPatchMask.RingGlow) != 0;
        bool topGlowExplicitColor = (top.Mask & NodeFxPatchMask.RingGlowColor) != 0;
        bool topGlowFallbackColor = (top.Mask & NodeFxPatchMask.RingGlowColorFallback) != 0;
        if (topClearGlow || topGlowGeom || topGlowExplicitColor || topGlowFallbackColor)
        {
            if (topClearGlow)
            {
                ringRadius = 0f;
                ringIntensity = 0f;
                mask &= ~NodeFxPatchMask.RingGlow;
            }
            else if (topGlowGeom)
            {
                ringRadius = top.RingGlowRadiusPx;
                ringIntensity = top.RingGlowIntensity;
                mask &= ~NodeFxPatchMask.ClearRingGlow;
            }

            ringColor = MergeFxColor(
                basePatch.RingGlowColor,
                (basePatch.Mask & NodeFxPatchMask.RingGlow) != 0,
                (basePatch.Mask & NodeFxPatchMask.RingGlowColor) != 0,
                (basePatch.Mask & NodeFxPatchMask.RingGlowColorFallback) != 0,
                (basePatch.Mask & NodeFxPatchMask.ClearRingGlow) != 0,
                top.RingGlowColor,
                topClearGlow,
                topGlowGeom,
                topGlowExplicitColor,
                topGlowFallbackColor,
                NodeFxPatchMask.RingGlowColor,
                NodeFxPatchMask.RingGlowColorFallback,
                ref mask);
        }

        return new NodeFxPatch(
            mask,
            glassKind,
            glassFlags,
            gp0,
            gp1,
            gp2,
            gp3,
            innerShadow,
            grain,
            shimmerSpeed,
            shimmerAngle,
            shimmerColor,
            ringRadius,
            ringIntensity,
            ringColor);
    }

    private static ColorToken MergeFxColor(
        ColorToken baseColor,
        bool baseHasGeom,
        bool baseHadExplicitColor,
        bool baseHadFallbackColor,
        bool baseCleared,
        ColorToken topColor,
        bool topCleared,
        bool topHasGeom,
        bool topHasExplicitColor,
        bool topHasFallbackColor,
        NodeFxPatchMask explicitBit,
        NodeFxPatchMask fallbackBit,
        ref NodeFxPatchMask mask)
    {
        if (topHasExplicitColor)
        {
            mask &= ~fallbackBit;
            return topColor;
        }

        if (topCleared)
        {
            mask &= ~(explicitBit | fallbackBit);
            return default;
        }

        if (topHasFallbackColor)
        {
            if (baseColor.IsVisible)
            {
                if (!baseHadFallbackColor)
                {
                    mask = (mask | explicitBit) & ~fallbackBit;
                }

                return baseColor;
            }

            if (baseCleared || baseHadExplicitColor || (baseHasGeom && !baseHadFallbackColor))
            {
                mask = (mask | explicitBit) & ~fallbackBit;
            }

            return topColor;
        }

        if (topHasGeom)
        {
            mask = (mask | explicitBit) & ~fallbackBit;
            return topColor;
        }

        return baseColor;
    }

    private static float SanitizeFinite(float v) => float.IsFinite(v) ? v : 0f;

    /// <inheritdoc />
    public bool Equals(NodeFxPatch other) =>
        Mask == other.Mask &&
        BackdropFxKind == other.BackdropFxKind &&
        BackdropFxFlags == other.BackdropFxFlags &&
        BitConverter.SingleToInt32Bits(GlassParam0) == BitConverter.SingleToInt32Bits(other.GlassParam0) &&
        BitConverter.SingleToInt32Bits(GlassParam1) == BitConverter.SingleToInt32Bits(other.GlassParam1) &&
        BitConverter.SingleToInt32Bits(GlassParam2) == BitConverter.SingleToInt32Bits(other.GlassParam2) &&
        BitConverter.SingleToInt32Bits(GlassParam3) == BitConverter.SingleToInt32Bits(other.GlassParam3) &&
        InnerShadow.Equals(other.InnerShadow) &&
        BitConverter.SingleToInt32Bits(GrainIntensity) == BitConverter.SingleToInt32Bits(other.GrainIntensity) &&
        BitConverter.SingleToInt32Bits(ShimmerSpeed) == BitConverter.SingleToInt32Bits(other.ShimmerSpeed) &&
        BitConverter.SingleToInt32Bits(ShimmerAngleRad) == BitConverter.SingleToInt32Bits(other.ShimmerAngleRad) &&
        ShimmerColor.Equals(other.ShimmerColor) &&
        BitConverter.SingleToInt32Bits(RingGlowRadiusPx) == BitConverter.SingleToInt32Bits(other.RingGlowRadiusPx) &&
        BitConverter.SingleToInt32Bits(RingGlowIntensity) == BitConverter.SingleToInt32Bits(other.RingGlowIntensity) &&
        RingGlowColor.Equals(other.RingGlowColor);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is NodeFxPatch other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        HashCode hash = default;
        hash.Add(Mask);
        hash.Add(BackdropFxKind);
        hash.Add(BackdropFxFlags);
        hash.Add(BitConverter.SingleToInt32Bits(GlassParam0));
        hash.Add(BitConverter.SingleToInt32Bits(GlassParam1));
        hash.Add(BitConverter.SingleToInt32Bits(GlassParam2));
        hash.Add(BitConverter.SingleToInt32Bits(GlassParam3));
        hash.Add(InnerShadow);
        hash.Add(BitConverter.SingleToInt32Bits(GrainIntensity));
        hash.Add(BitConverter.SingleToInt32Bits(ShimmerSpeed));
        hash.Add(BitConverter.SingleToInt32Bits(ShimmerAngleRad));
        hash.Add(ShimmerColor);
        hash.Add(BitConverter.SingleToInt32Bits(RingGlowRadiusPx));
        hash.Add(BitConverter.SingleToInt32Bits(RingGlowIntensity));
        hash.Add(RingGlowColor);
        return hash.ToHashCode();
    }

    /// <summary>Equality operator.</summary>
    public static bool operator ==(in NodeFxPatch left, in NodeFxPatch right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(in NodeFxPatch left, in NodeFxPatch right) => !left.Equals(right);
}
