//! Precompressed chain uploads (plan F3a-3 matrix rows 1, 3 and 5, renderer half): formats 7–10
//! upload level 0 or the full chain with D10 bytes equal to `byte_len`, invalid records drop the
//! slot before any byte is read, state-only records inherit the resident chain and re-view on a
//! colour-space change, and the capability query follows the device and resync epoch.

use crate::abi::{
    RaviaThreeRelease, RaviaThreeTexture, RELEASE_TEXTURE, TEXF_FLIP_Y, TEXF_GENERATE_MIPMAPS,
    TEXF_SHARE, TEX_ASTC4X4, TEX_BC7, TEX_COLOR_SPACE_SRGB, TEX_ETC2_RGBA8, TEX_RGBA8_CHAIN,
};
use crate::loaders::ktx2::{CAP_ASTC, CAP_BC7, CAP_ETC2, CAP_RGBA8};
use crate::loaders::levels::{chain_bytes, full_levels};
use crate::tests::Harness;
use crate::tests_textures::{read_texture, submit_textures, texture_record, warmed};

/// Formats the test device can sample, with their feature.
fn supported(h: &Harness) -> Vec<u32> {
    let f = h.device.features();
    [
        (TEX_ASTC4X4, wgpu::Features::TEXTURE_COMPRESSION_ASTC),
        (TEX_BC7, wgpu::Features::TEXTURE_COMPRESSION_BC),
        (TEX_ETC2_RGBA8, wgpu::Features::TEXTURE_COMPRESSION_ETC2),
        (TEX_RGBA8_CHAIN, wgpu::Features::empty()),
    ]
    .into_iter()
    .filter(|(_, feature)| f.contains(*feature))
    .map(|(format, _)| format)
    .collect()
}

fn chain(format: u32, w: u32, h: u32, levels: u32) -> Vec<u8> {
    let n = chain_bytes(format, w, h, levels).expect("size");
    (0..n).map(|i| (i % 251) as u8).collect()
}

#[test]
fn chains_upload_with_exact_bytes_and_levels() {
    let mut h = warmed(8);
    let formats = supported(&h);
    // Apple Silicon Metal exposes every compressed family (plan §10: assert, never skip, there).
    if cfg!(target_os = "macos") && cfg!(target_arch = "aarch64") {
        assert_eq!(formats.len(), 4, "ASTC, BC7 and ETC2 on Apple Silicon");
    }
    let mut slot = 1;
    for &format in &formats {
        for (w, ht) in [(4, 4), (12, 20), (64, 16)] {
            for levels in [1, full_levels(w, ht)] {
                let data = chain(format, w, ht, levels);
                let mut rec = texture_record(slot, w, ht, format, &data);
                rec.color_space = slot % 2;
                let info = submit_textures(&mut h, &[rec], &[]);
                assert_eq!(info.errors, 0, "format {format} {w}x{ht} levels {levels}");
                let t = h.renderer.textures.get(slot).expect("resident");
                assert_eq!((t.levels, t.bytes), (levels, data.len() as u64));
                assert_eq!(t.texture.mip_level_count(), levels);
                assert!(!t.texture.format().is_srgb(), "linear base format");
                slot += 1;
            }
        }
    }
    let bytes: u64 = h.renderer.textures.bytes();
    assert_eq!(h.renderer.query_info().texture_bytes, bytes);
}

#[test]
fn rgba8_chains_keep_every_explicit_level() {
    let mut h = warmed(8);
    let data = chain(TEX_RGBA8_CHAIN, 5, 3, 3);
    let rec = texture_record(1, 5, 3, TEX_RGBA8_CHAIN, &data);
    assert_eq!(submit_textures(&mut h, &[rec], &[]).errors, 0);
    let texture = &h.renderer.textures.get(1).expect("resident").texture;
    assert_eq!(read_texture(&h, texture, 0, 4), data[..60]);
    assert_eq!(read_texture(&h, texture, 1, 4), data[60..68]);
    assert_eq!(read_texture(&h, texture, 2, 4), data[68..72]);
}

