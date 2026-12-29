//! Comprehensive unit & headless GPU regression tests for Lane A2 (`M7a.2`):
//! Unicode `BiDi` (`UAX #9`) shaping/reordering, caret/hit-test/disjoint selection,
//! RTL Flexbox/Grid/Overlay layout mirroring, per-side border SDF shaders, and `ffi_m7a` validation.

use crate::abi::{
    validate_frame_packet, ColorToken, Corners, Dimension, DimensionUnit, Edges, ElementNode,
    FramePacket, LayoutBox, RaviaStatus, Style, ThemePalette, ELEMENT_KIND_CONTAINER,
    ELEMENT_KIND_TEXT, NONE_INDEX, STYLE_FLAG_OVERLAY_PORTAL, STYLE_FLAG_TEXT_NO_WRAP,
};
use crate::abi_m4b::{MultilineCaretMetrics, SelectionRect, STYLE_FLAG_DISPLAY_GRID};
use crate::abi_m5a::{
    NodeExt, RichTextSpan, ELEMENT_KIND_RICH_TEXT, NODE_EXT_FLAG_TABULAR_NUMS,
    NODE_EXT_FLAG_TEXT_ALIGN_SHIFT, NODE_EXT_FLAG_TEXT_OVERFLOW_SHIFT, NODE_EXT_FLAG_UNDERLINE,
    TEXT_ALIGN_END, TEXT_OVERFLOW_ELLIPSIS, TEXT_OVERFLOW_FADE,
};
use crate::abi_m5b1::{
    CanvasCommand, CANVAS_FLAG_STROKE_ACTIVE, CANVAS_OP_RECT, ELEMENT_KIND_CANVAS,
};
use crate::abi_m7a::{
    NodeLayoutExt, FRAME_FLAG_DEFAULT_RTL, NODE_LAYOUT_FLAG_DIRECTION_AUTO,
    NODE_LAYOUT_FLAG_DIRECTION_LTR, NODE_LAYOUT_FLAG_DIRECTION_RTL,
    NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS, NODE_LAYOUT_FLAG_TEXT_ALIGN_PHYSICAL,
    TEXT_DIRECTION_AUTO, TEXT_DIRECTION_INHERIT, TEXT_DIRECTION_LTR, TEXT_DIRECTION_RTL,
};
use crate::atlas::GlyphAtlas;
use crate::atlas_bidi::{
    has_rtl_or_bidi_chars, is_bidi_control_char, resolve_paragraph_base_level,
};
use crate::atlas_bidi_query::hit_test_bidi_line;
use crate::atlas_fonts::{CachedRichGlyph, DecorationQuad, ExtTextRequest, PositionedGlyphExt};
use crate::ffi_m7a::{
    ravia_text_hit_test_ext_bidi, ravia_text_hit_test_multiline_bidi, ravia_text_hit_test_x_bidi,
    ravia_text_measure_caret_x_bidi, ravia_text_measure_multiline_caret_bidi,
    ravia_text_measure_multiline_selection_bidi, ravia_text_measure_selection_ext_bidi,
};
use crate::gpu::RaviaHeadless;
use crate::layout::RaviaContext;
use crate::overlay::PLACEMENT_BOTTOM_START;

fn px(v: f32) -> Dimension {
    Dimension {
        value: v,
        unit: DimensionUnit::Pixels as u32,
    }
}

fn literal_rgba(r: u8, g: u8, b: u8, a: u8) -> ColorToken {
    ColorToken {
        palette_index: u16::MAX,
        reserved: 0,
        literal_rgba8: (u32::from(r) << 24)
            | (u32::from(g) << 16)
            | (u32::from(b) << 8)
            | u32::from(a),
    }
}

const fn zero_corners() -> Corners {
    Corners {
        top_left: 0.0,
        top_right: 0.0,
        bottom_right: 0.0,
        bottom_left: 0.0,
    }
}

const fn transparent_token() -> ColorToken {
    ColorToken {
        palette_index: u16::MAX,
        reserved: 0,
        literal_rgba8: 0,
    }
}

fn default_style() -> Style {
    // SAFETY: `Style` is `#[repr(C)]` plain numeric data; zeroed represents defaults.
    let mut s: Style = unsafe { std::mem::zeroed() };
    s.width = Dimension {
        value: f32::NAN,
        unit: DimensionUnit::Auto as u32,
    };
    s.height = Dimension {
        value: f32::NAN,
        unit: DimensionUnit::Auto as u32,
    };
    s.min_width = s.width;
    s.min_height = s.height;
    s.max_width = s.width;
    s.max_height = s.height;
    s.flex_basis = s.width;
    s.flex_shrink = 1.0;
    s.inset = Edges {
        top: f32::NAN,
        right: f32::NAN,
        bottom: f32::NAN,
        left: f32::NAN,
    };
    s.font_size = 16.0;
    s.font_weight = 400;
    s
}

fn default_node(kind: u8, style: Style) -> ElementNode {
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

#[allow(clippy::too_many_arguments, clippy::fn_params_excessive_bools)]
fn make_ext_req<'a>(
    max_w: Option<f32>,
    no_wrap: bool,
    ellipsis: bool,
    ext: Option<&'a NodeExt>,
    spans: &'a [RichTextSpan],
    text_direction: u8,
    ambient_rtl: bool,
    is_text_align_physical: bool,
) -> ExtTextRequest<'a> {
    ExtTextRequest {
        font_size: 16.0,
        line_height: 22.0,
        font_weight: 400,
        text_color: literal_rgba(255, 255, 255, 255),
        no_wrap,
        ellipsis,
        ext,
        spans,
        max_width_logical: max_w,
        dpi_scale: 1.0,
        os_text_scale: 1.0,
        text_direction,
        ambient_rtl,
        is_text_align_physical,
    }
}

fn pixel_at(rgba: &[u8], width: u32, x: u32, y: u32) -> [u8; 4] {
    let idx = ((y * width + x) * 4) as usize;
    [rgba[idx], rgba[idx + 1], rgba[idx + 2], rgba[idx + 3]]
}

