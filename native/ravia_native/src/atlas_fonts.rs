//! Custom variable-font alias registry, extended/rich text request & output types, and bounded
//! layout cache structures shared by [`crate::atlas_rich`] and [`crate::atlas_rich_query`].

use std::collections::BTreeMap;
use std::sync::Arc;

use cosmic_text::{
    fontdb, CacheKey, CacheKeyFlags, Family, FontSystem, Shaping, Stretch, Style as FontStyle,
    SubpixelBin, Weight,
};

use crate::abi::ColorToken;
use crate::abi_m5a::{NodeExt, RichTextSpan, FONT_FAMILY_FORCE_SYSTEM};
use crate::atlas::GlyphAtlasKey;

/// Cached OpenType face metadata recorded at custom-font registration time so shaping can select
/// the exact `(family_name, style, weight, stretch)` without borrowing `fontdb::Database`.
#[derive(Clone, Debug)]
pub(crate) struct RegisteredFaceInfo {
    pub family_name: String,
    pub style: FontStyle,
    pub weight: Weight,
    pub stretch: Stretch,
}

/// Maps registered C# `FontFamilyId` (`1..=65534`) aliases to actual `fontdb` face family names
/// and tracks every loaded `fontdb::ID` so unloaded collectible-ALC fonts can be purged cleanly.
pub struct FontFamilyRegistry {
    families: BTreeMap<u16, String>,
    face_ids: BTreeMap<u16, Vec<fontdb::ID>>,
    face_infos: BTreeMap<u16, Vec<RegisteredFaceInfo>>,
    font_epoch: u64,
}

impl FontFamilyRegistry {
    /// Creates an empty font-family alias registry.
    #[must_use]
    pub const fn new() -> Self {
        Self {
            families: BTreeMap::new(),
            face_ids: BTreeMap::new(),
            face_infos: BTreeMap::new(),
            font_epoch: 0,
        }
    }

    /// Number of custom font families currently registered in this native context.
    #[must_use]
    pub fn len(&self) -> usize {
        self.families.len()
    }

    /// Returns `true` when no custom font families are registered.
    #[must_use]
    pub fn is_empty(&self) -> bool {
        self.families.is_empty()
    }

    /// Monotonic epoch incremented whenever a new font family is registered.
    #[must_use]
    pub const fn epoch(&self) -> u64 {
        self.font_epoch
    }

    /// Resolves `family_id` (`0` or unknown => `None` / default sans-serif) to its `fontdb` family name.
    #[must_use]
    pub fn resolve_name(&self, family_id: u16) -> Option<&str> {
        if family_id == 0 || family_id == FONT_FAMILY_FORCE_SYSTEM {
            return None;
        }
        self.families.get(&family_id).map(String::as_str)
    }

    /// Returns the registered `fontdb::ID`s associated with `family_id`.
    #[must_use]
    pub fn face_ids(&self, family_id: u16) -> &[fontdb::ID] {
        if family_id == 0 || family_id == FONT_FAMILY_FORCE_SYSTEM {
            return &[];
        }
        self.face_ids.get(&family_id).map_or(&[], Vec::as_slice)
    }

    /// Resolves the best-matching registered face metadata for `family_id`, `desired_style`, and
    /// `requested_weight`, preserving the exact OpenType family name, style, `OS/2` weight, and
    /// stretch so `cosmic-text` selects this custom face instead of falling back to system sans.
    #[must_use]
    pub(crate) fn resolve_best_face(
        &self,
        family_id: u16,
        desired_style: FontStyle,
        requested_weight: u16,
    ) -> Option<(&str, FontStyle, Weight, Stretch)> {
        if family_id == 0 || family_id == FONT_FAMILY_FORCE_SYSTEM {
            return None;
        }
        let faces = self.face_infos.get(&family_id)?;
        let mut best: Option<&RegisteredFaceInfo> = None;
        let mut best_score = (u8::MAX, u8::MAX, u16::MAX, u8::MAX);
        for info in faces {
            let style_rank = match (desired_style, info.style) {
                (d, s) if d == s => 0_u8,
                (FontStyle::Italic, FontStyle::Oblique) => 1_u8,
                (FontStyle::Italic, FontStyle::Normal) | (FontStyle::Normal, FontStyle::Italic) => {
                    2_u8
                }
                _ => 3_u8,
            };
            let stretch_rank = u8::from(info.stretch != Stretch::Normal);
            let weight_diff = info.weight.0.abs_diff(requested_weight);
            let tie_rank = u8::from(
                !((requested_weight >= 500 && info.weight.0 >= requested_weight)
                    || (requested_weight < 500 && info.weight.0 <= requested_weight)),
            );
            let score = (style_rank, stretch_rank, weight_diff, tie_rank);
            if best.is_none() || score < best_score {
                best = Some(info);
                best_score = score;
            }
        }
        best.map(|info| {
            (
                info.family_name.as_str(),
                info.style,
                info.weight,
                info.stretch,
            )
        })
    }

