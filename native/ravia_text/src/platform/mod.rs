//! Compile only the active target's font provider.

#[cfg(target_vendor = "apple")]
#[path = "apple/font_fallback.rs"]
mod provider;
#[cfg(target_os = "android")]
#[path = "android/font_fallback.rs"]
mod provider;
#[cfg(target_os = "windows")]
#[path = "windows/font_fallback.rs"]
mod provider;
#[cfg(target_os = "linux")]
#[path = "linux/font_fallback.rs"]
mod provider;

#[cfg(any(
    target_vendor = "apple",
    target_os = "android",
    target_os = "windows",
    target_os = "linux"
))]
pub use provider::query_os_font_fallback;

#[cfg(not(any(
    target_vendor = "apple",
    target_os = "android",
    target_os = "windows",
    target_os = "linux"
)))]
pub const fn query_os_font_fallback(
    _query: crate::system_font_fallback::OsFallbackQuery,
) -> Option<crate::system_font_fallback::OsFallbackMatch> {
    None
}
