//! Unit, FFI validation, `LayoutCache`, icon atlas, SDF ripple, and multi-line text tests for M4b.1.

use std::ptr;

use crate::abi::{
    validate_frame_packet, ColorToken, Corners, Dimension, DimensionUnit, Edges, ElementNode,
    FramePacket, LayoutBox, RaviaStatus, Style, ThemePalette, ELEMENT_KIND_CONTAINER,
    LITERAL_PALETTE_SENTINEL, NONE_INDEX,
};
use crate::abi_m4b::{
    MultilineCaretMetrics, RippleEffect, SelectionRect, ELEMENT_KIND_ICON, GRID_COL_SPAN_FULL,
    MAX_RIPPLES, STYLE_FLAG_DISPLAY_GRID, STYLE_FLAG_GRID_AUTO_FIT, STYLE_FLAG_GRID_ITEM_SPAN,
};
use crate::ffi_text::{
    ravia_text_hit_test_multiline, ravia_text_measure_multiline_caret,
    ravia_text_measure_multiline_selection,
};
use crate::gpu::RaviaHeadless;
use crate::icon_paths::{lookup_builtin_icon, BUILTIN_ICON_COUNT};
use crate::layout::RaviaContext;

fn default_style() -> Style {
    Style {
        direction: 0,
        justify_content: 0,
        align_items: 0,
        flex_wrap: 0,
        position: 0,
        overflow: 0,
        font_weight: 400,
        width: Dimension {
            unit: DimensionUnit::Auto as u32,
            value: 0.0,
        },
        height: Dimension {
            unit: DimensionUnit::Auto as u32,
            value: 0.0,
        },
        min_width: Dimension {
            unit: DimensionUnit::Auto as u32,
            value: 0.0,
        },
        min_height: Dimension {
            unit: DimensionUnit::Auto as u32,
            value: 0.0,
        },
        max_width: Dimension {
            unit: DimensionUnit::Auto as u32,
            value: 0.0,
        },
        max_height: Dimension {
            unit: DimensionUnit::Auto as u32,
            value: 0.0,
        },
        padding: Edges {
            top: 0.0,
            right: 0.0,
            bottom: 0.0,
            left: 0.0,
        },
        margin: Edges {
            top: 0.0,
            right: 0.0,
            bottom: 0.0,
            left: 0.0,
        },
        inset: Edges {
            top: f32::NAN,
            right: f32::NAN,
            bottom: f32::NAN,
            left: f32::NAN,
        },
        flex_grow: 0.0,
        flex_shrink: 1.0,
        flex_basis: Dimension {
            unit: DimensionUnit::Auto as u32,
            value: 0.0,
        },
        gap_row: 0.0,
        gap_column: 0.0,
        border_radius: Corners {
            top_left: 0.0,
            top_right: 0.0,
            bottom_right: 0.0,
            bottom_left: 0.0,
        },
        border_width: 0.0,
        font_size: 14.0,
        line_height: 0.0,
        flags: 0,
        background: ColorToken {
            palette_index: 0,
            reserved: 0,
            literal_rgba8: 0,
        },
        border_color: ColorToken {
            palette_index: 0,
            reserved: 0,
            literal_rgba8: 0,
        },
        text_color: ColorToken {
            palette_index: 6,
            reserved: 0,
            literal_rgba8: 0,
        },
        shadow_offset_x: 0.0,
        shadow_offset_y: 0.0,
        shadow_blur: 0.0,
        shadow_spread: 0.0,
        shadow_color: ColorToken {
            palette_index: 0,
            reserved: 0,
            literal_rgba8: 0,
        },
        overflow_y: 0,
        overlay_placement: 0,
        overlay_offset_px: 0,
    }
}

fn px(v: f32) -> Dimension {
    Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: v,
    }
}

fn literal_color(rgba8: u32) -> ColorToken {
    ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: rgba8,
    }
}

