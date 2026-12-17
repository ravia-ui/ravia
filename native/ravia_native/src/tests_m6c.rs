//! Unit, ABI validation, shadow interior cutout, 4-shadow stacking, Dual-Kawase `BackdropFilter`,
//! Rec. 709 saturation, reduced-transparency `O(1)` theme fallback, Path-B foreground `blur-*`,
//! `<NativeHost>` replace-blit, GPU-only Hero overlay hoisting, 16-pass cap, and `BlurScratchPool`
//! lifecycle tests for `M6c.1a`.

use std::mem::{align_of, size_of};
use std::ptr;

use crate::abi::{
    validate_frame_packet, ColorToken, Corners, Dimension, DimensionUnit, Edges, ElementNode,
    FramePacket, LayoutBox, RaviaStatus, Style, ThemePalette, ELEMENT_KIND_CONTAINER,
    ELEMENT_KIND_NATIVE_HOST, LITERAL_PALETTE_SENTINEL, NONE_INDEX, THEME_ALPHA_SCALE_FLAG,
    UTF8_CAPACITY_BYTES,
};
use crate::abi_m6c::{
    ExtraShadow, NodeEffectExt, FRAME_FLAG_REDUCED_TRANSPARENCY, MAX_EXTRA_SHADOWS,
    MAX_EXTRA_SHADOWS_PER_NODE, MAX_NODE_EFFECTS, NODE_EFFECT_FLAG_BACKDROP_ACTIVE,
    NODE_EFFECT_FLAG_BACKDROP_FALLBACK_SOLID, NODE_EFFECT_FLAG_FOREGROUND_BLUR_DECAL,
    NODE_EFFECT_FLAG_HAS_BACKDROP_SATURATION, NODE_EFFECT_FLAG_HERO_OVERLAY,
};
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
        background: literal_color(0),
        border_color: literal_color(0),
        text_color: literal_color(0),
        shadow_offset_x: 0.0,
        shadow_offset_y: 0.0,
        shadow_blur: 0.0,
        shadow_spread: 0.0,
        shadow_color: literal_color(0),
        overflow_y: 0,
        overlay_placement: 0,
        overlay_offset_px: 0,
    }
}

const fn px(v: f32) -> Dimension {
    Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: v,
    }
}

const fn literal_color(rgba: u32) -> ColorToken {
    ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: rgba,
    }
}

const fn theme_alpha_color(palette_index: u16, alpha_u8: u8) -> ColorToken {
    ColorToken {
        palette_index,
        reserved: 0,
        literal_rgba8: THEME_ALPHA_SCALE_FLAG | (alpha_u8 as u32),
    }
}

