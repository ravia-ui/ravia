//! Deterministic fixtures. The atlas has only the bundled font and never probes the OS.

use ravia_frame::{abi::ColorToken, abi_m4b::SelectionRect, ExtTextRequest};

use super::{
    GlyphAtlas, TextShapeRequest, FALLBACK_FONT_BYTES, MAX_MEASURE_ARENA_BYTES,
    MAX_MEASURE_CACHE_ENTRIES, MAX_SHAPED_ARENA_BYTES, MAX_SHAPED_CACHE_ENTRIES, MAX_SHAPED_GLYPHS,
};
use crate::atlas_fonts::CustomFont;

fn rich() -> ExtTextRequest<'static> {
    ExtTextRequest {
        font_size: 16.0,
        line_height: 24.0,
        font_weight: 400,
        text_color: ColorToken {
            palette_index: 0,
            reserved: 0,
            literal_rgba8: 0,
        },
        no_wrap: false,
        ellipsis: false,
        ext: None,
        spans: &[],
        max_width_logical: None,
        dpi_scale: 1.25,
        os_text_scale: 1.0,
        text_direction: 0,
        ambient_rtl: false,
        is_text_align_physical: false,
    }
}

fn plain() -> TextShapeRequest {
    TextShapeRequest {
        font_size: 16.0,
        line_height: 24.0,
        font_weight: 400,
        max_width_logical: 320.0,
        dpi_scale: 1.25,
        origin_px: [0.0, 0.0],
        no_wrap: true,
        ellipsis: false,
    }
}

#[test]
fn shaped_cache_reuses_positions_but_rasterizes_all_physical_bins() {
    let mut atlas = GlyphAtlas::embedded();
    let mut glyphs = Vec::new();
    for bin in 0..8 {
        let mut req = plain();
        req.origin_px = [bin as f32 * 0.25, 0.375];
        glyphs.clear();
        atlas.shape_and_rasterize("A", req, &mut glyphs);
        assert_eq!(glyphs.len(), 1);
        assert_eq!(atlas.shaped_cache.len(), 1);
        assert_eq!(atlas.uploads().len(), (bin + 1).min(4));
        assert!(atlas
            .uploads()
            .iter()
            .all(|u| u.data.iter().any(|b| *b > 0)));
    }
    let bins: Vec<_> = atlas
        .entries
        .keys()
        .map(|k| {
            assert_eq!(k.font_size_quarter_px, 80);
            assert_eq!(k.subpixel_bin_y, 0);
            k.subpixel_bin_x
        })
        .collect();
    assert_eq!(bins, [0, 1, 2, 3]);
    let mut req = plain();
    req.dpi_scale = 2.0;
    atlas.shape_and_rasterize("A", req, &mut glyphs);
    assert!(atlas.entries.keys().any(|k| k.font_size_quarter_px == 128));
    assert_eq!(atlas.uploads().len(), 5);
}

#[test]
fn min_content_wraps_at_words_and_preserves_no_wrap_rich_text() {
    let mut atlas = GlyphAtlas::embedded();
    let text = "A Longword";
    let full = atlas.measure_text(text, 16.0, 24.0, 400, None);
    let word = atlas.measure_text("Longword", 16.0, 24.0, 400, None);
    let min = atlas.measure_text_min_content(text, 16.0, 24.0, 400);
    assert_eq!(min, (word.0, 48.0));
    assert!(min.0 < full.0);
    assert_eq!(atlas.measure_text(text, 16.0, 24.0, 400, None), full);

    let mut req = rich();
    let full = atlas.measure_text_ext(text, req);
    let word = atlas.measure_text_ext("Longword", req);
    let min = atlas.measure_text_ext_min_content(text, req);
    assert_eq!(min, (word.0, 48.0));
    assert!(min.0 < full.0);
    req.no_wrap = true;
    assert_eq!(atlas.measure_text_ext_min_content(text, req), full);
}

