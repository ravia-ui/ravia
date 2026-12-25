//! 3D text exports: runs against the UI layout, tiles, limits, and an untouched UI atlas.

use super::text::*;
use crate::abi::RaviaStatus;
use crate::layout::RaviaContext;
use ravia_three::sdf::PAGE_BYTES;

struct Rig {
    ctx: RaviaContext,
    handle: u64,
}

impl Rig {
    fn new() -> Self {
        let mut handle = 0;
        // SAFETY: valid output.
        let status = unsafe { ravia_three_text_create(&raw mut handle) };
        assert_eq!(status, RaviaStatus::Ok);
        Self {
            ctx: RaviaContext::new(),
            handle,
        }
    }

    fn run(
        &mut self,
        text: &str,
        capacity: usize,
    ) -> (RaviaStatus, RaviaThreeTextHeader, Vec<RaviaThreeTextGlyph>) {
        let mut glyphs = vec![RaviaThreeTextGlyph::default(); capacity.max(1)];
        let mut header = RaviaThreeTextHeader {
            glyphs: 9,
            ..Default::default()
        };
        // SAFETY: valid buffers of the given lengths.
        let status = unsafe {
            ravia_three_text_run(
                self.handle,
                &raw mut self.ctx,
                text.as_ptr(),
                text.len() as u32,
                0,
                glyphs.as_mut_ptr(),
                capacity as u32,
                &raw mut header,
            )
        };
        glyphs.truncate(header.glyphs as usize);
        (status, header, glyphs)
    }

    fn tile(&mut self, key: RaviaThreeGlyphKey) -> (RaviaStatus, RaviaThreeTextTile, Vec<u8>) {
        let mut pixels = vec![0; PAGE_BYTES];
        let mut tile = RaviaThreeTextTile::default();
        // SAFETY: valid buffers of the given lengths.
        let status = unsafe {
            ravia_three_text_tile(
                self.handle,
                &raw mut self.ctx,
                &raw const key,
                pixels.as_mut_ptr(),
                PAGE_BYTES as u32,
                &raw mut tile,
            )
        };
        pixels.truncate(tile.bytes as usize);
        (status, tile, pixels)
    }
}

impl Drop for Rig {
    fn drop(&mut self) {
        let _ = ravia_three_text_release(self.handle);
    }
}

/// The glyphs of the UI layout, with the box as wide as the text.
fn ui_layout(text: &str, width: f32) -> Vec<(u16, f32, f32)> {
    let mut ctx = RaviaContext::new();
    let atlas = ctx.atlas_mut();
    atlas.ensure_emoji_font_loaded_if_needed(text);
    let entry = atlas.get_or_build_rich_layout(text, request(None, Some(width)));
    let start = entry.line_start as usize;
    let mut out = Vec::new();
    for line in &atlas.rich_cache.lines[start..start + entry.line_len as usize] {
        let first = line.glyph_start as usize;
        for g in &atlas.rich_cache.glyphs[first..first + line.glyph_len as usize] {
            out.push((
                g.glyph_id,
                line.align_x_px + g.x_px,
                line.baseline_y_px + g.y_px,
            ));
        }
    }
    out
}

#[test]
fn run_places_glyphs_like_the_ui() {
    for text in [
        "Pump 42",
        "Pump שלום",
        "A much longer first line\nשלום",
        "e\u{301} 😀 مرحبا\nab",
    ] {
        let mut rig = Rig::new();
        let (status, header, glyphs) = rig.run(text, 256);
        assert_eq!(status, RaviaStatus::Ok, "{text}");
        let ui = ui_layout(text, header.width);
        assert_eq!(glyphs.len(), ui.len(), "{text}");
        for (glyph, (id, x, y)) in glyphs.iter().zip(ui) {
            assert_eq!(glyph.key.glyph, id, "{text}");
            assert!(
                (glyph.x - x).abs() < 0.01 && (glyph.y - y).abs() < 0.01,
                "{text}: {glyph:?} {x} {y}"
            );
        }
    }
}

