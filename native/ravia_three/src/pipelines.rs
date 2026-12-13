// Ported from three.js r186 (src/renderers/webgpu/utils/WebGPUPipelineUtils.js primitive, blend
// and depth state), MIT License, Copyright © 2010-2026 three.js authors.
// See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

//! Pipeline keys and cache, bind group layouts, the per-draw uniform ring and the output pass
//! (plan B5, B6).

use std::collections::HashMap;
use std::future::Future;
use std::pin::pin;
use std::task::{Context, Poll, Waker};

use crate::abi::{MATERIAL_BASIC, MATERIAL_DEPTH, SIDE_BACK, SIDE_DOUBLE};
use crate::targets::{DEPTH_FORMAT, HDR_FORMAT};

/// Byte stride of one per-draw uniform slot (dynamic offset granularity).
pub const UNIFORM_SLOT: u64 = 256;

/// Pops a wgpu error scope; `true` when an error was captured. wgpu's native backends resolve
/// the future immediately; a pending future is treated as "no error".
pub fn pop_error_scope(device: &wgpu::Device) -> bool {
    let mut future = pin!(device.pop_error_scope());
    let mut cx = Context::from_waker(Waker::noop());
    matches!(future.as_mut().poll(&mut cx), Poll::Ready(Some(_)))
}

/// Per-draw uniform (WGSL `Draw` in `common.wgsl`), 144 B inside a 256-B slot.
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq, bytemuck::Pod, bytemuck::Zeroable)]
pub struct DrawUniform {
    pub model_view: [f32; 16],
    pub normal_matrix: [[f32; 4]; 3],
    pub color: [f32; 4],
    /// x: alphaTest, y: side, z: opaque (alpha forced to 1).
    pub params: [f32; 4],
    pub pad: [f32; 28],
}

const _: () = assert!(std::mem::size_of::<DrawUniform>() as u64 == UNIFORM_SLOT);
const DRAW_BINDING_SIZE: u64 = 144;

/// Camera uniform (WGSL `Camera`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq, bytemuck::Pod, bytemuck::Zeroable)]
pub struct CameraUniform {
    pub view: [f32; 16],
    pub projection: [f32; 16],
}

/// Output-pass uniform (WGSL `Output` in `output.wgsl`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq, bytemuck::Pod, bytemuck::Zeroable)]
pub struct OutputUniform {
    pub scale_size: [f32; 4],
    pub mode: [u32; 4],
    pub params: [f32; 4],
}

/// Vertex buffer layout variant of a draw.
#[derive(Copy, Clone, Debug, PartialEq, Eq, Hash)]
pub enum VertexLayout {
    /// `position` only.
    Position,
    /// `position` + `normal`.
    PositionNormal,
    /// `position` + `color` (3 components).
    PositionColor3,
    /// `position` + `color` (4 components).
    PositionColor4,
}

/// Everything that selects a render pipeline (plan B6).
#[derive(Copy, Clone, Debug, PartialEq, Eq, Hash)]
#[allow(clippy::struct_excessive_bools)] // one flag per independent pipeline state
pub struct PipelineKey {
    /// `MATERIAL_BASIC`, `MATERIAL_NORMAL` or `MATERIAL_DEPTH` (`BasicDepthPacking`).
    pub kind: u32,
    /// Effective side of this pass (`SIDE_*`).
    pub side: u32,
    /// `matrixWorld` has a negative determinant.
    pub negative_determinant: bool,
    /// Normal blending (transparent materials).
    pub blend: bool,
    pub depth_test: bool,
    pub depth_write: bool,
    pub wireframe: bool,
    pub flat: bool,
    pub layout: VertexLayout,
    pub samples: u32,
}

impl PipelineKey {
    /// r186 `_getPrimitiveState`: `BackSide` flips the front face, a negative determinant flips
    /// it again; `DoubleSide` disables culling, every other side culls back faces.
    #[must_use]
    pub const fn primitive(&self) -> (Option<wgpu::Face>, wgpu::FrontFace) {
        let flip = (self.side == SIDE_BACK) != self.negative_determinant;
        let front_face = if flip {
            wgpu::FrontFace::Cw
        } else {
            wgpu::FrontFace::Ccw
        };
        let cull = if self.side == SIDE_DOUBLE {
            None
        } else {
            Some(wgpu::Face::Back)
        };
        (cull, front_face)
    }

