//! `ravia_native` — Thin deterministic Rust GPU (`wgpu`), Flexbox (`taffy`), and glyph-atlas
//! (`cosmic-text` + `etagere`) core exposed to C# 15 `NativeAOT` over a panic-safe C ABI.

pub mod abi;
pub mod abi_m13;
pub mod abi_m14;
pub mod abi_m4b;
pub mod abi_m5a;
pub mod abi_m5a2;
pub mod abi_m5b1;
pub mod abi_m6c;
pub mod abi_m7a;
mod abi_validate;
pub mod abi_video;
pub mod abi_viewport;
pub mod abi_visual;
pub mod atlas;
pub mod atlas_bidi;
mod atlas_bidi_query;
mod atlas_caret;
pub mod atlas_color;
mod atlas_ellipsis;
pub mod atlas_fonts;
mod atlas_multiline;
pub mod atlas_rich;
mod atlas_rich_query;
pub mod ffi_capture;
mod ffi_m5a;
pub mod ffi_m5a2;
mod ffi_m7a;
pub mod ffi_m8b;
pub mod ffi_software;
mod ffi_text;
#[cfg(feature = "three")]
mod ffi_three;
mod ffi_video;
mod ffi_viewport;
mod ffi_viewport_compute;
mod ffi_viewport_external;
mod ffi_viewport_producer;
pub mod gpu;
pub mod icon_atlas;
pub mod icon_paths;
pub mod image_animated;
pub mod image_cache;
pub mod image_compressed;
pub mod image_decode;
#[cfg(target_vendor = "apple")]
pub mod image_decode_apple;
pub mod image_encode;
pub mod layout;
mod layout_cache;
pub mod layout_direction;
mod native_heap;
pub mod overlay;
pub mod paint_common;
#[cfg(any(
    all(
        feature = "software-renderer",
        not(any(target_os = "ios", target_os = "android"))
    ),
    feature = "mobile-software-renderer"
))]
pub mod software;
pub mod svg_raster;
pub mod system_font_fallback;
#[cfg(target_os = "android")]
mod system_font_fallback_android;
#[cfg(target_vendor = "apple")]
mod system_font_fallback_apple;
mod system_fonts;

#[cfg(test)]
mod tests;
#[cfg(test)]
mod tests_font_fallback;
#[cfg(test)]
mod tests_motion;
#[cfg(all(
    test,
    any(
        all(
            feature = "software-renderer",
            not(any(target_os = "ios", target_os = "android"))
        ),
        feature = "mobile-software-renderer"
    )
))]
mod tests_software;
#[cfg(all(
    test,
    any(
        all(
            feature = "software-renderer",
            not(any(target_os = "ios", target_os = "android"))
        ),
        feature = "mobile-software-renderer"
    )
))]
mod tests_software_w7b;

#[cfg(test)]
mod tests_gpu_alloc;
#[cfg(test)]
mod tests_m13;
#[cfg(test)]
mod tests_m13_gpu;
#[cfg(test)]
mod tests_m14;
#[cfg(test)]
mod tests_m4b;
#[cfg(test)]
mod tests_m5a;
#[cfg(test)]
mod tests_m5a2;
#[cfg(test)]
mod tests_m5b1;
#[cfg(test)]
mod tests_m6c;
#[cfg(test)]
mod tests_m7a2;
#[cfg(test)]
mod tests_m8b;
#[cfg(test)]
mod tests_video;
#[cfg(test)]
mod tests_viewport;
#[cfg(test)]
mod tests_viewport_external;
#[cfg(test)]
mod tests_viewport_msaa;
#[cfg(test)]
mod tests_viewport_producer;

use std::panic::AssertUnwindSafe;

use crate::abi::{
    ffi_catch, validate_frame_packet, FramePacket, RaviaDecodedImageInfo, RaviaImageCacheStats,
    RaviaImageHandle, RaviaRenderStats, RaviaStatus, RaviaSurfaceDesc, ThemePalette,
};
use crate::gpu::{RaviaHeadless, RaviaSurface};
use crate::image_decode::{decode_image, RaviaDecodedImage};
use crate::layout::RaviaContext;
pub use ffi_capture::ravia_surface_capture_rgba8;

#[inline]
fn is_non_null_aligned<T>(ptr: *const T) -> bool {
    !ptr.is_null() && ptr.is_aligned()
}

