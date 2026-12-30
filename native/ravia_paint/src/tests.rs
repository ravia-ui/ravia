use std::f32::consts::{FRAC_PI_2, FRAC_PI_4, PI};

use ravia_frame::abi::{
    ColorToken, Corners, Dimension, Edges, ElementNode, LayoutBox, Style, ThemePalette,
    ValidatedFramePacket, ELEMENT_KIND_CONTAINER, IMAGE_FIT_CONTAIN, IMAGE_FIT_COVER,
    IMAGE_FIT_FILL, IMAGE_FIT_NONE, LITERAL_PALETTE_SENTINEL, NONE_INDEX, THEME_ALPHA_SCALE_FLAG,
};
use ravia_frame::abi_m13::GpuFxDescriptor;
use ravia_frame::abi_m5a2::{ImageCrop, IMAGE_CROP_FLAG_HAS_SOURCE_RECT};
use ravia_frame::abi_m5b1::{
    CanvasPoint, CANVAS_PATH_VERB_CLOSE, CANVAS_PATH_VERB_CUBIC_TO, CANVAS_PATH_VERB_LINE_TO,
    CANVAS_PATH_VERB_MOVE_TO, CANVAS_PATH_VERB_QUAD_TO,
};
use ravia_frame::abi_m6c::{NodeEffectExt, NODE_EFFECT_FLAG_HERO_OVERLAY};
use ravia_frame::abi_m7a::{NodeLayoutExt, NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS};
use ravia_frame::abi_visual::{VisualEffect, STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT};
use ravia_geometry::snap::PhysicalRect;

use crate::paint_common::{
    build_tiny_skia_path, compute_content_clip, compute_fitted_image_rect_and_uv,
    compute_inner_radii_per_side, compute_media_box, compute_visible_text_content_box,
    finite_non_neg, has_any_border, has_asymmetric_borders, is_node_hero_overlay,
    resolve_color_token, resolve_degraded_backdrop_background, resolve_degraded_fx_fill,
    resolve_logical_borders, resolve_node_borders_px, SURFACE_FALLBACK_TOKEN,
};
use crate::transform::{
    aabb_intersects_clip, map_layout_box_for_gpu, node_visual_effect, pack_opacity_and_affine_slot,
    pack_opacity_and_rotation, pack_opacity_with_transform_bits, Transform2D,
    PACKED_FX_AFFINE_FLAG,
};

fn assert_arr4(actual: [f32; 4], expected: [f32; 4]) {
    for (a, e) in actual.iter().zip(expected.iter()) {
        assert!(
            (a - e).abs() < 1e-4,
            "expected {expected:?}, got {actual:?}"
        );
    }
}

const fn default_style() -> Style {
    Style {
        direction: 0,
        justify_content: 0,
        align_items: 0,
        flex_wrap: 0,
        position: 0,
        overflow: 0,
        font_weight: 400,
        width: Dimension {
            unit: 1,
            value: 100.0,
        },
        height: Dimension {
            unit: 1,
            value: 50.0,
        },
        min_width: Dimension {
            unit: 0,
            value: 0.0,
        },
        min_height: Dimension {
            unit: 0,
            value: 0.0,
        },
        max_width: Dimension {
            unit: 0,
            value: 0.0,
        },
        max_height: Dimension {
            unit: 0,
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
            unit: 0,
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
            palette_index: LITERAL_PALETTE_SENTINEL,
            reserved: 0,
            literal_rgba8: 0,
        },
        border_color: ColorToken {
            palette_index: LITERAL_PALETTE_SENTINEL,
            reserved: 0,
            literal_rgba8: 0,
        },
        text_color: ColorToken {
            palette_index: LITERAL_PALETTE_SENTINEL,
            reserved: 0,
            literal_rgba8: 0xFFFF_FFFF,
        },
        shadow_offset_x: 0.0,
        shadow_offset_y: 0.0,
        shadow_blur: 0.0,
        shadow_spread: 0.0,
        shadow_color: ColorToken {
            palette_index: LITERAL_PALETTE_SENTINEL,
            reserved: 0,
            literal_rgba8: 0,
        },
        overflow_y: 0,
        overlay_placement: 0,
        overlay_offset_px: 0,
    }
}

