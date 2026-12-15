//! Live six-face capture, ported from three.js r186 PMREMGenerator.js (MIT).
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
use super::{scene, CameraUniform, MeshPass, Pipelines, RaviaThreeInfo, Renderer, SortEntry};
use crate::{environment_abi::Record, textures::TextureSlot, FrameInput};

fn camera(face: u32, p: &[f32; 16]) -> CameraUniform {
    let (x, y, z) = match face {
        0 => ([0., 0., 1.], [0., 1., 0.], [-1., 0., 0.]),
        1 => ([-1., 0., 0.], [0., 0., 1.], [0., 1., 0.]),
        2 => ([-1., 0., 0.], [0., 1., 0.], [0., 0., -1.]),
        3 => ([0., 0., -1.], [0., 1., 0.], [1., 0., 0.]),
        4 => ([-1., 0., 0.], [0., 0., -1.], [0., -1., 0.]),
        _ => ([1., 0., 0.], [0., 1., 0.], [0., 0., 1.]),
    };
    let translate = |a: [f32; 3]| -(p[2].mul_add(a[2], p[0].mul_add(a[0], p[1] * a[1])));
    let depth_scale = p[4] / (p[3] - p[4]);
    CameraUniform {
        view: [
            x[0],
            y[0],
            z[0],
            0.,
            x[1],
            y[1],
            z[1],
            0.,
            x[2],
            y[2],
            z[2],
            0.,
            translate(x),
            translate(y),
            translate(z),
            1.,
        ],
        projection: [
            1.,
            0.,
            0.,
            0.,
            0.,
            1.,
            0.,
            0.,
            0.,
            0.,
            depth_scale,
            -1.,
            0.,
            0.,
            p[3] * depth_scale,
            0.,
        ],
    }
}

impl Renderer {
    pub(crate) fn capture_inputs_match(
        &self,
        frame: &FrameInput<'_>,
        scope: u32,
        matches: impl Fn(u32) -> bool,
    ) -> bool {
        if frame.environment.iter().any(|r| {
            (r.kind == 1 && r.a == scope && matches(r.slot))
                || (r.kind == 2 && r.b == scope && matches(r.source))
        }) {
            return true;
        }
        let Some(row) = frame
            .environment
            .iter()
            .find(|r| r.kind == 5 && r.slot == scope)
        else {
            return true;
        };
        frame.items[row.a as usize..(row.a + row.b) as usize]
            .iter()
            .any(|item| {
                self.maps.record(item.material).is_some_and(|maps| {
                    maps.maps.iter().enumerate().any(|(i, entry)| {
                        maps.mask & (1 << i) != 0
                            && entry.texture != crate::abi::MAP_NO_TEXTURE
                            && matches(entry.texture)
                    })
                })
            })
    }

    pub(crate) fn capture_reservation(&self, face: u32) -> Option<crate::Reservation> {
        let bytes = 48 * u64::from(face.max(112)) * u64::from(face);
        let existing = self.shadows.bytes() + self.targets.current().map_or(0, |t| t.bytes);
        if self.shadows.cap.is_some_and(|cap| existing + bytes > cap) {
            return None;
        }
        self.pool.try_reserve(bytes)
    }

