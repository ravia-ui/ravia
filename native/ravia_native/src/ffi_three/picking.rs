//! CPU-only BVHs. A read lock keeps the tree live throughout each query.
use super::{ffi_catch, RaviaStatus};
use ravia_three::bvh::Bvh;
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::RwLock;

static TREES: RwLock<[Option<(u64, Bvh)>; 64]> = RwLock::new([const { None }; 64]);
static NEXT: AtomicU64 = AtomicU64::new(1);

fn check<T>(ptr: *const T) -> Result<(), RaviaStatus> {
    if ptr.is_null() || !ptr.is_aligned() {
        return Err(RaviaStatus::NullPointer);
    }
    Ok(())
}

/// Builds an immutable local-space hierarchy. Zero handle on error.
///
/// # Safety
/// Caller provides aligned, disjoint slices of 3 * vertices floats, count indices and one output.
#[no_mangle]
pub unsafe extern "C" fn ravia_three_bvh_build(
    xyz: *const f32,
    vertices: u32,
    indices: *const u32,
    count: u32,
    handle: *mut u64,
) -> RaviaStatus {
    ffi_catch(|| {
        check(handle)?;
        // SAFETY: single validated caller output.
        unsafe { handle.write(0) };
        check(xyz)?;
        check(indices)?;
        if vertices > 1024 * 1024 || count > 3 * 1024 * 1024 {
            return Err(RaviaStatus::InvalidArgument);
        }
        // SAFETY: lengths capped before multiplication, caller owns readable buffers for this call.
        let tree = unsafe {
            Bvh::build(
                std::slice::from_raw_parts(xyz, vertices as usize * 3),
                std::slice::from_raw_parts(indices, count as usize),
            )
        }
        .ok_or(RaviaStatus::InvalidArgument)?;
        let mut trees = TREES.write().map_err(|_| RaviaStatus::InternalPanic)?;
        let slot = trees
            .iter_mut()
            .find(|s| s.is_none())
            .ok_or(RaviaStatus::OutOfMemory)?;
        let id = NEXT
            .fetch_update(Ordering::Relaxed, Ordering::Relaxed, |n| n.checked_add(1))
            .map_err(|_| RaviaStatus::OutOfMemory)?;
        *slot = Some((id, tree));
        drop(trees);
        // SAFETY: validated above.
        unsafe { handle.write(id) };
        Ok(())
    })
}

/// Writes ascending offsets only if the entire result fits.
///
/// # Safety
/// Caller provides aligned disjoint buffers for six ray floats, capacity offsets and one count.
/// Offsets may be null for a capacity of zero.
#[no_mangle]
pub unsafe extern "C" fn ravia_three_bvh_query(
    handle: u64,
    ray: *const f32,
    offsets: *mut u32,
    capacity: u32,
    required: *mut u32,
) -> RaviaStatus {
    ffi_catch(|| {
        check(required)?;
        // SAFETY: single validated caller output.
        unsafe { required.write(0) };
        check(ray)?;
        if capacity > 4096 {
            return Err(RaviaStatus::InvalidArgument);
        }
        let output = if capacity == 0 {
            &mut []
        } else {
            check(offsets)?;
            // SAFETY: caller provides capacity entries, length bounded above.
            unsafe { std::slice::from_raw_parts_mut(offsets, capacity as usize) }
        };
        let trees = TREES.read().map_err(|_| RaviaStatus::InternalPanic)?;
        let (_, tree) = trees
            .iter()
            .flatten()
            .find(|(id, _)| *id == handle)
            .ok_or(RaviaStatus::InvalidArgument)?;
        // SAFETY: the ray points to six aligned caller-owned floats.
        let n = tree
            .query(unsafe { &*ray.cast::<[f32; 6]>() }, output)
            .ok_or(RaviaStatus::InvalidArgument)?;
        drop(trees);
        // SAFETY: caller owns required and count is bounded by the triangle limit.
        unsafe { required.write(n as u32) };
        Ok(())
    })
}

/// Releases the exact handle once, after all active readers have finished.
#[no_mangle]
pub extern "C" fn ravia_three_bvh_release(handle: u64) -> RaviaStatus {
    ffi_catch(|| {
        let mut trees = TREES.write().map_err(|_| RaviaStatus::InternalPanic)?;
        let slot = trees
            .iter_mut()
            .find(|s| s.as_ref().is_some_and(|(id, _)| *id == handle))
            .ok_or(RaviaStatus::InvalidArgument)?;
        *slot = None;
        drop(trees);
        Ok(())
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn checks_and_generations() {
        let mut id = 1;
        let mut n = 1;
        let mut out = [12; 1];
        let ray = [0., 0., 1., 0., 0., -1.];
        let ids = [0; 3];
        // SAFETY: valid arrays, except deliberately null pointers and oversized lengths
        // rejected before slice construction.
        unsafe {
            assert_eq!(
                ravia_three_bvh_build(std::ptr::null(), 1, ids.as_ptr(), 3, &raw mut id),
                RaviaStatus::NullPointer
            );
            assert_eq!(id, 0);
            assert_eq!(
                ravia_three_bvh_build(ray.as_ptr(), u32::MAX, ids.as_ptr(), 3, &raw mut id),
                RaviaStatus::InvalidArgument
            );
            assert_eq!(
                ravia_three_bvh_build(ray.as_ptr(), 1, ids.as_ptr(), 3, &raw mut id),
                RaviaStatus::Ok
            );
            assert_eq!(
                ravia_three_bvh_query(id, ray.as_ptr(), std::ptr::null_mut(), 0, &raw mut n),
                RaviaStatus::Ok
            );
            assert_eq!(n, 1);
            assert_eq!(
                ravia_three_bvh_query(id, ray.as_ptr(), out.as_mut_ptr(), 1, &raw mut n),
                RaviaStatus::Ok
            );
            assert_eq!(out, [0]);
            assert_eq!(
                ravia_three_bvh_query(id, ray.as_ptr(), out.as_mut_ptr(), 4097, &raw mut n),
                RaviaStatus::InvalidArgument
            );
            assert_eq!(ravia_three_bvh_release(id), RaviaStatus::Ok);
            assert_eq!(ravia_three_bvh_release(id), RaviaStatus::InvalidArgument);
            assert_eq!(
                ravia_three_bvh_query(id, ray.as_ptr(), out.as_mut_ptr(), 1, &raw mut n),
                RaviaStatus::InvalidArgument
            );
            assert_eq!(n, 0);
        }
    }
}
