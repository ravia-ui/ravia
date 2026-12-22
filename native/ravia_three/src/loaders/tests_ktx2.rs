//! KTX2 container tests (plan F3a-3 matrix rows 1–4, native half): valid chains repack
//! largest-first, every malformed field fails with code 3 before level bytes are read, valid but
//! unsupported files fail with code 4, truncation never panics, and op 10 follows the job protocol.

use super::ktx2::{parse, CAP_ASTC, CAP_BC7, CAP_ETC2, CAP_RGBA8, PRE_READY, RESULT_SRGB};
use super::levels::{full_levels, level_bytes};
use super::{Job, Result};
use crate::abi::{TEX_ASTC4X4, TEX_BC7, TEX_ETC2_RGBA8, TEX_RGBA8, TEX_RGBA8_CHAIN};
use std::sync::atomic::AtomicBool;

pub const ALL: u32 = CAP_ASTC | CAP_BC7 | CAP_ETC2 | CAP_RGBA8;

/// A KTX2 file description, edited by tests before [`Ktx2::bytes`].
#[derive(Clone)]
pub struct Ktx2 {
    pub vk: u32,
    pub type_size: u32,
    pub width: u32,
    pub height: u32,
    pub depth: u32,
    pub layers: u32,
    pub faces: u32,
    pub level_count: u32,
    pub scheme: u32,
    pub model: u8,
    pub transfer: u8,
    pub flags: u8,
    pub dims: [u8; 4],
    pub plane: u8,
    pub kvd: Vec<(&'static str, &'static [u8])>,
    /// Level payloads, base first (stored smallest-first in the file).
    pub levels: Vec<Vec<u8>>,
}

/// Format facts of a vkFormat: (`TEX_*`, sRGB, model, block).
fn facts(vk: u32) -> (u32, bool, u8, bool) {
    match vk {
        37 | 43 => (TEX_RGBA8_CHAIN, vk == 43, 1, false),
        145 | 146 => (TEX_BC7, vk == 146, 134, true),
        151 | 152 => (TEX_ETC2_RGBA8, vk == 152, 161, true),
        _ => (TEX_ASTC4X4, vk == 158, 162, true),
    }
}

impl Ktx2 {
    /// A valid file of `vk` with `levels` stored levels (0 = RGBA8 generate) filled with `fill`.
    pub fn new(vk: u32, width: u32, height: u32, levels: u32, fill: u8) -> Self {
        let (format, srgb, model, block) = facts(vk);
        let stored = levels.max(1);
        Self {
            vk,
            type_size: 1,
            width,
            height,
            depth: 0,
            layers: 0,
            faces: 1,
            level_count: levels,
            scheme: 0,
            model,
            transfer: if srgb { 2 } else { 1 },
            flags: 0,
            dims: if block { [3, 3, 0, 0] } else { [0; 4] },
            plane: if block { 16 } else { 4 },
            kvd: vec![("KTXorientation", b"rd\0")],
            levels: (0..stored)
                .map(|l| {
                    let n = level_bytes(format, width, height, l).unwrap_or(16);
                    vec![fill.wrapping_add(l as u8); n as usize]
                })
                .collect(),
        }
    }

