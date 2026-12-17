//! Exact `#[repr(C)]` ABI types, Grid flag/pack helpers, and packet validation utilities for
//! `M4b.1` (`taffy` CSS Grid, `<Icon>`, single-pass SDF tap-ripple, and multi-line `<TextArea>`).

use std::mem::{align_of, offset_of, size_of};

use crate::abi::{ColorToken, ElementNode, FramePacket, RaviaStatus, Style, NONE_INDEX};

/// Bitflag on [`Style::flags`] enabling CSS Grid container layout (`display: grid`).
pub const STYLE_FLAG_DISPLAY_GRID: u32 = 1 << 17;

/// Bitflag on [`Style::flags`] enabling `repeat(auto-fit, minmax(min_px, 1fr))` columns when
/// paired with [`STYLE_FLAG_DISPLAY_GRID`].
pub const STYLE_FLAG_GRID_AUTO_FIT: u32 = 1 << 18;

/// Bitflag on [`Style::flags`] indicating this grid item carries packed `col_span` / `row_span`
/// values inside [`Style::flex_basis`].
pub const STYLE_FLAG_GRID_ITEM_SPAN: u32 = 1 << 19;

/// Sentinel `col_span` value encoding CSS `grid-column: 1 / -1` (`col-span-full`).
pub const GRID_COL_SPAN_FULL: u8 = 255;

/// Element kind: monochrome vector `<Icon>` leaf node rasterized into the `R8Unorm` glyph atlas.
pub const ELEMENT_KIND_ICON: u8 = 6;

/// Maximum number of active [`RippleEffect`] entries permitted in a single half-arena (`64 × 32 B = 2 KiB`).
pub const MAX_RIPPLES: usize = 64;

/// Blittable single-pass SDF tap-ripple descriptor stored in `FrameArena` (`32` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, PartialEq)]
pub struct RippleEffect {
    /// Target [`ElementNode`] index in the active half-arena (offset `0`).
    pub target_node_index: u32,
    /// Normalized horizontal ripple origin within the target box in `[0, 1]` (offset `4`).
    pub origin_u: f32,
    /// Normalized vertical ripple origin within the target box in `[0, 1]` (offset `8`).
    pub origin_v: f32,
    /// Current expanding ripple radius in logical points (offset `12`).
    pub radius_pt: f32,
    /// Anti-aliased ripple edge feather in logical points (offset `16`).
    pub softness_pt: f32,
    /// Current ripple opacity multiplier in `[0, 1]` (offset `20`).
    pub alpha: f32,
    /// Semantic or literal ripple fill color token (offset `24`).
    pub color: ColorToken,
}

/// Blittable multi-line caret measurement result returned by `ravia_text_measure_multiline_caret`
/// (`24` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq)]
pub struct MultilineCaretMetrics {
    /// Caret logical X coordinate relative to the text origin (offset `0`).
    pub x: f32,
    /// Caret visual line top Y coordinate in logical points (offset `4`).
    pub y: f32,
    /// Logical line height in points (offset `8`).
    pub line_height: f32,
    /// Zero-based visual line index containing the caret (offset `12`).
    pub visual_line_index: u32,
    /// Total number of wrapped visual lines (`>= 1`, offset `16`).
    pub line_count: u32,
    /// Total logical content height across all wrapped visual lines (offset `20`).
    pub content_height: f32,
}

/// Blittable per-visual-line selection highlight rectangle (`16` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq)]
pub struct SelectionRect {
    /// Logical left edge relative to the text origin (offset `0`).
    pub x: f32,
    /// Logical top edge relative to the text origin (offset `4`).
    pub y: f32,
    /// Logical highlight width in points (offset `8`).
    pub width: f32,
    /// Logical highlight height in points (offset `12`).
    pub height: f32,
}

impl Style {
    /// Returns `true` when this node uses CSS Grid container layout ([`STYLE_FLAG_DISPLAY_GRID`]).
    #[must_use]
    pub const fn is_grid(&self) -> bool {
        (self.flags & STYLE_FLAG_DISPLAY_GRID) != 0
    }

    /// Returns `true` when this grid container uses `repeat(auto-fit, minmax(min_px, 1fr))`.
    #[must_use]
    pub const fn is_grid_auto_fit(&self) -> bool {
        (self.flags & (STYLE_FLAG_DISPLAY_GRID | STYLE_FLAG_GRID_AUTO_FIT))
            == (STYLE_FLAG_DISPLAY_GRID | STYLE_FLAG_GRID_AUTO_FIT)
    }

