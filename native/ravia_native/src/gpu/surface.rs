//! Live native OS swapchain surface (`CAMetalLayer` on macOS/iOS, `ANativeWindow` on Android).

mod acquire;

// Private creation handshake with RaviaGpuSurface. Never pass window bits to adapter probes.
const WINDOW_ANDROID_TRANSLUCENT: u32 = 1 << 3;
const ATTEMPT_ANDROID_INHERIT: u32 = 1 << 2;

const fn split_window_flags(kind: u32, flags: u32, android: bool) -> (u32, bool) {
    if android
        && kind == SURFACE_KIND_ANDROID_NATIVE_WINDOW
        && flags & WINDOW_ANDROID_TRANSLUCENT != 0
    {
        (flags & !WINDOW_ANDROID_TRANSLUCENT, true)
    } else {
        (flags, false)
    }
}

fn uses_android_inherit(configured: bool, modes: &[wgpu::CompositeAlphaMode]) -> bool {
    configured && modes == [wgpu::CompositeAlphaMode::Inherit]
}

// Only the winning adapter may advertise the qualified Android window mode.
fn record_selected_alpha(
    outcome: &mut SelectionOutcome,
    configured: bool,
    modes: &[wgpu::CompositeAlphaMode],
) -> bool {
    let inherit = uses_android_inherit(configured, modes);
    if inherit {
        if let Some(attempt) = outcome.attempts[..outcome.recorded_count].last_mut() {
            attempt.flags |= ATTEMPT_ANDROID_INHERIT;
        }
    }
    inherit
}

fn window_alpha_mode(
    modes: &[wgpu::CompositeAlphaMode],
    enabled: bool,
    android_inherit: bool,
) -> Result<wgpu::CompositeAlphaMode, RaviaStatus> {
    if enabled && android_inherit {
        Ok(wgpu::CompositeAlphaMode::Inherit)
    } else {
        select_swapchain_alpha_mode(modes, enabled)
    }
}

#[cfg(target_os = "macos")]
use foreign_types::ForeignTypeRef;

use crate::abi::{
    RaviaImageCacheStats, RaviaRenderStats, RaviaStatus, RaviaSurfaceDesc, ThemePalette,
    ValidatedFramePacket, SURFACE_FLAG_ENABLE_EDR, SURFACE_KIND_ANDROID_NATIVE_WINDOW,
    SURFACE_KIND_CORE_ANIMATION_LAYER,
};
use crate::abi_m14::{
    validate_surface_adapter_flags, ADAPTER_ATTEMPT_FLAG_FALLBACK_ADAPTER,
    FAILURE_STAGE_DEVICE_CREATION, FAILURE_STAGE_SURFACE_CREATION, RENDERER_BACKEND_HARDWARE_GPU,
    RENDERER_BACKEND_SYSTEM_SOFTWARE_GPU, SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER,
};
use crate::layout::RaviaContext;

use super::adapter_select::{
    enumerate_wgpu_candidates, select_adapter_bounded, single_failure_outcome,
    AdapterCandidateMeta, SelectionOutcome, WGPU_DEVICE_TYPE_CPU, WGPU_DEVICE_TYPE_OTHER,
};
use super::pipeline::select_present_mode;
use super::SharedRenderer;

/// Selects the preferred non-sRGB swapchain texture format for the requested `SURFACE_FLAG_*` bits.
///
/// On Apple Metal (`target_vendor = "apple"`), prefers [`wgpu::TextureFormat::Rgba16Float`] when
/// [`SURFACE_FLAG_ENABLE_EDR`] is set and supported by the swapchain, otherwise falls back to
/// perceptual 8-bit `Bgra8Unorm` / `Rgba8Unorm`.
#[must_use]
pub fn select_surface_format_for_flags(
    formats: &[wgpu::TextureFormat],
    flags: u32,
) -> Option<wgpu::TextureFormat> {
    if cfg!(target_vendor = "apple")
        && (flags & SURFACE_FLAG_ENABLE_EDR) != 0
        && formats.contains(&wgpu::TextureFormat::Rgba16Float)
    {
        return Some(wgpu::TextureFormat::Rgba16Float);
    }
    if formats.contains(&wgpu::TextureFormat::Bgra8Unorm) {
        Some(wgpu::TextureFormat::Bgra8Unorm)
    } else if formats.contains(&wgpu::TextureFormat::Rgba8Unorm) {
        Some(wgpu::TextureFormat::Rgba8Unorm)
    } else {
        formats.first().copied()
    }
}

