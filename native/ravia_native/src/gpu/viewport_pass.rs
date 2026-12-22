//! Custom WGSL render pipeline compilation, persistent vertex/index GPU buffers, dynamic-offset
//! uniform staging slab, and strict `wgpu 24` validated offscreen pass execution.

use std::num::NonZeroU64;

use crate::abi::RaviaStatus;
use crate::abi_viewport::{
    RaviaGpuBufferHandle, RaviaGpuDrawCmd, RaviaGpuPipelineDesc, RaviaGpuPipelineHandle,
    RaviaViewportPassDesc, BLEND_MODE_ADDITIVE, BLEND_MODE_ALPHA, BLEND_MODE_PREMULTIPLIED_ALPHA,
    BLEND_MODE_REPLACE, CULL_MODE_BACK, CULL_MODE_FRONT, CULL_MODE_NONE, DEPTH_LOAD_OP_CLEAR,
    DEPTH_LOAD_OP_LOAD, DEPTH_LOAD_OP_NONE, DEPTH_MODE_ALWAYS_NO_WRITE,
    DEPTH_MODE_LESS_EQUAL_WRITE, DEPTH_MODE_LESS_READ_ONLY, DEPTH_MODE_LESS_WRITE, DEPTH_MODE_NONE,
    GPU_BUFFER_USAGE_COPY_DST, GPU_BUFFER_USAGE_COPY_SRC, GPU_BUFFER_USAGE_INDEX,
    GPU_BUFFER_USAGE_STORAGE, GPU_BUFFER_USAGE_UNIFORM, GPU_BUFFER_USAGE_VALID_MASK,
    GPU_BUFFER_USAGE_VERTEX, INDEX_FORMAT_UINT16, INDEX_FORMAT_UINT32, LOAD_OP_CLEAR, LOAD_OP_LOAD,
    TOPOLOGY_LINE_LIST, TOPOLOGY_LINE_STRIP, TOPOLOGY_POINT_LIST, TOPOLOGY_TRIANGLE_LIST,
    TOPOLOGY_TRIANGLE_STRIP, VERTEX_FORMAT_FLOAT32, VERTEX_FORMAT_FLOAT32X2,
    VERTEX_FORMAT_FLOAT32X3, VERTEX_FORMAT_FLOAT32X4, VERTEX_FORMAT_UINT32, VERTEX_FORMAT_UINT32X2,
    VERTEX_FORMAT_UINT32X4, VERTEX_FORMAT_UNORM8X4,
};

use super::viewport::ViewportSlot;
use super::viewport_alloc::VIEWPORT_MSAA_SAMPLES;

/// Initial size of the shared dynamic-offset uniform staging slab (`64 KiB`).
const INITIAL_UNIFORM_SLAB_BYTES: u64 = 64 * 1024;

/// Maximum vertex attributes per custom WGSL pipeline.
const MAX_VERTEX_ATTRS: usize = 16;

struct PipelineSlot {
    active: bool,
    generation: u32,
    pipeline: Option<wgpu::RenderPipeline>,
    has_depth: bool,
    sample_count: u32,
    has_vertex_buffer: bool,
    vertex_stride: u32,
    uniform_binding_size: u32,
    aligned_uniform_window: u64,
    uniform_bgl: Option<wgpu::BindGroupLayout>,
    uniform_bind_group: Option<wgpu::BindGroup>,
}

struct BufferSlot {
    active: bool,
    generation: u32,
    usage: u32,
    size: u64,
    buffer: Option<wgpu::Buffer>,
}

/// Owned custom WGSL pipeline, vertex/index buffer, and dynamic-offset uniform slab storage.
pub(super) struct ViewportPassResources {
    pipelines: Vec<PipelineSlot>,
    buffers: Vec<BufferSlot>,
    pipeline_count: u32,
    buffer_count: u32,
    max_uniform_binding_size: u32,
    max_buffer_size: u64,
    uniform_min_align: u64,
    uniform_buffer: wgpu::Buffer,
    uniform_capacity: u64,
    uniform_scratch: Vec<u8>,
    dyn_offsets_scratch: Vec<u32>,
}

impl ViewportPassResources {
    pub(super) fn new(device: &wgpu::Device) -> Self {
        let limits = device.limits();
        let uniform_min_align = u64::from(limits.min_uniform_buffer_offset_alignment.max(16));
        let uniform_capacity = INITIAL_UNIFORM_SLAB_BYTES.max(uniform_min_align);
        let uniform_buffer = create_uniform_slab(device, uniform_capacity);

        Self {
            pipelines: Vec::new(),
            buffers: Vec::new(),
            pipeline_count: 0,
            buffer_count: 0,
            max_uniform_binding_size: limits.max_uniform_buffer_binding_size,
            max_buffer_size: limits.max_buffer_size,
            uniform_min_align,
            uniform_buffer,
            uniform_capacity,
            uniform_scratch: Vec::with_capacity(4096),
            dyn_offsets_scratch: Vec::with_capacity(32),
        }
    }