#[test]
#[allow(clippy::too_many_lines)]
fn bidi_uax9_mixed_runs_wrapping_ellipsis_and_fade() {
    // 1. Predicate + paragraph base level rules (incl. Option 2A neutral-only Auto fallback).
    assert!(!has_rtl_or_bidi_chars("Hello ASCII 123"));
    assert!(has_rtl_or_bidi_chars("مرحبا"));
    assert!(has_rtl_or_bidi_chars("שלום"));
    assert!(has_rtl_or_bidi_chars("١٢٣")); // Arabic-Indic digits
    assert!(has_rtl_or_bidi_chars("\u{10800}")); // SMP Cypriot RTL
    assert!(is_bidi_control_char('\u{200F}'));
    assert!(is_bidi_control_char('\u{202C}'));
    assert!(!is_bidi_control_char('\u{200C}')); // ZWNJ preserved
    assert!(!is_bidi_control_char('\u{200D}')); // ZWJ preserved

    assert!(resolve_paragraph_base_level("Hello", TEXT_DIRECTION_RTL, false).is_rtl());
    assert!(resolve_paragraph_base_level("مرحبا", TEXT_DIRECTION_LTR, true).is_ltr());
    assert!(resolve_paragraph_base_level("مرحبا Hello", TEXT_DIRECTION_AUTO, false).is_rtl());
    assert!(resolve_paragraph_base_level("Hello مرحبا", TEXT_DIRECTION_AUTO, true).is_ltr());
    // Neutral-only Auto falls back to ambient_rtl (Option 2A).
    assert!(resolve_paragraph_base_level("$42.00", TEXT_DIRECTION_AUTO, true).is_rtl());
    assert!(resolve_paragraph_base_level("$42.00", TEXT_DIRECTION_AUTO, false).is_ltr());

    let mut atlas = GlyphAtlas::new();

    // 2. Mixed RTL+LTR visual run order: in RTL "مرحبا Hello", Arabic sits on visual RIGHT,
    //    Latin "Hello" sits on visual LEFT (still reading H->e->l->l->o left-to-right).
    let mixed = "مرحبا Hello";
    let req_rtl = make_ext_req(
        Some(400.0),
        true,
        false,
        None,
        &[],
        TEXT_DIRECTION_RTL,
        true,
        false,
    );
    let entry_mixed = atlas.get_or_build_rich_layout(mixed, req_rtl);
    assert_eq!(entry_mixed.line_len, 1);
    let line0 = atlas.rich_cache.lines[entry_mixed.line_start as usize];
    assert!(line0.para_is_rtl);
    assert!(
        line0.align_x_px > 50.0,
        "RTL logical Start should right-align inside 400px box: align_x={}",
        line0.align_x_px
    );
    let g_slice = &atlas.rich_cache.glyphs
        [line0.glyph_start as usize..(line0.glyph_start + line0.glyph_len) as usize];
    let arabic_min_x = g_slice
        .iter()
        .filter(|g| (g.byte_start as usize) < 10 && g.w_px > 0.0)
        .map(|g| g.pen_x_px)
        .fold(f32::INFINITY, f32::min);
    let latin_max_x = g_slice
        .iter()
        .filter(|g| (g.byte_start as usize) >= 11 && g.w_px > 0.0)
        .map(|g| g.pen_x_px + g.w_px)
        .fold(f32::NEG_INFINITY, f32::max);
    assert!(
        latin_max_x <= arabic_min_x + 1.0,
        "In RTL 'مرحبا Hello', Latin should sit left of Arabic: latin_max={latin_max_x}, arabic_min={arabic_min_x}"
    );

    // 3. Logical-order multi-line wrapping: first logical Arabic word MUST land on Line 1, NOT last!
    let arabic_para = "الأولى الثانية الثالثة الرابعة الخامسة السادسة";
    let req_wrap = make_ext_req(
        Some(120.0),
        false,
        false,
        None,
        &[],
        TEXT_DIRECTION_RTL,
        true,
        false,
    );
    let entry_wrap = atlas.get_or_build_rich_layout(arabic_para, req_wrap);
    assert!(
        entry_wrap.line_len >= 2,
        "expected Arabic paragraph to wrap into >=2 lines, got {}",
        entry_wrap.line_len
    );
    let first_line = atlas.rich_cache.lines[entry_wrap.line_start as usize];
    let second_line = atlas.rich_cache.lines[entry_wrap.line_start as usize + 1];
    assert_eq!(
        first_line.byte_start, 0,
        "Line 1 must start at byte 0 (first logical Arabic word)"
    );
    assert!(
        second_line.byte_start >= first_line.byte_end,
        "Line 2 must follow Line 1 in logical byte order"
    );

    // 4. Physical vs logical TextAlign::End on RTL text.
    let end_ext = NodeExt {
        flags: u16::from(TEXT_ALIGN_END) << NODE_EXT_FLAG_TEXT_ALIGN_SHIFT,
        ..NodeExt::default()
    };
    let req_logical_end = make_ext_req(
        Some(300.0),
        true,
        false,
        Some(&end_ext),
        &[],
        TEXT_DIRECTION_RTL,
        true,
        false,
    );
    let entry_log_end = atlas.get_or_build_rich_layout("مرحبا", req_logical_end);
    let log_end_line = atlas.rich_cache.lines[entry_log_end.line_start as usize];
    assert!(
        log_end_line.align_x_px.abs() < 0.5,
        "RTL logical text-end should left-align (align_x ≈ 0), got {}",
        log_end_line.align_x_px
    );

    let req_physical_right = make_ext_req(
        Some(300.0),
        true,
        false,
        Some(&end_ext),
        &[],
        TEXT_DIRECTION_RTL,
        true,
        true,
    );
    let entry_phys_right = atlas.get_or_build_rich_layout("مرحبا", req_physical_right);
    let phys_right_line = atlas.rich_cache.lines[entry_phys_right.line_start as usize];
    assert!(
        phys_right_line.align_x_px > 100.0,
        "RTL physical text-right should stay right-aligned, got {}",
        phys_right_line.align_x_px
    );

    // 5. RTL single-line ellipsis places '…' on visual LEFT (`pen_x_px == 0.0`).
    let long_arabic = "هذه جملة عربية طويلة جداً يجب قصها من الجهة اليسرى بالكامل";
    let ell_ext = NodeExt {
        flags: u16::from(TEXT_OVERFLOW_ELLIPSIS) << 5,
        ..NodeExt::default()
    };
    let req_ell = make_ext_req(
        Some(110.0),
        true,
        true,
        Some(&ell_ext),
        &[],
        TEXT_DIRECTION_RTL,
        true,
        false,
    );
    let entry_ell = atlas.get_or_build_rich_layout(long_arabic, req_ell);
    let ell_line = atlas.rich_cache.lines[entry_ell.line_start as usize];
    let ell_glyphs = &atlas.rich_cache.glyphs
        [ell_line.glyph_start as usize..(ell_line.glyph_start + ell_line.glyph_len) as usize];
    assert!(
        ell_glyphs.len() >= 2,
        "expected truncated Arabic + ellipsis"
    );
    let first_vis = ell_glyphs[0];
    assert_eq!(
        first_vis.byte_start, first_vis.byte_end,
        "visual leftmost glyph in truncated RTL line must be the synthetic ellipsis"
    );
    assert!(
        first_vis.pen_x_px <= 0.5,
        "ellipsis must sit at visual left (pen_x=0), got {}",
        first_vis.pen_x_px
    );

    // 6. RTL TextOverflow::Fade overflows left geometrically and attenuates left-edge GPU pixels.
    let fade_ext = NodeExt {
        flags: u16::from(TEXT_OVERFLOW_FADE) << NODE_EXT_FLAG_TEXT_OVERFLOW_SHIFT,
        ..NodeExt::default()
    };
    let req_fade = make_ext_req(
        Some(100.0),
        true,
        false,
        Some(&fade_ext),
        &[],
        TEXT_DIRECTION_RTL,
        true,
        false,
    );
    let mut glyphs_out: Vec<PositionedGlyphExt> = Vec::new();
    let mut decos_out: Vec<DecorationQuad> = Vec::new();
    let outcome = atlas.shape_and_rasterize_ext(
        long_arabic,
        req_fade,
        [0.0, 0.0],
        30.0,
        &mut glyphs_out,
        &mut decos_out,
    );
    assert!(
        outcome.overflowed_left && !outcome.overflowed_right,
        "RTL logical Start overflow must report overflowed_left=true, overflowed_right=false: {outcome:?}"
    );

    // Verify visual-left fade attenuation on real headless GPU!
    let mut headless = RaviaHeadless::create(200, 60).expect("headless gpu");
    headless.set_theme(&ThemePalette::default());
    let mut ctx = RaviaContext::new();
    let mut root_style = default_style();
    root_style.width = px(200.0);
    root_style.height = px(60.0);
    root_style.background = literal_rgba(0, 0, 0, 255);
    let mut text_style = default_style();
    text_style.width = px(120.0);
    text_style.height = px(32.0);
    text_style.font_size = 18.0;
    text_style.text_color = literal_rgba(255, 255, 255, 255);
    text_style.flags = STYLE_FLAG_TEXT_NO_WRAP;
    text_style.overflow = 1; // Clip
    let mut root = default_node(ELEMENT_KIND_CONTAINER, root_style);
    root.first_child_index = 1;
    root.child_count = 1;
    let mut txt = default_node(ELEMENT_KIND_TEXT, text_style);
    txt.text_utf8_offset = 0;
    txt.text_utf8_length = long_arabic.len() as u32;
    let nodes = [root, txt];
    let node_exts = [fade_ext];
    let node_ext_indices = [0_u16, 1_u16];
    let layout_exts = [
        NodeLayoutExt::default(),
        NodeLayoutExt {
            flags: NODE_LAYOUT_FLAG_DIRECTION_RTL,
            ..NodeLayoutExt::default()
        },
    ];
    let mut boxes = [LayoutBox::default(); 2];
    let pkt = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        node_count: 2,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 60.0,
        dpi_scale: 1.0,
        utf8_bytes: long_arabic.as_ptr(),
        utf8_byte_count: long_arabic.len() as u32,
        node_ext_indices: node_ext_indices.as_ptr(),
        node_exts: node_exts.as_ptr(),
        node_ext_count: 1,
        node_layout_exts: layout_exts.as_ptr(),
        ..FramePacket::default()
    };
    let mut validated = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid fade pkt");
    let mut rgba = vec![0_u8; 200 * 60 * 4];
    headless
        .render_rgba8(&mut ctx, &mut validated, Some(&mut rgba))
        .expect("render rtl fade");
    let mut left_edge_max = 0_u8;
    let mut right_side_max = 0_u8;
    for y in 0..32 {
        for x in 0..4 {
            left_edge_max = left_edge_max.max(pixel_at(&rgba, 200, x, y)[0]);
        }
        for x in 70..118 {
            right_side_max = right_side_max.max(pixel_at(&rgba, 200, x, y)[0]);
        }
    }
    assert!(
        right_side_max > 120,
        "expected bright Arabic glyphs on right side, got max={right_side_max}"
    );
    assert!(
        left_edge_max < right_side_max / 2,
        "expected left-edge RTL fade attenuation: left_max={left_edge_max}, right_max={right_side_max}"
    );
}

