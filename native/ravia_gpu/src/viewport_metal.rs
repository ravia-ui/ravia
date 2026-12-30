//! Direct Apple `IOSurfaceRef` -> `MTLDevice::newTextureWithDescriptor:iosurface:plane:` ->
//! `wgpu_hal::api::Metal` zero-copy texture importer for `<GpuViewport>` (`M5c.2`).

#![cfg(target_vendor = "apple")]

use std::ffi::c_void;

use core_foundation_sys::base::{CFRelease, CFRetain};
use foreign_types::ForeignType;

use ravia_frame::abi::RaviaStatus;

type IOSurfaceRef = *const c_void;

/// `FourCC` `'BGRA'`: 32-bit BGRA (`kCVPixelFormatType_32BGRA`, `MTLPixelFormatBGRA8Unorm`).
pub const IOSURFACE_PIXEL_FORMAT_BGRA: u32 = 0x4247_5241;

/// `FourCC` `'RGBA'`: 32-bit RGBA (`MTLPixelFormatRGBA8Unorm`).
pub const IOSURFACE_PIXEL_FORMAT_RGBA: u32 = 0x5247_4241;

/// C-ABI release callback invoked once Metal finishes sampling an imported `IOSurface`.
pub type ExternalReleaseCallback = unsafe extern "C" fn(*mut c_void);

#[link(name = "IOSurface", kind = "framework")]
extern "C" {
    fn IOSurfaceGetWidth(buffer: IOSurfaceRef) -> usize;
    fn IOSurfaceGetHeight(buffer: IOSurfaceRef) -> usize;
    fn IOSurfaceGetPixelFormat(buffer: IOSurfaceRef) -> u32;
}

#[link(name = "objc", kind = "dylib")]
extern "C" {
    fn sel_registerName(name: *const std::ffi::c_char) -> *mut c_void;
    fn objc_msgSend(receiver: *mut c_void, sel: *mut c_void) -> *mut c_void;
}

/// Owned `IOSurfaceRef` + optional producer release callback retired via
/// `wgpu::Queue::on_submitted_work_done` after Metal finishes sampling the imported frame.
pub struct AppleViewportBacking {
    iosurface: IOSurfaceRef,
    release_cb: Option<ExternalReleaseCallback>,
    release_ctx: *mut c_void,
}

// SAFETY: `IOSurfaceRef` is atomically CF-refcounted and the producer guarantees `release_cb`
// is safe to invoke from `wgpu::Queue::on_submitted_work_done` / `device.poll`.
unsafe impl Send for AppleViewportBacking {}

impl AppleViewportBacking {
    /// Attaches the producer release callback once all fallible validation and budget checks pass.
    pub const fn attach_release_callback(
        &mut self,
        release_cb: Option<ExternalReleaseCallback>,
        release_ctx: *mut c_void,
    ) {
        self.release_cb = release_cb;
        self.release_ctx = release_ctx;
    }
}

impl Drop for AppleViewportBacking {
    fn drop(&mut self) {
        if !self.iosurface.is_null() {
            // SAFETY: `self.iosurface` was retained (+1) via `CFRetain` upon successful import.
            unsafe {
                CFRelease(self.iosurface);
            }
            self.iosurface = std::ptr::null();
        }
        if let Some(cb) = self.release_cb.take() {
            // SAFETY: Caller guarantees `cb(release_ctx)` is safe once GPU sampling has finished.
            unsafe {
                cb(self.release_ctx);
            }
        }
    }
}

/// Result of importing a borrowed Apple `IOSurfaceRef` zero-copy into `wgpu`.
pub struct ImportedAppleViewportTexture {
    /// Wrapped `wgpu::Texture` (`Bgra8Unorm` or `Rgba8Unorm`, zero CPU pixel copies).
    pub texture: wgpu::Texture,
    /// Owned backing released once Metal finishes executing referencing command buffers.
    pub backing: AppleViewportBacking,
    /// Surface width in physical pixels.
    pub width: u32,
    /// Surface height in physical pixels.
    pub height: u32,
    /// Estimated GPU memory footprint (`width * height * 4`).
    pub byte_size: u64,
}

