//! `M5a.2` image crop and gradient validation.

use std::mem::{align_of, size_of};

use crate::abi::{
    validate_frame_packet, ColorToken, FramePacket, LayoutBox, RaviaStatus, ELEMENT_KIND_CONTAINER,
    UTF8_CAPACITY_BYTES,
};
use crate::abi_m5a::{NodeExt, NODE_EXT_FLAG_HAS_GRADIENT, NODE_EXT_FLAG_HAS_IMAGE_CROP};
use crate::abi_m5a2::{
    GradientSpec, ImageCrop, GRADIENT_KIND_LINEAR, MAX_GRADIENTS, MAX_IMAGE_CROPS,
};
use crate::tests_support::{default_style, literal_color as hex_color, make_node};

fn transparent_color() -> ColorToken {
    ColorToken {
        palette_index: 0,
        reserved: 0,
        literal_rgba8: 0,
    }
}

#[test]
fn m5a2_abi_sizes_and_packet_validation() {
    assert_eq!(size_of::<ImageCrop>(), 32);
    assert_eq!(align_of::<ImageCrop>(), 4);
    assert_eq!(size_of::<GradientSpec>(), 48);
    assert_eq!(align_of::<GradientSpec>(), 4);
    assert_eq!(size_of::<FramePacket>(), 280);
    assert_eq!(UTF8_CAPACITY_BYTES, 318_464);
    assert_eq!(MAX_IMAGE_CROPS, 512);
    assert_eq!(MAX_GRADIENTS, 512);

    let nodes = [make_node(ELEMENT_KIND_CONTAINER, default_style())];
    let mut boxes = [LayoutBox::default()];
    let ext_indices = [1_u16];
    let mut exts = [NodeExt {
        flags: NODE_EXT_FLAG_HAS_IMAGE_CROP,
        visual_ext_index: 2, // OOB image_crop_index (crop count == 1)
        ..NodeExt::default()
    }];
    let crops = [ImageCrop::default()];
    let grads = [GradientSpec {
        kind: GRADIENT_KIND_LINEAR,
        stop_count: 2,
        stop0_pos_u16: 0,
        stop1_pos_u16: 65535,
        stop2_pos_u16: 0,
        stop0: hex_color(0xFF00_00FF),
        stop1: hex_color(0x0000_FFFF),
        stop2: transparent_color(),
        param0: 1.0,
        param1: 0.0,
        param2: 0.0,
        param3: 0.0,
    }];

    let mut packet = FramePacket::empty();
    packet.nodes = nodes.as_ptr();
    packet.layout_boxes_out = boxes.as_mut_ptr();
    packet.node_count = 1;
    packet.root_node_index = 0;
    packet.logical_width = 100.0;
    packet.logical_height = 100.0;
    packet.dpi_scale = 1.0;
    packet.node_ext_indices = ext_indices.as_ptr();
    packet.node_exts = exts.as_ptr();
    packet.node_ext_count = 1;
    packet.image_crops = crops.as_ptr();
    packet.image_crop_count = 1;
    packet.gradients = grads.as_ptr();
    packet.gradient_count = 1;

    // OOB image_crop_index must be rejected.
    assert_eq!(
        unsafe { validate_frame_packet(&raw const packet) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    // Valid image_crop_index == 1 and gradient_index == 1 passes.
    exts[0].flags = NODE_EXT_FLAG_HAS_IMAGE_CROP | NODE_EXT_FLAG_HAS_GRADIENT;
    exts[0].visual_ext_index = 1 | (1 << 16);
    assert!(unsafe { validate_frame_packet(&raw const packet) }.is_ok());

    // OOB gradient_index == 2 rejected.
    exts[0].visual_ext_index = 1 | (2 << 16);
    assert_eq!(
        unsafe { validate_frame_packet(&raw const packet) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    // Bad SourceRect > 1.0 rejected.
    let bad_crop_exts = [NodeExt {
        flags: NODE_EXT_FLAG_HAS_IMAGE_CROP,
        visual_ext_index: 1,
        ..NodeExt::default()
    }];
    let bad_crops = [ImageCrop {
        focal_x: 0.5,
        focal_y: 0.5,
        zoom: 1.0,
        flags: 1,
        src_x: 0.8,
        src_y: 0.0,
        src_w: 0.5,
        src_h: 0.5,
    }];
    packet.node_exts = bad_crop_exts.as_ptr();
    packet.image_crops = bad_crops.as_ptr();
    assert_eq!(
        unsafe { validate_frame_packet(&raw const packet) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    // Bad gradient kind rejected.
    packet.node_exts = exts.as_ptr();
    packet.image_crops = crops.as_ptr();
    let bad_grads = [GradientSpec {
        kind: 9,
        stop_count: 2,
        ..grads[0]
    }];
    packet.gradients = bad_grads.as_ptr();
    assert_eq!(
        unsafe { validate_frame_packet(&raw const packet) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
}
