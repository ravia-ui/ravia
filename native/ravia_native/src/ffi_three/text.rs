//! Glyph runs and glyph tiles for 3D text, shaped and rasterized with the fonts of the UI's [`RaviaContext`].
//!
//! Nothing here writes to the UI glyph atlas. A run shares the UI's rich layout cache.

use std::sync::{Mutex, MutexGuard, PoisonError};

use cosmic_text::{CacheKey, CacheKeyFlags};
use ravia_three::sdf;

use super::{ffi_catch, RaviaStatus};
use crate::abi::ColorToken;
use crate::abi_m5a::NodeExt;
use crate::abi_m7a::TEXT_DIRECTION_AUTO;
use crate::atlas_fonts::ExtTextRequest;
use crate::layout::RaviaContext;

/// Size at which every glyph is shaped and rasterized.
pub(super) const FONT_PX: f32 = 64.0;
pub(super) const MAX_TEXT_BYTES: u32 = 4096;
pub(super) const MAX_GLYPHS: u32 = 1024;
const MAX_FACES: usize = 1024;
const MAX_SOURCES: usize = 64;
/// A larger scratch is given back after the tile that needed it.
const KEPT_SCRATCH_BYTES: usize = 64 * 1024;

/// [`RaviaThreeTextHeader::flags`]: the OS fallback query limit was reached, so another run may find more fonts.
pub const TEXT_INCOMPLETE: u32 = 1 << 0;
/// [`RaviaThreeTextHeader::flags`]: at least one glyph is missing from every font.
pub const TEXT_MISSING_GLYPHS: u32 = 1 << 1;

/// [`RaviaThreeTextTile::kind`]: nothing to draw (for example a space).
pub const TILE_BLANK: u32 = 0;
/// [`RaviaThreeTextTile::kind`]: one byte of distance per texel, 128 on the edge.
pub const TILE_DISTANCE: u32 = 1;
/// [`RaviaThreeTextTile::kind`]: RGBA8 with straight alpha.
pub const TILE_COLOR: u32 = 2;

/// Identifies a glyph image. Face numbers belong to the text source that returned them.
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq, Eq)]
pub struct RaviaThreeGlyphKey {
    /// Face number.
    pub face: u32,
    /// Glyph index in the face.
    pub glyph: u16,
    /// Font weight.
    pub weight: u16,
    /// `cosmic_text::CacheKeyFlags` bits.
    pub flags: u32,
}

/// A placed glyph. Positions are pixels at [`FONT_PX`], y downwards from the top of the text.
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq)]
pub struct RaviaThreeTextGlyph {
    /// The glyph image.
    pub key: RaviaThreeGlyphKey,
    /// Pen x, including the glyph's own offset.
    pub x: f32,
    /// Baseline y, including the glyph's own offset.
    pub y: f32,
    /// Line index.
    pub line: u32,
}

/// Result of [`ravia_three_text_run`].
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq)]
pub struct RaviaThreeTextHeader {
    /// Number of glyphs written.
    pub glyphs: u32,
    /// Number of lines.
    pub lines: u32,
    /// Width of the widest line in pixels.
    pub width: f32,
    /// Height of all lines in pixels.
    pub height: f32,
    /// Changes when a font is added or removed.
    pub generation: u64,
    /// [`TEXT_INCOMPLETE`] and [`TEXT_MISSING_GLYPHS`].
    pub flags: u32,
    /// Baseline of the first line, from the top.
    pub first_baseline: f32,
}

/// Result of [`ravia_three_text_tile`].
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq, Eq)]
pub struct RaviaThreeTextTile {
    /// Width in texels, border included.
    pub width: u32,
    /// Height in texels, border included.
    pub height: u32,
    /// Left side relative to the pen.
    pub left: i32,
    /// Top side above the baseline.
    pub top: i32,
    /// [`TILE_BLANK`], [`TILE_DISTANCE`] or [`TILE_COLOR`].
    pub kind: u32,
    /// Bytes written.
    pub bytes: u32,
    /// Always 0.
    pub reserved: u64,
}

