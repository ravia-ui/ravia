// Ported from three.js r186 (src/nodes/display/ColorSpaceFunctions.js,
// src/nodes/accessors/Normal.js, src/nodes/display/FrontFacingNode.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

// Shared declarations of the Ravia.Three mesh shaders (prepended to basic.wgsl / normal.wgsl).

struct Camera {
    view: mat4x4<f32>,
    projection: mat4x4<f32>,
}

// One 256-B dynamic-offset slot per draw (Rust `DrawUniform`).
struct Draw {
    model_view: mat4x4<f32>,
    normal_matrix: mat3x3<f32>,
    color: vec4<f32>,
    // x: alphaTest, y: side (0 front, 1 back, 2 double), z: 1 when opaque (alpha forced to 1)
    params: vec4<f32>,
}

@group(0) @binding(0) var<uniform> camera: Camera;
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
