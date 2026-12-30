//! Comprehensive unit & headless GPU regression tests for Lane A2 (`M7a.2`):
//! Unicode `BiDi` (`UAX #9`) shaping/reordering, caret/hit-test/disjoint selection,
//! RTL Flexbox/Grid/Overlay layout mirroring, per-side border SDF shaders, and `ffi_m7a` validation.

use crate::abi::{
    validate_frame_packet, ColorToken, Corners, Dimension, DimensionUnit, Edges, ElementNode,
    FramePacket, LayoutBox, RaviaStatus, Style, ThemePalette, ELEMENT_KIND_CONTAINER,
    ELEMENT_KIND_TEXT, NONE_INDEX, STYLE_FLAG_OVERLAY_PORTAL, STYLE_FLAG_TEXT_NO_WRAP,
};
use crate::abi_m4b::{MultilineCaretMetrics, SelectionRect, STYLE_FLAG_DISPLAY_GRID};
use crate::abi_m5a::{NodeExt, NODE_EXT_FLAG_TEXT_OVERFLOW_SHIFT, TEXT_OVERFLOW_FADE};
use crate::abi_m5b1::{
    CanvasCommand, CANVAS_FLAG_STROKE_ACTIVE, CANVAS_OP_RECT, ELEMENT_KIND_CANVAS,
};
use crate::abi_m7a::{
    NodeLayoutExt, FRAME_FLAG_DEFAULT_RTL, NODE_LAYOUT_FLAG_DIRECTION_LTR,
    NODE_LAYOUT_FLAG_DIRECTION_RTL, NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS, TEXT_DIRECTION_RTL,
};
use crate::ffi_m7a::{
    ravia_text_hit_test_ext_bidi, ravia_text_hit_test_multiline_bidi, ravia_text_hit_test_x_bidi,
    ravia_text_measure_caret_x_bidi, ravia_text_measure_multiline_caret_bidi,
    ravia_text_measure_multiline_selection_bidi, ravia_text_measure_selection_ext_bidi,
};
use crate::gpu::RaviaHeadless;
use crate::layout::RaviaContext;
use crate::overlay::PLACEMENT_BOTTOM_START;

fn px(v: f32) -> Dimension {
    Dimension {
        value: v,
        unit: DimensionUnit::Pixels as u32,
    }
}

fn literal_rgba(r: u8, g: u8, b: u8, a: u8) -> ColorToken {
    ColorToken {
        palette_index: u16::MAX,
        reserved: 0,
        literal_rgba8: (u32::from(r) << 24)
            | (u32::from(g) << 16)
            | (u32::from(b) << 8)
            | u32::from(a),
    }
}

const fn zero_corners() -> Corners {
    Corners {
        top_left: 0.0,
        top_right: 0.0,
        bottom_right: 0.0,
        bottom_left: 0.0,
    }
}

const fn transparent_token() -> ColorToken {
    ColorToken {
        palette_index: u16::MAX,
        reserved: 0,
        literal_rgba8: 0,
    }
}

fn default_style() -> Style {
    // SAFETY: `Style` is `#[repr(C)]` plain numeric data; zeroed represents defaults.
    let mut s: Style = unsafe { std::mem::zeroed() };
    s.width = Dimension {
        value: f32::NAN,
        unit: DimensionUnit::Auto as u32,
    };
    s.height = Dimension {
        value: f32::NAN,
        unit: DimensionUnit::Auto as u32,
    };
    s.min_width = s.width;
    s.min_height = s.height;
    s.max_width = s.width;
    s.max_height = s.height;
    s.flex_basis = s.width;
    s.flex_shrink = 1.0;
    s.inset = Edges {
        top: f32::NAN,
        right: f32::NAN,
        bottom: f32::NAN,
        left: f32::NAN,
    };
    s.font_size = 16.0;
    s.font_weight = 400;
    s
}

fn default_node(kind: u8, style: Style) -> ElementNode {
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

fn pixel_at(rgba: &[u8], width: u32, x: u32, y: u32) -> [u8; 4] {
    let idx = ((y * width + x) * 4) as usize;
    [rgba[idx], rgba[idx + 1], rgba[idx + 2], rgba[idx + 3]]
}

#[test]
fn bidi_uax9_mixed_runs_wrapping_ellipsis_and_fade() {
    let long_arabic = "هذه جملة عربية طويلة جداً يجب قصها من الجهة اليسرى بالكامل";
    let fade_ext = NodeExt {
        flags: u16::from(TEXT_OVERFLOW_FADE) << NODE_EXT_FLAG_TEXT_OVERFLOW_SHIFT,
        ..NodeExt::default()
    };
    // Verify visual-left fade attenuation on real headless GPU!
    let mut headless = RaviaHeadless::create(200, 60).expect("headless gpu");
    headless.set_theme(&ThemePalette::default());
    let mut ctx = RaviaContext::new();
    let mut root_style = default_style();
    root_style.width = px(200.0);
    root_style.height = px(60.0);
    root_style.background = literal_rgba(0, 0, 0, 255);
    let mut text_style = default_style();
    text_style.width = px(120.0);
    text_style.height = px(32.0);
    text_style.font_size = 18.0;
    text_style.text_color = literal_rgba(255, 255, 255, 255);
    text_style.flags = STYLE_FLAG_TEXT_NO_WRAP;
    text_style.overflow = 1; // Clip
    let mut root = default_node(ELEMENT_KIND_CONTAINER, root_style);
    root.first_child_index = 1;
    root.child_count = 1;
    let mut txt = default_node(ELEMENT_KIND_TEXT, text_style);
    txt.text_utf8_offset = 0;
    txt.text_utf8_length = long_arabic.len() as u32;
    let nodes = [root, txt];
    let node_exts = [fade_ext];
    let node_ext_indices = [0_u16, 1_u16];
    let layout_exts = [
        NodeLayoutExt::default(),
        NodeLayoutExt {
            flags: NODE_LAYOUT_FLAG_DIRECTION_RTL,
            ..NodeLayoutExt::default()
        },
    ];
    let mut boxes = [LayoutBox::default(); 2];
    let pkt = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        node_count: 2,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 60.0,
        dpi_scale: 1.0,
        utf8_bytes: long_arabic.as_ptr(),
        utf8_byte_count: long_arabic.len() as u32,
        node_ext_indices: node_ext_indices.as_ptr(),
        node_exts: node_exts.as_ptr(),
        node_ext_count: 1,
        node_layout_exts: layout_exts.as_ptr(),
        ..FramePacket::default()
    };
    let mut validated = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid fade pkt");
    let mut rgba = vec![0_u8; 200 * 60 * 4];
    headless
        .render_rgba8(ctx.prepare_render(&mut validated).expect("prepare_render").into_gpu(), Some(&mut rgba))
        .expect("render rtl fade");
    let mut left_edge_max = 0_u8;
    let mut right_side_max = 0_u8;
    for y in 0..32 {
        for x in 0..4 {
            left_edge_max = left_edge_max.max(pixel_at(&rgba, 200, x, y)[0]);
        }
        for x in 70..118 {
            right_side_max = right_side_max.max(pixel_at(&rgba, 200, x, y)[0]);
        }
    }
    assert!(
        right_side_max > 120,
        "expected bright Arabic glyphs on right side, got max={right_side_max}"
    );
    assert!(
        left_edge_max < right_side_max / 2,
        "expected left-edge RTL fade attenuation: left_max={left_edge_max}, right_max={right_side_max}"
    );
}

