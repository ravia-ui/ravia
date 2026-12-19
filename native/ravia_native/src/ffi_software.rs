//! `M14` Software Rendering Fallback & Adapter-Selection Report C-ABI entrypoints.
//!
//! All symbols remain exported across default, `--no-default-features`, and mobile builds so
//! C# `NativeAOT` `<DirectPInvoke Include="ravia_native" />` links cleanly everywhere. Pointer,
//! alignment, and scalar-bound validation always executes before returning [`RaviaStatus::Unsupported`].

use std::ffi::c_void;
use std::panic::AssertUnwindSafe;

use crate::abi::{
    ffi_catch, validate_frame_packet, FramePacket, RaviaImageCacheStats, RaviaRenderStats,
    RaviaStatus, RaviaSurfaceDesc, ThemePalette,
};
use crate::abi_m14::{
    checked_cpu_buffer_bytes, validate_software_renderer_options, validate_surface_adapter_flags,
    RaviaAdapterAttemptInfo, RaviaCpuPixelBufferView, RaviaGpuSelectionReport,
    RaviaNativeRendererCapabilities, RaviaSoftwareRendererOptions,
    ADAPTER_ATTEMPT_FLAG_FALLBACK_ADAPTER, ADAPTER_ATTEMPT_FLAG_SUCCEEDED,
    FAILURE_STAGE_ADAPTER_ENUMERATION, FAILURE_STAGE_DEVICE_CREATION, FAILURE_STAGE_NONE,
    FAILURE_STAGE_SURFACE_CREATION, RENDERER_BACKEND_HARDWARE_GPU,
    RENDERER_BACKEND_SYSTEM_SOFTWARE_GPU, RENDERER_BACKEND_UNKNOWN,
    SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER,
};
use crate::gpu::{RaviaHeadless, RaviaSurface};
use crate::layout::RaviaContext;
#[cfg(any(
    all(
        feature = "software-renderer",
        not(any(target_os = "ios", target_os = "android"))
    ),
    feature = "mobile-software-renderer"
))]
use crate::software::RaviaSoftware;
use crate::{is_non_null_aligned, is_null_or_aligned};

/// Queries compile-time and runtime software/GPU renderer capabilities of this native library.
///
/// # Safety
/// `out_caps` must be a valid, non-null, aligned writable pointer.
#[no_mangle]
pub unsafe extern "C" fn ravia_renderer_query_capabilities(
    out_caps: *mut RaviaNativeRendererCapabilities,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(out_caps.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: `out_caps` was verified non-null and aligned above.
        unsafe {
            *out_caps = RaviaNativeRendererCapabilities::current();
        }
        Ok(())
    }))
}

