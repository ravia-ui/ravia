//! Panic-safe C ABI entrypoints (`ravia_{surface,headless}_viewport_{import_apple_iosurface,
//! upload_rgba8,clear_external_backing,poll_external}`) for external `<GpuViewport>` textures
//! (`M5c.2` — `Ravia.MapLibre`).

use std::ffi::c_void;
use std::panic::AssertUnwindSafe;

use crate::abi::{ffi_catch, RaviaStatus};
use crate::abi_viewport::RaviaViewportHandle;
use crate::gpu::{RaviaHeadless, RaviaSurface, SharedRenderer};

#[cfg(target_vendor = "apple")]
use crate::gpu::viewport_metal::ExternalReleaseCallback;
#[cfg(not(target_vendor = "apple"))]
type ExternalReleaseCallback = unsafe extern "C" fn(*mut c_void);

#[inline]
fn is_non_null_aligned<T>(ptr: *const T) -> bool {
    !ptr.is_null() && ptr.is_aligned()
}

#[allow(clippy::too_many_arguments)]
unsafe fn viewport_upload_rgba8_impl(
    renderer: &mut SharedRenderer,
    handle: RaviaViewportHandle,
    rgba8_ptr: *const u8,
    byte_len: u32,
    width: u32,
    height: u32,
    stride_bytes: u32,
    flags: u32,
) -> Result<(), RaviaStatus> {
    if rgba8_ptr.is_null() || byte_len == 0 {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Caller guarantees `rgba8_ptr` points to `byte_len` readable bytes for this call.
    let slice = unsafe { std::slice::from_raw_parts(rgba8_ptr, byte_len as usize) };
    renderer.upload_viewport_rgba8(handle, slice, width, height, stride_bytes, flags)
}

// ============================================================================
// Live Swapchain (`RaviaSurface`) External Viewport FFI Entrypoints
// ============================================================================

/// Imports a borrowed Apple `IOSurfaceRef` zero-copy into a live [`RaviaSurface`] viewport.
///
/// # Safety
/// `surface` must be valid; `iosurface` must be a live `IOSurfaceRef`; when `release_cb` is `Some`,
/// it must be safe to invoke once with `release_ctx` after GPU work finishes.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_import_apple_iosurface(
    surface: *mut RaviaSurface,
    handle: RaviaViewportHandle,
    iosurface: *const c_void,
    expected_width: u32,
    expected_height: u32,
    flags: u32,
    release_cb: Option<ExternalReleaseCallback>,
    release_ctx: *mut c_void,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned surface pointer.
        let surf = unsafe { &mut *surface };
        // SAFETY: Caller upholds `iosurface` and `release_cb` invariants.
        unsafe {
            surf.renderer_mut().import_viewport_apple_iosurface(
                handle,
                iosurface,
                expected_width,
                expected_height,
                flags,
                release_cb,
                release_ctx,
            )
        }
    }))
}

/// Imports an Android `AHardwareBuffer*` into a live [`RaviaSurface`] viewport via GPU-only Vulkan copy.
///
/// On error, `fence_fd` is never closed and `release_cb` is never invoked.
///
/// # Safety
/// `surface` must be valid; `ahb_ptr` must be a live `AHardwareBuffer*`; when `release_cb` is `Some`,
/// it must be safe to invoke once with `release_ctx` after GPU copy work finishes.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_import_android_hardware_buffer(
    surface: *mut RaviaSurface,
    handle: RaviaViewportHandle,
    ahb_ptr: *const c_void,
    fence_fd: i32,
    expected_width: u32,
    expected_height: u32,
    flags: u32,
    release_cb: Option<ExternalReleaseCallback>,
    release_ctx: *mut c_void,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned surface pointer.
        let surf = unsafe { &mut *surface };
        // SAFETY: Caller upholds `ahb_ptr` and `release_cb` invariants.
        unsafe {
            surf.renderer_mut().import_viewport_android_hardware_buffer(
                handle,
                ahb_ptr,
                fence_fd,
                expected_width,
                expected_height,
                flags,
                release_cb,
                release_ctx,
            )
        }
    }))
}

/// Uploads tight or strided `RGBA8` pixels into a live [`RaviaSurface`] viewport.
///
/// # Safety
/// `surface` must be valid and `rgba8_ptr` must point to `byte_len` readable bytes.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_upload_rgba8(
    surface: *mut RaviaSurface,
    handle: RaviaViewportHandle,
    rgba8_ptr: *const u8,
    byte_len: u32,
    width: u32,
    height: u32,
    stride_bytes: u32,
    flags: u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned surface pointer.
        let surf = unsafe { &mut *surface };
        // SAFETY: Pointer and length validated inside `viewport_upload_rgba8_impl`.
        unsafe {
            viewport_upload_rgba8_impl(
                surf.renderer_mut(),
                handle,
                rgba8_ptr,
                byte_len,
                width,
                height,
                stride_bytes,
                flags,
            )
        }
    }))
}

