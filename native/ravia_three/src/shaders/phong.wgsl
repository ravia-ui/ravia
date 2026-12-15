// Ported from three.js r186 (src/nodes/functions/PhongLightingModel.js, src/nodes/functions/ToonLightingModel.js,
// src/nodes/functions/BasicLightingModel.js, src/materials/nodes/MeshLambertNodeMaterial.js,
// src/materials/nodes/MeshPhongNodeMaterial.js, src/materials/nodes/MeshToonNodeMaterial.js,
// src/materials/nodes/MeshMatcapNodeMaterial.js, src/nodes/utils/MatcapUV.js, src/nodes/lighting/AONode.js,
// src/nodes/lighting/IrradianceNode.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

// Lambert (PhongLightingModel without specular), Phong (specularMap scales the direct specular),
// Toon (gradientMap) and Matcap (matcap texture). The light map adds to the indirect irradiance and
// AO scales the indirect diffuse term. Params: lit[0].rgb emissive (× emissiveMap); Phong lit[1].rgb
// specular, lit[1].w shininess.

// indirectDiffuse = (irradiance + lightMap) · BRDF_Lambert · ambientOcclusion.
fn indirect_lambert(s: Surface, brdf: vec3<f32>) -> vec3<f32> {
    return (indirect_irradiance(s.n) + s.light_map) * brdf * s.ao;
}

@fragment
fn fs_lambert(in: LitOut, @builtin(front_facing) front_facing: bool) -> @location(0) vec4<f32> {
    let s = lit_surface(in, front_facing);
    let brdf = s.diffuse.rgb * RECIPROCAL_PI;
    var direct = vec3<f32>(0.0);
    for (var i = frame.ends.x; i < frame.ends.w; i++) {
        let light = direct_light(i, s);
        direct += clamp(dot(s.n, light.direction), 0.0, 1.0) * light.color * brdf;
    }
    return lit_output(legacy_reflection(direct + indirect_lambert(s, brdf),s.n,s.v,s.specular_strength) + draw.lit[0].rgb * s.emissive, s);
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
        let light = direct_light(i, s);
        let irradiance = clamp(dot(s.n, light.direction), 0.0, 1.0) * light.color;
        diffuse += irradiance * brdf;
        // BRDF_BlinnPhong = F_Schlick(specular, 1, dotVH) · 0.25 · D_BlinnPhong; specular strength 1
        let h = normalize(light.direction + s.v);
        let dot_nh = clamp(dot(s.n, h), 0.0, 1.0);
        let dot_vh = clamp(dot(s.v, h), 0.0, 1.0);
        let d = (shininess * 0.5 + 1.0) * RECIPROCAL_PI * pow(dot_nh, shininess);
        spec += irradiance * f_schlick(specular, 1.0, dot_vh) * 0.25 * d * s.specular_strength;
    }
    return lit_output(legacy_reflection(diffuse + spec + indirect_lambert(s, brdf),s.n,s.v,s.specular_strength) + draw.lit[0].rgb * s.emissive, s);
}

@fragment
fn fs_toon(in: LitOut, @builtin(front_facing) front_facing: bool) -> @location(0) vec4<f32> {
    let s = lit_surface(in, front_facing);
    let brdf = s.diffuse.rgb * RECIPROCAL_PI;
    var direct = vec3<f32>(0.0);
    for (var i = frame.ends.x; i < frame.ends.w; i++) {
        let light = direct_light(i, s);
        // getGradientIrradiance (dot(N, L) unclamped): gradientMap.r at (coord, 0), else the
        // smooth two-tone default
        let coord = dot(s.n, light.direction) * 0.5 + 0.5;
        let fw = fwidth(coord) * 0.5;
        var gradient = mix(0.7, 1.0, smoothstep(0.7 - fw, 0.7 + fw, coord));
        let texel = map_gradient_at(vec2<f32>(coord, 0.0)).r;
        if HAS_MAP_GRADIENT {
            gradient = texel;
        }
        direct += gradient * light.color * brdf;
    }
    return lit_output(direct + indirect_lambert(s, brdf) + draw.lit[0].rgb * s.emissive, s);
}

@fragment
fn fs_matcap(in: LitOut, @builtin(front_facing) front_facing: bool) -> @location(0) vec4<f32> {
    let s = lit_surface(in, front_facing);
    let uv = matcap_uv(s.v, s.n);
    let texel = map_matcap_at(uv).rgb;
    let matcap = select(vec3<f32>(mix(0.2, 0.8, uv.y)), texel, HAS_MAP_MATCAP);
    return lit_output(s.diffuse.rgb * matcap, s);
}
