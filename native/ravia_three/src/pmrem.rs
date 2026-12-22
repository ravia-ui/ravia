//! GPU `CubeUV` generation, ported from three.js r186 PMREMGenerator.js (MIT).
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
use crate::abi::{TEX_COLOR_SPACE_LINEAR, TEX_RGBA16F};
use crate::environment_abi::Record;
use crate::textures::{SamplerKey, TextureSlot};
use wgpu::util::DeviceExt;

const FORMAT: wgpu::TextureFormat = wgpu::TextureFormat::Rgba16Float;

pub fn fullscreen(
    device: &wgpu::Device,
    source: &str,
    samples: u32,
    depth: bool,
) -> wgpu::RenderPipeline {
    let module = device.create_shader_module(wgpu::ShaderModuleDescriptor {
        label: Some("Three environment"),
        source: wgpu::ShaderSource::Wgsl(source.into()),
    });
    let _compiling = crate::Compiling;
    device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
        label: Some("Three environment"),
        layout: None,
        vertex: wgpu::VertexState {
            module: &module,
            entry_point: Some("vs_main"),
            buffers: &[],
            compilation_options: wgpu::PipelineCompilationOptions::default(),
        },
        primitive: wgpu::PrimitiveState::default(),
        depth_stencil: depth.then_some(wgpu::DepthStencilState {
            format: wgpu::TextureFormat::Depth24Plus,
            depth_write_enabled: false,
            depth_compare: wgpu::CompareFunction::Always,
            stencil: wgpu::StencilState::default(),
            bias: wgpu::DepthBiasState::default(),
        }),
        multisample: wgpu::MultisampleState {
            count: samples,
            ..Default::default()
        },
        fragment: Some(wgpu::FragmentState {
            module: &module,
            entry_point: Some("fs_main"),
            compilation_options: wgpu::PipelineCompilationOptions::default(),
            targets: &[Some(FORMAT.into())],
        }),
        multiview: None,
        cache: None,
    })
}

pub fn target(device: &wgpu::Device, job: &Record, id: u64) -> TextureSlot {
    let width = 3 * job.a.max(112);
    let height = 4 * job.a;
    let texture = device.create_texture(&wgpu::TextureDescriptor {
        label: Some("Three radiance atlas"),
        size: wgpu::Extent3d {
            width,
            height,
            depth_or_array_layers: 1,
        },
        mip_level_count: 1,
        sample_count: 1,
        dimension: wgpu::TextureDimension::D2,
        format: FORMAT,
        usage: wgpu::TextureUsages::TEXTURE_BINDING
            | wgpu::TextureUsages::RENDER_ATTACHMENT
            | wgpu::TextureUsages::COPY_SRC,
        view_formats: &[],
    });
    let view = texture.create_view(&wgpu::TextureViewDescriptor::default());
    TextureSlot {
        texture,
        view,
        cube: false,
        generated: true,
        mip_views: std::sync::OnceLock::new(),
        id,
        share: 0,
        width,
        height,
        format: TEX_RGBA16F,
        color_space: TEX_COLOR_SPACE_LINEAR,
        levels: 1,
        bytes: u64::from(width) * u64::from(height) * 8,
        version: job.b,
        sampler: SamplerKey::DEFAULT,
    }
}

struct Filter<'a> {
    device: &'a wgpu::Device,
    queue: &'a wgpu::Queue,
    sampler: wgpu::Sampler,
    encoder: wgpu::CommandEncoder,
    size: u32,
}

impl Filter<'_> {
    fn draw(
        &mut self,
        pipeline: &wgpu::RenderPipeline,
        src: &TextureSlot,
        dst: &TextureSlot,
        level: u32,
        params: [f32; 3],
    ) {
        let side = (self.size >> level).max(16);
        let x = 3 * side * (level + 4).saturating_sub(self.size.ilog2());
        let y = 4 * (self.size - side);
        let values = [
            x as f32,
            y as f32,
            side as f32,
            params[0],
            params[1],
            params[2],
            0.,
            0.,
        ];
        let uniform = self
            .device
            .create_buffer_init(&wgpu::util::BufferInitDescriptor {
                label: Some("filter parameters"),
                contents: bytemuck::bytes_of(&values),
                usage: wgpu::BufferUsages::UNIFORM,
            });
        let group = crate::shadow_gpu::group(
            self.device,
            &pipeline.get_bind_group_layout(0),
            [
                uniform.as_entire_binding(),
                wgpu::BindingResource::Sampler(&self.sampler),
                wgpu::BindingResource::TextureView(&src.view),
            ],
        );
        let mut pass = self.encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
            label: Some("Three PMREM"),
            color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                view: &dst.view,
                resolve_target: None,
                ops: wgpu::Operations {
                    load: wgpu::LoadOp::Load,
                    store: wgpu::StoreOp::Store,
                },
            })],
            ..Default::default()
        });
        pass.set_viewport(
            x as f32,
            y as f32,
            (3 * side) as f32,
            (2 * side) as f32,
            0.,
            1.,
        );
        pass.set_scissor_rect(x, y, 3 * side, 2 * side);
        pass.set_pipeline(pipeline);
        pass.set_bind_group(0, &group, &[]);
        pass.draw(0..3, 0..1);
    }

    /// Submits the recorded passes and waits for them. Metal keeps separate tiler memory for every
    /// pass of a command buffer until it completes (about 2.5 MiB each on Apple GPUs), so a bake in
    /// one submission briefly costs over 45 MiB. One level at a time reuses that memory.
    ///
    /// This blocks the frame thread: about 40 ms for a whole bake against 21 ms in one submission,
    /// measured on an M-series Mac only and not on a phone.
    ///
    /// A rejected submission lands in the error scope around [`filter`], so the bake reports failure.
    /// The wait has no failure to return: wgpu 24 panics when a poll fails (the FFI layer catches it),
    /// and `MaintainResult` only says whether the queue is empty.
    fn flush(&mut self) {
        let next = self
            .device
            .create_command_encoder(&wgpu::CommandEncoderDescriptor::default());
        let submission = self
            .queue
            .submit([std::mem::replace(&mut self.encoder, next).finish()]);
        let _ = self
            .device
            .poll(wgpu::Maintain::WaitForSubmissionIndex(submission));
    }
}

