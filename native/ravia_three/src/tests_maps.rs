//! Material-map tests (plan F2b must-fail rows 2 and 6, Rust halves): the WGSL `MaterialMaps`
//! layout, Naga validation of the generated modules, the kind table and D12 drop order, the
//! group-2 bind group / sampler / pipeline caches, release and purge, and headless textured
//! renders (UV transform, flipY, colour space, defaults, light map, uv1, displacement, normal map,
//! gradient and matcap).

use crate::abi::{
    FrameInput, RaviaThreeDrawItem, RaviaThreeFrameDesc, RaviaThreeInfo, RaviaThreeLight,
    RaviaThreeMapEntry, RaviaThreeMaterialMaps, RaviaThreeMaterialRecord, RaviaThreeRelease,
    RaviaThreeTexture, RaviaThreeUpload, ATTR_INDEX, ATTR_NORMAL, ATTR_POSITION, ATTR_UV, ATTR_UV1,
    COMPONENT_F32, COMPONENT_U16, LIGHT_DIRECTIONAL, MAP_ALPHA, MAP_AO, MAP_BUMP, MAP_CLEARCOAT,
    MAP_CLEARCOAT_NORMAL, MAP_CLEARCOAT_ROUGHNESS, MAP_COUNT, MAP_DISPLACEMENT, MAP_EMISSIVE,
    MAP_GRADIENT, MAP_LIGHT, MAP_MAP, MAP_MATCAP, MAP_METALNESS, MAP_NORMAL, MAP_NO_TEXTURE,
    MAP_ROUGHNESS, MAP_SHEEN_COLOR, MAP_SHEEN_ROUGHNESS, MAP_SPECULAR, MAP_SPECULAR_COLOR,
    MAP_SPECULAR_INTENSITY, MATERIAL_BASIC, MATERIAL_DEPTH, MATERIAL_LAMBERT, MATERIAL_MATCAP,
    MATERIAL_NORMAL, MATERIAL_PHONG, MATERIAL_PHYSICAL, MATERIAL_STANDARD, MATERIAL_TOON,
    MAT_FLAT_SHADING, MAT_SDF, MAT_TEXT_COLOR, MAT_TRANSPARENT, MAT_WIREFRAME, RELEASE_MATERIAL,
    RELEASE_TEXTURE, SIDE_DOUBLE, TEX_COLOR_SPACE_SRGB, TEX_R8, TEX_RG8, TEX_RGBA8, WRAP_REPEAT,
};
use crate::map_shader::{module_source, MeshModule};
use crate::material_maps::MaterialMaps;
use crate::material_maps::{allowed_maps, effective_mask, FRAGMENT_MAP_BUDGET};
use crate::pipelines::{PipelineKey, Pipelines, VertexLayout};
use crate::tests::{frame_desc, item, material, pixel, Harness, IDENTITY};
use crate::tests_textures::{texture_record, warmed};

const WHITE: [f32; 4] = [1.0; 4];
const PI: f32 = std::f32::consts::PI;

/// A quad of half-size `h` in the z = 0 plane facing +z, three.js `PlaneGeometry` UVs.
pub struct Quad {
    position: [f32; 12],
    normal: [f32; 12],
    uv: [f32; 8],
    uv1: [f32; 8],
    index: [u16; 6],
}

impl Quad {
    pub fn new(h: f32) -> Self {
        Self {
            position: [-h, -h, 0.0, h, -h, 0.0, h, h, 0.0, -h, h, 0.0],
            normal: [0.0, 0.0, 1.0, 0.0, 0.0, 1.0, 0.0, 0.0, 1.0, 0.0, 0.0, 1.0],
            uv: [0.0, 0.0, 1.0, 0.0, 1.0, 1.0, 0.0, 1.0],
            uv1: [0.9, 0.5, 0.9, 0.5, 0.9, 0.5, 0.9, 0.5],
            index: [0, 1, 2, 0, 2, 3],
        }
    }

    pub fn uploads(&self, slot: u32, uv: bool, uv1: bool) -> Vec<RaviaThreeUpload> {
        let f32_upload = |attribute, item_size: u32, data: &[f32]| RaviaThreeUpload {
            geometry: slot,
            attribute,
            component: COMPONENT_F32,
            item_size,
            count: data.len() as u32 / item_size,
            version: 1,
            data: data.as_ptr() as u64,
            byte_len: (data.len() * 4) as u64,
        };
        let mut out = vec![
            f32_upload(ATTR_POSITION, 3, &self.position),
            f32_upload(ATTR_NORMAL, 3, &self.normal),
            RaviaThreeUpload {
                geometry: slot,
                attribute: ATTR_INDEX,
                component: COMPONENT_U16,
                item_size: 1,
                count: 6,
                version: 1,
                data: self.index.as_ptr() as u64,
                byte_len: 12,
            },
        ];
        if uv {
            out.push(f32_upload(ATTR_UV, 2, &self.uv));
        }
        if uv1 {
            out.push(f32_upload(ATTR_UV1, 2, &self.uv1));
        }
        out
    }
}

/// A maps record with identity UV matrices, unit scales and the given (map, texture) pairs.
pub fn maps_record(material: u32, maps: &[(u32, u32)]) -> RaviaThreeMaterialMaps {
    let mut rec = RaviaThreeMaterialMaps {
        material,
        normal_scale: [1.0, 1.0],
        clearcoat_normal_scale: [1.0, 1.0],
        bump_scale: 1.0,
        displacement_scale: 1.0,
        ao_map_intensity: 1.0,
        light_map_intensity: 1.0,
        maps: [RaviaThreeMapEntry {
            texture: MAP_NO_TEXTURE,
            channel: 0,
            uv_matrix: [1.0, 0.0, 0.0, 1.0, 0.0, 0.0],
        }; MAP_COUNT],
        ..RaviaThreeMaterialMaps::default()
    };
    for &(map, texture) in maps {
        rec.mask |= 1 << map;
        rec.maps[map as usize].texture = texture;
    }
    rec
}

/// Full submit with lights, textures and maps.
#[allow(clippy::too_many_arguments)]
fn submit_all(
    h: &mut Harness,
    desc: &RaviaThreeFrameDesc,
    items: &[RaviaThreeDrawItem],
    materials: &[RaviaThreeMaterialRecord],
    uploads: &[RaviaThreeUpload],
    releases: &[RaviaThreeRelease],
    textures: &[RaviaThreeTexture],
    maps: &[RaviaThreeMaterialMaps],
    lights: &[RaviaThreeLight],
) -> RaviaThreeInfo {
    // SAFETY: Upload and texture pointers reference live test buffers for the call.
    let input = unsafe {
        FrameInput::new(desc, items, materials, uploads, releases)
            .expect("valid frame")
            .with_lights(lights)
            .with_textures(textures, maps)
    };
    h.renderer.submit(&input).expect("submit")
}

fn rgba(texels: &[[u8; 4]]) -> Vec<u8> {
    texels.iter().flatten().copied().collect()
}

