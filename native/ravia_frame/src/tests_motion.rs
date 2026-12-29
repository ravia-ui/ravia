//! Visual effect table validation.

use std::ptr;

use crate::abi::{
    validate_frame_packet, ElementNode, FramePacket, LayoutBox, RaviaStatus, Style,
    ELEMENT_KIND_CONTAINER, NONE_INDEX,
};
use crate::abi_visual::{VisualEffect, MAX_VISUAL_EFFECTS, STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT};
use crate::tests_support::default_style;

fn node_container(style: Style) -> ElementNode {
    ElementNode {
        kind: ELEMENT_KIND_CONTAINER,
        interaction_flags: 0,
        event_slot_id: 0,
        first_child_index: NONE_INDEX,
        next_sibling_index: NONE_INDEX,
        child_count: 0,
        text_utf8_offset: 0,
        text_utf8_length: 0,
        component_id: 1,
        stable_key: 1,
        scroll_offset_x: 0.0,
        scroll_offset_y: 0.0,
        overlay_anchor_index: NONE_INDEX,
        style,
    }
}

#[test]
fn visual_effect_validation_rejects_malformed_packets() {
    // 1. Empty node_count with null visual_effects + count > 0 must fail before early return.
    let bad_empty = FramePacket {
        nodes: ptr::null(),
        layout_boxes_out: ptr::null_mut(),
        utf8_bytes: ptr::null(),
        visual_effects: ptr::null(),
        node_count: 0,
        utf8_byte_count: 0,
        visual_effect_count: 1,
        root_node_index: NONE_INDEX,
        logical_width: 100.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let res = unsafe { validate_frame_packet(&raw const bad_empty) };
    assert_eq!(res.err(), Some(RaviaStatus::NullPointer));

    // 2. Count exceeding MAX_VISUAL_EFFECTS must fail with InvalidPacket.
    let dummy_fx = VisualEffect::IDENTITY;
    let over_cap = FramePacket {
        visual_effects: &raw const dummy_fx,
        visual_effect_count: (MAX_VISUAL_EFFECTS as u32) + 1,
        ..bad_empty
    };
    let res2 = unsafe { validate_frame_packet(&raw const over_cap) };
    assert_eq!(res2.err(), Some(RaviaStatus::InvalidPacket));

    // 3. Node referencing VisualEffectIndex > visual_effect_count must fail with InvalidPacket.
    let mut style = default_style();
    style.flags = 2 << STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT;
    let nodes = [node_container(style)];
    let mut boxes = [LayoutBox::default()];
    let effects = [VisualEffect::IDENTITY];
    let bad_index = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: ptr::null(),
        visual_effects: effects.as_ptr(),
        node_count: 1,
        utf8_byte_count: 0,
        visual_effect_count: 1,
        root_node_index: 0,
        logical_width: 100.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let res3 = unsafe { validate_frame_packet(&raw const bad_index) };
    assert_eq!(res3.err(), Some(RaviaStatus::InvalidPacket));

    // 4. Overlapping visual_effects and layout_boxes_out must fail with InvalidPacket.
    let mut shared_buf = [0_u64; 8];
    let overlap_pkt = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: shared_buf.as_mut_ptr().cast::<LayoutBox>(),
        utf8_bytes: ptr::null(),
        visual_effects: shared_buf.as_ptr().cast::<VisualEffect>(),
        node_count: 1,
        utf8_byte_count: 0,
        visual_effect_count: 1,
        root_node_index: 0,
        logical_width: 100.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let res4 = unsafe { validate_frame_packet(&raw const overlap_pkt) };
    assert_eq!(res4.err(), Some(RaviaStatus::InvalidPacket));
}
