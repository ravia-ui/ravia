//! Software rendering declarations re-exported from [`ravia_frame::abi_m14`], plus the Cargo
//! feature policy that only the crate owning those features can evaluate.

pub use ravia_frame::abi_m14::*;

/// Returns `true` when Ravia's built-in CPU software renderer module is compiled into this binary.
#[must_use]
pub const fn is_software_renderer_compiled() -> bool {
    cfg!(any(
        all(
            feature = "software-renderer",
            not(any(target_os = "ios", target_os = "android"))
        ),
        feature = "mobile-software-renderer"
    ))
}
