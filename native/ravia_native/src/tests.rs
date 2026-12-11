use super::*;
use crate::abi::{
    ColorToken, Corners, Dimension, DimensionUnit, Edges, ElementNode, LayoutBox, Style,
    LITERAL_PALETTE_SENTINEL, NONE_INDEX,
};
use crate::atlas::{GlyphAtlas, TextShapeRequest};
use crate::gpu::select_present_mode;
use crate::layout::{snap_hairline, snap_rect};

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

#[test]
fn ffi_catch_traps_simulated_panic_and_returns_internal_panic() {
    let status = ffi_catch(|| -> Result<(), RaviaStatus> {
        panic!("simulated FFI internal panic");
    });
    assert_eq!(status, RaviaStatus::InternalPanic);
    assert_eq!(status as u32, 255);
}

#[test]
fn packet_validation_rejects_null_cycles_and_bad_utf8() {
    // SAFETY: Testing null pointer handling.
    assert_eq!(
        unsafe { validate_frame_packet(std::ptr::null()) }.err(),
        Some(RaviaStatus::NullPointer)
    );

    //Cycle detection (node 0 -> child 1 -> child 0)
    let mut nodes = [make_node(0, default_style()), make_node(0, default_style())];
    nodes[0].first_child_index = 1;
    nodes[0].child_count = 1;
    nodes[1].first_child_index = 0;
    nodes[1].child_count = 1;
    let mut boxes = [LayoutBox::default(); 2];
    let packet = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: std::ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: 2,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    // SAFETY: Stack arrays stay alive for call.
    assert_eq!(
        unsafe { validate_frame_packet(&raw const packet) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    let bad_utf8 = [0xFF_u8, 0xFE_u8];
    let mut text_node = [make_node(1, default_style())];
    text_node[0].text_utf8_offset = 0;
    text_node[0].text_utf8_length = 2;
    let mut box1 = [LayoutBox::default(); 1];
    let utf8_packet = FramePacket {
        nodes: text_node.as_ptr(),
        layout_boxes_out: box1.as_mut_ptr(),
        utf8_bytes: bad_utf8.as_ptr(),
        visual_effects: std::ptr::null(),
        node_count: 1,
        utf8_byte_count: 2,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    // SAFETY: Stack arrays stay alive for call.
    assert_eq!(
        unsafe { validate_frame_packet(&raw const utf8_packet) }.err(),
        Some(RaviaStatus::InvalidUtf8)
    );
}

#[test]
fn hidpi_global_edge_snapping_eliminates_seams_and_clamps_hairlines() {
    for scale in [1.0_f32, 1.25, 1.5, 1.75, 2.0, 2.625] {
        let a = LayoutBox {
            x: 10.3,
            y: 0.0,
            width: 33.333_332,
            height: 40.0,
            content_width: 0.0,
            content_height: 0.0,
        };
        let b = LayoutBox {
            x: a.x + a.width,
            y: 0.0,
            width: 33.333_336,
            height: 40.0,
            content_width: 0.0,
            content_height: 0.0,
        };
        let pa = snap_rect(&a, scale, false);
        let pb = snap_rect(&b, scale, false);
        assert!((pa.x + pa.width - pb.x).abs() < f32::EPSILON);
        assert!(snap_hairline(0.5, scale, false) >= 1.0);
    }
}

const fn px(v: f32) -> Dimension {
    Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: v,
    }
}

const fn pct(v: f32) -> Dimension {
    Dimension {
        unit: DimensionUnit::Percent as u32,
        value: v,
    }
}

const fn theme_tok(idx: u16) -> ColorToken {
    ColorToken {
        palette_index: idx,
        reserved: 0,
        literal_rgba8: 0,
    }
}

fn build_card_scene() -> ([ElementNode; 4], &'static [u8]) {
    let mut root_style = default_style();
    root_style.direction = 1;
    root_style.width = pct(100.0);
    root_style.height = pct(100.0);
    root_style.padding = Edges {
        top: 20.0,
        right: 20.0,
        bottom: 20.0,
        left: 20.0,
    };
    root_style.background = theme_tok(1);

    let mut card_style = default_style();
    card_style.direction = 1;
    card_style.overflow = 1;
    card_style.width = px(180.0);
    card_style.height = px(90.0);
    card_style.padding = Edges {
        top: 12.0,
        right: 12.0,
        bottom: 12.0,
        left: 12.0,
    };
    card_style.border_radius = Corners {
        top_left: 12.0,
        top_right: 12.0,
        bottom_right: 12.0,
        bottom_left: 12.0,
    };
    card_style.border_width = 2.0;
    card_style.background = theme_tok(2);
    card_style.border_color = theme_tok(4);
    card_style.shadow_offset_y = 6.0;
    card_style.shadow_blur = 10.0;
    card_style.shadow_color = theme_tok(12);

    let mut text_style = default_style();
    text_style.font_size = 18.0;
    text_style.text_color = theme_tok(6);

    let mut clipped_style = default_style();
    clipped_style.position = 1;
    clipped_style.inset = Edges {
        top: 120.0,
        right: f32::NAN,
        bottom: f32::NAN,
        left: 0.0,
    };
    clipped_style.width = px(40.0);
    clipped_style.height = px(40.0);
    clipped_style.background = ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: 0xFF00_00FF,
    };

    let text: &'static [u8] = b"Ravia M0";
    let mut nodes = [
        make_node(0, root_style),
        make_node(0, card_style),
        make_node(1, text_style),
        make_node(0, clipped_style),
    ];
    nodes[0].first_child_index = 1;
    nodes[0].child_count = 1;
    nodes[1].first_child_index = 2;
    nodes[1].child_count = 2;
    nodes[2].next_sibling_index = 3;
    nodes[2].text_utf8_offset = 0;
    nodes[2].text_utf8_length = text.len() as u32;
    (nodes, text)
}

#[test]
fn headless_single_pass_renders_shadow_border_clip_glyphs_and_swaps_theme() {
    let mut ctx_ptr: *mut RaviaContext = std::ptr::null_mut();
    // SAFETY: Valid stack pointer.
    assert_eq!(
        unsafe { ravia_context_create(&raw mut ctx_ptr) },
        RaviaStatus::Ok
    );
    assert!(!ctx_ptr.is_null());

    let mut headless_ptr: *mut RaviaHeadless = std::ptr::null_mut();
    // SAFETY: Valid stack pointer.
    assert_eq!(
        unsafe { ravia_headless_create(320, 200, &raw mut headless_ptr) },
        RaviaStatus::Ok
    );

    let (nodes, text) = build_card_scene();
    let mut boxes = [LayoutBox::default(); 4];
    let packet = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: text.as_ptr(),
        visual_effects: std::ptr::null(),
        node_count: 4,
        utf8_byte_count: text.len() as u32,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 320.0,
        logical_height: 200.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };

    let mut dark = ThemePalette::default();
    dark.colors[1] = [0.06, 0.07, 0.09, 1.0];
    dark.colors[2] = [0.12, 0.14, 0.20, 1.0];
    dark.colors[4] = [0.25, 0.35, 0.55, 1.0];
    dark.colors[6] = [0.97, 0.98, 1.00, 1.0];
    dark.colors[12] = [0.0, 0.0, 0.0, 0.6];

    let mut light = dark;
    light.colors[1] = [0.95, 0.96, 0.98, 1.0];
    light.colors[2] = [1.0, 1.0, 1.0, 1.0];
    light.colors[4] = [0.80, 0.20, 0.20, 1.0];
    light.colors[6] = [0.05, 0.08, 0.12, 1.0];
    light.colors[12] = [0.1, 0.1, 0.2, 0.25];

    let mut rgba_dark = vec![0_u8; 320 * 200 * 4];
    let mut render_stats = RaviaRenderStats::default();
    // SAFETY: Valid FFI pointers.
    let render_res = unsafe {
        ravia_headless_render_rgba8(
            headless_ptr,
            ctx_ptr,
            &raw const packet,
            &raw const dark,
            rgba_dark.as_mut_ptr(),
            rgba_dark.len() as u32,
            &raw mut render_stats,
        )
    };
    assert_eq!(render_res, RaviaStatus::Ok);
    assert_eq!(render_stats.draw_calls, 1);
    assert!(render_stats.glyph_count > 0);
    assert!((boxes[1].x - 20.0).abs() < 0.5);
    assert!((boxes[1].y - 20.0).abs() < 0.5);

    let clip_idx = (150 * 320 + 25) * 4;
    assert!(rgba_dark[clip_idx] < 40, "overflow child must be clipped");

    let mut rgba_light = vec![0_u8; 320 * 200 * 4];
    let mut swap_stats = RaviaRenderStats::default();
    // SAFETY: Valid FFI pointers.
    let swap_res = unsafe {
        ravia_headless_set_theme_and_redraw_rgba8(
            headless_ptr,
            &raw const light,
            rgba_light.as_mut_ptr(),
            rgba_light.len() as u32,
            &raw mut swap_stats,
        )
    };
    assert_eq!(swap_res, RaviaStatus::Ok);
    assert_eq!(swap_stats.draw_calls, 1);
    assert_ne!(rgba_dark, rgba_light);

    // SAFETY: Destroy owned handles.
    assert_eq!(
        unsafe { ravia_headless_destroy(headless_ptr) },
        RaviaStatus::Ok
    );
    // SAFETY: Destroy owned handles.
    assert_eq!(unsafe { ravia_context_destroy(ctx_ptr) }, RaviaStatus::Ok);
}