#[inline]
fn is_null_or_aligned<T>(ptr: *const T) -> bool {
    ptr.is_null() || ptr.is_aligned()
}

/// Creates a new reusable layout and typography context.
///
/// # Safety
/// `out_ctx` must be a valid, aligned, non-null pointer to receive the opaque handle.
#[no_mangle]
pub unsafe extern "C" fn ravia_context_create(out_ctx: *mut *mut RaviaContext) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(out_ctx.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        let ctx = Box::new(RaviaContext::new());
        // SAFETY: `out_ctx` was verified non-null and aligned; caller owns returned handle.
        unsafe {
            *out_ctx = Box::into_raw(ctx);
        }
        Ok(())
    }))
}

/// Destroys a context previously created by [`ravia_context_create`].
///
/// # Safety
/// `ctx` must be null or a valid pointer previously returned by [`ravia_context_create`] and not yet destroyed.
#[no_mangle]
pub unsafe extern "C" fn ravia_context_destroy(ctx: *mut RaviaContext) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_null_or_aligned(ctx.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        if !ctx.is_null() {
            // SAFETY: Caller passes exclusive ownership of a live, aligned `RaviaContext` handle.
            unsafe {
                drop(Box::from_raw(ctx));
            }
        }
        Ok(())
    }))
}

/// Computes Flexbox layout for `packet` and writes global logical `LayoutBox` bounds back to `FrameArena`.
///
/// # Safety
/// `ctx` must be a valid handle from [`ravia_context_create`], and `packet` must point to a valid
/// [`FramePacket`] whose arena buffers stay alive for this call.
#[no_mangle]
pub unsafe extern "C" fn ravia_layout_compute(
    ctx: *mut RaviaContext,
    packet: *const FramePacket,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(ctx.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: `ctx` is non-null, aligned, and owned by the caller on this thread.
        let ctx_ref = unsafe { &mut *ctx };
        // SAFETY: Validation verifies pointers, alignment, tree acyclicity, and UTF-8 bounds.
        let mut validated = unsafe { validate_frame_packet(packet)? };
        ctx_ref.compute_layout(&mut validated)
    }))
}

/// Queries the cumulative number of full `taffy` layout solves executed on `ctx`.
///
/// # Safety
/// `ctx` must be a valid handle from [`ravia_context_create`], and `out_count` must be non-null and aligned.
#[no_mangle]
pub unsafe extern "C" fn ravia_context_get_layout_solve_count(
    ctx: *const RaviaContext,
    out_count: *mut u64,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(ctx) || !is_non_null_aligned(out_count.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: `ctx` and `out_count` were verified non-null and aligned above.
        unsafe {
            *out_count = (*ctx).layout_solve_count();
        }
        Ok(())
    }))
}

/// Creates a live GPU swapchain surface bound to an OS layer handle (`CAMetalLayer*` on macOS).
///
/// # Safety
/// `desc` and `out_surface` must be non-null; `desc.native_handle_primary` must outlive the surface.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_create(
    desc: *const RaviaSurfaceDesc,
    out_surface: *mut *mut RaviaSurface,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(desc) || !is_non_null_aligned(out_surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Both pointers checked non-null and aligned above.
        let desc_ref = unsafe { &*desc };
        // SAFETY: Caller guarantees OS layer handle validity for surface lifetime.
        let surface = unsafe { RaviaSurface::create(desc_ref)? };
        // SAFETY: `out_surface` is non-null and aligned.
        unsafe {
            *out_surface = Box::into_raw(Box::new(surface));
        }
        Ok(())
    }))
}

/// Resizes an existing GPU swapchain surface.
///
/// # Safety
/// `surface` must be a valid handle created by [`ravia_surface_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_resize(
    surface: *mut RaviaSurface,
    physical_width: u32,
    physical_height: u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: `surface` is non-null, aligned, and live.
        let surf = unsafe { &mut *surface };
        surf.resize(physical_width, physical_height)
    }))
}

/// Switches a live surface's present mode (`0` = `Fifo`, `1` = `Immediate`).
///
/// # Safety
/// `surface` must be a valid handle created by [`ravia_surface_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_set_present_mode(
    surface: *mut RaviaSurface,
    present_mode: u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: `surface` is non-null, aligned, and live.
        let surf = unsafe { &mut *surface };
        surf.set_present_mode(present_mode);
        Ok(())
    }))
}

