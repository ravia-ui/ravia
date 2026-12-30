// Ravia UI M13 Scoped 2.5D SDF <LightScene> shader (clean-room Apache-2.0):
// Alpha-preserving dual-layer single-pass lighting sharing `@group(0)` bindings `0, 1, 8`:
// - Floor pass (`fs_light_floor`): color=(DstAlpha, OneMinusSrcAlpha), alpha=(Zero, One)
//   emitting `vec4(light_rgb, shadow_a)` -> exact soft SDF shadow darkening + additive light while
//   preserving `dst.a` verbatim on transparent, translucent, and `Rgba16Float` targets.
// - Specular pass (`fs_light_specular`): color=(DstAlpha, One), alpha=(Zero, One)
//   emitting `vec4(spec_rgb, 0.0)` over occluder rims without darkening child text.

struct ViewportUniform {
    viewport_px: vec2<f32>,
    atlas_size_px: vec2<f32>,
    edr_flags: vec4<f32>,
};

struct ThemePaletteUniform {
    colors: array<vec4<f32>, 64>,
};

struct GpuRoundedClip {
    center_half: vec4<f32>,
    radii_px: vec4<f32>,
    inv_affine: vec4<f32>,
    clip_meta: vec4<u32>,
};

struct CanvasClipUniform {
    clips: array<GpuRoundedClip, 63>,
};

struct GpuLightSource {
    // [x_px, y_px, z_px, radius_px]
    pos_xyz_radius: vec4<f32>,
    // [dir_x, dir_y, cone_cos_outer, falloff]
    dir_xy_cone_falloff: vec4<f32>,
    // [pal_tag, literal_rgba8, kind, flags]
    color_meta: vec4<u32>,
    // [intensity, 0, 0, 0]
    intensity_pad: vec4<f32>,
};

struct GpuLightOccluder {
    // [center_x_px, center_y_px, half_w_px, half_h_px]
    center_half_px: vec4<f32>,
    // [corner_radius_px, elevation_px, opacity, 0]
    radius_elev_opacity: vec4<f32>,
};

struct LightSceneUniform {
    scene_rect_px: vec4<f32>,
    radii_px: vec4<f32>,
    clip_rect_px: vec4<f32>,
    inv_affine: vec4<f32>,
    // [ambient_pal_tag, ambient_literal, light_count, occluder_count]
    ambient_meta: vec4<u32>,
    // [ambient_intensity, shadow_softness, max_steps, flags]
    params: vec4<f32>,
    // [elevation_scale, opacity, rclip_slot, aa_scale]
    extra: vec4<f32>,
    // Draw quad bounds [min_x, min_y, max_x, max_y] in physical px
    quad_bounds_px: vec4<f32>,
    lights: array<GpuLightSource, 8>,
    occluders: array<GpuLightOccluder, 128>,
};

@group(0) @binding(0)
var<uniform> viewport: ViewportUniform;

@group(0) @binding(1)
var<uniform> theme: ThemePaletteUniform;

@group(0) @binding(8)
var<uniform> canvas_clips: CanvasClipUniform;

@group(1) @binding(0)
var<uniform> scene: LightSceneUniform;

struct VsOut {
    @builtin(position) clip_position: vec4<f32>,
    @location(0) pos_px: vec2<f32>,
};

@vertex
fn vs_main(@builtin(vertex_index) vid: u32) -> VsOut {
    var corner = vec2<f32>(0.0, 0.0);
    switch vid {
        case 0u: { corner = vec2<f32>(0.0, 0.0); }
        case 1u: { corner = vec2<f32>(1.0, 0.0); }
        case 2u: { corner = vec2<f32>(0.0, 1.0); }
        case 3u: { corner = vec2<f32>(0.0, 1.0); }
        case 4u: { corner = vec2<f32>(1.0, 0.0); }
        default: { corner = vec2<f32>(1.0, 1.0); }
    }
    let pos_px = mix(scene.quad_bounds_px.xy, scene.quad_bounds_px.zw, corner);
    let safe_vp = max(viewport.viewport_px, vec2<f32>(1.0, 1.0));
    var out: VsOut;
    out.clip_position = vec4<f32>(
        (pos_px.x / safe_vp.x) * 2.0 - 1.0,
        1.0 - (pos_px.y / safe_vp.y) * 2.0,
        0.0,
        1.0,
    );
    out.pos_px = pos_px;
    return out;
}

