//! Dual-lane Rust FFI fixture for Ravia UI `M6b` (`uniffi 0.32` domain lane + `csbindgen` hot-path lane).

// `uniffi::setup_scaffolding!()` emits macro-generated doc comments exceeding pedantic paragraph length.
#![allow(clippy::too_long_first_doc_paragraph)]

uniffi::setup_scaffolding!();

/// Domain lane: nested structs, field-less & tagged enums, `Arc` session, `Result`, async + callback interface.
pub mod domain;

/// Hot-path C ABI lane: zero-GC byte/pixel slices, live allocation table, `[UnmanagedCallersOnly]` progress, panic guard.
pub mod hotpath;
