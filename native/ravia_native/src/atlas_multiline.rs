//! Multi-line wrapped `<TextArea>` caret measurement, `(x, y)` hit-testing, and per-visual-line
//! selection highlight rectangles backed by `cosmic-text` (`Wrap::WordOrGlyph`) sharing exact
//! wrap-width parity with [`crate::atlas::GlyphAtlas`].

use cosmic_text::{Attrs, Family, Metrics, Shaping, Style as FontStyle, Weight, Wrap};

use crate::abi_m4b::{MultilineCaretMetrics, SelectionRect};
use crate::atlas::{clamp_char_boundary, fnv1a_64, select_shaping, GlyphAtlas};
use crate::atlas_caret::{sanitize_physical_text_params, wrap_width_px};

#[derive(Copy, Clone, Debug, Eq, PartialEq)]
struct MultilineCacheKey {
    text_hash: u64,
    text_len: u32,
    max_width_bits: u32,
    font_size_bits: u32,
    line_height_bits: u32,
    dpi_scale_bits: u32,
    font_weight: u16,
}

#[derive(Copy, Clone, Debug)]
struct VisualCluster {
    byte_start: usize,
    byte_end: usize,
    x_start_px: f32,
    x_end_px: f32,
}

#[derive(Copy, Clone, Debug)]
struct VisualLine {
    byte_start: usize,
    byte_end: usize,
    top_y_px: f32,
    line_w_px: f32,
    cluster_start: usize,
    cluster_len: usize,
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
    /// `byte_index` inside wrapped multi-line `text`.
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
        let (_, safe_logical_lh, _, _, _, safe_dpi) =
            sanitize_physical_text_params(font_size, line_height, font_weight, dpi_scale);
        if text.is_empty() {
            return MultilineCaretMetrics {
                x: 0.0,
                y: 0.0,
                line_height: safe_logical_lh,
                visual_line_index: 0,
                line_count: 1,
                content_height: safe_logical_lh,
            };
        }

        self.ensure_multiline_cache(
            text,
            max_width_logical,
            font_size,
            line_height,
            font_weight,
            safe_dpi,
        );

        let clamped_idx = clamp_char_boundary(text, byte_index);
        let line_count = self.multiline_cache.lines.len().max(1);
        let lh_logical = self.multiline_cache.line_height_px / safe_dpi;
        let content_h_logical = self.multiline_cache.content_height_px / safe_dpi;

        let line_idx = self.find_visual_line_for_byte(clamped_idx);
        let line = self.multiline_cache.lines[line_idx];
        let caret_x_px = self.measure_x_on_visual_line(line, clamped_idx);

