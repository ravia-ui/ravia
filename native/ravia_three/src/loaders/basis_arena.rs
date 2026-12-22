//! Job arena behind the vendored transcoder's `malloc`/`calloc`/`realloc`/`free` (plan m10c F3a-3 K17).
//!
//! `third_party/ravia_basisu.cpp` and `ravia_zstd.c` route every allocation of the vendored Basis Universal and Zstd
//! code to the four `extern "C"` hooks below. A hook serves the [`Arena`] the current thread entered with
//! [`Arena::run`]; outside a run it refuses (null), so vendored code never reaches the heap unaccounted. Each block
//! carries a 32-byte header (total size, owning arena, list links): the arena charges the total against its cap,
//! tracks a peak, and keeps its live blocks listed so [`Arena::release_all`] can free what an aborted transcode
//! (`ravia_basisu.cpp` unwinds a vendored `container_abort` with `longjmp`) left behind.

use std::alloc::{alloc, alloc_zeroed, dealloc, Layout};
use std::cell::Cell;
use std::ffi::c_void;
use std::ptr;

/// Bytes of the header in front of every block (keeps 16-byte alignment).
pub const HEADER: usize = 32;

/// Header of a block: `total` bytes including the header, the owning arena (null once detached) and the links of
/// that arena's live list.
#[repr(C)]
struct Block {
    total: usize,
    owner: *mut Arena,
    prev: *mut Self,
    next: *mut Self,
}

/// A capped, counting allocation scope.
#[derive(Debug)]
pub struct Arena {
    cap: usize,
    used: usize,
    peak: usize,
    blocks: usize,
    refused: bool,
    head: *mut Block,
}

impl Default for Arena {
    fn default() -> Self {
        Self::new(0)
    }
}

thread_local! {
    static CURRENT: Cell<*mut Arena> = const { Cell::new(ptr::null_mut()) };
}

/// Restores the previous arena even if `f` unwinds.
struct Enter(*mut Arena);
impl Drop for Enter {
    fn drop(&mut self) {
        CURRENT.with(|c| c.set(self.0));
    }
}

impl Arena {
    /// An arena that serves at most `cap` bytes (headers included).
    #[must_use]
    pub const fn new(cap: usize) -> Self {
        Self {
            cap,
            used: 0,
            peak: 0,
            blocks: 0,
            refused: false,
            head: ptr::null_mut(),
        }
    }

    /// Runs `f` with this arena serving the current thread's hooks.
    pub fn run<T>(&mut self, f: impl FnOnce() -> T) -> T {
        let previous = CURRENT.with(|c| c.replace(ptr::from_mut(self)));
        let _restore = Enter(previous);
        f()
    }

    /// Bytes currently allocated (0 after a balanced run).
    #[cfg(test)]
    #[must_use]
    pub const fn used(&self) -> usize {
        self.used
    }

    /// High-water mark of [`Self::used`].
    #[must_use]
    pub const fn peak(&self) -> usize {
        self.peak
    }

    /// Live blocks (0 after a balanced run).
    #[cfg(test)]
    #[must_use]
    pub const fn blocks(&self) -> usize {
        self.blocks
    }

    /// Whether any request was refused (cap reached or system allocation failure).
    #[must_use]
    pub const fn refused(&self) -> bool {
        self.refused
    }

    /// Frees every block still live in this arena (an aborted transcode skips the vendored destructors) and returns
    /// how many there were.
    pub fn release_all(&mut self) -> usize {
        let mut n = 0;
        let mut b = self.head;
        while !b.is_null() {
            // SAFETY: `b` is a live block of this arena's list; it is read before it is freed.
            let (next, total) = unsafe { ((*b).next, (*b).total) };
            if let Some(layout) = layout(total) {
                // SAFETY: the block was allocated with this layout by `take`.
                unsafe { dealloc(b.cast(), layout) };
            }
            b = next;
            n += 1;
        }
        self.head = ptr::null_mut();
        self.used = 0;
        self.blocks = 0;
        n
    }

    /// Keeps the live blocks (global tables built once) but forgets them, so a later free of one, inside any arena,
    /// only returns its memory.
    pub fn detach(&mut self) {
        let mut b = self.head;
        while !b.is_null() {
            // SAFETY: `b` is a live block of this arena's list.
            unsafe {
                (*b).owner = ptr::null_mut();
                b = (*b).next;
            }
        }
        self.head = ptr::null_mut();
        self.used = 0;
        self.blocks = 0;
    }
}