    /// Serialises the file: header, level index, DFD, KVD, then levels smallest-first, aligned 16.
    pub fn bytes(&self) -> Vec<u8> {
        let n = self.levels.len();
        let index_end = 80 + 24 * n;
        let mut dfd = Vec::new();
        dfd.extend(44_u32.to_le_bytes());
        dfd.extend(0_u32.to_le_bytes());
        dfd.extend((2_u32 | 40 << 16).to_le_bytes());
        dfd.extend([self.model, 1, self.transfer, self.flags]);
        dfd.extend(self.dims);
        dfd.extend([self.plane, 0, 0, 0, 0, 0, 0, 0]);
        dfd.extend([0; 16]);
        let mut kvd = Vec::new();
        for (key, value) in &self.kvd {
            let len = key.len() + 1 + value.len();
            kvd.extend((len as u32).to_le_bytes());
            kvd.extend(key.as_bytes());
            kvd.push(0);
            kvd.extend(*value);
            kvd.resize(kvd.len().next_multiple_of(4), 0);
        }
        let dfd_at = index_end;
        let kvd_at = dfd_at + dfd.len();
        let mut data_at = (kvd_at + kvd.len()).next_multiple_of(16);
        let mut offsets = vec![0; n];
        for l in (0..n).rev() {
            offsets[l] = data_at;
            data_at = (data_at + self.levels[l].len()).next_multiple_of(16);
        }
        let mut out = super::ktx2::IDENTIFIER.to_vec();
        for v in [
            self.vk,
            self.type_size,
            self.width,
            self.height,
            self.depth,
            self.layers,
            self.faces,
            self.level_count,
            self.scheme,
            dfd_at as u32,
            dfd.len() as u32,
            if kvd.is_empty() { 0 } else { kvd_at as u32 },
            kvd.len() as u32,
        ] {
            out.extend(v.to_le_bytes());
        }
        out.extend(0_u64.to_le_bytes());
        out.extend(0_u64.to_le_bytes());
        for (l, level) in self.levels.iter().enumerate() {
            let len = level.len() as u64;
            out.extend((offsets[l] as u64).to_le_bytes());
            out.extend(len.to_le_bytes());
            out.extend(len.to_le_bytes());
        }
        out.extend(&dfd);
        out.extend(&kvd);
        out.resize(data_at, 0);
        for (l, level) in self.levels.iter().enumerate() {
            out[offsets[l]..offsets[l] + level.len()].copy_from_slice(level);
        }
        out
    }
}

fn run(bytes: &[u8], mask: u32) -> Result<(u64, Vec<u8>)> {
    let mut budget = 16 << 20;
    parse(bytes, mask, &mut budget, &AtomicBool::new(false)).map(|(i, c)| (i.packed(), c))
}

fn code(bytes: &[u8], mask: u32) -> i32 {
    run(bytes, mask).map_or_else(|e| e.0, |_| 0)
}

fn set_u32(bytes: &mut [u8], at: usize, v: u32) {
    bytes[at..at + 4].copy_from_slice(&v.to_le_bytes());
}
fn set_u64(bytes: &mut [u8], at: usize, v: u64) {
    bytes[at..at + 8].copy_from_slice(&v.to_le_bytes());
}

#[test]
fn valid_chains_repack_largest_first() {
    for (vk, format) in [
        (157, TEX_ASTC4X4),
        (158, TEX_ASTC4X4),
        (145, TEX_BC7),
        (146, TEX_BC7),
        (151, TEX_ETC2_RGBA8),
        (152, TEX_ETC2_RGBA8),
        (37, TEX_RGBA8_CHAIN),
        (43, TEX_RGBA8_CHAIN),
    ] {
        for (w, h) in [(4, 4), (12, 20), (64, 16)] {
            let full = full_levels(w, h);
            for levels in [1, full] {
                let file = Ktx2::new(vk, w, h, levels, 10);
                let (packed, chain) = run(&file.bytes(), ALL).expect("valid");
                assert_eq!(packed & 0xff, u64::from(format), "vk {vk}");
                assert_eq!(packed & RESULT_SRGB != 0, file.transfer == 2);
                assert_eq!(packed >> 16, u64::from(levels));
                assert_eq!(chain, file.levels.concat(), "base first, contiguous");
            }
        }
    }
    let generate = Ktx2::new(37, 6, 3, 0, 1);
    let (packed, chain) = run(&generate.bytes(), ALL).expect("generate");
    assert_eq!(packed, u64::from(TEX_RGBA8));
    assert_eq!(chain.len(), 6 * 3 * 4);
    // RGBA8 chains need no 4-multiple and non-power-of-two tails halve to one texel.
    let tail = Ktx2::new(43, 5, 3, full_levels(5, 3), 0);
    assert!(run(&tail.bytes(), CAP_RGBA8).is_ok());
}

