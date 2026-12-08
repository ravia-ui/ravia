//! Hot-path C ABI lane (`csbindgen`) for `0 B` GC byte/pixel slices, live allocation tracking,
//! `[UnmanagedCallersOnly]` progress streaming, and `catch_unwind` panic safety.

use std::collections::BTreeMap;
use std::panic::catch_unwind;
use std::sync::Mutex;

/// Status code: call succeeded (`RustFfiStatus.Ok`).
pub const STATUS_OK: i32 = 0;
/// Status code: invalid argument (`RustFfiStatus.InvalidArgument`).
pub const STATUS_INVALID_ARGUMENT: i32 = 1;
/// Status code: null output pointer (`RustFfiStatus.NullPointer`).
pub const STATUS_NULL_POINTER: i32 = 2;
/// Status code: internal error / poisoned lock (`RustFfiStatus.InternalError`).
pub const STATUS_INTERNAL_ERROR: i32 = 15;
/// Status code: Rust panic caught across FFI (`RustFfiStatus.Panic`).
pub const STATUS_PANIC: i32 = 255;

const MAX_TILE_DIM: u32 = 4096;

static LIVE: Mutex<BTreeMap<usize, usize>> = Mutex::new(BTreeMap::new());

fn hand_out(bytes: Box<[u8]>) -> Result<(*mut u8, usize), i32> {
    let len = bytes.len();
    let owned = if len == 0 {
        vec![0u8].into_boxed_slice()
    } else {
        bytes
    };
    let mut live = LIVE.lock().map_err(|_| STATUS_INTERNAL_ERROR)?;
    let ptr = Box::into_raw(owned).cast::<u8>();
    live.insert(ptr as usize, len);
    drop(live);
    Ok((ptr, len))
}

fn release_live(ptr: *mut u8, len: usize) -> bool {
    if ptr.is_null() {
        return false;
    }
    let Ok(mut live) = LIVE.lock() else {
        return false;
    };
    if live.get(&(ptr as usize)) != Some(&len) {
        return false;
    }
    live.remove(&(ptr as usize));
    drop(live);
    let allocated = len.max(1);
    // SAFETY: `ptr` came from `hand_out`'s `Box::into_raw` with exact length `allocated`
    // and was atomically removed from `LIVE`, guaranteeing exclusive ownership for deallocation.
    drop(unsafe { Box::from_raw(std::ptr::slice_from_raw_parts_mut(ptr, allocated)) });
    true
}

fn render_tile_bytes(width: u32, height: u32, seed: u32) -> Result<Box<[u8]>, i32> {
    if width == 0 || height == 0 || width > MAX_TILE_DIM || height > MAX_TILE_DIM {
        return Err(STATUS_INVALID_ARGUMENT);
    }
    let byte_len = (width as usize)
        .checked_mul(height as usize)
        .and_then(|px| px.checked_mul(4))
        .ok_or(STATUS_INVALID_ARGUMENT)?;
    let mut pixels = vec![0u8; byte_len];
    for y in 0..height {
        for x in 0..width {
            let offset = ((y * width + x) * 4) as usize;
            pixels[offset] = (x.wrapping_add(seed) & 0xFF) as u8;
            pixels[offset + 1] = (y.wrapping_add(seed) & 0xFF) as u8;
            pixels[offset + 2] = ((x ^ y ^ seed) & 0xFF) as u8;
            pixels[offset + 3] = 0xFF;
        }
    }
    Ok(pixels.into_boxed_slice())
}

/// Renders a deterministic `width x height` RGBA8 tile into an owned Rust buffer registered in `LIVE`.
/// Release with [`m6b_free_bytes`].
///
/// # Safety
///
/// `out_len` and `out_code` must be either null or valid writable aligned pointers.
#[no_mangle]
pub unsafe extern "C" fn m6b_render_rgba_tile(
    width: u32,
    height: u32,
    seed: u32,
    out_len: *mut usize,
    out_code: *mut i32,
) -> *mut u8 {
    if out_code.is_null() {
        return std::ptr::null_mut();
    }
    if out_len.is_null() {
        // SAFETY: `out_code` was verified non-null and points to a caller-owned writable `i32`.
        unsafe { out_code.write(STATUS_NULL_POINTER) };
        return std::ptr::null_mut();
    }

    let outcome = catch_unwind(|| render_tile_bytes(width, height, seed).and_then(hand_out))
        .unwrap_or(Err(STATUS_PANIC));

    let (ptr, len, code) = match outcome {
        Ok((ptr, len)) => (ptr, len, STATUS_OK),
        Err(code) => (std::ptr::null_mut(), 0, code),
    };

    // SAFETY: Both `out_len` and `out_code` were verified non-null and writable by the C-ABI contract.
    unsafe {
        out_len.write(len);
        out_code.write(code);
    }
    ptr
}

