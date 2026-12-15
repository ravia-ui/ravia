// Ported from three.js r186 (ShadowBaseNode), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

//! Encode depth before the HDR pass. Dynamic slots are distinct for every face and caster.
use crate::abi::{
    RaviaThreeDrawItem, ITEM_FRUSTUM_CULLED, ITEM_NEGATIVE_DETERMINANT, MAP_DISPLACEMENT,
    SIDE_DOUBLE,
};
use crate::lights::LightSet;
use crate::material_maps::MaterialMaps;
use crate::pipelines::{self, DrawUniform, PipelineKey, Pipelines, VertexLayout, CASTER};
use crate::resources::Resources;
use crate::scene::{self, Frustum, Mat4};
use crate::shadow_abi::{inverse, Projection};
use crate::shadow_gpu::Cache;
use crate::textures::Textures;

#[repr(C)]
#[derive(Clone, Copy, Default, bytemuck::Pod, bytemuck::Zeroable)]
struct Metadata {
    projection: Mat4,
    light_near: [f32; 4],
    params: [f32; 4],
    far: [f32; 4],
    flags: [u32; 4],
}
const _: () = assert!(size_of::<Metadata>() == 128);

pub struct Ring {
    pub group: wgpu::BindGroup,
    buffer: wgpu::Buffer,
    capacity: u64,
}

fn upload<T: bytemuck::Pod>(
    ring: &mut Option<Ring>,
    device: &wgpu::Device,
    queue: &wgpu::Queue,
    layout: &wgpu::BindGroupLayout,
    data: &[T],
) -> bool {
    let bytes = bytemuck::cast_slice(data);
    let len = bytes.len() as u64;
    let limit = device.limits().max_buffer_size.min(u64::from(u32::MAX));
    if len > limit {
        return false;
    }
    if ring.as_ref().is_none_or(|r| r.capacity < len) {
        let capacity = len.next_power_of_two().max(256).min(limit);
        let Some(next) = crate::shadow_gpu::checked(device, || {
            let buffer = pipelines::uniform_buffer(device, "shadow ring", capacity);
            let group = pipelines::draw_bind_group(device, layout, &buffer);
            Ring {
                group,
                buffer,
                capacity,
            }
        }) else {
            return false;
        };
        *ring = Some(next);
    }
    if let Some(r) = ring {
        if len > 0 {
            queue.write_buffer(&r.buffer, 0, bytes);
        }
    }
    true
}

#[derive(Default)]
pub struct Passes {
    draws: Vec<DrawUniform>,
    faces: Vec<[[f32; 4]; 16]>,
    records: Vec<Metadata>,
    rects: Vec<[f32; 4]>,
    caster_ring: Option<Ring>,
    face_ring: Option<Ring>,
}

pub struct Inputs<'a> {
    pub device: &'a wgpu::Device,
    pub queue: &'a wgpu::Queue,
    pub encoder: &'a mut wgpu::CommandEncoder,
    pub pipelines: &'a mut Pipelines,
    pub maps: &'a mut MaterialMaps,
    pub resources: &'a Resources,
    pub textures: &'a Textures,
    pub casters: &'a [RaviaThreeDrawItem],
    pub lights: &'a LightSet,
    pub view: &'a Mat4,
}

pub fn viewport(pass: &mut wgpu::RenderPass<'_>, [x, y, w, h]: [u32; 4]) {
    pass.set_viewport(x as f32, y as f32, w as f32, h as f32, 0.0, 1.0);
    pass.set_scissor_rect(x, y, w, h);
}

impl Cache {
    pub fn bind<'a>(&'a self, pipelines: &'a Pipelines, mode: u32) -> &'a wgpu::BindGroup {
        self.images
            .as_ref()
            .map_or(&pipelines.shadow.placeholder, |a| {
                &a.groups[usize::from(mode == 2)]
            })
    }

