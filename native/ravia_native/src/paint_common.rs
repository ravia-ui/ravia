//! `wgpu`-free shared paint-preparation math used identically by both the GPU renderer (`gpu/`)
//! and the built-in CPU software renderer (`software/`).
//!
//! Contains strictly items invoked by both backends so `--no-default-features` and mobile builds
//! (where `software/` is compiled out) compile with zero dead code.

use crate::abi::{
    ColorToken, LayoutBox, RaviaImageHandle, Style, ThemePalette, ValidatedFramePacket,
    IMAGE_FIT_CONTAIN, IMAGE_FIT_COVER, IMAGE_FIT_NONE, LITERAL_PALETTE_SENTINEL,
    STYLE_FLAG_ACTIVE_MOTION_NO_SNAP, THEME_ALPHA_SCALE_FLAG, THEME_SLOT_COUNT,
};
use crate::abi_m13::GpuFxDescriptor;
use crate::abi_m5a2::ImageCrop;
use crate::abi_m5b1::{
    CanvasPoint, CANVAS_PATH_VERB_CLOSE, CANVAS_PATH_VERB_CUBIC_TO, CANVAS_PATH_VERB_LINE_TO,
    CANVAS_PATH_VERB_MOVE_TO, CANVAS_PATH_VERB_QUAD_TO,
};
use crate::abi_m6c::{NodeEffectExt, NODE_EFFECT_FLAG_HERO_OVERLAY};
use crate::abi_m7a::NodeLayoutExt;
use crate::gpu::transform::{aabb_intersects_clip, Transform2D};
use crate::layout::{snap_hairline, snap_rect, PhysicalRect};

/// Theme palette index of `ThemeColorId::Surface` (`2`) for `O(1)` live capability-disabled fallbacks.
pub const THEME_COLOR_ID_SURFACE: u16 = 2;

/// Theme-indexed `ThemeColorId::Surface` fallback [`ColorToken`].
pub const SURFACE_FALLBACK_TOKEN: ColorToken = ColorToken {
    palette_index: THEME_COLOR_ID_SURFACE,
    reserved: 0,
    literal_rgba8: 0,
};

/// Minimum opaque-like alpha byte (`240 / 255 ≈ 0.941`) used when auto-degrading translucent
/// `BackdropFilter` surfaces without an explicit `backdrop_fallback_color`.
const REDUCED_TRANSPARENCY_MIN_ALPHA_U8: u32 = 240;

/// Context-namespaced image cache key so handles from distinct [`crate::layout::RaviaContext`]
/// instances (which each allocate local handles starting at `(1, 1)`) never collide in a shared renderer.
#[derive(Copy, Clone, Debug, Eq, PartialEq, Ord, PartialOrd)]
pub struct ContextImageKey {
    /// Monotonic identifier of the owning `RaviaContext`.
    pub context_id: u64,
    /// Context-local generation-tagged image handle.
    pub handle: RaviaImageHandle,
}

/// Clamps non-finite or negative scalars to `0.0`.
#[inline]
#[must_use]
pub const fn finite_non_neg(v: f32) -> f32 {
    if v.is_finite() && v > 0.0 {
        v
    } else {
        0.0
    }
}

/// Resolves a [`ColorToken`] to perceptual sRGB `[r, g, b, a]` in `[0.0, 1.0]` matching
/// `primitives.wgsl::resolve_color`, including [`THEME_ALPHA_SCALE_FLAG`] (`0x100`) modulation.
#[inline]
#[must_use]
pub fn resolve_color_token(token: ColorToken, palette: &ThemePalette) -> [f32; 4] {
    let idx = usize::from(token.palette_index);
    if idx < THEME_SLOT_COUNT {
        let mut c = palette.colors[idx];
        if (token.literal_rgba8 & THEME_ALPHA_SCALE_FLAG) != 0 {
            let alpha_scale = ((token.literal_rgba8 & 0xFF) as f32) / 255.0;
            c[3] *= alpha_scale;
        }
        return c;
    }
    let packed = token.literal_rgba8;
    [
        (((packed >> 24) & 0xFF) as f32) / 255.0,
        (((packed >> 16) & 0xFF) as f32) / 255.0,
        (((packed >> 8) & 0xFF) as f32) / 255.0,
        ((packed & 0xFF) as f32) / 255.0,
    ]
}

