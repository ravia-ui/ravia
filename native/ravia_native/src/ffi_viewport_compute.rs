//! Panic-safe C ABI entrypoints for `<GpuViewport>` WGSL Compute (`FX6`) and opt-in Apple Metal
//! Extended Dynamic Range (`Rgba16Float`) swapchain introspection.

use std::panic::AssertUnwindSafe;

use crate::abi::{ffi_catch, RaviaStatus};
use crate::abi_viewport::{
    RaviaGpuComputeDispatchCmd, RaviaGpuComputePipelineDesc, RaviaGpuComputePipelineHandle,
};
use crate::gpu::{RaviaHeadless, RaviaSurface, SharedRenderer};

#[inline]
fn is_non_null_aligned<T>(ptr: *const T) -> bool {
    !ptr.is_null() && ptr.is_aligned()
}

unsafe fn viewport_supports_compute_impl(
    renderer: &SharedRenderer,
    out_supported: *mut u8,
) -> Result<(), RaviaStatus> {
    if !is_non_null_aligned(out_supported.cast_const()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null aligned output pointer verified above.
    unsafe {
        *out_supported = u8::from(renderer.viewport_supports_compute());
    }
    Ok(())
}

unsafe fn viewport_create_compute_pipeline_impl(
    renderer: &mut SharedRenderer,
    desc: *const RaviaGpuComputePipelineDesc,
    out_handle: *mut RaviaGpuComputePipelineHandle,
) -> Result<(), RaviaStatus> {
    if !is_non_null_aligned(desc) || !is_non_null_aligned(out_handle.cast_const()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null aligned descriptor pointer verified above.
    let desc_ref = unsafe { &*desc };
    let handle = renderer.create_viewport_compute_pipeline(desc_ref)?;
    // SAFETY: Non-null aligned output handle pointer verified above.
    unsafe {
        *out_handle = handle;
    }
    Ok(())
}

unsafe fn viewport_dispatch_compute_impl(
    renderer: &mut SharedRenderer,
    cmd: *const RaviaGpuComputeDispatchCmd,
    inline_uniforms: *const u8,
    inline_uniform_len: u32,
) -> Result<(), RaviaStatus> {
    if !is_non_null_aligned(cmd) {
        return Err(RaviaStatus::NullPointer);
    }
    let uniforms = if inline_uniform_len == 0 {
        &[]
    } else {
        if inline_uniforms.is_null() {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null pointer and caller guarantees `inline_uniform_len` readable bytes.
        unsafe { std::slice::from_raw_parts(inline_uniforms, inline_uniform_len as usize) }
    };
    // SAFETY: Non-null aligned command pointer verified above.
    let cmd_ref = unsafe { &*cmd };
    renderer.dispatch_viewport_compute(cmd_ref, uniforms)
}

/// Queries whether the GPU device backing `surface` supports WGSL compute shaders (`out_supported` = `0` or `1`).
///
/// # Safety
/// `surface` must be a valid handle from `ravia_surface_create`, and `out_supported` must be non-null.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_supports_compute(
    surface: *const RaviaSurface,
    out_supported: *mut u8,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned surface pointer.
        let s = unsafe { &*surface };
        // SAFETY: Output pointer validated inside helper.
        unsafe { viewport_supports_compute_impl(s.renderer(), out_supported) }
    }))
}

/// Compiles and registers a custom WGSL compute pipeline on `surface`'s shared GPU device.
///
/// # Safety
/// `surface`, `desc`, and `out_handle` must be valid aligned non-null pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_create_compute_pipeline(
    surface: *mut RaviaSurface,
    desc: *const RaviaGpuComputePipelineDesc,
    out_handle: *mut RaviaGpuComputePipelineHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned surface pointer.
        let s = unsafe { &mut *surface };
        // SAFETY: Descriptor and output pointers validated inside helper.
        unsafe { viewport_create_compute_pipeline_impl(s.renderer_mut(), desc, out_handle) }
    }))
}