/// Clears any external backing on a live [`RaviaSurface`] viewport and flushes GPU retirements.
///
/// # Safety
/// `surface` must be a valid pointer returned by [`crate::ravia_surface_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_clear_external_backing(
    surface: *mut RaviaSurface,
    handle: RaviaViewportHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned surface pointer.
        let surf = unsafe { &mut *surface };
        surf.renderer_mut().clear_viewport_external_backing(handle)
    }))
}

/// Polls GPU work completion on a live [`RaviaSurface`] to invoke retired external frame callbacks.
///
/// # Safety
/// `surface` must be a valid pointer returned by [`crate::ravia_surface_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_poll_external(
    surface: *const RaviaSurface,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned surface pointer.
        let surf = unsafe { &*surface };
        surf.renderer().poll_viewport_external();
        Ok(())
    }))
}

// ============================================================================
// Headless (`RaviaHeadless`) External Viewport FFI Entrypoints
// ============================================================================

/// Imports a borrowed Apple `IOSurfaceRef` zero-copy into a [`RaviaHeadless`] viewport.
///
/// # Safety
/// `headless` must be valid; `iosurface` must be a live `IOSurfaceRef`; when `release_cb` is `Some`,
/// it must be safe to invoke once with `release_ctx` after GPU work finishes.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_import_apple_iosurface(
    headless: *mut RaviaHeadless,
    handle: RaviaViewportHandle,
    iosurface: *const c_void,
    expected_width: u32,
    expected_height: u32,
    flags: u32,
    release_cb: Option<ExternalReleaseCallback>,
    release_ctx: *mut c_void,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned headless pointer.
        let hd = unsafe { &mut *headless };
        // SAFETY: Caller upholds `iosurface` and `release_cb` invariants.
        unsafe {
            hd.renderer_mut().import_viewport_apple_iosurface(
                handle,
                iosurface,
                expected_width,
                expected_height,
                flags,
                release_cb,
                release_ctx,
            )
        }
    }))
}

/// Imports an Android `AHardwareBuffer*` into a [`RaviaHeadless`] viewport via GPU-only Vulkan copy.
///
/// On error, `fence_fd` is never closed and `release_cb` is never invoked.
///
/// # Safety
/// `headless` must be valid; `ahb_ptr` must be a live `AHardwareBuffer*`; when `release_cb` is `Some`,
/// it must be safe to invoke once with `release_ctx` after GPU copy work finishes.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_import_android_hardware_buffer(
    headless: *mut RaviaHeadless,
    handle: RaviaViewportHandle,
    ahb_ptr: *const c_void,
    fence_fd: i32,
    expected_width: u32,
    expected_height: u32,
    flags: u32,
    release_cb: Option<ExternalReleaseCallback>,
    release_ctx: *mut c_void,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned headless pointer.
        let hd = unsafe { &mut *headless };
        // SAFETY: Caller upholds `ahb_ptr` and `release_cb` invariants.
        unsafe {
            hd.renderer_mut().import_viewport_android_hardware_buffer(
                handle,
                ahb_ptr,
                fence_fd,
                expected_width,
                expected_height,
                flags,
                release_cb,
                release_ctx,
            )
        }
    }))
}

/// Uploads tight or strided `RGBA8` pixels into a [`RaviaHeadless`] viewport.
///
/// # Safety
/// `headless` must be valid and `rgba8_ptr` must point to `byte_len` readable bytes.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_upload_rgba8(
    headless: *mut RaviaHeadless,
    handle: RaviaViewportHandle,
    rgba8_ptr: *const u8,
    byte_len: u32,
    width: u32,
    height: u32,
    stride_bytes: u32,
    flags: u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned headless pointer.
        let hd = unsafe { &mut *headless };
        // SAFETY: Pointer and length validated inside `viewport_upload_rgba8_impl`.
        unsafe {
            viewport_upload_rgba8_impl(
                hd.renderer_mut(),
                handle,
                rgba8_ptr,
                byte_len,
                width,
                height,
                stride_bytes,
                flags,
            )
        }
    }))
}

/// Clears any external backing on a [`RaviaHeadless`] viewport and flushes GPU retirements.
///
/// # Safety
/// `headless` must be a valid pointer returned by [`crate::ravia_headless_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_clear_external_backing(
    headless: *mut RaviaHeadless,
    handle: RaviaViewportHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned headless pointer.
        let hd = unsafe { &mut *headless };
        hd.renderer_mut().clear_viewport_external_backing(handle)
    }))
}

/// Polls GPU work completion on a [`RaviaHeadless`] renderer to invoke retired external callbacks.
///
/// # Safety
/// `headless` must be a valid pointer returned by [`crate::ravia_headless_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_poll_external(
    headless: *const RaviaHeadless,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned headless pointer.
        let hd = unsafe { &*headless };
        hd.renderer().poll_viewport_external();
        Ok(())
    }))
}
