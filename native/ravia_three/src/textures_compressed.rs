//! Precompressed chain uploads (plan F3a-3 K5/K6/K14/K15): formats 7–10 are validated before the
//! data is read, created with their other sRGB variant as a view format, and written level by level
//! with physical (block-rounded) extents. A state-only record inherits the resident size, format and
//! level count; a colour-space change re-views the resident texture instead of re-uploading it.
//! A shared record gives a slot its own view of the texture another slot already holds.

use super::{Applied, SamplerKey, TextureSlot, Textures, TEST_USAGE};
use crate::abi::{
    RaviaThreeTexture, TEXF_SHARE, TEX_ASTC4X4, TEX_BC7, TEX_COLOR_SPACE_LINEAR,
    TEX_COLOR_SPACE_SRGB, TEX_ETC2_RGBA8, TEX_RGBA8_CHAIN,
};
use crate::loaders::levels::{is_block, layout, levels_for, physical};
use crate::resources::MAX_SLOTS;

/// `(linear, sRGB, required feature)` of a chain format; `None` for another format.
#[must_use]
const fn chain_format(
    format: u32,
) -> Option<(wgpu::TextureFormat, wgpu::TextureFormat, wgpu::Features)> {
    use wgpu::{AstcBlock, AstcChannel, Features, TextureFormat as F};
    Some(match format {
        TEX_ASTC4X4 => (
            F::Astc {
                block: AstcBlock::B4x4,
                channel: AstcChannel::Unorm,
            },
            F::Astc {
                block: AstcBlock::B4x4,
                channel: AstcChannel::UnormSrgb,
            },
            Features::TEXTURE_COMPRESSION_ASTC,
        ),
        TEX_BC7 => (
            F::Bc7RgbaUnorm,
            F::Bc7RgbaUnormSrgb,
            Features::TEXTURE_COMPRESSION_BC,
        ),
        TEX_ETC2_RGBA8 => (
            F::Etc2Rgba8Unorm,
            F::Etc2Rgba8UnormSrgb,
            Features::TEXTURE_COMPRESSION_ETC2,
        ),
        TEX_RGBA8_CHAIN => (F::Rgba8Unorm, F::Rgba8UnormSrgb, Features::empty()),
        _ => return None,
    })
}

/// The view format of a chain record's colour space (`None` for an unknown colour space).
const fn view_format(
    linear: wgpu::TextureFormat,
    srgb: wgpu::TextureFormat,
    color_space: u32,
) -> Option<wgpu::TextureFormat> {
    match color_space {
        TEX_COLOR_SPACE_LINEAR => Some(linear),
        TEX_COLOR_SPACE_SRGB => Some(srgb),
        _ => None,
    }
}

fn view_of(texture: &wgpu::Texture, format: wgpu::TextureFormat) -> wgpu::TextureView {
    texture.create_view(&wgpu::TextureViewDescriptor {
        format: Some(format),
        ..Default::default()
    })
}

/// The GPU texture of a chain: linear, with the sRGB variant as a view format.
fn create_chain(
    device: &wgpu::Device,
    rec: &RaviaThreeTexture,
    levels: u32,
    linear: wgpu::TextureFormat,
    srgb: wgpu::TextureFormat,
) -> wgpu::Texture {
    device.create_texture(&wgpu::TextureDescriptor {
        label: Some("ravia_three_compressed_texture"),
        size: wgpu::Extent3d {
            width: rec.width,
            height: rec.height,
            depth_or_array_layers: 1,
        },
        mip_level_count: levels,
        sample_count: 1,
        dimension: wgpu::TextureDimension::D2,
        format: linear,
        usage: wgpu::TextureUsages::TEXTURE_BINDING | wgpu::TextureUsages::COPY_DST | TEST_USAGE,
        view_formats: &[srgb],
    })
}

