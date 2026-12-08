//! UniFFI domain lane exercising nested structs, field-less & data-carrying tagged enums,
//! `Vec`, `Option`, typed `Result`, opaque `Arc` sessions, and zero-`tokio` async + callbacks.

use std::future::Future;
use std::pin::Pin;
use std::sync::{Arc, Mutex};
use std::task::{Context, Poll, Waker};

/// Field-less media classification enum.
#[derive(Debug, Clone, Copy, PartialEq, Eq, uniffi::Enum)]
pub enum MediaKind {
    /// Still photograph.
    Photo,
    /// Video clip.
    Video,
    /// GPS/GPX/FIT track.
    Track,
}

/// Optional quality and dimension metrics for a [`TimelineItem`].
#[derive(Debug, Clone, PartialEq, uniffi::Record)]
pub struct ItemMetrics {
    /// Sharpness score in `[0.0, 1.0]`.
    pub sharpness: f64,
    /// Original width in pixels.
    pub width_px: u32,
    /// Original height in pixels.
    pub height_px: u32,
}

/// One media entry in a [`TimelineSnapshot`].
#[derive(Debug, Clone, PartialEq, uniffi::Record)]
pub struct TimelineItem {
    /// Stable item identifier.
    pub id: String,
    /// Media kind.
    pub kind: MediaKind,
    /// Display title.
    pub title: String,
    /// Optional analysis metrics.
    pub metrics: Option<ItemMetrics>,
    /// Ordered tags.
    pub tags: Vec<String>,
    /// Normalized crop focal X in `[0.0, 1.0]`.
    pub crop_x: f64,
    /// Normalized crop focal Y in `[0.0, 1.0]`.
    pub crop_y: f64,
    /// Crop zoom factor `>= 1.0`.
    pub crop_zoom: f64,
}

/// Snapshot of an [`EditorSession`].
#[derive(Debug, Clone, PartialEq, uniffi::Record)]
pub struct TimelineSnapshot {
    /// Timeline title.
    pub title: String,
    /// Monotonic edit revision.
    pub revision: u32,
    /// Ordered items.
    pub items: Vec<TimelineItem>,
}

/// Data-carrying tagged enum of domain edit commands.
#[derive(Debug, Clone, PartialEq, uniffi::Enum)]
pub enum EditCommand {
    /// Renames the timeline.
    Rename {
        /// New non-empty title.
        title: String,
    },
    /// Appends a new item.
    AddItem {
        /// Item to append.
        item: TimelineItem,
    },
    /// Removes an item by id.
    RemoveItem {
        /// Identifier of the item to remove.
        id: String,
    },
    /// Updates crop parameters on an existing item.
    SetCrop {
        /// Identifier of the item to crop.
        id: String,
        /// Horizontal focal coordinate in `[0.0, 1.0]`.
        x: f64,
        /// Vertical focal coordinate in `[0.0, 1.0]`.
        y: f64,
        /// Zoom factor in `[1.0, 8.0]`.
        zoom: f64,
    },
}

/// Summary returned by [`run_export_job`].
#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct JobSummary {
    /// Exported timeline title.
    pub title: String,
    /// Number of tiles rendered via host callback.
    pub tiles_rendered: u32,
    /// Aggregate byte count across all rendered tiles.
    pub total_bytes: u64,
    /// Session revision exported.
    pub revision: u32,
}

/// Typed domain error propagated as structured C# exceptions.
#[derive(Debug, PartialEq, Eq, uniffi::Error)]
pub enum DomainError {
    /// Input failed validation.
    InvalidInput {
        /// Human-readable validation reason.
        reason: String,
    },
    /// Referenced identifier was not found.
    NotFound {
        /// Missing item identifier.
        id: String,
    },
    /// Host callback returned an error or invalid payload.
    CallbackFailed {
        /// Human-readable callback failure reason.
        reason: String,
    },
}

