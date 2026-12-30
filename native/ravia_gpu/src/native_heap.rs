//! Returns freed native heap pages to the OS after one-off allocation spikes.

use std::sync::atomic::{AtomicBool, Ordering};

/// Set when a GPU pipeline was compiled and its freed compiler memory has not been released yet.
static PIPELINE_COMPILED: AtomicBool = AtomicBool::new(false);

/// Declare before creating a GPU pipeline: once dropped, the next [`release_after_compile`] has something to release.
///
/// It reports on drop because the compile must be over by then. Reported before, another window's frame could use the
/// report up while the compiler still holds its memory.
#[must_use]
pub struct Compiling;

impl Drop for Compiling {
    fn drop(&mut self) {
        PIPELINE_COMPILED.store(true, Ordering::Release);
    }
}

/// Calls [`release_free_pages`] if a pipeline was compiled since the last call, and reports whether it did.
///
/// Runs after every presented frame, so without a compile it only reads two flags.
pub fn release_after_compile() -> bool {
    let compiled = PIPELINE_COMPILED.swap(false, Ordering::Acquire);
    #[cfg(feature = "three")]
    let compiled = ravia_three::take_pipeline_compiled() || compiled;
    if compiled {
        release_free_pages();
    }
    compiled
}

/// Hands freed `malloc` pages back to Android; does nothing on other systems.
///
/// Compiling a GPU pipeline makes the driver's shader compiler allocate and free about 10 MiB. Android's allocator keeps
/// those pages for the process, where they count as app memory for as long as it runs. Takes 1-2 ms, so call it after a
/// compile or on memory pressure, never every frame.
// Empty, and so `const`, everywhere but on Android.
#[cfg_attr(not(target_os = "android"), allow(clippy::missing_const_for_fn))]
pub fn release_free_pages() {
    #[cfg(target_os = "android")]
    {
        use std::ffi::c_int;

        /// Releases every free page, including per-thread caches (API 34 and later).
        const M_PURGE_ALL: c_int = -104;
        /// Releases most free pages (API 28 and later).
        const M_PURGE: c_int = -101;

        extern "C" {
            fn mallopt(param: c_int, value: c_int) -> c_int;
        }

        // SAFETY: `mallopt` is thread-safe, takes no pointers and returns 0 for an option it does not know.
        unsafe {
            if mallopt(M_PURGE_ALL, 0) == 0 {
                mallopt(M_PURGE, 0);
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::{release_after_compile, Compiling};

    /// One test, because the flag is shared: only live surfaces and this test clear it, so tests that compile pipelines in
    /// parallel cannot make it fail.
    #[test]
    fn a_compile_is_released_by_the_next_frame_after_it_ends() {
        {
            let _compiling = Compiling;
            // Another window presents a frame during the compile.
            release_after_compile();
        }
        assert!(release_after_compile());
    }
}
