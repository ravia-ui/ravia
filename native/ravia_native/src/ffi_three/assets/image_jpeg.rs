//! Single-frame Huffman JPEG, with a nonallocating inspection pass and caller-owned planes.
use super::{
    image::{Result, Size, BAD, LIMIT, UNSUPPORTED},
    jpeg_markers::{Frame, Tables},
    jpeg_planes, jpeg_scans,
};

fn skip_entropy(mut data: &[u8]) -> Result<&[u8]> {
    loop {
        let i = data.iter().position(|&b| b == 255).ok_or(BAD)?;
        data = &data[i..];
        match data.get(1) {
            Some(0 | 208..=215) => data = &data[2..],
            Some(255) => data = &data[1..],
            Some(_) => return Ok(data),
            None => return Err(BAD),
        }
    }
}

fn parse(mut input: &[u8], max: usize, mut coeff: Option<&mut [i32]>) -> Result<Frame> {
    input = input.strip_prefix(&[255, 216]).ok_or(BAD)?;
    let mut frame: Option<Frame> = None;
    let mut tables = Tables::new();
    let mut scans = 0;
    for _ in 1..4096 {
        input = input.strip_prefix(&[255]).ok_or(BAD)?;
        while let Some(tail) = input.strip_prefix(&[255]) {
            input = tail;
        }
        let (&tag, tail) = input.split_first().ok_or(BAD)?;
        input = tail;
        if tag == 217 {
            if !input.is_empty() {
                return Err(BAD);
            }
            let f = frame.ok_or(BAD)?;
            f.complete(&tables)?;
            return Ok(f);
        }
        if matches!(tag, 0 | 1 | 208..=216) || input.len() < 2 {
            return Err(BAD);
        }
        let n = usize::from(u16::from_be_bytes([input[0], input[1]]));
        let data = input.get(2..n).ok_or(BAD)?;
        input = &input[n..];
        match tag {
            192..=194 => {
                if frame.is_some() {
                    return Err(BAD);
                }
                frame = Some(Frame::parse(tag, data, max)?);
            }
            218 => {
                scans += 1;
                if scans > 64 {
                    return Err(LIMIT);
                }
                let f = frame.as_mut().ok_or(BAD)?;
                let s = f.scan(data, &tables)?;
                input = if let Some(dst) = coeff.as_deref_mut() {
                    jpeg_scans::read(input, f, &tables, s, dst)?
                } else {
                    skip_entropy(input)?
                };
            }
            195 | 197..=207 => return Err(UNSUPPORTED),
            _ => tables.update(tag, data)?,
        }
    }
    Err(LIMIT)
}
pub(super) fn inspect(input: &[u8], max: usize) -> Result<(Size, usize)> {
    let f = parse(input, max, None)?;
    Ok((f.size, f.total * 5))
}
pub(super) fn decode(input: &[u8], max: usize, output: &mut [u8], work: &mut [u8]) -> Result<Size> {
    let (coeff, samples) = work.split_at_mut(work.len() / 5 * 4);
    let coeff = bytemuck::try_cast_slice_mut::<u8, i32>(coeff).map_err(|_| BAD)?;
    coeff.fill(0);
    samples.fill(0);
    let f = parse(input, max, Some(coeff))?;
    if samples.len() != f.total {
        return Err(BAD);
    }
    jpeg_planes::render(&f, coeff, samples, output)?;
    Ok(f.size)
}
