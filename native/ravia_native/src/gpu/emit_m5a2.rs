//! `M5a.2` GPU emission helpers for deduplicated gradient UBO slots and sheared/flipped 2×2
//! affine matrix UBO slots (`@group(0) @binding(7)`).

use crate::abi::{Style, ValidatedFramePacket};
use crate::layout::PhysicalRect;

use super::transform::{pack_opacity_and_affine_slot, pack_opacity_and_rotation, Transform2D};
use super::{BatchKind, PrimitiveInstance, SharedRenderer, KIND_QUAD};

impl SharedRenderer {
    /// Resolves `(packed_fx, use_affine)` for a node's accumulated `transform` and `opacity`.
    ///
    /// When `transform` has shear or a negative-scale flip (`is_sheared_or_flipped`), pushes the
    /// deduplicated `[a, b, c, d]` linear matrix into `frame_extras.affines` and returns
    /// `(packed_with_bit31, true)`. Falls back gracefully to nearest orthogonal `rot_u15` if the
    /// 255-slot affine UBO table is full.
    #[inline]
    pub(super) fn resolve_node_transform_fx(
        &mut self,
        transform: Transform2D,
        effective_opacity: f32,
    ) -> (u32, bool) {
        if transform.is_sheared_or_flipped() {
            let slot = self.frame_extras.push_affine(transform.linear_matrix());
            if slot != 0 {
                return (pack_opacity_and_affine_slot(effective_opacity, slot), true);
            }
        }
        (
            pack_opacity_and_rotation(effective_opacity, transform.rotation_radians()),
            false,
        )
    }

    /// Resolves the 1-based deduplicated GPU gradient slot (`0` = solid fill, `1..=255` = UBO slot)
    /// for `node_index`.
    #[inline]
    pub(super) fn resolve_node_gradient_slot(
        &mut self,
        packet: &ValidatedFramePacket<'_>,
        node_index: usize,
    ) -> u32 {
        packet
            .node_gradient(node_index)
            .map_or(0, |spec| self.frame_extras.push_gradient(spec))
    }

    /// Emits a deferred border-only rounded quad over textured `<Image>` / `<Video>` / `<MapView>`
    /// content so crisp borders sit cleanly on top of rounded media surfaces.
    #[allow(clippy::too_many_arguments)]
    #[inline]
    pub(super) fn emit_deferred_textured_border(
        &mut self,
        style: &Style,
        phys: PhysicalRect,
        radii_px: [f32; 4],
        borders_px: [f32; 4],
        clip_rect_px: [f32; 4],
        packed_fx: u32,
    ) {
        if phys.width <= 0.0 || phys.height <= 0.0 {
            return;
        }
        let tag = KIND_QUAD | (style.border_color.gpu_palette_tag() << 16);
        self.push_instance(
            PrimitiveInstance {
                rect_px: [phys.x, phys.y, phys.width, phys.height],
                radii_or_uv: radii_px,
                clip_rect_px,
                params: borders_px,
                packed_colors: [tag, 0, style.border_color.literal_rgba8, packed_fx],
            },
            BatchKind::Primary,
        );
    }

    /// Emits a node's shadow, background/gradient quad, and ink ripples; returns whether a
    /// textured border pass must be deferred until after content emission.
    #[allow(clippy::too_many_arguments)]
    #[inline]
    pub(super) fn emit_node_chrome(
        &mut self,
        packet: &ValidatedFramePacket<'_>,
        node_index: u32,
        phys: PhysicalRect,
        radii_px: [f32; 4],
        borders_px: [f32; 4],
        effect_scale: f32,
        effective_opacity: f32,
        clip_rect_px: [f32; 4],
        intersects_clip: bool,
        packed_fx: u32,
        transform: Transform2D,
        use_affine: bool,
    ) -> bool {
        let idx = node_index as usize;
        let node = &packet.nodes[idx];
        // 1. Cutout outer drop shadows (inline slot 0 + extra_shadows slots 1..=3).
        self.emit_node_shadow(
            &node.style,
            phys,
            radii_px,
            effect_scale,
            clip_rect_px,
            packed_fx,
        );
        self.emit_extra_shadows(
            packet,
            idx,
            phys,
            radii_px,
            effect_scale,
            clip_rect_px,
            packed_fx,
        );
        // 2. BackdropFilter blur/saturation pass (or O(1) theme-safe reduced-transparency fallback).
        let backdrop_fallback = self.maybe_emit_backdrop_filter(
            packet,
            idx,
            phys,
            radii_px,
            effect_scale,
            effective_opacity,
            clip_rect_px,
            intersects_clip,
            transform,
            use_affine,
        );
        // 3. Node background/gradient quad & border.
        let gradient_slot = if intersects_clip && backdrop_fallback.is_none() {
            self.resolve_node_gradient_slot(packet, idx)
        } else {
            0
        };
        let defer_textured_border = self.emit_node_background_quad(
            node,
            phys,
            radii_px,
            borders_px,
            clip_rect_px,
            intersects_clip,
            packed_fx,
            gradient_slot,
            backdrop_fallback,
        );
        // 4. M13 FX_LAYER_FILL descriptors (MeshGradient, procedural fills, or capability fallback).
        self.emit_node_fx_layer(
            packet,
            idx,
            crate::abi_m13::FX_LAYER_FILL,
            phys,
            radii_px,
            effect_scale,
            clip_rect_px,
            intersects_clip,
            packed_fx,
        );
        // 5. Analytic Gaussian InnerShadow[0..3] clipped inside border-inset rounded box.
        self.emit_node_inner_shadows(
            packet,
            idx,
            phys,
            radii_px,
            borders_px,
            effect_scale,
            clip_rect_px,
            intersects_clip,
            packed_fx,
        );
        // 6. Ink tap-ripples.
        self.emit_node_ripples(
            packet,
            node_index,
            phys,
            radii_px,
            effect_scale,
            effective_opacity,
            packed_fx,
            clip_rect_px,
            intersects_clip,
        );
        defer_textured_border
    }
}
