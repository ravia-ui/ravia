//! Unicode Bidirectional Algorithm (`UAX #9`) shaping, logical wrapping, and `L1`/`L2` reordering.
//!
//! Shared across `<Text>`, `<RichText>`, `<TextInput>`, and `<TextArea>` for directional run
//! partitioning, `RLO`/`LRO`…`PDF` framing, RTL-aware ellipsis, and physical/logical alignment.

use cosmic_text::{CacheKeyFlags, Metrics, Shaping, Wrap};
use unicode_bidi::{bidi_class, BidiClass, BidiInfo, Level};

use crate::abi_m7a::{TEXT_DIRECTION_AUTO, TEXT_DIRECTION_LTR, TEXT_DIRECTION_RTL};
use crate::atlas::{select_shaping, GlyphAtlas};
pub(crate) use crate::atlas_bidi_query::{apply_l1_l2_reorder, compute_line_align_x};
use crate::atlas_bidi_query::{build_logical_clusters_for_run, measure_cluster_slice_width};
use crate::atlas_fonts::{
    CachedRichGlyph, CachedRichLine, ExtTextRequest, LogicalCluster, ParagraphMeta,
    ResolvedSpanAttrs, UnwrappedGlyph,
};
use crate::atlas_rich::{compute_adjusted_glyph_advance, make_attrs_from_registry};
use crate::system_font_fallback::MAX_OS_QUERIES_PER_PASS;

/// Returns `true` for explicit Unicode Bidi format controls stripped prior to `RLO`/`LRO` framing
/// (deliberately preserving `U+200C` ZWNJ and `U+200D` ZWJ for Arabic/Indic cursive shaping).
#[must_use]
pub const fn is_bidi_control_char(ch: char) -> bool {
    matches!(
        ch,
        '\u{061C}' | '\u{200E}'..='\u{200F}' | '\u{202A}'..='\u{202E}' | '\u{2066}'..='\u{2069}'
    )
}

/// Fast ASCII early-out + full Unicode plane `unicode_bidi::bidi_class` scan (BMP + SMP) returning
/// `true` when `text` contains any RTL script, Arabic-Indic digit, or explicit Bidi control scalar.
#[must_use]
pub fn has_rtl_or_bidi_chars(text: &str) -> bool {
    if text.is_ascii() {
        return false;
    }
    text.chars().any(|ch| {
        matches!(
            bidi_class(ch),
            BidiClass::R
                | BidiClass::AL
                | BidiClass::AN
                | BidiClass::RLE
                | BidiClass::RLO
                | BidiClass::RLI
                | BidiClass::LRE
                | BidiClass::LRO
                | BidiClass::LRI
                | BidiClass::FSI
                | BidiClass::PDF
                | BidiClass::PDI
        )
    })
}

/// Resolves the `UAX #9` base paragraph embedding level for `para` given explicit `text_direction`
/// and container `ambient_rtl` (locked Option 2A: neutral-only `Auto` falls back to `ambient_rtl`).
#[must_use]
pub fn resolve_paragraph_base_level(para: &str, text_direction: u8, ambient_rtl: bool) -> Level {
    match text_direction {
        TEXT_DIRECTION_LTR => Level::ltr(),
        TEXT_DIRECTION_RTL => Level::rtl(),
        TEXT_DIRECTION_AUTO => {
            for ch in para.chars() {
                match bidi_class(ch) {
                    BidiClass::L => return Level::ltr(),
                    BidiClass::R | BidiClass::AL => return Level::rtl(),
                    _ => {}
                }
            }
            if ambient_rtl {
                Level::rtl()
            } else {
                Level::ltr()
            }
        }
        _ => {
            if ambient_rtl {
                Level::rtl()
            } else {
                Level::ltr()
            }
        }
    }
}

/// Computes per-byte resolved `UAX #9` embedding levels for a single paragraph into `out_levels`.
pub fn analyze_paragraph_bidi(para: &str, base_level: Level, out_levels: &mut Vec<Level>) {
    out_levels.clear();
    if para.is_empty() {
        return;
    }
    if para.is_ascii() && base_level.is_ltr() {
        out_levels.resize(para.len(), Level::ltr());
        return;
    }
    let bidi_info = BidiInfo::new(para, Some(base_level));
    out_levels.extend_from_slice(&bidi_info.levels);
}

