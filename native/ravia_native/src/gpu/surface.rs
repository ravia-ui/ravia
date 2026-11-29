//! Live native OS swapchain surface (`CAMetalLayer` on macOS/iOS).

use crate::abi::{
    RaviaImageCacheStats, RaviaRenderStats, RaviaStatus, RaviaSurfaceDesc, ThemePalette,
    ValidatedFramePacket,
};
use crate::layout::RaviaContext;

use super::pipeline::select_present_mode;
use super::SharedRenderer;

const SURFACE_KIND_CORE_ANIMATION_LAYER: u32 = 1;

/// Live native swapchain surface (`Bgra8Unorm`, `desired_maximum_frame_latency = 1`).
pub struct RaviaSurface {
    surface: wgpu::Surface<'static>,
    config: wgpu::SurfaceConfiguration,
    supported_present_modes: Vec<wgpu::PresentMode>,
    max_texture_dim: u32,
    renderer: SharedRenderer,
}

impl RaviaSurface {
    /// Creates a `wgpu` surface bound to an OS layer handle (`CAMetalLayer*` on macOS).
    ///
    /// # Safety
    /// `desc.native_handle_primary` must be a valid, live `CAMetalLayer*` (when `kind == 1`) that
    /// outlives the returned [`RaviaSurface`].
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidArgument`] or [`RaviaStatus::GpuInitFailed`] on failure.
    pub unsafe fn create(desc: &RaviaSurfaceDesc) -> Result<Self, RaviaStatus> {
        if desc.native_handle_primary.is_null()
            || desc.physical_width == 0
            || desc.physical_height == 0
        {
            return Err(RaviaStatus::InvalidArgument);
        }

        let instance = wgpu::Instance::new(&wgpu::InstanceDescriptor {
            backends: if cfg!(target_os = "macos") {
                wgpu::Backends::METAL
            } else {
                wgpu::Backends::PRIMARY
            },
            ..wgpu::InstanceDescriptor::default()
        });

        let surface = match desc.kind {
            SURFACE_KIND_CORE_ANIMATION_LAYER => {
                #[cfg(target_os = "macos")]
                {
                    let target =
                        wgpu::SurfaceTargetUnsafe::CoreAnimationLayer(desc.native_handle_primary);
                    // SAFETY: Caller guarantees `native_handle_primary` is a live `CAMetalLayer*`.
                    unsafe { instance.create_surface_unsafe(target) }
                        .map_err(|_| RaviaStatus::GpuInitFailed)?
                }
                #[cfg(not(target_os = "macos"))]
                {
                    return Err(RaviaStatus::InvalidArgument);
                }
            }
            _ => return Err(RaviaStatus::InvalidArgument),
        };

        let adapter = pollster::block_on(instance.request_adapter(&wgpu::RequestAdapterOptions {
            power_preference: wgpu::PowerPreference::LowPower,
            compatible_surface: Some(&surface),
            force_fallback_adapter: false,
        }))
        .ok_or(RaviaStatus::GpuInitFailed)?;

        let required_limits = wgpu::Limits::downlevel_defaults().using_resolution(adapter.limits());
        let (device, queue) = pollster::block_on(adapter.request_device(
            &wgpu::DeviceDescriptor {
                label: Some("ravia_surface_device"),
                required_features: wgpu::Features::empty(),
                required_limits,
                memory_hints: wgpu::MemoryHints::MemoryUsage,
            },
            None,
        ))
        .map_err(|_| RaviaStatus::GpuInitFailed)?;
        let max_texture_dim = device.limits().max_texture_dimension_2d;

        let caps = surface.get_capabilities(&adapter);
        let format = if caps.formats.contains(&wgpu::TextureFormat::Bgra8Unorm) {
            wgpu::TextureFormat::Bgra8Unorm
        } else {
            caps.formats
                .first()
                .copied()
                .ok_or(RaviaStatus::GpuInitFailed)?
        };

        let present_mode = select_present_mode(&caps.present_modes, desc.present_mode);
        let config = wgpu::SurfaceConfiguration {
            usage: wgpu::TextureUsages::RENDER_ATTACHMENT,
            format,
            width: desc.physical_width.min(max_texture_dim),
            height: desc.physical_height.min(max_texture_dim),
            present_mode,
            desired_maximum_frame_latency: 1,
            alpha_mode: caps
                .alpha_modes
                .first()
                .copied()
                .unwrap_or(wgpu::CompositeAlphaMode::Opaque),
            view_formats: vec![],
        };
        surface.configure(&device, &config);

        let renderer = SharedRenderer::new(device, queue, format);
        Ok(Self {
            surface,
            config,
            supported_present_modes: caps.present_modes,
            max_texture_dim,
            renderer,
        })
    }

    /// Reconfigures swapchain dimensions after a window resize or DPI backing change.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidArgument`] when width or height is zero.
    pub fn resize(&mut self, physical_width: u32, physical_height: u32) -> Result<(), RaviaStatus> {
        if physical_width == 0 || physical_height == 0 {
            return Err(RaviaStatus::InvalidArgument);
        }
        self.config.width = physical_width.min(self.max_texture_dim);
        self.config.height = physical_height.min(self.max_texture_dim);
        self.surface.configure(&self.renderer.device, &self.config);
        Ok(())
    }

    /// Switches between `Fifo` (`0`) and `Immediate` (`1`), preserving `desired_maximum_frame_latency = 1` (2 drawables).
    pub fn set_present_mode(&mut self, mode: u32) {
        self.config.present_mode = select_present_mode(&self.supported_present_modes, mode);
        self.config.desired_maximum_frame_latency = 1;
        self.surface.configure(&self.renderer.device, &self.config);
    }

    /// Swaps the GPU `ThemePalette` UBO in O(1) without relayout.
    pub fn set_theme(&mut self, palette: &ThemePalette) {
        self.renderer.set_theme(palette);
    }

    /// Updates the configured GPU image cache byte budget (`MaxImageCacheBytes`).
    pub fn set_image_cache_budget(&mut self, max_bytes: u64) {
        self.renderer.set_image_cache_budget(max_bytes);
    }

    /// Trims GPU image cache memory (`aggressive == true` drops all resident textures and resets
    /// the shelf atlas to `1×1`, invalidating cached batches so the next frame runs a full render).
    pub fn trim_image_cache(&mut self, ctx: &mut RaviaContext, aggressive: bool) {
        self.renderer.trim_image_cache(ctx, aggressive);
    }

    /// Returns current GPU image cache telemetry.
    #[must_use]
    pub fn image_cache_stats(&self) -> RaviaImageCacheStats {
        self.renderer.image_cache_stats()
    }

    /// Computes layout, updates instances, and presents a frame to the swapchain.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::SurfaceLost`] or [`RaviaStatus::RenderFailed`] if swapchain acquisition fails.
    pub fn render_frame(
        &mut self,
        ctx: &mut RaviaContext,
        packet: &mut ValidatedFramePacket<'_>,
    ) -> Result<RaviaRenderStats, RaviaStatus> {
        self.renderer
            .prepare_frame(ctx, packet, self.config.width, self.config.height)?;
        self.redraw_cached()
    }

    /// Re-presents the cached instance buffer with the current `ThemePalette` UBO (zero relayout).
    ///
    /// # Errors
    /// Returns [`RaviaStatus::CacheInvalidated`], [`RaviaStatus::SurfaceLost`], or
    /// [`RaviaStatus::RenderFailed`] on error.
    pub fn redraw_cached(&mut self) -> Result<RaviaRenderStats, RaviaStatus> {
        if self.renderer.is_cached_frame_invalidated() {
            return Err(RaviaStatus::CacheInvalidated);
        }
        let output = match self.surface.get_current_texture() {
            Ok(tex) => tex,
            Err(wgpu::SurfaceError::Lost | wgpu::SurfaceError::Outdated) => {
                self.surface.configure(&self.renderer.device, &self.config);
                self.surface
                    .get_current_texture()
                    .map_err(|_| RaviaStatus::SurfaceLost)?
            }
            Err(_) => return Err(RaviaStatus::RenderFailed),
        };

        let view = output
            .texture
            .create_view(&wgpu::TextureViewDescriptor::default());
        let stats = self
            .renderer
            .render_to_view(&view, self.config.width, self.config.height);
        output.present();
        Ok(stats)
    }
}
