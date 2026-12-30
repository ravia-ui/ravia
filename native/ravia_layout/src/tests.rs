//! Standalone deterministic fake-metrics unit tests for `ravia_layout`.
//!
//! Runs with zero dependency on glyph rasterization, image codecs, `wgpu`, software rendering,
//! or `ravia_native`.

use std::collections::BTreeMap;

use ravia_frame::abi::{
    ColorToken, Corners, Dimension, DimensionUnit, Edges, ElementNode, LayoutBox, RaviaImageHandle,
    RaviaStatus, Style, ValidatedFramePacket, ELEMENT_KIND_CONTAINER, ELEMENT_KIND_IMAGE,
    ELEMENT_KIND_TEXT, LITERAL_PALETTE_SENTINEL, NONE_INDEX, STYLE_FLAG_DISPLAY_NONE,
    STYLE_FLAG_OVERLAY_PORTAL, STYLE_FLAG_TEXT_ELLIPSIS, STYLE_FLAG_TEXT_NO_WRAP,
};
use ravia_frame::abi_m4b::{
    GRID_COL_SPAN_FULL, STYLE_FLAG_DISPLAY_GRID, STYLE_FLAG_GRID_AUTO_FIT,
    STYLE_FLAG_GRID_ITEM_SPAN,
};
use ravia_frame::abi_m5a::{
    NodeExt, RichTextSpan, ELEMENT_KIND_RICH_TEXT, NODE_EXT_FLAG_ITALIC,
    NODE_EXT_FLAG_TEXT_OVERFLOW_SHIFT, RICH_SPAN_FLAG_ITALIC_SET, RICH_SPAN_FLAG_ITALIC_VAL,
    RICH_SPAN_FLAG_UNDERLINE_SET, RICH_SPAN_FLAG_UNDERLINE_VAL, TEXT_OVERFLOW_FADE,
};
use ravia_frame::abi_m7a::{
    NodeLayoutExt, FRAME_FLAG_DEFAULT_RTL, NODE_LAYOUT_FLAG_DIRECTION_LTR,
    NODE_LAYOUT_FLAG_DIRECTION_RTL, NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS,
};
use ravia_frame::ExtTextRequest;
use ravia_geometry::overlay::{
    PLACEMENT_BOTTOM_END, PLACEMENT_BOTTOM_START, PLACEMENT_VIEWPORT_POINT,
};

use crate::{ImageMetrics, LayoutState, TextMetrics};

#[derive(Default)]
struct FakeTextMetrics {
    calls: usize,
    last_rich: bool,
    last_min_content: bool,
    last_ambient_rtl: bool,
    last_span_count: usize,
    last_dpi: f32,
    last_os_text_scale: f32,
    char_advance_factor: f32,
}

impl FakeTextMetrics {
    fn new() -> Self {
        Self {
            char_advance_factor: 0.6,
            ..Self::default()
        }
    }
}

impl TextMetrics for FakeTextMetrics {
    fn measure(
        &mut self,
        text: &str,
        request: ExtTextRequest<'_>,
        rich: bool,
        min_content: bool,
    ) -> (f32, f32) {
        self.calls += 1;
        self.last_rich = rich;
        self.last_min_content = min_content;
        self.last_ambient_rtl = request.ambient_rtl;
        self.last_span_count = request.spans.len();
        self.last_dpi = request.dpi_scale;
        self.last_os_text_scale = request.os_text_scale;

        let base_size = if request.font_size.is_finite() && request.font_size > 0.0 {
            request.font_size
        } else {
            16.0
        };
        let scale = if request.os_text_scale.is_finite() && request.os_text_scale > 0.0 {
            request.os_text_scale
        } else {
            1.0
        };
        let eff_size = base_size * scale;
        let char_w = eff_size * self.char_advance_factor;
        let line_h = if request.line_height.is_finite() && request.line_height > 0.0 {
            request.line_height * scale
        } else {
            (eff_size * 1.35).ceil()
        };
        let span_bonus = if rich {
            (request.spans.len() as f32) * 2.0
        } else {
            0.0
        };

        if min_content {
            let max_word_chars = text
                .split_whitespace()
                .map(|w| w.chars().count())
                .max()
                .unwrap_or(0);
            return ((max_word_chars as f32).mul_add(char_w, span_bonus), line_h);
        }

        let natural_w = (text.chars().count() as f32).mul_add(char_w, span_bonus);
        if request.no_wrap {
            return (natural_w, line_h);
        }
        if let Some(max_w) = request.max_width_logical {
            if max_w > 0.0 && natural_w > max_w {
                let lines = (natural_w / max_w).ceil().max(1.0);
                return (max_w, lines * line_h);
            }
        }
        (natural_w, line_h)
    }
}

