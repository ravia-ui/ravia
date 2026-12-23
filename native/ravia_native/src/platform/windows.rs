//! Windows (`Win32` / `D3D12` / `DirectWrite`) platform module boundary (`M9.0` `D2`).
//!
//! Reserved for `M9.1A` (shared `wgpu` surface creation) and `Lane G` (`G1`: DirectWrite font
//! fallback, D3D12/HDR, and WARP adapter validation on Windows hardware).

use std::ffi::c_void;

use super::SurfaceValidationError;

/// `true` when building for Windows (`M9.1A`/`G1` enable live surface creation on Windows targets).
pub const IS_SUPPORTED_TARGET: bool = false;

/// Validates Win32 surface handles (`primary = HWND`, `secondary = optional HINSTANCE`).
///
/// # Errors
/// Returns [`SurfaceValidationError::NullPrimaryHandle`] when `hwnd` is null.
pub const fn validate_handles(
    hwnd: *mut c_void,
    _hinstance: *mut c_void,
) -> Result<(), SurfaceValidationError> {
    if hwnd.is_null() {
        return Err(SurfaceValidationError::NullPrimaryHandle);
    }
    Ok(())
}
