//! Basis Universal transcoding tests (plan m10c F3a-3 3b, matrix row 8 and K17 proof).
use super::basis::{bound, state_bytes, Kind, Shape, Target, CAP, CODE, FIXED, LAST, LEAKED};
use super::ktx2::{parse, CAP_ASTC, CAP_BC7, CAP_ETC2, CAP_RGBA8, PRE_READY};
use crate::abi::{TEX_ASTC4X4, TEX_BC7, TEX_ETC2_RGBA8, TEX_RGBA8, TEX_RGBA8_CHAIN};
use std::sync::atomic::AtomicBool;

const HELMET_ETC1S: &[u8] = include_bytes!("../../tests/fixtures/basisu/helmet-etc1s.ktx2");

fn run(bytes: &[u8], mask: u32) -> Result<(super::ktx2::Info, Vec<u8>), i32> {
    let mut remaining = 256 << 20;
    let start = remaining;
    let out = parse(bytes, mask, &mut remaining, &AtomicBool::new(false)).map_err(|e| e.0);
    if let Ok((_, chain)) = &out {
        assert_eq!(
            start - remaining,
            chain.len(),
            "only the chain stays charged"
        );
    } else {
        assert_eq!(remaining, start);
    }
    out
}

#[test]
fn etc1s_transcodes_to_every_target() {
    for (mask, format) in [
        (CAP_ASTC | CAP_BC7 | CAP_ETC2 | CAP_RGBA8, TEX_ASTC4X4),
        (CAP_BC7 | CAP_ETC2 | CAP_RGBA8, TEX_BC7),
        (CAP_ETC2 | CAP_RGBA8, TEX_ETC2_RGBA8),
        (CAP_RGBA8, TEX_RGBA8),
        (PRE_READY | 0xF, TEX_RGBA8),
    ] {
        let (info, chain) = run(HELMET_ETC1S, mask).expect("the ETC1S fixture transcodes");
        assert_eq!(
            (
                info.format,
                info.width,
                info.height,
                info.srgb,
                info.transcoded
            ),
            (format, 768, 512, true, true)
        );
        assert_ne!(info.packed() & super::ktx2::RESULT_TRANSCODED, 0);
        let bytes = if format == TEX_RGBA8 {
            768 * 512 * 4
        } else {
            192 * 128 * 16
        };
        assert_eq!(chain.len(), bytes);
        let (peak, cap) = LAST.with(std::cell::Cell::get);
        assert!(peak > 0 && peak * 4 <= cap, "peak {peak} cap {cap}");
    }
}

#[test]
fn bound_is_monotonic_and_fixed_dominates_small_files() {
    let s = Shape {
        kind: Kind::Uastc,
        width: 4,
        height: 4,
        levels: 1,
        scheme: 0,
        dfd: 44,
        kvd: 0,
        endpoints: 0,
        selectors: 0,
        largest: 0,
        srgb: false,
    };
    let state = state_bytes();
    assert!(bound(&s, state) >= FIXED + state);
    assert!(
        bound(
            &Shape {
                scheme: 2,
                largest: 1 << 20,
                ..s
            },
            state
        ) > bound(&s, state) + (2 << 20) - 1
    );
    assert_eq!(Target::choose(CAP_ASTC, 6, 8), Target::Rgba);
    assert_eq!(TEX_RGBA8_CHAIN, 10);
}

/// LSB-first bit writer over one 16-byte UASTC block.
fn put(block: &mut [u8; 16], at: &mut usize, value: u32, bits: usize) {
    for i in 0..bits {
        if value >> i & 1 != 0 {
            block[(*at + i) / 8] |= 1 << ((*at + i) % 8);
        }
    }
    *at += bits;
}

/// A UASTC solid-colour block (mode 8, code 0x17/5 bits) with ETC1 hints near the colour.
fn solid(r: u8, g: u8, b: u8, a: u8) -> [u8; 16] {
    let mut block = [0; 16];
    let mut at = 0;
    put(&mut block, &mut at, 0x17, 5);
    for c in [r, g, b, a] {
        put(&mut block, &mut at, u32::from(c), 8);
    }
    put(&mut block, &mut at, 1, 1);
    put(&mut block, &mut at, 0, 3);
    put(&mut block, &mut at, 2, 2);
    for c in [r, g, b] {
        put(&mut block, &mut at, (u32::from(c) * 31 + 127) / 255, 5);
    }
    block
}

