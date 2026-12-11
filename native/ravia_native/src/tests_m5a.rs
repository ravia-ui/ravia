//! Unit, ABI validation, custom font, color-emoji atlas, `<RichText>`, `SelectionHighlight`,
//! `LayoutCache`, and headless GPU pixel tests for `M5a.1`.

use std::mem::{align_of, size_of};
use std::ptr;

use crate::abi::{
    validate_frame_packet, ColorToken, Corners, Dimension, DimensionUnit, Edges, ElementNode,
    FramePacket, LayoutBox, RaviaStatus, Style, ThemePalette, ELEMENT_KIND_CONTAINER,
    ELEMENT_KIND_TEXT, LITERAL_PALETTE_SENTINEL, NONE_INDEX, UTF8_CAPACITY_BYTES,
};
use crate::abi_m4b::SelectionRect;
use crate::abi_m5a::{
    sanitize_os_text_scale, NodeExt, RichTextSpan, SelectionHighlight, ELEMENT_KIND_RICH_TEXT,
    MAX_NODE_EXTS, MAX_RICH_TEXT_SPANS, MAX_SELECTION_HIGHLIGHTS, NODE_EXT_FLAG_IGNORE_TEXT_SCALE,
    NODE_EXT_FLAG_ITALIC, NODE_EXT_FLAG_STRIKETHROUGH, NODE_EXT_FLAG_TABULAR_NUMS,
    NODE_EXT_FLAG_TEXT_ALIGN_SHIFT, NODE_EXT_FLAG_TEXT_OVERFLOW_SHIFT, NODE_EXT_FLAG_UNDERLINE,
    RICH_SPAN_FLAG_ITALIC_SET, RICH_SPAN_FLAG_ITALIC_VAL, RICH_SPAN_FLAG_STRIKETHROUGH_SET,
    RICH_SPAN_FLAG_STRIKETHROUGH_VAL, RICH_SPAN_FLAG_TABULAR_NUMS_SET,
    RICH_SPAN_FLAG_TABULAR_NUMS_VAL, RICH_SPAN_FLAG_UNDERLINE_SET, RICH_SPAN_FLAG_UNDERLINE_VAL,
    TEXT_ALIGN_CENTER, TEXT_ALIGN_END, TEXT_OVERFLOW_FADE,
};
use crate::abi_visual::VisualEffect;
use crate::atlas::GlyphAtlasKey;
use crate::atlas_color::{is_potential_emoji, premultiply_rgba8_in_place, ColorGlyphAtlas};
use crate::atlas_fonts::ExtTextRequest;
use crate::ffi_m5a::{
    ravia_font_register_file, ravia_font_register_memory, ravia_text_hit_test_ext,
    ravia_text_measure_selection_ext,
};
use crate::gpu::{PrimitiveInstance, RaviaHeadless};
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

fn literal_rgba(r: u8, g: u8, b: u8, a: u8) -> ColorToken {
    ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: ((u32::from(r)) << 24)
            | ((u32::from(g)) << 16)
            | ((u32::from(b)) << 8)
            | u32::from(a),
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

fn dark_palette() -> ThemePalette {
    let mut colors = [[0.0_f32; 4]; 64];
    colors[1] = [0.06, 0.07, 0.09, 1.0]; // AppBackground
    colors[2] = [0.11, 0.13, 0.17, 1.0]; // Surface
    colors[6] = [0.95, 0.96, 0.98, 1.0]; // TextPrimary
    colors[7] = [0.68, 0.72, 0.78, 1.0]; // TextSecondary
    colors[9] = [0.23, 0.51, 0.96, 1.0]; // Accent
    ThemePalette { colors }
}

fn light_palette() -> ThemePalette {
    let mut colors = [[0.0_f32; 4]; 64];
    colors[1] = [0.98, 0.98, 0.99, 1.0]; // AppBackground
    colors[2] = [1.0, 1.0, 1.0, 1.0]; // Surface
    colors[6] = [0.08, 0.09, 0.11, 1.0]; // TextPrimary
    colors[7] = [0.35, 0.38, 0.44, 1.0]; // TextSecondary
    colors[9] = [0.90, 0.22, 0.21, 1.0]; // Accent (distinct red for O(1) theme swap check)
    ThemePalette { colors }
}

#[test]
#[allow(clippy::too_many_lines)]
fn m5a1_abi_sizes_and_packet_validation() {
    assert_eq!(size_of::<ElementNode>(), 256);
    assert_eq!(size_of::<Style>(), 212);
    assert_eq!(size_of::<PrimitiveInstance>(), 80);
    assert_eq!(size_of::<NodeExt>(), 32);
    assert_eq!(align_of::<NodeExt>(), 4);
    assert_eq!(size_of::<RichTextSpan>(), 32);
    assert_eq!(align_of::<RichTextSpan>(), 4);
    assert_eq!(size_of::<SelectionHighlight>(), 24);
    assert_eq!(align_of::<SelectionHighlight>(), 4);
    assert_eq!(size_of::<FramePacket>(), 216);
    assert_eq!(align_of::<FramePacket>(), 8);
    assert_eq!(UTF8_CAPACITY_BYTES, 352_768);

    // os_text_scale sanitization
    assert!((sanitize_os_text_scale(0.0).unwrap() - 1.0).abs() < 1e-6);
    assert!((sanitize_os_text_scale(0.2).unwrap() - 0.5).abs() < 1e-6);
    assert!((sanitize_os_text_scale(10.0).unwrap() - 4.0).abs() < 1e-6);
    assert_eq!(
        sanitize_os_text_scale(-1.0),
        Err(RaviaStatus::InvalidArgument)
    );
    assert_eq!(
        sanitize_os_text_scale(f32::NAN),
        Err(RaviaStatus::InvalidArgument)
    );
    assert_eq!(
        sanitize_os_text_scale(f32::INFINITY),
        Err(RaviaStatus::InvalidArgument)
    );

    // Reject invalid UTF-8 char boundary in RichTextSpan and SelectionHighlight
    let text = "Hello ✨ world";
    let utf8 = text.as_bytes();
    let mut node = make_node(ELEMENT_KIND_RICH_TEXT, default_style());
    node.text_utf8_offset = 0;
    node.text_utf8_length = utf8.len() as u32;
    let nodes = [node];
    let mut boxes = [LayoutBox::default()];
    let ext_indices = [1u16];
    let exts = [NodeExt {
        rich_span_start: 0,
        rich_span_count: 1,
        ..NodeExt::default()
    }];
    // Byte 7 is inside the 3-byte UTF-8 sequence of '✨' (bytes 6..9)
    let bad_span = [RichTextSpan {
        byte_start: 7,
        byte_length: 2,
        letter_spacing_px: f32::NAN,
        ..RichTextSpan::default()
    }];
    let mut pkt = FramePacket::empty();
    pkt.nodes = nodes.as_ptr();
    pkt.layout_boxes_out = boxes.as_mut_ptr();
    pkt.utf8_bytes = utf8.as_ptr();
    pkt.node_count = 1;
    pkt.utf8_byte_count = utf8.len() as u32;
    pkt.root_node_index = 0;
    pkt.logical_width = 400.0;
    pkt.logical_height = 200.0;
    pkt.dpi_scale = 1.0;
    pkt.node_ext_indices = ext_indices.as_ptr();
    pkt.node_exts = exts.as_ptr();
    pkt.node_ext_count = 1;
    pkt.rich_text_spans = bad_span.as_ptr();
    pkt.rich_text_span_count = 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidUtf8)
    );

    // Valid char-boundary span succeeds, while invalid SelectionHighlight boundary fails
    let good_span = [RichTextSpan {
        byte_start: 0,
        byte_length: utf8.len() as u32,
        letter_spacing_px: f32::NAN,
        ..RichTextSpan::default()
    }];
    pkt.rich_text_spans = good_span.as_ptr();
    assert!(unsafe { validate_frame_packet(&raw const pkt) }.is_ok());

    let bad_hl = [SelectionHighlight {
        target_node_index: 0,
        start_byte: 7,
        end_byte: 9,
        color: literal_rgba(59, 130, 246, 92),
        reserved: 0,
    }];
    pkt.selection_highlights = bad_hl.as_ptr();
    pkt.selection_highlight_count = 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidUtf8)
    );

    // OOB target_node_index on SelectionHighlight fails
    let oob_hl = [SelectionHighlight {
        target_node_index: 5,
        start_byte: 0,
        end_byte: 5,
        color: literal_rgba(59, 130, 246, 92),
        reserved: 0,
    }];
    pkt.selection_highlights = oob_hl.as_ptr();
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    // Over-limit side-table counts fail cleanly
    pkt.selection_highlights = ptr::null();
    pkt.selection_highlight_count = (MAX_SELECTION_HIGHLIGHTS as u32) + 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
    pkt.selection_highlight_count = 0;
    pkt.node_ext_count = (MAX_NODE_EXTS as u32) + 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
    pkt.node_ext_count = 1;
    pkt.rich_text_span_count = (MAX_RICH_TEXT_SPANS as u32) + 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
}