#[derive(Default)]
struct FakeImageMetrics {
    entries: BTreeMap<u32, (u32, u32, u32)>, // id -> (generation, natural_w, natural_h)
}

impl FakeImageMetrics {
    fn insert(&mut self, handle: RaviaImageHandle, width: u32, height: u32) {
        self.entries
            .insert(handle.id, (handle.generation, width, height));
    }

    fn remove(&mut self, id: u32) {
        self.entries.remove(&id);
    }
}

impl ImageMetrics for FakeImageMetrics {
    fn natural_dimensions(&self, handle: RaviaImageHandle) -> Option<(u32, u32)> {
        if !handle.is_valid() {
            return None;
        }
        let &(gen, w, h) = self.entries.get(&handle.id)?;
        if gen == handle.generation {
            Some((w, h))
        } else {
            None
        }
    }
}

fn px(v: f32) -> Dimension {
    Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: v,
    }
}

fn pct(v: f32) -> Dimension {
    Dimension {
        unit: DimensionUnit::Percent as u32,
        value: v,
    }
}

fn auto_dim() -> Dimension {
    Dimension {
        unit: DimensionUnit::Auto as u32,
        value: 0.0,
    }
}

fn zero_edges() -> Edges {
    Edges {
        top: 0.0,
        right: 0.0,
        bottom: 0.0,
        left: 0.0,
    }
}

fn base_style() -> Style {
    Style {
        direction: 0,
        justify_content: 0,
        align_items: 0,
        flex_wrap: 0,
        position: 0,
        overflow: 0,
        font_weight: 400,
        width: auto_dim(),
        height: auto_dim(),
        min_width: auto_dim(),
        min_height: auto_dim(),
        max_width: auto_dim(),
        max_height: auto_dim(),
        padding: zero_edges(),
        margin: zero_edges(),
        inset: Edges {
            top: f32::NAN,
            right: f32::NAN,
            bottom: f32::NAN,
            left: f32::NAN,
        },
        flex_grow: 0.0,
        flex_shrink: 1.0,
        flex_basis: auto_dim(),
        gap_row: 0.0,
        gap_column: 0.0,
        border_radius: Corners {
            top_left: 0.0,
            top_right: 0.0,
            bottom_right: 0.0,
            bottom_left: 0.0,
        },
        border_width: 0.0,
        font_size: 16.0,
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
        component_id: 0,
        stable_key: 0,
        scroll_offset_x: 0.0,
        scroll_offset_y: 0.0,
        overlay_anchor_index: NONE_INDEX,
        style,
    }
}

fn make_packet<'a>(
    nodes: &'a [ElementNode],
    boxes: &'a mut [LayoutBox],
    utf8: &'a [u8],
    width: f32,
    height: f32,
    dpi: f32,
) -> ValidatedFramePacket<'a> {
    ValidatedFramePacket {
        nodes,
        utf8_bytes: utf8,
        layout_boxes_out: boxes,
        visual_effects: &[],
        ripples: &[],
        node_ext_indices: &[],
        node_exts: &[],
        rich_text_spans: &[],
        selection_highlights: &[],
        image_crops: &[],
        gradients: &[],
        canvas_commands: &[],
        canvas_points: &[],
        node_effect_indices: &[],
        node_effects: &[],
        extra_shadows: &[],
        node_layout_exts: &[],
        fx_descriptors: &[],
        inner_shadows: &[],
        light_scenes: &[],
        light_sources: &[],
        light_occluders: &[],
        root_node_index: 0,
        logical_width: width,
        logical_height: height,
        dpi_scale: dpi,
        os_text_scale: 1.0,
        frame_flags: 0,
        capability_mask: 0,
    }
}

