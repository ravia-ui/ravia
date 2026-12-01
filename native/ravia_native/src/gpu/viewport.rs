//! Offscreen `<GpuViewport>` texture registry, VRAM budget enforcement, background purge,
//! and internal [`ViewportProducer`] trait for `M3b` (`<Video>`) and `M3c` (`MapLibre`).

use crate::abi::RaviaStatus;
use crate::abi_viewport::{
    RaviaGpuBufferHandle, RaviaGpuDrawCmd, RaviaGpuPipelineDesc, RaviaGpuPipelineHandle,
    RaviaViewportHandle, RaviaViewportOptions, RaviaViewportPassDesc, RaviaViewportStats,
    VIEWPORT_DEPTH_24_PLUS, VIEWPORT_DEPTH_NONE, VIEWPORT_FLAG_FLIP_Y,
    VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
};

use super::viewport_pass::ViewportPassResources;

/// Default desktop offscreen viewport VRAM budget (`64 MiB`).
pub const DEFAULT_VIEWPORT_BUDGET_BYTES: u64 = 64 * 1024 * 1024;

/// Minimum configurable viewport VRAM budget (`4 KiB`).
const MIN_VIEWPORT_BUDGET_BYTES: u64 = 4 * 1024;

/// Internal Rust-side offscreen GPU producer hook powering future `M3b` (`<Video>`) and
/// `M3c` (`MapLibre`) integrations on the shared `wgpu::Device` without extra copies.
pub trait ViewportProducer {
    /// Renders directly into the viewport's offscreen `color_view` (and optional `Depth24Plus` `depth_view`).
    ///
    /// # Errors
    /// Returns a structured [`RaviaStatus`] error code on failure.
    #[allow(clippy::too_many_arguments)]
    fn render(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        encoder: &mut wgpu::CommandEncoder,
        color_view: &wgpu::TextureView,
        depth_view: Option<&wgpu::TextureView>,
        width_px: u32,
        height_px: u32,
        dpi_scale: f32,
    ) -> Result<(), RaviaStatus>;

    /// Notifies the producer that offscreen color/depth textures were purged (e.g., mobile background).
    fn on_surface_purged(&mut self) {}
}

/// Resolved offscreen viewport metadata used by `SharedRenderer` during single-pass compositing.
pub struct ResolvedViewport<'a> {
    /// `@group(1)` bind group referencing the offscreen `Rgba8Unorm` texture view.
    pub bind_group: &'a wgpu::BindGroup,
    /// `true` when offscreen pixels use premultiplied alpha.
    pub premultiplied_alpha: bool,
    /// `true` when vertical UVs should be inverted (`v0 = 1.0, v1 = 0.0`).
    pub flip_y: bool,
}

pub(super) struct ViewportSlot {
    pub(super) active: bool,
    pub(super) generation: u32,
    pub(super) options: RaviaViewportOptions,
    pub(super) width: u32,
    pub(super) height: u32,
    pub(super) byte_size: u64,
    pub(super) color_texture: Option<wgpu::Texture>,
    pub(super) color_view: Option<wgpu::TextureView>,
    pub(super) depth_texture: Option<wgpu::Texture>,
    pub(super) depth_view: Option<wgpu::TextureView>,
    pub(super) bind_group: Option<wgpu::BindGroup>,
    pub(super) has_rendered: bool,
    pub(super) producer: Option<Box<dyn ViewportProducer>>,
}

