//! Native texture tests (plan F2b must-fail row 6, Rust half): D3 formats and texels, flipY,
//! premultiply, `f32` → `f16`, mip policy and in-`submit` generation, invalid records, deferral,
//! state-only records and the D10 byte formula.

use crate::abi::RaviaThreeRelease;
use crate::abi::{
    RaviaThreeTexture, FILTER_LINEAR, FILTER_LINEAR_MIPMAP_LINEAR, FILTER_LINEAR_MIPMAP_NEAREST,
    FILTER_NEAREST, FILTER_NEAREST_MIPMAP_LINEAR, INFO_UPLOADS_DEFERRED, RELEASE_TEXTURE,
    TEXF_FLIP_Y, TEXF_GENERATE_MIPMAPS, TEXF_PREMULTIPLY_ALPHA, TEX_COLOR_SPACE_SRGB, TEX_R16F,
    TEX_R32F, TEX_R8, TEX_RG8, TEX_RGBA16F, TEX_RGBA32F, TEX_RGBA8, WRAP_CLAMP_TO_EDGE,
    WRAP_MIRRORED_REPEAT, WRAP_REPEAT,
};
use crate::tests::{frame_desc, Harness};
use crate::textures::{f32_to_f16_bits, mip_levels, texture_bytes, SamplerKey};

/// A pixel record for `data` (pointer valid while `data` lives).
pub fn texture_record(
    slot: u32,
    width: u32,
    height: u32,
    format: u32,
    data: &[u8],
) -> RaviaThreeTexture {
    RaviaThreeTexture {
        slot,
        version: 1,
        width,
        height,
        format,
        color_space: 0,
        flags: 0,
        wrap_s: WRAP_CLAMP_TO_EDGE,
        wrap_t: WRAP_CLAMP_TO_EDGE,
        mag_filter: FILTER_NEAREST,
        min_filter: FILTER_NEAREST,
        anisotropy: 1,
        data: data.as_ptr() as u64,
        byte_len: data.len() as u64,
    }
}

/// Harness with a device already cached (one empty render), so textures are consumed.
pub fn warmed(size: u32) -> Harness {
    let mut h = Harness::new(size);
    h.render().expect("warm-up clear");
    h
}

/// Submits only texture records (and releases).
pub fn submit_textures(
    h: &mut Harness,
    textures: &[RaviaThreeTexture],
    releases: &[RaviaThreeRelease],
) -> crate::abi::RaviaThreeInfo {
    let desc = frame_desc(3.0, [0.0; 4]);
    h.submit_textured(&desc, &[], &[], &[], releases, textures, &[])
}

/// Reads mip `level` of `texture` as tightly packed rows (`bpp` bytes per texel).
pub fn read_texture(h: &Harness, texture: &wgpu::Texture, level: u32, bpp: u32) -> Vec<u8> {
    let width = (texture.width() >> level).max(1);
    let height = (texture.height() >> level).max(1);
    let stride = (width * bpp).next_multiple_of(256);
    let buffer = h.device.create_buffer(&wgpu::BufferDescriptor {
        label: Some("ravia_three_test_texture_readback"),
        size: u64::from(stride * height),
        usage: wgpu::BufferUsages::COPY_DST | wgpu::BufferUsages::MAP_READ,
        mapped_at_creation: false,
    });
    let mut encoder = h
        .device
        .create_command_encoder(&wgpu::CommandEncoderDescriptor::default());
    encoder.copy_texture_to_buffer(
        wgpu::TexelCopyTextureInfo {
            texture,
            mip_level: level,
            origin: wgpu::Origin3d::ZERO,
            aspect: wgpu::TextureAspect::All,
        },
        wgpu::TexelCopyBufferInfo {
            buffer: &buffer,
            layout: wgpu::TexelCopyBufferLayout {
                offset: 0,
                bytes_per_row: Some(stride),
                rows_per_image: Some(height),
            },
        },
        wgpu::Extent3d {
            width,
            height,
            depth_or_array_layers: 1,
        },
    );
    h.queue.submit(Some(encoder.finish()));
    let slice = buffer.slice(..);
    slice.map_async(wgpu::MapMode::Read, |r| r.expect("map"));
    h.device.poll(wgpu::Maintain::Wait);
    let data = slice.get_mapped_range();
    let row = (width * bpp) as usize;
    (0..height as usize)
        .flat_map(|y| {
            data[y * stride as usize..y * stride as usize + row]
                .iter()
                .copied()
        })
        .collect()
}

