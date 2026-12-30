//! macOS-private `CAMetalLayer` Extended Dynamic Range (`Rgba16Float`) configuration (`M9.1A`).
//!
//! Kept in its own file distinct from shared Apple [`super::surface`] so private macOS surface
//! edits do not force iOS-only checks while shared Apple edits select both macOS and iOS.

#[cfg(target_os = "macos")]
use foreign_types::ForeignTypeRef;
#[cfg(target_os = "macos")]
use ravia_frame::abi::RaviaSurfaceDesc;
use ravia_frame::abi_surface::SURFACE_KIND_CORE_ANIMATION_LAYER;

/// Portable predicate deciding whether macOS EDR metadata should be enabled on a configured
/// swapchain surface (`SURFACE_KIND_CORE_ANIMATION_LAYER` + `Rgba16Float`).
#[must_use]
pub const fn should_enable_macos_edr(kind: u32, format: wgpu::TextureFormat) -> bool {
    kind == SURFACE_KIND_CORE_ANIMATION_LAYER && matches!(format, wgpu::TextureFormat::Rgba16Float)
}

/// Enables `CAMetalLayer.wantsExtendedDynamicRangeContent = YES` on macOS when the swapchain
/// negotiates `Rgba16Float`.
///
/// # Safety
/// `desc.native_handle_primary` must be a valid, live `CAMetalLayer*` when
/// `desc.kind == SURFACE_KIND_CORE_ANIMATION_LAYER`.
#[cfg(target_os = "macos")]
pub unsafe fn configure_surface_edr(desc: &RaviaSurfaceDesc, format: wgpu::TextureFormat) {
    if should_enable_macos_edr(desc.kind, format) {
        // SAFETY: Caller guarantees `native_handle_primary` is a valid live `CAMetalLayer*`.
        let layer = unsafe { metal::MetalLayerRef::from_ptr(desc.native_handle_primary.cast()) };
        layer.set_wants_extended_dynamic_range_content(true);
    }
}
