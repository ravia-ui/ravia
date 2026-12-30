//! Multi-line wrapped `<TextArea>` caret measurement, `(x, y)` hit-testing, and per-visual-line
//! selection highlight rectangles supporting both pure LTR fast-path (`cosmic-text`) and full
//! `UAX #9` bidirectional shaping, logical wrapping (`max_width_logical * dpi_scale`), RTL line
//! alignment (`align_x_px`), and disjoint multi-segment selection rectangles.

use cosmic_text::{Attrs, Family, Metrics, Shaping, Style as FontStyle, Weight, Wrap};

use crate::atlas::{clamp_char_boundary, fnv1a_64, select_shaping, GlyphAtlas};
use crate::atlas_bidi::{apply_l1_l2_reorder, has_rtl_or_bidi_chars};
use crate::atlas_bidi_query::{
    collect_bidi_selection_rects_on_line, hit_test_bidi_line, measure_bidi_caret_x_on_line,
    BidiCell,
};
use crate::atlas_caret::{sanitize_physical_text_params, wrap_width_px};
use crate::atlas_fonts::ResolvedSpanAttrs;
use ravia_frame::abi_m4b::{MultilineCaretMetrics, SelectionRect};
use ravia_frame::abi_m7a::{TEXT_DIRECTION_INHERIT, TEXT_DIRECTION_RTL};

#[derive(Copy, Clone, Debug, Eq, PartialEq)]
struct MultilineCacheKey {
    text_hash: u64,
    text_len: u32,
    font_epoch: u64,
    max_width_bits: u32,
    font_size_bits: u32,
    line_height_bits: u32,
    dpi_scale_bits: u32,
    font_weight: u16,
    text_direction: u8,
}

#[derive(Copy, Clone, Debug)]
struct VisualCluster {
    byte_start: usize,
    byte_end: usize,
    x_start_px: f32,
    x_end_px: f32,
    bidi_level: u8,
}

impl BidiCell for VisualCluster {
    #[inline]
    fn byte_start(&self) -> usize {
        self.byte_start
    }

    #[inline]
    fn byte_end(&self) -> usize {
        self.byte_end
    }

    #[inline]
    fn pen_x_start_px(&self) -> f32 {
        self.x_start_px
    }

    #[inline]
    fn pen_x_end_px(&self) -> f32 {
        self.x_end_px
    }

    #[inline]
    fn bidi_level(&self) -> u8 {
        self.bidi_level
    }
}

#[derive(Copy, Clone, Debug)]
struct VisualLine {
    byte_start: usize,
    byte_end: usize,
    top_y_px: f32,
    line_w_px: f32,
    align_x_px: f32,
    cluster_start: usize,
    cluster_len: usize,
    para_is_rtl: bool,
}

/// Reusable 1-entry shaping cache for multi-line `<TextArea>` caret/selection/hit-test queries.
pub struct MultilineTextCache {
    key: Option<MultilineCacheKey>,
    text: String,
    lines: Vec<VisualLine>,
    clusters: Vec<VisualCluster>,
    para_starts: Vec<usize>,
    line_height_px: f32,
    content_height_px: f32,
}

impl MultilineTextCache {
    /// Creates an empty pre-allocated multi-line cache.
    #[must_use]
    pub fn new() -> Self {
        Self {
            key: None,
            text: String::with_capacity(512),
            lines: Vec::with_capacity(32),
            clusters: Vec::with_capacity(256),
            para_starts: Vec::with_capacity(16),
            line_height_px: 20.0,
            content_height_px: 20.0,
        }
    }

    /// Invalidates the cached multi-line shaping state after font-database updates.
    pub(crate) const fn invalidate(&mut self) {
        self.key = None;
    }
}