    const fn entry_points(&self) -> (&'static str, &'static str) {
        if self.kind == MATERIAL_BASIC {
            let vs = match self.layout {
                VertexLayout::PositionColor3 => "vs_basic_color3",
                VertexLayout::PositionColor4 => "vs_basic_color4",
                _ => "vs_basic",
            };
            (vs, "fs_basic")
        } else if self.kind == MATERIAL_DEPTH {
            ("vs_depth", "fs_depth")
        } else if self.flat {
            ("vs_normal_missing", "fs_normal_flat")
        } else {
            match self.layout {
                VertexLayout::PositionNormal => ("vs_normal", "fs_normal"),
                _ => ("vs_normal_missing", "fs_normal"),
            }
        }
    }
}

/// r186 `NormalBlending` for non-premultiplied materials.
const NORMAL_BLEND: wgpu::BlendState = wgpu::BlendState {
    color: wgpu::BlendComponent {
        src_factor: wgpu::BlendFactor::SrcAlpha,
        dst_factor: wgpu::BlendFactor::OneMinusSrcAlpha,
        operation: wgpu::BlendOperation::Add,
    },
    alpha: wgpu::BlendComponent {
        src_factor: wgpu::BlendFactor::One,
        dst_factor: wgpu::BlendFactor::OneMinusSrcAlpha,
        operation: wgpu::BlendOperation::Add,
    },
};

const fn attr(location: u32, format: wgpu::VertexFormat) -> [wgpu::VertexAttribute; 1] {
    [wgpu::VertexAttribute {
        format,
        offset: 0,
        shader_location: location,
    }]
}

const POSITION_ATTR: [wgpu::VertexAttribute; 1] = attr(0, wgpu::VertexFormat::Float32x3);
const NORMAL_ATTR: [wgpu::VertexAttribute; 1] = attr(1, wgpu::VertexFormat::Float32x3);
const COLOR3_ATTR: [wgpu::VertexAttribute; 1] = attr(2, wgpu::VertexFormat::Float32x3);
const COLOR4_ATTR: [wgpu::VertexAttribute; 1] = attr(2, wgpu::VertexFormat::Float32x4);

const fn buffer_layout(
    stride: u64,
    attributes: &'static [wgpu::VertexAttribute],
) -> wgpu::VertexBufferLayout<'static> {
    wgpu::VertexBufferLayout {
        array_stride: stride,
        step_mode: wgpu::VertexStepMode::Vertex,
        attributes,
    }
}

/// Device-bound pipeline state of one renderer.
pub struct Pipelines {
    /// Basic, normal and depth modules (indexed by [`module_index`]).
    mesh_module: [wgpu::ShaderModule; 3],
    mesh_layout: wgpu::PipelineLayout,
    camera_buffer: wgpu::Buffer,
    pub camera_group: wgpu::BindGroup,
    draw_layout: wgpu::BindGroupLayout,
    draw_buffer: wgpu::Buffer,
    pub draw_group: wgpu::BindGroup,
    draw_capacity: u64,
    cache: HashMap<PipelineKey, Option<wgpu::RenderPipeline>>,
    output_module: wgpu::ShaderModule,
    output_layout: wgpu::BindGroupLayout,
    output_pipeline_layout: wgpu::PipelineLayout,
    output_cache: HashMap<wgpu::TextureFormat, wgpu::RenderPipeline>,
    output_buffer: wgpu::Buffer,
    sampler: wgpu::Sampler,
    /// Output bind group and the target generation it was built for.
    output_group: Option<(u64, wgpu::BindGroup)>,
}

const fn uniform_entry(binding: u32, dynamic: bool, size: u64) -> wgpu::BindGroupLayoutEntry {
    wgpu::BindGroupLayoutEntry {
        binding,
        visibility: wgpu::ShaderStages::VERTEX_FRAGMENT,
        ty: wgpu::BindingType::Buffer {
            ty: wgpu::BufferBindingType::Uniform,
            has_dynamic_offset: dynamic,
            min_binding_size: wgpu::BufferSize::new(size),
        },
        count: None,
    }
}

