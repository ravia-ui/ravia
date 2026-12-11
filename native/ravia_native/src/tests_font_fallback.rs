//! Unit and headless GPU regression tests for Lane A Wave 1 (`A1` / `M7a.1`):
//! Lazy `0 B` dirty-RAM OS system-font fallback (`macOS` / `iOS` CoreText, `Android` NDK, `.ttc`
//! single-face loading, italic/bold order independence, bounded negative cache, and FFI opt-out).

use std::mem::{align_of, size_of};
use std::path::Path;
use std::ptr;

use cosmic_text::{CacheKeyFlags, Family, Style as FontStyle};

use crate::abi::{ColorToken, RaviaStatus};
use crate::abi_m5a::{NodeExt, NODE_EXT_FLAG_ITALIC};
use crate::atlas::{GlyphAtlas, PositionedGlyph, TextShapeRequest};
use crate::atlas_fonts::{DecorationQuad, ExtTextRequest, PositionedGlyphExt};
use crate::ffi_m5a::{ravia_font_get_fallback_stats, ravia_font_set_os_fallback_enabled};
use crate::layout::RaviaContext;
use crate::system_font_fallback::{
    is_ignorable_for_font_fallback, RaviaFontFallbackStats, MAX_NEGATIVE_CACHE_ENTRIES,
};
use crate::system_fonts::is_immutable_system_font_path;

fn default_shape_req() -> TextShapeRequest {
    TextShapeRequest {
        font_size: 16.0,
        line_height: 0.0,
        font_weight: 400,
        max_width_logical: 400.0,
        dpi_scale: 1.0,
        origin_px: [0.0, 0.0],
        no_wrap: true,
        ellipsis: false,
    }
}

fn default_ext_req(weight: u16, ext: Option<&NodeExt>) -> ExtTextRequest<'_> {
    ExtTextRequest {
        font_size: 16.0,
        line_height: 0.0,
        font_weight: weight,
        text_color: ColorToken {
            palette_index: 6,
            reserved: 0,
            literal_rgba8: 0,
        },
        no_wrap: true,
        ellipsis: false,
        ext,
        spans: &[],
        max_width_logical: Some(400.0),
        dpi_scale: 1.0,
        os_text_scale: 1.0,
        text_direction: 0,
        ambient_rtl: false,
        is_text_align_physical: false,
    }
}

#[test]
fn startup_ascii_only_performs_zero_os_fallback_queries() {
    let mut atlas = GlyphAtlas::new();
    let initial = atlas.font_fallback_stats();
    assert_eq!(initial.os_query_count, 0);
    assert_eq!(initial.loaded_face_count, 0);
    assert_eq!(initial.negative_cache_entries, 0);
    assert_eq!(initial.mapped_file_count, 0);
    assert_eq!(initial.enabled, 1);

    let (w, h) = atlas.measure_text("Hello, Ravia UI 12345!", 16.0, 0.0, 400, None);
    assert!(w > 0.0 && h > 0.0);

    let mut glyphs = Vec::new();
    atlas.shape_and_rasterize("Hello, Ravia UI 12345!", default_shape_req(), &mut glyphs);
    assert!(!glyphs.is_empty());

    let after = atlas.font_fallback_stats();
    assert_eq!(after.os_query_count, 0);
    assert_eq!(after.loaded_face_count, 0);
    assert_eq!(after.mapped_file_count, 0);
}

