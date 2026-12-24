namespace Ravia;

public readonly partial struct StyleOverride
{
    /// <summary>True when this override specifies any Tier-1 M13 <see cref="NodeFxPatch"/> channel.</summary>
    public bool HasFxPatch => FxPatch.HasAny;

    /// <summary>Returns a copy configuring Liquid Glass SDF backdrop refraction, dispersion, and Fresnel rim (0 B GC).</summary>
    public StyleOverride WithLiquidGlass(
        float bevelWidthPx = 14f,
        float refractionStrength = 0.35f,
        float dispersion = 0.12f,
        float fresnelIntensity = 0.45f)
    {
        float safeBevel = MathF.Max(0f, float.IsFinite(bevelWidthPx) ? bevelWidthPx : 0f);
        float safeRefraction = Math.Clamp(float.IsFinite(refractionStrength) ? refractionStrength : 0f, 0f, 2f);
        float safeDispersion = Math.Clamp(float.IsFinite(dispersion) ? dispersion : 0f, 0f, 1f);
        float safeFresnel = Math.Clamp(float.IsFinite(fresnelIntensity) ? fresnelIntensity : 0f, 0f, 2f);

        GpuFxFlags flags = GpuFxFlags.ThemeAwareFallback;
        if (safeDispersion > 1e-4f)
        {
            flags |= GpuFxFlags.ChromaticDispersion;
        }

        if (safeFresnel > 1e-4f)
        {
            flags |= GpuFxFlags.FresnelRim;
        }

        var delta = new NodeFxPatch(
            NodeFxPatchMask.BackdropGlass,
            backdropFxKind: GpuFxKind.LiquidGlass,
            backdropFxFlags: flags,
            glassParam0: safeBevel,
            glassParam1: safeRefraction,
            glassParam2: safeDispersion,
            glassParam3: safeFresnel);
        return WithFxPatch(in delta);
    }

    /// <summary>Returns a copy configuring 1D sinusoidal Fluted Glass backdrop displacement (0 B GC).</summary>
    public StyleOverride WithFlutedGlass(
        float frequency = 24f,
        float amplitude = 0.25f,
        float angleRadians = 0f,
        bool fresnelRim = true)
    {
        float safeFrequency = MathF.Max(1f, float.IsFinite(frequency) ? frequency : 24f);
        float safeAmplitude = Math.Clamp(float.IsFinite(amplitude) ? amplitude : 0.25f, 0f, 2f);
        float safeAngle = float.IsFinite(angleRadians) ? angleRadians : 0f;
        GpuFxFlags flags = GpuFxFlags.ThemeAwareFallback | (fresnelRim ? GpuFxFlags.FresnelRim : GpuFxFlags.None);
        var delta = new NodeFxPatch(
            NodeFxPatchMask.BackdropGlass,
            backdropFxKind: GpuFxKind.FlutedGlass,
            backdropFxFlags: flags,
            glassParam0: safeFrequency,
            glassParam1: safeAmplitude,
            glassParam2: safeAngle,
            glassParam3: fresnelRim ? 0.25f : 0f);
        return WithFxPatch(in delta);
    }

    /// <summary>Returns a copy clearing Liquid/Fluted Glass backdrop refraction (<c>backdrop-glass-none</c>) (0 B GC).</summary>
    public StyleOverride ClearBackdropGlass()
    {
        var delta = new NodeFxPatch(NodeFxPatchMask.ClearBackdropGlass);
        return WithFxPatch(in delta);
    }

    /// <summary>Returns a copy setting an analytic Gaussian inner shadow (<c>shadow-inner*</c>) (0 B GC).</summary>
    public StyleOverride WithInnerShadow(in InnerShadow innerShadow)
    {
        var delta = new NodeFxPatch(NodeFxPatchMask.InnerShadow, innerShadow: innerShadow);
        return WithFxPatch(in delta);
    }

    /// <summary>Returns a copy clearing inner shadows (<c>shadow-inner-none</c>) (0 B GC).</summary>
    public StyleOverride ClearInnerShadow()
    {
        var delta = new NodeFxPatch(NodeFxPatchMask.ClearInnerShadow);
        return WithFxPatch(in delta);
    }

    /// <summary>Returns a copy enabling or clearing 8-bit anti-banding IGN dither (<c>bg-dither</c>) (0 B GC).</summary>
    public StyleOverride WithDither(bool enabled = true)
    {
        var delta = new NodeFxPatch(enabled ? NodeFxPatchMask.Dither : NodeFxPatchMask.ClearDither);
        return WithFxPatch(in delta);
    }

    /// <summary>Returns a copy enabling or clearing procedural film grain (<c>bg-grain*</c>) (0 B GC).</summary>
    public StyleOverride WithGrain(float intensity = 0.06f)
    {
        NodeFxPatch delta = float.IsFinite(intensity) && intensity > 1e-4f
            ? new NodeFxPatch(NodeFxPatchMask.Grain, grainIntensity: intensity)
            : new NodeFxPatch(NodeFxPatchMask.ClearGrain);
        return WithFxPatch(in delta);
    }

    /// <summary>Returns a copy enabling or clearing instanced specular shimmer (<c>animate-shimmer*</c>) (0 B GC).</summary>
    public StyleOverride WithShimmer(
        float speed = 1f,
        float angleRadians = 0.45f,
        ColorToken highlightColor = default)
    {
        NodeFxPatch delta = float.IsFinite(speed) && speed > 0f
            ? new NodeFxPatch(
                NodeFxPatchMask.Shimmer,
                shimmerSpeed: speed,
                shimmerAngleRad: angleRadians,
                shimmerColor: highlightColor.IsVisible ? highlightColor : ColorToken.FromHexRgba(0xFFFFFF44u))
            : new NodeFxPatch(NodeFxPatchMask.ClearShimmer);
        return WithFxPatch(in delta);
    }

    /// <summary>Returns a copy clearing instanced shimmer overlay (0 B GC).</summary>
    public StyleOverride ClearShimmer()
    {
        var delta = new NodeFxPatch(NodeFxPatchMask.ClearShimmer);
        return WithFxPatch(in delta);
    }

    /// <summary>Returns a copy enabling or clearing outer SDF ring glow (<c>ring-glow*</c>) (0 B GC).</summary>
    public StyleOverride WithRingGlow(
        float radiusPx = 8f,
        float intensity = 1f,
        ColorToken color = default)
    {
        NodeFxPatch delta = float.IsFinite(radiusPx) && radiusPx > 0f && float.IsFinite(intensity) && intensity > 0f
            ? new NodeFxPatch(
                NodeFxPatchMask.RingGlow,
                ringGlowRadiusPx: radiusPx,
                ringGlowIntensity: intensity,
                ringGlowColor: color.IsVisible ? color : ColorToken.FromTheme(ThemeColorId.FocusRing))
            : new NodeFxPatch(NodeFxPatchMask.ClearRingGlow);
        return WithFxPatch(in delta);
    }

    /// <summary>Returns a copy clearing outer SDF ring glow (<c>ring-glow-none</c>) (0 B GC).</summary>
    public StyleOverride ClearRingGlow()
    {
        var delta = new NodeFxPatch(NodeFxPatchMask.ClearRingGlow);
        return WithFxPatch(in delta);
    }

    /// <summary>Returns a copy merging <paramref name="delta"/> into <see cref="FxPatch"/> (0 B GC).</summary>
    public StyleOverride WithFxPatch(in NodeFxPatch delta)
    {
        if (!delta.HasAny)
        {
            return this;
        }

        NodeFxPatch merged = NodeFxPatch.Merge(in FxPatch, in delta);
        return new StyleOverride(
            in Values,
            Mask,
            in VisualEffect,
            in NodeExt,
            in Gradient,
            GradientCleared,
            in Effects,
            in LayoutPatch,
            in merged,
            ShadowColorIsFallback);
    }
}
