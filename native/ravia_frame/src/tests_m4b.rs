//! `M4b` ripple, icon and overlay placement validation.

use std::ptr;

use crate::abi::{
    validate_frame_packet, ElementNode, FramePacket, LayoutBox, RaviaStatus,
    ELEMENT_KIND_CONTAINER, NONE_INDEX,
};
use crate::abi_m4b::{RippleEffect, ELEMENT_KIND_ICON, MAX_RIPPLES};
use crate::tests_support::{default_style, literal_color, make_node, px};

#[test]
fn ripple_and_icon_ffi_validation_rejects_malformed_packets() {
    let mut node = make_node(ELEMENT_KIND_CONTAINER, default_style());
    node.style.width = px(100.0);
    node.style.height = px(40.0);
    let nodes = [node];
    let mut boxes = [LayoutBox::default(); 1];

    let dummy_ripple = RippleEffect {
        target_node_index: 0,
        origin_u: 0.5,
        origin_v: 0.5,
        radius_pt: 20.0,
        alpha: 0.2,
        softness_pt: 0.0,
        color: literal_color(0xFFFF_FFFF),
    };
    let too_many = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        ripples: &raw const dummy_ripple,
        node_count: 1,
        ripple_count: (MAX_RIPPLES as u32) + 1,
        root_node_index: 0,
        logical_width: 100.0,
        logical_height: 40.0,
        dpi_scale: 1.0,
        ..FramePacket::empty()
    };
    assert_eq!(
        unsafe { validate_frame_packet(&raw const too_many) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    let null_ripples = FramePacket {
        ripples: ptr::null(),
        ripple_count: 1,
        ..too_many
    };
    assert_eq!(
        unsafe { validate_frame_packet(&raw const null_ripples) }.err(),
        Some(RaviaStatus::NullPointer)
    );

    let oob_ripple = RippleEffect {
        target_node_index: 5,
        ..dummy_ripple
    };
    let oob_packet = FramePacket {
        ripples: &raw const oob_ripple,
        ripple_count: 1,
        ..too_many
    };
    assert_eq!(
        unsafe { validate_frame_packet(&raw const oob_packet) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    let nan_ripple = RippleEffect {
        radius_pt: f32::NAN,
        ..dummy_ripple
    };
    let nan_packet = FramePacket {
        ripples: &raw const nan_ripple,
        ripple_count: 1,
        ..too_many
    };
    assert_eq!(
        unsafe { validate_frame_packet(&raw const nan_packet) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    // Ripple buffer overlapping `layout_boxes_out` is rejected with InvalidPacket.
    let overlap_packet = FramePacket {
        ripples: boxes.as_ptr().cast::<RippleEffect>(),
        ripple_count: 1,
        ..too_many
    };
    assert_eq!(
        unsafe { validate_frame_packet(&raw const overlap_packet) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
}

#[test]
fn icon_ffi_validation_rejects_oob_and_invalid_utf8_paths() {
    let mut boxes = [LayoutBox::default(); 1];
    let mut bad_icon = make_node(ELEMENT_KIND_ICON, default_style());
    bad_icon.text_utf8_offset = 0;
    bad_icon.text_utf8_length = 8; // OOB when utf8_byte_count == 0
    let bad_icon_nodes = [bad_icon];
    let bad_icon_pkt = FramePacket {
        nodes: bad_icon_nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        node_count: 1,
        root_node_index: 0,
        logical_width: 100.0,
        logical_height: 40.0,
        dpi_scale: 1.0,
        ..FramePacket::empty()
    };
    assert_eq!(
        unsafe { validate_frame_packet(&raw const bad_icon_pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    // Invalid UTF-8 in IconPath -> InvalidUtf8.
    let bad_utf8 = [0xFF_u8, 0xFE_u8];
    let mut bad_utf8_icon = make_node(ELEMENT_KIND_ICON, default_style());
    bad_utf8_icon.text_utf8_offset = 0;
    bad_utf8_icon.text_utf8_length = 2;
    let bad_utf8_nodes = [bad_utf8_icon];
    let bad_utf8_pkt = FramePacket {
        nodes: bad_utf8_nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: bad_utf8.as_ptr(),
        node_count: 1,
        utf8_byte_count: 2,
        root_node_index: 0,
        logical_width: 100.0,
        logical_height: 40.0,
        dpi_scale: 1.0,
        ..FramePacket::empty()
    };
    assert_eq!(
        unsafe { validate_frame_packet(&raw const bad_utf8_pkt) }.err(),
        Some(RaviaStatus::InvalidUtf8)
    );
}

#[test]
fn validate_frame_packet_accepts_viewport_point_and_rejects_12() {
    let mut style = default_style();
    style.overlay_placement = ravia_geometry::overlay::PLACEMENT_VIEWPORT_POINT;
    let node = ElementNode {
        kind: ELEMENT_KIND_CONTAINER,
        first_child_index: NONE_INDEX,
        next_sibling_index: NONE_INDEX,
        child_count: 0,
        text_utf8_offset: 0,
        text_utf8_length: 0,
        component_id: 1,
        stable_key: 1,
        interaction_flags: 0,
        event_slot_id: 0,
        scroll_offset_x: 0.0,
        scroll_offset_y: 0.0,
        overlay_anchor_index: NONE_INDEX,
        style,
    };
    let mut boxes = [LayoutBox::default(); 1];
    let pkt_ok = FramePacket {
        nodes: &raw const node,
        layout_boxes_out: boxes.as_mut_ptr(),
        node_count: 1,
        root_node_index: 0,
        logical_width: 400.0,
        logical_height: 800.0,
        dpi_scale: 1.0,
        ..FramePacket::empty()
    };
    assert!(unsafe { validate_frame_packet(&raw const pkt_ok) }.is_ok());

    let mut bad_node = node;
    bad_node.style.overlay_placement = 12;
    let pkt_bad = FramePacket {
        nodes: &raw const bad_node,
        layout_boxes_out: boxes.as_mut_ptr(),
        node_count: 1,
        root_node_index: 0,
        logical_width: 400.0,
        logical_height: 800.0,
        dpi_scale: 1.0,
        ..FramePacket::empty()
    };
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt_bad) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
}
