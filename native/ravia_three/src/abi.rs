//! `#[repr(C)]` flush ABI shared with C# `Ravia.Three` (plan `m10a` F1b §6.1).
//!
//! `abi_version` 2 adds lights, fog and lit material parameters (plan `m10b` §6); `abi_version` 3
//! adds textures, material maps and the `uv1` attribute (plan `m10b` F2b delta §6).
//!
//! Every struct is little-endian, blittable, and mirrored field-for-field by
//! `src/Ravia.Three/Interop/ThreeAbi.cs`. Sizes and offsets are pinned by `const` assertions below;
//! C# checks the same table with `Unsafe.SizeOf`/`Marshal.OffsetOf` and against
//! `ravia_three_abi_sizes`.

use std::mem::{align_of, offset_of, size_of};

/// ABI version carried in [`RaviaThreeFrameDesc::abi_version`].
pub const ABI_VERSION: u32 = 5;
/// A cached device is ready to accept dynamic resources.
pub const INFO_DEVICE_READY: u32 = 1 << 16;

pub use crate::shadow_abi::RaviaThreeShadow;

/// [`RaviaThreeDrawItem::flags`]: the object is frustum culled (`Object3D.frustumCulled`).
pub const ITEM_FRUSTUM_CULLED: u32 = 1 << 0;
/// [`RaviaThreeDrawItem::flags`]: `matrixWorld` has a negative determinant (mirrored transform).
pub const ITEM_NEGATIVE_DETERMINANT: u32 = 1 << 1;
/// [`RaviaThreeDrawItem::draw_count`] value meaning "the whole geometry" (three.js `Infinity`).
pub const DRAW_COUNT_ALL: u32 = u32::MAX;

/// [`RaviaThreeMaterialRecord::kind`]: `MeshBasicMaterial`.
pub const MATERIAL_BASIC: u32 = 0;
/// [`RaviaThreeMaterialRecord::kind`]: `MeshNormalMaterial`.
pub const MATERIAL_NORMAL: u32 = 1;
/// [`RaviaThreeMaterialRecord::kind`]: `MeshDepthMaterial` (accepted, not rendered in `F1b-1`).
pub const MATERIAL_DEPTH: u32 = 2;
/// [`RaviaThreeMaterialRecord::kind`]: `MeshLambertMaterial`.
pub const MATERIAL_LAMBERT: u32 = 3;
/// [`RaviaThreeMaterialRecord::kind`]: `MeshPhongMaterial`.
pub const MATERIAL_PHONG: u32 = 4;
/// [`RaviaThreeMaterialRecord::kind`]: `MeshStandardMaterial`.
pub const MATERIAL_STANDARD: u32 = 5;
/// [`RaviaThreeMaterialRecord::kind`]: `MeshPhysicalMaterial`.
pub const MATERIAL_PHYSICAL: u32 = 6;
/// [`RaviaThreeMaterialRecord::kind`]: `MeshToonMaterial`.
pub const MATERIAL_TOON: u32 = 7;
/// [`RaviaThreeMaterialRecord::kind`]: `MeshMatcapMaterial`.
pub const MATERIAL_MATCAP: u32 = 8;
/// three.js `BasicDepthPacking`: the only `MeshDepthMaterial` packing rendered (others are skipped).
pub const DEPTH_PACKING_BASIC: u32 = 3200;

/// [`RaviaThreeMaterialRecord::side`]: three.js `FrontSide`.
pub const SIDE_FRONT: u32 = 0;
/// [`RaviaThreeMaterialRecord::side`]: three.js `BackSide`.
pub const SIDE_BACK: u32 = 1;
/// [`RaviaThreeMaterialRecord::side`]: three.js `DoubleSide`.
pub const SIDE_DOUBLE: u32 = 2;

/// [`RaviaThreeMaterialRecord::flags`]: `material.transparent`.
pub const MAT_TRANSPARENT: u32 = 1 << 0;
/// [`RaviaThreeMaterialRecord::flags`]: `material.depthTest`.
pub const MAT_DEPTH_TEST: u32 = 1 << 1;
/// [`RaviaThreeMaterialRecord::flags`]: `material.depthWrite`.
pub const MAT_DEPTH_WRITE: u32 = 1 << 2;
/// [`RaviaThreeMaterialRecord::flags`]: `material.wireframe`.
pub const MAT_WIREFRAME: u32 = 1 << 3;
/// [`RaviaThreeMaterialRecord::flags`]: `material.vertexColors`.
pub const MAT_VERTEX_COLORS: u32 = 1 << 4;
/// [`RaviaThreeMaterialRecord::flags`]: `material.flatShading`.
pub const MAT_FLAT_SHADING: u32 = 1 << 5;
/// [`RaviaThreeMaterialRecord::flags`]: `material.visible`.
pub const MAT_VISIBLE: u32 = 1 << 6;
/// [`RaviaThreeMaterialRecord::flags`]: `material.fog` (scene fog applies).
pub const MAT_FOG: u32 = 1 << 7;
/// [`RaviaThreeMaterialRecord::flags`]: `map` is a distance page of 3D text.
pub const MAT_SDF: u32 = 1 << 8;
/// [`RaviaThreeMaterialRecord::flags`]: `map` is a colour page of 3D text.
pub const MAT_TEXT_COLOR: u32 = 1 << 9;

/// Number of `params` floats copied into the per-draw uniform (7 × `vec4`).
pub const MATERIAL_PARAMS_USED: usize = 28;
/// First `params` float that must be 0 in `F2a` (plan m10b §6.2: indices 25–35 are reserved).
pub const MATERIAL_PARAMS_RESERVED_FROM: usize = 25;