/// Decodes logical `[top, right, bottom, left]` border widths for a node (honoring
/// [`NodeLayoutExt::has_per_side_borders`] when present).
#[inline]
#[must_use]
pub fn resolve_logical_borders(style: &Style, layout_ext: Option<&NodeLayoutExt>) -> [f32; 4] {
    layout_ext.map_or_else(
        || NodeLayoutExt::default().resolved_border_widths(style.border_width),
        |le| le.resolved_border_widths(style.border_width),
    )
}

/// Resolves per-side physical border widths `[top, right, bottom, left]` by individually snapping
/// each non-zero side with [`snap_hairline`].
///
/// Returns `(local_or_scaled_borders_px, screen_borders_px)`.
#[inline]
#[must_use]
pub fn resolve_node_borders_px(
    style: &Style,
    layout_ext: Option<&NodeLayoutExt>,
    scale: f32,
    uniform_scale: f32,
    no_snap: bool,
    use_affine: bool,
) -> ([f32; 4], [f32; 4]) {
    let logical = resolve_logical_borders(style, layout_ext);
    let local = [
        snap_hairline(logical[0], scale, no_snap),
        snap_hairline(logical[1], scale, no_snap),
        snap_hairline(logical[2], scale, no_snap),
        snap_hairline(logical[3], scale, no_snap),
    ];
    let screen = [
        local[0] * uniform_scale,
        local[1] * uniform_scale,
        local[2] * uniform_scale,
        local[3] * uniform_scale,
    ];
    let borders_px = if use_affine { local } else { screen };
    (borders_px, screen)
}

/// Returns `true` when at least one side of `borders_px` (`[top, right, bottom, left]`) is positive.
#[inline]
#[must_use]
pub fn has_any_border(borders_px: [f32; 4]) -> bool {
    borders_px[0] > 0.0 || borders_px[1] > 0.0 || borders_px[2] > 0.0 || borders_px[3] > 0.0
}

/// Returns `true` when `borders_px` has at least one positive side and the four sides are not all equal.
#[inline]
#[must_use]
pub fn has_asymmetric_borders(borders_px: [f32; 4]) -> bool {
    let b0 = borders_px[0].to_bits();
    has_any_border(borders_px)
        && !(b0 == borders_px[1].to_bits()
            && b0 == borders_px[2].to_bits()
            && b0 == borders_px[3].to_bits())
}

/// Computes per-corner inner radii `[tl, tr, br, bl]` under per-side borders.
///
/// Uses `(r - min(b_h, b_v)).max(0.0)`, guaranteeing zero corner poke-out while remaining
/// bit-identical to `(r - b).max(0.0)` on uniform borders.
#[inline]
#[must_use]
pub fn compute_inner_radii_per_side(outer_radii_px: [f32; 4], borders_px: [f32; 4]) -> [f32; 4] {
    let bt = borders_px[0].max(0.0);
    let br = borders_px[1].max(0.0);
    let bb = borders_px[2].max(0.0);
    let bl = borders_px[3].max(0.0);
    [
        (outer_radii_px[0] - bl.min(bt)).max(0.0),
        (outer_radii_px[1] - br.min(bt)).max(0.0),
        (outer_radii_px[2] - br.min(bb)).max(0.0),
        (outer_radii_px[3] - bl.min(bb)).max(0.0),
    ]
}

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

