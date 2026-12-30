//! `#[repr(C)]` frame packet declarations, handles and status codes shared with C# (`Ravia` /
//! `Ravia.Gpu`), with their compile-time layout assertions and packet validation.
//!
//! [`abi::validate_frame_packet`] is the only path from a raw [`abi::FramePacket`] pointer to a
//! borrowed [`abi::ValidatedFramePacket`]. C exports, the engine context, panic translation and
//! Cargo feature policy belong to `ravia_native`, which re-exports these modules at their
//! original paths.

pub mod abi;
pub mod abi_m13;
pub mod abi_m14;
pub mod abi_m4b;
pub mod abi_m5a;
pub mod abi_m5a2;
pub mod abi_m5b1;
pub mod abi_m6c;
pub mod abi_m7a;
mod abi_memory_layout;
pub mod abi_surface;
mod abi_validate;
pub mod abi_video;
pub mod abi_viewport;
pub mod abi_visual;
pub mod direction;
pub mod text_request;

pub use direction::resolve_node_rtl;
pub use text_request::ExtTextRequest;

#[cfg(test)]
mod tests;
#[cfg(test)]
mod tests_canvas;
#[cfg(test)]
mod tests_decode;
#[cfg(test)]
mod tests_m13;
#[cfg(test)]
mod tests_m14;
#[cfg(test)]
mod tests_m4b;
#[cfg(test)]
mod tests_m5a;
#[cfg(test)]
mod tests_m5a2;
#[cfg(test)]
mod tests_m5b1;
#[cfg(test)]
mod tests_m6c;
#[cfg(test)]
mod tests_m8b;
#[cfg(test)]
mod tests_m9_abi;
#[cfg(test)]
mod tests_motion;
#[cfg(test)]
mod tests_support;
#[cfg(test)]
mod tests_tables;