/// [`RaviaThreeLight::kind`]: `AmbientLight`.
pub const LIGHT_AMBIENT: u32 = 0;
/// [`RaviaThreeLight::kind`]: `HemisphereLight`.
pub const LIGHT_HEMISPHERE: u32 = 1;
/// [`RaviaThreeLight::kind`]: `DirectionalLight`.
pub const LIGHT_DIRECTIONAL: u32 = 2;
/// [`RaviaThreeLight::kind`]: `PointLight`.
pub const LIGHT_POINT: u32 = 3;
/// [`RaviaThreeLight::kind`]: `SpotLight`.
pub const LIGHT_SPOT: u32 = 4;
/// Most non-ambient lights drawn per frame (plan m10b L5); later lights are skipped and counted once.
pub const MAX_LIGHTS: usize = 128;

/// [`RaviaThreeFrameDesc::fog_kind`]: no fog.
pub const FOG_NONE: u32 = 0;
/// [`RaviaThreeFrameDesc::fog_kind`]: `Fog` (linear).
pub const FOG_LINEAR: u32 = 1;
/// [`RaviaThreeFrameDesc::fog_kind`]: `FogExp2`.
pub const FOG_EXP2: u32 = 2;

/// [`RaviaThreeUpload::attribute`]: `position` (`f32` × 3).
pub const ATTR_POSITION: u32 = 0;
/// [`RaviaThreeUpload::attribute`]: `normal` (`f32` × 3).
pub const ATTR_NORMAL: u32 = 1;
/// [`RaviaThreeUpload::attribute`]: `uv` (`f32` × 2).
pub const ATTR_UV: u32 = 2;
/// [`RaviaThreeUpload::attribute`]: `color` (`f32` × 3 or 4).
pub const ATTR_COLOR: u32 = 3;
/// [`RaviaThreeUpload::attribute`]: the index (`u16` or `u32` × 1).
pub const ATTR_INDEX: u32 = 4;
/// [`RaviaThreeUpload::attribute`]: `uv1` (`f32` × 2), the second UV channel (v3).
pub const ATTR_UV1: u32 = 5;

/// [`RaviaThreeUpload::component`]: `f32`.
pub const COMPONENT_F32: u32 = 0;
/// [`RaviaThreeUpload::component`]: `u16`.
pub const COMPONENT_U16: u32 = 1;
/// [`RaviaThreeUpload::component`]: `u32`.
pub const COMPONENT_U32: u32 = 2;

/// [`RaviaThreeRelease::kind`]: a geometry slot.
pub const RELEASE_GEOMETRY: u32 = 0;
/// [`RaviaThreeRelease::kind`]: a material slot (also drops its material maps, v3).
pub const RELEASE_MATERIAL: u32 = 1;
/// [`RaviaThreeRelease::kind`]: a texture slot (v3).
pub const RELEASE_TEXTURE: u32 = 2;

/// [`RaviaThreeInfo::flags`]: targets were degraded (MSAA fell back to 1×).
pub const INFO_DEGRADED: u32 = 1 << 0;
/// [`RaviaThreeInfo::flags`]: the target budget floor was hit (`F1b-2`; never set in `F1b-1`).
pub const INFO_OVER_BUDGET: u32 = 1 << 1;
/// [`RaviaThreeInfo::flags`]: no device is cached yet, so this submit's uploads were not consumed;
/// C# keeps them dirty and re-sends them on the next submit.
pub const INFO_UPLOADS_DEFERRED: u32 = 1 << 2;
/// [`RaviaThreeInfo::flags`]: the C# texture budget skipped an upload (plan F2b D10). Native never
/// sets it: C# ORs it in after reading the info; the constant is here for parity with `ThreeAbi.cs`.
pub const INFO_TEXTURES_OVER_BUDGET: u32 = 1 << 3;

/// [`RaviaThreeFrameDesc::flags`]: `renderer.autoClear`.
pub const FRAME_AUTO_CLEAR: u32 = 1 << 0;
/// [`RaviaThreeFrameDesc::flags`]: `renderer.sortObjects`.
pub const FRAME_SORT_OBJECTS: u32 = 1 << 1;
/// [`RaviaThreeFrameDesc::flags`]: `alpha` (transparent drawing buffer; `false` → opaque output).
pub const FRAME_ALPHA: u32 = 1 << 2;
/// [`RaviaThreeFrameDesc::flags`]: multisampled (4×) targets (`antialias` or `samples > 0`).
/// Ravia addition within the existing `flags` word (no field change).
pub const FRAME_MULTISAMPLE: u32 = 1 << 3;

/// [`RaviaThreeFrameDesc::tone_mapping`]: three.js `NoToneMapping`.
pub const TONE_MAPPING_NONE: u32 = 0;
/// [`RaviaThreeFrameDesc::tone_mapping`]: three.js `LinearToneMapping`.
pub const TONE_MAPPING_LINEAR: u32 = 1;
/// [`RaviaThreeFrameDesc::tone_mapping`]: three.js `ReinhardToneMapping`.
pub const TONE_MAPPING_REINHARD: u32 = 2;
/// [`RaviaThreeFrameDesc::tone_mapping`]: three.js `CineonToneMapping`.
pub const TONE_MAPPING_CINEON: u32 = 3;
/// [`RaviaThreeFrameDesc::tone_mapping`]: three.js `ACESFilmicToneMapping`.
pub const TONE_MAPPING_ACES_FILMIC: u32 = 4;
/// [`RaviaThreeFrameDesc::tone_mapping`]: three.js `CustomToneMapping` (rendered as none, counted as an error).
pub const TONE_MAPPING_CUSTOM: u32 = 5;
/// [`RaviaThreeFrameDesc::tone_mapping`]: three.js `AgXToneMapping`.
pub const TONE_MAPPING_AGX: u32 = 6;
/// [`RaviaThreeFrameDesc::tone_mapping`]: three.js `NeutralToneMapping`.
pub const TONE_MAPPING_NEUTRAL: u32 = 7;

