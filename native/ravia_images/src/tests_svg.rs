use ravia_frame::abi::RaviaStatus;
use std::sync::Arc;

use crate::image_decode::{decode_image, decode_image_fit, DECODER_MODE_PURE_RUST as PURE};
use crate::svg_raster::{
    clear_svg_custom_fonts, is_svg_payload, rasterize_svg, rasterize_svg_fit,
    register_svg_custom_font, svg_custom_font_count_for_family, svg_custom_font_epoch,
    MAX_SVG_INPUT_BYTES,
};

#[test]
fn svg_asymmetric_fit_preserves_logical_size_and_straight_alpha() {
    let svg = br##"<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 6 2">
      <rect width="2" height="2" fill="#ff0000" fill-opacity="0.5"/>
      <rect x="2" width="2" height="2" fill="#0000ff"/>
    </svg>"##;
    let decoded = decode_image(svg, 12, PURE).unwrap();
    assert_eq!((decoded.natural_width, decoded.natural_height), (6, 2));
    assert_eq!((decoded.decoded_width, decoded.decoded_height), (12, 4));
    assert_eq!(&decoded.rgba8[0..4], &[255, 0, 0, 128]);
    assert_eq!(&decoded.rgba8[16..20], &[0, 0, 255, 255]);
    assert_eq!(&decoded.rgba8[32..36], &[0; 4]);
    for (w, h, cap, expected) in [
        (12, 0, 0, (12, 4)),
        (0, 6, 0, (18, 6)),
        (60, 15, 24, (24, 8)),
        (0, 8, 12, (12, 4)),
        (9, 0, 21, (9, 3)),
    ] {
        let fitted = decode_image_fit(svg, w, h, cap, PURE).unwrap();
        assert_eq!((fitted.decoded_width, fitted.decoded_height), expected);
    }
}

#[test]
fn sniffing_and_raster_limits_reject_bad_inputs_before_drawing() {
    assert!(is_svg_payload(
        b"\xEF\xBB\xBF  <?xml version=\"1.0\"?><svg/>"
    ));
    assert!(!is_svg_payload(b"<svgz/>"));
    assert!(!is_svg_payload(b"  "));
    assert_eq!(
        rasterize_svg(b"", 0).unwrap_err(),
        RaviaStatus::ImageDecodeFailed
    );
    assert_eq!(
        rasterize_svg(b"<svg><bad", 1).unwrap_err(),
        RaviaStatus::ImageDecodeFailed
    );
    assert_eq!(
        rasterize_svg_fit(b"<svg/>", 1, 0).unwrap_err(),
        RaviaStatus::InvalidArgument
    );
    assert_eq!(
        rasterize_svg(&vec![0; MAX_SVG_INPUT_BYTES + 1], 1).unwrap_err(),
        RaviaStatus::ImageTooLarge
    );
}

#[test]
fn font_mirror_deduplicates_content_and_clear_releases_shared_backings() {
    // Opaque stand-ins exercise the mirror alone. Font validation belongs to the caller.
    let bytes = Arc::new(vec![1_u8, 2, 3]);
    let initial = svg_custom_font_epoch();
    register_svg_custom_font(9, bytes.clone());
    register_svg_custom_font(9, Arc::new(vec![1_u8, 2, 3]));
    assert_eq!(svg_custom_font_epoch(), initial + 1);
    assert_eq!(svg_custom_font_count_for_family(9), 1);
    assert_eq!(Arc::strong_count(&bytes), 2);
    register_svg_custom_font(9, Arc::new(vec![1_u8, 2, 4]));
    assert_eq!(svg_custom_font_count_for_family(9), 2);
    assert_eq!(svg_custom_font_epoch(), initial + 2);

    // Reuse the lazy database. Assertions are independent of installed fonts.
    let svg = br#"<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 4 2"><text>x</text></svg>"#;
    for _ in 0..2 {
        let image = rasterize_svg(svg, 8).unwrap();
        assert_eq!((image.decoded_width, image.decoded_height), (8, 4));
    }
    clear_svg_custom_fonts();
    assert_eq!(svg_custom_font_epoch(), initial + 3);
    assert_eq!(svg_custom_font_count_for_family(9), 0);
    assert_eq!(Arc::strong_count(&bytes), 1);
}
