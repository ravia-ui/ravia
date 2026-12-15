//! A camera-relative far-plane background. No material or shadow binding is consumed.
use crate::environment::{sampling, variant};
use crate::environment_abi::Record;
use crate::pipelines::CameraUniform;
use crate::textures::{SamplerKey, Textures};

#[derive(Default)]
pub struct Sky {
    pipelines: std::collections::HashMap<(u8, u32), wgpu::RenderPipeline>,
    uniform: Option<wgpu::Buffer>,
    group: Option<((u8, u32, u64, SamplerKey), wgpu::BindGroup)>,
}

impl Sky {
    pub(crate) fn invalidate(&mut self) {
        self.group = None;
    }

    pub(crate) fn draw(
        &mut self,
        pass: &mut wgpu::RenderPass<'_>,
        gpu: (&wgpu::Device, &wgpu::Queue),
        camera: &CameraUniform,
        samples: u32,
        row: Record,
        textures: &Textures,
    ) -> bool {
        let Some(t) = textures.get_any(row.slot) else {
            return true;
        };
        let kind = variant(row.source);
        if !t.valid_environment(row.source) {
            return false;
        }
        let (device, queue) = gpu;
        let key = (kind, samples);
        let pipeline = self.pipelines.entry(key).or_insert_with(|| {
            let mut source = sampling(kind, 0, 1);
            source.push_str(include_str!("shaders/background.wgsl"));
            crate::pmrem::fullscreen(device, &source, samples, true)
        });
        let uniform = self
            .uniform
            .get_or_insert_with(|| crate::pipelines::uniform_buffer(device, "sky", 192));
        let mut values = [0f32; 48];
        values[..16].copy_from_slice(&camera.view);
        values[16..32].copy_from_slice(&camera.projection);
        values[32..38].copy_from_slice(&row.p[..6]);
        values[38] = f32::from(u8::from(t.generated));
        values[39] = f32::from(u8::from(kind == 4));
        values[40..46].copy_from_slice(&row.p[6..12]);
        queue.write_buffer(uniform, 0, bytemuck::bytes_of(&values));
        let group_key = (kind, samples, t.id, t.sampler);
        if self.group.as_ref().is_none_or(|(k, _)| *k != group_key) {
            let filtering = device.create_sampler(&t.sampler.descriptor());
            self.group = Some((
                group_key,
                crate::shadow_gpu::group(
                    device,
                    &pipeline.get_bind_group_layout(0),
                    [
                        uniform.as_entire_binding(),
                        wgpu::BindingResource::TextureView(&t.view),
                        wgpu::BindingResource::Sampler(&filtering),
                    ],
                ),
            ));
        }
        let Some((_, group)) = &self.group else {
            return false;
        };
        pass.set_pipeline(pipeline);
        pass.set_bind_group(0, group, &[]);
        pass.draw(0..3, 0..1);
        true
    }
}
