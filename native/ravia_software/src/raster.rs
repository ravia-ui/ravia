//! `tiny-skia` CPU primitive rasterizer, CSS-exact gradients, uniform & asymmetric borders,
//! simplified outer shadows, bounded lazy [`ClipMaskPool`], and pixel format conversions.
//!
//! Zero `wgpu` imports or GPU initialization anywhere in this module.

use ravia_frame::abi::{ColorToken, ThemePalette};
use ravia_frame::abi_m5a2::{GradientSpec, GRADIENT_KIND_LINEAR, GRADIENT_KIND_RADIAL};
use ravia_frame::abi_m5b1::{CANVAS_BLEND_MULTIPLY, CANVAS_BLEND_PLUS, CANVAS_BLEND_SCREEN};
use ravia_paint::paint_common::{
    compute_inner_radii_per_side, has_any_border, has_asymmetric_borders, resolve_color_token,
};
use ravia_paint::transform::Transform2D;

pub use super::blit::{
    convert_premul_rgba_to_bgra, div255_u16, fill_solid_rect_fast, unpremultiply_rgba8,
};
pub use super::clip_mask::{ClipMaskPool, MaskOutcome, MAX_ROUNDED_CLIP_DEPTH};

/// Cubic Bezier control-point factor for a 90-degree elliptical arc (`4 * (sqrt(2) - 1) / 3`).
const KAPPA: f32 = 0.552_284_8;

/// Outset applied to zero-width border sides inside the outer rounded-rect clip (`primitives.wgsl`).
const ZERO_BORDER_OUTSET_PX: f32 = 2.0;

/// Resolves a [`ColorToken`] to straight sRGB `[r, g, b, a]` bytes modulated by `opacity`.
#[inline]
#[must_use]
pub fn resolve_color_rgba8(token: ColorToken, palette: &ThemePalette, opacity: f32) -> [u8; 4] {
    let c = resolve_color_token(token, palette);
    let op = if opacity.is_finite() {
        opacity.clamp(0.0, 1.0)
    } else {
        1.0
    };
    [
        (c[0].clamp(0.0, 1.0) * 255.0).round() as u8,
        (c[1].clamp(0.0, 1.0) * 255.0).round() as u8,
        (c[2].clamp(0.0, 1.0) * 255.0).round() as u8,
        ((c[3] * op).clamp(0.0, 1.0) * 255.0).round() as u8,
    ]
}

/// Resolves a [`ColorToken`] to premultiplied sRGB `[pr, pg, pb, a]` bytes modulated by `opacity`.
#[inline]
#[must_use]
pub fn resolve_color_premul_u8(token: ColorToken, palette: &ThemePalette, opacity: f32) -> [u8; 4] {
    premul_from_rgba8(resolve_color_rgba8(token, palette, opacity))
}

/// Converts a `CANVAS_BLEND_*` wire discriminant into a [`tiny_skia::BlendMode`].
#[inline]
#[must_use]
pub const fn blend_mode_from_u8(mode: u8) -> tiny_skia::BlendMode {
    match mode {
        CANVAS_BLEND_MULTIPLY => tiny_skia::BlendMode::Multiply,
        CANVAS_BLEND_SCREEN => tiny_skia::BlendMode::Screen,
        CANVAS_BLEND_PLUS => tiny_skia::BlendMode::Plus,
        _ => tiny_skia::BlendMode::SourceOver,
    }
}

/// Converts Ravia's [`Transform2D`] into a [`tiny_skia::Transform`].
#[inline]
#[must_use]
pub fn to_skia_transform(t: Transform2D) -> tiny_skia::Transform {
    tiny_skia::Transform::from_row(t.a, t.c, t.b, t.d, t.tx, t.ty)
}

/// Returns `true` when all four corner radii are effectively zero.
#[inline]
#[must_use]
pub fn radii_are_zero(radii: [f32; 4]) -> bool {
    radii[0] <= 1e-3 && radii[1] <= 1e-3 && radii[2] <= 1e-3 && radii[3] <= 1e-3
}

