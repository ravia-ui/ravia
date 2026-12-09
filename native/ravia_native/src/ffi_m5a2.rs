//! Panic-safe `extern "C"` FFI entrypoints for `M5a.2`:
//! - Shared-device headless renderer creation & resize (`ravia_headless_create_from_surface`, `ravia_headless_resize`)
//! - Raw RGBA8 image staging (`ravia_image_stage_rgba8`)
//! - Pure-Rust SVG rasterization & custom-font mirror clear (`ravia_svg_rasterize`, `ravia_svg_clear_custom_fonts`)
//! - Native unmanaged PNG / JPEG encoding & free (`ravia_encode_png`, `ravia_encode_jpeg`, `ravia_encoded_bytes_free`)

use std::panic::AssertUnwindSafe;

use crate::abi::{ffi_catch, RaviaDecodedImageInfo, RaviaImageHandle, RaviaStatus};
use crate::gpu::{RaviaHeadless, RaviaSurface};
use crate::image_decode::{decode_image_fit, RaviaDecodedImage};
use crate::image_encode::{encode_jpeg_rgba8, encode_png_rgba8, RaviaEncodedBytes};
use crate::layout::RaviaContext;
use crate::svg_raster::{clear_svg_custom_fonts, rasterize_svg, rasterize_svg_fit};

#[inline]
fn is_non_null_aligned<T>(ptr: *const T) -> bool {
    !ptr.is_null() && ptr.is_aligned()
}

/// Creates a [`RaviaHeadless`] offscreen renderer sharing `surface`'s `wgpu::Device` and `wgpu::Queue`.
///
/// Reuses the live surface's `Arc`-backed GPU device and queue (zero second GPU device allocation)
/// with an isolated `SharedRenderer` and offscreen `Rgba8Unorm` target of size `width × height`.
///
/// # Safety
/// `surface` must be a valid live [`RaviaSurface`] handle and `out_headless` must be a valid,
/// aligned, non-null output pointer.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_create_from_surface(
    surface: *const RaviaSurface,
    width: u32,
    height: u32,
    out_headless: *mut *mut RaviaHeadless,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface) || !is_non_null_aligned(out_headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: `surface` verified non-null and aligned above; `clone_device_and_queue` only
        // clones `Arc`-backed `wgpu::Device` and `wgpu::Queue` handles without mutating `surface`.
        let (device, queue) = unsafe { (&*surface).clone_device_and_queue() };
        let headless = Box::new(RaviaHeadless::create_shared(device, queue, width, height)?);
        // SAFETY: `out_headless` verified non-null and aligned above.
        unsafe {
            *out_headless = Box::into_raw(headless);
        }
        Ok(())
    }))
}

/// Resizes an existing [`RaviaHeadless`] offscreen render target to `width × height` physical
/// pixels, preserving its `SharedRenderer` pipelines and caches.
///
/// # Safety
/// `headless` must be a valid live handle created by [`crate::ravia_headless_create`] or
/// [`ravia_headless_create_from_surface`].
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_resize(
    headless: *mut RaviaHeadless,
    width: u32,
    height: u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: `headless` verified non-null and aligned above.
        let headless_ref = unsafe { &mut *headless };
        headless_ref.resize(width, height)
    }))
}

/// Stages caller-supplied straight-alpha `RGBA8` pixels directly into `ctx`'s image staging store
/// and returns a generation-tagged [`RaviaImageHandle`] (zero disk or codec round-trip).
///
/// # Safety
/// `ctx` and `out_handle` must be valid, aligned, non-null pointers, and `rgba_ptr` must point to
/// `rgba_len` readable bytes equal to `width * height * 4`.
#[no_mangle]
pub unsafe extern "C" fn ravia_image_stage_rgba8(
    ctx: *mut RaviaContext,
    rgba_ptr: *const u8,
    rgba_len: usize,
    width: u32,
    height: u32,
    out_handle: *mut RaviaImageHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(ctx.cast_const())
            || rgba_ptr.is_null()
            || !is_non_null_aligned(out_handle.cast_const())
        {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null `rgba_ptr` with `rgba_len` readable bytes guaranteed by caller.
        let rgba = unsafe { std::slice::from_raw_parts(rgba_ptr, rgba_len) };
        // SAFETY: `ctx` verified non-null and aligned above.
        let ctx_ref = unsafe { &mut *ctx };
        let handle = ctx_ref
            .image_store_mut()
            .stage_raw_rgba8(rgba, width, height)?;
        // SAFETY: `out_handle` verified non-null and aligned above.
        unsafe {
            *out_handle = handle;
        }
        Ok(())
    }))
}

