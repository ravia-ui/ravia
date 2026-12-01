//! Panic-safe C ABI entrypoints (`ravia_surface_video_*`, `ravia_headless_video_*`, and
//! `ravia_surface_set_transparent_swapchain`) for single-pass `<Video>` and `<NativeHost>` underlays.

use std::ffi::c_void;
use std::panic::AssertUnwindSafe;

use crate::abi::{ffi_catch, RaviaStatus};
use crate::abi_video::{
    RaviaVideoFrameMeta, RaviaVideoHandle, RaviaVideoStats, RaviaVideoYuvPlanesDesc,
};
use crate::gpu::{RaviaHeadless, RaviaSurface, SharedRenderer};

#[inline]
fn is_non_null_aligned<T>(ptr: *const T) -> bool {
    !ptr.is_null() && ptr.is_aligned()
}

unsafe fn video_create_impl(
    renderer: &mut SharedRenderer,
    out_handle: *mut RaviaVideoHandle,
) -> Result<(), RaviaStatus> {
    if !is_non_null_aligned(out_handle.cast_const()) {
        return Err(RaviaStatus::NullPointer);
    }
    let handle = renderer.create_video()?;
    // SAFETY: Non-null aligned output pointer validated immediately above.
    unsafe {
        *out_handle = handle;
    }
    Ok(())
}

unsafe fn video_submit_yuv_impl(
    renderer: &mut SharedRenderer,
    handle: RaviaVideoHandle,
    desc_ptr: *const RaviaVideoYuvPlanesDesc,
) -> Result<(), RaviaStatus> {
    if !is_non_null_aligned(desc_ptr) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null aligned descriptor pointer checked immediately above.
    let desc = unsafe { &*desc_ptr };
    if desc.y_ptr.is_null()
        || desc.uv_ptr.is_null()
        || desc.y_byte_len == 0
        || desc.uv_byte_len == 0
    {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null pointers and caller guarantees `y_byte_len` and `uv_byte_len` readable bytes.
    let y_data = unsafe { std::slice::from_raw_parts(desc.y_ptr, desc.y_byte_len as usize) };
    // SAFETY: Non-null pointer and caller guarantees `uv_byte_len` readable bytes.
    let uv_data = unsafe { std::slice::from_raw_parts(desc.uv_ptr, desc.uv_byte_len as usize) };
    renderer.submit_video_yuv_planes(
        handle,
        desc.meta,
        y_data,
        uv_data,
        desc.y_stride_bytes,
        desc.uv_stride_bytes,
    )
}

unsafe fn video_import_apple_impl(
    renderer: &mut SharedRenderer,
    handle: RaviaVideoHandle,
    pixel_buffer: *const c_void,
    override_meta: *const RaviaVideoFrameMeta,
) -> Result<(), RaviaStatus> {
    let meta = if override_meta.is_null() {
        None
    } else {
        if !override_meta.is_aligned() {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned pointer checked immediately above.
        Some(unsafe { *override_meta })
    };
    // SAFETY: Caller upholds `pixel_buffer` validity contract for the duration of this call.
    unsafe { renderer.import_apple_pixel_buffer(handle, pixel_buffer, meta) }
}

unsafe fn video_get_stats_impl(
    renderer: &SharedRenderer,
    out_stats: *mut RaviaVideoStats,
) -> Result<(), RaviaStatus> {
    if !is_non_null_aligned(out_stats.cast_const()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null aligned output pointer validated immediately above.
    unsafe {
        *out_stats = renderer.video_stats();
    }
    Ok(())
}

// ============================================================================
// Live RaviaSurface video + transparent swapchain FFI entrypoints
// ============================================================================

/// Dynamically toggles transparent swapchain compositing on `surface` (`0` = opaque, non-zero = transparent).
///
/// # Safety
/// `surface` must be a valid, non-null pointer returned by [`crate::ravia_surface_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_set_transparent_swapchain(
    surface: *mut RaviaSurface,
    enabled: u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned pointer checked above; caller guarantees exclusive mutable access.
        let surf = unsafe { &mut *surface };
        surf.set_transparent_swapchain(enabled != 0)
    }))
}

