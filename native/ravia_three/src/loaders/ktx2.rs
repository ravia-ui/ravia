//! KTX2 container validation and repack for precompressed 2D textures (plan F3a-3 §3a, K4–K6).
//!
//! The parser borrows the caller's bytes, validates every header, index, level and descriptor
//! field before any level byte is read, and repacks the level data (stored smallest-first) into
//! one contiguous largest-first chain charged to the job grant. Malformed files fail with code 3;
//! valid files this step cannot represent (Basis, other formats, cube/array/3D, supercompression,
//! non-default orientation or swizzle, a format missing from the capability mask) fail with
//! code 4, the only class the managed loader may answer with a glTF fallback source.

use super::levels::{full_levels, is_block, level_bytes};
use super::{charge, check_cancel, Error, Result};
use crate::abi::{TEX_ASTC4X4, TEX_BC7, TEX_ETC2_RGBA8, TEX_RGBA8, TEX_RGBA8_CHAIN};
use std::sync::atomic::AtomicBool;

/// KTX 2.0 file identifier.
pub const IDENTIFIER: [u8; 12] = [
    0xAB, 0x4B, 0x54, 0x58, 0x20, 0x32, 0x30, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A,
];

/// Capability bit: ASTC 4×4 sampling.
pub const CAP_ASTC: u32 = 1 << 0;
/// Capability bit: BC7 sampling.
pub const CAP_BC7: u32 = 1 << 1;
/// Capability bit: ETC2 RGBA8 sampling.
pub const CAP_ETC2: u32 = 1 << 2;
/// Capability bit: RGBA8 (always available).
pub const CAP_RGBA8: u32 = 1 << 3;
/// Mask bit: the device is not ready yet, validate and repack in the file's own format (Basis: transcode to RGBA8).
pub const PRE_READY: u32 = 1 << 31;
/// Mask bit: accept a precompressed file whatever bits 0–3 say (the renderer decides at submit); bits 0–3 still
/// choose the Basis transcode target (plan F3a-3 3b).
pub const ANY_PRECOMPRESSED: u32 = 1 << 30;

/// Result bit: the file's vkFormat is an sRGB variant.
pub const RESULT_SRGB: u64 = 1 << 8;
/// Result bit: the chain was transcoded from Basis Universal (its format follows the mask, not the file).
pub const RESULT_TRANSCODED: u64 = 1 << 9;

pub(super) const HEADER: usize = 80;
pub(super) const LEVEL_ENTRY: usize = 24;
/// Unsupported: a valid file this step cannot represent (managed may use a glTF fallback source).
///
/// Plan K4 named a new
/// status 7, but the FFI already maps a caught panic to 7, so the existing asset status 4 (Unsupported) is reused.
pub const UNSUPPORTED: Error = Error(4, "", None);

pub(super) const fn bad(path: &'static str) -> Error {
    Error(3, path, None)
}
const fn bad_at(path: &'static str, i: usize) -> Error {
    Error(3, path, Some(i))
}
pub(super) const fn unsupported(path: &'static str) -> Error {
    Error(4, path, None)
}

pub(super) fn u32_at(b: &[u8], at: usize) -> Result<u32> {
    let s = b.get(at..at + 4).ok_or(bad("/header"))?;
    Ok(u32::from_le_bytes([s[0], s[1], s[2], s[3]]))
}
pub(super) fn u64_at(b: &[u8], at: usize) -> Result<u64> {
    let s = b.get(at..at + 8).ok_or(bad("/header"))?;
    let mut a = [0; 8];
    a.copy_from_slice(s);
    Ok(u64::from_le_bytes(a))
}

/// One supported vkFormat: (`TEX_*` ID, sRGB, DFD colour model, capability bit).
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
struct Target {
    format: u32,
    srgb: bool,
    model: u8,
    cap: u32,
}

/// vkFormat → target, `Err(4)` for a known unsupported format, `Err(3)` outside the Vulkan enum.
fn classify(vk: u32) -> Result<Target> {
    let t = |format, srgb, model, cap| {
        Ok(Target {
            format,
            srgb,
            model,
            cap,
        })
    };
    match vk {
        37 => t(TEX_RGBA8_CHAIN, false, 1, CAP_RGBA8),
        43 => t(TEX_RGBA8_CHAIN, true, 1, CAP_RGBA8),
        145 => t(TEX_BC7, false, 134, CAP_BC7),
        146 => t(TEX_BC7, true, 134, CAP_BC7),
        151 => t(TEX_ETC2_RGBA8, false, 161, CAP_ETC2),
        152 => t(TEX_ETC2_RGBA8, true, 161, CAP_ETC2),
        157 => t(TEX_ASTC4X4, false, 162, CAP_ASTC),
        158 => t(TEX_ASTC4X4, true, 162, CAP_ASTC),
        // 0 is Basis (ETC1S/UASTC, F3a-3b); the rest are known Vulkan formats outside this step.
        0..=184
        | 1_000_054_000..=1_000_054_007
        | 1_000_066_000..=1_000_066_013
        | 1_000_156_000..=1_000_156_033
        | 1_000_330_000..=1_000_330_003
        | 1_000_340_000..=1_000_340_001
        | 1_000_470_000..=1_000_470_001 => Err(unsupported("/vkFormat")),
        _ => Err(bad("/vkFormat")),
    }
}