#[test]
fn flexbox_row_column_scroll_and_display_none() {
    let mut state = LayoutState::new();
    let mut text = FakeTextMetrics::new();
    let images = FakeImageMetrics::default();

    let mut root = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            direction: 0, // Row
            width: px(300.0),
            height: px(100.0),
            padding: Edges {
                top: 10.0,
                right: 10.0,
                bottom: 10.0,
                left: 10.0,
            },
            gap_column: 20.0,
            ..base_style()
        },
    );
    root.first_child_index = 1;
    root.child_count = 3;
    root.scroll_offset_x = 5.0;
    root.scroll_offset_y = 3.0;

    let mut c1 = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            width: px(80.0),
            height: px(40.0),
            ..base_style()
        },
    );
    c1.next_sibling_index = 2;

    let mut c2 = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            width: px(999.0),
            height: px(999.0),
            flags: STYLE_FLAG_DISPLAY_NONE,
            ..base_style()
        },
    );
    c2.next_sibling_index = 3;

    let c3 = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            flex_grow: 1.0,
            height: px(40.0),
            ..base_style()
        },
    );

    let nodes = [root, c1, c2, c3];
    let mut boxes = [LayoutBox::default(); 4];
    let mut pkt = make_packet(&nodes, &mut boxes, &[], 300.0, 100.0, 1.0);
    state.solve(&mut pkt, &mut text, &images).expect("solve ok");

    assert_eq!(state.layout_solve_count(), 1);
    assert!((boxes[0].width - 300.0).abs() < 0.01);
    // c1 starts at padding.left(10) - scroll_x(5) = 5, padding.top(10) - scroll_y(3) = 7.
    assert!((boxes[1].x - 5.0).abs() < 0.01);
    assert!((boxes[1].y - 7.0).abs() < 0.01);
    // c2 is display:none -> zero box.
    assert_eq!(boxes[2], LayoutBox::default());
    // c3 grows to fill 300 - 20(padding) - 80(c1) - 20(gap) = 180, at x = 10 + 80 + 20 - 5 = 105.
    assert!((boxes[3].x - 105.0).abs() < 0.01);
    assert!((boxes[3].width - 180.0).abs() < 0.01);
}

#[test]
fn css_grid_fixed_columns_and_spans_with_rtl_reflection() {
    let mut state = LayoutState::new();
    let mut text = FakeTextMetrics::new();
    let images = FakeImageMetrics::default();

    let mut grid_style = base_style();
    grid_style.width = px(220.0);
    grid_style.height = px(120.0);
    grid_style.padding = Edges {
        top: 0.0,
        right: 10.0,
        bottom: 0.0,
        left: 10.0,
    };
    grid_style.gap_column = 20.0;
    grid_style.flags = STYLE_FLAG_DISPLAY_GRID;
    // 2 columns encoded in `direction` per Style::grid_columns()
    grid_style.direction = 2;

    let mut root = make_node(ELEMENT_KIND_CONTAINER, grid_style);
    root.first_child_index = 1;
    root.child_count = 3;

    let mut item_a = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            height: px(30.0),
            margin: Edges {
                top: 0.0,
                right: 0.0,
                bottom: 0.0,
                left: 6.0,
            },
            ..base_style()
        },
    );
    item_a.next_sibling_index = 2;

    let mut item_b = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            height: px(30.0),
            ..base_style()
        },
    );
    item_b.next_sibling_index = 3;

    let mut span_style = base_style();
    span_style.height = px(25.0);
    span_style.flags = STYLE_FLAG_GRID_ITEM_SPAN;
    span_style.flex_basis = Dimension {
        unit: u32::from(GRID_COL_SPAN_FULL),
        value: 1.0,
    };
    let item_full = make_node(ELEMENT_KIND_CONTAINER, span_style);

    let nodes = [root, item_a, item_b, item_full];
    let mut ltr_boxes = [LayoutBox::default(); 4];
    let mut pkt_ltr = make_packet(&nodes, &mut ltr_boxes, &[], 220.0, 120.0, 1.0);
    state
        .solve(&mut pkt_ltr, &mut text, &images)
        .expect("ltr solve");

    // Inner width = 200, 2 cols with 20px gap -> 90px track each.
    // item_a has margin.left=6 -> x = 10 + 6 = 16, width = 84.
    assert!((ltr_boxes[1].x - 16.0).abs() < 0.01);
    assert!((ltr_boxes[1].width - 84.0).abs() < 0.01);
    assert!((ltr_boxes[2].x - 120.0).abs() < 0.01);
    assert!((ltr_boxes[3].width - 200.0).abs() < 0.01);

    // Enable RTL on root: item_a moves to right track with physical margin.left preserved.
    let mut rtl_boxes = [LayoutBox::default(); 4];
    let mut pkt_rtl = make_packet(&nodes, &mut rtl_boxes, &[], 220.0, 120.0, 1.0);
    pkt_rtl.frame_flags = FRAME_FLAG_DEFAULT_RTL;
    state
        .solve(&mut pkt_rtl, &mut text, &images)
        .expect("rtl solve");

    assert_eq!(state.layout_solve_count(), 2);
    assert!(rtl_boxes[1].x > rtl_boxes[2].x);
    assert!((rtl_boxes[2].x - 10.0).abs() < 0.01);
    assert!((rtl_boxes[1].x - 126.0).abs() < 0.01);
    assert!((rtl_boxes[3].width - 200.0).abs() < 0.01);
}

