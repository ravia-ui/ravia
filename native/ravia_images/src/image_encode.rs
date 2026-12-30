//! Native unmanaged PNG (`png`) and JPEG (`jpeg-encoder`) encoders for `RaviaOffscreenRenderer`.
//!
//! Produces heap-owned unmanaged byte buffers ([`RaviaEncodedBytes`]) that C# streams straight to
//! disk or `Stream` via `ReadOnlySpan<byte>` without ever allocating a managed LOH `byte[]`.

use crate::image_decode::validate_image_dimensions;
use ravia_frame::abi::RaviaStatus;

/// Unmanaged byte buffer returned by `ravia_encode_png` or `ravia_encode_jpeg`
/// and freed via `ravia_encoded_bytes_free` in the engine façade.
#[repr(C)]
#[derive(Copy, Clone, Debug)]
pub struct RaviaEncodedBytes {
    /// Pointer to `len` encoded bytes. Never dereference it when `len` is zero.
    pub ptr: *mut u8,
    /// Number of valid encoded bytes.
    pub len: usize,
    /// Allocated Rust `Vec<u8>` capacity required to safely free the buffer.
    pub capacity: usize,
}

// Sequential byte*, nuint, nuint in Ravia.Gpu/NativeMethods.M5a2.cs.
const _: () = {
    use std::mem::{align_of, offset_of, size_of};
    let word = size_of::<usize>();
    assert!(size_of::<RaviaEncodedBytes>() == 3 * word);
    assert!(align_of::<RaviaEncodedBytes>() == align_of::<usize>());
    assert!(offset_of!(RaviaEncodedBytes, ptr) == 0);
    assert!(offset_of!(RaviaEncodedBytes, len) == word);
    assert!(offset_of!(RaviaEncodedBytes, capacity) == 2 * word);
};

impl RaviaEncodedBytes {
    /// Converts a Rust `Vec<u8>` into an owned C-ABI [`RaviaEncodedBytes`] descriptor.
    #[must_use]
    pub const fn from_vec(mut bytes: Vec<u8>) -> Self {
        let ptr = bytes.as_mut_ptr();
        let len = bytes.len();
        let capacity = bytes.capacity();
        std::mem::forget(bytes);
        Self { ptr, len, capacity }
    }

    /// Frees an unmanaged [`RaviaEncodedBytes`] buffer previously created by [`Self::from_vec`].
    ///
    /// # Safety
    /// `bytes` must have been produced by [`Self::from_vec`] (or be all-zero/null) and freed at
    /// most once.
    pub unsafe fn free(bytes: Self) {
        if !bytes.ptr.is_null() && bytes.capacity > 0 {
            // SAFETY: Caller returns the unchanged pointer, length and capacity from `from_vec` exactly once.
            unsafe {
                drop(Vec::from_raw_parts(bytes.ptr, bytes.len, bytes.capacity));
            }
        }
    }
}

/// Encodes straight-alpha `RGBA8` pixels into PNG bytes.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidArgument`], [`RaviaStatus::ImageTooLarge`], or
/// [`RaviaStatus::RenderFailed`].
pub fn encode_png_rgba8(rgba: &[u8], width: u32, height: u32) -> Result<Vec<u8>, RaviaStatus> {
    let expected = validate_image_dimensions(width, height)?;
    if rgba.len() != expected {
        return Err(RaviaStatus::InvalidArgument);
    }

    let mut out = Vec::with_capacity((expected / 4).max(1024));
    {
        let mut encoder = png::Encoder::new(&mut out, width, height);
        encoder.set_color(png::ColorType::Rgba);
        encoder.set_depth(png::BitDepth::Eight);
        encoder.set_compression(png::Compression::Fast);
        let mut writer = encoder
            .write_header()
            .map_err(|_| RaviaStatus::RenderFailed)?;
        writer
            .write_image_data(rgba)
            .map_err(|_| RaviaStatus::RenderFailed)?;
    }
    Ok(out)
}

/// Encodes straight-alpha `RGBA8` pixels into baseline JPEG bytes at `quality` (`1..=100`),
/// compositing semi-transparent pixels cleanly over an opaque white backdrop.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidArgument`], [`RaviaStatus::ImageTooLarge`], or
/// [`RaviaStatus::RenderFailed`].
pub fn encode_jpeg_rgba8(
    rgba: &[u8],
    width: u32,
    height: u32,
    quality: u8,
) -> Result<Vec<u8>, RaviaStatus> {
    if quality == 0 || quality > 100 {
        return Err(RaviaStatus::InvalidArgument);
    }
    let expected = validate_image_dimensions(width, height)?;
    if rgba.len() != expected {
        return Err(RaviaStatus::InvalidArgument);
    }
    let width_u16 = u16::try_from(width).map_err(|_| RaviaStatus::ImageTooLarge)?;
    let height_u16 = u16::try_from(height).map_err(|_| RaviaStatus::ImageTooLarge)?;

    let pixel_count = (width as usize) * (height as usize);
    let mut rgb = vec![255_u8; pixel_count * 3];
    for (src, dst) in rgba.chunks_exact(4).zip(rgb.chunks_exact_mut(3)) {
        let a = u32::from(src[3]);
        if a == 255 {
            dst[0] = src[0];
            dst[1] = src[1];
            dst[2] = src[2];
        } else if a > 0 {
            let inv_a = 255 - a;
            dst[0] = ((u32::from(src[0]) * a + 255 * inv_a + 127) / 255) as u8;
            dst[1] = ((u32::from(src[1]) * a + 255 * inv_a + 127) / 255) as u8;
            dst[2] = ((u32::from(src[2]) * a + 255 * inv_a + 127) / 255) as u8;
        }
    }

    let mut out = Vec::with_capacity((expected / 8).max(1024));
    let encoder = jpeg_encoder::Encoder::new(&mut out, quality);
    encoder
        .encode(&rgb, width_u16, height_u16, jpeg_encoder::ColorType::Rgb)
        .map_err(|_| RaviaStatus::RenderFailed)?;
    Ok(out)
}
