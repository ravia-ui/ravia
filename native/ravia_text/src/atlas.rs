//! Zero-dirty-RAM `mmap` system font loader, Apache-2.0 fallback font registration,
//! and 4-subpixel-bin `R8Unorm` glyph shelf atlas (`etagere` + `cosmic-text`).

use std::collections::BTreeMap;
use std::sync::Arc;

use cosmic_text::{
    fontdb, Attrs, Buffer, CacheKey, CacheKeyFlags, Family, FontSystem, Metrics, Shaping,
    Style as FontStyle, SwashContent, SwashImage, Weight, Wrap,
};
use etagere::{size2, AtlasAllocator};
use swash::scale::{Render, ScaleContext, Source, StrikeWith};
use swash::zeno::{Angle, Format, Transform, Vector};

pub(crate) use crate::atlas_fonts::{
    build_atlas_key, clamp_char_boundary, family_cache_hash, fnv1a_64, select_shaping,
};
use crate::atlas_fonts::{CustomFont, RegisteredFont};

/// Initial width and height in physical pixels for a matching renderer texture.
pub const INITIAL_ATLAS_DIM: u32 = 512;
const MAX_ATLAS_DIM: u32 = 2048;
pub(crate) const GLYPH_PADDING_PX: i32 = 1;
const MAX_MEASURE_CACHE_ENTRIES: usize = 2048;
const MAX_MEASURE_ARENA_BYTES: usize = 65_536;
const MAX_SHAPED_CACHE_ENTRIES: usize = 512;
const MAX_SHAPED_ARENA_BYTES: usize = 65_536;
const MAX_SHAPED_GLYPHS: usize = 16_384;

/// Deterministic Apache-2.0 fallback TrueType font covering printable ASCII + `U+00B7` (`·`).
const FALLBACK_FONT_BYTES: &[u8] = include_bytes!("../assets/RaviaFallback-Regular.ttf");

/// Deterministic key for a rasterized glyph including variable-font `wght` and subpixel phase.
#[derive(Copy, Clone, Debug, Eq, PartialEq, Ord, PartialOrd)]
pub struct GlyphAtlasKey {
    /// `fontdb` face identifier.
    pub font_id: fontdb::ID,
    /// Font-internal glyph index.
    pub glyph_id: u16,
    /// CSS / OpenType `wght` font weight (`100..=900`).
    pub font_weight: u16,
    /// Quantized physical pixel font size (`quarter-px` integer).
    pub font_size_quarter_px: u32,
    /// Raw `cosmic_text::CacheKeyFlags` bits (`FAKE_ITALIC`, `DISABLE_HINTING`, etc.).
    pub flags_bits: u32,
    /// Horizontal subpixel phase bin (`0` = 0.0, `1` = 0.25, `2` = 0.5, `3` = 0.75).
    pub subpixel_bin_x: u8,
    /// Vertical subpixel phase bin (`0` = 0.0, `1` = 0.25, `2` = 0.5, `3` = 0.75).
    pub subpixel_bin_y: u8,
}

/// Allocation-free lookup key for bounded text measurement caching during multi-pass Flexbox layout.
#[derive(Copy, Clone, Debug, Eq, PartialEq, Ord, PartialOrd)]
struct MeasureCacheKey {
    text_hash: u64,
    text_len: u32,
    font_size_bits: u32,
    line_height_bits: u32,
    font_weight: u16,
    max_width_bits: Option<u32>,
    min_content: bool,
}

/// Cached text measurement referencing its verified text slice in `measure_text_arena`.
#[derive(Copy, Clone, Debug)]
struct MeasureCacheEntry {
    text_start: u32,
    text_len: u32,
    size: (f32, f32),
}

#[derive(Copy, Clone, Debug, Eq, PartialEq, Ord, PartialOrd)]
struct ShapedCacheKey {
    text_hash: u64,
    family_hash: u64,
    text_len: u32,
    font_size_px_bits: u32,
    line_height_px_bits: u32,
    max_w_px_bits: Option<u32>,
    font_weight: u16,
    no_wrap: bool,
    ellipsis: bool,
}

#[derive(Copy, Clone, Debug)]
struct CachedShapedGlyph {
    font_id: fontdb::ID,
    glyph_id: u16,
    font_size: f32,
    flags: CacheKeyFlags,
    x: f32,
    y: f32,
    line_y: f32,
}

#[derive(Copy, Clone, Debug)]
struct ShapedCacheEntry {
    text_start: u32,
    text_len: u32,
    glyph_start: u32,
    glyph_len: u32,
}

