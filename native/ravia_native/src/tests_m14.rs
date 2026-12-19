//! Unit tests for `M14.0` software-rendering C-ABI types, checked CPU buffer math,
//! adapter-selection report entrypoints, and validated `ravia_software_*` stubs.

use std::ffi::c_void;
use std::ptr;

#[cfg(not(any(
    all(
        feature = "software-renderer",
        not(any(target_os = "ios", target_os = "android"))
    ),
    feature = "mobile-software-renderer"
)))]
use crate::abi::{FramePacket, RaviaRenderStats};
use crate::abi::{
    RaviaImageCacheStats, RaviaStatus, RaviaSurfaceDesc, ThemePalette, SURFACE_FLAG_ENABLE_EDR,
};
#[cfg(not(any(
    all(
        feature = "software-renderer",
        not(any(target_os = "ios", target_os = "android"))
    ),
    feature = "mobile-software-renderer"
)))]
use crate::abi_m14::CPU_PIXEL_FORMAT_RGBA8_PREMUL;
use crate::abi_m14::{
    checked_cpu_buffer_bytes, is_software_renderer_compiled, validate_software_renderer_options,
    validate_surface_adapter_flags, RaviaAdapterAttemptInfo, RaviaCpuPixelBufferView,
    RaviaGpuSelectionReport, RaviaNativeRendererCapabilities, RaviaSoftwareRendererOptions,
    CPU_DEFAULT_IMAGE_CACHE_MIB, CPU_MAX_BUFFER_BYTES, CPU_MAX_BUFFER_MIB, CPU_MAX_DIMENSION,
    CPU_PIXEL_FORMAT_BGRA8_PREMUL, CPU_PIXEL_FORMAT_RGBA8_STRAIGHT,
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
#[cfg(not(any(
    all(
        feature = "software-renderer",
        not(any(target_os = "ios", target_os = "android"))
    ),
    feature = "mobile-software-renderer"
)))]
use crate::ffi_software::{
    ravia_software_destroy, ravia_software_release_pixels, ravia_software_render_frame,
    ravia_software_resize, ravia_software_set_image_cache_budget, ravia_software_trim_image_cache,
};
use crate::gpu::{RaviaHeadless, RaviaSurface};
use crate::ravia_headless_destroy;
#[cfg(not(any(
    all(
        feature = "software-renderer",
        not(any(target_os = "ios", target_os = "android"))
    ),
    feature = "mobile-software-renderer"
)))]
use crate::{ravia_context_create, ravia_context_destroy};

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
    let sw_flag_set = (caps.flags & NATIVE_RENDERER_CAP_SOFTWARE_COMPILED) != 0;
    assert_eq!(sw_flag_set, is_software_renderer_compiled());
}

#[test]
fn m14_checked_cpu_buffer_bounds_and_options_validation() {
    assert_eq!(checked_cpu_buffer_bytes(960, 620), Ok((3840, 2_380_800)));
    assert_eq!(
        checked_cpu_buffer_bytes(3840, 2160),
        Ok((15_360, 33_177_600))
    );
    assert_eq!(
        checked_cpu_buffer_bytes(8192, 4096),
        Ok((32_768, CPU_MAX_BUFFER_BYTES))
    );

    assert_eq!(
        checked_cpu_buffer_bytes(0, 620),
        Err(RaviaStatus::InvalidArgument)
    );
    assert_eq!(
        checked_cpu_buffer_bytes(960, 0),
        Err(RaviaStatus::InvalidArgument)
    );
    assert_eq!(
        checked_cpu_buffer_bytes(CPU_MAX_DIMENSION + 1, 16),
        Err(RaviaStatus::InvalidArgument)
    );
    assert_eq!(
        checked_cpu_buffer_bytes(16, CPU_MAX_DIMENSION + 1),
        Err(RaviaStatus::InvalidArgument)
    );
    // 8192 * 4097 * 4 > 128 MiB -> BudgetExceeded
    assert_eq!(
        checked_cpu_buffer_bytes(8192, 4097),
        Err(RaviaStatus::BudgetExceeded)
    );
    assert_eq!(
        checked_cpu_buffer_bytes(16_384, 16_384),
        Err(RaviaStatus::BudgetExceeded)
    );

    let valid_opts = RaviaSoftwareRendererOptions {
        width: 960,
        height: 620,
        preferred_format: CPU_PIXEL_FORMAT_BGRA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 0,
    };
    assert!(validate_software_renderer_options(&valid_opts).is_ok());

    let bad_format = RaviaSoftwareRendererOptions {
        preferred_format: CPU_PIXEL_FORMAT_RGBA8_STRAIGHT + 1,
        ..valid_opts
    };
    assert_eq!(
        validate_software_renderer_options(&bad_format),
        Err(RaviaStatus::InvalidArgument)
    );

    let bad_flags = RaviaSoftwareRendererOptions {
        flags: 1,
        ..valid_opts
    };
    assert_eq!(
        validate_software_renderer_options(&bad_flags),
        Err(RaviaStatus::InvalidArgument)
    );
}