#[test]
fn ffi_null_and_error_guards_return_structured_statuses() {
    // SAFETY: Intentionally validating null-pointer FFI error paths.
    unsafe {
        assert_eq!(
            ravia_context_create(std::ptr::null_mut()),
            RaviaStatus::NullPointer
        );
        assert_eq!(ravia_context_destroy(std::ptr::null_mut()), RaviaStatus::Ok);
        assert_eq!(
            ravia_layout_compute(std::ptr::null_mut(), std::ptr::null()),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_create(std::ptr::null(), std::ptr::null_mut()),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_resize(std::ptr::null_mut(), 100, 100),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_set_present_mode(std::ptr::null_mut(), 1),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_set_theme(std::ptr::null_mut(), std::ptr::null()),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_render_frame(
                std::ptr::null_mut(),
                std::ptr::null_mut(),
                std::ptr::null(),
                std::ptr::null_mut(),
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_redraw_cached(std::ptr::null_mut(), std::ptr::null_mut()),
            RaviaStatus::NullPointer
        );
        assert_eq!(ravia_surface_destroy(std::ptr::null_mut()), RaviaStatus::Ok);
        assert_eq!(
            ravia_headless_create(0, 0, std::ptr::null_mut()),
            RaviaStatus::NullPointer
        );
        let mut h: *mut RaviaHeadless = std::ptr::null_mut();
        assert_eq!(
            ravia_headless_create(0, 10, &raw mut h),
            RaviaStatus::InvalidArgument
        );
        assert_eq!(
            ravia_headless_render_rgba8(
                std::ptr::null_mut(),
                std::ptr::null_mut(),
                std::ptr::null(),
                std::ptr::null(),
                std::ptr::null_mut(),
                0,
                std::ptr::null_mut(),
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_headless_set_theme_and_redraw_rgba8(
                std::ptr::null_mut(),
                std::ptr::null(),
                std::ptr::null_mut(),
                0,
                std::ptr::null_mut(),
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_headless_destroy(std::ptr::null_mut()),
            RaviaStatus::Ok
        );
    }
}

#[test]
fn layout_compute_and_atlas_font_loading_work_deterministically() {
    let mut ctx = RaviaContext::default();
    assert!(!ctx.atlas().primary_family().is_empty());

    let (nodes, text) = build_card_scene();
    let mut boxes = [LayoutBox::default(); 4];
    let packet = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: text.as_ptr(),
        visual_effects: std::ptr::null(),
        node_count: 4,
        utf8_byte_count: text.len() as u32,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 400.0,
        logical_height: 300.0,
        dpi_scale: 2.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let mut ctx_ptr: *mut RaviaContext = &raw mut ctx;
    // SAFETY: Valid stack pointers.
    assert_eq!(
        unsafe { ravia_layout_compute(ctx_ptr, &raw const packet) },
        RaviaStatus::Ok
    );
    assert!((boxes[0].width - 400.0).abs() < 0.5);
    assert!(boxes[2].width > 5.0);

    let empty = FramePacket {
        nodes: std::ptr::null(),
        layout_boxes_out: std::ptr::null_mut(),
        utf8_bytes: std::ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: 0,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: NONE_INDEX,
        logical_width: 400.0,
        logical_height: 300.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    ctx_ptr = &raw mut ctx;
    // SAFETY: Valid stack pointers.
    assert_eq!(
        unsafe { ravia_layout_compute(ctx_ptr, &raw const empty) },
        RaviaStatus::Ok
    );

    let relaxed = snap_rect(&boxes[1], 1.5, true);
    assert!(boxes[1].x.mul_add(-1.5, relaxed.x).abs() < 0.01);
    assert!((snap_hairline(1.0, 1.5, true) - 1.5).abs() < 0.01);
    assert!((snap_hairline(0.0, 2.0, false)).abs() < f32::EPSILON);
}

#[test]
fn atlas_growth_and_unicode_shaping_work_cleanly() {
    let mut atlas = GlyphAtlas::default();
    assert_eq!(atlas.width(), 512);
    assert_eq!(atlas.height(), 512);
    assert_eq!(atlas.measure_text("", 14.0, 0.0, 400, None), (0.0, 19.0));
    assert_eq!(
        atlas.measure_text("", 14.0, 22.0, 400, Some(100.0)),
        (0.0, 22.0)
    );

    let (w1, h1) = atlas.measure_text("Ravia · 120Hz", 16.0, 0.0, 600, None);
    let (w2, h2) = atlas.measure_text("Ravia · 120Hz", 16.0, 0.0, 600, None);
    assert_eq!((w1, h1), (w2, h2));
    let (wu, hu) = atlas.measure_text("Ω ≠ ∞", 16.0, 24.0, 400, Some(200.0));
    assert!(wu >= 0.0 && hu >= 24.0);

    let mut glyphs = Vec::new();
    atlas.shape_and_rasterize(
        "",
        TextShapeRequest {
            font_size: 16.0,
            line_height: 0.0,
            font_weight: 400,
            max_width_logical: 200.0,
            dpi_scale: 1.0,
            origin_px: [0.0, 0.0],
            no_wrap: false,
            ellipsis: false,
        },
        &mut glyphs,
    );
    assert!(glyphs.is_empty());

    atlas.grow_or_reset();
    assert_eq!(atlas.width(), 2048);
    assert_eq!(atlas.height(), 2048);
    assert_eq!(atlas.epoch(), 1);
    assert!(atlas.uploads().is_empty());
    atlas.grow_or_reset();
    assert_eq!(atlas.epoch(), 2);
    assert_eq!(atlas.width(), 2048);

    let mut fallback_glyphs = Vec::new();
    atlas.shape_and_rasterize_with_family(
        "Ravia · 120Hz",
        cosmic_text::Family::Name("RaviaFallback"),
        TextShapeRequest {
            font_size: 16.0,
            line_height: 0.0,
            font_weight: 400,
            max_width_logical: 300.0,
            dpi_scale: 1.0,
            origin_px: [0.0, 0.0],
            no_wrap: false,
            ellipsis: false,
        },
        &mut fallback_glyphs,
    );
    assert!(
        fallback_glyphs.len() >= 10,
        "RaviaFallback.ttf must rasterize ASCII + middle dot glyphs"
    );

    let mut gpos_glyphs = Vec::new();
    atlas.shape_and_rasterize(
        "e\u{0301} AV",
        TextShapeRequest {
            font_size: 24.0,
            line_height: 32.0,
            font_weight: 400,
            max_width_logical: 300.0,
            dpi_scale: 2.0,
            origin_px: [12.0, 8.0],
            no_wrap: false,
            ellipsis: false,
        },
        &mut gpos_glyphs,
    );
    assert!(
        gpos_glyphs.len() >= 3,
        "combining mark + kerning string must shape via LayoutGlyph::physical"
    );

    assert_eq!(
        select_present_mode(&[wgpu::PresentMode::Fifo, wgpu::PresentMode::Immediate], 1),
        wgpu::PresentMode::Immediate
    );
    assert_eq!(
        select_present_mode(&[wgpu::PresentMode::Fifo, wgpu::PresentMode::Mailbox], 1),
        wgpu::PresentMode::Mailbox
    );
    assert_eq!(
        select_present_mode(&[wgpu::PresentMode::Fifo], 0),
        wgpu::PresentMode::Fifo
    );
}

#[test]
fn variable_font_weights_and_measure_cache_nan_stay_distinct() {
    // Variable-font weight distinction (`SFNS.ttf` on macOS): shaping identical text at weight 400 vs 700
    // at identical font_size=13.0 must populate distinct GlyphAtlasKey entries rather than colliding.
    let mut weight_atlas = GlyphAtlas::new();
    let mut reg_glyphs = Vec::new();
    let mut bold_glyphs = Vec::new();
    weight_atlas.shape_and_rasterize(
        "NativeAOT",
        TextShapeRequest {
            font_size: 13.0,
            line_height: 18.0,
            font_weight: 400,
            max_width_logical: 200.0,
            dpi_scale: 2.0,
            origin_px: [0.0, 0.0],
            no_wrap: false,
            ellipsis: false,
        },
        &mut reg_glyphs,
    );
    let uploads_after_reg = weight_atlas.uploads().len();
    let reg_ink: usize = weight_atlas
        .uploads()
        .iter()
        .map(|u| u.data.iter().map(|&b| b as usize).sum::<usize>())
        .sum();
    weight_atlas.shape_and_rasterize(
        "NativeAOT",
        TextShapeRequest {
            font_size: 13.0,
            line_height: 18.0,
            font_weight: 700,
            max_width_logical: 200.0,
            dpi_scale: 2.0,
            origin_px: [0.0, 0.0],
            no_wrap: false,
            ellipsis: false,
        },
        &mut bold_glyphs,
    );
    let bold_ink: usize = weight_atlas.uploads()[uploads_after_reg..]
        .iter()
        .map(|u| u.data.iter().map(|&b| b as usize).sum::<usize>())
        .sum();
    assert!(
        uploads_after_reg > 0 && weight_atlas.uploads().len() >= uploads_after_reg * 2,
        "distinct font_weight (400 vs 700) must rasterize distinct atlas entries instead of colliding"
    );
    assert!(
        bold_ink > reg_ink,
        "weight 700 must rasterize heavier glyph coverage ({bold_ink}) than weight 400 ({reg_ink})"
    );

    // `measure_text` with `Some(NaN)` must not poison `MinContent` (`Some(0.0)`).
    let (nan_w, nan_h) = weight_atlas.measure_text("Alpha Beta", 16.0, 22.0, 400, Some(f32::NAN));
    let (_min_w, min_h) = weight_atlas.measure_text("Alpha Beta", 16.0, 22.0, 400, Some(0.0));
    assert!(nan_w > 20.0 && (nan_h - 22.0).abs() < f32::EPSILON);
    assert!(
        min_h >= 44.0,
        "MinContent Some(0.0) must wrap onto >= 2 lines without NaN cache collision"
    );
}

#[test]
fn headless_instance_growth_oom_and_surface_validation() {
    let mut ctx = RaviaContext::new();
    ctx.atlas_mut().grow_or_reset();
    let mut headless = RaviaHeadless::create(160, 120).expect("headless create");

    let mut nodes = Vec::with_capacity(600);
    let mut root_style = default_style();
    root_style.direction = 0;
    root_style.flex_wrap = 1;
    root_style.justify_content = 3;
    root_style.align_items = 3;
    root_style.width = px(160.0);
    root_style.height = px(120.0);
    root_style.background = theme_tok(1);
    nodes.push(make_node(0, root_style));

    for i in 1..600_u32 {
        let mut s = default_style();
        s.direction = (i % 4) as u8;
        s.justify_content = (i % 6) as u8;
        s.align_items = (i % 4) as u8;
        s.flex_wrap = (i % 3) as u8;
        s.width = px(4.0);
        s.height = px(4.0);
        s.background = theme_tok(2);
        let mut n = make_node(0, s);
        if i < 599 {
            n.next_sibling_index = i + 1;
        }
        nodes.push(n);
    }
    nodes[0].first_child_index = 1;
    nodes[0].child_count = 599;

    let mut boxes = vec![LayoutBox::default(); nodes.len()];
    let packet = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: std::ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: nodes.len() as u32,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 160.0,
        logical_height: 120.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    // SAFETY: Valid local slices.
    let mut validated = unsafe { validate_frame_packet(&raw const packet) }.expect("valid");
    let fast_stats = headless
        .render_rgba8(&mut ctx, &mut validated, None)
        .expect("fast headless render");
    assert_eq!(fast_stats.draw_calls, 1);
    assert!(fast_stats.instance_count >= 600);

    let mut tiny_buf = [0_u8; 16];
    let oom_err = headless
        .set_theme_and_redraw_rgba8(&ThemePalette::default(), Some(&mut tiny_buf))
        .err();
    assert_eq!(oom_err, Some(RaviaStatus::OutOfMemory));

    let bad_desc = RaviaSurfaceDesc {
        native_handle_primary: std::ptr::null_mut(),
        native_handle_secondary: std::ptr::null_mut(),
        kind: 1,
        present_mode: 0,
        physical_width: 100,
        physical_height: 100,
        dpi_scale: 1.0,
        reserved: 0,
    };
    // SAFETY: Null handle rejected immediately before Metal access.
    assert_eq!(
        unsafe { RaviaSurface::create(&bad_desc) }.err(),
        Some(RaviaStatus::InvalidArgument)
    );
}

#[test]
fn headless_error_paths_do_not_mutate_theme_palette_ubo() {
    let mut ctx = RaviaContext::new();
    let mut headless = RaviaHeadless::create(32, 32).expect("headless");
    let mut root = default_style();
    root.width = px(32.0);
    root.height = px(32.0);
    root.background = theme_tok(1);
    let nodes = [make_node(0, root)];
    let mut boxes = [LayoutBox::default(); 1];
    let valid_pkt = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: std::ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: 1,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 32.0,
        logical_height: 32.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let mut blue_pal = ThemePalette::default();
    blue_pal.colors[1] = [0.0, 0.0, 1.0, 1.0];
    let mut red_pal = ThemePalette::default();
    red_pal.colors[1] = [1.0, 0.0, 0.0, 1.0];
    let mut rgba = vec![0_u8; 32 * 32 * 4];
    let mut stats = RaviaRenderStats::default();
    // SAFETY: Valid FFI arguments.
    assert_eq!(
        unsafe {
            ravia_headless_render_rgba8(
                &raw mut headless,
                &raw mut ctx,
                &raw const valid_pkt,
                &raw const blue_pal,
                rgba.as_mut_ptr(),
                rgba.len() as u32,
                &raw mut stats,
            )
        },
        RaviaStatus::Ok
    );
    assert!(rgba[2] > 240 && rgba[0] < 5);

    // Invalid packet (dpi_scale == 0) must return InvalidArgument WITHOUT overwriting blue_pal with red_pal.
    let mut bad_pkt = valid_pkt;
    bad_pkt.dpi_scale = 0.0;
    // SAFETY: Valid pointers; testing packet rejection before theme mutation.
    assert_eq!(
        unsafe {
            ravia_headless_render_rgba8(
                &raw mut headless,
                &raw mut ctx,
                &raw const bad_pkt,
                &raw const red_pal,
                rgba.as_mut_ptr(),
                rgba.len() as u32,
                &raw mut stats,
            )
        },
        RaviaStatus::InvalidArgument
    );
    // Re-rendering with `palette == null` must still produce blue, proving red_pal was never uploaded.
    assert_eq!(
        unsafe {
            ravia_headless_render_rgba8(
                &raw mut headless,
                &raw mut ctx,
                &raw const valid_pkt,
                std::ptr::null(),
                rgba.as_mut_ptr(),
                rgba.len() as u32,
                &raw mut stats,
            )
        },
        RaviaStatus::Ok
    );
    assert!(rgba[2] > 240 && rgba[0] < 5);
    assert_eq!(
        RaviaHeadless::create(9000, 9000).err(),
        Some(RaviaStatus::InvalidArgument)
    );
}

#[test]
fn packet_validation_rejects_overlapping_slices_and_unreachable_cycles() {
    let mut nodes = [make_node(0, default_style())];
    let overlap_packet = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: nodes.as_mut_ptr().cast::<LayoutBox>(),
        utf8_bytes: std::ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: 1,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    // SAFETY: Validation checks pointer disjointness before dereferencing slices.
    assert_eq!(
        unsafe { validate_frame_packet(&raw const overlap_packet) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    let mut orphan_nodes = [
        make_node(0, default_style()),
        make_node(0, default_style()),
        make_node(0, default_style()),
    ];
    orphan_nodes[1].first_child_index = 2;
    orphan_nodes[2].next_sibling_index = 1;
    let mut boxes = [LayoutBox::default(); 3];
    let orphan_packet = FramePacket {
        nodes: orphan_nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: std::ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: 3,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    // SAFETY: Valid disjoint stack slices.
    assert_eq!(
        unsafe { validate_frame_packet(&raw const orphan_packet) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    // Linear chain exceeding MAX_TREE_DEPTH (128) must be rejected before recursive layout/GPU passes.
    let mut deep_nodes = vec![make_node(0, default_style()); 130];
    for (i, node) in deep_nodes.iter_mut().enumerate().take(129_usize) {
        node.first_child_index = (i + 1) as u32;
        node.child_count = 1;
    }
    let mut deep_boxes = vec![LayoutBox::default(); 130];
    let deep_packet = FramePacket {
        nodes: deep_nodes.as_ptr(),
        layout_boxes_out: deep_boxes.as_mut_ptr(),
        utf8_bytes: std::ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: 130,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    // SAFETY: Valid disjoint slices.
    assert_eq!(
        unsafe { validate_frame_packet(&raw const deep_packet) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    // Misaligned non-FramePacket FFI pointer must return NullPointer instead of UB dereference.
    let mut aligned_slots = [std::ptr::null_mut::<RaviaContext>(); 2];
    let unaligned_out = (&raw mut aligned_slots[0]).wrapping_byte_add(1);
    // SAFETY: Testing misaligned pointer guard before dereference.
    assert_eq!(
        unsafe { ravia_context_create(unaligned_out) },
        RaviaStatus::NullPointer
    );
}

#[test]
fn text_children_child_count_mismatch_and_non_finite_floats_are_handled_safely() {
    // Text node with children must be rejected.
    let mut bad_text_parent = [make_node(1, default_style()), make_node(0, default_style())];
    bad_text_parent[0].first_child_index = 1;
    bad_text_parent[0].child_count = 1;
    let mut boxes2 = [LayoutBox::default(); 2];
    let bad_tp_pkt = FramePacket {
        nodes: bad_text_parent.as_ptr(),
        layout_boxes_out: boxes2.as_mut_ptr(),
        utf8_bytes: std::ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: 2,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    // SAFETY: Valid stack slices.
    assert_eq!(
        unsafe { validate_frame_packet(&raw const bad_tp_pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    // Container node with mismatched `child_count` must be rejected.
    let mut mismatch_nodes = [make_node(0, default_style()), make_node(0, default_style())];
    mismatch_nodes[0].first_child_index = 1;
    mismatch_nodes[0].child_count = 2;
    let mismatch_pkt = FramePacket {
        nodes: mismatch_nodes.as_ptr(),
        layout_boxes_out: boxes2.as_mut_ptr(),
        utf8_bytes: std::ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: 2,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    // SAFETY: Valid stack slices.
    assert_eq!(
        unsafe { validate_frame_packet(&raw const mismatch_pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    // Non-finite Style floats (`NaN` / `Infinity` on font_size, line_height, border_width) must sanitize without panicking.
    let mut ctx = RaviaContext::new();
    let mut nan_style = default_style();
    nan_style.font_size = f32::NAN;
    nan_style.line_height = f32::INFINITY;
    nan_style.border_width = f32::NAN;
    assert!((snap_hairline(f32::NAN, 2.0, false)).abs() < f32::EPSILON);
    let txt = b"NaN Safe";
    let mut nan_node = [make_node(1, nan_style)];
    nan_node[0].text_utf8_length = txt.len() as u32;
    let mut nan_box = [LayoutBox::default(); 1];
    let nan_pkt = FramePacket {
        nodes: nan_node.as_ptr(),
        layout_boxes_out: nan_box.as_mut_ptr(),
        utf8_bytes: txt.as_ptr(),
        visual_effects: std::ptr::null(),
        node_count: 1,
        utf8_byte_count: txt.len() as u32,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 2.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    // SAFETY: Valid stack slices.
    assert_eq!(
        unsafe { ravia_layout_compute(&raw mut ctx, &raw const nan_pkt) },
        RaviaStatus::Ok
    );
}

#[test]
fn multi_renderer_sync_and_midframe_atlas_growth_preserve_glyph_pixels() {
    let mut ctx = RaviaContext::new();
    let mut renderer_a = RaviaHeadless::create(240, 120).expect("renderer A");
    let mut renderer_b = RaviaHeadless::create(240, 120).expect("renderer B");

    let mut root_style = default_style();
    root_style.direction = 1;
    root_style.width = px(240.0);
    root_style.height = px(120.0);
    root_style.padding = Edges {
        top: 8.0,
        right: 8.0,
        bottom: 8.0,
        left: 8.0,
    };
    root_style.background = ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: 0x0000_00FF,
    };

    let mut t1_style = default_style();
    t1_style.font_size = 20.0;
    t1_style.text_color = ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: 0xFFFF_FFFF,
    };
    let mut t2_style = t1_style;
    t2_style.font_size = 48.0;

    let text = b"HELLO!WORLD";
    let mut nodes = [
        make_node(0, root_style),
        make_node(1, t1_style),
        make_node(1, t2_style),
    ];
    nodes[0].first_child_index = 1;
    nodes[0].child_count = 2;
    nodes[1].next_sibling_index = 2;
    nodes[1].text_utf8_offset = 0;
    nodes[1].text_utf8_length = 6;
    nodes[2].text_utf8_offset = 6;
    nodes[2].text_utf8_length = 5;

    let mut boxes = [LayoutBox::default(); 3];
    let packet = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: text.as_ptr(),
        visual_effects: std::ptr::null(),
        node_count: 3,
        utf8_byte_count: text.len() as u32,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 240.0,
        logical_height: 120.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };

    let mut rgba_a = vec![0_u8; 240 * 120 * 4];
    let mut rgba_b = vec![0_u8; 240 * 120 * 4];
    // SAFETY: Valid disjoint stack slices.
    let mut v_a = unsafe { validate_frame_packet(&raw const packet) }.expect("valid A");
    let _ = renderer_a
        .render_rgba8(&mut ctx, &mut v_a, Some(&mut rgba_a))
        .expect("render A");
    // SAFETY: Valid disjoint stack slices.
    let mut v_b = unsafe { validate_frame_packet(&raw const packet) }.expect("valid B");
    let _ = renderer_b
        .render_rgba8(&mut ctx, &mut v_b, Some(&mut rgba_b))
        .expect("render B");

    let count_lit = |buf: &[u8], y0: usize, y1: usize| -> usize {
        let mut lit = 0_usize;
        for y in y0..y1 {
            for x in 0..240_usize {
                if buf[(y * 240 + x) * 4] > 120 {
                    lit += 1;
                }
            }
        }
        lit
    };
    assert!(
        count_lit(&rgba_a, 0, 45) > 20,
        "renderer A must draw glyphs"
    );
    assert_eq!(
        count_lit(&rgba_a, 0, 120),
        count_lit(&rgba_b, 0, 120),
        "renderer B sharing context must sync identical glyph atlas"
    );

    let mut tight_ctx = RaviaContext::new();
    for _ in 0..7 {
        assert!(tight_ctx.atlas_mut().reserve_test_space(512, 64));
    }
    assert!(tight_ctx.atlas_mut().reserve_test_space(460, 64));
    let mut renderer_grow = RaviaHeadless::create(240, 120).expect("renderer grow");
    let mut rgba_grow = vec![0_u8; 240 * 120 * 4];
    // SAFETY: Valid disjoint stack slices.
    let mut v_g = unsafe { validate_frame_packet(&raw const packet) }.expect("valid grow");
    let _ = renderer_grow
        .render_rgba8(&mut tight_ctx, &mut v_g, Some(&mut rgba_grow))
        .expect("render grow");
    assert!(tight_ctx.atlas().epoch() >= 1);
    assert!(count_lit(&rgba_grow, 0, 40) > 20);
}

#[cfg(target_os = "macos")]
fn with_autoreleased_cametallayer<F: FnOnce(*mut std::ffi::c_void)>(f: F) {
    use std::ffi::{c_char, c_void};

    #[link(name = "QuartzCore", kind = "framework")]
    #[link(name = "objc")]
    extern "C" {
        fn objc_autoreleasePoolPush() -> *mut c_void;
        fn objc_autoreleasePoolPop(pool: *mut c_void);
        fn objc_getClass(name: *const c_char) -> *mut c_void;
        fn sel_registerName(name: *const c_char) -> *mut c_void;
        fn objc_msgSend(receiver: *mut c_void, sel: *mut c_void) -> *mut c_void;
    }

    // SAFETY: Standard Objective-C runtime calls creating an autoreleased offscreen `CAMetalLayer`.
    unsafe {
        let pool = objc_autoreleasePoolPush();
        let cls = objc_getClass(c"CAMetalLayer".as_ptr());
        assert!(!cls.is_null());
        let layer = objc_msgSend(cls, sel_registerName(c"layer".as_ptr()));
        assert!(!layer.is_null());
        f(layer);
        objc_autoreleasePoolPop(pool);
    }
}

#[cfg(target_os = "macos")]
#[test]
#[allow(clippy::too_many_lines)]
fn macos_cametallayer_surface_ffi_lifecycle_renders_resizes_and_swaps_theme() {
    with_autoreleased_cametallayer(|layer| {
        let mut bad_surface: *mut RaviaSurface = std::ptr::null_mut();
        let bad_desc = RaviaSurfaceDesc {
            native_handle_primary: layer,
            native_handle_secondary: std::ptr::null_mut(),
            kind: 99,
            present_mode: 0,
            physical_width: 160,
            physical_height: 120,
            dpi_scale: 1.0,
            reserved: 0,
        };
        // SAFETY: Valid pointers; unsupported surface kind rejected cleanly.
        assert_eq!(
            unsafe { ravia_surface_create(&raw const bad_desc, &raw mut bad_surface) },
            RaviaStatus::InvalidArgument
        );

        let desc = RaviaSurfaceDesc {
            native_handle_primary: layer,
            native_handle_secondary: std::ptr::null_mut(),
            kind: 1,
            present_mode: 0,
            physical_width: 160,
            physical_height: 120,
            dpi_scale: 1.0,
            reserved: 0,
        };
        let mut surface_ptr: *mut RaviaSurface = std::ptr::null_mut();
        let mut ctx_ptr: *mut RaviaContext = std::ptr::null_mut();
        // SAFETY: `layer` stays alive inside `with_autoreleased_cametallayer` past `ravia_surface_destroy`.
        unsafe {
            assert_eq!(
                ravia_surface_create(&raw const desc, &raw mut surface_ptr),
                RaviaStatus::Ok
            );
            assert_eq!(ravia_context_create(&raw mut ctx_ptr), RaviaStatus::Ok);
        }

        let (nodes, text) = build_card_scene();
        let mut boxes = [LayoutBox::default(); 4];
        let packet = FramePacket {
            nodes: nodes.as_ptr(),
            layout_boxes_out: boxes.as_mut_ptr(),
            utf8_bytes: text.as_ptr(),
            visual_effects: std::ptr::null(),
            node_count: 4,
            utf8_byte_count: text.len() as u32,
            visual_effect_count: 0,
            root_node_index: 0,
            logical_width: 160.0,
            logical_height: 120.0,
            dpi_scale: 1.0,
            frame_flags: 0,
            ..FramePacket::empty()
        };
        let mut palette = ThemePalette::default();
        palette.colors[1] = [0.1, 0.12, 0.16, 1.0];
        palette.colors[2] = [0.2, 0.25, 0.35, 1.0];
        palette.colors[6] = [0.95, 0.96, 0.98, 1.0];

        // SAFETY: Live handles and valid stack structures.
        unsafe {
            let mut cap_w = 0_u32;
            let mut cap_h = 0_u32;
            assert_eq!(
                ravia_surface_capture_rgba8(
                    surface_ptr,
                    std::ptr::null_mut(),
                    0,
                    &raw mut cap_w,
                    &raw mut cap_h,
                    std::ptr::null_mut(),
                ),
                RaviaStatus::Ok
            );
            assert_eq!((cap_w, cap_h), (160, 120));

            let mut pre_buf = vec![0_u8; 160 * 120 * 4];
            assert_eq!(
                ravia_surface_capture_rgba8(
                    surface_ptr,
                    pre_buf.as_mut_ptr(),
                    pre_buf.len() as u32,
                    &raw mut cap_w,
                    &raw mut cap_h,
                    std::ptr::null_mut(),
                ),
                RaviaStatus::CacheInvalidated
            );

            assert_eq!(
                ravia_surface_set_theme(surface_ptr, &raw const palette),
                RaviaStatus::Ok
            );
            let mut stats = RaviaRenderStats::default();
            assert_eq!(
                ravia_surface_render_frame(surface_ptr, ctx_ptr, &raw const packet, &raw mut stats),
                RaviaStatus::Ok
            );
            assert_eq!(stats.draw_calls, 1);
            assert!(stats.glyph_count > 0);

            assert_eq!(
                ravia_surface_capture_rgba8(
                    surface_ptr,
                    pre_buf.as_mut_ptr(),
                    16,
                    &raw mut cap_w,
                    &raw mut cap_h,
                    std::ptr::null_mut(),
                ),
                RaviaStatus::OutOfMemory
            );
            let mut cap_stats = RaviaRenderStats::default();
            assert_eq!(
                ravia_surface_capture_rgba8(
                    surface_ptr,
                    pre_buf.as_mut_ptr(),
                    pre_buf.len() as u32,
                    &raw mut cap_w,
                    &raw mut cap_h,
                    &raw mut cap_stats,
                ),
                RaviaStatus::Ok
            );
            assert_eq!((cap_w, cap_h), (160, 120));
            assert_eq!(cap_stats.draw_calls, 1);
            // Corner pixel reflects palette.colors[1] = [0.10, 0.12, 0.16, 1.0] (R < G < B after BGRA->RGBA swizzle).
            assert!(pre_buf[0] < pre_buf[2] && pre_buf[3] == 255);
            assert_eq!(
                ravia_surface_resize(surface_ptr, 0, 120),
                RaviaStatus::InvalidArgument
            );
            // Regression check: resize well past the 2048px (`1024pt @ 2x` Retina) WebGL downlevel cap.
            assert_eq!(
                ravia_surface_resize(surface_ptr, 3840, 2160),
                RaviaStatus::Ok
            );
            assert_eq!(
                ravia_surface_set_present_mode(surface_ptr, 1),
                RaviaStatus::Ok
            );
            let mut cached_stats = RaviaRenderStats::default();
            assert_eq!(
                ravia_surface_redraw_cached(surface_ptr, &raw mut cached_stats),
                RaviaStatus::Ok
            );
            assert_eq!(cached_stats.draw_calls, 1);
            let mut img_stats = RaviaImageCacheStats::default();
            assert_eq!(
                ravia_surface_get_image_cache_stats(surface_ptr, &raw mut img_stats),
                RaviaStatus::Ok
            );
            assert_eq!(img_stats.atlas_allocated, 0);
            assert_eq!(
                ravia_surface_set_image_cache_budget(surface_ptr, 16 * 1024 * 1024),
                RaviaStatus::Ok
            );
            assert_eq!(
                ravia_surface_trim_image_cache(surface_ptr, ctx_ptr, 0),
                RaviaStatus::Ok
            );
            assert_eq!(
                ravia_surface_trim_image_cache(surface_ptr, ctx_ptr, 1),
                RaviaStatus::Ok
            );
            assert_eq!(
                ravia_surface_detach_context(surface_ptr, ctx_ptr),
                RaviaStatus::Ok
            );
            assert_eq!(
                ravia_surface_capture_rgba8(
                    surface_ptr,
                    pre_buf.as_mut_ptr(),
                    pre_buf.len() as u32,
                    &raw mut cap_w,
                    &raw mut cap_h,
                    std::ptr::null_mut(),
                ),
                RaviaStatus::CacheInvalidated
            );
            assert_eq!(ravia_surface_destroy(surface_ptr), RaviaStatus::Ok);
            assert_eq!(ravia_context_destroy(ctx_ptr), RaviaStatus::Ok);
        }
    });
}

#[test]
fn m2a_validation_rejects_bad_overlay_anchor_root_portal_and_overflow_enums() {
    use crate::abi::STYLE_FLAG_OVERLAY_PORTAL;

    let mut root_portal = default_style();
    root_portal.flags = STYLE_FLAG_OVERLAY_PORTAL;
    let nodes = [make_node(0, root_portal)];
    let mut boxes = [LayoutBox::default()];
    let pkt = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: std::ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: 1,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 200.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    // SAFETY: Stack pointers valid for call.
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    let mut bad_enum = default_style();
    bad_enum.overflow_y = 4;
    let nodes_bad_enum = [make_node(0, bad_enum)];
    let pkt_bad_enum = FramePacket {
        nodes: nodes_bad_enum.as_ptr(),
        ..pkt
    };
    // SAFETY: Stack pointers valid for call.
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt_bad_enum) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    let mut bad_anchor = make_node(0, default_style());
    bad_anchor.overlay_anchor_index = 0; // self-anchor rejected
    let nodes_self = [bad_anchor];
    let pkt_self = FramePacket {
        nodes: nodes_self.as_ptr(),
        ..pkt
    };
    // SAFETY: Stack pointers valid for call.
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt_self) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
}

#[test]
fn m2a_scroll_offset_translation_and_per_axis_clipping_match_layout_and_gpu() {
    let mut root_style = default_style();
    root_style.direction = 1;
    root_style.width = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 120.0,
    };
    root_style.height = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 80.0,
    };
    root_style.overflow = 1; // Clip X
    root_style.overflow_y = 3; // Scroll Y

    let mut inner_style = default_style();
    inner_style.direction = 1;
    inner_style.flex_shrink = 0.0;
    inner_style.width = Dimension {
        unit: DimensionUnit::Percent as u32,
        value: 100.0,
    };

    let mut row_style = default_style();
    row_style.height = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 60.0,
    };
    row_style.background = ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: 0x00FF_00FF,
    };

    let mut nodes = [
        make_node(0, root_style),
        make_node(0, inner_style),
        make_node(0, row_style),
        make_node(0, row_style),
    ];
    nodes[0].first_child_index = 1;
    nodes[0].child_count = 1;
    nodes[1].first_child_index = 2;
    nodes[1].child_count = 2;
    nodes[1].scroll_offset_y = 50.0;
    nodes[2].next_sibling_index = 3;

    let mut boxes = [LayoutBox::default(); 4];
    let pkt = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: std::ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: 4,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 120.0,
        logical_height: 80.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };

    let mut ctx = RaviaContext::new();
    // SAFETY: Stack buffers valid.
    let mut validated = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid packet");
    ctx.compute_layout(&mut validated).expect("layout ok");

    assert!((boxes[1].height - 120.0).abs() < 0.01);
    assert!((boxes[2].y - (-50.0)).abs() < 0.01);
    assert!((boxes[3].y - 10.0).abs() < 0.01);
}

#[test]
fn m2a_overlay_place_box_auto_flips_and_clamps() {
    use crate::overlay::{
        place_overlay_box, PLACEMENT_BOTTOM_START, PLACEMENT_LEFT_CENTER, PLACEMENT_RIGHT_CENTER,
        PLACEMENT_TOP_START, PLACEMENT_VIEWPORT_CENTER,
    };

    let bottom_anchor = LayoutBox {
        x: 20.0,
        y: 170.0,
        width: 60.0,
        height: 24.0,
        content_width: 60.0,
        content_height: 24.0,
    };
    let (fx, fy) = place_overlay_box(
        bottom_anchor,
        80.0,
        50.0,
        200.0,
        200.0,
        PLACEMENT_BOTTOM_START,
        6,
        false,
    );
    assert!((fx - 20.0).abs() < 0.01);
    assert!(
        (fy - 114.0).abs() < 0.01,
        "expected flip above anchor: {fy}"
    );

    let (_, ty) = place_overlay_box(
        LayoutBox {
            x: 10.0,
            y: 5.0,
            width: 50.0,
            height: 20.0,
            content_width: 50.0,
            content_height: 20.0,
        },
        60.0,
        40.0,
        200.0,
        200.0,
        PLACEMENT_TOP_START,
        4,
        false,
    );
    assert!((ty - 29.0).abs() < 0.01, "expected flip below anchor: {ty}");

    let (lx, _) = place_overlay_box(
        LayoutBox {
            x: 10.0,
            y: 80.0,
            width: 40.0,
            height: 20.0,
            content_width: 40.0,
            content_height: 20.0,
        },
        60.0,
        20.0,
        200.0,
        200.0,
        PLACEMENT_LEFT_CENTER,
        4,
        false,
    );
    assert!((lx - 54.0).abs() < 0.01, "expected flip right: {lx}");

    let (rx, _) = place_overlay_box(
        LayoutBox {
            x: 150.0,
            y: 80.0,
            width: 40.0,
            height: 20.0,
            content_width: 40.0,
            content_height: 20.0,
        },
        60.0,
        20.0,
        200.0,
        200.0,
        PLACEMENT_RIGHT_CENTER,
        4,
        false,
    );
    assert!((rx - 86.0).abs() < 0.01, "expected flip left: {rx}");

    let (cx, cy) = place_overlay_box(
        LayoutBox::default(),
        60.0,
        40.0,
        200.0,
        100.0,
        PLACEMENT_VIEWPORT_CENTER,
        0,
        false,
    );
    assert!((cx - 70.0).abs() < 0.01 && (cy - 30.0).abs() < 0.01);
}

#[test]
fn m2a_overlay_portal_escapes_clip_nested_and_draws_in_one_call() {
    use crate::abi::{STYLE_FLAG_OVERLAY_OCCLUDES_POINTER, STYLE_FLAG_OVERLAY_PORTAL};
    use crate::overlay::{PLACEMENT_BOTTOM_START, PLACEMENT_RIGHT_CENTER};

    // End-to-end headless GPU check: overlay inside a tiny 40x40 clipped container paints outside it in 1 draw call.
    let mut root_style = default_style();
    root_style.width = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 160.0,
    };
    root_style.height = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 120.0,
    };

    let mut clipped_box = default_style();
    clipped_box.width = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 40.0,
    };
    clipped_box.height = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 40.0,
    };
    clipped_box.overflow = 1; // Clip

    let mut popover_style = default_style();
    popover_style.width = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 60.0,
    };
    popover_style.height = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 40.0,
    };
    popover_style.flags = STYLE_FLAG_OVERLAY_PORTAL | STYLE_FLAG_OVERLAY_OCCLUDES_POINTER;
    popover_style.overlay_placement = PLACEMENT_BOTTOM_START;
    popover_style.overlay_offset_px = 10;
    popover_style.background = ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: 0xFF00_00FF,
    };

    let mut nested_tip = default_style();
    nested_tip.width = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 20.0,
    };
    nested_tip.height = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 20.0,
    };
    nested_tip.flags = STYLE_FLAG_OVERLAY_PORTAL;
    nested_tip.overlay_placement = PLACEMENT_RIGHT_CENTER;
    nested_tip.overlay_offset_px = 4;
    nested_tip.background = ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: 0x00FF_00FF,
    };

    let mut nodes = [
        make_node(0, root_style),
        make_node(0, clipped_box),
        make_node(0, popover_style),
        make_node(0, nested_tip),
    ];
    nodes[0].first_child_index = 1;
    nodes[0].child_count = 1;
    nodes[1].first_child_index = 2;
    nodes[1].child_count = 1;
    nodes[2].overlay_anchor_index = 1;
    nodes[2].first_child_index = 3;
    nodes[2].child_count = 1;
    nodes[3].overlay_anchor_index = 2;

    let mut boxes = [LayoutBox::default(); 4];
    let pkt = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: std::ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: 4,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 160.0,
        logical_height: 120.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };

    let mut ctx = RaviaContext::new();
    let mut headless = RaviaHeadless::create(160, 120).expect("headless ok");
    let mut rgba = vec![0_u8; 160 * 120 * 4];
    // SAFETY: Stack packet valid.
    let mut validated = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid packet");
    let stats = headless
        .render_rgba8(&mut ctx, &mut validated, Some(&mut rgba))
        .expect("render ok");
    assert_eq!(stats.draw_calls, 1);
    assert!((boxes[2].y - 50.0).abs() < 0.01);
    assert!((boxes[3].x - 64.0).abs() < 0.01);
    // Pixel (10, 60) is outside the 40x40 clipped box yet painted red by the escaped popover!
    let off_pop = (60 * 160 + 10) * 4;
    assert_eq!(rgba[off_pop], 255);
    assert_eq!(rgba[off_pop + 1], 0);
    // Pixel (70, 65) is painted green by the nested tooltip inside the popover!
    let off_tip = (65 * 160 + 70) * 4;
    assert_eq!(rgba[off_tip + 1], 255);
}