fn near(actual: [u8; 4], expected: [u8; 3], tolerance: u8, what: &str) {
    for c in 0..3 {
        assert!(
            actual[c].abs_diff(expected[c]) <= tolerance,
            "{what}: got {actual:?}, expected {expected:?} ±{tolerance}"
        );
    }
}

fn directional(direction: [f32; 3], color: f32) -> RaviaThreeLight {
    RaviaThreeLight {
        kind: LIGHT_DIRECTIONAL,
        shadow: -1,
        color: [color, color, color, 0.0],
        direction: [direction[0], direction[1], direction[2], 0.0],
        ..RaviaThreeLight::default()
    }
}

// ---- WGSL layout and validation ---------------------------------------------------------------

fn parse(source: &str) -> wgpu::naga::Module {
    match wgpu::naga::front::wgsl::parse_str(source) {
        Ok(module) => module,
        Err(e) => panic!("WGSL parse error: {}", e.emit_to_string(source)),
    }
}

fn validate(source: &str, what: &str) {
    let module = parse(source);
    let mut validator = wgpu::naga::valid::Validator::new(
        wgpu::naga::valid::ValidationFlags::all(),
        wgpu::naga::valid::Capabilities::empty(),
    );
    if let Err(e) = validator.validate(&module) {
        panic!("{what}: {}", e.emit_to_string(source));
    }
}

#[test]
fn maps_uniform_layout() {
    use std::mem::offset_of;
    let source = [
        include_str!("shaders/common.wgsl"),
        include_str!("shaders/maps.wgsl"),
        "var<private> maps: MaterialMaps;",
    ]
    .concat();
    let module = parse(&source);
    let mut layouter = wgpu::naga::proc::Layouter::default();
    layouter.update(module.to_ctx()).expect("layout");
    let find = |name: &str| {
        module
            .types
            .iter()
            .find(|(_, t)| t.name.as_deref() == Some(name))
            .expect(name)
    };
    let members = |name: &str| -> Vec<(String, u32)> {
        match &find(name).1.inner {
            wgpu::naga::TypeInner::Struct { members, .. } => members
                .iter()
                .map(|m| (m.name.clone().unwrap_or_default(), m.offset))
                .collect(),
            _ => panic!("{name} is not a struct"),
        }
    };
    let (maps_handle, _) = find("MaterialMaps");
    let (entry_handle, _) = find("MapEntry");
    assert_eq!(
        layouter[maps_handle].size as usize,
        size_of::<RaviaThreeMaterialMaps>()
    );
    assert_eq!(
        layouter[entry_handle].size as usize,
        size_of::<RaviaThreeMapEntry>()
    );
    let rust = [
        ("material", offset_of!(RaviaThreeMaterialMaps, material)),
        ("mask", offset_of!(RaviaThreeMaterialMaps, mask)),
        (
            "normal_scale",
            offset_of!(RaviaThreeMaterialMaps, normal_scale),
        ),
        (
            "clearcoat_normal_scale",
            offset_of!(RaviaThreeMaterialMaps, clearcoat_normal_scale),
        ),
        ("bump_scale", offset_of!(RaviaThreeMaterialMaps, bump_scale)),
        (
            "displacement_scale",
            offset_of!(RaviaThreeMaterialMaps, displacement_scale),
        ),
        (
            "displacement_bias",
            offset_of!(RaviaThreeMaterialMaps, displacement_bias),
        ),
        (
            "ao_map_intensity",
            offset_of!(RaviaThreeMaterialMaps, ao_map_intensity),
        ),
        (
            "light_map_intensity",
            offset_of!(RaviaThreeMaterialMaps, light_map_intensity),
        ),
        ("_r0", offset_of!(RaviaThreeMaterialMaps, reserved_f)),
        ("_r1", offset_of!(RaviaThreeMaterialMaps, reserved_f) + 4),
        ("_r2", offset_of!(RaviaThreeMaterialMaps, reserved_f) + 8),
        ("_r3", offset_of!(RaviaThreeMaterialMaps, reserved)),
        ("_r4", offset_of!(RaviaThreeMaterialMaps, reserved) + 4),
        ("maps", offset_of!(RaviaThreeMaterialMaps, maps)),
    ];
    let wgsl = members("MaterialMaps");
    assert_eq!(wgsl.len(), rust.len());
    for ((name, offset), (rust_name, rust_offset)) in wgsl.iter().zip(rust) {
        assert_eq!((name.as_str(), *offset as usize), (rust_name, rust_offset));
    }
    let entry: Vec<(String, u32)> = members("MapEntry");
    let rust_entry = [
        ("texture", offset_of!(RaviaThreeMapEntry, texture)),
        ("channel", offset_of!(RaviaThreeMapEntry, channel)),
        ("uv", offset_of!(RaviaThreeMapEntry, uv_matrix)),
    ];
    assert_eq!(entry.len(), rust_entry.len());
    for ((name, offset), (rust_name, rust_offset)) in entry.iter().zip(rust_entry) {
        assert_eq!((name.as_str(), *offset as usize), (rust_name, rust_offset));
    }
}

/// Every mask the tests and goldens use, plus each kind's full set and all-maps Physical.
fn masks_in_use() -> Vec<(MeshModule, u32)> {
    let bits = |maps: &[u32]| maps.iter().fold(0u32, |m, i| m | (1 << i));
    let mut out = vec![
        (MeshModule::Normal, 0),
        (MeshModule::Depth, 0),
        (MeshModule::Normal, bits(&[MAP_BUMP, MAP_DISPLACEMENT])),
        (MeshModule::Normal, bits(&[MAP_NORMAL, MAP_DISPLACEMENT])),
        (MeshModule::Depth, allowed_maps(MATERIAL_DEPTH)),
        (MeshModule::Basic, 0),
        (MeshModule::Basic, bits(&[MAP_MAP])),
        (MeshModule::Basic, bits(&[MAP_MAP, MAP_ALPHA])),
        (MeshModule::Basic, bits(&[MAP_LIGHT])),
        (MeshModule::Lit, 0),
        (
            MeshModule::Lit,
            bits(&[MAP_MAP, MAP_AO, MAP_ROUGHNESS, MAP_METALNESS, MAP_NORMAL]),
        ),
        (MeshModule::Lit, bits(&[MAP_MAP, MAP_SPECULAR, MAP_BUMP])),
        (MeshModule::Lit, bits(&[MAP_GRADIENT])),
        (MeshModule::Lit, bits(&[MAP_MATCAP])),
        (MeshModule::Lit, bits(&[MAP_LIGHT, MAP_EMISSIVE])),
        (MeshModule::Lit, bits(&[MAP_DISPLACEMENT])),
        (MeshModule::Lit, bits(&[MAP_NORMAL])),
        (
            MeshModule::Lit,
            bits(&[
                MAP_CLEARCOAT,
                MAP_CLEARCOAT_ROUGHNESS,
                MAP_CLEARCOAT_NORMAL,
                MAP_SHEEN_COLOR,
                MAP_SHEEN_ROUGHNESS,
            ]),
        ),
    ];
    for kind in [
        MATERIAL_LAMBERT,
        MATERIAL_PHONG,
        MATERIAL_TOON,
        MATERIAL_MATCAP,
        MATERIAL_STANDARD,
        MATERIAL_PHYSICAL,
    ] {
        out.push((MeshModule::Lit, effective_mask(kind, allowed_maps(kind)).0));
        out.push((
            MeshModule::Lit,
            effective_mask(kind, (1 << MAP_COUNT) - 1).0,
        ));
    }
    out.push((
        MeshModule::Basic,
        effective_mask(MATERIAL_BASIC, allowed_maps(MATERIAL_BASIC)).0,
    ));
    out
}