    /// Decodes the fixed column count (`1..=24`) stored in `direction` when [`Self::is_grid`] is set.
    #[must_use]
    pub const fn grid_columns(&self) -> u16 {
        let raw = self.direction as u16;
        if raw == 0 {
            1
        } else if raw > 24 {
            24
        } else {
            raw
        }
    }

    /// Decodes the `auto-fit` minimum track width in logical points (`1..=65535`) packed into
    /// `(direction | (flex_wrap << 8))` when [`Self::is_grid_auto_fit`] is set.
    #[must_use]
    pub const fn grid_auto_fit_min_px(&self) -> u16 {
        let raw = (self.direction as u16) | ((self.flex_wrap as u16) << 8);
        if raw == 0 {
            1
        } else {
            raw
        }
    }

    /// Returns `true` when this node carries explicit grid item span lanes ([`STYLE_FLAG_GRID_ITEM_SPAN`]).
    #[must_use]
    pub const fn has_grid_item_span(&self) -> bool {
        (self.flags & STYLE_FLAG_GRID_ITEM_SPAN) != 0
    }

    /// Decodes the grid item column span (`0` = auto, `1..=24` = span N, `255` = `col-span-full`).
    #[must_use]
    pub const fn grid_col_span(&self) -> u8 {
        if !self.has_grid_item_span() {
            return 0;
        }
        (self.flex_basis.unit & 0xFF) as u8
    }

    /// Decodes the grid item row span (`0` = auto, `1..=24` = span N).
    #[must_use]
    pub const fn grid_row_span(&self) -> u8 {
        if !self.has_grid_item_span() {
            return 0;
        }
        ((self.flex_basis.unit >> 8) & 0xFF) as u8
    }
}

/// Validates and builds a safe slice over the caller-supplied [`RippleEffect`] side-table pointer.
///
/// # Safety
/// When `count > 0`, the caller must guarantee `ptr` points to `count` valid, initialized
/// [`RippleEffect`] entries remaining alive for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if `count > MAX_RIPPLES`, or
/// [`RaviaStatus::NullPointer`] if `count > 0` and `ptr` is null or misaligned.
pub unsafe fn validate_ripples<'a>(
    ptr: *const RippleEffect,
    count: u32,
) -> Result<&'a [RippleEffect], RaviaStatus> {
    let len = count as usize;
    if len > MAX_RIPPLES {
        return Err(RaviaStatus::InvalidPacket);
    }
    if len == 0 {
        return Ok(&[]);
    }
    if ptr.is_null() || !(ptr as usize).is_multiple_of(align_of::<RippleEffect>()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned pointer and `len <= MAX_RIPPLES` verified above.
    Ok(unsafe { std::slice::from_raw_parts(ptr, len) })
}

impl FramePacket {
    /// Returns a zeroed empty [`FramePacket`] with `dpi_scale = 1.0` and `root_node_index = NONE_INDEX`.
    #[must_use]
    pub const fn empty() -> Self {
        Self {
            nodes: std::ptr::null(),
            layout_boxes_out: std::ptr::null_mut(),
            utf8_bytes: std::ptr::null(),
            visual_effects: std::ptr::null(),
            node_count: 0,
            utf8_byte_count: 0,
            visual_effect_count: 0,
            root_node_index: NONE_INDEX,
            logical_width: 0.0,
            logical_height: 0.0,
            dpi_scale: 1.0,
            frame_flags: 0,
            ripples: std::ptr::null(),
            ripple_count: 0,
            reserved2: 0,
            node_ext_indices: std::ptr::null(),
            node_exts: std::ptr::null(),
            rich_text_spans: std::ptr::null(),
            selection_highlights: std::ptr::null(),
            node_ext_count: 0,
            rich_text_span_count: 0,
            selection_highlight_count: 0,
            os_text_scale: 1.0,
            image_crops: std::ptr::null(),
            gradients: std::ptr::null(),
            image_crop_count: 0,
            gradient_count: 0,
            canvas_commands: std::ptr::null(),
            canvas_points: std::ptr::null(),
            canvas_command_count: 0,
            canvas_point_count: 0,
            node_effect_indices: std::ptr::null(),
            node_effects: std::ptr::null(),
            extra_shadows: std::ptr::null(),
            node_effect_count: 0,
            extra_shadow_count: 0,
            node_layout_exts: std::ptr::null(),
            fx_descriptors: std::ptr::null(),
            inner_shadows: std::ptr::null(),
            light_scenes: std::ptr::null(),
            light_sources: std::ptr::null(),
            light_occluders: std::ptr::null(),
            fx_descriptor_count: 0,
            inner_shadow_count: 0,
            light_scene_count: 0,
            light_source_count: 0,
            light_occluder_count: 0,
            capability_mask: 0,
        }
    }
}