#[test]
fn m2a_caret_measure_and_hit_test_ffi_handles_dpi_and_multibyte_utf8() {
    let mut ctx_ptr: *mut RaviaContext = std::ptr::null_mut();
    // SAFETY: Out pointer valid.
    unsafe {
        assert_eq!(ravia_context_create(&raw mut ctx_ptr), RaviaStatus::Ok);
        let text = "Hello · 世界";
        let mut x0 = -1.0_f32;
        let mut x_mid = -1.0_f32;
        let mut x_end = -1.0_f32;
        assert_eq!(
            ravia_text_measure_caret_x(
                ctx_ptr,
                text.as_ptr(),
                text.len() as u32,
                0,
                16.0,
                22.0,
                400,
                2.0,
                &raw mut x0,
            ),
            RaviaStatus::Ok
        );
        assert!(x0.abs() < f32::EPSILON);
        assert_eq!(
            ravia_text_measure_caret_x(
                ctx_ptr,
                text.as_ptr(),
                text.len() as u32,
                6,
                16.0,
                22.0,
                400,
                2.0,
                &raw mut x_mid,
            ),
            RaviaStatus::Ok
        );
        assert_eq!(
            ravia_text_measure_caret_x(
                ctx_ptr,
                text.as_ptr(),
                text.len() as u32,
                text.len() as u32,
                16.0,
                22.0,
                400,
                2.0,
                &raw mut x_end,
            ),
            RaviaStatus::Ok
        );
        assert!(x_mid > 0.0 && x_end > x_mid);

        // Round-trip hit-test at x_mid should land cleanly on a valid UTF-8 boundary near byte 6.
        let mut hit_idx = u32::MAX;
        assert_eq!(
            ravia_text_hit_test_x(
                ctx_ptr,
                text.as_ptr(),
                text.len() as u32,
                x_mid,
                16.0,
                22.0,
                400,
                2.0,
                &raw mut hit_idx,
            ),
            RaviaStatus::Ok
        );
        assert!(text.is_char_boundary(hit_idx as usize));
        assert!((hit_idx.cast_signed() - 6).abs() <= 2);

        // Invalid UTF-8 and bad dpi_scale rejected without panicking.
        let bad_utf8 = [0xFF_u8, 0xFE_u8];
        assert_eq!(
            ravia_text_measure_caret_x(
                ctx_ptr,
                bad_utf8.as_ptr(),
                2,
                0,
                16.0,
                0.0,
                400,
                1.0,
                &raw mut x0,
            ),
            RaviaStatus::InvalidUtf8
        );
        assert_eq!(
            ravia_text_hit_test_x(
                ctx_ptr,
                text.as_ptr(),
                text.len() as u32,
                10.0,
                16.0,
                0.0,
                400,
                0.0,
                &raw mut hit_idx,
            ),
            RaviaStatus::InvalidArgument
        );
        assert_eq!(ravia_context_destroy(ctx_ptr), RaviaStatus::Ok);
    }
}

fn encode_test_png(w: u32, h: u32, color_type: png::ColorType, rgba_or_raw: &[u8]) -> Vec<u8> {
    let mut buf = Vec::new();
    {
        let mut encoder = png::Encoder::new(&mut buf, w, h);
        encoder.set_color(color_type);
        encoder.set_depth(png::BitDepth::Eight);
        let mut writer = encoder.write_header().expect("png header");
        writer.write_image_data(rgba_or_raw).expect("png data");
    }
    buf
}

fn solid_rgba(w: u32, h: u32, px: [u8; 4]) -> Vec<u8> {
    let mut out = vec![0_u8; (w as usize) * (h as usize) * 4];
    for chunk in out.chunks_exact_mut(4) {
        chunk.copy_from_slice(&px);
    }
    out
}

