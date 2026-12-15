//! Per-mask WGSL generation (plan F2b D6): the group-2 declarations and, for every map, a
//! `HAS_MAP_<NAME>` constant plus `map_<name>(uv0, uv1)` / `map_<name>_at(uv)` sampling functions. An
//! absent map gets a constant stub, so the call sites in `basic.wgsl` / `lights.wgsl` stay
//! unconditional. Also generates the `vs_main` vertex entry point of a [`VertexLayout`].
//!
//! Sources are built only on a pipeline-cache miss (a string build per new module, never per
//! frame).

use std::fmt::Write as _;

use crate::abi::{MAP_COUNT, MAP_DISPLACEMENT};
use crate::pipelines::VertexLayout;

/// WGSL names of the maps, in `MAP_*` order.
pub const MAP_NAMES: [&str; MAP_COUNT] = [
    "map",
    "alpha",
    "ao",
    "light",
    "emissive",
    "normal",
    "bump",
    "displacement",
    "roughness",
    "metalness",
    "specular",
    "gradient",
    "matcap",
    "clearcoat",
    "clearcoat_roughness",
    "clearcoat_normal",
    "sheen_color",
    "sheen_roughness",
    "specular_intensity",
    "specular_color",
];

/// Which generated mesh module a source is for.
#[derive(Copy, Clone, Debug, PartialEq, Eq, Hash)]
pub enum MeshModule {
    /// `MeshBasicMaterial` (`basic.wgsl`).
    Basic,
    /// The six lit kinds (`lights.wgsl`, `phong.wgsl`, `physical.wgsl`).
    Lit,
    /// Mapped linear-depth material.
    Depth,
    /// Packed view normals.
    Normal,
    /// Shadow depth only.
    Caster,
}

/// Group-2 binding of the texture of the present map with rank `k` (its sampler is `+ 1`).
#[must_use]
pub const fn texture_binding(rank: u32) -> u32 {
    1 + 2 * rank
}

/// Appends the group-2 declarations and the map functions of `mask` (post-D12) to `out`.
pub fn write_map_functions(out: &mut String, mask: u32) {
    if mask == 0 {
        // No group 2: a zeroed private copy keeps every `maps.*` reference valid; the HAS_MAP_*
        // constants are all false, so it is never read meaningfully.
        out.push_str("var<private> maps: MaterialMaps;\n");
    } else {
        out.push_str("@group(2) @binding(0) var<uniform> maps: MaterialMaps;\n");
    }
    let mut rank = 0;
    for (index, name) in MAP_NAMES.iter().enumerate() {
        let present = mask & (1 << index) != 0;
        let upper = name.to_ascii_uppercase();
        let _ = writeln!(out, "const HAS_MAP_{upper}: bool = {present};");
        if present {
            let binding = texture_binding(rank);
            rank += 1;
            let sample = if index as u32 == MAP_DISPLACEMENT {
                // Implicit LOD is illegal in the vertex stage.
                format!("textureSampleLevel(map_tex_{name}, map_smp_{name}, uv_t, 0.0)")
            } else {
                format!("textureSample(map_tex_{name}, map_smp_{name}, uv_t)")
            };
            let _ = write!(
                out,
                "@group(2) @binding({binding}) var map_tex_{name}: texture_2d<f32>;\n\
                 @group(2) @binding({sampler}) var map_smp_{name}: sampler;\n\
                 fn map_{name}_at(uv: vec2<f32>) -> vec4<f32> {{\n    \
                 let uv_t = maps.maps[{index}u].uv * vec3<f32>(uv, 1.0);\n    \
                 return {sample};\n}}\n\
                 fn map_{name}(uv0: vec2<f32>, uv1: vec2<f32>) -> vec4<f32> {{\n    \
                 return map_{name}_at(select(uv0, uv1, maps.maps[{index}u].channel == 1u));\n}}\n",
                sampler = binding + 1,
            );
        } else {
            let _ = write!(
                out,
                "fn map_{name}_at(uv: vec2<f32>) -> vec4<f32> {{ return vec4<f32>(1.0); }}\n\
                 fn map_{name}(uv0: vec2<f32>, uv1: vec2<f32>) -> vec4<f32> {{ return vec4<f32>(1.0); }}\n"
            );
        }
    }
}

