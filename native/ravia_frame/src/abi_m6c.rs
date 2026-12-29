//! Exact `#[repr(C)]` ABI types, bitflag accessors, compile-time layout assertions, and `O(N)`
//! packet validators for `M6c.1a` (`NodeEffectExt`, `ExtraShadow`, `FRAME_FLAG_*`).

use std::mem::{align_of, offset_of, size_of};

use crate::abi::{ColorToken, FramePacket, RaviaStatus, LITERAL_PALETTE_SENTINEL, MAX_NODES};
use crate::abi_validate::ranges_overlap_or_wrap;

/// Maximum [`NodeEffectExt`] side-table entries per half-arena (`512 × 32 B = 16,384 B`).
pub const MAX_NODE_EFFECTS: usize = 512;

/// Maximum [`ExtraShadow`] side-table entries per half-arena (`512 × 24 B = 12,288 B`).
pub const MAX_EXTRA_SHADOWS: usize = 512;

/// Maximum extra outer shadows per node (`3` extra + `1` inline `Style.shadow_*` = `4` total).
pub const MAX_EXTRA_SHADOWS_PER_NODE: u8 = 3;

/// Maximum logical blur radius sigma clamped by the GPU blur pass.
pub const MAX_BLUR_RADIUS_PX: f32 = 128.0;

/// Maximum CSS Rec. 709 saturation multiplier clamped by the GPU backdrop composite pass.
pub const MAX_BACKDROP_SATURATION: f32 = 4.0;

/// [`FramePacket::frame_flags`] bit 0: OS `PrefersReducedTransparency` (or `ShouldDegradeGlass`).
///
/// When set, `BackdropFilter` nodes skip the GPU blur pass and paint their opaque/solid fallback.
pub const FRAME_FLAG_REDUCED_TRANSPARENCY: u32 = 1 << 0;

/// [`FramePacket::frame_flags`] bit 1: OS `PrefersHighContrast` or `InvertColors`.
pub const FRAME_FLAG_HIGH_CONTRAST: u32 = 1 << 1;

/// [`FramePacket::frame_flags`] bit 2: OS `PrefersReducedMotion`.
pub const FRAME_FLAG_REDUCED_MOTION: u32 = 1 << 2;

/// [`NodeEffectExt::flags`] bit 0: enables the Dual-Kawase `BackdropFilter` pass behind this node.
pub const NODE_EFFECT_FLAG_BACKDROP_ACTIVE: u16 = 1 << 0;

/// [`NodeEffectExt::flags`] bit 1: uses transparent decal border fade for foreground `blur-*`.
pub const NODE_EFFECT_FLAG_FOREGROUND_BLUR_DECAL: u16 = 1 << 1;

/// [`NodeEffectExt::flags`] bit 2: forces solid/fallback fill instead of live `BackdropFilter`.
pub const NODE_EFFECT_FLAG_BACKDROP_FALLBACK_SOLID: u16 = 1 << 2;

/// [`NodeEffectExt::flags`] bit 3: `backdrop_saturation` is explicitly set (disambiguates `0.0`
/// grayscale from zero-initialized unset default `1.0`).
pub const NODE_EFFECT_FLAG_HAS_BACKDROP_SATURATION: u16 = 1 << 3;

/// [`NodeEffectExt::flags`] bit 4: GPU-only Pass-2 overlay hoist for cross-route `HeroKey` flights.
///
/// Checked exclusively by `gpu/mod.rs` (`emit_subtree`) so `layout_cache` / `taffy` layout and
/// sibling geometry remain 100% unaffected.
pub const NODE_EFFECT_FLAG_HERO_OVERLAY: u16 = 1 << 4;

