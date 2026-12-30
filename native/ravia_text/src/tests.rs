use crate::atlas::{GlyphAtlas, TextShapeRequest};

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