#[test]
fn image_decoders_parity_subsampling_and_bomb_guardrails() {
    use crate::image_decode::{
        compute_subsampled_size, decode_image, validate_image_dimensions, DECODER_MODE_AUTO,
        DECODER_MODE_PURE_RUST, MAX_IMAGE_DIMENSION,
    };

    // Subsampling math never upscales and preserves aspect ratio.
    assert_eq!(compute_subsampled_size(64, 32, 128), (64, 32));
    assert_eq!(compute_subsampled_size(512, 256, 128), (128, 64));
    assert_eq!(compute_subsampled_size(256, 512, 128), (64, 128));
    assert_eq!(
        validate_image_dimensions(0, 10),
        Err(RaviaStatus::ImageDecodeFailed)
    );
    assert_eq!(
        validate_image_dimensions(MAX_IMAGE_DIMENSION + 1, 16),
        Err(RaviaStatus::ImageTooLarge)
    );

    // Semi-transparent 320x160 RGBA PNG decoded via PureRust AND Auto (Apple CGImageSource on macOS).
    let rgba = solid_rgba(320, 160, [40, 200, 120, 180]);
    let png_bytes = encode_test_png(320, 160, png::ColorType::Rgba, &rgba);

    let rust_img = decode_image(&png_bytes, 128, DECODER_MODE_PURE_RUST).expect("pure rust png");
    assert_eq!(
        (rust_img.natural_width, rust_img.natural_height),
        (320, 160)
    );
    assert_eq!((rust_img.decoded_width, rust_img.decoded_height), (128, 64));
    assert_eq!(rust_img.rgba8.len(), 128 * 64 * 4);

    let auto_img = decode_image(&png_bytes, 128, DECODER_MODE_AUTO).expect("auto png");
    assert_eq!(
        (auto_img.natural_width, auto_img.natural_height),
        (320, 160)
    );
    assert!(auto_img.decoded_width <= 128 && auto_img.decoded_height <= 64);

    // Straight-alpha parity within +/- 3 channel rounding tolerance.
    let mid_r = rust_img.rgba8[(32 * 128 + 64) * 4..][..4].to_vec();
    let mid_a = auto_img.rgba8[((auto_img.decoded_height as usize / 2)
        * (auto_img.decoded_width as usize)
        + (auto_img.decoded_width as usize / 2))
        * 4..][..4]
        .to_vec();
    for ch in 0..4 {
        let diff = (i32::from(mid_r[ch]) - i32::from(mid_a[ch])).abs();
        assert!(
            diff <= 3,
            "channel {ch} mismatch: rust={mid_r:?} auto={mid_a:?}"
        );
    }

    // Opaque RGB, Grayscale, GrayscaleAlpha PNG variants decode cleanly.
    let rgb_png = encode_test_png(16, 16, png::ColorType::Rgb, &vec![220_u8; 16 * 16 * 3]);
    let dec_rgb = decode_image(&rgb_png, 128, DECODER_MODE_PURE_RUST).expect("rgb png");
    assert_eq!(&dec_rgb.rgba8[0..4], &[220, 220, 220, 255]);

    let gray_png = encode_test_png(8, 8, png::ColorType::Grayscale, &[99_u8; 64]);
    let dec_gray = decode_image(&gray_png, 128, DECODER_MODE_PURE_RUST).expect("gray png");
    assert_eq!(&dec_gray.rgba8[0..4], &[99, 99, 99, 255]);

    let ga_png = encode_test_png(8, 8, png::ColorType::GrayscaleAlpha, &[77, 128].repeat(64));
    let dec_ga = decode_image(&ga_png, 128, DECODER_MODE_PURE_RUST).expect("ga png");
    assert_eq!(&dec_ga.rgba8[0..4], &[77, 77, 77, 128]);

    // Corrupt header, empty input, and invalid mode fail safely without panicking.
    assert_eq!(
        decode_image(&[], 128, 0).unwrap_err(),
        RaviaStatus::ImageDecodeFailed
    );
    assert_eq!(
        decode_image(b"NOT_AN_IMAGE", 128, 1).unwrap_err(),
        RaviaStatus::ImageDecodeFailed
    );
    assert_eq!(
        decode_image(&png_bytes, 128, 99).unwrap_err(),
        RaviaStatus::InvalidArgument
    );
}

fn stage_solid_png(
    ctx_ptr: *mut RaviaContext,
    w: u32,
    h: u32,
    rgba: [u8; 4],
    max_target_px: u32,
) -> RaviaImageHandle {
    let png = encode_test_png(w, h, png::ColorType::Rgba, &solid_rgba(w, h, rgba));
    let mut decoded_ptr = std::ptr::null_mut();
    let mut info = RaviaDecodedImageInfo::default();
    let mut handle = RaviaImageHandle::NONE;
    unsafe {
        assert_eq!(
            ravia_image_decode(
                png.as_ptr(),
                png.len(),
                max_target_px,
                1,
                &raw mut decoded_ptr,
                &raw mut info,
            ),
            RaviaStatus::Ok
        );
        assert_eq!(
            ravia_image_stage(ctx_ptr, decoded_ptr, &raw mut handle),
            RaviaStatus::Ok
        );
    }
    assert!(handle.is_valid());
    handle
}

