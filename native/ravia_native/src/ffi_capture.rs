//! Panic-safe `extern "C"` FFI entrypoint (`ravia_surface_capture_rgba8`) for lazy on-demand
//! live swapchain screenshot capture (`Rgba8Unorm`) on the active `wgpu::Device`.

use std::panic::AssertUnwindSafe;

use crate::abi::{ffi_catch, RaviaRenderStats, RaviaStatus};
use crate::gpu::RaviaSurface;

#[inline]
fn is_non_null_aligned<T>(ptr: *const T) -> bool {
    !ptr.is_null() && ptr.is_aligned()
}

#[inline]
fn is_null_or_aligned<T>(ptr: *const T) -> bool {
    ptr.is_null() || ptr.is_aligned()
}

/// Captures the active cached scene on `surface` into tightly packed `Rgba8Unorm` bytes (`out_rgba`),
/// or queries the configured physical dimensions when `out_rgba` is null and `out_rgba_len == 0`.
///
/// # Safety
/// `surface` must be a valid non-null handle created by [`crate::ravia_surface_create`].
/// `out_width`, `out_height`, and `out_stats` must each be either null or valid aligned pointers.
/// When `out_rgba` is non-null, it must point to at least `out_rgba_len` writable bytes.
#[no_mangle]
pub unsafe extern "C" fn ravia_surface_capture_rgba8(
    surface: *mut RaviaSurface,
    out_rgba: *mut u8,
    out_rgba_len: u32,
    out_width: *mut u32,
    out_height: *mut u32,
    out_stats: *mut RaviaRenderStats,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if !is_non_null_aligned(surface.cast_const())
            || !is_null_or_aligned(out_width.cast_const())
            || !is_null_or_aligned(out_height.cast_const())
            || !is_null_or_aligned(out_stats.cast_const())
        {
            return Err(RaviaStatus::NullPointer);
        }
        if out_rgba.is_null() && out_rgba_len != 0 {
            return Err(RaviaStatus::NullPointer);
        }

        // SAFETY: `surface` verified non-null and aligned above; caller owns exclusive access.
        let surf = unsafe { &mut *surface };
        let dst_opt = if out_rgba.is_null() {
            None
        } else {
            // SAFETY: `out_rgba` is non-null and caller guarantees `out_rgba_len` writable bytes.
            Some(unsafe { std::slice::from_raw_parts_mut(out_rgba, out_rgba_len as usize) })
        };

        let (width, height, stats) = surf.capture_rgba8(dst_opt)?;
        if !out_width.is_null() {
            // SAFETY: `out_width` verified non-null and aligned.
            unsafe {
                *out_width = width;
            }
        }
        if !out_height.is_null() {
            // SAFETY: `out_height` verified non-null and aligned.
            unsafe {
                *out_height = height;
            }
        }
        if !out_stats.is_null() {
            // SAFETY: `out_stats` verified non-null and aligned.
            unsafe {
                *out_stats = stats;
            }
        }
        Ok(())
    }))
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::gpu::{classify_capture_format, copy_capture_rows_to_rgba8, CapturePixelFormat};

    #[test]
    fn capture_ffi_rejects_null_and_misaligned_pointers() {
        let mut width = 0_u32;
        let mut height = 0_u32;
        let mut stats = RaviaRenderStats::default();
        let mut buf = [0_u8; 16];

        let st_null_surface = unsafe {
            ravia_surface_capture_rgba8(
                std::ptr::null_mut(),
                buf.as_mut_ptr(),
                16,
                &raw mut width,
                &raw mut height,
                &raw mut stats,
            )
        };
        assert_eq!(st_null_surface, RaviaStatus::NullPointer);

        let fake_surface = std::ptr::dangling_mut::<RaviaSurface>();
        let st_null_buf_nonzero_len = unsafe {
            ravia_surface_capture_rgba8(
                fake_surface,
                std::ptr::null_mut(),
                16,
                &raw mut width,
                &raw mut height,
                &raw mut stats,
            )
        };
        assert_eq!(st_null_buf_nonzero_len, RaviaStatus::NullPointer);

        let misaligned_u32 = std::ptr::without_provenance_mut::<u32>(1);
        let st_misaligned_out = unsafe {
            ravia_surface_capture_rgba8(
                fake_surface,
                std::ptr::null_mut(),
                0,
                misaligned_u32,
                &raw mut height,
                &raw mut stats,
            )
        };
        assert_eq!(st_misaligned_out, RaviaStatus::NullPointer);
    }

    #[test]
    fn classify_capture_format_distinguishes_bgra_rgba_edr_and_unsupported() {
        assert_eq!(
            classify_capture_format(wgpu::TextureFormat::Bgra8Unorm),
            Ok(CapturePixelFormat::Bgra8)
        );
        assert_eq!(
            classify_capture_format(wgpu::TextureFormat::Bgra8UnormSrgb),
            Ok(CapturePixelFormat::Bgra8)
        );
        assert_eq!(
            classify_capture_format(wgpu::TextureFormat::Rgba8Unorm),
            Ok(CapturePixelFormat::Rgba8)
        );
        assert_eq!(
            classify_capture_format(wgpu::TextureFormat::Rgba8UnormSrgb),
            Ok(CapturePixelFormat::Rgba8)
        );
        assert_eq!(
            classify_capture_format(wgpu::TextureFormat::Rgba16Float),
            Ok(CapturePixelFormat::Rgba16Float)
        );
        assert_eq!(
            classify_capture_format(wgpu::TextureFormat::R8Unorm),
            Err(RaviaStatus::UnsupportedFormat)
        );
    }

    #[test]
    fn copy_capture_rows_handles_stride_padding_bgra_swizzle_and_rgba16f() {
        // 2x2 image with padded stride of 16 bytes/row (8 bytes data + 8 bytes padding).
        let mapped: [u8; 32] = [
            // Row 0: px0=(B=10,G=20,R=30,A=255), px1=(B=40,G=50,R=60,A=128), pad...
            10, 20, 30, 255, 40, 50, 60, 128, 99, 99, 99, 99, 99, 99, 99, 99,
            // Row 1: px2=(B=70,G=80,R=90,A=200), px3=(B=1,G=2,R=3,A=4), pad...
            70, 80, 90, 200, 1, 2, 3, 4, 88, 88, 88, 88, 88, 88, 88, 88,
        ];

        let mut swizzled = [0_u8; 16];
        copy_capture_rows_to_rgba8(&mapped, &mut swizzled, 2, 2, 16, CapturePixelFormat::Bgra8);
        assert_eq!(
            swizzled,
            [
                30, 20, 10, 255, 60, 50, 40, 128, // Row 0 RGBA
                90, 80, 70, 200, 3, 2, 1, 4, // Row 1 RGBA
            ]
        );

        let mut direct = [0_u8; 16];
        copy_capture_rows_to_rgba8(&mapped, &mut direct, 2, 2, 16, CapturePixelFormat::Rgba8);
        assert_eq!(
            direct,
            [
                10, 20, 30, 255, 40, 50, 60, 128, // Row 0 verbatim
                70, 80, 90, 200, 1, 2, 3, 4, // Row 1 verbatim
            ]
        );

        // 1x1 Rgba16Float pixel: R=2.0 (0x4000 -> clamped 255), G=0.5 (0x3800 -> 128),
        // B=-0.5 (0xB800 -> 0), A=1.0 (0x3C00 -> 255).
        let mut f16_mapped = [0_u8; 8];
        f16_mapped[0..2].copy_from_slice(&0x4000_u16.to_le_bytes());
        f16_mapped[2..4].copy_from_slice(&0x3800_u16.to_le_bytes());
        f16_mapped[4..6].copy_from_slice(&0xB800_u16.to_le_bytes());
        f16_mapped[6..8].copy_from_slice(&0x3C00_u16.to_le_bytes());
        let mut clamped = [0_u8; 4];
        copy_capture_rows_to_rgba8(
            &f16_mapped,
            &mut clamped,
            1,
            1,
            8,
            CapturePixelFormat::Rgba16Float,
        );
        assert_eq!(clamped, [255, 128, 0, 255]);
    }
}