        MultilineCaretMetrics {
            x: caret_x_px / safe_dpi,
            y: line.top_y_px / safe_dpi,
            line_height: lh_logical,
            visual_line_index: line_idx as u32,
            line_count: line_count as u32,
            content_height: content_h_logical,
        }
    }

    /// Hit-tests logical `(logical_x, logical_y)` inside wrapped multi-line `text`, returning the
    /// nearest valid UTF-8 scalar boundary byte index.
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
        let (_, _, _, _, _, safe_dpi) =
            sanitize_physical_text_params(font_size, line_height, font_weight, dpi_scale);
        if text.is_empty() {
            return 0;
        }

        self.ensure_multiline_cache(
            text,
            max_width_logical,
            font_size,
            line_height,
            font_weight,
            safe_dpi,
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
            logical_x.max(0.0) * safe_dpi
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
        if col_px <= 0.0 || line.cluster_len == 0 {
            return clamp_char_boundary(text, line.byte_start);
        }
        if col_px >= line.line_w_px {
            return clamp_char_boundary(text, line.byte_end);
        }

        let clusters = &self.multiline_cache.clusters
            [line.cluster_start..line.cluster_start + line.cluster_len];
        for c in clusters {
            if col_px < c.x_end_px {
                let mid = (c.x_start_px + c.x_end_px) * 0.5;
                let chosen = if col_px < mid {
                    c.byte_start
                } else {
                    c.byte_end
                };
                return clamp_char_boundary(text, chosen);
            }
        }

        clamp_char_boundary(text, line.byte_end)
    }

    /// Computes per-visual-line selection highlight rectangles for `[start_byte, end_byte)` in
    /// wrapped multi-line `text`, writing up to `out_rects.len()` entries and returning the count.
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
        self.ensure_multiline_cache(
            text,
            max_width_logical,
            font_size,
            line_height,
            font_weight,
            safe_dpi,
        );

        let lh_logical = self.multiline_cache.line_height_px / safe_dpi;
        let newline_marker_w = (safe_logical_size * 0.35).max(4.0);
        let mut written = 0_usize;

        for idx in 0..self.multiline_cache.lines.len() {
            if written >= out_rects.len() {
                break;
            }
            let line = self.multiline_cache.lines[idx];
            // Include lines whose byte range overlaps `[sel_start, sel_end)`, empty lines enclosed
            // inside a multi-line selection (`\n\n`), and lines where only the trailing hard `\n`
            // is selected (`sel_start == line.byte_end && sel_end > line.byte_end`).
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

            let x0_px = if sel_start <= line.byte_start {
                0.0
            } else {
                self.measure_x_on_visual_line(line, sel_start)
            };
            let mut x1_px = if sel_end >= line.byte_end {
                line.line_w_px
            } else {
                self.measure_x_on_visual_line(line, sel_end)
            };

            let includes_trailing_newline = sel_end > line.byte_end;
            if includes_trailing_newline || empty_line_selected {
                x1_px =
                    (x1_px + newline_marker_w * safe_dpi).max(x0_px + newline_marker_w * safe_dpi);
            }

            let width_logical = ((x1_px - x0_px) / safe_dpi).max(0.0);
            if width_logical > 0.0 {
                out_rects[written] = SelectionRect {
                    x: x0_px / safe_dpi,
                    y: line.top_y_px / safe_dpi,
                    width: width_logical,
                    height: lh_logical,
                };
                written += 1;
            }
        }

        written
    }

    fn find_visual_line_for_byte(&self, byte_index: usize) -> usize {
        let lines = &self.multiline_cache.lines;
        if lines.is_empty() {
            return 0;
        }
        // Scan visual lines in order; when a soft wrap splits at `byte_index`, prefer the line
        // whose start <= byte_index <= end, breaking ties at explicit `\n` boundaries onto the
        // next line (so caret right after `\n` sits on the new line!).
        let mut best = lines.len() - 1;
        for (i, line) in lines.iter().enumerate() {
            if byte_index < line.byte_start {
                return i.saturating_sub(1);
            }
            if byte_index <= line.byte_end {
                best = i;
                // If this line ends strictly before the next line's start (hard `\n`), keep `i`
                // because `byte_index == line.byte_end` is BEFORE the `\n`, whereas `byte_index ==
                // next.byte_start` is AFTER the `\n` and will match the next iteration.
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

    fn measure_x_on_visual_line(&self, line: VisualLine, byte_index: usize) -> f32 {
        if byte_index <= line.byte_start || line.cluster_len == 0 {
            return 0.0;
        }
        if byte_index >= line.byte_end {
            return line.line_w_px;
        }
        let clusters = &self.multiline_cache.clusters
            [line.cluster_start..line.cluster_start + line.cluster_len];
        for c in clusters {
            if byte_index <= c.byte_start {
                return c.x_start_px;
            }
            if byte_index < c.byte_end {
                let span = (c.byte_end - c.byte_start) as f32;
                let frac = ((byte_index - c.byte_start) as f32 / span).clamp(0.0, 1.0);
                return (c.x_end_px - c.x_start_px).mul_add(frac, c.x_start_px);
            }
        }
        line.line_w_px
    }

    fn ensure_multiline_cache(
        &mut self,
        text: &str,
        max_width_logical: f32,
        font_size: f32,
        line_height: f32,
        font_weight: u16,
        safe_dpi: f32,
    ) {
        let (safe_logical_size, safe_logical_lh, safe_size_px, safe_lh_px, clamped_weight, _) =
            sanitize_physical_text_params(font_size, line_height, font_weight, safe_dpi);

        self.ensure_emoji_font_loaded_if_needed(text);
        let max_w_px = wrap_width_px(max_width_logical, safe_dpi);
        let key = MultilineCacheKey {
            text_hash: fnv1a_64(text.as_bytes()),
            text_len: text.len() as u32,
            max_width_bits: max_w_px.map_or(0, f32::to_bits),
            font_size_bits: safe_logical_size.to_bits(),
            line_height_bits: safe_logical_lh.to_bits(),
            dpi_scale_bits: safe_dpi.to_bits(),
            font_weight: clamped_weight,
        };
        if self.multiline_cache.key == Some(key) && self.multiline_cache.text == text {
            return;
        }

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

        self.populate_multiline_lines(text, safe_lh_px);
        let line_count = self.multiline_cache.lines.len();
        self.multiline_cache.line_height_px = safe_lh_px;
        self.multiline_cache.content_height_px = (line_count as f32) * safe_lh_px;
        self.multiline_cache.text.clear();
        self.multiline_cache.text.push_str(text);
        self.multiline_cache.key = if fb.hit_query_cap { None } else { Some(key) };
    }

    fn populate_multiline_lines(&mut self, text: &str, safe_lh_px: f32) {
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
                cluster_start,
                cluster_len,
            });
        }

        // Synthesize a trailing empty visual line after trailing `\n` so the caret sits at `(0, next_y)`.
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
                cluster_start: self.multiline_cache.clusters.len(),
                cluster_len: 0,
            });
        }

        if self.multiline_cache.lines.is_empty() {
            self.multiline_cache.lines.push(VisualLine {
                byte_start: 0,
                byte_end: 0,
                top_y_px: 0.0,
                line_w_px: 0.0,
                cluster_start: 0,
                cluster_len: 0,
            });
        }
    }
}
