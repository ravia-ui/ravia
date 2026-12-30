//! Offscreen `<GpuViewport>` texture registry, VRAM budget enforcement (including 4× MSAA
//! attachments), background purge, and native [`ViewportProducer`] slot ownership.

use std::sync::atomic::{AtomicBool, AtomicUsize, Ordering};
use std::sync::Arc;
#[cfg(target_os = "android")]
use std::sync::Mutex;

use ravia_frame::abi::RaviaStatus;
use ravia_frame::abi_viewport::{
    RaviaGpuBufferHandle, RaviaGpuComputeDispatchCmd, RaviaGpuComputePipelineDesc,
    RaviaGpuComputePipelineHandle, RaviaGpuDrawCmd, RaviaGpuPipelineDesc, RaviaGpuPipelineHandle,
    RaviaViewportHandle, RaviaViewportOptions, RaviaViewportPassDesc, RaviaViewportStats,
    VIEWPORT_DEPTH_24_PLUS, VIEWPORT_DEPTH_NONE, VIEWPORT_FLAG_EXTERNAL_BACKING,
    VIEWPORT_FLAG_FLIP_Y, VIEWPORT_FLAG_PIXEL_CENTERED, VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
};

use super::viewport_alloc::{allocate_backing, viewport_backing_bytes, VIEWPORT_MSAA_SAMPLES};
use super::viewport_compute::ViewportComputeResources;
#[cfg(target_vendor = "apple")]
use super::viewport_metal::AppleViewportBacking;
use super::viewport_pass::ViewportPassResources;
pub use super::viewport_producers::ViewportProducer;
#[cfg(target_os = "android")]
use super::viewport_vulkan::AndroidAhbTransferContext;

/// Default desktop offscreen viewport VRAM budget (`64 MiB`).
pub const DEFAULT_VIEWPORT_BUDGET_BYTES: u64 = 64 * 1024 * 1024;

/// Minimum configurable viewport VRAM budget (`4 KiB`).
const MIN_VIEWPORT_BUDGET_BYTES: u64 = 4 * 1024;

/// Resolved offscreen viewport metadata used by `SharedRenderer` during single-pass compositing.
pub struct ResolvedViewport<'a> {
    /// `@group(1)` bind group referencing the offscreen `Rgba8Unorm` texture view.
    pub bind_group: &'a wgpu::BindGroup,
    /// `true` when offscreen pixels use premultiplied alpha.
    pub premultiplied_alpha: bool,
    /// `true` when vertical UVs should be inverted (`v0 = 1.0, v1 = 0.0`).
    pub flip_y: bool,
    /// `true` when the texture should composite 1:1 physical pixels centered (crop/clip on resize).
    pub pixel_centered: bool,
    /// Backing texture width in physical pixels.
    pub texture_width: u32,
    /// Backing texture height in physical pixels.
    pub texture_height: u32,
}

pub(super) struct ViewportSlot {
    pub(super) active: bool,
    pub(super) generation: u32,
    pub(super) options: RaviaViewportOptions,
    pub(super) effective_flags: u32,
    pub(super) is_external_backing: bool,
    pub(super) width: u32,
    pub(super) height: u32,
    pub(super) byte_size: u64,
    pub(super) color_texture: Option<wgpu::Texture>,
    pub(super) color_view: Option<wgpu::TextureView>,
    pub(super) msaa_color_texture: Option<wgpu::Texture>,
    pub(super) msaa_color_view: Option<wgpu::TextureView>,
    pub(super) depth_texture: Option<wgpu::Texture>,
    pub(super) depth_view: Option<wgpu::TextureView>,
    pub(super) bind_group: Option<wgpu::BindGroup>,
    pub(super) has_rendered: bool,
    pub(super) dst_sampled_by_wgpu: AtomicBool,
    pub(super) producer: Option<Box<dyn ViewportProducer>>,
    #[cfg(target_vendor = "apple")]
    pub(super) external_metal_backing: Option<AppleViewportBacking>,
}

