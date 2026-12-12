//! Panic-safe `extern "C"` FFI exports for `M8b` media & compressed textures.
//!
//! Covers animated images (GIF/APNG/WebP), in-place standalone RGBA8 frame updates,
//! block-compressed (`KTX2`/`DDS` `BC7`/`ASTC`) decoding & staging, and GPU format queries.

use std::panic::{catch_unwind, AssertUnwindSafe};

use crate::abi::{
    RaviaAnimatedFrameInfo, RaviaAnimatedImageInfo, RaviaCompressedImageInfo, RaviaImageHandle,
    RaviaStatus,
};
use crate::gpu::{RaviaHeadless, RaviaSurface};
use crate::image_animated::{decode_animated_image, is_animated_image_payload, RaviaAnimatedImage};
use crate::image_compressed::{
    decode_compressed_texture, is_compressed_texture_payload, DecodedCompressedImage,
};
use crate::image_decode::RaviaDecodedImage;
use crate::layout::RaviaContext;

fn ffi_guard(f: impl FnOnce() -> RaviaStatus) -> RaviaStatus {
    catch_unwind(AssertUnwindSafe(f)).unwrap_or(RaviaStatus::InternalPanic)
}

#[inline]
fn check_ptr<T>(ptr: *const T) -> Result<(), RaviaStatus> {
    if ptr.is_null() {
        return Err(RaviaStatus::NullPointer);
    }
    if !ptr.is_aligned() {
        return Err(RaviaStatus::InvalidArgument);
    }
    Ok(())
}

#[inline]
fn check_mut_ptr<T>(ptr: *mut T) -> Result<(), RaviaStatus> {
    check_ptr(ptr.cast_const())
}

/// Fast zero-allocation sniffer returning `1` when `bytes` is a multi-frame GIF, APNG, or
/// animated WebP payload, or `0` otherwise.
///
/// # Safety
/// When `bytes_ptr` is non-null, it must point to at least `bytes_len` readable bytes.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ravia_animated_image_is_animated(
    bytes_ptr: *const u8,
    bytes_len: usize,
) -> u32 {
    catch_unwind(AssertUnwindSafe(|| {
        if bytes_ptr.is_null() || bytes_len == 0 {
            return 0;
        }
        // SAFETY: Non-null `bytes_ptr` with `bytes_len` readable bytes upheld by caller.
        let slice = unsafe { std::slice::from_raw_parts(bytes_ptr, bytes_len) };
        u32::from(is_animated_image_payload(slice))
    }))
    .unwrap_or(0)
}

/// Fast zero-allocation sniffer returning `1` when `bytes` is a `KTX2` or `DDS` container, or `0` otherwise.
///
/// # Safety
/// When `bytes_ptr` is non-null, it must point to at least `bytes_len` readable bytes.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ravia_image_is_compressed(bytes_ptr: *const u8, bytes_len: usize) -> u32 {
    catch_unwind(AssertUnwindSafe(|| {
        if bytes_ptr.is_null() || bytes_len == 0 {
            return 0;
        }
        // SAFETY: Non-null `bytes_ptr` with `bytes_len` readable bytes upheld by caller.
        let slice = unsafe { std::slice::from_raw_parts(bytes_ptr, bytes_len) };
        u32::from(is_compressed_texture_payload(slice))
    }))
    .unwrap_or(0)
}

