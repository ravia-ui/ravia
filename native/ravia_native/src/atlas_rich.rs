//! Bounded-cache pre-wrap extended & `<RichText>` layout engine (`swash` variable-`wght` advances,
//! pre-wrap `letter_spacing` & `tnum`, `TextAlign`, `os_text_scale`/`IgnoreTextScale`, spans).

use cosmic_text::{
    fontdb, Attrs, CacheKeyFlags, Family, FontSystem, Metrics, Shaping, Stretch,
    Style as FontStyle, Weight, Wrap,
};
use swash::NormalizedCoord;

use crate::abi_m5a::{
    NodeExt, RichTextSpan, FONT_FAMILY_FORCE_SYSTEM, NODE_EXT_LAYOUT_FLAGS_MASK,
    RICH_SPAN_LAYOUT_FLAGS_MASK, TEXT_ALIGN_CENTER, TEXT_ALIGN_END, TEXT_OVERFLOW_ELLIPSIS,
};
use crate::atlas::{fnv1a_64, select_shaping, GlyphAtlas};
use crate::atlas_color::text_has_potential_emoji;
use crate::atlas_fonts::{
    CachedRichEntry, CachedRichGlyph, CachedRichLine, ResolvedSpanAttrs, RichLayoutCacheKey,
    UnwrappedGlyph,
};
pub use crate::atlas_fonts::{
    DecorationQuad, ExtTextHitResult, ExtTextPaintOutcome, ExtTextRequest, FontFamilyRegistry,
    PositionedGlyphExt, RichLayoutCache,
};

const MAX_RICH_CACHE_ENTRIES: usize = 256;
const MAX_RICH_CACHE_GLYPHS: usize = 32_768;
const MAX_RICH_CACHE_LINES: usize = 4_096;
const MAX_RICH_CACHE_TEXT_BYTES: usize = 65_536;
const MAX_VARIATION_AXES: usize = 16;

impl GlyphAtlas {
    /// Returns `true` if the request uses any `M5a.1` extended feature (custom font, italic,
    /// letter spacing, `tnum`, alignment, fade/decoration, `os_text_scale != 1`, or `<RichText>` spans).
    #[must_use]
    pub fn needs_ext_pipeline(
        ext: Option<&NodeExt>,
        spans: &[RichTextSpan],
        os_text_scale: f32,
        font_weight: u16,
    ) -> bool {
        if !spans.is_empty()
            || (os_text_scale - 1.0).abs() > 1e-4
            || (font_weight > 0 && font_weight != 400)
        {
            return true;
        }
        ext.is_some_and(|e| {
            e.font_family_id != 0
                || e.flags != 0
                || (e.letter_spacing_px.is_finite() && e.letter_spacing_px != 0.0)
        })
    }

    /// Lazily loads the OS color-emoji font on the first string containing a tight emoji codepoint.
    pub fn ensure_emoji_font_loaded_if_needed(&mut self, text: &str) {
        if !self.emoji_font_attempted && text_has_potential_emoji(text) {
            self.emoji_font_attempted = true;
            if let Some(loaded) =
                crate::system_fonts::load_system_emoji_font(self.font_system.db_mut())
            {
                self.os_fallback.register_preloaded_emoji(loaded);
                self.invalidate_shaping_caches();
            }
        }
    }

    /// Measures logical `(width, height)` for extended `<Text>` or `<RichText>` with `0` steady-state
    /// Rust heap allocations on cache hits.
    pub fn measure_text_ext(&mut self, text: &str, req: ExtTextRequest<'_>) -> (f32, f32) {
        self.measure_text_ext_inner(text, req, false)
    }

    /// Measures CSS `min-content` logical `(width, height)` for extended `<Text>` or `<RichText>`
    /// by wrapping strictly at word boundaries (longest unbreakable word width).
    pub(crate) fn measure_text_ext_min_content(
        &mut self,
        text: &str,
        req: ExtTextRequest<'_>,
    ) -> (f32, f32) {
        self.measure_text_ext_inner(text, req, true)
    }

