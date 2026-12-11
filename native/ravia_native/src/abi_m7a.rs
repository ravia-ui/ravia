//! Exact `#[repr(C)]` ABI types, Q12.4 border helpers, compile-time layout assertions, and `O(N)`
//! packet validators for Pre-Wave-2 `M7a` (`NodeLayoutExt`, `FRAME_FLAG_DEFAULT_RTL`, `TextDirection`).

use std::mem::{align_of, offset_of, size_of};

use crate::abi::{FramePacket, RaviaStatus};
use crate::abi_validate::ranges_overlap_or_wrap;

/// Per-frame bitflag on [`FramePacket::frame_flags`] (bit `3`) setting the root default reading
/// and layout direction to Right-to-Left (`RTL`).
pub const FRAME_FLAG_DEFAULT_RTL: u32 = 1 << 3;

/// `TextDirection`: inherit parent container's resolved direction (or root frame direction).
pub const TEXT_DIRECTION_INHERIT: u8 = 0;

/// `TextDirection`: explicit Left-to-Right.
pub const TEXT_DIRECTION_LTR: u8 = 1;

/// `TextDirection`: explicit Right-to-Left.
pub const TEXT_DIRECTION_RTL: u8 = 2;

/// `TextDirection`: UAX #9 first-strong heuristic on text leaves (preserves container direction).
pub const TEXT_DIRECTION_AUTO: u8 = 3;

/// 2-bit mask storing `TextDirection` in [`NodeLayoutExt::flags`] bits `0..=1`.
pub const NODE_LAYOUT_FLAG_DIRECTION_MASK: u32 = 0b11;

/// Encoded [`TEXT_DIRECTION_LTR`] inside [`NodeLayoutExt::flags`].
pub const NODE_LAYOUT_FLAG_DIRECTION_LTR: u32 = TEXT_DIRECTION_LTR as u32;

/// Encoded [`TEXT_DIRECTION_RTL`] inside [`NodeLayoutExt::flags`].
pub const NODE_LAYOUT_FLAG_DIRECTION_RTL: u32 = TEXT_DIRECTION_RTL as u32;

/// Encoded [`TEXT_DIRECTION_AUTO`] inside [`NodeLayoutExt::flags`].
pub const NODE_LAYOUT_FLAG_DIRECTION_AUTO: u32 = TEXT_DIRECTION_AUTO as u32;

/// Bit `2` on [`NodeLayoutExt::flags`] forcing physical Left/Right alignment.
///
/// When set, `TextAlign::Start`/`End` stay physical Left/Right (`text-left` / `text-right`);
/// when clear, they are logical (`text-start` / `text-end`).
pub const NODE_LAYOUT_FLAG_TEXT_ALIGN_PHYSICAL: u32 = 1 << 2;

/// Bit `3` on [`NodeLayoutExt::flags`]: when set, per-side `border_*_px16` fields override uniform
/// [`crate::abi::Style::border_width`].
pub const NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS: u32 = 1 << 3;

/// Bitmask of all currently defined [`NodeLayoutExt::flags`] bits (`0..=3`); bits `4..=31` must be `0`.
pub const NODE_LAYOUT_VALID_FLAGS_MASK: u32 = NODE_LAYOUT_FLAG_DIRECTION_MASK
    | NODE_LAYOUT_FLAG_TEXT_ALIGN_PHYSICAL
    | NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS;

/// Maximum representable logical pixel width in unsigned Q12.4 (`1/16 px`) format (`65535 / 16`).
pub const MAX_BORDER_PX16: f32 = 4095.9375;

/// Blittable per-node directionality, physical/logical text alignment, and Q12.4 per-side border
/// metadata (`12` bytes, align `4`) matching C# `Ravia.NodeLayoutExt` byte-for-byte.
///
/// Stored as a flat `NodeLayoutExt[node_count]` slab parallel to `ElementNode[node_count]` in
/// `FrameArena` (`4096 × 12 B = 49,152 B`, 64-byte aligned, zero cap exhaustion).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub struct NodeLayoutExt {
    /// Directionality, physical text-alignment, and per-side border bitflags (`NODE_LAYOUT_FLAG_*`, offset `0`).
    pub flags: u32,
    /// Top border thickness in `1/16` logical pixels (`0..=65535` => `0.0..=4095.9375 px`, offset `4`).
    pub border_top_px16: u16,
    /// Right border thickness in `1/16` logical pixels (offset `6`).
    pub border_right_px16: u16,
    /// Bottom border thickness in `1/16` logical pixels (offset `8`).
    pub border_bottom_px16: u16,
    /// Left border thickness in `1/16` logical pixels (offset `10`).
    pub border_left_px16: u16,
}