#[test]
fn m14_surface_adapter_flags_validation() {
    assert_eq!(validate_surface_adapter_flags(0), Ok(()));
    assert_eq!(
        validate_surface_adapter_flags(SURFACE_FLAG_ENABLE_EDR),
        Ok(())
    );
    assert_eq!(
        validate_surface_adapter_flags(SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER),
        Ok(())
    );
    assert_eq!(
        validate_surface_adapter_flags(SURFACE_FLAG_DISALLOW_SYSTEM_SOFTWARE_ADAPTER),
        Ok(())
    );
    assert_eq!(
        validate_surface_adapter_flags(
            SURFACE_FLAG_FORCE_SYSTEM_SOFTWARE_ADAPTER
                | SURFACE_FLAG_DISALLOW_SYSTEM_SOFTWARE_ADAPTER
        ),
        Err(RaviaStatus::InvalidArgument)
    );
    assert_eq!(
        validate_surface_adapter_flags(1 << 31),
        Err(RaviaStatus::InvalidArgument)
    );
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

#[cfg(not(any(
    all(
        feature = "software-renderer",
        not(any(target_os = "ios", target_os = "android"))
    ),
    feature = "mobile-software-renderer"
)))]
#[test]
fn m14_software_create_resize_render_stubs_validate_cleanly() {
    let mut ctx = ptr::null_mut();
    assert_eq!(
        unsafe { ravia_context_create(&raw mut ctx) },
        RaviaStatus::Ok
    );

    let mut renderer: *mut c_void = ptr::null_mut();
    let opts = RaviaSoftwareRendererOptions {
        width: 320,
        height: 240,
        preferred_format: CPU_PIXEL_FORMAT_RGBA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 0,
    };
    assert_eq!(
        unsafe { ravia_software_create(ptr::null(), &raw mut renderer) },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe { ravia_software_create(&raw const opts, ptr::null_mut()) },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe { ravia_software_create(&raw const opts, &raw mut renderer) },
        RaviaStatus::Unsupported
    );
    assert!(renderer.is_null());

    let dummy_handle = 0x1000_usize as *mut c_void;
    let palette = ThemePalette {
        colors: [[0.0; 4]; 64],
    };
    let mut stats = RaviaRenderStats {
        draw_calls: 0,
        instance_count: 0,
        glyph_count: 0,
        atlas_used_bytes: 0,
    };
    let packet = FramePacket::empty();

    assert_eq!(
        unsafe { ravia_software_resize(ptr::null_mut(), 64, 64) },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe { ravia_software_resize(dummy_handle, 0, 64) },
        RaviaStatus::InvalidArgument
    );
    assert_eq!(
        unsafe { ravia_software_resize(dummy_handle, 16_384, 16_384) },
        RaviaStatus::BudgetExceeded
    );
    assert_eq!(
        unsafe { ravia_software_resize(dummy_handle, 64, 64) },
        RaviaStatus::Unsupported
    );
    assert_eq!(
        unsafe { ravia_software_set_theme(ptr::null_mut(), &raw const palette) },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe { ravia_software_set_theme(dummy_handle, &raw const palette) },
        RaviaStatus::Unsupported
    );
    assert_eq!(
        unsafe {
            ravia_software_render_frame(
                ptr::null_mut(),
                ctx,
                &raw const packet,
                &raw const palette,
                &raw mut stats,
            )
        },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe {
            ravia_software_render_frame(
                dummy_handle,
                ctx,
                &raw const packet,
                &raw const palette,
                &raw mut stats,
            )
        },
        RaviaStatus::Unsupported
    );
    assert_eq!(unsafe { ravia_context_destroy(ctx) }, RaviaStatus::Ok);
}

