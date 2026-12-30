//! Bounded-cache pre-wrap extended & `<RichText>` layout engine (`swash` variable-`wght` advances,
//! pre-wrap `letter_spacing` & `tnum`, `TextAlign`, `os_text_scale`/`IgnoreTextScale`, spans).

use cosmic_text::{
    fontdb, Attrs, Family, FontSystem, Metrics, Stretch, Style as FontStyle, Weight, Wrap,
};
use swash::NormalizedCoord;

use crate::atlas::{clamp_char_boundary, fnv1a_64, GlyphAtlas};
use crate::atlas_bidi::{has_rtl_or_bidi_chars, is_bidi_control_char};
use crate::atlas_color::text_has_potential_emoji;
use crate::atlas_fonts::{CachedRichEntry, ResolvedSpanAttrs, RichLayoutCacheKey};
pub use crate::atlas_fonts::{
    DecorationQuad, ExtTextHitResult, ExtTextPaintOutcome, ExtTextRequest, FontFamilyRegistry,
    PositionedGlyphExt, RichLayoutCache,
};
use ravia_frame::abi_m5a::{
    NodeExt, RichTextSpan, FONT_FAMILY_FORCE_SYSTEM, NODE_EXT_LAYOUT_FLAGS_MASK,
    RICH_SPAN_LAYOUT_FLAGS_MASK, TEXT_OVERFLOW_ELLIPSIS,
};
use ravia_frame::abi_m7a::{TEXT_DIRECTION_AUTO, TEXT_DIRECTION_INHERIT};

const MAX_RICH_CACHE_ENTRIES: usize = 256;
const MAX_RICH_CACHE_GLYPHS: usize = 32_768;
const MAX_RICH_CACHE_LINES: usize = 4_096;
const MAX_RICH_CACHE_TEXT_BYTES: usize = 65_536;
const MAX_VARIATION_AXES: usize = 16;

impl GlyphAtlas {
    /// Returns `true` if the request uses any `M5a.1` extended feature or `M7a.2` BiDi/RTL
    /// directionality (custom font, italic, letter spacing, `tnum`, alignment, fade/decoration,
    /// `os_text_scale != 1`, `<RichText>` spans, `ambient_rtl`, non-Inherit `TextDirection`, or
    /// any non-ASCII RTL/BiDi scalar).
    #[must_use]
    pub fn needs_ext_pipeline(
        text: &str,
        ext: Option<&NodeExt>,
        spans: &[RichTextSpan],
        os_text_scale: f32,
        font_weight: u16,
        text_direction: u8,
        ambient_rtl: bool,
    ) -> bool {
        if ambient_rtl
            || text_direction != TEXT_DIRECTION_INHERIT
            || !spans.is_empty()
            || (os_text_scale - 1.0).abs() > 1e-4
            || (font_weight > 0 && font_weight != 400)
            || has_rtl_or_bidi_chars(text)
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
    pub fn measure_text_ext_min_content(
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
            text_direction: req.text_direction,
            ambient_rtl: matches!(
                req.text_direction,
                TEXT_DIRECTION_INHERIT | TEXT_DIRECTION_AUTO
            ) && req.ambient_rtl,
            is_text_align_physical: req.is_text_align_physical,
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
                let raw_s = (span.byte_start as usize).min(text.len());
                let raw_e = raw_s
                    .saturating_add(span.byte_length as usize)
                    .min(text.len());
                let s = clamp_char_boundary(text, raw_s.max(cursor));
                let e = clamp_char_boundary(text, raw_e.max(s));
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

        let hit_query_cap = self.shape_paragraphs_bidi_into_scratch(
            text,
            base_ra,
            size_px,
            line_h_px,
            scale,
            req.text_direction,
            req.ambient_rtl,
        );

        // Capture `line_arena_start` and refresh `font_epoch` AFTER all directional runs finish
        // shaping so any mid-pass `invalidate_shaping_caches()` from OS fallback cannot wipe lines.
        cache_key.font_epoch = self.combined_font_epoch();
        if self.rich_cache.entries.len() >= MAX_RICH_CACHE_ENTRIES
            || self.rich_cache.glyphs.len() >= MAX_RICH_CACHE_GLYPHS / 2
            || self.rich_cache.lines.len() >= MAX_RICH_CACHE_LINES / 2
            || self.rich_cache.text_arena.len() + text.len() > MAX_RICH_CACHE_TEXT_BYTES
        {
            self.rich_cache.clear();
        }

        let line_arena_start = self.rich_cache.lines.len() as u32;
        let metrics = self.wrap_and_reorder_rich_paragraphs(
            req,
            size_px,
            line_h_px,
            max_w_px,
            effective_ellipsis,
            min_content,
            base_family_id,
            base_weight,
            base_italic,
            text_align,
        );

        let text_start = self.rich_cache.text_arena.len() as u32;
        if text.len() <= MAX_RICH_CACHE_TEXT_BYTES {
            self.rich_cache.text_arena.push_str(text);
        }

        let entry = CachedRichEntry {
            text_start,
            text_len: text.len() as u32,
            line_start: line_arena_start,
            line_len: (self.rich_cache.lines.len() as u32) - line_arena_start,
            measured_w_px: metrics.max_line_w_px,
            measured_h_px: metrics.total_h_px,
            overflowed_x: metrics.overflowed_x,
            overflowed_left: metrics.overflowed_left,
            overflowed_right: metrics.overflowed_right,
            incomplete: hit_query_cap,
        };
        if !entry.incomplete && text.len() <= MAX_RICH_CACHE_TEXT_BYTES {
            self.rich_cache.entries.insert(cache_key, entry);
        }
        entry
    }

    pub(crate) fn lookup_ellipsis_glyph(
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
pub(crate) fn compute_adjusted_glyph_advance(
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

    let is_single_ascii_digit = {
        let mut digit_count = 0_u8;
        let mut non_digit = false;
        for ch in cluster_str.chars() {
            if is_bidi_control_char(ch) {
                continue;
            }
            if ch.is_ascii_digit() {
                digit_count = digit_count.saturating_add(1);
            } else {
                non_digit = true;
                break;
            }
        }
        !non_digit && digit_count == 1
    };
    if tabular_nums && is_single_ascii_digit {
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

pub(crate) fn make_attrs_from_registry<'a>(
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