fn validate_report_buffers(
    attempts_out: *mut RaviaAdapterAttemptInfo,
    attempts_cap: u32,
    out_report: *mut RaviaGpuSelectionReport,
) -> Result<(), RaviaStatus> {
    if !is_null_or_aligned(out_report.cast_const()) {
        return Err(RaviaStatus::NullPointer);
    }
    if attempts_cap > 0 {
        if !is_non_null_aligned(attempts_out.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
    } else if !is_null_or_aligned(attempts_out.cast_const()) {
        return Err(RaviaStatus::NullPointer);
    }
    Ok(())
}

unsafe fn write_single_attempt_report(
    attempts_out: *mut RaviaAdapterAttemptInfo,
    attempts_cap: u32,
    out_report: *mut RaviaGpuSelectionReport,
    attempt: RaviaAdapterAttemptInfo,
    selected_backend_kind: u32,
    failure_stage: u32,
) {
    let written = if attempts_cap > 0 && !attempts_out.is_null() {
        // SAFETY: Caller verified `attempts_out` is non-null, aligned, and has capacity >= 1.
        unsafe {
            *attempts_out = attempt;
        }
        1
    } else {
        0
    };
    if !out_report.is_null() {
        // SAFETY: Caller verified `out_report` is non-null and aligned.
        unsafe {
            *out_report = RaviaGpuSelectionReport {
                selected_backend_kind,
                failure_stage,
                attempt_count: written,
                selected_wgpu_device_type: if selected_backend_kind == RENDERER_BACKEND_UNKNOWN {
                    0
                } else {
                    attempt.wgpu_device_type
                },
                selected_vendor_id: if selected_backend_kind == RENDERER_BACKEND_UNKNOWN {
                    0
                } else {
                    attempt.vendor_id
                },
                selected_device_id: if selected_backend_kind == RENDERER_BACKEND_UNKNOWN {
                    0
                } else {
                    attempt.device_id
                },
            };
        }
    }
}

/// Creates a live GPU swapchain surface while recording structured adapter-selection attempts.
///
/// In `M14.0`, validates adapter flags and delegates hardware creation to [`RaviaSurface::create`];
/// `A7b` expands this entrypoint with bounded multi-adapter and system-software (`wgpu` fallback)
/// enumeration.
///
/// # Safety
/// `desc` and `out_surface` must be valid non-null aligned pointers. When `attempts_cap > 0`,
/// `attempts_out` must point to at least `attempts_cap` writable [`RaviaAdapterAttemptInfo`] items.
/// `out_report` may be null.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_create_with_report(
    desc: *const RaviaSurfaceDesc,
    attempts_out: *mut RaviaAdapterAttemptInfo,
    attempts_cap: u32,
    out_report: *mut RaviaGpuSelectionReport,
    out_surface: *mut *mut RaviaSurface,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(desc) || !is_non_null_aligned(out_surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        validate_report_buffers(attempts_out, attempts_cap, out_report)?;
        // SAFETY: `desc` verified non-null and aligned above.
        let desc_ref = unsafe { &*desc };
        validate_surface_adapter_flags(desc_ref.flags)?;

        if (desc_ref.flags & SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER) != 0 {
            let attempt = RaviaAdapterAttemptInfo {
                attempt_index: 0,
                backend_kind: RENDERER_BACKEND_SYSTEM_SOFTWARE_GPU,
                failure_stage: FAILURE_STAGE_ADAPTER_ENUMERATION,
                status: RaviaStatus::Unsupported as u32,
                wgpu_device_type: 4,
                vendor_id: 0,
                device_id: 0,
                flags: ADAPTER_ATTEMPT_FLAG_FALLBACK_ADAPTER,
            };
            // SAFETY: Report buffers validated above.
            unsafe {
                write_single_attempt_report(
                    attempts_out,
                    attempts_cap,
                    out_report,
                    attempt,
                    RENDERER_BACKEND_UNKNOWN,
                    FAILURE_STAGE_ADAPTER_ENUMERATION,
                );
            }
            return Err(RaviaStatus::Unsupported);
        }

        // SAFETY: Caller guarantees OS layer handle validity for surface lifetime.
        match unsafe { RaviaSurface::create(desc_ref) } {
            Ok(surface) => {
                let attempt = RaviaAdapterAttemptInfo {
                    attempt_index: 0,
                    backend_kind: RENDERER_BACKEND_HARDWARE_GPU,
                    failure_stage: FAILURE_STAGE_NONE,
                    status: RaviaStatus::Ok as u32,
                    wgpu_device_type: 0,
                    vendor_id: 0,
                    device_id: 0,
                    flags: ADAPTER_ATTEMPT_FLAG_SUCCEEDED,
                };
                // SAFETY: `out_surface` and report buffers validated above.
                unsafe {
                    *out_surface = Box::into_raw(Box::new(surface));
                    write_single_attempt_report(
                        attempts_out,
                        attempts_cap,
                        out_report,
                        attempt,
                        RENDERER_BACKEND_HARDWARE_GPU,
                        FAILURE_STAGE_NONE,
                    );
                }
                Ok(())
            }
            Err(status) => {
                let stage = if status == RaviaStatus::InvalidArgument {
                    FAILURE_STAGE_SURFACE_CREATION
                } else {
                    FAILURE_STAGE_DEVICE_CREATION
                };
                let attempt = RaviaAdapterAttemptInfo {
                    attempt_index: 0,
                    backend_kind: RENDERER_BACKEND_HARDWARE_GPU,
                    failure_stage: stage,
                    status: status as u32,
                    wgpu_device_type: 0,
                    vendor_id: 0,
                    device_id: 0,
                    flags: 0,
                };
                // SAFETY: Report buffers validated above.
                unsafe {
                    write_single_attempt_report(
                        attempts_out,
                        attempts_cap,
                        out_report,
                        attempt,
                        RENDERER_BACKEND_UNKNOWN,
                        stage,
                    );
                }
                Err(status)
            }
        }
    }))
}

