//! `M5b.1` canvas clip, point and palette tag validation.

use std::ptr::null;

use crate::abi::{
    validate_frame_packet, ColorToken, ElementNode, FramePacket, LayoutBox, RaviaStatus, Style,
    ELEMENT_KIND_CONTAINER, GPU_LITERAL_PALETTE_TAG, LITERAL_PALETTE_SENTINEL, NONE_INDEX,
};
use crate::abi_m5a::NodeExt;
use crate::abi_m5b1::{
    CanvasCommand, CanvasPoint, CANVAS_OP_LINE, CANVAS_OP_POLYLINE, CANVAS_OP_POP_CLIP,
    CANVAS_OP_PUSH_CLIP_RECT, ELEMENT_KIND_CANVAS,
};
use crate::tests_support::px;

fn lit(rgba: u32) -> ColorToken {
    ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: rgba,
    }
}

fn make_node(kind: u8, w: f32, h: f32) -> ElementNode {
    let mut style: Style = unsafe { std::mem::zeroed() };
    style.width = px(w);
    style.height = px(h);
    ElementNode {
        kind,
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

fn base_packet(nodes: &[ElementNode], boxes: &mut [LayoutBox], w: f32, h: f32) -> FramePacket {
    FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: null(),
        visual_effects: null(),
        node_count: nodes.len() as u32,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: w,
        logical_height: h,
        dpi_scale: 1.0,
        frame_flags: 0,
        ripples: null(),
        ripple_count: 0,
        reserved2: 0,
        node_ext_indices: null(),
        node_exts: null(),
        rich_text_spans: null(),
        selection_highlights: null(),
        node_ext_count: 0,
        rich_text_span_count: 0,
        selection_highlight_count: 0,
        os_text_scale: 1.0,
        image_crops: null(),
        gradients: null(),
        image_crop_count: 0,
        gradient_count: 0,
        canvas_commands: null(),
        canvas_points: null(),
        canvas_command_count: 0,
        canvas_point_count: 0,
        node_effect_indices: null(),
        node_effects: null(),
        extra_shadows: null(),
        node_effect_count: 0,
        extra_shadow_count: 0,
        node_layout_exts: null(),
        ..FramePacket::empty()
    }
}

#[test]
fn validate_rejects_unbalanced_canvas_clips_per_node() {
    let mut root = make_node(ELEMENT_KIND_CONTAINER, 100.0, 100.0);
    root.first_child_index = 1;
    root.child_count = 2;
    let mut c1 = make_node(ELEMENT_KIND_CANVAS, 50.0, 50.0);
    c1.next_sibling_index = 2;
    let c2 = make_node(ELEMENT_KIND_CANVAS, 50.0, 50.0);
    let nodes = [root, c1, c2];
    let mut boxes = [LayoutBox::default(); 3];

    // Canvas 1 pushes without popping; Canvas 2 pops without pushing — must fail per-node!
    let cmds = [
        CanvasCommand {
            op: CANVAS_OP_PUSH_CLIP_RECT,
            params: [0.0, 0.0, 40.0, 40.0, 0.0, 0.0, 0.0, 0.0, 0.0],
            ..CanvasCommand::default()
        },
        CanvasCommand {
            op: CANVAS_OP_POP_CLIP,
            ..CanvasCommand::default()
        },
    ];
    let ext_indices = [0_u16, 1, 2];
    let exts = [
        NodeExt {
            canvas_cmd_start: 0,
            canvas_cmd_count: 1,
            ..NodeExt::default()
        },
        NodeExt {
            canvas_cmd_start: 1,
            canvas_cmd_count: 1,
            ..NodeExt::default()
        },
    ];
    let mut pkt = base_packet(&nodes, &mut boxes, 100.0, 100.0);
    pkt.node_ext_indices = ext_indices.as_ptr();
    pkt.node_exts = exts.as_ptr();
    pkt.node_ext_count = exts.len() as u32;
    pkt.canvas_commands = cmds.as_ptr();
    pkt.canvas_command_count = cmds.len() as u32;

    let res = unsafe { validate_frame_packet(&raw const pkt) };
    assert_eq!(res.err(), Some(RaviaStatus::InvalidPacket));
}

#[test]
fn validate_rejects_oob_polyline_points_and_non_finite_params() {
    let nodes = [make_node(ELEMENT_KIND_CANVAS, 100.0, 100.0)];
    let mut boxes = [LayoutBox::default(); 1];
    let ext_indices = [1_u16];
    let exts = [NodeExt {
        canvas_cmd_start: 0,
        canvas_cmd_count: 1,
        ..NodeExt::default()
    }];
    let pts = [CanvasPoint { x: 1.0, y: 2.0 }];
    let bad_poly = [CanvasCommand {
        op: CANVAS_OP_POLYLINE,
        u0: 0,
        u1: 3, // out of bounds
        params: [2.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0],
        ..CanvasCommand::default()
    }];
    let mut pkt = base_packet(&nodes, &mut boxes, 100.0, 100.0);
    pkt.node_ext_indices = ext_indices.as_ptr();
    pkt.node_exts = exts.as_ptr();
    pkt.node_ext_count = 1;
    pkt.canvas_commands = bad_poly.as_ptr();
    pkt.canvas_command_count = 1;
    pkt.canvas_points = pts.as_ptr();
    pkt.canvas_point_count = 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    let nan_cmd = [CanvasCommand {
        op: CANVAS_OP_LINE,
        params: [f32::NAN, 0.0, 10.0, 10.0, 2.0, 0.0, 0.0, 0.0, 0.0],
        ..CanvasCommand::default()
    }];
    pkt.canvas_commands = nan_cmd.as_ptr();
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
}

#[test]
fn gpu_palette_tag_literal_does_not_collide_with_rclip_bits() {
    let tok = lit(0xFF00_00FF);
    assert_eq!(tok.gpu_palette_tag(), GPU_LITERAL_PALETTE_TAG);
    assert_eq!(tok.gpu_palette_tag() & 0x80, 0);
}