#[test]
fn generated_modules_pass_naga_validation() {
    let layouts = [
        VertexLayout::POSITION,
        VertexLayout(VertexLayout::NORMAL | VertexLayout::UV),
        VertexLayout(VertexLayout::COLOR3 | VertexLayout::UV | VertexLayout::UV1),
        VertexLayout(VertexLayout::NORMAL | VertexLayout::COLOR4 | VertexLayout::UV1),
    ];
    for (module, mask) in masks_in_use() {
        for layout in layouts {
            let source = module_source(module, mask, layout);
            validate(
                &source,
                &format!("{module:?} mask {mask:#x} layout {layout:?}"),
            );
        }
    }
}

#[test]
fn kind_table_and_d12_drop_order() {
    let all = (1u32 << MAP_COUNT) - 1;
    assert_eq!(
        effective_mask(MATERIAL_DEPTH, all).0,
        (1 << MAP_MAP) | (1 << MAP_ALPHA) | (1 << MAP_DISPLACEMENT)
    );
    assert_eq!(
        effective_mask(MATERIAL_NORMAL, all).0,
        (1 << MAP_NORMAL) | (1 << MAP_DISPLACEMENT)
    );
    assert_eq!(
        effective_mask(MATERIAL_BASIC, all).0,
        (1 << MAP_MAP) | (1 << MAP_ALPHA) | (1 << MAP_AO) | (1 << MAP_LIGHT) | (1 << MAP_SPECULAR)
    );
    for kind in [MATERIAL_PHONG, MATERIAL_LAMBERT] {
        assert_eq!(allowed_maps(kind) & (1 << MAP_SPECULAR), 1 << MAP_SPECULAR);
    }
    assert_eq!(allowed_maps(MATERIAL_MATCAP) & (1 << MAP_AO), 0);
    // A bump map next to a normal map is not bound (r186 ignores it).
    let bump_normal = (1 << MAP_BUMP) | (1 << MAP_NORMAL);
    assert_eq!(
        effective_mask(MATERIAL_STANDARD, bump_normal),
        (1 << MAP_NORMAL, 1)
    );
    assert_eq!(
        effective_mask(MATERIAL_STANDARD, 1 << MAP_BUMP),
        (1 << MAP_BUMP, 0)
    );
    // Physical with every map (bump cleared by C#): 15 fragment maps + displacement → the first
    // four of the drop order go.
    let physical = allowed_maps(MATERIAL_PHYSICAL) & !(1 << MAP_BUMP);
    let (mask, dropped) = effective_mask(MATERIAL_PHYSICAL, physical);
    assert_eq!(dropped, 4);
    for gone in [
        MAP_SHEEN_ROUGHNESS,
        MAP_SHEEN_COLOR,
        MAP_SPECULAR_COLOR,
        MAP_SPECULAR_INTENSITY,
    ] {
        assert_eq!(mask & (1 << gone), 0);
    }
    assert_ne!(mask & (1 << MAP_CLEARCOAT_NORMAL), 0);
    assert_ne!(
        mask & (1 << MAP_DISPLACEMENT),
        0,
        "the vertex map is outside the budget"
    );
    assert_eq!(
        (mask & !(1 << MAP_DISPLACEMENT)).count_ones(),
        FRAGMENT_MAP_BUDGET
    );
    // All 20 bits: 3 disallowed + bump (normal present) + 4 by D12.
    assert_eq!(effective_mask(MATERIAL_PHYSICAL, all), (mask, 8));
}

// ---- Headless renders ---------------------------------------------------------------------------

/// A warmed 16-px harness with a full-view quad (with `uv`) in geometry slot 1.
fn quad_harness(uv1: bool) -> (Harness, RaviaThreeFrameDesc) {
    let mut h = warmed(16);
    let quad = Quad::new(1.0);
    let desc = frame_desc(1.5, [0.0, 0.0, 0.0, 1.0]);
    let info = h.submit(&desc, &[], &[], &quad.uploads(1, true, uv1), &[]);
    assert_eq!(info.errors, 0);
    (h, desc)
}

fn quad_item(material: u32) -> RaviaThreeDrawItem {
    item(1, material, material, IDENTITY, 1.5)
}

#[test]
fn basic_map_samples_flipped_images_with_the_uv_matrix() {
    let (mut h, desc) = quad_harness(false);
    // Image rows top → bottom: red green / blue white.
    let image = rgba(&[
        [255, 0, 0, 255],
        [0, 255, 0, 255],
        [0, 0, 255, 255],
        [255; 4],
    ]);
    let mut tex = texture_record(7, 2, 2, TEX_RGBA8, &image);
    tex.flags = crate::abi::TEXF_FLIP_Y;
    let mats = [material(1, MATERIAL_BASIC, WHITE, 0)];
    let map_records = [maps_record(1, &[(MAP_MAP, 7)])];
    let items = [quad_item(1)];
    let info = h.submit_textured(&desc, &items, &mats, &[], &[], &[tex], &map_records);
    assert_eq!((info.errors, info.draw_calls, info.textures), (0, 1, 1));
    h.render().expect("render");
    let px = h.pixels();
    assert_eq!(
        pixel(&px, 16, 3, 3)[..3],
        [255, 0, 0],
        "top-left = image top-left"
    );
    assert_eq!(pixel(&px, 16, 12, 3)[..3], [0, 255, 0]);
    assert_eq!(pixel(&px, 16, 3, 12)[..3], [0, 0, 255]);
    assert_eq!(pixel(&px, 16, 12, 12)[..3], [255, 255, 255]);
    // Texture.offset (0.5, 0) with RepeatWrapping: the matrix shifts the lookup half a tile.
    let mut shifted = map_records;
    shifted[0].maps[MAP_MAP as usize].uv_matrix = [1.0, 0.0, 0.0, 1.0, 0.5, 0.0];
    let state = RaviaThreeTexture {
        data: 0,
        byte_len: 0,
        wrap_s: WRAP_REPEAT,
        wrap_t: WRAP_REPEAT,
        ..tex
    };
    let info = h.submit_textured(&desc, &items, &[], &[], &[], &[state], &shifted);
    assert_eq!(info.errors, 0);
    h.render().expect("render");
    let px = h.pixels();
    assert_eq!(pixel(&px, 16, 3, 3)[..3], [0, 255, 0]);
    assert_eq!(pixel(&px, 16, 12, 3)[..3], [255, 0, 0]);
}

