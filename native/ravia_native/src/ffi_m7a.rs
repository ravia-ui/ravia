//! Panic-safe `extern "C"` FFI entrypoints for `M7a.2` bidirectional (`UAX #9`) single-line caret,
//! multi-line `<TextArea>`, and extended `<Text>` / `<RichText>` hit-test and selection queries.

use std::panic::AssertUnwindSafe;

use crate::abi::{ffi_catch, ColorToken, RaviaStatus};
use crate::abi_m4b::{MultilineCaretMetrics, SelectionRect};
use crate::abi_m5a::{
    sanitize_os_text_scale, validate_rich_text_spans_for_text, NodeExt, RichTextSpan,
    MAX_RICH_TEXT_SPANS,
};
use crate::abi_m7a::{
    NodeLayoutExt, NODE_LAYOUT_VALID_FLAGS_MASK, TEXT_DIRECTION_AUTO, TEXT_DIRECTION_INHERIT,
};
use crate::atlas_rich::ExtTextRequest;
use crate::layout::RaviaContext;

#[inline]
fn is_non_null_aligned<T>(ptr: *const T) -> bool {
    !ptr.is_null() && ptr.is_aligned()
}

unsafe fn validate_utf8_arg<'a>(
    utf8_ptr: *const u8,
    utf8_len: u32,
) -> Result<&'a str, RaviaStatus> {
    if utf8_len == 0 {
        return Ok("");
    }
    if utf8_ptr.is_null() {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null `utf8_ptr` and caller guarantees `utf8_len` readable bytes for `'a`.
    let bytes = unsafe { std::slice::from_raw_parts(utf8_ptr, utf8_len as usize) };
    std::str::from_utf8(bytes).map_err(|_| RaviaStatus::InvalidUtf8)
}

unsafe fn validate_optional_layout_ext<'a>(
    ptr: *const NodeLayoutExt,
) -> Result<Option<&'a NodeLayoutExt>, RaviaStatus> {
    if ptr.is_null() {
        return Ok(None);
    }
    if !is_non_null_aligned(ptr) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned `ptr` guaranteed readable by caller for `'a`.
    let ext = unsafe { &*ptr };
    if (ext.flags & !NODE_LAYOUT_VALID_FLAGS_MASK) != 0 {
        return Err(RaviaStatus::InvalidPacket);
    }
    Ok(Some(ext))
}

unsafe fn validate_optional_node_ext<'a>(
    ptr: *const NodeExt,
) -> Result<Option<&'a NodeExt>, RaviaStatus> {
    if ptr.is_null() {
        return Ok(None);
    }
    if !is_non_null_aligned(ptr) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned `ptr` guaranteed readable by caller for `'a`.
    Ok(Some(unsafe { &*ptr }))
}

unsafe fn validate_optional_spans<'a>(
    spans_ptr: *const RichTextSpan,
    span_count: u32,
    text: &str,
) -> Result<&'a [RichTextSpan], RaviaStatus> {
    if span_count == 0 {
        return Ok(&[]);
    }
    if (span_count as usize) > MAX_RICH_TEXT_SPANS {
        return Err(RaviaStatus::InvalidPacket);
    }
    if !is_non_null_aligned(spans_ptr) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned `spans_ptr` with `span_count <= MAX_RICH_TEXT_SPANS` readable entries.
    let slice = unsafe { std::slice::from_raw_parts(spans_ptr, span_count as usize) };
    validate_rich_text_spans_for_text(slice, text)?;
    Ok(slice)
}

/// Measures direction-aware single-line caret X (logical points) at UTF-8 `byte_index`.
///
/// # Safety
/// `ctx` and `out_x` must be valid, aligned, non-null pointers. When `utf8_len > 0`, `utf8_ptr`
/// must point to `utf8_len` readable UTF-8 bytes.
#[no_mangle]
#[allow(clippy::too_many_arguments)]
pub unsafe extern "C" fn ravia_text_measure_caret_x_bidi(
    ctx: *mut RaviaContext,
    utf8_ptr: *const u8,
    utf8_len: u32,
    byte_index: u32,
    font_size: f32,
    line_height: f32,
    font_weight: u16,
    dpi_scale: f32,
    text_direction: u8,
    out_x: *mut f32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(ctx.cast_const()) || !is_non_null_aligned(out_x.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        if !dpi_scale.is_finite() || dpi_scale <= 0.0 || text_direction > TEXT_DIRECTION_AUTO {
            return Err(RaviaStatus::InvalidArgument);
        }
        // SAFETY: Validated pointer/length contract.
        let text = unsafe { validate_utf8_arg(utf8_ptr, utf8_len)? };
        // SAFETY: `ctx` verified non-null and aligned above.
        let ctx_ref = unsafe { &mut *ctx };
        let x = ctx_ref.atlas_mut().measure_caret_x_bidi(
            text,
            byte_index as usize,
            font_size,
            line_height,
            font_weight,
            dpi_scale,
            text_direction,
        );
        // SAFETY: `out_x` verified non-null and aligned above.
        unsafe {
            *out_x = x;
        }
        Ok(())
    }))
}

