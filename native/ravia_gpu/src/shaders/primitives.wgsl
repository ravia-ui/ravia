// Ravia UI single-pass instanced WGSL shader (perceptual sRGB Unorm pipeline).
// Renders analytic Gaussian SDF shadows (kind=0), rounded quads with inner hairline borders and
// analytical 2/3-stop linear/radial gradients (kind=1), 4-bin subpixel R8Unorm & premultiplied
// Rgba8Unorm glyph sprites (kind=2), rounded Rgba8Unorm images (kind=3), and SDF tap-ripples
// (kind=4) in 1 render pass, with packed hierarchical opacity (packed_colors.w[0..15]) and either
// 15-bit rigid rotation (bit 31 == 0, quantized over 32768) or full 2×2 affine shear/flip
// (bit 31 == 1, indexing FrameExtrasUniform.affines).

struct ViewportUniform {
    viewport_px: vec2<f32>,
    atlas_size_px: vec2<f32>,
    edr_flags: vec4<f32>,
};

struct ThemePaletteUniform {
    colors: array<vec4<f32>, 64>,
};

struct GpuGradientEntry {
    // x: pal0 | (pal1 << 8) | (pal2 << 16) | (kind << 24) | (stop_count << 28)
    // y: lit0, z: lit1, w: lit2
    packed_stops: vec4<u32>,
    // Linear: (dir_x, dir_y, 0, 0); Radial: (center_x, center_y, radius_x, radius_y)
    geom: vec4<f32>,
    // (pos0, pos1, pos2, 0)
    positions: vec4<f32>,
};

struct FrameExtrasUniform {
    gradients: array<GpuGradientEntry, 255>,
    affines: array<vec4<f32>, 255>,
};

struct GpuRoundedClip {
    center_half: vec4<f32>, // [cx_px, cy_px, hw_px, hh_px]
    radii_px: vec4<f32>,    // [r_tl, r_tr, r_br, r_bl]
    inv_affine: vec4<f32>,  // inverse 2x2 [inv_a, inv_b, inv_c, inv_d]
    clip_meta: vec4<u32>,   // [parent_slot (0..=63), 0, 0, 0]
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
    @location(4) params: vec4<f32>,
    @location(5) @interpolate(flat) packed_colors: vec4<u32>,
    @location(6) uv: vec2<f32>,
    @location(7) local_px: vec2<f32>,
};

const TAU: f32 = 6.283185307179586;

@vertex
fn vs_main(
    @builtin(vertex_index) vertex_idx: u32,
    inst: InstanceInput,
) -> VertexOutput {
    // Two triangles covering unit quad [0, 1]^2.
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
        // Shadow quad expansion: spread + 3 * blur around screen-offset shadow box.
        let shadow_origin = inst.rect_px.xy + inst.params.xy;
        let blur_px = max(0.0, inst.params.z);
        let spread_px = inst.params.w;
        let expand = max(0.0, spread_px) + 3.0 * blur_px + expand_px;
        quad_min = shadow_origin - vec2<f32>(expand);
        quad_max = shadow_origin + inst.rect_px.zw + vec2<f32>(expand);
        pivot = shadow_origin + inst.rect_px.zw * 0.5;
    } else if kind == 1u || kind == 3u || kind == 4u || kind == 5u || kind == 6u || kind == 7u || kind == 8u {
        // Expand SDF geometry by >= 1 physical px so fractional/rotated/sheared edges cover
        // adjacent pixel centers without clipping anti-aliasing.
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
            let rotated = vec2<f32>(
                local_px.x * c - local_px.y * s,
                local_px.x * s + local_px.y * c,
            );
            pos_px = pivot + rotated;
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
        // Compute UVs in unrotated local space before vertex rotation/shear.
        let local_t = (unrotated_px - inst.rect_px.xy) / max(inst.rect_px.zw, vec2<f32>(1e-4, 1e-4));
        out.uv = mix(inst.radii_or_uv.xy, inst.radii_or_uv.zw, local_t);
    } else {
        out.uv = mix(inst.radii_or_uv.xy, inst.radii_or_uv.zw, corner);
    }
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

