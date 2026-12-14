//! Group 0 of every mesh pipeline (plan m10b A6): camera, frame uniform (fog, light ranges,
//! ambient sum), the light uniform array and the DFG LUT with its sampler.

use crate::abi::MAX_LIGHTS;
use crate::dfg_lut::{DFG_LUT, DFG_LUT_SIZE};
use crate::lights::{FrameUniform, GpuLight};
use crate::pipelines::CameraUniform;

/// Byte size of the light uniform array (128 × 80 B = 10,240 B, under the 16-KiB downlevel limit).
pub const LIGHTS_SIZE: u64 = (MAX_LIGHTS * size_of::<GpuLight>()) as u64;

const _: () = assert!(size_of::<GpuLight>() == 80);
const _: () = assert!(size_of::<FrameUniform>() == 80);
const _: () = assert!(LIGHTS_SIZE <= 16_384);

/// Device-bound group-0 resources.
pub struct FrameBindings {
    pub layout: wgpu::BindGroupLayout,
    pub group: wgpu::BindGroup,
    camera: wgpu::Buffer,
    frame: wgpu::Buffer,
    lights: wgpu::Buffer,
}

const fn uniform(binding: u32, size: u64) -> wgpu::BindGroupLayoutEntry {
    wgpu::BindGroupLayoutEntry {
        binding,
        visibility: wgpu::ShaderStages::VERTEX_FRAGMENT,
        ty: wgpu::BindingType::Buffer {
            ty: wgpu::BufferBindingType::Uniform,
            has_dynamic_offset: false,
            min_binding_size: wgpu::BufferSize::new(size),
        },
        count: None,
    }
}

fn buffer(device: &wgpu::Device, label: &str, size: u64) -> wgpu::Buffer {
    device.create_buffer(&wgpu::BufferDescriptor {
        label: Some(label),
        size,
        usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
        mapped_at_creation: false,
    })
}

impl FrameBindings {
    /// Creates the layout, buffers, the DFG LUT texture (uploaded once) and the bind group.
    pub fn new(device: &wgpu::Device, queue: &wgpu::Queue) -> Self {
        let camera_size = size_of::<CameraUniform>() as u64;
        let frame_size = size_of::<FrameUniform>() as u64;
        let layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("ravia_three_frame_layout"),
            entries: &[
                uniform(0, camera_size),
                uniform(1, frame_size),
                uniform(2, LIGHTS_SIZE),
                wgpu::BindGroupLayoutEntry {
                    binding: 3,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Texture {
                        sample_type: wgpu::TextureSampleType::Float { filterable: true },
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 4,
                    visibility: wgpu::ShaderStages::FRAGMENT,
                    ty: wgpu::BindingType::Sampler(wgpu::SamplerBindingType::Filtering),
                    count: None,
                },
            ],
        });
        let camera = buffer(device, "ravia_three_camera", camera_size);
        let frame = buffer(device, "ravia_three_frame", frame_size);
        let lights = buffer(device, "ravia_three_lights", LIGHTS_SIZE);
        let size = wgpu::Extent3d {
            width: DFG_LUT_SIZE,
            height: DFG_LUT_SIZE,
            depth_or_array_layers: 1,
        };
        let lut = device.create_texture(&wgpu::TextureDescriptor {
            label: Some("ravia_three_dfg_lut"),
            size,
            mip_level_count: 1,
            sample_count: 1,
            dimension: wgpu::TextureDimension::D2,
            format: wgpu::TextureFormat::Rg16Float,
            usage: wgpu::TextureUsages::TEXTURE_BINDING | wgpu::TextureUsages::COPY_DST,
            view_formats: &[],
        });
        queue.write_texture(
            wgpu::TexelCopyTextureInfo {
                texture: &lut,
                mip_level: 0,
                origin: wgpu::Origin3d::ZERO,
                aspect: wgpu::TextureAspect::All,
            },
            bytemuck::cast_slice(&DFG_LUT),
            wgpu::TexelCopyBufferLayout {
                offset: 0,
                bytes_per_row: Some(DFG_LUT_SIZE * 4),
                rows_per_image: Some(DFG_LUT_SIZE),
            },
            size,
        );
        let lut_view = lut.create_view(&wgpu::TextureViewDescriptor::default());
        // r186 DFGLUT.js: linear filtering, clamp-to-edge, no mipmaps.
        let sampler = device.create_sampler(&wgpu::SamplerDescriptor {
            label: Some("ravia_three_dfg_sampler"),
            mag_filter: wgpu::FilterMode::Linear,
            min_filter: wgpu::FilterMode::Linear,
            ..Default::default()
        });
        let group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("ravia_three_frame_group"),
            layout: &layout,
            entries: &[
                wgpu::BindGroupEntry {
                    binding: 0,
                    resource: camera.as_entire_binding(),
                },
                wgpu::BindGroupEntry {
                    binding: 1,
                    resource: frame.as_entire_binding(),
                },
                wgpu::BindGroupEntry {
                    binding: 2,
                    resource: lights.as_entire_binding(),
                },
                wgpu::BindGroupEntry {
                    binding: 3,
                    resource: wgpu::BindingResource::TextureView(&lut_view),
                },
                wgpu::BindGroupEntry {
                    binding: 4,
                    resource: wgpu::BindingResource::Sampler(&sampler),
                },
            ],
        });
        Self {
            layout,
            group,
            camera,
            frame,
            lights,
        }
    }

    /// Writes the camera, frame uniform and the used prefix of the light array.
    pub fn write(
        &self,
        queue: &wgpu::Queue,
        camera: &CameraUniform,
        frame: &FrameUniform,
        lights: &[GpuLight],
    ) {
        queue.write_buffer(&self.camera, 0, bytemuck::bytes_of(camera));
        queue.write_buffer(&self.frame, 0, bytemuck::bytes_of(frame));
        let used = &lights[..lights.len().min(MAX_LIGHTS)];
        if !used.is_empty() {
            queue.write_buffer(&self.lights, 0, bytemuck::cast_slice(used));
        }
    }
}
