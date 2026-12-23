//! Linux lazy OS system-font fallback stub reserved for Lane H (`H1`: Fontconfig,
//! `0 B` startup dirty RAM).

use crate::system_font_fallback::{OsFallbackMatch, OsFallbackQuery};

/// Queries Linux OS font fallback for `query` (returns `None` until `H1` wires Fontconfig).
#[must_use]
pub const fn query_os_font_fallback(_query: OsFallbackQuery) -> Option<OsFallbackMatch> {
    None
}