#[test]
fn css_grid_auto_fit_and_per_side_borders_with_explicit_dir_override() {
    let mut state = LayoutState::new();
    let mut text = FakeTextMetrics::new();
    let images = FakeImageMetrics::default();

    let mut grid_style = base_style();
    grid_style.width = px(300.0);
    grid_style.height = px(100.0);
    grid_style.flags = STYLE_FLAG_DISPLAY_GRID | STYLE_FLAG_GRID_AUTO_FIT;
    grid_style.direction = 100;

    let mut root = make_node(ELEMENT_KIND_CONTAINER, grid_style);
    root.first_child_index = 1;
    root.child_count = 2;

    let mut c1 = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            height: px(20.0),
            ..base_style()
        },
    );
    c1.next_sibling_index = 2;
    let c2 = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            height: px(20.0),
            ..base_style()
        },
    );

    let nodes = [root, c1, c2];
    let layout_exts = [
        NodeLayoutExt {
            flags: NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS | NODE_LAYOUT_FLAG_DIRECTION_LTR,
            border_top_px16: 4 * 16,
            border_right_px16: 8 * 16,
            border_bottom_px16: 0,
            border_left_px16: 12 * 16,
        },
        NodeLayoutExt {
            flags: NODE_LAYOUT_FLAG_DIRECTION_RTL,
            ..NodeLayoutExt::default()
        },
        NodeLayoutExt::default(),
    ];
    let mut boxes = [LayoutBox::default(); 3];
    let mut pkt = make_packet(&nodes, &mut boxes, &[], 300.0, 100.0, 1.0);
    pkt.frame_flags = FRAME_FLAG_DEFAULT_RTL; // Overridden by explicit LTR on root
    pkt.node_layout_exts = &layout_exts;

    state.solve(&mut pkt, &mut text, &images).expect("solve ok");
    // Root has explicit LTR + left border 12, top border 4 -> c1 starts at (12, 4), c2 to its right.
    assert!((boxes[1].x - 12.0).abs() < 0.01);
    assert!((boxes[1].y - 4.0).abs() < 0.01);
    assert!(boxes[2].x > boxes[1].x);
}

#[test]
fn overlay_placement_rtl_flip_viewport_point_and_nested_overlay() {
    let mut state = LayoutState::new();
    let mut text = FakeTextMetrics::new();
    let images = FakeImageMetrics::default();

    let mut root = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            width: px(400.0),
            height: px(300.0),
            ..base_style()
        },
    );
    root.first_child_index = 1;
    root.child_count = 3;

    let mut anchor = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            width: px(100.0),
            height: px(30.0),
            margin: Edges {
                top: 20.0,
                right: 0.0,
                bottom: 0.0,
                left: 50.0,
            },
            ..base_style()
        },
    );
    anchor.next_sibling_index = 2;

    let mut overlay = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            width: px(60.0),
            height: px(40.0),
            flags: STYLE_FLAG_OVERLAY_PORTAL,
            overlay_placement: PLACEMENT_BOTTOM_START,
            overlay_offset_px: 4,
            ..base_style()
        },
    );
    overlay.overlay_anchor_index = 1;
    overlay.next_sibling_index = 3;
    overlay.first_child_index = 4;
    overlay.child_count = 1;

    let vp_overlay = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            width: px(80.0),
            height: px(50.0),
            flags: STYLE_FLAG_OVERLAY_PORTAL,
            overlay_placement: PLACEMENT_VIEWPORT_POINT,
            inset: Edges {
                top: 280.0,
                right: f32::NAN,
                bottom: f32::NAN,
                left: 360.0,
            },
            ..base_style()
        },
    );

    let mut nested = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            width: px(30.0),
            height: px(20.0),
            flags: STYLE_FLAG_OVERLAY_PORTAL,
            overlay_placement: PLACEMENT_BOTTOM_END,
            overlay_offset_px: 2,
            ..base_style()
        },
    );
    nested.overlay_anchor_index = 2;

    let nodes = [root, anchor, overlay, vp_overlay, nested];
    let mut boxes_ltr = [LayoutBox::default(); 5];
    let mut pkt_ltr = make_packet(&nodes, &mut boxes_ltr, &[], 400.0, 300.0, 1.0);
    state
        .solve(&mut pkt_ltr, &mut text, &images)
        .expect("ltr overlay");

    // Anchor at (50, 20, 100x30). BottomStart LTR -> x=50, y=54.
    assert!((boxes_ltr[2].x - 50.0).abs() < 0.01);
    assert!((boxes_ltr[2].y - 54.0).abs() < 0.01);
    // ViewportPoint (360, 280) with 80x50 overlay flips on both axes -> (280, 230).
    assert!((boxes_ltr[3].x - 280.0).abs() < 0.01);
    assert!((boxes_ltr[3].y - 230.0).abs() < 0.01);
    // Nested overlay anchored to node 2 (50..110, 54..94) BottomEnd LTR -> x=80, y=96.
    assert!((boxes_ltr[4].x - 80.0).abs() < 0.01);
    assert!((boxes_ltr[4].y - 96.0).abs() < 0.01);

    // Now RTL: BottomStart aligns with anchor's right edge!
    let mut boxes_rtl = [LayoutBox::default(); 5];
    let mut pkt_rtl = make_packet(&nodes, &mut boxes_rtl, &[], 400.0, 300.0, 1.0);
    pkt_rtl.frame_flags = FRAME_FLAG_DEFAULT_RTL;
    state
        .solve(&mut pkt_rtl, &mut text, &images)
        .expect("rtl overlay");
    let anchor_right = boxes_rtl[1].x + boxes_rtl[1].width;
    assert!((boxes_rtl[2].x + boxes_rtl[2].width - anchor_right).abs() < 0.01);
}

