// Ravia UI M13 Tier-1 instanced core visual FX shader (clean-room Apache-2.0):
// Renders 2D Coons/bilinear Mesh Gradients (kind=3), IGN Dither & Film Grain (kind=4),
// Specular Shimmer (kind=5), SDF Perimeter Border-Beam (kind=6), and Outer SDF Ring Glow (kind=7)
// in the same RenderPass as `primitives.wgsl` sharing `@group(0)` bindings `0, 1, 7, 8`.
// Never uses `@builtin(position).xy` for pixel-space math (safe inside half-res ForegroundBlur).

struct ViewportUniform {
    viewport_px: vec2<f32>,
    atlas_size_px: vec2<f32>,
    edr_flags: vec4<f32>,
};

struct ThemePaletteUniform {
    colors: array<vec4<f32>, 64>,
};

struct GpuGradientEntry {
    packed_stops: vec4<u32>,
    geom: vec4<f32>,
    positions: vec4<f32>,
};

struct FrameExtrasUniform {
    gradients: array<GpuGradientEntry, 255>,
    affines: array<vec4<f32>, 255>,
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
var<uniform> viewport: ViewportUniform;

@group(0) @binding(1)
var<uniform> theme: ThemePaletteUniform;

@group(0) @binding(7)
var<uniform> frame_extras: FrameExtrasUniform;

@group(0) @binding(8)
var<uniform> canvas_clips: CanvasClipUniform;

struct FxInstanceInput {
    @location(0) rect_px: vec4<f32>,
    @location(1) radii_px: vec4<f32>,
    @location(2) clip_rect_px: vec4<f32>,
    @location(3) fx_tsis: vec4<f32>,
    @location(4) fx_params: vec4<f32>,
    @location(5) fx_meta: vec4<u32>,
    @location(6) color_lits: vec4<u32>,
};

struct VsOut {
    @builtin(position) clip_position: vec4<f32>,
    @location(0) pos_px: vec2<f32>,
    @location(1) local_px: vec2<f32>,
    @location(2) rect_px: vec4<f32>,
    @location(3) radii_px: vec4<f32>,
    @location(4) clip_rect_px: vec4<f32>,
    @location(5) @interpolate(flat) fx_tsis: vec4<f32>,
    @location(6) @interpolate(flat) fx_params: vec4<f32>,
    @location(7) @interpolate(flat) fx_meta: vec4<u32>,
    @location(8) @interpolate(flat) color_lits: vec4<u32>,
};

const TAU: f32 = 6.283185307179586;

@vertex
fn vs_main(@builtin(vertex_index) vertex_idx: u32, inst: FxInstanceInput) -> VsOut {
    var corner = vec2<f32>(0.0, 0.0);
    switch vertex_idx {
        case 0u: { corner = vec2<f32>(0.0, 0.0); }
        case 1u: { corner = vec2<f32>(1.0, 0.0); }
        case 2u: { corner = vec2<f32>(0.0, 1.0); }
        case 3u: { corner = vec2<f32>(0.0, 1.0); }
        case 4u: { corner = vec2<f32>(1.0, 0.0); }
        default: { corner = vec2<f32>(1.0, 1.0); }
    }

    let packed_fx = inst.fx_meta.y;
    let is_affine = (packed_fx & 0x80000000u) != 0u;
    var expand_px = 1.0;
    var affine_m = vec4<f32>(1.0, 0.0, 0.0, 1.0);
    if is_affine {
        let raw_slot = (packed_fx >> 16u) & 0x7FFFu;
        let slot = min(max(raw_slot, 1u) - 1u, 254u);
        affine_m = frame_extras.affines[slot];
        let aa_min = min(
            length(vec2<f32>(affine_m.x, affine_m.z)),
            length(vec2<f32>(affine_m.y, affine_m.w)),
        );
        expand_px = max(1.0, 1.0 / max(aa_min, 1e-3));
    }

    let kind = inst.fx_meta.x & 0xFFu;
    let eff_scale = max(inst.fx_tsis.w, 1.0);
    var pad = expand_px;
    if kind == 7u {
        // Outer SDF RingGlow expands outward by 3 * ringGlowRadiusPx (default 8.0 * eff_scale).
        let glow_r = max(select(8.0 * eff_scale, inst.fx_params.x, inst.fx_params.x > 0.0), 1.0);
        pad = 3.0 * glow_r + expand_px;
    } else if kind == 6u {
        // BorderBeam halo extends 3 * glowSpreadPx past the perimeter (default 4.0 * eff_scale).
        let spread = max(select(4.0 * eff_scale, inst.fx_params.w, inst.fx_params.w > 0.0), 1.0);
        pad = 3.0 * spread + expand_px;
    }

    let quad_min = inst.rect_px.xy - vec2<f32>(pad);
    let quad_max = inst.rect_px.xy + inst.rect_px.zw + vec2<f32>(pad);
    let pivot = inst.rect_px.xy + inst.rect_px.zw * 0.5;
    let unrotated_px = mix(quad_min, quad_max, corner);
    let local_px = unrotated_px - pivot;

    var pos_px = unrotated_px;
    if is_affine {
        pos_px = pivot + vec2<f32>(
            affine_m.x * local_px.x + affine_m.y * local_px.y,
            affine_m.z * local_px.x + affine_m.w * local_px.y,
        );
    } else {
        let rot_u15 = (packed_fx >> 16u) & 0x7FFFu;
        if rot_u15 != 0u {
            let angle = f32(rot_u15) * (TAU / 32768.0);
            let c = cos(angle);
            let s = sin(angle);
            pos_px = pivot + vec2<f32>(
                local_px.x * c - local_px.y * s,
                local_px.x * s + local_px.y * c,
            );
        }
    }

    let safe_vp = max(viewport.viewport_px, vec2<f32>(1.0, 1.0));
    let ndc_x = (pos_px.x / safe_vp.x) * 2.0 - 1.0;
    let ndc_y = 1.0 - (pos_px.y / safe_vp.y) * 2.0;

    var out: VsOut;
    out.clip_position = vec4<f32>(ndc_x, ndc_y, 0.0, 1.0);
    out.pos_px = pos_px;
    out.local_px = local_px;
    out.rect_px = inst.rect_px;
    out.radii_px = inst.radii_px;
    out.clip_rect_px = inst.clip_rect_px;
    out.fx_tsis = inst.fx_tsis;
    out.fx_params = inst.fx_params;
    out.fx_meta = inst.fx_meta;
    out.color_lits = inst.color_lits;
    return out;
}

fn unpack_rgba8(packed: u32) -> vec4<f32> {
    let r = f32((packed >> 24u) & 0xFFu) / 255.0;
    let g = f32((packed >> 16u) & 0xFFu) / 255.0;
    let b = f32((packed >> 8u) & 0xFFu) / 255.0;
    let a = f32(packed & 0xFFu) / 255.0;
    return vec4<f32>(r, g, b, a);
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

fn sd_rounded_box(p: vec2<f32>, half_size: vec2<f32>, radii: vec4<f32>) -> f32 {
    let r_top = select(radii.y, radii.x, p.x < 0.0);
    let r_bot = select(radii.z, radii.w, p.x < 0.0);
    let raw_r = select(r_bot, r_top, p.y < 0.0);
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
        let dist = sd_rounded_box(local, half_sz, clip.radii_px);
        let grad_len = max(min(length(vec2<f32>(inv.x, inv.y)), length(vec2<f32>(inv.z, inv.w))), 1e-3);
        cov = cov * clamp(0.5 - dist / grad_len, 0.0, 1.0);
        if cov <= 0.001 {
            return 0.0;
        }
        slot = clip.clip_meta.x;
    }
    return cov;
}

fn resolve_aa_scale(packed_fx: u32) -> f32 {
    if (packed_fx & 0x80000000u) != 0u {
        let raw_slot = (packed_fx >> 16u) & 0x7FFFu;
        let slot = min(max(raw_slot, 1u) - 1u, 254u);
        let m = frame_extras.affines[slot];
        return max(min(length(vec2<f32>(m.x, m.z)), length(vec2<f32>(m.y, m.w))), 1e-3);
    }
    return 1.0;
}

fn ign_noise(pos_px: vec2<f32>, seed: f32) -> f32 {
    let p = pos_px + vec2<f32>(seed * 17.13, seed * 31.71);
    return fract(52.9829189 * fract(dot(p, vec2<f32>(0.06711056, 0.00583715))));
}

fn rrect_perimeter_t(p: vec2<f32>, half_size: vec2<f32>, raw_r: f32) -> f32 {
    let r = clamp(raw_r, 0.0, min(half_size.x, half_size.y));
    let sx = max(half_size.x - r, 0.0);
    let sy = max(half_size.y - r, 0.0);
    let top_len = 2.0 * sx;
    let right_len = 2.0 * sy;
    let arc_len = 1.57079632679 * r;
    let total = max(2.0 * top_len + 2.0 * right_len + 4.0 * arc_len, 1e-4);

    var s = 0.0;
    if p.y <= -sy && abs(p.x) <= sx {
        s = p.x + sx;
    } else if p.x > sx && p.y < -sy {
        s = top_len + clamp(atan2(p.y + sy, p.x - sx) + 1.57079632679, 0.0, 1.57079632679) * r;
    } else if p.x >= sx && abs(p.y) <= sy {
        s = top_len + arc_len + (p.y + sy);
    } else if p.x > sx && p.y > sy {
        s = top_len + arc_len + right_len + clamp(atan2(p.y - sy, p.x - sx), 0.0, 1.57079632679) * r;
    } else if p.y >= sy && abs(p.x) <= sx {
        s = top_len + 2.0 * arc_len + right_len + (sx - p.x);
    } else if p.x < -sx && p.y > sy {
        s = 2.0 * top_len + 2.0 * arc_len + right_len + clamp(atan2(p.y - sy, p.x + sx) - 1.57079632679, 0.0, 1.57079632679) * r;
    } else if p.x <= -sx && abs(p.y) <= sy {
        s = 2.0 * top_len + 3.0 * arc_len + right_len + (sy - p.y);
    } else {
        let ang = atan2(-(p.x + sx), -(p.y + sy));
        s = 2.0 * top_len + 3.0 * arc_len + 2.0 * right_len + clamp(1.57079632679 - ang, 0.0, 1.57079632679) * r;
    }
    return fract(s / total);
}

@fragment
fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
    if in.clip_rect_px.z <= in.clip_rect_px.x ||
       in.clip_rect_px.w <= in.clip_rect_px.y ||
       in.pos_px.x < in.clip_rect_px.x ||
       in.pos_px.y < in.clip_rect_px.y ||
       in.pos_px.x > in.clip_rect_px.z ||
       in.pos_px.y > in.clip_rect_px.w {
        discard;
    }