fn unpack_rgba8(packed: u32) -> vec4<f32> {
    return vec4<f32>(
        f32((packed >> 24u) & 0xFFu) / 255.0,
        f32((packed >> 16u) & 0xFFu) / 255.0,
        f32((packed >> 8u) & 0xFFu) / 255.0,
        f32(packed & 0xFFu) / 255.0,
    );
}

fn resolve_color(palette_idx: u32, literal_rgba8: u32) -> vec4<f32> {
    if palette_idx < 64u {
        var c = theme.colors[palette_idx];
        if (literal_rgba8 & 0x100u) != 0u {
            c.a = c.a * (f32(literal_rgba8 & 0xFFu) / 255.0);
        }
        return c;
    }
    return unpack_rgba8(literal_rgba8);
}

fn sd_rounded_box_4(p: vec2<f32>, half_size: vec2<f32>, radii: vec4<f32>) -> f32 {
    let r_top = select(radii.y, radii.x, p.x < 0.0);
    let r_bot = select(radii.z, radii.w, p.x < 0.0);
    let raw_r = select(r_bot, r_top, p.y < 0.0);
    let r = clamp(raw_r, 0.0, min(half_size.x, half_size.y));
    let q = abs(p) - half_size + vec2<f32>(r);
    return min(max(q.x, q.y), 0.0) + length(max(q, vec2<f32>(0.0))) - r;
}

fn sd_rounded_box_1(p: vec2<f32>, half_size: vec2<f32>, raw_r: f32) -> f32 {
    let r = clamp(raw_r, 0.0, min(half_size.x, half_size.y));
    let q = abs(p) - half_size + vec2<f32>(r);
    return min(max(q.x, q.y), 0.0) + length(max(q, vec2<f32>(0.0))) - r;
}

fn eval_rounded_clip(rclip_slot: u32, pos_px: vec2<f32>) -> f32 {
    var slot = rclip_slot;
    var cov = 1.0;
    for (var step = 0u; step < 4u; step = step + 1u) {
        if slot == 0u {
            break;
        }
        let clip = canvas_clips.clips[min(slot - 1u, 62u)];
        let d = pos_px - clip.center_half.xy;
        let inv = clip.inv_affine;
        let local = vec2<f32>(inv.x * d.x + inv.y * d.y, inv.z * d.x + inv.w * d.y);
        let half_sz = max(clip.center_half.zw, vec2<f32>(0.5));
        let dist = sd_rounded_box_4(local, half_sz, clip.radii_px);
        let grad_len = max(min(length(vec2<f32>(inv.x, inv.y)), length(vec2<f32>(inv.z, inv.w))), 1e-3);
        cov = cov * clamp(0.5 - dist / grad_len, 0.0, 1.0);
        if cov <= 0.001 {
            return 0.0;
        }
        slot = clip.clip_meta.x;
    }
    return cov;
}

fn eval_scene_mask(pos_px: vec2<f32>) -> f32 {
    if pos_px.x < scene.clip_rect_px.x || pos_px.x > scene.clip_rect_px.z ||
       pos_px.y < scene.clip_rect_px.y || pos_px.y > scene.clip_rect_px.w {
        return 0.0;
    }
    var mask = clamp(scene.extra.y, 0.0, 1.0);
    let rclip_slot = u32(scene.extra.z + 0.5);
    if rclip_slot != 0u {
        mask *= eval_rounded_clip(rclip_slot, pos_px);
        if mask <= 0.001 {
            return 0.0;
        }
    }
    let flags = u32(scene.params.w + 0.5);
    if (flags & 8u) != 0u {
        let center = scene.scene_rect_px.xy + scene.scene_rect_px.zw * 0.5;
        let half_sz = max(scene.scene_rect_px.zw * 0.5, vec2<f32>(0.5));
        let delta = pos_px - center;
        let local = vec2<f32>(
            scene.inv_affine.x * delta.x + scene.inv_affine.y * delta.y,
            scene.inv_affine.z * delta.x + scene.inv_affine.w * delta.y,
        );
        let aa = max(scene.extra.w, 1e-3);
        let d = sd_rounded_box_4(local, half_sz, scene.radii_px);
        mask *= clamp(0.5 - d * aa, 0.0, 1.0);
    }
    return mask;
}

