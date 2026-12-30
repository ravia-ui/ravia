//! Lazy premultiplied `Rgba8Unorm` color-emoji shelf atlas (`256 -> 512 -> 1024`) and tight
//! lazy OS color-emoji font `mmap` trigger (`0 B` VRAM / `0 ms` startup cost on ASCII/prose apps).

use std::collections::BTreeMap;

use etagere::{size2, AtlasAllocator};

use crate::atlas::{GlyphAtlasKey, GlyphSprite, GLYPH_PADDING_PX};

/// Initial physical dimension when the color-emoji atlas is lazily allocated on first color glyph.
pub const INITIAL_COLOR_ATLAS_DIM: u32 = 256;

/// Maximum physical dimension of the color-emoji atlas (`1024 × 1024 × 4 B = 4 MiB`).
pub const MAX_COLOR_ATLAS_DIM: u32 = 1024;

/// Tight emoji/dingbat codepoint detector avoiding General Punctuation (`—`, `–`, `…`, `•`, `€`).
#[must_use]
pub const fn is_potential_emoji(ch: char) -> bool {
    let u = ch as u32;
    u >= 0x1F000
        || matches!(
            u,
            0x203C
                | 0x2049
                | 0x2122
                | 0x2139
                | 0x2194..=0x21AA
                | 0x231A..=0x23FA
                | 0x24C2
                | 0x25AA..=0x27BF
                | 0x2934..=0x2935
                | 0x2B05..=0x2B55
                | 0x3030
                | 0x303D
                | 0x3297
                | 0x3299
                | 0xFE0F
        )
}

/// Returns `true` when `text` contains any codepoint that may require the OS color-emoji font.
#[must_use]
pub fn text_has_potential_emoji(text: &str) -> bool {
    text.chars().any(is_potential_emoji)
}

/// Converts straight-alpha `RGBA8` texels into premultiplied `RGBA8` in place so bilinear filtering
/// in `primitives.wgsl` produces zero dark/white edge halos.
pub fn premultiply_rgba8_in_place(rgba: &mut [u8]) {
    for px in rgba.chunks_exact_mut(4) {
        let a = u16::from(px[3]);
        if a == 255 {
            continue;
        }
        if a == 0 {
            px[0] = 0;
            px[1] = 0;
            px[2] = 0;
            continue;
        }
        px[0] = ((u16::from(px[0]) * a + 127) / 255) as u8;
        px[1] = ((u16::from(px[1]) * a + 127) / 255) as u8;
        px[2] = ((u16::from(px[2]) * a + 127) / 255) as u8;
    }
}

/// Retained current-epoch premultiplied `Rgba8Unorm` sub-rectangle upload for GPU sync.
#[derive(Clone, Debug)]
pub struct PendingColorGlyphUpload {
    /// Destination X pixel coordinate in the color glyph atlas texture.
    pub dst_x: u32,
    /// Destination Y pixel coordinate in the color glyph atlas texture.
    pub dst_y: u32,
    /// Bitmap width in pixels.
    pub width: u32,
    /// Bitmap height in pixels.
    pub height: u32,
    /// Packed premultiplied `Rgba8Unorm` bytes (`width * height * 4`).
    pub data: Vec<u8>,
}

/// Lazily allocated premultiplied `Rgba8Unorm` shelf atlas for `COLR`/`CBDT`/`sbix` color glyphs.
pub struct ColorGlyphAtlas {
    allocator: Option<AtlasAllocator>,
    width: u32,
    height: u32,
    entries: BTreeMap<GlyphAtlasKey, GlyphSprite>,
    uploads: Vec<PendingColorGlyphUpload>,
    epoch: u64,
    used_bytes: u32,
}

impl ColorGlyphAtlas {
    /// Creates an unallocated (`0 B` VRAM) color-glyph atlas.
    #[must_use]
    pub const fn new() -> Self {
        Self {
            allocator: None,
            width: 0,
            height: 0,
            entries: BTreeMap::new(),
            uploads: Vec::new(),
            epoch: 0,
            used_bytes: 0,
        }
    }

    /// `true` once at least one color glyph has been packed and backing storage allocated.
    #[must_use]
    pub const fn is_allocated(&self) -> bool {
        self.width > 0 && self.height > 0
    }

    /// Physical atlas width (`0` until lazily allocated).
    #[must_use]
    pub const fn width(&self) -> u32 {
        self.width
    }

    /// Physical atlas height (`0` until lazily allocated).
    #[must_use]
    pub const fn height(&self) -> u32 {
        self.height
    }

    /// Monotonic epoch incremented on initial allocation and every grow/reset.
    #[must_use]
    pub const fn epoch(&self) -> u64 {
        self.epoch
    }

    /// Retained current-epoch uploads for GPU texture synchronization.
    #[must_use]
    pub fn uploads(&self) -> &[PendingColorGlyphUpload] {
        &self.uploads
    }

    /// Approximate occupied bytes (`width * height * 4`) of packed color bitmaps.
    #[must_use]
    pub const fn used_bytes(&self) -> u32 {
        self.used_bytes
    }