/// Statelessly rasterizes an SVG document into an owned unmanaged [`RaviaDecodedImage`] buffer
/// ready for [`crate::ravia_image_stage`] (or [`crate::ravia_image_decoded_free`]).
///
/// # Safety
/// `svg_ptr` must point to `svg_len` readable bytes, and `out_decoded` must be a valid, aligned,
/// non-null output pointer. `out_info` may be null or a valid aligned output pointer.
#[no_mangle]
pub unsafe extern "C" fn ravia_svg_rasterize(
    svg_ptr: *const u8,
    svg_len: usize,
    max_target_px: u32,
    out_decoded: *mut *mut RaviaDecodedImage,
    out_info: *mut RaviaDecodedImageInfo,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if svg_ptr.is_null() || !is_non_null_aligned(out_decoded.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        if !out_info.is_null() && !out_info.is_aligned() {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null `svg_ptr` with `svg_len` readable bytes guaranteed by caller.
        let svg_bytes = unsafe { std::slice::from_raw_parts(svg_ptr, svg_len) };
        let decoded = Box::new(rasterize_svg(svg_bytes, max_target_px)?);
        let info = decoded.info();
        // SAFETY: `out_decoded` (and optional `out_info`) verified non-null and aligned above.
        unsafe {
            *out_decoded = Box::into_raw(decoded);
            if !out_info.is_null() {
                *out_info = info;
            }
        }
        Ok(())
    }))
}

/// Statelessly rasterizes an SVG document fitted inside asymmetric `(target_w, target_h)` bounds
/// while preserving `viewBox` aspect ratio.
///
/// # Safety
/// `svg_ptr` must point to `svg_len` readable bytes, and `out_decoded` must be a valid, aligned,
/// non-null output pointer. `out_info` may be null or a valid aligned output pointer.
#[no_mangle]
pub unsafe extern "C" fn ravia_svg_rasterize_fit(
    svg_ptr: *const u8,
    svg_len: usize,
    target_w: u32,
    target_h: u32,
    out_decoded: *mut *mut RaviaDecodedImage,
    out_info: *mut RaviaDecodedImageInfo,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if svg_ptr.is_null() || !is_non_null_aligned(out_decoded.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        if !out_info.is_null() && !out_info.is_aligned() {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null `svg_ptr` with `svg_len` readable bytes guaranteed by caller.
        let svg_bytes = unsafe { std::slice::from_raw_parts(svg_ptr, svg_len) };
        let decoded = Box::new(rasterize_svg_fit(svg_bytes, target_w, target_h)?);
        let info = decoded.info();
        // SAFETY: `out_decoded` (and optional `out_info`) verified non-null and aligned above.
        unsafe {
            *out_decoded = Box::into_raw(decoded);
            if !out_info.is_null() {
                *out_info = info;
            }
        }
        Ok(())
    }))
}

/// Clears the global `usvg::fontdb` custom-font mirror on collectible-ALC unload resyncs.
///
/// # Safety
/// Thread-safe; takes no pointers.
#[no_mangle]
pub extern "C" fn ravia_svg_clear_custom_fonts() -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        clear_svg_custom_fonts();
        Ok(())
    }))
}

