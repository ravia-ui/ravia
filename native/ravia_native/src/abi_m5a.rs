//! Exact `#[repr(C)]` ABI types, bitflag accessors, compile-time layout assertions, and `O(N)`
//! packet validators for `M5a.1` (`NodeExt`, `RichTextSpan`, `SelectionHighlight`, `ELEMENT_KIND_RICH_TEXT`).

use std::mem::{align_of, offset_of, size_of};

use crate::abi::{
    ColorToken, ElementNode, FramePacket, RaviaImageHandle, RaviaStatus, ValidatedFramePacket,
    ELEMENT_KIND_IMAGE, MAX_NODES, NONE_INDEX,
};
use crate::abi_validate::ranges_overlap_or_wrap;

/// Element kind: leaf multi-span `<RichText>` paragraph referencing contiguous [`RichTextSpan`]s.
pub const ELEMENT_KIND_RICH_TEXT: u8 = 7;

/// Maximum [`NodeExt`] side-table entries per half-arena (`2048 × 32 B = 65,536 B`).
pub const MAX_NODE_EXTS: usize = 2048;

/// Maximum [`RichTextSpan`] side-table entries per half-arena (`2048 × 32 B = 65,536 B`).
pub const MAX_RICH_TEXT_SPANS: usize = 2048;

/// Maximum [`SelectionHighlight`] side-table entries per half-arena (`64 × 24 B = 1,536 B`).
pub const MAX_SELECTION_HIGHLIGHTS: usize = 64;

/// Sentinel [`RichTextSpan::font_family_id`] forcing the default OS sans-serif family rather than inheriting.
pub const FONT_FAMILY_FORCE_SYSTEM: u16 = 0xFFFF;

/// [`NodeExt::flags`] bit 0: italic style.
pub const NODE_EXT_FLAG_ITALIC: u16 = 1 << 0;
/// [`NodeExt::flags`] bit 1: tabular figures (`tnum`).
pub const NODE_EXT_FLAG_TABULAR_NUMS: u16 = 1 << 1;
/// [`NodeExt::flags`] bit 2: opt out of `FramePacket::os_text_scale` (`TextScaler.noScaling`).
pub const NODE_EXT_FLAG_IGNORE_TEXT_SCALE: u16 = 1 << 2;
/// [`NodeExt::flags`] bits `3..=4`: 2-bit horizontal `TextAlign` (`0` = Start, `1` = Center, `2` = End).
pub const NODE_EXT_FLAG_TEXT_ALIGN_SHIFT: u16 = 3;
/// Bitmask for `TextAlign` inside [`NodeExt::flags`].
pub const NODE_EXT_FLAG_TEXT_ALIGN_MASK: u16 = 0b11 << NODE_EXT_FLAG_TEXT_ALIGN_SHIFT;
/// [`NodeExt::flags`] bits `5..=6`: 2-bit `TextOverflow` (`0` = Default, `1` = Ellipsis, `2` = Fade).
pub const NODE_EXT_FLAG_TEXT_OVERFLOW_SHIFT: u16 = 5;
/// Bitmask for `TextOverflow` inside [`NodeExt::flags`].
pub const NODE_EXT_FLAG_TEXT_OVERFLOW_MASK: u16 = 0b11 << NODE_EXT_FLAG_TEXT_OVERFLOW_SHIFT;
/// [`NodeExt::flags`] bit 7: underline text decoration.
pub const NODE_EXT_FLAG_UNDERLINE: u16 = 1 << 7;
/// [`NodeExt::flags`] bit 8: strikethrough text decoration.
pub const NODE_EXT_FLAG_STRIKETHROUGH: u16 = 1 << 8;
/// [`NodeExt::flags`] bit 9 (reserved for `M5a.2`): custom float aspect ratio active.
pub const NODE_EXT_FLAG_HAS_CUSTOM_ASPECT_RATIO: u16 = 1 << 9;
/// [`NodeExt::flags`] bit 10 (reserved for `M5a.2`): image focal/zoom crop active.
pub const NODE_EXT_FLAG_HAS_IMAGE_CROP: u16 = 1 << 10;
/// [`NodeExt::flags`] bit 11: GPU gradient fill active.
pub const NODE_EXT_FLAG_HAS_GRADIENT: u16 = 1 << 11;
/// [`NodeExt::flags`] bits `12..=15`: 4-bit desktop `CursorStyle` (`0` = Auto, `1..=12` explicit).
pub const NODE_EXT_FLAG_CURSOR_SHIFT: u16 = 12;
/// Bitmask for `CursorStyle` inside [`NodeExt::flags`] (excluded from [`NODE_EXT_LAYOUT_FLAGS_MASK`]).
pub const NODE_EXT_FLAG_CURSOR_MASK: u16 = 0b1111 << NODE_EXT_FLAG_CURSOR_SHIFT;

