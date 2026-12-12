//! Block-ceil compressed (`BC7`, `ASTC 4×4 / 6×6 / 8×8`) Tier-2 standalone GPU upload with
//! cropped UV rectangles and zero-reallocation in-place `RGBA8` updates for animated images.

use crate::abi::RaviaCompressedTextureFormat;
use crate::image_cache::{ImagePixelFormat, ImageStagingStore};
use crate::image_compressed::block_dimensions;

use super::image_atlas::{ContextImageKey, ImageGpuCache, StandaloneEntry};

/// Bitmask bit `0`: `wgpu::Features::TEXTURE_COMPRESSION_BC` (`BC7`) supported on active GPU.
pub const COMPRESSED_MASK_BC7: u32 = 1 << 0;

/// Bitmask bit `1`: `wgpu::Features::TEXTURE_COMPRESSION_ASTC` (`ASTC 4×4/6×6/8×8`) supported on active GPU.
pub const COMPRESSED_MASK_ASTC: u32 = 1 << 1;

/// Returns a bitmask of compressed GPU formats supported by `features`.
#[must_use]
pub const fn compressed_format_mask_from_features(features: wgpu::Features) -> u32 {
    let mut mask = 0_u32;
    if features.contains(wgpu::Features::TEXTURE_COMPRESSION_BC) {
        mask |= COMPRESSED_MASK_BC7;
    }
    if features.contains(wgpu::Features::TEXTURE_COMPRESSION_ASTC) {
        mask |= COMPRESSED_MASK_ASTC;
    }
    mask
}

/// Outcome of a GPU standalone or compressed upload attempt, distinguishing permanent device/asset
/// incompatibility from transient same-frame budget pressure.
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub(super) enum UploadOutcome {
    /// Texture uploaded or updated in place cleanly.
    Uploaded,
    /// Upload skipped due to transient same-frame budget pressure; safe for C# to retry.
    TransientEvicted,
    /// Upload permanently rejected (unsupported GPU format, oversized dims, or exceeds total budget).
    PermanentFailed,
}

impl ImageGpuCache {
    /// Updates an existing matching-size `Rgba8` standalone texture in place (`0` texture
    /// allocations, `0` bind-group rebuilds) or allocates a new `Rgba8` / compressed (`BC7`/`ASTC`)
    /// Tier-2 standalone texture with block-ceil dimensions and cropped `uv_rect`.
    #[allow(clippy::too_many_arguments)]
    pub(super) fn upload_or_update_standalone_entry(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        standalone_layout: &wgpu::BindGroupLayout,
        store: &mut ImageStagingStore,
        key: ContextImageKey,
        nat_w: u32,
        nat_h: u32,
        dec_w: u32,
        dec_h: u32,
        phys_w: u32,
        phys_h: u32,
        pixel_format: ImagePixelFormat,
        bytes: &[u8],
        current_frame: u64,
    ) -> (UploadOutcome, bool) {
        if pixel_format == ImagePixelFormat::Rgba8 {
            if let Some(existing) = self.standalone_textures.get_mut(&key) {
                if existing.pixel_format == ImagePixelFormat::Rgba8
                    && existing.phys_width == dec_w
                    && existing.phys_height == dec_h
                {
                    write_rgba8_full(queue, &existing.texture, dec_w, dec_h, bytes);
                    existing.natural_width = nat_w;
                    existing.natural_height = nat_h;
                    existing.last_used_frame = current_frame;
                    return (UploadOutcome::Uploaded, false);
                }
            }
            let byte_size = u64::from(dec_w) * u64::from(dec_h) * 4;
            if byte_size > self.budget_bytes {
                return (UploadOutcome::PermanentFailed, false);
            }
            // Replace or allocate new standalone RGBA8 texture.
            self.remove_entry_without_eviction_record(key);
            let (ok, recreated) = self.upload_standalone(
                device,
                queue,
                standalone_layout,
                store,
                key,
                nat_w,
                nat_h,
                dec_w,
                dec_h,
                bytes,
                current_frame,
            );
            let outcome = if ok {
                UploadOutcome::Uploaded
            } else {
                UploadOutcome::TransientEvicted
            };
            return (outcome, recreated);
        }

        self.upload_compressed_standalone(
            device,
            queue,
            standalone_layout,
            store,
            key,
            nat_w,
            nat_h,
            dec_w,
            dec_h,
            phys_w,
            phys_h,
            pixel_format,
            bytes,
            current_frame,
        )
    }

