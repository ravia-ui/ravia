//! Live native OS swapchain surface (`CAMetalLayer` on macOS/iOS, `ANativeWindow` on Android).

use crate::abi::{
    RaviaImageCacheStats, RaviaRenderStats, RaviaStatus, RaviaSurfaceDesc, ThemePalette,
    ValidatedFramePacket, SURFACE_KIND_ANDROID_NATIVE_WINDOW, SURFACE_KIND_CORE_ANIMATION_LAYER,
};
use crate::layout::RaviaContext;

use super::pipeline::select_present_mode;
use super::SharedRenderer;

/// Selects the preferred non-sRGB swapchain texture format so perceptual sRGB theme colors render
/// identically across Metal (`Bgra8Unorm`) and Android Vulkan (`Rgba8Unorm`) without double-gamma shift.
#[must_use]
pub fn select_surface_format(formats: &[wgpu::TextureFormat]) -> Option<wgpu::TextureFormat> {
    if formats.contains(&wgpu::TextureFormat::Bgra8Unorm) {
        Some(wgpu::TextureFormat::Bgra8Unorm)
    } else if formats.contains(&wgpu::TextureFormat::Rgba8Unorm) {
        Some(wgpu::TextureFormat::Rgba8Unorm)
    } else {
        formats.first().copied()
    }
}

unsafe fn create_wgpu_surface(
    instance: &wgpu::Instance,
    desc: &RaviaSurfaceDesc,
) -> Result<wgpu::Surface<'static>, RaviaStatus> {
    match desc.kind {
        SURFACE_KIND_CORE_ANIMATION_LAYER => {
            #[cfg(any(target_os = "macos", target_os = "ios"))]
            {
                let target =
                    wgpu::SurfaceTargetUnsafe::CoreAnimationLayer(desc.native_handle_primary);
                // SAFETY: Caller guarantees `native_handle_primary` is a live `CAMetalLayer*`.
                unsafe { instance.create_surface_unsafe(target) }
                    .map_err(|_| RaviaStatus::GpuInitFailed)
            }
            #[cfg(not(any(target_os = "macos", target_os = "ios")))]
            {
                Err(RaviaStatus::InvalidArgument)
            }
        }
        SURFACE_KIND_ANDROID_NATIVE_WINDOW => {
            #[cfg(target_os = "android")]
            {
                let Some(window_ptr) = std::ptr::NonNull::new(desc.native_handle_primary) else {
                    return Err(RaviaStatus::InvalidArgument);
                };
                let raw_display_handle = raw_window_handle::RawDisplayHandle::Android(
                    raw_window_handle::AndroidDisplayHandle::new(),
                );
                let raw_window_handle = raw_window_handle::RawWindowHandle::AndroidNdk(
                    raw_window_handle::AndroidNdkWindowHandle::new(window_ptr),
                );
                let target = wgpu::SurfaceTargetUnsafe::RawHandle {
                    raw_display_handle,
                    raw_window_handle,
                };
                // SAFETY: Caller guarantees `native_handle_primary` is a live `ANativeWindow*`
                // acquired via `ANativeWindow_fromSurface` that outlives this `RaviaSurface`.
                unsafe { instance.create_surface_unsafe(target) }
                    .map_err(|_| RaviaStatus::GpuInitFailed)
            }
            #[cfg(not(target_os = "android"))]
            {
                Err(RaviaStatus::InvalidArgument)
            }
        }
        _ => Err(RaviaStatus::InvalidArgument),
    }
}

/// Live native swapchain surface (`Bgra8Unorm`/`Rgba8Unorm`, `desired_maximum_frame_latency = 1`).
pub struct RaviaSurface {
    surface: wgpu::Surface<'static>,
    config: wgpu::SurfaceConfiguration,
    supported_present_modes: Vec<wgpu::PresentMode>,
    supported_alpha_modes: Vec<wgpu::CompositeAlphaMode>,
    transparent_swapchain: bool,
    max_texture_dim: u32,
    capture_target: Option<SurfaceCaptureTarget>,
    renderer: SharedRenderer,
}