#[test]
fn malformed_headers_fail_with_code_three() {
    let good = Ktx2::new(157, 8, 8, 4, 0);
    let bytes = good.bytes();
    let mut cases: Vec<Vec<u8>> = Vec::new();
    let mut id = bytes.clone();
    id[3] ^= 1;
    cases.push(id);
    cases.push(bytes[..79].to_vec());
    for (field, value) in [
        (12, 9999),        // vkFormat outside the enum
        (16, 4),           // typeSize
        (20, 0),           // width
        (36, 0),           // faceCount 0
        (40, 33),          // levelCount above 32
        (40, 2),           // partial chain
        (52, 0),           // missing DFD
        (48, 10),          // DFD inside the header
        (52, 0x00ff_ffff), // DFD out of range
        (56, 200),         // KVD overlapping the DFD
    ] {
        let mut b = bytes.clone();
        set_u32(&mut b, field, value);
        cases.push(b);
    }
    let mut sgd = bytes.clone();
    set_u64(&mut sgd, 64, 300);
    set_u64(&mut sgd, 72, 4);
    cases.push(sgd);
    for edit in [
        |k: &mut Ktx2| k.model = 1,
        |k: &mut Ktx2| k.transfer = 2,
        |k: &mut Ktx2| k.dims = [0; 4],
        |k: &mut Ktx2| k.plane = 4,
        |k: &mut Ktx2| k.kvd = vec![("", b"x")],
    ] {
        let mut k = good.clone();
        edit(&mut k);
        cases.push(k.bytes());
    }
    let mut dfd_total = bytes.clone();
    let dfd_at = 80 + 24 * 4;
    set_u32(&mut dfd_total, dfd_at, 40);
    cases.push(dfd_total);
    let mut dfd_kind = bytes.clone();
    set_u32(&mut dfd_kind, dfd_at + 4, 1 << 17);
    cases.push(dfd_kind);
    let mut kvd_len = bytes;
    set_u32(&mut kvd_len, dfd_at + 44, 9999);
    cases.push(kvd_len);
    for (i, case) in cases.iter().enumerate() {
        assert_eq!(code(case, ALL), 3, "case {i}");
    }
}

#[test]
fn malformed_level_layout_fails_before_dereference() {
    let good = Ktx2::new(145, 16, 16, 5, 0);
    let bytes = good.bytes();
    let entry = |l: usize| 80 + 24 * l;
    let mut cases: Vec<Vec<u8>> = Vec::new();
    let offset0 = u64::from_le_bytes(bytes[entry(0)..entry(0) + 8].try_into().unwrap());
    for (at, value) in [
        (entry(0), offset0 + 4),          // misaligned
        (entry(0), 4),                    // inside the header
        (entry(0) + 8, 0),                // empty level
        (entry(0) + 8, 4096),             // out of range / wrong size
        (entry(1) + 8, 16),               // byte length mismatch
        (entry(2) + 16, 1),               // uncompressed length mismatch
        (entry(0), u64::MAX - 8),         // checked-sum overflow
        (entry(1), offset0),              // overlapping levels
        (entry(3), (80 + 24 * 5) as u64), // overlapping the DFD
    ] {
        let mut b = bytes.clone();
        set_u64(&mut b, at, value);
        cases.push(b);
    }
    for (i, case) in cases.iter().enumerate() {
        assert_eq!(code(case, ALL), 3, "case {i}");
    }
    // Truncation anywhere never panics and never succeeds.
    for n in 0..bytes.len() {
        assert_ne!(code(&bytes[..n], ALL), 0, "length {n}");
    }
}

