//! GPU block-compressed texture parsers (`KTX2` and `DDS` `DX10`) for `BC7` and
//! `ASTC 4×4 / 6×6 / 8×8` with block-ceil physical dimensions and cropped UV rectangles.

use crate::image_decode::{MAX_DECODED_BYTES, MAX_IMAGE_DIMENSION};
use ravia_frame::abi::{RaviaCompressedImageInfo, RaviaCompressedTextureFormat, RaviaStatus};

/// Twelve-byte KTX2 file identifier (`«KTX 20»\r\n\x1A\n`).
pub const KTX2_MAGIC: [u8; 12] = [
    0xAB, 0x4B, 0x54, 0x58, 0x20, 0x32, 0x30, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A,
];

/// Four-byte DDS file identifier (`"DDS "`).
pub const DDS_MAGIC: [u8; 4] = *b"DDS ";

/// Decoded mip-0 GPU block-compressed texture payload ready for direct Tier-2 upload.
#[derive(Debug)]
pub struct DecodedCompressedImage {
    /// Logical unpadded width in pixels.
    pub natural_width: u32,
    /// Logical unpadded height in pixels.
    pub natural_height: u32,
    /// Block-aligned physical GPU texture width (`ceil(natural_width / bw) * bw`).
    pub physical_width: u32,
    /// Block-aligned physical GPU texture height (`ceil(natural_height / bh) * bh`).
    pub physical_height: u32,
    /// Compressed GPU block format (`Bc7`, `Astc4x4`, `Astc6x6`, `Astc8x8`).
    pub format: RaviaCompressedTextureFormat,
    /// Mip-0 compressed block bytes (`(phys_w / bw) * (phys_h / bh) * 16` bytes).
    pub block_bytes: Vec<u8>,
}

impl DecodedCompressedImage {
    /// Returns blittable metadata for FFI callers.
    #[must_use]
    pub const fn info(&self) -> RaviaCompressedImageInfo {
        RaviaCompressedImageInfo {
            natural_width: self.natural_width,
            natural_height: self.natural_height,
            physical_width: self.physical_width,
            physical_height: self.physical_height,
            format: self.format as u32,
        }
    }
}

/// Returns `(block_width, block_height)` in texels for a compressed format (`(1, 1)` for RGBA8).
#[must_use]
pub const fn block_dimensions(format: RaviaCompressedTextureFormat) -> (u32, u32) {
    match format {
        RaviaCompressedTextureFormat::Rgba8 => (1, 1),
        RaviaCompressedTextureFormat::Bc7 | RaviaCompressedTextureFormat::Astc4x4 => (4, 4),
        RaviaCompressedTextureFormat::Astc6x6 => (6, 6),
        RaviaCompressedTextureFormat::Astc8x8 => (8, 8),
    }
}

/// Fast header sniffer returning `true` for KTX2 or DDS payloads.
#[must_use]
pub fn is_compressed_texture_payload(encoded: &[u8]) -> bool {
    (encoded.len() >= 12 && encoded[..12] == KTX2_MAGIC)
        || (encoded.len() >= 4 && encoded[..4] == DDS_MAGIC)
}

/// Parses a KTX2 or DDS (`DX10`) container into a block-aligned [`DecodedCompressedImage`].
///
/// Maps both `*UNORM*` and `*SRGB*` variants to Ravia's Unorm texture pipeline so colors match
/// straight-alpha RGBA8 rendering.
///
/// # Errors
/// Returns [`RaviaStatus::UnsupportedFormat`] for unsupported block formats/supercompression,
/// [`RaviaStatus::ImageTooLarge`] for oversized dimensions/payloads, or
/// [`RaviaStatus::ImageDecodeFailed`] for truncated/malformed containers.
pub fn decode_compressed_texture(encoded: &[u8]) -> Result<DecodedCompressedImage, RaviaStatus> {
    if encoded.len() >= 12 && encoded[..12] == KTX2_MAGIC {
        return parse_ktx2(encoded);
    }
    if encoded.len() >= 4 && encoded[..4] == DDS_MAGIC {
        return parse_dds(encoded);
    }
    Err(RaviaStatus::UnsupportedFormat)
}

fn parse_ktx2(data: &[u8]) -> Result<DecodedCompressedImage, RaviaStatus> {
    // KTX2 header is 80 bytes followed by `max(1, levelCount)` × 24-byte level index entries.
    if data.len() < 80 + 24 {
        return Err(RaviaStatus::ImageDecodeFailed);
    }
    let vk_format = read_u32_le(data, 12);
    let pixel_width = read_u32_le(data, 20);
    let pixel_height = read_u32_le(data, 24).max(1);
    let supercompression = read_u32_le(data, 44);
    if supercompression != 0 {
        return Err(RaviaStatus::UnsupportedFormat);
    }
    let format = map_vk_format(vk_format)?;
    let (phys_w, phys_h, expected_bytes) =
        compute_block_aligned_layout(pixel_width, pixel_height, format)?;

    let level0_offset =
        usize::try_from(read_u64_le(data, 80)).map_err(|_| RaviaStatus::ImageDecodeFailed)?;
    let level0_length =
        usize::try_from(read_u64_le(data, 88)).map_err(|_| RaviaStatus::ImageDecodeFailed)?;
    if level0_length < expected_bytes || level0_length > MAX_DECODED_BYTES {
        return Err(RaviaStatus::ImageDecodeFailed);
    }
    let end = level0_offset
        .checked_add(expected_bytes)
        .ok_or(RaviaStatus::ImageDecodeFailed)?;
    if end > data.len() {
        return Err(RaviaStatus::ImageDecodeFailed);
    }

    Ok(DecodedCompressedImage {
        natural_width: pixel_width,
        natural_height: pixel_height,
        physical_width: phys_w,
        physical_height: phys_h,
        format,
        block_bytes: data[level0_offset..end].to_vec(),
    })
}

