// Ported from three.js r186 (src/renderers/common/Textures.js `getMipLevels`/`needsMipmaps`,
// src/renderers/webgpu/utils/WebGPUTextureUtils.js `updateSampler`, `_convertFilterMode`,
// `_convertMipmapFilterMode`, `_convertAddressMode`, flipY / premultiplyAlpha copies), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

//! Texture slots (plan F2b D3, D4, D10): format table, synchronous uploads at `submit` with
//! per-row flipY writes and a one-row conversion scratch (premultiply, `f32` → `f16`), state-only
//! sampler records, releases, purge and the byte mirror of the C# texture budget.

use crate::abi::{
    RaviaThreeTexture, FILTER_LINEAR, FILTER_LINEAR_MIPMAP_LINEAR, FILTER_NEAREST,
    FILTER_NEAREST_MIPMAP_LINEAR, TEXF_FLIP_Y, TEXF_GENERATE_MIPMAPS, TEXF_PREMULTIPLY_ALPHA,
    TEX_COLOR_SPACE_LINEAR, TEX_COLOR_SPACE_SRGB, TEX_R16F, TEX_R32F, TEX_R8, TEX_RG8, TEX_RGBA16F,
    TEX_RGBA32F, TEX_RGBA8, WRAP_CLAMP_TO_EDGE, WRAP_MIRRORED_REPEAT, WRAP_REPEAT,
};
use crate::mipmaps::MipGenerator;
use crate::resources::MAX_SLOTS;

#[path = "textures_compressed.rs"]
mod compressed;

/// Largest anisotropy accepted (r186 `Renderer.getMaxAnisotropy()`).
pub const MAX_ANISOTROPY: u32 = 16;

/// Sampler state of a texture (plan F2b D2 `SamplerKey`), already mapped to `wgpu` semantics.
#[derive(Copy, Clone, Debug, PartialEq, Eq, Hash)]
pub struct SamplerKey {
    /// Address mode along u (`Texture.wrapS`).
    pub wrap_s: wgpu::AddressMode,
    /// Address mode along v (`Texture.wrapT`).
    pub wrap_t: wgpu::AddressMode,
    /// Magnification filter (`Texture.magFilter`).
    pub mag: wgpu::FilterMode,
    /// Minification filter (the texel part of `Texture.minFilter`).
    pub min: wgpu::FilterMode,
    /// Mipmap filter (the mip part of `Texture.minFilter`; nearest without mipmaps).
    pub mip: wgpu::FilterMode,
    /// 1 unless all three filters are linear (wgpu / WebGPU rule, r186 `updateSampler`).
    pub anisotropy: u16,
}

impl SamplerKey {
    /// Sampler of the 1 × 1 default textures (any state samples the same texel).
    pub const DEFAULT: Self = Self {
        wrap_s: wgpu::AddressMode::ClampToEdge,
        wrap_t: wgpu::AddressMode::ClampToEdge,
        mag: wgpu::FilterMode::Linear,
        min: wgpu::FilterMode::Linear,
        mip: wgpu::FilterMode::Nearest,
        anisotropy: 1,
    };

    /// Maps a record's wrap/filter/anisotropy fields; `None` for an unknown constant.
    #[must_use]
    pub fn from_record(rec: &RaviaThreeTexture) -> Option<Self> {
        let mag = filter(rec.mag_filter)?;
        let min = filter(rec.min_filter)?;
        let mip = if matches!(
            rec.min_filter,
            FILTER_NEAREST_MIPMAP_LINEAR | FILTER_LINEAR_MIPMAP_LINEAR
        ) {
            wgpu::FilterMode::Linear
        } else {
            wgpu::FilterMode::Nearest
        };
        let linear = wgpu::FilterMode::Linear;
        let anisotropy = if mag == linear && min == linear && mip == linear {
            rec.anisotropy.clamp(1, MAX_ANISOTROPY) as u16
        } else {
            1
        };
        Some(Self {
            wrap_s: wrap(rec.wrap_s)?,
            wrap_t: wrap(rec.wrap_t)?,
            mag,
            min,
            mip,
            anisotropy,
        })
    }

