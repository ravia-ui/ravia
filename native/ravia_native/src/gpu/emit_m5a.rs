//! Single-pass GPU text, `<RichText>`, premultiplied color-emoji, underline/strikethrough,
//! `TextOverflow.Fade`, and behind-text `<SelectionArea>` highlight emitters.

use crate::abi::{
    ColorToken, ValidatedFramePacket, STYLE_FLAG_ACTIVE_MOTION_NO_SNAP, STYLE_FLAG_TEXT_ELLIPSIS,
    STYLE_FLAG_TEXT_NO_WRAP,
};
use crate::abi_m4b::SelectionRect;
use crate::abi_m5a::{NodeExt, RichTextSpan, ELEMENT_KIND_RICH_TEXT, TEXT_OVERFLOW_FADE};
use crate::abi_m7a::TEXT_DIRECTION_INHERIT;
use crate::atlas::{GlyphAtlas, TextShapeRequest};
use crate::atlas_rich::ExtTextRequest;
use crate::layout::{snap_rect, RaviaContext};

use super::emit_borders::resolve_logical_borders;
use super::transform::{aabb_intersects_clip, Transform2D};
use super::{finite_non_neg, BatchKind, PrimitiveInstance, SharedRenderer, KIND_GLYPH, KIND_QUAD};

const MAX_HIGHLIGHT_RECTS_PER_NODE: usize = 64;