#[test]
#[allow(clippy::too_many_lines)]
fn bidi_mixed_selection_disjoint_rects_caret_and_hittest() {
    let mut atlas = GlyphAtlas::new();

    // 1. Mixed LTR+RTL selection produces 2 disjoint SelectionRects on the same visual line.
    let mixed = "Hello مرحبا World";
    let req_mixed = make_ext_req(
        Some(400.0),
        true,
        false,
        None,
        &[],
        TEXT_DIRECTION_LTR,
        false,
        false,
    );
    let mut rects = [SelectionRect::default(); 8];
    // "lo مر" => bytes 3..10 ("lo " = 3..6, "مر" = 6..10); leaves "حبا" (10..16) unselected in middle!
    let count = atlas.measure_selection_ext(mixed, req_mixed, 3, 10, &mut rects);
    assert_eq!(
        count,
        2,
        "expected 2 disjoint SelectionRects across LTR->RTL boundary, got {count}: {:?}",
        &rects[..count]
    );
    assert!(
        (rects[0].y - rects[1].y).abs() < 0.5,
        "both disjoint segments must sit on the same visual line"
    );
    assert!(
        rects[1].x > rects[0].x + rects[0].width + 2.0,
        "there must be an unselected visual gap between 'lo ' and 'مر' for 'حبا': {:?}",
        &rects[..count]
    );

    // 2. Pure RTL caret: byte 0 sits at visual right (> 0), byte len sits at visual left (~0).
    let rtl = "مرحبا";
    let rtl_start_x = atlas.measure_caret_x_bidi(rtl, 0, 16.0, 22.0, 400, 2.0, TEXT_DIRECTION_RTL);
    let rtl_end_x =
        atlas.measure_caret_x_bidi(rtl, rtl.len(), 16.0, 22.0, 400, 2.0, TEXT_DIRECTION_RTL);
    assert!(
        rtl_start_x > 10.0 && rtl_end_x <= 0.5 && rtl_start_x > rtl_end_x,
        "pure RTL caret must start at visual right and end at 0: start={rtl_start_x}, end={rtl_end_x}"
    );
    // Hit-testing visual left (0.0) in RTL returns byte len; visual right returns byte 0!
    assert_eq!(
        atlas.hit_test_x_bidi(rtl, 0.0, 16.0, 22.0, 400, 2.0, TEXT_DIRECTION_RTL),
        rtl.len()
    );
    assert_eq!(
        atlas.hit_test_x_bidi(
            rtl,
            rtl_start_x + 10.0,
            16.0,
            22.0,
            400,
            2.0,
            TEXT_DIRECTION_RTL
        ),
        0
    );

    // 3. LTR paragraph starting with RTL word ("مرحبا Hello"): byte 0 sits at x > 0!
    let rtl_first_ltr_para = "مرحبا Hello";
    let x0_ltr = atlas.measure_caret_x_bidi(
        rtl_first_ltr_para,
        0,
        16.0,
        22.0,
        400,
        2.0,
        TEXT_DIRECTION_LTR,
    );
    assert!(
        x0_ltr > 5.0,
        "byte 0 of 'مرحبا Hello' under Ltr must be leading edge of RTL word (> 0), got {x0_ltr}"
    );

    // 4. `atlas_multiline` right-aligns RTL lines (incl. empty RTL lines) matching `atlas_rich`.
    let m_empty =
        atlas.measure_multiline_caret_bidi("", 0, 300.0, 16.0, 22.0, 400, 1.0, TEXT_DIRECTION_RTL);
    assert!(
        (m_empty.x - 300.0).abs() < 0.5,
        "empty RTL multiline caret must sit at right edge 300.0, got {}",
        m_empty.x
    );
    let m_rtl_start = atlas.measure_multiline_caret_bidi(
        "مرحبا\n",
        0,
        300.0,
        16.0,
        22.0,
        400,
        1.0,
        TEXT_DIRECTION_RTL,
    );
    let m_rtl_line2 = atlas.measure_multiline_caret_bidi(
        "مرحبا\n",
        "مرحبا\n".len(),
        300.0,
        16.0,
        22.0,
        400,
        1.0,
        TEXT_DIRECTION_RTL,
    );
    assert!(
        (m_rtl_start.x - 300.0).abs() < 1.5,
        "RTL multiline byte 0 must sit at right edge ~300: got {}",
        m_rtl_start.x
    );
    assert_eq!(m_rtl_line2.visual_line_index, 1);
    assert!(
        (m_rtl_line2.x - 300.0).abs() < 0.5,
        "trailing empty RTL line caret must sit at right edge 300: got {}",
        m_rtl_line2.x
    );

    // 5. Vocalized Arabic GPOS combining mark coalescing ("بَ") & multi-scalar ligature ("لا").
    let vocalized = "بَ";
    let req_rtl_single = make_ext_req(
        Some(200.0),
        true,
        false,
        None,
        &[],
        TEXT_DIRECTION_RTL,
        true,
        false,
    );
    let voc_hit_left = atlas.hit_test_ext(vocalized, req_rtl_single, 0.0, 10.0);
    let voc_hit_right = atlas.hit_test_ext(vocalized, req_rtl_single, 200.0, 10.0);
    assert_eq!(voc_hit_left.byte_index as usize, vocalized.len());
    assert_eq!(voc_hit_right.byte_index, 0);

    let ligature = "لا";
    let lig_entry = atlas.get_or_build_rich_layout(ligature, req_rtl_single);
    let lig_line = atlas.rich_cache.lines[lig_entry.line_start as usize];
    let lig_mid_x = lig_line.line_w_px.mul_add(0.5, lig_line.align_x_px);
    let lig_mid_hit = atlas.hit_test_ext(ligature, req_rtl_single, lig_mid_x, 10.0);
    assert_eq!(
        lig_mid_hit.byte_index, 2,
        "clicking center of Arabic ligature 'لا' must subdivide to inner boundary byte 2, got {}",
        lig_mid_hit.byte_index
    );

    // 6. Clickable `<RichText>` link_id preserved accurately after RTL L2 visual reordering!
    let rich_text = "مرحبا docs عالم";
    let link_start = rich_text.find("docs").expect("docs slice") as u32;
    let spans = [RichTextSpan {
        byte_start: link_start,
        byte_length: 4,
        color: literal_rgba(56, 189, 248, 255),
        font_size: 0.0,
        letter_spacing_px: f32::NAN,
        font_weight: 0,
        font_family_id: 0,
        flags: 0,
        link_id: 42,
    }];
    let req_rich = make_ext_req(
        Some(300.0),
        true,
        false,
        None,
        &spans,
        TEXT_DIRECTION_RTL,
        true,
        false,
    );
    let mut link_rects = [SelectionRect::default(); 4];
    let lc = atlas.measure_selection_ext(
        rich_text,
        req_rich,
        link_start as usize,
        (link_start + 4) as usize,
        &mut link_rects,
    );
    assert_eq!(lc, 1, "expected 1 rect for 'docs' link span");
    let link_center_x = link_rects[0].width.mul_add(0.5, link_rects[0].x);
    let link_hit = atlas.hit_test_ext(rich_text, req_rich, link_center_x, 10.0);
    assert_eq!(
        link_hit.link_id, 42,
        "clicking visual center of 'docs' inside RTL RichText must resolve link_id=42"
    );
    assert_eq!(link_hit.span_index, 0);
}