    let rclip_slot = in.fx_meta.z;
    var rclip_cov = 1.0;
    if rclip_slot != 0u {
        rclip_cov = eval_rounded_clip(rclip_slot, in.pos_px);
        if rclip_cov <= 0.001 {
            discard;
        }
    }

    let packed_fx = in.fx_meta.y;
    let opacity = clamp(1.0 - f32(packed_fx & 0xFFFFu) / 65535.0, 0.0, 1.0) * rclip_cov;
    if opacity <= 0.001 {
        discard;
    }

    let kind = in.fx_meta.x & 0xFFu;
    let fx_flags = (in.fx_meta.x >> 16u) & 0xFFFFu;
    let pal_tags = in.fx_meta.w;
    let c0 = resolve_color(pal_tags & 0x7Fu, in.color_lits.x);
    let c1 = resolve_color((pal_tags >> 8u) & 0x7Fu, in.color_lits.y);
    let c2 = resolve_color((pal_tags >> 16u) & 0x7Fu, in.color_lits.z);
    let c3 = resolve_color((pal_tags >> 24u) & 0x7Fu, in.color_lits.w);

    let time_s = in.fx_tsis.x;
    let seed = in.fx_tsis.y;
    let intensity = max(in.fx_tsis.z, 0.0);
    let max_rgb = max(viewport.edr_flags.x, 1.0);
    let aa = resolve_aa_scale(packed_fx);
    let half_size = max(in.rect_px.zw * 0.5, vec2<f32>(0.5));
    let box_dist = sd_rounded_box(in.local_px, half_size, in.radii_px);
    let uv = clamp(in.local_px / max(half_size * 2.0, vec2<f32>(1.0)) + vec2<f32>(0.5), vec2<f32>(0.0), vec2<f32>(1.0));