/// Decodes a multi-frame GIF, APNG, or animated WebP off-thread into an owned
/// [`RaviaAnimatedImage`] handle (free with [`ravia_animated_image_free`]).
///
/// # Safety
/// `bytes_ptr` must reference `bytes_len` readable bytes; `out_anim` and `out_info` must be writable.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ravia_animated_image_decode(
    bytes_ptr: *const u8,
    bytes_len: usize,
    max_width_px: u32,
    max_height_px: u32,
    max_edge_px: u32,
    out_anim: *mut *mut RaviaAnimatedImage,
    out_info: *mut RaviaAnimatedImageInfo,
) -> RaviaStatus {
    ffi_guard(|| {
        if bytes_ptr.is_null() {
            return RaviaStatus::NullPointer;
        }
        if let Err(s) = check_mut_ptr(out_anim).and_then(|()| check_mut_ptr(out_info)) {
            return s;
        }
        if bytes_len == 0 {
            return RaviaStatus::ImageDecodeFailed;
        }
        // SAFETY: Non-null `bytes_ptr` with `bytes_len` readable bytes upheld by caller.
        let encoded = unsafe { std::slice::from_raw_parts(bytes_ptr, bytes_len) };
        match decode_animated_image(encoded, max_width_px, max_height_px, max_edge_px) {
            Ok(anim) => {
                let info = anim.info();
                let raw = Box::into_raw(Box::new(anim));
                // SAFETY: Non-null writable output pointers verified above.
                unsafe {
                    *out_anim = raw;
                    *out_info = info;
                }
                RaviaStatus::Ok
            }
            Err(status) => {
                // SAFETY: Non-null writable output pointer verified above.
                unsafe {
                    *out_anim = std::ptr::null_mut();
                }
                status
            }
        }
    })
}

/// Frees a [`RaviaAnimatedImage`] returned by [`ravia_animated_image_decode`].
///
/// # Safety
/// `anim` must be null or a live pointer returned by [`ravia_animated_image_decode`] not yet freed.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ravia_animated_image_free(anim: *mut RaviaAnimatedImage) {
    let _ = catch_unwind(AssertUnwindSafe(|| {
        if !anim.is_null() && anim.is_aligned() {
            // SAFETY: `anim` was allocated by `Box::into_raw` in `ravia_animated_image_decode`.
            unsafe {
                drop(Box::from_raw(anim));
            }
        }
    }));
}

/// Reads per-frame delay and dimensions for `frame_index` on a decoded [`RaviaAnimatedImage`].
///
/// # Safety
/// `anim` must be a valid decoded pointer and `out_info` must be writable.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ravia_animated_image_frame_info(
    anim: *const RaviaAnimatedImage,
    frame_index: u32,
    out_info: *mut RaviaAnimatedFrameInfo,
) -> RaviaStatus {
    ffi_guard(|| {
        if let Err(s) = check_ptr(anim).and_then(|()| check_mut_ptr(out_info)) {
            return s;
        }
        // SAFETY: Non-null `anim` pointer valid for the duration of this call.
        let anim_ref = unsafe { &*anim };
        let Some(info) = anim_ref.frame_info(frame_index as usize) else {
            return RaviaStatus::InvalidArgument;
        };
        // SAFETY: Non-null writable `out_info` pointer verified above.
        unsafe {
            *out_info = info;
        }
        RaviaStatus::Ok
    })
}

/// Stages or updates in-place frame `frame_index` of `anim` into `ctx` on the UI thread.
///
/// # Safety
/// Caller must hold exclusive UI-thread access to `ctx`, valid `anim`, and writable `out_handle`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ravia_animated_image_stage_frame(
    ctx: *mut RaviaContext,
    anim: *const RaviaAnimatedImage,
    frame_index: u32,
    existing_handle: RaviaImageHandle,
    out_handle: *mut RaviaImageHandle,
) -> RaviaStatus {
    ffi_guard(|| {
        if let Err(s) = check_mut_ptr(ctx)
            .and_then(|()| check_ptr(anim))
            .and_then(|()| check_mut_ptr(out_handle))
        {
            return s;
        }
        // SAFETY: Exclusive UI-thread access to `ctx` and shared read of `anim` upheld by caller.
        let ctx_ref = unsafe { &mut *ctx };
        let anim_ref = unsafe { &*anim };
        let Some(frame) = anim_ref.frames.get(frame_index as usize) else {
            return RaviaStatus::InvalidArgument;
        };

        if existing_handle.is_valid() {
            if let Err(err) = ctx_ref.image_store_mut().update_rgba8(
                existing_handle,
                &frame.rgba8,
                anim_ref.decoded_width,
                anim_ref.decoded_height,
            ) {
                return err;
            }
            // SAFETY: Non-null writable `out_handle` pointer verified above.
            unsafe {
                *out_handle = existing_handle;
            }
            return RaviaStatus::Ok;
        }

        let handle = ctx_ref
            .image_store_mut()
            .stage_standalone(RaviaDecodedImage {
                natural_width: anim_ref.natural_width,
                natural_height: anim_ref.natural_height,
                decoded_width: anim_ref.decoded_width,
                decoded_height: anim_ref.decoded_height,
                rgba8: frame.rgba8.clone(),
            });
        // SAFETY: Non-null writable `out_handle` pointer verified above.
        unsafe {
            *out_handle = handle;
        }
        RaviaStatus::Ok
    })
}