/// Appends the `vs_main` entry point for `layout`: absent attributes use r186's defaults
/// (`normal` (0, 1, 0), white colour, `(0, 0)` UVs).
pub fn write_vertex_entry(out: &mut String, module: MeshModule, layout: VertexLayout) {
    let mut params = String::from("@location(0) position: vec3<f32>");
    if layout.normal() {
        params.push_str(", @location(1) normal: vec3<f32>");
    }
    let color = match layout.color() {
        3 => {
            params.push_str(", @location(2) color: vec3<f32>");
            "vec4<f32>(color, 1.0)"
        }
        4 => {
            params.push_str(", @location(2) color: vec4<f32>");
            "color"
        }
        _ => "vec4<f32>(1.0)",
    };
    let uv = if layout.uv() {
        params.push_str(", @location(3) uv: vec2<f32>");
        "uv"
    } else {
        "vec2<f32>(0.0)"
    };
    let uv1 = if layout.uv1() {
        params.push_str(", @location(4) uv1: vec2<f32>");
        "uv1"
    } else {
        "vec2<f32>(0.0)"
    };
    let normal = if layout.normal() {
        "normal"
    } else {
        "vec3f(0.0, 1.0, 0.0)"
    };
    let body = match module {
        MeshModule::Lit | MeshModule::Caster => {
            format!("LitOut {{\n    return lit_vertex(position, {normal}, {color}, {uv}, {uv1});")
        }
        MeshModule::Basic => format!(
            "BasicOut {{\n    return basic_vertex(position, {normal}, {color}, {uv}, {uv1});"
        ),
        MeshModule::Depth => {
            format!("DepthOut {{\n    return depth_vertex(position, {normal}, {uv}, {uv1});")
        }
        MeshModule::Normal => {
            format!("NormalOut {{\n    return normal_vertex(position, {normal}, {uv}, {uv1});")
        }
    };
    let _ = write!(out, "\n@vertex\nfn vs_main({params}) -> {body}\n}}\n");
}

/// The full WGSL source of a generated mesh module.
#[must_use]
pub fn module_source(module: MeshModule, mask: u32, layout: VertexLayout) -> String {
    let body = match module {
        MeshModule::Caster => include_str!("shaders/caster.wgsl"),
        MeshModule::Depth => include_str!("shaders/depth.wgsl"),
        MeshModule::Normal => include_str!("shaders/normal.wgsl"),
        MeshModule::Basic => include_str!("shaders/basic.wgsl"),
        MeshModule::Lit => concat!(
            include_str!("shaders/lights.wgsl"),
            include_str!("shaders/shadows.wgsl"),
            "\n",
            include_str!("shaders/phong.wgsl"),
            "\n",
            include_str!("shaders/physical.wgsl")
        ),
    };
    let mut out = String::with_capacity(48 * 1024);
    if module == MeshModule::Caster {
        out.push_str(include_str!("shaders/face.wgsl"));
        out.push_str("struct Draw { model_view:mat4x4f, normal_matrix:mat3x3f,color:vec4f,params:vec4f,lit:array<vec4f,7> }
@group(1) @binding(0) var<uniform> draw:Draw;
");
    } else {
        out.push_str(include_str!("shaders/common.wgsl"));
    }
    out.push('\n');
    out.push_str(include_str!("shaders/maps.wgsl"));
    out.push('\n');
    write_map_functions(&mut out, mask);
    out.push_str(body);
    write_vertex_entry(&mut out, module, layout);
    out
}
