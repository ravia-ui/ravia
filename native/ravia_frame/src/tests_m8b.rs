//! `M8b` canvas path and transform validation.

use crate::abi::{ElementNode, RaviaStatus, Style, NONE_INDEX};
use crate::abi_m5a::NodeExt;
use crate::abi_m5b1::{
    validate_canvas_commands, validate_canvas_node, validate_path_verb_stream, CanvasCommand,
    CanvasPoint, CANVAS_FLAG_FILL_ACTIVE, CANVAS_OP_PATH, CANVAS_OP_POP_TRANSFORM,
    CANVAS_OP_PUSH_TRANSFORM, CANVAS_OP_RECT, CANVAS_OP_TEXT, CANVAS_PATH_VERB_CLOSE,
    CANVAS_PATH_VERB_CUBIC_TO, CANVAS_PATH_VERB_LINE_TO, CANVAS_PATH_VERB_MOVE_TO,
    ELEMENT_KIND_CANVAS, MAX_CANVAS_TRANSFORM_DEPTH,
};

fn build_valid_path_points() -> Vec<CanvasPoint> {
    vec![
        CanvasPoint {
            x: CANVAS_PATH_VERB_MOVE_TO as f32,
            y: 0.0,
        },
        CanvasPoint { x: 10.0, y: 10.0 },
        CanvasPoint {
            x: CANVAS_PATH_VERB_LINE_TO as f32,
            y: 0.0,
        },
        CanvasPoint { x: 90.0, y: 10.0 },
        CanvasPoint {
            x: CANVAS_PATH_VERB_CUBIC_TO as f32,
            y: 0.0,
        },
        CanvasPoint { x: 95.0, y: 50.0 },
        CanvasPoint { x: 50.0, y: 95.0 },
        CanvasPoint { x: 10.0, y: 90.0 },
        CanvasPoint {
            x: CANVAS_PATH_VERB_CLOSE as f32,
            y: 0.0,
        },
    ]
}

#[test]
fn rust_abi_rejects_malformed_path_unbalanced_transform_and_invalid_utf8() {
    // 1. Unknown path verb tag (99) rejected with InvalidPacket.
    let bad_verb = [
        CanvasPoint { x: 99.0, y: 0.0 },
        CanvasPoint { x: 1.0, y: 2.0 },
    ];
    assert_eq!(
        validate_path_verb_stream(&bad_verb),
        Err(RaviaStatus::InvalidPacket)
    );

    // 2. Truncated CubicTo (only 2 trailing points instead of 3) rejected with InvalidPacket.
    let truncated_cubic = [
        CanvasPoint {
            x: CANVAS_PATH_VERB_CUBIC_TO as f32,
            y: 0.0,
        },
        CanvasPoint { x: 1.0, y: 2.0 },
        CanvasPoint { x: 3.0, y: 4.0 },
    ];
    assert_eq!(
        validate_path_verb_stream(&truncated_cubic),
        Err(RaviaStatus::InvalidPacket)
    );

    // 3. Valid verb stream passes.
    let good_pts = build_valid_path_points();
    assert_eq!(validate_path_verb_stream(&good_pts), Ok(()));

    // 4. Out-of-range fill and stroke gradient indices rejected with InvalidPacket.
    let bad_fill_grad = [CanvasCommand {
        op: CANVAS_OP_PATH,
        flags: CANVAS_FLAG_FILL_ACTIVE,
        aux: 3, // 1-based gradient index 3 > gradient_count(1)
        u0: 0,
        u1: good_pts.len() as u32,
        params: [0.0, 4.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0],
        ..CanvasCommand::default()
    }];
    let res = unsafe { validate_canvas_commands(bad_fill_grad.as_ptr(), 1, &good_pts, b"ok", 1) };
    assert_eq!(res, Err(RaviaStatus::InvalidPacket));

    let bad_stroke_grad = [CanvasCommand {
        op: CANVAS_OP_PATH,
        flags: CANVAS_FLAG_FILL_ACTIVE,
        u0: 0,
        u1: good_pts.len() as u32,
        params: [2.0, 4.0, 0.0, 0.0, 0.0, 1.0, 0.0, 5.0, 0.0], // stroke grad 5 > 1
        ..CanvasCommand::default()
    }];
    let res = unsafe { validate_canvas_commands(bad_stroke_grad.as_ptr(), 1, &good_pts, b"ok", 1) };
    assert_eq!(res, Err(RaviaStatus::InvalidPacket));

    // 5. Invalid UTF-8 in CANVAS_OP_TEXT rejected with InvalidPacket.
    let bad_utf8: [u8; 3] = [0xFF, 0xFE, 0xFD];
    let bad_text_cmd = [CanvasCommand {
        op: CANVAS_OP_TEXT,
        u0: 0,
        u1: 3,
        params: [0.0, 0.0, 100.0, 14.0, 1.25, 0.0, 1.0, 0.0, 0.0],
        ..CanvasCommand::default()
    }];
    let res = unsafe { validate_canvas_commands(bad_text_cmd.as_ptr(), 1, &[], &bad_utf8, 0) };
    assert_eq!(res, Err(RaviaStatus::InvalidPacket));

    // 6. Out-of-range fill gradient on CANVAS_OP_RECT rejected.
    let bad_rect_grad = [CanvasCommand {
        op: CANVAS_OP_RECT,
        flags: CANVAS_FLAG_FILL_ACTIVE,
        aux: 2,
        params: [0.0, 0.0, 20.0, 20.0, 0.0, 0.0, 0.0, 0.0, 0.0],
        ..CanvasCommand::default()
    }];
    let res = unsafe { validate_canvas_commands(bad_rect_grad.as_ptr(), 1, &[], &[], 0) };
    assert_eq!(res, Err(RaviaStatus::InvalidPacket));
}

