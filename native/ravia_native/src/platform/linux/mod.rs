//! Linux (`Wayland` / `X11` / `Vulkan` / `Fontconfig`) platform module (`M9.1A`, owned by Lane H `H1`+).
//!
//! `M9.1A` wires shared Wayland and X11 `raw-window-handle` + Vulkan `wgpu` surface creation and
//! reserves the target-gated `font_fallback` submodule for `H1` Fontconfig implementation.

#[cfg(target_os = "linux")]
pub(crate) mod font_fallback;
pub mod surface;