const fn literal(rgba8: u32) -> ColorToken {
    ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: rgba8,
    }
}

#[test]
fn transform_2d_identity_scale_rotation_shear_inverse_and_mapping() {
    let id = Transform2D::IDENTITY;
    assert!(id.is_identity());
    assert!(id.is_axis_aligned());
    assert!(!id.is_collapsed());
    assert!(!id.is_sheared_or_flipped());
    assert!((id.scale_x() - 1.0).abs() < 1e-6);
    assert!((id.scale_y() - 1.0).abs() < 1e-6);
    assert!((id.uniform_scale() - 1.0).abs() < 1e-6);
    assert!((id.min_axis_scale() - 1.0).abs() < 1e-6);
    assert!(id.rotation_radians().abs() < 1e-6);
    assert_arr4(id.linear_matrix(), [1.0, 0.0, 0.0, 1.0]);
    assert_arr4(id.inverse_linear_matrix(), [1.0, 0.0, 0.0, 1.0]);

    let rect = PhysicalRect {
        x: 10.0,
        y: 20.0,
        width: 40.0,
        height: 30.0,
    };
    let (m_id, aabb_id) = id.map_physical_rect(rect);
    assert_eq!(m_id, rect);
    assert_arr4(aabb_id, [10.0, 20.0, 50.0, 50.0]);

    let scaled = Transform2D {
        a: 2.0,
        b: 0.0,
        c: 0.0,
        d: 3.0,
        tx: 5.0,
        ty: 7.0,
    };
    assert!(!scaled.is_identity());
    assert!(scaled.is_axis_aligned());
    assert!(!scaled.is_sheared_or_flipped());
    assert!((scaled.uniform_scale() - 2.0).abs() < 1e-6);
    let (m_sc, aabb_sc) = scaled.map_physical_rect(rect);
    assert_eq!(
        m_sc,
        PhysicalRect {
            x: 25.0,
            y: 67.0,
            width: 80.0,
            height: 90.0,
        }
    );
    assert_arr4(aabb_sc, [25.0, 67.0, 105.0, 157.0]);

    // 90 degree rotation + non-uniform scale -> rotated & sheared when composed.
    let rot90 = Transform2D {
        a: 0.0,
        b: -1.0,
        c: 1.0,
        d: 0.0,
        tx: 10.0,
        ty: 20.0,
    };
    assert!(!rot90.is_axis_aligned());
    assert!(!rot90.is_sheared_or_flipped());
    assert!((rot90.rotation_radians() - FRAC_PI_2).abs() < 1e-5);
    assert_arr4(rot90.inverse_linear_matrix(), [0.0, 1.0, -1.0, 0.0]);

    let (m_rot, aabb_rot) = rot90.map_physical_rect(rect);
    assert!((m_rot.width - 40.0).abs() < 1e-4);
    assert!((m_rot.height - 30.0).abs() < 1e-4);
    assert!(aabb_rot[2] > aabb_rot[0] && aabb_rot[3] > aabb_rot[1]);

    // Flipped (det < 0) and sheared matrices trigger affine mode.
    let flipped = Transform2D {
        a: -1.0,
        b: 0.0,
        c: 0.0,
        d: 1.0,
        tx: 100.0,
        ty: 0.0,
    };
    assert!(flipped.is_sheared_or_flipped());
    let (m_aff, _) = flipped.map_physical_rect_for_gpu(rect, true);
    assert!((m_aff.width - rect.width).abs() < 1e-5);
    assert!((m_aff.height - rect.height).abs() < 1e-5);
    let arr = flipped.map_rect_array_for_gpu([10.0, 20.0, 40.0, 30.0], true);
    assert!((arr[2] - 40.0).abs() < 1e-5);

    let sheared = Transform2D {
        a: 1.0,
        b: 0.5,
        c: 0.0,
        d: 1.0,
        tx: 0.0,
        ty: 0.0,
    };
    assert!(sheared.is_sheared_or_flipped());

    // Singular matrix falls back to identity inverse and reports collapsed.
    let singular = Transform2D {
        a: 0.0,
        b: 0.0,
        c: 0.0,
        d: 0.0,
        tx: 0.0,
        ty: 0.0,
    };
    assert!(singular.is_collapsed());
    assert_arr4(singular.inverse_linear_matrix(), [1.0, 0.0, 0.0, 1.0]);
}