    /// The `wgpu` descriptor of this key.
    #[must_use]
    pub const fn descriptor(&self) -> wgpu::SamplerDescriptor<'static> {
        wgpu::SamplerDescriptor {
            label: Some("ravia_three_map_sampler"),
            address_mode_u: self.wrap_s,
            address_mode_v: self.wrap_t,
            address_mode_w: wgpu::AddressMode::ClampToEdge,
            mag_filter: self.mag,
            min_filter: self.min,
            mipmap_filter: self.mip,
            lod_min_clamp: 0.0,
            lod_max_clamp: 32.0,
            compare: None,
            anisotropy_clamp: self.anisotropy,
            border_color: None,
        }
    }
}

/// r186 `_convertAddressMode`.
const fn wrap(value: u32) -> Option<wgpu::AddressMode> {
    match value {
        WRAP_REPEAT => Some(wgpu::AddressMode::Repeat),
        WRAP_CLAMP_TO_EDGE => Some(wgpu::AddressMode::ClampToEdge),
        WRAP_MIRRORED_REPEAT => Some(wgpu::AddressMode::MirrorRepeat),
        _ => None,
    }
}

/// r186 `_convertFilterMode` (the within-level axis of the combined constant).
const fn filter(value: u32) -> Option<wgpu::FilterMode> {
    match value {
        FILTER_NEAREST..=FILTER_NEAREST_MIPMAP_LINEAR => Some(wgpu::FilterMode::Nearest),
        FILTER_LINEAR..=FILTER_LINEAR_MIPMAP_LINEAR => Some(wgpu::FilterMode::Linear),
        _ => None,
    }
}

/// Input and GPU layout of one `TEX_*` format (plan F2b D3).
#[derive(Copy, Clone, Debug, PartialEq, Eq)]
pub struct FormatInfo {
    /// Bytes per texel of the record's `data`.
    pub input_bpp: u32,
    /// Bytes per texel on the GPU (the D10 accounting `bpp`).
    pub gpu_bpp: u32,
    /// Conversion applied row by row.
    pub convert: Convert,
}

/// Row conversion of a format.
#[derive(Copy, Clone, Debug, PartialEq, Eq)]
pub enum Convert {
    /// Bytes are copied as is.
    None,
    /// `f32` → IEEE half, round to nearest even.
    F32ToF16,
}

/// Format table of plan F2b D3; `None` for an unknown format.
#[must_use]
pub const fn format_info(format: u32) -> Option<FormatInfo> {
    let (input_bpp, gpu_bpp, convert) = match format {
        TEX_RGBA8 => (4, 4, Convert::None),
        TEX_R8 => (1, 1, Convert::None),
        TEX_RG8 | TEX_R16F => (2, 2, Convert::None),
        TEX_RGBA16F => (8, 8, Convert::None),
        TEX_RGBA32F => (16, 8, Convert::F32ToF16),
        TEX_R32F => (4, 2, Convert::F32ToF16),
        _ => return None,
    };
    Some(FormatInfo {
        input_bpp,
        gpu_bpp,
        convert,
    })
}

/// The `wgpu` format of a record (`None` for an unknown format or sRGB on a non-RGBA8 format).
#[must_use]
pub const fn gpu_format(format: u32, color_space: u32) -> Option<wgpu::TextureFormat> {
    if color_space == TEX_COLOR_SPACE_SRGB {
        return if format == TEX_RGBA8 {
            Some(wgpu::TextureFormat::Rgba8UnormSrgb)
        } else {
            None
        };
    }
    if color_space != TEX_COLOR_SPACE_LINEAR {
        return None;
    }
    Some(match format {
        TEX_RGBA8 => wgpu::TextureFormat::Rgba8Unorm,
        TEX_R8 => wgpu::TextureFormat::R8Unorm,
        TEX_RG8 => wgpu::TextureFormat::Rg8Unorm,
        TEX_RGBA16F | TEX_RGBA32F => wgpu::TextureFormat::Rgba16Float,
        TEX_R32F | TEX_R16F => wgpu::TextureFormat::R16Float,
        _ => return None,
    })
}

