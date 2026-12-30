//! Borrow UI text metrics and glyphs without exposing the cache or its indices.

use cosmic_text::{fontdb, CacheKeyFlags};
use ravia_frame::ExtTextRequest;

use crate::atlas::GlyphAtlas;
use crate::atlas_fonts::{CachedRichEntry, CachedRichGlyph, CachedRichLine};

/// A shaped run that keeps the cache borrowed for the duration of iteration.
pub struct GlyphRun<'a> {
    entry: CachedRichEntry,
    lines: &'a [CachedRichLine],
    glyphs: &'a [CachedRichGlyph],
    generation: u64,
}

/// Glyph image identity and position in the run's physical coordinate space.
#[derive(Clone, Copy)]
pub struct RunGlyph {
    /// Font face local to this atlas.
    pub font_id: fontdb::ID,
    /// Glyph index in the face. Zero identifies a missing glyph.
    pub glyph_id: u16,
    /// Requested font weight.
    pub font_weight: u16,
    /// Shaping and rasterization flags.
    pub flags: CacheKeyFlags,
    /// Zero-based visual line index.
    pub line: u32,
    /// Horizontal offset relative to the line origin.
    pub x: f32,
    /// Vertical position including the baseline and glyph offset.
    pub y: f32,
    /// Resolved line alignment within the requested width.
    pub align_x: f32,
    /// Visual line width, used to align unconstrained runs.
    pub line_width: f32,
    /// Whether this line starts on the right.
    pub rtl: bool,
}

impl GlyphAtlas {
    /// Borrows an extended text layout without populating either sprite atlas.
    pub fn glyph_run(&mut self, text: &str, request: ExtTextRequest<'_>) -> GlyphRun<'_> {
        self.ensure_emoji_font_loaded_if_needed(text);
        let entry = self.get_or_build_rich_layout(text, request);
        let first = entry.line_start as usize;
        GlyphRun {
            entry,
            lines: &self.rich_cache.lines[first..first + entry.line_len as usize],
            glyphs: &self.rich_cache.glyphs,
            generation: self.combined_font_epoch(),
        }
    }
}

impl GlyphRun<'_> {
    /// Physical width and height of the measured text.
    #[must_use]
    pub const fn size(&self) -> (f32, f32) {
        (self.entry.measured_w_px, self.entry.measured_h_px)
    }

    /// Total visual line count including empty lines.
    #[must_use]
    pub const fn line_count(&self) -> u32 {
        self.entry.line_len
    }

    /// Baseline distance from the top in physical pixels.
    #[must_use]
    pub fn first_baseline(&self) -> f32 {
        self.lines.first().map_or(0.0, |line| line.baseline_y_px)
    }

    /// Font generation after shaping, including lazily resolved fallback faces.
    #[must_use]
    pub const fn generation(&self) -> u64 {
        self.generation
    }

    /// True if this run hit the bounded OS fallback query limit.
    #[must_use]
    pub const fn incomplete(&self) -> bool {
        self.entry.incomplete
    }

    /// Iterates glyph positions in visual order without copying the layout.
    pub fn glyphs(&self) -> impl Iterator<Item = RunGlyph> + '_ {
        self.lines.iter().enumerate().flat_map(|(index, line)| {
            let first = line.glyph_start as usize;
            self.glyphs[first..first + line.glyph_len as usize]
                .iter()
                .map(move |glyph| RunGlyph {
                    font_id: glyph.font_id,
                    glyph_id: glyph.glyph_id,
                    font_weight: glyph.font_weight,
                    flags: glyph.flags,
                    line: index as u32,
                    x: glyph.x_px,
                    y: line.baseline_y_px + glyph.y_px,
                    align_x: line.align_x_px,
                    line_width: line.line_w_px,
                    rtl: line.para_is_rtl,
                })
        })
    }
}
