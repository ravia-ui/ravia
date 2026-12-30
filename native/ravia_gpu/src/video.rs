//! Bounded generational `<Video>` registry for single-pass `NV12`/`P010` GPU textures.
//!
//! Manages per-video YUV uniform parameters, VRAM budgets, mobile background purges,
//! and safe GPU retirement for Apple zero-copy `CVPixelBuffer` frames.

use std::mem::size_of;

use ravia_frame::abi::RaviaStatus;
use ravia_frame::abi_video::{
    RaviaVideoFrameMeta, RaviaVideoHandle, RaviaVideoStats, VIDEO_COLOR_RANGE_AUTO,
    VIDEO_COLOR_RANGE_FULL, VIDEO_COLOR_RANGE_LIMITED, VIDEO_COLOR_SPACE_AUTO,
    VIDEO_COLOR_SPACE_BT2020, VIDEO_COLOR_SPACE_BT601, VIDEO_COLOR_SPACE_BT709,
    VIDEO_FRAME_FLAG_FLIP_Y, VIDEO_PIXEL_FORMAT_NV12, VIDEO_PIXEL_FORMAT_P010, VIDEO_TRANSFER_AUTO,
    VIDEO_TRANSFER_HLG, VIDEO_TRANSFER_PQ_HDR10, VIDEO_TRANSFER_SDR,
};

#[cfg(target_vendor = "apple")]
use super::video_metal::{AppleMetalVideoCache, MetalFrameBacking};

/// Default desktop video VRAM budget (`64 MiB`).
pub const DEFAULT_VIDEO_BUDGET_BYTES: u64 = 64 * 1024 * 1024;

/// Minimum configurable video VRAM budget (`4 KiB`).
const MIN_VIDEO_BUDGET_BYTES: u64 = 4 * 1024;

/// Per-video WGSL uniform (`80` bytes, 16-byte aligned) matching `VideoYuvUniform` in `video_yuv.wgsl`.
#[repr(C)]
#[derive(Copy, Clone, Debug, bytemuck::Pod, bytemuck::Zeroable)]
pub struct VideoYuvUniform {
    yuv_matrix_r: [f32; 4],
    yuv_matrix_g: [f32; 4],
    yuv_matrix_b: [f32; 4],
    range_params: [f32; 4],
    clamp_and_transfer: [f32; 4],
}

impl VideoYuvUniform {
    /// Builds color-matrix, range-normalization, active UV-clamp, and HDR transfer parameters.
    #[must_use]
    pub fn from_meta(
        meta: RaviaVideoFrameMeta,
        tex_width: u32,
        tex_height: u32,
        effective_16bit: bool,
    ) -> Self {
        let color_space = match meta.color_space {
            VIDEO_COLOR_SPACE_BT601 => VIDEO_COLOR_SPACE_BT601,
            VIDEO_COLOR_SPACE_BT709 => VIDEO_COLOR_SPACE_BT709,
            VIDEO_COLOR_SPACE_BT2020 => VIDEO_COLOR_SPACE_BT2020,
            _ => {
                if meta.height >= 720 {
                    VIDEO_COLOR_SPACE_BT709
                } else {
                    VIDEO_COLOR_SPACE_BT601
                }
            }
        };
        let color_range = match meta.color_range {
            VIDEO_COLOR_RANGE_FULL => VIDEO_COLOR_RANGE_FULL,
            _ => VIDEO_COLOR_RANGE_LIMITED,
        };
        let transfer_mode = match meta.transfer_fn {
            VIDEO_TRANSFER_PQ_HDR10 => 1.0_f32,
            VIDEO_TRANSFER_HLG => 2.0_f32,
            _ => 0.0_f32,
        };

        let (mat_r, mat_g, mat_b, is_bt2020) = match color_space {
            VIDEO_COLOR_SPACE_BT601 => (
                [0.0, 1.402, 0.0, 0.0],
                [-0.344_136, -0.714_136, 0.0, 0.0],
                [1.772, 0.0, 0.0, 0.0],
                0.0_f32,
            ),
            VIDEO_COLOR_SPACE_BT2020 => (
                [0.0, 1.474_6, 0.0, 0.0],
                [-0.164_553, -0.571_353, 0.0, 0.0],
                [1.881_4, 0.0, 0.0, 0.0],
                1.0_f32,
            ),
            _ => (
                [0.0, 1.574_8, 0.0, 0.0],
                [-0.187_324, -0.468_124, 0.0, 0.0],
                [1.855_6, 0.0, 0.0, 0.0],
                0.0_f32,
            ),
        };

        let range_params = if effective_16bit {
            // P010 stores 10-bit values in the upper 10 bits of each 16-bit lane (<< 6).
            if color_range == VIDEO_COLOR_RANGE_FULL {
                [
                    0.0_f32,
                    65535.0 / 65472.0,
                    32768.0 / 65535.0,
                    65535.0 / 65472.0,
                ]
            } else {
                [
                    4096.0 / 65535.0,
                    65535.0 / 56064.0,
                    32768.0 / 65535.0,
                    65535.0 / 57344.0,
                ]
            }
        } else if color_range == VIDEO_COLOR_RANGE_FULL {
            [0.0_f32, 1.0_f32, 128.0 / 255.0, 1.0_f32]
        } else {
            [16.0 / 255.0, 255.0 / 219.0, 128.0 / 255.0, 255.0 / 224.0]
        };

        let denom_w = tex_width.max(1) as f32;
        let denom_h = tex_height.max(1) as f32;
        let uv_max_u = ((meta.width as f32 - 0.5) / denom_w).clamp(0.0, 1.0);
        let uv_max_v = ((meta.height as f32 - 0.5) / denom_h).clamp(0.0, 1.0);

        Self {
            yuv_matrix_r: mat_r,
            yuv_matrix_g: mat_g,
            yuv_matrix_b: mat_b,
            range_params,
            clamp_and_transfer: [uv_max_u, uv_max_v, transfer_mode, is_bt2020],
        }
    }
}