/// Blittable per-node filter, backdrop, multi-shadow range, and GPU-only Hero overlay metadata
/// (`32` bytes, align `4`).
///
/// Referenced via 1-based `FramePacket::node_effect_indices[node_idx]` (`0` = none,
/// `1..=512` => `node_effects[idx - 1]`), keeping [`crate::abi::ElementNode`] at `256` bytes.
#[repr(C)]
#[derive(Copy, Clone, Debug, PartialEq)]
pub struct NodeEffectExt {
    /// Logical backdrop blur sigma in points (`0.0` = disabled, clamped `[0, 128]`, offset `0`).
    pub backdrop_blur_px: f32,
    /// CSS Rec. 709 saturation multiplier (`[0, 4]`, read when `HAS_BACKDROP_SATURATION` is set, offset `4`).
    pub backdrop_saturation: f32,
    /// Logical foreground subtree blur sigma in points (`0.0` = disabled, clamped `[0, 128]`, offset `8`).
    pub foreground_blur_px: f32,
    /// Effect feature bitflags (`NODE_EFFECT_FLAG_*`, offset `12`).
    pub flags: u16,
    /// Zero-based start index into `FramePacket::extra_shadows` (offset `14`).
    pub extra_shadow_start: u16,
    /// Number of additional outer shadows (`0..=3`, painted in ascending order after inline `Style.shadow_*`, offset `16`).
    pub extra_shadow_count: u8,
    /// Number of analytic Gaussian inner shadows (`0..=3`, offset `17`).
    pub inner_shadow_count: u8,
    /// Zero-based start index into `FramePacket::inner_shadows` (offset `18`).
    pub inner_shadow_start: u16,
    /// Optional fallback fill color when `BackdropFilter` degrades under reduced transparency (offset `20`).
    pub backdrop_fallback_color: ColorToken,
    /// Zero-based start index into `FramePacket::fx_descriptors` (offset `28`).
    pub fx_descriptor_start: u16,
    /// Number of attached [`crate::abi_m13::GpuFxDescriptor`] layers (`0..=4`, offset `30`).
    pub fx_descriptor_count: u8,
    /// Optional 1-based index into `FramePacket::light_scenes` (`0` = none, `1..=16`, offset `31`).
    pub light_scene_index: u8,
}

impl Default for NodeEffectExt {
    fn default() -> Self {
        Self {
            backdrop_blur_px: 0.0,
            backdrop_saturation: 0.0,
            foreground_blur_px: 0.0,
            flags: 0,
            extra_shadow_start: 0,
            extra_shadow_count: 0,
            inner_shadow_count: 0,
            inner_shadow_start: 0,
            backdrop_fallback_color: ColorToken {
                palette_index: LITERAL_PALETTE_SENTINEL,
                reserved: 0,
                literal_rgba8: 0,
            },
            fx_descriptor_start: 0,
            fx_descriptor_count: 0,
            light_scene_index: 0,
        }
    }
}

impl NodeEffectExt {
    /// Returns `true` when this node requests a `BackdropFilter` effect (even if degraded to fallback).
    #[must_use]
    pub const fn is_backdrop_active(self) -> bool {
        (self.flags & NODE_EFFECT_FLAG_BACKDROP_ACTIVE) != 0
    }

    /// Returns `true` when foreground blur uses transparent decal border clamping.
    #[must_use]
    pub const fn is_foreground_blur_decal(self) -> bool {
        (self.flags & NODE_EFFECT_FLAG_FOREGROUND_BLUR_DECAL) != 0
    }

    /// Returns `true` when the node forces solid fallback instead of a live backdrop blur pass.
    #[must_use]
    pub const fn is_backdrop_fallback_solid(self) -> bool {
        (self.flags & NODE_EFFECT_FLAG_BACKDROP_FALLBACK_SOLID) != 0
    }

    /// Returns `true` when this node is GPU-hoisted into Pass 2 for a cross-route `HeroKey` flight.
    #[must_use]
    pub const fn is_hero_overlay(self) -> bool {
        (self.flags & NODE_EFFECT_FLAG_HERO_OVERLAY) != 0
    }

    /// Returns sanitized backdrop blur sigma in logical points (`[0.0, 128.0]`).
    #[must_use]
    pub const fn safe_backdrop_blur_px(self) -> f32 {
        if self.backdrop_blur_px.is_finite() && self.backdrop_blur_px > 0.0 {
            if self.backdrop_blur_px > MAX_BLUR_RADIUS_PX {
                MAX_BLUR_RADIUS_PX
            } else {
                self.backdrop_blur_px
            }
        } else {
            0.0
        }
    }

    /// Returns sanitized foreground blur sigma in logical points (`[0.0, 128.0]`).
    #[must_use]
    pub const fn safe_foreground_blur_px(self) -> f32 {
        if self.foreground_blur_px.is_finite() && self.foreground_blur_px > 0.0 {
            if self.foreground_blur_px > MAX_BLUR_RADIUS_PX {
                MAX_BLUR_RADIUS_PX
            } else {
                self.foreground_blur_px
            }
        } else {
            0.0
        }
    }

