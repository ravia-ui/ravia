//! Frozen native surface handle kind constants (`0..=5`) and compile-time
//! `#[repr(C)]` layout assertions for [`RaviaSurfaceDesc`] (`M9.0` `D2`).

use std::mem::{align_of, offset_of, size_of};

use crate::abi::RaviaSurfaceDesc;

/// Native surface kind: unspecified / invalid for live window surfaces.
pub const SURFACE_KIND_NONE: u32 = 0;

/// Native surface kind: Apple macOS / iOS `CAMetalLayer*` (`secondary == 0`).
pub const SURFACE_KIND_CORE_ANIMATION_LAYER: u32 = 1;

/// Native surface kind: Android `ANativeWindow*` acquired from `SurfaceView` (`secondary == 0`).
pub const SURFACE_KIND_ANDROID_NATIVE_WINDOW: u32 = 2;

/// Native surface kind: Windows Win32 (`primary = HWND`, `secondary = HINSTANCE`).
pub const SURFACE_KIND_WIN32: u32 = 3;

/// Native surface kind: Linux Wayland (`primary = wl_surface*`, `secondary = wl_display*`).
pub const SURFACE_KIND_WAYLAND: u32 = 4;

/// Native surface kind: Linux X11 (`primary = Xlib Window ID`, `secondary = Display*`).
///
/// The primary slot stores an integer XID cast to `*mut c_void` and must never be dereferenced.
pub const SURFACE_KIND_X11: u32 = 5;

/// Exact byte size of [`RaviaSurfaceDesc`] on 64-bit targets (`40` bytes).
pub const RAVIA_SURFACE_DESC_SIZE_64: usize = 40;

/// Exact alignment of [`RaviaSurfaceDesc`] on 64-bit targets (`8` bytes).
pub const RAVIA_SURFACE_DESC_ALIGN_64: usize = 8;

#[cfg(target_pointer_width = "64")]
const _: () = {
    assert!(size_of::<RaviaSurfaceDesc>() == RAVIA_SURFACE_DESC_SIZE_64);
    assert!(align_of::<RaviaSurfaceDesc>() == RAVIA_SURFACE_DESC_ALIGN_64);
    assert!(offset_of!(RaviaSurfaceDesc, native_handle_primary) == 0);
    assert!(offset_of!(RaviaSurfaceDesc, native_handle_secondary) == 8);
    assert!(offset_of!(RaviaSurfaceDesc, kind) == 16);
    assert!(offset_of!(RaviaSurfaceDesc, present_mode) == 20);
    assert!(offset_of!(RaviaSurfaceDesc, physical_width) == 24);
    assert!(offset_of!(RaviaSurfaceDesc, physical_height) == 28);
    assert!(offset_of!(RaviaSurfaceDesc, dpi_scale) == 32);
    assert!(offset_of!(RaviaSurfaceDesc, flags) == 36);
};