#[test]
fn invalid_chain_records_drop_the_slot_before_reading() {
    let mut h = warmed(8);
    let data = chain(TEX_RGBA8_CHAIN, 4, 4, 3);
    let good = texture_record(1, 4, 4, TEX_RGBA8_CHAIN, &data);
    assert_eq!(submit_textures(&mut h, &[good], &[]).textures, 1);
    let block = chain(TEX_BC7, 8, 8, 1);
    let cases = [
        RaviaThreeTexture {
            byte_len: 70,
            ..good
        }, // neither level 0 nor the full chain
        RaviaThreeTexture {
            flags: TEXF_FLIP_Y,
            ..good
        },
        RaviaThreeTexture {
            flags: TEXF_GENERATE_MIPMAPS,
            ..good
        },
        RaviaThreeTexture {
            color_space: 7,
            ..good
        },
        RaviaThreeTexture { wrap_t: 4, ..good },
        RaviaThreeTexture { data: 0, ..good }, // null data with a length
        RaviaThreeTexture {
            width: 6,
            ..texture_record(1, 6, 8, TEX_BC7, &block)
        }, // block base not a multiple of 4
        RaviaThreeTexture { width: 0, ..good },
        RaviaThreeTexture {
            slot: crate::resources::MAX_SLOTS,
            ..good
        },
    ];
    for (i, case) in cases.iter().enumerate() {
        let info = submit_textures(&mut h, &[good, *case], &[]);
        assert_eq!(info.errors, 1, "case {i}");
        assert_eq!(info.textures_rejected, 1, "case {i}");
    }
}

#[test]
fn state_only_records_inherit_the_chain_and_review_the_colour_space() {
    let mut h = warmed(8);
    let data = chain(TEX_RGBA8_CHAIN, 8, 8, 4);
    let full = texture_record(3, 8, 8, TEX_RGBA8_CHAIN, &data);
    assert_eq!(submit_textures(&mut h, &[full], &[]).errors, 0);
    let id = h.renderer.textures.get(3).expect("resident").id;
    let state = RaviaThreeTexture {
        data: 0,
        byte_len: 0,
        version: 2,
        color_space: TEX_COLOR_SPACE_SRGB,
        ..full
    };
    assert_eq!(submit_textures(&mut h, &[state], &[]).errors, 0);
    let t = h.renderer.textures.get(3).expect("still resident");
    assert_eq!((t.id, t.levels, t.color_space, t.version), (id, 4, 1, 2));
    // Same texture, re-uploaded in place under the other colour space.
    let again = RaviaThreeTexture { version: 3, ..full };
    assert_eq!(submit_textures(&mut h, &[again], &[]).errors, 0);
    assert_eq!(h.renderer.textures.get(3).expect("resident").id, id);
    for bad in [
        RaviaThreeTexture { width: 16, ..state },
        RaviaThreeTexture {
            format: TEX_ETC2_RGBA8,
            ..state
        },
        RaviaThreeTexture { slot: 9, ..state },
    ] {
        assert_eq!(submit_textures(&mut h, &[bad], &[]).errors, 1);
    }
}

#[test]
fn caps_follow_the_cached_device_and_epoch() {
    let mut h = Harness::new(8);
    let (mask, epoch) = h.renderer.asset_caps();
    assert_eq!(mask, CAP_RGBA8, "RGBA8 only before a device is cached");
    h.render().expect("warm-up");
    let (ready, same) = h.renderer.asset_caps();
    let f = h.device.features();
    assert_eq!(
        ready & CAP_ASTC != 0,
        f.contains(wgpu::Features::TEXTURE_COMPRESSION_ASTC)
    );
    assert_eq!(
        ready & CAP_BC7 != 0,
        f.contains(wgpu::Features::TEXTURE_COMPRESSION_BC)
    );
    assert_eq!(
        ready & CAP_ETC2 != 0,
        f.contains(wgpu::Features::TEXTURE_COMPRESSION_ETC2)
    );
    assert_eq!(ready & CAP_RGBA8, CAP_RGBA8);
    assert_eq!(same, epoch);
    h.renderer.forget_device();
    assert_eq!(h.renderer.asset_caps(), (CAP_RGBA8, epoch.wrapping_add(1)));
}

