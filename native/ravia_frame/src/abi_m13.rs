//! Exact `#[repr(C)]` ABI types and `O(N)` validators for `M13` Visual FX, `<LightScene>`, and `M14` capabilities.

use std::mem::{align_of, offset_of, size_of};

use crate::abi::{
    ColorToken, FramePacket, RaviaStatus, ValidatedFramePacket, LITERAL_PALETTE_SENTINEL,
    NONE_INDEX,
};
use crate::abi_m6c::NodeEffectExt;
use crate::abi_validate::ranges_overlap_or_wrap;

/// Maximum [`GpuFxDescriptor`] side-table entries per half-arena (`256 × 64 B = 16,384 B`).
pub const MAX_FX_DESCRIPTORS: usize = 256;

/// Maximum [`InnerShadow`] side-table entries per half-arena (`256 × 24 B = 6,144 B`).
pub const MAX_INNER_SHADOWS: usize = 256;

/// Maximum [`LightSceneDesc`] side-table entries per half-arena (`16 × 32 B = 512 B`).
pub const MAX_LIGHT_SCENES: usize = 16;

/// Maximum [`LightSource`] side-table entries per half-arena (`64 × 48 B = 3,072 B`).
pub const MAX_LIGHT_SOURCES: usize = 64;

/// Maximum [`LightOccluder`] side-table entries per half-arena (`256 × 32 B = 8,192 B`).
pub const MAX_LIGHT_OCCLUDERS: usize = 256;

/// Maximum [`GpuFxDescriptor`] entries attached to a single node (`0..=4`).
pub const MAX_FX_DESCRIPTORS_PER_NODE: u8 = 4;

/// Maximum [`InnerShadow`] entries attached to a single node (`0..=3`).
pub const MAX_INNER_SHADOWS_PER_NODE: u8 = 3;

/// Maximum [`LightSource`] entries referenced by a single [`LightSceneDesc`] (`0..=8`).
pub const MAX_LIGHTS_PER_SCENE: u16 = 8;

/// Maximum [`LightOccluder`] entries referenced by a single [`LightSceneDesc`] (`0..=128`).
pub const MAX_OCCLUDERS_PER_SCENE: u16 = 128;

/// Maximum sphere-trace steps permitted on a [`LightSceneDesc`].
pub const MAX_LIGHT_TRACE_STEPS: u16 = 32;

/// Default sphere-trace step count when [`LightSceneDesc::max_steps`] is `0`.
pub const DEFAULT_LIGHT_TRACE_STEPS: u16 = 16;

/// [`FramePacket::frame_flags`] bit 4: OS Low Power Mode / Battery Saver is active.
pub const FRAME_FLAG_LOW_POWER_MODE: u32 = 1 << 4;

/// [`FramePacket::frame_flags`] bit 5: [`FramePacket::capability_mask`] is explicitly populated.
///
/// When unset (e.g., legacy zero-initialized test packets), [`ValidatedFramePacket::effective_capabilities`]
/// defaults to [`RENDER_CAP_ALL_GPU`].
pub const FRAME_FLAG_CAPABILITY_MASK_VALID: u32 = 1 << 5;

/// Capability flag: Dual-Kawase backdrop blur pass.
pub const RENDER_CAP_BACKDROP_BLUR: u32 = 1 << 0;
/// Capability flag: Liquid & Fluted Glass SDF backdrop refraction, dispersion, and Fresnel rim.
pub const RENDER_CAP_LIQUID_GLASS: u32 = 1 << 1;
/// Capability flag: 2D Coons/bilinear Mesh Gradient shader.
pub const RENDER_CAP_MESH_GRADIENT: u32 = 1 << 2;
/// Capability flag: Anti-banding dither and film grain shader.
pub const RENDER_CAP_DITHER_AND_GRAIN: u32 = 1 << 3;
/// Capability flag: Analytic Gaussian inner shadow pass.
pub const RENDER_CAP_INNER_SHADOW: u32 = 1 << 4;
/// Capability flag: Instanced shimmer and SDF border-beam pass.
pub const RENDER_CAP_SHIMMER_AND_BEAM: u32 = 1 << 5;
/// Capability flag: Opt-in `Ravia.Fx` procedural WGSL shaders.
pub const RENDER_CAP_PROCEDURAL_FX: u32 = 1 << 6;
/// Capability flag: Scoped 2.5D SDF sphere-traced `<LightScene>` pass.
pub const RENDER_CAP_SDF_LIGHTING: u32 = 1 << 7;
/// Capability flag: `<GpuViewport>` WGSL Compute dispatch.
pub const RENDER_CAP_COMPUTE_SHADERS: u32 = 1 << 8;
/// Capability flag: Extended Dynamic Range (`Rgba16Float` / headroom > `1.0`).
pub const RENDER_CAP_EXTENDED_DYNAMIC_RANGE: u32 = 1 << 9;
/// Capability flag: OS behind-window `<SystemMaterial>` vibrancy underlay.
pub const RENDER_CAP_SYSTEM_MATERIAL: u32 = 1 << 10;