fn parse_dds(data: &[u8]) -> Result<DecodedCompressedImage, RaviaStatus> {
    // 4-byte magic + 124-byte DDS_HEADER + 20-byte DDS_HEADER_DXT10 = 148 bytes.
    if data.len() < 148 {
        return Err(RaviaStatus::ImageDecodeFailed);
    }
    let header_size = read_u32_le(data, 4);
    if header_size != 124 {
        return Err(RaviaStatus::ImageDecodeFailed);
    }
    let height = read_u32_le(data, 12);
    let width = read_u32_le(data, 16);
    let pf_fourcc = &data[84..88];
    if pf_fourcc != b"DX10" {
        return Err(RaviaStatus::UnsupportedFormat);
    }
    let dxgi_format = read_u32_le(data, 128);
    let format = map_dxgi_format(dxgi_format)?;
    let (phys_w, phys_h, expected_bytes) = compute_block_aligned_layout(width, height, format)?;

    let end = 148_usize
        .checked_add(expected_bytes)
        .ok_or(RaviaStatus::ImageDecodeFailed)?;
    if end > data.len() {
        return Err(RaviaStatus::ImageDecodeFailed);
    }

    Ok(DecodedCompressedImage {
        natural_width: width,
        natural_height: height,
        physical_width: phys_w,
        physical_height: phys_h,
        format,
        block_bytes: data[148..end].to_vec(),
    })
}

fn compute_block_aligned_layout(
    width: u32,
    height: u32,
    format: RaviaCompressedTextureFormat,
) -> Result<(u32, u32, usize), RaviaStatus> {
    if width == 0 || height == 0 {
        return Err(RaviaStatus::ImageDecodeFailed);
    }
    if width > MAX_IMAGE_DIMENSION || height > MAX_IMAGE_DIMENSION {
        return Err(RaviaStatus::ImageTooLarge);
    }
    let (bw, bh) = block_dimensions(format);
    let blocks_x = width.div_ceil(bw);
    let blocks_y = height.div_ceil(bh);
    let phys_w = blocks_x.checked_mul(bw).ok_or(RaviaStatus::ImageTooLarge)?;
    let phys_h = blocks_y.checked_mul(bh).ok_or(RaviaStatus::ImageTooLarge)?;
    if phys_w > MAX_IMAGE_DIMENSION || phys_h > MAX_IMAGE_DIMENSION {
        return Err(RaviaStatus::ImageTooLarge);
    }
    let expected_bytes = (blocks_x as usize)
        .checked_mul(blocks_y as usize)
        .and_then(|b| b.checked_mul(16))
        .ok_or(RaviaStatus::ImageTooLarge)?;
    if expected_bytes > MAX_DECODED_BYTES {
        return Err(RaviaStatus::ImageTooLarge);
    }
    Ok((phys_w, phys_h, expected_bytes))
}

const fn map_vk_format(vk_format: u32) -> Result<RaviaCompressedTextureFormat, RaviaStatus> {
    match vk_format {
        145 | 146 => Ok(RaviaCompressedTextureFormat::Bc7),
        157 | 158 => Ok(RaviaCompressedTextureFormat::Astc4x4),
        165 | 166 => Ok(RaviaCompressedTextureFormat::Astc6x6),
        171 | 172 => Ok(RaviaCompressedTextureFormat::Astc8x8),
        _ => Err(RaviaStatus::UnsupportedFormat),
    }
}

const fn map_dxgi_format(dxgi_format: u32) -> Result<RaviaCompressedTextureFormat, RaviaStatus> {
    match dxgi_format {
        98 | 99 => Ok(RaviaCompressedTextureFormat::Bc7),
        134 | 135 => Ok(RaviaCompressedTextureFormat::Astc4x4),
        150 | 151 => Ok(RaviaCompressedTextureFormat::Astc6x6),
        166 | 167 => Ok(RaviaCompressedTextureFormat::Astc8x8),
        _ => Err(RaviaStatus::UnsupportedFormat),
    }
}

#[inline]
fn read_u32_le(data: &[u8], offset: usize) -> u32 {
    u32::from_le_bytes([
        data[offset],
        data[offset + 1],
        data[offset + 2],
        data[offset + 3],
    ])
}

#[inline]
fn read_u64_le(data: &[u8], offset: usize) -> u64 {
    u64::from_le_bytes([
        data[offset],
        data[offset + 1],
        data[offset + 2],
        data[offset + 3],
        data[offset + 4],
        data[offset + 5],
        data[offset + 6],
        data[offset + 7],
    ])
}
