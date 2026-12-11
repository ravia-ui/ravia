//! Single-line caret measurement/hit-test cache extracted from [`crate::atlas`] plus shared
//! physical wrap-width and typography sanitization helpers reused by multi-line `<TextArea>`.

use cosmic_text::{Attrs, Family, Metrics, Shaping, Style as FontStyle, Weight, Wrap};

use crate::atlas::{clamp_char_boundary, fnv1a_64, select_shaping, GlyphAtlas};

#[derive(Copy, Clone, Debug, Eq, PartialEq)]
struct CaretCacheKey {
    text_hash: u64,
    text_len: u32,
    font_size_bits: u32,
    line_height_bits: u32,
    dpi_scale_bits: u32,
    font_weight: u16,
}

#[derive(Copy, Clone, Debug)]
struct CaretCluster {
    byte_start: usize,
    byte_end: usize,
    x_start_px: f32,
    x_end_px: f32,
}

/// Reusable 1-entry shaping cache for single-line `<TextInput>` caret measurement and hit-testing.
pub struct SingleLineCaretCache {
    key: Option<CaretCacheKey>,
    text: String,
    clusters: Vec<CaretCluster>,
    total_width_px: f32,
}

impl SingleLineCaretCache {
    /// Creates an empty pre-allocated single-line caret cache.
    #[must_use]
    pub fn new() -> Self {
        Self {
            key: None,
            text: String::with_capacity(256),
            clusters: Vec::with_capacity(128),
            total_width_px: 0.0,
        }
    }

    /// Invalidates the cached single-line shaping state after font-database updates.
    pub(crate) const fn invalidate(&mut self) {
        self.key = None;
    }
}

/// Sanitizes logical font size, line height, weight, and DPI into physical `cosmic-text` parameters.
#[must_use]
pub fn sanitize_physical_text_params(
    font_size: f32,
    line_height: f32,
    font_weight: u16,
    dpi_scale: f32,
) -> (f32, f32, f32, f32, u16, f32) {
    let safe_dpi = if dpi_scale.is_finite() && dpi_scale > 0.0 {
        dpi_scale
    } else {
        1.0
    };
    let safe_logical_size = if font_size.is_finite() {
        font_size.clamp(6.0, 256.0)
    } else {
        14.0
    };
    let safe_logical_line_height = if line_height.is_finite() && line_height > 0.0 {
        line_height.clamp(1.0, 1024.0)
    } else {
        (safe_logical_size * 1.35).ceil()
    };
    let safe_size_px = (safe_logical_size * safe_dpi).clamp(6.0, 512.0);
    let safe_line_height_px = (safe_logical_line_height * safe_dpi).clamp(1.0, 2048.0);
    let clamped_weight = font_weight.clamp(100, 900);
    (
        safe_logical_size,
        safe_logical_line_height,
        safe_size_px,
        safe_line_height_px,
        clamped_weight,
        safe_dpi,
    )
}

/// Computes the exact physical wrap width used by both rendered `<Text>` and multi-line `<TextArea>`
/// (`(max_width_logical * dpi_scale).ceil() + 2.0`), guaranteeing 1:1 line-break parity.
#[must_use]
pub fn wrap_width_px(max_width_logical: f32, dpi_scale: f32) -> Option<f32> {
    if max_width_logical.is_finite() && max_width_logical > 0.0 {
        Some((max_width_logical * dpi_scale).ceil() + 2.0)
    } else {
        None
    }
}

impl GlyphAtlas {
    /// Measures the logical X offset (in points) for a caret positioned at UTF-8 `byte_index` in
    /// single-line `text`, shaping at physical `font_size * dpi_scale` with a 1-entry shaping cache.
    pub fn measure_caret_x(
        &mut self,
        text: &str,
        byte_index: usize,
        font_size: f32,
        line_height: f32,
        font_weight: u16,
        dpi_scale: f32,
    ) -> f32 {
        let safe_dpi = if dpi_scale.is_finite() && dpi_scale > 0.0 {
            dpi_scale
        } else {
            1.0
        };
        if text.is_empty() || byte_index == 0 {
            return 0.0;
        }
        let clamped_idx = clamp_char_boundary(text, byte_index);
        if clamped_idx == 0 {
            return 0.0;
        }

        self.ensure_single_line_caret_cache(text, font_size, line_height, font_weight, safe_dpi);
        if clamped_idx >= text.len() {
            return self.caret_cache.total_width_px / safe_dpi;
        }

        for cluster in &self.caret_cache.clusters {
            if clamped_idx <= cluster.byte_start {
                return cluster.x_start_px / safe_dpi;
            }
            if clamped_idx < cluster.byte_end {
                let span = (cluster.byte_end - cluster.byte_start) as f32;
                let frac = ((clamped_idx - cluster.byte_start) as f32 / span).clamp(0.0, 1.0);
                let px = (cluster.x_end_px - cluster.x_start_px).mul_add(frac, cluster.x_start_px);
                return px / safe_dpi;
            }
        }

        self.caret_cache.total_width_px / safe_dpi
    }

