//! Basis Universal KTX2 transcoding (plan m10c F3a-3 3b, K3/K8/K17): ETC1S/BasisLZ and UASTC raw or Zstd, 2D only.
//!
//! Rust validates every header, level, descriptor and supercompression-global-data field first (the same framing
//! as precompressed files), picks the target from the capability mask (ASTC 4×4, BC7, ETC2 RGBA8, else RGBA8; RGBA8
//! before the device is ready or when the base is not a multiple of 4), and only then hands the borrowed bytes to
//! the vendored transcoder inside a capped [`Arena`] whose cap is the closed-form [`bound`] of the validated fields.
//! The arena is charged to the job grant for the call and returned afterwards; the output chain stays charged.

use super::basis_arena::{Arena, HEADER as BLOCK_HEADER};
use super::ktx2::{
    bad, descriptor, key_values, level_ranges, u32_at, u64_at, unsupported, Header, Info, CAP_ASTC,
    CAP_BC7, CAP_ETC2, HEADER, LEVEL_ENTRY, PRE_READY,
};
use super::levels::{full_levels, level_bytes};
use super::{charge, check_cancel, Error, Result};
use crate::abi::{TEX_ASTC4X4, TEX_BC7, TEX_ETC2_RGBA8, TEX_RGBA8, TEX_RGBA8_CHAIN};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::Once;

extern "C" {
    fn ravia_basisu_init() -> i32;
    fn ravia_basisu_state_bytes() -> usize;
    fn ravia_basisu_transcode(
        data: *const u8,
        len: u32,
        target: u32,
        out: *mut u8,
        out_len: usize,
        written: *mut usize,
    ) -> i32;
}

/// DFD colour model of ETC1S (`KHR_DF_MODEL_ETC1S`).
pub const MODEL_ETC1S: u8 = 163;
/// DFD colour model of UASTC LDR 4×4 (`KHR_DF_MODEL_UASTC`).
pub const MODEL_UASTC: u8 = 166;
/// Largest accepted base edge: 16 384 texels (the transcoder's own limit; the device limit is checked at submit).
pub const MAX_EDGE: u32 = 16_384;
/// Fixed part of [`bound`]: per-call containers that do not scale with the file.
///
/// Pinned tag `v2_50`, with headroom over the measured ≈ 3 KiB of a raw UASTC file (see `tests_basis.rs` `arena_peaks_stay_under_the_bound`).
pub const FIXED: usize = 256 << 10;
/// ETC1S Huffman decoders and selector history, ≈ 0.8 MiB rounded up.
///
/// At most 9 live tables (4 slice models plus 5 codebook models), each at most
/// `cHuffmanMaxSyms` (16 384) code sizes, a 2¹⁰ × 4-byte fast lookup and a 2 × 16 384 × 2-byte tree; plus the
/// selector history (≤ 2¹³ × 4 bytes).
pub const ETC1S_TABLES: usize = 1 << 20;
/// The Zstd decompression context of `ZSTD_decompress` (≈ 96 KiB measured), rounded up.
pub const ZSTD_CONTEXT: usize = 256 << 10;
/// Cap of the one-time global-table initialization.
pub const INIT_CAP: usize = 64 << 10;

const SGD_HEADER: usize = 20;
const IMAGE_DESC: usize = 20;

/// The encoded payload kind.
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub enum Kind {
    /// ETC1S with `BasisLZ` supercompression (scheme 1).
    Etc1s,
    /// UASTC LDR 4×4, raw (scheme 0) or Zstd (scheme 2).
    Uastc,
}

/// Transcode target, the `target` argument of `ravia_basisu_transcode`.
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub enum Target {
    /// ASTC 4×4 blocks.
    Astc = 0,
    /// BC7 blocks.
    Bc7 = 1,
    /// ETC2 RGBA8 (EAC alpha + ETC1) blocks.
    Etc2 = 2,
    /// RGBA8 raster levels.
    Rgba = 3,
}