struct AllocatedBacking {
    color_texture: wgpu::Texture,
    color_view: wgpu::TextureView,
    bind_group: wgpu::BindGroup,
    depth_texture: Option<wgpu::Texture>,
    depth_view: Option<wgpu::TextureView>,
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
            width: 0,
            height: 0,
            byte_size: 0,
            color_texture: None,
            color_view: None,
            depth_texture: None,
            depth_view: None,
            bind_group: None,
            has_rendered: false,
            producer: None,
        }
    }

    pub(super) const fn has_depth(&self) -> bool {
        self.options.depth_format == VIEWPORT_DEPTH_24_PLUS
    }

    fn drop_textures(&mut self) -> u64 {
        let freed = self.byte_size;
        if let Some(color) = self.color_texture.take() {
            color.destroy();
        }
        self.color_view = None;
        if let Some(depth) = self.depth_texture.take() {
            depth.destroy();
        }
        self.depth_view = None;
        self.bind_group = None;
        self.width = 0;
        self.height = 0;
        self.byte_size = 0;
        self.has_rendered = false;
        if let Some(prod) = self.producer.as_mut() {
            prod.on_surface_purged();
        }
        freed
    }
}

#[cfg(test)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum ViewportAllocFault {
    None,
    FailNextColor,
    FailNextColorView,
    FailNextBindGroup,
    FailNextDepth,
    FailNextDepthView,
}

/// Bounded generational registry of offscreen `<GpuViewport>` targets, custom WGSL pipelines,
/// and GPU vertex/index buffers owned by [`super::SharedRenderer`].
pub struct ViewportRegistry {
    budget_bytes: u64,
    resident_bytes: u64,
    pending_retirement_bytes: u64,
    max_texture_dim: u32,
    slots: Vec<ViewportSlot>,
    active_count: u32,
    allocated_texture_count: u32,
    pass_resources: ViewportPassResources,
    #[cfg(test)]
    alloc_fault: ViewportAllocFault,
    #[cfg(test)]
    retire_wait_count: u64,
}

impl ViewportRegistry {
    /// Creates an empty viewport registry with default `64 MiB` VRAM budget.
    #[must_use]
    pub fn new(device: &wgpu::Device) -> Self {
        Self {
            budget_bytes: DEFAULT_VIEWPORT_BUDGET_BYTES,
            resident_bytes: 0,
            pending_retirement_bytes: 0,
            max_texture_dim: device.limits().max_texture_dimension_2d,
            slots: Vec::new(),
            active_count: 0,
            allocated_texture_count: 0,
            pass_resources: ViewportPassResources::new(device),
            #[cfg(test)]
            alloc_fault: ViewportAllocFault::None,
            #[cfg(test)]
            retire_wait_count: 0,
        }
    }

    #[cfg(test)]
    pub(crate) const fn inject_alloc_fault(&mut self, fault: ViewportAllocFault) {
        self.alloc_fault = fault;
    }

    #[cfg(test)]
    pub(crate) const fn pending_retirement_bytes(&self) -> u64 {
        self.pending_retirement_bytes
    }

    #[cfg(test)]
    pub(crate) const fn retire_wait_count(&self) -> u64 {
        self.retire_wait_count
    }