    /// Looks up a previously packed color glyph sprite.
    #[must_use]
    pub fn get(&self, key: &GlyphAtlasKey) -> Option<GlyphSprite> {
        self.entries.get(key).copied()
    }

    /// Packs a premultiplied `Rgba8Unorm` color glyph bitmap into the shelf atlas, lazily allocating
    /// or growing (`256 -> 512 -> 1024`) as needed.
    #[allow(clippy::too_many_arguments)]
    pub fn pack_premultiplied(
        &mut self,
        key: GlyphAtlasKey,
        w: u32,
        h: u32,
        placement_left: i32,
        placement_top: i32,
        mut premultiplied_rgba: Vec<u8>,
    ) -> Option<GlyphSprite> {
        if w == 0 || h == 0 {
            let empty = GlyphSprite {
                uv: [0.0; 4],
                placement_left,
                placement_top,
                width: 0,
                height: 0,
            };
            self.entries.insert(key, empty);
            return Some(empty);
        }

        let expected_len = (w as usize).checked_mul(h as usize)?.checked_mul(4)?;
        if premultiplied_rgba.len() != expected_len {
            return None;
        }
        let max_inner = MAX_COLOR_ATLAS_DIM.saturating_sub((GLYPH_PADDING_PX * 2) as u32);
        if w > max_inner || h > max_inner {
            return None;
        }

        if self.allocator.is_none() {
            let dim = INITIAL_COLOR_ATLAS_DIM
                .max((w + (GLYPH_PADDING_PX * 2) as u32).next_power_of_two())
                .max((h + (GLYPH_PADDING_PX * 2) as u32).next_power_of_two())
                .min(MAX_COLOR_ATLAS_DIM);
            self.width = dim;
            self.height = dim;
            self.allocator = Some(AtlasAllocator::new(size2(
                dim.cast_signed(),
                dim.cast_signed(),
            )));
            self.epoch = self.epoch.wrapping_add(1);
        }

        let alloc_w = w.cast_signed() + GLYPH_PADDING_PX * 2;
        let alloc_h = h.cast_signed() + GLYPH_PADDING_PX * 2;

        let allocation = if let Some(alloc) = self
            .allocator
            .as_mut()
            .and_then(|a| a.allocate(size2(alloc_w, alloc_h)))
        {
            alloc
        } else {
            self.grow_or_reset(w, h);
            self.allocator
                .as_mut()
                .and_then(|a| a.allocate(size2(alloc_w, alloc_h)))?
        };

        let dst_x = (allocation.rectangle.min.x + GLYPH_PADDING_PX) as u32;
        let dst_y = (allocation.rectangle.min.y + GLYPH_PADDING_PX) as u32;

        // Avoid redundant capacity overhead when retained in uploads.
        premultiplied_rgba.shrink_to_fit();
        self.uploads.push(PendingColorGlyphUpload {
            dst_x,
            dst_y,
            width: w,
            height: h,
            data: premultiplied_rgba,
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
            placement_left,
            placement_top,
            width: w,
            height: h,
        };
        self.entries.insert(key, sprite);
        self.used_bytes = self.used_bytes.saturating_add(w * h * 4);
        Some(sprite)
    }

    /// Grows (`256 -> 512 -> 1024`) or resets the color atlas, incrementing [`Self::epoch`].
    pub fn grow_or_reset(&mut self, min_w: u32, min_h: u32) {
        let min_dim = (min_w.max(min_h) + (GLYPH_PADDING_PX * 2) as u32).next_power_of_two();
        let next_dim = if self.width == 0 {
            INITIAL_COLOR_ATLAS_DIM.max(min_dim)
        } else if self.width < MAX_COLOR_ATLAS_DIM {
            (self.width * 2).max(min_dim)
        } else {
            MAX_COLOR_ATLAS_DIM
        }
        .min(MAX_COLOR_ATLAS_DIM);

        self.width = next_dim;
        self.height = next_dim;
        self.allocator = Some(AtlasAllocator::new(size2(
            next_dim.cast_signed(),
            next_dim.cast_signed(),
        )));
        self.entries.clear();
        self.uploads.clear();
        self.used_bytes = 0;
        self.epoch = self.epoch.wrapping_add(1);
    }

    /// Reserves synthetic space in tests to trigger mid-frame grow/reset determinism checks.
    #[cfg(feature = "test-support")]
    pub fn reserve_test_space(&mut self, width: i32, height: i32) -> bool {
        if self.allocator.is_none() {
            self.width = INITIAL_COLOR_ATLAS_DIM;
            self.height = INITIAL_COLOR_ATLAS_DIM;
            self.allocator = Some(AtlasAllocator::new(size2(
                INITIAL_COLOR_ATLAS_DIM.cast_signed(),
                INITIAL_COLOR_ATLAS_DIM.cast_signed(),
            )));
            self.epoch = self.epoch.wrapping_add(1);
        }
        self.allocator
            .as_mut()
            .is_some_and(|a| a.allocate(size2(width, height)).is_some())
    }
}

impl Default for ColorGlyphAtlas {
    fn default() -> Self {
        Self::new()
    }
}