fn resident(h: &Harness, slot: u32) -> &wgpu::Texture {
    &h.renderer.textures.get(slot).expect("resident").texture
}

fn f32_bytes(values: &[f32]) -> Vec<u8> {
    values.iter().flat_map(|v| v.to_le_bytes()).collect()
}

fn f16_bytes(values: &[f32]) -> Vec<u8> {
    values
        .iter()
        .flat_map(|v| f32_to_f16_bits(*v).to_le_bytes())
        .collect()
}

/// Decodes IEEE half bits exactly.
fn half_to_f32(bits: u16) -> f32 {
    let sign = if bits & 0x8000 == 0 { 1.0 } else { -1.0 };
    let exponent = i32::from((bits >> 10) & 0x1f);
    let mantissa = f32::from(bits & 0x3ff);
    match exponent {
        0 => sign * mantissa * 2f32.powi(-24),
        31 if mantissa == 0.0 => sign * f32::INFINITY,
        31 => f32::NAN,
        e => sign * (1.0 + mantissa / 1024.0) * 2f32.powi(e - 15),
    }
}

#[test]
fn f32_to_f16_rounds_to_nearest_even() {
    let cases: [(f32, u16); 16] = [
        (0.0, 0x0000),
        (-0.0, 0x8000),
        (1.0, 0x3c00),
        (-2.0, 0xc000),
        (0.333_333_34, 0x3555),
        (65504.0, 0x7bff),
        (65519.0, 0x7bff),
        (65520.0, 0x7c00), // tie between 65504 and 65536 → even → +∞
        (1e9, 0x7c00),
        (-1e9, 0xfc00),
        (f32::INFINITY, 0x7c00),
        (f32::NEG_INFINITY, 0xfc00),
        (5.960_464_5e-8, 0x0001), // 2^-24, smallest subnormal
        (2.980_232_2e-8, 0x0000), // 2^-25: tie → even 0
        (8.940_697e-8, 0x0002),   // 1.5 · 2^-24: tie → even 2
        (6.097_555e-5, 0x03ff),   // largest subnormal
    ];
    for (value, bits) in cases {
        assert_eq!(f32_to_f16_bits(value), bits, "{value:e}");
    }
    // 1 + 2^-11 is the tie between 1.0 and 1 + 2^-10 → even (1.0); just above rounds up.
    assert_eq!(f32_to_f16_bits(1.0 + 2f32.powi(-11)), 0x3c00);
    assert_eq!(
        f32_to_f16_bits(1.0 + 2f32.powi(-11) + 2f32.powi(-20)),
        0x3c01
    );
    assert_eq!(f32_to_f16_bits(3.0f32.mul_add(2f32.powi(-11), 1.0)), 0x3c02); // tie → even 2
                                                                              // A mantissa carry bumps the exponent: just below 2.0 rounds to 2.0.
    assert_eq!(f32_to_f16_bits(2.0 - 2f32.powi(-12)), 0x4000);
    // Smallest normal half from the subnormal side.
    assert_eq!(f32_to_f16_bits(6.103_515_6e-5 - 2f32.powi(-26)), 0x0400);
    // NaN stays NaN (quiet), sign kept.
    for nan in [f32::NAN, -f32::NAN, f32::from_bits(0x7f80_0001)] {
        let bits = f32_to_f16_bits(nan);
        assert_eq!(bits & 0x7c00, 0x7c00);
        assert_ne!(bits & 0x03ff, 0, "{bits:#x}");
        assert_eq!(bits & 0x8000, ((nan.to_bits() >> 16) & 0x8000) as u16);
    }
    // Every finite half round-trips exactly.
    for bits in 0..=u16::MAX {
        if bits & 0x7c00 == 0x7c00 {
            continue;
        }
        assert_eq!(f32_to_f16_bits(half_to_f32(bits)), bits, "{bits:#x}");
    }
}

