//! Canonical Huffman decoding with strict marker and one-bit fill boundaries.
use super::image::{Result, BAD};

#[derive(Clone, Copy)]
pub(super) struct Table<'a> {
    counts: &'a [u8],
    values: &'a [u8],
}
impl<'a> Table<'a> {
    pub const EMPTY: Self = Self {
        counts: &[],
        values: &[],
    };
    pub const fn missing(self) -> bool {
        self.values.is_empty()
    }
    pub fn read(data: &mut &'a [u8], ac: bool) -> Result<Self> {
        let counts = data.get(..16).ok_or(BAD)?;
        let mut left = 1usize;
        let mut total = 0;
        for &n in counts {
            total += n as usize;
            left = (left * 2).checked_sub(n as usize).ok_or(BAD)?;
        }
        if left == 0 || total == 0 || total > 256 {
            return Err(BAD);
        }
        let values = data.get(16..16 + total).ok_or(BAD)?;
        if values
            .iter()
            .any(|&v| if ac { v & 15 > 10 } else { v > 11 })
        {
            return Err(BAD);
        }
        *data = &data[16 + total..];
        Ok(Self { counts, values })
    }
}

pub(super) struct Bits<'a> {
    pub rest: &'a [u8],
    byte: u8,
    left: u8,
}
impl<'a> Bits<'a> {
    pub const fn new(data: &'a [u8]) -> Self {
        Self {
            rest: data,
            byte: 0,
            left: 0,
        }
    }
    pub fn read(&mut self, n: u8) -> Result<i32> {
        let mut v = 0;
        for _ in 0..n {
            if self.left == 0 {
                let (&b, tail) = self.rest.split_first().ok_or(BAD)?;
                self.rest = if b == 255 {
                    tail.strip_prefix(&[0]).ok_or(BAD)?
                } else {
                    tail
                };
                self.byte = b;
                self.left = 8;
            }
            self.left -= 1;
            v = (v << 1) | i32::from((self.byte >> self.left) & 1);
        }
        Ok(v)
    }
    pub fn symbol(&mut self, table: Table) -> Result<u8> {
        let mut code = 0;
        let mut offset = 0;
        for &count in table.counts {
            code = code * 2 + self.read(1)? as usize;
            let n = count as usize;
            if code < n {
                return Ok(table.values[offset + code]);
            }
            offset += n;
            code -= n;
        }
        Err(BAD)
    }
    pub fn signed(&mut self, n: u8) -> Result<i32> {
        if n == 0 {
            return Ok(0);
        }
        let v = self.read(n)?;
        Ok(if v < 1 << (n - 1) {
            v + 1 - (1 << n)
        } else {
            v
        })
    }
    pub fn align(&mut self) -> Result<()> {
        let n = self.left;
        if self.read(n)? != (1 << n) - 1 {
            return Err(BAD);
        }
        Ok(())
    }
    pub fn restart(&mut self, n: u8) -> Result<()> {
        self.align()?;
        self.rest = self.rest.strip_prefix(&[255]).ok_or(BAD)?;
        while let Some(tail) = self.rest.strip_prefix(&[255]) {
            self.rest = tail;
        }
        self.rest = self.rest.strip_prefix(&[208 + n]).ok_or(BAD)?;
        Ok(())
    }
}
