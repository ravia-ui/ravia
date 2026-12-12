//! Headless GPU tests for the renderer frame skeleton.

use crate::{RenderTargets, Renderer, RendererError};

const SIZE: u32 = 8;

fn device() -> (wgpu::Device, wgpu::Queue) {
    let instance = wgpu::Instance::new(&wgpu::InstanceDescriptor::default());
    let adapter = pollster::block_on(instance.request_adapter(&wgpu::RequestAdapterOptions {
        power_preference: wgpu::PowerPreference::LowPower,
        compatible_surface: None,
        force_fallback_adapter: false,
    }))
    .expect("GPU adapter (ravia_three tests require a GPU, like ravia_native's headless tests)");
    pollster::block_on(adapter.request_device(&wgpu::DeviceDescriptor::default(), None))
        .expect("device")
}

fn texture(device: &wgpu::Device, samples: u32, format: wgpu::TextureFormat) -> wgpu::Texture {
    let mut usage = wgpu::TextureUsages::RENDER_ATTACHMENT;
    if samples == 1 && format == wgpu::TextureFormat::Rgba8Unorm {
        usage |= wgpu::TextureUsages::COPY_SRC;
    }
    device.create_texture(&wgpu::TextureDescriptor {
        label: Some("ravia_three_test_target"),
        size: wgpu::Extent3d {
            width: SIZE,
            height: SIZE,
            depth_or_array_layers: 1,
        },
        mip_level_count: 1,
        sample_count: samples,
        dimension: wgpu::TextureDimension::D2,
        format,
        usage,
        view_formats: &[],
    })
}

fn read_first_pixel(device: &wgpu::Device, queue: &wgpu::Queue, tex: &wgpu::Texture) -> [u8; 4] {
    let buffer = device.create_buffer(&wgpu::BufferDescriptor {
        label: Some("ravia_three_test_readback"),
        size: 256 * u64::from(SIZE),
        usage: wgpu::BufferUsages::COPY_DST | wgpu::BufferUsages::MAP_READ,
        mapped_at_creation: false,
    });
    let mut encoder = device.create_command_encoder(&wgpu::CommandEncoderDescriptor::default());
    encoder.copy_texture_to_buffer(
        tex.as_image_copy(),
        wgpu::TexelCopyBufferInfo {
            buffer: &buffer,
            layout: wgpu::TexelCopyBufferLayout {
                offset: 0,
                bytes_per_row: Some(256),
                rows_per_image: Some(SIZE),
            },
        },
        tex.size(),
    );
    queue.submit(Some(encoder.finish()));
    let slice = buffer.slice(..);
    slice.map_async(wgpu::MapMode::Read, |r| r.expect("map"));
    device.poll(wgpu::Maintain::Wait);
    let data = slice.get_mapped_range();
    [data[0], data[1], data[2], data[3]]
}

#[test]
fn clears_single_sample_target_with_depth() {
    let (device, queue) = device();
    let color = texture(&device, 1, wgpu::TextureFormat::Rgba8Unorm);
    let depth = texture(&device, 1, wgpu::TextureFormat::Depth24Plus);
    let color_view = color.create_view(&wgpu::TextureViewDescriptor::default());
    let depth_view = depth.create_view(&wgpu::TextureViewDescriptor::default());
    let mut renderer = Renderer::default();
    renderer.set_clear_color(1.0, 0.0, 0.0, 1.0);
    assert_eq!(renderer.device_key(), None);

    let mut encoder = device.create_command_encoder(&wgpu::CommandEncoderDescriptor::default());
    renderer
        .render(
            &mut encoder,
            &RenderTargets {
                color_view: &color_view,
                resolve_view: None,
                depth_view: Some(&depth_view),
                sample_count: 1,
            },
            7,
        )
        .expect("render");
    queue.submit(Some(encoder.finish()));
    assert_eq!(read_first_pixel(&device, &queue, &color), [255, 0, 0, 255]);
    assert_eq!(renderer.device_key(), Some(7));
}

#[test]
fn resolves_msaa_clear_and_tracks_device_key_changes() {
    let (device, queue) = device();
    let msaa = texture(&device, 4, wgpu::TextureFormat::Rgba8Unorm);
    let resolve = texture(&device, 1, wgpu::TextureFormat::Rgba8Unorm);
    let depth = texture(&device, 4, wgpu::TextureFormat::Depth24Plus);
    let msaa_view = msaa.create_view(&wgpu::TextureViewDescriptor::default());
    let resolve_view = resolve.create_view(&wgpu::TextureViewDescriptor::default());
    let depth_view = depth.create_view(&wgpu::TextureViewDescriptor::default());
    let mut renderer = Renderer::new();
    renderer.set_clear_color(0.0, 0.0, 1.0, 1.0);
    assert_eq!(renderer.clear_color(), wgpu::Color::BLUE);
    let targets = RenderTargets {
        color_view: &msaa_view,
        resolve_view: Some(&resolve_view),
        depth_view: Some(&depth_view),
        sample_count: 4,
    };

    for key in [1, 1, 2] {
        let mut encoder = device.create_command_encoder(&wgpu::CommandEncoderDescriptor::default());
        renderer
            .render(&mut encoder, &targets, key)
            .expect("render");
        queue.submit(Some(encoder.finish()));
        assert_eq!(renderer.device_key(), Some(key));
    }
    assert_eq!(
        read_first_pixel(&device, &queue, &resolve),
        [0, 0, 255, 255]
    );
}

#[test]
fn rejects_inconsistent_targets() {
    let (device, _queue) = device();
    let color = texture(&device, 1, wgpu::TextureFormat::Rgba8Unorm);
    let view = color.create_view(&wgpu::TextureViewDescriptor::default());
    let mut renderer = Renderer::new();
    let mut encoder = device.create_command_encoder(&wgpu::CommandEncoderDescriptor::default());
    let cases = [
        (4, None),        // multisampled without resolve
        (1, Some(&view)), // resolve on a single-sample target
        (2, None),        // unsupported sample count
    ];
    for (sample_count, resolve_view) in cases {
        let targets = RenderTargets {
            color_view: &view,
            resolve_view,
            depth_view: None,
            sample_count,
        };
        assert_eq!(
            renderer.render(&mut encoder, &targets, 1),
            Err(RendererError::InvalidTargets)
        );
    }
    assert_eq!(renderer.device_key(), None);
    assert_eq!(
        RendererError::InvalidTargets.to_string(),
        "invalid render targets"
    );
}
