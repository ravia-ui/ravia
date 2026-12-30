//! Linux `Wayland` (`wl_surface*`, `wl_display*`) and `X11` (`Window` XID, `Display*`) surface
//! validation and Vulkan `wgpu` surface creation (`M9.1A` `A1.1`).

use std::ffi::{c_ulong, c_void};
use std::ptr::NonNull;

use raw_window_handle::{
    RawDisplayHandle, RawWindowHandle, WaylandDisplayHandle, WaylandWindowHandle,
    XlibDisplayHandle, XlibWindowHandle,
};

use crate::platform::SurfaceValidationError;
#[cfg(target_os = "linux")]
use ravia_frame::abi::{RaviaStatus, RaviaSurfaceDesc};
#[cfg(target_os = "linux")]
use ravia_frame::abi_surface::{SURFACE_KIND_WAYLAND, SURFACE_KIND_X11};

/// `true` when building for Linux (`linux-arm64` / `linux-x64`).
pub const IS_SUPPORTED_TARGET: bool = cfg!(target_os = "linux");

#[cfg(any(target_os = "windows", target_pointer_width = "32"))]
const fn xid_to_c_ulong(xid: u32) -> c_ulong {
    xid
}

#[cfg(not(any(target_os = "windows", target_pointer_width = "32")))]
fn xid_to_c_ulong(xid: u32) -> c_ulong {
    c_ulong::from(xid)
}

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

/// Validates X11 surface handles (`primary = 32-bit integer XID`, `secondary = Display*`).
///
/// The `window_id` slot stores an X11 integer XID (`1..=u32::MAX`) cast to `*mut c_void` and is
/// strictly checked as an integer without ever dereferencing it (`A1.1`). Values `> u32::MAX`
/// are rejected with [`SurfaceValidationError::InvalidX11WindowId`] so LP64/LLP64 RIDs behave
/// identically and swapped 64-bit `Display*` pointers are caught before FFI conversion.
///
/// # Errors
/// Returns [`SurfaceValidationError::NullPrimaryHandle`] when `window_id` is zero,
/// [`SurfaceValidationError::InvalidX11WindowId`] when `window_id` exceeds `u32::MAX`, or
/// [`SurfaceValidationError::NullSecondaryHandle`] when `display` is null.
pub fn validate_x11_handles(
    window_id: *mut c_void,
    display: *mut c_void,
) -> Result<(), SurfaceValidationError> {
    let raw = window_id as usize;
    if raw == 0 {
        return Err(SurfaceValidationError::NullPrimaryHandle);
    }
    if u32::try_from(raw).is_err() {
        return Err(SurfaceValidationError::InvalidX11WindowId);
    }
    if display.is_null() {
        return Err(SurfaceValidationError::NullSecondaryHandle);
    }
    Ok(())
}

/// Builds `(RawDisplayHandle, RawWindowHandle)` for a Linux Wayland `(wl_surface*, wl_display*)`
/// pair without invoking any live Vulkan driver (unit-tested across all targets).
///
/// # Errors
/// Returns [`SurfaceValidationError::NullPrimaryHandle`] or
/// [`SurfaceValidationError::NullSecondaryHandle`].
pub fn build_wayland_raw_handles(
    wl_surface: *mut c_void,
    wl_display: *mut c_void,
) -> Result<(RawDisplayHandle, RawWindowHandle), SurfaceValidationError> {
    validate_wayland_handles(wl_surface, wl_display)?;
    let surface_nn = NonNull::new(wl_surface).ok_or(SurfaceValidationError::NullPrimaryHandle)?;
    let display_nn = NonNull::new(wl_display).ok_or(SurfaceValidationError::NullSecondaryHandle)?;
    let raw_display_handle = RawDisplayHandle::Wayland(WaylandDisplayHandle::new(display_nn));
    let raw_window_handle = RawWindowHandle::Wayland(WaylandWindowHandle::new(surface_nn));
    Ok((raw_display_handle, raw_window_handle))
}

/// Builds `(RawDisplayHandle, RawWindowHandle)` for a Linux X11 `(Window XID, Display*)` pair
/// without dereferencing the integer XID or invoking any live Vulkan driver (unit-tested across
/// all targets).
///
/// Pinned `wgpu-hal 24.0.4` (`vkCreateXlibSurfaceKHR`) uses only `(Display*, Window)` and ignores
/// `XlibDisplayHandle::screen` (`0`) and `XlibWindowHandle::visual_id` (`0`).
///
/// # Errors
/// Returns [`SurfaceValidationError::NullPrimaryHandle`],
/// [`SurfaceValidationError::InvalidX11WindowId`], or
/// [`SurfaceValidationError::NullSecondaryHandle`].
pub fn build_x11_raw_handles(
    window_id: *mut c_void,
    display: *mut c_void,
) -> Result<(RawDisplayHandle, RawWindowHandle), SurfaceValidationError> {
    validate_x11_handles(window_id, display)?;
    let xid_u32 = u32::try_from(window_id as usize)
        .map_err(|_| SurfaceValidationError::InvalidX11WindowId)?;
    let display_nn = NonNull::new(display).ok_or(SurfaceValidationError::NullSecondaryHandle)?;
    let raw_display_handle = RawDisplayHandle::Xlib(XlibDisplayHandle::new(Some(display_nn), 0));
    let raw_window_handle = RawWindowHandle::Xlib(XlibWindowHandle::new(xid_to_c_ulong(xid_u32)));
    Ok((raw_display_handle, raw_window_handle))
}

/// Creates a live Vulkan `wgpu::Surface` bound strictly to the requested Linux windowing backend
/// (`SURFACE_KIND_WAYLAND` or `SURFACE_KIND_X11`; never coerces Wayland to X11 or vice versa).
///
/// # Safety
/// - For `SURFACE_KIND_WAYLAND`, `native_handle_primary` (`wl_surface*`) and
///   `native_handle_secondary` (`wl_display*`) must remain live on the owning connection until the
///   returned `wgpu::Surface<'static>` is dropped.
/// - For `SURFACE_KIND_X11`, `native_handle_primary` must be a valid live 32-bit Xlib `Window` XID
///   and `native_handle_secondary` must be its owning live `Display*` until drop.
/// - Rust never frees the host's display connection or window handles.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidArgument`] if handle or kind validation fails, or
/// [`RaviaStatus::GpuInitFailed`] if `wgpu::Instance::create_surface_unsafe` fails.
#[cfg(target_os = "linux")]
pub unsafe fn create_wgpu_surface(
    instance: &wgpu::Instance,
    desc: &RaviaSurfaceDesc,
) -> Result<wgpu::Surface<'static>, RaviaStatus> {
    let (raw_display_handle, raw_window_handle) = match desc.kind {
        SURFACE_KIND_WAYLAND => {
            build_wayland_raw_handles(desc.native_handle_primary, desc.native_handle_secondary)
                .map_err(SurfaceValidationError::to_status)?
        }
        SURFACE_KIND_X11 => {
            build_x11_raw_handles(desc.native_handle_primary, desc.native_handle_secondary)
                .map_err(SurfaceValidationError::to_status)?
        }
        _ => return Err(RaviaStatus::InvalidArgument),
    };
    let target = wgpu::SurfaceTargetUnsafe::RawHandle {
        raw_display_handle,
        raw_window_handle,
    };
    // SAFETY: Caller guarantees Wayland or X11 display and window handles remain live past drop.
    unsafe { instance.create_surface_unsafe(target) }.map_err(|_| RaviaStatus::GpuInitFailed)
}