struct SurfaceCaptureTarget {
    width: u32,
    height: u32,
    format: wgpu::TextureFormat,
    padded_bytes_per_row: u32,
    texture: wgpu::Texture,
    view: wgpu::TextureView,
    readback_buffer: wgpu::Buffer,
}

impl RaviaSurface {
    /// Creates a `wgpu` surface bound to an OS layer handle (`CAMetalLayer*` on macOS/iOS,
    /// `ANativeWindow*` on Android).
    ///
    /// # Safety
    /// `desc.native_handle_primary` must be a valid, live `CAMetalLayer*` (when `kind == 1`) or
    /// `ANativeWindow*` (when `kind == 2`) that outlives the returned [`RaviaSurface`].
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

        let backends = if cfg!(any(target_os = "macos", target_os = "ios")) {
            wgpu::Backends::METAL
        } else if cfg!(target_os = "android") {
            wgpu::Backends::VULKAN
        } else {
            wgpu::Backends::PRIMARY
        };

        let instance = wgpu::Instance::new(&wgpu::InstanceDescriptor {
            backends,
            ..wgpu::InstanceDescriptor::default()
        });

        // SAFETY: Caller upholds handle validity/lifetime contract documented on `Self::create`.
        let surface = unsafe { create_wgpu_surface(&instance, desc)? };

        let adapter = pollster::block_on(instance.request_adapter(&wgpu::RequestAdapterOptions {
            power_preference: wgpu::PowerPreference::LowPower,
            compatible_surface: Some(&surface),
            force_fallback_adapter: false,
        }))
        .ok_or(RaviaStatus::GpuInitFailed)?;

        let required_limits = wgpu::Limits::downlevel_defaults().using_resolution(adapter.limits());
        let optional_features = adapter.features()
            & (wgpu::Features::TEXTURE_FORMAT_16BIT_NORM
                | wgpu::Features::TEXTURE_COMPRESSION_BC
                | wgpu::Features::TEXTURE_COMPRESSION_ASTC);
        #[cfg(target_os = "android")]
        let (device, queue) = super::viewport_vulkan::open_android_vulkan_device(
            &adapter,
            "ravia_surface_device",
            optional_features,
            required_limits,
        )?;
        #[cfg(not(target_os = "android"))]
        let (device, queue) = pollster::block_on(adapter.request_device(
            &wgpu::DeviceDescriptor {
                label: Some("ravia_surface_device"),
                required_features: optional_features,
                required_limits,
                memory_hints: wgpu::MemoryHints::MemoryUsage,
            },
            None,
        ))
        .map_err(|_| RaviaStatus::GpuInitFailed)?;
        let max_texture_dim = device.limits().max_texture_dimension_2d;

        let caps = surface.get_capabilities(&adapter);
        let format = select_surface_format(&caps.formats).ok_or(RaviaStatus::GpuInitFailed)?;

        let present_mode = select_present_mode(&caps.present_modes, desc.present_mode);
        let initial_alpha = if caps.alpha_modes.contains(&wgpu::CompositeAlphaMode::Opaque) {
            wgpu::CompositeAlphaMode::Opaque
        } else {
            caps.alpha_modes
                .first()
                .copied()
                .unwrap_or(wgpu::CompositeAlphaMode::Opaque)
        };
        let config = wgpu::SurfaceConfiguration {
            usage: wgpu::TextureUsages::RENDER_ATTACHMENT,
            format,
            width: desc.physical_width.min(max_texture_dim),
            height: desc.physical_height.min(max_texture_dim),
            present_mode,
            desired_maximum_frame_latency: 1,
            alpha_mode: initial_alpha,
            view_formats: vec![],
        };
        surface.configure(&device, &config);