    // Kind 3: 2D Coons/bilinear Mesh Gradient (with optional warp, rotation, IGN dither, grain).
    if kind == 3u {
        let outer_alpha = clamp(0.5 - box_dist * aa, 0.0, 1.0);
        if outer_alpha <= 0.001 {
            discard;
        }
        var p = uv - vec2<f32>(0.5);
        let rot = in.fx_params.y;
        if abs(rot) > 1e-4 {
            let cs = cos(rot);
            let sn = sin(rot);
            p = vec2<f32>(p.x * cs - p.y * sn, p.x * sn + p.y * cs);
        }
        let warp = clamp(in.fx_params.x, -1.0, 1.0);
        var u = clamp(p.x + 0.5 + warp * 0.25 * sin(p.y * 3.14159265), 0.0, 1.0);
        var v = clamp(p.y + 0.5 + warp * 0.25 * sin(p.x * 3.14159265), 0.0, 1.0);
        let falloff = clamp(select(1.0, in.fx_params.z, in.fx_params.z > 0.0), 0.25, 4.0);
        if abs(falloff - 1.0) > 1e-3 {
            u = pow(u, falloff);
            v = pow(v, falloff);
        }
        let top = mix(c0, c1, u);
        let bot = mix(c3, c2, u);
        var col = mix(top, bot, v);
        var rgb = col.rgb * max(intensity, 1.0);
        if (fx_flags & 2u) != 0u || ((fx_flags & 4u) != 0u && in.fx_params.w > 1e-4) {
            let n = ign_noise(in.pos_px, seed) - 0.5;
            let amp = select(0.0, 1.0 / 255.0, (fx_flags & 2u) != 0u)
                    + select(0.0, in.fx_params.w * 0.12, (fx_flags & 4u) != 0u);
            rgb = rgb + vec3<f32>(n * amp);
        }
        let final_a = clamp(col.a * outer_alpha * opacity * min(intensity, 1.0), 0.0, 1.0);
        if final_a <= 0.001 {
            discard;
        }
        return vec4<f32>(clamp(rgb, vec3<f32>(0.0), vec3<f32>(max_rgb)), final_a);
    }