/// Bitmask of all GPU capabilities (`0x0000_07FF`).
pub const RENDER_CAP_ALL_GPU: u32 = RENDER_CAP_BACKDROP_BLUR
    | RENDER_CAP_LIQUID_GLASS
    | RENDER_CAP_MESH_GRADIENT
    | RENDER_CAP_DITHER_AND_GRAIN
    | RENDER_CAP_INNER_SHADOW
    | RENDER_CAP_SHIMMER_AND_BEAM
    | RENDER_CAP_PROCEDURAL_FX
    | RENDER_CAP_SDF_LIGHTING
    | RENDER_CAP_COMPUTE_SHADERS
    | RENDER_CAP_EXTENDED_DYNAMIC_RANGE
    | RENDER_CAP_SYSTEM_MATERIAL;

/// Bitmask of standard GPU capabilities (without EDR or OS behind-window system materials).
pub const RENDER_CAP_STANDARD_GPU: u32 =
    RENDER_CAP_ALL_GPU & !(RENDER_CAP_EXTENDED_DYNAMIC_RANGE | RENDER_CAP_SYSTEM_MATERIAL);

/// [`GpuFxDescriptor::kind`] discriminants.
pub const FX_KIND_NONE: u8 = 0;
/// Analytical rounded-box SDF bezel refraction, dispersion, and Fresnel rim.
pub const FX_KIND_LIQUID_GLASS: u8 = 1;
/// 1D sinusoidal fluted-glass backdrop displacement.
pub const FX_KIND_FLUTED_GLASS: u8 = 2;
/// 2D 4-corner Coons/bilinear mesh gradient fill.
pub const FX_KIND_MESH_GRADIENT: u8 = 3;
/// Anti-banding IGN dither and/or film grain overlay.
pub const FX_KIND_DITHER_GRAIN: u8 = 4;
/// Sweeping specular shimmer highlight overlay.
pub const FX_KIND_SHIMMER: u8 = 5;
/// Animated SDF perimeter border-beam overlay.
pub const FX_KIND_BORDER_BEAM: u8 = 6;
/// Outer SDF ring glow highlight.
pub const FX_KIND_RING_GLOW: u8 = 7;
/// Procedural FX (`Ravia.Fx`): Liquid Metal.
pub const FX_KIND_LIQUID_METAL: u8 = 16;
/// Procedural FX (`Ravia.Fx`): Aurora.
pub const FX_KIND_AURORA: u8 = 17;
/// Procedural FX (`Ravia.Fx`): Metaballs.
pub const FX_KIND_METABALLS: u8 = 18;
/// Procedural FX (`Ravia.Fx`): Voronoi.
pub const FX_KIND_VORONOI: u8 = 19;
/// Procedural FX (`Ravia.Fx`): Swirl.
pub const FX_KIND_SWIRL: u8 = 20;
/// Procedural FX (`Ravia.Fx`): Waves.
pub const FX_KIND_WAVES: u8 = 21;
/// Procedural FX (`Ravia.Fx`): Halftone.
pub const FX_KIND_HALFTONE: u8 = 22;
/// Procedural FX (`Ravia.Fx`): Plastic.
pub const FX_KIND_PLASTIC: u8 = 23;
/// Procedural FX (`Ravia.Fx`): Neon Heat Glow.
pub const FX_KIND_NEON_HEAT_GLOW: u8 = 24;
/// Procedural FX (`Ravia.Fx`): Pulses.
pub const FX_KIND_PULSES: u8 = 25;
/// Procedural FX (`Ravia.Fx`): Electric.
pub const FX_KIND_ELECTRIC: u8 = 26;
/// Procedural FX (`Ravia.Fx`): Fire.
pub const FX_KIND_FIRE: u8 = 27;
/// Procedural FX (`Ravia.Fx`): Sparkles.
pub const FX_KIND_SPARKLES: u8 = 28;

/// [`GpuFxDescriptor::layer_mode`]: backdrop pass behind node content.
pub const FX_LAYER_BACKDROP: u8 = 0;
/// [`GpuFxDescriptor::layer_mode`]: background fill pass replacing/blending node fill.
pub const FX_LAYER_FILL: u8 = 1;
/// [`GpuFxDescriptor::layer_mode`]: foreground overlay pass drawn above node children.
pub const FX_LAYER_OVERLAY: u8 = 2;

/// [`GpuFxDescriptor::flags`] bit 0: shader advances with `time_seconds`.
pub const FX_FLAG_TIME_ANIMATED: u16 = 1 << 0;
/// [`GpuFxDescriptor::flags`] bit 1: apply 8-bit anti-banding IGN dither.
pub const FX_FLAG_DITHER: u16 = 1 << 1;
/// [`GpuFxDescriptor::flags`] bit 2: apply film grain noise.
pub const FX_FLAG_GRAIN: u16 = 1 << 2;
/// [`GpuFxDescriptor::flags`] bit 3: enable 3-tap R/G/B chromatic dispersion on Liquid Glass.
pub const FX_FLAG_CHROMATIC_DISPERSION: u16 = 1 << 3;
/// [`GpuFxDescriptor::flags`] bit 4: enable Fresnel bevel rim speculars on Liquid/Fluted Glass.
pub const FX_FLAG_FRESNEL_RIM: u16 = 1 << 4;
/// [`GpuFxDescriptor::flags`] bit 5: substitute `color0` / fallback fill when capability is disabled.
pub const FX_FLAG_THEME_AWARE_FALLBACK: u16 = 1 << 5;
/// Valid bitmask for [`GpuFxDescriptor::flags`].
pub const FX_VALID_FLAGS_MASK: u16 = 0x003F;