    // Runs after all uploads, before the main lists and camera buffers are built.
    pub(crate) fn capture(
        &mut self,
        frame: &FrameInput<'_>,
        r: &Record,
        output: &TextureSlot,
        size: u32,
    ) -> bool {
        let Some(gpu) = self.gpu.as_mut() else {
            return false;
        };
        if gpu.pipelines.is_none() {
            gpu.pipelines = Pipelines::new(&gpu.device, &gpu.queue);
        }
        let device = gpu.device.clone();
        let queue = gpu.queue.clone();
        let Some(depth) = crate::shadow_gpu::checked(&device, || {
            device
                .create_texture(&wgpu::TextureDescriptor {
                    label: Some("Three capture depth"),
                    size: output.texture.size(),
                    mip_level_count: 1,
                    sample_count: 1,
                    dimension: wgpu::TextureDimension::D2,
                    format: crate::targets::DEPTH_FORMAT,
                    usage: wgpu::TextureUsages::RENDER_ATTACHMENT,
                    view_formats: &[],
                })
                .create_view(&wgpu::TextureViewDescriptor::default())
        }) else {
            return false;
        };
        self.environment.load(frame.environment, r.slot);
        let before = self.pending_errors;
        for face in 0..6 {
            let camera = camera(face, &r.p);
            self.capture_lists(frame, r, &camera);
            let Some(pipelines) = self.gpu.as_mut().and_then(|gpu| gpu.pipelines.as_mut()) else {
                return false;
            };
            let usable = pipelines.write_uniforms(
                &device,
                &queue,
                (&camera, &self.lights.uniform, &self.lights.lights),
                &self.uniforms,
            );
            let mut encoder =
                device.create_command_encoder(&wgpu::CommandEncoderDescriptor::default());
            let clear = wgpu::Color {
                r: f64::from(r.p[6]),
                g: f64::from(r.p[7]),
                b: f64::from(r.p[8]),
                a: f64::from(r.p[9]),
            };
            {
                let mut pass = encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
                    label: Some("Three capture face"),
                    color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                        view: &output.view,
                        resolve_target: None,
                        ops: wgpu::Operations {
                            load: if face == 0 {
                                wgpu::LoadOp::Clear(clear)
                            } else {
                                wgpu::LoadOp::Load
                            },
                            store: wgpu::StoreOp::Store,
                        },
                    })],
                    depth_stencil_attachment: Some(wgpu::RenderPassDepthStencilAttachment {
                        view: &depth,
                        depth_ops: Some(wgpu::Operations {
                            load: wgpu::LoadOp::Clear(1.),
                            store: wgpu::StoreOp::Discard,
                        }),
                        stencil_ops: None,
                    }),
                    ..Default::default()
                });
                let (x, y) = (face % 3 * size, face / 3 * size);
                pass.set_viewport(x as f32, y as f32, size as f32, size as f32, 0., 1.);
                pass.set_scissor_rect(x, y, size, size);
                MeshPass {
                    device: &device,
                    queue: &queue,
                    pipelines,
                    resources: &self.resources,
                    textures: &self.textures,
                    environment: &mut self.environment,
                    maps: &mut self.maps,
                    shadows: &mut self.shadows,
                    items: &self.items,
                    draws: &self.draws,
                    lights: &self.lights,
                    pending_errors: &mut self.pending_errors,
                }
                .encode(&mut pass, &camera, 1, usable);
            }
            let submission = queue.submit([encoder.finish()]);
            if face == 5 {
                let _ = device.poll(wgpu::Maintain::WaitForSubmissionIndex(submission));
            }
        }
        self.pending_errors == before
    }

    fn capture_lists(&mut self, frame: &FrameInput<'_>, r: &Record, camera: &CameraUniform) {
        let p = &r.p;
        self.lights.collect(
            &frame.lights[r.c as usize..(r.c + r.d) as usize],
            &camera.view,
            r.flags,
            [p[10], p[11], p[12], 1.],
            [p[13], p[14], p[15], 0.],
            (&[], 0),
        );
        self.items.clear();
        self.opaque.clear();
        self.transparent.clear();
        let pv = scene::mul(&camera.projection, &camera.view);
        let frustum = scene::Frustum::from_projection(&pv);
        for item in &frame.items[r.a as usize..(r.a + r.b) as usize] {
            let Some(material) = self.resources.material(item.material) else {
                continue;
            };
            if !material.drawable()
                || (item.flags & crate::abi::ITEM_FRUSTUM_CULLED != 0
                    && !frustum.intersects_sphere(item.sphere))
            {
                continue;
            }
            if material.wireframe() {
                if let Some(gpu) = &self.gpu {
                    self.pending_errors +=
                        self.resources
                            .ensure_wire(&gpu.device, &gpu.queue, item.geometry);
                }
            }
            let Some(material) = self.resources.material(item.material) else {
                continue;
            };
            let index = self.items.len() as u32;
            let entry = SortEntry {
                group_order: item.group_order,
                render_order: item.render_order,
                z: scene::clip_z(&pv, [item.sphere[0], item.sphere[1], item.sphere[2]]),
                id: item.object_id,
                seq: index,
                item: index,
            };
            self.items.push(*item);
            if material.transparent() {
                self.transparent.push(entry);
            } else {
                self.opaque.push(entry);
            }
        }
        scene::painter_sort_stable(&mut self.opaque);
        scene::reverse_painter_sort_stable(&mut self.transparent);
        self.record_draws(&camera.view, &mut RaviaThreeInfo::default());
    }
}