    // Kind 4: Anti-banding IGN Dither & Film Grain overlay.
    if kind == 4u {
        let outer_alpha = clamp(0.5 - box_dist * aa, 0.0, 1.0);
        if outer_alpha <= 0.001 {
            discard;
        }
        let cell = max(in.fx_params.y, 1.0);
        let qpos = floor(in.pos_px / cell);
        let n_r = ign_noise(qpos, seed);
        let is_rgb = in.fx_params.z > 0.5;
        let n_g = select(n_r, ign_noise(qpos, seed + 13.37), is_rgb);
        let n_b = select(n_r, ign_noise(qpos, seed + 29.91), is_rgb);
        let dither_amp = select(0.0, select(1.0 / 255.0, in.fx_params.x, in.fx_params.x > 0.0), (fx_flags & 2u) != 0u);
        let grain_amp = select(0.0, clamp(in.fx_params.w, 0.0, 1.0) * 0.22, (fx_flags & 4u) != 0u);
        let strength = clamp((dither_amp + grain_amp) * intensity, 0.0, 1.0);
        let final_a = strength * outer_alpha * opacity;
        if final_a <= 0.001 {
            discard;
        }
        return vec4<f32>(clamp(vec3<f32>(n_r, n_g, n_b), vec3<f32>(0.0), vec3<f32>(max_rgb)), final_a);
    }

    // Kind 5: Sweeping Specular Shimmer overlay.
    if kind == 5u {
        let outer_alpha = clamp(0.5 - box_dist * aa, 0.0, 1.0);
        if outer_alpha <= 0.001 {
            discard;
        }
        let angle = in.fx_params.x;
        let band_w = clamp(select(0.25, in.fx_params.y, in.fx_params.y > 0.0), 0.05, 1.0);
        let speed = select(1.0, in.fx_params.z, in.fx_params.z > 0.0);
        let softness = clamp(select(1.0, in.fx_params.w, in.fx_params.w > 0.0), 0.1, 2.0);
        let dir = vec2<f32>(cos(angle), sin(angle));
        let proj = dot(uv - vec2<f32>(0.5), dir) + 0.5;
        let sweep = fract(time_s * speed + seed) * 2.0 - 0.5;
        let dist_band = abs(proj - sweep);
        let edge_lo = band_w * max(1.0 - softness, 0.0) * 0.5;
        let edge_hi = max(band_w * max(softness, 0.5), edge_lo + 1e-3);
        let band = 1.0 - smoothstep(edge_lo, edge_hi, dist_band);
        let hilite = select(vec4<f32>(1.0, 1.0, 1.0, 0.27), c0, c0.a > 1e-4);
        let base_tint = select(vec4<f32>(hilite.rgb, 0.0), c1, c1.a > 1e-4);
        let blended = mix(base_tint, hilite, band);
        let rgb = clamp(blended.rgb * max(intensity, 1.0), vec3<f32>(0.0), vec3<f32>(max_rgb));
        let final_a = clamp(blended.a * outer_alpha * opacity * min(intensity, 1.0), 0.0, 1.0);
        if final_a <= 0.001 {
            discard;
        }
        return vec4<f32>(rgb, final_a);
    }