/// Bit `16` of [`NodeExt::rich_span_start`] marking a synthetic image placeholder.
///
/// Set on [`ELEMENT_KIND_IMAGE`] nodes for `ThumbHash`/`BlurHash` placeholders (`false` for
/// `Gapless` previous-image handles).
pub const NODE_EXT_IMAGE_SYNTHETIC_PLACEHOLDER: u32 = 1 << 16;

/// Low 16-bit mask of [`NodeExt::rich_span_start`] on [`ELEMENT_KIND_IMAGE`] nodes carrying the
/// packed cross-fade alpha (`0` = inactive, `1..=65535` => `[0.0, 1.0]`).
pub const NODE_EXT_IMAGE_CROSSFADE_ALPHA_MASK: u32 = 0xFFFF;

/// Horizontal text alignment: start / left.
pub const TEXT_ALIGN_START: u8 = 0;
/// Horizontal text alignment: center.
pub const TEXT_ALIGN_CENTER: u8 = 1;
/// Horizontal text alignment: end / right.
pub const TEXT_ALIGN_END: u8 = 2;

/// Text overflow mode: default clip / wrap.
pub const TEXT_OVERFLOW_DEFAULT: u8 = 0;
/// Text overflow mode: single-line ellipsis (`…`).
pub const TEXT_OVERFLOW_ELLIPSIS: u8 = 1;
/// Text overflow mode: smooth right/bottom alpha fade.
pub const TEXT_OVERFLOW_FADE: u8 = 2;

/// [`RichTextSpan::flags`] bit 0: span explicitly overrides `Italic`.
pub const RICH_SPAN_FLAG_ITALIC_SET: u16 = 1 << 0;
/// [`RichTextSpan::flags`] bit 1: span `Italic` value when [`RICH_SPAN_FLAG_ITALIC_SET`] is set.
pub const RICH_SPAN_FLAG_ITALIC_VAL: u16 = 1 << 1;
/// [`RichTextSpan::flags`] bit 2: span explicitly overrides `Underline`.
pub const RICH_SPAN_FLAG_UNDERLINE_SET: u16 = 1 << 2;
/// [`RichTextSpan::flags`] bit 3: span `Underline` value when [`RICH_SPAN_FLAG_UNDERLINE_SET`] is set.
pub const RICH_SPAN_FLAG_UNDERLINE_VAL: u16 = 1 << 3;
/// [`RichTextSpan::flags`] bit 4: span explicitly overrides `Strikethrough`.
pub const RICH_SPAN_FLAG_STRIKETHROUGH_SET: u16 = 1 << 4;
/// [`RichTextSpan::flags`] bit 5: span `Strikethrough` value when [`RICH_SPAN_FLAG_STRIKETHROUGH_SET`] is set.
pub const RICH_SPAN_FLAG_STRIKETHROUGH_VAL: u16 = 1 << 5;
/// [`RichTextSpan::flags`] bit 6: span explicitly overrides `TabularNums`.
pub const RICH_SPAN_FLAG_TABULAR_NUMS_SET: u16 = 1 << 6;
/// [`RichTextSpan::flags`] bit 7: span `TabularNums` value when [`RICH_SPAN_FLAG_TABULAR_NUMS_SET`] is set.
pub const RICH_SPAN_FLAG_TABULAR_NUMS_VAL: u16 = 1 << 7;

/// Bitmask of [`NodeExt::flags`] bits that affect `taffy` layout / text measurement.
pub const NODE_EXT_LAYOUT_FLAGS_MASK: u16 = NODE_EXT_FLAG_ITALIC
    | NODE_EXT_FLAG_TABULAR_NUMS
    | NODE_EXT_FLAG_IGNORE_TEXT_SCALE
    | NODE_EXT_FLAG_TEXT_ALIGN_MASK
    | NODE_EXT_FLAG_TEXT_OVERFLOW_MASK
    | NODE_EXT_FLAG_HAS_CUSTOM_ASPECT_RATIO;

/// Bitmask of [`RichTextSpan::flags`] bits that affect text measurement/wrapping.
pub const RICH_SPAN_LAYOUT_FLAGS_MASK: u16 = RICH_SPAN_FLAG_ITALIC_SET
    | RICH_SPAN_FLAG_ITALIC_VAL
    | RICH_SPAN_FLAG_TABULAR_NUMS_SET
    | RICH_SPAN_FLAG_TABULAR_NUMS_VAL;

