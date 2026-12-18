using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia.WebGpu;

/// <summary>
/// Exact 112-byte instanced GPU visual-FX payload (<c>7 × vec4</c>, align <c>4</c>) matching
/// <c>native/ravia_native/src/gpu/fx_pass.rs::FxInstance</c> byte-for-byte.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct WebGpuFxInstance
{
    /// <summary>Exact binary ABI size in bytes (<c>112</c>).</summary>
    public const int SizeBytes = 112;

    // @location(0) rect_px: vec4<f32> (offset 0, 16 B)
    /// <summary>Physical pixel X coordinate.</summary>
    public float RectX;

    /// <summary>Physical pixel Y coordinate.</summary>
    public float RectY;

    /// <summary>Physical pixel width.</summary>
    public float RectWidth;

    /// <summary>Physical pixel height.</summary>
    public float RectHeight;

    // @location(1) radii_px: vec4<f32> (offset 16, 16 B)
    /// <summary>Top-left corner radius in physical px.</summary>
    public float RadiusTL;

    /// <summary>Top-right corner radius in physical px.</summary>
    public float RadiusTR;

    /// <summary>Bottom-right corner radius in physical px.</summary>
    public float RadiusBR;

    /// <summary>Bottom-left corner radius in physical px.</summary>
    public float RadiusBL;

    // @location(2) clip_rect_px: vec4<f32> (offset 32, 16 B — [min_x, min_y, max_x, max_y])
    /// <summary>Hierarchical physical clip minimum X.</summary>
    public float ClipMinX;

    /// <summary>Hierarchical physical clip minimum Y.</summary>
    public float ClipMinY;

    /// <summary>Hierarchical physical clip maximum X.</summary>
    public float ClipMaxX;

    /// <summary>Hierarchical physical clip maximum Y.</summary>
    public float ClipMaxY;

    // @location(3) fx_tsis: vec4<f32> (offset 48, 16 B)
    /// <summary>Effective deterministic animation clock in seconds (frozen to <c>0</c> under reduced motion / low power).</summary>
    public float TimeSeconds;

    /// <summary>Deterministic PRNG/noise seed.</summary>
    public float Seed;

    /// <summary>Clamped effect intensity (<c>[0, 4]</c>).</summary>
    public float Intensity;

    /// <summary>Effective DPI/transform scale factor.</summary>
    public float EffectScale;

    // @location(4) fx_params: vec4<f32> (offset 64, 16 B)
    /// <summary>Kind-specific scalar parameter 0 (pixel-scaled where applicable).</summary>
    public float Param0;

    /// <summary>Kind-specific scalar parameter 1 (pixel-scaled where applicable).</summary>
    public float Param1;

    /// <summary>Kind-specific scalar parameter 2.</summary>
    public float Param2;

    /// <summary>Kind-specific scalar parameter 3 (pixel-scaled where applicable).</summary>
    public float Param3;

    // @location(5) fx_meta: vec4<u32> (offset 80, 16 B)
    /// <summary>Packed <c>kind | (layer_mode &lt;&lt; 8) | (flags &lt;&lt; 16)</c>.</summary>
    public uint Meta0;

    /// <summary>Packed opacity and rotation / affine slot matching <see cref="WebGpuPrimitiveInstance.PackedEffects"/>.</summary>
    public uint PackedFx;

    /// <summary>Active 1-based ancestor rounded clip slot (<c>0..63</c>).</summary>
    public uint RoundedClipSlot;

    /// <summary>Packed 7-bit palette tags for <c>Color0..3</c>.</summary>
    public uint PaletteTags;

    // @location(6) color_lits: vec4<u32> (offset 96, 16 B)
    /// <summary>Literal RGBA8 (or theme alpha scale) for <c>Color0</c>.</summary>
    public uint ColorLit0;

    /// <summary>Literal RGBA8 (or theme alpha scale) for <c>Color1</c>.</summary>
    public uint ColorLit1;

    /// <summary>Literal RGBA8 (or theme alpha scale) for <c>Color2</c>.</summary>
    public uint ColorLit2;

    /// <summary>Literal RGBA8 (or theme alpha scale) for <c>Color3</c>.</summary>
    public uint ColorLit3;
}