    fn measure_text_ext_inner(
        &mut self,
        text: &str,
        req: ExtTextRequest<'_>,
        min_content: bool,
    ) -> (f32, f32) {
        let scale = if req.dpi_scale.is_finite() && req.dpi_scale > 0.0 {
            req.dpi_scale
        } else {
            1.0
        };
        let (_, eff_line_h_logical) = resolve_effective_metrics(req);
        if text.is_empty() {
            return (0.0, eff_line_h_logical);
        }
        self.ensure_emoji_font_loaded_if_needed(text);
        let entry = self.get_or_build_rich_layout_inner(text, req, min_content);
        (
            (entry.measured_w_px / scale).ceil(),
            (entry.measured_h_px / scale).ceil().max(eff_line_h_logical),
        )
    }

    pub(crate) fn get_or_build_rich_layout(
        &mut self,
        text: &str,
        req: ExtTextRequest<'_>,
    ) -> CachedRichEntry {
        self.get_or_build_rich_layout_inner(text, req, false)
    }

    fn get_or_build_rich_layout_inner(
        &mut self,
        text: &str,
        req: ExtTextRequest<'_>,
        min_content: bool,
    ) -> CachedRichEntry {
        let scale = if req.dpi_scale.is_finite() && req.dpi_scale > 0.0 {
            req.dpi_scale
        } else {
            1.0
        };
        let (eff_size_logical, eff_line_h_logical) = resolve_effective_metrics(req);
        let size_px = (eff_size_logical * scale).clamp(6.0, 512.0);
        let line_h_px = (eff_line_h_logical * scale).clamp(1.0, 2048.0);
        let effective_min_content = min_content && !req.no_wrap;
        let max_w_px = if effective_min_content {
            None
        } else {
            req.max_width_logical
                .filter(|w| w.is_finite() && *w > 0.0)
                .map(|w| w * scale)
        };
        let ext_flags = req.ext.map_or(0, |e| e.flags & NODE_EXT_LAYOUT_FLAGS_MASK);
        let ext_family_id = req.ext.map_or(0, |e| e.font_family_id);
        let ext_letter_spacing = req.ext.map_or(0.0, |e| e.safe_letter_spacing());
        let effective_ellipsis = req.ellipsis
            || req
                .ext
                .is_some_and(|e| e.text_overflow() == TEXT_OVERFLOW_ELLIPSIS);

        let cache_key = RichLayoutCacheKey {
            text_hash: fnv1a_64(text.as_bytes()),
            spans_hash: hash_rich_spans_layout(req.spans),
            text_len: text.len() as u32,
            span_count: req.spans.len() as u32,
            font_epoch: self.combined_font_epoch(),
            font_size_px_bits: size_px.to_bits(),
            line_height_px_bits: line_h_px.to_bits(),
            max_w_px_bits: max_w_px.map(f32::to_bits),
            font_weight: req.font_weight.clamp(100, 900),
            font_family_id: ext_family_id,
            ext_layout_flags: ext_flags,
            letter_spacing_px_bits: ext_letter_spacing.to_bits(),
            no_wrap: req.no_wrap,
            ellipsis: effective_ellipsis,
            min_content: effective_min_content,
            dpi_scale_bits: scale.to_bits(),
            os_text_scale_bits: req.os_text_scale.to_bits(),
        };

        if let Some(cached) = self.rich_cache.entries.get(&cache_key).copied() {
            let s = cached.text_start as usize;
            let e = s + cached.text_len as usize;
            if self.rich_cache.text_arena.get(s..e) == Some(text) {
                return cached;
            }
        }

        self.build_and_cache_rich_layout(
            cache_key,
            text,
            req,
            size_px,
            line_h_px,
            max_w_px,
            effective_ellipsis,
            effective_min_content,
            scale,
        )
    }

