//! `M8b` `<Canvas>` vector path (`CANVAS_OP_PATH`), direct glyph-atlas text (`CANVAS_OP_TEXT`),
//! origin-conjugated transform stack (`CANVAS_OP_PUSH_TRANSFORM` / `CANVAS_OP_POP_TRANSFORM`),
//! gradient `Rect`/`Oval`, and 4-mode premultiplied blend batch emitters.

use ravia_frame::abi::{ColorToken, ValidatedFramePacket, GPU_LITERAL_PALETTE_TAG};
use ravia_frame::abi_m5a::{
    NodeExt, NODE_EXT_FLAG_IGNORE_TEXT_SCALE, NODE_EXT_FLAG_ITALIC, NODE_EXT_FLAG_TEXT_ALIGN_MASK,
    NODE_EXT_FLAG_TEXT_ALIGN_SHIFT,
};
use ravia_frame::abi_m5b1::{
    CanvasCommand, CANVAS_FLAG_FILL_ACTIVE, CANVAS_FLAG_STROKE_ACTIVE,
    CANVAS_TEXT_FLAG_IGNORE_OS_SCALE,
};
use ravia_frame::abi_m7a::{TEXT_DIRECTION_LTR, TEXT_DIRECTION_RTL};
use ravia_geometry::snap::PhysicalRect;
use ravia_text::atlas::GlyphAtlas;
use ravia_text::atlas_rich::ExtTextRequest;

use super::canvas_clips::pack_instance_tag;
use super::emit_m5b1::ClipFrame;
use super::pipeline::BlendPipelineKind;
use super::transform::{
    aabb_intersects_clip, pack_opacity_and_rotation, pack_opacity_with_transform_bits, Transform2D,
};
use super::{
    BatchKind, PrimitiveInstance, SharedRenderer, KIND_GLYPH, KIND_IMAGE, KIND_OVAL, KIND_QUAD,
};

impl SharedRenderer {
    /// Composes a canvas-local 2D affine `CANVAS_OP_PUSH_TRANSFORM` conjugated around physical
    /// canvas origin `(origin_x, origin_y)` onto `parent_transform`.
    pub fn push_canvas_transform(
        &mut self,
        cmd: &CanvasCommand,
        origin_x: f32,
        origin_y: f32,
        dpi: f32,
        parent_transform: Transform2D,
        effective_opacity: f32,
    ) -> (Transform2D, u32, bool) {
        let m_phys = Transform2D {
            a: cmd.params[0],
            b: cmd.params[1],
            c: cmd.params[2],
            d: cmd.params[3],
            tx: cmd.params[4] * dpi,
            ty: cmd.params[5] * dpi,
        };
        let to_origin = Transform2D {
            a: 1.0,
            b: 0.0,
            c: 0.0,
            d: 1.0,
            tx: origin_x,
            ty: origin_y,
        };
        let from_origin = Transform2D {
            a: 1.0,
            b: 0.0,
            c: 0.0,
            d: 1.0,
            tx: -origin_x,
            ty: -origin_y,
        };
        let local_phys = to_origin.concat(m_phys).concat(from_origin);
        let composed = parent_transform.concat(local_phys);
        let (packed_fx, use_affine) = self.resolve_node_transform_fx(composed, effective_opacity);
        (composed, packed_fx, use_affine)
    }