/// Colour of block (`x`, `y`) of `level` in the synthetic fixtures.
pub fn colour(level: u32, x: u32, y: u32) -> [u8; 4] {
    [
        (40 * x + 20 * level).min(255) as u8,
        (60 * y + 30).min(255) as u8,
        (200 - 30 * level.min(6)) as u8,
        if level.is_multiple_of(2) { 255 } else { 128 },
    ]
}

/// UASTC payload of `level` (row-major solid blocks).
fn uastc_level(width: u32, height: u32, level: u32) -> Vec<u8> {
    let (across, down) = ((width >> level).max(1), (height >> level).max(1));
    let mut out = Vec::new();
    for row in 0..down.div_ceil(4) {
        for column in 0..across.div_ceil(4) {
            let [r, g, b, a] = colour(level, column, row);
            out.extend_from_slice(&solid(r, g, b, a));
        }
    }
    out
}

/// A Zstd frame of raw blocks (single segment, 4-byte content size), no compressor needed.
pub fn zstd_raw(data: &[u8]) -> Vec<u8> {
    let mut out = vec![0x28, 0xB5, 0x2F, 0xFD, 0xA0];
    out.extend_from_slice(&(data.len() as u32).to_le_bytes());
    let chunks: Vec<&[u8]> = data.chunks(1 << 17).collect();
    for (i, chunk) in chunks.iter().enumerate() {
        let last = u32::from(i + 1 == chunks.len());
        let header = last | (chunk.len() as u32) << 3;
        out.extend_from_slice(&header.to_le_bytes()[..3]);
        out.extend_from_slice(chunk);
    }
    out
}

/// A 2D UASTC KTX2 file: `levels` stored levels, supercompression `scheme` (0 raw, 2 Zstd), sRGB or linear.
pub fn uastc_file(w: u32, h: u32, levels: u32, scheme: u32, srgb: bool) -> Vec<u8> {
    let payloads: Vec<(Vec<u8>, u64)> = (0..levels)
        .map(|l| {
            let raw = uastc_level(w, h, l);
            let len = raw.len() as u64;
            (if scheme == 2 { zstd_raw(&raw) } else { raw }, len)
        })
        .collect();
    let index = 80 + 24 * levels as usize;
    let dfd_at = index;
    let mut f = vec![0_u8; dfd_at + 44];
    f[..12].copy_from_slice(&super::ktx2::IDENTIFIER);
    for (at, v) in [
        (16, 1_u32),
        (20, w),
        (24, h),
        (36, 1),
        (40, levels),
        (44, scheme),
    ] {
        f[at..at + 4].copy_from_slice(&v.to_le_bytes());
    }
    f[48..52].copy_from_slice(&(dfd_at as u32).to_le_bytes());
    f[52..56].copy_from_slice(&44_u32.to_le_bytes());
    let dfd = &mut f[dfd_at..];
    dfd[0..4].copy_from_slice(&44_u32.to_le_bytes());
    dfd[8..12].copy_from_slice(&(2_u32 | 40 << 16).to_le_bytes());
    dfd[12] = 166;
    dfd[13] = 1;
    dfd[14] = if srgb { 2 } else { 1 };
    dfd[16] = 3;
    dfd[17] = 3;
    dfd[20] = 16;
    dfd[28..32].copy_from_slice(&(127_u32 << 16 | 3 << 24).to_le_bytes());
    dfd[36..40].copy_from_slice(&u32::MAX.to_le_bytes());
    // Data smallest level first, 16-aligned.
    for l in (0..levels as usize).rev() {
        while !f.len().is_multiple_of(16) {
            f.push(0);
        }
        let at = 80 + 24 * l;
        let offset = f.len() as u64;
        let (data, raw) = &payloads[l];
        f[at..at + 8].copy_from_slice(&offset.to_le_bytes());
        f[at + 8..at + 16].copy_from_slice(&(data.len() as u64).to_le_bytes());
        f[at + 16..at + 24].copy_from_slice(&raw.to_le_bytes());
        f.extend_from_slice(data);
    }
    f
}

pub fn fnv(bytes: &[u8]) -> u64 {
    bytes.iter().fold(0xcbf2_9ce4_8422_2325, |h, b| {
        (h ^ u64::from(*b)).wrapping_mul(0x100_0000_01b3)
    })
}

const MASKS: [u32; 4] = [
    CAP_ASTC | CAP_RGBA8,
    CAP_BC7 | CAP_RGBA8,
    CAP_ETC2 | CAP_RGBA8,
    CAP_RGBA8,
];

