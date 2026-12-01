//! Panic-safe C ABI entrypoints (`ravia_surface_viewport_*` and `ravia_headless_viewport_*`)
//! for offscreen `<GpuViewport>` targets, custom WGSL pipelines, GPU buffers, and render passes.

use std::panic::AssertUnwindSafe;

use crate::abi::{ffi_catch, RaviaStatus};
use crate::abi_viewport::{
    RaviaGpuBufferHandle, RaviaGpuPipelineDesc, RaviaGpuPipelineHandle, RaviaViewportHandle,
    RaviaViewportOptions, RaviaViewportPassDesc, RaviaViewportStats,
};
use crate::gpu::{RaviaHeadless, RaviaSurface, SharedRenderer};

#[inline]
fn is_non_null_aligned<T>(ptr: *const T) -> bool {
    !ptr.is_null() && ptr.is_aligned()
}

unsafe fn viewport_create_impl(
    renderer: &mut SharedRenderer,
    options: *const RaviaViewportOptions,
    out_handle: *mut RaviaViewportHandle,
) -> Result<(), RaviaStatus> {
    if !is_non_null_aligned(options) || !is_non_null_aligned(out_handle.cast_const()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null and aligned pointer checked immediately above.
    let opts = unsafe { *options };
    let handle = renderer.create_viewport(opts)?;
    // SAFETY: Non-null and aligned output pointer checked immediately above.
    unsafe {
        *out_handle = handle;
    }
    Ok(())
}

unsafe fn viewport_create_pipeline_impl(
    renderer: &mut SharedRenderer,
    desc: *const RaviaGpuPipelineDesc,
    out_handle: *mut RaviaGpuPipelineHandle,
) -> Result<(), RaviaStatus> {
    if !is_non_null_aligned(desc) || !is_non_null_aligned(out_handle.cast_const()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null aligned descriptor pointer checked immediately above.
    let desc_ref = unsafe { &*desc };
    let handle = renderer.create_viewport_pipeline(desc_ref)?;
    // SAFETY: Non-null aligned output pointer checked immediately above.
    unsafe {
        *out_handle = handle;
    }
    Ok(())
}

unsafe fn viewport_create_buffer_impl(
    renderer: &mut SharedRenderer,
    usage: u32,
    size_bytes: u32,
    initial_data: *const u8,
    initial_len: u32,
    out_handle: *mut RaviaGpuBufferHandle,
) -> Result<(), RaviaStatus> {
    if !is_non_null_aligned(out_handle.cast_const()) {
        return Err(RaviaStatus::NullPointer);
    }
    let slice = if initial_len == 0 {
        None
    } else {
        if initial_data.is_null() {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null pointer and caller guarantees `initial_len` readable bytes.
        Some(unsafe { std::slice::from_raw_parts(initial_data, initial_len as usize) })
    };
    let handle = renderer.create_viewport_buffer(usage, size_bytes, slice)?;
    // SAFETY: Non-null aligned output pointer checked immediately above.
    unsafe {
        *out_handle = handle;
    }
    Ok(())
}

unsafe fn viewport_update_buffer_impl(
    renderer: &SharedRenderer,
    handle: RaviaGpuBufferHandle,
    offset_bytes: u32,
    data: *const u8,
    data_len: u32,
) -> Result<(), RaviaStatus> {
    let slice = if data_len == 0 {
        &[]
    } else {
        if data.is_null() {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null pointer and caller guarantees `data_len` readable bytes.
        unsafe { std::slice::from_raw_parts(data, data_len as usize) }
    };
    renderer.update_viewport_buffer(handle, offset_bytes, slice)
}

unsafe fn viewport_execute_pass_impl(
    renderer: &mut SharedRenderer,
    handle: RaviaViewportHandle,
    pass_desc: *const RaviaViewportPassDesc,
) -> Result<(), RaviaStatus> {
    if !is_non_null_aligned(pass_desc) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null aligned descriptor pointer checked immediately above.
    let desc = unsafe { &*pass_desc };

    let commands = if desc.command_count == 0 {
        &[]
    } else {
        if !is_non_null_aligned(desc.commands) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned pointer and caller guarantees `command_count` elements.
        unsafe { std::slice::from_raw_parts(desc.commands, desc.command_count as usize) }
    };

    let inline_uniforms = if desc.inline_uniform_len == 0 {
        &[]
    } else {
        if desc.inline_uniform_bytes.is_null() {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null pointer and caller guarantees `inline_uniform_len` readable bytes.
        unsafe {
            std::slice::from_raw_parts(desc.inline_uniform_bytes, desc.inline_uniform_len as usize)
        }
    };

    renderer.execute_viewport_pass(handle, desc, commands, inline_uniforms)
}

unsafe fn viewport_get_stats_impl(
    renderer: &SharedRenderer,
    out_stats: *mut RaviaViewportStats,
) -> Result<(), RaviaStatus> {
    if !is_non_null_aligned(out_stats.cast_const()) {
        return Err(RaviaStatus::NullPointer);
    }
    let stats = renderer.viewport_stats();
    // SAFETY: Non-null aligned output pointer checked immediately above.
    unsafe {
        *out_stats = stats;
    }
    Ok(())
}

// ---------------------------------------------------------------------------
// Live Swapchain (`RaviaSurface`) Viewport FFI Entrypoints
// ---------------------------------------------------------------------------

/// Creates a logical offscreen viewport target on a live surface.
///
/// # Safety
/// `surface`, `options`, and `out_handle` must be valid, aligned, non-null pointers on the UI thread.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_create(
    surface: *mut RaviaSurface,
    options: *const RaviaViewportOptions,
    out_handle: *mut RaviaViewportHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live surface pointer checked above.
        let surf = unsafe { &mut *surface };
        // SAFETY: Delegated helper validates `options` and `out_handle`.
        unsafe { viewport_create_impl(surf.renderer_mut(), options, out_handle) }
    }))
}

/// Allocates or resizes an offscreen viewport texture on a live surface.
///
/// # Safety
/// `surface` must be a valid handle created by [`crate::ravia_surface_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_resize(
    surface: *mut RaviaSurface,
    handle: RaviaViewportHandle,
    physical_width: u32,
    physical_height: u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live surface pointer checked above.
        let surf = unsafe { &mut *surface };
        surf.renderer_mut()
            .resize_viewport(handle, physical_width, physical_height)
    }))
}