/// [`RaviaThreeFrameDesc::output_color_space`]: three.js `NoColorSpace`.
pub const COLOR_SPACE_NONE: u32 = 0;
/// [`RaviaThreeFrameDesc::output_color_space`]: three.js `SRGBColorSpace`.
pub const COLOR_SPACE_SRGB: u32 = 1;
/// [`RaviaThreeFrameDesc::output_color_space`]: three.js `LinearSRGBColorSpace`.
pub const COLOR_SPACE_LINEAR_SRGB: u32 = 2;

/// [`RaviaThreeTexture::format`]: RGBA, `u8` × 4 (`RGBAFormat` + `UnsignedByteType`).
pub const TEX_RGBA8: u32 = 0;
/// [`RaviaThreeTexture::format`]: red, `u8` (`RedFormat` + `UnsignedByteType`).
pub const TEX_R8: u32 = 1;
/// [`RaviaThreeTexture::format`]: red-green, `u8` × 2 (`RGFormat` + `UnsignedByteType`).
pub const TEX_RG8: u32 = 2;
/// [`RaviaThreeTexture::format`]: RGBA, IEEE half × 4 (`RGBAFormat` + `HalfFloatType`).
pub const TEX_RGBA16F: u32 = 3;
/// [`RaviaThreeTexture::format`]: RGBA, `f32` × 4 (`RGBAFormat` + `FloatType`); converted to
/// `Rgba16Float` at upload (plan F2b D3, Partial).
pub const TEX_RGBA32F: u32 = 4;
/// [`RaviaThreeTexture::format`]: red, `f32` (`RedFormat` + `FloatType`); converted to `R16Float`.
pub const TEX_R32F: u32 = 5;
/// [`RaviaThreeTexture::format`]: red, IEEE half (`RedFormat` + `HalfFloatType`).
pub const TEX_R16F: u32 = 6;
/// [`RaviaThreeTexture::format`]: precompressed ASTC 4×4 chain (plan F3a-3 K5), 16 B per block.
pub const TEX_ASTC4X4: u32 = 7;
/// [`RaviaThreeTexture::format`]: precompressed BC7 chain, 16 B per 4×4 block.
pub const TEX_BC7: u32 = 8;
/// [`RaviaThreeTexture::format`]: precompressed ETC2 RGBA8 (EAC alpha) chain, 16 B per 4×4 block.
pub const TEX_ETC2_RGBA8: u32 = 9;
/// [`RaviaThreeTexture::format`]: explicit RGBA8 level chain (no generation), 4 B per texel.
///
/// For IDs 7–10 `byte_len` is level 0 only or the exact full chain, largest level first, and
/// `TEXF_*` flags other than [`TEXF_SHARE`] are rejected.
pub const TEX_RGBA8_CHAIN: u32 = 10;

/// [`RaviaThreeTexture::color_space`]: `NoColorSpace` / `LinearSRGBColorSpace` (unorm format).
pub const TEX_COLOR_SPACE_LINEAR: u32 = 0;
/// [`RaviaThreeTexture::color_space`]: `SRGBColorSpace` (`Rgba8UnormSrgb`; RGBA8 only).
pub const TEX_COLOR_SPACE_SRGB: u32 = 1;

/// [`RaviaThreeTexture::flags`]: `texture.flipY` (rows are written bottom-up).
pub const TEXF_FLIP_Y: u32 = 1 << 0;
/// [`RaviaThreeTexture::flags`]: `texture.generateMipmaps` (full mip chain, generated natively).
pub const TEXF_GENERATE_MIPMAPS: u32 = 1 << 1;
/// [`RaviaThreeTexture::flags`]: `texture.premultiplyAlpha` (RGBA8 only, as r186 premultiplies
/// images but not buffer data).
pub const TEXF_PREMULTIPLY_ALPHA: u32 = 1 << 2;
/// [`RaviaThreeTexture::flags`]: share the resident chain of another slot (formats 7–10 only).
///
/// `data` is that slot's id and `byte_len` is 0. Both slots then use one GPU texture, each with
/// its own colour view and sampler; its bytes count once, for as long as one of them holds it.
pub const TEXF_SHARE: u32 = 1 << 3;

/// three.js `RepeatWrapping`.
pub const WRAP_REPEAT: u32 = 1000;
/// three.js `ClampToEdgeWrapping`.
pub const WRAP_CLAMP_TO_EDGE: u32 = 1001;
/// three.js `MirroredRepeatWrapping`.
pub const WRAP_MIRRORED_REPEAT: u32 = 1002;
/// three.js `NearestFilter`.
pub const FILTER_NEAREST: u32 = 1003;
/// three.js `NearestMipmapNearestFilter`.
pub const FILTER_NEAREST_MIPMAP_NEAREST: u32 = 1004;
/// three.js `NearestMipmapLinearFilter`.
pub const FILTER_NEAREST_MIPMAP_LINEAR: u32 = 1005;
/// three.js `LinearFilter`.
pub const FILTER_LINEAR: u32 = 1006;
/// three.js `LinearMipmapNearestFilter`.
pub const FILTER_LINEAR_MIPMAP_NEAREST: u32 = 1007;
/// three.js `LinearMipmapLinearFilter`.
pub const FILTER_LINEAR_MIPMAP_LINEAR: u32 = 1008;

