//! Shared main and six-view capture mesh encoding.
use super::{
    pipeline_key, CameraUniform, Draw, LightSet, MaterialMaps, Pipelines, RaviaThreeDrawItem,
    Resources, Textures, UNIFORM_SLOT,
};

pub(super) struct MeshPass<'a> {
    pub device: &'a wgpu::Device,
    pub queue: &'a wgpu::Queue,
    pub pipelines: &'a mut Pipelines,
    pub resources: &'a Resources,
    pub textures: &'a Textures,
    pub environment: &'a mut crate::environment::Environment,
    pub maps: &'a mut MaterialMaps,
    pub shadows: &'a mut crate::shadow_gpu::Cache,
    pub items: &'a [RaviaThreeDrawItem],
    pub draws: &'a [Draw],
    pub lights: &'a LightSet,
    pub pending_errors: &'a mut u32,
}

impl MeshPass<'_> {
    pub fn encode(
        self,
        pass: &mut wgpu::RenderPass<'_>,
        camera: &CameraUniform,
        target_samples: u32,
        usable_slots: u64,
    ) {
        let Self {
            device,
            queue,
            pipelines,
            resources,
            textures,
            environment,
            maps,
            shadows,
            items,
            draws,
            lights,
            pending_errors,
        } = self;
        if let Some(sky) = environment.sky {
            *pending_errors += u32::from(!environment.background.draw(
                pass,
                (device, queue),
                camera,
                target_samples,
                sky,
                textures,
            ));
        }
        pass.set_bind_group(0, &pipelines.frame.group, &[]);
        for (slot, draw) in draws.iter().enumerate() {
            if slot as u64 >= usable_slots {
                break;
            }
            let item = &items[draw.item as usize];
            let (Some(material), Some(geometry)) = (
                resources.material(item.material),
                resources.geometry(item.geometry),
            ) else {
                continue;
            };
            let Some(position) = geometry.position.as_ref() else {
                continue;
            };
            let Some(range) = geometry.draw_range(item.draw_start, item.draw_count, draw.wireframe)
            else {
                continue;
            };
            let draw_maps = maps.draw_maps(item.material, material.kind);
            let binding = environment.binding(item.material, textures);
            let mut key = pipeline_key(material, geometry, item, draw, target_samples, draw_maps);
            if let Some((row, _)) = binding {
                key.environment = crate::environment::variant(row.flags);
            }
            let maps_layout = (key.maps != 0).then(|| maps.layout(device, key.maps));
            match pipelines.get(device, &key, maps_layout) {
                (Some(pipeline), _) => pass.set_pipeline(pipeline),
                (None, created) => {
                    *pending_errors += u32::from(created);
                    continue;
                }
            }
            if key.maps != 0 {
                // Group 2: the material's maps uniform + textures (material_maps.rs).
                let Some(group) = maps.bind(device, queue, textures, item.material, material.kind)
                else {
                    continue;
                };
                pass.set_bind_group(2, group, &[]);
            }
            if key.lit() || binding.is_some() {
                if key.maps == 0 {
                    pass.set_bind_group(2, &pipelines.shadow.empty, &[]);
                }
                let group = if let Some((_, t)) = binding {
                    shadows.bind_environment(device, &pipelines.shadow, lights.uniform.mode[1], t)
                } else {
                    shadows.bind(pipelines, lights.uniform.mode[1])
                };
                pass.set_bind_group(3, group, &[]);
            }
            pass.set_bind_group(
                1,
                &pipelines.draw_group,
                &[(slot as u64 * UNIFORM_SLOT) as u32],
            );
            pass.set_vertex_buffer(0, position.buffer.slice(..));
            bind_attributes(pass, geometry, &key);
            let span = range.first..range.first + range.count;
            if draw.wireframe {
                let Some(wire) = geometry.wire.as_ref() else {
                    continue;
                };
                pass.set_index_buffer(wire.buffer.slice(..), wire.format);
                pass.draw_indexed(span, 0, 0..1);
            } else if let Some(index) = geometry.index.as_ref() {
                pass.set_index_buffer(index.buffer.slice(..), index.format);
                pass.draw_indexed(span, 0, 0..1);
            } else {
                pass.draw(span, 0..1);
            }
        }
    }
}

fn bind_attributes(
    pass: &mut wgpu::RenderPass<'_>,
    geometry: &crate::resources::Geometry,
    key: &crate::PipelineKey,
) {
    // Slots: position 0, then normal, colour, uv, uv1, each only when its layout bit is
    // set (plan F2b D5).
    let mut slot_index = 1;
    for (bound, attr) in [
        (key.layout.normal(), &geometry.normal),
        (key.layout.color() != 0, &geometry.color),
        (key.layout.uv(), &geometry.uv),
        (key.layout.uv1(), &geometry.uv1),
    ] {
        if bound {
            if let Some(attr) = attr.as_ref() {
                pass.set_vertex_buffer(slot_index, attr.buffer.slice(..));
            }
            slot_index += 1;
        }
    }
}