    pub fn encode(&mut self, mut ctx: Inputs<'_>, scene_bytes: u64) -> (u32, u32) {
        let projections = &ctx.lights.projections;
        let mode = ctx.lights.uniform.mode[1];
        self.ensure(
            ctx.device,
            &ctx.pipelines.shadow,
            scene_bytes,
            projections,
            mode == 3,
            ctx.textures,
        );
        if projections.is_empty() {
            return (0, 0);
        }
        let inverse = inverse(ctx.view);
        let passes = &mut self.passes;
        passes.records.clear();
        passes.rects.clear();
        passes.rects.resize(6 * projections.len(), [0.0; 4]);
        passes.faces.clear();
        for tile in &self.plan.tiles {
            let s = &projections[tile.index / 6].shadow;
            let mut slot = [[0.0; 4]; 16];
            slot[..4]
                .as_flattened_mut()
                .copy_from_slice(&s.matrices[tile.index % 6]);
            slot[4] = tile.rect.map(|n| n as f32);
            slot[5] = [s.radius, s.blur_samples as f32, 0.0, 0.0];
            passes.rects[tile.index] = slot[4];
            passes.faces.push(slot);
        }
        let mut failed = 0_u128;
        let mut ready = [false; 4];
        if let (Some(images), Some(_)) = (&mut self.images, inverse) {
            if let Some(depth) = &images.depth {
                if let Some(face) = passes.prepare(&ctx) {
                    failed = depth_pass(&mut ctx, depth, &self.plan.tiles, face);
                    if images.blur.is_some()
                        && !self
                            .filters
                            .blur(&mut ctx, images, &self.plan.tiles, face.0)
                    {
                        for (i, p) in projections.iter().enumerate() {
                            if p.shadow.face_count == 1 {
                                failed |= 1 << i;
                            }
                        }
                    }
                } else {
                    failed = u128::MAX;
                }
            }
            if !images.layers.is_empty() {
                ready = self.filters.project(&ctx, images, &self.plan.slots);
            }
        }
        let mut flags = if self.plan.budget { 32 } else { 0 };
        let mut errors = 0;
        for (i, p) in projections.iter().enumerate() {
            let s = &p.shadow;
            let rect = passes.rects[i * 6];
            let active = p.depth && inverse.is_some() && rect[2] > 0.0 && failed & (1 << i) == 0;
            let mut loss =
                p.depth && (!active || rect[2] as u32 != s.width || rect[3] as u32 != s.height);
            if active {
                flags += 256;
            }
            let mut layer = 0;
            if s.map_slot != u32::MAX {
                let index = self.plan.slots.iter().position(|slot| *slot == s.map_slot);
                if let Some(k) = index.filter(|k| ready[*k]) {
                    layer = k as u32 + 1;
                    loss |= self.plan.reduced_maps;
                } else if index.is_none() || ctx.textures.get(s.map_slot).is_some() {
                    flags |= 64;
                    loss = true;
                }
            }
            if loss {
                flags |= 16;
                errors += 1;
            }
            passes
                .records
                .push(metadata(p, inverse.unwrap_or([0.0; 16]), active, layer));
        }
        let b = &ctx.pipelines.shadow;
        ctx.queue
            .write_buffer(&b.metadata, 0, bytemuck::cast_slice(&passes.records));
        ctx.queue
            .write_buffer(&b.rects, 0, bytemuck::cast_slice(&passes.rects));
        (flags, errors)
    }
}

fn metadata(p: &Projection, inverse: Mat4, depth: bool, layer: u32) -> Metadata {
    let s = &p.shadow;
    Metadata {
        projection: if s.face_count == 6 {
            inverse
        } else {
            scene::mul(&s.matrices[0], &inverse)
        },
        light_near: [p.position[0], p.position[1], p.position[2], s.near],
        params: [s.bias, s.normal_bias, s.radius, s.intensity],
        far: [s.far, 0.0, 0.0, 0.0],
        flags: [u32::from(depth), layer, s.blur_samples, 0],
    }
}

impl Passes {
    pub fn ring_bytes(&self) -> u64 {
        self.caster_ring.as_ref().map_or(0, |r| r.capacity)
            + self.face_ring.as_ref().map_or(0, |r| r.capacity)
    }

    pub const fn capacity(&self) -> usize {
        self.draws.capacity()
            + self.faces.capacity()
            + self.records.capacity()
            + self.rects.capacity()
    }
    fn prepare(&mut self, ctx: &Inputs<'_>) -> Option<(&Ring, &Ring)> {
        self.draws.clear();
        for item in ctx.casters {
            let material = ctx.resources.material(item.material)?;
            self.draws.push(DrawUniform {
                model_view: item.world,
                params: [material.alpha_test, 0.0, 0.0, 0.0],
                ..Default::default()
            });
        }
        if !upload(
            &mut self.face_ring,
            ctx.device,
            ctx.queue,
            &ctx.pipelines.shadow.face,
            &self.faces,
        ) || !upload(
            &mut self.caster_ring,
            ctx.device,
            ctx.queue,
            &ctx.pipelines.draw_layout,
            &self.draws,
        ) {
            return None;
        }
        Some((self.face_ring.as_ref()?, self.caster_ring.as_ref()?))
    }
}