/// Queues an in-place straight-alpha `RGBA8` update for an existing standalone `RaviaImageHandle`.
///
/// # Safety
/// Caller must hold exclusive UI-thread access to `ctx` and `rgba_ptr[..rgba_len]` must be readable.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ravia_image_update_rgba8(
    ctx: *mut RaviaContext,
    handle: RaviaImageHandle,
    rgba_ptr: *const u8,
    rgba_len: usize,
    width: u32,
    height: u32,
) -> RaviaStatus {
    ffi_guard(|| {
        if let Err(s) = check_mut_ptr(ctx) {
            return s;
        }
        if rgba_ptr.is_null() {
            return RaviaStatus::NullPointer;
        }
        // SAFETY: Exclusive UI-thread `ctx` and valid `rgba_ptr[..rgba_len]` upheld by caller.
        let ctx_ref = unsafe { &mut *ctx };
        let rgba = unsafe { std::slice::from_raw_parts(rgba_ptr, rgba_len) };
        match ctx_ref
            .image_store_mut()
            .update_rgba8(handle, rgba, width, height)
        {
            Ok(()) => RaviaStatus::Ok,
            Err(status) => status,
        }
    })
}

/// Parses a `KTX2` or `DDS` (`BC7` / `ASTC`) payload off-thread.
///
/// Stage via [`ravia_image_stage_compressed`] or free via [`ravia_image_compressed_free`].
///
/// # Safety
/// `bytes_ptr[..bytes_len]` must be readable; `out_decoded` and `out_info` must be writable.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ravia_image_decode_compressed(
    bytes_ptr: *const u8,
    bytes_len: usize,
    out_decoded: *mut *mut DecodedCompressedImage,
    out_info: *mut RaviaCompressedImageInfo,
) -> RaviaStatus {
    ffi_guard(|| {
        if bytes_ptr.is_null() {
            return RaviaStatus::NullPointer;
        }
        if let Err(s) = check_mut_ptr(out_decoded).and_then(|()| check_mut_ptr(out_info)) {
            return s;
        }
        if bytes_len == 0 {
            return RaviaStatus::ImageDecodeFailed;
        }
        // SAFETY: Non-null `bytes_ptr` with `bytes_len` readable bytes upheld by caller.
        let encoded = unsafe { std::slice::from_raw_parts(bytes_ptr, bytes_len) };
        match decode_compressed_texture(encoded) {
            Ok(decoded) => {
                let info = decoded.info();
                let raw = Box::into_raw(Box::new(decoded));
                // SAFETY: Non-null writable output pointers verified above.
                unsafe {
                    *out_decoded = raw;
                    *out_info = info;
                }
                RaviaStatus::Ok
            }
            Err(status) => {
                // SAFETY: Non-null writable output pointer verified above.
                unsafe {
                    *out_decoded = std::ptr::null_mut();
                }
                status
            }
        }
    })
}

/// Frees an unstaged [`DecodedCompressedImage`] returned by [`ravia_image_decode_compressed`].
///
/// # Safety
/// `decoded` must be null or an unstaged pointer returned by [`ravia_image_decode_compressed`].
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ravia_image_compressed_free(decoded: *mut DecodedCompressedImage) {
    let _ = catch_unwind(AssertUnwindSafe(|| {
        if !decoded.is_null() && decoded.is_aligned() {
            // SAFETY: `decoded` was allocated by `Box::into_raw` in `ravia_image_decode_compressed`.
            unsafe {
                drop(Box::from_raw(decoded));
            }
        }
    }));
}