/// Imports a borrowed Apple `IOSurfaceRef` directly as a `wgpu::Texture` on `device`'s underlying
/// `MTLDevice` via `newTextureWithDescriptor:iosurface:plane:0` (zero `CVPixelBuffer` intermediate).
///
/// On error, `release_cb` is **never** invoked; the caller retains full frame ownership.
///
/// # Safety
/// `iosurface` must be a valid, live `IOSurfaceRef` for the duration of this call. When `release_cb`
/// is `Some`, it must be safe to invoke once with `release_ctx` after GPU work referencing the
/// imported texture completes.
///
/// # Errors
/// Returns [`RaviaStatus::NullPointer`], [`RaviaStatus::InvalidArgument`],
/// [`RaviaStatus::UnsupportedFormat`], or [`RaviaStatus::RenderFailed`].
#[allow(clippy::too_many_arguments)]
pub unsafe fn import_iosurface(
    device: &wgpu::Device,
    iosurface: *const c_void,
    expected_width: u32,
    expected_height: u32,
    max_texture_dim: u32,
    release_cb: Option<ExternalReleaseCallback>,
    release_ctx: *mut c_void,
) -> Result<ImportedAppleViewportTexture, RaviaStatus> {
    if iosurface.is_null() {
        return Err(RaviaStatus::NullPointer);
    }

    // SAFETY: Caller guarantees `iosurface` is a valid `IOSurfaceRef`.
    let (raw_w, raw_h, fourcc) = unsafe {
        (
            IOSurfaceGetWidth(iosurface),
            IOSurfaceGetHeight(iosurface),
            IOSurfaceGetPixelFormat(iosurface),
        )
    };

    let (mtl_fmt, wgpu_fmt) = match fourcc {
        IOSURFACE_PIXEL_FORMAT_BGRA => (
            metal::MTLPixelFormat::BGRA8Unorm,
            wgpu::TextureFormat::Bgra8Unorm,
        ),
        IOSURFACE_PIXEL_FORMAT_RGBA => (
            metal::MTLPixelFormat::RGBA8Unorm,
            wgpu::TextureFormat::Rgba8Unorm,
        ),
        _ => return Err(RaviaStatus::UnsupportedFormat),
    };

    let Ok(width) = u32::try_from(raw_w) else {
        return Err(RaviaStatus::InvalidArgument);
    };
    let Ok(height) = u32::try_from(raw_h) else {
        return Err(RaviaStatus::InvalidArgument);
    };
    if width == 0
        || height == 0
        || width > max_texture_dim
        || height > max_texture_dim
        || (expected_width != 0 && expected_width != width)
        || (expected_height != 0 && expected_height != height)
    {
        return Err(RaviaStatus::InvalidArgument);
    }

    // SAFETY: `iosurface` and its dimensions/pixel format were validated above and remain live across the import call.
    let texture = unsafe {
        wrap_iosurface_as_wgpu_texture(device, iosurface, width, height, mtl_fmt, wgpu_fmt)?
    };

    // SAFETY: `iosurface` is valid and import succeeded; retain (+1) for `AppleViewportBacking`.
    let retained_surface = unsafe { CFRetain(iosurface) };
    let backing = AppleViewportBacking {
        iosurface: retained_surface,
        release_cb,
        release_ctx,
    };

    Ok(ImportedAppleViewportTexture {
        texture,
        backing,
        width,
        height,
        byte_size: u64::from(width) * u64::from(height) * 4,
    })
}

unsafe fn wrap_iosurface_as_wgpu_texture(
    device: &wgpu::Device,
    iosurface: IOSurfaceRef,
    width: u32,
    height: u32,
    mtl_fmt: metal::MTLPixelFormat,
    wgpu_fmt: wgpu::TextureFormat,
) -> Result<wgpu::Texture, RaviaStatus> {
    let desc = metal::TextureDescriptor::new();
    desc.set_texture_type(metal::MTLTextureType::D2);
    desc.set_pixel_format(mtl_fmt);
    desc.set_width(u64::from(width));
    desc.set_height(u64::from(height));
    desc.set_usage(metal::MTLTextureUsage::ShaderRead);
    desc.set_storage_mode(metal::MTLStorageMode::Shared);

    let mut raw_mtl_tex: *mut c_void = std::ptr::null_mut();
    // SAFETY: `device.as_hal::<Metal>` borrows the live `MTLDevice`. Objective-C
    // `newTextureWithDescriptor:iosurface:plane:` returns an owned (+1) `id<MTLTexture>` or null.
    unsafe {
        let sel = sel_registerName(c"newTextureWithDescriptor:iosurface:plane:".as_ptr());
        let send: unsafe extern "C" fn(
            *mut c_void,
            *mut c_void,
            *mut c_void,
            *const c_void,
            usize,
        ) -> *mut c_void = std::mem::transmute(objc_msgSend as *const c_void);
        device.as_hal::<wgpu_hal::api::Metal, _, _>(|hal_dev| {
            if let Some(dev) = hal_dev {
                let raw_dev: *mut c_void = dev.raw_device().lock().as_ptr().cast();
                let raw_desc: *mut c_void = desc.as_ptr().cast();
                raw_mtl_tex = send(raw_dev, sel, raw_desc, iosurface, 0);
            }
        });
    }

    if raw_mtl_tex.is_null() {
        return Err(RaviaStatus::RenderFailed);
    }

    // SAFETY: `raw_mtl_tex` is a non-null +1 owned `id<MTLTexture>` returned by `newTexture...`;
    // `metal::Texture::from_ptr` adopts that +1 ref without double-retaining.
    Ok(unsafe {
        let owned_mtl = metal::Texture::from_ptr(raw_mtl_tex.cast());
        let hal_tex = wgpu_hal::metal::Device::texture_from_raw(
            owned_mtl,
            wgpu_fmt,
            metal::MTLTextureType::D2,
            1,
            1,
            wgpu_hal::CopyExtent {
                width,
                height,
                depth: 1,
            },
        );
        device.create_texture_from_hal::<wgpu_hal::api::Metal>(
            hal_tex,
            &wgpu::TextureDescriptor {
                label: Some("ravia_viewport_metal_iosurface"),
                size: wgpu::Extent3d {
                    width,
                    height,
                    depth_or_array_layers: 1,
                },
                mip_level_count: 1,
                sample_count: 1,
                dimension: wgpu::TextureDimension::D2,
                format: wgpu_fmt,
                usage: wgpu::TextureUsages::TEXTURE_BINDING,
                view_formats: &[],
            },
        )
    })
}
