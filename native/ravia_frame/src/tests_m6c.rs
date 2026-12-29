//! `M6c` node effect and extra shadow validation.

use std::mem::{align_of, size_of};
use std::ptr;

use crate::abi::{
    validate_frame_packet, ColorToken, ElementNode, FramePacket, LayoutBox, RaviaStatus,
    ELEMENT_KIND_CONTAINER, NONE_INDEX, UTF8_CAPACITY_BYTES,
};
use crate::abi_m6c::{
    ExtraShadow, NodeEffectExt, MAX_EXTRA_SHADOWS, MAX_EXTRA_SHADOWS_PER_NODE, MAX_NODE_EFFECTS,
    NODE_EFFECT_FLAG_HAS_BACKDROP_SATURATION,
};
use crate::tests_support::{default_style, literal_color, px};

fn make_root(w: f32, h: f32, bg: ColorToken, first_child: u32, child_count: u32) -> ElementNode {
    let mut style = default_style();
    style.width = px(w);
    style.height = px(h);
    style.background = bg;
    ElementNode {
        kind: ELEMENT_KIND_CONTAINER,
        interaction_flags: 0,
        event_slot_id: 0,
        first_child_index: first_child,
        next_sibling_index: NONE_INDEX,
        child_count,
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

fn build_packet(
    nodes: &[ElementNode],
    layout_out: &mut [LayoutBox],
    width: f32,
    height: f32,
    node_effects: &[NodeEffectExt],
    node_effect_indices: &[u16],
    extra_shadows: &[ExtraShadow],
) -> FramePacket {
    FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: layout_out.as_mut_ptr(),
        utf8_bytes: ptr::null(),
        visual_effects: ptr::null(),
        node_count: nodes.len() as u32,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: width,
        logical_height: height,
        dpi_scale: 1.0,
        frame_flags: 0,
        ripples: ptr::null(),
        ripple_count: 0,
        reserved2: 0,
        node_ext_indices: ptr::null(),
        node_exts: ptr::null(),
        rich_text_spans: ptr::null(),
        selection_highlights: ptr::null(),
        node_ext_count: 0,
        rich_text_span_count: 0,
        selection_highlight_count: 0,
        os_text_scale: 1.0,
        image_crops: ptr::null(),
        gradients: ptr::null(),
        image_crop_count: 0,
        gradient_count: 0,
        canvas_commands: ptr::null(),
        canvas_points: ptr::null(),
        canvas_command_count: 0,
        canvas_point_count: 0,
        node_effect_indices: if node_effect_indices.is_empty() {
            ptr::null()
        } else {
            node_effect_indices.as_ptr()
        },
        node_effects: if node_effects.is_empty() {
            ptr::null()
        } else {
            node_effects.as_ptr()
        },
        extra_shadows: if extra_shadows.is_empty() {
            ptr::null()
        } else {
            extra_shadows.as_ptr()
        },
        node_effect_count: node_effects.len() as u32,
        extra_shadow_count: extra_shadows.len() as u32,
        node_layout_exts: ptr::null(),
        ..FramePacket::empty()
    }
}

#[test]
fn m6c_abi_sizes_sanitizers_and_packet_validation() {
    assert_eq!(size_of::<NodeEffectExt>(), 32);
    assert_eq!(align_of::<NodeEffectExt>(), 4);
    assert_eq!(size_of::<ExtraShadow>(), 24);
    assert_eq!(align_of::<ExtraShadow>(), 4);
    assert_eq!(size_of::<FramePacket>(), 280);
    assert_eq!(UTF8_CAPACITY_BYTES, 318_464);

    // Sanitizer clamping & sentinel defaults.
    let mut fx = NodeEffectExt::default();
    assert!((fx.safe_backdrop_saturation() - 1.0).abs() < 1e-6);
    assert!((fx.safe_backdrop_blur_px() - 0.0).abs() < 1e-6);
    assert!((fx.safe_foreground_blur_px() - 0.0).abs() < 1e-6);
    fx.backdrop_blur_px = f32::NAN;
    fx.foreground_blur_px = 500.0;
    fx.flags = NODE_EFFECT_FLAG_HAS_BACKDROP_SATURATION;
    fx.backdrop_saturation = 0.0;
    assert!((fx.safe_backdrop_blur_px() - 0.0).abs() < 1e-6);
    assert!((fx.safe_foreground_blur_px() - 128.0).abs() < 1e-6);
    assert!((fx.safe_backdrop_saturation() - 0.0).abs() < 1e-6);
    fx.backdrop_saturation = 99.0;
    assert!((fx.safe_backdrop_saturation() - 4.0).abs() < 1e-6);

    let nodes = [make_root(
        64.0,
        64.0,
        literal_color(0x0000_00FF),
        NONE_INDEX,
        0,
    )];
    let mut layout = [LayoutBox::default(); 1];

    // Valid empty M6c slices pass.
    let pkt = build_packet(&nodes, &mut layout, 64.0, 64.0, &[], &[], &[]);
    assert!(unsafe { validate_frame_packet(&raw const pkt) }.is_ok());

    // OOB node_effect_index (> node_effect_count) rejected.
    let effects = [NodeEffectExt::default()];
    let bad_idx = [2u16];
    let pkt = build_packet(&nodes, &mut layout, 64.0, 64.0, &effects, &bad_idx, &[]);
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    // Missing node_effect_indices when node_effect_count > 0 rejected.
    let pkt = build_packet(&nodes, &mut layout, 64.0, 64.0, &effects, &[], &[]);
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::NullPointer)
    );

    // extra_shadow_count > MAX_EXTRA_SHADOWS_PER_NODE (3) rejected.
    let bad_fx = [NodeEffectExt {
        extra_shadow_start: 0,
        extra_shadow_count: MAX_EXTRA_SHADOWS_PER_NODE + 1,
        ..NodeEffectExt::default()
    }];
    let idx = [1u16];
    let shadows = [ExtraShadow::default(); 4];
    let pkt = build_packet(&nodes, &mut layout, 64.0, 64.0, &bad_fx, &idx, &shadows);
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    // extra_shadow_start + extra_shadow_count > extra_shadow_count rejected.
    let oob_fx = [NodeEffectExt {
        extra_shadow_start: 2,
        extra_shadow_count: 2,
        ..NodeEffectExt::default()
    }];
    let shadows2 = [ExtraShadow::default(); 3];
    let pkt = build_packet(&nodes, &mut layout, 64.0, 64.0, &oob_fx, &idx, &shadows2);
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    // Count limits enforced.
    let mut pkt = build_packet(&nodes, &mut layout, 64.0, 64.0, &[], &[], &[]);
    pkt.node_effect_count = (MAX_NODE_EFFECTS as u32) + 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
    pkt.node_effect_count = 0;
    pkt.extra_shadow_count = (MAX_EXTRA_SHADOWS as u32) + 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
}