/// Appends a rounded rectangle with per-corner elliptical radii `[(rx, ry); 4]` (`[tl, tr, br, bl]`)
/// into `pb`.
pub fn push_elliptical_rounded_rect(
    pb: &mut tiny_skia::PathBuilder,
    rect: [f32; 4],
    corner_radii: [[f32; 2]; 4],
) {
    let [x, y, w, h] = rect;
    if w <= 0.0 || h <= 0.0 {
        return;
    }
    let hw = w * 0.5;
    let hh = h * 0.5;
    let [tl, tr, br, bl] = [
        [
            corner_radii[0][0].clamp(0.0, hw),
            corner_radii[0][1].clamp(0.0, hh),
        ],
        [
            corner_radii[1][0].clamp(0.0, hw),
            corner_radii[1][1].clamp(0.0, hh),
        ],
        [
            corner_radii[2][0].clamp(0.0, hw),
            corner_radii[2][1].clamp(0.0, hh),
        ],
        [
            corner_radii[3][0].clamp(0.0, hw),
            corner_radii[3][1].clamp(0.0, hh),
        ],
    ];

    let all_zero = tl[0] <= 1e-3
        && tl[1] <= 1e-3
        && tr[0] <= 1e-3
        && tr[1] <= 1e-3
        && br[0] <= 1e-3
        && br[1] <= 1e-3
        && bl[0] <= 1e-3
        && bl[1] <= 1e-3;
    if all_zero {
        if let Some(r) = tiny_skia::Rect::from_xywh(x, y, w, h) {
            pb.push_rect(r);
        }
        return;
    }

    let x1 = x + w;
    let y1 = y + h;

    pb.move_to(x + tl[0], y);
    pb.line_to(x1 - tr[0], y);
    if tr[0] > 1e-3 || tr[1] > 1e-3 {
        pb.cubic_to(
            tr[0].mul_add(KAPPA, x1 - tr[0]),
            y,
            x1,
            tr[1].mul_add(-KAPPA, y + tr[1]),
            x1,
            y + tr[1],
        );
    }

    pb.line_to(x1, y1 - br[1]);
    if br[0] > 1e-3 || br[1] > 1e-3 {
        pb.cubic_to(
            x1,
            br[1].mul_add(KAPPA, y1 - br[1]),
            br[0].mul_add(KAPPA, x1 - br[0]),
            y1,
            x1 - br[0],
            y1,
        );
    }

    pb.line_to(x + bl[0], y1);
    if bl[0] > 1e-3 || bl[1] > 1e-3 {
        pb.cubic_to(
            bl[0].mul_add(-KAPPA, x + bl[0]),
            y1,
            x,
            bl[1].mul_add(KAPPA, y1 - bl[1]),
            x,
            y1 - bl[1],
        );
    }

    pb.line_to(x, y + tl[1]);
    if tl[0] > 1e-3 || tl[1] > 1e-3 {
        pb.cubic_to(
            x,
            tl[1].mul_add(-KAPPA, y + tl[1]),
            tl[0].mul_add(-KAPPA, x + tl[0]),
            y,
            x + tl[0],
            y,
        );
    }
    pb.close();
}

/// Builds a [`tiny_skia::Path`] for a rounded rectangle `[x, y, w, h]` with circular corner radii
/// `[tl, tr, br, bl]`.
#[must_use]
pub fn build_rounded_rect_path(rect: [f32; 4], radii: [f32; 4]) -> Option<tiny_skia::Path> {
    if rect[2] <= 0.0 || rect[3] <= 0.0 {
        return None;
    }
    let max_r = (rect[2] * 0.5).min(rect[3] * 0.5).max(0.0);
    let r = [
        radii[0].clamp(0.0, max_r),
        radii[1].clamp(0.0, max_r),
        radii[2].clamp(0.0, max_r),
        radii[3].clamp(0.0, max_r),
    ];
    let mut pb = tiny_skia::PathBuilder::new();
    push_elliptical_rounded_rect(
        &mut pb,
        rect,
        [[r[0], r[0]], [r[1], r[1]], [r[2], r[2]], [r[3], r[3]]],
    );
    pb.finish()
}

/// Builds a solid-color [`tiny_skia::Paint`] with an explicit [`tiny_skia::BlendMode`] blending
/// in perceptual sRGB (`ColorSpace::Linear`).
#[inline]
#[must_use]
pub fn solid_paint_blended(
    rgba8: [u8; 4],
    blend_mode: tiny_skia::BlendMode,
) -> tiny_skia::Paint<'static> {
    tiny_skia::Paint {
        shader: tiny_skia::Shader::SolidColor(tiny_skia::Color::from_rgba8(
            rgba8[0], rgba8[1], rgba8[2], rgba8[3],
        )),
        blend_mode,
        anti_alias: true,
        force_hq_pipeline: false,
        colorspace: tiny_skia::ColorSpace::Linear,
    }
}

/// Builds a shader [`tiny_skia::Paint`] with an explicit [`tiny_skia::BlendMode`] blending in
/// perceptual sRGB (`ColorSpace::Linear`).
#[inline]
#[must_use]
pub const fn shader_paint_blended(
    shader: tiny_skia::Shader<'static>,
    blend_mode: tiny_skia::BlendMode,
) -> tiny_skia::Paint<'static> {
    tiny_skia::Paint {
        shader,
        blend_mode,
        anti_alias: true,
        force_hq_pipeline: false,
        colorspace: tiny_skia::ColorSpace::Linear,
    }
}

