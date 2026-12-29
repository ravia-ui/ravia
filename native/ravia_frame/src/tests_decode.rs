//! Frozen discriminants and layout, packed-flag decoding, and the lookups of a validated packet.

use std::mem::{align_of, offset_of, size_of};

use crate::abi::{
    validate_frame_packet, ColorToken, DimensionUnit, FramePacket, LayoutBox, RaviaStatus, Style,
    ThemePalette, ELEMENT_KIND_CONTAINER, ELEMENT_KIND_GPU_VIEWPORT, ELEMENT_KIND_IMAGE,
    ELEMENT_KIND_NATIVE_HOST, ELEMENT_KIND_TEXT, ELEMENT_KIND_VIDEO, IMAGE_FIT_FILL,
    IMAGE_FIT_NONE, STYLE_FLAG_ASPECT_RATIO_SHIFT, STYLE_FLAG_IMAGE_FIT_SHIFT, THEME_SLOT_COUNT,
};
use crate::abi_m14::{
    RaviaNativeRendererCapabilities, CPU_MAX_BUFFER_MIB, CPU_MAX_DIMENSION,
    NATIVE_RENDERER_CAP_HARDWARE_PROBE_SUPPORTED, NATIVE_RENDERER_CAP_SOFTWARE_COMPILED,
    NATIVE_RENDERER_CAP_SYSTEM_SOFTWARE_PROBE_SUPPORTED, RENDERER_CAP_ABI_VERSION,
};
use crate::abi_m4b::{
    STYLE_FLAG_DISPLAY_GRID, STYLE_FLAG_GRID_AUTO_FIT, STYLE_FLAG_GRID_ITEM_SPAN,
};
use crate::abi_m5a::{
    NodeExt, RichTextSpan, ELEMENT_KIND_RICH_TEXT, NODE_EXT_FLAG_HAS_CUSTOM_ASPECT_RATIO,
    NODE_EXT_FLAG_HAS_GRADIENT, NODE_EXT_FLAG_HAS_IMAGE_CROP, NODE_EXT_FLAG_IGNORE_TEXT_SCALE,
    NODE_EXT_FLAG_ITALIC, NODE_EXT_FLAG_STRIKETHROUGH, NODE_EXT_FLAG_TABULAR_NUMS,
    NODE_EXT_FLAG_TEXT_ALIGN_SHIFT, NODE_EXT_FLAG_TEXT_OVERFLOW_SHIFT, NODE_EXT_FLAG_UNDERLINE,
    RICH_SPAN_FLAG_ITALIC_SET, RICH_SPAN_FLAG_ITALIC_VAL, RICH_SPAN_FLAG_STRIKETHROUGH_SET,
    RICH_SPAN_FLAG_STRIKETHROUGH_VAL, RICH_SPAN_FLAG_TABULAR_NUMS_SET,
    RICH_SPAN_FLAG_TABULAR_NUMS_VAL, RICH_SPAN_FLAG_UNDERLINE_SET, RICH_SPAN_FLAG_UNDERLINE_VAL,
    TEXT_ALIGN_END, TEXT_ALIGN_START, TEXT_OVERFLOW_DEFAULT, TEXT_OVERFLOW_FADE,
};
use crate::abi_m5a2::{GradientSpec, ImageCrop, GRADIENT_KIND_LINEAR};
use crate::abi_m5b1::{CanvasCommand, CANVAS_OP_RECT, ELEMENT_KIND_CANVAS};
use crate::abi_m6c::{
    ExtraShadow, NodeEffectExt, MAX_BACKDROP_SATURATION, MAX_BLUR_RADIUS_PX,
    NODE_EFFECT_FLAG_BACKDROP_ACTIVE, NODE_EFFECT_FLAG_BACKDROP_FALLBACK_SOLID,
    NODE_EFFECT_FLAG_FOREGROUND_BLUR_DECAL, NODE_EFFECT_FLAG_HAS_BACKDROP_SATURATION,
    NODE_EFFECT_FLAG_HERO_OVERLAY,
};
use crate::abi_m7a::{NodeLayoutExt, FRAME_FLAG_DEFAULT_RTL};
use crate::abi_video::RaviaVideoHandle;
use crate::abi_viewport::{RaviaGpuBufferHandle, RaviaGpuPipelineHandle, RaviaViewportHandle};
use crate::tests_support::{default_style, literal_color, make_node};

