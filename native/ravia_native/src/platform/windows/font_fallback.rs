//! Windows lazy OS system-font fallback stub reserved for Lane G (`G1`: DirectWrite
//! `IDWriteFontFallback`, `0 B` startup dirty RAM).

use crate::system_font_fallback::{OsFallbackMatch, OsFallbackQuery};

/// Queries Windows OS font fallback for `query` (returns `None` until `G1` wires DirectWrite).
#[must_use]
pub const fn query_os_font_fallback(_query: OsFallbackQuery) -> Option<OsFallbackMatch> {
    None
}
