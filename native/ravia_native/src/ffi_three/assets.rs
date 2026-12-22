//! Scalar ABI for bounded Three loader jobs.
mod image;
mod image_jpeg;
mod image_png;
mod image_rows;
mod image_storage;
mod jpeg_color;
mod jpeg_entropy;
mod jpeg_idct;
mod jpeg_markers;
mod jpeg_planes;
mod jpeg_progressive;
mod jpeg_scans;
mod png_structure;
use ravia_three::loaders::{acquire, create};

/// Executes one versioned document operation. Copy operations accept null/0 size queries.
///
/// # Safety
/// Caller provides a writable aligned result and disjoint, live, readable (4/10/11)
/// or writable (3/7/12) storage for exactly len bytes until return. No input retention.
/// Image ABI v2 only: op 14 inspects immutable input and returns u16 width,
/// u16 height, u32 scratch bytes. Op 15 handle must address an aligned,
/// initialized readable [u64; 5] (pixels, byte count, workspace, scratch bytes,
/// inspect result) whenever structurally valid, even if other fields are invalid.
/// Input and each buffer occupy one live, initialized, nonmoving allocation.
/// Caller grants exclusive write access to pixels and workspace on valid calls.
/// Invalid overlap is rejected before slice construction or writes. The result
/// may be untouched if disjointness cannot be established. On success 0/8/16/24
/// the result is the pixel byte count. No ownership transfer or pointer retention.
#[no_mangle]
pub unsafe extern "C" fn ravia_three_asset_step(
    version: u32,
    op: u32,
    handle: u64,
    index: u32,
    ptr: u64,
    len: u64,
    result: *mut u64,
) -> i32 {
    if result.is_null() || !result.is_aligned() {
        return 1;
    }
    if matches!(op, 14 | 15) {
        // SAFETY: image operations use the caller contract above.
        return unsafe { image_storage::dispatch(version, op, handle, index, ptr, len, result) };
    }
    // SAFETY: caller guarantees a live aligned result for this call.
    unsafe {
        result.write(0);
    }
    if version != 1 || len > 128 << 20 || ptr.checked_add(len).is_none() || ptr > usize::MAX as u64
    {
        return 1;
    }
    let n = len as usize;
    let p = ptr as *mut u8;
    let outcome = std::panic::catch_unwind(|| {
        if op == 1 && handle == 0 && ptr == 0 {
            return create(index, n).map_err(|e| e.0);
        }
        if op == 9 && (ptr != 0 || n != 0) {
            return Err(1);
        }
        let Some(lease) = acquire(handle, op).map_err(|e| e.0)? else {
            return Ok(0);
        };
        let mut input = &[][..];
        let mut output = &mut [][..];
        match op {
            4 | 10 | 11 if !p.is_null() && n != 0 => {
                // SAFETY: non-null bounded input remains readable by caller contract.
                input = unsafe { std::slice::from_raw_parts(p, n) };
            }
            3 | 7 | 12 if !p.is_null() && n != 0 => {
                // SAFETY: caller promises exclusive access to this bounded destination.
                output = unsafe { std::slice::from_raw_parts_mut(p, n) };
            }
            2 | 3 | 5..=9 | 12 | 13 if ptr == 0 && n == 0 => {}
            _ => return Err(1),
        }
        lease
            .step(op, index as usize, input, output)
            .map(|v| v as u64)
            .map_err(|e| e.0)
    });
    match outcome {
        Ok(Ok(value)) => {
            // SAFETY: same live result as above.
            unsafe {
                result.write(value);
            }
            0
        }
        Ok(Err(code)) => code,
        Err(_) => 7,
    }
}

#[cfg(test)]
mod tests {
    use super::ravia_three_asset_step as call;

    #[test]
    fn preflight_and_copy_contract() {
        let mut result = 0;
        let mut root = *br#"{"asset":{"version":"2.0"},"buffers":[{"uri":"a","byteLength":3}]}"#;
        let mut dest = [0_u8; 8];
        // SAFETY: all non-empty buffers are live and disjoint from result. Null
        // result and overflowing address cases must be rejected before access.
        unsafe {
            assert_eq!(call(1, 1, 0, 0, 0, 0, std::ptr::null_mut()), 1);
            assert_eq!(call(2, 1, 0, 0, 0, 0, &raw mut result), 1);
            assert_eq!(call(1, 1, 0, 0, 0, 1 << 20, &raw mut result), 0);
            let h = result;
            assert_ne!(h, 0);
            let out = dest.as_mut_ptr() as u64;
            assert_eq!(call(1, 9, h, 0, out, 8, &raw mut result), 1);
            assert_eq!(call(1, 11, h, 0, u64::MAX, 2, &raw mut result), 1);
            assert_eq!(call(1, 11, h, 0, 0, 0, &raw mut result), 1);
            assert_eq!(
                call(
                    1,
                    11,
                    h,
                    0,
                    root.as_mut_ptr() as u64,
                    root.len() as u64,
                    &raw mut result
                ),
                0
            );
            assert_eq!(call(1, 3, h, 0, 0, 0, &raw mut result), 0);
            assert_eq!(result, 8);
            assert_eq!(call(1, 3, h, 0, out, 8, &raw mut result), 0);
            assert_eq!(&dest, b"buffer\na");
            assert_eq!(call(1, 9, h, 0, 0, 0, &raw mut result), 0);
            assert_eq!(call(1, 2, h, 0, 0, 0, &raw mut result), 2);
            // Op 10 borrows its KTX2 input like op 11 (shares the single worker, so it runs here).
            assert_eq!(call(1, 1, 0, 0, 0, 1 << 20, &raw mut result), 0);
            let k = result;
            assert_eq!(call(1, 10, k, 15, 0, 0, &raw mut result), 1);
            let mut ktx2 = [0_u8; 96];
            let input = ktx2.as_mut_ptr() as u64;
            assert_eq!(call(1, 10, k, 15, input, 96, &raw mut result), 3);
            assert_eq!(call(1, 9, k, 0, 0, 0, &raw mut result), 0);
        }
    }
}

#[cfg(test)]
mod image_budget_tests;
#[cfg(test)]
mod image_tests;
#[cfg(test)]
mod jpeg_malformed_tests;
#[cfg(test)]
mod jpeg_reference_tests;