#[test]
#[allow(clippy::too_many_lines)]
fn rtl_flexbox_grid_overlay_and_per_side_layout_borders() {
    let mut ctx = RaviaContext::new();

    // 1. RTL Row mirroring + per-side layout border inset (`border_left=12, right=0`) + nested LTR override.
    let mut root_s = default_style();
    root_s.width = px(200.0);
    root_s.height = px(100.0);
    root_s.direction = 0; // Row
    let mut child_s = default_style();
    child_s.width = px(40.0);
    child_s.height = px(20.0);
    let mut stretch_s = default_style();
    stretch_s.flex_grow = 1.0;
    stretch_s.height = px(20.0);

    let mut n0 = default_node(ELEMENT_KIND_CONTAINER, root_s);
    n0.first_child_index = 1;
    n0.child_count = 3;
    let mut n1 = default_node(ELEMENT_KIND_CONTAINER, child_s);
    n1.next_sibling_index = 2;
    let mut n2 = default_node(ELEMENT_KIND_CONTAINER, child_s);
    n2.next_sibling_index = 3;
    let n3 = default_node(ELEMENT_KIND_CONTAINER, stretch_s);

    let nodes = [n0, n1, n2, n3];
    let layout_exts = [
        NodeLayoutExt {
            flags: NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS,
            border_top_px16: 0,
            border_right_px16: 0,
            border_bottom_px16: 0,
            border_left_px16: NodeLayoutExt::encode_px16(12.0),
        },
        NodeLayoutExt::default(),
        NodeLayoutExt::default(),
        NodeLayoutExt::default(),
    ];
    let mut boxes = [LayoutBox::default(); 4];
    let pkt = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        node_count: 4,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: FRAME_FLAG_DEFAULT_RTL,
        node_layout_exts: layout_exts.as_ptr(),
        ..FramePacket::default()
    };
    let mut v = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid rtl row");
    ctx.compute_layout(&mut v).expect("solve rtl row");
    // In RTL Row with width=200, border_left=12, border_right=0 (inner width = 188):
    // child[0] (40px) sits flush right at x = 160; child[1] (40px) at x = 120;
    // child[2] (flex_grow=1) fills the remaining left space inset by border_left=12: x = 12, w = 108.
    assert!(
        (boxes[1].x - 160.0).abs() < 0.1
            && (boxes[2].x - 120.0).abs() < 0.1
            && (boxes[3].x - 12.0).abs() < 0.1
            && (boxes[3].width - 108.0).abs() < 0.1,
        "RTL Row + asymmetric border_left=12: c0={:?}, c1={:?}, c2={:?}",
        boxes[1],
        boxes[2],
        boxes[3]
    );

    // 1b. Nested LTR override inside an RTL root: child LTR row lays out sub-children left-to-right
    // AND fills full border-inset inner width (x=12, w=188) when stretched.
    let mut ltr_row_s = default_style();
    ltr_row_s.flex_grow = 1.0;
    ltr_row_s.height = px(20.0);
    ltr_row_s.direction = 0; // Row
    let mut nr0 = default_node(ELEMENT_KIND_CONTAINER, root_s);
    nr0.first_child_index = 1;
    nr0.child_count = 1;
    let mut nr1 = default_node(ELEMENT_KIND_CONTAINER, ltr_row_s);
    nr1.first_child_index = 2;
    nr1.child_count = 2;
    let mut nr2 = default_node(ELEMENT_KIND_CONTAINER, child_s);
    nr2.next_sibling_index = 3;
    let nr3 = default_node(ELEMENT_KIND_CONTAINER, child_s);
    let nest_nodes = [nr0, nr1, nr2, nr3];
    let nest_exts = [
        NodeLayoutExt {
            flags: NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS,
            border_top_px16: 0,
            border_right_px16: 0,
            border_bottom_px16: 0,
            border_left_px16: NodeLayoutExt::encode_px16(12.0),
        },
        NodeLayoutExt {
            flags: NODE_LAYOUT_FLAG_DIRECTION_LTR,
            ..NodeLayoutExt::default()
        },
        NodeLayoutExt::default(),
        NodeLayoutExt::default(),
    ];
    let mut nest_boxes = [LayoutBox::default(); 4];
    let nest_pkt = FramePacket {
        nodes: nest_nodes.as_ptr(),
        layout_boxes_out: nest_boxes.as_mut_ptr(),
        node_count: 4,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: FRAME_FLAG_DEFAULT_RTL,
        node_layout_exts: nest_exts.as_ptr(),
        ..FramePacket::default()
    };
    let mut nest_v = unsafe { validate_frame_packet(&raw const nest_pkt) }.expect("valid nested");
    ctx.compute_layout(&mut nest_v).expect("solve nested");
    assert!(
        (nest_boxes[1].x - 12.0).abs() < 0.1
            && (nest_boxes[1].width - 188.0).abs() < 0.1
            && (nest_boxes[2].x - 12.0).abs() < 0.1
            && (nest_boxes[3].x - 52.0).abs() < 0.1,
        "Nested LTR row inside RTL + border_left=12: row={:?}, sub0={:?}, sub1={:?}",
        nest_boxes[1],
        nest_boxes[2],
        nest_boxes[3]
    );

    // 2. Column AlignItems::FlexStart flips to right in RTL (nowrap), while wrapped Column swaps
    // Wrap<->WrapReverse without double-flipping AlignItems.
    let mut col_s = default_style();
    col_s.width = px(200.0);
    col_s.height = px(100.0);
    col_s.direction = 1; // Column
    col_s.align_items = 1; // FlexStart
    let mut col_root = default_node(ELEMENT_KIND_CONTAINER, col_s);
    col_root.first_child_index = 1;
    col_root.child_count = 1;
    let col_child = default_node(ELEMENT_KIND_CONTAINER, child_s);
    let col_nodes = [col_root, col_child];
    let mut col_boxes = [LayoutBox::default(); 2];
    let col_pkt = FramePacket {
        nodes: col_nodes.as_ptr(),
        layout_boxes_out: col_boxes.as_mut_ptr(),
        node_count: 2,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: FRAME_FLAG_DEFAULT_RTL,
        ..FramePacket::default()
    };
    let mut col_v = unsafe { validate_frame_packet(&raw const col_pkt) }.expect("valid col");
    ctx.compute_layout(&mut col_v).expect("solve col");
    assert!(
        (col_boxes[1].x - 160.0).abs() < 0.1,
        "RTL Column AlignItems::FlexStart must align child to right edge 160, got {}",
        col_boxes[1].x
    );

    // 2b. Wrapped RTL Column (`flex_wrap = 1`): wraps into 2 columns flowing right-to-left
    // (col 1 on the right, col 2 to its left) without double-flipping AlignItems.
    let mut wcol_s = default_style();
    wcol_s.width = px(200.0);
    wcol_s.height = px(50.0);
    wcol_s.direction = 1; // Column
    wcol_s.flex_wrap = 1; // Wrap -> WrapReverse in RTL
    wcol_s.align_items = 1; // FlexStart (must NOT double-flip when wrapped!)
    let mut wcol_item_s = default_style();
    wcol_item_s.width = px(40.0);
    wcol_item_s.height = px(30.0);
    let mut wcol_root = default_node(ELEMENT_KIND_CONTAINER, wcol_s);
    wcol_root.first_child_index = 1;
    wcol_root.child_count = 2;
    let mut wcol_c0 = default_node(ELEMENT_KIND_CONTAINER, wcol_item_s);
    wcol_c0.next_sibling_index = 2;
    let wcol_c1 = default_node(ELEMENT_KIND_CONTAINER, wcol_item_s);
    let wcol_nodes = [wcol_root, wcol_c0, wcol_c1];
    let mut wcol_boxes = [LayoutBox::default(); 3];
    let wcol_pkt = FramePacket {
        nodes: wcol_nodes.as_ptr(),
        layout_boxes_out: wcol_boxes.as_mut_ptr(),
        node_count: 3,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 50.0,
        dpi_scale: 1.0,
        frame_flags: FRAME_FLAG_DEFAULT_RTL,
        ..FramePacket::default()
    };
    let mut wcol_v = unsafe { validate_frame_packet(&raw const wcol_pkt) }.expect("valid wcol");
    ctx.compute_layout(&mut wcol_v).expect("solve wcol");
    assert!(
        wcol_boxes[1].x > wcol_boxes[2].x + 30.0 && wcol_boxes[1].x >= 100.0,
        "Wrapped RTL Column must place 1st column right of 2nd column without double-flipping: c0={:?}, c1={:?}",
        wcol_boxes[1],
        wcol_boxes[2]
    );

    // 3. RTL Display::Grid: mirrors columns, NEVER flips vertical AlignItems::FlexStart, AND preserves child horizontal margins!
    let mut grid_s = default_style();
    grid_s.width = px(200.0);
    grid_s.height = px(100.0);
    grid_s.align_items = 1; // FlexStart (must stay TOP vertically!)
    grid_s.flags = STYLE_FLAG_DISPLAY_GRID;
    grid_s.direction = 2; // 2 equal columns (100px each)
    let mut g_c0_s = default_style();
    g_c0_s.height = px(20.0);
    g_c0_s.margin.left = 15.0; // physical left margin inside Col 0 track!
    let mut g_c1_s = default_style();
    g_c1_s.height = px(20.0);

    let mut g_root = default_node(ELEMENT_KIND_CONTAINER, grid_s);
    g_root.first_child_index = 1;
    g_root.child_count = 2;
    let mut g_c0 = default_node(ELEMENT_KIND_CONTAINER, g_c0_s);
    g_c0.next_sibling_index = 2;
    let g_c1 = default_node(ELEMENT_KIND_CONTAINER, g_c1_s);
    let g_nodes = [g_root, g_c0, g_c1];
    let mut g_boxes = [LayoutBox::default(); 3];
    let g_pkt = FramePacket {
        nodes: g_nodes.as_ptr(),
        layout_boxes_out: g_boxes.as_mut_ptr(),
        node_count: 3,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 100.0,
        dpi_scale: 1.0,
        frame_flags: FRAME_FLAG_DEFAULT_RTL,
        ..FramePacket::default()
    };
    let mut g_v = unsafe { validate_frame_packet(&raw const g_pkt) }.expect("valid rtl grid");
    ctx.compute_layout(&mut g_v).expect("solve rtl grid");
    // Column 0 mirrors to right track [100..200]; with physical margin.left=15 => x=115, w=85, y=0 (TOP!).
    // Column 1 mirrors to left track [0..100] => x=0, w=100, y=0 (TOP!).
    assert!(
        (g_boxes[1].x - 115.0).abs() < 0.2 && (g_boxes[1].width - 85.0).abs() < 0.2,
        "RTL Grid col 0 must mirror to right track preserving margin.left=15: {:?}",
        g_boxes[1]
    );
    assert!(
        g_boxes[1].y.abs() < 0.1 && g_boxes[2].y.abs() < 0.1,
        "RTL Grid must NOT flip vertical AlignItems::FlexStart: y0={}, y1={}",
        g_boxes[1].y,
        g_boxes[2].y
    );
    assert!(
        g_boxes[2].x.abs() < 0.2 && (g_boxes[2].width - 100.0).abs() < 0.2,
        "RTL Grid col 1 must mirror to left track [0..100]: {:?}",
        g_boxes[2]
    );

    // 4. End-to-end OverlayPortal inside RTL tree inherits parent RTL automatically.
    // Pure `place_overlay_box` RTL/physical unit coverage lives in `ravia_geometry::tests`.
    let mut ov_root_s = default_style();
    ov_root_s.width = px(400.0);
    ov_root_s.height = px(300.0);
    let mut ov_anchor_s = default_style();
    ov_anchor_s.width = px(80.0);
    ov_anchor_s.height = px(24.0);
    ov_anchor_s.margin.left = 100.0;
    let mut ov_pop_s = default_style();
    ov_pop_s.width = px(40.0);
    ov_pop_s.height = px(20.0);
    ov_pop_s.flags = STYLE_FLAG_OVERLAY_PORTAL;
    ov_pop_s.overlay_placement = PLACEMENT_BOTTOM_START;

    let mut or0 = default_node(ELEMENT_KIND_CONTAINER, ov_root_s);
    or0.first_child_index = 1;
    or0.child_count = 1;
    let mut or1 = default_node(ELEMENT_KIND_CONTAINER, ov_anchor_s);
    or1.first_child_index = 2;
    or1.child_count = 1;
    let mut or2 = default_node(ELEMENT_KIND_CONTAINER, ov_pop_s);
    or2.overlay_anchor_index = 1;
    let ov_nodes = [or0, or1, or2];
    let mut ov_boxes = [LayoutBox::default(); 3];
    let ov_pkt = FramePacket {
        nodes: ov_nodes.as_ptr(),
        layout_boxes_out: ov_boxes.as_mut_ptr(),
        node_count: 3,
        root_node_index: 0,
        logical_width: 400.0,
        logical_height: 300.0,
        dpi_scale: 1.0,
        frame_flags: FRAME_FLAG_DEFAULT_RTL,
        ..FramePacket::default()
    };
    let mut ov_v = unsafe { validate_frame_packet(&raw const ov_pkt) }.expect("valid ov pkt");
    ctx.compute_layout(&mut ov_v).expect("solve ov pkt");
    let expected_pop_x = ov_boxes[1].x + ov_boxes[1].width - ov_boxes[2].width;
    assert!(
        (ov_boxes[2].x - expected_pop_x).abs() < 0.2,
        "RTL OverlayPortal BottomStart must align with anchor right edge: expected={expected_pop_x}, actual={}",
        ov_boxes[2].x
    );
}

