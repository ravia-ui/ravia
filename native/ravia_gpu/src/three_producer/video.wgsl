// Shared fullscreen triangle for private Canvas normalization and YUV conversion.
@vertex
fn vs(@builtin(vertex_index) id: u32) -> @builtin(position) vec4f {
    return vec4f(f32((id << 1u) & 2u) * 2.0 - 1.0, f32(id & 2u) * 2.0 - 1.0, 0., 1.);
}

@group(0) @binding(0) var<uniform> options: vec4u; // flags, width, height, zero
@group(0) @binding(1) var image_sampler: sampler;
@group(0) @binding(2) var raw_canvas: texture_2d<f32>;

fn pixel(pos: vec4f) -> vec2f {
    return vec2f(pos.x,select(pos.y, f32(options.z)-pos.y, (options.x & 1u)!=0u));
}

// Values are already encoded. The sRGB attachment will encode on write, so
// invert that transfer here to preserve the same byte values as the linear stage.
fn stage_color(color: vec4f) -> vec4f {
    if ((options.x & 2u) == 0u) { return color; }
    let c = clamp(color.rgb, vec3f(0.), vec3f(1.));
    let linear = select(pow((c + 0.055) / 1.055, vec3f(2.4)), c / 12.92, c <= vec3f(0.04045));
    return vec4f(linear, color.a);
}

@fragment
fn canvas(@builtin(position) pos: vec4f) -> @location(0) vec4f {
    let c = textureLoad(raw_canvas,vec2i(pixel(pos)),0);
    if ((options.x & 4u) != 0u) { return stage_color(c); }
    if (c.a == 0.) { return vec4f(0.); }
    return stage_color(vec4f(c.rgb / c.a,c.a));
}

// Match the existing compositor's SDR and HDR transforms (shaders/video_yuv.wgsl).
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

@group(1) @binding(0)
var y_plane: texture_2d<f32>;

@group(1) @binding(1)
var uv_plane: texture_2d<f32>;

@group(1) @binding(2)
var<uniform> yuv_params: VideoYuvUniform;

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
fn video(@builtin(position) pos: vec4f) -> @location(0) vec4f {
    let uv_clamped = min(pixel(pos)/vec2f(textureDimensions(y_plane)), yuv_params.clamp_and_transfer.xy);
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

    return stage_color(vec4<f32>(rgb, 1.0));
}