/// Resolved video surface metadata used by `SharedRenderer` during single-pass YUV compositing.
pub struct ResolvedVideo<'a> {
    /// `@group(1)` bind group referencing `y_plane`, `uv_plane`, and `VideoYuvUniform`.
    pub bind_group: &'a wgpu::BindGroup,
    /// Coded display width in pixels.
    pub coded_width: u32,
    /// Coded display height in pixels.
    pub coded_height: u32,
    /// `true` when vertical UVs should be inverted (`v0 = 1.0, v1 = 0.0`).
    pub flip_y: bool,
}

#[derive(Copy, Clone, Debug, Eq, PartialEq)]
enum VideoBackingKind {
    None,
    Planar8Bit,
    Planar16Bit,
    #[cfg(target_vendor = "apple")]
    AppleMetalZeroCopy,
}

struct VideoSlot {
    active: bool,
    generation: u32,
    backing_kind: VideoBackingKind,
    coded_width: u32,
    coded_height: u32,
    tex_width: u32,
    tex_height: u32,
    flip_y: bool,
    byte_size: u64,
    y_texture: Option<wgpu::Texture>,
    uv_texture: Option<wgpu::Texture>,
    uniform_buffer: Option<wgpu::Buffer>,
    bind_group: Option<wgpu::BindGroup>,
    #[cfg(target_vendor = "apple")]
    metal_backing: Option<MetalFrameBacking>,
}

impl VideoSlot {
    const fn empty(generation: u32) -> Self {
        Self {
            active: false,
            generation,
            backing_kind: VideoBackingKind::None,
            coded_width: 0,
            coded_height: 0,
            tex_width: 0,
            tex_height: 0,
            flip_y: false,
            byte_size: 0,
            y_texture: None,
            uv_texture: None,
            uniform_buffer: None,
            bind_group: None,
            #[cfg(target_vendor = "apple")]
            metal_backing: None,
        }
    }
}

/// Bounded generational registry of single-pass `<Video>` YUV surfaces owned by [`super::SharedRenderer`].
pub struct VideoRegistry {
    budget_bytes: u64,
    resident_bytes: u64,
    max_texture_dim: u32,
    supports_16bit_norm: bool,
    slots: Vec<VideoSlot>,
    active_count: u32,
    resident_frame_count: u32,
    zero_copy_import_count: u32,
    p010_fallback_y: Vec<u8>,
    p010_fallback_uv: Vec<u8>,
    #[cfg(target_vendor = "apple")]
    apple_cache: AppleMetalVideoCache,
}

