using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>GPU visual-FX discriminant stored in <see cref="GpuFxDescriptor.Kind"/> matching Rust <c>abi_m13::FX_KIND_*</c>.</summary>
public enum GpuFxKind : byte
{
    /// <summary>No effect active.</summary>
    None = 0,

    /// <summary>Analytical rounded-box SDF bezel refraction, dispersion, and Fresnel rim.</summary>
    LiquidGlass = 1,

    /// <summary>1D sinusoidal fluted-glass backdrop displacement.</summary>
    FlutedGlass = 2,

    /// <summary>2D 4-corner Coons/bilinear mesh gradient fill.</summary>
    MeshGradient = 3,

    /// <summary>Anti-banding IGN dither and/or film grain overlay.</summary>
    DitherGrain = 4,

    /// <summary>Sweeping specular shimmer highlight overlay.</summary>
    Shimmer = 5,

    /// <summary>Animated SDF perimeter border-beam overlay.</summary>
    BorderBeam = 6,

    /// <summary>Outer SDF ring glow highlight.</summary>
    RingGlow = 7,

    /// <summary>Procedural FX (<c>Ravia.Fx</c>): Liquid Metal.</summary>
    LiquidMetal = 16,

    /// <summary>Procedural FX (<c>Ravia.Fx</c>): Aurora.</summary>
    Aurora = 17,

    /// <summary>Procedural FX (<c>Ravia.Fx</c>): Metaballs.</summary>
    Metaballs = 18,

    /// <summary>Procedural FX (<c>Ravia.Fx</c>): Voronoi.</summary>
    Voronoi = 19,

    /// <summary>Procedural FX (<c>Ravia.Fx</c>): Swirl.</summary>
    Swirl = 20,

    /// <summary>Procedural FX (<c>Ravia.Fx</c>): Waves.</summary>
    Waves = 21,

    /// <summary>Procedural FX (<c>Ravia.Fx</c>): Halftone.</summary>
    Halftone = 22,

    /// <summary>Procedural FX (<c>Ravia.Fx</c>): Plastic.</summary>
    Plastic = 23,

    /// <summary>Procedural FX (<c>Ravia.Fx</c>): Neon Heat Glow.</summary>
    NeonHeatGlow = 24,

    /// <summary>Procedural FX (<c>Ravia.Fx</c>): Pulses.</summary>
    Pulses = 25,

    /// <summary>Procedural FX (<c>Ravia.Fx</c>): Electric.</summary>
    Electric = 26,

    /// <summary>Procedural FX (<c>Ravia.Fx</c>): Fire.</summary>
    Fire = 27,

    /// <summary>Procedural FX (<c>Ravia.Fx</c>): Sparkles.</summary>
    Sparkles = 28,
}

/// <summary>Compositing stage of a <see cref="GpuFxDescriptor"/> matching Rust <c>abi_m13::FX_LAYER_*</c>.</summary>
public enum GpuFxLayerMode : byte
{
    /// <summary>Backdrop pass sampled behind node content.</summary>
    Backdrop = 0,

    /// <summary>Background fill pass replacing/blending node fill.</summary>
    Fill = 1,

    /// <summary>Foreground overlay pass composited above node children.</summary>
    Overlay = 2,
}

/// <summary>Feature bitflags packed into <see cref="GpuFxDescriptor.Flags"/> matching Rust <c>abi_m13::FX_FLAG_*</c>.</summary>
[Flags]
public enum GpuFxFlags : ushort
{
    /// <summary>No feature flags active.</summary>
    None = 0,

    /// <summary>Shader advances with <see cref="GpuFxDescriptor.TimeSeconds"/> (freezes under reduced motion / low power).</summary>
    TimeAnimated = 1 << 0,

    /// <summary>Apply 8-bit anti-banding IGN dither.</summary>
    Dither = 1 << 1,

    /// <summary>Apply procedural film grain noise.</summary>
    Grain = 1 << 2,

    /// <summary>Enable 3-tap R/G/B chromatic dispersion on Liquid Glass.</summary>
    ChromaticDispersion = 1 << 3,

    /// <summary>Enable Fresnel bevel specular rim on Liquid/Fluted Glass.</summary>
    FresnelRim = 1 << 4,

