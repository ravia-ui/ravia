// Ravia UI single-pass YUV (`NV12` / `P010`) -> perceptual sRGB WGSL shader.
// Shares `@group(0)` (`ViewportUniform`, `image_sampler`) and the 80-byte `PrimitiveInstance`
// vertex layout with `primitives.wgsl` inside the exact same `wgpu::RenderPass` (0 extra RGBA VRAM).

struct ViewportUniform {
    viewport_px: vec2<f32>,
    atlas_size_px: vec2<f32>,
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

struct VideoYuvUniform {
    // Columns/rows of YCbCr -> R'G'B' matrix:
    //   r = y + yuv_matrix_r.x * cb + yuv_matrix_r.y * cr
    //   g = y + yuv_matrix_g.x * cb + yuv_matrix_g.y * cr
    //   b = y + yuv_matrix_b.x * cb + yuv_matrix_b.y * cr
    // Packed as vec4: (coeff_cb, coeff_cr, unused, unused)
    yuv_matrix_r: vec4<f32>,
    yuv_matrix_g: vec4<f32>,
    yuv_matrix_b: vec4<f32>,
    // (y_offset, y_scale, uv_offset, uv_scale)
    range_params: vec4<f32>,
    // (uv_max_u, uv_max_v, transfer_mode, is_bt2020)
    // transfer_mode: 0.0 = SDR, 1.0 = PQ HDR10 (ST 2084), 2.0 = HLG (BT.2100)
    clamp_and_transfer: vec4<f32>,
};

@group(0) @binding(0)
var<uniform> viewport: ViewportUniform;

@group(0) @binding(5)
var image_sampler: sampler;

@group(0) @binding(7)
var<uniform> frame_extras: FrameExtrasUniform;

@group(1) @binding(0)
var y_plane: texture_2d<f32>;

@group(1) @binding(1)
var uv_plane: texture_2d<f32>;

@group(1) @binding(2)
var<uniform> yuv_params: VideoYuvUniform;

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
    @location(5) uv: vec2<f32>,
    @location(6) local_px: vec2<f32>,
    @location(7) @interpolate(flat) packed_fx: u32,
};

const TAU: f32 = 6.283185307179586;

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

    let quad_min = inst.rect_px.xy - vec2<f32>(expand_px);
    let quad_max = inst.rect_px.xy + inst.rect_px.zw + vec2<f32>(expand_px);
    let unrotated_px = mix(quad_min, quad_max, corner);
    let pivot = inst.rect_px.xy + inst.rect_px.zw * 0.5;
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

    let local_t = (unrotated_px - inst.rect_px.xy) / max(inst.rect_px.zw, vec2<f32>(1e-4, 1e-4));

    var out: VertexOutput;
    out.clip_position = vec4<f32>(ndc_x, ndc_y, 0.0, 1.0);
    out.pos_px = pos_px;
    out.rect_px = inst.rect_px;
    out.radii_or_uv = inst.radii_or_uv;
    out.clip_rect_px = inst.clip_rect_px;
    out.params = inst.params;
    out.uv = mix(inst.radii_or_uv.xy, inst.radii_or_uv.zw, local_t);
    out.local_px = local_px;
    out.packed_fx = inst.packed_colors.w;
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

// SMPTE ST 2084 (PQ HDR10) EOTF -> linear luminance normalized so 1.0 = 203 nits SDR reference white.
fn pq_to_linear_sdr_ref(v: vec3<f32>) -> vec3<f32> {
    let m1 = 0.1593017578125;
    let m2 = 78.84375;
    let c1 = 0.8359375;
    let c2 = 18.8515625;
    let c3 = 18.6875;
    let p = pow(max(v, vec3<f32>(0.0)), vec3<f32>(1.0 / m2));
    let num = max(p - vec3<f32>(c1), vec3<f32>(0.0));
    let den = max(vec3<f32>(c2) - vec3<f32>(c3) * p, vec3<f32>(1e-6));
    let linear_10k = pow(num / den, vec3<f32>(1.0 / m1));
    return linear_10k * (10000.0 / 203.0);
}

// ITU-R BT.2100 HLG inverse OETF -> linear scene light scaled to SDR reference white.
fn hlg_channel_to_linear(e: f32) -> f32 {
    let a = 0.17883277;
    let b = 0.28466892;
    let c = 0.55991073;
    let x = max(e, 0.0);
    if x <= 0.5 {
        return (x * x) / 3.0;
    }
    return (exp((x - c) / a) + b) / 12.0;
}

fn hlg_to_linear_sdr_ref(v: vec3<f32>) -> vec3<f32> {
    let lin = vec3<f32>(
        hlg_channel_to_linear(v.r),
        hlg_channel_to_linear(v.g),
        hlg_channel_to_linear(v.b),
    );
    return lin * 3.0;
}