#[derive(Copy, Clone, Eq, PartialEq)]
struct ShapingKey {
    font_size_bits: u32,
    font_weight: u16,
    font_family_id: u16,
    italic: bool,
    tabular_nums: bool,
}

impl ShapingKey {
    const fn from_attrs(a: ResolvedSpanAttrs) -> Self {
        Self {
            font_size_bits: a.font_size_px.to_bits(),
            font_weight: a.font_weight,
            font_family_id: a.font_family_id,
            italic: a.italic,
            tabular_nums: a.tabular_nums,
        }
    }
}

fn find_span_attrs_at(
    spans: &[(usize, usize, ResolvedSpanAttrs)],
    byte_pos: usize,
    base_ra: ResolvedSpanAttrs,
) -> (ResolvedSpanAttrs, usize) {
    for &(s, e, ra) in spans {
        if byte_pos >= s && byte_pos < e {
            return (ra, e);
        }
    }
    (base_ra, usize::MAX)
}

/// Result of wrapping, reordering, and emitting all paragraphs into `RichLayoutCache`.
pub(crate) struct BidiLayoutMetrics {
    pub max_line_w_px: f32,
    pub total_h_px: f32,
    pub overflowed_x: bool,
    pub overflowed_left: bool,
    pub overflowed_right: bool,
}

impl GlyphAtlas {
    /// Shapes all paragraphs in `text` into `rich_cache.raw_scratch`, `logical_clusters_scratch`,
    /// and `para_meta_scratch` using `UAX #9` logical runs and a single shared OS fallback budget.
    ///
    /// Returns `true` if the shared `MAX_OS_QUERIES_PER_PASS` fallback cap was hit.
    #[allow(clippy::too_many_arguments, clippy::too_many_lines)]
    pub(crate) fn shape_paragraphs_bidi_into_scratch(
        &mut self,
        text: &str,
        base_ra: ResolvedSpanAttrs,
        size_px: f32,
        line_h_px: f32,
        scale: f32,
        text_direction: u8,
        ambient_rtl: bool,
    ) -> bool {
        self.rich_cache.raw_scratch.clear();
        self.rich_cache.logical_clusters_scratch.clear();
        self.rich_cache.para_meta_scratch.clear();

        let mut remaining_os_queries = MAX_OS_QUERIES_PER_PASS;
        let mut any_hit_query_cap = false;
        let mut para_byte_cursor = 0_usize;

        for raw_para in text.split('\n') {
            let para_start = para_byte_cursor;
            let para_clean = raw_para.strip_suffix('\r').unwrap_or(raw_para);
            let para_end = para_start + para_clean.len();
            para_byte_cursor = (para_start + raw_para.len() + 1).min(text.len());

            let base_level = resolve_paragraph_base_level(para_clean, text_direction, ambient_rtl);
            let cluster_start = self.rich_cache.logical_clusters_scratch.len() as u32;
            let mut para_baseline = line_h_px * 0.78;

            if !para_clean.is_empty() {
                analyze_paragraph_bidi(
                    para_clean,
                    base_level,
                    &mut self.rich_cache.bidi_levels_scratch,
                );

                let mut pos = para_start;
                while pos < para_end {
                    let rel = pos - para_start;
                    let run_level = self
                        .rich_cache
                        .bidi_levels_scratch
                        .get(rel)
                        .copied()
                        .unwrap_or(base_level);
                    let (first_ra, _) =
                        find_span_attrs_at(&self.rich_cache.span_iter_scratch, pos, base_ra);
                    let run_key = ShapingKey::from_attrs(first_ra);

                    let mut run_end = pos;
                    while run_end < para_end {
                        let r_rel = run_end - para_start;
                        let lvl = self
                            .rich_cache
                            .bidi_levels_scratch
                            .get(r_rel)
                            .copied()
                            .unwrap_or(base_level);
                        if lvl != run_level {
                            break;
                        }
                        let (cur_ra, span_end) = find_span_attrs_at(
                            &self.rich_cache.span_iter_scratch,
                            run_end,
                            base_ra,
                        );
                        if ShapingKey::from_attrs(cur_ra) != run_key {
                            break;
                        }
                        let limit_end = span_end.min(para_end);
                        let slice_tail = &text[run_end..limit_end];
                        let mut advanced = 0_usize;
                        for (ci, ch) in slice_tail.char_indices() {
                            let c_rel = (run_end + ci) - para_start;
                            let c_lvl = self
                                .rich_cache
                                .bidi_levels_scratch
                                .get(c_rel)
                                .copied()
                                .unwrap_or(base_level);
                            if c_lvl != run_level {
                                break;
                            }
                            advanced = ci + ch.len_utf8();
                        }
                        if advanced == 0 {
                            break;
                        }
                        run_end += advanced;
                    }

                    if run_end <= pos {
                        break;
                    }

                    let (run_baseline, hit_cap) = self.shape_single_bidi_run(
                        text,
                        pos,
                        run_end,
                        run_level,
                        first_ra,
                        base_ra,
                        size_px,
                        line_h_px,
                        scale,
                        &mut remaining_os_queries,
                    );
                    if let Some(bl) = run_baseline {
                        para_baseline = para_baseline.max(bl);
                    }
                    any_hit_query_cap |= hit_cap;
                    pos = run_end;
                }
            }

            let cluster_end = self.rich_cache.logical_clusters_scratch.len() as u32;
            self.rich_cache.para_meta_scratch.push(ParagraphMeta {
                byte_start: para_start as u32,
                cluster_start,
                cluster_end,
                default_baseline: para_baseline,
                para_level: base_level.number(),
            });
        }

        if self.rich_cache.para_meta_scratch.is_empty() {
            let base_level = resolve_paragraph_base_level("", text_direction, ambient_rtl);
            self.rich_cache.para_meta_scratch.push(ParagraphMeta {
                byte_start: 0,
                cluster_start: 0,
                cluster_end: 0,
                default_baseline: line_h_px * 0.78,
                para_level: base_level.number(),
            });
        }

        any_hit_query_cap
    }

