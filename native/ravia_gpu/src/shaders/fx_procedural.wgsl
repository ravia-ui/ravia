// Ravia UI M13 Tier-2 instanced procedural WGSL shader library (clean-room Apache-2.0):
// Lazily compiled only when at least one `FX_KIND_LIQUID_METAL..=FX_KIND_SPARKLES` (16..=28)
// descriptor is emitted (`0 B` VRAM & `0` compile time on non-FX apps).
// Deterministic `(time_seconds, seed)`, `O(1)` live `ThemePalette`, shares `@group(0)`.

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

    let quad_min = inst.rect_px.xy - vec2<f32>(expand_px);
    let quad_max = inst.rect_px.xy + inst.rect_px.zw + vec2<f32>(expand_px);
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
    var out: VsOut;
    out.clip_position = vec4<f32>((pos_px.x / safe_vp.x) * 2.0 - 1.0, 1.0 - (pos_px.y / safe_vp.y) * 2.0, 0.0, 1.0);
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

fn col_or(c: vec4<f32>, fallback: vec4<f32>) -> vec4<f32> {
    return select(fallback, c, c.a > 1e-4);
}

fn nz(v: f32, def_val: f32) -> f32 {
    return select(def_val, v, abs(v) > 1e-4);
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

fn hash21(p: vec2<f32>, seed: f32) -> f32 {
    let q = fract((p + vec2<f32>(seed * 13.7, seed * 29.3)) * vec2<f32>(123.34, 456.21));
    let d = q + dot(q, q + vec2<f32>(45.32));
    return fract(d.x * d.y);
}

fn hash22(p: vec2<f32>, seed: f32) -> vec2<f32> {
    let a = hash21(p, seed);
    let b = hash21(p + vec2<f32>(19.19, 73.73), seed + 7.13);
    return vec2<f32>(a, b);
}

fn vnoise(p: vec2<f32>, seed: f32) -> f32 {
    let i = floor(p);
    let f = fract(p);
    let u = f * f * (3.0 - 2.0 * f);
    let a = hash21(i, seed);
    let b = hash21(i + vec2<f32>(1.0, 0.0), seed);
    let c = hash21(i + vec2<f32>(0.0, 1.0), seed);
    let d = hash21(i + vec2<f32>(1.0, 1.0), seed);
    return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
}

fn fbm(p: vec2<f32>, seed: f32) -> f32 {
    var val = 0.0;
    var amp = 0.5;
    var q = p;
    for (var i = 0u; i < 4u; i = i + 1u) {
        val += amp * vnoise(q, seed + f32(i) * 3.17);
        q = vec2<f32>(q.x * 1.6 - q.y * 1.2, q.x * 1.2 + q.y * 1.6) + vec2<f32>(4.1, 2.7);
        amp *= 0.5;
    }
    return val;
}

fn eval_liquid_metal(uv: vec2<f32>, t: f32, seed: f32, p: vec4<f32>, c0: vec4<f32>, c1: vec4<f32>, c2: vec4<f32>) -> vec4<f32> {
    let scale = nz(p.x, 2.0);
    let spd = nz(p.y, 1.0);
    let dist = nz(p.z, 0.6);
    let metal = clamp(nz(p.w, 0.85), 0.0, 1.0);
    let q = uv * scale + vec2<f32>(t * spd * 0.25, -t * spd * 0.18);
    let w1 = fbm(q, seed);
    let w2 = fbm(q + vec2<f32>(w1 * dist * 2.4, -w1 * dist * 1.9), seed + 5.0);
    let ridge = pow(clamp(1.0 - abs(w2 * 2.0 - 1.0), 0.0, 1.0), 3.0);
    let base = col_or(c0, vec4<f32>(0.42, 0.48, 0.56, 1.0));
    let spec = col_or(c1, vec4<f32>(0.94, 0.97, 1.0, 1.0));
    let shad = col_or(c2, vec4<f32>(0.09, 0.12, 0.18, 1.0));
    let rgb = mix(mix(shad.rgb, base.rgb, smoothstep(0.15, 0.75, w2)), spec.rgb, ridge * metal);
    return vec4<f32>(rgb, base.a);
}

fn eval_aurora(uv: vec2<f32>, t: f32, seed: f32, p: vec4<f32>, c0: vec4<f32>, c1: vec4<f32>, c2: vec4<f32>, c3: vec4<f32>) -> vec4<f32> {
    let cscale = nz(p.x, 1.8);
    let spd = nz(p.y, 0.6);
    let band_h = clamp(nz(p.z, 0.5), 0.1, 1.0);
    let turb = nz(p.w, 0.5);
    let bg = col_or(c0, vec4<f32>(0.04, 0.07, 0.14, 1.0));
    let b1 = col_or(c1, vec4<f32>(0.18, 0.92, 0.68, 1.0));
    let b2 = col_or(c2, vec4<f32>(0.36, 0.56, 0.98, 1.0));
    let b3 = col_or(c3, vec4<f32>(0.84, 0.34, 0.88, 1.0));

    // Smooth sweeping diagonal northern-lights silk ribbons with crisp lower glow edge
    // and ethereal upward veil fade (no blocky vertical columns).
    let flow = fbm(vec2<f32>(uv.x * 1.4 * cscale + t * spd * 0.10, uv.y * 0.9 - t * spd * 0.06), seed);
    let curve1 = 0.56 - 0.24 * (uv.x - 0.5)
        + 0.11 * sin(uv.x * 2.6 * cscale + t * spd * 0.6 + flow * turb * 2.2);
    let curve2 = 0.68 - 0.16 * (uv.x - 0.5)
        + 0.10 * cos(uv.x * 2.1 * cscale - t * spd * 0.45 + flow * turb * 1.9);

    // Asymmetric vertical profile: tighter luminous underside (`uv.y > curve`), softer upward veil (`uv.y < curve`).
    let off1 = uv.y - curve1;
    let w1 = select(band_h * 0.58, band_h * 0.16, off1 > 0.0);
    let ribbon1 = exp(-((off1 / max(w1, 0.04)) * (off1 / max(w1, 0.04))));

    let off2 = uv.y - curve2;
    let w2 = select(band_h * 0.66, band_h * 0.22, off2 > 0.0);
    let ribbon2 = exp(-((off2 / max(w2, 0.04)) * (off2 / max(w2, 0.04))));

    let silk = 0.78 + 0.22 * fbm(vec2<f32>(uv.x * 2.8 * cscale - t * spd * 0.12, uv.y * 1.5), seed + 2.3);
    let sky = bg.rgb * mix(0.78, 1.18, uv.y);
    let col1 = mix(b1.rgb, b2.rgb, smoothstep(0.05, 0.95, uv.x));
    let col2 = mix(b2.rgb, b3.rgb, smoothstep(0.10, 0.90, 1.0 - uv.x));
    // Subtle luminous rim right along the lower fold of the primary curtain.
    let core1 = exp(-((off1 / max(band_h * 0.08, 0.025)) * (off1 / max(band_h * 0.08, 0.025)))) * 0.28;
    let curtain = col1 * (ribbon1 * 0.62 + core1) + col2 * (ribbon2 * 0.48);
    let alpha = max(bg.a, clamp((ribbon1 + ribbon2) * 0.8, 0.0, 1.0));
    return vec4<f32>(sky + curtain * silk, alpha);
}

fn eval_metaballs(uv: vec2<f32>, t: f32, seed: f32, p: vec4<f32>, c0: vec4<f32>, c1: vec4<f32>, c2: vec4<f32>) -> vec4<f32> {
    let count = clamp(u32(max(nz(p.x, 5.0), 0.0) + 0.5), 2u, 8u);
    let spd = nz(p.y, 0.8);
    let rad = nz(p.z, 0.22);
    let thresh = max(nz(p.w, 1.0), 0.05);
    var field = 0.0;
    var tint_sum = 0.0;
    for (var i = 0u; i < 8u; i = i + 1u) {
        if i >= count {
            break;
        }
        let fi = f32(i);
        let h = hash22(vec2<f32>(fi + 1.0, 3.7), seed);
        let cx = 0.5 + 0.34 * sin(t * spd * (0.6 + h.x) + h.y * TAU);
        let cy = 0.5 + 0.34 * cos(t * spd * (0.5 + h.y) + h.x * TAU);
        let d2 = dot(uv - vec2<f32>(cx, cy), uv - vec2<f32>(cx, cy)) + 0.002;
        let contrib = (rad * rad) / d2;
        field += contrib;
        tint_sum += contrib * (fi / f32(max(count - 1u, 1u)));
    }
    let bg = col_or(c0, vec4<f32>(0.06, 0.09, 0.16, 1.0));
    let ba = col_or(c1, vec4<f32>(0.24, 0.68, 0.98, 1.0));
    let bb = col_or(c2, vec4<f32>(0.92, 0.32, 0.72, 1.0));
    let m = smoothstep(thresh * 0.85, thresh * 1.15, field);
    let blob_rgb = mix(ba.rgb, bb.rgb, clamp(tint_sum / max(field, 1e-4), 0.0, 1.0));
    return vec4<f32>(mix(bg.rgb, blob_rgb, m), max(bg.a, m));
}

fn eval_voronoi(uv: vec2<f32>, t: f32, seed: f32, p: vec4<f32>, c0: vec4<f32>, c1: vec4<f32>, c2: vec4<f32>) -> vec4<f32> {
    let scale = nz(p.x, 5.0);
    let spd = nz(p.y, 0.5);
    let edge_w = nz(p.z, 0.06);
    let jitter = clamp(nz(p.w, 0.85), 0.0, 1.0);
    let gp = uv * scale;
    let gi = floor(gp);
    let gf = fract(gp);
    var d1 = 8.0;
    var d2 = 8.0;
    var cell_id = 0.0;
    for (var oy = -1; oy <= 1; oy = oy + 1) {
        for (var ox = -1; ox <= 1; ox = ox + 1) {
            let off = vec2<f32>(f32(ox), f32(oy));
            let rnd = hash22(gi + off, seed);
            let pt = off + 0.5 + 0.45 * jitter * sin(t * spd + rnd * TAU);
            let dist = length(pt - gf);
            if dist < d1 {
                d2 = d1;
                d1 = dist;
                cell_id = rnd.x;
            } else if dist < d2 {
                d2 = dist;
            }
        }
    }
    let ca = col_or(c0, vec4<f32>(0.10, 0.18, 0.34, 1.0));
    let cb = col_or(c1, vec4<f32>(0.22, 0.46, 0.76, 1.0));
    let ce = col_or(c2, vec4<f32>(0.85, 0.94, 1.0, 1.0));
    let ridge = 1.0 - smoothstep(0.0, max(edge_w, 0.01), d2 - d1);
    let rgb = mix(mix(ca.rgb, cb.rgb, cell_id), ce.rgb, ridge);
    return vec4<f32>(rgb, ca.a);
}

fn eval_swirl(uv: vec2<f32>, t: f32, seed: f32, p: vec4<f32>, c0: vec4<f32>, c1: vec4<f32>, c2: vec4<f32>) -> vec4<f32> {
    let twist = nz(p.x, 3.5);
    let spd = nz(p.y, 0.7);
    let arms = nz(p.z, 3.0);
    let rad = nz(p.w, 0.8);
    let d = uv - vec2<f32>(0.5);
    let r = length(d) / max(rad, 0.05);
    let ang = atan2(d.y, d.x) + r * twist - t * spd + seed;
    let spiral = 0.5 + 0.5 * sin(ang * arms);
    let core = col_or(c0, vec4<f32>(0.08, 0.10, 0.20, 1.0));
    let a1 = col_or(c1, vec4<f32>(0.34, 0.52, 0.96, 1.0));
    let a2 = col_or(c2, vec4<f32>(0.86, 0.38, 0.82, 1.0));
    let rgb = mix(core.rgb, mix(a1.rgb, a2.rgb, spiral), clamp(1.0 - r * 0.45, 0.15, 1.0));
    return vec4<f32>(rgb, core.a);
}

fn eval_waves(uv: vec2<f32>, t: f32, seed: f32, p: vec4<f32>, c0: vec4<f32>, c1: vec4<f32>, c2: vec4<f32>) -> vec4<f32> {
    let freq = nz(p.x, 4.0);
    let spd = nz(p.y, 1.0);
    let amp = nz(p.z, 0.18);
    let layers = clamp(u32(max(nz(p.w, 3.0), 0.0) + 0.5), 1u, 5u);
    let bg = col_or(c0, vec4<f32>(0.05, 0.10, 0.20, 1.0));
    let wa = col_or(c1, vec4<f32>(0.14, 0.56, 0.86, 1.0));
    let wb = col_or(c2, vec4<f32>(0.32, 0.86, 0.94, 1.0));
    var rgb = bg.rgb;
    for (var i = 0u; i < 5u; i = i + 1u) {
        if i >= layers {
            break;
        }
        let fi = f32(i) / f32(max(layers, 1u));
        let y_line = 0.35 + fi * 0.42 + sin(uv.x * freq * (1.0 + fi * 0.4) + t * spd * (1.0 + fi * 0.3) + seed + fi * 2.1) * amp * (1.0 - fi * 0.3);
        let fill = smoothstep(y_line - 0.02, y_line + 0.02, uv.y);
        rgb = mix(rgb, mix(wa.rgb, wb.rgb, fi), fill * 0.65);
    }
    return vec4<f32>(rgb, bg.a);
}

fn eval_halftone(local_px: vec2<f32>, uv: vec2<f32>, eff_scale: f32, p: vec4<f32>, c0: vec4<f32>, c1: vec4<f32>, c2: vec4<f32>) -> vec4<f32> {
    let pitch = max(nz(p.x, 8.0 * eff_scale), 2.0);
    let ang = nz(p.y, 0.785);
    let dscale = clamp(nz(p.z, 0.85), 0.1, 1.4);
    let contrast = nz(p.w, 1.0);
    let cs = cos(ang);
    let sn = sin(ang);
    let rp = vec2<f32>(local_px.x * cs - local_px.y * sn, local_px.x * sn + local_px.y * cs);
    let cell = fract(rp / pitch) - vec2<f32>(0.5);
    let tone = clamp(pow(uv.y, 1.0 / max(contrast, 0.2)), 0.0, 1.0);
    let r = tone * 0.48 * dscale;
    let dot_cov = 1.0 - smoothstep(r - 0.06, r + 0.06, length(cell));
    let bg = col_or(c0, vec4<f32>(0.10, 0.12, 0.18, 1.0));
    let d1 = col_or(c1, vec4<f32>(0.92, 0.46, 0.26, 1.0));
    let d2 = col_or(c2, vec4<f32>(0.98, 0.82, 0.32, 1.0));
    return vec4<f32>(mix(bg.rgb, mix(d1.rgb, d2.rgb, uv.x), dot_cov), bg.a);
}

fn eval_plastic(local_px: vec2<f32>, half_size: vec2<f32>, radii: vec4<f32>, eff_scale: f32, p: vec4<f32>, c0: vec4<f32>, c1: vec4<f32>, c2: vec4<f32>) -> vec4<f32> {
    let bevel = max(nz(p.x, 12.0 * eff_scale), 1.0);
    let gloss = max(nz(p.y, 32.0), 2.0);
    let lang = nz(p.z, 0.785);
    let sss = clamp(nz(p.w, 0.2), 0.0, 1.0);
    let eps = 0.75;
    let d0 = sd_rounded_box(local_px, half_size, radii);
    let nx = sd_rounded_box(local_px + vec2<f32>(eps, 0.0), half_size, radii) - sd_rounded_box(local_px - vec2<f32>(eps, 0.0), half_size, radii);
    let ny = sd_rounded_box(local_px + vec2<f32>(0.0, eps), half_size, radii) - sd_rounded_box(local_px - vec2<f32>(0.0, eps), half_size, radii);
    let t = clamp(1.0 - max(-d0, 0.0) / bevel, 0.0, 1.0);
    let nxy = normalize(vec2<f32>(nx, ny) + vec2<f32>(1e-5)) * (t * 0.85);
    let n = normalize(vec3<f32>(nxy, sqrt(max(1.0 - dot(nxy, nxy), 0.05))));
    let ldir = normalize(vec3<f32>(-cos(lang), -sin(lang), 0.85));
    let hvec = normalize(ldir + vec3<f32>(0.0, 0.0, 1.0));
    let diff = clamp(dot(n, ldir), 0.0, 1.0);
    let spec = pow(clamp(dot(n, hvec), 0.0, 1.0), gloss);
    let base = col_or(c0, vec4<f32>(0.16, 0.44, 0.88, 1.0));
    let hi = col_or(c1, vec4<f32>(1.0, 1.0, 1.0, 1.0));
    let rim = col_or(c2, vec4<f32>(0.65, 0.85, 1.0, 1.0));
    let rgb = base.rgb * (0.45 + 0.55 * diff + sss * (1.0 - t) * 0.25) + hi.rgb * spec * 0.85 + rim.rgb * pow(t, 3.0) * 0.35;
    return vec4<f32>(rgb, base.a);
}

fn eval_neon_heat_glow(uv: vec2<f32>, rect_px: vec4<f32>, eff_scale: f32, t: f32, seed: f32, p: vec4<f32>, c0: vec4<f32>, c1: vec4<f32>, c2: vec4<f32>) -> vec4<f32> {
    let heat = clamp(nz(p.x, 1.0), 0.0, 2.0);
    let rad_px = max(nz(p.y, 16.0 * eff_scale), 1.0);
    let hx = select(0.5, p.z, p.z > 0.0 || p.w > 0.0);
    let hy = select(0.5, p.w, p.z > 0.0 || p.w > 0.0);
    let delta_px = (uv - vec2<f32>(hx, hy)) * max(rect_px.zw, vec2<f32>(1.0));
    let d = length(delta_px) / rad_px;
    let flicker = 0.92 + 0.08 * sin(t * 7.0 + seed * 11.0);
    let g = exp(-d * d * 0.45) * heat * flicker;
    let cool = col_or(c0, vec4<f32>(0.45, 0.08, 0.65, 1.0));
    let mid = col_or(c1, vec4<f32>(0.98, 0.25, 0.45, 1.0));
    let hot = col_or(c2, vec4<f32>(1.0, 0.92, 0.72, 1.0));
    let rgb = mix(mix(cool.rgb, mid.rgb, smoothstep(0.1, 0.6, g)), hot.rgb, smoothstep(0.65, 1.15, g));
    return vec4<f32>(rgb, clamp(g, 0.0, 1.0));
}

fn eval_pulses(uv: vec2<f32>, t: f32, seed: f32, p: vec4<f32>, c0: vec4<f32>, c1: vec4<f32>) -> vec4<f32> {
    let rings = clamp(nz(p.x, 3.0), 1.0, 6.0);
    let spd = nz(p.y, 0.8);
    let width = clamp(nz(p.z, 0.08), 0.01, 0.4);
    let cx = select(0.5, p.w, p.w > 0.0);
    let cy = select(0.5, fract(seed), seed > 0.0 && fract(seed) > 0.01);
    let r = length(uv - vec2<f32>(cx, cy)) * 2.0;
    let phase = fract(r * rings - t * spd);
    let ring = (1.0 - smoothstep(0.0, width, abs(phase - 0.5))) * clamp(1.0 - r * 0.65, 0.0, 1.0);
    let bg = col_or(c0, vec4<f32>(0.05, 0.08, 0.14, 1.0));
    let rc = col_or(c1, vec4<f32>(0.28, 0.78, 1.0, 1.0));
    return vec4<f32>(mix(bg.rgb, rc.rgb, ring), max(bg.a, ring));
}

fn eval_electric(uv: vec2<f32>, t: f32, seed: f32, p: vec4<f32>, c0: vec4<f32>, c1: vec4<f32>, c2: vec4<f32>) -> vec4<f32> {
    let scale = nz(p.x, 4.0);
    let spd = nz(p.y, 2.0);
    let thick = clamp(nz(p.z, 0.04), 0.005, 0.25);
    let branch = clamp(nz(p.w, 0.5), 0.0, 1.0);
    let n1 = fbm(vec2<f32>(uv.x * scale, t * spd * 0.6), seed) - 0.5;
    let n2 = fbm(vec2<f32>(uv.x * scale * 2.3 + 4.0, t * spd * 1.1), seed + 9.0) - 0.5;
    let d_main = abs(uv.y - (0.5 + n1 * 0.55));
    let d_sub = abs(uv.y - (0.5 + n2 * 0.7));
    let arc = exp(-d_main / thick) + branch * 0.55 * exp(-d_sub / (thick * 0.85));
    let bg = col_or(c0, vec4<f32>(0.04, 0.06, 0.14, 1.0));
    let glow = col_or(c1, vec4<f32>(0.32, 0.62, 1.0, 1.0));
    let core = col_or(c2, vec4<f32>(0.96, 0.98, 1.0, 1.0));
    let rgb = bg.rgb + glow.rgb * clamp(arc, 0.0, 1.5) + core.rgb * smoothstep(0.8, 1.3, arc);
    return vec4<f32>(rgb, max(bg.a, clamp(arc, 0.0, 1.0)));
}

fn eval_fire(uv: vec2<f32>, t: f32, seed: f32, p: vec4<f32>, c0: vec4<f32>, c1: vec4<f32>, c2: vec4<f32>) -> vec4<f32> {
    let scale = nz(p.x, 3.5);
    let spd = nz(p.y, 1.4);
    let turb = nz(p.z, 0.7);
    let height = clamp(nz(p.w, 0.85), 0.2, 1.5);
    let y_up = 1.0 - uv.y;
    let q = vec2<f32>(uv.x * scale, y_up * scale * 1.3 - t * spd);
    let n = fbm(q + vec2<f32>(0.0, fbm(q * 1.7, seed + 3.0) * turb), seed);
    let shape = clamp((height - y_up) + (n - 0.42) * 0.9, 0.0, 1.0);
    let ember = col_or(c0, vec4<f32>(0.55, 0.08, 0.02, 1.0));
    let mid = col_or(c1, vec4<f32>(0.98, 0.45, 0.06, 1.0));
    let tip = col_or(c2, vec4<f32>(1.0, 0.94, 0.58, 1.0));
    let rgb = mix(mix(ember.rgb, mid.rgb, smoothstep(0.1, 0.55, shape)), tip.rgb, smoothstep(0.6, 0.95, shape));
    return vec4<f32>(rgb * smoothstep(0.02, 0.25, shape), smoothstep(0.05, 0.35, shape));
}

fn eval_sparkles(uv: vec2<f32>, t: f32, seed: f32, p: vec4<f32>, c0: vec4<f32>, c1: vec4<f32>, c2: vec4<f32>) -> vec4<f32> {
    let density = clamp(nz(p.x, 12.0), 2.0, 32.0);
    let spd = nz(p.y, 1.2);
    let ssize = clamp(nz(p.z, 0.35), 0.05, 1.0);
    let twinkle = clamp(nz(p.w, 0.8), 0.0, 1.0);
    let gp = uv * density;
    let gi = floor(gp);
    let gf = fract(gp) - vec2<f32>(0.5);
    let rnd = hash22(gi, seed);
    let center = (rnd - vec2<f32>(0.5)) * 0.55;
    let d = gf - center;
    let pulse = mix(1.0, 0.5 + 0.5 * sin(t * spd * (2.0 + rnd.x * 3.0) + rnd.y * TAU), twinkle);
    let star = (exp(-abs(d.x) * 14.0 / ssize) * exp(-abs(d.y) * 3.5 / ssize)
              + exp(-abs(d.y) * 14.0 / ssize) * exp(-abs(d.x) * 3.5 / ssize)
              + exp(-length(d) * 9.0 / ssize)) * pulse * step(0.45, rnd.x);
    let bg = col_or(c0, vec4<f32>(0.04, 0.06, 0.12, 1.0));
    let s1 = col_or(c1, vec4<f32>(1.0, 0.96, 0.82, 1.0));
    let s2 = col_or(c2, vec4<f32>(0.68, 0.86, 1.0, 1.0));
    let scol = mix(s1.rgb, s2.rgb, rnd.y);
    return vec4<f32>(bg.rgb + scol * star, max(bg.a, clamp(star, 0.0, 1.0)));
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

    let aa = resolve_aa_scale(packed_fx);
    let half_size = max(in.rect_px.zw * 0.5, vec2<f32>(0.5));
    let box_dist = sd_rounded_box(in.local_px, half_size, in.radii_px);
    let outer_alpha = clamp(0.5 - box_dist * aa, 0.0, 1.0);
    if outer_alpha <= 0.001 {
        discard;
    }

    let kind = in.fx_meta.x & 0xFFu;
    let pal_tags = in.fx_meta.w;
    let c0 = resolve_color(pal_tags & 0x7Fu, in.color_lits.x);
    let c1 = resolve_color((pal_tags >> 8u) & 0x7Fu, in.color_lits.y);
    let c2 = resolve_color((pal_tags >> 16u) & 0x7Fu, in.color_lits.z);
    let c3 = resolve_color((pal_tags >> 24u) & 0x7Fu, in.color_lits.w);

    let time_s = in.fx_tsis.x;
    let seed = in.fx_tsis.y;
    let intensity = max(in.fx_tsis.z, 0.0);
    let eff_scale = max(in.fx_tsis.w, 1.0);
    let max_rgb = max(viewport.edr_flags.x, 1.0);
    let uv = clamp(in.local_px / max(half_size * 2.0, vec2<f32>(1.0)) + vec2<f32>(0.5), vec2<f32>(0.0), vec2<f32>(1.0));

    var res = vec4<f32>(0.0);
    switch kind {
        case 16u: { res = eval_liquid_metal(uv, time_s, seed, in.fx_params, c0, c1, c2); }
        case 17u: { res = eval_aurora(uv, time_s, seed, in.fx_params, c0, c1, c2, c3); }
        case 18u: { res = eval_metaballs(uv, time_s, seed, in.fx_params, c0, c1, c2); }
        case 19u: { res = eval_voronoi(uv, time_s, seed, in.fx_params, c0, c1, c2); }
        case 20u: { res = eval_swirl(uv, time_s, seed, in.fx_params, c0, c1, c2); }
        case 21u: { res = eval_waves(uv, time_s, seed, in.fx_params, c0, c1, c2); }
        case 22u: { res = eval_halftone(in.local_px, uv, eff_scale, in.fx_params, c0, c1, c2); }
        case 23u: { res = eval_plastic(in.local_px, half_size, in.radii_px, eff_scale, in.fx_params, c0, c1, c2); }
        case 24u: { res = eval_neon_heat_glow(uv, in.rect_px, eff_scale, time_s, seed, in.fx_params, c0, c1, c2); }
        case 25u: { res = eval_pulses(uv, time_s, seed, in.fx_params, c0, c1); }
        case 26u: { res = eval_electric(uv, time_s, seed, in.fx_params, c0, c1, c2); }
        case 27u: { res = eval_fire(uv, time_s, seed, in.fx_params, c0, c1, c2); }
        case 28u: { res = eval_sparkles(uv, time_s, seed, in.fx_params, c0, c1, c2); }
        default: { discard; }
    }

    let final_a = clamp(res.a * outer_alpha * opacity * min(intensity, 1.0), 0.0, 1.0);
    if final_a <= 0.001 {
        discard;
    }
    let rgb_boost = max(intensity, 1.0);
    let rgb = clamp(res.rgb * rgb_boost, vec3<f32>(0.0), vec3<f32>(max_rgb));
    return vec4<f32>(rgb, final_a);
}