fn unpack_opacity(packed_fx: u32) -> f32 {
    let inv_u16 = packed_fx & 0xFFFFu;
    return clamp(1.0 - f32(inv_u16) / 65535.0, 0.0, 1.0);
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

// Premultiplied-alpha color interpolation preventing dark fringes when fading to transparent.
fn mix_premul(a: vec4<f32>, b: vec4<f32>, t: f32) -> vec4<f32> {
    let pa = vec4<f32>(a.rgb * a.a, a.a);
    let pb = vec4<f32>(b.rgb * b.a, b.a);
    let p = mix(pa, pb, t);
    let rgb = p.rgb / max(p.a, 1e-5);
    return vec4<f32>(rgb, p.a);
}

// Analytical 2- or 3-stop CSS-compatible linear or radial gradient resolved live against `theme`.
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
        // CSS linear-gradient line projection across box `half_size`.
        let dir = g.geom.xy;
        let half_extent = abs(dir.x) * half_size.x + abs(dir.y) * half_size.y;
        t = clamp(dot(local_px, dir) / max(2.0 * half_extent, 1e-4) + 0.5, 0.0, 1.0);
    } else if g_kind == 2u {
        // Analytical radial gradient centered at normalized `g.geom.xy`.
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
            // Auto farthest-corner circle radius.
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
        } else {
            let f = clamp((t - p1) / max(p2 - p1, 1e-5), 0.0, 1.0);
            return mix_premul(c1, c2, f);
        }
    }

    let f = clamp((t - p0) / max(p1 - p0, 1e-5), 0.0, 1.0);
    return mix_premul(c0, c1, f);
}

// Asymmetric per-corner rounded box signed distance (radii = [tl, tr, br, bl]).
fn sd_rounded_box(p: vec2<f32>, half_size: vec2<f32>, radii: vec4<f32>) -> f32 {
    let r_top = select(radii.y, radii.x, p.x < 0.0);
    let r_bot = select(radii.z, radii.w, p.x < 0.0);
    let raw_r = select(r_bot, r_top, p.y < 0.0);
    let r = clamp(raw_r, 0.0, min(half_size.x, half_size.y));
    let q = abs(p) - half_size + vec2<f32>(r);
    return min(max(q.x, q.y), 0.0) + length(max(q, vec2<f32>(0.0))) - r;
}

// Fast accurate erf approximation (Abramowitz & Stegun / Winitzki) for analytic Gaussian shadows.
fn fast_erf(x: f32) -> f32 {
    let s = select(-1.0, 1.0, x >= 0.0);
    let a = 0.14001229;
    let x2 = x * x;
    let term = x2 * (1.27323954 + a * x2) / (1.0 + a * x2);
    return s * sqrt(max(0.0, 1.0 - exp(-term)));
}

// Bounded 4-deep rotated/sheared rounded-clip evaluation (`0` = no clip, 1-step fast path when unnested).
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
        let grad_len = max(
            min(length(vec2<f32>(inv.x, inv.y)), length(vec2<f32>(inv.z, inv.w))),
            1e-3,
        );
        let aa_clip = 1.0 / max(grad_len, 1e-3);
        cov = cov * clamp(0.5 - dist * aa_clip, 0.0, 1.0);
        if cov <= 0.001 {
            return 0.0;
        }
        slot = clip.clip_meta.x;
    }
    return cov;
}

// Gradient-normalized ellipse signed distance (exact constant-width AA stroke for circles & eccentric ovals).
fn sd_ellipse_norm(p: vec2<f32>, r: vec2<f32>) -> f32 {
    let safe_r = max(r, vec2<f32>(0.5));
    let k0 = length(p / safe_r);
    if k0 <= 1e-6 {
        return -min(safe_r.x, safe_r.y);
    }
    let k1 = length(p / (safe_r * safe_r));
    return k0 * (k0 - 1.0) / max(k1, 1e-6);
}

// Exact CSS Backgrounds & Borders Level 3 elliptical inner-corner SDF for per-side borders
// `b = [top, right, bottom, left]` with outward `pad` on zero-width sides (0.0 phantom bleed).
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