fn make_linked_node(
    kind: u8,
    first_child: u32,
    next_sib: u32,
    child_count: u32,
    style: Style,
) -> ElementNode {
    ElementNode {
        kind,
        interaction_flags: 0,
        event_slot_id: 0,
        first_child_index: first_child,
        next_sibling_index: next_sib,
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

fn px_dim(value: f32) -> Dimension {
    Dimension {
        unit: DimensionUnit::Pixels as u32,
        value,
    }
}

fn make_image_node(handle: RaviaImageHandle, next_sibling_index: u32, style: Style) -> ElementNode {
    let mut node = make_linked_node(
        crate::abi::ELEMENT_KIND_IMAGE,
        NONE_INDEX,
        next_sibling_index,
        0,
        style,
    );
    node.text_utf8_offset = handle.id;
    node.text_utf8_length = handle.generation;
    node
}

unsafe fn render_headless_nodes(
    headless_ptr: *mut RaviaHeadless,
    ctx_ptr: *mut RaviaContext,
    nodes: &[ElementNode],
    width: u32,
    height: u32,
    pixels: &mut [u8],
) -> RaviaRenderStats {
    let mut layout_out = vec![LayoutBox::default(); nodes.len()];
    let packet = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: layout_out.as_mut_ptr(),
        utf8_bytes: std::ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: nodes.len() as u32,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: width as f32,
        logical_height: height as f32,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let palette = ThemePalette::default();
    let mut render_stats = RaviaRenderStats::default();
    assert_eq!(
        unsafe {
            ravia_headless_render_rgba8(
                headless_ptr,
                ctx_ptr,
                &raw const packet,
                &raw const palette,
                pixels.as_mut_ptr(),
                pixels.len() as u32,
                &raw mut render_stats,
            )
        },
        RaviaStatus::Ok
    );
    render_stats
}

#[test]
fn headless_image_atlas_single_draw_call_and_borders() {
    use crate::abi::{
        IMAGE_FIT_CONTAIN, IMAGE_FIT_COVER, IMAGE_FIT_NONE, STYLE_FLAG_IMAGE_FIT_SHIFT,
    };

    let mut ctx_ptr = std::ptr::null_mut();
    let mut headless_ptr = std::ptr::null_mut();
    unsafe {
        assert_eq!(ravia_context_create(&raw mut ctx_ptr), RaviaStatus::Ok);
        assert_eq!(
            ravia_headless_create(320, 240, &raw mut headless_ptr),
            RaviaStatus::Ok
        );

        let mut stats = RaviaImageCacheStats::default();
        assert_eq!(
            ravia_headless_get_image_cache_stats(headless_ptr, &raw mut stats),
            RaviaStatus::Ok
        );
        assert_eq!((stats.atlas_allocated, stats.resident_bytes), (0, 0));

        let mut root_style = default_style();
        root_style.flex_wrap = 1;
        root_style.width = px_dim(320.0);
        root_style.height = px_dim(240.0);
        root_style.background = ColorToken {
            palette_index: LITERAL_PALETTE_SENTINEL,
            reserved: 0,
            literal_rgba8: 0x10_10_10_FF,
        };
        let mut nodes = vec![make_linked_node(0, 1, NONE_INDEX, 12, root_style)];

        for i in 0_u8..12 {
            let color = [20 + i * 18, 220 - i * 12, 80 + i * 10, 255];
            let handle = stage_solid_png(ctx_ptr, 32, 32, color, 128);
            let mut st = default_style();
            st.width = px_dim(48.0);
            st.height = px_dim(48.0);
            st.border_radius = Corners {
                top_left: 24.0,
                top_right: 24.0,
                bottom_right: 24.0,
                bottom_left: 24.0,
            };
            st.border_width = 2.0;
            st.border_color = ColorToken {
                palette_index: LITERAL_PALETTE_SENTINEL,
                reserved: 0,
                literal_rgba8: 0xFF_FF_FF_FF,
            };
            let fit = match i % 4 {
                1 => IMAGE_FIT_COVER,
                2 => IMAGE_FIT_CONTAIN,
                3 => IMAGE_FIT_NONE,
                _ => 0,
            };
            st.flags = u32::from(fit) << STYLE_FLAG_IMAGE_FIT_SHIFT;
            let next = if i < 11 { u32::from(i) + 2 } else { NONE_INDEX };
            nodes.push(make_image_node(handle, next, st));
        }

        let mut pixels = vec![0_u8; 320 * 240 * 4];
        let render_stats =
            render_headless_nodes(headless_ptr, ctx_ptr, &nodes, 320, 240, &mut pixels);
        assert_eq!(render_stats.draw_calls, 1);

        let center_px = &pixels[(24 * 320 + 24) * 4..][..4];
        assert!(
            center_px[1] > 180 && center_px[0] < 60,
            "tile center={center_px:?}"
        );
        let corner_px = &pixels[(320 + 1) * 4..][..4];
        assert!(
            corner_px[0] < 40 && corner_px[1] < 40,
            "rounded corner={corner_px:?}"
        );
        let border_px = &pixels[(320 + 24) * 4..][..4];
        assert!(
            border_px[0] > 200 && border_px[1] > 200 && border_px[2] > 200,
            "border={border_px:?}"
        );

        assert_eq!(
            ravia_headless_get_image_cache_stats(headless_ptr, &raw mut stats),
            RaviaStatus::Ok
        );
        assert_eq!(
            (
                stats.atlas_allocated,
                stats.atlas_image_count,
                stats.standalone_image_count
            ),
            (1, 12, 0)
        );
        assert_eq!(ravia_headless_destroy(headless_ptr), RaviaStatus::Ok);
        assert_eq!(ravia_context_destroy(ctx_ptr), RaviaStatus::Ok);
    }
}

#[test]
fn headless_standalone_hero_popover_z_order_lru_and_trim() {
    use crate::abi::{IMAGE_FIT_COVER, STYLE_FLAG_IMAGE_FIT_SHIFT, STYLE_FLAG_OVERLAY_PORTAL};

    let mut ctx_ptr = std::ptr::null_mut();
    let mut headless_ptr = std::ptr::null_mut();
    unsafe {
        assert_eq!(ravia_context_create(&raw mut ctx_ptr), RaviaStatus::Ok);
        assert_eq!(
            ravia_headless_create(320, 240, &raw mut headless_ptr),
            RaviaStatus::Ok
        );

        let mut root_style = default_style();
        root_style.width = px_dim(320.0);
        root_style.height = px_dim(240.0);

        let tile1 = stage_solid_png(ctx_ptr, 32, 32, [40, 200, 80, 255], 128);
        let tile2 = stage_solid_png(ctx_ptr, 32, 32, [200, 80, 40, 255], 128);
        let mut t_st = default_style();
        t_st.width = px_dim(32.0);
        t_st.height = px_dim(32.0);
        let f1_nodes = [
            make_linked_node(0, 1, NONE_INDEX, 2, root_style),
            make_image_node(tile1, 2, t_st),
            make_image_node(tile2, NONE_INDEX, t_st),
        ];
        let mut pixels = vec![0_u8; 320 * 240 * 4];
        let _ = render_headless_nodes(headless_ptr, ctx_ptr, &f1_nodes, 320, 240, &mut pixels);

        let hero_handle = stage_solid_png(ctx_ptr, 300, 300, [0, 80, 240, 255], 512);
        let mut hero_st = root_style;
        hero_st.flags = u32::from(IMAGE_FIT_COVER) << STYLE_FLAG_IMAGE_FIT_SHIFT;
        let mut pop_st = default_style();
        pop_st.width = px_dim(100.0);
        pop_st.height = px_dim(80.0);
        pop_st.flags = STYLE_FLAG_OVERLAY_PORTAL;
        pop_st.overlay_placement = 9;
        pop_st.background = ColorToken {
            palette_index: LITERAL_PALETTE_SENTINEL,
            reserved: 0,
            literal_rgba8: 0xF0_20_20_FF,
        };
        let f2_nodes = [
            make_linked_node(0, 1, NONE_INDEX, 2, root_style),
            make_image_node(hero_handle, 2, hero_st),
            make_linked_node(0, NONE_INDEX, NONE_INDEX, 0, pop_st),
        ];
        let _ = render_headless_nodes(headless_ptr, ctx_ptr, &f2_nodes, 320, 240, &mut pixels);
        assert!(pixels[(20 * 320 + 20) * 4 + 2] > 200);
        assert!(pixels[(120 * 320 + 160) * 4] > 200);

        assert_eq!(
            ravia_headless_trim_image_cache(headless_ptr, ctx_ptr, 0),
            RaviaStatus::Ok
        );
        let mut stats = RaviaImageCacheStats::default();
        assert_eq!(
            ravia_headless_get_image_cache_stats(headless_ptr, &raw mut stats),
            RaviaStatus::Ok
        );
        assert_eq!(
            (
                stats.atlas_allocated,
                stats.atlas_image_count,
                stats.standalone_image_count
            ),
            (0, 0, 1)
        );

        let mut evicted = [RaviaImageHandle::NONE; 8];
        let mut evicted_count = 0_u32;
        assert_eq!(
            ravia_context_drain_evicted_images(
                ctx_ptr,
                evicted.as_mut_ptr(),
                8,
                &raw mut evicted_count
            ),
            RaviaStatus::Ok
        );
        assert_eq!(evicted_count, 2);

        assert_eq!(
            ravia_headless_trim_image_cache(headless_ptr, ctx_ptr, 1),
            RaviaStatus::Ok
        );
        assert_eq!(
            ravia_headless_get_image_cache_stats(headless_ptr, &raw mut stats),
            RaviaStatus::Ok
        );
        assert_eq!((stats.resident_bytes, stats.standalone_image_count), (0, 0));
        let palette = ThemePalette::default();
        let mut render_stats = RaviaRenderStats::default();
        assert_eq!(
            ravia_headless_set_theme_and_redraw_rgba8(
                headless_ptr,
                &raw const palette,
                pixels.as_mut_ptr(),
                pixels.len() as u32,
                &raw mut render_stats
            ),
            RaviaStatus::CacheInvalidated
        );

        assert_eq!(ravia_headless_destroy(headless_ptr), RaviaStatus::Ok);
        assert_eq!(ravia_context_destroy(ctx_ptr), RaviaStatus::Ok);
    }
}

#[test]
fn image_intrinsic_aspect_ratio_layout_and_ffi_safety() {
    let mut ctx_ptr = std::ptr::null_mut();
    unsafe {
        assert_eq!(ravia_context_create(&raw mut ctx_ptr), RaviaStatus::Ok);

        let png = encode_test_png(
            200,
            100,
            png::ColorType::Rgba,
            &solid_rgba(200, 100, [10, 20, 30, 255]),
        );
        let mut dec = std::ptr::null_mut();
        assert_eq!(
            ravia_image_decode(
                png.as_ptr(),
                png.len(),
                256,
                1,
                &raw mut dec,
                std::ptr::null_mut()
            ),
            RaviaStatus::Ok
        );
        let mut dec2 = std::ptr::null_mut();
        assert_eq!(
            ravia_image_decode(
                png.as_ptr(),
                png.len(),
                256,
                1,
                &raw mut dec2,
                std::ptr::null_mut()
            ),
            RaviaStatus::Ok
        );
        assert_eq!(ravia_decoded_image_free(dec2), RaviaStatus::Ok);
        assert_eq!(
            ravia_decoded_image_free(std::ptr::null_mut()),
            RaviaStatus::Ok
        );

        let mut handle = RaviaImageHandle::NONE;
        assert_eq!(
            ravia_image_stage(ctx_ptr, dec, &raw mut handle),
            RaviaStatus::Ok
        );

        let mut root_st = default_style();
        root_st.direction = 1;
        root_st.align_items = 1;
        root_st.width = px_dim(400.0);
        root_st.height = px_dim(300.0);
        let mut img_st = default_style();
        img_st.width = px_dim(100.0);

        let nodes = [
            make_linked_node(0, 1, NONE_INDEX, 1, root_st),
            make_image_node(handle, NONE_INDEX, img_st),
        ];
        let mut boxes = [LayoutBox::default(); 2];
        let packet = FramePacket {
            nodes: nodes.as_ptr(),
            layout_boxes_out: boxes.as_mut_ptr(),
            utf8_bytes: std::ptr::null(),
            visual_effects: std::ptr::null(),
            node_count: 2,
            utf8_byte_count: 0,
            visual_effect_count: 0,
            root_node_index: 0,
            logical_width: 400.0,
            logical_height: 300.0,
            dpi_scale: 1.0,
            frame_flags: 0,
            ..FramePacket::empty()
        };
        assert_eq!(
            ravia_layout_compute(ctx_ptr, &raw const packet),
            RaviaStatus::Ok
        );
        assert!((boxes[1].width - 100.0).abs() < 0.01);
        assert!(
            (boxes[1].height - 50.0).abs() < 0.01,
            "expected 50, got {}",
            boxes[1].height
        );

        assert_eq!(ravia_image_release(ctx_ptr, handle), RaviaStatus::Ok);
        assert_eq!(
            ravia_image_release(std::ptr::null_mut(), handle),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_image_decode(
                std::ptr::null(),
                10,
                128,
                0,
                &raw mut dec2,
                std::ptr::null_mut()
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(ravia_context_destroy(ctx_ptr), RaviaStatus::Ok);
    }
}

// Genuine 2x2 baseline RGB JPEG fixture for pure-Rust `zune-jpeg` and Apple `CGImageSource` tests.
const TINY_JPEG_2X2: &[u8] = &[
    0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x48,
    0x00, 0x48, 0x00, 0x00, 0xFF, 0xE1, 0x00, 0x4C, 0x45, 0x78, 0x69, 0x66, 0x00, 0x00, 0x4D, 0x4D,
    0x00, 0x2A, 0x00, 0x00, 0x00, 0x08, 0x00, 0x01, 0x87, 0x69, 0x00, 0x04, 0x00, 0x00, 0x00, 0x01,
    0x00, 0x00, 0x00, 0x1A, 0x00, 0x00, 0x00, 0x00, 0x00, 0x03, 0xA0, 0x01, 0x00, 0x03, 0x00, 0x00,
    0x00, 0x01, 0x00, 0x01, 0x00, 0x00, 0xA0, 0x02, 0x00, 0x04, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00,
    0x00, 0x02, 0xA0, 0x03, 0x00, 0x04, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00,
    0x00, 0x00, 0xFF, 0xED, 0x00, 0x38, 0x50, 0x68, 0x6F, 0x74, 0x6F, 0x73, 0x68, 0x6F, 0x70, 0x20,
    0x33, 0x2E, 0x30, 0x00, 0x38, 0x42, 0x49, 0x4D, 0x04, 0x04, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
    0x38, 0x42, 0x49, 0x4D, 0x04, 0x25, 0x00, 0x00, 0x00, 0x00, 0x00, 0x10, 0xD4, 0x1D, 0x8C, 0xD9,
    0x8F, 0x00, 0xB2, 0x04, 0xE9, 0x80, 0x09, 0x98, 0xEC, 0xF8, 0x42, 0x7E, 0xFF, 0xC0, 0x00, 0x11,
    0x08, 0x00, 0x02, 0x00, 0x02, 0x03, 0x01, 0x22, 0x00, 0x02, 0x11, 0x01, 0x03, 0x11, 0x01, 0xFF,
    0xC4, 0x00, 0x1F, 0x00, 0x00, 0x01, 0x05, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x00, 0x00, 0x00,
    0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B,
    0xFF, 0xC4, 0x00, 0xB5, 0x10, 0x00, 0x02, 0x01, 0x03, 0x03, 0x02, 0x04, 0x03, 0x05, 0x05, 0x04,
    0x04, 0x00, 0x00, 0x01, 0x7D, 0x01, 0x02, 0x03, 0x00, 0x04, 0x11, 0x05, 0x12, 0x21, 0x31, 0x41,
    0x06, 0x13, 0x51, 0x61, 0x07, 0x22, 0x71, 0x14, 0x32, 0x81, 0x91, 0xA1, 0x08, 0x23, 0x42, 0xB1,
    0xC1, 0x15, 0x52, 0xD1, 0xF0, 0x24, 0x33, 0x62, 0x72, 0x82, 0x09, 0x0A, 0x16, 0x17, 0x18, 0x19,
    0x1A, 0x25, 0x26, 0x27, 0x28, 0x29, 0x2A, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3A, 0x43, 0x44,
    0x45, 0x46, 0x47, 0x48, 0x49, 0x4A, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5A, 0x63, 0x64,
    0x65, 0x66, 0x67, 0x68, 0x69, 0x6A, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7A, 0x83, 0x84,
    0x85, 0x86, 0x87, 0x88, 0x89, 0x8A, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9A, 0xA2,
    0xA3, 0xA4, 0xA5, 0xA6, 0xA7, 0xA8, 0xA9, 0xAA, 0xB2, 0xB3, 0xB4, 0xB5, 0xB6, 0xB7, 0xB8, 0xB9,
    0xBA, 0xC2, 0xC3, 0xC4, 0xC5, 0xC6, 0xC7, 0xC8, 0xC9, 0xCA, 0xD2, 0xD3, 0xD4, 0xD5, 0xD6, 0xD7,
    0xD8, 0xD9, 0xDA, 0xE1, 0xE2, 0xE3, 0xE4, 0xE5, 0xE6, 0xE7, 0xE8, 0xE9, 0xEA, 0xF1, 0xF2, 0xF3,
    0xF4, 0xF5, 0xF6, 0xF7, 0xF8, 0xF9, 0xFA, 0xFF, 0xC4, 0x00, 0x1F, 0x01, 0x00, 0x03, 0x01, 0x01,
    0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x02, 0x03,
    0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0xFF, 0xC4, 0x00, 0xB5, 0x11, 0x00, 0x02, 0x01,
    0x02, 0x04, 0x04, 0x03, 0x04, 0x07, 0x05, 0x04, 0x04, 0x00, 0x01, 0x02, 0x77, 0x00, 0x01, 0x02,
    0x03, 0x11, 0x04, 0x05, 0x21, 0x31, 0x06, 0x12, 0x41, 0x51, 0x07, 0x61, 0x71, 0x13, 0x22, 0x32,
    0x81, 0x08, 0x14, 0x42, 0x91, 0xA1, 0xB1, 0xC1, 0x09, 0x23, 0x33, 0x52, 0xF0, 0x15, 0x62, 0x72,
    0xD1, 0x0A, 0x16, 0x24, 0x34, 0xE1, 0x25, 0xF1, 0x17, 0x18, 0x19, 0x1A, 0x26, 0x27, 0x28, 0x29,
    0x2A, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3A, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49, 0x4A, 0x53,
    0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5A, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69, 0x6A, 0x73,
    0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7A, 0x82, 0x83, 0x84, 0x85, 0x86, 0x87, 0x88, 0x89, 0x8A,
    0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9A, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0xA7, 0xA8,
    0xA9, 0xAA, 0xB2, 0xB3, 0xB4, 0xB5, 0xB6, 0xB7, 0xB8, 0xB9, 0xBA, 0xC2, 0xC3, 0xC4, 0xC5, 0xC6,
    0xC7, 0xC8, 0xC9, 0xCA, 0xD2, 0xD3, 0xD4, 0xD5, 0xD6, 0xD7, 0xD8, 0xD9, 0xDA, 0xE2, 0xE3, 0xE4,
    0xE5, 0xE6, 0xE7, 0xE8, 0xE9, 0xEA, 0xF2, 0xF3, 0xF4, 0xF5, 0xF6, 0xF7, 0xF8, 0xF9, 0xFA, 0xFF,
    0xDB, 0x00, 0x43, 0x00, 0x02, 0x02, 0x02, 0x02, 0x02, 0x02, 0x03, 0x02, 0x02, 0x03, 0x05, 0x03,
    0x03, 0x03, 0x05, 0x06, 0x05, 0x05, 0x05, 0x05, 0x06, 0x08, 0x06, 0x06, 0x06, 0x06, 0x06, 0x08,
    0x0A, 0x08, 0x08, 0x08, 0x08, 0x08, 0x08, 0x0A, 0x0A, 0x0A, 0x0A, 0x0A, 0x0A, 0x0A, 0x0A, 0x0C,
    0x0C, 0x0C, 0x0C, 0x0C, 0x0C, 0x0E, 0x0E, 0x0E, 0x0E, 0x0E, 0x0F, 0x0F, 0x0F, 0x0F, 0x0F, 0x0F,
    0x0F, 0x0F, 0x0F, 0x0F, 0xFF, 0xDB, 0x00, 0x43, 0x01, 0x02, 0x02, 0x02, 0x04, 0x04, 0x04, 0x07,
    0x04, 0x04, 0x07, 0x10, 0x0B, 0x09, 0x0B, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10,
    0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10,
    0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10,
    0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0xFF, 0xDD, 0x00, 0x04, 0x00, 0x01, 0xFF,
    0xDA, 0x00, 0x0C, 0x03, 0x01, 0x00, 0x02, 0x11, 0x03, 0x11, 0x00, 0x3F, 0x00, 0xE3, 0xE8, 0xA2,
    0x8A, 0xFE, 0xAC, 0x3F, 0x9A, 0xCF, 0xFF, 0xD9,
];

#[test]
fn image_webp_jpeg_and_lru_budget_eviction() {
    use crate::image_decode::{decode_image, DECODER_MODE_PURE_RUST};

    let mut webp_rgba = Vec::new();
    let rgba_px = solid_rgba(8, 8, [30, 140, 220, 180]);
    image_webp::WebPEncoder::new(&mut webp_rgba)
        .encode(&rgba_px, 8, 8, image_webp::ColorType::Rgba8)
        .expect("encode rgba webp");
    let dec_webp_rgba = decode_image(&webp_rgba, 64, DECODER_MODE_PURE_RUST).expect("webp rgba");
    assert_eq!(
        (dec_webp_rgba.decoded_width, dec_webp_rgba.decoded_height),
        (8, 8)
    );
    assert_eq!(&dec_webp_rgba.rgba8[0..4], &[30, 140, 220, 180]);

    let mut webp_rgb = Vec::new();
    let opaque_pixels = vec![120_u8; 8 * 8 * 3];
    image_webp::WebPEncoder::new(&mut webp_rgb)
        .encode(&opaque_pixels, 8, 8, image_webp::ColorType::Rgb8)
        .expect("encode rgb webp");
    let dec_webp_rgb = decode_image(&webp_rgb, 64, DECODER_MODE_PURE_RUST).expect("webp rgb");
    assert_eq!(&dec_webp_rgb.rgba8[0..4], &[120, 120, 120, 255]);

    let dec_jpg = decode_image(TINY_JPEG_2X2, 64, DECODER_MODE_PURE_RUST).expect("tiny jpeg");
    assert_eq!((dec_jpg.decoded_width, dec_jpg.decoded_height), (2, 2));
    assert_eq!(dec_jpg.rgba8[3], 255);
    assert_eq!(
        decode_image(&[0xFF, 0xD8, 0xFF, 0x00], 64, DECODER_MODE_PURE_RUST).unwrap_err(),
        RaviaStatus::ImageDecodeFailed
    );
}

#[test]
fn headless_lru_budget_eviction_and_surface_null_guards() {
    let mut ctx_ptr = std::ptr::null_mut();
    let mut headless_ptr = std::ptr::null_mut();
    unsafe {
        assert_eq!(ravia_context_create(&raw mut ctx_ptr), RaviaStatus::Ok);
        assert_eq!(
            ravia_headless_create(320, 240, &raw mut headless_ptr),
            RaviaStatus::Ok
        );
        // Set 1 MiB budget (minimum floor); each 600x400 standalone texture is 960 KiB.
        assert_eq!(
            ravia_headless_set_image_cache_budget(headless_ptr, 1024 * 1024),
            RaviaStatus::Ok
        );

        let mut root_st = default_style();
        root_st.width = px_dim(320.0);
        root_st.height = px_dim(240.0);
        let mut pixels = vec![0_u8; 320 * 240 * 4];

        // Frame 1: upload hero_a (960 KiB) -> fits within 1 MiB.
        let hero_a = stage_solid_png(ctx_ptr, 600, 400, [200, 40, 40, 255], 1024);
        let f1 = [
            make_linked_node(0, 1, NONE_INDEX, 1, root_st),
            make_image_node(hero_a, NONE_INDEX, root_st),
        ];
        let _ = render_headless_nodes(headless_ptr, ctx_ptr, &f1, 320, 240, &mut pixels);

        // Frame 2: stage & upload hero_b (960 KiB) -> evicts unpinned hero_a from Frame 1.
        let hero_b = stage_solid_png(ctx_ptr, 600, 400, [40, 200, 40, 255], 1024);
        let f2 = [
            make_linked_node(0, 1, NONE_INDEX, 1, root_st),
            make_image_node(hero_b, NONE_INDEX, root_st),
        ];
        let _ = render_headless_nodes(headless_ptr, ctx_ptr, &f2, 320, 240, &mut pixels);

        let mut stats = RaviaImageCacheStats::default();
        assert_eq!(
            ravia_headless_get_image_cache_stats(headless_ptr, &raw mut stats),
            RaviaStatus::Ok
        );
        assert_eq!(stats.standalone_image_count, 1);
        assert!(stats.resident_bytes <= 1024 * 1024);

        let mut evicted = [RaviaImageHandle::NONE; 4];
        let mut evicted_count = 0_u32;
        assert_eq!(
            ravia_context_drain_evicted_images(
                ctx_ptr,
                evicted.as_mut_ptr(),
                4,
                &raw mut evicted_count
            ),
            RaviaStatus::Ok
        );
        assert_eq!(evicted_count, 1);
        assert_eq!(evicted[0], hero_a);

        assert_eq!(
            ravia_surface_set_image_cache_budget(std::ptr::null_mut(), 1024),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_trim_image_cache(std::ptr::null_mut(), ctx_ptr, 0),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_get_image_cache_stats(std::ptr::null_mut(), &raw mut stats),
            RaviaStatus::NullPointer
        );

        assert_eq!(ravia_headless_destroy(headless_ptr), RaviaStatus::Ok);
        assert_eq!(ravia_context_destroy(ctx_ptr), RaviaStatus::Ok);
    }
}

#[test]
fn headless_same_frame_prepin_idle_atlas_reclaim_and_fit_none_rounded_clip() {
    use crate::abi::{IMAGE_FIT_NONE, STYLE_FLAG_IMAGE_FIT_SHIFT};

    let mut ctx_ptr = std::ptr::null_mut();
    let mut headless_ptr = std::ptr::null_mut();
    unsafe {
        assert_eq!(ravia_context_create(&raw mut ctx_ptr), RaviaStatus::Ok);
        assert_eq!(
            ravia_headless_create(120, 120, &raw mut headless_ptr),
            RaviaStatus::Ok
        );
        assert_eq!(
            ravia_headless_set_image_cache_budget(headless_ptr, 1024 * 1024),
            RaviaStatus::Ok
        );

        let mut root_st = default_style();
        root_st.width = px_dim(120.0);
        root_st.height = px_dim(120.0);
        root_st.background = ColorToken {
            palette_index: LITERAL_PALETTE_SENTINEL,
            reserved: 0,
            literal_rgba8: 0x10_10_10_FF,
        };
        let mut pixels = vec![0_u8; 120 * 120 * 4];

        // Frame 1: upload hero_a (960 KiB).
        let hero_a = stage_solid_png(ctx_ptr, 600, 400, [220, 40, 40, 255], 1024);
        let f1 = [
            make_linked_node(0, 1, NONE_INDEX, 1, root_st),
            make_image_node(hero_a, NONE_INDEX, root_st),
        ];
        let _ = render_headless_nodes(headless_ptr, ctx_ptr, &f1, 120, 120, &mut pixels);

        // Frame 2: render BOTH hero_a AND newly staged hero_b -> pre-pinning protects hero_a from same-frame eviction!
        let hero_b = stage_solid_png(ctx_ptr, 600, 400, [40, 220, 40, 255], 1024);
        let mut half_st = default_style();
        half_st.width = px_dim(60.0);
        half_st.height = px_dim(60.0);
        let f2 = [
            make_linked_node(0, 1, NONE_INDEX, 2, root_st),
            make_image_node(hero_a, 2, half_st),
            make_image_node(hero_b, NONE_INDEX, half_st),
        ];
        let _ = render_headless_nodes(headless_ptr, ctx_ptr, &f2, 120, 120, &mut pixels);

        let mut stats = RaviaImageCacheStats::default();
        assert_eq!(
            ravia_headless_get_image_cache_stats(headless_ptr, &raw mut stats),
            RaviaStatus::Ok
        );
        assert_eq!(stats.standalone_image_count, 2);

        // Frame 3: allocate 16 MiB shelf atlas with a 100x100 red image rendered via overflowing ImageFit::None inside 40x40 circle.
        let red_tile = stage_solid_png(ctx_ptr, 100, 100, [240, 20, 20, 255], 256);
        let mut circle_st = default_style();
        circle_st.width = px_dim(40.0);
        circle_st.height = px_dim(40.0);
        circle_st.border_radius = Corners {
            top_left: 20.0,
            top_right: 20.0,
            bottom_right: 20.0,
            bottom_left: 20.0,
        };
        circle_st.flags = u32::from(IMAGE_FIT_NONE) << STYLE_FLAG_IMAGE_FIT_SHIFT;
        let f3 = [
            make_linked_node(0, 1, NONE_INDEX, 1, root_st),
            make_image_node(red_tile, NONE_INDEX, circle_st),
        ];
        let _ = render_headless_nodes(headless_ptr, ctx_ptr, &f3, 120, 120, &mut pixels);
        // Center of 40x40 circle is red; outer corner (1, 1) must stay dark background (rounded SDF clipped!).
        assert!(pixels[(20 * 120 + 20) * 4] > 200);
        assert!(
            pixels[(120 + 1) * 4] < 40,
            "overflowing ImageFit::None corner not rounded"
        );

        // Frame 4: upload standalone hero_c -> idle 16 MiB shelf atlas from Frame 3 must be reclaimed under 1 MiB budget!
        let hero_c = stage_solid_png(ctx_ptr, 300, 300, [20, 80, 240, 255], 512);
        let f4 = [
            make_linked_node(0, 1, NONE_INDEX, 1, root_st),
            make_image_node(hero_c, NONE_INDEX, root_st),
        ];
        let _ = render_headless_nodes(headless_ptr, ctx_ptr, &f4, 120, 120, &mut pixels);
        assert_eq!(
            ravia_headless_get_image_cache_stats(headless_ptr, &raw mut stats),
            RaviaStatus::Ok
        );
        assert_eq!(
            (stats.atlas_allocated, stats.standalone_image_count),
            (0, 1)
        );

        assert_eq!(ravia_headless_destroy(headless_ptr), RaviaStatus::Ok);
        assert_eq!(ravia_context_destroy(ctx_ptr), RaviaStatus::Ok);
    }
}

#[test]
fn select_surface_format_prefers_non_srgb_bgra_then_rgba_for_mobile_vulkan() {
    use crate::gpu::select_surface_format;

    // Android Vulkan commonly advertises Rgba8UnormSrgb before Rgba8Unorm; Ravia outputs perceptual sRGB directly.
    assert_eq!(
        select_surface_format(&[
            wgpu::TextureFormat::Rgba8UnormSrgb,
            wgpu::TextureFormat::Rgba8Unorm,
        ]),
        Some(wgpu::TextureFormat::Rgba8Unorm)
    );

    // Apple Metal advertises Bgra8Unorm; prefer it over Rgba8Unorm.
    assert_eq!(
        select_surface_format(&[
            wgpu::TextureFormat::Rgba8Unorm,
            wgpu::TextureFormat::Bgra8Unorm,
        ]),
        Some(wgpu::TextureFormat::Bgra8Unorm)
    );

    // Fallback when neither Bgra8Unorm nor Rgba8Unorm is advertised.
    assert_eq!(
        select_surface_format(&[wgpu::TextureFormat::Bgra8UnormSrgb]),
        Some(wgpu::TextureFormat::Bgra8UnormSrgb)
    );
    assert_eq!(select_surface_format(&[]), None);
}

#[test]
fn android_surface_kind_rejected_cleanly_on_non_android_hosts() {
    use crate::abi::SURFACE_KIND_ANDROID_NATIVE_WINDOW;

    let mut dummy = 0_u8;
    let desc = RaviaSurfaceDesc {
        native_handle_primary: (&raw mut dummy).cast::<std::ffi::c_void>(),
        native_handle_secondary: std::ptr::null_mut(),
        kind: SURFACE_KIND_ANDROID_NATIVE_WINDOW,
        present_mode: 0,
        physical_width: 64,
        physical_height: 64,
        dpi_scale: 2.0,
        reserved: 0,
    };
    let mut out_surface: *mut RaviaSurface = std::ptr::null_mut();
    // SAFETY: Non-null dummy handle is validated and rejected by platform surface-kind guard before dereference.
    let status = unsafe { ravia_surface_create(&raw const desc, &raw mut out_surface) };
    assert_eq!(status, RaviaStatus::InvalidArgument);
    assert!(out_surface.is_null());
}

#[test]
fn text_ellipsis_truncates_overflow_preserves_fitting_text_and_handles_fallback_font() {
    let mut atlas = GlyphAtlas::new();
    let long_label = "Pulse Success Long Button Label";

    // 1. Full unconstrained no-wrap baseline.
    let mut full_glyphs = Vec::new();
    atlas.shape_and_rasterize(
        long_label,
        TextShapeRequest {
            font_size: 14.0,
            line_height: 20.0,
            font_weight: 600,
            max_width_logical: 60.0,
            dpi_scale: 2.0,
            origin_px: [0.0, 0.0],
            no_wrap: true,
            ellipsis: false,
        },
        &mut full_glyphs,
    );
    let full_max_x = full_glyphs
        .iter()
        .map(|g| g.rect_px[0] + g.rect_px[2])
        .fold(0.0_f32, f32::max);
    assert!(full_max_x > 160.0);

    // 2. Ellipsized to 60 logical px (120 physical px at 2x DPI): stays strictly bounded and has fewer glyphs.
    let mut trunc_glyphs = Vec::new();
    atlas.shape_and_rasterize(
        long_label,
        TextShapeRequest {
            font_size: 14.0,
            line_height: 20.0,
            font_weight: 600,
            max_width_logical: 60.0,
            dpi_scale: 2.0,
            origin_px: [0.0, 0.0],
            no_wrap: true,
            ellipsis: true,
        },
        &mut trunc_glyphs,
    );
    assert!(!trunc_glyphs.is_empty());
    assert!(trunc_glyphs.len() < full_glyphs.len());
    let trunc_max_x = trunc_glyphs
        .iter()
        .map(|g| g.rect_px[0] + g.rect_px[2])
        .fold(0.0_f32, f32::max);
    assert!(
        trunc_max_x <= 122.0,
        "truncated glyphs right edge ({trunc_max_x}) must fit within 120px physical budget"
    );

    // 3. Cache hit returns identical glyph count & positions.
    let mut cached_glyphs = Vec::new();
    atlas.shape_and_rasterize(
        long_label,
        TextShapeRequest {
            font_size: 14.0,
            line_height: 20.0,
            font_weight: 600,
            max_width_logical: 60.0,
            dpi_scale: 2.0,
            origin_px: [0.0, 0.0],
            no_wrap: true,
            ellipsis: true,
        },
        &mut cached_glyphs,
    );
    assert_eq!(trunc_glyphs.len(), cached_glyphs.len());

    // 4. Short text that already fits is NOT truncated.
    let mut short_plain = Vec::new();
    let mut short_ellip = Vec::new();
    atlas.shape_and_rasterize(
        "Tick",
        TextShapeRequest {
            font_size: 14.0,
            line_height: 20.0,
            font_weight: 400,
            max_width_logical: 100.0,
            dpi_scale: 2.0,
            origin_px: [0.0, 0.0],
            no_wrap: true,
            ellipsis: false,
        },
        &mut short_plain,
    );
    atlas.shape_and_rasterize(
        "Tick",
        TextShapeRequest {
            font_size: 14.0,
            line_height: 20.0,
            font_weight: 400,
            max_width_logical: 100.0,
            dpi_scale: 2.0,
            origin_px: [0.0, 0.0],
            no_wrap: true,
            ellipsis: true,
        },
        &mut short_ellip,
    );
    assert_eq!(short_plain.len(), short_ellip.len());
}

#[test]
fn text_ellipsis_handles_fallback_utf8_newlines_and_tiny_widths() {
    let mut atlas = GlyphAtlas::new();

    // Fallback font (lacks U+2026) gracefully uses ASCII `...`, plus multibyte UTF-8, `\n`, and ultra-narrow widths.
    let mut fallback_trunc = Vec::new();
    atlas.shape_and_rasterize_with_family(
        "RaviaFallbackLongTitle",
        cosmic_text::Family::Name("RaviaFallback"),
        TextShapeRequest {
            font_size: 14.0,
            line_height: 20.0,
            font_weight: 400,
            max_width_logical: 70.0,
            dpi_scale: 1.0,
            origin_px: [0.0, 0.0],
            no_wrap: true,
            ellipsis: true,
        },
        &mut fallback_trunc,
    );
    assert!(fallback_trunc.len() >= 3);

    let mut utf8_and_nl = Vec::new();
    atlas.shape_and_rasterize(
        "Café Ωmega\nSecond Line",
        TextShapeRequest {
            font_size: 14.0,
            line_height: 20.0,
            font_weight: 400,
            max_width_logical: 45.0,
            dpi_scale: 1.0,
            origin_px: [0.0, 0.0],
            no_wrap: true,
            ellipsis: true,
        },
        &mut utf8_and_nl,
    );
    assert!(!utf8_and_nl.is_empty());

    let mut tiny_box = Vec::new();
    atlas.shape_and_rasterize(
        "Overflowing",
        TextShapeRequest {
            font_size: 14.0,
            line_height: 20.0,
            font_weight: 400,
            max_width_logical: 3.0,
            dpi_scale: 1.0,
            origin_px: [0.0, 0.0],
            no_wrap: true,
            ellipsis: true,
        },
        &mut tiny_box,
    );
    assert!(!tiny_box.is_empty());
}

unsafe fn render_headless_text_96x48(
    renderer: *mut RaviaHeadless,
    ctx: *mut RaviaContext,
    text: &str,
    out_rgba: &mut [u8],
) {
    use crate::abi::ELEMENT_KIND_TEXT;

    let mut root_st = default_style();
    root_st.width = px_dim(96.0);
    root_st.height = px_dim(48.0);
    root_st.background = ColorToken {
        palette_index: 0xFFFF,
        reserved: 0,
        literal_rgba8: 0x0000_00FF,
    };
    let mut text_st = default_style();
    text_st.width = px_dim(96.0);
    text_st.height = px_dim(48.0);
    text_st.font_size = 32.0;
    text_st.line_height = 40.0;
    text_st.text_color = ColorToken {
        palette_index: 0xFFFF,
        reserved: 0,
        literal_rgba8: 0xFFFF_FFFF,
    };
    let mut text_node = make_linked_node(ELEMENT_KIND_TEXT, NONE_INDEX, NONE_INDEX, 0, text_st);
    text_node.text_utf8_offset = 0;
    text_node.text_utf8_length = text.len() as u32;
    let nodes = [make_linked_node(0, 1, NONE_INDEX, 1, root_st), text_node];
    let mut layout_out = vec![LayoutBox::default(); nodes.len()];
    let packet = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: layout_out.as_mut_ptr(),
        utf8_bytes: text.as_ptr(),
        visual_effects: std::ptr::null(),
        node_count: nodes.len() as u32,
        utf8_byte_count: text.len() as u32,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 96.0,
        logical_height: 48.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let palette = ThemePalette::default();
    let mut render_stats = RaviaRenderStats::default();
    // SAFETY: Caller guarantees valid renderer/context pointers and `out_rgba` size.
    let call_result = unsafe {
        ravia_headless_render_rgba8(
            renderer,
            ctx,
            &raw const packet,
            &raw const palette,
            out_rgba.as_mut_ptr(),
            out_rgba.len() as u32,
            &raw mut render_stats,
        )
    };
    assert_eq!(call_result, RaviaStatus::Ok);
    assert!(render_stats.glyph_count >= 1);
}

#[test]
fn shared_renderer_glyph_atlas_tracks_context_ownership_across_distinct_text() {
    let mut headless: *mut RaviaHeadless = std::ptr::null_mut();
    let mut headless_ref: *mut RaviaHeadless = std::ptr::null_mut();
    let mut ctx_a: *mut RaviaContext = std::ptr::null_mut();
    let mut ctx_b: *mut RaviaContext = std::ptr::null_mut();
    let mut ctx_ref: *mut RaviaContext = std::ptr::null_mut();

    // SAFETY: Creating and destroying contexts/renderers through the C ABI with valid pointers.
    unsafe {
        assert_eq!(
            ravia_headless_create(96, 48, &raw mut headless),
            RaviaStatus::Ok
        );
        assert_eq!(
            ravia_headless_create(96, 48, &raw mut headless_ref),
            RaviaStatus::Ok
        );
        assert_eq!(ravia_context_create(&raw mut ctx_a), RaviaStatus::Ok);
        assert_eq!(ravia_context_create(&raw mut ctx_b), RaviaStatus::Ok);
        assert_eq!(ravia_context_create(&raw mut ctx_ref), RaviaStatus::Ok);

        let mut pixels_w_first = vec![0_u8; 96 * 48 * 4];
        let mut pixels_i_shared = vec![0_u8; 96 * 48 * 4];
        let mut pixels_i_reference = vec![0_u8; 96 * 48 * 4];
        let mut pixels_w_second = vec![0_u8; 96 * 48 * 4];

        // Context A uploads 1 glyph ("W") at epoch 0, upload_count 1.
        render_headless_text_96x48(headless, ctx_a, "W", &mut pixels_w_first);
        // Context B uploads 1 DIFFERENT glyph ("I") at identical epoch 0, upload_count 1!
        render_headless_text_96x48(headless, ctx_b, "I", &mut pixels_i_shared);
        // Reference isolated renderer renders "I" into a fresh atlas.
        render_headless_text_96x48(headless_ref, ctx_ref, "I", &mut pixels_i_reference);

        let (recreations_after_warmup, uploads_after_warmup, live_slots_after_warmup, _) =
            (*headless).renderer().glyph_atlas_telemetry();
        assert_eq!(live_slots_after_warmup, 2);

        // Switching back and forth between cached ctx_a and ctx_b must perform ZERO GPU atlas
        // texture recreations and ZERO glyph re-uploads while producing exact pixel output!
        for _ in 0..3 {
            render_headless_text_96x48(headless, ctx_a, "W", &mut pixels_w_second);
            assert_eq!(
                pixels_w_second, pixels_w_first,
                "switching back to ctx_a failed to restore ctx_a's glyph atlas texture"
            );
            render_headless_text_96x48(headless, ctx_b, "I", &mut pixels_i_shared);
            assert_eq!(
                pixels_i_shared, pixels_i_reference,
                "shared renderer reused previous context's glyph atlas texture instead of syncing ctx_b"
            );
        }
        assert_ne!(pixels_w_first, pixels_i_reference);

        let (recreations_after_alt, uploads_after_alt, live_slots_after_alt, _) =
            (*headless).renderer().glyph_atlas_telemetry();
        assert_eq!(recreations_after_alt, recreations_after_warmup);
        assert_eq!(uploads_after_alt, uploads_after_warmup);
        assert_eq!(live_slots_after_alt, 2);

        assert_eq!(ravia_headless_destroy(headless), RaviaStatus::Ok);
        assert_eq!(ravia_headless_destroy(headless_ref), RaviaStatus::Ok);
        assert_eq!(ravia_context_destroy(ctx_a), RaviaStatus::Ok);
        assert_eq!(ravia_context_destroy(ctx_b), RaviaStatus::Ok);
        assert_eq!(ravia_context_destroy(ctx_ref), RaviaStatus::Ok);
    }
}

#[test]
fn shared_renderer_glyph_atlas_handles_five_context_rotation_and_in_place_overflow_reuse() {
    let mut headless: *mut RaviaHeadless = std::ptr::null_mut();
    let mut ctxs = [std::ptr::null_mut::<RaviaContext>(); 17];
    let labels = [
        "W", "I", "A", "B", "C", "D", "E", "F", "G", "H", "J", "K", "L", "M", "N", "O", "P",
    ];

    // SAFETY: All renderer and context pointers are created and destroyed cleanly via the C ABI.
    unsafe {
        assert_eq!(
            ravia_headless_create(96, 48, &raw mut headless),
            RaviaStatus::Ok
        );
        for slot in &mut ctxs {
            assert_eq!(ravia_context_create(&raw mut *slot), RaviaStatus::Ok);
        }

        let mut baseline_w = vec![0_u8; 96 * 48 * 4];
        let mut baseline_i = vec![0_u8; 96 * 48 * 4];
        let mut scratch_px = vec![0_u8; 96 * 48 * 4];

        // 1. Warm up 5 contexts with distinct text.
        render_headless_text_96x48(headless, ctxs[0], labels[0], &mut baseline_w);
        render_headless_text_96x48(headless, ctxs[1], labels[1], &mut baseline_i);
        for i in 2..5 {
            render_headless_text_96x48(headless, ctxs[i], labels[i], &mut scratch_px);
        }
        let (recreations_5_warm, uploads_5_warm, live_slots_5, _) =
            (*headless).renderer().glyph_atlas_telemetry();
        assert_eq!(live_slots_5, 5);
        assert_ne!(baseline_w, baseline_i);

        // 2. Repeated 5-context rotation performs ZERO texture recreations and ZERO glyph uploads!
        for _ in 0..3 {
            render_headless_text_96x48(headless, ctxs[0], labels[0], &mut scratch_px);
            assert_eq!(scratch_px, baseline_w);
            render_headless_text_96x48(headless, ctxs[1], labels[1], &mut scratch_px);
            assert_eq!(scratch_px, baseline_i);
            for i in 2..5 {
                render_headless_text_96x48(headless, ctxs[i], labels[i], &mut scratch_px);
            }
        }
        let (recreations_5_after, uploads_5_after, _, _) =
            (*headless).renderer().glyph_atlas_telemetry();
        assert_eq!(recreations_5_after, recreations_5_warm);
        assert_eq!(uploads_5_after, uploads_5_warm);

        // 3. Exceeding MAX_CACHED_CONTEXT_ATLASES (16) with a 17th context reuses suitably sized
        //    evicted textures in-place (ZERO new GPU texture/bind-group allocations on rotation!).
        for i in 5..17 {
            render_headless_text_96x48(headless, ctxs[i], labels[i], &mut scratch_px);
        }
        let (recreations_at_cap, _, bounded_slots, reused_at_cap) =
            (*headless).renderer().glyph_atlas_telemetry();
        assert_eq!(bounded_slots, 16);
        assert!(reused_at_cap >= 1);

        render_headless_text_96x48(headless, ctxs[0], labels[0], &mut scratch_px);
        assert_eq!(scratch_px, baseline_w);
        render_headless_text_96x48(headless, ctxs[1], labels[1], &mut scratch_px);
        assert_eq!(scratch_px, baseline_i);
        let (recreations_post_overflow, _, _, reused_post_overflow) =
            (*headless).renderer().glyph_atlas_telemetry();
        assert_eq!(recreations_post_overflow, recreations_at_cap);
        assert!(reused_post_overflow >= reused_at_cap + 2);

        for slot in ctxs {
            assert_eq!(
                ravia_headless_detach_context(headless, slot),
                RaviaStatus::Ok
            );
            assert_eq!(ravia_context_destroy(slot), RaviaStatus::Ok);
        }
        assert_eq!(ravia_headless_destroy(headless), RaviaStatus::Ok);
    }
}

#[test]
fn shared_renderer_glyph_atlas_handles_three_grown_2048_contexts_without_thrashing() {
    let mut headless: *mut RaviaHeadless = std::ptr::null_mut();
    let mut ctxs = [std::ptr::null_mut::<RaviaContext>(); 5];
    let labels = ["W", "I", "A", "B", "C"];

    // SAFETY: All renderer and context pointers are created and destroyed cleanly via the C ABI.
    unsafe {
        assert_eq!(
            ravia_headless_create(96, 48, &raw mut headless),
            RaviaStatus::Ok
        );
        for slot in &mut ctxs {
            assert_eq!(ravia_context_create(&raw mut *slot), RaviaStatus::Ok);
            // Grow each context's glyph atlas to 2048×2048 (4 MiB each).
            (**slot).atlas_mut().grow_or_reset();
            assert_eq!((**slot).atlas().width(), 2048);
        }

        let mut baselines = [
            vec![0_u8; 96 * 48 * 4],
            vec![0_u8; 96 * 48 * 4],
            vec![0_u8; 96 * 48 * 4],
        ];
        let mut scratch = vec![0_u8; 96 * 48 * 4];

        for i in 0..3 {
            render_headless_text_96x48(headless, ctxs[i], labels[i], &mut baselines[i]);
        }
        assert_ne!(baselines[0], baselines[1]);
        assert_ne!(baselines[1], baselines[2]);

        let (rec_warm, up_warm, live_warm, reused_warm) =
            (*headless).renderer().glyph_atlas_telemetry();
        assert_eq!(live_warm, 3);

        // Under the 16 MiB capacity policy, 3 rotating grown 2048×2048 contexts (12 MiB)
        // stay resident with ZERO recreations, ZERO clears/evictions, and ZERO glyph re-uploads!
        for _ in 0..3 {
            for i in 0..3 {
                render_headless_text_96x48(headless, ctxs[i], labels[i], &mut scratch);
                assert_eq!(scratch, baselines[i]);
            }
        }
        let (rec_rot, up_rot, live_rot, reused_rot) =
            (*headless).renderer().glyph_atlas_telemetry();
        assert_eq!(
            (rec_rot, up_rot, live_rot, reused_rot),
            (rec_warm, up_warm, 3, reused_warm)
        );

        // 4th grown context fits within 16 MiB; 5th exceeds 16 MiB and reuses an evicted 2048×2048
        // texture in-place (0 new GPU texture allocations after slot 4).
        render_headless_text_96x48(headless, ctxs[3], labels[3], &mut scratch);
        let (rec_4, _, live_4, reused_4) = (*headless).renderer().glyph_atlas_telemetry();
        assert_eq!(live_4, 4);

        render_headless_text_96x48(headless, ctxs[4], labels[4], &mut scratch);
        render_headless_text_96x48(headless, ctxs[0], labels[0], &mut scratch);
        assert_eq!(scratch, baselines[0]);
        let (rec_5, _, live_5, reused_5) = (*headless).renderer().glyph_atlas_telemetry();
        assert_eq!(rec_5, rec_4);
        assert_eq!(live_5, 4);
        assert!(reused_5 >= reused_4 + 2);

        for slot in ctxs {
            assert_eq!(
                ravia_headless_detach_context(headless, slot),
                RaviaStatus::Ok
            );
            assert_eq!(ravia_context_destroy(slot), RaviaStatus::Ok);
        }
        assert_eq!(ravia_headless_destroy(headless), RaviaStatus::Ok);
    }
}

#[test]
fn shared_renderer_image_cache_namespaces_colliding_local_handles_across_contexts() {
    let mut headless: *mut RaviaHeadless = std::ptr::null_mut();
    let mut ctx_a: *mut RaviaContext = std::ptr::null_mut();
    let mut ctx_b: *mut RaviaContext = std::ptr::null_mut();

    // SAFETY: All handles and pointers are valid for the lifetime of this test.
    unsafe {
        assert_eq!(
            ravia_headless_create(64, 64, &raw mut headless),
            RaviaStatus::Ok
        );
        assert_eq!(ravia_context_create(&raw mut ctx_a), RaviaStatus::Ok);
        assert_eq!(ravia_context_create(&raw mut ctx_b), RaviaStatus::Ok);

        // Both contexts independently assign local handle (1, 1) to small atlas tiles
        // and local handle (2, 2) to standalone hero textures!
        let tile_a = stage_solid_png(ctx_a, 32, 32, [240, 20, 20, 255], 64);
        let tile_b = stage_solid_png(ctx_b, 32, 32, [20, 20, 240, 255], 64);
        assert_eq!(tile_a, tile_b);

        let hero_a = stage_solid_png(ctx_a, 300, 300, [20, 240, 20, 255], 512);
        let hero_b = stage_solid_png(ctx_b, 300, 300, [240, 240, 20, 255], 512);
        assert_eq!(hero_a, hero_b);

        let mut root_st = default_style();
        root_st.width = px_dim(64.0);
        root_st.height = px_dim(64.0);

        let center = (32 * 64 + 32) * 4;
        let mut pixels = vec![0_u8; 64 * 64 * 4];

        let nodes_tile_a = [
            make_linked_node(0, 1, NONE_INDEX, 1, root_st),
            make_image_node(tile_a, NONE_INDEX, root_st),
        ];
        let nodes_tile_b = [
            make_linked_node(0, 1, NONE_INDEX, 1, root_st),
            make_image_node(tile_b, NONE_INDEX, root_st),
        ];

        // 1. Upload ctx_a tile (RED) then ctx_b tile (BLUE) with identical handle (1, 1).
        let _ = render_headless_nodes(headless, ctx_a, &nodes_tile_a, 64, 64, &mut pixels);
        assert!(pixels[center] > 220 && pixels[center + 2] < 30);

        let _ = render_headless_nodes(headless, ctx_b, &nodes_tile_b, 64, 64, &mut pixels);
        assert!(pixels[center] < 30 && pixels[center + 2] > 220);

        // 2. Render ctx_a again after its staging bytes were already consumed -> must still be RED!
        let _ = render_headless_nodes(headless, ctx_a, &nodes_tile_a, 64, 64, &mut pixels);
        assert!(
            pixels[center] > 220 && pixels[center + 2] < 30,
            "ctx_b's colliding handle (1,1) overwrote ctx_a's atlas tile"
        );

        // 3. Same collision check for standalone (>256 px) textures: hero_a (GREEN) vs hero_b (YELLOW).
        let nodes_hero_a = [
            make_linked_node(0, 1, NONE_INDEX, 1, root_st),
            make_image_node(hero_a, NONE_INDEX, root_st),
        ];
        let nodes_hero_b = [
            make_linked_node(0, 1, NONE_INDEX, 1, root_st),
            make_image_node(hero_b, NONE_INDEX, root_st),
        ];

        let _ = render_headless_nodes(headless, ctx_a, &nodes_hero_a, 64, 64, &mut pixels);
        assert!(pixels[center] < 30 && pixels[center + 1] > 220 && pixels[center + 2] < 30);

        let _ = render_headless_nodes(headless, ctx_b, &nodes_hero_b, 64, 64, &mut pixels);
        assert!(pixels[center] > 220 && pixels[center + 1] > 220 && pixels[center + 2] < 30);

        let _ = render_headless_nodes(headless, ctx_a, &nodes_hero_a, 64, 64, &mut pixels);
        assert!(
            pixels[center] < 30 && pixels[center + 1] > 220 && pixels[center + 2] < 30,
            "ctx_b's colliding handle (2,2) overwrote ctx_a's standalone texture"
        );

        // 4. Releasing tile_b in ctx_b must NOT remove ctx_a's tile_a (same local handle).
        assert_eq!(ravia_image_release(ctx_b, tile_b), RaviaStatus::Ok);
        let _ = render_headless_nodes(headless, ctx_b, &nodes_hero_b, 64, 64, &mut pixels);
        let _ = render_headless_nodes(headless, ctx_a, &nodes_tile_a, 64, 64, &mut pixels);
        assert!(
            pixels[center] > 220 && pixels[center + 2] < 30,
            "releasing ctx_b's handle evicted ctx_a's colliding handle"
        );

        // 5. Aggressive trim called via ctx_b must only enqueue ctx_b's handles into ctx_b's evicted queue
        //    (not ctx_a's handles); ctx_a learns of eviction on its next render.
        assert_eq!(
            ravia_headless_trim_image_cache(headless, ctx_b, 1),
            RaviaStatus::Ok
        );
        let mut drained_second = [RaviaImageHandle::NONE; 8];
        let mut drained_second_len = 0_u32;
        assert_eq!(
            ravia_context_drain_evicted_images(
                ctx_b,
                drained_second.as_mut_ptr(),
                8,
                &raw mut drained_second_len,
            ),
            RaviaStatus::Ok
        );
        assert_eq!(drained_second_len, 1);
        assert_eq!(drained_second[0], hero_b);

        let _ = render_headless_nodes(headless, ctx_a, &nodes_tile_a, 64, 64, &mut pixels);
        let mut drained_first = [RaviaImageHandle::NONE; 8];
        let mut drained_first_len = 0_u32;
        assert_eq!(
            ravia_context_drain_evicted_images(
                ctx_a,
                drained_first.as_mut_ptr(),
                8,
                &raw mut drained_first_len,
            ),
            RaviaStatus::Ok
        );
        assert_eq!(drained_first_len, 1);
        assert_eq!(drained_first[0], tile_a);

        assert_eq!(ravia_headless_destroy(headless), RaviaStatus::Ok);
        assert_eq!(ravia_context_destroy(ctx_a), RaviaStatus::Ok);
        assert_eq!(ravia_context_destroy(ctx_b), RaviaStatus::Ok);
    }
}

unsafe fn assert_headless_cache_counts(
    headless: *mut RaviaHeadless,
    atlas_images: u32,
    standalone_images: u32,
    glyph_slots: usize,
) -> RaviaImageCacheStats {
    let mut img_stats = RaviaImageCacheStats::default();
    // SAFETY: Caller guarantees `headless` is a live aligned renderer handle.
    assert_eq!(
        unsafe { ravia_headless_get_image_cache_stats(headless, &raw mut img_stats) },
        RaviaStatus::Ok
    );
    assert_eq!(img_stats.atlas_image_count, atlas_images);
    assert_eq!(img_stats.standalone_image_count, standalone_images);
    // SAFETY: Caller guarantees `headless` is live.
    assert_eq!(
        unsafe { (*headless).renderer().glyph_atlas_telemetry().2 },
        glyph_slots
    );
    img_stats
}

#[test]
fn shared_renderer_context_detach_releases_images_and_atlas_while_peer_continues() {
    let mut headless: *mut RaviaHeadless = std::ptr::null_mut();
    let mut ctx_a: *mut RaviaContext = std::ptr::null_mut();
    let mut ctx_b: *mut RaviaContext = std::ptr::null_mut();

    // SAFETY: All pointers and handles are valid for the lifetime of this test.
    unsafe {
        assert_eq!(
            ravia_surface_detach_context(std::ptr::null_mut(), std::ptr::null_mut()),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_headless_detach_context(std::ptr::null_mut(), std::ptr::null_mut()),
            RaviaStatus::NullPointer
        );

        assert_eq!(
            ravia_headless_create(64, 64, &raw mut headless),
            RaviaStatus::Ok
        );
        assert_eq!(ravia_context_create(&raw mut ctx_a), RaviaStatus::Ok);
        assert_eq!(ravia_context_create(&raw mut ctx_b), RaviaStatus::Ok);

        let tile_a = stage_solid_png(ctx_a, 32, 32, [240, 20, 20, 255], 64);
        let hero_a = stage_solid_png(ctx_a, 300, 300, [20, 240, 20, 255], 512);
        let tile_b = stage_solid_png(ctx_b, 32, 32, [20, 20, 240, 255], 64);
        let hero_b = stage_solid_png(ctx_b, 300, 300, [240, 240, 20, 255], 512);

        let mut root_st = default_style();
        root_st.width = px_dim(64.0);
        root_st.height = px_dim(64.0);
        let center = (32 * 64 + 32) * 4;
        let mut pixels = vec![0_u8; 64 * 64 * 4];

        let nodes_a = [
            make_linked_node(0, 1, NONE_INDEX, 2, root_st),
            make_image_node(tile_a, 2, root_st),
            make_image_node(hero_a, NONE_INDEX, root_st),
        ];
        let nodes_b_tile = [
            make_linked_node(0, 1, NONE_INDEX, 1, root_st),
            make_image_node(tile_b, NONE_INDEX, root_st),
        ];
        let nodes_b_hero = [
            make_linked_node(0, 1, NONE_INDEX, 1, root_st),
            make_image_node(hero_b, NONE_INDEX, root_st),
        ];

        // Both contexts upload their atlas tiles + standalone hero textures.
        let _ = render_headless_nodes(headless, ctx_b, &nodes_b_tile, 64, 64, &mut pixels);
        let _ = render_headless_nodes(headless, ctx_b, &nodes_b_hero, 64, 64, &mut pixels);
        let _ = render_headless_nodes(headless, ctx_a, &nodes_a, 64, 64, &mut pixels);

        let _ = assert_headless_cache_counts(headless, 2, 2, 2);

        // Detach and destroy ctx_a (the current cached-frame owner) while ctx_b stays active.
        assert_eq!(
            ravia_headless_detach_context(headless, ctx_a),
            RaviaStatus::Ok
        );
        assert_eq!(ravia_context_destroy(ctx_a), RaviaStatus::Ok);
        let _ = assert_headless_cache_counts(headless, 1, 1, 1);

        // Cached redraw must reject the invalidated ctx_a batch cleanly.
        let palette = ThemePalette::default();
        let mut redraw_stats = RaviaRenderStats::default();
        assert_eq!(
            ravia_headless_set_theme_and_redraw_rgba8(
                headless,
                &raw const palette,
                pixels.as_mut_ptr(),
                pixels.len() as u32,
                &raw mut redraw_stats,
            ),
            RaviaStatus::CacheInvalidated
        );

        // Peer ctx_b continues rendering both its tile (BLUE) and standalone hero (YELLOW).
        let _ = render_headless_nodes(headless, ctx_b, &nodes_b_tile, 64, 64, &mut pixels);
        assert!(pixels[center] < 30 && pixels[center + 2] > 220);

        let _ = render_headless_nodes(headless, ctx_b, &nodes_b_hero, 64, 64, &mut pixels);
        assert!(pixels[center] > 220 && pixels[center + 1] > 220 && pixels[center + 2] < 30);

        // Detaching the final live context releases the 16 MiB shelf atlas + glyph slot back to 0
        // AND enqueues its removed handles into ctx_b's eviction queue before returning!
        assert_eq!(
            ravia_headless_detach_context(headless, ctx_b),
            RaviaStatus::Ok
        );
        let final_stats = assert_headless_cache_counts(headless, 0, 0, 0);
        assert_eq!(
            (final_stats.resident_bytes, final_stats.atlas_allocated),
            (0, 0)
        );

        let mut detached_handles = [RaviaImageHandle::NONE; 4];
        let mut detached_len = 0_u32;
        assert_eq!(
            ravia_context_drain_evicted_images(
                ctx_b,
                detached_handles.as_mut_ptr(),
                4,
                &raw mut detached_len,
            ),
            RaviaStatus::Ok
        );
        assert_eq!(detached_len, 2);
        assert!(detached_handles[..2].contains(&tile_b));
        assert!(detached_handles[..2].contains(&hero_b));

        assert_eq!(ravia_context_destroy(ctx_b), RaviaStatus::Ok);
        assert_eq!(ravia_headless_destroy(headless), RaviaStatus::Ok);
    }
}

#[test]
fn display_none_root_produces_zero_layout_and_zero_paint() {
    use crate::abi::{STYLE_FLAG_DISPLAY_NONE, STYLE_FLAG_OVERLAY_PORTAL};

    let mut ctx: *mut RaviaContext = std::ptr::null_mut();
    // SAFETY: Valid out-pointer.
    assert_eq!(
        unsafe { ravia_context_create(&raw mut ctx) },
        RaviaStatus::Ok
    );

    let mut root_style = default_style();
    root_style.width = px_dim(200.0);
    root_style.height = px_dim(100.0);
    root_style.flags = STYLE_FLAG_DISPLAY_NONE;
    root_style.background = ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: 0xFF00_00FF,
    };

    let mut child_style = default_style();
    child_style.width = px_dim(80.0);
    child_style.height = px_dim(40.0);
    child_style.flags = STYLE_FLAG_OVERLAY_PORTAL;
    child_style.background = ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: 0x00FF_00FF,
    };

    let mut nodes_root_hidden = [make_node(0, root_style), make_node(0, child_style)];
    nodes_root_hidden[0].first_child_index = 1;
    nodes_root_hidden[0].child_count = 1;
    nodes_root_hidden[1].overlay_anchor_index = 0;

    let mut boxes = [LayoutBox::default(); 2];
    let packet = FramePacket {
        nodes: nodes_root_hidden.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: std::ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: 2,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    // SAFETY: Stack buffers outlive FFI call.
    assert_eq!(
        unsafe { ravia_layout_compute(ctx, &raw const packet) },
        RaviaStatus::Ok
    );
    assert!(boxes[0].width.abs() < 1e-3 && boxes[0].height.abs() < 1e-3);
    assert!(boxes[1].width.abs() < 1e-3 && boxes[1].height.abs() < 1e-3);

    let mut headless: *mut RaviaHeadless = std::ptr::null_mut();
    // SAFETY: All pointers outlive the FFI calls.
    unsafe {
        if ravia_headless_create(64, 64, &raw mut headless) == RaviaStatus::Ok
            && !headless.is_null()
        {
            let mut pixels = vec![0_u8; 64 * 64 * 4];
            let _ = render_headless_nodes(headless, ctx, &nodes_root_hidden, 64, 64, &mut pixels);
            assert!(pixels.chunks_exact(4).all(|px| px[0] < 30 && px[1] < 30));
            assert_eq!(ravia_headless_destroy(headless), RaviaStatus::Ok);
        }

        assert_eq!(ravia_context_destroy(ctx), RaviaStatus::Ok);
    }
}

#[test]
fn display_none_child_and_nested_overlay_suppressed() {
    use crate::abi::{STYLE_FLAG_DISPLAY_NONE, STYLE_FLAG_OVERLAY_PORTAL};

    let mut ctx: *mut RaviaContext = std::ptr::null_mut();
    // SAFETY: Valid out-pointer.
    assert_eq!(
        unsafe { ravia_context_create(&raw mut ctx) },
        RaviaStatus::Ok
    );

    let mut visible_root = default_style();
    visible_root.width = px_dim(200.0);
    visible_root.height = px_dim(100.0);
    visible_root.background = ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: 0x0000_00FF,
    };

    let mut hidden_box = default_style();
    hidden_box.width = px_dim(100.0);
    hidden_box.height = px_dim(100.0);
    hidden_box.flags = STYLE_FLAG_DISPLAY_NONE;
    hidden_box.background = ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: 0xFF00_00FF,
    };

    let mut nested_overlay = default_style();
    nested_overlay.width = px_dim(100.0);
    nested_overlay.height = px_dim(100.0);
    nested_overlay.flags = STYLE_FLAG_OVERLAY_PORTAL;
    nested_overlay.background = ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: 0xFF00_00FF,
    };

    let mut sibling = default_style();
    sibling.width = px_dim(50.0);
    sibling.height = px_dim(50.0);
    sibling.background = ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: 0x0000_FFFF,
    };

    let mut tree = [
        make_node(0, visible_root),
        make_node(0, hidden_box),
        make_node(0, nested_overlay),
        make_node(0, sibling),
    ];
    tree[0].first_child_index = 1;
    tree[0].child_count = 2;
    tree[1].first_child_index = 2;
    tree[1].child_count = 1;
    tree[1].next_sibling_index = 3;
    tree[2].overlay_anchor_index = 1;

    let mut boxes = [LayoutBox::default(); 4];
    let packet = FramePacket {
        nodes: tree.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: std::ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: 4,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    // SAFETY: Stack buffers outlive FFI call.
    assert_eq!(
        unsafe { ravia_layout_compute(ctx, &raw const packet) },
        RaviaStatus::Ok
    );
    assert!(boxes[1].width.abs() < 1e-3 && boxes[1].height.abs() < 1e-3);
    assert!(boxes[2].width.abs() < 1e-3 && boxes[2].height.abs() < 1e-3);
    assert!(boxes[3].x.abs() < 1e-3 && (boxes[3].width - 50.0).abs() < 1e-3);

    let mut headless: *mut RaviaHeadless = std::ptr::null_mut();
    // SAFETY: All pointers outlive the FFI calls.
    unsafe {
        if ravia_headless_create(64, 64, &raw mut headless) == RaviaStatus::Ok
            && !headless.is_null()
        {
            let mut pixels = vec![0_u8; 64 * 64 * 4];
            let _ = render_headless_nodes(headless, ctx, &tree, 64, 64, &mut pixels);
            let idx = (10 * 64 + 10) * 4;
            assert!(pixels[idx] < 30 && pixels[idx + 2] > 220);
            let right_idx = (10 * 64 + 55) * 4;
            assert!(pixels[right_idx] < 30);
            assert_eq!(ravia_headless_destroy(headless), RaviaStatus::Ok);
        }

        assert_eq!(ravia_context_destroy(ctx), RaviaStatus::Ok);
    }
}