fn make_node(kind: u8, style: Style) -> ElementNode {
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

fn grid_style_fixed(cols: u8, gap: f32) -> Style {
    let mut s = default_style();
    s.flags = STYLE_FLAG_DISPLAY_GRID;
    s.direction = cols;
    s.flex_wrap = 0;
    s.gap_row = gap;
    s.gap_column = gap;
    s
}

fn grid_style_auto_fit(min_px: u16, gap: f32) -> Style {
    let mut s = default_style();
    s.flags = STYLE_FLAG_DISPLAY_GRID | STYLE_FLAG_GRID_AUTO_FIT;
    s.direction = (min_px & 0xFF) as u8;
    s.flex_wrap = (min_px >> 8) as u8;
    s.gap_row = gap;
    s.gap_column = gap;
    s
}

fn with_grid_span(mut s: Style, col_span: u8, row_span: u8) -> Style {
    s.flags |= STYLE_FLAG_GRID_ITEM_SPAN;
    s.flex_basis = Dimension {
        unit: u32::from(col_span) | (u32::from(row_span) << 8),
        value: 0.0,
    };
    s
}

fn test_palette() -> ThemePalette {
    let mut colors = [[0.0_f32; 4]; 64];
    colors[0] = [0.0, 0.0, 0.0, 0.0];
    colors[1] = [0.08, 0.08, 0.10, 1.0];
    colors[2] = [0.15, 0.15, 0.18, 1.0];
    colors[6] = [1.0, 1.0, 1.0, 1.0];
    colors[10] = [0.2, 0.5, 1.0, 1.0];
    ThemePalette { colors }
}

#[test]
fn css_grid_fixed_columns_spans_and_auto_fit_layout() {
    let mut ctx = RaviaContext::new();

    let mut root_style = grid_style_fixed(3, 10.0);
    root_style.width = px(320.0);

    let mut c0 = make_node(
        ELEMENT_KIND_CONTAINER,
        with_grid_span(default_style(), 2, 0),
    );
    c0.style.height = px(40.0);
    c0.next_sibling_index = 2;

    let mut c1 = make_node(ELEMENT_KIND_CONTAINER, default_style());
    c1.style.height = px(40.0);
    c1.next_sibling_index = 3;

    let mut c2 = make_node(
        ELEMENT_KIND_CONTAINER,
        with_grid_span(default_style(), GRID_COL_SPAN_FULL, 0),
    );
    c2.style.height = px(30.0);
    c2.next_sibling_index = 4;

    let mut c3 = make_node(
        ELEMENT_KIND_CONTAINER,
        with_grid_span(default_style(), 1, 2),
    );
    c3.style.min_height = px(20.0);
    c3.next_sibling_index = 5;

    let mut c4 = make_node(ELEMENT_KIND_CONTAINER, default_style());
    c4.style.height = px(25.0);
    c4.next_sibling_index = 6;

    let mut c5 = make_node(ELEMENT_KIND_CONTAINER, default_style());
    c5.style.height = px(25.0);

    let mut root = make_node(ELEMENT_KIND_CONTAINER, root_style);
    root.first_child_index = 1;
    root.child_count = 6;

    let nodes = [root, c0, c1, c2, c3, c4, c5];
    let mut boxes = [LayoutBox::default(); 7];
    let packet = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        node_count: nodes.len() as u32,
        root_node_index: 0,
        logical_width: 320.0,
        logical_height: 200.0,
        dpi_scale: 1.0,
        ..FramePacket::empty()
    };

    let mut validated =
        unsafe { validate_frame_packet(&raw const packet) }.expect("valid fixed grid packet");
    ctx.compute_layout(&mut validated).expect("grid layout ok");

    assert!(
        (boxes[1].width - 210.0).abs() < 1.0,
        "col-span-2 width: {}",
        boxes[1].width
    );
    assert!((boxes[2].x - 220.0).abs() < 1.0, "col 3 x: {}", boxes[2].x);
    assert!(
        (boxes[2].width - 100.0).abs() < 1.0,
        "col 3 width: {}",
        boxes[2].width
    );
    assert!(
        (boxes[3].width - 320.0).abs() < 1.0,
        "col-span-full width: {}",
        boxes[3].width
    );
    assert!((boxes[3].y - 50.0).abs() < 1.0, "row 2 y: {}", boxes[3].y);
    assert!(
        boxes[4].height >= 25.0,
        "row-span-2 height: {}",
        boxes[4].height
    );

    // Repeat identical frame -> LayoutCache hit (0 relayouts).
    let recomputes_before = ctx.layout_solve_count();
    ctx.compute_layout(&mut validated)
        .expect("cached grid layout ok");
    assert_eq!(recomputes_before, ctx.layout_solve_count());
}

