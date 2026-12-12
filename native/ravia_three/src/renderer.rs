//! Frame skeleton of the native 3D renderer: validated render targets, device-keyed GPU state,
//! and the background clear (three.js `renderer.setClearColor`).

use std::fmt;

/// Color/depth attachments for one frame (mirrors `ravia_native`'s viewport targets; this crate
/// knows only `wgpu`).
pub struct RenderTargets<'a> {
    /// Color attachment: a multisampled view when `sample_count > 1`, else the output texture.
    pub color_view: &'a wgpu::TextureView,
    /// Single-sample resolve target; required when `sample_count > 1`, forbidden otherwise.
    pub resolve_view: Option<&'a wgpu::TextureView>,
    /// Optional depth attachment with the same sample count as `color_view`.
    pub depth_view: Option<&'a wgpu::TextureView>,
    /// Sample count of `color_view` and `depth_view` (`1` or `4`).
    pub sample_count: u32,
}

/// Errors returned by [`Renderer::render`].
#[derive(Copy, Clone, Debug, PartialEq, Eq)]
pub enum RendererError {
    /// The targets are inconsistent (missing or unexpected resolve view, unsupported sample count).
    InvalidTargets,
}

impl fmt::Display for RendererError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::InvalidTargets => f.write_str("invalid render targets"),
        }
    }
}

impl std::error::Error for RendererError {}

/// Native 3D renderer instance (one per `WebGPURenderer`).
///
/// GPU resources are keyed on the device they were created on: when [`Renderer::render`] sees a
/// different `device_key` (device loss, backend rebind) it drops all cached GPU state first.
#[derive(Debug)]
pub struct Renderer {
    clear: wgpu::Color,
    device_key: Option<u64>,
}

impl Default for Renderer {
    fn default() -> Self {
        Self::new()
    }
}

impl Renderer {
    /// Creates a renderer clearing to opaque black (three.js default `0x000000`, alpha `1`).
    #[must_use]
    pub const fn new() -> Self {
        Self {
            clear: wgpu::Color::BLACK,
            device_key: None,
        }
    }

    /// Sets the linear RGBA background clear color (three.js `setClearColor(color, alpha)`).
    pub const fn set_clear_color(&mut self, r: f64, g: f64, b: f64, a: f64) {
        self.clear = wgpu::Color { r, g, b, a };
    }

    /// Returns the current linear RGBA clear color.
    #[must_use]
    pub const fn clear_color(&self) -> wgpu::Color {
        self.clear
    }

    /// Returns the key of the device whose GPU state is currently cached, if any frame rendered.
    #[must_use]
    pub const fn device_key(&self) -> Option<u64> {
        self.device_key
    }

    /// Records one frame into `encoder`: clears color (resolving MSAA when multisampled) and depth.
    ///
    /// # Errors
    /// Returns [`RendererError::InvalidTargets`] when `targets` are inconsistent.
    pub fn render(
        &mut self,
        encoder: &mut wgpu::CommandEncoder,
        targets: &RenderTargets<'_>,
        device_key: u64,
    ) -> Result<(), RendererError> {
        let multisampled = match targets.sample_count {
            1 => false,
            4 => true,
            _ => return Err(RendererError::InvalidTargets),
        };
        if multisampled != targets.resolve_view.is_some() {
            return Err(RendererError::InvalidTargets);
        }
        if self.device_key != Some(device_key) {
            // No GPU caches exist yet in M10.0; M10a drops pipelines/buffers/textures here.
            self.device_key = Some(device_key);
        }

        let store = if multisampled {
            wgpu::StoreOp::Discard
        } else {
            wgpu::StoreOp::Store
        };
        let _pass = encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
            label: Some("ravia_three_clear_pass"),
            color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                view: targets.color_view,
                resolve_target: targets.resolve_view,
                ops: wgpu::Operations {
                    load: wgpu::LoadOp::Clear(self.clear),
                    store,
                },
            })],
            depth_stencil_attachment: targets.depth_view.map(|view| {
                wgpu::RenderPassDepthStencilAttachment {
                    view,
                    depth_ops: Some(wgpu::Operations {
                        load: wgpu::LoadOp::Clear(1.0),
                        store,
                    }),
                    stencil_ops: None,
                }
            }),
            timestamp_writes: None,
            occlusion_query_set: None,
        });
        Ok(())
    }
}
