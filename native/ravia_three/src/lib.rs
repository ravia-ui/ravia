//! `ravia_three` — the native renderer behind Ravia's opt-in `Ravia.Three` package, a
//! three.js-style 3D API rendered on Ravia's shared `wgpu` device.
//!
//! The crate knows only `wgpu`: `ravia_native` links it behind the optional `three` Cargo feature
//! and adapts it to `<GpuViewport>` through a native viewport producer, so apps that do not use
//! `Ravia.Three` ship an unchanged native binary.
//!
//! C# flushes one packed frame per `renderer.render(scene, camera)` ([`abi`], plan F1b §6.1);
//! [`Renderer::submit`] validates, culls and sorts it, and [`Renderer::render`] draws it into a
//! viewport target. Textures and material maps (plan m10b F2b) are applied by `submit` and bound
//! as group 2 of the Basic and lit pipelines. Modules containing code ported from three.js (MIT License) carry its
//! attribution header; see `src/Ravia.Three/THIRD-PARTY-NOTICES.md`.

pub mod abi;
pub mod animation;
mod background;
pub mod budget;
pub mod bvh;
#[cfg(test)]
mod device_memory;
mod dfg_lut;
pub mod dynamic;
mod environment;
pub mod environment_abi;
mod frame;
mod lights;
pub mod loaders;
mod map_shader;
mod material_maps;
mod mipmaps;
mod pipelines;
mod pmrem;
mod renderer;
mod resources;
pub mod scene;
pub mod sdf;
mod shadow_abi;
mod shadow_atlas;
mod shadow_filter;
mod shadow_gpu;
mod shadow_pass;
mod submit;
mod targets;
mod targets_memoryless;
mod textures;

pub use abi::{FrameInput, SubmitError};
pub use budget::{BudgetPool, Reservation, DEFAULT_PROCESS_BUDGET};
pub use pipelines::PipelineKey;
pub use renderer::{FrameCapacities, RenderFrame, RenderTargets, Renderer, RendererError};
pub use resources::{wireframe_count, wireframe_indices};

/// Set when a pipeline was compiled since the last [`take_pipeline_compiled`].
static PIPELINE_COMPILED: std::sync::atomic::AtomicBool = std::sync::atomic::AtomicBool::new(false);

/// Declared before creating a pipeline, and sets the flag on drop: after the compile, not while it runs.
#[must_use]
pub(crate) struct Compiling;

impl Drop for Compiling {
    fn drop(&mut self) {
        PIPELINE_COMPILED.store(true, std::sync::atomic::Ordering::Release);
    }
}

/// Reports, once, that a pipeline was compiled. The host then releases the shader compiler's freed memory.
pub fn take_pipeline_compiled() -> bool {
    PIPELINE_COMPILED.swap(false, std::sync::atomic::Ordering::Acquire)
}

/// Optional compressed-texture features requested when the adapter has them (plan F3a-3 K10).
#[must_use]
pub const fn compressed_features() -> wgpu::Features {
    wgpu::Features::TEXTURE_COMPRESSION_BC
        .union(wgpu::Features::TEXTURE_COMPRESSION_ASTC)
        .union(wgpu::Features::TEXTURE_COMPRESSION_ETC2)
}

#[cfg(test)]
mod tests;
#[cfg(test)]
mod tests_compressed;
#[cfg(test)]
mod tests_depth;
#[cfg(test)]
mod tests_environment;
#[cfg(test)]
mod tests_lit;
#[cfg(test)]
mod tests_maps;
#[cfg(test)]
mod tests_memoryless;
#[cfg(test)]
mod tests_render;
#[cfg(test)]
mod tests_scene;
#[cfg(test)]
mod tests_targets;
#[cfg(test)]
mod tests_textures;

#[cfg(test)]
mod tests_shadows;