#[test]
fn css_grid_auto_fit_adapts_column_count_to_viewport_width() {
    let mut ctx = RaviaContext::new();
    let mut root = make_node(ELEMENT_KIND_CONTAINER, grid_style_auto_fit(160, 10.0));
    root.style.width = px(500.0);
    root.first_child_index = 1;
    root.child_count = 4;

    let mut children = [make_node(ELEMENT_KIND_CONTAINER, default_style()); 4];
    for (i, c) in children.iter_mut().enumerate() {
        c.style.height = px(40.0);
        if i + 1 < 4 {
            c.next_sibling_index = (i + 2) as u32;
        }
    }

    let mut auto_nodes = [root, children[0], children[1], children[2], children[3]];
    let mut auto_boxes = [LayoutBox::default(); 5];
    let wide_packet = FramePacket {
        nodes: auto_nodes.as_ptr(),
        layout_boxes_out: auto_boxes.as_mut_ptr(),
        node_count: auto_nodes.len() as u32,
        root_node_index: 0,
        logical_width: 500.0,
        logical_height: 200.0,
        dpi_scale: 1.0,
        ..FramePacket::empty()
    };
    let mut validated_wide =
        unsafe { validate_frame_packet(&raw const wide_packet) }.expect("valid auto-fit wide");
    ctx.compute_layout(&mut validated_wide)
        .expect("wide auto-fit ok");
    assert!(
        (auto_boxes[1].width - 160.0).abs() < 1.0,
        "3-col auto-fit: {}",
        auto_boxes[1].width
    );
    assert!(auto_boxes[3].y < 1.0, "3rd item on row 0 in 500px viewport");

    auto_nodes[0].style.width = px(350.0);
    let narrow_packet = FramePacket {
        nodes: auto_nodes.as_ptr(),
        layout_boxes_out: auto_boxes.as_mut_ptr(),
        node_count: auto_nodes.len() as u32,
        root_node_index: 0,
        logical_width: 350.0,
        logical_height: 200.0,
        dpi_scale: 1.0,
        ..FramePacket::empty()
    };
    let mut validated_narrow =
        unsafe { validate_frame_packet(&raw const narrow_packet) }.expect("valid auto-fit narrow");
    ctx.compute_layout(&mut validated_narrow)
        .expect("narrow auto-fit ok");
    assert!(
        (auto_boxes[1].width - 170.0).abs() < 1.0,
        "2-col auto-fit: {}",
        auto_boxes[1].width
    );
    assert!(
        (auto_boxes[3].y - 50.0).abs() < 1.0,
        "3rd item wraps to row 1"
    );
}

