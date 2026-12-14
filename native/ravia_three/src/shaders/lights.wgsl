// Ported from three.js r186 (src/nodes/accessors/Normal.js normalFlat/normalViewGeometry/normalWorld,
// src/nodes/accessors/Position.js positionViewDirection, src/nodes/lighting/LightUtils.js,
// src/nodes/lighting/PointLightNode.js, src/nodes/lighting/SpotLightNode.js,
// src/nodes/lighting/HemisphereLightNode.js, src/nodes/lighting/AmbientLightNode.js,
// src/nodes/functions/material/getGeometryRoughness.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

// Shared lit-material stage (prepended, after common.wgsl, to the lit module): light array,
// DFG LUT, the lit vertex entry points and the per-fragment surface / light accessors.

// Pipeline-overridable per key (plan m10b A6): derivative normals and whether the geometry
// has a `normal` attribute (r186 getGeometryRoughness returns 0 without one).
override FLAT_SHADING: bool = false;
override HAS_NORMAL: bool = true;

const PI: f32 = 3.141592653589793;
const RECIPROCAL_PI: f32 = 0.3183098861837907;
const EPSILON: f32 = 1e-6;

// Rust `GpuLight` (80 B).
struct Light {
    color: vec4<f32>,
    // view-space position (point, spot), w = distance
    position: vec4<f32>,
    // view-space direction towards the light (directional, spot) or world-space normalised
    // light position (hemisphere), w = decay
    direction: vec4<f32>,
    // x = cos(angle), y = cos(angle · (1 − penumbra))
    cone: vec4<f32>,
    ground: vec4<f32>,
}

@group(0) @binding(2) var<uniform> lights: array<Light, 128>;
@group(0) @binding(3) var dfg_lut: texture_2d<f32>;
@group(0) @binding(4) var dfg_sampler: sampler;

struct LitOut {
    @builtin(position) clip: vec4<f32>,
    @location(0) normal_view: vec3<f32>,
    @location(1) position_view: vec3<f32>,
    @location(2) vertex_color: vec4<f32>,
}

fn lit_vertex(position: vec3<f32>, normal: vec3<f32>, color: vec4<f32>) -> LitOut {
    var out: LitOut;
    let p = draw.model_view * vec4<f32>(position, 1.0);
    out.clip = camera.projection * p;
    out.position_view = p.xyz;
    out.normal_view = draw.normal_matrix * normal;
    out.vertex_color = color;
    return out;
}

// r186 normalLocal: a geometry without a `normal` attribute uses vec3(0, 1, 0).
const MISSING_NORMAL: vec3<f32> = vec3<f32>(0.0, 1.0, 0.0);

@vertex
fn vs_lit(@location(0) position: vec3<f32>, @location(1) normal: vec3<f32>) -> LitOut {
    return lit_vertex(position, normal, vec4<f32>(1.0));
}

@vertex
fn vs_lit_missing(@location(0) position: vec3<f32>) -> LitOut {
    return lit_vertex(position, MISSING_NORMAL, vec4<f32>(1.0));
}

@vertex
fn vs_lit_color3(@location(0) position: vec3<f32>, @location(2) color: vec3<f32>) -> LitOut {
    return lit_vertex(position, MISSING_NORMAL, vec4<f32>(color, 1.0));
}

@vertex
fn vs_lit_color4(@location(0) position: vec3<f32>, @location(2) color: vec4<f32>) -> LitOut {
    return lit_vertex(position, MISSING_NORMAL, color);
}

@vertex
fn vs_lit_normal_color3(
    @location(0) position: vec3<f32>,
    @location(1) normal: vec3<f32>,
    @location(2) color: vec3<f32>,
) -> LitOut {
    return lit_vertex(position, normal, vec4<f32>(color, 1.0));
}

@vertex
fn vs_lit_normal_color4(
    @location(0) position: vec3<f32>,
    @location(1) normal: vec3<f32>,
    @location(2) color: vec4<f32>,
) -> LitOut {
    return lit_vertex(position, normal, color);
}

struct Surface {
    // diffuseColor (rgb × vertex colour, a = opacity)
    diffuse: vec4<f32>,
    // normalView (flat, or the interpolated normal negated on back faces)
    n: vec3<f32>,
    // positionViewDirection
    v: vec3<f32>,
    position_view: vec3<f32>,
    // getGeometryRoughness
    geometry_roughness: f32,
}

