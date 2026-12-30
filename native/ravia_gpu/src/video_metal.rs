//! Apple zero-copy `CVPixelBuffer` (`NV12` / `P010`) -> `wgpu_hal::api::Metal` importer.
//!
//! Wraps `CVMetalTextureCache` with `CoreVideo` attachment auto-detection and GPU retirement.

#![cfg(target_vendor = "apple")]

use std::ffi::c_void;
use std::ptr;

use core_foundation_sys::base::{
    kCFAllocatorDefault, CFAllocatorRef, CFEqual, CFRelease, CFTypeRef,
};
use foreign_types::ForeignTypeRef;

use ravia_frame::abi::RaviaStatus;
use ravia_frame::abi_video::{
    RaviaVideoFrameMeta, VIDEO_COLOR_RANGE_AUTO, VIDEO_COLOR_RANGE_FULL, VIDEO_COLOR_RANGE_LIMITED,
    VIDEO_COLOR_SPACE_AUTO, VIDEO_COLOR_SPACE_BT2020, VIDEO_COLOR_SPACE_BT601,
    VIDEO_COLOR_SPACE_BT709, VIDEO_PIXEL_FORMAT_NV12, VIDEO_PIXEL_FORMAT_P010, VIDEO_TRANSFER_AUTO,
    VIDEO_TRANSFER_HLG, VIDEO_TRANSFER_PQ_HDR10, VIDEO_TRANSFER_SDR,
};

type CFDictionaryRef = *const c_void;
type CFStringRef = *const c_void;
type CVReturn = i32;
type CVBufferRef = *const c_void;
type CVImageBufferRef = *const c_void;
type CVPixelBufferRef = *const c_void;
type CVMetalTextureCacheRef = *const c_void;
type CVMetalTextureRef = *const c_void;

const K_CV_RETURN_SUCCESS: CVReturn = 0;

/// `FourCC` `'420v'`: 8-bit bi-planar YCbCr 4:2:0 video (limited) range (`NV12`).
pub const K_CV_PIXEL_FORMAT_420V: u32 = 0x3432_3076;
/// `FourCC` `'420f'`: 8-bit bi-planar YCbCr 4:2:0 full range (`NV12`).
pub const K_CV_PIXEL_FORMAT_420F: u32 = 0x3432_3066;
/// `FourCC` `'x420'`: 10-bit bi-planar YCbCr 4:2:0 video (limited) range (`P010`).
pub const K_CV_PIXEL_FORMAT_X420: u32 = 0x7834_3230;
/// `FourCC` `'xf20'`: 10-bit bi-planar YCbCr 4:2:0 full range (`P010`).
pub const K_CV_PIXEL_FORMAT_XF20: u32 = 0x7866_3230;

const MTL_PIXEL_FORMAT_R8_UNORM: usize = 10;
const MTL_PIXEL_FORMAT_R16_UNORM: usize = 20;
const MTL_PIXEL_FORMAT_RG8_UNORM: usize = 30;
const MTL_PIXEL_FORMAT_RG16_UNORM: usize = 60;

const K_CV_ATTACHMENT_MODE_SHOULD_PROPAGATE: u32 = 1;

