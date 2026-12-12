//! `three` feature adapter: wraps a shared `ravia_three::Renderer` as a native
//! [`ViewportProducer`] (`PRODUCER_KIND_THREE`). A renderer drives at most one viewport at a time.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, PoisonError};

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
    pub const fn new() -> Self {
        Self {
            renderer: Mutex::new(ravia_three::Renderer::new()),
            attached: AtomicBool::new(false),
        }
    }

    /// Runs `f` with the renderer locked, recovering a poisoned lock (the state stays valid:
    /// plain data plus device-keyed GPU caches rebuilt on demand).
    pub fn with_renderer<R>(&self, f: impl FnOnce(&mut ravia_three::Renderer) -> R) -> R {
        let mut guard = self.renderer.lock().unwrap_or_else(PoisonError::into_inner);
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
        let targets = ravia_three::RenderTargets {
            color_view: frame.targets.color_view,
            resolve_view: frame.targets.resolve_view,
            depth_view: frame.targets.depth_view,
            sample_count: frame.targets.sample_count,
        };
        let device_key = frame.device_key;
        let encoder = &mut *frame.encoder;
        self.shared
            .with_renderer(|r| r.render(encoder, &targets, device_key))
            .map_err(|_| RaviaStatus::RenderFailed)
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
