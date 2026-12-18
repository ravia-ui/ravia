using System.Runtime.InteropServices;

namespace Ravia.Fx;

/// <summary>
/// Blittable, non-boxing visual-FX specification (<c>76</c> bytes, sequential layout, zero managed references)
/// consumed by <see cref="FxFill"/> and <see cref="FxLayer"/> with exact 1:1 parameter parity against
/// <c>fx_core.wgsl</c>, <c>fx_procedural.wgsl</c>, and <c>emit_m13.rs</c>.
/// </summary>
/// <remarks>
/// Use the typed static factories on <see cref="FxSpec"/> (<see cref="LiquidMetal"/>, <see cref="Aurora"/>,
/// <see cref="Metaballs"/>, <see cref="Voronoi"/>, <see cref="Swirl"/>, <see cref="Waves"/>,
/// <see cref="Halftone"/>, <see cref="Plastic"/>, <see cref="NeonHeatGlow"/>, <see cref="Pulses"/>,
/// <see cref="Electric"/>, <see cref="Fire"/>, <see cref="Sparkles"/>, <see cref="MeshGradient"/>,
/// <see cref="DitherGrain"/>, <see cref="Shimmer"/>, <see cref="BorderBeam"/>, and <see cref="RingGlow"/>).
/// All operations allocate <c>0 B</c> on the managed heap and never box value types.
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
public readonly partial struct FxSpec : IEquatable<FxSpec>
{
    /// <summary>Empty inactive <see cref="FxSpec"/>.</summary>
    public static readonly FxSpec None;

    /// <summary>Underlying 64-byte ABI <see cref="GpuFxDescriptor"/> payload (offset <c>0</c>).</summary>
    public readonly GpuFxDescriptor Descriptor;

    /// <summary>
    /// Exponential cooling rate (<c>s^-1</c>) for <see cref="GpuFxKind.NeonHeatGlow"/> (<c>0</c> = steady non-cooling glow, offset <c>64</c>).
    /// </summary>
    public readonly float CoolingRate;

    /// <summary>
    /// Optional explicit opaque fallback fill color used when the required <see cref="RenderCapabilities"/> bit is disabled (offset <c>68</c>).
    /// </summary>
    public readonly ColorToken FallbackColor;

    /// <summary>Creates a sanitized <see cref="FxSpec"/> wrapping <paramref name="descriptor"/> (0 B GC).</summary>
    public FxSpec(
        in GpuFxDescriptor descriptor,
        float coolingRate = 0f,
        ColorToken fallbackColor = default)
    {
        Descriptor = descriptor.Sanitize();
        CoolingRate = Descriptor.Kind == GpuFxKind.NeonHeatGlow && float.IsFinite(coolingRate) && coolingRate > 0f
            ? coolingRate
            : 0f;
        FallbackColor = fallbackColor;
    }

    /// <summary>Effect discriminant.</summary>
    public GpuFxKind Kind => Descriptor.Kind;

    /// <summary>True when <see cref="Kind"/> is not <see cref="GpuFxKind.None"/>.</summary>
    public bool IsActive => Descriptor.IsActive;

    /// <summary>
    /// True when this specification advances with time and requests a vsync animation lease while
    /// active and permitted by <see cref="FxFallbackPolicy.ShouldAnimateFx"/>.
    /// </summary>
    public bool IsTimeVarying => (Descriptor.Flags & GpuFxFlags.TimeAnimated) != 0;

    /// <summary>
    /// Required <see cref="RenderCapabilities"/> bit for this specification, matching Rust
    /// <c>emit_m13::required_capability_for_fx_kind</c> verbatim.
    /// </summary>
    public RenderCapabilities RequiredCapability => GetRequiredCapability(Descriptor.Kind);

    /// <summary>Returns the required <see cref="RenderCapabilities"/> flag for <paramref name="kind"/>.</summary>
    public static RenderCapabilities GetRequiredCapability(GpuFxKind kind) => kind switch
    {
        GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass => RenderCapabilities.LiquidGlass,
        GpuFxKind.MeshGradient => RenderCapabilities.MeshGradient,
        GpuFxKind.DitherGrain => RenderCapabilities.DitherAndGrain,
        GpuFxKind.Shimmer or GpuFxKind.BorderBeam or GpuFxKind.RingGlow => RenderCapabilities.ShimmerAndBeam,
        >= GpuFxKind.LiquidMetal and <= GpuFxKind.Sparkles => RenderCapabilities.ProceduralFx,
        _ => RenderCapabilities.None,
    };

    /// <summary>
    /// Returns a copy with <see cref="GpuFxDescriptor.Seed"/> updated (0 B GC).
    /// For <see cref="GpuFxKind.Pulses"/>, preserves the packed fractional <c>centerY</c> coordinate.
    /// </summary>
    public FxSpec WithSeed(float seed)
    {
        GpuFxDescriptor copy = Descriptor;
        copy.Seed = copy.Kind == GpuFxKind.Pulses
            ? PackPulsesSeed(seed, ExtractPulsesCenterY(copy.Seed))
            : SanitizeFinite(seed);
        return new FxSpec(in copy, CoolingRate, FallbackColor);
    }

    /// <summary>Returns a copy with <see cref="GpuFxDescriptor.Intensity"/> clamped to <c>[0, 4]</c> (0 B GC).</summary>
    public FxSpec WithIntensity(float intensity)
    {
        GpuFxDescriptor copy = Descriptor;
        copy.Intensity = Math.Clamp(SanitizeFinite(intensity), 0f, GpuFxDescriptor.MaxIntensity);
        return new FxSpec(in copy, CoolingRate, FallbackColor);
    }

    /// <summary>Returns a copy with explicit opaque <see cref="FallbackColor"/> configured (0 B GC).</summary>
    public FxSpec WithFallbackColor(ColorToken fallbackColor) =>
        new(in Descriptor, CoolingRate, fallbackColor);

    /// <summary>Returns a copy targeting <paramref name="layerMode"/> (0 B GC).</summary>
    public FxSpec WithLayerMode(GpuFxLayerMode layerMode)
    {
        GpuFxDescriptor copy = Descriptor;
        copy.LayerMode = layerMode;
        if (copy.Kind == GpuFxKind.DitherGrain && layerMode == GpuFxLayerMode.Overlay)
        {
            copy.Flags &= ~GpuFxFlags.ThemeAwareFallback;
        }

        return new FxSpec(in copy, CoolingRate, FallbackColor);
    }

    /// <summary>
    /// Materializes a sanitized ABI <see cref="GpuFxDescriptor"/> at <paramref name="timeSeconds"/>
    /// scaled by <paramref name="intensityMultiplier"/> (0 B GC).
    /// </summary>
    public GpuFxDescriptor ToDescriptor(
        float timeSeconds = 0f,
        float intensityMultiplier = 1f,
        bool allowTimeAnimation = true,
        float? seedOverride = null)
    {
        GpuFxDescriptor desc = Descriptor;
        float mult = Math.Clamp(SanitizeFinite(intensityMultiplier), 0f, GpuFxDescriptor.MaxIntensity);
        desc.Intensity = Math.Clamp(desc.Intensity * mult, 0f, GpuFxDescriptor.MaxIntensity);
        desc.TimeSeconds = allowTimeAnimation && IsTimeVarying ? SanitizeFinite(timeSeconds) : 0f;
        if (!allowTimeAnimation)
        {
            desc.Flags &= ~GpuFxFlags.TimeAnimated;
        }

        if (seedOverride.HasValue)
        {
            desc.Seed = desc.Kind == GpuFxKind.Pulses
                ? PackPulsesSeed(seedOverride.Value, ExtractPulsesCenterY(desc.Seed))
                : SanitizeFinite(seedOverride.Value);
        }

        return desc.Sanitize();
    }

    /// <summary>Creates a static 2D 4-corner Coons/bilinear Mesh Gradient specification matching <c>fx_core.wgsl</c> (0 B GC).</summary>
    public static FxSpec MeshGradient(
        ColorToken topLeft,
        ColorToken topRight,
        ColorToken bottomRight,
        ColorToken bottomLeft,
        float warp = 0f,
        float rotationRadians = 0f,
        float falloff = 1f,
        bool dither = true,
        float grainIntensity = 0f,
        float seed = 0f)
    {
        float safeWarp = Math.Clamp(SanitizeFinite(warp), -1f, 1f);
        float safeRot = SanitizeFinite(rotationRadians);
        float safeFalloff = Math.Clamp(SanitizeFinite(falloff) > 0f ? SanitizeFinite(falloff) : 1f, 0.25f, 4f);
        float safeGrain = Math.Clamp(SanitizeFinite(grainIntensity), 0f, 1f);
        GpuFxFlags flags = GpuFxFlags.ThemeAwareFallback;
        if (dither)
        {
            flags |= GpuFxFlags.Dither;
        }

        if (safeGrain > 1e-4f)
        {
            flags |= GpuFxFlags.Grain;
        }

        var desc = new GpuFxDescriptor
        {
            Kind = GpuFxKind.MeshGradient,
            LayerMode = GpuFxLayerMode.Fill,
            Flags = flags,
            Seed = SanitizeFinite(seed),
            Intensity = 1f,
            Param0 = safeWarp,
            Param1 = safeRot,
            Param2 = safeFalloff,
            Param3 = safeGrain,
            Color0 = topLeft,
            Color1 = topRight,
            Color2 = bottomRight,
            Color3 = bottomLeft,
        };
        return new FxSpec(in desc, fallbackColor: topLeft);
    }

    /// <summary>Creates a static anti-banding IGN dither and/or film grain overlay specification matching <c>fx_core.wgsl</c> (0 B GC).</summary>
    public static FxSpec DitherGrain(
        bool dither = true,
        float grainIntensity = 0.15f,
        float cellSizePx = 1f,
        bool rgbNoise = false,
        float ditherAmplitude = 0f,
        float seed = 0f)
    {
        float safeGrain = Math.Clamp(SanitizeFinite(grainIntensity), 0f, 1f);
        float safeCell = MathF.Max(1f, SanitizeFinite(cellSizePx));
        float safeDitherAmp = MathF.Max(0f, SanitizeFinite(ditherAmplitude));
        GpuFxFlags flags = GpuFxFlags.None;
        if (dither)
        {
            flags |= GpuFxFlags.Dither;
        }

        if (safeGrain > 1e-4f)
        {
            flags |= GpuFxFlags.Grain;
        }

        var desc = new GpuFxDescriptor
        {
            Kind = GpuFxKind.DitherGrain,
            LayerMode = GpuFxLayerMode.Overlay,
            Flags = flags,
            Seed = SanitizeFinite(seed),
            Intensity = 1f,
            Param0 = safeDitherAmp,
            Param1 = safeCell,
            Param2 = rgbNoise ? 1f : 0f,
            Param3 = safeGrain,
        };
        return new FxSpec(in desc);
    }

    /// <summary>Creates a sweeping specular Shimmer overlay specification matching <c>fx_core.wgsl</c> (0 B GC).</summary>
    public static FxSpec Shimmer(
        ColorToken highlightColor = default,
        ColorToken baseTint = default,
        float angleRadians = 0.45f,
        float bandWidth = 0.25f,
        float speed = 1f,
        float softness = 1f,
        float seed = 0f)
    {
        float safeBand = Math.Clamp(SanitizeFinite(bandWidth) > 0f ? SanitizeFinite(bandWidth) : 0.25f, 0.05f, 1f);
        float safeSpeed = MathF.Max(0f, SanitizeFinite(speed));
        float safeSoftness = Math.Clamp(SanitizeFinite(softness) > 0f ? SanitizeFinite(softness) : 1f, 0.1f, 2f);
        var desc = new GpuFxDescriptor
        {
            Kind = GpuFxKind.Shimmer,
            LayerMode = GpuFxLayerMode.Overlay,
            Flags = safeSpeed > 1e-4f ? GpuFxFlags.TimeAnimated : GpuFxFlags.None,
            Seed = SanitizeFinite(seed),
            Intensity = 1f,
            Param0 = SanitizeFinite(angleRadians),
            Param1 = safeBand,
            Param2 = safeSpeed,
            Param3 = safeSoftness,
            Color0 = highlightColor.IsVisible ? highlightColor : ColorToken.FromHexRgba(0xFFFFFF44u),
            Color1 = baseTint,
        };
        return new FxSpec(in desc);
    }

    /// <summary>Creates an animated SDF perimeter Border-Beam overlay specification matching <c>fx_core.wgsl</c> (0 B GC).</summary>
    public static FxSpec BorderBeam(
        ColorToken headColor = default,
        ColorToken tailColor = default,
        float strokeWidthPx = 2f,
        float beamFraction = 0.25f,
        float speed = 0.5f,
        float glowSpreadPx = 4f,
        float seed = 0f)
    {
        float safeStroke = MathF.Max(1f, SanitizeFinite(strokeWidthPx));
        float safeFrac = Math.Clamp(SanitizeFinite(beamFraction) > 0f ? SanitizeFinite(beamFraction) : 0.25f, 0.05f, 1f);
        float safeSpeed = MathF.Max(0f, SanitizeFinite(speed));
        float safeSpread = MathF.Max(1f, SanitizeFinite(glowSpreadPx));
        var desc = new GpuFxDescriptor
        {
            Kind = GpuFxKind.BorderBeam,
            LayerMode = GpuFxLayerMode.Overlay,
            Flags = safeSpeed > 1e-4f ? GpuFxFlags.TimeAnimated : GpuFxFlags.None,
            Seed = SanitizeFinite(seed),
            Intensity = 1f,
            Param0 = safeStroke,
            Param1 = safeFrac,
            Param2 = safeSpeed,
            Param3 = safeSpread,
            Color0 = headColor.IsVisible ? headColor : ColorToken.FromTheme(ThemeColorId.Accent),
            Color1 = tailColor,
        };
        return new FxSpec(in desc);
    }

    /// <summary>Creates an exterior SDF Ring Glow specification matching <c>fx_core.wgsl</c> (0 B GC).</summary>
    public static FxSpec RingGlow(
        ColorToken glowColor = default,
        float radiusPx = 8f,
        float innerBias = 0f,
        float pulseHz = 0f,
        float intensity = 1f,
        float seed = 0f)
    {
        float safeRadius = MathF.Max(1f, SanitizeFinite(radiusPx));
        float safeBias = Math.Clamp(SanitizeFinite(innerBias), 0f, 0.95f);
        float safePulse = MathF.Max(0f, SanitizeFinite(pulseHz));
        float safeIntensity = Math.Clamp(SanitizeFinite(intensity), 0f, GpuFxDescriptor.MaxIntensity);
        var desc = new GpuFxDescriptor
        {
            Kind = GpuFxKind.RingGlow,
            LayerMode = GpuFxLayerMode.Overlay,
            Flags = safePulse > 1e-4f ? GpuFxFlags.TimeAnimated : GpuFxFlags.None,
            Seed = SanitizeFinite(seed),
            Intensity = safeIntensity,
            Param0 = safeRadius,
            Param1 = safeBias,
            Param2 = 0f,
            Param3 = safePulse,
            Color0 = glowColor.IsVisible ? glowColor : ColorToken.FromTheme(ThemeColorId.FocusRing),
        };
        return new FxSpec(in desc);
    }

    private static float SanitizeFinite(float v) => float.IsFinite(v) ? v : 0f;

    private static float SanitizePositiveOrDefault(float v, float fallback) =>
        float.IsFinite(v) && v > 1e-4f ? v : fallback;

    private static float ExtractPulsesCenterY(float packedSeed)
    {
        if (!float.IsFinite(packedSeed) || packedSeed <= 0f)
        {
            return 0.5f;
        }

        float frac = packedSeed - MathF.Floor(packedSeed);
        return frac > 0.01f ? Math.Clamp(frac, 0.02f, 0.99f) : 0.5f;
    }

    private static float PackPulsesSeed(float integerSeed, float centerY)
    {
        float intPart = MathF.Floor(MathF.Max(0f, SanitizeFinite(integerSeed)));
        float cy = Math.Clamp(SanitizeFinite(centerY), 0.02f, 0.99f);
        return intPart + cy;
    }

    /// <inheritdoc />
    public bool Equals(FxSpec other) =>
        Descriptor.Equals(other.Descriptor) &&
        BitConverter.SingleToInt32Bits(CoolingRate) == BitConverter.SingleToInt32Bits(other.CoolingRate) &&
        FallbackColor.Equals(other.FallbackColor);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is FxSpec other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(
        Descriptor,
        BitConverter.SingleToInt32Bits(CoolingRate),
        FallbackColor);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(in FxSpec left, in FxSpec right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(in FxSpec left, in FxSpec right) => !left.Equals(right);
}