    /// Registers immutable in-memory TTF/OTF/TTC bytes under `family_id`, storing the actual
    /// `fontdb` family name discovered from the font's OpenType `name` table.
    pub fn register_memory(
        &mut self,
        font_system: &mut FontSystem,
        family_id: u16,
        bytes: Vec<u8>,
    ) -> bool {
        if family_id == 0 || family_id == FONT_FAMILY_FORCE_SYSTEM || bytes.is_empty() {
            return false;
        }
        let shared: Arc<dyn AsRef<[u8]> + Sync + Send> = Arc::new(bytes);
        let ids = font_system
            .db_mut()
            .load_font_source(fontdb::Source::Binary(Arc::clone(&shared)));
        let loaded = Self::record_loaded_ids(
            &mut self.families,
            &mut self.face_ids,
            &mut self.face_infos,
            &mut self.font_epoch,
            font_system,
            family_id,
            &ids,
        );
        if loaded {
            crate::svg_raster::register_svg_custom_font(family_id, shared);
        }
        loaded
    }

    /// Memory-maps a font file on disk (`0 B` dirty RAM) and registers it under `family_id`.
    pub fn register_file(
        &mut self,
        font_system: &mut FontSystem,
        family_id: u16,
        path: &std::path::Path,
    ) -> bool {
        if family_id == 0 || family_id == FONT_FAMILY_FORCE_SYSTEM {
            return false;
        }
        let Ok(file) = std::fs::File::open(path) else {
            return false;
        };
        // SAFETY: Caller provides a read-only font file path on disk.
        let Ok(mmap) = (unsafe { memmap2::Mmap::map(&file) }) else {
            return false;
        };
        let shared: Arc<dyn AsRef<[u8]> + Sync + Send> = Arc::new(mmap);
        let ids = font_system
            .db_mut()
            .load_font_source(fontdb::Source::SharedFile(
                path.to_path_buf(),
                Arc::clone(&shared),
            ));
        let loaded = Self::record_loaded_ids(
            &mut self.families,
            &mut self.face_ids,
            &mut self.face_infos,
            &mut self.font_epoch,
            font_system,
            family_id,
            &ids,
        );
        if loaded {
            crate::svg_raster::register_svg_custom_font(family_id, shared);
        }
        loaded
    }

    /// Removes all registered custom faces from `font_system` and rebuilds `FontSystem` over the
    /// surviving system/fallback `fontdb::Database` so cached `Arc<Font>` backing memory and `Mmap`
    /// handles are released immediately.
    pub fn clear_all(&mut self, font_system: &mut FontSystem) -> bool {
        if self.families.is_empty() && self.face_ids.is_empty() {
            return false;
        }
        let db = font_system.db_mut();
        for ids in self.face_ids.values() {
            for &id in ids {
                db.remove_face(id);
            }
        }
        self.families.clear();
        self.face_ids.clear();
        self.face_infos.clear();
        let surviving_db = std::mem::replace(font_system.db_mut(), fontdb::Database::new());
        *font_system = FontSystem::new_with_locale_and_db("en-US".to_string(), surviving_db);
        self.font_epoch = self.font_epoch.wrapping_add(1);
        true
    }

    fn record_loaded_ids(
        families: &mut BTreeMap<u16, String>,
        face_ids: &mut BTreeMap<u16, Vec<fontdb::ID>>,
        face_infos: &mut BTreeMap<u16, Vec<RegisteredFaceInfo>>,
        epoch: &mut u64,
        font_system: &mut FontSystem,
        family_id: u16,
        ids: &[fontdb::ID],
    ) -> bool {
        let mut found_name: Option<String> = None;
        let mut collected: Vec<RegisteredFaceInfo> = Vec::with_capacity(ids.len());
        for &id in ids {
            if let Some(face) = font_system.db().face(id) {
                if let Some((name, _)) = face.families.first() {
                    if found_name.is_none() {
                        found_name = Some(name.clone());
                    }
                    collected.push(RegisteredFaceInfo {
                        family_name: name.clone(),
                        style: face.style,
                        weight: face.weight,
                        stretch: face.stretch,
                    });
                }
            }
        }
        if let Some(name) = found_name {
            families.entry(family_id).or_insert(name);
            face_ids
                .entry(family_id)
                .or_default()
                .extend_from_slice(ids);
            face_infos.entry(family_id).or_default().extend(collected);
            *epoch = epoch.wrapping_add(1);
            return true;
        }
        let db = font_system.db_mut();
        for &id in ids {
            db.remove_face(id);
        }
        false
    }
}

