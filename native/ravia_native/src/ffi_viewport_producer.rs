//! Panic-safe C ABI entrypoints registering and rendering native `<GpuViewport>` producers
//! (`ravia_{surface,headless}_viewport_{attach,render}_producer`).

use std::panic::AssertUnwindSafe;

use crate::abi::{ffi_catch, RaviaStatus};
use crate::abi_viewport::{RaviaNativeProducerArgs, RaviaViewportHandle, PRODUCER_KIND_NONE};
use crate::gpu::{RaviaHeadless, RaviaSurface, SharedRenderer};

#[inline]
fn is_non_null_aligned<T>(ptr: *const T) -> bool {
    !ptr.is_null() && ptr.is_aligned()
}

/// # Safety
/// `args` must be null or point to a readable, aligned [`RaviaNativeProducerArgs`].
unsafe fn attach_impl(
    renderer: &mut SharedRenderer,
    handle: RaviaViewportHandle,
    kind: u32,
    args: *const RaviaNativeProducerArgs,
) -> Result<(), RaviaStatus> {
    let args = if args.is_null() {
        if kind != PRODUCER_KIND_NONE {
            return Err(RaviaStatus::NullPointer);
        }
        RaviaNativeProducerArgs::default()
    } else {
        if !args.is_aligned() {
            return Err(RaviaStatus::InvalidArgument);
        }
        // SAFETY: Non-null aligned pointer checked above; caller guarantees it is readable.
        unsafe { *args }
    };
    renderer.attach_viewport_producer(handle, kind, &args)
}

/// Attaches (`kind` = `PRODUCER_KIND_CLEAR` / `PRODUCER_KIND_THREE`) or detaches
/// (`PRODUCER_KIND_NONE`) a native producer on a live surface's viewport.
///
/// # Safety
/// `surface` must be a valid live handle; `args` must be null (only for `PRODUCER_KIND_NONE`) or
/// point to a readable, aligned [`RaviaNativeProducerArgs`].
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_attach_producer(
    surface: *mut RaviaSurface,
    handle: RaviaViewportHandle,
    kind: u32,
    args: *const RaviaNativeProducerArgs,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live surface pointer checked above.
        let surf = unsafe { &mut *surface };
        // SAFETY: Delegated helper validates `args`.
        unsafe { attach_impl(surf.renderer_mut(), handle, kind, args) }
    }))
}

/// Renders the attached native producer into a live surface's viewport texture.
///
/// # Safety
/// `surface` must be a valid live handle created by [`crate::ravia_surface_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_viewport_render_producer(
    surface: *mut RaviaSurface,
    handle: RaviaViewportHandle,
    dpi_scale: f32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live surface pointer checked above.
        let surf = unsafe { &mut *surface };
        surf.renderer_mut()
            .render_viewport_producer(handle, dpi_scale)
    }))
}

/// Attaches or detaches a native producer on a headless renderer's viewport.
///
/// # Safety
/// `headless` must be a valid live handle; `args` must be null (only for `PRODUCER_KIND_NONE`) or
/// point to a readable, aligned [`RaviaNativeProducerArgs`].
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_attach_producer(
    headless: *mut RaviaHeadless,
    handle: RaviaViewportHandle,
    kind: u32,
    args: *const RaviaNativeProducerArgs,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live headless pointer checked above.
        let renderer = unsafe { &mut *headless };
        // SAFETY: Delegated helper validates `args`.
        unsafe { attach_impl(renderer.renderer_mut(), handle, kind, args) }
    }))
}

/// Renders the attached native producer into a headless renderer's viewport texture.
///
/// # Safety
/// `headless` must be a valid handle created by [`crate::ravia_headless_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_headless_viewport_render_producer(
    headless: *mut RaviaHeadless,
    handle: RaviaViewportHandle,
    dpi_scale: f32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(headless.cast_const()) {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned live headless pointer checked above.
        let renderer = unsafe { &mut *headless };
        renderer
            .renderer_mut()
            .render_viewport_producer(handle, dpi_scale)
    }))
}