/// Builds a solid-color [`tiny_skia::Paint`] blending in perceptual sRGB (`ColorSpace::Linear`
/// disables double gamma decoding so byte blending matches `wgpu::TextureFormat::Rgba8Unorm`).
#[inline]
#[must_use]
pub fn solid_paint(rgba8: [u8; 4]) -> tiny_skia::Paint<'static> {
    solid_paint_blended(rgba8, tiny_skia::BlendMode::SourceOver)
}

/// Builds a CSS-exact linear or radial [`tiny_skia::Shader`] matching `primitives.wgsl::eval_gradient`.
#[must_use]
pub fn build_gradient_shader(
    spec: &GradientSpec,
    rect: [f32; 4],
    palette: &ThemePalette,
    opacity: f32,
) -> Option<tiny_skia::Shader<'static>> {
    let w = rect[2].max(1e-3);
    let h = rect[3].max(1e-3);
    let cx = rect[0] + w * 0.5;
    let cy = rect[1] + h * 0.5;

    let c0 = resolve_color_rgba8(spec.stop0, palette, opacity);
    let c1 = resolve_color_rgba8(spec.stop1, palette, opacity);
    let c2 = resolve_color_rgba8(spec.stop2, palette, opacity);
    let [p0, p1, p2] = spec.stop_positions();

    let stop_cap = if spec.stop_count >= 3 { 3 } else { 2 };
    let mut stops = Vec::with_capacity(stop_cap);
    stops.push(tiny_skia::GradientStop::new(
        p0,
        tiny_skia::Color::from_rgba8(c0[0], c0[1], c0[2], c0[3]),
    ));
    stops.push(tiny_skia::GradientStop::new(
        p1,
        tiny_skia::Color::from_rgba8(c1[0], c1[1], c1[2], c1[3]),
    ));
    if spec.stop_count >= 3 {
        stops.push(tiny_skia::GradientStop::new(
            p2,
            tiny_skia::Color::from_rgba8(c2[0], c2[1], c2[2], c2[3]),
        ));
    }

    if spec.kind == GRADIENT_KIND_LINEAR {
        let (sin_a, cos_a) = spec.param0.sin_cos();
        let dx = sin_a;
        let dy = -cos_a;
        let half_extent = dx.abs().mul_add(w * 0.5, dy.abs() * (h * 0.5));
        let start =
            tiny_skia::Point::from_xy(dx.mul_add(-half_extent, cx), dy.mul_add(-half_extent, cy));
        let end =
            tiny_skia::Point::from_xy(dx.mul_add(half_extent, cx), dy.mul_add(half_extent, cy));
        return tiny_skia::LinearGradient::new(
            start,
            end,
            stops,
            tiny_skia::SpreadMode::Pad,
            tiny_skia::Transform::identity(),
        );
    }

    if spec.kind == GRADIENT_KIND_RADIAL {
        let rcx = spec.param0.mul_add(w, rect[0]);
        let rcy = spec.param1.mul_add(h, rect[1]);
        let (rx, ry) = if spec.param2 > 0.0 {
            let rx = (spec.param2 * w).max(1e-3);
            let ry = if spec.param3 > 0.0 {
                (spec.param3 * h).max(1e-3)
            } else {
                (spec.param2 * h).max(1e-3)
            };
            (rx, ry)
        } else {
            let fx = (rcx - rect[0]).max(rect[0] + w - rcx);
            let fy = (rcy - rect[1]).max(rect[1] + h - rcy);
            let r = fx.hypot(fy).max(1e-3);
            (r, r)
        };
        let origin = tiny_skia::Point::from_xy(0.0, 0.0);
        let xform = tiny_skia::Transform::from_row(rx, 0.0, 0.0, ry, rcx, rcy);
        return tiny_skia::RadialGradient::new(
            origin,
            0.0,
            origin,
            1.0,
            stops,
            tiny_skia::SpreadMode::Pad,
            xform,
        );
    }

    None
}

/// Clamps an axis-aligned floating-point clip rect `[x0, y0, x1, y1]` to integer pixel bounds
/// `[0..width, 0..height]`, returning `None` when empty.
#[inline]
#[must_use]
pub fn clamp_clip_bounds(clip_rect_px: [f32; 4], width: u32, height: u32) -> Option<[u32; 4]> {
    let x0 = (clip_rect_px[0].floor().max(0.0) as u32).min(width);
    let y0 = (clip_rect_px[1].floor().max(0.0) as u32).min(height);
    let x1 = (clip_rect_px[2].ceil().max(0.0) as u32).min(width);
    let y1 = (clip_rect_px[3].ceil().max(0.0) as u32).min(height);
    if x1 <= x0 || y1 <= y0 {
        None
    } else {
        Some([x0, y0, x1, y1])
    }
}

