//! Bidirectional text shaping, visual line order, selection and hit testing.

use crate::atlas::GlyphAtlas;
use crate::atlas_bidi::{
    has_rtl_or_bidi_chars, is_bidi_control_char, resolve_paragraph_base_level,
};
use crate::atlas_bidi_query::hit_test_bidi_line;
use crate::atlas_fonts::{CachedRichGlyph, DecorationQuad, ExtTextRequest, PositionedGlyphExt};
use ravia_frame::abi::ColorToken;
use ravia_frame::abi_m4b::SelectionRect;
use ravia_frame::abi_m5a::{
    NodeExt, RichTextSpan, NODE_EXT_FLAG_TABULAR_NUMS, NODE_EXT_FLAG_TEXT_ALIGN_SHIFT,
    NODE_EXT_FLAG_TEXT_OVERFLOW_SHIFT, NODE_EXT_FLAG_UNDERLINE, TEXT_ALIGN_END,
    TEXT_OVERFLOW_ELLIPSIS, TEXT_OVERFLOW_FADE,
};
use ravia_frame::abi_m7a::{TEXT_DIRECTION_AUTO, TEXT_DIRECTION_LTR, TEXT_DIRECTION_RTL};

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

    // 6. RTL TextOverflow::Fade overflows left geometrically before rendering.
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
}

#[test]
#[allow(clippy::too_many_lines)]
fn selection_bidi_controls_wrap_and_decorations() {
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