/// Packed sprite record inside the `R8Unorm` glyph atlas texture.
#[derive(Copy, Clone, Debug)]
pub struct GlyphSprite {
    /// Normalized `[u0, v0, u1, v1]` texture coordinates.
    pub uv: [f32; 4],
    /// Left bearing offset in physical pixels from glyph origin.
    pub placement_left: i32,
    /// Top bearing offset in physical pixels above baseline.
    pub placement_top: i32,
    /// Rasterized bitmap width in physical pixels.
    pub width: u32,
    /// Rasterized bitmap height in physical pixels.
    pub height: u32,
}

/// Retained current-epoch sub-rectangle upload for GPU `R8Unorm` glyph atlas synchronization.
#[derive(Clone, Debug)]
pub struct PendingGlyphUpload {
    /// Destination X pixel coordinate in the atlas texture.
    pub dst_x: u32,
    /// Destination Y pixel coordinate in the atlas texture.
    pub dst_y: u32,
    /// Bitmap width in pixels.
    pub width: u32,
    /// Bitmap height in pixels.
    pub height: u32,
    /// Packed `R8Unorm` coverage bytes (`width * height`).
    pub data: Vec<u8>,
}

/// Input parameters for shaping and rasterizing a text leaf node into the glyph atlas.
#[derive(Copy, Clone, Debug)]
pub struct TextShapeRequest {
    /// Logical font size in points.
    pub font_size: f32,
    /// Logical line height (`<= 0` = auto).
    pub line_height: f32,
    /// CSS font weight (`100..=900`).
    pub font_weight: u16,
    /// Logical max line width for wrapping.
    pub max_width_logical: f32,
    /// Per-window DPI scale factor.
    pub dpi_scale: f32,
    /// Physical `[x, y]` origin in viewport pixels.
    pub origin_px: [f32; 2],
    /// When `true`, disables line wrapping (`Wrap::None`, single-line `<TextInput>` / `whitespace-nowrap`).
    pub no_wrap: bool,
    /// When `true` alongside `no_wrap`, truncates overflowing text with an ellipsis (`…`).
    pub ellipsis: bool,
}

/// Shaped and rasterized glyph ready for GPU instance emission.
#[derive(Copy, Clone, Debug)]
pub struct PositionedGlyph {
    /// Physical `[x, y, width, height]` quad in viewport pixels.
    pub rect_px: [f32; 4],
    /// Normalized atlas `[u0, v0, u1, v1]` coordinates.
    pub uv: [f32; 4],
    /// `true` when packed in `color_glyph_atlas` (`Rgba8Unorm`), `false` for `glyph_atlas` (`R8Unorm`).
    pub is_color: bool,
}

/// Owns `cosmic-text` shaping state and bounded monochrome (`R8Unorm`) + lazy color (`Rgba8Unorm`) glyph atlases.
pub struct GlyphAtlas {
    pub(crate) font_system: FontSystem,
    scale_context: ScaleContext,
    pub(crate) scratch_buffer: Buffer,
    pub(crate) ellipsis_scratch: String,
    shaped_scratch: Vec<(CacheKey, GlyphAtlasKey, i32, i32)>,
    measure_text_arena: String,
    measure_cache: BTreeMap<MeasureCacheKey, MeasureCacheEntry>,
    shaped_text_arena: String,
    shaped_glyphs_arena: Vec<CachedShapedGlyph>,
    shaped_cache: BTreeMap<ShapedCacheKey, ShapedCacheEntry>,
    pub(crate) caret_cache: crate::atlas_caret::SingleLineCaretCache,
    pub(crate) multiline_cache: crate::atlas_multiline::MultilineTextCache,
    pub(crate) icon_cache: crate::icon_atlas::IconAtlasCache,
    pub(crate) font_registry: crate::atlas_rich::FontFamilyRegistry,
    pub(crate) color_atlas: crate::atlas_color::ColorGlyphAtlas,
    pub(crate) rich_cache: crate::atlas_rich::RichLayoutCache,
    pub(crate) rich_emit_scratch: Vec<(
        CacheKey,
        GlyphAtlasKey,
        i32,
        i32,
        ravia_frame::abi::ColorToken,
    )>,
    pub(crate) os_fallback: crate::system_font_fallback::OsFontFallbackCache,
    pub(crate) emoji_font_attempted: bool,
    pub(crate) allocator: AtlasAllocator,
    pub(crate) width: u32,
    pub(crate) height: u32,
    entries: BTreeMap<GlyphAtlasKey, GlyphSprite>,
    pub(crate) uploads: Vec<PendingGlyphUpload>,
    epoch: u64,
    pub(crate) used_bytes: u32,
    primary_family: String,
}

impl GlyphAtlas {
    /// Initializes the glyph atlas, memory-mapping OS system fonts when available (`0 B` dirty
    /// `phys_footprint` via `Source::SharedFile` + `memmap2`) and registering the embedded
    /// Apache-2.0 fallback font.
    #[must_use]
    pub fn new() -> Self {
        let mut db = fontdb::Database::new();
        let primary_family = crate::system_fonts::load_primary_system_font(&mut db);

        Self::with_fonts(db, primary_family)
    }

