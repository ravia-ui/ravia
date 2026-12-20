use super::ravia_three_asset_step as call;

pub(super) fn step(op: u32, grant: u32, bytes: &[u8]) -> (i32, u64) {
    if op == 15 {
        let (status, pixels) = decode(grant, bytes);
        return (status, pixels.len() as u64);
    }
    let mut result = 0;
    // SAFETY: immutable bytes and disjoint output live until return.
    let status = unsafe {
        call(
            2,
            op,
            0,
            grant,
            bytes.as_ptr() as u64,
            bytes.len() as u64,
            &raw mut result,
        )
    };
    (status, result)
}
pub(super) fn decode(grant: u32, bytes: &[u8]) -> (i32, Vec<u8>) {
    let (_, q) = step(14, grant & (1 << 31), bytes);
    let len = 4 * (q as u16 as usize) * ((q >> 16) as u16 as usize);
    let k = (q >> 32) as usize;
    let mut output = vec![0xa5; len.max(1)];
    let mut work = vec![u32::MAX; k.div_ceil(4).max(1)];
    let desc = [
        output.as_mut_ptr() as u64,
        output.len() as u64,
        work.as_mut_ptr() as u64,
        k.max(1) as u64,
        q,
    ];
    let mut result = u64::MAX;
    // SAFETY: exclusive initialized output and scratch, disjoint live descriptor and result.
    let status = unsafe {
        call(
            2,
            15,
            desc.as_ptr() as u64,
            grant,
            bytes.as_ptr() as u64,
            bytes.len() as u64,
            &raw mut result,
        )
    };
    if matches!(status, 0 | 8 | 16 | 24) {
        assert_eq!(result, len as u64);
    } else {
        assert_eq!(result, 0);
        output.clear();
    }
    (status, output)
}

#[test]
fn rejects_incomplete_images() {
    for bytes in [&b"\x89PNG\r\n\x1a\n"[..], &b"\xff\xd8\xff\xd9"[..]] {
        assert_eq!(step(14, 0, bytes), (3, 0));
        assert_eq!(step(15, 1 << 20, bytes), (3, 0));
    }
}

#[test]
fn empty_range_inside_result_is_disjoint() {
    for (op, grant) in [(14, 0), (15, 1 << 20)] {
        for offset in 1..8 {
            let mut word = 1234_u64;
            let ptr = &raw mut word;
            let input = ptr as u64 + offset;
            // SAFETY: the aligned output is live. An empty input covers no bytes.
            let status = unsafe { call(2, op, 0, grant, input, 0, ptr) };
            assert_eq!((status, word), (1, 0), "op {op}, offset {offset}");
            word = 1234;
            // SAFETY: the one-byte overlap must be rejected before borrowing or writing.
            let status = unsafe { call(2, op, 0, grant, input, 1, ptr) };
            assert_eq!((status, word), (1, 1234), "op {op}, offset {offset}");
        }
    }
}

#[test]
fn overlap_never_zeroes_input() {
    let mut word = 1234_u64;
    let ptr = &raw mut word;
    // SAFETY: rejection must precede any borrow of the overlapping ranges.
    unsafe {
        assert_eq!(call(2, 14, 0, 0, ptr as u64, 8, ptr), 1);
    }
    assert_eq!(word, 1234);
}

macro_rules! fixture {
    ($name:literal) => {
        include_bytes!(concat!(
            env!("CARGO_MANIFEST_DIR"),
            "/../../tests/Ravia.Three.Tests/Loaders/Fixtures/",
            $name
        ))
        .as_slice()
    };
}

#[test]
fn exact_grant_and_channels() {
    let colors = &[255, 1, 2, 0, 3, 254, 4, 255, 5, 6, 253, 127, 0, 0, 0, 255][..];
    let gray = [128, 128, 128, 255].repeat(15);
    for (input, w, h, expected) in [
        (fixture!("transparent.png"), 2, 2, colors),
        (fixture!("interlaced.png"), 2, 2, colors),
        (fixture!("gray.jpg"), 5, 3, &gray[..]),
        (fixture!("progressive.jpg"), 5, 3, &gray[..]),
    ] {
        let (status, quote) = step(14, 0, input);
        assert_eq!(status, 0);
        assert_eq!(quote as u32, w | h << 16);
        let grant = (quote >> 32) as u32 + 262_144 + 4 * w * h;
        assert_eq!(step(15, grant - 1, input), (5, 0));
        let (code, image) = decode(grant, input);
        assert_eq!(code, 0);
        assert!(!image.is_empty());

        assert_eq!(image, expected);
        for n in 0..input.len() {
            assert_ne!(step(15, grant, &input[..n]).0, 0);
        }
    }
}

