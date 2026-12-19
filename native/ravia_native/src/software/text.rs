//! CPU glyph atlas mirror ([`GlyphAtlasCpuCache`]) and zero-`wgpu` text/icon rasterization.
//!
//! Shares [`crate::atlas::GlyphAtlas`] shaping, rasterization, and immutable `uploads()` with
//! `RaviaContext` while syncing only newly appended glyph uploads incrementally into bounded
//! CPU sheets (`<= 16 MiB`, `<= 16` contexts).

use crate::abi::{
    ThemePalette, ValidatedFramePacket, STYLE_FLAG_TEXT_ELLIPSIS, STYLE_FLAG_TEXT_NO_WRAP,
};
use crate::abi_m4b::SelectionRect;
use crate::abi_m5a::{RichTextSpan, ELEMENT_KIND_RICH_TEXT};
use crate::abi_m7a::TEXT_DIRECTION_INHERIT;
use crate::atlas::{GlyphAtlas, PositionedGlyph, TextShapeRequest};
use crate::atlas_rich::{DecorationQuad, ExtTextRequest, PositionedGlyphExt};
use crate::gpu::transform::Transform2D;
use crate::layout::RaviaContext;
use crate::paint_common::{
    compute_visible_text_content_box, finite_non_neg, resolve_logical_borders,
};

use super::raster::{
    clamp_clip_bounds, draw_box_fill, resolve_color_rgba8, transformed_rect_aabb, ClipMaskPool,
};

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

struct CpuGlyphAtlasSlot {
    context_id: u64,
    mono_pixels: Vec<u8>,
    width: u32,
    height: u32,
    synced_epoch: u64,
    synced_upload_count: usize,
    color_pixels: Vec<u8>,
    color_width: u32,
    color_height: u32,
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

