//! `EXT_meshopt_compression`. Compressed sources and fallback buffers stay immutable.
use super::{
    array, charge, check_cancel, number, optional, positive, reserved, Error, Result, Value,
};
use meshopt::ffi;
use std::sync::atomic::AtomicBool;

pub(super) const KEY: &str = "EXT_meshopt_compression";
pub(super) fn required(root: &Value) -> Result<bool> {
    Ok(array(root, "extensionsRequired")?.iter().any(|e| e == KEY))
}
fn align(n: usize) -> Result<usize> {
    n.checked_next_multiple_of(16).ok_or(Error::LIMIT)
}

struct Stream<'a> {
    src: &'a [u8],
    count: usize,
    stride: usize,
    tag: u8,
    filter: &'a str,
}
impl<'a> Stream<'a> {
    fn parse(v: &'a Value, buffers: &[&'a [u8]]) -> Result<Self> {
        let ext = &v["extensions"][KEY];
        let stride = positive(&ext["byteStride"])?;
        let count = positive(&ext["count"])?;
        if count.checked_mul(stride) != Some(positive(&v["byteLength"])?)
            || v.get("byteStride").is_some() && number(&v["byteStride"])? != stride
        {
            return Err(Error::ROOT);
        }
        let filter = ext
            .get("filter")
            .map_or(Ok("NONE"), |v| v.as_str().ok_or(Error::ROOT))?;
        let tag = match ext["mode"].as_str() {
            Some("ATTRIBUTES")
                if stride <= 256
                    && stride % 4 == 0
                    && match filter {
                        "NONE" | "EXPONENTIAL" => true,
                        "OCTAHEDRAL" => matches!(stride, 4 | 8),
                        "QUATERNION" => stride == 8,
                        _ => false,
                    } =>
            {
                0xa0
            }
            Some("TRIANGLES") if count % 3 == 0 && matches!(stride, 2 | 4) && filter == "NONE" => {
                0xe1
            }
            Some("INDICES") if matches!(stride, 2 | 4) && filter == "NONE" => 0xd1,
            _ => return Err(Error::ROOT),
        };
        let offset = optional(ext, "byteOffset")?;
        let length = positive(&ext["byteLength"])?;
        let src = buffers
            .get(number(&ext["buffer"])?)
            .and_then(|b| b.get(offset..))
            .and_then(|b| b.get(..length))
            .ok_or(Error::ROOT)?;
        if src[0] != tag {
            return Err(Error::ROOT);
        }
        Ok(Self {
            src,
            count,
            stride,
            tag,
            filter,
        })
    }
    fn decode(&self, dst: &mut [u8], left: &mut usize, stop: &AtomicBool) -> Result<()> {
        let Self {
            src,
            count,
            stride,
            tag,
            filter,
        } = *self;
        let width = if tag == 0xa0 { stride } else { 4 };
        let bytes = count.checked_mul(width).ok_or(Error::LIMIT)?;
        charge(left, bytes)?;
        let mut words = reserved::<u32>(bytes / 4)?;
        words.resize(bytes / 4, 0);
        let (p, n, out) = (src.as_ptr(), src.len(), words.as_mut_ptr().cast());
        check_cancel(stop)?;
        // SAFETY: checked stream header, legal count and stride, disjoint slices,
        // initialized u32-aligned output of count*width bytes. No pointer retention.
        let status = unsafe {
            if tag == 0xa0 {
                if ffi::meshopt_decodeVertexVersion(p, n) != 0 {
                    return Err(Error::ROOT);
                }
                ffi::meshopt_decodeVertexBuffer(out, count, width, p, n)
            } else {
                if ffi::meshopt_decodeIndexVersion(p, n) != 1 {
                    return Err(Error::ROOT);
                }
                if tag == 0xe1 {
                    ffi::meshopt_decodeIndexBuffer(out, count, 4, p, n)
                } else {
                    ffi::meshopt_decodeIndexSequence(out, count, 4, p, n)
                }
            }
        };
        #[cfg(test)]
        super::tests_meshopt::cancel_at(stop, 1);
        check_cancel(stop)?;
        if status != 0 {
            return Err(Error::ROOT);
        }
        let rotation = matches!(filter, "OCTAHEDRAL" | "QUATERNION");
        if rotation {
            validate_vectors(
                bytemuck::cast_slice(&words),
                stride,
                filter == "QUATERNION",
                false,
                stop,
            )?;
        }
        // SAFETY: successful attribute decode, legal stride and nonzero scales.
        // Reborrow after inspecting the initialized output.
        let out = words.as_mut_ptr().cast();
        unsafe {
            match filter {
                "OCTAHEDRAL" => ffi::meshopt_decodeFilterOct(out, count, stride),
                "QUATERNION" => ffi::meshopt_decodeFilterQuat(out, count, stride),
                "EXPONENTIAL" => ffi::meshopt_decodeFilterExp(out, count, stride),
                _ => {}
            }
        }
        #[cfg(test)]
        super::tests_meshopt::cancel_at(stop, 2);
        check_cancel(stop)?;
        if rotation {
            validate_vectors(
                bytemuck::cast_slice(&words),
                stride,
                filter == "QUATERNION",
                true,
                stop,
            )?;
        }
        if filter == "EXPONENTIAL" && words.iter().any(|&v| !f32::from_bits(v).is_finite()) {
            return Err(Error::ROOT);
        }
        if stride == 2 {
            for (to, &value) in dst.chunks_exact_mut(2).zip(&words) {
                to.copy_from_slice(&u16::try_from(value).map_err(|_| Error::ROOT)?.to_le_bytes());
            }
        } else {
            dst.copy_from_slice(bytemuck::cast_slice(&words));
        }
        drop(words);
        *left += bytes;
        check_cancel(stop)
    }
}