fn chunk(output: &mut Vec<u8>, name: [u8; 4], body: &[u8]) {
    output.extend_from_slice(&(body.len() as u32).to_be_bytes());
    output.extend_from_slice(&name);
    output.extend_from_slice(body);
    let mut crc = u32::MAX;
    for &byte in name.iter().chain(body) {
        crc ^= u32::from(byte);
        for _ in 0..8 {
            crc = if crc & 1 == 0 {
                crc >> 1
            } else {
                (crc >> 1) ^ 0xedb8_8320
            };
        }
    }
    output.extend_from_slice(&(!crc).to_be_bytes());
}

fn gray_png(raw: &[u8], padding: &[u8]) -> Vec<u8> {
    let mut bytes = b"\x89PNG\r\n\x1a\n".to_vec();
    chunk(
        &mut bytes,
        *b"IHDR",
        &[0, 0, 0, 1, 0, 0, 0, 1, 16, 0, 0, 0, 0],
    );
    chunk(&mut bytes, *b"tRNS", &[0x34, 0x56]);
    let n = raw.len() as u16;
    let mut data = vec![1, 1];
    data.extend(n.to_le_bytes());
    data.extend((!n).to_le_bytes());
    data.extend(raw);
    let mut a = 1u32;
    let mut b = 0;
    for &v in raw {
        a += u32::from(v);
        b += a;
    }
    data.extend(((b << 16) | a).to_be_bytes());
    data.extend(padding);
    chunk(&mut bytes, *b"IDAT", &[0x78]);
    chunk(&mut bytes, *b"IDAT", &data);
    chunk(&mut bytes, *b"IEND", &[]);
    bytes
}

#[test]
fn full_precision_transparency_and_padding() {
    for (low, pad, warnings, alpha) in [(0x56, 0, 8, 0), (0x57, 3, 24, 255)] {
        let img = gray_png(&[0, 0x34, low], &vec![0; pad]);
        let (status, image) = decode(1 << 20, &img);
        assert_eq!(status, warnings);
        assert!(!image.is_empty());
        assert_eq!(image, [0x34, 0x34, 0x34, alpha]);
    }
    for bytes in [
        gray_png(&[0, 1, 2], &[0, 1]),
        gray_png(&[0, 1, 2], &[0x78, 1, 3, 0, 0, 0, 0, 1]),
        gray_png(&[0, 1, 2, 0], &[]),
        gray_png(&[5, 1, 2], &[]),
        gray_png(&[0, 1], &[]),
    ] {
        assert_eq!(step(15, 1 << 20, &bytes), (3, 0));
    }
}

// A complete code-length alphabet of {0,1,2,18} with two-bit codes.
// Literal 0 and EOB have length one. No back-reference is actually emitted.
fn dynamic(distance: u8, count: u8) -> Vec<u8> {
    let mut bytes = vec![0x78, 1];
    let mut pos = 16usize;
    let mut put = |value: u8, bits: usize| {
        for i in 0..bits {
            if pos.is_multiple_of(8) {
                bytes.push(0);
            }
            bytes[pos / 8] |= ((value >> i) & 1) << (pos % 8);
            pos += 1;
        }
    };
    put(5, 3);
    put(0, 5);
    put(count - 1, 5);
    put(14, 4);
    for symbol in [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1] {
        put(
            if matches!(symbol, 0 | 1 | 2 | 18) {
                2
            } else {
                0
            },
            3,
        );
    }
    put(2, 2);
    put(3, 2);
    put(127, 7);
    put(3, 2);
    put(106, 7);
    put(2, 2);
    put([0, 2, 1][distance as usize], 2);
    for _ in 1..count {
        put(0, 2);
    }
    put(4, 3);
    bytes.extend([0, 2, 0, 1]);
    bytes
}

#[test]
fn strict_dynamic_distance_alphabet() {
    use super::png_structure::check;
    for n in [1, 30] {
        for d in [0, 1] {
            let stream = dynamic(d, n);
            assert_eq!(check(&stream, 2, 32768), Ok(stream.len()));
        }
        assert_eq!(check(&dynamic(2, n), 2, 32768), Err(3));
    }
    for n in [31, 32] {
        assert_eq!(check(&dynamic(1, n), 2, 32768), Err(4));
    }
}