impl VideoRegistry {
    /// Creates an empty video registry with default `64 MiB` VRAM budget.
    #[must_use]
    pub fn new(device: &wgpu::Device) -> Self {
        Self {
            budget_bytes: DEFAULT_VIDEO_BUDGET_BYTES,
            resident_bytes: 0,
            max_texture_dim: device.limits().max_texture_dimension_2d,
            supports_16bit_norm: device
                .features()
                .contains(wgpu::Features::TEXTURE_FORMAT_16BIT_NORM),
            slots: Vec::new(),
            active_count: 0,
            resident_frame_count: 0,
            zero_copy_import_count: 0,
            p010_fallback_y: Vec::new(),
            p010_fallback_uv: Vec::new(),
            #[cfg(target_vendor = "apple")]
            apple_cache: AppleMetalVideoCache::new(),
        }
    }

    /// Updates the configured video VRAM byte budget (`MaxVideoBytes`).
    pub fn set_budget_bytes(&mut self, max_bytes: u64) {
        self.budget_bytes = max_bytes.max(MIN_VIDEO_BUDGET_BYTES);
    }

    /// Returns current video registry telemetry.
    #[must_use]
    pub const fn stats(&self) -> RaviaVideoStats {
        RaviaVideoStats {
            resident_bytes: self.resident_bytes,
            budget_bytes: self.budget_bytes,
            active_video_count: self.active_count,
            resident_frame_count: self.resident_frame_count,
            zero_copy_import_count: self.zero_copy_import_count,
            supports_16bit_norm: self.supports_16bit_norm as u32,
        }
    }

    /// Registers a new logical `<Video>` handle (`0` GPU bytes allocated until first frame arrives).
    ///
    /// # Errors
    /// Returns [`RaviaStatus::OutOfMemory`] if slot IDs overflow `u32`.
    pub fn create_video(&mut self) -> Result<RaviaVideoHandle, RaviaStatus> {
        for (idx, slot) in self.slots.iter_mut().enumerate() {
            if !slot.active {
                slot.active = true;
                slot.generation = slot.generation.wrapping_add(1).max(1);
                slot.backing_kind = VideoBackingKind::None;
                slot.coded_width = 0;
                slot.coded_height = 0;
                slot.tex_width = 0;
                slot.tex_height = 0;
                slot.flip_y = false;
                slot.byte_size = 0;
                self.active_count += 1;
                return Ok(RaviaVideoHandle {
                    id: (idx as u32) + 1,
                    generation: slot.generation,
                });
            }
        }

        let id = u32::try_from(self.slots.len() + 1).map_err(|_| RaviaStatus::OutOfMemory)?;
        let mut slot = VideoSlot::empty(1);
        slot.active = true;
        self.slots.push(slot);
        self.active_count += 1;
        Ok(RaviaVideoHandle { id, generation: 1 })
    }