#[test]
fn fractional_dpi_preserves_subpixel_logical_coordinates_and_zoom_scales_text() {
    let mut state = LayoutState::new();
    let mut text = FakeTextMetrics::new();
    let images = FakeImageMetrics::default();

    let mut root = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            direction: 0,
            width: px(100.0),
            height: px(40.0),
            ..base_style()
        },
    );
    root.first_child_index = 1;
    root.child_count = 3;

    let mut c1 = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            flex_grow: 1.0,
            ..base_style()
        },
    );
    c1.next_sibling_index = 2;
    let mut c2 = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            flex_grow: 1.0,
            ..base_style()
        },
    );
    c2.next_sibling_index = 3;
    let c3 = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            flex_grow: 1.0,
            ..base_style()
        },
    );

    let nodes = [root, c1, c2, c3];
    let mut boxes = [LayoutBox::default(); 4];
    let mut pkt = make_packet(&nodes, &mut boxes, &[], 100.0, 40.0, 1.25);
    state.solve(&mut pkt, &mut text, &images).expect("solve");

    // Because Taffy rounding is disabled, 100 / 3 stays fractional (~33.3333), never rounded to 33.0.
    assert!((boxes[1].width - (100.0 / 3.0)).abs() < 0.001);
    assert!((boxes[2].x - (100.0 / 3.0)).abs() < 0.001);

    // Changing DPI scale invalidates LayoutCache.
    let mut pkt_hidpi = make_packet(&nodes, &mut boxes, &[], 100.0, 40.0, 2.625);
    state
        .solve(&mut pkt_hidpi, &mut text, &images)
        .expect("solve hidpi");
    assert_eq!(state.layout_solve_count(), 2);

    // Text zoom (`os_text_scale`) changes measured text width and invalidates cache.
    let utf8 = b"Hello world";
    let mut t_root = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            width: px(400.0),
            height: px(100.0),
            align_items: 1, // FlexStart
            ..base_style()
        },
    );
    t_root.first_child_index = 1;
    t_root.child_count = 1;
    let mut t_node = make_node(
        ELEMENT_KIND_TEXT,
        Style {
            font_size: 16.0,
            flags: STYLE_FLAG_TEXT_NO_WRAP,
            ..base_style()
        },
    );
    t_node.text_utf8_offset = 0;
    t_node.text_utf8_length = utf8.len() as u32;

    let t_nodes = [t_root, t_node];
    let mut t_boxes_1x = [LayoutBox::default(); 2];
    let mut pkt_1x = make_packet(&t_nodes, &mut t_boxes_1x, utf8, 400.0, 100.0, 1.5);
    pkt_1x.os_text_scale = 1.0;
    state.solve(&mut pkt_1x, &mut text, &images).expect("1x");
    assert!((text.last_dpi - 1.5).abs() < 1e-6);

    let mut t_boxes_2x = [LayoutBox::default(); 2];
    let mut pkt_2x = make_packet(&t_nodes, &mut t_boxes_2x, utf8, 400.0, 100.0, 1.5);
    pkt_2x.os_text_scale = 2.0;
    state.solve(&mut pkt_2x, &mut text, &images).expect("2x");
    assert!((text.last_os_text_scale - 2.0).abs() < 1e-6);
    assert!(t_boxes_2x[1].width > t_boxes_1x[1].width * 1.9);
}