/// [`LightSceneDesc::flags`] bit 0: automatically collect descendant node occluders.
pub const LIGHT_SCENE_FLAG_AUTO_COLLECT_OCCLUDERS: u16 = 1 << 0;
/// [`LightSceneDesc::flags`] bit 1: cast 2.5D SDF soft shadows.
pub const LIGHT_SCENE_FLAG_ENABLE_SHADOWS: u16 = 1 << 1;
/// [`LightSceneDesc::flags`] bit 2: render specular highlights.
pub const LIGHT_SCENE_FLAG_ENABLE_SPECULAR: u16 = 1 << 2;
/// [`LightSceneDesc::flags`] bit 3: clip lighting output to the scene container bounds.
pub const LIGHT_SCENE_FLAG_CLIP_TO_SCENE_BOUNDS: u16 = 1 << 3;
/// Valid bitmask for [`LightSceneDesc::flags`].
pub const LIGHT_SCENE_VALID_FLAGS_MASK: u16 = 0x000F;

/// [`LightSource::kind`]: omnidirectional point light.
pub const LIGHT_KIND_POINT: u8 = 0;
/// [`LightSource::kind`]: directional cone spotlight.
pub const LIGHT_KIND_SPOT: u8 = 1;
/// [`LightSource::kind`]: parallel directional light.
pub const LIGHT_KIND_DIRECTIONAL: u8 = 2;

/// [`LightSource::flags`] bit 0: light casts SDF shadows.
pub const LIGHT_SOURCE_FLAG_CASTS_SHADOWS: u8 = 1 << 0;
/// [`LightSource::flags`] bit 1: `(x, y)` coordinates are relative to the `<LightScene>` origin.
pub const LIGHT_SOURCE_FLAG_SCENE_LOCAL_COORDS: u8 = 1 << 1;
/// Valid bitmask for [`LightSource::flags`].
pub const LIGHT_SOURCE_VALID_FLAGS_MASK: u8 = 0x03;

const TRANSPARENT_TOKEN: ColorToken = ColorToken {
    palette_index: LITERAL_PALETTE_SENTINEL,
    reserved: 0,
    literal_rgba8: 0,
};

/// Blittable GPU visual-FX descriptor (`64` bytes, align `4`) matching C# `Ravia.GpuFxDescriptor`.
#[repr(C)]
#[derive(Copy, Clone, Debug, PartialEq)]
pub struct GpuFxDescriptor {
    /// Effect discriminant (`FX_KIND_*`, offset `0`).
    pub kind: u8,
    /// Compositing layer (`FX_LAYER_*`: `0` Backdrop, `1` Fill, `2` Overlay, offset `1`).
    pub layer_mode: u8,
    /// Feature bitflags (`FX_FLAG_*`, offset `2`).
    pub flags: u16,
    /// Deterministic animation clock in seconds (offset `4`).
    pub time_seconds: f32,
    /// Deterministic PRNG/noise seed (offset `8`).
    pub seed: f32,
    /// Master effect intensity (`[0.0, 4.0]`; `> 1.0` supports EDR headroom, offset `12`).
    pub intensity: f32,
    /// Kind-specific scalar parameter 0 (offset `16`).
    pub param0: f32,
    /// Kind-specific scalar parameter 1 (offset `20`).
    pub param1: f32,
    /// Kind-specific scalar parameter 2 (offset `24`).
    pub param2: f32,
    /// Kind-specific scalar parameter 3 (offset `28`).
    pub param3: f32,
    /// Primary / top-left theme-aware color token (offset `32`).
    pub color0: ColorToken,
    /// Secondary / top-right theme-aware color token (offset `40`).
    pub color1: ColorToken,
    /// Tertiary / bottom-right theme-aware color token (offset `48`).
    pub color2: ColorToken,
    /// Quaternary / bottom-left theme-aware color token (offset `56`).
    pub color3: ColorToken,
}

impl Default for GpuFxDescriptor {
    fn default() -> Self {
        Self {
            kind: FX_KIND_NONE,
            layer_mode: FX_LAYER_BACKDROP,
            flags: 0,
            time_seconds: 0.0,
            seed: 0.0,
            intensity: 0.0,
            param0: 0.0,
            param1: 0.0,
            param2: 0.0,
            param3: 0.0,
            color0: TRANSPARENT_TOKEN,
            color1: TRANSPARENT_TOKEN,
            color2: TRANSPARENT_TOKEN,
            color3: TRANSPARENT_TOKEN,
        }
    }
}

