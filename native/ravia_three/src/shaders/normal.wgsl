// Ported from three.js r186 (src/materials/nodes/MeshNormalNodeMaterial.js, src/nodes/accessors/Normal.js,
// src/nodes/utils/Packing.js packNormalToRGB), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

// MeshNormalMaterial: packed view-space normal, treated as sRGB and converted to linear
// (it round-trips through the output pass), alpha = opacity.

struct NormalOut {
    @builtin(position) clip: vec4<f32>,
    @location(0) normal_view: vec3<f32>,
    @location(1) position_view: vec3<f32>,
}

fn normal_vertex(position: vec3<f32>, normal: vec3<f32>) -> NormalOut {
    var out: NormalOut;
    let p = draw.model_view * vec4<f32>(position, 1.0);
    out.clip = camera.projection * p;
    out.position_view = p.xyz;
    out.normal_view = draw.normal_matrix * normal;
    return out;
}

@vertex
fn vs_normal(@location(0) position: vec3<f32>, @location(1) normal: vec3<f32>) -> NormalOut {
    return normal_vertex(position, normal);
}

// r186 normalLocal: a geometry without a `normal` attribute uses vec3(0, 1, 0).
@vertex
fn vs_normal_missing(@location(0) position: vec3<f32>) -> NormalOut {
    return normal_vertex(position, vec3<f32>(0.0, 1.0, 0.0));
}

// r186 node materials fog MeshNormalMaterial too (NodeMaterial.fog = true, plan m10b A9).
fn normal_color(n: vec3<f32>, position_view: vec3<f32>) -> vec4<f32> {
    let rgb = srgb_transfer_eotf(n * 0.5 + vec3<f32>(0.5));
    return apply_fog(max(vec4<f32>(rgb, draw.color.a), vec4<f32>(0.0)), position_view);
}

@fragment
fn fs_normal(in: NormalOut, @builtin(front_facing) front_facing: bool) -> @location(0) vec4<f32> {
    let n = negate_on_back_side(normalize(in.normal_view), front_facing);
    return normal_color(n, in.position_view);
}

// r186 normalFlat: positionView.dFdx().cross(positionView.dFdy()).normalize(), with the WGSL
// builder's `dFdy` → `- dpdy` mapping. Flat normals are never negated on back faces.
@fragment
fn fs_normal_flat(in: NormalOut) -> @location(0) vec4<f32> {
    let n = normalize(cross(dpdx(in.position_view), -dpdy(in.position_view)));
    return normal_color(n, in.position_view);
}