    #[allow(clippy::too_many_arguments, clippy::too_many_lines)]
    fn build_and_cache_rich_layout(
        &mut self,
        mut cache_key: RichLayoutCacheKey,
        text: &str,
        req: ExtTextRequest<'_>,
        size_px: f32,
        line_h_px: f32,
        max_w_px: Option<f32>,
        effective_ellipsis: bool,
        min_content: bool,
        scale: f32,
    ) -> CachedRichEntry {
        if self.rich_cache.entries.len() >= MAX_RICH_CACHE_ENTRIES
            || self.rich_cache.glyphs.len() >= MAX_RICH_CACHE_GLYPHS / 2
            || self.rich_cache.lines.len() >= MAX_RICH_CACHE_LINES / 2
            || self.rich_cache.text_arena.len() + text.len() > MAX_RICH_CACHE_TEXT_BYTES
        {
            self.rich_cache.clear();
        }

        let base_weight = req.font_weight.clamp(100, 900);
        let base_family_id = req.ext.map_or(0, |e| e.font_family_id);
        let base_italic = req.ext.is_some_and(|e| e.is_italic());
        let base_tnum = req.ext.is_some_and(|e| e.is_tabular_nums());
        let base_letter_spacing = req.ext.map_or(0.0, |e| e.safe_letter_spacing());
        let ignore_scale = req.ext.is_some_and(|e| e.ignore_text_scale());
        let os_scale = if ignore_scale { 1.0 } else { req.os_text_scale };
        let text_align = req.ext.map_or(0, |e| e.text_align());

        let base_ra = ResolvedSpanAttrs {
            span_index: u32::MAX,
            font_size_px: size_px,
            font_weight: base_weight,
            font_family_id: base_family_id,
            letter_spacing_px: base_letter_spacing,
            italic: base_italic,
            tabular_nums: base_tnum,
        };

        self.rich_cache.span_iter_scratch.clear();
        if req.spans.is_empty() {
            self.rich_cache
                .span_iter_scratch
                .push((0, text.len(), base_ra));
        } else {
            let mut cursor = 0_usize;
            for (s_idx, span) in req.spans.iter().enumerate() {
                let s = (span.byte_start as usize).max(cursor).min(text.len());
                let e = s.saturating_add(span.byte_length as usize).min(text.len());
                if s > cursor {
                    self.rich_cache.span_iter_scratch.push((cursor, s, base_ra));
                }
                if e > s {
                    let span_size_px = if span.font_size.is_finite() && span.font_size > 0.0 {
                        (span.font_size.clamp(6.0, 256.0) * os_scale * scale).clamp(6.0, 512.0)
                    } else {
                        size_px
                    };
                    let span_weight = if span.font_weight > 0 {
                        span.font_weight.clamp(100, 900)
                    } else {
                        base_weight
                    };
                    let span_family = if span.font_family_id == FONT_FAMILY_FORCE_SYSTEM {
                        0
                    } else if span.font_family_id != 0 {
                        span.font_family_id
                    } else {
                        base_family_id
                    };
                    let span_ls = if span.letter_spacing_px.is_finite() {
                        span.letter_spacing_px.clamp(-64.0, 256.0)
                    } else {
                        base_letter_spacing
                    };
                    self.rich_cache.span_iter_scratch.push((
                        s,
                        e,
                        ResolvedSpanAttrs {
                            span_index: s_idx as u32,
                            font_size_px: span_size_px,
                            font_weight: span_weight,
                            font_family_id: span_family,
                            letter_spacing_px: span_ls,
                            italic: span.resolve_italic(base_italic),
                            tabular_nums: span.resolve_tabular_nums(base_tnum),
                        },
                    ));
                    cursor = cursor.max(e);
                }
            }
            if cursor < text.len() {
                self.rich_cache
                    .span_iter_scratch
                    .push((cursor, text.len(), base_ra));
            }
        }

        let metrics = Metrics::new(size_px, line_h_px);
        self.scratch_buffer
            .set_metrics(&mut self.font_system, metrics);
        self.scratch_buffer
            .set_wrap(&mut self.font_system, Wrap::None);
        self.scratch_buffer
            .set_size(&mut self.font_system, None, None);

        let initial_shaping = select_shaping(text);
        let default_shaped_style = self.shape_rich_scratch_buffer(
            text,
            req.spans.is_empty(),
            base_family_id,
            base_weight,
            base_italic,
            size_px,
            line_h_px,
            initial_shaping,
            true,
        );
        let span_styles = std::mem::take(&mut self.rich_cache.span_styles_scratch);
        let fb = self.resolve_os_fallback_after_rich_shape(
            initial_shaping,
            &span_styles,
            default_shaped_style,
        );
        self.rich_cache.span_styles_scratch = span_styles;
        if fb.loaded_new_face || fb.needs_advanced_reshape {
            let _ = self.shape_rich_scratch_buffer(
                text,
                req.spans.is_empty(),
                base_family_id,
                base_weight,
                base_italic,
                size_px,
                line_h_px,
                Shaping::Advanced,
                false,
            );
            cache_key.font_epoch = self.combined_font_epoch();
        }

        self.rich_cache.raw_scratch.clear();
        let mut hard_line_count = 0_u32;
        let mut line_byte_bases: Vec<(u32, f32)> = Vec::new();
        {
            let mut cursor_byte = 0_usize;
            for line_text in text.split('\n') {
                line_byte_bases.push((cursor_byte as u32, line_h_px * 0.78));
                cursor_byte = (cursor_byte + line_text.len() + 1).min(text.len());
            }
            if line_byte_bases.is_empty() {
                line_byte_bases.push((0, line_h_px * 0.78));
            }
        }

        for run in self.scratch_buffer.layout_runs() {
            let line_i = run.line_i;
            hard_line_count = hard_line_count.max((line_i as u32) + 1);
            let line_base_byte = line_byte_bases.get(line_i).map_or(0, |&(b, _)| b);
            let baseline_rel = (run.line_y - run.line_top).max(size_px * 0.75);
            if let Some(entry_base) = line_byte_bases.get_mut(line_i) {
                entry_base.1 = baseline_rel;
            }
            for glyph in run.glyphs {
                let ra = self
                    .rich_cache
                    .span_iter_scratch
                    .get(glyph.metadata)
                    .map_or(base_ra, |&(_, _, a)| a);
                let g_start = line_base_byte.saturating_add(glyph.start as u32);
                let g_end = line_base_byte.saturating_add(glyph.end as u32);
                let slice = text.get((g_start as usize)..(g_end as usize)).unwrap_or("");
                let is_ws = !slice.is_empty() && slice.chars().all(char::is_whitespace);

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
                    hard_line_idx: line_i as u32,
                    baseline_rel_px: baseline_rel,
                });
            }
        }
        hard_line_count = hard_line_count.max(line_byte_bases.len() as u32);

        let line_arena_start = self.rich_cache.lines.len() as u32;
        let mut max_line_w_px = 0.0_f32;
        let mut overflowed_x = false;
        let wrap_limit_px = if req.no_wrap { None } else { max_w_px };

        let mut raw_cursor = 0_usize;
        let total_raw = self.rich_cache.raw_scratch.len();
        let mut y_cursor_px = 0.0_f32;

        for hard_i in 0..hard_line_count {
            let seg_start = raw_cursor;
            while raw_cursor < total_raw
                && self.rich_cache.raw_scratch[raw_cursor].hard_line_idx == hard_i
            {
                raw_cursor += 1;
            }
            let seg_end = raw_cursor;
            let (hard_byte_start, default_baseline) = line_byte_bases
                .get(hard_i as usize)
                .copied()
                .unwrap_or((0, line_h_px * 0.78));

            if seg_start == seg_end {
                self.rich_cache.lines.push(CachedRichLine {
                    align_x_px: 0.0,
                    line_top_px: y_cursor_px,
                    baseline_y_px: y_cursor_px + default_baseline,
                    line_w_px: 0.0,
                    line_h_px,
                    byte_start: hard_byte_start,
                    byte_end: hard_byte_start,
                    glyph_start: self.rich_cache.glyphs.len() as u32,
                    glyph_len: 0,
                });
                y_cursor_px += line_h_px;
                continue;
            }

            let mut idx = seg_start;
            while idx < seg_end {
                let line_g_start = self.rich_cache.glyphs.len() as u32;
                let mut cur_x = 0.0_f32;
                let mut last_ws_break: Option<usize> = None;
                let line_start_raw = idx;
                let mut line_end_raw = seg_end;

                if min_content {
                    let mut scan = idx;
                    let mut saw_non_ws = false;
                    while scan < seg_end {
                        if self.rich_cache.raw_scratch[scan].is_whitespace {
                            if saw_non_ws {
                                line_end_raw = scan + 1;
                                break;
                            }
                        } else {
                            saw_non_ws = true;
                        }
                        scan += 1;
                    }
                } else if let Some(limit) = wrap_limit_px {
                    let mut scan = idx;
                    while scan < seg_end {
                        let g = self.rich_cache.raw_scratch[scan];
                        let ls = if scan + 1 < seg_end {
                            g.letter_spacing_px
                        } else {
                            0.0
                        };
                        let step = (g.advance_px + ls).max(0.0);
                        if scan > line_start_raw && cur_x + g.advance_px > limit + 0.01 {
                            line_end_raw = last_ws_break.unwrap_or(scan);
                            break;
                        }
                        cur_x += step;
                        if g.is_whitespace {
                            last_ws_break = Some(scan + 1);
                        }
                        scan += 1;
                    }
                }

                let mut emit_end = line_end_raw;
                if min_content {
                    while emit_end > line_start_raw
                        && self.rich_cache.raw_scratch[emit_end - 1].is_whitespace
                    {
                        emit_end -= 1;
                    }
                }
                if req.no_wrap && effective_ellipsis {
                    if let Some(limit) = max_w_px {
                        let full_w = measure_raw_slice_width(
                            &self.rich_cache.raw_scratch[line_start_raw..line_end_raw],
                        );
                        if full_w > limit + 0.01 {
                            overflowed_x = true;
                            let ell_w = (size_px * 0.85).min(limit);
                            let keep_limit = (limit - ell_w).max(0.0);
                            let mut acc = 0.0_f32;
                            emit_end = line_start_raw;
                            while emit_end < line_end_raw {
                                let g = self.rich_cache.raw_scratch[emit_end];
                                if acc + g.advance_px > keep_limit && emit_end > line_start_raw {
                                    break;
                                }
                                acc += (g.advance_px + g.letter_spacing_px).max(0.0);
                                emit_end += 1;
                            }
                        }
                    }
                }

                let mut x_pen = 0.0_f32;
                let mut byte_min = self.rich_cache.raw_scratch[line_start_raw].byte_start;
                let mut byte_max = byte_min;
                let mut baseline_rel = default_baseline;
                let mut max_line_font_size = size_px;

                for r_i in line_start_raw..emit_end {
                    let g = self.rich_cache.raw_scratch[r_i];
                    baseline_rel = baseline_rel.max(g.baseline_rel_px);
                    max_line_font_size = max_line_font_size.max(g.font_size_px);
                    let apply_ls = if r_i + 1 < emit_end {
                        g.letter_spacing_px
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
                        y_px: g.y_offset_px,
                        w_px: step,
                        byte_start: g.byte_start,
                        byte_end: g.byte_end,
                        span_index: g.span_index,
                    });
                    x_pen += step;
                    byte_min = byte_min.min(g.byte_start);
                    byte_max = byte_max.max(g.byte_end);
                }

                if req.no_wrap && effective_ellipsis && emit_end < line_end_raw {
                    if let Some((ell_font, ell_gid, ell_adv)) = self.lookup_ellipsis_glyph(
                        base_family_id,
                        base_weight,
                        base_italic,
                        size_px,
                    ) {
                        self.rich_cache.glyphs.push(CachedRichGlyph {
                            font_id: ell_font,
                            glyph_id: ell_gid,
                            font_size_px: size_px,
                            font_weight: base_weight,
                            flags: CacheKeyFlags::empty(),
                            x_px: x_pen,
                            y_px: 0.0,
                            w_px: ell_adv,
                            byte_start: byte_max,
                            byte_end: byte_max,
                            span_index: u32::MAX,
                        });
                        x_pen += ell_adv;
                    }
                }

                if let Some(limit) = max_w_px {
                    if x_pen > limit + 0.5 {
                        overflowed_x = true;
                    }
                }
                max_line_w_px = max_line_w_px.max(x_pen);

                let align_box_w = max_w_px.unwrap_or(x_pen);
                let align_x_px = match text_align {
                    TEXT_ALIGN_CENTER => ((align_box_w - x_pen) * 0.5).max(0.0),
                    TEXT_ALIGN_END => (align_box_w - x_pen).max(0.0),
                    _ => 0.0,
                };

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
                });
                y_cursor_px += eff_line_h;

                idx = line_end_raw;
                if wrap_limit_px.is_some() && idx < seg_end {
                    while idx < seg_end && self.rich_cache.raw_scratch[idx].is_whitespace {
                        idx += 1;
                    }
                }
            }
        }

        let measured_h_px = y_cursor_px.max(line_h_px);
        let text_start = self.rich_cache.text_arena.len() as u32;
        if text.len() <= MAX_RICH_CACHE_TEXT_BYTES {
            self.rich_cache.text_arena.push_str(text);
        }

        let entry = CachedRichEntry {
            text_start,
            text_len: text.len() as u32,
            line_start: line_arena_start,
            line_len: (self.rich_cache.lines.len() as u32) - line_arena_start,
            measured_w_px: max_line_w_px,
            measured_h_px,
            overflowed_x,
        };
        if !fb.hit_query_cap && text.len() <= MAX_RICH_CACHE_TEXT_BYTES {
            self.rich_cache.entries.insert(cache_key, entry);
        }
        entry
    }

    #[allow(clippy::too_many_arguments)]
    fn shape_rich_scratch_buffer(
        &mut self,
        text: &str,
        no_spans: bool,
        base_family_id: u16,
        base_weight: u16,
        base_italic: bool,
        size_px: f32,
        line_h_px: f32,
        shaping: Shaping,
        record_styles: bool,
    ) -> FontStyle {
        let default_attrs = make_attrs_from_registry(
            self.font_system.db(),
            &self.font_registry,
            base_family_id,
            base_weight,
            base_italic,
            None,
            0,
        );
        let default_style = default_attrs.style;
        if record_styles {
            self.rich_cache.span_styles_scratch.clear();
        }
        if self.rich_cache.span_iter_scratch.len() == 1 && no_spans {
            if record_styles {
                self.rich_cache.span_styles_scratch.push(default_style);
            }
            self.scratch_buffer
                .set_text(&mut self.font_system, text, default_attrs, shaping);
        } else {
            let mut rich_runs: Vec<(&str, Attrs<'_>)> =
                Vec::with_capacity(self.rich_cache.span_iter_scratch.len());
            for (idx, &(s, e, ra)) in self.rich_cache.span_iter_scratch.iter().enumerate() {
                if let Some(slice) = text.get(s..e) {
                    let custom_metrics = if (ra.font_size_px - size_px).abs() > 0.01 {
                        Some(Metrics::new(ra.font_size_px, line_h_px))
                    } else {
                        None
                    };
                    let attrs = make_attrs_from_registry(
                        self.font_system.db(),
                        &self.font_registry,
                        ra.font_family_id,
                        ra.font_weight,
                        ra.italic,
                        custom_metrics,
                        idx,
                    );
                    if record_styles {
                        self.rich_cache.span_styles_scratch.push(attrs.style);
                    }
                    rich_runs.push((slice, attrs));
                } else if record_styles {
                    self.rich_cache.span_styles_scratch.push(default_style);
                }
            }
            self.scratch_buffer.set_rich_text(
                &mut self.font_system,
                rich_runs,
                default_attrs,
                shaping,
                None,
            );
        }
        self.scratch_buffer
            .shape_until_scroll(&mut self.font_system, false);
        default_style
    }

    fn lookup_ellipsis_glyph(
        &mut self,
        family_id: u16,
        weight: u16,
        italic: bool,
        size_px: f32,
    ) -> Option<(fontdb::ID, u16, f32)> {
        let attrs = make_attrs_from_registry(
            self.font_system.db(),
            &self.font_registry,
            family_id,
            weight,
            italic,
            None,
            0,
        );
        self.scratch_buffer
            .set_metrics(&mut self.font_system, Metrics::new(size_px, size_px * 1.35));
        self.scratch_buffer
            .set_wrap(&mut self.font_system, Wrap::None);
        self.scratch_buffer
            .set_size(&mut self.font_system, None, None);
        self.scratch_buffer.set_text(
            &mut self.font_system,
            "…",
            attrs,
            cosmic_text::Shaping::Advanced,
        );
        self.scratch_buffer
            .shape_until_scroll(&mut self.font_system, false);
        for run in self.scratch_buffer.layout_runs() {
            if let Some(g) = run.glyphs.first() {
                return Some((g.font_id, g.glyph_id, g.w.max(size_px * 0.5)));
            }
        }
        None
    }
}

