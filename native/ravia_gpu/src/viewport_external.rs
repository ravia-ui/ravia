//! External `<GpuViewport>` texture import (`IOSurfaceRef` on Apple) and cross-platform
//! premultiplied `RGBA8` upload (`M5c.2` — `Ravia.MapLibre` zero-copy compositing).

use std::ffi::c_void;
use std::sync::atomic::Ordering;

use ravia_frame::abi::RaviaStatus;
use ravia_frame::abi_viewport::{
    RaviaViewportHandle, VIEWPORT_FLAG_EXTERNAL_BACKING, VIEWPORT_FLAG_FLIP_Y,
    VIEWPORT_FLAG_PIXEL_CENTERED, VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
};

use super::viewport::ViewportRegistry;
#[cfg(target_vendor = "apple")]
use super::viewport_metal;
#[cfg(target_vendor = "apple")]
pub use super::viewport_metal::ExternalReleaseCallback;
#[cfg(target_os = "android")]
use super::viewport_vulkan;

#[cfg(not(target_vendor = "apple"))]
/// C-ABI release callback signature (no-op stub on non-Apple targets).
pub type ExternalReleaseCallback = unsafe extern "C" fn(*mut c_void);

const EXTERNAL_COMPOSITE_FLAGS: u32 =
    VIEWPORT_FLAG_PREMULTIPLIED_ALPHA | VIEWPORT_FLAG_FLIP_Y | VIEWPORT_FLAG_PIXEL_CENTERED;

impl ViewportRegistry {
    /// Validates `handle` for an external import: multi-sample viewports render through
    /// their own MSAA attachment and cannot take an imported backing.
    ///
    /// # Errors
    /// [`RaviaStatus::InvalidHandle`] for a stale handle, or [`RaviaStatus::InvalidArgument`]
    /// when the viewport is multi-sampled.
    fn validate_import_index(&self, handle: RaviaViewportHandle) -> Result<usize, RaviaStatus> {
        let idx = self.validate_index(handle)?;
        if self.slots[idx].sample_count() > 1 {
            return Err(RaviaStatus::InvalidArgument);
        }
        Ok(idx)
    }