impl GlyphAtlas {
    /// Measures caret `(x, y)`, visual line index, line count, and content height for UTF-8
    /// `byte_index` inside wrapped multi-line `text` using default `TextDirection::Inherit`.
    #[allow(clippy::too_many_arguments)]
    pub fn measure_multiline_caret(
        &mut self,
        text: &str,
        byte_index: usize,
        max_width_logical: f32,
        font_size: f32,
        line_height: f32,
        font_weight: u16,
        dpi_scale: f32,
    ) -> MultilineCaretMetrics {
        self.measure_multiline_caret_bidi(
            text,
            byte_index,
            max_width_logical,
            font_size,
            line_height,
            font_weight,
            dpi_scale,
            TEXT_DIRECTION_INHERIT,
        )
    }

    /// Direction-aware multi-line caret measurement honoring `text_direction`, `UAX #9` reordering,
    /// and per-line `align_x_px` (including empty RTL lines aligned to `max_width_logical`).
    #[allow(clippy::too_many_arguments)]
    pub fn measure_multiline_caret_bidi(
        &mut self,
        text: &str,
        byte_index: usize,
        max_width_logical: f32,
        font_size: f32,
        line_height: f32,
        font_weight: u16,
        dpi_scale: f32,
        text_direction: u8,
    ) -> MultilineCaretMetrics {
        let (_, safe_logical_lh, _, _, _, safe_dpi) =
            sanitize_physical_text_params(font_size, line_height, font_weight, dpi_scale);
        if text.is_empty() {
            let empty_x = if text_direction == TEXT_DIRECTION_RTL
                && max_width_logical.is_finite()
                && max_width_logical > 0.0
            {
                max_width_logical
            } else {
                0.0
            };
            return MultilineCaretMetrics {
                x: empty_x,
                y: 0.0,
                line_height: safe_logical_lh,
                visual_line_index: 0,
                line_count: 1,
                content_height: safe_logical_lh,
            };
        }

        self.ensure_multiline_cache_bidi(
            text,
            max_width_logical,
            font_size,
            line_height,
            font_weight,
            safe_dpi,
            text_direction,
        );

        let clamped_idx = clamp_char_boundary(text, byte_index);
        let line_count = self.multiline_cache.lines.len().max(1);
        let lh_logical = self.multiline_cache.line_height_px / safe_dpi;
        let content_h_logical = self.multiline_cache.content_height_px / safe_dpi;

        let line_idx = self.find_visual_line_for_byte(clamped_idx);
        let line = self.multiline_cache.lines[line_idx];
        let clusters = &self.multiline_cache.clusters
            [line.cluster_start..line.cluster_start + line.cluster_len];
        let local_x_px = measure_bidi_caret_x_on_line(
            text,
            clusters,
            line.byte_start,
            line.byte_end,
            line.line_w_px,
            line.para_is_rtl,
            clamped_idx,
        );
        let caret_x_px = line.align_x_px + local_x_px;

        MultilineCaretMetrics {
            x: caret_x_px / safe_dpi,
            y: line.top_y_px / safe_dpi,
            line_height: lh_logical,
            visual_line_index: line_idx as u32,
            line_count: line_count as u32,
            content_height: content_h_logical,
        }
    }

    /// Hit-tests logical `(logical_x, logical_y)` inside wrapped multi-line `text` using default
    /// `TextDirection::Inherit`.
    #[allow(clippy::too_many_arguments)]
    pub fn hit_test_multiline(
        &mut self,
        text: &str,
        logical_x: f32,
        logical_y: f32,
        max_width_logical: f32,
        font_size: f32,
        line_height: f32,
        font_weight: u16,
        dpi_scale: f32,
    ) -> usize {
        self.hit_test_multiline_bidi(
            text,
            logical_x,
            logical_y,
            max_width_logical,
            font_size,
            line_height,
            font_weight,
            dpi_scale,
            TEXT_DIRECTION_INHERIT,
        )
    }