/// <summary>
/// GPU-packed 2.5D light source (<c>64</c> bytes, align <c>4</c>) matching
/// <c>native/ravia_native/src/gpu/light_pass.rs::GpuLightSource</c> byte-for-byte.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct WebGpuLightSource
{
    /// <summary>Exact binary ABI size in bytes (<c>64</c>).</summary>
    public const int SizeBytes = 64;

    /// <summary>Physical X position in viewport pixels.</summary>
    public float PosX;

    /// <summary>Physical Y position in viewport pixels.</summary>
    public float PosY;

    /// <summary>Physical Z height above the UI plane.</summary>
    public float PosZ;

    /// <summary>Physical attenuation radius in pixels.</summary>
    public float RadiusPx;

    /// <summary>Transformed directional/spotlight X vector component.</summary>
    public float DirX;

    /// <summary>Transformed directional/spotlight Y vector component.</summary>
    public float DirY;

    /// <summary>Spotlight outer cone cosine (<c>[-1.0, 0.998]</c>).</summary>
    public float ConeCosOuter;

    /// <summary>Attenuation falloff exponent.</summary>
    public float Falloff;

    /// <summary>7-bit palette slot or literal sentinel (<c>0x7F</c>).</summary>
    public uint PaletteTag;

    /// <summary>Literal RGBA8 (or theme alpha override).</summary>
    public uint LiteralRgba8;

    /// <summary><see cref="LightKind"/> discriminant.</summary>
    public uint Kind;

    /// <summary><see cref="LightSourceFlags"/> bitflags.</summary>
    public uint Flags;

    /// <summary>Clamped light intensity.</summary>
    public float Intensity;

    /// <summary>WGSL 16-byte alignment padding.</summary>
    public float Pad0;

    /// <summary>WGSL 16-byte alignment padding.</summary>
    public float Pad1;

    /// <summary>WGSL 16-byte alignment padding.</summary>
    public float Pad2;
}

/// <summary>
/// GPU-packed 2.5D rounded-box SDF occluder (<c>32</c> bytes, align <c>4</c>) matching
/// <c>native/ravia_native/src/gpu/light_pass.rs::GpuLightOccluder</c> byte-for-byte.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct WebGpuLightOccluder
{
    /// <summary>Exact binary ABI size in bytes (<c>32</c>).</summary>
    public const int SizeBytes = 32;

    /// <summary>Physical center X in viewport pixels.</summary>
    public float CenterX;

    /// <summary>Physical center Y in viewport pixels.</summary>
    public float CenterY;

    /// <summary>Physical half-width in pixels.</summary>
    public float HalfWidth;

    /// <summary>Physical half-height in pixels.</summary>
    public float HalfHeight;

    /// <summary>Corner radius in physical pixels.</summary>
    public float CornerRadiusPx;

    /// <summary>2.5D elevation height in physical pixels.</summary>
    public float ElevationPx;

    /// <summary>Shadow occlusion opacity in <c>[0, 1]</c>.</summary>
    public float Opacity;

    /// <summary>WGSL 16-byte alignment padding.</summary>
    public float Pad;
}