#[test]
fn second_line_is_87_pixels_lower() {
    let mut rig = Rig::new();
    let (_, header, glyphs) = rig.run("a\na", 8);
    assert_eq!(header.lines, 2);
    assert!((glyphs[0].y - header.first_baseline).abs() < f32::EPSILON);
    let last = glyphs.last().unwrap();
    assert_eq!(last.line, 1);
    assert!((last.y - glyphs[0].y - 87.0).abs() < 0.01);
}

#[test]
fn tiles_have_an_edge_and_a_border() {
    let mut rig = Rig::new();
    let (.., glyphs) = rig.run("o ", 8);
    let (status, tile, pixels) = rig.tile(glyphs[0].key);
    assert_eq!((status, tile.kind), (RaviaStatus::Ok, TILE_DISTANCE));
    assert_eq!(pixels.len(), (tile.width * tile.height) as usize);
    assert!(pixels.iter().any(|&v| v > 140) && pixels.contains(&0));
    assert!(pixels[..tile.width as usize].iter().all(|&v| v == 0));
    assert!(tile.top > 0 && tile.left < 0);
    let (status, blank, pixels) = rig.tile(glyphs[1].key);
    assert_eq!(
        (status, blank, pixels.len()),
        (RaviaStatus::Ok, RaviaThreeTextTile::default(), 0)
    );
}

#[cfg(target_os = "macos")]
#[test]
fn emoji_is_a_colour_tile() {
    let mut rig = Rig::new();
    let (.., glyphs) = rig.run("😀", 8);
    let (status, tile, pixels) = rig.tile(glyphs[0].key);
    assert_eq!((status, tile.kind), (RaviaStatus::Ok, TILE_COLOR));
    assert!(tile.width > 40 && tile.width < 120, "{tile:?}");
    assert!(pixels
        .chunks_exact(4)
        .any(|p| p[3] == 255 && p[0] > 150 && p[2] < 100));
}

#[test]
fn ui_atlas_stays_untouched() {
    let mut rig = Rig::new();
    let state = |ctx: &RaviaContext| {
        let atlas = ctx.atlas();
        (
            (atlas.width(), atlas.height(), atlas.used_bytes()),
            (atlas.epoch(), atlas.color_epoch(), atlas.uploads().len()),
        )
    };
    let before = state(&rig.ctx);
    let mut tiles = 0;
    for (first, last) in [(' ', '~'), ('À', 'ʯ'), ('Α', 'ώ'), ('А', 'џ')] {
        let text: String = (first..=last).collect();
        for part in text.chars().collect::<Vec<_>>().chunks(200) {
            let (status, _, glyphs) = rig.run(&part.iter().collect::<String>(), 1024);
            assert_eq!(status, RaviaStatus::Ok);
            for glyph in &glyphs {
                assert_eq!(rig.tile(glyph.key).0, RaviaStatus::Ok);
                tiles += 1;
            }
        }
    }
    assert!(tiles >= 500, "{tiles}");
    assert_eq!(state(&rig.ctx), before);
}

#[test]
fn many_missing_characters_are_incomplete_and_marked() {
    let mut rig = Rig::new();
    // Private-use characters that no font has, more than one run looks up in the system fonts.
    let text: String = ('\u{e100}'..='\u{e128}').collect();
    let (status, header, _) = rig.run(&text, 64);
    assert_eq!(status, RaviaStatus::Ok);
    assert_ne!(header.flags & TEXT_MISSING_GLYPHS, 0);
    #[cfg(target_os = "macos")]
    assert_ne!(header.flags & TEXT_INCOMPLETE, 0);
    let mut flags = header.flags;
    for _ in 0..8 {
        flags = rig.run(&text, 64).1.flags;
    }
    assert_eq!(flags, TEXT_MISSING_GLYPHS);
}