fn make_box(x: f32, y: f32, w: f32, h: f32, bg: ColorToken) -> ElementNode {
    let mut style = default_style();
    style.position = 1; // Absolute
    style.inset.left = x;
    style.inset.top = y;
    style.width = px(w);
    style.height = px(h);
    style.background = bg;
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

fn make_root(w: f32, h: f32, bg: ColorToken, first_child: u32, child_count: u32) -> ElementNode {
    let mut style = default_style();
    style.width = px(w);
    style.height = px(h);
    style.background = bg;
    ElementNode {
        kind: ELEMENT_KIND_CONTAINER,
        interaction_flags: 0,
        event_slot_id: 0,
        first_child_index: first_child,
        next_sibling_index: NONE_INDEX,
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

#[allow(clippy::too_many_arguments)]
fn build_packet(
    nodes: &[ElementNode],
    layout_out: &mut [LayoutBox],
    width: f32,
    height: f32,
    frame_flags: u32,
    node_effects: &[NodeEffectExt],
    node_effect_indices: &[u16],
    extra_shadows: &[ExtraShadow],
) -> FramePacket {
    FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: layout_out.as_mut_ptr(),
        utf8_bytes: ptr::null(),
        visual_effects: ptr::null(),
        node_count: nodes.len() as u32,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: width,
        logical_height: height,
        dpi_scale: 1.0,
        frame_flags,
        ripples: ptr::null(),
        ripple_count: 0,
        reserved2: 0,
        node_ext_indices: ptr::null(),
        node_exts: ptr::null(),
        rich_text_spans: ptr::null(),
        selection_highlights: ptr::null(),
        node_ext_count: 0,
        rich_text_span_count: 0,
        selection_highlight_count: 0,
        os_text_scale: 1.0,
        image_crops: ptr::null(),
        gradients: ptr::null(),
        image_crop_count: 0,
        gradient_count: 0,
        canvas_commands: ptr::null(),
        canvas_points: ptr::null(),
        canvas_command_count: 0,
        canvas_point_count: 0,
        node_effect_indices: if node_effect_indices.is_empty() {
            ptr::null()
        } else {
            node_effect_indices.as_ptr()
        },
        node_effects: if node_effects.is_empty() {
            ptr::null()
        } else {
            node_effects.as_ptr()
        },
        extra_shadows: if extra_shadows.is_empty() {
            ptr::null()
        } else {
            extra_shadows.as_ptr()
        },
        node_effect_count: node_effects.len() as u32,
        extra_shadow_count: extra_shadows.len() as u32,
        node_layout_exts: ptr::null(),
        ..FramePacket::empty()
    }
}

#[inline]
fn px_at(rgba: &[u8], width: u32, x: u32, y: u32) -> [u8; 4] {
    let i = ((y * width + x) * 4) as usize;
    [rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]]
}

#[test]
fn m6c_abi_sizes_sanitizers_and_packet_validation() {
    assert_eq!(size_of::<NodeEffectExt>(), 32);
    assert_eq!(align_of::<NodeEffectExt>(), 4);
    assert_eq!(size_of::<ExtraShadow>(), 24);
    assert_eq!(align_of::<ExtraShadow>(), 4);
    assert_eq!(size_of::<FramePacket>(), 280);
    assert_eq!(UTF8_CAPACITY_BYTES, 318_464);

    // Sanitizer clamping & sentinel defaults.
    let mut fx = NodeEffectExt::default();
    assert!((fx.safe_backdrop_saturation() - 1.0).abs() < 1e-6);
    assert!((fx.safe_backdrop_blur_px() - 0.0).abs() < 1e-6);
    assert!((fx.safe_foreground_blur_px() - 0.0).abs() < 1e-6);
    fx.backdrop_blur_px = f32::NAN;
    fx.foreground_blur_px = 500.0;
    fx.flags = NODE_EFFECT_FLAG_HAS_BACKDROP_SATURATION;
    fx.backdrop_saturation = 0.0;
    assert!((fx.safe_backdrop_blur_px() - 0.0).abs() < 1e-6);
    assert!((fx.safe_foreground_blur_px() - 128.0).abs() < 1e-6);
    assert!((fx.safe_backdrop_saturation() - 0.0).abs() < 1e-6);
    fx.backdrop_saturation = 99.0;
    assert!((fx.safe_backdrop_saturation() - 4.0).abs() < 1e-6);

    let nodes = [make_root(
        64.0,
        64.0,
        literal_color(0x0000_00FF),
        NONE_INDEX,
        0,
    )];
    let mut layout = [LayoutBox::default(); 1];

    // Valid empty M6c slices pass.
    let pkt = build_packet(&nodes, &mut layout, 64.0, 64.0, 0, &[], &[], &[]);
    assert!(unsafe { validate_frame_packet(&raw const pkt) }.is_ok());

    // OOB node_effect_index (> node_effect_count) rejected.
    let effects = [NodeEffectExt::default()];
    let bad_idx = [2u16];
    let pkt = build_packet(&nodes, &mut layout, 64.0, 64.0, 0, &effects, &bad_idx, &[]);
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    // Missing node_effect_indices when node_effect_count > 0 rejected.
    let pkt = build_packet(&nodes, &mut layout, 64.0, 64.0, 0, &effects, &[], &[]);
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::NullPointer)
    );

    // extra_shadow_count > MAX_EXTRA_SHADOWS_PER_NODE (3) rejected.
    let bad_fx = [NodeEffectExt {
        extra_shadow_start: 0,
        extra_shadow_count: MAX_EXTRA_SHADOWS_PER_NODE + 1,
        ..NodeEffectExt::default()
    }];
    let idx = [1u16];
    let shadows = [ExtraShadow::default(); 4];
    let pkt = build_packet(&nodes, &mut layout, 64.0, 64.0, 0, &bad_fx, &idx, &shadows);
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    // extra_shadow_start + extra_shadow_count > extra_shadow_count rejected.
    let oob_fx = [NodeEffectExt {
        extra_shadow_start: 2,
        extra_shadow_count: 2,
        ..NodeEffectExt::default()
    }];
    let shadows2 = [ExtraShadow::default(); 3];
    let pkt = build_packet(&nodes, &mut layout, 64.0, 64.0, 0, &oob_fx, &idx, &shadows2);
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    // Count limits enforced.
    let mut pkt = build_packet(&nodes, &mut layout, 64.0, 64.0, 0, &[], &[], &[]);
    pkt.node_effect_count = (MAX_NODE_EFFECTS as u32) + 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
    pkt.node_effect_count = 0;
    pkt.extra_shadow_count = (MAX_EXTRA_SHADOWS as u32) + 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
}

