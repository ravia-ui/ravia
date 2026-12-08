//! Unit, FFI validation, zero-`taffy`-relayout cache, and headless GPU pixel tests for M4a.2
//! post-layout `VisualEffect` side-table transforms, hierarchical opacity, and `animate-spin` rotation.

use std::f32::consts::{FRAC_PI_2, FRAC_PI_4};
use std::ptr;

use crate::abi::{
    validate_frame_packet, ColorToken, Corners, Dimension, DimensionUnit, Edges, ElementNode,
    FramePacket, LayoutBox, RaviaStatus, Style, ThemePalette, ELEMENT_KIND_CONTAINER,
    ELEMENT_KIND_NATIVE_HOST, ELEMENT_KIND_TEXT, LITERAL_PALETTE_SENTINEL, NONE_INDEX,
    STYLE_FLAG_OVERLAY_PORTAL,
};
use crate::abi_visual::{VisualEffect, MAX_VISUAL_EFFECTS, STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT};
use crate::gpu::RaviaHeadless;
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
        // Intentional `NaN` auto insets matching C# `Style.Default` to verify canonical `LayoutCache`.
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

fn literal(rgba8: u32) -> ColorToken {
    ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: rgba8,
    }
}

fn node_container(style: Style) -> ElementNode {
    ElementNode {
        kind: ELEMENT_KIND_CONTAINER,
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

#[test]
fn visual_effect_validation_rejects_malformed_packets() {
    // 1. Empty node_count with null visual_effects + count > 0 must fail before early return.
    let bad_empty = FramePacket {
        nodes: ptr::null(),
        layout_boxes_out: ptr::null_mut(),
        utf8_bytes: ptr::null(),
        visual_effects: ptr::null(),
        node_count: 0,
        utf8_byte_count: 0,
        visual_effect_count: 1,
        root_node_index: NONE_INDEX,
        logical_width: 100.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let res = unsafe { validate_frame_packet(&raw const bad_empty) };
    assert_eq!(res.err(), Some(RaviaStatus::NullPointer));

    // 2. Count exceeding MAX_VISUAL_EFFECTS must fail with InvalidPacket.
    let dummy_fx = VisualEffect::IDENTITY;
    let over_cap = FramePacket {
        visual_effects: &raw const dummy_fx,
        visual_effect_count: (MAX_VISUAL_EFFECTS as u32) + 1,
        ..bad_empty
    };
    let res2 = unsafe { validate_frame_packet(&raw const over_cap) };
    assert_eq!(res2.err(), Some(RaviaStatus::InvalidPacket));

    // 3. Node referencing VisualEffectIndex > visual_effect_count must fail with InvalidPacket.
    let mut style = default_style();
    style.flags = 2 << STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT;
    let nodes = [node_container(style)];
    let mut boxes = [LayoutBox::default()];
    let effects = [VisualEffect::IDENTITY];
    let bad_index = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: ptr::null(),
        visual_effects: effects.as_ptr(),
        node_count: 1,
        utf8_byte_count: 0,
        visual_effect_count: 1,
        root_node_index: 0,
        logical_width: 100.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let res3 = unsafe { validate_frame_packet(&raw const bad_index) };
    assert_eq!(res3.err(), Some(RaviaStatus::InvalidPacket));

    // 4. Overlapping visual_effects and layout_boxes_out must fail with InvalidPacket.
    let mut shared_buf = [0_u64; 8];
    let overlap_pkt = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: shared_buf.as_mut_ptr().cast::<LayoutBox>(),
        utf8_bytes: ptr::null(),
        visual_effects: shared_buf.as_ptr().cast::<VisualEffect>(),
        node_count: 1,
        utf8_byte_count: 0,
        visual_effect_count: 1,
        root_node_index: 0,
        logical_width: 100.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let res4 = unsafe { validate_frame_packet(&raw const overlap_pkt) };
    assert_eq!(res4.err(), Some(RaviaStatus::InvalidPacket));
}

#[test]
fn layout_cache_skips_taffy_on_visual_only_motion_and_invalidates_on_layout_change() {
    let mut ctx = RaviaContext::new();
    let mut style = default_style();
    style.width = px(120.0);
    style.height = px(48.0);
    style.background = literal(0xFF00_00FF);
    style.flags = 1 << STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT;

    let mut nodes = [node_container(style)];
    let mut boxes = [LayoutBox::default()];
    let mut effects = [VisualEffect::IDENTITY];

    for frame in 0..60_u32 {
        let f = frame as f32;
        effects[0].translate_x = f * 0.5;
        effects[0].scale_x = f.mul_add(-0.001, 1.0);
        effects[0].opacity = f.mul_add(-0.005, 1.0);
        effects[0].rotation_radians = f * 0.1;
        nodes[0].style.background = literal(0xFF00_00FF - (frame << 24));
        nodes[0].style.border_radius.top_left = f * 0.1;
        nodes[0].style.shadow_blur = f * 0.2;

        let pkt = FramePacket {
            nodes: nodes.as_ptr(),
            layout_boxes_out: boxes.as_mut_ptr(),
            utf8_bytes: ptr::null(),
            visual_effects: effects.as_ptr(),
            node_count: 1,
            utf8_byte_count: 0,
            visual_effect_count: 1,
            root_node_index: 0,
            logical_width: 300.0,
            logical_height: 200.0,
            dpi_scale: 2.0,
            frame_flags: 0,
            ..FramePacket::empty()
        };
        let mut validated = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid");
        ctx.compute_layout(&mut validated).expect("layout ok");
        assert!((boxes[0].width - 120.0).abs() < 0.01);
        assert!((boxes[0].height - 48.0).abs() < 0.01);
    }
    assert_eq!(ctx.layout_solve_count(), 1);

    nodes[0].style.width = px(150.0);
    let pkt2 = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: ptr::null(),
        visual_effects: effects.as_ptr(),
        node_count: 1,
        utf8_byte_count: 0,
        visual_effect_count: 1,
        root_node_index: 0,
        logical_width: 300.0,
        logical_height: 200.0,
        dpi_scale: 2.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let mut validated2 = unsafe { validate_frame_packet(&raw const pkt2) }.expect("valid");
    ctx.compute_layout(&mut validated2).expect("layout ok");
    assert_eq!(ctx.layout_solve_count(), 2);
    assert!((boxes[0].width - 150.0).abs() < 0.01);
}

#[test]
fn layout_cache_distinguishes_text_slice_boundaries() {
    let mut ctx = RaviaContext::new();
    let mut root = node_container(default_style());
    root.first_child_index = 1;
    root.child_count = 2;
    let mut t1 = node_container(default_style());
    t1.kind = ELEMENT_KIND_TEXT;
    t1.next_sibling_index = 2;
    t1.text_utf8_offset = 0;
    t1.text_utf8_length = 2;
    let mut t2 = node_container(default_style());
    t2.kind = ELEMENT_KIND_TEXT;
    t2.text_utf8_offset = 2;
    t2.text_utf8_length = 1;

    let mut text_nodes = [root, t1, t2];
    let mut text_boxes = [LayoutBox::default(); 3];
    let utf8 = b"abc";
    let tp1 = FramePacket {
        nodes: text_nodes.as_ptr(),
        layout_boxes_out: text_boxes.as_mut_ptr(),
        utf8_bytes: utf8.as_ptr(),
        visual_effects: ptr::null(),
        node_count: 3,
        utf8_byte_count: 3,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 300.0,
        logical_height: 200.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let mut vtp1 = unsafe { validate_frame_packet(&raw const tp1) }.expect("valid");
    ctx.compute_layout(&mut vtp1).expect("layout ok");
    assert_eq!(ctx.layout_solve_count(), 1);

    text_nodes[1].text_utf8_length = 1;
    text_nodes[2].text_utf8_offset = 1;
    text_nodes[2].text_utf8_length = 2;
    let tp2 = FramePacket {
        nodes: text_nodes.as_ptr(),
        layout_boxes_out: text_boxes.as_mut_ptr(),
        utf8_bytes: utf8.as_ptr(),
        visual_effects: ptr::null(),
        node_count: 3,
        utf8_byte_count: 3,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 300.0,
        logical_height: 200.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let mut vtp2 = unsafe { validate_frame_packet(&raw const tp2) }.expect("valid");
    ctx.compute_layout(&mut vtp2).expect("layout ok");
    assert_eq!(ctx.layout_solve_count(), 2);
}

fn pixel_at(rgba: &[u8], width: u32, x: u32, y: u32) -> [u8; 4] {
    let idx = ((y * width + x) * 4) as usize;
    [rgba[idx], rgba[idx + 1], rgba[idx + 2], rgba[idx + 3]]
}

#[test]
fn headless_gpu_renders_translate_hierarchical_opacity_and_culls_overlay() {
    let mut headless = RaviaHeadless::create(100, 100).expect("headless init");
    let mut ctx = RaviaContext::new();
    let palette = ThemePalette::default();
    headless.set_theme(&palette);
    let mut rgba = vec![0_u8; 100 * 100 * 4];

    let mut root_s = default_style();
    root_s.width = px(100.0);
    root_s.height = px(100.0);
    root_s.flags = 1 << STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT;
    let mut root = node_container(root_s);
    root.first_child_index = 1;
    root.child_count = 1;

    let mut child_s = default_style();
    child_s.width = px(20.0);
    child_s.height = px(20.0);
    child_s.background = literal(0xFF00_00FF);
    child_s.flags = 2 << STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT;
    let child = node_container(child_s);

    let nodes = [root, child];
    let mut boxes = [LayoutBox::default(); 2];
    let effects = [
        VisualEffect {
            translate_x: 20.0,
            translate_y: 10.0,
            opacity: 0.5,
            ..VisualEffect::IDENTITY
        },
        VisualEffect {
            opacity: 0.5,
            ..VisualEffect::IDENTITY
        },
    ];
    let pkt = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: ptr::null(),
        visual_effects: effects.as_ptr(),
        node_count: 2,
        utf8_byte_count: 0,
        visual_effect_count: 2,
        root_node_index: 0,
        logical_width: 100.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let mut validated = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid");
    headless
        .render_rgba8(&mut ctx, &mut validated, Some(&mut rgba))
        .expect("render ok");

    // Original untranslated (5, 5) is transparent; translated (25, 15) blends premultiplied alpha 0.25 (~64).
    assert_eq!(pixel_at(&rgba, 100, 5, 5)[3], 0);
    let hit = pixel_at(&rgba, 100, 25, 15);
    assert!((i32::from(hit[0]) - 64).abs() <= 4);
    assert!((i32::from(hit[3]) - 64).abs() <= 4);

    // Opacity 0 parent culls nested OverlayPortal child cleanly.
    let mut ov_s = default_style();
    ov_s.width = px(50.0);
    ov_s.height = px(50.0);
    ov_s.background = literal(0x0000_FFFF);
    ov_s.flags = STYLE_FLAG_OVERLAY_PORTAL;
    let ov_nodes = [root, node_container(ov_s)];
    let ov_effects = [VisualEffect {
        opacity: 0.0,
        ..VisualEffect::IDENTITY
    }];
    let ov_pkt = FramePacket {
        nodes: ov_nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: ptr::null(),
        visual_effects: ov_effects.as_ptr(),
        node_count: 2,
        utf8_byte_count: 0,
        visual_effect_count: 1,
        root_node_index: 0,
        logical_width: 100.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let mut validated_ov = unsafe { validate_frame_packet(&raw const ov_pkt) }.expect("valid");
    headless
        .render_rgba8(&mut ctx, &mut validated_ov, Some(&mut rgba))
        .expect("render ok");
    assert!(rgba.iter().all(|&b| b == 0));
}

#[test]
fn headless_gpu_renders_bit_exact_90_and_45_degree_rotation() {
    let mut headless = RaviaHeadless::create(100, 100).expect("headless init");
    let mut ctx = RaviaContext::new();
    let palette = ThemePalette::default();
    headless.set_theme(&palette);
    let mut rgba = vec![0_u8; 100 * 100 * 4];

    let mut bg = default_style();
    bg.width = px(100.0);
    bg.height = px(100.0);
    let mut rot_root = node_container(bg);
    rot_root.first_child_index = 1;
    rot_root.child_count = 1;

    let mut bar_s = default_style();
    bar_s.position = 1;
    bar_s.inset = Edges {
        top: 45.0,
        left: 30.0,
        right: f32::NAN,
        bottom: f32::NAN,
    };
    bar_s.width = px(40.0);
    bar_s.height = px(10.0);
    bar_s.background = literal(0x00FF_00FF);
    bar_s.flags = 1 << STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT;
    let rot_nodes = [rot_root, node_container(bar_s)];
    let mut rot_boxes = [LayoutBox::default(); 2];

    // 90 degrees turns horizontal 40x10 bar into vertical 10x40 bar.
    let rot_effects = [VisualEffect {
        rotation_radians: FRAC_PI_2,
        ..VisualEffect::IDENTITY
    }];
    let rot_pkt = FramePacket {
        nodes: rot_nodes.as_ptr(),
        layout_boxes_out: rot_boxes.as_mut_ptr(),
        utf8_bytes: ptr::null(),
        visual_effects: rot_effects.as_ptr(),
        node_count: 2,
        utf8_byte_count: 0,
        visual_effect_count: 1,
        root_node_index: 0,
        logical_width: 100.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let mut validated_rot = unsafe { validate_frame_packet(&raw const rot_pkt) }.expect("valid");
    headless
        .render_rgba8(&mut ctx, &mut validated_rot, Some(&mut rgba))
        .expect("render ok");
    assert!(pixel_at(&rgba, 100, 50, 34)[1] > 240);
    assert!(pixel_at(&rgba, 100, 50, 66)[1] > 240);
    assert_eq!(pixel_at(&rgba, 100, 34, 50)[3], 0);

    // 45 degrees hits diagonal (60, 60) while missing (65, 50).
    let diag_effects = [VisualEffect {
        rotation_radians: FRAC_PI_4,
        ..VisualEffect::IDENTITY
    }];
    let diag_pkt = FramePacket {
        visual_effects: diag_effects.as_ptr(),
        ..rot_pkt
    };
    let mut validated_diag = unsafe { validate_frame_packet(&raw const diag_pkt) }.expect("valid");
    headless
        .render_rgba8(&mut ctx, &mut validated_diag, Some(&mut rgba))
        .expect("render ok");
    assert!(pixel_at(&rgba, 100, 60, 60)[1] > 240);
    assert_eq!(pixel_at(&rgba, 100, 65, 50)[3], 0);
}

#[test]
fn headless_gpu_renders_180_degree_rotation_without_displacement() {
    let mut headless = RaviaHeadless::create(100, 100).expect("headless init");
    let mut ctx = RaviaContext::new();
    let palette = ThemePalette::default();
    headless.set_theme(&palette);
    let mut rgba = vec![0_u8; 100 * 100 * 4];

    let mut bg = default_style();
    bg.width = px(100.0);
    bg.height = px(100.0);
    let mut root = node_container(bg);
    root.first_child_index = 1;
    root.child_count = 1;

    // 40x20 box at (10, 10) with origin_x = 0.5, origin_y = 0.5 and 180° rotation stays centered at (30, 20),
    // covering [10..50, 10..30] (must NOT displace by +w, +h into [50..90, 30..50]).
    let mut quad_style = default_style();
    quad_style.position = 1;
    quad_style.inset = Edges {
        top: 10.0,
        left: 10.0,
        right: f32::NAN,
        bottom: f32::NAN,
    };
    quad_style.width = px(40.0);
    quad_style.height = px(20.0);
    quad_style.background = literal(0xFF00_00FF);
    quad_style.flags = 1 << STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT;
    let nodes = [root, node_container(quad_style)];
    let mut boxes = [LayoutBox::default(); 2];
    let fx_pi = [VisualEffect {
        rotation_radians: std::f32::consts::PI,
        ..VisualEffect::IDENTITY
    }];
    let pkt = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: ptr::null(),
        visual_effects: fx_pi.as_ptr(),
        node_count: 2,
        utf8_byte_count: 0,
        visual_effect_count: 1,
        root_node_index: 0,
        logical_width: 100.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let mut validated = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid");
    headless
        .render_rgba8(&mut ctx, &mut validated, Some(&mut rgba))
        .expect("render ok");
    assert!(pixel_at(&rgba, 100, 30, 20)[0] > 240);
    assert_eq!(pixel_at(&rgba, 100, 70, 40)[3], 0);

    // Composed 90° parent + 90° child = 180° around shared center (50, 50) must stay centered
    // as a horizontal 40x10 green bar covering [30..70, 45..55] without quadrant displacement.
    let mut rot_parent = default_style();
    rot_parent.width = px(100.0);
    rot_parent.height = px(100.0);
    rot_parent.flags = 1 << STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT;
    let mut comp_root = node_container(rot_parent);
    comp_root.first_child_index = 1;
    comp_root.child_count = 1;

    let mut comp_child = default_style();
    comp_child.position = 1;
    comp_child.inset = Edges {
        top: 45.0,
        left: 30.0,
        right: f32::NAN,
        bottom: f32::NAN,
    };
    comp_child.width = px(40.0);
    comp_child.height = px(10.0);
    comp_child.background = literal(0x00FF_00FF);
    comp_child.flags = 1 << STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT;
    let comp_nodes = [comp_root, node_container(comp_child)];
    let fx90 = [VisualEffect {
        rotation_radians: FRAC_PI_2,
        ..VisualEffect::IDENTITY
    }];
    let comp_pkt = FramePacket {
        nodes: comp_nodes.as_ptr(),
        visual_effects: fx90.as_ptr(),
        ..pkt
    };
    let mut validated_comp = unsafe { validate_frame_packet(&raw const comp_pkt) }.expect("valid");
    headless
        .render_rgba8(&mut ctx, &mut validated_comp, Some(&mut rgba))
        .expect("render ok");
    assert!(pixel_at(&rgba, 100, 34, 50)[1] > 240);
    assert!(pixel_at(&rgba, 100, 66, 50)[1] > 240);
    assert_eq!(pixel_at(&rgba, 100, 50, 34)[3], 0);
}

#[test]
fn headless_gpu_native_host_hole_punch_respects_partial_opacity() {
    let mut headless = RaviaHeadless::create(120, 120).expect("headless init");
    let mut ctx = RaviaContext::new();
    let palette = ThemePalette::default();
    headless.set_theme(&palette);
    let mut rgba = vec![0_u8; 120 * 120 * 4];

    // Root paints an opaque colored backdrop (R=200, G=100, B=50, A=255), with a child container
    // at opacity=0.5 wrapping a 40x40 NativeHost at (20, 20).
    let mut root_s = default_style();
    root_s.width = px(120.0);
    root_s.height = px(120.0);
    root_s.background = literal(0xC864_32FF);
    let mut root = node_container(root_s);
    root.first_child_index = 1;
    root.child_count = 1;

    let mut wrap_s = default_style();
    wrap_s.position = 1;
    wrap_s.inset = Edges {
        top: 20.0,
        left: 20.0,
        right: f32::NAN,
        bottom: f32::NAN,
    };
    wrap_s.width = px(40.0);
    wrap_s.height = px(40.0);
    wrap_s.flags = 1 << STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT;
    let mut wrap = node_container(wrap_s);
    wrap.first_child_index = 2;
    wrap.child_count = 1;

    let mut nh_s = default_style();
    nh_s.width = px(40.0);
    nh_s.height = px(40.0);
    let mut nh = node_container(nh_s);
    nh.kind = ELEMENT_KIND_NATIVE_HOST;

    let nodes = [root, wrap, nh];
    let mut boxes = [LayoutBox::default(); 3];
    let half_opacity = [VisualEffect {
        opacity: 0.5,
        ..VisualEffect::IDENTITY
    }];
    let pkt_half = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: ptr::null(),
        visual_effects: half_opacity.as_ptr(),
        node_count: 3,
        utf8_byte_count: 0,
        visual_effect_count: 1,
        root_node_index: 0,
        logical_width: 120.0,
        logical_height: 120.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let mut validated_half = unsafe { validate_frame_packet(&raw const pkt_half) }.expect("valid");
    headless
        .render_rgba8(&mut ctx, &mut validated_half, Some(&mut rgba))
        .expect("render ok");

    // Outside NativeHost: untouched opaque backdrop (200, 100, 50, 255).
    assert_eq!(pixel_at(&rgba, 120, 5, 5), [200, 100, 50, 255]);

    // Inside NativeHost at 50% opacity: premultiplied destination scaled by (1 - 0.5) = 0.5
    // -> ~(100, 50, 25, 128), so the OS compositor blends 50% backdrop + 50% underlay.
    let half_hit = pixel_at(&rgba, 120, 40, 40);
    assert!(
        (i32::from(half_hit[0]) - 100).abs() <= 4
            && (i32::from(half_hit[1]) - 50).abs() <= 4
            && (i32::from(half_hit[2]) - 25).abs() <= 4
            && (i32::from(half_hit[3]) - 128).abs() <= 4,
        "expected ~50% premultiplied hole-punch ~(100,50,25,128), got {half_hit:?}"
    );

    // At opacity=1.0: interior is fully punched to (0, 0, 0, 0).
    let full_opacity = [VisualEffect::IDENTITY];
    let pkt_full = FramePacket {
        visual_effects: full_opacity.as_ptr(),
        ..pkt_half
    };
    let mut validated_full = unsafe { validate_frame_packet(&raw const pkt_full) }.expect("valid");
    headless
        .render_rgba8(&mut ctx, &mut validated_full, Some(&mut rgba))
        .expect("render ok");
    assert_eq!(pixel_at(&rgba, 120, 40, 40), [0, 0, 0, 0]);
}

#[test]
fn headless_gpu_native_host_hole_punch_respects_rotated_ancestor() {
    let mut headless = RaviaHeadless::create(120, 120).expect("headless init");
    let mut ctx = RaviaContext::new();
    let palette = ThemePalette::default();
    headless.set_theme(&palette);
    let mut rgba = vec![0_u8; 120 * 120 * 4];

    // Under a 90° rotated 120x120 ancestor (center 60,60), a 40x20 NativeHost at (10,50)
    // (local center 30,60) moves to rotated center (60,30) with unrotated 40x20 hole [40..80, 20..40].
    let mut root_s = default_style();
    root_s.width = px(120.0);
    root_s.height = px(120.0);
    root_s.background = literal(0xC864_32FF);
    let mut root = node_container(root_s);
    root.first_child_index = 1;
    root.child_count = 1;

    let mut rot_wrap_s = default_style();
    rot_wrap_s.width = px(120.0);
    rot_wrap_s.height = px(120.0);
    rot_wrap_s.flags = 1 << STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT;
    let mut rot_wrap = node_container(rot_wrap_s);
    rot_wrap.first_child_index = 2;
    rot_wrap.child_count = 1;

    let mut rot_nh_s = default_style();
    rot_nh_s.position = 1;
    rot_nh_s.inset = Edges {
        top: 50.0,
        left: 10.0,
        right: f32::NAN,
        bottom: f32::NAN,
    };
    rot_nh_s.width = px(40.0);
    rot_nh_s.height = px(20.0);
    let mut rot_nh = node_container(rot_nh_s);
    rot_nh.kind = ELEMENT_KIND_NATIVE_HOST;

    let rot_nodes = [root, rot_wrap, rot_nh];
    let mut boxes = [LayoutBox::default(); 3];
    let rot90 = [VisualEffect {
        rotation_radians: FRAC_PI_2,
        ..VisualEffect::IDENTITY
    }];
    let pkt_rot = FramePacket {
        nodes: rot_nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: ptr::null(),
        visual_effects: rot90.as_ptr(),
        node_count: 3,
        utf8_byte_count: 0,
        visual_effect_count: 1,
        root_node_index: 0,
        logical_width: 120.0,
        logical_height: 120.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let mut validated_rot = unsafe { validate_frame_packet(&raw const pkt_rot) }.expect("valid");
    headless
        .render_rgba8(&mut ctx, &mut validated_rot, Some(&mut rgba))
        .expect("render ok");

    // Rotated center (60, 30) and horizontal extents (44, 30) / (76, 30) are punched; old (30, 60) is untouched backdrop.
    assert_eq!(pixel_at(&rgba, 120, 60, 30), [0, 0, 0, 0]);
    assert_eq!(pixel_at(&rgba, 120, 44, 30), [0, 0, 0, 0]);
    assert_eq!(pixel_at(&rgba, 120, 76, 30), [0, 0, 0, 0]);
    assert_eq!(pixel_at(&rgba, 120, 30, 60), [200, 100, 50, 255]);
}

#[test]
fn headless_gpu_native_host_hole_punch_not_culled_near_clip_edge_under_rotation() {
    let mut headless = RaviaHeadless::create(100, 100).expect("headless init");
    let mut ctx = RaviaContext::new();
    let palette = ThemePalette::default();
    headless.set_theme(&palette);
    let mut rgba = vec![0_u8; 100 * 100 * 4];

    // Root paints opaque backdrop; child clipper clips to [0..20, 0..100] (`overflow = 1`).
    // Inside clipper sits a 100x20 NativeHost at (0, 40) (center 50, 50) rotated 90°.
    // Its rotated AABB is [40..60, 0..100] (completely OUTSIDE clip [0..20, 0..100]),
    // while its unrotated underlay box [0..100, 40..60] DOES intersect clip at [0..20, 40..60].
    let mut root_s = default_style();
    root_s.width = px(100.0);
    root_s.height = px(100.0);
    root_s.background = literal(0xC864_32FF);
    let mut root = node_container(root_s);
    root.first_child_index = 1;
    root.child_count = 1;

    let mut clip_s = default_style();
    clip_s.width = px(20.0);
    clip_s.height = px(100.0);
    clip_s.overflow = 1; // OverflowMode::Clip
    let mut clipper = node_container(clip_s);
    clipper.first_child_index = 2;
    clipper.child_count = 1;

    let mut nh_s = default_style();
    nh_s.position = 1;
    nh_s.inset = Edges {
        top: 40.0,
        left: 0.0,
        right: f32::NAN,
        bottom: f32::NAN,
    };
    nh_s.width = px(100.0);
    nh_s.height = px(20.0);
    nh_s.flags = 1 << STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT;
    let mut nh = node_container(nh_s);
    nh.kind = ELEMENT_KIND_NATIVE_HOST;

    let nodes = [root, clipper, nh];
    let mut boxes = [LayoutBox::default(); 3];
    let rot90 = [VisualEffect {
        rotation_radians: FRAC_PI_2,
        ..VisualEffect::IDENTITY
    }];
    let pkt = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: ptr::null(),
        visual_effects: rot90.as_ptr(),
        node_count: 3,
        utf8_byte_count: 0,
        visual_effect_count: 1,
        root_node_index: 0,
        logical_width: 100.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let mut validated = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid");
    headless
        .render_rgba8(&mut ctx, &mut validated, Some(&mut rgba))
        .expect("render ok");

    // Visible clipped portion [0..20, 40..60] MUST be punched (not culled by rotated AABB);
    // outside clip at (50, 50) remains untouched backdrop.
    assert_eq!(pixel_at(&rgba, 100, 10, 50), [0, 0, 0, 0]);
    assert_eq!(pixel_at(&rgba, 100, 50, 50), [200, 100, 50, 255]);
}