/// Blittable extended per-node metadata side-table entry (`32` bytes, align `4`).
///
/// Referenced via 1-based `FramePacket::node_ext_indices[node_idx]` (`0` = none,
/// `1..=2048` => `node_exts[idx - 1]`), keeping [`ElementNode`] at `256` bytes.
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq)]
pub struct NodeExt {
    /// Registered custom font family alias ID (`0` = default OS sans-serif, offset `0`).
    pub font_family_id: u16,
    /// Typography and reserved `M5a.2` feature flags (offset `2`).
    pub flags: u16,
    /// Extra horizontal letter spacing in logical pixels (`0.0` = default, offset `4`).
    pub letter_spacing_px: f32,
    /// Custom float aspect ratio (`width / height`, reserved `0.0` for `M5a.2`, offset `8`).
    pub custom_aspect_ratio: f32,
    /// Zero-based start index into `FramePacket::rich_text_spans` (offset `12`).
    pub rich_span_start: u32,
    /// Number of contiguous [`RichTextSpan`]s owned by an [`ELEMENT_KIND_RICH_TEXT`] node (offset `16`).
    pub rich_span_count: u32,
    /// Packed 1-based `ImageCrop` (low 16) + `GradientSpec` (high 16) indices (offset `20`).
    pub visual_ext_index: u32,
    /// Zero-based start index into `FramePacket::canvas_commands` for [`crate::abi_m5b1::ELEMENT_KIND_CANVAS`] (offset `24`).
    pub canvas_cmd_start: u32,
    /// Number of contiguous [`crate::abi_m5b1::CanvasCommand`] entries owned by a canvas node (offset `28`).
    pub canvas_cmd_count: u32,
}

impl NodeExt {
    /// Returns `true` when italic style is enabled.
    #[must_use]
    pub const fn is_italic(self) -> bool {
        (self.flags & NODE_EXT_FLAG_ITALIC) != 0
    }

    /// Returns `true` when tabular figures (`tnum`) are enabled.
    #[must_use]
    pub const fn is_tabular_nums(self) -> bool {
        (self.flags & NODE_EXT_FLAG_TABULAR_NUMS) != 0
    }

    /// Returns `true` when `FramePacket::os_text_scale` should be ignored.
    #[must_use]
    pub const fn ignore_text_scale(self) -> bool {
        (self.flags & NODE_EXT_FLAG_IGNORE_TEXT_SCALE) != 0
    }

    /// Extracts horizontal alignment (`0` Start, `1` Center, `2` End).
    #[must_use]
    pub const fn text_align(self) -> u8 {
        let raw =
            ((self.flags & NODE_EXT_FLAG_TEXT_ALIGN_MASK) >> NODE_EXT_FLAG_TEXT_ALIGN_SHIFT) as u8;
        if raw <= TEXT_ALIGN_END {
            raw
        } else {
            TEXT_ALIGN_START
        }
    }

    /// Extracts text overflow mode (`0` Default, `1` Ellipsis, `2` Fade).
    #[must_use]
    pub const fn text_overflow(self) -> u8 {
        let raw = ((self.flags & NODE_EXT_FLAG_TEXT_OVERFLOW_MASK)
            >> NODE_EXT_FLAG_TEXT_OVERFLOW_SHIFT) as u8;
        if raw <= TEXT_OVERFLOW_FADE {
            raw
        } else {
            TEXT_OVERFLOW_DEFAULT
        }
    }

    /// Returns `true` when underline decoration is enabled.
    #[must_use]
    pub const fn is_underline(self) -> bool {
        (self.flags & NODE_EXT_FLAG_UNDERLINE) != 0
    }

    /// Returns `true` when strikethrough decoration is enabled.
    #[must_use]
    pub const fn is_strikethrough(self) -> bool {
        (self.flags & NODE_EXT_FLAG_STRIKETHROUGH) != 0
    }

    /// Returns sanitized finite `letter_spacing_px` clamped to `[-64.0, 256.0]`.
    #[must_use]
    pub const fn safe_letter_spacing(self) -> f32 {
        if self.letter_spacing_px.is_finite() {
            self.letter_spacing_px.clamp(-64.0, 256.0)
        } else {
            0.0
        }
    }

    /// Returns the custom positive float aspect ratio (`width / height`) when
    /// [`NODE_EXT_FLAG_HAS_CUSTOM_ASPECT_RATIO`] is set.
    #[must_use]
    pub const fn custom_aspect_ratio(self) -> Option<f32> {
        if (self.flags & NODE_EXT_FLAG_HAS_CUSTOM_ASPECT_RATIO) != 0
            && self.custom_aspect_ratio.is_finite()
            && self.custom_aspect_ratio > 0.0
        {
            Some(self.custom_aspect_ratio)
        } else {
            None
        }
    }

    /// Extracts the 1-based [`crate::abi_m5a2::ImageCrop`] index (`0` = none, `1..=512`) from the
    /// low 16 bits of [`Self::visual_ext_index`].
    #[must_use]
    pub const fn image_crop_index(self) -> u16 {
        (self.visual_ext_index & 0xFFFF) as u16
    }

    /// Extracts the 1-based [`crate::abi_m5a2::GradientSpec`] index (`0` = none, `1..=512`) from
    /// the high 16 bits of [`Self::visual_ext_index`].
    #[must_use]
    pub const fn gradient_index(self) -> u16 {
        (self.visual_ext_index >> 16) as u16
    }

    /// Extracts the aliased placeholder [`RaviaImageHandle`] from [`Self::canvas_cmd_start`] (`id`)
    /// and [`Self::canvas_cmd_count`] (`generation`) on [`ELEMENT_KIND_IMAGE`] nodes.
    #[must_use]
    pub const fn image_placeholder_handle(self) -> RaviaImageHandle {
        RaviaImageHandle {
            id: self.canvas_cmd_start,
            generation: self.canvas_cmd_count,
        }
    }