/// Computes the screen-space AABB of `[x, y, w, h]` mapped by `transform`.
#[inline]
#[must_use]
pub fn transformed_rect_aabb(rect: [f32; 4], transform: Transform2D) -> [f32; 4] {
    if transform.is_identity() {
        return [rect[0], rect[1], rect[0] + rect[2], rect[1] + rect[3]];
    }
    let p0 = transform.transform_point(rect[0], rect[1]);
    let p1 = transform.transform_point(rect[0] + rect[2], rect[1]);
    let p2 = transform.transform_point(rect[0], rect[1] + rect[3]);
    let p3 = transform.transform_point(rect[0] + rect[2], rect[1] + rect[3]);
    [
        p0[0].min(p1[0]).min(p2[0]).min(p3[0]),
        p0[1].min(p1[1]).min(p2[1]).min(p3[1]),
        p0[0].max(p1[0]).max(p2[0]).max(p3[0]),
        p0[1].max(p1[1]).max(p2[1]).max(p3[1]),
    ]
}

#[inline]
fn is_near_int(v: f32) -> bool {
    (v - v.round()).abs() <= 1e-3
}

/// Returns `true` when axis-aligned `clip` (`[x0, y0, x1, y1]`) lies strictly inside the flat,
/// non-corner, non-AA interior of `mapped_rect` (`[x, y, w, h]`) with `mapped_radii` (`+1 px` AA
/// margin).
#[inline]
#[must_use]
pub fn clip_strictly_inside_rounded_rect(
    mapped_rect: [f32; 4],
    mapped_radii: [f32; 4],
    clip: [f32; 4],
) -> bool {
    let [x, y, w, h] = mapped_rect;
    if w <= 2.0 || h <= 2.0 || clip[2] <= clip[0] || clip[3] <= clip[1] {
        return false;
    }
    let in_outer = clip[0] >= x + 1.0
        && clip[1] >= y + 1.0
        && clip[2] <= x + w - 1.0
        && clip[3] <= y + h - 1.0;
    if !in_outer {
        return false;
    }
    let max_r = (w * 0.5).min(h * 0.5).max(0.0);
    let tl = mapped_radii[0].clamp(0.0, max_r);
    let tr = mapped_radii[1].clamp(0.0, max_r);
    let br = mapped_radii[2].clamp(0.0, max_r);
    let bl = mapped_radii[3].clamp(0.0, max_r);
    let clear_y = clip[1] >= y + tl.max(tr) + 1.0 && clip[3] <= y + h - bl.max(br) - 1.0;
    let clear_x = clip[0] >= x + tl.max(bl) + 1.0 && clip[2] <= x + w - tr.max(br) - 1.0;
    clear_y || clear_x
}

#[inline]
fn gradient_is_fully_opaque(spec: &GradientSpec, palette: &ThemePalette) -> bool {
    resolve_color_rgba8(spec.stop0, palette, 1.0)[3] == 255
        && resolve_color_rgba8(spec.stop1, palette, 1.0)[3] == 255
        && (spec.stop_count < 3 || resolve_color_rgba8(spec.stop2, palette, 1.0)[3] == 255)
}

/// Paints a rounded box fill (solid background + optional CSS-exact gradient composited over it).
#[allow(clippy::too_many_arguments)]
pub fn draw_box_fill(
    pixmap: &mut tiny_skia::Pixmap,
    clips: &mut ClipMaskPool,
    rect: [f32; 4],
    radii: [f32; 4],
    bg_rgba: [u8; 4],
    gradient: Option<&GradientSpec>,
    palette: &ThemePalette,
    opacity: f32,
    clip_rect_px: [f32; 4],
    transform: Transform2D,
) -> u32 {
    draw_box_fill_blended(
        pixmap,
        clips,
        rect,
        radii,
        bg_rgba,
        gradient,
        palette,
        opacity,
        clip_rect_px,
        transform,
        tiny_skia::BlendMode::SourceOver,
    )
}

