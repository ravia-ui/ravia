//! `M9.0` `D2` & `M9.1A` Rust unit tests for `RaviaSurfaceDesc` layout, frozen `SURFACE_KIND_*`
//! constants, pure fake-boundary `raw-window-handle` builders, target-aware pre-`unsafe` handle
//! validation, platform GPU/font/image dispatch, and live macOS `RaviaSurface` teardown.

use std::ffi::c_void;
use std::mem::{align_of, offset_of, size_of};
use std::ptr;

use raw_window_handle::{RawDisplayHandle, RawWindowHandle};

use crate::abi::{RaviaStatus, RaviaSurfaceDesc, SURFACE_FLAG_ENABLE_EDR};
use crate::abi_m14::{
    RaviaAdapterAttemptInfo, RaviaGpuSelectionReport, FAILURE_STAGE_SURFACE_CREATION,
};
use crate::abi_surface::{
    RAVIA_SURFACE_DESC_ALIGN_32, RAVIA_SURFACE_DESC_ALIGN_64, RAVIA_SURFACE_DESC_SIZE_32,
    RAVIA_SURFACE_DESC_SIZE_64, SURFACE_KIND_ANDROID_NATIVE_WINDOW,
    SURFACE_KIND_CORE_ANIMATION_LAYER, SURFACE_KIND_NONE, SURFACE_KIND_WAYLAND, SURFACE_KIND_WIN32,
    SURFACE_KIND_X11,
};
use crate::ffi_software::ravia_surface_create_with_report;
use crate::gpu::{
    select_surface_format_for_flags, select_swapchain_alpha_mode, RaviaSurface,
};
use crate::platform::{
    self, is_surface_kind_supported_on_current_target, preferred_transparent_alpha_mode,
    supports_edr_rgba16f, surface_wgpu_backends, validate_surface_desc_handles,
    validate_surface_desc_shape, SurfaceValidationError,
};
use crate::{ravia_surface_create, ravia_surface_destroy};

fn dummy_ptr(value: usize) -> *mut c_void {
    value as *mut c_void
}

fn make_desc(kind: u32, primary: *mut c_void, secondary: *mut c_void) -> RaviaSurfaceDesc {
    RaviaSurfaceDesc {
        native_handle_primary: primary,
        native_handle_secondary: secondary,
        kind,
        present_mode: 0,
        physical_width: 640,
        physical_height: 480,
        dpi_scale: 2.0,
        flags: 0,
    }
}

#[test]
fn m9_surface_desc_layout_and_kind_values_are_frozen() {
    assert_eq!(SURFACE_KIND_NONE, 0);
    assert_eq!(SURFACE_KIND_CORE_ANIMATION_LAYER, 1);
    assert_eq!(SURFACE_KIND_ANDROID_NATIVE_WINDOW, 2);
    assert_eq!(SURFACE_KIND_WIN32, 3);
    assert_eq!(SURFACE_KIND_WAYLAND, 4);
    assert_eq!(SURFACE_KIND_X11, 5);
    assert_eq!(RAVIA_SURFACE_DESC_SIZE_64, 40);
    assert_eq!(RAVIA_SURFACE_DESC_ALIGN_64, 8);
    assert_eq!(RAVIA_SURFACE_DESC_SIZE_32, 32);
    assert_eq!(RAVIA_SURFACE_DESC_ALIGN_32, 4);

    #[cfg(target_pointer_width = "64")]
    {
        assert_eq!(size_of::<RaviaSurfaceDesc>(), RAVIA_SURFACE_DESC_SIZE_64);
        assert_eq!(align_of::<RaviaSurfaceDesc>(), RAVIA_SURFACE_DESC_ALIGN_64);
        assert_eq!(offset_of!(RaviaSurfaceDesc, native_handle_primary), 0);
        assert_eq!(offset_of!(RaviaSurfaceDesc, native_handle_secondary), 8);
        assert_eq!(offset_of!(RaviaSurfaceDesc, kind), 16);
        assert_eq!(offset_of!(RaviaSurfaceDesc, present_mode), 20);
        assert_eq!(offset_of!(RaviaSurfaceDesc, physical_width), 24);
        assert_eq!(offset_of!(RaviaSurfaceDesc, physical_height), 28);
        assert_eq!(offset_of!(RaviaSurfaceDesc, dpi_scale), 32);
        assert_eq!(offset_of!(RaviaSurfaceDesc, flags), 36);
    }

    #[cfg(target_pointer_width = "32")]
    {
        assert_eq!(size_of::<RaviaSurfaceDesc>(), RAVIA_SURFACE_DESC_SIZE_32);
        assert_eq!(align_of::<RaviaSurfaceDesc>(), RAVIA_SURFACE_DESC_ALIGN_32);
        assert_eq!(offset_of!(RaviaSurfaceDesc, native_handle_primary), 0);
        assert_eq!(offset_of!(RaviaSurfaceDesc, native_handle_secondary), 4);
        assert_eq!(offset_of!(RaviaSurfaceDesc, kind), 8);
        assert_eq!(offset_of!(RaviaSurfaceDesc, present_mode), 12);
        assert_eq!(offset_of!(RaviaSurfaceDesc, physical_width), 16);
        assert_eq!(offset_of!(RaviaSurfaceDesc, physical_height), 20);
        assert_eq!(offset_of!(RaviaSurfaceDesc, dpi_scale), 24);
        assert_eq!(offset_of!(RaviaSurfaceDesc, flags), 28);
    }
}