/// [`RaviaThreeMaterialMaps::mask`] bit / [`RaviaThreeMaterialMaps::maps`] index: `map`.
pub const MAP_MAP: u32 = 0;
/// Map index: `alphaMap`.
pub const MAP_ALPHA: u32 = 1;
/// Map index: `aoMap`.
pub const MAP_AO: u32 = 2;
/// Map index: `lightMap`.
pub const MAP_LIGHT: u32 = 3;
/// Map index: `emissiveMap`.
pub const MAP_EMISSIVE: u32 = 4;
/// Map index: `normalMap`.
pub const MAP_NORMAL: u32 = 5;
/// Map index: `bumpMap`.
pub const MAP_BUMP: u32 = 6;
/// Map index: `displacementMap` (vertex stage).
pub const MAP_DISPLACEMENT: u32 = 7;
/// Map index: `roughnessMap`.
pub const MAP_ROUGHNESS: u32 = 8;
/// Map index: `metalnessMap`.
pub const MAP_METALNESS: u32 = 9;
/// Map index: `specularMap`.
pub const MAP_SPECULAR: u32 = 10;
/// Map index: `gradientMap`.
pub const MAP_GRADIENT: u32 = 11;
/// Map index: `matcap`.
pub const MAP_MATCAP: u32 = 12;
/// Map index: `clearcoatMap`.
pub const MAP_CLEARCOAT: u32 = 13;
/// Map index: `clearcoatRoughnessMap`.
pub const MAP_CLEARCOAT_ROUGHNESS: u32 = 14;
/// Map index: `clearcoatNormalMap`.
pub const MAP_CLEARCOAT_NORMAL: u32 = 15;
/// Map index: `sheenColorMap`.
pub const MAP_SHEEN_COLOR: u32 = 16;
/// Map index: `sheenRoughnessMap`.
pub const MAP_SHEEN_ROUGHNESS: u32 = 17;
/// Map index: `specularIntensityMap`.
pub const MAP_SPECULAR_INTENSITY: u32 = 18;
/// Map index: `specularColorMap`.
pub const MAP_SPECULAR_COLOR: u32 = 19;
/// Number of map entries in [`RaviaThreeMaterialMaps::maps`].
pub const MAP_COUNT: usize = 20;
/// [`RaviaThreeMapEntry::texture`] value meaning "no texture".
pub const MAP_NO_TEXTURE: u32 = u32::MAX;

/// One light collected by C# `_projectObject` (plan m10b §6.3). 96 B.
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq, bytemuck::Pod, bytemuck::Zeroable)]
pub struct RaviaThreeLight {
    /// `LIGHT_*`.
    pub kind: u32,
    /// Bit 0 requests depth, bit 1 a spotlight texture.
    pub flags: u32,
    /// Shadow index or −1 for an unflagged light.
    pub shadow: i32,
    /// Must be 0.
    pub reserved: u32,
    /// Linear RGB × intensity; w unused.
    pub color: [f32; 4],
    /// World position (point, spot); w = distance.
    pub position: [f32; 4],
    /// Normalised world direction towards the light (directional, spot: position − target; hemisphere:
    /// normalised world position); w = decay (point, spot).
    pub direction: [f32; 4],
    /// Spot: x = cos(angle), y = cos(angle · (1 − penumbra)).
    pub cone: [f32; 4],
    /// Hemisphere ground colour × intensity.
    pub ground: [f32; 4],
}

/// One mesh to draw (written by C# `_projectObject`). 112 B.
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq, bytemuck::Pod, bytemuck::Zeroable)]
pub struct RaviaThreeDrawItem {
    /// `object.matrixWorld`, column-major (three.js `elements`).
    pub world: [f32; 16],
    /// World-space bounding sphere: centre xyz, radius.
    pub sphere: [f32; 4],
    /// Geometry slot.
    pub geometry: u32,
    /// Material slot.
    pub material: u32,
    /// `object.id` (sort tie-break).
    pub object_id: u32,
    /// `object.renderOrder`.
    pub render_order: i32,
    /// Group order inherited from the nearest `Group` ancestor.
    pub group_order: i32,
    /// `ITEM_*` bits.
    pub flags: u32,
    /// `geometry.drawRange.start` (intersected with the first group, if any).
    pub draw_start: u32,
    /// `geometry.drawRange.count`; [`DRAW_COUNT_ALL`] = all.
    pub draw_count: u32,
}

/// A material's render state (sent by C# whenever any byte differs from the last record it sent). 192 B.
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq, bytemuck::Pod, bytemuck::Zeroable)]
pub struct RaviaThreeMaterialRecord {
    /// Material slot.
    pub slot: u32,
    /// `MATERIAL_*`.
    pub kind: u32,
    /// `SIDE_*`.
    pub side: u32,
    /// `MAT_*` bits.
    pub flags: u32,
    /// Linear RGB colour and opacity.
    pub color: [f32; 4],
    /// `material.alphaTest`.
    pub alpha_test: f32,
    /// `material.depthPacking` (depth material only).
    pub depth_packing: u32,
    /// `material.version`.
    pub version: u32,
    /// Must be zero.
    pub reserved: u32,
    /// Lit parameters, layout per kind (plan m10b §6.2); floats 25–35 must be 0.
    pub params: [[f32; 4]; 9],
}

/// A whole-attribute upload (data pointer valid only during `submit`). 40 B.
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq, Eq, bytemuck::Pod, bytemuck::Zeroable)]
pub struct RaviaThreeUpload {
    /// Geometry slot.
    pub geometry: u32,
    /// `ATTR_*`.
    pub attribute: u32,
    /// `COMPONENT_*`.
    pub component: u32,
    /// Components per item.
    pub item_size: u32,
    /// Item count.
    pub count: u32,
    /// `attribute.version`.
    pub version: u32,
    /// Pointer to the data (pinned by C# for the duration of `submit`).
    pub data: u64,
    /// Byte length of `data`; must equal `count × item_size × component size`.
    pub byte_len: u64,
}

/// A slot release (`geometry.dispose()` / `material.dispose()`). 8 B.
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq, Eq, bytemuck::Pod, bytemuck::Zeroable)]
pub struct RaviaThreeRelease {
    /// `RELEASE_*`.
    pub kind: u32,
    /// Slot to release.
    pub slot: u32,
}