#[test]
fn transform_compose_visual_effect_and_packing() {
    let lb = LayoutBox {
        x: 10.0,
        y: 20.0,
        width: 100.0,
        height: 40.0,
        content_width: 100.0,
        content_height: 40.0,
    };
    let identity_fx = VisualEffect {
        opacity: 0.5,
        scale_x: 1.0,
        scale_y: 1.0,
        translate_x: 0.0,
        translate_y: 0.0,
        rotation_radians: 0.0,
        origin_x: 0.5,
        origin_y: 0.5,
    };
    let (t0, op0) = Transform2D::IDENTITY.compose_visual_effect(0.8, &identity_fx, &lb, 2.0);
    assert!(t0.is_identity());
    assert!((op0 - 0.4).abs() < 1e-6);

    let translate_scale = VisualEffect {
        opacity: f32::NAN,
        scale_x: 2.0,
        scale_y: f32::NAN,
        translate_x: 5.0,
        translate_y: f32::INFINITY,
        rotation_radians: 0.0,
        origin_x: f32::NAN,
        origin_y: 0.0,
    };
    let (t1, op1) = Transform2D::IDENTITY.compose_visual_effect(1.0, &translate_scale, &lb, 1.0);
    assert!(t1.is_axis_aligned());
    assert!((op1 - 1.0).abs() < 1e-6);
    assert!((t1.scale_x() - 2.0).abs() < 1e-6);
    assert!((t1.scale_y() - 1.0).abs() < 1e-6);

    let rotated = VisualEffect {
        opacity: 0.75,
        scale_x: 1.5,
        scale_y: 1.5,
        translate_x: 4.0,
        translate_y: 6.0,
        rotation_radians: FRAC_PI_2,
        origin_x: 0.5,
        origin_y: 0.5,
    };
    let (t2, op2) = t1.compose_visual_effect(op1, &rotated, &lb, 1.0);
    assert!(!t2.is_axis_aligned());
    assert!((op2 - 0.75).abs() < 1e-6);

    let (mapped, _) = map_layout_box_for_gpu(&lb, 1.5, false, Transform2D::IDENTITY, false);
    assert!((mapped.x - 15.0).abs() < 1e-5);
    assert!((mapped.width - 150.0).abs() < 1e-5);

    // Packing bit-exactness for cardinal angles + affine slot preservation.
    assert_eq!(pack_opacity_and_rotation(1.0, 0.0), 0);
    assert_eq!(pack_opacity_and_rotation(0.0, 0.0) & 0xFFFF, 65535);
    assert_eq!(pack_opacity_and_rotation(1.0, FRAC_PI_4) >> 16, 4096);
    assert_eq!(pack_opacity_and_rotation(1.0, FRAC_PI_2) >> 16, 8192);
    assert_eq!(pack_opacity_and_rotation(1.0, PI) >> 16, 16384);
    let aff = pack_opacity_and_affine_slot(1.0, 7);
    assert_ne!(aff & PACKED_FX_AFFINE_FLAG, 0);
    assert_eq!((aff >> 16) & 0x7FFF, 7);
    let replaced = pack_opacity_with_transform_bits(0.0, aff);
    assert_eq!(replaced & 0xFFFF_0000, aff & 0xFFFF_0000);
    assert_eq!(replaced & 0xFFFF, 65535);

    assert!(aabb_intersects_clip(
        [0.0, 0.0, 10.0, 10.0],
        [5.0, 5.0, 20.0, 20.0]
    ));
    assert!(!aabb_intersects_clip(
        [0.0, 0.0, 5.0, 10.0],
        [5.0, 0.0, 20.0, 10.0]
    ));
}