impl Target {
    /// First available of ASTC 4×4, BC7, ETC2 RGBA8; RGBA8 before the device is ready or for a base that is not a
    /// multiple of 4 (block formats need block-aligned bases).
    #[must_use]
    pub const fn choose(mask: u32, width: u32, height: u32) -> Self {
        if mask & PRE_READY != 0 || !width.is_multiple_of(4) || !height.is_multiple_of(4) {
            Self::Rgba
        } else if mask & CAP_ASTC != 0 {
            Self::Astc
        } else if mask & CAP_BC7 != 0 {
            Self::Bc7
        } else if mask & CAP_ETC2 != 0 {
            Self::Etc2
        } else {
            Self::Rgba
        }
    }

    /// The level-size `TEX_*` ID.
    const fn chain_format(self) -> u32 {
        match self {
            Self::Astc => TEX_ASTC4X4,
            Self::Bc7 => TEX_BC7,
            Self::Etc2 => TEX_ETC2_RGBA8,
            Self::Rgba => TEX_RGBA8_CHAIN,
        }
    }
}

/// Validated fields of a Basis file that [`bound`] depends on.
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub struct Shape {
    /// Payload kind.
    pub kind: Kind,
    /// Base width.
    pub width: u32,
    /// Base height.
    pub height: u32,
    /// Stored levels (≥ 1).
    pub levels: u32,
    /// Supercompression scheme.
    pub scheme: u32,
    /// DFD bytes.
    pub dfd: usize,
    /// Key/value bytes.
    pub kvd: usize,
    /// ETC1S endpoint codebook entries (0 for UASTC).
    pub endpoints: usize,
    /// ETC1S selector codebook entries (0 for UASTC).
    pub selectors: usize,
    /// Largest uncompressed level (UASTC Zstd; 0 otherwise).
    pub largest: usize,
    /// DFD transfer function is sRGB.
    pub srgb: bool,
}

/// Closed-form arena demand of one transcode of `s` (K17 (c)).
///
/// The transcoder object, [`FIXED`], the codec's fixed
/// tables ([`ETC1S_TABLES`] or [`ZSTD_CONTEXT`]), and every container sized from validated fields (level index, DFD,
/// image descriptors, key/values, ETC1S codebooks, per-row block predictors, the Zstd level buffer), doubled for
/// vector growth, plus one block header per possible block.
#[must_use]
pub const fn bound(s: &Shape, state: usize) -> usize {
    let levels = s.levels as usize;
    let blocks_x = (s.width as usize).div_ceil(4);
    let containers = 2 * (levels * LEVEL_ENTRY + s.dfd + levels * IMAGE_DESC)
        + 8 * s.kvd
        + 64 * (s.endpoints + s.selectors)
        + 2 * 64 * (blocks_x + 1)
        + if s.scheme == 2 { 2 * s.largest } else { 0 };
    let headers = BLOCK_HEADER * (64 + s.kvd / 4);
    let codec = match (s.kind, s.scheme) {
        (Kind::Etc1s, _) => ETC1S_TABLES,
        (Kind::Uastc, 2) => ZSTD_CONTEXT,
        (Kind::Uastc, _) => 0,
    };
    state + BLOCK_HEADER + FIXED + codec + containers + headers
}

/// Size of the transcoder object (cached by the caller per job).
#[must_use]
pub fn state_bytes() -> usize {
    // SAFETY: a pure size query without arguments.
    unsafe { ravia_basisu_state_bytes() }
}

static INIT: Once = Once::new();
static INIT_REFUSED: AtomicBool = AtomicBool::new(false);

fn init() -> Result<()> {
    INIT.call_once(|| {
        let mut arena = Arena::new(INIT_CAP);
        // SAFETY: builds the transcoder's global tables once; allocations go to `arena`.
        let rc = arena.run(|| unsafe { ravia_basisu_init() });
        INIT_REFUSED.store(rc != 0 || arena.refused(), Ordering::Release);
        // The tables live for the process; forget them so a later arena never accounts for them.
        arena.detach();
    });
    if INIT_REFUSED.load(Ordering::Acquire) {
        Err(Error::LIMIT)
    } else {
        Ok(())
    }
}

