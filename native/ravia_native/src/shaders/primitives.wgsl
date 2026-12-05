// Ravia UI single-pass instanced WGSL shader (perceptual sRGB Unorm pipeline).
// Renders analytic Gaussian SDF shadows (kind=0), rounded quads with inner hairline borders
// (kind=1), 4-bin subpixel R8Unorm glyph sprites (kind=2), and rounded Rgba8Unorm images (kind=3)
// in 1 render pass, with packed hierarchical opacity (packed_colors.w[0..15]) and clockwise
// 2D vertex rotation (packed_colors.w[16..31], quantized over 65536).

struct ViewportUniform {
    viewport_px: vec2<f32>,
    atlas_size_px: vec2<f32>,
};

struct ThemePaletteUniform {
    colors: array<vec4<f32>, 64>,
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

    let kind = inst.packed_colors.x & 0xFFu;
    var quad_min = inst.rect_px.xy;
    var quad_max = inst.rect_px.xy + inst.rect_px.zw;
    var pivot = inst.rect_px.xy + inst.rect_px.zw * 0.5;

    if kind == 0u {
        // Shadow quad expansion: spread + 3 * blur around screen-offset shadow box.
        let shadow_origin = inst.rect_px.xy + inst.params.xy;
        let blur_px = max(0.0, inst.params.z);
        let spread_px = inst.params.w;
        let expand = max(0.0, spread_px) + 3.0 * blur_px + 1.0;
        quad_min = shadow_origin - vec2<f32>(expand);
        quad_max = shadow_origin + inst.rect_px.zw + vec2<f32>(expand);
        pivot = shadow_origin + inst.rect_px.zw * 0.5;
    } else if kind == 1u || kind == 3u || kind == 4u {
        // Expand SDF quad/image/ripple geometry by 1 px so fractional `ActiveMotionNoSnap` and rotated
        // edges cover adjacent pixel centers (`0.5 - dist > 0`); integer-snapped edges evaluate
        // `dist == 0.5 -> alpha 0` outside the rect and `discard` cleanly with zero bleed.
        quad_min = quad_min - vec2<f32>(1.0);
        quad_max = quad_max + vec2<f32>(1.0);
    }

    let unrotated_px = mix(quad_min, quad_max, corner);
    let local_px = unrotated_px - pivot;

