//! Per-context text measurement, shaping, hit testing and CPU glyph and icon atlases.
//!
//! The engine adapts the measurement methods to the layout solver. Renderers read
//! atlas uploads and epochs, while OS font discovery stays local to this crate.

pub mod atlas;
mod atlas_bidi;
mod atlas_bidi_query;
mod atlas_caret;
pub mod atlas_color;
mod atlas_ellipsis;
pub mod atlas_fonts;
mod atlas_multiline;
pub mod atlas_rich;
mod atlas_rich_query;
mod glyph_run;
mod icon_atlas;
mod icon_paths;
mod physical_metrics;
mod platform;
pub mod system_font_fallback;
mod system_fonts;

pub use glyph_run::{GlyphRun, RunGlyph};

#[cfg(test)]
mod tests;
#[cfg(test)]
mod tests_font_fallback;
#[cfg(test)]
mod tests_m4b;
#[cfg(test)]
mod tests_m5a;
#[cfg(test)]
mod tests_m7a2;

#[cfg(feature = "test-support")]
impl atlas::GlyphAtlas {
    /// Read-only custom alias and epoch checks for the engine's registration tests.
    #[must_use]
    pub const fn registered_families(&self) -> &atlas_fonts::FontFamilyRegistry {
        &self.font_registry
    }
}
