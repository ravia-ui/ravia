//! PNG container and exact zlib accounting. Ancillary payloads stay compressed.
use super::{
    image::{Result, Size, BAD, LIMIT, UNSUPPORTED},
    image_rows, png_structure,
};
use miniz_oxide::inflate::{
    core::{
        decompress,
        inflate_flags::{
            TINFL_FLAG_COMPUTE_ADLER32, TINFL_FLAG_PARSE_ZLIB_HEADER,
            TINFL_FLAG_USING_NON_WRAPPING_OUTPUT_BUF,
        },
        DecompressorOxide,
    },
    TINFLStatus,
};

pub(super) struct Header<'a> {
    pub size: Size,
    pub depth: usize,
    pub color: u8,
    pub channels: usize,
    pub adam: bool,
    pub palette: &'a [u8],
    pub alpha: &'a [u8],
    compressed: usize,
    raw: usize,
    window: usize,
}

const fn crc_table() -> [u32; 256] {
    let mut table = [0; 256];
    let mut i = 0;
    while i < 256 {
        let mut v = i as u32;
        let mut j = 0;
        while j < 8 {
            v = (v >> 1) ^ if v & 1 == 1 { 0xedb8_8320 } else { 0 };
            j += 1;
        }
        table[i] = v;
        i += 1;
    }
    table
}
fn crc(data: &[u8]) -> u32 {
    const TABLE: [u32; 256] = crc_table();
    !data.iter().fold(u32::MAX, |acc, &v| {
        TABLE[((acc as u8) ^ v) as usize] ^ (acc >> 8)
    })
}
fn word(data: &[u8]) -> usize {
    u32::from_be_bytes([data[0], data[1], data[2], data[3]]) as usize
}
fn chunk<'a>(input: &mut &'a [u8], verify: bool) -> Result<(&'a [u8], &'a [u8])> {
    if input.len() < 12 {
        return Err(BAD);
    }
    let n = word(input);
    if n > input.len() - 12 {
        return Err(BAD);
    }
    let kind = &input[4..8];
    if verify
        && (!kind.iter().all(u8::is_ascii_alphabetic)
            || !kind[2].is_ascii_uppercase()
            || crc(&input[4..8 + n]) as usize != word(&input[8 + n..]))
    {
        return Err(BAD);
    }
    let data = &input[8..8 + n];
    *input = &input[n + 12..];
    Ok((kind, data))
}
fn parse(bytes: &[u8], max: usize) -> Result<Header<'_>> {
    let mut input = bytes.get(8..).ok_or(BAD)?;
    let (kind, ihdr) = chunk(&mut input, true)?;
    if kind != b"IHDR" || ihdr.len() != 13 {
        return Err(BAD);
    }
    let size = Size::checked(word(ihdr), word(&ihdr[4..]), max)?;
    let (depth, color) = (ihdr[8] as usize, ihdr[9]);
    let channels = match (color, depth) {
        (0, 1 | 2 | 4 | 8 | 16) | (3, 1 | 2 | 4 | 8) => 1,
        (2, 8 | 16) => 3,
        (4, 8 | 16) => 2,
        (6, 8 | 16) => 4,
        _ => return Err(BAD),
    };
    if ihdr[10] != 0 || ihdr[11] != 0 || ihdr[12] > 1 {
        return Err(BAD);
    }
    let mut h = Header {
        size,
        depth,
        color,
        channels,
        adam: ihdr[12] == 1,
        palette: &[],
        alpha: &[],
        compressed: 0,
        raw: 0,
        window: 0,
    };
    let mut z = [0; 2];
    let mut count = 1;
    let mut phase = 0;
    loop {
        count += 1;
        if count > 4096 {
            return Err(LIMIT);
        }
        let (tag, data) = chunk(&mut input, true)?;
        if phase == 1 && tag != b"IDAT" {
            phase = 2;
        }
        match tag {
            b"PLTE" => {
                if phase != 0
                    || !h.palette.is_empty()
                    || !h.alpha.is_empty()
                    || matches!(color, 0 | 4)
                    || data.is_empty()
                    || data.len() % 3 != 0
                    || data.len() > 768
                    || color == 3 && data.len() / 3 > 1 << depth
                {
                    return Err(BAD);
                }
                h.palette = data;
            }
            b"tRNS" => {
                if phase != 0 || !h.alpha.is_empty() {
                    return Err(BAD);
                }
                match color {
                    0 | 2 if data.len() == channels * 2 => {
                        if data
                            .chunks_exact(2)
                            .any(|p| usize::from(u16::from_be_bytes([p[0], p[1]])) >= 1 << depth)
                        {
                            return Err(BAD);
                        }
                    }
                    3 if !data.is_empty() && data.len() <= h.palette.len() / 3 => {}
                    _ => return Err(BAD),
                }
                h.alpha = data;
            }
            b"IDAT" => {
                if phase == 2 || color == 3 && h.palette.is_empty() {
                    return Err(BAD);
                }
                phase = 1;
                if h.compressed < 2 {
                    let n = (2 - h.compressed).min(data.len());
                    z[h.compressed..h.compressed + n].copy_from_slice(&data[..n]);
                }
                h.compressed += data.len();
            }
            b"IEND" if phase == 2 && data.is_empty() && input.is_empty() => break,
            b"IEND" | b"IHDR" => return Err(BAD),
            b"acTL" | b"fcTL" | b"fdAT" => return Err(UNSUPPORTED),
            _ if tag[0].is_ascii_uppercase() => return Err(UNSUPPORTED),
            _ => {}
        }
    }
    validate_stream(h, z)
}