    #[allow(clippy::too_many_arguments, clippy::too_many_lines)]
    fn upload_compressed_standalone(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        standalone_layout: &wgpu::BindGroupLayout,
        store: &mut ImageStagingStore,
        key: ContextImageKey,
        nat_w: u32,
        nat_h: u32,
        dec_w: u32,
        dec_h: u32,
        phys_w: u32,
        phys_h: u32,
        format: RaviaCompressedTextureFormat,
        block_bytes: &[u8],
        current_frame: u64,
    ) -> (UploadOutcome, bool) {
        let Some((wgpu_format, required_feature)) = map_wgpu_compressed_format(format) else {
            return (UploadOutcome::PermanentFailed, false);
        };
        if !device.features().contains(required_feature) {
            return (UploadOutcome::PermanentFailed, false);
        }
        let (bw, bh) = block_dimensions(format);
        if phys_w == 0
            || phys_h == 0
            || phys_w > self.max_texture_dim
            || phys_h > self.max_texture_dim
            || !phys_w.is_multiple_of(bw)
            || !phys_h.is_multiple_of(bh)
        {
            return (UploadOutcome::PermanentFailed, false);
        }
        let blocks_x = phys_w / bw;
        let blocks_y = phys_h / bh;
        let expected_bytes = (blocks_x as usize)
            .saturating_mul(blocks_y as usize)
            .saturating_mul(16);
        if block_bytes.len() < expected_bytes {
            return (UploadOutcome::PermanentFailed, false);
        }

        self.remove_entry_without_eviction_record(key);
        let byte_size = expected_bytes as u64;
        if byte_size > self.budget_bytes {
            return (UploadOutcome::PermanentFailed, false);
        }
        let atlas_recreated = self.evict_for_budget(
            device,
            queue,
            byte_size,
            current_frame,
            key.context_id,
            store,
        );
        if self.resident_bytes().saturating_add(byte_size) > self.budget_bytes {
            return (UploadOutcome::TransientEvicted, atlas_recreated);
        }

        let texture = device.create_texture(&wgpu::TextureDescriptor {
            label: Some("ravia_image_compressed_standalone"),
            size: wgpu::Extent3d {
                width: phys_w,
                height: phys_h,
                depth_or_array_layers: 1,
            },
            mip_level_count: 1,
            sample_count: 1,
            dimension: wgpu::TextureDimension::D2,
            format: wgpu_format,
            usage: wgpu::TextureUsages::TEXTURE_BINDING | wgpu::TextureUsages::COPY_DST,
            view_formats: &[],
        });
        queue.write_texture(
            wgpu::TexelCopyTextureInfo {
                texture: &texture,
                mip_level: 0,
                origin: wgpu::Origin3d::ZERO,
                aspect: wgpu::TextureAspect::All,
            },
            &block_bytes[..expected_bytes],
            wgpu::TexelCopyBufferLayout {
                offset: 0,
                bytes_per_row: Some(blocks_x * 16),
                rows_per_image: Some(blocks_y),
            },
            wgpu::Extent3d {
                width: phys_w,
                height: phys_h,
                depth_or_array_layers: 1,
            },
        );
        let view = texture.create_view(&wgpu::TextureViewDescriptor::default());
        let bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("ravia_image_compressed_bg"),
            layout: standalone_layout,
            entries: &[wgpu::BindGroupEntry {
                binding: 0,
                resource: wgpu::BindingResource::TextureView(&view),
            }],
        });

        let u_max = (dec_w as f32 / phys_w as f32).clamp(0.0, 1.0);
        let v_max = (dec_h as f32 / phys_h as f32).clamp(0.0, 1.0);
        self.standalone_bytes = self.standalone_bytes.saturating_add(byte_size);
        self.standalone_textures.insert(
            key,
            StandaloneEntry {
                texture,
                bind_group,
                natural_width: nat_w,
                natural_height: nat_h,
                phys_width: phys_w,
                phys_height: phys_h,
                pixel_format: format,
                uv_rect: [0.0, 0.0, u_max, v_max],
                byte_size,
                last_used_frame: current_frame,
            },
        );
        (UploadOutcome::Uploaded, atlas_recreated)
    }
}

const fn map_wgpu_compressed_format(
    format: RaviaCompressedTextureFormat,
) -> Option<(wgpu::TextureFormat, wgpu::Features)> {
    match format {
        RaviaCompressedTextureFormat::Rgba8 => None,
        RaviaCompressedTextureFormat::Bc7 => Some((
            wgpu::TextureFormat::Bc7RgbaUnorm,
            wgpu::Features::TEXTURE_COMPRESSION_BC,
        )),
        RaviaCompressedTextureFormat::Astc4x4 => Some((
            wgpu::TextureFormat::Astc {
                block: wgpu::AstcBlock::B4x4,
                channel: wgpu::AstcChannel::Unorm,
            },
            wgpu::Features::TEXTURE_COMPRESSION_ASTC,
        )),
        RaviaCompressedTextureFormat::Astc6x6 => Some((
            wgpu::TextureFormat::Astc {
                block: wgpu::AstcBlock::B6x6,
                channel: wgpu::AstcChannel::Unorm,
            },
            wgpu::Features::TEXTURE_COMPRESSION_ASTC,
        )),
        RaviaCompressedTextureFormat::Astc8x8 => Some((
            wgpu::TextureFormat::Astc {
                block: wgpu::AstcBlock::B8x8,
                channel: wgpu::AstcChannel::Unorm,
            },
            wgpu::Features::TEXTURE_COMPRESSION_ASTC,
        )),
    }
}

pub(super) fn create_rgba8_texture(
    device: &wgpu::Device,
    width: u32,
    height: u32,
    label: &str,
    copy_src: bool,
) -> wgpu::Texture {
    let mut usage = wgpu::TextureUsages::TEXTURE_BINDING | wgpu::TextureUsages::COPY_DST;
    if copy_src {
        usage |= wgpu::TextureUsages::COPY_SRC;
    }
    device.create_texture(&wgpu::TextureDescriptor {
        label: Some(label),
        size: wgpu::Extent3d {
            width,
            height,
            depth_or_array_layers: 1,
        },
        mip_level_count: 1,
        sample_count: 1,
        dimension: wgpu::TextureDimension::D2,
        format: wgpu::TextureFormat::Rgba8Unorm,
        usage,
        view_formats: &[],
    })
}

pub(super) fn write_rgba8_full(
    queue: &wgpu::Queue,
    texture: &wgpu::Texture,
    width: u32,
    height: u32,
    rgba: &[u8],
) {
    queue.write_texture(
        wgpu::TexelCopyTextureInfo {
            texture,
            mip_level: 0,
            origin: wgpu::Origin3d::ZERO,
            aspect: wgpu::TextureAspect::All,
        },
        rgba,
        wgpu::TexelCopyBufferLayout {
            offset: 0,
            bytes_per_row: Some(width * 4),
            rows_per_image: Some(height),
        },
        wgpu::Extent3d {
            width,
            height,
            depth_or_array_layers: 1,
        },
    );
}