// Minimum signed distance across all occluders plus strongest hit occluder opacity.
fn sample_occluder_sdf(p_px: vec2<f32>, occ_count: u32) -> vec2<f32> {
    var min_d = 1e6;
    var best_op = 0.0;
    for (var i = 0u; i < 128u; i = i + 1u) {
        if i >= occ_count {
            break;
        }
        let occ = scene.occluders[i];
        let d = sd_rounded_box_1(p_px - occ.center_half_px.xy, occ.center_half_px.zw, occ.radius_elev_opacity.x);
        if d < min_d {
            min_d = d;
            best_op = occ.radius_elev_opacity.z;
        }
    }
    return vec2<f32>(min_d, best_op);
}

// 2D SDF sphere-traced soft shadow factor in `[0.0 (occluded), 1.0 (unoccluded)]`.
fn trace_soft_shadow(
    origin_px: vec2<f32>,
    ray_dir: vec2<f32>,
    max_dist: f32,
    occ_count: u32,
    max_steps: u32,
    softness: f32,
    is_directional: bool,
) -> f32 {
    if occ_count == 0u || max_dist <= 1.0 {
        return 1.0;
    }
    // Larger `softness` produces a wider, softer penumbra (inverse of IQ sharpness factor `k`).
    let k = clamp(32.0 / max(softness, 1.0), 3.2, 32.0);
    // Smoothly attenuate occlusion near the light emitter itself so an occluder touching or
    // overlapping the light never creates discrete sphere-step sawtooth fans.
    let end_margin = select(min(max(softness * 2.2, 18.0), max_dist * 0.42), 0.0, is_directional);
    var t = 2.0;
    var vis = 1.0;
    var ph = 1e10;
    var prev_step = 0.0;
    for (var step = 0u; step < 32u; step = step + 1u) {
        if step >= max_steps || t >= max_dist {
            break;
        }
        let sample_p = origin_px + ray_dir * t;
        let hit = sample_occluder_sdf(sample_p, occ_count);
        let d = hit.x;
        let op = clamp(hit.y, 0.0, 1.0);
        if d <= 0.25 {
            // Backtrack any overstep (`d < 0`) to the exact surface crossing `t_hit` so
            // `end_fade` is invariant to discrete step count (zero radial stripes).
            let t_hit = clamp(t + min(d, 0.0), 0.0, max_dist);
            let end_fade = select(smoothstep(0.0, end_margin, max_dist - t_hit), 1.0, is_directional);
            let eff_op = op * end_fade;
            vis = min(vis, 1.0 - eff_op);
            if vis <= 0.02 {
                return vis;
            }
            let step_len = 2.0;
            ph = max(d, 0.25);
            prev_step = step_len;
            t += step_len;
        } else {
            // Exact consecutive-sphere closest-approach triangulation (Aaltonen / IQ) to eliminate
            // discrete-step radial fan banding.
            var h = d;
            var t_eff = t;
            if prev_step > 0.0 {
                let y = clamp(
                    (d * d - ph * ph + prev_step * prev_step) / (2.0 * prev_step),
                    0.0,
                    prev_step,
                );
                h = sqrt(max(0.0, d * d - y * y));
                t_eff = max(t - y, 1.0);
            }
            // For finite point/spot lights, taper the penumbra cone and occlusion weight toward
            // the light emitter (`max_dist - t_eff`) so occluders near/behind the light never
            // cast false sky shadows or step-count discontinuities.
            let rem = max(max_dist - t_eff, 0.0);
            let end_fade = select(smoothstep(0.0, end_margin, rem), 1.0, is_directional);
            let cone_t = select(min(t_eff, rem * 0.55), t_eff, is_directional);
            let cone_r = max(cone_t / k, 0.75);
            let p_lin = clamp(h / cone_r, 0.0, 1.0);
            let penumbra = p_lin * p_lin * (3.0 - 2.0 * p_lin);
            vis = min(vis, mix(1.0, penumbra, op * end_fade));
            let step_len = max(d * 0.85, 0.5);
            ph = d;
            prev_step = step_len;
            t += step_len;
        }
    }
    return clamp(vis, 0.0, 1.0);
}

