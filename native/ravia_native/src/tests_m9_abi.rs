//! `M9.0` `D2` Rust unit tests for `RaviaSurfaceDesc` layout, frozen `SURFACE_KIND_*` constants,
//! and pre-`unsafe` handle validation across Apple, Android, Win32, Wayland, and X11.

use std::ffi::c_void;
use std::mem::{align_of, offset_of, size_of};
use std::ptr;

use crate::abi::{RaviaStatus, RaviaSurfaceDesc};
use crate::abi_surface::{
    RAVIA_SURFACE_DESC_ALIGN_64, RAVIA_SURFACE_DESC_SIZE_64, SURFACE_KIND_ANDROID_NATIVE_WINDOW,
    SURFACE_KIND_CORE_ANIMATION_LAYER, SURFACE_KIND_NONE, SURFACE_KIND_WAYLAND, SURFACE_KIND_WIN32,
    SURFACE_KIND_X11,
};
use crate::gpu::RaviaSurface;
use crate::platform::{
    is_surface_kind_supported_on_current_target, validate_surface_desc_handles,
    validate_surface_desc_shape, SurfaceValidationError,
};
use crate::ravia_surface_create;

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
}

#[test]
fn m9_surface_shape_validation_checks_all_six_kinds_and_slots() {
    // Valid shapes across all 5 live kinds (no pointer dereference occurs).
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
    // X11 uses an integer XID (e.g. 0x0040_0001) that is never dereferenced.
    assert_eq!(
        validate_surface_desc_shape(&make_desc(
            SURFACE_KIND_X11,
            dummy_ptr(0x0040_0001),
            dummy_ptr(0x5000),
        )),
        Ok(())
    );
}

#[test]
fn m9_surface_shape_validation_rejects_invalid_kinds_handles_dims_and_dpi() {
    // Invalid kinds, null handles, non-zero secondary on Apple/Android, zero dims, invalid DPI.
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
fn m9_surface_create_ffi_rejects_cross_os_and_non_zero_secondary_before_unsafe() {
    assert!(!is_surface_kind_supported_on_current_target(SURFACE_KIND_NONE));
    assert!(!is_surface_kind_supported_on_current_target(99));

    for err in [
        SurfaceValidationError::NoneKind,
        SurfaceValidationError::UnknownKind(99),
        SurfaceValidationError::UnsupportedOnTarget(SURFACE_KIND_WIN32),
        SurfaceValidationError::NullPrimaryHandle,
        SurfaceValidationError::NullSecondaryHandle,
        SurfaceValidationError::UnexpectedSecondaryHandle,
        SurfaceValidationError::ZeroDimensions,
        SurfaceValidationError::InvalidDpiScale,
    ] {
        assert_eq!(err.to_status(), RaviaStatus::InvalidArgument);
    }

    // Unsupported kinds on current host reject cleanly before touching any OS handle.
    for kind in [
        SURFACE_KIND_NONE,
        SURFACE_KIND_WIN32,
        SURFACE_KIND_WAYLAND,
        SURFACE_KIND_X11,
        99,
    ] {
        let desc = make_desc(kind, dummy_ptr(0x1000), dummy_ptr(0x2000));
        assert!(validate_surface_desc_handles(&desc).is_err());
        let mut out_surface: *mut RaviaSurface = ptr::null_mut();
        // SAFETY: Validation rejects unsupported kinds before any handle conversion.
        let status = unsafe { ravia_surface_create(&raw const desc, &raw mut out_surface) };
        assert_eq!(status, RaviaStatus::InvalidArgument);
        assert!(out_surface.is_null());
    }

    // Apple CoreAnimationLayer with non-zero secondary handle is rejected before touching primary.
    #[cfg(any(target_os = "macos", target_os = "ios"))]
    {
        assert!(is_surface_kind_supported_on_current_target(
            SURFACE_KIND_CORE_ANIMATION_LAYER
        ));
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