/// r186 `getMipLevels` for generated mipmaps: `floor(log2(max(w, h))) + 1`.
#[must_use]
pub const fn mip_levels(width: u32, height: u32) -> u32 {
    let max = if width > height { width } else { height };
    if max == 0 {
        1
    } else {
        u32::BITS - max.leading_zeros()
    }
}

const fn requested_levels(rec: &RaviaThreeTexture) -> u32 {
    if rec.flags & TEXF_GENERATE_MIPMAPS != 0 {
        mip_levels(rec.width, rec.height)
    } else {
        1
    }
}

/// D10 accounting: Σ levels `max(1, w >> l) · max(1, h >> l) · bpp`.
#[must_use]
pub fn texture_bytes(width: u32, height: u32, levels: u32, bpp: u32) -> u64 {
    (0..levels)
        .map(|l| u64::from((width >> l).max(1)) * u64::from((height >> l).max(1)) * u64::from(bpp))
        .sum()
}

/// IEEE 754 binary32 → binary16 bits, round to nearest even; overflow → ±∞, NaN stays NaN
/// (quiet, sign kept), subnormal results are rounded correctly.
#[must_use]
pub const fn f32_to_f16_bits(value: f32) -> u16 {
    let bits = value.to_bits();
    let sign = ((bits >> 16) & 0x8000) as u16;
    let exponent = ((bits >> 23) & 0xff).cast_signed();
    let mantissa = bits & 0x007f_ffff;
    if exponent == 0xff {
        // Infinity, or NaN with a quiet bit and the top mantissa bits kept.
        let nan = if mantissa == 0 {
            0
        } else {
            0x0200 | (mantissa >> 13) as u16
        };
        return sign | 0x7c00 | nan;
    }
    let half_exponent = exponent - 127 + 15;
    if half_exponent >= 0x1f {
        return sign | 0x7c00;
    }
    if half_exponent <= 0 {
        // Subnormal half (or zero): shift the implicit-1 mantissa right and round.
        if half_exponent < -10 {
            return sign;
        }
        let full = mantissa | 0x0080_0000;
        let shift = (14 - half_exponent) as u32;
        let half = full >> shift;
        let rest = full & ((1 << shift) - 1);
        let midpoint = 1 << (shift - 1);
        let round = rest > midpoint || (rest == midpoint && half & 1 == 1);
        return sign | (half as u16 + round as u16);
    }
    let half = ((half_exponent as u32) << 10) | (mantissa >> 13);
    let rest = mantissa & 0x1fff;
    let round = rest > 0x1000 || (rest == 0x1000 && half & 1 == 1);
    // A carry out of the mantissa correctly bumps the exponent (up to ∞).
    sign | (half + round as u32) as u16
}

/// Premultiplies one encoded RGBA8 texel by its alpha (r186 premultiplies the encoded values).
const fn premultiply(c: u8, a: u8) -> u8 {
    ((c as u32 * a as u32 + 127) / 255) as u8
}