    /// Submits a CPU / direct-buffer semi-planar `NV12` or `P010` frame into `handle`.
    /// Sets `*invalidated = true` on empty↔populated or `(coded_width, coded_height, flip_y)` changes.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`], [`RaviaStatus::InvalidArgument`], or
    /// [`RaviaStatus::BudgetExceeded`].
    #[allow(clippy::too_many_arguments, clippy::too_many_lines)]
    pub fn submit_yuv_planes(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        video_layout: &wgpu::BindGroupLayout,
        handle: RaviaVideoHandle,
        meta: RaviaVideoFrameMeta,
        y_data: &[u8],
        uv_data: &[u8],
        y_stride_bytes: u32,
        uv_stride_bytes: u32,
        invalidated: &mut bool,
    ) -> Result<(), RaviaStatus> {
        validate_frame_meta(meta, self.max_texture_dim)?;
        let idx = self.validate_index(handle)?;

        let is_p010 = meta.pixel_format == VIDEO_PIXEL_FORMAT_P010;
        let bpc = if is_p010 { 2_usize } else { 1_usize };
        let w = meta.width as usize;
        let h = meta.height as usize;
        let uv_w = w.div_ceil(2);
        let uv_h = h.div_ceil(2);
        let min_y_row = w.checked_mul(bpc).ok_or(RaviaStatus::InvalidArgument)?;
        let min_uv_row = uv_w
            .checked_mul(2 * bpc)
            .ok_or(RaviaStatus::InvalidArgument)?;
        if (y_stride_bytes as usize) < min_y_row || (uv_stride_bytes as usize) < min_uv_row {
            return Err(RaviaStatus::InvalidArgument);
        }

        let required_y = checked_plane_bytes(y_stride_bytes as usize, min_y_row, h)?;
        let required_uv = checked_plane_bytes(uv_stride_bytes as usize, min_uv_row, uv_h)?;
        if y_data.len() < required_y || uv_data.len() < required_uv {
            return Err(RaviaStatus::InvalidArgument);
        }

        let effective_16bit = is_p010 && self.supports_16bit_norm;
        let target_kind = if effective_16bit {
            VideoBackingKind::Planar16Bit
        } else {
            VideoBackingKind::Planar8Bit
        };
        let target_bpc = if effective_16bit { 2_u64 } else { 1_u64 };
        let new_bytes =
            (w as u64) * (h as u64) * target_bpc + (uv_w as u64) * (uv_h as u64) * (2 * target_bpc);

        let old_bytes = self.slots[idx].byte_size;
        let was_empty = self.slots[idx].bind_group.is_none();
        let old_coded = (self.slots[idx].coded_width, self.slots[idx].coded_height);
        let old_flip = self.slots[idx].flip_y;
        let can_reuse = self.slots[idx].backing_kind == target_kind
            && self.slots[idx].tex_width == meta.width
            && self.slots[idx].tex_height == meta.height
            && self.slots[idx].y_texture.is_some()
            && self.slots[idx].uv_texture.is_some()
            && self.slots[idx].uniform_buffer.is_some()
            && self.slots[idx].bind_group.is_some();

        if !can_reuse {
            let projected = self
                .resident_bytes
                .saturating_sub(old_bytes)
                .checked_add(new_bytes)
                .ok_or(RaviaStatus::BudgetExceeded)?;
            if projected > self.budget_bytes {
                return Err(RaviaStatus::BudgetExceeded);
            }

            let (y_fmt, uv_fmt) = if effective_16bit {
                (
                    wgpu::TextureFormat::R16Unorm,
                    wgpu::TextureFormat::Rg16Unorm,
                )
            } else {
                (wgpu::TextureFormat::R8Unorm, wgpu::TextureFormat::Rg8Unorm)
            };

            let y_tex =
                create_planar_texture(device, "ravia_video_y", meta.width, meta.height, y_fmt);
            let uv_tex =
                create_planar_texture(device, "ravia_video_uv", uv_w as u32, uv_h as u32, uv_fmt);
            let uniform_buf = device.create_buffer(&wgpu::BufferDescriptor {
                label: Some("ravia_video_yuv_ubo"),
                size: size_of::<VideoYuvUniform>() as wgpu::BufferAddress,
                usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
                mapped_at_creation: false,
            });
            let bind_group =
                create_video_bind_group(device, video_layout, &y_tex, &uv_tex, &uniform_buf);

            self.release_slot_gpu_resources(idx, queue);
            let slot = &mut self.slots[idx];
            slot.backing_kind = target_kind;
            slot.tex_width = meta.width;
            slot.tex_height = meta.height;
            slot.byte_size = new_bytes;
            slot.y_texture = Some(y_tex);
            slot.uv_texture = Some(uv_tex);
            slot.uniform_buffer = Some(uniform_buf);
            slot.bind_group = Some(bind_group);
            self.resident_bytes = self.resident_bytes.saturating_add(new_bytes);
            self.resident_frame_count += 1;
        }

        // Upload Y and UV planes into the resident GPU textures.
        let (upload_y, upload_y_stride, upload_uv, upload_uv_stride) =
            if is_p010 && !effective_16bit {
                downshift_p010_to_nv12(
                    y_data,
                    uv_data,
                    w,
                    h,
                    uv_w,
                    uv_h,
                    y_stride_bytes as usize,
                    uv_stride_bytes as usize,
                    &mut self.p010_fallback_y,
                    &mut self.p010_fallback_uv,
                );
                (
                    self.p010_fallback_y.as_slice(),
                    w as u32,
                    self.p010_fallback_uv.as_slice(),
                    (uv_w * 2) as u32,
                )
            } else {
                (y_data, y_stride_bytes, uv_data, uv_stride_bytes)
            };

        let slot = &mut self.slots[idx];
        if let (Some(y_tex), Some(uv_tex), Some(ubo)) = (
            slot.y_texture.as_ref(),
            slot.uv_texture.as_ref(),
            slot.uniform_buffer.as_ref(),
        ) {
            queue.write_texture(
                y_tex.as_image_copy(),
                upload_y,
                wgpu::TexelCopyBufferLayout {
                    offset: 0,
                    bytes_per_row: Some(upload_y_stride),
                    rows_per_image: Some(meta.height),
                },
                wgpu::Extent3d {
                    width: meta.width,
                    height: meta.height,
                    depth_or_array_layers: 1,
                },
            );
            queue.write_texture(
                uv_tex.as_image_copy(),
                upload_uv,
                wgpu::TexelCopyBufferLayout {
                    offset: 0,
                    bytes_per_row: Some(upload_uv_stride),
                    rows_per_image: Some(uv_h as u32),
                },
                wgpu::Extent3d {
                    width: uv_w as u32,
                    height: uv_h as u32,
                    depth_or_array_layers: 1,
                },
            );
            let uniform =
                VideoYuvUniform::from_meta(meta, slot.tex_width, slot.tex_height, effective_16bit);
            queue.write_buffer(ubo, 0, bytemuck::bytes_of(&uniform));
        }

        let new_flip = (meta.flags & VIDEO_FRAME_FLAG_FLIP_Y) != 0;
        slot.coded_width = meta.width;
        slot.coded_height = meta.height;
        slot.flip_y = new_flip;

        if was_empty || old_coded != (meta.width, meta.height) || old_flip != new_flip || !can_reuse
        {
            *invalidated = true;
        }
        Ok(())
    }