    #[allow(clippy::too_many_arguments, clippy::too_many_lines)]
    fn shape_single_bidi_run(
        &mut self,
        full_text: &str,
        run_start: usize,
        run_end: usize,
        run_level: Level,
        shaping_ra: ResolvedSpanAttrs,
        base_ra: ResolvedSpanAttrs,
        base_size_px: f32,
        line_h_px: f32,
        scale: f32,
        remaining_os_queries: &mut usize,
    ) -> (Option<f32>, bool) {
        let run_slice = &full_text[run_start..run_end];
        let is_rtl = run_level.is_rtl();
        let need_frame = is_rtl || !run_slice.is_ascii();

        let (prefix_len, content_end_framed) = if need_frame {
            self.rich_cache.framed_run_scratch.clear();
            self.rich_cache.framed_byte_to_orig_byte.clear();
            let sentinel = if is_rtl { '\u{202E}' } else { '\u{202D}' };
            self.rich_cache.framed_run_scratch.push(sentinel);
            let pfx = sentinel.len_utf8();
            for (rel_b, ch) in run_slice.char_indices() {
                if is_bidi_control_char(ch) {
                    continue;
                }
                let orig_b = (run_start + rel_b) as u32;
                self.rich_cache.framed_run_scratch.push(ch);
                for k in 0..ch.len_utf8() {
                    self.rich_cache
                        .framed_byte_to_orig_byte
                        .push(orig_b + k as u32);
                }
            }
            if self.rich_cache.framed_byte_to_orig_byte.is_empty() {
                return (None, false);
            }
            let content_len = self.rich_cache.framed_byte_to_orig_byte.len();
            self.rich_cache.framed_run_scratch.push('\u{202C}');
            (pfx, pfx + content_len)
        } else {
            (0, run_slice.len())
        };

        let run_metrics = Metrics::new(shaping_ra.font_size_px, line_h_px);
        self.scratch_buffer
            .set_metrics(&mut self.font_system, run_metrics);
        self.scratch_buffer
            .set_wrap(&mut self.font_system, Wrap::None);
        self.scratch_buffer
            .set_size(&mut self.font_system, None, None);

        let attrs_style = {
            let shaped_str = if need_frame {
                self.rich_cache.framed_run_scratch.as_str()
            } else {
                run_slice
            };
            let initial_shaping = if is_rtl {
                Shaping::Advanced
            } else {
                select_shaping(shaped_str)
            };
            let attrs = make_attrs_from_registry(
                self.font_system.db(),
                &self.font_registry,
                shaping_ra.font_family_id,
                shaping_ra.font_weight,
                shaping_ra.italic,
                None,
                0,
            );
            let style = attrs.style;
            self.scratch_buffer
                .set_text(&mut self.font_system, shaped_str, attrs, initial_shaping);
            self.scratch_buffer
                .shape_until_scroll(&mut self.font_system, false);
            (style, initial_shaping)
        };

        let (shaped_style, initial_shaping) = attrs_style;
        let fb = self.resolve_os_fallback_after_rich_shape_budgeted(
            initial_shaping,
            &[shaped_style],
            shaped_style,
            remaining_os_queries,
        );
        if fb.loaded_new_face || fb.needs_advanced_reshape {
            let shaped_str = if need_frame {
                self.rich_cache.framed_run_scratch.as_str()
            } else {
                run_slice
            };
            let attrs = make_attrs_from_registry(
                self.font_system.db(),
                &self.font_registry,
                shaping_ra.font_family_id,
                shaping_ra.font_weight,
                shaping_ra.italic,
                None,
                0,
            );
            self.scratch_buffer.set_text(
                &mut self.font_system,
                shaped_str,
                attrs,
                Shaping::Advanced,
            );
            self.scratch_buffer
                .shape_until_scroll(&mut self.font_system, false);
        }

        let run_raw_start = self.rich_cache.raw_scratch.len();
        let mut run_baseline: Option<f32> = None;

        for layout_run in self.scratch_buffer.layout_runs() {
            let bl = (layout_run.line_y - layout_run.line_top).max(base_size_px * 0.75);
            run_baseline = Some(run_baseline.map_or(bl, |prev| prev.max(bl)));

            for glyph in layout_run.glyphs {
                if glyph.end <= prefix_len || glyph.start >= content_end_framed {
                    continue;
                }
                let (g_start, g_end) = if need_frame {
                    let fs = glyph.start.max(prefix_len) - prefix_len;
                    let fe = glyph.end.min(content_end_framed) - prefix_len;
                    if fs >= fe {
                        continue;
                    }
                    let os = self
                        .rich_cache
                        .framed_byte_to_orig_byte
                        .get(fs)
                        .copied()
                        .unwrap_or(run_start as u32);
                    let oe = self
                        .rich_cache
                        .framed_byte_to_orig_byte
                        .get(fe - 1)
                        .map_or(run_end as u32, |&b| b + 1);
                    (os, oe)
                } else {
                    (
                        (run_start + glyph.start) as u32,
                        (run_start + glyph.end) as u32,
                    )
                };
                if g_end <= g_start {
                    continue;
                }

                let (ra, _) = find_span_attrs_at(
                    &self.rich_cache.span_iter_scratch,
                    g_start as usize,
                    base_ra,
                );
                let slice = full_text
                    .get((g_start as usize)..(g_end as usize))
                    .unwrap_or("");
                let is_ws = {
                    let mut saw_non_ctrl = false;
                    let mut all_ws = true;
                    for ch in slice.chars() {
                        if is_bidi_control_char(ch) {
                            continue;
                        }
                        saw_non_ctrl = true;
                        if !ch.is_whitespace() {
                            all_ws = false;
                            break;
                        }
                    }
                    saw_non_ctrl && all_ws
                };

                let (adv, tnum_shift) = compute_adjusted_glyph_advance(
                    &mut self.font_system,
                    glyph.font_id,
                    glyph.glyph_id,
                    glyph.font_size,
                    glyph.w,
                    ra.font_weight,
                    ra.tabular_nums,
                    slice,
                );

                let mut flags = glyph.cache_key_flags;
                if ra.italic && self.os_fallback.is_native_normal_face(glyph.font_id) {
                    flags |= CacheKeyFlags::FAKE_ITALIC;
                }

                self.rich_cache.raw_scratch.push(UnwrappedGlyph {
                    font_id: glyph.font_id,
                    glyph_id: glyph.glyph_id,
                    font_size_px: glyph.font_size,
                    font_weight: ra.font_weight,
                    flags,
                    x_offset_px: glyph.x_offset.mul_add(glyph.font_size, tnum_shift),
                    y_offset_px: (-glyph.y_offset) * glyph.font_size,
                    advance_px: adv,
                    letter_spacing_px: ra.letter_spacing_px * scale,
                    byte_start: g_start,
                    byte_end: g_end,
                    span_index: ra.span_index,
                    is_whitespace: is_ws,
                    baseline_rel_px: bl,
                    bidi_level: run_level.number(),
                });
            }
        }

        let run_raw_end = self.rich_cache.raw_scratch.len();
        if run_raw_end > run_raw_start {
            build_logical_clusters_for_run(
                &mut self.rich_cache.raw_scratch,
                &mut self.rich_cache.logical_clusters_scratch,
                run_raw_start,
                run_raw_end,
                run_level,
            );
        }

        (run_baseline, fb.hit_query_cap)
    }

