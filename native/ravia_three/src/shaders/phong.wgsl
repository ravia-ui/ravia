// Ported from three.js r186 (src/nodes/functions/PhongLightingModel.js, src/nodes/functions/ToonLightingModel.js,
// src/nodes/functions/BasicLightingModel.js, src/materials/nodes/MeshLambertNodeMaterial.js,
// src/materials/nodes/MeshPhongNodeMaterial.js, src/materials/nodes/MeshToonNodeMaterial.js,
// src/materials/nodes/MeshMatcapNodeMaterial.js, src/nodes/utils/MatcapUV.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

// Lambert (PhongLightingModel without specular), Phong, Toon (no gradientMap) and Matcap (no
// texture). Params: lit[0].rgb emissive; Phong lit[1].rgb specular, lit[1].w shininess.

@fragment
fn fs_lambert(in: LitOut, @builtin(front_facing) front_facing: bool) -> @location(0) vec4<f32> {
    let s = lit_surface(in, front_facing);
    let brdf = s.diffuse.rgb * RECIPROCAL_PI;
    var direct = vec3<f32>(0.0);
    for (var i = frame.ends.x; i < frame.ends.w; i++) {
        let light = direct_light(i, s.position_view);
        direct += clamp(dot(s.n, light.direction), 0.0, 1.0) * light.color * brdf;
    }
    let indirect = indirect_irradiance(s.n) * brdf;
    return lit_output(direct + indirect + draw.lit[0].rgb, s);
}

@fragment
fn fs_phong(in: LitOut, @builtin(front_facing) front_facing: bool) -> @location(0) vec4<f32> {
    let s = lit_surface(in, front_facing);
    let brdf = s.diffuse.rgb * RECIPROCAL_PI;
    let specular = draw.lit[1].rgb;
    let shininess = max(draw.lit[1].w, 1e-4);
    var diffuse = vec3<f32>(0.0);
    var spec = vec3<f32>(0.0);
    for (var i = frame.ends.x; i < frame.ends.w; i++) {
        let light = direct_light(i, s.position_view);
        let irradiance = clamp(dot(s.n, light.direction), 0.0, 1.0) * light.color;
        diffuse += irradiance * brdf;
        // BRDF_BlinnPhong = F_Schlick(specular, 1, dotVH) · 0.25 · D_BlinnPhong; specular strength 1
        let h = normalize(light.direction + s.v);
        let dot_nh = clamp(dot(s.n, h), 0.0, 1.0);
        let dot_vh = clamp(dot(s.v, h), 0.0, 1.0);
        let d = (shininess * 0.5 + 1.0) * RECIPROCAL_PI * pow(dot_nh, shininess);
        spec += irradiance * f_schlick(specular, 1.0, dot_vh) * 0.25 * d;
    }
    let indirect = indirect_irradiance(s.n) * brdf;
    return lit_output(diffuse + spec + indirect + draw.lit[0].rgb, s);
}

@fragment
fn fs_toon(in: LitOut, @builtin(front_facing) front_facing: bool) -> @location(0) vec4<f32> {
    let s = lit_surface(in, front_facing);
    let brdf = s.diffuse.rgb * RECIPROCAL_PI;
    var direct = vec3<f32>(0.0);
    for (var i = frame.ends.x; i < frame.ends.w; i++) {
        let light = direct_light(i, s.position_view);
        // getGradientIrradiance without a gradientMap (dot(N, L) unclamped)
        let coord = dot(s.n, light.direction) * 0.5 + 0.5;
        let fw = fwidth(coord) * 0.5;
        let gradient = mix(0.7, 1.0, smoothstep(0.7 - fw, 0.7 + fw, coord));
        direct += gradient * light.color * brdf;
    }
    let indirect = indirect_irradiance(s.n) * brdf;
    return lit_output(direct + indirect + draw.lit[0].rgb, s);
}

@fragment
fn fs_matcap(in: LitOut, @builtin(front_facing) front_facing: bool) -> @location(0) vec4<f32> {
    let s = lit_surface(in, front_facing);
    let x = normalize(vec3<f32>(s.v.z, 0.0, -s.v.x));
    let y = cross(s.v, x);
    let uv = vec2<f32>(dot(x, s.n), dot(y, s.n)) * 0.495 + vec2<f32>(0.5);
    return lit_output(s.diffuse.rgb * mix(0.2, 0.8, uv.y), s);
}