#[test]
fn rust_abi_rejects_unbalanced_or_deep_canvas_transforms() {
    let node = ElementNode {
        kind: ELEMENT_KIND_CANVAS,
        interaction_flags: 0,
        event_slot_id: 0,
        first_child_index: NONE_INDEX,
        next_sibling_index: NONE_INDEX,
        child_count: 0,
        text_utf8_offset: 0,
        text_utf8_length: 0,
        component_id: 1,
        stable_key: 1,
        overlay_anchor_index: NONE_INDEX,
        scroll_offset_x: 0.0,
        scroll_offset_y: 0.0,
        style: unsafe { std::mem::zeroed::<Style>() },
    };
    let ext = NodeExt {
        canvas_cmd_start: 0,
        canvas_cmd_count: 1,
        ..NodeExt::default()
    };
    let unbalanced_push = [CanvasCommand {
        op: CANVAS_OP_PUSH_TRANSFORM,
        params: [1.0, 0.0, 0.0, 1.0, 10.0, 20.0, 0.0, 0.0, 0.0],
        ..CanvasCommand::default()
    }];
    assert_eq!(
        validate_canvas_node(&node, Some(&ext), &unbalanced_push),
        Err(RaviaStatus::InvalidPacket)
    );

    let underflow_pop = [CanvasCommand {
        op: CANVAS_OP_POP_TRANSFORM,
        ..CanvasCommand::default()
    }];
    assert_eq!(
        validate_canvas_node(&node, Some(&ext), &underflow_pop),
        Err(RaviaStatus::InvalidPacket)
    );

    let mut deep_cmds = Vec::new();
    for _ in 0..=MAX_CANVAS_TRANSFORM_DEPTH {
        deep_cmds.push(CanvasCommand {
            op: CANVAS_OP_PUSH_TRANSFORM,
            params: [1.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 0.0],
            ..CanvasCommand::default()
        });
    }
    for _ in 0..=MAX_CANVAS_TRANSFORM_DEPTH {
        deep_cmds.push(CanvasCommand {
            op: CANVAS_OP_POP_TRANSFORM,
            ..CanvasCommand::default()
        });
    }
    let deep_ext = NodeExt {
        canvas_cmd_start: 0,
        canvas_cmd_count: deep_cmds.len() as u32,
        ..NodeExt::default()
    };
    assert_eq!(
        validate_canvas_node(&node, Some(&deep_ext), &deep_cmds),
        Err(RaviaStatus::InvalidPacket)
    );
}
