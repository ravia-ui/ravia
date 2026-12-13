// Ported from three.js r186 (src/nodes/display/RenderOutputNode.js, src/nodes/display/ColorSpaceFunctions.js,
// src/nodes/display/ToneMappingFunctions.js linearToneMapping, src/nodes/display/PremultiplyAlphaFunctions.js),
// MIT License, Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

// Output pass: resolved HDR scene → encoded, premultiplied Rgba8Unorm viewport.

struct Output {
    // xy: uv scale (used / allocated), zw: output size in pixels
    scale_size: vec4<f32>,
    // x: exact texel copy (1) or bilinear (0), y: tone mapping (0 none, 1 linear),
    // z: sRGB output (1), w: opaque output (1)
    mode: vec4<u32>,
    // x: exposure
    params: vec4<f32>,
}

@group(0) @binding(0) var scene_color: texture_2d<f32>;
@group(0) @binding(1) var scene_sampler: sampler;
@group(0) @binding(2) var<uniform> output: Output;

@vertex
fn vs_fullscreen(@builtin(vertex_index) index: u32) -> @builtin(position) vec4<f32> {
    let uv = vec2<f32>(f32((index << 1u) & 2u), f32(index & 2u));
    return vec4<f32>(uv * 2.0 - 1.0, 0.0, 1.0);
}

// r186 sRGBTransferOETF (linear → sRGB), `lessThanEqual( 0.0031308 )`.
fn srgb_transfer_oetf(color: vec3<f32>) -> vec3<f32> {
    let a = pow(color, vec3<f32>(0.41666)) * 1.055 - vec3<f32>(0.055);
    let b = color * 12.92;
    return select(a, b, color <= vec3<f32>(0.0031308));
}

@fragment
fn fs_output(@builtin(position) frag: vec4<f32>) -> @location(0) vec4<f32> {
    var color: vec4<f32>;
    if output.mode.x == 1u {
        color = textureLoad(scene_color, vec2<i32>(frag.xy), 0);
    } else {
        let uv = frag.xy / output.scale_size.zw * output.scale_size.xy;
        color = textureSampleLevel(scene_color, scene_sampler, uv, 0.0);
    }
    // clamp alpha
    color.a = clamp(color.a, 0.0, 1.0);
    // unpremultiply
    if color.a == 0.0 {
        color = vec4<f32>(0.0);
    } else {
        color = vec4<f32>(color.rgb / color.a, color.a);
    }
    // tone mapping (linearToneMapping: color * exposure, clamped)
    if output.mode.y == 1u {
        color = vec4<f32>(clamp(color.rgb * output.params.x, vec3<f32>(0.0), vec3<f32>(1.0)), color.a);
    }
    // working (linear sRGB) → output colour space
    if output.mode.z == 1u {
        color = vec4<f32>(srgb_transfer_oetf(color.rgb), color.a);
    }
    // premultiply in output colour space
    color = vec4<f32>(color.rgb * color.a, color.a);
    if output.mode.w == 1u {
        color.a = 1.0;
    }
    return color;
}
