//! Lazy instanced `M13` Tier-1 (`fx_core.wgsl`) and Tier-2 (`fx_procedural.wgsl`) GPU pipelines
//! sharing `SharedRenderer`'s `@group(0)` bind group layout (`0 B` VRAM & `0` compile latency on
//! non-FX frames).

use std::mem::{align_of, offset_of, size_of};

/// Initial growable capacity of the lazy `FxInstance` GPU vertex buffer.
const INITIAL_FX_INSTANCE_CAPACITY: usize = 64;

/// One-hundred-twelve-byte instanced GPU visual-FX payload (`7 × 16 B`, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, bytemuck::Pod, bytemuck::Zeroable)]
pub(super) struct FxInstance {
    /// Physical `[x, y, w, h]` in viewport pixels.
    pub rect_px: [f32; 4],
    /// Physical per-corner radii `[tl, tr, br, bl]`.
    pub radii_px: [f32; 4],
    /// Hierarchical physical clip rect `[min_x, min_y, max_x, max_y]`.
    pub clip_rect_px: [f32; 4],
    /// `[effective_time_s, seed, intensity, effect_scale]`.
    pub fx_tsis: [f32; 4],
    /// Kind-specific scalar parameters `[param0, param1, param2, param3]`.
    pub fx_params: [f32; 4],
    /// `[kind | (layer_mode << 8) | (flags << 16), packed_fx, rclip_slot, pal_tags]`.
    pub meta: [u32; 4],
    /// `[color0.literal_rgba8, color1.literal_rgba8, color2.literal_rgba8, color3.literal_rgba8]`.
    pub color_lits: [u32; 4],
}

const _: () = {
    assert!(size_of::<FxInstance>() == 112);
    assert!(align_of::<FxInstance>() == 4);
    assert!(offset_of!(FxInstance, rect_px) == 0);
    assert!(offset_of!(FxInstance, radii_px) == 16);
    assert!(offset_of!(FxInstance, clip_rect_px) == 32);
    assert!(offset_of!(FxInstance, fx_tsis) == 48);
    assert!(offset_of!(FxInstance, fx_params) == 64);
    assert!(offset_of!(FxInstance, meta) == 80);
    assert!(offset_of!(FxInstance, color_lits) == 96);
};

const FX_INSTANCE_ATTRS: [wgpu::VertexAttribute; 7] = [
    wgpu::VertexAttribute {
        offset: 0,
        shader_location: 0,
        format: wgpu::VertexFormat::Float32x4,
    },
    wgpu::VertexAttribute {
        offset: 16,
        shader_location: 1,
        format: wgpu::VertexFormat::Float32x4,
    },
    wgpu::VertexAttribute {
        offset: 32,
        shader_location: 2,
        format: wgpu::VertexFormat::Float32x4,
    },
    wgpu::VertexAttribute {
        offset: 48,
        shader_location: 3,
        format: wgpu::VertexFormat::Float32x4,
    },
    wgpu::VertexAttribute {
        offset: 64,
        shader_location: 4,
        format: wgpu::VertexFormat::Float32x4,
    },
    wgpu::VertexAttribute {
        offset: 80,
        shader_location: 5,
        format: wgpu::VertexFormat::Uint32x4,
    },
    wgpu::VertexAttribute {
        offset: 96,
        shader_location: 6,
        format: wgpu::VertexFormat::Uint32x4,
    },
];

const fn fx_instance_layout() -> wgpu::VertexBufferLayout<'static> {
    wgpu::VertexBufferLayout {
        array_stride: size_of::<FxInstance>() as wgpu::BufferAddress,
        step_mode: wgpu::VertexStepMode::Instance,
        attributes: &FX_INSTANCE_ATTRS,
    }
}

/// Independently lazy Tier-1 (`fx_core`) and Tier-2 (`fx_procedural`) instanced GPU pipelines +
/// growable `FxInstance` vertex buffer.
pub(super) struct FxPipelineSet {
    pipeline_layout: wgpu::PipelineLayout,
    target_format: wgpu::TextureFormat,
    core_pipeline: Option<wgpu::RenderPipeline>,
    procedural_pipeline: Option<wgpu::RenderPipeline>,
    instance_buffer: wgpu::Buffer,
    instance_capacity: usize,
}