#[test]
fn m9_surface_shape_validation_checks_all_six_kinds_and_slots() {
    assert_eq!(
        validate_surface_desc_shape(&make_desc(
            SURFACE_KIND_CORE_ANIMATION_LAYER,
            dummy_ptr(0x1000),
            ptr::null_mut(),
        )),
        Ok(())
    );
    assert_eq!(
        validate_surface_desc_shape(&make_desc(
            SURFACE_KIND_ANDROID_NATIVE_WINDOW,
            dummy_ptr(0x2000),
            ptr::null_mut(),
        )),
        Ok(())
    );
    assert_eq!(
        validate_surface_desc_shape(&make_desc(
            SURFACE_KIND_WIN32,
            dummy_ptr(0x3000),
            ptr::null_mut(),
        )),
        Ok(())
    );
    assert_eq!(
        validate_surface_desc_shape(&make_desc(
            SURFACE_KIND_WIN32,
            dummy_ptr(0x3000),
            dummy_ptr(0x3008),
        )),
        Ok(())
    );
    assert_eq!(
        validate_surface_desc_shape(&make_desc(
            SURFACE_KIND_WAYLAND,
            dummy_ptr(0x4000),
            dummy_ptr(0x4008),
        )),
        Ok(())
    );
    // X11 uses an unsigned 32-bit integer XID (never dereferenced), including high-bit 32-bit XIDs.
    assert_eq!(
        validate_surface_desc_shape(&make_desc(
            SURFACE_KIND_X11,
            dummy_ptr(0x0040_0001),
            dummy_ptr(0x5000),
        )),
        Ok(())
    );
    assert_eq!(
        validate_surface_desc_shape(&make_desc(
            SURFACE_KIND_X11,
            dummy_ptr(0xFFFF_FFFF),
            dummy_ptr(0x5000),
        )),
        Ok(())
    );
}

