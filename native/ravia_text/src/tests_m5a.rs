use crate::atlas::GlyphAtlas;
use crate::atlas::GlyphAtlasKey;
use crate::atlas_color::{is_potential_emoji, premultiply_rgba8_in_place, ColorGlyphAtlas};
use crate::atlas_fonts::{CustomFont, ExtTextRequest};
use ravia_frame::abi::{ColorToken, LITERAL_PALETTE_SENTINEL};
use ravia_frame::abi_m5a::NodeExt;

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
    let mut atlas = GlyphAtlas::new();
    let mut out_g = Vec::new();
    let mut out_d = Vec::new();
    let _ = atlas.shape_and_rasterize_ext(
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
    assert!(!atlas.color_atlas().is_allocated());
}

#[test]
fn g11_custom_font_retains_family_across_weights_and_styles() {
    const CUSTOM_ID: u16 = 77;
    let mut atlas = GlyphAtlas::new();
    let fallback_ttf = include_bytes!("../assets/RaviaFallback-Regular.ttf").to_vec();
    assert!(atlas.register_font_memory(CUSTOM_ID, fallback_ttf));
    let registered_ids: Vec<cosmic_text::fontdb::ID> =
        atlas.font_registry.face_ids(CUSTOM_ID).to_vec();
    assert!(
        !registered_ids.is_empty(),
        "expected registered fontdb::IDs for custom family"
    );

    let ext = NodeExt {
        font_family_id: CUSTOM_ID,
        ..NodeExt::default()
    };

    let expected_custom_name = atlas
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
        let entry = atlas.get_or_build_rich_layout("Preferences", req);
        let line = atlas.rich_cache.lines[entry.line_start as usize];
        let g_start = line.glyph_start as usize;
        let g_end = g_start + line.glyph_len as usize;
        assert!(g_end > g_start, "expected glyphs at weight {weight}");
        for g in &atlas.rich_cache.glyphs[g_start..g_end] {
            let face = atlas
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

    let mut atlas = GlyphAtlas::new();
    // SAFETY: This fixture uses an immutable OS-provided font on the system volume.
    let font = unsafe { CustomFont::map_file(georgia_reg) }.unwrap();
    assert!(atlas.register_font(SERIF_ID, font).is_some());
    // SAFETY: This fixture uses an immutable OS-provided font on the system volume.
    let font = unsafe { CustomFont::map_file(georgia_ita) }.unwrap();
    assert!(atlas.register_font(SERIF_ID, font).is_some());
    let serif_ids: Vec<cosmic_text::fontdb::ID> = atlas.font_registry.face_ids(SERIF_ID).to_vec();
    assert_eq!(serif_ids.len(), 2);

    let reg_face_id = serif_ids[0];
    let ita_face_id = serif_ids[1];
    for (italic, expected_id) in [(false, reg_face_id), (true, ita_face_id)] {
        for weight in [400_u16, 600, 700] {
            let serif_ext = NodeExt {
                font_family_id: SERIF_ID,
                flags: if italic {
                    ravia_frame::abi_m5a::NODE_EXT_FLAG_ITALIC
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
            let entry = atlas.get_or_build_rich_layout("2025", req);
            let line = atlas.rich_cache.lines[entry.line_start as usize];
            let g_start = line.glyph_start as usize;
            let g_end = g_start + line.glyph_len as usize;
            assert!(g_end > g_start);
            for g in &atlas.rich_cache.glyphs[g_start..g_end] {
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

    let mut atlas = GlyphAtlas::new();
    // SAFETY: This fixture uses an immutable OS-provided font on the system volume.
    let font = unsafe { CustomFont::map_file(ny_path) }.unwrap();
    assert!(atlas.register_font(VAR_ID, font).is_some());
    let expected_name = atlas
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
        let entry = atlas.get_or_build_rich_layout("Preferences 2025", req);
        let line = atlas.rich_cache.lines[entry.line_start as usize];
        let g_start = line.glyph_start as usize;
        let g_end = g_start + line.glyph_len as usize;
        assert!(g_end > g_start);
        for g in &atlas.rich_cache.glyphs[g_start..g_end] {
            let face = atlas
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
