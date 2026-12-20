//! Centered chroma reconstruction, clamped to real sample edges rather than padded MCUs.
pub(super) fn sample(
    plane: &[u8],
    stride: usize,
    width: usize,
    height: usize,
    x: f64,
    y: f64,
) -> f64 {
    let x = x.clamp(0., (width - 1) as f64);
    let y = y.clamp(0., (height - 1) as f64);
    let (left, top) = (x as usize, y as usize);
    let row = |index: usize| {
        let start = f64::from(plane[index * stride + left]);
        let end = f64::from(plane[index * stride + (left + 1).min(width - 1)]);
        (end - start).mul_add(x.fract(), start)
    };
    let first = row(top);
    (row((top + 1).min(height - 1)) - first).mul_add(y.fract(), first) - 128.
}
pub(super) fn rgb(luma: u8, cb: f64, cr: f64) -> [u8; 4] {
    let y = f64::from(luma);
    let byte = |v: f64| (v + 0.5).floor().clamp(0., 255.) as u8;
    [
        byte(1.402_f64.mul_add(cr, y)),
        byte(0.714_136_f64.mul_add(-cr, 0.344_136_f64.mul_add(-cb, y))),
        byte(1.772_f64.mul_add(cb, y)),
        255,
    ]
}
