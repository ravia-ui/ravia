// Ported from three.js r186 (src/nodes/accessors/Normal.js normalFlat/normalViewGeometry/normalWorld,
// src/nodes/accessors/Position.js positionViewDirection, src/nodes/lighting/LightUtils.js,
// src/nodes/lighting/PointLightNode.js, src/nodes/lighting/SpotLightNode.js,
// src/nodes/lighting/HemisphereLightNode.js, src/nodes/lighting/AmbientLightNode.js,
// src/nodes/functions/material/getGeometryRoughness.js, src/nodes/accessors/MaterialNode.js map channels,
// src/materials/nodes/NodeMaterial.js setupPosition displacement), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

// Shared lit-material stage (after common.wgsl and maps.wgsl in the lit module): light array,
// DFG LUT, the lit vertex stage (displacement) and the per-fragment surface (maps, normal and bump
// perturbation) / light accessors.

// Pipeline-overridable per key (plan m10b A6): derivative normals and whether the geometry
// has a `normal` attribute (r186 getGeometryRoughness returns 0 without one).
// r186 omits discard when alphaTest is disabled. A dormant discard changes
// MSAA helper invocations and the normal derivatives at grazing angles on Metal.
override ALPHA_TEST: bool = false;
override FLAT_SHADING: bool = false;
override HAS_NORMAL: bool = true;
// BumpMapNode is disabled for wireframe rendering (r186).
override WIREFRAME: bool = false;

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
    @location(3) uv: vec2<f32>,
    @location(4) uv1: vec2<f32>,
}

// r186 normalLocal: a geometry without a `normal` attribute uses vec3(0, 1, 0).
const MISSING_NORMAL: vec3<f32> = vec3<f32>(0.0, 1.0, 0.0);

// `vs_main` (generated per vertex layout by map_shader.rs) calls this. r186
// NodeMaterial.setupPosition: positionLocal += normalLocal.normalize() · (map.x · scale + bias).
fn lit_vertex(position_local: vec3<f32>, normal: vec3<f32>, color: vec4<f32>, uv: vec2<f32>, uv1: vec2<f32>) -> LitOut {
    var out: LitOut;
    var position = position_local;
    if HAS_MAP_DISPLACEMENT {
        let height = map_displacement(uv, uv1).x;
        position = position + normalize(normal) * (height * maps.displacement_scale + maps.displacement_bias);
    }
    let p = draw.model_view * vec4<f32>(position, 1.0);
    out.clip = camera.projection * p;
    out.position_view = p.xyz;
    // r186 transformNormalToView normalizes before interpolation, including under nonuniform scale.
    out.normal_view = normalize(draw.normal_matrix * normal);
    out.vertex_color = color;
    out.uv = uv;
    out.uv1 = uv1;
    return out;
}

struct Surface {
    pixel: vec2f,
    // diffuseColor (rgb × map × vertex colour, a = opacity × map.a × alphaMap.x)
    diffuse: vec4<f32>,
    // normalView: the material normal (normal / bump map applied), side-corrected
    n: vec3<f32>,
    // positionViewDirection
    v: vec3<f32>,
    position_view: vec3<f32>,
    // getGeometryRoughness
    geometry_roughness: f32,
    // Map factors (1 when the map is absent): emissiveMap.rgb, roughnessMap.g, metalnessMap.b,
    // specularMap.r, clearcoatMap.r, clearcoatRoughnessMap.r, sheenColorMap.rgb, sheenRoughnessMap.a,
    // specularIntensityMap.a, specularColorMap.rgb.
    emissive: vec3<f32>,
    roughness: f32,
    metalness: f32,
    specular_strength: f32,
    clearcoat: f32,
    clearcoat_roughness: f32,
    sheen_color: vec3<f32>,
    sheen_roughness: f32,
    specular_intensity: f32,
    specular_color: vec3<f32>,
    // clearcoatNormalView
    clearcoat_n: vec3<f32>,
    // aoNode ((ao.r − 1) · intensity + 1; 1 without an aoMap)
    ao: f32,
    // lightMap.rgb · lightMapIntensity (0 without a lightMap), added to the indirect irradiance
    light_map: vec3<f32>,
}