/// Blittable analytic Gaussian inner shadow layer (`24` bytes, align `4`) matching C# `Ravia.InnerShadow`.
#[repr(C)]
#[derive(Copy, Clone, Debug, PartialEq)]
pub struct InnerShadow {
    /// Horizontal inset shadow offset in logical points (offset `0`).
    pub offset_x: f32,
    /// Vertical inset shadow offset in logical points (offset `4`).
    pub offset_y: f32,
    /// Gaussian blur radius in logical points (offset `8`).
    pub blur_px: f32,
    /// Inset spread contraction in logical points (offset `12`).
    pub spread_px: f32,
    /// Shadow color token (offset `16`).
    pub color: ColorToken,
}

impl Default for InnerShadow {
    fn default() -> Self {
        Self {
            offset_x: 0.0,
            offset_y: 0.0,
            blur_px: 0.0,
            spread_px: 0.0,
            color: TRANSPARENT_TOKEN,
        }
    }
}

/// Blittable scoped 2.5D SDF `<LightScene>` descriptor (`32` bytes, align `4`) matching C# `Ravia.LightSceneDesc`.
#[repr(C)]
#[derive(Copy, Clone, Debug, PartialEq)]
pub struct LightSceneDesc {
    /// Zero-based start index into `FramePacket::light_sources` (offset `0`).
    pub light_start: u16,
    /// Number of lights in this scene (`0..=8`, offset `2`).
    pub light_count: u16,
    /// Zero-based start index into `FramePacket::light_occluders` (offset `4`).
    pub occluder_start: u16,
    /// Number of explicit occluders in this scene (`0..=128`, offset `6`).
    pub occluder_count: u16,
    /// Ambient light tint token (offset `8`).
    pub ambient_color: ColorToken,
    /// Ambient fill intensity (`[0.0, 2.0]`, offset `16`).
    pub ambient_intensity: f32,
    /// Penumbra softness factor for 2D SDF soft shadows (offset `20`).
    pub shadow_softness: f32,
    /// Sphere-trace step budget (`0` = default `16`, clamped `1..=32`, offset `24`).
    pub max_steps: u16,
    /// Scene feature bitflags (`LIGHT_SCENE_FLAG_*`, offset `26`).
    pub flags: u16,
    /// Default 2.5D elevation height scale in logical points (offset `28`).
    pub elevation_scale: f32,
}

impl Default for LightSceneDesc {
    fn default() -> Self {
        Self {
            light_start: 0,
            light_count: 0,
            occluder_start: 0,
            occluder_count: 0,
            ambient_color: TRANSPARENT_TOKEN,
            ambient_intensity: 0.0,
            shadow_softness: 8.0,
            max_steps: DEFAULT_LIGHT_TRACE_STEPS,
            flags: LIGHT_SCENE_FLAG_ENABLE_SHADOWS | LIGHT_SCENE_FLAG_CLIP_TO_SCENE_BOUNDS,
            elevation_scale: 1.0,
        }
    }
}

/// Blittable 2.5D light source (`48` bytes, align `4`) matching C# `Ravia.LightSource`.
#[repr(C)]
#[derive(Copy, Clone, Debug, PartialEq)]
pub struct LightSource {
    /// Horizontal position in logical points (offset `0`).
    pub x: f32,
    /// Vertical position in logical points (offset `4`).
    pub y: f32,
    /// Height above the UI plane in logical points (offset `8`).
    pub z: f32,
    /// Attenuation radius in logical points (offset `12`).
    pub radius: f32,
    /// Light intensity (`> 1.0` supports EDR headroom, offset `16`).
    pub intensity: f32,
    /// Attenuation falloff exponent (offset `20`).
    pub falloff: f32,
    /// Spotlight/directional X vector component (offset `24`).
    pub dir_x: f32,
    /// Spotlight/directional Y vector component (offset `28`).
    pub dir_y: f32,
    /// Spotlight outer cone cosine (`<= -1.0` for omnidirectional, offset `32`).
    pub cone_cos_outer: f32,
    /// Light kind (`LIGHT_KIND_*`: `0` Point, `1` Spot, `2` Directional, offset `36`).
    pub kind: u8,
    /// Light feature flags (`LIGHT_SOURCE_FLAG_*`, offset `37`).
    pub flags: u8,
    /// Reserved alignment padding (must be `0`, offset `38`).
    pub reserved: u16,
    /// Theme-aware light color token (offset `40`).
    pub color: ColorToken,
}

impl Default for LightSource {
    fn default() -> Self {
        Self {
            x: 0.0,
            y: 0.0,
            z: 64.0,
            radius: 256.0,
            intensity: 1.0,
            falloff: 2.0,
            dir_x: 0.0,
            dir_y: 0.0,
            cone_cos_outer: -1.0,
            kind: LIGHT_KIND_POINT,
            flags: LIGHT_SOURCE_FLAG_CASTS_SHADOWS | LIGHT_SOURCE_FLAG_SCENE_LOCAL_COORDS,
            reserved: 0,
            color: TRANSPARENT_TOKEN,
        }
    }
}