#[test]
fn rich_text_visual_only_cache_reuse_text_font_invalidation_and_ellipsis_clamp() {
    let mut state = LayoutState::new();
    let mut text = FakeTextMetrics::new();
    let images = FakeImageMetrics::default();

    let utf8 = b"Bold and plain text";
    let mut root = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            width: px(120.0),
            height: px(100.0),
            align_items: 1,
            ..base_style()
        },
    );
    root.first_child_index = 1;
    root.child_count = 1;

    let mut rich = make_node(
        ELEMENT_KIND_RICH_TEXT,
        Style {
            font_size: 16.0,
            flags: STYLE_FLAG_TEXT_NO_WRAP | STYLE_FLAG_TEXT_ELLIPSIS,
            ..base_style()
        },
    );
    rich.text_utf8_offset = 0;
    rich.text_utf8_length = utf8.len() as u32;

    let mut nodes = [root, rich];
    let ext_indices = [0_u16, 1_u16];
    let node_exts = [NodeExt {
        rich_span_start: 0,
        rich_span_count: 1,
        flags: u16::from(TEXT_OVERFLOW_FADE) << NODE_EXT_FLAG_TEXT_OVERFLOW_SHIFT,
        ..NodeExt::default()
    }];
    let mut spans = [RichTextSpan {
        byte_start: 0,
        byte_length: 4,
        font_size: 16.0,
        letter_spacing_px: f32::NAN,
        font_weight: 700,
        flags: RICH_SPAN_FLAG_UNDERLINE_SET | RICH_SPAN_FLAG_UNDERLINE_VAL,
        color: ColorToken {
            palette_index: LITERAL_PALETTE_SENTINEL,
            reserved: 0,
            literal_rgba8: 0xFF00_00FF,
        },
        ..RichTextSpan::default()
    }];
    let mut boxes = [LayoutBox::default(); 2];

    {
        let mut pkt = make_packet(&nodes, &mut boxes, utf8, 120.0, 100.0, 1.0);
        pkt.node_ext_indices = &ext_indices;
        pkt.node_exts = &node_exts;
        pkt.rich_text_spans = &spans;
        state.solve(&mut pkt, &mut text, &images).expect("rich 1");
    }
    assert_eq!(state.layout_solve_count(), 1);
    assert!(text.last_rich);
    assert_eq!(text.last_span_count, 1);
    // Clamped to container width 120 because no_wrap + ellipsis/fade!
    assert!((boxes[1].width - 120.0).abs() < 0.01);

    // Visual-only updates: background color + span color + span underline toggle -> 0 relayouts!
    nodes[0].style.background.literal_rgba8 = 0x1122_33FF;
    spans[0].color.literal_rgba8 = 0x00FF_00FF;
    spans[0].flags = 0;
    let calls_before = text.calls;
    {
        let mut pkt = make_packet(&nodes, &mut boxes, utf8, 120.0, 100.0, 1.0);
        pkt.node_ext_indices = &ext_indices;
        pkt.node_exts = &node_exts;
        pkt.rich_text_spans = &spans;
        state
            .solve(&mut pkt, &mut text, &images)
            .expect("visual reuse");
    }
    assert_eq!(state.layout_solve_count(), 1);
    assert_eq!(text.calls, calls_before);

    // Layout-affecting span flag (italic) invalidates cache.
    spans[0].flags = RICH_SPAN_FLAG_ITALIC_SET | RICH_SPAN_FLAG_ITALIC_VAL;
    {
        let mut pkt = make_packet(&nodes, &mut boxes, utf8, 120.0, 100.0, 1.0);
        pkt.node_ext_indices = &ext_indices;
        pkt.node_exts = &node_exts;
        pkt.rich_text_spans = &spans;
        state
            .solve(&mut pkt, &mut text, &images)
            .expect("span italic");
    }
    assert_eq!(state.layout_solve_count(), 2);
}

#[test]
fn font_cache_invalidation_and_node_ext_family_change_force_resolve() {
    let mut state = LayoutState::new();
    let mut text = FakeTextMetrics::new();
    let images = FakeImageMetrics::default();

    let utf8 = b"Custom font text";
    let mut root = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            width: px(200.0),
            height: px(80.0),
            ..base_style()
        },
    );
    root.first_child_index = 1;
    root.child_count = 1;
    let mut leaf = make_node(ELEMENT_KIND_TEXT, base_style());
    leaf.text_utf8_offset = 0;
    leaf.text_utf8_length = utf8.len() as u32;
    let nodes = [root, leaf];
    let ext_indices = [0_u16, 1_u16];
    let mut node_exts = [NodeExt::default()];
    let mut boxes = [LayoutBox::default(); 2];

    {
        let mut pkt = make_packet(&nodes, &mut boxes, utf8, 200.0, 80.0, 1.0);
        pkt.node_ext_indices = &ext_indices;
        pkt.node_exts = &node_exts;
        state.solve(&mut pkt, &mut text, &images).expect("initial");
    }
    assert_eq!(state.layout_solve_count(), 1);

    // Explicit font invalidation (`invalidate_cache`) forces re-solve on unchanged packet.
    state.invalidate_cache();
    assert!(!state.is_cache_valid());
    {
        let mut pkt = make_packet(&nodes, &mut boxes, utf8, 200.0, 80.0, 1.0);
        pkt.node_ext_indices = &ext_indices;
        pkt.node_exts = &node_exts;
        state
            .solve(&mut pkt, &mut text, &images)
            .expect("font invalidate");
    }
    assert_eq!(state.layout_solve_count(), 2);

    // NodeExt font_family_id / italic change also invalidates cache.
    node_exts[0].font_family_id = 7;
    node_exts[0].flags |= NODE_EXT_FLAG_ITALIC;
    {
        let mut pkt = make_packet(&nodes, &mut boxes, utf8, 200.0, 80.0, 1.0);
        pkt.node_ext_indices = &ext_indices;
        pkt.node_exts = &node_exts;
        state
            .solve(&mut pkt, &mut text, &images)
            .expect("font family");
    }
    assert_eq!(state.layout_solve_count(), 3);
}

