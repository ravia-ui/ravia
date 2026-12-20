//! Verify block grammar, distance history and the checksum boundary. Only miniz inflates.
use super::image::{Result, BAD, UNSUPPORTED};
struct Bits<'a> {
    data: &'a [u8],
    pos: usize,
}
impl Bits<'_> {
    fn take(&mut self, n: usize) -> Result<usize> {
        let mut v = 0;
        for shift in 0..n {
            let byte = *self.data.get(self.pos / 8).ok_or(BAD)?;
            v |= usize::from((byte >> (self.pos % 8)) & 1) << shift;
            self.pos += 1;
        }
        Ok(v)
    }
}
struct Tree {
    counts: [usize; 16],
    symbols: [u16; 288],
}
impl Tree {
    fn new(lengths: &[u8], codes: bool) -> Result<Self> {
        let mut counts = [0usize; 16];
        for &n in lengths {
            if n != 0 {
                counts[n as usize] += 1;
            }
        }
        let mut offsets = [0; 16];
        let mut left = 1usize;
        let mut used = 0;
        for i in 1..16 {
            offsets[i] = used;
            used += counts[i];
            left = (left * 2).checked_sub(counts[i]).ok_or(BAD)?;
        }
        if left != 0 && (codes || used > counts[1]) {
            return Err(BAD);
        }
        let mut symbols = [0; 288];
        for (i, &n) in lengths.iter().enumerate() {
            if n > 0 {
                let next = &mut offsets[n as usize];
                symbols[*next] = i as u16;
                *next += 1;
            }
        }
        Ok(Self { counts, symbols })
    }
    fn symbol(&self, b: &mut Bits) -> Result<usize> {
        let mut off = 0;
        let mut code = 0;
        for &count in &self.counts[1..] {
            code = code * 2 + b.take(1)?;
            if code < count {
                return Ok(self.symbols[off + code] as usize);
            }
            off += count;
            code -= count;
        }
        Err(BAD)
    }
}
fn dynamic(bits: &mut Bits) -> Result<(Tree, Tree)> {
    let literals = bits.take(5)? + 257;
    let distances = bits.take(5)? + 1;
    let code_count = bits.take(4)? + 4;
    if literals > 286 {
        return Err(BAD);
    }
    if distances > 30 {
        return Err(UNSUPPORTED);
    }
    let mut lengths = [0; 19];
    for &i in &[
        16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15,
    ][..code_count]
    {
        lengths[i] = bits.take(3)? as u8;
    }
    let tree = Tree::new(&lengths, true)?;
    let mut all = [0; 316];
    let mut i = 0;
    while i < literals + distances {
        let (value, run) = match tree.symbol(bits)? {
            x @ 0..=15 => (x as u8, 1),
            16 if i > 0 => (all[i - 1], 3 + bits.take(2)?),
            17 => (0, 3 + bits.take(3)?),
            18 => (0, 11 + bits.take(7)?),
            _ => return Err(BAD),
        };
        if i + run > literals + distances {
            return Err(BAD);
        }
        all[i..i + run].fill(value);
        i += run;
    }
    if all[256] == 0 {
        return Err(BAD);
    }
    Ok((
        Tree::new(&all[..literals], false)?,
        Tree::new(&all[literals..literals + distances], false)?,
    ))
}
fn fixed() -> Result<(Tree, Tree)> {
    let mut lengths = [8; 288];
    lengths[144..256].fill(9);
    lengths[256..280].fill(7);
    Ok((Tree::new(&lengths, false)?, Tree::new(&[5; 32], false)?))
}
fn compressed(
    bits: &mut Bits,
    literals: &Tree,
    distances: &Tree,
    mut out: usize,
    limit: usize,
    window: usize,
) -> Result<usize> {
    const BASE: [usize; 29] = [
        3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115,
        131, 163, 195, 227, 258,
    ];
    loop {
        match literals.symbol(bits)? {
            0..=255 => out += 1,
            256 => return Ok(out),
            x @ 257..=285 => {
                let i = x - 257;
                let len = BASE[i]
                    + bits.take(if i == 28 {
                        0
                    } else {
                        (i / 4).saturating_sub(1)
                    })?;
                let symbol = distances.symbol(bits)?;
                if symbol >= 30 {
                    return Err(BAD);
                }
                let extra = (symbol / 2).saturating_sub(1);
                let dist = if symbol < 4 {
                    symbol + 1
                } else {
                    1 + ((2 + symbol % 2) << extra) + bits.take(extra)?
                };
                if dist > out || dist > window {
                    return Err(BAD);
                }
                out += len;
            }
            _ => return Err(BAD),
        }
        if out > limit {
            return Err(BAD);
        }
    }
}

pub(super) fn check(data: &[u8], limit: usize, window: usize) -> Result<usize> {
    let mut b = Bits { data, pos: 16 };
    let mut out = 0;
    loop {
        let last = b.take(1)?;
        match b.take(2)? {
            0 => {
                b.pos = b.pos.next_multiple_of(8);
                let n = b.take(16)?;
                if b.take(16)? ^ n != 65535 {
                    return Err(BAD);
                }
                b.pos += 8 * n;
                out += n;
                if out > limit || b.pos > data.len() * 8 {
                    return Err(BAD);
                }
            }
            kind @ (1 | 2) => {
                let (l, d) = if kind == 1 {
                    fixed()?
                } else {
                    dynamic(&mut b)?
                };
                out = compressed(&mut b, &l, &d, out, limit, window)?;
            }
            _ => return Err(BAD),
        }
        if last == 1 {
            break;
        }
    }
    let end = b.pos.div_ceil(8) + 4;
    if out != limit || end > data.len() || data[end..].iter().any(|&v| v != 0) {
        return Err(BAD);
    }
    Ok(end)
}