    /// Synchronizes `ctx`'s glyph atlas into its bounded CPU mirror slot and returns the slot index.
    #[allow(clippy::too_many_lines)]
    pub fn sync_context(&mut self, ctx: &RaviaContext, current_frame: u64) -> usize {
        let context_id = ctx.id();
        let atlas = ctx.atlas();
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
    ctx: &mut RaviaContext,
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
        return Ok(TextPaintCounts::default());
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
            let count = ctx.atlas_mut().measure_selection_ext(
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
        let _ = ctx.atlas_mut().shape_and_rasterize_ext(
            text,
            ext_req,
            [local_content_phys.x, local_content_phys.y],
            content_box.height,
            glyph_ext_scratch,
            decoration_scratch,
        );
        if ctx.atlas().epoch() != start_epoch || ctx.atlas().color_epoch() != start_color_epoch {
            return Err(EpochBumped);
        }

        let slot_idx = glyph_cache.sync_context(ctx, current_frame);
        let slot = &glyph_cache.slots[slot_idx];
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
                effective_opacity,
                clip_rect_px,
                mask_data,
                transform,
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
        ctx.atlas_mut().shape_and_rasterize(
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
        if ctx.atlas().epoch() != start_epoch || ctx.atlas().color_epoch() != start_color_epoch {
            return Err(EpochBumped);
        }

        let slot_idx = glyph_cache.sync_context(ctx, current_frame);
        let slot = &glyph_cache.slots[slot_idx];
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
                effective_opacity,
                clip_rect_px,
                mask_data,
                transform,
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
    ctx: &mut RaviaContext,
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

    let Some(sprite) = ctx.atlas_mut().get_or_rasterize_icon(
        builtin_id,
        custom_path,
        raster_w,
        raster_h,
        style.font_size,
        style.line_height,
    ) else {
        return Ok(0);
    };

    if ctx.atlas().epoch() != start_epoch || ctx.atlas().color_epoch() != start_color_epoch {
        return Err(EpochBumped);
    }

    let slot_idx = glyph_cache.sync_context(ctx, current_frame);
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
        effective_opacity,
        clip_rect_px,
        mask_data,
        transform,
    ) {
        Ok(1)
    } else {
        Ok(0)
    }
}

#[allow(clippy::too_many_arguments, clippy::too_many_lines)]
fn blit_glyph_quad(
    pixmap: &mut tiny_skia::Pixmap,
    slot: &CpuGlyphAtlasSlot,
    rect_px: [f32; 4],
    uv: [f32; 4],
    is_color: bool,
    color_rgba: [u8; 4],
    opacity: f32,
    clip_rect_px: [f32; 4],
    mask_data: Option<&[u8]>,
    transform: Transform2D,
) -> bool {
    if !rect_px[0].is_finite()
        || !rect_px[1].is_finite()
        || !rect_px[2].is_finite()
        || !rect_px[3].is_finite()
        || !transform.tx.is_finite()
        || !transform.ty.is_finite()
        || rect_px[2] <= 0.0
        || rect_px[3] <= 0.0
    {
        return false;
    }
    if !is_color && color_rgba[3] == 0 {
        return false;
    }
    let (sheet_w, sheet_h) = if is_color {
        (slot.color_width, slot.color_height)
    } else {
        (slot.width, slot.height)
    };
    if sheet_w == 0 || sheet_h == 0 {
        return false;
    }

    let sheet_width_f = sheet_w as f32;
    let sheet_height_f = sheet_h as f32;
    let sx0 = (uv[0] * sheet_width_f).round().clamp(0.0, sheet_width_f) as u32;
    let sy0 = (uv[1] * sheet_height_f).round().clamp(0.0, sheet_height_f) as u32;
    let sx1 = (uv[2] * sheet_width_f).round().clamp(0.0, sheet_width_f) as u32;
    let sy1 = (uv[3] * sheet_height_f).round().clamp(0.0, sheet_height_f) as u32;
    let src_w = sx1.saturating_sub(sx0);
    let src_h = sy1.saturating_sub(sy0);
    if src_w == 0 || src_h == 0 {
        return false;
    }

    let pm_w = pixmap.width();
    let pm_h = pixmap.height();
    let Some([cx0, cy0, cx1, cy1]) = clamp_clip_bounds(clip_rect_px, pm_w, pm_h) else {
        return false;
    };

    let is_1to1 = transform.is_axis_aligned()
        && (transform.a - 1.0).abs() <= 1e-4
        && (transform.d - 1.0).abs() <= 1e-4
        && (rect_px[2] - src_w as f32).abs() <= 0.5
        && (rect_px[3] - src_h as f32).abs() <= 0.5;

    if is_1to1 {
        let dst_left_f = (rect_px[0] + transform.tx).round();
        let dst_top_f = (rect_px[1] + transform.ty).round();
        if !dst_left_f.is_finite()
            || !dst_top_f.is_finite()
            || dst_left_f >= cx1 as f32
            || dst_left_f + src_w as f32 <= cx0 as f32
            || dst_top_f >= cy1 as f32
            || dst_top_f + src_h as f32 <= cy0 as f32
        {
            return false;
        }
        let clip_left = i64::from(cx0);
        let clip_top = i64::from(cy0);
        let clip_right = i64::from(cx1);
        let clip_bottom = i64::from(cy1);
        let glyph_w = i64::from(src_w);
        let glyph_h = i64::from(src_h);
        let dst_left = dst_left_f as i64;
        let dst_top = dst_top_f as i64;
        if dst_left >= clip_right
            || dst_left + glyph_w <= clip_left
            || dst_top >= clip_bottom
            || dst_top + glyph_h <= clip_top
        {
            return false;
        }
        let start_x = (clip_left - dst_left).max(0) as u32;
        let start_y = (clip_top - dst_top).max(0) as u32;
        let end_x = (clip_right - dst_left).clamp(0, glyph_w) as u32;
        let end_y = (clip_bottom - dst_top).clamp(0, glyph_h) as u32;
        if end_x <= start_x || end_y <= start_y {
            return false;
        }
        let pm_stride = pm_w as usize;
        let sheet_stride = sheet_w as usize;
        let dst = pixmap.data_mut();
        let op_u16 = (opacity.clamp(0.0, 1.0) * 255.0).round() as u16;

        if is_color {
            for gy in start_y..end_y {
                let dy = (dst_top + i64::from(gy)) as usize;
                let sy = (sy0 + gy) as usize;
                let dst_row = dy * pm_stride;
                let src_row = sy * sheet_stride;
                for gx in start_x..end_x {
                    let s_off = (src_row + (sx0 + gx) as usize) * 4;
                    let sa = slot.color_pixels[s_off + 3];
                    if sa == 0 {
                        continue;
                    }
                    let dx = (dst_left + i64::from(gx)) as usize;
                    let pix_idx = dst_row + dx;
                    let scale_a = if let Some(m) = mask_data {
                        let ma = m[pix_idx];
                        if ma == 0 {
                            continue;
                        }
                        (op_u16 * u16::from(ma) + 127) / 255
                    } else {
                        op_u16
                    };
                    if scale_a == 0 {
                        continue;
                    }
                    let sr = ((u16::from(slot.color_pixels[s_off]) * scale_a + 127) / 255) as u8;
                    let sg =
                        ((u16::from(slot.color_pixels[s_off + 1]) * scale_a + 127) / 255) as u8;
                    let sb =
                        ((u16::from(slot.color_pixels[s_off + 2]) * scale_a + 127) / 255) as u8;
                    let eff_a = ((u16::from(sa) * scale_a + 127) / 255) as u8;
                    let off = pix_idx * 4;
                    blend_premul_src_over(&mut dst[off..off + 4], [sr, sg, sb, eff_a]);
                }
            }
        } else {
            let [cr, cg, cb, ca] = color_rgba;
            let ca16 = u16::from(ca);
            let r16 = u16::from(cr);
            let g16 = u16::from(cg);
            let b16 = u16::from(cb);
            for gy in start_y..end_y {
                let dy = (dst_top + i64::from(gy)) as usize;
                let sy = (sy0 + gy) as usize;
                let dst_row = dy * pm_stride;
                let src_row = sy * sheet_stride;
                for gx in start_x..end_x {
                    let cov = slot.mono_pixels[src_row + (sx0 + gx) as usize];
                    if cov == 0 {
                        continue;
                    }
                    let dx = (dst_left + i64::from(gx)) as usize;
                    let pix_idx = dst_row + dx;
                    let cov_masked = if let Some(m) = mask_data {
                        let ma = m[pix_idx];
                        if ma == 0 {
                            continue;
                        }
                        ((u16::from(cov) * u16::from(ma) + 127) / 255) as u8
                    } else {
                        cov
                    };
                    let eff_a = (ca16 * u16::from(cov_masked) + 127) / 255;
                    if eff_a == 0 {
                        continue;
                    }
                    let sr = ((r16 * eff_a + 127) / 255) as u8;
                    let sg = ((g16 * eff_a + 127) / 255) as u8;
                    let sb = ((b16 * eff_a + 127) / 255) as u8;
                    let off = pix_idx * 4;
                    blend_premul_src_over(&mut dst[off..off + 4], [sr, sg, sb, eff_a as u8]);
                }
            }
        }
        return true;
    }

    // Scaled / rotated / sheared bounds-checked bilinear glyph blitter (`0 B` heap allocs).
    blit_glyph_transformed(
        pixmap,
        slot,
        rect_px,
        [sx0, sy0, src_w, src_h],
        is_color,
        color_rgba,
        opacity,
        [cx0, cy0, cx1, cy1],
        mask_data,
        transform,
    )
}

#[allow(clippy::too_many_arguments, clippy::too_many_lines)]
fn blit_glyph_transformed(
    pixmap: &mut tiny_skia::Pixmap,
    slot: &CpuGlyphAtlasSlot,
    rect_px: [f32; 4],
    src_rect: [u32; 4],
    is_color: bool,
    color_rgba: [u8; 4],
    opacity: f32,
    clip_bounds: [u32; 4],
    mask_data: Option<&[u8]>,
    transform: Transform2D,
) -> bool {
    let aabb = transformed_rect_aabb(rect_px, transform);
    let x0 = (aabb[0].floor().max(0.0) as u32).max(clip_bounds[0]);
    let y0 = (aabb[1].floor().max(0.0) as u32).max(clip_bounds[1]);
    let x1 = (aabb[2].ceil().max(0.0) as u32).min(clip_bounds[2]);
    let y1 = (aabb[3].ceil().max(0.0) as u32).min(clip_bounds[3]);
    if x1 <= x0 || y1 <= y0 {
        return false;
    }

    let det = transform
        .a
        .mul_add(transform.d, -(transform.b * transform.c));
    if !det.is_finite() || det.abs() <= 1e-8 {
        return false;
    }
    let inv_det = 1.0 / det;
    let ia = transform.d * inv_det;
    let ib = -transform.b * inv_det;
    let ic = -transform.c * inv_det;
    let id = transform.a * inv_det;

    let [sx0, sy0, src_w, src_h] = src_rect;
    let pm_stride = pixmap.width() as usize;
    let dst = pixmap.data_mut();
    let op_u16 = (opacity.clamp(0.0, 1.0) * 255.0).round() as u16;
    let max_u = (src_w - 1) as f32;
    let max_v = (src_h - 1) as f32;

    for py in y0..y1 {
        let fy = (py as f32 + 0.5) - transform.ty;
        let dst_row = (py as usize) * pm_stride;
        for px in x0..x1 {
            let fx = (px as f32 + 0.5) - transform.tx;
            let lx = ia.mul_add(fx, ib * fy);
            let ly = ic.mul_add(fx, id * fy);
            let u = (lx - rect_px[0]) / rect_px[2];
            let v = (ly - rect_px[1]) / rect_px[3];
            if !(0.0..=1.0).contains(&u) || !(0.0..=1.0).contains(&v) {
                continue;
            }
            let pix_idx = dst_row + (px as usize);
            let mask_a = if let Some(m) = mask_data {
                let ma = m[pix_idx];
                if ma == 0 {
                    continue;
                }
                u16::from(ma)
            } else {
                255_u16
            };

            let su = (u * src_w as f32 - 0.5).clamp(0.0, max_u);
            let sv = (v * src_h as f32 - 0.5).clamp(0.0, max_v);
            let ix0 = su.floor() as u32;
            let iy0 = sv.floor() as u32;
            let ix1 = (ix0 + 1).min(src_w - 1);
            let iy1 = (iy0 + 1).min(src_h - 1);
            let tx = su - ix0 as f32;
            let ty = sv - iy0 as f32;

            let off = pix_idx * 4;
            if is_color {
                let cw = slot.color_width as usize;
                let i00 = ((sy0 + iy0) as usize * cw + (sx0 + ix0) as usize) * 4;
                let i10 = ((sy0 + iy0) as usize * cw + (sx0 + ix1) as usize) * 4;
                let i01 = ((sy0 + iy1) as usize * cw + (sx0 + ix0) as usize) * 4;
                let i11 = ((sy0 + iy1) as usize * cw + (sx0 + ix1) as usize) * 4;
                let scale_a = (op_u16 * mask_a + 127) / 255;
                let mut sample = [0_u8; 4];
                for (ch, out_ch) in sample.iter_mut().enumerate() {
                    let v00 = f32::from(slot.color_pixels[i00 + ch]);
                    let v10 = f32::from(slot.color_pixels[i10 + ch]);
                    let v01 = f32::from(slot.color_pixels[i01 + ch]);
                    let v11 = f32::from(slot.color_pixels[i11 + ch]);
                    let top = tx.mul_add(v10 - v00, v00);
                    let bot = tx.mul_add(v11 - v01, v01);
                    let val = ty.mul_add(bot - top, top).round().clamp(0.0, 255.0) as u16;
                    *out_ch = ((val * scale_a + 127) / 255) as u8;
                }
                if sample[3] != 0 {
                    blend_premul_src_over(&mut dst[off..off + 4], sample);
                }
            } else {
                let sw = slot.width as usize;
                let c00 =
                    f32::from(slot.mono_pixels[(sy0 + iy0) as usize * sw + (sx0 + ix0) as usize]);
                let c10 =
                    f32::from(slot.mono_pixels[(sy0 + iy0) as usize * sw + (sx0 + ix1) as usize]);
                let c01 =
                    f32::from(slot.mono_pixels[(sy0 + iy1) as usize * sw + (sx0 + ix0) as usize]);
                let c11 =
                    f32::from(slot.mono_pixels[(sy0 + iy1) as usize * sw + (sx0 + ix1) as usize]);
                let top = tx.mul_add(c10 - c00, c00);
                let bot = tx.mul_add(c11 - c01, c01);
                let cov = ty.mul_add(bot - top, top).round().clamp(0.0, 255.0) as u16;
                if cov == 0 {
                    continue;
                }
                let eff_a = ((u16::from(color_rgba[3]) * cov + 127) / 255 * mask_a + 127) / 255;
                if eff_a == 0 {
                    continue;
                }
                let sr = ((u16::from(color_rgba[0]) * eff_a + 127) / 255) as u8;
                let sg = ((u16::from(color_rgba[1]) * eff_a + 127) / 255) as u8;
                let sb = ((u16::from(color_rgba[2]) * eff_a + 127) / 255) as u8;
                blend_premul_src_over(&mut dst[off..off + 4], [sr, sg, sb, eff_a as u8]);
            }
        }
    }
    true
}

#[inline]
fn blend_premul_src_over(dst: &mut [u8], src: [u8; 4]) {
    if src[3] == 255 {
        dst.copy_from_slice(&src);
        return;
    }
    let inv_a = 255_u16 - u16::from(src[3]);
    dst[0] = src[0].saturating_add(((u16::from(dst[0]) * inv_a + 127) / 255) as u8);
    dst[1] = src[1].saturating_add(((u16::from(dst[1]) * inv_a + 127) / 255) as u8);
    dst[2] = src[2].saturating_add(((u16::from(dst[2]) * inv_a + 127) / 255) as u8);
    dst[3] = src[3].saturating_add(((u16::from(dst[3]) * inv_a + 127) / 255) as u8);
}