/// A texture upload or state-only record (plan F2b §6.2). 64 B.
///
/// `data` is valid only during `submit` (a pinned `DataTexture` array or the decoded-image view of
/// `ravia_three_decoded_image_pixels`); `data == 0` with `byte_len == 0` is a state-only record
/// (sampler state of a resident texture of the same size and format).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq, Eq, bytemuck::Pod, bytemuck::Zeroable)]
pub struct RaviaThreeTexture {
    /// Texture slot (`< MAX_SLOTS`).
    pub slot: u32,
    /// C# `texture.version`.
    pub version: u32,
    /// Width in texels (≥ 1, ≤ `max_texture_dimension_2d`).
    pub width: u32,
    /// Height in texels (≥ 1, ≤ `max_texture_dimension_2d`).
    pub height: u32,
    /// `TEX_*` input format.
    pub format: u32,
    /// `TEX_COLOR_SPACE_*` (sRGB only with [`TEX_RGBA8`]).
    pub color_space: u32,
    /// `TEXF_*` bits.
    pub flags: u32,
    /// `texture.wrapS` (`WRAP_*`).
    pub wrap_s: u32,
    /// `texture.wrapT` (`WRAP_*`).
    pub wrap_t: u32,
    /// `texture.magFilter` (`FILTER_*`).
    pub mag_filter: u32,
    /// `texture.minFilter` (`FILTER_*`).
    pub min_filter: u32,
    /// `texture.anisotropy` (clamped to 1–16).
    pub anisotropy: u32,
    /// Pixel pointer, 0 for a state-only record, or the source slot with [`TEXF_SHARE`].
    pub data: u64,
    /// Byte length of `data`: `width × height × bpp(format)`, or 0 for a state-only or shared record.
    pub byte_len: u64,
}

/// One map of a [`RaviaThreeMaterialMaps`] record (WGSL `MapEntry`). 32 B.
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq, bytemuck::Pod, bytemuck::Zeroable)]
pub struct RaviaThreeMapEntry {
    /// Texture slot, or [`MAP_NO_TEXTURE`]. Read natively only (resolves the bound view).
    pub texture: u32,
    /// `texture.channel` (UV channel 0 or 1).
    pub channel: u32,
    /// `texture.matrix` rows 0–1 as WGSL `mat3x2` columns: `(e[0], e[1]), (e[3], e[4]), (e[6], e[7])`.
    pub uv_matrix: [f32; 6],
}

/// A material's maps (plan F2b §6.3): the group-2 uniform verbatim. 704 B.
///
/// Sent when it differs from the last record sent for the material slot.
#[repr(C)]
#[derive(Copy, Clone, Debug, PartialEq, bytemuck::Pod, bytemuck::Zeroable)]
pub struct RaviaThreeMaterialMaps {
    /// Material slot.
    pub material: u32,
    /// Bit `i` = map `i` present (`MAP_*` order).
    pub mask: u32,
    /// `material.normalScale`.
    pub normal_scale: [f32; 2],
    /// `material.clearcoatNormalScale`.
    pub clearcoat_normal_scale: [f32; 2],
    /// `material.bumpScale`.
    pub bump_scale: f32,
    /// `material.displacementScale`.
    pub displacement_scale: f32,
    /// `material.displacementBias`.
    pub displacement_bias: f32,
    /// `material.aoMapIntensity`.
    pub ao_map_intensity: f32,
    /// `material.lightMapIntensity`.
    pub light_map_intensity: f32,
    /// Must be 0.
    pub reserved_f: [f32; 3],
    /// Must be 0 (natively, the GPU copy uses `reserved[0]` for internal flags).
    pub reserved: [u32; 2],
    /// One entry per `MAP_*` index.
    pub maps: [RaviaThreeMapEntry; MAP_COUNT],
}

impl Default for RaviaThreeMaterialMaps {
    fn default() -> Self {
        bytemuck::Zeroable::zeroed()
    }
}

/// Per-submit statistics written to [`RaviaThreeFrameDesc::info_out`]. 72 B.
///
/// `draw_calls`, `triangles`, `lines`, `culled` and `errors` describe this submit; `calls` counts
/// all submits of the renderer; `geometries`/`materials` are resident counts.
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq, bytemuck::Pod, bytemuck::Zeroable)]
pub struct RaviaThreeInfo {
    /// Total submits of this renderer.
    pub calls: u32,
    /// Draws recorded for this submit (a transparent `DoubleSide` mesh counts twice).
    pub draw_calls: u32,
    /// Triangles drawn (r186: drawn index count / 3, wireframe meshes included).
    pub triangles: u32,
    /// Lines drawn (`Line`/`LineSegments`; always 0 until those objects render).
    pub lines: u32,
    /// Items rejected by frustum culling.
    pub culled: u32,
    /// Invalid records skipped (bad slots, ranges, uploads) plus pipeline failures since the last
    /// submit.
    pub errors: u32,
    /// Resident geometry slots.
    pub geometries: u32,
    /// Known material slots.
    pub materials: u32,
    /// Sample count of the scene targets.
    pub sample_count: u32,
    /// Effective pixel ratio.
    pub pixel_ratio: f32,
    /// `INFO_*` bits.
    pub flags: u32,
    /// Incremented whenever GPU state was dropped (device change, poisoned lock); C# re-sends all
    /// uploads when it changes.
    pub resync_epoch: u32,
    /// Bytes of scene, shadow and projector attachments.
    pub target_bytes: u64,
    /// Resident texture slots (v3).
    pub textures: u32,
    /// Texture records rejected by validation in this submit (also counted in `errors`) (v3).
    pub textures_rejected: u32,
    /// Bytes of the resident textures: Σ levels `max(1, w >> l) · max(1, h >> l) · bpp` (v3).
    pub texture_bytes: u64,
}