impl ViewportSlot {
    const fn empty(generation: u32) -> Self {
        Self {
            active: false,
            generation,
            options: RaviaViewportOptions {
                depth_format: VIEWPORT_DEPTH_NONE,
                sample_count: 1,
                flags: 0,
                reserved: 0,
            },
            effective_flags: 0,
            is_external_backing: false,
            width: 0,
            height: 0,
            byte_size: 0,
            color_texture: None,
            color_view: None,
            msaa_color_texture: None,
            msaa_color_view: None,
            depth_texture: None,
            depth_view: None,
            bind_group: None,
            has_rendered: false,
            dst_sampled_by_wgpu: AtomicBool::new(false),
            producer: None,
            #[cfg(target_vendor = "apple")]
            external_metal_backing: None,
        }
    }

    pub(super) const fn has_depth(&self) -> bool {
        self.options.depth_format == VIEWPORT_DEPTH_24_PLUS
    }

    /// Normalized MSAA sample count of this slot (`1` or `4`).
    pub(super) const fn sample_count(&self) -> u32 {
        if self.options.sample_count > 1 {
            VIEWPORT_MSAA_SAMPLES
        } else {
            1
        }
    }

    /// Returns `(attachment_view, resolve_view)` for the color target: the 4× MSAA view plus the
    /// composited single-sample view as resolve target, or the single-sample view alone.
    pub(super) fn color_targets(&self) -> Option<(&wgpu::TextureView, Option<&wgpu::TextureView>)> {
        let color = self.color_view.as_ref()?;
        if self.sample_count() > 1 {
            Some((self.msaa_color_view.as_ref()?, Some(color)))
        } else {
            Some((color, None))
        }
    }

    /// Detaches the producer (if any), invoking [`ViewportProducer::on_detached`] exactly once.
    pub(super) fn detach_producer(&mut self) {
        if let Some(mut producer) = self.producer.take() {
            producer.on_detached();
        }
    }

    pub(super) const fn has_apple_external_backing(&self) -> bool {
        #[cfg(target_vendor = "apple")]
        {
            self.external_metal_backing.is_some()
        }
        #[cfg(not(target_vendor = "apple"))]
        {
            false
        }
    }

    pub(super) fn drop_textures(
        &mut self,
        queue: Option<&wgpu::Queue>,
        pending_external: Option<&Arc<AtomicUsize>>,
    ) -> (u64, bool) {
        let freed = self.byte_size;
        if let Some(color) = self.color_texture.take() {
            if !self.is_external_backing {
                color.destroy();
            }
        }
        self.color_view = None;
        if let Some(msaa) = self.msaa_color_texture.take() {
            msaa.destroy();
        }
        self.msaa_color_view = None;
        if let Some(depth) = self.depth_texture.take() {
            depth.destroy();
        }
        self.depth_view = None;
        self.bind_group = None;
        self.width = 0;
        self.height = 0;
        self.byte_size = 0;
        self.has_rendered = false;
        self.dst_sampled_by_wgpu.store(false, Ordering::Release);

        #[cfg(target_vendor = "apple")]
        let retired_external = self.external_metal_backing.take().is_some_and(|backing| {
            if let Some(q) = queue {
                let counter = pending_external.map(|p| {
                    p.fetch_add(1, Ordering::AcqRel);
                    Arc::clone(p)
                });
                q.on_submitted_work_done(move || {
                    drop(backing);
                    if let Some(c) = counter {
                        c.fetch_sub(1, Ordering::AcqRel);
                    }
                });
            } else {
                drop(backing);
            }
            true
        });
        #[cfg(not(target_vendor = "apple"))]
        let retired_external = {
            let _ = (queue, pending_external);
            false
        };

        if let Some(prod) = self.producer.as_mut() {
            prod.on_surface_purged();
        }
        (freed, retired_external)
    }
}

