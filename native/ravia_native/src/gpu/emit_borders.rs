//! Per-side physical border snapping, inner corner radius computation, and node content dispatch
//! extracted from [`super`] to keep `gpu/mod.rs` modular and well under the 1,000-line ceiling.

use crate::abi::{
    ValidatedFramePacket, ELEMENT_KIND_GPU_VIEWPORT, ELEMENT_KIND_IMAGE, ELEMENT_KIND_NATIVE_HOST,
    ELEMENT_KIND_TEXT, ELEMENT_KIND_VIDEO,
};
use crate::abi_m4b::ELEMENT_KIND_ICON;
use crate::abi_m5a::ELEMENT_KIND_RICH_TEXT;
use crate::abi_m5b1::ELEMENT_KIND_CANVAS;
use crate::layout::RaviaContext;
pub(super) use crate::paint_common::{
    compute_inner_radii_per_side, has_any_border, has_asymmetric_borders, resolve_logical_borders,
    resolve_node_borders_px,
};

use super::transform::Transform2D;
use super::SharedRenderer;

impl SharedRenderer {
    #[allow(clippy::too_many_arguments)]
    pub(super) fn emit_node_content(
        &mut self,
        ctx: &mut RaviaContext,
        packet: &ValidatedFramePacket<'_>,
        idx: usize,
        borders_px: [f32; 4],
        radii_px: [f32; 4],
        content_clip: [f32; 4],
        intersects_clip: bool,
        transform: Transform2D,
        effective_opacity: f32,
        packed_fx: u32,
        use_affine: bool,
        ambient_rtl: bool,
        glyph_count: &mut u32,
    ) {
        let node = &packet.nodes[idx];
        if (node.kind == ELEMENT_KIND_TEXT || node.kind == ELEMENT_KIND_RICH_TEXT)
            && node.text_utf8_length > 0
        {
            self.emit_node_text(
                ctx,
                packet,
                idx,
                content_clip,
                transform,
                packed_fx,
                use_affine,
                ambient_rtl,
                glyph_count,
            );
        } else if node.kind == ELEMENT_KIND_ICON && intersects_clip {
            self.emit_node_icon(
                ctx,
                packet,
                idx,
                content_clip,
                transform,
                packed_fx,
                use_affine,
                glyph_count,
            );
        } else if node.kind == ELEMENT_KIND_IMAGE && intersects_clip {
            self.emit_node_image(
                ctx,
                packet,
                idx,
                borders_px,
                radii_px,
                content_clip,
                transform,
                effective_opacity,
                packed_fx,
                use_affine,
            );
        } else if node.kind == ELEMENT_KIND_GPU_VIEWPORT && intersects_clip {
            self.emit_node_viewport(
                packet,
                idx,
                borders_px,
                radii_px,
                content_clip,
                transform,
                packed_fx,
                use_affine,
            );
        } else if node.kind == ELEMENT_KIND_VIDEO && intersects_clip {
            self.emit_node_video(
                packet,
                idx,
                borders_px,
                radii_px,
                content_clip,
                transform,
                packed_fx,
                use_affine,
            );
        } else if node.kind == ELEMENT_KIND_NATIVE_HOST {
            self.emit_node_native_host(
                packet,
                idx,
                borders_px,
                radii_px,
                content_clip,
                transform,
                packed_fx,
            );
        } else if node.kind == ELEMENT_KIND_CANVAS && intersects_clip {
            self.emit_node_canvas(
                ctx,
                packet,
                idx,
                content_clip,
                transform,
                effective_opacity,
                packed_fx,
                use_affine,
                glyph_count,
            );
        }
    }
}
