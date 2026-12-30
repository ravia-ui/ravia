//! Exact, canonical zero-`taffy`-relayout cache for [`crate::LayoutState`].
//!
//! Skips `TaffyTree` construction and solving completely when only post-layout visual fields
//! (`VisualEffect` side-table, colors, shadows, border-radius, `ActiveMotionNoSnap`,
//! `SelectionHighlight`, or color/decoration-only `RichTextSpan` changes) changed.

use ravia_frame::abi::{
    Dimension, Edges, ElementNode, LayoutBox, ValidatedFramePacket, ELEMENT_KIND_IMAGE,
    ELEMENT_KIND_TEXT, STYLE_FLAG_ASPECT_RATIO_MASK, STYLE_FLAG_DISPLAY_NONE,
    STYLE_FLAG_OVERLAY_PORTAL, STYLE_FLAG_TEXT_ELLIPSIS, STYLE_FLAG_TEXT_NO_WRAP,
};
use ravia_frame::abi_m4b::{
    STYLE_FLAG_DISPLAY_GRID, STYLE_FLAG_GRID_AUTO_FIT, STYLE_FLAG_GRID_ITEM_SPAN,
};
use ravia_frame::abi_m5a::{
    NodeExt, RichTextSpan, ELEMENT_KIND_RICH_TEXT, NODE_EXT_LAYOUT_FLAGS_MASK,
    RICH_SPAN_LAYOUT_FLAGS_MASK,
};
use ravia_frame::abi_m7a::NodeLayoutExt;

use crate::metrics::ImageMetrics;

/// Bitmask of [`ravia_frame::abi::Style::flags`] bits that affect `taffy` layout output.
const LAYOUT_STYLE_FLAGS_MASK: u32 = STYLE_FLAG_DISPLAY_NONE
    | STYLE_FLAG_DISPLAY_GRID
    | STYLE_FLAG_GRID_AUTO_FIT
    | STYLE_FLAG_GRID_ITEM_SPAN
    | STYLE_FLAG_OVERLAY_PORTAL
    | STYLE_FLAG_TEXT_NO_WRAP
    | STYLE_FLAG_TEXT_ELLIPSIS
    | STYLE_FLAG_ASPECT_RATIO_MASK;

/// Canonical `u32` representation of `f32` normalizing all `NaN`s (e.g., `Edges.Auto`, inherited
/// `RichTextSpan.letter_spacing_px`) and `-0.0`.
#[inline]
const fn canonical_f32_bits(v: f32) -> u32 {
    if v.is_nan() {
        0x7FC0_0000
    } else if v == 0.0 {
        0
    } else {
        v.to_bits()
    }
}

#[derive(Copy, Clone, Debug, Eq, PartialEq)]
struct CanonicalDimension {
    unit: u32,
    value_bits: u32,
}

impl CanonicalDimension {
    #[inline]
    const fn from_dim(d: Dimension) -> Self {
        Self {
            unit: d.unit,
            value_bits: canonical_f32_bits(d.value),
        }
    }
}

#[derive(Copy, Clone, Debug, Eq, PartialEq)]
struct CanonicalEdges {
    top: u32,
    right: u32,
    bottom: u32,
    left: u32,
}

impl CanonicalEdges {
    #[inline]
    const fn from_edges(e: Edges) -> Self {
        Self {
            top: canonical_f32_bits(e.top),
            right: canonical_f32_bits(e.right),
            bottom: canonical_f32_bits(e.bottom),
            left: canonical_f32_bits(e.left),
        }
    }
}

/// Exact canonical layout-affecting signature of a [`RichTextSpan`] (omits color, underline,
/// strikethrough, and `link_id` so visual-only span updates skip `taffy` relayout).
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
struct LayoutRichSpanKey {
    byte_start: u32,
    byte_length: u32,
    font_size_bits: u32,
    letter_spacing_bits: u32,
    font_weight: u16,
    font_family_id: u16,
    layout_flags: u16,
}

impl LayoutRichSpanKey {
    #[inline]
    const fn from_span(span: &RichTextSpan) -> Self {
        Self {
            byte_start: span.byte_start,
            byte_length: span.byte_length,
            font_size_bits: canonical_f32_bits(span.font_size),
            letter_spacing_bits: canonical_f32_bits(span.letter_spacing_px),
            font_weight: span.font_weight,
            font_family_id: span.font_family_id,
            layout_flags: span.flags & RICH_SPAN_LAYOUT_FLAGS_MASK,
        }
    }
}

