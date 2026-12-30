//! Deterministic offscreen `Rgba8Unorm` renderer for headless CI and pixel tests.

use ravia_frame::abi::{RaviaImageCacheStats, RaviaRenderStats, RaviaStatus, ThemePalette};
use ravia_frame::abi_m14::{
    validate_surface_adapter_flags, ADAPTER_ATTEMPT_FLAG_FALLBACK_ADAPTER,
    FAILURE_STAGE_DEVICE_CREATION, FAILURE_STAGE_SURFACE_CREATION, RENDERER_BACKEND_HARDWARE_GPU,
    RENDERER_BACKEND_SYSTEM_SOFTWARE_GPU, SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER,
};
use ravia_images::image_cache::ImageStagingStore;

use super::adapter_select::{
    enumerate_wgpu_candidates, select_adapter_bounded, single_failure_outcome,
    AdapterCandidateMeta, SelectionOutcome, WGPU_DEVICE_TYPE_CPU, WGPU_DEVICE_TYPE_OTHER,
};
use super::inputs::PreparedRenderFrame;
use super::SharedRenderer;

/// Deterministic offscreen `Rgba8Unorm` (or `Rgba16Float` in EDR tests) renderer sharing
/// [`SharedRenderer`] for headless CI & tests.
pub struct RaviaHeadless {
    width: u32,
    height: u32,
    target_format: wgpu::TextureFormat,
    padded_bytes_per_row: u32,
    render_texture: wgpu::Texture,
    render_view: wgpu::TextureView,
    readback_buffer: wgpu::Buffer,
    renderer: SharedRenderer,
}