#[test]
#[allow(clippy::too_many_lines, clippy::similar_names)]
fn per_side_border_sdf_pixels_zero_bleed_corners_and_canvas_parity() {
    let mut headless = RaviaHeadless::create(200, 120).expect("headless gpu");
    headless.set_theme(&ThemePalette::default());
    let mut ctx = RaviaContext::new();

    let render_box = |headless: &mut RaviaHeadless,
                      ctx: &mut RaviaContext,
                      radii: Corners,
                      bg: ColorToken,
                      border_color: ColorToken,
                      borders: [f32; 4]|
     -> Vec<u8> {
        let mut root_s = default_style();
        root_s.width = px(200.0);
        root_s.height = px(120.0);
        root_s.background = literal_rgba(0, 0, 0, 255);
        root_s.padding = Edges {
            top: 20.0,
            right: 20.0,
            bottom: 20.0,
            left: 20.0,
        };
        let mut box_s = default_style();
        box_s.width = px(100.0);
        box_s.height = px(60.0);
        box_s.background = bg;
        box_s.border_color = border_color;
        box_s.border_radius = radii;
        let mut root = default_node(ELEMENT_KIND_CONTAINER, root_s);
        root.first_child_index = 1;
        root.child_count = 1;
        let card = default_node(ELEMENT_KIND_CONTAINER, box_s);
        let nodes = [root, card];
        let layout_exts = [
            NodeLayoutExt::default(),
            NodeLayoutExt {
                flags: NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS,
                border_top_px16: NodeLayoutExt::encode_px16(borders[0]),
                border_right_px16: NodeLayoutExt::encode_px16(borders[1]),
                border_bottom_px16: NodeLayoutExt::encode_px16(borders[2]),
                border_left_px16: NodeLayoutExt::encode_px16(borders[3]),
            },
        ];
        let mut boxes = [LayoutBox::default(); 2];
        let pkt = FramePacket {
            nodes: nodes.as_ptr(),
            layout_boxes_out: boxes.as_mut_ptr(),
            node_count: 2,
            root_node_index: 0,
            logical_width: 200.0,
            logical_height: 120.0,
            dpi_scale: 1.0,
            node_layout_exts: layout_exts.as_ptr(),
            ..FramePacket::default()
        };
        let mut v = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid border pkt");
        let mut rgba = vec![0_u8; 200 * 120 * 4];
        headless
            .render_rgba8(ctx, &mut v, Some(&mut rgba))
            .expect("render border");
        rgba
    };

    let bg = literal_rgba(20, 40, 200, 255); // Blue fill
    let red = literal_rgba(240, 20, 20, 255); // Red border

    // 1. `border-b-4` (box at [20..120, 20..80]): red bottom strip, ZERO red bleed on top/left/right!
    let rgba_b = render_box(
        &mut headless,
        &mut ctx,
        zero_corners(),
        bg,
        red,
        [0.0, 0.0, 4.0, 0.0],
    );
    let bottom_px = pixel_at(&rgba_b, 200, 70, 78);
    let top_px = pixel_at(&rgba_b, 200, 70, 20);
    let left_px = pixel_at(&rgba_b, 200, 20, 50);
    let right_px = pixel_at(&rgba_b, 200, 119, 50);
    assert!(
        bottom_px[0] > 220 && bottom_px[2] < 40,
        "expected red bottom strip: {bottom_px:?}"
    );
    assert!(
        top_px[0] <= 25 && top_px[2] > 180,
        "0 phantom bleed on top: {top_px:?}"
    );
    assert!(
        left_px[0] <= 25 && left_px[2] > 180,
        "0 phantom bleed on left: {left_px:?}"
    );
    assert!(
        right_px[0] <= 25 && right_px[2] > 180,
        "0 phantom bleed on right: {right_px:?}"
    );

    // 2. `border-l-4 rounded-lg` (r=12): curved crescent on left corner, 0 bleed on top-mid/right/bottom-mid.
    let r12 = Corners {
        top_left: 12.0,
        top_right: 12.0,
        bottom_right: 12.0,
        bottom_left: 12.0,
    };
    let rgba_crescent = render_box(&mut headless, &mut ctx, r12, bg, red, [0.0, 0.0, 0.0, 4.0]);
    let left_mid = pixel_at(&rgba_crescent, 200, 21, 50);
    let top_mid = pixel_at(&rgba_crescent, 200, 70, 20);
    let right_mid = pixel_at(&rgba_crescent, 200, 119, 50);
    // Curved corner crescent: at (24, 24) inside the top-left arc (distance from corner center (32,32) is ~11.3 < 12,
    // ellipse rx=8, ry=12 => (-8/8)^2 + (-8/12)^2 = 1.44 > 1 => strictly in red crescent!).
    let corner_crescent = pixel_at(&rgba_crescent, 200, 24, 24);
    assert!(left_mid[0] > 220, "expected red left strip: {left_mid:?}");
    assert!(
        corner_crescent[0] > 200,
        "expected CSS L3 curved crescent at top-left corner: {corner_crescent:?}"
    );
    assert!(
        top_mid[0] <= 25 && top_mid[2] > 180,
        "0 bleed on top-mid: {top_mid:?}"
    );
    assert!(
        right_mid[0] <= 25 && right_mid[2] > 180,
        "0 bleed on right-mid: {right_mid:?}"
    );

    // 3. `border-t-2 border-l-6 rounded-xl` (r=16): elliptical inner corner (rx=10, ry=14).
    let r16 = Corners {
        top_left: 16.0,
        top_right: 16.0,
        bottom_right: 16.0,
        bottom_left: 16.0,
    };
    let rgba_ell = render_box(&mut headless, &mut ctx, r16, bg, red, [2.0, 0.0, 0.0, 6.0]);
    assert!(pixel_at(&rgba_ell, 200, 70, 21)[0] > 220, "top-2 visible");
    assert!(pixel_at(&rgba_ell, 200, 23, 50)[0] > 220, "left-6 visible");
    assert!(pixel_at(&rgba_ell, 200, 70, 79)[0] <= 25, "bottom-0 clean");
    assert!(pixel_at(&rgba_ell, 200, 119, 50)[0] <= 25, "right-0 clean");
    // Interior just inside elliptical inner corner stays blue fill.
    let inner_fill = pixel_at(&rgba_ell, 200, 36, 36);
    assert!(
        inner_fill[2] > 180 && inner_fill[0] <= 25,
        "interior blue: {inner_fill:?}"
    );

    // 4. Sharp 90° inner corner (`b >= r`): `border-l-8 border-t-2 rounded-sm` (r=4).
    let r4 = Corners {
        top_left: 4.0,
        top_right: 4.0,
        bottom_right: 4.0,
        bottom_left: 4.0,
    };
    let rgba_sharp = render_box(&mut headless, &mut ctx, r4, bg, red, [2.0, 0.0, 0.0, 8.0]);
    // At (28, 22) -> just inside x=28 (20+8) and y=22 (20+2): sharp 90° corner puts (29, 23) cleanly in fill!
    let sharp_in = pixel_at(&rgba_sharp, 200, 29, 23);
    let sharp_b = pixel_at(&rgba_sharp, 200, 27, 23);
    assert!(
        sharp_b[0] > 200,
        "left-8 border visible at x=27: {sharp_b:?}"
    );
    assert!(
        sharp_in[2] > 180 && sharp_in[0] <= 25,
        "sharp inner corner fill at (29,23): {sharp_in:?}"
    );

    // 5. `rounded-full` (`9999.0`) clamps cleanly without blowing up `r - b`.
    let r_full = Corners {
        top_left: 9999.0,
        top_right: 9999.0,
        bottom_right: 9999.0,
        bottom_left: 9999.0,
    };
    let rgba_full = render_box(
        &mut headless,
        &mut ctx,
        r_full,
        bg,
        red,
        [4.0, 0.0, 4.0, 0.0],
    );
    assert!(
        pixel_at(&rgba_full, 200, 70, 21)[0] > 200,
        "rounded-full top border visible"
    );
    assert!(
        pixel_at(&rgba_full, 200, 70, 50)[2] > 180,
        "rounded-full center stays blue fill"
    );

    // 6. Translucent per-side border composites Porter-Duff cleanly with zero corner double-alpha.
    let semi_red = literal_rgba(255, 0, 0, 128);
    let rgba_semi = render_box(
        &mut headless,
        &mut ctx,
        zero_corners(),
        bg,
        semi_red,
        [4.0, 0.0, 0.0, 4.0],
    );
    let edge_px = pixel_at(&rgba_semi, 200, 70, 21);
    let corner_px = pixel_at(&rgba_semi, 200, 21, 21);
    assert!(
        edge_px[0].abs_diff(corner_px[0]) <= 3 && edge_px[2].abs_diff(corner_px[2]) <= 3,
        "translucent per-side border corner must have zero double-alpha: edge={edge_px:?}, corner={corner_px:?}"
    );
    assert!(
        edge_px[2] > 60,
        "Porter-Duff must preserve blue bg under translucent border: {edge_px:?}"
    );

    // 7. Canvas stroked `DrawRoundedRect` renders ALL 4 sides (`emit_m5b1.rs` TRBL regression guard!).
    let mut c_root_s = default_style();
    c_root_s.width = px(200.0);
    c_root_s.height = px(120.0);
    c_root_s.background = literal_rgba(0, 0, 0, 255);
    let mut canvas_s = default_style();
    canvas_s.width = px(200.0);
    canvas_s.height = px(120.0);
    let mut c_root = default_node(ELEMENT_KIND_CONTAINER, c_root_s);
    c_root.first_child_index = 1;
    c_root.child_count = 1;
    let c_node = default_node(ELEMENT_KIND_CANVAS, canvas_s);
    let c_nodes = [c_root, c_node];
    let c_ext = NodeExt {
        canvas_cmd_start: 0,
        canvas_cmd_count: 1,
        ..NodeExt::default()
    };
    let c_ext_indices = [0_u16, 1_u16];
    let cmd = CanvasCommand {
        op: CANVAS_OP_RECT,
        flags: CANVAS_FLAG_STROKE_ACTIVE,
        aux: 0,
        color: transparent_token(),
        stroke_color: literal_rgba(0, 255, 0, 255),
        u0: 0,
        u1: 0,
        params: [20.0, 20.0, 100.0, 60.0, 0.0, 0.0, 0.0, 0.0, 4.0],
    };
    let mut c_boxes = [LayoutBox::default(); 2];
    let c_pkt = FramePacket {
        nodes: c_nodes.as_ptr(),
        layout_boxes_out: c_boxes.as_mut_ptr(),
        node_count: 2,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 120.0,
        dpi_scale: 1.0,
        node_ext_indices: c_ext_indices.as_ptr(),
        node_exts: &raw const c_ext,
        node_ext_count: 1,
        canvas_commands: &raw const cmd,
        canvas_command_count: 1,
        ..FramePacket::default()
    };
    let mut c_v = unsafe { validate_frame_packet(&raw const c_pkt) }.expect("valid canvas pkt");
    let mut c_rgba = vec![0_u8; 200 * 120 * 4];
    headless
        .render_rgba8(&mut ctx, &mut c_v, Some(&mut c_rgba))
        .expect("render canvas stroke");
    assert!(pixel_at(&c_rgba, 200, 70, 21)[1] > 200, "canvas top stroke");
    assert!(
        pixel_at(&c_rgba, 200, 118, 50)[1] > 200,
        "canvas right stroke"
    );
    assert!(
        pixel_at(&c_rgba, 200, 70, 78)[1] > 200,
        "canvas bottom stroke"
    );
    assert!(
        pixel_at(&c_rgba, 200, 21, 50)[1] > 200,
        "canvas left stroke"
    );
}