#[test]
fn paint_common_colors_borders_clip_and_degraded_fallbacks() {
    assert!((finite_non_neg(3.5) - 3.5).abs() < f32::EPSILON);
    assert!((finite_non_neg(-2.0)).abs() < f32::EPSILON);
    assert!((finite_non_neg(f32::NAN)).abs() < f32::EPSILON);

    let mut palette = ThemePalette::default();
    palette.colors[2] = [0.2, 0.4, 0.6, 0.8];
    assert_arr4(
        resolve_color_token(SURFACE_FALLBACK_TOKEN, &palette),
        [0.2, 0.4, 0.6, 0.8],
    );

    let scaled_token = ColorToken {
        palette_index: 2,
        reserved: 0,
        literal_rgba8: THEME_ALPHA_SCALE_FLAG | 0x0080,
    };
    let scaled_c = resolve_color_token(scaled_token, &palette);
    let expected_alpha = 0.8_f32 * (128.0 / 255.0);
    assert!((scaled_c[3] - expected_alpha).abs() < 1e-4);

    let lit_c = resolve_color_token(literal(0xFF80_00FF), &palette);
    assert_arr4(lit_c, [1.0, 128.0 / 255.0, 0.0, 1.0]);

    let mut style = default_style();
    style.border_width = 2.0;
    assert_arr4(resolve_logical_borders(&style, None), [2.0, 2.0, 2.0, 2.0]);
    let ext = NodeLayoutExt {
        flags: NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS,
        border_top_px16: 16,
        border_right_px16: 32,
        border_bottom_px16: 48,
        border_left_px16: 64,
    };
    let (local_b, screen_b) = resolve_node_borders_px(&style, Some(&ext), 1.5, 2.0, false, true);
    assert_arr4(local_b, [2.0, 3.0, 5.0, 6.0]);
    assert_arr4(screen_b, [4.0, 6.0, 10.0, 12.0]);
    assert!(has_any_border(local_b));
    assert!(has_asymmetric_borders(local_b));
    assert!(!has_asymmetric_borders([2.0, 2.0, 2.0, 2.0]));
    assert!(!has_any_border([0.0; 4]));

    let inner = compute_inner_radii_per_side([10.0, 10.0, 10.0, 10.0], [2.0, 4.0, 6.0, 8.0]);
    assert_arr4(inner, [8.0, 8.0, 6.0, 4.0]);

    // Clipping along X and Y independently.
    let phys = PhysicalRect {
        x: 10.0,
        y: 20.0,
        width: 100.0,
        height: 50.0,
    };
    assert_arr4(
        compute_content_clip(&style, phys, [2.0, 3.0, 4.0, 5.0], [0.0, 0.0, 200.0, 200.0]),
        [0.0, 0.0, 200.0, 200.0],
    );
    style.overflow = 1;
    style.overflow_y = 0; // inherits `overflow = 1` (Hidden) on Y axis
    assert_arr4(
        compute_content_clip(&style, phys, [2.0, 3.0, 4.0, 5.0], [0.0, 0.0, 200.0, 200.0]),
        [15.0, 22.0, 107.0, 66.0],
    );

    // Degraded backdrop background & FX fill fallbacks.
    let fx_explicit = NodeEffectExt {
        backdrop_fallback_color: literal(0x1122_33FF),
        ..NodeEffectExt::default()
    };
    assert_eq!(
        resolve_degraded_backdrop_background(&fx_explicit, literal(0x0000_0040), true),
        literal(0x1122_33FF)
    );
    let fx_none = NodeEffectExt::default();
    assert_eq!(
        resolve_degraded_backdrop_background(&fx_none, literal(0), true),
        SURFACE_FALLBACK_TOKEN
    );
    assert_eq!(
        resolve_degraded_backdrop_background(&fx_none, literal(0), false),
        literal(0)
    );
    assert_eq!(
        resolve_degraded_backdrop_background(&fx_none, literal(0xAABB_CC20), false).literal_rgba8,
        0xAABB_CCF0
    );
    assert_eq!(
        resolve_degraded_backdrop_background(&fx_none, literal(0xAABB_CCFF), false).literal_rgba8,
        0xAABB_CCFF
    );
    assert_eq!(
        resolve_degraded_backdrop_background(&fx_none, scaled_token, false).literal_rgba8,
        THEME_ALPHA_SCALE_FLAG | 0x00F0
    );
    assert_eq!(
        resolve_degraded_backdrop_background(&fx_none, SURFACE_FALLBACK_TOKEN, false),
        SURFACE_FALLBACK_TOKEN
    );

    let fx_desc_vis = GpuFxDescriptor {
        color0: literal(0x4455_66FF),
        ..GpuFxDescriptor::default()
    };
    assert_eq!(resolve_degraded_fx_fill(&fx_desc_vis), literal(0x4455_66FF));
    assert_eq!(
        resolve_degraded_fx_fill(&GpuFxDescriptor::default()),
        SURFACE_FALLBACK_TOKEN
    );
}

