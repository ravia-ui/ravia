//! Opt-in dual-lane smoke wrapper over real `pt-engine` (bundled `rusqlite` + templates + ranking).

use std::collections::BTreeMap;
use std::panic::catch_unwind;
use std::sync::Mutex;

uniffi::setup_scaffolding!();

/// Summary of a built-in `pt-engine` album template.
#[derive(Debug, Clone, uniffi::Record)]
pub struct BuiltinTemplateSummary {
    /// Built-in template id (e.g. `travel`).
    pub id: String,
    /// Built-in template display name.
    pub name: String,
    /// Number of pages defined by the template.
    pub page_count: u32,
}

/// Summary returned after indexing candidates in a real `pt-engine` SQLite bundle.
#[derive(Debug, Clone, uniffi::Record)]
pub struct ProjectSmokeSummary {
    /// Bundle project UUID.
    pub project_id: String,
    /// Stored photo count.
    pub photo_count: u32,
    /// Ranked media count returned by `pt_engine::rank_media`.
    pub ranked_count: u32,
}

/// Smoke error mapped from `pt_engine::Error`.
#[derive(Debug, uniffi::Error)]
pub enum PtSmokeError {
    /// Engine returned an error string.
    Engine {
        /// Error description.
        message: String,
    },
}

impl std::fmt::Display for PtSmokeError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        match self {
            Self::Engine { message } => write!(f, "pt-engine error: {message}"),
        }
    }
}

impl std::error::Error for PtSmokeError {}

/// Lists all built-in templates directly from `pt_engine::template::builtin_templates()`.
#[uniffi::export]
#[must_use]
pub fn list_builtin_templates() -> Vec<BuiltinTemplateSummary> {
    pt_engine::template::builtin_templates()
        .into_iter()
        .map(|tpl| BuiltinTemplateSummary {
            id: tpl.id,
            name: tpl.name,
            page_count: u32::try_from(tpl.pages.len()).unwrap_or(u32::MAX),
        })
        .collect()
}

/// Opens a real `pt-engine` SQLite bundle at `directory`, indexes `photo_count` synthetic photo
/// candidates, invokes `pt_engine::rank_media`, and returns the verified counts.
///
/// # Errors
///
/// Returns [`PtSmokeError::Engine`] when `pt_engine::open` or `index_candidates` fails.
#[uniffi::export]
pub fn open_and_index_smoke(
    directory: String,
    photo_count: u32,
) -> Result<ProjectSmokeSummary, PtSmokeError> {
    let mut project = pt_engine::open(&directory).map_err(|e| PtSmokeError::Engine {
        message: e.to_string(),
    })?;

    let candidates: Vec<pt_engine::Candidate> = (0..photo_count)
        .map(|i| pt_engine::Candidate {
            uri: format!("/tmp/pt-smoke/photo_{i:03}.jpg"),
            kind: pt_engine::CandidateKind::Photo,
            captured_at_utc: Some(pt_engine::UtcTime {
                unix_seconds: 1_700_000_000 + i64::from(i) * 60,
            }),
            byte_length: 128_000,
        })
        .collect();

    project
        .index_candidates(&candidates)
        .map_err(|e| PtSmokeError::Engine {
            message: e.to_string(),
        })?;

    let ranked = pt_engine::rank_media(&project);
    Ok(ProjectSmokeSummary {
        project_id: project.id.clone(),
        photo_count: u32::try_from(project.media.len()).unwrap_or(u32::MAX),
        ranked_count: u32::try_from(ranked.len()).unwrap_or(u32::MAX),
    })
}

static LIVE: Mutex<BTreeMap<usize, usize>> = Mutex::new(BTreeMap::new());

/// Allocates a deterministic RGBA buffer for `0 B` GC `RustSliceLease` verification alongside `pt-engine`.
///
/// # Safety
///
/// `out_len` and `out_code` must be non-null writable aligned pointers.
#[no_mangle]
pub unsafe extern "C" fn pt_smoke_render_rgba(
    width: u32,
    height: u32,
    out_len: *mut usize,
    out_code: *mut i32,
) -> *mut u8 {
    if out_code.is_null() {
        return std::ptr::null_mut();
    }
    if out_len.is_null() {
        // SAFETY: `out_code` is non-null by check above.
        unsafe { out_code.write(2) };
        return std::ptr::null_mut();
    }
    let result = catch_unwind(|| -> Result<(*mut u8, usize), i32> {
        let len = (width as usize)
            .checked_mul(height as usize)
            .and_then(|px| px.checked_mul(4))
            .ok_or(1)?;
        let buf = vec![0x7F_u8; len.max(1)].into_boxed_slice();
        let mut live = LIVE.lock().map_err(|_| 15)?;
        let ptr = Box::into_raw(buf).cast::<u8>();
        live.insert(ptr as usize, len);
        drop(live);
        Ok((ptr, len))
    })
    .unwrap_or(Err(255));

    let (ptr, len, code) = match result {
        Ok((ptr, len)) => (ptr, len, 0),
        Err(code) => (std::ptr::null_mut(), 0, code),
    };
    // SAFETY: `out_len` and `out_code` were verified non-null.
    unsafe {
        out_len.write(len);
        out_code.write(code);
    }
    ptr
}

/// Releases a buffer returned by [`pt_smoke_render_rgba`].
///
/// # Safety
///
/// `ptr` must be null or a live pointer returned by [`pt_smoke_render_rgba`].
#[no_mangle]
pub unsafe extern "C" fn pt_smoke_free_bytes(ptr: *mut u8, len: usize) {
    let _ = catch_unwind(|| {
        if ptr.is_null() {
            return;
        }
        let Ok(mut live) = LIVE.lock() else {
            return;
        };
        if live.get(&(ptr as usize)) != Some(&len) {
            return;
        }
        live.remove(&(ptr as usize));
        drop(live);
        // SAFETY: Exclusive owner removed from `LIVE`.
        drop(unsafe { Box::from_raw(std::ptr::slice_from_raw_parts_mut(ptr, len.max(1))) });
    });
}

/// Returns count of live allocations in `LIVE`.
#[no_mangle]
pub extern "C" fn pt_smoke_live_allocations() -> usize {
    catch_unwind(|| LIVE.lock().map_or(0, |live| live.len())).unwrap_or(0)
}