const BLANK: RaviaThreeTextTile = RaviaThreeTextTile {
    width: 0,
    height: 0,
    left: 0,
    top: 0,
    kind: TILE_BLANK,
    bytes: 0,
    reserved: 0,
};

const _: () = assert!(size_of::<RaviaThreeTextGlyph>() == 24);
const _: () = assert!(size_of::<RaviaThreeTextHeader>() == 32);
const _: () = assert!(size_of::<RaviaThreeTextTile>() == 32);

#[derive(Default)]
struct TextSource {
    faces: Vec<cosmic_text::fontdb::ID>,
    scratch: sdf::Scratch,
}

/// Live sources by handle, and the last handle given out.
pub(super) struct Sources {
    live: Vec<(u64, TextSource)>,
    last: u64,
}

static SOURCES: Mutex<Sources> = Mutex::new(Sources {
    live: Vec::new(),
    last: 0,
});

/// A panic while shaping (a broken font) is caught at the export; it leaves the table usable for other canvases.
pub(super) fn sources() -> MutexGuard<'static, Sources> {
    SOURCES.lock().unwrap_or_else(PoisonError::into_inner)
}

impl Sources {
    fn get(&mut self, handle: u64) -> Result<&mut TextSource, RaviaStatus> {
        self.live
            .iter_mut()
            .find(|(id, _)| *id == handle)
            .map(|(_, source)| source)
            .ok_or(RaviaStatus::InvalidHandle)
    }
}

fn check<T>(ptr: *const T) -> Result<(), RaviaStatus> {
    if ptr.is_null() || !ptr.is_aligned() {
        return Err(RaviaStatus::NullPointer);
    }
    Ok(())
}

/// Creates a text source: the face numbers and buffers of one canvas.
///
/// # Safety
/// `handle` is an aligned, writable pointer.
#[no_mangle]
pub unsafe extern "C" fn ravia_three_text_create(handle: *mut u64) -> RaviaStatus {
    ffi_catch(|| {
        check(handle)?;
        // SAFETY: checked caller output.
        unsafe { handle.write(0) };
        let mut sources = sources();
        if sources.live.len() >= MAX_SOURCES {
            return Err(RaviaStatus::BudgetExceeded);
        }
        sources.last += 1;
        let id = sources.last;
        sources.live.push((id, TextSource::default()));
        drop(sources);
        // SAFETY: checked above.
        unsafe { handle.write(id) };
        Ok(())
    })
}

/// Releases a text source once.
#[no_mangle]
pub extern "C" fn ravia_three_text_release(handle: u64) -> RaviaStatus {
    ffi_catch(|| {
        let mut sources = sources();
        let index = sources
            .live
            .iter()
            .position(|(id, _)| *id == handle)
            .ok_or(RaviaStatus::InvalidHandle)?;
        sources.live.swap_remove(index);
        drop(sources);
        Ok(())
    })
}

