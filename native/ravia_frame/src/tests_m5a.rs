//! `M5a.1` rich text, selection and text scale validation.

use std::mem::{align_of, size_of};
use std::ptr;

use crate::abi::{
    validate_frame_packet, ColorToken, ElementNode, FramePacket, LayoutBox, RaviaStatus, Style,
    LITERAL_PALETTE_SENTINEL, UTF8_CAPACITY_BYTES,
};
use crate::abi_m5a::{
    sanitize_os_text_scale, NodeExt, RichTextSpan, SelectionHighlight, ELEMENT_KIND_RICH_TEXT,
    MAX_NODE_EXTS, MAX_RICH_TEXT_SPANS, MAX_SELECTION_HIGHLIGHTS,
};
use crate::tests_support::{default_style, make_node};

fn literal_rgba(r: u8, g: u8, b: u8, a: u8) -> ColorToken {
    ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: ((u32::from(r)) << 24)
            | ((u32::from(g)) << 16)
            | ((u32::from(b)) << 8)
            | u32::from(a),
    }
}

#[test]
#[allow(clippy::too_many_lines)]
fn m5a1_abi_sizes_and_packet_validation() {
    assert_eq!(size_of::<ElementNode>(), 256);
    assert_eq!(size_of::<Style>(), 212);
    assert_eq!(size_of::<NodeExt>(), 32);
    assert_eq!(align_of::<NodeExt>(), 4);
    assert_eq!(size_of::<RichTextSpan>(), 32);
    assert_eq!(align_of::<RichTextSpan>(), 4);
    assert_eq!(size_of::<SelectionHighlight>(), 24);
    assert_eq!(align_of::<SelectionHighlight>(), 4);
    assert_eq!(size_of::<FramePacket>(), 280);
    assert_eq!(align_of::<FramePacket>(), 8);
    assert_eq!(UTF8_CAPACITY_BYTES, 318_464);

    // os_text_scale sanitization
    assert!((sanitize_os_text_scale(0.0).unwrap() - 1.0).abs() < 1e-6);
    assert!((sanitize_os_text_scale(0.2).unwrap() - 0.5).abs() < 1e-6);
    assert!((sanitize_os_text_scale(10.0).unwrap() - 4.0).abs() < 1e-6);
    assert_eq!(
        sanitize_os_text_scale(-1.0),
        Err(RaviaStatus::InvalidArgument)
    );
    assert_eq!(
        sanitize_os_text_scale(f32::NAN),
        Err(RaviaStatus::InvalidArgument)
    );
    assert_eq!(
        sanitize_os_text_scale(f32::INFINITY),
        Err(RaviaStatus::InvalidArgument)
    );

    // Reject invalid UTF-8 char boundary in RichTextSpan and SelectionHighlight
    let text = "Hello ✨ world";
    let utf8 = text.as_bytes();
    let mut node = make_node(ELEMENT_KIND_RICH_TEXT, default_style());
    node.text_utf8_offset = 0;
    node.text_utf8_length = utf8.len() as u32;
    let nodes = [node];
    let mut boxes = [LayoutBox::default()];
    let ext_indices = [1u16];
    let exts = [NodeExt {
        rich_span_start: 0,
        rich_span_count: 1,
        ..NodeExt::default()
    }];
    // Byte 7 is inside the 3-byte UTF-8 sequence of '✨' (bytes 6..9)
    let bad_span = [RichTextSpan {
        byte_start: 7,
        byte_length: 2,
        letter_spacing_px: f32::NAN,
        ..RichTextSpan::default()
    }];
    let mut pkt = FramePacket::empty();
    pkt.nodes = nodes.as_ptr();
    pkt.layout_boxes_out = boxes.as_mut_ptr();
    pkt.utf8_bytes = utf8.as_ptr();
    pkt.node_count = 1;
    pkt.utf8_byte_count = utf8.len() as u32;
    pkt.root_node_index = 0;
    pkt.logical_width = 400.0;
    pkt.logical_height = 200.0;
    pkt.dpi_scale = 1.0;
    pkt.node_ext_indices = ext_indices.as_ptr();
    pkt.node_exts = exts.as_ptr();
    pkt.node_ext_count = 1;
    pkt.rich_text_spans = bad_span.as_ptr();
    pkt.rich_text_span_count = 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidUtf8)
    );

    // Valid char-boundary span succeeds, while invalid SelectionHighlight boundary fails
    let good_span = [RichTextSpan {
        byte_start: 0,
        byte_length: utf8.len() as u32,
        letter_spacing_px: f32::NAN,
        ..RichTextSpan::default()
    }];
    pkt.rich_text_spans = good_span.as_ptr();
    assert!(unsafe { validate_frame_packet(&raw const pkt) }.is_ok());

    let bad_hl = [SelectionHighlight {
        target_node_index: 0,
        start_byte: 7,
        end_byte: 9,
        color: literal_rgba(59, 130, 246, 92),
        reserved: 0,
    }];
    pkt.selection_highlights = bad_hl.as_ptr();
    pkt.selection_highlight_count = 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidUtf8)
    );

    // OOB target_node_index on SelectionHighlight fails
    let oob_hl = [SelectionHighlight {
        target_node_index: 5,
        start_byte: 0,
        end_byte: 5,
        color: literal_rgba(59, 130, 246, 92),
        reserved: 0,
    }];
    pkt.selection_highlights = oob_hl.as_ptr();
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    // Over-limit side-table counts fail cleanly
    pkt.selection_highlights = ptr::null();
    pkt.selection_highlight_count = (MAX_SELECTION_HIGHLIGHTS as u32) + 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
    pkt.selection_highlight_count = 0;
    pkt.node_ext_count = (MAX_NODE_EXTS as u32) + 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
    pkt.node_ext_count = 1;
    pkt.rich_text_span_count = (MAX_RICH_TEXT_SPANS as u32) + 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
}