#[test]
fn ignorable_predicate_filters_controls_whitespace_joiners_bidi_and_vs() {
    assert!(is_ignorable_for_font_fallback('\0'));
    assert!(is_ignorable_for_font_fallback('\n'));
    assert!(is_ignorable_for_font_fallback(' '));
    assert!(is_ignorable_for_font_fallback('\u{00AD}'));
    assert!(is_ignorable_for_font_fallback('\u{200B}'));
    assert!(is_ignorable_for_font_fallback('\u{200C}'));
    assert!(is_ignorable_for_font_fallback('\u{200D}'));
    assert!(is_ignorable_for_font_fallback('\u{200E}'));
    assert!(is_ignorable_for_font_fallback('\u{200F}'));
    assert!(is_ignorable_for_font_fallback('\u{202E}'));
    assert!(is_ignorable_for_font_fallback('\u{2066}'));
    assert!(is_ignorable_for_font_fallback('\u{FE0F}'));
    assert!(is_ignorable_for_font_fallback('\u{FEFF}'));
    assert!(is_ignorable_for_font_fallback('\u{FDD0}'));
    assert!(is_ignorable_for_font_fallback('\u{FFFF}'));

    assert!(!is_ignorable_for_font_fallback('A'));
    assert!(!is_ignorable_for_font_fallback('日'));
    assert!(!is_ignorable_for_font_fallback('م'));
    assert!(!is_ignorable_for_font_fallback('ש'));
    assert!(!is_ignorable_for_font_fallback('न'));
    assert!(!is_ignorable_for_font_fallback('ส'));
}

#[test]
fn negative_cache_is_bounded_and_clears_deterministically_at_cap() {
    let mut atlas = GlyphAtlas::new();
    for offset in 0..u32::try_from(MAX_NEGATIVE_CACHE_ENTRIES + 5).unwrap_or(2053) {
        let cp = 0xE000 + offset;
        if let Some(ch) = char::from_u32(cp) {
            atlas.os_fallback.inject_negative_for_test(ch);
        }
    }
    let stats = atlas.font_fallback_stats();
    assert!(
        (stats.negative_cache_entries as usize) <= MAX_NEGATIVE_CACHE_ENTRIES,
        "negative cache exceeded cap: {}",
        stats.negative_cache_entries
    );
    assert_eq!(stats.negative_cache_entries, 5);
}

#[test]
fn immutable_system_font_path_guards_mutable_user_locations() {
    #[cfg(target_vendor = "apple")]
    {
        assert!(is_immutable_system_font_path(Path::new(
            "/System/Library/Fonts/SFNS.ttf"
        )));
        assert!(!is_immutable_system_font_path(Path::new(
            "/Library/Fonts/CustomUser.ttf"
        )));
        assert!(!is_immutable_system_font_path(Path::new(
            "/Users/someone/Library/Fonts/User.ttf"
        )));
    }
    #[cfg(not(target_vendor = "apple"))]
    {
        assert!(!is_immutable_system_font_path(Path::new(
            "/tmp/mutable-font.ttf"
        )));
    }
}

#[test]
fn ffi_fallback_stats_and_enable_toggle_validate_abi_and_null_pointers() {
    assert_eq!(size_of::<RaviaFontFallbackStats>(), 20);
    assert_eq!(align_of::<RaviaFontFallbackStats>(), 4);

    let mut ctx = RaviaContext::new();
    let mut stats = RaviaFontFallbackStats::default();

    // SAFETY: Testing null-pointer rejection on FFI entrypoints.
    unsafe {
        assert_eq!(
            ravia_font_get_fallback_stats(ptr::null(), &raw mut stats),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_font_get_fallback_stats(&raw const ctx, ptr::null_mut()),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_font_set_os_fallback_enabled(ptr::null_mut(), 0),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_font_get_fallback_stats(&raw const ctx, &raw mut stats),
            RaviaStatus::Ok
        );
        assert_eq!(stats.enabled, 1);
        assert_eq!(stats.os_query_count, 0);

        assert_eq!(
            ravia_font_set_os_fallback_enabled(&raw mut ctx, 0),
            RaviaStatus::Ok
        );
        assert_eq!(
            ravia_font_get_fallback_stats(&raw const ctx, &raw mut stats),
            RaviaStatus::Ok
        );
        assert_eq!(stats.enabled, 0);

        assert_eq!(
            ravia_font_set_os_fallback_enabled(&raw mut ctx, 1),
            RaviaStatus::Ok
        );
        assert_eq!(
            ravia_font_get_fallback_stats(&raw const ctx, &raw mut stats),
            RaviaStatus::Ok
        );
        assert_eq!(stats.enabled, 1);
    }
}