fn level_lengths(bytes: &[u8], i: usize) -> Result<(u64, u64)> {
    let at = HEADER + i * LEVEL_ENTRY;
    Ok((u64_at(bytes, at + 8)?, u64_at(bytes, at + 16)?))
}

/// Header, level, descriptor, key/value and global-data validation (code 3 malformed, 4 valid but unsupported).
///
/// # Errors
/// As above.
pub(super) fn validate(bytes: &[u8], h: &Header) -> Result<Shape> {
    let align = if h.scheme == 0 { 16 } else { 1 };
    let ranges = level_ranges(bytes, h, align)?;
    let block = descriptor(&bytes[h.dfd.start as usize..h.dfd.end as usize])?;
    let kind = match (h.scheme, block.model) {
        (1, MODEL_ETC1S) => Kind::Etc1s,
        (0 | 2, MODEL_UASTC) => Kind::Uastc,
        (_, MODEL_ETC1S | MODEL_UASTC) if h.scheme <= 2 => {
            return Err(bad("/supercompressionScheme"))
        }
        (s, _) if s > 2 => return Err(unsupported("/supercompressionScheme")),
        // Other Khronos models (UASTC HDR, XUASTC, …) are valid files outside this step.
        (_, 160..=175) => return Err(unsupported("/dfd/basic")),
        _ => return Err(bad("/dfd/basic")),
    };
    if h.type_size != 1 {
        return Err(bad("/typeSize"));
    }
    if h.width == 0 || h.height == 0 {
        return Err(bad("/pixelWidth"));
    }
    if h.width > MAX_EDGE || h.height > MAX_EDGE {
        return Err(unsupported("/pixelWidth"));
    }
    if h.faces == 0 {
        return Err(bad("/faceCount"));
    }
    if h.depth != 0 {
        return Err(unsupported("/pixelDepth"));
    }
    if h.layers != 0 {
        return Err(unsupported("/layerCount"));
    }
    if h.faces != 1 {
        return Err(unsupported("/faceCount"));
    }
    match h.level_count {
        0 => return Err(unsupported("/levelCount")),
        1 => {}
        n if n == full_levels(h.width, h.height) => {}
        _ => return Err(bad("/levelCount")),
    }
    if block.dims != [3, 3, 0, 0] || !matches!(block.transfer, 1 | 2) {
        return Err(bad("/dfd/basic"));
    }
    if block.flags & 1 != 0 {
        return Err(unsupported("/dfd/premultiplied"));
    }
    let mut largest = 0;
    for (i, (offset, end)) in ranges[..h.entries].iter().enumerate() {
        let blocks = level_bytes(TEX_ASTC4X4, h.width, h.height, i as u32)
            .ok_or_else(|| bad("/levelIndex"))?;
        let (length, uncompressed) = level_lengths(bytes, i)?;
        let ok = match (kind, h.scheme) {
            (Kind::Etc1s, _) => uncompressed == 0,
            (Kind::Uastc, 0) => length == blocks,
            (Kind::Uastc, _) => uncompressed == blocks,
        };
        if !ok || end - offset != length {
            return Err(Error::at("/levelIndex", i));
        }
        largest = largest.max(usize::try_from(blocks).map_err(|_| Error::LIMIT)?);
    }
    if let Some(kvd) = h.kvd {
        let kvd = &bytes[kvd.start as usize..kvd.end as usize];
        key_values(kvd)?;
        if has_key(kvd, b"KTXanimData") {
            // ETC1S video keeps per-frame block indices outside the bound: not a texture of this step.
            return Err(unsupported("/kvd/KTXanimData"));
        }
    }
    let (endpoints, selectors) = match kind {
        Kind::Etc1s => global_data(bytes, h, &ranges)?,
        Kind::Uastc => (0, 0),
    };
    Ok(Shape {
        kind,
        width: h.width,
        height: h.height,
        levels: h.level_count,
        scheme: h.scheme,
        dfd: (h.dfd.end - h.dfd.start) as usize,
        kvd: h.kvd.map_or(0, |r| (r.end - r.start) as usize),
        endpoints,
        selectors,
        largest: if h.scheme == 2 { largest } else { 0 },
        srgb: block.transfer == 2,
    })
}