#[test]
fn m9_surface_shape_validation_rejects_invalid_kinds_handles_dims_and_dpi() {
    assert_eq!(
        validate_surface_desc_shape(&make_desc(SURFACE_KIND_NONE, dummy_ptr(1), ptr::null_mut())),
        Err(SurfaceValidationError::NoneKind)
    );
    assert_eq!(
        validate_surface_desc_shape(&make_desc(99, dummy_ptr(1), ptr::null_mut())),
        Err(SurfaceValidationError::UnknownKind(99))
    );
    assert_eq!(
        validate_surface_desc_shape(&make_desc(
            SURFACE_KIND_CORE_ANIMATION_LAYER,
            ptr::null_mut(),
            ptr::null_mut(),
        )),
        Err(SurfaceValidationError::NullPrimaryHandle)
    );
    assert_eq!(
        validate_surface_desc_shape(&make_desc(
            SURFACE_KIND_CORE_ANIMATION_LAYER,
            dummy_ptr(0x1000),
            dummy_ptr(0x1008),
        )),
        Err(SurfaceValidationError::UnexpectedSecondaryHandle)
    );
    assert_eq!(
        validate_surface_desc_shape(&make_desc(
            SURFACE_KIND_ANDROID_NATIVE_WINDOW,
            ptr::null_mut(),
            ptr::null_mut(),
        )),
        Err(SurfaceValidationError::NullPrimaryHandle)
    );
    assert_eq!(
        validate_surface_desc_shape(&make_desc(
            SURFACE_KIND_ANDROID_NATIVE_WINDOW,
            dummy_ptr(0x2000),
            dummy_ptr(0x2008),
        )),
        Err(SurfaceValidationError::UnexpectedSecondaryHandle)
    );
    assert_eq!(
        validate_surface_desc_shape(&make_desc(
            SURFACE_KIND_WIN32,
            ptr::null_mut(),
            dummy_ptr(0x3008),
        )),
        Err(SurfaceValidationError::NullPrimaryHandle)
    );
    assert_eq!(
        validate_surface_desc_shape(&make_desc(
            SURFACE_KIND_WAYLAND,
            ptr::null_mut(),
            dummy_ptr(0x4008),
        )),
        Err(SurfaceValidationError::NullPrimaryHandle)
    );
    assert_eq!(
        validate_surface_desc_shape(&make_desc(
            SURFACE_KIND_WAYLAND,
            dummy_ptr(0x4000),
            ptr::null_mut(),
        )),
        Err(SurfaceValidationError::NullSecondaryHandle)
    );
    assert_eq!(
        validate_surface_desc_shape(&make_desc(
            SURFACE_KIND_X11,
            ptr::null_mut(),
            dummy_ptr(0x5000),
        )),
        Err(SurfaceValidationError::NullPrimaryHandle)
    );
    assert_eq!(
        validate_surface_desc_shape(&make_desc(
            SURFACE_KIND_X11,
            dummy_ptr(0x0040_0001),
            ptr::null_mut(),
        )),
        Err(SurfaceValidationError::NullSecondaryHandle)
    );

    // On 64-bit targets, values > u32::MAX (e.g. a swapped Display* pointer) are rejected (`A1.1`).
    #[cfg(target_pointer_width = "64")]
    assert_eq!(
        validate_surface_desc_shape(&make_desc(
            SURFACE_KIND_X11,
            dummy_ptr(0x1_0000_0000),
            dummy_ptr(0x5000),
        )),
        Err(SurfaceValidationError::InvalidX11WindowId)
    );
}

#[test]
fn m9_surface_shape_validation_rejects_zero_dims_and_bad_dpi() {
    let zero_dim = RaviaSurfaceDesc {
        physical_width: 0,
        ..make_desc(SURFACE_KIND_WIN32, dummy_ptr(0x3000), ptr::null_mut())
    };
    assert_eq!(
        validate_surface_desc_shape(&zero_dim),
        Err(SurfaceValidationError::ZeroDimensions)
    );

    let zero_h = RaviaSurfaceDesc {
        physical_height: 0,
        ..make_desc(SURFACE_KIND_WIN32, dummy_ptr(0x3000), ptr::null_mut())
    };
    assert_eq!(
        validate_surface_desc_shape(&zero_h),
        Err(SurfaceValidationError::ZeroDimensions)
    );

    let bad_dpi = RaviaSurfaceDesc {
        dpi_scale: f32::NAN,
        ..make_desc(SURFACE_KIND_WIN32, dummy_ptr(0x3000), ptr::null_mut())
    };
    assert_eq!(
        validate_surface_desc_shape(&bad_dpi),
        Err(SurfaceValidationError::InvalidDpiScale)
    );

    let non_pos_dpi = RaviaSurfaceDesc {
        dpi_scale: 0.0,
        ..make_desc(SURFACE_KIND_WIN32, dummy_ptr(0x3000), ptr::null_mut())
    };
    assert_eq!(
        validate_surface_desc_shape(&non_pos_dpi),
        Err(SurfaceValidationError::InvalidDpiScale)
    );
}