#[test]
fn limits_and_invalid_input_leave_a_zero_header() {
    let mut rig = Rig::new();
    let (status, header, _) = rig.run("abc", 2);
    assert_eq!(
        (status, header),
        (RaviaStatus::BudgetExceeded, RaviaThreeTextHeader::default())
    );
    let (status, ..) = rig.run(&"a".repeat(4097), 8);
    assert_eq!(status, RaviaStatus::InvalidArgument);
    let (status, header, _) = rig.run("", 1);
    assert_eq!((status, header.glyphs), (RaviaStatus::Ok, 0));
    let (status, ..) = rig.tile(RaviaThreeGlyphKey {
        face: 99,
        ..Default::default()
    });
    assert_eq!(status, RaviaStatus::InvalidArgument);

    let mut header = RaviaThreeTextHeader::default();
    let mut tile = RaviaThreeTextTile::default();
    let mut glyph = RaviaThreeTextGlyph::default();
    let ctx = &raw mut rig.ctx;
    let null = std::ptr::null_mut::<u8>();
    // SAFETY: null pointers and oversized lengths are refused before anything is read.
    unsafe {
        let bad = [0xff_u8];
        let run = |ctx, text, len, glyphs, capacity, header| {
            ravia_three_text_run(rig.handle, ctx, text, len, 0, glyphs, capacity, header)
        };
        assert_eq!(
            run(ctx, bad.as_ptr(), 1, &raw mut glyph, 1, &raw mut header),
            RaviaStatus::InvalidUtf8
        );
        assert_eq!(
            run(ctx, std::ptr::null(), 0, &raw mut glyph, 1, &raw mut header),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            run(ctx, bad.as_ptr(), 0, null.cast(), 1, &raw mut header),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            run(
                null.cast(),
                bad.as_ptr(),
                0,
                &raw mut glyph,
                1,
                &raw mut header
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            run(ctx, bad.as_ptr(), 0, &raw mut glyph, 1, null.cast()),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            run(ctx, bad.as_ptr(), 0, &raw mut glyph, 1025, &raw mut header),
            RaviaStatus::InvalidArgument
        );
        assert_eq!(
            ravia_three_text_create(null.cast()),
            RaviaStatus::NullPointer
        );
        let key = RaviaThreeGlyphKey::default();
        let mut byte = 0_u8;
        let tile_of = |key, pixels, capacity, tile| {
            ravia_three_text_tile(rig.handle, ctx, key, pixels, capacity, tile)
        };
        assert_eq!(
            tile_of(std::ptr::null(), &raw mut byte, 1, &raw mut tile),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            tile_of(&raw const key, null.cast(), 1, &raw mut tile),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            tile_of(&raw const key, &raw mut byte, 1, null.cast()),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            tile_of(&raw const key, &raw mut byte, u32::MAX, &raw mut tile),
            RaviaStatus::InvalidArgument
        );
    }
}

#[test]
fn a_short_pixel_buffer_is_refused() {
    let mut rig = Rig::new();
    let (.., glyphs) = rig.run("o", 8);
    let mut pixels = [0_u8; 16];
    let mut tile = RaviaThreeTextTile {
        width: 3,
        ..Default::default()
    };
    // SAFETY: valid buffers of the given lengths.
    let status = unsafe {
        ravia_three_text_tile(
            rig.handle,
            &raw mut rig.ctx,
            &raw const glyphs[0].key,
            pixels.as_mut_ptr(),
            16,
            &raw mut tile,
        )
    };
    assert_eq!(
        (status, tile),
        (RaviaStatus::BudgetExceeded, RaviaThreeTextTile::default())
    );
}

#[test]
fn a_panic_in_one_call_does_not_end_text() {
    let _ = std::thread::spawn(|| {
        let _held = sources();
        panic!("while the table is locked");
    })
    .join();
    assert_eq!(Rig::new().run("a", 8).0, RaviaStatus::Ok);
}

#[test]
fn a_released_source_is_refused() {
    let mut rig = Rig::new();
    assert_eq!(ravia_three_text_release(rig.handle), RaviaStatus::Ok);
    assert_eq!(
        ravia_three_text_release(rig.handle),
        RaviaStatus::InvalidHandle
    );
    assert_eq!(rig.run("a", 8).0, RaviaStatus::InvalidHandle);
    assert_eq!(
        rig.tile(RaviaThreeGlyphKey::default()).0,
        RaviaStatus::InvalidHandle
    );
}