/// Outputs of every target, pinned to the hashes of the pinned tag's *full* `basisu_transcoder_init()` (built with
/// `RAVIA_BASISU_FULL_INIT=1` and `INIT_CAP` raised to 64 MiB, which its tables need): the wrapper's LDR-only init must transcode identically.
#[test]
fn outputs_match_the_full_initialization() {
    let files = [
        HELMET_ETC1S.to_vec(),
        uastc_file(16, 8, 5, 0, true),
        uastc_file(16, 8, 5, 2, false),
        uastc_file(12, 12, 1, 0, true),
    ];
    let expected: [[(u32, usize, u64); 4]; 4] = [
        [
            (TEX_ASTC4X4, 393_216, 0x29bc_1d0f_7c9c_bdc4),
            (TEX_BC7, 393_216, 0x958c_76e0_e9ad_a600),
            (TEX_ETC2_RGBA8, 393_216, 0x560d_6d71_d7ac_6ac6),
            (TEX_RGBA8, 1_572_864, 0x86db_5c77_90f9_c941),
        ],
        [
            (TEX_ASTC4X4, 208, 0xf51e_0413_936d_3d78),
            (TEX_BC7, 208, 0x6fad_965f_f308_9fde),
            (TEX_ETC2_RGBA8, 208, 0xec3f_1b2a_b10c_791a),
            (TEX_RGBA8_CHAIN, 684, 0x8bcf_42cf_7362_76e2),
        ],
        [
            (TEX_ASTC4X4, 208, 0xf51e_0413_936d_3d78),
            (TEX_BC7, 208, 0x6fad_965f_f308_9fde),
            (TEX_ETC2_RGBA8, 208, 0xec3f_1b2a_b10c_791a),
            (TEX_RGBA8_CHAIN, 684, 0x8bcf_42cf_7362_76e2),
        ],
        [
            (TEX_ASTC4X4, 144, 0xc1fc_dfbc_3e9f_8106),
            (TEX_BC7, 144, 0x178f_c267_33b7_631f),
            (TEX_ETC2_RGBA8, 144, 0xb615_4b03_0540_d0a5),
            (TEX_RGBA8, 576, 0x4747_526f_0ab8_e8a5),
        ],
    ];
    for (i, f) in files.iter().enumerate() {
        for (m, (format, len, hash)) in MASKS.iter().zip(expected[i]) {
            let (info, chain) = run(f, *m).unwrap_or_else(|e| panic!("file {i} mask {m}: {e}"));
            assert_eq!(
                (info.format, chain.len(), fnv(&chain)),
                (format, len, hash),
                "file {i} mask {m}"
            );
        }
    }
}

#[test]
fn uastc_raster_levels_hold_the_encoded_colours() {
    for scheme in [0, 2] {
        let (info, chain) = run(&uastc_file(16, 8, 5, scheme, true), CAP_RGBA8).expect("uastc");
        assert_eq!(
            (info.format, info.levels, info.srgb),
            (TEX_RGBA8_CHAIN, 5, true)
        );
        let mut at = 0;
        for level in 0..5 {
            let (w, h) = ((16 >> level).max(1_u32), (8 >> level).max(1_u32));
            for y in 0..h {
                for x in 0..w {
                    let p = at + 4 * (y * w + x) as usize;
                    assert_eq!(
                        chain[p..p + 4],
                        colour(level, x / 4, y / 4),
                        "level {level} ({x},{y})"
                    );
                }
            }
            at += (4 * w * h) as usize;
        }
        assert_eq!(at, chain.len());
    }
    // Linear transfer, base not a multiple of 4: RGBA8 even when ASTC is available, single level generates mips.
    let (info, chain) =
        run(&uastc_file(6, 5, 1, 0, false), CAP_ASTC | CAP_RGBA8).expect("odd base");
    assert_eq!(
        (info.format, info.levels, info.srgb, chain.len()),
        (TEX_RGBA8, 0, false, 6 * 5 * 4)
    );
    assert_eq!(chain[..4], colour(0, 0, 0));
}

