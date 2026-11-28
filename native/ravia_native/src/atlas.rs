//! Zero-dirty-RAM `mmap` system font loader, Apache-2.0 fallback font registration,
//! and 4-subpixel-bin `R8Unorm` glyph shelf atlas (`etagere` + `cosmic-text`).

use std::collections::BTreeMap;
use std::sync::Arc;

use cosmic_text::{
    fontdb, Attrs, Buffer, CacheKey, CacheKeyFlags, Family, FontSystem, Metrics, Shaping,
    SubpixelBin, SwashContent, SwashImage, Weight, Wrap,
};
use etagere::{size2, AtlasAllocator};
use swash::scale::{Render, ScaleContext, Source, StrikeWith};
use swash::zeno::{Angle, Format, Transform, Vector};

const INITIAL_ATLAS_DIM: u32 = 1024;
const MAX_ATLAS_DIM: u32 = 2048;
const GLYPH_PADDING_PX: i32 = 1;
const MAX_MEASURE_CACHE_ENTRIES: usize = 2048;
const MAX_MEASURE_ARENA_BYTES: usize = 65_536;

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
}

/// Cached text measurement referencing its verified text slice in `measure_text_arena`.
#[derive(Copy, Clone, Debug)]
struct MeasureCacheEntry {
    text_start: u32,
    text_len: u32,
    size: (f32, f32),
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
}

/// Shaped and rasterized glyph ready for GPU instance emission.
#[derive(Copy, Clone, Debug)]
pub struct PositionedGlyph {
    /// Physical `[x, y, width, height]` quad in viewport pixels.
    pub rect_px: [f32; 4],
    /// Normalized atlas `[u0, v0, u1, v1]` coordinates.
    pub uv: [f32; 4],
}

/// Owns `cosmic-text` shaping state and a bounded, multi-renderer-safe `R8Unorm` glyph shelf atlas.
pub struct GlyphAtlas {
    font_system: FontSystem,
    scale_context: ScaleContext,
    scratch_buffer: Buffer,
    shaped_scratch: Vec<(CacheKey, GlyphAtlasKey, i32, i32)>,
    measure_text_arena: String,
    measure_cache: BTreeMap<MeasureCacheKey, MeasureCacheEntry>,
    allocator: AtlasAllocator,
    width: u32,
    height: u32,
    entries: BTreeMap<GlyphAtlasKey, GlyphSprite>,
    uploads: Vec<PendingGlyphUpload>,
    epoch: u64,
    used_bytes: u32,
    primary_family: String,
}