    // Kind 6: Animated SDF Perimeter Border-Beam.
    if kind == 6u {
        let eff_scale = max(in.fx_tsis.w, 1.0);
        let stroke_w = max(select(2.0 * eff_scale, in.fx_params.x, in.fx_params.x > 0.0), 1.0);
        let beam_frac = clamp(select(0.25, in.fx_params.y, in.fx_params.y > 0.0), 0.05, 1.0);
        let speed = select(0.5, in.fx_params.z, in.fx_params.z > 0.0);
        let glow_spread = max(select(4.0 * eff_scale, in.fx_params.w, in.fx_params.w > 0.0), 1.0);

        let ring_d = abs(box_dist + stroke_w * 0.5) - stroke_w * 0.5;
        let stroke_cov = clamp(0.5 - ring_d * aa, 0.0, 1.0);
        let halo_cov = exp(-max(ring_d, 0.0) / glow_spread) * 0.45;
        let shape_cov = max(stroke_cov, halo_cov);
        if shape_cov <= 0.001 {
            discard;
        }

        let perim_t = rrect_perimeter_t(in.local_px, half_size, in.radii_px.x);
        let head = fract(time_s * speed + seed);
        let behind = fract(head - perim_t);
        let beam_mask = select(0.0, pow(max(1.0 - behind / beam_frac, 0.0), 1.8), behind <= beam_frac);
        let head_col = select(vec4<f32>(0.38, 0.65, 0.98, 1.0), c0, c0.a > 1e-4);
        let tail_col = select(vec4<f32>(head_col.rgb, 0.0), c1, c1.a > 1e-4);
        let grad = mix(head_col, tail_col, clamp(behind / beam_frac, 0.0, 1.0));
        let rgb = clamp(grad.rgb * max(intensity, 1.0), vec3<f32>(0.0), vec3<f32>(max_rgb));
        let final_a = clamp(grad.a * beam_mask * shape_cov * opacity * min(intensity, 1.0), 0.0, 1.0);
        if final_a <= 0.001 {
            discard;
        }
        return vec4<f32>(rgb, final_a);
    }

    // Kind 7: Outer SDF Ring Glow (strictly exterior — masks out interior so child text stays crisp).
    if kind == 7u {
        let eff_scale = max(in.fx_tsis.w, 1.0);
        let glow_r = max(select(8.0 * eff_scale, in.fx_params.x, in.fx_params.x > 0.0), 1.0);
        let inner_bias = clamp(in.fx_params.y, 0.0, 0.95);
        let box_interior = clamp(0.5 - box_dist * aa, 0.0, 1.0);
        let exterior_mask = 1.0 - box_interior;
        if exterior_mask <= 0.001 || box_dist > glow_r * 3.0 {
            discard;
        }
        let d_out = max(box_dist, 0.0);
        let pulse = select(1.0, 0.8 + 0.2 * sin(time_s * in.fx_params.w * TAU + seed), in.fx_params.w > 1e-4);
        let sigma = glow_r * (0.55 - inner_bias * 0.25);
        let falloff = exp(-(d_out * d_out) / max(2.0 * sigma * sigma, 1e-4));
        let glow_col = select(vec4<f32>(0.38, 0.65, 0.98, 1.0), c0, c0.a > 1e-4);
        let rgb = clamp(glow_col.rgb * max(intensity, 1.0) * pulse, vec3<f32>(0.0), vec3<f32>(max_rgb));
        let final_a = clamp(glow_col.a * falloff * exterior_mask * opacity * min(intensity, 1.0), 0.0, 1.0);
        if final_a <= 0.001 {
            discard;
        }
        return vec4<f32>(rgb, final_a);
    }

    return vec4<f32>(0.0);
}