    /// Returns sanitized CSS Rec. 709 saturation multiplier (`1.0` when unset, `[0.0, 4.0]` when set).
    #[must_use]
    pub const fn safe_backdrop_saturation(self) -> f32 {
        if (self.flags & NODE_EFFECT_FLAG_HAS_BACKDROP_SATURATION) == 0 {
            return 1.0;
        }
        if self.backdrop_saturation.is_finite() {
            if self.backdrop_saturation < 0.0 {
                0.0
            } else if self.backdrop_saturation > MAX_BACKDROP_SATURATION {
                MAX_BACKDROP_SATURATION
            } else {
                self.backdrop_saturation
            }
        } else {
            1.0
        }
    }
}

/// Blittable additional outer drop shadow layer (`24` bytes, align `4`).
///
/// Up to `3` [`ExtraShadow`] entries may be attached per node via [`NodeEffectExt`], stacking in
/// back-to-front order on top of the inline `Style.shadow_*` layer (`4` outer shadows total).
#[repr(C)]
#[derive(Copy, Clone, Debug, PartialEq)]
pub struct ExtraShadow {
    /// Horizontal offset in logical points (offset `0`).
    pub offset_x: f32,
    /// Vertical offset in logical points (offset `4`).
    pub offset_y: f32,
    /// Gaussian blur radius in logical points (offset `8`).
    pub blur_px: f32,
    /// Spread expansion in logical points (offset `12`).
    pub spread_px: f32,
    /// Shadow color token (palette index or literal `0xRRGGBBAA`, offset `16`).
    pub color: ColorToken,
}

impl Default for ExtraShadow {
    fn default() -> Self {
        Self {
            offset_x: 0.0,
            offset_y: 0.0,
            blur_px: 0.0,
            spread_px: 0.0,
            color: ColorToken {
                palette_index: LITERAL_PALETTE_SENTINEL,
                reserved: 0,
                literal_rgba8: 0,
            },
        }
    }
}

/// Validates and builds a safe slice over `FramePacket::node_effects`.
///
/// # Safety
/// When `count > 0`, caller must guarantee `ptr` points to `count` initialized [`NodeEffectExt`]
/// values valid for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if `count > MAX_NODE_EFFECTS`, or
/// [`RaviaStatus::NullPointer`] if `count > 0` and `ptr` is null or misaligned.
pub unsafe fn validate_node_effects<'a>(
    ptr: *const NodeEffectExt,
    count: u32,
) -> Result<&'a [NodeEffectExt], RaviaStatus> {
    let len = count as usize;
    if len > MAX_NODE_EFFECTS {
        return Err(RaviaStatus::InvalidPacket);
    }
    if len == 0 {
        return Ok(&[]);
    }
    if ptr.is_null() || !(ptr as usize).is_multiple_of(align_of::<NodeEffectExt>()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned pointer and bounded `len` checked above.
    Ok(unsafe { std::slice::from_raw_parts(ptr, len) })
}

/// Validates and builds a safe slice over `FramePacket::extra_shadows`.
///
/// # Safety
/// When `count > 0`, caller must guarantee `ptr` points to `count` initialized [`ExtraShadow`]
/// values valid for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if `count > MAX_EXTRA_SHADOWS`, or
/// [`RaviaStatus::NullPointer`] if `count > 0` and `ptr` is null or misaligned.
pub unsafe fn validate_extra_shadows<'a>(
    ptr: *const ExtraShadow,
    count: u32,
) -> Result<&'a [ExtraShadow], RaviaStatus> {
    let len = count as usize;
    if len > MAX_EXTRA_SHADOWS {
        return Err(RaviaStatus::InvalidPacket);
    }
    if len == 0 {
        return Ok(&[]);
    }
    if ptr.is_null() || !(ptr as usize).is_multiple_of(align_of::<ExtraShadow>()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned pointer and bounded `len` checked above.
    Ok(unsafe { std::slice::from_raw_parts(ptr, len) })
}

/// Validates and builds a safe slice over `FramePacket::node_effect_indices` (`u16[node_count]`).
///
/// # Safety
/// When non-null and `node_count > 0`, caller must guarantee `ptr` points to `node_count`
/// initialized `u16` indices valid for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::NullPointer`] if `node_effect_count > 0` and `ptr` is null/misaligned,
/// or [`RaviaStatus::InvalidPacket`] if `node_count > MAX_NODES`.
pub unsafe fn validate_node_effect_indices<'a>(
    ptr: *const u16,
    node_count: usize,
    node_effect_count: usize,
) -> Result<&'a [u16], RaviaStatus> {
    if node_count > MAX_NODES {
        return Err(RaviaStatus::InvalidPacket);
    }
    if node_count == 0 {
        return Ok(&[]);
    }
    if ptr.is_null() {
        return if node_effect_count > 0 {
            Err(RaviaStatus::NullPointer)
        } else {
            Ok(&[])
        };
    }
    if !(ptr as usize).is_multiple_of(align_of::<u16>()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned pointer and bounded `node_count` checked above.
    Ok(unsafe { std::slice::from_raw_parts(ptr, node_count) })
}