/// Creates a headless GPU renderer while recording structured adapter-selection attempts.
///
/// In `M14.0`, validates adapter flags and delegates hardware creation to [`RaviaHeadless::create`];
/// `A7b` expands this entrypoint with bounded multi-adapter and system-software enumeration.
///
/// # Safety
/// `out_headless` must be a valid non-null aligned pointer. When `attempts_cap > 0`, `attempts_out`
/// must point to at least `attempts_cap` writable [`RaviaAdapterAttemptInfo`] items. `out_report`
/// may be null.
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_create_with_report(
    width: u32,
    height: u32,
    flags: u32,
    attempts_out: *mut RaviaAdapterAttemptInfo,
    attempts_cap: u32,
    out_report: *mut RaviaGpuSelectionReport,
    out_headless: *mut *mut RaviaHeadless,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(out_headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        validate_report_buffers(attempts_out, attempts_cap, out_report)?;
        validate_surface_adapter_flags(flags)?;
        if width == 0 || height == 0 {
            return Err(RaviaStatus::InvalidArgument);
        }

        if (flags & SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER) != 0 {
            let attempt = RaviaAdapterAttemptInfo {
                attempt_index: 0,
                backend_kind: RENDERER_BACKEND_SYSTEM_SOFTWARE_GPU,
                failure_stage: FAILURE_STAGE_ADAPTER_ENUMERATION,
                status: RaviaStatus::Unsupported as u32,
                wgpu_device_type: 4,
                vendor_id: 0,
                device_id: 0,
                flags: ADAPTER_ATTEMPT_FLAG_FALLBACK_ADAPTER,
            };
            // SAFETY: Report buffers validated above.
            unsafe {
                write_single_attempt_report(
                    attempts_out,
                    attempts_cap,
                    out_report,
                    attempt,
                    RENDERER_BACKEND_UNKNOWN,
                    FAILURE_STAGE_ADAPTER_ENUMERATION,
                );
            }
            return Err(RaviaStatus::Unsupported);
        }

        match RaviaHeadless::create(width, height) {
            Ok(headless) => {
                let attempt = RaviaAdapterAttemptInfo {
                    attempt_index: 0,
                    backend_kind: RENDERER_BACKEND_HARDWARE_GPU,
                    failure_stage: FAILURE_STAGE_NONE,
                    status: RaviaStatus::Ok as u32,
                    wgpu_device_type: 0,
                    vendor_id: 0,
                    device_id: 0,
                    flags: ADAPTER_ATTEMPT_FLAG_SUCCEEDED,
                };
                // SAFETY: `out_headless` and report buffers validated above.
                unsafe {
                    *out_headless = Box::into_raw(Box::new(headless));
                    write_single_attempt_report(
                        attempts_out,
                        attempts_cap,
                        out_report,
                        attempt,
                        RENDERER_BACKEND_HARDWARE_GPU,
                        FAILURE_STAGE_NONE,
                    );
                }
                Ok(())
            }
            Err(status) => {
                let attempt = RaviaAdapterAttemptInfo {
                    attempt_index: 0,
                    backend_kind: RENDERER_BACKEND_HARDWARE_GPU,
                    failure_stage: FAILURE_STAGE_DEVICE_CREATION,
                    status: status as u32,
                    wgpu_device_type: 0,
                    vendor_id: 0,
                    device_id: 0,
                    flags: 0,
                };
                // SAFETY: Report buffers validated above.
                unsafe {
                    write_single_attempt_report(
                        attempts_out,
                        attempts_cap,
                        out_report,
                        attempt,
                        RENDERER_BACKEND_UNKNOWN,
                        FAILURE_STAGE_DEVICE_CREATION,
                    );
                }
                Err(status)
            }
        }
    }))
}

