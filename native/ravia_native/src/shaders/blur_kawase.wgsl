// Ravia UI M6c.1a Dual-Kawase blur, rounded-SDF BackdropFilter composite (Rec. 709 saturate),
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

// CSS Rec. 709 saturate(s) matrix matching `pt_app` `cssSaturate(1.5)`.
fn apply_css_saturate(rgb: vec3<f32>, s: f32) -> vec3<f32> {
    let r = (0.213 + 0.787 * s) * rgb.r + (0.715 - 0.715 * s) * rgb.g + (0.072 - 0.072 * s) * rgb.b;
    let g = (0.213 - 0.213 * s) * rgb.r + (0.715 + 0.285 * s) * rgb.g + (0.072 - 0.072 * s) * rgb.b;
    let b = (0.213 - 0.213 * s) * rgb.r + (0.715 - 0.715 * s) * rgb.g + (0.072 + 0.928 * s) * rgb.b;
    return clamp(vec3<f32>(r, g, b), vec3<f32>(0.0), vec3<f32>(1.0));
}

// Composites Dual-Kawase blurred backdrop clipped cleanly to rounded rect + ancestor clips,
// unpremultiplying before Rec. 709 saturate and blending with PREMULTIPLIED_ALPHA_BLENDING.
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

    let texel = textureSampleLevel(src_tex, src_sampler, clamp(in.uv, vec2<f32>(0.0), vec2<f32>(1.0)), 0.0);
    let src_a = clamp(texel.a, 0.0, 1.0);
    let straight_rgb = select(vec3<f32>(0.0), clamp(texel.rgb / max(src_a, 1e-5), vec3<f32>(0.0), vec3<f32>(1.0)), src_a > 1e-4);
    let sat_rgb = apply_css_saturate(straight_rgb, params.fx_params.x);
    let premul_rgb = sat_rgb * src_a;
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
