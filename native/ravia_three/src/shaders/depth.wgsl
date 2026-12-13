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
}

@vertex
fn vs_depth(@location(0) position: vec3<f32>) -> DepthOut {
    var out: DepthOut;
    out.clip = camera.projection * (draw.model_view * vec4<f32>(position, 1.0));
    out.high_precision_zw = out.clip.zw;
    return out;
}

@fragment
fn fs_depth(in: DepthOut) -> @location(0) vec4<f32> {
    // r186 writes `opacity` unconditionally (also for non-transparent materials).
    let alpha = draw.color.a;
    let alpha_test = draw.params.x;
    if alpha_test > 0.0 && alpha <= alpha_test {
        discard;
    }
    let frag_coord_z = in.high_precision_zw.x / in.high_precision_zw.y;
    let rgb = srgb_transfer_eotf(vec3<f32>(1.0 - frag_coord_z));
    return vec4<f32>(clamp(rgb, vec3<f32>(0.0), vec3<f32>(1.0)), alpha);
}