#[test]
fn image_natural_dimensions_generation_and_stale_handle_invalidation() {
    let mut state = LayoutState::new();
    let mut text = FakeTextMetrics::new();
    let mut images = FakeImageMetrics::default();

    let h1 = RaviaImageHandle {
        id: 1,
        generation: 1,
    };
    images.insert(h1, 200, 100);

    let mut root = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            direction: 1, // Column
            width: px(100.0),
            height: px(200.0),
            align_items: 1,
            ..base_style()
        },
    );
    root.first_child_index = 1;
    root.child_count = 1;

    let mut img = make_node(
        ELEMENT_KIND_IMAGE,
        Style {
            width: px(100.0),
            height: auto_dim(),
            ..base_style()
        },
    );
    img.text_utf8_offset = h1.id;
    img.text_utf8_length = h1.generation;

    let nodes = [root, img];
    let mut boxes = [LayoutBox::default(); 2];
    let mut pkt = make_packet(&nodes, &mut boxes, &[], 100.0, 200.0, 1.0);
    state.solve(&mut pkt, &mut text, &images).expect("img v1");
    assert_eq!(state.layout_solve_count(), 1);
    // 200x100 natural ratio at width 100 -> height 50.
    assert!((boxes[1].width - 100.0).abs() < 0.01);
    assert!((boxes[1].height - 50.0).abs() < 0.01);

    // Repeat with same generation -> cache hit!
    let mut pkt_hit = make_packet(&nodes, &mut boxes, &[], 100.0, 200.0, 1.0);
    state
        .solve(&mut pkt_hit, &mut text, &images)
        .expect("img hit");
    assert_eq!(state.layout_solve_count(), 1);

    // Bump generation in store while packet still holds stale handle h1 -> stale handle returns None!
    images.insert(
        RaviaImageHandle {
            id: 1,
            generation: 2,
        },
        100,
        200,
    );
    let mut pkt_stale = make_packet(&nodes, &mut boxes, &[], 100.0, 200.0, 1.0);
    state
        .solve(&mut pkt_stale, &mut text, &images)
        .expect("img stale");
    assert_eq!(state.layout_solve_count(), 2);
    assert!((boxes[1].height - 0.0).abs() < 0.01);

    // Update packet to live generation 2 (100x200 natural -> height 200 at width 100).
    let mut img_v2 = img;
    img_v2.text_utf8_length = 2;
    let nodes_v2 = [root, img_v2];
    let mut pkt_v2 = make_packet(&nodes_v2, &mut boxes, &[], 100.0, 200.0, 1.0);
    state
        .solve(&mut pkt_v2, &mut text, &images)
        .expect("img v2");
    assert_eq!(state.layout_solve_count(), 3);
    assert!((boxes[1].height - 200.0).abs() < 0.01);

    // Remove handle completely -> invalidates back to 0 height.
    images.remove(1);
    let mut pkt_gone = make_packet(&nodes_v2, &mut boxes, &[], 100.0, 200.0, 1.0);
    state
        .solve(&mut pkt_gone, &mut text, &images)
        .expect("img gone");
    assert_eq!(state.layout_solve_count(), 4);
    assert!((boxes[1].height - 0.0).abs() < 0.01);
}