    /// Emits `CANVAS_OP_RECT` with optional analytical GPU `GradientSpec` (`FrameExtrasTable`)
    /// and hardware premultiplied `CanvasBlendMode`.
    #[allow(clippy::too_many_arguments)]
    pub fn emit_canvas_rect_m8b(
        &mut self,
        packet: &ValidatedFramePacket<'_>,
        cmd: &CanvasCommand,
        origin_x: f32,
        origin_y: f32,
        dpi: f32,
        stroke_scale: f32,
        clip: ClipFrame,
        transform: Transform2D,
        packed_fx: u32,
        use_affine: bool,
    ) {
        let local = PhysicalRect {
            x: cmd.params[0].mul_add(dpi, origin_x),
            y: cmd.params[1].mul_add(dpi, origin_y),
            width: cmd.params[2].max(0.0) * dpi,
            height: cmd.params[3].max(0.0) * dpi,
        };
        if local.width <= 0.0 || local.height <= 0.0 {
            return;
        }
        let (mapped, aabb) = transform.map_physical_rect_for_gpu(local, use_affine);
        if !aabb_intersects_clip(aabb, clip.clip_rect_px) {
            return;
        }

        let fill_grad_idx = cmd.fill_gradient_index();
        let grad_slot = if fill_grad_idx > 0 {
            packet
                .gradients
                .get(fill_grad_idx - 1)
                .map_or(0, |spec| self.frame_extras.push_gradient(spec))
        } else {
            0
        };
        let fill_active = (cmd.flags & CANVAS_FLAG_FILL_ACTIVE) != 0
            && (grad_slot != 0 || cmd.color.is_visible());
        let stroke_active = (cmd.flags & CANVAS_FLAG_STROKE_ACTIVE) != 0
            && cmd.stroke_color.is_visible()
            && cmd.params[8] > 0.0;
        if !fill_active && !stroke_active {
            return;
        }

        let fill_tok = if fill_active && cmd.color.is_visible() {
            cmd.color
        } else {
            ColorToken {
                palette_index: 0,
                reserved: 0,
                literal_rgba8: 0,
            }
        };
        let stroke_tok = if stroke_active {
            cmd.stroke_color
        } else {
            ColorToken {
                palette_index: 0,
                reserved: 0,
                literal_rgba8: 0,
            }
        };
        let border_px = if stroke_active {
            (cmd.params[8] * stroke_scale).max(1.0)
        } else {
            0.0
        };
        let radii = [
            cmd.params[4].max(0.0) * stroke_scale,
            cmd.params[5].max(0.0) * stroke_scale,
            cmd.params[6].max(0.0) * stroke_scale,
            cmd.params[7].max(0.0) * stroke_scale,
        ];
        let tag = pack_instance_tag(
            KIND_QUAD,
            fill_tok.gpu_palette_tag(),
            stroke_tok.gpu_palette_tag(),
            grad_slot,
            clip.rclip_slot,
        );
        let blend = BlendPipelineKind::from_u8(cmd.shape_blend_mode());
        let batch_kind = if blend == BlendPipelineKind::SrcOver {
            BatchKind::Primary
        } else {
            BatchKind::PrimaryBlended(blend)
        };
        self.push_instance(
            PrimitiveInstance {
                rect_px: [mapped.x, mapped.y, mapped.width, mapped.height],
                radii_or_uv: radii,
                clip_rect_px: clip.clip_rect_px,
                params: [border_px; 4],
                packed_colors: [
                    tag,
                    fill_tok.literal_rgba8,
                    stroke_tok.literal_rgba8,
                    packed_fx,
                ],
            },
            batch_kind,
        );
    }

    /// Emits `CANVAS_OP_OVAL` with optional analytical GPU `GradientSpec` and hardware `CanvasBlendMode`.
    #[allow(clippy::too_many_arguments)]
    pub fn emit_canvas_oval_m8b(
        &mut self,
        packet: &ValidatedFramePacket<'_>,
        cmd: &CanvasCommand,
        origin_x: f32,
        origin_y: f32,
        dpi: f32,
        stroke_scale: f32,
        clip: ClipFrame,
        transform: Transform2D,
        packed_fx: u32,
        use_affine: bool,
    ) {
        let local = PhysicalRect {
            x: cmd.params[0].mul_add(dpi, origin_x),
            y: cmd.params[1].mul_add(dpi, origin_y),
            width: cmd.params[2].max(0.0) * dpi,
            height: cmd.params[3].max(0.0) * dpi,
        };
        if local.width <= 0.0 || local.height <= 0.0 {
            return;
        }
        let (mapped, aabb) = transform.map_physical_rect_for_gpu(local, use_affine);
        if !aabb_intersects_clip(aabb, clip.clip_rect_px) {
            return;
        }

        let fill_grad_idx = cmd.fill_gradient_index();
        let grad_slot = if fill_grad_idx > 0 {
            packet
                .gradients
                .get(fill_grad_idx - 1)
                .map_or(0, |spec| self.frame_extras.push_gradient(spec))
        } else {
            0
        };
        let fill_active = (cmd.flags & CANVAS_FLAG_FILL_ACTIVE) != 0
            && (grad_slot != 0 || cmd.color.is_visible());
        let stroke_active = (cmd.flags & CANVAS_FLAG_STROKE_ACTIVE) != 0
            && cmd.stroke_color.is_visible()
            && cmd.params[4] > 0.0;
        if !fill_active && !stroke_active {
            return;
        }

        let fill_tok = if fill_active && cmd.color.is_visible() {
            cmd.color
        } else {
            ColorToken {
                palette_index: 0,
                reserved: 0,
                literal_rgba8: 0,
            }
        };
        let stroke_tok = if stroke_active {
            cmd.stroke_color
        } else {
            ColorToken {
                palette_index: 0,
                reserved: 0,
                literal_rgba8: 0,
            }
        };
        let stroke_px = if stroke_active {
            (cmd.params[4] * stroke_scale).max(1.0)
        } else {
            0.0
        };
        let tag = pack_instance_tag(
            KIND_OVAL,
            fill_tok.gpu_palette_tag(),
            stroke_tok.gpu_palette_tag(),
            grad_slot,
            clip.rclip_slot,
        );
        let blend = BlendPipelineKind::from_u8(cmd.shape_blend_mode());
        let batch_kind = if blend == BlendPipelineKind::SrcOver {
            BatchKind::Primary
        } else {
            BatchKind::PrimaryBlended(blend)
        };
        self.push_instance(
            PrimitiveInstance {
                rect_px: [mapped.x, mapped.y, mapped.width, mapped.height],
                radii_or_uv: [0.0; 4],
                clip_rect_px: clip.clip_rect_px,
                params: [stroke_px, 0.0, 0.0, 0.0],
                packed_colors: [
                    tag,
                    fill_tok.literal_rgba8,
                    stroke_tok.literal_rgba8,
                    packed_fx,
                ],
            },
            batch_kind,
        );
    }