fn packed_png(depth: u8, indexed: bool, width: u32, packed: &[u8], small: bool) -> Vec<u8> {
    let mut png = b"\x89PNG\r\n\x1a\n".to_vec();
    let mut header = width.to_be_bytes().to_vec();
    header.extend([0, 0, 0, 1, depth, if indexed { 3 } else { 0 }, 0, 0, 0]);
    chunk(&mut png, *b"IHDR", &header);
    // Ignore ancillary compressed contents without opening a second inflater.
    chunk(&mut png, *b"zTXt", b"note\0\0\x78\x01");
    if indexed {
        chunk(&mut png, *b"PLTE", &[1, 2, 3, 200, 170, 140]);
        chunk(&mut png, *b"tRNS", &[0, 101]);
    }
    let mut data = if small {
        vec![8, 29, 1]
    } else {
        vec![120, 1, 1]
    };
    let n = (packed.len() + 1) as u16;
    data.extend(n.to_le_bytes());
    data.extend((!n).to_le_bytes());
    data.push(0);
    data.extend_from_slice(packed);
    let (mut a, mut b) = (1_u32, 1_u32);
    for &byte in packed {
        a = (a + u32::from(byte)) % 65521;
        b = (b + a) % 65521;
    }
    data.extend(((b << 16) | a).to_be_bytes());
    chunk(&mut png, *b"IDAT", &data);
    chunk(&mut png, *b"IEND", &[]);
    png
}

#[test]
fn packed_samples_palette_alpha_and_window_policy() {
    for depth in [1, 2, 4] {
        for indexed in [true, false] {
            let code = if indexed { 1 } else { (1 << depth) - 1 };
            let bytes = packed_png(depth, indexed, 2, &[code << (8 - 2 * depth)], true);
            let (status, image) = decode(1 << 20, &bytes);
            assert_eq!(status, 0);
            assert!(!image.is_empty());
            let expected = if indexed {
                [1, 2, 3, 0, 200, 170, 140, 101]
            } else {
                [0, 0, 0, 255, 255, 255, 255, 255]
            };
            assert_eq!(image, expected);
        }
    }
    assert_eq!(
        step(15, 1 << 20, &packed_png(2, true, 1, &[0x80], false)),
        (3, 0)
    );
    for n in [255, 256] {
        let bytes = packed_png(8, false, n, &vec![0; n as usize], true);
        assert_eq!(step(14, 0, &bytes).0, if n == 255 { 0 } else { 4 });
    }
}

#[test]
fn rejects_invalid_image_calls_before_borrow() {
    let bytes = fixture!("transparent.png");
    for (version, handle, ptr, len, expected) in [
        (1, 0, bytes.as_ptr() as u64, bytes.len() as u64, 0),
        (1, 1, bytes.as_ptr() as u64, bytes.len() as u64, 0),
        (1, 0, u64::MAX - 3, 8, 77),
        (2, 0, u64::MAX - 3, 8, 77),
        (2, 1, bytes.as_ptr() as u64, bytes.len() as u64, 0),
        (2, 0, 0, 0, 0),
        (1, 0, 0, 0, 0),
    ] {
        let mut result = 77;
        // SAFETY: disjoint aligned result. Input is live, null/empty or an
        // overflowing address range rejected by integer checks before borrow.
        let status = unsafe { call(version, 14, handle, 0, ptr, len, &raw mut result) };
        assert_eq!((status, result), (1, expected));
    }
    for (flag, cap) in [(0, 32 << 20), (1 << 31, 128 << 20)] {
        assert_eq!(step(14, flag | 1, bytes), (1, 0));
        assert_eq!(step(15, flag | (cap + 1), bytes), (5, 0));
        assert_eq!(step(15, flag | 262_143, bytes), (5, 0));
        assert_eq!(step(14, flag, bytes).0, 0);
    }
}

