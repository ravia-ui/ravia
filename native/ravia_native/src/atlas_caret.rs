//! Single-line caret measurement/hit-test cache extracted from [`crate::atlas`] plus shared
//! physical wrap-width and typography sanitization helpers reused by multi-line `<TextArea>`.

use cosmic_text::{Attrs, Family, Metrics, Shaping, Style as FontStyle, Weight, Wrap};

use crate::abi_m7a::{TEXT_DIRECTION_INHERIT, TEXT_DIRECTION_LTR, TEXT_DIRECTION_RTL};
use crate::atlas::{clamp_char_boundary, fnv1a_64, select_shaping, GlyphAtlas};
use crate::atlas_bidi::{apply_l1_l2_reorder, has_rtl_or_bidi_chars};
use crate::atlas_bidi_query::{hit_test_bidi_line, measure_bidi_caret_x_on_line, BidiCell};
use crate::atlas_fonts::ResolvedSpanAttrs;

#[derive(Copy, Clone, Debug, Eq, PartialEq)]
struct CaretCacheKey {
    text_hash: u64,
    text_len: u32,
    font_epoch: u64,
    font_size_bits: u32,
    line_height_bits: u32,
    dpi_scale_bits: u32,
    font_weight: u16,
    text_direction: u8,
}

#[derive(Copy, Clone, Debug)]
struct CaretCluster {
    byte_start: usize,
    byte_end: usize,
    x_start_px: f32,
    x_end_px: f32,
    bidi_level: u8,
}

impl BidiCell for CaretCluster {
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

/// Reusable 1-entry shaping cache for single-line `<TextInput>` caret measurement and hit-testing.
pub struct SingleLineCaretCache {
    key: Option<CaretCacheKey>,
    text: String,
    clusters: Vec<CaretCluster>,
    total_width_px: f32,
    para_is_rtl: bool,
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
            para_is_rtl: false,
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
    /// single-line `text` using default `TextDirection::Inherit`.
    pub fn measure_caret_x(
        &mut self,
        text: &str,
        byte_index: usize,
        font_size: f32,
        line_height: f32,
        font_weight: u16,
        dpi_scale: f32,
    ) -> f32 {
        self.measure_caret_x_bidi(
            text,
            byte_index,
            font_size,
            line_height,
            font_weight,
            dpi_scale,
            TEXT_DIRECTION_INHERIT,
        )
    }

    /// Direction-aware single-line caret X measurement honoring explicit `text_direction` and
    /// `UAX #9` visual reordering (`0` steady-state allocations on cache hit).
    #[allow(clippy::too_many_arguments)]
    pub fn measure_caret_x_bidi(
        &mut self,
        text: &str,
        byte_index: usize,
        font_size: f32,
        line_height: f32,
        font_weight: u16,
        dpi_scale: f32,
        text_direction: u8,
    ) -> f32 {
        let safe_dpi = if dpi_scale.is_finite() && dpi_scale > 0.0 {
            dpi_scale
        } else {
            1.0
        };
        if text.is_empty() {
            return 0.0;
        }
        let clamped_idx = clamp_char_boundary(text, byte_index);
        if clamped_idx == 0
            && matches!(text_direction, TEXT_DIRECTION_INHERIT | TEXT_DIRECTION_LTR)
            && text.is_ascii()
        {
            return 0.0;
        }

        self.ensure_single_line_caret_cache_bidi(
            text,
            font_size,
            line_height,
            font_weight,
            safe_dpi,
            text_direction,
        );

        let x_px = measure_bidi_caret_x_on_line(
            text,
            &self.caret_cache.clusters,
            0,
            text.len(),
            self.caret_cache.total_width_px,
            self.caret_cache.para_is_rtl,
            clamped_idx,
        );
        x_px / safe_dpi
    }

    /// Hit-tests a logical X coordinate (in points) against single-line `text` using default
    /// `TextDirection::Inherit`.
    pub fn hit_test_x(
        &mut self,
        text: &str,
        logical_x: f32,
        font_size: f32,
        line_height: f32,
        font_weight: u16,
        dpi_scale: f32,
    ) -> usize {
        self.hit_test_x_bidi(
            text,
            logical_x,
            font_size,
            line_height,
            font_weight,
            dpi_scale,
            TEXT_DIRECTION_INHERIT,
        )
    }