    pub(super) const fn pipeline_count(&self) -> u32 {
        self.pipeline_count
    }

    pub(super) const fn buffer_count(&self) -> u32 {
        self.buffer_count
    }

    #[allow(clippy::too_many_lines)]
    pub(super) fn create_pipeline(
        &mut self,
        device: &wgpu::Device,
        desc: &RaviaGpuPipelineDesc,
    ) -> Result<RaviaGpuPipelineHandle, RaviaStatus> {
        let wgsl = read_required_utf8(desc.wgsl_utf8, desc.wgsl_len)?;
        let vs_entry = read_required_utf8(desc.vertex_entry_utf8, desc.vertex_entry_len)?;
        let fs_entry = read_required_utf8(desc.fragment_entry_utf8, desc.fragment_entry_len)?;

        let topology = map_topology(desc.topology)?;
        let cull_mode = map_cull_mode(desc.cull_mode)?;
        let blend = map_blend_mode(desc.blend_mode)?;
        let depth_stencil = map_depth_mode(desc.depth_mode)?;
        let has_depth = depth_stencil.is_some();
        let sample_count = match desc.sample_count {
            0 | 1 => 1,
            VIEWPORT_MSAA_SAMPLES => VIEWPORT_MSAA_SAMPLES,
            _ => return Err(RaviaStatus::InvalidArgument),
        };
        if desc.reserved != 0 {
            return Err(RaviaStatus::InvalidArgument);
        }

        if desc.uniform_binding_size > self.max_uniform_binding_size {
            return Err(RaviaStatus::InvalidArgument);
        }

        let attr_count = desc.vertex_attr_count as usize;
        if attr_count > MAX_VERTEX_ATTRS {
            return Err(RaviaStatus::InvalidArgument);
        }
        let mut attrs = Vec::with_capacity(attr_count);
        if attr_count > 0 {
            if desc.vertex_attrs.is_null()
                || !desc.vertex_attrs.is_aligned()
                || desc.vertex_stride == 0
                || !desc.vertex_stride.is_multiple_of(4)
            {
                return Err(RaviaStatus::InvalidArgument);
            }
            // SAFETY: Non-null aligned pointer verified above; caller guarantees `attr_count` elements.
            let raw_attrs = unsafe { std::slice::from_raw_parts(desc.vertex_attrs, attr_count) };
            for raw in raw_attrs {
                let (format, attr_size) = map_vertex_format(raw.format)?;
                let end = raw
                    .offset
                    .checked_add(attr_size)
                    .ok_or(RaviaStatus::InvalidArgument)?;
                if end > desc.vertex_stride || raw.reserved != 0 {
                    return Err(RaviaStatus::InvalidArgument);
                }
                attrs.push(wgpu::VertexAttribute {
                    format,
                    offset: u64::from(raw.offset),
                    shader_location: raw.shader_location,
                });
            }
        }

        let has_vertex_buffer = !attrs.is_empty();
        let aligned_window = if desc.uniform_binding_size > 0 {
            align_up(u64::from(desc.uniform_binding_size), 16)
        } else {
            0
        };
        if aligned_window > u64::from(self.max_uniform_binding_size) {
            return Err(RaviaStatus::InvalidArgument);
        }

        // Ensure the shared uniform slab is at least large enough for the pipeline's binding window.
        if aligned_window > self.uniform_capacity {
            let next_cap = aligned_window
                .next_power_of_two()
                .max(self.uniform_min_align);
            self.grow_uniform_slab(device, next_cap)?;
        }

        let (uniform_bgl, uniform_bind_group) = if aligned_window > 0 {
            let min_size = NonZeroU64::new(aligned_window);
            let bgl = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
                label: Some("ravia_vp_uniform_bgl"),
                entries: &[wgpu::BindGroupLayoutEntry {
                    binding: 0,
                    visibility: wgpu::ShaderStages::VERTEX_FRAGMENT,
                    ty: wgpu::BindingType::Buffer {
                        ty: wgpu::BufferBindingType::Uniform,
                        has_dynamic_offset: true,
                        min_binding_size: min_size,
                    },
                    count: None,
                }],
            });
            let bg = create_uniform_bind_group(device, &bgl, &self.uniform_buffer, aligned_window);
            (Some(bgl), Some(bg))
        } else {
            (None, None)
        };

        device.push_error_scope(wgpu::ErrorFilter::Validation);
        let shader = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("ravia_vp_custom_wgsl"),
            source: wgpu::ShaderSource::Wgsl(wgsl.into()),
        });

        let bgl_slice: [&wgpu::BindGroupLayout; 1];
        let bgl_refs: &[&wgpu::BindGroupLayout] = if let Some(ref bgl) = uniform_bgl {
            bgl_slice = [bgl];
            &bgl_slice
        } else {
            &[]
        };

        let pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("ravia_vp_pipeline_layout"),
            bind_group_layouts: bgl_refs,
            push_constant_ranges: &[],
        });

        let vb_layout_storage: [wgpu::VertexBufferLayout<'_>; 1];
        let vb_layouts: &[wgpu::VertexBufferLayout<'_>] = if has_vertex_buffer {
            vb_layout_storage = [wgpu::VertexBufferLayout {
                array_stride: u64::from(desc.vertex_stride),
                step_mode: wgpu::VertexStepMode::Vertex,
                attributes: &attrs,
            }];
            &vb_layout_storage
        } else {
            &[]
        };

        let _compiling = crate::native_heap::Compiling;
        let pipeline = device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some("ravia_vp_custom_pipeline"),
            layout: Some(&pipeline_layout),
            vertex: wgpu::VertexState {
                module: &shader,
                entry_point: Some(vs_entry),
                compilation_options: wgpu::PipelineCompilationOptions::default(),
                buffers: vb_layouts,
            },
            fragment: Some(wgpu::FragmentState {
                module: &shader,
                entry_point: Some(fs_entry),
                compilation_options: wgpu::PipelineCompilationOptions::default(),
                targets: &[Some(wgpu::ColorTargetState {
                    format: wgpu::TextureFormat::Rgba8Unorm,
                    blend,
                    write_mask: wgpu::ColorWrites::ALL,
                })],
            }),
            primitive: wgpu::PrimitiveState {
                topology,
                cull_mode,
                ..wgpu::PrimitiveState::default()
            },
            depth_stencil,
            multisample: wgpu::MultisampleState {
                count: sample_count,
                mask: !0,
                alpha_to_coverage_enabled: false,
            },
            multiview: None,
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
                slot.has_depth = has_depth;
                slot.sample_count = sample_count;
                slot.has_vertex_buffer = has_vertex_buffer;
                slot.vertex_stride = desc.vertex_stride;
                slot.uniform_binding_size = desc.uniform_binding_size;
                slot.aligned_uniform_window = aligned_window;
                slot.uniform_bgl = uniform_bgl;
                slot.uniform_bind_group = uniform_bind_group;
                self.pipeline_count += 1;
                return Ok(RaviaGpuPipelineHandle {
                    id: (idx as u32) + 1,
                    generation: slot.generation,
                });
            }
        }

        let id = u32::try_from(self.pipelines.len() + 1).map_err(|_| RaviaStatus::OutOfMemory)?;
        self.pipelines.push(PipelineSlot {
            active: true,
            generation: 1,
            pipeline: Some(pipeline),
            has_depth,
            sample_count,
            has_vertex_buffer,
            vertex_stride: desc.vertex_stride,
            uniform_binding_size: desc.uniform_binding_size,
            aligned_uniform_window: aligned_window,
            uniform_bgl,
            uniform_bind_group,
        });
        self.pipeline_count += 1;
        Ok(RaviaGpuPipelineHandle { id, generation: 1 })
    }

    pub(super) fn destroy_pipeline(
        &mut self,
        handle: RaviaGpuPipelineHandle,
    ) -> Result<(), RaviaStatus> {
        let idx = self.validate_pipeline_index(handle)?;
        let slot = &mut self.pipelines[idx];
        slot.active = false;
        slot.pipeline = None;
        slot.uniform_bgl = None;
        slot.uniform_bind_group = None;
        self.pipeline_count = self.pipeline_count.saturating_sub(1);
        Ok(())
    }

    pub(super) fn create_buffer(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        usage: u32,
        size_bytes: u32,
        initial_data: Option<&[u8]>,
    ) -> Result<RaviaGpuBufferHandle, RaviaStatus> {
        if usage == 0 || (usage & !GPU_BUFFER_USAGE_VALID_MASK) != 0 {
            return Err(RaviaStatus::InvalidArgument);
        }
        let mut wgpu_usage = wgpu::BufferUsages::COPY_DST;
        if (usage & GPU_BUFFER_USAGE_VERTEX) != 0 {
            wgpu_usage |= wgpu::BufferUsages::VERTEX;
        }
        if (usage & GPU_BUFFER_USAGE_INDEX) != 0 {
            wgpu_usage |= wgpu::BufferUsages::INDEX;
        }
        if (usage & GPU_BUFFER_USAGE_STORAGE) != 0 {
            wgpu_usage |= wgpu::BufferUsages::STORAGE;
        }
        if (usage & GPU_BUFFER_USAGE_UNIFORM) != 0 {
            wgpu_usage |= wgpu::BufferUsages::UNIFORM;
        }
        if (usage & GPU_BUFFER_USAGE_COPY_SRC) != 0 {
            wgpu_usage |= wgpu::BufferUsages::COPY_SRC;
        }
        if (usage & GPU_BUFFER_USAGE_COPY_DST) != 0 {
            wgpu_usage |= wgpu::BufferUsages::COPY_DST;
        }
        if size_bytes == 0 || !size_bytes.is_multiple_of(4) {
            return Err(RaviaStatus::InvalidArgument);
        }
        let size_u64 = u64::from(size_bytes);
        if size_u64 > self.max_buffer_size {
            return Err(RaviaStatus::InvalidArgument);
        }
        if let Some(bytes) = initial_data {
            if !bytes.len().is_multiple_of(4) || (bytes.len() as u64) > size_u64 {
                return Err(RaviaStatus::InvalidArgument);
            }
        }

        device.push_error_scope(wgpu::ErrorFilter::Validation);
        let buffer = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("ravia_vp_gpu_buffer"),
            size: size_u64,
            usage: wgpu_usage,
            mapped_at_creation: false,
        });
        if let Some(bytes) = initial_data {
            if !bytes.is_empty() {
                queue.write_buffer(&buffer, 0, bytes);
            }
        }
        if pollster::block_on(device.pop_error_scope()).is_some() {
            return Err(RaviaStatus::RenderFailed);
        }

        for (idx, slot) in self.buffers.iter_mut().enumerate() {
            if !slot.active {
                slot.active = true;
                slot.generation = slot.generation.wrapping_add(1).max(1);
                slot.usage = usage;
                slot.size = size_u64;
                slot.buffer = Some(buffer);
                self.buffer_count += 1;
                return Ok(RaviaGpuBufferHandle {
                    id: (idx as u32) + 1,
                    generation: slot.generation,
                });
            }
        }

        let id = u32::try_from(self.buffers.len() + 1).map_err(|_| RaviaStatus::OutOfMemory)?;
        self.buffers.push(BufferSlot {
            active: true,
            generation: 1,
            usage,
            size: size_u64,
            buffer: Some(buffer),
        });
        self.buffer_count += 1;
        Ok(RaviaGpuBufferHandle { id, generation: 1 })
    }

    pub(super) fn update_buffer(
        &self,
        queue: &wgpu::Queue,
        handle: RaviaGpuBufferHandle,
        offset_bytes: u32,
        data: &[u8],
    ) -> Result<(), RaviaStatus> {
        let idx = self.validate_buffer_index(handle)?;
        if !offset_bytes.is_multiple_of(4) || !data.len().is_multiple_of(4) {
            return Err(RaviaStatus::InvalidArgument);
        }
        let slot = &self.buffers[idx];
        let end = u64::from(offset_bytes)
            .checked_add(data.len() as u64)
            .ok_or(RaviaStatus::InvalidArgument)?;
        if end > slot.size {
            return Err(RaviaStatus::InvalidArgument);
        }
        if !data.is_empty() {
            let Some(buf) = slot.buffer.as_ref() else {
                return Err(RaviaStatus::InvalidHandle);
            };
            queue.write_buffer(buf, u64::from(offset_bytes), data);
        }
        Ok(())
    }

    pub(super) fn destroy_buffer(
        &mut self,
        handle: RaviaGpuBufferHandle,
    ) -> Result<(), RaviaStatus> {
        let idx = self.validate_buffer_index(handle)?;
        let slot = &mut self.buffers[idx];
        slot.active = false;
        slot.buffer = None;
        slot.size = 0;
        self.buffer_count = self.buffer_count.saturating_sub(1);
        Ok(())
    }

    /// Resolves a live GPU buffer and its declared `GPU_BUFFER_USAGE_*` bitmask for compute dispatch.
    pub(super) fn buffer_for_compute(
        &self,
        handle: RaviaGpuBufferHandle,
    ) -> Result<(&wgpu::Buffer, u32), RaviaStatus> {
        let idx = self.validate_buffer_index(handle)?;
        let slot = &self.buffers[idx];
        let buf = slot.buffer.as_ref().ok_or(RaviaStatus::InvalidHandle)?;
        Ok((buf, slot.usage))
    }

    #[allow(clippy::too_many_lines)]
    pub(super) fn execute_pass(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        viewport: &mut ViewportSlot,
        pass_desc: &RaviaViewportPassDesc,
        commands: &[RaviaGpuDrawCmd],
        inline_uniforms: &[u8],
    ) -> Result<bool, RaviaStatus> {
        if viewport.color_view.is_none() || viewport.width == 0 || viewport.height == 0 {
            return Err(RaviaStatus::InvalidArgument);
        }
        if pass_desc.reserved != 0
            || !pass_desc.clear_r.is_finite()
            || !pass_desc.clear_g.is_finite()
            || !pass_desc.clear_b.is_finite()
            || !pass_desc.clear_a.is_finite()
            || !pass_desc.clear_depth.is_finite()
        {
            return Err(RaviaStatus::InvalidArgument);
        }

        let color_load = match pass_desc.load_op {
            LOAD_OP_CLEAR => wgpu::LoadOp::Clear(wgpu::Color {
                r: f64::from(pass_desc.clear_r),
                g: f64::from(pass_desc.clear_g),
                b: f64::from(pass_desc.clear_b),
                a: f64::from(pass_desc.clear_a),
            }),
            LOAD_OP_LOAD => wgpu::LoadOp::Load,
            _ => return Err(RaviaStatus::InvalidArgument),
        };

        let depth_load = match pass_desc.depth_load_op {
            DEPTH_LOAD_OP_CLEAR => Some(wgpu::LoadOp::Clear(pass_desc.clear_depth)),
            DEPTH_LOAD_OP_LOAD => Some(wgpu::LoadOp::Load),
            DEPTH_LOAD_OP_NONE => None,
            _ => return Err(RaviaStatus::InvalidArgument),
        };
        if viewport.has_depth() && depth_load.is_none() {
            // Default to Clear(1.0) if caller left depth_load_op=None on a depth viewport?
            // No: require explicit Clear or Load on Depth24Plus viewports so render state is unambiguous.
            return Err(RaviaStatus::InvalidArgument);
        }
        if !viewport.has_depth()
            && depth_load.is_some()
            && pass_desc.depth_load_op == DEPTH_LOAD_OP_LOAD
        {
            return Err(RaviaStatus::InvalidArgument);
        }
        let viewport_samples = viewport.sample_count();
        let is_msaa = viewport_samples > 1;
        // 4× MSAA attachments are transient (discarded after resolve), so nothing can be loaded.
        if is_msaa
            && (pass_desc.load_op == LOAD_OP_LOAD || pass_desc.depth_load_op == DEPTH_LOAD_OP_LOAD)
        {
            return Err(RaviaStatus::InvalidArgument);
        }

        // Pre-validate every draw command and stage aligned dynamic uniforms into `uniform_scratch`.
        self.uniform_scratch.clear();
        self.dyn_offsets_scratch.clear();
        let mut required_slab_bytes: u64 = 0;

        for cmd in commands {
            let p_idx = self.validate_pipeline_index(cmd.pipeline)?;
            let pipe = &self.pipelines[p_idx];
            if pipe.has_depth != viewport.has_depth() || pipe.sample_count != viewport_samples {
                return Err(RaviaStatus::InvalidArgument);
            }
            if cmd.instance_count == 0 {
                return Err(RaviaStatus::InvalidArgument);
            }
            if cmd
                .first_vertex_or_index
                .checked_add(cmd.vertex_or_index_count)
                .is_none()
                || cmd.first_instance.checked_add(cmd.instance_count).is_none()
            {
                return Err(RaviaStatus::InvalidArgument);
            }

            // Validate uniform slice exact match.
            if pipe.uniform_binding_size == 0 {
                if cmd.uniform_len != 0 {
                    return Err(RaviaStatus::InvalidArgument);
                }
                self.dyn_offsets_scratch.push(0);
            } else {
                if cmd.uniform_len != pipe.uniform_binding_size {
                    return Err(RaviaStatus::InvalidArgument);
                }
                let u_start = cmd.uniform_offset as usize;
                let u_end = u_start
                    .checked_add(cmd.uniform_len as usize)
                    .ok_or(RaviaStatus::InvalidArgument)?;
                if u_end > inline_uniforms.len() {
                    return Err(RaviaStatus::InvalidArgument);
                }

                let aligned_offset =
                    align_up(self.uniform_scratch.len() as u64, self.uniform_min_align);
                let aligned_usize =
                    usize::try_from(aligned_offset).map_err(|_| RaviaStatus::OutOfMemory)?;
                if self.uniform_scratch.len() < aligned_usize {
                    self.uniform_scratch.resize(aligned_usize, 0);
                }
                self.uniform_scratch
                    .extend_from_slice(&inline_uniforms[u_start..u_end]);
                let padded_end = align_up(self.uniform_scratch.len() as u64, 4);
                let padded_usize =
                    usize::try_from(padded_end).map_err(|_| RaviaStatus::OutOfMemory)?;
                if self.uniform_scratch.len() < padded_usize {
                    self.uniform_scratch.resize(padded_usize, 0);
                }
                let dyn_offset =
                    u32::try_from(aligned_offset).map_err(|_| RaviaStatus::OutOfMemory)?;
                self.dyn_offsets_scratch.push(dyn_offset);
                let needed_end = aligned_offset
                    .checked_add(pipe.aligned_uniform_window)
                    .ok_or(RaviaStatus::OutOfMemory)?;
                required_slab_bytes = required_slab_bytes.max(needed_end);
            }

            // Validate vertex buffer when required or bound.
            if pipe.has_vertex_buffer || cmd.vertex_buffer.is_valid() {
                let vb_idx = self.validate_buffer_index(cmd.vertex_buffer)?;
                let vb = &self.buffers[vb_idx];
                if (vb.usage & GPU_BUFFER_USAGE_VERTEX) == 0 {
                    return Err(RaviaStatus::InvalidArgument);
                }
                if !cmd.index_buffer.is_valid()
                    && pipe.vertex_stride > 0
                    && cmd.vertex_or_index_count > 0
                {
                    let end_vertex = u64::from(cmd.first_vertex_or_index)
                        .checked_add(u64::from(cmd.vertex_or_index_count))
                        .ok_or(RaviaStatus::InvalidArgument)?;
                    let needed_vb = end_vertex
                        .checked_mul(u64::from(pipe.vertex_stride))
                        .ok_or(RaviaStatus::InvalidArgument)?;
                    if needed_vb > vb.size {
                        return Err(RaviaStatus::InvalidArgument);
                    }
                }
            }

            // Validate index buffer when bound.
            if cmd.index_buffer.is_valid() {
                let ib_idx = self.validate_buffer_index(cmd.index_buffer)?;
                let ib = &self.buffers[ib_idx];
                if (ib.usage & GPU_BUFFER_USAGE_INDEX) == 0 {
                    return Err(RaviaStatus::InvalidArgument);
                }
                let elem_bytes: u64 = match cmd.index_format {
                    INDEX_FORMAT_UINT16 => 2,
                    INDEX_FORMAT_UINT32 => 4,
                    _ => return Err(RaviaStatus::InvalidArgument),
                };
                if cmd.vertex_or_index_count > 0 {
                    let end_index = u64::from(cmd.first_vertex_or_index)
                        .checked_add(u64::from(cmd.vertex_or_index_count))
                        .ok_or(RaviaStatus::InvalidArgument)?;
                    let needed_ib = end_index
                        .checked_mul(elem_bytes)
                        .ok_or(RaviaStatus::InvalidArgument)?;
                    if needed_ib > ib.size {
                        return Err(RaviaStatus::InvalidArgument);
                    }
                }
            }

            // Validate optional scissor rect: half-zero dimensions or out-of-bounds origins are invalid.
            if (cmd.scissor_w == 0) != (cmd.scissor_h == 0) {
                return Err(RaviaStatus::InvalidArgument);
            }
            if (cmd.scissor_w > 0 || cmd.scissor_h > 0)
                && (cmd.scissor_x >= viewport.width || cmd.scissor_y >= viewport.height)
            {
                return Err(RaviaStatus::InvalidArgument);
            }
        }

        // Grow dynamic-offset uniform slab if needed and upload staged bytes once before the pass.
        let total_needed = required_slab_bytes.max(self.uniform_scratch.len() as u64);
        if total_needed > self.uniform_capacity {
            let next_cap = total_needed.next_power_of_two().max(self.uniform_min_align);
            self.grow_uniform_slab(device, next_cap)?;
        }
        if !self.uniform_scratch.is_empty() {
            queue.write_buffer(&self.uniform_buffer, 0, &self.uniform_scratch);
        }

        let Some((color_view, resolve_target)) = viewport.color_targets() else {
            return Err(RaviaStatus::InvalidArgument);
        };
        let attachment_store = if is_msaa {
            wgpu::StoreOp::Discard
        } else {
            wgpu::StoreOp::Store
        };
        let depth_attachment =
            viewport
                .depth_view
                .as_ref()
                .map(|dv| wgpu::RenderPassDepthStencilAttachment {
                    view: dv,
                    depth_ops: Some(wgpu::Operations {
                        load: depth_load.unwrap_or(wgpu::LoadOp::Clear(1.0)),
                        store: attachment_store,
                    }),
                    stencil_ops: None,
                });

        device.push_error_scope(wgpu::ErrorFilter::Validation);
        let mut encoder = device.create_command_encoder(&wgpu::CommandEncoderDescriptor {
            label: Some("ravia_vp_pass_encoder"),
        });
        {
            let mut pass = encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
                label: Some("ravia_vp_offscreen_pass"),
                color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                    view: color_view,
                    resolve_target,
                    ops: wgpu::Operations {
                        load: color_load,
                        store: attachment_store,
                    },
                })],
                depth_stencil_attachment: depth_attachment,
                timestamp_writes: None,
                occlusion_query_set: None,
            });

            for (cmd_idx, cmd) in commands.iter().enumerate() {
                if cmd.vertex_or_index_count == 0 {
                    continue;
                }
                let p_idx = (cmd.pipeline.id - 1) as usize;
                let pipe_slot = &self.pipelines[p_idx];
                let Some(ref pipeline) = pipe_slot.pipeline else {
                    continue;
                };
                pass.set_pipeline(pipeline);

                if let Some(ref bg) = pipe_slot.uniform_bind_group {
                    let dyn_off = self.dyn_offsets_scratch[cmd_idx];
                    pass.set_bind_group(0, bg, &[dyn_off]);
                }

                if cmd.scissor_w > 0 && cmd.scissor_h > 0 {
                    let clamped_w = cmd.scissor_w.min(viewport.width - cmd.scissor_x);
                    let clamped_h = cmd.scissor_h.min(viewport.height - cmd.scissor_y);
                    pass.set_scissor_rect(cmd.scissor_x, cmd.scissor_y, clamped_w, clamped_h);
                } else {
                    pass.set_scissor_rect(0, 0, viewport.width, viewport.height);
                }

                if cmd.vertex_buffer.is_valid() {
                    let vb_idx = (cmd.vertex_buffer.id - 1) as usize;
                    if let Some(ref buf) = self.buffers[vb_idx].buffer {
                        pass.set_vertex_buffer(0, buf.slice(..));
                    }
                }

                if cmd.index_buffer.is_valid() {
                    let ib_idx = (cmd.index_buffer.id - 1) as usize;
                    if let Some(ref buf) = self.buffers[ib_idx].buffer {
                        let fmt = if cmd.index_format == INDEX_FORMAT_UINT16 {
                            wgpu::IndexFormat::Uint16
                        } else {
                            wgpu::IndexFormat::Uint32
                        };
                        pass.set_index_buffer(buf.slice(..), fmt);
                        pass.draw_indexed(
                            cmd.first_vertex_or_index
                                ..cmd.first_vertex_or_index + cmd.vertex_or_index_count,
                            cmd.base_vertex,
                            cmd.first_instance..cmd.first_instance + cmd.instance_count,
                        );
                    }
                } else {
                    pass.draw(
                        cmd.first_vertex_or_index
                            ..cmd.first_vertex_or_index + cmd.vertex_or_index_count,
                        cmd.first_instance..cmd.first_instance + cmd.instance_count,
                    );
                }
            }
        }

        queue.submit(std::iter::once(encoder.finish()));
        if pollster::block_on(device.pop_error_scope()).is_some() {
            return Err(RaviaStatus::RenderFailed);
        }

        let newly_rendered = !viewport.has_rendered;
        viewport.has_rendered = true;
        Ok(newly_rendered)
    }

    fn grow_uniform_slab(
        &mut self,
        device: &wgpu::Device,
        new_capacity: u64,
    ) -> Result<(), RaviaStatus> {
        if new_capacity > self.max_buffer_size {
            return Err(RaviaStatus::OutOfMemory);
        }
        self.uniform_buffer = create_uniform_slab(device, new_capacity);
        self.uniform_capacity = new_capacity;
        for slot in &mut self.pipelines {
            if slot.active && slot.aligned_uniform_window > 0 {
                if let Some(ref bgl) = slot.uniform_bgl {
                    slot.uniform_bind_group = Some(create_uniform_bind_group(
                        device,
                        bgl,
                        &self.uniform_buffer,
                        slot.aligned_uniform_window,
                    ));
                }
            }
        }
        Ok(())
    }

    fn validate_pipeline_index(
        &self,
        handle: RaviaGpuPipelineHandle,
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

    fn validate_buffer_index(&self, handle: RaviaGpuBufferHandle) -> Result<usize, RaviaStatus> {
        if !handle.is_valid() {
            return Err(RaviaStatus::InvalidHandle);
        }
        let idx = (handle.id - 1) as usize;
        let Some(slot) = self.buffers.get(idx) else {
            return Err(RaviaStatus::InvalidHandle);
        };
        if !slot.active || slot.generation != handle.generation {
            return Err(RaviaStatus::InvalidHandle);
        }
        Ok(idx)
    }
}