    /// Direction-aware multi-line pointer hit-testing honoring `text_direction`, `UAX #9` visual
    /// order, and per-line `align_x_px`.
    #[allow(clippy::too_many_arguments)]
    pub fn hit_test_multiline_bidi(
        &mut self,
        text: &str,
        logical_x: f32,
        logical_y: f32,
        max_width_logical: f32,
        font_size: f32,
        line_height: f32,
        font_weight: u16,
        dpi_scale: f32,
        text_direction: u8,
    ) -> usize {
        let (_, _, _, _, _, safe_dpi) =
            sanitize_physical_text_params(font_size, line_height, font_weight, dpi_scale);
        if text.is_empty() {
            return 0;
        }

        self.ensure_multiline_cache_bidi(
            text,
            max_width_logical,
            font_size,
            line_height,
            font_weight,
            safe_dpi,
            text_direction,
        );

        if self.multiline_cache.lines.is_empty() {
            return 0;
        }

        let row_px = if logical_y.is_finite() {
            logical_y.max(0.0) * safe_dpi
        } else {
            0.0
        };
        let col_px = if logical_x.is_finite() {
            logical_x * safe_dpi
        } else {
            0.0
        };

        let lh_px = self.multiline_cache.line_height_px.max(1.0);
        let mut chosen_line = self.multiline_cache.lines.len() - 1;
        for (i, line) in self.multiline_cache.lines.iter().enumerate() {
            if row_px < line.top_y_px + lh_px {
                chosen_line = i;
                break;
            }
        }

        let line = self.multiline_cache.lines[chosen_line];
        let clusters = &self.multiline_cache.clusters
            [line.cluster_start..line.cluster_start + line.cluster_len];
        let rel_x = col_px - line.align_x_px;
        let (byte_idx, _) = hit_test_bidi_line(
            text,
            clusters,
            line.byte_start,
            line.byte_end,
            line.line_w_px,
            line.para_is_rtl,
            rel_x,
        );
        byte_idx
    }

    /// Computes per-visual-line selection highlight rectangles for `[start_byte, end_byte)` using
    /// default `TextDirection::Inherit`.
    #[allow(clippy::too_many_arguments)]
    pub fn measure_multiline_selection(
        &mut self,
        text: &str,
        start_byte: usize,
        end_byte: usize,
        max_width_logical: f32,
        font_size: f32,
        line_height: f32,
        font_weight: u16,
        dpi_scale: f32,
        out_rects: &mut [SelectionRect],
    ) -> usize {
        self.measure_multiline_selection_bidi(
            text,
            start_byte,
            end_byte,
            max_width_logical,
            font_size,
            line_height,
            font_weight,
            dpi_scale,
            TEXT_DIRECTION_INHERIT,
            out_rects,
        )
    }