/// Registers a new logical `<Video>` handle on a live [`RaviaSurface`].
///
/// # Safety
/// `surface` and `out_handle` must be valid, non-null, aligned pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_video_create(
    surface: *mut RaviaSurface,
    out_handle: *mut RaviaVideoHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned surface pointer.
        let surf = unsafe { &mut *surface };
        // SAFETY: Output pointer validated inside `video_create_impl`.
        unsafe { video_create_impl(surf.renderer_mut(), out_handle) }
    }))
}

/// Destroys a `<Video>` handle on a live [`RaviaSurface`] and frees its GPU textures.
///
/// # Safety
/// `surface` must be a valid, non-null, aligned pointer.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_video_destroy(
    surface: *mut RaviaSurface,
    handle: RaviaVideoHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned surface pointer.
        let surf = unsafe { &mut *surface };
        surf.renderer_mut().destroy_video(handle)
    }))
}

/// Submits semi-planar `NV12` / `P010` YUV planes into a live [`RaviaSurface`] video handle.
///
/// # Safety
/// `surface` and `desc` (plus its plane buffers) must remain valid for the duration of this call.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_video_submit_yuv_planes(
    surface: *mut RaviaSurface,
    handle: RaviaVideoHandle,
    desc: *const RaviaVideoYuvPlanesDesc,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned surface pointer.
        let surf = unsafe { &mut *surface };
        // SAFETY: Descriptor and plane buffers validated inside `video_submit_yuv_impl`.
        unsafe { video_submit_yuv_impl(surf.renderer_mut(), handle, desc) }
    }))
}

/// Imports an Apple `CVPixelBufferRef` zero-copy into a live [`RaviaSurface`] video handle.
///
/// # Safety
/// `surface` must be valid, `pixel_buffer` must be a live `CVPixelBufferRef` (borrowed; retained
/// on success), and `override_meta` must be null or a valid aligned [`RaviaVideoFrameMeta`] pointer.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_video_import_apple_pixel_buffer(
    surface: *mut RaviaSurface,
    handle: RaviaVideoHandle,
    pixel_buffer: *const c_void,
    override_meta: *const RaviaVideoFrameMeta,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned surface pointer.
        let surf = unsafe { &mut *surface };
        // SAFETY: Caller upholds `pixel_buffer` and `override_meta` validity contract.
        unsafe { video_import_apple_impl(surf.renderer_mut(), handle, pixel_buffer, override_meta) }
    }))
}

/// Validated ABI stub for Android `AHardwareBuffer*` import on a live [`RaviaSurface`].
///
/// # Safety
/// `surface` must be a valid, non-null, aligned pointer.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_video_import_android_hardware_buffer(
    surface: *mut RaviaSurface,
    handle: RaviaVideoHandle,
    hardware_buffer: *const c_void,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned surface pointer.
        let surf = unsafe { &*surface };
        surf.renderer()
            .import_android_hardware_buffer(handle, hardware_buffer)
    }))
}

/// Configures the video VRAM byte budget (`MaxVideoBytes`) on a live [`RaviaSurface`].
///
/// # Safety
/// `surface` must be a valid, non-null, aligned pointer.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_video_set_budget(
    surface: *mut RaviaSurface,
    max_bytes: u64,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned surface pointer.
        let surf = unsafe { &mut *surface };
        surf.renderer_mut().set_video_budget(max_bytes);
        Ok(())
    }))
}

/// Purges resident video GPU textures and `CoreVideo` buffers on a live [`RaviaSurface`].
///
/// # Safety
/// `surface` must be a valid, non-null, aligned pointer.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_video_purge(
    surface: *mut RaviaSurface,
    aggressive: u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned surface pointer.
        let surf = unsafe { &mut *surface };
        surf.renderer_mut().purge_videos(aggressive != 0);
        Ok(())
    }))
}

/// Queries video VRAM and zero-copy import telemetry on a live [`RaviaSurface`].
///
/// # Safety
/// `surface` and `out_stats` must be valid, non-null, aligned pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_video_get_stats(
    surface: *const RaviaSurface,
    out_stats: *mut RaviaVideoStats,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned surface pointer.
        let surf = unsafe { &*surface };
        // SAFETY: Output pointer validated inside `video_get_stats_impl`.
        unsafe { video_get_stats_impl(surf.renderer(), out_stats) }
    }))
}

// ============================================================================
// Headless RaviaHeadless video FFI entrypoints
// ============================================================================