/// A resident texture.
pub struct TextureSlot {
    /// A six-layer cubemap, never valid as a 2D material map.
    pub cube: bool,
    pub generated: bool,
    pub(crate) mip_views: std::sync::OnceLock<Vec<(wgpu::TextureView, wgpu::BindGroup)>>,
    /// The GPU texture (all mip levels).
    pub texture: wgpu::Texture,
    /// The default view bound by group-2 bind groups.
    pub view: wgpu::TextureView,
    /// Unique id of `texture` (bind groups compare it to detect a re-created texture).
    pub id: u64,
    /// Slots with the same non-zero value share `texture` (see `share_chain`); one of them holds
    /// its `bytes`, the others 0.
    pub share: u64,
    /// Width of level 0 in texels.
    pub width: u32,
    /// Height of level 0 in texels.
    pub height: u32,
    /// Input `TEX_*` format of the last upload.
    pub format: u32,
    /// `TEX_COLOR_SPACE_*` of the last upload.
    pub color_space: u32,
    /// Mip level count (1 without `TEXF_GENERATE_MIPMAPS`).
    pub levels: u32,
    /// D10 bytes of this texture.
    pub bytes: u64,
    /// C# `texture.version` of the last applied record.
    pub version: u32,
    /// Sampler state of the last applied record.
    pub sampler: SamplerKey,
}

impl TextureSlot {
    pub(crate) const fn valid_environment(&self, mapping: u32) -> bool {
        if mapping == 306 {
            !self.cube
                && self.height >= 64
                && self.height.is_power_of_two()
                && self.width
                    == 3 * if self.height < 448 {
                        112
                    } else {
                        self.height / 4
                    }
        } else {
            self.cube == matches!(mapping, 301 | 302)
        }
    }

    /// Creates the GPU texture of a pixel record (mip-mapped textures are render attachments so
    /// `mipmaps.rs` can blit into them).
    fn create(
        device: &wgpu::Device,
        rec: &RaviaThreeTexture,
        format: wgpu::TextureFormat,
        levels: u32,
        gpu_bpp: u32,
        id: u64,
        sampler: SamplerKey,
    ) -> Self {
        let mut usage =
            wgpu::TextureUsages::TEXTURE_BINDING | wgpu::TextureUsages::COPY_DST | TEST_USAGE;
        if levels > 1 {
            usage |= wgpu::TextureUsages::RENDER_ATTACHMENT;
        }
        let texture = device.create_texture(&wgpu::TextureDescriptor {
            label: Some("ravia_three_texture"),
            size: wgpu::Extent3d {
                width: rec.width,
                height: rec.height,
                depth_or_array_layers: 1,
            },
            mip_level_count: levels,
            sample_count: 1,
            dimension: wgpu::TextureDimension::D2,
            format,
            usage,
            view_formats: &[],
        });
        let view = texture.create_view(&wgpu::TextureViewDescriptor::default());
        Self {
            generated: false,
            mip_views: std::sync::OnceLock::new(),
            cube: false,
            texture,
            view,
            id,
            share: 0,
            width: rec.width,
            height: rec.height,
            format: rec.format,
            color_space: rec.color_space,
            levels,
            bytes: texture_bytes(rec.width, rec.height, levels, gpu_bpp),
            version: rec.version,
            sampler,
        }
    }
}

/// Outcome of one texture record.
#[derive(Copy, Clone, Debug, PartialEq, Eq)]
pub struct Applied {
    /// The record was valid and applied.
    pub ok: bool,
    /// The slot's GPU texture was created, replaced or dropped (bind groups referencing the
    /// slot must be rebuilt).
    pub gpu_changed: bool,
}

/// Texture usage added under `cfg(test)` so tests can read texels back.
const TEST_USAGE: wgpu::TextureUsages = if cfg!(test) {
    wgpu::TextureUsages::COPY_SRC
} else {
    wgpu::TextureUsages::empty()
};

/// The texture table of one renderer.
#[derive(Default)]
pub struct Textures {
    #[cfg(test)]
    pub(crate) fail_replacement: bool,
    slots: Vec<Option<TextureSlot>>,
    count: u32,
    bytes: u64,
    next_id: u64,
    /// One-row conversion scratch (≤ 16384 × 8 B), reused across uploads.
    row: Vec<u8>,
    /// Slots uploaded with mipmaps in this submit (generated once by [`Textures::finish`]).
    mip_queue: Vec<u32>,
    mipmaps: Option<MipGenerator>,
}