/// Shapes `utf8` with the UI's fonts and writes the placed glyphs. On failure the header is zero.
///
/// # Safety
/// `ctx` is a live context used only by the calling thread. `utf8` holds `len` bytes, `glyphs` has room for
/// `capacity` records, `header` is writable. No pointer is kept.
#[no_mangle]
pub unsafe extern "C" fn ravia_three_text_run(
    handle: u64,
    ctx: *mut RaviaContext,
    utf8: *const u8,
    len: u32,
    family: u16,
    glyphs: *mut RaviaThreeTextGlyph,
    capacity: u32,
    header: *mut RaviaThreeTextHeader,
) -> RaviaStatus {
    ffi_catch(std::panic::AssertUnwindSafe(|| {
        check(header)?;
        // SAFETY: checked caller output.
        unsafe { header.write(RaviaThreeTextHeader::default()) };
        check(ctx)?;
        check(utf8)?;
        check(glyphs)?;
        if len > MAX_TEXT_BYTES || capacity > MAX_GLYPHS {
            return Err(RaviaStatus::InvalidArgument);
        }
        // SAFETY: the lengths are bounded and the caller owns both buffers for this call.
        let (text, out) = unsafe {
            (
                std::slice::from_raw_parts(utf8, len as usize),
                std::slice::from_raw_parts_mut(glyphs, capacity as usize),
            )
        };
        let text = std::str::from_utf8(text).map_err(|_| RaviaStatus::InvalidUtf8)?;
        // SAFETY: checked above; the caller guarantees that nothing else uses the context now.
        let ctx = unsafe { &mut *ctx };
        let mut sources = sources();
        let result = run(sources.get(handle)?, ctx, text, family, out)?;
        drop(sources);
        // SAFETY: checked above.
        unsafe { header.write(result) };
        Ok(())
    }))
}

/// The layout request of every run; `width` only aligns right-to-left lines.
pub(super) const fn request(ext: Option<&NodeExt>, width: Option<f32>) -> ExtTextRequest<'_> {
    ExtTextRequest {
        font_size: FONT_PX,
        line_height: 0.0,
        font_weight: 400,
        text_color: ColorToken {
            palette_index: 0,
            reserved: 0,
            literal_rgba8: 0,
        },
        no_wrap: true,
        ellipsis: false,
        ext,
        spans: &[],
        max_width_logical: width,
        dpi_scale: 1.0,
        os_text_scale: 1.0,
        text_direction: TEXT_DIRECTION_AUTO,
        ambient_rtl: false,
        is_text_align_physical: false,
    }
}

fn run(
    source: &mut TextSource,
    ctx: &mut RaviaContext,
    text: &str,
    family: u16,
    out: &mut [RaviaThreeTextGlyph],
) -> Result<RaviaThreeTextHeader, RaviaStatus> {
    let atlas = ctx.atlas_mut();
    atlas.ensure_emoji_font_loaded_if_needed(text);
    let ext = NodeExt {
        font_family_id: family,
        ..NodeExt::default()
    };
    let entry = atlas.get_or_build_rich_layout(text, request(Some(&ext), None));
    let first = entry.line_start as usize;
    let lines = &atlas.rich_cache.lines[first..first + entry.line_len as usize];
    let mut header = RaviaThreeTextHeader {
        lines: entry.line_len,
        width: entry.measured_w_px,
        height: entry.measured_h_px,
        generation: atlas.combined_font_epoch(),
        flags: if entry.incomplete { TEXT_INCOMPLETE } else { 0 },
        first_baseline: lines.first().map_or(0.0, |l| l.baseline_y_px),
        ..RaviaThreeTextHeader::default()
    };
    let mut written = 0;
    for (index, line) in lines.iter().enumerate() {
        // Without a box width the layout aligns every line to itself, so right-to-left lines are moved here.
        let shift = if line.para_is_rtl {
            entry.measured_w_px - line.line_w_px
        } else {
            0.0
        };
        let start = line.glyph_start as usize;
        for glyph in &atlas.rich_cache.glyphs[start..start + line.glyph_len as usize] {
            let slot = out.get_mut(written).ok_or(RaviaStatus::BudgetExceeded)?;
            let known = source.faces.iter().position(|id| *id == glyph.font_id);
            let face = match known {
                Some(face) => face,
                None if source.faces.len() < MAX_FACES => {
                    source.faces.push(glyph.font_id);
                    source.faces.len() - 1
                }
                // Not `BudgetExceeded`: that asks the caller for a larger glyph buffer.
                None => return Err(RaviaStatus::OutOfMemory),
            };
            if glyph.glyph_id == 0 {
                header.flags |= TEXT_MISSING_GLYPHS;
            }
            *slot = RaviaThreeTextGlyph {
                key: RaviaThreeGlyphKey {
                    face: face as u32,
                    glyph: glyph.glyph_id,
                    weight: glyph.font_weight,
                    flags: glyph.flags.bits(),
                },
                x: shift + glyph.x_px,
                y: line.baseline_y_px + glyph.y_px,
                line: index as u32,
            };
            written += 1;
        }
    }
    header.glyphs = written as u32;
    Ok(header)
}