/// Destroys an offscreen viewport handle on a live surface.
///
/// # Safety
/// `surface` must be a valid handle created by [`crate::ravia_surface_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_destroy(
    surface: *mut RaviaSurface,
    handle: RaviaViewportHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live surface pointer checked above.
        let surf = unsafe { &mut *surface };
        surf.renderer_mut().destroy_viewport(handle)
    }))
}

/// Compiles and registers a custom WGSL render pipeline on a live surface.
///
/// # Safety
/// `surface`, `desc`, and `out_handle` must be valid, aligned, non-null pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_create_pipeline(
    surface: *mut RaviaSurface,
    desc: *const RaviaGpuPipelineDesc,
    out_handle: *mut RaviaGpuPipelineHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live surface pointer checked above.
        let surf = unsafe { &mut *surface };
        // SAFETY: Delegated helper validates `desc` and `out_handle`.
        unsafe { viewport_create_pipeline_impl(surf.renderer_mut(), desc, out_handle) }
    }))
}

/// Destroys a custom WGSL render pipeline on a live surface.
///
/// # Safety
/// `surface` must be a valid handle created by [`crate::ravia_surface_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_destroy_pipeline(
    surface: *mut RaviaSurface,
    handle: RaviaGpuPipelineHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live surface pointer checked above.
        let surf = unsafe { &mut *surface };
        surf.renderer_mut().destroy_viewport_pipeline(handle)
    }))
}

/// Creates a persistent GPU vertex or index buffer on a live surface.
///
/// # Safety
/// `surface` and `out_handle` must be non-null and aligned; when `initial_len > 0`, `initial_data`
/// must point to `initial_len` readable bytes.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_create_buffer(
    surface: *mut RaviaSurface,
    usage: u32,
    size_bytes: u32,
    initial_data: *const u8,
    initial_len: u32,
    out_handle: *mut RaviaGpuBufferHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live surface pointer checked above.
        let surf = unsafe { &mut *surface };
        // SAFETY: Delegated helper validates buffer pointers and lengths.
        unsafe {
            viewport_create_buffer_impl(
                surf.renderer_mut(),
                usage,
                size_bytes,
                initial_data,
                initial_len,
                out_handle,
            )
        }
    }))
}

/// Updates a 4-byte-aligned byte slice of a GPU vertex/index buffer on a live surface.
///
/// # Safety
/// `surface` must be valid; when `data_len > 0`, `data` must point to `data_len` readable bytes.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_update_buffer(
    surface: *mut RaviaSurface,
    handle: RaviaGpuBufferHandle,
    offset_bytes: u32,
    data: *const u8,
    data_len: u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live surface pointer checked above.
        let surf = unsafe { &*surface };
        // SAFETY: Delegated helper validates `data` and `data_len`.
        unsafe {
            viewport_update_buffer_impl(surf.renderer(), handle, offset_bytes, data, data_len)
        }
    }))
}