#[test]
fn icon_atlas_all_builtins_svg_arcs_malformed_and_reset() {
    let mut ctx = RaviaContext::new();
    let atlas = ctx.atlas_mut();

    for id in 1..=(BUILTIN_ICON_COUNT as u32) {
        assert!(
            lookup_builtin_icon(id).is_some(),
            "missing builtin icon {id}"
        );
        let entry = atlas
            .get_or_rasterize_icon(id, "", 24, 24, 24.0, 0.0)
            .unwrap_or_else(|| panic!("builtin icon {id} failed to rasterize"));
        assert!(entry.width > 0 && entry.height > 0);
    }

    let complex_svg =
        "M 2 12 L 6 4 H 10 V 8 C 12 4 16 4 18 8 S 22 12 20 16 Q 16 22 12 18 T 4 18 A 4 4 0 1 0 2 12 Z";
    let filled = atlas
        .get_or_rasterize_icon(0, complex_svg, 32, 32, 24.0, 0.0)
        .expect("complex SVG fill rasterized");
    assert!(filled.width > 0);
    let stroked = atlas
        .get_or_rasterize_icon(0, complex_svg, 32, 32, 24.0, 2.0)
        .expect("complex SVG stroke rasterized");
    assert!(stroked.width > 0);

    // Malformed / oversized / unknown IDs fail safely with None (zero panics).
    assert!(atlas
        .get_or_rasterize_icon(0, "", 24, 24, 24.0, 0.0)
        .is_none());
    assert!(atlas
        .get_or_rasterize_icon(9999, "", 24, 24, 24.0, 0.0)
        .is_none());
    assert!(atlas
        .get_or_rasterize_icon(0, "M NaN Inf L 10 10", 24, 24, 24.0, 0.0)
        .is_none());
    assert!(atlas
        .get_or_rasterize_icon(0, "X 1 2 3", 24, 24, 24.0, 0.0)
        .is_none());
    let oversized = "M 0 0 ".repeat(2000);
    assert!(atlas
        .get_or_rasterize_icon(0, &oversized, 24, 24, 24.0, 0.0)
        .is_none());
    // Huge arc radii and overflowing relative coordinates are rejected without NaN/Inf.
    assert!(atlas
        .get_or_rasterize_icon(0, "M 0 0 A 1e20 1e20 0 0 1 10 10", 24, 24, 24.0, 0.0)
        .is_none());
    assert!(atlas
        .get_or_rasterize_icon(0, "M 3.4e38 0 l 3.4e38 0", 24, 24, 24.0, 0.0)
        .is_none());

    // Atlas reset clears cached icon entries and re-rasterizes cleanly.
    atlas.grow_or_reset();
    let after_reset = atlas
        .get_or_rasterize_icon(1, "", 24, 24, 24.0, 0.0)
        .expect("re-rasterizes after atlas reset");
    assert!(after_reset.width > 0);
}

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
fn multiline_text_ffi_caret_trailing_newline_hittest_and_selection() {
    let mut ctx = RaviaContext::new();
    let text = "Hello world\nSecond line\n";
    let bytes = text.as_bytes();

    let mut metrics = MultilineCaretMetrics::default();
    let st = unsafe {
        ravia_text_measure_multiline_caret(
            &raw mut ctx,
            bytes.as_ptr(),
            bytes.len() as u32,
            bytes.len() as u32,
            240.0,
            14.0,
            20.0,
            400,
            1.0,
            &raw mut metrics,
        )
    };
    assert_eq!(st, RaviaStatus::Ok);
    assert!(metrics.x.abs() < 0.01);
    assert!(
        metrics.line_count >= 3,
        "expected >=3 lines, got {}",
        metrics.line_count
    );
    assert_eq!(metrics.visual_line_index, metrics.line_count - 1);
    assert!(
        metrics.y >= 38.0,
        "expected y on 3rd line, got {}",
        metrics.y
    );

    let mut hit_idx = 0u32;
    let st_hit = unsafe {
        ravia_text_hit_test_multiline(
            &raw mut ctx,
            bytes.as_ptr(),
            bytes.len() as u32,
            12.0,
            28.0,
            240.0,
            14.0,
            20.0,
            400,
            1.0,
            &raw mut hit_idx,
        )
    };
    assert_eq!(st_hit, RaviaStatus::Ok);
    let line2_start = "Hello world\n".len() as u32;
    assert!(
        hit_idx >= line2_start && hit_idx < bytes.len() as u32,
        "hit_idx={hit_idx}"
    );

    let mut rects = [SelectionRect::default(); 8];
    let mut rect_count = 0u32;
    let st_sel = unsafe {
        ravia_text_measure_multiline_selection(
            &raw mut ctx,
            bytes.as_ptr(),
            bytes.len() as u32,
            2,
            line2_start + 6,
            240.0,
            14.0,
            20.0,
            400,
            1.0,
            rects.as_mut_ptr(),
            rects.len() as u32,
            &raw mut rect_count,
        )
    };
    assert_eq!(st_sel, RaviaStatus::Ok);
    assert!(
        rect_count >= 2,
        "expected >=2 selection rects, got {rect_count}"
    );
    assert!(rects[0].width > 0.0 && rects[1].width > 0.0);
    assert!(rects[1].y > rects[0].y);

    // Selecting ONLY the newline byte at the end of line 0 (`"Hello world".len()..line2_start`)
    // must still produce a visible trailing newline selection rect.
    let mut nl_count = 0u32;
    let st_nl = unsafe {
        ravia_text_measure_multiline_selection(
            &raw mut ctx,
            bytes.as_ptr(),
            bytes.len() as u32,
            line2_start - 1,
            line2_start,
            240.0,
            14.0,
            20.0,
            400,
            1.0,
            rects.as_mut_ptr(),
            rects.len() as u32,
            &raw mut nl_count,
        )
    };
    assert_eq!(st_nl, RaviaStatus::Ok);
    assert_eq!(nl_count, 1);
    assert!(rects[0].width >= 4.0);
}

