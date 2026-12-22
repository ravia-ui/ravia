//! Custom WGSL compute pipelines and zero-GC dispatch execution for `<GpuViewport>` (`FX6`).
//!
//! Fixed `@group(0)` binding layout:
//! - `@binding(0)`: optional `var<uniform>` buffer (present iff `uniform_binding_size > 0`).
//! - `@binding(1..=storage_buffer_count)`: `var<storage, read|read_write>` buffers where bit `i`
//!   of `storage_buffer_read_only_mask` marks `@binding(i + 1)` read-only (`1`) vs read-write (`0`).

use std::num::NonZeroU64;

use crate::abi::RaviaStatus;
use crate::abi_viewport::{
    RaviaGpuBufferHandle, RaviaGpuComputeDispatchCmd, RaviaGpuComputePipelineDesc,
    RaviaGpuComputePipelineHandle, COMPUTE_READ_ONLY_VALID_MASK, GPU_BUFFER_USAGE_STORAGE,
    MAX_COMPUTE_STORAGE_BUFFERS,
};

use super::viewport_pass::ViewportPassResources;

/// Maximum per-dispatch inline uniform binding size (`16 KiB`).
const MAX_COMPUTE_UNIFORM_BYTES: u32 = 16 * 1024;

/// Maximum UTF-8 WGSL compute shader source size (`512 KiB`).
const MAX_WGSL_SOURCE_BYTES: u32 = 512 * 1024;

/// Maximum UTF-8 compute entry-point name length (`128 B`).
const MAX_ENTRY_NAME_BYTES: u32 = 128;

struct CachedComputeBindGroup {
    handles: [RaviaGpuBufferHandle; MAX_COMPUTE_STORAGE_BUFFERS as usize],
    uniform_slab_generation: u64,
    bind_group: wgpu::BindGroup,
}

struct ComputePipelineSlot {
    active: bool,
    generation: u32,
    pipeline: Option<wgpu::ComputePipeline>,
    storage_buffer_count: u32,
    storage_buffer_read_only_mask: u32,
    uniform_binding_size: u32,
    aligned_uniform_window: u64,
    bind_group_layout: Option<wgpu::BindGroupLayout>,
    cached_bind_group: Option<CachedComputeBindGroup>,
}

/// Generational registry of custom WGSL compute pipelines and reusable uniform staging buffer.
pub(super) struct ViewportComputeResources {
    pipelines: Vec<ComputePipelineSlot>,
    uniform_buffer: wgpu::Buffer,
    uniform_capacity: u64,
    uniform_slab_generation: u64,
    uniform_scratch: Vec<u8>,
    uniform_min_align: u64,
    max_uniform_binding_size: u64,
    max_workgroups_per_dim: u32,
    supports_compute: bool,
}