/// Creates a built-in CPU software renderer (or returns [`RaviaStatus::Unsupported`] when
/// compiled without the software renderer feature).
///
/// # Safety
/// `options` and `out_renderer` must be valid non-null aligned pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_software_create(
    options: *const RaviaSoftwareRendererOptions,
    out_renderer: *mut *mut c_void,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(options) || !is_non_null_aligned(out_renderer.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: `options` verified non-null and aligned above.
        let opts = unsafe { &*options };
        let _ = validate_software_renderer_options(opts)?;
        // SAFETY: `out_renderer` verified non-null and aligned above.
        unsafe {
            *out_renderer = std::ptr::null_mut();
        }
        #[cfg(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        ))]
        {
            let sw = RaviaSoftware::create(opts)?;
            // SAFETY: `out_renderer` verified non-null and aligned above.
            unsafe {
                *out_renderer = Box::into_raw(Box::new(sw)).cast::<c_void>();
            }
            Ok(())
        }
        #[cfg(not(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        )))]
        {
            Err(RaviaStatus::Unsupported)
        }
    }))
}

/// Resizes a built-in CPU software renderer's backing framebuffer.
///
/// # Safety
/// `renderer` must be a valid handle created by [`ravia_software_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_software_resize(
    renderer: *mut c_void,
    width: u32,
    height: u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        #[cfg(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        ))]
        {
            let sw_ptr = renderer.cast::<RaviaSoftware>();
            if !is_non_null_aligned(sw_ptr.cast_const()) {
                return Err(RaviaStatus::NullPointer);
            }
            let _ = checked_cpu_buffer_bytes(width, height)?;
            // SAFETY: `sw_ptr` verified non-null and aligned above; all scalars validated first.
            let sw = unsafe { &mut *sw_ptr };
            sw.resize(width, height)
        }
        #[cfg(not(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        )))]
        {
            if renderer.is_null() {
                return Err(RaviaStatus::NullPointer);
            }
            let _ = checked_cpu_buffer_bytes(width, height)?;
            Err(RaviaStatus::Unsupported)
        }
    }))
}

/// Updates the active [`ThemePalette`] on a built-in CPU software renderer.
///
/// # Safety
/// `renderer` and `palette` must be valid non-null aligned pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_software_set_theme(
    renderer: *mut c_void,
    palette: *const ThemePalette,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        #[cfg(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        ))]
        {
            let sw_ptr = renderer.cast::<RaviaSoftware>();
            if !is_non_null_aligned(sw_ptr.cast_const()) || !is_non_null_aligned(palette) {
                return Err(RaviaStatus::NullPointer);
            }
            // SAFETY: Both `sw_ptr` and `palette` verified non-null and aligned above.
            let sw = unsafe { &mut *sw_ptr };
            let pal = unsafe { &*palette };
            sw.set_theme(pal);
            Ok(())
        }
        #[cfg(not(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        )))]
        {
            if renderer.is_null() || !is_non_null_aligned(palette) {
                return Err(RaviaStatus::NullPointer);
            }
            Err(RaviaStatus::Unsupported)
        }
    }))
}

