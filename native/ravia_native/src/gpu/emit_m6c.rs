//! `M6c.1a` GPU emission helpers: 4-layer outer multi-shadow (`ExtraShadow`), GPU-only Hero Pass-2
//! overlay check (`NODE_EFFECT_FLAG_HERO_OVERLAY`), palette-tag-preserving reduced-transparency
//! `BackdropFilter` fallback, and blur-segment recording.

use crate::abi::{
    ColorToken, ValidatedFramePacket, GPU_LITERAL_PALETTE_TAG, LITERAL_PALETTE_SENTINEL,
    THEME_ALPHA_SCALE_FLAG,
};
use crate::abi_m6c::{
    ExtraShadow, NodeEffectExt, FRAME_FLAG_REDUCED_TRANSPARENCY, NODE_EFFECT_FLAG_HERO_OVERLAY,
};
use crate::layout::PhysicalRect;

use super::blur_pass::{BackdropBlurDesc, RenderSegment};
use super::blur_pool::MAX_BLUR_PASSES_PER_FRAME;
use super::transform::Transform2D;
use super::{finite_non_neg, BatchKind, PrimitiveInstance, SharedRenderer, KIND_SHADOW};

/// Minimum opaque-like alpha byte (`240 / 255 ≈ 0.941`) used when auto-degrading translucent
/// `BackdropFilter` surfaces without an explicit `backdrop_fallback_color`.
const REDUCED_TRANSPARENCY_MIN_ALPHA_U8: u32 = 240;

/// Returns `true` when `node_index` carries the GPU-only `NODE_EFFECT_FLAG_HERO_OVERLAY` flag.
#[inline]
#[must_use]
pub(super) fn is_node_hero_overlay(packet: &ValidatedFramePacket<'_>, node_index: usize) -> bool {
    packet
        .node_effect(node_index)
        .is_some_and(|fx| (fx.flags & NODE_EFFECT_FLAG_HERO_OVERLAY) != 0)
}

/// Resolves the `O(1)` theme-palette-preserving fallback background color when a `BackdropFilter`
/// node degrades under `FRAME_FLAG_REDUCED_TRANSPARENCY` or `NODE_EFFECT_FLAG_BACKDROP_FALLBACK_SOLID`.
#[inline]
#[must_use]
pub(super) fn resolve_degraded_backdrop_background(
    fx: &NodeEffectExt,
    base_bg: ColorToken,
) -> ColorToken {
    if fx.backdrop_fallback_color.is_visible() {
        return fx.backdrop_fallback_color;
    }
    if !base_bg.is_visible() {
        return base_bg;
    }
    if base_bg.palette_index == LITERAL_PALETTE_SENTINEL {
        let cur_a = base_bg.literal_rgba8 & 0xFF;
        let boosted_a = cur_a.max(REDUCED_TRANSPARENCY_MIN_ALPHA_U8);
        return ColorToken {
            palette_index: LITERAL_PALETTE_SENTINEL,
            reserved: 0,
            literal_rgba8: (base_bg.literal_rgba8 & 0xFFFF_FF00) | boosted_a,
        };
    }
    if (base_bg.literal_rgba8 & THEME_ALPHA_SCALE_FLAG) != 0 {
        let cur_a = base_bg.literal_rgba8 & 0xFF;
        let boosted_a = cur_a.max(REDUCED_TRANSPARENCY_MIN_ALPHA_U8);
        return ColorToken {
            palette_index: base_bg.palette_index,
            reserved: 0,
            literal_rgba8: THEME_ALPHA_SCALE_FLAG | boosted_a,
        };
    }
    base_bg
}

impl SharedRenderer {
    /// Emits up to `3` additional outer drop shadow layers (`ExtraShadow`) in ascending back-to-front
    /// order immediately after the inline `Style.shadow_*` layer (`4` total outer shadows).
    #[allow(clippy::too_many_arguments)]
    pub(super) fn emit_extra_shadows(
        &mut self,
        packet: &ValidatedFramePacket<'_>,
        node_index: usize,
        phys: PhysicalRect,
        radii_px: [f32; 4],
        effect_scale: f32,
        clip_rect_px: [f32; 4],
        packed_fx: u32,
    ) {
        let Some(fx) = packet.node_effect(node_index) else {
            return;
        };
        let extras = packet.extra_shadows_for(fx);
        if extras.is_empty() || phys.width <= 0.0 || phys.height <= 0.0 {
            return;
        }
        for sh in extras {
            self.emit_extra_shadow_layer(sh, phys, radii_px, effect_scale, clip_rect_px, packed_fx);
        }
    }

