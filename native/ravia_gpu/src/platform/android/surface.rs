//! Android `ANativeWindow` surface validation, `raw-window-handle` conversion, and Vulkan device
//! initialization (`M9.1A`).

use std::ffi::c_void;
use std::ptr::NonNull;

use raw_window_handle::{
    AndroidDisplayHandle, AndroidNdkWindowHandle, RawDisplayHandle, RawWindowHandle,
};

use crate::platform::SurfaceValidationError;
#[cfg(target_os = "android")]
use ravia_frame::abi::{RaviaStatus, RaviaSurfaceDesc};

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

/// Builds `(RawDisplayHandle, RawWindowHandle)` for an Android `ANativeWindow*` without invoking
/// any live Vulkan driver (unit-tested across all targets).
///
/// # Errors
/// Returns [`SurfaceValidationError::NullPrimaryHandle`] or
/// [`SurfaceValidationError::UnexpectedSecondaryHandle`].
pub fn build_raw_handles(
    primary: *mut c_void,
    secondary: *mut c_void,
) -> Result<(RawDisplayHandle, RawWindowHandle), SurfaceValidationError> {
    validate_handles(primary, secondary)?;
    let window_ptr = NonNull::new(primary).ok_or(SurfaceValidationError::NullPrimaryHandle)?;
    let raw_display_handle = RawDisplayHandle::Android(AndroidDisplayHandle::new());
    let raw_window_handle = RawWindowHandle::AndroidNdk(AndroidNdkWindowHandle::new(window_ptr));
    Ok((raw_display_handle, raw_window_handle))
}

/// Creates a live Vulkan `wgpu::Surface` bound to an acquired Android `ANativeWindow*`.
///
/// # Safety
/// `desc.native_handle_primary` must be a live, acquired `ANativeWindow*` that outlives the
/// returned `wgpu::Surface<'static>`. Rust never releases the host's `ANativeWindow`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidArgument`] if handle validation fails or
/// [`RaviaStatus::GpuInitFailed`] if `wgpu::Instance::create_surface_unsafe` fails.
#[cfg(target_os = "android")]
pub unsafe fn create_wgpu_surface(
    instance: &wgpu::Instance,
    desc: &RaviaSurfaceDesc,
) -> Result<wgpu::Surface<'static>, RaviaStatus> {
    let (raw_display_handle, raw_window_handle) =
        build_raw_handles(desc.native_handle_primary, desc.native_handle_secondary)
            .map_err(SurfaceValidationError::to_status)?;
    let target = wgpu::SurfaceTargetUnsafe::RawHandle {
        raw_display_handle,
        raw_window_handle,
    };
    // SAFETY: Caller guarantees `native_handle_primary` is a live `ANativeWindow*` acquired via
    // `ANativeWindow_fromSurface` that outlives the returned `wgpu::Surface<'static>`.
    unsafe { instance.create_surface_unsafe(target) }.map_err(|_| RaviaStatus::GpuInitFailed)
}

/// Opens an Android Vulkan `wgpu::Device` + `wgpu::Queue` with AHB external-memory extensions.
///
/// # Errors
/// Returns [`RaviaStatus::GpuInitFailed`] if device creation fails.
#[cfg(target_os = "android")]
pub fn open_device(
    adapter: &wgpu::Adapter,
    label: &'static str,
    optional_features: wgpu::Features,
    required_limits: wgpu::Limits,
) -> Result<(wgpu::Device, wgpu::Queue), RaviaStatus> {
    crate::viewport_vulkan::open_android_vulkan_device(
        adapter,
        label,
        optional_features,
        required_limits,
    )
}
