// Ported from three.js r186 (src/nodes/functions/PhysicalLightingModel.js, src/nodes/functions/BSDF/BRDF_GGX.js,
// D_GGX.js, V_GGX_SmithCorrelated.js, BRDF_Sheen.js, DFGLUT.js, src/materials/nodes/MeshStandardNodeMaterial.js,
// src/materials/nodes/MeshPhysicalNodeMaterial.js, src/nodes/functions/material/getRoughness.js,
// src/nodes/accessors/MaterialNode.js map channels), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

// MeshStandardMaterial / MeshPhysicalMaterial (clearcoat, sheen, specular, ior) with analytic lights
// and optional PMREM lighting. Params (plan m10b §6.2): lit[0].rgb emissive,
// lit[2].x roughness, lit[2].y metalness, lit[3] clearcoat / clearcoatRoughness / sheen /
// sheenRoughness, lit[4].rgb sheenColor, lit[5].x specularIntensity, lit[5].yzw specularColor,
// lit[6].x ior. Each parameter is multiplied by its map channel (Surface); the light map adds to the
// indirect irradiance and AO scales the indirect diffuse and sheen terms
// (PhysicalLightingModel.ambientOcclusion; indirect specular is 0 without an environment).

fn d_ggx(alpha: f32, dot_nh: f32) -> f32 {
    let a2 = alpha * alpha;
    let denom = dot_nh * dot_nh * (a2 - 1.0) + 1.0;
    return RECIPROCAL_PI * a2 / (denom * denom);
}

fn v_ggx_smith_correlated(alpha: f32, dot_nl: f32, dot_nv: f32) -> f32 {
    let a2 = alpha * alpha;
    let gv = dot_nl * sqrt(a2 + (1.0 - a2) * dot_nv * dot_nv);
    let gl = dot_nv * sqrt(a2 + (1.0 - a2) * dot_nl * dot_nl);
    return 0.5 / max(gv + gl, EPSILON);
}

fn brdf_ggx(l: vec3<f32>, v: vec3<f32>, n: vec3<f32>, f0: vec3<f32>, f90: f32, roughness: f32) -> vec3<f32> {
    let alpha = roughness * roughness;
    let h = normalize(l + v);
    let dot_nl = clamp(dot(n, l), 0.0, 1.0);
    let dot_nv = clamp(dot(n, v), 0.0, 1.0);
    let dot_nh = clamp(dot(n, h), 0.0, 1.0);
    let dot_vh = clamp(dot(v, h), 0.0, 1.0);
    return f_schlick(f0, f90, dot_vh) * v_ggx_smith_correlated(alpha, dot_nl, dot_nv) * d_ggx(alpha, dot_nh);
}

fn d_charlie(roughness: f32, dot_nh: f32) -> f32 {
    let alpha = roughness * roughness;
    let inv_alpha = 1.0 / alpha;
    let cos2h = dot_nh * dot_nh;
    let sin2h = max(1.0 - cos2h, 0.0078125);
    return (2.0 + inv_alpha) * pow(sin2h, inv_alpha * 0.5) / (2.0 * PI);
}

fn v_neubelt(dot_nv: f32, dot_nl: f32) -> f32 {
    return clamp(1.0 / (4.0 * (dot_nl + dot_nv - dot_nl * dot_nv)), 0.0, 1.0);
}

// Curve fit of the Charlie sheen albedo (Estevez and Kulla 2017).
fn ibl_sheen_brdf(n: vec3<f32>, v: vec3<f32>, roughness: f32) -> f32 {
    let dot_nv = clamp(dot(n, v), 0.0, 1.0);
    let r2 = roughness * roughness;
    let r_inv = 1.0 / (roughness + 0.1);
    let a = -1.9362 + roughness * 1.0678 + r2 * 0.4573 - r_inv * 0.8469;
    let b = -0.6014 + roughness * 0.5538 - r2 * 0.4670 - r_inv * 0.1255;
    return clamp(exp(a * dot_nv + b), 0.0, 1.0);
}

