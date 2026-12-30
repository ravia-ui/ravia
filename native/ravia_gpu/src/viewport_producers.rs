//! Native `<GpuViewport>` producers drawing straight into a viewport's offscreen target.
//!
//! Producers are in-process Rust renderers on the shared `wgpu::Device` (no copy), registered from
//! C# by a closed set of kinds ([`PRODUCER_KIND_CLEAR`], [`PRODUCER_KIND_THREE`]).

#[cfg(feature = "three")]
use std::sync::Arc;

use ravia_frame::abi::RaviaStatus;
use ravia_frame::abi_viewport::{
    RaviaNativeProducerArgs, RaviaViewportHandle, PRODUCER_KIND_CLEAR, PRODUCER_KIND_NONE,
    PRODUCER_KIND_THREE,
};

#[cfg(feature = "three")]
use super::three_producer::ThreeRendererShared;
use super::viewport::ViewportRegistry;

/// Color/depth attachments a producer renders into for one frame.
pub struct ViewportTargets<'a> {
    /// Color attachment: the 4× MSAA view when `sample_count == 4`, else the composited texture.
    pub color_view: &'a wgpu::TextureView,
    /// Single-sample resolve target (the composited texture) when `sample_count == 4`.
    pub resolve_view: Option<&'a wgpu::TextureView>,
    /// Optional `Depth24Plus` attachment with the same sample count as `color_view`.
    pub depth_view: Option<&'a wgpu::TextureView>,
    /// Sample count shared by `color_view` and `depth_view` (`1` or `4`).
    pub sample_count: u32,
    /// Format of `color_view` / `resolve_view`.
    pub color_format: wgpu::TextureFormat,
    /// Format of `depth_view`, when present.
    pub depth_format: Option<wgpu::TextureFormat>,
}

/// Everything a [`ViewportProducer`] needs to record one frame.
pub struct ViewportProducerFrame<'a> {
    /// Shared GPU device.
    pub device: &'a wgpu::Device,
    /// Shared GPU queue.
    pub queue: &'a wgpu::Queue,
    /// Encoder submitted by the registry after `render` returns `Ok`.
    pub encoder: &'a mut wgpu::CommandEncoder,
    /// Attachments to render into.
    pub targets: ViewportTargets<'a>,
    /// Target width in physical pixels.
    pub width_px: u32,
    /// Target height in physical pixels.
    pub height_px: u32,
    /// Physical pixels per logical pixel.
    pub dpi_scale: f32,
    /// Process-unique identity of the GPU device; changes whenever the device is replaced, so a
    /// producer must drop cached GPU resources when it sees a new key.
    pub device_key: u64,
}

/// In-process Rust renderer drawing directly into a `<GpuViewport>` offscreen target.
pub trait ViewportProducer: Send {
    /// Records one frame into `frame.encoder` targeting `frame.targets`.
    ///
    /// # Errors
    /// Returns a structured [`RaviaStatus`] error code on failure.
    fn render(&mut self, frame: &mut ViewportProducerFrame<'_>) -> Result<(), RaviaStatus>;

    /// Notifies the producer that offscreen color/depth textures were purged (e.g., mobile background).
    fn on_surface_purged(&mut self) {}

    /// Called exactly once when the producer is replaced, its viewport is destroyed, or the
    /// registry is dropped.
    fn on_detached(&mut self) {}
}

/// Built-in producer clearing color (and depth to `1.0`) — a health check for the seam.
pub struct ClearProducer {
    color: wgpu::Color,
}

impl ClearProducer {
    /// Creates a producer clearing to linear RGBA `clear`.
    #[must_use]
    pub fn new(clear: [f32; 4]) -> Self {
        Self {
            color: wgpu::Color {
                r: f64::from(clear[0]),
                g: f64::from(clear[1]),
                b: f64::from(clear[2]),
                a: f64::from(clear[3]),
            },
        }
    }
}

impl ViewportProducer for ClearProducer {
    fn render(&mut self, frame: &mut ViewportProducerFrame<'_>) -> Result<(), RaviaStatus> {
        let targets = &frame.targets;
        let store = if targets.sample_count > 1 {
            wgpu::StoreOp::Discard
        } else {
            wgpu::StoreOp::Store
        };
        let _pass = frame
            .encoder
            .begin_render_pass(&wgpu::RenderPassDescriptor {
                label: Some("ravia_clear_producer_pass"),
                color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                    view: targets.color_view,
                    resolve_target: targets.resolve_view,
                    ops: wgpu::Operations {
                        load: wgpu::LoadOp::Clear(self.color),
                        store,
                    },
                })],
                depth_stencil_attachment: targets.depth_view.map(|view| {
                    wgpu::RenderPassDepthStencilAttachment {
                        view,
                        depth_ops: Some(wgpu::Operations {
                            load: wgpu::LoadOp::Clear(1.0),
                            store,
                        }),
                        stencil_ops: None,
                    }
                }),
                timestamp_writes: None,
                occlusion_query_set: None,
            });
        Ok(())
    }
}