fn near(actual: f32, expected: f32) {
    assert!((actual - expected).abs() < 1e-5, "{actual} != {expected}");
}

#[test]
fn layout_box_and_discriminants_match_the_managed_abi() {
    assert_eq!((size_of::<LayoutBox>(), align_of::<LayoutBox>()), (24, 4));
    assert_eq!(
        [
            offset_of!(LayoutBox, x),
            offset_of!(LayoutBox, y),
            offset_of!(LayoutBox, width),
            offset_of!(LayoutBox, height),
            offset_of!(LayoutBox, content_width),
            offset_of!(LayoutBox, content_height),
        ],
        [0, 4, 8, 12, 16, 20]
    );

    let statuses = [
        RaviaStatus::Ok,
        RaviaStatus::InvalidArgument,
        RaviaStatus::NullPointer,
        RaviaStatus::InvalidPacket,
        RaviaStatus::OutOfMemory,
        RaviaStatus::GpuInitFailed,
        RaviaStatus::SurfaceLost,
        RaviaStatus::RenderFailed,
        RaviaStatus::InvalidUtf8,
        RaviaStatus::ImageDecodeFailed,
        RaviaStatus::ImageTooLarge,
        RaviaStatus::CacheInvalidated,
        RaviaStatus::ShaderCompileFailed,
        RaviaStatus::InvalidHandle,
        RaviaStatus::BudgetExceeded,
        RaviaStatus::UnsupportedFormat,
        RaviaStatus::Unsupported,
        RaviaStatus::SurfaceTimeout,
    ];
    for (value, status) in statuses.into_iter().enumerate() {
        assert_eq!(status as usize, value);
    }
    assert_eq!(RaviaStatus::InternalPanic as u32, 255);
    assert_eq!(
        [
            DimensionUnit::Auto as u32,
            DimensionUnit::Pixels as u32,
            DimensionUnit::Percent as u32
        ],
        [0, 1, 2]
    );
}

#[test]
fn capability_report_states_the_callers_software_renderer() {
    let probes = NATIVE_RENDERER_CAP_HARDWARE_PROBE_SUPPORTED
        | NATIVE_RENDERER_CAP_SYSTEM_SOFTWARE_PROBE_SUPPORTED;
    let without = RaviaNativeRendererCapabilities::new(false);
    assert_eq!(without.flags, probes);
    assert_eq!(without.abi_version, RENDERER_CAP_ABI_VERSION);
    assert_eq!(without.max_cpu_width, CPU_MAX_DIMENSION);
    assert_eq!(without.max_cpu_height, CPU_MAX_DIMENSION);
    assert_eq!(without.max_cpu_buffer_mib, CPU_MAX_BUFFER_MIB);
    assert_eq!(
        RaviaNativeRendererCapabilities::new(true),
        RaviaNativeRendererCapabilities {
            flags: probes | NATIVE_RENDERER_CAP_SOFTWARE_COMPILED,
            ..without
        }
    );
}