#[cfg(any(test, feature = "test-support"))]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ViewportAllocFault {
    None,
    FailNextColor,
    FailNextColorView,
    FailNextBindGroup,
    FailNextDepth,
    FailNextDepthView,
    FailNextMsaaColor,
    FailNextMsaaColorView,
}

/// Bounded generational registry of offscreen `<GpuViewport>` targets, custom WGSL pipelines,
/// and GPU vertex/index buffers owned by [`super::SharedRenderer`].
pub struct ViewportRegistry {
    pub(super) budget_bytes: u64,
    pub(super) resident_bytes: u64,
    pending_retirement_bytes: u64,
    max_texture_dim: u32,
    pub(super) slots: Vec<ViewportSlot>,
    active_count: u32,
    pub(super) allocated_texture_count: u32,
    pub(super) pending_external_retirements: Arc<AtomicUsize>,
    #[cfg(target_os = "android")]
    pub(super) android_ahb_ctx: Mutex<Option<AndroidAhbTransferContext>>,
    pass_resources: ViewportPassResources,
    compute_resources: ViewportComputeResources,
    msaa4_supported: bool,
    #[cfg(any(test, feature = "test-support"))]
    alloc_fault: ViewportAllocFault,
    #[cfg(any(test, feature = "test-support"))]
    retire_wait_count: u64,
}

impl ViewportRegistry {
    /// Creates an empty viewport registry with default `64 MiB` VRAM budget.
    ///
    /// `msaa4_supported` reports whether the adapter supports 4× MSAA for `Rgba8Unorm` and
    /// `Depth24Plus` render attachments (see [`super::viewport_alloc::probe_msaa4_support`]).
    #[must_use]
    pub fn new(device: &wgpu::Device, msaa4_supported: bool) -> Self {
        Self {
            budget_bytes: DEFAULT_VIEWPORT_BUDGET_BYTES,
            resident_bytes: 0,
            pending_retirement_bytes: 0,
            max_texture_dim: device.limits().max_texture_dimension_2d,
            slots: Vec::new(),
            active_count: 0,
            allocated_texture_count: 0,
            pending_external_retirements: Arc::new(AtomicUsize::new(0)),
            #[cfg(target_os = "android")]
            android_ahb_ctx: Mutex::new(None),
            pass_resources: ViewportPassResources::new(device),
            compute_resources: ViewportComputeResources::new(device),
            msaa4_supported,
            #[cfg(any(test, feature = "test-support"))]
            alloc_fault: ViewportAllocFault::None,
            #[cfg(any(test, feature = "test-support"))]
            retire_wait_count: 0,
        }
    }

    #[cfg(any(test, feature = "test-support"))]
    pub(crate) const fn inject_alloc_fault(&mut self, fault: ViewportAllocFault) {
        self.alloc_fault = fault;
    }

    #[cfg(any(test, feature = "test-support"))]
    pub(crate) const fn override_msaa4_support(&mut self, supported: bool) {
        self.msaa4_supported = supported;
    }

    #[cfg(any(test, feature = "test-support"))]
    pub(crate) const fn pending_retirement_bytes(&self) -> u64 {
        self.pending_retirement_bytes
    }

    #[cfg(any(test, feature = "test-support"))]
    pub(crate) const fn retire_wait_count(&self) -> u64 {
        self.retire_wait_count
    }

    pub(super) const fn max_texture_dim(&self) -> u32 {
        self.max_texture_dim
    }

    pub(super) fn has_pending_external_retirements(&self) -> bool {
        self.pending_external_retirements.load(Ordering::Acquire) > 0
    }

    /// Synchronously retires in-flight GPU work referencing recently destroyed/purged viewport
    /// textures so their physical memory is reclaimed before reuse.
    pub fn retire_pending(&mut self, device: &wgpu::Device) {
        if self.pending_retirement_bytes > 0 {
            device.poll(wgpu::Maintain::Wait);
            self.pending_retirement_bytes = 0;
            #[cfg(any(test, feature = "test-support"))]
            {
                self.retire_wait_count += 1;
            }
        }
    }