#[test]
fn m6c_shadow_analytic_interior_cutout_and_four_stacked_shadows() {
    let mut ctx = RaviaContext::new();
    let mut headless = RaviaHeadless::create(128, 128).expect("headless");

    // Transparent card centered at (32, 32, 64, 64) with 1 inline shadow + 3 ExtraShadows.
    let mut card = make_box(32.0, 32.0, 64.0, 64.0, literal_color(0x0000_0000));
    card.style.border_radius = Corners {
        top_left: 8.0,
        top_right: 8.0,
        bottom_right: 8.0,
        bottom_left: 8.0,
    };
    // Inline shadow 0: red shifted right (+12, 0).
    card.style.shadow_offset_x = 12.0;
    card.style.shadow_offset_y = 0.0;
    card.style.shadow_blur = 4.0;
    card.style.shadow_spread = 0.0;
    card.style.shadow_color = literal_color(0xFF00_00FF);

    let root = make_root(128.0, 128.0, literal_color(0x0000_0000), 1, 1);
    let nodes = [root, card];
    let extra_shadows = [
        // Extra 1: green shifted left (-12, 0).
        ExtraShadow {
            offset_x: -12.0,
            offset_y: 0.0,
            blur_px: 4.0,
            spread_px: 0.0,
            color: literal_color(0x00FF_00FF),
        },
        // Extra 2: blue shifted down (0, +12).
        ExtraShadow {
            offset_x: 0.0,
            offset_y: 12.0,
            blur_px: 4.0,
            spread_px: 0.0,
            color: literal_color(0x0000_FFFF),
        },
        // Extra 3: yellow shifted up (0, -12).
        ExtraShadow {
            offset_x: 0.0,
            offset_y: -12.0,
            blur_px: 4.0,
            spread_px: 0.0,
            color: literal_color(0xFFFF_00FF),
        },
    ];
    let effects = [NodeEffectExt {
        extra_shadow_start: 0,
        extra_shadow_count: 3,
        ..NodeEffectExt::default()
    }];
    let effect_indices = [0u16, 1u16];
    let mut layout = [LayoutBox::default(); 2];
    let raw = build_packet(
        &nodes,
        &mut layout,
        128.0,
        128.0,
        0,
        &effects,
        &effect_indices,
        &extra_shadows,
    );
    let mut packet = unsafe { validate_frame_packet(&raw const raw) }.expect("valid");
    let mut rgba = vec![0u8; 128 * 128 * 4];
    headless
        .render_rgba8(&mut ctx, &mut packet, Some(&mut rgba))
        .expect("render");

    // Zero blur passes used -> 0 B blur pool VRAM.
    assert_eq!(headless.renderer().blur_pass_count(), 0);
    assert_eq!(headless.renderer().blur_pool_resident_bytes(), 0);

    // Analytic interior cutout: center of transparent card (64, 64) must remain completely transparent!
    let center = px_at(&rgba, 128, 64, 64);
    assert_eq!(
        center[3], 0,
        "interior of transparent card must be cut out from all 4 outer shadows, got {center:?}"
    );

    // All 4 exterior shadows visible on their respective sides:
    let right = px_at(&rgba, 128, 102, 64);
    let left = px_at(&rgba, 128, 26, 64);
    let bottom = px_at(&rgba, 128, 64, 102);
    let top = px_at(&rgba, 128, 64, 26);
    assert!(
        right[0] > 180 && right[3] > 180,
        "right red shadow missing: {right:?}"
    );
    assert!(
        left[1] > 180 && left[3] > 180,
        "left green shadow missing: {left:?}"
    );
    assert!(
        bottom[2] > 180 && bottom[3] > 180,
        "bottom blue shadow missing: {bottom:?}"
    );
    assert!(
        top[0] > 180 && top[1] > 180 && top[3] > 180,
        "top yellow shadow missing: {top:?}"
    );
}