#[test]
fn m5a1_color_emoji_predicate_premultiply_and_lazy_atlas() {
    // General Punctuation and ASCII must NEVER trigger OS emoji font mmap
    for ch in [
        'A', 'z', '0', ' ', '—', '–', '…', '•', '€', '£', '¥', 'é', 'ł',
    ] {
        assert!(
            !is_potential_emoji(ch),
            "non-emoji char U+{:04X} should not trigger emoji load",
            ch as u32
        );
    }
    for ch in ['📸', '✨', '🚀', '❤', '☀', '⭐', '\u{FE0F}'] {
        assert!(
            is_potential_emoji(ch),
            "emoji char U+{:04X} should trigger emoji load",
            ch as u32
        );
    }

    // Premultiply straight RGBA8 math
    let mut px = [200u8, 100, 50, 128, 255, 255, 255, 0, 10, 20, 30, 255];
    premultiply_rgba8_in_place(&mut px);
    assert_eq!(px[0], 100);
    assert_eq!(px[1], 50);
    assert_eq!(px[2], 25);
    assert_eq!(px[3], 128);
    assert_eq!(&px[4..8], &[0, 0, 0, 0]);
    assert_eq!(&px[8..12], &[10, 20, 30, 255]);

    // Lazy ColorGlyphAtlas starts unallocated (0 B) and grows 256 -> 512 -> 1024 with epoch bumps
    let mut color = ColorGlyphAtlas::new();
    assert!(!color.is_allocated());
    assert_eq!(color.epoch(), 0);
    assert_eq!(color.used_bytes(), 0);

    let key0 = GlyphAtlasKey {
        font_id: cosmic_text::fontdb::ID::dummy(),
        glyph_id: 1,
        font_weight: 400,
        font_size_quarter_px: 96,
        flags_bits: 0,
        subpixel_bin_x: 0,
        subpixel_bin_y: 0,
    };
    let sprite = color
        .pack_premultiplied(key0, 32, 32, 0, 28, vec![255u8; 32 * 32 * 4])
        .expect("pack first color glyph");
    assert!(color.is_allocated());
    assert_eq!(color.width(), 256);
    assert_eq!(color.height(), 256);
    assert_eq!(color.used_bytes(), 32 * 32 * 4);
    assert_eq!(sprite.width, 32);

    // Pack enough 100x100 color glyphs to force growth from 256 -> 512 and bump epoch
    let start_epoch = color.epoch();
    for i in 2..12u16 {
        let mut k = key0;
        k.glyph_id = i;
        let _ = color.pack_premultiplied(k, 100, 100, 0, 90, vec![200u8; 100 * 100 * 4]);
    }
    assert!(color.width() >= 512);
    assert!(color.epoch() > start_epoch);

    // ASCII + punctuation shaping on GlyphAtlas never allocates color_atlas
    let mut ctx = RaviaContext::new();
    let mut out_g = Vec::new();
    let mut out_d = Vec::new();
    let _ = ctx.atlas_mut().shape_and_rasterize_ext(
        "Hello — world… €100 • ok",
        ExtTextRequest {
            font_size: 16.0,
            line_height: 0.0,
            font_weight: 400,
            text_color: literal_rgba(255, 255, 255, 255),
            no_wrap: false,
            ellipsis: false,
            ext: None,
            spans: &[],
            max_width_logical: Some(300.0),
            dpi_scale: 1.0,
            os_text_scale: 1.0,
            text_direction: 0,
            ambient_rtl: false,
            is_text_align_physical: false,
        },
        [0.0, 0.0],
        100.0,
        &mut out_g,
        &mut out_d,
    );
    assert!(!ctx.atlas().color_atlas().is_allocated());
}