    /// Updates the configured offscreen viewport VRAM byte budget (`MaxViewportBytes`).
    pub fn set_budget_bytes(&mut self, max_bytes: u64) {
        self.budget_bytes = max_bytes.max(MIN_VIEWPORT_BUDGET_BYTES);
    }

    /// Returns current viewport registry telemetry.
    #[must_use]
    pub const fn stats(&self) -> RaviaViewportStats {
        RaviaViewportStats {
            resident_bytes: self.resident_bytes,
            budget_bytes: self.budget_bytes,
            active_viewport_count: self.active_count,
            allocated_texture_count: self.allocated_texture_count,
            pipeline_count: self.pass_resources.pipeline_count(),
            buffer_count: self.pass_resources.buffer_count(),
        }
    }

    /// Registers a new logical offscreen viewport handle (0 bytes allocated until `resize`).
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidArgument`] if `options` contains unsupported fields, or
    /// [`RaviaStatus::Unsupported`] when 4× MSAA is requested on an adapter without support.
    pub fn create_viewport(
        &mut self,
        options: RaviaViewportOptions,
    ) -> Result<RaviaViewportHandle, RaviaStatus> {
        validate_options(options)?;
        let sample_count = if options.sample_count > 1 {
            if !self.msaa4_supported {
                return Err(RaviaStatus::Unsupported);
            }
            VIEWPORT_MSAA_SAMPLES
        } else {
            1
        };
        let normalized = RaviaViewportOptions {
            depth_format: options.depth_format,
            sample_count,
            flags: options.flags,
            reserved: 0,
        };

        for (idx, slot) in self.slots.iter_mut().enumerate() {
            if !slot.active {
                slot.active = true;
                slot.generation = slot.generation.wrapping_add(1).max(1);
                slot.options = normalized;
                slot.effective_flags = normalized.flags;
                slot.is_external_backing = (normalized.flags & VIEWPORT_FLAG_EXTERNAL_BACKING) != 0;
                slot.has_rendered = false;
                slot.detach_producer();
                self.active_count += 1;
                return Ok(RaviaViewportHandle {
                    id: (idx as u32) + 1,
                    generation: slot.generation,
                });
            }
        }

        let id = u32::try_from(self.slots.len() + 1).map_err(|_| RaviaStatus::OutOfMemory)?;
        let mut slot = ViewportSlot::empty(1);
        slot.active = true;
        slot.options = normalized;
        slot.effective_flags = normalized.flags;
        slot.is_external_backing = (normalized.flags & VIEWPORT_FLAG_EXTERNAL_BACKING) != 0;
        self.slots.push(slot);
        self.active_count += 1;
        Ok(RaviaViewportHandle { id, generation: 1 })
    }

    /// Allocates or resizes a viewport's offscreen `Rgba8Unorm` (+ optional `Depth24Plus`) textures.
    /// Sets `*invalidated = true` whenever an existing GPU backing is dropped or replaced (even if
    /// replacement allocation subsequently fails with `OutOfMemory`), ensuring cached frames never
    /// reference a destroyed texture.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`], [`RaviaStatus::InvalidArgument`],
    /// [`RaviaStatus::BudgetExceeded`], or [`RaviaStatus::OutOfMemory`].
    pub fn resize_viewport(
        &mut self,
        device: &wgpu::Device,
        standalone_layout: &wgpu::BindGroupLayout,
        handle: RaviaViewportHandle,
        physical_width: u32,
        physical_height: u32,
        invalidated: &mut bool,
    ) -> Result<(), RaviaStatus> {
        self.validate_dims(physical_width, physical_height)?;
        let idx = self.validate_index(handle)?;
        if self.try_resize_external_slot(idx, physical_width, physical_height) {
            return Ok(());
        }

        let (has_depth, sample_count, same_size, old_bytes, mut had_texture) = {
            let slot = &self.slots[idx];
            (
                slot.has_depth(),
                slot.sample_count(),
                slot.width == physical_width
                    && slot.height == physical_height
                    && slot.color_texture.is_some(),
                slot.byte_size,
                slot.color_texture.is_some(),
            )
        };
        if same_size {
            return Ok(());
        }

        let new_bytes =
            viewport_backing_bytes(physical_width, physical_height, has_depth, sample_count)
                .ok_or(RaviaStatus::BudgetExceeded)?;
        let projected = self
            .resident_bytes
            .saturating_sub(old_bytes)
            .checked_add(new_bytes)
            .ok_or(RaviaStatus::BudgetExceeded)?;
        // Permit strictly-shrinking resizes on existing backings even while total residency exceeds
        // a newly lowered budget, so multiple shrinking viewports make monotonic progress toward the budget.
        let is_shrinking = had_texture && new_bytes < old_bytes;
        if projected > self.budget_bytes && !is_shrinking {
            return Err(RaviaStatus::BudgetExceeded);
        }

        // Release the existing backing first whenever resident + replacement would exceed budget.
        if had_texture && self.resident_bytes.saturating_add(new_bytes) > self.budget_bytes {
            let (freed, _) = self.slots[idx].drop_textures(None, None);
            self.resident_bytes = self.resident_bytes.saturating_sub(freed);
            self.pending_retirement_bytes = self.pending_retirement_bytes.saturating_add(freed);
            self.allocated_texture_count = self.allocated_texture_count.saturating_sub(1);
            *invalidated = true;
            had_texture = false;
        }
        // Retire in-flight GPU work for previously dropped/destroyed/purged textures before
        // allocating whenever physical peak (resident + pending retirement + new) exceeds budget.
        let physical_peak = self
            .resident_bytes
            .saturating_add(self.pending_retirement_bytes)
            .saturating_add(new_bytes);
        if self.pending_retirement_bytes > 0 && physical_peak > self.budget_bytes {
            self.retire_pending(device);
        }

        #[cfg(any(test, feature = "test-support"))]
        let fault = std::mem::replace(&mut self.alloc_fault, ViewportAllocFault::None);
        let backing = match allocate_backing(
            device,
            standalone_layout,
            physical_width,
            physical_height,
            has_depth,
            sample_count,
            #[cfg(any(test, feature = "test-support"))]
            fault,
        ) {
            Ok(b) => b,
            Err(status) => {
                // Keep native and managed accounting strictly coherent on allocation failure:
                // explicitly discard any surviving old backing and invalidate cached frames.
                if had_texture {
                    let (freed, _) = self.slots[idx].drop_textures(None, None);
                    self.resident_bytes = self.resident_bytes.saturating_sub(freed);
                    self.pending_retirement_bytes =
                        self.pending_retirement_bytes.saturating_add(freed);
                    self.allocated_texture_count = self.allocated_texture_count.saturating_sub(1);
                    *invalidated = true;
                }
                return Err(status);
            }
        };

        let slot = &mut self.slots[idx];
        if let Some(old_color) = slot.color_texture.replace(backing.color_texture) {
            old_color.destroy();
        }
        slot.color_view = Some(backing.color_view);
        if let Some(old_msaa) = slot.msaa_color_texture.take() {
            old_msaa.destroy();
        }
        slot.msaa_color_texture = backing.msaa_color_texture;
        slot.msaa_color_view = backing.msaa_color_view;
        if let Some(old_depth) = slot.depth_texture.take() {
            old_depth.destroy();
        }
        slot.depth_texture = backing.depth_texture;
        slot.depth_view = backing.depth_view;
        slot.bind_group = Some(backing.bind_group);
        slot.width = physical_width;
        slot.height = physical_height;
        slot.byte_size = new_bytes;
        slot.has_rendered = false;

        self.resident_bytes = projected;
        if had_texture {
            self.pending_retirement_bytes = self.pending_retirement_bytes.saturating_add(old_bytes);
        } else {
            self.allocated_texture_count += 1;
        }
        *invalidated = true;
        Ok(())
    }

    /// Destroys a viewport handle and frees its offscreen GPU textures immediately.
    /// Synchronously flushes retired external Metal backings so producer release callbacks complete
    /// before teardown. Returns `Ok(true)` if the destroyed viewport had an allocated texture.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`] when `handle` is stale or unknown.
    pub fn destroy_viewport(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        handle: RaviaViewportHandle,
    ) -> Result<bool, RaviaStatus> {
        let idx = self.validate_index(handle)?;
        // Drain any in-flight raw Android Vulkan AHB copies before dropping `slot.color_texture`
        // so `wgpu` never destroys a `VkImage` still referenced by a pending `vkCmdCopyImage`
        // and all `release_cb` callbacks complete before `destroy_viewport` returns.
        self.drain_android_ahb_sync(device, false);
        let slot = &mut self.slots[idx];
        let had_texture = slot.color_texture.is_some();
        let (freed, retired_external) =
            slot.drop_textures(Some(queue), Some(&self.pending_external_retirements));
        slot.active = false;
        slot.is_external_backing = false;
        slot.detach_producer();
        self.resident_bytes = self.resident_bytes.saturating_sub(freed);
        self.pending_retirement_bytes = self.pending_retirement_bytes.saturating_add(freed);
        self.active_count = self.active_count.saturating_sub(1);
        if had_texture {
            self.allocated_texture_count = self.allocated_texture_count.saturating_sub(1);
        }
        if retired_external || self.has_pending_external_retirements() {
            Self::flush_retired_external_sync(device, queue);
        }
        Ok(had_texture)
    }

    const fn validate_dims(&self, width: u32, height: u32) -> Result<(), RaviaStatus> {
        if width == 0
            || height == 0
            || width > self.max_texture_dim
            || height > self.max_texture_dim
        {
            return Err(RaviaStatus::InvalidArgument);
        }
        Ok(())
    }

    fn try_resize_external_slot(&mut self, idx: usize, width: u32, height: u32) -> bool {
        let is_external = (self.slots[idx].options.flags & VIEWPORT_FLAG_EXTERNAL_BACKING) != 0
            || self.slots[idx].is_external_backing;
        if !is_external {
            return false;
        }
        self.slots[idx].is_external_backing = true;
        if self.slots[idx].color_texture.is_none() {
            self.slots[idx].width = width;
            self.slots[idx].height = height;
        }
        true
    }

    /// Purges all allocated offscreen viewport textures (mobile background / critical memory hook).
    /// Preserves logical viewport handles, compiled WGSL pipelines, and GPU buffers so foreground
    /// resume reallocates cleanly. Synchronously flushes retired external Metal backings.
    pub fn purge_textures(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        aggressive: bool,
    ) -> bool {
        // Drain in-flight raw Android Vulkan AHB copies before dropping destination `VkImage`s.
        self.drain_android_ahb_sync(device, false);
        let mut purged_any = false;
        let mut retired_any_external = false;
        for slot in &mut self.slots {
            if slot.active && slot.color_texture.is_some() {
                let (freed, retired_external) =
                    slot.drop_textures(Some(queue), Some(&self.pending_external_retirements));
                self.resident_bytes = self.resident_bytes.saturating_sub(freed);
                self.pending_retirement_bytes = self.pending_retirement_bytes.saturating_add(freed);
                self.allocated_texture_count = self.allocated_texture_count.saturating_sub(1);
                purged_any = true;
                retired_any_external |= retired_external;
            }
        }
        if aggressive || retired_any_external || self.has_pending_external_retirements() {
            Self::flush_retired_external_sync(device, queue);
        }
        if aggressive {
            self.drain_android_ahb_sync(device, true);
        }
        purged_any
    }

    /// Looks up a rendered viewport for single-pass compositing.
    #[must_use]
    pub fn resolve_for_composite(
        &self,
        handle: RaviaViewportHandle,
    ) -> Option<ResolvedViewport<'_>> {
        let slot = self.slot_ref(handle)?;
        if !slot.has_rendered {
            return None;
        }
        let bind_group = slot.bind_group.as_ref()?;
        Some(ResolvedViewport {
            bind_group,
            premultiplied_alpha: (slot.effective_flags & VIEWPORT_FLAG_PREMULTIPLIED_ALPHA) != 0,
            flip_y: (slot.effective_flags & VIEWPORT_FLAG_FLIP_Y) != 0,
            pixel_centered: (slot.effective_flags & VIEWPORT_FLAG_PIXEL_CENTERED) != 0,
            texture_width: slot.width,
            texture_height: slot.height,
        })
    }

    /// Looks up the `@group(1)` bind group for a live viewport handle (or `None` when purged/missing).
    #[must_use]
    pub fn bind_group(&self, handle: RaviaViewportHandle) -> Option<&wgpu::BindGroup> {
        let slot = self.slot_ref(handle)?;
        let bg = slot.bind_group.as_ref()?;
        slot.dst_sampled_by_wgpu.store(true, Ordering::Release);
        Some(bg)
    }

    /// Compiles and registers a custom WGSL render pipeline under a `wgpu` validation error scope.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidArgument`], [`RaviaStatus::InvalidUtf8`], or [`RaviaStatus::ShaderCompileFailed`].
    pub fn create_pipeline(
        &mut self,
        device: &wgpu::Device,
        desc: &RaviaGpuPipelineDesc,
    ) -> Result<RaviaGpuPipelineHandle, RaviaStatus> {
        self.pass_resources.create_pipeline(device, desc)
    }

    /// Destroys a previously created custom WGSL render pipeline handle.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`] when `handle` is stale or unknown.
    pub fn destroy_pipeline(&mut self, handle: RaviaGpuPipelineHandle) -> Result<(), RaviaStatus> {
        self.pass_resources.destroy_pipeline(handle)
    }

    /// Creates a persistent GPU vertex or index buffer (`size` must be non-zero and 4-byte aligned).
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidArgument`] or [`RaviaStatus::RenderFailed`].
    pub fn create_buffer(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        usage: u32,
        size_bytes: u32,
        initial_data: Option<&[u8]>,
    ) -> Result<RaviaGpuBufferHandle, RaviaStatus> {
        self.pass_resources
            .create_buffer(device, queue, usage, size_bytes, initial_data)
    }

    /// Updates a slice of an existing GPU vertex or index buffer (4-byte aligned offset and length).
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`] or [`RaviaStatus::InvalidArgument`].
    pub fn update_buffer(
        &self,
        queue: &wgpu::Queue,
        handle: RaviaGpuBufferHandle,
        offset_bytes: u32,
        data: &[u8],
    ) -> Result<(), RaviaStatus> {
        self.pass_resources
            .update_buffer(queue, handle, offset_bytes, data)
    }

    /// Destroys a previously created GPU buffer handle.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`] when `handle` is stale or unknown.
    pub fn destroy_buffer(&mut self, handle: RaviaGpuBufferHandle) -> Result<(), RaviaStatus> {
        self.pass_resources.destroy_buffer(handle)?;
        self.compute_resources.invalidate_buffer(handle);
        Ok(())
    }

    /// Returns `true` when the active GPU device supports WGSL compute shaders with `>= 4` storage buffers.
    #[must_use]
    pub const fn supports_compute(&self) -> bool {
        self.compute_resources.supports_compute()
    }

    #[cfg(any(test, feature = "test-support"))]
    pub(crate) const fn override_compute_support(&mut self, supported: bool) {
        self.compute_resources.override_supports_compute(supported);
    }

    /// Compiles and registers a custom WGSL compute pipeline on `device`.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::Unsupported`], [`RaviaStatus::InvalidArgument`],
    /// [`RaviaStatus::NullPointer`], [`RaviaStatus::InvalidUtf8`], or [`RaviaStatus::ShaderCompileFailed`].
    pub fn create_compute_pipeline(
        &mut self,
        device: &wgpu::Device,
        desc: &RaviaGpuComputePipelineDesc,
    ) -> Result<RaviaGpuComputePipelineHandle, RaviaStatus> {
        self.compute_resources.create_compute_pipeline(device, desc)
    }

    /// Destroys a previously compiled custom WGSL compute pipeline.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`] when `handle` is stale or unknown.
    pub fn destroy_compute_pipeline(
        &mut self,
        handle: RaviaGpuComputePipelineHandle,
    ) -> Result<(), RaviaStatus> {
        self.compute_resources.destroy_compute_pipeline(handle)
    }

    /// Validates and immediately dispatches a custom WGSL compute pass on `device`/`queue`.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::Unsupported`], [`RaviaStatus::InvalidHandle`],
    /// [`RaviaStatus::InvalidArgument`], or [`RaviaStatus::RenderFailed`].
    pub fn dispatch_compute(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        cmd: &RaviaGpuComputeDispatchCmd,
        inline_uniforms: &[u8],
    ) -> Result<(), RaviaStatus> {
        self.compute_resources.dispatch_compute(
            device,
            queue,
            &self.pass_resources,
            cmd,
            inline_uniforms,
        )
    }

    /// Executes a batched custom offscreen render pass into `handle`.
    /// Returns `Ok(true)` if the viewport transitioned from unrendered to rendered (requiring full composite).
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`], [`RaviaStatus::InvalidArgument`], or [`RaviaStatus::RenderFailed`].
    pub fn execute_pass(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        handle: RaviaViewportHandle,
        pass_desc: &RaviaViewportPassDesc,
        commands: &[RaviaGpuDrawCmd],
        inline_uniforms: &[u8],
    ) -> Result<bool, RaviaStatus> {
        let idx = self.validate_index(handle)?;
        let slot = &mut self.slots[idx];
        let newly_rendered = self.pass_resources.execute_pass(
            device,
            queue,
            slot,
            pass_desc,
            commands,
            inline_uniforms,
        )?;
        Ok(newly_rendered)
    }

    pub(super) fn validate_index(&self, handle: RaviaViewportHandle) -> Result<usize, RaviaStatus> {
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

    fn slot_ref(&self, handle: RaviaViewportHandle) -> Option<&ViewportSlot> {
        if !handle.is_valid() {
            return None;
        }
        let slot = self.slots.get((handle.id - 1) as usize)?;
        (slot.active && slot.generation == handle.generation).then_some(slot)
    }

    pub(super) fn slot_mut(
        &mut self,
        handle: RaviaViewportHandle,
    ) -> Result<&mut ViewportSlot, RaviaStatus> {
        let idx = self.validate_index(handle)?;
        Ok(&mut self.slots[idx])
    }
}

const fn validate_options(options: RaviaViewportOptions) -> Result<(), RaviaStatus> {
    if options.depth_format > VIEWPORT_DEPTH_24_PLUS {
        return Err(RaviaStatus::InvalidArgument);
    }
    if options.sample_count > 1
        && (options.sample_count != VIEWPORT_MSAA_SAMPLES
            || (options.flags & VIEWPORT_FLAG_EXTERNAL_BACKING) != 0)
    {
        return Err(RaviaStatus::InvalidArgument);
    }
    let known_flags = VIEWPORT_FLAG_PREMULTIPLIED_ALPHA
        | VIEWPORT_FLAG_FLIP_Y
        | VIEWPORT_FLAG_EXTERNAL_BACKING
        | VIEWPORT_FLAG_PIXEL_CENTERED;
    if (options.flags & !known_flags) != 0 || options.reserved != 0 {
        return Err(RaviaStatus::InvalidArgument);
    }
    Ok(())
}

impl Drop for ViewportRegistry {
    fn drop(&mut self) {
        for slot in &mut self.slots {
            slot.detach_producer();
        }
    }
}
