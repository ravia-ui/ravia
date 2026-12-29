//! Packet and scene-tree validation tests.

use crate::abi::{validate_frame_packet, ColorToken, FramePacket, LayoutBox, RaviaStatus};
use crate::tests_support::{default_style, make_node};

#[test]
fn packet_validation_rejects_null_cycles_and_bad_utf8() {
    // SAFETY: Testing null pointer handling.
    assert_eq!(
        unsafe { validate_frame_packet(std::ptr::null()) }.err(),
        Some(RaviaStatus::NullPointer)
    );

    //Cycle detection (node 0 -> child 1 -> child 0)
    let mut nodes = [make_node(0, default_style()), make_node(0, default_style())];
    nodes[0].first_child_index = 1;
    nodes[0].child_count = 1;
    nodes[1].first_child_index = 0;
    nodes[1].child_count = 1;
    let mut boxes = [LayoutBox::default(); 2];
    let packet = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: std::ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: 2,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    // SAFETY: Stack arrays stay alive for call.
    assert_eq!(
        unsafe { validate_frame_packet(&raw const packet) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    let bad_utf8 = [0xFF_u8, 0xFE_u8];
    let mut text_node = [make_node(1, default_style())];
    text_node[0].text_utf8_offset = 0;
    text_node[0].text_utf8_length = 2;
    let mut box1 = [LayoutBox::default(); 1];
    let utf8_packet = FramePacket {
        nodes: text_node.as_ptr(),
        layout_boxes_out: box1.as_mut_ptr(),
        utf8_bytes: bad_utf8.as_ptr(),
        visual_effects: std::ptr::null(),
        node_count: 1,
        utf8_byte_count: 2,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    // SAFETY: Stack arrays stay alive for call.
    assert_eq!(
        unsafe { validate_frame_packet(&raw const utf8_packet) }.err(),
        Some(RaviaStatus::InvalidUtf8)
    );
}

#[test]
fn packet_validation_rejects_overlapping_slices_and_unreachable_cycles() {
    let mut nodes = [make_node(0, default_style())];
    let overlap_packet = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: nodes.as_mut_ptr().cast::<LayoutBox>(),
        utf8_bytes: std::ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: 1,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    // SAFETY: Validation checks pointer disjointness before dereferencing slices.
    assert_eq!(
        unsafe { validate_frame_packet(&raw const overlap_packet) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    let mut orphan_nodes = [
        make_node(0, default_style()),
        make_node(0, default_style()),
        make_node(0, default_style()),
    ];
    orphan_nodes[1].first_child_index = 2;
    orphan_nodes[2].next_sibling_index = 1;
    let mut boxes = [LayoutBox::default(); 3];
    let orphan_packet = FramePacket {
        nodes: orphan_nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: std::ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: 3,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    // SAFETY: Valid disjoint stack slices.
    assert_eq!(
        unsafe { validate_frame_packet(&raw const orphan_packet) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    // Linear chain exceeding MAX_TREE_DEPTH (128) must be rejected before recursive layout/GPU passes.
    let mut deep_nodes = vec![make_node(0, default_style()); 130];
    for (i, node) in deep_nodes.iter_mut().enumerate().take(129_usize) {
        node.first_child_index = (i + 1) as u32;
        node.child_count = 1;
    }
    let mut deep_boxes = vec![LayoutBox::default(); 130];
    let deep_packet = FramePacket {
        nodes: deep_nodes.as_ptr(),
        layout_boxes_out: deep_boxes.as_mut_ptr(),
        utf8_bytes: std::ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: 130,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    // SAFETY: Valid disjoint slices.
    assert_eq!(
        unsafe { validate_frame_packet(&raw const deep_packet) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
}

#[test]
fn m2a_validation_rejects_bad_overlay_anchor_root_portal_and_overflow_enums() {
    use crate::abi::STYLE_FLAG_OVERLAY_PORTAL;

    let mut root_portal = default_style();
    root_portal.flags = STYLE_FLAG_OVERLAY_PORTAL;
    let nodes = [make_node(0, root_portal)];
    let mut boxes = [LayoutBox::default()];
    let pkt = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: std::ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: 1,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 200.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    // SAFETY: Stack pointers valid for call.
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    let mut bad_enum = default_style();
    bad_enum.overflow_y = 4;
    let nodes_bad_enum = [make_node(0, bad_enum)];
    let pkt_bad_enum = FramePacket {
        nodes: nodes_bad_enum.as_ptr(),
        ..pkt
    };
    // SAFETY: Stack pointers valid for call.
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt_bad_enum) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    let mut bad_anchor = make_node(0, default_style());
    bad_anchor.overlay_anchor_index = 0; // self-anchor rejected
    let nodes_self = [bad_anchor];
    let pkt_self = FramePacket {
        nodes: nodes_self.as_ptr(),
        ..pkt
    };
    // SAFETY: Stack pointers valid for call.
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt_self) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
}

#[test]
fn m4e_color_token_theme_opacity_visibility() {
    use crate::abi::THEME_ALPHA_SCALE_FLAG;

    let accent_full = ColorToken {
        palette_index: 9,
        reserved: 0,
        literal_rgba8: 0,
    };
    let accent_half = ColorToken {
        palette_index: 9,
        reserved: 0,
        literal_rgba8: THEME_ALPHA_SCALE_FLAG | 128,
    };
    let accent_zero = ColorToken {
        palette_index: 9,
        reserved: 0,
        literal_rgba8: THEME_ALPHA_SCALE_FLAG,
    };
    let custom_full = ColorToken {
        palette_index: 24,
        reserved: 0,
        literal_rgba8: 0,
    };
    let custom_zero = ColorToken {
        palette_index: 24,
        reserved: 0,
        literal_rgba8: THEME_ALPHA_SCALE_FLAG,
    };

    assert!(accent_full.is_visible());
    assert!(accent_half.is_visible());
    assert!(!accent_zero.is_visible());
    assert!(custom_full.is_visible());
    assert!(!custom_zero.is_visible());
}