fn depth_pass(
    ctx: &mut Inputs<'_>,
    depth: &wgpu::TextureView,
    tiles: &[crate::shadow_atlas::Tile],
    (faces, casters): (&Ring, &Ring),
) -> u128 {
    let mut pass = ctx.encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
        label: Some("shadow atlas"),
        color_attachments: &[],
        depth_stencil_attachment: Some(wgpu::RenderPassDepthStencilAttachment {
            view: depth,
            depth_ops: Some(wgpu::Operations {
                load: wgpu::LoadOp::Clear(1.0),
                store: wgpu::StoreOp::Store,
            }),
            stencil_ops: None,
        }),
        timestamp_writes: None,
        occlusion_query_set: None,
    });
    let mut failed = 0;
    for (slot, tile) in tiles.iter().enumerate() {
        viewport(&mut pass, tile.rect);
        pass.set_bind_group(0, &faces.group, &[slot as u32 * 256]);
        let projection = &ctx.lights.projections[tile.index / 6].shadow.matrices[tile.index % 6];
        let frustum = Frustum::from_projection(projection);
        for (j, item) in ctx.casters.iter().enumerate() {
            if item.flags & ITEM_FRUSTUM_CULLED != 0 && !frustum.intersects_sphere(item.sphere) {
                continue;
            }
            let (Some(m), Some(g)) = (
                ctx.resources.material(item.material),
                ctx.resources.geometry(item.geometry),
            ) else {
                continue;
            };
            if g.position.is_none() {
                continue;
            }
            let Some(range) = g.draw_range(item.draw_start, item.draw_count, false) else {
                continue;
            };
            let maps = ctx.maps.draw_maps(item.material, m.kind);
            let mut bits = 0;
            if maps.mask & (1 << MAP_DISPLACEMENT) != 0 && g.normal.is_some() {
                bits |= VertexLayout::NORMAL;
            }
            if maps.uv0 && g.uv.is_some() {
                bits |= VertexLayout::UV;
            }
            if maps.uv1 && g.uv1.is_some() {
                bits |= VertexLayout::UV1;
            }
            let key = PipelineKey {
                environment: 0,
                kind: CASTER,
                side: if ctx.lights.uniform.mode[1] == 3 || m.side == SIDE_DOUBLE {
                    m.side
                } else {
                    m.side ^ 1
                },
                negative_determinant: item.flags & ITEM_NEGATIVE_DETERMINANT != 0,
                blend: false,
                alpha_test: false,
                depth_test: true,
                depth_write: true,
                wireframe: false,
                flat: false,
                layout: VertexLayout(bits),
                samples: 1,
                maps: maps.mask,
            };
            let layout = (key.maps != 0).then(|| ctx.maps.layout(ctx.device, key.maps));
            let (Some(pipeline), _) = ctx.pipelines.get(ctx.device, &key, layout) else {
                failed |= 1 << (tile.index / 6);
                continue;
            };
            pass.set_pipeline(pipeline);
            pass.set_bind_group(1, &casters.group, &[j as u32 * 256]);
            if key.maps != 0 {
                let Some(group) =
                    ctx.maps
                        .bind(ctx.device, ctx.queue, ctx.textures, item.material, m.kind)
                else {
                    failed |= 1 << (tile.index / 6);
                    continue;
                };
                pass.set_bind_group(2, group, &[]);
            }
            bind_vertices(&mut pass, g, bits);
            let span = range.first..range.first + range.count;
            if let Some(ix) = &g.index {
                pass.set_index_buffer(ix.buffer.slice(..), ix.format);
                pass.draw_indexed(span, 0, 0..1);
            } else {
                pass.draw(span, 0..1);
            }
        }
    }
    failed
}

fn bind_vertices(pass: &mut wgpu::RenderPass<'_>, g: &crate::resources::Geometry, bits: u8) {
    let Some(position) = &g.position else {
        return;
    };
    pass.set_vertex_buffer(0, position.buffer.slice(..));
    let mut index = 1;
    for (bit, attr) in [
        (VertexLayout::NORMAL, &g.normal),
        (VertexLayout::UV, &g.uv),
        (VertexLayout::UV1, &g.uv1),
    ] {
        if let Some(a) = attr.as_ref().filter(|_| bits & bit != 0) {
            pass.set_vertex_buffer(index, a.buffer.slice(..));
            index += 1;
        }
    }
}