    /// Polls completed GPU work so retired external `IOSurface` frames invoke their release
    /// callbacks promptly without starving 3-deep producer texture rings.
    pub fn poll_external(&self, device: &wgpu::Device) {
        device.poll(wgpu::Maintain::Poll);
        #[cfg(target_os = "android")]
        {
            let mut guard = self
                .android_ahb_ctx
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner);
            if let Some(ctx) = guard.as_mut() {
                ctx.poll_completed(device);
            }
        }
    }

    #[cfg(target_os = "android")]
    pub(super) fn drain_android_ahb_sync(&self, device: &wgpu::Device, destroy_pool: bool) {
        let mut guard = self
            .android_ahb_ctx
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        if let Some(ctx) = guard.as_mut() {
            ctx.wait_and_drain(device, destroy_pool);
        }
        if destroy_pool {
            *guard = None;
        }
    }

    #[cfg(not(target_os = "android"))]
    pub(super) const fn drain_android_ahb_sync(&self, _device: &wgpu::Device, _destroy_pool: bool) {
        let _ = self;
    }

    /// Synchronously drains all in-flight GPU work referencing retired external viewport frames.
    pub(super) fn flush_retired_external_sync(device: &wgpu::Device, queue: &wgpu::Queue) {
        queue.submit(std::iter::empty());
        device.poll(wgpu::Maintain::Wait);
    }

    /// Imports an Apple `IOSurfaceRef` zero-copy into a live `<GpuViewport>` handle.
    ///
    /// Sets `*invalidated = true` **only** when transitioning from unrendered (`false -> true`) or
    /// when compositing flags (`premultiplied_alpha`/`flip_y`) change, preserving zero-relayout
    /// `CachedViewportRedraw` on steady-state frame swaps.
    ///
    /// On error, `release_cb` is **never** invoked; the caller remains responsible for releasing
    /// the acquired producer frame.
    ///
    /// # Safety
    /// `iosurface` must be a valid live `IOSurfaceRef` for the duration of this call, and when
    /// `release_cb` is `Some`, it must be safe to call once with `release_ctx` after GPU completion.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`], [`RaviaStatus::NullPointer`],
    /// [`RaviaStatus::InvalidArgument`], [`RaviaStatus::BudgetExceeded`],
    /// [`RaviaStatus::UnsupportedFormat`], or [`RaviaStatus::RenderFailed`].
    #[cfg(target_vendor = "apple")]
    #[allow(clippy::too_many_arguments)]
    pub unsafe fn import_apple_iosurface(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        standalone_layout: &wgpu::BindGroupLayout,
        handle: RaviaViewportHandle,
        iosurface: *const c_void,
        expected_width: u32,
        expected_height: u32,
        flags: u32,
        release_cb: Option<ExternalReleaseCallback>,
        release_ctx: *mut c_void,
        invalidated: &mut bool,
    ) -> Result<(), RaviaStatus> {
        device.poll(wgpu::Maintain::Poll);
        validate_external_flags(flags)?;
        let idx = self.validate_import_index(handle)?;
        if iosurface.is_null() {
            return Err(RaviaStatus::NullPointer);
        }

        // Validate budget before taking ownership of `release_cb`.
        // SAFETY: Caller guarantees `iosurface` is valid; `import_iosurface` only retains on Ok.
        let imported = unsafe {
            viewport_metal::import_iosurface(
                device,
                iosurface,
                expected_width,
                expected_height,
                self.max_texture_dim(),
                None,
                std::ptr::null_mut(),
            )?
        };

        let old_bytes = self.slots[idx].byte_size;
        let had_texture = self.slots[idx].color_texture.is_some();
        let projected = self
            .resident_bytes
            .saturating_sub(old_bytes)
            .checked_add(imported.byte_size)
            .ok_or(RaviaStatus::BudgetExceeded)?;
        if projected > self.budget_bytes {
            return Err(RaviaStatus::BudgetExceeded);
        }

        let color_view = imported
            .texture
            .create_view(&wgpu::TextureViewDescriptor::default());
        let bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("ravia_viewport_external_bind_group"),
            layout: standalone_layout,
            entries: &[wgpu::BindGroupEntry {
                binding: 0,
                resource: wgpu::BindingResource::TextureView(&color_view),
            }],
        });

        let was_rendered = self.slots[idx].has_rendered;
        let old_width = self.slots[idx].width;
        let old_height = self.slots[idx].height;
        let old_composite_flags = self.slots[idx].effective_flags & EXTERNAL_COMPOSITE_FLAGS;
        let new_composite_flags = flags & EXTERNAL_COMPOSITE_FLAGS;

        if had_texture {
            // Drain in-flight raw Android Vulkan AHB copies before replacing `color_texture`.
            self.drain_android_ahb_sync(device, false);
        }
        let (freed, _) =
            self.slots[idx].drop_textures(Some(queue), Some(&self.pending_external_retirements));
        self.resident_bytes = self.resident_bytes.saturating_sub(freed);
        if had_texture {
            self.allocated_texture_count = self.allocated_texture_count.saturating_sub(1);
        }

        // Attach the caller's release callback only after every fallible step has succeeded.
        let mut backing = imported.backing;
        backing.attach_release_callback(release_cb, release_ctx);

        let slot = &mut self.slots[idx];
        slot.is_external_backing = true;
        slot.effective_flags =
            (slot.options.flags & VIEWPORT_FLAG_EXTERNAL_BACKING) | new_composite_flags;
        slot.color_texture = Some(imported.texture);
        slot.color_view = Some(color_view);
        slot.bind_group = Some(bind_group);
        slot.width = imported.width;
        slot.height = imported.height;
        slot.byte_size = imported.byte_size;
        slot.has_rendered = true;
        slot.external_metal_backing = Some(backing);

        self.resident_bytes = self.resident_bytes.saturating_add(imported.byte_size);
        self.allocated_texture_count += 1;

        let size_changed_for_centered = (new_composite_flags & VIEWPORT_FLAG_PIXEL_CENTERED) != 0
            && (old_width != imported.width || old_height != imported.height);
        if !was_rendered || old_composite_flags != new_composite_flags || size_changed_for_centered
        {
            *invalidated = true;
        }
        Ok(())
    }

    /// Non-Apple stub returning [`RaviaStatus::UnsupportedFormat`] after validating handle & pointer.
    ///
    /// # Safety
    /// Matches the Apple signature; `release_cb` is never invoked.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`], [`RaviaStatus::NullPointer`],
    /// [`RaviaStatus::InvalidArgument`], or [`RaviaStatus::UnsupportedFormat`].
    #[cfg(not(target_vendor = "apple"))]
    #[allow(clippy::too_many_arguments)]
    pub unsafe fn import_apple_iosurface(
        &mut self,
        _device: &wgpu::Device,
        _queue: &wgpu::Queue,
        _standalone_layout: &wgpu::BindGroupLayout,
        handle: RaviaViewportHandle,
        iosurface: *const c_void,
        _expected_width: u32,
        _expected_height: u32,
        flags: u32,
        _release_cb: Option<ExternalReleaseCallback>,
        _release_ctx: *mut c_void,
        _invalidated: &mut bool,
    ) -> Result<(), RaviaStatus> {
        validate_external_flags(flags)?;
        let _ = self.validate_index(handle)?;
        if iosurface.is_null() {
            return Err(RaviaStatus::NullPointer);
        }
        Err(RaviaStatus::UnsupportedFormat)
    }

    /// Imports an Android `AHardwareBuffer*` into a live `<GpuViewport>` slot via GPU-only Vulkan
    /// `FOREIGN -> TRANSFER_SRC_OPTIMAL` + `vkCmdCopyImage` (`M6a.2`).
    ///
    /// On `Err`, `fence_fd` is **never** closed and `release_cb` is **never** invoked.
    ///
    /// # Safety
    /// `ahb_ptr` must be a valid live `AHardwareBuffer*`; when `release_cb` is `Some`, it must be
    /// safe to invoke once with `release_ctx` after GPU copy work completes.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`], [`RaviaStatus::NullPointer`],
    /// [`RaviaStatus::InvalidArgument`], [`RaviaStatus::BudgetExceeded`],
    /// [`RaviaStatus::UnsupportedFormat`], or [`RaviaStatus::RenderFailed`].
    #[cfg(target_os = "android")]
    #[allow(clippy::too_many_arguments)]
    pub unsafe fn import_android_hardware_buffer(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        standalone_layout: &wgpu::BindGroupLayout,
        handle: RaviaViewportHandle,
        ahb_ptr: *const c_void,
        fence_fd: i32,
        expected_width: u32,
        expected_height: u32,
        flags: u32,
        release_cb: Option<ExternalReleaseCallback>,
        release_ctx: *mut c_void,
        invalidated: &mut bool,
    ) -> Result<(), RaviaStatus> {
        self.poll_external(device);
        validate_external_flags(flags)?;
        let idx = self.validate_import_index(handle)?;
        // SAFETY: Caller guarantees `ahb_ptr` is a valid `AHardwareBuffer*`.
        let (width, height, new_bytes, _ahb_format) = unsafe {
            viewport_vulkan::describe_and_validate_ahb(
                ahb_ptr,
                expected_width,
                expected_height,
                self.max_texture_dim(),
            )?
        };

        let was_rendered = self.slots[idx].has_rendered;
        let old_width = self.slots[idx].width;
        let old_height = self.slots[idx].height;
        let old_composite_flags = self.slots[idx].effective_flags & EXTERNAL_COMPOSITE_FLAGS;
        let new_composite_flags = flags & EXTERNAL_COMPOSITE_FLAGS;

        let can_reuse = {
            let slot = &self.slots[idx];
            slot.is_external_backing
                && slot.color_texture.is_some()
                && slot.width == width
                && slot.height == height
        };

        if !can_reuse {
            self.allocate_upload_rgba8_slot(
                device,
                queue,
                standalone_layout,
                idx,
                width,
                height,
                new_bytes,
            )?;
            // Prime `wgpu-core`'s tracker from `UNINITIALIZED` to `COPY_DST` (`TRANSFER_DST_OPTIMAL`)
            // once on allocation so `wgpu` never emits an `UNDEFINED` discard barrier on first draw.
            if let Some(tex) = self.slots[idx].color_texture.as_ref() {
                const ZERO_PX: [u8; 4] = [0, 0, 0, 0];
                queue.write_texture(
                    wgpu::TexelCopyTextureInfo {
                        texture: tex,
                        mip_level: 0,
                        origin: wgpu::Origin3d::ZERO,
                        aspect: wgpu::TextureAspect::All,
                    },
                    &ZERO_PX,
                    wgpu::TexelCopyBufferLayout {
                        offset: 0,
                        bytes_per_row: Some(4),
                        rows_per_image: Some(1),
                    },
                    wgpu::Extent3d {
                        width: 1,
                        height: 1,
                        depth_or_array_layers: 1,
                    },
                );
                queue.submit(std::iter::empty());
            }
            self.slots[idx]
                .dst_sampled_by_wgpu
                .store(false, Ordering::Release);
        }

        let dst_was_sampled = self.slots[idx].dst_sampled_by_wgpu.load(Ordering::Acquire);
        let Some(dst_tex) = self.slots[idx].color_texture.as_ref() else {
            return Err(RaviaStatus::RenderFailed);
        };

        // SAFETY: `dst_tex` has exact validated `(width, height)` `Rgba8Unorm` `COPY_DST` backing.
        unsafe {
            viewport_vulkan::import_and_copy_ahb(
                device,
                queue,
                &self.android_ahb_ctx,
                dst_tex,
                dst_was_sampled,
                ahb_ptr,
                width,
                height,
                fence_fd,
                release_cb,
                release_ctx,
            )?;
        }

        let slot = &mut self.slots[idx];
        slot.effective_flags =
            (slot.options.flags & VIEWPORT_FLAG_EXTERNAL_BACKING) | new_composite_flags;
        slot.has_rendered = true;

        let size_changed_for_centered = (new_composite_flags & VIEWPORT_FLAG_PIXEL_CENTERED) != 0
            && (old_width != width || old_height != height);
        if !was_rendered || old_composite_flags != new_composite_flags || size_changed_for_centered
        {
            *invalidated = true;
        }
        Ok(())
    }

    /// Non-Android stub returning [`RaviaStatus::UnsupportedFormat`] after validating handle, flags,
    /// and pointer. Never closes `fence_fd` and never invokes `release_cb`.
    ///
    /// # Safety
    /// Matches the Android signature; `release_cb` is never invoked.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`], [`RaviaStatus::NullPointer`],
    /// [`RaviaStatus::InvalidArgument`], or [`RaviaStatus::UnsupportedFormat`].
    #[cfg(not(target_os = "android"))]
    #[allow(clippy::too_many_arguments)]
    pub unsafe fn import_android_hardware_buffer(
        &mut self,
        _device: &wgpu::Device,
        _queue: &wgpu::Queue,
        _standalone_layout: &wgpu::BindGroupLayout,
        handle: RaviaViewportHandle,
        ahb_ptr: *const c_void,
        _fence_fd: i32,
        _expected_width: u32,
        _expected_height: u32,
        flags: u32,
        _release_cb: Option<ExternalReleaseCallback>,
        _release_ctx: *mut c_void,
        _invalidated: &mut bool,
    ) -> Result<(), RaviaStatus> {
        validate_external_flags(flags)?;
        let _ = self.validate_index(handle)?;
        if ahb_ptr.is_null() {
            return Err(RaviaStatus::NullPointer);
        }
        Err(RaviaStatus::UnsupportedFormat)
    }

    /// Uploads tight or strided `RGBA8` pixels into a `<GpuViewport>` backing texture with zero
    /// managed heap allocations. Preserves `CachedViewportRedraw` on steady-state frame updates.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`], [`RaviaStatus::InvalidArgument`],
    /// [`RaviaStatus::BudgetExceeded`], or [`RaviaStatus::OutOfMemory`].
    #[allow(clippy::too_many_arguments)]
    pub fn upload_rgba8(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        standalone_layout: &wgpu::BindGroupLayout,
        handle: RaviaViewportHandle,
        data: &[u8],
        width: u32,
        height: u32,
        stride_bytes: u32,
        flags: u32,
        invalidated: &mut bool,
    ) -> Result<(), RaviaStatus> {
        device.poll(wgpu::Maintain::Poll);
        validate_external_flags(flags)?;
        let idx = self.validate_import_index(handle)?;
        let max_dim = self.max_texture_dim();
        if width == 0 || height == 0 || width > max_dim || height > max_dim {
            return Err(RaviaStatus::InvalidArgument);
        }
        let min_row = width.checked_mul(4).ok_or(RaviaStatus::InvalidArgument)?;
        let stride = if stride_bytes == 0 {
            min_row
        } else {
            stride_bytes
        };
        if stride < min_row {
            return Err(RaviaStatus::InvalidArgument);
        }
        let required_bytes =
            checked_upload_bytes(stride as usize, min_row as usize, height as usize)?;
        if data.len() < required_bytes {
            return Err(RaviaStatus::InvalidArgument);
        }

        let new_bytes = u64::from(width) * u64::from(height) * 4;
        let was_rendered = self.slots[idx].has_rendered;
        let old_width = self.slots[idx].width;
        let old_height = self.slots[idx].height;
        let old_composite_flags = self.slots[idx].effective_flags & EXTERNAL_COMPOSITE_FLAGS;
        let new_composite_flags = flags & EXTERNAL_COMPOSITE_FLAGS;

        let can_reuse = {
            let slot = &self.slots[idx];
            slot.is_external_backing
                && slot.color_texture.is_some()
                && slot.width == width
                && slot.height == height
                && !slot.has_apple_external_backing()
        };

        if !can_reuse {
            self.allocate_upload_rgba8_slot(
                device,
                queue,
                standalone_layout,
                idx,
                width,
                height,
                new_bytes,
            )?;
        }

        let slot = &mut self.slots[idx];
        let Some(tex) = slot.color_texture.as_ref() else {
            return Err(RaviaStatus::RenderFailed);
        };
        queue.write_texture(
            wgpu::TexelCopyTextureInfo {
                texture: tex,
                mip_level: 0,
                origin: wgpu::Origin3d::ZERO,
                aspect: wgpu::TextureAspect::All,
            },
            &data[..required_bytes],
            wgpu::TexelCopyBufferLayout {
                offset: 0,
                bytes_per_row: Some(stride),
                rows_per_image: Some(height),
            },
            wgpu::Extent3d {
                width,
                height,
                depth_or_array_layers: 1,
            },
        );

        slot.effective_flags =
            (slot.options.flags & VIEWPORT_FLAG_EXTERNAL_BACKING) | new_composite_flags;
        slot.has_rendered = true;
        slot.dst_sampled_by_wgpu.store(false, Ordering::Release);

        let size_changed_for_centered = (new_composite_flags & VIEWPORT_FLAG_PIXEL_CENTERED) != 0
            && (old_width != width || old_height != height);
        if !was_rendered || old_composite_flags != new_composite_flags || size_changed_for_centered
        {
            *invalidated = true;
        }
        Ok(())
    }

    /// Drops any active external backing texture on `handle` and synchronously drains pending
    /// GPU retirements so producer release callbacks complete before session teardown.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`] when `handle` is stale or unknown.
    pub fn clear_external_backing(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        handle: RaviaViewportHandle,
        invalidated: &mut bool,
    ) -> Result<(), RaviaStatus> {
        let idx = self.validate_index(handle)?;
        // Drain in-flight raw Android Vulkan AHB copies before dropping `color_texture`.
        self.drain_android_ahb_sync(device, false);
        let had_texture = self.slots[idx].color_texture.is_some();
        let was_rendered = self.slots[idx].has_rendered;
        let (freed, retired_external) =
            self.slots[idx].drop_textures(Some(queue), Some(&self.pending_external_retirements));
        self.resident_bytes = self.resident_bytes.saturating_sub(freed);
        if had_texture {
            self.allocated_texture_count = self.allocated_texture_count.saturating_sub(1);
        }
        if retired_external || self.has_pending_external_retirements() {
            Self::flush_retired_external_sync(device, queue);
        }
        if was_rendered || had_texture {
            *invalidated = true;
        }
        Ok(())
    }

    #[allow(clippy::too_many_arguments)]
    fn allocate_upload_rgba8_slot(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        standalone_layout: &wgpu::BindGroupLayout,
        idx: usize,
        width: u32,
        height: u32,
        new_bytes: u64,
    ) -> Result<(), RaviaStatus> {
        let old_bytes = self.slots[idx].byte_size;
        let had_texture = self.slots[idx].color_texture.is_some();
        let projected = self
            .resident_bytes
            .saturating_sub(old_bytes)
            .checked_add(new_bytes)
            .ok_or(RaviaStatus::BudgetExceeded)?;
        if projected > self.budget_bytes {
            return Err(RaviaStatus::BudgetExceeded);
        }

        let tex = device.create_texture(&wgpu::TextureDescriptor {
            label: Some("ravia_viewport_external_rgba8"),
            size: wgpu::Extent3d {
                width,
                height,
                depth_or_array_layers: 1,
            },
            mip_level_count: 1,
            sample_count: 1,
            dimension: wgpu::TextureDimension::D2,
            format: wgpu::TextureFormat::Rgba8Unorm,
            usage: wgpu::TextureUsages::TEXTURE_BINDING | wgpu::TextureUsages::COPY_DST,
            view_formats: &[],
        });
        let view = tex.create_view(&wgpu::TextureViewDescriptor::default());
        let bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("ravia_viewport_external_rgba8_bg"),
            layout: standalone_layout,
            entries: &[wgpu::BindGroupEntry {
                binding: 0,
                resource: wgpu::BindingResource::TextureView(&view),
            }],
        });

        if had_texture {
            // Drain in-flight raw Android Vulkan AHB copies before replacing `color_texture`.
            self.drain_android_ahb_sync(device, false);
        }
        let (freed, _) =
            self.slots[idx].drop_textures(Some(queue), Some(&self.pending_external_retirements));
        self.resident_bytes = self.resident_bytes.saturating_sub(freed);
        if had_texture {
            self.allocated_texture_count = self.allocated_texture_count.saturating_sub(1);
        }

        let slot = &mut self.slots[idx];
        slot.is_external_backing = true;
        slot.color_texture = Some(tex);
        slot.color_view = Some(view);
        slot.bind_group = Some(bind_group);
        slot.width = width;
        slot.height = height;
        slot.byte_size = new_bytes;
        slot.dst_sampled_by_wgpu.store(false, Ordering::Release);
        self.resident_bytes = self.resident_bytes.saturating_add(new_bytes);
        self.allocated_texture_count += 1;
        Ok(())
    }
}

const fn validate_external_flags(flags: u32) -> Result<(), RaviaStatus> {
    let allowed = EXTERNAL_COMPOSITE_FLAGS | VIEWPORT_FLAG_EXTERNAL_BACKING;
    if (flags & !allowed) != 0 {
        return Err(RaviaStatus::InvalidArgument);
    }
    Ok(())
}

fn checked_upload_bytes(stride: usize, min_row: usize, rows: usize) -> Result<usize, RaviaStatus> {
    if rows == 0 {
        return Err(RaviaStatus::InvalidArgument);
    }
    (rows - 1)
        .checked_mul(stride)
        .and_then(|prefix| prefix.checked_add(min_row))
        .ok_or(RaviaStatus::InvalidArgument)
}
