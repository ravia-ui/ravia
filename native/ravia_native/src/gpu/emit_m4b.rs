//! `M4b.1` single-pass GPU instance emitters for monochrome `<Icon>` (`KIND_GLYPH`) and
//! rounded-box-clipped SDF Material tap-ripples (`KIND_RIPPLE = 4`).

use crate::abi::ValidatedFramePacket;
use crate::layout::{PhysicalRect, RaviaContext};

use super::transform::{pack_opacity_and_rotation, Transform2D};
use super::{BatchKind, PrimitiveInstance, SharedRenderer, KIND_GLYPH};

/// WGSL primitive kind discriminant for single-pass rounded-box-clipped circular SDF tap-ripples.
pub(super) const KIND_RIPPLE: u32 = 4;

impl SharedRenderer {
    /// Emits active [`crate::abi_m4b::RippleEffect`] instances targeting `node_index` inside
    /// `BatchKind::Primary` right after the background quad and before content/borders.
    #[allow(clippy::too_many_arguments)]
    pub(super) fn emit_node_ripples(
        &mut self,
        packet: &ValidatedFramePacket<'_>,
        node_index: u32,
        phys: PhysicalRect,
        radii_px: [f32; 4],
        effect_scale: f32,
        effective_opacity: f32,
        rotation_radians: f32,
        clip_rect_px: [f32; 4],
        intersects_clip: bool,
    ) {
        if packet.ripples.is_empty() || !intersects_clip || phys.width <= 0.0 || phys.height <= 0.0
        {
            return;
        }

        for ripple in packet.ripples {
            if ripple.target_node_index != node_index || !ripple.color.is_visible() {
                continue;
            }
            let alpha = if ripple.alpha.is_finite() {
                ripple.alpha.clamp(0.0, 1.0)
            } else {
                0.0
            };
            let combined_opacity = alpha * effective_opacity;
            if combined_opacity <= 0.001 {
                continue;
            }
            let radius_px = if ripple.radius_pt.is_finite() && ripple.radius_pt > 0.0 {
                ripple.radius_pt * effect_scale
            } else {
                0.0
            };
            if radius_px <= 0.0 {
                continue;
            }
            let softness_px = if ripple.softness_pt.is_finite() && ripple.softness_pt > 0.0 {
                (ripple.softness_pt * effect_scale).max(1.0)
            } else {
                2.0
            };
            let u = if ripple.origin_u.is_finite() {
                ripple.origin_u.clamp(0.0, 1.0)
            } else {
                0.5
            };
            let v = if ripple.origin_v.is_finite() {
                ripple.origin_v.clamp(0.0, 1.0)
            } else {
                0.5
            };
            let local_origin_x = (u - 0.5) * phys.width;
            let local_origin_y = (v - 0.5) * phys.height;
            let tag = KIND_RIPPLE | (ripple.color.gpu_palette_tag() << 8);
            let packed_fx = pack_opacity_and_rotation(combined_opacity, rotation_radians);
            self.push_instance(
                PrimitiveInstance {
                    rect_px: [phys.x, phys.y, phys.width, phys.height],
                    radii_or_uv: radii_px,
                    clip_rect_px,
                    params: [local_origin_x, local_origin_y, radius_px, softness_px],
                    packed_colors: [tag, ripple.color.literal_rgba8, 0, packed_fx],
                },
                BatchKind::Primary,
            );
        }
    }

    /// Rasterizes (at unscaled `layout_box * dpi_scale` to avoid atlas thrashing during scale
    /// animations) and emits a single `KIND_GLYPH` instance for an [`crate::abi_m4b::ELEMENT_KIND_ICON`] node.
    #[allow(clippy::too_many_arguments)]
    pub(super) fn emit_node_icon(
        &mut self,
        ctx: &mut RaviaContext,
        packet: &ValidatedFramePacket<'_>,
        idx: usize,
        content_clip: [f32; 4],
        transform: Transform2D,
        packed_fx: u32,
        glyph_count: &mut u32,
    ) {
        let node = &packet.nodes[idx];
        let style = &node.style;
        if !style.text_color.is_visible() {
            return;
        }

        let box_ref = &packet.layout_boxes_out[idx];
        if box_ref.width <= 0.0 || box_ref.height <= 0.0 {
            return;
        }

        let scale = packet.dpi_scale;
        let pad_l = finite_non_neg_val(style.padding.left);
        let pad_r = finite_non_neg_val(style.padding.right);
        let pad_t = finite_non_neg_val(style.padding.top);
        let pad_b = finite_non_neg_val(style.padding.bottom);
        let border = finite_non_neg_val(style.border_width);

        let inner_x = box_ref.x + border + pad_l;
        let inner_y = box_ref.y + border + pad_t;
        let inner_w = (2.0_f32.mul_add(-border, box_ref.width) - pad_l - pad_r).max(0.0);
        let inner_h = (2.0_f32.mul_add(-border, box_ref.height) - pad_t - pad_b).max(0.0);
        if inner_w <= 0.0 || inner_h <= 0.0 {
            return;
        }

        // Rasterize at unscaled logical_size * dpi_scale so `active:scale-95` / `ScaleFade`
        // animations never re-rasterize or thrash the glyph atlas.
        let raster_w = (inner_w * scale).round().max(1.0) as u32;
        let raster_h = (inner_h * scale).round().max(1.0) as u32;
        let (builtin_id, custom_path) = if node.text_utf8_length > 0 {
            (0_u32, packet.node_text(node))
        } else {
            (node.text_utf8_offset, "")
        };

        let Some(sprite) = ctx.atlas_mut().get_or_rasterize_icon(
            builtin_id,
            custom_path,
            raster_w,
            raster_h,
            style.font_size,
            style.line_height,
        ) else {
            return;
        };

        let unscaled_rect = [
            inner_x * scale,
            inner_y * scale,
            inner_w * scale,
            inner_h * scale,
        ];
        let (rx, ry, rw, rh) = if transform.is_identity() {
            (
                unscaled_rect[0].round(),
                unscaled_rect[1].round(),
                unscaled_rect[2].round().max(1.0),
                unscaled_rect[3].round().max(1.0),
            )
        } else {
            let [cx, cy] = transform.transform_point(
                unscaled_rect[2].mul_add(0.5, unscaled_rect[0]),
                unscaled_rect[3].mul_add(0.5, unscaled_rect[1]),
            );
            let sw = (unscaled_rect[2] * transform.scale_x()).max(0.0);
            let sh = (unscaled_rect[3] * transform.scale_y()).max(0.0);
            (cx - sw * 0.5, cy - sh * 0.5, sw, sh)
        };

        if rw <= 0.0 || rh <= 0.0 {
            return;
        }

        let tag = KIND_GLYPH | (style.text_color.gpu_palette_tag() << 8);
        self.push_instance(
            PrimitiveInstance {
                rect_px: [rx, ry, rw, rh],
                radii_or_uv: sprite.uv,
                clip_rect_px: content_clip,
                params: [0.0; 4],
                packed_colors: [tag, style.text_color.literal_rgba8, 0, packed_fx],
            },
            BatchKind::Primary,
        );
        *glyph_count = glyph_count.saturating_add(1);
    }
}

#[inline]
const fn finite_non_neg_val(v: f32) -> f32 {
    if v.is_finite() && v > 0.0 {
        v
    } else {
        0.0
    }
}