impl RaviaHeadless {
    /// Creates an offscreen `Rgba8Unorm` renderer of size `width × height` physical pixels
    /// using bounded multi-adapter probing (`<= 8` attempts).
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidArgument`], [`RaviaStatus::Unsupported`], or
    /// [`RaviaStatus::GpuInitFailed`].
    pub fn create(width: u32, height: u32) -> Result<Self, RaviaStatus> {
        Self::create_with_report(width, height, 0).0
    }

    /// Creates an offscreen `Rgba8Unorm` renderer while recording bounded multi-adapter telemetry.
    ///
    /// Validates `flags` and dimensions before initializing `wgpu::Instance`.
    pub fn create_with_report(
        width: u32,
        height: u32,
        flags: u32,
    ) -> (Result<Self, RaviaStatus>, SelectionOutcome) {
        let force_sw = (flags & SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER) != 0;
        let fail_backend = if force_sw {
            RENDERER_BACKEND_SYSTEM_SOFTWARE_GPU
        } else {
            RENDERER_BACKEND_HARDWARE_GPU
        };
        let fail_dev_type = if force_sw {
            WGPU_DEVICE_TYPE_CPU
        } else {
            WGPU_DEVICE_TYPE_OTHER
        };
        let fail_flags = if force_sw {
            ADAPTER_ATTEMPT_FLAG_FALLBACK_ADAPTER
        } else {
            0
        };

        if let Err(status) = validate_surface_adapter_flags(flags) {
            return (
                Err(status),
                single_failure_outcome(
                    fail_backend,
                    FAILURE_STAGE_SURFACE_CREATION,
                    status,
                    fail_dev_type,
                    fail_flags,
                ),
            );
        }
        if width == 0 || height == 0 {
            return (
                Err(RaviaStatus::InvalidArgument),
                single_failure_outcome(
                    fail_backend,
                    FAILURE_STAGE_SURFACE_CREATION,
                    RaviaStatus::InvalidArgument,
                    fail_dev_type,
                    fail_flags,
                ),
            );
        }

        let backends = crate::platform::surface_wgpu_backends();
        let instance = wgpu::Instance::new(&wgpu::InstanceDescriptor {
            backends,
            ..wgpu::InstanceDescriptor::default()
        });

        let (candidates, _) = enumerate_wgpu_candidates(&instance, backends, None, flags);
        let metas: Vec<AdapterCandidateMeta> = candidates.iter().map(|(_, m)| *m).collect();

        select_adapter_bounded(&metas, flags, false, |cand_idx, _meta| {
            let adapter = &candidates[cand_idx].0;
            let required_limits =
                wgpu::Limits::downlevel_defaults().using_resolution(adapter.limits());
            let optional_features = adapter.features()
                & (wgpu::Features::TEXTURE_FORMAT_16BIT_NORM
                    | wgpu::Features::TEXTURE_COMPRESSION_BC
                    | wgpu::Features::TEXTURE_COMPRESSION_ASTC
                    | wgpu::Features::TEXTURE_COMPRESSION_ETC2);
            #[cfg(target_os = "android")]
            let (device, queue) = super::viewport_vulkan::open_android_vulkan_device(
                adapter,
                "ravia_headless_device",
                optional_features,
                required_limits,
            )
            .map_err(|status| (FAILURE_STAGE_DEVICE_CREATION, status))?;
            #[cfg(not(target_os = "android"))]
            let (device, queue) = pollster::block_on(adapter.request_device(
                &wgpu::DeviceDescriptor {
                    label: Some("ravia_headless_device"),
                    required_features: optional_features,
                    required_limits,
                    memory_hints: wgpu::MemoryHints::MemoryUsage,
                },
                None,
            ))
            .map_err(|_| (FAILURE_STAGE_DEVICE_CREATION, RaviaStatus::GpuInitFailed))?;

            let msaa4_supported = super::viewport_alloc::probe_msaa4_support(adapter);
            Self::create_with_device(
                device,
                queue,
                width,
                height,
                wgpu::TextureFormat::Rgba8Unorm,
                msaa4_supported,
            )
            .map_err(|status| (FAILURE_STAGE_SURFACE_CREATION, status))
        })
    }

    /// Creates an offscreen `Rgba16Float` EDR renderer for headless HDR readback tests.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidArgument`] or [`RaviaStatus::GpuInitFailed`].
    #[cfg(any(test, feature = "test-support"))]
    pub fn create_rgba16f(width: u32, height: u32) -> Result<Self, RaviaStatus> {
        if width == 0 || height == 0 {
            return Err(RaviaStatus::InvalidArgument);
        }
        let instance = wgpu::Instance::new(&wgpu::InstanceDescriptor {
            backends: crate::platform::surface_wgpu_backends(),
            ..wgpu::InstanceDescriptor::default()
        });
        let adapter = pollster::block_on(instance.request_adapter(&wgpu::RequestAdapterOptions {
            power_preference: wgpu::PowerPreference::LowPower,
            compatible_surface: None,
            force_fallback_adapter: false,
        }))
        .ok_or(RaviaStatus::GpuInitFailed)?;
        let required_limits = wgpu::Limits::downlevel_defaults().using_resolution(adapter.limits());
        let (device, queue) = pollster::block_on(adapter.request_device(
            &wgpu::DeviceDescriptor {
                label: Some("ravia_headless_edr_device"),
                required_features: wgpu::Features::empty(),
                required_limits,
                memory_hints: wgpu::MemoryHints::MemoryUsage,
            },
            None,
        ))
        .map_err(|_| RaviaStatus::GpuInitFailed)?;
        let msaa4_supported = super::viewport_alloc::probe_msaa4_support(&adapter);
        Self::create_with_device(
            device,
            queue,
            width,
            height,
            wgpu::TextureFormat::Rgba16Float,
            msaa4_supported,
        )
    }

    /// Creates an offscreen `Rgba8Unorm` renderer of size `width × height` physical pixels sharing
    /// an existing `Arc`-backed `wgpu::Device` and `wgpu::Queue` (zero second GPU device).
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidArgument`] when dimensions exceed GPU texture/buffer limits.
    pub fn create_shared(
        device: wgpu::Device,
        queue: wgpu::Queue,
        width: u32,
        height: u32,
    ) -> Result<Self, RaviaStatus> {
        // No adapter is available for an externally supplied device; WebGPU guarantees 4× MSAA
        // for the `Rgba8Unorm` and `Depth24Plus` viewport attachments.
        Self::create_with_device(
            device,
            queue,
            width,
            height,
            wgpu::TextureFormat::Rgba8Unorm,
            true,
        )
    }

    fn create_with_device(
        device: wgpu::Device,
        queue: wgpu::Queue,
        width: u32,
        height: u32,
        target_format: wgpu::TextureFormat,
        msaa4_supported: bool,
    ) -> Result<Self, RaviaStatus> {
        let (padded_bytes_per_row, render_texture, render_view, readback_buffer) =
            Self::create_target_resources(&device, width, height, target_format)?;
        let renderer = SharedRenderer::new(device, queue, target_format, msaa4_supported);

        Ok(Self {
            width,
            height,
            target_format,
            padded_bytes_per_row,
            render_texture,
            render_view,
            readback_buffer,
            renderer,
        })
    }

    /// Clones the underlying `Arc`-backed `wgpu::Device` and `wgpu::Queue` for shared-device tests.
    #[cfg(any(test, feature = "test-support"))]
    #[must_use]
    pub fn clone_device_and_queue(&self) -> (wgpu::Device, wgpu::Queue) {
        (self.renderer.device.clone(), self.renderer.queue.clone())
    }

    /// Resizes the offscreen `Rgba8Unorm` render target and readback buffer in-place, preserving
    /// compiled pipelines and GPU caches. Leaves existing resources untouched on validation error.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidArgument`] when dimensions are zero or exceed GPU limits.
    pub fn resize(&mut self, width: u32, height: u32) -> Result<(), RaviaStatus> {
        if width == self.width && height == self.height {
            return Ok(());
        }
        let (padded_bytes_per_row, render_texture, render_view, readback_buffer) =
            Self::create_target_resources(
                &self.renderer.device,
                width,
                height,
                self.target_format,
            )?;
        self.width = width;
        self.height = height;
        self.padded_bytes_per_row = padded_bytes_per_row;
        self.render_texture = render_texture;
        self.render_view = render_view;
        self.readback_buffer = readback_buffer;
        self.renderer.release_blur_pool();
        Ok(())
    }

    fn create_target_resources(
        device: &wgpu::Device,
        width: u32,
        height: u32,
        target_format: wgpu::TextureFormat,
    ) -> Result<(u32, wgpu::Texture, wgpu::TextureView, wgpu::Buffer), RaviaStatus> {
        if width == 0 || height == 0 {
            return Err(RaviaStatus::InvalidArgument);
        }
        let max_dim = device.limits().max_texture_dimension_2d;
        if width > max_dim || height > max_dim {
            return Err(RaviaStatus::InvalidArgument);
        }

        let bpp: u32 = if target_format == wgpu::TextureFormat::Rgba16Float {
            8
        } else {
            4
        };
        let tight_bytes = u64::from(width) * u64::from(height) * u64::from(bpp);
        let unpadded = width.checked_mul(bpp).ok_or(RaviaStatus::InvalidArgument)?;
        let align = wgpu::COPY_BYTES_PER_ROW_ALIGNMENT;
        let padded_bytes_per_row = unpadded.div_ceil(align) * align;
        let readback_size = u64::from(padded_bytes_per_row) * u64::from(height);
        if tight_bytes > i32::MAX as u64 || readback_size > device.limits().max_buffer_size {
            return Err(RaviaStatus::InvalidArgument);
        }

        let render_texture = device.create_texture(&wgpu::TextureDescriptor {
            label: Some("ravia_headless_target"),
            size: wgpu::Extent3d {
                width,
                height,
                depth_or_array_layers: 1,
            },
            mip_level_count: 1,
            sample_count: 1,
            dimension: wgpu::TextureDimension::D2,
            format: target_format,
            usage: wgpu::TextureUsages::RENDER_ATTACHMENT | wgpu::TextureUsages::COPY_SRC,
            view_formats: &[],
        });
        let render_view = render_texture.create_view(&wgpu::TextureViewDescriptor::default());

        let readback_buffer = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("ravia_headless_readback"),
            size: readback_size,
            usage: wgpu::BufferUsages::COPY_DST | wgpu::BufferUsages::MAP_READ,
            mapped_at_creation: false,
        });

        Ok((
            padded_bytes_per_row,
            render_texture,
            render_view,
            readback_buffer,
        ))
    }

    /// Updates the theme palette UBO in O(1).
    pub fn set_theme(&mut self, palette: &ThemePalette) {
        self.renderer.set_theme(palette);
    }

    /// Updates the configured GPU image cache byte budget (`MaxImageCacheBytes`).
    pub fn set_image_cache_budget(&mut self, max_bytes: u64) {
        self.renderer.set_image_cache_budget(max_bytes);
    }

    /// Trims GPU image cache memory.
    pub fn trim_image_cache(
        &mut self,
        context_id: u64,
        images: &mut ImageStagingStore,
        aggressive: bool,
    ) {
        self.renderer
            .trim_image_cache(context_id, images, aggressive);
    }

    /// Detaches a context, freeing its cached GPU images and glyph atlas texture and reporting
    /// removed image handles into `images`'s eviction queue for live reattach recovery.
    pub fn detach_context(&mut self, context_id: u64, images: &mut ImageStagingStore) {
        self.renderer.detach_context(context_id, images);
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

    /// Immutable access to the underlying [`SharedRenderer`] (used by viewport FFI and tests).
    #[must_use]
    pub const fn renderer(&self) -> &SharedRenderer {
        &self.renderer
    }

    /// Mutable access to the underlying [`SharedRenderer`] (used by viewport FFI and tests).
    pub const fn renderer_mut(&mut self) -> &mut SharedRenderer {
        &mut self.renderer
    }

    /// Validates that `out_rgba` (when `Some`) has at least `width * height * 4` bytes.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::OutOfMemory`] when `out_rgba` is smaller than `width * height * 4`.
    pub const fn validate_readback_len(&self, out_rgba: Option<&[u8]>) -> Result<(), RaviaStatus> {
        if let Some(dst) = out_rgba {
            let required = (self.width as usize) * (self.height as usize) * 4;
            if dst.len() < required {
                return Err(RaviaStatus::OutOfMemory);
            }
        }
        Ok(())
    }

    /// Renders a solved [`PreparedRenderFrame`] into the offscreen `Rgba8Unorm` texture, and
    /// optionally copies pixels into `out_rgba`.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::OutOfMemory`] if `out_rgba` is too small, or GPU readback errors.
    pub fn render_rgba8(
        &mut self,
        inputs: PreparedRenderFrame<'_, '_, '_>,
        out_rgba: Option<&mut [u8]>,
    ) -> Result<RaviaRenderStats, RaviaStatus> {
        self.validate_readback_len(out_rgba.as_deref())?;
        self.renderer.prepare_frame(inputs, self.width, self.height);
        self.redraw_and_readback(out_rgba)
    }

    /// Updates the theme UBO in O(1), re-renders cached instances with zero relayout, and reads back `Rgba8Unorm`.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::CacheInvalidated`], [`RaviaStatus::OutOfMemory`], or [`RaviaStatus::RenderFailed`].
    pub fn set_theme_and_redraw_rgba8(
        &mut self,
        palette: &ThemePalette,
        out_rgba: Option<&mut [u8]>,
    ) -> Result<RaviaRenderStats, RaviaStatus> {
        self.validate_readback_len(out_rgba.as_deref())?;
        self.renderer.set_theme(palette);
        if self.renderer.is_cached_frame_invalidated() {
            return Err(RaviaStatus::CacheInvalidated);
        }
        self.redraw_and_readback(out_rgba)
    }

    fn wait_for_frame(&self) {
        let device = &self.renderer.device;
        // wgpu-hal 24's Metal wait sleeps for 1 ms between fence checks. macOS
        // can coalesce those sleeps for several ms, even on a sub-ms draw.
        // Check at shorter intervals for quick submissions, then fall back to
        // the blocking wait. Never return with this frame still in flight.
        #[cfg(target_os = "macos")]
        for _ in 0..32 {
            std::thread::sleep(std::time::Duration::from_micros(150));
            if device.poll(wgpu::Maintain::Poll).is_queue_empty() {
                return;
            }
        }
        device.poll(wgpu::Maintain::Wait);
    }

    fn redraw_and_readback(
        &mut self,
        out_rgba: Option<&mut [u8]>,
    ) -> Result<RaviaRenderStats, RaviaStatus> {
        let stats = self
            .renderer
            .render_to_view(&self.render_view, self.width, self.height);

        let Some(dst) = out_rgba else {
            self.wait_for_frame();
            return Ok(stats);
        };

        let required = (self.width as usize) * (self.height as usize) * 4;
        if dst.len() < required {
            return Err(RaviaStatus::OutOfMemory);
        }

        let mut encoder =
            self.renderer
                .device
                .create_command_encoder(&wgpu::CommandEncoderDescriptor {
                    label: Some("ravia_headless_copy"),
                });
        encoder.copy_texture_to_buffer(
            wgpu::TexelCopyTextureInfo {
                texture: &self.render_texture,
                mip_level: 0,
                origin: wgpu::Origin3d::ZERO,
                aspect: wgpu::TextureAspect::All,
            },
            wgpu::TexelCopyBufferInfo {
                buffer: &self.readback_buffer,
                layout: wgpu::TexelCopyBufferLayout {
                    offset: 0,
                    bytes_per_row: Some(self.padded_bytes_per_row),
                    rows_per_image: Some(self.height),
                },
            },
            wgpu::Extent3d {
                width: self.width,
                height: self.height,
                depth_or_array_layers: 1,
            },
        );
        self.renderer
            .queue
            .submit(std::iter::once(encoder.finish()));

        let slice = self.readback_buffer.slice(..);
        let (tx, rx) = std::sync::mpsc::channel();
        slice.map_async(wgpu::MapMode::Read, move |res| {
            let _ = tx.send(res);
        });
        self.renderer.device.poll(wgpu::Maintain::Wait);
        rx.recv()
            .map_err(|_| RaviaStatus::RenderFailed)?
            .map_err(|_| RaviaStatus::RenderFailed)?;

        let mapped = slice.get_mapped_range();
        let row_bytes = (self.width as usize) * 4;
        let stride = self.padded_bytes_per_row as usize;
        for row in 0..(self.height as usize) {
            let src_start = row * stride;
            let dst_start = row * row_bytes;
            dst[dst_start..dst_start + row_bytes]
                .copy_from_slice(&mapped[src_start..src_start + row_bytes]);
        }
        drop(mapped);
        self.readback_buffer.unmap();
        Ok(stats)
    }

    /// Renders an `Rgba16Float` headless frame and returns unclamped RGBA `f32` channels so HDR/EDR
    /// tests can verify pixel luminance `> 1.0` and SDR clamping `<= 1.0`.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::UnsupportedFormat`] on non-`Rgba16Float` renderers, or layout/GPU errors.
    #[cfg(any(test, feature = "test-support"))]
    pub fn render_rgba16f(
        &mut self,
        inputs: PreparedRenderFrame<'_, '_, '_>,
    ) -> Result<(Vec<f32>, RaviaRenderStats), RaviaStatus> {
        if self.target_format != wgpu::TextureFormat::Rgba16Float {
            return Err(RaviaStatus::UnsupportedFormat);
        }
        self.renderer.prepare_frame(inputs, self.width, self.height);
        let stats = self
            .renderer
            .render_to_view(&self.render_view, self.width, self.height);

        let mut encoder =
            self.renderer
                .device
                .create_command_encoder(&wgpu::CommandEncoderDescriptor {
                    label: Some("ravia_headless_edr_copy"),
                });
        encoder.copy_texture_to_buffer(
            wgpu::TexelCopyTextureInfo {
                texture: &self.render_texture,
                mip_level: 0,
                origin: wgpu::Origin3d::ZERO,
                aspect: wgpu::TextureAspect::All,
            },
            wgpu::TexelCopyBufferInfo {
                buffer: &self.readback_buffer,
                layout: wgpu::TexelCopyBufferLayout {
                    offset: 0,
                    bytes_per_row: Some(self.padded_bytes_per_row),
                    rows_per_image: Some(self.height),
                },
            },
            wgpu::Extent3d {
                width: self.width,
                height: self.height,
                depth_or_array_layers: 1,
            },
        );
        self.renderer
            .queue
            .submit(std::iter::once(encoder.finish()));

        let slice = self.readback_buffer.slice(..);
        let (tx, rx) = std::sync::mpsc::channel();
        slice.map_async(wgpu::MapMode::Read, move |res| {
            let _ = tx.send(res);
        });
        self.renderer.device.poll(wgpu::Maintain::Wait);
        rx.recv()
            .map_err(|_| RaviaStatus::RenderFailed)?
            .map_err(|_| RaviaStatus::RenderFailed)?;

        let mapped = slice.get_mapped_range();
        let stride = self.padded_bytes_per_row as usize;
        let row_bytes = (self.width as usize) * 8;
        let mut out = Vec::with_capacity((self.width as usize) * (self.height as usize) * 4);
        for row in 0..(self.height as usize) {
            let src_row = &mapped[row * stride..row * stride + row_bytes];
            for px in src_row.chunks_exact(8) {
                for ch in 0..4 {
                    let bits = u16::from_le_bytes([px[ch * 2], px[ch * 2 + 1]]);
                    out.push(super::surface::f16_to_f32(bits));
                }
            }
        }
        drop(mapped);
        self.readback_buffer.unmap();
        Ok((out, stats))
    }
}