/// One `renderer.render(scene, camera)` flush. 360 B.
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq, bytemuck::Pod, bytemuck::Zeroable)]
pub struct RaviaThreeFrameDesc {
    /// Must be [`ABI_VERSION`].
    pub abi_version: u32,
    /// Must be `size_of::<RaviaThreeFrameDesc>()`.
    pub struct_size: u32,
    /// `camera.matrixWorldInverse`, column-major.
    pub view: [f32; 16],
    /// `camera.projectionMatrix` (WebGPU clip space), column-major.
    pub projection: [f32; 16],
    /// Clear colour, premultiplied linear RGBA.
    pub clear: [f32; 4],
    /// `FRAME_*` bits.
    pub flags: u32,
    /// `TONE_MAPPING_*`.
    pub tone_mapping: u32,
    /// `renderer.toneMappingExposure`.
    pub exposure: f32,
    /// `COLOR_SPACE_*`.
    pub output_color_space: u32,
    /// `renderer.getPixelRatio()`.
    pub pixel_ratio: f32,
    /// Logical width (`renderer.setSize`); `<= 0` → the output size.
    pub width: f32,
    /// Logical height (`renderer.setSize`); `<= 0` → the output size.
    pub height: f32,
    /// Must be zero.
    pub reserved: u32,
    /// `*const RaviaThreeDrawItem`.
    pub items: u64,
    /// Number of items.
    pub item_count: u32,
    /// Number of material records.
    pub material_count: u32,
    /// `*const RaviaThreeMaterialRecord`.
    pub materials: u64,
    /// `*const RaviaThreeUpload`.
    pub uploads: u64,
    /// Number of uploads.
    pub upload_count: u32,
    /// Number of releases.
    pub release_count: u32,
    /// `*const RaviaThreeRelease`.
    pub releases: u64,
    /// `*mut RaviaThreeInfo` (may be null).
    pub info_out: u64,
    /// `*const RaviaThreeLight` (v2).
    pub lights: u64,
    /// Number of light records.
    pub light_count: u32,
    /// `FOG_*`.
    pub fog_kind: u32,
    /// Linear fog colour; w unused.
    pub fog_color: [f32; 4],
    /// Linear fog: near, far; exp2: density in z.
    pub fog_params: [f32; 4],
    /// Must be 0.
    pub reserved2: [u32; 4],
    /// `*const RaviaThreeTexture` (v3).
    pub textures: u64,
    /// Number of texture records.
    pub texture_count: u32,
    /// Number of material-maps records.
    pub material_map_count: u32,
    /// `*const RaviaThreeMaterialMaps` (v3).
    pub material_maps: u64,
    /// Pointer to the shadow records.
    pub shadows: u64,
    /// Number of shadow records.
    pub shadow_count: u32,
    /// Disabled, Basic, PCF or VSM.
    pub shadow_mode: u32,
    /// Pointer to the environment record table.
    pub environment: u64,
    /// Number of environment records.
    pub environment_count: u32,
    /// Reserved for future revisions.
    pub environment_reserved: u32,
}

/// Sizes of the flush structs, for C# parity checks (`ravia_three_abi_sizes`). 36 B.
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq, Eq, bytemuck::Pod, bytemuck::Zeroable)]
pub struct RaviaThreeAbiSizes {
    /// `size_of::<RaviaThreeDrawItem>()` (112).
    pub draw_item: u32,
    /// `size_of::<RaviaThreeMaterialRecord>()` (192).
    pub material_record: u32,
    /// `size_of::<RaviaThreeUpload>()` (40).
    pub upload: u32,
    /// `size_of::<RaviaThreeRelease>()` (8).
    pub release: u32,
    /// `size_of::<RaviaThreeInfo>()` (72).
    pub info: u32,
    /// `size_of::<RaviaThreeFrameDesc>()` (360).
    pub frame_desc: u32,
    /// `size_of::<RaviaThreeLight>()` (96).
    pub light: u32,
    /// `size_of::<RaviaThreeTexture>()` (64).
    pub texture: u32,
    /// `size_of::<RaviaThreeMaterialMaps>()` (704).
    pub material_maps: u32,
}

impl RaviaThreeAbiSizes {
    /// The sizes compiled into this library.
    pub const CURRENT: Self = Self {
        draw_item: size_of::<RaviaThreeDrawItem>() as u32,
        material_record: size_of::<RaviaThreeMaterialRecord>() as u32,
        upload: size_of::<RaviaThreeUpload>() as u32,
        release: size_of::<RaviaThreeRelease>() as u32,
        info: size_of::<RaviaThreeInfo>() as u32,
        frame_desc: size_of::<RaviaThreeFrameDesc>() as u32,
        light: size_of::<RaviaThreeLight>() as u32,
        texture: size_of::<RaviaThreeTexture>() as u32,
        material_maps: size_of::<RaviaThreeMaterialMaps>() as u32,
    };
}

macro_rules! assert_layout {
    ($ty:ty, $size:expr, $align:expr; $($field:ident @ $off:expr),* $(,)?) => {
        const _: () = assert!(size_of::<$ty>() == $size);
        const _: () = assert!(align_of::<$ty>() == $align);
        $(const _: () = assert!(offset_of!($ty, $field) == $off);)*
    };
}

assert_layout!(RaviaThreeDrawItem, 112, 4;
    world @ 0, sphere @ 64, geometry @ 80, material @ 84, object_id @ 88, render_order @ 92,
    group_order @ 96, flags @ 100, draw_start @ 104, draw_count @ 108);
assert_layout!(RaviaThreeMaterialRecord, 192, 4;
    slot @ 0, kind @ 4, side @ 8, flags @ 12, color @ 16, alpha_test @ 32, depth_packing @ 36,
    version @ 40, reserved @ 44, params @ 48);
assert_layout!(RaviaThreeLight, 96, 4;
    kind @ 0, flags @ 4, shadow @ 8, reserved @ 12, color @ 16, position @ 32, direction @ 48,
    cone @ 64, ground @ 80);
assert_layout!(RaviaThreeShadow, 448, 4;
    light_index @ 0, width @ 4, height @ 8, map_slot @ 12,
    bias @ 16, normal_bias @ 20, radius @ 24, intensity @ 28,
    near @ 32, far @ 36, blur_samples @ 40, face_count @ 44, reserved @ 48, matrices @ 64);
