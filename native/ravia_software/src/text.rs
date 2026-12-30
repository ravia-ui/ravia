//! CPU glyph atlas mirror ([`GlyphAtlasCpuCache`]) and zero-`wgpu` text/icon rasterization.
//!
//! Shares [`ravia_text::atlas::GlyphAtlas`] shaping, rasterization, and immutable `uploads()`
//! while syncing only newly appended glyph uploads incrementally into bounded
//! CPU sheets (`<= 16 MiB`, `<= 16` contexts).

use ravia_frame::abi::{
    LayoutBox, ThemePalette, ValidatedFramePacket, STYLE_FLAG_ACTIVE_MOTION_NO_SNAP,
    STYLE_FLAG_TEXT_ELLIPSIS, STYLE_FLAG_TEXT_NO_WRAP,
};
use ravia_frame::abi_m4b::SelectionRect;
use ravia_frame::abi_m5a::{RichTextSpan, ELEMENT_KIND_RICH_TEXT, TEXT_OVERFLOW_FADE};
use ravia_frame::abi_m5b1::CANVAS_BLEND_SRC_OVER;
use ravia_frame::abi_m7a::TEXT_DIRECTION_INHERIT;
use ravia_geometry::snap::snap_rect;
use ravia_paint::paint_common::{finite_non_neg, resolve_logical_borders};
use ravia_paint::transform::{aabb_intersects_clip, Transform2D};
use ravia_text::atlas::{GlyphAtlas, PositionedGlyph, TextShapeRequest};
use ravia_text::atlas_rich::{DecorationQuad, ExtTextRequest, PositionedGlyphExt};

use super::blit::blit_glyph_quad;
use super::raster::{draw_box_fill, resolve_color_rgba8, ClipMaskPool};

/// Maximum warm per-context CPU glyph atlas slots kept resident.
pub const MAX_CACHED_CONTEXT_ATLASES: usize = 16;

/// Fixed RAM ceiling across all resident per-context CPU glyph atlas mirrors (`16 MiB`).
pub const MAX_CACHED_GLYPH_ATLAS_BYTES: u64 = 16 * 1024 * 1024;

const MAX_HIGHLIGHT_RECTS_PER_NODE: usize = 64;

/// Marker returned when [`GlyphAtlas`] grew or reset mid-frame, requesting a single clear-and-retry.
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub struct EpochBumped;

/// Primitive counts emitted by a text or icon node.
#[derive(Copy, Clone, Debug, Default)]
pub struct TextPaintCounts {
    /// Painted text/icon glyphs.
    pub glyph_count: u32,
    /// Additional quad primitives (selection highlights + underline/strikethrough decorations).
    pub extra_primitives: u32,
}

pub(super) struct CpuGlyphAtlasSlot {
    pub(super) context_id: u64,
    pub(super) mono_pixels: Vec<u8>,
    pub(super) width: u32,
    pub(super) height: u32,
    synced_epoch: u64,
    synced_upload_count: usize,
    pub(super) color_pixels: Vec<u8>,
    pub(super) color_width: u32,
    pub(super) color_height: u32,
    synced_color_epoch: u64,
    synced_color_upload_count: usize,
    last_used_frame: u64,
}

impl CpuGlyphAtlasSlot {
    const fn byte_size(&self) -> u64 {
        let mono = (self.width as u64) * (self.height as u64);
        let color = (self.color_width as u64) * (self.color_height as u64) * 4;
        mono.saturating_add(color)
    }
}

/// Bounded LRU per-context CPU mirror of [`GlyphAtlas`] monochrome `R8` and lazy color `Rgba8Premul`
/// sheets, syncing incrementally via `(epoch, uploads().len())`.
pub struct GlyphAtlasCpuCache {
    slots: Vec<CpuGlyphAtlasSlot>,
}

impl Default for GlyphAtlasCpuCache {
    fn default() -> Self {
        Self::new()
    }
}

impl GlyphAtlasCpuCache {
    /// Creates an empty CPU glyph atlas cache with `0 B` upfront memory.
    #[must_use]
    pub const fn new() -> Self {
        Self { slots: Vec::new() }
    }