fn shader(device: &wgpu::Device, label: &str, source: String) -> wgpu::ShaderModule {
    device.create_shader_module(wgpu::ShaderModuleDescriptor {
        label: Some(label),
        source: wgpu::ShaderSource::Wgsl(source.into()),
    })
}

impl Pipelines {
    /// Creates the shaders, layouts and uniform buffers. Returns `None` when the device's
    /// `min_uniform_buffer_offset_alignment` exceeds the 256-B slot (unsupported).
    #[must_use]
    #[allow(clippy::too_many_lines)] // linear resource setup
    pub fn new(device: &wgpu::Device) -> Option<Self> {
        if u64::from(device.limits().min_uniform_buffer_offset_alignment) > UNIFORM_SLOT {
            return None;
        }
        let common = include_str!("shaders/common.wgsl");
        let mesh_module = [
            shader(
                device,
                "ravia_three_basic",
                format!("{common}\n{}", include_str!("shaders/basic.wgsl")),
            ),
            shader(
                device,
                "ravia_three_normal",
                format!("{common}\n{}", include_str!("shaders/normal.wgsl")),
            ),
            shader(
                device,
                "ravia_three_depth",
                format!("{common}\n{}", include_str!("shaders/depth.wgsl")),
            ),
        ];
        let camera_size = std::mem::size_of::<CameraUniform>() as u64;
        let camera_layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("ravia_three_camera_layout"),
            entries: &[uniform_entry(0, false, camera_size)],
        });
        let draw_layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("ravia_three_draw_layout"),
            entries: &[uniform_entry(0, true, DRAW_BINDING_SIZE)],
        });
        let mesh_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("ravia_three_mesh_layout"),
            bind_group_layouts: &[&camera_layout, &draw_layout],
            push_constant_ranges: &[],
        });
        let camera_buffer = uniform_buffer(device, "ravia_three_camera", camera_size);
        let camera_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("ravia_three_camera_group"),
            layout: &camera_layout,
            entries: &[wgpu::BindGroupEntry {
                binding: 0,
                resource: camera_buffer.as_entire_binding(),
            }],
        });
        let draw_capacity = 64;
        let draw_buffer = uniform_buffer(device, "ravia_three_draws", draw_capacity * UNIFORM_SLOT);
        let draw_group = draw_bind_group(device, &draw_layout, &draw_buffer);

        let output_module = shader(
            device,
            "ravia_three_output",
            include_str!("shaders/output.wgsl").to_owned(),
        );
        let output_layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("ravia_three_output_layout"),
            entries: &[
                wgpu::BindGroupLayoutEntry {
                    binding: 0,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Texture {
                        sample_type: wgpu::TextureSampleType::Float { filterable: true },
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 1,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Sampler(wgpu::SamplerBindingType::Filtering),
                    count: None,
                },
                uniform_entry(2, false, std::mem::size_of::<OutputUniform>() as u64),
            ],
        });
        let output_pipeline_layout =
            device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
                label: Some("ravia_three_output_pipeline_layout"),
                bind_group_layouts: &[&output_layout],
                push_constant_ranges: &[],
            });
        let output_buffer = uniform_buffer(
            device,
            "ravia_three_output",
            std::mem::size_of::<OutputUniform>() as u64,
        );
        let sampler = device.create_sampler(&wgpu::SamplerDescriptor {
            label: Some("ravia_three_output_sampler"),
            mag_filter: wgpu::FilterMode::Linear,
            min_filter: wgpu::FilterMode::Linear,
            ..Default::default()
        });
        Some(Self {
            mesh_module,
            mesh_layout,
            camera_buffer,
            camera_group,
            draw_layout,
            draw_buffer,
            draw_group,
            draw_capacity,
            cache: HashMap::new(),
            output_module,
            output_layout,
            output_pipeline_layout,
            output_cache: HashMap::new(),
            output_buffer,
            sampler,
            output_group: None,
        })
    }

    /// Writes the camera and per-draw uniforms, growing the draw ring geometrically (never
    /// shrinking, clamped to `max_buffer_size`) when `draws` exceeds it. Returns the number of
    /// ring slots written; draws past it must be skipped.
    pub fn write_uniforms(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        camera: &CameraUniform,
        draws: &[DrawUniform],
    ) -> u64 {
        queue.write_buffer(&self.camera_buffer, 0, bytemuck::bytes_of(camera));
        let needed = draws.len() as u64;
        if needed > self.draw_capacity {
            // Dynamic offsets are `u32`: `slot × UNIFORM_SLOT` must not overflow either.
            let max_slots = (device.limits().max_buffer_size / UNIFORM_SLOT)
                .min(u64::from(u32::MAX) / UNIFORM_SLOT);
            let mut capacity = self.draw_capacity;
            while capacity < needed {
                capacity = capacity.saturating_mul(2);
            }
            let capacity = capacity.min(max_slots).max(self.draw_capacity);
            if capacity > self.draw_capacity {
                self.draw_buffer =
                    uniform_buffer(device, "ravia_three_draws", capacity * UNIFORM_SLOT);
                self.draw_group = draw_bind_group(device, &self.draw_layout, &self.draw_buffer);
                self.draw_capacity = capacity;
            }
        }
        let written = needed.min(self.draw_capacity);
        if written > 0 {
            queue.write_buffer(
                &self.draw_buffer,
                0,
                bytemuck::cast_slice(&draws[..written as usize]),
            );
        }
        written
    }

    /// Capacity of the per-draw ring in slots.
    pub const fn draw_capacity(&self) -> u64 {
        self.draw_capacity
    }

    /// Returns the pipeline for `key`, creating it on first use inside a validation error scope.
    /// A key whose creation failed stays failed (`None`) until the GPU state is dropped; the
    /// second tuple field is `true` when this call created (or failed to create) it.
    pub fn get(
        &mut self,
        device: &wgpu::Device,
        key: &PipelineKey,
    ) -> (Option<&wgpu::RenderPipeline>, bool) {
        let mut created = false;
        if !self.cache.contains_key(key) {
            created = true;
            let pipeline = self.create(device, key);
            self.cache.insert(*key, pipeline);
        }
        (self.cache.get(key).and_then(Option::as_ref), created)
    }

    /// Number of cached pipeline keys (including failed ones).
    pub fn cached(&self) -> usize {
        self.cache.len()
    }

    fn create(&self, device: &wgpu::Device, key: &PipelineKey) -> Option<wgpu::RenderPipeline> {
        let (vs, fs) = key.entry_points();
        let module = &self.mesh_module[module_index(key.kind)];
        let position = buffer_layout(12, &POSITION_ATTR);
        let buffers: &[wgpu::VertexBufferLayout<'_>] = match key.layout {
            VertexLayout::Position => &[position],
            VertexLayout::PositionNormal => &[position, buffer_layout(12, &NORMAL_ATTR)],
            VertexLayout::PositionColor3 => &[position, buffer_layout(12, &COLOR3_ATTR)],
            VertexLayout::PositionColor4 => &[position, buffer_layout(16, &COLOR4_ATTR)],
        };
        let (cull_mode, front_face) = key.primitive();
        device.push_error_scope(wgpu::ErrorFilter::Validation);
        let pipeline = device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some("ravia_three_mesh_pipeline"),
            layout: Some(&self.mesh_layout),
            vertex: wgpu::VertexState {
                module,
                entry_point: Some(vs),
                compilation_options: wgpu::PipelineCompilationOptions::default(),
                buffers,
            },
            primitive: wgpu::PrimitiveState {
                topology: if key.wireframe {
                    wgpu::PrimitiveTopology::LineList
                } else {
                    wgpu::PrimitiveTopology::TriangleList
                },
                strip_index_format: None,
                front_face,
                cull_mode,
                unclipped_depth: false,
                polygon_mode: wgpu::PolygonMode::Fill,
                conservative: false,
            },
            depth_stencil: Some(wgpu::DepthStencilState {
                format: DEPTH_FORMAT,
                depth_write_enabled: key.depth_write,
                depth_compare: if key.depth_test {
                    wgpu::CompareFunction::LessEqual
                } else {
                    wgpu::CompareFunction::Always
                },
                stencil: wgpu::StencilState::default(),
                bias: wgpu::DepthBiasState::default(),
            }),
            multisample: wgpu::MultisampleState {
                count: key.samples,
                mask: !0,
                alpha_to_coverage_enabled: false,
            },
            fragment: Some(wgpu::FragmentState {
                module,
                entry_point: Some(fs),
                compilation_options: wgpu::PipelineCompilationOptions::default(),
                targets: &[Some(wgpu::ColorTargetState {
                    format: HDR_FORMAT,
                    blend: key.blend.then_some(NORMAL_BLEND),
                    write_mask: wgpu::ColorWrites::ALL,
                })],
            }),
            multiview: None,
            cache: None,
        });
        if pop_error_scope(device) {
            None
        } else {
            Some(pipeline)
        }
    }

    /// Writes the output uniform and returns the output pipeline for `format` plus the bind group
    /// sampling `scene` (rebuilt when the target `generation` changes).
    pub fn output(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        format: wgpu::TextureFormat,
        scene: &wgpu::TextureView,
        generation: u64,
        uniform: &OutputUniform,
    ) -> Option<(&wgpu::RenderPipeline, &wgpu::BindGroup)> {
        queue.write_buffer(&self.output_buffer, 0, bytemuck::bytes_of(uniform));
        if self
            .output_group
            .as_ref()
            .is_none_or(|(g, _)| *g != generation)
        {
            let group = device.create_bind_group(&wgpu::BindGroupDescriptor {
                label: Some("ravia_three_output_group"),
                layout: &self.output_layout,
                entries: &[
                    wgpu::BindGroupEntry {
                        binding: 0,
                        resource: wgpu::BindingResource::TextureView(scene),
                    },
                    wgpu::BindGroupEntry {
                        binding: 1,
                        resource: wgpu::BindingResource::Sampler(&self.sampler),
                    },
                    wgpu::BindGroupEntry {
                        binding: 2,
                        resource: self.output_buffer.as_entire_binding(),
                    },
                ],
            });
            self.output_group = Some((generation, group));
        }
        if !self.output_cache.contains_key(&format) {
            device.push_error_scope(wgpu::ErrorFilter::Validation);
            let pipeline = device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
                label: Some("ravia_three_output_pipeline"),
                layout: Some(&self.output_pipeline_layout),
                vertex: wgpu::VertexState {
                    module: &self.output_module,
                    entry_point: Some("vs_fullscreen"),
                    compilation_options: wgpu::PipelineCompilationOptions::default(),
                    buffers: &[],
                },
                primitive: wgpu::PrimitiveState::default(),
                depth_stencil: None,
                multisample: wgpu::MultisampleState::default(),
                fragment: Some(wgpu::FragmentState {
                    module: &self.output_module,
                    entry_point: Some("fs_output"),
                    compilation_options: wgpu::PipelineCompilationOptions::default(),
                    targets: &[Some(wgpu::ColorTargetState {
                        format,
                        blend: None,
                        write_mask: wgpu::ColorWrites::ALL,
                    })],
                }),
                multiview: None,
                cache: None,
            });
            if pop_error_scope(device) {
                return None;
            }
            self.output_cache.insert(format, pipeline);
        }
        let pipeline = self.output_cache.get(&format)?;
        let group = &self.output_group.as_ref()?.1;
        Some((pipeline, group))
    }
}

/// Shader module of a material kind: 0 basic, 1 normal, 2 depth.
const fn module_index(kind: u32) -> usize {
    match kind {
        MATERIAL_BASIC => 0,
        MATERIAL_DEPTH => 2,
        _ => 1,
    }
}

fn uniform_buffer(device: &wgpu::Device, label: &str, size: u64) -> wgpu::Buffer {
    device.create_buffer(&wgpu::BufferDescriptor {
        label: Some(label),
        size,
        usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
        mapped_at_creation: false,
    })
}

fn draw_bind_group(
    device: &wgpu::Device,
    layout: &wgpu::BindGroupLayout,
    buffer: &wgpu::Buffer,
) -> wgpu::BindGroup {
    device.create_bind_group(&wgpu::BindGroupDescriptor {
        label: Some("ravia_three_draw_group"),
        layout,
        entries: &[wgpu::BindGroupEntry {
            binding: 0,
            resource: wgpu::BindingResource::Buffer(wgpu::BufferBinding {
                buffer,
                offset: 0,
                size: wgpu::BufferSize::new(DRAW_BINDING_SIZE),
            }),
        }],
    })
}