assert_layout!(RaviaThreeUpload, 40, 8;
    geometry @ 0, attribute @ 4, component @ 8, item_size @ 12, count @ 16, version @ 20,
    data @ 24, byte_len @ 32);
assert_layout!(RaviaThreeRelease, 8, 4; kind @ 0, slot @ 4);
assert_layout!(RaviaThreeInfo, 72, 8;
    calls @ 0, draw_calls @ 4, triangles @ 8, lines @ 12, culled @ 16, errors @ 20,
    geometries @ 24, materials @ 28, sample_count @ 32, pixel_ratio @ 36, flags @ 40,
    resync_epoch @ 44, target_bytes @ 48, textures @ 56, textures_rejected @ 60,
    texture_bytes @ 64);
assert_layout!(RaviaThreeTexture, 64, 8;
    slot @ 0, version @ 4, width @ 8, height @ 12, format @ 16, color_space @ 20, flags @ 24,
    wrap_s @ 28, wrap_t @ 32, mag_filter @ 36, min_filter @ 40, anisotropy @ 44, data @ 48,
    byte_len @ 56);
assert_layout!(RaviaThreeMapEntry, 32, 4; texture @ 0, channel @ 4, uv_matrix @ 8);
assert_layout!(RaviaThreeMaterialMaps, 704, 4;
    material @ 0, mask @ 4, normal_scale @ 8, clearcoat_normal_scale @ 16, bump_scale @ 24,
    displacement_scale @ 28, displacement_bias @ 32, ao_map_intensity @ 36,
    light_map_intensity @ 40, reserved_f @ 44, reserved @ 56, maps @ 64);
assert_layout!(RaviaThreeFrameDesc, 360, 8;
    abi_version @ 0, struct_size @ 4, view @ 8, projection @ 72, clear @ 136, flags @ 152,
    tone_mapping @ 156, exposure @ 160, output_color_space @ 164, pixel_ratio @ 168, width @ 172,
    height @ 176, reserved @ 180, items @ 184, item_count @ 192, material_count @ 196,
    materials @ 200, uploads @ 208, upload_count @ 216, release_count @ 220, releases @ 224,
    info_out @ 232, lights @ 240, light_count @ 248, fog_kind @ 252, fog_color @ 256,
    fog_params @ 272, reserved2 @ 288, textures @ 304, texture_count @ 312,
    material_map_count @ 316, material_maps @ 320, shadows @ 328, shadow_count @ 336, shadow_mode @ 340,
    environment @ 344, environment_count @ 352, environment_reserved @ 356);
assert_layout!(RaviaThreeAbiSizes, 36, 4;
    draw_item @ 0, material_record @ 4, upload @ 8, release @ 12, info @ 16, frame_desc @ 20,
    light @ 24, texture @ 28, material_maps @ 32);

/// Errors returned by `Renderer::submit` and [`FrameInput::from_raw`].
#[derive(Copy, Clone, Debug, PartialEq, Eq)]
pub enum SubmitError {
    /// Version/size mismatch, misaligned or null record pointers with a non-zero count,
    /// non-finite camera matrices, or a non-zero reserved field.
    InvalidArgument,
}

impl std::fmt::Display for SubmitError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        match self {
            Self::InvalidArgument => f.write_str("invalid frame description"),
        }
    }
}

impl std::error::Error for SubmitError {}

/// Hard cap on any record count in one submit (defence against garbage counts).
const MAX_RECORDS: u32 = 1 << 24;

/// A validated view of one [`RaviaThreeFrameDesc`] and its record arrays.
///
/// Only [`FrameInput::from_raw`] (unsafe) or [`FrameInput::new`] build it, so the upload data
/// pointers it carries are valid for its lifetime by construction.
pub struct FrameInput<'a> {
    pub(crate) desc: &'a RaviaThreeFrameDesc,
    pub(crate) items: &'a [RaviaThreeDrawItem],
    pub(crate) materials: &'a [RaviaThreeMaterialRecord],
    pub(crate) uploads: &'a [RaviaThreeUpload],
    pub(crate) releases: &'a [RaviaThreeRelease],
    pub(crate) environment: &'a [crate::environment_abi::Record],
    pub(crate) shadows: &'a [RaviaThreeShadow],
    pub(crate) lights: &'a [RaviaThreeLight],
    pub(crate) textures: &'a [RaviaThreeTexture],
    pub(crate) material_maps: &'a [RaviaThreeMaterialMaps],
}

impl<'a> FrameInput<'a> {
    /// Validates `desc` (header, reserved field, camera matrices, record pointers and counts) and
    /// borrows its arrays. `info_out` is not touched.
    ///
    /// # Safety
    /// Every non-null array pointer in `desc` must reference `count` initialised records, and every
    /// upload's and texture's `data` must reference `byte_len` readable bytes, all valid and
    /// unmodified for `'a`. Nested environment descriptors must be readable and result cells must
    /// be live, exclusively writable, and disjoint from every input and other output.
    ///
    /// # Errors
    /// [`SubmitError::InvalidArgument`] when validation fails.
    pub unsafe fn from_raw(desc: &'a RaviaThreeFrameDesc) -> Result<Self, SubmitError> {
        validate_header(desc)?;
        if desc.shadow_count > desc.light_count {
            return Err(SubmitError::InvalidArgument);
        }
        // SAFETY: Forwarded caller contract for each array.
        unsafe {
            let frame = Self {
                desc,
                environment: slice(desc.environment, desc.environment_count)?,
                items: slice(desc.items, desc.item_count)?,
                materials: slice(desc.materials, desc.material_count)?,
                uploads: slice(desc.uploads, desc.upload_count)?,
                releases: slice(desc.releases, desc.release_count)?,
                shadows: slice(desc.shadows, desc.shadow_count)?,
                lights: slice(desc.lights, desc.light_count)?,
                textures: slice(desc.textures, desc.texture_count)?,
                material_maps: slice(desc.material_maps, desc.material_map_count)?,
            };
            frame.validate_environment()?;
            Ok(frame)
        }
    }