/// Whether the (already validated) key/value data holds `key`.
fn has_key(mut d: &[u8], key: &[u8]) -> bool {
    while d.len() >= 4 {
        let n = u32::from_le_bytes([d[0], d[1], d[2], d[3]]) as usize;
        let entry = d.get(4..4 + n).unwrap_or(&[]);
        if entry.split(|b| *b == 0).next() == Some(key) {
            return true;
        }
        d = d.get((4 + n).next_multiple_of(4)..).unwrap_or(&[]);
    }
    false
}

/// `BasisLZ` global data (KTX2 §3.10.1): header, one image descriptor per level, then the endpoint, selector, table
/// and extended payloads, exactly filling the region; every slice inside its level.
fn global_data(bytes: &[u8], h: &Header, ranges: &[(u64, u64); 32]) -> Result<(usize, usize)> {
    let sgd = h.regions[2].ok_or_else(|| bad("/sgd"))?;
    let g = &bytes[sgd.start as usize..sgd.end as usize];
    if g.len() < SGD_HEADER {
        return Err(bad("/sgd"));
    }
    let endpoints = usize::from(u16::from_le_bytes([g[0], g[1]]));
    let selectors = usize::from(u16::from_le_bytes([g[2], g[3]]));
    let payload: u64 = (0..4)
        .map(|k| u64::from(u32_at(g, 4 + 4 * k).unwrap_or(0)))
        .sum();
    let descs = h.entries * IMAGE_DESC;
    if endpoints == 0
        || selectors == 0
        || (SGD_HEADER + descs) as u64 + payload != g.len() as u64
        || u32_at(g, 4)? == 0
        || u32_at(g, 8)? == 0
        || u32_at(g, 12)? == 0
    {
        return Err(bad("/sgd"));
    }
    for (i, (offset, end)) in ranges[..h.entries].iter().enumerate() {
        let d = SGD_HEADER + i * IMAGE_DESC;
        let level = end - offset;
        let slice = |at: usize| -> Result<(u64, u64)> {
            Ok((
                u64::from(u32_at(g, d + at)?),
                u64::from(u32_at(g, d + at + 4)?),
            ))
        };
        let (rgb_at, rgb_len) = slice(4)?;
        let (alpha_at, alpha_len) = slice(12)?;
        if rgb_len == 0
            || rgb_at + rgb_len > level
            || (alpha_len != 0 && alpha_at + alpha_len > level)
        {
            return Err(Error::at("/sgd/imageDescs", i));
        }
    }
    Ok((endpoints, selectors))
}