#[test]
fn multiline_text_ffi_rejects_null_invalid_utf8_and_bad_dpi() {
    let mut ctx = RaviaContext::new();
    let bytes = b"Hello world";
    let mut metrics = MultilineCaretMetrics::default();
    let mut hit_idx = 0u32;
    let mut rects = [SelectionRect::default(); 4];
    let mut rect_count = 0u32;

    assert_eq!(
        unsafe {
            ravia_text_measure_multiline_caret(
                ptr::null_mut(),
                bytes.as_ptr(),
                bytes.len() as u32,
                0,
                240.0,
                14.0,
                20.0,
                400,
                1.0,
                &raw mut metrics,
            )
        },
        RaviaStatus::NullPointer
    );

    let bad_utf8 = [0xFF_u8, 0xFE_u8];
    assert_eq!(
        unsafe {
            ravia_text_hit_test_multiline(
                &raw mut ctx,
                bad_utf8.as_ptr(),
                2,
                0.0,
                0.0,
                240.0,
                14.0,
                20.0,
                400,
                1.0,
                &raw mut hit_idx,
            )
        },
        RaviaStatus::InvalidUtf8
    );

    assert_eq!(
        unsafe {
            ravia_text_measure_multiline_selection(
                &raw mut ctx,
                bytes.as_ptr(),
                bytes.len() as u32,
                0,
                4,
                240.0,
                14.0,
                20.0,
                400,
                0.0,
                rects.as_mut_ptr(),
                rects.len() as u32,
                &raw mut rect_count,
            )
        },
        RaviaStatus::InvalidArgument
    );
}

fn build_ripple_icon_scene_nodes() -> [ElementNode; 3] {
    let mut root_style = default_style();
    root_style.width = px(128.0);
    root_style.height = px(128.0);
    root_style.background = literal_color(0x1010_10FF);
    root_style.padding = Edges {
        top: 10.0,
        right: 10.0,
        bottom: 10.0,
        left: 10.0,
    };

    let mut card_style = default_style();
    card_style.width = px(100.0);
    card_style.height = px(60.0);
    card_style.border_radius = Corners {
        top_left: 24.0,
        top_right: 24.0,
        bottom_right: 24.0,
        bottom_left: 24.0,
    };
    card_style.background = literal_color(0x2020_20FF);

    let mut icon_style = default_style();
    icon_style.width = px(24.0);
    icon_style.height = px(24.0);
    icon_style.font_size = 24.0;
    icon_style.text_color = ColorToken {
        palette_index: 6,
        reserved: 0,
        literal_rgba8: 0,
    };

    let mut root = make_node(ELEMENT_KIND_CONTAINER, root_style);
    root.first_child_index = 1;
    root.child_count = 1;

    let mut card = make_node(ELEMENT_KIND_CONTAINER, card_style);
    card.first_child_index = 2;
    card.child_count = 1;

    let mut icon = make_node(ELEMENT_KIND_ICON, icon_style);
    icon.text_utf8_offset = 1;
    [root, card, icon]
}

