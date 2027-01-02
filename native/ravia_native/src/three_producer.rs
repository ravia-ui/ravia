//! Façade viewport adapter wrapping [`ravia_three::Renderer`] as a [`ViewportProducer`].
//!
//! Lives in `ravia_native` so `ravia_gpu` and `ravia_three` remain mutually independent crates.
//! A renderer drives at most one viewport at a time, and any pipeline compiled inside Three is
//! forwarded to `ravia_gpu::native_heap::Compiling` on return (including `Err` and unwind paths)
//! so `release_after_compile` still reclaims shader-compiler memory at the next present boundary.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex};

use crate::abi::RaviaStatus;
use crate::abi_viewport::{RaviaNativeProducerArgs, RaviaViewportHandle, PRODUCER_KIND_THREE};
use crate::gpu::viewport_producers::{
    validate_producer_args, ViewportProducer, ViewportProducerFrame,
};
use crate::gpu::SharedRenderer;

/// RAII guard that forwards `ravia_three::take_pipeline_compiled()` into `ravia_gpu::native_heap`
/// whenever a locked Three call exits (normal `Ok`, `Err`, or panic unwind).
struct ForwardPipelineCompiled;

impl Drop for ForwardPipelineCompiled {
    fn drop(&mut self) {
        if ravia_three::take_pipeline_compiled() {
            let _compiling = crate::gpu::native_heap::Compiling;
        }
    }
}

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
    ///
    /// Always drains `ravia_three::take_pipeline_compiled()` on exit (including `Err` returns and
    /// panics) and forwards a positive signal to `ravia_gpu::native_heap::Compiling`.
    pub fn with_renderer<R>(&self, f: impl FnOnce(&mut ravia_three::Renderer) -> R) -> R {
        let mut guard = self.renderer.lock().unwrap_or_else(|poisoned| {
            let mut guard = poisoned.into_inner();
            guard.reset_gpu_state();
            self.renderer.clear_poison();
            guard
        });
        let _forward = ForwardPipelineCompiled;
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

fn attach_with(
    renderer: &mut SharedRenderer,
    handle: RaviaViewportHandle,
    args: &RaviaNativeProducerArgs,
    resolve: impl FnOnce() -> Result<Arc<ThreeRendererShared>, RaviaStatus>,
) -> Result<(), RaviaStatus> {
    renderer.set_viewport_producer(handle, None)?;
    validate_producer_args(PRODUCER_KIND_THREE, args)?;
    let shared = resolve()?;
    let producer = make(shared)?;
    renderer.set_viewport_producer(handle, Some(producer))
}

/// Detaches any producer from `handle`, validates `args`, resolves `args.handle`, claims the
/// renderer exclusively, and attaches the resulting Three producer to `renderer`.
///
/// # Errors
/// [`RaviaStatus::InvalidHandle`] for stale handles, or [`RaviaStatus::InvalidArgument`] if
/// `args` are invalid or the renderer is already attached to another viewport.
pub fn attach_handle(
    renderer: &mut SharedRenderer,
    handle: RaviaViewportHandle,
    args: &RaviaNativeProducerArgs,
) -> Result<(), RaviaStatus> {
    attach_with(renderer, handle, args, || {
        crate::ffi_three::shared_from_handle(args.handle)
    })
}

/// Test-only entrypoint attaching a pre-resolved [`Arc<ThreeRendererShared>`] through the exact
/// same detach/validate/claim path as [`attach_handle`].
///
/// # Errors
/// Returns [`RaviaStatus::InvalidHandle`] for stale handles or [`RaviaStatus::InvalidArgument`]
/// for invalid arguments or an already-attached renderer.
#[cfg(test)]
pub fn attach(
    renderer: &mut SharedRenderer,
    handle: RaviaViewportHandle,
    args: &RaviaNativeProducerArgs,
    shared: Arc<ThreeRendererShared>,
) -> Result<(), RaviaStatus> {
    attach_with(renderer, handle, args, || Ok(shared))
}