/// Updates the GPU `ThemePalette` uniform buffer on a live surface in O(1).
///
/// # Safety
/// `surface` and `palette` must be valid non-null pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_set_theme(
    surface: *mut RaviaSurface,
    palette: *const ThemePalette,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) || !is_non_null_aligned(palette) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Both pointers verified non-null and aligned.
        let surf = unsafe { &mut *surface };
        // SAFETY: `palette` verified non-null and aligned.
        let pal = unsafe { &*palette };
        surf.set_theme(pal);
        Ok(())
    }))
}

/// Runs Flexbox layout, writes back `LayoutBox` bounds, and presents a single-pass GPU frame.
///
/// # Safety
/// `surface`, `ctx`, and `packet` must be valid non-null handles; `out_stats` may be null.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_render_frame(
    surface: *mut RaviaSurface,
    ctx: *mut RaviaContext,
    packet: *const FramePacket,
    out_stats: *mut RaviaRenderStats,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const())
            || !is_non_null_aligned(ctx.cast_const())
            || !is_null_or_aligned(out_stats.cast_const())
        {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Pointers verified non-null and aligned.
        let surf = unsafe { &mut *surface };
        // SAFETY: `ctx` verified non-null and aligned.
        let ctx_ref = unsafe { &mut *ctx };
        // SAFETY: Packet validation enforces pointer, alignment, tree, and UTF-8 invariants.
        let mut validated = unsafe { validate_frame_packet(packet)? };
        let stats = surf.render_frame(ctx_ref, &mut validated)?;
        if !out_stats.is_null() {
            // SAFETY: `out_stats` verified non-null and aligned.
            unsafe {
                *out_stats = stats;
            }
        }
        Ok(())
    }))
}

/// Re-renders cached instances on a live surface with the active `ThemePalette` UBO (zero relayout).
///
/// # Safety
/// `surface` must be a valid non-null handle; `out_stats` may be null.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_redraw_cached(
    surface: *mut RaviaSurface,
    out_stats: *mut RaviaRenderStats,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) || !is_null_or_aligned(out_stats.cast_const())
        {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: `surface` verified non-null and aligned.
        let surf = unsafe { &mut *surface };
        let stats = surf.redraw_cached()?;
        if !out_stats.is_null() {
            // SAFETY: `out_stats` verified non-null and aligned.
            unsafe {
                *out_stats = stats;
            }
        }
        Ok(())
    }))
}

/// Destroys a surface previously created by [`ravia_surface_create`].
///
/// # Safety
/// `surface` must be null or a live handle previously created by [`ravia_surface_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_destroy(surface: *mut RaviaSurface) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_null_or_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        if !surface.is_null() {
            // SAFETY: Caller transfers exclusive ownership of a live, aligned handle.
            unsafe {
                drop(Box::from_raw(surface));
            }
        }
        Ok(())
    }))
}

/// Creates a deterministic offscreen `Rgba8Unorm` GPU renderer.
///
/// # Safety
/// `out_headless` must be a valid non-null pointer.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_create(
    width: u32,
    height: u32,
    out_headless: *mut *mut RaviaHeadless,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(out_headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        let headless = RaviaHeadless::create(width, height)?;
        // SAFETY: `out_headless` verified non-null and aligned.
        unsafe {
            *out_headless = Box::into_raw(Box::new(headless));
        }
        Ok(())
    }))
}

