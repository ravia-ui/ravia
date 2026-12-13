//! `three` feature adapter: wraps a shared `ravia_three::Renderer` as a native
//! [`ViewportProducer`] (`PRODUCER_KIND_THREE`). A renderer drives at most one viewport at a time.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex};

use crate::abi::RaviaStatus;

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

/// Builds a producer for the renderer behind `handle` (a `ravia_three_renderer_create` pointer),
/// claiming it exclusively.
///
/// # Errors
/// [`RaviaStatus::InvalidArgument`] for a null/misaligned handle or a renderer already attached.
pub fn make(handle: u64) -> Result<Box<dyn ViewportProducer>, RaviaStatus> {
    let shared = crate::ffi_three::shared_from_handle(handle)?;
    if shared
        .attached
        .compare_exchange(false, true, Ordering::AcqRel, Ordering::Acquire)
        .is_err()
    {
        return Err(RaviaStatus::InvalidArgument);
    }
    Ok(Box::new(ThreeProducer { shared }))
}