        let msaa4_supported = super::viewport_alloc::probe_msaa4_support(&adapter);
        let renderer = SharedRenderer::new(device, queue, format, msaa4_supported);
        Ok(Self {
            surface,
            config,
            supported_present_modes: caps.present_modes,
            supported_alpha_modes: caps.alpha_modes,
            transparent_swapchain: false,
            max_texture_dim,
            capture_target: None,
            renderer,
        })
    }

    /// Clones the surface's `Arc`-backed `wgpu::Device` and `wgpu::Queue` for shared-device
    /// offscreen rendering without creating a second GPU device.
    #[must_use]
    pub fn clone_device_and_queue(&self) -> (wgpu::Device, wgpu::Queue) {
        (self.renderer.device.clone(), self.renderer.queue.clone())
    }

    /// Dynamically toggles transparent swapchain compositing for `<NativeHost>` / DRM underlays.
    ///
    /// On Apple Metal (`wgpu-hal 24.0.4`), selects `PostMultiplied` (the mode that sets
    /// `CAMetalLayer.opaque = NO` while `CoreAnimation` still composites premultiplied).
    /// On Vulkan / Android, requires `PreMultiplied` to match `primitives.wgsl` + `hole_punch.wgsl`.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::UnsupportedFormat`] if the platform swapchain does not support the
    /// required transparent alpha mode.
    pub fn set_transparent_swapchain(&mut self, enabled: bool) -> Result<(), RaviaStatus> {
        if self.transparent_swapchain == enabled {
            return Ok(());
        }
        let target_mode = select_swapchain_alpha_mode(&self.supported_alpha_modes, enabled)?;
        self.config.alpha_mode = target_mode;
        self.surface.configure(&self.renderer.device, &self.config);
        self.transparent_swapchain = enabled;
        Ok(())
    }

    /// Reconfigures swapchain dimensions after a window resize or DPI backing change.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidArgument`] when width or height is zero.
    pub fn resize(&mut self, physical_width: u32, physical_height: u32) -> Result<(), RaviaStatus> {
        if physical_width == 0 || physical_height == 0 {
            return Err(RaviaStatus::InvalidArgument);
        }
        let next_w = physical_width.min(self.max_texture_dim);
        let next_h = physical_height.min(self.max_texture_dim);
        if self.config.width != next_w || self.config.height != next_h {
            self.capture_target = None;
            self.renderer.release_blur_pool();
        }
        self.config.width = next_w;
        self.config.height = next_h;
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
        if aggressive {
            self.capture_target = None;
        }
        self.renderer.trim_image_cache(ctx, aggressive);
    }

    /// Detaches a context, freeing its cached GPU images and glyph atlas texture and reporting
    /// removed image handles into `ctx`'s eviction queue for live reattach recovery.
    pub fn detach_context(&mut self, ctx: &mut RaviaContext) {
        self.renderer.detach_context(ctx);
    }

    /// Returns current GPU image cache telemetry.
    #[must_use]
    pub fn image_cache_stats(&self) -> RaviaImageCacheStats {
        self.renderer.image_cache_stats()
    }

    /// Returns a bitmask of GPU-supported compressed texture families (`bit 0 = BC7`, `bit 1 = ASTC`).
    #[must_use]
    pub fn supported_compressed_format_mask(&self) -> u32 {
        self.renderer.supported_compressed_format_mask()
    }

    /// Immutable access to the underlying [`SharedRenderer`] (used by viewport FFI).
    #[must_use]
    pub const fn renderer(&self) -> &SharedRenderer {
        &self.renderer
    }

    /// Mutable access to the underlying [`SharedRenderer`] (used by viewport FFI).
    pub const fn renderer_mut(&mut self) -> &mut SharedRenderer {
        &mut self.renderer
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

    /// Re-renders the active cached frame into a lazily allocated offscreen texture on the same
    /// `wgpu::Device` (preserving live `<GpuViewport>` and `<Video>` textures) and copies straight
    /// `Rgba8Unorm` pixels into `out_rgba` (swizzling `BGRA -> RGBA` on Metal swapchains).
    ///
    /// When `out_rgba` is `None`, returns `(width, height, RaviaRenderStats::default())` without
    /// allocating GPU resources so callers can size their readback slab.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::CacheInvalidated`] when no frame is currently cached,
    /// [`RaviaStatus::UnsupportedFormat`] for non-8-bit surface formats,
    /// [`RaviaStatus::OutOfMemory`] when `out_rgba` is smaller than `width * height * 4`,
    /// or [`RaviaStatus::RenderFailed`] on GPU map failure.
    pub fn capture_rgba8(
        &mut self,
        out_rgba: Option<&mut [u8]>,
    ) -> Result<(u32, u32, RaviaRenderStats), RaviaStatus> {
        let width = self.config.width;
        let height = self.config.height;
        if width == 0 || height == 0 {
            return Err(RaviaStatus::InvalidArgument);
        }

        let Some(dst) = out_rgba else {
            return Ok((width, height, RaviaRenderStats::default()));
        };

        let swizzle_bgra = classify_capture_format(self.config.format)?;
        if self.renderer.current_frame_id == 0 || self.renderer.is_cached_frame_invalidated() {
            return Err(RaviaStatus::CacheInvalidated);
        }

        let required_bytes = (width as usize)
            .checked_mul(height as usize)
            .and_then(|px| px.checked_mul(4))
            .ok_or(RaviaStatus::InvalidArgument)?;
        if dst.len() < required_bytes {
            return Err(RaviaStatus::OutOfMemory);
        }

        let format = self.config.format;
        self.ensure_capture_target(width, height, format)?;
        let Some(target) = self.capture_target.as_ref() else {
            return Err(RaviaStatus::RenderFailed);
        };

        let stats = self.renderer.render_to_view(&target.view, width, height);
        let mut encoder =
            self.renderer
                .device
                .create_command_encoder(&wgpu::CommandEncoderDescriptor {
                    label: Some("ravia_surface_capture_copy"),
                });
        encoder.copy_texture_to_buffer(
            wgpu::TexelCopyTextureInfo {
                texture: &target.texture,
                mip_level: 0,
                origin: wgpu::Origin3d::ZERO,
                aspect: wgpu::TextureAspect::All,
            },
            wgpu::TexelCopyBufferInfo {
                buffer: &target.readback_buffer,
                layout: wgpu::TexelCopyBufferLayout {
                    offset: 0,
                    bytes_per_row: Some(target.padded_bytes_per_row),
                    rows_per_image: Some(height),
                },
            },
            wgpu::Extent3d {
                width,
                height,
                depth_or_array_layers: 1,
            },
        );
        self.renderer
            .queue
            .submit(std::iter::once(encoder.finish()));

        let slice = target.readback_buffer.slice(..);
        let (tx, rx) = std::sync::mpsc::channel();
        slice.map_async(wgpu::MapMode::Read, move |res| {
            let _ = tx.send(res);
        });
        self.renderer.device.poll(wgpu::Maintain::Wait);
        rx.recv()
            .map_err(|_| RaviaStatus::RenderFailed)?
            .map_err(|_| RaviaStatus::RenderFailed)?;

        let mapped = slice.get_mapped_range();
        copy_capture_rows_to_rgba8(
            &mapped,
            dst,
            width,
            height,
            target.padded_bytes_per_row,
            swizzle_bgra,
        );
        drop(mapped);
        target.readback_buffer.unmap();
        Ok((width, height, stats))
    }

    fn ensure_capture_target(
        &mut self,
        width: u32,
        height: u32,
        format: wgpu::TextureFormat,
    ) -> Result<(), RaviaStatus> {
        let needs_recreate = self
            .capture_target
            .as_ref()
            .is_none_or(|t| t.width != width || t.height != height || t.format != format);
        if !needs_recreate {
            return Ok(());
        }

        let unpadded = width.checked_mul(4).ok_or(RaviaStatus::InvalidArgument)?;
        let align = wgpu::COPY_BYTES_PER_ROW_ALIGNMENT;
        let padded_bytes_per_row = unpadded.div_ceil(align) * align;
        let readback_size = u64::from(padded_bytes_per_row) * u64::from(height);
        if readback_size > self.renderer.device.limits().max_buffer_size {
            return Err(RaviaStatus::OutOfMemory);
        }

        let texture = self
            .renderer
            .device
            .create_texture(&wgpu::TextureDescriptor {
                label: Some("ravia_surface_capture_target"),
                size: wgpu::Extent3d {
                    width,
                    height,
                    depth_or_array_layers: 1,
                },
                mip_level_count: 1,
                sample_count: 1,
                dimension: wgpu::TextureDimension::D2,
                format,
                usage: wgpu::TextureUsages::RENDER_ATTACHMENT | wgpu::TextureUsages::COPY_SRC,
                view_formats: &[],
            });
        let view = texture.create_view(&wgpu::TextureViewDescriptor::default());
        let readback_buffer = self.renderer.device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("ravia_surface_capture_readback"),
            size: readback_size,
            usage: wgpu::BufferUsages::COPY_DST | wgpu::BufferUsages::MAP_READ,
            mapped_at_creation: false,
        });
        self.capture_target = Some(SurfaceCaptureTarget {
            width,
            height,
            format,
            padded_bytes_per_row,
            texture,
            view,
            readback_buffer,
        });
        Ok(())
    }
}

