// Ported from three.js r186 (src/nodes/display/RenderOutputNode.js, src/nodes/display/ColorSpaceFunctions.js,
// src/nodes/display/ToneMappingFunctions.js, src/nodes/display/PremultiplyAlphaFunctions.js),
// MIT License, Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

// Output pass: resolved HDR scene → encoded, premultiplied Rgba8Unorm viewport.

struct Output {
    // xy: uv scale (used / allocated), zw: output size in pixels
    scale_size: vec4<f32>,
    // x: exact texel copy (1) or bilinear (0), y: tone mapping (r186 constant: 0 none, 1 linear,
    // 2 Reinhard, 3 Cineon, 4 ACES Filmic, 6 AgX, 7 Neutral; Custom arrives as 0),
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

fn reinhard(c: vec3<f32>) -> vec3<f32> {
    return clamp(c / (c + vec3<f32>(1.0)), vec3<f32>(0.0), vec3<f32>(1.0));
}

// Filmic operator by Jim Hejl and Richard Burgess-Dawson.
fn cineon(color: vec3<f32>) -> vec3<f32> {
    let c = max(color - vec3<f32>(0.004), vec3<f32>(0.0));
    let a = c * (c * 6.2 + vec3<f32>(0.5));
    let b = c * (c * 6.2 + vec3<f32>(1.7)) + vec3<f32>(0.06);
    return pow(a / b, vec3<f32>(2.2));
}

fn rrt_and_odt_fit(c: vec3<f32>) -> vec3<f32> {
    let a = c * (c + vec3<f32>(0.0245786)) - vec3<f32>(0.000090537);
    let b = c * ((c + vec3<f32>(0.4329510)) * 0.983729) + vec3<f32>(0.238081);
    return a / b;
}

// TSL `mat3(9 scalars)` is row-major; WGSL reads the same scalars as columns, so `v * W` equals
// TSL's `M * v` (plan m10b A8).
fn aces_filmic(color: vec3<f32>) -> vec3<f32> {
    let input_mat = mat3x3<f32>(
        0.59719, 0.35458, 0.04823,
        0.07600, 0.90834, 0.01566,
        0.02840, 0.13383, 0.83777,
    );
    let output_mat = mat3x3<f32>(
        1.60475, -0.53108, -0.07367,
        -0.10208, 1.10813, -0.00605,
        -0.00327, -0.07276, 1.07602,
    );
    var c = (color / 0.6) * input_mat;
    c = rrt_and_odt_fit(c);
    c = c * output_mat;
    return clamp(c, vec3<f32>(0.0), vec3<f32>(1.0));
}

fn agx_contrast(x: vec3<f32>) -> vec3<f32> {
    let x2 = x * x;
    let x4 = x2 * x2;
    return 15.5 * x4 * x2 - 40.14 * x4 * x + 31.96 * x4 - 6.868 * x2 * x + 0.4298 * x2 + 0.1191 * x
        - vec3<f32>(0.00232);
}

// TSL `mat3(vec3 …)` takes columns, as WGSL does.
fn agx(color: vec3<f32>) -> vec3<f32> {
    let srgb_to_rec2020 = mat3x3<f32>(
        vec3<f32>(0.6274, 0.0691, 0.0164), vec3<f32>(0.3293, 0.9195, 0.0880),
        vec3<f32>(0.0433, 0.0113, 0.8956));
    let rec2020_to_srgb = mat3x3<f32>(
        vec3<f32>(1.6605, -0.1246, -0.0182), vec3<f32>(-0.5876, 1.1329, -0.1006),
        vec3<f32>(-0.0728, -0.0083, 1.1187));
    let inset = mat3x3<f32>(
        vec3<f32>(0.856627153315983, 0.137318972929847, 0.11189821299995),
        vec3<f32>(0.0951212405381588, 0.761241990602591, 0.0767994186031903),
        vec3<f32>(0.0482516061458583, 0.101439036467562, 0.811302368396859));
    let outset = mat3x3<f32>(
        vec3<f32>(1.1271005818144368, -0.1413297634984383, -0.14132976349843826),
        vec3<f32>(-0.11060664309660323, 1.157823702216272, -0.11060664309660294),
        vec3<f32>(-0.016493938717834573, -0.016493938717834257, 1.2519364065950405));
    let min_ev = -12.47393;
    let max_ev = 4.026069;
    var c = inset * (srgb_to_rec2020 * color);
    c = log2(max(c, vec3<f32>(1e-10)));
    c = clamp((c - vec3<f32>(min_ev)) / (max_ev - min_ev), vec3<f32>(0.0), vec3<f32>(1.0));
    c = outset * agx_contrast(c);
    c = pow(max(vec3<f32>(0.0), c), vec3<f32>(2.2));
    return clamp(rec2020_to_srgb * c, vec3<f32>(0.0), vec3<f32>(1.0));
}

fn neutral(color: vec3<f32>) -> vec3<f32> {
    let start_compression = 0.8 - 0.04;
    let desaturation = 0.15;
    let x = min(color.r, min(color.g, color.b));
    let offset = select(0.04, x - 6.25 * x * x, x < 0.08);
    var c = color - vec3<f32>(offset);
    let peak = max(c.r, max(c.g, c.b));
    if peak < start_compression {
        return c;
    }
    let d = 1.0 - start_compression;
    let new_peak = 1.0 - d * d / (peak + d - start_compression);
    c = c * (new_peak / peak);
    let g = 1.0 - 1.0 / (desaturation * (peak - new_peak) + 1.0);
    return mix(c, vec3<f32>(new_peak), g);
}

fn tone_map(color: vec3<f32>, mode: u32, exposure: f32) -> vec3<f32> {
    let c = color * exposure;
    switch mode {
        case 1u: { return clamp(c, vec3<f32>(0.0), vec3<f32>(1.0)); }
        case 2u: { return reinhard(c); }
        case 3u: { return cineon(c); }
        case 4u: { return aces_filmic(c); }
        case 6u: { return agx(c); }
        case 7u: { return neutral(c); }
        default: { return color; }
    }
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
    // tone mapping (r186 ToneMappingFunctions, `color × exposure` first)
    color = vec4<f32>(tone_map(color.rgb, output.mode.y, output.params.x), color.a);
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
