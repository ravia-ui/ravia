//! Panic-safe C ABI for `ravia_three` renderer instances (`--features three` builds only).
//!
//! A renderer handle is a `Box<Arc<ThreeRendererShared>>` turned into a raw pointer. Attaching it
//! to a viewport (`PRODUCER_KIND_THREE`) clones the `Arc`, so destroying the handle while attached
//! keeps the renderer alive until the producer detaches.

use std::ffi::c_void;
use std::panic::AssertUnwindSafe;
use std::sync::Arc;

use crate::abi::{ffi_catch, RaviaStatus};
use crate::gpu::three_producer::ThreeRendererShared;

type RendererBox = Arc<ThreeRendererShared>;

/// Resolves a renderer handle (as carried in `RaviaNativeProducerArgs::handle`) to a new `Arc`.
///
/// # Errors
/// [`RaviaStatus::InvalidArgument`] when `handle` is null or misaligned.
pub fn shared_from_handle(handle: u64) -> Result<Arc<ThreeRendererShared>, RaviaStatus> {
    let ptr =
        usize::try_from(handle).map_err(|_| RaviaStatus::InvalidArgument)? as *const RendererBox;
    if ptr.is_null() || !ptr.is_aligned() {
        return Err(RaviaStatus::InvalidArgument);
    }
    // SAFETY: Non-null aligned pointer produced by `ravia_three_renderer_create` and not yet passed
    // to `ravia_three_renderer_destroy` (caller contract); only a shared borrow is taken.
    Ok(Arc::clone(unsafe { &*ptr }))
}

/// Creates a native 3D renderer and writes its opaque handle to `out_renderer`.
///
/// # Safety
/// `out_renderer` must be a valid, aligned, writable pointer.
#[no_mangle]
pub unsafe extern "C" fn ravia_three_renderer_create(
    out_renderer: *mut *mut c_void,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if out_renderer.is_null() || !out_renderer.is_aligned() {
            return Err(RaviaStatus::NullPointer);
        }
        let raw = Box::into_raw(Box::new(Arc::new(ThreeRendererShared::new())));
        // SAFETY: Non-null aligned output pointer checked above.
        unsafe {
            *out_renderer = raw.cast::<c_void>();
        }
        Ok(())
    }))
}

/// Destroys a renderer handle. A viewport it is attached to keeps rendering it until detached.
///
/// # Safety
/// `renderer` must be a handle from [`ravia_three_renderer_create`] not yet destroyed; it must not
/// be used afterwards.
#[no_mangle]
pub unsafe extern "C" fn ravia_three_renderer_destroy(renderer: *mut c_void) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        let ptr = renderer.cast::<RendererBox>();
        if ptr.is_null() || !ptr.is_aligned() {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Pointer produced by `Box::into_raw` in `ravia_three_renderer_create` (contract).
        drop(unsafe { Box::from_raw(ptr) });
        Ok(())
    }))
}

/// Sets the renderer's linear RGBA clear color (three.js `renderer.setClearColor`). Thread-safe.
///
/// # Safety
/// `renderer` must be a live handle from [`ravia_three_renderer_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_three_renderer_set_clear_color(
    renderer: *mut c_void,
    r: f32,
    g: f32,
    b: f32,
    a: f32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if ![r, g, b, a].iter().all(|c| c.is_finite()) {
            return Err(RaviaStatus::InvalidArgument);
        }
        let shared = shared_from_handle(renderer as u64).map_err(|_| RaviaStatus::NullPointer)?;
        shared.with_renderer(|rd| {
            rd.set_clear_color(f64::from(r), f64::from(g), f64::from(b), f64::from(a));
        });
        Ok(())
    }))
}