#[test]
fn m9_1a_mf2_fake_boundary_raw_handle_builders_cover_all_five_live_kinds() {
    // 1. Apple (unconditional NonNull layer builder + Apple-gated CoreAnimationLayer target).
    let layer = platform::apple::surface::build_layer_ptr(dummy_ptr(0x1000), ptr::null_mut())
        .expect("valid Apple layer ptr");
    assert_eq!(layer.as_ptr(), dummy_ptr(0x1000));
    assert_eq!(
        platform::apple::surface::build_layer_ptr(ptr::null_mut(), ptr::null_mut()),
        Err(SurfaceValidationError::NullPrimaryHandle)
    );
    assert_eq!(
        platform::apple::surface::build_layer_ptr(dummy_ptr(0x1000), dummy_ptr(0x1008)),
        Err(SurfaceValidationError::UnexpectedSecondaryHandle)
    );
    #[cfg(any(target_os = "macos", target_os = "ios"))]
    {
        let target =
            platform::apple::surface::build_surface_target(dummy_ptr(0x1000), ptr::null_mut())
                .expect("valid CoreAnimationLayer target");
        assert!(matches!(
            target,
            wgpu::SurfaceTargetUnsafe::CoreAnimationLayer(p) if p == dummy_ptr(0x1000)
        ));
    }

    // 2. Android NDK.
    let (and_disp, and_win) =
        platform::android::surface::build_raw_handles(dummy_ptr(0x2000), ptr::null_mut())
            .expect("valid Android raw handles");
    assert!(matches!(and_disp, RawDisplayHandle::Android(_)));
    assert!(matches!(
        and_win,
        RawWindowHandle::AndroidNdk(h) if h.a_native_window.as_ptr() == dummy_ptr(0x2000)
    ));
    assert_eq!(
        platform::android::surface::build_raw_handles(dummy_ptr(0x2000), dummy_ptr(1)),
        Err(SurfaceValidationError::UnexpectedSecondaryHandle)
    );

    // 3. Windows Win32 (optional HINSTANCE: both null and non-null succeed, `A2.1`).
    let (win_disp_no_inst, win_win_no_inst) =
        platform::windows::surface::build_raw_handles(dummy_ptr(0x3000), ptr::null_mut())
            .expect("Win32 without HINSTANCE");
    assert!(matches!(win_disp_no_inst, RawDisplayHandle::Windows(_)));
    assert!(matches!(
        win_win_no_inst,
        RawWindowHandle::Win32(h) if h.hwnd.get() == 0x3000 && h.hinstance.is_none()
    ));

    let (win_disp_inst, win_win_inst) =
        platform::windows::surface::build_raw_handles(dummy_ptr(0x3000), dummy_ptr(0x3008))
            .expect("Win32 with HINSTANCE");
    assert!(matches!(win_disp_inst, RawDisplayHandle::Windows(_)));
    assert!(matches!(
        win_win_inst,
        RawWindowHandle::Win32(h)
            if h.hwnd.get() == 0x3000 && h.hinstance.is_some_and(|i| i.get() == 0x3008)
    ));
    assert_eq!(
        platform::windows::surface::build_raw_handles(ptr::null_mut(), dummy_ptr(0x3008)),
        Err(SurfaceValidationError::NullPrimaryHandle)
    );

    // 4. Linux Wayland.
    let (wl_disp, wl_win) =
        platform::linux::surface::build_wayland_raw_handles(dummy_ptr(0x4000), dummy_ptr(0x4008))
            .expect("valid Wayland raw handles");
    assert!(matches!(
        wl_disp,
        RawDisplayHandle::Wayland(d) if d.display.as_ptr() == dummy_ptr(0x4008)
    ));
    assert!(matches!(
        wl_win,
        RawWindowHandle::Wayland(w) if w.surface.as_ptr() == dummy_ptr(0x4000)
    ));
    assert_eq!(
        platform::linux::surface::build_wayland_raw_handles(dummy_ptr(0x4000), ptr::null_mut()),
        Err(SurfaceValidationError::NullSecondaryHandle)
    );

    // 5. Linux X11 (integer XID stored as c_ulong, screen == 0, visual_id == 0, never dereferenced).
    let (x11_disp, x11_win) =
        platform::linux::surface::build_x11_raw_handles(dummy_ptr(0x0040_0001), dummy_ptr(0x5000))
            .expect("valid X11 raw handles");
    assert!(matches!(
        x11_disp,
        RawDisplayHandle::Xlib(d)
            if d.screen == 0 && d.display.is_some_and(|p| p.as_ptr() == dummy_ptr(0x5000))
    ));
    assert!(matches!(
        x11_win,
        RawWindowHandle::Xlib(w) if w.window == 0x0040_0001 && w.visual_id == 0
    ));
    assert_eq!(
        platform::linux::surface::build_x11_raw_handles(ptr::null_mut(), dummy_ptr(0x5000)),
        Err(SurfaceValidationError::NullPrimaryHandle)
    );
    assert_eq!(
        platform::linux::surface::build_x11_raw_handles(dummy_ptr(0x0040_0001), ptr::null_mut()),
        Err(SurfaceValidationError::NullSecondaryHandle)
    );
    #[cfg(target_pointer_width = "64")]
    assert_eq!(
        platform::linux::surface::build_x11_raw_handles(
            dummy_ptr(0x1_0000_0000),
            dummy_ptr(0x5000)
        ),
        Err(SurfaceValidationError::InvalidX11WindowId)
    );
}