    fn emit_extra_shadow_layer(
        &mut self,
        sh: &ExtraShadow,
        phys: PhysicalRect,
        radii_px: [f32; 4],
        effect_scale: f32,
        clip_rect_px: [f32; 4],
        packed_fx: u32,
    ) {
        let ox = if sh.offset_x.is_finite() {
            sh.offset_x
        } else {
            0.0
        };
        let oy = if sh.offset_y.is_finite() {
            sh.offset_y
        } else {
            0.0
        };
        let blur = finite_non_neg(sh.blur_px);
        let spread = if sh.spread_px.is_finite() {
            sh.spread_px
        } else {
            0.0
        };
        let has_geom = blur > 0.0 || spread.abs() > 0.0 || ox.abs() > 0.0 || oy.abs() > 0.0;
        if !has_geom || !sh.color.is_visible() {
            return;
        }
        let tag = KIND_SHADOW | (sh.color.gpu_palette_tag() << 8) | (GPU_LITERAL_PALETTE_TAG << 16);
        self.push_instance(
            PrimitiveInstance {
                rect_px: [phys.x, phys.y, phys.width, phys.height],
                radii_or_uv: radii_px,
                clip_rect_px,
                params: [
                    ox * effect_scale,
                    oy * effect_scale,
                    blur * effect_scale,
                    spread * effect_scale,
                ],
                packed_colors: [tag, sh.color.literal_rgba8, 0, packed_fx],
            },
            BatchKind::Primary,
        );
    }

    /// Evaluates a node's optional `BackdropFilter` effect after cutout outer shadows and before
    /// its own background fill:
    /// - When active and not degraded (and within [`MAX_BLUR_PASSES_PER_FRAME`]), flushes preceding
    ///   batches and records a [`RenderSegment::BackdropBlur`] segment.
    /// - When degraded by `FRAME_FLAG_REDUCED_TRANSPARENCY` or `NODE_EFFECT_FLAG_BACKDROP_FALLBACK_SOLID`,
    ///   skips the GPU blur pass and returns an `O(1)` theme-palette-preserving fallback [`ColorToken`].
    #[allow(clippy::too_many_arguments)]
    pub(super) fn maybe_emit_backdrop_filter(
        &mut self,
        packet: &ValidatedFramePacket<'_>,
        node_index: usize,
        phys: PhysicalRect,
        radii_px: [f32; 4],
        effect_scale: f32,
        effective_opacity: f32,
        clip_rect_px: [f32; 4],
        intersects_clip: bool,
        transform: Transform2D,
        use_affine: bool,
    ) -> Option<ColorToken> {
        let fx = packet.node_effect(node_index)?;
        if !fx.is_backdrop_active() {
            return None;
        }

        let degrade = (packet.frame_flags & FRAME_FLAG_REDUCED_TRANSPARENCY) != 0
            || fx.is_backdrop_fallback_solid();
        if degrade {
            let resolved =
                resolve_degraded_backdrop_background(fx, packet.nodes[node_index].style.background);
            return resolved.is_visible().then_some(resolved);
        }

        if !intersects_clip
            || phys.width <= 0.0
            || phys.height <= 0.0
            || self.in_foreground_blur
            || self.blur_pass_count >= MAX_BLUR_PASSES_PER_FRAME
        {
            return None;
        }

        let blur_px = fx.safe_backdrop_blur_px() * effect_scale;
        let saturation = fx.safe_backdrop_saturation();
        if blur_px <= 0.0 && (saturation - 1.0).abs() <= 1e-4 {
            return None;
        }

        self.flush_pending_draw_segment();
        let inv_affine = if use_affine {
            transform.inverse_linear_matrix()
        } else {
            let (s, c) = transform.rotation_radians().sin_cos();
            [c, s, -s, c]
        };
        let aa_scale = if use_affine {
            transform.min_axis_scale().max(1e-3)
        } else {
            1.0
        };
        self.render_segments
            .push(RenderSegment::BackdropBlur(BackdropBlurDesc {
                rect_px: [phys.x, phys.y, phys.width, phys.height],
                radii_px,
                clip_rect_px,
                inv_affine,
                blur_px,
                saturation,
                opacity: effective_opacity,
                aa_scale,
                rclip_slot: self.active_rclip_slot,
            }));
        self.blur_pass_count += 1;
        None
    }

    /// Flushes any accumulated `self.batches[self.segment_batch_cursor..]` into a `DrawBatches` segment.
    #[inline]
    pub(super) fn flush_pending_draw_segment(&mut self) {
        let end = self.batches.len();
        if end > self.segment_batch_cursor {
            self.render_segments.push(RenderSegment::DrawBatches {
                start: self.segment_batch_cursor,
                end,
            });
            self.segment_batch_cursor = end;
        }
    }
}