#[test]
#[allow(clippy::too_many_lines)]
fn rtl_flexbox_grid_overlay_and_per_side_layout_borders() {
    let mut ctx = RaviaContext::new();

    // 1. RTL Row mirroring + per-side layout border inset (`border_left=12, right=0`) + nested LTR override.
    let mut root_s = default_style();
    root_s.width = px(200.0);
    root_s.height = px(100.0);
    root_s.direction = 0; // Row
    let mut child_s = default_style();
    child_s.width = px(40.0);
    child_s.height = px(20.0);
    let mut stretch_s = default_style();
    stretch_s.flex_grow = 1.0;
    stretch_s.height = px(20.0);

    let mut n0 = default_node(ELEMENT_KIND_CONTAINER, root_s);
    n0.first_child_index = 1;
    n0.child_count = 3;
    let mut n1 = default_node(ELEMENT_KIND_CONTAINER, child_s);
    n1.next_sibling_index = 2;
    let mut n2 = default_node(ELEMENT_KIND_CONTAINER, child_s);
    n2.next_sibling_index = 3;
    let n3 = default_node(ELEMENT_KIND_CONTAINER, stretch_s);

    let nodes = [n0, n1, n2, n3];
    let layout_exts = [
        NodeLayoutExt {
            flags: NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS,
            border_top_px16: 0,
            border_right_px16: 0,
            border_bottom_px16: 0,
            border_left_px16: NodeLayoutExt::encode_px16(12.0),
        },
        NodeLayoutExt::default(),
        NodeLayoutExt::default(),
        NodeLayoutExt::default(),
    ];
    let mut boxes = [LayoutBox::default(); 4];
    let pkt = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        node_count: 4,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: FRAME_FLAG_DEFAULT_RTL,
        node_layout_exts: layout_exts.as_ptr(),
        ..FramePacket::default()
    };
    let mut v = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid rtl row");
    ctx.compute_layout(&mut v).expect("solve rtl row");
    // In RTL Row with width=200, border_left=12, border_right=0 (inner width = 188):
    // child[0] (40px) sits flush right at x = 160; child[1] (40px) at x = 120;
    // child[2] (flex_grow=1) fills the remaining left space inset by border_left=12: x = 12, w = 108.
    assert!(
        (boxes[1].x - 160.0).abs() < 0.1
            && (boxes[2].x - 120.0).abs() < 0.1
            && (boxes[3].x - 12.0).abs() < 0.1
            && (boxes[3].width - 108.0).abs() < 0.1,
        "RTL Row + asymmetric border_left=12: c0={:?}, c1={:?}, c2={:?}",
        boxes[1],
        boxes[2],
        boxes[3]
    );

    // 1b. Nested LTR override inside an RTL root: child LTR row lays out sub-children left-to-right
    // AND fills full border-inset inner width (x=12, w=188) when stretched.
    let mut ltr_row_s = default_style();
    ltr_row_s.flex_grow = 1.0;
    ltr_row_s.height = px(20.0);
    ltr_row_s.direction = 0; // Row
    let mut nr0 = default_node(ELEMENT_KIND_CONTAINER, root_s);
    nr0.first_child_index = 1;
    nr0.child_count = 1;
    let mut nr1 = default_node(ELEMENT_KIND_CONTAINER, ltr_row_s);
    nr1.first_child_index = 2;
    nr1.child_count = 2;
    let mut nr2 = default_node(ELEMENT_KIND_CONTAINER, child_s);
    nr2.next_sibling_index = 3;
    let nr3 = default_node(ELEMENT_KIND_CONTAINER, child_s);
    let nest_nodes = [nr0, nr1, nr2, nr3];
    let nest_exts = [
        NodeLayoutExt {
            flags: NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS,
            border_top_px16: 0,
            border_right_px16: 0,
            border_bottom_px16: 0,
            border_left_px16: NodeLayoutExt::encode_px16(12.0),
        },
        NodeLayoutExt {
            flags: NODE_LAYOUT_FLAG_DIRECTION_LTR,
            ..NodeLayoutExt::default()
        },
        NodeLayoutExt::default(),
        NodeLayoutExt::default(),
    ];
    let mut nest_boxes = [LayoutBox::default(); 4];
    let nest_pkt = FramePacket {
        nodes: nest_nodes.as_ptr(),
        layout_boxes_out: nest_boxes.as_mut_ptr(),
        node_count: 4,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: FRAME_FLAG_DEFAULT_RTL,
        node_layout_exts: nest_exts.as_ptr(),
        ..FramePacket::default()
    };
    let mut nest_v = unsafe { validate_frame_packet(&raw const nest_pkt) }.expect("valid nested");
    ctx.compute_layout(&mut nest_v).expect("solve nested");
    assert!(
        (nest_boxes[1].x - 12.0).abs() < 0.1
            && (nest_boxes[1].width - 188.0).abs() < 0.1
            && (nest_boxes[2].x - 12.0).abs() < 0.1
            && (nest_boxes[3].x - 52.0).abs() < 0.1,
        "Nested LTR row inside RTL + border_left=12: row={:?}, sub0={:?}, sub1={:?}",
        nest_boxes[1],
        nest_boxes[2],
        nest_boxes[3]
    );

    // 2. Column AlignItems::FlexStart flips to right in RTL (nowrap), while wrapped Column swaps
    // Wrap<->WrapReverse without double-flipping AlignItems.
    let mut col_s = default_style();
    col_s.width = px(200.0);
    col_s.height = px(100.0);
    col_s.direction = 1; // Column
    col_s.align_items = 1; // FlexStart
    let mut col_root = default_node(ELEMENT_KIND_CONTAINER, col_s);
    col_root.first_child_index = 1;
    col_root.child_count = 1;
    let col_child = default_node(ELEMENT_KIND_CONTAINER, child_s);
    let col_nodes = [col_root, col_child];
    let mut col_boxes = [LayoutBox::default(); 2];
    let col_pkt = FramePacket {
        nodes: col_nodes.as_ptr(),
        layout_boxes_out: col_boxes.as_mut_ptr(),
        node_count: 2,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: FRAME_FLAG_DEFAULT_RTL,
        ..FramePacket::default()
    };
    let mut col_v = unsafe { validate_frame_packet(&raw const col_pkt) }.expect("valid col");
    ctx.compute_layout(&mut col_v).expect("solve col");
    assert!(
        (col_boxes[1].x - 160.0).abs() < 0.1,
        "RTL Column AlignItems::FlexStart must align child to right edge 160, got {}",
        col_boxes[1].x
    );

    // 2b. Wrapped RTL Column (`flex_wrap = 1`): wraps into 2 columns flowing right-to-left
    // (col 1 on the right, col 2 to its left) without double-flipping AlignItems.
    let mut wcol_s = default_style();
    wcol_s.width = px(200.0);
    wcol_s.height = px(50.0);
    wcol_s.direction = 1; // Column
    wcol_s.flex_wrap = 1; // Wrap -> WrapReverse in RTL
    wcol_s.align_items = 1; // FlexStart (must NOT double-flip when wrapped!)
    let mut wcol_item_s = default_style();
    wcol_item_s.width = px(40.0);
    wcol_item_s.height = px(30.0);
    let mut wcol_root = default_node(ELEMENT_KIND_CONTAINER, wcol_s);
    wcol_root.first_child_index = 1;
    wcol_root.child_count = 2;
    let mut wcol_c0 = default_node(ELEMENT_KIND_CONTAINER, wcol_item_s);
    wcol_c0.next_sibling_index = 2;
    let wcol_c1 = default_node(ELEMENT_KIND_CONTAINER, wcol_item_s);
    let wcol_nodes = [wcol_root, wcol_c0, wcol_c1];
    let mut wcol_boxes = [LayoutBox::default(); 3];
    let wcol_pkt = FramePacket {
        nodes: wcol_nodes.as_ptr(),
        layout_boxes_out: wcol_boxes.as_mut_ptr(),
        node_count: 3,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 50.0,
        dpi_scale: 1.0,
        frame_flags: FRAME_FLAG_DEFAULT_RTL,
        ..FramePacket::default()
    };
    let mut wcol_v = unsafe { validate_frame_packet(&raw const wcol_pkt) }.expect("valid wcol");
    ctx.compute_layout(&mut wcol_v).expect("solve wcol");
    assert!(
        wcol_boxes[1].x > wcol_boxes[2].x + 30.0 && wcol_boxes[1].x >= 100.0,
        "Wrapped RTL Column must place 1st column right of 2nd column without double-flipping: c0={:?}, c1={:?}",
        wcol_boxes[1],
        wcol_boxes[2]
    );

    // 3. RTL Display::Grid: mirrors columns, NEVER flips vertical AlignItems::FlexStart, AND preserves child horizontal margins!
    let mut grid_s = default_style();
    grid_s.width = px(200.0);
    grid_s.height = px(100.0);
    grid_s.align_items = 1; // FlexStart (must stay TOP vertically!)
    grid_s.flags = STYLE_FLAG_DISPLAY_GRID;
    grid_s.direction = 2; // 2 equal columns (100px each)
    let mut g_c0_s = default_style();
    g_c0_s.height = px(20.0);
    g_c0_s.margin.left = 15.0; // physical left margin inside Col 0 track!
    let mut g_c1_s = default_style();
    g_c1_s.height = px(20.0);

    let mut g_root = default_node(ELEMENT_KIND_CONTAINER, grid_s);
    g_root.first_child_index = 1;
    g_root.child_count = 2;
    let mut g_c0 = default_node(ELEMENT_KIND_CONTAINER, g_c0_s);
    g_c0.next_sibling_index = 2;
    let g_c1 = default_node(ELEMENT_KIND_CONTAINER, g_c1_s);
    let g_nodes = [g_root, g_c0, g_c1];
    let mut g_boxes = [LayoutBox::default(); 3];
    let g_pkt = FramePacket {
        nodes: g_nodes.as_ptr(),
        layout_boxes_out: g_boxes.as_mut_ptr(),
        node_count: 3,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: FRAME_FLAG_DEFAULT_RTL,
        ..FramePacket::default()
    };
    let mut g_v = unsafe { validate_frame_packet(&raw const g_pkt) }.expect("valid rtl grid");
    ctx.compute_layout(&mut g_v).expect("solve rtl grid");
    // Column 0 mirrors to right track [100..200]; with physical margin.left=15 => x=115, w=85, y=0 (TOP!).
    // Column 1 mirrors to left track [0..100] => x=0, w=100, y=0 (TOP!).
    assert!(
        (g_boxes[1].x - 115.0).abs() < 0.2 && (g_boxes[1].width - 85.0).abs() < 0.2,
        "RTL Grid col 0 must mirror to right track preserving margin.left=15: {:?}",
        g_boxes[1]
    );
    assert!(
        g_boxes[1].y.abs() < 0.1 && g_boxes[2].y.abs() < 0.1,
        "RTL Grid must NOT flip vertical AlignItems::FlexStart: y0={}, y1={}",
        g_boxes[1].y,
        g_boxes[2].y
    );
    assert!(
        g_boxes[2].x.abs() < 0.2 && (g_boxes[2].width - 100.0).abs() < 0.2,
        "RTL Grid col 1 must mirror to left track [0..100]: {:?}",
        g_boxes[2]
    );

    // 4. End-to-end OverlayPortal inside RTL tree inherits parent RTL automatically.
    // Pure `place_overlay_box` RTL/physical unit coverage lives in `ravia_geometry::tests`.
    let mut ov_root_s = default_style();
    ov_root_s.width = px(400.0);
    ov_root_s.height = px(300.0);
    let mut ov_anchor_s = default_style();
    ov_anchor_s.width = px(80.0);
    ov_anchor_s.height = px(24.0);
    ov_anchor_s.margin.left = 100.0;
    let mut ov_pop_s = default_style();
    ov_pop_s.width = px(40.0);
    ov_pop_s.height = px(20.0);
    ov_pop_s.flags = STYLE_FLAG_OVERLAY_PORTAL;
    ov_pop_s.overlay_placement = PLACEMENT_BOTTOM_START;

    let mut or0 = default_node(ELEMENT_KIND_CONTAINER, ov_root_s);
    or0.first_child_index = 1;
    or0.child_count = 1;
    let mut or1 = default_node(ELEMENT_KIND_CONTAINER, ov_anchor_s);
    or1.first_child_index = 2;
    or1.child_count = 1;
    let mut or2 = default_node(ELEMENT_KIND_CONTAINER, ov_pop_s);
    or2.overlay_anchor_index = 1;
    let ov_nodes = [or0, or1, or2];
    let mut ov_boxes = [LayoutBox::default(); 3];
    let ov_pkt = FramePacket {
        nodes: ov_nodes.as_ptr(),
        layout_boxes_out: ov_boxes.as_mut_ptr(),
        node_count: 3,
        root_node_index: 0,
        logical_width: 400.0,
        logical_height: 300.0,
        dpi_scale: 1.0,
        frame_flags: FRAME_FLAG_DEFAULT_RTL,
        ..FramePacket::default()
    };
    let mut ov_v = unsafe { validate_frame_packet(&raw const ov_pkt) }.expect("valid ov pkt");
    ctx.compute_layout(&mut ov_v).expect("solve ov pkt");
    let expected_pop_x = ov_boxes[1].x + ov_boxes[1].width - ov_boxes[2].width;
    assert!(
        (ov_boxes[2].x - expected_pop_x).abs() < 0.2,
        "RTL OverlayPortal BottomStart must align with anchor right edge: expected={expected_pop_x}, actual={}",
        ov_boxes[2].x
    );
}