/// Computes layout and renders a [`FramePacket`] into a built-in CPU software renderer.
///
/// # Safety
/// `renderer`, `context`, and `packet` must be valid non-null aligned pointers; `palette` and
/// `out_stats` may be null.
#[no_mangle]
pub unsafe extern "C" fn ravia_software_render_frame(
    renderer: *mut c_void,
    context: *mut RaviaContext,
    packet: *const FramePacket,
    palette: *const ThemePalette,
    out_stats: *mut RaviaRenderStats,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        #[cfg(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        ))]
        {
            let sw_ptr = renderer.cast::<RaviaSoftware>();
            if !is_non_null_aligned(sw_ptr.cast_const())
                || !is_non_null_aligned(context.cast_const())
                || !is_null_or_aligned(palette)
                || !is_null_or_aligned(out_stats.cast_const())
            {
                return Err(RaviaStatus::NullPointer);
            }
            // SAFETY: Validates packet pointers, alignment, tree bounds, and UTF-8 before deref.
            let mut validated = unsafe { validate_frame_packet(packet)? };
            // SAFETY: All pointers validated non-null/aligned (or null-checked) above.
            let sw = unsafe { &mut *sw_ptr };
            let ctx = unsafe { &mut *context };
            let pal = if palette.is_null() {
                None
            } else {
                Some(unsafe { &*palette })
            };
            let stats = sw.render_frame(ctx, &mut validated, pal)?;
            if !out_stats.is_null() {
                // SAFETY: `out_stats` verified non-null and aligned above.
                unsafe {
                    *out_stats = stats;
                }
            }
            Ok(())
        }
        #[cfg(not(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        )))]
        {
            if renderer.is_null()
                || !is_non_null_aligned(context.cast_const())
                || !is_null_or_aligned(palette)
                || !is_null_or_aligned(out_stats.cast_const())
            {
                return Err(RaviaStatus::NullPointer);
            }
            // SAFETY: Validates packet pointers, alignment, tree bounds, and UTF-8.
            let _validated = unsafe { validate_frame_packet(packet)? };
            Err(RaviaStatus::Unsupported)
        }
    }))
}

/// Acquires a read-only lease view over the CPU renderer's latest rendered pixels.
///
/// # Safety
/// `renderer` and `out_view` must be valid non-null aligned pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_software_acquire_pixels(
    renderer: *mut c_void,
    out_view: *mut RaviaCpuPixelBufferView,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        #[cfg(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        ))]
        {
            let sw_ptr = renderer.cast::<RaviaSoftware>();
            if !is_non_null_aligned(sw_ptr.cast_const())
                || !is_non_null_aligned(out_view.cast_const())
            {
                return Err(RaviaStatus::NullPointer);
            }
            // SAFETY: `sw_ptr` and `out_view` verified non-null and aligned above.
            let sw = unsafe { &mut *sw_ptr };
            let view = sw.acquire_pixels()?;
            unsafe {
                *out_view = view;
            }
            Ok(())
        }
        #[cfg(not(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        )))]
        {
            if renderer.is_null() || !is_non_null_aligned(out_view.cast_const()) {
                return Err(RaviaStatus::NullPointer);
            }
            Err(RaviaStatus::Unsupported)
        }
    }))
}

/// Releases an active CPU pixel lease acquired via [`ravia_software_acquire_pixels`].
///
/// # Safety
/// `renderer` must be a valid handle created by [`ravia_software_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_software_release_pixels(renderer: *mut c_void) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        #[cfg(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        ))]
        {
            let sw_ptr = renderer.cast::<RaviaSoftware>();
            if !is_non_null_aligned(sw_ptr.cast_const()) {
                return Err(RaviaStatus::NullPointer);
            }
            // SAFETY: `sw_ptr` verified non-null and aligned above.
            let sw = unsafe { &mut *sw_ptr };
            sw.release_pixels();
            Ok(())
        }
        #[cfg(not(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        )))]
        {
            if renderer.is_null() {
                return Err(RaviaStatus::NullPointer);
            }
            Err(RaviaStatus::Unsupported)
        }
    }))
}