fn max3(v: vec3<f32>) -> f32 {
    return max(v.r, max(v.g, v.b));
}

fn physical_shade(s: Surface, physical: bool) -> vec3<f32> {
    let metalness = draw.lit[2].y * s.metalness;
    let roughness = get_roughness(draw.lit[2].x * s.roughness, s);
    let diffuse_contribution = s.diffuse.rgb * (1.0 - metalness);
    var specular_color = vec3<f32>(0.04);
    var specular_f90 = 1.0;
    var clearcoat = 0.0;
    var clearcoat_roughness = 0.0;
    var sheen = vec3<f32>(0.0);
    var sheen_roughness = 1.0;
    if physical {
        let ior = draw.lit[6].x;
        let specular_intensity = draw.lit[5].x * s.specular_intensity;
        let r = (ior - 1.0) / (ior + 1.0);
        specular_color = min(r * r * draw.lit[5].yzw * s.specular_color, vec3<f32>(1.0)) * specular_intensity;
        specular_f90 = mix(specular_intensity, 1.0, metalness);
        clearcoat = draw.lit[3].x * s.clearcoat;
        clearcoat_roughness = get_roughness(draw.lit[3].y * s.clearcoat_roughness, s);
        sheen = draw.lit[4].rgb * draw.lit[3].z * s.sheen_color;
        sheen_roughness = clamp(draw.lit[3].w * s.sheen_roughness, 0.0001, 1.0); // r186 MaterialNode clamp
    }
    let specular_blended = mix(specular_color, s.diffuse.rgb, metalness);
    let use_clearcoat = clearcoat > 0.0;
    let use_sheen = max3(sheen) > 0.0;

    // start(): DFG LUT and multi-scattering compensation for direct lighting
    let dot_nv = clamp(dot(s.n, s.v), 0.0, 1.0);
    let dfg = textureSampleLevel(dfg_lut, dfg_sampler, vec2<f32>(roughness, dot_nv), 0.0).rg;
    let ess = dfg.x + dfg.y;
    let ms_comp = specular_blended * (1.0 / ess - 1.0) + vec3<f32>(1.0);
    let sheen_albedo_v = select(0.0, ibl_sheen_brdf(s.n, s.v, sheen_roughness), use_sheen);

    var direct_diffuse = vec3<f32>(0.0);
    var direct_specular = vec3<f32>(0.0);
    var clearcoat_direct = vec3<f32>(0.0);
    var sheen_direct = vec3<f32>(0.0);
    for (var i = frame.ends.x; i < frame.ends.w; i++) {
        let light = direct_light(i, s);
        let l = light.direction;
        let dot_nl = clamp(dot(s.n, l), 0.0, 1.0);
        var irradiance = dot_nl * light.color;
        if use_sheen {
            let h = normalize(l + s.v);
            let dot_nh = clamp(dot(s.n, h), 0.0, 1.0);
            let brdf_sheen = sheen * d_charlie(sheen_roughness, dot_nh) * v_neubelt(dot_nv, dot_nl);
            sheen_direct += irradiance * brdf_sheen;
            let albedo_l = ibl_sheen_brdf(s.n, l, sheen_roughness);
            irradiance *= 1.0 - max3(sheen) * max(sheen_albedo_v, albedo_l);
        }
        if use_clearcoat {
            let cc_irradiance = clamp(dot(s.clearcoat_n, l), 0.0, 1.0) * light.color;
            clearcoat_direct += cc_irradiance * brdf_ggx(l, s.v, s.clearcoat_n, vec3<f32>(0.04), 1.0, clearcoat_roughness);
        }
        let h = normalize(l + s.v);
        let dot_vh = clamp(dot(s.v, h), 0.0, 1.0);
        let f = f_schlick(specular_color, specular_f90, dot_vh);
        direct_diffuse += irradiance * diffuse_contribution * RECIPROCAL_PI * (vec3<f32>(1.0) - f);
        direct_specular += irradiance * brdf_ggx(l, s.v, s.n, specular_blended, 1.0, roughness) * ms_comp;
    }

    // indirectDiffuse(): ambient + hemisphere irradiance (+ light map) with computeMultiscattering
    let irradiance = indirect_irradiance(s.n) + s.light_map;
    let fss_ess = specular_color * dfg.x + vec3<f32>(specular_f90 * dfg.y);
    let ems = 1.0 - ess;
    let f_avg = specular_color + (vec3<f32>(1.0) - specular_color) * 0.047619;
    let f_ms = fss_ess * f_avg / (vec3<f32>(1.0) - ems * f_avg);
    var indirect_diffuse = irradiance * diffuse_contribution * RECIPROCAL_PI
        * (vec3<f32>(1.0) - (fss_ess + f_ms * ems));
    var sheen_indirect = vec3<f32>(0.0);
    if use_sheen {
        sheen_indirect = irradiance * sheen * sheen_albedo_v * RECIPROCAL_PI;
        indirect_diffuse *= 1.0 - max3(sheen) * sheen_albedo_v;
    }
    // EnvironmentNode supplies irradiance times PI. The Lambert factor cancels it here.
    var indirect_specular=vec3f(0);
    if draw.lit[6].z!=0.0 {
        let radiance=light_sample(reflection_direction(s.n,s.v,roughness),roughness);
        let cosine=light_sample(s.n,1.0);
        let metal_single=s.diffuse.rgb*dfg.x+vec3f(specular_f90*dfg.y);
        let metal_avg=s.diffuse.rgb+(vec3f(1.0)-s.diffuse.rgb)*0.047619;
        let metal_multi=metal_single*metal_avg/(vec3f(1.0)-ems*metal_avg);
        let single=mix(fss_ess,metal_single,metalness);
        let multi=mix(f_ms,metal_multi,metalness)*ems;
        let energy=1.0-max3(sheen)*sheen_albedo_v;
        indirect_diffuse+=diffuse_contribution*(vec3f(1)-fss_ess-f_ms*ems)*cosine*energy;
        indirect_specular=(radiance*single+cosine*multi)*energy;
        indirect_specular*=clamp(s.ao-1.0+pow(dot_nv+s.ao,exp2(-1.0-16.0*roughness)),0.0,1.0);
        sheen_indirect+=cosine*sheen*sheen_albedo_v;
        if use_clearcoat {
            let cc_nv=clamp(dot(s.clearcoat_n,s.v),0.0,1.0);
            let cc_dfg=textureSampleLevel(dfg_lut,dfg_sampler,vec2f(clearcoat_roughness,cc_nv),0.0).rg;
            let cc_dir=reflection_direction(s.clearcoat_n,s.v,clearcoat_roughness);
            clearcoat_direct+=light_sample(cc_dir,clearcoat_roughness)*(0.04*cc_dfg.x+cc_dfg.y)*s.ao;
        }
    }
    // ambientOcclusion(): indirect diffuse and indirect sheen × AO
    indirect_diffuse *= s.ao;
    sheen_indirect *= s.ao;

    // finish(): clearcoat layering, then sheen (indirectSpecular is 0 without an environment)
    var outgoing = direct_diffuse + indirect_diffuse + direct_specular + indirect_specular;
    if use_clearcoat {
        let fcc = f_schlick(vec3<f32>(0.04), 1.0, clamp(dot(s.clearcoat_n, s.v), 0.0, 1.0));
        outgoing = outgoing * (vec3<f32>(1.0) - clearcoat * fcc) + clearcoat_direct * clearcoat;
    }
    return outgoing + sheen_direct + sheen_indirect;
}

@fragment
fn fs_standard(in: LitOut, @builtin(front_facing) front_facing: bool) -> @location(0) vec4<f32> {
    let s = lit_surface(in, front_facing);
    return lit_output(physical_shade(s, false) + draw.lit[0].rgb * s.emissive, s);
}

@fragment
fn fs_physical(in: LitOut, @builtin(front_facing) front_facing: bool) -> @location(0) vec4<f32> {
    let s = lit_surface(in, front_facing);
    return lit_output(physical_shade(s, true) + draw.lit[0].rgb * s.emissive, s);
}
