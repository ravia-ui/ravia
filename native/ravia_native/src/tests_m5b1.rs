//! `M5b.1` Rust unit and headless GPU rendering tests covering `CanvasCommand` / `CanvasPoint`
//! ABI validation, per-node clip balance, 6-bit `rclip_slot` bit-packing, `<Canvas>` vector SDFs,
//! rotated nested `PushClipRoundedRect`, translucent polyline joins, and `ImageRect` LRU pinning.

use std::ptr::{null, null_mut};

use crate::abi::{
    validate_frame_packet, ColorToken, Dimension, DimensionUnit, ElementNode, FramePacket,
    LayoutBox, RaviaStatus, Style, ThemePalette, ELEMENT_KIND_CONTAINER, GPU_LITERAL_PALETTE_TAG,
    LITERAL_PALETTE_SENTINEL, NONE_INDEX,
};
use crate::abi_m5a::NodeExt;
use crate::abi_m5b1::{
    CanvasCommand, CanvasPoint, CANVAS_FLAG_CLOSED_POLYLINE, CANVAS_FLAG_FILL_ACTIVE,
    CANVAS_FLAG_HAS_STROKE_HALO, CANVAS_FLAG_ROUND_CAPS_JOINS, CANVAS_FLAG_STROKE_ACTIVE,
    CANVAS_OP_DASHED_LINE, CANVAS_OP_DASHED_RECT, CANVAS_OP_IMAGE_RECT, CANVAS_OP_LINE,
    CANVAS_OP_OVAL, CANVAS_OP_POLYLINE, CANVAS_OP_POP_CLIP, CANVAS_OP_PUSH_CLIP_RECT,
    CANVAS_OP_PUSH_CLIP_ROUNDED_RECT, CANVAS_OP_RECT, ELEMENT_KIND_CANVAS,
};
use crate::abi_visual::VisualEffect;
use crate::gpu::RaviaHeadless;
use crate::layout::RaviaContext;

fn lit(rgba: u32) -> ColorToken {
    ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: rgba,
    }
}