#[test]
fn style_flags_decode_overflow_fit_ratio_and_grid() {
    let style = default_style();
    // `overflow_y`: 0 follows `overflow`, 1 visible, 2 hidden, 3 scroll.
    for (overflow, overflow_y, expected) in [
        (0, 0, (0, 0)),
        (1, 0, (1, 1)),
        (2, 0, (2, 2)),
        (2, 1, (2, 0)),
        (0, 2, (0, 1)),
        (1, 3, (1, 2)),
        (9, 0, (0, 0)),
    ] {
        let s = Style {
            overflow,
            overflow_y,
            ..style
        };
        assert_eq!(
            (s.effective_overflow_x(), s.effective_overflow_y()),
            expected,
            "{overflow} {overflow_y}"
        );
    }

    let flags = |flags| Style { flags, ..style };
    for fit in IMAGE_FIT_FILL..=IMAGE_FIT_NONE {
        let s = flags(u32::from(fit) << STYLE_FLAG_IMAGE_FIT_SHIFT);
        assert_eq!(s.image_fit(), fit);
    }
    assert_eq!(
        flags(7 << STYLE_FLAG_IMAGE_FIT_SHIFT).image_fit(),
        IMAGE_FIT_FILL
    );
    let ratios = [
        None,
        Some(1.0),
        Some(16.0 / 9.0),
        Some(4.0 / 3.0),
        Some(9.0 / 16.0),
        None,
    ];
    for (raw, ratio) in ratios.into_iter().enumerate() {
        let s = flags((raw as u32) << STYLE_FLAG_ASPECT_RATIO_SHIFT);
        assert_eq!(s.aspect_ratio(), ratio, "{raw}");
    }

    assert!(!style.is_grid() && !style.is_grid_auto_fit() && !style.has_grid_item_span());
    assert_eq!((style.grid_col_span(), style.grid_row_span()), (0, 0));
    let mut grid = flags(STYLE_FLAG_DISPLAY_GRID | STYLE_FLAG_GRID_ITEM_SPAN);
    assert!(grid.is_grid() && !grid.is_grid_auto_fit());
    grid.flex_basis.unit = 3 | (2 << 8);
    assert_eq!((grid.grid_col_span(), grid.grid_row_span()), (3, 2));
    for (direction, columns) in [(0, 1), (7, 7), (24, 24), (200, 24)] {
        grid.direction = direction;
        assert_eq!(grid.grid_columns(), columns);
    }
    grid.flags |= STYLE_FLAG_GRID_AUTO_FIT;
    assert!(grid.is_grid_auto_fit());
    (grid.direction, grid.flex_wrap) = (0x2C, 0x01);
    assert_eq!(grid.grid_auto_fit_min_px(), 300);
    (grid.direction, grid.flex_wrap) = (0, 0);
    assert_eq!(grid.grid_auto_fit_min_px(), 1);
}

#[test]
fn color_tokens_and_default_palette_resolve_slots() {
    let slot = |palette_index| ColorToken {
        palette_index,
        reserved: 0,
        literal_rgba8: 0,
    };
    assert_eq!(slot(5).gpu_palette_tag(), 5);
    assert_eq!(slot(THEME_SLOT_COUNT as u16).gpu_palette_tag(), 64);
    assert!(!slot(0).is_visible() && slot(5).is_visible());
    assert!(!slot(THEME_SLOT_COUNT as u16).is_visible());
    assert!(!literal_color(0xFFFF_FF00).is_visible() && literal_color(1).is_visible());

    let palette = ThemePalette::default();
    for (index, color) in palette.colors.iter().enumerate() {
        let expected = if index == 6 { 1.0 } else { 0.0 };
        assert!(color.iter().all(|c| (c - expected).abs() < f32::EPSILON));
    }
}

#[test]
fn node_ext_decodes_text_flags_and_sanitizes_numbers() {
    let plain = NodeExt::default();
    assert!(!plain.is_italic() && !plain.is_tabular_nums() && !plain.ignore_text_scale());
    assert!(!plain.is_underline() && !plain.is_strikethrough());
    assert_eq!(plain.custom_aspect_ratio(), None);

    let flagged = |flags| NodeExt { flags, ..plain };
    assert!(flagged(NODE_EXT_FLAG_ITALIC).is_italic());
    assert!(flagged(NODE_EXT_FLAG_TABULAR_NUMS).is_tabular_nums());
    assert!(flagged(NODE_EXT_FLAG_IGNORE_TEXT_SCALE).ignore_text_scale());
    assert!(flagged(NODE_EXT_FLAG_UNDERLINE).is_underline());
    assert!(flagged(NODE_EXT_FLAG_STRIKETHROUGH).is_strikethrough());
    // The unused fourth value of each 2-bit field falls back to the default.
    for (raw, align, overflow) in [
        (0, TEXT_ALIGN_START, TEXT_OVERFLOW_DEFAULT),
        (2, TEXT_ALIGN_END, TEXT_OVERFLOW_FADE),
        (3, TEXT_ALIGN_START, TEXT_OVERFLOW_DEFAULT),
    ] {
        let aligned = flagged(raw << NODE_EXT_FLAG_TEXT_ALIGN_SHIFT);
        assert_eq!(aligned.text_align(), align);
        let clipped = flagged(raw << NODE_EXT_FLAG_TEXT_OVERFLOW_SHIFT);
        assert_eq!(clipped.text_overflow(), overflow);
    }
    for (raw, safe) in [(2.5, 2.5), (-100.0, -64.0), (999.0, 256.0), (f32::NAN, 0.0)] {
        let spaced = NodeExt {
            letter_spacing_px: raw,
            ..plain
        };
        near(spaced.safe_letter_spacing(), safe);
    }
    let ratio = NodeExt {
        flags: NODE_EXT_FLAG_HAS_CUSTOM_ASPECT_RATIO,
        custom_aspect_ratio: 1.5,
        ..plain
    };
    assert_eq!(ratio.custom_aspect_ratio(), Some(1.5));
}