#[test]
fn m4e_color_token_theme_opacity_visibility() {
    use crate::abi::THEME_ALPHA_SCALE_FLAG;

    let accent_full = ColorToken {
        palette_index: 9,
        reserved: 0,
        literal_rgba8: 0,
    };
    let accent_half = ColorToken {
        palette_index: 9,
        reserved: 0,
        literal_rgba8: THEME_ALPHA_SCALE_FLAG | 128,
    };
    let accent_zero = ColorToken {
        palette_index: 9,
        reserved: 0,
        literal_rgba8: THEME_ALPHA_SCALE_FLAG,
    };
    let custom_full = ColorToken {
        palette_index: 24,
        reserved: 0,
        literal_rgba8: 0,
    };
    let custom_zero = ColorToken {
        palette_index: 24,
        reserved: 0,
        literal_rgba8: THEME_ALPHA_SCALE_FLAG,
    };

    assert!(accent_full.is_visible());
    assert!(accent_half.is_visible());
    assert!(!accent_zero.is_visible());
    assert!(custom_full.is_visible());
    assert!(!custom_zero.is_visible());
}

#[test]
fn m4e_color_token_theme_opacity_and_custom_slot_headless_pixels() {
    use crate::abi::{ThemePalette, THEME_ALPHA_SCALE_FLAG};

    let accent_half = ColorToken {
        palette_index: 9,
        reserved: 0,
        literal_rgba8: THEME_ALPHA_SCALE_FLAG | 128,
    };
    let custom_full = ColorToken {
        palette_index: 24,
        reserved: 0,
        literal_rgba8: 0,
    };

    let mut ctx: *mut RaviaContext = std::ptr::null_mut();
    // SAFETY: Valid out-pointer.
    assert_eq!(
        unsafe { ravia_context_create(&raw mut ctx) },
        RaviaStatus::Ok
    );
    assert!(!ctx.is_null());

    let mut root_style = default_style();
    root_style.direction = 0; // Row
    root_style.width = px_dim(64.0);
    root_style.height = px_dim(64.0);
    root_style.background = ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: 0x0000_00FF,
    };

    let mut half_accent_box = default_style();
    half_accent_box.width = px_dim(32.0);
    half_accent_box.height = px_dim(64.0);
    half_accent_box.background = accent_half;

    let mut custom_slot_box = default_style();
    custom_slot_box.width = px_dim(32.0);
    custom_slot_box.height = px_dim(64.0);
    custom_slot_box.background = custom_full;

    let mut tree = [
        make_node(0, root_style),
        make_node(0, half_accent_box),
        make_node(0, custom_slot_box),
    ];
    tree[0].first_child_index = 1;
    tree[0].child_count = 2;
    tree[1].next_sibling_index = 2;

    let mut headless: *mut RaviaHeadless = std::ptr::null_mut();
    // SAFETY: Stack buffers and handles outlive all FFI calls.
    unsafe {
        if ravia_headless_create(64, 64, &raw mut headless) == RaviaStatus::Ok
            && !headless.is_null()
        {
            let mut pixels = vec![0_u8; 64 * 64 * 4];
            let stats = render_headless_nodes(headless, ctx, &tree, 64, 64, &mut pixels);
            assert!(stats.draw_calls >= 1);

            let mut palette_a = ThemePalette::default();
            palette_a.colors[9] = [1.0, 0.0, 0.0, 1.0]; // Accent = solid red
            palette_a.colors[24] = [0.0, 1.0, 0.5, 1.0]; // Custom slot 24 = bright teal
            let mut swap_stats = RaviaRenderStats::default();
            assert_eq!(
                ravia_headless_set_theme_and_redraw_rgba8(
                    headless,
                    &raw const palette_a,
                    pixels.as_mut_ptr(),
                    u32::try_from(pixels.len()).unwrap_or(0),
                    &raw mut swap_stats,
                ),
                RaviaStatus::Ok
            );

            // Left half: accent red @ ~50% opacity blended over black background.
            let left = (32 * 64 + 16) * 4;
            assert!(
                pixels[left] >= 90 && pixels[left] <= 170 && pixels[left + 1] < 20,
                "expected ~50% blended red pixel, got {:?}",
                &pixels[left..left + 4]
            );

            // Right half: custom slot 24 bright teal.
            let right = (32 * 64 + 48) * 4;
            assert!(
                pixels[right] < 20 && pixels[right + 1] > 220 && pixels[right + 2] >= 100,
                "expected custom slot 24 teal pixel, got {:?}",
                &pixels[right..right + 4]
            );

            // O(1) theme palette swap on custom slot 24 to bright blue without rebuilding nodes.
            let mut palette_b = palette_a;
            palette_b.colors[24] = [0.0, 0.25, 1.0, 1.0];
            assert_eq!(
                ravia_headless_set_theme_and_redraw_rgba8(
                    headless,
                    &raw const palette_b,
                    pixels.as_mut_ptr(),
                    u32::try_from(pixels.len()).unwrap_or(0),
                    &raw mut swap_stats,
                ),
                RaviaStatus::Ok
            );
            assert!(
                pixels[right] < 20 && pixels[right + 2] > 220,
                "expected swapped custom slot 24 blue pixel, got {:?}",
                &pixels[right..right + 4]
            );

            assert_eq!(ravia_headless_destroy(headless), RaviaStatus::Ok);
        }

        assert_eq!(ravia_context_destroy(ctx), RaviaStatus::Ok);
    }
}