impl ViewportComputeResources {
    #[must_use]
    pub(super) fn new(device: &wgpu::Device) -> Self {
        let limits = device.limits();
        let uniform_min_align = u64::from(limits.min_uniform_buffer_offset_alignment.max(256));
        let max_uniform_binding_size = u64::from(limits.max_uniform_buffer_binding_size);
        let max_workgroups_per_dim = limits.max_compute_workgroups_per_dimension;
        let supports_compute = max_workgroups_per_dim > 0
            && limits.max_storage_buffers_per_shader_stage >= MAX_COMPUTE_STORAGE_BUFFERS;

        let initial_cap = uniform_min_align.max(256);
        let uniform_buffer = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("ravia_vp_compute_uniform_slab"),
            size: initial_cap,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });

        Self {
            pipelines: Vec::new(),
            uniform_buffer,
            uniform_capacity: initial_cap,
            uniform_slab_generation: 1,
            uniform_scratch: Vec::with_capacity(256),
            uniform_min_align,
            max_uniform_binding_size,
            max_workgroups_per_dim,
            supports_compute,
        }
    }

    #[must_use]
    pub(super) const fn supports_compute(&self) -> bool {
        self.supports_compute
    }

    #[cfg(test)]
    pub(super) const fn override_supports_compute(&mut self, supported: bool) {
        self.supports_compute = supported;
    }

    /// Compiles and registers a custom WGSL compute pipeline on `device`.
    ///
    /// # Safety
    /// `desc.wgsl_utf8` and `desc.entry_utf8` must be valid for `desc.wgsl_len` and `desc.entry_len` bytes.
    #[allow(clippy::too_many_lines)]
    pub(super) fn create_compute_pipeline(
        &mut self,
        device: &wgpu::Device,
        desc: &RaviaGpuComputePipelineDesc,
    ) -> Result<RaviaGpuComputePipelineHandle, RaviaStatus> {
        if !self.supports_compute {
            return Err(RaviaStatus::Unsupported);
        }
        if desc.reserved != 0 || desc.storage_buffer_count > MAX_COMPUTE_STORAGE_BUFFERS {
            return Err(RaviaStatus::InvalidArgument);
        }
        let active_ro_mask = if desc.storage_buffer_count == 0 {
            0
        } else {
            (1u32 << desc.storage_buffer_count) - 1
        };
        if (desc.storage_buffer_read_only_mask & !COMPUTE_READ_ONLY_VALID_MASK) != 0
            || (desc.storage_buffer_read_only_mask & !active_ro_mask) != 0
        {
            return Err(RaviaStatus::InvalidArgument);
        }
        if desc.uniform_binding_size > MAX_COMPUTE_UNIFORM_BYTES
            || u64::from(desc.uniform_binding_size) > self.max_uniform_binding_size
        {
            return Err(RaviaStatus::InvalidArgument);
        }

        let wgsl = read_utf8_slice(desc.wgsl_utf8, desc.wgsl_len, MAX_WGSL_SOURCE_BYTES)?;
        let entry = read_utf8_slice(desc.entry_utf8, desc.entry_len, MAX_ENTRY_NAME_BYTES)?;

        let aligned_window = if desc.uniform_binding_size > 0 {
            align_up(u64::from(desc.uniform_binding_size), 16)
        } else {
            0
        };
        if aligned_window > self.uniform_capacity {
            let next_cap = aligned_window
                .next_power_of_two()
                .max(self.uniform_min_align);
            self.grow_uniform_slab(device, next_cap)?;
        }

        let mut bgl_entries: Vec<wgpu::BindGroupLayoutEntry> =
            Vec::with_capacity((desc.storage_buffer_count as usize) + 1);
        if desc.uniform_binding_size > 0 {
            bgl_entries.push(wgpu::BindGroupLayoutEntry {
                binding: 0,
                visibility: wgpu::ShaderStages::COMPUTE,
                ty: wgpu::BindingType::Buffer {
                    ty: wgpu::BufferBindingType::Uniform,
                    has_dynamic_offset: false,
                    min_binding_size: NonZeroU64::new(u64::from(desc.uniform_binding_size)),
                },
                count: None,
            });
        }
        for i in 0..desc.storage_buffer_count {
            let read_only = ((desc.storage_buffer_read_only_mask >> i) & 1) != 0;
            bgl_entries.push(wgpu::BindGroupLayoutEntry {
                binding: i + 1,
                visibility: wgpu::ShaderStages::COMPUTE,
                ty: wgpu::BindingType::Buffer {
                    ty: wgpu::BufferBindingType::Storage { read_only },
                    has_dynamic_offset: false,
                    min_binding_size: None,
                },
                count: None,
            });
        }

        device.push_error_scope(wgpu::ErrorFilter::Validation);
        let bind_group_layout = if bgl_entries.is_empty() {
            None
        } else {
            Some(
                device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
                    label: Some("ravia_vp_compute_bgl"),
                    entries: &bgl_entries,
                }),
            )
        };

        let shader = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("ravia_vp_compute_wgsl"),
            source: wgpu::ShaderSource::Wgsl(wgsl.into()),
        });

        let bgl_slice: [&wgpu::BindGroupLayout; 1];
        let bgl_refs: &[&wgpu::BindGroupLayout] = if let Some(ref bgl) = bind_group_layout {
            bgl_slice = [bgl];
            &bgl_slice
        } else {
            &[]
        };
        let pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("ravia_vp_compute_pipeline_layout"),
            bind_group_layouts: bgl_refs,
            push_constant_ranges: &[],
        });

        let _compiling = crate::native_heap::Compiling;
        let pipeline = device.create_compute_pipeline(&wgpu::ComputePipelineDescriptor {
            label: Some("ravia_vp_compute_pipeline"),
            layout: Some(&pipeline_layout),
            module: &shader,
            entry_point: Some(entry),
            compilation_options: wgpu::PipelineCompilationOptions::default(),
            cache: None,
        });

        if pollster::block_on(device.pop_error_scope()).is_some() {
            return Err(RaviaStatus::ShaderCompileFailed);
        }

        for (idx, slot) in self.pipelines.iter_mut().enumerate() {
            if !slot.active {
                slot.active = true;
                slot.generation = slot.generation.wrapping_add(1).max(1);
                slot.pipeline = Some(pipeline);
                slot.storage_buffer_count = desc.storage_buffer_count;
                slot.storage_buffer_read_only_mask = desc.storage_buffer_read_only_mask;
                slot.uniform_binding_size = desc.uniform_binding_size;
                slot.aligned_uniform_window = aligned_window;
                slot.bind_group_layout = bind_group_layout;
                slot.cached_bind_group = None;
                return Ok(RaviaGpuComputePipelineHandle {
                    id: (idx as u32) + 1,
                    generation: slot.generation,
                });
            }
        }

        let id = u32::try_from(self.pipelines.len() + 1).map_err(|_| RaviaStatus::OutOfMemory)?;
        self.pipelines.push(ComputePipelineSlot {
            active: true,
            generation: 1,
            pipeline: Some(pipeline),
            storage_buffer_count: desc.storage_buffer_count,
            storage_buffer_read_only_mask: desc.storage_buffer_read_only_mask,
            uniform_binding_size: desc.uniform_binding_size,
            aligned_uniform_window: aligned_window,
            bind_group_layout,
            cached_bind_group: None,
        });
        Ok(RaviaGpuComputePipelineHandle { id, generation: 1 })
    }

    pub(super) fn destroy_compute_pipeline(
        &mut self,
        handle: RaviaGpuComputePipelineHandle,
    ) -> Result<(), RaviaStatus> {
        let idx = self.validate_pipeline_index(handle)?;
        let slot = &mut self.pipelines[idx];
        slot.active = false;
        slot.pipeline = None;
        slot.bind_group_layout = None;
        slot.cached_bind_group = None;
        Ok(())
    }

    /// Evicts any cached compute bind group referencing `handle` so destroyed/reused GPU buffers
    /// can never be aliased across generations.
    pub(super) fn invalidate_buffer(&mut self, handle: RaviaGpuBufferHandle) {
        if !handle.is_valid() {
            return;
        }
        for slot in &mut self.pipelines {
            if !slot.active {
                continue;
            }
            let count = slot.storage_buffer_count as usize;
            if let Some(ref cached) = slot.cached_bind_group {
                if cached.handles[..count].contains(&handle) {
                    slot.cached_bind_group = None;
                }
            }
        }
    }

    /// Validates and immediately dispatches a WGSL compute pass on `device`/`queue`.
    #[allow(clippy::too_many_lines)]
    pub(super) fn dispatch_compute(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        pass_resources: &ViewportPassResources,
        cmd: &RaviaGpuComputeDispatchCmd,
        inline_uniforms: &[u8],
    ) -> Result<(), RaviaStatus> {
        if !self.supports_compute {
            return Err(RaviaStatus::Unsupported);
        }
        let p_idx = self.validate_pipeline_index(cmd.pipeline)?;
        let expected_storage_count = self.pipelines[p_idx].storage_buffer_count;
        let ro_mask = self.pipelines[p_idx].storage_buffer_read_only_mask;
        let expected_uniform_size = self.pipelines[p_idx].uniform_binding_size;
        let aligned_window = self.pipelines[p_idx].aligned_uniform_window;

        if cmd.storage_buffer_count != expected_storage_count {
            return Err(RaviaStatus::InvalidArgument);
        }
        if cmd.workgroups_x > self.max_workgroups_per_dim
            || cmd.workgroups_y > self.max_workgroups_per_dim
            || cmd.workgroups_z > self.max_workgroups_per_dim
        {
            return Err(RaviaStatus::InvalidArgument);
        }

        // Validate uniform slice exact match.
        let uniform_slice = if expected_uniform_size == 0 {
            if cmd.uniform_len != 0 {
                return Err(RaviaStatus::InvalidArgument);
            }
            &[][..]
        } else {
            if cmd.uniform_len != expected_uniform_size {
                return Err(RaviaStatus::InvalidArgument);
            }
            let u_start = cmd.uniform_offset as usize;
            let u_end = u_start
                .checked_add(cmd.uniform_len as usize)
                .ok_or(RaviaStatus::InvalidArgument)?;
            if u_end > inline_uniforms.len() {
                return Err(RaviaStatus::InvalidArgument);
            }
            &inline_uniforms[u_start..u_end]
        };

        let all_handles = [
            cmd.storage_buffer0,
            cmd.storage_buffer1,
            cmd.storage_buffer2,
            cmd.storage_buffer3,
        ];
        let count = expected_storage_count as usize;

        // Pre-validate every storage buffer handle, `STORAGE` usage, and read-write aliasing.
        let mut resolved_bufs: [Option<&wgpu::Buffer>; MAX_COMPUTE_STORAGE_BUFFERS as usize] =
            [None; MAX_COMPUTE_STORAGE_BUFFERS as usize];
        for i in 0..count {
            let h = all_handles[i];
            let (buf, usage) = pass_resources.buffer_for_compute(h)?;
            if (usage & GPU_BUFFER_USAGE_STORAGE) == 0 {
                return Err(RaviaStatus::InvalidArgument);
            }
            let i_read_only = ((ro_mask >> i) & 1) != 0;
            for (j, prev) in all_handles.iter().enumerate().take(i) {
                if *prev == h {
                    let j_read_only = ((ro_mask >> j) & 1) != 0;
                    if !i_read_only || !j_read_only {
                        return Err(RaviaStatus::InvalidArgument);
                    }
                }
            }
            resolved_bufs[i] = Some(buf);
        }

        // Zero workgroups on any axis is a valid post-validation no-op.
        if cmd.workgroups_x == 0 || cmd.workgroups_y == 0 || cmd.workgroups_z == 0 {
            return Ok(());
        }

        // Upload inline uniforms (padded to 4-byte multiple for `queue.write_buffer`).
        if !uniform_slice.is_empty() {
            self.uniform_scratch.clear();
            self.uniform_scratch.extend_from_slice(uniform_slice);
            let padded_len = align_up(self.uniform_scratch.len() as u64, 4) as usize;
            if self.uniform_scratch.len() < padded_len {
                self.uniform_scratch.resize(padded_len, 0);
            }
            queue.write_buffer(&self.uniform_buffer, 0, &self.uniform_scratch);
        }

        let slab_gen = self.uniform_slab_generation;
        let slot = &mut self.pipelines[p_idx];
        let needs_bind_group = slot.bind_group_layout.is_some();

        device.push_error_scope(wgpu::ErrorFilter::Validation);
        let mut rebuilt_bind_group = false;
        if needs_bind_group {
            let cache_hit = slot.cached_bind_group.as_ref().is_some_and(|c| {
                c.uniform_slab_generation == slab_gen && c.handles[..count] == all_handles[..count]
            });
            if !cache_hit {
                let Some(bgl) = slot.bind_group_layout.as_ref() else {
                    let _ = pollster::block_on(device.pop_error_scope());
                    return Err(RaviaStatus::RenderFailed);
                };
                let mut entries: Vec<wgpu::BindGroupEntry<'_>> = Vec::with_capacity(count + 1);
                if expected_uniform_size > 0 {
                    entries.push(wgpu::BindGroupEntry {
                        binding: 0,
                        resource: wgpu::BindingResource::Buffer(wgpu::BufferBinding {
                            buffer: &self.uniform_buffer,
                            offset: 0,
                            size: NonZeroU64::new(aligned_window),
                        }),
                    });
                }
                for (i, buf_opt) in resolved_bufs.iter().enumerate().take(count) {
                    let Some(buf) = buf_opt else {
                        let _ = pollster::block_on(device.pop_error_scope());
                        return Err(RaviaStatus::InvalidHandle);
                    };
                    entries.push(wgpu::BindGroupEntry {
                        binding: (i as u32) + 1,
                        resource: buf.as_entire_binding(),
                    });
                }
                let bg = device.create_bind_group(&wgpu::BindGroupDescriptor {
                    label: Some("ravia_vp_compute_bg"),
                    layout: bgl,
                    entries: &entries,
                });
                let mut key_handles =
                    [RaviaGpuBufferHandle::NONE; MAX_COMPUTE_STORAGE_BUFFERS as usize];
                key_handles[..count].copy_from_slice(&all_handles[..count]);
                slot.cached_bind_group = Some(CachedComputeBindGroup {
                    handles: key_handles,
                    uniform_slab_generation: slab_gen,
                    bind_group: bg,
                });
                rebuilt_bind_group = true;
            }
        }

        let Some(pipeline) = slot.pipeline.as_ref() else {
            let _ = pollster::block_on(device.pop_error_scope());
            return Err(RaviaStatus::InvalidHandle);
        };
        let mut encoder = device.create_command_encoder(&wgpu::CommandEncoderDescriptor {
            label: Some("ravia_vp_compute_encoder"),
        });
        {
            let mut cpass = encoder.begin_compute_pass(&wgpu::ComputePassDescriptor {
                label: Some("ravia_vp_compute_pass"),
                timestamp_writes: None,
            });
            cpass.set_pipeline(pipeline);
            if let Some(ref cached) = slot.cached_bind_group {
                cpass.set_bind_group(0, &cached.bind_group, &[]);
            }
            cpass.dispatch_workgroups(cmd.workgroups_x, cmd.workgroups_y, cmd.workgroups_z);
        }
        queue.submit(std::iter::once(encoder.finish()));

        if pollster::block_on(device.pop_error_scope()).is_some() {
            if rebuilt_bind_group {
                slot.cached_bind_group = None;
            }
            return Err(RaviaStatus::RenderFailed);
        }
        Ok(())
    }

    fn grow_uniform_slab(
        &mut self,
        device: &wgpu::Device,
        new_cap: u64,
    ) -> Result<(), RaviaStatus> {
        if new_cap > device.limits().max_buffer_size {
            return Err(RaviaStatus::OutOfMemory);
        }
        self.uniform_buffer = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("ravia_vp_compute_uniform_slab"),
            size: new_cap,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        self.uniform_capacity = new_cap;
        self.uniform_slab_generation = self.uniform_slab_generation.wrapping_add(1).max(1);
        for slot in &mut self.pipelines {
            slot.cached_bind_group = None;
        }
        Ok(())
    }

    fn validate_pipeline_index(
        &self,
        handle: RaviaGpuComputePipelineHandle,
    ) -> Result<usize, RaviaStatus> {
        if !handle.is_valid() {
            return Err(RaviaStatus::InvalidHandle);
        }
        let idx = (handle.id - 1) as usize;
        let Some(slot) = self.pipelines.get(idx) else {
            return Err(RaviaStatus::InvalidHandle);
        };
        if !slot.active || slot.generation != handle.generation {
            return Err(RaviaStatus::InvalidHandle);
        }
        Ok(idx)
    }
}

fn read_utf8_slice<'a>(ptr: *const u8, len: u32, max_len: u32) -> Result<&'a str, RaviaStatus> {
    if len == 0 || len > max_len {
        return Err(RaviaStatus::InvalidArgument);
    }
    if ptr.is_null() {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null pointer and caller guarantees `len` readable UTF-8 bytes for this FFI call.
    let bytes = unsafe { std::slice::from_raw_parts(ptr, len as usize) };
    std::str::from_utf8(bytes).map_err(|_| RaviaStatus::InvalidUtf8)
}

#[inline]
const fn align_up(value: u64, align: u64) -> u64 {
    if align <= 1 {
        return value;
    }
    value.div_ceil(align) * align
}
