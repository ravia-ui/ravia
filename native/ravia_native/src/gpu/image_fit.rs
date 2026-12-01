//! Image aspect-fit and content-clip math extracted from `gpu/mod.rs` to keep GPU modules concise.

use crate::abi::{IMAGE_FIT_CONTAIN, IMAGE_FIT_COVER, IMAGE_FIT_NONE};
use crate::layout::PhysicalRect;

/// Computes the fitted physical destination rectangle and cropped UV rectangle for `<Image>`.
#[must_use]
pub(super) fn compute_fitted_image_rect_and_uv(
    box_px: PhysicalRect,
    natural_w: f32,
    natural_h: f32,
    dpi_scale: f32,
    uv: [f32; 4],
    fit: u8,
) -> ([f32; 4], [f32; 4]) {
    let full_rect = [box_px.x, box_px.y, box_px.width, box_px.height];
    if natural_w <= 0.0 || natural_h <= 0.0 || box_px.width <= 0.0 || box_px.height <= 0.0 {
        return (full_rect, uv);
    }

    match fit {
        IMAGE_FIT_COVER => {
            let box_aspect = box_px.width / box_px.height;
            let img_aspect = natural_w / natural_h;
            let u_span = uv[2] - uv[0];
            let v_span = uv[3] - uv[1];
            if img_aspect > box_aspect {
                let keep_frac = (box_aspect / img_aspect).clamp(0.0, 1.0);
                let crop = (1.0 - keep_frac) * 0.5 * u_span;
                (full_rect, [uv[0] + crop, uv[1], uv[2] - crop, uv[3]])
            } else if img_aspect < box_aspect {
                let keep_frac = (img_aspect / box_aspect).clamp(0.0, 1.0);
                let crop = (1.0 - keep_frac) * 0.5 * v_span;
                (full_rect, [uv[0], uv[1] + crop, uv[2], uv[3] - crop])
            } else {
                (full_rect, uv)
            }
        }
        IMAGE_FIT_CONTAIN => {
            let scale = (box_px.width / natural_w).min(box_px.height / natural_h);
            let dst_w = natural_w * scale;
            let dst_h = natural_h * scale;
            let dst_x = (box_px.width - dst_w).mul_add(0.5, box_px.x);
            let dst_y = (box_px.height - dst_h).mul_add(0.5, box_px.y);
            ([dst_x, dst_y, dst_w, dst_h], uv)
        }
        IMAGE_FIT_NONE => {
            let raw_w = natural_w * dpi_scale;
            let raw_h = natural_h * dpi_scale;
            let raw_x = (box_px.width - raw_w).mul_add(0.5, box_px.x);
            let raw_y = (box_px.height - raw_h).mul_add(0.5, box_px.y);

            // Pre-crop overflowing rect to `box_px` and proportionally inset UVs so rounded-corner
            // SDF clipping evaluates cleanly on the visible box edges.
            let x0 = raw_x.max(box_px.x);
            let y0 = raw_y.max(box_px.y);
            let x1 = (raw_x + raw_w).min(box_px.x + box_px.width);
            let y1 = (raw_y + raw_h).min(box_px.y + box_px.height);
            if x1 <= x0 || y1 <= y0 || raw_w <= 0.0 || raw_h <= 0.0 {
                return ([x0, y0, 0.0, 0.0], uv);
            }
            let u_span = uv[2] - uv[0];
            let v_span = uv[3] - uv[1];
            let u0 = ((x0 - raw_x) / raw_w)
                .clamp(0.0, 1.0)
                .mul_add(u_span, uv[0]);
            let v0 = ((y0 - raw_y) / raw_h)
                .clamp(0.0, 1.0)
                .mul_add(v_span, uv[1]);
            let u1 = ((x1 - raw_x) / raw_w)
                .clamp(0.0, 1.0)
                .mul_add(u_span, uv[0]);
            let v1 = ((y1 - raw_y) / raw_h)
                .clamp(0.0, 1.0)
                .mul_add(v_span, uv[1]);
            ([x0, y0, x1 - x0, y1 - y0], [u0, v0, u1, v1])
        }
        _ => (full_rect, uv),
    }
}

/// Computes the hierarchical physical content-clip rect inset by `border_px` along clipped axes.
#[must_use]
pub(super) fn compute_content_clip(
    style: &crate::abi::Style,
    phys: PhysicalRect,
    border_px: f32,
    clip_rect_px: [f32; 4],
) -> [f32; 4] {
    let clip_x = style.effective_overflow_x() != 0;
    let clip_y = style.effective_overflow_y() != 0;
    if !clip_x && !clip_y {
        return clip_rect_px;
    }
    let mut next = clip_rect_px;
    if clip_x {
        let clip_left = phys.x + border_px;
        let clip_right = (phys.x + phys.width - border_px).max(clip_left);
        next[0] = next[0].max(clip_left);
        next[2] = next[2].min(clip_right).max(next[0]);
    }
    if clip_y {
        let clip_top = phys.y + border_px;
        let clip_bottom = (phys.y + phys.height - border_px).max(clip_top);
        next[1] = next[1].max(clip_top);
        next[3] = next[3].min(clip_bottom).max(next[1]);
    }
    next
}