#[link(name = "CoreVideo", kind = "framework")]
extern "C" {
    static kCVImageBufferYCbCrMatrixKey: CFStringRef;
    static kCVImageBufferYCbCrMatrix_ITU_R_709_2: CFStringRef;
    static kCVImageBufferYCbCrMatrix_ITU_R_601_4: CFStringRef;
    static kCVImageBufferYCbCrMatrix_ITU_R_2020: CFStringRef;
    static kCVImageBufferTransferFunctionKey: CFStringRef;
    static kCVImageBufferTransferFunction_SMPTE_ST_2084_PQ: CFStringRef;
    static kCVImageBufferTransferFunction_ITU_R_2100_HLG: CFStringRef;

    fn CVBufferRetain(buffer: CVBufferRef) -> CVBufferRef;
    fn CVBufferRelease(buffer: CVBufferRef);
    fn CVBufferCopyAttachment(
        buffer: CVBufferRef,
        key: CFStringRef,
        attachment_mode: *mut u32,
    ) -> CFTypeRef;

    fn CVPixelBufferGetPixelFormatType(pixel_buffer: CVPixelBufferRef) -> u32;
    fn CVPixelBufferGetPlaneCount(pixel_buffer: CVPixelBufferRef) -> usize;
    fn CVPixelBufferGetWidth(pixel_buffer: CVPixelBufferRef) -> usize;
    fn CVPixelBufferGetHeight(pixel_buffer: CVPixelBufferRef) -> usize;
    fn CVPixelBufferGetWidthOfPlane(pixel_buffer: CVPixelBufferRef, plane_index: usize) -> usize;
    fn CVPixelBufferGetHeightOfPlane(pixel_buffer: CVPixelBufferRef, plane_index: usize) -> usize;

    fn CVMetalTextureCacheCreate(
        allocator: CFAllocatorRef,
        cache_attributes: CFDictionaryRef,
        metal_device: *mut c_void,
        texture_attributes: CFDictionaryRef,
        cache_out: *mut CVMetalTextureCacheRef,
    ) -> CVReturn;
    fn CVMetalTextureCacheCreateTextureFromImage(
        allocator: CFAllocatorRef,
        texture_cache: CVMetalTextureCacheRef,
        source_image: CVImageBufferRef,
        texture_attributes: CFDictionaryRef,
        pixel_format: usize,
        width: usize,
        height: usize,
        plane_index: usize,
        texture_out: *mut CVMetalTextureRef,
    ) -> CVReturn;
    fn CVMetalTextureCacheFlush(texture_cache: CVMetalTextureCacheRef, options: u64);
    fn CVMetalTextureGetTexture(image: CVMetalTextureRef) -> *mut c_void;
}

/// Owned CoreVideo/Metal resources kept alive until Metal finishes executing any submitted command
/// buffer referencing the imported `IOSurface` planes (`wgpu-hal 24.0.4` Metal has no drop callback).
pub struct MetalFrameBacking {
    pixel_buffer: CVPixelBufferRef,
    cv_tex_y: CVMetalTextureRef,
    cv_tex_uv: CVMetalTextureRef,
}

// SAFETY: CoreVideo `CVPixelBufferRef` and `CVMetalTextureRef` are atomic CF-refcounted objects
// that can be safely released from the `wgpu::Queue::on_submitted_work_done` completion thread.
unsafe impl Send for MetalFrameBacking {}

impl Drop for MetalFrameBacking {
    fn drop(&mut self) {
        // SAFETY: Each pointer is non-null and owned (+1 retained) by this `MetalFrameBacking`.
        unsafe {
            if !self.cv_tex_uv.is_null() {
                CFRelease(self.cv_tex_uv);
            }
            if !self.cv_tex_y.is_null() {
                CFRelease(self.cv_tex_y);
            }
            if !self.pixel_buffer.is_null() {
                CVBufferRelease(self.pixel_buffer);
            }
        }
    }
}

/// Result of importing an Apple `CVPixelBuffer` zero-copy into `wgpu`.
pub struct ImportedMetalYuvFrame {
    /// Wrapped `wgpu::Texture` for the Y plane (`R8Unorm` or `R16Unorm`).
    pub y_texture: wgpu::Texture,
    /// Wrapped `wgpu::Texture` for the interleaved UV plane (`Rg8Unorm` or `Rg16Unorm`).
    pub uv_texture: wgpu::Texture,
    /// Owned `CoreVideo` refs that must outlive GPU command execution.
    pub backing: MetalFrameBacking,
    /// Resolved frame metadata (dimensions, pixel format, color space/range/transfer).
    pub resolved_meta: RaviaVideoFrameMeta,
    /// Actual Metal texture dimensions for the Y plane (may equal or exceed coded dimensions).
    pub tex_width: u32,
    /// Actual Metal texture height for the Y plane.
    pub tex_height: u32,
    /// Estimated resident GPU footprint accounted against `MaxVideoBytes`.
    pub byte_size: u64,
}

/// Lazily initialized per-`SharedRenderer` `CVMetalTextureCacheRef`.
pub struct AppleMetalVideoCache {
    cache: CVMetalTextureCacheRef,
}