impl std::fmt::Display for DomainError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        match self {
            Self::InvalidInput { reason } => write!(f, "Invalid input: {reason}"),
            Self::NotFound { id } => write!(f, "Item not found: {id}"),
            Self::CallbackFailed { reason } => write!(f, "Callback failed: {reason}"),
        }
    }
}

impl std::error::Error for DomainError {}

struct SessionState {
    current: TimelineSnapshot,
    undo_stack: Vec<TimelineSnapshot>,
    redo_stack: Vec<TimelineSnapshot>,
}

/// Stateful opaque session object mirroring `pt_app`'s `TemplateEditor` / `MadeVideoEditor`.
#[derive(uniffi::Object)]
pub struct EditorSession {
    state: Mutex<SessionState>,
}

#[uniffi::export]
impl EditorSession {
    /// Creates a new editing session with an initial `title`.
    #[uniffi::constructor]
    #[must_use]
    pub fn new(title: String) -> Arc<Self> {
        Arc::new(Self {
            state: Mutex::new(SessionState {
                current: TimelineSnapshot {
                    title,
                    revision: 0,
                    items: Vec::new(),
                },
                undo_stack: Vec::new(),
                redo_stack: Vec::new(),
            }),
        })
    }

    /// Applies one [`EditCommand`], pushing the prior snapshot onto the undo stack.
    ///
    /// # Errors
    ///
    /// Returns [`DomainError::InvalidInput`] for invalid names/crops or [`DomainError::NotFound`]
    /// when targeting an unknown item id.
    pub fn apply(&self, command: EditCommand) -> Result<TimelineSnapshot, DomainError> {
        let mut guard = self.state.lock().map_err(|_| DomainError::InvalidInput {
            reason: "session lock poisoned".to_owned(),
        })?;
        let mut next = guard.current.clone();
        match command {
            EditCommand::Rename { title } => {
                if title.trim().is_empty() {
                    return Err(DomainError::InvalidInput {
                        reason: "title must not be empty".to_owned(),
                    });
                }
                next.title = title;
            }
            EditCommand::AddItem { item } => {
                if item.id.trim().is_empty() {
                    return Err(DomainError::InvalidInput {
                        reason: "item id must not be empty".to_owned(),
                    });
                }
                if next.items.iter().any(|existing| existing.id == item.id) {
                    return Err(DomainError::InvalidInput {
                        reason: format!("duplicate item id: {}", item.id),
                    });
                }
                next.items.push(item);
            }
            EditCommand::RemoveItem { id } => {
                let Some(pos) = next.items.iter().position(|item| item.id == id) else {
                    return Err(DomainError::NotFound { id });
                };
                next.items.remove(pos);
            }
            EditCommand::SetCrop { id, x, y, zoom } => {
                if !(0.0..=1.0).contains(&x)
                    || !(0.0..=1.0).contains(&y)
                    || !(1.0..=8.0).contains(&zoom)
                {
                    return Err(DomainError::InvalidInput {
                        reason: "crop parameters out of range".to_owned(),
                    });
                }
                let Some(item) = next.items.iter_mut().find(|item| item.id == id) else {
                    return Err(DomainError::NotFound { id });
                };
                item.crop_x = x;
                item.crop_y = y;
                item.crop_zoom = zoom;
            }
        }
        next.revision = next.revision.saturating_add(1);
        let prev = std::mem::replace(&mut guard.current, next);
        guard.undo_stack.push(prev);
        guard.redo_stack.clear();
        Ok(guard.current.clone())
    }

    /// Reverts the last applied edit.
    ///
    /// # Errors
    ///
    /// Returns [`DomainError::InvalidInput`] when there is nothing to undo.
    pub fn undo(&self) -> Result<TimelineSnapshot, DomainError> {
        let mut guard = self.state.lock().map_err(|_| DomainError::InvalidInput {
            reason: "session lock poisoned".to_owned(),
        })?;
        let Some(prev) = guard.undo_stack.pop() else {
            return Err(DomainError::InvalidInput {
                reason: "nothing to undo".to_owned(),
            });
        };
        let current = std::mem::replace(&mut guard.current, prev);
        guard.redo_stack.push(current);
        Ok(guard.current.clone())
    }

