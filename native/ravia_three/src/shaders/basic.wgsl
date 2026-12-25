// Ported from three.js r186 (src/materials/nodes/MeshBasicNodeMaterial.js,
// src/materials/nodes/NodeMaterial.js setupDiffuseColor/setupOutput, src/nodes/accessors/VertexColorNode.js,
// src/nodes/accessors/MaterialNode.js map/alphaMap/aoMap/lightMap, src/nodes/lighting/BasicLightMapNode.js,
// src/nodes/functions/BasicLightingModel.js), MIT License, Copyright © 2010-2026 three.js authors.
// See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

// MeshBasicMaterial: colour × map × vertex colour, alpha = opacity × alphaMap, unlit; the baked
// indirect term is the light map × 1/π (else 1), times AO (BasicLightingModel), then fog.
// `vs_main` is generated per vertex layout (map_shader.rs).

struct BasicOut {
    @builtin(position) clip: vec4<f32>,
    @location(0) vertex_color: vec4<f32>,
    @location(1) position_view: vec3<f32>,
    @location(2) uv: vec2<f32>,
    @location(3) uv1: vec2<f32>,
    @location(4) normal: vec3f,
}

fn basic_vertex(position: vec3<f32>, normal: vec3<f32>, color: vec4<f32>, uv: vec2<f32>, uv1: vec2<f32>) -> BasicOut {
    var out: BasicOut;
    let p = draw.model_view * vec4<f32>(position, 1.0);
    out.clip = camera.projection * p;
    out.position_view = p.xyz;
    out.normal=normalize(draw.normal_matrix*normal);
    out.vertex_color = color;
    out.uv = uv;
    out.uv1 = uv1;
    return out;
}

@fragment
fn fs_basic(in: BasicOut, @builtin(front_facing) front:bool) -> @location(0) vec4<f32> {
    // Every map is sampled first (uniform control flow, before the alpha test).
    let strength=map_specular(in.uv,in.uv1).r;
    var map_texel = map_map(in.uv, in.uv1);
    let alpha_texel = map_alpha(in.uv, in.uv1);
    let ao_texel = map_ao(in.uv, in.uv1);
    let light_texel = map_light(in.uv, in.uv1);
    // 3D text (params.z -1: red is the distance to the outline, 0.5 on it; -2: a colour glyph). The colour of a
    // distance glyph is the tint alone. A page without GPU memory draws nothing instead of the white default.
    // Above 0.5 the ramp would reach empty texels, and small text would get a tinted box.
    let soft = clamp(0.7 * fwidth(map_texel.r), 1.0 / 512.0, 0.5);
    if draw.params.z < -0.5 {
        if draw.params.z > -1.5 {
            map_texel = vec4<f32>(1.0, 1.0, 1.0, smoothstep(0.5 - soft, 0.5 + soft, map_texel.r));
        }
        if (maps._r3 & 2u) != 0u {
            map_texel.a = 0.0;
        }
    }
    // diffuseColor = vec4(materialColor, 1) * map * vertexColor; diffuseColor.a *= opacity * alphaMap.x
    var diffuse = vec4<f32>(draw.color.rgb, 1.0) * map_texel * in.vertex_color;
    diffuse.a = diffuse.a * draw.color.a * alpha_texel.x;
    let alpha_test = draw.params.x;
    if alpha_test > 0.0 && diffuse.a <= alpha_test {
        discard;
    }
    if draw.params.z > 0.5 {
        diffuse.a = 1.0;
    }
    // aoNode = (ao.r − 1) · aoMapIntensity + 1 (an absent map samples 1 → 1).
    let ao = (ao_texel.r - 1.0) * maps.ao_map_intensity + 1.0;
    var indirect = vec3<f32>(1.0);
    if HAS_MAP_LIGHT {
        indirect = light_texel.rgb * maps.light_map_intensity * 0.3183098861837907;
    }
    let v=select(normalize(-in.position_view),vec3f(0,0,1),camera.projection[3][3]==1.0);
    let n=negate_on_back_side(normalize(in.normal),front);
    let outgoing = legacy_reflection(diffuse.rgb * indirect * select(1.0, ao, HAS_MAP_AO),n,v,strength);
    return apply_fog(max(vec4<f32>(outgoing, diffuse.a), vec4<f32>(0.0)), in.position_view);
}