#[test]
fn image_decode_fit_asymmetric_bounds_svg_no_upscale_and_png_rgba8() {
    use crate::ffi_m5a2::ravia_image_decode_fit;
    use crate::image_decode::{
        compute_subsampled_size_fit, DECODER_MODE_AUTO, DECODER_MODE_PURE_RUST,
    };

    assert_eq!(
        compute_subsampled_size_fit(400, 200, 160, 120, 0),
        (160, 80)
    );
    assert_eq!(compute_subsampled_size_fit(400, 200, 0, 50, 0), (100, 50));
    assert_eq!(
        compute_subsampled_size_fit(400, 200, 1000, 1000, 0),
        (400, 200)
    );
    assert_eq!(
        compute_subsampled_size_fit(400, 200, 200, 200, 100),
        (100, 50)
    );
    assert_eq!(compute_subsampled_size_fit(0, 200, 100, 100, 100), (0, 200));

    let mut raw_rgba = vec![0_u8; 400 * 200 * 4];
    for px in raw_rgba.chunks_exact_mut(4) {
        px.copy_from_slice(&[40, 180, 90, 255]);
    }
    let png = encode_test_png(400, 200, png::ColorType::Rgba, &raw_rgba);
    unsafe {
        // Null pointer safety.
        assert_eq!(
            ravia_image_decode_fit(
                std::ptr::null(),
                0,
                160,
                120,
                0,
                DECODER_MODE_PURE_RUST,
                std::ptr::null_mut(),
                std::ptr::null_mut()
            ),
            RaviaStatus::NullPointer
        );

        for mode in [DECODER_MODE_PURE_RUST, DECODER_MODE_AUTO] {
            let mut decoded_ptr = std::ptr::null_mut();
            let mut info = RaviaDecodedImageInfo::default();
            assert_eq!(
                ravia_image_decode_fit(
                    png.as_ptr(),
                    png.len(),
                    160,
                    120,
                    0,
                    mode,
                    &raw mut decoded_ptr,
                    &raw mut info
                ),
                RaviaStatus::Ok
            );
            assert!(!decoded_ptr.is_null());
            assert_eq!((info.natural_width, info.natural_height), (400, 200));
            assert!(info.decoded_width <= 160 && info.decoded_height <= 120);
            assert_eq!((info.decoded_width, info.decoded_height), (160, 80));
            assert_eq!(ravia_decoded_image_free(decoded_ptr), RaviaStatus::Ok);
        }

        // Height-only ceiling on landscape PNG.
        let mut decoded_ptr = std::ptr::null_mut();
        let mut info = RaviaDecodedImageInfo::default();
        assert_eq!(
            ravia_image_decode_fit(
                png.as_ptr(),
                png.len(),
                0,
                50,
                0,
                DECODER_MODE_PURE_RUST,
                &raw mut decoded_ptr,
                &raw mut info
            ),
            RaviaStatus::Ok
        );
        assert_eq!((info.decoded_width, info.decoded_height), (100, 50));
        assert_eq!(ravia_decoded_image_free(decoded_ptr), RaviaStatus::Ok);
    }
}