/// Slots that share a chain (K14): one GPU texture with two views, its bytes counted once and held
/// until the last slot goes, in either release order.
#[test]
fn shared_records_use_one_texture_counted_once() {
    let release = |slot| RaviaThreeRelease {
        kind: RELEASE_TEXTURE,
        slot,
    };
    for first in [1, 2] {
        let mut h = warmed(8);
        let data = chain(TEX_RGBA8_CHAIN, 8, 8, 4);
        let full = texture_record(1, 8, 8, TEX_RGBA8_CHAIN, &data);
        let shared = RaviaThreeTexture {
            slot: 2,
            flags: TEXF_SHARE,
            color_space: TEX_COLOR_SPACE_SRGB,
            data: 1,
            byte_len: 0,
            ..full
        };
        // In one submit, as a scene's first frame sends them.
        let info = submit_textures(&mut h, &[full, shared], &[]);
        let bytes = data.len() as u64;
        assert_eq!(
            (info.errors, info.textures, info.texture_bytes),
            (0, 1, bytes)
        );
        let (a, b) = (
            h.renderer.textures.get(1).expect("source"),
            h.renderer.textures.get(2).expect("shared"),
        );
        assert!(a.texture == b.texture && a.id != b.id);
        assert_eq!((a.color_space, b.color_space, b.levels), (0, 1, 4));

        // A state-only record re-views the shared slot alone.
        let state = RaviaThreeTexture {
            flags: 0,
            data: 0,
            color_space: 0,
            ..shared
        };
        assert_eq!(submit_textures(&mut h, &[state], &[]).errors, 0);

        // The survivor keeps the texture and its bytes; the last release returns them.
        let info = submit_textures(&mut h, &[], &[release(first)]);
        assert_eq!((info.textures, info.texture_bytes), (1, bytes));
        let left = h.renderer.textures.get(3 - first).expect("survivor");
        assert_eq!(read_texture(&h, &left.texture, 0, 4), data[..256]);
        let info = submit_textures(&mut h, &[], &[release(3 - first)]);
        assert_eq!((info.textures, info.texture_bytes), (0, 0));
    }
}

#[test]
fn new_bytes_leave_the_other_sharers_alone_and_bad_shares_are_rejected() {
    let mut h = warmed(8);
    let data = chain(TEX_RGBA8_CHAIN, 8, 8, 4);
    let other = vec![7_u8; data.len()];
    let full = texture_record(1, 8, 8, TEX_RGBA8_CHAIN, &data);
    let shared = RaviaThreeTexture {
        slot: 2,
        flags: TEXF_SHARE,
        data: 1,
        byte_len: 0,
        ..full
    };
    assert_eq!(submit_textures(&mut h, &[full, shared], &[]).errors, 0);
    let bytes = data.len() as u64;
    let replaced = texture_record(1, 8, 8, TEX_RGBA8_CHAIN, &other);
    let info = submit_textures(&mut h, &[replaced], &[]);
    assert_eq!((info.textures, info.texture_bytes), (2, 2 * bytes));
    let kept = &h.renderer.textures.get(2).expect("sharer").texture;
    assert_eq!(read_texture(&h, kept, 0, 4), data[..256]);

    // The sharer follows to the new texture; the old one goes with its last slot.
    let info = submit_textures(&mut h, &[shared], &[]);
    assert_eq!((info.textures, info.texture_bytes), (1, bytes));

    for bad in [
        RaviaThreeTexture { data: 2, ..shared }, // itself
        RaviaThreeTexture { data: 9, ..shared }, // not resident
        RaviaThreeTexture {
            data: u64::MAX,
            ..shared
        },
        RaviaThreeTexture {
            // A real pointer: `data` with a length is always read as one.
            data: data.as_ptr() as u64,
            byte_len: 4,
            ..shared
        },
        RaviaThreeTexture { width: 4, ..shared },
        RaviaThreeTexture {
            flags: TEXF_SHARE | TEXF_FLIP_Y,
            ..shared
        },
        RaviaThreeTexture {
            format: crate::abi::TEX_RGBA8,
            ..shared
        },
    ] {
        let info = submit_textures(&mut h, &[bad], &[]);
        assert_eq!((info.errors, info.textures_rejected), (1, 1), "{bad:?}");
        assert_eq!((info.textures, info.texture_bytes), (1, bytes));
        assert_eq!(submit_textures(&mut h, &[shared], &[]).errors, 0);
    }
    h.renderer.textures.purge();
    assert_eq!(h.renderer.textures.bytes(), 0);
}