    /// Builds a fixture with no OS font discovery, including lazy fallback and emoji.
    #[cfg(test)]
    pub(crate) fn embedded() -> Self {
        let mut atlas = Self::with_fonts(fontdb::Database::new(), None);
        atlas.set_os_fallback_enabled(false);
        atlas.emoji_font_attempted = true;
        atlas
    }

    fn with_fonts(mut db: fontdb::Database, primary_family: Option<String>) -> Self {
        // Always load the deterministic Apache-2.0 fallback font so stripped CI environments
        // render crisp ASCII + middle dot glyphs without external font files.
        db.load_font_source(fontdb::Source::Binary(Arc::new(FALLBACK_FONT_BYTES)));

        let chosen_family = primary_family.unwrap_or_else(|| "RaviaFallback".to_string());
        db.set_sans_serif_family(chosen_family.clone());

        let mut font_system = FontSystem::new_with_locale_and_db("en-US".to_string(), db);
        let scratch_buffer = Buffer::new(&mut font_system, Metrics::new(14.0, 20.0));
        let scale_context = ScaleContext::new();
        let allocator = AtlasAllocator::new(size2(
            INITIAL_ATLAS_DIM.cast_signed(),
            INITIAL_ATLAS_DIM.cast_signed(),
        ));

        Self {
            font_system,
            scale_context,
            scratch_buffer,
            ellipsis_scratch: String::with_capacity(128),
            shaped_scratch: Vec::with_capacity(128),
            measure_text_arena: String::with_capacity(4096),
            measure_cache: BTreeMap::new(),
            shaped_text_arena: String::with_capacity(4096),
            shaped_glyphs_arena: Vec::with_capacity(1024),
            shaped_cache: BTreeMap::new(),
            caret_cache: crate::atlas_caret::SingleLineCaretCache::new(),
            multiline_cache: crate::atlas_multiline::MultilineTextCache::new(),
            icon_cache: crate::icon_atlas::IconAtlasCache::new(),
            font_registry: crate::atlas_rich::FontFamilyRegistry::new(),
            color_atlas: crate::atlas_color::ColorGlyphAtlas::new(),
            rich_cache: crate::atlas_rich::RichLayoutCache::new(),
            rich_emit_scratch: Vec::with_capacity(128),
            os_fallback: crate::system_font_fallback::OsFontFallbackCache::new(),
            emoji_font_attempted: false,
            allocator,
            width: INITIAL_ATLAS_DIM,
            height: INITIAL_ATLAS_DIM,
            entries: BTreeMap::new(),
            uploads: Vec::with_capacity(64),
            epoch: 0,
            used_bytes: 0,
            primary_family: chosen_family,
        }
    }

    /// Returns the active sans-serif family name resolved at initialization.
    #[must_use]
    pub fn primary_family(&self) -> &str {
        &self.primary_family
    }

    /// Atlas texture width in physical pixels.
    #[must_use]
    pub const fn width(&self) -> u32 {
        self.width
    }

    /// Atlas texture height in physical pixels.
    #[must_use]
    pub const fn height(&self) -> u32 {
        self.height
    }

    /// Monotonic atlas epoch incremented on every [`Self::grow_or_reset`] call.
    #[must_use]
    pub const fn epoch(&self) -> u64 {
        self.epoch
    }

    /// Retained current-epoch glyph uploads so multiple renderers sharing one context stay synced.
    #[must_use]
    pub fn uploads(&self) -> &[PendingGlyphUpload] {
        &self.uploads
    }

    /// Approximate byte footprint of packed glyph bitmaps.
    #[must_use]
    pub const fn used_bytes(&self) -> u32 {
        self.used_bytes
            .saturating_add(self.color_atlas.used_bytes())
    }

    /// Immutable access to the lazy premultiplied `Rgba8Unorm` color-emoji shelf atlas.
    #[must_use]
    pub const fn color_atlas(&self) -> &crate::atlas_color::ColorGlyphAtlas {
        &self.color_atlas
    }

    /// Injects synthetic color sprites in renderer regression tests.
    #[cfg(feature = "test-support")]
    pub const fn color_atlas_mut(&mut self) -> &mut crate::atlas_color::ColorGlyphAtlas {
        &mut self.color_atlas
    }

    /// Lists the exact rasterized keys for renderer test fixtures.
    #[cfg(feature = "test-support")]
    #[must_use]
    pub fn cached_mono_keys(&self) -> Vec<GlyphAtlasKey> {
        self.entries.keys().copied().collect()
    }

