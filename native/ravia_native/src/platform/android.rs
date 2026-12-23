//! Android platform surface handle validation and module boundary (`M9.0` `D2`).
//!
//! `M9.1A` migrates Android `ANativeWindow` surface creation and NDK font fallback into this module.

use std::ffi::c_void;

use super::SurfaceValidationError;

/// `true` when building for Android.
pub const IS_SUPPORTED_TARGET: bool = cfg!(target_os = "android");

/// Validates Android `ANativeWindow` surface handles (`primary = ANativeWindow*`, `secondary == 0`).
///
/// # Errors
/// Returns [`SurfaceValidationError::NullPrimaryHandle`] if `primary` is null, or
/// [`SurfaceValidationError::UnexpectedSecondaryHandle`] if `secondary` is non-null.
pub const fn validate_handles(
    primary: *mut c_void,
    secondary: *mut c_void,
) -> Result<(), SurfaceValidationError> {
    if primary.is_null() {
        return Err(SurfaceValidationError::NullPrimaryHandle);
    }
    if !secondary.is_null() {
        return Err(SurfaceValidationError::UnexpectedSecondaryHandle);
    }
    Ok(())
}