#[test]
#[allow(clippy::too_many_lines)]
fn m5a1_custom_font_ffi_typography_prewrap_and_layout_cache() {
    let mut ctx = RaviaContext::new();
    let font_bytes = include_bytes!("../assets/RaviaFallback-Regular.ttf");

    // Null/invalid FFI guards
    assert_eq!(
        unsafe {
            ravia_font_register_memory(
                ptr::null_mut(),
                1,
                font_bytes.as_ptr(),
                font_bytes.len() as u32,
            )
        },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe {
            ravia_font_register_memory(
                &raw mut ctx,
                0,
                font_bytes.as_ptr(),
                font_bytes.len() as u32,
            )
        },
        RaviaStatus::InvalidArgument
    );
    assert_eq!(
        unsafe { ravia_font_register_file(&raw mut ctx, 1, ptr::null(), 4) },
        RaviaStatus::NullPointer
    );

    // Valid memory registration under alias ID 1
    assert_eq!(
        unsafe {
            ravia_font_register_memory(
                &raw mut ctx,
                1,
                font_bytes.as_ptr(),
                font_bytes.len() as u32,
            )
        },
        RaviaStatus::Ok
    );

    // Valid file registration via mmap under alias ID 2
    let manifest_dir = std::path::Path::new(env!("CARGO_MANIFEST_DIR"));
    let font_path = manifest_dir.join("assets/RaviaFallback-Regular.ttf");
    let path_str = font_path.to_str().unwrap();
    assert_eq!(
        unsafe {
            ravia_font_register_file(&raw mut ctx, 2, path_str.as_ptr(), path_str.len() as u32)
        },
        RaviaStatus::Ok
    );

    // Pre-wrap letter_spacing & tabular-nums must respect max_width without overflow
    let wide_ext = NodeExt {
        font_family_id: 1,
        flags: NODE_EXT_FLAG_TABULAR_NUMS
            | NODE_EXT_FLAG_ITALIC
            | (u16::from(TEXT_ALIGN_CENTER) << NODE_EXT_FLAG_TEXT_ALIGN_SHIFT),
        letter_spacing_px: 3.0,
        ..NodeExt::default()
    };
    let max_w = 140.0_f32;
    let (w_wide, h_wide) = ctx.atlas_mut().measure_text_ext(
        "0123456789 0123456789 0123456789",
        ExtTextRequest {
            font_size: 16.0,
            line_height: 0.0,
            font_weight: 600,
            text_color: literal_rgba(255, 255, 255, 255),
            no_wrap: false,
            ellipsis: false,
            ext: Some(&wide_ext),
            spans: &[],
            max_width_logical: Some(max_w),
            dpi_scale: 1.0,
            os_text_scale: 1.0,
            text_direction: 0,
            ambient_rtl: false,
            is_text_align_physical: false,
        },
    );
    assert!(
        w_wide <= max_w + 1.0,
        "pre-wrap width {w_wide} exceeded max_width {max_w}"
    );
    assert!(
        h_wide > 24.0,
        "expected multi-line wrap height > 24, got {h_wide}"
    );

    // os_text_scale increases measured size unless IgnoreTextScale is set
    let (w_scale1, h_scale1) = ctx.atlas_mut().measure_text_ext(
        "Scale Check",
        ExtTextRequest {
            font_size: 16.0,
            line_height: 0.0,
            font_weight: 400,
            text_color: literal_rgba(255, 255, 255, 255),
            no_wrap: true,
            ellipsis: false,
            ext: None,
            spans: &[],
            max_width_logical: None,
            dpi_scale: 1.0,
            os_text_scale: 1.0,
            text_direction: 0,
            ambient_rtl: false,
            is_text_align_physical: false,
        },
    );
    let (w_scale2, h_scale2) = ctx.atlas_mut().measure_text_ext(
        "Scale Check",
        ExtTextRequest {
            font_size: 16.0,
            line_height: 0.0,
            font_weight: 400,
            text_color: literal_rgba(255, 255, 255, 255),
            no_wrap: true,
            ellipsis: false,
            ext: None,
            spans: &[],
            max_width_logical: None,
            dpi_scale: 1.0,
            os_text_scale: 2.0,
            text_direction: 0,
            ambient_rtl: false,
            is_text_align_physical: false,
        },
    );
    assert!(w_scale2 > w_scale1 * 1.5 && h_scale2 > h_scale1 * 1.5);

    let ignore_ext = NodeExt {
        flags: NODE_EXT_FLAG_IGNORE_TEXT_SCALE,
        ..NodeExt::default()
    };
    let (w_ignored, h_ignored) = ctx.atlas_mut().measure_text_ext(
        "Scale Check",
        ExtTextRequest {
            font_size: 16.0,
            line_height: 0.0,
            font_weight: 400,
            text_color: literal_rgba(255, 255, 255, 255),
            no_wrap: true,
            ellipsis: false,
            ext: Some(&ignore_ext),
            spans: &[],
            max_width_logical: None,
            dpi_scale: 1.0,
            os_text_scale: 2.0,
            text_direction: 0,
            ambient_rtl: false,
            is_text_align_physical: false,
        },
    );
    assert!((w_ignored - w_scale1).abs() < 0.5 && (h_ignored - h_scale1).abs() < 0.5);

    // RichText FFI hit-test & selection rects
    let rich_text = "Click here now";
    let rich_spans = [
        RichTextSpan {
            byte_start: 0,
            byte_length: 6,
            letter_spacing_px: f32::NAN,
            ..RichTextSpan::default()
        },
        RichTextSpan {
            byte_start: 6,
            byte_length: 4,
            color: literal_rgba(59, 130, 246, 255),
            letter_spacing_px: f32::NAN,
            font_weight: 700,
            flags: RICH_SPAN_FLAG_UNDERLINE_SET | RICH_SPAN_FLAG_UNDERLINE_VAL,
            link_id: 42,
            ..RichTextSpan::default()
        },
        RichTextSpan {
            byte_start: 10,
            byte_length: 4,
            letter_spacing_px: f32::NAN,
            ..RichTextSpan::default()
        },
    ];
    let mut rects = [SelectionRect::default(); 8];
    let mut rect_count = 0u32;
    assert_eq!(
        unsafe {
            ravia_text_measure_selection_ext(
                &raw mut ctx,
                rich_text.as_ptr(),
                rich_text.len() as u32,
                ptr::null(),
                rich_spans.as_ptr(),
                rich_spans.len() as u32,
                6,
                10,
                300.0,
                16.0,
                0.0,
                400,
                0,
                1.0,
                1.0,
                rects.as_mut_ptr(),
                rects.len() as u32,
                &raw mut rect_count,
            )
        },
        RaviaStatus::Ok
    );
    assert_eq!(rect_count, 1);
    assert!(rects[0].width > 10.0);

    // Hit-test middle of the "here" link span -> link_id == 42, span_index == 1
    let mid_x = rects[0].width.mul_add(0.5, rects[0].x);
    let mid_y = rects[0].height.mul_add(0.5, rects[0].y);
    let mut hit_byte = 0u32;
    let mut hit_span = 0u32;
    let mut hit_link = 0u16;
    assert_eq!(
        unsafe {
            ravia_text_hit_test_ext(
                &raw mut ctx,
                rich_text.as_ptr(),
                rich_text.len() as u32,
                ptr::null(),
                rich_spans.as_ptr(),
                rich_spans.len() as u32,
                mid_x,
                mid_y,
                300.0,
                16.0,
                0.0,
                400,
                0,
                1.0,
                1.0,
                &raw mut hit_byte,
                &raw mut hit_span,
                &raw mut hit_link,
            )
        },
        RaviaStatus::Ok
    );
    assert_eq!(hit_span, 1);
    assert_eq!(hit_link, 42);
    assert!((6..=10).contains(&hit_byte));

    // Hit-test far outside vertically -> link_id == 0
    assert_eq!(
        unsafe {
            ravia_text_hit_test_ext(
                &raw mut ctx,
                rich_text.as_ptr(),
                rich_text.len() as u32,
                ptr::null(),
                rich_spans.as_ptr(),
                rich_spans.len() as u32,
                mid_x,
                200.0,
                300.0,
                16.0,
                0.0,
                400,
                0,
                1.0,
                1.0,
                &raw mut hit_byte,
                &raw mut hit_span,
                &raw mut hit_link,
            )
        },
        RaviaStatus::Ok
    );
    assert_eq!(hit_link, 0);

    // LayoutCache soundness: changing only RichTextSpan.color or SelectionHighlight causes 0 relayouts!
    let mut rich_node = make_node(ELEMENT_KIND_RICH_TEXT, default_style());
    rich_node.text_utf8_offset = 0;
    rich_node.text_utf8_length = rich_text.len() as u32;
    let nodes = [rich_node];
    let mut boxes = [LayoutBox::default()];
    let ext_indices = [1u16];
    let exts = [NodeExt {
        rich_span_start: 0,
        rich_span_count: rich_spans.len() as u32,
        ..NodeExt::default()
    }];
    let mut spans_mut = rich_spans;
    let mut hl = [SelectionHighlight {
        target_node_index: 0,
        start_byte: 0,
        end_byte: 5,
        color: literal_rgba(59, 130, 246, 92),
        reserved: 0,
    }];

    let mut pkt = FramePacket::empty();
    pkt.nodes = nodes.as_ptr();
    pkt.layout_boxes_out = boxes.as_mut_ptr();
    pkt.utf8_bytes = rich_text.as_ptr();
    pkt.node_count = 1;
    pkt.utf8_byte_count = rich_text.len() as u32;
    pkt.root_node_index = 0;
    pkt.logical_width = 300.0;
    pkt.logical_height = 100.0;
    pkt.dpi_scale = 1.0;
    pkt.os_text_scale = 1.0;
    pkt.node_ext_indices = ext_indices.as_ptr();
    pkt.node_exts = exts.as_ptr();
    pkt.node_ext_count = 1;
    pkt.rich_text_spans = spans_mut.as_ptr();
    pkt.rich_text_span_count = spans_mut.len() as u32;

    let mut validated1 = unsafe { validate_frame_packet(&raw const pkt) }.unwrap();
    ctx.compute_layout(&mut validated1).unwrap();
    let solves_after_1 = ctx.layout_solve_count();

    // Mutate span color & add SelectionHighlight -> 0 relayouts
    spans_mut[1].color = literal_rgba(239, 68, 68, 255);
    pkt.rich_text_spans = spans_mut.as_ptr();
    pkt.selection_highlights = hl.as_ptr();
    pkt.selection_highlight_count = 1;
    let mut validated2 = unsafe { validate_frame_packet(&raw const pkt) }.unwrap();
    ctx.compute_layout(&mut validated2).unwrap();
    assert_eq!(
        ctx.layout_solve_count(),
        solves_after_1,
        "color/selection change must not relayout"
    );

    // Mutate SelectionHighlight range -> still 0 relayouts
    hl[0].end_byte = 10;
    pkt.selection_highlights = hl.as_ptr();
    let mut validated3 = unsafe { validate_frame_packet(&raw const pkt) }.unwrap();
    ctx.compute_layout(&mut validated3).unwrap();
    assert_eq!(ctx.layout_solve_count(), solves_after_1);

    // Mutate os_text_scale -> MUST invalidate and relayout
    pkt.os_text_scale = 1.5;
    let mut validated4 = unsafe { validate_frame_packet(&raw const pkt) }.unwrap();
    ctx.compute_layout(&mut validated4).unwrap();
    assert_eq!(ctx.layout_solve_count(), solves_after_1 + 1);
}