    /// <summary>Substitute <see cref="GpuFxDescriptor.Color0"/> / fallback fill when capability is disabled.</summary>
    ThemeAwareFallback = 1 << 5,
}

/// <summary>
/// Blittable GPU visual-FX descriptor (<c>64</c> bytes, align <c>4</c>) matching Rust
/// <c>abi_m13::GpuFxDescriptor</c> byte-for-byte.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct GpuFxDescriptor : IEquatable<GpuFxDescriptor>
{
    /// <summary>Maximum intensity clamped on sanitizing (<c>4.0</c>, allowing EDR headroom above <c>1.0</c>).</summary>
    public const float MaxIntensity = 4f;

    /// <summary>Effect discriminant (offset <c>0</c>).</summary>
    public GpuFxKind Kind;

    /// <summary>Compositing layer stage (offset <c>1</c>).</summary>
    public GpuFxLayerMode LayerMode;

    /// <summary>Effect feature bitflags (offset <c>2</c>).</summary>
    public GpuFxFlags Flags;

    /// <summary>Deterministic animation clock in seconds (offset <c>4</c>).</summary>
    public float TimeSeconds;

    /// <summary>Deterministic PRNG/noise seed (offset <c>8</c>).</summary>
    public float Seed;

    /// <summary>Master effect intensity (<c>[0, 4]</c>, offset <c>12</c>).</summary>
    public float Intensity;

    /// <summary>Kind-specific scalar parameter 0 (offset <c>16</c>).</summary>
    public float Param0;

    /// <summary>Kind-specific scalar parameter 1 (offset <c>20</c>).</summary>
    public float Param1;

    /// <summary>Kind-specific scalar parameter 2 (offset <c>24</c>).</summary>
    public float Param2;

    /// <summary>Kind-specific scalar parameter 3 (offset <c>28</c>).</summary>
    public float Param3;

    /// <summary>Primary / top-left theme-aware color token (offset <c>32</c>).</summary>
    public ColorToken Color0;

    /// <summary>Secondary / top-right theme-aware color token (offset <c>40</c>).</summary>
    public ColorToken Color1;

    /// <summary>Tertiary / bottom-right theme-aware color token (offset <c>48</c>).</summary>
    public ColorToken Color2;

    /// <summary>Quaternary / bottom-left theme-aware color token (offset <c>56</c>).</summary>
    public ColorToken Color3;

    /// <summary>True when <see cref="Kind"/> is not <see cref="GpuFxKind.None"/>.</summary>
    public readonly bool IsActive => Kind != GpuFxKind.None;

    /// <summary>Creates a 2D 4-corner Coons/bilinear Mesh Gradient descriptor (0 B GC).</summary>
    public static GpuFxDescriptor MeshGradient(
        ColorToken topLeft,
        ColorToken topRight,
        ColorToken bottomRight,
        ColorToken bottomLeft,
        float warp = 0f,
        bool dither = true) =>
        new()
        {
            Kind = GpuFxKind.MeshGradient,
            LayerMode = GpuFxLayerMode.Fill,
            Flags = (dither ? GpuFxFlags.Dither : GpuFxFlags.None) | GpuFxFlags.ThemeAwareFallback,
            Intensity = 1f,
            Param0 = SanitizeFinite(warp),
            Color0 = topLeft,
            Color1 = topRight,
            Color2 = bottomRight,
            Color3 = bottomLeft,
        };

    /// <summary>Returns <c>true</c> when <paramref name="kind"/> is a defined <see cref="GpuFxKind"/> discriminant matching Rust <c>abi_m13::is_valid_fx_kind</c>.</summary>
    public static bool IsValidKind(GpuFxKind kind)
    {
        byte raw = (byte)kind;
        return raw <= (byte)GpuFxKind.RingGlow ||
               (raw >= (byte)GpuFxKind.LiquidMetal && raw <= (byte)GpuFxKind.Sparkles);
    }

    /// <summary>Creates a Liquid Glass SDF backdrop refraction descriptor (0 B GC).</summary>
    /// <remarks>
    /// Parameter packing: <c>Param0 = bevelWidthPx</c>, <c>Param1 = refractionStrength</c>,
    /// <c>Param2 = dispersion</c>, <c>Param3 = fresnelIntensity</c>, <c>Seed = grainIntensity</c>.
    /// </remarks>
    public static GpuFxDescriptor LiquidGlass(
        float bevelWidthPx = 14f,
        float refractionStrength = 0.35f,
        float dispersion = 0.12f,
        float fresnelIntensity = 0.45f,
        ColorToken rimTint = default,
        float grainIntensity = 0f)
    {
        float safeBevel = MathF.Max(0f, SanitizeFinite(bevelWidthPx));
        float safeRefraction = Math.Clamp(SanitizeFinite(refractionStrength), 0f, 2f);
        float safeDispersion = Math.Clamp(SanitizeFinite(dispersion), 0f, 1f);
        float safeFresnel = Math.Clamp(SanitizeFinite(fresnelIntensity), 0f, 2f);
        float safeGrain = Math.Clamp(SanitizeFinite(grainIntensity), 0f, 1f);

        GpuFxFlags flags = GpuFxFlags.ThemeAwareFallback;
        if (safeDispersion > 1e-4f)
        {
            flags |= GpuFxFlags.ChromaticDispersion;
        }

        if (safeFresnel > 1e-4f)
        {
            flags |= GpuFxFlags.FresnelRim;
        }

        if (safeGrain > 1e-4f)
        {
            flags |= GpuFxFlags.Grain;
        }

        return new GpuFxDescriptor
        {
            Kind = GpuFxKind.LiquidGlass,
            LayerMode = GpuFxLayerMode.Backdrop,
            Flags = flags,
            Seed = safeGrain,
            Intensity = 1f,
            Param0 = safeBevel,
            Param1 = safeRefraction,
            Param2 = safeDispersion,
            Param3 = safeFresnel,
            Color0 = rimTint.IsVisible ? rimTint : ColorToken.FromHexRgba(0xFFFFFF66u),
            Color1 = ColorToken.Transparent,
            Color2 = ColorToken.Transparent,
            Color3 = ColorToken.Transparent,
        };
    }

    /// <summary>Creates a 1D sinusoidal Fluted Glass backdrop descriptor (0 B GC).</summary>
    public static GpuFxDescriptor FlutedGlass(
        float frequency = 24f,
        float amplitude = 0.25f,
        float angleRadians = 0f,
        float fresnelIntensity = 0.25f)
    {
        float safeFrequency = MathF.Max(1f, SanitizeFinite(frequency));
        float safeAmplitude = Math.Clamp(SanitizeFinite(amplitude), 0f, 2f);
        float safeAngle = SanitizeFinite(angleRadians);
        float safeFresnel = Math.Clamp(SanitizeFinite(fresnelIntensity), 0f, 2f);
        GpuFxFlags flags = GpuFxFlags.ThemeAwareFallback | (safeFresnel > 1e-4f ? GpuFxFlags.FresnelRim : GpuFxFlags.None);
        return new GpuFxDescriptor
        {
            Kind = GpuFxKind.FlutedGlass,
            LayerMode = GpuFxLayerMode.Backdrop,
            Flags = flags,
            Intensity = 1f,
            Param0 = safeFrequency,
            Param1 = safeAmplitude,
            Param2 = safeAngle,
            Param3 = safeFresnel,
            Color0 = ColorToken.FromHexRgba(0xFFFFFF44u),
            Color1 = ColorToken.Transparent,
            Color2 = ColorToken.Transparent,
            Color3 = ColorToken.Transparent,
        };
    }

    /// <summary>Sanitizes numeric, kind, and flag fields for safe native ABI submission (0 B GC).</summary>
    public readonly GpuFxDescriptor Sanitize()
    {
        GpuFxDescriptor copy = this;
        if (!IsValidKind(copy.Kind))
        {
            copy.Kind = GpuFxKind.None;
        }

        copy.Flags &= (GpuFxFlags)0x003F;
        if ((byte)copy.LayerMode > (byte)GpuFxLayerMode.Overlay)
        {
            copy.LayerMode = GpuFxLayerMode.Fill;
        }

        copy.TimeSeconds = SanitizeFinite(copy.TimeSeconds);
        copy.Seed = SanitizeFinite(copy.Seed);
        copy.Intensity = Math.Clamp(SanitizeFinite(copy.Intensity), 0f, MaxIntensity);
        copy.Param0 = SanitizeFinite(copy.Param0);
        copy.Param1 = SanitizeFinite(copy.Param1);
        copy.Param2 = SanitizeFinite(copy.Param2);
        copy.Param3 = SanitizeFinite(copy.Param3);
        return copy;
    }

    private static float SanitizeFinite(float v) => float.IsFinite(v) ? v : 0f;

    /// <inheritdoc />
    public readonly bool Equals(GpuFxDescriptor other) =>
        Kind == other.Kind &&
        LayerMode == other.LayerMode &&
        Flags == other.Flags &&
        BitConverter.SingleToInt32Bits(TimeSeconds) == BitConverter.SingleToInt32Bits(other.TimeSeconds) &&
        BitConverter.SingleToInt32Bits(Seed) == BitConverter.SingleToInt32Bits(other.Seed) &&
        BitConverter.SingleToInt32Bits(Intensity) == BitConverter.SingleToInt32Bits(other.Intensity) &&
        BitConverter.SingleToInt32Bits(Param0) == BitConverter.SingleToInt32Bits(other.Param0) &&
        BitConverter.SingleToInt32Bits(Param1) == BitConverter.SingleToInt32Bits(other.Param1) &&
        BitConverter.SingleToInt32Bits(Param2) == BitConverter.SingleToInt32Bits(other.Param2) &&
        BitConverter.SingleToInt32Bits(Param3) == BitConverter.SingleToInt32Bits(other.Param3) &&
        Color0.Equals(other.Color0) &&
        Color1.Equals(other.Color1) &&
        Color2.Equals(other.Color2) &&
        Color3.Equals(other.Color3);

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is GpuFxDescriptor other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode()
    {
        HashCode hash = default;
        hash.Add(Kind);
        hash.Add(LayerMode);
        hash.Add(Flags);
        hash.Add(BitConverter.SingleToInt32Bits(TimeSeconds));
        hash.Add(BitConverter.SingleToInt32Bits(Seed));
        hash.Add(BitConverter.SingleToInt32Bits(Intensity));
        hash.Add(BitConverter.SingleToInt32Bits(Param0));
        hash.Add(BitConverter.SingleToInt32Bits(Param1));
        hash.Add(BitConverter.SingleToInt32Bits(Param2));
        hash.Add(BitConverter.SingleToInt32Bits(Param3));
        hash.Add(Color0);
        hash.Add(Color1);
        hash.Add(Color2);
        hash.Add(Color3);
        return hash.ToHashCode();
    }

    /// <summary>Equality operator.</summary>
    public static bool operator ==(in GpuFxDescriptor left, in GpuFxDescriptor right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(in GpuFxDescriptor left, in GpuFxDescriptor right) => !left.Equals(right);
}

/// <summary>
/// Blittable analytic Gaussian inner shadow layer (<c>24</c> bytes, align <c>4</c>) matching Rust
/// <c>abi_m13::InnerShadow</c> byte-for-byte.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct InnerShadow : IEquatable<InnerShadow>
{
    /// <summary>Horizontal inset shadow offset in logical points (offset <c>0</c>).</summary>
    public float OffsetX;

    /// <summary>Vertical inset shadow offset in logical points (offset <c>4</c>).</summary>
    public float OffsetY;

    /// <summary>Gaussian blur radius in logical points (offset <c>8</c>).</summary>
    public float BlurPx;

    /// <summary>Inset spread contraction in logical points (offset <c>12</c>).</summary>
    public float SpreadPx;

    /// <summary>Shadow color token (offset <c>16</c>).</summary>
    public ColorToken Color;

    /// <summary>Creates a sanitized <see cref="InnerShadow"/>.</summary>
    public InnerShadow(float offsetX, float offsetY, float blurPx, float spreadPx, ColorToken color)
    {
        OffsetX = float.IsFinite(offsetX) ? offsetX : 0f;
        OffsetY = float.IsFinite(offsetY) ? offsetY : 0f;
        BlurPx = float.IsFinite(blurPx) && blurPx > 0f ? blurPx : 0f;
        SpreadPx = float.IsFinite(spreadPx) ? spreadPx : 0f;
        Color = color;
    }

    /// <inheritdoc />
    public readonly bool Equals(InnerShadow other) =>
        BitConverter.SingleToInt32Bits(OffsetX) == BitConverter.SingleToInt32Bits(other.OffsetX) &&
        BitConverter.SingleToInt32Bits(OffsetY) == BitConverter.SingleToInt32Bits(other.OffsetY) &&
        BitConverter.SingleToInt32Bits(BlurPx) == BitConverter.SingleToInt32Bits(other.BlurPx) &&
        BitConverter.SingleToInt32Bits(SpreadPx) == BitConverter.SingleToInt32Bits(other.SpreadPx) &&
        Color.Equals(other.Color);

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is InnerShadow other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() =>
        HashCode.Combine(
            BitConverter.SingleToInt32Bits(OffsetX),
            BitConverter.SingleToInt32Bits(OffsetY),
            BitConverter.SingleToInt32Bits(BlurPx),
            BitConverter.SingleToInt32Bits(SpreadPx),
            Color);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(InnerShadow left, InnerShadow right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(InnerShadow left, InnerShadow right) => !left.Equals(right);
}

/// <summary>Feature bitflags packed into <see cref="LightSceneDesc.Flags"/> matching Rust <c>abi_m13::LIGHT_SCENE_FLAG_*</c>.</summary>
[Flags]
public enum LightSceneFlags : ushort
{
    /// <summary>No scene flags active.</summary>
    None = 0,

    /// <summary>Automatically collect descendant node rounded-box occluders up to the scene cap.</summary>
    AutoCollectChildOccluders = 1 << 0,

    /// <summary>Cast 2.5D SDF soft shadows from occluders.</summary>
    EnableShadows = 1 << 1,

    /// <summary>Render surface specular highlights.</summary>
    EnableSpecular = 1 << 2,

    /// <summary>Clip lighting output strictly to the <c>&lt;LightScene&gt;</c> container bounds.</summary>
    ClipToSceneBounds = 1 << 3,
}

/// <summary>
/// Blittable scoped 2.5D SDF <c>&lt;LightScene&gt;</c> descriptor (<c>32</c> bytes, align <c>4</c>)
/// matching Rust <c>abi_m13::LightSceneDesc</c> byte-for-byte.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct LightSceneDesc : IEquatable<LightSceneDesc>
{
    /// <summary>Maximum lights per <see cref="LightSceneDesc"/> (<c>8</c>).</summary>
    public const ushort MaxLightsPerScene = 8;

    /// <summary>Maximum occluders per <see cref="LightSceneDesc"/> (<c>128</c>).</summary>
    public const ushort MaxOccludersPerScene = 128;

    /// <summary>Maximum sphere-trace steps (<c>32</c>).</summary>
    public const ushort MaxTraceSteps = 32;

    /// <summary>Default sphere-trace step count (<c>16</c>).</summary>
    public const ushort DefaultTraceSteps = 16;

    /// <summary>Default scoped light scene with soft shadows and scene-bounds clipping enabled.</summary>
    public static readonly LightSceneDesc Default = new()
    {
        AmbientColor = ColorToken.Transparent,
        AmbientIntensity = 0f,
        ShadowSoftness = 8f,
        MaxSteps = DefaultTraceSteps,
        Flags = LightSceneFlags.EnableShadows | LightSceneFlags.ClipToSceneBounds,
        ElevationScale = 1f,
    };

    /// <summary>Zero-based start index into <see cref="FramePacket.LightSources"/> (offset <c>0</c>).</summary>
    public ushort LightStart;

    /// <summary>Number of lights in this scene (<c>0..=8</c>, offset <c>2</c>).</summary>
    public ushort LightCount;

    /// <summary>Zero-based start index into <see cref="FramePacket.LightOccluders"/> (offset <c>4</c>).</summary>
    public ushort OccluderStart;

    /// <summary>Number of explicit occluders in this scene (<c>0..=128</c>, offset <c>6</c>).</summary>
    public ushort OccluderCount;

    /// <summary>Ambient light tint token (offset <c>8</c>).</summary>
    public ColorToken AmbientColor;

    /// <summary>Ambient fill intensity (<c>[0, 2]</c>, offset <c>16</c>).</summary>
    public float AmbientIntensity;

    /// <summary>Penumbra softness factor for 2D SDF soft shadows (offset <c>20</c>).</summary>
    public float ShadowSoftness;

    /// <summary>Sphere-trace step budget (<c>0</c> = default <c>16</c>, clamped <c>1..=32</c>, offset <c>24</c>).</summary>
    public ushort MaxSteps;

    /// <summary>Scene feature bitflags (offset <c>26</c>).</summary>
    public LightSceneFlags Flags;

    /// <summary>Default 2.5D elevation height scale in logical points (offset <c>28</c>).</summary>
    public float ElevationScale;

    /// <inheritdoc />
    public readonly bool Equals(LightSceneDesc other) =>
        LightStart == other.LightStart &&
        LightCount == other.LightCount &&
        OccluderStart == other.OccluderStart &&
        OccluderCount == other.OccluderCount &&
        AmbientColor.Equals(other.AmbientColor) &&
        BitConverter.SingleToInt32Bits(AmbientIntensity) == BitConverter.SingleToInt32Bits(other.AmbientIntensity) &&
        BitConverter.SingleToInt32Bits(ShadowSoftness) == BitConverter.SingleToInt32Bits(other.ShadowSoftness) &&
        MaxSteps == other.MaxSteps &&
        Flags == other.Flags &&
        BitConverter.SingleToInt32Bits(ElevationScale) == BitConverter.SingleToInt32Bits(other.ElevationScale);

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is LightSceneDesc other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode()
    {
        HashCode hash = default;
        hash.Add(LightStart);
        hash.Add(LightCount);
        hash.Add(OccluderStart);
        hash.Add(OccluderCount);
        hash.Add(AmbientColor);
        hash.Add(BitConverter.SingleToInt32Bits(AmbientIntensity));
        hash.Add(BitConverter.SingleToInt32Bits(ShadowSoftness));
        hash.Add(MaxSteps);
        hash.Add(Flags);
        hash.Add(BitConverter.SingleToInt32Bits(ElevationScale));
        return hash.ToHashCode();
    }
}

/// <summary>Light geometry kind stored in <see cref="LightSource.Kind"/> matching Rust <c>abi_m13::LIGHT_KIND_*</c>.</summary>
public enum LightKind : byte
{
    /// <summary>Omnidirectional point light.</summary>
    Point = 0,

    /// <summary>Directional cone spotlight.</summary>
    Spot = 1,

    /// <summary>Parallel directional light.</summary>
    Directional = 2,
}

/// <summary>Feature bitflags packed into <see cref="LightSource.Flags"/> matching Rust <c>abi_m13::LIGHT_SOURCE_FLAG_*</c>.</summary>
[Flags]
public enum LightSourceFlags : byte
{
    /// <summary>No flags active.</summary>
    None = 0,

    /// <summary>Light casts 2.5D SDF soft shadows.</summary>
    CastsShadows = 1 << 0,

    /// <summary>Position <c>(X, Y)</c> is relative to the owning <c>&lt;LightScene&gt;</c> container origin.</summary>
    SceneLocalCoords = 1 << 1,
}

/// <summary>
/// Blittable 2.5D light source (<c>48</c> bytes, align <c>4</c>) matching Rust <c>abi_m13::LightSource</c> byte-for-byte.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct LightSource : IEquatable<LightSource>
{
    /// <summary>Horizontal position in logical points (offset <c>0</c>).</summary>
    public float X;

    /// <summary>Vertical position in logical points (offset <c>4</c>).</summary>
    public float Y;

    /// <summary>Height above the UI plane in logical points (offset <c>8</c>).</summary>
    public float Z;

    /// <summary>Attenuation radius in logical points (offset <c>12</c>).</summary>
    public float Radius;

    /// <summary>Light intensity (<c>&gt; 1.0</c> supports EDR headroom, offset <c>16</c>).</summary>
    public float Intensity;

    /// <summary>Attenuation falloff exponent (offset <c>20</c>).</summary>
    public float Falloff;

    /// <summary>Spotlight/directional X vector component (offset <c>24</c>).</summary>
    public float DirX;

    /// <summary>Spotlight/directional Y vector component (offset <c>28</c>).</summary>
    public float DirY;

    /// <summary>Spotlight outer cone cosine (<c>&lt;= -1.0</c> for omnidirectional, offset <c>32</c>).</summary>
    public float ConeCosOuter;

    /// <summary>Light geometry kind (offset <c>36</c>).</summary>
    public LightKind Kind;

    /// <summary>Light feature flags (offset <c>37</c>).</summary>
    public LightSourceFlags Flags;

    /// <summary>Reserved alignment padding (always <c>0</c>, offset <c>38</c>).</summary>
    public ushort Reserved;

    /// <summary>Theme-aware light color token (offset <c>40</c>).</summary>
    public ColorToken Color;

    /// <summary>Creates a point <see cref="LightSource"/> (0 B GC).</summary>
    public static LightSource Point(
        float x,
        float y,
        ColorToken color,
        float z = 64f,
        float radius = 256f,
        float intensity = 1f,
        float falloff = 2f,
        bool castsShadows = true,
        bool sceneLocalCoords = true) =>
        new()
        {
            X = float.IsFinite(x) ? x : 0f,
            Y = float.IsFinite(y) ? y : 0f,
            Z = float.IsFinite(z) && z > 0f ? z : 64f,
            Radius = float.IsFinite(radius) && radius > 0f ? radius : 256f,
            Intensity = float.IsFinite(intensity) ? Math.Clamp(intensity, 0f, 8f) : 1f,
            Falloff = float.IsFinite(falloff) && falloff > 0f ? falloff : 2f,
            ConeCosOuter = -1f,
            Kind = LightKind.Point,
            Flags = (castsShadows ? LightSourceFlags.CastsShadows : LightSourceFlags.None)
                | (sceneLocalCoords ? LightSourceFlags.SceneLocalCoords : LightSourceFlags.None),
            Color = color,
        };

    /// <inheritdoc />
    public readonly bool Equals(LightSource other) =>
        BitConverter.SingleToInt32Bits(X) == BitConverter.SingleToInt32Bits(other.X) &&
        BitConverter.SingleToInt32Bits(Y) == BitConverter.SingleToInt32Bits(other.Y) &&
        BitConverter.SingleToInt32Bits(Z) == BitConverter.SingleToInt32Bits(other.Z) &&
        BitConverter.SingleToInt32Bits(Radius) == BitConverter.SingleToInt32Bits(other.Radius) &&
        BitConverter.SingleToInt32Bits(Intensity) == BitConverter.SingleToInt32Bits(other.Intensity) &&
        BitConverter.SingleToInt32Bits(Falloff) == BitConverter.SingleToInt32Bits(other.Falloff) &&
        BitConverter.SingleToInt32Bits(DirX) == BitConverter.SingleToInt32Bits(other.DirX) &&
        BitConverter.SingleToInt32Bits(DirY) == BitConverter.SingleToInt32Bits(other.DirY) &&
        BitConverter.SingleToInt32Bits(ConeCosOuter) == BitConverter.SingleToInt32Bits(other.ConeCosOuter) &&
        Kind == other.Kind &&
        Flags == other.Flags &&
        Reserved == other.Reserved &&
        Color.Equals(other.Color);

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is LightSource other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode()
    {
        HashCode hash = default;
        hash.Add(BitConverter.SingleToInt32Bits(X));
        hash.Add(BitConverter.SingleToInt32Bits(Y));
        hash.Add(BitConverter.SingleToInt32Bits(Z));
        hash.Add(BitConverter.SingleToInt32Bits(Radius));
        hash.Add(BitConverter.SingleToInt32Bits(Intensity));
        hash.Add(BitConverter.SingleToInt32Bits(Falloff));
        hash.Add(BitConverter.SingleToInt32Bits(DirX));
        hash.Add(BitConverter.SingleToInt32Bits(DirY));
        hash.Add(BitConverter.SingleToInt32Bits(ConeCosOuter));
        hash.Add(Kind);
        hash.Add(Flags);
        hash.Add(Color);
        return hash.ToHashCode();
    }
}

/// <summary>
/// Blittable 2.5D SDF light occluder (<c>32</c> bytes, align <c>4</c>) matching Rust
/// <c>abi_m13::LightOccluder</c> byte-for-byte.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct LightOccluder : IEquatable<LightOccluder>
{
    /// <summary>Target <see cref="ElementNode"/> index (<see cref="ElementNode.NoneIndex"/> = explicit rect below, offset <c>0</c>).</summary>
    public uint TargetNodeIndex;

    /// <summary>Explicit scene-local logical X coordinate (offset <c>4</c>).</summary>
    public float X;

    /// <summary>Explicit scene-local logical Y coordinate (offset <c>8</c>).</summary>
    public float Y;

    /// <summary>Explicit logical width (offset <c>12</c>).</summary>
    public float Width;

    /// <summary>Explicit logical height (offset <c>16</c>).</summary>
    public float Height;

    /// <summary>Rounded-box corner radius in logical points (offset <c>20</c>).</summary>
    public float CornerRadius;

    /// <summary>2.5D occluder height in logical points (offset <c>24</c>).</summary>
    public float Elevation;

    /// <summary>Shadow opacity in <c>[0, 1]</c> (offset <c>28</c>).</summary>
    public float Opacity;

    /// <summary>Creates a node-bound <see cref="LightOccluder"/> resolved post-layout by the renderer (0 B GC).</summary>
    public static LightOccluder FromNode(uint targetNodeIndex, float elevation = 8f, float opacity = 1f) =>
        new()
        {
            TargetNodeIndex = targetNodeIndex,
            Elevation = float.IsFinite(elevation) && elevation > 0f ? elevation : 0f,
            Opacity = float.IsFinite(opacity) ? Math.Clamp(opacity, 0f, 1f) : 1f,
        };

    /// <summary>Creates an explicit scene-local rounded-box <see cref="LightOccluder"/> (0 B GC).</summary>
    public static LightOccluder FromRect(
        float x,
        float y,
        float width,
        float height,
        float cornerRadius = 0f,
        float elevation = 8f,
        float opacity = 1f) =>
        new()
        {
            TargetNodeIndex = ElementNode.NoneIndex,
            X = float.IsFinite(x) ? x : 0f,
            Y = float.IsFinite(y) ? y : 0f,
            Width = float.IsFinite(width) && width > 0f ? width : 0f,
            Height = float.IsFinite(height) && height > 0f ? height : 0f,
            CornerRadius = float.IsFinite(cornerRadius) && cornerRadius > 0f ? cornerRadius : 0f,
            Elevation = float.IsFinite(elevation) && elevation > 0f ? elevation : 0f,
            Opacity = float.IsFinite(opacity) ? Math.Clamp(opacity, 0f, 1f) : 1f,
        };

    /// <inheritdoc />
    public readonly bool Equals(LightOccluder other) =>
        TargetNodeIndex == other.TargetNodeIndex &&
        BitConverter.SingleToInt32Bits(X) == BitConverter.SingleToInt32Bits(other.X) &&
        BitConverter.SingleToInt32Bits(Y) == BitConverter.SingleToInt32Bits(other.Y) &&
        BitConverter.SingleToInt32Bits(Width) == BitConverter.SingleToInt32Bits(other.Width) &&
        BitConverter.SingleToInt32Bits(Height) == BitConverter.SingleToInt32Bits(other.Height) &&
        BitConverter.SingleToInt32Bits(CornerRadius) == BitConverter.SingleToInt32Bits(other.CornerRadius) &&
        BitConverter.SingleToInt32Bits(Elevation) == BitConverter.SingleToInt32Bits(other.Elevation) &&
        BitConverter.SingleToInt32Bits(Opacity) == BitConverter.SingleToInt32Bits(other.Opacity);

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is LightOccluder other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() =>
        HashCode.Combine(
            TargetNodeIndex,
            BitConverter.SingleToInt32Bits(X),
            BitConverter.SingleToInt32Bits(Y),
            BitConverter.SingleToInt32Bits(Width),
            BitConverter.SingleToInt32Bits(Height),
            BitConverter.SingleToInt32Bits(CornerRadius),
            BitConverter.SingleToInt32Bits(Elevation),
            BitConverter.SingleToInt32Bits(Opacity));
}
