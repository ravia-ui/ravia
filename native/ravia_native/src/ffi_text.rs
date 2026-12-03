//! Panic-safe `extern "C"` FFI entrypoints for multi-line wrapped `<TextArea>` caret measurement,
//! `(x, y)` hit-testing, and per-visual-line selection highlight geometry.

use std::panic::AssertUnwindSafe;

use crate::abi::{ffi_catch, RaviaStatus};
use crate::abi_m4b::{MultilineCaretMetrics, SelectionRect};
use crate::layout::RaviaContext;

#[inline]
fn is_non_null_aligned<T>(ptr: *const T) -> bool {
    !ptr.is_null() && ptr.is_aligned()
}

/// Measures caret `(x, y)`, visual line index, line count, and content height for UTF-8
/// `byte_index` inside wrapped multi-line text.
///
/// # Safety
/// `ctx` and `out_metrics` must be valid, aligned, non-null pointers. When `utf8_len > 0`,
/// `utf8_ptr` must point to `utf8_len` readable UTF-8 bytes.
#[no_mangle]
pub unsafe extern "C" fn ravia_text_measure_multiline_caret(
    ctx: *mut RaviaContext,
    utf8_ptr: *const u8,
    utf8_len: u32,
    byte_index: u32,
    max_width_logical: f32,
    font_size: f32,
    line_height: f32,
    font_weight: u16,
    dpi_scale: f32,
    out_metrics: *mut MultilineCaretMetrics,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(ctx.cast_const()) || !is_non_null_aligned(out_metrics.cast_const())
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
        let metrics = ctx_ref.atlas_mut().measure_multiline_caret(
            text,
            byte_index as usize,
            max_width_logical,
            font_size,
            line_height,
            font_weight,
            dpi_scale,
        );
        // SAFETY: `out_metrics` verified non-null and aligned above.
        unsafe {
            *out_metrics = metrics;
        }
        Ok(())
    }))
}

/// Hit-tests logical `(logical_x, logical_y)` inside wrapped multi-line text, writing the nearest
/// valid UTF-8 scalar boundary byte index into `out_byte_index`.
///
/// # Safety
/// `ctx` and `out_byte_index` must be valid, aligned, non-null pointers. When `utf8_len > 0`,
/// `utf8_ptr` must point to `utf8_len` readable UTF-8 bytes.
#[no_mangle]
pub unsafe extern "C" fn ravia_text_hit_test_multiline(
    ctx: *mut RaviaContext,
    utf8_ptr: *const u8,
    utf8_len: u32,
    logical_x: f32,
    logical_y: f32,
    max_width_logical: f32,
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
        let idx = ctx_ref.atlas_mut().hit_test_multiline(
            text,
            logical_x,
            logical_y,
            max_width_logical,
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

/// Computes per-visual-line selection highlight rectangles for `[start_byte, end_byte)` into the
/// caller's `out_rects[..capacity]` buffer, writing the count into `out_count`.
///
/// # Safety
/// `ctx` and `out_count` must be valid, aligned, non-null pointers. When `capacity > 0`,
/// `out_rects` must point to `capacity` writable [`SelectionRect`] entries.
#[no_mangle]
#[allow(clippy::too_many_arguments)]
pub unsafe extern "C" fn ravia_text_measure_multiline_selection(
    ctx: *mut RaviaContext,
    utf8_ptr: *const u8,
    utf8_len: u32,
    start_byte: u32,
    end_byte: u32,
    max_width_logical: f32,
    font_size: f32,
    line_height: f32,
    font_weight: u16,
    dpi_scale: f32,
    out_rects: *mut SelectionRect,
    capacity: u32,
    out_count: *mut u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(ctx.cast_const()) || !is_non_null_aligned(out_count.cast_const()) {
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
        let rects_slice = if capacity == 0 {
            &mut []
        } else {
            if !is_non_null_aligned(out_rects.cast_const()) {
                return Err(RaviaStatus::NullPointer);
            }
            // SAFETY: Non-null, aligned `out_rects` with `capacity` writable entries.
            unsafe { std::slice::from_raw_parts_mut(out_rects, capacity as usize) }
        };
        // SAFETY: `ctx` verified non-null and aligned above.
        let ctx_ref = unsafe { &mut *ctx };
        let written = ctx_ref.atlas_mut().measure_multiline_selection(
            text,
            start_byte as usize,
            end_byte as usize,
            max_width_logical,
            font_size,
            line_height,
            font_weight,
            dpi_scale,
            rects_slice,
        );
        // SAFETY: `out_count` verified non-null and aligned above.
        unsafe {
            *out_count = written as u32;
        }
        Ok(())
    }))
}