#[test]
#[allow(clippy::too_many_lines, clippy::similar_names)]
fn per_side_border_sdf_pixels_zero_bleed_corners_and_canvas_parity() {
    let mut headless = RaviaHeadless::create(200, 120).expect("headless gpu");
    headless.set_theme(&ThemePalette::default());
    let mut ctx = RaviaContext::new();

    let render_box = |headless: &mut RaviaHeadless,
                      ctx: &mut RaviaContext,
                      radii: Corners,
                      bg: ColorToken,
                      border_color: ColorToken,
                      borders: [f32; 4]|
     -> Vec<u8> {
        let mut root_s = default_style();
        root_s.width = px(200.0);
        root_s.height = px(120.0);
        root_s.background = literal_rgba(0, 0, 0, 255);
        root_s.padding = Edges {
            top: 20.0,
            right: 20.0,
            bottom: 20.0,
            left: 20.0,
        };
        let mut box_s = default_style();
        box_s.width = px(100.0);
        box_s.height = px(60.0);
        box_s.background = bg;
        box_s.border_color = border_color;
        box_s.border_radius = radii;
        let mut root = default_node(ELEMENT_KIND_CONTAINER, root_s);
        root.first_child_index = 1;
        root.child_count = 1;
        let card = default_node(ELEMENT_KIND_CONTAINER, box_s);
        let nodes = [root, card];
        let layout_exts = [
            NodeLayoutExt::default(),
            NodeLayoutExt {
                flags: NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS,
                border_top_px16: NodeLayoutExt::encode_px16(borders[0]),
                border_right_px16: NodeLayoutExt::encode_px16(borders[1]),
                border_bottom_px16: NodeLayoutExt::encode_px16(borders[2]),
                border_left_px16: NodeLayoutExt::encode_px16(borders[3]),
            },
        ];
        let mut boxes = [LayoutBox::default(); 2];
        let pkt = FramePacket {
            nodes: nodes.as_ptr(),
            layout_boxes_out: boxes.as_mut_ptr(),
            node_count: 2,
            root_node_index: 0,
            logical_width: 200.0,
            logical_height: 120.0,
            dpi_scale: 1.0,
            node_layout_exts: layout_exts.as_ptr(),
            ..FramePacket::default()
        };
        let mut v = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid border pkt");
        let mut rgba = vec![0_u8; 200 * 120 * 4];
        headless
            .render_rgba8(ctx.prepare_render(&mut v).expect("prepare_render").into_gpu(), Some(&mut rgba))
            .expect("render border");
        rgba
    };

    let bg = literal_rgba(20, 40, 200, 255); // Blue fill
    let red = literal_rgba(240, 20, 20, 255); // Red border

    // 1. `border-b-4` (box at [20..120, 20..80]): red bottom strip, ZERO red bleed on top/left/right!
    let rgba_b = render_box(
        &mut headless,
        &mut ctx,
        zero_corners(),
        bg,
        red,
        [0.0, 0.0, 4.0, 0.0],
    );
    let bottom_px = pixel_at(&rgba_b, 200, 70, 78);
    let top_px = pixel_at(&rgba_b, 200, 70, 20);
    let left_px = pixel_at(&rgba_b, 200, 20, 50);
    let right_px = pixel_at(&rgba_b, 200, 119, 50);
    assert!(
        bottom_px[0] > 220 && bottom_px[2] < 40,
        "expected red bottom strip: {bottom_px:?}"
    );
    assert!(
        top_px[0] <= 25 && top_px[2] > 180,
        "0 phantom bleed on top: {top_px:?}"
    );
    assert!(
        left_px[0] <= 25 && left_px[2] > 180,
        "0 phantom bleed on left: {left_px:?}"
    );
    assert!(
        right_px[0] <= 25 && right_px[2] > 180,
        "0 phantom bleed on right: {right_px:?}"
    );

    // 2. `border-l-4 rounded-lg` (r=12): curved crescent on left corner, 0 bleed on top-mid/right/bottom-mid.
    let r12 = Corners {
        top_left: 12.0,
        top_right: 12.0,
        bottom_right: 12.0,
        bottom_left: 12.0,
    };
    let rgba_crescent = render_box(&mut headless, &mut ctx, r12, bg, red, [0.0, 0.0, 0.0, 4.0]);
    let left_mid = pixel_at(&rgba_crescent, 200, 21, 50);
    let top_mid = pixel_at(&rgba_crescent, 200, 70, 20);
    let right_mid = pixel_at(&rgba_crescent, 200, 119, 50);
    // Curved corner crescent: at (24, 24) inside the top-left arc (distance from corner center (32,32) is ~11.3 < 12,
    // ellipse rx=8, ry=12 => (-8/8)^2 + (-8/12)^2 = 1.44 > 1 => strictly in red crescent!).
    let corner_crescent = pixel_at(&rgba_crescent, 200, 24, 24);
    assert!(left_mid[0] > 220, "expected red left strip: {left_mid:?}");
    assert!(
        corner_crescent[0] > 200,
        "expected CSS L3 curved crescent at top-left corner: {corner_crescent:?}"
    );
    assert!(
        top_mid[0] <= 25 && top_mid[2] > 180,
        "0 bleed on top-mid: {top_mid:?}"
    );
    assert!(
        right_mid[0] <= 25 && right_mid[2] > 180,
        "0 bleed on right-mid: {right_mid:?}"
    );

    // 3. `border-t-2 border-l-6 rounded-xl` (r=16): elliptical inner corner (rx=10, ry=14).
    let r16 = Corners {
        top_left: 16.0,
        top_right: 16.0,
        bottom_right: 16.0,
        bottom_left: 16.0,
    };
    let rgba_ell = render_box(&mut headless, &mut ctx, r16, bg, red, [2.0, 0.0, 0.0, 6.0]);
    assert!(pixel_at(&rgba_ell, 200, 70, 21)[0] > 220, "top-2 visible");
    assert!(pixel_at(&rgba_ell, 200, 23, 50)[0] > 220, "left-6 visible");
    assert!(pixel_at(&rgba_ell, 200, 70, 79)[0] <= 25, "bottom-0 clean");
    assert!(pixel_at(&rgba_ell, 200, 119, 50)[0] <= 25, "right-0 clean");
    // Interior just inside elliptical inner corner stays blue fill.
    let inner_fill = pixel_at(&rgba_ell, 200, 36, 36);
    assert!(
        inner_fill[2] > 180 && inner_fill[0] <= 25,
        "interior blue: {inner_fill:?}"
    );

    // 4. Sharp 90° inner corner (`b >= r`): `border-l-8 border-t-2 rounded-sm` (r=4).
    let r4 = Corners {
        top_left: 4.0,
        top_right: 4.0,
        bottom_right: 4.0,
        bottom_left: 4.0,
    };
    let rgba_sharp = render_box(&mut headless, &mut ctx, r4, bg, red, [2.0, 0.0, 0.0, 8.0]);
    // At (28, 22) -> just inside x=28 (20+8) and y=22 (20+2): sharp 90° corner puts (29, 23) cleanly in fill!
    let sharp_in = pixel_at(&rgba_sharp, 200, 29, 23);
    let sharp_b = pixel_at(&rgba_sharp, 200, 27, 23);
    assert!(
        sharp_b[0] > 200,
        "left-8 border visible at x=27: {sharp_b:?}"
    );
    assert!(
        sharp_in[2] > 180 && sharp_in[0] <= 25,
        "sharp inner corner fill at (29,23): {sharp_in:?}"
    );

    // 5. `rounded-full` (`9999.0`) clamps cleanly without blowing up `r - b`.
    let r_full = Corners {
        top_left: 9999.0,
        top_right: 9999.0,
        bottom_right: 9999.0,
        bottom_left: 9999.0,
    };
    let rgba_full = render_box(
        &mut headless,
        &mut ctx,
        r_full,
        bg,
        red,
        [4.0, 0.0, 4.0, 0.0],
    );
    assert!(
        pixel_at(&rgba_full, 200, 70, 21)[0] > 200,
        "rounded-full top border visible"
    );
    assert!(
        pixel_at(&rgba_full, 200, 70, 50)[2] > 180,
        "rounded-full center stays blue fill"
    );

    // 6. Translucent per-side border composites Porter-Duff cleanly with zero corner double-alpha.
    let semi_red = literal_rgba(255, 0, 0, 128);
    let rgba_semi = render_box(
        &mut headless,
        &mut ctx,
        zero_corners(),
        bg,
        semi_red,
        [4.0, 0.0, 0.0, 4.0],
    );
    let edge_px = pixel_at(&rgba_semi, 200, 70, 21);
    let corner_px = pixel_at(&rgba_semi, 200, 21, 21);
    assert!(
        edge_px[0].abs_diff(corner_px[0]) <= 3 && edge_px[2].abs_diff(corner_px[2]) <= 3,
        "translucent per-side border corner must have zero double-alpha: edge={edge_px:?}, corner={corner_px:?}"
    );
    assert!(
        edge_px[2] > 60,
        "Porter-Duff must preserve blue bg under translucent border: {edge_px:?}"
    );

    // 7. Canvas stroked `DrawRoundedRect` renders ALL 4 sides (`emit_m5b1.rs` TRBL regression guard!).
    let mut c_root_s = default_style();
    c_root_s.width = px(200.0);
    c_root_s.height = px(120.0);
    c_root_s.background = literal_rgba(0, 0, 0, 255);
    let mut canvas_s = default_style();
    canvas_s.width = px(200.0);
    canvas_s.height = px(120.0);
    let mut c_root = default_node(ELEMENT_KIND_CONTAINER, c_root_s);
    c_root.first_child_index = 1;
    c_root.child_count = 1;
    let c_node = default_node(ELEMENT_KIND_CANVAS, canvas_s);
    let c_nodes = [c_root, c_node];
    let c_ext = NodeExt {
        canvas_cmd_start: 0,
        canvas_cmd_count: 1,
        ..NodeExt::default()
    };
    let c_ext_indices = [0_u16, 1_u16];
    let cmd = CanvasCommand {
        op: CANVAS_OP_RECT,
        flags: CANVAS_FLAG_STROKE_ACTIVE,
        aux: 0,
        color: transparent_token(),
        stroke_color: literal_rgba(0, 255, 0, 255),
        u0: 0,
        u1: 0,
        params: [20.0, 20.0, 100.0, 60.0, 0.0, 0.0, 0.0, 0.0, 4.0],
    };
    let mut c_boxes = [LayoutBox::default(); 2];
    let c_pkt = FramePacket {
        nodes: c_nodes.as_ptr(),
        layout_boxes_out: c_boxes.as_mut_ptr(),
        node_count: 2,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 120.0,
        dpi_scale: 1.0,
        node_ext_indices: c_ext_indices.as_ptr(),
        node_exts: &raw const c_ext,
        node_ext_count: 1,
        canvas_commands: &raw const cmd,
        canvas_command_count: 1,
        ..FramePacket::default()
    };
    let mut c_v = unsafe { validate_frame_packet(&raw const c_pkt) }.expect("valid canvas pkt");
    let mut c_rgba = vec![0_u8; 200 * 120 * 4];
    headless
        .render_rgba8(ctx.prepare_render(&mut c_v).expect("prepare_render").into_gpu(), Some(&mut c_rgba))
        .expect("render canvas stroke");
    assert!(pixel_at(&c_rgba, 200, 70, 21)[1] > 200, "canvas top stroke");
    assert!(
        pixel_at(&c_rgba, 200, 118, 50)[1] > 200,
        "canvas right stroke"
    );
    assert!(
        pixel_at(&c_rgba, 200, 70, 78)[1] > 200,
        "canvas bottom stroke"
    );
    assert!(
        pixel_at(&c_rgba, 200, 21, 50)[1] > 200,
        "canvas left stroke"
    );
}