/// Copies the latest CPU frame as tightly packed straight sRGB `RGBA8` bytes (or queries
/// dimensions when `out_rgba` is null and `out_rgba_len == 0`).
///
/// # Safety
/// `renderer` must be non-null; `out_width` and `out_height` may be null. When `out_rgba` is
/// non-null, it must point to at least `out_rgba_len` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn ravia_software_copy_rgba8(
    renderer: *mut c_void,
    out_rgba: *mut u8,
    out_rgba_len: u32,
    out_width: *mut u32,
    out_height: *mut u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        #[cfg(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        ))]
        {
            let sw_ptr = renderer.cast::<RaviaSoftware>();
            if !is_non_null_aligned(sw_ptr.cast_const())
                || !is_null_or_aligned(out_width.cast_const())
                || !is_null_or_aligned(out_height.cast_const())
            {
                return Err(RaviaStatus::NullPointer);
            }
            if out_rgba.is_null() && out_rgba_len > 0 {
                return Err(RaviaStatus::NullPointer);
            }
            // SAFETY: All pointers validated above before dereferencing `sw_ptr`.
            let sw = unsafe { &*sw_ptr };
            if !out_width.is_null() {
                // SAFETY: `out_width` verified aligned above.
                unsafe {
                    *out_width = sw.width();
                }
            }
            if !out_height.is_null() {
                // SAFETY: `out_height` verified aligned above.
                unsafe {
                    *out_height = sw.height();
                }
            }
            let dst = if out_rgba.is_null() && out_rgba_len == 0 {
                None
            } else if out_rgba_len == 0 {
                Some(&mut [][..])
            } else {
                // SAFETY: Caller guarantees `out_rgba` points to `out_rgba_len` writable bytes.
                Some(unsafe { std::slice::from_raw_parts_mut(out_rgba, out_rgba_len as usize) })
            };
            sw.copy_rgba8(dst)
        }
        #[cfg(not(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        )))]
        {
            if renderer.is_null()
                || !is_null_or_aligned(out_width.cast_const())
                || !is_null_or_aligned(out_height.cast_const())
            {
                return Err(RaviaStatus::NullPointer);
            }
            if out_rgba.is_null() && out_rgba_len > 0 {
                return Err(RaviaStatus::NullPointer);
            }
            Err(RaviaStatus::Unsupported)
        }
    }))
}

/// Updates the bounded CPU image cache byte budget.
///
/// # Safety
/// `renderer` must be a valid non-null handle created by [`ravia_software_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_software_set_image_cache_budget(
    renderer: *mut c_void,
    max_bytes: u64,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        #[cfg(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        ))]
        {
            let sw_ptr = renderer.cast::<RaviaSoftware>();
            if !is_non_null_aligned(sw_ptr.cast_const()) {
                return Err(RaviaStatus::NullPointer);
            }
            // SAFETY: `sw_ptr` verified non-null and aligned above.
            let sw = unsafe { &mut *sw_ptr };
            sw.set_image_cache_budget(max_bytes);
            Ok(())
        }
        #[cfg(not(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        )))]
        {
            let _ = max_bytes;
            if renderer.is_null() {
                return Err(RaviaStatus::NullPointer);
            }
            Err(RaviaStatus::Unsupported)
        }
    }))
}

/// Trims the CPU image cache and records evicted handles back to `context`.
///
/// # Safety
/// `renderer` and `context` must be valid non-null aligned pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_software_trim_image_cache(
    renderer: *mut c_void,
    context: *mut RaviaContext,
    aggressive: u8,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        #[cfg(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        ))]
        {
            let sw_ptr = renderer.cast::<RaviaSoftware>();
            if !is_non_null_aligned(sw_ptr.cast_const())
                || !is_non_null_aligned(context.cast_const())
            {
                return Err(RaviaStatus::NullPointer);
            }
            // SAFETY: Both `sw_ptr` and `context` verified non-null and aligned above.
            let sw = unsafe { &mut *sw_ptr };
            let ctx = unsafe { &mut *context };
            sw.trim_image_cache(ctx, aggressive != 0);
            Ok(())
        }
        #[cfg(not(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        )))]
        {
            let _ = aggressive;
            if renderer.is_null() || !is_non_null_aligned(context.cast_const()) {
                return Err(RaviaStatus::NullPointer);
            }
            Err(RaviaStatus::Unsupported)
        }
    }))
}