#[test]
fn rich_spans_override_only_the_styles_they_set() {
    type Resolve = fn(RichTextSpan, bool) -> bool;
    let styles: [(u16, u16, Resolve); 4] = [
        (
            RICH_SPAN_FLAG_ITALIC_SET,
            RICH_SPAN_FLAG_ITALIC_VAL,
            RichTextSpan::resolve_italic,
        ),
        (
            RICH_SPAN_FLAG_UNDERLINE_SET,
            RICH_SPAN_FLAG_UNDERLINE_VAL,
            RichTextSpan::resolve_underline,
        ),
        (
            RICH_SPAN_FLAG_STRIKETHROUGH_SET,
            RICH_SPAN_FLAG_STRIKETHROUGH_VAL,
            RichTextSpan::resolve_strikethrough,
        ),
        (
            RICH_SPAN_FLAG_TABULAR_NUMS_SET,
            RICH_SPAN_FLAG_TABULAR_NUMS_VAL,
            RichTextSpan::resolve_tabular_nums,
        ),
    ];
    for (set, val, resolve) in styles {
        let span = |flags| RichTextSpan {
            flags,
            ..RichTextSpan::default()
        };
        for inherited in [false, true] {
            assert_eq!(resolve(span(0), inherited), inherited);
            assert_eq!(
                resolve(span(val), inherited),
                inherited,
                "value without set"
            );
            assert!(!resolve(span(set), inherited));
            assert!(resolve(span(set | val), inherited));
        }
    }
    let mut span = RichTextSpan::default();
    assert!(!span.has_color_override());
    span.color.palette_index = 3;
    assert!(span.has_color_override());
}

#[test]
fn node_effects_decode_flags_and_clamp_blur_and_saturation() {
    let plain = NodeEffectExt::default();
    assert!(!plain.is_backdrop_active() && !plain.is_foreground_blur_decal());
    assert!(!plain.is_backdrop_fallback_solid() && !plain.is_hero_overlay());
    let flagged = |flags| NodeEffectExt { flags, ..plain };
    assert!(flagged(NODE_EFFECT_FLAG_BACKDROP_ACTIVE).is_backdrop_active());
    assert!(flagged(NODE_EFFECT_FLAG_FOREGROUND_BLUR_DECAL).is_foreground_blur_decal());
    assert!(flagged(NODE_EFFECT_FLAG_BACKDROP_FALLBACK_SOLID).is_backdrop_fallback_solid());
    assert!(flagged(NODE_EFFECT_FLAG_HERO_OVERLAY).is_hero_overlay());

    for (raw, safe) in [
        (8.0, 8.0),
        (1e6, MAX_BLUR_RADIUS_PX),
        (-1.0, 0.0),
        (f32::NAN, 0.0),
    ] {
        let fx = NodeEffectExt {
            backdrop_blur_px: raw,
            foreground_blur_px: raw,
            ..plain
        };
        near(fx.safe_backdrop_blur_px(), safe);
        near(fx.safe_foreground_blur_px(), safe);
    }
    for (raw, safe) in [
        (1.8, 1.8),
        (-1.0, 0.0),
        (1e6, MAX_BACKDROP_SATURATION),
        (f32::NAN, 1.0),
    ] {
        let mut fx = flagged(NODE_EFFECT_FLAG_HAS_BACKDROP_SATURATION);
        fx.backdrop_saturation = raw;
        near(fx.safe_backdrop_saturation(), safe);
        fx.flags = 0;
        near(fx.safe_backdrop_saturation(), 1.0);
    }
}