    /// Wraps logical clusters, applies soft-wrap space trimming, optional RTL-aware ellipsis,
    /// per-line `UAX #9` L1/L2 reordering, and physical/logical alignment into `RichLayoutCache`.
    #[allow(clippy::too_many_arguments, clippy::too_many_lines)]
    pub(crate) fn wrap_and_reorder_rich_paragraphs(
        &mut self,
        req: ExtTextRequest<'_>,
        size_px: f32,
        line_h_px: f32,
        max_w_px: Option<f32>,
        effective_ellipsis: bool,
        min_content: bool,
        base_family_id: u16,
        base_weight: u16,
        base_italic: bool,
        text_align: u8,
    ) -> BidiLayoutMetrics {
        let mut max_line_w_px = 0.0_f32;
        let mut overflowed_x = false;
        let mut overflowed_left = false;
        let mut overflowed_right = false;
        let wrap_limit_px = if req.no_wrap { None } else { max_w_px };
        let mut y_cursor_px = 0.0_f32;
        let para_count = self.rich_cache.para_meta_scratch.len();

        for p_idx in 0..para_count {
            let meta = self.rich_cache.para_meta_scratch[p_idx];
            let para_is_rtl = (meta.para_level & 1) != 0;
            let seg_start = meta.cluster_start as usize;
            let seg_end = meta.cluster_end as usize;

            if seg_start == seg_end {
                let align_box_w = max_w_px.unwrap_or(0.0);
                let align_x_px = compute_line_align_x(
                    text_align,
                    req.is_text_align_physical,
                    para_is_rtl,
                    align_box_w,
                    0.0,
                );
                self.rich_cache.lines.push(CachedRichLine {
                    align_x_px,
                    line_top_px: y_cursor_px,
                    baseline_y_px: y_cursor_px + meta.default_baseline,
                    line_w_px: 0.0,
                    line_h_px,
                    byte_start: meta.byte_start,
                    byte_end: meta.byte_start,
                    glyph_start: self.rich_cache.glyphs.len() as u32,
                    glyph_len: 0,
                    para_is_rtl,
                });
                y_cursor_px += line_h_px;
                continue;
            }

            let mut idx = seg_start;
            while idx < seg_end {
                let line_g_start = self.rich_cache.glyphs.len() as u32;
                let line_start_c = idx;
                let mut line_end_c = seg_end;

                if min_content {
                    let mut scan = idx;
                    let mut saw_non_ws = false;
                    while scan < seg_end {
                        if self.rich_cache.logical_clusters_scratch[scan].is_whitespace {
                            if saw_non_ws {
                                line_end_c = scan + 1;
                                break;
                            }
                        } else {
                            saw_non_ws = true;
                        }
                        scan += 1;
                    }
                } else if let Some(limit) = wrap_limit_px {
                    let mut cur_x = 0.0_f32;
                    let mut last_ws_break: Option<usize> = None;
                    let mut scan = idx;
                    while scan < seg_end {
                        let c = self.rich_cache.logical_clusters_scratch[scan];
                        let ls = if scan + 1 < seg_end {
                            c.letter_spacing_px
                        } else {
                            0.0
                        };
                        let step = (c.advance_px + ls).max(0.0);
                        if scan > line_start_c
                            && !c.is_whitespace
                            && c.advance_px > 1e-4
                            && cur_x + c.advance_px > limit + 0.01
                        {
                            line_end_c = last_ws_break.unwrap_or(scan);
                            break;
                        }
                        cur_x += step;
                        if c.is_whitespace {
                            last_ws_break = Some(scan + 1);
                        }
                        scan += 1;
                    }
                }

                // Compute contiguous byte range for this line before trimming visual trailing soft-wrap space.
                let mut byte_min =
                    self.rich_cache.logical_clusters_scratch[line_start_c].byte_start;
                let mut byte_max = byte_min;
                for c_i in line_start_c..line_end_c {
                    let c = self.rich_cache.logical_clusters_scratch[c_i];
                    byte_min = byte_min.min(c.byte_start);
                    byte_max = byte_max.max(c.byte_end);
                }

                let mut emit_end = line_end_c;
                // Trim trailing whitespace on min_content or soft-wrapped lines so RTL lines align
                // flush without a ~5 px visual indent from the break space.
                let is_soft_wrap = wrap_limit_px.is_some() && line_end_c < seg_end;
                if min_content || is_soft_wrap {
                    while emit_end > line_start_c
                        && self.rich_cache.logical_clusters_scratch[emit_end - 1].is_whitespace
                    {
                        emit_end -= 1;
                    }
                }

                let mut ellipsis_cluster_idx: Option<usize> = None;
                let mut ellipsis_truncated = false;
                if req.no_wrap && effective_ellipsis {
                    if let Some(limit) = max_w_px {
                        let full_w = measure_cluster_slice_width(
                            &self.rich_cache.logical_clusters_scratch[line_start_c..line_end_c],
                        );
                        if full_w > limit + 0.01 {
                            overflowed_x = true;
                            ellipsis_truncated = true;
                            let ell_info = self.lookup_ellipsis_glyph(
                                base_family_id,
                                base_weight,
                                base_italic,
                                size_px,
                            );
                            let ell_w = ell_info
                                .map_or(size_px * 0.85, |(_, _, adv)| adv)
                                .min(limit);
                            let keep_limit = (limit - ell_w).max(0.0);
                            let mut acc = 0.0_f32;
                            emit_end = line_start_c;
                            while emit_end < line_end_c {
                                let c = self.rich_cache.logical_clusters_scratch[emit_end];
                                if acc + c.advance_px > keep_limit && emit_end > line_start_c {
                                    break;
                                }
                                acc += (c.advance_px + c.letter_spacing_px).max(0.0);
                                emit_end += 1;
                            }
                            if let Some((ell_font, ell_gid, ell_adv)) = ell_info {
                                let ell_byte = if emit_end > line_start_c {
                                    self.rich_cache.logical_clusters_scratch[emit_end - 1].byte_end
                                } else {
                                    byte_min
                                };
                                let raw_idx = self.rich_cache.raw_scratch.len() as u32;
                                self.rich_cache.raw_scratch.push(UnwrappedGlyph {
                                    font_id: ell_font,
                                    glyph_id: ell_gid,
                                    font_size_px: size_px,
                                    font_weight: base_weight,
                                    flags: CacheKeyFlags::empty(),
                                    x_offset_px: 0.0,
                                    y_offset_px: 0.0,
                                    advance_px: ell_adv,
                                    letter_spacing_px: 0.0,
                                    byte_start: ell_byte,
                                    byte_end: ell_byte,
                                    span_index: u32::MAX,
                                    is_whitespace: false,
                                    baseline_rel_px: meta.default_baseline,
                                    bidi_level: meta.para_level,
                                });
                                let c_idx = self.rich_cache.logical_clusters_scratch.len();
                                self.rich_cache
                                    .logical_clusters_scratch
                                    .push(LogicalCluster {
                                        glyph_start: raw_idx,
                                        glyph_len: 1,
                                        byte_start: ell_byte,
                                        byte_end: ell_byte,
                                        advance_px: ell_adv,
                                        letter_spacing_px: 0.0,
                                        bidi_level: meta.para_level,
                                        is_whitespace: false,
                                        is_ellipsis: true,
                                    });
                                ellipsis_cluster_idx = Some(c_idx);
                            }
                        }
                    }
                }

                // Populate visual order and apply UAX #9 L1 + L2 per visual line.
                self.rich_cache.visual_order_scratch.clear();
                self.rich_cache.line_l2_levels_scratch.clear();
                for c_i in line_start_c..emit_end {
                    self.rich_cache.visual_order_scratch.push(c_i);
                    self.rich_cache
                        .line_l2_levels_scratch
                        .push(self.rich_cache.logical_clusters_scratch[c_i].bidi_level);
                }
                if let Some(ec_idx) = ellipsis_cluster_idx {
                    self.rich_cache.visual_order_scratch.push(ec_idx);
                    self.rich_cache.line_l2_levels_scratch.push(meta.para_level);
                }

                apply_l1_l2_reorder(
                    &mut self.rich_cache.visual_order_scratch,
                    &mut self.rich_cache.line_l2_levels_scratch,
                    &self.rich_cache.logical_clusters_scratch,
                    meta.para_level,
                );

                let mut x_pen = 0.0_f32;
                let mut baseline_rel = meta.default_baseline;
                let mut max_line_font_size = size_px;
                let vis_len = self.rich_cache.visual_order_scratch.len();

                for v_pos in 0..vis_len {
                    let c_idx = self.rich_cache.visual_order_scratch[v_pos];
                    let c = self.rich_cache.logical_clusters_scratch[c_idx];
                    let is_last_cluster = v_pos + 1 == vis_len;
                    let g_s = c.glyph_start as usize;
                    let g_e = g_s + c.glyph_len as usize;
                    // Apply cluster letter_spacing to the last advancing glyph in this cluster
                    // (or the final glyph if none advance), never on the last cluster of the line.
                    let ls_target_idx = if is_last_cluster || c.letter_spacing_px == 0.0 {
                        None
                    } else {
                        (g_s..g_e)
                            .rev()
                            .find(|&gi| self.rich_cache.raw_scratch[gi].advance_px > 1e-4)
                            .or_else(|| g_e.checked_sub(1))
                    };

                    for g_i in g_s..g_e {
                        let g = self.rich_cache.raw_scratch[g_i];
                        baseline_rel = baseline_rel.max(g.baseline_rel_px);
                        max_line_font_size = max_line_font_size.max(g.font_size_px);
                        let apply_ls = if ls_target_idx == Some(g_i) {
                            c.letter_spacing_px
                        } else {
                            0.0
                        };
                        let step = (g.advance_px + apply_ls).max(0.0);
                        self.rich_cache.glyphs.push(CachedRichGlyph {
                            font_id: g.font_id,
                            glyph_id: g.glyph_id,
                            font_size_px: g.font_size_px,
                            font_weight: g.font_weight,
                            flags: g.flags,
                            x_px: x_pen + g.x_offset_px,
                            pen_x_px: x_pen,
                            y_px: g.y_offset_px,
                            w_px: step,
                            byte_start: g.byte_start,
                            byte_end: g.byte_end,
                            span_index: g.span_index,
                            bidi_level: g.bidi_level,
                        });
                        x_pen += step;
                    }
                }

                if ellipsis_truncated && emit_end > line_start_c {
                    byte_max = self.rich_cache.logical_clusters_scratch[emit_end - 1].byte_end;
                }

                max_line_w_px = max_line_w_px.max(x_pen);
                let align_box_w = max_w_px.unwrap_or(x_pen);
                let align_x_px = compute_line_align_x(
                    text_align,
                    req.is_text_align_physical,
                    para_is_rtl,
                    align_box_w,
                    x_pen,
                );
                if let Some(limit) = max_w_px {
                    if align_x_px < -0.5 {
                        overflowed_left = true;
                        overflowed_x = true;
                    }
                    if align_x_px + x_pen > limit + 0.5 {
                        overflowed_right = true;
                        overflowed_x = true;
                    }
                }

                let eff_line_h = line_h_px.max((max_line_font_size * 1.35).ceil());
                let eff_baseline_rel = baseline_rel.max(max_line_font_size * 0.80);
                let line_top = y_cursor_px;
                let line_g_len = (self.rich_cache.glyphs.len() as u32) - line_g_start;
                self.rich_cache.lines.push(CachedRichLine {
                    align_x_px,
                    line_top_px: line_top,
                    baseline_y_px: line_top + eff_baseline_rel,
                    line_w_px: x_pen,
                    line_h_px: eff_line_h,
                    byte_start: byte_min,
                    byte_end: byte_max,
                    glyph_start: line_g_start,
                    glyph_len: line_g_len,
                    para_is_rtl,
                });
                y_cursor_px += eff_line_h;

                idx = line_end_c;
            }
        }

        BidiLayoutMetrics {
            max_line_w_px,
            total_h_px: y_cursor_px.max(line_h_px),
            overflowed_x,
            overflowed_left,
            overflowed_right,
        }
    }
}