fn layout(total: usize) -> Option<Layout> {
    Layout::from_size_align(total, 16).ok()
}

#[allow(clippy::cast_ptr_alignment)] // every block is 16-aligned (`layout`), the header 8-aligned
fn take(size: usize, zeroed: bool) -> *mut c_void {
    let Some(total) = size.checked_add(HEADER) else {
        return ptr::null_mut();
    };
    CURRENT.with(|c| {
        let owner = c.get();
        // SAFETY: a non-null pointer is the arena of an `Arena::run` frame that is live on this thread.
        let Some(arena) = (unsafe { owner.as_mut() }) else {
            return ptr::null_mut();
        };
        let Some(layout) = layout(total).filter(|_| arena.used.saturating_add(total) <= arena.cap)
        else {
            arena.refused = true;
            return ptr::null_mut();
        };
        // SAFETY: `layout` has a non-zero size (total ≥ HEADER).
        let base = unsafe {
            if zeroed {
                alloc_zeroed(layout)
            } else {
                alloc(layout)
            }
        };
        if base.is_null() {
            arena.refused = true;
            return ptr::null_mut();
        }
        let block = base.cast::<Block>();
        // SAFETY: `base` is a fresh, 16-aligned block of `total ≥ HEADER` bytes; the old head is live.
        unsafe {
            block.write(Block {
                total,
                owner,
                prev: ptr::null_mut(),
                next: arena.head,
            });
            if let Some(h) = arena.head.as_mut() {
                h.prev = block;
            }
        }
        arena.head = block;
        arena.used += total;
        arena.blocks += 1;
        arena.peak = arena.peak.max(arena.used);
        // SAFETY: HEADER < total, so the offset stays inside the block.
        unsafe { base.add(HEADER).cast() }
    })
}

/// # Safety
/// `p` is null or a live block returned by [`take`].
#[allow(clippy::cast_ptr_alignment)] // every block is 16-aligned (`layout`), the header 8-aligned
unsafe fn give(p: *mut c_void) {
    if p.is_null() {
        return;
    }
    // SAFETY: the caller passes a block from `take`, whose header sits HEADER bytes before it.
    let block = unsafe { p.cast::<u8>().sub(HEADER).cast::<Block>() };
    // SAFETY: `take` wrote the header; a non-null owner is a live arena (detached blocks have none).
    unsafe {
        let Block {
            total,
            owner,
            prev,
            next,
        } = block.read();
        if let Some(arena) = owner.as_mut() {
            if let Some(n) = next.as_mut() {
                n.prev = prev;
            }
            match prev.as_mut() {
                Some(pr) => pr.next = next,
                None => arena.head = next,
            }
            arena.used = arena.used.saturating_sub(total);
            arena.blocks = arena.blocks.saturating_sub(1);
        }
        if let Some(layout) = layout(total) {
            dealloc(block.cast(), layout);
        }
    }
}

/// `malloc` of the vendored transcoder.
///
/// # Safety
/// Called by vendored C/C++ code only; the result is released with [`ravia_basisu_free`].
#[no_mangle]
pub unsafe extern "C" fn ravia_basisu_malloc(size: usize) -> *mut c_void {
    take(size, false)
}

/// `calloc` of the vendored transcoder.
///
/// # Safety
/// As [`ravia_basisu_malloc`].
#[no_mangle]
pub unsafe extern "C" fn ravia_basisu_calloc(count: usize, size: usize) -> *mut c_void {
    count
        .checked_mul(size)
        .map_or(ptr::null_mut(), |n| take(n, true))
}

/// `realloc` of the vendored transcoder: a new block, a copy and a free, so the peak counts both blocks.
///
/// # Safety
/// `p` is null or a live block of these hooks.
#[no_mangle]
#[allow(clippy::cast_ptr_alignment)] // every block is 16-aligned (`layout`), the header 8-aligned
pub unsafe extern "C" fn ravia_basisu_realloc(p: *mut c_void, size: usize) -> *mut c_void {
    if p.is_null() {
        return take(size, false);
    }
    if size == 0 {
        // SAFETY: forwarded caller contract.
        unsafe { give(p) };
        return ptr::null_mut();
    }
    let fresh = take(size, false);
    if fresh.is_null() {
        return fresh;
    }
    // SAFETY: `p` is a live block; its header holds the total size.
    let old = unsafe { (*p.cast::<u8>().sub(HEADER).cast::<Block>()).total } - HEADER;
    // SAFETY: both blocks are live and distinct; `min(old, size)` fits both.
    unsafe {
        ptr::copy_nonoverlapping(p.cast::<u8>(), fresh.cast::<u8>(), old.min(size));
        give(p);
    }
    fresh
}