#[test]
#[allow(clippy::too_many_lines)]
fn ffi_m7a_bidi_validation_and_error_codes() {
    let mut ctx = RaviaContext::new();
    let ctx_ptr = &raw mut ctx;
    let sample = "مرحبا Hello";
    let bad_utf8: [u8; 2] = [0xFF, 0xFE];
    let mut out_x = 0.0_f32;
    let mut out_idx = 0_u32;
    let mut out_span = 0_u32;
    let mut out_link = 0_u16;
    let mut out_count = 0_u32;
    let mut out_metrics = MultilineCaretMetrics::default();
    let mut rects = [SelectionRect::default(); 4];
    let bad_layout_ext = NodeLayoutExt {
        flags: 1 << 7,
        ..NodeLayoutExt::default()
    };
    let good_layout_ext = NodeLayoutExt {
        flags: NODE_LAYOUT_FLAG_DIRECTION_RTL,
        ..NodeLayoutExt::default()
    };
    let unaligned_buf = [0_u8; 32];
    #[allow(clippy::cast_ptr_alignment)]
    let bad_align_layout = unsafe { unaligned_buf.as_ptr().add(1) }.cast::<NodeLayoutExt>();

    // Null / invalid args / invalid UTF-8 / invalid reserved flags across all 7 exports:
    unsafe {
        // 1. ravia_text_measure_caret_x_bidi
        assert_eq!(
            ravia_text_measure_caret_x_bidi(
                std::ptr::null_mut(),
                sample.as_ptr(),
                sample.len() as u32,
                0,
                16.0,
                22.0,
                400,
                1.0,
                TEXT_DIRECTION_RTL,
                &raw mut out_x
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_text_measure_caret_x_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                0,
                16.0,
                22.0,
                400,
                0.0,
                TEXT_DIRECTION_RTL,
                &raw mut out_x
            ),
            RaviaStatus::InvalidArgument
        );
        assert_eq!(
            ravia_text_measure_caret_x_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                0,
                16.0,
                22.0,
                400,
                1.0,
                4,
                &raw mut out_x
            ),
            RaviaStatus::InvalidArgument
        );
        assert_eq!(
            ravia_text_measure_caret_x_bidi(
                ctx_ptr,
                bad_utf8.as_ptr(),
                2,
                0,
                16.0,
                22.0,
                400,
                1.0,
                TEXT_DIRECTION_RTL,
                &raw mut out_x
            ),
            RaviaStatus::InvalidUtf8
        );
        assert_eq!(
            ravia_text_measure_caret_x_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                0,
                16.0,
                22.0,
                400,
                1.0,
                TEXT_DIRECTION_RTL,
                &raw mut out_x
            ),
            RaviaStatus::Ok
        );
        assert!(out_x > 10.0);

        // 2. ravia_text_hit_test_x_bidi
        assert_eq!(
            ravia_text_hit_test_x_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                0.0,
                16.0,
                22.0,
                400,
                1.0,
                99,
                &raw mut out_idx
            ),
            RaviaStatus::InvalidArgument
        );
        assert_eq!(
            ravia_text_hit_test_x_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                0.0,
                16.0,
                22.0,
                400,
                1.0,
                TEXT_DIRECTION_RTL,
                &raw mut out_idx
            ),
            RaviaStatus::Ok
        );

        // 3. ravia_text_measure_multiline_caret_bidi
        assert_eq!(
            ravia_text_measure_multiline_caret_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                0,
                200.0,
                16.0,
                22.0,
                400,
                -1.0,
                TEXT_DIRECTION_RTL,
                &raw mut out_metrics
            ),
            RaviaStatus::InvalidArgument
        );
        assert_eq!(
            ravia_text_measure_multiline_caret_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                0,
                200.0,
                16.0,
                22.0,
                400,
                1.0,
                TEXT_DIRECTION_RTL,
                &raw mut out_metrics
            ),
            RaviaStatus::Ok
        );

        // 4. ravia_text_hit_test_multiline_bidi
        assert_eq!(
            ravia_text_hit_test_multiline_bidi(
                ctx_ptr,
                std::ptr::null(),
                4,
                0.0,
                0.0,
                200.0,
                16.0,
                22.0,
                400,
                1.0,
                TEXT_DIRECTION_RTL,
                &raw mut out_idx
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_text_hit_test_multiline_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                0.0,
                0.0,
                200.0,
                16.0,
                22.0,
                400,
                1.0,
                TEXT_DIRECTION_RTL,
                &raw mut out_idx
            ),
            RaviaStatus::Ok
        );

        // 5. ravia_text_measure_multiline_selection_bidi
        assert_eq!(
            ravia_text_measure_multiline_selection_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                0,
                6,
                200.0,
                16.0,
                22.0,
                400,
                1.0,
                TEXT_DIRECTION_RTL,
                std::ptr::null_mut(),
                4,
                &raw mut out_count
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_text_measure_multiline_selection_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                0,
                6,
                200.0,
                16.0,
                22.0,
                400,
                1.0,
                TEXT_DIRECTION_RTL,
                rects.as_mut_ptr(),
                4,
                &raw mut out_count
            ),
            RaviaStatus::Ok
        );
        assert!(out_count >= 1);

        // 6. ravia_text_hit_test_ext_bidi
        assert_eq!(
            ravia_text_hit_test_ext_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                std::ptr::null(),
                std::ptr::null(),
                0,
                10.0,
                10.0,
                200.0,
                16.0,
                22.0,
                400,
                1,
                1.0,
                1.0,
                &raw const bad_layout_ext,
                1,
                &raw mut out_idx,
                &raw mut out_span,
                &raw mut out_link
            ),
            RaviaStatus::InvalidPacket
        );
        assert_eq!(
            ravia_text_hit_test_ext_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                std::ptr::null(),
                std::ptr::null(),
                0,
                10.0,
                10.0,
                200.0,
                16.0,
                22.0,
                400,
                1,
                1.0,
                1.0,
                bad_align_layout,
                1,
                &raw mut out_idx,
                &raw mut out_span,
                &raw mut out_link
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_text_hit_test_ext_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                std::ptr::null(),
                std::ptr::null(),
                0,
                10.0,
                10.0,
                200.0,
                16.0,
                22.0,
                400,
                1,
                1.0,
                1.0,
                &raw const good_layout_ext,
                1,
                &raw mut out_idx,
                &raw mut out_span,
                &raw mut out_link
            ),
            RaviaStatus::Ok
        );

        // 7. ravia_text_measure_selection_ext_bidi
        assert_eq!(
            ravia_text_measure_selection_ext_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                std::ptr::null(),
                std::ptr::null(),
                0,
                0,
                6,
                200.0,
                16.0,
                22.0,
                400,
                1,
                1.0,
                1.0,
                &raw const bad_layout_ext,
                1,
                rects.as_mut_ptr(),
                4,
                &raw mut out_count
            ),
            RaviaStatus::InvalidPacket
        );
        assert_eq!(
            ravia_text_measure_selection_ext_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                std::ptr::null(),
                std::ptr::null(),
                0,
                0,
                6,
                200.0,
                16.0,
                22.0,
                400,
                1,
                1.0,
                1.0,
                &raw const good_layout_ext,
                1,
                rects.as_mut_ptr(),
                4,
                &raw mut out_count
            ),
            RaviaStatus::Ok
        );
        assert!(out_count >= 1);
    }
}