impl Textures {
    /// Resident GPU textures (slots sharing one count once).
    pub const fn count(&self) -> u32 {
        self.count
    }

    /// D10 bytes of the resident textures.
    pub const fn bytes(&self) -> u64 {
        self.bytes
    }

    /// The resident texture of `slot`.
    pub fn get(&self, slot: u32) -> Option<&TextureSlot> {
        self.get_any(slot).filter(|t| !t.cube)
    }

    pub(crate) fn get_any(&self, slot: u32) -> Option<&TextureSlot> {
        self.slots.get(slot as usize)?.as_ref()
    }

    /// `queue.submit` calls made by the mip generator so far (tests).
    #[cfg(test)]
    pub fn mip_submits(&self) -> u64 {
        self.mipmaps.as_ref().map_or(0, MipGenerator::submits)
    }

    /// Allocates a unique id (textures and the default textures share the sequence).
    pub const fn next_id(&mut self) -> u64 {
        self.next_id += 1;
        self.next_id
    }

    /// Drops every GPU object (device change / reset).
    pub fn drop_gpu(&mut self) {
        self.purge();
        self.mipmaps = None;
    }

    /// Drops every resident texture (purge / D9 export); returns whether any was resident.
    pub fn purge(&mut self) -> bool {
        let any = self.count > 0;
        self.slots.clear();
        self.count = 0;
        self.bytes = 0;
        self.mip_queue.clear();
        any
    }

    /// Applies `RELEASE_TEXTURE`; returns `false` (error) for an out-of-range slot and whether a
    /// texture was dropped.
    pub fn release(&mut self, slot: u32) -> Applied {
        if slot >= MAX_SLOTS {
            return Applied {
                ok: false,
                gpu_changed: false,
            };
        }
        Applied {
            ok: true,
            gpu_changed: self.take(slot),
        }
    }

    fn take(&mut self, slot: u32) -> bool {
        let Some(entry) = self.slots.get_mut(slot as usize) else {
            return false;
        };
        let Some(old) = entry.take() else {
            return false;
        };
        if old.share != 0 {
            // The texture lives on in the slots that share it: one of them takes over its bytes.
            let mut others = self.slots.iter_mut().flatten();
            if let Some(other) = others.find(|s| s.share == old.share) {
                other.bytes += old.bytes;
                return true;
            }
        }
        self.count -= 1;
        self.bytes -= old.bytes;
        true
    }