    /// Synchronously retires in-flight GPU work referencing recently destroyed/purged viewport
    /// textures so their physical memory is reclaimed before reuse.
    pub fn retire_pending(&mut self, device: &wgpu::Device) {
        if self.pending_retirement_bytes > 0 {
            device.poll(wgpu::Maintain::Wait);
            self.pending_retirement_bytes = 0;
            #[cfg(test)]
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
    /// Returns [`RaviaStatus::InvalidArgument`] if `options` contains unsupported fields.
    pub fn create_viewport(
        &mut self,
        options: RaviaViewportOptions,
    ) -> Result<RaviaViewportHandle, RaviaStatus> {
        validate_options(options)?;
        let normalized = RaviaViewportOptions {
            depth_format: options.depth_format,
            sample_count: 1,
            flags: options.flags,
            reserved: 0,
        };

        for (idx, slot) in self.slots.iter_mut().enumerate() {
            if !slot.active {
                slot.active = true;
                slot.generation = slot.generation.wrapping_add(1).max(1);
                slot.options = normalized;
                slot.has_rendered = false;
                slot.producer = None;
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
        self.slots.push(slot);
        self.active_count += 1;
        Ok(RaviaViewportHandle { id, generation: 1 })
    }

    /// Attaches an internal Rust [`ViewportProducer`] to a live viewport handle (`M3b`/`M3c`).
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`] if `handle` is stale or unknown.
    pub fn set_producer(
        &mut self,
        handle: RaviaViewportHandle,
        producer: Box<dyn ViewportProducer>,
    ) -> Result<(), RaviaStatus> {
        let slot = self.slot_mut(handle)?;
        slot.producer = Some(producer);
        Ok(())
    }

    /// Executes an attached Rust [`ViewportProducer`] directly into the viewport's offscreen target.
    /// Returns `Ok(true)` if the viewport transitioned from unrendered to rendered.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`], [`RaviaStatus::InvalidArgument`], or producer error.
    pub fn execute_producer(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        handle: RaviaViewportHandle,
        dpi_scale: f32,
    ) -> Result<bool, RaviaStatus> {
        if !dpi_scale.is_finite() || dpi_scale <= 0.0 {
            return Err(RaviaStatus::InvalidArgument);
        }
        let slot = self.slot_mut(handle)?;
        let Some(color_view) = slot.color_view.as_ref() else {
            return Err(RaviaStatus::InvalidArgument);
        };
        let depth_view = slot.depth_view.as_ref();
        let width_px = slot.width;
        let height_px = slot.height;
        let Some(producer) = slot.producer.as_mut() else {
            return Err(RaviaStatus::InvalidHandle);
        };

        let mut encoder = device.create_command_encoder(&wgpu::CommandEncoderDescriptor {
            label: Some("ravia_viewport_producer_encoder"),
        });
        device.push_error_scope(wgpu::ErrorFilter::Validation);
        let res = producer.render(
            device,
            queue,
            &mut encoder,
            color_view,
            depth_view,
            width_px,
            height_px,
            dpi_scale,
        );
        if let Err(err) = res {
            let _ = pollster::block_on(device.pop_error_scope());
            return Err(err);
        }
        queue.submit(std::iter::once(encoder.finish()));
        if pollster::block_on(device.pop_error_scope()).is_some() {
            return Err(RaviaStatus::RenderFailed);
        }

        let newly_rendered = !slot.has_rendered;
        slot.has_rendered = true;
        Ok(newly_rendered)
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
        if physical_width == 0
            || physical_height == 0
            || physical_width > self.max_texture_dim
            || physical_height > self.max_texture_dim
        {
            return Err(RaviaStatus::InvalidArgument);
        }

        let idx = self.validate_index(handle)?;
        let (has_depth, same_size, old_bytes, mut had_texture) = {
            let slot = &self.slots[idx];
            (
                slot.has_depth(),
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

        let color_bytes = u64::from(physical_width) * u64::from(physical_height) * 4;
        let depth_bytes = if has_depth { color_bytes } else { 0 };
        let new_bytes = color_bytes
            .checked_add(depth_bytes)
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
            let freed = self.slots[idx].drop_textures();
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

        #[cfg(test)]
        let fault = std::mem::replace(&mut self.alloc_fault, ViewportAllocFault::None);
        let backing = match Self::allocate_backing(
            device,
            standalone_layout,
            physical_width,
            physical_height,
            has_depth,
            #[cfg(test)]
            fault,
        ) {
            Ok(b) => b,
            Err(status) => {
                // Keep native and managed accounting strictly coherent on allocation failure:
                // explicitly discard any surviving old backing and invalidate cached frames.
                if had_texture {
                    let freed = self.slots[idx].drop_textures();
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

    fn run_oom_scoped<T>(
        device: &wgpu::Device,
        op: impl FnOnce() -> T,
        #[cfg(test)] inject_oom: bool,
    ) -> (T, bool) {
        device.push_error_scope(wgpu::ErrorFilter::OutOfMemory);
        let val = op();
        let oom = pollster::block_on(device.pop_error_scope()).is_some();
        #[cfg(test)]
        let oom = oom || inject_oom;
        (val, oom)
    }

    fn allocate_backing(
        device: &wgpu::Device,
        standalone_layout: &wgpu::BindGroupLayout,
        physical_width: u32,
        physical_height: u32,
        has_depth: bool,
        #[cfg(test)] fault: ViewportAllocFault,
    ) -> Result<AllocatedBacking, RaviaStatus> {
        // Scope and verify every fallible GPU resource allocation before passing its result
        // downstream, preventing uncaptured OOM or secondary validation panics.
        let (color_texture, color_oom) = Self::run_oom_scoped(
            device,
            || {
                device.create_texture(&wgpu::TextureDescriptor {
                    label: Some("ravia_viewport_color"),
                    size: wgpu::Extent3d {
                        width: physical_width,
                        height: physical_height,
                        depth_or_array_layers: 1,
                    },
                    mip_level_count: 1,
                    sample_count: 1,
                    dimension: wgpu::TextureDimension::D2,
                    format: wgpu::TextureFormat::Rgba8Unorm,
                    usage: wgpu::TextureUsages::RENDER_ATTACHMENT
                        | wgpu::TextureUsages::TEXTURE_BINDING
                        | wgpu::TextureUsages::COPY_DST,
                    view_formats: &[],
                })
            },
            #[cfg(test)]
            (fault == ViewportAllocFault::FailNextColor),
        );
        if color_oom {
            color_texture.destroy();
            return Err(RaviaStatus::OutOfMemory);
        }

        let (color_view, view_oom) = Self::run_oom_scoped(
            device,
            || color_texture.create_view(&wgpu::TextureViewDescriptor::default()),
            #[cfg(test)]
            (fault == ViewportAllocFault::FailNextColorView),
        );
        if view_oom {
            color_texture.destroy();
            return Err(RaviaStatus::OutOfMemory);
        }

        let (bind_group, bg_oom) = Self::run_oom_scoped(
            device,
            || {
                device.create_bind_group(&wgpu::BindGroupDescriptor {
                    label: Some("ravia_viewport_bind_group"),
                    layout: standalone_layout,
                    entries: &[wgpu::BindGroupEntry {
                        binding: 0,
                        resource: wgpu::BindingResource::TextureView(&color_view),
                    }],
                })
            },
            #[cfg(test)]
            (fault == ViewportAllocFault::FailNextBindGroup),
        );
        if bg_oom {
            color_texture.destroy();
            return Err(RaviaStatus::OutOfMemory);
        }

        let (depth_texture, depth_view) = if has_depth {
            match Self::allocate_depth_backing(
                device,
                physical_width,
                physical_height,
                #[cfg(test)]
                fault,
            ) {
                Ok((depth, view)) => (Some(depth), Some(view)),
                Err(status) => {
                    color_texture.destroy();
                    return Err(status);
                }
            }
        } else {
            (None, None)
        };

        Ok(AllocatedBacking {
            color_texture,
            color_view,
            bind_group,
            depth_texture,
            depth_view,
        })
    }

    fn allocate_depth_backing(
        device: &wgpu::Device,
        physical_width: u32,
        physical_height: u32,
        #[cfg(test)] fault: ViewportAllocFault,
    ) -> Result<(wgpu::Texture, wgpu::TextureView), RaviaStatus> {
        let (depth, depth_oom) = Self::run_oom_scoped(
            device,
            || {
                device.create_texture(&wgpu::TextureDescriptor {
                    label: Some("ravia_viewport_depth"),
                    size: wgpu::Extent3d {
                        width: physical_width,
                        height: physical_height,
                        depth_or_array_layers: 1,
                    },
                    mip_level_count: 1,
                    sample_count: 1,
                    dimension: wgpu::TextureDimension::D2,
                    format: wgpu::TextureFormat::Depth24Plus,
                    usage: wgpu::TextureUsages::RENDER_ATTACHMENT,
                    view_formats: &[],
                })
            },
            #[cfg(test)]
            (fault == ViewportAllocFault::FailNextDepth),
        );
        if depth_oom {
            depth.destroy();
            return Err(RaviaStatus::OutOfMemory);
        }

        let (view, depth_view_oom) = Self::run_oom_scoped(
            device,
            || depth.create_view(&wgpu::TextureViewDescriptor::default()),
            #[cfg(test)]
            (fault == ViewportAllocFault::FailNextDepthView),
        );
        if depth_view_oom {
            depth.destroy();
            return Err(RaviaStatus::OutOfMemory);
        }

        Ok((depth, view))
    }

    /// Destroys a viewport handle and frees its offscreen GPU textures immediately.
    /// Returns `Ok(true)` if the destroyed viewport had an allocated texture (invalidating cached frames).
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`] when `handle` is stale or unknown.
    pub fn destroy_viewport(&mut self, handle: RaviaViewportHandle) -> Result<bool, RaviaStatus> {
        let idx = self.validate_index(handle)?;
        let slot = &mut self.slots[idx];
        let had_texture = slot.color_texture.is_some();
        let freed = slot.drop_textures();
        slot.active = false;
        slot.producer = None;
        self.resident_bytes = self.resident_bytes.saturating_sub(freed);
        self.pending_retirement_bytes = self.pending_retirement_bytes.saturating_add(freed);
        self.active_count = self.active_count.saturating_sub(1);
        if had_texture {
            self.allocated_texture_count = self.allocated_texture_count.saturating_sub(1);
        }
        Ok(had_texture)
    }

    /// Purges all allocated offscreen viewport textures (mobile background / critical memory hook).
    /// Preserves logical viewport handles, compiled WGSL pipelines, and GPU buffers so foreground
    /// resume reallocates cleanly. Returns `true` if any texture was purged.
    pub fn purge_textures(&mut self, _aggressive: bool) -> bool {
        let mut purged_any = false;
        for slot in &mut self.slots {
            if slot.active && slot.color_texture.is_some() {
                let freed = slot.drop_textures();
                self.resident_bytes = self.resident_bytes.saturating_sub(freed);
                self.pending_retirement_bytes = self.pending_retirement_bytes.saturating_add(freed);
                self.allocated_texture_count = self.allocated_texture_count.saturating_sub(1);
                purged_any = true;
            }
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
            premultiplied_alpha: (slot.options.flags & VIEWPORT_FLAG_PREMULTIPLIED_ALPHA) != 0,
            flip_y: (slot.options.flags & VIEWPORT_FLAG_FLIP_Y) != 0,
        })
    }

    /// Looks up the `@group(1)` bind group for a live viewport handle (or `None` when purged/missing).
    #[must_use]
    pub fn bind_group(&self, handle: RaviaViewportHandle) -> Option<&wgpu::BindGroup> {
        let slot = self.slot_ref(handle)?;
        slot.bind_group.as_ref()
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
        self.pass_resources.destroy_buffer(handle)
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

    fn validate_index(&self, handle: RaviaViewportHandle) -> Result<usize, RaviaStatus> {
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

    fn slot_mut(&mut self, handle: RaviaViewportHandle) -> Result<&mut ViewportSlot, RaviaStatus> {
        let idx = self.validate_index(handle)?;
        Ok(&mut self.slots[idx])
    }
}

const fn validate_options(options: RaviaViewportOptions) -> Result<(), RaviaStatus> {
    if options.depth_format > VIEWPORT_DEPTH_24_PLUS {
        return Err(RaviaStatus::InvalidArgument);
    }
    if options.sample_count > 1 {
        return Err(RaviaStatus::InvalidArgument);
    }
    let known_flags = VIEWPORT_FLAG_PREMULTIPLIED_ALPHA | VIEWPORT_FLAG_FLIP_Y;
    if (options.flags & !known_flags) != 0 || options.reserved != 0 {
        return Err(RaviaStatus::InvalidArgument);
    }
    Ok(())
}