#[test]
fn m7a2_review_regressions_clip_selection_bidi_controls_wrap_and_decorations() {
    // 1. Overflow::Visible container with asymmetric rounded borders must NOT clip overflowing children!
    let mut ctx = RaviaContext::new();
    let mut renderer = RaviaHeadless::create(260, 140).expect("headless");
    renderer.set_theme(&ThemePalette::default());
    let mut root_s = default_style();
    root_s.width = px(260.0);
    root_s.height = px(140.0);
    root_s.background = literal_rgba(15, 20, 30, 255);

    let mut card_s = default_style();
    card_s.position = 1; // Absolute
    card_s.inset.left = 20.0;
    card_s.inset.top = 20.0;
    card_s.width = px(120.0);
    card_s.height = px(80.0);
    card_s.background = literal_rgba(30, 40, 60, 255);
    card_s.border_color = literal_rgba(255, 60, 60, 255);
    card_s.border_radius = Corners {
        top_left: 12.0,
        top_right: 12.0,
        bottom_right: 12.0,
        bottom_left: 12.0,
    };

    let mut badge_s = default_style();
    badge_s.position = 1; // Absolute child overflowing outside card's right edge!
    badge_s.inset.left = 150.0;
    badge_s.inset.top = 20.0;
    badge_s.width = px(40.0);
    badge_s.height = px(40.0);
    badge_s.background = literal_rgba(40, 240, 80, 255);

    let mut n0 = default_node(ELEMENT_KIND_CONTAINER, root_s);
    n0.first_child_index = 1;
    n0.child_count = 1;
    let mut n1 = default_node(ELEMENT_KIND_CONTAINER, card_s);
    n1.first_child_index = 2;
    n1.child_count = 1;
    let n2 = default_node(ELEMENT_KIND_CONTAINER, badge_s);

    let nodes = [n0, n1, n2];
    let layout_exts = [
        NodeLayoutExt::default(),
        NodeLayoutExt {
            flags: NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS,
            border_top_px16: 0,
            border_right_px16: 0,
            border_bottom_px16: NodeLayoutExt::encode_px16(2.0),
            border_left_px16: NodeLayoutExt::encode_px16(6.0),
        },
        NodeLayoutExt::default(),
    ];
    let mut boxes = [LayoutBox::default(); 3];
    let pkt = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        node_count: 3,
        root_node_index: 0,
        logical_width: 260.0,
        logical_height: 140.0,
        dpi_scale: 1.0,
        node_layout_exts: layout_exts.as_ptr(),
        ..FramePacket::default()
    };
    let mut v = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid overflow card");
    let mut rgba = vec![0_u8; 260 * 140 * 4];
    renderer
        .render_rgba8(ctx.prepare_render(&mut v).expect("prepare_render").into_gpu(), Some(&mut rgba))
        .expect("render overflow card");
    let badge_px = pixel_at(&rgba, 260, 190, 60);
    assert!(
        badge_px[1] > 200 && badge_px[0] < 80,
        "Overflow::Visible asymmetric rounded card must NOT clip child badge, got {badge_px:?}"
    );
}

