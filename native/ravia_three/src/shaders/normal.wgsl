// Ported from three.js r186 (src/materials/nodes/MeshNormalNodeMaterial.js, src/nodes/accessors/Normal.js,
// src/nodes/utils/Packing.js packNormalToRGB), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

// MeshNormalMaterial: packed view-space normal, treated as sRGB and converted to linear
// (it round-trips through the output pass), alpha = opacity.

override WIREFRAME: bool = false;

struct NormalOut {
    @builtin(position) clip: vec4f,
    @location(0) normal_view: vec3f,
    @location(1) position_view: vec3f,
    @location(2) uv: vec2f,
    @location(3) uv1: vec2f,
}

fn normal_vertex(position: vec3f, normal: vec3f, uv: vec2f, uv1: vec2f) -> NormalOut {
    var displaced = position;
    if HAS_MAP_DISPLACEMENT {
        displaced += normalize(normal) * (map_displacement(uv, uv1).r * maps.displacement_scale + maps.displacement_bias);
    }
    let p = draw.model_view * vec4f(displaced, 1.0);
    return NormalOut(camera.projection * p, draw.normal_matrix * normal, p.xyz, uv, uv1);
}

fn normal_color(in: NormalOut, front: bool, flat: bool) -> vec4f {
    let d = Derivatives(dpdx(in.position_view), -dpdy(in.position_view), dpdx(in.uv), -dpdy(in.uv));
    var n = negate_on_back_side(normalize(in.normal_view), front);
    if flat {
        n = normalize(cross(d.q0, d.q1));
    }
    if HAS_MAP_NORMAL {
        n = apply_normal_map(map_normal(in.uv, in.uv1), n, d, flat, front);
    } else if HAS_MAP_BUMP && !WIREFRAME {
        let ll = map_bump_at(in.uv).r;
        let dx = map_bump_at(in.uv + d.st0).r - ll;
        let dy = map_bump_at(in.uv + d.st1).r - ll;
        n = perturb_normal_arb(n, d.q0, d.q1, vec2f(dx, dy) * maps.bump_scale, front);
    }
    let rgb = srgb_transfer_eotf(n * 0.5 + vec3f(0.5));
    return apply_fog(max(vec4f(rgb, draw.color.a), vec4f(0.0)), in.position_view);
}

@fragment
fn fs_normal(in: NormalOut, @builtin(front_facing) front: bool) -> @location(0) vec4f {
    return normal_color(in, front, false);
}

@fragment
fn fs_normal_flat(in: NormalOut, @builtin(front_facing) front: bool) -> @location(0) vec4f {
    return normal_color(in, front, true);
}