/// Paints a rounded box fill with an explicit [`tiny_skia::BlendMode`].
#[allow(clippy::too_many_arguments, clippy::too_many_lines)]
pub fn draw_box_fill_blended(
    pixmap: &mut tiny_skia::Pixmap,
    clips: &mut ClipMaskPool,
    rect: [f32; 4],
    radii: [f32; 4],
    bg_rgba: [u8; 4],
    gradient: Option<&GradientSpec>,
    palette: &ThemePalette,
    opacity: f32,
    clip_rect_px: [f32; 4],
    transform: Transform2D,
    blend_mode: tiny_skia::BlendMode,
) -> u32 {
    if clips.is_empty() || rect[2] <= 0.0 || rect[3] <= 0.0 {
        return 0;
    }
    let width = pixmap.width();
    let height = pixmap.height();
    let mut painted = 0_u32;

    let grad_shader = gradient.and_then(|spec| build_gradient_shader(spec, rect, palette, opacity));
    // Match `primitives.wgsl:797-809`: when an opaque gradient replaces the background fill, skip
    // painting `bg_rgba` so `opacity < 1.0` does not double-accumulate alpha.
    let skip_bg = grad_shader.is_some()
        && gradient.is_some_and(|spec| gradient_is_fully_opaque(spec, palette));

    let is_axis_aligned = transform.is_axis_aligned();
    let is_src_over = blend_mode == tiny_skia::BlendMode::SourceOver;
    if bg_rgba[3] > 0 && !skip_bg {
        let mut fast_painted = false;
        if is_src_over
            && is_axis_aligned
            && transform.a >= 0.0
            && transform.d >= 0.0
            && clips.active_mask().is_none()
            && is_near_int(clip_rect_px[0])
            && is_near_int(clip_rect_px[1])
            && is_near_int(clip_rect_px[2])
            && is_near_int(clip_rect_px[3])
        {
            let mapped = if transform.is_identity() {
                rect
            } else {
                [
                    transform.a.mul_add(rect[0], transform.tx),
                    transform.d.mul_add(rect[1], transform.ty),
                    (rect[2] * transform.a).abs(),
                    (rect[3] * transform.d).abs(),
                ]
            };
            let mapped_radii = if transform.is_identity() {
                radii
            } else {
                let s = transform.a.max(transform.d);
                [radii[0] * s, radii[1] * s, radii[2] * s, radii[3] * s]
            };
            let exact_unrounded = radii_are_zero(radii)
                && is_near_int(mapped[0])
                && is_near_int(mapped[1])
                && is_near_int(mapped[2])
                && is_near_int(mapped[3]);
            if exact_unrounded
                || (bg_rgba[3] == 255
                    && clip_strictly_inside_rounded_rect(mapped, mapped_radii, clip_rect_px))
            {
                let premul = premul_from_rgba8(bg_rgba);
                let fill_target = if exact_unrounded {
                    mapped
                } else {
                    [
                        clip_rect_px[0],
                        clip_rect_px[1],
                        clip_rect_px[2] - clip_rect_px[0],
                        clip_rect_px[3] - clip_rect_px[1],
                    ]
                };
                if fill_solid_rect_fast(pixmap, fill_target, clip_rect_px, premul) {
                    painted += 1;
                }
                fast_painted = true;
            }
        }
        if !fast_painted {
            if let Some(path) = build_rounded_rect_path(rect, radii) {
                let aabb = transformed_rect_aabb(rect, transform);
                let mask = match clips.effective_mask_for(clip_rect_px, aabb, width, height) {
                    MaskOutcome::None => None,
                    MaskOutcome::Mask(m) => Some(m),
                    MaskOutcome::Empty => return painted,
                };
                let paint = solid_paint_blended(bg_rgba, blend_mode);
                pixmap.fill_path(
                    &path,
                    &paint,
                    tiny_skia::FillRule::Winding,
                    to_skia_transform(transform),
                    mask,
                );
                painted += 1;
            }
        }
    }

    if let Some(shader) = grad_shader {
        if let Some(path) = build_rounded_rect_path(rect, radii) {
            let aabb = transformed_rect_aabb(rect, transform);
            let mask = match clips.effective_mask_for(clip_rect_px, aabb, width, height) {
                MaskOutcome::None => None,
                MaskOutcome::Mask(m) => Some(m),
                MaskOutcome::Empty => return painted,
            };
            let paint = shader_paint_blended(shader, blend_mode);
            pixmap.fill_path(
                &path,
                &paint,
                tiny_skia::FillRule::Winding,
                to_skia_transform(transform),
                mask,
            );
            painted += 1;
        }
    }

    painted
}

/// Paints uniform or per-side borders (`[top, right, bottom, left]`) over the already-painted
/// outer background fill, guarding collapsed inner rects and zero-width-side phantom AA hairlines.
#[allow(clippy::too_many_arguments)]
pub fn draw_node_borders(
    pixmap: &mut tiny_skia::Pixmap,
    clips: &mut ClipMaskPool,
    rect: [f32; 4],
    radii: [f32; 4],
    borders_px: [f32; 4],
    border_rgba: [u8; 4],
    clip_rect_px: [f32; 4],
    transform: Transform2D,
) -> u32 {
    draw_node_borders_blended(
        pixmap,
        clips,
        rect,
        radii,
        borders_px,
        border_rgba,
        clip_rect_px,
        transform,
        tiny_skia::BlendMode::SourceOver,
    )
}