#[test]
fn valid_unsupported_files_fail_with_code_four() {
    let base = Ktx2::new(157, 8, 8, 1, 0);
    let mut cases = Vec::new();
    for edit in [
        |k: &mut Ktx2| k.vk = 0,          // Basis (F3a-3b)
        |k: &mut Ktx2| k.vk = 147,        // ETC2 RGB8
        |k: &mut Ktx2| k.vk = 131,        // BC1
        |k: &mut Ktx2| k.faces = 6,       // cube
        |k: &mut Ktx2| k.layers = 2,      // array
        |k: &mut Ktx2| k.depth = 4,       // 3D
        |k: &mut Ktx2| k.scheme = 2,      // Zstd
        |k: &mut Ktx2| k.scheme = 3,      // ZLIB
        |k: &mut Ktx2| k.flags = 1,       // premultiplied
        |k: &mut Ktx2| k.width = 6,       // not a multiple of 4
        |k: &mut Ktx2| k.level_count = 0, // compressed generate
        |k: &mut Ktx2| k.kvd = vec![("KTXorientation", b"ru\0")],
        |k: &mut Ktx2| k.kvd = vec![("KTXswizzle", b"bgra\0")],
    ] {
        let mut k = base.clone();
        edit(&mut k);
        cases.push(k.bytes());
    }
    for (i, case) in cases.iter().enumerate() {
        assert_eq!(code(case, ALL), 4, "case {i}");
    }
    // A format missing from the mask is unsupported; the pre-ready bit validates only.
    let astc = base.bytes();
    assert_eq!(code(&astc, CAP_BC7 | CAP_RGBA8), 4);
    assert_eq!(code(&astc, PRE_READY | CAP_RGBA8), 0);
    // Other keys and a key without value are ignored.
    let mut other = base;
    other.kvd = vec![("KTXwriter", b"ravia\0"), ("KTXorientation", b"rd")];
    assert_eq!(code(&other.bytes(), ALL), 0);
}

#[test]
fn op_ten_follows_the_job_protocol_and_charges_the_chain() {
    let stop = AtomicBool::new(false);
    let file = Ktx2::new(151, 8, 8, 4, 3).bytes();
    let mut job = Job {
        remaining: 1 << 20,
        grant: 1 << 20,
        ..Job::default()
    };
    let packed = job
        .run(10, ALL as usize, &file, &mut [], &stop)
        .expect("op 10");
    assert_eq!(packed & 0xff, TEX_ETC2_RGBA8 as usize);
    let chain = 64 + 16 + 16 + 16;
    assert!(job.remaining <= (1 << 20) - chain);
    // A second op 10 or an op 11 after it is a protocol error.
    assert_eq!(
        job.run(10, ALL as usize, &file, &mut [], &stop),
        Err(super::Error::INVALID)
    );
    assert_eq!(
        job.run(11, 0, b"{}", &mut [], &stop),
        Err(super::Error::INVALID)
    );
    let committed = job.run(13, 0, &[], &mut [], &stop).expect("seal");
    assert!(committed >= 65536 + chain);
    assert_eq!(job.run(6, 0, &[], &mut [], &stop), Ok(1));
    let mut out = vec![0; chain];
    assert_eq!(job.run(7, 0, &[], &mut out, &stop), Ok(chain));
    assert_eq!(out[..64], [3; 64]);
    // Grant exhaustion, oversized input, an out-of-range mask and cancellation.
    let mut small = Job {
        remaining: 16,
        grant: 1 << 20,
        ..Job::default()
    };
    assert_eq!(
        small.run(10, ALL as usize, &file, &mut [], &stop),
        Err(super::Error::LIMIT)
    );
    let mut tiny = Job {
        remaining: 1 << 20,
        grant: 8,
        ..Job::default()
    };
    assert_eq!(
        tiny.run(10, ALL as usize, &file, &mut [], &stop),
        Err(super::Error::LIMIT)
    );
    let mut wide = Job {
        remaining: 1 << 20,
        grant: 1 << 20,
        ..Job::default()
    };
    if usize::BITS > 32 {
        assert_eq!(
            wide.run(10, usize::MAX, &file, &mut [], &stop),
            Err(super::Error::INVALID)
        );
    }
    let cancelled = AtomicBool::new(true);
    assert_eq!(
        wide.run(10, ALL as usize, &file, &mut [], &cancelled),
        Err(super::Error::CANCEL)
    );
}