#[test]
fn canvas_commands_decode_packed_aux_and_path_fields() {
    let mut cmd = CanvasCommand::default();
    near(cmd.image_opacity(), 1.0);
    cmd.aux = u16::MAX;
    near(cmd.image_opacity(), 0.0);
    cmd.aux = (2 << 10) | (1 << 12);
    assert_eq!(cmd.shape_blend_mode(), 2);
    assert!(cmd.path_fill_rule_even_odd());
    cmd.flags = 3 << 1;
    assert_eq!(cmd.flags_blend_mode(), 3);
    cmd.params[6] = 258.0;
    assert_eq!(cmd.path_cap_join(), (2, 1));
    for (raw, index) in [(0.0, 0), (3.0, 3), (512.0, 512), (513.0, 0), (f32::NAN, 0)] {
        cmd.params[7] = raw;
        assert_eq!(cmd.path_stroke_gradient_index(), index);
    }

    let gradient = GradientSpec {
        stop0_pos_u16: 0,
        stop1_pos_u16: 13_107,
        ..GradientSpec::default()
    };
    let [first, middle, last] = gradient.stop_positions();
    near(first, 0.0);
    near(middle, 0.2);
    near(last, 1.0);
}

#[test]
fn handles_need_an_id_and_a_generation() {
    for (id, generation, valid) in [(0, 0, false), (1, 0, false), (0, 1, false), (1, 1, true)] {
        assert_eq!(RaviaVideoHandle { id, generation }.is_valid(), valid);
        assert_eq!(RaviaViewportHandle { id, generation }.is_valid(), valid);
        assert_eq!(RaviaGpuPipelineHandle { id, generation }.is_valid(), valid);
        assert_eq!(RaviaGpuBufferHandle { id, generation }.is_valid(), valid);
    }
    let node = |kind| {
        let mut node = make_node(kind, default_style());
        (node.text_utf8_offset, node.text_utf8_length) = (7, 3);
        node
    };
    let image = node(ELEMENT_KIND_IMAGE).image_handle();
    assert_eq!((image.id, image.generation), (7, 3));
    let viewport = node(ELEMENT_KIND_GPU_VIEWPORT).viewport_handle();
    assert_eq!((viewport.id, viewport.generation), (7, 3));
    let video = node(ELEMENT_KIND_VIDEO).video_handle();
    assert_eq!((video.id, video.generation), (7, 3));
    assert_eq!(node(ELEMENT_KIND_NATIVE_HOST).native_host_id(), 7);
}

#[test]
fn text_and_image_lookups_return_the_entries_each_node_owns() {
    let slab = b"title body";
    let mut nodes = [make_node(ELEMENT_KIND_CONTAINER, default_style()); 4];
    (nodes[0].first_child_index, nodes[0].child_count) = (1, 3);
    (nodes[1].kind, nodes[1].next_sibling_index) = (ELEMENT_KIND_RICH_TEXT, 2);
    (nodes[1].text_utf8_offset, nodes[1].text_utf8_length) = (6, 4);
    (nodes[2].kind, nodes[2].next_sibling_index) = (ELEMENT_KIND_IMAGE, 3);
    nodes[3].kind = ELEMENT_KIND_TEXT;
    let mut boxes = [LayoutBox::default(); 4];

    let ext_indices = [0_u16, 1, 2, 0];
    let exts = [
        NodeExt {
            rich_span_start: 1,
            rich_span_count: 1,
            ..NodeExt::default()
        },
        NodeExt {
            flags: NODE_EXT_FLAG_HAS_IMAGE_CROP | NODE_EXT_FLAG_HAS_GRADIENT,
            visual_ext_index: 1 | (1 << 16),
            canvas_cmd_start: 9,
            canvas_cmd_count: 2,
            ..NodeExt::default()
        },
    ];
    let spans = [2, 4].map(|byte_length| RichTextSpan {
        byte_length,
        letter_spacing_px: 0.0,
        ..RichTextSpan::default()
    });
    let crops = [ImageCrop::default()];
    let gradients = [GradientSpec {
        kind: GRADIENT_KIND_LINEAR,
        stop_count: 2,
        ..GradientSpec::default()
    }];
    let pkt = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        node_count: 4,
        root_node_index: 0,
        utf8_bytes: slab.as_ptr(),
        utf8_byte_count: slab.len() as u32,
        node_ext_indices: ext_indices.as_ptr(),
        node_exts: exts.as_ptr(),
        node_ext_count: 2,
        rich_text_spans: spans.as_ptr(),
        rich_text_span_count: 2,
        image_crops: crops.as_ptr(),
        image_crop_count: 1,
        gradients: gradients.as_ptr(),
        gradient_count: 1,
        ..FramePacket::empty()
    };
    // SAFETY: Every table above outlives the view and matches its count.
    let view = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid scene");

    assert_eq!(view.node_text(&nodes[1]), "body");
    assert_eq!(view.node_text(&nodes[3]), "");
    let mut outside = nodes[1];
    outside.text_utf8_offset = 8;
    assert_eq!(view.node_text(&outside), "");

    assert_eq!((view.node_ext(0), view.node_ext(99)), (None, None));
    assert_eq!(view.rich_spans_for(&exts[0]), &spans[1..]);
    assert!(view.rich_spans_for(&exts[1]).is_empty());
    // A range past its table gives an empty slice instead of a panic.
    let past = NodeExt {
        rich_span_start: 2,
        rich_span_count: 5,
        ..NodeExt::default()
    };
    assert!(view.rich_spans_for(&past).is_empty());
    assert_eq!(view.node_image_crop(2), Some(&crops[0]));
    assert_eq!(view.node_gradient(2), Some(&gradients[0]));
    assert_eq!(
        (view.node_image_crop(1), view.node_gradient(1)),
        (None, None)
    );

    // Placeholder handle fields apply to image nodes only.
    let (handle, alpha, synthetic) = view.node_image_crossfade(2);
    assert_eq!((handle.id, handle.generation), (9, 2));
    assert_eq!((alpha, synthetic), (None, false));
    assert!(!view.node_image_crossfade(1).0.is_valid());
}

