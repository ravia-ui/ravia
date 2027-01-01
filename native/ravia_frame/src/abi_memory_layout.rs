//! Offset assertions for [`crate::abi`] fields that its own assertion block does not pin.
//!
//! Size and alignment do not change when two fields of the same size swap places, so each such
//! field is pinned here. `RustDeclarationParityTests` in `tests/Ravia.Engine.Tests` compares these numbers with C#.

use std::mem::offset_of;

use crate::abi::{
    ColorToken, Corners, Dimension, Edges, ElementNode, FramePacket, RaviaDecodedImageInfo,
    RaviaImageCacheStats, RaviaImageHandle, RaviaRenderStats, Style, ThemePalette,
};

const _: () = {
    assert!(offset_of!(Dimension, unit) == 0);
    assert!(offset_of!(Dimension, value) == 4);
    assert!(offset_of!(Edges, top) == 0);
    assert!(offset_of!(Edges, right) == 4);
    assert!(offset_of!(Edges, bottom) == 8);
    assert!(offset_of!(Edges, left) == 12);
    assert!(offset_of!(Corners, top_left) == 0);
    assert!(offset_of!(Corners, top_right) == 4);
    assert!(offset_of!(Corners, bottom_right) == 8);
    assert!(offset_of!(Corners, bottom_left) == 12);
    assert!(offset_of!(ColorToken, palette_index) == 0);
    assert!(offset_of!(ColorToken, reserved) == 2);
    assert!(offset_of!(ColorToken, literal_rgba8) == 4);
    assert!(offset_of!(ThemePalette, colors) == 0);
    assert!(offset_of!(Style, direction) == 0);
    assert!(offset_of!(Style, justify_content) == 1);
    assert!(offset_of!(Style, align_items) == 2);
    assert!(offset_of!(Style, flex_wrap) == 3);
    assert!(offset_of!(Style, position) == 4);
    assert!(offset_of!(Style, overflow) == 5);
    assert!(offset_of!(Style, font_weight) == 6);
    assert!(offset_of!(Style, height) == 16);
    assert!(offset_of!(Style, min_width) == 24);
    assert!(offset_of!(Style, min_height) == 32);
    assert!(offset_of!(Style, max_width) == 40);
    assert!(offset_of!(Style, max_height) == 48);
    assert!(offset_of!(Style, margin) == 72);
    assert!(offset_of!(Style, flex_shrink) == 108);
    assert!(offset_of!(Style, flex_basis) == 112);
    assert!(offset_of!(Style, gap_row) == 120);
    assert!(offset_of!(Style, gap_column) == 124);
    assert!(offset_of!(Style, border_width) == 144);
    assert!(offset_of!(Style, font_size) == 148);
    assert!(offset_of!(Style, line_height) == 152);
    assert!(offset_of!(Style, flags) == 156);
    assert!(offset_of!(Style, border_color) == 168);
    assert!(offset_of!(Style, text_color) == 176);
    assert!(offset_of!(Style, shadow_offset_y) == 188);
    assert!(offset_of!(Style, shadow_blur) == 192);
    assert!(offset_of!(Style, shadow_spread) == 196);
    assert!(offset_of!(RaviaImageHandle, id) == 0);
    assert!(offset_of!(RaviaImageHandle, generation) == 4);
    assert!(offset_of!(RaviaDecodedImageInfo, natural_width) == 0);
    assert!(offset_of!(RaviaDecodedImageInfo, natural_height) == 4);
    assert!(offset_of!(RaviaDecodedImageInfo, decoded_width) == 8);
    assert!(offset_of!(RaviaDecodedImageInfo, decoded_height) == 12);
    assert!(offset_of!(RaviaImageCacheStats, resident_bytes) == 0);
    assert!(offset_of!(RaviaImageCacheStats, budget_bytes) == 8);
    assert!(offset_of!(RaviaImageCacheStats, atlas_image_count) == 16);
    assert!(offset_of!(RaviaImageCacheStats, standalone_image_count) == 20);
    assert!(offset_of!(RaviaImageCacheStats, atlas_allocated) == 24);
    assert!(offset_of!(RaviaImageCacheStats, reserved) == 28);
    assert!(offset_of!(ElementNode, kind) == 0);
    assert!(offset_of!(ElementNode, next_sibling_index) == 8);
    assert!(offset_of!(ElementNode, child_count) == 12);
    assert!(offset_of!(ElementNode, text_utf8_offset) == 16);
    assert!(offset_of!(ElementNode, text_utf8_length) == 20);
    assert!(offset_of!(ElementNode, component_id) == 24);
    assert!(offset_of!(ElementNode, stable_key) == 28);
    assert!(offset_of!(FramePacket, nodes) == 0);
    assert!(offset_of!(FramePacket, layout_boxes_out) == 8);
    assert!(offset_of!(FramePacket, utf8_bytes) == 16);
    assert!(offset_of!(FramePacket, utf8_byte_count) == 36);
    assert!(offset_of!(FramePacket, root_node_index) == 44);
    assert!(offset_of!(FramePacket, logical_width) == 48);
    assert!(offset_of!(FramePacket, logical_height) == 52);
    assert!(offset_of!(FramePacket, reserved2) == 76);
    assert!(offset_of!(RaviaRenderStats, draw_calls) == 0);
    assert!(offset_of!(RaviaRenderStats, instance_count) == 4);
    assert!(offset_of!(RaviaRenderStats, glyph_count) == 8);
    assert!(offset_of!(RaviaRenderStats, atlas_used_bytes) == 12);
};