impl Default for FontFamilyRegistry {
    fn default() -> Self {
        Self::new()
    }
}

/// Complete extended/rich text layout request shared across measure, paint, hit-test, and selection.
#[allow(clippy::struct_excessive_bools)]
#[derive(Copy, Clone, Debug)]
pub struct ExtTextRequest<'a> {
    /// Base logical font size in points.
    pub font_size: f32,
    /// Base logical line height (`<= 0` => auto `ceil(eff_size * 1.35)`).
    pub line_height: f32,
    /// Base CSS font weight (`100..=900`).
    pub font_weight: u16,
    /// Base foreground text color token.
    pub text_color: ColorToken,
    /// Disable wrapping (`Wrap::None`).
    pub no_wrap: bool,
    /// Single-line ellipsis truncation (`StyleFlags.TextEllipsis` or `NodeExt.TextOverflow::Ellipsis`).
    pub ellipsis: bool,
    /// Optional extended node descriptor (`None` => defaults).
    pub ext: Option<&'a NodeExt>,
    /// Optional contiguous [`RichTextSpan`] slice for `<RichText>` nodes.
    pub spans: &'a [RichTextSpan],
    /// Optional max logical wrap/clip width.
    pub max_width_logical: Option<f32>,
    /// Per-window DPI scale factor.
    pub dpi_scale: f32,
    /// Sanitized OS accessibility text scale multiplier (`[0.5, 4.0]`).
    pub os_text_scale: f32,
    /// Explicit node `TextDirection` (`0` Inherit, `1` Ltr, `2` Rtl, `3` Auto).
    pub text_direction: u8,
    /// Resolved ambient RTL direction inherited from ancestor containers / root frame.
    pub ambient_rtl: bool,
    /// `true` when `TextAlign::Start`/`End` represent physical Left/Right (`text-left`/`text-right`).
    pub is_text_align_physical: bool,
}

/// Positioned monochrome or full-color glyph emitted by extended/rich text shaping.
#[derive(Copy, Clone, Debug)]
pub struct PositionedGlyphExt {
    /// Physical `[x, y, width, height]` quad in viewport pixels.
    pub rect_px: [f32; 4],
    /// Normalized `[u0, v0, u1, v1]` coordinates inside either monochrome or color glyph atlas.
    pub uv: [f32; 4],
    /// Foreground color token (`alpha` modulates both monochrome and color emoji glyphs).
    pub color: ColorToken,
    /// `true` when packed in `color_glyph_atlas` (`Rgba8Unorm`), `false` for `glyph_atlas` (`R8Unorm`).
    pub is_color: bool,
}

/// Snapped underline or strikethrough decoration bar emitted in `BatchKind::Primary`.
#[derive(Copy, Clone, Debug)]
pub struct DecorationQuad {
    /// Physical `[x, y, width, height]` bar in viewport pixels.
    pub rect_px: [f32; 4],
    /// Decoration color token matching the underlying span/node color.
    pub color: ColorToken,
}

/// Overflow flags returned alongside shaped glyphs so `TextOverflow.Fade` activates only on overflow.
#[allow(clippy::struct_excessive_bools)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub struct ExtTextPaintOutcome {
    /// `true` when at least one visual line exceeded `max_width_logical`.
    pub overflowed_x: bool,
    /// `true` when at least one visual line geometrically overflowed past the left content edge.
    pub overflowed_left: bool,
    /// `true` when at least one visual line geometrically overflowed past the right content edge.
    pub overflowed_right: bool,
    /// `true` when total shaped content height exceeded `box_height_logical`.
    pub overflowed_y: bool,
}

