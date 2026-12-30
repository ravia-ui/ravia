//! Panic-safe `extern "C"` FFI entrypoints for `M5a.1` custom font registration and extended
//! `<Text>` / `<RichText>` hit-testing, link-ID resolution, and selection-rect measurement.

use std::panic::AssertUnwindSafe;

use crate::abi::{ffi_catch, ColorToken, RaviaStatus};
use crate::abi_m4b::SelectionRect;
use crate::abi_m5a::{
    sanitize_os_text_scale, validate_rich_text_spans_for_text, NodeExt, RichTextSpan,
    MAX_RICH_TEXT_SPANS,
};
use crate::atlas_fonts::CustomFont;
use crate::atlas_rich::ExtTextRequest;
use crate::layout::RaviaContext;
use crate::system_font_fallback::RaviaFontFallbackStats;

#[inline]
fn is_non_null_aligned<T>(ptr: *const T) -> bool {
    !ptr.is_null() && ptr.is_aligned()
}

/// Only the façade coordinates context-local shaping, layout and the process-wide SVG mirror.
fn register_custom_font(
    ctx: &mut RaviaContext,
    family_id: u16,
    font: CustomFont,
) -> Result<(), RaviaStatus> {
    let registered = ctx
        .atlas_mut()
        .register_font(family_id, font)
        .ok_or(RaviaStatus::InvalidArgument)?;
    ctx.invalidate_layout_cache();
    let (alias, data) = registered.into_parts();
    crate::svg_raster::register_svg_custom_font(alias, data);
    Ok(())
}

/// Registers in-memory TTF/OTF/TTC font bytes under `family_id` (`1..=65534`), recording the
/// actual OpenType `fontdb` family name and invalidating shaping/layout caches.
///
/// # Safety
/// `ctx` must be a valid handle from [`crate::ravia_context_create`], and `font_bytes_ptr` must
/// point to `font_bytes_len` readable bytes.
#[no_mangle]
pub unsafe extern "C" fn ravia_font_register_memory(
    ctx: *mut RaviaContext,
    family_id: u16,
    font_bytes_ptr: *const u8,
    font_bytes_len: u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(ctx.cast_const()) || font_bytes_ptr.is_null() {
            return Err(RaviaStatus::NullPointer);
        }
        if family_id == 0 || family_id == u16::MAX || font_bytes_len == 0 {
            return Err(RaviaStatus::InvalidArgument);
        }
        // SAFETY: Non-null `font_bytes_ptr` with `font_bytes_len` readable bytes guaranteed by caller.
        let bytes = unsafe { std::slice::from_raw_parts(font_bytes_ptr, font_bytes_len as usize) };
        // SAFETY: `ctx` verified non-null and aligned above.
        let ctx_ref = unsafe { &mut *ctx };
        register_custom_font(ctx_ref, family_id, CustomFont::Memory(bytes.to_vec()))
    }))
}

/// Memory-maps a font file on disk (`0 B` dirty RAM) and registers it under `family_id`.
///
/// # Safety
/// `ctx` must be a valid handle, and `path_utf8_ptr` must point to `path_utf8_len` valid UTF-8 bytes.
/// The file must remain immutable until all contexts and the SVG mirror release the mapping.
#[no_mangle]
pub unsafe extern "C" fn ravia_font_register_file(
    ctx: *mut RaviaContext,
    family_id: u16,
    path_utf8_ptr: *const u8,
    path_utf8_len: u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(ctx.cast_const()) || path_utf8_ptr.is_null() {
            return Err(RaviaStatus::NullPointer);
        }
        if family_id == 0 || family_id == u16::MAX || path_utf8_len == 0 {
            return Err(RaviaStatus::InvalidArgument);
        }
        // SAFETY: Non-null `path_utf8_ptr` with `path_utf8_len` readable bytes guaranteed by caller.
        let path_bytes =
            unsafe { std::slice::from_raw_parts(path_utf8_ptr, path_utf8_len as usize) };
        let path_str = std::str::from_utf8(path_bytes).map_err(|_| RaviaStatus::InvalidUtf8)?;
        // SAFETY: `ctx` verified non-null and aligned above.
        let ctx_ref = unsafe { &mut *ctx };
        // SAFETY: The FFI caller guarantees immutability through the last SVG and atlas use.
        let font = unsafe { CustomFont::map_file(std::path::Path::new(path_str)) }
            .map_err(|_| RaviaStatus::InvalidArgument)?;
        register_custom_font(ctx_ref, family_id, font)
    }))
}

/// Removes all custom fonts registered on `ctx` (preserving OS/fallback fonts) and invalidates
/// layout/shaping caches so unloaded collectible-ALC fonts release native backing memory cleanly.
///
/// # Safety
/// `ctx` must be a valid handle from [`crate::ravia_context_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_font_clear_custom(ctx: *mut RaviaContext) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(ctx.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: `ctx` verified non-null and aligned above.
        let ctx_ref = unsafe { &mut *ctx };
        if ctx_ref.atlas_mut().clear_custom_fonts() {
            ctx_ref.invalidate_layout_cache();
        }
        Ok(())
    }))
}

/// Queries lazy OS system-font fallback telemetry (`os_query_count`, `loaded_face_count`,
/// `negative_cache_entries`, `mapped_file_count`, and `enabled`) for `ctx`.
///
/// # Safety
/// `ctx` and `out_stats` must be valid, aligned, non-null pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_font_get_fallback_stats(
    ctx: *const RaviaContext,
    out_stats: *mut RaviaFontFallbackStats,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(ctx) || !is_non_null_aligned(out_stats.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: `ctx` verified non-null and aligned above.
        let stats = unsafe { (*ctx).atlas().font_fallback_stats() };
        // SAFETY: `out_stats` verified non-null and aligned above.
        unsafe {
            *out_stats = stats;
        }
        Ok(())
    }))
}