    /// Returns `true` when bit `16` ([`NODE_EXT_IMAGE_SYNTHETIC_PLACEHOLDER`]) is set in
    /// [`Self::rich_span_start`] on an [`ELEMENT_KIND_IMAGE`] node.
    #[must_use]
    pub const fn image_is_synthetic_placeholder(self) -> bool {
        (self.rich_span_start & NODE_EXT_IMAGE_SYNTHETIC_PLACEHOLDER) != 0
    }

    /// Extracts the optional packed cross-fade alpha (`[0.0, 1.0]`) from the low 16 bits of
    /// [`Self::rich_span_start`] on an [`ELEMENT_KIND_IMAGE`] node (`0` => `None`, `1..=65535` => `Some`).
    #[must_use]
    pub fn image_crossfade_alpha(self) -> Option<f32> {
        let raw = (self.rich_span_start & NODE_EXT_IMAGE_CROSSFADE_ALPHA_MASK) as u16;
        if raw == 0 {
            None
        } else {
            Some(f32::from(raw - 1) / 65534.0)
        }
    }
}

impl ValidatedFramePacket<'_> {
    /// Returns `(placeholder_handle, crossfade_alpha, is_synthetic_placeholder)` for an
    /// [`ELEMENT_KIND_IMAGE`] node at `node_index` (returns invalid handle / `None` / `false`
    /// for all non-image nodes or nodes without a [`NodeExt`] entry).
    #[must_use]
    pub fn node_image_crossfade(&self, node_index: usize) -> (RaviaImageHandle, Option<f32>, bool) {
        let is_image = self
            .nodes
            .get(node_index)
            .is_some_and(|n| n.kind == ELEMENT_KIND_IMAGE);
        if !is_image {
            return (
                RaviaImageHandle {
                    id: 0,
                    generation: 0,
                },
                None,
                false,
            );
        }
        self.node_ext(node_index).map_or(
            (
                RaviaImageHandle {
                    id: 0,
                    generation: 0,
                },
                None,
                false,
            ),
            |ext| {
                (
                    ext.image_placeholder_handle(),
                    ext.image_crossfade_alpha(),
                    ext.image_is_synthetic_placeholder(),
                )
            },
        )
    }
}

/// Blittable inline `<RichText>` span descriptor (`32` bytes, align `4`).
///
/// [`Self::byte_start`] and [`Self::byte_length`] are **node-relative** UTF-8 byte offsets
/// (`0..=node.text_utf8_length`).
#[repr(C)]
#[derive(Copy, Clone, Debug, PartialEq)]
pub struct RichTextSpan {
    /// Node-relative start byte offset inside the owning node's UTF-8 text slice (offset `0`).
    pub byte_start: u32,
    /// Byte length of this span inside the owning node's UTF-8 text slice (offset `4`).
    pub byte_length: u32,
    /// Foreground color token (`palette_index == 0 && literal_rgba8 == 0` inherits parent text color, offset `8`).
    pub color: ColorToken,
    /// Logical font size override (`<= 0.0` or non-finite inherits owning node `font_size`, offset `16`).
    pub font_size: f32,
    /// Logical letter-spacing override (`NaN` inherits owning node `letter_spacing_px`, offset `20`).
    pub letter_spacing_px: f32,
    /// CSS font weight override (`0` inherits owning node `font_weight`, offset `24`).
    pub font_weight: u16,
    /// Font family alias override (`0` inherits owning node, `0xFFFF` forces system default, offset `26`).
    pub font_family_id: u16,
    /// Span style override/value bit pairs (`RICH_SPAN_FLAG_*`, offset `28`).
    pub flags: u16,
    /// Optional 1-based interactive click slot (`0` = non-interactive, `1..=65535` = `EventSlotId`, offset `30`).
    pub link_id: u16,
}

impl Default for RichTextSpan {
    fn default() -> Self {
        Self {
            byte_start: 0,
            byte_length: 0,
            color: ColorToken {
                palette_index: 0,
                reserved: 0,
                literal_rgba8: 0,
            },
            font_size: 0.0,
            letter_spacing_px: f32::NAN,
            font_weight: 0,
            font_family_id: 0,
            flags: 0,
            link_id: 0,
        }
    }
}

impl RichTextSpan {
    /// Returns `true` when this span explicitly specifies a foreground color instead of inheriting.
    #[must_use]
    pub const fn has_color_override(self) -> bool {
        self.color.palette_index != 0 || self.color.literal_rgba8 != 0
    }

    /// Resolves effective italic state given parent `inherited`.
    #[must_use]
    pub const fn resolve_italic(self, inherited: bool) -> bool {
        if (self.flags & RICH_SPAN_FLAG_ITALIC_SET) != 0 {
            (self.flags & RICH_SPAN_FLAG_ITALIC_VAL) != 0
        } else {
            inherited
        }
    }