    /// Imports an Apple `CVPixelBufferRef` (`NV12`/`P010`) zero-copy via `CVMetalTextureCache`
    /// into `handle` (returns [`RaviaStatus::UnsupportedFormat`] on non-Apple targets).
    ///
    /// # Safety
    /// On Apple targets, `pixel_buffer` must be a valid `CVPixelBufferRef` for the duration of this call.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`], [`RaviaStatus::NullPointer`],
    /// [`RaviaStatus::UnsupportedFormat`], [`RaviaStatus::BudgetExceeded`], or GPU failure.
    #[cfg(target_vendor = "apple")]
    #[allow(clippy::too_many_arguments)]
    pub unsafe fn import_apple_pixel_buffer(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        video_layout: &wgpu::BindGroupLayout,
        handle: RaviaVideoHandle,
        pixel_buffer: *const std::ffi::c_void,
        override_meta: Option<RaviaVideoFrameMeta>,
        invalidated: &mut bool,
    ) -> Result<(), RaviaStatus> {
        let idx = self.validate_index(handle)?;
        // SAFETY: Caller upholds `pixel_buffer` validity contract.
        let imported = unsafe {
            self.apple_cache.import_pixel_buffer(
                device,
                pixel_buffer,
                override_meta,
                self.supports_16bit_norm,
            )?
        };

        let old_bytes = self.slots[idx].byte_size;
        let projected = self
            .resident_bytes
            .saturating_sub(old_bytes)
            .checked_add(imported.byte_size)
            .ok_or(RaviaStatus::BudgetExceeded)?;
        if projected > self.budget_bytes {
            return Err(RaviaStatus::BudgetExceeded);
        }

        let was_empty = self.slots[idx].bind_group.is_none();
        let old_coded = (self.slots[idx].coded_width, self.slots[idx].coded_height);
        let old_flip = self.slots[idx].flip_y;

        let effective_16bit = imported.resolved_meta.pixel_format == VIDEO_PIXEL_FORMAT_P010;
        let uniform = VideoYuvUniform::from_meta(
            imported.resolved_meta,
            imported.tex_width,
            imported.tex_height,
            effective_16bit,
        );

        let ubo = self.slots[idx].uniform_buffer.take().unwrap_or_else(|| {
            device.create_buffer(&wgpu::BufferDescriptor {
                label: Some("ravia_video_yuv_ubo"),
                size: size_of::<VideoYuvUniform>() as wgpu::BufferAddress,
                usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
                mapped_at_creation: false,
            })
        });
        queue.write_buffer(&ubo, 0, bytemuck::bytes_of(&uniform));
        let bind_group = create_video_bind_group(
            device,
            video_layout,
            &imported.y_texture,
            &imported.uv_texture,
            &ubo,
        );

        self.release_slot_gpu_resources(idx, queue);
        let slot = &mut self.slots[idx];
        slot.backing_kind = VideoBackingKind::AppleMetalZeroCopy;
        slot.coded_width = imported.resolved_meta.width;
        slot.coded_height = imported.resolved_meta.height;
        slot.tex_width = imported.tex_width;
        slot.tex_height = imported.tex_height;
        slot.flip_y = (imported.resolved_meta.flags & VIDEO_FRAME_FLAG_FLIP_Y) != 0;
        slot.byte_size = imported.byte_size;
        slot.y_texture = Some(imported.y_texture);
        slot.uv_texture = Some(imported.uv_texture);
        slot.uniform_buffer = Some(ubo);
        slot.bind_group = Some(bind_group);
        slot.metal_backing = Some(imported.backing);

        self.resident_bytes = self.resident_bytes.saturating_add(imported.byte_size);
        self.resident_frame_count += 1;
        self.zero_copy_import_count = self.zero_copy_import_count.saturating_add(1);
        self.apple_cache.flush();

        if was_empty
            || old_coded != (slot.coded_width, slot.coded_height)
            || old_flip != slot.flip_y
        {
            *invalidated = true;
        }
        Ok(())
    }