// Octahedral z encodes +1 in signed normalized form. Quaternion w
// replaces the bottom two scale bits with the omitted component index.
fn validate_vectors(
    bytes: &[u8],
    stride: usize,
    quaternion: bool,
    decoded: bool,
    stop: &AtomicBool,
) -> Result<()> {
    for (i, row) in bytes.chunks_exact(stride).enumerate() {
        if i % 4096 == 0 {
            check_cancel(stop)?;
        }
        let component = |k: usize| {
            if stride == 4 {
                i32::from(i8::from_ne_bytes([row[k]]))
            } else {
                i32::from(i16::from_le_bytes([row[k * 2], row[k * 2 + 1]]))
            }
        };
        let (x, y, z) = (component(0), component(1), component(2));
        let squared = |v: i32| i64::from(v) * i64::from(v);
        if decoded {
            let max = if stride == 4 { 127 } else { 32767 };
            let w = if quaternion { component(3) } else { 0 };
            let magnitude = x.abs().max(y.abs()).max(z.abs()).max(w.abs());
            // Four rounded signed-normalized lanes. Allow two units of
            // length error for nearest-integer conversion and SIMD rounding.
            let norm = squared(x) + squared(y) + squared(z) + squared(w);
            if magnitude == 0
                || magnitude > max
                || quaternion && !(squared(max - 2)..=squared(max + 2)).contains(&norm)
            {
                return Err(Error::ROOT);
            }
        } else {
            let scale = if quaternion { component(3) | 3 } else { z };
            // The omitted component is the largest. Before rounding, the
            // other three contribute <= 3/4 of unit squared length. In the
            // sqrt(2)*scale encoding each rounded lane can err by 1/2.
            let lower = |v: i32| squared((2 * v.abs() - 1).max(0));
            if quaternion && (scale < 7 || lower(x) + lower(y) + lower(z) > 6 * squared(scale)) {
                return Err(Error::ROOT);
            }
            if scale <= 0
                || scale & (scale + 1) != 0
                || x.abs() > scale
                || y.abs() > scale
                || z.abs() > scale
            {
                return Err(Error::ROOT);
            }
        }
    }
    Ok(())
}

pub(super) fn pack(
    root: &Value,
    buffers: &[&[u8]],
    left: &mut usize,
    stop: &AtomicBool,
) -> Result<Vec<u8>> {
    let views = array(root, "bufferViews")?;
    let compressed = || {
        views
            .iter()
            .enumerate()
            .filter(|(_, v)| v["extensions"].get(KEY).is_some())
    };
    let count = compressed().count();
    if count == 0 {
        return Ok(Vec::new());
    }
    if !array(root, "extensionsUsed")?.iter().any(|e| e == KEY) {
        return Err(Error::ROOT);
    }
    let mut total = 4 + count * 12;
    for (_, v) in compressed() {
        check_cancel(stop)?;
        total = align(total)?
            .checked_add(positive(&v["byteLength"])?)
            .ok_or(Error::LIMIT)?;
    }
    charge(left, total)?;
    let mut data = reserved(total)?;
    data.resize(total, 0);
    data[..4].copy_from_slice(&(count as u32).to_le_bytes());
    let mut end = 4 + count * 12;
    for (j, (i, v)) in compressed().enumerate() {
        let start = align(end)?;
        let length = positive(&v["byteLength"])?;
        end = start + length;
        for (k, n) in [i, start, length].iter().enumerate() {
            let at = 4 + j * 12 + k * 4;
            data[at..at + 4].copy_from_slice(&(*n as u32).to_le_bytes());
        }
        Stream::parse(v, buffers)
            .and_then(|stream| stream.decode(&mut data[start..end], left, stop))
            .map_err(|e| Error(e.0, "/bufferViews", Some(i)))?;
    }
    Ok(data)
}
pub(super) fn slice(data: &[u8], record: usize, view: usize, length: usize) -> Result<&[u8]> {
    let get = |i: usize| -> Result<usize> {
        let bytes = data.get(i..i + 4).ok_or(Error::ROOT)?;
        Ok(u32::from_le_bytes(bytes.try_into().map_err(|_| Error::ROOT)?) as usize)
    };
    let p = 4 + 12 * record;
    if record >= get(0)? || get(p)? != view || get(p + 8)? != length {
        return Err(Error::ROOT);
    }
    let offset = get(p + 4)?;
    data.get(offset..)
        .and_then(|b| b.get(..length))
        .ok_or(Error::ROOT)
}
