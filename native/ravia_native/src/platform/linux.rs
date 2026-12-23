//! Linux (`Wayland` / `X11` / `Vulkan` / `Fontconfig`) platform module boundary (`M9.0` `D2`).
//!
//! Reserved for `M9.1A` (shared `wgpu` surface creation) and `Lane H` (`H1`: Fontconfig font
//! fallback, Vulkan/Lavapipe validation on Wayland and X11 Linux hardware).

use std::ffi::c_void;

use super::SurfaceValidationError;

/// `true` when building for Linux (`M9.1A`/`H1` enable live surface creation on Linux targets).
pub const IS_SUPPORTED_TARGET: bool = false;

/// Validates Wayland surface handles (`primary = wl_surface*`, `secondary = wl_display*`).
///
/// # Errors
/// Returns [`SurfaceValidationError::NullPrimaryHandle`] when `wl_surface` is null, or
/// [`SurfaceValidationError::NullSecondaryHandle`] when `wl_display` is null.
pub const fn validate_wayland_handles(
    wl_surface: *mut c_void,
    wl_display: *mut c_void,
) -> Result<(), SurfaceValidationError> {
    if wl_surface.is_null() {
        return Err(SurfaceValidationError::NullPrimaryHandle);
    }
    if wl_display.is_null() {
        return Err(SurfaceValidationError::NullSecondaryHandle);
    }
    Ok(())
}

/// Validates X11 surface handles (`primary = non-zero integer XID`, `secondary = Display*`).
///
/// The `window_id` slot stores an X11 integer XID cast to `*mut c_void` and is strictly checked
/// as an integer (`window_id as usize != 0`) without ever dereferencing it.
///
/// # Errors
/// Returns [`SurfaceValidationError::NullPrimaryHandle`] when `window_id` is zero, or
/// [`SurfaceValidationError::NullSecondaryHandle`] when `display` is null.
pub fn validate_x11_handles(
    window_id: *mut c_void,
    display: *mut c_void,
) -> Result<(), SurfaceValidationError> {
    if (window_id as usize) == 0 {
        return Err(SurfaceValidationError::NullPrimaryHandle);
    }
    if display.is_null() {
        return Err(SurfaceValidationError::NullSecondaryHandle);
    }
    Ok(())
}
