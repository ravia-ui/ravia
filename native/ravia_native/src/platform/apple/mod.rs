//! Apple (`macOS` / `iOS`) platform module (`M9.1A`).
//!
//! Isolates Apple `CAMetalLayer` surface creation and macOS EDR layer configuration, CoreText
//! lazy system-font fallback, and `CGImageSource` subsampled image decoding.

#[cfg(target_vendor = "apple")]
pub(crate) mod font_fallback;
#[cfg(target_vendor = "apple")]
pub(crate) mod image_decode;
pub mod surface;
