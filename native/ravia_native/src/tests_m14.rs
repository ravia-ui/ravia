//! Unit tests for `M14.0` software-rendering C-ABI types, checked CPU buffer math,
//! adapter-selection report entrypoints, and `ravia_software_*` pointer validation.

use std::ffi::c_void;
use std::ptr;

use crate::abi::{RaviaImageCacheStats, RaviaStatus, RaviaSurfaceDesc, ThemePalette};
use crate::abi_m14::{
    is_software_renderer_compiled, RaviaAdapterAttemptInfo, RaviaCpuPixelBufferView,
    RaviaGpuSelectionReport, RaviaNativeRendererCapabilities, RaviaSoftwareRendererOptions,
    CPU_DEFAULT_IMAGE_CACHE_MIB, CPU_MAX_BUFFER_MIB, CPU_MAX_DIMENSION,
    FAILURE_STAGE_ADAPTER_ENUMERATION, FAILURE_STAGE_SURFACE_CREATION,
    NATIVE_RENDERER_CAP_HARDWARE_PROBE_SUPPORTED, NATIVE_RENDERER_CAP_SOFTWARE_COMPILED,
    NATIVE_RENDERER_CAP_SYSTEM_SOFTWARE_PROBE_SUPPORTED, RENDERER_BACKEND_HARDWARE_GPU,
    RENDERER_BACKEND_SYSTEM_SOFTWARE_GPU, RENDERER_BACKEND_UNKNOWN, RENDERER_CAP_ABI_VERSION,
    SURFACE_FLAG_DISALLOW_SYSTEM_SOFTWARE_ADAPTER, SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER,
};
use crate::ffi_software::{
    ravia_headless_create_with_report, ravia_renderer_query_capabilities,
    ravia_software_acquire_pixels, ravia_software_copy_rgba8, ravia_software_create,
    ravia_software_detach_context, ravia_software_get_image_cache_stats, ravia_software_set_theme,
    ravia_surface_create_with_report,
};
use crate::gpu::{RaviaHeadless, RaviaSurface};
use crate::ravia_headless_destroy;

#[test]
fn m14_capabilities_query_reports_expected_fields_and_null_guard() {
    let null_status = unsafe { ravia_renderer_query_capabilities(ptr::null_mut()) };
    assert_eq!(null_status, RaviaStatus::NullPointer);

    let mut caps = RaviaNativeRendererCapabilities {
        abi_version: 0,
        flags: 0,
        max_cpu_width: 0,
        max_cpu_height: 0,
        max_cpu_buffer_mib: 0,
        default_cpu_image_cache_mib: 0,
    };
    let status = unsafe { ravia_renderer_query_capabilities(&raw mut caps) };
    assert_eq!(status, RaviaStatus::Ok);
    assert_eq!(caps.abi_version, RENDERER_CAP_ABI_VERSION);
    assert_eq!(caps.max_cpu_width, CPU_MAX_DIMENSION);
    assert_eq!(caps.max_cpu_height, CPU_MAX_DIMENSION);
    assert_eq!(caps.max_cpu_buffer_mib, CPU_MAX_BUFFER_MIB);
    assert_eq!(
        caps.default_cpu_image_cache_mib,
        CPU_DEFAULT_IMAGE_CACHE_MIB
    );
    assert_ne!(caps.flags & NATIVE_RENDERER_CAP_HARDWARE_PROBE_SUPPORTED, 0);
    assert_ne!(
        caps.flags & NATIVE_RENDERER_CAP_SYSTEM_SOFTWARE_PROBE_SUPPORTED,
        0
    );
    assert!(is_software_renderer_compiled());
    assert_ne!(caps.flags & NATIVE_RENDERER_CAP_SOFTWARE_COMPILED, 0);
}

#[test]
fn m14_surface_report_entrypoint_validates_and_reports_cleanly() {
    let mut surface: *mut RaviaSurface = ptr::null_mut();
    let mut attempt = RaviaAdapterAttemptInfo::default();
    let mut report = RaviaGpuSelectionReport::default();

    assert_eq!(
        unsafe {
            ravia_surface_create_with_report(
                ptr::null(),
                ptr::null_mut(),
                0,
                ptr::null_mut(),
                &raw mut surface,
            )
        },
        RaviaStatus::NullPointer
    );

    let conflict_desc = RaviaSurfaceDesc {
        native_handle_primary: ptr::null_mut(),
        native_handle_secondary: ptr::null_mut(),
        kind: 1,
        present_mode: 0,
        physical_width: 64,
        physical_height: 64,
        dpi_scale: 1.0,
        flags: SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER
            | SURFACE_FLAG_DISALLOW_SYSTEM_SOFTWARE_ADAPTER,
    };
    assert_eq!(
        unsafe {
            ravia_surface_create_with_report(
                &raw const conflict_desc,
                &raw mut attempt,
                1,
                &raw mut report,
                &raw mut surface,
            )
        },
        RaviaStatus::InvalidArgument
    );

    // Null native surface handle fails descriptor validation before `wgpu::Instance::new` even when
    // `SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER` is set.
    let sw_desc = RaviaSurfaceDesc {
        flags: SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER,
        ..conflict_desc
    };
    assert_eq!(
        unsafe {
            ravia_surface_create_with_report(
                &raw const sw_desc,
                &raw mut attempt,
                1,
                &raw mut report,
                &raw mut surface,
            )
        },
        RaviaStatus::InvalidArgument
    );
    assert_eq!(attempt.backend_kind, RENDERER_BACKEND_SYSTEM_SOFTWARE_GPU);
    assert_eq!(attempt.failure_stage, FAILURE_STAGE_SURFACE_CREATION);
    assert_eq!(report.selected_backend_kind, RENDERER_BACKEND_UNKNOWN);
    assert_eq!(report.failure_stage, FAILURE_STAGE_SURFACE_CREATION);
    assert_eq!(report.attempt_count, 1);

    let invalid_surf_desc = RaviaSurfaceDesc {
        flags: 0,
        ..conflict_desc
    };
    assert_eq!(
        unsafe {
            ravia_surface_create_with_report(
                &raw const invalid_surf_desc,
                &raw mut attempt,
                1,
                &raw mut report,
                &raw mut surface,
            )
        },
        RaviaStatus::InvalidArgument
    );
    assert_eq!(report.failure_stage, FAILURE_STAGE_SURFACE_CREATION);
}

