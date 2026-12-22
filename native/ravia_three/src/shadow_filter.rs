//! Two separable variance passes and a bounded cache of projected texture sources.
use crate::shadow_atlas::Tile;
use crate::shadow_gpu::{self, group, layout, sampler_entry, texture_entry, Attachments};
use crate::shadow_pass::{viewport, Inputs, Ring};
use crate::textures::SamplerKey;
use wgpu::BindingResource::{Sampler, TextureView};

#[derive(PartialEq, Eq, Clone, Copy)]
struct Signature {
    slot: u32,
    id: u64,
    version: u32,
    sampler: SamplerKey,
}

struct Source {
    sig: Signature,
    group: wgpu::BindGroup,
}
struct Filter {
    layout: wgpu::BindGroupLayout,
    pipeline: wgpu::RenderPipeline,
}

#[derive(Default)]
pub struct Filters {
    pub creations: u64,
    #[cfg(test)]
    pub fail_blit: bool,
    blur: Option<[Filter; 2]>,
    project: Option<Filter>,
    sources: [Option<Source>; 4],
    signatures: [Option<Signature>; 4],
}

impl Filters {
    pub fn invalidate(&mut self) {
        self.signatures = [None; 4];
        self.sources = Default::default();
    }
    pub fn forget(&mut self, slot: u32) {
        for source in &mut self.sources {
            if source.as_ref().is_some_and(|s| s.sig.slot == slot) {
                *source = None;
            }
        }
        for sig in &mut self.signatures {
            if sig.is_some_and(|s| s.slot == slot) {
                *sig = None;
            }
        }
    }

    pub fn blur(
        &mut self,
        ctx: &mut Inputs<'_>,
        images: &mut Attachments,
        tiles: &[Tile],
        faces: &Ring,
    ) -> bool {
        let Some([vertical, horizontal]) = images.blur.as_ref() else {
            return false;
        };
        let Some(depth) = images.depth.as_ref() else {
            return false;
        };
        let b = &ctx.pipelines.shadow;
        if self.blur.is_none() {
            self.blur = shadow_gpu::checked(ctx.device, || [filter(ctx, 0), filter(ctx, 1)]);
            self.creations += 2;
        }
        let Some(filters) = &self.blur else {
            return false;
        };
        if images.sources.is_none() {
            self.creations += 2;
            images.sources = shadow_gpu::checked(ctx.device, || {
                [
                    group(ctx.device, &filters[0].layout, [TextureView(depth)]),
                    group(
                        ctx.device,
                        &filters[1].layout,
                        [TextureView(vertical), Sampler(&b.linear)],
                    ),
                ]
            });
        }
        let Some(sources) = &images.sources else {
            return false;
        };
        for (i, dest) in [vertical, horizontal].into_iter().enumerate() {
            let mut pass = color_pass(ctx.encoder, dest);
            pass.set_pipeline(&filters[i].pipeline);
            pass.set_bind_group(1, &sources[i], &[]);
            for (slot, tile) in tiles.iter().enumerate() {
                if ctx.lights.projections[tile.index / 6].shadow.face_count == 6 {
                    continue;
                }
                viewport(&mut pass, tile.rect);
                pass.set_bind_group(0, &faces.group, &[slot as u32 * 256]);
                pass.draw(0..3, 0..1);
            }
        }
        true
    }

    pub fn project(&mut self, ctx: &Inputs<'_>, images: &Attachments, slots: &[u32]) -> [bool; 4] {
        if self.project.is_none() {
            self.creations += 1;
            self.project = shadow_gpu::checked(ctx.device, || filter(ctx, 2));
        }
        let Some(filter) = &self.project else {
            return [false; 4];
        };
        let mut next = [None; 4];
        let mut encoder = None;
        for source in &mut self.sources {
            if source
                .as_ref()
                .is_some_and(|s| !slots.contains(&s.sig.slot))
            {
                *source = None;
            }
        }
        for (i, (dest, &slot)) in images.layers.iter().zip(slots).enumerate() {
            let Some(t) = ctx.textures.get(slot) else {
                continue;
            };
            let sig = Signature {
                slot,
                id: t.id,
                version: t.version,
                sampler: t.sampler,
            };
            next[i] = Some(sig);
            if self.signatures[i] == Some(sig) {
                continue;
            }
            let command = encoder.get_or_insert_with(|| {
                ctx.device.push_error_scope(wgpu::ErrorFilter::OutOfMemory);
                ctx.device.push_error_scope(wgpu::ErrorFilter::Validation);
                ctx.device
                    .create_command_encoder(&wgpu::CommandEncoderDescriptor {
                        label: Some("spotlight projections"),
                    })
            });
            let index = self
                .sources
                .iter()
                .position(|s| s.as_ref().is_some_and(|v| v.sig.slot == slot))
                .or_else(|| self.sources.iter().position(Option::is_none));
            let Some(k) = index else {
                next[i] = None;
                continue;
            };
            if self.sources[k]
                .as_ref()
                .is_none_or(|v| v.sig.id != sig.id || v.sig.sampler != sig.sampler)
            {
                self.creations += 1;
                let sampler = ctx.device.create_sampler(&t.sampler.descriptor());
                self.sources[k] = Some(Source {
                    sig,
                    group: group(
                        ctx.device,
                        &filter.layout,
                        [TextureView(&t.view), Sampler(&sampler)],
                    ),
                });
            }
            if let Some(source) = &self.sources[k] {
                let mut pass = color_pass(command, dest);
                pass.set_pipeline(&filter.pipeline);
                pass.set_bind_group(0, &source.group, &[]);
                pass.draw(0..3, 0..1);
            }
        }
        if let Some(command) = encoder {
            ctx.queue.submit([command.finish()]);
            #[cfg(test)]
            let forced = self.fail_blit;
            #[cfg(not(test))]
            let forced = false;
            if forced
                | crate::pipelines::pop_error_scope(ctx.device)
                | crate::pipelines::pop_error_scope(ctx.device)
            {
                self.invalidate();
                return [false; 4];
            }
        }
        self.signatures = next;
        next.map(|v| v.is_some())
    }
}

