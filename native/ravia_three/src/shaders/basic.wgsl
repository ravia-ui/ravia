// Ported from three.js r186 (src/materials/nodes/MeshBasicNodeMaterial.js,
// src/materials/nodes/NodeMaterial.js setupDiffuseColor/setupOutput, src/nodes/accessors/VertexColorNode.js),
// MIT License, Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

// MeshBasicMaterial: colour × vertex colour (when enabled), alpha = opacity, unlit.

struct BasicOut {
    @builtin(position) clip: vec4<f32>,
    @location(0) vertex_color: vec4<f32>,
}

@vertex
fn vs_basic(@location(0) position: vec3<f32>) -> BasicOut {
    var out: BasicOut;
    out.clip = camera.projection * (draw.model_view * vec4<f32>(position, 1.0));
    out.vertex_color = vec4<f32>(1.0);
    return out;
}

@vertex
fn vs_basic_color3(@location(0) position: vec3<f32>, @location(2) color: vec3<f32>) -> BasicOut {
    var out: BasicOut;
    out.clip = camera.projection * (draw.model_view * vec4<f32>(position, 1.0));
    out.vertex_color = vec4<f32>(color, 1.0);
    return out;
}

@vertex
fn vs_basic_color4(@location(0) position: vec3<f32>, @location(2) color: vec4<f32>) -> BasicOut {
    var out: BasicOut;
    out.clip = camera.projection * (draw.model_view * vec4<f32>(position, 1.0));
    out.vertex_color = color;
    return out;
}

@fragment
fn fs_basic(in: BasicOut) -> @location(0) vec4<f32> {
    // diffuseColor = vec4(materialColor, 1) * vertexColor; diffuseColor.a *= opacity
    var diffuse = vec4<f32>(draw.color.rgb, 1.0) * in.vertex_color;
    diffuse.a = diffuse.a * draw.color.a;
    let alpha_test = draw.params.x;
    if alpha_test > 0.0 && diffuse.a <= alpha_test {
        discard;
    }
    if draw.params.z > 0.5 {
        diffuse.a = 1.0;
    }
    return max(diffuse, vec4<f32>(0.0));
}
