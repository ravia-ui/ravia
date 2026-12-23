//! Target-specific native platform modules, pre-`unsafe` surface handle validation, `wgpu`
//! backend/surface/device dispatch, and lazy OS font-fallback & image-decode routing (`M9.1A`).
//!
//! Each OS owns a dedicated subdirectory (`apple/`, `android/`, `windows/`, `linux/`) while
//! Taffy layout, shaders, single-pass rendering, adapter selection, and `tiny-skia` software
//! fallback remain 100% shared.

pub mod android;
pub mod apple;
pub mod linux;
pub mod windows;

use crate::abi::{RaviaStatus, RaviaSurfaceDesc};
use crate::abi_surface::{
    SURFACE_KIND_ANDROID_NATIVE_WINDOW, SURFACE_KIND_CORE_ANIMATION_LAYER, SURFACE_KIND_NONE,
    SURFACE_KIND_WAYLAND, SURFACE_KIND_WIN32, SURFACE_KIND_X11,
};
use crate::image_decode::RaviaDecodedImage;
use crate::system_font_fallback::{OsFallbackMatch, OsFallbackQuery};

/// Structured pre-`unsafe` surface descriptor validation error (`M9.0` `D2`, `M9.1A`).
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub enum SurfaceValidationError {
    /// `kind == 0` (`SURFACE_KIND_NONE`) cannot be used to create a live window surface.
    NoneKind,
    /// `kind` is outside the frozen `0..=5` range.
    UnknownKind(u32),
    /// `kind` is valid in the ABI but unsupported by this target OS build.
    UnsupportedOnTarget(u32),
    /// Required primary OS handle slot is null / zero.
    NullPrimaryHandle,
    /// X11 primary handle slot exceeds the 32-bit XID range (`1..=u32::MAX`, `A1.1`).
    InvalidX11WindowId,
    /// Required secondary OS handle slot is null / zero (e.g., Wayland `wl_display*` or X11 `Display*`).
    NullSecondaryHandle,
    /// Secondary OS handle slot must be zero for this surface kind (Apple / Android).
    UnexpectedSecondaryHandle,
    /// `physical_width` or `physical_height` is zero.
    ZeroDimensions,
    /// `dpi_scale` is non-finite or `<= 0.0`.
    InvalidDpiScale,
}

impl SurfaceValidationError {
    /// Converts this validation error into the canonical FFI [`RaviaStatus`].
    #[must_use]
    pub const fn to_status(self) -> RaviaStatus {
        match self {
            Self::NoneKind
            | Self::UnknownKind(_)
            | Self::UnsupportedOnTarget(_)
            | Self::NullPrimaryHandle
            | Self::InvalidX11WindowId
            | Self::NullSecondaryHandle
            | Self::UnexpectedSecondaryHandle
            | Self::ZeroDimensions
            | Self::InvalidDpiScale => RaviaStatus::InvalidArgument,
        }
    }
}

/// Returns `true` when `kind` is compiled and supported on the active target OS.
#[must_use]
pub const fn is_surface_kind_supported_on_current_target(kind: u32) -> bool {
    match kind {
        SURFACE_KIND_CORE_ANIMATION_LAYER => apple::surface::IS_SUPPORTED_TARGET,
        SURFACE_KIND_ANDROID_NATIVE_WINDOW => android::surface::IS_SUPPORTED_TARGET,
        SURFACE_KIND_WIN32 => windows::surface::IS_SUPPORTED_TARGET,
        SURFACE_KIND_WAYLAND | SURFACE_KIND_X11 => linux::surface::IS_SUPPORTED_TARGET,
        _ => false,
    }
}