#[allow(clippy::too_many_arguments)]
fn compute_adjusted_glyph_advance(
    font_system: &mut FontSystem,
    font_id: fontdb::ID,
    glyph_id: u16,
    font_size_px: f32,
    shaped_w_px: f32,
    font_weight: u16,
    tabular_nums: bool,
    cluster_str: &str,
) -> (f32, f32) {
    let Some(font) = font_system.get_font(font_id) else {
        return (shaped_w_px, 0.0);
    };
    let swash_font = font.as_swash();

    let mut coords = [NormalizedCoord::default(); MAX_VARIATION_AXES];
    let mut coord_len = 0_usize;
    let mut has_wght = false;
    for axis in swash_font.variations() {
        if coord_len >= MAX_VARIATION_AXES {
            break;
        }
        let val = if axis.tag() == swash::tag_from_bytes(b"wght") {
            has_wght = true;
            f32::from(font_weight)
        } else {
            axis.default_value()
        };
        coords[coord_len] = axis.normalize(val);
        coord_len += 1;
    }
    let active_coords = if has_wght { &coords[..coord_len] } else { &[] };
    let metrics = swash_font.glyph_metrics(active_coords).scale(font_size_px);

    let natural_adv = if has_wght {
        let var_adv = metrics.advance_width(glyph_id);
        if var_adv.is_finite() && var_adv > 0.0 {
            var_adv
        } else {
            shaped_w_px
        }
    } else {
        shaped_w_px
    };

    if tabular_nums && cluster_str.len() == 1 && cluster_str.as_bytes()[0].is_ascii_digit() {
        let charmap = swash_font.charmap();
        let mut max_digit_adv = natural_adv;
        for digit in b'0'..=b'9' {
            let d_gid = charmap.map(char::from(digit));
            if d_gid != 0 {
                let a = metrics.advance_width(d_gid);
                if a.is_finite() {
                    max_digit_adv = max_digit_adv.max(a);
                }
            }
        }
        let shift = ((max_digit_adv - natural_adv) * 0.5).max(0.0);
        return (max_digit_adv, shift);
    }

    (natural_adv, 0.0)
}