/// A validated file ready for repack.
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub struct Info {
    /// `TEX_*` ID of the output chain (7–10, or [`TEX_RGBA8`] for an RGBA8 file to generate).
    pub format: u32,
    /// vkFormat sRGB variant.
    pub srgb: bool,
    /// Base width.
    pub width: u32,
    /// Base height.
    pub height: u32,
    /// Stored levels (0 = generate, RGBA8 only).
    pub levels: u32,
    /// Transcoded from Basis Universal.
    pub transcoded: bool,
}

impl Info {
    /// Packed op 10 result: format ID in bits 0–7, [`RESULT_SRGB`], [`RESULT_TRANSCODED`], stored levels in bits
    /// 16–23.
    #[must_use]
    pub fn packed(&self) -> u64 {
        u64::from(self.format)
            | if self.srgb { RESULT_SRGB } else { 0 }
            | if self.transcoded {
                RESULT_TRANSCODED
            } else {
                0
            }
            | u64::from(self.levels) << 16
    }
}

#[derive(Copy, Clone)]
pub(super) struct Region {
    pub(super) start: u64,
    pub(super) end: u64,
}

fn region(len: usize, offset: u64, length: u64, path: &'static str) -> Result<Option<Region>> {
    if length == 0 {
        return Ok(None);
    }
    let end = offset.checked_add(length).ok_or_else(|| bad(path))?;
    if offset < HEADER as u64 || end > len as u64 {
        return Err(bad(path));
    }
    Ok(Some(Region { start: offset, end }))
}

/// Header fields and the DFD/KVD/SGD regions, validated for framing only.
pub(super) struct Header {
    pub(super) vk: u32,
    pub(super) type_size: u32,
    pub(super) width: u32,
    pub(super) height: u32,
    pub(super) depth: u32,
    pub(super) layers: u32,
    pub(super) faces: u32,
    pub(super) level_count: u32,
    pub(super) scheme: u32,
    pub(super) entries: usize,
    pub(super) index_end: usize,
    pub(super) dfd: Region,
    pub(super) kvd: Option<Region>,
    pub(super) regions: [Option<Region>; 3],
}

pub(super) fn header(bytes: &[u8]) -> Result<Header> {
    if bytes.len() < HEADER || bytes[..12] != IDENTIFIER {
        return Err(bad("/identifier"));
    }
    let level_count = u32_at(bytes, 40)?;
    let scheme = u32_at(bytes, 44)?;
    if level_count > 32 {
        return Err(bad("/levelCount"));
    }
    let entries = level_count.max(1) as usize;
    let index_end = HEADER + entries * LEVEL_ENTRY;
    if bytes.len() < index_end {
        return Err(bad("/levelIndex"));
    }
    let len = bytes.len();
    let dfd = u64::from(u32_at(bytes, 48)?);
    let dfd =
        region(len, dfd, u64::from(u32_at(bytes, 52)?), "/dfd")?.ok_or_else(|| bad("/dfd"))?;
    let kvd = u64::from(u32_at(bytes, 56)?);
    let kvd = region(len, kvd, u64::from(u32_at(bytes, 60)?), "/kvd")?;
    let sgd = region(len, u64_at(bytes, 64)?, u64_at(bytes, 72)?, "/sgd")?;
    if sgd.is_some() && scheme != 1 {
        return Err(bad("/sgd"));
    }
    // Every region lies after the level index and none overlap (each is checked against the rest).
    let regions = [Some(dfd), kvd, sgd];
    for (i, r) in regions.iter().enumerate() {
        let Some(r) = r else { continue };
        if r.start < index_end as u64
            || regions[i + 1..]
                .iter()
                .flatten()
                .any(|o| r.start < o.end && o.start < r.end)
        {
            return Err(bad("/index"));
        }
    }
    Ok(Header {
        vk: u32_at(bytes, 12)?,
        type_size: u32_at(bytes, 16)?,
        width: u32_at(bytes, 20)?,
        height: u32_at(bytes, 24)?,
        depth: u32_at(bytes, 28)?,
        layers: u32_at(bytes, 32)?,
        faces: u32_at(bytes, 36)?,
        level_count,
        scheme,
        entries,
        index_end,
        dfd,
        kvd,
        regions,
    })
}