#[test]
fn m14_headless_report_entrypoint_validates_and_delegates() {
    let mut headless: *mut RaviaHeadless = ptr::null_mut();
    let mut attempt = RaviaAdapterAttemptInfo::default();
    let mut report = RaviaGpuSelectionReport::default();

    assert_eq!(
        unsafe {
            ravia_headless_create_with_report(
                64,
                64,
                0,
                ptr::null_mut(),
                1,
                &raw mut report,
                &raw mut headless,
            )
        },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe {
            ravia_headless_create_with_report(
                0,
                64,
                0,
                &raw mut attempt,
                1,
                &raw mut report,
                &raw mut headless,
            )
        },
        RaviaStatus::InvalidArgument
    );
    assert_eq!(
        unsafe {
            ravia_headless_create_with_report(
                64,
                64,
                SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER,
                &raw mut attempt,
                1,
                &raw mut report,
                &raw mut headless,
            )
        },
        RaviaStatus::Unsupported
    );
    assert_eq!(report.failure_stage, FAILURE_STAGE_ADAPTER_ENUMERATION);

    let status = unsafe {
        ravia_headless_create_with_report(
            64,
            64,
            0,
            &raw mut attempt,
            1,
            &raw mut report,
            &raw mut headless,
        )
    };
    if status == RaviaStatus::Ok {
        assert!(!headless.is_null());
        assert_eq!(report.selected_backend_kind, RENDERER_BACKEND_HARDWARE_GPU);
        assert_eq!(report.attempt_count, 1);
        assert_eq!(unsafe { ravia_headless_destroy(headless) }, RaviaStatus::Ok);
    } else {
        assert_eq!(report.selected_backend_kind, RENDERER_BACKEND_UNKNOWN);
    }
}

#[test]
fn m14_ffi_entrypoints_reject_misaligned_pointers_without_panicking() {
    let mut surface: *mut RaviaSurface = ptr::null_mut();
    let mut headless: *mut RaviaHeadless = ptr::null_mut();
    let mut renderer: *mut c_void = ptr::null_mut();
    let dummy_handle: *mut c_void = ptr::without_provenance_mut(0x1000);

    assert_eq!(
        unsafe {
            ravia_renderer_query_capabilities(ptr::without_provenance_mut::<
                RaviaNativeRendererCapabilities,
            >(1))
        },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe {
            ravia_surface_create_with_report(
                ptr::without_provenance::<RaviaSurfaceDesc>(1),
                ptr::null_mut(),
                0,
                ptr::null_mut(),
                &raw mut surface,
            )
        },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe {
            ravia_headless_create_with_report(
                64,
                64,
                0,
                ptr::without_provenance_mut::<RaviaAdapterAttemptInfo>(1),
                1,
                ptr::null_mut(),
                &raw mut headless,
            )
        },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe {
            ravia_software_create(
                ptr::without_provenance::<RaviaSoftwareRendererOptions>(1),
                &raw mut renderer,
            )
        },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe {
            ravia_software_set_theme(dummy_handle, ptr::without_provenance::<ThemePalette>(1))
        },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe {
            ravia_software_acquire_pixels(
                dummy_handle,
                ptr::without_provenance_mut::<RaviaCpuPixelBufferView>(1),
            )
        },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe {
            ravia_software_copy_rgba8(
                dummy_handle,
                ptr::null_mut(),
                0,
                ptr::without_provenance_mut::<u32>(1),
                ptr::null_mut(),
            )
        },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe {
            ravia_software_get_image_cache_stats(
                dummy_handle,
                ptr::without_provenance_mut::<RaviaImageCacheStats>(1),
            )
        },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe { ravia_software_detach_context(dummy_handle, ptr::without_provenance_mut(1)) },
        RaviaStatus::NullPointer
    );
}