#[test]
fn paint_common_image_fit_and_tiny_skia_path() {
    let box_px = PhysicalRect {
        x: 0.0,
        y: 0.0,
        width: 100.0,
        height: 50.0,
    };
    let full_uv = [0.0, 0.0, 1.0, 1.0];
    let (r_zero, uv_zero) =
        compute_fitted_image_rect_and_uv(box_px, 0.0, 50.0, 1.0, full_uv, IMAGE_FIT_COVER, None);
    assert_arr4(r_zero, [0.0, 0.0, 100.0, 50.0]);
    assert_arr4(uv_zero, full_uv);

    let crop = ImageCrop {
        flags: IMAGE_CROP_FLAG_HAS_SOURCE_RECT,
        src_x: 0.1,
        src_y: 0.1,
        src_w: 0.8,
        src_h: 0.8,
        focal_x: 0.25,
        focal_y: 0.75,
        zoom: 2.0,
    };
    let (cover_rect, cover_uv) = compute_fitted_image_rect_and_uv(
        box_px,
        200.0,
        200.0,
        1.0,
        full_uv,
        IMAGE_FIT_COVER,
        Some(&crop),
    );
    assert_arr4(cover_rect, [0.0, 0.0, 100.0, 50.0]);
    assert!(cover_uv[2] > cover_uv[0] && cover_uv[3] > cover_uv[1]);

    let (contain_rect, _) = compute_fitted_image_rect_and_uv(
        box_px,
        50.0,
        50.0,
        1.0,
        full_uv,
        IMAGE_FIT_CONTAIN,
        Some(&crop),
    );
    assert!((contain_rect[2] - 50.0).abs() < 1e-4);
    assert!((contain_rect[3] - 50.0).abs() < 1e-4);

    let (none_rect, _) =
        compute_fitted_image_rect_and_uv(box_px, 40.0, 20.0, 1.0, full_uv, IMAGE_FIT_NONE, None);
    assert!((none_rect[2] - 40.0).abs() < 1e-4);
    assert!((none_rect[3] - 20.0).abs() < 1e-4);

    let (stretch_rect, stretch_uv) = compute_fitted_image_rect_and_uv(
        box_px,
        50.0,
        50.0,
        1.0,
        full_uv,
        IMAGE_FIT_FILL,
        Some(&crop),
    );
    assert_arr4(stretch_rect, [0.0, 0.0, 100.0, 50.0]);
    assert!(stretch_uv[2] > stretch_uv[0]);

    let valid_pts = [
        CanvasPoint {
            x: CANVAS_PATH_VERB_MOVE_TO as f32,
            y: 0.0,
        },
        CanvasPoint { x: 0.0, y: 0.0 },
        CanvasPoint {
            x: CANVAS_PATH_VERB_LINE_TO as f32,
            y: 0.0,
        },
        CanvasPoint { x: 10.0, y: 0.0 },
        CanvasPoint {
            x: CANVAS_PATH_VERB_QUAD_TO as f32,
            y: 0.0,
        },
        CanvasPoint { x: 15.0, y: 5.0 },
        CanvasPoint { x: 10.0, y: 10.0 },
        CanvasPoint {
            x: CANVAS_PATH_VERB_CUBIC_TO as f32,
            y: 0.0,
        },
        CanvasPoint { x: 8.0, y: 12.0 },
        CanvasPoint { x: 2.0, y: 12.0 },
        CanvasPoint { x: 0.0, y: 10.0 },
        CanvasPoint {
            x: CANVAS_PATH_VERB_CLOSE as f32,
            y: 0.0,
        },
    ];
    assert!(build_tiny_skia_path(&valid_pts).is_some());
    assert!(build_tiny_skia_path(&[CanvasPoint { x: 999.0, y: 0.0 }]).is_none());
    assert!(build_tiny_skia_path(&[CanvasPoint {
        x: CANVAS_PATH_VERB_MOVE_TO as f32,
        y: 0.0
    }])
    .is_none());
}