#[test]
fn colour_space_and_pending_defaults() {
    let (mut h, desc) = quad_harness(false);
    let grey = [128u8, 128, 128, 255];
    let mut srgb = texture_record(1, 1, 1, TEX_RGBA8, &grey);
    srgb.color_space = TEX_COLOR_SPACE_SRGB;
    let linear = texture_record(2, 1, 1, TEX_RGBA8, &grey);
    let mats = [material(1, MATERIAL_BASIC, WHITE, 0)];
    let items = [quad_item(1)];
    // Pending (slot 3 never uploaded): the white default → the material colour.
    let pending = [maps_record(1, &[(MAP_MAP, 3)])];
    let info = h.submit_textured(&desc, &items, &mats, &[], &[], &[srgb, linear], &pending);
    assert_eq!(
        info.errors, 0,
        "an unknown texture slot binds the default silently"
    );
    h.render().expect("render");
    near(
        h.centre(),
        [255, 255, 255],
        0,
        "pending map → white default",
    );
    let pipelines = h.renderer.frame_capacities().pipelines;
    // sRGB 128 decodes to linear 0.216 and is re-encoded by the output pass → 128.
    let info = h.submit_textured(
        &desc,
        &items,
        &[],
        &[],
        &[],
        &[],
        &[maps_record(1, &[(MAP_MAP, 1)])],
    );
    assert_eq!(info.errors, 0);
    h.render().expect("render");
    near(h.centre(), [128, 128, 128], 1, "sRGB texture");
    assert_eq!(
        h.renderer.frame_capacities().pipelines,
        pipelines,
        "same mask, same pipeline"
    );
    // A linear texture holds 0.502 → sRGB 188.
    h.submit_textured(
        &desc,
        &items,
        &[],
        &[],
        &[],
        &[],
        &[maps_record(1, &[(MAP_MAP, 2)])],
    );
    h.render().expect("render");
    near(h.centre(), [188, 188, 188], 1, "linear texture");
    // map → none: back to the plain Basic pipeline.
    h.submit_textured(&desc, &items, &[], &[], &[], &[], &[maps_record(1, &[])]);
    h.render().expect("render");
    near(h.centre(), [255, 255, 255], 0, "no map");
}

#[test]
fn light_map_basic_reciprocal_pi_lambert_irradiance_and_uv1() {
    let (mut h, desc) = quad_harness(true);
    // 2 × 1: black at u < 0.5, white at u ≥ 0.5.
    let texels = rgba(&[[0, 0, 0, 255], [255; 4]]);
    let tex = texture_record(1, 2, 1, TEX_RGBA8, &texels);
    let mats = [
        material(1, MATERIAL_BASIC, WHITE, 0),
        material(2, MATERIAL_LAMBERT, WHITE, 0),
    ];
    let mut light_uv1 = maps_record(1, &[(MAP_LIGHT, 1)]);
    light_uv1.maps[MAP_LIGHT as usize].channel = 1; // uv1 = (0.9, 0.5) → white
    for (material, expected) in [(1, 152), (2, 152)] {
        let mut rec = light_uv1;
        rec.material = material;
        let items = [quad_item(material)];
        let info = h.submit_textured(&desc, &items, &mats, &[], &[], &[tex], &[rec]);
        assert_eq!(info.errors, 0);
        h.render().expect("render");
        // Basic: white × light map / π; Lambert: light map irradiance × white / π → 0.318 linear.
        near(h.centre(), [expected; 3], 1, "light map");
    }
    // Without the uv1 attribute the channel-1 lookup reads (0, 0) → black texel.
    let quad = Quad::new(1.0);
    let release = RaviaThreeRelease {
        kind: crate::abi::RELEASE_GEOMETRY,
        slot: 1,
    };
    let items = [quad_item(1)];
    let mut basic = light_uv1;
    basic.material = 1;
    h.submit_textured(&desc, &[], &[], &[], &[release], &[], &[]);
    let info = h.submit_textured(
        &desc,
        &items,
        &[],
        &quad.uploads(1, true, false),
        &[],
        &[],
        &[basic],
    );
    assert_eq!(info.errors, 0);
    h.render().expect("render");
    near(h.centre(), [0, 0, 0], 0, "absent uv1 reads (0, 0)");
}

#[test]
fn displacement_moves_vertices_along_the_normal() {
    let mut h = warmed(16);
    let quad = Quad::new(0.5);
    let desc = frame_desc(3.0, [0.0, 0.0, 0.0, 1.0]);
    let mut mat = material(1, MATERIAL_LAMBERT, [0.0, 0.0, 0.0, 1.0], 0);
    mat.params[0] = [1.0, 1.0, 1.0, 0.0]; // emissive white, no lights
    let white = [255u8; 4];
    let tex = texture_record(1, 1, 1, TEX_RGBA8, &white);
    let items = [item(1, 1, 1, IDENTITY, 3.0)];
    let mut rec = maps_record(1, &[(MAP_DISPLACEMENT, 1)]);
    rec.displacement_scale = 1.5;
    rec.displacement_bias = 0.5;
    let edge = |h: &Harness| pixel(&h.pixels(), 16, 3, 8);
    let info = h.submit_textured(
        &desc,
        &items,
        &[mat],
        &quad.uploads(1, true, false),
        &[],
        &[],
        &[],
    );
    assert_eq!(info.errors, 0);
    h.render().expect("render");
    assert_eq!(edge(&h)[..3], [0, 0, 0], "small quad far away");
    // map.x · 1.5 + 0.5 = 2 towards the camera: the quad is 1 unit away and fills the view.
    let info = h.submit_textured(&desc, &items, &[], &[], &[], &[tex], &[rec]);
    assert_eq!(info.errors, 0);
    h.render().expect("render");
    assert_eq!(edge(&h)[..3], [255, 255, 255], "displaced quad");
}

/// 3D text: one pass although two-sided, colour from the tint or the page, nothing without a page on the GPU.
#[test]
fn text_pages_draw_once_and_vanish_without_their_texture() {
    let (mut h, desc) = quad_harness(false);
    let (inside, outside) = ([255u8], [0u8]);
    let blue = [0u8, 0, 255, 255];
    let textures = [
        texture_record(1, 1, 1, TEX_R8, &inside),
        texture_record(2, 1, 1, TEX_R8, &outside),
        texture_record(3, 1, 1, TEX_RGBA8, &blue),
    ];
    let green = [0.0, 1.0, 0.0, 1.0];
    let white = [1.0; 4];
    let cases = [
        (MAT_SDF, green, 1, [0, 255, 0, 255]),
        (MAT_SDF, green, 2, [0, 0, 0, 255]),
        (MAT_SDF, green, 9, [0, 0, 0, 255]),
        (MAT_TEXT_COLOR, white, 3, [0, 0, 255, 255]),
        (MAT_TEXT_COLOR, white, 9, [0, 0, 0, 255]),
    ];
    for (i, (flag, color, texture, expected)) in cases.into_iter().enumerate() {
        let mut mat = material(1, MATERIAL_BASIC, color, MAT_TRANSPARENT | flag);
        mat.side = SIDE_DOUBLE;
        let new_textures: &[RaviaThreeTexture] = if i == 0 { &textures } else { &[] };
        let info = submit_all(
            &mut h,
            &desc,
            &[quad_item(1)],
            &[mat],
            &[],
            &[],
            new_textures,
            &[maps_record(1, &[(MAP_MAP, texture)])],
            &[],
        );
        assert_eq!((info.errors, info.draw_calls), (0, 1), "case {i}");
        h.render().expect("render");
        assert_eq!(h.centre(), expected, "case {i}");
    }
}