#[cfg(target_os = "macos")]
#[test]
fn global_scripts_render_zero_tofu_on_macos() {
    let mut atlas = GlyphAtlas::new();
    let samples = [
        ("Japanese", "こんにちは世界"),
        ("Simplified Chinese", "你好世界"),
        ("Traditional Chinese", "繁體中文"),
        ("Korean", "안녕하세요"),
        ("Arabic", "مرحبا بالعالم"),
        ("Hebrew", "שלום עולם"),
        ("Cyrillic", "Привет мир"),
        ("Devanagari", "नमस्ते दुनिया"),
        ("Thai", "สวัสดีชาวโลก"),
    ];

    let mut out = Vec::<PositionedGlyphExt>::new();
    let mut decs = Vec::<DecorationQuad>::new();
    for (label, text) in samples {
        out.clear();
        decs.clear();
        let req = default_ext_req(400, None);
        let _ = atlas.shape_and_rasterize_ext(text, req, [0.0, 0.0], 100.0, &mut out, &mut decs);
        assert!(
            !out.is_empty(),
            "{label} ('{text}') produced 0 rasterized glyphs"
        );
        // Verify zero `glyph_id == 0` entries in the cached rich layout.
        let entry = atlas.get_or_build_rich_layout(text, req);
        let l_start = entry.line_start as usize;
        let l_end = l_start + entry.line_len as usize;
        let mut shaped_count = 0_usize;
        for line in &atlas.rich_cache.lines[l_start..l_end] {
            let g_start = line.glyph_start as usize;
            let g_end = g_start + line.glyph_len as usize;
            for g in &atlas.rich_cache.glyphs[g_start..g_end] {
                shaped_count += 1;
                assert_ne!(
                    g.glyph_id, 0,
                    "{label} ('{text}') emitted tofu glyph_id == 0"
                );
            }
        }
        assert!(shaped_count > 0, "{label} emitted 0 shaped glyphs");
    }

    let stats = atlas.font_fallback_stats();
    assert!(stats.os_query_count > 0);
    assert!(stats.loaded_face_count > 0);
    assert!(stats.mapped_file_count > 0);

    // Second pass over all scripts must issue 0 additional OS queries.
    let queries_before = stats.os_query_count;
    for (_, text) in samples {
        out.clear();
        decs.clear();
        let _ = atlas.shape_and_rasterize_ext(
            text,
            default_ext_req(400, None),
            [0.0, 0.0],
            100.0,
            &mut out,
            &mut decs,
        );
    }
    assert_eq!(atlas.font_fallback_stats().os_query_count, queries_before);
}

#[cfg(target_os = "macos")]
#[test]
fn ttc_collection_loads_exact_single_face_and_shares_mmap() {
    let mut atlas = GlyphAtlas::new();
    let faces_before = atlas.font_system.db().len();
    let mut glyphs = Vec::<PositionedGlyph>::new();
    atlas.shape_and_rasterize("안녕하세요", default_shape_req(), &mut glyphs);
    assert!(!glyphs.is_empty());

    let faces_after = atlas.font_system.db().len();
    let added = faces_after - faces_before;
    assert_eq!(
        added, 1,
        "expected exact single face inserted from Korean .ttc, got {added} faces"
    );

    // Requesting italic Korean reuses the same mapped `.ttc` file (`mapped_file_count == 1`).
    let italic_ext = NodeExt {
        flags: NODE_EXT_FLAG_ITALIC,
        ..NodeExt::default()
    };
    let mut out = Vec::new();
    let mut decs = Vec::new();
    let _ = atlas.shape_and_rasterize_ext(
        "안녕하세요",
        default_ext_req(400, Some(&italic_ext)),
        [0.0, 0.0],
        100.0,
        &mut out,
        &mut decs,
    );
    assert!(!out.is_empty());
    assert_eq!(atlas.font_fallback_stats().mapped_file_count, 1);
}