#[test]
#[allow(clippy::too_many_lines)]
fn paint_common_media_box_text_box_and_hero_overlay() {
    let mut style = default_style();
    style.padding = Edges {
        top: 2.0,
        right: 2.0,
        bottom: 2.0,
        left: 2.0,
    };
    style.flags = 1_u32 << STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT;
    let node = ElementNode {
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
    };
    let nodes = [node];
    let mut boxes = [LayoutBox {
        x: 0.0,
        y: 0.0,
        width: 100.0,
        height: 50.0,
        content_width: 100.0,
        content_height: 50.0,
    }];
    let visual_effects = [VisualEffect {
        opacity: 0.9,
        scale_x: 1.0,
        scale_y: 1.0,
        translate_x: 0.0,
        translate_y: 0.0,
        rotation_radians: 0.0,
        origin_x: 0.5,
        origin_y: 0.5,
    }];
    let node_effects = [NodeEffectExt {
        flags: NODE_EFFECT_FLAG_HERO_OVERLAY,
        ..NodeEffectExt::default()
    }];
    let node_effect_indices = [1_u16];
    let packet = ValidatedFramePacket {
        nodes: &nodes,
        utf8_bytes: &[],
        layout_boxes_out: &mut boxes,
        root_node_index: 0,
        logical_width: 100.0,
        logical_height: 50.0,
        dpi_scale: 1.0,
        os_text_scale: 1.0,
        frame_flags: 0,
        capability_mask: 0,
        visual_effects: &visual_effects,
        ripples: &[],
        node_exts: &[],
        node_ext_indices: &[],
        rich_text_spans: &[],
        gradients: &[],
        image_crops: &[],
        canvas_commands: &[],
        canvas_points: &[],
        node_effects: &node_effects,
        node_effect_indices: &node_effect_indices,
        extra_shadows: &[],
        node_layout_exts: &[],
        selection_highlights: &[],
        fx_descriptors: &[],
        inner_shadows: &[],
        light_scenes: &[],
        light_sources: &[],
        light_occluders: &[],
    };
    assert!(node_visual_effect(&packet, 0).is_some());
    assert!(is_node_hero_overlay(&packet, 0));
    let media = compute_media_box(
        &packet,
        0,
        [0.0; 4],
        [4.0; 4],
        [0.0, 0.0, 100.0, 50.0],
        Transform2D::IDENTITY,
        false,
        false,
    );
    assert!(media.is_some());
    assert!(compute_visible_text_content_box(
        &packet.layout_boxes_out[0],
        &packet.nodes[0].style,
        [0.0; 4],
        1.0,
        [0.0, 0.0, 100.0, 50.0],
        Transform2D::IDENTITY,
    )
    .is_some());
    assert!(compute_visible_text_content_box(
        &packet.layout_boxes_out[0],
        &packet.nodes[0].style,
        [0.0; 4],
        1.0,
        [200.0, 200.0, 300.0, 300.0],
        Transform2D::IDENTITY,
    )
    .is_none());
}