/// Transfers ownership of a [`DecodedCompressedImage`] into `ctx` on the UI thread.
///
/// Consumes `decoded` unconditionally for direct Tier-2 compressed GPU upload (`BC7` / `ASTC`).
///
/// # Safety
/// Caller must hold exclusive UI-thread access to `ctx`, owned `decoded`, and writable `out_handle`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ravia_image_stage_compressed(
    ctx: *mut RaviaContext,
    decoded: *mut DecodedCompressedImage,
    out_handle: *mut RaviaImageHandle,
) -> RaviaStatus {
    ffi_guard(|| {
        if let Err(s) = check_mut_ptr(decoded) {
            return s;
        }
        // SAFETY: Non-null, aligned owned `decoded` pointer from `ravia_image_decode_compressed`;
        // materialize immediately so `decoded` is unconditionally consumed even if `ctx`/`out_handle` fail.
        let boxed = unsafe { Box::from_raw(decoded) };
        if let Err(s) = check_mut_ptr(ctx).and_then(|()| check_mut_ptr(out_handle)) {
            return s;
        }
        // SAFETY: Exclusive UI-thread `ctx` verified non-null and aligned above.
        let ctx_ref = unsafe { &mut *ctx };
        let handle = ctx_ref.image_store_mut().stage_compressed(*boxed);
        // SAFETY: Non-null aligned writable `out_handle` pointer verified above.
        unsafe {
            *out_handle = handle;
        }
        RaviaStatus::Ok
    })
}

/// Drains permanently failed GPU image handles from `ctx` into `out_handles`.
///
/// Writes the number of drained handles (at most `capacity`) into `out_count`.
///
/// # Safety
/// Caller must hold exclusive UI-thread access to `ctx`, writable `out_count`, and `out_handles`
/// with space for `capacity` elements when `capacity > 0`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ravia_context_drain_failed_images(
    ctx: *mut RaviaContext,
    out_handles: *mut RaviaImageHandle,
    capacity: usize,
    out_count: *mut usize,
) -> RaviaStatus {
    ffi_guard(|| {
        if let Err(s) = check_mut_ptr(ctx).and_then(|()| check_mut_ptr(out_count)) {
            return s;
        }
        if capacity > 0 {
            if let Err(s) = check_mut_ptr(out_handles) {
                return s;
            }
        }
        // SAFETY: Exclusive UI-thread `ctx` verified non-null and aligned above.
        let ctx_ref = unsafe { &mut *ctx };
        let drained = if capacity == 0 {
            0
        } else {
            // SAFETY: Non-null aligned `out_handles` with `capacity` writable elements upheld by caller.
            let dst = unsafe { std::slice::from_raw_parts_mut(out_handles, capacity) };
            ctx_ref.image_store_mut().drain_failed(dst)
        };
        // SAFETY: Non-null aligned writable `out_count` verified above.
        unsafe {
            *out_count = drained;
        }
        RaviaStatus::Ok
    })
}

/// Queries the GPU compressed texture feature bitmask (`bit 0 = BC7`, `bit 1 = ASTC`).
///
/// # Safety
/// `renderer_ptr` must point to a live `RaviaSurface` (`is_surface != 0`) or `RaviaHeadless` (`0`),
/// and `out_mask` must be writable.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ravia_gpu_supported_compressed_formats(
    renderer_ptr: *const std::ffi::c_void,
    is_surface: u32,
    out_mask: *mut u32,
) -> RaviaStatus {
    ffi_guard(|| {
        if let Err(s) = check_mut_ptr(out_mask) {
            return s;
        }
        let mask = if is_surface != 0 {
            let surface_ptr = renderer_ptr.cast::<RaviaSurface>();
            if let Err(s) = check_ptr(surface_ptr) {
                return s;
            }
            // SAFETY: Caller guarantees `renderer_ptr` points to a valid `RaviaSurface` when `is_surface != 0`.
            let surface = unsafe { &*surface_ptr };
            surface.supported_compressed_format_mask()
        } else {
            let headless_ptr = renderer_ptr.cast::<RaviaHeadless>();
            if let Err(s) = check_ptr(headless_ptr) {
                return s;
            }
            // SAFETY: Caller guarantees `renderer_ptr` points to a valid `RaviaHeadless` when `is_surface == 0`.
            let headless = unsafe { &*headless_ptr };
            headless.supported_compressed_format_mask()
        };
        // SAFETY: Non-null aligned writable `out_mask` pointer verified above.
        unsafe {
            *out_mask = mask;
        }
        RaviaStatus::Ok
    })
}