#[test]
#[allow(clippy::too_many_lines)]
fn ffi_m7a_bidi_validation_and_error_codes() {
    let mut ctx = RaviaContext::new();
    let ctx_ptr = &raw mut ctx;
    let sample = "مرحبا Hello";
    let bad_utf8: [u8; 2] = [0xFF, 0xFE];
    let mut out_x = 0.0_f32;
    let mut out_idx = 0_u32;
    let mut out_span = 0_u32;
    let mut out_link = 0_u16;
    let mut out_count = 0_u32;
    let mut out_metrics = MultilineCaretMetrics::default();
    let mut rects = [SelectionRect::default(); 4];
    let bad_layout_ext = NodeLayoutExt {
        flags: 1 << 7,
        ..NodeLayoutExt::default()
    };
    let good_layout_ext = NodeLayoutExt {
        flags: NODE_LAYOUT_FLAG_DIRECTION_RTL,
        ..NodeLayoutExt::default()
    };
    let unaligned_buf = [0_u8; 32];
    #[allow(clippy::cast_ptr_alignment)]
    let bad_align_layout = unsafe { unaligned_buf.as_ptr().add(1) }.cast::<NodeLayoutExt>();

    // Null / invalid args / invalid UTF-8 / invalid reserved flags across all 7 exports:
    unsafe {
        // 1. ravia_text_measure_caret_x_bidi
        assert_eq!(
            ravia_text_measure_caret_x_bidi(
                std::ptr::null_mut(),
                sample.as_ptr(),
                sample.len() as u32,
                0,
                16.0,
                22.0,
                400,
                1.0,
                TEXT_DIRECTION_RTL,
                &raw mut out_x
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_text_measure_caret_x_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                0,
                16.0,
                22.0,
                400,
                0.0,
                TEXT_DIRECTION_RTL,
                &raw mut out_x
            ),
            RaviaStatus::InvalidArgument
        );
        assert_eq!(
            ravia_text_measure_caret_x_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                0,
                16.0,
                22.0,
                400,
                1.0,
                4,
                &raw mut out_x
            ),
            RaviaStatus::InvalidArgument
        );
        assert_eq!(
            ravia_text_measure_caret_x_bidi(
                ctx_ptr,
                bad_utf8.as_ptr(),
                2,
                0,
                16.0,
                22.0,
                400,
                1.0,
                TEXT_DIRECTION_RTL,
                &raw mut out_x
            ),
            RaviaStatus::InvalidUtf8
        );
        assert_eq!(
            ravia_text_measure_caret_x_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                0,
                16.0,
                22.0,
                400,
                1.0,
                TEXT_DIRECTION_RTL,
                &raw mut out_x
            ),
            RaviaStatus::Ok
        );
        assert!(out_x > 10.0);

        // 2. ravia_text_hit_test_x_bidi
        assert_eq!(
            ravia_text_hit_test_x_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                0.0,
                16.0,
                22.0,
                400,
                1.0,
                99,
                &raw mut out_idx
            ),
            RaviaStatus::InvalidArgument
        );
        assert_eq!(
            ravia_text_hit_test_x_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                0.0,
                16.0,
                22.0,
                400,
                1.0,
                TEXT_DIRECTION_RTL,
                &raw mut out_idx
            ),
            RaviaStatus::Ok
        );

        // 3. ravia_text_measure_multiline_caret_bidi
        assert_eq!(
            ravia_text_measure_multiline_caret_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                0,
                200.0,
                16.0,
                22.0,
                400,
                -1.0,
                TEXT_DIRECTION_RTL,
                &raw mut out_metrics
            ),
            RaviaStatus::InvalidArgument
        );
        assert_eq!(
            ravia_text_measure_multiline_caret_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                0,
                200.0,
                16.0,
                22.0,
                400,
                1.0,
                TEXT_DIRECTION_RTL,
                &raw mut out_metrics
            ),
            RaviaStatus::Ok
        );

        // 4. ravia_text_hit_test_multiline_bidi
        assert_eq!(
            ravia_text_hit_test_multiline_bidi(
                ctx_ptr,
                std::ptr::null(),
                4,
                0.0,
                0.0,
                200.0,
                16.0,
                22.0,
                400,
                1.0,
                TEXT_DIRECTION_RTL,
                &raw mut out_idx
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_text_hit_test_multiline_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                0.0,
                0.0,
                200.0,
                16.0,
                22.0,
                400,
                1.0,
                TEXT_DIRECTION_RTL,
                &raw mut out_idx
            ),
            RaviaStatus::Ok
        );

        // 5. ravia_text_measure_multiline_selection_bidi
        assert_eq!(
            ravia_text_measure_multiline_selection_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                0,
                6,
                200.0,
                16.0,
                22.0,
                400,
                1.0,
                TEXT_DIRECTION_RTL,
                std::ptr::null_mut(),
                4,
                &raw mut out_count
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_text_measure_multiline_selection_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                0,
                6,
                200.0,
                16.0,
                22.0,
                400,
                1.0,
                TEXT_DIRECTION_RTL,
                rects.as_mut_ptr(),
                4,
                &raw mut out_count
            ),
            RaviaStatus::Ok
        );
        assert!(out_count >= 1);

        // 6. ravia_text_hit_test_ext_bidi
        assert_eq!(
            ravia_text_hit_test_ext_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                std::ptr::null(),
                std::ptr::null(),
                0,
                10.0,
                10.0,
                200.0,
                16.0,
                22.0,
                400,
                1,
                1.0,
                1.0,
                &raw const bad_layout_ext,
                1,
                &raw mut out_idx,
                &raw mut out_span,
                &raw mut out_link
            ),
            RaviaStatus::InvalidPacket
        );
        assert_eq!(
            ravia_text_hit_test_ext_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                std::ptr::null(),
                std::ptr::null(),
                0,
                10.0,
                10.0,
                200.0,
                16.0,
                22.0,
                400,
                1,
                1.0,
                1.0,
                bad_align_layout,
                1,
                &raw mut out_idx,
                &raw mut out_span,
                &raw mut out_link
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_text_hit_test_ext_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                std::ptr::null(),
                std::ptr::null(),
                0,
                10.0,
                10.0,
                200.0,
                16.0,
                22.0,
                400,
                1,
                1.0,
                1.0,
                &raw const good_layout_ext,
                1,
                &raw mut out_idx,
                &raw mut out_span,
                &raw mut out_link
            ),
            RaviaStatus::Ok
        );

        // 7. ravia_text_measure_selection_ext_bidi
        assert_eq!(
            ravia_text_measure_selection_ext_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                std::ptr::null(),
                std::ptr::null(),
                0,
                0,
                6,
                200.0,
                16.0,
                22.0,
                400,
                1,
                1.0,
                1.0,
                &raw const bad_layout_ext,
                1,
                rects.as_mut_ptr(),
                4,
                &raw mut out_count
            ),
            RaviaStatus::InvalidPacket
        );
        assert_eq!(
            ravia_text_measure_selection_ext_bidi(
                ctx_ptr,
                sample.as_ptr(),
                sample.len() as u32,
                std::ptr::null(),
                std::ptr::null(),
                0,
                0,
                6,
                200.0,
                16.0,
                22.0,
                400,
                1,
                1.0,
                1.0,
                &raw const good_layout_ext,
                1,
                rects.as_mut_ptr(),
                4,
                &raw mut out_count
            ),
            RaviaStatus::Ok
        );
        assert!(out_count >= 1);
    }
}