    /// Non-Apple stub returning [`RaviaStatus::UnsupportedFormat`] after handle validation.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`], [`RaviaStatus::NullPointer`], or
    /// [`RaviaStatus::UnsupportedFormat`].
    #[cfg(not(target_vendor = "apple"))]
    #[allow(clippy::too_many_arguments)]
    pub unsafe fn import_apple_pixel_buffer(
        &mut self,
        _device: &wgpu::Device,
        _queue: &wgpu::Queue,
        _video_layout: &wgpu::BindGroupLayout,
        handle: RaviaVideoHandle,
        pixel_buffer: *const std::ffi::c_void,
        _override_meta: Option<RaviaVideoFrameMeta>,
        _invalidated: &mut bool,
    ) -> Result<(), RaviaStatus> {
        let _ = self.validate_index(handle)?;
        if pixel_buffer.is_null() {
            return Err(RaviaStatus::NullPointer);
        }
        Err(RaviaStatus::UnsupportedFormat)
    }

    /// Validated ABI stub for future Android Vulkan `AHardwareBuffer` import (Path A returns
    /// [`RaviaStatus::UnsupportedFormat`] so Android clear video uses zero-GC direct-buffer
    /// `submit_yuv_planes` and Android DRM uses zero-copy secure `SurfaceView` underlay).
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`], [`RaviaStatus::NullPointer`], or
    /// [`RaviaStatus::UnsupportedFormat`].
    pub fn import_android_hardware_buffer(
        &self,
        handle: RaviaVideoHandle,
        hardware_buffer: *const std::ffi::c_void,
    ) -> Result<(), RaviaStatus> {
        let _ = self.validate_index(handle)?;
        if hardware_buffer.is_null() {
            return Err(RaviaStatus::NullPointer);
        }
        Err(RaviaStatus::UnsupportedFormat)
    }

    /// Destroys a video handle and frees its GPU textures and retained native frames.
    /// Returns `Ok(true)` if the destroyed slot held a resident frame (invalidating cached batches).
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`] when `handle` is stale or unknown.
    pub fn destroy_video(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        handle: RaviaVideoHandle,
    ) -> Result<bool, RaviaStatus> {
        let idx = self.validate_index(handle)?;
        let had_frame = self.slots[idx].bind_group.is_some();
        self.release_slot_gpu_resources(idx, queue);
        self.slots[idx].uniform_buffer = None;
        self.slots[idx].active = false;
        self.active_count = self.active_count.saturating_sub(1);
        if had_frame {
            self.flush_retired_frames_sync(device, queue);
        }
        Ok(had_frame)
    }

    /// Purges all resident video textures and retained `CoreVideo` buffers (mobile background /
    /// critical memory pressure hook), keeping logical handles alive for seamless resume.
    /// Returns `true` if any video surface was purged.
    pub fn purge_videos(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        aggressive: bool,
    ) -> bool {
        let mut purged_any = false;
        for idx in 0..self.slots.len() {
            if self.slots[idx].active && self.slots[idx].bind_group.is_some() {
                self.release_slot_gpu_resources(idx, queue);
                purged_any = true;
            }
        }
        if aggressive || purged_any {
            self.flush_retired_frames_sync(device, queue);
        }
        purged_any
    }

    /// Looks up a live video surface for single-pass YUV compositing.
    #[must_use]
    pub fn resolve_for_composite(&self, handle: RaviaVideoHandle) -> Option<ResolvedVideo<'_>> {
        let slot = self.slot_ref(handle)?;
        let bind_group = slot.bind_group.as_ref()?;
        Some(ResolvedVideo {
            bind_group,
            coded_width: slot.coded_width,
            coded_height: slot.coded_height,
            flip_y: slot.flip_y,
        })
    }

    /// Looks up the `@group(1)` bind group for a live video handle (or `None` when purged/empty).
    #[must_use]
    pub fn bind_group(&self, handle: RaviaVideoHandle) -> Option<&wgpu::BindGroup> {
        self.slot_ref(handle)?.bind_group.as_ref()
    }

    fn release_slot_gpu_resources(&mut self, idx: usize, queue: &wgpu::Queue) {
        let slot = &mut self.slots[idx];
        let had_frame = slot.bind_group.is_some();
        let freed = slot.byte_size;
        // Drop wgpu::Texture handles without calling `.destroy()` eagerly: if an earlier
        // `queue.write_texture` is still pending in wgpu's staging belt (not yet submitted),
        // `.destroy()` would invalidate the texture before the belt flushes on the next submit.
        // Dropping lets wgpu's internal resource tracker reclaim VRAM immediately once GPU work finishes.
        slot.y_texture = None;
        slot.uv_texture = None;
        slot.bind_group = None;
        slot.backing_kind = VideoBackingKind::None;
        slot.coded_width = 0;
        slot.coded_height = 0;
        slot.tex_width = 0;
        slot.tex_height = 0;
        slot.flip_y = false;
        slot.byte_size = 0;

        #[cfg(target_vendor = "apple")]
        if let Some(backing) = slot.metal_backing.take() {
            // Retain CoreVideo `CVPixelBufferRef` + `CVMetalTextureRef` until all previously
            // submitted GPU work referencing this frame completes; `device.poll(Wait)` drains it.
            queue.on_submitted_work_done(move || {
                drop(backing);
            });
        }
        #[cfg(not(target_vendor = "apple"))]
        let _ = queue;

        if had_frame {
            self.resident_bytes = self.resident_bytes.saturating_sub(freed);
            self.resident_frame_count = self.resident_frame_count.saturating_sub(1);
        }
    }

    fn flush_retired_frames_sync(&self, device: &wgpu::Device, queue: &wgpu::Queue) {
        queue.submit(std::iter::empty());
        device.poll(wgpu::Maintain::Wait);
        #[cfg(target_vendor = "apple")]
        self.apple_cache.flush();
    }

    fn validate_index(&self, handle: RaviaVideoHandle) -> Result<usize, RaviaStatus> {
        if !handle.is_valid() {
            return Err(RaviaStatus::InvalidHandle);
        }
        let idx = (handle.id - 1) as usize;
        let Some(slot) = self.slots.get(idx) else {
            return Err(RaviaStatus::InvalidHandle);
        };
        if !slot.active || slot.generation != handle.generation {
            return Err(RaviaStatus::InvalidHandle);
        }
        Ok(idx)
    }

    fn slot_ref(&self, handle: RaviaVideoHandle) -> Option<&VideoSlot> {
        if !handle.is_valid() {
            return None;
        }
        let slot = self.slots.get((handle.id - 1) as usize)?;
        (slot.active && slot.generation == handle.generation).then_some(slot)
    }
}

