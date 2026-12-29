//! Per-operation canvas command validation and the canvas clip stack.

use crate::abi::RaviaStatus;
use crate::abi_m5a::NodeExt;
use crate::abi_m5b1::{
    validate_canvas_commands, validate_canvas_node, validate_path_verb_stream, CanvasCommand,
    CanvasPoint, CANVAS_OP_IMAGE_RECT, CANVAS_OP_PATH, CANVAS_OP_POLYLINE, CANVAS_OP_POP_CLIP,
    CANVAS_OP_POP_TRANSFORM, CANVAS_OP_PUSH_CLIP_RECT, CANVAS_OP_PUSH_CLIP_ROUNDED_RECT,
    CANVAS_OP_PUSH_TRANSFORM, CANVAS_OP_TEXT, CANVAS_PATH_VERB_QUAD_TO, MAX_CANVAS_CLIP_DEPTH,
};
use crate::tests_support::{default_style, make_node};

const REJECTED: Option<RaviaStatus> = Some(RaviaStatus::InvalidPacket);

fn command(op: u8, params: [f32; 9]) -> CanvasCommand {
    CanvasCommand {
        op,
        params,
        ..CanvasCommand::default()
    }
}

fn check(cmd: CanvasCommand, points: &[CanvasPoint], text: &[u8]) -> Option<RaviaStatus> {
    let table = [cmd];
    // SAFETY: `table` holds one initialized command.
    unsafe { validate_canvas_commands(table.as_ptr(), 1, points, text, 2) }.err()
}

#[test]
fn image_rects_need_a_source_inside_the_unit_square() {
    let source = |x, y, w, h| {
        let params = [0.0, 0.0, 10.0, 10.0, x, y, w, h, 0.0];
        check(command(CANVAS_OP_IMAGE_RECT, params), &[], &[])
    };
    assert_eq!(source(0.0, 0.0, 1.0, 1.0), None);
    assert_eq!(source(0.5, 0.5, 0.5, 0.5), None);
    for (x, y, w, h) in [
        (-0.1, 0.0, 0.5, 0.5),
        (0.0, -0.1, 0.5, 0.5),
        (0.0, 0.0, 0.0, 0.5),
        (0.0, 0.0, 0.5, 0.0),
        (0.6, 0.0, 0.5, 0.5),
        (0.0, 0.6, 0.5, 0.5),
    ] {
        assert_eq!(source(x, y, w, h), REJECTED, "{x} {y} {w} {h}");
    }
}

#[test]
fn paths_check_points_opacity_caps_and_stroke_gradient() {
    let points = [
        CanvasPoint {
            x: CANVAS_PATH_VERB_QUAD_TO as f32,
            y: 0.0,
        },
        CanvasPoint { x: 1.0, y: 1.0 },
        CanvasPoint { x: 2.0, y: 2.0 },
    ];
    assert_eq!(validate_path_verb_stream(&points), Ok(()));
    assert_eq!(
        validate_path_verb_stream(&points[..2]).err(),
        REJECTED,
        "truncated quad"
    );
    let bad_header = [CanvasPoint { x: 1.5, y: 0.0 }];
    assert_eq!(validate_path_verb_stream(&bad_header).err(), REJECTED);

    let path = |count, opacity, cap_join, stroke_gradient| {
        let mut cmd = command(CANVAS_OP_PATH, [0.0; 9]);
        cmd.u1 = count;
        cmd.params[5] = opacity;
        cmd.params[6] = cap_join;
        cmd.params[7] = stroke_gradient;
        check(cmd, &points, &[])
    };
    // Cap 2 with join 2 and the last gradient of the table are the largest accepted values.
    assert_eq!(path(3, 1.0, 514.0, 2.0), None);
    for (count, opacity, cap_join, stroke_gradient) in [
        (4, 1.0, 0.0, 0.0),
        (3, 1.1, 0.0, 0.0),
        (3, -0.1, 0.0, 0.0),
        (3, 1.0, 3.0, 0.0),
        (3, 1.0, 768.0, 0.0),
        (3, 1.0, 0.5, 0.0),
        (3, 1.0, -1.0, 0.0),
        (3, 1.0, 0.0, 3.0),
        (3, 1.0, 0.0, 0.5),
    ] {
        assert_eq!(
            path(count, opacity, cap_join, stroke_gradient),
            REJECTED,
            "{count} {opacity} {cap_join} {stroke_gradient}"
        );
    }

    let mut polyline = command(CANVAS_OP_POLYLINE, [0.0; 9]);
    polyline.u0 = 1;
    polyline.u1 = 2;
    assert_eq!(check(polyline, &points, &[]), None);
    polyline.u1 = u32::MAX;
    assert_eq!(check(polyline, &points, &[]), REJECTED);
}