/// Destroys a previously compiled custom WGSL compute pipeline on `surface`.
///
/// # Safety
/// `surface` must be a valid handle from `ravia_surface_create`.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_destroy_compute_pipeline(
    surface: *mut RaviaSurface,
    handle: RaviaGpuComputePipelineHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned surface pointer.
        let s = unsafe { &mut *surface };
        s.renderer_mut().destroy_viewport_compute_pipeline(handle)
    }))
}

/// Immediately dispatches a custom WGSL compute shader on `surface`'s shared GPU device.
///
/// # Safety
/// `surface` and `cmd` must be valid aligned non-null pointers; `inline_uniforms` must point to
/// `inline_uniform_len` readable bytes when `inline_uniform_len > 0`.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_dispatch_compute(
    surface: *mut RaviaSurface,
    cmd: *const RaviaGpuComputeDispatchCmd,
    inline_uniforms: *const u8,
    inline_uniform_len: u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned surface pointer.
        let s = unsafe { &mut *surface };
        // SAFETY: Command and inline uniform slices validated inside helper.
        unsafe {
            viewport_dispatch_compute_impl(
                s.renderer_mut(),
                cmd,
                inline_uniforms,
                inline_uniform_len,
            )
        }
    }))
}

/// Queries whether the GPU device backing `headless` supports WGSL compute shaders (`out_supported` = `0` or `1`).
///
/// # Safety
/// `headless` must be a valid handle from `ravia_headless_create`, and `out_supported` must be non-null.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_supports_compute(
    headless: *const RaviaHeadless,
    out_supported: *mut u8,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned headless pointer.
        let h = unsafe { &*headless };
        // SAFETY: Output pointer validated inside helper.
        unsafe { viewport_supports_compute_impl(h.renderer(), out_supported) }
    }))
}

/// Compiles and registers a custom WGSL compute pipeline on `headless`'s shared GPU device.
///
/// # Safety
/// `headless`, `desc`, and `out_handle` must be valid aligned non-null pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_create_compute_pipeline(
    headless: *mut RaviaHeadless,
    desc: *const RaviaGpuComputePipelineDesc,
    out_handle: *mut RaviaGpuComputePipelineHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned headless pointer.
        let h = unsafe { &mut *headless };
        // SAFETY: Descriptor and output pointers validated inside helper.
        unsafe { viewport_create_compute_pipeline_impl(h.renderer_mut(), desc, out_handle) }
    }))
}

/// Destroys a previously compiled custom WGSL compute pipeline on `headless`.
///
/// # Safety
/// `headless` must be a valid handle from `ravia_headless_create`.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_destroy_compute_pipeline(
    headless: *mut RaviaHeadless,
    handle: RaviaGpuComputePipelineHandle,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned headless pointer.
        let h = unsafe { &mut *headless };
        h.renderer_mut().destroy_viewport_compute_pipeline(handle)
    }))
}

/// Immediately dispatches a custom WGSL compute shader on `headless`'s shared GPU device.
///
/// # Safety
/// `headless` and `cmd` must be valid aligned non-null pointers; `inline_uniforms` must point to
/// `inline_uniform_len` readable bytes when `inline_uniform_len > 0`.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_dispatch_compute(
    headless: *mut RaviaHeadless,
    cmd: *const RaviaGpuComputeDispatchCmd,
    inline_uniforms: *const u8,
    inline_uniform_len: u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned headless pointer.
        let h = unsafe { &mut *headless };
        // SAFETY: Command and inline uniform slices validated inside helper.
        unsafe {
            viewport_dispatch_compute_impl(
                h.renderer_mut(),
                cmd,
                inline_uniforms,
                inline_uniform_len,
            )
        }
    }))
}

/// Queries whether `surface` was configured with a live `Rgba16Float` Extended Dynamic Range (EDR)
/// swapchain (`out_edr_active` = `1`) or standard 8-bit SDR (`0`).
///
/// # Safety
/// `surface` must be a valid handle from `ravia_surface_create`, and `out_edr_active` must be non-null.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_is_edr_active(
    surface: *const RaviaSurface,
    out_edr_active: *mut u8,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface) || !is_non_null_aligned(out_edr_active.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Validated non-null aligned pointers.
        unsafe {
            *out_edr_active = u8::from((*surface).is_edr_active());
        }
        Ok(())
    }))
}
