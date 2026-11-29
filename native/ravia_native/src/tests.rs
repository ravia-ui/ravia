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
        node_count: 2,
        utf8_byte_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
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
        node_count: 1,
        utf8_byte_count: 2,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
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
        node_count: 4,
        utf8_byte_count: text.len() as u32,
        root_node_index: 0,
        logical_width: 320.0,
        logical_height: 200.0,
        dpi_scale: 1.0,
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
        node_count: 4,
        utf8_byte_count: text.len() as u32,
        root_node_index: 0,
        logical_width: 400.0,
        logical_height: 300.0,
        dpi_scale: 2.0,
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
        node_count: 0,
        utf8_byte_count: 0,
        root_node_index: NONE_INDEX,
        logical_width: 400.0,
        logical_height: 300.0,
        dpi_scale: 1.0,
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
    assert_eq!(atlas.width(), 1024);
    assert_eq!(atlas.height(), 1024);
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
        node_count: nodes.len() as u32,
        utf8_byte_count: 0,
        root_node_index: 0,
        logical_width: 160.0,
        logical_height: 120.0,
        dpi_scale: 1.0,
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
        node_count: 1,
        utf8_byte_count: 0,
        root_node_index: 0,
        logical_width: 32.0,
        logical_height: 32.0,
        dpi_scale: 1.0,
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
        node_count: 1,
        utf8_byte_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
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
        node_count: 3,
        utf8_byte_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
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
        node_count: 130,
        utf8_byte_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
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
        node_count: 2,
        utf8_byte_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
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
        node_count: 2,
        utf8_byte_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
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
        node_count: 1,
        utf8_byte_count: txt.len() as u32,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 2.0,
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
        node_count: 3,
        utf8_byte_count: text.len() as u32,
        root_node_index: 0,
        logical_width: 240.0,
        logical_height: 120.0,
        dpi_scale: 1.0,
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
    for _ in 0..15 {
        assert!(tight_ctx.atlas_mut().reserve_test_space(1024, 64));
    }
    assert!(tight_ctx.atlas_mut().reserve_test_space(920, 64));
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
            node_count: 4,
            utf8_byte_count: text.len() as u32,
            root_node_index: 0,
            logical_width: 160.0,
            logical_height: 120.0,
            dpi_scale: 1.0,
        };
        let mut palette = ThemePalette::default();
        palette.colors[1] = [0.1, 0.12, 0.16, 1.0];
        palette.colors[2] = [0.2, 0.25, 0.35, 1.0];
        palette.colors[6] = [0.95, 0.96, 0.98, 1.0];

        // SAFETY: Live handles and valid stack structures.
        unsafe {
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
        node_count: 1,
        utf8_byte_count: 0,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 200.0,
        dpi_scale: 1.0,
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
        node_count: 4,
        utf8_byte_count: 0,
        root_node_index: 0,
        logical_width: 120.0,
        logical_height: 80.0,
        dpi_scale: 1.0,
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
        node_count: 4,
        utf8_byte_count: 0,
        root_node_index: 0,
        logical_width: 160.0,
        logical_height: 120.0,
        dpi_scale: 1.0,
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