fn px(v: f32) -> Dimension {
    Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: v,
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

fn pixel(rgba: &[u8], w: u32, x: u32, y: u32) -> [u8; 4] {
    let i = ((y * w + x) * 4) as usize;
    [rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]]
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

#[test]
#[allow(clippy::too_many_lines)]
fn headless_canvas_renders_primitives_polylines_dashes_and_nested_clips() {
    let mut ctx = RaviaContext::new();
    let Ok(mut headless) = RaviaHeadless::create(160, 120) else {
        return;
    };

    let mut canvas = make_node(ELEMENT_KIND_CANVAS, 160.0, 120.0);
    canvas.style.background = lit(0x0000_00FF);
    let nodes = [canvas];
    let mut boxes = [LayoutBox::default(); 1];
    let pts = [
        CanvasPoint { x: 10.0, y: 100.0 },
        CanvasPoint { x: 70.0, y: 100.0 },
        CanvasPoint { x: 70.0, y: 60.0 },
    ];
    let cmds = [
        // 1. Nested rounded clip (outer [4,4,152,112] r=10, inner [8,8,144,104] r=8)
        CanvasCommand {
            op: CANVAS_OP_PUSH_CLIP_ROUNDED_RECT,
            params: [4.0, 4.0, 152.0, 112.0, 10.0, 10.0, 10.0, 10.0, 0.0],
            ..CanvasCommand::default()
        },
        CanvasCommand {
            op: CANVAS_OP_PUSH_CLIP_ROUNDED_RECT,
            params: [8.0, 8.0, 144.0, 104.0, 8.0, 8.0, 8.0, 8.0, 0.0],
            ..CanvasCommand::default()
        },
        // 2. Fill+stroke rect
        CanvasCommand {
            op: CANVAS_OP_RECT,
            flags: CANVAS_FLAG_FILL_ACTIVE | CANVAS_FLAG_STROKE_ACTIVE,
            color: lit(0xFF00_00FF),
            stroke_color: lit(0xFFFF_FFFF),
            params: [14.0, 14.0, 40.0, 30.0, 4.0, 4.0, 4.0, 4.0, 2.0],
            ..CanvasCommand::default()
        },
        // 3. Fill+stroke oval
        CanvasCommand {
            op: CANVAS_OP_OVAL,
            flags: CANVAS_FLAG_FILL_ACTIVE | CANVAS_FLAG_STROKE_ACTIVE,
            color: lit(0x00FF_00FF),
            stroke_color: lit(0xFFFF_00FF),
            params: [64.0, 14.0, 44.0, 30.0, 3.0, 0.0, 0.0, 0.0, 0.0],
            ..CanvasCommand::default()
        },
        // 4. Solid line
        CanvasCommand {
            op: CANVAS_OP_LINE,
            flags: CANVAS_FLAG_ROUND_CAPS_JOINS,
            color: lit(0x0000_FFFF),
            params: [120.0, 16.0, 120.0, 50.0, 4.0, 0.0, 0.0, 0.0, 0.0],
            ..CanvasCommand::default()
        },
        // 5. Dashed line with halo
        CanvasCommand {
            op: CANVAS_OP_DASHED_LINE,
            flags: CANVAS_FLAG_HAS_STROKE_HALO,
            color: lit(0xFF00_FFFF),
            stroke_color: lit(0xFFFF_FFFF),
            params: [14.0, 54.0, 140.0, 54.0, 3.0, 8.0, 6.0, 0.0, 5.0],
            ..CanvasCommand::default()
        },
        // 6. Dashed rounded rect
        CanvasCommand {
            op: CANVAS_OP_DASHED_RECT,
            color: lit(0x00FF_FFFF),
            params: [90.0, 64.0, 50.0, 40.0, 8.0, 2.0, 6.0, 4.0, 0.0],
            ..CanvasCommand::default()
        },
        // 7. Translucent polyline (exercises start-vertex join dedup)
        CanvasCommand {
            op: CANVAS_OP_POLYLINE,
            flags: CANVAS_FLAG_ROUND_CAPS_JOINS | CANVAS_FLAG_CLOSED_POLYLINE,
            color: lit(0xFF80_0080),
            u0: 0,
            u1: 3,
            params: [6.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0],
            ..CanvasCommand::default()
        },
        CanvasCommand {
            op: CANVAS_OP_POP_CLIP,
            ..CanvasCommand::default()
        },
        CanvasCommand {
            op: CANVAS_OP_POP_CLIP,
            ..CanvasCommand::default()
        },
    ];
    let ext_indices = [1_u16];
    let exts = [NodeExt {
        canvas_cmd_start: 0,
        canvas_cmd_count: cmds.len() as u32,
        ..NodeExt::default()
    }];
    let mut pkt = base_packet(&nodes, &mut boxes, 160.0, 120.0);
    pkt.node_ext_indices = ext_indices.as_ptr();
    pkt.node_exts = exts.as_ptr();
    pkt.node_ext_count = 1;
    pkt.canvas_commands = cmds.as_ptr();
    pkt.canvas_command_count = cmds.len() as u32;
    pkt.canvas_points = pts.as_ptr();
    pkt.canvas_point_count = pts.len() as u32;

    let mut validated = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid packet");
    let mut out = vec![0_u8; 160 * 120 * 4];
    headless.set_theme(&ThemePalette::default());
    let stats = headless
        .render_rgba8(&mut ctx, &mut validated, Some(&mut out))
        .expect("render canvas");
    assert!(stats.instance_count >= 6);

    // Inside red rect interior `(34, 29)` should be pure red.
    let p_rect = pixel(&out, 160, 34, 29);
    assert!(
        p_rect[0] > 240 && p_rect[1] < 15 && p_rect[2] < 15,
        "rect={p_rect:?}"
    );

    // Inside green oval center `(86, 29)` should be pure green.
    let p_oval = pixel(&out, 160, 86, 29);
    assert!(p_oval[1] > 240 && p_oval[0] < 15, "oval={p_oval:?}");

    // On solid blue vertical line `(120, 32)` should be blue.
    let p_line = pixel(&out, 160, 120, 32);
    assert!(p_line[2] > 240 && p_line[0] < 15, "line={p_line:?}");

    // Translucent polyline joint `(70, 100)` must NOT double-darken (red channel near 128, not 192!).
    let p_joint = pixel(&out, 160, 70, 100);
    assert!(
        p_joint[0] >= 100 && p_joint[0] <= 165,
        "translucent joint overdrew: {p_joint:?}"
    );
}

#[test]
fn headless_canvas_image_rect_and_rotated_clip() {
    let mut ctx = RaviaContext::new();
    let Ok(mut headless) = RaviaHeadless::create(80, 80) else {
        return;
    };

    // Upload a 4×4 image whose left half is pure red and right half is pure blue.
    let mut img_rgba = vec![0_u8; 4 * 4 * 4];
    for y in 0..4 {
        for x in 0..4 {
            let i = (y * 4 + x) * 4;
            if x < 2 {
                img_rgba[i] = 255;
            } else {
                img_rgba[i + 2] = 255;
            }
            img_rgba[i + 3] = 255;
        }
    }
    let handle = ctx
        .image_store_mut()
        .stage_raw_rgba8(&img_rgba, 4, 4)
        .expect("stage");

    let mut canvas = make_node(ELEMENT_KIND_CANVAS, 80.0, 80.0);
    canvas.style.background = lit(0x0000_00FF);
    canvas.style.flags |= 1 << crate::abi_visual::STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT;
    let effects = [VisualEffect {
        translate_x: 0.0,
        translate_y: 0.0,
        scale_x: 1.0,
        scale_y: 1.0,
        opacity: 1.0,
        rotation_radians: std::f32::consts::FRAC_PI_4,
        origin_x: 0.5,
        origin_y: 0.5,
    }];
    let nodes = [canvas];
    let mut boxes = [LayoutBox::default(); 1];
    // Blit ONLY the right blue half (`src_x = 0.5, src_w = 0.5`) inside a rotated rounded clip.
    let cmds = [
        CanvasCommand {
            op: CANVAS_OP_PUSH_CLIP_ROUNDED_RECT,
            params: [10.0, 10.0, 60.0, 60.0, 8.0, 8.0, 8.0, 8.0, 0.0],
            ..CanvasCommand::default()
        },
        CanvasCommand {
            op: CANVAS_OP_IMAGE_RECT,
            u0: handle.id,
            u1: handle.generation,
            params: [10.0, 10.0, 60.0, 60.0, 0.5, 0.0, 0.5, 1.0, 0.0],
            ..CanvasCommand::default()
        },
        CanvasCommand {
            op: CANVAS_OP_POP_CLIP,
            ..CanvasCommand::default()
        },
    ];
    let ext_indices = [1_u16];
    let exts = [NodeExt {
        canvas_cmd_start: 0,
        canvas_cmd_count: cmds.len() as u32,
        ..NodeExt::default()
    }];
    let mut pkt = base_packet(&nodes, &mut boxes, 80.0, 80.0);
    pkt.visual_effects = effects.as_ptr();
    pkt.visual_effect_count = 1;
    pkt.node_ext_indices = ext_indices.as_ptr();
    pkt.node_exts = exts.as_ptr();
    pkt.node_ext_count = 1;
    pkt.canvas_commands = cmds.as_ptr();
    pkt.canvas_command_count = cmds.len() as u32;

    let mut validated = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid");
    let mut out = vec![0_u8; 80 * 80 * 4];
    headless.set_theme(&ThemePalette::default());
    let _ = headless
        .render_rgba8(&mut ctx, &mut validated, Some(&mut out))
        .expect("render");

    // Center `(40, 40)` must be blue (from right sub-rect of image).
    let center = pixel(&out, 80, 40, 40);
    assert!(center[2] > 230 && center[0] < 20, "center={center:?}");
    // Outer corner `(2, 2)` is outside rotated clip and must remain black.
    let corner = pixel(&out, 80, 2, 2);
    assert!(corner[0] < 10 && corner[2] < 10, "corner={corner:?}");

    let _ = null_mut::<LayoutBox>();
}

#[test]
fn m5b1_pack_instance_tag_exhaustive_rclip_slots_and_disjoint_overlap_guards() {
    // Exhaustive 6-bit rclip_slot (0..=63) round-trip across all kinds and 7-bit palette tags.
    for slot in 0_u32..=63 {
        let tag = crate::gpu::canvas_clips::pack_instance_tag(
            7,
            GPU_LITERAL_PALETTE_TAG,
            GPU_LITERAL_PALETTE_TAG,
            3,
            slot,
        );
        let decoded_kind = tag & 0x0F;
        let decoded_aux = (tag >> 24) & 0xFF;
        let decoded_pal0 = (tag >> 8) & 0x7F;
        let decoded_pal1 = (tag >> 16) & 0x7F;
        let decoded_slot =
            ((tag >> 4) & 0x0F) | (((tag >> 15) & 1) << 4) | (((tag >> 23) & 1) << 5);
        assert_eq!(decoded_kind, 7);
        assert_eq!(decoded_aux, 3);
        assert_eq!(decoded_pal0, GPU_LITERAL_PALETTE_TAG);
        assert_eq!(decoded_pal1, GPU_LITERAL_PALETTE_TAG);
        assert_eq!(decoded_slot, slot);
    }

    // Disjoint buffer guard rejects canvas_commands or canvas_points aliasing layout_boxes_out.
    let canvas = make_node(ELEMENT_KIND_CANVAS, 40.0, 40.0);
    let nodes = [canvas];
    let mut backing = [0_u64; 32];
    let mut boxes = [LayoutBox::default(); 1];
    let mut pkt = base_packet(&nodes, &mut boxes, 40.0, 40.0);
    pkt.layout_boxes_out = backing.as_mut_ptr().cast::<LayoutBox>();
    pkt.canvas_commands = backing.as_ptr().cast::<CanvasCommand>();
    pkt.canvas_command_count = 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    pkt.canvas_commands = std::ptr::null();
    pkt.canvas_command_count = 0;
    pkt.canvas_points = backing.as_ptr().cast::<CanvasPoint>();
    pkt.canvas_point_count = 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
}

#[test]
#[allow(clippy::too_many_lines)]
fn headless_sharp_dashed_rect_translucent_canvas_polyline_and_canvas_image_lru_pin() {
    let mut ctx = RaviaContext::new();
    let Ok(mut headless) = RaviaHeadless::create(120, 120) else {
        return;
    };

    // 1. Sharp radius == 0 dashed rect must produce alternating dash (red) and gap (black) pixels.
    let mut canvas = make_node(ELEMENT_KIND_CANVAS, 120.0, 120.0);
    canvas.style.background = lit(0x0000_00FF);
    let nodes = [canvas];
    let mut boxes = [LayoutBox::default(); 1];
    let cmds = [CanvasCommand {
        op: CANVAS_OP_DASHED_RECT,
        color: lit(0xFF00_00FF),
        params: [10.0, 10.0, 100.0, 80.0, 0.0, 4.0, 8.0, 8.0, 0.0],
        ..CanvasCommand::default()
    }];
    let ext_indices = [1_u16];
    let exts = [NodeExt {
        canvas_cmd_start: 0,
        canvas_cmd_count: 1,
        ..NodeExt::default()
    }];
    let mut pkt = base_packet(&nodes, &mut boxes, 120.0, 120.0);
    pkt.node_ext_indices = ext_indices.as_ptr();
    pkt.node_exts = exts.as_ptr();
    pkt.node_ext_count = 1;
    pkt.canvas_commands = cmds.as_ptr();
    pkt.canvas_command_count = 1;

    let mut validated = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid");
    let mut out = vec![0_u8; 120 * 120 * 4];
    headless.set_theme(&ThemePalette::default());
    let _ = headless
        .render_rgba8(&mut ctx, &mut validated, Some(&mut out))
        .expect("render");
    let mut lit_dash = 0_u32;
    let mut dark_gap = 0_u32;
    for x in 14..106 {
        let p = pixel(&out, 120, x, 12);
        if p[0] > 200 {
            lit_dash += 1;
        } else if p[0] < 20 {
            dark_gap += 1;
        }
    }
    assert!(
        lit_dash >= 20 && dark_gap >= 20,
        "sharp radius=0 dashed rect failed: lit_dash={lit_dash}, dark_gap={dark_gap}"
    );

    // 2. Opaque red polyline with a degenerate leading segment inside an opacity=0.5 <Canvas>
    //    must trim interior joints (no double-blend) AND keep the first non-degenerate start cap intact.
    let mut t_canvas = make_node(ELEMENT_KIND_CANVAS, 120.0, 120.0);
    t_canvas.style.background = lit(0x0000_00FF);
    t_canvas.style.flags |= 1 << crate::abi_visual::STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT;
    let effects = [VisualEffect {
        opacity: 0.5,
        ..VisualEffect::default()
    }];
    let pts = [
        CanvasPoint { x: 20.0, y: 60.0 },
        CanvasPoint { x: 20.0, y: 60.0 }, // degenerate segment 0
        CanvasPoint { x: 60.0, y: 60.0 },
        CanvasPoint { x: 60.0, y: 20.0 },
    ];
    let poly_cmds = [CanvasCommand {
        op: CANVAS_OP_POLYLINE,
        flags: CANVAS_FLAG_ROUND_CAPS_JOINS,
        color: lit(0xFF00_00FF),
        u0: 0,
        u1: 4,
        params: [10.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0],
        ..CanvasCommand::default()
    }];
    let t_nodes = [t_canvas];
    let mut pkt2 = base_packet(&t_nodes, &mut boxes, 120.0, 120.0);
    pkt2.visual_effects = effects.as_ptr();
    pkt2.visual_effect_count = 1;
    pkt2.node_ext_indices = ext_indices.as_ptr();
    pkt2.node_exts = exts.as_ptr();
    pkt2.node_ext_count = 1;
    pkt2.canvas_commands = poly_cmds.as_ptr();
    pkt2.canvas_command_count = 1;
    pkt2.canvas_points = pts.as_ptr();
    pkt2.canvas_point_count = 4;

    let mut validated2 = unsafe { validate_frame_packet(&raw const pkt2) }.expect("valid");
    let _ = headless
        .render_rgba8(&mut ctx, &mut validated2, Some(&mut out))
        .expect("render");
    let joint = pixel(&out, 120, 60, 60);
    assert!(
        joint[0] >= 100 && joint[0] <= 165,
        "opacity-0.5 canvas opaque polyline joint double-blended: {joint:?}"
    );
    let start_cap = pixel(&out, 120, 18, 60);
    assert!(
        start_cap[0] >= 90,
        "leading degenerate segment wrongly trimmed first real start cap: {start_cap:?}"
    );

    // 3. DrawImageRect pins its handle via pin_frame_handles under a tight LRU budget.
    let img_a = vec![0xFF_u8; 64 * 64 * 4];
    let handle_a = ctx
        .image_store_mut()
        .stage_raw_rgba8(&img_a, 64, 64)
        .expect("stage a");
    let mut img_b = vec![0_u8; 64 * 64 * 4];
    for px in img_b.chunks_exact_mut(4) {
        px[1] = 255;
        px[3] = 255;
    }
    let handle_b = ctx
        .image_store_mut()
        .stage_raw_rgba8(&img_b, 64, 64)
        .expect("stage b");

    let mut img_canvas = make_node(ELEMENT_KIND_CANVAS, 120.0, 120.0);
    img_canvas.style.background = lit(0x0000_00FF);
    let img_cmds = [
        CanvasCommand {
            op: CANVAS_OP_IMAGE_RECT,
            u0: handle_a.id,
            u1: handle_a.generation,
            params: [0.0, 0.0, 50.0, 50.0, 0.0, 0.0, 1.0, 1.0, 0.0],
            ..CanvasCommand::default()
        },
        CanvasCommand {
            op: CANVAS_OP_IMAGE_RECT,
            u0: handle_b.id,
            u1: handle_b.generation,
            params: [60.0, 0.0, 50.0, 50.0, 0.0, 0.0, 1.0, 1.0, 0.0],
            ..CanvasCommand::default()
        },
    ];
    let img_exts = [NodeExt {
        canvas_cmd_start: 0,
        canvas_cmd_count: 2,
        ..NodeExt::default()
    }];
    let img_nodes = [img_canvas];
    let mut pkt3 = base_packet(&img_nodes, &mut boxes, 120.0, 120.0);
    pkt3.node_ext_indices = ext_indices.as_ptr();
    pkt3.node_exts = img_exts.as_ptr();
    pkt3.node_ext_count = 1;
    pkt3.canvas_commands = img_cmds.as_ptr();
    pkt3.canvas_command_count = 2;

    let mut validated3 = unsafe { validate_frame_packet(&raw const pkt3) }.expect("valid");
    let _ = headless
        .render_rgba8(&mut ctx, &mut validated3, Some(&mut out))
        .expect("render");
    let left_px = pixel(&out, 120, 25, 25);
    let right_px = pixel(&out, 120, 85, 25);
    assert!(
        left_px[0] > 230 && left_px[1] > 230 && left_px[2] > 230,
        "left_px={left_px:?}"
    );
    assert!(
        right_px[1] > 230 && right_px[0] < 20,
        "right_px={right_px:?}"
    );
}

#[test]
fn headless_dom_rounded_overflow_clip_clips_child_sharp_corners() {
    let Ok(mut headless) = RaviaHeadless::create(120, 120) else {
        return;
    };
    let mut ctx = RaviaContext::new();

    // Root background (dark blue), rounded card (80x80 at (20,20), radius 20, border 2, overflow Clip)
    // containing a sharp square bright-red child filling the entire card (toolbar / highlighted button case).
    let mut root = make_node(ELEMENT_KIND_CONTAINER, 120.0, 120.0);
    root.style.background = lit(0x0000_FFFF);
    root.style.padding = crate::abi::Edges {
        top: 20.0,
        right: 20.0,
        bottom: 20.0,
        left: 20.0,
    };
    root.first_child_index = 1;
    root.child_count = 1;

    let mut card = make_node(ELEMENT_KIND_CONTAINER, 80.0, 80.0);
    card.style.background = lit(0x2020_20FF);
    card.style.border_color = lit(0xFFFF_FFFF);
    card.style.border_width = 2.0;
    card.style.border_radius = crate::abi::Corners {
        top_left: 20.0,
        top_right: 20.0,
        bottom_right: 20.0,
        bottom_left: 20.0,
    };
    card.style.overflow = 1; // OverflowMode::Clip
    card.first_child_index = 2;
    card.child_count = 1;

    let mut child = make_node(ELEMENT_KIND_CONTAINER, 80.0, 80.0);
    child.style.background = lit(0xFF00_00FF); // Bright red square (radius 0)

    let nodes = [root, card, child];
    let mut boxes = [LayoutBox::default(); 3];
    let pkt = base_packet(&nodes, &mut boxes, 120.0, 120.0);
    let mut validated = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid");
    let mut out = vec![0_u8; 120 * 120 * 4];
    let _ = headless
        .render_rgba8(&mut ctx, &mut validated, Some(&mut out))
        .expect("render");

    // Top-left corner of the card's bounding box (21, 21) lies outside the 20px rounded corner:
    // the red child MUST be clipped out completely (stays root blue, zero red leak!).
    let corner_px = pixel(&out, 120, 21, 21);
    assert!(
        corner_px[0] < 20 && corner_px[2] > 230,
        "corner_px={corner_px:?} leaked red outside rounded OverflowMode::Clip container"
    );

    // Interior center (60, 60) must show the bright red child cleanly.
    let center_px = pixel(&out, 120, 60, 60);
    assert!(
        center_px[0] > 230 && center_px[2] < 20,
        "center_px={center_px:?}"
    );
}