#[test]
fn each_format_uploads_the_expected_texels() {
    let mut h = warmed(8);
    let rgba8: Vec<u8> = (0..16).map(|i| i * 13).collect();
    let r8 = [10u8, 20, 30, 40];
    let rg8 = [1u8, 2, 3, 4, 5, 6, 7, 8];
    let floats = [0.5f32, -1.25, 2.0, 0.333, 1e-5, 70000.0, 0.0, 1.0];
    let rgba_f16 = f16_bytes(&floats);
    let rgba_f32 = f32_bytes(&floats);
    let red_f16 = f16_bytes(&floats[..4]);
    let red_f32 = f32_bytes(&floats[..4]);
    let mut srgb = texture_record(2, 2, 2, TEX_RGBA8, &rgba8);
    srgb.color_space = TEX_COLOR_SPACE_SRGB;
    let records = [
        texture_record(1, 2, 2, TEX_RGBA8, &rgba8),
        srgb,
        texture_record(3, 2, 2, TEX_R8, &r8),
        texture_record(4, 2, 2, TEX_RG8, &rg8),
        texture_record(5, 1, 2, TEX_RGBA16F, &rgba_f16),
        texture_record(6, 1, 2, TEX_RGBA32F, &rgba_f32),
        texture_record(7, 2, 2, TEX_R16F, &red_f16),
        texture_record(8, 2, 2, TEX_R32F, &red_f32),
    ];
    let info = submit_textures(&mut h, &records, &[]);
    assert_eq!(
        (info.errors, info.textures_rejected, info.textures),
        (0, 0, 8)
    );
    let expected: [(u32, wgpu::TextureFormat, u32, &[u8]); 8] = [
        (1, wgpu::TextureFormat::Rgba8Unorm, 4, &rgba8),
        (2, wgpu::TextureFormat::Rgba8UnormSrgb, 4, &rgba8),
        (3, wgpu::TextureFormat::R8Unorm, 1, &r8),
        (4, wgpu::TextureFormat::Rg8Unorm, 2, &rg8),
        (5, wgpu::TextureFormat::Rgba16Float, 8, &rgba_f16),
        // RGBA32F → RGBA16F at upload (Partial), same texels as the half record.
        (6, wgpu::TextureFormat::Rgba16Float, 8, &rgba_f16),
        (7, wgpu::TextureFormat::R16Float, 2, &red_f16),
        (8, wgpu::TextureFormat::R16Float, 2, &red_f16),
    ];
    let mut bytes = 0;
    for (slot, format, bpp, texels) in expected {
        let texture = resident(&h, slot);
        assert_eq!(texture.format(), format, "slot {slot}");
        assert_eq!(texture.mip_level_count(), 1);
        assert!(!texture
            .usage()
            .contains(wgpu::TextureUsages::RENDER_ATTACHMENT));
        assert_eq!(read_texture(&h, texture, 0, bpp), texels, "slot {slot}");
        bytes += u64::from(texture.width() * texture.height() * bpp);
    }
    assert_eq!(info.texture_bytes, bytes);
    // 70000 overflows half → +∞.
    assert_eq!(f32_to_f16_bits(70000.0), 0x7c00);
}