/// Writes the image of one glyph. On failure the tile is zero.
///
/// # Safety
/// `ctx` is a live context used only by the calling thread, `key` is readable, `pixels` holds `capacity` bytes and
/// `tile` is writable. No pointer is kept.
#[no_mangle]
pub unsafe extern "C" fn ravia_three_text_tile(
    handle: u64,
    ctx: *mut RaviaContext,
    key: *const RaviaThreeGlyphKey,
    pixels: *mut u8,
    capacity: u32,
    tile: *mut RaviaThreeTextTile,
) -> RaviaStatus {
    ffi_catch(std::panic::AssertUnwindSafe(|| {
        check(tile)?;
        // SAFETY: checked caller output.
        unsafe { tile.write(RaviaThreeTextTile::default()) };
        check(ctx)?;
        check(key)?;
        check(pixels)?;
        if capacity as usize > sdf::PAGE_BYTES {
            return Err(RaviaStatus::InvalidArgument);
        }
        // SAFETY: the length is bounded and the caller owns the buffer; the context is not used elsewhere now.
        let (out, key, ctx) = unsafe {
            (
                std::slice::from_raw_parts_mut(pixels, capacity as usize),
                *key,
                &mut *ctx,
            )
        };
        let mut sources = sources();
        let result = draw(sources.get(handle)?, ctx, key, out)?;
        drop(sources);
        // SAFETY: checked above.
        unsafe { tile.write(result) };
        Ok(())
    }))
}

fn draw(
    source: &mut TextSource,
    ctx: &mut RaviaContext,
    key: RaviaThreeGlyphKey,
    out: &mut [u8],
) -> Result<RaviaThreeTextTile, RaviaStatus> {
    let font_id = *source
        .faces
        .get(key.face as usize)
        .ok_or(RaviaStatus::InvalidArgument)?;
    let flags = CacheKeyFlags::from_bits_truncate(key.flags);
    let (cache_key, ..) = CacheKey::new(font_id, key.glyph, FONT_PX, (0.0, 0.0), flags);
    let Some((image, premultiplied, straight)) = ctx
        .atlas_mut()
        .rasterize_glyph_classified(cache_key, key.weight)
    else {
        return Ok(BLANK);
    };
    let (w, h) = (image.placement.width, image.placement.height);
    if w == 0 || h == 0 {
        return Ok(BLANK);
    }
    let (kind, gutter, page, texel) = if premultiplied || straight {
        (TILE_COLOR, sdf::COLOR_GUTTER_PX, sdf::COLOR_PAGE_PX, 4)
    } else {
        (
            TILE_DISTANCE,
            sdf::DISTANCE_GUTTER_PX,
            sdf::DISTANCE_PAGE_PX,
            1,
        )
    };
    let (width, height) = sdf::tile_size(w, h, gutter, page).ok_or(RaviaStatus::ImageTooLarge)?;
    let written = if kind == TILE_COLOR {
        sdf::color_tile(&image.data, w, h, premultiplied, out)
    } else {
        sdf::distance_tile(&image.data, w, h, &mut source.scratch, out)
    };
    if source.scratch.capacity_bytes() > KEPT_SCRATCH_BYTES {
        source.scratch = sdf::Scratch::default();
    }
    written.ok_or(RaviaStatus::BudgetExceeded)?;
    Ok(RaviaThreeTextTile {
        width,
        height,
        left: image.placement.left - gutter.cast_signed(),
        top: image.placement.top + gutter.cast_signed(),
        kind,
        bytes: width * height * texel,
        reserved: 0,
    })
}