/// Validates that `ripples` does not overlap `layout_boxes_out` and that every ripple targets
/// an in-bounds node index.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if memory ranges overlap/wrap or any `target_node_index >= node_count`.
pub fn validate_ripples_for_nodes(
    ripples: &[RippleEffect],
    ripples_ptr: *const RippleEffect,
    layout_addr: usize,
    layout_bytes: usize,
    node_count: usize,
) -> Result<(), RaviaStatus> {
    if ripples.is_empty() {
        return Ok(());
    }
    let ripple_bytes = ripples
        .len()
        .checked_mul(size_of::<RippleEffect>())
        .ok_or(RaviaStatus::InvalidPacket)?;
    let r_start = ripples_ptr as usize;
    let (Some(a_end), Some(b_end)) = (
        layout_addr.checked_add(layout_bytes),
        r_start.checked_add(ripple_bytes),
    ) else {
        return Err(RaviaStatus::InvalidPacket);
    };
    if layout_addr < b_end && r_start < a_end {
        return Err(RaviaStatus::InvalidPacket);
    }
    for ripple in ripples {
        if (ripple.target_node_index as usize) >= node_count
            || !ripple.origin_u.is_finite()
            || !ripple.origin_v.is_finite()
            || !ripple.radius_pt.is_finite()
            || !ripple.softness_pt.is_finite()
            || !ripple.alpha.is_finite()
        {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    Ok(())
}

/// Validates an [`ELEMENT_KIND_ICON`] leaf node and its optional custom SVG UTF-8 path slice.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if the icon has children or out-of-bounds UTF-8 offsets,
/// or [`RaviaStatus::InvalidUtf8`] if a custom path slice is not valid UTF-8.
pub fn validate_icon_node(node: &ElementNode, utf8_bytes: &[u8]) -> Result<(), RaviaStatus> {
    if node.first_child_index != NONE_INDEX {
        return Err(RaviaStatus::InvalidPacket);
    }
    if node.text_utf8_length > 0 {
        let start = node.text_utf8_offset as usize;
        let len = node.text_utf8_length as usize;
        let end = start.checked_add(len).ok_or(RaviaStatus::InvalidPacket)?;
        if end > utf8_bytes.len() {
            return Err(RaviaStatus::InvalidPacket);
        }
        if std::str::from_utf8(&utf8_bytes[start..end]).is_err() {
            return Err(RaviaStatus::InvalidUtf8);
        }
    }
    Ok(())
}

const _: () = {
    assert!(size_of::<RippleEffect>() == 32);
    assert!(align_of::<RippleEffect>() == 4);
    assert!(offset_of!(RippleEffect, target_node_index) == 0);
    assert!(offset_of!(RippleEffect, origin_u) == 4);
    assert!(offset_of!(RippleEffect, origin_v) == 8);
    assert!(offset_of!(RippleEffect, radius_pt) == 12);
    assert!(offset_of!(RippleEffect, softness_pt) == 16);
    assert!(offset_of!(RippleEffect, alpha) == 20);
    assert!(offset_of!(RippleEffect, color) == 24);
    assert!(size_of::<MultilineCaretMetrics>() == 24);
    assert!(align_of::<MultilineCaretMetrics>() == 4);
    assert!(offset_of!(MultilineCaretMetrics, x) == 0);
    assert!(offset_of!(MultilineCaretMetrics, y) == 4);
    assert!(offset_of!(MultilineCaretMetrics, line_height) == 8);
    assert!(offset_of!(MultilineCaretMetrics, visual_line_index) == 12);
    assert!(offset_of!(MultilineCaretMetrics, line_count) == 16);
    assert!(offset_of!(MultilineCaretMetrics, content_height) == 20);
    assert!(size_of::<SelectionRect>() == 16);
    assert!(align_of::<SelectionRect>() == 4);
    assert!(offset_of!(SelectionRect, x) == 0);
    assert!(offset_of!(SelectionRect, y) == 4);
    assert!(offset_of!(SelectionRect, width) == 8);
    assert!(offset_of!(SelectionRect, height) == 12);
};
