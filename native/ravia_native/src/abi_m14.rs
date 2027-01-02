//! Software rendering declarations re-exported from [`ravia_frame::abi_m14`], plus the unified
//! engine capability query.

pub use ravia_frame::abi_m14::*;

/// Returns `true`: the unified `ravia_native` engine always compiles Ravia's built-in CPU
/// software renderer across desktop, iOS, and Android.
#[must_use]
pub const fn is_software_renderer_compiled() -> bool {
    true
}