// Perimeter arc-length coordinate `s` around a rounded rectangle for crisp corner-wrapping dashes.
fn rrect_perimeter_pos(p: vec2<f32>, half_size: vec2<f32>, raw_r: f32) -> f32 {
    let r = clamp(raw_r, 0.0, min(half_size.x, half_size.y));
    let sx = max(half_size.x - r, 0.0);
    let sy = max(half_size.y - r, 0.0);
    let top_len = 2.0 * sx;
    let right_len = 2.0 * sy;
    let arc_len = 1.57079632679 * r;

    if abs(p.x) < sx && abs(p.y) < sy {
        let d_top = p.y + half_size.y;
        let d_bot = half_size.y - p.y;
        let d_left = p.x + half_size.x;
        let d_right = half_size.x - p.x;
        if d_top <= d_bot && d_top <= d_left && d_top <= d_right {
            return p.x + sx;
        }
        if d_right <= d_bot && d_right <= d_left {
            return top_len + arc_len + (p.y + sy);
        }
        if d_bot <= d_left {
            return top_len + 2.0 * arc_len + right_len + (sx - p.x);
        }
        return 2.0 * top_len + 3.0 * arc_len + right_len + (sy - p.y);
    }
    if p.y <= -sy && abs(p.x) <= sx {
        return p.x + sx;
    }
    if p.x > sx && p.y < -sy {
        let ang = atan2(p.y + sy, p.x - sx) + 1.57079632679;
        return top_len + clamp(ang, 0.0, 1.57079632679) * r;
    }
    if p.x >= sx && abs(p.y) <= sy {
        return top_len + arc_len + (p.y + sy);
    }
    if p.x > sx && p.y > sy {
        let ang = atan2(p.y - sy, p.x - sx);
        return top_len + arc_len + right_len + clamp(ang, 0.0, 1.57079632679) * r;
    }
    if p.y >= sy && abs(p.x) <= sx {
        return top_len + 2.0 * arc_len + right_len + (sx - p.x);
    }
    if p.x < -sx && p.y > sy {
        let ang = atan2(p.y - sy, p.x + sx) - 1.57079632679;
        return 2.0 * top_len + 2.0 * arc_len + right_len + clamp(ang, 0.0, 1.57079632679) * r;
    }
    if p.x <= -sx && abs(p.y) <= sy {
        return 2.0 * top_len + 3.0 * arc_len + right_len + (sy - p.y);
    }
    let ang = atan2(-(p.x + sx), -(p.y + sy));
    return 2.0 * top_len + 3.0 * arc_len + 2.0 * right_len + clamp(1.57079632679 - ang, 0.0, 1.57079632679) * r;
}

@fragment
fn fs_main(in: VertexOutput) -> @location(0) vec4<f32> {
    return eval_fragment(in, false);
}

@fragment
fn fs_main_premul(in: VertexOutput) -> @location(0) vec4<f32> {
    let kind = in.packed_colors.x & 0x0Fu;
    let tex_tier = (in.packed_colors.x >> 24u) & 0xFFu;
    let c = eval_fragment(in, true);
    if (kind == 3u && tex_tier == 2u) || (kind == 2u && tex_tier == 1u) {
        return c;
    }
    return vec4<f32>(c.rgb * c.a, c.a);
}