/// Exact canonical layout-affecting signature of one [`ElementNode`] + optional [`NodeExt`].
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
struct LayoutNodeKey {
    kind: u8,
    direction: u8,
    justify_content: u8,
    align_items: u8,
    flex_wrap: u8,
    position: u8,
    overflow: u8,
    overflow_y: u8,
    overlay_placement: u8,
    font_weight: u16,
    overlay_offset_px: i16,
    first_child_index: u32,
    next_sibling_index: u32,
    child_count: u32,
    overlay_anchor_index: u32,
    layout_flags: u32,
    scroll_offset_x_bits: u32,
    scroll_offset_y_bits: u32,
    width: CanonicalDimension,
    height: CanonicalDimension,
    min_width: CanonicalDimension,
    min_height: CanonicalDimension,
    max_width: CanonicalDimension,
    max_height: CanonicalDimension,
    padding: CanonicalEdges,
    margin: CanonicalEdges,
    inset: CanonicalEdges,
    flex_grow_bits: u32,
    flex_shrink_bits: u32,
    flex_basis: CanonicalDimension,
    gap_row_bits: u32,
    gap_column_bits: u32,
    border_width_bits: u32,
    font_size_bits: u32,
    line_height_bits: u32,
    text_utf8_length: u32,
    image_nat_width: u32,
    image_nat_height: u32,
    ext_font_family_id: u16,
    ext_layout_flags: u16,
    ext_letter_spacing_bits: u32,
    ext_custom_aspect_bits: u32,
    ext_rich_span_count: u32,
    layout_ext_flags: u32,
    layout_border_px16: [u16; 4],
}

impl LayoutNodeKey {
    #[inline]
    fn from_node<I: ImageMetrics>(
        node: &ElementNode,
        ext: Option<&NodeExt>,
        layout_ext: Option<&NodeLayoutExt>,
        images: &I,
    ) -> Self {
        let s = &node.style;
        let (image_nat_width, image_nat_height) = if node.kind == ELEMENT_KIND_IMAGE {
            images
                .natural_dimensions(node.image_handle())
                .unwrap_or((0, 0))
        } else {
            (0, 0)
        };
        let text_utf8_length =
            if node.kind == ELEMENT_KIND_TEXT || node.kind == ELEMENT_KIND_RICH_TEXT {
                node.text_utf8_length
            } else {
                0
            };
        let (
            ext_font_family_id,
            ext_layout_flags,
            ext_letter_spacing_bits,
            ext_custom_aspect_bits,
            ext_rich_span_count,
        ) = ext.map_or((0, 0, 0, 0, 0), |e| {
            (
                e.font_family_id,
                e.flags & NODE_EXT_LAYOUT_FLAGS_MASK,
                canonical_f32_bits(e.letter_spacing_px),
                canonical_f32_bits(e.custom_aspect_ratio),
                if node.kind == ELEMENT_KIND_RICH_TEXT {
                    e.rich_span_count
                } else {
                    0
                },
            )
        });
        let (layout_ext_flags, layout_border_px16, border_width_bits) = layout_ext.map_or_else(
            || (0, [0; 4], canonical_f32_bits(s.border_width)),
            |le| {
                if le.has_per_side_borders() {
                    (
                        le.flags,
                        [
                            le.border_top_px16,
                            le.border_right_px16,
                            le.border_bottom_px16,
                            le.border_left_px16,
                        ],
                        0,
                    )
                } else {
                    (le.flags, [0; 4], canonical_f32_bits(s.border_width))
                }
            },
        );
        Self {
            kind: node.kind,
            direction: s.direction,
            justify_content: s.justify_content,
            align_items: s.align_items,
            flex_wrap: s.flex_wrap,
            position: s.position,
            overflow: s.overflow,
            overflow_y: s.overflow_y,
            overlay_placement: s.overlay_placement,
            font_weight: s.font_weight,
            overlay_offset_px: s.overlay_offset_px,
            first_child_index: node.first_child_index,
            next_sibling_index: node.next_sibling_index,
            child_count: node.child_count,
            overlay_anchor_index: node.overlay_anchor_index,
            layout_flags: s.flags & LAYOUT_STYLE_FLAGS_MASK,
            scroll_offset_x_bits: canonical_f32_bits(node.scroll_offset_x),
            scroll_offset_y_bits: canonical_f32_bits(node.scroll_offset_y),
            width: CanonicalDimension::from_dim(s.width),
            height: CanonicalDimension::from_dim(s.height),
            min_width: CanonicalDimension::from_dim(s.min_width),
            min_height: CanonicalDimension::from_dim(s.min_height),
            max_width: CanonicalDimension::from_dim(s.max_width),
            max_height: CanonicalDimension::from_dim(s.max_height),
            padding: CanonicalEdges::from_edges(s.padding),
            margin: CanonicalEdges::from_edges(s.margin),
            inset: CanonicalEdges::from_edges(s.inset),
            flex_grow_bits: canonical_f32_bits(s.flex_grow),
            flex_shrink_bits: canonical_f32_bits(s.flex_shrink),
            flex_basis: CanonicalDimension::from_dim(s.flex_basis),
            gap_row_bits: canonical_f32_bits(s.gap_row),
            gap_column_bits: canonical_f32_bits(s.gap_column),
            border_width_bits,
            font_size_bits: canonical_f32_bits(s.font_size),
            line_height_bits: canonical_f32_bits(s.line_height),
            text_utf8_length,
            image_nat_width,
            image_nat_height,
            ext_font_family_id,
            ext_layout_flags,
            ext_letter_spacing_bits,
            ext_custom_aspect_bits,
            ext_rich_span_count,
            layout_ext_flags,
            layout_border_px16,
        }
    }
}