impl Default for AppleMetalVideoCache {
    fn default() -> Self {
        Self::new()
    }
}

impl AppleMetalVideoCache {
    /// Creates an empty, uninitialized cache handle (lazily initialized on first Apple import).
    #[must_use]
    pub const fn new() -> Self {
        Self { cache: ptr::null() }
    }

    /// Flushes unused cached `CVMetalTexture` entries back to `CoreVideo`.
    pub fn flush(&self) {
        if !self.cache.is_null() {
            // SAFETY: `self.cache` is a live `CVMetalTextureCacheRef` owned by `self`.
            unsafe {
                CVMetalTextureCacheFlush(self.cache, 0);
            }
        }
    }

    fn ensure_initialized(
        &mut self,
        device: &wgpu::Device,
    ) -> Result<CVMetalTextureCacheRef, RaviaStatus> {
        if !self.cache.is_null() {
            return Ok(self.cache);
        }

        let mut cache_out: CVMetalTextureCacheRef = ptr::null();
        let mut status: CVReturn = -1;
        // SAFETY: `as_hal::<Metal>` borrows the underlying `MTLDevice` for the closure duration;
        // `CVMetalTextureCacheCreate` retains the `MTLDevice` internally.
        unsafe {
            device.as_hal::<wgpu_hal::api::Metal, _, _>(|hal_dev| {
                if let Some(dev) = hal_dev {
                    let raw_mtl_dev: *mut c_void = dev.raw_device().lock().as_ptr().cast();
                    status = CVMetalTextureCacheCreate(
                        kCFAllocatorDefault,
                        ptr::null(),
                        raw_mtl_dev,
                        ptr::null(),
                        &raw mut cache_out,
                    );
                }
            });
        }

        if status != K_CV_RETURN_SUCCESS || cache_out.is_null() {
            return Err(RaviaStatus::GpuInitFailed);
        }
        self.cache = cache_out;
        Ok(self.cache)
    }