#[cfg(not(any(
    all(
        feature = "software-renderer",
        not(any(target_os = "ios", target_os = "android"))
    ),
    feature = "mobile-software-renderer"
)))]
#[test]
fn m14_software_lease_and_copy_stubs_validate_cleanly() {
    let dummy_handle = 0x1000_usize as *mut c_void;
    let mut view = RaviaCpuPixelBufferView {
        data_ptr: ptr::null(),
        byte_length: 0,
        width: 0,
        height: 0,
        stride_bytes: 0,
        pixel_format: 0,
        color_space: 0,
        generation: 0,
    };

    assert_eq!(
        unsafe { ravia_software_acquire_pixels(ptr::null_mut(), &raw mut view) },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe { ravia_software_acquire_pixels(dummy_handle, &raw mut view) },
        RaviaStatus::Unsupported
    );
    assert_eq!(
        unsafe { ravia_software_release_pixels(ptr::null_mut()) },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe { ravia_software_release_pixels(dummy_handle) },
        RaviaStatus::Unsupported
    );
    assert_eq!(
        unsafe {
            ravia_software_copy_rgba8(
                dummy_handle,
                ptr::null_mut(),
                16,
                ptr::null_mut(),
                ptr::null_mut(),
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
                ptr::null_mut(),
                ptr::null_mut(),
            )
        },
        RaviaStatus::Unsupported
    );
}

#[cfg(not(any(
    all(
        feature = "software-renderer",
        not(any(target_os = "ios", target_os = "android"))
    ),
    feature = "mobile-software-renderer"
)))]
#[test]
fn m14_software_cache_and_lifecycle_stubs_validate_cleanly() {
    let mut ctx = ptr::null_mut();
    assert_eq!(
        unsafe { ravia_context_create(&raw mut ctx) },
        RaviaStatus::Ok
    );

    let dummy_handle = 0x1000_usize as *mut c_void;
    let mut cache_stats = RaviaImageCacheStats {
        resident_bytes: 0,
        budget_bytes: 0,
        atlas_image_count: 0,
        standalone_image_count: 0,
        atlas_allocated: 0,
        reserved: 0,
    };

    assert_eq!(
        unsafe { ravia_software_set_image_cache_budget(ptr::null_mut(), 1024) },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe { ravia_software_set_image_cache_budget(dummy_handle, 1024) },
        RaviaStatus::Unsupported
    );
    assert_eq!(
        unsafe { ravia_software_trim_image_cache(ptr::null_mut(), ctx, 1) },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe { ravia_software_trim_image_cache(dummy_handle, ctx, 1) },
        RaviaStatus::Unsupported
    );
    assert_eq!(
        unsafe { ravia_software_get_image_cache_stats(ptr::null_mut(), &raw mut cache_stats) },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe { ravia_software_get_image_cache_stats(dummy_handle, &raw mut cache_stats) },
        RaviaStatus::Unsupported
    );
    assert_eq!(
        unsafe { ravia_software_detach_context(ptr::null_mut(), ptr::null_mut()) },
        RaviaStatus::Ok
    );
    assert_eq!(
        unsafe { ravia_software_detach_context(dummy_handle, ctx) },
        RaviaStatus::Unsupported
    );
    assert_eq!(
        unsafe { ravia_software_destroy(ptr::null_mut()) },
        RaviaStatus::Ok
    );
    assert_eq!(
        unsafe { ravia_software_destroy(dummy_handle) },
        RaviaStatus::Unsupported
    );
    assert_eq!(unsafe { ravia_context_destroy(ctx) }, RaviaStatus::Ok);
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
