//! Windows `Win32` (`HWND` + optional `HINSTANCE`) surface validation and D3D12 `wgpu` surface
//! creation (`M9.1A` `A2.1`).

use std::ffi::c_void;
use std::num::NonZeroIsize;

use raw_window_handle::{
    RawDisplayHandle, RawWindowHandle, Win32WindowHandle, WindowsDisplayHandle,
};

use crate::platform::SurfaceValidationError;
#[cfg(target_os = "windows")]
use ravia_frame::abi::{RaviaStatus, RaviaSurfaceDesc};

/// `true` when building for Windows (`win-arm64` / `win-x64`).
pub const IS_SUPPORTED_TARGET: bool = cfg!(target_os = "windows");

/// Validates Win32 surface handles (`primary = HWND`, `secondary = optional HINSTANCE`).
///
/// `Ravia` selects `wgpu::Backends::DX12` on Windows (hardware D3D12 + WARP per `surfaces.md`),
/// which uses only `HWND` while preserving `HINSTANCE` forwarding whenever non-null.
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

/// Builds `(RawDisplayHandle, RawWindowHandle)` for a Win32 `HWND` and optional `HINSTANCE`
/// without touching any live D3D12 driver (unit-tested across all targets).
///
/// # Errors
/// Returns [`SurfaceValidationError::NullPrimaryHandle`] when `hwnd` is null.
pub fn build_raw_handles(
    hwnd: *mut c_void,
    hinstance: *mut c_void,
) -> Result<(RawDisplayHandle, RawWindowHandle), SurfaceValidationError> {
    validate_handles(hwnd, hinstance)?;
    let hwnd_nz =
        NonZeroIsize::new(hwnd as isize).ok_or(SurfaceValidationError::NullPrimaryHandle)?;
    let mut win_handle = Win32WindowHandle::new(hwnd_nz);
    win_handle.hinstance = NonZeroIsize::new(hinstance as isize);
    let raw_display_handle = RawDisplayHandle::Windows(WindowsDisplayHandle::new());
    let raw_window_handle = RawWindowHandle::Win32(win_handle);
    Ok((raw_display_handle, raw_window_handle))
}

/// Creates a live D3D12 `wgpu::Surface` bound to a borrowed Win32 `HWND` (+ optional `HINSTANCE`).
///
/// # Safety
/// `desc.native_handle_primary` must be a live, valid `HWND` owned by the host that outlives the
/// returned `wgpu::Surface<'static>`. If `desc.native_handle_secondary` is non-null, it must be
/// the matching `HINSTANCE`. Rust never destroys the host's window.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidArgument`] if handle validation fails or
/// [`RaviaStatus::GpuInitFailed`] if `wgpu::Instance::create_surface_unsafe` fails.
#[cfg(target_os = "windows")]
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
    // SAFETY: Caller guarantees `HWND` (and optional `HINSTANCE`) remain live past surface drop.
    unsafe { instance.create_surface_unsafe(target) }.map_err(|_| RaviaStatus::GpuInitFailed)
}