#[cfg(target_os = "macos")]
#[test]
fn italic_and_bold_non_latin_fallback_are_order_independent_and_zero_tofu() {
    let italic_ext = NodeExt {
        flags: NODE_EXT_FLAG_ITALIC,
        ..NodeExt::default()
    };

    // Order 1: Regular -> Bold -> Italic
    let mut atlas_a = GlyphAtlas::new();
    let mut out_a = Vec::new();
    let mut decs = Vec::new();
    let _ = atlas_a.shape_and_rasterize_ext(
        "こんにちは مرحبا สวัสดี",
        default_ext_req(400, None),
        [0.0, 0.0],
        100.0,
        &mut out_a,
        &mut decs,
    );
    out_a.clear();
    let _ = atlas_a.shape_and_rasterize_ext(
        "こんにちは مرحبا สวัสดี",
        default_ext_req(700, None),
        [0.0, 0.0],
        100.0,
        &mut out_a,
        &mut decs,
    );
    let bold_count_a = out_a.len();
    assert!(bold_count_a > 0);

    // Order 2: Bold -> Regular
    let mut atlas_b = GlyphAtlas::new();
    let mut out_b = Vec::new();
    let _ = atlas_b.shape_and_rasterize_ext(
        "こんにちは مرحبا สวัสดี",
        default_ext_req(700, None),
        [0.0, 0.0],
        100.0,
        &mut out_b,
        &mut decs,
    );
    assert_eq!(out_b.len(), bold_count_a);
    for (g_a, g_b) in out_a.iter().zip(out_b.iter()) {
        assert_eq!(
            g_a.rect_px.map(f32::to_bits),
            g_b.rect_px.map(f32::to_bits),
            "Regular->Bold and Bold->Regular glyph rect_px diverged"
        );
    }

    // Italic non-Latin must produce zero tofu and set FAKE_ITALIC on upright-only fallback faces.
    let mut out_italic = Vec::new();
    let _ = atlas_a.shape_and_rasterize_ext(
        "こんにちは مرحبا สวัสดี",
        default_ext_req(400, Some(&italic_ext)),
        [0.0, 0.0],
        100.0,
        &mut out_italic,
        &mut decs,
    );
    assert!(!out_italic.is_empty());
    let entry = atlas_a.get_or_build_rich_layout(
        "こんにちは مرحبا สวัสดี",
        default_ext_req(400, Some(&italic_ext)),
    );
    let mut saw_fake_italic = false;
    let l_start = entry.line_start as usize;
    let l_end = l_start + entry.line_len as usize;
    for line in &atlas_a.rich_cache.lines[l_start..l_end] {
        let g_start = line.glyph_start as usize;
        let g_end = g_start + line.glyph_len as usize;
        for g in &atlas_a.rich_cache.glyphs[g_start..g_end] {
            assert_ne!(g.glyph_id, 0, "italic non-Latin emitted tofu");
            if g.flags.contains(CacheKeyFlags::FAKE_ITALIC) {
                saw_fake_italic = true;
            }
        }
    }
    assert!(
        saw_fake_italic,
        "expected FAKE_ITALIC on upright-only CJK/Arabic/Thai fallback faces"
    );
}