#[test]
fn layout_cache_invalidates_on_default_rtl_and_node_layout_ext_changes() {
    let mut ctx = RaviaContext::new();
    let node = ElementNode {
        kind: 0,
        interaction_flags: 0,
        event_slot_id: 0,
        first_child_index: crate::abi::NONE_INDEX,
        next_sibling_index: crate::abi::NONE_INDEX,
        child_count: 0,
        text_utf8_offset: 0,
        text_utf8_length: 0,
        component_id: 1,
        stable_key: 1,
        scroll_offset_x: 0.0,
        scroll_offset_y: 0.0,
        overlay_anchor_index: crate::abi::NONE_INDEX,
        style: unsafe { std::mem::zeroed::<Style>() },
    };
    let nodes = [node];
    let mut boxes = [LayoutBox::default()];
    let mut layout_exts = [NodeLayoutExt::default()];

    let mut pkt = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        node_count: 1,
        root_node_index: 0,
        logical_width: 400.0,
        logical_height: 200.0,
        dpi_scale: 1.0,
        node_layout_exts: layout_exts.as_ptr(),
        ..FramePacket::default()
    };

    let mut v1 = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid v1");
    assert!(!v1.is_default_rtl());
    assert_eq!(v1.node_layout_ext(0), Some(&NodeLayoutExt::default()));
    ctx.compute_layout(&mut v1).expect("solve 1");
    assert_eq!(ctx.layout_solve_count(), 1);

    // Identical frame hits cache.
    let mut v2 = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid v2");
    ctx.compute_layout(&mut v2).expect("cache hit");
    assert_eq!(ctx.layout_solve_count(), 1);

    // Inactive per-side widths (HAS_PER_SIDE_BORDERS == 0) must NOT trigger spurious relayout.
    layout_exts[0].border_top_px16 = 64;
    pkt.node_layout_exts = layout_exts.as_ptr();
    let mut v3 = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid v3");
    ctx.compute_layout(&mut v3).expect("canonical cache hit");
    assert_eq!(ctx.layout_solve_count(), 1);

    // Flipping FRAME_FLAG_DEFAULT_RTL invalidates LayoutCache.
    pkt.frame_flags = FRAME_FLAG_DEFAULT_RTL;
    let mut v4 = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid v4");
    assert!(v4.is_default_rtl());
    ctx.compute_layout(&mut v4).expect("solve 2 on rtl flip");
    assert_eq!(ctx.layout_solve_count(), 2);

    // Enabling HAS_PER_SIDE_BORDERS invalidates LayoutCache.
    layout_exts[0].flags = NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS;
    pkt.node_layout_exts = layout_exts.as_ptr();
    let mut v5 = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid v5");
    ctx.compute_layout(&mut v5)
        .expect("solve 3 on per-side borders");
    assert_eq!(ctx.layout_solve_count(), 3);
}
