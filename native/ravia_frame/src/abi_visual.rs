//! Exact `#[repr(C)]` ABI types and validation helpers for the post-layout GPU `VisualEffect`
//! side-table stored inside `FrameArena` (`ElementNode` stays `256` bytes).

use std::mem::{align_of, offset_of, size_of};

use crate::abi::{RaviaStatus, Style};

/// Maximum number of [`VisualEffect`] entries permitted in a single half-arena
/// (1-based 12-bit index `1..=4095`).
pub const MAX_VISUAL_EFFECTS: usize = 4095;

/// Bit shift of the 12-bit 1-based [`VisualEffect`] side-table index inside [`Style::flags`].
pub const STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT: u32 = 20;

/// Bitmask of the 12-bit 1-based [`VisualEffect`] side-table index inside [`Style::flags`].
pub const STYLE_FLAG_VISUAL_EFFECT_INDEX_MASK: u32 = 0xFFF0_0000;

/// Blittable post-layout GPU transform and opacity entry (`32` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, PartialEq)]
pub struct VisualEffect {
    /// Post-layout horizontal translation in logical points (offset `0`).
    pub translate_x: f32,
    /// Post-layout vertical translation in logical points (offset `4`).
    pub translate_y: f32,
    /// Post-layout horizontal scale factor around `origin_x` (offset `8`).
    pub scale_x: f32,
    /// Post-layout vertical scale factor around `origin_y` (offset `12`).
    pub scale_y: f32,
    /// Multiplicative subtree opacity in `[0, 1]` (offset `16`).
    pub opacity: f32,
    /// Clockwise 2D rotation in radians around `(origin_x, origin_y)` (offset `20`).
    pub rotation_radians: f32,
    /// Normalized horizontal pivot within the laid-out box (`0.5` = center, offset `24`).
    pub origin_x: f32,
    /// Normalized vertical pivot within the laid-out box (`0.5` = center, offset `28`).
    pub origin_y: f32,
}

impl Default for VisualEffect {
    fn default() -> Self {
        Self::IDENTITY
    }
}

impl VisualEffect {
    /// Identity visual effect (zero translation, unit scale, full opacity, zero rotation, center pivot).
    pub const IDENTITY: Self = Self {
        translate_x: 0.0,
        translate_y: 0.0,
        scale_x: 1.0,
        scale_y: 1.0,
        opacity: 1.0,
        rotation_radians: 0.0,
        origin_x: 0.5,
        origin_y: 0.5,
    };
}

impl Style {
    /// Extracts the 1-based [`VisualEffect`] side-table index (`0` = none, `1..=4095`) from [`Style::flags`] bits `20..=31`.
    #[must_use]
    pub const fn visual_effect_index(&self) -> u32 {
        (self.flags & STYLE_FLAG_VISUAL_EFFECT_INDEX_MASK) >> STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT
    }
}

/// Validates and builds a safe slice over the caller-supplied [`VisualEffect`] side-table pointer.
///
/// # Safety
/// When `count > 0`, the caller must guarantee `ptr` points to `count` valid, initialized
/// [`VisualEffect`] entries remaining alive for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if `count > MAX_VISUAL_EFFECTS`, or
/// [`RaviaStatus::NullPointer`] if `count > 0` and `ptr` is null or misaligned.
pub unsafe fn validate_visual_effects<'a>(
    ptr: *const VisualEffect,
    count: u32,
) -> Result<&'a [VisualEffect], RaviaStatus> {
    let len = count as usize;
    if len > MAX_VISUAL_EFFECTS {
        return Err(RaviaStatus::InvalidPacket);
    }
    if len == 0 {
        return Ok(&[]);
    }
    if ptr.is_null() || !(ptr as usize).is_multiple_of(align_of::<VisualEffect>()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned pointer and `len <= MAX_VISUAL_EFFECTS` verified above.
    Ok(unsafe { std::slice::from_raw_parts(ptr, len) })
}

const _: () = {
    assert!(size_of::<VisualEffect>() == 32);
    assert!(align_of::<VisualEffect>() == 4);
    assert!(offset_of!(VisualEffect, translate_x) == 0);
    assert!(offset_of!(VisualEffect, translate_y) == 4);
    assert!(offset_of!(VisualEffect, scale_x) == 8);
    assert!(offset_of!(VisualEffect, scale_y) == 12);
    assert!(offset_of!(VisualEffect, opacity) == 16);
    assert!(offset_of!(VisualEffect, rotation_radians) == 20);
    assert!(offset_of!(VisualEffect, origin_x) == 24);
    assert!(offset_of!(VisualEffect, origin_y) == 28);
};