/// Small text: neighbouring pixels jump from far inside to far outside, and both must stay fully drawn or empty.
#[test]
fn small_text_has_no_halo() {
    let (mut h, desc) = quad_harness(false);
    let mut mat = material(1, MATERIAL_BASIC, WHITE, MAT_TRANSPARENT | MAT_SDF);
    mat.side = SIDE_DOUBLE;
    for start in 0..32_usize {
        let step: Vec<u8> = (0..32).map(|x| if x < start { 0 } else { 255 }).collect();
        let info = submit_all(
            &mut h,
            &desc,
            &[quad_item(1)],
            &[mat],
            &[],
            &[],
            &[texture_record(start as u32 + 1, 32, 1, TEX_R8, &step)],
            &[maps_record(1, &[(MAP_MAP, start as u32 + 1)])],
            &[],
        );
        assert_eq!(info.errors, 0);
        h.render().expect("render");
        for (i, texel) in h.pixels().chunks_exact(4).enumerate() {
            assert!(
                texel[0] == 0 || texel[0] == 255,
                "step at {start}, pixel {i}: {texel:?}"
            );
        }
    }
}

#[test]
fn neutral_normal_map_matches_the_unmapped_surface_and_bump_runs() {
    let (mut h, desc) = quad_harness(false);
    let lights = [directional([0.3, 0.2, 1.0], 2.0)];
    let mut mat = material(1, MATERIAL_STANDARD, [0.8, 0.8, 0.8, 1.0], 0);
    mat.params[2] = [0.6, 0.0, 0.0, 0.0];
    mat.side = SIDE_DOUBLE;
    let items = [quad_item(1)];
    let flat = [128u8, 128, 255, 255];
    let normal_tex = texture_record(1, 1, 1, TEX_RGBA8, &flat);
    let rg = [128u8, 128];
    let normal_rg = texture_record(2, 1, 1, TEX_RG8, &rg);
    let grey = [100u8];
    let bump = texture_record(3, 1, 1, TEX_R8, &grey);
    let info = submit_all(
        &mut h,
        &desc,
        &items,
        &[mat],
        &[],
        &[],
        &[normal_tex, normal_rg, bump],
        &[],
        &lights,
    );
    assert_eq!(info.errors, 0);
    h.render().expect("render");
    let plain = h.centre();
    assert!(plain[0] > 40, "lit: {plain:?}");
    let cases = [
        maps_record(1, &[(MAP_NORMAL, 1)]),
        maps_record(1, &[(MAP_NORMAL, 2)]), // two-channel: z reconstructed
        maps_record(1, &[(MAP_NORMAL, 9)]), // pending: neutral (128, 128, 255) default
        maps_record(1, &[(MAP_BUMP, 3)]),   // constant height: no slope
        maps_record(1, &[(MAP_BUMP, 9)]),
    ];
    for (i, rec) in cases.iter().enumerate() {
        for flags in [0, MAT_FLAT_SHADING] {
            let mut m = mat;
            m.flags |= flags;
            let info = submit_all(&mut h, &desc, &items, &[m], &[], &[], &[], &[*rec], &lights);
            assert_eq!(info.errors, 0);
            h.render().expect("render");
            near(
                h.centre(),
                [plain[0], plain[1], plain[2]],
                3,
                &format!("case {i} flags {flags}"),
            );
        }
    }
    // Wireframe disables the bump perturbation (still renders).
    let mut wire = mat;
    wire.flags |= MAT_WIREFRAME;
    let info = submit_all(
        &mut h,
        &desc,
        &items,
        &[wire],
        &[],
        &[],
        &[],
        &[cases[3]],
        &lights,
    );
    assert_eq!(info.errors, 0);
    h.render().expect("render");
}

/// The quad turned 180° about y: its back face looks at the camera and `u` grows towards −x.
const TURNED: [f32; 16] = [
    -1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, -1.0, 0.0, 0.0, 0.0, 0.0, 1.0,
];

#[test]
fn normal_and_bump_maps_tilt_towards_plus_x_on_front_and_back_faces() {
    let (mut h, desc) = quad_harness(false);
    // A height ramp falling along +u (high at u = 0) and a tangent-space normal tilted to +u:
    // both tilt the visible surface towards local +x. Seen from behind (turned quad, DoubleSide),
    // the heights invert and the frame flips with the face (r186 negateOnBackSide /
    // faceDirection), so the visible normal tilts towards world +x again.
    let ramp = [255u8, 170, 85, 0];
    let mut bump = texture_record(1, 4, 1, TEX_R8, &ramp);
    bump.mag_filter = crate::abi::FILTER_LINEAR;
    bump.min_filter = crate::abi::FILTER_LINEAR;
    let tilted = [191u8, 128, 238, 255]; // (0.5, 0, 0.866) · 0.5 + 0.5
    let normal = texture_record(2, 1, 1, TEX_RGBA8, &tilted);
    let mut mat = material(1, MATERIAL_LAMBERT, [0.8, 0.8, 0.8, 1.0], 0);
    mat.side = SIDE_DOUBLE;
    let info = submit_all(
        &mut h,
        &desc,
        &[],
        &[mat],
        &[],
        &[],
        &[bump, normal],
        &[],
        &[],
    );
    assert_eq!(info.errors, 0);
    let mut bump_rec = maps_record(1, &[(MAP_BUMP, 1)]);
    bump_rec.bump_scale = 4.0;
    let normal_rec = maps_record(1, &[(MAP_NORMAL, 2)]);
    let plain_rec = maps_record(1, &[]);
    let mut shade = |rec: &RaviaThreeMaterialMaps, flags: u32, world, light: [f32; 3]| {
        let mut m = mat;
        m.flags |= flags;
        let items = [item(1, 1, 1, world, 1.5)];
        let lights = [directional(light, PI)];
        let info = submit_all(&mut h, &desc, &items, &[m], &[], &[], &[], &[*rec], &lights);
        assert_eq!(info.errors, 0);
        h.render().expect("render");
        i32::from(h.centre()[0])
    };
    for (face, world) in [("front", IDENTITY), ("back", TURNED)] {
        for flags in [0, MAT_FLAT_SHADING] {
            for (name, rec) in [("bump", &bump_rec), ("normal", &normal_rec)] {
                for (from, light, brighter) in [
                    ("+x", [1.0, 0.0, 1.0], true),
                    ("-x", [-1.0, 0.0, 1.0], false),
                ] {
                    let plain = shade(&plain_rec, flags, world, light);
                    let mapped = shade(rec, flags, world, light);
                    let what = format!(
                        "{name} map, {face} face, flags {flags}, light from {from}: plain {plain}, mapped {mapped}"
                    );
                    assert!(plain > 60 && plain < 240, "{what}");
                    if brighter {
                        assert!(mapped > plain + 8, "{what}");
                    } else {
                        assert!(mapped + 8 < plain, "{what}");
                    }
                }
            }
        }
    }
}