    /// Direction-aware multi-line selection highlight rectangle measurement supporting disjoint
    /// multi-segment visual highlights per line and RTL trailing-newline/empty-line markers.
    #[allow(clippy::too_many_arguments, clippy::too_many_lines)]
    pub fn measure_multiline_selection_bidi(
        &mut self,
        text: &str,
        start_byte: usize,
        end_byte: usize,
        max_width_logical: f32,
        font_size: f32,
        line_height: f32,
        font_weight: u16,
        dpi_scale: f32,
        text_direction: u8,
        out_rects: &mut [SelectionRect],
    ) -> usize {
        if text.is_empty() || out_rects.is_empty() {
            return 0;
        }
        let sel_start = clamp_char_boundary(text, start_byte.min(end_byte));
        let sel_end = clamp_char_boundary(text, start_byte.max(end_byte));
        if sel_start >= sel_end {
            return 0;
        }

        let (safe_logical_size, _, _, _, _, safe_dpi) =
            sanitize_physical_text_params(font_size, line_height, font_weight, dpi_scale);
        self.ensure_multiline_cache_bidi(
            text,
            max_width_logical,
            font_size,
            line_height,
            font_weight,
            safe_dpi,
            text_direction,
        );

        let inv_scale = 1.0 / safe_dpi;
        let lh_px = self.multiline_cache.line_height_px;
        let lh_logical = lh_px * inv_scale;
        let newline_marker_w = (safe_logical_size * 0.35).max(4.0);
        let newline_marker_px = newline_marker_w * safe_dpi;
        let mut written = 0_usize;

        for idx in 0..self.multiline_cache.lines.len() {
            if written >= out_rects.len() {
                break;
            }
            let line = self.multiline_cache.lines[idx];
            let overlaps = sel_end > line.byte_start && sel_start < line.byte_end;
            let empty_line_selected = line.byte_start == line.byte_end
                && sel_start <= line.byte_start
                && sel_end > line.byte_start;
            let has_hard_newline = self
                .multiline_cache
                .lines
                .get(idx + 1)
                .is_some_and(|next| next.byte_start > line.byte_end);
            let trailing_newline_only =
                has_hard_newline && sel_start == line.byte_end && sel_end > line.byte_end;
            if !overlaps && !empty_line_selected && !trailing_newline_only {
                continue;
            }

            let includes_trailing_newline = sel_end > line.byte_end;
            if empty_line_selected || trailing_newline_only {
                let marker_x_px = if line.para_is_rtl {
                    (line.align_x_px - newline_marker_px).max(0.0)
                } else {
                    line.align_x_px + line.line_w_px
                };
                out_rects[written] = SelectionRect {
                    x: marker_x_px * inv_scale,
                    y: line.top_y_px * inv_scale,
                    width: newline_marker_w,
                    height: lh_logical,
                };
                written += 1;
                continue;
            }

            let clusters = &self.multiline_cache.clusters
                [line.cluster_start..line.cluster_start + line.cluster_len];
            let seg_start_idx = written;
            let seg_count = collect_bidi_selection_rects_on_line(
                text,
                clusters,
                sel_start,
                sel_end,
                line.align_x_px,
                line.top_y_px,
                lh_px,
                inv_scale,
                &mut out_rects[written..],
            );
            written += seg_count;

            if includes_trailing_newline && seg_count > 0 {
                if line.para_is_rtl {
                    // Extend the visual-leftmost segment leftward to mark the RTL hard newline.
                    let first = &mut out_rects[seg_start_idx];
                    let new_x = (first.x - newline_marker_w).max(0.0);
                    first.width += first.x - new_x;
                    first.x = new_x;
                } else {
                    let last = &mut out_rects[written - 1];
                    last.width += newline_marker_w;
                }
            }
        }

        written
    }

    fn find_visual_line_for_byte(&self, byte_index: usize) -> usize {
        let lines = &self.multiline_cache.lines;
        if lines.is_empty() {
            return 0;
        }
        let mut best = lines.len() - 1;
        for (i, line) in lines.iter().enumerate() {
            if byte_index < line.byte_start {
                return i.saturating_sub(1);
            }
            if byte_index <= line.byte_end {
                best = i;
                if byte_index < line.byte_end
                    || i + 1 >= lines.len()
                    || lines[i + 1].byte_start > byte_index
                {
                    return i;
                }
            }
        }
        best
    }

    #[allow(clippy::too_many_arguments)]
    fn ensure_multiline_cache_bidi(
        &mut self,
        text: &str,
        max_width_logical: f32,
        font_size: f32,
        line_height: f32,
        font_weight: u16,
        safe_dpi: f32,
        text_direction: u8,
    ) {
        let (safe_logical_size, safe_logical_lh, safe_size_px, safe_lh_px, clamped_weight, _) =
            sanitize_physical_text_params(font_size, line_height, font_weight, safe_dpi);

        self.ensure_emoji_font_loaded_if_needed(text);
        let use_bidi = text_direction != TEXT_DIRECTION_INHERIT || has_rtl_or_bidi_chars(text);
        let wrap_px = if use_bidi {
            if max_width_logical.is_finite() && max_width_logical > 0.0 {
                Some(max_width_logical * safe_dpi)
            } else {
                None
            }
        } else {
            wrap_width_px(max_width_logical, safe_dpi)
        };

        let key = MultilineCacheKey {
            text_hash: fnv1a_64(text.as_bytes()),
            text_len: text.len() as u32,
            font_epoch: self.combined_font_epoch(),
            max_width_bits: wrap_px.map_or(0, f32::to_bits),
            font_size_bits: safe_logical_size.to_bits(),
            line_height_bits: safe_logical_lh.to_bits(),
            dpi_scale_bits: safe_dpi.to_bits(),
            font_weight: clamped_weight,
            text_direction,
        };
        if self.multiline_cache.key == Some(key) && self.multiline_cache.text == text {
            return;
        }

        let hit_cap = if use_bidi {
            self.populate_multiline_bidi(
                text,
                wrap_px,
                safe_size_px,
                safe_lh_px,
                clamped_weight,
                safe_dpi,
                text_direction,
            )
        } else {
            self.populate_multiline_ltr_fast(
                text,
                wrap_px,
                safe_size_px,
                safe_lh_px,
                clamped_weight,
            )
        };

        let line_count = self.multiline_cache.lines.len();
        self.multiline_cache.line_height_px = safe_lh_px;
        self.multiline_cache.content_height_px = (line_count as f32) * safe_lh_px;
        self.multiline_cache.text.clear();
        self.multiline_cache.text.push_str(text);
        let mut final_key = key;
        final_key.font_epoch = self.combined_font_epoch();
        self.multiline_cache.key = if hit_cap { None } else { Some(final_key) };
    }

