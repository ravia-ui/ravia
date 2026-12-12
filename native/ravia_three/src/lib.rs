//! `ravia_three` — the native renderer behind Ravia's opt-in `Ravia.Three` package, a
//! three.js-style 3D API rendered on Ravia's shared `wgpu` device.
//!
//! The crate knows only `wgpu`: `ravia_native` links it behind the optional `three` Cargo feature
//! and adapts it to `<GpuViewport>` through a native viewport producer, so apps that do not use
//! `Ravia.Three` ship an unchanged native binary.
//!
//! Shading and math code ported from three.js (MIT License) will carry its attribution in the
//! module that contains it and in the repository's third-party notices. `M10.0` ships only the
//! frame skeleton ([`Renderer`]) and contains no ported code; the scene graph arrives in `M10a`.

mod renderer;

pub use renderer::{RenderTargets, Renderer, RendererError};

#[cfg(test)]
mod tests;
