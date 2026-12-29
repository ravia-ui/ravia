//! Packet declarations re-exported from [`ravia_frame::abi`], plus the unwind-safe barrier that
//! every C export of this crate returns through.

use std::panic::UnwindSafe;

pub use ravia_frame::abi::*;

/// Shared unwind-safe FFI barrier trapping panics and converting them to [`RaviaStatus::InternalPanic`].
pub fn ffi_catch<F>(f: F) -> RaviaStatus
where
    F: FnOnce() -> Result<(), RaviaStatus> + UnwindSafe,
{
    match std::panic::catch_unwind(f) {
        Ok(Ok(())) => RaviaStatus::Ok,
        Ok(Err(status)) => status,
        Err(_) => RaviaStatus::InternalPanic,
    }
}
