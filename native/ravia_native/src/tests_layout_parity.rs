//! Parity tests comparing `ravia_layout::LayoutState` with deterministic fake metrics against
//! `RaviaContext` (real `GlyphAtlas` + `ImageStagingStore`) across the Step 2.3 packet corpus:
//! RTL, CSS Grid, overlays, fractional DPI, zoom, rich text, stale image handles, empty frames,
//! visual-only cache reuse, failed-solve invalidation, and zero native scratch growth after warmup.

use std::collections::BTreeMap;

use ravia_frame::abi::{
    ColorToken, Corners, Dimension, DimensionUnit, Edges, ElementNode, LayoutBox, RaviaImageHandle,
    RaviaStatus, Style, ValidatedFramePacket, ELEMENT_KIND_CONTAINER, ELEMENT_KIND_IMAGE,
    ELEMENT_KIND_TEXT, LITERAL_PALETTE_SENTINEL, NONE_INDEX, STYLE_FLAG_OVERLAY_PORTAL,
    STYLE_FLAG_TEXT_NO_WRAP,
};
use ravia_frame::abi_m4b::{STYLE_FLAG_DISPLAY_GRID, STYLE_FLAG_GRID_ITEM_SPAN};
use ravia_frame::abi_m5a::{NodeExt, RichTextSpan, ELEMENT_KIND_RICH_TEXT};
use ravia_frame::abi_m7a::{
    NodeLayoutExt, FRAME_FLAG_DEFAULT_RTL, NODE_LAYOUT_FLAG_DIRECTION_RTL,
    NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS,
};
use ravia_frame::ExtTextRequest;
use ravia_geometry::overlay::PLACEMENT_BOTTOM_START;
use ravia_layout::{ImageMetrics, LayoutState, TextMetrics};

use crate::atlas::GlyphAtlas;
use crate::layout::RaviaContext;

/// Forwards `TextMetrics` calls directly to a real [`GlyphAtlas`] using the same simple/extended
/// dispatch rules as `RaviaContext`, verifying that standalone `LayoutState::solve` matches
/// `RaviaContext::compute_layout` bit-for-bit alongside concrete golden layout box assertions.
struct AtlasProxyTextMetrics<'a> {
    atlas: &'a mut GlyphAtlas,
}

impl TextMetrics for AtlasProxyTextMetrics<'_> {
    fn measure(
        &mut self,
        text: &str,
        request: ExtTextRequest<'_>,
        rich: bool,
        min_content: bool,
    ) -> (f32, f32) {
        if rich
            || GlyphAtlas::needs_ext_pipeline(
                text,
                request.ext,
                request.spans,
                request.os_text_scale,
                request.font_weight,
                request.text_direction,
                request.ambient_rtl,
            )
        {
            if min_content {
                self.atlas.measure_text_ext_min_content(text, request)
            } else {
                self.atlas.measure_text_ext(text, request)
            }
        } else if min_content {
            self.atlas.measure_text_min_content(
                text,
                request.font_size,
                request.line_height,
                request.font_weight,
            )
        } else {
            self.atlas.measure_text(
                text,
                request.font_size,
                request.line_height,
                request.font_weight,
                request.max_width_logical,
            )
        }
    }
}

#[derive(Default)]
struct MapImageMetrics {
    entries: BTreeMap<u32, (u32, u32, u32)>,
}

impl MapImageMetrics {
    fn insert(&mut self, handle: RaviaImageHandle, w: u32, h: u32) {
        self.entries.insert(handle.id, (handle.generation, w, h));
    }

    fn remove(&mut self, id: u32) {
        self.entries.remove(&id);
    }
}

impl ImageMetrics for MapImageMetrics {
    fn natural_dimensions(&self, handle: RaviaImageHandle) -> Option<(u32, u32)> {
        if !handle.is_valid() {
            return None;
        }
        let &(gen, w, h) = self.entries.get(&handle.id)?;
        (gen == handle.generation).then_some((w, h))
    }
}

