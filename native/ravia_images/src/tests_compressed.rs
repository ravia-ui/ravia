use ravia_frame::abi::{RaviaCompressedTextureFormat as Format, RaviaStatus};

use crate::image_cache::ImageStagingStore;
use crate::image_compressed::{
    block_dimensions, decode_compressed_texture, is_compressed_texture_payload, DDS_MAGIC,
    KTX2_MAGIC,
};
use crate::image_decode::MAX_IMAGE_DIMENSION;

fn ktx2(vk: u32, side: u32) -> Vec<u8> {
    let mut data = vec![0; 104];
    data[..12].copy_from_slice(&KTX2_MAGIC);
    data[12..16].copy_from_slice(&vk.to_le_bytes());
    data[20..24].copy_from_slice(&side.to_le_bytes());
    data[24..28].copy_from_slice(&side.to_le_bytes());
    data[40..44].copy_from_slice(&1_u32.to_le_bytes());
    data[80..88].copy_from_slice(&104_u64.to_le_bytes());
    data[88..96].copy_from_slice(&64_u64.to_le_bytes());
    data[96..104].copy_from_slice(&64_u64.to_le_bytes());
    data.extend_from_slice(&[42; 64]);
    data
}

fn dds(dxgi: u32, side: u32) -> Vec<u8> {
    let mut data = vec![0; 148];
    data[..4].copy_from_slice(&DDS_MAGIC);
    data[4..8].copy_from_slice(&124_u32.to_le_bytes());
    data[12..16].copy_from_slice(&side.to_le_bytes());
    data[16..20].copy_from_slice(&side.to_le_bytes());
    data[84..88].copy_from_slice(b"DX10");
    data[128..132].copy_from_slice(&dxgi.to_le_bytes());
    data.extend_from_slice(&[42; 64]);
    data
}

#[test]
fn compressed_staging_keeps_mip_zero_blocks_and_logical_bounds() {
    assert_eq!(block_dimensions(Format::Rgba8), (1, 1));
    for (vk, dxgi, format, block) in [
        (145, 98, Format::Bc7, 4),
        (157, 134, Format::Astc4x4, 4),
        (165, 150, Format::Astc6x6, 6),
        (171, 166, Format::Astc8x8, 8),
    ] {
        let side = block + 1;
        for variant in [0, 1] {
            for data in [ktx2(vk + variant, side), dds(dxgi + variant, side)] {
                assert!(is_compressed_texture_payload(&data));
                let decoded = decode_compressed_texture(&data).unwrap();
                assert_eq!(decoded.info().format, format as u32);
                let mut store = ImageStagingStore::new();
                let handle = store.stage_compressed(decoded);
                assert_eq!(store.natural_dimensions(handle), Some((side, side)));
                let entry = store.get_mut(handle.id).unwrap();
                assert_eq!(entry.pixel_format, format);
                assert_eq!(
                    (entry.physical_width, entry.physical_height),
                    (block * 2, block * 2)
                );
                assert!(entry.force_standalone && entry.has_pending_upload);
                assert_eq!(entry.pending_rgba8.take().unwrap(), [42; 64]);
                assert_eq!(
                    store.update_rgba8(handle, &[0; 4], 1, 1),
                    Err(RaviaStatus::InvalidArgument)
                );
            }
        }
    }
}

#[test]
fn container_bounds_and_unsupported_formats_return_specific_errors() {
    let failed = RaviaStatus::ImageDecodeFailed;
    let unsupported = RaviaStatus::UnsupportedFormat;
    let large = RaviaStatus::ImageTooLarge;
    let error = |data: &[u8]| decode_compressed_texture(data).unwrap_err();
    assert!(!is_compressed_texture_payload(b""));
    assert_eq!(error(b""), unsupported);
    for data in [ktx2(145, 5), dds(98, 5)] {
        assert_eq!(error(&data[..12]), failed);
        assert_eq!(error(&data[..data.len() - 1]), failed);
    }
    for data in [ktx2(0, 5), dds(0, 5)] {
        assert_eq!(error(&data), unsupported);
    }
    let mut data = ktx2(145, 5);
    data[44] = 1;
    assert_eq!(error(&data), unsupported);
    data[44] = 0;
    data[88] = 63;
    assert_eq!(error(&data), failed);
    data[88] = 64;
    data[80..88].fill(255);
    assert_eq!(error(&data), failed);

    let mut data = dds(98, 5);
    data[84] = 0;
    assert_eq!(error(&data), unsupported);
    data[4] = 0;
    assert_eq!(error(&data), failed);
    assert_eq!(error(&dds(98, 0)), failed);
    assert_eq!(error(&dds(98, MAX_IMAGE_DIMENSION + 1)), large);
    assert_eq!(error(&dds(98, MAX_IMAGE_DIMENSION)), large);
    assert_eq!(error(&ktx2(165, MAX_IMAGE_DIMENSION)), large);
}