/// Validates every [`NodeEffectExt`] entry's `extra_shadow_count <= 3` and `extra_shadows` slice range.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if any entry exceeds `MAX_EXTRA_SHADOWS_PER_NODE` or
/// indexes past `extra_shadow_count`.
pub fn validate_node_effect_entries(
    node_effects: &[NodeEffectExt],
    extra_shadow_count: usize,
) -> Result<(), RaviaStatus> {
    for fx in node_effects {
        if fx.extra_shadow_count > MAX_EXTRA_SHADOWS_PER_NODE {
            return Err(RaviaStatus::InvalidPacket);
        }
        if fx.extra_shadow_count > 0 {
            let start = usize::from(fx.extra_shadow_start);
            let count = usize::from(fx.extra_shadow_count);
            let end = start.checked_add(count).ok_or(RaviaStatus::InvalidPacket)?;
            if end > extra_shadow_count {
                return Err(RaviaStatus::InvalidPacket);
            }
        }
    }
    Ok(())
}

/// Validates that `M6c` side-tables do not overlap the mutable `layout_boxes_out` writeback buffer.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if any byte range wraps or overlaps `layout_boxes_out`.
pub fn validate_m6c_buffers_disjoint(
    raw: &FramePacket,
    layout_addr: usize,
    layout_bytes: usize,
    node_effect_indices_len: usize,
    node_effect_count: usize,
    extra_shadow_count: usize,
) -> Result<(), RaviaStatus> {
    if node_effect_indices_len > 0 {
        let bytes = node_effect_indices_len
            .checked_mul(size_of::<u16>())
            .ok_or(RaviaStatus::InvalidPacket)?;
        if ranges_overlap_or_wrap(
            layout_addr,
            layout_bytes,
            raw.node_effect_indices as usize,
            bytes,
        ) {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    if node_effect_count > 0 {
        let bytes = node_effect_count
            .checked_mul(size_of::<NodeEffectExt>())
            .ok_or(RaviaStatus::InvalidPacket)?;
        if ranges_overlap_or_wrap(layout_addr, layout_bytes, raw.node_effects as usize, bytes) {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    if extra_shadow_count > 0 {
        let bytes = extra_shadow_count
            .checked_mul(size_of::<ExtraShadow>())
            .ok_or(RaviaStatus::InvalidPacket)?;
        if ranges_overlap_or_wrap(layout_addr, layout_bytes, raw.extra_shadows as usize, bytes) {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    Ok(())
}

const _: () = {
    assert!(size_of::<NodeEffectExt>() == 32);
    assert!(align_of::<NodeEffectExt>() == 4);
    assert!(offset_of!(NodeEffectExt, backdrop_blur_px) == 0);
    assert!(offset_of!(NodeEffectExt, backdrop_saturation) == 4);
    assert!(offset_of!(NodeEffectExt, foreground_blur_px) == 8);
    assert!(offset_of!(NodeEffectExt, flags) == 12);
    assert!(offset_of!(NodeEffectExt, extra_shadow_start) == 14);
    assert!(offset_of!(NodeEffectExt, extra_shadow_count) == 16);
    assert!(offset_of!(NodeEffectExt, inner_shadow_count) == 17);
    assert!(offset_of!(NodeEffectExt, inner_shadow_start) == 18);
    assert!(offset_of!(NodeEffectExt, backdrop_fallback_color) == 20);
    assert!(offset_of!(NodeEffectExt, fx_descriptor_start) == 28);
    assert!(offset_of!(NodeEffectExt, fx_descriptor_count) == 30);
    assert!(offset_of!(NodeEffectExt, light_scene_index) == 31);

    assert!(size_of::<ExtraShadow>() == 24);
    assert!(align_of::<ExtraShadow>() == 4);
    assert!(offset_of!(ExtraShadow, offset_x) == 0);
    assert!(offset_of!(ExtraShadow, offset_y) == 4);
    assert!(offset_of!(ExtraShadow, blur_px) == 8);
    assert!(offset_of!(ExtraShadow, spread_px) == 12);
    assert!(offset_of!(ExtraShadow, color) == 16);
};