/// Registers a new logical `<Video>` handle on a [`RaviaHeadless`] renderer.
///
/// # Safety
/// `headless` and `out_handle` must be valid, non-null, aligned pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_video_create(
    headless: *mut RaviaHeadless,
    out_handle: *mut RaviaVideoHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned headless pointer.
        let hd = unsafe { &mut *headless };
        // SAFETY: Output pointer validated inside `video_create_impl`.
        unsafe { video_create_impl(hd.renderer_mut(), out_handle) }
    }))
}

/// Destroys a `<Video>` handle on a [`RaviaHeadless`] renderer and frees its GPU textures.
///
/// # Safety
/// `headless` must be a valid, non-null, aligned pointer.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_video_destroy(
    headless: *mut RaviaHeadless,
    handle: RaviaVideoHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned headless pointer.
        let hd = unsafe { &mut *headless };
        hd.renderer_mut().destroy_video(handle)
    }))
}

/// Submits semi-planar `NV12` / `P010` YUV planes into a [`RaviaHeadless`] video handle.
///
/// # Safety
/// `headless` and `desc` (plus its plane buffers) must remain valid for the duration of this call.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_video_submit_yuv_planes(
    headless: *mut RaviaHeadless,
    handle: RaviaVideoHandle,
    desc: *const RaviaVideoYuvPlanesDesc,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned headless pointer.
        let hd = unsafe { &mut *headless };
        // SAFETY: Descriptor and plane buffers validated inside `video_submit_yuv_impl`.
        unsafe { video_submit_yuv_impl(hd.renderer_mut(), handle, desc) }
    }))
}

/// Imports an Apple `CVPixelBufferRef` zero-copy into a [`RaviaHeadless`] video handle.
///
/// # Safety
/// `headless` must be valid, `pixel_buffer` must be a live `CVPixelBufferRef` (borrowed; retained
/// on success), and `override_meta` must be null or a valid aligned [`RaviaVideoFrameMeta`] pointer.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_video_import_apple_pixel_buffer(
    headless: *mut RaviaHeadless,
    handle: RaviaVideoHandle,
    pixel_buffer: *const c_void,
    override_meta: *const RaviaVideoFrameMeta,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned headless pointer.
        let hd = unsafe { &mut *headless };
        // SAFETY: Caller upholds `pixel_buffer` and `override_meta` validity contract.
        unsafe { video_import_apple_impl(hd.renderer_mut(), handle, pixel_buffer, override_meta) }
    }))
}

/// Validated ABI stub for Android `AHardwareBuffer*` import on a [`RaviaHeadless`] renderer.
///
/// # Safety
/// `headless` must be a valid, non-null, aligned pointer.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_video_import_android_hardware_buffer(
    headless: *mut RaviaHeadless,
    handle: RaviaVideoHandle,
    hardware_buffer: *const c_void,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned headless pointer.
        let hd = unsafe { &*headless };
        hd.renderer()
            .import_android_hardware_buffer(handle, hardware_buffer)
    }))
}

/// Configures the video VRAM byte budget (`MaxVideoBytes`) on a [`RaviaHeadless`] renderer.
///
/// # Safety
/// `headless` must be a valid, non-null, aligned pointer.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_video_set_budget(
    headless: *mut RaviaHeadless,
    max_bytes: u64,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned headless pointer.
        let hd = unsafe { &mut *headless };
        hd.renderer_mut().set_video_budget(max_bytes);
        Ok(())
    }))
}

/// Purges resident video GPU textures and `CoreVideo` buffers on a [`RaviaHeadless`] renderer.
///
/// # Safety
/// `headless` must be a valid, non-null, aligned pointer.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_video_purge(
    headless: *mut RaviaHeadless,
    aggressive: u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned headless pointer.
        let hd = unsafe { &mut *headless };
        hd.renderer_mut().purge_videos(aggressive != 0);
        Ok(())
    }))
}

/// Queries video VRAM and zero-copy import telemetry on a [`RaviaHeadless`] renderer.
///
/// # Safety
/// `headless` and `out_stats` must be valid, non-null, aligned pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_video_get_stats(
    headless: *const RaviaHeadless,
    out_stats: *mut RaviaVideoStats,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned headless pointer.
        let hd = unsafe { &*headless };
        // SAFETY: Output pointer validated inside `video_get_stats_impl`.
        unsafe { video_get_stats_impl(hd.renderer(), out_stats) }
    }))
}