/// `free` of the vendored transcoder.
///
/// # Safety
/// `p` is null or a live block of these hooks.
#[no_mangle]
pub unsafe extern "C" fn ravia_basisu_free(p: *mut c_void) {
    // SAFETY: forwarded caller contract.
    unsafe { give(p) }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn refuses_outside_a_run_and_over_the_cap() {
        // SAFETY: test of the hooks' own contract.
        assert!(unsafe { ravia_basisu_malloc(8) }.is_null());
        let mut arena = Arena::new(64);
        arena.run(|| {
            // SAFETY: test of the hooks' own contract.
            unsafe {
                let a = ravia_basisu_calloc(2, 8);
                assert!(!a.is_null());
                assert_eq!(*a.cast::<u8>(), 0);
                assert!(ravia_basisu_malloc(64).is_null(), "48 + 96 > 64");
                assert!(ravia_basisu_calloc(usize::MAX, 2).is_null());
                assert!(ravia_basisu_malloc(usize::MAX).is_null());
                assert!(
                    ravia_basisu_realloc(a, 24).is_null(),
                    "the old block stays live"
                );
                ravia_basisu_free(a);
            }
        });
        assert!(arena.refused());
        assert_eq!(
            (arena.used(), arena.blocks(), arena.peak()),
            (0, 0, 16 + HEADER)
        );
    }

    #[test]
    fn realloc_copies_and_balances() {
        let mut arena = Arena::new(1 << 16);
        arena.run(|| {
            // SAFETY: test of the hooks' own contract.
            unsafe {
                let a = ravia_basisu_malloc(4).cast::<u8>();
                a.copy_from_nonoverlapping([1, 2, 3, 4].as_ptr(), 4);
                let b = ravia_basisu_realloc(a.cast(), 1024).cast::<u8>();
                assert_eq!(std::slice::from_raw_parts(b, 4), &[1, 2, 3, 4]);
                let c = ravia_basisu_realloc(b.cast(), 2).cast::<u8>();
                assert_eq!(std::slice::from_raw_parts(c, 2), &[1, 2]);
                assert!(ravia_basisu_realloc(c.cast(), 0).is_null());
                ravia_basisu_free(ptr::null_mut());
            }
        });
        assert_eq!((arena.used(), arena.blocks()), (0, 0));
        assert_eq!(arena.peak(), (4 + HEADER) + (1024 + HEADER));
        assert!(!arena.refused());
    }

    #[test]
    fn release_all_frees_what_an_abort_left_and_detach_keeps_tables() {
        let mut arena = Arena::new(1 << 16);
        arena.run(|| {
            // SAFETY: test of the hooks' own contract.
            unsafe {
                let a = ravia_basisu_malloc(8);
                let b = ravia_basisu_malloc(8);
                let c = ravia_basisu_malloc(8);
                ravia_basisu_free(b);
                assert!(!a.is_null() && !c.is_null());
            }
        });
        assert_eq!(arena.blocks(), 2);
        assert_eq!(arena.release_all(), 2);
        assert_eq!((arena.used(), arena.blocks()), (0, 0));

        let mut tables = Arena::new(1 << 16);
        // SAFETY: test of the hooks' own contract.
        let kept = tables.run(|| unsafe { ravia_basisu_malloc(8) });
        tables.detach();
        assert_eq!((tables.used(), tables.blocks()), (0, 0));
        let mut job = Arena::new(1 << 16);
        job.run(|| {
            // SAFETY: a detached block may be freed inside any arena; only its memory returns.
            unsafe {
                let own = ravia_basisu_malloc(8);
                ravia_basisu_free(kept);
                ravia_basisu_free(own);
            }
        });
        assert_eq!((job.used(), job.blocks(), job.release_all()), (0, 0, 0));
    }
}