/// <summary>
/// Complete <c>@group(1) @binding(0)</c> uniform payload for one scoped <c>&lt;LightScene&gt;</c>
/// (<c>4,736</c> bytes, align <c>4</c>) matching <c>native/ravia_native/src/gpu/light_pass.rs::LightSceneUniform</c>
/// byte-for-byte.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct WebGpuLightSceneUniform
{
    /// <summary>Maximum lights per scene (<c>8</c>).</summary>
    public const int MaxLights = LightSceneDesc.MaxLightsPerScene;

    /// <summary>Maximum occluders per scene (<c>128</c>).</summary>
    public const int MaxOccluders = LightSceneDesc.MaxOccludersPerScene;

    /// <summary>Maximum active <c>&lt;LightScene&gt;</c> passes per frame (<c>16</c>).</summary>
    public const int MaxScenesPerFrame = FrameArena.MaxLightScenes;

    /// <summary>Exact binary ABI size in bytes (<c>128 + 8 × 64 + 128 × 32 = 4,736</c>).</summary>
    public const int SizeBytes = 128 + (MaxLights * WebGpuLightSource.SizeBytes) + (MaxOccluders * WebGpuLightOccluder.SizeBytes);

    /// <summary>Byte offset of <see cref="LightsBytes"/> (<c>128</c>).</summary>
    public const int LightsByteOffset = 128;

    /// <summary>Byte offset of <see cref="OccludersBytes"/> (<c>640</c>).</summary>
    public const int OccludersByteOffset = 640;

    // scene_rect_px: vec4<f32> (offset 0)
    /// <summary>Scene bounding rect physical X.</summary>
    public float SceneRectX;

    /// <summary>Scene bounding rect physical Y.</summary>
    public float SceneRectY;

    /// <summary>Scene bounding rect physical width.</summary>
    public float SceneRectW;

    /// <summary>Scene bounding rect physical height.</summary>
    public float SceneRectH;

    // radii_px: vec4<f32> (offset 16)
    /// <summary>Scene top-left corner radius in physical px.</summary>
    public float RadiusTL;

    /// <summary>Scene top-right corner radius in physical px.</summary>
    public float RadiusTR;

    /// <summary>Scene bottom-right corner radius in physical px.</summary>
    public float RadiusBR;

    /// <summary>Scene bottom-left corner radius in physical px.</summary>
    public float RadiusBL;

    // clip_rect_px: vec4<f32> (offset 32 — [min_x, min_y, max_x, max_y])
    /// <summary>Ancestor clip minimum X in physical px.</summary>
    public float ClipMinX;

    /// <summary>Ancestor clip minimum Y in physical px.</summary>
    public float ClipMinY;

    /// <summary>Ancestor clip maximum X in physical px.</summary>
    public float ClipMaxX;

    /// <summary>Ancestor clip maximum Y in physical px.</summary>
    public float ClipMaxY;

    // inv_affine: vec4<f32> (offset 48)
    /// <summary>Inverse 2×2 affine element [0,0].</summary>
    public float InvA;

    /// <summary>Inverse 2×2 affine element [0,1].</summary>
    public float InvB;

    /// <summary>Inverse 2×2 affine element [1,0].</summary>
    public float InvC;

    /// <summary>Inverse 2×2 affine element [1,1].</summary>
    public float InvD;

    // ambient_meta: vec4<u32> (offset 64)
    /// <summary>Ambient color 7-bit palette slot or literal sentinel.</summary>
    public uint AmbientPaletteTag;

    /// <summary>Ambient color literal RGBA8 or alpha override.</summary>
    public uint AmbientLiteralRgba8;

    /// <summary>Active light source count (<c>0..=8</c>).</summary>
    public uint LightCount;

    /// <summary>Active occluder count (<c>0..=128</c>).</summary>
    public uint OccluderCount;

    // params: vec4<f32> (offset 80)
    /// <summary>Ambient fill intensity (<c>[0, 2]</c>).</summary>
    public float AmbientIntensity;

    /// <summary>Soft-shadow penumbra softness factor.</summary>
    public float ShadowSoftness;

    /// <summary>Effective sphere-trace step count (clamped to <c>8</c> under Low Power Mode).</summary>
    public float MaxSteps;

    /// <summary><see cref="LightSceneFlags"/> bitmask stored as <c>f32</c>.</summary>
    public float FlagsF32;

    // extra: vec4<f32> (offset 96)
    /// <summary>Default elevation scale factor.</summary>
    public float ElevationScale;

    /// <summary>Effective hierarchical opacity in <c>[0, 1]</c>.</summary>
    public float Opacity;

    /// <summary>Active 1-based ancestor rounded clip slot stored as <c>f32</c>.</summary>
    public float RoundedClipSlotF32;

    /// <summary>Anti-aliasing scale factor.</summary>
    public float AaScale;

    // quad_bounds_px: vec4<f32> (offset 112)
    /// <summary>Draw quad minimum X in physical px.</summary>
    public float QuadMinX;

    /// <summary>Draw quad minimum Y in physical px.</summary>
    public float QuadMinY;

    /// <summary>Draw quad maximum X in physical px.</summary>
    public float QuadMaxX;

    /// <summary>Draw quad maximum Y in physical px.</summary>
    public float QuadMaxY;

    /// <summary>Inline raw storage for up to 8 <see cref="WebGpuLightSource"/> records (offset <c>128</c>, <c>512 B</c>).</summary>
    public fixed byte LightsBytes[MaxLights * WebGpuLightSource.SizeBytes];

    /// <summary>Inline raw storage for up to 128 <see cref="WebGpuLightOccluder"/> records (offset <c>640</c>, <c>4,096 B</c>).</summary>
    public fixed byte OccludersBytes[MaxOccluders * WebGpuLightOccluder.SizeBytes];

    /// <summary>Writes <paramref name="light"/> into 0-based <paramref name="slot"/> (<c>0..7</c>) with 0 B GC.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetLight(int slot, in WebGpuLightSource light)
    {
        if ((uint)slot >= MaxLights)
        {
            return;
        }

        fixed (byte* p = LightsBytes)
        {
            ((WebGpuLightSource*)p)[slot] = light;
        }
    }

    /// <summary>Reads the <see cref="WebGpuLightSource"/> at 0-based <paramref name="slot"/> (<c>0..7</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly WebGpuLightSource GetLight(int slot)
    {
        if ((uint)slot >= MaxLights)
        {
            return default;
        }

        fixed (byte* p = LightsBytes)
        {
            return ((WebGpuLightSource*)p)[slot];
        }
    }

    /// <summary>Writes <paramref name="occluder"/> into 0-based <paramref name="slot"/> (<c>0..127</c>) with 0 B GC.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetOccluder(int slot, in WebGpuLightOccluder occluder)
    {
        if ((uint)slot >= MaxOccluders)
        {
            return;
        }

        fixed (byte* p = OccludersBytes)
        {
            ((WebGpuLightOccluder*)p)[slot] = occluder;
        }
    }

    /// <summary>Reads the <see cref="WebGpuLightOccluder"/> at 0-based <paramref name="slot"/> (<c>0..127</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly WebGpuLightOccluder GetOccluder(int slot)
    {
        if ((uint)slot >= MaxOccluders)
        {
            return default;
        }

        fixed (byte* p = OccludersBytes)
        {
            return ((WebGpuLightOccluder*)p)[slot];
        }
    }
}

