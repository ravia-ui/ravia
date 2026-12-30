// Ravia UI single-pass anti-aliased SDF rounded hole-punch WGSL shader for `<NativeHost>` underlays.
// Paired with `BlendState { color: (Zero, OneMinusSrcAlpha, Add), alpha: (Zero, OneMinusSrcAlpha, Add) }`:
// - Inside rounded rect at full opacity (`alpha == 1.0`): erases destination to `(0, 0, 0, 0)` revealing the underlay.
// - At partial hierarchical opacity (`0 < opacity < 1`): scales premultiplied destination by `1 - outer_alpha * opacity`,
//   so the OS compositor blends `(1 - opacity) * bg + opacity * underlay` with zero extra passes.
// - Outside rounded rect (`alpha <= 0.001`): `discard`, preserving painted UI background untouched.
// - 1px rounded corner boundary: scales destination by `1 - outer_alpha * opacity` for halo-free premultiplied AA.

struct ViewportUniform {
    viewport_px: vec2<f32>,
    atlas_size_px: vec2<f32>,
};

@group(0) @binding(0)
var<uniform> viewport: ViewportUniform;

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
    @location(2) clip_rect_px: vec4<f32>,
    @location(3) radii: vec4<f32>,
    @location(4) opacity: f32,
};

@vertex
fn vs_main(
    @builtin(vertex_index) vertex_idx: u32,
    inst: InstanceInput,
) -> VertexOutput {
    var corner = vec2<f32>(0.0, 0.0);
    switch vertex_idx {
        case 0u: { corner = vec2<f32>(0.0, 0.0); }
        case 1u: { corner = vec2<f32>(1.0, 0.0); }
        case 2u: { corner = vec2<f32>(0.0, 1.0); }
        case 3u: { corner = vec2<f32>(0.0, 1.0); }
        case 4u: { corner = vec2<f32>(1.0, 0.0); }
        default: { corner = vec2<f32>(1.0, 1.0); }
    }

    let quad_min = inst.rect_px.xy - vec2<f32>(1.0);
    let quad_max = inst.rect_px.xy + inst.rect_px.zw + vec2<f32>(1.0);
    let pos_px = mix(quad_min, quad_max, corner);
    let safe_vp = max(viewport.viewport_px, vec2<f32>(1.0, 1.0));
    let ndc_x = (pos_px.x / safe_vp.x) * 2.0 - 1.0;
    let ndc_y = 1.0 - (pos_px.y / safe_vp.y) * 2.0;

    var out: VertexOutput;
    out.clip_position = vec4<f32>(ndc_x, ndc_y, 0.0, 1.0);
    out.pos_px = pos_px;
    out.rect_px = inst.rect_px;
    out.clip_rect_px = inst.clip_rect_px;
    out.radii = inst.params;
    out.opacity = 1.0 - f32(inst.packed_colors.w & 0xFFFFu) / 65535.0;
    return out;
}

fn sd_rounded_box(p: vec2<f32>, half_size: vec2<f32>, radii: vec4<f32>) -> f32 {
    let r_top = select(radii.y, radii.x, p.x < 0.0);
    let r_bot = select(radii.z, radii.w, p.x < 0.0);
    let raw_r = select(r_bot, r_top, p.y < 0.0);
    let r = clamp(raw_r, 0.0, min(half_size.x, half_size.y));
    let q = abs(p) - half_size + vec2<f32>(r);
    return min(max(q.x, q.y), 0.0) + length(max(q, vec2<f32>(0.0))) - r;
}

@fragment
fn fs_main(in: VertexOutput) -> @location(0) vec4<f32> {
    if in.clip_rect_px.z <= in.clip_rect_px.x ||
       in.clip_rect_px.w <= in.clip_rect_px.y ||
       in.pos_px.x < in.clip_rect_px.x ||
       in.pos_px.y < in.clip_rect_px.y ||
       in.pos_px.x > in.clip_rect_px.z ||
       in.pos_px.y > in.clip_rect_px.w {
        discard;
    }

    let half_size = max(in.rect_px.zw * 0.5, vec2<f32>(0.5));
    let center = in.rect_px.xy + in.rect_px.zw * 0.5;
    let p = in.pos_px - center;
    let dist = sd_rounded_box(p, half_size, in.radii);
    let outer_alpha = clamp(0.5 - dist, 0.0, 1.0);
    let alpha = outer_alpha * clamp(in.opacity, 0.0, 1.0);
    if alpha <= 0.001 {
        discard;
    }

    return vec4<f32>(0.0, 0.0, 0.0, alpha);
}