/// Result of [`crate::atlas::GlyphAtlas::hit_test_ext`] for `<Text>` and `<RichText>` nodes.
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub struct ExtTextHitResult {
    /// Nearest valid UTF-8 char-boundary byte offset (`0..=text.len()`).
    pub byte_index: u32,
    /// Zero-based owning [`RichTextSpan`] index (`u32::MAX` when not over a span).
    pub span_index: u32,
    /// Interactive [`RichTextSpan::link_id`] (`0` when not over a clickable link).
    pub link_id: u16,
}

#[allow(clippy::struct_excessive_bools)]
#[derive(Copy, Clone, Debug, Eq, PartialEq, Ord, PartialOrd)]
pub(crate) struct RichLayoutCacheKey {
    pub text_hash: u64,
    pub spans_hash: u64,
    pub text_len: u32,
    pub span_count: u32,
    pub font_epoch: u64,
    pub font_size_px_bits: u32,
    pub line_height_px_bits: u32,
    pub max_w_px_bits: Option<u32>,
    pub font_weight: u16,
    pub font_family_id: u16,
    pub ext_layout_flags: u16,
    pub letter_spacing_px_bits: u32,
    pub no_wrap: bool,
    pub ellipsis: bool,
    pub min_content: bool,
    pub dpi_scale_bits: u32,
    pub os_text_scale_bits: u32,
    pub text_direction: u8,
    pub ambient_rtl: bool,
    pub is_text_align_physical: bool,
}

#[derive(Copy, Clone, Debug)]
pub(crate) struct CachedRichGlyph {
    pub font_id: fontdb::ID,
    pub glyph_id: u16,
    pub font_size_px: f32,
    pub font_weight: u16,
    pub flags: CacheKeyFlags,
    pub x_px: f32,
    pub pen_x_px: f32,
    pub y_px: f32,
    pub w_px: f32,
    pub byte_start: u32,
    pub byte_end: u32,
    pub span_index: u32,
    pub bidi_level: u8,
}

#[derive(Copy, Clone, Debug)]
pub(crate) struct CachedRichLine {
    pub align_x_px: f32,
    pub line_top_px: f32,
    pub baseline_y_px: f32,
    pub line_w_px: f32,
    pub line_h_px: f32,
    pub byte_start: u32,
    pub byte_end: u32,
    pub glyph_start: u32,
    pub glyph_len: u32,
    pub para_is_rtl: bool,
}

#[derive(Copy, Clone, Debug)]
#[allow(clippy::struct_excessive_bools)]
pub(crate) struct CachedRichEntry {
    pub text_start: u32,
    pub text_len: u32,
    pub line_start: u32,
    pub line_len: u32,
    pub measured_w_px: f32,
    pub measured_h_px: f32,
    pub overflowed_x: bool,
    pub overflowed_left: bool,
    pub overflowed_right: bool,
    /// The OS fallback query limit was reached; the entry is not cached.
    pub incomplete: bool,
}

#[derive(Copy, Clone, Debug)]
pub(crate) struct ResolvedSpanAttrs {
    pub span_index: u32,
    pub font_size_px: f32,
    pub font_weight: u16,
    pub font_family_id: u16,
    pub letter_spacing_px: f32,
    pub italic: bool,
    pub tabular_nums: bool,
}

#[derive(Copy, Clone, Debug)]
pub(crate) struct UnwrappedGlyph {
    pub font_id: fontdb::ID,
    pub glyph_id: u16,
    pub font_size_px: f32,
    pub font_weight: u16,
    pub flags: CacheKeyFlags,
    pub x_offset_px: f32,
    pub y_offset_px: f32,
    pub advance_px: f32,
    pub letter_spacing_px: f32,
    pub byte_start: u32,
    pub byte_end: u32,
    pub span_index: u32,
    pub is_whitespace: bool,
    pub baseline_rel_px: f32,
    pub bidi_level: u8,
}

/// Logical grapheme/shaping cluster referencing a contiguous slice in `RichLayoutCache::raw_scratch`.
#[derive(Copy, Clone, Debug)]
pub(crate) struct LogicalCluster {
    pub glyph_start: u32,
    pub glyph_len: u32,
    pub byte_start: u32,
    pub byte_end: u32,
    pub advance_px: f32,
    pub letter_spacing_px: f32,
    pub bidi_level: u8,
    pub is_whitespace: bool,
    pub is_ellipsis: bool,
}

/// Per-paragraph metadata recorded during UAX #9 run shaping before logical wrapping.
#[derive(Copy, Clone, Debug)]
pub(crate) struct ParagraphMeta {
    pub byte_start: u32,
    pub cluster_start: u32,
    pub cluster_end: u32,
    pub default_baseline: f32,
    pub para_level: u8,
}

