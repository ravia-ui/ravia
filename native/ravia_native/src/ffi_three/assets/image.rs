//! Three-only asset operations. Never retain the caller's compressed bytes.
use super::{image_jpeg, image_png};

pub(super) type Result<T> = std::result::Result<T, i32>;
pub(super) const BAD: i32 = 3;
pub(super) const UNSUPPORTED: i32 = 4;
pub(super) const LIMIT: i32 = 5;

#[derive(Clone, Copy, Eq, PartialEq)]
pub(super) struct Size {
    pub w: usize,
    pub h: usize,
}
impl Size {
    pub const fn checked(w: usize, h: usize, max: usize) -> Result<Self> {
        if w == 0 || h == 0 {
            return Err(BAD);
        }
        if w > max || h > max {
            return Err(LIMIT);
        }
        Ok(Self { w, h })
    }
    pub const fn bytes(self) -> usize {
        self.w * self.h * 4
    }
}
pub(super) struct Plan {
    pub size: Size,
    pub scratch: usize,
    max: usize,
    png: bool,
}
impl Plan {
    pub(super) fn inspect(input: &[u8], index: u32) -> Result<Self> {
        let desktop = index >> 31 != 0;
        let max = if desktop { 4096 } else { 2048 };
        let cap = if desktop { 128 << 20 } else { 32 << 20 };
        let png = input.starts_with(b"\x89PNG\r\n\x1a\n");
        let (size, scratch) = if png {
            image_png::inspect(input, max)?
        } else if input.starts_with(&[255, 216]) {
            image_jpeg::inspect(input, max)?
        } else {
            return Err(BAD);
        };
        let bytes = (size.bytes() + 262_144).checked_add(scratch).ok_or(LIMIT)?;
        if bytes > cap {
            return Err(LIMIT);
        }
        Ok(Self {
            size,
            scratch,
            max,
            png,
        })
    }
    pub(super) const fn quote(&self) -> u64 {
        self.size.w as u64 | (self.size.h as u64) << 16 | (self.scratch as u64) << 32
    }
    pub(super) const fn required(&self) -> u32 {
        (self.size.bytes() + self.scratch + 262_144) as u32
    }
    pub(super) fn decode(&self, input: &[u8], output: &mut [u8], work: &mut [u8]) -> Result<i32> {
        let (actual, warnings) = if self.png {
            image_png::decode(input, self.max, output, work)?
        } else {
            (image_jpeg::decode(input, self.max, output, work)?, 0)
        };
        if actual != self.size {
            return Err(BAD);
        }
        Ok(warnings)
    }
}
