//! Private image ABI v2. Addresses are validated before constructing any slices.
use super::image::{self, LIMIT};
use std::ops::Range;

fn extent(p: u64, len: u64) -> Option<Range<usize>> {
    let start = usize::try_from(p).ok()?;
    let size = usize::try_from(len).ok()?;
    if size > isize::MAX as usize {
        return None;
    }
    Some(start..start.checked_add(size)?)
}

fn overlaps(a: &Range<usize>, b: &Range<usize>) -> bool {
    a.start.max(b.start) < a.end.min(b.end)
}

/// # Safety
/// Caller supplies live aligned result and descriptor (when structurally valid),
/// immutable input, and initialized exclusive pixel and workspace spans per
/// `ravia_three_asset_step`. Invalid overlaps are rejected before writes or borrows.
pub(super) unsafe fn dispatch(
    version: u32,
    op: u32,
    handle: u64,
    index: u32,
    ptr: u64,
    len: u64,
    result: *mut u64,
) -> i32 {
    let (Some(slot), Some(input)) = (extent(result as u64, 8), extent(ptr, len)) else {
        return 1;
    };
    if overlaps(&slot, &input) {
        return 1;
    }
    let (dst, scratch, quote) = if version == 2 && op == 15 && handle != 0 {
        let Some(desc) = extent(handle, 40) else {
            return 1;
        };
        if desc.start % 8 != 0 || overlaps(&desc, &slot) || overlaps(&desc, &input) {
            return 1;
        }
        // SAFETY: v2 decoder caller guarantees five readable aligned initialized words.
        let [pixels, size, work, bytes, inspected] =
            unsafe { (desc.start as *const [u64; 5]).read() };
        let (Some(d), Some(w)) = (extent(pixels, size), extent(work, bytes)) else {
            return 1;
        };
        if [&slot, &input, &desc]
            .iter()
            .any(|r| overlaps(r, &d) || overlaps(r, &w))
            || overlaps(&d, &w)
        {
            return 1;
        }
        (d, w, inspected)
    } else {
        (0..0, 0..0, 0)
    };
    // SAFETY: provided result is writable, disjoint from all applicable ranges.
    unsafe {
        result.write(0);
    }
    if version != 2
        || ptr == 0
        || len == 0
        || (op == 14 && (handle != 0 || index & 0x7fff_ffff != 0))
    {
        return 1;
    }
    let cap = if index >> 31 == 0 {
        32 << 20
    } else {
        128 << 20
    };
    let grant = index & 0x7fff_ffff;
    if len > u64::from(cap / 4) || grant > cap || op == 15 && grant < 262_144 {
        return LIMIT;
    }
    if op == 15
        && (dst.start == 0
            || scratch.start == 0
            || scratch.start % 4 != 0
            || dst.is_empty()
            || scratch.is_empty())
    {
        return 1;
    }
    // SAFETY: caller provides immutable live input. No writable borrows yet.
    let bytes = unsafe { std::slice::from_raw_parts(input.start as *const u8, input.len()) };
    let outcome = std::panic::catch_unwind(|| {
        let plan = image::Plan::inspect(bytes, index)?;
        if op == 14 {
            return Ok((0, plan.quote()));
        }
        if grant < plan.required() {
            return Err(LIMIT);
        }
        if plan.quote() != quote || dst.len() != plan.size.bytes() || scratch.len() != plan.scratch
        {
            return Err(1);
        }
        // SAFETY: exact checked lengths, exclusive initialized writable ranges
        // live for this call and disjoint from input, result, descriptor and each other.
        let (out, work) = unsafe {
            (
                std::slice::from_raw_parts_mut(dst.start as *mut u8, dst.len()),
                std::slice::from_raw_parts_mut(scratch.start as *mut u8, scratch.len()),
            )
        };
        plan.decode(bytes, out, work)
            .map(|status| (status, dst.len() as u64))
    });
    match outcome {
        Ok(Ok((status, value))) => {
            // SAFETY: same checked result, no borrowed ranges survive.
            unsafe {
                result.write(value);
            }
            status
        }
        Ok(Err(code)) => code,
        Err(_) => 7,
    }
}