#[test]
fn text_commands_check_range_weight_alignment_size_and_opacity() {
    let text = |u0, u1, aux, size, opacity| {
        let mut cmd = command(CANVAS_OP_TEXT, [0.0; 9]);
        (cmd.u0, cmd.u1, cmd.aux) = (u0, u1, aux);
        cmd.params[3] = size;
        cmd.params[6] = opacity;
        check(cmd, &[], b"abc\xff")
    };
    assert_eq!(text(0, 3, (8 << 8) | (2 << 13), 12.0, 1.0), None);
    for (u0, u1, aux, size, opacity) in [
        (2, 3, 0, 12.0, 1.0),
        (0, 4, 0, 12.0, 1.0),
        (0, 3, 9 << 8, 12.0, 1.0),
        (0, 3, 3 << 13, 12.0, 1.0),
        (0, 3, 0, 0.0, 1.0),
        (0, 3, 0, 12.0, 1.5),
    ] {
        assert_eq!(
            text(u0, u1, aux, size, opacity),
            REJECTED,
            "{u0}+{u1} {aux}"
        );
    }
}

#[test]
fn canvas_nodes_balance_clips_and_transforms_inside_their_command_range() {
    let node = make_node(0, default_style());
    let check = |ops: &[u8], canvas_cmd_count: u32| {
        let commands: Vec<_> = ops.iter().map(|&op| command(op, [0.0; 9])).collect();
        let ext = NodeExt {
            canvas_cmd_count,
            ..NodeExt::default()
        };
        validate_canvas_node(&node, Some(&ext), &commands).err()
    };
    assert_eq!(validate_canvas_node(&node, None, &[]), Ok(()));
    assert_eq!(check(&[], 0), None);
    assert_eq!(check(&[CANVAS_OP_TEXT], 2), REJECTED, "past the table");

    let mut nested = vec![CANVAS_OP_PUSH_CLIP_RECT; MAX_CANVAS_CLIP_DEPTH];
    nested.extend(vec![CANVAS_OP_POP_CLIP; MAX_CANVAS_CLIP_DEPTH]);
    assert_eq!(check(&nested, nested.len() as u32), None);
    let too_deep = vec![CANVAS_OP_PUSH_CLIP_ROUNDED_RECT; MAX_CANVAS_CLIP_DEPTH + 1];
    assert_eq!(check(&too_deep, too_deep.len() as u32), REJECTED);

    let balanced = [
        CANVAS_OP_PUSH_TRANSFORM,
        CANVAS_OP_TEXT,
        CANVAS_OP_POP_TRANSFORM,
    ];
    assert_eq!(check(&balanced, 3), None);
    for open in [
        [CANVAS_OP_PUSH_CLIP_RECT],
        [CANVAS_OP_POP_CLIP],
        [CANVAS_OP_PUSH_TRANSFORM],
        [CANVAS_OP_POP_TRANSFORM],
    ] {
        assert_eq!(check(&open, 1), REJECTED, "{open:?}");
    }
}
