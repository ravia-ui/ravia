//! Convert padded component blocks to one tightly packed, complete RGBA raster.
use super::{
    image::{Result, BAD},
    jpeg_color, jpeg_idct,
    jpeg_markers::Frame,
};
pub(super) fn render(
    frame: &Frame,
    coeff: &[i32],
    samples: &mut [u8],
    out: &mut [u8],
) -> Result<()> {
    if out.len() != frame.size.bytes() || samples.len() != frame.total || coeff.len() != frame.total
    {
        return Err(BAD);
    }
    for c in &frame.comps[..frame.count] {
        let width = frame.x * c.h;
        for i in 0..frame.y * c.v * width {
            let src = c.base + i * 64;
            let dst = c.base + i / width * 64 * width + i % width * 8;
            jpeg_idct::inverse(
                &coeff[src..src + 64],
                &c.quant,
                &mut samples[dst..],
                width * 8,
            );
        }
    }
    let first = frame.comps[0];
    let w = frame.size.w.div_ceil(first.h);
    let h = frame.size.h.div_ceil(first.v);
    for (y, row) in out.chunks_exact_mut(frame.size.w * 4).enumerate() {
        for (x, pixel) in row.chunks_exact_mut(4).enumerate() {
            let luma = samples[y * frame.x * first.h * 8 + x];
            let rgba = if frame.count == 1 {
                [luma, luma, luma, 255]
            } else {
                let u = (x as f64 + 0.5) / first.h as f64 - 0.5;
                let v = (y as f64 + 0.5) / first.v as f64 - 0.5;
                let sample = |i: usize| {
                    jpeg_color::sample(&samples[frame.comps[i].base..], frame.x * 8, w, h, u, v)
                };
                jpeg_color::rgb(luma, sample(1), sample(2))
            };
            pixel.copy_from_slice(&rgba);
        }
    }
    Ok(())
}