#[test]
fn m9_surface_create_ffi_rejects_cross_os_and_non_zero_secondary_before_unsafe() {
    assert!(!is_surface_kind_supported_on_current_target(SURFACE_KIND_NONE));
    assert!(!is_surface_kind_supported_on_current_target(99));
    assert_eq!(
        is_surface_kind_supported_on_current_target(SURFACE_KIND_CORE_ANIMATION_LAYER),
        cfg!(any(target_os = "macos", target_os = "ios"))
    );
    assert_eq!(
        is_surface_kind_supported_on_current_target(SURFACE_KIND_ANDROID_NATIVE_WINDOW),
        cfg!(target_os = "android")
    );
    assert_eq!(
        is_surface_kind_supported_on_current_target(SURFACE_KIND_WIN32),
        cfg!(target_os = "windows")
    );
    assert_eq!(
        is_surface_kind_supported_on_current_target(SURFACE_KIND_WAYLAND),
        cfg!(target_os = "linux")
    );
    assert_eq!(
        is_surface_kind_supported_on_current_target(SURFACE_KIND_X11),
        cfg!(target_os = "linux")
    );

    for err in [
        SurfaceValidationError::NoneKind,
        SurfaceValidationError::UnknownKind(99),
        SurfaceValidationError::UnsupportedOnTarget(SURFACE_KIND_WIN32),
        SurfaceValidationError::NullPrimaryHandle,
        SurfaceValidationError::InvalidX11WindowId,
        SurfaceValidationError::NullSecondaryHandle,
        SurfaceValidationError::UnexpectedSecondaryHandle,
        SurfaceValidationError::ZeroDimensions,
        SurfaceValidationError::InvalidDpiScale,
    ] {
        assert_eq!(err.to_status(), RaviaStatus::InvalidArgument);
    }

    // Dynamically test ONLY kinds unsupported on the active target OS so Windows/Linux runners
    // never pass invented pointers to a live DX12/Vulkan driver.
    let mut tested_unsupported = 0_u32;
    for kind in [
        SURFACE_KIND_NONE,
        SURFACE_KIND_CORE_ANIMATION_LAYER,
        SURFACE_KIND_ANDROID_NATIVE_WINDOW,
        SURFACE_KIND_WIN32,
        SURFACE_KIND_WAYLAND,
        SURFACE_KIND_X11,
        99,
    ] {
        if is_surface_kind_supported_on_current_target(kind) {
            continue;
        }
        tested_unsupported += 1;
        let desc = make_desc(kind, dummy_ptr(0x1000), dummy_ptr(0x2000));
        assert!(validate_surface_desc_handles(&desc).is_err());

        let mut out_surface: *mut RaviaSurface = ptr::null_mut();
        // SAFETY: Validation rejects unsupported kinds before any handle conversion.
        let status = unsafe { ravia_surface_create(&raw const desc, &raw mut out_surface) };
        assert_eq!(status, RaviaStatus::InvalidArgument);
        assert!(out_surface.is_null());

        let mut attempts = [RaviaAdapterAttemptInfo::default(); 8];
        let mut report = RaviaGpuSelectionReport::default();
        // SAFETY: Validation rejects unsupported kinds and writes a 1-attempt SurfaceCreation report.
        let report_status = unsafe {
            ravia_surface_create_with_report(
                &raw const desc,
                attempts.as_mut_ptr(),
                8,
                &raw mut report,
                &raw mut out_surface,
            )
        };
        assert_eq!(report_status, RaviaStatus::InvalidArgument);
        assert!(out_surface.is_null());
        assert_eq!(report.attempt_count, 1);
        assert_eq!(report.failure_stage, FAILURE_STAGE_SURFACE_CREATION);
        assert_eq!(attempts[0].failure_stage, FAILURE_STAGE_SURFACE_CREATION);
        assert_eq!(attempts[0].status, RaviaStatus::InvalidArgument as u32);
    }
    assert!(tested_unsupported >= 4);

    // Apple CoreAnimationLayer with non-zero secondary handle is rejected before touching primary.
    #[cfg(any(target_os = "macos", target_os = "ios"))]
    {
        let desc = make_desc(
            SURFACE_KIND_CORE_ANIMATION_LAYER,
            dummy_ptr(0x1000),
            dummy_ptr(0x2000),
        );
        assert_eq!(
            validate_surface_desc_handles(&desc),
            Err(SurfaceValidationError::UnexpectedSecondaryHandle)
        );
        let mut out_surface: *mut RaviaSurface = ptr::null_mut();
        // SAFETY: Rejected by secondary-slot validation before any Metal dereference.
        let status = unsafe { ravia_surface_create(&raw const desc, &raw mut out_surface) };
        assert_eq!(status, RaviaStatus::InvalidArgument);
        assert!(out_surface.is_null());
    }
}