fn create_uniform_slab(device: &wgpu::Device, size: u64) -> wgpu::Buffer {
    device.create_buffer(&wgpu::BufferDescriptor {
        label: Some("ravia_vp_dynamic_uniform_slab"),
        size,
        usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
        mapped_at_creation: false,
    })
}

fn create_uniform_bind_group(
    device: &wgpu::Device,
    layout: &wgpu::BindGroupLayout,
    buffer: &wgpu::Buffer,
    window_size: u64,
) -> wgpu::BindGroup {
    device.create_bind_group(&wgpu::BindGroupDescriptor {
        label: Some("ravia_vp_uniform_bg"),
        layout,
        entries: &[wgpu::BindGroupEntry {
            binding: 0,
            resource: wgpu::BindingResource::Buffer(wgpu::BufferBinding {
                buffer,
                offset: 0,
                size: NonZeroU64::new(window_size),
            }),
        }],
    })
}

const fn align_up(value: u64, alignment: u64) -> u64 {
    if alignment <= 1 {
        return value;
    }
    value.div_ceil(alignment) * alignment
}

fn read_required_utf8<'a>(ptr: *const u8, len: u32) -> Result<&'a str, RaviaStatus> {
    if len == 0 {
        return Err(RaviaStatus::InvalidArgument);
    }
    if ptr.is_null() {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Caller guarantees `ptr` points to `len` readable bytes for this FFI call.
    let bytes = unsafe { std::slice::from_raw_parts(ptr, len as usize) };
    std::str::from_utf8(bytes).map_err(|_| RaviaStatus::InvalidUtf8)
}

const fn map_vertex_format(raw: u32) -> Result<(wgpu::VertexFormat, u32), RaviaStatus> {
    match raw {
        VERTEX_FORMAT_FLOAT32 => Ok((wgpu::VertexFormat::Float32, 4)),
        VERTEX_FORMAT_FLOAT32X2 => Ok((wgpu::VertexFormat::Float32x2, 8)),
        VERTEX_FORMAT_FLOAT32X3 => Ok((wgpu::VertexFormat::Float32x3, 12)),
        VERTEX_FORMAT_FLOAT32X4 => Ok((wgpu::VertexFormat::Float32x4, 16)),
        VERTEX_FORMAT_UINT32 => Ok((wgpu::VertexFormat::Uint32, 4)),
        VERTEX_FORMAT_UINT32X2 => Ok((wgpu::VertexFormat::Uint32x2, 8)),
        VERTEX_FORMAT_UINT32X4 => Ok((wgpu::VertexFormat::Uint32x4, 16)),
        VERTEX_FORMAT_UNORM8X4 => Ok((wgpu::VertexFormat::Unorm8x4, 4)),
        _ => Err(RaviaStatus::InvalidArgument),
    }
}

const fn map_topology(raw: u32) -> Result<wgpu::PrimitiveTopology, RaviaStatus> {
    match raw {
        TOPOLOGY_TRIANGLE_LIST => Ok(wgpu::PrimitiveTopology::TriangleList),
        TOPOLOGY_TRIANGLE_STRIP => Ok(wgpu::PrimitiveTopology::TriangleStrip),
        TOPOLOGY_LINE_LIST => Ok(wgpu::PrimitiveTopology::LineList),
        TOPOLOGY_LINE_STRIP => Ok(wgpu::PrimitiveTopology::LineStrip),
        TOPOLOGY_POINT_LIST => Ok(wgpu::PrimitiveTopology::PointList),
        _ => Err(RaviaStatus::InvalidArgument),
    }
}

const fn map_cull_mode(raw: u32) -> Result<Option<wgpu::Face>, RaviaStatus> {
    match raw {
        CULL_MODE_NONE => Ok(None),
        CULL_MODE_FRONT => Ok(Some(wgpu::Face::Front)),
        CULL_MODE_BACK => Ok(Some(wgpu::Face::Back)),
        _ => Err(RaviaStatus::InvalidArgument),
    }
}

const fn map_blend_mode(raw: u32) -> Result<Option<wgpu::BlendState>, RaviaStatus> {
    match raw {
        BLEND_MODE_REPLACE => Ok(Some(wgpu::BlendState::REPLACE)),
        BLEND_MODE_ALPHA => Ok(Some(wgpu::BlendState::ALPHA_BLENDING)),
        BLEND_MODE_PREMULTIPLIED_ALPHA => Ok(Some(wgpu::BlendState::PREMULTIPLIED_ALPHA_BLENDING)),
        BLEND_MODE_ADDITIVE => Ok(Some(wgpu::BlendState {
            color: wgpu::BlendComponent {
                src_factor: wgpu::BlendFactor::SrcAlpha,
                dst_factor: wgpu::BlendFactor::One,
                operation: wgpu::BlendOperation::Add,
            },
            alpha: wgpu::BlendComponent::OVER,
        })),
        _ => Err(RaviaStatus::InvalidArgument),
    }
}

fn map_depth_mode(raw: u32) -> Result<Option<wgpu::DepthStencilState>, RaviaStatus> {
    let (compare, write_enabled) = match raw {
        DEPTH_MODE_NONE => return Ok(None),
        DEPTH_MODE_LESS_WRITE => (wgpu::CompareFunction::Less, true),
        DEPTH_MODE_LESS_EQUAL_WRITE => (wgpu::CompareFunction::LessEqual, true),
        DEPTH_MODE_LESS_READ_ONLY => (wgpu::CompareFunction::Less, false),
        DEPTH_MODE_ALWAYS_NO_WRITE => (wgpu::CompareFunction::Always, false),
        _ => return Err(RaviaStatus::InvalidArgument),
    };
    Ok(Some(wgpu::DepthStencilState {
        format: wgpu::TextureFormat::Depth24Plus,
        depth_write_enabled: write_enabled,
        depth_compare: compare,
        stencil: wgpu::StencilState::default(),
        bias: wgpu::DepthBiasState::default(),
    }))
}
