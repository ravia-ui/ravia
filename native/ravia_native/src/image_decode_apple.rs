//! Apple `CGImageSource` subsampled thumbnail fast-path (macOS / iOS).
//!
//! Uses `ImageIO` + `CoreGraphics` to subsample large JPEGs/PNGs/HEICs during decode with EXIF
//! orientation applied, keeping `CFDataCreateWithBytesNoCopy` strictly scoped before returning.

#![cfg(target_vendor = "apple")]

use std::ffi::c_void;

use crate::abi::RaviaStatus;
use crate::image_decode::{
    compute_subsampled_size_fit, downsample_rgba8_box, validate_image_dimensions, RaviaDecodedImage,
};

type CFTypeRef = *const c_void;
type CFAllocatorRef = *const c_void;
type CFDataRef = *const c_void;
type CFDictionaryRef = *const c_void;
type CFStringRef = *const c_void;
type CFNumberRef = *const c_void;
type CFBooleanRef = *const c_void;
type CGImageSourceRef = *const c_void;
type CGImageRef = *const c_void;
type CGColorSpaceRef = *const c_void;
type CGContextRef = *const c_void;

const K_CF_NUMBER_SINT32_TYPE: isize = 3;
const K_CG_IMAGE_ALPHA_PREMULTIPLIED_LAST: u32 = 1;
const K_CG_IMAGE_ALPHA_NONE_SKIP_LAST: u32 = 5;
const K_CG_IMAGE_ALPHA_NONE: u32 = 0;
const K_CG_IMAGE_ALPHA_NONE_SKIP_FIRST: u32 = 6;
const K_CG_BITMAP_BYTE_ORDER_32_BIG: u32 = 4 << 12;

#[repr(C)]
#[derive(Copy, Clone)]
struct CGPoint {
    x: f64,
    y: f64,
}

#[repr(C)]
#[derive(Copy, Clone)]
struct CGSize {
    width: f64,
    height: f64,
}

#[repr(C)]
#[derive(Copy, Clone)]
struct CGRect {
    origin: CGPoint,
    size: CGSize,
}

extern "C" {
    static kCFAllocatorDefault: CFAllocatorRef;
    static kCFAllocatorNull: CFAllocatorRef;
    static kCFBooleanTrue: CFBooleanRef;
    static kCFTypeDictionaryKeyCallBacks: c_void;
    static kCFTypeDictionaryValueCallBacks: c_void;

    static kCGImagePropertyPixelWidth: CFStringRef;
    static kCGImagePropertyPixelHeight: CFStringRef;
    static kCGImagePropertyOrientation: CFStringRef;
    static kCGImageSourceCreateThumbnailFromImageAlways: CFStringRef;
    static kCGImageSourceCreateThumbnailWithTransform: CFStringRef;
    static kCGImageSourceThumbnailMaxPixelSize: CFStringRef;
    static kCGImageSourceShouldCacheImmediately: CFStringRef;

    static kCGColorSpaceSRGB: CFStringRef;

    fn CFRelease(cf: CFTypeRef);
    fn CFDataCreateWithBytesNoCopy(
        allocator: CFAllocatorRef,
        bytes: *const u8,
        length: isize,
        bytes_deallocator: CFAllocatorRef,
    ) -> CFDataRef;
    fn CFNumberCreate(
        allocator: CFAllocatorRef,
        the_type: isize,
        value_ptr: *const c_void,
    ) -> CFNumberRef;
    fn CFNumberGetValue(number: CFNumberRef, the_type: isize, value_ptr: *mut c_void) -> bool;
    fn CFDictionaryCreate(
        allocator: CFAllocatorRef,
        keys: *const *const c_void,
        values: *const *const c_void,
        num_values: isize,
        key_callbacks: *const c_void,
        value_callbacks: *const c_void,
    ) -> CFDictionaryRef;
    fn CFDictionaryGetValue(dict: CFDictionaryRef, key: *const c_void) -> *const c_void;

    fn CGImageSourceCreateWithData(data: CFDataRef, options: CFDictionaryRef) -> CGImageSourceRef;
    fn CGImageSourceCopyPropertiesAtIndex(
        isrc: CGImageSourceRef,
        index: usize,
        options: CFDictionaryRef,
    ) -> CFDictionaryRef;
    fn CGImageSourceCreateThumbnailAtIndex(
        isrc: CGImageSourceRef,
        index: usize,
        options: CFDictionaryRef,
    ) -> CGImageRef;

    fn CGImageGetWidth(image: CGImageRef) -> usize;
    fn CGImageGetHeight(image: CGImageRef) -> usize;
    fn CGImageGetAlphaInfo(image: CGImageRef) -> u32;

    fn CGColorSpaceCreateWithName(name: CFStringRef) -> CGColorSpaceRef;
    fn CGBitmapContextCreate(
        data: *mut c_void,
        width: usize,
        height: usize,
        bits_per_component: usize,
        bytes_per_row: usize,
        space: CGColorSpaceRef,
        bitmap_info: u32,
    ) -> CGContextRef;
    fn CGContextSetBlendMode(ctx: CGContextRef, mode: i32);
    fn CGContextDrawImage(ctx: CGContextRef, rect: CGRect, image: CGImageRef);
}