#[test]
#[allow(clippy::too_many_lines)]
fn m5a1_headless_gpu_richtext_selection_behind_text_decorations_fade_and_theme_swap() {
    let mut ctx = RaviaContext::new();
    let mut headless = RaviaHeadless::create(360, 180).expect("headless gpu");
    let dark = dark_palette();
    let light = light_palette();

    let text = "Hello RichWorld — FadeTest";
    let utf8 = text.as_bytes();
    let mut root_style = default_style();
    root_style.direction = 1; // Column
    root_style.width = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 360.0,
    };
    root_style.height = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 180.0,
    };
    root_style.padding = Edges {
        top: 12.0,
        right: 12.0,
        bottom: 12.0,
        left: 12.0,
    };
    root_style.gap_row = 12.0;
    root_style.background = ColorToken {
        palette_index: 1,
        reserved: 0,
        literal_rgba8: 0,
    };

    let mut root = make_node(ELEMENT_KIND_CONTAINER, root_style);
    root.first_child_index = 1;
    root.child_count = 2;

    let mut rich_style = default_style();
    rich_style.font_size = 20.0;
    rich_style.text_color = ColorToken {
        palette_index: 6,
        reserved: 0,
        literal_rgba8: 0,
    };
    let mut rich = make_node(ELEMENT_KIND_RICH_TEXT, rich_style);
    rich.text_utf8_offset = 0;
    rich.text_utf8_length = 15; // "Hello RichWorld"
    rich.next_sibling_index = 2;

    let mut fade_style = default_style();
    fade_style.font_size = 18.0;
    fade_style.width = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 90.0,
    };
    fade_style.overflow = 1; // Clip
    fade_style.flags = crate::abi::STYLE_FLAG_TEXT_NO_WRAP;
    let mut fade_node = make_node(ELEMENT_KIND_TEXT, fade_style);
    fade_node.text_utf8_offset = 0;
    fade_node.text_utf8_length = utf8.len() as u32;

    let nodes = [root, rich, fade_node];
    let mut boxes = [LayoutBox::default(); 3];
    let ext_indices = [0u16, 1, 2];
    let exts = [
        NodeExt {
            flags: NODE_EXT_FLAG_UNDERLINE | NODE_EXT_FLAG_STRIKETHROUGH,
            rich_span_start: 0,
            rich_span_count: 2,
            ..NodeExt::default()
        },
        NodeExt {
            flags: (u16::from(TEXT_OVERFLOW_FADE) << NODE_EXT_FLAG_TEXT_OVERFLOW_SHIFT)
                | (u16::from(TEXT_ALIGN_END) << NODE_EXT_FLAG_TEXT_ALIGN_SHIFT),
            ..NodeExt::default()
        },
    ];
    let spans = [
        RichTextSpan {
            byte_start: 0,
            byte_length: 6,
            letter_spacing_px: f32::NAN,
            flags: RICH_SPAN_FLAG_ITALIC_SET | RICH_SPAN_FLAG_ITALIC_VAL,
            ..RichTextSpan::default()
        },
        RichTextSpan {
            byte_start: 6,
            byte_length: 9,
            color: ColorToken {
                palette_index: 9, // Accent -> swaps O(1) from blue (dark) to red (light)
                reserved: 0,
                literal_rgba8: 0,
            },
            letter_spacing_px: f32::NAN,
            font_weight: 700,
            flags: RICH_SPAN_FLAG_UNDERLINE_SET
                | RICH_SPAN_FLAG_UNDERLINE_VAL
                | RICH_SPAN_FLAG_STRIKETHROUGH_SET
                | RICH_SPAN_FLAG_STRIKETHROUGH_VAL
                | RICH_SPAN_FLAG_TABULAR_NUMS_SET
                | RICH_SPAN_FLAG_TABULAR_NUMS_VAL,
            link_id: 1,
            ..RichTextSpan::default()
        },
    ];
    let hl = [SelectionHighlight {
        target_node_index: 1,
        start_byte: 0,
        end_byte: 15,
        color: literal_rgba(30, 180, 90, 120), // Green selection quad behind text
        reserved: 0,
    }];

    let mut pkt = FramePacket::empty();
    pkt.nodes = nodes.as_ptr();
    pkt.layout_boxes_out = boxes.as_mut_ptr();
    pkt.utf8_bytes = utf8.as_ptr();
    pkt.node_count = nodes.len() as u32;
    pkt.utf8_byte_count = utf8.len() as u32;
    pkt.root_node_index = 0;
    pkt.logical_width = 360.0;
    pkt.logical_height = 180.0;
    pkt.dpi_scale = 1.0;
    pkt.os_text_scale = 1.0;
    pkt.node_ext_indices = ext_indices.as_ptr();
    pkt.node_exts = exts.as_ptr();
    pkt.node_ext_count = exts.len() as u32;
    pkt.rich_text_spans = spans.as_ptr();
    pkt.rich_text_span_count = spans.len() as u32;
    pkt.selection_highlights = hl.as_ptr();
    pkt.selection_highlight_count = 1;

    let mut rgba_dark = vec![0u8; 360 * 180 * 4];
    headless.set_theme(&dark);
    let mut validated_dark = unsafe { validate_frame_packet(&raw const pkt) }.unwrap();
    let stats_dark = headless
        .render_rgba8(&mut ctx, &mut validated_dark, Some(&mut rgba_dark))
        .expect("render dark");
    assert_eq!(
        stats_dark.draw_calls, 1,
        "must stay single-pass 1 draw call"
    );
    assert!(stats_dark.glyph_count > 10);

    // Verify green SelectionHighlight pixels AND bright foreground glyph pixels BOTH exist inside rich text box
    let rb = boxes[1];
    let mut green_highlight_px = 0usize;
    let mut bright_glyph_px = 0usize;
    for y in (rb.y as usize)..((rb.y + rb.height) as usize).min(180) {
        for x in (rb.x as usize)..((rb.x + rb.width) as usize).min(360) {
            let i = (y * 360 + x) * 4;
            let (r, g, b) = (rgba_dark[i], rgba_dark[i + 1], rgba_dark[i + 2]);
            if g > r.saturating_add(20) && g > b.saturating_add(10) {
                green_highlight_px += 1;
            }
            if r > 170 || b > 170 {
                bright_glyph_px += 1;
            }
        }
    }
    assert!(
        green_highlight_px > 20,
        "expected behind-text green selection quad pixels"
    );
    assert!(
        bright_glyph_px > 20,
        "expected text glyphs painted on top of selection quad"
    );

    // O(1) theme swap without relayout changes Accent span from blue -> red
    let solves_before = ctx.layout_solve_count();
    let mut rgba_light = vec![0u8; 360 * 180 * 4];
    let stats_light = headless
        .set_theme_and_redraw_rgba8(&light, Some(&mut rgba_light))
        .expect("o1 theme swap");
    assert_eq!(stats_light.draw_calls, 1);
    assert_eq!(ctx.layout_solve_count(), solves_before);
    assert_ne!(rgba_dark, rgba_light);
    // Verify red accent pixels appeared in light theme
    let mut red_accent_px = 0usize;
    for y in (rb.y as usize)..((rb.y + rb.height + 6.0) as usize).min(180) {
        for x in (rb.x as usize)..((rb.x + rb.width) as usize).min(360) {
            let i = (y * 360 + x) * 4;
            if rgba_light[i] > 180 && rgba_light[i + 1] < 120 && rgba_light[i + 2] < 120 {
                red_accent_px += 1;
            }
        }
    }
    assert!(
        red_accent_px > 10,
        "expected O(1) theme swap to recolor Accent span to red"
    );

    // Verify TextOverflow::Fade clamped width to 90 logical px
    assert!(
        boxes[2].width <= 90.5,
        "TextOverflow::Fade width should clamp to 90, got {}",
        boxes[2].width
    );
    // And verify VisualEffect size stays intact
    assert_eq!(size_of::<VisualEffect>(), 32);
}

#[test]
#[allow(clippy::too_many_lines)]
fn m5a1_headless_gpu_synthetic_color_glyph_single_pass_and_opacity() {
    let mut ctx = RaviaContext::new();
    let mut headless = RaviaHeadless::create(160, 80).expect("headless gpu");
    let dark = dark_palette();

    // Render one warm frame to discover the exact GlyphAtlasKey for 'A' at 24px, then inject a
    // synthetic premultiplied magenta RGBA8 color sprite for that key into ColorGlyphAtlas so CI
    // deterministically verifies @binding(6) sampling, unpremultiply, single draw call, and opacity
    // on every OS (even headless Linux without Apple Color Emoji.ttc).
    let text = "A";
    let mut style = default_style();
    style.font_size = 24.0;
    style.background = ColorToken {
        palette_index: 1,
        reserved: 0,
        literal_rgba8: 0,
    };
    style.width = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 160.0,
    };
    style.height = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 80.0,
    };
    style.padding = Edges {
        top: 16.0,
        right: 16.0,
        bottom: 16.0,
        left: 16.0,
    };
    let mut node = make_node(ELEMENT_KIND_TEXT, style);
    node.text_utf8_offset = 0;
    node.text_utf8_length = 1;
    let mut nodes = [node];
    let mut boxes = [LayoutBox::default()];

    let mut pkt = FramePacket::empty();
    pkt.nodes = nodes.as_ptr();
    pkt.layout_boxes_out = boxes.as_mut_ptr();
    pkt.utf8_bytes = text.as_ptr();
    pkt.node_count = 1;
    pkt.utf8_byte_count = 1;
    pkt.root_node_index = 0;
    pkt.logical_width = 160.0;
    pkt.logical_height = 80.0;
    pkt.dpi_scale = 1.0;

    let mut scratch_rgba = vec![0u8; 160 * 80 * 4];
    headless.set_theme(&dark);
    let mut validated_warm = unsafe { validate_frame_packet(&raw const pkt) }.unwrap();
    let _ = headless
        .render_rgba8(&mut ctx, &mut validated_warm, Some(&mut scratch_rgba))
        .expect("warmup");

    // Inject synthetic premultiplied vivid orange-red (240, 80, 20, 255) sprite under every
    // monochrome atlas key currently cached for 'A'.
    let mono_keys: Vec<GlyphAtlasKey> = ctx.atlas().cached_mono_keys();
    assert!(!mono_keys.is_empty());
    let mut premul_block = vec![0u8; 18 * 18 * 4];
    for px in premul_block.chunks_exact_mut(4) {
        px[0] = 240;
        px[1] = 80;
        px[2] = 20;
        px[3] = 255;
    }
    for key in mono_keys {
        let _ = ctx.atlas_mut().color_atlas_mut().pack_premultiplied(
            key,
            18,
            18,
            0,
            18,
            premul_block.clone(),
        );
    }
    assert!(ctx.atlas().color_atlas().is_allocated());

    let mut rgba_full = vec![0u8; 160 * 80 * 4];
    let mut validated_full = unsafe { validate_frame_packet(&raw const pkt) }.unwrap();
    let stats = headless
        .render_rgba8(&mut ctx, &mut validated_full, Some(&mut rgba_full))
        .expect("color glyph render");
    assert_eq!(
        stats.draw_calls, 1,
        "color glyph must stay in single Primary draw call"
    );

    let max_red_full = rgba_full.chunks_exact(4).map(|p| p[0]).max().unwrap_or(0);
    assert!(
        max_red_full > 210,
        "expected vivid orange-red color glyph pixels, max R = {max_red_full}"
    );

    // Modulate emoji alpha with VisualEffect.Opacity = 0.5 and verify dimming
    let fx = [VisualEffect {
        translate_x: 0.0,
        translate_y: 0.0,
        scale_x: 1.0,
        scale_y: 1.0,
        opacity: 0.5,
        rotation_radians: 0.0,
        origin_x: 0.5,
        origin_y: 0.5,
    }];
    nodes[0].style.flags = 1 << 20; // visual_effect_index = 1
    pkt.nodes = nodes.as_ptr();
    pkt.visual_effects = fx.as_ptr();
    pkt.visual_effect_count = 1;
    let mut rgba_dim = vec![0u8; 160 * 80 * 4];
    let mut validated_dim = unsafe { validate_frame_packet(&raw const pkt) }.unwrap();
    let _ = headless
        .render_rgba8(&mut ctx, &mut validated_dim, Some(&mut rgba_dim))
        .expect("dimmed color glyph render");
    let max_red_dim = rgba_dim.chunks_exact(4).map(|p| p[0]).max().unwrap_or(0);
    assert!(
        max_red_dim < max_red_full - 40,
        "expected VisualEffect.Opacity 0.5 to dim color glyph (full={max_red_full}, dim={max_red_dim})"
    );
}