#[test]
fn invalid_and_unsupported_basis_files_fail_closed() {
    type Edit = fn(&mut Vec<u8>, &dyn Fn(&mut Vec<u8>, usize, u32), usize, usize);
    let good = uastc_file(16, 8, 5, 0, true);
    let set = |f: &mut Vec<u8>, at: usize, v: u32| f[at..at + 4].copy_from_slice(&v.to_le_bytes());
    let dfd = 80 + 24 * 5;
    let level0 = 80;
    let cases: [(Edit, i32); 16] = [
        (|f, s, _, _| s(f, 44, 1), 3),       // UASTC with BasisLZ
        (|f, s, _, _| s(f, 44, 6), 4),       // XUASTC scheme
        (|f, s, _, _| s(f, 44, 3), 4),       // ZLIB
        (|f, _, d, _| f[d + 12] = 170, 4),   // XUASTC model
        (|f, _, d, _| f[d + 12] = 99, 3),    // unknown model
        (|f, s, _, _| s(f, 16, 2), 3),       // typeSize
        (|f, s, _, _| s(f, 36, 6), 4),       // cube
        (|f, s, _, _| s(f, 32, 2), 4),       // array
        (|f, s, _, _| s(f, 36, 0), 3),       // faceCount 0
        (|f, s, _, _| s(f, 20, 20_000), 4),  // over MAX_EDGE
        (|f, s, _, _| s(f, 40, 3), 3),       // partial chain
        (|f, _, d, _| f[d + 15] = 1, 4),     // premultiplied
        (|f, _, d, _| f[d + 14] = 7, 3),     // transfer
        (|f, _, d, _| f[d + 16] = 5, 3),     // block dims
        (|f, s, _, l| s(f, l + 16, 999), 3), // uncompressed ≠ length
        (|f, s, _, _| s(f, 40, 0), 4),       // levelCount 0
    ];
    for (i, (edit, expected)) in cases.iter().enumerate() {
        let mut f = good.clone();
        edit(&mut f, &set, dfd, level0);
        assert_eq!(run(&f, MASKS[0]).err(), Some(*expected), "case {i}");
    }
    // Zstd: the declared uncompressed size must be the UASTC level size; a corrupt frame fails as malformed.
    let mut z = uastc_file(16, 8, 5, 2, false);
    set(&mut z, level0 + 16, 64);
    assert_eq!(run(&z, MASKS[0]).err(), Some(3));
    let mut z = uastc_file(16, 8, 1, 2, false);
    let offset = u64::from_le_bytes(z[level0..level0 + 8].try_into().unwrap()) as usize;
    z[offset] ^= 0xFF;
    assert_eq!(run(&z, MASKS[0]).err(), Some(3));
}

#[test]
fn etc1s_global_data_is_validated_before_transcoding() {
    let sgd = u64::from_le_bytes(HELMET_ETC1S[64..72].try_into().unwrap()) as usize;
    let len = u64::from_le_bytes(HELMET_ETC1S[72..80].try_into().unwrap()) as usize;
    assert_eq!(len, 20_127);
    let edits: [(usize, u8); 6] = [
        (sgd, 0),              // endpoint count low byte (count → 0 needs both bytes)
        (sgd + 4, 0xFF),       // endpoint byte length → sum mismatch
        (sgd + 20 + 8, 0xFF),  // rgb slice length past the level
        (sgd + 20 + 4, 0xFF),  // rgb slice offset past the level
        (sgd + 20 + 19, 0xFF), // alpha slice length past the level
        (sgd + 12, 0xFF),      // tables byte length → sum mismatch
    ];
    for (i, (at, v)) in edits.iter().enumerate() {
        let mut f = HELMET_ETC1S.to_vec();
        f[*at] = *v;
        if i == 0 {
            f[at + 1] = 0;
        }
        assert_eq!(run(&f, MASKS[0]).err(), Some(3), "edit {i}");
    }
    let mut f = HELMET_ETC1S.to_vec();
    f[64..80].fill(0);
    assert_eq!(
        run(&f, MASKS[0]).err(),
        Some(3),
        "BasisLZ without global data"
    );
}

#[test]
fn grant_and_cancellation_are_honoured() {
    let f = uastc_file(16, 8, 5, 2, false);
    let mut small = 4096;
    let e = parse(&f, MASKS[0], &mut small, &AtomicBool::new(false)).err();
    assert_eq!(
        (e.map(|e| e.0), small),
        (Some(5), 4096),
        "the bound is refused and the chain charge returned"
    );
    let mut remaining = 64 << 20;
    assert_eq!(
        parse(&f, MASKS[0], &mut remaining, &AtomicBool::new(true))
            .err()
            .map(|e| e.0),
        Some(6)
    );
}

