//! Target-specific native platform modules and pre-`unsafe` surface handle validation (`M9.0` `D2`).
//!
//! `M9.0` establishes disjoint per-OS module files (`apple`, `android`, `windows`, `linux`) with
//! pure handle-validation logic compiled and unit-tested on every target. `M9.1A` migrates Apple
//! and Android surface/font/image implementations here, while `G1` and `H1` implement Windows and
//! Linux backends in their dedicated modules.

pub mod android;
pub mod apple;
pub mod linux;
pub mod windows;

use crate::abi::{RaviaStatus, RaviaSurfaceDesc};
use crate::abi_surface::{
    SURFACE_KIND_ANDROID_NATIVE_WINDOW, SURFACE_KIND_CORE_ANIMATION_LAYER, SURFACE_KIND_NONE,
    SURFACE_KIND_WAYLAND, SURFACE_KIND_WIN32, SURFACE_KIND_X11,
};

/// Structured pre-`unsafe` surface descriptor validation error (`M9.0` `D2`).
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
        SURFACE_KIND_CORE_ANIMATION_LAYER => apple::IS_SUPPORTED_TARGET,
        SURFACE_KIND_ANDROID_NATIVE_WINDOW => android::IS_SUPPORTED_TARGET,
        SURFACE_KIND_WIN32 => windows::IS_SUPPORTED_TARGET,
        SURFACE_KIND_WAYLAND | SURFACE_KIND_X11 => linux::IS_SUPPORTED_TARGET,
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
        SURFACE_KIND_CORE_ANIMATION_LAYER => {
            apple::validate_handles(desc.native_handle_primary, desc.native_handle_secondary)
        }
        SURFACE_KIND_ANDROID_NATIVE_WINDOW => {
            android::validate_handles(desc.native_handle_primary, desc.native_handle_secondary)
        }
        SURFACE_KIND_WIN32 => {
            windows::validate_handles(desc.native_handle_primary, desc.native_handle_secondary)
        }
        SURFACE_KIND_WAYLAND => linux::validate_wayland_handles(
            desc.native_handle_primary,
            desc.native_handle_secondary,
        ),
        SURFACE_KIND_X11 => {
            linux::validate_x11_handles(desc.native_handle_primary, desc.native_handle_secondary)
        }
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