const K_CG_BLEND_MODE_COPY: i32 = 17;

/// RAII wrapper guaranteeing deterministic `CFRelease` on every return path.
struct CfGuard(CFTypeRef);

impl CfGuard {
    const fn new(ptr: CFTypeRef) -> Option<Self> {
        if ptr.is_null() {
            None
        } else {
            Some(Self(ptr))
        }
    }

    const fn as_ptr(&self) -> CFTypeRef {
        self.0
    }
}

impl Drop for CfGuard {
    fn drop(&mut self) {
        if !self.0.is_null() {
            // SAFETY: `self.0` is an owned non-null CoreFoundation object retained via a Create/Copy call.
            unsafe {
                CFRelease(self.0);
            }
        }
    }
}

fn dict_get_i32(dict: CFDictionaryRef, key: CFStringRef) -> Option<i32> {
    // SAFETY: `dict` and `key` are valid non-null CF references.
    let raw = unsafe { CFDictionaryGetValue(dict, key) };
    if raw.is_null() {
        return None;
    }
    let mut val = 0_i32;
    // SAFETY: `raw` is a `CFNumberRef` property from `CGImageSourceCopyPropertiesAtIndex`.
    let ok = unsafe { CFNumberGetValue(raw, K_CF_NUMBER_SINT32_TYPE, (&raw mut val).cast()) };
    ok.then_some(val)
}

/// Decodes compressed bytes using Apple's `CGImageSource` subsampled thumbnail pipeline,
/// applying EXIF orientation and un-premultiplying into straight-alpha `RGBA8`.
///
/// All CoreFoundation objects (including the zero-copy `CFData`) are released before this
/// function returns so no handle can outlive `encoded`.
///
/// # Errors
/// Returns [`RaviaStatus::ImageDecodeFailed`] or [`RaviaStatus::ImageTooLarge`].
pub fn decode_apple(encoded: &[u8], max_target_px: u32) -> Result<RaviaDecodedImage, RaviaStatus> {
    decode_apple_fit(encoded, 0, 0, max_target_px)
}