    /// Resolves effective underline state given parent `inherited`.
    #[must_use]
    pub const fn resolve_underline(self, inherited: bool) -> bool {
        if (self.flags & RICH_SPAN_FLAG_UNDERLINE_SET) != 0 {
            (self.flags & RICH_SPAN_FLAG_UNDERLINE_VAL) != 0
        } else {
            inherited
        }
    }

    /// Resolves effective strikethrough state given parent `inherited`.
    #[must_use]
    pub const fn resolve_strikethrough(self, inherited: bool) -> bool {
        if (self.flags & RICH_SPAN_FLAG_STRIKETHROUGH_SET) != 0 {
            (self.flags & RICH_SPAN_FLAG_STRIKETHROUGH_VAL) != 0
        } else {
            inherited
        }
    }

    /// Resolves effective tabular-figures state given parent `inherited`.
    #[must_use]
    pub const fn resolve_tabular_nums(self, inherited: bool) -> bool {
        if (self.flags & RICH_SPAN_FLAG_TABULAR_NUMS_SET) != 0 {
            (self.flags & RICH_SPAN_FLAG_TABULAR_NUMS_VAL) != 0
        } else {
            inherited
        }
    }
}

/// Blittable behind-text selection highlight descriptor stored in `FrameArena` (`24` bytes, align `4`).
///
/// [`Self::start_byte`] and [`Self::end_byte`] are **node-relative** UTF-8 byte offsets
/// (`0 <= start_byte <= end_byte <= node.text_utf8_length`).
#[repr(C)]
#[derive(Copy, Clone, Debug, PartialEq, Eq)]
pub struct SelectionHighlight {
    /// Target [`ElementNode`] index in the active half-arena (offset `0`).
    pub target_node_index: u32,
    /// Node-relative inclusive start UTF-8 byte offset (offset `4`).
    pub start_byte: u32,
    /// Node-relative exclusive end UTF-8 byte offset (offset `8`).
    pub end_byte: u32,
    /// Translucent highlight fill color token (offset `12`).
    pub color: ColorToken,
    /// Reserved alignment padding (`0`, offset `20`).
    pub reserved: u32,
}

/// Validates and sanitizes `FramePacket::os_text_scale` (`0.0` => `1.0` for legacy zero-init packets).
///
/// # Errors
/// Returns [`RaviaStatus::InvalidArgument`] for negative, `NaN`, or infinite values.
pub const fn sanitize_os_text_scale(raw: f32) -> Result<f32, RaviaStatus> {
    if !raw.is_finite() || raw < 0.0 {
        return Err(RaviaStatus::InvalidArgument);
    }
    if raw == 0.0 {
        return Ok(1.0);
    }
    Ok(raw.clamp(0.5, 4.0))
}

/// Validates and slices the optional 1-based `node_ext_indices[..node_count]` array.
///
/// # Safety
/// When `node_ext_count > 0` and `node_count > 0`, `ptr` must point to `node_count` readable `u16`s
/// for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::NullPointer`] or [`RaviaStatus::InvalidPacket`].
pub unsafe fn validate_node_ext_indices<'a>(
    ptr: *const u16,
    node_count: usize,
    node_ext_count: usize,
) -> Result<&'a [u16], RaviaStatus> {
    if node_count == 0 {
        return Ok(&[]);
    }
    if ptr.is_null() {
        if node_ext_count > 0 {
            return Err(RaviaStatus::NullPointer);
        }
        return Ok(&[]);
    }
    if !(ptr as usize).is_multiple_of(align_of::<u16>()) {
        return Err(RaviaStatus::NullPointer);
    }
    if node_count > MAX_NODES {
        return Err(RaviaStatus::InvalidPacket);
    }
    // SAFETY: Non-null, aligned `ptr` with `node_count` readable elements guaranteed by caller.
    Ok(unsafe { std::slice::from_raw_parts(ptr, node_count) })
}

/// Validates and slices `node_exts[..count]`.
///
/// # Safety
/// When `count > 0`, `ptr` must point to `count` valid [`NodeExt`] entries for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] or [`RaviaStatus::NullPointer`].
pub unsafe fn validate_node_exts<'a>(
    ptr: *const NodeExt,
    count: u32,
) -> Result<&'a [NodeExt], RaviaStatus> {
    let len = count as usize;
    if len > MAX_NODE_EXTS {
        return Err(RaviaStatus::InvalidPacket);
    }
    if len == 0 {
        return Ok(&[]);
    }
    if ptr.is_null() || !(ptr as usize).is_multiple_of(align_of::<NodeExt>()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned `ptr` with `len <= MAX_NODE_EXTS` checked above.
    Ok(unsafe { std::slice::from_raw_parts(ptr, len) })
}