const fn validate_frame_meta(meta: RaviaVideoFrameMeta, max_dim: u32) -> Result<(), RaviaStatus> {
    if meta.width == 0
        || meta.height == 0
        || meta.width > max_dim
        || meta.height > max_dim
        || meta.pixel_format > VIDEO_PIXEL_FORMAT_P010
        || meta.color_space > VIDEO_COLOR_SPACE_BT2020
        || meta.color_range > VIDEO_COLOR_RANGE_FULL
        || meta.transfer_fn > VIDEO_TRANSFER_HLG
        || (meta.flags & !VIDEO_FRAME_FLAG_FLIP_Y) != 0
        || meta.reserved != 0
    {
        return Err(RaviaStatus::InvalidArgument);
    }
    let _ = (
        VIDEO_COLOR_SPACE_AUTO,
        VIDEO_COLOR_RANGE_AUTO,
        VIDEO_TRANSFER_AUTO,
        VIDEO_PIXEL_FORMAT_NV12,
        VIDEO_TRANSFER_SDR,
    );
    Ok(())
}

fn checked_plane_bytes(stride: usize, min_row: usize, rows: usize) -> Result<usize, RaviaStatus> {
    if rows == 0 {
        return Err(RaviaStatus::InvalidArgument);
    }
    (rows - 1)
        .checked_mul(stride)
        .and_then(|prefix| prefix.checked_add(min_row))
        .ok_or(RaviaStatus::InvalidArgument)
}