/// Validates a [`RaviaSurfaceDesc`]'s kind, handle slots, dimensions, and DPI scale without
/// checking whether the current target OS compiles that backend (used by pure cross-platform tests).
///
/// # Errors
/// Returns a structured [`SurfaceValidationError`] on any invalid field or handle slot.
pub fn validate_surface_desc_shape(desc: &RaviaSurfaceDesc) -> Result<(), SurfaceValidationError> {
    if desc.physical_width == 0 || desc.physical_height == 0 {
        return Err(SurfaceValidationError::ZeroDimensions);
    }
    if !desc.dpi_scale.is_finite() || desc.dpi_scale <= 0.0 {
        return Err(SurfaceValidationError::InvalidDpiScale);
    }

    match desc.kind {
        SURFACE_KIND_NONE => Err(SurfaceValidationError::NoneKind),
        SURFACE_KIND_CORE_ANIMATION_LAYER => apple::surface::validate_handles(
            desc.native_handle_primary,
            desc.native_handle_secondary,
        ),
        SURFACE_KIND_ANDROID_NATIVE_WINDOW => android::surface::validate_handles(
            desc.native_handle_primary,
            desc.native_handle_secondary,
        ),
        SURFACE_KIND_WIN32 => windows::surface::validate_handles(
            desc.native_handle_primary,
            desc.native_handle_secondary,
        ),
        SURFACE_KIND_WAYLAND => linux::surface::validate_wayland_handles(
            desc.native_handle_primary,
            desc.native_handle_secondary,
        ),
        SURFACE_KIND_X11 => linux::surface::validate_x11_handles(
            desc.native_handle_primary,
            desc.native_handle_secondary,
        ),
        unknown => Err(SurfaceValidationError::UnknownKind(unknown)),
    }
}

/// Validates [`RaviaSurfaceDesc`] both structurally and against the active target OS before any
/// `unsafe` handle conversion or `wgpu::Instance` initialization.
///
/// # Errors
/// Returns [`SurfaceValidationError`] (mapping to [`RaviaStatus::InvalidArgument`]) when any
/// handle, kind, dimension, or DPI invariant fails.
pub fn validate_surface_desc_handles(
    desc: &RaviaSurfaceDesc,
) -> Result<(), SurfaceValidationError> {
    match desc.kind {
        SURFACE_KIND_NONE => return Err(SurfaceValidationError::NoneKind),
        SURFACE_KIND_CORE_ANIMATION_LAYER
        | SURFACE_KIND_ANDROID_NATIVE_WINDOW
        | SURFACE_KIND_WIN32
        | SURFACE_KIND_WAYLAND
        | SURFACE_KIND_X11 => {
            if !is_surface_kind_supported_on_current_target(desc.kind) {
                return Err(SurfaceValidationError::UnsupportedOnTarget(desc.kind));
            }
        }
        unknown => return Err(SurfaceValidationError::UnknownKind(unknown)),
    }

    validate_surface_desc_shape(desc)
}

/// Returns the target OS's canonical `wgpu::Backends` selection for live window surfaces (`M9.1A`).
///
/// - Apple (`macOS` / `iOS`): `METAL`
/// - Android: `VULKAN`
/// - Windows (`A2.1`): `DX12` (hardware D3D12 + WARP)
/// - Linux: `VULKAN` (hardware Vulkan + Mesa Lavapipe on Wayland and X11)
#[must_use]
pub const fn surface_wgpu_backends() -> wgpu::Backends {
    if cfg!(any(target_os = "macos", target_os = "ios")) {
        wgpu::Backends::METAL
    } else if cfg!(any(target_os = "android", target_os = "linux")) {
        wgpu::Backends::VULKAN
    } else if cfg!(target_os = "windows") {
        wgpu::Backends::DX12
    } else {
        wgpu::Backends::PRIMARY
    }
}

/// Returns `true` when the active target OS supports opt-in `Rgba16Float` Extended Dynamic Range
/// swapchains when `SURFACE_FLAG_ENABLE_EDR` is requested.
#[must_use]
pub const fn supports_edr_rgba16f() -> bool {
    if cfg!(target_vendor = "apple") {
        apple::surface::SUPPORTS_EDR_RGBA16F
    } else {
        false
    }
}

/// Returns the preferred transparent [`wgpu::CompositeAlphaMode`] for `<NativeHost>` / underlay
/// swapchain compositing on the active target OS.
///
/// On Apple Metal (`wgpu-hal 24.0.4`), `PostMultiplied` is the mode that sets
/// `CAMetalLayer.opaque = NO` while `CoreAnimation` composites premultiplied. Android, Windows,
/// and Linux prefer `PreMultiplied`.
#[must_use]
pub const fn preferred_transparent_alpha_mode() -> wgpu::CompositeAlphaMode {
    if cfg!(target_vendor = "apple") {
        wgpu::CompositeAlphaMode::PostMultiplied
    } else {
        wgpu::CompositeAlphaMode::PreMultiplied
    }
}