#[cfg(target_os = "macos")]
#[test]
fn bold_latin_stays_on_primary_sans_face_after_non_latin_fallback_loads() {
    let mut atlas_a = GlyphAtlas::new();
    let mut out = Vec::new();
    let mut decs = Vec::new();
    let _ = atlas_a.shape_and_rasterize_ext(
        "こんにちは مرحبا สวัสดี",
        default_ext_req(700, None),
        [0.0, 0.0],
        100.0,
        &mut out,
        &mut decs,
    );
    assert!(!out.is_empty());

    // Verify Bold Latin still uses primary sans face (never hijacked by fallback faces) and
    // matches a fresh zero-fallback GlyphAtlas bit-for-bit on `rect_px`.
    let mut fresh_latin = GlyphAtlas::new();
    let bold_latin_req = TextShapeRequest {
        font_weight: 700,
        ..default_shape_req()
    };
    let mut latin_glyphs = Vec::new();
    let mut fresh_glyphs = Vec::new();
    atlas_a.shape_and_rasterize("Bold Latin Check", bold_latin_req, &mut latin_glyphs);
    fresh_latin.shape_and_rasterize("Bold Latin Check", bold_latin_req, &mut fresh_glyphs);
    assert!(!latin_glyphs.is_empty());
    assert_eq!(latin_glyphs.len(), fresh_glyphs.len());
    for (g_a, g_fresh) in latin_glyphs.iter().zip(fresh_glyphs.iter()) {
        assert_eq!(
            g_a.rect_px.map(f32::to_bits),
            g_fresh.rect_px.map(f32::to_bits)
        );
    }
    let latin_entry =
        atlas_a.get_or_build_rich_layout("Bold Latin Check", default_ext_req(700, None));
    let fb_ids = atlas_a.os_fallback.loaded_face_ids_for_test();
    let l_start = latin_entry.line_start as usize;
    let l_end = l_start + latin_entry.line_len as usize;
    for line in &atlas_a.rich_cache.lines[l_start..l_end] {
        let g_start = line.glyph_start as usize;
        let g_end = g_start + line.glyph_len as usize;
        for g in &atlas_a.rich_cache.glyphs[g_start..g_end] {
            assert!(
                !fb_ids.contains(&g.font_id),
                "Bold Latin glyph was hijacked by a fallback face"
            );
        }
    }
}

#[cfg(target_os = "macos")]
#[test]
fn native_oblique_fallback_face_never_receives_fake_italic_double_shear() {
    let mut oblique_atlas = GlyphAtlas::new();
    let loaded_oblique = oblique_atlas.os_fallback.load_match_for_test(
        oblique_atlas.font_system.db_mut(),
        crate::system_font_fallback::OsFallbackMatch {
            path: std::path::PathBuf::from("/System/Library/Fonts/Helvetica.ttc"),
            post_script_name: Some("Helvetica-Oblique".to_string()),
            collection_index: None,
            preloaded_backing: None,
        },
        crate::system_font_fallback::MissingScalarRequest {
            ch: 'A',
            shaped_attrs_style: FontStyle::Italic,
        },
    );
    assert!(
        loaded_oblique,
        "expected Helvetica-Oblique to load on macOS"
    );
    let loaded_ids = oblique_atlas.os_fallback.loaded_face_ids_for_test();
    assert_eq!(loaded_ids.len(), 1);
    assert!(
        !oblique_atlas
            .os_fallback
            .is_native_normal_face(loaded_ids[0]),
        "native Oblique face must not receive FAKE_ITALIC double-shear"
    );
}