#[test]
#[allow(clippy::too_many_lines)]
fn m5a1_review_regressions_overlap_spans_variable_wght_fade_transform_strikethrough_and_color_lru()
{
    use crate::abi::STYLE_FLAG_TEXT_NO_WRAP;
    use crate::atlas_fonts::{DecorationQuad, PositionedGlyphExt};
    use crate::ffi_m5a::{ravia_text_hit_test_ext, ravia_text_measure_selection_ext};

    // 1. Overlapping RichTextSpans MUST be rejected in both packet validation and FFI queries
    let text = "HelloWorld";
    let overlap_spans = [
        RichTextSpan {
            byte_start: 0,
            byte_length: 6,
            letter_spacing_px: f32::NAN,
            ..RichTextSpan::default()
        },
        RichTextSpan {
            byte_start: 4,
            byte_length: 4,
            letter_spacing_px: f32::NAN,
            ..RichTextSpan::default()
        },
    ];
    let mut node = make_node(ELEMENT_KIND_RICH_TEXT, default_style());
    node.text_utf8_offset = 0;
    node.text_utf8_length = text.len() as u32;
    let nodes = [node];
    let mut boxes = [LayoutBox::default()];
    let ext_idx = [1u16];
    let exts = [NodeExt {
        rich_span_start: 0,
        rich_span_count: 2,
        ..NodeExt::default()
    }];
    let mut pkt = FramePacket::empty();
    pkt.nodes = nodes.as_ptr();
    pkt.layout_boxes_out = boxes.as_mut_ptr();
    pkt.utf8_bytes = text.as_ptr();
    pkt.node_count = 1;
    pkt.utf8_byte_count = text.len() as u32;
    pkt.root_node_index = 0;
    pkt.logical_width = 200.0;
    pkt.logical_height = 60.0;
    pkt.dpi_scale = 1.0;
    pkt.node_ext_indices = ext_idx.as_ptr();
    pkt.node_exts = exts.as_ptr();
    pkt.node_ext_count = 1;
    pkt.rich_text_spans = overlap_spans.as_ptr();
    pkt.rich_text_span_count = 2;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    let mut ctx = RaviaContext::new();
    let mut out_b = 0u32;
    let mut out_s = 0u32;
    let mut out_l = 0u16;
    assert_eq!(
        unsafe {
            ravia_text_hit_test_ext(
                &raw mut ctx,
                text.as_ptr(),
                text.len() as u32,
                ptr::null(),
                overlap_spans.as_ptr(),
                2,
                10.0,
                5.0,
                200.0,
                16.0,
                0.0,
                400,
                0,
                1.0,
                1.0,
                &raw mut out_b,
                &raw mut out_s,
                &raw mut out_l,
            )
        },
        RaviaStatus::InvalidPacket
    );
    assert_eq!(
        unsafe {
            ravia_text_hit_test_ext(
                &raw mut ctx,
                text.as_ptr(),
                text.len() as u32,
                ptr::null(),
                overlap_spans.as_ptr(),
                (MAX_RICH_TEXT_SPANS as u32) + 1,
                10.0,
                5.0,
                200.0,
                16.0,
                0.0,
                400,
                0,
                1.0,
                1.0,
                &raw mut out_b,
                &raw mut out_s,
                &raw mut out_l,
            )
        },
        RaviaStatus::InvalidPacket
    );
    let mut sel_rects = [SelectionRect::default(); 4];
    let mut sel_count = 0u32;
    assert_eq!(
        unsafe {
            ravia_text_measure_selection_ext(
                &raw mut ctx,
                text.as_ptr(),
                text.len() as u32,
                ptr::null(),
                overlap_spans.as_ptr(),
                2,
                0,
                5,
                200.0,
                16.0,
                0.0,
                400,
                0,
                1.0,
                1.0,
                sel_rects.as_mut_ptr(),
                4,
                &raw mut sel_count,
            )
        },
        RaviaStatus::InvalidPacket
    );

    // 2. Variable-font `wght` 300 vs 800 produces distinct measured widths on macOS SFNS variable font
    if ctx.atlas().primary_family() != "RaviaFallback" {
        let sample = "MMMMWWWW0123456789";
        let (w300, _) = ctx.atlas_mut().measure_text_ext(
            sample,
            ExtTextRequest {
                font_size: 20.0,
                line_height: 0.0,
                font_weight: 300,
                text_color: literal_rgba(255, 255, 255, 255),
                no_wrap: true,
                ellipsis: false,
                ext: None,
                spans: &[],
                max_width_logical: None,
                dpi_scale: 1.0,
                os_text_scale: 1.0,
                text_direction: 0,
                ambient_rtl: false,
                is_text_align_physical: false,
            },
        );
        let (w800, _) = ctx.atlas_mut().measure_text_ext(
            sample,
            ExtTextRequest {
                font_size: 20.0,
                line_height: 0.0,
                font_weight: 800,
                text_color: literal_rgba(255, 255, 255, 255),
                no_wrap: true,
                ellipsis: false,
                ext: None,
                spans: &[],
                max_width_logical: None,
                dpi_scale: 1.0,
                os_text_scale: 1.0,
                text_direction: 0,
                ambient_rtl: false,
                is_text_align_physical: false,
            },
        );
        assert!(
            w800 > w300,
            "expected variable-font wght 800 ({w800}) > wght 300 ({w300})"
        );
    }

    // 3. Mid-line and EOL strikethrough spans on the same line MUST share identical Y coordinate
    let strike_text = "Alpha Beta Gamma";
    let strike_spans = [
        RichTextSpan {
            byte_start: 0,
            byte_length: 5,
            letter_spacing_px: f32::NAN,
            flags: RICH_SPAN_FLAG_STRIKETHROUGH_SET | RICH_SPAN_FLAG_STRIKETHROUGH_VAL,
            ..RichTextSpan::default()
        },
        RichTextSpan {
            byte_start: 11,
            byte_length: 5,
            letter_spacing_px: f32::NAN,
            flags: RICH_SPAN_FLAG_STRIKETHROUGH_SET | RICH_SPAN_FLAG_STRIKETHROUGH_VAL,
            ..RichTextSpan::default()
        },
    ];
    let mut glyphs_out: Vec<PositionedGlyphExt> = Vec::new();
    let mut decs_out: Vec<DecorationQuad> = Vec::new();
    let outcome_fit = ctx.atlas_mut().shape_and_rasterize_ext(
        strike_text,
        ExtTextRequest {
            font_size: 16.0,
            line_height: 36.0, // Tall custom line-height exposes the old -0.22*line_h bug
            font_weight: 400,
            text_color: literal_rgba(255, 255, 255, 255),
            no_wrap: true,
            ellipsis: false,
            ext: None,
            spans: &strike_spans,
            max_width_logical: Some(300.0),
            dpi_scale: 1.0,
            os_text_scale: 1.0,
            text_direction: 0,
            ambient_rtl: false,
            is_text_align_physical: false,
        },
        [0.0, 0.0],
        36.0,
        &mut glyphs_out,
        &mut decs_out,
    );
    assert!(!outcome_fit.overflowed_x, "short text must not overflow X");
    assert_eq!(decs_out.len(), 2);
    assert!(
        (decs_out[0].rect_px[1] - decs_out[1].rect_px[1]).abs() < 0.01,
        "mid-line and EOL strikethrough Y must match: {} vs {}",
        decs_out[0].rect_px[1],
        decs_out[1].rect_px[1]
    );

    // 4. Larger inline <Span> grows visual line height above base line_h
    let big_span = [RichTextSpan {
        byte_start: 0,
        byte_length: 3,
        font_size: 32.0,
        letter_spacing_px: f32::NAN,
        ..RichTextSpan::default()
    }];
    let (_, big_h) = ctx.atlas_mut().measure_text_ext(
        "Big",
        ExtTextRequest {
            font_size: 14.0,
            line_height: 18.0,
            font_weight: 400,
            text_color: literal_rgba(255, 255, 255, 255),
            no_wrap: true,
            ellipsis: false,
            ext: None,
            spans: &big_span,
            max_width_logical: None,
            dpi_scale: 1.0,
            os_text_scale: 1.0,
            text_direction: 0,
            ambient_rtl: false,
            is_text_align_physical: false,
        },
    );
    assert!(
        big_h >= 40.0,
        "expected 32px inline span to grow line height >= 40, got {big_h}"
    );

    // 5. Transformed TextOverflow::Fade under VisualEffect translate_x MUST remain visible
    let mut headless = RaviaHeadless::create(300, 80).expect("headless");
    let dark = dark_palette();
    headless.set_theme(&dark);
    let fade_str = "TranslatedFadeOverflowText1234567890";
    let mut fstyle = default_style();
    fstyle.font_size = 18.0;
    fstyle.width = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 100.0,
    };
    fstyle.height = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 32.0,
    };
    fstyle.overflow = 1;
    fstyle.flags = STYLE_FLAG_TEXT_NO_WRAP | (1 << 20); // visual_effect_index = 1
    let mut fnode = make_node(ELEMENT_KIND_TEXT, fstyle);
    fnode.text_utf8_offset = 0;
    fnode.text_utf8_length = fade_str.len() as u32;
    let fnodes = [fnode];
    let mut fboxes = [LayoutBox::default()];
    let fext_idx = [1u16];
    let fext = [NodeExt {
        flags: u16::from(TEXT_OVERFLOW_FADE) << NODE_EXT_FLAG_TEXT_OVERFLOW_SHIFT,
        ..NodeExt::default()
    }];
    let ffx = [VisualEffect {
        translate_x: 120.0,
        translate_y: 10.0,
        scale_x: 1.0,
        scale_y: 1.0,
        opacity: 1.0,
        rotation_radians: 0.0,
        origin_x: 0.5,
        origin_y: 0.5,
    }];
    let mut fpkt = FramePacket::empty();
    fpkt.nodes = fnodes.as_ptr();
    fpkt.layout_boxes_out = fboxes.as_mut_ptr();
    fpkt.utf8_bytes = fade_str.as_ptr();
    fpkt.visual_effects = ffx.as_ptr();
    fpkt.node_count = 1;
    fpkt.utf8_byte_count = fade_str.len() as u32;
    fpkt.visual_effect_count = 1;
    fpkt.root_node_index = 0;
    fpkt.logical_width = 300.0;
    fpkt.logical_height = 80.0;
    fpkt.dpi_scale = 1.0;
    fpkt.node_ext_indices = fext_idx.as_ptr();
    fpkt.node_exts = fext.as_ptr();
    fpkt.node_ext_count = 1;

    let mut rgba_fade = vec![0u8; 300 * 80 * 4];
    let mut vfade = unsafe { validate_frame_packet(&raw const fpkt) }.unwrap();
    let _ = headless
        .render_rgba8(&mut ctx, &mut vfade, Some(&mut rgba_fade))
        .expect("transformed fade render");
    let mut visible_translated_px = 0usize;
    for y in 10..42 {
        for x in 120..200 {
            let i = (y * 300 + x) * 4;
            if rgba_fade[i] > 140 || rgba_fade[i + 1] > 140 || rgba_fade[i + 2] > 140 {
                visible_translated_px += 1;
            }
        }
    }
    assert!(
        visible_translated_px > 20,
        "transformed TextOverflow::Fade glyphs disappeared under translate_x=120"
    );

    // 6. Mid-frame color_epoch growth re-emit & color-atlas 16 MiB LRU VRAM accounting
    let mut c_ctx = RaviaContext::new();
    let mut c_headless = RaviaHeadless::create(160, 80).expect("headless color");
    c_headless.set_theme(&dark);
    let label = "A";
    let mut cstyle = default_style();
    cstyle.font_size = 24.0;
    cstyle.width = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 160.0,
    };
    cstyle.height = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 80.0,
    };
    let mut cnode = make_node(ELEMENT_KIND_TEXT, cstyle);
    cnode.text_utf8_offset = 0;
    cnode.text_utf8_length = 1;
    let cnodes = [cnode];
    let mut cboxes = [LayoutBox::default()];
    let mut cpkt = FramePacket::empty();
    cpkt.nodes = cnodes.as_ptr();
    cpkt.layout_boxes_out = cboxes.as_mut_ptr();
    cpkt.utf8_bytes = label.as_ptr();
    cpkt.node_count = 1;
    cpkt.utf8_byte_count = 1;
    cpkt.root_node_index = 0;
    cpkt.logical_width = 160.0;
    cpkt.logical_height = 80.0;
    cpkt.dpi_scale = 1.0;

    let mut rgba_c = vec![0u8; 160 * 80 * 4];
    let mut vc1 = unsafe { validate_frame_packet(&raw const cpkt) }.unwrap();
    let _ = c_headless
        .render_rgba8(&mut c_ctx, &mut vc1, Some(&mut rgba_c))
        .expect("warm");
    let keys = c_ctx.atlas().cached_mono_keys();
    let solid_cyan: Vec<u8> = [0u8, 220, 240, 255].repeat(20 * 20);
    // Pre-fill color atlas near 256x256 capacity so packing forces 256 -> 512 epoch bump
    c_ctx
        .atlas_mut()
        .color_atlas_mut()
        .reserve_test_space(240, 240);
    for k in keys {
        let _ = c_ctx.atlas_mut().color_atlas_mut().pack_premultiplied(
            k,
            20,
            20,
            0,
            20,
            solid_cyan.clone(),
        );
    }
    assert!(c_ctx.atlas().color_atlas().width() >= 512);
    let mut vc2 = unsafe { validate_frame_packet(&raw const cpkt) }.unwrap();
    let _ = c_headless
        .render_rgba8(&mut c_ctx, &mut vc2, Some(&mut rgba_c))
        .expect("grown color render");
    let max_blue = rgba_c.chunks_exact(4).map(|p| p[2]).max().unwrap_or(0);
    assert!(
        max_blue > 200,
        "expected intact cyan color glyph after color_epoch growth, max B = {max_blue}"
    );

    // 7. Non-overflowing TextOverflow::Fade must NOT fade out right-edge glyphs
    let short_txt = "Hi";
    let mut s_style = default_style();
    s_style.font_size = 20.0;
    s_style.flags = STYLE_FLAG_TEXT_NO_WRAP;
    s_style.width = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 160.0,
    };
    s_style.height = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 80.0,
    };
    let mut s_node = make_node(ELEMENT_KIND_TEXT, s_style);
    s_node.text_utf8_offset = 0;
    s_node.text_utf8_length = short_txt.len() as u32;
    let s_nodes = [s_node];
    let s_exts = [NodeExt {
        flags: 2u16 << NODE_EXT_FLAG_TEXT_OVERFLOW_SHIFT,
        ..NodeExt::default()
    }];
    let s_ext_idx = [1u16];
    let mut s_boxes = [LayoutBox::default()];
    let mut spkt = FramePacket::empty();
    spkt.nodes = s_nodes.as_ptr();
    spkt.layout_boxes_out = s_boxes.as_mut_ptr();
    spkt.utf8_bytes = short_txt.as_ptr();
    spkt.node_count = 1;
    spkt.utf8_byte_count = short_txt.len() as u32;
    spkt.root_node_index = 0;
    spkt.logical_width = 160.0;
    spkt.logical_height = 80.0;
    spkt.dpi_scale = 1.0;
    spkt.node_exts = s_exts.as_ptr();
    spkt.node_ext_count = 1;
    spkt.node_ext_indices = s_ext_idx.as_ptr();
    let mut rgba_no_fade = vec![0u8; 160 * 80 * 4];
    let mut vnf = unsafe { validate_frame_packet(&raw const spkt) }.unwrap();
    let _ = c_headless
        .render_rgba8(&mut ctx, &mut vnf, Some(&mut rgba_no_fade))
        .expect("non-overflow fade render");
    let peak_luma = rgba_no_fade
        .chunks_exact(4)
        .map(|p| p[0].max(p[1]).max(p[2]))
        .max()
        .unwrap_or(0);
    assert!(
        peak_luma > 220,
        "non-overflowing TextOverflow::Fade must keep full alpha glyphs, peak={peak_luma}"
    );

    // 8. Multi-context 16 MiB color-atlas LRU eviction & color-free slot reuse reset
    // 8. Multi-context 16 MiB color-atlas LRU eviction & color-free slot reuse reset
    // Five contexts each grown to MAX_COLOR_ATLAS_DIM (1024x1024 = 4 MiB) = 20 MiB > 16 MiB budget -> forces LRU eviction!
    let mut color_ctxs = [
        RaviaContext::new(),
        RaviaContext::new(),
        RaviaContext::new(),
        RaviaContext::new(),
        RaviaContext::new(),
    ];
    let mut ctx_plain = RaviaContext::new();
    let mut shared_gpu = RaviaHeadless::create(160, 80).expect("shared lru gpu");
    shared_gpu.set_theme(&dark);
    let mut rgba_lru = vec![0u8; 160 * 80 * 4];

    for c in &mut color_ctxs {
        let mut vw = unsafe { validate_frame_packet(&raw const cpkt) }.unwrap();
        let _ = shared_gpu
            .render_rgba8(c, &mut vw, Some(&mut rgba_lru))
            .expect("color ctx warm");
        c.atlas_mut().color_atlas_mut().grow_or_reset(1024, 1024);
        assert_eq!(c.atlas().color_atlas().width(), 1024);
        let mut vr = unsafe { validate_frame_packet(&raw const cpkt) }.unwrap();
        let _ = shared_gpu
            .render_rgba8(c, &mut vr, Some(&mut rgba_lru))
            .expect("color ctx 1024 render");
    }

    // Render color-free ctx_plain reusing an evicted slot -> resets stale color_texture to 1x1 cleanly
    let mut vp = unsafe { validate_frame_packet(&raw const cpkt) }.unwrap();
    let stats_plain = shared_gpu
        .render_rgba8(&mut ctx_plain, &mut vp, Some(&mut rgba_lru))
        .expect("ctx_plain render");
    assert_eq!(stats_plain.draw_calls, 1);
    assert!(!ctx_plain.atlas().color_atlas().is_allocated());

    // 9. Native custom font purge (`ravia_font_clear_custom`) & corrupt font non-leak regression
    unsafe {
        assert_eq!(
            crate::ffi_m5a::ravia_font_clear_custom(std::ptr::null_mut()),
            RaviaStatus::NullPointer
        );
    }
    let mut font_ctx = RaviaContext::new();
    let bad_bytes = [0xDEu8, 0xAD, 0xBE, 0xEF, 0x00, 0x01];
    unsafe {
        assert_eq!(
            ravia_font_register_memory(&raw mut font_ctx, 41, bad_bytes.as_ptr(), 6),
            RaviaStatus::InvalidArgument
        );
    }
    assert!(font_ctx.atlas().font_registry.is_empty());

    let fallback_ttf: &[u8] = include_bytes!("../assets/RaviaFallback-Regular.ttf");
    unsafe {
        assert_eq!(
            ravia_font_register_memory(
                &raw mut font_ctx,
                42,
                fallback_ttf.as_ptr(),
                fallback_ttf.len() as u32,
            ),
            RaviaStatus::Ok
        );
    }
    assert_eq!(font_ctx.atlas().font_registry.len(), 1);
    assert!(font_ctx.atlas().font_registry.resolve_name(42).is_some());

    // Clearing custom fonts removes the custom family & rebuilds FontSystem while preserving OS/fallback text
    unsafe {
        assert_eq!(
            crate::ffi_m5a::ravia_font_clear_custom(&raw mut font_ctx),
            RaviaStatus::Ok
        );
    }
    assert!(font_ctx.atlas().font_registry.is_empty());
    assert!(font_ctx.atlas().font_registry.resolve_name(42).is_none());
    let (w_after, h_after) = font_ctx
        .atlas_mut()
        .measure_text("StillWorks", 16.0, 20.0, 400, None);
    assert!(w_after > 10.0 && h_after >= 16.0);
}