#[test]
fn image_decode_fit_svg_asymmetric_and_high_res() {
    use crate::ffi_m5a2::ravia_image_decode_fit;
    use crate::image_decode::DECODER_MODE_AUTO;

    unsafe {
        // SVG fit payload through ravia_image_decode_fit.
        let svg = br##"<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 200 100"><rect width="200" height="100" fill="#20a0ff"/></svg>"##;
        let mut svg_ptr = std::ptr::null_mut();
        let mut svg_info = RaviaDecodedImageInfo::default();
        assert_eq!(
            ravia_image_decode_fit(
                svg.as_ptr(),
                svg.len(),
                80,
                100,
                0,
                DECODER_MODE_AUTO,
                &raw mut svg_ptr,
                &raw mut svg_info
            ),
            RaviaStatus::Ok
        );
        assert!(!svg_ptr.is_null());
        assert!(svg_info.decoded_width <= 80 && svg_info.decoded_height <= 100);
        assert_eq!((svg_info.decoded_width, svg_info.decoded_height), (80, 40));
        // Explicit SVG width > 2048 when max_edge_px == 0 must not be silently truncated to 2048.
        let mut svg_hi_ptr = std::ptr::null_mut();
        let mut svg_hi_info = RaviaDecodedImageInfo::default();
        assert_eq!(
            ravia_image_decode_fit(
                svg.as_ptr(),
                svg.len(),
                3000,
                0,
                0,
                DECODER_MODE_AUTO,
                &raw mut svg_hi_ptr,
                &raw mut svg_hi_info
            ),
            RaviaStatus::Ok
        );
        assert_eq!(
            (svg_hi_info.decoded_width, svg_hi_info.decoded_height),
            (3000, 1500)
        );
        assert_eq!(ravia_decoded_image_free(svg_hi_ptr), RaviaStatus::Ok);
        assert_eq!(ravia_decoded_image_free(svg_ptr), RaviaStatus::Ok);
    }
}

#[test]
fn headless_adaptive_bucketed_atlas_initial_4mib_growth_to_16mib_and_budget_guard() {
    const IMAGE_ATLAS_INITIAL_BYTES: u64 = 1024 * 1024 * 4;
    const IMAGE_ATLAS_DIM: u32 = 2048;

    let mut ctx_ptr = std::ptr::null_mut();
    let mut headless_ptr = std::ptr::null_mut();
    unsafe {
        assert_eq!(ravia_context_create(&raw mut ctx_ptr), RaviaStatus::Ok);
        assert_eq!(
            ravia_headless_create(320, 240, &raw mut headless_ptr),
            RaviaStatus::Ok
        );

        let mut root_style = default_style();
        root_style.width = px_dim(320.0);
        root_style.height = px_dim(240.0);

        // 1. First small tile allocates the initial 1024x1024 (4 MiB) shelf atlas, not 16 MiB.
        let first_handle = stage_solid_png(ctx_ptr, 240, 240, [220, 40, 40, 255], 256);
        let mut tile_st = default_style();
        tile_st.width = px_dim(10.0);
        tile_st.height = px_dim(10.0);
        let mut nodes_f1 = vec![
            make_linked_node(0, 1, NONE_INDEX, 1, root_style),
            make_image_node(first_handle, NONE_INDEX, tile_st),
        ];
        let mut pixels = vec![0_u8; 320 * 240 * 4];
        let _ = render_headless_nodes(headless_ptr, ctx_ptr, &nodes_f1, 320, 240, &mut pixels);

        let mut stats = RaviaImageCacheStats::default();
        assert_eq!(
            ravia_headless_get_image_cache_stats(headless_ptr, &raw mut stats),
            RaviaStatus::Ok
        );
        assert_eq!(stats.atlas_allocated, 1);
        assert_eq!(stats.resident_bytes, IMAGE_ATLAS_INITIAL_BYTES);
        assert_eq!(stats.atlas_image_count, 1);

        // 2. Stage 19 more 240x240 tiles (20 total > 16 slots in 1024x1024) on one frame so
        // BucketedAtlasAllocator grows in-place to 2048x2048 (16 MiB) while preserving tile #1's pixels.
        let mut handles = vec![first_handle];
        for i in 1..20_u8 {
            let color = if i == 19 {
                [30, 60, 230, 255]
            } else {
                [40, 180, 60, 255]
            };
            handles.push(stage_solid_png(ctx_ptr, 240, 240, color, 256));
        }

        nodes_f1.clear();
        nodes_f1.push(make_linked_node(
            0,
            1,
            NONE_INDEX,
            handles.len() as u32,
            root_style,
        ));
        for (idx, &handle) in handles.iter().enumerate() {
            let next = if idx + 1 < handles.len() {
                (idx + 2) as u32
            } else {
                NONE_INDEX
            };
            nodes_f1.push(make_image_node(handle, next, tile_st));
        }
        let _ = render_headless_nodes(headless_ptr, ctx_ptr, &nodes_f1, 320, 240, &mut pixels);

        assert_eq!(
            ravia_headless_get_image_cache_stats(headless_ptr, &raw mut stats),
            RaviaStatus::Ok
        );
        assert_eq!(stats.atlas_allocated, 1);
        assert_eq!(
            stats.resident_bytes,
            u64::from(IMAGE_ATLAS_DIM) * u64::from(IMAGE_ATLAS_DIM) * 4
        );
        assert_eq!(stats.atlas_image_count, 20);

        // Verify pre-growth tile #0 (red at x=5, y=5) and post-growth tile #19 (blue at x=195, y=5)
        // both render accurately after GPU copy_texture_to_texture + 0.5x UV rescaling.
        let first_px = &pixels[(5 * 320 + 5) * 4..][..4];
        assert!(
            first_px[0] > 200 && first_px[1] < 60 && first_px[2] < 60,
            "pre-growth tile #0 corrupted after atlas growth: {first_px:?}"
        );
        let last_px = &pixels[(5 * 320 + 195) * 4..][..4];
        assert!(
            last_px[0] < 60 && last_px[1] < 90 && last_px[2] > 200,
            "post-growth tile #19 unexpected color: {last_px:?}"
        );

        assert_eq!(ravia_headless_destroy(headless_ptr), RaviaStatus::Ok);
        assert_eq!(ravia_context_destroy(ctx_ptr), RaviaStatus::Ok);
    }
}

#[test]
fn headless_adaptive_bucketed_atlas_budget_guard_preserves_standalone() {
    const IMAGE_ATLAS_INITIAL_BYTES: u64 = 1024 * 1024 * 4;

    unsafe {
        // With an 8 MiB budget (< 16 MiB), overflowing 1024x1024 must evict stale atlas tiles
        // inside 1024x1024 without growing to 16 MiB or evicting an unpinned standalone hero.
        let mut root_style = default_style();
        root_style.width = px_dim(320.0);
        root_style.height = px_dim(240.0);
        let mut tile_st = default_style();
        tile_st.width = px_dim(10.0);
        tile_st.height = px_dim(10.0);
        let mut pixels = vec![0_u8; 320 * 240 * 4];
        let mut stats = RaviaImageCacheStats::default();

        let mut tight_ctx = std::ptr::null_mut();
        let mut tight_headless = std::ptr::null_mut();
        assert_eq!(ravia_context_create(&raw mut tight_ctx), RaviaStatus::Ok);
        assert_eq!(
            ravia_headless_create(320, 240, &raw mut tight_headless),
            RaviaStatus::Ok
        );
        assert_eq!(
            ravia_headless_set_image_cache_budget(tight_headless, 8 * 1024 * 1024),
            RaviaStatus::Ok
        );

        // Frame 1: 12 atlas tiles + 1 standalone 300x300 hero (360 KiB) under 8 MiB budget.
        let hero_h = stage_solid_png(tight_ctx, 300, 300, [180, 30, 180, 255], 512);
        let mut batch_a = vec![make_linked_node(0, 1, NONE_INDEX, 13, root_style)];
        for i in 0..12_u32 {
            let h = stage_solid_png(tight_ctx, 240, 240, [200, 100, 40, 255], 256);
            batch_a.push(make_image_node(h, i + 2, tile_st));
        }
        batch_a.push(make_image_node(hero_h, NONE_INDEX, tile_st));
        let _ = render_headless_nodes(tight_headless, tight_ctx, &batch_a, 320, 240, &mut pixels);

        // Frame 2: 8 new tiles (> 16 total with batch_a) -> rejected growth must NOT evict the unpinned standalone hero!
        let mut batch_b = vec![make_linked_node(0, 1, NONE_INDEX, 8, root_style)];
        for i in 0..8_u32 {
            let h = stage_solid_png(tight_ctx, 240, 240, [40, 120, 210, 255], 256);
            batch_b.push(make_image_node(
                h,
                if i + 1 < 8 { i + 2 } else { NONE_INDEX },
                tile_st,
            ));
        }
        let _ = render_headless_nodes(tight_headless, tight_ctx, &batch_b, 320, 240, &mut pixels);

        assert_eq!(
            ravia_headless_get_image_cache_stats(tight_headless, &raw mut stats),
            RaviaStatus::Ok
        );
        assert_eq!(stats.atlas_allocated, 1);
        assert_eq!(stats.standalone_image_count, 1);
        assert_eq!(
            stats.resident_bytes,
            IMAGE_ATLAS_INITIAL_BYTES + (300 * 300 * 4)
        );

        assert_eq!(ravia_headless_destroy(tight_headless), RaviaStatus::Ok);
        assert_eq!(ravia_context_destroy(tight_ctx), RaviaStatus::Ok);
    }
}