    /// Builds an input from Rust slices (tests and in-process callers). Pointer/count fields of
    /// `desc` are ignored; each upload's `data`/`byte_len` must still reference live bytes.
    ///
    /// # Safety
    /// Every upload's `data` must reference `byte_len` readable bytes valid for `'a`.
    ///
    /// # Errors
    /// [`SubmitError::InvalidArgument`] when the header is invalid.
    pub unsafe fn new(
        desc: &'a RaviaThreeFrameDesc,
        items: &'a [RaviaThreeDrawItem],
        materials: &'a [RaviaThreeMaterialRecord],
        uploads: &'a [RaviaThreeUpload],
        releases: &'a [RaviaThreeRelease],
    ) -> Result<Self, SubmitError> {
        validate_header(desc)?;
        Ok(Self {
            desc,
            items,
            materials,
            uploads,
            releases,
            lights: &[],
            environment: &[],
            shadows: &[],
            textures: &[],
            material_maps: &[],
        })
    }

    /// Supplies borrowed projections for an in-process submit.
    #[must_use]
    pub const fn with_shadows(mut self, shadows: &'a [RaviaThreeShadow]) -> Self {
        self.shadows = shadows;
        self
    }

    /// Returns this input with `lights` as its light records (tests and in-process callers).
    #[must_use]
    pub const fn with_lights(mut self, lights: &'a [RaviaThreeLight]) -> Self {
        self.lights = lights;
        self
    }

    /// Returns this input with `textures` and `material_maps` records (tests and in-process
    /// callers).
    ///
    /// # Safety
    /// Every texture's `data` must reference `byte_len` readable bytes valid for `'a`.
    #[must_use]
    pub const unsafe fn with_textures(
        mut self,
        textures: &'a [RaviaThreeTexture],
        material_maps: &'a [RaviaThreeMaterialMaps],
    ) -> Self {
        self.textures = textures;
        self.material_maps = material_maps;
        self
    }

    /// Returns the bytes of `upload` (`None` when the pointer is null with a non-zero length).
    pub(crate) fn upload_bytes(&self, upload: &RaviaThreeUpload) -> Option<&'a [u8]> {
        // Only records of this input carry the construction guarantee.
        if !self
            .uploads
            .as_ptr_range()
            .contains(&std::ptr::from_ref(upload))
        {
            return None;
        }
        // SAFETY: `upload` is a record of this input (checked above).
        unsafe { record_bytes(upload.data, upload.byte_len) }
    }

    /// Returns the pixel bytes of `texture` (`Some(&[])` for a state-only record, `None` when the
    /// pointer is null with a non-zero length or the record is not part of this input).
    pub(crate) fn texture_bytes(&self, texture: &RaviaThreeTexture) -> Option<&'a [u8]> {
        if !self
            .textures
            .as_ptr_range()
            .contains(&std::ptr::from_ref(texture))
        {
            return None;
        }
        // SAFETY: `texture` is a record of this input (checked above).
        unsafe { record_bytes(texture.data, texture.byte_len) }
    }
}

/// # Safety
/// `data` must reference `byte_len` readable bytes valid for `'a` (the construction contract of
/// [`FrameInput`] for its upload and texture records).
unsafe fn record_bytes<'a>(data: u64, byte_len: u64) -> Option<&'a [u8]> {
    let len = usize::try_from(byte_len).ok()?;
    if len == 0 {
        return Some(&[]);
    }
    let ptr = usize::try_from(data).ok()? as *const u8;
    if ptr.is_null() || isize::try_from(len).is_err() || (ptr as usize).checked_add(len).is_none() {
        return None;
    }
    // SAFETY: Caller contract (`FrameInput::from_raw`/`new`/`with_textures` are unsafe and require
    // every record's `data` to reference `byte_len` live bytes for `'a`).
    Some(unsafe { std::slice::from_raw_parts(ptr, len) })
}

fn validate_header(desc: &RaviaThreeFrameDesc) -> Result<(), SubmitError> {
    let finite = |m: &[f32]| m.iter().all(|v| v.is_finite());
    let ok = desc.abi_version == ABI_VERSION
        && desc.struct_size as usize == size_of::<RaviaThreeFrameDesc>()
        && desc.reserved == 0
        && desc.environment_reserved == 0
        && desc.reserved2 == [0; 4]
        && desc.shadow_mode <= 3
        && desc.fog_kind <= FOG_EXP2
        && finite(&desc.fog_color)
        && finite(&desc.fog_params)
        && finite(&desc.view)
        && finite(&desc.projection)
        && finite(&desc.clear)
        && desc.exposure.is_finite()
        && desc.pixel_ratio.is_finite()
        && desc.width.is_finite()
        && desc.height.is_finite();
    if ok {
        Ok(())
    } else {
        Err(SubmitError::InvalidArgument)
    }
}

/// # Safety
/// A non-null `ptr` must reference `count` initialised `T` valid for `'a`.
unsafe fn slice<'a, T>(ptr: u64, count: u32) -> Result<&'a [T], SubmitError> {
    if count == 0 {
        return Ok(&[]);
    }
    if count > MAX_RECORDS {
        return Err(SubmitError::InvalidArgument);
    }
    let ptr = usize::try_from(ptr).map_err(|_| SubmitError::InvalidArgument)? as *const T;
    let bytes = (count as usize)
        .checked_mul(size_of::<T>())
        .ok_or(SubmitError::InvalidArgument)?;
    if bytes > isize::MAX as usize
        || (ptr as usize).checked_add(bytes).is_none()
        || ptr.is_null()
        || !ptr.is_aligned()
    {
        return Err(SubmitError::InvalidArgument);
    }
    // SAFETY: Caller contract; non-null and aligned checked above.
    Ok(unsafe { std::slice::from_raw_parts(ptr, count as usize) })
}