    /// Hit-tests a logical X coordinate (in points) against single-line `text`, returning the
    /// nearest valid UTF-8 scalar boundary byte index.
    pub fn hit_test_x(
        &mut self,
        text: &str,
        logical_x: f32,
        font_size: f32,
        line_height: f32,
        font_weight: u16,
        dpi_scale: f32,
    ) -> usize {
        let safe_dpi = if dpi_scale.is_finite() && dpi_scale > 0.0 {
            dpi_scale
        } else {
            1.0
        };
        if text.is_empty() || !logical_x.is_finite() || logical_x <= 0.0 {
            return 0;
        }

        self.ensure_single_line_caret_cache(text, font_size, line_height, font_weight, safe_dpi);
        let target_px = logical_x * safe_dpi;
        if target_px >= self.caret_cache.total_width_px {
            return text.len();
        }

        for cluster in &self.caret_cache.clusters {
            if target_px < cluster.x_end_px {
                let mid = (cluster.x_start_px + cluster.x_end_px) * 0.5;
                let chosen = if target_px < mid {
                    cluster.byte_start
                } else {
                    cluster.byte_end
                };
                return clamp_char_boundary(text, chosen);
            }
        }

        text.len()
    }

    fn ensure_single_line_caret_cache(
        &mut self,
        text: &str,
        font_size: f32,
        line_height: f32,
        font_weight: u16,
        dpi_scale: f32,
    ) {
        let (
            safe_logical_size,
            safe_logical_line_height,
            safe_size_px,
            safe_line_height_px,
            clamped_weight,
            safe_dpi,
        ) = sanitize_physical_text_params(font_size, line_height, font_weight, dpi_scale);

        self.ensure_emoji_font_loaded_if_needed(text);
        let key = CaretCacheKey {
            text_hash: fnv1a_64(text.as_bytes()),
            text_len: text.len() as u32,
            font_size_bits: safe_logical_size.to_bits(),
            line_height_bits: safe_logical_line_height.to_bits(),
            dpi_scale_bits: safe_dpi.to_bits(),
            font_weight: clamped_weight,
        };
        if self.caret_cache.key == Some(key) && self.caret_cache.text == text {
            return;
        }

        let metrics = Metrics::new(safe_size_px, safe_line_height_px);
        self.scratch_buffer
            .set_metrics(&mut self.font_system, metrics);
        self.scratch_buffer
            .set_wrap(&mut self.font_system, Wrap::None);
        self.scratch_buffer
            .set_size(&mut self.font_system, None, None);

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

        self.caret_cache.clusters.clear();
        let mut total_w = 0.0_f32;
        if let Some(run) = self.scratch_buffer.layout_runs().next() {
            total_w = run.line_w;
            for glyph in run.glyphs {
                let b_start = clamp_char_boundary(text, glyph.start);
                let b_end = clamp_char_boundary(text, glyph.end);
                let x_start = glyph.x;
                let x_end = glyph.x + glyph.w;
                if let Some(last) = self.caret_cache.clusters.last_mut() {
                    if last.byte_start == b_start && last.byte_end == b_end {
                        last.x_start_px = last.x_start_px.min(x_start);
                        last.x_end_px = last.x_end_px.max(x_end);
                        continue;
                    }
                }
                self.caret_cache.clusters.push(CaretCluster {
                    byte_start: b_start,
                    byte_end: b_end,
                    x_start_px: x_start,
                    x_end_px: x_end,
                });
            }
        }

        self.caret_cache.text.clear();
        self.caret_cache.text.push_str(text);
        self.caret_cache.total_width_px = total_w;
        self.caret_cache.key = if fb.hit_query_cap { None } else { Some(key) };
    }
}