/// Dispatches validated OS surface handle creation to the active target platform module.
///
/// # Safety
/// Caller must ensure `desc` holds valid, live borrowed OS handles for `desc.kind` that outlive
/// the returned `wgpu::Surface<'static>`. Rust never frees the host's window or display handles.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidArgument`] for unsupported/invalid handles or
/// [`RaviaStatus::GpuInitFailed`] if `wgpu` surface creation fails.
pub unsafe fn create_wgpu_surface(
    instance: &wgpu::Instance,
    desc: &RaviaSurfaceDesc,
) -> Result<wgpu::Surface<'static>, RaviaStatus> {
    match desc.kind {
        SURFACE_KIND_CORE_ANIMATION_LAYER => {
            #[cfg(any(target_os = "macos", target_os = "ios"))]
            {
                // SAFETY: Caller upholds borrowed `CAMetalLayer*` lifetime documented above.
                unsafe { apple::surface::create_wgpu_surface(instance, desc) }
            }
            #[cfg(not(any(target_os = "macos", target_os = "ios")))]
            {
                let _ = instance;
                Err(RaviaStatus::InvalidArgument)
            }
        }
        SURFACE_KIND_ANDROID_NATIVE_WINDOW => {
            #[cfg(target_os = "android")]
            {
                // SAFETY: Caller upholds acquired `ANativeWindow*` lifetime documented above.
                unsafe { android::surface::create_wgpu_surface(instance, desc) }
            }
            #[cfg(not(target_os = "android"))]
            {
                let _ = instance;
                Err(RaviaStatus::InvalidArgument)
            }
        }
        SURFACE_KIND_WIN32 => {
            #[cfg(target_os = "windows")]
            {
                // SAFETY: Caller upholds borrowed `HWND` (+ optional `HINSTANCE`) lifetime.
                unsafe { windows::surface::create_wgpu_surface(instance, desc) }
            }
            #[cfg(not(target_os = "windows"))]
            {
                let _ = instance;
                Err(RaviaStatus::InvalidArgument)
            }
        }
        SURFACE_KIND_WAYLAND | SURFACE_KIND_X11 => {
            #[cfg(target_os = "linux")]
            {
                // SAFETY: Caller upholds borrowed Wayland/X11 display & window handle lifetimes.
                unsafe { linux::surface::create_wgpu_surface(instance, desc) }
            }
            #[cfg(not(target_os = "linux"))]
            {
                let _ = instance;
                Err(RaviaStatus::InvalidArgument)
            }
        }
        _ => Err(RaviaStatus::InvalidArgument),
    }
}

/// Opens a `wgpu::Device` and `wgpu::Queue` for a live surface adapter on the active target OS.
///
/// Android delegates to `viewport_vulkan::open_android_vulkan_device` for AHB external-memory
/// extensions; Apple, Windows, and Linux use standard `adapter.request_device` with identical
/// [`RaviaStatus::GpuInitFailed`] error mapping.
///
/// # Errors
/// Returns [`RaviaStatus::GpuInitFailed`] when logical device creation fails.
pub fn open_surface_device(
    adapter: &wgpu::Adapter,
    label: &'static str,
    optional_features: wgpu::Features,
    required_limits: wgpu::Limits,
) -> Result<(wgpu::Device, wgpu::Queue), RaviaStatus> {
    #[cfg(target_os = "android")]
    {
        android::surface::open_device(adapter, label, optional_features, required_limits)
    }
    #[cfg(not(target_os = "android"))]
    {
        pollster::block_on(adapter.request_device(
            &wgpu::DeviceDescriptor {
                label: Some(label),
                required_features: optional_features,
                required_limits,
                memory_hints: wgpu::MemoryHints::MemoryUsage,
            },
            None,
        ))
        .map_err(|_| RaviaStatus::GpuInitFailed)
    }
}