#[test]
fn normal_and_bump_maps_tilt_towards_plus_y_on_the_front_face_and_minus_y_on_the_back() {
    let (mut h, desc) = quad_harness(false);
    // The v-axis companion of the +x test: a height ramp falling along +v (high at v = 0) and a
    // tangent-space normal tilted to +v (green up, r186 / OpenGL convention) tilt the visible
    // front face towards +y (v grows with y). Turned about y, the back face keeps v growing
    // towards world +y, but its visible normal is the physical one negated (r186
    // faceDirection), so it tilts towards world -y. The ramp is uploaded both as a data texture
    // (flipY false: row 0 at v = 0) and as an image (flipY true, the r186 image default: row 0
    // at v = 1), with the rows ordered so the height falls along +v in UV space either way.
    let rows_data = [255u8, 170, 85, 0];
    let rows_image = [0u8, 85, 170, 255];
    let ramp = |slot, data: &[u8], flags| {
        let mut bump = texture_record(slot, 1, 4, TEX_R8, data);
        bump.flags = flags;
        bump.mag_filter = crate::abi::FILTER_LINEAR;
        bump.min_filter = crate::abi::FILTER_LINEAR;
        bump
    };
    let bump_data = ramp(1, &rows_data, 0);
    let bump_image = ramp(3, &rows_image, crate::abi::TEXF_FLIP_Y);
    let tilted = [128u8, 191, 238, 255]; // (0, 0.5, 0.866) · 0.5 + 0.5
    let mut normal = texture_record(2, 1, 1, TEX_RGBA8, &tilted);
    normal.flags = crate::abi::TEXF_FLIP_Y;
    let mut mat = material(1, MATERIAL_LAMBERT, [0.8, 0.8, 0.8, 1.0], 0);
    mat.side = SIDE_DOUBLE;
    let info = submit_all(
        &mut h,
        &desc,
        &[],
        &[mat],
        &[],
        &[],
        &[bump_data, normal, bump_image],
        &[],
        &[],
    );
    assert_eq!(info.errors, 0);
    let bump_rec = |slot| {
        let mut rec = maps_record(1, &[(MAP_BUMP, slot)]);
        rec.bump_scale = 4.0;
        rec
    };
    let (bump_data_rec, bump_image_rec) = (bump_rec(1), bump_rec(3));
    let normal_rec = maps_record(1, &[(MAP_NORMAL, 2)]);
    let plain_rec = maps_record(1, &[]);
    let mut shade = |rec: &RaviaThreeMaterialMaps, flags: u32, world, light: [f32; 3]| {
        let mut m = mat;
        m.flags |= flags;
        let items = [item(1, 1, 1, world, 1.5)];
        let lights = [directional(light, PI)];
        let info = submit_all(&mut h, &desc, &items, &[m], &[], &[], &[], &[*rec], &lights);
        assert_eq!(info.errors, 0);
        h.render().expect("render");
        i32::from(h.centre()[0])
    };
    for (face, world, towards_plus_y) in [("front", IDENTITY, true), ("back", TURNED, false)] {
        for flags in [0, MAT_FLAT_SHADING] {
            for (name, rec) in [
                ("bump (data)", &bump_data_rec),
                ("bump (flipY image)", &bump_image_rec),
                ("normal", &normal_rec),
            ] {
                for (from, light, plus_y) in [
                    ("+y", [0.0, 1.0, 1.0], true),
                    ("-y", [0.0, -1.0, 1.0], false),
                ] {
                    let plain = shade(&plain_rec, flags, world, light);
                    let mapped = shade(rec, flags, world, light);
                    let what = format!(
                        "{name} map, {face} face, flags {flags}, light from {from}: plain {plain}, mapped {mapped}"
                    );
                    assert!(plain > 60 && plain < 240, "{what}");
                    if plus_y == towards_plus_y {
                        assert!(mapped > plain + 8, "{what}");
                    } else {
                        assert!(mapped + 8 < plain, "{what}");
                    }
                }
            }
        }
    }
}

#[test]
fn toon_gradient_and_matcap_maps() {
    let (mut h, desc) = quad_harness(false);
    // Light from behind the quad: dot(N, L) = −1 → gradient coordinate 0 → first texel 80.
    let lights = [directional([0.0, 0.0, -1.0], PI)];
    let gradient = [80u8, 160, 255];
    let toon_tex = texture_record(1, 3, 1, TEX_R8, &gradient);
    let green = [0u8, 255, 0, 255];
    let matcap_tex = texture_record(2, 1, 1, TEX_RGBA8, &green);
    let toon = material(1, MATERIAL_TOON, WHITE, 0);
    let items = [quad_item(1)];
    let info = submit_all(
        &mut h,
        &desc,
        &items,
        &[toon],
        &[],
        &[],
        &[toon_tex, matcap_tex],
        &[],
        &lights,
    );
    assert_eq!(info.errors, 0);
    h.render().expect("render");
    // Default two-tone gradient: 0.7 × white → sRGB 218.
    near(h.centre(), [218, 218, 218], 2, "toon default");
    let info = submit_all(
        &mut h,
        &desc,
        &items,
        &[],
        &[],
        &[],
        &[],
        &[maps_record(1, &[(MAP_GRADIENT, 1)])],
        &lights,
    );
    assert_eq!(info.errors, 0);
    h.render().expect("render");
    // 80 / 255 = 0.314 linear → sRGB 152.
    near(h.centre(), [152, 152, 152], 2, "toon gradient map");
    let matcap = material(2, MATERIAL_MATCAP, WHITE, 0);
    let items = [quad_item(2)];
    let info = submit_all(
        &mut h,
        &desc,
        &items,
        &[matcap],
        &[],
        &[],
        &[],
        &[maps_record(2, &[(MAP_MATCAP, 2)])],
        &[],
    );
    assert_eq!(info.errors, 0);
    h.render().expect("render");
    near(h.centre(), [0, 255, 0], 0, "matcap texture");
}