#[test]
fn flip_y_reverses_rows_and_premultiply_scales_encoded_rgb() {
    let mut h = warmed(8);
    let rows: Vec<u8> = (0..3u8)
        .flat_map(|y| [y * 50, 10, 20, 255, y * 50 + 1, 11, 21, 255])
        .collect();
    let mut flipped = texture_record(1, 2, 3, TEX_RGBA8, &rows);
    flipped.flags = TEXF_FLIP_Y;
    let straight = [200u8, 100, 50, 128, 255, 255, 255, 0];
    let mut premultiplied = texture_record(2, 2, 1, TEX_RGBA8, &straight);
    premultiplied.flags = TEXF_PREMULTIPLY_ALPHA | TEXF_FLIP_Y;
    // Premultiply applies to RGBA8 (images) only; buffer formats ignore it, as r186.
    let half = f16_bytes(&[0.5, 0.5, 0.5, 0.5]);
    let mut half_premultiplied = texture_record(3, 1, 1, TEX_RGBA16F, &half);
    half_premultiplied.flags = TEXF_PREMULTIPLY_ALPHA;
    let floats = f32_bytes(&[1.0, 2.0, 3.0, 4.0, 5.0, 6.0]);
    let mut flipped_float = texture_record(4, 2, 3, TEX_R32F, &floats);
    flipped_float.flags = TEXF_FLIP_Y;
    let info = submit_textures(
        &mut h,
        &[flipped, premultiplied, half_premultiplied, flipped_float],
        &[],
    );
    assert_eq!(info.errors, 0);
    let read = read_texture(&h, resident(&h, 1), 0, 4);
    let expected: Vec<u8> = rows.chunks_exact(8).rev().flatten().copied().collect();
    assert_eq!(read, expected);
    assert_eq!(
        read_texture(&h, resident(&h, 2), 0, 4),
        [100, 50, 25, 128, 0, 0, 0, 0]
    );
    assert_eq!(read_texture(&h, resident(&h, 3), 0, 8), half);
    assert_eq!(
        read_texture(&h, resident(&h, 4), 0, 2),
        f16_bytes(&[5.0, 6.0, 3.0, 4.0, 1.0, 2.0])
    );
}

#[test]
fn mips_follow_generate_mipmaps_and_are_generated_inside_submit() {
    let mut h = warmed(8);
    // 4 × 4 RGBA8 of four uniform 2 × 2 blocks.
    let block = |x: usize, y: usize| -> u8 { [0, 100, 200, 40][(y / 2) * 2 + x / 2] };
    let data: Vec<u8> = (0..16)
        .flat_map(|i| {
            let v = block(i % 4, i / 4);
            [v, v, v, 255]
        })
        .collect();
    let mut mipped = texture_record(1, 4, 4, TEX_RGBA8, &data);
    mipped.flags = TEXF_GENERATE_MIPMAPS;
    // MinFilter alone does not request mips (r186 needsMipmaps: generateMipmaps only).
    let mut plain = texture_record(2, 4, 4, TEX_RGBA8, &data);
    plain.min_filter = FILTER_LINEAR_MIPMAP_LINEAR;
    let mut second = mipped;
    second.slot = 3;
    assert_eq!(h.renderer.textures.mip_submits(), 0);
    let info = submit_textures(&mut h, &[mipped, plain, second], &[]);
    assert_eq!(info.errors, 0);
    // One native queue.submit for the whole flush, before any render.
    assert_eq!(h.renderer.textures.mip_submits(), 1);
    let texture = resident(&h, 1);
    assert_eq!(texture.mip_level_count(), 3);
    assert!(texture
        .usage()
        .contains(wgpu::TextureUsages::RENDER_ATTACHMENT));
    assert_eq!(resident(&h, 2).mip_level_count(), 1);
    let level1 = read_texture(&h, texture, 1, 4);
    for (i, expected) in [0u8, 100, 200, 40].into_iter().enumerate() {
        assert!(
            level1[i * 4].abs_diff(expected) <= 1,
            "level 1 texel {i}: {level1:?}"
        );
    }
    let level2 = read_texture(&h, texture, 2, 4);
    assert!(level2[0].abs_diff(85) <= 2, "level 2: {level2:?}");
    assert_eq!(level2[3], 255);
    // 16·4 + 4·4 + 1·4 per mip-mapped texture, 64 for the plain one.
    assert_eq!(info.texture_bytes, 84 + 64 + 84);
    // A submit without mip-mapped uploads makes no extra native submission.
    submit_textures(&mut h, &[plain], &[]);
    assert_eq!(h.renderer.textures.mip_submits(), 1);
}