// Derivatives first (uniform control flow), then the alpha test.
fn lit_surface(in: LitOut, front_facing: bool) -> Surface {
    var s: Surface;
    let flat_normal = normalize(cross(dpdx(in.position_view), -dpdy(in.position_view)));
    var geometry = normalize(in.normal_view);
    if FLAT_SHADING {
        geometry = flat_normal;
        s.n = flat_normal;
    } else {
        s.n = negate_on_back_side(geometry, front_facing);
    }
    let dxy = max(abs(dpdx(geometry)), abs(dpdy(geometry)));
    s.geometry_roughness = select(0.0, max(dxy.x, max(dxy.y, dxy.z)), HAS_NORMAL);
    s.position_view = in.position_view;
    // r186 positionViewDirection: (0, 0, 1) for orthographic cameras (projection[3][3] == 1).
    if camera.projection[3][3] == 1.0 {
        s.v = vec3<f32>(0.0, 0.0, 1.0);
    } else {
        s.v = normalize(-in.position_view);
    }
    var diffuse = vec4<f32>(draw.color.rgb, 1.0) * in.vertex_color;
    diffuse.a = diffuse.a * draw.color.a;
    let alpha_test = draw.params.x;
    if alpha_test > 0.0 && diffuse.a <= alpha_test {
        discard;
    }
    s.diffuse = diffuse;
    return s;
}

// r186 setupOutput: vec4(outgoingLight, a).max(0), fog, opaque alpha.
fn lit_output(outgoing: vec3<f32>, s: Surface) -> vec4<f32> {
    var color = apply_fog(max(vec4<f32>(outgoing, s.diffuse.a), vec4<f32>(0.0)), s.position_view);
    if draw.params.z > 0.5 {
        color.a = 1.0;
    }
    return color;
}

// r186 getRoughness: min(max(r, 0.0525) + geometryRoughness, 1).
fn get_roughness(r: f32, s: Surface) -> f32 {
    return min(max(r, 0.0525) + s.geometry_roughness, 1.0);
}

// r186 getDistanceAttenuation.
fn distance_attenuation(d: f32, cutoff: f32, decay: f32) -> f32 {
    let falloff = 1.0 / max(pow(d, decay), 0.01);
    if cutoff > 0.0 {
        let x = clamp(1.0 - pow(d / cutoff, 4.0), 0.0, 1.0);
        return falloff * x * x;
    }
    return falloff;
}

struct DirectLight {
    direction: vec3<f32>,
    color: vec3<f32>,
}

// Directional, point or spot light `i` (frame.ends.x ≤ i < frame.ends.w) at `p` (view space).
fn direct_light(i: u32, p: vec3<f32>) -> DirectLight {
    let light = lights[i];
    if i < frame.ends.y {
        return DirectLight(light.direction.xyz, light.color.rgb);
    }
    let lv = light.position.xyz - p;
    let d = length(lv);
    let l = normalize(lv);
    var color = light.color.rgb * distance_attenuation(d, light.position.w, light.direction.w);
    if i >= frame.ends.z {
        color = color * smoothstep(light.cone.x, light.cone.y, dot(l, light.direction.xyz));
    }
    return DirectLight(l, color);
}

// Ambient sum plus hemisphere lights: mix(ground, sky, 0.5·dot(normalWorld, lightDir) + 0.5).
fn indirect_irradiance(n: vec3<f32>) -> vec3<f32> {
    var irradiance = frame.ambient.rgb;
    let normal_world = normalize((vec4<f32>(n, 0.0) * camera.view).xyz);
    for (var i = 0u; i < frame.ends.x; i++) {
        let light = lights[i];
        let w = 0.5 * dot(normal_world, light.direction.xyz) + 0.5;
        irradiance += mix(light.ground.rgb, light.color.rgb, w);
    }
    return irradiance;
}

// r186 F_Schlick (exp2 form).
fn f_schlick(f0: vec3<f32>, f90: f32, dot_vh: f32) -> vec3<f32> {
    let fresnel = exp2((-5.55473 * dot_vh - 6.98316) * dot_vh);
    return f0 * (1.0 - fresnel) + vec3<f32>(f90 * fresnel);
}