pub fn filter(
    device: &wgpu::Device,
    queue: &wgpu::Queue,
    job: &Record,
    input: Option<&TextureSlot>,
    output: &TextureSlot,
    sigma: f32,
) -> bool {
    let source = concat!(
        include_str!("shaders/cube_uv.wgsl"),
        "\n",
        include_str!("shaders/pmrem.wgsl")
    );
    let Some(pipeline) = crate::shadow_gpu::checked(device, || {
        fullscreen(
            device,
            &format!("{source}\n{}", include_str!("shaders/pmrem_filter.wgsl")),
            1,
            false,
        )
    }) else {
        return false;
    };
    let mut filter = Filter {
        device,
        queue,
        sampler: device.create_sampler(&SamplerKey::DEFAULT.descriptor()),
        encoder: device.create_command_encoder(&wgpu::CommandEncoderDescriptor::default()),
        size: job.a,
    };
    let Some(scratch) = crate::shadow_gpu::checked(device, || target(device, job, 0)) else {
        return false;
    };
    let top = job.a.ilog2();
    if let Some(raw) = input {
        let body = if raw.cube {
            "@group(0) @binding(2) var image:texture_cube<f32>; fn evaluate(n:vec3f)->vec3f{return textureSampleLevel(image,linear_sampler,vec3f(-n.x,n.yz),0.0).rgb;}"
        } else {
            "@group(0) @binding(2) var image:texture_2d<f32>; fn evaluate(n:vec3f)->vec3f{return textureSampleLevel(image,linear_sampler,panorama(n),0.0).rgb;}"
        };
        let Some(convert) = crate::shadow_gpu::checked(device, || {
            fullscreen(device, &format!("{source}\n{body}"), 1, false)
        }) else {
            return false;
        };
        filter.draw(&convert, raw, output, 0, [0.; 3]);
    }
    if sigma > 0. {
        let p = [
            top as f32,
            0.,
            sigma.min(std::f32::consts::PI) * std::f32::consts::FRAC_1_SQRT_2,
        ];
        filter.draw(&pipeline, output, &scratch, 0, p);
        filter.draw(&pipeline, &scratch, output, 0, p);
    }
    filter.flush();
    let last = top + 2;
    for i in 1..=last {
        let r = i as f32 / last as f32;
        let q = (i - 1) as f32 / last as f32;
        let mip = top as f32 - i as f32;
        let roughness = (r * r - q * q).sqrt() * 1.25 * r;
        filter.draw(&pipeline, output, &scratch, i, [mip + 1., roughness, 0.]);
        filter.draw(&pipeline, &scratch, output, i, [mip, 0., 0.]);
        filter.flush();
    }
    true
}

impl crate::Renderer {
    pub(crate) fn bake(&mut self, input: &crate::FrameInput<'_>, job: &Record) -> bool {
        let Some(gpu) = &self.gpu else {
            return false;
        };
        let (device, queue) = (gpu.device.clone(), gpu.queue.clone());
        if device.limits().max_texture_dimension_2d < (4 * job.a).max(336) {
            return false;
        }
        // Refuse the capture before allocating either large candidate image.
        let _depth = if job.flags == 3 {
            let Some(depth) = self.capture_reservation(job.a) else {
                return false;
            };
            Some(depth)
        } else {
            None
        };
        let id = self.textures.next_id();
        let Some(output) = crate::shadow_gpu::checked(&device, || target(&device, job, id)) else {
            return false;
        };
        let (source, sigma) = if job.flags == 3 {
            let Some(capture) = input
                .environment
                .iter()
                .find(|r| r.kind == 5 && r.slot == job.c)
            else {
                return false;
            };
            if crate::shadow_gpu::checked(&device, || self.capture(input, capture, &output, job.a))
                != Some(true)
            {
                return false;
            }
            (None, capture.p[5])
        } else {
            let Some(source) = self.textures.get_any(job.source) else {
                return false;
            };
            if source.cube != (job.flags == 2) {
                return false;
            }
            (Some(source), 0.)
        };
        if crate::shadow_gpu::checked(&device, || {
            filter(&device, &queue, job, source, &output, sigma)
        }) != Some(true)
        {
            return false;
        }
        self.shadows.forget_environments();
        self.environment.background.invalidate();
        self.maps.forget_texture(job.slot);
        self.textures.install(job.slot, output);
        true
    }
}