/// Returns `Ok(true)` when `format` requires `BGRA -> RGBA` channel swizzling on readback,
/// `Ok(false)` for straight `RGBA` 8-bit formats, or `Err(UnsupportedFormat)` otherwise.
pub const fn classify_capture_format(format: wgpu::TextureFormat) -> Result<bool, RaviaStatus> {
    match format {
        wgpu::TextureFormat::Bgra8Unorm | wgpu::TextureFormat::Bgra8UnormSrgb => Ok(true),
        wgpu::TextureFormat::Rgba8Unorm | wgpu::TextureFormat::Rgba8UnormSrgb => Ok(false),
        _ => Err(RaviaStatus::UnsupportedFormat),
    }
}

/// Copies `height` rows of `width * 4` bytes from `mapped` (with row stride `padded_bytes_per_row`)
/// into tightly packed `dst`, optionally swizzling `BGRA` pixels into `RGBA`.
pub fn copy_capture_rows_to_rgba8(
    mapped: &[u8],
    dst: &mut [u8],
    width: u32,
    height: u32,
    padded_bytes_per_row: u32,
    swizzle_bgra: bool,
) {
    let row_bytes = (width as usize) * 4;
    let stride = padded_bytes_per_row as usize;
    for row in 0..(height as usize) {
        let src_start = row * stride;
        let dst_start = row * row_bytes;
        let src_row = &mapped[src_start..src_start + row_bytes];
        let dst_row = &mut dst[dst_start..dst_start + row_bytes];
        if swizzle_bgra {
            for (src_px, dst_px) in src_row.chunks_exact(4).zip(dst_row.chunks_exact_mut(4)) {
                dst_px[0] = src_px[2];
                dst_px[1] = src_px[1];
                dst_px[2] = src_px[0];
                dst_px[3] = src_px[3];
            }
        } else {
            dst_row.copy_from_slice(src_row);
        }
    }
}