    /// Rasterizes (or hits frame-pinned LRU `VectorCanvasCache`) and emits a premultiplied
    /// `KIND_IMAGE` (`tex_tier = 2`) quad for `CANVAS_OP_PATH`.
    #[allow(clippy::too_many_arguments)]
    pub fn emit_canvas_path(
        &mut self,
        packet: &ValidatedFramePacket<'_>,
        cmd: &CanvasCommand,
        origin_x: f32,
        origin_y: f32,
        dpi: f32,
        clip: ClipFrame,
        transform: Transform2D,
        effective_opacity: f32,
    ) {
        let combined_opacity = (effective_opacity * cmd.params[5]).clamp(0.0, 1.0);
        if combined_opacity <= 0.001 {
            return;
        }

        let Some(layer) = self.vector_cache.get_or_rasterize(
            &self.device,
            &self.queue,
            &self.standalone_image_layout,
            cmd,
            packet.canvas_points,
            packet.gradients,
            &self.current_theme,
            origin_x,
            origin_y,
            dpi,
            clip.clip_rect_px,
            transform,
        ) else {
            return;
        };

        let tag = pack_instance_tag(
            KIND_IMAGE,
            GPU_LITERAL_PALETTE_TAG,
            GPU_LITERAL_PALETTE_TAG,
            2, // premultiplied `tiny-skia` texture -> exact premul in `fs_main_premul`
            clip.rclip_slot,
        );
        let blend = BlendPipelineKind::from_u8(cmd.shape_blend_mode());
        let layer_fx = pack_opacity_and_rotation(combined_opacity, 0.0);
        self.push_instance(
            PrimitiveInstance {
                rect_px: layer.rect_px,
                radii_or_uv: [0.0, 0.0, 1.0, 1.0],
                clip_rect_px: clip.clip_rect_px,
                params: [0.0; 4],
                packed_colors: [tag, 0xFFFF_FFFF, 0, layer_fx],
            },
            BatchKind::VectorCanvas(layer.cache_key, blend),
        );
    }