    #[allow(clippy::too_many_arguments, clippy::too_many_lines)]
    fn populate_multiline_bidi(
        &mut self,
        text: &str,
        box_w_px: Option<f32>,
        safe_size_px: f32,
        safe_lh_px: f32,
        clamped_weight: u16,
        safe_dpi: f32,
        text_direction: u8,
    ) -> bool {
        let base_ra = ResolvedSpanAttrs {
            span_index: u32::MAX,
            font_size_px: safe_size_px,
            font_weight: clamped_weight,
            font_family_id: 0,
            letter_spacing_px: 0.0,
            italic: false,
            tabular_nums: false,
        };
        self.rich_cache.span_iter_scratch.clear();
        self.rich_cache
            .span_iter_scratch
            .push((0, text.len(), base_ra));
        let ambient_rtl = text_direction == TEXT_DIRECTION_RTL;
        let hit_cap = self.shape_paragraphs_bidi_into_scratch(
            text,
            base_ra,
            safe_size_px,
            safe_lh_px,
            safe_dpi,
            text_direction,
            ambient_rtl,
        );

        self.multiline_cache.lines.clear();
        self.multiline_cache.clusters.clear();
        let mut y_cursor_px = 0.0_f32;
        let para_count = self.rich_cache.para_meta_scratch.len();

        for p_idx in 0..para_count {
            let meta = self.rich_cache.para_meta_scratch[p_idx];
            let para_is_rtl = (meta.para_level & 1) != 0;
            let seg_start = meta.cluster_start as usize;
            let seg_end = meta.cluster_end as usize;

            if seg_start == seg_end {
                let align_x_px = if para_is_rtl {
                    box_w_px.unwrap_or(0.0)
                } else {
                    0.0
                };
                self.multiline_cache.lines.push(VisualLine {
                    byte_start: meta.byte_start as usize,
                    byte_end: meta.byte_start as usize,
                    top_y_px: y_cursor_px,
                    line_w_px: 0.0,
                    align_x_px,
                    cluster_start: self.multiline_cache.clusters.len(),
                    cluster_len: 0,
                    para_is_rtl,
                });
                y_cursor_px += safe_lh_px;
                continue;
            }

            let mut idx = seg_start;
            while idx < seg_end {
                let line_start_c = idx;
                let mut line_end_c = seg_end;
                if let Some(limit) = box_w_px {
                    let mut cur_x = 0.0_f32;
                    let mut last_ws_break: Option<usize> = None;
                    let mut scan = idx;
                    while scan < seg_end {
                        let c = self.rich_cache.logical_clusters_scratch[scan];
                        let adv = c.advance_px.max(0.0);
                        if scan > line_start_c
                            && !c.is_whitespace
                            && adv > 1e-4
                            && cur_x + adv > limit + 0.01
                        {
                            line_end_c = last_ws_break.unwrap_or(scan);
                            break;
                        }
                        cur_x += adv;
                        if c.is_whitespace {
                            last_ws_break = Some(scan + 1);
                        }
                        scan += 1;
                    }
                }

                let mut min_b =
                    self.rich_cache.logical_clusters_scratch[line_start_c].byte_start as usize;
                let mut max_b = min_b;
                for c_i in line_start_c..line_end_c {
                    let c = self.rich_cache.logical_clusters_scratch[c_i];
                    min_b = min_b.min(c.byte_start as usize);
                    max_b = max_b.max(c.byte_end as usize);
                }

                self.rich_cache.visual_order_scratch.clear();
                self.rich_cache.line_l2_levels_scratch.clear();
                for c_i in line_start_c..line_end_c {
                    self.rich_cache.visual_order_scratch.push(c_i);
                    self.rich_cache
                        .line_l2_levels_scratch
                        .push(self.rich_cache.logical_clusters_scratch[c_i].bidi_level);
                }
                apply_l1_l2_reorder(
                    &mut self.rich_cache.visual_order_scratch,
                    &mut self.rich_cache.line_l2_levels_scratch,
                    &self.rich_cache.logical_clusters_scratch,
                    meta.para_level,
                );

                let cluster_start = self.multiline_cache.clusters.len();
                let mut x_pen = 0.0_f32;
                for &c_idx in &self.rich_cache.visual_order_scratch {
                    let c = self.rich_cache.logical_clusters_scratch[c_idx];
                    let adv = c.advance_px.max(0.0);
                    let x0 = x_pen;
                    let x1 = x_pen + adv;
                    x_pen = x1;
                    self.multiline_cache.clusters.push(VisualCluster {
                        byte_start: clamp_char_boundary(text, c.byte_start as usize),
                        byte_end: clamp_char_boundary(text, c.byte_end as usize),
                        x_start_px: x0,
                        x_end_px: x1,
                        bidi_level: c.bidi_level,
                    });
                }

                let cluster_len = self.multiline_cache.clusters.len() - cluster_start;
                let align_x_px = if para_is_rtl {
                    box_w_px.map_or(0.0, |bw| bw - x_pen)
                } else {
                    0.0
                };
                self.multiline_cache.lines.push(VisualLine {
                    byte_start: clamp_char_boundary(text, min_b),
                    byte_end: clamp_char_boundary(text, max_b),
                    top_y_px: y_cursor_px,
                    line_w_px: x_pen,
                    align_x_px,
                    cluster_start,
                    cluster_len,
                    para_is_rtl,
                });
                y_cursor_px += safe_lh_px;
                idx = line_end_c;
            }
        }

        if self.multiline_cache.lines.is_empty() {
            let align_x_px = if ambient_rtl {
                box_w_px.unwrap_or(0.0)
            } else {
                0.0
            };
            self.multiline_cache.lines.push(VisualLine {
                byte_start: 0,
                byte_end: 0,
                top_y_px: 0.0,
                line_w_px: 0.0,
                align_x_px,
                cluster_start: 0,
                cluster_len: 0,
                para_is_rtl: ambient_rtl,
            });
        }

        hit_cap
    }

