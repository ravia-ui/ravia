//! Windows (`Win32` / `D3D12` / `DirectWrite`) platform module (`M9.1A`, owned by Lane G `G1`+).
//!
//! `M9.1A` wires shared `Win32` `raw-window-handle` + D3D12 `wgpu` surface creation and reserves
//! the target-gated `font_fallback` submodule for `G1` DirectWrite implementation.

#[cfg(target_os = "windows")]
pub(crate) mod font_fallback;
pub mod surface;