    /// Monotonic color-emoji atlas epoch incremented on initial allocation and every grow/reset.
    #[must_use]
    pub const fn color_epoch(&self) -> u64 {
        self.color_atlas.epoch()
    }

    /// Registers an in-memory TTF/OTF/TTC font under `family_id`, invalidating shaping caches.
    pub fn register_font_memory(&mut self, family_id: u16, bytes: Vec<u8>) -> bool {
        self.register_font(family_id, CustomFont::Memory(bytes))
            .is_some()
    }

    /// Installs a face locally and returns its immutable backing for the façade.
    pub fn register_font(&mut self, family_id: u16, font: CustomFont) -> Option<RegisteredFont> {
        let registered = self
            .font_registry
            .register(&mut self.font_system, family_id, font)?;
        self.invalidate_shaping_caches();
        Some(registered)
    }

    /// Removes all custom font families registered on this context (preserving system/fallback fonts)
    /// and invalidates all shaping caches so unloaded collectible-ALC fonts release native memory.
    pub fn clear_custom_fonts(&mut self) -> bool {
        let cleared = self.font_registry.clear_all(&mut self.font_system);
        if cleared {
            self.invalidate_shaping_caches();
        }
        cleared
    }

    /// Clears all text measurement, shaping, rich-layout, caret, and multi-line caches after
    /// font-database updates.
    pub fn invalidate_shaping_caches(&mut self) {
        self.measure_cache.clear();
        self.measure_text_arena.clear();
        self.shaped_cache.clear();
        self.shaped_text_arena.clear();
        self.shaped_glyphs_arena.clear();
        self.rich_cache.clear();
        self.caret_cache.invalidate();
        self.multiline_cache.invalidate();
    }

    /// Measures logical `(width, height)` of `text` for Taffy Flexbox leaf measurement with
    /// zero Rust heap allocations on cache hits.
    pub fn measure_text(
        &mut self,
        text: &str,
        font_size: f32,
        line_height: f32,
        font_weight: u16,
        max_width: Option<f32>,
    ) -> (f32, f32) {
        self.measure_text_inner(text, font_size, line_height, font_weight, max_width, false)
    }

    /// Measures CSS `min-content` logical `(width, height)` by wrapping only at word boundaries
    /// (`Wrap::Word`), never breaking mid-word into 1-glyph-per-line vertical towers.
    pub fn measure_text_min_content(
        &mut self,
        text: &str,
        font_size: f32,
        line_height: f32,
        font_weight: u16,
    ) -> (f32, f32) {
        self.measure_text_inner(text, font_size, line_height, font_weight, None, true)
    }

    fn shape_scratch_with_fallback(&mut self, text: &str, attrs: Attrs<'_>) -> bool {
        let initial_shaping = select_shaping(text);
        self.scratch_buffer
            .set_text(&mut self.font_system, text, attrs, initial_shaping);
        self.scratch_buffer
            .shape_until_scroll(&mut self.font_system, false);
        let fb = self.resolve_os_fallback_after_shape(initial_shaping, attrs.style);
        if fb.loaded_new_face || fb.needs_advanced_reshape {
            self.scratch_buffer
                .set_text(&mut self.font_system, text, attrs, Shaping::Advanced);
            self.scratch_buffer
                .shape_until_scroll(&mut self.font_system, false);
        }
        fb.hit_query_cap
    }

    fn store_measure_cache_entry(&mut self, key: MeasureCacheKey, text: &str, size: (f32, f32)) {
        if self.measure_cache.len() >= MAX_MEASURE_CACHE_ENTRIES
            || self.measure_text_arena.len() + text.len() > MAX_MEASURE_ARENA_BYTES
        {
            self.measure_cache.clear();
            self.measure_text_arena.clear();
        }
        if text.len() <= MAX_MEASURE_ARENA_BYTES {
            let text_start = self.measure_text_arena.len() as u32;
            self.measure_text_arena.push_str(text);
            self.measure_cache.insert(
                key,
                MeasureCacheEntry {
                    text_start,
                    text_len: text.len() as u32,
                    size,
                },
            );
        }
    }