fn px(v: f32) -> Dimension {
    Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: v,
    }
}

fn auto_dim() -> Dimension {
    Dimension {
        unit: DimensionUnit::Auto as u32,
        value: 0.0,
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

fn packet_for<'a>(
    nodes: &'a [ElementNode],
    boxes: &'a mut [LayoutBox],
    utf8: &'a [u8],
    dpi: f32,
    os_text_scale: f32,
    frame_flags: u32,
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
        logical_width: 420.0,
        logical_height: 260.0,
        dpi_scale: dpi,
        os_text_scale,
        frame_flags,
        capability_mask: 0,
    }
}

#[test]
#[allow(clippy::too_many_lines)]
fn parity_layout_state_vs_ravia_context_across_full_corpus() {
    let mut ctx = RaviaContext::new();
    let mut standalone = LayoutState::new();
    let mut ref_atlas = GlyphAtlas::new();
    let mut fake_images = MapImageMetrics::default();

    // Stage a real 8x4 RGBA8 image in RaviaContext and mirror its exact metadata in fake_images.
    let rgba = vec![0xFF_u8; 8 * 4 * 4];
    let img_handle = ctx
        .image_store_mut()
        .stage_raw_rgba8(&rgba, 8, 4)
        .expect("stage image");
    fake_images.insert(img_handle, 8, 4);

    let utf8 = b"Hello RTL Rich Text";
    let mut grid_style = base_style();
    grid_style.width = px(420.0);
    grid_style.height = px(260.0);
    grid_style.padding = Edges {
        top: 6.0,
        right: 8.0,
        bottom: 6.0,
        left: 8.0,
    };
    grid_style.gap_column = 12.0;
    grid_style.gap_row = 8.0;
    grid_style.flags = STYLE_FLAG_DISPLAY_GRID;
    grid_style.direction = 2;
    grid_style.align_items = 1; // FlexStart so intrinsic image height is preserved instead of stretched

    let mut root = make_node(ELEMENT_KIND_CONTAINER, grid_style);
    root.first_child_index = 1;
    root.child_count = 4;

    // Child 1: plain text
    let mut text_node = make_node(
        ELEMENT_KIND_TEXT,
        Style {
            font_size: 15.0,
            flags: STYLE_FLAG_TEXT_NO_WRAP,
            ..base_style()
        },
    );
    text_node.text_utf8_offset = 0;
    text_node.text_utf8_length = 9; // "Hello RTL"
    text_node.next_sibling_index = 2;

    // Child 2: rich text spanning full row
    let mut rich_style = base_style();
    rich_style.font_size = 16.0;
    rich_style.flags = STYLE_FLAG_GRID_ITEM_SPAN;
    rich_style.flex_basis = Dimension {
        unit: 2,
        value: 1.0,
    };
    let mut rich_node = make_node(ELEMENT_KIND_RICH_TEXT, rich_style);
    rich_node.text_utf8_offset = 0;
    rich_node.text_utf8_length = utf8.len() as u32;
    rich_node.next_sibling_index = 3;

    // Child 3: intrinsic image
    let mut img_node = make_node(
        ELEMENT_KIND_IMAGE,
        Style {
            width: px(80.0),
            height: auto_dim(),
            ..base_style()
        },
    );
    img_node.text_utf8_offset = img_handle.id;
    img_node.text_utf8_length = img_handle.generation;
    img_node.next_sibling_index = 4;

    // Child 4: overlay portal anchored to child 1
    let mut overlay_node = make_node(
        ELEMENT_KIND_CONTAINER,
        Style {
            width: px(90.0),
            height: px(32.0),
            flags: STYLE_FLAG_OVERLAY_PORTAL,
            overlay_placement: PLACEMENT_BOTTOM_START,
            overlay_offset_px: 4,
            ..base_style()
        },
    );
    overlay_node.overlay_anchor_index = 1;

    let mut nodes = [root, text_node, rich_node, img_node, overlay_node];
    let ext_indices = [0_u16, 0, 1, 0, 0];
    let node_exts = [NodeExt {
        rich_span_start: 0,
        rich_span_count: 1,
        ..NodeExt::default()
    }];
    let spans = [RichTextSpan {
        byte_start: 0,
        byte_length: 5,
        font_size: 18.0,
        letter_spacing_px: f32::NAN,
        font_weight: 700,
        color: ColorToken {
            palette_index: LITERAL_PALETTE_SENTINEL,
            reserved: 0,
            literal_rgba8: 0x3366_CCFF,
        },
        ..RichTextSpan::default()
    }];
    let layout_exts = [
        NodeLayoutExt {
            flags: NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS | NODE_LAYOUT_FLAG_DIRECTION_RTL,
            border_top_px16: 16,
            border_right_px16: 32,
            border_bottom_px16: 16,
            border_left_px16: 16,
        },
        NodeLayoutExt::default(),
        NodeLayoutExt::default(),
        NodeLayoutExt::default(),
        NodeLayoutExt::default(),
    ];

    let run_pair = |nodes_slice: &[ElementNode],
                        dpi: f32,
                        zoom: f32,
                        flags: u32,
                        ctx_ref: &mut RaviaContext,
                        state_ref: &mut LayoutState,
                        ref_atlas_ref: &mut GlyphAtlas,
                        fake_img_ref: &MapImageMetrics| {
        let mut boxes_real = vec![LayoutBox::default(); nodes_slice.len()];
        let mut boxes_fake = vec![LayoutBox::default(); nodes_slice.len()];

        {
            let mut pkt_r = packet_for(nodes_slice, &mut boxes_real, utf8, dpi, zoom, flags);
            pkt_r.node_ext_indices = &ext_indices[..nodes_slice.len()];
            pkt_r.node_exts = &node_exts;
            pkt_r.rich_text_spans = &spans;
            pkt_r.node_layout_exts = &layout_exts[..nodes_slice.len()];
            ctx_ref.compute_layout(&mut pkt_r).expect("real solve");
        }
        {
            let mut pkt_f = packet_for(nodes_slice, &mut boxes_fake, utf8, dpi, zoom, flags);
            pkt_f.node_ext_indices = &ext_indices[..nodes_slice.len()];
            pkt_f.node_exts = &node_exts;
            pkt_f.rich_text_spans = &spans;
            pkt_f.node_layout_exts = &layout_exts[..nodes_slice.len()];
            let mut rec = AtlasProxyTextMetrics {
                atlas: ref_atlas_ref,
            };
            state_ref
                .solve(&mut pkt_f, &mut rec, fake_img_ref)
                .expect("standalone solve");
        }

        assert_eq!(boxes_real, boxes_fake);
        assert_eq!(ctx_ref.layout_solve_count(), state_ref.layout_solve_count());
        boxes_real
    };

    // 1. RTL + Grid + RichText + Overlay + Image + Fractional DPI (1.5x) + Zoom (1.25x)
    let boxes_1 = run_pair(
        &nodes,
        1.5,
        1.25,
        FRAME_FLAG_DEFAULT_RTL,
        &mut ctx,
        &mut standalone,
        &mut ref_atlas,
        &fake_images,
    );
    assert_eq!(ctx.layout_solve_count(), 1);
    // Concrete golden layout-box assertions so a solver regression fails directly rather than shifting both sides:
    // Root is 420x260 at origin; padding=(6,8,6,8) + per-side borders=(1,2,1,1) -> inner_x in [9..410] (width 401),
    // inner_y in [7..253] (height 246). In 2-column RTL grid (gap_col=12 -> col_w=(401-12)/2=194.5; gap_row=8 across
    // 3 implicit auto rows with base heights 26, 31, and aspect-scaled 40 -> 133px free space distributed equally
    // (+44.333px/row) -> row tracks 70.333, 75.333, 84.333):
    // - Child 1 (plain text, row 1 col 0 reflected in RTL) sits in the right column (x=215.5, y=7.0, w=194.5, h=26.0).
    // - Child 2 (rich text, GridColSpan=2 full-row span) sits on row 2 at x=9.0, y=85.333, w=401.0, h=31.0.
    // - Child 3 (80px image, row 3 col 0 reflected in RTL) sits on row 3 at x=330.0, y=168.667, w=80.0, h=4.0.
    // - Child 4 (90x32 overlay anchored BottomStart to Child 1 in RTL) aligns its right edge to Child 1's right edge
    //   (x=320.0, y=37.0, w=90.0, h=32.0).
    assert!((boxes_1[0].x - 0.0).abs() < 0.01 && (boxes_1[0].y - 0.0).abs() < 0.01);
    assert!((boxes_1[0].width - 420.0).abs() < 0.01 && (boxes_1[0].height - 260.0).abs() < 0.01);
    assert!(
        (boxes_1[1].x - 215.5).abs() < 0.1 && (boxes_1[1].y - 7.0).abs() < 0.1,
        "expected RTL col 0 at (215.5, 7.0), got {:?}",
        boxes_1[1]
    );
    assert!(
        (boxes_1[1].width - 194.5).abs() < 0.1 && (boxes_1[1].height - 26.0).abs() < 0.5,
        "expected Child 1 size (194.5, ~26.0), got {:?}",
        boxes_1[1]
    );
    assert!(
        (boxes_1[2].x - 9.0).abs() < 0.1 && (boxes_1[2].y - 85.333).abs() < 0.5,
        "expected full-span rich text at (9.0, ~85.333), got {:?}",
        boxes_1[2]
    );
    assert!(
        (boxes_1[2].width - 401.0).abs() < 0.1 && (boxes_1[2].height - 31.0).abs() < 0.5,
        "expected full-span size (401.0, ~31.0), got {:?}",
        boxes_1[2]
    );
    assert!(
        (boxes_1[3].x - 330.0).abs() < 0.1 && (boxes_1[3].y - 168.667).abs() < 0.5,
        "expected RTL row 3 image at (330.0, ~168.667), got {:?}",
        boxes_1[3]
    );
    assert!(
        (boxes_1[3].width - 80.0).abs() < 0.01 && (boxes_1[3].height - 4.0).abs() < 0.01,
        "expected intrinsic 8x4 image in grid auto row to have size (80.0, 4.0), got {:?}",
        boxes_1[3]
    );
    let anchor_right = boxes_1[1].x + boxes_1[1].width;
    let overlay_right = boxes_1[4].x + boxes_1[4].width;
    assert!(
        (overlay_right - anchor_right).abs() < 0.1 && (boxes_1[4].x - 320.0).abs() < 0.1,
        "expected RTL BottomStart overlay right edge {anchor_right} (x=320.0), got {overlay_right} ({:?})",
        boxes_1[4]
    );
    assert!(
        (boxes_1[4].y - (boxes_1[1].y + boxes_1[1].height + 4.0)).abs() < 0.1,
        "expected overlay 4px below anchor, got {:?}",
        boxes_1[4]
    );
    assert!((boxes_1[4].width - 90.0).abs() < 0.01 && (boxes_1[4].height - 32.0).abs() < 0.01);

    // 2. Visual-only cache reuse: change background color -> 0 relayouts on both!
    nodes[0].style.background.literal_rgba8 = 0xAABB_CCFF;
    let boxes_2 = run_pair(
        &nodes,
        1.5,
        1.25,
        FRAME_FLAG_DEFAULT_RTL,
        &mut ctx,
        &mut standalone,
        &mut ref_atlas,
        &fake_images,
    );
    assert_eq!(boxes_2, boxes_1);
    assert_eq!(ctx.layout_solve_count(), 1);

    // 3. Stale image handle invalidation: release in both stores -> height drops to 0 and solve increments.
    ctx.image_store_mut().release(img_handle);
    fake_images.remove(img_handle.id);
    let boxes_3 = run_pair(
        &nodes,
        1.5,
        1.25,
        FRAME_FLAG_DEFAULT_RTL,
        &mut ctx,
        &mut standalone,
        &mut ref_atlas,
        &fake_images,
    );
    assert_eq!(ctx.layout_solve_count(), 2);
    assert!((boxes_3[3].height - 0.0).abs() < 0.01);

    // 4. Zoom change (1.25 -> 1.75) invalidates both caches identically.
    let _boxes_4 = run_pair(
        &nodes,
        1.5,
        1.75,
        FRAME_FLAG_DEFAULT_RTL,
        &mut ctx,
        &mut standalone,
        &mut ref_atlas,
        &fake_images,
    );
    assert_eq!(ctx.layout_solve_count(), 3);

    // 5. Empty frame invalidates cache cleanly in both.
    let mut empty_real: [LayoutBox; 0] = [];
    let mut empty_fake: [LayoutBox; 0] = [];
    let mut empty_pkt_real = packet_for(&[], &mut empty_real, &[], 1.5, 1.75, 0);
    empty_pkt_real.root_node_index = NONE_INDEX;
    let mut empty_pkt_fake = packet_for(&[], &mut empty_fake, &[], 1.5, 1.75, 0);
    empty_pkt_fake.root_node_index = NONE_INDEX;
    ctx.compute_layout(&mut empty_pkt_real).expect("empty real");
    {
        let mut rec = AtlasProxyTextMetrics {
            atlas: &mut ref_atlas,
        };
        standalone
            .solve(&mut empty_pkt_fake, &mut rec, &fake_images)
            .expect("empty fake");
    }
    assert_eq!(ctx.layout_solve_count(), 3);
    assert_eq!(standalone.layout_solve_count(), 3);

    // 6. Failed-solve invalidation on both: first repopulate cache, then trigger invalid root.
    let _ = run_pair(
        &nodes,
        1.5,
        1.75,
        FRAME_FLAG_DEFAULT_RTL,
        &mut ctx,
        &mut standalone,
        &mut ref_atlas,
        &fake_images,
    );
    assert_eq!(ctx.layout_solve_count(), 4);
    let mut bad_boxes_r = [LayoutBox::default(); 5];
    let mut bad_boxes_f = [LayoutBox::default(); 5];
    let mut bad_r = packet_for(&nodes, &mut bad_boxes_r, utf8, 1.5, 1.75, 0);
    bad_r.root_node_index = 42;
    let mut bad_f = packet_for(&nodes, &mut bad_boxes_f, utf8, 1.5, 1.75, 0);
    bad_f.root_node_index = 42;
    assert_eq!(ctx.compute_layout(&mut bad_r), Err(RaviaStatus::InvalidPacket));
    {
        let mut rec = AtlasProxyTextMetrics {
            atlas: &mut ref_atlas,
        };
        assert_eq!(
            standalone.solve(&mut bad_f, &mut rec, &fake_images),
            Err(RaviaStatus::InvalidPacket)
        );
    }

    // Subsequent valid solve MUST re-solve (solve_count 4 -> 5) and show zero scratch growth after warmup.
    let _ = run_pair(
        &nodes,
        1.5,
        1.75,
        FRAME_FLAG_DEFAULT_RTL,
        &mut ctx,
        &mut standalone,
        &mut ref_atlas,
        &fake_images,
    );
    assert_eq!(ctx.layout_solve_count(), 5);
    let caps_ctx = ctx.layout_scratch_capacities();
    let caps_standalone = standalone.scratch_capacities();

    for step in 1..=8_u32 {
        nodes[4].style.width = px(90.0 + (step as f32));
        let _ = run_pair(
            &nodes,
            1.5,
            1.75,
            FRAME_FLAG_DEFAULT_RTL,
            &mut ctx,
            &mut standalone,
            &mut ref_atlas,
            &fake_images,
        );
        assert_eq!(ctx.layout_scratch_capacities(), caps_ctx);
        assert_eq!(standalone.scratch_capacities(), caps_standalone);
    }
    assert_eq!(ctx.layout_solve_count(), 13);
}