/// <summary>
/// Exact 176-byte uniform payload matching <c>native/ravia_native/src/gpu/fx_glass.rs::BlurPassParams</c>
/// and <c>ravia-blur-kawase.wgsl::BlurPassParams</c> byte-for-byte.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct WebGpuBlurPassParams
{
    /// <summary>Exact binary ABI size in bytes (<c>176</c>).</summary>
    public const int SizeBytes = 176;

    // texel_and_offset: vec4<f32> (offset 0)
    /// <summary>Texel size X (<c>1 / src_w</c>) populated by Kawase sub-passes.</summary>
    public float TexelSizeX;

    /// <summary>Texel size Y (<c>1 / src_h</c>) populated by Kawase sub-passes.</summary>
    public float TexelSizeY;

    /// <summary>Kawase tap radius offset.</summary>
    public float KawaseOffset;

    /// <summary>Transparent edge decal flag (<c>1.0</c> for foreground blur decal).</summary>
    public float Decal;

    // rect_px: vec4<f32> (offset 16)
    /// <summary>Backdrop box physical X.</summary>
    public float RectX;

    /// <summary>Backdrop box physical Y.</summary>
    public float RectY;

    /// <summary>Backdrop box physical width.</summary>
    public float RectW;

    /// <summary>Backdrop box physical height.</summary>
    public float RectH;

    // radii_px: vec4<f32> (offset 32)
    /// <summary>Top-left corner radius in physical px.</summary>
    public float RadiusTL;

    /// <summary>Top-right corner radius in physical px.</summary>
    public float RadiusTR;

    /// <summary>Bottom-right corner radius in physical px.</summary>
    public float RadiusBR;

    /// <summary>Bottom-left corner radius in physical px.</summary>
    public float RadiusBL;

    // clip_rect_px: vec4<f32> (offset 48 — [min_x, min_y, max_x, max_y])
    /// <summary>Ancestor rectangular clip minimum X in physical px.</summary>
    public float ClipMinX;

    /// <summary>Ancestor rectangular clip minimum Y in physical px.</summary>
    public float ClipMinY;

    /// <summary>Ancestor rectangular clip maximum X in physical px.</summary>
    public float ClipMaxX;

    /// <summary>Ancestor rectangular clip maximum Y in physical px.</summary>
    public float ClipMaxY;

    // inv_affine: vec4<f32> (offset 64)
    /// <summary>Inverse 2×2 linear transform [0,0] (defaults to <c>1.0</c>).</summary>
    public float InvA;

    /// <summary>Inverse 2×2 linear transform [0,1] (defaults to <c>0.0</c>).</summary>
    public float InvB;

    /// <summary>Inverse 2×2 linear transform [1,0] (defaults to <c>0.0</c>).</summary>
    public float InvC;

    /// <summary>Inverse 2×2 linear transform [1,1] (defaults to <c>1.0</c>).</summary>
    public float InvD;

    // fx_params: vec4<f32> (offset 80)
    /// <summary>CSS Rec. 709 saturation multiplier.</summary>
    public float Saturation;

    /// <summary>Effective hierarchical opacity in <c>[0, 1]</c>.</summary>
    public float Opacity;

    /// <summary>Anti-aliasing scale factor.</summary>
    public float AaScale;

    /// <summary>Viewport physical width in pixels.</summary>
    public float ViewportWidthPx;

    // vp_and_clip: vec4<f32> (offset 96)
    /// <summary>Viewport physical height in pixels.</summary>
    public float ViewportHeightPx;

    /// <summary>1-based ancestor rounded clip slot stored as <c>f32</c>.</summary>
    public float RoundedClipSlotF32;

    /// <summary>Reserved padding.</summary>
    public float Reserved0;

    /// <summary>Reserved padding.</summary>
    public float Reserved1;

    // glass_meta: vec4<f32> (offset 112)
    /// <summary>Glass discriminant (<c>0</c> = none, <c>1</c> = Liquid Glass, <c>2</c> = Fluted Glass).</summary>
    public float GlassKind;

    /// <summary><see cref="GpuFxFlags"/> bitmask stored as <c>f32</c>.</summary>
    public float GlassFlags;

    /// <summary>Glass effect intensity (<c>[0, 4]</c>).</summary>
    public float GlassIntensity;

    /// <summary>Procedural film grain intensity (<c>[0, 1]</c>).</summary>
    public float GrainStrength;

    // glass_params: vec4<f32> (offset 128)
    /// <summary>Liquid: bevel width px; Fluted: rib frequency.</summary>
    public float GlassParam0;

    /// <summary>Liquid: refraction strength; Fluted: amplitude.</summary>
    public float GlassParam1;

    /// <summary>Liquid: RGB dispersion; Fluted: angle radians.</summary>
    public float GlassParam2;

    /// <summary>Liquid/Fluted: Fresnel bevel rim intensity.</summary>
    public float GlassParam3;

    // glass_rim_color: vec4<f32> (offset 144)
    /// <summary>Theme-resolved Fresnel rim tint red channel.</summary>
    public float RimColorR;

    /// <summary>Theme-resolved Fresnel rim tint green channel.</summary>
    public float RimColorG;

    /// <summary>Theme-resolved Fresnel rim tint blue channel.</summary>
    public float RimColorB;

    /// <summary>Theme-resolved Fresnel rim tint alpha channel.</summary>
    public float RimColorA;

    // glass_extra: vec4<f32> (offset 160)
    /// <summary>Effective DPI scale (<c>&gt;= 0.5</c>).</summary>
    public float DpiScale;

    /// <summary>Anti-banding IGN dither toggle (<c>0.0</c> or <c>1.0</c>).</summary>
    public float DitherEnabled;

    /// <summary>Deterministic noise seed.</summary>
    public float Seed;

    /// <summary>Maximum RGB output (<c>1.0</c> on SDR WebGPU).</summary>
    public float MaxRgb;

    /// <summary>Creates a default <see cref="WebGpuBlurPassParams"/> with identity <c>InvAffine = [1, 0, 0, 1]</c>.</summary>
    public static WebGpuBlurPassParams CreateDefault() => new()
    {
        InvA = 1f,
        InvB = 0f,
        InvC = 0f,
        InvD = 1f,
        Saturation = 1f,
        Opacity = 1f,
        AaScale = 1f,
        DpiScale = 1f,
        MaxRgb = 1f,
    };
}