#[test]
fn m9_1a_mf4_platform_gpu_policy_and_null_destroy_are_deterministic() {
    #[cfg(any(target_os = "macos", target_os = "ios"))]
    assert_eq!(surface_wgpu_backends(), wgpu::Backends::METAL);
    #[cfg(any(target_os = "android", target_os = "linux"))]
    assert_eq!(surface_wgpu_backends(), wgpu::Backends::VULKAN);
    #[cfg(target_os = "windows")]
    assert_eq!(surface_wgpu_backends(), wgpu::Backends::DX12);

    assert_eq!(supports_edr_rgba16f(), cfg!(target_vendor = "apple"));
    let expected_alpha = if cfg!(target_vendor = "apple") {
        wgpu::CompositeAlphaMode::PostMultiplied
    } else {
        wgpu::CompositeAlphaMode::PreMultiplied
    };
    assert_eq!(preferred_transparent_alpha_mode(), expected_alpha);
    assert_eq!(
        select_swapchain_alpha_mode(&[wgpu::CompositeAlphaMode::Opaque, expected_alpha], true),
        Ok(expected_alpha)
    );

    let formats = [
        wgpu::TextureFormat::Bgra8Unorm,
        wgpu::TextureFormat::Rgba16Float,
    ];
    let expected_edr_fmt = if supports_edr_rgba16f() {
        wgpu::TextureFormat::Rgba16Float
    } else {
        wgpu::TextureFormat::Bgra8Unorm
    };
    assert_eq!(
        select_surface_format_for_flags(&formats, SURFACE_FLAG_ENABLE_EDR),
        Some(expected_edr_fmt)
    );

    // Null destroy is a safe no-op.
    // SAFETY: Null pointer is explicitly permitted by `ravia_surface_destroy`.
    assert_eq!(unsafe { ravia_surface_destroy(ptr::null_mut()) }, RaviaStatus::Ok);
}

#[cfg(target_os = "macos")]
#[test]
fn m9_1a_mf4_macos_live_surface_create_and_drop_drains_cleanly() {
    extern "C" {
        fn objc_autoreleasePoolPush() -> *mut c_void;
        fn objc_autoreleasePoolPop(pool: *mut c_void);
        fn objc_getClass(name: *const std::ffi::c_char) -> *mut c_void;
        fn sel_registerName(name: *const std::ffi::c_char) -> *mut c_void;
        fn objc_msgSend(receiver: *mut c_void, sel: *mut c_void) -> *mut c_void;
    }

    // SAFETY: Standard Objective-C calls creating an autoreleased offscreen `CAMetalLayer` that
    // stays alive strictly past `ravia_surface_destroy` (verifying `impl Drop for RaviaSurface`).
    unsafe {
        let pool = objc_autoreleasePoolPush();
        let cls = objc_getClass(c"CAMetalLayer".as_ptr());
        assert!(!cls.is_null());
        let layer = objc_msgSend(cls, sel_registerName(c"layer".as_ptr()));
        assert!(!layer.is_null());

        let desc = make_desc(SURFACE_KIND_CORE_ANIMATION_LAYER, layer, ptr::null_mut());
        let mut attempts = [RaviaAdapterAttemptInfo::default(); 8];
        let mut report = RaviaGpuSelectionReport::default();
        let mut surface_ptr: *mut RaviaSurface = ptr::null_mut();

        let status = ravia_surface_create_with_report(
            &raw const desc,
            attempts.as_mut_ptr(),
            8,
            &raw mut report,
            &raw mut surface_ptr,
        );
        assert_eq!(status, RaviaStatus::Ok);
        assert!(!surface_ptr.is_null());
        assert!(report.attempt_count >= 1);

        assert_eq!(ravia_surface_destroy(surface_ptr), RaviaStatus::Ok);
        objc_autoreleasePoolPop(pool);
    }
}