    /// Imports a borrowed `CVPixelBufferRef` zero-copy into `wgpu` Y (`R8Unorm`/`R16Unorm`) and
    /// UV (`Rg8Unorm`/`Rg16Unorm`) textures.
    ///
    /// # Safety
    /// `pixel_buffer` must be a valid, live `CVPixelBufferRef` for the duration of this call.
    /// On success, this function calls `CVBufferRetain(pixel_buffer)`; the caller retains
    /// responsibility for releasing its own reference.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::NullPointer`], [`RaviaStatus::InvalidArgument`],
    /// [`RaviaStatus::UnsupportedFormat`], or [`RaviaStatus::GpuInitFailed`].
    #[allow(clippy::too_many_lines)]
    pub unsafe fn import_pixel_buffer(
        &mut self,
        device: &wgpu::Device,
        pixel_buffer: *const c_void,
        override_meta: Option<RaviaVideoFrameMeta>,
        supports_16bit_norm: bool,
    ) -> Result<ImportedMetalYuvFrame, RaviaStatus> {
        if pixel_buffer.is_null() {
            return Err(RaviaStatus::NullPointer);
        }

        // SAFETY: Caller guarantees `pixel_buffer` is a valid `CVPixelBufferRef`.
        let fourcc = unsafe { CVPixelBufferGetPixelFormatType(pixel_buffer) };
        let (pixel_format, detected_range, mtl_y_fmt, mtl_uv_fmt, wgpu_y_fmt, wgpu_uv_fmt, bpc) =
            match fourcc {
                K_CV_PIXEL_FORMAT_420V => (
                    VIDEO_PIXEL_FORMAT_NV12,
                    VIDEO_COLOR_RANGE_LIMITED,
                    MTL_PIXEL_FORMAT_R8_UNORM,
                    MTL_PIXEL_FORMAT_RG8_UNORM,
                    wgpu::TextureFormat::R8Unorm,
                    wgpu::TextureFormat::Rg8Unorm,
                    1_u64,
                ),
                K_CV_PIXEL_FORMAT_420F => (
                    VIDEO_PIXEL_FORMAT_NV12,
                    VIDEO_COLOR_RANGE_FULL,
                    MTL_PIXEL_FORMAT_R8_UNORM,
                    MTL_PIXEL_FORMAT_RG8_UNORM,
                    wgpu::TextureFormat::R8Unorm,
                    wgpu::TextureFormat::Rg8Unorm,
                    1_u64,
                ),
                K_CV_PIXEL_FORMAT_X420 => (
                    VIDEO_PIXEL_FORMAT_P010,
                    VIDEO_COLOR_RANGE_LIMITED,
                    MTL_PIXEL_FORMAT_R16_UNORM,
                    MTL_PIXEL_FORMAT_RG16_UNORM,
                    wgpu::TextureFormat::R16Unorm,
                    wgpu::TextureFormat::Rg16Unorm,
                    2_u64,
                ),
                K_CV_PIXEL_FORMAT_XF20 => (
                    VIDEO_PIXEL_FORMAT_P010,
                    VIDEO_COLOR_RANGE_FULL,
                    MTL_PIXEL_FORMAT_R16_UNORM,
                    MTL_PIXEL_FORMAT_RG16_UNORM,
                    wgpu::TextureFormat::R16Unorm,
                    wgpu::TextureFormat::Rg16Unorm,
                    2_u64,
                ),
                _ => return Err(RaviaStatus::UnsupportedFormat),
            };

        if pixel_format == VIDEO_PIXEL_FORMAT_P010 && !supports_16bit_norm {
            return Err(RaviaStatus::UnsupportedFormat);
        }

        // SAFETY: Validated non-null `CVPixelBufferRef`.
        let plane_count = unsafe { CVPixelBufferGetPlaneCount(pixel_buffer) };
        if plane_count < 2 {
            return Err(RaviaStatus::UnsupportedFormat);
        }

        // SAFETY: Validated bi-planar `CVPixelBufferRef`.
        let coded_w = unsafe { CVPixelBufferGetWidth(pixel_buffer) };
        let coded_h = unsafe { CVPixelBufferGetHeight(pixel_buffer) };
        let y_w = unsafe { CVPixelBufferGetWidthOfPlane(pixel_buffer, 0) };
        let y_h = unsafe { CVPixelBufferGetHeightOfPlane(pixel_buffer, 0) };
        let uv_w = unsafe { CVPixelBufferGetWidthOfPlane(pixel_buffer, 1) };
        let uv_h = unsafe { CVPixelBufferGetHeightOfPlane(pixel_buffer, 1) };
        if coded_w == 0 || coded_h == 0 || y_w == 0 || y_h == 0 || uv_w == 0 || uv_h == 0 {
            return Err(RaviaStatus::InvalidArgument);
        }

        let cache = self.ensure_initialized(device)?;

        let mut cv_tex_y: CVMetalTextureRef = ptr::null();
        // SAFETY: `cache` and `pixel_buffer` are valid live CoreVideo handles.
        let rc_y = unsafe {
            CVMetalTextureCacheCreateTextureFromImage(
                kCFAllocatorDefault,
                cache,
                pixel_buffer,
                ptr::null(),
                mtl_y_fmt,
                y_w,
                y_h,
                0,
                &raw mut cv_tex_y,
            )
        };
        if rc_y != K_CV_RETURN_SUCCESS || cv_tex_y.is_null() {
            return Err(RaviaStatus::RenderFailed);
        }

        let mut cv_tex_uv: CVMetalTextureRef = ptr::null();
        // SAFETY: `cache` and `pixel_buffer` are valid live CoreVideo handles.
        let rc_uv = unsafe {
            CVMetalTextureCacheCreateTextureFromImage(
                kCFAllocatorDefault,
                cache,
                pixel_buffer,
                ptr::null(),
                mtl_uv_fmt,
                uv_w,
                uv_h,
                1,
                &raw mut cv_tex_uv,
            )
        };
        if rc_uv != K_CV_RETURN_SUCCESS || cv_tex_uv.is_null() {
            // SAFETY: `cv_tex_y` was successfully created above and must be released on failure.
            unsafe { CFRelease(cv_tex_y) };
            return Err(RaviaStatus::RenderFailed);
        }

        // SAFETY: Both `CVMetalTextureRef`s are non-null and valid.
        let mtl_y_ptr = unsafe { CVMetalTextureGetTexture(cv_tex_y) };
        let mtl_uv_ptr = unsafe { CVMetalTextureGetTexture(cv_tex_uv) };
        if mtl_y_ptr.is_null() || mtl_uv_ptr.is_null() {
            // SAFETY: Release both CoreVideo textures before returning error.
            unsafe {
                CFRelease(cv_tex_uv);
                CFRelease(cv_tex_y);
            }
            return Err(RaviaStatus::RenderFailed);
        }

        // Retain the `CVPixelBufferRef` so our `MetalFrameBacking` owns a +1 ref independent of caller.
        // SAFETY: `pixel_buffer` is a valid `CVPixelBufferRef`.
        let retained_pb = unsafe { CVBufferRetain(pixel_buffer) };
        let backing = MetalFrameBacking {
            pixel_buffer: retained_pb,
            cv_tex_y,
            cv_tex_uv,
        };

        // SAFETY: `mtl_y_ptr` and `mtl_uv_ptr` are valid `id<MTLTexture>` pointers; `to_owned()`
        // retains them (+1) so `wgpu_hal::metal::Texture` owns its own Objective-C reference.
        let y_texture = unsafe {
            let owned_mtl = metal::TextureRef::from_ptr(mtl_y_ptr.cast()).to_owned();
            let hal_tex = wgpu_hal::metal::Device::texture_from_raw(
                owned_mtl,
                wgpu_y_fmt,
                metal::MTLTextureType::D2,
                1,
                1,
                wgpu_hal::CopyExtent {
                    width: y_w as u32,
                    height: y_h as u32,
                    depth: 1,
                },
            );
            device.create_texture_from_hal::<wgpu_hal::api::Metal>(
                hal_tex,
                &wgpu::TextureDescriptor {
                    label: Some("ravia_video_metal_y"),
                    size: wgpu::Extent3d {
                        width: y_w as u32,
                        height: y_h as u32,
                        depth_or_array_layers: 1,
                    },
                    mip_level_count: 1,
                    sample_count: 1,
                    dimension: wgpu::TextureDimension::D2,
                    format: wgpu_y_fmt,
                    usage: wgpu::TextureUsages::TEXTURE_BINDING,
                    view_formats: &[],
                },
            )
        };

        // SAFETY: Same ownership/lifetime guarantee as `y_texture` above.
        let uv_texture = unsafe {
            let owned_mtl = metal::TextureRef::from_ptr(mtl_uv_ptr.cast()).to_owned();
            let hal_tex = wgpu_hal::metal::Device::texture_from_raw(
                owned_mtl,
                wgpu_uv_fmt,
                metal::MTLTextureType::D2,
                1,
                1,
                wgpu_hal::CopyExtent {
                    width: uv_w as u32,
                    height: uv_h as u32,
                    depth: 1,
                },
            );
            device.create_texture_from_hal::<wgpu_hal::api::Metal>(
                hal_tex,
                &wgpu::TextureDescriptor {
                    label: Some("ravia_video_metal_uv"),
                    size: wgpu::Extent3d {
                        width: uv_w as u32,
                        height: uv_h as u32,
                        depth_or_array_layers: 1,
                    },
                    mip_level_count: 1,
                    sample_count: 1,
                    dimension: wgpu::TextureDimension::D2,
                    format: wgpu_uv_fmt,
                    usage: wgpu::TextureUsages::TEXTURE_BINDING,
                    view_formats: &[],
                },
            )
        };

        // SAFETY: `pixel_buffer` is a validated non-null `CVPixelBufferRef` borrowed for the duration of this call.
        let (detected_cs, detected_tf) =
            unsafe { detect_corevideo_color_metadata(pixel_buffer, coded_h as u32) };
        let ov = override_meta.unwrap_or_default();
        let resolved_meta = RaviaVideoFrameMeta {
            width: if ov.width > 0 && (ov.width as usize) <= y_w {
                ov.width
            } else {
                coded_w as u32
            },
            height: if ov.height > 0 && (ov.height as usize) <= y_h {
                ov.height
            } else {
                coded_h as u32
            },
            pixel_format,
            color_space: if ov.color_space == VIDEO_COLOR_SPACE_AUTO {
                detected_cs
            } else {
                ov.color_space
            },
            color_range: if ov.color_range == VIDEO_COLOR_RANGE_AUTO {
                detected_range
            } else {
                ov.color_range
            },
            transfer_fn: if ov.transfer_fn == VIDEO_TRANSFER_AUTO {
                detected_tf
            } else {
                ov.transfer_fn
            },
            flags: ov.flags,
            reserved: 0,
        };

        let y_bytes = (y_w as u64) * (y_h as u64) * bpc;
        let uv_bytes = (uv_w as u64) * (uv_h as u64) * (2 * bpc);

        Ok(ImportedMetalYuvFrame {
            y_texture,
            uv_texture,
            backing,
            resolved_meta,
            tex_width: y_w as u32,
            tex_height: y_h as u32,
            byte_size: y_bytes.saturating_add(uv_bytes),
        })
    }
}

