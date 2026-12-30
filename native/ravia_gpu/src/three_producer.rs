//! `three` feature adapter: wraps a shared `ravia_three::Renderer` as a native
//! [`ViewportProducer`] (`PRODUCER_KIND_THREE`). A renderer drives at most one viewport at a time.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex};

use ravia_frame::abi::RaviaStatus;

use super::viewport_producers::{ViewportProducer, ViewportProducerFrame};

/// Renderer state shared between the C# owner (`ravia_three_renderer_*`) and an attached producer.
pub struct ThreeRendererShared {
    /// The renderer; locked for `render` and property updates (never while calling into C#).
    pub renderer: Mutex<ravia_three::Renderer>,
    /// `true` while a producer holds this renderer (exclusive attachment).
    pub attached: AtomicBool,
}

impl ThreeRendererShared {
    /// Creates an unattached renderer.
    #[must_use]
    pub fn new() -> Self {
        Self {
            renderer: Mutex::new(ravia_three::Renderer::new()),
            attached: AtomicBool::new(false),
        }
    }

    /// Runs `f` with the renderer locked. A poisoned lock (a panic mid-frame) is recovered by
    /// dropping all GPU state (`reset_gpu_state` bumps the resync epoch, so C# re-sends uploads)
    /// and clearing the poison; the remaining state is plain data.
    pub fn with_renderer<R>(&self, f: impl FnOnce(&mut ravia_three::Renderer) -> R) -> R {
        let mut guard = self.renderer.lock().unwrap_or_else(|poisoned| {
            let mut guard = poisoned.into_inner();
            guard.reset_gpu_state();
            self.renderer.clear_poison();
            guard
        });
        f(&mut guard)
    }
}

impl Default for ThreeRendererShared {
    fn default() -> Self {
        Self::new()
    }
}

/// Native producer rendering a `ravia_three` renderer into its viewport.
struct ThreeProducer {
    shared: Arc<ThreeRendererShared>,
}

impl ThreeProducer {
    fn release(&self) {
        self.shared.attached.store(false, Ordering::Release);
    }
}

impl ViewportProducer for ThreeProducer {
    fn render(&mut self, frame: &mut ViewportProducerFrame<'_>) -> Result<(), RaviaStatus> {
        // The 3D path writes the single-sample viewport texture (`resolve_view` for a 4× viewport;
        // `<ThreeView>` requests 1×); the pre-submit clear-only path uses all targets.
        let render_frame = ravia_three::RenderFrame {
            device: frame.device,
            queue: frame.queue,
            encoder: &mut *frame.encoder,
            targets: ravia_three::RenderTargets {
                color_view: frame.targets.color_view,
                resolve_view: frame.targets.resolve_view,
                depth_view: frame.targets.depth_view,
                sample_count: frame.targets.sample_count,
                color_format: frame.targets.color_format,
            },
            width_px: frame.width_px,
            height_px: frame.height_px,
            device_key: frame.device_key,
        };
        self.shared
            .with_renderer(|r| r.render(render_frame))
            .map_err(|err| match err {
                ravia_three::RendererError::Unsupported => RaviaStatus::Unsupported,
                ravia_three::RendererError::InvalidTargets
                | ravia_three::RendererError::RenderFailed => RaviaStatus::RenderFailed,
            })
    }

    fn on_detached(&mut self) {
        self.release();
    }
}

impl Drop for ThreeProducer {
    fn drop(&mut self) {
        // Also covers producers dropped without `on_detached` (e.g., a failed attach).
        self.release();
    }
}

/// Builds a producer for an owned [`Arc<ThreeRendererShared>`], claiming it exclusively.
///
/// Raw C handle validation and resolution stay in `ravia_native::ffi_three`; `ravia_gpu` only
/// receives the resolved [`Arc`] and enforces the single-viewport exclusive attachment claim.
///
/// # Errors
/// [`RaviaStatus::InvalidArgument`] if the renderer is already attached to a viewport.
pub fn make(shared: Arc<ThreeRendererShared>) -> Result<Box<dyn ViewportProducer>, RaviaStatus> {
    if shared
        .attached
        .compare_exchange(false, true, Ordering::AcqRel, Ordering::Acquire)
        .is_err()
    {
        return Err(RaviaStatus::InvalidArgument);
    }
    Ok(Box::new(ThreeProducer { shared }))
}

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
            label: Some("three private stage"),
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
        label: Some("three conversion"),
    });
    {
        let mut pass = encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
            label: Some("three conversion"),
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
    let shader = device.create_shader_module(wgpu::include_wgsl!("three_producer/video.wgsl"));
    FORMATS.map(|format| {
        let _compiling = crate::native_heap::Compiling;
        device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
            label: Some("three dynamic conversion"),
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