#[test]
fn headless_gpu_ripple_rounded_clip_and_icon_zero_relayout() {
    let mut ctx = RaviaContext::new();
    let mut headless = RaviaHeadless::create(128, 128).expect("headless gpu");
    headless.set_theme(&test_palette());

    let mut nodes = build_ripple_icon_scene_nodes();
    let mut boxes = [LayoutBox::default(); 3];
    let mut rgba = vec![0u8; 128 * 128 * 4];

    let ripple = RippleEffect {
        target_node_index: 1,
        origin_u: 0.5,
        origin_v: 0.5,
        radius_pt: 80.0,
        alpha: 0.5,
        softness_pt: 0.0,
        color: literal_color(0xFF00_00FF),
    };
    let pkt1 = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        ripples: &raw const ripple,
        node_count: 3,
        ripple_count: 1,
        root_node_index: 0,
        logical_width: 128.0,
        logical_height: 128.0,
        dpi_scale: 1.0,
        ..FramePacket::empty()
    };
    let mut validated1 = unsafe { validate_frame_packet(&raw const pkt1) }.expect("valid pkt1");
    let stats1 = headless
        .render_rgba8(&mut ctx, &mut validated1, Some(&mut rgba))
        .expect("render frame 1");
    assert!(stats1.instance_count >= 4);
    let recomputes_after_frame1 = ctx.layout_solve_count();

    let read_px = |buf: &[u8], x: usize, y: usize| -> [u8; 4] {
        let idx = (y * 128 + x) * 4;
        [buf[idx], buf[idx + 1], buf[idx + 2], buf[idx + 3]]
    };
    let center = read_px(&rgba, 60, 40);
    let corner = read_px(&rgba, 11, 11);
    assert!(
        center[0] > 90 && center[0] > center[2] + 40,
        "expected red-tinted center, got {center:?}"
    );
    assert!(
        corner[0] < 35,
        "expected rounded corner outside clip to stay dark bg, got {corner:?}"
    );

    let ripple2 = RippleEffect {
        radius_pt: 110.0,
        alpha: 0.3,
        ..ripple
    };
    nodes[2].style.text_color = ColorToken {
        palette_index: 10,
        reserved: 0,
        literal_rgba8: 0,
    };
    let pkt2 = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        ripples: &raw const ripple2,
        node_count: 3,
        ripple_count: 1,
        root_node_index: 0,
        logical_width: 128.0,
        logical_height: 128.0,
        dpi_scale: 1.0,
        ..FramePacket::empty()
    };
    let mut validated2 = unsafe { validate_frame_packet(&raw const pkt2) }.expect("valid pkt2");
    let _ = headless
        .render_rgba8(&mut ctx, &mut validated2, Some(&mut rgba))
        .expect("render frame 2");
    assert_eq!(
        recomputes_after_frame1,
        ctx.layout_solve_count(),
        "ripple animation and O(1) icon color change must incur 0 taffy relayouts"
    );

    // Swap built-in icon ID at fixed 24x24 -> still 0 taffy relayouts.
    nodes[2].text_utf8_offset = 2;
    let pkt3 = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        node_count: 3,
        root_node_index: 0,
        logical_width: 128.0,
        logical_height: 128.0,
        dpi_scale: 1.0,
        ..FramePacket::empty()
    };
    let mut validated3 = unsafe { validate_frame_packet(&raw const pkt3) }.expect("valid pkt3");
    let _ = headless
        .render_rgba8(&mut ctx, &mut validated3, Some(&mut rgba))
        .expect("render frame 3");
    assert_eq!(
        recomputes_after_frame1,
        ctx.layout_solve_count(),
        "swapping fixed-size icon must incur 0 taffy relayouts"
    );
}

#[test]
fn headless_gpu_custom_svg_viewbox_and_theme_swap() {
    let mut ctx = RaviaContext::new();
    let mut headless = RaviaHeadless::create(128, 128).expect("headless gpu");
    headless.set_theme(&test_palette());

    let mut nodes = build_ripple_icon_scene_nodes();
    let mut boxes = [LayoutBox::default(); 3];
    let svg = b"M 10 10 H 90 V 90 H 10 Z";
    nodes[2].text_utf8_offset = 0;
    nodes[2].text_utf8_length = svg.len() as u32;
    nodes[2].style.font_size = 100.0;
    nodes[2].style.line_height = 0.0;
    nodes[2].style.text_color = ColorToken {
        palette_index: 10,
        reserved: 0,
        literal_rgba8: 0,
    };
    let pkt_svg = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: svg.as_ptr(),
        node_count: 3,
        utf8_byte_count: svg.len() as u32,
        root_node_index: 0,
        logical_width: 128.0,
        logical_height: 128.0,
        dpi_scale: 1.0,
        ..FramePacket::empty()
    };
    let mut rgba_theme_a = vec![0u8; 128 * 128 * 4];
    let mut rgba_theme_b = vec![0u8; 128 * 128 * 4];
    let mut validated_svg =
        unsafe { validate_frame_packet(&raw const pkt_svg) }.expect("valid svg pkt");
    let _ = headless
        .render_rgba8(&mut ctx, &mut validated_svg, Some(&mut rgba_theme_a))
        .expect("render svg theme a");

    let mut alt_palette = test_palette();
    alt_palette.colors[10] = [0.0, 1.0, 0.25, 1.0];
    headless.set_theme(&alt_palette);
    let _ = headless
        .render_rgba8(&mut ctx, &mut validated_svg, Some(&mut rgba_theme_b))
        .expect("render svg theme b");

    let read_px = |buf: &[u8], x: usize, y: usize| -> [u8; 4] {
        let idx = (y * 128 + x) * 4;
        [buf[idx], buf[idx + 1], buf[idx + 2], buf[idx + 3]]
    };
    let icon_px_a = read_px(&rgba_theme_a, 22, 22);
    let icon_px_b = read_px(&rgba_theme_b, 22, 22);
    assert_ne!(
        icon_px_a, icon_px_b,
        "O(1) theme palette swap must change rendered custom SVG icon pixels"
    );
    assert!(
        icon_px_b[1] > 180,
        "expected bright green tinted custom SVG icon pixel, got {icon_px_b:?}"
    );
}