fn eval_fragment(in: VertexOutput, premul_out: bool) -> vec4<f32> {
    // Hierarchical clip rect enforcement (`OverflowMode::Clip`), including zero-area collapsed rects.
    if in.clip_rect_px.z <= in.clip_rect_px.x ||
       in.clip_rect_px.w <= in.clip_rect_px.y ||
       in.pos_px.x < in.clip_rect_px.x ||
       in.pos_px.y < in.clip_rect_px.y ||
       in.pos_px.x > in.clip_rect_px.z ||
       in.pos_px.y > in.clip_rect_px.w {
        discard;
    }

    let rclip_slot = ((in.packed_colors.x >> 4u) & 0x0Fu)
        | (((in.packed_colors.x >> 15u) & 1u) << 4u)
        | (((in.packed_colors.x >> 23u) & 1u) << 5u);
    var rclip_cov = 1.0;
    if rclip_slot != 0u {
        rclip_cov = eval_rounded_clip(rclip_slot, in.pos_px);
        if rclip_cov <= 0.001 {
            discard;
        }
    }

    let opacity = unpack_opacity(in.packed_colors.w) * rclip_cov;
    if opacity <= 0.001 {
        discard;
    }

    let kind = in.packed_colors.x & 0x0Fu;
    let primary_palette = (in.packed_colors.x >> 8u) & 0x7Fu;
    let secondary_palette = (in.packed_colors.x >> 16u) & 0x7Fu;
    let primary_color = resolve_color(primary_palette, in.packed_colors.y);

    if kind == 2u {
        // Explicit mip level 0 avoids implicit-derivative WGSL uniformity rules after `discard`
        // and skips texture fetches completely on shadow (kind=0) and quad (kind=1) fragments.
        // Evaluate optional `TextOverflow.Fade` in unrotated local space (`params = [rx0, rx1, by0, by1]`).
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

        let tex_tier = (in.packed_colors.x >> 24u) & 0xFFu;
        if tex_tier == 1u {
            // Premultiplied `Rgba8Unorm` color emoji atlas: keep premultiplied in `fs_main_premul`
            // or unpremultiply before straight-alpha blend in `fs_main`.
            let texel = textureSampleLevel(color_glyph_atlas, glyph_sampler, in.uv, 0.0);
            let scale_a = primary_color.a * opacity * fade;
            let out_alpha = texel.a * scale_a;
            if out_alpha <= 0.001 {
                discard;
            }
            if premul_out {
                return vec4<f32>(texel.rgb * scale_a, out_alpha);
            }
            let rgb = texel.rgb / max(texel.a, 1e-5);
            return vec4<f32>(rgb, out_alpha);
        }

        let glyph_cov = textureSampleLevel(glyph_atlas, glyph_sampler, in.uv, 0.0).r;
        let out_alpha = primary_color.a * glyph_cov * opacity * fade;
        if out_alpha <= 0.001 {
            discard;
        }
        return vec4<f32>(primary_color.rgb, out_alpha);
    }

    let aa = resolve_aa_scale(in.packed_colors.w);

    if kind == 3u {
        let half_size = max(in.rect_px.zw * 0.5, vec2<f32>(0.5));
        let dist = sd_rounded_box(in.local_px, half_size, in.params);
        let outer_alpha = clamp(0.5 - dist * aa, 0.0, 1.0);
        if outer_alpha <= 0.001 {
            discard;
        }

        let uv_min = min(in.radii_or_uv.xy, in.radii_or_uv.zw);
        let uv_max = max(in.radii_or_uv.xy, in.radii_or_uv.zw);
        let uv_clamped = clamp(in.uv, uv_min, uv_max);
        let tex_tier = (in.packed_colors.x >> 24u) & 0xFFu;
        var texel: vec4<f32>;
        if tex_tier == 1u || tex_tier == 2u {
            texel = textureSampleLevel(standalone_image, image_sampler, uv_clamped, 0.0);
        } else {
            texel = textureSampleLevel(image_atlas, image_sampler, uv_clamped, 0.0);
        }

        let mask_a = outer_alpha * opacity;
        let final_a = texel.a * mask_a;
        if final_a <= 0.001 {
            discard;
        }
        var rgb = texel.rgb;
        if tex_tier == 2u {
            if premul_out {
                // Keep exact premultiplied alpha for `tiny-skia` vector layers & blended compositing.
                return vec4<f32>(texel.rgb * mask_a, final_a);
            }
            // Unpremultiply premultiplied-alpha offscreen viewport textures before straight-alpha blend.
            rgb = texel.rgb / max(texel.a, 1e-5);
        }
        return vec4<f32>(rgb, final_a);
    }

    if kind == 0u {
        // Analytic Gaussian outer drop shadow using rounded-box SDF + erf falloff with an
        // analytic interior host-box cutout (matching CSS box-shadow & Flutter BoxShadow so
        // translucent BackdropFilter glass and transparent ring-* boxes never suffer interior bleed).
        let blur_px = max(0.0, in.params.z);
        let spread_px = in.params.w;
        let host_half_size = max(in.rect_px.zw * 0.5, vec2<f32>(0.5));
        let host_local_px = in.local_px + in.params.xy;
        let host_dist = sd_rounded_box(host_local_px, host_half_size, in.radii_or_uv);
        let host_interior = clamp(0.5 - host_dist * aa, 0.0, 1.0);
        let cutout_mask = 1.0 - host_interior;
        if cutout_mask <= 0.001 {
            discard;
        }

        let half_size = max(in.rect_px.zw * 0.5 + vec2<f32>(spread_px), vec2<f32>(0.5));
        let radii = max(in.radii_or_uv + vec4<f32>(spread_px), vec4<f32>(0.0));
        let dist = sd_rounded_box(in.local_px, half_size, radii);

        var shadow_alpha = 0.0;
        if blur_px <= 0.5 {
            shadow_alpha = clamp(0.5 - dist * aa, 0.0, 1.0);
        } else {
            let sigma = blur_px * 0.5;
            shadow_alpha = 0.5 * (1.0 - fast_erf(dist / (sigma * 1.41421356)));
        }

        let out_alpha = primary_color.a * clamp(shadow_alpha, 0.0, 1.0) * cutout_mask * opacity;
        if out_alpha <= 0.001 {
            discard;
        }
        return vec4<f32>(primary_color.rgb, out_alpha);
    }

    if kind == 4u {
        // Single-pass SDF Material tap-ripple clipped cleanly to the host rounded box.
        let half_size = max(in.rect_px.zw * 0.5, vec2<f32>(0.5));
        let box_dist = sd_rounded_box(in.local_px, half_size, in.radii_or_uv);
        let outer_alpha = clamp(0.5 - box_dist * aa, 0.0, 1.0);
        if outer_alpha <= 0.001 {
            discard;
        }
        let d_ripple = length(in.local_px - in.params.xy) - in.params.z;
        let feather = max(1.0, in.params.w);
        let ripple_cov = 1.0 - smoothstep(-feather, 0.5 / aa, d_ripple);
        let final_a = primary_color.a * outer_alpha * ripple_cov * opacity;
        if final_a <= 0.001 {
            discard;
        }
        return vec4<f32>(primary_color.rgb, final_a);
    }

    if kind == 5u {
        // kind == 5u: Analytic oval / ellipse / circle with optional gradient fill + constant-width AA stroke.
        let half_size = max(in.rect_px.zw * 0.5, vec2<f32>(0.5));
        let dist = sd_ellipse_norm(in.local_px, half_size);
        let outer_alpha = clamp(0.5 - dist * aa, 0.0, 1.0);
        if outer_alpha <= 0.001 {
            discard;
        }
        var oval_fill = primary_color;
        let grad_slot = (in.packed_colors.x >> 24u) & 0xFFu;
        if grad_slot != 0u {
            let grad_color = eval_gradient(grad_slot - 1u, in.local_px, half_size);
            if primary_color.a > 0.001 {
                let under_a = primary_color.a * (1.0 - grad_color.a);
                let combined_a = grad_color.a + under_a;
                let combined_rgb = (grad_color.rgb * grad_color.a + primary_color.rgb * under_a) / max(combined_a, 1e-5);
                oval_fill = vec4<f32>(combined_rgb, combined_a);
            } else {
                oval_fill = grad_color;
            }
        }
        let stroke_w = max(0.0, in.params.x);
        if stroke_w > 0.0 {
            let stroke_color = resolve_color(secondary_palette, in.packed_colors.z);
            let inner_dist = dist + stroke_w;
            let stroke_mix = clamp(0.5 + inner_dist * aa, 0.0, 1.0);
            let stroke_a = stroke_color.a * stroke_mix;
            let fill_under_a = oval_fill.a * (1.0 - stroke_a);
            let combined_a = stroke_a + fill_under_a;
            let final_a = combined_a * outer_alpha * opacity;
            if final_a <= 0.001 {
                discard;
            }
            let rgb = (stroke_color.rgb * stroke_a + oval_fill.rgb * fill_under_a) / max(combined_a, 1e-5);
            return vec4<f32>(rgb, final_a);
        }
        let final_a = oval_fill.a * outer_alpha * opacity;
        if final_a <= 0.001 {
            discard;
        }
        return vec4<f32>(oval_fill.rgb, final_a);
    }

    if kind == 6u {
        // kind == 6u: Analytic line/polyline segment with round or butt caps, optional dashes, and
        // optional start-vertex disk subtraction for translucent polyline joints.
        let a_pt = in.radii_or_uv.xy;
        let b_pt = in.radii_or_uv.zw;
        let ab = b_pt - a_pt;
        let seg_len = max(length(ab), 1e-4);
        let dir = ab / seg_len;
        let ap = in.local_px - a_pt;
        let proj = dot(ap, dir);
        let perp = abs(ap.x * dir.y - ap.y * dir.x);
        let half_w = max(in.params.x, 0.5);
        let seg_flags = (in.packed_colors.x >> 24u) & 0xFFu;
        let round_caps = (seg_flags & 1u) != 0u;
        let trim_start = (seg_flags & 2u) != 0u;

        var sd = 0.0;
        if round_caps {
            let t = clamp(proj / seg_len, 0.0, 1.0);
            sd = length(in.local_px - (a_pt + ab * t)) - half_w;
        } else {
            let cap_d = max(-proj, proj - seg_len);
            let edge_d = perp - half_w;
            sd = max(cap_d, edge_d);
        }

        if trim_start {
            let start_disk = length(in.local_px - a_pt) - half_w;
            sd = max(sd, -start_disk);
        }

        var cov = clamp(0.5 - sd * aa, 0.0, 1.0);
        let dash_len = in.params.y;
        let gap_len = in.params.z;
        if dash_len > 0.0 && gap_len > 0.0 {
            let period = dash_len + gap_len;
            let s = proj + in.params.w;
            let cycle = s - floor(s / period) * period;
            let dash_d = max(-cycle, cycle - dash_len);
            let dash_cov = clamp(0.5 - dash_d * aa, 0.0, 1.0);
            cov = cov * dash_cov;
        }

        let final_a = primary_color.a * cov * opacity;
        if final_a <= 0.001 {
            discard;
        }
        return vec4<f32>(primary_color.rgb, final_a);
    }

    if kind == 7u {
        // kind == 7u: Analytic dashed rounded-rectangle outline with exact perimeter arc-length dashes.
        let half_size = max(in.rect_px.zw * 0.5, vec2<f32>(0.5));
        let stroke_w = max(in.params.x, 1.0);
        let dist = sd_rounded_box(in.local_px, half_size, in.radii_or_uv);
        let ring_d = abs(dist + stroke_w * 0.5) - stroke_w * 0.5;
        var cov = clamp(0.5 - ring_d * aa, 0.0, 1.0);
        if cov <= 0.001 {
            discard;
        }

        let dash_len = in.params.y;
        let gap_len = in.params.z;
        if dash_len > 0.0 && gap_len > 0.0 {
            let period = dash_len + gap_len;
            let s = rrect_perimeter_pos(in.local_px, half_size, in.radii_or_uv.x) + in.params.w;
            let cycle = s - floor(s / period) * period;
            let dash_d = max(-cycle, cycle - dash_len);
            cov = cov * clamp(0.5 - dash_d * aa, 0.0, 1.0);
        }

        let final_a = primary_color.a * cov * opacity;
        if final_a <= 0.001 {
            discard;
        }
        return vec4<f32>(primary_color.rgb, final_a);
    }

    if kind == 8u {
        // kind == 8u: Analytic Gaussian inner shadow clipped strictly inside the border-inset
        // rounded box (`params = [offset_x_px, offset_y_px, blur_px, spread_px]`).
        let half_size = max(in.rect_px.zw * 0.5, vec2<f32>(0.5));
        let outer_dist = sd_rounded_box(in.local_px, half_size, in.radii_or_uv);
        let outer_alpha = clamp(0.5 - outer_dist * aa, 0.0, 1.0);
        if outer_alpha <= 0.001 {
            discard;
        }

        let blur_px = max(0.0, in.params.z);
        let spread_px = in.params.w;
        let inner_half = max(half_size - vec2<f32>(spread_px), vec2<f32>(0.0));
        let inner_radii = max(in.radii_or_uv - vec4<f32>(spread_px), vec4<f32>(0.0));
        let inner_dist = sd_rounded_box(in.local_px - in.params.xy, inner_half, inner_radii);

        var shadow_alpha = 0.0;
        if blur_px <= 0.5 {
            shadow_alpha = clamp(0.5 + inner_dist * aa, 0.0, 1.0);
        } else {
            let sigma = blur_px * 0.5;
            shadow_alpha = 0.5 * (1.0 + fast_erf(inner_dist / (sigma * 1.41421356)));
        }

        let out_alpha = primary_color.a * clamp(shadow_alpha, 0.0, 1.0) * outer_alpha * opacity;
        if out_alpha <= 0.001 {
            discard;
        }
        return vec4<f32>(primary_color.rgb, out_alpha);
    }

    // kind == 1u: Rounded SDF quad with optional analytical gradient (composited Porter-Duff
    // source-over `Style.Background`) and optional anti-aliased inner hairline border.
    let half_size = max(in.rect_px.zw * 0.5, vec2<f32>(0.5));
    let dist = sd_rounded_box(in.local_px, half_size, in.radii_or_uv);
    let outer_alpha = clamp(0.5 - dist * aa, 0.0, 1.0);
    if outer_alpha <= 0.001 {
        discard;
    }

    var fill_color = primary_color;
    let grad_slot = (in.packed_colors.x >> 24u) & 0xFFu;
    if grad_slot != 0u {
        let grad_color = eval_gradient(grad_slot - 1u, in.local_px, half_size);
        if primary_color.a > 0.001 {
            let under_a = primary_color.a * (1.0 - grad_color.a);
            let combined_a = grad_color.a + under_a;
            let combined_rgb = (grad_color.rgb * grad_color.a + primary_color.rgb * under_a) / max(combined_a, 1e-5);
            fill_color = vec4<f32>(combined_rgb, combined_a);
        } else {
            fill_color = grad_color;
        }
    }

    let b = max(in.params, vec4<f32>(0.0));
    let max_b = max(max(b.x, b.y), max(b.z, b.w));
    if max_b > 0.0 {
        let border_color = resolve_color(secondary_palette, in.packed_colors.z);
        var border_mix = 0.0;
        if b.x == b.y && b.y == b.z && b.z == b.w {
            let inner_dist = dist + b.x;
            border_mix = clamp(0.5 + inner_dist * aa, 0.0, 1.0);
        } else {
            let inner_dist = sd_asymmetric_border_inner_dist(
                in.local_px,
                half_size,
                in.radii_or_uv,
                b,
                aa,
            );
            border_mix = min(
                clamp(0.5 + inner_dist * aa, 0.0, 1.0),
                clamp((inner_dist - dist) * aa, 0.0, 1.0),
            );
        }
        // Porter-Duff source-over: composite border over quad fill so translucent or zero-alpha
        // borders never punch transparent holes through opaque card/badge backgrounds.
        let border_a = border_color.a * border_mix;
        let bg_under_a = fill_color.a * (1.0 - border_a);
        let combined_a = border_a + bg_under_a;
        let final_a = combined_a * outer_alpha * opacity;
        if final_a <= 0.001 {
            discard;
        }
        let rgb = (border_color.rgb * border_a + fill_color.rgb * bg_under_a) / max(combined_a, 1e-5);
        return vec4<f32>(rgb, final_a);
    }

    let final_a = fill_color.a * outer_alpha * opacity;
    if final_a <= 0.001 {
        discard;
    }
    return vec4<f32>(fill_color.rgb, final_a);
}