/// Level ranges: in bounds, aligned, non-empty, outside the header, index and regions, disjoint.
pub(super) fn level_ranges(bytes: &[u8], h: &Header, align: u64) -> Result<[(u64, u64); 32]> {
    let mut levels = [(0_u64, 0_u64); 32];
    for (i, slot) in levels.iter_mut().enumerate().take(h.entries) {
        let at = HEADER + i * LEVEL_ENTRY;
        let offset = u64_at(bytes, at)?;
        let length = u64_at(bytes, at + 8)?;
        let uncompressed = u64_at(bytes, at + 16)?;
        let end = offset
            .checked_add(length)
            .ok_or_else(|| bad_at("/levelIndex", i))?;
        if length == 0
            || offset % align != 0
            || offset < h.index_end as u64
            || end > bytes.len() as u64
            || (h.scheme == 0 && uncompressed != length)
            || h.regions
                .iter()
                .flatten()
                .any(|r| offset < r.end && r.start < end)
        {
            return Err(bad_at("/levelIndex", i));
        }
        *slot = (offset, end);
    }
    for (i, a) in levels[..h.entries].iter().enumerate() {
        if levels[i + 1..h.entries]
            .iter()
            .any(|b| a.0 < b.1 && b.0 < a.1)
        {
            return Err(bad_at("/levelIndex", i));
        }
    }
    Ok(levels)
}

/// Format-specific rules of a supported vkFormat; returns the output `TEX_*` ID.
fn check_target(h: &Header, target: Target, levels: &[(u64, u64)]) -> Result<u32> {
    if h.type_size != 1 {
        return Err(bad("/typeSize"));
    }
    if h.width == 0 || h.height == 0 {
        return Err(bad("/pixelWidth"));
    }
    if h.depth != 0 || h.layers != 0 || h.faces != 1 {
        return Err(if h.faces == 0 {
            bad("/faceCount")
        } else {
            unsupported("/faceCount")
        });
    }
    if h.scheme != 0 {
        return Err(unsupported("/supercompressionScheme"));
    }
    let block_format = is_block(target.format);
    if block_format && (!h.width.is_multiple_of(4) || !h.height.is_multiple_of(4)) {
        return Err(unsupported("/pixelWidth"));
    }
    let format = match h.level_count {
        0 if block_format => return Err(unsupported("/levelCount")),
        0 => TEX_RGBA8,
        1 => target.format,
        n if n == full_levels(h.width, h.height) => target.format,
        _ => return Err(bad("/levelCount")),
    };
    for (i, (offset, end)) in levels.iter().enumerate() {
        let expected = level_bytes(target.format, h.width, h.height, i as u32);
        if expected != Some(end - offset) {
            return Err(bad_at("/levelIndex", i));
        }
    }
    Ok(format)
}

/// Validates `bytes` against `mask` and repacks its levels into one largest-first chain.
///
/// # Errors
/// Code 3 for malformed input, 4 for a valid unsupported file, 5 when the grant is exhausted and
/// 6 on cancellation.
pub fn parse(
    bytes: &[u8],
    mask: u32,
    remaining: &mut usize,
    stop: &AtomicBool,
) -> Result<(Info, Vec<u8>)> {
    let h = header(bytes)?;
    if h.vk == 0 {
        return basis_or_unsupported(bytes, &h, mask, remaining, stop);
    }
    let target = match classify(h.vk) {
        Ok(t) => Some(t),
        Err(e) if e.0 == 4 => None,
        Err(e) => return Err(e),
    };
    let align: u64 = match target {
        _ if h.scheme != 0 => 1,
        Some(t) if is_block(t.format) => 16,
        _ => 4,
    };
    let ranges = level_ranges(bytes, &h, align)?;
    let ranges = &ranges[..h.entries];
    let block = descriptor(&bytes[h.dfd.start as usize..h.dfd.end as usize])?;
    // Structure is sound; only now may a valid file be classed unsupported.
    let target = target.ok_or_else(|| unsupported("/vkFormat"))?;
    let format = check_target(&h, target, ranges)?;
    check_block(block, target)?;
    if let Some(kvd) = h.kvd {
        key_values(&bytes[kvd.start as usize..kvd.end as usize])?;
    }
    check_cancel(stop)?;
    if mask & (PRE_READY | ANY_PRECOMPRESSED) == 0 && mask & target.cap == 0 {
        return Err(unsupported("/mask"));
    }
    let total: u64 = ranges.iter().map(|(o, e)| e - o).sum();
    let total = usize::try_from(total).map_err(|_| Error::LIMIT)?;
    charge(remaining, total)?;
    let mut chain = Vec::new();
    chain.try_reserve_exact(total).map_err(|_| Error::LIMIT)?;
    for (offset, end) in ranges {
        check_cancel(stop)?;
        chain.extend_from_slice(&bytes[*offset as usize..*end as usize]);
    }
    let info = Info {
        format,
        srgb: target.srgb,
        width: h.width,
        height: h.height,
        levels: h.level_count,
        transcoded: false,
    };
    Ok((info, chain))
}