#[test]
fn canvas_effect_and_layout_lookups_return_the_entries_each_node_owns() {
    let mut nodes = [make_node(ELEMENT_KIND_CONTAINER, default_style()); 2];
    (nodes[0].first_child_index, nodes[0].child_count) = (1, 1);
    nodes[1].kind = ELEMENT_KIND_CANVAS;
    let mut boxes = [LayoutBox::default(); 2];

    let ext_indices = [1_u16, 2];
    let exts = [
        NodeExt::default(),
        NodeExt {
            canvas_cmd_start: 1,
            canvas_cmd_count: 1,
            ..NodeExt::default()
        },
    ];
    let commands = [0, 5].map(|u0| CanvasCommand {
        op: CANVAS_OP_RECT,
        u0,
        ..CanvasCommand::default()
    });
    let effect_indices = [1_u16, 0];
    let effects = [NodeEffectExt {
        extra_shadow_start: 1,
        extra_shadow_count: 1,
        ..NodeEffectExt::default()
    }];
    let shadows = [2.0, 8.0].map(|blur_px| ExtraShadow {
        blur_px,
        ..ExtraShadow::default()
    });
    let layout_exts = [NodeLayoutExt::default(); 2];
    let pkt = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        node_count: 2,
        root_node_index: 0,
        frame_flags: FRAME_FLAG_DEFAULT_RTL,
        node_ext_indices: ext_indices.as_ptr(),
        node_exts: exts.as_ptr(),
        node_ext_count: 2,
        canvas_commands: commands.as_ptr(),
        canvas_command_count: 2,
        node_effect_indices: effect_indices.as_ptr(),
        node_effects: effects.as_ptr(),
        node_effect_count: 1,
        extra_shadows: shadows.as_ptr(),
        extra_shadow_count: 2,
        node_layout_exts: layout_exts.as_ptr(),
        ..FramePacket::empty()
    };
    // SAFETY: Every table above outlives the view and matches its count.
    let view = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid scene");

    assert!(view.is_default_rtl());
    assert_eq!(view.node_canvas_commands(1), &commands[1..]);
    assert!(view.node_canvas_commands(0).is_empty());
    assert!(view.node_canvas_commands(9).is_empty());

    let effect = view.node_effect(0).expect("root effect");
    assert_eq!(view.extra_shadows_for(effect), &shadows[1..]);
    assert!(view.extra_shadows_for(&NodeEffectExt::default()).is_empty());
    assert_eq!(view.node_effect(1), None);
    assert_eq!(view.node_layout_ext(1), Some(&layout_exts[1]));
    assert_eq!(view.node_layout_ext(2), None);
}