#[test]
fn overlay_placement_viewport_bottom_positions_and_clamps() {
    let anchor = LayoutBox {
        x: 10.0,
        y: 20.0,
        width: 40.0,
        height: 20.0,
        ..LayoutBox::default()
    };

    // Full-width sheet docked flush to viewport bottom.
    let (x, y) = crate::overlay::place_overlay_box(
        anchor,
        400.0,
        300.0,
        400.0,
        800.0,
        crate::overlay::PLACEMENT_VIEWPORT_BOTTOM,
        0,
        false,
    );
    assert!((x - 0.0).abs() < 0.01);
    assert!((y - 500.0).abs() < 0.01);

    // Centered snackbar shifted up by offset_px = 24.
    let (sx, sy) = crate::overlay::place_overlay_box(
        anchor,
        240.0,
        48.0,
        400.0,
        800.0,
        crate::overlay::PLACEMENT_VIEWPORT_BOTTOM,
        24,
        false,
    );
    assert!((sx - 80.0).abs() < 0.01);
    assert!((sy - 728.0).abs() < 0.01);

    // Oversized offset clamps cleanly to top of viewport (0.0).
    let (_, cy) = crate::overlay::place_overlay_box(
        anchor,
        240.0,
        48.0,
        400.0,
        200.0,
        crate::overlay::PLACEMENT_VIEWPORT_BOTTOM,
        500,
        false,
    );
    assert!((cy - 0.0).abs() < 0.01);
}

#[test]
fn overlay_placement_viewport_point_flips_both_axes_and_clamps() {
    let make_point = |x: f32, y: f32| LayoutBox {
        x,
        y,
        width: 0.0,
        height: 0.0,
        ..LayoutBox::default()
    };

    // Normal top-left interior click: opens below-right of cursor by offset = 2.
    let (x, y) = crate::overlay::place_overlay_box(
        make_point(100.0, 80.0),
        180.0,
        120.0,
        800.0,
        600.0,
        crate::overlay::PLACEMENT_VIEWPORT_POINT,
        2,
        false,
    );
    assert!((x - 102.0).abs() < 0.01);
    assert!((y - 82.0).abs() < 0.01);

    // Near right edge: flips left of cursor (`750 - 180 - 2 = 568`).
    let (rx, ry) = crate::overlay::place_overlay_box(
        make_point(750.0, 100.0),
        180.0,
        120.0,
        800.0,
        600.0,
        crate::overlay::PLACEMENT_VIEWPORT_POINT,
        2,
        false,
    );
    assert!((rx - 568.0).abs() < 0.01);
    assert!((ry - 102.0).abs() < 0.01);

    // Near bottom-right corner: flips both left and above cursor.
    let (brx, bry) = crate::overlay::place_overlay_box(
        make_point(760.0, 560.0),
        180.0,
        120.0,
        800.0,
        600.0,
        crate::overlay::PLACEMENT_VIEWPORT_POINT,
        2,
        false,
    );
    assert!((brx - 578.0).abs() < 0.01);
    assert!((bry - 438.0).abs() < 0.01);

    // Oversized overlay clamps cleanly inside [0, max].
    let (cx, cy) = crate::overlay::place_overlay_box(
        make_point(f32::NAN, 999.0),
        900.0,
        700.0,
        800.0,
        600.0,
        crate::overlay::PLACEMENT_VIEWPORT_POINT,
        2,
        false,
    );
    assert!((cx - 0.0).abs() < 0.01);
    assert!((cy - 0.0).abs() < 0.01);
}

#[test]
fn validate_frame_packet_accepts_viewport_point_and_rejects_12() {
    let mut style = default_style();
    style.overlay_placement = crate::overlay::PLACEMENT_VIEWPORT_POINT;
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
