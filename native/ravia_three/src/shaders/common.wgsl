// Ported from three.js r186 (src/nodes/display/ColorSpaceFunctions.js,
// src/nodes/accessors/Normal.js, src/nodes/display/FrontFacingNode.js, src/nodes/fog/Fog.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

// Shared declarations of the Ravia.Three mesh shaders (prepended to every mesh module).

struct Camera {
    view: mat4x4<f32>,
    projection: mat4x4<f32>,
}

// One 256-B dynamic-offset slot per draw (Rust `DrawUniform`).
struct Draw {
    model_view: mat4x4<f32>,
    normal_matrix: mat3x3<f32>,
    color: vec4<f32>,
    // x: alphaTest, y: side (0 front, 1 back, 2 double), z: 1 when opaque (alpha forced to 1),
    // w: 1 when `material.fog`
    params: vec4<f32>,
    // Lit material parameters (plan m10b §6.2, floats 0–27)
    lit: array<vec4<f32>, 7>,
}

// Group 0 binding 1 (Rust `FrameUniform`).
struct Frame {
    fog_color: vec4<f32>,
    // x near, y far (linear), z density (exp2)
    fog_params: vec4<f32>,
    // rgb: summed ambient irradiance
    ambient: vec4<f32>,
    // exclusive ends of the hemisphere, directional, point and spot light ranges
    ends: vec4<u32>,
    // x: fog kind (0 none, 1 linear, 2 exp2)
    mode: vec4<u32>,
}

@group(0) @binding(0) var<uniform> camera: Camera;
@group(0) @binding(1) var<uniform> frame: Frame;
@group(1) @binding(0) var<uniform> draw: Draw;

// r186 sRGBTransferEOTF (sRGB → linear), `lessThanEqual( 0.04045 )`.
fn srgb_transfer_eotf(color: vec3<f32>) -> vec3<f32> {
    let a = pow(color * 0.9478672986 + vec3<f32>(0.0521327014), vec3<f32>(2.4));
    let b = color * 0.0773993808;
    return select(a, b, color <= vec3<f32>(0.04045));
}

// r186 negateOnBackSide.
fn negate_on_back_side(n: vec3<f32>, front_facing: bool) -> vec3<f32> {
    let side = u32(draw.params.y);
    if side == 1u {
        return -n;
    }
    if side == 2u && !front_facing {
        return -n;
    }
    return n;
}

// r186 fog (Fog.js): viewZ = −positionView.z; rangeFogFactor = smoothstep(near, far, viewZ);
// densityFogFactor = 1 − exp(−density² · viewZ²); output = vec4(mix(rgb, fogColor, f), a).
fn apply_fog(color: vec4<f32>, position_view: vec3<f32>) -> vec4<f32> {
    if draw.params.w < 0.5 || frame.mode.x == 0u {
        return color;
    }
    let view_z = -position_view.z;
    var f: f32;
    if frame.mode.x == 1u {
        f = smoothstep(frame.fog_params.x, frame.fog_params.y, view_z);
    } else {
        let d = frame.fog_params.z;
        f = 1.0 - exp(-d * d * view_z * view_z);
    }
    return vec4<f32>(mix(color.rgb, frame.fog_color.rgb, f), color.a);
}

// Replaced only in modules whose layout includes bindings 7 and 8.
fn light_sample(d:vec3f,r:f32)->vec3f { return vec3f(0.0); }

fn legacy_reflection(base:vec3f,n:vec3f,v:vec3f,strength:f32)->vec3f {
    if draw.lit[6].z==0.0 {return base;}
    let d=select(reflect(-v,n),refract(-v,n,draw.lit[3].y),draw.lit[6].z==4.0);
    let sample_color=light_sample(d,0.0)*strength;
    if draw.lit[3].x==2.0 {return base+sample_color;}
    let keep=1.0-draw.lit[6].y*strength;
    return base*keep+select(base*sample_color,sample_color,draw.lit[3].x==1.0);
}

fn reflection_direction(n:vec3f,v:vec3f,r:f32)->vec3f {
    return normalize(mix(reflect(-v,n),n,r*r*r*r));
}