#[cfg(target_os = "macos")]
#[test]
fn unmapped_pua_and_ignorable_scalars_use_negative_cache_with_zero_requery() {
    let mut atlas = GlyphAtlas::new();
    let mut glyphs = Vec::new();

    // Ignorable joiners/variation selectors/BiDi marks must trigger 0 OS queries.
    atlas.shape_and_rasterize(
        "A\u{200C}\u{200D}\u{200E}\u{FE0F}B",
        default_shape_req(),
        &mut glyphs,
    );
    assert_eq!(atlas.font_fallback_stats().os_query_count, 0);

    // Unmapped PUA + unassigned scalar: CoreText returns `.LastResort`, which is rejected and
    // recorded in `negative_cache`.
    glyphs.clear();
    atlas.shape_and_rasterize("\u{E000}\u{0378}", default_shape_req(), &mut glyphs);
    let after_first = atlas.font_fallback_stats();
    assert_eq!(after_first.loaded_face_count, 0);
    assert!(after_first.negative_cache_entries >= 2);
    let queries_first = after_first.os_query_count;

    // Even after clearing shaping caches, repeated shaping issues 0 OS queries for cached negatives.
    atlas.invalidate_shaping_caches();
    glyphs.clear();
    atlas.shape_and_rasterize("\u{E000}\u{0378}", default_shape_req(), &mut glyphs);
    assert_eq!(atlas.font_fallback_stats().os_query_count, queries_first);

    // PUA prioritization & `hit_query_cap` cache-skip: 18 distinct PUA scalars followed by
    // Japanese must prioritize Japanese on Pass 1 (zero tofu) and skip caching the capped pass
    // so Pass 2 finishes querying the remaining PUA scalars.
    let mut cap_atlas = GlyphAtlas::new();
    let mut mixed = String::new();
    for cp in 0xE001_u32..=0xE012_u32 {
        if let Some(ch) = char::from_u32(cp) {
            mixed.push(ch);
        }
    }
    mixed.push_str("こんにちは");

    let entry1 = cap_atlas.get_or_build_rich_layout(&mixed, default_ext_req(400, None));
    let jp_start = mixed.find("こんにちは").expect("japanese suffix") as u32;
    let l1_start = entry1.line_start as usize;
    let l1_end = l1_start + entry1.line_len as usize;
    let mut jp_glyph_count = 0_usize;
    for line in &cap_atlas.rich_cache.lines[l1_start..l1_end] {
        let g_start = line.glyph_start as usize;
        let g_end = g_start + line.glyph_len as usize;
        for g in &cap_atlas.rich_cache.glyphs[g_start..g_end] {
            if g.byte_start >= jp_start {
                jp_glyph_count += 1;
                assert_ne!(
                    g.glyph_id, 0,
                    "Japanese suffix was starved behind 18 PUA scalars"
                );
            }
        }
    }
    assert!(jp_glyph_count >= 5);
    let queries_pass1 = cap_atlas.font_fallback_stats().os_query_count;
    assert_eq!(
        queries_pass1, 16,
        "expected Pass 1 to hit MAX_OS_QUERIES_PER_PASS (16)"
    );

    // Pass 2 must NOT hit a cached incomplete run: it must query the remaining 3 PUA scalars.
    let _ = cap_atlas.get_or_build_rich_layout(&mixed, default_ext_req(400, None));
    let queries_pass2 = cap_atlas.font_fallback_stats().os_query_count;
    assert!(
        queries_pass2 > queries_pass1,
        "expected Pass 2 to query remaining PUA scalars after hit_query_cap skipped caching ({queries_pass2} <= {queries_pass1})"
    );
}