fn validate_stream(mut h: Header<'_>, z: [u8; 2]) -> Result<Header<'_>> {
    if h.compressed < 6
        || z[0] & 15 != 8
        || z[0] >> 4 > 7
        || z[1] & 32 != 0
        || !u16::from_be_bytes(z).is_multiple_of(31)
    {
        return Err(BAD);
    }
    h.window = 1 << (8 + (z[0] >> 4));
    h.raw = image_rows::passes(&h)
        .map(|p| p.height * (1 + p.bytes))
        .sum();
    if h.window < 32768 && h.raw > h.window {
        return Err(UNSUPPORTED);
    }
    Ok(h)
}
pub(super) fn inspect(input: &[u8], max: usize) -> Result<(Size, usize)> {
    let h = parse(input, max)?;
    Ok((h.size, h.compressed + h.raw + 1))
}
pub(super) fn decode(
    bytes: &[u8],
    max: usize,
    out: &mut [u8],
    work: &mut [u8],
) -> Result<(Size, i32)> {
    let h = parse(bytes, max)?;
    let (data, raw) = work.split_at_mut_checked(h.compressed).ok_or(BAD)?;
    let mut pos = 0;
    let mut input = &bytes[8..];
    while !input.is_empty() {
        let (tag, payload) = chunk(&mut input, false)?;
        if tag == b"IDAT" {
            data[pos..pos + payload.len()].copy_from_slice(payload);
            pos += payload.len();
        }
    }
    let end = png_structure::check(data, h.raw, h.window)?;
    if raw.len() != h.raw + 1 {
        return Err(BAD);
    }
    let flags = TINFL_FLAG_PARSE_ZLIB_HEADER
        | TINFL_FLAG_USING_NON_WRAPPING_OUTPUT_BUF
        | TINFL_FLAG_COMPUTE_ADLER32;
    let (status, used, len) =
        decompress(&mut DecompressorOxide::new(), &data[..end], raw, 0, flags);
    if status != TINFLStatus::Done || used != end || len != h.raw {
        return Err(BAD);
    }
    image_rows::reconstruct(&h, &mut raw[..len], out)?;
    Ok((
        h.size,
        8 * i32::from(h.depth == 16) + 16 * i32::from(end < data.len()),
    ))
}