/// Decodes compressed image bytes via Apple `CGImageSource` with optional pixel ceilings.
///
/// Enforces `(max_width_px, max_height_px, max_edge_px)` with exact post-decode box-downsample
/// clamping if `ImageIO` rounds 1 px above a ceiling.
///
/// # Errors
/// Returns [`RaviaStatus::ImageDecodeFailed`] or [`RaviaStatus::ImageTooLarge`].
pub fn decode_apple_fit(
    encoded: &[u8],
    max_width_px: u32,
    max_height_px: u32,
    max_edge_px: u32,
) -> Result<RaviaDecodedImage, RaviaStatus> {
    let encoded_len = isize::try_from(encoded.len()).map_err(|_| RaviaStatus::ImageTooLarge)?;

    // SAFETY: `encoded` stays borrowed for the entire duration of `decode_apple_fit`; `_cf_data`
    // and every derived `CGImageSource`/`CGImage` are dropped via RAII before returning.
    let cf_data = CfGuard::new(unsafe {
        CFDataCreateWithBytesNoCopy(
            kCFAllocatorDefault,
            encoded.as_ptr(),
            encoded_len,
            kCFAllocatorNull,
        )
    })
    .ok_or(RaviaStatus::ImageDecodeFailed)?;

    // SAFETY: `cf_data` is a valid retained `CFDataRef`.
    let source =
        CfGuard::new(unsafe { CGImageSourceCreateWithData(cf_data.as_ptr(), std::ptr::null()) })
            .ok_or(RaviaStatus::ImageDecodeFailed)?;

    // SAFETY: `source` is a valid `CGImageSourceRef`.
    let props = CfGuard::new(unsafe {
        CGImageSourceCopyPropertiesAtIndex(source.as_ptr(), 0, std::ptr::null())
    })
    .ok_or(RaviaStatus::ImageDecodeFailed)?;

    // SAFETY: Reading standard ImageIO property keys from `props`.
    let (raw_w, raw_h, orientation) = unsafe {
        let w = dict_get_i32(props.as_ptr(), kCGImagePropertyPixelWidth).unwrap_or(0);
        let h = dict_get_i32(props.as_ptr(), kCGImagePropertyPixelHeight).unwrap_or(0);
        let o = dict_get_i32(props.as_ptr(), kCGImagePropertyOrientation).unwrap_or(1);
        (w, h, o)
    };
    if raw_w <= 0 || raw_h <= 0 {
        return Err(RaviaStatus::ImageDecodeFailed);
    }

    // EXIF orientations 5..=8 transpose width and height when `WithTransform = true`.
    let (natural_w, natural_h) = if (5..=8).contains(&orientation) {
        (raw_h as u32, raw_w as u32)
    } else {
        (raw_w as u32, raw_h as u32)
    };
    let _ = validate_image_dimensions(natural_w, natural_h)?;

    let (target_w, target_h) = compute_subsampled_size_fit(
        natural_w,
        natural_h,
        max_width_px,
        max_height_px,
        max_edge_px,
    );
    let max_thumb_px =
        i32::try_from(target_w.max(target_h)).map_err(|_| RaviaStatus::ImageTooLarge)?;

    // SAFETY: Creating CFNumber + CFDictionary for `CGImageSourceCreateThumbnailAtIndex`.
    let max_px_num = CfGuard::new(unsafe {
        CFNumberCreate(
            kCFAllocatorDefault,
            K_CF_NUMBER_SINT32_TYPE,
            (&raw const max_thumb_px).cast(),
        )
    })
    .ok_or(RaviaStatus::ImageDecodeFailed)?;

    // SAFETY: Standard ImageIO extern keys and retained values live across `CFDictionaryCreate`.
    let options = CfGuard::new(unsafe {
        let keys = [
            kCGImageSourceCreateThumbnailFromImageAlways,
            kCGImageSourceCreateThumbnailWithTransform,
            kCGImageSourceThumbnailMaxPixelSize,
            kCGImageSourceShouldCacheImmediately,
        ];
        let values = [
            kCFBooleanTrue,
            kCFBooleanTrue,
            max_px_num.as_ptr(),
            kCFBooleanTrue,
        ];
        CFDictionaryCreate(
            kCFAllocatorDefault,
            keys.as_ptr(),
            values.as_ptr(),
            keys.len().cast_signed(),
            &raw const kCFTypeDictionaryKeyCallBacks,
            &raw const kCFTypeDictionaryValueCallBacks,
        )
    })
    .ok_or(RaviaStatus::ImageDecodeFailed)?;

    // SAFETY: `source` and `options` are valid retained CoreFoundation objects.
    let cg_image = CfGuard::new(unsafe {
        CGImageSourceCreateThumbnailAtIndex(source.as_ptr(), 0, options.as_ptr())
    })
    .ok_or(RaviaStatus::ImageDecodeFailed)?;

    let (mut decoded_w, mut decoded_h, mut rgba) = render_cg_image_to_rgba(cg_image.as_ptr())?;

    // Explicitly drop all CF objects referencing `encoded` before returning.
    drop(cg_image);
    drop(options);
    drop(max_px_num);
    drop(props);
    drop(source);
    drop(cf_data);

    // Guard against ImageIO ±1px rounding overshoot past an explicit width/height/edge ceiling
    // without ever upscaling an axis that ImageIO rounded 1 px smaller.
    if decoded_w > target_w || decoded_h > target_h {
        let clamped_w = target_w.min(decoded_w);
        let clamped_h = target_h.min(decoded_h);
        rgba = downsample_rgba8_box(&rgba, decoded_w, decoded_h, clamped_w, clamped_h);
        decoded_w = clamped_w;
        decoded_h = clamped_h;
    }

    Ok(RaviaDecodedImage {
        natural_width: natural_w,
        natural_height: natural_h,
        decoded_width: decoded_w,
        decoded_height: decoded_h,
        rgba8: rgba,
    })
}