impl NodeLayoutExt {
    /// Extracts the 2-bit `TextDirection` discriminant (`0` Inherit, `1` Ltr, `2` Rtl, `3` Auto).
    #[must_use]
    pub const fn text_direction(self) -> u8 {
        (self.flags & NODE_LAYOUT_FLAG_DIRECTION_MASK) as u8
    }

    /// Returns `true` when `TextAlign::Start`/`End` represent physical Left/Right (`text-left`/`text-right`).
    #[must_use]
    pub const fn is_text_align_physical(self) -> bool {
        (self.flags & NODE_LAYOUT_FLAG_TEXT_ALIGN_PHYSICAL) != 0
    }

    /// Returns `true` when per-side Q12.4 border widths override uniform [`crate::abi::Style::border_width`].
    #[must_use]
    pub const fn has_per_side_borders(self) -> bool {
        (self.flags & NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS) != 0
    }

    /// Decodes a Q12.4 `1/16` logical pixel border thickness into logical points.
    #[must_use]
    pub fn decode_px16(px16: u16) -> f32 {
        f32::from(px16) * (1.0 / 16.0)
    }

    /// Encodes a logical pixel border thickness into unsigned Q12.4 (`1/16 px`), clamping non-finite
    /// or negative values to `0` and values `>= 4095.9375` to `u16::MAX`.
    #[must_use]
    #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
    pub fn encode_px16(px: f32) -> u16 {
        if !px.is_finite() || px <= 0.0 {
            return 0;
        }
        if px >= MAX_BORDER_PX16 {
            return u16::MAX;
        }
        (px * 16.0).round().clamp(0.0, f32::from(u16::MAX)) as u16
    }

    /// Resolves effective `[top, right, bottom, left]` logical border widths, falling back to
    /// uniform `uniform_border_width` when [`NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS`] is clear.
    #[must_use]
    pub fn resolved_border_widths(self, uniform_border_width: f32) -> [f32; 4] {
        if self.has_per_side_borders() {
            [
                Self::decode_px16(self.border_top_px16),
                Self::decode_px16(self.border_right_px16),
                Self::decode_px16(self.border_bottom_px16),
                Self::decode_px16(self.border_left_px16),
            ]
        } else {
            let w = if uniform_border_width.is_finite() && uniform_border_width > 0.0 {
                uniform_border_width
            } else {
                0.0
            };
            [w, w, w, w]
        }
    }
}

const _: () = {
    assert!(size_of::<NodeLayoutExt>() == 12);
    assert!(align_of::<NodeLayoutExt>() == 4);
    assert!(offset_of!(NodeLayoutExt, flags) == 0);
    assert!(offset_of!(NodeLayoutExt, border_top_px16) == 4);
    assert!(offset_of!(NodeLayoutExt, border_right_px16) == 6);
    assert!(offset_of!(NodeLayoutExt, border_bottom_px16) == 8);
    assert!(offset_of!(NodeLayoutExt, border_left_px16) == 10);
};