#[test]
fn bidi_nested_isolates_and_multiline_auto_mixed_paragraphs() {
    let mut atlas = GlyphAtlas::new();

    // Stress test with explicit Unicode isolates (LRI/RLI/FSI/PDI) and paired brackets (L4 mirroring):
    // must strip internal Bidi controls cleanly without tofu or premature RLO popout.
    let isolated = "\u{2067}مرحبا (123) \u{2066}Ravia\u{2069}\u{2069}";
    let req = make_ext_req(
        Some(300.0),
        true,
        false,
        None,
        &[],
        TEXT_DIRECTION_AUTO,
        false,
        false,
    );
    let entry = atlas.get_or_build_rich_layout(isolated, req);
    assert_eq!(entry.line_len, 1);
    assert!(entry.measured_w_px > 20.0);

    // Multi-paragraph TextArea mixing an English paragraph and an Arabic paragraph under Auto:
    // Paragraph 1 is left-aligned (x(0) == 0), Paragraph 2 is right-aligned (x(para2_start) ≈ 300)!
    let multi = "Hello English\nمرحبا بالعربية";
    let para2_start = multi.find('\n').expect("nl") + 1;
    let m1 = atlas.measure_multiline_caret_bidi(
        multi,
        0,
        300.0,
        16.0,
        22.0,
        400,
        1.0,
        TEXT_DIRECTION_AUTO,
    );
    let m2 = atlas.measure_multiline_caret_bidi(
        multi,
        para2_start,
        300.0,
        16.0,
        22.0,
        400,
        1.0,
        TEXT_DIRECTION_AUTO,
    );
    assert!(
        m1.x <= 0.5,
        "English para 1 under Auto must start at x=0, got {}",
        m1.x
    );
    assert_eq!(m1.visual_line_index, 0);
    assert_eq!(m2.visual_line_index, 1);
    assert!(
        m2.x > 250.0,
        "Arabic para 2 under Auto must start near right edge 300, got {}",
        m2.x
    );
    // Keep constants referenced cleanly for unused-import linting.
    let _ = (
        ELEMENT_KIND_RICH_TEXT,
        NODE_LAYOUT_FLAG_DIRECTION_AUTO,
        NODE_LAYOUT_FLAG_TEXT_ALIGN_PHYSICAL,
        TEXT_DIRECTION_INHERIT,
    );
}

#[test]
#[allow(clippy::too_many_lines)]
fn m7a2_review_regressions_clip_selection_bidi_controls_wrap_and_decorations() {
    // 1. Overflow::Visible container with asymmetric rounded borders must NOT clip overflowing children!
    let mut ctx = RaviaContext::new();
    let mut renderer = RaviaHeadless::create(260, 140).expect("headless");
    renderer.set_theme(&ThemePalette::default());
    let mut root_s = default_style();
    root_s.width = px(260.0);
    root_s.height = px(140.0);
    root_s.background = literal_rgba(15, 20, 30, 255);

    let mut card_s = default_style();
    card_s.position = 1; // Absolute
    card_s.inset.left = 20.0;
    card_s.inset.top = 20.0;
    card_s.width = px(120.0);
    card_s.height = px(80.0);
    card_s.background = literal_rgba(30, 40, 60, 255);
    card_s.border_color = literal_rgba(255, 60, 60, 255);
    card_s.border_radius = Corners {
        top_left: 12.0,
        top_right: 12.0,
        bottom_right: 12.0,
        bottom_left: 12.0,
    };

    let mut badge_s = default_style();
    badge_s.position = 1; // Absolute child overflowing outside card's right edge!
    badge_s.inset.left = 150.0;
    badge_s.inset.top = 20.0;
    badge_s.width = px(40.0);
    badge_s.height = px(40.0);
    badge_s.background = literal_rgba(40, 240, 80, 255);

    let mut n0 = default_node(ELEMENT_KIND_CONTAINER, root_s);
    n0.first_child_index = 1;
    n0.child_count = 1;
    let mut n1 = default_node(ELEMENT_KIND_CONTAINER, card_s);
    n1.first_child_index = 2;
    n1.child_count = 1;
    let n2 = default_node(ELEMENT_KIND_CONTAINER, badge_s);

    let nodes = [n0, n1, n2];
    let layout_exts = [
        NodeLayoutExt::default(),
        NodeLayoutExt {
            flags: NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS,
            border_top_px16: 0,
            border_right_px16: 0,
            border_bottom_px16: NodeLayoutExt::encode_px16(2.0),
            border_left_px16: NodeLayoutExt::encode_px16(6.0),
        },
        NodeLayoutExt::default(),
    ];
    let mut boxes = [LayoutBox::default(); 3];
    let pkt = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        node_count: 3,
        root_node_index: 0,
        logical_width: 260.0,
        logical_height: 140.0,
        dpi_scale: 1.0,
        node_layout_exts: layout_exts.as_ptr(),
        ..FramePacket::default()
    };
    let mut v = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid overflow card");
    let mut rgba = vec![0_u8; 260 * 140 * 4];
    renderer
        .render_rgba8(&mut ctx, &mut v, Some(&mut rgba))
        .expect("render overflow card");
    let badge_px = pixel_at(&rgba, 260, 190, 60);
    assert!(
        badge_px[1] > 200 && badge_px[0] < 80,
        "Overflow::Visible asymmetric rounded card must NOT clip child badge, got {badge_px:?}"
    );

    // 2. Soft-wrapped selection starting at trimmed trailing space must NOT highlight Line 1!
    let mut atlas = GlyphAtlas::new();
    let soft_text = "World Hello";
    let no_wrap_ltr = make_ext_req(
        Some(500.0),
        true,
        false,
        None,
        &[],
        TEXT_DIRECTION_LTR,
        false,
        false,
    );
    let (w_world, _) = atlas.measure_text_ext("World", no_wrap_ltr);
    let (w_space, _) = atlas.measure_text_ext("World ", no_wrap_ltr);
    let space_w = (w_space - w_world).max(2.0);
    let tight_limit = space_w.mul_add(0.4, w_world); // word1 <= limit < word1 + space, word2 <= limit!
    let wrap_req = make_ext_req(
        Some(tight_limit),
        false,
        false,
        None,
        &[],
        TEXT_DIRECTION_LTR,
        false,
        false,
    );
    let mut sel_rects = [SelectionRect::default(); 8];
    let sel_n =
        atlas.measure_selection_ext(soft_text, wrap_req, 5, soft_text.len(), &mut sel_rects);
    assert_eq!(
        sel_n,
        1,
        "Selecting [5..11) starting at trimmed soft-wrap space must emit only 1 rect on Line 2, got {:?}",
        &sel_rects[..sel_n]
    );
    assert!(
        sel_rects[0].y >= 20.0,
        "Selection rect must be on Line 2 (not Line 1!), got {:?}",
        sel_rects[0]
    );

    // 3. Soft-wrap parity between atlas_bidi and atlas_multiline at tight_limit AND with multi-space!
    for sample in ["World Hello", "World   Hello"] {
        let w2_start = sample.find("Hello").expect("hello");
        let ml_end = atlas.measure_multiline_caret_bidi(
            sample,
            sample.len(),
            tight_limit,
            16.0,
            22.0,
            400,
            1.0,
            TEXT_DIRECTION_LTR,
        );
        assert_eq!(
            ml_end.visual_line_index, 1,
            "Sample '{sample}' at tight_limit={tight_limit} must wrap into exactly 2 lines (no phantom space line), got line {}",
            ml_end.visual_line_index
        );
        let ml_w2 = atlas.measure_multiline_caret_bidi(
            sample,
            w2_start,
            tight_limit,
            16.0,
            22.0,
            400,
            1.0,
            TEXT_DIRECTION_LTR,
        );
        assert_eq!(ml_w2.visual_line_index, 1);
        assert!(
            ml_w2.x <= 0.5,
            "Line 2 of '{sample}' must start at x=0 (no orphaned spaces), got {}",
            ml_w2.x
        );
    }

    // 4. Bidi isolate after space wraps cleanly + ZWNJ stays atomic + digit before LRM keeps tnum!
    let iso_text = "\u{2067}مرحبا \u{2066}Ravia\u{2069}\u{2069}";
    let (_, iso_h) = atlas.measure_text_ext(
        iso_text,
        make_ext_req(
            Some(55.0),
            false,
            false,
            None,
            &[],
            TEXT_DIRECTION_RTL,
            true,
            false,
        ),
    );
    assert!(
        iso_h >= 40.0,
        "Space preceding FSI/LRI isolate must still be recognized as break whitespace, got h={iso_h}"
    );

    // 4a. Coalesced base + ZWNJ (`BidiClass::BN`) and base + RLM (`is_bidi_control_char`) must stay
    // atomic during hit-testing (never subdivided at the joiner/control boundary!).
    let zwnj_text = "ی\u{200C}";
    let zwnj_cell = [CachedRichGlyph {
        font_id: cosmic_text::fontdb::ID::dummy(),
        glyph_id: 1,
        font_size_px: 18.0,
        font_weight: 400,
        flags: cosmic_text::CacheKeyFlags::empty(),
        x_px: 0.0,
        pen_x_px: 0.0,
        y_px: 0.0,
        w_px: 20.0,
        byte_start: 0,
        byte_end: zwnj_text.len() as u32,
        span_index: u32::MAX,
        bidi_level: 1,
    }];
    for probe_x in [4.0_f32, 9.5, 10.5, 16.0] {
        let (b, _) = hit_test_bidi_line(
            zwnj_text,
            &zwnj_cell,
            0,
            zwnj_text.len(),
            20.0,
            true,
            probe_x,
        );
        assert!(
            b == 0 || b == zwnj_text.len(),
            "Coalesced base+ZWNJ must stay atomic at x={probe_x}, got byte_index={b}"
        );
    }
    let ctrl_text = "a\u{200F}";
    let ctrl_cell = [CachedRichGlyph {
        byte_end: ctrl_text.len() as u32,
        bidi_level: 0,
        ..zwnj_cell[0]
    }];
    for probe_x in [4.0_f32, 9.5, 10.5, 16.0] {
        let (b, _) = hit_test_bidi_line(
            ctrl_text,
            &ctrl_cell,
            0,
            ctrl_text.len(),
            20.0,
            false,
            probe_x,
        );
        assert!(
            b == 0 || b == ctrl_text.len(),
            "Coalesced base+RLM must stay atomic at x={probe_x}, got byte_index={b}"
        );
    }
    let persian_w = atlas
        .measure_text_ext(
            "می\u{200C}خواهم",
            make_ext_req(
                Some(200.0),
                true,
                false,
                None,
                &[],
                TEXT_DIRECTION_RTL,
                true,
                false,
            ),
        )
        .0;
    assert!(persian_w > 10.0, "Persian ZWNJ text must shape cleanly");

    // 4b. Digit followed by LRM under tnum must match plain tnum digit advance (LRM not swept into oe).
    let tnum_ext = NodeExt {
        flags: NODE_EXT_FLAG_TABULAR_NUMS,
        ..NodeExt::default()
    };
    let tnum_req = make_ext_req(
        Some(200.0),
        true,
        false,
        Some(&tnum_ext),
        &[],
        TEXT_DIRECTION_LTR,
        false,
        false,
    );
    let (w_tnum_plain, _) = atlas.measure_text_ext("1", tnum_req);
    let (w_tnum_lrm, _) = atlas.measure_text_ext("1\u{200E}", tnum_req);
    assert!(
        (w_tnum_plain - w_tnum_lrm).abs() < 0.05,
        "Tabular digit followed by LRM must retain tnum advance: plain={w_tnum_plain}, lrm={w_tnum_lrm}"
    );

    // 4c. RTL multiline soft-wrap with hanging break spaces keeps unclamped align_x_px so caret at
    // logical byte 0 stays anchored at visual right (box_w_px), matching rendered atlas_bidi.
    let rtl_wrap = "بالعربية   مرحبا";
    let (w_ar1, _) = atlas.measure_text_ext(
        "بالعربية",
        make_ext_req(
            Some(500.0),
            true,
            false,
            None,
            &[],
            TEXT_DIRECTION_RTL,
            true,
            false,
        ),
    );
    let rtl_tight = w_ar1 + 1.0; // word1 <= limit < word1 + 3 spaces!
    let rtl_c0 = atlas.measure_multiline_caret_bidi(
        rtl_wrap,
        0,
        rtl_tight,
        16.0,
        22.0,
        400,
        1.0,
        TEXT_DIRECTION_RTL,
    );
    let rtl_cend = atlas.measure_multiline_caret_bidi(
        rtl_wrap,
        rtl_wrap.len(),
        rtl_tight,
        16.0,
        22.0,
        400,
        1.0,
        TEXT_DIRECTION_RTL,
    );
    assert_eq!(rtl_cend.visual_line_index, 1);
    assert!(
        (rtl_c0.x - rtl_tight).abs() < 1.5,
        "RTL Line 1 caret at byte 0 must stay anchored at right edge {rtl_tight} (unclamped align_x_px), got {}",
        rtl_c0.x
    );

    // 5. Vocalized Arabic underline emits 1 continuous decoration quad (not split by GPOS marks).
    let vocalized = "مَرْحَبًا";
    let ul_ext = NodeExt {
        flags: NODE_EXT_FLAG_UNDERLINE,
        ..NodeExt::default()
    };
    let mut glyphs_out = Vec::new();
    let mut decos_out = Vec::new();
    let _ = atlas.shape_and_rasterize_ext(
        vocalized,
        make_ext_req(
            Some(200.0),
            true,
            false,
            Some(&ul_ext),
            &[],
            TEXT_DIRECTION_RTL,
            true,
            false,
        ),
        [0.0, 0.0],
        40.0,
        &mut glyphs_out,
        &mut decos_out,
    );
    assert_eq!(
        decos_out.len(),
        1,
        "Vocalized Arabic underline must stay 1 continuous quad across zero-advance GPOS marks, got {}",
        decos_out.len()
    );

    // 6. RichLayoutCache canonicalizes ambient_rtl for explicit TextDirection::Rtl (0 duplicate entries).
    let cache_text = "مرحبا بالعالم";
    let entries_before = atlas.rich_cache.entries.len();
    let _ = atlas.measure_text_ext(
        cache_text,
        make_ext_req(
            Some(200.0),
            true,
            false,
            None,
            &[],
            TEXT_DIRECTION_RTL,
            false,
            false,
        ),
    );
    let entries_after_first = atlas.rich_cache.entries.len();
    let _ = atlas.measure_text_ext(
        cache_text,
        make_ext_req(
            Some(200.0),
            true,
            false,
            None,
            &[],
            TEXT_DIRECTION_RTL,
            true,
            false,
        ),
    );
    assert_eq!(
        entries_after_first,
        atlas.rich_cache.entries.len(),
        "Explicit TextDirection::Rtl must share RichLayoutCache entry regardless of ambient_rtl (before={entries_before})"
    );

    // 7. Overlapping multi-byte spans landing mid-UTF-8 scalar must never panic!
    let bad_spans = [
        RichTextSpan {
            byte_start: 0,
            byte_length: 5, // mid-scalar in 2-byte Arabic UTF-8!
            ..RichTextSpan::default()
        },
        RichTextSpan {
            byte_start: 1, // overlapping + mid-scalar!
            byte_length: 6,
            ..RichTextSpan::default()
        },
    ];
    let (ov_w, _) = atlas.measure_text_ext(
        cache_text,
        make_ext_req(
            Some(200.0),
            true,
            false,
            None,
            &bad_spans,
            TEXT_DIRECTION_RTL,
            true,
            false,
        ),
    );
    assert!(ov_w > 0.0);
}