/// Selects the preferred non-sRGB SDR swapchain texture format (`flags = 0`).
#[cfg(test)]
#[must_use]
pub fn select_surface_format(formats: &[wgpu::TextureFormat]) -> Option<wgpu::TextureFormat> {
    select_surface_format_for_flags(formats, 0)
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
    android_inherit: bool,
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
    /// `ANativeWindow*` on Android) using bounded multi-adapter probing (`<= 8` attempts).
    ///
    /// # Safety
    /// `desc.native_handle_primary` must be a valid, live `CAMetalLayer*` (when `kind == 1`) or
    /// `ANativeWindow*` (when `kind == 2`) that outlives the returned [`RaviaSurface`].
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidArgument`], [`RaviaStatus::Unsupported`], or
    /// [`RaviaStatus::GpuInitFailed`] on failure.
    pub unsafe fn create(desc: &RaviaSurfaceDesc) -> Result<Self, RaviaStatus> {
        // SAFETY: Caller upholds handle validity/lifetime contract documented on `Self::create`.
        unsafe { Self::create_with_report(desc) }.0
    }

    pub(crate) const fn validate_window_flags(desc: &RaviaSurfaceDesc) -> Result<(), RaviaStatus> {
        let (flags, _) = split_window_flags(desc.kind, desc.flags, cfg!(target_os = "android"));
        validate_surface_adapter_flags(flags)
    }

    /// Creates a `wgpu` surface while recording bounded multi-adapter telemetry (`<= 8` probes).
    ///
    /// Validates adapter flags and surface descriptor fields before initializing `wgpu::Instance`.
    ///
    /// # Safety
    /// `desc.native_handle_primary` must be a valid, live `CAMetalLayer*` (when `kind == 1`) or
    /// `ANativeWindow*` (when `kind == 2`) that outlives the returned [`RaviaSurface`].
    #[allow(clippy::too_many_lines)]
    pub unsafe fn create_with_report(
        desc: &RaviaSurfaceDesc,
    ) -> (Result<Self, RaviaStatus>, SelectionOutcome) {
        let (adapter_flags, configured) =
            split_window_flags(desc.kind, desc.flags, cfg!(target_os = "android"));
        let desc = &RaviaSurfaceDesc {
            flags: adapter_flags,
            ..*desc
        };
        let force_sw = (desc.flags & SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER) != 0;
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

        if let Err(status) = validate_surface_adapter_flags(desc.flags) {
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

        let kind_supported = match desc.kind {
            SURFACE_KIND_CORE_ANIMATION_LAYER => {
                cfg!(any(target_os = "macos", target_os = "ios"))
            }
            SURFACE_KIND_ANDROID_NATIVE_WINDOW => cfg!(target_os = "android"),
            _ => false,
        };
        if !kind_supported
            || desc.native_handle_primary.is_null()
            || desc.physical_width == 0
            || desc.physical_height == 0
        {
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

        // SAFETY: Caller upholds handle validity/lifetime contract documented on `Self::create_with_report`.
        let surface = match unsafe { create_wgpu_surface(&instance, desc) } {
            Ok(s) => s,
            Err(status) => {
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
        };

        let (candidates, surface_rejected_all) =
            enumerate_wgpu_candidates(&instance, backends, Some(&surface), desc.flags);
        let metas: Vec<AdapterCandidateMeta> = candidates.iter().map(|(_, m)| *m).collect();

        let (selected, mut outcome) = select_adapter_bounded(
            &metas,
            desc.flags,
            surface_rejected_all,
            |cand_idx, _meta| {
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
                    "ravia_surface_device",
                    optional_features,
                    required_limits,
                )
                .map_err(|status| (FAILURE_STAGE_DEVICE_CREATION, status))?;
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
                .map_err(|_| (FAILURE_STAGE_DEVICE_CREATION, RaviaStatus::GpuInitFailed))?;

                let max_texture_dim = device.limits().max_texture_dimension_2d;
                let caps = surface.get_capabilities(adapter);
                let Some(format) = select_surface_format_for_flags(&caps.formats, desc.flags)
                else {
                    drop(queue);
                    drop(device);
                    return Err((FAILURE_STAGE_SURFACE_CREATION, RaviaStatus::GpuInitFailed));
                };

                let present_mode = select_present_mode(&caps.present_modes, desc.present_mode);
                let initial_alpha = if caps.alpha_modes.contains(&wgpu::CompositeAlphaMode::Opaque)
                {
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
                #[cfg(target_os = "macos")]
                if format == wgpu::TextureFormat::Rgba16Float
                    && desc.kind == SURFACE_KIND_CORE_ANIMATION_LAYER
                {
                    // SAFETY: Caller guarantees `native_handle_primary` is a valid live `CAMetalLayer*`.
                    let layer = unsafe {
                        metal::MetalLayerRef::from_ptr(desc.native_handle_primary.cast())
                    };
                    layer.set_wants_extended_dynamic_range_content(true);
                }

                let msaa4_supported = super::viewport_alloc::probe_msaa4_support(adapter);
                let renderer = SharedRenderer::new(device, queue, format, msaa4_supported);
                Ok((
                    config,
                    caps.present_modes,
                    caps.alpha_modes,
                    max_texture_dim,
                    renderer,
                ))
            },
        );

        let result = selected.map(
            |(
                config,
                supported_present_modes,
                supported_alpha_modes,
                max_texture_dim,
                renderer,
            )| {
                let android_inherit =
                    record_selected_alpha(&mut outcome, configured, &supported_alpha_modes);
                Self {
                    android_inherit,
                    surface,
                    config,
                    supported_present_modes,
                    supported_alpha_modes,
                    transparent_swapchain: false,
                    max_texture_dim,
                    capture_target: None,
                    renderer,
                }
            },
        );
        crate::native_heap::release_after_compile();
        (result, outcome)
    }

    /// Clones the surface's `Arc`-backed `wgpu::Device` and `wgpu::Queue` for shared-device
    /// offscreen rendering without creating a second GPU device.
    #[must_use]
    pub fn clone_device_and_queue(&self) -> (wgpu::Device, wgpu::Queue) {
        (self.renderer.device.clone(), self.renderer.queue.clone())
    }

    /// Returns `true` when this swapchain is actively configured with `Rgba16Float` (Apple EDR).
    #[must_use]
    pub fn is_edr_active(&self) -> bool {
        self.config.format == wgpu::TextureFormat::Rgba16Float
    }

    /// Dynamically toggles transparent swapchain compositing for `<NativeHost>` / DRM underlays.
    ///
    /// On Apple Metal (`wgpu-hal 24.0.4`), selects `PostMultiplied` (the mode that sets
    /// `CAMetalLayer.opaque = NO` while `CoreAnimation` still composites premultiplied).
    /// Android prefers `PreMultiplied`. Qualified translucent windows may expose only `Inherit`.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::UnsupportedFormat`] if the platform swapchain does not support the
    /// required transparent alpha mode.
    pub fn set_transparent_swapchain(&mut self, enabled: bool) -> Result<(), RaviaStatus> {
        if self.transparent_swapchain == enabled {
            return Ok(());
        }
        let target_mode =
            window_alpha_mode(&self.supported_alpha_modes, enabled, self.android_inherit)?;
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
        if aggressive {
            crate::native_heap::release_free_pages();
        }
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
    /// Returns [`RaviaStatus::SurfaceTimeout`], [`RaviaStatus::SurfaceLost`] or
    /// [`RaviaStatus::RenderFailed`] if swapchain acquisition fails.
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
    /// Returns [`RaviaStatus::CacheInvalidated`], [`RaviaStatus::SurfaceTimeout`],
    /// [`RaviaStatus::SurfaceLost`], or
    /// [`RaviaStatus::RenderFailed`] on error.
    pub fn redraw_cached(&mut self) -> Result<RaviaRenderStats, RaviaStatus> {
        if self.renderer.is_cached_frame_invalidated() {
            return Err(RaviaStatus::CacheInvalidated);
        }
        let output = acquire::acquire(
            || self.surface.get_current_texture(),
            || self.surface.configure(&self.renderer.device, &self.config),
        )?;

        let view = output
            .texture
            .create_view(&wgpu::TextureViewDescriptor::default());
        let stats = self
            .renderer
            .render_to_view(&view, self.config.width, self.config.height);
        output.present();
        crate::native_heap::release_after_compile();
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

        let capture_fmt = classify_capture_format(self.config.format)?;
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
        self.ensure_capture_target(width, height, format, capture_fmt)?;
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
            capture_fmt,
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
        capture_fmt: CapturePixelFormat,
    ) -> Result<(), RaviaStatus> {
        let needs_recreate = self
            .capture_target
            .as_ref()
            .is_none_or(|t| t.width != width || t.height != height || t.format != format);
        if !needs_recreate {
            return Ok(());
        }

        let bpp = capture_fmt.bytes_per_pixel();
        let unpadded = width.checked_mul(bpp).ok_or(RaviaStatus::InvalidArgument)?;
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

/// Supported pixel readback formats for [`RaviaSurface::capture_rgba8`].
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub enum CapturePixelFormat {
    /// 4-byte `RGBA8` layout (direct copy).
    Rgba8,
    /// 4-byte `BGRA8` layout (requires `R <-> B` channel swizzle).
    Bgra8,
    /// 8-byte `RGBA16F` EDR layout (IEEE-754 `f16` channels clamped to `[0, 255]`).
    Rgba16Float,
}

impl CapturePixelFormat {
    /// Returns the number of bytes per pixel in the source GPU readback buffer.
    #[must_use]
    pub const fn bytes_per_pixel(self) -> u32 {
        match self {
            Self::Rgba8 | Self::Bgra8 => 4,
            Self::Rgba16Float => 8,
        }
    }
}

/// Classifies `format` into its [`CapturePixelFormat`] readback strategy, or returns
/// [`RaviaStatus::UnsupportedFormat`] for unsupported swapchain formats.
///
/// # Errors
/// Returns [`RaviaStatus::UnsupportedFormat`] for unsupported swapchain formats.
pub const fn classify_capture_format(
    format: wgpu::TextureFormat,
) -> Result<CapturePixelFormat, RaviaStatus> {
    match format {
        wgpu::TextureFormat::Bgra8Unorm | wgpu::TextureFormat::Bgra8UnormSrgb => {
            Ok(CapturePixelFormat::Bgra8)
        }
        wgpu::TextureFormat::Rgba8Unorm | wgpu::TextureFormat::Rgba8UnormSrgb => {
            Ok(CapturePixelFormat::Rgba8)
        }
        wgpu::TextureFormat::Rgba16Float => Ok(CapturePixelFormat::Rgba16Float),
        _ => Err(RaviaStatus::UnsupportedFormat),
    }
}

/// Decodes a single IEEE-754 binary16 (`f16`) bit pattern to `f32`.
#[must_use]
pub(super) fn f16_to_f32(bits: u16) -> f32 {
    let sign = u32::from(bits >> 15) << 31;
    let exp = u32::from((bits >> 10) & 0x1F);
    let mant = u32::from(bits & 0x03FF);
    if exp == 0 {
        if mant == 0 {
            return f32::from_bits(sign);
        }
        let shift = mant.leading_zeros() - 21;
        let norm_mant = (mant << shift) & 0x03FF;
        let f32_exp = (127 - 14 - shift) << 23;
        return f32::from_bits(sign | f32_exp | (norm_mant << 13));
    }
    if exp == 31 {
        let f32_mant = if mant == 0 {
            0
        } else {
            (mant << 13) | 0x0040_0000
        };
        return f32::from_bits(sign | 0x7F80_0000 | f32_mant);
    }
    let f32_exp = (exp + (127 - 15)) << 23;
    f32::from_bits(sign | f32_exp | (mant << 13))
}

#[inline]
fn f16_to_clamped_u8(bits: u16) -> u8 {
    let v = f16_to_f32(bits);
    if !v.is_finite() || v <= 0.0 {
        0
    } else if v >= 1.0 {
        255
    } else {
        v.mul_add(255.0, 0.5) as u8
    }
}

/// Copies `height` rows from `mapped` (with row stride `padded_bytes_per_row`) into tightly packed
/// `RGBA8` `dst`, handling `BGRA8` swizzling and `Rgba16Float` clamped `[0, 255]` conversion.
pub fn copy_capture_rows_to_rgba8(
    mapped: &[u8],
    dst: &mut [u8],
    width: u32,
    height: u32,
    padded_bytes_per_row: u32,
    format: CapturePixelFormat,
) {
    let dst_row_bytes = (width as usize) * 4;
    let src_row_bytes = (width as usize) * (format.bytes_per_pixel() as usize);
    let stride = padded_bytes_per_row as usize;
    for row in 0..(height as usize) {
        let src_start = row * stride;
        let dst_start = row * dst_row_bytes;
        let src_row = &mapped[src_start..src_start + src_row_bytes];
        let dst_row = &mut dst[dst_start..dst_start + dst_row_bytes];
        match format {
            CapturePixelFormat::Bgra8 => {
                for (src_px, dst_px) in src_row.chunks_exact(4).zip(dst_row.chunks_exact_mut(4)) {
                    dst_px[0] = src_px[2];
                    dst_px[1] = src_px[1];
                    dst_px[2] = src_px[0];
                    dst_px[3] = src_px[3];
                }
            }
            CapturePixelFormat::Rgba8 => {
                dst_row.copy_from_slice(src_row);
            }
            CapturePixelFormat::Rgba16Float => {
                for (src_px, dst_px) in src_row.chunks_exact(8).zip(dst_row.chunks_exact_mut(4)) {
                    for ch in 0..4 {
                        let bits = u16::from_le_bytes([src_px[ch * 2], src_px[ch * 2 + 1]]);
                        dst_px[ch] = f16_to_clamped_u8(bits);
                    }
                }
            }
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

#[cfg(test)]
mod android_tests {
    use super::*;
    use wgpu::CompositeAlphaMode::{Inherit, Opaque, PostMultiplied, PreMultiplied};

    #[test]
    fn private_window_bit_never_relaxes_adapter_validation() {
        let bit = WINDOW_ANDROID_TRANSLUCENT;
        let kind = SURFACE_KIND_ANDROID_NATIVE_WINDOW;
        assert!(validate_surface_adapter_flags(bit).is_err());
        for (k, android) in [(kind, false), (SURFACE_KIND_CORE_ANIMATION_LAYER, true)] {
            assert_eq!(split_window_flags(k, bit, android), (bit, false));
        }
        assert_eq!(split_window_flags(kind, 0, true), (0, false));
        assert_eq!(
            split_window_flags(kind, bit | SURFACE_FLAG_ENABLE_EDR, true),
            (SURFACE_FLAG_ENABLE_EDR, true)
        );
        let (bad, _) = split_window_flags(kind, bit | (1 << 31), true);
        assert!(validate_surface_adapter_flags(bad).is_err());
    }

    #[test]
    fn only_winning_attempt_records_inherit_and_enables_transparency() {
        let mut outcome = SelectionOutcome {
            recorded_count: 2,
            ..SelectionOutcome::default()
        };
        let success = crate::abi_m14::ADAPTER_ATTEMPT_FLAG_SUCCEEDED;
        outcome.attempts[1].flags = success;
        assert!(!record_selected_alpha(&mut outcome, false, &[Inherit]));
        assert!(!record_selected_alpha(&mut outcome, true, &[Opaque]));
        assert_eq!(outcome.attempts[1].flags, success);
        assert!(record_selected_alpha(&mut outcome, true, &[Inherit]));
        assert_eq!(outcome.attempts[0].flags, 0);
        assert_eq!(outcome.attempts[1].flags, success | ATTEMPT_ANDROID_INHERIT);
        assert_eq!(outcome.attempts[2].flags, 0);
        assert_eq!(window_alpha_mode(&[Inherit], true, true), Ok(Inherit));
        assert_eq!(window_alpha_mode(&[Inherit], false, true), Ok(Inherit));
        assert_eq!(
            window_alpha_mode(&[Inherit], true, false),
            Err(RaviaStatus::UnsupportedFormat)
        );
    }

    #[test]
    fn only_qualified_singleton_inherits() {
        assert!(uses_android_inherit(true, &[Inherit]));
        assert!(!uses_android_inherit(false, &[Inherit]));
        for modes in [
            &[][..],
            &[Opaque],
            &[PreMultiplied, Inherit],
            &[Inherit, PostMultiplied],
            &[Inherit, Opaque],
        ] {
            assert!(!uses_android_inherit(true, modes));
        }
        assert_eq!(select_swapchain_alpha_mode(&[Inherit], false), Ok(Inherit));
        assert_eq!(
            select_swapchain_alpha_mode(&[Inherit], true),
            Err(RaviaStatus::UnsupportedFormat)
        );
    }
}