/// Paints uniform or per-side inset borders with an explicit [`tiny_skia::BlendMode`].
#[allow(clippy::too_many_arguments, clippy::too_many_lines)]
pub fn draw_node_borders_blended(
    pixmap: &mut tiny_skia::Pixmap,
    clips: &mut ClipMaskPool,
    rect: [f32; 4],
    radii: [f32; 4],
    borders_px: [f32; 4],
    border_rgba: [u8; 4],
    clip_rect_px: [f32; 4],
    transform: Transform2D,
    blend_mode: tiny_skia::BlendMode,
) -> u32 {
    if clips.is_empty()
        || border_rgba[3] == 0
        || !has_any_border(borders_px)
        || rect[2] <= 0.0
        || rect[3] <= 0.0
    {
        return 0;
    }

    let width = pixmap.width();
    let height = pixmap.height();
    let [x, y, w, h] = rect;
    let bt = borders_px[0].max(0.0);
    let br = borders_px[1].max(0.0);
    let bb = borders_px[2].max(0.0);
    let bl = borders_px[3].max(0.0);

    let inner_w = w - bl - br;
    let inner_h = h - bt - bb;
    let aabb = transformed_rect_aabb(rect, transform);

    // 1. Collapsed inner rect: fill the entire outer rounded rect with border color.
    if inner_w <= 0.0 || inner_h <= 0.0 {
        if let Some(outer_path) = build_rounded_rect_path(rect, radii) {
            let mask = match clips.effective_mask_for(clip_rect_px, aabb, width, height) {
                MaskOutcome::None => None,
                MaskOutcome::Mask(clip_mask) => Some(clip_mask),
                MaskOutcome::Empty => return 0,
            };
            let paint = solid_paint_blended(border_rgba, blend_mode);
            pixmap.fill_path(
                &outer_path,
                &paint,
                tiny_skia::FillRule::Winding,
                to_skia_transform(transform),
                mask,
            );
            return 1;
        }
        return 0;
    }

    // 1b. Hollow-interior clip cull: if `clip_rect_px` lies strictly inside the inner cutout
    //     (away from all 4 border edges and corner arcs), this border paints zero pixels.
    if transform.is_axis_aligned() && transform.a >= 0.0 && transform.d >= 0.0 {
        let inner_mapped = if transform.is_identity() {
            [x + bl, y + bt, inner_w, inner_h]
        } else {
            [
                transform.a.mul_add(x + bl, transform.tx),
                transform.d.mul_add(y + bt, transform.ty),
                (inner_w * transform.a).abs(),
                (inner_h * transform.d).abs(),
            ]
        };
        let scale_r = if transform.is_identity() {
            1.0
        } else {
            transform.a.max(transform.d)
        };
        let inner_radii_bound = [
            radii[0] * scale_r,
            radii[1] * scale_r,
            radii[2] * scale_r,
            radii[3] * scale_r,
        ];
        if clip_strictly_inside_rounded_rect(inner_mapped, inner_radii_bound, clip_rect_px) {
            return 0;
        }
    }

    // 2. Axis-aligned unrounded fast path: up to 4 exact non-overlapping edge rects.
    if radii_are_zero(radii) && transform.is_axis_aligned() {
        let mut count = 0_u32;
        let edges = [
            if bt > 0.0 { Some([x, y, w, bt]) } else { None },
            if bb > 0.0 {
                Some([x, y + h - bb, w, bb])
            } else {
                None
            },
            if bl > 0.0 {
                Some([x, y + bt, bl, inner_h])
            } else {
                None
            },
            if br > 0.0 {
                Some([x + w - br, y + bt, br, inner_h])
            } else {
                None
            },
        ];
        let use_fast_rect = blend_mode == tiny_skia::BlendMode::SourceOver
            && clips.active_mask().is_none()
            && transform.a >= 0.0
            && transform.d >= 0.0
            && is_near_int(clip_rect_px[0])
            && is_near_int(clip_rect_px[1])
            && is_near_int(clip_rect_px[2])
            && is_near_int(clip_rect_px[3]);
        let premul = premul_from_rgba8(border_rgba);
        let paint = solid_paint_blended(border_rgba, blend_mode);
        let skia_xform = to_skia_transform(transform);
        for edge in edges.into_iter().flatten() {
            if edge[2] <= 0.0 || edge[3] <= 0.0 {
                continue;
            }
            let mapped = if transform.is_identity() {
                edge
            } else {
                [
                    transform.a.mul_add(edge[0], transform.tx),
                    transform.d.mul_add(edge[1], transform.ty),
                    (edge[2] * transform.a).abs(),
                    (edge[3] * transform.d).abs(),
                ]
            };
            if use_fast_rect
                && is_near_int(mapped[0])
                && is_near_int(mapped[1])
                && is_near_int(mapped[2])
                && is_near_int(mapped[3])
            {
                if fill_solid_rect_fast(pixmap, mapped, clip_rect_px, premul) {
                    count += 1;
                }
            } else if let Some(path) = build_rounded_rect_path(edge, [0.0; 4]) {
                let edge_aabb = transformed_rect_aabb(edge, transform);
                let mask = match clips.effective_mask_for(clip_rect_px, edge_aabb, width, height) {
                    MaskOutcome::None => None,
                    MaskOutcome::Mask(clip_mask) => Some(clip_mask),
                    MaskOutcome::Empty => continue,
                };
                pixmap.fill_path(
                    &path,
                    &paint,
                    tiny_skia::FillRule::Winding,
                    skia_xform,
                    mask,
                );
                count += 1;
            }
        }
        return count;
    }

    let has_zero_side = bt <= 0.0 || br <= 0.0 || bb <= 0.0 || bl <= 0.0;
    let paint = solid_paint_blended(border_rgba, blend_mode);
    let skia_xform = to_skia_transform(transform);
    let max_r = (w * 0.5).min(h * 0.5).max(0.0);
    let clamped_r = [
        radii[0].clamp(0.0, max_r),
        radii[1].clamp(0.0, max_r),
        radii[2].clamp(0.0, max_r),
        radii[3].clamp(0.0, max_r),
    ];

    // 3. Rounded asymmetric borders with any zero-width side: clip to the outer rounded rect and
    //    outset zero-width sides of the inner cutout by +2 px (eliminating phantom AA hairlines at
    //    fractional HiDPI scales).
    if has_asymmetric_borders(borders_px) && has_zero_side {
        let Some(outer_path) = build_rounded_rect_path(rect, clamped_r) else {
            return 0;
        };
        let Some(outer_mask) =
            clips.build_shape_clip_mask(&outer_path, transform, aabb, clip_rect_px, width, height)
        else {
            return 0;
        };
        let in_top = if bt > 0.0 {
            y + bt
        } else {
            y - ZERO_BORDER_OUTSET_PX
        };
        let in_right = if br > 0.0 {
            x + w - br
        } else {
            x + w + ZERO_BORDER_OUTSET_PX
        };
        let in_bot = if bb > 0.0 {
            y + h - bb
        } else {
            y + h + ZERO_BORDER_OUTSET_PX
        };
        let in_left = if bl > 0.0 {
            x + bl
        } else {
            x - ZERO_BORDER_OUTSET_PX
        };

        let mut pb = tiny_skia::PathBuilder::new();
        if let Some(exp) = tiny_skia::Rect::from_xywh(x - 4.0, y - 4.0, w + 8.0, h + 8.0) {
            pb.push_rect(exp);
        }
        let cutout_w = (in_right - in_left).max(0.0);
        let cutout_h = (in_bot - in_top).max(0.0);
        if cutout_w > 0.0 && cutout_h > 0.0 {
            let corner_ell = |r: f32, bh: f32, bv: f32| -> [f32; 2] {
                if bh <= 0.0 && bv <= 0.0 {
                    [0.0, 0.0]
                } else {
                    let rx = if bh > 0.0 {
                        (r - bh).max(0.0)
                    } else if r > 0.0 {
                        r + ZERO_BORDER_OUTSET_PX
                    } else {
                        0.0
                    };
                    let ry = if bv > 0.0 {
                        (r - bv).max(0.0)
                    } else if r > 0.0 {
                        r + ZERO_BORDER_OUTSET_PX
                    } else {
                        0.0
                    };
                    [rx, ry]
                }
            };
            let ell_radii = [
                corner_ell(clamped_r[0], bl, bt),
                corner_ell(clamped_r[1], br, bt),
                corner_ell(clamped_r[2], br, bb),
                corner_ell(clamped_r[3], bl, bb),
            ];
            push_elliptical_rounded_rect(&mut pb, [in_left, in_top, cutout_w, cutout_h], ell_radii);
        }
        if let Some(ring) = pb.finish() {
            pixmap.fill_path(
                &ring,
                &paint,
                tiny_skia::FillRule::EvenOdd,
                skia_xform,
                Some(outer_mask),
            );
            return 1;
        }
        return 0;
    }

    // 4. Uniform or all-positive rounded borders: EvenOdd ring path (outer + inset inner).
    let mut pb = tiny_skia::PathBuilder::new();
    push_elliptical_rounded_rect(
        &mut pb,
        rect,
        [
            [clamped_r[0], clamped_r[0]],
            [clamped_r[1], clamped_r[1]],
            [clamped_r[2], clamped_r[2]],
            [clamped_r[3], clamped_r[3]],
        ],
    );
    let inner_radii = if has_asymmetric_borders(borders_px) {
        [
            [(clamped_r[0] - bl).max(0.0), (clamped_r[0] - bt).max(0.0)],
            [(clamped_r[1] - br).max(0.0), (clamped_r[1] - bt).max(0.0)],
            [(clamped_r[2] - br).max(0.0), (clamped_r[2] - bb).max(0.0)],
            [(clamped_r[3] - bl).max(0.0), (clamped_r[3] - bb).max(0.0)],
        ]
    } else {
        let ir = compute_inner_radii_per_side(clamped_r, borders_px);
        [
            [ir[0], ir[0]],
            [ir[1], ir[1]],
            [ir[2], ir[2]],
            [ir[3], ir[3]],
        ]
    };
    push_elliptical_rounded_rect(&mut pb, [x + bl, y + bt, inner_w, inner_h], inner_radii);
    pb.finish().map_or(0, |ring| {
        let mask = match clips.effective_mask_for(clip_rect_px, aabb, width, height) {
            MaskOutcome::None => None,
            MaskOutcome::Mask(clip_mask) => Some(clip_mask),
            MaskOutcome::Empty => return 0,
        };
        pixmap.fill_path(
            &ring,
            &paint,
            tiny_skia::FillRule::EvenOdd,
            skia_xform,
            mask,
        );
        1
    })
}