/// Hit-tests logical X against direction-aware single-line text, writing the nearest valid UTF-8
/// scalar boundary byte index into `out_byte_index`.
///
/// # Safety
/// `ctx` and `out_byte_index` must be valid, aligned, non-null pointers. When `utf8_len > 0`,
/// `utf8_ptr` must point to `utf8_len` readable UTF-8 bytes.
#[no_mangle]
#[allow(clippy::too_many_arguments)]
pub unsafe extern "C" fn ravia_text_hit_test_x_bidi(
    ctx: *mut RaviaContext,
    utf8_ptr: *const u8,
    utf8_len: u32,
    logical_x: f32,
    font_size: f32,
    line_height: f32,
    font_weight: u16,
    dpi_scale: f32,
    text_direction: u8,
    out_byte_index: *mut u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(ctx.cast_const())
            || !is_non_null_aligned(out_byte_index.cast_const())
        {
            return Err(RaviaStatus::NullPointer);
        }
        if !dpi_scale.is_finite() || dpi_scale <= 0.0 || text_direction > TEXT_DIRECTION_AUTO {
            return Err(RaviaStatus::InvalidArgument);
        }
        // SAFETY: Validated pointer/length contract.
        let text = unsafe { validate_utf8_arg(utf8_ptr, utf8_len)? };
        // SAFETY: `ctx` verified non-null and aligned above.
        let ctx_ref = unsafe { &mut *ctx };
        let idx = ctx_ref.atlas_mut().hit_test_x_bidi(
            text,
            logical_x,
            font_size,
            line_height,
            font_weight,
            dpi_scale,
            text_direction,
        );
        // SAFETY: `out_byte_index` verified non-null and aligned above.
        unsafe {
            *out_byte_index = idx as u32;
        }
        Ok(())
    }))
}

/// Measures direction-aware multi-line caret `(x, y)`, visual line index, line count, and content
/// height for UTF-8 `byte_index`.
///
/// # Safety
/// `ctx` and `out_metrics` must be valid, aligned, non-null pointers. When `utf8_len > 0`,
/// `utf8_ptr` must point to `utf8_len` readable UTF-8 bytes.
#[no_mangle]
#[allow(clippy::too_many_arguments)]
pub unsafe extern "C" fn ravia_text_measure_multiline_caret_bidi(
    ctx: *mut RaviaContext,
    utf8_ptr: *const u8,
    utf8_len: u32,
    byte_index: u32,
    max_width_logical: f32,
    font_size: f32,
    line_height: f32,
    font_weight: u16,
    dpi_scale: f32,
    text_direction: u8,
    out_metrics: *mut MultilineCaretMetrics,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(ctx.cast_const()) || !is_non_null_aligned(out_metrics.cast_const())
        {
            return Err(RaviaStatus::NullPointer);
        }
        if !dpi_scale.is_finite() || dpi_scale <= 0.0 || text_direction > TEXT_DIRECTION_AUTO {
            return Err(RaviaStatus::InvalidArgument);
        }
        // SAFETY: Validated pointer/length contract.
        let text = unsafe { validate_utf8_arg(utf8_ptr, utf8_len)? };
        // SAFETY: `ctx` verified non-null and aligned above.
        let ctx_ref = unsafe { &mut *ctx };
        let metrics = ctx_ref.atlas_mut().measure_multiline_caret_bidi(
            text,
            byte_index as usize,
            max_width_logical,
            font_size,
            line_height,
            font_weight,
            dpi_scale,
            text_direction,
        );
        // SAFETY: `out_metrics` verified non-null and aligned above.
        unsafe {
            *out_metrics = metrics;
        }
        Ok(())
    }))
}