impl Textures {
    /// Applies a record of format 7–10 (see the module docs). Invalid or unsupported records drop
    /// the slot (it samples the default), as other formats do.
    pub(crate) fn apply_chain(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        rec: &RaviaThreeTexture,
        data: Option<&[u8]>,
    ) -> Applied {
        let rejected = |s: &mut Self| Applied {
            ok: false,
            gpu_changed: rec.slot < MAX_SLOTS && s.take(rec.slot),
        };
        let max = device.limits().max_texture_dimension_2d;
        let (Some((linear, srgb, feature)), Some(sampler), Some(data)) =
            (chain_format(rec.format), SamplerKey::from_record(rec), data)
        else {
            return rejected(self);
        };
        let Some(format) = view_format(linear, srgb, rec.color_space) else {
            return rejected(self);
        };
        if rec.slot >= MAX_SLOTS
            || rec.flags & !TEXF_SHARE != 0
            || rec.width == 0
            || rec.height == 0
            || rec.width > max
            || rec.height > max
            || !device.features().contains(feature)
            || (is_block(rec.format)
                && (!rec.width.is_multiple_of(4) || !rec.height.is_multiple_of(4)))
        {
            return rejected(self);
        }
        if rec.flags & TEXF_SHARE != 0 {
            return self.share_chain(rec, sampler, format, rejected);
        }
        if rec.data == 0 && rec.byte_len == 0 {
            return self.chain_state(rec, sampler, format, rejected);
        }
        let Some(levels) = levels_for(rec.format, rec.width, rec.height, rec.byte_len) else {
            return rejected(self);
        };
        if data.len() as u64 != rec.byte_len {
            return rejected(self);
        }
        let index = rec.slot as usize;
        let reuse = self.get(rec.slot).is_some_and(|s| {
            // Writing into a shared texture would change the slots that still draw it.
            !s.generated
                && s.share == 0
                && s.format == rec.format
                && s.width == rec.width
                && s.height == rec.height
                && s.levels == levels
        });
        let gpu_changed = !reuse;
        if !reuse {
            let id = self.next_id();
            let candidate = crate::shadow_gpu::checked(device, || {
                let texture = create_chain(device, rec, levels, linear, srgb);
                let view = view_of(&texture, format);
                TextureSlot {
                    cube: false,
                    generated: false,
                    mip_views: std::sync::OnceLock::new(),
                    texture,
                    view,
                    id,
                    share: 0,
                    width: rec.width,
                    height: rec.height,
                    format: rec.format,
                    color_space: rec.color_space,
                    levels,
                    bytes: rec.byte_len,
                    version: rec.version,
                    sampler,
                }
            });
            let Some(candidate) = candidate else {
                return rejected(self);
            };
            self.install(rec.slot, candidate);
        }
        let Some(slot) = self.slots[index].as_mut() else {
            return rejected(self);
        };
        let viewed = slot.color_space != rec.color_space;
        if viewed {
            slot.view = view_of(&slot.texture, format);
            slot.color_space = rec.color_space;
        }
        slot.version = rec.version;
        slot.sampler = sampler;
        write_chain(queue, &slot.texture, rec, levels, data);
        Applied {
            ok: true,
            gpu_changed: gpu_changed || viewed,
        }
    }

    /// Shared record (K14): the slot gets its own view and sampler of the chain resident in slot
    /// `rec.data`, which must have the record's format and size.
    fn share_chain(
        &mut self,
        rec: &RaviaThreeTexture,
        sampler: SamplerKey,
        format: wgpu::TextureFormat,
        rejected: impl Fn(&mut Self) -> Applied,
    ) -> Applied {
        let id = self.next_id();
        let source = u32::try_from(rec.data).unwrap_or(MAX_SLOTS);
        let Some(Some(from)) = self.slots.get_mut(source as usize) else {
            return rejected(self);
        };
        if source == rec.slot
            || rec.byte_len != 0
            || from.cube
            || from.generated
            || from.format != rec.format
            || from.width != rec.width
            || from.height != rec.height
        {
            return rejected(self);
        }
        if from.share == 0 {
            from.share = from.id;
        }
        let candidate = TextureSlot {
            cube: false,
            generated: false,
            mip_views: std::sync::OnceLock::new(),
            texture: from.texture.clone(),
            view: view_of(&from.texture, format),
            id,
            share: from.share,
            width: from.width,
            height: from.height,
            format: from.format,
            color_space: rec.color_space,
            levels: from.levels,
            bytes: 0,
            version: rec.version,
            sampler,
        };
        self.install(rec.slot, candidate);
        // `install` counted a texture, and this one was counted with its first slot.
        self.count -= 1;
        Applied {
            ok: true,
            gpu_changed: true,
        }
    }