/// Computes the fitted physical destination rectangle and cropped UV rectangle for media nodes.
///
/// Honors optional `M5a.2` [`ImageCrop`] (`SourceRect` pre-crop + normalized `[0, 1]` focal point
/// and edge-clamped zoom `[1, 16]`).
#[must_use]
pub fn compute_fitted_image_rect_and_uv(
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
pub fn compute_content_clip(
    style: &Style,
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

/// Computes the inset physical content rect, transformed rect, inner radii, and clip for media nodes.
#[allow(clippy::too_many_arguments)]
#[must_use]
pub(crate) fn compute_media_box(
    packet: &ValidatedFramePacket<'_>,
    node_index: usize,
    borders_px: [f32; 4],
    outer_radii_px: [f32; 4],
    clip_rect_px: [f32; 4],
    transform: Transform2D,
    clip_to_unrotated: bool,
    use_affine: bool,
) -> Option<(PhysicalRect, PhysicalRect, [f32; 4], [f32; 4])> {
    let node = &packet.nodes[node_index];
    let layout_box = &packet.layout_boxes_out[node_index];
    let style = &node.style;
    let scale = packet.dpi_scale;
    let no_snap = (style.flags & STYLE_FLAG_ACTIVE_MOTION_NO_SNAP) != 0 || !transform.is_identity();
    let borders_logical = resolve_logical_borders(style, packet.node_layout_ext(node_index));
    let pad_left = finite_non_neg(style.padding.left) + borders_logical[3];
    let pad_right = finite_non_neg(style.padding.right) + borders_logical[1];
    let pad_top = finite_non_neg(style.padding.top) + borders_logical[0];
    let pad_bottom = finite_non_neg(style.padding.bottom) + borders_logical[2];
    let content_box = LayoutBox {
        x: layout_box.x + pad_left,
        y: layout_box.y + pad_top,
        width: layout_box.width - (pad_left + pad_right),
        height: layout_box.height - (pad_top + pad_bottom),
        content_width: layout_box.content_width,
        content_height: layout_box.content_height,
    };
    if content_box.width <= 0.0 || content_box.height <= 0.0 {
        return None;
    }
    let local_content_phys = snap_rect(&content_box, scale, no_snap);
    if local_content_phys.width <= 0.0 || local_content_phys.height <= 0.0 {
        return None;
    }
    let (content_phys, aabb) = transform.map_physical_rect_for_gpu(local_content_phys, use_affine);
    if content_phys.width <= 0.0 || content_phys.height <= 0.0 {
        return None;
    }
    let bounds = if clip_to_unrotated {
        [
            content_phys.x,
            content_phys.y,
            content_phys.x + content_phys.width,
            content_phys.y + content_phys.height,
        ]
    } else {
        aabb
    };
    let media_clip = [
        clip_rect_px[0].max(bounds[0]),
        clip_rect_px[1].max(bounds[1]),
        clip_rect_px[2].min(bounds[2]),
        clip_rect_px[3].min(bounds[3]),
    ];
    if media_clip[2] <= media_clip[0] || media_clip[3] <= media_clip[1] {
        return None;
    }
    let inner_radii = compute_inner_radii_per_side(outer_radii_px, borders_px);
    Some((local_content_phys, content_phys, inner_radii, media_clip))
}

/// Computes the visible logical and local physical text content box after padding and borders.
///
/// Returns `None` when empty or completely outside `clip_rect_px`.
#[must_use]
pub(crate) fn compute_visible_text_content_box(
    layout_box: &LayoutBox,
    style: &Style,
    borders_logical: [f32; 4],
    scale: f32,
    clip_rect_px: [f32; 4],
    transform: Transform2D,
) -> Option<(LayoutBox, PhysicalRect)> {
    let no_snap = (style.flags & STYLE_FLAG_ACTIVE_MOTION_NO_SNAP) != 0 || !transform.is_identity();
    let pad_left = finite_non_neg(style.padding.left) + borders_logical[3];
    let pad_right = finite_non_neg(style.padding.right) + borders_logical[1];
    let pad_top = finite_non_neg(style.padding.top) + borders_logical[0];
    let pad_bottom = finite_non_neg(style.padding.bottom) + borders_logical[2];
    let content_box = LayoutBox {
        x: layout_box.x + pad_left,
        y: layout_box.y + pad_top,
        width: layout_box.width - (pad_left + pad_right),
        height: layout_box.height - (pad_top + pad_bottom),
        content_width: layout_box.content_width,
        content_height: layout_box.content_height,
    };
    let local_content_phys = snap_rect(&content_box, scale, no_snap);
    let (_, transformed_aabb) = transform.map_physical_rect(local_content_phys);
    if content_box.width <= 0.0
        || content_box.height <= 0.0
        || local_content_phys.width <= 0.0
        || local_content_phys.height <= 0.0
        || !aabb_intersects_clip(transformed_aabb, clip_rect_px)
    {
        return None;
    }
    Some((content_box, local_content_phys))
}

/// Returns `true` when `node_index` carries the Pass-2 `NODE_EFFECT_FLAG_HERO_OVERLAY` flag.
#[inline]
#[must_use]
pub fn is_node_hero_overlay(packet: &ValidatedFramePacket<'_>, node_index: usize) -> bool {
    packet
        .node_effect(node_index)
        .is_some_and(|fx| (fx.flags & NODE_EFFECT_FLAG_HERO_OVERLAY) != 0)
}

/// Resolves the `O(1)` theme-palette-preserving fallback background for degraded backdrop surfaces.
///
/// Used when `BackdropFilter` or Liquid/Fluted Glass degrades under
/// `FRAME_FLAG_REDUCED_TRANSPARENCY`, `NODE_EFFECT_FLAG_BACKDROP_FALLBACK_SOLID`, or disabled
/// `M14` capabilities.
#[inline]
#[must_use]
pub const fn resolve_degraded_backdrop_background(
    fx: &NodeEffectExt,
    base_bg: ColorToken,
    use_surface_fallback: bool,
) -> ColorToken {
    if fx.backdrop_fallback_color.is_visible() {
        return fx.backdrop_fallback_color;
    }
    if !base_bg.is_visible() {
        return if use_surface_fallback {
            SURFACE_FALLBACK_TOKEN
        } else {
            base_bg
        };
    }
    if base_bg.palette_index == LITERAL_PALETTE_SENTINEL {
        let cur_a = base_bg.literal_rgba8 & 0xFF;
        let boosted_a = if cur_a > REDUCED_TRANSPARENCY_MIN_ALPHA_U8 {
            cur_a
        } else {
            REDUCED_TRANSPARENCY_MIN_ALPHA_U8
        };
        return ColorToken {
            palette_index: LITERAL_PALETTE_SENTINEL,
            reserved: 0,
            literal_rgba8: (base_bg.literal_rgba8 & 0xFFFF_FF00) | boosted_a,
        };
    }
    if (base_bg.literal_rgba8 & THEME_ALPHA_SCALE_FLAG) != 0 {
        let cur_a = base_bg.literal_rgba8 & 0xFF;
        let boosted_a = if cur_a > REDUCED_TRANSPARENCY_MIN_ALPHA_U8 {
            cur_a
        } else {
            REDUCED_TRANSPARENCY_MIN_ALPHA_U8
        };
        return ColorToken {
            palette_index: base_bg.palette_index,
            reserved: 0,
            literal_rgba8: THEME_ALPHA_SCALE_FLAG | boosted_a,
        };
    }
    base_bg
}

/// Resolves the `O(1)` theme-palette-preserving fallback fill color for a capability-disabled
/// `FX_LAYER_FILL` descriptor (`MeshGradient`, procedural FX, etc.).
#[inline]
#[must_use]
pub const fn resolve_degraded_fx_fill(desc: &GpuFxDescriptor) -> ColorToken {
    if desc.color0.is_visible() {
        desc.color0
    } else {
        SURFACE_FALLBACK_TOKEN
    }
}

/// Decodes a validated `CANVAS_OP_PATH` verb packet stream into a [`tiny_skia::Path`].
///
/// Shared verbatim between `gpu/canvas_vector.rs` and `software/canvas.rs` (`wgpu`-free).
#[must_use]
pub(crate) fn build_tiny_skia_path(points: &[CanvasPoint]) -> Option<tiny_skia::Path> {
    let mut pb = tiny_skia::PathBuilder::new();
    let mut i = 0_usize;
    while i < points.len() {
        let verb = points[i].x as u32;
        match verb {
            CANVAS_PATH_VERB_MOVE_TO => {
                let p = *points.get(i + 1)?;
                pb.move_to(p.x, p.y);
                i += 2;
            }
            CANVAS_PATH_VERB_LINE_TO => {
                let p = *points.get(i + 1)?;
                pb.line_to(p.x, p.y);
                i += 2;
            }
            CANVAS_PATH_VERB_QUAD_TO => {
                let c = *points.get(i + 1)?;
                let p = *points.get(i + 2)?;
                pb.quad_to(c.x, c.y, p.x, p.y);
                i += 3;
            }
            CANVAS_PATH_VERB_CUBIC_TO => {
                let c1 = *points.get(i + 1)?;
                let c2 = *points.get(i + 2)?;
                let p = *points.get(i + 3)?;
                pb.cubic_to(c1.x, c1.y, c2.x, c2.y, p.x, p.y);
                i += 4;
            }
            CANVAS_PATH_VERB_CLOSE => {
                pb.close();
                i += 1;
            }
            _ => return None,
        }
    }
    pb.finish()
}
