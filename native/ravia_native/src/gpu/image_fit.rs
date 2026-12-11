//! Image aspect-fit, `M5a.2` focal-point/zoom/`SourceRect` UV crop, and content-clip math.

use crate::abi::{IMAGE_FIT_CONTAIN, IMAGE_FIT_COVER, IMAGE_FIT_NONE};
use crate::abi_m5a2::ImageCrop;
use crate::layout::PhysicalRect;

/// Maps normalized sub-window `[left, top, right, bottom]` inside `[0, 1]^2` onto `uv`.
#[inline]
fn sub_uv(uv: [f32; 4], left: f32, top: f32, right: f32, bottom: f32) -> [f32; 4] {
    let u_span = uv[2] - uv[0];
    let v_span = uv[3] - uv[1];
    [
        left.mul_add(u_span, uv[0]),
        top.mul_add(v_span, uv[1]),
        right.mul_add(u_span, uv[0]),
        bottom.mul_add(v_span, uv[1]),
    ]
}

/// Computes the edge-clamped visible UV window `[u0, v0, u1, v1]` centered on `(fx, fy)` for
/// visible fractions `(vis_u, vis_v)` in `(0, 1]`.
#[inline]
fn focal_clamped_window(fx: f32, fy: f32, vis_u: f32, vis_v: f32) -> (f32, f32, f32, f32) {
    let vu = vis_u.clamp(1e-4, 1.0);
    let vv = vis_v.clamp(1e-4, 1.0);
    let u0 = (fx - vu * 0.5).clamp(0.0, 1.0 - vu);
    let v0 = (fy - vv * 0.5).clamp(0.0, 1.0 - vv);
    (u0, v0, u0 + vu, v0 + vv)
}

