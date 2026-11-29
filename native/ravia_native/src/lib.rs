//! `ravia_native` — Thin deterministic Rust GPU (`wgpu`), Flexbox (`taffy`), and glyph-atlas
//! (`cosmic-text` + `etagere`) core exposed to C# 15 `NativeAOT` over a panic-safe C ABI.

pub mod abi;
pub mod atlas;
pub mod gpu;
pub mod layout;
pub mod overlay;

#[cfg(test)]
mod tests;

use std::panic::AssertUnwindSafe;

use crate::abi::{
    ffi_catch, validate_frame_packet, FramePacket, RaviaRenderStats, RaviaStatus, RaviaSurfaceDesc,
    ThemePalette,
};
use crate::gpu::{RaviaHeadless, RaviaSurface};
use crate::layout::RaviaContext;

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