#[test]
#[allow(clippy::too_many_lines)]
fn narrow_flex_wrap_row_with_bold_and_normal_text_does_not_explode_min_content_height() {
    let mut ctx = RaviaContext::new();
    let title = "M5b.2 — 2D DataGrid & FLIP transition-layout";
    let subtitle = "50 × 14 virtualized sticky-header shift grid + 0-flicker same-frame FLIP motion (0 B steady-state GC)";

    // 1. Direct min-content assertions: both normal and bold/ext paths wrap strictly at word boundaries.
    let (norm_max_w, _) = ctx
        .atlas_mut()
        .measure_text(subtitle, 12.0, 17.0, 400, None);
    let (norm_min_w, norm_min_h) = ctx
        .atlas_mut()
        .measure_text_min_content(subtitle, 12.0, 17.0, 400);
    assert!(
        norm_min_w > 20.0 && norm_min_w < norm_max_w * 0.5,
        "expected word-wrapped min-content width < half of max-content ({norm_max_w}), got {norm_min_w}"
    );
    assert!(
        norm_min_h < 400.0,
        "min-content height must wrap by words, not per-glyph (~1700pt), got {norm_min_h}"
    );

    let bold_req = ExtTextRequest {
        font_size: 18.0,
        line_height: 22.0,
        font_weight: 700,
        text_color: literal_rgba(248, 250, 252, 255),
        no_wrap: false,
        ellipsis: false,
        ext: None,
        spans: &[],
        max_width_logical: None,
        dpi_scale: 1.0,
        os_text_scale: 1.0,
        text_direction: 0,
        ambient_rtl: false,
        is_text_align_physical: false,
    };
    let (bold_max_w, _) = ctx.atlas_mut().measure_text_ext(title, bold_req);
    let (bold_min_w, bold_min_h) = ctx
        .atlas_mut()
        .measure_text_ext_min_content(title, bold_req);
    assert!(
        bold_min_w > 30.0 && bold_min_w < bold_max_w * 0.65,
        "bold min-content width must be longest word, not full unwrapped ({bold_max_w}), got {bold_min_w}"
    );
    assert!(
        bold_min_h < 300.0,
        "bold min-content height must wrap by words, got {bold_min_h}"
    );

    // 2. End-to-end Taffy layout at narrow 300x700 viewport: <Col> inside <Row Class="flex-wrap">
    // without explicit min-w-0 must NOT explode vertically or push sibling controls off-screen.
    let mut utf8 = Vec::new();
    let title_off = 0_u32;
    utf8.extend_from_slice(title.as_bytes());
    let sub_off = utf8.len() as u32;
    utf8.extend_from_slice(subtitle.as_bytes());

    let mut root_s = default_style();
    root_s.direction = 1; // Column
    root_s.width = Dimension {
        unit: DimensionUnit::Percent as u32,
        value: 100.0,
    };
    root_s.height = Dimension {
        unit: DimensionUnit::Percent as u32,
        value: 100.0,
    };
    root_s.padding = Edges {
        top: 16.0,
        right: 16.0,
        bottom: 16.0,
        left: 16.0,
    };
    root_s.gap_row = 12.0;

    let mut header_row_s = default_style();
    header_row_s.direction = 0; // Row
    header_row_s.flex_wrap = 1; // Wrap
    header_row_s.align_items = 2; // Center
    header_row_s.justify_content = 3; // SpaceBetween
    header_row_s.gap_row = 8.0;
    header_row_s.gap_column = 8.0;

    let mut title_col_s = default_style();
    title_col_s.direction = 1; // Column (intentionally no explicit min-w-0)
    title_col_s.gap_row = 4.0;

    let mut title_txt_s = default_style();
    title_txt_s.font_size = 18.0;
    title_txt_s.line_height = 22.0;
    title_txt_s.font_weight = 700;

    let mut sub_txt_s = default_style();
    sub_txt_s.font_size = 12.0;
    sub_txt_s.line_height = 17.0;
    sub_txt_s.font_weight = 400;

    let mut body_s = default_style();
    body_s.flex_grow = 1.0;
    body_s.min_height = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 0.0,
    };

    let mut n0 = make_node(ELEMENT_KIND_CONTAINER, root_s);
    n0.first_child_index = 1;
    n0.child_count = 2;

    let mut n1 = make_node(ELEMENT_KIND_CONTAINER, header_row_s);
    n1.first_child_index = 2;
    n1.next_sibling_index = 5;
    n1.child_count = 1;

    let mut n2 = make_node(ELEMENT_KIND_CONTAINER, title_col_s);
    n2.first_child_index = 3;
    n2.child_count = 2;

    let mut n3 = make_node(ELEMENT_KIND_TEXT, title_txt_s);
    n3.text_utf8_offset = title_off;
    n3.text_utf8_length = title.len() as u32;
    n3.next_sibling_index = 4;

    let mut n4 = make_node(ELEMENT_KIND_TEXT, sub_txt_s);
    n4.text_utf8_offset = sub_off;
    n4.text_utf8_length = subtitle.len() as u32;

    let n5 = make_node(ELEMENT_KIND_CONTAINER, body_s);

    let nodes = [n0, n1, n2, n3, n4, n5];
    let mut boxes = [LayoutBox::default(); 6];
    let mut pkt = FramePacket::empty();
    pkt.nodes = nodes.as_ptr();
    pkt.node_count = nodes.len() as u32;
    pkt.root_node_index = 0;
    pkt.utf8_bytes = utf8.as_ptr();
    pkt.utf8_byte_count = utf8.len() as u32;
    pkt.layout_boxes_out = boxes.as_mut_ptr();
    pkt.logical_width = 300.0;
    pkt.logical_height = 700.0;
    pkt.dpi_scale = 1.0;
    pkt.os_text_scale = 1.0;

    let mut validated = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid packet");
    ctx.compute_layout(&mut validated).expect("layout succeeds");

    // Header row & title column must stay compact (< 160pt tall) and within 268pt inner width,
    // leaving >= 450pt of vertical space visible for the sibling body/DataGrid below!
    assert!(
        boxes[2].width <= 269.0,
        "title_col width should shrink to fit 268pt inner width, got {}",
        boxes[2].width
    );
    assert!(
        boxes[2].height < 160.0,
        "title_col height must not explode (was ~1743pt), got {}",
        boxes[2].height
    );
    assert!(
        boxes[5].y < 200.0 && boxes[5].height > 450.0,
        "sibling body must remain visible on screen, got y={} h={}",
        boxes[5].y,
        boxes[5].height
    );
}