/// Renders a frame to the offscreen `Rgba8Unorm` target and optionally copies pixels into `out_rgba`.
///
/// # Safety
/// `headless`, `ctx`, and `packet` must be valid non-null pointers. If `out_rgba` is non-null, it
/// must point to at least `out_rgba_len` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_render_rgba8(
    headless: *mut RaviaHeadless,
    ctx: *mut RaviaContext,
    packet: *const FramePacket,
    palette: *const ThemePalette,
    out_rgba: *mut u8,
    out_rgba_len: u32,
    out_stats: *mut RaviaRenderStats,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const())
            || !is_non_null_aligned(ctx.cast_const())
            || !is_null_or_aligned(palette)
            || !is_null_or_aligned(out_stats.cast_const())
        {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Pointers verified non-null and aligned.
        let renderer = unsafe { &mut *headless };
        // SAFETY: `ctx` verified non-null and aligned.
        let ctx_ref = unsafe { &mut *ctx };
        // SAFETY: `validate_frame_packet` validates all pointers, bounds, and UTF-8 before mutating GPU state.
        let mut validated = unsafe { validate_frame_packet(packet)? };
        let dst = if out_rgba.is_null() {
            None
        } else {
            // SAFETY: Non-null `out_rgba` with caller-supplied capacity `out_rgba_len`.
            Some(unsafe { std::slice::from_raw_parts_mut(out_rgba, out_rgba_len as usize) })
        };
        renderer.validate_readback_len(dst.as_deref())?;
        if !palette.is_null() {
            // SAFETY: `palette` verified non-null and aligned.
            renderer.set_theme(unsafe { &*palette });
        }
        let stats = renderer.render_rgba8(ctx_ref, &mut validated, dst)?;
        if !out_stats.is_null() {
            // SAFETY: `out_stats` verified non-null and aligned.
            unsafe {
                *out_stats = stats;
            }
        }
        Ok(())
    }))
}

/// Updates the headless renderer's `ThemePalette` UBO in O(1), re-renders cached instances with
/// zero relayout, and optionally copies `Rgba8Unorm` pixels into `out_rgba`.
///
/// # Safety
/// `headless` and `palette` must be valid non-null pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_set_theme_and_redraw_rgba8(
    headless: *mut RaviaHeadless,
    palette: *const ThemePalette,
    out_rgba: *mut u8,
    out_rgba_len: u32,
    out_stats: *mut RaviaRenderStats,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const())
            || !is_non_null_aligned(palette)
            || !is_null_or_aligned(out_stats.cast_const())
        {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Pointers verified non-null and aligned.
        let renderer = unsafe { &mut *headless };
        // SAFETY: `palette` verified non-null and aligned.
        let pal = unsafe { &*palette };
        let dst = if out_rgba.is_null() {
            None
        } else {
            // SAFETY: Non-null `out_rgba` with caller-supplied capacity `out_rgba_len`.
            Some(unsafe { std::slice::from_raw_parts_mut(out_rgba, out_rgba_len as usize) })
        };
        let stats = renderer.set_theme_and_redraw_rgba8(pal, dst)?;
        if !out_stats.is_null() {
            // SAFETY: `out_stats` verified non-null and aligned.
            unsafe {
                *out_stats = stats;
            }
        }
        Ok(())
    }))
}

/// Measures the logical X offset (in points) for a caret positioned at `byte_index` inside
/// single-line UTF-8 text shaped at `font_size * dpi_scale`.
///
/// # Safety
/// `ctx` and `out_caret_x` must be valid, aligned, non-null pointers. When `utf8_len > 0`,
/// `utf8_ptr` must point to `utf8_len` readable UTF-8 bytes.
#[no_mangle]
pub unsafe extern "C" fn ravia_text_measure_caret_x(
    ctx: *mut RaviaContext,
    utf8_ptr: *const u8,
    utf8_len: u32,
    byte_index: u32,
    font_size: f32,
    line_height: f32,
    font_weight: u16,
    dpi_scale: f32,
    out_caret_x: *mut f32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(ctx.cast_const()) || !is_non_null_aligned(out_caret_x.cast_const())
        {
            return Err(RaviaStatus::NullPointer);
        }
        if !dpi_scale.is_finite() || dpi_scale <= 0.0 {
            return Err(RaviaStatus::InvalidArgument);
        }
        let text = if utf8_len == 0 {
            ""
        } else {
            if utf8_ptr.is_null() {
                return Err(RaviaStatus::NullPointer);
            }
            // SAFETY: Non-null `utf8_ptr` and caller guarantees `utf8_len` readable bytes.
            let bytes = unsafe { std::slice::from_raw_parts(utf8_ptr, utf8_len as usize) };
            std::str::from_utf8(bytes).map_err(|_| RaviaStatus::InvalidUtf8)?
        };
        // SAFETY: `ctx` verified non-null and aligned above.
        let ctx_ref = unsafe { &mut *ctx };
        let x = ctx_ref.atlas_mut().measure_caret_x(
            text,
            byte_index as usize,
            font_size,
            line_height,
            font_weight,
            dpi_scale,
        );
        // SAFETY: `out_caret_x` verified non-null and aligned above.
        unsafe {
            *out_caret_x = x;
        }
        Ok(())
    }))
}

