//! In-place defiltering and straight-alpha reconstruction including Adam7.
use super::{
    image::{Result, BAD},
    image_png::Header,
};
pub(super) struct Pass {
    pub bytes: usize,
    pub height: usize,
    width: usize,
    x: usize,
    y: usize,
    dx: usize,
    dy: usize,
}
pub(super) fn passes(h: &Header) -> impl Iterator<Item = Pass> {
    let (w, height, bits) = (h.size.w, h.size.h, h.depth * h.channels);
    let steps: &'static [(usize, usize, usize, usize)] = if h.adam {
        &[
            (0, 0, 8, 8),
            (4, 0, 8, 8),
            (0, 4, 4, 8),
            (2, 0, 4, 4),
            (0, 2, 2, 4),
            (1, 0, 2, 2),
            (0, 1, 1, 2),
        ]
    } else {
        &[(0, 0, 1, 1)]
    };
    steps.iter().filter_map(move |&(x, y, dx, dy)| {
        if x >= w || y >= height {
            return None;
        }
        let width = (w - x).div_ceil(dx);
        Some(Pass {
            bytes: (width * bits).div_ceil(8),
            height: (height - y).div_ceil(dy),
            width,
            x,
            y,
            dx,
            dy,
        })
    })
}
fn paeth(a: u8, b: u8, c: u8) -> u8 {
    let left = i32::from(b) - i32::from(c);
    let up = i32::from(a) - i32::from(c);
    let diag = (left + up).abs();
    if left.abs() <= up.abs().min(diag) {
        a
    } else if up.abs() <= diag {
        b
    } else {
        c
    }
}
fn pixel(header: &Header, row: &[u8], x: usize) -> Result<[u8; 4]> {
    let mut raw = [0u16; 4];
    let mut samples = [255u8; 4];
    for i in 0..header.channels {
        let channel = x * header.channels + i;
        let depth = header.depth;
        raw[i] = match depth {
            16 => u16::from_be_bytes([row[channel * 2], row[channel * 2 + 1]]),
            8 => u16::from(row[channel]),
            _ => u16::from(
                (row[channel * depth / 8] >> (8 - depth - (channel * depth) % 8))
                    & ((1 << depth) - 1),
            ),
        };
        samples[i] = if depth == 16 {
            (raw[i] >> 8) as u8
        } else {
            (raw[i] * 255 / ((1 << depth) - 1)) as u8
        };
    }
    let transparent = !header.alpha.is_empty()
        && matches!(header.color, 0 | 2)
        && header
            .alpha
            .chunks_exact(2)
            .zip(raw)
            .all(|(entry, s)| entry == s.to_be_bytes());
    let alpha = if transparent { 0 } else { 255 };
    Ok(match header.color {
        0 => [samples[0], samples[0], samples[0], alpha],
        2 => [samples[0], samples[1], samples[2], alpha],
        3 => {
            let i = usize::from(raw[0]);
            let entry = header.palette.get(i * 3..i * 3 + 3).ok_or(BAD)?;
            [
                entry[0],
                entry[1],
                entry[2],
                header.alpha.get(i).copied().unwrap_or(255),
            ]
        }
        4 => [samples[0], samples[0], samples[0], samples[1]],
        _ => samples,
    })
}
pub(super) fn reconstruct(header: &Header, raw: &mut [u8], out: &mut [u8]) -> Result<()> {
    let bpp = (header.depth * header.channels).div_ceil(8);
    let mut at = 0;
    let mut pixels = 0;
    for pass in passes(header) {
        for y in 0..pass.height {
            let filter = raw[at];
            at += 1;
            for x in 0..pass.bytes {
                let i = at + x;
                let left = if x >= bpp { raw[i - bpp] } else { 0 };
                let above = if y > 0 { raw[i - 1 - pass.bytes] } else { 0 };
                let diagonal = if y > 0 && x >= bpp {
                    raw[i - 1 - pass.bytes - bpp]
                } else {
                    0
                };
                let delta = match filter {
                    0 => 0,
                    1 => left,
                    2 => above,
                    3 => u8::midpoint(left, above),
                    4 => paeth(left, above, diagonal),
                    _ => return Err(BAD),
                };
                raw[i] = raw[i].wrapping_add(delta);
            }
            for x in 0..pass.width {
                let i = ((pass.y + y * pass.dy) * header.size.w + pass.x + x * pass.dx) * 4;
                out[i..i + 4].copy_from_slice(&pixel(header, &raw[at..at + pass.bytes], x)?);
                pixels += 1;
            }
            at += pass.bytes;
        }
    }
    if pixels != header.size.w * header.size.h || at != raw.len() {
        return Err(BAD);
    }
    Ok(())
}