@fragment
fn fs_light_floor(in: VsOut) -> @location(0) vec4<f32> {
    let mask = eval_scene_mask(in.pos_px);
    if mask <= 0.001 {
        discard;
    }

    let max_rgb = max(viewport.edr_flags.x, 1.0);
    let light_count = min(scene.ambient_meta.z, 8u);
    let occ_count = min(scene.ambient_meta.w, 128u);
    let flags = u32(scene.params.w + 0.5);
    let shadows_enabled = (flags & 2u) != 0u;
    let max_steps = clamp(u32(scene.params.z + 0.5), 1u, 32u);
    let softness = max(scene.params.y, 1.0);

    let amb_col = resolve_color(scene.ambient_meta.x & 0x7Fu, scene.ambient_meta.y);
    var total_light = amb_col.rgb * (amb_col.a * max(scene.params.x, 0.0));
    var shadow_accum = 0.0;
    var shadow_weight = 0.0;

    for (var i = 0u; i < 8u; i = i + 1u) {
        if i >= light_count {
            break;
        }
        let light = scene.lights[i];
        let lcol = resolve_color(light.color_meta.x & 0x7Fu, light.color_meta.y);
        let lkind = light.color_meta.z;
        let lflags = light.color_meta.w;
        let lint = max(light.intensity_pad.x, 0.0) * lcol.a;
        if lint <= 1e-4 {
            continue;
        }

        var ray_dir = vec2<f32>(0.0, -1.0);
        var dist_2d = 0.0;
        var atten = 1.0;

        if lkind == 2u {
            // Directional light
            let dvec = light.dir_xy_cone_falloff.xy;
            let dlen = length(dvec);
            ray_dir = select(vec2<f32>(0.0, -1.0), -dvec / dlen, dlen > 1e-4);
            dist_2d = max(light.pos_xyz_radius.w, 128.0);
            atten = 1.0;
        } else {
            let to_light = light.pos_xyz_radius.xy - in.pos_px;
            dist_2d = length(to_light);
            let rad = max(light.pos_xyz_radius.w, 1.0);
            if dist_2d >= rad {
                continue;
            }
            ray_dir = select(vec2<f32>(0.0, -1.0), to_light / dist_2d, dist_2d > 1e-4);
            let z = max(light.pos_xyz_radius.z, 1.0);
            let ndotl = z / sqrt(dist_2d * dist_2d + z * z);
            let falloff = max(light.dir_xy_cone_falloff.w, 0.5);
            atten = pow(clamp(1.0 - dist_2d / rad, 0.0, 1.0), falloff) * ndotl;

            if lkind == 1u {
                // Spotlight cone attenuation
                let sdir = light.dir_xy_cone_falloff.xy;
                let slen = length(sdir);
                let s_norm = select(vec2<f32>(0.0, 1.0), sdir / slen, slen > 1e-4);
                let cos_a = dot(-ray_dir, s_norm);
                let outer = clamp(light.dir_xy_cone_falloff.z, -1.0, 0.998);
                let inner = min(outer + 0.15, 0.999);
                atten *= smoothstep(outer, inner, cos_a);
            }
        }

        if atten <= 1e-4 {
            continue;
        }

        var vis = 1.0;
        if shadows_enabled && (lflags & 1u) != 0u && occ_count > 0u {
            let trace_max = min(dist_2d, max(light.pos_xyz_radius.w, 64.0));
            vis = trace_soft_shadow(
                in.pos_px,
                ray_dir,
                trace_max,
                occ_count,
                max_steps,
                softness,
                lkind == 2u,
            );
            let sw = atten * min(lint, 1.0);
            shadow_accum += (1.0 - vis) * sw;
            shadow_weight += sw;
        }

        total_light += lcol.rgb * (lint * atten * vis);
        if lkind == 0u {
            // Concentrated luminous emitter core so point lights remain visibly localized and
            // shine crisply through translucent Liquid Glass panels without clipping to a flat wash.
            let core_r = clamp(light.pos_xyz_radius.z * 0.24, 10.0, 44.0);
            let core = exp(-((dist_2d / core_r) * (dist_2d / core_r))) * 0.58;
            let core_rgb = mix(lcol.rgb, vec3<f32>(1.0), 0.62);
            total_light += core_rgb * (lint * core * vis);
        }
    }

    // Attenuate shadow opacity directly by light falloff (`shadow_accum`) so cast shadows fade
    // smoothly to 0.0 at `dist_2d == radius` with zero hard circular arc cutoff.
    let shadow_a = select(0.0, clamp(shadow_accum * 0.58, 0.0, 0.68), shadow_weight > 1e-4);
    let out_rgb = clamp(total_light * mask, vec3<f32>(0.0), vec3<f32>(max_rgb));
    let out_a = clamp(shadow_a * mask, 0.0, 1.0);
    if out_a <= 0.001 && max(max(out_rgb.r, out_rgb.g), out_rgb.b) <= 0.001 {
        discard;
    }
    return vec4<f32>(out_rgb, out_a);
}