#[test]
fn empty_frame_and_failed_solve_invalidate_cache() {
    let mut state = LayoutState::new();
    let mut text = FakeTextMetrics::new();
    let images = FakeImageMetrics::default();

    // Empty packet succeeds cleanly without incrementing solve count.
    let mut empty_boxes: [LayoutBox; 0] = [];
    let mut empty_pkt = make_packet(&[], &mut empty_boxes, &[], 320.0, 240.0, 1.0);
    empty_pkt.root_node_index = NONE_INDEX;
    state
        .solve(&mut empty_pkt, &mut text, &images)
        .expect("empty ok");
    assert_eq!(state.layout_solve_count(), 0);
    assert!(!state.is_cache_valid());

    // Valid frame populates cache.
    let valid_nodes = [make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            width: pct(100.0),
            height: px(60.0),
            ..base_style()
        },
    )];
    let mut boxes = [LayoutBox::default(); 1];
    let mut valid_pkt = make_packet(&valid_nodes, &mut boxes, &[], 320.0, 240.0, 1.0);
    state
        .solve(&mut valid_pkt, &mut text, &images)
        .expect("valid 1");
    assert_eq!(state.layout_solve_count(), 1);
    assert!(state.is_cache_valid());

    // Failed solve (out-of-bounds root_node_index) MUST return InvalidPacket and invalidate cache.
    let mut bad_pkt = make_packet(&valid_nodes, &mut boxes, &[], 320.0, 240.0, 1.0);
    bad_pkt.root_node_index = 99;
    assert_eq!(
        state.solve(&mut bad_pkt, &mut text, &images),
        Err(RaviaStatus::InvalidPacket)
    );
    assert!(!state.is_cache_valid());
    assert_eq!(state.layout_solve_count(), 1);

    // Repeating the original valid frame MUST re-solve because the failed solve cleared the cache.
    let mut valid_pkt_again = make_packet(&valid_nodes, &mut boxes, &[], 320.0, 240.0, 1.0);
    state
        .solve(&mut valid_pkt_again, &mut text, &images)
        .expect("valid 2");
    assert_eq!(state.layout_solve_count(), 2);

    // Empty frame also invalidates cache.
    let mut empty_pkt_2 = make_packet(&[], &mut empty_boxes, &[], 320.0, 240.0, 1.0);
    empty_pkt_2.root_node_index = NONE_INDEX;
    state
        .solve(&mut empty_pkt_2, &mut text, &images)
        .expect("empty 2");
    assert!(!state.is_cache_valid());
}

#[test]
fn zero_scratch_capacity_growth_after_warmup_across_reuse_and_resolves() {
    let mut state = LayoutState::new();
    let mut text = FakeTextMetrics::new();
    let images = FakeImageMetrics::default();

    let utf8 = b"Steady state layout text";
    let mut root = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            direction: 1,
            width: px(320.0),
            height: px(200.0),
            ..base_style()
        },
    );
    root.first_child_index = 1;
    root.child_count = 2;

    let mut label = make_node(
        ELEMENT_KIND_TEXT,
        Style {
            font_size: 14.0,
            ..base_style()
        },
    );
    label.text_utf8_offset = 0;
    label.text_utf8_length = utf8.len() as u32;
    label.next_sibling_index = 2;

    let mut badge = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            width: px(48.0),
            height: px(24.0),
            flags: STYLE_FLAG_OVERLAY_PORTAL,
            overlay_placement: PLACEMENT_BOTTOM_START,
            ..base_style()
        },
    );
    badge.overlay_anchor_index = 1;

    let mut nodes = [root, label, badge];
    let mut boxes = [LayoutBox::default(); 3];

    // Warmup frame populates all scratch vectors & cache buffers.
    {
        let mut pkt = make_packet(&nodes, &mut boxes, utf8, 320.0, 200.0, 1.0);
        pkt.frame_flags = FRAME_FLAG_DEFAULT_RTL;
        state.solve(&mut pkt, &mut text, &images).expect("warmup");
    }
    let caps_after_warmup = state.scratch_capacities();

    // 10 visual-only cache hits: zero capacity growth and zero solves.
    for step in 0..10_u32 {
        nodes[0].style.background.literal_rgba8 = 0x1020_3000 | step;
        let mut pkt = make_packet(&nodes, &mut boxes, utf8, 320.0, 200.0, 1.0);
        pkt.frame_flags = FRAME_FLAG_DEFAULT_RTL;
        state.solve(&mut pkt, &mut text, &images).expect("reuse");
        assert_eq!(state.scratch_capacities(), caps_after_warmup);
    }
    assert_eq!(state.layout_solve_count(), 1);

    // 10 layout-mutating full solves of the same node count: zero scratch vector capacity growth.
    for step in 1..=10_u32 {
        nodes[2].style.width = px(48.0 + (step as f32));
        let mut pkt = make_packet(&nodes, &mut boxes, utf8, 320.0, 200.0, 1.0);
        pkt.frame_flags = FRAME_FLAG_DEFAULT_RTL;
        state.solve(&mut pkt, &mut text, &images).expect("resolve");
        assert_eq!(state.scratch_capacities(), caps_after_warmup);
    }
    assert_eq!(state.layout_solve_count(), 11);
}