#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
struct FrameHeaderKey {
    root_node_index: u32,
    node_count: u32,
    logical_width_bits: u32,
    logical_height_bits: u32,
    dpi_scale_bits: u32,
    os_text_scale_bits: u32,
    default_rtl: bool,
}

impl FrameHeaderKey {
    #[inline]
    const fn from_packet(packet: &ValidatedFramePacket<'_>) -> Self {
        Self {
            root_node_index: packet.root_node_index,
            node_count: packet.nodes.len() as u32,
            logical_width_bits: canonical_f32_bits(packet.logical_width),
            logical_height_bits: canonical_f32_bits(packet.logical_height),
            dpi_scale_bits: canonical_f32_bits(packet.dpi_scale),
            os_text_scale_bits: canonical_f32_bits(packet.os_text_scale),
            default_rtl: packet.is_default_rtl(),
        }
    }
}

/// Snapshot of [`LayoutCache`] scratch-buffer capacities for steady-state zero-growth tests.
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub struct CacheScratchCapacities {
    /// Capacity of cached node keys.
    pub keys: usize,
    /// Capacity of cached rich-text span keys.
    pub span_keys: usize,
    /// Capacity of cached concatenated UTF-8 text bytes.
    pub text_bytes: usize,
    /// Capacity of cached solved [`LayoutBox`] entries.
    pub boxes: usize,
}

/// Reusable steady-state zero-allocation layout cache owned by [`crate::LayoutState`].
pub struct LayoutCache {
    valid: bool,
    header: FrameHeaderKey,
    keys: Vec<LayoutNodeKey>,
    span_keys: Vec<LayoutRichSpanKey>,
    text_bytes: Vec<u8>,
    boxes: Vec<LayoutBox>,
}

impl LayoutCache {
    /// Creates an empty, invalidated layout cache.
    #[must_use]
    pub const fn new() -> Self {
        Self {
            valid: false,
            header: FrameHeaderKey {
                root_node_index: 0,
                node_count: 0,
                logical_width_bits: 0,
                logical_height_bits: 0,
                dpi_scale_bits: 0,
                os_text_scale_bits: 0,
                default_rtl: false,
            },
            keys: Vec::new(),
            span_keys: Vec::new(),
            text_bytes: Vec::new(),
            boxes: Vec::new(),
        }
    }

    /// Marks any stored layout solution invalid without shrinking scratch buffers.
    pub const fn invalidate(&mut self) {
        self.valid = false;
    }

    /// Returns `true` when the cache currently holds a valid solved layout snapshot.
    #[must_use]
    pub const fn is_valid(&self) -> bool {
        self.valid
    }

