//! Apple (`macOS` / `iOS`) `CAMetalLayer` surface validation, `wgpu` surface creation, and macOS
//! Extended Dynamic Range (`Rgba16Float`) layer configuration (`M9.1A`).

use std::ffi::c_void;
use std::ptr::NonNull;

#[cfg(target_os = "macos")]
use foreign_types::ForeignTypeRef;

#[cfg(any(target_os = "macos", target_os = "ios"))]
use crate::abi::{RaviaStatus, RaviaSurfaceDesc};
#[cfg(target_os = "macos")]
use crate::abi_surface::SURFACE_KIND_CORE_ANIMATION_LAYER;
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

/// Enables `CAMetalLayer.wantsExtendedDynamicRangeContent = YES` on macOS when the swapchain
/// negotiates `Rgba16Float`.
///
/// # Safety
/// `desc.native_handle_primary` must be a valid, live `CAMetalLayer*` when
/// `desc.kind == SURFACE_KIND_CORE_ANIMATION_LAYER`.
#[cfg(target_os = "macos")]
pub unsafe fn configure_surface_edr(desc: &RaviaSurfaceDesc, format: wgpu::TextureFormat) {
    if format == wgpu::TextureFormat::Rgba16Float && desc.kind == SURFACE_KIND_CORE_ANIMATION_LAYER
    {
        // SAFETY: Caller guarantees `native_handle_primary` is a valid live `CAMetalLayer*`.
        let layer = unsafe { metal::MetalLayerRef::from_ptr(desc.native_handle_primary.cast()) };
        layer.set_wants_extended_dynamic_range_content(true);
    }
}