pub(crate) fn resolve_sans_weight_for(
    db: &fontdb::Database,
    style: FontStyle,
    requested_weight: u16,
) -> Option<Weight> {
    let target_name = db.family_name(&Family::SansSerif);
    let mut best: Option<(Weight, (u16, u8))> = None;
    for face in db.faces() {
        if face.style != style || face.stretch != Stretch::Normal {
            continue;
        }
        if !face.families.iter().any(|(fam, _)| fam == target_name) {
            continue;
        }
        let diff = face.weight.0.abs_diff(requested_weight);
        let tie = u8::from(
            !((requested_weight >= 500 && face.weight.0 >= requested_weight)
                || (requested_weight < 500 && face.weight.0 <= requested_weight)),
        );
        let score = (diff, tie);
        if best.is_none_or(|(_, best_score)| score < best_score) {
            best = Some((face.weight, score));
        }
    }
    best.map(|(w, _)| w)
}

fn make_attrs_from_registry<'a>(
    db: &fontdb::Database,
    registry: &'a FontFamilyRegistry,
    family_id: u16,
    weight: u16,
    italic: bool,
    custom_metrics: Option<Metrics>,
    metadata: usize,
) -> Attrs<'a> {
    let requested_weight = weight.clamp(100, 900);
    let desired_style = if italic {
        FontStyle::Italic
    } else {
        FontStyle::Normal
    };

    // Match the closest registered face's exact `(family_name, style, weight, stretch)` so
    // `cosmic-text` selects custom variable fonts (whose `OS/2` weight is typically 400) instead
    // of abandoning them for system sans bold/semibold faces. `ResolvedSpanAttrs.font_weight`
    // retains `requested_weight` for `swash` `wght` variation and `faux_bold`.
    let (family, style, matched_weight, matched_stretch) =
        if let Some((fam_name, face_style, face_weight, face_stretch)) =
            registry.resolve_best_face(family_id, desired_style, requested_weight)
        {
            (
                Family::Name(fam_name),
                face_style,
                face_weight,
                face_stretch,
            )
        } else if let Some(sans_w) = resolve_sans_weight_for(db, desired_style, requested_weight) {
            (Family::SansSerif, desired_style, sans_w, Stretch::Normal)
        } else if desired_style == FontStyle::Italic {
            let sans_w = resolve_sans_weight_for(db, FontStyle::Normal, requested_weight)
                .unwrap_or(Weight(requested_weight));
            (
                Family::SansSerif,
                FontStyle::Normal,
                sans_w,
                Stretch::Normal,
            )
        } else {
            (
                Family::SansSerif,
                FontStyle::Normal,
                Weight(requested_weight),
                Stretch::Normal,
            )
        };

    let mut attrs = Attrs::new()
        .family(family)
        .weight(matched_weight)
        .style(style)
        .stretch(matched_stretch)
        .metadata(metadata);
    if let Some(m) = custom_metrics {
        attrs = attrs.metrics(m);
    }
    attrs
}