impl GlyphAtlas {
    /// Initializes the glyph atlas, memory-mapping macOS system fonts when available (`0 B` dirty
    /// `phys_footprint` via `Source::SharedFile` + `memmap2`) and registering the embedded
    /// Apache-2.0 fallback font.
    #[must_use]
    pub fn new() -> Self {
        let mut db = fontdb::Database::new();
        let mut primary_family: Option<String> = None;

        #[cfg(target_os = "macos")]
        {
            for candidate in [
                "/System/Library/Fonts/SFNS.ttf",
                "/System/Library/Fonts/Helvetica.ttc",
            ] {
                let path = std::path::Path::new(candidate);
                if let Ok(file) = std::fs::File::open(path) {
                    // SAFETY: Read-only OS system font file under `/System/Library/Fonts` is immutable.
                    if let Ok(mmap) = unsafe { memmap2::Mmap::map(&file) } {
                        let shared: Arc<dyn AsRef<[u8]> + Sync + Send> = Arc::new(mmap);
                        let ids = db.load_font_source(fontdb::Source::SharedFile(
                            path.to_path_buf(),
                            shared,
                        ));
                        if let Some(first_id) = ids.first().copied() {
                            if let Some(face) = db.face(first_id) {
                                if let Some((family, _)) = face.families.first() {
                                    primary_family = Some(family.clone());
                                    break;
                                }
                            }
                        }
                    }
                }
            }
        }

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
            shaped_scratch: Vec::with_capacity(128),
            measure_text_arena: String::with_capacity(4096),
            measure_cache: BTreeMap::new(),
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

        let clamped_weight = font_weight.clamp(100, 900);
        let safe_max_width = max_width.filter(|w| w.is_finite()).map(|w| w.max(0.0));
        let max_width_bits = safe_max_width.map(|w| if w == 0.0 { 0 } else { w.to_bits() });
        let cache_key = MeasureCacheKey {
            text_hash: fnv1a_64(text.as_bytes()),
            text_len: text.len() as u32,
            font_size_bits: safe_size.to_bits(),
            line_height_bits: safe_line_height.to_bits(),
            font_weight: clamped_weight,
            max_width_bits,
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
        let attrs = Attrs::new()
            .family(Family::SansSerif)
            .weight(Weight(clamped_weight));
        self.scratch_buffer
            .set_text(&mut self.font_system, text, attrs, select_shaping(text));
        self.scratch_buffer
            .shape_until_scroll(&mut self.font_system, false);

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
                cache_key,
                MeasureCacheEntry {
                    text_start,
                    text_len: text.len() as u32,
                    size: result,
                },
            );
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

        let metrics = Metrics::new(safe_size_px, safe_line_height_px);
        self.scratch_buffer
            .set_metrics(&mut self.font_system, metrics);
        let max_w_px = if req.max_width_logical.is_finite() && req.max_width_logical > 0.0 {
            Some((req.max_width_logical * req.dpi_scale).ceil() + 2.0)
        } else {
            None
        };
        self.scratch_buffer
            .set_wrap(&mut self.font_system, Wrap::WordOrGlyph);
        self.scratch_buffer
            .set_size(&mut self.font_system, max_w_px, None);

        let clamped_weight = req.font_weight.clamp(100, 900);
        let attrs = Attrs::new().family(family).weight(Weight(clamped_weight));
        self.scratch_buffer
            .set_text(&mut self.font_system, text, attrs, select_shaping(text));
        self.scratch_buffer
            .shape_until_scroll(&mut self.font_system, false);

        self.shaped_scratch.clear();
        for run in self.scratch_buffer.layout_runs() {
            let baseline_y_px = (req.origin_px[1] + run.line_y).round();
            for glyph in run.glyphs {
                let physical = glyph.physical((req.origin_px[0], baseline_y_px), 1.0);
                let cache_key = physical.cache_key;
                let atlas_key = GlyphAtlasKey {
                    font_id: cache_key.font_id,
                    glyph_id: cache_key.glyph_id,
                    font_weight: clamped_weight,
                    font_size_quarter_px: (glyph.font_size * 4.0).round() as u32,
                    flags_bits: cache_key.flags.bits(),
                    subpixel_bin_x: subpixel_bin_to_u8(cache_key.x_bin),
                    subpixel_bin_y: subpixel_bin_to_u8(cache_key.y_bin),
                };
                self.shaped_scratch
                    .push((cache_key, atlas_key, physical.x, physical.y));
            }
        }

        for idx in 0..self.shaped_scratch.len() {
            let (cache_key, atlas_key, x_int, y_int) = self.shaped_scratch[idx];
            let sprite = if let Some(existing) = self.entries.get(&atlas_key).copied() {
                existing
            } else if let Some(rasterized) = self.rasterize_and_pack(cache_key, atlas_key) {
                rasterized
            } else {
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
            });
        }
    }

    fn rasterize_glyph(&mut self, cache_key: CacheKey, font_weight: u16) -> Option<SwashImage> {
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
        let mut builder = self
            .scale_context
            .builder(swash_font)
            .size(size_px)
            .hint(true);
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
        Render::new(&[
            Source::ColorOutline(0),
            Source::ColorBitmap(StrikeWith::BestFit),
            Source::Outline,
        ])
        .format(Format::Alpha)
        .offset(offset)
        .embolden(faux_bold)
        .transform(if cache_key.flags.contains(CacheKeyFlags::FAKE_ITALIC) {
            Some(Transform::skew(
                Angle::from_degrees(14.0),
                Angle::from_degrees(0.0),
            ))
        } else {
            None
        })
        .render(&mut scaler, cache_key.glyph_id)
    }

    fn rasterize_and_pack(
        &mut self,
        cache_key: CacheKey,
        atlas_key: GlyphAtlasKey,
    ) -> Option<GlyphSprite> {
        let image = self.rasterize_glyph(cache_key, atlas_key.font_weight)?;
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
        self.uploads.clear();
        self.used_bytes = 0;
        self.epoch = self.epoch.wrapping_add(1);
    }

    /// Allocates a synthetic shelf block in tests to trigger mid-frame atlas exhaustion cleanly.
    #[cfg(test)]
    pub fn reserve_test_space(&mut self, width: i32, height: i32) -> bool {
        self.allocator.allocate(size2(width, height)).is_some()
    }
}

impl Default for GlyphAtlas {
    fn default() -> Self {
        Self::new()
    }
}

const fn fnv1a_64(bytes: &[u8]) -> u64 {
    let mut hash: u64 = 0xcbf2_9ce4_8422_2325;
    let mut i = 0;
    while i < bytes.len() {
        hash ^= bytes[i] as u64;
        hash = hash.wrapping_mul(0x0100_0000_01b3);
        i += 1;
    }
    hash
}

fn select_shaping(text: &str) -> Shaping {
    if text.chars().all(|c| (c as u32) < 0x0250) {
        Shaping::Basic
    } else {
        Shaping::Advanced
    }
}

const fn subpixel_bin_to_u8(bin: SubpixelBin) -> u8 {
    match bin {
        SubpixelBin::Zero => 0,
        SubpixelBin::One => 1,
        SubpixelBin::Two => 2,
        SubpixelBin::Three => 3,
    }
}