    /// Re-applies the last undone edit.
    ///
    /// # Errors
    ///
    /// Returns [`DomainError::InvalidInput`] when there is nothing to redo.
    pub fn redo(&self) -> Result<TimelineSnapshot, DomainError> {
        let mut guard = self.state.lock().map_err(|_| DomainError::InvalidInput {
            reason: "session lock poisoned".to_owned(),
        })?;
        let Some(next) = guard.redo_stack.pop() else {
            return Err(DomainError::InvalidInput {
                reason: "nothing to redo".to_owned(),
            });
        };
        let current = std::mem::replace(&mut guard.current, next);
        guard.undo_stack.push(current);
        Ok(guard.current.clone())
    }

    /// Returns a cloned snapshot of the current session state.
    ///
    /// Mutations commit atomically via `mem::replace` on a cloned snapshot, so recovering an inner
    /// guard after a poisoned lock always returns the last valid committed snapshot rather than a
    /// fabricated empty state.
    #[must_use]
    pub fn snapshot(&self) -> TimelineSnapshot {
        self.state
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .current
            .clone()
    }

    /// Returns the number of undo steps currently stored.
    #[must_use]
    pub fn history_len(&self) -> u32 {
        let len = self
            .state
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .undo_stack
            .len();
        u32::try_from(len).unwrap_or(u32::MAX)
    }
}

/// Bidirectional host callback interface invoked from background export jobs.
#[uniffi::export(callback_interface)]
pub trait JobHostCallbacks: Send + Sync {
    /// Receives monotonic progress ticks in `[0.0, 1.0]`.
    fn on_progress(&self, fraction: f64, stage: String);

    /// Renders a tile for `tile_id` at `width x height` RGBA8 pixels (`width * height * 4` bytes).
    ///
    /// # Errors
    ///
    /// Returns [`DomainError::CallbackFailed`] if the host cannot render the requested tile.
    fn render_tile(&self, tile_id: String, width: u32, height: u32)
        -> Result<Vec<u8>, DomainError>;
}

struct ThreadJobFuture<T> {
    shared: Arc<Mutex<(Option<T>, Option<Waker>)>>,
}

impl<T: Send + 'static> ThreadJobFuture<T> {
    fn spawn(work: impl FnOnce() -> T + Send + 'static) -> Self {
        let shared: Arc<Mutex<(Option<T>, Option<Waker>)>> = Arc::new(Mutex::new((None, None)));
        let worker_shared = Arc::clone(&shared);
        std::thread::spawn(move || {
            let value = work();
            let waker = worker_shared.lock().ok().and_then(|mut guard| {
                guard.0 = Some(value);
                guard.1.take()
            });
            if let Some(w) = waker {
                w.wake();
            }
        });
        Self { shared }
    }
}

impl<T> Future for ThreadJobFuture<T> {
    type Output = T;

    fn poll(self: Pin<&mut Self>, cx: &mut Context<'_>) -> Poll<Self::Output> {
        let Ok(mut guard) = self.shared.lock() else {
            return Poll::Pending;
        };
        guard.0.take().map_or_else(
            || {
                guard.1 = Some(cx.waker().clone());
                Poll::Pending
            },
            Poll::Ready,
        )
    }
}