#[test]
#[allow(clippy::too_many_lines)]
fn m6c_backdrop_filter_blur_saturation_and_reduced_transparency_o1_theme() {
    let mut ctx = RaviaContext::new();
    let mut headless = RaviaHeadless::create(128, 128).expect("headless");

    let mut light = ThemePalette::default();
    light.colors[1] = [0.85, 0.90, 0.95, 1.0]; // Surface
    let mut dark = ThemePalette::default();
    dark.colors[1] = [0.10, 0.14, 0.22, 1.0];
    headless.set_theme(&light);

    // Left half red (0..64), right half blue (64..128), glass card centered at (32, 32, 64, 64).
    let mut left_bg = make_box(0.0, 0.0, 64.0, 128.0, literal_color(0xFF00_00FF));
    left_bg.next_sibling_index = 2;
    let mut right_bg = make_box(64.0, 0.0, 64.0, 128.0, literal_color(0x0000_FFFF));
    right_bg.next_sibling_index = 3;
    let mut glass = make_box(32.0, 32.0, 64.0, 64.0, theme_alpha_color(1, 0x33));
    glass.style.border_radius = Corners {
        top_left: 12.0,
        top_right: 12.0,
        bottom_right: 12.0,
        bottom_left: 12.0,
    };
    let root = make_root(128.0, 128.0, literal_color(0x0000_00FF), 1, 3);
    let nodes = [root, left_bg, right_bg, glass];

    // 1. Live Dual-Kawase backdrop blur (16px) at seam x=64 blends red+blue into purple.
    let fx_blur = [NodeEffectExt {
        backdrop_blur_px: 16.0,
        backdrop_saturation: 1.0,
        flags: NODE_EFFECT_FLAG_BACKDROP_ACTIVE | NODE_EFFECT_FLAG_HAS_BACKDROP_SATURATION,
        ..NodeEffectExt::default()
    }];
    let indices = [0u16, 0, 0, 1];
    let mut layout = [LayoutBox::default(); 4];
    let raw = build_packet(
        &nodes,
        &mut layout,
        128.0,
        128.0,
        0,
        &fx_blur,
        &indices,
        &[],
    );
    let mut packet = unsafe { validate_frame_packet(&raw const raw) }.expect("valid");
    let mut rgba_blur = vec![0u8; 128 * 128 * 4];
    headless
        .render_rgba8(&mut ctx, &mut packet, Some(&mut rgba_blur))
        .expect("render blur");
    assert_eq!(headless.renderer().blur_pass_count(), 1);
    assert!(headless.renderer().blur_pool_resident_bytes() > 0);

    // At x=60, y=64 (inside glass, 4px left of red/blue seam): both red and blue channels must be significant.
    let seam_inside = px_at(&rgba_blur, 128, 60, 64);
    assert!(
        seam_inside[0] > 70 && seam_inside[2] > 60,
        "expected blurred purple mix across red/blue seam, got {seam_inside:?}"
    );
    // Outside glass at x=10, y=64: pure sharp red.
    let outside_left = px_at(&rgba_blur, 128, 10, 64);
    assert!(
        outside_left[0] > 245 && outside_left[2] < 5,
        "outside glass should stay sharp red, got {outside_left:?}"
    );

    // 2. Backdrop saturation = 0.0 -> grayscale at (44, 64) over pure red.
    let fx_gray = [NodeEffectExt {
        backdrop_blur_px: 8.0,
        backdrop_saturation: 0.0,
        flags: NODE_EFFECT_FLAG_BACKDROP_ACTIVE | NODE_EFFECT_FLAG_HAS_BACKDROP_SATURATION,
        ..NodeEffectExt::default()
    }];
    let raw_gray = build_packet(
        &nodes,
        &mut layout,
        128.0,
        128.0,
        0,
        &fx_gray,
        &indices,
        &[],
    );
    let mut pkt_gray = unsafe { validate_frame_packet(&raw const raw_gray) }.expect("valid");
    let mut rgba_gray = vec![0u8; 128 * 128 * 4];
    headless
        .render_rgba8(&mut ctx, &mut pkt_gray, Some(&mut rgba_gray))
        .expect("render gray");
    let p_gray = px_at(&rgba_gray, 128, 44, 64);
    assert!(
        p_gray[0].abs_diff(p_gray[1]) <= 20 && p_gray[1].abs_diff(p_gray[2]) <= 20,
        "saturation=0 should desaturate backdrop near gray (modulo light tint), got {p_gray:?}"
    );

    // 3. Reduced transparency degrades to solid theme-palette fallback -> 0 blur passes, O(1) theme swap!
    headless.trim_image_cache(&mut ctx, true);
    assert_eq!(headless.renderer().blur_pool_resident_bytes(), 0);
    let raw_rt = build_packet(
        &nodes,
        &mut layout,
        128.0,
        128.0,
        FRAME_FLAG_REDUCED_TRANSPARENCY,
        &fx_blur,
        &indices,
        &[],
    );
    let mut pkt_rt = unsafe { validate_frame_packet(&raw const raw_rt) }.expect("valid");
    let mut rgba_rt_light = vec![0u8; 128 * 128 * 4];
    headless
        .render_rgba8(&mut ctx, &mut pkt_rt, Some(&mut rgba_rt_light))
        .expect("render reduced transparency light");
    assert_eq!(headless.renderer().blur_pass_count(), 0);
    assert_eq!(headless.renderer().blur_pool_resident_bytes(), 0);
    let rt_light_px = px_at(&rgba_rt_light, 128, 60, 64);
    assert!(
        rt_light_px[0] > 180 && rt_light_px[1] > 180 && rt_light_px[2] > 180,
        "reduced transparency light surface should be near-opaque bright surface, got {rt_light_px:?}"
    );

    // O(1) theme swap with zero relayout must update the degraded fallback glass immediately!
    let mut rgba_rt_dark = vec![0u8; 128 * 128 * 4];
    headless
        .set_theme_and_redraw_rgba8(&dark, Some(&mut rgba_rt_dark))
        .expect("o1 dark theme redraw");
    let rt_dark_px = px_at(&rgba_rt_dark, 128, 60, 64);
    assert!(
        rt_dark_px[0] < 60 && rt_dark_px[1] < 60 && rt_dark_px[2] < 80,
        "O(1) dark theme swap must darken degraded fallback glass without relayout, got {rt_dark_px:?}"
    );

    // Explicit NODE_EFFECT_FLAG_BACKDROP_FALLBACK_SOLID with explicit fallback color also skips blur.
    let fx_explicit = [NodeEffectExt {
        backdrop_blur_px: 16.0,
        flags: NODE_EFFECT_FLAG_BACKDROP_ACTIVE | NODE_EFFECT_FLAG_BACKDROP_FALLBACK_SOLID,
        backdrop_fallback_color: literal_color(0x11EE_22FF),
        ..NodeEffectExt::default()
    }];
    let raw_exp = build_packet(
        &nodes,
        &mut layout,
        128.0,
        128.0,
        0,
        &fx_explicit,
        &indices,
        &[],
    );
    let mut pkt_exp = unsafe { validate_frame_packet(&raw const raw_exp) }.expect("valid");
    let mut rgba_exp = vec![0u8; 128 * 128 * 4];
    headless
        .render_rgba8(&mut ctx, &mut pkt_exp, Some(&mut rgba_exp))
        .expect("render explicit fallback");
    assert_eq!(headless.renderer().blur_pass_count(), 0);
    let exp_px = px_at(&rgba_exp, 128, 60, 64);
    assert!(
        exp_px[1] > 220 && exp_px[0] < 30,
        "expected explicit green fallback, got {exp_px:?}"
    );
}