/// Selects the exact platform-compatible swapchain [`wgpu::CompositeAlphaMode`] for opaque vs
/// transparent `<NativeHost>` underlay compositing.
///
/// # Errors
/// Returns [`RaviaStatus::UnsupportedFormat`] if the required transparent alpha mode is unsupported.
pub fn select_swapchain_alpha_mode(
    supported: &[wgpu::CompositeAlphaMode],
    transparent: bool,
) -> Result<wgpu::CompositeAlphaMode, RaviaStatus> {
    if !transparent {
        return if supported.contains(&wgpu::CompositeAlphaMode::Opaque) {
            Ok(wgpu::CompositeAlphaMode::Opaque)
        } else {
            Ok(supported
                .first()
                .copied()
                .unwrap_or(wgpu::CompositeAlphaMode::Opaque))
        };
    }

    if cfg!(target_vendor = "apple") {
        // `wgpu-hal 24.0.4` Metal exposes `[Opaque, PostMultiplied]` and sets `CAMetalLayer.opaque = NO`
        // strictly on `PostMultiplied`, while CoreAnimation still composites premultiplied.
        if supported.contains(&wgpu::CompositeAlphaMode::PostMultiplied) {
            Ok(wgpu::CompositeAlphaMode::PostMultiplied)
        } else {
            Err(RaviaStatus::UnsupportedFormat)
        }
    } else if supported.contains(&wgpu::CompositeAlphaMode::PreMultiplied) {
        Ok(wgpu::CompositeAlphaMode::PreMultiplied)
    } else {
        Err(RaviaStatus::UnsupportedFormat)
    }
}