    fn measure_text_inner(
        &mut self,
        text: &str,
        font_size: f32,
        line_height: f32,
        font_weight: u16,
        max_width: Option<f32>,
        min_content: bool,
    ) -> (f32, f32) {
        let safe_size = if font_size.is_finite() {
            font_size.clamp(6.0, 256.0)
        } else {
            14.0
        };
        let safe_line_height = if line_height.is_finite() && line_height > 0.0 {
            line_height.clamp(1.0, 1024.0)
        } else {
            (safe_size * 1.35).ceil()
        };

        if text.is_empty() {
            return (0.0, safe_line_height);
        }
        self.ensure_emoji_font_loaded_if_needed(text);

        let clamped_weight = font_weight.clamp(100, 900);
        let safe_max_width = if min_content {
            None
        } else {
            max_width.filter(|w| w.is_finite()).map(|w| w.max(0.0))
        };
        let max_width_bits = safe_max_width.map(|w| if w == 0.0 { 0 } else { w.to_bits() });
        let cache_key = MeasureCacheKey {
            text_hash: fnv1a_64(text.as_bytes()),
            text_len: text.len() as u32,
            font_size_bits: safe_size.to_bits(),
            line_height_bits: safe_line_height.to_bits(),
            font_weight: clamped_weight,
            max_width_bits,
            min_content,
        };
        if let Some(entry) = self.measure_cache.get(&cache_key).copied() {
            let start = entry.text_start as usize;
            let end = start + entry.text_len as usize;
            if self.measure_text_arena.get(start..end) == Some(text) {
                return entry.size;
            }
        }

        let metrics = Metrics::new(safe_size, safe_line_height);
        self.scratch_buffer
            .set_metrics(&mut self.font_system, metrics);
        if min_content {
            self.scratch_buffer
                .set_wrap(&mut self.font_system, Wrap::Word);
            self.scratch_buffer
                .set_size(&mut self.font_system, Some(0.001), None);
        } else {
            self.scratch_buffer.set_wrap(
                &mut self.font_system,
                if safe_max_width.is_some() {
                    Wrap::WordOrGlyph
                } else {
                    Wrap::None
                },
            );
            self.scratch_buffer
                .set_size(&mut self.font_system, safe_max_width, None);
        }
        let matched_weight = crate::atlas_rich::resolve_sans_weight_for(
            self.font_system.db(),
            FontStyle::Normal,
            clamped_weight,
        )
        .unwrap_or(Weight(clamped_weight));
        let attrs = Attrs::new()
            .family(Family::SansSerif)
            .weight(matched_weight);
        let hit_query_cap = self.shape_scratch_with_fallback(text, attrs);

        let mut measured_w = 0.0_f32;
        let mut line_count = 0_usize;
        for run in self.scratch_buffer.layout_runs() {
            measured_w = measured_w.max(run.line_w);
            line_count += 1;
        }
        let result = (
            measured_w.ceil(),
            (line_count.max(1) as f32) * safe_line_height,
        );

        if !hit_query_cap {
            self.store_measure_cache_entry(cache_key, text, result);
        }
        result
    }

    /// Shapes `text` using the default sans-serif family at physical DPI scale, rasterizing
    /// missing glyphs into the 4-subpixel-bin `R8Unorm` atlas.
    pub fn shape_and_rasterize(
        &mut self,
        text: &str,
        req: TextShapeRequest,
        out_glyphs: &mut Vec<PositionedGlyph>,
    ) {
        self.shape_and_rasterize_with_family(text, Family::SansSerif, req, out_glyphs);
    }

    /// Shapes `text` using an explicit `cosmic_text::Family` (also used to directly verify the
    /// embedded `RaviaFallback` TrueType font on macOS).
    pub fn shape_and_rasterize_with_family(
        &mut self,
        text: &str,
        family: Family<'_>,
        req: TextShapeRequest,
        out_glyphs: &mut Vec<PositionedGlyph>,
    ) {
        if text.is_empty() {
            return;
        }
        self.ensure_emoji_font_loaded_if_needed(text);

        let safe_logical_size = if req.font_size.is_finite() {
            req.font_size.clamp(6.0, 256.0)
        } else {
            14.0
        };
        let safe_size_px = (safe_logical_size * req.dpi_scale).clamp(6.0, 512.0);
        let safe_logical_line_height = if req.line_height.is_finite() && req.line_height > 0.0 {
            req.line_height.clamp(1.0, 1024.0)
        } else {
            (safe_logical_size * 1.35).ceil()
        };
        let safe_line_height_px = (safe_logical_line_height * req.dpi_scale).clamp(1.0, 2048.0);

        let apply_ellipsis = req.ellipsis
            && req.no_wrap
            && req.max_width_logical.is_finite()
            && req.max_width_logical > 0.0;
        let max_w_px = if apply_ellipsis {
            Some((req.max_width_logical * req.dpi_scale).ceil().max(1.0))
        } else if !req.no_wrap {
            crate::atlas_caret::wrap_width_px(req.max_width_logical, req.dpi_scale)
        } else {
            None
        };
        let clamped_weight = req.font_weight.clamp(100, 900);
        self.populate_shaped_scratch(
            text,
            family,
            safe_size_px,
            safe_line_height_px,
            max_w_px,
            clamped_weight,
            req.no_wrap,
            apply_ellipsis,
            req.origin_px,
        );

        for idx in 0..self.shaped_scratch.len() {
            let (cache_key, atlas_key, x_int, y_int) = self.shaped_scratch[idx];
            let Some((sprite, is_color)) = self.get_or_rasterize_glyph_any(cache_key, atlas_key)
            else {
                continue;
            };

            if sprite.width == 0 || sprite.height == 0 {
                continue;
            }

            let quad_x = (x_int + sprite.placement_left) as f32;
            let quad_y = (y_int - sprite.placement_top) as f32;
            out_glyphs.push(PositionedGlyph {
                rect_px: [quad_x, quad_y, sprite.width as f32, sprite.height as f32],
                uv: sprite.uv,
                is_color,
            });
        }
    }