    /// Applies one texture record (plan F2b §6.2): a state-only record updates the sampler of a
    /// resident texture of the same size and format; a pixel record (re)uploads level 0 and
    /// queues mip generation. An invalid record drops the slot (it samples the default).
    pub fn apply(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        rec: &RaviaThreeTexture,
        data: Option<&[u8]>,
    ) -> Applied {
        if crate::loaders::levels::is_chain(rec.format) {
            return self.apply_chain(device, queue, rec, data);
        }
        let rejected = |s: &mut Self| Applied {
            ok: false,
            gpu_changed: rec.slot < MAX_SLOTS && s.take(rec.slot),
        };
        let max = device.limits().max_texture_dimension_2d;
        let (Some(info), Some(format), Some(sampler), Some(data)) = (
            format_info(rec.format),
            gpu_format(rec.format, rec.color_space),
            SamplerKey::from_record(rec),
            data,
        ) else {
            return rejected(self);
        };
        if rec.slot >= MAX_SLOTS
            || rec.width == 0
            || rec.height == 0
            || rec.width > max
            || rec.height > max
            || rec.flags & !(TEXF_FLIP_Y | TEXF_GENERATE_MIPMAPS | TEXF_PREMULTIPLY_ALPHA) != 0
        {
            return rejected(self);
        }
        let levels = requested_levels(rec);
        if rec.data == 0 && rec.byte_len == 0 {
            // State-only: the resident texture must have the same size, format and mip count.
            let Some(Some(slot)) = self.slots.get_mut(rec.slot as usize) else {
                return rejected(self);
            };
            if slot.width != rec.width
                || slot.height != rec.height
                || slot.format != rec.format
                || slot.color_space != rec.color_space
                || slot.levels != levels
            {
                return rejected(self);
            }
            slot.sampler = sampler;
            slot.version = rec.version;
            return Applied {
                ok: true,
                gpu_changed: false,
            };
        }
        let expected = u64::from(rec.width) * u64::from(rec.height) * u64::from(info.input_bpp);
        if rec.byte_len != expected || data.len() as u64 != expected {
            return rejected(self);
        }
        let index = rec.slot as usize;
        if index >= self.slots.len() {
            self.slots.resize_with(index + 1, || None);
        }
        let reuse = self.slots[index].as_ref().is_some_and(|s| {
            // An explicit chain has no render usage for generated mipmaps, may keep an sRGB view and
            // may be drawn by other slots (see `share_chain`).
            !s.cube
                && !crate::loaders::levels::is_chain(s.format)
                && s.width == rec.width
                && s.height == rec.height
                && s.texture.format() == format
                && s.levels == levels
        });
        let gpu_changed = !reuse;
        if !reuse {
            self.take(rec.slot);
            let id = self.next_id();
            let slot = TextureSlot::create(device, rec, format, levels, info.gpu_bpp, id, sampler);
            self.count += 1;
            self.bytes += slot.bytes;
            self.slots[index] = Some(slot);
        }
        let Some(slot) = self.slots[index].as_mut() else {
            return rejected(self);
        };
        slot.format = rec.format;
        slot.color_space = rec.color_space;
        slot.version = rec.version;
        slot.sampler = sampler;
        write_level0(queue, &slot.texture, rec, info, data, &mut self.row, 0);
        if levels > 1 {
            self.mip_queue.push(rec.slot);
        }
        Applied {
            ok: true,
            gpu_changed,
        }
    }

    /// Generates the mipmaps of the textures uploaded in this submit: one encoder and one
    /// `queue.submit`, after the `write_texture` calls (queue order makes them visible to the
    /// next render).
    pub fn finish(&mut self, device: &wgpu::Device, queue: &wgpu::Queue) {
        if self.mip_queue.is_empty() {
            return;
        }
        let generator = self
            .mipmaps
            .get_or_insert_with(|| MipGenerator::new(device));
        let Self {
            slots, mip_queue, ..
        } = self;
        generator.generate(
            device,
            queue,
            mip_queue
                .iter()
                .filter_map(|&s| slots.get(s as usize)?.as_ref()),
        );
        mip_queue.clear();
    }
}

/// Writes level 0: one `write_texture` for a plain copy, else one per row (reversed order for
/// flipY), converting through the one-row scratch when premultiplying or narrowing `f32`.
fn write_level0(
    queue: &wgpu::Queue,
    texture: &wgpu::Texture,
    rec: &RaviaThreeTexture,
    info: FormatInfo,
    data: &[u8],
    row: &mut Vec<u8>,
    z: u32,
) {
    let flip = rec.flags & TEXF_FLIP_Y != 0;
    let premultiplied = rec.flags & TEXF_PREMULTIPLY_ALPHA != 0 && rec.format == TEX_RGBA8;
    let in_row = (rec.width * info.input_bpp) as usize;
    let out_row = rec.width * info.gpu_bpp;
    let convert = premultiplied || info.convert != Convert::None;
    let write = |bytes: &[u8], y: u32, rows: u32| {
        queue.write_texture(
            wgpu::TexelCopyTextureInfo {
                texture,
                mip_level: 0,
                origin: wgpu::Origin3d { x: 0, y, z },
                aspect: wgpu::TextureAspect::All,
            },
            bytes,
            wgpu::TexelCopyBufferLayout {
                offset: 0,
                bytes_per_row: Some(out_row),
                rows_per_image: Some(rows),
            },
            wgpu::Extent3d {
                width: rec.width,
                height: rows,
                depth_or_array_layers: 1,
            },
        );
    };
    if !flip && !convert {
        write(data, 0, rec.height);
        return;
    }
    for (y, src) in data.chunks_exact(in_row).enumerate() {
        let dst_y = if flip {
            rec.height - 1 - y as u32
        } else {
            y as u32
        };
        if !convert {
            write(src, dst_y, 1);
            continue;
        }
        row.clear();
        if premultiplied {
            row.extend(src.chunks_exact(4).flat_map(|p| {
                [
                    premultiply(p[0], p[3]),
                    premultiply(p[1], p[3]),
                    premultiply(p[2], p[3]),
                    p[3],
                ]
            }));
        } else {
            row.extend(src.chunks_exact(4).flat_map(|f| {
                f32_to_f16_bits(f32::from_le_bytes([f[0], f[1], f[2], f[3]])).to_le_bytes()
            }));
        }
        write(row, dst_y, 1);
    }
}