#[test]
fn container_policy_and_split_header_padding() {
    for tag in [*b"acTL", *b"fcTL", *b"fdAT", *b"ABCD"] {
        let mut bytes = packed_png(8, false, 1, &[19], false);
        let mut inserted = Vec::new();
        chunk(&mut inserted, tag, &[0; 8]);
        bytes.splice(33..33, inserted);
        assert_eq!(step(14, 0, &bytes), (4, 0));
    }
    let mut bad = packed_png(8, false, 1, &[19], false);
    bad[32] ^= 1;
    assert_eq!(step(14, 0, &bad), (3, 0));
    for width in [2049, 4097, u32::MAX] {
        let bytes = packed_png(8, false, width, &[19], false);
        assert_eq!(step(14, 0, &bytes), (5, 0));
        assert_eq!(
            step(14, 1 << 31, &bytes).0,
            if width == 2049 { 0 } else { 5 }
        );
    }
    let mut png = packed_png(8, false, 1, &[19], false)[..33].to_vec();
    chunk(&mut png, *b"iCCP", b"profile\0\0\x78\x01");
    chunk(&mut png, *b"IDAT", &[120]);
    chunk(&mut png, *b"IDAT", &[]);
    // Stored row 00 13, Adler 0015_0014 and one zero padding byte.
    chunk(
        &mut png,
        *b"IDAT",
        &[1, 1, 2, 0, 253, 255, 0, 19, 0, 21, 0, 20, 0],
    );
    chunk(&mut png, *b"IEND", &[]);
    let (status, image) = decode(1 << 20, &png);
    assert_eq!(status, 16);
    assert!(!image.is_empty());
    assert_eq!(image, [19, 19, 19, 255]);
}

#[test]
fn rejects_distance_beyond_advertised_window() {
    // Stored 257 zeros, then fixed codes length=3 and distance=257,
    // EOB and correct Adler-32 for 260 zeros.
    let mut z = vec![8, 29, 0, 1, 1, 254, 254];
    z.extend([0; 257]);
    z.extend([3, 6, 0, 0, 1, 4, 0, 1]);
    assert_eq!(super::png_structure::check(&z, 260, 256), Err(3));
    z[..2].copy_from_slice(&[120, 1]);
    assert_eq!(super::png_structure::check(&z, 260, 32768), Ok(z.len()));
    let mut raw = [1; 260];
    assert_eq!(
        miniz_oxide::inflate::decompress_slice_iter_to_slice(
            &mut raw,
            [z.as_slice()].into_iter(),
            true,
            false
        ),
        Ok(260)
    );
    assert_eq!(raw, [0; 260]);
}

#[test]
fn gray_alpha_all_filters_and_rgb_transparency() {
    // Two pixels per row. The last row uses Paeth above at the left edge
    // and upper-left for both lanes of the second pixel.
    let rows = [
        0, 10, 20, 30, 40, 1, 20, 40, 20, 20, 2, 20, 40, 20, 30, 3, 80, 110, 120, 236, 4, 196, 30,
        206, 176,
    ];
    let mut gray = Vec::new();
    for (v, a) in [
        (10, 20),
        (30, 40),
        (20, 40),
        (40, 60),
        (40, 80),
        (60, 90),
        (100, 150),
        (200, 100),
        (40, 180),
        (50, 70),
    ] {
        gray.extend([v, v, v, a]);
    }
    for (color, height, raw, expected) in [
        (4, 5, rows.as_slice(), gray.as_slice()),
        (
            2,
            1,
            &[0, 10, 20, 30, 10, 20, 31][..],
            &[10, 20, 30, 0, 10, 20, 31, 255][..],
        ),
    ] {
        let mut png = b"\x89PNG\r\n\x1a\n".to_vec();
        chunk(
            &mut png,
            *b"IHDR",
            &[0, 0, 0, 2, 0, 0, 0, height, 8, color, 0, 0, 0],
        );
        if color == 2 {
            chunk(&mut png, *b"tRNS", &[0, 10, 0, 20, 0, 30]);
        }
        let n = raw.len() as u16;
        let mut data = vec![120, 1, 1];
        data.extend(n.to_le_bytes());
        data.extend((!n).to_le_bytes());
        data.extend_from_slice(raw);
        let (mut a, mut b) = (1_u32, 0_u32);
        for &v in raw {
            a += u32::from(v);
            b += a;
        }
        data.extend(((b << 16) | a).to_be_bytes());
        let mut bad = png.clone();
        chunk(&mut png, *b"IDAT", &data);
        chunk(&mut png, *b"IEND", &[]);
        let (code, image) = decode(1 << 20, &png);
        assert_eq!(code, 0);
        assert!(!image.is_empty());
        assert_eq!(image, expected);
        data[7] ^= 1;
        chunk(&mut bad, *b"IDAT", &data);
        chunk(&mut bad, *b"IEND", &[]);
        assert_eq!(step(15, 1 << 20, &bad), (3, 0));
    }
}