/// Blittable 2.5D SDF light occluder (`32` bytes, align `4`) matching C# `Ravia.LightOccluder`.
#[repr(C)]
#[derive(Copy, Clone, Debug, PartialEq)]
pub struct LightOccluder {
    /// Target `ElementNode` index (`NONE_INDEX` = use explicit rect below; else `< node_count`, offset `0`).
    pub target_node_index: u32,
    /// Explicit scene-local logical X coordinate (offset `4`).
    pub x: f32,
    /// Explicit scene-local logical Y coordinate (offset `8`).
    pub y: f32,
    /// Explicit logical width (offset `12`).
    pub width: f32,
    /// Explicit logical height (offset `16`).
    pub height: f32,
    /// Rounded-box corner radius in logical points (offset `20`).
    pub corner_radius: f32,
    /// 2.5D occluder height in logical points (offset `24`).
    pub elevation: f32,
    /// Shadow opacity in `[0.0, 1.0]` (offset `28`).
    pub opacity: f32,
}

impl Default for LightOccluder {
    fn default() -> Self {
        Self {
            target_node_index: NONE_INDEX,
            x: 0.0,
            y: 0.0,
            width: 0.0,
            height: 0.0,
            corner_radius: 0.0,
            elevation: 8.0,
            opacity: 1.0,
        }
    }
}

/// Returns `true` when `kind` is a known `FX_KIND_*` discriminant.
#[must_use]
pub const fn is_valid_fx_kind(kind: u8) -> bool {
    matches!(
        kind,
        FX_KIND_NONE..=FX_KIND_RING_GLOW | FX_KIND_LIQUID_METAL..=FX_KIND_SPARKLES
    )
}

/// Validates and builds a safe slice over `FramePacket::fx_descriptors`.
///
/// # Safety
/// When `count > 0`, caller must guarantee `ptr` points to `count` initialized [`GpuFxDescriptor`]
/// values valid for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if `count > MAX_FX_DESCRIPTORS` or any entry carries an
/// invalid `kind`, `layer_mode`, or reserved flag bit, or [`RaviaStatus::NullPointer`] if `ptr` is
/// null or misaligned when `count > 0`.
pub unsafe fn validate_fx_descriptors<'a>(
    ptr: *const GpuFxDescriptor,
    count: u32,
) -> Result<&'a [GpuFxDescriptor], RaviaStatus> {
    let len = count as usize;
    if len > MAX_FX_DESCRIPTORS {
        return Err(RaviaStatus::InvalidPacket);
    }
    if len == 0 {
        return Ok(&[]);
    }
    if ptr.is_null() || !(ptr as usize).is_multiple_of(align_of::<GpuFxDescriptor>()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned pointer and bounded `len` checked above.
    let slice = unsafe { std::slice::from_raw_parts(ptr, len) };
    for fx in slice {
        if !is_valid_fx_kind(fx.kind)
            || fx.layer_mode > FX_LAYER_OVERLAY
            || (fx.flags & !FX_VALID_FLAGS_MASK) != 0
        {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    Ok(slice)
}

/// Validates and builds a safe slice over `FramePacket::inner_shadows`.
///
/// # Safety
/// When `count > 0`, caller must guarantee `ptr` points to `count` initialized [`InnerShadow`]
/// values valid for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if `count > MAX_INNER_SHADOWS`, or
/// [`RaviaStatus::NullPointer`] if `ptr` is null or misaligned when `count > 0`.
pub unsafe fn validate_inner_shadows<'a>(
    ptr: *const InnerShadow,
    count: u32,
) -> Result<&'a [InnerShadow], RaviaStatus> {
    let len = count as usize;
    if len > MAX_INNER_SHADOWS {
        return Err(RaviaStatus::InvalidPacket);
    }
    if len == 0 {
        return Ok(&[]);
    }
    if ptr.is_null() || !(ptr as usize).is_multiple_of(align_of::<InnerShadow>()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned pointer and bounded `len` checked above.
    Ok(unsafe { std::slice::from_raw_parts(ptr, len) })
}

/// Validates and builds a safe slice over `FramePacket::light_sources`.
///
/// # Safety
/// When `count > 0`, caller must guarantee `ptr` points to `count` initialized [`LightSource`]
/// values valid for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if `count > MAX_LIGHT_SOURCES` or any light has invalid
/// `kind`, `flags`, or non-zero `reserved`, or [`RaviaStatus::NullPointer`] if `ptr` is null/misaligned.
pub unsafe fn validate_light_sources<'a>(
    ptr: *const LightSource,
    count: u32,
) -> Result<&'a [LightSource], RaviaStatus> {
    let len = count as usize;
    if len > MAX_LIGHT_SOURCES {
        return Err(RaviaStatus::InvalidPacket);
    }
    if len == 0 {
        return Ok(&[]);
    }
    if ptr.is_null() || !(ptr as usize).is_multiple_of(align_of::<LightSource>()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned pointer and bounded `len` checked above.
    let slice = unsafe { std::slice::from_raw_parts(ptr, len) };
    for src in slice {
        if src.kind > LIGHT_KIND_DIRECTIONAL
            || (src.flags & !LIGHT_SOURCE_VALID_FLAGS_MASK) != 0
            || src.reserved != 0
        {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    Ok(slice)
}

/// Validates and builds a safe slice over `FramePacket::light_occluders`.
///
/// # Safety
/// When `count > 0`, caller must guarantee `ptr` points to `count` initialized [`LightOccluder`]
/// values valid for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if `count > MAX_LIGHT_OCCLUDERS`, or
/// [`RaviaStatus::NullPointer`] if `ptr` is null or misaligned when `count > 0`.
pub unsafe fn validate_light_occluders<'a>(
    ptr: *const LightOccluder,
    count: u32,
) -> Result<&'a [LightOccluder], RaviaStatus> {
    let len = count as usize;
    if len > MAX_LIGHT_OCCLUDERS {
        return Err(RaviaStatus::InvalidPacket);
    }
    if len == 0 {
        return Ok(&[]);
    }
    if ptr.is_null() || !(ptr as usize).is_multiple_of(align_of::<LightOccluder>()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned pointer and bounded `len` checked above.
    Ok(unsafe { std::slice::from_raw_parts(ptr, len) })
}

/// Validates and builds a safe slice over `FramePacket::light_scenes`, including cross-table
/// slice bounds into `light_sources` and `light_occluders`.
///
/// # Safety
/// When `count > 0`, caller must guarantee `ptr` points to `count` initialized [`LightSceneDesc`]
/// values valid for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if counts, flags, `max_steps`, or cross-table index
/// ranges are invalid, or [`RaviaStatus::NullPointer`] if `ptr` is null/misaligned when `count > 0`.
pub unsafe fn validate_light_scenes<'a>(
    ptr: *const LightSceneDesc,
    count: u32,
    light_source_count: usize,
    light_occluder_count: usize,
) -> Result<&'a [LightSceneDesc], RaviaStatus> {
    let len = count as usize;
    if len > MAX_LIGHT_SCENES {
        return Err(RaviaStatus::InvalidPacket);
    }
    if len == 0 {
        return Ok(&[]);
    }
    if ptr.is_null() || !(ptr as usize).is_multiple_of(align_of::<LightSceneDesc>()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned pointer and bounded `len` checked above.
    let slice = unsafe { std::slice::from_raw_parts(ptr, len) };
    for scene in slice {
        if scene.light_count > MAX_LIGHTS_PER_SCENE
            || scene.occluder_count > MAX_OCCLUDERS_PER_SCENE
            || scene.max_steps > MAX_LIGHT_TRACE_STEPS
            || (scene.flags & !LIGHT_SCENE_VALID_FLAGS_MASK) != 0
        {
            return Err(RaviaStatus::InvalidPacket);
        }
        if scene.light_count > 0 {
            let end = usize::from(scene.light_start)
                .checked_add(usize::from(scene.light_count))
                .ok_or(RaviaStatus::InvalidPacket)?;
            if end > light_source_count {
                return Err(RaviaStatus::InvalidPacket);
            }
        }
        if scene.occluder_count > 0 {
            let end = usize::from(scene.occluder_start)
                .checked_add(usize::from(scene.occluder_count))
                .ok_or(RaviaStatus::InvalidPacket)?;
            if end > light_occluder_count {
                return Err(RaviaStatus::InvalidPacket);
            }
        }
    }
    Ok(slice)
}