#[test]
fn one_texel_mips_average_every_renderable_format() {
    let mut h = warmed(8);
    // 2 × 2 → level 1 is one texel holding the mean of the four (box filter of the blit).
    let values = [0.0f32, 0.4, 0.8, 0.16];
    let mean = values.iter().sum::<f32>() / 4.0;
    let unorm: Vec<u8> = values.iter().map(|v| (v * 255.0).round() as u8).collect();
    let r8 = unorm.clone();
    let rg8: Vec<u8> = unorm.iter().flat_map(|&v| [v, 255 - v]).collect();
    let rgba16f = f16_bytes(
        &values
            .iter()
            .flat_map(|&v| [v, 1.0 - v, 2.0 * v, 1.0])
            .collect::<Vec<_>>(),
    );
    let r16f = f16_bytes(&values);
    let cases: [(u32, &[u8], u32); 4] = [
        (TEX_R8, &r8, 1),
        (TEX_RG8, &rg8, 2),
        (TEX_RGBA16F, &rgba16f, 8),
        (TEX_R16F, &r16f, 2),
    ];
    let records: Vec<RaviaThreeTexture> = cases
        .iter()
        .enumerate()
        .map(|(i, &(format, data, _))| {
            let mut rec = texture_record(i as u32 + 1, 2, 2, format, data);
            rec.flags = TEXF_GENERATE_MIPMAPS;
            rec
        })
        .collect();
    let info = submit_textures(&mut h, &records, &[]);
    assert_eq!((info.errors, info.textures), (0, 4));
    let unorm_mean = mean * 255.0;
    for (i, &(format, _, bpp)) in cases.iter().enumerate() {
        let texture = resident(&h, i as u32 + 1);
        assert_eq!(texture.mip_level_count(), 2);
        let texel = read_texture(&h, texture, 1, bpp);
        let channels: Vec<f32> = match format {
            TEX_R8 | TEX_RG8 => texel.iter().map(|&b| f32::from(b)).collect(),
            _ => texel
                .chunks_exact(2)
                .map(|c| half_to_f32(u16::from_le_bytes([c[0], c[1]])))
                .collect(),
        };
        let expected: Vec<f32> = match format {
            TEX_R8 => vec![unorm_mean],
            TEX_RG8 => vec![unorm_mean, 255.0 - unorm_mean],
            TEX_RGBA16F => vec![mean, 1.0 - mean, 2.0 * mean, 1.0],
            _ => vec![mean],
        };
        let tolerance = if bpp <= 2 && format != TEX_R16F {
            1.5
        } else {
            0.01
        };
        assert_eq!(channels.len(), expected.len(), "format {format}");
        for (c, (got, want)) in channels.iter().zip(&expected).enumerate() {
            assert!(
                (got - want).abs() <= tolerance,
                "format {format} channel {c}: got {got}, want {want}"
            );
        }
    }
}

#[test]
fn invalid_records_count_an_error_and_drop_the_slot() {
    let mut h = warmed(8);
    let data = [255u8; 16];
    let good = texture_record(1, 2, 2, TEX_RGBA8, &data);
    assert_eq!(submit_textures(&mut h, &[good], &[]).textures, 1);
    let max = h.device.limits().max_texture_dimension_2d;
    let wide = vec![0u8; (max as usize + 1) * 4];
    let cases = [
        RaviaThreeTexture {
            byte_len: 12,
            ..good
        }, // byte_len mismatch
        texture_record(1, max + 1, 1, TEX_RGBA8, &wide), // oversize
        RaviaThreeTexture {
            format: TEX_R8,
            width: 4,
            color_space: TEX_COLOR_SPACE_SRGB,
            ..good
        }, // sRGB on a non-RGBA8 format
        RaviaThreeTexture { format: 9, ..good },
        RaviaThreeTexture {
            color_space: 7,
            ..good
        },
        RaviaThreeTexture {
            wrap_s: 999,
            ..good
        },
        RaviaThreeTexture {
            mag_filter: 1009,
            ..good
        },
        RaviaThreeTexture {
            flags: 1 << 5,
            ..good
        },
        RaviaThreeTexture {
            width: 0,
            byte_len: 0,
            ..good
        },
        RaviaThreeTexture { data: 0, ..good }, // null data with a length
    ];
    for (i, case) in cases.iter().enumerate() {
        let info = submit_textures(&mut h, &[good, *case], &[]);
        assert_eq!(
            (
                info.errors,
                info.textures_rejected,
                info.textures,
                info.texture_bytes
            ),
            (1, 1, 0, 0),
            "case {i}: the rejected record drops the slot (it samples the default)"
        );
    }
    let out_of_range = RaviaThreeTexture {
        slot: crate::resources::MAX_SLOTS,
        ..good
    };
    let info = submit_textures(&mut h, &[out_of_range], &[]);
    assert_eq!((info.errors, info.textures_rejected), (1, 1));
}