    fn try_populate_from_shaped_cache(
        &mut self,
        key: ShapedCacheKey,
        text: &str,
        clamped_weight: u16,
        origin_px: [f32; 2],
    ) -> bool {
        let Some(entry) = self.shaped_cache.get(&key).copied() else {
            return false;
        };
        let t_start = entry.text_start as usize;
        let t_end = t_start + entry.text_len as usize;
        if self.shaped_text_arena.get(t_start..t_end) != Some(text) {
            return false;
        }
        let g_start = entry.glyph_start as usize;
        let g_end = g_start + entry.glyph_len as usize;
        for g in &self.shaped_glyphs_arena[g_start..g_end] {
            let baseline_y_px = (origin_px[1] + g.line_y).round();
            let (cache_key, phys_x, phys_y) = CacheKey::new(
                g.font_id,
                g.glyph_id,
                g.font_size,
                (origin_px[0] + g.x, baseline_y_px + g.y),
                g.flags,
            );
            let atlas_key = build_atlas_key(cache_key, clamped_weight, g.font_size);
            self.shaped_scratch
                .push((cache_key, atlas_key, phys_x, phys_y));
        }
        true
    }

    #[allow(clippy::too_many_arguments)]
    fn populate_shaped_scratch(
        &mut self,
        text: &str,
        family: Family<'_>,
        safe_size_px: f32,
        safe_line_height_px: f32,
        max_w_px: Option<f32>,
        clamped_weight: u16,
        no_wrap: bool,
        ellipsis: bool,
        origin_px: [f32; 2],
    ) {
        let shaped_key = ShapedCacheKey {
            text_hash: fnv1a_64(text.as_bytes()),
            family_hash: family_cache_hash(family),
            text_len: text.len() as u32,
            font_size_px_bits: safe_size_px.to_bits(),
            line_height_px_bits: safe_line_height_px.to_bits(),
            max_w_px_bits: max_w_px.map(f32::to_bits),
            font_weight: clamped_weight,
            no_wrap,
            ellipsis,
        };

        self.shaped_scratch.clear();
        if self.try_populate_from_shaped_cache(shaped_key, text, clamped_weight, origin_px) {
            return;
        }

        let metrics = Metrics::new(safe_size_px, safe_line_height_px);
        self.scratch_buffer
            .set_metrics(&mut self.font_system, metrics);
        let matched_weight = if family == Family::SansSerif {
            crate::atlas_rich::resolve_sans_weight_for(
                self.font_system.db(),
                FontStyle::Normal,
                clamped_weight,
            )
            .unwrap_or(Weight(clamped_weight))
        } else {
            Weight(clamped_weight)
        };
        let attrs = Attrs::new().family(family).weight(matched_weight);
        let hit_query_cap = if let Some(limit_px) = max_w_px.filter(|_| ellipsis && no_wrap) {
            self.shape_single_line_with_ellipsis(text, attrs, limit_px)
        } else {
            self.scratch_buffer.set_wrap(
                &mut self.font_system,
                if no_wrap {
                    Wrap::None
                } else {
                    Wrap::WordOrGlyph
                },
            );
            self.scratch_buffer
                .set_size(&mut self.font_system, max_w_px, None);
            self.shape_scratch_with_fallback(text, attrs)
        };

        let glyph_start_idx = self.shaped_glyphs_arena.len();
        let mut run_glyph_count = 0_usize;
        for run in self.scratch_buffer.layout_runs() {
            let baseline_y_px = (origin_px[1] + run.line_y).round();
            for glyph in run.glyphs {
                let physical = glyph.physical((origin_px[0], baseline_y_px), 1.0);
                let cache_key = physical.cache_key;
                let atlas_key = build_atlas_key(cache_key, clamped_weight, glyph.font_size);
                self.shaped_scratch
                    .push((cache_key, atlas_key, physical.x, physical.y));
                if run_glyph_count < MAX_SHAPED_GLYPHS {
                    self.shaped_glyphs_arena.push(CachedShapedGlyph {
                        font_id: glyph.font_id,
                        glyph_id: glyph.glyph_id,
                        font_size: glyph.font_size,
                        flags: glyph.cache_key_flags,
                        x: glyph.x_offset.mul_add(glyph.font_size, glyph.x),
                        y: (-glyph.y_offset).mul_add(glyph.font_size, glyph.y),
                        line_y: run.line_y,
                    });
                    run_glyph_count += 1;
                }
            }
        }

        if !hit_query_cap
            && text.len() <= MAX_SHAPED_ARENA_BYTES
            && run_glyph_count <= MAX_SHAPED_GLYPHS
        {
            if self.shaped_cache.len() >= MAX_SHAPED_CACHE_ENTRIES
                || self.shaped_text_arena.len() + text.len() > MAX_SHAPED_ARENA_BYTES
                || self.shaped_glyphs_arena.len() > MAX_SHAPED_GLYPHS
            {
                let keep_len = self.shaped_glyphs_arena.len() - glyph_start_idx;
                self.shaped_cache.clear();
                self.shaped_text_arena.clear();
                self.shaped_glyphs_arena.copy_within(glyph_start_idx.., 0);
                self.shaped_glyphs_arena.truncate(keep_len);
            }
            let text_start = self.shaped_text_arena.len() as u32;
            let final_glyph_start = (self.shaped_glyphs_arena.len() - run_glyph_count) as u32;
            self.shaped_text_arena.push_str(text);
            self.shaped_cache.insert(
                shaped_key,
                ShapedCacheEntry {
                    text_start,
                    text_len: text.len() as u32,
                    glyph_start: final_glyph_start,
                    glyph_len: run_glyph_count as u32,
                },
            );
        } else {
            self.shaped_glyphs_arena.truncate(glyph_start_idx);
        }
    }