// Linear BT.2020 -> Linear BT.709 / sRGB gamut matrix.
fn bt2020_to_bt709(c: vec3<f32>) -> vec3<f32> {
    let r = 1.660491 * c.r - 0.587641 * c.g - 0.072850 * c.b;
    let g = -0.124550 * c.r + 1.132900 * c.g - 0.008349 * c.b;
    let b = -0.018151 * c.r - 0.100579 * c.g + 1.118730 * c.b;
    return max(vec3<f32>(r, g, b), vec3<f32>(0.0));
}

// Smooth ACES-fitted filmic tone mapper compressing HDR linear values into [0, 1].
fn aces_tonemap(x: vec3<f32>) -> vec3<f32> {
    let a = 2.51;
    let b = 0.03;
    let c = 2.43;
    let d = 0.59;
    let e = 0.14;
    return clamp((x * (a * x + vec3<f32>(b))) / (x * (c * x + vec3<f32>(d)) + vec3<f32>(e)), vec3<f32>(0.0), vec3<f32>(1.0));
}

fn linear_to_srgb_channel(c: f32) -> f32 {
    let x = clamp(c, 0.0, 1.0);
    if x <= 0.0031308 {
        return x * 12.92;
    }
    return 1.055 * pow(x, 1.0 / 2.4) - 0.055;
}

fn linear_to_srgb(c: vec3<f32>) -> vec3<f32> {
    return vec3<f32>(
        linear_to_srgb_channel(c.r),
        linear_to_srgb_channel(c.g),
        linear_to_srgb_channel(c.b),
    );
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

    let opacity = clamp(1.0 - f32(in.packed_fx & 0xFFFFu) / 65535.0, 0.0, 1.0);
    if opacity <= 0.001 {
        discard;
    }

    var aa = 1.0;
    if (in.packed_fx & 0x80000000u) != 0u {
        let raw_slot = (in.packed_fx >> 16u) & 0x7FFFu;
        let slot = min(max(raw_slot, 1u) - 1u, 254u);
        let m = frame_extras.affines[slot];
        aa = max(
            min(
                length(vec2<f32>(m.x, m.z)),
                length(vec2<f32>(m.y, m.w)),
            ),
            1e-3,
        );
    }

    let half_size = max(in.rect_px.zw * 0.5, vec2<f32>(0.5));
    let dist = sd_rounded_box(in.local_px, half_size, in.params);
    let outer_alpha = clamp(0.5 - dist * aa, 0.0, 1.0);
    let final_a = outer_alpha * opacity;
    if final_a <= 0.001 {
        discard;
    }

    let uv_min = min(in.radii_or_uv.xy, in.radii_or_uv.zw);
    let uv_max = min(max(in.radii_or_uv.xy, in.radii_or_uv.zw), yuv_params.clamp_and_transfer.xy);
    let uv_clamped = clamp(in.uv, uv_min, uv_max);

    let raw_y = textureSampleLevel(y_plane, image_sampler, uv_clamped, 0.0).r;
    let raw_uv = textureSampleLevel(uv_plane, image_sampler, uv_clamped, 0.0).rg;

    let y = (raw_y - yuv_params.range_params.x) * yuv_params.range_params.y;
    let cb = (raw_uv.x - yuv_params.range_params.z) * yuv_params.range_params.w;
    let cr = (raw_uv.y - yuv_params.range_params.z) * yuv_params.range_params.w;

    var rgb = vec3<f32>(
        y + yuv_params.yuv_matrix_r.x * cb + yuv_params.yuv_matrix_r.y * cr,
        y + yuv_params.yuv_matrix_g.x * cb + yuv_params.yuv_matrix_g.y * cr,
        y + yuv_params.yuv_matrix_b.x * cb + yuv_params.yuv_matrix_b.y * cr,
    );
    rgb = clamp(rgb, vec3<f32>(0.0), vec3<f32>(1.0));

    let transfer_mode = yuv_params.clamp_and_transfer.z;
    if transfer_mode > 0.5 {
        var linear_rgb: vec3<f32>;
        if transfer_mode < 1.5 {
            linear_rgb = pq_to_linear_sdr_ref(rgb);
        } else {
            linear_rgb = hlg_to_linear_sdr_ref(rgb);
        }
        if yuv_params.clamp_and_transfer.w > 0.5 {
            linear_rgb = bt2020_to_bt709(linear_rgb);
        }
        rgb = linear_to_srgb(aces_tonemap(linear_rgb));
    }

    return vec4<f32>(rgb, final_a);
}