#[test]
fn physical_with_every_map_drops_by_d12_and_counts_once_per_submit() {
    let (mut h, desc) = quad_harness(true);
    let white = [255u8; 4];
    let tex = texture_record(1, 1, 1, TEX_RGBA8, &white);
    let mut mat = material(1, MATERIAL_PHYSICAL, WHITE, 0);
    mat.params[2] = [0.5, 0.0, 0.0, 0.0];
    mat.params[3] = [1.0, 0.3, 1.0, 0.5];
    mat.params[4] = [1.0, 1.0, 1.0, 0.0];
    mat.params[5] = [1.0, 1.0, 1.0, 1.0];
    mat.params[6] = [1.5, 0.0, 0.0, 0.0];
    let every: Vec<(u32, u32)> = (0..MAP_COUNT as u32)
        .filter(|m| allowed_maps(MATERIAL_PHYSICAL) & (1 << m) != 0 && *m != MAP_BUMP)
        .map(|m| (m, 1))
        .collect();
    let mut rec = maps_record(1, &every);
    rec.maps[MAP_AO as usize].channel = 1;
    rec.displacement_scale = 0.0;
    // Two items share the material: the 4 drops count once per submit.
    let items = [quad_item(1), item(1, 1, 2, IDENTITY, 1.5)];
    let lights = [directional([0.0, 0.0, 1.0], 2.0)];
    for _ in 0..2 {
        let info = submit_all(
            &mut h,
            &desc,
            &items,
            &[mat],
            &[],
            &[],
            &[tex],
            &[rec],
            &lights,
        );
        assert_eq!(info.errors, 4);
        h.render()
            .expect("render with 11 fragment maps + displacement");
    }
    assert!(h.centre()[0] > 0);
    // An invalid record is skipped and counted; bad channels and slots count and fall back.
    let mut bad = rec;
    bad.reserved = [1, 0];
    let mut channel = rec;
    channel.maps[MAP_MAP as usize].channel = 7;
    channel.maps[MAP_ALPHA as usize].texture = crate::resources::MAX_SLOTS;
    let mut nan = rec;
    nan.maps[0].uv_matrix[0] = f32::NAN;
    let mut mask = rec;
    mask.mask |= 1 << 25;
    let info = submit_all(
        &mut h,
        &desc,
        &[],
        &[],
        &[],
        &[],
        &[],
        &[bad, channel, nan, mask],
        &[],
    );
    assert_eq!(info.errors, 1 + 2 + 1 + 1);
}

// ---- Caches, release, purge ---------------------------------------------------------------------

#[test]
fn map_mask_cache() {
    let (mut h, desc) = quad_harness(false);
    let a = [200u8, 100, 50, 255];
    let b = [10u8, 220, 90, 255];
    let textures = [
        texture_record(1, 1, 1, TEX_RGBA8, &a),
        texture_record(2, 1, 1, TEX_RGBA8, &b),
    ];
    let mats: Vec<RaviaThreeMaterialRecord> = (1..=3)
        .map(|slot| material(slot, MATERIAL_STANDARD, WHITE, 0))
        .collect();
    let items: Vec<RaviaThreeDrawItem> = (1..=3).map(quad_item).collect();
    let masks: [&[(u32, u32)]; 4] = [
        &[(MAP_MAP, 1)],
        &[(MAP_MAP, 1), (MAP_ROUGHNESS, 2)],
        &[(MAP_NORMAL, 2), (MAP_AO, 1)],
        &[(MAP_EMISSIVE, 2), (MAP_METALNESS, 1), (MAP_MAP, 2)],
    ];
    let lights = [directional([0.0, 0.0, 1.0], 1.0)];
    let mut warm = None;
    for frame in 0..3 {
        for (step, mask) in masks.iter().enumerate() {
            let records: Vec<RaviaThreeMaterialMaps> =
                (1..=3).map(|m| maps_record(m, mask)).collect();
            let first = frame == 0 && step == 0;
            let info = submit_all(
                &mut h,
                &desc,
                &items,
                if first { &mats } else { &[] },
                &[],
                &[],
                if first { &textures } else { &[] },
                &records,
                &lights,
            );
            assert_eq!(info.errors, 0);
            h.render().expect("render");
        }
        let caps = h.renderer.frame_capacities();
        if frame == 0 {
            warm = Some(caps);
        } else {
            assert_eq!(Some(caps), warm, "frame {frame}: stable after warm-up");
        }
    }
    let caps = warm.expect("warm");
    // 3 materials × 4 masks bind groups, 1 sampler state, one pipeline per mask.
    assert_eq!((caps.map_groups, caps.samplers), (12, 1));
    assert_eq!(h.renderer.maps.layout_count(), 4);
}

#[test]
fn shared_texture_one_sampler_then_release_and_purge_drop_everything() {
    let (mut h, desc) = quad_harness(false);
    let texel = [90u8, 90, 90, 255];
    let tex = texture_record(5, 1, 1, TEX_RGBA8, &texel);
    let mats: Vec<RaviaThreeMaterialRecord> = (1..=50)
        .map(|slot| material(slot, MATERIAL_BASIC, WHITE, 0))
        .collect();
    let shared: Vec<RaviaThreeMaterialMaps> =
        (1..=50).map(|m| maps_record(m, &[(MAP_MAP, 5)])).collect();
    let items: Vec<RaviaThreeDrawItem> = (1..=50).map(quad_item).collect();
    let info = h.submit_textured(&desc, &items, &mats, &[], &[], &[tex], &shared);
    assert_eq!(info.errors, 0);
    h.render().expect("render");
    let caps = h.renderer.frame_capacities();
    assert_eq!((caps.map_groups, caps.samplers), (50, 1));

    // RELEASE_MATERIAL drops that material's maps and bind group.
    let release_material = RaviaThreeRelease {
        kind: RELEASE_MATERIAL,
        slot: 50,
    };
    h.submit_textured(&desc, &items[..49], &[], &[], &[release_material], &[], &[]);
    assert_eq!(h.renderer.frame_capacities().map_groups, 49);

    // RELEASE_TEXTURE drops the texture, every bind group referencing it and the sampler.
    let release = RaviaThreeRelease {
        kind: RELEASE_TEXTURE,
        slot: 5,
    };
    let info = h.submit_textured(&desc, &items[..49], &[], &[], &[release], &[], &[]);
    assert_eq!((info.textures, info.texture_bytes), (0, 0));
    let caps = h.renderer.frame_capacities();
    assert_eq!((caps.map_groups, caps.samplers), (0, 0));
    // Drawn again: rebuilt against the default texture.
    h.render().expect("render with defaults");
    assert_eq!(h.renderer.frame_capacities().map_groups, 49);

    // Re-upload, render, then purge: textures, bind groups and samplers to 0.
    let info = h.submit_textured(&desc, &items[..49], &[], &[], &[], &[tex], &[]);
    assert_eq!(info.textures, 1);
    h.render().expect("render");
    h.renderer.purge_textures();
    let caps = h.renderer.frame_capacities();
    let info = h.renderer.query_info();
    assert_eq!(
        (
            caps.map_groups,
            caps.samplers,
            info.textures,
            info.texture_bytes
        ),
        (0, 0, 0, 0)
    );
    h.render().expect("render after purge (defaults)");
    // A device reset drops the GPU side and rebuilds lazily.
    h.renderer.reset_gpu_state();
    assert_eq!(h.renderer.frame_capacities().map_groups, 0);
}