/// Frees a byte slice previously returned by [`m6b_render_rgba_tile`]. Safe on null or double-free.
///
/// # Safety
///
/// `ptr` must either be null or a pointer returned by [`m6b_render_rgba_tile`] with matching `len`.
#[no_mangle]
pub unsafe extern "C" fn m6b_free_bytes(ptr: *mut u8, len: usize) {
    let _ = catch_unwind(|| release_live(ptr, len));
}

/// Returns the number of currently un-freed buffers tracked by `LIVE` (for leak assertions).
#[no_mangle]
pub extern "C" fn m6b_live_allocations() -> usize {
    catch_unwind(|| LIVE.lock().map_or(0, |live| live.len())).unwrap_or(0)
}

/// Streams `steps` synchronous progress ticks into `callback(fraction, step, user_data)` with zero
/// Rust or C# heap allocation.
///
/// # Safety
///
/// If `callback` is `Some`, it must be a valid C-ABI function pointer safe to invoke synchronously
/// on the calling thread with `user_data`.
#[no_mangle]
pub unsafe extern "C" fn m6b_stream_progress(
    steps: u32,
    callback: Option<extern "C" fn(f64, u32, u64)>,
    user_data: u64,
) -> i32 {
    let Some(cb) = callback else {
        return STATUS_NULL_POINTER;
    };
    if steps == 0 {
        return STATUS_INVALID_ARGUMENT;
    }

    catch_unwind(|| {
        for step in 1..=steps {
            let fraction = f64::from(step) / f64::from(steps);
            cb(fraction, step, user_data);
        }
        STATUS_OK
    })
    .unwrap_or(STATUS_PANIC)
}

/// Intentionally triggers a panic inside `catch_unwind` to verify panics never unwind across `extern "C"`.
///
/// # Panics
///
/// Never unwinds across the FFI boundary: the internal panic is caught and returned as `STATUS_PANIC`.
#[no_mangle]
pub extern "C" fn m6b_panic_guard() -> i32 {
    catch_unwind(|| -> i32 {
        panic!("intentional FFI panic guard test");
    })
    .unwrap_or(STATUS_PANIC)
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::sync::atomic::{AtomicU32, Ordering};

    static CALLBACK_TICKS: AtomicU32 = AtomicU32::new(0);

    extern "C" fn count_tick(_fraction: f64, _step: u32, user_data: u64) {
        if user_data == 99 {
            CALLBACK_TICKS.fetch_add(1, Ordering::SeqCst);
        }
    }

    #[test]
    fn render_tile_and_release_tracks_live_table() {
        let mut len = 0usize;
        let mut code = -1i32;
        // SAFETY: Valid local stack pointers for out_len and out_code.
        let ptr = unsafe { m6b_render_rgba_tile(4, 4, 7, &raw mut len, &raw mut code) };
        assert_eq!(code, STATUS_OK);
        assert_eq!(len, 64);
        assert!(!ptr.is_null());
        assert!(m6b_live_allocations() >= 1);

        // SAFETY: `ptr` and `len` came directly from `m6b_render_rgba_tile`.
        let slice = unsafe { std::slice::from_raw_parts(ptr, len) };
        assert_eq!(slice[0], 7);
        assert_eq!(slice[3], 0xFF);

        // SAFETY: Free once, then verify idempotent double-free & null-free.
        unsafe {
            m6b_free_bytes(ptr, len);
            m6b_free_bytes(ptr, len);
            m6b_free_bytes(std::ptr::null_mut(), 0);
        }
    }

    #[test]
    fn render_tile_validates_null_and_bounds() {
        let mut code = 0i32;
        let mut len = 0usize;
        // SAFETY: Testing explicit null-pointer guards in FFI entrypoint.
        unsafe {
            assert!(m6b_render_rgba_tile(4, 4, 0, &raw mut len, std::ptr::null_mut()).is_null());
            assert!(m6b_render_rgba_tile(4, 4, 0, std::ptr::null_mut(), &raw mut code).is_null());
            assert_eq!(code, STATUS_NULL_POINTER);

            assert!(m6b_render_rgba_tile(0, 4, 0, &raw mut len, &raw mut code).is_null());
            assert_eq!(code, STATUS_INVALID_ARGUMENT);
            assert!(m6b_render_rgba_tile(5000, 4, 0, &raw mut len, &raw mut code).is_null());
            assert_eq!(code, STATUS_INVALID_ARGUMENT);
        }
    }

    #[test]
    fn stream_progress_and_panic_guard() {
        CALLBACK_TICKS.store(0, Ordering::SeqCst);
        // SAFETY: Passing valid extern "C" callback and testing null/zero guards.
        unsafe {
            assert_eq!(m6b_stream_progress(4, None, 99), STATUS_NULL_POINTER);
            assert_eq!(
                m6b_stream_progress(0, Some(count_tick), 99),
                STATUS_INVALID_ARGUMENT
            );
            assert_eq!(m6b_stream_progress(5, Some(count_tick), 99), STATUS_OK);
        }
        assert_eq!(CALLBACK_TICKS.load(Ordering::SeqCst), 5);
        assert_eq!(m6b_panic_guard(), STATUS_PANIC);
    }
}