    /// Direction-aware single-line pointer hit-testing honoring explicit `text_direction` and
    /// `UAX #9` visual reordering.
    #[allow(clippy::too_many_arguments)]
    pub fn hit_test_x_bidi(
        &mut self,
        text: &str,
        logical_x: f32,
        font_size: f32,
        line_height: f32,
        font_weight: u16,
        dpi_scale: f32,
        text_direction: u8,
    ) -> usize {
        let safe_dpi = if dpi_scale.is_finite() && dpi_scale > 0.0 {
            dpi_scale
        } else {
            1.0
        };
        if text.is_empty() || !logical_x.is_finite() {
            return 0;
        }
        if logical_x <= 0.0
            && matches!(text_direction, TEXT_DIRECTION_INHERIT | TEXT_DIRECTION_LTR)
            && text.is_ascii()
        {
            return 0;
        }

        self.ensure_single_line_caret_cache_bidi(
            text,
            font_size,
            line_height,
            font_weight,
            safe_dpi,
            text_direction,
        );

        let target_px = logical_x * safe_dpi;
        let (byte_idx, _) = hit_test_bidi_line(
            text,
            &self.caret_cache.clusters,
            0,
            text.len(),
            self.caret_cache.total_width_px,
            self.caret_cache.para_is_rtl,
            target_px,
        );
        byte_idx
    }

    #[allow(clippy::too_many_arguments)]
    fn ensure_single_line_caret_cache_bidi(
        &mut self,
        text: &str,
        font_size: f32,
        line_height: f32,
        font_weight: u16,
        dpi_scale: f32,
        text_direction: u8,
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
            font_epoch: self.combined_font_epoch(),
            font_size_bits: safe_logical_size.to_bits(),
            line_height_bits: safe_logical_line_height.to_bits(),
            dpi_scale_bits: safe_dpi.to_bits(),
            font_weight: clamped_weight,
            text_direction,
        };
        if self.caret_cache.key == Some(key) && self.caret_cache.text == text {
            return;
        }

        let use_bidi = text_direction != TEXT_DIRECTION_INHERIT || has_rtl_or_bidi_chars(text);
        let hit_query_cap = if use_bidi {
            self.populate_caret_cache_bidi(
                text,
                safe_size_px,
                safe_line_height_px,
                clamped_weight,
                safe_dpi,
                text_direction,
            )
        } else {
            self.populate_caret_cache_ltr_fast(
                text,
                safe_size_px,
                safe_line_height_px,
                clamped_weight,
            )
        };

        let mut final_key = key;
        final_key.font_epoch = self.combined_font_epoch();
        self.caret_cache.text.clear();
        self.caret_cache.text.push_str(text);
        self.caret_cache.key = if hit_query_cap { None } else { Some(final_key) };
    }

    fn populate_caret_cache_bidi(
        &mut self,
        text: &str,
        safe_size_px: f32,
        safe_line_height_px: f32,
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
            safe_line_height_px,
            safe_dpi,
            text_direction,
            ambient_rtl,
        );

        self.caret_cache.clusters.clear();
        let mut total_w = 0.0_f32;
        let mut para_is_rtl = ambient_rtl;

        if let Some(&meta) = self.rich_cache.para_meta_scratch.first() {
            para_is_rtl = (meta.para_level & 1) != 0;
            let c_start = meta.cluster_start as usize;
            let c_end = meta.cluster_end as usize;

            self.rich_cache.visual_order_scratch.clear();
            self.rich_cache.line_l2_levels_scratch.clear();
            for c_i in c_start..c_end {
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

            for &c_idx in &self.rich_cache.visual_order_scratch {
                let c = self.rich_cache.logical_clusters_scratch[c_idx];
                let adv = c.advance_px.max(0.0);
                let x_start = total_w;
                let x_end = total_w + adv;
                total_w = x_end;
                self.caret_cache.clusters.push(CaretCluster {
                    byte_start: clamp_char_boundary(text, c.byte_start as usize),
                    byte_end: clamp_char_boundary(text, c.byte_end as usize),
                    x_start_px: x_start,
                    x_end_px: x_end,
                    bidi_level: c.bidi_level,
                });
            }
        }

        self.caret_cache.total_width_px = total_w;
        self.caret_cache.para_is_rtl = para_is_rtl;
        hit_cap
    }

    fn populate_caret_cache_ltr_fast(
        &mut self,
        text: &str,
        safe_size_px: f32,
        safe_line_height_px: f32,
        clamped_weight: u16,
    ) -> bool {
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
                    bidi_level: 0,
                });
            }
        }

        self.caret_cache.total_width_px = total_w;
        self.caret_cache.para_is_rtl = false;
        fb.hit_query_cap
    }
}