/// Hit-tests a logical X coordinate (in points) inside single-line UTF-8 text shaped at
/// `font_size * dpi_scale`, returning the nearest valid UTF-8 scalar boundary byte index.
///
/// # Safety
/// `ctx` and `out_byte_index` must be valid, aligned, non-null pointers. When `utf8_len > 0`,
/// `utf8_ptr` must point to `utf8_len` readable UTF-8 bytes.
#[no_mangle]
pub unsafe extern "C" fn ravia_text_hit_test_x(
    ctx: *mut RaviaContext,
    utf8_ptr: *const u8,
    utf8_len: u32,
    logical_x: f32,
    font_size: f32,
    line_height: f32,
    font_weight: u16,
    dpi_scale: f32,
    out_byte_index: *mut u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(ctx.cast_const())
            || !is_non_null_aligned(out_byte_index.cast_const())
        {
            return Err(RaviaStatus::NullPointer);
        }
        if !dpi_scale.is_finite() || dpi_scale <= 0.0 {
            return Err(RaviaStatus::InvalidArgument);
        }
        let text = if utf8_len == 0 {
            ""
        } else {
            if utf8_ptr.is_null() {
                return Err(RaviaStatus::NullPointer);
            }
            // SAFETY: Non-null `utf8_ptr` and caller guarantees `utf8_len` readable bytes.
            let bytes = unsafe { std::slice::from_raw_parts(utf8_ptr, utf8_len as usize) };
            std::str::from_utf8(bytes).map_err(|_| RaviaStatus::InvalidUtf8)?
        };
        // SAFETY: `ctx` verified non-null and aligned above.
        let ctx_ref = unsafe { &mut *ctx };
        let idx = ctx_ref.atlas_mut().hit_test_x(
            text,
            logical_x,
            font_size,
            line_height,
            font_weight,
            dpi_scale,
        );
        // SAFETY: `out_byte_index` verified non-null and aligned above.
        unsafe {
            *out_byte_index = idx as u32;
        }
        Ok(())
    }))
}

/// Destroys a headless renderer previously created by [`ravia_headless_create`].
///
/// # Safety
/// `headless` must be null or a live handle previously created by [`ravia_headless_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_destroy(headless: *mut RaviaHeadless) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_null_or_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        if !headless.is_null() {
            // SAFETY: Caller transfers exclusive ownership of a live, aligned handle.
            unsafe {
                drop(Box::from_raw(headless));
            }
        }
        Ok(())
    }))
}

/// Statelessly decodes compressed image bytes into an owned [`RaviaDecodedImage`].
///
/// Supports `PNG`, `JPEG`, `WebP`, and Apple `ImageIO` formats, downsampling to `max_target_px`
/// without upscaling. Touches zero `RaviaContext` state and is safe on background worker threads.
///
/// # Safety
/// `encoded_bytes` must point to `encoded_len` readable bytes; `out_decoded` must be non-null and
/// aligned; `out_info` may be null or aligned.
#[no_mangle]
pub unsafe extern "C" fn ravia_image_decode(
    encoded_bytes: *const u8,
    encoded_len: usize,
    max_target_px: u32,
    decoder_mode: u32,
    out_decoded: *mut *mut RaviaDecodedImage,
    out_info: *mut RaviaDecodedImageInfo,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if encoded_bytes.is_null()
            || !is_non_null_aligned(out_decoded.cast_const())
            || !is_null_or_aligned(out_info.cast_const())
        {
            return Err(RaviaStatus::NullPointer);
        }
        if encoded_len == 0 {
            return Err(RaviaStatus::ImageDecodeFailed);
        }
        // SAFETY: Non-null `encoded_bytes` with caller-guaranteed `encoded_len` readable bytes.
        let slice = unsafe { std::slice::from_raw_parts(encoded_bytes, encoded_len) };
        let decoded = decode_image(slice, max_target_px, decoder_mode)?;
        let info = decoded.info();
        // SAFETY: `out_decoded` verified non-null and aligned above.
        unsafe {
            *out_decoded = Box::into_raw(Box::new(decoded));
        }
        if !out_info.is_null() {
            // SAFETY: `out_info` verified non-null and aligned above.
            unsafe {
                *out_info = info;
            }
        }
        Ok(())
    }))
}