/// Bounded zero-steady-state-allocation cache for extended & rich text layouts.
pub struct RichLayoutCache {
    pub(crate) entries: BTreeMap<RichLayoutCacheKey, CachedRichEntry>,
    pub(crate) text_arena: String,
    pub(crate) glyphs: Vec<CachedRichGlyph>,
    pub(crate) lines: Vec<CachedRichLine>,
    pub(crate) raw_scratch: Vec<UnwrappedGlyph>,
    pub(crate) span_iter_scratch: Vec<(usize, usize, ResolvedSpanAttrs)>,
    pub(crate) bidi_levels_scratch: Vec<unicode_bidi::Level>,
    pub(crate) logical_clusters_scratch: Vec<LogicalCluster>,
    pub(crate) visual_order_scratch: Vec<usize>,
    pub(crate) line_l2_levels_scratch: Vec<u8>,
    pub(crate) framed_run_scratch: String,
    pub(crate) framed_byte_to_orig_byte: Vec<u32>,
    pub(crate) para_meta_scratch: Vec<ParagraphMeta>,
}

impl RichLayoutCache {
    /// Creates an empty bounded rich-layout cache.
    #[must_use]
    pub fn new() -> Self {
        Self {
            entries: BTreeMap::new(),
            text_arena: String::with_capacity(4096),
            glyphs: Vec::with_capacity(1024),
            lines: Vec::with_capacity(128),
            raw_scratch: Vec::with_capacity(256),
            span_iter_scratch: Vec::with_capacity(32),
            bidi_levels_scratch: Vec::new(),
            logical_clusters_scratch: Vec::new(),
            visual_order_scratch: Vec::new(),
            line_l2_levels_scratch: Vec::new(),
            framed_run_scratch: String::new(),
            framed_byte_to_orig_byte: Vec::new(),
            para_meta_scratch: Vec::new(),
        }
    }

    /// Clears all cached layouts (invoked when a new custom font family is registered).
    pub fn clear(&mut self) {
        self.entries.clear();
        self.text_arena.clear();
        self.glyphs.clear();
        self.lines.clear();
    }
}

impl Default for RichLayoutCache {
    fn default() -> Self {
        Self::new()
    }
}

pub(crate) const fn fnv1a_64(bytes: &[u8]) -> u64 {
    let mut hash: u64 = 0xcbf2_9ce4_8422_2325;
    let mut i = 0;
    while i < bytes.len() {
        hash ^= bytes[i] as u64;
        hash = hash.wrapping_mul(0x0100_0000_01b3);
        i += 1;
    }
    hash
}

pub(crate) fn select_shaping(text: &str) -> Shaping {
    if text.chars().all(|c| (c as u32) < 0x0250) {
        Shaping::Basic
    } else {
        Shaping::Advanced
    }
}

pub(crate) fn clamp_char_boundary(text: &str, index: usize) -> usize {
    let mut idx = index.min(text.len());
    while idx > 0 && !text.is_char_boundary(idx) {
        idx -= 1;
    }
    idx
}

const fn subpixel_bin_to_u8(bin: SubpixelBin) -> u8 {
    match bin {
        SubpixelBin::Zero => 0,
        SubpixelBin::One => 1,
        SubpixelBin::Two => 2,
        SubpixelBin::Three => 3,
    }
}

pub(crate) fn build_atlas_key(
    cache_key: CacheKey,
    clamped_weight: u16,
    font_size: f32,
) -> GlyphAtlasKey {
    GlyphAtlasKey {
        font_id: cache_key.font_id,
        glyph_id: cache_key.glyph_id,
        font_weight: clamped_weight,
        font_size_quarter_px: (font_size * 4.0).round() as u32,
        flags_bits: cache_key.flags.bits(),
        subpixel_bin_x: subpixel_bin_to_u8(cache_key.x_bin),
        subpixel_bin_y: subpixel_bin_to_u8(cache_key.y_bin),
    }
}

pub(crate) const fn family_cache_hash(family: Family<'_>) -> u64 {
    match family {
        Family::SansSerif => 1,
        Family::Serif => 2,
        Family::Cursive => 3,
        Family::Fantasy => 4,
        Family::Monospace => 5,
        Family::Name(name) => fnv1a_64(name.as_bytes()) ^ 0x9e37_79b9_7f4a_7c15,
    }
}