fn compute_visible_text_content_box(
    layout_box: &crate::abi::LayoutBox,
    style: &crate::abi::Style,
    borders_logical: [f32; 4],
    scale: f32,
    clip_rect_px: [f32; 4],
    transform: Transform2D,
) -> Option<(crate::abi::LayoutBox, crate::layout::PhysicalRect)> {
    let no_snap = (style.flags & STYLE_FLAG_ACTIVE_MOTION_NO_SNAP) != 0 || !transform.is_identity();
    let pad_left = finite_non_neg(style.padding.left) + borders_logical[3];
    let pad_right = finite_non_neg(style.padding.right) + borders_logical[1];
    let pad_top = finite_non_neg(style.padding.top) + borders_logical[0];
    let pad_bottom = finite_non_neg(style.padding.bottom) + borders_logical[2];
    let content_box = crate::abi::LayoutBox {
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

impl SharedRenderer {
    #[allow(clippy::too_many_arguments, clippy::too_many_lines)]
    pub(super) fn emit_node_text(
        &mut self,
        ctx: &mut RaviaContext,
        packet: &ValidatedFramePacket<'_>,
        node_index: usize,
        clip_rect_px: [f32; 4],
        transform: Transform2D,
        packed_fx: u32,
        use_affine: bool,
        ambient_rtl: bool,
        glyph_count: &mut u32,
    ) {
        let node = &packet.nodes[node_index];
        let is_rich = node.kind == ELEMENT_KIND_RICH_TEXT;
        let style = &node.style;
        let scale = packet.dpi_scale;
        let layout_ext = packet.node_layout_ext(node_index);
        let borders_logical = resolve_logical_borders(style, layout_ext);
        let Some((content_box, local_content_phys)) = compute_visible_text_content_box(
            &packet.layout_boxes_out[node_index],
            style,
            borders_logical,
            scale,
            clip_rect_px,
            transform,
        ) else {
            return;
        };

        let text = packet.node_text(node);
        let ext = packet.node_ext(node_index);
        let text_direction = layout_ext.map_or(TEXT_DIRECTION_INHERIT, |le| le.text_direction());
        let is_text_align_physical = layout_ext.is_some_and(|le| le.is_text_align_physical());
        let spans: &[RichTextSpan] = if is_rich {
            ext.map_or(&[], |e| packet.rich_spans_for(e))
        } else {
            &[]
        };

        let ext_req = ExtTextRequest {
            font_size: style.font_size,
            line_height: style.line_height,
            font_weight: style.font_weight,
            text_color: style.text_color,
            no_wrap: (style.flags & STYLE_FLAG_TEXT_NO_WRAP) != 0,
            ellipsis: (style.flags & STYLE_FLAG_TEXT_ELLIPSIS) != 0,
            ext,
            spans,
            max_width_logical: Some(content_box.width),
            dpi_scale: scale,
            os_text_scale: packet.os_text_scale,
            text_direction,
            ambient_rtl,
            is_text_align_physical,
        };

        // 1) Paint native `<SelectionArea>` behind-text highlights BEFORE glyphs so selection never
        //    washes out text contrast, inherits `<ScrollView>` `content_clip` and `VisualEffect`
        //    transforms, and triggers 0 `taffy` relayouts on drag.
        self.emit_node_selection_highlights(
            ctx,
            packet,
            node_index as u32,
            text,
            ext_req,
            [local_content_phys.x, local_content_phys.y],
            scale,
            clip_rect_px,
            transform,
            packed_fx,
            use_affine,
        );

        let has_selection = packet
            .selection_highlights
            .iter()
            .any(|hl| hl.target_node_index == node_index as u32 && hl.end_byte > hl.start_byte);
        let use_ext = is_rich
            || has_selection
            || GlyphAtlas::needs_ext_pipeline(
                text,
                ext,
                spans,
                packet.os_text_scale,
                style.font_weight,
                text_direction,
                ambient_rtl,
            );
        if use_ext {
            self.emit_text_glyphs_ext(
                ctx,
                text,
                ext_req,
                ext,
                local_content_phys,
                content_box.height,
                scale,
                clip_rect_px,
                transform,
                packed_fx,
                use_affine,
                glyph_count,
            );
        } else if style.text_color.is_visible() {
            // Fast path for standard ASCII/plain `<Text>` with no extended attributes.
            self.emit_text_glyphs(
                ctx,
                text,
                TextShapeRequest {
                    font_size: style.font_size,
                    line_height: style.line_height,
                    font_weight: style.font_weight,
                    max_width_logical: content_box.width,
                    dpi_scale: scale,
                    origin_px: [local_content_phys.x, local_content_phys.y],
                    no_wrap: (style.flags & STYLE_FLAG_TEXT_NO_WRAP) != 0,
                    ellipsis: (style.flags & STYLE_FLAG_TEXT_ELLIPSIS) != 0,
                },
                style.text_color,
                clip_rect_px,
                transform,
                packed_fx,
                use_affine,
                glyph_count,
            );
        }
    }

    #[allow(clippy::too_many_arguments)]
    fn emit_node_selection_highlights(
        &mut self,
        ctx: &mut RaviaContext,
        packet: &ValidatedFramePacket<'_>,
        target_node_index: u32,
        text: &str,
        ext_req: ExtTextRequest<'_>,
        origin_px: [f32; 2],
        dpi_scale: f32,
        clip_rect_px: [f32; 4],
        transform: Transform2D,
        packed_fx: u32,
        use_affine: bool,
    ) {
        if packet.selection_highlights.is_empty() || text.is_empty() {
            return;
        }
        let is_identity = transform.is_identity();
        let mut rect_buf = [SelectionRect::default(); MAX_HIGHLIGHT_RECTS_PER_NODE];

        for hl in packet.selection_highlights {
            if hl.target_node_index != target_node_index
                || hl.start_byte >= hl.end_byte
                || !hl.color.is_visible()
            {
                continue;
            }
            let count = ctx.atlas_mut().measure_selection_ext(
                text,
                ext_req,
                hl.start_byte as usize,
                hl.end_byte as usize,
                &mut rect_buf,
            );
            let tag = KIND_QUAD
                | (hl.color.gpu_palette_tag() << 8)
                | (crate::abi::GPU_LITERAL_PALETTE_TAG << 16);
            for rect in &rect_buf[..count] {
                let phys_rect = [
                    rect.x.mul_add(dpi_scale, origin_px[0]),
                    rect.y.mul_add(dpi_scale, origin_px[1]),
                    (rect.width * dpi_scale).max(1.0),
                    (rect.height * dpi_scale).max(1.0),
                ];
                let mapped = if is_identity {
                    phys_rect
                } else {
                    transform.map_rect_array_for_gpu(phys_rect, use_affine)
                };
                self.push_instance(
                    PrimitiveInstance {
                        rect_px: mapped,
                        radii_or_uv: [2.0 * dpi_scale; 4],
                        clip_rect_px,
                        params: [0.0; 4],
                        packed_colors: [tag, hl.color.literal_rgba8, 0, packed_fx],
                    },
                    BatchKind::Primary,
                );
            }
        }
    }

    #[allow(clippy::too_many_arguments)]
    fn emit_text_glyphs_ext(
        &mut self,
        ctx: &mut RaviaContext,
        text: &str,
        req: ExtTextRequest<'_>,
        ext: Option<&NodeExt>,
        local_content_phys: crate::layout::PhysicalRect,
        content_height_logical: f32,
        dpi_scale: f32,
        clip_rect_px: [f32; 4],
        transform: Transform2D,
        packed_fx: u32,
        use_affine: bool,
        glyph_count: &mut u32,
    ) {
        self.glyph_ext_scratch.clear();
        self.decoration_scratch.clear();
        let outcome = ctx.atlas_mut().shape_and_rasterize_ext(
            text,
            req,
            [local_content_phys.x, local_content_phys.y],
            content_height_logical,
            &mut self.glyph_ext_scratch,
            &mut self.decoration_scratch,
        );

        let is_identity = transform.is_identity();
        let is_fade = ext.is_some_and(|e| e.text_overflow() == TEXT_OVERFLOW_FADE);
        let mut fade_params = [0.0_f32; 4];
        if is_fade {
            let fade_box = if is_identity {
                [
                    local_content_phys.x,
                    local_content_phys.y,
                    local_content_phys.width,
                    local_content_phys.height,
                ]
            } else {
                transform.map_rect_array_for_gpu(
                    [
                        local_content_phys.x,
                        local_content_phys.y,
                        local_content_phys.width,
                        local_content_phys.height,
                    ],
                    use_affine,
                )
            };
            if outcome.overflowed_left && !outcome.overflowed_right {
                // Encode left-edge fade via `params.x > params.y` (`[left + fade_w, left]`).
                let fade_w = (24.0 * dpi_scale).min(fade_box[2] * 0.35);
                let left = fade_box[0];
                fade_params[0] = (left + fade_w).min(left + fade_box[2]);
                fade_params[1] = left;
            } else if outcome.overflowed_right || outcome.overflowed_x {
                let fade_w = (24.0 * dpi_scale).min(fade_box[2] * 0.35);
                let right = fade_box[0] + fade_box[2];
                fade_params[0] = (right - fade_w).max(fade_box[0]);
                fade_params[1] = right;
            }
            if outcome.overflowed_y {
                let fade_h = (20.0 * dpi_scale).min(fade_box[3] * 0.35);
                let bottom = fade_box[1] + fade_box[3];
                fade_params[2] = (bottom - fade_h).max(fade_box[1]);
                fade_params[3] = bottom;
            }
        }

        let g_count = self.glyph_ext_scratch.len();
        for i in 0..g_count {
            let g = self.glyph_ext_scratch[i];
            let rect_px = if is_identity {
                g.rect_px
            } else {
                transform.map_rect_array_for_gpu(g.rect_px, use_affine)
            };
            let tier = u32::from(g.is_color);
            let tag = KIND_GLYPH
                | (g.color.gpu_palette_tag() << 8)
                | (crate::abi::GPU_LITERAL_PALETTE_TAG << 16)
                | (tier << 24);
            self.push_instance(
                PrimitiveInstance {
                    rect_px,
                    radii_or_uv: g.uv,
                    clip_rect_px,
                    params: fade_params,
                    packed_colors: [tag, g.color.literal_rgba8, 0, packed_fx],
                },
                BatchKind::Primary,
            );
            *glyph_count = glyph_count.saturating_add(1);
        }

        let d_count = self.decoration_scratch.len();
        for i in 0..d_count {
            let d = self.decoration_scratch[i];
            let rect_px = if is_identity {
                d.rect_px
            } else {
                transform.map_rect_array_for_gpu(d.rect_px, use_affine)
            };
            let tag = KIND_QUAD
                | (d.color.gpu_palette_tag() << 8)
                | (crate::abi::GPU_LITERAL_PALETTE_TAG << 16);
            self.push_instance(
                PrimitiveInstance {
                    rect_px,
                    radii_or_uv: [0.0; 4],
                    clip_rect_px,
                    params: [0.0; 4],
                    packed_colors: [tag, d.color.literal_rgba8, 0, packed_fx],
                },
                BatchKind::Primary,
            );
        }
    }

    #[allow(clippy::too_many_arguments)]
    fn emit_text_glyphs(
        &mut self,
        ctx: &mut RaviaContext,
        text: &str,
        req: TextShapeRequest,
        text_color: ColorToken,
        clip_rect_px: [f32; 4],
        transform: Transform2D,
        packed_fx: u32,
        use_affine: bool,
        glyph_count: &mut u32,
    ) {
        self.glyph_scratch.clear();
        ctx.atlas_mut()
            .shape_and_rasterize(text, req, &mut self.glyph_scratch);
        let is_identity = transform.is_identity();
        let count = self.glyph_scratch.len();
        for i in 0..count {
            let g = self.glyph_scratch[i];
            let rect_px = if is_identity {
                g.rect_px
            } else {
                transform.map_rect_array_for_gpu(g.rect_px, use_affine)
            };
            let tier = u32::from(g.is_color);
            let tag = KIND_GLYPH
                | (text_color.gpu_palette_tag() << 8)
                | (crate::abi::GPU_LITERAL_PALETTE_TAG << 16)
                | (tier << 24);
            self.push_instance(
                PrimitiveInstance {
                    rect_px,
                    radii_or_uv: g.uv,
                    clip_rect_px,
                    params: [0.0; 4],
                    packed_colors: [tag, text_color.literal_rgba8, 0, packed_fx],
                },
                BatchKind::Primary,
            );
            *glyph_count = glyph_count.saturating_add(1);
        }
    }
}
