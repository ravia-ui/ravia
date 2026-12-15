// Ported from three.js r186 (src/renderers/shaders/ShaderLib/depth.glsl.js, DEPTH_PACKING == 3200),
// MIT License, Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

// MeshDepthMaterial (BasicDepthPacking): vec4(vec3(1 - fragCoordZ), opacity), matching r186
// WebGLRenderer (plan delta Q3). WebGL's fragCoordZ = 0.5 * z_clip / w_clip + 0.5; Ravia's
// cameras use CoordinateSystem.WebGPU, whose NDC z already equals that, so fragCoordZ =
// z_clip / w_clip (interpolated like r186's vHighPrecisionZW). WebGL writes the value without
// colour-space encoding; the Ravia output pass sRGB-encodes, so the shader converts sRGB → linear
// first (the same round trip as normal.wgsl).

struct DepthOut {
    @builtin(position) clip: vec4<f32>,
    @location(0) high_precision_zw: vec2<f32>,
    @location(1) uv: vec2f,
    @location(2) uv1: vec2f,
}

fn depth_vertex(position: vec3f, normal: vec3f, uv: vec2f, uv1: vec2f) -> DepthOut {
    var p = position;
    if HAS_MAP_DISPLACEMENT {
        p += normalize(normal) * (map_displacement(uv, uv1).r * maps.displacement_scale + maps.displacement_bias);
    }
    let clip = camera.projection * (draw.model_view * vec4f(p, 1.0));
    return DepthOut(clip, clip.zw, uv, uv1);
}

@fragment
fn fs_depth(in: DepthOut) -> @location(0) vec4<f32> {
    // WebGL BasicDepthPacking uses the green channel of alphaMap. The cutout changes coverage
    // but the packed output alpha is the material opacity.
    let alpha = draw.color.a * map_map(in.uv, in.uv1).a * map_alpha(in.uv, in.uv1).g;
    if alpha < draw.params.x {
        discard;
    }
    let frag_coord_z = in.high_precision_zw.x / in.high_precision_zw.y;
    let rgb = srgb_transfer_eotf(vec3<f32>(1.0 - frag_coord_z));
    return vec4<f32>(clamp(rgb, vec3<f32>(0.0), vec3<f32>(1.0)), draw.color.a);
}