// Derivatives and every map sample first (uniform control flow); the alpha test runs last, in
// lit_output, so no sample follows a discard.
fn lit_surface(in: LitOut, front_facing: bool) -> Surface {
    var s: Surface;
    s.pixel = in.clip.xy;
    var d: Derivatives;
    d.q0 = dpdx(in.position_view);
    d.q1 = -dpdy(in.position_view);
    d.st0 = dpdx(in.uv);
    d.st1 = -dpdy(in.uv);
    let flat_normal = normalize(cross(d.q0, d.q1));
    let map_texel = map_map(in.uv, in.uv1);
    let alpha_texel = map_alpha(in.uv, in.uv1);
    let normal_texel = map_normal(in.uv, in.uv1);
    let clearcoat_normal_texel = map_clearcoat_normal(in.uv, in.uv1);
    // dHdxy_fwd: three height samples at M·uv, M·(uv + dFdx(uv)), M·(uv + dFdy(uv)), raw channel 0.
    let bump_ll = map_bump_at(in.uv).r;
    let bump_dx = map_bump_at(in.uv + d.st0).r;
    let bump_dy = map_bump_at(in.uv + d.st1).r;
    s.emissive = map_emissive(in.uv, in.uv1).rgb;
    s.roughness = map_roughness(in.uv, in.uv1).g;
    s.metalness = map_metalness(in.uv, in.uv1).b;
    s.specular_strength = map_specular(in.uv, in.uv1).r;
    s.clearcoat = map_clearcoat(in.uv, in.uv1).r;
    s.clearcoat_roughness = map_clearcoat_roughness(in.uv, in.uv1).r;
    s.sheen_color = map_sheen_color(in.uv, in.uv1).rgb;
    s.sheen_roughness = map_sheen_roughness(in.uv, in.uv1).a;
    s.specular_intensity = map_specular_intensity(in.uv, in.uv1).a;
    s.specular_color = map_specular_color(in.uv, in.uv1).rgb;
    s.ao = (map_ao(in.uv, in.uv1).r - 1.0) * maps.ao_map_intensity + 1.0;
    let light_texel = map_light(in.uv, in.uv1);
    s.light_map = select(vec3<f32>(0.0), light_texel.rgb * maps.light_map_intensity, HAS_MAP_LIGHT);
    if !HAS_MAP_AO {
        s.ao = 1.0;
    }

    var geometry = normalize(in.normal_view);
    var n: vec3<f32>;
    if FLAT_SHADING {
        geometry = flat_normal;
        n = flat_normal;
    } else {
        n = negate_on_back_side(geometry, front_facing);
    }
    let dxy = max(abs(dpdx(geometry)), abs(dpdy(geometry)));
    s.geometry_roughness = select(0.0, max(dxy.x, max(dxy.y, dxy.z)), HAS_NORMAL);
    s.n = n;
    if HAS_MAP_NORMAL {
        s.n = apply_normal_map(normal_texel, n, d, FLAT_SHADING, front_facing);
    } else if HAS_MAP_BUMP && !WIREFRAME {
        let dhdxy = vec2<f32>(bump_dx - bump_ll, bump_dy - bump_ll) * maps.bump_scale;
        s.n = perturb_normal_arb(n, d.q0, d.q1, dhdxy, front_facing);
    }
    // r186 materialClearcoatNormal: the clearcoat normal map, else normalView (the material normal).
    s.clearcoat_n = s.n;
    if HAS_MAP_CLEARCOAT_NORMAL {
        let mapn = unpack_normal_map(clearcoat_normal_texel, maps.clearcoat_normal_scale, false, FLAT_SHADING, front_facing);
        s.clearcoat_n = perturb_normal_2_arb(mapn, n, d, FLAT_SHADING, front_facing);
    }
    s.position_view = in.position_view;
    // r186 positionViewDirection: (0, 0, 1) for orthographic cameras (projection[3][3] == 1).
    if camera.projection[3][3] == 1.0 {
        s.v = vec3<f32>(0.0, 0.0, 1.0);
    } else {
        s.v = normalize(-in.position_view);
    }
    var diffuse = vec4<f32>(draw.color.rgb, 1.0) * map_texel * in.vertex_color;
    diffuse.a = diffuse.a * draw.color.a * alpha_texel.x;
    s.diffuse = diffuse;
    return s;
}

// r186 setupDiffuseColor alpha test (moved after every sample), then setupOutput:
// vec4(outgoingLight, a).max(0), fog, opaque alpha.
fn lit_output(outgoing: vec3<f32>, s: Surface) -> vec4<f32> {
    let alpha_test = draw.params.x;
    if ALPHA_TEST && s.diffuse.a <= alpha_test {
        discard;
    }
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
fn direct_light(i: u32, s: Surface) -> DirectLight {
    let p = s.position_view;
    let modulation = projection_factor(i, s);
    let light = lights[i];
    if i < frame.ends.y {
        return DirectLight(light.direction.xyz, light.color.rgb * modulation);
    }
    let lv = light.position.xyz - p;
    let d = length(lv);
    let l = normalize(lv);
    var color = light.color.rgb * distance_attenuation(d, light.position.w, light.direction.w);
    if i >= frame.ends.z {
        color = color * smoothstep(light.cone.x, light.cone.y, dot(l, light.direction.xyz));
    }
    return DirectLight(l, color * modulation);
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
