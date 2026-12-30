//! Shared Apple (`macOS` / `iOS`) `CAMetalLayer` surface validation and `wgpu` surface creation
//! (`M9.1A`).
//!
//! macOS-private EDR configuration lives separately in [`super::macos`].

use std::ffi::c_void;
use std::ptr::NonNull;

#[cfg(any(target_os = "macos", target_os = "ios"))]
use ravia_frame::abi::{RaviaStatus, RaviaSurfaceDesc};

use crate::platform::SurfaceValidationError;

/// `true` when building for Apple `macOS` or `iOS`.
pub const IS_SUPPORTED_TARGET: bool = cfg!(any(target_os = "macos", target_os = "ios"));

/// `true` because Apple Metal swapchains support opt-in `Rgba16Float` Extended Dynamic Range.
pub const SUPPORTS_EDR_RGBA16F: bool = true;

/// Validates Apple `CoreAnimationLayer` surface handles (`primary = CAMetalLayer*`, `secondary == 0`).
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

/// Validates Apple `CAMetalLayer*` handle slots and returns the non-null borrowed layer pointer.
///
/// Compiles unconditionally on all targets so cross-platform fake-boundary unit tests verify
/// Apple handle translation without referencing `wgpu`'s `#[cfg(metal)]`-gated surface target.
///
/// # Errors
/// Returns [`SurfaceValidationError::NullPrimaryHandle`] or
/// [`SurfaceValidationError::UnexpectedSecondaryHandle`].
pub fn build_layer_ptr(
    primary: *mut c_void,
    secondary: *mut c_void,
) -> Result<NonNull<c_void>, SurfaceValidationError> {
    validate_handles(primary, secondary)?;
    NonNull::new(primary).ok_or(SurfaceValidationError::NullPrimaryHandle)
}

/// Builds a `wgpu::SurfaceTargetUnsafe::CoreAnimationLayer` from validated Apple handle slots.
///
/// # Errors
/// Returns [`SurfaceValidationError::NullPrimaryHandle`] or
/// [`SurfaceValidationError::UnexpectedSecondaryHandle`].
#[cfg(any(target_os = "macos", target_os = "ios"))]
pub fn build_surface_target(
    primary: *mut c_void,
    secondary: *mut c_void,
) -> Result<wgpu::SurfaceTargetUnsafe, SurfaceValidationError> {
    let layer = build_layer_ptr(primary, secondary)?;
    Ok(wgpu::SurfaceTargetUnsafe::CoreAnimationLayer(
        layer.as_ptr(),
    ))
}

/// Creates a live Metal `wgpu::Surface` bound to a borrowed `CAMetalLayer*`.
///
/// # Safety
/// `desc.native_handle_primary` must be a live, valid `CAMetalLayer*` that outlives the returned
/// `wgpu::Surface<'static>`. Rust never releases or frees the host's layer.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidArgument`] if handle validation fails or
/// [`RaviaStatus::GpuInitFailed`] if `wgpu::Instance::create_surface_unsafe` fails.
#[cfg(any(target_os = "macos", target_os = "ios"))]
pub unsafe fn create_wgpu_surface(
    instance: &wgpu::Instance,
    desc: &RaviaSurfaceDesc,
) -> Result<wgpu::Surface<'static>, RaviaStatus> {
    let target = build_surface_target(desc.native_handle_primary, desc.native_handle_secondary)
        .map_err(SurfaceValidationError::to_status)?;
    // SAFETY: Caller guarantees `native_handle_primary` is a live `CAMetalLayer*` that outlives
    // the returned `wgpu::Surface<'static>`.
    unsafe { instance.create_surface_unsafe(target) }.map_err(|_| RaviaStatus::GpuInitFailed)
}
