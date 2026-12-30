//! Pure, zero-dependency geometry primitives and deterministic overlay placement helpers
//! for Ravia UI.

#![forbid(unsafe_code)]

use std::mem::{align_of, offset_of, size_of};

pub mod overlay;
pub mod snap;

pub use snap::{snap_edge, snap_hairline, snap_rect, PhysicalRect};

#[cfg(test)]
mod tests;
#[cfg(test)]
mod tests_snap;

/// Computed global logical bounding box written back into `FrameArena` (`24` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq)]
pub struct LayoutBox {
    /// Global logical X coordinate.
    pub x: f32,
    /// Global logical Y coordinate.
    pub y: f32,
    /// Computed logical width.
    pub width: f32,
    /// Computed logical height.
    pub height: f32,
    /// Measured content width.
    pub content_width: f32,
    /// Measured content height.
    pub content_height: f32,
}

// Compile-time ABI layout parity assertions against C# `[StructLayout(LayoutKind.Sequential)]`.
const _: () = {
    assert!(size_of::<LayoutBox>() == 24);
    assert!(align_of::<LayoutBox>() == 4);
    assert!(offset_of!(LayoutBox, x) == 0);
    assert!(offset_of!(LayoutBox, y) == 4);
    assert!(offset_of!(LayoutBox, width) == 8);
    assert!(offset_of!(LayoutBox, height) == 12);
    assert!(offset_of!(LayoutBox, content_width) == 16);
    assert!(offset_of!(LayoutBox, content_height) == 20);
};