/// Validates and slices `rich_text_spans[..count]`.
///
/// # Safety
/// When `count > 0`, `ptr` must point to `count` valid [`RichTextSpan`] entries for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] or [`RaviaStatus::NullPointer`].
pub unsafe fn validate_rich_text_spans<'a>(
    ptr: *const RichTextSpan,
    count: u32,
) -> Result<&'a [RichTextSpan], RaviaStatus> {
    let len = count as usize;
    if len > MAX_RICH_TEXT_SPANS {
        return Err(RaviaStatus::InvalidPacket);
    }
    if len == 0 {
        return Ok(&[]);
    }
    if ptr.is_null() || !(ptr as usize).is_multiple_of(align_of::<RichTextSpan>()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned `ptr` with `len <= MAX_RICH_TEXT_SPANS` checked above.
    Ok(unsafe { std::slice::from_raw_parts(ptr, len) })
}

/// Validates and slices `selection_highlights[..count]`.
///
/// # Safety
/// When `count > 0`, `ptr` must point to `count` valid [`SelectionHighlight`] entries for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] or [`RaviaStatus::NullPointer`].
pub unsafe fn validate_selection_highlights<'a>(
    ptr: *const SelectionHighlight,
    count: u32,
) -> Result<&'a [SelectionHighlight], RaviaStatus> {
    let len = count as usize;
    if len > MAX_SELECTION_HIGHLIGHTS {
        return Err(RaviaStatus::InvalidPacket);
    }
    if len == 0 {
        return Ok(&[]);
    }
    if ptr.is_null() || !(ptr as usize).is_multiple_of(align_of::<SelectionHighlight>()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned `ptr` with `len <= MAX_SELECTION_HIGHLIGHTS` checked above.
    Ok(unsafe { std::slice::from_raw_parts(ptr, len) })
}

