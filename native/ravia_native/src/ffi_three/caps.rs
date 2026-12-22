//! Asset capability query (plan F3a-3 K7/K9): which precompressed chains a renderer can sample.

use crate::abi::{ffi_catch, RaviaStatus};
use std::panic::AssertUnwindSafe;

/// Writes the renderer's sampling mask (bits 0 ASTC 4×4, 1 BC7, 2 ETC2 RGBA8, 3 RGBA8) and the
/// resync epoch it belongs to. Before a device is cached the mask is RGBA8 only. Thread-safe.
///
/// # Errors
/// [`RaviaStatus::NullPointer`] when a pointer is null or misaligned or the handle is invalid.
///
/// # Safety
/// `renderer` must be a live handle from `ravia_three_renderer_create`; `mask` and `epoch` must
/// be null or writable, aligned `u32`s.
#[no_mangle]
pub unsafe extern "C" fn ravia_three_asset_caps(
    renderer: u64,
    mask: *mut u32,
    epoch: *mut u32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if mask.is_null() || epoch.is_null() || !mask.is_aligned() || !epoch.is_aligned() {
            return Err(RaviaStatus::NullPointer);
        }
        let shared = super::shared_from_handle(renderer).map_err(|_| RaviaStatus::NullPointer)?;
        let (bits, resync) = shared.with_renderer(|r| r.asset_caps());
        // SAFETY: non-null aligned writable pointers (checked above, caller contract).
        unsafe {
            mask.write(bits);
            epoch.write(resync);
        }
        Ok(())
    }))
}

#[cfg(test)]
mod tests {
    use super::ravia_three_asset_caps as caps;
    use crate::abi::RaviaStatus;

    #[test]
    fn caps_report_rgba8_before_a_device_and_reject_bad_pointers() {
        let mut handle = std::ptr::null_mut();
        // SAFETY: valid out pointer; the handle is destroyed below.
        assert_eq!(
            unsafe { super::super::ravia_three_renderer_create(&raw mut handle) },
            RaviaStatus::Ok
        );
        let (mut mask, mut epoch) = (0_u32, 7_u32);
        // SAFETY: live handle and aligned out pointers; null cases are rejected before access.
        unsafe {
            assert_eq!(
                caps(handle as u64, &raw mut mask, &raw mut epoch),
                RaviaStatus::Ok
            );
            assert_eq!(
                caps(handle as u64, std::ptr::null_mut(), &raw mut epoch),
                RaviaStatus::NullPointer
            );
            assert_eq!(
                caps(handle as u64, &raw mut mask, std::ptr::null_mut()),
                RaviaStatus::NullPointer
            );
            assert_eq!(
                caps(0, &raw mut mask, &raw mut epoch),
                RaviaStatus::NullPointer
            );
            assert_eq!(
                super::super::ravia_three_renderer_destroy(handle),
                RaviaStatus::Ok
            );
        }
        assert_eq!((mask, epoch), (8, 0));
    }
}
