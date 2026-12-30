use ravia_frame::abi::RaviaStatus;

use crate::image_animated::{
    decode_animated_image, is_animated_image_payload, normalize_frame_delay_ms, MAX_ANIMATED_FRAMES,
};
use crate::tests_decode::png_fixture;

fn gif_fixture(count: usize) -> Vec<u8> {
    let mut data = Vec::new();
    {
        let mut writer = gif::Encoder::new(&mut data, 2, 1, &[255, 0, 0, 0, 255, 0]).unwrap();
        writer.set_repeat(gif::Repeat::Finite(3)).unwrap();
        for i in 0..count {
            let mut frame = gif::Frame::from_indexed_pixels(1, 1, vec![(i % 2) as u8], None);
            frame.left = (i % 2) as u16;
            frame.delay = 5;
            frame.dispose = match i {
                1 => gif::DisposalMethod::Previous,
                2 => gif::DisposalMethod::Background,
                _ => gif::DisposalMethod::Keep,
            };
            writer.write_frame(&frame).unwrap();
        }
    }
    data
}

#[test]
fn gif_disposal_and_subsampling_preserve_frame_timing_and_transparency() {
    assert!(!is_animated_image_payload(&gif_fixture(1)));
    let data = gif_fixture(4);
    assert!(is_animated_image_payload(&data));
    let image = decode_animated_image(&data, 0, 0, 0).unwrap();
    assert_eq!(image.info().frame_count, 4);
    assert_eq!(image.info().loop_count, 3);
    assert_eq!(image.frame_info(1).unwrap().delay_ms, 50);
    assert!(image.frame_info(4).is_none());
    assert_eq!(image.frames[1].rgba8, [255, 0, 0, 255, 0, 255, 0, 255]);
    assert_eq!(image.frames[2].rgba8, [255, 0, 0, 255, 0, 0, 0, 0]);
    assert_eq!(image.frames[3].rgba8, [0, 0, 0, 0, 0, 255, 0, 255]);
    let small = decode_animated_image(&data, 1, 0, 0).unwrap();
    assert_eq!(small.frames[1].rgba8, [128, 128, 0, 255]);
}

#[test]
fn animated_caps_reject_too_many_frames_or_an_oversized_canvas() {
    let gif = gif_fixture(MAX_ANIMATED_FRAMES + 1);
    assert_eq!(
        decode_animated_image(&gif, 0, 0, 1).unwrap_err(),
        RaviaStatus::ImageTooLarge
    );
    let mut too_large = gif_fixture(2);
    too_large[6..8].copy_from_slice(&4097_u16.to_le_bytes());
    too_large[8..10].copy_from_slice(&4096_u16.to_le_bytes());
    assert_eq!(
        decode_animated_image(&too_large, 0, 0, 1).unwrap_err(),
        RaviaStatus::ImageTooLarge
    );
}

#[test]
fn apng_blend_and_previous_disposal_restore_opaque_background() {
    let mut data = Vec::new();
    {
        let mut encoder = png::Encoder::new(&mut data, 2, 2);
        encoder.set_color(png::ColorType::Rgba);
        encoder.set_animated(3, 4).unwrap();
        encoder.set_frame_delay(0, 0).unwrap();
        let mut writer = encoder.write_header().unwrap();
        writer
            .write_image_data(&[255, 0, 0, 255].repeat(4))
            .unwrap();
        writer.set_blend_op(png::BlendOp::Over).unwrap();
        writer.set_dispose_op(png::DisposeOp::Previous).unwrap();
        writer.set_frame_delay(1, 80).unwrap();
        writer
            .write_image_data(&[0, 0, 255, 128].repeat(4))
            .unwrap();
        writer.set_dispose_op(png::DisposeOp::Background).unwrap();
        writer.write_image_data(&[0; 16]).unwrap();
    }
    assert!(is_animated_image_payload(&data));
    let image = decode_animated_image(&data, 0, 0, 1).unwrap();
    assert_eq!(image.loop_count, 4);
    assert_eq!(image.frames[0].delay_ms, 100);
    assert_eq!(image.frames[1].delay_ms, 16);
    assert_eq!(image.frames[1].rgba8, [127, 0, 128, 255]);
    assert_eq!(image.frames[2].rgba8, [255, 0, 0, 255]);
    let gray = png_fixture(png::ColorType::GrayscaleAlpha, &[5, 90]);
    assert!(!is_animated_image_payload(&gray));
    let single = decode_animated_image(&gray, 0, 0, 0).unwrap();
    assert_eq!(single.frames[0].rgba8, [5, 5, 5, 90].repeat(4));
}

fn webp_fixture(alpha: bool) -> Vec<u8> {
    let mut body = b"WEBPVP8X".to_vec();
    body.extend_from_slice(&10_u32.to_le_bytes());
    body.extend_from_slice(&[if alpha { 0x12 } else { 2 }, 0, 0, 0, 3, 0, 0, 3, 0, 0]);
    body.extend_from_slice(b"ANIM");
    body.extend_from_slice(&6_u32.to_le_bytes());
    body.extend_from_slice(&[0; 6]);
    for (delay, color) in [(0_u8, [255, 0, 0, 255]), (45, [0, 0, 255, 255])] {
        let mut still = Vec::new();
        image_webp::WebPEncoder::new(&mut still)
            .encode(&color.repeat(16), 4, 4, image_webp::ColorType::Rgba8)
            .unwrap();
        // Keep the VP8L chunk, dropping only the RIFF header.
        let chunk = &still[12..];
        body.extend_from_slice(b"ANMF");
        body.extend_from_slice(&(16 + chunk.len() as u32).to_le_bytes());
        body.extend_from_slice(&[0, 0, 0, 0, 0, 0, 3, 0, 0, 3, 0, 0, delay, 0, 0, 2]);
        body.extend_from_slice(chunk);
    }
    let mut data = b"RIFF".to_vec();
    data.extend_from_slice(&(body.len() as u32).to_le_bytes());
    data.extend_from_slice(&body);
    data
}

#[test]
fn webp_frames_decode_at_both_native_and_requested_sizes() {
    for alpha in [true, false] {
        let data = webp_fixture(alpha);
        assert!(is_animated_image_payload(&data));
        for edge in [4, 2] {
            let image = decode_animated_image(&data, edge, 0, 0).unwrap();
            assert_eq!(image.frames.len(), 2);
            assert_eq!(image.frames[0].delay_ms, 100);
            assert_eq!(image.frames[1].delay_ms, 45);
            assert_eq!(
                image.frames[1].rgba8,
                [0, 0, 255, 255].repeat((edge * edge) as usize)
            );
        }
    }
}

#[test]
fn invalid_headers_are_rejected_without_flattening_to_a_frame() {
    assert_eq!(normalize_frame_delay_ms(10), 100);
    assert_eq!(normalize_frame_delay_ms(11), 16);
    for data in [
        b"".as_slice(),
        b"GIF89a........",
        b"RIFF....WEBPVP8X\xFF\xFF\xFF\xFF",
        b"\x89PNG\r\n\x1a\n",
        b"unknown!",
    ] {
        assert!(!is_animated_image_payload(data));
        assert_eq!(
            decode_animated_image(data, 0, 0, 0).unwrap_err(),
            RaviaStatus::ImageDecodeFailed
        );
    }
}