impl Drop for AppleMetalVideoCache {
    fn drop(&mut self) {
        if !self.cache.is_null() {
            // SAFETY: `self.cache` is owned (+1) by `self`.
            unsafe {
                CVMetalTextureCacheFlush(self.cache, 0);
                CFRelease(self.cache);
            }
            self.cache = ptr::null();
        }
    }
}

unsafe fn detect_corevideo_color_metadata(
    pixel_buffer: CVPixelBufferRef,
    height: u32,
) -> (u32, u32) {
    let mut mode = K_CV_ATTACHMENT_MODE_SHOULD_PROPAGATE;
    // SAFETY: Valid `CVPixelBufferRef`; `CVBufferCopyAttachment` returns an owned +1 CF object if non-null.
    let matrix_ref = unsafe {
        CVBufferCopyAttachment(pixel_buffer, kCVImageBufferYCbCrMatrixKey, &raw mut mode)
    };
    let color_space = if matrix_ref.is_null() {
        if height >= 720 {
            VIDEO_COLOR_SPACE_BT709
        } else {
            VIDEO_COLOR_SPACE_BT601
        }
    } else {
        // SAFETY: `matrix_ref` is non-null (checked above) and each `kCVImageBufferYCbCrMatrix_*` constant is a valid CFStringRef.
        let cs = unsafe {
            if CFEqual(matrix_ref, kCVImageBufferYCbCrMatrix_ITU_R_2020) != 0 {
                VIDEO_COLOR_SPACE_BT2020
            } else if CFEqual(matrix_ref, kCVImageBufferYCbCrMatrix_ITU_R_601_4) != 0 {
                VIDEO_COLOR_SPACE_BT601
            } else if CFEqual(matrix_ref, kCVImageBufferYCbCrMatrix_ITU_R_709_2) != 0
                || height >= 720
            {
                VIDEO_COLOR_SPACE_BT709
            } else {
                VIDEO_COLOR_SPACE_BT601
            }
        };
        // SAFETY: `matrix_ref` was returned by `CVBufferCopyAttachment` (+1).
        unsafe { CFRelease(matrix_ref) };
        cs
    };

    // SAFETY: Valid `CVPixelBufferRef`.
    let transfer_ref = unsafe {
        CVBufferCopyAttachment(
            pixel_buffer,
            kCVImageBufferTransferFunctionKey,
            &raw mut mode,
        )
    };
    let transfer_fn = if transfer_ref.is_null() {
        VIDEO_TRANSFER_SDR
    } else {
        // SAFETY: `transfer_ref` is non-null (checked above) and each `kCVImageBufferTransferFunction_*` constant is a valid CFStringRef.
        let tf = unsafe {
            if CFEqual(
                transfer_ref,
                kCVImageBufferTransferFunction_SMPTE_ST_2084_PQ,
            ) != 0
            {
                VIDEO_TRANSFER_PQ_HDR10
            } else if CFEqual(transfer_ref, kCVImageBufferTransferFunction_ITU_R_2100_HLG) != 0 {
                VIDEO_TRANSFER_HLG
            } else {
                VIDEO_TRANSFER_SDR
            }
        };
        // SAFETY: `transfer_ref` was returned by `CVBufferCopyAttachment` (+1).
        unsafe { CFRelease(transfer_ref) };
        tf
    };

    (color_space, transfer_fn)
}
