//! Target-specific subsampled decoding. The portable fallback needs no platform types.

use ravia_frame::abi::RaviaStatus;

use crate::image_decode::RaviaDecodedImage;

#[cfg(target_vendor = "apple")]
mod apple {
    pub(super) mod image_decode;
}

/// Decodes `encoded` through the active OS native subsampled fast path when available
/// (`CGImageSource` on Apple), propagating [`RaviaStatus::ImageTooLarge`] immediately and
/// invoking `fallback` on unsupported formats or non-Apple targets.
///
/// # Errors
/// Returns [`RaviaStatus::ImageTooLarge`] or any status returned by `fallback`.
pub fn decode_with_os_fast_path<F>(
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
    let result =
        apple::image_decode::decode_apple_fit(encoded, max_width_px, max_height_px, max_edge_px);
    #[cfg(not(target_vendor = "apple"))]
    let result = {
        let _ = (encoded, max_width_px, max_height_px, max_edge_px);
        Err(RaviaStatus::UnsupportedFormat)
    };
    resolve_decode(result, fallback)
}

fn resolve_decode(
    result: Result<RaviaDecodedImage, RaviaStatus>,
    fallback: impl FnOnce() -> Result<RaviaDecodedImage, RaviaStatus>,
) -> Result<RaviaDecodedImage, RaviaStatus> {
    match result {
        Ok(_) | Err(RaviaStatus::ImageTooLarge) => result,
        Err(_) => fallback(),
    }
}

#[cfg(test)]
mod tests {
    use super::{resolve_decode, RaviaStatus};
    use crate::image_decode::{decode_image, DECODER_MODE_AUTO};
    use crate::image_encode::encode_png_rgba8;

    #[test]
    fn size_limit_is_terminal_but_other_os_errors_use_the_fallback() {
        let limit = RaviaStatus::ImageTooLarge;
        let result = resolve_decode(Err(limit), || panic!("oversized images cannot be retried"));
        assert_eq!(result.unwrap_err(), limit);
        let fallback = resolve_decode(Err(RaviaStatus::UnsupportedFormat), || {
            Err(RaviaStatus::ImageDecodeFailed)
        });
        assert_eq!(fallback.unwrap_err(), RaviaStatus::ImageDecodeFailed);
    }

    #[test]
    fn automatic_decode_respects_the_edge_cap_and_format_errors() {
        let png = encode_png_rgba8(&[255, 0, 0, 128].repeat(128), 16, 8).unwrap();
        let image = decode_image(&png, 8, DECODER_MODE_AUTO).unwrap();
        assert_eq!((image.natural_width, image.natural_height), (16, 8));
        assert_eq!((image.decoded_width, image.decoded_height), (8, 4));
        assert_eq!(&image.rgba8[..4], &[255, 0, 0, 128]);
        assert_eq!(
            decode_image(b"....ftypavif", 8, DECODER_MODE_AUTO).unwrap_err(),
            RaviaStatus::UnsupportedFormat
        );
    }

    #[cfg(target_vendor = "apple")]
    #[test]
    fn apple_thumbnail_decodes_opaque_jpeg_without_portable_fallback() {
        let jpeg = crate::image_encode::encode_jpeg_rgba8(&[75; 32 * 16 * 4], 32, 16, 85).unwrap();
        let image =
            super::decode_with_os_fast_path(&jpeg, 0, 4, 0, || panic!("unexpected fallback"))
                .unwrap();
        assert_eq!((image.natural_width, image.natural_height), (32, 16));
        assert_eq!((image.decoded_width, image.decoded_height), (8, 4));
        assert!(image.rgba8.chunks_exact(4).all(|p| p[3] == 255));
    }
}