/// Hit-tests logical `(logical_x, logical_y)` inside direction-aware wrapped multi-line text.
///
/// # Safety
/// `ctx` and `out_byte_index` must be valid, aligned, non-null pointers. When `utf8_len > 0`,
/// `utf8_ptr` must point to `utf8_len` readable UTF-8 bytes.
#[no_mangle]
#[allow(clippy::too_many_arguments)]
pub unsafe extern "C" fn ravia_text_hit_test_multiline_bidi(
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
    text_direction: u8,
    out_byte_index: *mut u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(ctx.cast_const())
            || !is_non_null_aligned(out_byte_index.cast_const())
        {
            return Err(RaviaStatus::NullPointer);
        }
        if !dpi_scale.is_finite() || dpi_scale <= 0.0 || text_direction > TEXT_DIRECTION_AUTO {
            return Err(RaviaStatus::InvalidArgument);
        }
        // SAFETY: Validated pointer/length contract.
        let text = unsafe { validate_utf8_arg(utf8_ptr, utf8_len)? };
        // SAFETY: `ctx` verified non-null and aligned above.
        let ctx_ref = unsafe { &mut *ctx };
        let idx = ctx_ref.atlas_mut().hit_test_multiline_bidi(
            text,
            logical_x,
            logical_y,
            max_width_logical,
            font_size,
            line_height,
            font_weight,
            dpi_scale,
            text_direction,
        );
        // SAFETY: `out_byte_index` verified non-null and aligned above.
        unsafe {
            *out_byte_index = idx as u32;
        }
        Ok(())
    }))
}

/// Computes direction-aware multi-line selection highlight rectangles (including disjoint `BiDi`
/// segments) into `out_rects[..capacity]`, writing the count to `out_count`.
///
/// # Safety
/// `ctx` and `out_count` must be valid, aligned, non-null pointers. When `capacity > 0`,
/// `out_rects` must point to `capacity` writable [`SelectionRect`] entries.
#[no_mangle]
#[allow(clippy::too_many_arguments)]
pub unsafe extern "C" fn ravia_text_measure_multiline_selection_bidi(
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
    text_direction: u8,
    out_rects: *mut SelectionRect,
    capacity: u32,
    out_count: *mut u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(ctx.cast_const()) || !is_non_null_aligned(out_count.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        if !dpi_scale.is_finite() || dpi_scale <= 0.0 || text_direction > TEXT_DIRECTION_AUTO {
            return Err(RaviaStatus::InvalidArgument);
        }
        // SAFETY: Validated pointer/length contract.
        let text = unsafe { validate_utf8_arg(utf8_ptr, utf8_len)? };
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
        let written = ctx_ref.atlas_mut().measure_multiline_selection_bidi(
            text,
            start_byte as usize,
            end_byte as usize,
            max_width_logical,
            font_size,
            line_height,
            font_weight,
            dpi_scale,
            text_direction,
            rects_slice,
        );
        // SAFETY: `out_count` verified non-null and aligned above.
        unsafe {
            *out_count = written as u32;
        }
        Ok(())
    }))
}

/// Direction-aware hit-test inside extended `<Text>` or `<RichText>`, writing `out_byte_index`,
/// `out_span_index` (`u32::MAX` if none), and `out_link_id` (`0` if none).
///
/// # Safety
/// `ctx`, `out_byte_index`, `out_span_index`, and `out_link_id` must be valid, aligned, non-null
/// pointers. Optional `node_ext_ptr`, `spans_ptr`, `layout_ext_ptr`, and `utf8_ptr` must be valid
/// when non-null / non-empty.
#[no_mangle]
#[allow(clippy::too_many_arguments)]
pub unsafe extern "C" fn ravia_text_hit_test_ext_bidi(
    ctx: *mut RaviaContext,
    utf8_ptr: *const u8,
    utf8_len: u32,
    node_ext_ptr: *const NodeExt,
    spans_ptr: *const RichTextSpan,
    span_count: u32,
    logical_x: f32,
    logical_y: f32,
    max_width_logical: f32,
    font_size: f32,
    line_height: f32,
    font_weight: u16,
    no_wrap: u8,
    dpi_scale: f32,
    os_text_scale: f32,
    layout_ext_ptr: *const NodeLayoutExt,
    ambient_rtl: u8,
    out_byte_index: *mut u32,
    out_span_index: *mut u32,
    out_link_id: *mut u16,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(ctx.cast_const())
            || !is_non_null_aligned(out_byte_index.cast_const())
            || !is_non_null_aligned(out_span_index.cast_const())
            || !is_non_null_aligned(out_link_id.cast_const())
        {
            return Err(RaviaStatus::NullPointer);
        }
        if !dpi_scale.is_finite() || dpi_scale <= 0.0 {
            return Err(RaviaStatus::InvalidArgument);
        }
        let safe_os_scale = sanitize_os_text_scale(os_text_scale)?;
        // SAFETY: Validated pointer/length/alignment contracts.
        let text = unsafe { validate_utf8_arg(utf8_ptr, utf8_len)? };
        // SAFETY: Validated pointer/alignment contract.
        let ext = unsafe { validate_optional_node_ext(node_ext_ptr)? };
        // SAFETY: Validated pointer/count contract.
        let spans = unsafe { validate_optional_spans(spans_ptr, span_count, text)? };
        // SAFETY: Validated pointer/alignment/flags contract.
        let layout_ext = unsafe { validate_optional_layout_ext(layout_ext_ptr)? };
        let max_w = if max_width_logical.is_finite() && max_width_logical > 0.0 {
            Some(max_width_logical)
        } else {
            None
        };
        // SAFETY: `ctx` verified non-null and aligned above.
        let ctx_ref = unsafe { &mut *ctx };
        let res = ctx_ref.atlas_mut().hit_test_ext(
            text,
            ExtTextRequest {
                font_size,
                line_height,
                font_weight,
                text_color: ColorToken {
                    palette_index: 6,
                    reserved: 0,
                    literal_rgba8: 0,
                },
                no_wrap: no_wrap != 0,
                ellipsis: false,
                ext,
                spans,
                max_width_logical: max_w,
                dpi_scale,
                os_text_scale: safe_os_scale,
                text_direction: layout_ext.map_or(TEXT_DIRECTION_INHERIT, |le| le.text_direction()),
                ambient_rtl: ambient_rtl != 0,
                is_text_align_physical: layout_ext.is_some_and(|le| le.is_text_align_physical()),
            },
            logical_x,
            logical_y,
        );
        // SAFETY: Output pointers verified non-null and aligned above.
        unsafe {
            *out_byte_index = res.byte_index;
            *out_span_index = res.span_index;
            *out_link_id = res.link_id;
        }
        Ok(())
    }))
}

