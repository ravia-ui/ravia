// Ported from three.js r186 (src/renderers/webgpu/utils/WebGPUTexturePassUtils.js `generateMipmaps`
// and its `mipmapSource` fullscreen-triangle blit), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

//! Render-pass mip generation (plan F2b D4): each level is a fullscreen-triangle blit of the
//! previous one through a linear sampler. `submit` has no encoder, so the generator records its
//! own and calls `queue.submit` once per `submit` that uploaded mip-mapped textures.

use std::collections::HashMap;

/// r186 `mipmapSource` (2D path; `flipY` is applied at upload instead).
const MIPMAP_WGSL: &str = r"
struct Varys {
    @builtin(position) position: vec4<f32>,
    @location(0) uv: vec2<f32>,
}

@vertex
fn vs_mip(@builtin(vertex_index) index: u32) -> Varys {
    var pos = array(vec2<f32>(-1.0, -1.0), vec2<f32>(-1.0, 3.0), vec2<f32>(3.0, -1.0));
    let p = pos[index];
    var out: Varys;
    out.uv = p * vec2<f32>(0.5, -0.5) + vec2<f32>(0.5);
    out.position = vec4<f32>(p, 0.0, 1.0);
    return out;
}

@group(0) @binding(0) var mip_sampler: sampler;
@group(0) @binding(1) var mip_source: texture_2d<f32>;

@fragment
fn fs_mip(in: Varys) -> @location(0) vec4<f32> {
    return textureSample(mip_source, mip_sampler, in.uv);
}
";

/// Device-bound mip generator with a pipeline per render format.
pub struct MipGenerator {
    module: wgpu::ShaderModule,
    layout: wgpu::BindGroupLayout,
    pipeline_layout: wgpu::PipelineLayout,
    sampler: wgpu::Sampler,
    pipelines: HashMap<wgpu::TextureFormat, wgpu::RenderPipeline>,
    /// `queue.submit` calls made so far (tests assert one per mip-mapping `submit`).
    #[cfg(test)]
    submits: u64,
}

impl MipGenerator {
    /// Creates the shader, layouts and the linear sampler (r186 `mipmapSampler`).
    pub fn new(device: &wgpu::Device) -> Self {
        let module = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("ravia_three_mipmaps"),
            source: wgpu::ShaderSource::Wgsl(MIPMAP_WGSL.into()),
        });
        let layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("ravia_three_mip_layout"),
            entries: &[
                wgpu::BindGroupLayoutEntry {
                    binding: 0,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Sampler(wgpu::SamplerBindingType::Filtering),
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 1,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Texture {
                        sample_type: wgpu::TextureSampleType::Float { filterable: true },
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                },
            ],
        });
        let pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("ravia_three_mip_pipeline_layout"),
            bind_group_layouts: &[&layout],
            push_constant_ranges: &[],
        });
        let sampler = device.create_sampler(&wgpu::SamplerDescriptor {
            label: Some("ravia_three_mip_sampler"),
            mag_filter: wgpu::FilterMode::Linear,
            min_filter: wgpu::FilterMode::Linear,
            ..Default::default()
        });
        Self {
            module,
            layout,
            pipeline_layout,
            sampler,
            pipelines: HashMap::new(),
            #[cfg(test)]
            submits: 0,
        }
    }

    /// `queue.submit` calls made so far.
    #[cfg(test)]
    pub const fn submits(&self) -> u64 {
        self.submits
    }

    fn pipeline(
        &mut self,
        device: &wgpu::Device,
        format: wgpu::TextureFormat,
    ) -> &wgpu::RenderPipeline {
        let Self {
            module,
            pipeline_layout,
            pipelines,
            ..
        } = self;
        pipelines.entry(format).or_insert_with(|| {
            let _compiling = crate::Compiling;
            device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
                label: Some("ravia_three_mip_pipeline"),
                layout: Some(pipeline_layout),
                vertex: wgpu::VertexState {
                    module,
                    entry_point: Some("vs_mip"),
                    compilation_options: wgpu::PipelineCompilationOptions::default(),
                    buffers: &[],
                },
                primitive: wgpu::PrimitiveState::default(),
                depth_stencil: None,
                multisample: wgpu::MultisampleState::default(),
                fragment: Some(wgpu::FragmentState {
                    module,
                    entry_point: Some("fs_mip"),
                    compilation_options: wgpu::PipelineCompilationOptions::default(),
                    targets: &[Some(wgpu::ColorTargetState {
                        format,
                        blend: None,
                        write_mask: wgpu::ColorWrites::ALL,
                    })],
                }),
                multiview: None,
                cache: None,
            })
        })
    }

    /// Fills levels `1..` of every texture from level 0 (sRGB formats are filtered in linear
    /// space through their `*-srgb` views, as r186), in one encoder and one `queue.submit`.
    pub fn generate<'a>(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        textures: impl Iterator<Item = &'a crate::textures::TextureSlot>,
    ) {
        let mut encoder = device.create_command_encoder(&wgpu::CommandEncoderDescriptor {
            label: Some("ravia_three_mipmaps"),
        });
        for slot in textures {
            let texture = &slot.texture;
            let pipeline = self.pipeline(device, texture.format()).clone();
            let views = slot.mip_views.get_or_init(|| {
                let mut views = Vec::new();
                for layer in 0..texture.depth_or_array_layers() {
                    for level in 1..texture.mip_level_count() {
                        let view = |base: u32| {
                            texture.create_view(&wgpu::TextureViewDescriptor {
                                dimension: Some(wgpu::TextureViewDimension::D2),
                                base_array_layer: layer,
                                array_layer_count: Some(1),
                                base_mip_level: base,
                                mip_level_count: Some(1),
                                ..Default::default()
                            })
                        };
                        let source = view(level - 1);
                        let target = view(level);
                        let group = device.create_bind_group(&wgpu::BindGroupDescriptor {
                            label: Some("ravia_three_mip_group"),
                            layout: &self.layout,
                            entries: &[
                                wgpu::BindGroupEntry {
                                    binding: 0,
                                    resource: wgpu::BindingResource::Sampler(&self.sampler),
                                },
                                wgpu::BindGroupEntry {
                                    binding: 1,
                                    resource: wgpu::BindingResource::TextureView(&source),
                                },
                            ],
                        });
                        views.push((target, group));
                    }
                }
                views
            });
            for (target, group) in views {
                let mut pass = encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
                    label: Some("ravia_three_mip_pass"),
                    color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                        view: target,
                        resolve_target: None,
                        ops: wgpu::Operations {
                            load: wgpu::LoadOp::Clear(wgpu::Color::TRANSPARENT),
                            store: wgpu::StoreOp::Store,
                        },
                    })],
                    depth_stencil_attachment: None,
                    timestamp_writes: None,
                    occlusion_query_set: None,
                });
                pass.set_pipeline(&pipeline);
                pass.set_bind_group(0, group, &[]);
                pass.draw(0..3, 0..1);
            }
        }
        queue.submit(Some(encoder.finish()));
        #[cfg(test)]
        {
            self.submits += 1;
        }
    }
}