#[test]
fn g11_custom_font_retains_family_across_weights_and_styles() {
    const CUSTOM_ID: u16 = 77;
    let mut ctx = RaviaContext::new();
    let fallback_ttf = include_bytes!("../assets/RaviaFallback-Regular.ttf").to_vec();
    assert!(ctx
        .atlas_mut()
        .register_font_memory(CUSTOM_ID, fallback_ttf));
    let registered_ids: Vec<cosmic_text::fontdb::ID> =
        ctx.atlas().font_registry.face_ids(CUSTOM_ID).to_vec();
    assert!(
        !registered_ids.is_empty(),
        "expected registered fontdb::IDs for custom family"
    );

    let ext = NodeExt {
        font_family_id: CUSTOM_ID,
        ..NodeExt::default()
    };

    let expected_custom_name = ctx
        .atlas()
        .font_registry
        .resolve_name(CUSTOM_ID)
        .expect("custom family name")
        .to_string();

    for weight in [300_u16, 400, 500, 600, 700, 800] {
        let req = ExtTextRequest {
            font_size: 32.0,
            line_height: 0.0,
            font_weight: weight,
            text_color: literal_rgba(24, 23, 27, 255),
            no_wrap: true,
            ellipsis: false,
            ext: Some(&ext),
            spans: &[],
            max_width_logical: None,
            dpi_scale: 2.0,
            os_text_scale: 1.0,
            text_direction: 0,
            ambient_rtl: false,
            is_text_align_physical: false,
        };
        let entry = ctx.atlas_mut().get_or_build_rich_layout("Preferences", req);
        let line = ctx.atlas().rich_cache.lines[entry.line_start as usize];
        let g_start = line.glyph_start as usize;
        let g_end = g_start + line.glyph_len as usize;
        assert!(g_end > g_start, "expected glyphs at weight {weight}");
        for g in &ctx.atlas().rich_cache.glyphs[g_start..g_end] {
            let face = ctx
                .atlas()
                .font_system
                .db()
                .face(g.font_id)
                .expect("shaped glyph face exists");
            assert!(
                face.families
                    .iter()
                    .any(|(fam, _)| fam == &expected_custom_name),
                "weight {weight} fell back to {:?} instead of custom family {expected_custom_name:?}",
                face.families
            );
            assert_eq!(
                g.font_weight, weight,
                "ResolvedSpanAttrs must preserve requested weight {weight} for swash/faux_bold"
            );
        }
    }
}

