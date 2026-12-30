use ravia_frame::abi::RaviaStatus;

use crate::image_decode::{
    compute_subsampled_size, compute_subsampled_size_fit, decode_image, decode_image_fit,
    is_heic_or_avif_payload, validate_image_dimensions, DECODER_MODE_PURE_RUST as PURE,
    MAX_DECODED_BYTES, MAX_IMAGE_DIMENSION,
};
use crate::image_encode::{encode_jpeg_rgba8, encode_png_rgba8, RaviaEncodedBytes};

#[test]
fn dimensions_obey_independent_caps_before_allocation() {
    assert_eq!(compute_subsampled_size(0, 3, 5), (0, 3));
    assert_eq!(compute_subsampled_size(4096, 2048, 0), (2048, 1024));
    assert_eq!(compute_subsampled_size(8, 3, 128), (8, 3));
    assert_eq!(
        compute_subsampled_size_fit(400, 200, 300, 75, 250),
        (150, 75)
    );
    assert_eq!(compute_subsampled_size_fit(200, 400, 80, 0, 0), (80, 160));
    assert_eq!(compute_subsampled_size_fit(1, 200, 0, 10, 0), (1, 10));
    assert_eq!(
        validate_image_dimensions(0, 1),
        Err(RaviaStatus::ImageDecodeFailed)
    );
    assert_eq!(
        validate_image_dimensions(MAX_IMAGE_DIMENSION + 1, 1),
        Err(RaviaStatus::ImageTooLarge)
    );
    assert_eq!(validate_image_dimensions(8192, 4096), Ok(MAX_DECODED_BYTES));
    assert_eq!(
        validate_image_dimensions(8192, 4097),
        Err(RaviaStatus::ImageTooLarge)
    );
}

#[test]
fn png_round_trip_and_alpha_weighted_fit_preserve_visible_color() {
    let source = [255, 0, 0, 255, 0, 0, 255, 0, 10, 20, 30, 0, 3, 4, 5, 0];
    let png = encode_png_rgba8(&source, 4, 1).unwrap();
    let full = decode_image(&png, 32, PURE).unwrap();
    assert_eq!(full.rgba8, source);
    let half = decode_image_fit(&png, 2, 0, 0, PURE).unwrap();
    assert_eq!(
        (half.info().natural_width, half.info().natural_height),
        (4, 1)
    );
    assert_eq!(
        (half.info().decoded_width, half.info().decoded_height),
        (2, 1)
    );
    assert_eq!(half.rgba8, [255, 0, 0, 128, 0, 0, 0, 0]);

    let ptr = png.as_ptr();
    let len = png.len();
    let capacity = png.capacity();
    let bytes = RaviaEncodedBytes::from_vec(png);
    assert_eq!(bytes.ptr.cast_const(), ptr);
    assert_eq!((bytes.len, bytes.capacity), (len, capacity));
    // SAFETY: Each descriptor transfers a fresh Vec exactly once, with no remaining borrows.
    unsafe {
        RaviaEncodedBytes::free(bytes);
        RaviaEncodedBytes::free(RaviaEncodedBytes::from_vec(Vec::new()));
    }
}

/// Builds a 2×2 PNG of the requested color model.
pub fn png_fixture(color: png::ColorType, pixel: &[u8]) -> Vec<u8> {
    let mut bytes = Vec::new();
    {
        let mut encoder = png::Encoder::new(&mut bytes, 2, 2);
        encoder.set_color(color);
        encoder
            .write_header()
            .unwrap()
            .write_image_data(&pixel.repeat(4))
            .unwrap();
    }
    bytes
}

#[test]
fn png_grayscale_and_webp_opaque_and_alpha_channels_expand_to_rgba() {
    for (color, pixel, expected) in [
        (png::ColorType::Grayscale, &[70][..], [70, 70, 70, 255]),
        (
            png::ColorType::GrayscaleAlpha,
            &[43, 90][..],
            [43, 43, 43, 90],
        ),
        (png::ColorType::Rgb, &[20, 30, 40][..], [20, 30, 40, 255]),
    ] {
        let decoded = decode_image(&png_fixture(color, pixel), 0, PURE).unwrap();
        assert_eq!(decoded.rgba8, expected.repeat(4));
    }
    for (color, pixel, expected) in [
        (
            image_webp::ColorType::Rgb8,
            &[20, 30, 40][..],
            [20, 30, 40, 255],
        ),
        (
            image_webp::ColorType::Rgba8,
            &[40, 30, 20, 90][..],
            [40, 30, 20, 90],
        ),
    ] {
        let mut bytes = Vec::new();
        image_webp::WebPEncoder::new(&mut bytes)
            .encode(&pixel.repeat(4), 2, 2, color)
            .unwrap();
        let decoded = decode_image(&bytes, 1, PURE).unwrap();
        assert_eq!(decoded.rgba8, expected);
    }
}

#[test]
fn jpeg_composites_over_white_and_rejects_bad_quality_or_length() {
    for alpha in [0_u8, 128, 255] {
        let jpeg = encode_jpeg_rgba8(&[0, 0, 0, alpha].repeat(64), 8, 8, 100).unwrap();
        let image = decode_image(&jpeg, 4, PURE).unwrap();
        assert_eq!((image.decoded_width, image.decoded_height), (4, 4));
        for pixel in image.rgba8.chunks_exact(4) {
            assert_eq!(pixel[3], 255);
            assert!(pixel[..3].iter().all(|v| v.abs_diff(255 - alpha) <= 2));
        }
    }
    for quality in [0, 101] {
        assert_eq!(
            encode_jpeg_rgba8(&[42; 4], 1, 1, quality),
            Err(RaviaStatus::InvalidArgument)
        );
    }
    assert_eq!(
        encode_jpeg_rgba8(&[], 1, 1, 90),
        Err(RaviaStatus::InvalidArgument)
    );
    assert_eq!(
        encode_png_rgba8(&[], 1, 1),
        Err(RaviaStatus::InvalidArgument)
    );
}

#[test]
fn invalid_inputs_and_unsupported_brands_have_distinct_statuses() {
    for data in [
        b"".as_slice(),
        b"unknown!",
        b"\x89PNG\r\n\x1a\n",
        b"\xff\xd8\xff",
        b"RIFF....WEBP",
    ] {
        assert_eq!(
            decode_image(data, 0, PURE).unwrap_err(),
            RaviaStatus::ImageDecodeFailed
        );
    }
    assert_eq!(
        decode_image(b"invalid", 0, 99).unwrap_err(),
        RaviaStatus::InvalidArgument
    );
    for data in [
        b"\x00\x00\x00\x18ftypheic....abcdmif1",
        b"\x00\x00\x00\x00ftypabcd....abcdavif",
    ] {
        assert!(is_heic_or_avif_payload(data));
        assert_eq!(
            decode_image(data, 0, PURE).unwrap_err(),
            RaviaStatus::UnsupportedFormat
        );
    }
    assert!(!is_heic_or_avif_payload(
        b"\x00\x00\x00\x14ftypabcd....abcdavif"
    ));
}