impl Textures {
    /// Copies the converted level into stable storage. The existing finish pass generates mips.
    pub(crate) fn copy_dynamic(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        rec: &RaviaThreeTexture,
        src: &wgpu::Texture,
    ) -> bool {
        let (Some(format), Some(sampler)) = (
            gpu_format(rec.format, rec.color_space),
            SamplerKey::from_record(rec),
        ) else {
            return false;
        };
        if rec.slot >= MAX_SLOTS
            || rec.format != TEX_RGBA8
            || rec.width != src.width()
            || rec.height != src.height()
            || rec.data != 0
            || rec.byte_len != 0
            || src.format() != format
            || !src.usage().contains(wgpu::TextureUsages::COPY_SRC)
            || rec.flags & !(TEXF_FLIP_Y | TEXF_GENERATE_MIPMAPS | TEXF_PREMULTIPLY_ALPHA) != 0
        {
            return false;
        }
        let levels = requested_levels(rec);
        let index = rec.slot as usize;
        if !self.get(rec.slot).is_some_and(|s| {
            s.width == rec.width
                && s.height == rec.height
                && s.texture.format() == format
                && s.levels == levels
                && !s.cube
                && !s.generated
        }) {
            let id = self.next_id();
            let candidate = crate::shadow_gpu::checked(device, || {
                let target = TextureSlot::create(device, rec, format, levels, 4, id, sampler);
                let mut encoder =
                    device.create_command_encoder(&wgpu::CommandEncoderDescriptor::default());
                encoder.copy_texture_to_texture(
                    src.as_image_copy(),
                    target.texture.as_image_copy(),
                    src.size(),
                );
                queue.submit([encoder.finish()]);
                if levels > 1 {
                    self.mipmaps
                        .get_or_insert_with(|| MipGenerator::new(device))
                        .generate(device, queue, std::iter::once(&target));
                }
                target
            });
            let Some(candidate) = candidate else {
                return false;
            };
            #[cfg(test)]
            if self.fail_replacement {
                return false;
            }
            self.install(rec.slot, candidate);
            return true;
        }
        let Some(s) = self.slots[index].as_mut() else {
            return false;
        };
        let mut encoder = device.create_command_encoder(&wgpu::CommandEncoderDescriptor {
            label: Some("three dynamic publish"),
        });
        encoder.copy_texture_to_texture(src.as_image_copy(), s.texture.as_image_copy(), src.size());
        queue.submit([encoder.finish()]);
        s.sampler = sampler;
        s.version = rec.version;
        if levels > 1 {
            self.mip_queue.push(rec.slot);
        }
        true
    }
}

impl Textures {
    pub(crate) fn install(&mut self, slot: u32, candidate: TextureSlot) {
        let index = slot as usize;
        if index >= self.slots.len() {
            self.slots.resize_with(index + 1, || None);
        }
        self.take(slot);
        self.count += 1;
        self.bytes += candidate.bytes;
        self.slots[index] = Some(candidate);
    }