#[test]
fn textures_only_submit_without_a_device_is_deferred() {
    let mut h = Harness::new(8);
    let data = [255u8; 16];
    let info = submit_textures(&mut h, &[texture_record(1, 2, 2, TEX_RGBA8, &data)], &[]);
    assert_ne!(info.flags & INFO_UPLOADS_DEFERRED, 0);
    assert_eq!((info.textures, info.errors), (0, 0));
    // Releases still apply without a device; nothing is deferred then.
    let info = submit_textures(
        &mut h,
        &[],
        &[RaviaThreeRelease {
            kind: RELEASE_TEXTURE,
            slot: 1,
        }],
    );
    assert_eq!(info.flags & INFO_UPLOADS_DEFERRED, 0);
    h.render().expect("cache the device");
    let info = submit_textures(&mut h, &[texture_record(1, 2, 2, TEX_RGBA8, &data)], &[]);
    assert_eq!(info.flags & INFO_UPLOADS_DEFERRED, 0);
    assert_eq!(info.textures, 1);
}

#[test]
fn state_only_records_update_the_sampler_without_reupload() {
    let mut h = warmed(8);
    let data = [7u8; 16];
    let mut rec = texture_record(1, 2, 2, TEX_RGBA8, &data);
    rec.flags = TEXF_GENERATE_MIPMAPS;
    submit_textures(&mut h, &[rec], &[]);
    let id = h.renderer.textures.get(1).expect("resident").id;
    let state = RaviaThreeTexture {
        data: 0,
        byte_len: 0,
        wrap_s: WRAP_REPEAT,
        wrap_t: WRAP_MIRRORED_REPEAT,
        version: 2,
        ..rec
    };
    let info = submit_textures(&mut h, &[state], &[]);
    assert_eq!((info.errors, info.textures, info.texture_bytes), (0, 1, 20));
    let slot = h.renderer.textures.get(1).expect("resident");
    assert_eq!((slot.id, slot.version), (id, 2), "same GPU texture");
    assert_eq!(slot.sampler.wrap_s, wgpu::AddressMode::Repeat);
    assert_eq!(slot.sampler.wrap_t, wgpu::AddressMode::MirrorRepeat);
    assert_eq!(h.renderer.textures.mip_submits(), 1, "no re-generation");
    // A state-only record must match the resident size, format and mip count.
    let resized = RaviaThreeTexture { width: 4, ..state };
    assert_eq!(
        submit_textures(&mut h, &[resized], &[]).textures_rejected,
        1
    );
    assert_eq!(
        submit_textures(&mut h, &[state], &[]).textures_rejected,
        1,
        "not resident"
    );
    // A same-size re-upload reuses the GPU texture.
    submit_textures(&mut h, &[rec], &[]);
    let id = h.renderer.textures.get(1).expect("resident").id;
    submit_textures(&mut h, &[RaviaThreeTexture { version: 3, ..rec }], &[]);
    assert_eq!(h.renderer.textures.get(1).expect("resident").id, id);
}