/// Verifies `M5a.1` side-table buffers do not overlap `layout_boxes_out`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if any byte range overlaps or wraps.
pub fn validate_m5a_buffers_disjoint(
    raw: &FramePacket,
    layout_addr: usize,
    layout_bytes: usize,
    node_ext_indices_len: usize,
    node_ext_count: usize,
    rich_text_span_count: usize,
    selection_highlight_count: usize,
) -> Result<(), RaviaStatus> {
    if node_ext_indices_len > 0 {
        let bytes = node_ext_indices_len
            .checked_mul(size_of::<u16>())
            .ok_or(RaviaStatus::InvalidPacket)?;
        if ranges_overlap_or_wrap(
            layout_addr,
            layout_bytes,
            raw.node_ext_indices as usize,
            bytes,
        ) {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    if node_ext_count > 0 {
        let bytes = node_ext_count
            .checked_mul(size_of::<NodeExt>())
            .ok_or(RaviaStatus::InvalidPacket)?;
        if ranges_overlap_or_wrap(layout_addr, layout_bytes, raw.node_exts as usize, bytes) {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    if rich_text_span_count > 0 {
        let bytes = rich_text_span_count
            .checked_mul(size_of::<RichTextSpan>())
            .ok_or(RaviaStatus::InvalidPacket)?;
        if ranges_overlap_or_wrap(
            layout_addr,
            layout_bytes,
            raw.rich_text_spans as usize,
            bytes,
        ) {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    if selection_highlight_count > 0 {
        let bytes = selection_highlight_count
            .checked_mul(size_of::<SelectionHighlight>())
            .ok_or(RaviaStatus::InvalidPacket)?;
        if ranges_overlap_or_wrap(
            layout_addr,
            layout_bytes,
            raw.selection_highlights as usize,
            bytes,
        ) {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    Ok(())
}

/// Validates that `spans` are in-bounds, monotonically non-overlapping, and lie on UTF-8 char
/// boundaries of `text`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] or [`RaviaStatus::InvalidUtf8`].
pub fn validate_rich_text_spans_for_text(
    spans: &[RichTextSpan],
    text: &str,
) -> Result<(), RaviaStatus> {
    let mut prev_end = 0_usize;
    for span in spans {
        let s = span.byte_start as usize;
        let l = span.byte_length as usize;
        let e = s.checked_add(l).ok_or(RaviaStatus::InvalidPacket)?;
        if s < prev_end || e > text.len() {
            return Err(RaviaStatus::InvalidPacket);
        }
        if !text.is_char_boundary(s) || !text.is_char_boundary(e) {
            return Err(RaviaStatus::InvalidUtf8);
        }
        prev_end = e;
    }
    Ok(())
}

/// Validates an [`ELEMENT_KIND_RICH_TEXT`] leaf node, its UTF-8 text slice, and its contiguous
/// [`RichTextSpan`] entries (bounds, monotonic non-overlapping order, and valid UTF-8 char boundaries).
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] or [`RaviaStatus::InvalidUtf8`].
pub fn validate_rich_text_node(
    node: &ElementNode,
    utf8_bytes: &[u8],
    ext: Option<&NodeExt>,
    rich_text_spans: &[RichTextSpan],
) -> Result<(), RaviaStatus> {
    if node.first_child_index != NONE_INDEX {
        return Err(RaviaStatus::InvalidPacket);
    }
    let text = if node.text_utf8_length > 0 {
        let start = node.text_utf8_offset as usize;
        let len = node.text_utf8_length as usize;
        let end = start.checked_add(len).ok_or(RaviaStatus::InvalidPacket)?;
        if end > utf8_bytes.len() {
            return Err(RaviaStatus::InvalidPacket);
        }
        std::str::from_utf8(&utf8_bytes[start..end]).map_err(|_| RaviaStatus::InvalidUtf8)?
    } else {
        ""
    };

    if let Some(ext_ref) = ext {
        let span_start = ext_ref.rich_span_start as usize;
        let span_count = ext_ref.rich_span_count as usize;
        if span_count > 0 {
            let span_end = span_start
                .checked_add(span_count)
                .ok_or(RaviaStatus::InvalidPacket)?;
            if span_end > rich_text_spans.len() {
                return Err(RaviaStatus::InvalidPacket);
            }
            validate_rich_text_spans_for_text(&rich_text_spans[span_start..span_end], text)?;
        }
    }

    Ok(())
}

/// Validates that every [`SelectionHighlight`] targets an in-bounds text/rich-text node with valid
/// node-relative byte bounds and UTF-8 char boundaries.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] or [`RaviaStatus::InvalidUtf8`].
pub fn validate_selection_highlights_for_nodes(
    highlights: &[SelectionHighlight],
    nodes: &[ElementNode],
    utf8_bytes: &[u8],
) -> Result<(), RaviaStatus> {
    for hl in highlights {
        let idx = hl.target_node_index as usize;
        let Some(node) = nodes.get(idx) else {
            return Err(RaviaStatus::InvalidPacket);
        };
        if hl.start_byte > hl.end_byte {
            return Err(RaviaStatus::InvalidPacket);
        }
        if hl.end_byte > node.text_utf8_length {
            return Err(RaviaStatus::InvalidPacket);
        }
        let text_start = node.text_utf8_offset as usize;
        let text_end = text_start
            .checked_add(node.text_utf8_length as usize)
            .ok_or(RaviaStatus::InvalidPacket)?;
        let Some(slice) = utf8_bytes.get(text_start..text_end) else {
            return Err(RaviaStatus::InvalidPacket);
        };
        let Ok(text) = std::str::from_utf8(slice) else {
            return Err(RaviaStatus::InvalidUtf8);
        };
        if !text.is_char_boundary(hl.start_byte as usize)
            || !text.is_char_boundary(hl.end_byte as usize)
        {
            return Err(RaviaStatus::InvalidUtf8);
        }
    }
    Ok(())
}

const _: () = {
    assert!(size_of::<NodeExt>() == 32);
    assert!(align_of::<NodeExt>() == 4);
    assert!(offset_of!(NodeExt, font_family_id) == 0);
    assert!(offset_of!(NodeExt, flags) == 2);
    assert!(offset_of!(NodeExt, letter_spacing_px) == 4);
    assert!(offset_of!(NodeExt, custom_aspect_ratio) == 8);
    assert!(offset_of!(NodeExt, rich_span_start) == 12);
    assert!(offset_of!(NodeExt, rich_span_count) == 16);
    assert!(offset_of!(NodeExt, visual_ext_index) == 20);
    assert!(offset_of!(NodeExt, canvas_cmd_start) == 24);
    assert!(offset_of!(NodeExt, canvas_cmd_count) == 28);

    assert!(size_of::<RichTextSpan>() == 32);
    assert!(align_of::<RichTextSpan>() == 4);
    assert!(offset_of!(RichTextSpan, byte_start) == 0);
    assert!(offset_of!(RichTextSpan, byte_length) == 4);
    assert!(offset_of!(RichTextSpan, color) == 8);
    assert!(offset_of!(RichTextSpan, font_size) == 16);
    assert!(offset_of!(RichTextSpan, letter_spacing_px) == 20);
    assert!(offset_of!(RichTextSpan, font_weight) == 24);
    assert!(offset_of!(RichTextSpan, font_family_id) == 26);
    assert!(offset_of!(RichTextSpan, flags) == 28);
    assert!(offset_of!(RichTextSpan, link_id) == 30);

    assert!(size_of::<SelectionHighlight>() == 24);
    assert!(align_of::<SelectionHighlight>() == 4);
    assert!(offset_of!(SelectionHighlight, target_node_index) == 0);
    assert!(offset_of!(SelectionHighlight, start_byte) == 4);
    assert!(offset_of!(SelectionHighlight, end_byte) == 8);
    assert!(offset_of!(SelectionHighlight, color) == 12);
    assert!(offset_of!(SelectionHighlight, reserved) == 20);
};

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn node_ext_image_crossfade_and_synthetic_flag_parity() {
        let empty = NodeExt::default();
        assert!(!empty.image_placeholder_handle().is_valid());
        assert_eq!(empty.image_crossfade_alpha(), None);
        assert!(!empty.image_is_synthetic_placeholder());

        let ph_only = NodeExt {
            canvas_cmd_start: 7,
            canvas_cmd_count: 3,
            rich_span_start: NODE_EXT_IMAGE_SYNTHETIC_PLACEHOLDER,
            ..NodeExt::default()
        };
        assert_eq!(
            ph_only.image_placeholder_handle(),
            RaviaImageHandle {
                id: 7,
                generation: 3,
            }
        );
        assert_eq!(ph_only.image_crossfade_alpha(), None);
        assert!(ph_only.image_is_synthetic_placeholder());

        let zero_alpha_gapless = NodeExt {
            canvas_cmd_start: 11,
            canvas_cmd_count: 2,
            rich_span_start: 1,
            ..NodeExt::default()
        };
        assert_eq!(zero_alpha_gapless.image_crossfade_alpha(), Some(0.0));
        assert!(!zero_alpha_gapless.image_is_synthetic_placeholder());

        let mid_alpha_synthetic = NodeExt {
            canvas_cmd_start: 12,
            canvas_cmd_count: 4,
            rich_span_start: NODE_EXT_IMAGE_SYNTHETIC_PLACEHOLDER | 0x8000,
            ..NodeExt::default()
        };
        let mid = mid_alpha_synthetic.image_crossfade_alpha().unwrap_or(-1.0);
        assert!((mid - 0.5).abs() < 1e-5);
        assert!(mid_alpha_synthetic.image_is_synthetic_placeholder());

        let full_alpha = NodeExt {
            rich_span_start: NODE_EXT_IMAGE_SYNTHETIC_PLACEHOLDER | 0xFFFF,
            ..NodeExt::default()
        };
        assert_eq!(full_alpha.image_crossfade_alpha(), Some(1.0));
        assert!(full_alpha.image_is_synthetic_placeholder());
    }

    #[test]
    fn image_crossfade_alpha_and_bg_fade_trigger_zero_taffy_relayouts() {
        use crate::abi::{Dimension, DimensionUnit, LayoutBox, Style, LITERAL_PALETTE_SENTINEL};
        use crate::abi_validate::validate_frame_packet;
        use crate::layout::RaviaContext;

        let mut ctx = RaviaContext::new();
        // SAFETY: `Style` is `#[repr(C)]` plain numeric/POD fields where all-zero is valid.
        let mut style = unsafe { std::mem::zeroed::<Style>() };
        style.width = Dimension {
            unit: DimensionUnit::Pixels as u32,
            value: 160.0,
        };
        style.height = Dimension {
            unit: DimensionUnit::Pixels as u32,
            value: 96.0,
        };
        style.background = ColorToken {
            palette_index: LITERAL_PALETTE_SENTINEL,
            reserved: 0,
            literal_rgba8: 0x3344_55FF,
        };
        let mut nodes = [ElementNode {
            kind: ELEMENT_KIND_IMAGE,
            interaction_flags: 0,
            event_slot_id: 0,
            first_child_index: NONE_INDEX,
            next_sibling_index: NONE_INDEX,
            child_count: 0,
            text_utf8_offset: 1,
            text_utf8_length: 1,
            component_id: 1,
            stable_key: 42,
            scroll_offset_x: 0.0,
            scroll_offset_y: 0.0,
            overlay_anchor_index: NONE_INDEX,
            style,
        }];
        let mut boxes = [LayoutBox::default()];
        let node_ext_indices = [1_u16];
        let mut node_exts = [NodeExt {
            canvas_cmd_start: 2,
            canvas_cmd_count: 1,
            rich_span_start: NODE_EXT_IMAGE_SYNTHETIC_PLACEHOLDER | 0x199A,
            ..NodeExt::default()
        }];

        let packed_alphas = [6_554_u32, 32_768_u32, 58_982_u32, 65_535_u32, 0_u32];
        for (step, packed) in packed_alphas.into_iter().enumerate() {
            node_exts[0].rich_span_start = if packed == 0 {
                0
            } else {
                NODE_EXT_IMAGE_SYNTHETIC_PLACEHOLDER | packed
            };
            let bg_alpha = (255_u32).saturating_sub((step as u32) * 50);
            nodes[0].style.background.literal_rgba8 = 0x3344_5500 | bg_alpha;

            let pkt = FramePacket {
                nodes: nodes.as_ptr(),
                layout_boxes_out: boxes.as_mut_ptr(),
                node_ext_indices: node_ext_indices.as_ptr(),
                node_exts: node_exts.as_ptr(),
                node_count: 1,
                node_ext_count: 1,
                root_node_index: 0,
                logical_width: 320.0,
                logical_height: 200.0,
                dpi_scale: 1.0,
                ..FramePacket::default()
            };
            // SAFETY: Local stack slices live for the entire `compute_layout` call.
            let mut validated = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid");
            ctx.compute_layout(&mut validated).expect("layout ok");
            assert!((boxes[0].width - 160.0).abs() < 0.01);
            assert!((boxes[0].height - 96.0).abs() < 0.01);
        }

        // Only Frame 1 solved Taffy; all 0.1 -> 0.5 -> 0.9 -> 1.0 -> settled frames reused layout_cache!
        assert_eq!(ctx.layout_solve_count(), 1);
    }
}