    fn update_cube_sampler(
        &mut self,
        rec: &RaviaThreeTexture,
        format: wgpu::TextureFormat,
        sampler: SamplerKey,
        levels: u32,
    ) -> bool {
        let Some(Some(s)) = self.slots.get_mut(rec.slot as usize) else {
            return false;
        };
        if !s.cube || s.width != rec.width || s.texture.format() != format || s.levels != levels {
            return false;
        }
        s.sampler = sampler;
        s.version = rec.version;
        true
    }
    pub(crate) fn upload_cube(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        input: &crate::FrameInput<'_>,
        row: &crate::environment_abi::Record,
    ) -> bool {
        let Some(faces) = input.textures.get(row.a as usize..row.cube_end()) else {
            return false;
        };
        let Some(rec) = faces.first() else {
            return false;
        };
        let (Some(info), Some(format), Some(sampler)) = (
            format_info(rec.format),
            gpu_format(rec.format, rec.color_space),
            SamplerKey::from_record(rec),
        ) else {
            return false;
        };
        if !matches!(rec.format, TEX_RGBA8 | TEX_RGBA16F)
            || rec.width > device.limits().max_texture_dimension_2d
            || rec.flags & !(TEXF_FLIP_Y | TEXF_GENERATE_MIPMAPS | TEXF_PREMULTIPLY_ALPHA) != 0
        {
            return false;
        }
        let levels = requested_levels(rec);
        if row.flags == 1 {
            return self.update_cube_sampler(rec, format, sampler, levels);
        }
        let expected = rec.width as usize * rec.height as usize * info.input_bpp as usize;
        if faces
            .iter()
            .any(|f| input.texture_bytes(f).is_none_or(|d| d.len() != expected))
        {
            return false;
        }
        let candidate = crate::shadow_gpu::checked(device, || {
            let texture = device.create_texture(&wgpu::TextureDescriptor {
                label: Some("three cube"),
                size: wgpu::Extent3d {
                    width: rec.width,
                    height: rec.height,
                    depth_or_array_layers: 6,
                },
                mip_level_count: levels,
                sample_count: 1,
                dimension: wgpu::TextureDimension::D2,
                format,
                usage: wgpu::TextureUsages::TEXTURE_BINDING
                    | wgpu::TextureUsages::COPY_DST
                    | wgpu::TextureUsages::RENDER_ATTACHMENT
                    | TEST_USAGE,
                view_formats: &[],
            });
            for (layer, face) in faces.iter().enumerate() {
                let data = input.texture_bytes(face)?;
                write_level0(
                    queue,
                    &texture,
                    face,
                    info,
                    data,
                    &mut self.row,
                    layer as u32,
                );
            }
            let view = texture.create_view(&wgpu::TextureViewDescriptor {
                dimension: Some(wgpu::TextureViewDimension::Cube),
                ..Default::default()
            });
            let id = self.next_id();
            let candidate = TextureSlot {
                texture,
                view,
                generated: false,
                mip_views: std::sync::OnceLock::new(),
                cube: true,
                id,
                share: 0,
                width: rec.width,
                height: rec.height,
                format: rec.format,
                color_space: rec.color_space,
                levels,
                bytes: 6 * texture_bytes(rec.width, rec.height, levels, info.gpu_bpp),
                version: rec.version,
                sampler,
            };
            if levels > 1 {
                self.mipmaps
                    .get_or_insert_with(|| MipGenerator::new(device))
                    .generate(device, queue, std::iter::once(&candidate));
            } else {
                queue.submit([]);
            }
            Some(candidate)
        });
        let Some(Some(candidate)) = candidate else {
            return false;
        };
        #[cfg(test)]
        if self.fail_replacement {
            return false;
        }
        self.install(row.slot, candidate);
        true
    }
}