    /// Synchronizes `atlas` (owned by `context_id`) into its bounded CPU mirror slot and returns the slot index.
    #[allow(clippy::too_many_lines)]
    pub fn sync_context(
        &mut self,
        context_id: u64,
        atlas: &GlyphAtlas,
        current_frame: u64,
    ) -> usize {
        let target_w = atlas.width();
        let target_h = atlas.height();
        let target_epoch = atlas.epoch();

        let slot_idx = if let Some(idx) = self.slots.iter().position(|s| s.context_id == context_id)
        {
            idx
        } else {
            if self.slots.len() >= MAX_CACHED_CONTEXT_ATLASES {
                if let Some((evict_idx, _)) = self
                    .slots
                    .iter()
                    .enumerate()
                    .min_by_key(|(_, s)| s.last_used_frame)
                {
                    let _ = self.slots.swap_remove(evict_idx);
                }
            }
            self.slots.push(CpuGlyphAtlasSlot {
                context_id,
                mono_pixels: Vec::new(),
                width: 0,
                height: 0,
                synced_epoch: u64::MAX,
                synced_upload_count: 0,
                color_pixels: Vec::new(),
                color_width: 0,
                color_height: 0,
                synced_color_epoch: u64::MAX,
                synced_color_upload_count: 0,
                last_used_frame: current_frame,
            });
            self.slots.len() - 1
        };

        let slot = &mut self.slots[slot_idx];
        slot.last_used_frame = current_frame;

        if slot.width != target_w || slot.height != target_h || slot.synced_epoch != target_epoch {
            let needed = (target_w as usize).saturating_mul(target_h as usize);
            slot.mono_pixels.clear();
            slot.mono_pixels.resize(needed, 0);
            slot.width = target_w;
            slot.height = target_h;
            slot.synced_epoch = target_epoch;
            slot.synced_upload_count = 0;
        }

        let uploads = atlas.uploads();
        if slot.synced_upload_count < uploads.len() {
            let sheet_w = slot.width as usize;
            let sheet_h = slot.height as usize;
            for upload in &uploads[slot.synced_upload_count..] {
                let uw = upload.width as usize;
                let uh = upload.height as usize;
                let dx = upload.dst_x as usize;
                let dy = upload.dst_y as usize;
                if uw == 0 || uh == 0 || dx + uw > sheet_w || dy + uh > sheet_h {
                    continue;
                }
                for row in 0..uh {
                    let src_start = row * uw;
                    let src_end = src_start + uw;
                    if src_end > upload.data.len() {
                        break;
                    }
                    let dst_start = (dy + row) * sheet_w + dx;
                    slot.mono_pixels[dst_start..dst_start + uw]
                        .copy_from_slice(&upload.data[src_start..src_end]);
                }
            }
            slot.synced_upload_count = uploads.len();
        }

        // Lazy color-emoji sheet sync (`0 B` cost on ASCII/monochrome frames).
        let color_atlas = atlas.color_atlas();
        if color_atlas.is_allocated() {
            let cw = color_atlas.width();
            let ch = color_atlas.height();
            let cepoch = color_atlas.epoch();
            if slot.color_width != cw
                || slot.color_height != ch
                || slot.synced_color_epoch != cepoch
            {
                let needed = (cw as usize).saturating_mul(ch as usize).saturating_mul(4);
                slot.color_pixels.clear();
                slot.color_pixels.resize(needed, 0);
                slot.color_width = cw;
                slot.color_height = ch;
                slot.synced_color_epoch = cepoch;
                slot.synced_color_upload_count = 0;
            }
            let color_uploads = color_atlas.uploads();
            if slot.synced_color_upload_count < color_uploads.len() {
                let csheet_w = slot.color_width as usize;
                let csheet_h = slot.color_height as usize;
                for upload in &color_uploads[slot.synced_color_upload_count..] {
                    let uw = upload.width as usize;
                    let uh = upload.height as usize;
                    let dx = upload.dst_x as usize;
                    let dy = upload.dst_y as usize;
                    if uw == 0 || uh == 0 || dx + uw > csheet_w || dy + uh > csheet_h {
                        continue;
                    }
                    let row_bytes = uw * 4;
                    for row in 0..uh {
                        let src_start = row * row_bytes;
                        let src_end = src_start + row_bytes;
                        if src_end > upload.data.len() {
                            break;
                        }
                        let dst_start = ((dy + row) * csheet_w + dx) * 4;
                        slot.color_pixels[dst_start..dst_start + row_bytes]
                            .copy_from_slice(&upload.data[src_start..src_end]);
                    }
                }
                slot.synced_color_upload_count = color_uploads.len();
            }
        } else if !slot.color_pixels.is_empty() {
            slot.color_pixels.clear();
            slot.color_pixels.shrink_to_fit();
            slot.color_width = 0;
            slot.color_height = 0;
            slot.synced_color_epoch = u64::MAX;
            slot.synced_color_upload_count = 0;
        }

        self.enforce_byte_budget(context_id)
    }

