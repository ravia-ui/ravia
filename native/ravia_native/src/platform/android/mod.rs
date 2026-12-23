//! Android platform module (`M9.1A`).
//!
//! Isolates Android `ANativeWindow` Vulkan surface creation, Android HAL external-memory device
//! opening, and NDK / API 28 lazy system-font fallback.

#[cfg(target_os = "android")]
pub(crate) mod font_fallback;
pub mod surface;