/// Validates every [`LightOccluder::target_node_index`] is either [`NONE_INDEX`] or `< node_count`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if any occluder targets an out-of-bounds node index.
pub fn validate_light_occluders_for_nodes(
    light_occluders: &[LightOccluder],
    node_count: usize,
) -> Result<(), RaviaStatus> {
    for occ in light_occluders {
        if occ.target_node_index != NONE_INDEX && (occ.target_node_index as usize) >= node_count {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    Ok(())
}

/// Validates every [`NodeEffectExt`] entry's M13 `inner_shadow_*`, `fx_descriptor_*`, and
/// `light_scene_index` ranges.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if any per-node cap or side-table bound is exceeded.
pub fn validate_node_effect_m13_entries(
    node_effects: &[NodeEffectExt],
    fx_descriptor_count: usize,
    inner_shadow_count: usize,
    light_scene_count: usize,
) -> Result<(), RaviaStatus> {
    for fx in node_effects {
        if fx.inner_shadow_count > MAX_INNER_SHADOWS_PER_NODE {
            return Err(RaviaStatus::InvalidPacket);
        }
        if fx.inner_shadow_count > 0 {
            let end = usize::from(fx.inner_shadow_start)
                .checked_add(usize::from(fx.inner_shadow_count))
                .ok_or(RaviaStatus::InvalidPacket)?;
            if end > inner_shadow_count {
                return Err(RaviaStatus::InvalidPacket);
            }
        }
        if fx.fx_descriptor_count > MAX_FX_DESCRIPTORS_PER_NODE {
            return Err(RaviaStatus::InvalidPacket);
        }
        if fx.fx_descriptor_count > 0 {
            let end = usize::from(fx.fx_descriptor_start)
                .checked_add(usize::from(fx.fx_descriptor_count))
                .ok_or(RaviaStatus::InvalidPacket)?;
            if end > fx_descriptor_count {
                return Err(RaviaStatus::InvalidPacket);
            }
        }
        if usize::from(fx.light_scene_index) > light_scene_count {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    Ok(())
}

/// Validates that all `M13` side-table buffers are disjoint from `layout_boxes_out`.
///
/// `counts` holds `[fx_descriptors, inner_shadows, light_scenes, light_sources, light_occluders]`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if any byte range wraps or overlaps `layout_boxes_out`.
pub fn validate_m13_buffers_disjoint(
    raw: &FramePacket,
    layout_addr: usize,
    layout_bytes: usize,
    counts: [usize; 5],
) -> Result<(), RaviaStatus> {
    let checks: [(usize, usize, usize); 5] = [
        (
            raw.fx_descriptors as usize,
            counts[0],
            size_of::<GpuFxDescriptor>(),
        ),
        (
            raw.inner_shadows as usize,
            counts[1],
            size_of::<InnerShadow>(),
        ),
        (
            raw.light_scenes as usize,
            counts[2],
            size_of::<LightSceneDesc>(),
        ),
        (
            raw.light_sources as usize,
            counts[3],
            size_of::<LightSource>(),
        ),
        (
            raw.light_occluders as usize,
            counts[4],
            size_of::<LightOccluder>(),
        ),
    ];
    for (addr, count, elem_size) in checks {
        if count > 0 {
            let bytes = count
                .checked_mul(elem_size)
                .ok_or(RaviaStatus::InvalidPacket)?;
            if ranges_overlap_or_wrap(layout_addr, layout_bytes, addr, bytes) {
                return Err(RaviaStatus::InvalidPacket);
            }
        }
    }
    Ok(())
}

impl<'a> ValidatedFramePacket<'a> {
    /// Returns the effective `RENDER_CAP_*` bitmask for this frame.
    ///
    /// Legacy zero-initialized packets (`FRAME_FLAG_CAPABILITY_MASK_VALID == 0`) default to
    /// [`RENDER_CAP_ALL_GPU`]; packets emitted by `FrameArena` set `FRAME_FLAG_CAPABILITY_MASK_VALID`
    /// so `capability_mask == 0` disables all GPU-only visual effects.
    #[must_use]
    pub const fn effective_capabilities(&self) -> u32 {
        if (self.frame_flags & FRAME_FLAG_CAPABILITY_MASK_VALID) != 0 {
            self.capability_mask & RENDER_CAP_ALL_GPU
        } else {
            RENDER_CAP_ALL_GPU
        }
    }

    /// Returns `true` when [`FRAME_FLAG_LOW_POWER_MODE`] is set on this frame.
    #[must_use]
    pub const fn is_low_power_mode(&self) -> bool {
        (self.frame_flags & FRAME_FLAG_LOW_POWER_MODE) != 0
    }

    /// Returns the contiguous [`GpuFxDescriptor`] slice owned by `fx`.
    #[must_use]
    pub fn fx_descriptors_for(&self, fx: &NodeEffectExt) -> &'a [GpuFxDescriptor] {
        let count = usize::from(fx.fx_descriptor_count);
        if count == 0 {
            return &[];
        }
        let start = usize::from(fx.fx_descriptor_start);
        let Some(end) = start.checked_add(count) else {
            return &[];
        };
        self.fx_descriptors.get(start..end).unwrap_or(&[])
    }

    /// Returns the contiguous [`InnerShadow`] slice owned by `fx`.
    #[must_use]
    pub fn inner_shadows_for(&self, fx: &NodeEffectExt) -> &'a [InnerShadow] {
        let count = usize::from(fx.inner_shadow_count);
        if count == 0 {
            return &[];
        }
        let start = usize::from(fx.inner_shadow_start);
        let Some(end) = start.checked_add(count) else {
            return &[];
        };
        self.inner_shadows.get(start..end).unwrap_or(&[])
    }

    /// Returns the optional [`LightSceneDesc`] attached to `fx`.
    #[must_use]
    pub fn light_scene_for(&self, fx: &NodeEffectExt) -> Option<&'a LightSceneDesc> {
        let one_based = usize::from(fx.light_scene_index);
        if one_based == 0 {
            return None;
        }
        self.light_scenes.get(one_based - 1)
    }

    /// Returns the contiguous [`LightSource`] slice owned by `scene`.
    #[must_use]
    pub fn light_sources_for(&self, scene: &LightSceneDesc) -> &'a [LightSource] {
        let count = usize::from(scene.light_count);
        if count == 0 {
            return &[];
        }
        let start = usize::from(scene.light_start);
        let Some(end) = start.checked_add(count) else {
            return &[];
        };
        self.light_sources.get(start..end).unwrap_or(&[])
    }

    /// Returns the contiguous [`LightOccluder`] slice owned by `scene`.
    #[must_use]
    pub fn light_occluders_for(&self, scene: &LightSceneDesc) -> &'a [LightOccluder] {
        let count = usize::from(scene.occluder_count);
        if count == 0 {
            return &[];
        }
        let start = usize::from(scene.occluder_start);
        let Some(end) = start.checked_add(count) else {
            return &[];
        };
        self.light_occluders.get(start..end).unwrap_or(&[])
    }
}

