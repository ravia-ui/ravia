//! Checked accessor views. All offsets are relative to the declared buffer, never its padding.
use super::Value;
use super::{check_cancel, number, optional, positive, Error, Result};
use std::sync::atomic::AtomicBool;

#[derive(Clone, Copy)]
pub(super) struct View<'a> {
    pub bytes: &'a [u8],
    offset: usize,
    stride: usize,
}
impl<'a> View<'a> {
    pub fn new(v: &Value, buffers: &[&'a [u8]]) -> Result<Self> {
        let b = buffers.get(number(&v["buffer"])?).ok_or(Error::ROOT)?;
        let offset = optional(v, "byteOffset")?;
        let n = positive(&v["byteLength"])?;
        let stride = optional(v, "byteStride")?;
        if v.get("byteStride").is_some() && (!(4..=252).contains(&stride) || stride % 4 != 0) {
            return Err(Error::ROOT);
        }
        let bytes = b
            .get(offset..)
            .and_then(|b| b.get(..n))
            .ok_or(Error::ROOT)?;
        Ok(Self {
            bytes,
            offset,
            stride,
        })
    }

    pub fn decoded(v: &Value, bytes: &'a [u8]) -> Result<Self> {
        let stride = optional(v, "byteStride")?;
        if v.get("byteStride").is_some() && (!(4..=252).contains(&stride) || stride % 4 != 0) {
            return Err(Error::ROOT);
        }
        Ok(Self {
            bytes,
            stride,
            offset: 0,
        })
    }

    fn slice(self, offset: usize, count: usize, width: usize, align: usize) -> Result<Data<'a>> {
        let stride = if self.stride == 0 { width } else { self.stride };
        if stride < width
            || stride % align != 0
            || !offset.is_multiple_of(align)
            || !self.offset.is_multiple_of(align)
        {
            return Err(Error::ROOT);
        }
        let size = (count - 1)
            .checked_mul(stride)
            .and_then(|n| n.checked_add(width))
            .ok_or(Error::ROOT)?;
        let bytes = self
            .bytes
            .get(offset..)
            .and_then(|b| b.get(..size))
            .ok_or(Error::ROOT)?;
        Ok(Data { bytes, stride })
    }
}
#[derive(Clone, Copy)]
struct Data<'a> {
    bytes: &'a [u8],
    stride: usize,
}
impl Data<'_> {
    fn uint(self, index: usize) -> Result<usize> {
        let bytes = self
            .bytes
            .get(index.checked_mul(self.stride).ok_or(Error::ROOT)?..)
            .ok_or(Error::ROOT)?;
        match (self.stride, bytes) {
            (1, [a, ..]) => Ok(usize::from(*a)),
            (2, [a, b, ..]) => Ok(usize::from(u16::from_le_bytes([*a, *b]))),
            (4, [a, b, c, d, ..]) => Ok(u32::from_le_bytes([*a, *b, *c, *d]) as usize),
            _ => Err(Error::ROOT),
        }
    }
}
pub(super) struct Accessor {
    pub count: usize,
    pub kind: usize,
    pub lanes: usize,
    pub maximum: Option<usize>,
    pub max_joint: usize,
    pub columns: usize,
    pub normalized: bool,
    pub bounded: bool,
    pub timeline: bool,
    pub affine_count: usize,
}
fn view<'a>(v: &Value, views: &[View<'a>]) -> Result<View<'a>> {
    views
        .get(number(&v["bufferView"])?)
        .copied()
        .ok_or(Error::ROOT)
}
fn packed<'a>(
    v: &Value,
    views: &[View<'a>],
    count: usize,
    width: usize,
    align: usize,
) -> Result<Data<'a>> {
    let source = view(v, views)?;
    if source.stride != 0 {
        return Err(Error::ROOT);
    }
    source.slice(optional(v, "byteOffset")?, count, width, align)
}
impl Accessor {
    pub fn new(v: &Value, views: &[View<'_>], stop: &AtomicBool, work: &mut usize) -> Result<Self> {
        let count = positive(&v["count"])?;
        super::charge(work, count)?;
        let Layout {
            cols,
            kind,
            lanes,
            width,
            align,
            normalized,
        } = layout(v)?;
        let offset = optional(v, "byteOffset")?;
        let mut strided = false;
        let base = if v.get("bufferView").is_some() {
            let src = view(v, views)?;
            strided = src.stride != 0;
            Some(src.slice(offset, count, width, align)?)
        } else {
            if offset != 0 {
                return Err(Error::ROOT);
            }
            None
        };
        let sparse = if let Some(s) = v.get("sparse") {
            let n = positive(&s["count"])?;
            if n > count {
                return Err(Error::ROOT);
            }
            let k = match number(&s["indices"]["componentType"])? {
                5121 => 1,
                5123 => 2,
                5125 => 4,
                _ => return Err(Error::ROOT),
            };
            let ids = packed(&s["indices"], views, n, k, k)?;
            let values = packed(&s["values"], views, n, width, align)?;
            Some((n, ids, values))
        } else {
            None
        };
        let unsigned = lanes == 1 && matches!(kind, 5121 | 5123 | 5125) && !strided;
        let mut maximum = unsigned.then_some(0);
        let mut cursor = 0;
        let mut bounds = Bounds::default();
        for i in 0..count {
            if i % 4096 == 0 {
                check_cancel(stop)?;
            }
            let mut item = base.map(|data| (data, i));
            if let Some((n, ids, values)) = sparse {
                if cursor < n {
                    let id = ids.uint(cursor)?;
                    if id < i || id >= count {
                        return Err(Error::ROOT);
                    }
                    if id == i {
                        item = Some((values, cursor));
                        cursor += 1;
                    }
                }
            }
            if let (Some((data, j)), Some(max)) = (item, &mut maximum) {
                *max = (*max).max(data.uint(j)?);
            }
            if kind == 5126 {
                bounds.add(item, width)?;
            } else if lanes <= 4 && kind <= 5123 {
                bounds.add_integer(item, kind, lanes)?;
            }
        }
        if sparse.is_some_and(|(n, _, _)| n != cursor) {
            return Err(Error::ROOT);
        }
        Ok(Self {
            count,
            kind,
            lanes,
            maximum,
            normalized,
            max_joint: if lanes == 4 && matches!(kind, 5121 | 5123) {
                bounds.high[..4].iter().copied().fold(0.0, f32::max) as usize
            } else {
                0
            },
            columns: cols,
            bounded: bounds.matches(v, lanes),
            timeline: bounds.increasing,
            affine_count: bounds.affine_count,
        })
    }
}

struct Layout {
    cols: usize,
    kind: usize,
    lanes: usize,
    width: usize,
    align: usize,
    normalized: bool,
}
fn layout(v: &Value) -> Result<Layout> {
    let kind = number(&v["componentType"])?;
    let size = match kind {
        5120 | 5121 => 1,
        5122 | 5123 => 2,
        5125 | 5126 => 4,
        _ => return Err(Error::ROOT),
    };
    let (cols, rows): (usize, usize) = match v["type"].as_str() {
        Some("SCALAR") => (1, 1),
        Some("VEC2") => (1, 2),
        Some("VEC3") => (1, 3),
        Some("VEC4") => (1, 4),
        Some("MAT2") => (2, 2),
        Some("MAT3") => (3, 3),
        Some("MAT4") => (4, 4),
        _ => return Err(Error::ROOT),
    };
    let lanes = cols * rows;
    let width = if cols > 1 {
        (rows * size).next_multiple_of(4) * cols
    } else {
        rows * size
    };
    let align = if cols > 1 { 4 } else { size };
    let normalized = match v.get("normalized") {
        None => false,
        Some(n) => n.as_bool().ok_or(Error::ROOT)?,
    };
    if normalized && kind >= 5125 {
        return Err(Error::ROOT);
    }
    for key in ["min", "max"] {
        if let Some(values) = v.get(key) {
            let arr = values.as_array().ok_or(Error::ROOT)?;
            if arr.len() != lanes
                || arr
                    .iter()
                    .any(|x| x.as_f64().is_none_or(|f| f.abs() > f64::from(f32::MAX)))
            {
                return Err(Error::ROOT);
            }
        }
    }
    if let (Some(lo), Some(hi)) = (v["min"].as_array(), v["max"].as_array()) {
        if lo.iter().zip(hi).any(|(l, h)| l.as_f64() > h.as_f64()) {
            return Err(Error::ROOT);
        }
    }
    Ok(Layout {
        cols,
        kind,
        lanes,
        width,
        align,
        normalized,
    })
}

// Effective values include zero-initialized elements and sparse replacements.
struct Bounds {
    low: [f32; 16],
    high: [f32; 16],
    increasing: bool,
    affine_count: usize,
}
impl Default for Bounds {
    fn default() -> Self {
        Self {
            low: [f32::INFINITY; 16],
            high: [f32::NEG_INFINITY; 16],
            increasing: true,
            affine_count: 0,
        }
    }
}
impl Bounds {
    fn add(&mut self, item: Option<(Data<'_>, usize)>, width: usize) -> Result<()> {
        let bytes = if let Some((data, index)) = item {
            let offset = index * data.stride;
            data.bytes.get(offset..offset + width).ok_or(Error::ROOT)?
        } else {
            &[0; 64][..width]
        };
        let mut affine = width == 64;
        for (i, word) in bytes.chunks_exact(4).enumerate() {
            if i % 4 == 3 {
                affine &= if i == 15 {
                    word == 1.0_f32.to_le_bytes()
                } else {
                    word == 0.0_f32.to_le_bytes() || word == (-0.0_f32).to_le_bytes()
                };
            }
            let value = f32::from_le_bytes(word.try_into().map_err(|_| Error::ROOT)?);
            if !value.is_finite() {
                return Err(Error::ROOT);
            }
            self.increasing &= value >= 0.0 && value > self.high[i];
            self.low[i] = self.low[i].min(value);
            self.high[i] = self.high[i].max(value);
        }
        self.affine_count += usize::from(affine);
        Ok(())
    }
    fn add_integer(
        &mut self,
        item: Option<(Data<'_>, usize)>,
        kind: usize,
        lanes: usize,
    ) -> Result<()> {
        let size = if kind <= 5121 { 1 } else { 2 };
        let data = if let Some((d, i)) = item {
            d.bytes.get(i * d.stride..).ok_or(Error::ROOT)?
        } else {
            &[0; 8]
        };
        for (i, p) in data.chunks_exact(size).take(lanes).enumerate() {
            let v = match kind {
                5120 => f32::from(i8::from_ne_bytes([p[0]])),
                5121 => f32::from(p[0]),
                5122 => f32::from(i16::from_le_bytes([p[0], p[1]])),
                _ => f32::from(u16::from_le_bytes([p[0], p[1]])),
            };
            self.low[i] = self.low[i].min(v);
            self.high[i] = self.high[i].max(v);
        }
        Ok(())
    }
    fn matches(&self, v: &Value, n: usize) -> bool {
        [("min", self.low), ("max", self.high)]
            .iter()
            .all(|(key, values)| {
                (0..n).all(|i| {
                    v[*key][i].as_f64().is_some_and(|x| {
                        (x as f32).to_bits() == values[i].to_bits()
                            || (x == 0.0 && values[i] == 0.0)
                    })
                })
            })
    }
}