#[test]
fn release_and_purge_return_the_bytes() {
    let mut h = warmed(8);
    let data = [1u8; 5 * 3 * 4];
    let mut rec = texture_record(1, 5, 3, TEX_RGBA8, &data);
    rec.flags = TEXF_GENERATE_MIPMAPS;
    let mut other = rec;
    other.slot = 2;
    let info = submit_textures(&mut h, &[rec, other], &[]);
    // 5 × 3 → 3 levels: 15 + 2 + 1 texels.
    assert_eq!(mip_levels(5, 3), 3);
    assert_eq!(texture_bytes(5, 3, 3, 4), 72);
    assert_eq!((info.textures, info.texture_bytes), (2, 144));
    let release = RaviaThreeRelease {
        kind: RELEASE_TEXTURE,
        slot: 1,
    };
    // A release followed by an upload of the same slot in one frame applies in order.
    let info = submit_textures(&mut h, &[rec], &[release]);
    assert_eq!(
        (info.textures, info.texture_bytes, info.errors),
        (2, 144, 0)
    );
    let info = submit_textures(&mut h, &[], &[release, release]);
    assert_eq!((info.textures, info.texture_bytes, info.errors), (1, 72, 0));
    let bad = RaviaThreeRelease {
        kind: RELEASE_TEXTURE,
        slot: u32::MAX,
    };
    assert_eq!(submit_textures(&mut h, &[], &[bad]).errors, 1);
    h.renderer.purge_textures();
    let info = h.renderer.query_info();
    assert_eq!((info.textures, info.texture_bytes), (0, 0));
    // Device reset drops textures too.
    submit_textures(&mut h, &[rec], &[]);
    h.renderer.reset_gpu_state();
    assert_eq!(h.renderer.query_info().textures, 0);
}

#[test]
fn sampler_keys_follow_r186_update_sampler() {
    let base = texture_record(0, 1, 1, TEX_RGBA8, &[]);
    let key = |mag, min, anisotropy| {
        SamplerKey::from_record(&RaviaThreeTexture {
            mag_filter: mag,
            min_filter: min,
            anisotropy,
            ..base
        })
        .expect("valid")
    };
    let linear = key(FILTER_LINEAR, FILTER_LINEAR_MIPMAP_LINEAR, 8);
    assert_eq!(
        (linear.mag, linear.min, linear.mip, linear.anisotropy),
        (
            wgpu::FilterMode::Linear,
            wgpu::FilterMode::Linear,
            wgpu::FilterMode::Linear,
            8
        )
    );
    assert_eq!(
        key(FILTER_LINEAR, FILTER_LINEAR_MIPMAP_LINEAR, 64).anisotropy,
        16
    );
    assert_eq!(
        key(FILTER_LINEAR, FILTER_LINEAR_MIPMAP_LINEAR, 0).anisotropy,
        1
    );
    // Anisotropy only when all three filters are linear.
    assert_eq!(
        key(FILTER_LINEAR, FILTER_LINEAR_MIPMAP_NEAREST, 8).anisotropy,
        1
    );
    assert_eq!(
        key(FILTER_NEAREST, FILTER_LINEAR_MIPMAP_LINEAR, 8).anisotropy,
        1
    );
    // LinearFilter as minFilter: within-level linear, between-level nearest (r186).
    let plain = key(FILTER_LINEAR, FILTER_LINEAR, 1);
    assert_eq!(
        (plain.min, plain.mip),
        (wgpu::FilterMode::Linear, wgpu::FilterMode::Nearest)
    );
    let nearest_linear = key(FILTER_NEAREST, FILTER_NEAREST_MIPMAP_LINEAR, 1);
    assert_eq!(
        (nearest_linear.mag, nearest_linear.min, nearest_linear.mip),
        (
            wgpu::FilterMode::Nearest,
            wgpu::FilterMode::Nearest,
            wgpu::FilterMode::Linear
        )
    );
    let d = linear.descriptor();
    assert_eq!(
        (d.anisotropy_clamp, d.mipmap_filter),
        (8, wgpu::FilterMode::Linear)
    );
}