/// Encodes straight-alpha `RGBA8` pixels into an unmanaged PNG byte buffer freed via
/// [`ravia_encoded_bytes_free`].
///
/// # Safety
/// `rgba_ptr` must point to `rgba_len` readable bytes (`width * height * 4`), and `out_bytes` must
/// be a valid, aligned, non-null output pointer.
#[no_mangle]
pub unsafe extern "C" fn ravia_encode_png(
    rgba_ptr: *const u8,
    rgba_len: usize,
    width: u32,
    height: u32,
    out_bytes: *mut RaviaEncodedBytes,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if rgba_ptr.is_null() || !is_non_null_aligned(out_bytes.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null `rgba_ptr` with `rgba_len` readable bytes guaranteed by caller.
        let rgba = unsafe { std::slice::from_raw_parts(rgba_ptr, rgba_len) };
        let encoded = encode_png_rgba8(rgba, width, height)?;
        // SAFETY: `out_bytes` verified non-null and aligned above.
        unsafe {
            *out_bytes = RaviaEncodedBytes::from_vec(encoded);
        }
        Ok(())
    }))
}

/// Encodes straight-alpha `RGBA8` pixels into an unmanaged baseline JPEG byte buffer at
/// `quality` (`1..=100`), freed via [`ravia_encoded_bytes_free`].
///
/// # Safety
/// `rgba_ptr` must point to `rgba_len` readable bytes (`width * height * 4`), and `out_bytes` must
/// be a valid, aligned, non-null output pointer.
#[no_mangle]
pub unsafe extern "C" fn ravia_encode_jpeg(
    rgba_ptr: *const u8,
    rgba_len: usize,
    width: u32,
    height: u32,
    quality: u8,
    out_bytes: *mut RaviaEncodedBytes,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if rgba_ptr.is_null() || !is_non_null_aligned(out_bytes.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null `rgba_ptr` with `rgba_len` readable bytes guaranteed by caller.
        let rgba = unsafe { std::slice::from_raw_parts(rgba_ptr, rgba_len) };
        let encoded = encode_jpeg_rgba8(rgba, width, height, quality)?;
        // SAFETY: `out_bytes` verified non-null and aligned above.
        unsafe {
            *out_bytes = RaviaEncodedBytes::from_vec(encoded);
        }
        Ok(())
    }))
}

/// Statelessly decodes compressed image bytes with optional physical pixel ceilings.
///
/// Supports `PNG`, `JPEG`, `WebP`, and `SVG` payloads, enforcing `(max_width_px, max_height_px,
/// max_edge_px)` (`0` = unconstrained on that axis) without ever upscaling raster images.
///
/// # Safety
/// `encoded_ptr` must point to `encoded_len` readable bytes, and `out_decoded` must be a valid,
/// aligned, non-null output pointer. `out_info` may be null or a valid aligned output pointer.
#[no_mangle]
pub unsafe extern "C" fn ravia_image_decode_fit(
    encoded_ptr: *const u8,
    encoded_len: usize,
    max_width_px: u32,
    max_height_px: u32,
    max_edge_px: u32,
    decoder_mode: u32,
    out_decoded: *mut *mut RaviaDecodedImage,
    out_info: *mut RaviaDecodedImageInfo,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if encoded_ptr.is_null() || !is_non_null_aligned(out_decoded.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        if !out_info.is_null() && !out_info.is_aligned() {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null `encoded_ptr` with `encoded_len` readable bytes guaranteed by caller.
        let encoded = unsafe { std::slice::from_raw_parts(encoded_ptr, encoded_len) };
        let decoded = Box::new(decode_image_fit(
            encoded,
            max_width_px,
            max_height_px,
            max_edge_px,
            decoder_mode,
        )?);
        let info = decoded.info();
        // SAFETY: `out_decoded` (and optional `out_info`) verified non-null and aligned above.
        unsafe {
            *out_decoded = Box::into_raw(decoded);
            if !out_info.is_null() {
                *out_info = info;
            }
        }
        Ok(())
    }))
}

/// Frees an unmanaged [`RaviaEncodedBytes`] buffer returned by [`ravia_encode_png`] or
/// [`ravia_encode_jpeg`].
///
/// # Safety
/// `bytes` must have been produced by [`ravia_encode_png`] or [`ravia_encode_jpeg`] (or zeroed)
/// and must not be freed more than once.
#[no_mangle]
pub unsafe extern "C" fn ravia_encoded_bytes_free(bytes: RaviaEncodedBytes) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        // SAFETY: Caller upholds single-free ownership contract.
        unsafe {
            RaviaEncodedBytes::free(bytes);
        }
        Ok(())
    }))
}