@fragment
fn fs_light_specular(in: VsOut) -> @location(0) vec4<f32> {
    let mask = eval_scene_mask(in.pos_px);
    if mask <= 0.001 {
        discard;
    }

    let max_rgb = max(viewport.edr_flags.x, 1.0);
    let light_count = min(scene.ambient_meta.z, 8u);
    let occ_count = min(scene.ambient_meta.w, 128u);
    if light_count == 0u || occ_count == 0u {
        discard;
    }

    // Highlight strictly along occluder bevel edges so child text inside occluders stays crisp.
    let eps = 0.75;
    let d0 = sample_occluder_sdf(in.pos_px, occ_count).x;
    if d0 > 1.0 || d0 < -14.0 {
        discard;
    }
    let dx = sample_occluder_sdf(in.pos_px + vec2<f32>(eps, 0.0), occ_count).x
           - sample_occluder_sdf(in.pos_px - vec2<f32>(eps, 0.0), occ_count).x;
    let dy = sample_occluder_sdf(in.pos_px + vec2<f32>(0.0, eps), occ_count).x
           - sample_occluder_sdf(in.pos_px - vec2<f32>(0.0, eps), occ_count).x;
    let n2 = normalize(vec2<f32>(dx, dy) + vec2<f32>(1e-5));
    let edge_band = clamp(1.0 - abs(d0 + 2.0) / 6.0, 0.0, 1.0) * clamp(0.5 - d0, 0.0, 1.0);
    if edge_band <= 0.001 {
        discard;
    }

    var spec_rgb = vec3<f32>(0.0);
    for (var i = 0u; i < 8u; i = i + 1u) {
        if i >= light_count {
            break;
        }
        let light = scene.lights[i];
        let lcol = resolve_color(light.color_meta.x & 0x7Fu, light.color_meta.y);
        let lkind = light.color_meta.z;
        let lint = max(light.intensity_pad.x, 0.0) * lcol.a;
        if lint <= 1e-4 {
            continue;
        }
        var ldir = vec2<f32>(0.0, -1.0);
        var atten = 1.0;
        if lkind == 2u {
            let dvec = light.dir_xy_cone_falloff.xy;
            let dlen = length(dvec);
            ldir = select(vec2<f32>(0.0, -1.0), -dvec / dlen, dlen > 1e-4);
        } else {
            let to_light = light.pos_xyz_radius.xy - in.pos_px;
            let dist = length(to_light);
            let rad = max(light.pos_xyz_radius.w, 1.0);
            if dist >= rad {
                continue;
            }
            ldir = select(vec2<f32>(0.0, -1.0), to_light / dist, dist > 1e-4);
            atten = clamp(1.0 - dist / rad, 0.0, 1.0);
            if lkind == 1u {
                let sdir = light.dir_xy_cone_falloff.xy;
                let slen = length(sdir);
                let s_norm = select(vec2<f32>(0.0, 1.0), sdir / slen, slen > 1e-4);
                let cos_a = dot(-ldir, s_norm);
                let outer = clamp(light.dir_xy_cone_falloff.z, -1.0, 0.998);
                let inner = min(outer + 0.15, 0.999);
                atten *= smoothstep(outer, inner, cos_a);
            }
        }
        let rim = pow(clamp(dot(n2, ldir), 0.0, 1.0), 3.0);
        spec_rgb += lcol.rgb * (lint * atten * rim * edge_band * 0.45);
    }

    let out_rgb = clamp(spec_rgb * mask, vec3<f32>(0.0), vec3<f32>(max_rgb));
    if max(max(out_rgb.r, out_rgb.g), out_rgb.b) <= 0.001 {
        discard;
    }
    return vec4<f32>(out_rgb, 0.0);
}