/// <summary>
/// Exact 192-byte upload record for one segmented Dual-Kawase + Liquid/Fluted Glass backdrop pass
/// (<c>176 B</c> <see cref="WebGpuBlurPassParams"/> prefix + <c>16 B</c> pyramid metadata).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct WebGpuBackdropBlurUpload
{
    /// <summary>Exact binary ABI size in bytes (<c>192</c>).</summary>
    public const int SizeBytes = 192;

    /// <summary>Maximum backdrop blur/glass passes per frame matching native <c>MAX_BLUR_PASSES_PER_FRAME</c> (<c>16</c>).</summary>
    public const int MaxBlurPassesPerFrame = 16;

    /// <summary>Uniform parameters copied verbatim (bytes <c>[0..176]</c>) into the dynamic blur UBO slab.</summary>
    public WebGpuBlurPassParams Params;

    /// <summary>Physical blur sigma in pixels (offset <c>176</c>).</summary>
    public float BlurPx;

    /// <summary>Dual-Kawase pyramid octave depth (<c>0</c> = sharp glass using <c>scene_copy</c>, <c>1..4</c> = blurred, offset <c>180</c>).</summary>
    public uint KawaseLevels;

    /// <summary>Dual-Kawase tap radius offset (offset <c>184</c>).</summary>
    public float KawaseOffset;

    /// <summary>Reserved backdrop segment flags (offset <c>188</c>).</summary>
    public uint Flags;
}