/// Queries bounded CPU image cache telemetry.
///
/// # Safety
/// `renderer` and `out_stats` must be valid non-null aligned pointers.
#[no_mangle]
pub unsafe extern "C" fn ravia_software_get_image_cache_stats(
    renderer: *mut c_void,
    out_stats: *mut RaviaImageCacheStats,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        #[cfg(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        ))]
        {
            let sw_ptr = renderer.cast::<RaviaSoftware>();
            if !is_non_null_aligned(sw_ptr.cast_const())
                || !is_non_null_aligned(out_stats.cast_const())
            {
                return Err(RaviaStatus::NullPointer);
            }
            // SAFETY: Both `sw_ptr` and `out_stats` verified non-null and aligned above.
            let sw = unsafe { &*sw_ptr };
            let stats = sw.image_cache_stats();
            unsafe {
                *out_stats = stats;
            }
            Ok(())
        }
        #[cfg(not(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        )))]
        {
            if renderer.is_null() || !is_non_null_aligned(out_stats.cast_const()) {
                return Err(RaviaStatus::NullPointer);
            }
            Err(RaviaStatus::Unsupported)
        }
    }))
}

/// Detaches a disposing [`RaviaContext`] from a built-in CPU software renderer so its cached CPU
/// images and glyph mirrors are freed immediately (null renderer or context is a no-op `Ok`).
///
/// # Safety
/// `renderer` and `context` must be null or valid handles.
#[no_mangle]
pub unsafe extern "C" fn ravia_software_detach_context(
    renderer: *mut c_void,
    context: *mut RaviaContext,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        #[cfg(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        ))]
        {
            let sw_ptr = renderer.cast::<RaviaSoftware>();
            if !is_null_or_aligned(sw_ptr.cast_const()) || !is_null_or_aligned(context.cast_const())
            {
                return Err(RaviaStatus::NullPointer);
            }
            if sw_ptr.is_null() || context.is_null() {
                return Ok(());
            }
            // SAFETY: Both `sw_ptr` and `context` verified non-null and aligned above.
            let sw = unsafe { &mut *sw_ptr };
            let ctx = unsafe { &mut *context };
            sw.detach_context(ctx);
            Ok(())
        }
        #[cfg(not(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        )))]
        {
            if !is_null_or_aligned(context.cast_const()) {
                return Err(RaviaStatus::NullPointer);
            }
            if renderer.is_null() || context.is_null() {
                return Ok(());
            }
            Err(RaviaStatus::Unsupported)
        }
    }))
}

/// Destroys a built-in CPU software renderer (null returns `Ok`; active lease returns `RenderFailed`).
///
/// # Safety
/// `renderer` must be null or a valid live handle created by [`ravia_software_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_software_destroy(renderer: *mut c_void) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        #[cfg(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        ))]
        {
            let sw_ptr = renderer.cast::<RaviaSoftware>();
            if !is_null_or_aligned(sw_ptr.cast_const()) {
                return Err(RaviaStatus::NullPointer);
            }
            if sw_ptr.is_null() {
                return Ok(());
            }
            // SAFETY: `sw_ptr` verified non-null and aligned above; check lease before dropping.
            let sw_ref = unsafe { &*sw_ptr };
            sw_ref.can_destroy()?;
            // SAFETY: `sw_ptr` was created via `Box::into_raw` in `ravia_software_create` and is unleased.
            unsafe {
                drop(Box::from_raw(sw_ptr));
            }
            Ok(())
        }
        #[cfg(not(any(
            all(
                feature = "software-renderer",
                not(any(target_os = "ios", target_os = "android"))
            ),
            feature = "mobile-software-renderer"
        )))]
        {
            if renderer.is_null() {
                return Ok(());
            }
            Err(RaviaStatus::Unsupported)
        }
    }))
}
