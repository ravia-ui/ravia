// Ravia UI Dual-Kawase blur, rounded-SDF BackdropFilter composite (Rec. 709 saturate +
// M13 Liquid & Fluted Glass bezel refraction, chromatic dispersion, Fresnel rim, IGN dither/grain),
// premultiplied foreground blur composite, and REPLACE scene blit shader.

struct BlurPassParams {
    // texel_size_xy = 1.0 / src_size_px, offset = Kawase tap radius, decal = 1.0 for transparent edge fade.
    texel_and_offset: vec4<f32>,
    // Screen-space bounding rect of backdrop box [x, y, w, h] in physical pixels.
    rect_px: vec4<f32>,
    // Per-corner rounded-box radii [tl, tr, br, bl] in physical pixels.
    radii_px: vec4<f32>,
    // Ancestor rectangular scissor/clip [min_x, min_y, max_x, max_y] in physical pixels.
    clip_rect_px: vec4<f32>,
    // Inverse 2x2 linear transform [inv_a, inv_b, inv_c, inv_d] for rotated/sheared backdrop boxes.
    inv_affine: vec4<f32>,
    // [saturation, opacity, aa_scale, viewport_w]
    fx_params: vec4<f32>,
    // [viewport_h, rclip_slot (as f32), 0.0, 0.0]
    vp_and_clip: vec4<f32>,
    // [glass_kind (0=none, 1=liquid, 2=fluted), flags_bits, intensity, grain_strength]
    glass_meta: vec4<f32>,
    // Liquid: [bevel_px, refraction, dispersion, fresnel]; Fluted: [frequency, amplitude, angle_rad, fresnel]
    glass_params: vec4<f32>,
    // Theme-resolved rim specular tint RGBA.
    glass_rim_color: vec4<f32>,
    // [dpi_scale, dither_enabled (0/1), seed, max_rgb (1.0 SDR / 16.0 EDR)]
    glass_extra: vec4<f32>,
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

@group(0) @binding(0)
var src_tex: texture_2d<f32>;

@group(0) @binding(1)
var src_sampler: sampler;

@group(0) @binding(2)
var<uniform> params: BlurPassParams;

@group(1) @binding(0)
var<uniform> canvas_clips: CanvasClipUniform;

struct VsOut {
    @builtin(position) clip_pos: vec4<f32>,
    @location(0) uv: vec2<f32>,
};

const TAU: f32 = 6.283185307179586;

@vertex
fn vs_fullscreen(@builtin(vertex_index) vid: u32) -> VsOut {
    // Oversized single triangle covering [-1, 1]^2 with UVs [0, 1]^2 (top-left origin).
    var pos = vec2<f32>(-1.0, -1.0);
    var uv = vec2<f32>(0.0, 1.0);
    switch vid {
        case 0u: {
            pos = vec2<f32>(-1.0, 1.0);
            uv = vec2<f32>(0.0, 0.0);
        }
        case 1u: {
            pos = vec2<f32>(3.0, 1.0);
            uv = vec2<f32>(2.0, 0.0);
        }
        default: {
            pos = vec2<f32>(-1.0, -3.0);
            uv = vec2<f32>(0.0, 2.0);
        }
    }
    var out: VsOut;
    out.clip_pos = vec4<f32>(pos, 0.0, 1.0);
    out.uv = uv;
    return out;
}

fn sample_clamped_or_decal(uv: vec2<f32>, decal: bool) -> vec4<f32> {
    if decal && (uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0) {
        return vec4<f32>(0.0);
    }
    return textureSampleLevel(src_tex, src_sampler, clamp(uv, vec2<f32>(0.0), vec2<f32>(1.0)), 0.0);
}

fn sd_rounded_box(p: vec2<f32>, half_size: vec2<f32>, radii: vec4<f32>) -> f32 {
    let r_right = select(radii.z, radii.y, p.y < 0.0);
    let r_left = select(radii.w, radii.x, p.y < 0.0);
    let r = min(select(r_left, r_right, p.x > 0.0), min(half_size.x, half_size.y));
    let q = abs(p) - half_size + vec2<f32>(r);
    return min(max(q.x, q.y), 0.0) + length(max(q, vec2<f32>(0.0))) - r;
}

fn sd_rounded_box_normal(p: vec2<f32>, half_size: vec2<f32>, radii: vec4<f32>) -> vec2<f32> {
    let eps = 0.75;
    let dx = sd_rounded_box(p + vec2<f32>(eps, 0.0), half_size, radii)
           - sd_rounded_box(p - vec2<f32>(eps, 0.0), half_size, radii);
    let dy = sd_rounded_box(p + vec2<f32>(0.0, eps), half_size, radii)
           - sd_rounded_box(p - vec2<f32>(0.0, eps), half_size, radii);
    let g = vec2<f32>(dx, dy);
    let len = length(g);
    return select(vec2<f32>(0.0, -1.0), g / len, len > 1e-5);
}

// Forward 2x2 matrix M = inv(inv_affine) mapping local direction into screen space.
fn map_local_dir_to_screen(local_dir: vec2<f32>, inv_m: vec4<f32>) -> vec2<f32> {
    let det = inv_m.x * inv_m.w - inv_m.y * inv_m.z;
    if abs(det) <= 1e-6 {
        return local_dir;
    }
    let inv_det = 1.0 / det;
    let fwd = vec2<f32>(
        (inv_m.w * local_dir.x - inv_m.y * local_dir.y) * inv_det,
        (-inv_m.z * local_dir.x + inv_m.x * local_dir.y) * inv_det,
    );
    let len = length(fwd);
    return select(local_dir, fwd / len, len > 1e-5);
}

fn ign_noise(pos_px: vec2<f32>, seed: f32) -> f32 {
    let p = pos_px + vec2<f32>(seed * 17.13, seed * 31.71);
    return fract(52.9829189 * fract(dot(p, vec2<f32>(0.06711056, 0.00583715))));
}

fn eval_ancestor_rclip_alpha(pos_px: vec2<f32>, start_slot: u32) -> f32 {
    if start_slot == 0u {
        return 1.0;
    }
    var alpha = 1.0;
    var slot = start_slot;
    for (var depth = 0u; depth < 4u; depth = depth + 1u) {
        if slot == 0u || slot > 63u {
            break;
        }
        let clip = canvas_clips.clips[slot - 1u];
        let delta = pos_px - clip.center_half.xy;
        let local = vec2<f32>(
            clip.inv_affine.x * delta.x + clip.inv_affine.y * delta.y,
            clip.inv_affine.z * delta.x + clip.inv_affine.w * delta.y,
        );
        let d = sd_rounded_box(local, clip.center_half.zw, clip.radii_px);
        let aa = clamp(0.5 - d, 0.0, 1.0);
        alpha = alpha * aa;
        if alpha <= 0.001 {
            return 0.0;
        }
        slot = clip.clip_meta.x;
    }
    return alpha;
}

// 5-tap Dual-Kawase downsample (center weight 4 + 4 diagonal half-pixel taps).
@fragment
fn fs_kawase_downsample(in: VsOut) -> @location(0) vec4<f32> {
    let hp = params.texel_and_offset.xy * params.texel_and_offset.z;
    let decal = params.texel_and_offset.w > 0.5;
    var sum = sample_clamped_or_decal(in.uv, decal) * 4.0;
    sum += sample_clamped_or_decal(in.uv + vec2<f32>(-hp.x, -hp.y), decal);
    sum += sample_clamped_or_decal(in.uv + vec2<f32>(hp.x, -hp.y), decal);
    sum += sample_clamped_or_decal(in.uv + vec2<f32>(-hp.x, hp.y), decal);
    sum += sample_clamped_or_decal(in.uv + vec2<f32>(hp.x, hp.y), decal);
    return sum * 0.125;
}

// 8-tap Dual-Kawase tent upsample.
@fragment
fn fs_kawase_upsample(in: VsOut) -> @location(0) vec4<f32> {
    let hp = params.texel_and_offset.xy * params.texel_and_offset.z;
    let decal = params.texel_and_offset.w > 0.5;
    var sum = vec4<f32>(0.0);
    sum += sample_clamped_or_decal(in.uv + vec2<f32>(-hp.x * 2.0, 0.0), decal);
    sum += sample_clamped_or_decal(in.uv + vec2<f32>(-hp.x, hp.y), decal) * 2.0;
    sum += sample_clamped_or_decal(in.uv + vec2<f32>(0.0, hp.y * 2.0), decal);
    sum += sample_clamped_or_decal(in.uv + vec2<f32>(hp.x, hp.y), decal) * 2.0;
    sum += sample_clamped_or_decal(in.uv + vec2<f32>(hp.x * 2.0, 0.0), decal);
    sum += sample_clamped_or_decal(in.uv + vec2<f32>(hp.x, -hp.y), decal) * 2.0;
    sum += sample_clamped_or_decal(in.uv + vec2<f32>(0.0, -hp.y * 2.0), decal);
    sum += sample_clamped_or_decal(in.uv + vec2<f32>(-hp.x, -hp.y), decal) * 2.0;
    return sum / 12.0;
}

// CSS Rec. 709 saturate(s) matrix clamped cleanly to `[0.0, max_rgb]` (zero negative RGB on EDR).
fn apply_css_saturate(rgb: vec3<f32>, s: f32, max_rgb: f32) -> vec3<f32> {
    let r = (0.213 + 0.787 * s) * rgb.r + (0.715 - 0.715 * s) * rgb.g + (0.072 - 0.072 * s) * rgb.b;
    let g = (0.213 - 0.213 * s) * rgb.r + (0.715 + 0.285 * s) * rgb.g + (0.072 - 0.072 * s) * rgb.b;
    let b = (0.213 - 0.213 * s) * rgb.r + (0.715 - 0.715 * s) * rgb.g + (0.072 + 0.928 * s) * rgb.b;
    return clamp(vec3<f32>(r, g, b), vec3<f32>(0.0), vec3<f32>(max_rgb));
}

fn unpremul_rgb(texel: vec4<f32>, max_rgb: f32) -> vec3<f32> {
    let a = clamp(texel.a, 0.0, 1.0);
    return select(
        vec3<f32>(0.0),
        clamp(texel.rgb / max(a, 1e-5), vec3<f32>(0.0), vec3<f32>(max_rgb)),
        a > 1e-4,
    );
}

// Composites Dual-Kawase blurred backdrop (plus optional Liquid / Fluted Glass SDF refraction,
// 3-tap chromatic dispersion, Fresnel bevel rim, and IGN dither/grain) clipped cleanly to rounded
// rect + ancestor clips, blending with PREMULTIPLIED_ALPHA_BLENDING.
@fragment
fn fs_backdrop_composite(in: VsOut) -> @location(0) vec4<f32> {
    let vp = max(vec2<f32>(params.fx_params.w, params.vp_and_clip.x), vec2<f32>(1.0));
    let pos_px = in.uv * vp;

    if pos_px.x < params.clip_rect_px.x || pos_px.x > params.clip_rect_px.z ||
       pos_px.y < params.clip_rect_px.y || pos_px.y > params.clip_rect_px.w {
        discard;
    }

    let center = params.rect_px.xy + params.rect_px.zw * 0.5;
    let half_size = max(params.rect_px.zw * 0.5, vec2<f32>(0.5));
    let delta = pos_px - center;
    let local = vec2<f32>(
        params.inv_affine.x * delta.x + params.inv_affine.y * delta.y,
        params.inv_affine.z * delta.x + params.inv_affine.w * delta.y,
    );
    let aa = max(params.fx_params.z, 1e-3);
    let box_dist = sd_rounded_box(local, half_size, params.radii_px);
    let box_alpha = clamp(0.5 - box_dist * aa, 0.0, 1.0);
    if box_alpha <= 0.001 {
        discard;
    }

    let rclip_slot = u32(params.vp_and_clip.y + 0.5);
    let rclip_alpha = eval_ancestor_rclip_alpha(pos_px, rclip_slot);
    let opacity = clamp(params.fx_params.y, 0.0, 1.0);
    let mask = box_alpha * rclip_alpha * opacity;
    if mask <= 0.001 {
        discard;
    }

    let max_rgb = max(params.glass_extra.w, 1.0);
    let glass_kind = u32(params.glass_meta.x + 0.5);
    let glass_flags = u32(params.glass_meta.y + 0.5);
    let glass_intensity = max(params.glass_meta.z, 0.0);

    var sample_uv = in.uv;
    var uv_r_final = in.uv;
    var uv_b_final = in.uv;
    var use_dispersion = false;
    var fresnel_spec = 0.0;
    var rim_depth_tint = 1.0;

    if glass_kind == 1u && glass_intensity > 1e-4 {
        // Apple Liquid Glass physical optical model:
        // 1) Continuous-curvature 3D convex meniscus heightfield near the rounded perimeter
        //    plus subtle interior lens dome curvature.
        // 2) Exact 3D Snell's law refraction (`refract(I, N, 1/IOR)`) with slab-thickness ray travel.
        // 3) Cauchy wavelength-split RGB dispersion (n_R < n_G < n_B) concentrated in the bezel.
        // 4) True 3D Schlick Fresnel (F0 = 0.04) + dual-lobe directional specular & internal caustic.
        let bevel_px = max(params.glass_params.x, 1.0);
        let refraction = params.glass_params.y * glass_intensity;
        let dispersion = clamp(params.glass_params.z, 0.0, 1.0);
        let fresnel_strength = params.glass_params.w * glass_intensity;

        let depth_in = max(-box_dist, 0.0);
        let bezel_t = clamp(1.0 - depth_in / bevel_px, 0.0, 1.0);
        // Smooth squircle/meniscus profile: C1 flat interior transitioning into a steep curved rim.
        let profile = pow(bezel_t, 1.35);
        let local_n = sd_rounded_box_normal(local, half_size, params.radii_px);
        let screen_n = map_local_dir_to_screen(local_n, params.inv_affine);

        // Gentle interior convex dome (magnifies backdrop slightly without hurting text legibility).
        let dome_dir = local / max(half_size, vec2<f32>(1.0));
        let dome_screen = map_local_dir_to_screen(dome_dir, params.inv_affine);
        let dome_tilt = clamp(length(dome_dir), 0.0, 1.0) * 0.07 * clamp(refraction, 0.0, 1.2);

        let sin_theta = clamp(profile * 0.92, 0.0, 0.92);
        let cos_theta = sqrt(max(1.0 - sin_theta * sin_theta, 0.04));
        let n3_local = normalize(vec3<f32>(
            local_n * sin_theta + dome_dir * dome_tilt,
            cos_theta,
        ));
        let n3_screen = normalize(vec3<f32>(
            screen_n * sin_theta + dome_screen * dome_tilt,
            cos_theta,
        ));

        let view_i = vec3<f32>(0.0, 0.0, -1.0);
        let ior_g = 1.0 + clamp(refraction, 0.0, 1.5) * 0.72;
        let slab_h = bevel_px * (0.52 + 0.90 * cos_theta);

        let r_g = refract(view_i, n3_screen, 1.0 / ior_g);
        let refr_g_px = r_g.xy * (slab_h / max(-r_g.z, 0.25));
        sample_uv = in.uv + refr_g_px / vp;

        if (glass_flags & 8u) != 0u && dispersion > 1e-4 {
            let delta_n = dispersion * 0.16 * (ior_g - 1.0);
            let ior_r = max(ior_g - delta_n, 1.01);
            let ior_b = ior_g + delta_n;
            let r_r = refract(view_i, n3_screen, 1.0 / ior_r);
            let r_b = refract(view_i, n3_screen, 1.0 / ior_b);
            let refr_r_px = r_r.xy * (slab_h / max(-r_r.z, 0.25));
            let refr_b_px = r_b.xy * (slab_h / max(-r_b.z, 0.25));
            uv_r_final = in.uv + refr_r_px / vp;
            uv_b_final = in.uv + refr_b_px / vp;
            use_dispersion = true;
        }
        if (glass_flags & 16u) != 0u && fresnel_strength > 1e-4 {
            // Exact 3D Schlick Fresnel (crown glass F0 = 0.04) + top-left specular & opposite caustic.
            let ndv = clamp(n3_local.z, 0.0, 1.0);
            let schlick = 0.04 + 0.96 * pow(1.0 - ndv, 5.0);
            let key_l = normalize(vec3<f32>(-0.56, -0.72, 0.41));
            let opp_l = normalize(vec3<f32>(0.56, 0.72, 0.41));
            let view_v = vec3<f32>(0.0, 0.0, 1.0);
            let h_key = normalize(key_l + view_v);
            let h_opp = normalize(opp_l + view_v);
            let spec_key = pow(clamp(dot(n3_local, h_key), 0.0, 1.0), 14.0);
            let spec_opp = pow(clamp(dot(n3_local, h_opp), 0.0, 1.0), 18.0) * 0.55;
            let rim_edge = pow(bezel_t, 5.5);
            let dir_mod = 0.16 + 0.84 * (spec_key * 1.15 + spec_opp);
            fresnel_spec = (schlick * (0.28 + 0.72 * dir_mod) + rim_edge * dir_mod * 0.55)
                * fresnel_strength;
            // Subtle optical thickness absorption right inside the steep glass lip for 3D jewel depth.
            rim_depth_tint = 1.0 - pow(bezel_t, 2.2) * (1.0 - rim_edge) * 0.10 * clamp(glass_intensity, 0.0, 1.0);
        }
    } else if glass_kind == 2u && glass_intensity > 1e-4 {
        // Fluted Glass: 1D sinusoidal ribs along rotated axis mapped via forward matrix M.
        let freq = max(params.glass_params.x, 1.0);
        let amp = params.glass_params.y * glass_intensity;
        let angle = params.glass_params.z;
        let fresnel_strength = params.glass_params.w * glass_intensity;

        let axis_local = vec2<f32>(cos(angle), sin(angle));
        let span = max(abs(axis_local.x) * params.rect_px.z + abs(axis_local.y) * params.rect_px.w, 1.0);
        let s = dot(local, axis_local) / span;
        let phase = s * freq * TAU;
        let axis_screen = map_local_dir_to_screen(axis_local, params.inv_affine);
        let flute_px = sin(phase) * amp * (span / freq) * 0.45;
        sample_uv = in.uv + (axis_screen * flute_px) / vp;

        if (glass_flags & 16u) != 0u && fresnel_strength > 1e-4 {
            let rib_hilite = pow(max(cos(phase), 0.0), 4.0) * 0.45;
            let bevel_t = clamp(1.0 - max(-box_dist, 0.0) / max(10.0 * params.glass_extra.x, 1.0), 0.0, 1.0);
            fresnel_spec = (rib_hilite + pow(bevel_t, 3.0) * 0.65) * fresnel_strength;
        }
    }

    var src_a = 0.0;
    var straight_rgb = vec3<f32>(0.0);
    if use_dispersion {
        let uv_r = clamp(uv_r_final, vec2<f32>(0.0), vec2<f32>(1.0));
        let uv_g = clamp(sample_uv, vec2<f32>(0.0), vec2<f32>(1.0));
        let uv_b = clamp(uv_b_final, vec2<f32>(0.0), vec2<f32>(1.0));
        let tr = textureSampleLevel(src_tex, src_sampler, uv_r, 0.0);
        let tg = textureSampleLevel(src_tex, src_sampler, uv_g, 0.0);
        let tb = textureSampleLevel(src_tex, src_sampler, uv_b, 0.0);
        src_a = clamp(tg.a, 0.0, 1.0);
        let rgb_r = unpremul_rgb(tr, max_rgb);
        let rgb_g = unpremul_rgb(tg, max_rgb);
        let rgb_b = unpremul_rgb(tb, max_rgb);
        straight_rgb = vec3<f32>(rgb_r.r, rgb_g.g, rgb_b.b);
    } else {
        let texel = textureSampleLevel(src_tex, src_sampler, clamp(sample_uv, vec2<f32>(0.0), vec2<f32>(1.0)), 0.0);
        src_a = clamp(texel.a, 0.0, 1.0);
        straight_rgb = unpremul_rgb(texel, max_rgb);
    }

    var out_rgb = apply_css_saturate(straight_rgb * rim_depth_tint, params.fx_params.x, max_rgb);

    if fresnel_spec > 1e-4 && params.glass_rim_color.a > 1e-4 {
        out_rgb = clamp(
            out_rgb + params.glass_rim_color.rgb * (params.glass_rim_color.a * fresnel_spec),
            vec3<f32>(0.0),
            vec3<f32>(max_rgb),
        );
    }

    let grain_strength = params.glass_meta.w;
    let dither_on = params.glass_extra.y > 0.5;
    if dither_on || ((glass_flags & 4u) != 0u && grain_strength > 1e-4) {
        let n = ign_noise(pos_px, params.glass_extra.z) - 0.5;
        let amp = select(0.0, 1.0 / 255.0, dither_on) + select(0.0, grain_strength * 0.12, (glass_flags & 4u) != 0u);
        out_rgb = clamp(out_rgb + vec3<f32>(n * amp), vec3<f32>(0.0), vec3<f32>(max_rgb));
    }

    let premul_rgb = out_rgb * src_a;
    return vec4<f32>(premul_rgb * mask, src_a * mask);
}

// Composites Dual-Kawase blurred foreground subtree (already premultiplied RGBA) onto scene_tex
// with PREMULTIPLIED_ALPHA_BLENDING, clipped to ancestor clip_rect_px & rclip_slot.
@fragment
fn fs_fg_composite(in: VsOut) -> @location(0) vec4<f32> {
    let vp = max(vec2<f32>(params.fx_params.w, params.vp_and_clip.x), vec2<f32>(1.0));
    let pos_px = in.uv * vp;

    if pos_px.x < params.clip_rect_px.x || pos_px.x > params.clip_rect_px.z ||
       pos_px.y < params.clip_rect_px.y || pos_px.y > params.clip_rect_px.w {
        discard;
    }

    let rclip_slot = u32(params.vp_and_clip.y + 0.5);
    let rclip_alpha = eval_ancestor_rclip_alpha(pos_px, rclip_slot);
    if rclip_alpha <= 0.001 {
        discard;
    }

    let texel = textureSampleLevel(src_tex, src_sampler, clamp(in.uv, vec2<f32>(0.0), vec2<f32>(1.0)), 0.0);
    let out_col = texel * rclip_alpha;
    if out_col.a <= 0.001 {
        discard;
    }
    return out_col;
}

// 1:1 REPLACE blit of scene_tex onto swapchain or headless target (preserving premultiplied hole-punch AA).
@fragment
fn fs_scene_blit(in: VsOut) -> @location(0) vec4<f32> {
    return textureSampleLevel(src_tex, src_sampler, clamp(in.uv, vec2<f32>(0.0), vec2<f32>(1.0)), 0.0);
}