/// vkFormat 0: Basis Universal (plan F3a-3 3b) when the `basisu` feature is compiled in, else Unsupported after the
/// same framing checks as every other valid file.
#[cfg(feature = "basisu")]
fn basis_or_unsupported(
    bytes: &[u8],
    h: &Header,
    mask: u32,
    remaining: &mut usize,
    stop: &AtomicBool,
) -> Result<(Info, Vec<u8>)> {
    super::basis::parse(bytes, h, mask, remaining, stop)
}

#[cfg(not(feature = "basisu"))]
fn basis_or_unsupported(
    bytes: &[u8],
    h: &Header,
    _mask: u32,
    _remaining: &mut usize,
    _stop: &AtomicBool,
) -> Result<(Info, Vec<u8>)> {
    let align = if h.scheme == 0 { 16 } else { 1 };
    level_ranges(bytes, h, align)?;
    descriptor(&bytes[h.dfd.start as usize..h.dfd.end as usize])?;
    Err(unsupported("/vkFormat"))
}

/// The basic descriptor block's fields used by [`check_block`].
#[derive(Copy, Clone)]
pub(super) struct Block {
    pub(super) model: u8,
    pub(super) transfer: u8,
    pub(super) flags: u8,
    pub(super) dims: [u8; 4],
    pub(super) plane0: u8,
}

/// Validates the DFD framing and returns its first (basic) block.
pub(super) fn descriptor(d: &[u8]) -> Result<Block> {
    let total = u32_at(d, 0).map_err(|_| bad("/dfd"))?;
    if total as usize != d.len() || d.len() < 4 + 24 {
        return Err(bad("/dfd"));
    }
    let w0 = u32_at(d, 4)?;
    let w1 = u32_at(d, 8)?;
    let (vendor, kind) = (w0 & 0x1_ffff, w0 >> 17);
    let (version, size) = (w1 & 0xffff, (w1 >> 16) as usize);
    if vendor != 0 || kind != 0 || version != 2 || size < 24 || (size - 24) % 16 != 0 {
        return Err(bad("/dfd/basic"));
    }
    if size > d.len() - 4 {
        return Err(bad("/dfd/basic"));
    }
    Ok(Block {
        model: d[12],
        transfer: d[14],
        flags: d[15],
        dims: [d[16], d[17], d[18], d[19]],
        plane0: d[20],
    })
}

fn check_block(b: Block, t: Target) -> Result<()> {
    let compressed = is_block(t.format);
    let dims = if compressed { [3, 3, 0, 0] } else { [0; 4] };
    let plane = if compressed { 16 } else { 4 };
    let transfer = if t.srgb { 2 } else { 1 };
    if b.model != t.model || b.dims != dims || b.plane0 != plane || b.transfer != transfer {
        return Err(bad("/dfd/basic"));
    }
    if b.flags & 1 != 0 {
        return Err(unsupported("/dfd/premultiplied"));
    }
    Ok(())
}

/// Validates the key/value entries: framing, NUL-terminated keys, `KTXorientation` = `rd` and
/// `KTXswizzle` = `rgba` (others ignored).
pub(super) fn key_values(mut d: &[u8]) -> Result<()> {
    while !d.is_empty() {
        let n = u32_at(d, 0).map_err(|_| bad("/kvd"))? as usize;
        let end = n.checked_add(4).ok_or_else(|| bad("/kvd"))?;
        let entry = d.get(4..end).ok_or_else(|| bad("/kvd"))?;
        let nul = entry.iter().position(|b| *b == 0).ok_or(bad("/kvd"))?;
        if nul == 0 {
            return Err(bad("/kvd"));
        }
        let (key, value) = (&entry[..nul], &entry[nul + 1..]);
        let value = value.strip_suffix(&[0]).unwrap_or(value);
        match key {
            b"KTXorientation" if value != b"rd" => return Err(unsupported("/kvd/KTXorientation")),
            b"KTXswizzle" if value != b"rgba" => return Err(unsupported("/kvd/KTXswizzle")),
            _ => {}
        }
        let padded = end.next_multiple_of(4);
        d = d.get(padded..).unwrap_or(&[]);
    }
    Ok(())
}