#[cfg(target_os = "macos")]
#[test]
fn disable_os_fallback_purges_loaded_faces_and_avoids_poisoning_negative_cache() {
    let mut atlas = GlyphAtlas::new();
    let baseline_db_len = atlas.font_system.db().len();
    let mut out = Vec::new();
    let mut decs = Vec::new();

    // Load Japanese fallback face.
    let _ = atlas.shape_and_rasterize_ext(
        "こんにちは",
        default_ext_req(400, None),
        [0.0, 0.0],
        100.0,
        &mut out,
        &mut decs,
    );
    assert!(atlas.font_fallback_stats().loaded_face_count >= 1);
    assert!(atlas.font_system.db().len() > baseline_db_len);

    // Disabling must purge all loaded OS fallback faces from `fontdb` back to exact baseline.
    assert!(atlas.set_os_fallback_enabled(false));
    let disabled_stats = atlas.font_fallback_stats();
    assert_eq!(disabled_stats.enabled, 0);
    assert_eq!(disabled_stats.loaded_face_count, 0);
    assert_eq!(disabled_stats.mapped_file_count, 0);
    assert_eq!(atlas.font_system.db().len(), baseline_db_len);

    // Re-shaping previously loaded Japanese must revert to tofu (`glyph_id == 0`).
    let jp_disabled = atlas.get_or_build_rich_layout("こんにちは", default_ext_req(400, None));
    let jp_l_start = jp_disabled.line_start as usize;
    let jp_l_end = jp_l_start + jp_disabled.line_len as usize;
    let mut jp_tofu_count = 0_usize;
    for line in &atlas.rich_cache.lines[jp_l_start..jp_l_end] {
        let g_start = line.glyph_start as usize;
        let g_end = g_start + line.glyph_len as usize;
        for g in &atlas.rich_cache.glyphs[g_start..g_end] {
            if g.glyph_id == 0 {
                jp_tofu_count += 1;
            }
        }
    }
    assert!(
        jp_tofu_count >= 5,
        "expected purged Japanese face to revert to tofu glyphs, got {jp_tofu_count}"
    );

    // Shaping Korean while disabled must NOT query OS and must NOT poison `negative_cache`.
    let queries_disabled = disabled_stats.os_query_count;
    let neg_disabled = disabled_stats.negative_cache_entries;
    let entry_disabled = atlas.get_or_build_rich_layout("안녕하세요", default_ext_req(400, None));
    let l_start = entry_disabled.line_start as usize;
    let l_end = l_start + entry_disabled.line_len as usize;
    let mut saw_tofu_when_disabled = false;
    for line in &atlas.rich_cache.lines[l_start..l_end] {
        let g_start = line.glyph_start as usize;
        let g_end = g_start + line.glyph_len as usize;
        for g in &atlas.rich_cache.glyphs[g_start..g_end] {
            if g.glyph_id == 0 {
                saw_tofu_when_disabled = true;
            }
        }
    }
    assert!(
        saw_tofu_when_disabled,
        "expected tofu when OS fallback is disabled"
    );
    assert_eq!(atlas.font_fallback_stats().os_query_count, queries_disabled);
    assert_eq!(
        atlas.font_fallback_stats().negative_cache_entries,
        neg_disabled
    );

    // Re-enabling must immediately resolve Korean with zero tofu (not poisoned).
    assert!(atlas.set_os_fallback_enabled(true));
    let entry_reenabled = atlas.get_or_build_rich_layout("안녕하세요", default_ext_req(400, None));
    let l_start = entry_reenabled.line_start as usize;
    let l_end = l_start + entry_reenabled.line_len as usize;
    for line in &atlas.rich_cache.lines[l_start..l_end] {
        let g_start = line.glyph_start as usize;
        let g_end = g_start + line.glyph_len as usize;
        for g in &atlas.rich_cache.glyphs[g_start..g_end] {
            assert_ne!(g.glyph_id, 0, "Korean remained poisoned after re-enabling");
        }
    }
}

#[cfg(target_os = "macos")]
#[test]
fn caret_multiline_and_ellipsis_fallback_are_monotonic_and_cache_coherent() {
    let mut atlas = GlyphAtlas::new();
    let jp = "こんにちは世界";
    let mut prev_x = 0.0_f32;
    for (byte_idx, _) in jp.char_indices().skip(1) {
        let x = atlas.measure_caret_x(jp, byte_idx, 16.0, 0.0, 400, 1.0);
        assert!(
            x > prev_x,
            "caret X not strictly increasing at byte {byte_idx}: {x} <= {prev_x}"
        );
        prev_x = x;
    }
    let full_x = atlas.measure_caret_x(jp, jp.len(), 16.0, 0.0, 400, 1.0);
    assert!(full_x > prev_x);
    assert!(atlas.font_fallback_stats().loaded_face_count >= 1);

    // Multiline `<TextArea>` wrapping with Devanagari + Thai.
    let multi = "नमस्ते दुनिया\nสวัสดีชาวโลก";
    let m0 = atlas.measure_multiline_caret(multi, 0, 200.0, 16.0, 0.0, 400, 1.0);
    let m_end = atlas.measure_multiline_caret(multi, multi.len(), 200.0, 16.0, 0.0, 400, 1.0);
    assert!(m_end.visual_line_index >= 1);
    assert!(m_end.y > m0.y);
    assert!(m_end.x > 0.0);

    // Cold single-line ellipsis truncation on a FRESH `GlyphAtlas::new()` resolves Japanese
    // fallback before truncating and fits strictly within the 80 px width budget.
    let mut cold_ellipsis_atlas = GlyphAtlas::new();
    let mut ell_glyphs = Vec::new();
    cold_ellipsis_atlas.shape_and_rasterize(
        "こんにちは世界これは非常に長い日本語テキストです",
        TextShapeRequest {
            max_width_logical: 80.0,
            no_wrap: true,
            ellipsis: true,
            ..default_shape_req()
        },
        &mut ell_glyphs,
    );
    assert!(!ell_glyphs.is_empty());
    assert!(cold_ellipsis_atlas.font_fallback_stats().loaded_face_count >= 1);
    let max_right_px = ell_glyphs
        .iter()
        .map(|g| g.rect_px[0] + g.rect_px[2])
        .fold(0.0_f32, f32::max);
    assert!(
        max_right_px <= 82.0,
        "ellipsized Japanese glyphs overflowed 80 px box: max_right_px={max_right_px}"
    );
}