#[test]
fn layout_cache_invalidates_on_default_rtl_and_node_layout_ext_changes() {
    let mut ctx = RaviaContext::new();
    let node = ElementNode {
        kind: 0,
        interaction_flags: 0,
        event_slot_id: 0,
        first_child_index: crate::abi::NONE_INDEX,
        next_sibling_index: crate::abi::NONE_INDEX,
        child_count: 0,
        text_utf8_offset: 0,
        text_utf8_length: 0,
        component_id: 1,
        stable_key: 1,
        scroll_offset_x: 0.0,
        scroll_offset_y: 0.0,
        overlay_anchor_index: crate::abi::NONE_INDEX,
        style: unsafe { std::mem::zeroed::<Style>() },
    };
    let nodes = [node];
    let mut boxes = [LayoutBox::default()];
    let mut layout_exts = [NodeLayoutExt::default()];

    let mut pkt = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        node_count: 1,
        root_node_index: 0,
        logical_width: 400.0,
        logical_height: 200.0,
        dpi_scale: 1.0,
        node_layout_exts: layout_exts.as_ptr(),
        ..FramePacket::default()
    };

    let mut v1 = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid v1");
    assert!(!v1.is_default_rtl());
    assert_eq!(v1.node_layout_ext(0), Some(&NodeLayoutExt::default()));
    ctx.compute_layout(&mut v1).expect("solve 1");
    assert_eq!(ctx.layout_solve_count(), 1);

    // Identical frame hits cache.
    let mut v2 = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid v2");
    ctx.compute_layout(&mut v2).expect("cache hit");
    assert_eq!(ctx.layout_solve_count(), 1);

    // Inactive per-side widths (HAS_PER_SIDE_BORDERS == 0) must NOT trigger spurious relayout.
    layout_exts[0].border_top_px16 = 64;
    pkt.node_layout_exts = layout_exts.as_ptr();
    let mut v3 = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid v3");
    ctx.compute_layout(&mut v3).expect("canonical cache hit");
    assert_eq!(ctx.layout_solve_count(), 1);

    // Flipping FRAME_FLAG_DEFAULT_RTL invalidates LayoutCache.
    pkt.frame_flags = FRAME_FLAG_DEFAULT_RTL;
    let mut v4 = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid v4");
    assert!(v4.is_default_rtl());
    ctx.compute_layout(&mut v4).expect("solve 2 on rtl flip");
    assert_eq!(ctx.layout_solve_count(), 2);

    // Enabling HAS_PER_SIDE_BORDERS invalidates LayoutCache.
    layout_exts[0].flags = NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS;
    pkt.node_layout_exts = layout_exts.as_ptr();
    let mut v5 = unsafe { validate_frame_packet(&raw const pkt) }.expect("valid v5");
    ctx.compute_layout(&mut v5)
        .expect("solve 3 on per-side borders");
    assert_eq!(ctx.layout_solve_count(), 3);
}