/// Enables (`enabled != 0`) or disables (`enabled == 0`) lazy OS system-font fallback on `ctx`.
///
/// Disabling removes all previously loaded OS fallback faces from `fontdb::Database`, rebuilds
/// `FontSystem` over the surviving database so cached `Arc<Font>` handles drop immediately, and
/// invalidates shaping and layout caches.
///
/// # Safety
/// `ctx` must be a valid, aligned, non-null handle from [`crate::ravia_context_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_font_set_os_fallback_enabled(
    ctx: *mut RaviaContext,
    enabled: u8,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(ctx.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: `ctx` verified non-null and aligned above.
        let ctx_ref = unsafe { &mut *ctx };
        if ctx_ref.atlas_mut().set_os_fallback_enabled(enabled != 0) {
            ctx_ref.invalidate_layout_cache();
        }
        Ok(())
    }))
}

/// Hit-tests logical `(logical_x, logical_y)` inside extended `<Text>` or `<RichText>`, writing
/// `out_byte_index`, `out_span_index` (`u32::MAX` if none), and `out_link_id` (`0` if none).
///
/// # Safety
/// `ctx`, `out_byte_index`, `out_span_index`, and `out_link_id` must be valid, aligned, non-null
/// pointers. Optional `node_ext_ptr`, `spans_ptr`, and `utf8_ptr` must be valid when non-null /
/// non-empty.
#[no_mangle]
#[allow(clippy::too_many_arguments)]
pub unsafe extern "C" fn ravia_text_hit_test_ext(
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
        let text = if utf8_len == 0 {
            ""
        } else {
            if utf8_ptr.is_null() {
                return Err(RaviaStatus::NullPointer);
            }
            // SAFETY: Non-null `utf8_ptr` with `utf8_len` readable bytes guaranteed by caller.
            let bytes = unsafe { std::slice::from_raw_parts(utf8_ptr, utf8_len as usize) };
            std::str::from_utf8(bytes).map_err(|_| RaviaStatus::InvalidUtf8)?
        };
        let ext = if node_ext_ptr.is_null() {
            None
        } else {
            if !is_non_null_aligned(node_ext_ptr) {
                return Err(RaviaStatus::NullPointer);
            }
            // SAFETY: Non-null, aligned `node_ext_ptr` guaranteed by caller.
            Some(unsafe { &*node_ext_ptr })
        };
        let spans = if span_count == 0 {
            &[]
        } else {
            if (span_count as usize) > MAX_RICH_TEXT_SPANS {
                return Err(RaviaStatus::InvalidPacket);
            }
            if !is_non_null_aligned(spans_ptr) {
                return Err(RaviaStatus::NullPointer);
            }
            // SAFETY: Non-null, aligned `spans_ptr` with `span_count <= MAX_RICH_TEXT_SPANS` entries.
            let slice = unsafe { std::slice::from_raw_parts(spans_ptr, span_count as usize) };
            validate_rich_text_spans_for_text(slice, text)?;
            slice
        };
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
                text_direction: 0,
                ambient_rtl: false,
                is_text_align_physical: false,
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

/// Computes per-visual-line logical [`SelectionRect`]s for `[start_byte, end_byte)` on extended
/// `<Text>` or `<RichText>` nodes into `out_rects[..capacity]`, writing the count to `out_count`.
///
/// # Safety
/// `ctx` and `out_count` must be valid, aligned, non-null pointers. When `capacity > 0`,
/// `out_rects` must point to `capacity` writable [`SelectionRect`] entries.
#[no_mangle]
#[allow(clippy::too_many_arguments)]
pub unsafe extern "C" fn ravia_text_measure_selection_ext(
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
        let text = if utf8_len == 0 {
            ""
        } else {
            if utf8_ptr.is_null() {
                return Err(RaviaStatus::NullPointer);
            }
            // SAFETY: Non-null `utf8_ptr` with `utf8_len` readable bytes guaranteed by caller.
            let bytes = unsafe { std::slice::from_raw_parts(utf8_ptr, utf8_len as usize) };
            std::str::from_utf8(bytes).map_err(|_| RaviaStatus::InvalidUtf8)?
        };
        let ext = if node_ext_ptr.is_null() {
            None
        } else {
            if !is_non_null_aligned(node_ext_ptr) {
                return Err(RaviaStatus::NullPointer);
            }
            // SAFETY: Non-null, aligned `node_ext_ptr` guaranteed by caller.
            Some(unsafe { &*node_ext_ptr })
        };
        let spans = if span_count == 0 {
            &[]
        } else {
            if (span_count as usize) > MAX_RICH_TEXT_SPANS {
                return Err(RaviaStatus::InvalidPacket);
            }
            if !is_non_null_aligned(spans_ptr) {
                return Err(RaviaStatus::NullPointer);
            }
            // SAFETY: Non-null, aligned `spans_ptr` with `span_count <= MAX_RICH_TEXT_SPANS` entries.
            let slice = unsafe { std::slice::from_raw_parts(spans_ptr, span_count as usize) };
            validate_rich_text_spans_for_text(slice, text)?;
            slice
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
                text_direction: 0,
                ambient_rtl: false,
                is_text_align_physical: false,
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