    fn enforce_byte_budget(&mut self, active_context_id: u64) -> usize {
        loop {
            let total: u64 = self.slots.iter().map(CpuGlyphAtlasSlot::byte_size).sum();
            if total <= MAX_CACHED_GLYPH_ATLAS_BYTES || self.slots.len() <= 1 {
                break;
            }
            let victim = self
                .slots
                .iter()
                .enumerate()
                .filter(|(_, s)| s.context_id != active_context_id)
                .min_by_key(|(_, s)| s.last_used_frame)
                .map(|(i, _)| i);
            let Some(idx) = victim else {
                break;
            };
            let _ = self.slots.swap_remove(idx);
        }
        self.slots
            .iter()
            .position(|s| s.context_id == active_context_id)
            .unwrap_or(0)
    }

    /// Synchronizes `atlas` (owned by `context_id`) into its bounded CPU mirror and returns a
    /// shared reference to that slot (used by `canvas.rs` for `CANVAS_OP_TEXT`).
    pub(super) fn sync_and_slot(
        &mut self,
        context_id: u64,
        atlas: &GlyphAtlas,
        current_frame: u64,
    ) -> &CpuGlyphAtlasSlot {
        let slot_idx = self.sync_context(context_id, atlas, current_frame);
        &self.slots[slot_idx]
    }

    /// Removes the cached CPU glyph sheets belonging to `context_id`.
    pub fn detach_context(&mut self, context_id: u64) {
        self.slots.retain(|s| s.context_id != context_id);
    }

    /// Drops all cached CPU glyph sheets (called on aggressive cache trim).
    pub fn clear(&mut self) {
        self.slots.clear();
        self.slots.shrink_to_fit();
    }
}