/// <summary>Discriminator for a unified painter's-order <see cref="WebGpuRenderCommand"/>.</summary>
public enum WebGpuRenderCommandKind : uint
{
    /// <summary>Contiguous 80-byte primitive instances bound to the default/shelf bind group.</summary>
    PrimaryPrimitives = 0u,

    /// <summary>Contiguous 80-byte primitive instances bound to a standalone image or 2D canvas texture (<see cref="WebGpuRenderCommand.ResourceId"/>).</summary>
    StandaloneImage = 1u,

    /// <summary>Contiguous 80-byte primitive instances bound to an offscreen <c>&lt;GpuViewport&gt;</c> texture (<see cref="WebGpuRenderCommand.ResourceId"/>).</summary>
    ViewportTexture = 2u,

    /// <summary>Contiguous 112-byte Tier-1 <c>fx_core.wgsl</c> visual FX instances.</summary>
    FxCore = 3u,

    /// <summary>Contiguous 112-byte Tier-2 <c>fx_procedural.wgsl</c> procedural shader instances.</summary>
    FxProcedural = 4u,

    /// <summary>Vertexless <c>&lt;LightScene&gt;</c> floor pass (soft SDF shadows + lighting) for scene slot <see cref="WebGpuRenderCommand.FirstIndex"/>.</summary>
    LightSceneFloor = 5u,

    /// <summary>Vertexless <c>&lt;LightScene&gt;</c> post-children additive rim specular pass for scene slot <see cref="WebGpuRenderCommand.FirstIndex"/>.</summary>
    LightSceneSpecular = 6u,

    /// <summary>Segmented Dual-Kawase + Liquid/Fluted Glass backdrop composite for blur slot <see cref="WebGpuRenderCommand.FirstIndex"/>.</summary>
    BackdropBlurSegment = 7u,
}

/// <summary>
/// Exact 16-byte blittable unified painter's-order command passed to <see cref="IWebGpuBackend.SubmitExtendedFrame"/>
/// so primitives, FX, <c>&lt;LightScene&gt;</c>, <c>&lt;GpuViewport&gt;</c>, and segmented backdrop blur compose in exact native order (0 B GC).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct WebGpuRenderCommand : IEquatable<WebGpuRenderCommand>
{
    /// <summary>Exact binary ABI size in bytes (<c>16</c>).</summary>
    public const int SizeBytes = 16;

    /// <summary>Command discriminant (offset <c>0</c>).</summary>
    public WebGpuRenderCommandKind Kind;

    /// <summary>First instance index (or scene/blur slot index, offset <c>4</c>).</summary>
    public uint FirstIndex;

    /// <summary>Instance count (<c>1</c> for light/blur commands, offset <c>8</c>).</summary>
    public uint Count;

    /// <summary>Optional standalone image ID or viewport handle ID (offset <c>12</c>).</summary>
    public uint ResourceId;

    /// <summary>Creates a <see cref="WebGpuRenderCommand"/>.</summary>
    public WebGpuRenderCommand(WebGpuRenderCommandKind kind, uint firstIndex, uint count, uint resourceId = 0u)
    {
        Kind = kind;
        FirstIndex = firstIndex;
        Count = count;
        ResourceId = resourceId;
    }

    /// <inheritdoc />
    public readonly bool Equals(WebGpuRenderCommand other) =>
        Kind == other.Kind &&
        FirstIndex == other.FirstIndex &&
        Count == other.Count &&
        ResourceId == other.ResourceId;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is WebGpuRenderCommand other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(Kind, FirstIndex, Count, ResourceId);
}

/// <summary>Zero-allocation diagnostic snapshot of M13 visual FX, glass, lighting, and viewport compute metrics.</summary>
public readonly record struct WebGpuM13Metrics(
    int FxCoreInstanceCount,
    int FxProceduralInstanceCount,
    int InnerShadowInstanceCount,
    int BackdropBlurCount,
    int LiquidGlassCount,
    int FlutedGlassCount,
    int DegradedBackdropCount,
    int LightSceneCount,
    int LightDrawCount,
    int ViewportCompositeCount,
    int ComputeDispatchCount);
