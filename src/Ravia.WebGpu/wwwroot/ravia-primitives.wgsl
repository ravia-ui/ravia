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

    let kind = inst.packed_colors.x & 0x0Fu;
    var quad_min = inst.rect_px.xy;
    var quad_max = inst.rect_px.xy + inst.rect_px.zw;
    var pivot = inst.rect_px.xy + inst.rect_px.zw * 0.5;

    if kind == 0u {
        let shadow_origin = inst.rect_px.xy + inst.params.xy;
        let expand = max(0.0, inst.params.w) + 3.0 * max(0.0, inst.params.z) + 1.0;
        quad_min = shadow_origin - vec2<f32>(expand);
        quad_max = shadow_origin + inst.rect_px.zw + vec2<f32>(expand);
        pivot = shadow_origin + inst.rect_px.zw * 0.5;
    } else if kind == 1u || kind == 3u {
        quad_min = quad_min - vec2<f32>(1.0);
        quad_max = quad_max + vec2<f32>(1.0);
    }

    let unrotated_px = mix(quad_min, quad_max, corner);
    let local_px = unrotated_px - pivot;
    var pos_px = unrotated_px;

    let rot_u15 = (inst.packed_colors.w >> 16u) & 0x7FFFu;
    if (inst.packed_colors.w & 0x80000000u) == 0u && rot_u15 != 0u {
        let angle = f32(rot_u15) * (TAU / 32768.0);
        let c = cos(angle);
        let s = sin(angle);
        pos_px = pivot + vec2<f32>(local_px.x * c - local_px.y * s, local_px.x * s + local_px.y * c);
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
    out.uv = mix(inst.radii_or_uv.xy, inst.radii_or_uv.zw, corner);
    out.local_px = local_px;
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

fn eval_gradient(slot_idx: u32, local_px: vec2<f32>, half_size: vec2<f32>) -> vec4<f32> {
    let g = frame_extras.gradients[min(slot_idx, 254u)];
    let grad_meta = g.packed_stops.x;
    let c0 = resolve_color(grad_meta & 0xFFu, g.packed_stops.y);
    let c1 = resolve_color((grad_meta >> 8u) & 0xFFu, g.packed_stops.z);
    let dir = g.geom.xy;
    let half_extent = abs(dir.x) * half_size.x + abs(dir.y) * half_size.y;
    let t = clamp(dot(local_px, dir) / max(2.0 * half_extent, 1e-4) + 0.5, 0.0, 1.0);
    return mix(c0, c1, t);
}

@fragment
fn fs_main(in: VertexOutput) -> @location(0) vec4<f32> {
    if in.pos_px.x < in.clip_rect_px.x || in.pos_px.y < in.clip_rect_px.y ||
       in.pos_px.x > in.clip_rect_px.x + in.clip_rect_px.z ||
       in.pos_px.y > in.clip_rect_px.y + in.clip_rect_px.w {
        discard;
    }

    let kind = in.packed_colors.x & 0x0Fu;
    let fill_pal = (in.packed_colors.x >> 8u) & 0xFFu;
    let border_pal = (in.packed_colors.x >> 16u) & 0xFFu;
    let grad_slot = (in.packed_colors.x >> 24u) & 0xFFu;
    let opacity = clamp(1.0 - f32(in.packed_colors.w & 0xFFFFu) / 65535.0, 0.0, 1.0);

    // Evaluate optional rounded canvas clip chain (up to 4 nested clips) encoded as exact flat float 1..63 in params.w.
    var clip_slot = select(u32(round(in.params.w)), 0u, kind == 0u);
    for (var depth: u32 = 0u; depth < 4u; depth = depth + 1u) {
        if clip_slot == 0u || clip_slot > 63u {
            break;
        }
        let rc = canvas_clips.clips[clip_slot - 1u];
        let clip_d = sdf_rounded_box(in.pos_px - rc.center_half.xy, rc.center_half.zw, rc.radii_px);
        if clip_d > 0.0 {
            discard;
        }
        clip_slot = rc.clip_meta.x;
    }

    // Use textureSampleLevel (explicit LOD 0) so sampling remains WGSL-uniformity valid after non-uniform discard.
    let _glyph_tap = textureSampleLevel(glyph_atlas, glyph_sampler, in.uv, 0.0).r;
    let _img_tap = textureSampleLevel(image_atlas, image_sampler, in.uv, 0.0);
    let _color_glyph_tap = textureSampleLevel(color_glyph_atlas, glyph_sampler, in.uv, 0.0);
    let _standalone_tap = textureSampleLevel(standalone_image, image_sampler, in.uv, 0.0);
    let _clip0 = canvas_clips.clips[0].clip_meta.x;

    let half_size = in.rect_px.zw * 0.5;
    let radii = select(in.radii_or_uv, vec4<f32>(in.params.x), kind == 3u);
    let d = sdf_rounded_box(in.local_px, half_size, radii);

    if kind == 0u {
        let shadow_col = resolve_color(fill_pal, in.packed_colors.y);
        let blur = max(1.0, in.params.z);
        let alpha = smoothstep(blur, -blur, d - in.params.w) * shadow_col.a * opacity;
        return vec4<f32>(shadow_col.rgb, alpha);
    }

    if kind == 2u {
        let text_col = resolve_color(fill_pal, in.packed_colors.y);
        return vec4<f32>(text_col.rgb, text_col.a * _glyph_tap * opacity * select(1.0, 1.0, _clip0 == 0u));
    }

    if kind == 3u {
        let sample_col = _img_tap * _standalone_tap * _color_glyph_tap;
        let aa = clamp(0.5 - d, 0.0, 1.0);
        return vec4<f32>(sample_col.rgb, sample_col.a * aa * opacity);
    }

    var fill_col = resolve_color(fill_pal, in.packed_colors.y);
    if grad_slot > 0u {
        fill_col = eval_gradient(grad_slot - 1u, in.local_px, half_size);
    }

    let border_w = in.params.x;
    var out_col = fill_col;
    if border_w > 0.0 {
        let border_col = resolve_color(border_pal, in.packed_colors.z);
        let inner_aa = clamp(0.5 - (d + border_w), 0.0, 1.0);
        out_col = mix(border_col, fill_col, inner_aa);
    }

    let outer_aa = clamp(0.5 - d, 0.0, 1.0);
    return vec4<f32>(out_col.rgb, out_col.a * outer_aa * opacity);
}