/// Destroys a GPU vertex/index buffer on a live surface.
///
/// # Safety
/// `surface` must be a valid handle created by [`crate::ravia_surface_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_destroy_buffer(
    surface: *mut RaviaSurface,
    handle: RaviaGpuBufferHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live surface pointer checked above.
        let surf = unsafe { &mut *surface };
        surf.renderer_mut().destroy_viewport_buffer(handle)
    }))
}

/// Executes a batched custom offscreen render pass on a live surface.
///
/// # Safety
/// `surface` and `pass_desc` must be valid, aligned, non-null pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_execute_pass(
    surface: *mut RaviaSurface,
    handle: RaviaViewportHandle,
    pass_desc: *const RaviaViewportPassDesc,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live surface pointer checked above.
        let surf = unsafe { &mut *surface };
        // SAFETY: Delegated helper validates `pass_desc` and its command/uniform slices.
        unsafe { viewport_execute_pass_impl(surf.renderer_mut(), handle, pass_desc) }
    }))
}

/// Configures the offscreen viewport VRAM byte budget (`MaxViewportBytes`) on a live surface.
///
/// # Safety
/// `surface` must be a valid handle created by [`crate::ravia_surface_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_set_budget(
    surface: *mut RaviaSurface,
    max_bytes: u64,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live surface pointer checked above.
        let surf = unsafe { &mut *surface };
        surf.renderer_mut().set_viewport_budget(max_bytes);
        Ok(())
    }))
}

/// Purges offscreen viewport textures on a live surface (mobile background / critical memory hook).
///
/// # Safety
/// `surface` must be a valid handle created by [`crate::ravia_surface_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_purge(
    surface: *mut RaviaSurface,
    aggressive: u8,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live surface pointer checked above.
        let surf = unsafe { &mut *surface };
        surf.renderer_mut().purge_viewports(aggressive != 0);
        Ok(())
    }))
}

/// Queries offscreen viewport telemetry on a live surface.
///
/// # Safety
/// `surface` and `out_stats` must be valid, aligned, non-null pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_get_stats(
    surface: *mut RaviaSurface,
    out_stats: *mut RaviaViewportStats,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live surface pointer checked above.
        let surf = unsafe { &*surface };
        // SAFETY: Delegated helper validates `out_stats`.
        unsafe { viewport_get_stats_impl(surf.renderer(), out_stats) }
    }))
}

// ---------------------------------------------------------------------------
// Headless (`RaviaHeadless`) Viewport FFI Entrypoints
// ---------------------------------------------------------------------------

/// Creates a logical offscreen viewport target on a headless renderer.
///
/// # Safety
/// `headless`, `options`, and `out_handle` must be valid, aligned, non-null pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_create(
    headless: *mut RaviaHeadless,
    options: *const RaviaViewportOptions,
    out_handle: *mut RaviaViewportHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live headless handle checked above.
        let renderer = unsafe { &mut *headless };
        // SAFETY: Delegated helper validates `options` and `out_handle`.
        unsafe { viewport_create_impl(renderer.renderer_mut(), options, out_handle) }
    }))
}

/// Allocates or resizes an offscreen viewport texture on a headless renderer.
///
/// # Safety
/// `headless` must be a valid handle created by [`crate::ravia_headless_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_resize(
    headless: *mut RaviaHeadless,
    handle: RaviaViewportHandle,
    physical_width: u32,
    physical_height: u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live headless handle checked above.
        let renderer = unsafe { &mut *headless };
        renderer
            .renderer_mut()
            .resize_viewport(handle, physical_width, physical_height)
    }))
}

/// Destroys an offscreen viewport handle on a headless renderer.
///
/// # Safety
/// `headless` must be a valid handle created by [`crate::ravia_headless_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_destroy(
    headless: *mut RaviaHeadless,
    handle: RaviaViewportHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live headless handle checked above.
        let renderer = unsafe { &mut *headless };
        renderer.renderer_mut().destroy_viewport(handle)
    }))
}

/// Compiles and registers a custom WGSL render pipeline on a headless renderer.
///
/// # Safety
/// `headless`, `desc`, and `out_handle` must be valid, aligned, non-null pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_create_pipeline(
    headless: *mut RaviaHeadless,
    desc: *const RaviaGpuPipelineDesc,
    out_handle: *mut RaviaGpuPipelineHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live headless handle checked above.
        let renderer = unsafe { &mut *headless };
        // SAFETY: Delegated helper validates `desc` and `out_handle`.
        unsafe { viewport_create_pipeline_impl(renderer.renderer_mut(), desc, out_handle) }
    }))
}