/// Frees an unstaged [`RaviaDecodedImage`] from an image decoder.
///
/// # Safety
/// `decoded` must be null or an unstaged pointer from [`ravia_image_decode`] or
/// `ravia_image_decode_fit`, with no remaining readers.
#[no_mangle]
pub unsafe extern "C" fn ravia_decoded_image_free(decoded: *mut RaviaDecodedImage) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_null_or_aligned(decoded.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        if !decoded.is_null() {
            // SAFETY: Caller transfers exclusive ownership of a live, unstaged decoded buffer.
            unsafe {
                drop(Box::from_raw(decoded));
            }
        }
        Ok(())
    }))
}

/// Transfers ownership of `decoded` into `ctx`'s UI-thread image staging store and returns a unique
/// generation-tagged [`RaviaImageHandle`]. Consumes `decoded` even if `ctx` validation fails.
///
/// # Safety
/// `ctx`, `decoded`, and `out_handle` must be valid, aligned, non-null pointers on the UI thread.
#[no_mangle]
pub unsafe extern "C" fn ravia_image_stage(
    ctx: *mut RaviaContext,
    decoded: *mut RaviaDecodedImage,
    out_handle: *mut RaviaImageHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(decoded.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Caller transfers exclusive ownership of `decoded`; materialize Box before any error return.
        let owned = unsafe { Box::from_raw(decoded) };
        if !is_non_null_aligned(ctx.cast_const()) || !is_non_null_aligned(out_handle.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: `ctx` verified non-null and aligned on the UI thread.
        let ctx_ref = unsafe { &mut *ctx };
        let handle = ctx_ref.image_store_mut().stage(*owned);
        // SAFETY: `out_handle` verified non-null and aligned.
        unsafe {
            *out_handle = handle;
        }
        Ok(())
    }))
}

/// Explicitly releases a staged or resident image handle on the UI thread.
///
/// # Safety
/// `ctx` must be a valid handle created by [`ravia_context_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_image_release(
    ctx: *mut RaviaContext,
    handle: RaviaImageHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(ctx.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: `ctx` verified non-null and aligned on the UI thread.
        let ctx_ref = unsafe { &mut *ctx };
        ctx_ref.image_store_mut().release(handle);
        Ok(())
    }))
}

/// Drains up to `capacity` GPU-evicted image handles into `out_handles` on the UI thread (0 B GC).
///
/// # Safety
/// `ctx` and `out_count` must be non-null and aligned; when `capacity > 0`, `out_handles` must
/// point to `capacity` writable [`RaviaImageHandle`] elements.
#[no_mangle]
pub unsafe extern "C" fn ravia_context_drain_evicted_images(
    ctx: *mut RaviaContext,
    out_handles: *mut RaviaImageHandle,
    capacity: u32,
    out_count: *mut u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(ctx.cast_const()) || !is_non_null_aligned(out_count.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        if capacity > 0 && !is_non_null_aligned(out_handles.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: `ctx` verified non-null and aligned.
        let ctx_ref = unsafe { &mut *ctx };
        let drained = if capacity == 0 {
            0
        } else {
            // SAFETY: Non-null, aligned `out_handles` with caller-provided `capacity`.
            let dst = unsafe { std::slice::from_raw_parts_mut(out_handles, capacity as usize) };
            ctx_ref.image_store_mut().drain_evicted(dst)
        };
        // SAFETY: `out_count` verified non-null and aligned.
        unsafe {
            *out_count = drained as u32;
        }
        Ok(())
    }))
}

/// Configures the GPU image cache byte budget (`MaxImageCacheBytes`) on a live surface.
///
/// # Safety
/// `surface` must be a valid handle created by [`ravia_surface_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_set_image_cache_budget(
    surface: *mut RaviaSurface,
    max_bytes: u64,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: `surface` verified non-null and aligned.
        let surf = unsafe { &mut *surface };
        surf.set_image_cache_budget(max_bytes);
        Ok(())
    }))
}