#[test]
fn v2_image_operations_require_caller_buffers() {
    let bytes = fixture!("transparent.png");
    let mut result = 0;
    let input = bytes.as_ptr() as u64;
    let len = bytes.len() as u64;
    // SAFETY: live disjoint ranges. v1 must reject without descriptor access.
    unsafe {
        assert_eq!(call(1, 14, 0, 0, input, len, &raw mut result), 1);
        assert_eq!(call(2, 14, 0, 0, input, len, &raw mut result), 0);
    }
    let quote = result;
    let k = quote >> 32;
    assert_eq!(quote as u32, 2 | 2 << 16);
    assert!((1..4096).contains(&k));
    let mut scratch = vec![0_u32; (k as usize).div_ceil(4)];
    let mut pixels = [0_u8; 16];
    let desc = [
        pixels.as_mut_ptr() as u64,
        16,
        scratch.as_mut_ptr() as u64,
        k,
        quote,
    ];
    let grant = 262_144 + 16 + k as u32;
    // SAFETY: descriptor references initialized, exclusive caller storage.
    unsafe {
        assert_eq!(
            call(
                2,
                15,
                desc.as_ptr() as u64,
                grant,
                input,
                len,
                &raw mut result
            ),
            0
        );
    }
    assert_eq!(result, 16);
    assert_eq!(&pixels[..4], &[255, 1, 2, 0]);
}

#[test]
fn reject_invalid_v2_descriptors_without_writing_overlaps() {
    let bytes = fixture!("transparent.png");
    let input = bytes.as_ptr() as u64;
    let len = bytes.len() as u64;
    let (_, quote) = step(14, 0, bytes);
    let mut pixels = [123_u64; 128];
    let mut work = [456_u64; 128];
    let mut result = 77;
    let out = &raw mut result;
    let mut descriptor = [
        pixels.as_mut_ptr() as u64,
        16,
        work.as_mut_ptr() as u64,
        quote >> 32,
        quote,
    ];
    let address = descriptor.as_mut_ptr() as u64;
    let good = descriptor;
    // SAFETY: all declared spans are live. Invalid overlapping calls reject
    // without writes. Misaligned and overflowing descriptors must not be read.
    unsafe {
        for ptr in [address + 1, u64::MAX - 7, input, out as u64] {
            assert_eq!(call(2, 15, ptr, 1 << 20, input, len, out), 1);
            assert_eq!(result, 77);
        }
        for ptr in [input, out as u64, address, good[2]] {
            descriptor[0] = ptr;
            assert_eq!(
                call(2, 15, descriptor.as_ptr() as u64, 1 << 20, input, len, out),
                1
            );
            assert_eq!(result, 77);
        }
        descriptor = good;
        for ptr in [input, out as u64, address, good[0]] {
            descriptor[2] = ptr;
            assert_eq!(
                call(2, 15, descriptor.as_ptr() as u64, 1 << 20, input, len, out),
                1
            );
            assert_eq!(result, 77);
        }
        for (field, bad) in [
            (0, 0),
            (1, 15),
            (2, good[2] + 1),
            (3, good[3] - 1),
            (4, quote + 1),
        ] {
            descriptor = good;
            descriptor[field] = bad;
            result = 77;
            assert_eq!(
                call(2, 15, descriptor.as_ptr() as u64, 1 << 20, input, len, out),
                1
            );
            assert_eq!(result, 0);
        }
        for version in [0, 1, 3] {
            assert_eq!(call(version, 15, 8, 1 << 20, input, len, out), 1);
        }
    }
    assert_eq!(pixels, [123; 128]);
    assert_eq!(work, [456; 128]);
}

#[test]
fn same_area_swapped_dimensions_rejected_before_decode() {
    let bytes = fixture!("gray.jpg");
    let (_, quote) = step(14, 0, bytes);
    assert_eq!(quote as u32, 5 | 3 << 16);
    let mut pixels = [123_u8; 60];
    let mut work = [456_u32; 80];
    assert_eq!(quote >> 32, 320);
    let descriptor = [
        pixels.as_mut_ptr() as u64,
        60,
        work.as_mut_ptr() as u64,
        320,
        (quote & !0xffff_ffff) | 3 | (5 << 16),
    ];
    let mut result = 77;
    // SAFETY: disjoint live descriptor, result, input and writable buffers.
    let status = unsafe {
        call(
            2,
            15,
            descriptor.as_ptr() as u64,
            1 << 20,
            bytes.as_ptr() as u64,
            bytes.len() as u64,
            &raw mut result,
        )
    };
    assert_eq!((status, result), (1, 0));
    assert_eq!(pixels, [123; 60]);
    assert_eq!(work, [456; 80]);
}