fn render_cg_image_to_rgba(cg_image: CGImageRef) -> Result<(u32, u32, Vec<u8>), RaviaStatus> {
    // SAFETY: `cg_image` is a valid non-null `CGImageRef`.
    let decoded_w = u32::try_from(unsafe { CGImageGetWidth(cg_image) })
        .map_err(|_| RaviaStatus::ImageTooLarge)?;
    // SAFETY: `cg_image` is a valid non-null `CGImageRef`.
    let decoded_h = u32::try_from(unsafe { CGImageGetHeight(cg_image) })
        .map_err(|_| RaviaStatus::ImageTooLarge)?;
    let byte_len = validate_image_dimensions(decoded_w, decoded_h)?;

    // SAFETY: `cg_image` is a valid non-null `CGImageRef`.
    let alpha_info = unsafe { CGImageGetAlphaInfo(cg_image) };
    let is_opaque = matches!(
        alpha_info,
        K_CG_IMAGE_ALPHA_NONE | K_CG_IMAGE_ALPHA_NONE_SKIP_LAST | K_CG_IMAGE_ALPHA_NONE_SKIP_FIRST
    );
    let bitmap_info = K_CG_BITMAP_BYTE_ORDER_32_BIG
        | if is_opaque {
            K_CG_IMAGE_ALPHA_NONE_SKIP_LAST
        } else {
            K_CG_IMAGE_ALPHA_PREMULTIPLIED_LAST
        };

    // SAFETY: Creating standard sRGB color space.
    let color_space = CfGuard::new(unsafe { CGColorSpaceCreateWithName(kCGColorSpaceSRGB) })
        .ok_or(RaviaStatus::ImageDecodeFailed)?;

    let mut rgba = vec![0_u8; byte_len];
    let bytes_per_row = (decoded_w as usize) * 4;

    // SAFETY: `rgba` has exact length `bytes_per_row * decoded_h` and stays alive while `cg_ctx` draws.
    let cg_ctx = CfGuard::new(unsafe {
        CGBitmapContextCreate(
            rgba.as_mut_ptr().cast(),
            decoded_w as usize,
            decoded_h as usize,
            8,
            bytes_per_row,
            color_space.as_ptr(),
            bitmap_info,
        )
    })
    .ok_or(RaviaStatus::ImageDecodeFailed)?;

    // SAFETY: `cg_ctx` and `cg_image` are valid; `CGContextDrawImage` renders synchronously into `rgba`.
    unsafe {
        CGContextSetBlendMode(cg_ctx.as_ptr(), K_CG_BLEND_MODE_COPY);
        CGContextDrawImage(
            cg_ctx.as_ptr(),
            CGRect {
                origin: CGPoint { x: 0.0, y: 0.0 },
                size: CGSize {
                    width: f64::from(decoded_w),
                    height: f64::from(decoded_h),
                },
            },
            cg_image,
        );
    }

    drop(cg_ctx);
    drop(color_space);

    if is_opaque {
        for px in rgba.chunks_exact_mut(4) {
            px[3] = 255;
        }
    } else {
        unpremultiply_rgba8_in_place(&mut rgba);
    }

    Ok((decoded_w, decoded_h, rgba))
}

fn unpremultiply_rgba8_in_place(rgba: &mut [u8]) {
    for px in rgba.chunks_exact_mut(4) {
        let a = u32::from(px[3]);
        if a > 0 && a < 255 {
            let half = a / 2;
            px[0] = ((u32::from(px[0]) * 255 + half) / a).min(255) as u8;
            px[1] = ((u32::from(px[1]) * 255 + half) / a).min(255) as u8;
            px[2] = ((u32::from(px[2]) * 255 + half) / a).min(255) as u8;
        }
    }
}