#[cfg(target_os = "macos")]
#[test]
fn basic_shaping_custom_font_missing_latin_extended_promotes_to_advanced() {
    let mut atlas = GlyphAtlas::new();
    let mut glyphs = Vec::new();
    // `RaviaFallback` only covers printable ASCII + middle dot, so Polish `Łódź` (< U+0250)
    // hits `Shaping::Basic` first, sees `glyph_id == 0`, and promotes to `Shaping::Advanced`
    // using already-loaded `SFNS.ttf` with 0 OS queries.
    atlas.shape_and_rasterize_with_family(
        "Łódź",
        Family::Name("RaviaFallback"),
        default_shape_req(),
        &mut glyphs,
    );
    assert!(glyphs.len() >= 4, "expected all 4 Polish glyphs rasterized");
    assert_eq!(
        atlas.font_fallback_stats().os_query_count,
        0,
        "already-loaded SFNS should satisfy Polish Latin Extended without OS queries"
    );
}

#[test]
fn synthetic_load_match_rejects_missing_file_and_unmapped_valid_font_without_leaking_mapped_files()
{
    let mut atlas = GlyphAtlas::new();
    let ok_missing = atlas.os_fallback.load_match_for_test(
        atlas.font_system.db_mut(),
        crate::system_font_fallback::OsFallbackMatch {
            path: std::path::PathBuf::from("/nonexistent/path/font.ttf"),
            post_script_name: None,
            collection_index: None,
            preloaded_backing: None,
        },
        crate::system_font_fallback::MissingScalarRequest {
            ch: '日',
            shaped_attrs_style: FontStyle::Normal,
        },
    );
    assert!(!ok_missing);
    assert_eq!(atlas.font_fallback_stats().mapped_file_count, 0);
    assert_eq!(atlas.font_fallback_stats().loaded_face_count, 0);

    // Valid font file (`RaviaFallback-Regular.ttf` / `SFNS.ttf`) that does NOT map `'日'` must be
    // rejected without leaking into `mapped_files` or incrementing `loaded_face_count`.
    #[cfg(target_os = "macos")]
    let rejected_match = crate::system_font_fallback::OsFallbackMatch {
        path: std::path::PathBuf::from("/System/Library/Fonts/SFNS.ttf"),
        post_script_name: None,
        collection_index: Some(0),
        preloaded_backing: None,
    };
    #[cfg(not(target_os = "macos"))]
    let rejected_match = {
        let bytes: std::sync::Arc<dyn AsRef<[u8]> + Sync + Send> =
            std::sync::Arc::new(include_bytes!("../assets/RaviaFallback-Regular.ttf").to_vec());
        crate::system_font_fallback::OsFallbackMatch {
            path: std::path::PathBuf::from("/virtual/RaviaFallback-Regular.ttf"),
            post_script_name: None,
            collection_index: Some(0),
            preloaded_backing: Some((
                cosmic_text::fontdb::Source::Binary(std::sync::Arc::clone(&bytes)),
                bytes,
            )),
        }
    };
    let ok_unmapped = atlas.os_fallback.load_match_for_test(
        atlas.font_system.db_mut(),
        rejected_match,
        crate::system_font_fallback::MissingScalarRequest {
            ch: '日',
            shaped_attrs_style: FontStyle::Normal,
        },
    );
    assert!(!ok_unmapped);
    assert_eq!(atlas.font_fallback_stats().mapped_file_count, 0);
    assert_eq!(atlas.font_fallback_stats().loaded_face_count, 0);
}