/// K17 (e): a seeded mutation corpus over ETC1S and UASTC Zstd files — every run returns (no abort), only codes
/// 3, 4 or 5 fail, and the arena peak never exceeds the closed-form bound.
#[test]
fn arena_peaks_stay_under_the_bound() {
    let seeds = [
        HELMET_ETC1S.to_vec(),
        uastc_file(64, 32, 7, 2, true),
        uastc_file(32, 32, 6, 0, false),
    ];
    let mut x: u64 = 0x9E37_79B9_7F4A_7C15;
    let mut next = move || {
        x ^= x << 13;
        x ^= x >> 7;
        x ^= x << 17;
        x
    };
    let (mut ok, mut failed, mut worst) = (0, 0, 0.0_f64);
    let rounds = std::env::var("RAVIA_K17_ROUNDS")
        .ok()
        .and_then(|v| v.parse().ok())
        .unwrap_or(3000_usize);
    for round in 0..rounds {
        let seed = &seeds[round % seeds.len()];
        let mut f = seed.clone();
        for _ in 0..=next() % 4 {
            let at = (next() as usize) % f.len();
            let at = if next() % 3 == 0 {
                at % 160.min(f.len())
            } else {
                at
            };
            f[at] = next() as u8;
        }
        if next() % 16 == 0 {
            f.truncate((next() as usize) % f.len());
        }
        LAST.with(|c| c.set((0, 0)));
        match run(&f, MASKS[(round / 3) % 4]) {
            Ok(_) => ok += 1,
            Err(code) => {
                assert!(matches!(code, 3..=5), "round {round}: code {code}");
                failed += 1;
            }
        }
        let (peak, cap) = LAST.with(std::cell::Cell::get);
        assert!(peak <= cap, "round {round}: peak {peak} > cap {cap}");
        if cap > 0 && peak as f64 / cap as f64 > worst {
            worst = peak as f64 / cap as f64;
        }
    }
    eprintln!("K17 corpus: {ok} transcoded, {failed} rejected, worst peak/cap {worst:.3}");
    assert!(
        ok > 100 && failed > 100 && worst < 0.9,
        "at least 10 % headroom"
    );
}

#[test]
fn any_precompressed_bit_accepts_files_the_mask_lacks() {
    let astc = super::tests_ktx2::Ktx2::new(157, 8, 8, 1, 0).bytes();
    assert_eq!(run(&astc, CAP_RGBA8).err(), Some(4));
    let (info, _) = run(&astc, CAP_RGBA8 | super::ktx2::ANY_PRECOMPRESSED)
        .expect("validated for a later device");
    assert_eq!((info.format, info.transcoded), (TEX_ASTC4X4, false));
    let (info, _) = run(
        &uastc_file(16, 8, 5, 0, true),
        CAP_BC7 | super::ktx2::ANY_PRECOMPRESSED,
    )
    .expect("basis");
    assert_eq!(
        info.format, TEX_BC7,
        "bits 0–3 still choose the Basis target"
    );
}

/// K17: every refusal inside the vendored transcoder, at any point of its allocation sequence, ends the call with
/// Limit (code 5); the vendored frames unwind and free their blocks, and the process never aborts. The small UASTC
/// files are swept at every byte of their peak; the ETC1S fixture is sampled at about 400 points.
#[test]
fn refused_allocations_anywhere_return_limit_without_aborting() {
    let files = [
        (HELMET_ETC1S.to_vec(), false),
        (uastc_file(64, 32, 7, 2, true), true),
        (uastc_file(32, 32, 6, 0, false), true),
    ];
    let mut unwound = 0;
    let mut refusals = 0;
    for (f, exhaustive) in &files {
        for mask in [CAP_ASTC | CAP_RGBA8, CAP_RGBA8] {
            LAST.with(|c| c.set((0, 0)));
            assert!(run(f, mask).is_ok());
            let (peak, _) = LAST.with(std::cell::Cell::get);
            let step = if *exhaustive { 1 } else { (peak / 397).max(1) };
            let mut cap = 0;
            while cap < peak {
                CAP.with(|c| c.set(Some(cap)));
                LEAKED.with(|c| c.set(0));
                CODE.with(|c| c.set(0));
                assert_eq!(run(f, mask).err(), Some(5), "cap {cap} of peak {peak}");
                assert_eq!(
                    LEAKED.with(std::cell::Cell::get),
                    0,
                    "cap {cap}: unwinding freed every block"
                );
                unwound += usize::from(CODE.with(std::cell::Cell::get) == 3);
                refusals += 1;
                cap += step;
            }
            CAP.with(|c| c.set(None));
        }
    }
    assert!(refusals > 1000, "{refusals} refusals swept");
    assert!(
        unwound > 0,
        "some refusals land in non-try containers and unwind"
    );
}