/// Validates and transcodes a vkFormat-0 file against `mask` (see the module docs).
///
/// # Errors
/// Code 3 for malformed input (including a file the transcoder rejects), 4 for a valid unsupported file, 5 when the
/// grant cannot hold the output and the arena bound, and 6 on cancellation.
pub(super) fn parse(
    bytes: &[u8],
    h: &Header,
    mask: u32,
    remaining: &mut usize,
    stop: &AtomicBool,
) -> Result<(Info, Vec<u8>)> {
    let shape = validate(bytes, h)?;
    let len = u32::try_from(bytes.len()).map_err(|_| Error::LIMIT)?;
    let target = Target::choose(mask, h.width, h.height);
    let mut total = 0_u64;
    for i in 0..h.level_count {
        total += level_bytes(target.chain_format(), h.width, h.height, i)
            .ok_or_else(|| bad("/levelIndex"))?;
    }
    let total = usize::try_from(total).map_err(|_| Error::LIMIT)?;
    check_cancel(stop)?;
    init()?;
    let cap = bound(&shape, state_bytes());
    charge(remaining, total)?;
    if let Err(e) = charge(remaining, cap) {
        *remaining += total;
        return Err(e);
    }
    let mut chain = Vec::new();
    let mut arena = Arena::new(test_cap(cap));
    let result = chain
        .try_reserve_exact(total)
        .map_err(|_| Error::LIMIT)
        .and_then(|()| {
            chain.resize(total, 0);
            let mut written = 0;
            // SAFETY: `bytes` and `chain` are live for the call and the lengths are theirs; the transcoder only
            // reads `bytes`, writes at most `chain.len()` bytes and allocates from `arena` (K17).
            let rc = arena.run(|| unsafe {
                ravia_basisu_transcode(
                    bytes.as_ptr(),
                    len,
                    target as u32,
                    chain.as_mut_ptr(),
                    chain.len(),
                    &raw mut written,
                )
            });
            record_code(rc);
            match rc {
                0 if written == total => Ok(()),
                _ if arena.refused() => Err(Error::LIMIT),
                _ => Err(bad("/basis")),
            }
        });
    // Code 3 unwinds the vendored frames, which free their blocks; anything still live here is a defect, so free it
    // and never publish the output.
    let leaked = arena.release_all();
    record_leak(leaked);
    *remaining += cap;
    record_peak(arena.peak(), cap);
    let result = if leaked == 0 {
        result
    } else {
        // An aborted transcode, or unbalanced vendored frees: never publish its output.
        result.and(Err(Error::LIMIT))
    };
    if let Err(e) = result {
        *remaining += total;
        return Err(e);
    }
    check_cancel(stop)?;
    let format = match target {
        Target::Rgba if h.level_count == 1 => TEX_RGBA8,
        t => t.chain_format(),
    };
    let info = Info {
        format,
        srgb: shape.srgb,
        width: h.width,
        height: h.height,
        levels: if format == TEX_RGBA8 {
            0
        } else {
            h.level_count
        },
        transcoded: true,
    };
    Ok((info, chain))
}

#[cfg(test)]
thread_local! {
    /// Last (peak, cap) of [`parse`] on this thread (K17 proof).
    pub static LAST: std::cell::Cell<(usize, usize)> = const { std::cell::Cell::new((0, 0)) };
}

#[cfg(test)]
fn record_peak(peak: usize, cap: usize) {
    LAST.with(|c| c.set((peak, cap)));
}

#[cfg(not(test))]
const fn record_peak(_: usize, _: usize) {}

#[cfg(test)]
thread_local! {
    /// Blocks the last [`parse`] on this thread found still live after the call (always 0: aborts unwind).
    pub static LEAKED: std::cell::Cell<usize> = const { std::cell::Cell::new(0) };
    /// Test-only cap override of the next [`parse`] on this thread (K17 refusal proof).
    pub static CAP: std::cell::Cell<Option<usize>> = const { std::cell::Cell::new(None) };
    /// Return code of the last `ravia_basisu_transcode` on this thread (3 after an unwound container abort).
    pub static CODE: std::cell::Cell<i32> = const { std::cell::Cell::new(0) };
}

#[cfg(test)]
fn record_code(rc: i32) {
    CODE.with(|c| c.set(rc));
}

#[cfg(not(test))]
const fn record_code(_: i32) {}

#[cfg(test)]
fn record_leak(n: usize) {
    LEAKED.with(|c| c.set(n));
}

#[cfg(not(test))]
const fn record_leak(_: usize) {}

#[cfg(test)]
fn test_cap(cap: usize) -> usize {
    CAP.with(std::cell::Cell::get).map_or(cap, |c| c.min(cap))
}

#[cfg(not(test))]
const fn test_cap(cap: usize) -> usize {
    cap
}