/// Shapes, syncs, and renders a `<Text>` or `<RichText>` node directly into `pixmap`.
///
/// # Errors
/// Returns [`Err(EpochBumped)`] immediately if [`GlyphAtlas`] grew or reset mid-shaping so the
/// caller can short-circuit to a single clear-and-retry pass without blitting stale UVs.
#[allow(clippy::too_many_arguments, clippy::too_many_lines)]
pub fn render_node_text(
    pixmap: &mut tiny_skia::Pixmap,
    clips: &mut ClipMaskPool,
    glyph_cache: &mut GlyphAtlasCpuCache,
    glyph_scratch: &mut Vec<PositionedGlyph>,
    glyph_ext_scratch: &mut Vec<PositionedGlyphExt>,
    decoration_scratch: &mut Vec<DecorationQuad>,
    context_id: u64,
    atlas: &mut GlyphAtlas,
    packet: &ValidatedFramePacket<'_>,
    node_index: usize,
    palette: &ThemePalette,
    clip_rect_px: [f32; 4],
    transform: Transform2D,
    effective_opacity: f32,
    ambient_rtl: bool,
    current_frame: u64,
    start_epoch: u64,
    start_color_epoch: u64,
) -> Result<TextPaintCounts, EpochBumped> {
    if clips.is_empty() {
        return Ok(TextPaintCounts::default());
    }
    let node = &packet.nodes[node_index];
    let is_rich = node.kind == ELEMENT_KIND_RICH_TEXT;
    let style = &node.style;
    let scale = packet.dpi_scale;
    let layout_ext = packet.node_layout_ext(node_index);
    let borders_logical = resolve_logical_borders(style, layout_ext);
    let ext = packet.node_ext(node_index);
    let spans: &[RichTextSpan] = if is_rich {
        ext.map_or(&[], |e| packet.rich_spans_for(e))
    } else {
        &[]
    };

    let layout_box = &packet.layout_boxes_out[node_index];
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
    if content_box.width <= 0.0
        || content_box.height <= 0.0
        || local_content_phys.width <= 0.0
        || local_content_phys.height <= 0.0
    {
        return Ok(TextPaintCounts::default());
    }
    let (_, mut cull_aabb) = transform.map_physical_rect(local_content_phys);
    let mut max_font_size = finite_non_neg(style.font_size);
    for sp in spans {
        if sp.font_size.is_finite() && sp.font_size > max_font_size {
            max_font_size = sp.font_size;
        }
    }
    let eff_os_scale = if ext.is_some_and(|e| e.ignore_text_scale()) {
        1.0
    } else {
        packet.os_text_scale
    };
    let overhang = (max_font_size
        * eff_os_scale
        * scale
        * transform.scale_x().max(transform.scale_y()).max(1.0)
        * 0.5)
        .max(4.0)
        + 2.0;
    cull_aabb[0] -= overhang;
    cull_aabb[1] -= overhang;
    cull_aabb[2] += overhang;
    cull_aabb[3] += overhang;
    let no_wrap = (style.flags & STYLE_FLAG_TEXT_NO_WRAP) != 0;
    let ellipsis = (style.flags & STYLE_FLAG_TEXT_ELLIPSIS) != 0;
    let unclipped_x = style.effective_overflow_x() == 0 && no_wrap && !ellipsis;
    let height_constrained = style.height.unit != 0
        || style.max_height.unit != 0
        || layout_box.content_height > layout_box.height + 0.5;
    let unclipped_y = style.effective_overflow_y() == 0 && height_constrained;
    if !transform.is_axis_aligned() && (unclipped_x || unclipped_y) {
        cull_aabb[0] = cull_aabb[0].min(clip_rect_px[0]);
        cull_aabb[2] = cull_aabb[2].max(clip_rect_px[2]);
        cull_aabb[1] = cull_aabb[1].min(clip_rect_px[1]);
        cull_aabb[3] = cull_aabb[3].max(clip_rect_px[3]);
    } else {
        if unclipped_x {
            cull_aabb[0] = cull_aabb[0].min(clip_rect_px[0]);
            cull_aabb[2] = cull_aabb[2].max(clip_rect_px[2]);
        }
        if unclipped_y {
            cull_aabb[1] = cull_aabb[1].min(clip_rect_px[1]);
            cull_aabb[3] = cull_aabb[3].max(clip_rect_px[3]);
        }
    }
    if !aabb_intersects_clip(cull_aabb, clip_rect_px) {
        return Ok(TextPaintCounts::default());
    }

    let text = packet.node_text(node);
    let text_direction = layout_ext.map_or(TEXT_DIRECTION_INHERIT, |le| le.text_direction());
    let is_text_align_physical = layout_ext.is_some_and(|le| le.is_text_align_physical());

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

    let mut counts = TextPaintCounts::default();

    // 1. Paint behind-text `<SelectionArea>` highlights before glyphs.
    if !packet.selection_highlights.is_empty() && !text.is_empty() {
        let mut rect_buf = [SelectionRect::default(); MAX_HIGHLIGHT_RECTS_PER_NODE];
        let target_idx = node_index as u32;
        for hl in packet.selection_highlights {
            if hl.target_node_index != target_idx
                || hl.start_byte >= hl.end_byte
                || !hl.color.is_visible()
            {
                continue;
            }
            let count = atlas.measure_selection_ext(
                text,
                ext_req,
                hl.start_byte as usize,
                hl.end_byte as usize,
                &mut rect_buf,
            );
            let hl_rgba = resolve_color_rgba8(hl.color, palette, effective_opacity);
            for rect in &rect_buf[..count] {
                let phys_rect = [
                    rect.x.mul_add(scale, local_content_phys.x),
                    rect.y.mul_add(scale, local_content_phys.y),
                    (rect.width * scale).max(1.0),
                    (rect.height * scale).max(1.0),
                ];
                counts.extra_primitives += draw_box_fill(
                    pixmap,
                    clips,
                    phys_rect,
                    [2.0 * scale; 4],
                    hl_rgba,
                    None,
                    palette,
                    effective_opacity,
                    clip_rect_px,
                    transform,
                );
            }
        }
    }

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
        glyph_ext_scratch.clear();
        decoration_scratch.clear();
        let outcome = atlas.shape_and_rasterize_ext(
            text,
            ext_req,
            [local_content_phys.x, local_content_phys.y],
            content_box.height,
            glyph_ext_scratch,
            decoration_scratch,
        );
        if atlas.epoch() != start_epoch || atlas.color_epoch() != start_color_epoch {
            return Err(EpochBumped);
        }

        let is_fade = ext.is_some_and(|e| e.text_overflow() == TEXT_OVERFLOW_FADE);
        let mut fade_params = [0.0_f32; 4];
        if is_fade {
            let fade_box = [
                local_content_phys.x,
                local_content_phys.y,
                local_content_phys.width,
                local_content_phys.height,
            ];
            if outcome.overflowed_left && !outcome.overflowed_right {
                // Encode left-edge fade via `params[0] > params[1]` (`[left + fade_w, left]`).
                let fade_w = (24.0 * scale).min(fade_box[2] * 0.35);
                let left = fade_box[0];
                fade_params[0] = (left + fade_w).min(left + fade_box[2]);
                fade_params[1] = left;
            } else if outcome.overflowed_right || outcome.overflowed_x {
                let fade_w = (24.0 * scale).min(fade_box[2] * 0.35);
                let right = fade_box[0] + fade_box[2];
                fade_params[0] = (right - fade_w).max(fade_box[0]);
                fade_params[1] = right;
            }
            if outcome.overflowed_y {
                let fade_h = (20.0 * scale).min(fade_box[3] * 0.35);
                let bottom = fade_box[1] + fade_box[3];
                fade_params[2] = (bottom - fade_h).max(fade_box[1]);
                fade_params[3] = bottom;
            }
        }

        let slot = glyph_cache.sync_and_slot(context_id, atlas, current_frame);
        let mask_data = clips.active_mask().map(tiny_skia::Mask::data);

        for g in glyph_ext_scratch.iter() {
            let color_rgba = resolve_color_rgba8(g.color, palette, effective_opacity);
            if blit_glyph_quad(
                pixmap,
                slot,
                g.rect_px,
                g.uv,
                g.is_color,
                color_rgba,
                clip_rect_px,
                mask_data,
                transform,
                fade_params,
                CANVAS_BLEND_SRC_OVER,
            ) {
                counts.glyph_count = counts.glyph_count.saturating_add(1);
            }
        }

        for d in decoration_scratch.iter() {
            let dec_rgba = resolve_color_rgba8(d.color, palette, effective_opacity);
            counts.extra_primitives += draw_box_fill(
                pixmap,
                clips,
                d.rect_px,
                [0.0; 4],
                dec_rgba,
                None,
                palette,
                effective_opacity,
                clip_rect_px,
                transform,
            );
        }
    } else if style.text_color.is_visible() {
        glyph_scratch.clear();
        atlas.shape_and_rasterize(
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
            glyph_scratch,
        );
        if atlas.epoch() != start_epoch || atlas.color_epoch() != start_color_epoch {
            return Err(EpochBumped);
        }

        let slot = glyph_cache.sync_and_slot(context_id, atlas, current_frame);
        let mask_data = clips.active_mask().map(tiny_skia::Mask::data);
        let color_rgba = resolve_color_rgba8(style.text_color, palette, effective_opacity);

        for g in glyph_scratch.iter() {
            if blit_glyph_quad(
                pixmap,
                slot,
                g.rect_px,
                g.uv,
                g.is_color,
                color_rgba,
                clip_rect_px,
                mask_data,
                transform,
                [0.0; 4],
                CANVAS_BLEND_SRC_OVER,
            ) {
                counts.glyph_count = counts.glyph_count.saturating_add(1);
            }
        }
    }

    Ok(counts)
}