/// Computes the fitted physical destination rectangle and cropped UV rectangle for `<Image>` /
/// `<SvgImage>` / `<Video>`, honoring optional `M5a.2` [`ImageCrop`] (`SourceRect` pre-crop +
/// normalized `[0, 1]` focal point & edge-clamped zoom `[1, 16]`).
#[must_use]
pub(super) fn compute_fitted_image_rect_and_uv(
    box_px: PhysicalRect,
    natural_w: f32,
    natural_h: f32,
    dpi_scale: f32,
    uv: [f32; 4],
    fit: u8,
    crop: Option<&ImageCrop>,
) -> ([f32; 4], [f32; 4]) {
    let full_rect = [box_px.x, box_px.y, box_px.width, box_px.height];
    if natural_w <= 0.0 || natural_h <= 0.0 || box_px.width <= 0.0 || box_px.height <= 0.0 {
        return (full_rect, uv);
    }

    // 1) Optional `SourceRect` pre-crop narrows the effective UV rect and natural dimensions first.
    let (eff_uv, eff_w, eff_h, fx, fy, zoom) =
        crop.map_or((uv, natural_w, natural_h, 0.5, 0.5, 1.0), |c| {
            let fx = c.focal_x.clamp(0.0, 1.0);
            let fy = c.focal_y.clamp(0.0, 1.0);
            let zoom = c.zoom.clamp(1.0, 16.0);
            if c.has_source_rect() {
                let sx = c.src_x.clamp(0.0, 1.0 - 1e-4);
                let sy = c.src_y.clamp(0.0, 1.0 - 1e-4);
                let sw = c.src_w.clamp(1e-4, (1.0 - sx).max(1e-4));
                let sh = c.src_h.clamp(1e-4, (1.0 - sy).max(1e-4));
                (
                    sub_uv(uv, sx, sy, sx + sw, sy + sh),
                    natural_w * sw,
                    natural_h * sh,
                    fx,
                    fy,
                    zoom,
                )
            } else {
                (uv, natural_w, natural_h, fx, fy, zoom)
            }
        });

    match fit {
        IMAGE_FIT_COVER => {
            let box_aspect = box_px.width / box_px.height;
            let img_aspect = eff_w / eff_h;
            let (base_u, base_v) = if img_aspect > box_aspect {
                ((box_aspect / img_aspect).clamp(0.0, 1.0), 1.0)
            } else if img_aspect < box_aspect {
                (1.0, (img_aspect / box_aspect).clamp(0.0, 1.0))
            } else {
                (1.0, 1.0)
            };
            let (wu0, wv0, wu1, wv1) = focal_clamped_window(fx, fy, base_u / zoom, base_v / zoom);
            (full_rect, sub_uv(eff_uv, wu0, wv0, wu1, wv1))
        }
        IMAGE_FIT_CONTAIN => {
            let scale = (box_px.width / eff_w).min(box_px.height / eff_h);
            let dst_w = eff_w * scale;
            let dst_h = eff_h * scale;
            let dst_x = (box_px.width - dst_w).mul_add(0.5, box_px.x);
            let dst_y = (box_px.height - dst_h).mul_add(0.5, box_px.y);
            let out_uv = if zoom > 1.0 {
                let (wu0, wv0, wu1, wv1) = focal_clamped_window(fx, fy, 1.0 / zoom, 1.0 / zoom);
                sub_uv(eff_uv, wu0, wv0, wu1, wv1)
            } else {
                eff_uv
            };
            ([dst_x, dst_y, dst_w, dst_h], out_uv)
        }
        IMAGE_FIT_NONE => {
            let raw_w = eff_w * dpi_scale * zoom;
            let raw_h = eff_h * dpi_scale * zoom;
            // Align normalized focal point `(fx, fy)` of the image to `(fx, fy)` of `box_px`
            // (at default `0.5, 0.5, 1.0`, identical to centered natural-pixel rendering).
            let raw_x = (box_px.width - raw_w).mul_add(fx, box_px.x);
            let raw_y = (box_px.height - raw_h).mul_add(fy, box_px.y);

            let x0 = raw_x.max(box_px.x);
            let y0 = raw_y.max(box_px.y);
            let x1 = (raw_x + raw_w).min(box_px.x + box_px.width);
            let y1 = (raw_y + raw_h).min(box_px.y + box_px.height);
            if x1 <= x0 || y1 <= y0 || raw_w <= 0.0 || raw_h <= 0.0 {
                return ([x0, y0, 0.0, 0.0], eff_uv);
            }
            let wu0 = ((x0 - raw_x) / raw_w).clamp(0.0, 1.0);
            let wv0 = ((y0 - raw_y) / raw_h).clamp(0.0, 1.0);
            let wu1 = ((x1 - raw_x) / raw_w).clamp(0.0, 1.0);
            let wv1 = ((y1 - raw_y) / raw_h).clamp(0.0, 1.0);
            (
                [x0, y0, x1 - x0, y1 - y0],
                sub_uv(eff_uv, wu0, wv0, wu1, wv1),
            )
        }
        _ => {
            // `IMAGE_FIT_FILL`
            let out_uv = if zoom > 1.0 {
                let (wu0, wv0, wu1, wv1) = focal_clamped_window(fx, fy, 1.0 / zoom, 1.0 / zoom);
                sub_uv(eff_uv, wu0, wv0, wu1, wv1)
            } else {
                eff_uv
            };
            (full_rect, out_uv)
        }
    }
}

/// Computes the hierarchical physical content-clip rect inset independently by per-side
/// `borders_px` (`[top, right, bottom, left]`) along clipped axes.
#[must_use]
pub(super) fn compute_content_clip(
    style: &crate::abi::Style,
    phys: PhysicalRect,
    borders_px: [f32; 4],
    clip_rect_px: [f32; 4],
) -> [f32; 4] {
    let clip_x = style.effective_overflow_x() != 0;
    let clip_y = style.effective_overflow_y() != 0;
    if !clip_x && !clip_y {
        return clip_rect_px;
    }
    let mut next = clip_rect_px;
    if clip_x {
        let clip_left = phys.x + borders_px[3].max(0.0);
        let clip_right = (phys.x + phys.width - borders_px[1].max(0.0)).max(clip_left);
        next[0] = next[0].max(clip_left);
        next[2] = next[2].min(clip_right).max(next[0]);
    }
    if clip_y {
        let clip_top = phys.y + borders_px[0].max(0.0);
        let clip_bottom = (phys.y + phys.height - borders_px[2].max(0.0)).max(clip_top);
        next[1] = next[1].max(clip_top);
        next[3] = next[3].min(clip_bottom).max(next[1]);
    }
    next
}