#[test]
fn fallback_caret_hit_testing_and_selection_respect_utf8_boundaries() {
    let mut atlas = GlyphAtlas::embedded();
    let text = "A·B";
    assert_eq!(atlas.primary_family(), "RaviaFallback");
    for idx in [0, 1, 3, 4] {
        let x = atlas.measure_caret_x(text, idx, 16.0, 24.0, 400, 1.25);
        assert_eq!(atlas.hit_test_x(text, x, 16.0, 24.0, 400, 1.25), idx);
    }
    let before = atlas.measure_caret_x(text, 1, 16.0, 24.0, 400, 1.25);
    let inside = atlas.measure_caret_x(text, 2, 16.0, 24.0, 400, 1.25);
    assert!((before - inside).abs() < f32::EPSILON);
    let mut rects = [SelectionRect::default()];
    assert_eq!(
        atlas.measure_selection_ext(text, rich(), 1, 2, &mut rects),
        0
    );
    assert_eq!(
        atlas.measure_selection_ext(text, rich(), 3, 1, &mut rects),
        1
    );
    assert!(rects[0].x > 0.0 && rects[0].width > 0.0 && rects[0].height > 0.0);
    assert_eq!(atlas.font_fallback_stats().os_query_count, 0);
}

#[test]
fn borrowed_runs_follow_font_epochs_without_packing_sprites() {
    let mut atlas = GlyphAtlas::embedded();
    let text = "AB\nC";
    let run = atlas.glyph_run(text, rich());
    let generation = run.generation();
    assert!(!run.incomplete());
    assert_eq!(run.line_count(), 2);
    assert!(run.size().0 > 0.0 && run.first_baseline() > 0.0);
    let glyphs: Vec<_> = run.glyphs().collect();
    assert_eq!(glyphs.len(), 3);
    assert!(glyphs.iter().all(|g| g.glyph_id != 0));
    assert_eq!(glyphs[2].line, 1);
    assert!(glyphs[2].y > glyphs[0].y);
    assert!(atlas.uploads().is_empty());

    assert!(!atlas.register_font_memory(1, vec![1, 2, 3]));
    assert_eq!(atlas.glyph_run(text, rich()).generation(), generation);
    let bytes = FALLBACK_FONT_BYTES.to_vec();
    let original = bytes.as_ptr();
    let (alias, backing) = atlas
        .register_font(1, CustomFont::Memory(bytes))
        .expect("bundled font registration")
        .into_parts();
    assert_eq!(alias, 1);
    assert_eq!(backing.as_ref().as_ref().as_ptr(), original);
    assert!(atlas.rich_cache.entries.is_empty());
    let registered = atlas.glyph_run(text, rich()).generation();
    assert_ne!(generation, registered);
    assert!(atlas.clear_custom_fonts());
    assert_ne!(atlas.glyph_run(text, rich()).generation(), registered);
    assert_eq!(backing.as_ref().as_ref(), FALLBACK_FONT_BYTES);
}

#[test]
fn measurement_and_shape_cache_rollover_preserve_rebuilt_results() {
    let mut atlas = GlyphAtlas::embedded();
    let mut glyphs = Vec::new();
    let first = atlas.measure_text("0", 16.0, 24.0, 400, None);
    for id in 0..=MAX_MEASURE_CACHE_ENTRIES {
        let text = id.to_string();
        atlas.measure_text(&text, 16.0, 24.0, 400, None);
        if id <= MAX_SHAPED_CACHE_ENTRIES {
            glyphs.clear();
            atlas.shape_and_rasterize(&text, plain(), &mut glyphs);
            assert_eq!(glyphs.len(), text.len());
        }
    }
    assert_eq!(atlas.measure_cache.len(), 1);
    assert_eq!(atlas.shaped_cache.len(), 1);
    assert!(atlas.measure_text_arena.len() <= MAX_MEASURE_ARENA_BYTES);
    assert!(atlas.shaped_text_arena.len() <= MAX_SHAPED_ARENA_BYTES);
    assert!(atlas.shaped_glyphs_arena.len() <= MAX_SHAPED_GLYPHS);
    assert_eq!(atlas.measure_text("0", 16.0, 24.0, 400, None), first);
    glyphs.clear();
    atlas.shape_and_rasterize("0", plain(), &mut glyphs);
    assert_eq!(glyphs.len(), 1);
    assert_eq!(atlas.shaped_cache.len(), 2);
}
