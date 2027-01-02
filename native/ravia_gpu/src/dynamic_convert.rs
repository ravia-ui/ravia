//! Generic dynamic texture conversion helpers (`Surface`, `Canvas`, `Video`, WGSL shaders).
//!
//! Shares `ravia_gpu`'s private `SharedRenderer` and pipeline helpers with zero dependency on
//! any sibling renderer crate.

pub mod canvas;
pub mod video;

// Metal's copy between linear and sRGB formats creates a temporary texture view.
// wgpu-hal 24 omits PixelFormatView for color textures, even with view_formats set.
// Keep the stage and resident identical to avoid that implicit view on all backends.
const FORMATS: [wgpu::TextureFormat; 2] = [
    wgpu::TextureFormat::Rgba8Unorm,
    wgpu::TextureFormat::Rgba8UnormSrgb,
];

const fn format_index(flags: u32) -> usize {
    ((flags >> 1) & 1) as usize
}

/// One private conversion surface. Reused across frames while the dimensions are stable.
pub struct Surface {
    /// Encoded RGBA8 level copied into the stable resident slot.
    pub texture: wgpu::Texture,
    /// Cached conversion attachment.
    pub view: wgpu::TextureView,
}

impl Surface {
    /// Allocates a single-level surface after admission under the shared budget.
    #[must_use]
    pub fn new(device: &wgpu::Device, width: u32, height: u32, flags: u32) -> Self {
        let texture = device.create_texture(&wgpu::TextureDescriptor {
            label: Some("ravia dynamic stage"),
            size: wgpu::Extent3d {
                width,
                height,
                depth_or_array_layers: 1,
            },
            mip_level_count: 1,
            sample_count: 1,
            dimension: wgpu::TextureDimension::D2,
            format: FORMATS[format_index(flags)],
            usage: wgpu::TextureUsages::RENDER_ATTACHMENT
                | wgpu::TextureUsages::TEXTURE_BINDING
                | wgpu::TextureUsages::COPY_SRC,
            view_formats: &[],
        });
        let view = texture.create_view(&wgpu::TextureViewDescriptor::default());
        Self { texture, view }
    }

    /// Whether this attachment can be reused without a resize.
    #[must_use]
    pub fn matches(&self, w: u32, h: u32, flags: u32) -> bool {
        self.texture.format() == FORMATS[format_index(flags)]
            && self.texture.width() == w
            && self.texture.height() == h
    }
}

/// Fullscreen conversion. One ordered submission per changed input, no CPU readback.
pub fn convert(
    device: &wgpu::Device,
    queue: &wgpu::Queue,
    view: &wgpu::TextureView,
    pipeline: &wgpu::RenderPipeline,
    group: &wgpu::BindGroup,
    video: Option<&wgpu::BindGroup>,
) {
    let mut encoder = device.create_command_encoder(&wgpu::CommandEncoderDescriptor {
        label: Some("ravia dynamic conversion"),
    });
    {
        let mut pass = encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
            label: Some("ravia dynamic conversion"),
            color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                view,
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
        pass.set_pipeline(pipeline);
        pass.set_bind_group(0, group, &[]);
        if let Some(yuv) = video {
            pass.set_bind_group(1, yuv, &[]);
        }
        pass.draw(0..3, 0..1);
    }
    queue.submit([encoder.finish()]);
}

fn pipelines(
    device: &wgpu::Device,
    layout: Option<&wgpu::PipelineLayout>,
    fragment: &str,
) -> [wgpu::RenderPipeline; 2] {
    let shader = device.create_shader_module(wgpu::include_wgsl!("dynamic_convert/video.wgsl"));
    FORMATS.map(|format| {
        let _compiling = crate::native_heap::Compiling;
        device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some("ravia dynamic conversion"),
            layout,
            vertex: wgpu::VertexState {
                module: &shader,
                entry_point: Some("vs"),
                compilation_options: wgpu::PipelineCompilationOptions::default(),
                buffers: &[],
            },
            fragment: Some(wgpu::FragmentState {
                module: &shader,
                entry_point: Some(fragment),
                compilation_options: wgpu::PipelineCompilationOptions::default(),
                targets: &[Some(format.into())],
            }),
            primitive: wgpu::PrimitiveState::default(),
            depth_stencil: None,
            multisample: wgpu::MultisampleState::default(),
            multiview: None,
            cache: None,
        })
    })
}