const _: () = {
    assert!(size_of::<GpuFxDescriptor>() == 64);
    assert!(align_of::<GpuFxDescriptor>() == 4);
    assert!(offset_of!(GpuFxDescriptor, kind) == 0);
    assert!(offset_of!(GpuFxDescriptor, layer_mode) == 1);
    assert!(offset_of!(GpuFxDescriptor, flags) == 2);
    assert!(offset_of!(GpuFxDescriptor, time_seconds) == 4);
    assert!(offset_of!(GpuFxDescriptor, seed) == 8);
    assert!(offset_of!(GpuFxDescriptor, intensity) == 12);
    assert!(offset_of!(GpuFxDescriptor, param0) == 16);
    assert!(offset_of!(GpuFxDescriptor, param1) == 20);
    assert!(offset_of!(GpuFxDescriptor, param2) == 24);
    assert!(offset_of!(GpuFxDescriptor, param3) == 28);
    assert!(offset_of!(GpuFxDescriptor, color0) == 32);
    assert!(offset_of!(GpuFxDescriptor, color1) == 40);
    assert!(offset_of!(GpuFxDescriptor, color2) == 48);
    assert!(offset_of!(GpuFxDescriptor, color3) == 56);

    assert!(size_of::<InnerShadow>() == 24);
    assert!(align_of::<InnerShadow>() == 4);
    assert!(offset_of!(InnerShadow, offset_x) == 0);
    assert!(offset_of!(InnerShadow, offset_y) == 4);
    assert!(offset_of!(InnerShadow, blur_px) == 8);
    assert!(offset_of!(InnerShadow, spread_px) == 12);
    assert!(offset_of!(InnerShadow, color) == 16);

    assert!(size_of::<LightSceneDesc>() == 32);
    assert!(align_of::<LightSceneDesc>() == 4);
    assert!(offset_of!(LightSceneDesc, light_start) == 0);
    assert!(offset_of!(LightSceneDesc, light_count) == 2);
    assert!(offset_of!(LightSceneDesc, occluder_start) == 4);
    assert!(offset_of!(LightSceneDesc, occluder_count) == 6);
    assert!(offset_of!(LightSceneDesc, ambient_color) == 8);
    assert!(offset_of!(LightSceneDesc, ambient_intensity) == 16);
    assert!(offset_of!(LightSceneDesc, shadow_softness) == 20);
    assert!(offset_of!(LightSceneDesc, max_steps) == 24);
    assert!(offset_of!(LightSceneDesc, flags) == 26);
    assert!(offset_of!(LightSceneDesc, elevation_scale) == 28);

    assert!(size_of::<LightSource>() == 48);
    assert!(align_of::<LightSource>() == 4);
    assert!(offset_of!(LightSource, x) == 0);
    assert!(offset_of!(LightSource, y) == 4);
    assert!(offset_of!(LightSource, z) == 8);
    assert!(offset_of!(LightSource, radius) == 12);
    assert!(offset_of!(LightSource, intensity) == 16);
    assert!(offset_of!(LightSource, falloff) == 20);
    assert!(offset_of!(LightSource, dir_x) == 24);
    assert!(offset_of!(LightSource, dir_y) == 28);
    assert!(offset_of!(LightSource, cone_cos_outer) == 32);
    assert!(offset_of!(LightSource, kind) == 36);
    assert!(offset_of!(LightSource, flags) == 37);
    assert!(offset_of!(LightSource, reserved) == 38);
    assert!(offset_of!(LightSource, color) == 40);

    assert!(size_of::<LightOccluder>() == 32);
    assert!(align_of::<LightOccluder>() == 4);
    assert!(offset_of!(LightOccluder, target_node_index) == 0);
    assert!(offset_of!(LightOccluder, x) == 4);
    assert!(offset_of!(LightOccluder, y) == 8);
    assert!(offset_of!(LightOccluder, width) == 12);
    assert!(offset_of!(LightOccluder, height) == 16);
    assert!(offset_of!(LightOccluder, corner_radius) == 20);
    assert!(offset_of!(LightOccluder, elevation) == 24);
    assert!(offset_of!(LightOccluder, opacity) == 28);

    assert!(size_of::<FramePacket>() == 280);
    assert!(align_of::<FramePacket>() == 8);
    assert!(offset_of!(FramePacket, fx_descriptors) == 216);
    assert!(offset_of!(FramePacket, inner_shadows) == 224);
    assert!(offset_of!(FramePacket, light_scenes) == 232);
    assert!(offset_of!(FramePacket, light_sources) == 240);
    assert!(offset_of!(FramePacket, light_occluders) == 248);
    assert!(offset_of!(FramePacket, fx_descriptor_count) == 256);
    assert!(offset_of!(FramePacket, inner_shadow_count) == 260);
    assert!(offset_of!(FramePacket, light_scene_count) == 264);
    assert!(offset_of!(FramePacket, light_source_count) == 268);
    assert!(offset_of!(FramePacket, light_occluder_count) == 272);
    assert!(offset_of!(FramePacket, capability_mask) == 276);
};