#[test]
#[allow(clippy::too_many_lines)]
fn m6c_foreground_blur_clip_native_host_hero_overlay_cap_and_pool_lifecycle() {
    let mut ctx = RaviaContext::new();
    let mut headless = RaviaHeadless::create(128, 128).expect("headless");

    // 1. Foreground blur-3xl inside an overflow:hidden container clips the blur halo cleanly.
    let mut clip_box = make_box(16.0, 16.0, 96.0, 96.0, literal_color(0x0000_00FF));
    clip_box.style.overflow = 1; // Hidden
    clip_box.style.overflow_y = 1;
    clip_box.first_child_index = 2;
    clip_box.child_count = 1;
    let orb = make_box(24.0, 24.0, 48.0, 48.0, literal_color(0xFF00_FFFF));
    let root = make_root(128.0, 128.0, literal_color(0x0000_00FF), 1, 1);
    let nodes = [root, clip_box, orb];
    let fx_fg = [NodeEffectExt {
        foreground_blur_px: 24.0,
        flags: NODE_EFFECT_FLAG_FOREGROUND_BLUR_DECAL,
        ..NodeEffectExt::default()
    }];
    let idx = [0u16, 0, 1];
    let mut layout = [LayoutBox::default(); 3];
    let raw = build_packet(&nodes, &mut layout, 128.0, 128.0, 0, &fx_fg, &idx, &[]);
    let mut packet = unsafe { validate_frame_packet(&raw const raw) }.expect("valid");
    let mut rgba = vec![0u8; 128 * 128 * 4];
    headless
        .render_rgba8(&mut ctx, &mut packet, Some(&mut rgba))
        .expect("render fg blur");
    assert_eq!(headless.renderer().blur_pass_count(), 1);
    // Halo spreads outside orb (orb ends at 16+24+48 = 88, clip ends at 112): pixel (94, 64) glows magenta.
    let halo = px_at(&rgba, 128, 94, 64);
    assert!(
        halo[0] > 15 && halo[2] > 15,
        "expected foreground blur halo at (94,64), got {halo:?}"
    );
    // Outside clip_box at (4, 64): strictly black (clipped).
    let clipped = px_at(&rgba, 128, 4, 64);
    assert_eq!(
        clipped,
        [0, 0, 0, 255],
        "foreground blur must respect ancestor clip"
    );

    // 2. <NativeHost> hole punch + BackdropFilter preserves alpha==0 in the hole via REPLACE blit.
    let mut bg = make_box(0.0, 0.0, 128.0, 128.0, literal_color(0x2040_80FF));
    bg.next_sibling_index = 2;
    let mut glass = make_box(8.0, 8.0, 40.0, 40.0, literal_color(0xFFFF_FF40));
    glass.next_sibling_index = 3;
    let mut native_hole = make_box(70.0, 70.0, 40.0, 40.0, literal_color(0));
    native_hole.kind = ELEMENT_KIND_NATIVE_HOST;
    let root2 = make_root(128.0, 128.0, literal_color(0x0000_0000), 1, 3);
    let nodes2 = [root2, bg, glass, native_hole];
    let fx2 = [NodeEffectExt {
        backdrop_blur_px: 8.0,
        flags: NODE_EFFECT_FLAG_BACKDROP_ACTIVE,
        ..NodeEffectExt::default()
    }];
    let idx2 = [0u16, 0, 1, 0];
    let mut layout2 = [LayoutBox::default(); 4];
    let raw2 = build_packet(&nodes2, &mut layout2, 128.0, 128.0, 0, &fx2, &idx2, &[]);
    let mut pkt2 = unsafe { validate_frame_packet(&raw const raw2) }.expect("valid");
    headless
        .render_rgba8(&mut ctx, &mut pkt2, Some(&mut rgba))
        .expect("render native host + blur");
    let hole_px = px_at(&rgba, 128, 90, 90);
    assert_eq!(
        hole_px[3], 0,
        "NativeHost hole must remain alpha=0 after REPLACE scene blit, got {hole_px:?}"
    );

    // 3. GPU-only NODE_EFFECT_FLAG_HERO_OVERLAY hoists child 1 (red) above sibling 2 (blue) in Pass 2.
    let mut hero_red = make_box(20.0, 20.0, 60.0, 60.0, literal_color(0xFF00_00FF));
    hero_red.next_sibling_index = 2;
    let cover_blue = make_box(20.0, 20.0, 60.0, 60.0, literal_color(0x0000_FFFF));
    let root3 = make_root(128.0, 128.0, literal_color(0x0000_00FF), 1, 2);
    let nodes3 = [root3, hero_red, cover_blue];
    let fx3 = [NodeEffectExt {
        flags: NODE_EFFECT_FLAG_HERO_OVERLAY,
        ..NodeEffectExt::default()
    }];
    let idx3 = [0u16, 1, 0];
    let mut layout3 = [LayoutBox::default(); 3];
    let raw3 = build_packet(&nodes3, &mut layout3, 128.0, 128.0, 0, &fx3, &idx3, &[]);
    let mut pkt3 = unsafe { validate_frame_packet(&raw const raw3) }.expect("valid");
    headless
        .render_rgba8(&mut ctx, &mut pkt3, Some(&mut rgba))
        .expect("render hero overlay");
    let hoisted_px = px_at(&rgba, 128, 50, 50);
    assert_eq!(
        hoisted_px,
        [255, 0, 0, 255],
        "HERO_OVERLAY must hoist child 1 above later sibling 2 in Pass 2"
    );

    // 4. 20 backdrop blur cards clamp cleanly at MAX_BLUR_PASSES_PER_FRAME (16).
    let mut nodes20 = Vec::with_capacity(21);
    nodes20.push(make_root(128.0, 128.0, literal_color(0x3344_55FF), 1, 20));
    let mut fx20 = Vec::with_capacity(20);
    let mut idx20 = vec![0u16; 21];
    for i in 0..20_u32 {
        let mut n = make_box(
            (i % 5) as f32 * 20.0,
            (i / 5) as f32 * 20.0,
            18.0,
            18.0,
            literal_color(0xFFFF_FF30),
        );
        if i + 1 < 20 {
            n.next_sibling_index = i + 2;
        }
        nodes20.push(n);
        fx20.push(NodeEffectExt {
            backdrop_blur_px: 6.0,
            flags: NODE_EFFECT_FLAG_BACKDROP_ACTIVE,
            ..NodeEffectExt::default()
        });
        idx20[(i + 1) as usize] = (i + 1) as u16;
    }
    let mut layout20 = vec![LayoutBox::default(); 21];
    let raw20 = build_packet(&nodes20, &mut layout20, 128.0, 128.0, 0, &fx20, &idx20, &[]);
    let mut pkt20 = unsafe { validate_frame_packet(&raw const raw20) }.expect("valid");
    headless
        .render_rgba8(&mut ctx, &mut pkt20, None)
        .expect("render 20 blur cards clamped to 16");
    assert_eq!(headless.renderer().blur_pass_count(), 16);
    assert!(headless.renderer().blur_pool_resident_bytes() > 0);

    // 5. Pool releases on resize and auto-releases after 60 blur-free frames.
    headless.resize(96, 96).expect("resize releases blur pool");
    assert_eq!(headless.renderer().blur_pool_resident_bytes(), 0);
    // Re-allocate with 1 blur frame at 96x96.
    let raw_re = build_packet(&nodes2, &mut layout2, 96.0, 96.0, 0, &fx2, &idx2, &[]);
    let mut pkt_re = unsafe { validate_frame_packet(&raw const raw_re) }.expect("valid");
    headless
        .render_rgba8(&mut ctx, &mut pkt_re, None)
        .expect("realloc");
    assert!(headless.renderer().blur_pool_resident_bytes() > 0);

    // 60 blur-free frames auto-release the pool back to 0 B.
    let plain_nodes = [make_root(
        96.0,
        96.0,
        literal_color(0x1122_33FF),
        NONE_INDEX,
        0,
    )];
    let mut plain_layout = [LayoutBox::default(); 1];
    let plain_raw = build_packet(
        &plain_nodes,
        &mut plain_layout,
        96.0,
        96.0,
        0,
        &[],
        &[],
        &[],
    );
    let mut plain_pkt = unsafe { validate_frame_packet(&raw const plain_raw) }.expect("valid");
    for _ in 0..59 {
        headless
            .render_rgba8(&mut ctx, &mut plain_pkt, None)
            .expect("blur-free");
    }
    assert!(headless.renderer().blur_pool_resident_bytes() > 0);
    headless
        .render_rgba8(&mut ctx, &mut plain_pkt, None)
        .expect("60th blur-free");
    assert_eq!(headless.renderer().blur_pool_resident_bytes(), 0);
}