    /// State-only chain record: inherits the resident size, format and levels (K15); a colour
    /// space change creates the other view of the same texture (K14) and rebuilds bind groups.
    fn chain_state(
        &mut self,
        rec: &RaviaThreeTexture,
        sampler: SamplerKey,
        format: wgpu::TextureFormat,
        rejected: impl Fn(&mut Self) -> Applied,
    ) -> Applied {
        let Some(Some(slot)) = self.slots.get_mut(rec.slot as usize) else {
            return rejected(self);
        };
        if slot.cube
            || slot.generated
            || slot.format != rec.format
            || slot.width != rec.width
            || slot.height != rec.height
        {
            return rejected(self);
        }
        let viewed = slot.color_space != rec.color_space;
        if viewed {
            slot.view = view_of(&slot.texture, format);
            slot.color_space = rec.color_space;
        }
        slot.sampler = sampler;
        slot.version = rec.version;
        Applied {
            ok: true,
            gpu_changed: viewed,
        }
    }
}

/// Writes every resident level: one `write_texture` per level with its physical extent.
fn write_chain(
    queue: &wgpu::Queue,
    texture: &wgpu::Texture,
    rec: &RaviaThreeTexture,
    levels: u32,
    data: &[u8],
) {
    let mut offset = 0_usize;
    for level in 0..levels {
        let (w, h) = physical(rec.format, rec.width, rec.height, level);
        let (row, rows) = layout(rec.format, rec.width, rec.height, level);
        let size = row as usize * rows as usize;
        let Some(bytes) = data.get(offset..offset + size) else {
            return;
        };
        queue.write_texture(
            wgpu::TexelCopyTextureInfo {
                texture,
                mip_level: level,
                origin: wgpu::Origin3d::ZERO,
                aspect: wgpu::TextureAspect::All,
            },
            bytes,
            wgpu::TexelCopyBufferLayout {
                offset: 0,
                bytes_per_row: Some(row),
                rows_per_image: Some(rows),
            },
            wgpu::Extent3d {
                width: w,
                height: h,
                depth_or_array_layers: 1,
            },
        );
        offset += size;
    }
}

impl crate::Renderer {
    /// Sampling capabilities for precompressed chains (plan F3a-3 K7/K9): bits 0 ASTC 4×4, 1 BC7,
    /// 2 ETC2 RGBA8 and 3 RGBA8 (always), with the resync epoch they belong to. Before a device is
    /// cached only RGBA8 is reported; the epoch moves with every device change.
    #[must_use]
    pub fn asset_caps(&self) -> (u32, u32) {
        use crate::loaders::ktx2::{CAP_ASTC, CAP_BC7, CAP_ETC2, CAP_RGBA8};
        let mut mask = CAP_RGBA8;
        if let Some(gpu) = &self.gpu {
            let features = gpu.device.features();
            for (feature, bit) in [
                (wgpu::Features::TEXTURE_COMPRESSION_ASTC, CAP_ASTC),
                (wgpu::Features::TEXTURE_COMPRESSION_BC, CAP_BC7),
                (wgpu::Features::TEXTURE_COMPRESSION_ETC2, CAP_ETC2),
            ] {
                if features.contains(feature) {
                    mask |= bit;
                }
            }
        }
        (mask, self.resync_epoch())
    }
}