    /// Resolves or rasterizes `cache_key` into either the monochrome `R8Unorm` atlas (`is_color = false`)
    /// or the lazy premultiplied `Rgba8Unorm` color-emoji atlas (`is_color = true`).
    pub(crate) fn get_or_rasterize_glyph_any(
        &mut self,
        cache_key: CacheKey,
        atlas_key: GlyphAtlasKey,
    ) -> Option<(GlyphSprite, bool)> {
        if let Some(color_sprite) = self.color_atlas.get(&atlas_key) {
            return Some((color_sprite, true));
        }
        if let Some(mono_sprite) = self.entries.get(&atlas_key).copied() {
            return Some((mono_sprite, false));
        }

        let (image, is_premultiplied_color, is_straight_color) =
            self.rasterize_glyph_classified(cache_key, atlas_key.font_weight)?;
        if is_premultiplied_color || is_straight_color {
            let w = image.placement.width;
            let h = image.placement.height;
            let mut rgba = image.data;
            if is_straight_color {
                crate::atlas_color::premultiply_rgba8_in_place(&mut rgba);
            }
            let sprite = self.color_atlas.pack_premultiplied(
                atlas_key,
                w,
                h,
                image.placement.left,
                image.placement.top,
                rgba,
            )?;
            return Some((sprite, true));
        }

        let sprite = self.pack_monochrome_image(atlas_key, &image)?;
        Some((sprite, false))
    }

    /// Rasterizes one glyph without packing it. Returns its image and two flags
    /// identifying premultiplied and straight color respectively, both false for a mask.
    pub fn rasterize_glyph_classified(
        &mut self,
        cache_key: CacheKey,
        font_weight: u16,
    ) -> Option<(SwashImage, bool, bool)> {
        let face_base_weight = self
            .font_system
            .db()
            .face(cache_key.font_id)
            .map_or(400, |face| face.weight.0);
        let font = self.font_system.get_font(cache_key.font_id)?;
        let swash_font = font.as_swash();
        let has_wght_axis = swash_font
            .variations()
            .any(|axis| axis.tag() == swash::tag_from_bytes(b"wght"));
        let size_px = f32::from_bits(cache_key.font_size_bits);
        let wght_setting = [("wght", f32::from(font_weight))];
        // Reset `ScaleContext::coords` (`swash 0.2.10` leaks prior font axes across `.variations()`).
        let mut builder = self
            .scale_context
            .builder(swash_font)
            .size(size_px)
            .hint(true)
            .normalized_coords(&[] as &[swash::NormalizedCoord]);
        if has_wght_axis {
            builder = builder.variations(&wght_setting);
        }
        let mut scaler = builder.build();

        let faux_bold = if !has_wght_axis && font_weight >= 600 && face_base_weight < 600 {
            (size_px * 0.025).clamp(0.35, 2.5)
        } else {
            0.0
        };
        let offset = Vector::new(cache_key.x_bin.as_float(), cache_key.y_bin.as_float());
        let transform = if cache_key.flags.contains(CacheKeyFlags::FAKE_ITALIC) {
            Some(Transform::skew(
                Angle::from_degrees(14.0),
                Angle::from_degrees(0.0),
            ))
        } else {
            None
        };

        // 1) Try COLR vector color outline (already premultiplied RGBA8 in `swash 0.2.10`).
        if let Some(img) = Render::new(&[Source::ColorOutline(0)])
            .format(Format::Alpha)
            .offset(offset)
            .transform(transform)
            .render(&mut scaler, cache_key.glyph_id)
        {
            if img.content == SwashContent::Color {
                return Some((img, true, false));
            }
        }

        // 2) Try sbix/CBDT color bitmap (straight RGBA8 in `swash 0.2.10` -> CPU premultiply).
        if let Some(img) = Render::new(&[Source::ColorBitmap(StrikeWith::BestFit)])
            .format(Format::Alpha)
            .offset(offset)
            .transform(transform)
            .render(&mut scaler, cache_key.glyph_id)
        {
            if img.content == SwashContent::Color {
                return Some((img, false, true));
            }
        }

        // 3) Standard monochrome outline (`R8Unorm`).
        let img = Render::new(&[Source::Outline])
            .format(Format::Alpha)
            .offset(offset)
            .embolden(faux_bold)
            .transform(transform)
            .render(&mut scaler, cache_key.glyph_id)?;
        Some((img, false, false))
    }