#[test]
fn m6c_backdrop_saturation_only_and_overflow_hidden_fg_blur_orb() {
    let mut ctx = RaviaContext::new();
    let mut headless = RaviaHeadless::create(128, 128).expect("headless renderer");

    // 1. Saturation-only BackdropFilter (blur_px == 0.0, saturation == 0.0) MUST copy scene_tex
    //    into lazy scene_copy_tex (zero wgpu read+write aliasing panic) and desaturate red -> gray!
    let mut card = make_box(32.0, 32.0, 64.0, 64.0, literal_color(0x0000_0000));
    card.style.border_radius = Corners {
        top_left: 8.0,
        top_right: 8.0,
        bottom_right: 8.0,
        bottom_left: 8.0,
    };
    let root = make_root(128.0, 128.0, literal_color(0xFF00_00FF), 1, 1);
    let nodes = [root, card];
    let fx = [NodeEffectExt {
        backdrop_blur_px: 0.0,
        backdrop_saturation: 0.0,
        flags: NODE_EFFECT_FLAG_BACKDROP_ACTIVE | NODE_EFFECT_FLAG_HAS_BACKDROP_SATURATION,
        ..NodeEffectExt::default()
    }];
    let idx = [0u16, 1u16];
    let mut layout = [LayoutBox::default(); 2];
    let raw = build_packet(&nodes, &mut layout, 128.0, 128.0, 0, &fx, &idx, &[]);
    let mut pkt = unsafe { validate_frame_packet(&raw const raw) }.expect("valid");
    let mut rgba = vec![0u8; 128 * 128 * 4];
    headless
        .render_rgba8(&mut ctx, &mut pkt, Some(&mut rgba))
        .expect("saturation-only backdrop render");

    let ext = px_at(&rgba, 128, 10, 64);
    assert!(
        ext[0] > 240 && ext[1] < 10 && ext[2] < 10,
        "exterior red: {ext:?}"
    );
    let gray = px_at(&rgba, 128, 64, 64);
    assert!(
        (i16::from(gray[0]) - i16::from(gray[1])).abs() <= 2
            && (i16::from(gray[1]) - i16::from(gray[2])).abs() <= 2
            && gray[0] > 30,
        "interior grayscale without blur: {gray:?}"
    );

    // 2. Foreground blur-3xl orb positioned just outside an overflow-hidden container
    //    must still blur cleanly into fg_tex BEFORE ancestor clip is applied at composite time!
    let mut container = make_box(48.0, 16.0, 64.0, 96.0, literal_color(0x0000_00FF));
    container.style.overflow = 1; // Clip
    container.style.overflow_y = 1; // Clip
    container.first_child_index = 2;
    container.child_count = 1;
    // Orb sits at x=[-36..0] relative to container (world x=[12..48]) -> completely outside container
    // clip rect [48..112], yet its blur halo must bleed across x=52 inside the container!
    let orb = make_box(-36.0, 24.0, 36.0, 48.0, literal_color(0xFF00_FFFF));
    let root2 = make_root(128.0, 128.0, literal_color(0x0000_00FF), 1, 1);
    let nodes2 = [root2, container, orb];
    let fx2 = [NodeEffectExt {
        foreground_blur_px: 24.0,
        flags: NODE_EFFECT_FLAG_FOREGROUND_BLUR_DECAL,
        ..NodeEffectExt::default()
    }];
    let idx2 = [0u16, 0u16, 1u16];
    let mut layout2 = [LayoutBox::default(); 3];
    let raw2 = build_packet(&nodes2, &mut layout2, 128.0, 128.0, 0, &fx2, &idx2, &[]);
    let mut pkt2 = unsafe { validate_frame_packet(&raw const raw2) }.expect("valid");
    let mut rgba2 = vec![0u8; 128 * 128 * 4];
    headless
        .render_rgba8(&mut ctx, &mut pkt2, Some(&mut rgba2))
        .expect("clipped foreground blur orb render");

    // Inside container right near the left edge (x=52, y=64): glow halo from off-bounds orb MUST appear!
    let inside_glow = px_at(&rgba2, 128, 52, 64);
    assert!(
        inside_glow[0] > 4 && inside_glow[2] > 4,
        "expected off-bounds blur halo bleeding inside overflow-hidden container: {inside_glow:?}"
    );
    // Outside container (x=28, y=64): ancestor overflow-hidden MUST clip the orb at composite time!
    let outside_clipped = px_at(&rgba2, 128, 28, 64);
    assert_eq!(
        outside_clipped,
        [0, 0, 0, 255],
        "expected ancestor clip to mask orb outside container: {outside_clipped:?}"
    );
}