/// Rasterizes and blits a monochrome `<Icon>` node from the shared [`GlyphAtlas`].
///
/// # Errors
/// Returns [`Err(EpochBumped)`] immediately if [`GlyphAtlas`] grew or reset mid-rasterization.
#[allow(clippy::too_many_arguments)]
pub fn render_node_icon(
    pixmap: &mut tiny_skia::Pixmap,
    clips: &ClipMaskPool,
    glyph_cache: &mut GlyphAtlasCpuCache,
    context_id: u64,
    atlas: &mut GlyphAtlas,
    packet: &ValidatedFramePacket<'_>,
    node_index: usize,
    palette: &ThemePalette,
    clip_rect_px: [f32; 4],
    transform: Transform2D,
    effective_opacity: f32,
    current_frame: u64,
    start_epoch: u64,
    start_color_epoch: u64,
) -> Result<u32, EpochBumped> {
    if clips.is_empty() {
        return Ok(0);
    }
    let node = &packet.nodes[node_index];
    let style = &node.style;
    if !style.text_color.is_visible() {
        return Ok(0);
    }
    let box_ref = &packet.layout_boxes_out[node_index];
    if box_ref.width <= 0.0 || box_ref.height <= 0.0 {
        return Ok(0);
    }

    let scale = packet.dpi_scale;
    let pad_l = finite_non_neg(style.padding.left);
    let pad_r = finite_non_neg(style.padding.right);
    let pad_t = finite_non_neg(style.padding.top);
    let pad_b = finite_non_neg(style.padding.bottom);
    let borders = resolve_logical_borders(style, packet.node_layout_ext(node_index));

    let inner_x = box_ref.x + borders[3] + pad_l;
    let inner_y = box_ref.y + borders[0] + pad_t;
    let inner_w = (box_ref.width - borders[3] - borders[1] - pad_l - pad_r).max(0.0);
    let inner_h = (box_ref.height - borders[0] - borders[2] - pad_t - pad_b).max(0.0);
    if inner_w <= 0.0 || inner_h <= 0.0 {
        return Ok(0);
    }

    let raster_w = (inner_w * scale).round().max(1.0) as u32;
    let raster_h = (inner_h * scale).round().max(1.0) as u32;
    let (builtin_id, custom_path) = if node.text_utf8_length > 0 {
        (0_u32, packet.node_text(node))
    } else {
        (node.text_utf8_offset, "")
    };

    let Some(sprite) = atlas.get_or_rasterize_icon(
        builtin_id,
        custom_path,
        raster_w,
        raster_h,
        style.font_size,
        style.line_height,
    ) else {
        return Ok(0);
    };

    if atlas.epoch() != start_epoch || atlas.color_epoch() != start_color_epoch {
        return Err(EpochBumped);
    }

    let slot_idx = glyph_cache.sync_context(context_id, atlas, current_frame);
    let slot = &glyph_cache.slots[slot_idx];
    let mask_data = clips.active_mask().map(tiny_skia::Mask::data);
    let color_rgba = resolve_color_rgba8(style.text_color, palette, effective_opacity);

    let local_rect = if transform.is_identity() {
        [
            (inner_x * scale).round(),
            (inner_y * scale).round(),
            (inner_w * scale).round().max(1.0),
            (inner_h * scale).round().max(1.0),
        ]
    } else {
        [
            inner_x * scale,
            inner_y * scale,
            inner_w * scale,
            inner_h * scale,
        ]
    };

    if blit_glyph_quad(
        pixmap,
        slot,
        local_rect,
        sprite.uv,
        false,
        color_rgba,
        clip_rect_px,
        mask_data,
        transform,
        [0.0; 4],
        CANVAS_BLEND_SRC_OVER,
    ) {
        Ok(1)
    } else {
        Ok(0)
    }
}