/// Destroys a custom WGSL render pipeline on a headless renderer.
///
/// # Safety
/// `headless` must be a valid handle created by [`crate::ravia_headless_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_destroy_pipeline(
    headless: *mut RaviaHeadless,
    handle: RaviaGpuPipelineHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live headless handle checked above.
        let renderer = unsafe { &mut *headless };
        renderer.renderer_mut().destroy_viewport_pipeline(handle)
    }))
}

/// Creates a persistent GPU vertex or index buffer on a headless renderer.
///
/// # Safety
/// `headless` and `out_handle` must be non-null and aligned; when `initial_len > 0`, `initial_data`
/// must point to `initial_len` readable bytes.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_create_buffer(
    headless: *mut RaviaHeadless,
    usage: u32,
    size_bytes: u32,
    initial_data: *const u8,
    initial_len: u32,
    out_handle: *mut RaviaGpuBufferHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live headless handle checked above.
        let renderer = unsafe { &mut *headless };
        // SAFETY: Delegated helper validates buffer pointers and lengths.
        unsafe {
            viewport_create_buffer_impl(
                renderer.renderer_mut(),
                usage,
                size_bytes,
                initial_data,
                initial_len,
                out_handle,
            )
        }
    }))
}

/// Updates a 4-byte-aligned byte slice of a GPU vertex/index buffer on a headless renderer.
///
/// # Safety
/// `headless` must be valid; when `data_len > 0`, `data` must point to `data_len` readable bytes.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_update_buffer(
    headless: *mut RaviaHeadless,
    handle: RaviaGpuBufferHandle,
    offset_bytes: u32,
    data: *const u8,
    data_len: u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live headless handle checked above.
        let renderer = unsafe { &*headless };
        // SAFETY: Delegated helper validates `data` and `data_len`.
        unsafe {
            viewport_update_buffer_impl(renderer.renderer(), handle, offset_bytes, data, data_len)
        }
    }))
}

/// Destroys a GPU vertex/index buffer on a headless renderer.
///
/// # Safety
/// `headless` must be a valid handle created by [`crate::ravia_headless_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_destroy_buffer(
    headless: *mut RaviaHeadless,
    handle: RaviaGpuBufferHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live headless handle checked above.
        let renderer = unsafe { &mut *headless };
        renderer.renderer_mut().destroy_viewport_buffer(handle)
    }))
}

/// Executes a batched custom offscreen render pass on a headless renderer.
///
/// # Safety
/// `headless` and `pass_desc` must be valid, aligned, non-null pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_execute_pass(
    headless: *mut RaviaHeadless,
    handle: RaviaViewportHandle,
    pass_desc: *const RaviaViewportPassDesc,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live headless handle checked above.
        let renderer = unsafe { &mut *headless };
        // SAFETY: Delegated helper validates `pass_desc` and its command/uniform slices.
        unsafe { viewport_execute_pass_impl(renderer.renderer_mut(), handle, pass_desc) }
    }))
}

/// Configures the offscreen viewport VRAM byte budget (`MaxViewportBytes`) on a headless renderer.
///
/// # Safety
/// `headless` must be a valid handle created by [`crate::ravia_headless_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_set_budget(
    headless: *mut RaviaHeadless,
    max_bytes: u64,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live headless handle checked above.
        let renderer = unsafe { &mut *headless };
        renderer.renderer_mut().set_viewport_budget(max_bytes);
        Ok(())
    }))
}

/// Purges offscreen viewport textures on a headless renderer.
///
/// # Safety
/// `headless` must be a valid handle created by [`crate::ravia_headless_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_purge(
    headless: *mut RaviaHeadless,
    aggressive: u8,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live headless handle checked above.
        let renderer = unsafe { &mut *headless };
        renderer.renderer_mut().purge_viewports(aggressive != 0);
        Ok(())
    }))
}

/// Queries offscreen viewport telemetry on a headless renderer.
///
/// # Safety
/// `headless` and `out_stats` must be valid, aligned, non-null pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_get_stats(
    headless: *mut RaviaHeadless,
    out_stats: *mut RaviaViewportStats,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live headless handle checked above.
        let renderer = unsafe { &*headless };
        // SAFETY: Delegated helper validates `out_stats`.
        unsafe { viewport_get_stats_impl(renderer.renderer(), out_stats) }
    }))
}