/// Validates the optional flat `NodeLayoutExt[node_count]` slice on [`FramePacket`].
///
/// Allows `ptr == null` (returning `&[]`) even when `node_count > 0` for backward-compatible minimal
/// packets. Rejects any non-null misaligned pointer even when `node_count == 0`, and rejects any
/// entry with non-zero reserved bits (`flags & !NODE_LAYOUT_VALID_FLAGS_MASK != 0`).
///
/// # Safety
/// If `ptr` is non-null and `node_count > 0`, the caller must guarantee `node_count` readable
/// [`NodeLayoutExt`] values remain valid for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::NullPointer`] if `ptr` is non-null and misaligned, or
/// [`RaviaStatus::InvalidPacket`] if any entry has non-zero reserved flag bits.
pub unsafe fn validate_node_layout_exts<'a>(
    ptr: *const NodeLayoutExt,
    node_count: usize,
) -> Result<&'a [NodeLayoutExt], RaviaStatus> {
    if ptr.is_null() {
        return Ok(&[]);
    }
    if !(ptr as usize).is_multiple_of(align_of::<NodeLayoutExt>()) {
        return Err(RaviaStatus::NullPointer);
    }
    if node_count == 0 {
        return Ok(&[]);
    }
    // SAFETY: Non-null, aligned pointer and caller guarantees `node_count` readable entries for `'a`.
    let slice = unsafe { std::slice::from_raw_parts(ptr, node_count) };
    for entry in slice {
        if (entry.flags & !NODE_LAYOUT_VALID_FLAGS_MASK) != 0 {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    Ok(slice)
}

/// Validates that `FramePacket::node_layout_exts` does not overlap `layout_boxes_out`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if the byte ranges overlap or wrap.
pub fn validate_m7a_buffers_disjoint(
    raw: &FramePacket,
    layout_addr: usize,
    layout_bytes: usize,
    layout_ext_count: usize,
) -> Result<(), RaviaStatus> {
    if layout_ext_count == 0 {
        return Ok(());
    }
    let ext_bytes = layout_ext_count
        .checked_mul(size_of::<NodeLayoutExt>())
        .ok_or(RaviaStatus::InvalidPacket)?;
    if ranges_overlap_or_wrap(
        layout_addr,
        layout_bytes,
        raw.node_layout_exts as usize,
        ext_bytes,
    ) {
        return Err(RaviaStatus::InvalidPacket);
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::abi::{validate_frame_packet, ElementNode, LayoutBox, Style};
    use crate::layout::RaviaContext;

    #[test]
    fn encode_decode_px16_roundtrips_and_clamps() {
        assert_eq!(NodeLayoutExt::encode_px16(0.0), 0);
        assert_eq!(NodeLayoutExt::encode_px16(-2.5), 0);
        assert_eq!(NodeLayoutExt::encode_px16(f32::NAN), 0);
        assert_eq!(NodeLayoutExt::encode_px16(f32::NEG_INFINITY), 0);
        assert_eq!(NodeLayoutExt::encode_px16(f32::INFINITY), 0);
        assert_eq!(NodeLayoutExt::encode_px16(0.03125), 1);
        assert_eq!(NodeLayoutExt::encode_px16(0.15625), 3);
        assert_eq!(NodeLayoutExt::encode_px16(0.25), 4);
        assert_eq!(NodeLayoutExt::encode_px16(0.5), 8);
        assert_eq!(NodeLayoutExt::encode_px16(1.5), 24);
        assert_eq!(NodeLayoutExt::encode_px16(4.0), 64);
        assert_eq!(NodeLayoutExt::encode_px16(4095.9375), u16::MAX);
        assert_eq!(NodeLayoutExt::encode_px16(9999.0), u16::MAX);
        assert!((NodeLayoutExt::decode_px16(24) - 1.5).abs() < 1e-6);
    }

    #[test]
    fn resolved_border_widths_uses_uniform_or_per_side() {
        let assert_f4 = |actual: [f32; 4], expected: [f32; 4]| {
            for (a, e) in actual.into_iter().zip(expected) {
                assert!((a - e).abs() < 1e-6, "expected {e}, got {a}");
            }
        };
        let uniform = NodeLayoutExt::default();
        assert_f4(uniform.resolved_border_widths(2.0), [2.0, 2.0, 2.0, 2.0]);
        assert_f4(uniform.resolved_border_widths(-1.0), [0.0, 0.0, 0.0, 0.0]);
        assert_f4(
            uniform.resolved_border_widths(f32::NAN),
            [0.0, 0.0, 0.0, 0.0],
        );

        let per_side = NodeLayoutExt {
            flags: NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS
                | NODE_LAYOUT_FLAG_DIRECTION_RTL
                | NODE_LAYOUT_FLAG_TEXT_ALIGN_PHYSICAL,
            border_top_px16: NodeLayoutExt::encode_px16(1.0),
            border_right_px16: NodeLayoutExt::encode_px16(0.5),
            border_bottom_px16: NodeLayoutExt::encode_px16(3.0),
            border_left_px16: 0,
        };
        assert_eq!(per_side.text_direction(), TEXT_DIRECTION_RTL);
        assert!(per_side.is_text_align_physical());
        assert!(per_side.has_per_side_borders());
        assert_f4(per_side.resolved_border_widths(8.0), [1.0, 0.5, 3.0, 0.0]);
    }

    #[test]
    fn validate_node_layout_exts_rejects_misaligned_reserved_and_overlap() {
        let buf = [0_u8; 8];
        #[allow(clippy::cast_ptr_alignment)]
        let bad_align = unsafe { buf.as_ptr().add(1) }.cast::<NodeLayoutExt>();
        assert_eq!(
            unsafe { validate_node_layout_exts(bad_align, 0) },
            Err(RaviaStatus::NullPointer)
        );
        assert_eq!(
            unsafe { validate_node_layout_exts(std::ptr::null(), 4) },
            Ok(&[][..])
        );

        let bad_entry = [NodeLayoutExt {
            flags: 1 << 4,
            ..NodeLayoutExt::default()
        }];
        assert_eq!(
            unsafe { validate_node_layout_exts(bad_entry.as_ptr(), 1) },
            Err(RaviaStatus::InvalidPacket)
        );

        let mut layout_boxes = [LayoutBox::default()];
        let raw = FramePacket {
            layout_boxes_out: layout_boxes.as_mut_ptr(),
            node_layout_exts: layout_boxes.as_ptr().cast::<NodeLayoutExt>(),
            ..FramePacket::default()
        };
        assert_eq!(
            validate_m7a_buffers_disjoint(
                &raw,
                layout_boxes.as_ptr() as usize,
                size_of::<LayoutBox>(),
                1
            ),
            Err(RaviaStatus::InvalidPacket)
        );
    }

    #[test]
    fn layout_cache_invalidates_on_default_rtl_and_node_layout_ext_changes() {
        let mut ctx = RaviaContext::new();
        let node = ElementNode {
            kind: 0,
            interaction_flags: 0,
            event_slot_id: 0,
            first_child_index: crate::abi::NONE_INDEX,
            next_sibling_index: crate::abi::NONE_INDEX,
            child_count: 0,
            text_utf8_offset: 0,
            text_utf8_length: 0,
            component_id: 1,
            stable_key: 1,
            scroll_offset_x: 0.0,
            scroll_offset_y: 0.0,
            overlay_anchor_index: crate::abi::NONE_INDEX,
            style: unsafe { std::mem::zeroed::<Style>() },
        };
        let nodes = [node];
        let mut boxes = [LayoutBox::default()];
        let mut layout_exts = [NodeLayoutExt::default()];

        let mut pkt = FramePacket {
            nodes: nodes.as_ptr(),
            layout_boxes_out: boxes.as_mut_ptr(),
            node_count: 1,
            root_node_index: 0,
            logical_width: 400.0,
            logical_height: 200.0,
            dpi_scale: 1.0,
            node_layout_exts: layout_exts.as_ptr(),
            ..FramePacket::default()
        };

        let mut v1 = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid v1");
        assert!(!v1.is_default_rtl());
        assert_eq!(v1.node_layout_ext(0), Some(&NodeLayoutExt::default()));
        ctx.compute_layout(&mut v1).expect("solve 1");
        assert_eq!(ctx.layout_solve_count(), 1);

        // Identical frame hits cache.
        let mut v2 = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid v2");
        ctx.compute_layout(&mut v2).expect("cache hit");
        assert_eq!(ctx.layout_solve_count(), 1);

        // Inactive per-side widths (HAS_PER_SIDE_BORDERS == 0) must NOT trigger spurious relayout.
        layout_exts[0].border_top_px16 = 64;
        pkt.node_layout_exts = layout_exts.as_ptr();
        let mut v3 = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid v3");
        ctx.compute_layout(&mut v3).expect("canonical cache hit");
        assert_eq!(ctx.layout_solve_count(), 1);

        // Flipping FRAME_FLAG_DEFAULT_RTL invalidates LayoutCache.
        pkt.frame_flags = FRAME_FLAG_DEFAULT_RTL;
        let mut v4 = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid v4");
        assert!(v4.is_default_rtl());
        ctx.compute_layout(&mut v4).expect("solve 2 on rtl flip");
        assert_eq!(ctx.layout_solve_count(), 2);

        // Enabling HAS_PER_SIDE_BORDERS invalidates LayoutCache.
        layout_exts[0].flags = NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS;
        pkt.node_layout_exts = layout_exts.as_ptr();
        let mut v5 = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid v5");
        ctx.compute_layout(&mut v5)
            .expect("solve 3 on per-side borders");
        assert_eq!(ctx.layout_solve_count(), 3);
    }
}