/// Validates [`RaviaNativeProducerArgs`] for the requested `kind`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidArgument`] when reserved/flag bits, non-finite clear colors, or
/// non-zero handles on non-Three producers are supplied.
pub fn validate_producer_args(
    kind: u32,
    args: &RaviaNativeProducerArgs,
) -> Result<(), RaviaStatus> {
    if args.flags != 0 || args.reserved != 0 || !args.clear.iter().all(|c| c.is_finite()) {
        return Err(RaviaStatus::InvalidArgument);
    }
    if kind != PRODUCER_KIND_THREE && args.handle != 0 {
        return Err(RaviaStatus::InvalidArgument);
    }
    Ok(())
}

/// Builds the producer for `kind`. Returns `Ok(None)` for [`PRODUCER_KIND_NONE`] (detach).
///
/// Note: [`PRODUCER_KIND_THREE`] requires an owned [`ThreeRendererShared`] resolved by the façade
/// and is constructed via [`ViewportRegistry::attach_three_producer`] / [`super::three_producer::make`].
///
/// # Errors
/// [`RaviaStatus::InvalidArgument`] for unknown kinds or invalid `args`;
/// [`RaviaStatus::Unsupported`] for [`PRODUCER_KIND_THREE`] in a build without `--features three`.
pub fn make_producer(
    kind: u32,
    args: &RaviaNativeProducerArgs,
) -> Result<Option<Box<dyn ViewportProducer>>, RaviaStatus> {
    match kind {
        PRODUCER_KIND_NONE => Ok(None),
        PRODUCER_KIND_CLEAR => {
            validate_producer_args(kind, args)?;
            Ok(Some(Box::new(ClearProducer::new(args.clear))))
        }
        PRODUCER_KIND_THREE => {
            validate_producer_args(kind, args)?;
            #[cfg(feature = "three")]
            {
                Err(RaviaStatus::InvalidArgument)
            }
            #[cfg(not(feature = "three"))]
            {
                Err(RaviaStatus::Unsupported)
            }
        }
        _ => Err(RaviaStatus::InvalidArgument),
    }
}