fn resolve_effective_metrics(req: ExtTextRequest<'_>) -> (f32, f32) {
    let base_size = if req.font_size.is_finite() {
        req.font_size.clamp(6.0, 256.0)
    } else {
        14.0
    };
    let ignore_scale = req.ext.is_some_and(|e| e.ignore_text_scale());
    let os_scale = if ignore_scale {
        1.0
    } else if req.os_text_scale.is_finite() && req.os_text_scale > 0.0 {
        req.os_text_scale.clamp(0.5, 4.0)
    } else {
        1.0
    };
    let eff_size = (base_size * os_scale).clamp(6.0, 256.0);
    let eff_line_h = if req.line_height.is_finite() && req.line_height > 0.0 {
        (req.line_height * os_scale).clamp(1.0, 1024.0)
    } else {
        (eff_size * 1.35).ceil()
    };
    (eff_size, eff_line_h)
}

fn measure_raw_slice_width(slice: &[UnwrappedGlyph]) -> f32 {
    let mut w = 0.0_f32;
    for (i, g) in slice.iter().enumerate() {
        let ls = if i + 1 < slice.len() {
            g.letter_spacing_px
        } else {
            0.0
        };
        w += (g.advance_px + ls).max(0.0);
    }
    w
}

fn hash_rich_spans_layout(spans: &[RichTextSpan]) -> u64 {
    let mut hash: u64 = 0xcbf2_9ce4_8422_2325;
    for s in spans {
        let fs = if s.font_size.is_nan() {
            0x7FC0_0000
        } else {
            s.font_size.to_bits()
        };
        let ls = if s.letter_spacing_px.is_nan() {
            0x7FC0_0000
        } else {
            s.letter_spacing_px.to_bits()
        };
        let words: [u32; 6] = [
            s.byte_start,
            s.byte_length,
            fs,
            ls,
            u32::from(s.font_weight) | (u32::from(s.font_family_id) << 16),
            u32::from(s.flags & RICH_SPAN_LAYOUT_FLAGS_MASK),
        ];
        for w in words {
            for b in w.to_le_bytes() {
                hash ^= u64::from(b);
                hash = hash.wrapping_mul(0x0100_0000_01b3);
            }
        }
    }
    hash
}
