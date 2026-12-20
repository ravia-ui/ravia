//! JPEG frame layout, immutable per-component quantizers and scan script.
use super::{
    image::{Result, Size, BAD, UNSUPPORTED},
    jpeg_entropy::Table,
};

#[derive(Clone, Copy)]
pub(super) struct Component {
    pub id: u8,
    pub h: usize,
    pub v: usize,
    pub base: usize,
    pub q: usize,
    pub quant: [u16; 64],
}
impl Default for Component {
    fn default() -> Self {
        Self {
            id: 0,
            h: 0,
            v: 0,
            base: 0,
            q: 0,
            quant: [0; 64],
        }
    }
}
pub(super) struct Frame {
    pub size: Size,
    pub kind: u8,
    pub count: usize,
    pub comps: [Component; 3],
    pub x: usize,
    pub y: usize,
    pub total: usize,
    levels: [[u8; 64]; 3],
}
pub(super) struct Tables<'a> {
    pub dc: [Table<'a>; 4],
    pub ac: [Table<'a>; 4],
    quant: [[u16; 64]; 4],
    wide: [bool; 4],
    pub interval: usize,
    pub jfif: bool,
    pub transform: Option<u8>,
}
impl<'a> Tables<'a> {
    pub const fn new() -> Self {
        Self {
            dc: [Table::EMPTY; 4],
            ac: [Table::EMPTY; 4],
            quant: [[0; 64]; 4],
            wide: [false; 4],
            interval: 0,
            jfif: false,
            transform: None,
        }
    }
    pub fn update(&mut self, marker: u8, mut data: &'a [u8]) -> Result<()> {
        match marker {
            196 | 219 => {
                if data.is_empty() {
                    return Err(BAD);
                }
                while let Some((&selector, tail)) = data.split_first() {
                    let i = usize::from(selector & 15);
                    if i > 3 || selector >> 4 > 1 {
                        return Err(BAD);
                    }
                    let high = selector >= 16;
                    data = tail;
                    if marker == 196 {
                        let dst = if high { &mut self.ac } else { &mut self.dc };
                        dst[i] = Table::read(&mut data, high)?;
                    } else {
                        self.wide[i] = high;
                        for value in &mut self.quant[i] {
                            let (&a, tail) = data.split_first().ok_or(BAD)?;
                            data = tail;
                            *value = if high {
                                let (&b, tail) = data.split_first().ok_or(BAD)?;
                                data = tail;
                                u16::from_be_bytes([a, b])
                            } else {
                                u16::from(a)
                            };
                            if *value == 0 {
                                return Err(BAD);
                            }
                        }
                    }
                }
            }
            221 if data.len() == 2 => {
                self.interval = usize::from(u16::from_be_bytes([data[0], data[1]]));
            }
            224 if data.starts_with(b"JFIF\0") => {
                if data.len() < 14
                    || self.jfif
                    || data.len() != 14 + 3 * usize::from(data[12]) * usize::from(data[13])
                {
                    return Err(BAD);
                }
                self.jfif = true;
            }
            238 if data.starts_with(b"Adobe") => {
                if data.len() != 12 || self.transform.is_some() {
                    return Err(BAD);
                }
                self.transform = Some(data[11]);
            }
            224..=239 | 254 => {}
            193..=207 | 220 | 222 | 223 => return Err(UNSUPPORTED),
            _ => return Err(BAD),
        }
        Ok(())
    }
}

#[derive(Clone, Copy)]
pub(super) struct Scan {
    pub ids: [usize; 3],
    pub n: usize,
    pub dc: [usize; 3],
    pub ac: [usize; 3],
    pub start: usize,
    pub end: usize,
    pub hi: u8,
    pub lo: u8,
}
impl Frame {
    pub fn parse(kind: u8, data: &[u8], max: usize) -> Result<Self> {
        if data.len() < 6 {
            return Err(BAD);
        }
        if data[0] != 8 {
            return Err(UNSUPPORTED);
        }
        let size = Size::checked(
            usize::from(u16::from_be_bytes([data[3], data[4]])),
            usize::from(u16::from_be_bytes([data[1], data[2]])),
            max,
        )?;
        let count = data[5] as usize;
        if count == 0 || data.len() != 6 + 3 * count {
            return Err(BAD);
        }
        if !matches!(count, 1 | 3) {
            return Err(UNSUPPORTED);
        }
        let mut comps = [Component::default(); 3];
        let mut units = 0;
        for (i, c) in data[6..].chunks_exact(3).enumerate() {
            let (h, v, q) = ((c[1] >> 4) as usize, (c[1] & 15) as usize, c[2] as usize);
            if !(1..=4).contains(&h)
                || !(1..=4).contains(&v)
                || q > 3
                || comps[..i].iter().any(|x| x.id == c[0])
            {
                return Err(BAD);
            }
            let max_factor = if count == 3 && i == 0 { 2 } else { 1 };
            if h > max_factor || v > max_factor {
                return Err(UNSUPPORTED);
            }
            comps[i] = Component {
                id: c[0],
                h,
                v,
                q,
                ..Component::default()
            };
            units += h * v;
        }
        let x = size.w.div_ceil(8 * comps[0].h);
        let y = size.h.div_ceil(8 * comps[0].v);
        let mut total = 0;
        for c in &mut comps[..count] {
            c.base = total;
            total += 64 * x * y * c.h * c.v;
        }
        debug_assert_eq!(total, 64 * x * y * units);
        Ok(Self {
            size,
            kind,
            count,
            comps,
            x,
            y,
            total,
            levels: [[255; 64]; 3],
        })
    }
    pub fn complete(&self, t: &Tables) -> Result<()> {
        if self.levels[..self.count].iter().any(|l| l[0] == 255) {
            return Err(BAD);
        }
        if self.count == 3 {
            let ids = self.comps.map(|c| c.id);
            if t.transform.is_some_and(|x| x != 1)
                || ids == *b"RGB"
                || !(t.jfif || t.transform == Some(1) || ids == [1, 2, 3])
            {
                return Err(UNSUPPORTED);
            }
        } else if t.transform.is_some_and(|x| x != 0) {
            return Err(UNSUPPORTED);
        }
        Ok(())
    }
    pub fn scan(&mut self, data: &[u8], tables: &Tables) -> Result<Scan> {
        let n = usize::from(*data.first().ok_or(BAD)?);
        if n == 0 || n > self.count || data.len() != 4 + 2 * n {
            return Err(BAD);
        }
        let params = &data[1 + 2 * n..];
        let (start, end, hi, lo) = (
            usize::from(params[0]),
            usize::from(params[1]),
            params[2] >> 4,
            params[2] & 15,
        );
        let progressive = self.kind == 194;
        if progressive {
            if start > end
                || end > 63
                || hi > 13
                || lo > 13
                || hi != 0 && hi != lo + 1
                || start == 0 && end != 0
                || start != 0 && n != 1
            {
                return Err(BAD);
            }
        } else if (start, end, hi, lo) != (0, 63, 0, 0) {
            return Err(BAD);
        }
        let mut scan = Scan {
            ids: [0; 3],
            n,
            dc: [0; 3],
            ac: [0; 3],
            start,
            end,
            hi,
            lo,
        };
        for j in 0..n {
            let i = self.comps[..self.count]
                .iter()
                .position(|component| component.id == data[1 + 2 * j])
                .ok_or(BAD)?;
            if j > 0 && i <= scan.ids[j - 1] {
                return Err(BAD);
            }
            let component = &mut self.comps[i];
            let sel = data[2 + 2 * j];
            let (dc, ac) = (usize::from(sel >> 4), usize::from(sel & 15));
            let max = if self.kind == 192 { 1 } else { 3 };
            if dc > max || ac > max {
                return Err(BAD);
            }
            if if start == 0 && hi == 0 {
                tables.dc[dc].missing()
            } else {
                dc != 0
            } {
                return Err(BAD);
            }
            if if end != 0 {
                tables.ac[ac].missing()
            } else {
                ac != 0
            } {
                return Err(BAD);
            }
            if component.quant[0] == 0 {
                if tables.quant[component.q][0] == 0 || self.kind == 192 && tables.wide[component.q]
                {
                    return Err(BAD);
                }
                component.quant = tables.quant[component.q];
            }
            let levels = &mut self.levels[i];
            if start != 0 && levels[0] == 255 {
                return Err(BAD);
            }
            for level in &mut levels[start..=end] {
                if *level != if hi == 0 { 255 } else { hi } {
                    return Err(BAD);
                }
                *level = lo;
            }
            scan.ids[j] = i;
            scan.dc[i] = dc;
            scan.ac[i] = ac;
        }
        Ok(scan)
    }
}