#[test]
fn an_ordinary_upload_does_not_write_into_a_shared_chain() {
    let mut h = warmed(8);
    let data = chain(TEX_RGBA8_CHAIN, 8, 8, 1);
    let full = texture_record(1, 8, 8, TEX_RGBA8_CHAIN, &data);
    let shared = RaviaThreeTexture {
        slot: 2,
        flags: TEXF_SHARE,
        data: 1,
        byte_len: 0,
        ..full
    };
    assert_eq!(submit_textures(&mut h, &[full, shared], &[]).errors, 0);
    let other = vec![7_u8; data.len()];
    let ordinary = texture_record(1, 8, 8, crate::abi::TEX_RGBA8, &other);
    let info = submit_textures(&mut h, &[ordinary], &[]);
    let kept = &h.renderer.textures.get(2).expect("sharer").texture;
    assert_eq!(read_texture(&h, kept, 0, 4), data);
    let bytes = data.len() as u64;
    assert_eq!((info.textures, info.texture_bytes), (2, 2 * bytes));
}

#[test]
fn an_ordinary_upload_does_not_reuse_an_unshared_chain() {
    // An explicit chain cannot be rendered to, so generated mipmaps need a texture of their own.
    let mut h = warmed(8);
    let data = chain(TEX_RGBA8_CHAIN, 8, 8, 4);
    let full = texture_record(1, 8, 8, TEX_RGBA8_CHAIN, &data);
    assert_eq!(submit_textures(&mut h, &[full], &[]).errors, 0);
    let pixels = vec![7_u8; 256];
    let mut ordinary = texture_record(1, 8, 8, crate::abi::TEX_RGBA8, &pixels);
    ordinary.flags = TEXF_GENERATE_MIPMAPS;
    let info = submit_textures(&mut h, &[ordinary], &[]);
    assert_eq!((info.errors, info.textures), (0, 1));
    let texture = &h.renderer.textures.get(1).expect("resident").texture;
    assert_eq!(read_texture(&h, texture, 0, 4), pixels);
    assert_eq!(read_texture(&h, texture, 1, 4), pixels[..64]);

    // One level: the chain's sRGB view must not survive a linear image.
    let one = chain(TEX_RGBA8_CHAIN, 8, 8, 1);
    let mut srgb = texture_record(2, 8, 8, TEX_RGBA8_CHAIN, &one);
    srgb.color_space = TEX_COLOR_SPACE_SRGB;
    assert_eq!(submit_textures(&mut h, &[srgb], &[]).errors, 0);
    let before = h.renderer.textures.get(2).expect("resident").id;
    let linear = texture_record(2, 8, 8, crate::abi::TEX_RGBA8, &pixels);
    assert_eq!(submit_textures(&mut h, &[linear], &[]).errors, 0);
    assert_ne!(h.renderer.textures.get(2).expect("resident").id, before);
}