impl ViewportRegistry {
    /// Attaches (or with `None`, detaches) a Rust [`ViewportProducer`] on a live viewport handle.
    /// Any previously attached producer receives [`ViewportProducer::on_detached`].
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidHandle`] if `handle` is stale or unknown.
    pub fn set_producer(
        &mut self,
        handle: RaviaViewportHandle,
        producer: Option<Box<dyn ViewportProducer>>,
    ) -> Result<(), RaviaStatus> {
        let slot = self.slot_mut(handle)?;
        slot.detach_producer();
        slot.producer = producer;
        Ok(())
    }

    /// Detaches any producer from `handle`, then builds the producer for `kind` and attaches it.
    ///
    /// # Errors
    /// [`RaviaStatus::InvalidHandle`] for stale handles, plus every [`make_producer`] error.
    pub fn attach_producer(
        &mut self,
        handle: RaviaViewportHandle,
        kind: u32,
        args: &RaviaNativeProducerArgs,
    ) -> Result<(), RaviaStatus> {
        // Detach first so re-attaching the same exclusive renderer to this viewport succeeds; a
        // failed build then leaves the viewport without a producer.
        self.set_producer(handle, None)?;
        let producer = make_producer(kind, args)?;
        self.set_producer(handle, producer)
    }

    /// Detaches any producer from `handle`, validates `args`, claims `shared` exclusively, and
    /// attaches the resulting Three producer to `handle`.
    ///
    /// # Errors
    /// [`RaviaStatus::InvalidHandle`] for stale handles, or [`RaviaStatus::InvalidArgument`] if
    /// `args` are invalid or `shared` is already attached to another viewport.
    #[cfg(feature = "three")]
    pub fn attach_three_producer(
        &mut self,
        handle: RaviaViewportHandle,
        args: &RaviaNativeProducerArgs,
        shared: Arc<ThreeRendererShared>,
    ) -> Result<(), RaviaStatus> {
        self.set_producer(handle, None)?;
        validate_producer_args(PRODUCER_KIND_THREE, args)?;
        let producer = super::three_producer::make(shared)?;
        self.set_producer(handle, Some(producer))
    }

    /// Executes the attached producer directly into the viewport's offscreen target.
    /// Returns `Ok(true)` if the viewport transitioned from unrendered to rendered.
    ///
    /// # Errors
    /// [`RaviaStatus::InvalidHandle`] (stale handle or no producer attached),
    /// [`RaviaStatus::InvalidArgument`] (bad `dpi_scale` or no allocated backing), the producer's
    /// own error, or [`RaviaStatus::RenderFailed`] on a captured `wgpu` validation error.
    pub fn execute_producer(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        handle: RaviaViewportHandle,
        dpi_scale: f32,
        device_key: u64,
    ) -> Result<bool, RaviaStatus> {
        if !dpi_scale.is_finite() || dpi_scale <= 0.0 {
            return Err(RaviaStatus::InvalidArgument);
        }
        let slot = self.slot_mut(handle)?;
        if slot.producer.is_none() {
            return Err(RaviaStatus::InvalidHandle);
        }
        let sample_count = slot.sample_count();
        let has_depth = slot.has_depth();
        let width_px = slot.width;
        let height_px = slot.height;
        let Some(color) = slot.color_view.as_ref() else {
            return Err(RaviaStatus::InvalidArgument);
        };
        let (color_view, resolve_view) = if sample_count > 1 {
            let Some(msaa) = slot.msaa_color_view.as_ref() else {
                return Err(RaviaStatus::InvalidArgument);
            };
            (msaa, Some(color))
        } else {
            (color, None)
        };
        let depth_view = slot.depth_view.as_ref();
        let Some(producer) = slot.producer.as_mut() else {
            return Err(RaviaStatus::InvalidHandle);
        };

        let mut encoder = device.create_command_encoder(&wgpu::CommandEncoderDescriptor {
            label: Some("ravia_viewport_producer_encoder"),
        });
        device.push_error_scope(wgpu::ErrorFilter::Validation);
        let mut frame = ViewportProducerFrame {
            device,
            queue,
            encoder: &mut encoder,
            targets: ViewportTargets {
                color_view,
                resolve_view,
                depth_view,
                sample_count,
                color_format: wgpu::TextureFormat::Rgba8Unorm,
                depth_format: has_depth.then_some(wgpu::TextureFormat::Depth24Plus),
            },
            width_px,
            height_px,
            dpi_scale,
            device_key,
        };
        // Pop the scope even if the producer panics, so later scopes on this device stay
        // balanced; the panic then resumes into the caller's `ffi_catch`.
        let rendered =
            std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| producer.render(&mut frame)));
        let rendered = match rendered {
            Ok(result) => result,
            Err(payload) => {
                let _ = pollster::block_on(device.pop_error_scope());
                std::panic::resume_unwind(payload);
            }
        };
        if let Err(err) = rendered {
            let _ = pollster::block_on(device.pop_error_scope());
            return Err(err);
        }
        queue.submit(std::iter::once(encoder.finish()));
        if pollster::block_on(device.pop_error_scope()).is_some() {
            return Err(RaviaStatus::RenderFailed);
        }

        let newly_rendered = !slot.has_rendered;
        slot.has_rendered = true;
        Ok(newly_rendered)
    }
}
