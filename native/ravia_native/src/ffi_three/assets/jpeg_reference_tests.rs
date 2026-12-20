use super::{jpeg_color, jpeg_idct};
#[test]
fn independent_cosine_sum() {
    let mut coeff = [0; 64];
    coeff[..6].copy_from_slice(&[-41, 22, -37, 16, -7, 4]);
    let q = [3; 64];
    let mut actual = [0; 64];
    jpeg_idct::inverse(&coeff, &q, &mut actual, 8);
    let known = [
        (0, 0, -123),
        (1, 0, 66),
        (0, 1, -111),
        (0, 2, 48),
        (1, 1, -21),
        (2, 0, 12),
    ];
    for (n, &v) in actual.iter().enumerate() {
        let basis = |k: i32, i: usize| {
            if k == 0 {
                1. / 2_f64.sqrt()
            } else {
                ((2 * i + 1) as f64 * f64::from(k) * std::f64::consts::PI / 16.).cos()
            }
        };
        let value: f64 = known
            .iter()
            .map(|&(u, w, c)| f64::from(c) * basis(u, n % 8) * basis(w, n / 8) / 4.)
            .sum();
        assert!(v.abs_diff((128.5 + value).floor().clamp(0., 255.) as u8) <= 1);
    }
}
#[test]
fn centered_edges_and_conversion() {
    let p = [0, 80, 160, 240];
    for (x, y, want) in [
        (-0.25, -0.25, 0.),
        (0.25, 0.25, 60.),
        (0.75, 0.75, 180.),
        (1.25, 1.25, 240.),
    ] {
        assert!((jpeg_color::sample(&p, 2, 2, 2, x, y) + 128. - want).abs() < 1e-8);
    }
    assert_eq!(jpeg_color::rgb(128, 32., -16.), [106, 128, 185, 255]);
}

// Authored JPEG syntax. A single Huffman code (0) selects a category-5 DC
// difference. Restarting after each block lets every sign be read independently.
fn color_scans(progressive: bool) -> Vec<u8> {
    let mut jpeg = vec![255, 216, 255, 219, 0, 67, 0];
    jpeg.extend([8; 64]);
    jpeg.extend([
        255,
        if progressive { 194 } else { 192 },
        0,
        17,
        8,
        0,
        3,
        0,
        17,
        3,
        1,
        0x21,
        0,
        2,
        0x11,
        0,
        3,
        0x11,
        0,
    ]);
    jpeg.extend([255, 196, 0, 38, 0, 1]);
    jpeg.extend([0; 15]);
    jpeg.extend([5, 16, 1]);
    jpeg.extend([0; 16]);
    jpeg.extend([255, 221, 0, 4, 0, 1]);
    for component in 1..=3 {
        if component == 2 {
            // Y retains its original DQT even though Cb and Cr select the same ID.
            jpeg.extend([255, 219, 0, 67, 0]);
            jpeg.extend([16; 64]);
        }
        let count = if component == 1 { 3 } else { 2 };
        jpeg.extend([
            255,
            218,
            0,
            8,
            1,
            component,
            0,
            0,
            if progressive { 0 } else { 63 },
            0,
        ]);
        for i in 0..count {
            if i != 0 {
                jpeg.extend([255, 207 + i]);
            }
            let positive = (i == 0 || i == 2) != (component == 3);
            // 0 + five amplitude bits + optional AC EOB + one-bit padding.
            jpeg.push(if positive { 0x41 } else { 0x3d } | if progressive { 2 } else { 0 });
        }
        if progressive {
            jpeg.extend([255, 218, 0, 8, 1, component, 0, 1, 63, 0]);
            for i in 0..count {
                if i != 0 {
                    jpeg.extend([255, 207 + i]);
                }
                jpeg.push(0x7f);
            }
        }
    }
    jpeg.extend([255, 217]);
    jpeg
}

fn pixels(bytes: &[u8]) -> Vec<u8> {
    let (status, image) = super::image_tests::decode(1 << 20, bytes);
    assert_eq!(status, 0);
    image
}

#[test]
fn odd_422_separate_scans_restarts_and_dqt_snapshot() {
    // By the DC basis, Y = 128 ±16; Cb = -Cr = ±32. At the final
    // pair of centers blend chroma 3:1 then 1:3. Full-range BT.601.
    let mut row = [99, 156, 201, 255].repeat(8);
    row.extend([67, 124, 169, 255].repeat(7));
    row.extend([90, 118, 140, 255, 166, 138, 116, 255]);
    for progressive in [false, true] {
        let mut bytes = color_scans(progressive);
        assert_eq!(pixels(&bytes), row.repeat(3));
        let rst = bytes.windows(2).position(|w| w == [255, 208]).unwrap();
        bytes[rst + 1] = 209;
        assert_eq!(super::image_tests::step(15, 1 << 20, &bytes), (3, 0));
    }
}

#[test]
fn dc_and_negative_ac_refinement_across_zrl_and_eob() {
    let mut data = vec![255, 216, 255, 219, 0, 67, 0];
    data.extend([8; 64]);
    data.extend([255, 194, 0, 11, 8, 0, 1, 0, 8, 1, 1, 17, 0]);
    data.extend([255, 196, 0, 40, 0, 1]);
    data.extend([0; 15]);
    data.extend([5, 16, 0, 3]);
    data.extend([0; 14]);
    // AC: 00 EOB, 01 size 1, 10 ZRL.
    data.extend([0, 1, 240]);
    for (first, last, shift, entropy) in [
        (0, 0, 1, &[0x43][..]),    // +16 << 1
        (0, 0, 16, &[255, 0][..]), // +1 DC, stuffed FF
        (1, 63, 1, &[0x51][..]),   // 01 0 10 00 1: -2, ZRL, EOB
        (1, 63, 16, &[0x3f][..]),  // 00 1: EOB with negative correction
    ] {
        data.extend([255, 218, 0, 8, 1, 1, 0, first, last, shift]);
        data.extend_from_slice(entropy);
    }
    data.extend([255, 217]);
    let rgba = pixels(&data);
    for (x, pixel) in rgba.chunks_exact(4).enumerate() {
        let angle = (2 * x + 1) as f64 * std::f64::consts::PI / 16.;
        let expected = (3. * 2_f64.sqrt()).mul_add(-angle.cos(), 161.).round() as u8;
        assert_eq!(pixel, [expected, expected, expected, 255]);
    }
}