    let rot_u16 = (inst.packed_colors.w >> 16u) & 0xFFFFu;
    var pos_px = unrotated_px;
    if rot_u16 != 0u {
        let angle = f32(rot_u16) * (TAU / 65536.0);
        let c = cos(angle);
        let s = sin(angle);
        let rotated = vec2<f32>(
            local_px.x * c - local_px.y * s,
            local_px.x * s + local_px.y * c,
        );
        pos_px = pivot + rotated;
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
        // Compute UVs in unrotated local space before vertex rotation.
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

@fragment
fn fs_main(in: VertexOutput) -> @location(0) vec4<f32> {
    // Hierarchical clip rect enforcement (`OverflowMode::Clip`), including zero-area collapsed rects.
    if in.clip_rect_px.z <= in.clip_rect_px.x ||
       in.clip_rect_px.w <= in.clip_rect_px.y ||
       in.pos_px.x < in.clip_rect_px.x ||
       in.pos_px.y < in.clip_rect_px.y ||
       in.pos_px.x > in.clip_rect_px.z ||
       in.pos_px.y > in.clip_rect_px.w {
        discard;
    }

    let opacity = unpack_opacity(in.packed_colors.w);
    if opacity <= 0.001 {
        discard;
    }

    let kind = in.packed_colors.x & 0xFFu;
    let primary_palette = (in.packed_colors.x >> 8u) & 0xFFu;
    let secondary_palette = (in.packed_colors.x >> 16u) & 0xFFu;
    let primary_color = resolve_color(primary_palette, in.packed_colors.y);

    if kind == 2u {
        // Explicit mip level 0 avoids implicit-derivative WGSL uniformity rules after `discard`
        // and skips texture fetches completely on shadow (kind=0) and quad (kind=1) fragments.
        // Evaluate optional `TextOverflow.Fade` in unrotated local space (`params = [rx0, rx1, by0, by1]`).
        let unrotated_px = in.rect_px.xy + in.rect_px.zw * 0.5 + in.local_px;
        var fade = 1.0;
        if in.params.y > in.params.x {
            fade = fade * clamp((in.params.y - unrotated_px.x) / (in.params.y - in.params.x), 0.0, 1.0);
        }
        if in.params.w > in.params.z {
            fade = fade * clamp((in.params.w - unrotated_px.y) / (in.params.w - in.params.z), 0.0, 1.0);
        }
        if fade <= 0.001 {
            discard;
        }

        let tex_tier = (in.packed_colors.x >> 24u) & 0xFFu;
        if tex_tier == 1u {
            // Premultiplied `Rgba8Unorm` color emoji atlas: unpremultiply before straight-alpha blend,
            // scaling alpha by both hierarchical `VisualEffect.Opacity` and `primary_color.a`.
            let texel = textureSampleLevel(color_glyph_atlas, glyph_sampler, in.uv, 0.0);
            let out_alpha = texel.a * primary_color.a * opacity * fade;
            if out_alpha <= 0.001 {
                discard;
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

    if kind == 3u {
        let half_size = max(in.rect_px.zw * 0.5, vec2<f32>(0.5));
        let dist = sd_rounded_box(in.local_px, half_size, in.params);
        let outer_alpha = clamp(0.5 - dist, 0.0, 1.0);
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

        let final_a = texel.a * outer_alpha * opacity;
        if final_a <= 0.001 {
            discard;
        }
        var rgb = texel.rgb;
        if tex_tier == 2u {
            // Unpremultiply premultiplied-alpha offscreen viewport textures before straight-alpha blend.
            rgb = texel.rgb / max(texel.a, 1e-5);
        }
        return vec4<f32>(rgb, final_a);
    }

    if kind == 0u {
        // Analytic Gaussian drop shadow using rounded-box SDF + erf falloff.
        let blur_px = max(0.0, in.params.z);
        let spread_px = in.params.w;
        let half_size = max(in.rect_px.zw * 0.5 + vec2<f32>(spread_px), vec2<f32>(0.5));
        let radii = max(in.radii_or_uv + vec4<f32>(spread_px), vec4<f32>(0.0));
        let dist = sd_rounded_box(in.local_px, half_size, radii);

        var shadow_alpha = 0.0;
        if blur_px <= 0.5 {
            shadow_alpha = clamp(0.5 - dist, 0.0, 1.0);
        } else {
            let sigma = blur_px * 0.5;
            shadow_alpha = 0.5 * (1.0 - fast_erf(dist / (sigma * 1.41421356)));
        }

        let out_alpha = primary_color.a * clamp(shadow_alpha, 0.0, 1.0) * opacity;
        if out_alpha <= 0.001 {
            discard;
        }
        return vec4<f32>(primary_color.rgb, out_alpha);
    }

    if kind == 4u {
        // Single-pass SDF Material tap-ripple clipped cleanly to the host rounded box.
        let half_size = max(in.rect_px.zw * 0.5, vec2<f32>(0.5));
        let box_dist = sd_rounded_box(in.local_px, half_size, in.radii_or_uv);
        let outer_alpha = clamp(0.5 - box_dist, 0.0, 1.0);
        if outer_alpha <= 0.001 {
            discard;
        }
        let d_ripple = length(in.local_px - in.params.xy) - in.params.z;
        let feather = max(1.0, in.params.w);
        let ripple_cov = 1.0 - smoothstep(-feather, 0.5, d_ripple);
        let final_a = primary_color.a * outer_alpha * ripple_cov * opacity;
        if final_a <= 0.001 {
            discard;
        }
        return vec4<f32>(primary_color.rgb, final_a);
    }

    // kind == 1u: Rounded SDF quad with optional anti-aliased inner hairline border.
    let half_size = max(in.rect_px.zw * 0.5, vec2<f32>(0.5));
    let dist = sd_rounded_box(in.local_px, half_size, in.radii_or_uv);
    let outer_alpha = clamp(0.5 - dist, 0.0, 1.0);
    if outer_alpha <= 0.001 {
        discard;
    }

    let border_width = max(0.0, in.params.x);
    if border_width > 0.0 {
        let border_color = resolve_color(secondary_palette, in.packed_colors.z);
        let inner_dist = dist + border_width;
        let border_mix = clamp(0.5 + inner_dist, 0.0, 1.0);
        // Porter-Duff source-over: composite border over quad fill so translucent or zero-alpha
        // borders never punch transparent holes through opaque card/badge backgrounds.
        let border_a = border_color.a * border_mix;
        let bg_under_a = primary_color.a * (1.0 - border_a);
        let combined_a = border_a + bg_under_a;
        let final_a = combined_a * outer_alpha * opacity;
        if final_a <= 0.001 {
            discard;
        }
        let rgb = (border_color.rgb * border_a + primary_color.rgb * bg_under_a) / max(combined_a, 1e-5);
        return vec4<f32>(rgb, final_a);
    }

    let final_a = primary_color.a * outer_alpha * opacity;
    if final_a <= 0.001 {
        discard;
    }
    return vec4<f32>(primary_color.rgb, final_a);
}