    /// Emits `CANVAS_OP_TEXT` through `SharedRenderer`'s `BiDi` / OS-font-fallback glyph atlas with
    /// 4-bin subpixel phase when axis-aligned, `packet.os_text_scale` (unless opted out), and blend mode.
    #[allow(clippy::too_many_arguments, clippy::too_many_lines)]
    pub fn emit_canvas_text(
        &mut self,
        atlas: &mut GlyphAtlas,
        packet: &ValidatedFramePacket<'_>,
        cmd: &CanvasCommand,
        origin_x: f32,
        origin_y: f32,
        dpi: f32,
        clip: ClipFrame,
        transform: Transform2D,
        effective_opacity: f32,
        packed_fx: u32,
        use_affine: bool,
        glyph_count: &mut u32,
    ) {
        let start = cmd.u0 as usize;
        let len = cmd.u1 as usize;
        if len == 0 || !cmd.color.is_visible() {
            return;
        }
        let Some(bytes) = packet.utf8_bytes.get(start..start + len) else {
            return;
        };
        let Ok(text) = std::str::from_utf8(bytes) else {
            return;
        };

        let combined_opacity = (effective_opacity * cmd.params[6]).clamp(0.0, 1.0);
        if combined_opacity <= 0.001 {
            return;
        }

        let font_family_id = cmd.aux & 0x00FF;
        let weight_bucket = (cmd.aux >> 8) & 0x0F;
        let font_weight = (weight_bucket + 1).clamp(1, 9) * 100;
        let italic = (cmd.aux & (1 << 12)) != 0;
        let align = (cmd.aux >> 13) & 0x03;
        let rtl = (cmd.aux & (1 << 15)) != 0;
        let ignore_os_scale = (cmd.flags & CANVAS_TEXT_FLAG_IGNORE_OS_SCALE) != 0;
        let blend = BlendPipelineKind::from_u8(cmd.flags_blend_mode());

        let mut ext_flags =
            (align << NODE_EXT_FLAG_TEXT_ALIGN_SHIFT) & NODE_EXT_FLAG_TEXT_ALIGN_MASK;
        if italic {
            ext_flags |= NODE_EXT_FLAG_ITALIC;
        }
        if ignore_os_scale {
            ext_flags |= NODE_EXT_FLAG_IGNORE_TEXT_SCALE;
        }
        let node_ext = NodeExt {
            font_family_id,
            flags: ext_flags,
            letter_spacing_px: cmd.params[5],
            ..NodeExt::default()
        };

        let max_width_logical = if cmd.params[2] > 0.0 {
            Some(cmd.params[2])
        } else {
            None
        };
        let line_height = if cmd.params[4] > 0.0 {
            cmd.params[4]
        } else {
            1.25
        };
        let ext_req = ExtTextRequest {
            font_size: cmd.params[3],
            line_height,
            font_weight,
            text_color: cmd.color,
            no_wrap: max_width_logical.is_none(),
            ellipsis: false,
            ext: Some(&node_ext),
            spans: &[],
            max_width_logical,
            dpi_scale: dpi,
            os_text_scale: if ignore_os_scale {
                1.0
            } else {
                packet.os_text_scale
            },
            text_direction: if rtl {
                TEXT_DIRECTION_RTL
            } else {
                TEXT_DIRECTION_LTR
            },
            ambient_rtl: rtl,
            is_text_align_physical: false,
        };

        let text_origin_px = [
            cmd.params[0].mul_add(dpi, origin_x),
            cmd.params[1].mul_add(dpi, origin_y),
        ];

        self.glyph_ext_scratch.clear();
        self.decoration_scratch.clear();
        let _ = atlas.shape_and_rasterize_ext(
            text,
            ext_req,
            text_origin_px,
            f32::MAX,
            &mut self.glyph_ext_scratch,
            &mut self.decoration_scratch,
        );

        let is_identity = transform.is_identity();
        let text_fx = pack_opacity_with_transform_bits(combined_opacity, packed_fx);
        let batch_kind = if blend == BlendPipelineKind::SrcOver {
            BatchKind::Primary
        } else {
            BatchKind::PrimaryBlended(blend)
        };

        let g_count = self.glyph_ext_scratch.len();
        for i in 0..g_count {
            let g = self.glyph_ext_scratch[i];
            let rect_px = if is_identity {
                g.rect_px
            } else {
                transform.map_rect_array_for_gpu(g.rect_px, use_affine)
            };
            let aabb = [
                rect_px[0],
                rect_px[1],
                rect_px[0] + rect_px[2],
                rect_px[1] + rect_px[3],
            ];
            if is_identity && !aabb_intersects_clip(aabb, clip.clip_rect_px) {
                continue;
            }
            let tag = pack_instance_tag(
                KIND_GLYPH,
                g.color.gpu_palette_tag(),
                GPU_LITERAL_PALETTE_TAG,
                u32::from(g.is_color),
                clip.rclip_slot,
            );
            self.push_instance(
                PrimitiveInstance {
                    rect_px,
                    radii_or_uv: g.uv,
                    clip_rect_px: clip.clip_rect_px,
                    params: [0.0; 4],
                    packed_colors: [tag, g.color.literal_rgba8, 0, text_fx],
                },
                batch_kind,
            );
            *glyph_count = glyph_count.saturating_add(1);
        }
    }
}