/// Trims GPU image cache memory on a live surface (`aggressive != 0` drops all textures & resets atlas).
///
/// # Safety
/// `surface` and `ctx` must be valid non-null handles on the UI thread.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_trim_image_cache(
    surface: *mut RaviaSurface,
    ctx: *mut RaviaContext,
    aggressive: u8,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) || !is_non_null_aligned(ctx.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Both handles verified non-null and aligned.
        let surf = unsafe { &mut *surface };
        // SAFETY: `ctx` verified non-null and aligned.
        let ctx_ref = unsafe { &mut *ctx };
        surf.trim_image_cache(ctx_ref, aggressive != 0);
        Ok(())
    }))
}

/// Queries GPU image cache telemetry on a live surface.
///
/// # Safety
/// `surface` and `out_stats` must be valid, aligned, non-null pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_get_image_cache_stats(
    surface: *mut RaviaSurface,
    out_stats: *mut RaviaImageCacheStats,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const())
            || !is_non_null_aligned(out_stats.cast_const())
        {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: `surface` verified non-null and aligned.
        let surf = unsafe { &*surface };
        let stats = surf.image_cache_stats();
        // SAFETY: `out_stats` verified non-null and aligned.
        unsafe {
            *out_stats = stats;
        }
        Ok(())
    }))
}

/// Configures the GPU image cache byte budget (`MaxImageCacheBytes`) on a headless renderer.
///
/// # Safety
/// `headless` must be a valid handle created by [`ravia_headless_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_set_image_cache_budget(
    headless: *mut RaviaHeadless,
    max_bytes: u64,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: `headless` verified non-null and aligned.
        let renderer = unsafe { &mut *headless };
        renderer.set_image_cache_budget(max_bytes);
        Ok(())
    }))
}

/// Trims GPU image cache memory on a headless renderer (`aggressive != 0` drops all textures & resets atlas).
///
/// # Safety
/// `headless` and `ctx` must be valid non-null handles on the UI thread.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_trim_image_cache(
    headless: *mut RaviaHeadless,
    ctx: *mut RaviaContext,
    aggressive: u8,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) || !is_non_null_aligned(ctx.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Both handles verified non-null and aligned.
        let renderer = unsafe { &mut *headless };
        // SAFETY: `ctx` verified non-null and aligned.
        let ctx_ref = unsafe { &mut *ctx };
        renderer.trim_image_cache(ctx_ref, aggressive != 0);
        Ok(())
    }))
}

/// Queries GPU image cache telemetry on a headless renderer.
///
/// # Safety
/// `headless` and `out_stats` must be valid, aligned, non-null pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_get_image_cache_stats(
    headless: *mut RaviaHeadless,
    out_stats: *mut RaviaImageCacheStats,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const())
            || !is_non_null_aligned(out_stats.cast_const())
        {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: `headless` verified non-null and aligned.
        let renderer = unsafe { &*headless };
        let stats = renderer.image_cache_stats();
        // SAFETY: `out_stats` verified non-null and aligned.
        unsafe {
            *out_stats = stats;
        }
        Ok(())
    }))
}

/// Detaches a context from a live GPU surface, releasing its cached images and glyph atlas.
///
/// Reports removed image handles into `ctx`'s eviction queue and invalidates affected cached batches.
///
/// # Safety
/// `surface` and `ctx` must be valid, aligned, non-null handles.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_detach_context(
    surface: *mut RaviaSurface,
    ctx: *mut RaviaContext,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) || !is_non_null_aligned(ctx.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Both handles verified non-null and aligned.
        let surf = unsafe { &mut *surface };
        // SAFETY: `ctx` verified non-null and aligned.
        let ctx_ref = unsafe { &mut *ctx };
        surf.detach_context(ctx_ref);
        Ok(())
    }))
}

/// Detaches a context from a headless GPU renderer, releasing its cached images and glyph atlas.
///
/// Reports removed image handles into `ctx`'s eviction queue and invalidates affected cached batches.
///
/// # Safety
/// `headless` and `ctx` must be valid, aligned, non-null handles.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_detach_context(
    headless: *mut RaviaHeadless,
    ctx: *mut RaviaContext,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) || !is_non_null_aligned(ctx.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Both handles verified non-null and aligned.
        let renderer = unsafe { &mut *headless };
        // SAFETY: `ctx` verified non-null and aligned.
        let ctx_ref = unsafe { &mut *ctx };
        renderer.detach_context(ctx_ref);
        Ok(())
    }))
}