/// Direction-aware selection rectangle measurement (including disjoint `BiDi` segments) for extended
/// `<Text>` or `<RichText>` nodes into `out_rects[..capacity]`, writing the count to `out_count`.
///
/// # Safety
/// `ctx` and `out_count` must be valid, aligned, non-null pointers. When `capacity > 0`,
/// `out_rects` must point to `capacity` writable [`SelectionRect`] entries.
#[no_mangle]
#[allow(clippy::too_many_arguments)]
pub unsafe extern "C" fn ravia_text_measure_selection_ext_bidi(
    ctx: *mut RaviaContext,
    utf8_ptr: *const u8,
    utf8_len: u32,
    node_ext_ptr: *const NodeExt,
    spans_ptr: *const RichTextSpan,
    span_count: u32,
    start_byte: u32,
    end_byte: u32,
    max_width_logical: f32,
    font_size: f32,
    line_height: f32,
    font_weight: u16,
    no_wrap: u8,
    dpi_scale: f32,
    os_text_scale: f32,
    layout_ext_ptr: *const NodeLayoutExt,
    ambient_rtl: u8,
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
        let safe_os_scale = sanitize_os_text_scale(os_text_scale)?;
        // SAFETY: Validated pointer/length contract.
        let text = unsafe { validate_utf8_arg(utf8_ptr, utf8_len)? };
        // SAFETY: Validated pointer/alignment contract.
        let ext = unsafe { validate_optional_node_ext(node_ext_ptr)? };
        // SAFETY: Validated pointer/count contract.
        let spans = unsafe { validate_optional_spans(spans_ptr, span_count, text)? };
        // SAFETY: Validated pointer/alignment/flags contract.
        let layout_ext = unsafe { validate_optional_layout_ext(layout_ext_ptr)? };
        let rects_slice = if capacity == 0 {
            &mut []
        } else {
            if !is_non_null_aligned(out_rects.cast_const()) {
                return Err(RaviaStatus::NullPointer);
            }
            // SAFETY: Non-null, aligned `out_rects` with `capacity` writable entries.
            unsafe { std::slice::from_raw_parts_mut(out_rects, capacity as usize) }
        };
        let max_w = if max_width_logical.is_finite() && max_width_logical > 0.0 {
            Some(max_width_logical)
        } else {
            None
        };
        // SAFETY: `ctx` verified non-null and aligned above.
        let ctx_ref = unsafe { &mut *ctx };
        let written = ctx_ref.atlas_mut().measure_selection_ext(
            text,
            ExtTextRequest {
                font_size,
                line_height,
                font_weight,
                text_color: ColorToken {
                    palette_index: 6,
                    reserved: 0,
                    literal_rgba8: 0,
                },
                no_wrap: no_wrap != 0,
                ellipsis: false,
                ext,
                spans,
                max_width_logical: max_w,
                dpi_scale,
                os_text_scale: safe_os_scale,
                text_direction: layout_ext.map_or(TEXT_DIRECTION_INHERIT, |le| le.text_direction()),
                ambient_rtl: ambient_rtl != 0,
                is_text_align_physical: layout_ext.is_some_and(|le| le.is_text_align_physical()),
            },
            start_byte as usize,
            end_byte as usize,
            rects_slice,
        );
        // SAFETY: `out_count` verified non-null and aligned above.
        unsafe {
            *out_count = written as u32;
        }
        Ok(())
    }))
}