#[test]
fn failed_generated_pipeline_is_cached_as_failed_and_keeps_no_module() {
    let h = warmed(4);
    let mut pipelines = Pipelines::new(&h.device, &h.queue).expect("pipelines");
    let key = PipelineKey {
        environment: 0,
        kind: MATERIAL_BASIC,
        side: 0,
        negative_determinant: false,
        blend: false,
        alpha_test: false,
        depth_test: true,
        depth_write: true,
        wireframe: false,
        flat: false,
        layout: VertexLayout(VertexLayout::UV),
        samples: 1,
        maps: 1 << MAP_MAP,
    };
    // A group-2 layout without the map bindings the generated module declares: the pipeline
    // fails validation inside the scope.
    let empty = h
        .device
        .create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: None,
            entries: &[],
        });
    let (pipeline, created) = pipelines.get(&h.device, &key, Some(&empty));
    assert!(pipeline.is_none() && created);
    assert_eq!(pipelines.generated_count(), 0, "broken module dropped");
    let (pipeline, created) = pipelines.get(&h.device, &key, Some(&empty));
    assert!(pipeline.is_none() && !created, "the key stays failed");
    // A maps key without a layout fails without touching the device.
    let other = PipelineKey { samples: 4, ..key };
    assert!(pipelines.get(&h.device, &other, None).0.is_none());
    // The real layout works and keeps its module.
    let mut maps = MaterialMaps::default();
    let good = PipelineKey {
        depth_write: false,
        ..key
    };
    let layout = maps.layout(&h.device, good.maps);
    assert!(pipelines.get(&h.device, &good, Some(layout)).0.is_some());
    assert_eq!(pipelines.generated_count(), 1);
    assert_eq!(pipelines.cached(), 3);
}

#[test]
fn back_references_follow_rebuilt_evicted_and_released_groups() {
    let h = warmed(4);
    let mut textures = crate::textures::Textures::default();
    let white = [255u8; 4];
    for slot in 1..=6 {
        let rec = texture_record(slot, 1, 1, TEX_RGBA8, &white);
        assert!(textures.apply(&h.device, &h.queue, &rec, Some(&white)).ok);
    }
    let mut maps = MaterialMaps::default();
    let bind = |maps: &mut MaterialMaps, textures: &crate::textures::Textures, texture| {
        assert_eq!(maps.apply(&maps_record(1, &[(MAP_MAP, texture)])), 0);
        assert!(maps
            .bind(&h.device, &h.queue, textures, 1, MATERIAL_BASIC)
            .is_some());
    };
    bind(&mut maps, &textures, 1);
    assert_eq!(maps.back_ref_count(), 1);
    // Same mask, another texture: the rebuilt group no longer reaches texture 1.
    bind(&mut maps, &textures, 2);
    assert_eq!(maps.back_ref_count(), 1);
    // Different masks fill the per-material group cache; the evicted oldest group unrefs.
    for (i, map) in [MAP_ALPHA, MAP_AO, MAP_LIGHT, MAP_SPECULAR]
        .into_iter()
        .enumerate()
    {
        let mut rec = maps_record(1, &[(map, 3 + i as u32)]);
        rec.mask |= 1 << MAP_MAP;
        rec.maps[MAP_MAP as usize].texture = 2;
        assert_eq!(maps.apply(&rec), 0);
        let kind = if map == MAP_SPECULAR {
            MATERIAL_PHONG
        } else {
            MATERIAL_BASIC
        };
        assert!(maps.bind(&h.device, &h.queue, &textures, 1, kind).is_some());
    }
    // Groups alive: the last four masks, each with texture 2 plus one of 3..=6.
    assert_eq!(maps.back_ref_count(), 5);
    maps.forget_texture(3);
    assert_eq!(maps.back_ref_count(), 4, "texture 3's group dropped");
    maps.release_material(1);
    assert_eq!(
        maps.back_ref_count(),
        0,
        "released material leaves no back-reference"
    );
    assert_eq!(maps.sampler_count(), 0);
}

#[test]
fn object_space_requires_an_active_normal_and_no_other_reserved_flags() {
    let mut store = crate::material_maps::MaterialMaps::default();
    let mut record = maps_record(1, &[(MAP_NORMAL, 1)]);
    record.reserved[1] = 1;
    assert_eq!(store.apply(&record), 0);
    record.reserved[1] = 2;
    assert_eq!(store.apply(&record), 1);
    record.reserved[1] = 1;
    record.mask = 0;
    assert_eq!(store.apply(&record), 1);
}

#[test]
fn physical_eleven_maps_shadow_projector_and_environment_fit_together() {
    let (mut h, mut desc) = quad_harness(true);
    desc.shadow_mode = 2;
    let (mut light, mut shadow) = crate::tests_shadows::request(0, crate::abi::LIGHT_SPOT);
    light.flags = 3;
    shadow.map_slot = 1;
    shadow.width = 32;
    shadow.height = 32;
    let lights = [light];
    let shadows = [shadow];
    let selected = effective_mask(
        MATERIAL_PHYSICAL,
        allowed_maps(MATERIAL_PHYSICAL) & !(1 << MAP_BUMP),
    )
    .0;
    assert_eq!((selected & !(1 << MAP_DISPLACEMENT)).count_ones(), 11);
    let entries: Vec<_> = (0..MAP_COUNT as u32)
        .filter(|m| selected & (1 << m) != 0)
        .map(|m| (m, 1))
        .collect();
    let mut maps = maps_record(1, &entries);
    maps.displacement_scale = 0.;
    let textures = [texture_record(1, 1, 1, TEX_RGBA8, &[255; 4])];
    let mut mat = material(1, MATERIAL_PHYSICAL, WHITE, 0);
    mat.params[2] = [0.5, 0., 0., 0.];
    mat.params[6] = [1.5, 0., 0., 0.];
    let mut draw = quad_item(1);
    draw.flags |= 0b1100;
    let items = [draw];
    h.submit_textured(&desc, &items, &[mat], &[], &[], &textures, &[maps]);
    let mut result = 0;
    let mut binding = crate::environment_abi::Record {
        kind: 2,
        slot: 1,
        source: 2,
        flags: 306,
        ..Default::default()
    };
    binding.p[3] = 1.;
    binding.p[4] = 1.;
    let rows = [
        binding,
        crate::environment_abi::Record {
            kind: 4,
            slot: 2,
            source: 1,
            flags: 1,
            a: 16,
            result: std::ptr::from_mut(&mut result) as u64,
            ..Default::default()
        },
    ];
    let mut warm = None;
    for i in 0..5 {
        // SAFETY: all arrays and the exclusive job result are live until submit returns.
        let input = unsafe {
            FrameInput::new(&desc, &items, &[], &[], &[])
                .expect("frame")
                .with_lights(&lights)
                .with_shadows(&shadows)
                .with_environment(&rows[..if i == 0 { 2 } else { 1 }])
                .expect("records")
        };
        let info = h.renderer.submit(&input).expect("submit");
        assert_eq!(info.errors, 0);
        h.render().expect("full downlevel layout");
        assert_eq!(result, 1);
        assert_eq!((h.renderer.query_info().flags >> 8) & 255, 1);
        assert_eq!(
            *warm.get_or_insert_with(|| h.renderer.frame_capacities()),
            h.renderer.frame_capacities()
        );
    }
}
