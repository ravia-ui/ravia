//! Per-side physical border snapping, inner corner radius computation, and node content dispatch
//! extracted from [`super`] to keep `gpu/mod.rs` modular and well under the 1,000-line ceiling.

use crate::abi::{
    Style, ValidatedFramePacket, ELEMENT_KIND_GPU_VIEWPORT, ELEMENT_KIND_IMAGE,
    ELEMENT_KIND_NATIVE_HOST, ELEMENT_KIND_TEXT, ELEMENT_KIND_VIDEO,
};
use crate::abi_m4b::ELEMENT_KIND_ICON;
use crate::abi_m5a::ELEMENT_KIND_RICH_TEXT;
use crate::abi_m5b1::ELEMENT_KIND_CANVAS;
use crate::abi_m7a::NodeLayoutExt;
use crate::layout::{snap_hairline, RaviaContext};

use super::transform::Transform2D;
use super::SharedRenderer;

/// Decodes logical `[top, right, bottom, left]` border widths for a node (honoring
/// [`NodeLayoutExt::has_per_side_borders`] when present).
#[inline]
#[must_use]
pub(super) fn resolve_logical_borders(
    style: &Style,
    layout_ext: Option<&NodeLayoutExt>,
) -> [f32; 4] {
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
pub(super) fn resolve_node_borders_px(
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
pub(super) fn has_any_border(borders_px: [f32; 4]) -> bool {
    borders_px[0] > 0.0 || borders_px[1] > 0.0 || borders_px[2] > 0.0 || borders_px[3] > 0.0
}

/// Returns `true` when `borders_px` has at least one positive side and the four sides are not all equal.
#[inline]
#[must_use]
pub(super) fn has_asymmetric_borders(borders_px: [f32; 4]) -> bool {
    let b0 = borders_px[0].to_bits();
    has_any_border(borders_px)
        && !(b0 == borders_px[1].to_bits()
            && b0 == borders_px[2].to_bits()
            && b0 == borders_px[3].to_bits())
}

/// Computes per-corner inner radii `[tl, tr, br, bl]` for media/content clips under per-side
/// borders (`[top, right, bottom, left]`) via `(r - min(b_h, b_v)).max(0.0)`, guaranteeing zero
/// corner poke-out while staying bit-identical to `(r - b).max(0.0)` on uniform borders.
#[inline]
#[must_use]
pub(super) fn compute_inner_radii_per_side(
    outer_radii_px: [f32; 4],
    borders_px: [f32; 4],
) -> [f32; 4] {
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
