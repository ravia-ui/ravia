// Ravia UI Phase-2 WebGPU Single-Pass Instanced WGSL Shader
// Exact 80-byte InstanceInput ABI and 10-binding layout parity with native/ravia_native/src/shaders/primitives.wgsl.
// Pipeline target: non-srgb preferred canvas format + straight-alpha blend (src-alpha / one-minus-src-alpha).

struct ViewportUniform {
    viewport_px: vec2<f32>,
    atlas_size_px: vec2<f32>,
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

@group(0) @binding(2)
var glyph_atlas: texture_2d<f32>;

@group(0) @binding(3)
var glyph_sampler: sampler;

@group(0) @binding(4)
var image_atlas: texture_2d<f32>;

@group(0) @binding(5)
var image_sampler: sampler;

@group(0) @binding(6)
var color_glyph_atlas: texture_2d<f32>;

@group(0) @binding(7)
var<uniform> frame_extras: FrameExtrasUniform;

@group(0) @binding(8)
var<uniform> canvas_clips: CanvasClipUniform;

@group(1) @binding(0)
var standalone_image: texture_2d<f32>;

struct InstanceInput {
    @location(0) rect_px: vec4<f32>,
    @location(1) radii_or_uv: vec4<f32>,
    @location(2) clip_rect_px: vec4<f32>,
    @location(3) params: vec4<f32>,
    @location(4) packed_colors: vec4<u32>,
};

struct VertexOutput {
    @builtin(position) clip_position: vec4<f32>,
    @location(0) pos_px: vec2<f32>,
    @location(1) rect_px: vec4<f32>,
    @location(2) radii_or_uv: vec4<f32>,
    @location(3) clip_rect_px: vec4<f32>,
    @location(4) @interpolate(flat) params: vec4<f32>,
    @location(5) @interpolate(flat) packed_colors: vec4<u32>,
    @location(6) uv: vec2<f32>,
    @location(7) local_px: vec2<f32>,
};

const TAU: f32 = 6.283185307179586;

@vertex
fn vs_main(@builtin(vertex_index) vertex_idx: u32, inst: InstanceInput) -> VertexOutput {
    var corner = vec2<f32>(0.0, 0.0);
    switch vertex_idx {
        case 0u: { corner = vec2<f32>(0.0, 0.0); }
        case 1u: { corner = vec2<f32>(1.0, 0.0); }
        case 2u: { corner = vec2<f32>(0.0, 1.0); }
        case 3u: { corner = vec2<f32>(0.0, 1.0); }
        case 4u: { corner = vec2<f32>(1.0, 0.0); }
        default: { corner = vec2<f32>(1.0, 1.0); }
    }

    let is_affine = (inst.packed_colors.w & 0x80000000u) != 0u;
    var expand_px = 1.0;
    var affine_m = vec4<f32>(1.0, 0.0, 0.0, 1.0);
    if is_affine {
        let raw_slot = (inst.packed_colors.w >> 16u) & 0x7FFFu;
        let slot = min(max(raw_slot, 1u) - 1u, 254u);
        affine_m = frame_extras.affines[slot];
        let aa_min = min(
            length(vec2<f32>(affine_m.x, affine_m.z)),
            length(vec2<f32>(affine_m.y, affine_m.w)),
        );
        expand_px = max(1.0, 1.0 / max(aa_min, 1e-3));
    }

    let kind = inst.packed_colors.x & 0x0Fu;
    var quad_min = inst.rect_px.xy;
    var quad_max = inst.rect_px.xy + inst.rect_px.zw;
    var pivot = inst.rect_px.xy + inst.rect_px.zw * 0.5;

    if kind == 0u {
        let shadow_origin = inst.rect_px.xy + inst.params.xy;
        let blur_px = max(0.0, inst.params.z);
        let spread_px = inst.params.w;
        let expand = max(0.0, spread_px) + 3.0 * blur_px + expand_px;
        quad_min = shadow_origin - vec2<f32>(expand);
        quad_max = shadow_origin + inst.rect_px.zw + vec2<f32>(expand);
        pivot = shadow_origin + inst.rect_px.zw * 0.5;
    } else if kind == 1u || kind == 3u || kind == 8u || kind == 9u {
        quad_min = quad_min - vec2<f32>(expand_px);
        quad_max = quad_max + vec2<f32>(expand_px);
    }

    let unrotated_px = mix(quad_min, quad_max, corner);
    let local_px = unrotated_px - pivot;
    var pos_px = unrotated_px;

    if is_affine {
        let transformed = vec2<f32>(
            affine_m.x * local_px.x + affine_m.y * local_px.y,
            affine_m.z * local_px.x + affine_m.w * local_px.y,
        );
        pos_px = pivot + transformed;
    } else {
        let rot_u15 = (inst.packed_colors.w >> 16u) & 0x7FFFu;
        if rot_u15 != 0u {
            let angle = f32(rot_u15) * (TAU / 32768.0);
            let c = cos(angle);
            let s = sin(angle);
            pos_px = pivot + vec2<f32>(local_px.x * c - local_px.y * s, local_px.x * s + local_px.y * c);
        }
    }

    let safe_vp = max(viewport.viewport_px, vec2<f32>(1.0, 1.0));
    let ndc_x = (pos_px.x / safe_vp.x) * 2.0 - 1.0;
    let ndc_y = 1.0 - (pos_px.y / safe_vp.y) * 2.0;

    var out: VertexOutput;
    out.clip_position = vec4<f32>(ndc_x, ndc_y, 0.0, 1.0);
    out.pos_px = pos_px;
    out.rect_px = inst.rect_px;
    out.radii_or_uv = inst.radii_or_uv;
    out.clip_rect_px = inst.clip_rect_px;
    out.params = inst.params;
    out.packed_colors = inst.packed_colors;
    out.local_px = local_px;
    if kind == 3u {
        let local_t = (unrotated_px - inst.rect_px.xy) / max(inst.rect_px.zw, vec2<f32>(1e-4, 1e-4));
        out.uv = mix(inst.radii_or_uv.xy, inst.radii_or_uv.zw, local_t);
    } else {
        out.uv = mix(inst.radii_or_uv.xy, inst.radii_or_uv.zw, corner);
    }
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

fn resolve_aa_scale(packed_fx: u32) -> f32 {
    if (packed_fx & 0x80000000u) != 0u {
        let raw_slot = (packed_fx >> 16u) & 0x7FFFu;
        let slot = min(max(raw_slot, 1u) - 1u, 254u);
        let m = frame_extras.affines[slot];
        return max(
            min(
                length(vec2<f32>(m.x, m.z)),
                length(vec2<f32>(m.y, m.w)),
            ),
            1e-3,
        );
    }
    return 1.0;
}

fn mix_premul(a: vec4<f32>, b: vec4<f32>, t: f32) -> vec4<f32> {
    let pa = vec4<f32>(a.rgb * a.a, a.a);
    let pb = vec4<f32>(b.rgb * b.a, b.a);
    let p = mix(pa, pb, t);
    let rgb = p.rgb / max(p.a, 1e-5);
    return vec4<f32>(rgb, p.a);
}

fn eval_gradient(slot_idx: u32, local_px: vec2<f32>, half_size: vec2<f32>) -> vec4<f32> {
    let g = frame_extras.gradients[min(slot_idx, 254u)];
    let g_meta = g.packed_stops.x;
    let pal0 = g_meta & 0xFFu;
    let pal1 = (g_meta >> 8u) & 0xFFu;
    let pal2 = (g_meta >> 16u) & 0xFFu;
    let g_kind = (g_meta >> 24u) & 0x0Fu;
    let stop_count = (g_meta >> 28u) & 0x0Fu;

    let c0 = resolve_color(pal0, g.packed_stops.y);
    let c1 = resolve_color(pal1, g.packed_stops.z);

    var t = 0.0;
    if g_kind == 1u {
        let dir = g.geom.xy;
        let half_extent = abs(dir.x) * half_size.x + abs(dir.y) * half_size.y;
        t = clamp(dot(local_px, dir) / max(2.0 * half_extent, 1e-4) + 0.5, 0.0, 1.0);
    } else if g_kind == 2u {
        let size = max(half_size * 2.0, vec2<f32>(1e-4));
        let uv_local = (local_px / size) + vec2<f32>(0.5);
        let center = g.geom.xy;
        let delta_px = (uv_local - center) * size;
        var rx = 0.0;
        var ry = 0.0;
        if g.geom.z > 0.0 {
            rx = g.geom.z * size.x;
            ry = select(g.geom.z * size.y, g.geom.w * size.y, g.geom.w > 0.0);
        } else {
            let far = max(center, vec2<f32>(1.0) - center) * size;
            let r = max(length(far), 1e-4);
            rx = r;
            ry = r;
        }
        t = clamp(length(delta_px / max(vec2<f32>(rx, ry), vec2<f32>(1e-4))), 0.0, 1.0);
    }

    let p0 = g.positions.x;
    let p1 = g.positions.y;
    if stop_count == 3u {
        let c2 = resolve_color(pal2, g.packed_stops.w);
        let p2 = g.positions.z;
        if t <= p1 {
            let f = clamp((t - p0) / max(p1 - p0, 1e-5), 0.0, 1.0);
            return mix_premul(c0, c1, f);
        }
        let f = clamp((t - p1) / max(p2 - p1, 1e-5), 0.0, 1.0);
        return mix_premul(c1, c2, f);
    }

    let f = clamp((t - p0) / max(p1 - p0, 1e-5), 0.0, 1.0);
    return mix_premul(c0, c1, f);
}

fn sdf_rounded_box(p: vec2<f32>, half_size: vec2<f32>, radii: vec4<f32>) -> f32 {
    let raw_r = select(
        select(radii.w, radii.x, p.y < 0.0),
        select(radii.z, radii.y, p.y < 0.0),
        p.x > 0.0,
    );
    let r = clamp(raw_r, 0.0, min(half_size.x, half_size.y));
    let q = abs(p) - half_size + vec2<f32>(r);
    return min(max(q.x, q.y), 0.0) + length(max(q, vec2<f32>(0.0))) - r;
}

fn fast_erf(x: f32) -> f32 {
    let s = select(-1.0, 1.0, x >= 0.0);
    let a = 0.14001229;
    let x2 = x * x;
    let term = x2 * (1.27323954 + a * x2) / (1.0 + a * x2);
    return s * sqrt(max(0.0, 1.0 - exp(-term)));
}

fn sd_ellipse_norm(p: vec2<f32>, r: vec2<f32>) -> f32 {
    let safe_r = max(r, vec2<f32>(0.5));
    let k0 = length(p / safe_r);
    if k0 <= 1e-6 {
        return -min(safe_r.x, safe_r.y);
    }
    let k1 = length(p / (safe_r * safe_r));
    return k0 * (k0 - 1.0) / max(k1, 1e-6);
}

fn sd_asymmetric_border_inner_dist(
    p: vec2<f32>,
    half_size: vec2<f32>,
    radii: vec4<f32>,
    b: vec4<f32>,
    aa: f32,
) -> f32 {
    let pad = 4.0 / max(aa, 1e-3) + 2.0;
    let in_top = select(-half_size.y - pad, -half_size.y + b.x, b.x > 0.0);
    let in_right = select(half_size.x + pad, half_size.x - b.y, b.y > 0.0);
    let in_bot = select(half_size.y + pad, half_size.y - b.z, b.z > 0.0);
    let in_left = select(-half_size.x - pad, -half_size.x + b.w, b.w > 0.0);

    if in_left >= in_right || in_top >= in_bot {
        return 1e4;
    }

    let in_center = vec2<f32>((in_left + in_right) * 0.5, (in_top + in_bot) * 0.5);
    let in_half = vec2<f32>((in_right - in_left) * 0.5, (in_bot - in_top) * 0.5);
    let rq = abs(p - in_center) - in_half;
    let rect_inner_dist = min(max(rq.x, rq.y), 0.0) + length(max(rq, vec2<f32>(0.0)));

    let is_left = p.x < 0.0;
    let is_top = p.y < 0.0;
    let r_top = select(radii.y, radii.x, is_left);
    let r_bot = select(radii.z, radii.w, is_left);
    let raw_r = select(r_bot, r_top, is_top);
    let r = clamp(raw_r, 0.0, min(half_size.x, half_size.y));
    let b_h = select(b.y, b.w, is_left);
    let b_v = select(b.z, b.x, is_top);

    let q = abs(p) - (half_size - vec2<f32>(r));
    if q.x > 0.0 && q.y > 0.0 && (b_h > 0.0 || b_v > 0.0) && (r - b_h) >= 0.5 && (r - b_v) >= 0.5 {
        let ell_dist = sd_ellipse_norm(q, vec2<f32>(r - b_h, r - b_v));
        return max(ell_dist, rect_inner_dist);
    }

    return rect_inner_dist;
}

fn eval_rounded_clip(rclip_slot: u32, pos_px: vec2<f32>) -> f32 {
    var slot = rclip_slot;
    var cov = 1.0;
    for (var depth: u32 = 0u; depth < 4u; depth = depth + 1u) {
        if slot == 0u || slot > 63u {
            break;
        }
        let rc = canvas_clips.clips[slot - 1u];
        let d = pos_px - rc.center_half.xy;
        let inv = rc.inv_affine;
        let local = vec2<f32>(inv.x * d.x + inv.y * d.y, inv.z * d.x + inv.w * d.y);
        let half_sz = max(rc.center_half.zw, vec2<f32>(0.5));
        let dist = sdf_rounded_box(local, half_sz, rc.radii_px);
        let grad_len = max(
            min(length(vec2<f32>(inv.x, inv.y)), length(vec2<f32>(inv.z, inv.w))),
            1e-3,
        );
        let aa_clip = 1.0 / max(grad_len, 1e-3);
        cov = cov * clamp(0.5 - dist * aa_clip, 0.0, 1.0);
        if cov <= 0.001 {
            return 0.0;
        }
        slot = rc.clip_meta.x;
    }
    return cov;
}

@fragment
fn fs_main(in: VertexOutput) -> @location(0) vec4<f32> {
    if in.clip_rect_px.z <= 0.0 || in.clip_rect_px.w <= 0.0 ||
       in.pos_px.x < in.clip_rect_px.x || in.pos_px.y < in.clip_rect_px.y ||
       in.pos_px.x > in.clip_rect_px.x + in.clip_rect_px.z ||
       in.pos_px.y > in.clip_rect_px.y + in.clip_rect_px.w {
        discard;
    }

    let kind = in.packed_colors.x & 0x0Fu;
    let packed_rclip = ((in.packed_colors.x >> 4u) & 0x0Fu)
        | (((in.packed_colors.x >> 15u) & 1u) << 4u)
        | (((in.packed_colors.x >> 23u) & 1u) << 5u);
    let legacy_rclip = select(0u, u32(round(in.params.w)), packed_rclip == 0u && kind == 1u);
    let clip_slot = select(legacy_rclip, packed_rclip, packed_rclip != 0u);

    var rclip_cov = 1.0;
    if clip_slot != 0u {
        rclip_cov = eval_rounded_clip(clip_slot, in.pos_px);
        if rclip_cov <= 0.001 {
            discard;
        }
    }

    let opacity = clamp(1.0 - f32(in.packed_colors.w & 0xFFFFu) / 65535.0, 0.0, 1.0) * rclip_cov;
    if opacity <= 0.001 {
        discard;
    }

    let fill_pal = (in.packed_colors.x >> 8u) & 0x7Fu;
    let border_pal = (in.packed_colors.x >> 16u) & 0x7Fu;
    let tier_or_grad = (in.packed_colors.x >> 24u) & 0xFFu;

    if kind == 2u {
        let unrotated_px = in.rect_px.xy + in.rect_px.zw * 0.5 + in.local_px;
        var fade = 1.0;
        if in.params.y > in.params.x {
            fade = fade * clamp((in.params.y - unrotated_px.x) / (in.params.y - in.params.x), 0.0, 1.0);
        } else if in.params.x > in.params.y {
            fade = fade * clamp((unrotated_px.x - in.params.y) / (in.params.x - in.params.y), 0.0, 1.0);
        }
        if in.params.w > in.params.z {
            fade = fade * clamp((in.params.w - unrotated_px.y) / (in.params.w - in.params.z), 0.0, 1.0);
        }
        if fade <= 0.001 {
            discard;
        }

        let text_col = resolve_color(fill_pal, in.packed_colors.y);
        if tier_or_grad == 1u {
            let texel = textureSampleLevel(color_glyph_atlas, glyph_sampler, in.uv, 0.0);
            let out_a = texel.a * text_col.a * opacity * fade;
            if out_a <= 0.001 {
                discard;
            }
            let rgb = texel.rgb / max(texel.a, 1e-5);
            return vec4<f32>(rgb, out_a);
        }

        let glyph_cov = textureSampleLevel(glyph_atlas, glyph_sampler, in.uv, 0.0).r;
        let out_a = text_col.a * glyph_cov * opacity * fade;
        if out_a <= 0.001 {
            discard;
        }
        return vec4<f32>(text_col.rgb, out_a);
    }

    let aa = resolve_aa_scale(in.packed_colors.w);
    let half_size = max(in.rect_px.zw * 0.5, vec2<f32>(0.5));

    if kind == 3u {
        let d = sdf_rounded_box(in.local_px, half_size, in.params);
        let outer_aa = clamp(0.5 - d * aa, 0.0, 1.0);
        if outer_aa <= 0.001 {
            discard;
        }
        let uv_min = min(in.radii_or_uv.xy, in.radii_or_uv.zw);
        let uv_max = max(in.radii_or_uv.xy, in.radii_or_uv.zw);
        let uv_clamped = clamp(in.uv, uv_min, uv_max);
        var texel: vec4<f32>;
        if tier_or_grad == 1u || tier_or_grad == 2u {
            texel = textureSampleLevel(standalone_image, image_sampler, uv_clamped, 0.0);
        } else {
            texel = textureSampleLevel(image_atlas, image_sampler, uv_clamped, 0.0);
        }
        let final_a = texel.a * outer_aa * opacity;
        if final_a <= 0.001 {
            discard;
        }
        var rgb = texel.rgb;
        if tier_or_grad == 2u {
            rgb = texel.rgb / max(texel.a, 1e-5);
        }
        return vec4<f32>(rgb, final_a);
    }

    if kind == 0u {
        let shadow_col = resolve_color(fill_pal, in.packed_colors.y);
        let blur_px = max(0.0, in.params.z);
        let spread_px = in.params.w;
        let host_local = in.local_px + in.params.xy;
        let host_d = sdf_rounded_box(host_local, half_size, in.radii_or_uv);
        let cutout_mask = 1.0 - clamp(0.5 - host_d * aa, 0.0, 1.0);
        if cutout_mask <= 0.001 {
            discard;
        }
        let sh_half = max(half_size + vec2<f32>(spread_px), vec2<f32>(0.5));
        let sh_radii = max(in.radii_or_uv + vec4<f32>(spread_px), vec4<f32>(0.0));
        let dist = sdf_rounded_box(in.local_px, sh_half, sh_radii);
        var sh_alpha = 0.0;
        if blur_px <= 0.5 {
            sh_alpha = clamp(0.5 - dist * aa, 0.0, 1.0);
        } else {
            let sigma = blur_px * 0.5;
            sh_alpha = 0.5 * (1.0 - fast_erf(dist / (sigma * 1.41421356)));
        }
        let out_a = shadow_col.a * clamp(sh_alpha, 0.0, 1.0) * cutout_mask * opacity;
        if out_a <= 0.001 {
            discard;
        }
        return vec4<f32>(shadow_col.rgb, out_a);
    }

    if kind == 9u {
        // kind == 9u: Analytic Gaussian inner shadow clipped strictly inside the border-inset
        // rounded box (`params = [offset_x_px, offset_y_px, blur_px, spread_px]`).
        let shadow_col = resolve_color(fill_pal, in.packed_colors.y);
        let outer_dist = sdf_rounded_box(in.local_px, half_size, in.radii_or_uv);
        let outer_alpha = clamp(0.5 - outer_dist * aa, 0.0, 1.0);
        if outer_alpha <= 0.001 {
            discard;
        }

        let blur_px = max(0.0, in.params.z);
        let spread_px = in.params.w;
        let inner_half = max(half_size - vec2<f32>(spread_px), vec2<f32>(0.0));
        let inner_radii = max(in.radii_or_uv - vec4<f32>(spread_px), vec4<f32>(0.0));
        let inner_dist = sdf_rounded_box(in.local_px - in.params.xy, inner_half, inner_radii);

        var sh_alpha = 0.0;
        if blur_px <= 0.5 {
            sh_alpha = clamp(0.5 + inner_dist * aa, 0.0, 1.0);
        } else {
            let sigma = blur_px * 0.5;
            sh_alpha = 0.5 * (1.0 + fast_erf(inner_dist / (sigma * 1.41421356)));
        }

        let out_a = shadow_col.a * clamp(sh_alpha, 0.0, 1.0) * outer_alpha * opacity;
        if out_a <= 0.001 {
            discard;
        }
        return vec4<f32>(shadow_col.rgb, out_a);
    }

    let dist = sdf_rounded_box(in.local_px, half_size, in.radii_or_uv);
    let outer_aa = clamp(0.5 - dist * aa, 0.0, 1.0);
    if outer_aa <= 0.001 {
        discard;
    }

    let primary_col = resolve_color(fill_pal, in.packed_colors.y);
    var fill_col = primary_col;
    if tier_or_grad > 0u {
        let grad_col = eval_gradient(tier_or_grad - 1u, in.local_px, half_size);
        if primary_col.a > 0.001 {
            let under_a = primary_col.a * (1.0 - grad_col.a);
            let combined_a = grad_col.a + under_a;
            let combined_rgb = (grad_col.rgb * grad_col.a + primary_col.rgb * under_a) / max(combined_a, 1e-5);
            fill_col = vec4<f32>(combined_rgb, combined_a);
        } else {
            fill_col = grad_col;
        }
    }

    var b = vec4<f32>(max(in.params.x, 0.0));
    if kind == 8u {
        b = max(in.params, vec4<f32>(0.0));
    }
    let max_b = max(max(b.x, b.y), max(b.z, b.w));
    if max_b > 0.0 {
        let border_col = resolve_color(border_pal, in.packed_colors.z);
        var border_mix = 0.0;
        if kind != 8u || (b.x == b.y && b.y == b.z && b.z == b.w) {
            let inner_d = dist + b.x;
            border_mix = clamp(0.5 + inner_d * aa, 0.0, 1.0);
        } else {
            let inner_d = sd_asymmetric_border_inner_dist(in.local_px, half_size, in.radii_or_uv, b, aa);
            border_mix = min(
                clamp(0.5 + inner_d * aa, 0.0, 1.0),
                clamp((inner_d - dist) * aa, 0.0, 1.0),
            );
        }
        let border_a = border_col.a * border_mix;
        let bg_under_a = fill_col.a * (1.0 - border_a);
        let combined_a = border_a + bg_under_a;
        let final_a = combined_a * outer_aa * opacity;
        if final_a <= 0.001 {
            discard;
        }
        let rgb = (border_col.rgb * border_a + fill_col.rgb * bg_under_a) / max(combined_a, 1e-5);
        return vec4<f32>(rgb, final_a);
    }

    let final_a = fill_col.a * outer_aa * opacity;
    if final_a <= 0.001 {
        discard;
    }
    return vec4<f32>(fill_col.rgb, final_a);
}