    /// Returns the current capacities of the cache's reusable scratch vectors.
    #[must_use]
    pub const fn scratch_capacities(&self) -> CacheScratchCapacities {
        CacheScratchCapacities {
            keys: self.keys.capacity(),
            span_keys: self.span_keys.capacity(),
            text_bytes: self.text_bytes.capacity(),
            boxes: self.boxes.capacity(),
        }
    }

    /// Checks whether `packet`'s layout-affecting inputs match the cached frame exactly;
    /// on hit, copies cached [`LayoutBox`]es into `packet.layout_boxes_out` and returns `true`.
    pub fn try_reuse<I: ImageMetrics>(
        &self,
        packet: &mut ValidatedFramePacket<'_>,
        images: &I,
    ) -> bool {
        if !self.valid {
            return false;
        }
        let header = FrameHeaderKey::from_packet(packet);
        if header != self.header
            || self.keys.len() != packet.nodes.len()
            || self.boxes.len() != packet.layout_boxes_out.len()
        {
            return false;
        }

        let mut text_cursor = 0_usize;
        let mut span_cursor = 0_usize;
        for (idx, node) in packet.nodes.iter().enumerate() {
            let ext = packet.node_ext(idx);
            let layout_ext = packet.node_layout_ext(idx);
            let key = LayoutNodeKey::from_node(node, ext, layout_ext, images);
            if key != self.keys[idx] {
                return false;
            }
            if (node.kind == ELEMENT_KIND_TEXT || node.kind == ELEMENT_KIND_RICH_TEXT)
                && node.text_utf8_length > 0
            {
                let start = node.text_utf8_offset as usize;
                let len = node.text_utf8_length as usize;
                let Some(src_slice) = packet.utf8_bytes.get(start..start + len) else {
                    return false;
                };
                let Some(cached_slice) = self.text_bytes.get(text_cursor..text_cursor + len) else {
                    return false;
                };
                if src_slice != cached_slice {
                    return false;
                }
                text_cursor += len;
            }
            if node.kind == ELEMENT_KIND_RICH_TEXT {
                if let Some(ext_ref) = ext {
                    let spans = packet.rich_spans_for(ext_ref);
                    for span in spans {
                        let Some(cached_span) = self.span_keys.get(span_cursor) else {
                            return false;
                        };
                        if LayoutRichSpanKey::from_span(span) != *cached_span {
                            return false;
                        }
                        span_cursor += 1;
                    }
                }
            }
        }

        if text_cursor != self.text_bytes.len() || span_cursor != self.span_keys.len() {
            return false;
        }

        packet.layout_boxes_out.copy_from_slice(&self.boxes);
        true
    }

    /// Stores the solved layout keys, concatenated text bytes, rich span keys, and [`LayoutBox`] output.
    pub fn store<I: ImageMetrics>(&mut self, packet: &ValidatedFramePacket<'_>, images: &I) {
        self.valid = false;
        self.header = FrameHeaderKey::from_packet(packet);
        self.keys.clear();
        self.span_keys.clear();
        self.text_bytes.clear();
        self.boxes.clear();

        self.keys.reserve(packet.nodes.len());
        for (idx, node) in packet.nodes.iter().enumerate() {
            let ext = packet.node_ext(idx);
            let layout_ext = packet.node_layout_ext(idx);
            self.keys
                .push(LayoutNodeKey::from_node(node, ext, layout_ext, images));
            if (node.kind == ELEMENT_KIND_TEXT || node.kind == ELEMENT_KIND_RICH_TEXT)
                && node.text_utf8_length > 0
            {
                let start = node.text_utf8_offset as usize;
                let len = node.text_utf8_length as usize;
                if let Some(slice) = packet.utf8_bytes.get(start..start + len) {
                    self.text_bytes.extend_from_slice(slice);
                }
            }
            if node.kind == ELEMENT_KIND_RICH_TEXT {
                if let Some(ext_ref) = ext {
                    for span in packet.rich_spans_for(ext_ref) {
                        self.span_keys.push(LayoutRichSpanKey::from_span(span));
                    }
                }
            }
        }
        self.boxes.extend_from_slice(packet.layout_boxes_out);
        self.valid = true;
    }
}

impl Default for LayoutCache {
    fn default() -> Self {
        Self::new()
    }
}