    fn pack_monochrome_image(
        &mut self,
        atlas_key: GlyphAtlasKey,
        image: &SwashImage,
    ) -> Option<GlyphSprite> {
        let w = image.placement.width;
        let h = image.placement.height;
        if w == 0 || h == 0 {
            let empty = GlyphSprite {
                uv: [0.0; 4],
                placement_left: image.placement.left,
                placement_top: image.placement.top,
                width: 0,
                height: 0,
            };
            self.entries.insert(atlas_key, empty);
            return Some(empty);
        }

        let alloc_w = w.cast_signed() + GLYPH_PADDING_PX * 2;
        let alloc_h = h.cast_signed() + GLYPH_PADDING_PX * 2;

        let allocation = if let Some(alloc) = self.allocator.allocate(size2(alloc_w, alloc_h)) {
            alloc
        } else {
            self.grow_or_reset();
            self.allocator.allocate(size2(alloc_w, alloc_h))?
        };

        let dst_x = (allocation.rectangle.min.x + GLYPH_PADDING_PX) as u32;
        let dst_y = (allocation.rectangle.min.y + GLYPH_PADDING_PX) as u32;

        let data = match image.content {
            SwashContent::Mask => image.data.clone(),
            SwashContent::SubpixelMask | SwashContent::Color => {
                let mut alpha = Vec::with_capacity((w * h) as usize);
                for px in image.data.chunks_exact(4) {
                    alpha.push(px[3]);
                }
                alpha
            }
        };

        self.uploads.push(PendingGlyphUpload {
            dst_x,
            dst_y,
            width: w,
            height: h,
            data,
        });

        let inv_w = 1.0 / (self.width as f32);
        let inv_h = 1.0 / (self.height as f32);
        let sprite = GlyphSprite {
            uv: [
                (dst_x as f32) * inv_w,
                (dst_y as f32) * inv_h,
                ((dst_x + w) as f32) * inv_w,
                ((dst_y + h) as f32) * inv_h,
            ],
            placement_left: image.placement.left,
            placement_top: image.placement.top,
            width: w,
            height: h,
        };

        self.entries.insert(atlas_key, sprite);
        self.used_bytes = self.used_bytes.saturating_add(w * h);
        Some(sprite)
    }

    /// Grows the glyph atlas to `2048 × 2048` on first exhaustion, or resets entries if already at
    /// max size, incrementing [`Self::epoch`] so renderers re-emit and resync cleanly.
    pub fn grow_or_reset(&mut self) {
        if self.width < MAX_ATLAS_DIM {
            self.width = MAX_ATLAS_DIM;
            self.height = MAX_ATLAS_DIM;
        }
        self.allocator =
            AtlasAllocator::new(size2(self.width.cast_signed(), self.height.cast_signed()));
        self.entries.clear();
        self.icon_cache.clear();
        self.uploads.clear();
        self.used_bytes = 0;
        self.epoch = self.epoch.wrapping_add(1);
    }

    /// Allocates a synthetic shelf block in tests to trigger mid-frame atlas exhaustion cleanly.
    #[cfg(feature = "test-support")]
    pub fn reserve_test_space(&mut self, width: i32, height: i32) -> bool {
        self.allocator.allocate(size2(width, height)).is_some()
    }
}

impl Default for GlyphAtlas {
    fn default() -> Self {
        Self::new()
    }
}

#[cfg(test)]
mod tests_embedded;