#[test]
fn g11_custom_multi_face_family_matches_italic_style_distinctly() {
    const SERIF_ID: u16 = 78;
    let georgia_reg = std::path::Path::new("/System/Library/Fonts/Supplemental/Georgia.ttf");
    let georgia_ita = std::path::Path::new("/System/Library/Fonts/Supplemental/Georgia Italic.ttf");
    if !(georgia_reg.exists() && georgia_ita.exists()) {
        return;
    }

    let mut ctx = RaviaContext::new();
    assert!(ctx.atlas_mut().register_font_file(SERIF_ID, georgia_reg));
    assert!(ctx.atlas_mut().register_font_file(SERIF_ID, georgia_ita));
    let serif_ids: Vec<cosmic_text::fontdb::ID> =
        ctx.atlas().font_registry.face_ids(SERIF_ID).to_vec();
    assert_eq!(serif_ids.len(), 2);

    let reg_face_id = serif_ids[0];
    let ita_face_id = serif_ids[1];
    for (italic, expected_id) in [(false, reg_face_id), (true, ita_face_id)] {
        for weight in [400_u16, 600, 700] {
            let serif_ext = NodeExt {
                font_family_id: SERIF_ID,
                flags: if italic {
                    crate::abi_m5a::NODE_EXT_FLAG_ITALIC
                } else {
                    0
                },
                ..NodeExt::default()
            };
            let req = ExtTextRequest {
                font_size: 40.0,
                line_height: 0.0,
                font_weight: weight,
                text_color: literal_rgba(24, 23, 27, 255),
                no_wrap: true,
                ellipsis: false,
                ext: Some(&serif_ext),
                spans: &[],
                max_width_logical: None,
                dpi_scale: 2.0,
                os_text_scale: 1.0,
                text_direction: 0,
                ambient_rtl: false,
                is_text_align_physical: false,
            };
            let entry = ctx.atlas_mut().get_or_build_rich_layout("2025", req);
            let line = ctx.atlas().rich_cache.lines[entry.line_start as usize];
            let g_start = line.glyph_start as usize;
            let g_end = g_start + line.glyph_len as usize;
            assert!(g_end > g_start);
            for g in &ctx.atlas().rich_cache.glyphs[g_start..g_end] {
                assert_eq!(
                    g.font_id, expected_id,
                    "italic={italic} weight={weight} should select face {expected_id:?}, got {:?}",
                    g.font_id
                );
            }
        }
    }
}

#[test]
fn g11_variable_ttf_retains_family_and_widens_across_weights() {
    const VAR_ID: u16 = 79;
    let ny_path = std::path::Path::new("/System/Library/Fonts/NewYork.ttf");
    if !ny_path.exists() {
        return;
    }

    let mut ctx = RaviaContext::new();
    assert!(ctx.atlas_mut().register_font_file(VAR_ID, ny_path));
    let expected_name = ctx
        .atlas()
        .font_registry
        .resolve_name(VAR_ID)
        .expect("NewYork family name")
        .to_string();

    let ext = NodeExt {
        font_family_id: VAR_ID,
        ..NodeExt::default()
    };

    let mut width_400 = 0.0_f32;
    let mut width_700 = 0.0_f32;
    for weight in [300_u16, 400, 500, 600, 700, 800] {
        let req = ExtTextRequest {
            font_size: 36.0,
            line_height: 0.0,
            font_weight: weight,
            text_color: literal_rgba(24, 23, 27, 255),
            no_wrap: true,
            ellipsis: false,
            ext: Some(&ext),
            spans: &[],
            max_width_logical: None,
            dpi_scale: 2.0,
            os_text_scale: 1.0,
            text_direction: 0,
            ambient_rtl: false,
            is_text_align_physical: false,
        };
        let entry = ctx
            .atlas_mut()
            .get_or_build_rich_layout("Preferences 2025", req);
        let line = ctx.atlas().rich_cache.lines[entry.line_start as usize];
        let g_start = line.glyph_start as usize;
        let g_end = g_start + line.glyph_len as usize;
        assert!(g_end > g_start);
        for g in &ctx.atlas().rich_cache.glyphs[g_start..g_end] {
            let face = ctx
                .atlas()
                .font_system
                .db()
                .face(g.font_id)
                .expect("shaped glyph face exists");
            assert!(
                face.families.iter().any(|(fam, _)| fam == &expected_name),
                "weight {weight} fell back to {:?} instead of {expected_name:?}",
                face.families
            );
            assert_eq!(g.font_weight, weight);
        }
        if weight == 400 {
            width_400 = entry.measured_w_px;
        } else if weight == 700 {
            width_700 = entry.measured_w_px;
        }
    }

    assert!(
        width_700 > width_400,
        "Expected variable TTF wght=700 width ({width_700}) > wght=400 width ({width_400})"
    );
}