    #[allow(clippy::too_many_lines)]
    fn populate_multiline_ltr_fast(
        &mut self,
        text: &str,
        max_w_px: Option<f32>,
        safe_size_px: f32,
        safe_lh_px: f32,
        clamped_weight: u16,
    ) -> bool {
        let metrics = Metrics::new(safe_size_px, safe_lh_px);
        self.scratch_buffer
            .set_metrics(&mut self.font_system, metrics);
        self.scratch_buffer
            .set_wrap(&mut self.font_system, Wrap::WordOrGlyph);
        self.scratch_buffer
            .set_size(&mut self.font_system, max_w_px, None);

        let matched_weight = crate::atlas_rich::resolve_sans_weight_for(
            self.font_system.db(),
            FontStyle::Normal,
            clamped_weight,
        )
        .unwrap_or(Weight(clamped_weight));
        let attrs = Attrs::new()
            .family(Family::SansSerif)
            .weight(matched_weight);
        let initial_shaping = select_shaping(text);
        self.scratch_buffer
            .set_text(&mut self.font_system, text, attrs, initial_shaping);
        self.scratch_buffer
            .shape_until_scroll(&mut self.font_system, false);
        let fb = self.resolve_os_fallback_after_shape(initial_shaping, FontStyle::Normal);
        if fb.loaded_new_face || fb.needs_advanced_reshape {
            self.scratch_buffer
                .set_text(&mut self.font_system, text, attrs, Shaping::Advanced);
            self.scratch_buffer
                .shape_until_scroll(&mut self.font_system, false);
        }

        self.multiline_cache.para_starts.clear();
        self.multiline_cache.para_starts.push(0);
        for (i, b) in text.bytes().enumerate() {
            if b == b'\n' {
                self.multiline_cache.para_starts.push(i + 1);
            }
        }

        self.multiline_cache.lines.clear();
        self.multiline_cache.clusters.clear();

        let mut last_top_y = 0.0_f32;
        for run in self.scratch_buffer.layout_runs() {
            let para_start = self
                .multiline_cache
                .para_starts
                .get(run.line_i)
                .copied()
                .unwrap_or(text.len());
            let cluster_start = self.multiline_cache.clusters.len();
            let mut min_byte = usize::MAX;
            let mut max_byte = 0_usize;

            for glyph in run.glyphs {
                let b_start = clamp_char_boundary(text, para_start.saturating_add(glyph.start));
                let b_end = clamp_char_boundary(text, para_start.saturating_add(glyph.end));
                min_byte = min_byte.min(b_start);
                max_byte = max_byte.max(b_end);
                let x_start = glyph.x;
                let x_end = glyph.x + glyph.w;
                if self.multiline_cache.clusters.len() > cluster_start {
                    if let Some(last) = self.multiline_cache.clusters.last_mut() {
                        if last.byte_start == b_start && last.byte_end == b_end {
                            last.x_start_px = last.x_start_px.min(x_start);
                            last.x_end_px = last.x_end_px.max(x_end);
                            continue;
                        }
                    }
                }
                self.multiline_cache.clusters.push(VisualCluster {
                    byte_start: b_start,
                    byte_end: b_end,
                    x_start_px: x_start,
                    x_end_px: x_end,
                    bidi_level: 0,
                });
            }

            let cluster_len = self.multiline_cache.clusters.len() - cluster_start;
            let (line_byte_start, line_byte_end) = if cluster_len == 0 {
                (para_start, para_start)
            } else {
                (min_byte, max_byte)
            };
            last_top_y = run.line_top;
            self.multiline_cache.lines.push(VisualLine {
                byte_start: line_byte_start,
                byte_end: line_byte_end,
                top_y_px: run.line_top,
                line_w_px: run.line_w,
                align_x_px: 0.0,
                cluster_start,
                cluster_len,
                para_is_rtl: false,
            });
        }

        if text.ends_with('\n')
            && self
                .multiline_cache
                .lines
                .last()
                .is_none_or(|l| l.byte_start < text.len())
        {
            let next_y = if self.multiline_cache.lines.is_empty() {
                0.0
            } else {
                last_top_y + safe_lh_px
            };
            self.multiline_cache.lines.push(VisualLine {
                byte_start: text.len(),
                byte_end: text.len(),
                top_y_px: next_y,
                line_w_px: 0.0,
                align_x_px: 0.0,
                cluster_start: self.multiline_cache.clusters.len(),
                cluster_len: 0,
                para_is_rtl: false,
            });
        }

        if self.multiline_cache.lines.is_empty() {
            self.multiline_cache.lines.push(VisualLine {
                byte_start: 0,
                byte_end: 0,
                top_y_px: 0.0,
                line_w_px: 0.0,
                align_x_px: 0.0,
                cluster_start: 0,
                cluster_len: 0,
                para_is_rtl: false,
            });
        }

        fb.hit_query_cap
    }
}
