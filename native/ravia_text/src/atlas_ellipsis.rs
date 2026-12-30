//! Single-line ellipsis truncation helper (`truncate` / `text-ellipsis`) for [`GlyphAtlas`].

use cosmic_text::{Attrs, Shaping, Wrap};

use crate::atlas::GlyphAtlas;

const UNICODE_ELLIPSIS: &str = "\u{2026}";
const ASCII_ELLIPSIS: &str = "...";

impl GlyphAtlas {
    /// Shapes single-line `text` into `self.scratch_buffer`, truncating with a trailing ellipsis
    /// (`…` when supported by the resolved font face, falling back to `...`) whenever the line
    /// exceeds `limit_px` or contains explicit line breaks.
    ///
    /// Returns `true` when lazy OS font fallback hit `MAX_OS_QUERIES_PER_PASS` so the caller can
    /// skip caching a partially resolved run.
    pub(crate) fn shape_single_line_with_ellipsis(
        &mut self,
        text: &str,
        attrs: Attrs<'_>,
        limit_px: f32,
    ) -> bool {
        self.scratch_buffer
            .set_wrap(&mut self.font_system, Wrap::None);
        self.scratch_buffer
            .set_size(&mut self.font_system, None, None);
        let initial_shaping = select_shaping_ellipsis(text);
        self.scratch_buffer
            .set_text(&mut self.font_system, text, attrs, initial_shaping);
        self.scratch_buffer
            .shape_until_scroll(&mut self.font_system, false);
        let fb = self.resolve_os_fallback_after_shape(initial_shaping, attrs.style);
        let effective_shaping = if fb.loaded_new_face || fb.needs_advanced_reshape {
            self.scratch_buffer
                .set_text(&mut self.font_system, text, attrs, Shaping::Advanced);
            self.scratch_buffer
                .shape_until_scroll(&mut self.font_system, false);
            Shaping::Advanced
        } else {
            initial_shaping
        };

        let mut run_count = 0_usize;
        let mut first_line_w = 0.0_f32;
        for run in self.scratch_buffer.layout_runs() {
            if run_count == 0 {
                first_line_w = run.line_w;
            }
            run_count += 1;
        }
        // Tolerate 1.0px of HiDPI hinting variance so text measured to fit its own box never
        // spuriously ellipsizes.
        if run_count <= 1 && first_line_w <= limit_px + 1.0 {
            return fb.hit_query_cap;
        }

        let first_line = text
            .split('\n')
            .next()
            .unwrap_or(text)
            .trim_end_matches('\r');

        // Measure `…` first; fall back to ASCII `...` if the active font lacks U+2026.
        let (ellipsis_str, ellipsis_w_px) = self.resolve_ellipsis_glyph(attrs);

        if limit_px < ellipsis_w_px {
            self.scratch_buffer.set_text(
                &mut self.font_system,
                ellipsis_str,
                attrs,
                select_shaping_ellipsis(ellipsis_str),
            );
            self.scratch_buffer
                .shape_until_scroll(&mut self.font_system, false);
            return fb.hit_query_cap;
        }

        let budget_px = (limit_px - ellipsis_w_px).max(0.0);

        // Shape `first_line` cleanly to locate the exact UTF-8 byte boundary fitting `budget_px`.
        let first_line_shaping = if effective_shaping == Shaping::Advanced {
            Shaping::Advanced
        } else {
            select_shaping_ellipsis(first_line)
        };
        self.scratch_buffer
            .set_text(&mut self.font_system, first_line, attrs, first_line_shaping);
        self.scratch_buffer
            .shape_until_scroll(&mut self.font_system, false);

        let mut cut_byte = 0_usize;
        if let Some(run) = self.scratch_buffer.layout_runs().next() {
            for glyph in run.glyphs {
                if glyph.x + glyph.w <= budget_px + 0.25 {
                    let end = glyph.end.min(first_line.len());
                    if first_line.is_char_boundary(end) {
                        cut_byte = cut_byte.max(end);
                    }
                } else {
                    break;
                }
            }
        }

        // Trim trailing whitespace before the ellipsis and verify kerning fits `limit_px`.
        self.trim_ellipsis_prefix_to_fit(
            first_line,
            cut_byte,
            ellipsis_str,
            attrs,
            effective_shaping,
            limit_px,
        );
        fb.hit_query_cap
    }

    fn trim_ellipsis_prefix_to_fit(
        &mut self,
        first_line: &str,
        cut_byte: usize,
        ellipsis_str: &str,
        attrs: Attrs<'_>,
        effective_shaping: Shaping,
        limit_px: f32,
    ) {
        let mut prefix_len = first_line[..cut_byte].trim_end().len();
        loop {
            self.ellipsis_scratch.clear();
            self.ellipsis_scratch.push_str(&first_line[..prefix_len]);
            self.ellipsis_scratch.push_str(ellipsis_str);

            let candidate_shaping = if effective_shaping == Shaping::Advanced {
                Shaping::Advanced
            } else {
                select_shaping_ellipsis(&self.ellipsis_scratch)
            };
            self.scratch_buffer.set_text(
                &mut self.font_system,
                &self.ellipsis_scratch,
                attrs,
                candidate_shaping,
            );
            self.scratch_buffer
                .shape_until_scroll(&mut self.font_system, false);

            let line_w = self
                .scratch_buffer
                .layout_runs()
                .next()
                .map_or(0.0, |r| r.line_w);
            if line_w <= limit_px + 0.5 || prefix_len == 0 {
                return;
            }

            let mut prev = prefix_len - 1;
            while prev > 0 && !first_line.is_char_boundary(prev) {
                prev -= 1;
            }
            prefix_len = first_line[..prev].trim_end().len();
        }
    }

    fn resolve_ellipsis_glyph(&mut self, attrs: Attrs<'_>) -> (&'static str, f32) {
        self.scratch_buffer.set_text(
            &mut self.font_system,
            UNICODE_ELLIPSIS,
            attrs,
            Shaping::Advanced,
        );
        self.scratch_buffer
            .shape_until_scroll(&mut self.font_system, false);
        let unicode_w = self.scratch_buffer.layout_runs().next().and_then(|run| {
            let has_glyph = run.glyphs.first().is_some_and(|g| g.glyph_id != 0);
            (has_glyph && run.line_w > 0.0).then_some(run.line_w)
        });
        if let Some(w) = unicode_w {
            return (UNICODE_ELLIPSIS, w);
        }

        self.scratch_buffer
            .set_text(&mut self.font_system, ASCII_ELLIPSIS, attrs, Shaping::Basic);
        self.scratch_buffer
            .shape_until_scroll(&mut self.font_system, false);
        let ascii_w = self
            .scratch_buffer
            .layout_runs()
            .next()
            .map_or(0.0, |r| r.line_w);
        (ASCII_ELLIPSIS, ascii_w)
    }
}

fn select_shaping_ellipsis(text: &str) -> Shaping {
    if text.chars().all(|c| (c as u32) < 0x0250) {
        Shaping::Basic
    } else {
        Shaping::Advanced
    }
}