fn create_planar_texture(
    device: &wgpu::Device,
    label: &str,
    width: u32,
    height: u32,
    format: wgpu::TextureFormat,
) -> wgpu::Texture {
    device.create_texture(&wgpu::TextureDescriptor {
        label: Some(label),
        size: wgpu::Extent3d {
            width,
            height,
            depth_or_array_layers: 1,
        },
        mip_level_count: 1,
        sample_count: 1,
        dimension: wgpu::TextureDimension::D2,
        format,
        usage: wgpu::TextureUsages::TEXTURE_BINDING | wgpu::TextureUsages::COPY_DST,
        view_formats: &[],
    })
}

fn create_video_bind_group(
    device: &wgpu::Device,
    layout: &wgpu::BindGroupLayout,
    y_texture: &wgpu::Texture,
    uv_texture: &wgpu::Texture,
    uniform_buffer: &wgpu::Buffer,
) -> wgpu::BindGroup {
    let y_view = y_texture.create_view(&wgpu::TextureViewDescriptor::default());
    let uv_view = uv_texture.create_view(&wgpu::TextureViewDescriptor::default());
    device.create_bind_group(&wgpu::BindGroupDescriptor {
        label: Some("ravia_video_bind_group"),
        layout,
        entries: &[
            wgpu::BindGroupEntry {
                binding: 0,
                resource: wgpu::BindingResource::TextureView(&y_view),
            },
            wgpu::BindGroupEntry {
                binding: 1,
                resource: wgpu::BindingResource::TextureView(&uv_view),
            },
            wgpu::BindGroupEntry {
                binding: 2,
                resource: uniform_buffer.as_entire_binding(),
            },
        ],
    })
}

#[allow(clippy::too_many_arguments)]
fn downshift_p010_to_nv12(
    y_src: &[u8],
    uv_src: &[u8],
    w: usize,
    h: usize,
    uv_w: usize,
    uv_h: usize,
    y_stride: usize,
    uv_stride: usize,
    y_dst: &mut Vec<u8>,
    uv_dst: &mut Vec<u8>,
) {
    y_dst.clear();
    y_dst.resize(w * h, 0);
    for row in 0..h {
        let src_row = &y_src[row * y_stride..row * y_stride + w * 2];
        let dst_row = &mut y_dst[row * w..(row + 1) * w];
        for col in 0..w {
            // Little-endian u16 upper byte (`sample >> 8`).
            dst_row[col] = src_row[col * 2 + 1];
        }
    }

    uv_dst.clear();
    uv_dst.resize(uv_w * uv_h * 2, 0);
    for row in 0..uv_h {
        let src_row = &uv_src[row * uv_stride..row * uv_stride + uv_w * 4];
        let dst_row = &mut uv_dst[row * uv_w * 2..(row + 1) * uv_w * 2];
        for col in 0..uv_w {
            dst_row[col * 2] = src_row[col * 4 + 1];
            dst_row[col * 2 + 1] = src_row[col * 4 + 3];
        }
    }
}