impl FxPipelineSet {
    /// Creates a lazy pipeline set sharing `bind_group_layout` (`@group(0)`).
    /// Neither shader module is compiled until its tier is actually used.
    #[must_use]
    pub fn new(
        device: &wgpu::Device,
        bind_group_layout: &wgpu::BindGroupLayout,
        target_format: wgpu::TextureFormat,
    ) -> Self {
        let pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("ravia_fx_pipeline_layout"),
            bind_group_layouts: &[bind_group_layout],
            push_constant_ranges: &[],
        });
        let instance_buffer = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("ravia_fx_instance_buffer"),
            size: (INITIAL_FX_INSTANCE_CAPACITY * size_of::<FxInstance>()) as wgpu::BufferAddress,
            usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        Self {
            pipeline_layout,
            target_format,
            core_pipeline: None,
            procedural_pipeline: None,
            instance_buffer,
            instance_capacity: INITIAL_FX_INSTANCE_CAPACITY,
        }
    }

    /// Ensures the Tier-1 `fx_core.wgsl` pipeline is compiled.
    pub fn ensure_core(&mut self, device: &wgpu::Device) {
        if self.core_pipeline.is_none() {
            self.core_pipeline = Some(create_fx_pipeline(
                device,
                &self.pipeline_layout,
                self.target_format,
                "ravia_fx_core_wgsl",
                "ravia_fx_core_pipeline",
                include_str!("../shaders/fx_core.wgsl"),
            ));
        }
    }

    /// Ensures the Tier-2 `fx_procedural.wgsl` pipeline is compiled.
    pub fn ensure_procedural(&mut self, device: &wgpu::Device) {
        if self.procedural_pipeline.is_none() {
            self.procedural_pipeline = Some(create_fx_pipeline(
                device,
                &self.pipeline_layout,
                self.target_format,
                "ravia_fx_procedural_wgsl",
                "ravia_fx_procedural_pipeline",
                include_str!("../shaders/fx_procedural.wgsl"),
            ));
        }
    }

    /// Uploads `instances` into the growable GPU vertex buffer.
    pub fn upload(&mut self, device: &wgpu::Device, queue: &wgpu::Queue, instances: &[FxInstance]) {
        if instances.is_empty() {
            return;
        }
        if instances.len() > self.instance_capacity {
            self.instance_capacity = instances.len().next_power_of_two();
            self.instance_buffer = device.create_buffer(&wgpu::BufferDescriptor {
                label: Some("ravia_fx_instance_buffer"),
                size: (self.instance_capacity * size_of::<FxInstance>()) as wgpu::BufferAddress,
                usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
                mapped_at_creation: false,
            });
        }
        queue.write_buffer(&self.instance_buffer, 0, bytemuck::cast_slice(instances));
    }

    #[must_use]
    pub const fn core_pipeline(&self) -> Option<&wgpu::RenderPipeline> {
        self.core_pipeline.as_ref()
    }

    #[must_use]
    pub const fn procedural_pipeline(&self) -> Option<&wgpu::RenderPipeline> {
        self.procedural_pipeline.as_ref()
    }

    #[must_use]
    pub const fn instance_buffer(&self) -> &wgpu::Buffer {
        &self.instance_buffer
    }
}

fn create_fx_pipeline(
    device: &wgpu::Device,
    layout: &wgpu::PipelineLayout,
    target_format: wgpu::TextureFormat,
    shader_label: &'static str,
    pipe_label: &'static str,
    wgsl: &'static str,
) -> wgpu::RenderPipeline {
    let shader = device.create_shader_module(wgpu::ShaderModuleDescriptor {
        label: Some(shader_label),
        source: wgpu::ShaderSource::Wgsl(wgsl.into()),
    });
    let _compiling = crate::native_heap::Compiling;
    device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
        label: Some(pipe_label),
        layout: Some(layout),
        vertex: wgpu::VertexState {
            module: &shader,
            entry_point: Some("vs_main"),
            compilation_options: wgpu::PipelineCompilationOptions::default(),
            buffers: &[fx_instance_layout()],
        },
        fragment: Some(wgpu::FragmentState {
            module: &shader,
            entry_point: Some("fs_main"),
            compilation_options: wgpu::PipelineCompilationOptions::default(),
            targets: &[Some(wgpu::ColorTargetState {
                format: target_format,
                blend: Some(wgpu::BlendState::ALPHA_BLENDING),
                write_mask: wgpu::ColorWrites::ALL,
            })],
        }),
        primitive: wgpu::PrimitiveState {
            topology: wgpu::PrimitiveTopology::TriangleList,
            ..wgpu::PrimitiveState::default()
        },
        depth_stencil: None,
        multisample: wgpu::MultisampleState::default(),
        multiview: None,
        cache: None,
    })
}