fn color_pass<'a>(
    encoder: &'a mut wgpu::CommandEncoder,
    dest: &wgpu::TextureView,
) -> wgpu::RenderPass<'a> {
    encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
        label: Some("shadow filter"),
        color_attachments: &[Some(wgpu::RenderPassColorAttachment {
            view: dest,
            resolve_target: None,
            ops: wgpu::Operations {
                load: wgpu::LoadOp::Clear(wgpu::Color::WHITE),
                store: wgpu::StoreOp::Store,
            },
        })],
        depth_stencil_attachment: None,
        timestamp_writes: None,
        occlusion_query_set: None,
    })
}

fn filter(ctx: &Inputs<'_>, index: usize) -> Filter {
    let device = ctx.device;
    let input = if index == 0 {
        layout(device, &[texture_entry(0, true, false)])
    } else {
        layout(
            device,
            &[texture_entry(0, false, false), sampler_entry(1, false)],
        )
    };
    let mut groups = vec![];
    if index < 2 {
        groups.push(&ctx.pipelines.shadow.face);
    }
    groups.push(&input);
    let pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
        label: Some("shadow filter"),
        bind_group_layouts: &groups,
        push_constant_ranges: &[],
    });
    let source = include_str!("shaders/shadow_filter.wgsl");
    let body=match index{
        0=>"@group(1) @binding(0) var src:texture_depth_2d;
            fn read_moments(p:vec2f,delta:f32)->vec2f{
                let d=textureLoad(src,vec2i(bound(p+vec2f(0,delta))),0);
                return vec2f(d,d*d);
            }",
        1=>"@group(1) @binding(0) var src:texture_2d<f32>; @group(1) @binding(1) var smp:sampler;
            fn read_moments(p:vec2f,delta:f32)->vec2f{
                let uv=bound(p+vec2f(delta,0))/vec2f(textureDimensions(src));
                let d=textureSampleLevel(src,smp,uv,0.0).rg;
                return vec2f(d.x,dot(d,d));
            }",
        _=>"@group(0) @binding(0) var src:texture_2d<f32>; @group(0) @binding(1) var smp:sampler;
            @fragment fn fs(v:Vertex)->@location(0) vec4f{return textureSampleLevel(src,smp,v.uv,0.0);}",
    };
    let code = if index < 2 {
        format!(
            "{source}\n{}\n{body}\n{}",
            include_str!("shaders/face.wgsl"),
            include_str!("shaders/variance.wgsl")
        )
    } else {
        format!("{source}\n{body}")
    };
    let module = device.create_shader_module(wgpu::ShaderModuleDescriptor {
        label: Some("shadow filter"),
        source: wgpu::ShaderSource::Wgsl(code.into()),
    });
    let _compiling = crate::Compiling;
    let pipeline = device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
        label: Some("shadow filter"),
        layout: Some(&pipeline_layout),
        vertex: wgpu::VertexState {
            module: &module,
            entry_point: Some("vs"),
            compilation_options: wgpu::PipelineCompilationOptions::default(),
            buffers: &[],
        },
        primitive: wgpu::PrimitiveState::default(),
        depth_stencil: None,
        multisample: wgpu::MultisampleState::default(),
        fragment: Some(wgpu::FragmentState {
            module: &module,
            entry_point: Some("fs"),
            compilation_options: wgpu::PipelineCompilationOptions::default(),
            targets: &[Some(wgpu::ColorTargetState {
                format: if index < 2 {
                    shadow_gpu::RG
                } else {
                    shadow_gpu::RGB
                },
                blend: None,
                write_mask: wgpu::ColorWrites::ALL,
            })],
        }),
        multiview: None,
        cache: None,
    });
    Filter {
        layout: input,
        pipeline,
    }
}