/// Applies platform-specific swapchain EDR metadata after `surface.configure(...)` on macOS.
///
/// # Safety
/// On macOS, `desc.native_handle_primary` must be a valid live `CAMetalLayer*` when
/// `desc.kind == SURFACE_KIND_CORE_ANIMATION_LAYER`.
#[cfg(target_os = "macos")]
pub unsafe fn configure_surface_edr(desc: &RaviaSurfaceDesc, format: wgpu::TextureFormat) {
    // SAFETY: Caller guarantees `desc.native_handle_primary` is a live `CAMetalLayer*`.
    unsafe {
        apple::surface::configure_surface_edr(desc, format);
    }
}

/// Applies platform-specific swapchain EDR metadata after `surface.configure(...)` (no-op on
/// non-macOS targets until `G1` verifies Windows DXGI HDR).
///
/// # Safety
/// No-op on non-macOS targets; kept `unsafe` for cross-target signature parity with macOS.
#[cfg(not(target_os = "macos"))]
pub const unsafe fn configure_surface_edr(_desc: &RaviaSurfaceDesc, _format: wgpu::TextureFormat) {}

/// Dispatches a lazy OS system-font fallback query to the active target OS backend.
#[cfg(target_vendor = "apple")]
#[must_use]
pub(crate) fn query_os_font_fallback(query: OsFallbackQuery) -> Option<OsFallbackMatch> {
    apple::font_fallback::query_os_font_fallback(query)
}

/// Dispatches a lazy OS system-font fallback query to the active target OS backend.
#[cfg(target_os = "android")]
#[must_use]
pub(crate) fn query_os_font_fallback(query: OsFallbackQuery) -> Option<OsFallbackMatch> {
    android::font_fallback::query_os_font_fallback(query)
}

/// Dispatches a lazy OS system-font fallback query to the active target OS backend.
#[cfg(target_os = "windows")]
#[must_use]
pub(crate) const fn query_os_font_fallback(query: OsFallbackQuery) -> Option<OsFallbackMatch> {
    windows::font_fallback::query_os_font_fallback(query)
}

/// Dispatches a lazy OS system-font fallback query to the active target OS backend.
#[cfg(target_os = "linux")]
#[must_use]
pub(crate) const fn query_os_font_fallback(query: OsFallbackQuery) -> Option<OsFallbackMatch> {
    linux::font_fallback::query_os_font_fallback(query)
}

/// Dispatches a lazy OS system-font fallback query to the active target OS backend.
#[cfg(not(any(
    target_vendor = "apple",
    target_os = "android",
    target_os = "windows",
    target_os = "linux"
)))]
#[must_use]
pub(crate) const fn query_os_font_fallback(_query: OsFallbackQuery) -> Option<OsFallbackMatch> {
    None
}

/// Decodes `encoded` through the active OS native subsampled fast path when available
/// (`CGImageSource` on Apple), propagating [`RaviaStatus::ImageTooLarge`] immediately and
/// invoking `fallback` on unsupported formats or non-Apple targets.
///
/// # Errors
/// Returns [`RaviaStatus::ImageTooLarge`] or any status returned by `fallback`.
pub(crate) fn decode_with_os_fast_path<F>(
    encoded: &[u8],
    max_width_px: u32,
    max_height_px: u32,
    max_edge_px: u32,
    fallback: F,
) -> Result<RaviaDecodedImage, RaviaStatus>
where
    F: FnOnce() -> Result<RaviaDecodedImage, RaviaStatus>,
{
    #[cfg(target_vendor = "apple")]
    {
        match apple::image_decode::decode_apple_fit(
            encoded,
            max_width_px,
            max_height_px,
            max_edge_px,
        ) {
            Ok(img) => Ok(img),
            Err(RaviaStatus::ImageTooLarge) => Err(RaviaStatus::ImageTooLarge),
            Err(_) => fallback(),
        }
    }
    #[cfg(not(target_vendor = "apple"))]
    {
        let _ = (encoded, max_width_px, max_height_px, max_edge_px);
        fallback()
    }
}