/// Paints a simplified outer drop shadow (offset spread-expanded rounded rect with blur-attenuated
/// alpha, zero multi-pass blur allocations).
#[allow(clippy::too_many_arguments)]
pub fn draw_simplified_shadow(
    pixmap: &mut tiny_skia::Pixmap,
    clips: &mut ClipMaskPool,
    rect: [f32; 4],
    radii: [f32; 4],
    offset_px: [f32; 2],
    blur_px: f32,
    spread_px: f32,
    color_rgba: [u8; 4],
    clip_rect_px: [f32; 4],
    transform: Transform2D,
) -> u32 {
    if color_rgba[3] == 0 || rect[2] <= 0.0 || rect[3] <= 0.0 {
        return 0;
    }
    let expand = blur_px.mul_add(0.35, spread_px);
    let sw = rect[2] + expand * 2.0;
    let sh = rect[3] + expand * 2.0;
    if sw <= 0.0 || sh <= 0.0 {
        return 0;
    }
    let shadow_rect = [
        rect[0] + offset_px[0] - expand,
        rect[1] + offset_px[1] - expand,
        sw,
        sh,
    ];
    let shadow_radii = [
        (radii[0] + expand).max(0.0),
        (radii[1] + expand).max(0.0),
        (radii[2] + expand).max(0.0),
        (radii[3] + expand).max(0.0),
    ];
    let blur_atten = 1.0 / blur_px.mul_add(0.04, 1.0);
    let alpha = (f32::from(color_rgba[3]) * blur_atten)
        .round()
        .clamp(0.0, 255.0) as u8;
    if alpha == 0 {
        return 0;
    }
    let Some(path) = build_rounded_rect_path(shadow_rect, shadow_radii) else {
        return 0;
    };
    let aabb = transformed_rect_aabb(shadow_rect, transform);
    let mask = match clips.effective_mask_for(clip_rect_px, aabb, pixmap.width(), pixmap.height()) {
        MaskOutcome::None => None,
        MaskOutcome::Mask(m) => Some(m),
        MaskOutcome::Empty => return 0,
    };
    let paint = solid_paint([color_rgba[0], color_rgba[1], color_rgba[2], alpha]);
    pixmap.fill_path(
        &path,
        &paint,
        tiny_skia::FillRule::Winding,
        to_skia_transform(transform),
        mask,
    );
    1
}

#[inline]
fn premul_from_rgba8(rgba: [u8; 4]) -> [u8; 4] {
    let a = rgba[3];
    if a == 255 {
        rgba
    } else if a == 0 {
        [0, 0, 0, 0]
    } else {
        let a16 = u16::from(a);
        [
            div255_u16(u16::from(rgba[0]) * a16),
            div255_u16(u16::from(rgba[1]) * a16),
            div255_u16(u16::from(rgba[2]) * a16),
            a,
        ]
    }
}