/// Runs an asynchronous background export job (zero `tokio`) that calls back into C# for
/// progress updates and tile renders.
///
/// # Errors
///
/// Returns [`DomainError::CallbackFailed`] when a tile callback fails or returns a byte count
/// different from `width * height * 4`.
#[uniffi::export]
pub async fn run_export_job(
    session: Arc<EditorSession>,
    callbacks: Box<dyn JobHostCallbacks>,
) -> Result<JobSummary, DomainError> {
    ThreadJobFuture::spawn(move || {
        let snap = session.snapshot();
        let total_items = u32::try_from(snap.items.len()).unwrap_or(u32::MAX).max(1);
        let mut tiles_rendered = 0u32;
        let mut total_bytes = 0u64;

        for (index, item) in snap.items.iter().enumerate() {
            let idx = u32::try_from(index).unwrap_or(u32::MAX);
            let fraction = f64::from(idx) / f64::from(total_items);
            callbacks.on_progress(fraction, format!("tile:{}", item.id));
            let bytes = callbacks.render_tile(item.id.clone(), 8, 8)?;
            if bytes.len() != 8 * 8 * 4 {
                return Err(DomainError::CallbackFailed {
                    reason: format!("expected 256 RGBA bytes, got {}", bytes.len()),
                });
            }
            tiles_rendered = tiles_rendered.saturating_add(1);
            total_bytes = total_bytes.saturating_add(bytes.len() as u64);
        }

        callbacks.on_progress(1.0, "complete".to_owned());
        Ok(JobSummary {
            title: snap.title,
            tiles_rendered,
            total_bytes,
            revision: snap.revision,
        })
    })
    .await
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::sync::atomic::{AtomicU32, Ordering};
    use std::task::{RawWaker, RawWakerVTable};

    fn dummy_waker() -> Waker {
        fn clone(_: *const ()) -> RawWaker {
            RawWaker::new(std::ptr::null(), &VTABLE)
        }
        fn noop(_: *const ()) {}
        static VTABLE: RawWakerVTable = RawWakerVTable::new(clone, noop, noop, noop);
        // SAFETY: VTABLE functions are all pure no-ops that never dereference the null pointer.
        unsafe { Waker::from_raw(RawWaker::new(std::ptr::null(), &VTABLE)) }
    }

    fn block_on<F: Future>(mut fut: F) -> F::Output {
        let waker = dummy_waker();
        let mut cx = Context::from_waker(&waker);
        // SAFETY: `fut` is shadowed and never moved after pinning on the stack.
        let mut pinned = unsafe { Pin::new_unchecked(&mut fut) };
        loop {
            if let Poll::Ready(val) = pinned.as_mut().poll(&mut cx) {
                return val;
            }
            std::thread::sleep(std::time::Duration::from_millis(1));
        }
    }

    struct TestCallbacks {
        progress_count: Arc<AtomicU32>,
        bad_len: bool,
    }

    impl JobHostCallbacks for TestCallbacks {
        fn on_progress(&self, _fraction: f64, _stage: String) {
            self.progress_count.fetch_add(1, Ordering::SeqCst);
        }

        fn render_tile(
            &self,
            _tile_id: String,
            width: u32,
            height: u32,
        ) -> Result<Vec<u8>, DomainError> {
            if self.bad_len {
                return Ok(vec![0u8; 4]);
            }
            Ok(vec![0xCD; (width * height * 4) as usize])
        }
    }

    fn sample_item(id: &str) -> TimelineItem {
        TimelineItem {
            id: id.to_owned(),
            kind: MediaKind::Photo,
            title: format!("Item {id}"),
            metrics: Some(ItemMetrics {
                sharpness: 0.9,
                width_px: 1920,
                height_px: 1080,
            }),
            tags: vec!["alps".to_owned()],
            crop_x: 0.5,
            crop_y: 0.5,
            crop_zoom: 1.0,
        }
    }

    #[test]
    fn session_apply_undo_redo_and_errors() {
        let session = EditorSession::new("Draft".to_owned());
        assert_eq!(session.history_len(), 0);
        assert!(session.undo().is_err());
        assert!(session.redo().is_err());

        let renamed = session
            .apply(EditCommand::Rename {
                title: "Alps".to_owned(),
            })
            .expect("rename");
        assert_eq!(renamed.title, "Alps");
        assert_eq!(renamed.revision, 1);

        assert!(matches!(
            session.apply(EditCommand::Rename {
                title: "   ".to_owned(),
            }),
            Err(DomainError::InvalidInput { .. })
        ));

        let added = session
            .apply(EditCommand::AddItem {
                item: sample_item("p1"),
            })
            .expect("add");
        assert_eq!(added.items.len(), 1);

        assert!(matches!(
            session.apply(EditCommand::AddItem {
                item: sample_item(" "),
            }),
            Err(DomainError::InvalidInput { .. })
        ));
        assert!(matches!(
            session.apply(EditCommand::AddItem {
                item: sample_item("p1"),
            }),
            Err(DomainError::InvalidInput { .. })
        ));
        assert_eq!(session.snapshot().items.len(), 1);

        let cropped = session
            .apply(EditCommand::SetCrop {
                id: "p1".to_owned(),
                x: 0.25,
                y: 0.75,
                zoom: 2.0,
            })
            .expect("crop");
        assert!((cropped.items[0].crop_zoom - 2.0).abs() < f64::EPSILON);

        assert!(matches!(
            session.apply(EditCommand::SetCrop {
                id: "p1".to_owned(),
                x: 2.0,
                y: 0.5,
                zoom: 1.0,
            }),
            Err(DomainError::InvalidInput { .. })
        ));
        assert!(matches!(
            session.apply(EditCommand::SetCrop {
                id: "missing".to_owned(),
                x: 0.5,
                y: 0.5,
                zoom: 1.0,
            }),
            Err(DomainError::NotFound { .. })
        ));
        assert!(matches!(
            session.apply(EditCommand::RemoveItem {
                id: "missing".to_owned(),
            }),
            Err(DomainError::NotFound { .. })
        ));

        let removed = session
            .apply(EditCommand::RemoveItem {
                id: "p1".to_owned(),
            })
            .expect("remove");
        assert!(removed.items.is_empty());
        assert_eq!(session.history_len(), 4);

        let undone = session.undo().expect("undo");
        assert_eq!(undone.items.len(), 1);
        let redone = session.redo().expect("redo");
        assert!(redone.items.is_empty());

        assert!(DomainError::InvalidInput {
            reason: "x".to_owned()
        }
        .to_string()
        .contains("Invalid input"));
        assert!(DomainError::NotFound { id: "y".to_owned() }
            .to_string()
            .contains("Item not found"));
        assert!(DomainError::CallbackFailed {
            reason: "z".to_owned()
        }
        .to_string()
        .contains("Callback failed"));
    }

    #[test]
    fn async_export_job_round_trip_and_bad_tile_len() {
        let session = EditorSession::new("Export".to_owned());
        session
            .apply(EditCommand::AddItem {
                item: sample_item("t1"),
            })
            .expect("add t1");
        session
            .apply(EditCommand::AddItem {
                item: sample_item("t2"),
            })
            .expect("add t2");

        let progress_count = Arc::new(AtomicU32::new(0));
        let summary = block_on(run_export_job(
            Arc::clone(&session),
            Box::new(TestCallbacks {
                progress_count: Arc::clone(&progress_count),
                bad_len: false,
            }),
        ))
        .expect("export ok");
        assert_eq!(summary.tiles_rendered, 2);
        assert_eq!(summary.total_bytes, 512);
        assert_eq!(progress_count.load(Ordering::SeqCst), 3);

        let err = block_on(run_export_job(
            session,
            Box::new(TestCallbacks {
                progress_count,
                bad_len: true,
            }),
        ));
        assert!(matches!(err, Err(DomainError::CallbackFailed { .. })));
    }

    #[test]
    fn poisoned_mutex_snapshot_recovers_committed_state() {
        let session = EditorSession::new("Committed".to_owned());
        session
            .apply(EditCommand::AddItem {
                item: sample_item("keep-1"),
            })
            .expect("add");

        let poisoned = Arc::clone(&session);
        let _ = std::thread::spawn(move || {
            let _guard = poisoned.state.lock().expect("lock");
            panic!("simulate panic while holding mutex");
        })
        .join();

        let snap = session.snapshot();
        assert_eq!(snap.title, "Committed");
        assert_eq!(snap.revision, 1);
        assert_eq!(snap.items.len(), 1);
        assert_eq!(snap.items[0].id, "keep-1");
        assert_eq!(session.history_len(), 1);
    }
}
