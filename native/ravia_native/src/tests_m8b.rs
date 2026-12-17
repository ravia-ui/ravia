//! Rust unit, FFI validation, animated/compressed image, and headless GPU tests for Lane A3 (`M8b`).

use crate::abi::{
    ColorToken, ElementNode, FramePacket, LayoutBox, RaviaCompressedTextureFormat,
    RaviaImageHandle, RaviaStatus, Style, ThemePalette, NONE_INDEX,
};
use crate::abi_m5a::NodeExt;
use crate::abi_m5a2::{GradientSpec, GRADIENT_KIND_LINEAR};
use crate::abi_m5b1::{
    validate_canvas_commands, validate_canvas_node, validate_path_verb_stream, CanvasCommand,
    CanvasPoint, CANVAS_FLAG_FILL_ACTIVE, CANVAS_OP_PATH, CANVAS_OP_POP_TRANSFORM,
    CANVAS_OP_PUSH_TRANSFORM, CANVAS_OP_RECT, CANVAS_OP_TEXT, CANVAS_PATH_VERB_CLOSE,
    CANVAS_PATH_VERB_CUBIC_TO, CANVAS_PATH_VERB_LINE_TO, CANVAS_PATH_VERB_MOVE_TO,
    ELEMENT_KIND_CANVAS, MAX_CANVAS_TRANSFORM_DEPTH,
};
use crate::abi_validate::validate_frame_packet;
use crate::gpu::RaviaHeadless;
use crate::image_animated::{
    decode_animated_image, is_animated_image_payload, normalize_frame_delay_ms,
};
use crate::image_compressed::{decode_compressed_texture, is_compressed_texture_payload};
use crate::image_decode::{decode_image_fit, is_heic_or_avif_payload, DECODER_MODE_PURE_RUST};
use crate::layout::RaviaContext;

fn build_valid_path_points() -> Vec<CanvasPoint> {
    vec![
        CanvasPoint {
            x: CANVAS_PATH_VERB_MOVE_TO as f32,
            y: 0.0,
        },
        CanvasPoint { x: 10.0, y: 10.0 },
        CanvasPoint {
            x: CANVAS_PATH_VERB_LINE_TO as f32,
            y: 0.0,
        },
        CanvasPoint { x: 90.0, y: 10.0 },
        CanvasPoint {
            x: CANVAS_PATH_VERB_CUBIC_TO as f32,
            y: 0.0,
        },
        CanvasPoint { x: 95.0, y: 50.0 },
        CanvasPoint { x: 50.0, y: 95.0 },
        CanvasPoint { x: 10.0, y: 90.0 },
        CanvasPoint {
            x: CANVAS_PATH_VERB_CLOSE as f32,
            y: 0.0,
        },
    ]
}

#[test]
fn rust_abi_rejects_malformed_path_unbalanced_transform_and_invalid_utf8() {
    // 1. Unknown path verb tag (99) rejected with InvalidPacket.
    let bad_verb = [
        CanvasPoint { x: 99.0, y: 0.0 },
        CanvasPoint { x: 1.0, y: 2.0 },
    ];
    assert_eq!(
        validate_path_verb_stream(&bad_verb),
        Err(RaviaStatus::InvalidPacket)
    );

    // 2. Truncated CubicTo (only 2 trailing points instead of 3) rejected with InvalidPacket.
    let truncated_cubic = [
        CanvasPoint {
            x: CANVAS_PATH_VERB_CUBIC_TO as f32,
            y: 0.0,
        },
        CanvasPoint { x: 1.0, y: 2.0 },
        CanvasPoint { x: 3.0, y: 4.0 },
    ];
    assert_eq!(
        validate_path_verb_stream(&truncated_cubic),
        Err(RaviaStatus::InvalidPacket)
    );

    // 3. Valid verb stream passes.
    let good_pts = build_valid_path_points();
    assert_eq!(validate_path_verb_stream(&good_pts), Ok(()));

    // 4. Out-of-range fill and stroke gradient indices rejected with InvalidPacket.
    let bad_fill_grad = [CanvasCommand {
        op: CANVAS_OP_PATH,
        flags: CANVAS_FLAG_FILL_ACTIVE,
        aux: 3, // 1-based gradient index 3 > gradient_count(1)
        u0: 0,
        u1: good_pts.len() as u32,
        params: [0.0, 4.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0],
        ..CanvasCommand::default()
    }];
    let res = unsafe { validate_canvas_commands(bad_fill_grad.as_ptr(), 1, &good_pts, b"ok", 1) };
    assert_eq!(res, Err(RaviaStatus::InvalidPacket));

    let bad_stroke_grad = [CanvasCommand {
        op: CANVAS_OP_PATH,
        flags: CANVAS_FLAG_FILL_ACTIVE,
        u0: 0,
        u1: good_pts.len() as u32,
        params: [2.0, 4.0, 0.0, 0.0, 0.0, 1.0, 0.0, 5.0, 0.0], // stroke grad 5 > 1
        ..CanvasCommand::default()
    }];
    let res = unsafe { validate_canvas_commands(bad_stroke_grad.as_ptr(), 1, &good_pts, b"ok", 1) };
    assert_eq!(res, Err(RaviaStatus::InvalidPacket));

    // 5. Invalid UTF-8 in CANVAS_OP_TEXT rejected with InvalidPacket.
    let bad_utf8: [u8; 3] = [0xFF, 0xFE, 0xFD];
    let bad_text_cmd = [CanvasCommand {
        op: CANVAS_OP_TEXT,
        u0: 0,
        u1: 3,
        params: [0.0, 0.0, 100.0, 14.0, 1.25, 0.0, 1.0, 0.0, 0.0],
        ..CanvasCommand::default()
    }];
    let res = unsafe { validate_canvas_commands(bad_text_cmd.as_ptr(), 1, &[], &bad_utf8, 0) };
    assert_eq!(res, Err(RaviaStatus::InvalidPacket));

    // 6. Out-of-range fill gradient on CANVAS_OP_RECT rejected.
    let bad_rect_grad = [CanvasCommand {
        op: CANVAS_OP_RECT,
        flags: CANVAS_FLAG_FILL_ACTIVE,
        aux: 2,
        params: [0.0, 0.0, 20.0, 20.0, 0.0, 0.0, 0.0, 0.0, 0.0],
        ..CanvasCommand::default()
    }];
    let res = unsafe { validate_canvas_commands(bad_rect_grad.as_ptr(), 1, &[], &[], 0) };
    assert_eq!(res, Err(RaviaStatus::InvalidPacket));
}

#[test]
fn rust_abi_rejects_unbalanced_or_deep_canvas_transforms() {
    let node = ElementNode {
        kind: ELEMENT_KIND_CANVAS,
        interaction_flags: 0,
        event_slot_id: 0,
        first_child_index: NONE_INDEX,
        next_sibling_index: NONE_INDEX,
        child_count: 0,
        text_utf8_offset: 0,
        text_utf8_length: 0,
        component_id: 1,
        stable_key: 1,
        overlay_anchor_index: NONE_INDEX,
        scroll_offset_x: 0.0,
        scroll_offset_y: 0.0,
        style: unsafe { std::mem::zeroed::<Style>() },
    };
    let ext = NodeExt {
        canvas_cmd_start: 0,
        canvas_cmd_count: 1,
        ..NodeExt::default()
    };
    let unbalanced_push = [CanvasCommand {
        op: CANVAS_OP_PUSH_TRANSFORM,
        params: [1.0, 0.0, 0.0, 1.0, 10.0, 20.0, 0.0, 0.0, 0.0],
        ..CanvasCommand::default()
    }];
    assert_eq!(
        validate_canvas_node(&node, Some(&ext), &unbalanced_push),
        Err(RaviaStatus::InvalidPacket)
    );

    let underflow_pop = [CanvasCommand {
        op: CANVAS_OP_POP_TRANSFORM,
        ..CanvasCommand::default()
    }];
    assert_eq!(
        validate_canvas_node(&node, Some(&ext), &underflow_pop),
        Err(RaviaStatus::InvalidPacket)
    );

    let mut deep_cmds = Vec::new();
    for _ in 0..=MAX_CANVAS_TRANSFORM_DEPTH {
        deep_cmds.push(CanvasCommand {
            op: CANVAS_OP_PUSH_TRANSFORM,
            params: [1.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 0.0],
            ..CanvasCommand::default()
        });
    }
    for _ in 0..=MAX_CANVAS_TRANSFORM_DEPTH {
        deep_cmds.push(CanvasCommand {
            op: CANVAS_OP_POP_TRANSFORM,
            ..CanvasCommand::default()
        });
    }
    let deep_ext = NodeExt {
        canvas_cmd_start: 0,
        canvas_cmd_count: deep_cmds.len() as u32,
        ..NodeExt::default()
    };
    assert_eq!(
        validate_canvas_node(&node, Some(&deep_ext), &deep_cmds),
        Err(RaviaStatus::InvalidPacket)
    );
}

#[test]
fn animated_gif_and_delay_normalization_decode_cleanly() {
    assert_eq!(normalize_frame_delay_ms(0), 100);
    assert_eq!(normalize_frame_delay_ms(10), 100);
    assert_eq!(normalize_frame_delay_ms(12), 16);
    assert_eq!(normalize_frame_delay_ms(40), 40);

    // Encode a valid 2-frame GIF using the `gif` crate.
    let mut gif_bytes = Vec::new();
    {
        let mut enc = gif::Encoder::new(&mut gif_bytes, 8, 8, &[255, 0, 0, 0, 255, 0]).unwrap();
        enc.set_repeat(gif::Repeat::Infinite).unwrap();
        let mut f0 = gif::Frame::from_indexed_pixels(8, 8, vec![0_u8; 64], None);
        f0.delay = 5; // 50 ms
        enc.write_frame(&f0).unwrap();
        let mut f1 = gif::Frame::from_indexed_pixels(8, 8, vec![1_u8; 64], None);
        f1.delay = 0; // normalized -> 100 ms
        enc.write_frame(&f1).unwrap();
    }

    assert!(is_animated_image_payload(&gif_bytes));
    let decoded = decode_animated_image(&gif_bytes, 0, 0, 0).expect("decode animated gif");
    assert_eq!(decoded.frames.len(), 2);
    assert_eq!(decoded.frames[0].delay_ms, 50);
    assert_eq!(decoded.frames[1].delay_ms, 100);
    assert_eq!(&decoded.frames[0].rgba8[0..4], &[255, 0, 0, 255]);
    assert_eq!(&decoded.frames[1].rgba8[0..4], &[0, 255, 0, 255]);

    // Encode a valid 2-frame animated WebP (RIFF/WEBP + VP8X + ANIM + 2x ANMF(VP8L)).
    let encode_vp8l = |rgba: &[u8]| -> Vec<u8> {
        let mut out = Vec::new();
        let enc = image_webp::WebPEncoder::new(&mut out);
        enc.encode(rgba, 4, 4, image_webp::ColorType::Rgba8)
            .expect("encode vp8l frame");
        // Strip 12-byte RIFF....WEBP header to obtain the raw VP8L chunk.
        out[12..].to_vec()
    };
    let mut red_rgba = [0_u8; 4 * 4 * 4];
    let mut blue_rgba = [0_u8; 4 * 4 * 4];
    for px in red_rgba.chunks_exact_mut(4) {
        px.copy_from_slice(&[255, 0, 0, 255]);
    }
    for px in blue_rgba.chunks_exact_mut(4) {
        px.copy_from_slice(&[0, 0, 255, 255]);
    }
    let vp8l_red = encode_vp8l(&red_rgba);
    let vp8l_blue = encode_vp8l(&blue_rgba);
    let build_anmf = |vp8l_chunk: &[u8], duration_ms: u32| -> Vec<u8> {
        let payload_len = 16 + vp8l_chunk.len();
        let mut chunk = Vec::with_capacity(8 + payload_len + (payload_len & 1));
        chunk.extend_from_slice(b"ANMF");
        chunk.extend_from_slice(&(payload_len as u32).to_le_bytes());
        chunk.extend_from_slice(&[0, 0, 0, 0, 0, 0]); // x=0, y=0
        chunk.extend_from_slice(&[3, 0, 0, 3, 0, 0]); // w-1=3, h-1=3
        chunk.extend_from_slice(&duration_ms.to_le_bytes()[0..3]);
        chunk.push(0x02); // do not blend
        chunk.extend_from_slice(vp8l_chunk);
        if (payload_len & 1) != 0 {
            chunk.push(0);
        }
        chunk
    };
    let mut webp_body = Vec::new();
    webp_body.extend_from_slice(b"WEBP");
    // VP8X (10 bytes): flags=0x12 (alpha + animation), canvas 4x4 (3, 3)
    webp_body.extend_from_slice(b"VP8X");
    webp_body.extend_from_slice(&10_u32.to_le_bytes());
    webp_body.extend_from_slice(&[0x12, 0, 0, 0, 3, 0, 0, 3, 0, 0]);
    // ANIM (6 bytes): bgra=0, loop_count=0 (infinite)
    webp_body.extend_from_slice(b"ANIM");
    webp_body.extend_from_slice(&6_u32.to_le_bytes());
    webp_body.extend_from_slice(&[0, 0, 0, 0, 0, 0]);
    webp_body.extend_from_slice(&build_anmf(&vp8l_red, 45));
    webp_body.extend_from_slice(&build_anmf(&vp8l_blue, 0)); // normalized -> 100 ms
    let mut webp_bytes = Vec::with_capacity(8 + webp_body.len());
    webp_bytes.extend_from_slice(b"RIFF");
    webp_bytes.extend_from_slice(&(webp_body.len() as u32).to_le_bytes());
    webp_bytes.extend_from_slice(&webp_body);

    assert!(is_animated_image_payload(&webp_bytes));
    let decoded_webp = decode_animated_image(&webp_bytes, 0, 0, 0).expect("decode animated webp");
    assert_eq!(decoded_webp.frames.len(), 2);
    assert_eq!(decoded_webp.frames[0].delay_ms, 45);
    assert_eq!(decoded_webp.frames[1].delay_ms, 100);
    assert_eq!(&decoded_webp.frames[0].rgba8[0..4], &[255, 0, 0, 255]);
    assert_eq!(&decoded_webp.frames[1].rgba8[0..4], &[0, 0, 255, 255]);
}

#[test]
fn heic_avif_sniffer_and_ktx2_dds_block_ceil_parsing() {
    // ISO-BMFF ftyp AVIF header -> detected and returns UnsupportedFormat in pure Rust mode.
    let fake_avif = b"\x00\x00\x00\x14ftypavif\x00\x00\x00\x00mif1";
    assert!(is_heic_or_avif_payload(fake_avif));
    assert_eq!(
        decode_image_fit(fake_avif, 0, 0, 0, DECODER_MODE_PURE_RUST).unwrap_err(),
        RaviaStatus::UnsupportedFormat
    );

    let fake_heic = b"\x00\x00\x00\x14ftypheic\x00\x00\x00\x00mif1";
    assert!(is_heic_or_avif_payload(fake_heic));
    assert_eq!(
        decode_image_fit(fake_heic, 0, 0, 0, DECODER_MODE_PURE_RUST).unwrap_err(),
        RaviaStatus::UnsupportedFormat
    );

    // Build non-block-multiple 10×10 ASTC 6×6 KTX2 (blocks = 2×2 => physical 12×12 => 64 bytes).
    let mut ktx2 = vec![0_u8; 80 + 24 + 64];
    ktx2[0..12].copy_from_slice(&crate::image_compressed::KTX2_MAGIC);
    ktx2[12..16].copy_from_slice(&165_u32.to_le_bytes()); // VK_FORMAT_ASTC_6x6_UNORM_BLOCK
    ktx2[20..24].copy_from_slice(&10_u32.to_le_bytes());
    ktx2[24..28].copy_from_slice(&10_u32.to_le_bytes());
    ktx2[80..88].copy_from_slice(&104_u64.to_le_bytes());
    ktx2[88..96].copy_from_slice(&64_u64.to_le_bytes());
    ktx2[96..104].copy_from_slice(&64_u64.to_le_bytes());

    assert!(is_compressed_texture_payload(&ktx2));
    let parsed = decode_compressed_texture(&ktx2).expect("parse ASTC 6x6 KTX2");
    assert_eq!(parsed.natural_width, 10);
    assert_eq!(parsed.natural_height, 10);
    assert_eq!(parsed.physical_width, 12);
    assert_eq!(parsed.physical_height, 12);
    assert_eq!(parsed.format, RaviaCompressedTextureFormat::Astc6x6);
    assert_eq!(parsed.block_bytes.len(), 64);

    // Build DDS DX10 BC7 5×5 (blocks = 2×2 => physical 8×8 => 64 bytes).
    let mut dds = vec![0_u8; 148 + 64];
    dds[0..4].copy_from_slice(b"DDS ");
    dds[4..8].copy_from_slice(&124_u32.to_le_bytes());
    dds[12..16].copy_from_slice(&5_u32.to_le_bytes());
    dds[16..20].copy_from_slice(&5_u32.to_le_bytes());
    dds[84..88].copy_from_slice(b"DX10");
    dds[128..132].copy_from_slice(&98_u32.to_le_bytes()); // DXGI_FORMAT_BC7_UNORM
    assert!(is_compressed_texture_payload(&dds));
    let parsed_dds = decode_compressed_texture(&dds).expect("parse BC7 DDS");
    assert_eq!(parsed_dds.physical_width, 8);
    assert_eq!(parsed_dds.physical_height, 8);
    assert_eq!(parsed_dds.format, RaviaCompressedTextureFormat::Bc7);
}

fn build_test_vector_packet(
    nodes: &[ElementNode],
    layout_boxes: &mut [LayoutBox],
    ext_indices: &[u16],
    exts: &[NodeExt],
    grad: &[GradientSpec],
    cmds: &[CanvasCommand],
    pts: &[CanvasPoint],
) -> FramePacket {
    FramePacket {
        nodes: nodes.as_ptr(),
        node_count: nodes.len() as u32,
        root_node_index: 0,
        utf8_bytes: std::ptr::null(),
        utf8_byte_count: 0,
        layout_boxes_out: layout_boxes.as_mut_ptr(),
        logical_width: 128.0,
        logical_height: 128.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        visual_effects: std::ptr::null(),
        visual_effect_count: 0,
        ripples: std::ptr::null(),
        ripple_count: 0,
        os_text_scale: 1.0,
        node_ext_indices: if ext_indices.is_empty() {
            std::ptr::null()
        } else {
            ext_indices.as_ptr()
        },
        node_exts: if exts.is_empty() {
            std::ptr::null()
        } else {
            exts.as_ptr()
        },
        node_ext_count: exts.len() as u32,
        rich_text_spans: std::ptr::null(),
        rich_text_span_count: 0,
        selection_highlights: std::ptr::null(),
        selection_highlight_count: 0,
        image_crops: std::ptr::null(),
        image_crop_count: 0,
        gradients: if grad.is_empty() {
            std::ptr::null()
        } else {
            grad.as_ptr()
        },
        gradient_count: grad.len() as u32,
        canvas_commands: if cmds.is_empty() {
            std::ptr::null()
        } else {
            cmds.as_ptr()
        },
        canvas_command_count: cmds.len() as u32,
        canvas_points: if pts.is_empty() {
            std::ptr::null()
        } else {
            pts.as_ptr()
        },
        canvas_point_count: pts.len() as u32,
        node_effect_indices: std::ptr::null(),
        node_effects: std::ptr::null(),
        node_effect_count: 0,
        extra_shadows: std::ptr::null(),
        extra_shadow_count: 0,
        node_layout_exts: std::ptr::null(),
        reserved2: 0,
        ..FramePacket::empty()
    }
}

#[test]
fn vector_canvas_headless_renders_theme_invalidates_and_trims() {
    let Ok(mut headless) = RaviaHeadless::create(128, 128) else {
        return;
    };
    let mut ctx = RaviaContext::new();
    let pts = build_valid_path_points();
    let grad = [GradientSpec {
        stop0: ColorToken {
            palette_index: 5, // ThemeColorId.Accent
            reserved: 0,
            literal_rgba8: 0,
        },
        stop1: ColorToken {
            palette_index: 255,
            reserved: 0,
            literal_rgba8: 0xFF00_80FF,
        },
        stop2: ColorToken {
            palette_index: 255,
            reserved: 0,
            literal_rgba8: 0,
        },
        param0: 1.57,
        param1: 0.0,
        param2: 0.0,
        param3: 0.0,
        kind: GRADIENT_KIND_LINEAR,
        stop_count: 2,
        stop0_pos_u16: 0,
        stop1_pos_u16: 65535,
        stop2_pos_u16: 65535,
    }];
    let cmds = [CanvasCommand {
        op: CANVAS_OP_PATH,
        flags: CANVAS_FLAG_FILL_ACTIVE,
        aux: 1, // 1-based fill gradient index 1
        u0: 0,
        u1: pts.len() as u32,
        params: [0.0, 4.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0],
        ..CanvasCommand::default()
    }];
    let exts = [NodeExt {
        canvas_cmd_start: 0,
        canvas_cmd_count: 1,
        ..NodeExt::default()
    }];
    let ext_indices = [1_u16];
    let nodes = [ElementNode {
        kind: ELEMENT_KIND_CANVAS,
        interaction_flags: 0,
        event_slot_id: 0,
        first_child_index: NONE_INDEX,
        next_sibling_index: NONE_INDEX,
        child_count: 0,
        text_utf8_offset: 0,
        text_utf8_length: 0,
        component_id: 1,
        stable_key: 1,
        overlay_anchor_index: NONE_INDEX,
        scroll_offset_x: 0.0,
        scroll_offset_y: 0.0,
        style: Style {
            width: crate::abi::Dimension {
                unit: crate::abi::DimensionUnit::Pixels as u32,
                value: 128.0,
            },
            height: crate::abi::Dimension {
                unit: crate::abi::DimensionUnit::Pixels as u32,
                value: 128.0,
            },
            ..unsafe { std::mem::zeroed::<Style>() }
        },
    }];
    let mut layout_boxes = [LayoutBox::default()];
    let raw_packet = build_test_vector_packet(
        &nodes,
        &mut layout_boxes,
        &ext_indices,
        &exts,
        &grad,
        &cmds,
        &pts,
    );

    let mut validated =
        unsafe { validate_frame_packet(&raw const raw_packet) }.expect("valid M8b packet");
    let _ = headless
        .render_rgba8(&mut ctx, &mut validated, None)
        .expect("headless render vector path");
    assert!(
        headless.image_cache_stats().resident_bytes > 0,
        "VectorCanvasCache should account for resident bytes"
    );

    let mut alt_theme = ThemePalette::default();
    alt_theme.colors[5] = [0.1, 0.9, 0.2, 1.0];
    assert_eq!(
        headless.set_theme_and_redraw_rgba8(&alt_theme, None),
        Err(RaviaStatus::CacheInvalidated)
    );
    assert!(headless.renderer().is_cached_frame_invalidated());

    headless.trim_image_cache(&mut ctx, true);
    assert_eq!(headless.image_cache_stats().resident_bytes, 0);
}

#[test]
fn standalone_image_update_rejects_non_standalone_and_invalid_handles() {
    let mut ctx = RaviaContext::new();
    let static_handle = ctx
        .image_store_mut()
        .stage_raw_rgba8(&[255_u8; 16], 2, 2)
        .unwrap();
    assert_eq!(
        ctx.image_store_mut()
            .update_rgba8(static_handle, &[0_u8; 16], 2, 2),
        Err(RaviaStatus::InvalidArgument)
    );
    assert_eq!(
        ctx.image_store_mut()
            .update_rgba8(RaviaImageHandle::default(), &[0_u8; 16], 2, 2),
        Err(RaviaStatus::InvalidHandle)
    );
}

#[test]
fn ffi_m8b_alignment_unconditional_consume_and_failed_queue() {
    // 1. Misaligned pointers return InvalidArgument without dereferencing.
    let misaligned_u32 = std::ptr::dangling_mut::<u32>().wrapping_byte_add(1);
    let misaligned_ctx = std::ptr::dangling_mut::<RaviaContext>().wrapping_byte_add(1);
    let misaligned_count = std::ptr::dangling_mut::<usize>().wrapping_byte_add(1);
    let mut handle = RaviaImageHandle::default();
    let mut count = 0_usize;

    assert_eq!(
        unsafe {
            crate::ffi_m8b::ravia_gpu_supported_compressed_formats(
                std::ptr::dangling::<std::ffi::c_void>(),
                0,
                misaligned_u32,
            )
        },
        RaviaStatus::InvalidArgument
    );
    assert_eq!(
        unsafe {
            crate::ffi_m8b::ravia_context_drain_failed_images(
                misaligned_ctx,
                &raw mut handle,
                1,
                &raw mut count,
            )
        },
        RaviaStatus::InvalidArgument
    );
    let mut ctx = RaviaContext::new();
    assert_eq!(
        unsafe {
            crate::ffi_m8b::ravia_context_drain_failed_images(
                &raw mut ctx,
                &raw mut handle,
                1,
                misaligned_count,
            )
        },
        RaviaStatus::InvalidArgument
    );

    // 2. ravia_image_stage_compressed unconditionally consumes `decoded` even when `ctx` is null.
    let mut dds = [0_u8; 148 + 16];
    dds[0..4].copy_from_slice(b"DDS ");
    dds[4..8].copy_from_slice(&124_u32.to_le_bytes());
    dds[12..16].copy_from_slice(&4_u32.to_le_bytes());
    dds[16..20].copy_from_slice(&4_u32.to_le_bytes());
    dds[84..88].copy_from_slice(b"DX10");
    dds[128..132].copy_from_slice(&98_u32.to_le_bytes());
    let mut decoded_ptr = std::ptr::null_mut();
    let mut info = crate::abi::RaviaCompressedImageInfo::default();
    assert_eq!(
        unsafe {
            crate::ffi_m8b::ravia_image_decode_compressed(
                dds.as_ptr(),
                dds.len(),
                &raw mut decoded_ptr,
                &raw mut info,
            )
        },
        RaviaStatus::Ok
    );
    assert!(!decoded_ptr.is_null());
    assert_eq!(
        unsafe {
            crate::ffi_m8b::ravia_image_stage_compressed(
                std::ptr::null_mut(),
                decoded_ptr,
                &raw mut handle,
            )
        },
        RaviaStatus::NullPointer
    );

    // 3. Permanent failure queue separates failed handles from evicted handles cleanly.
    let h_fail = ctx
        .image_store_mut()
        .stage_raw_rgba8(&[255_u8; 16], 2, 2)
        .unwrap();
    ctx.image_store_mut().record_failed(h_fail);
    assert!(ctx.image_store_mut().is_failed(h_fail));
    let mut evicted_out = [RaviaImageHandle::default(); 4];
    assert_eq!(ctx.image_store_mut().drain_evicted(&mut evicted_out), 0);
    let mut failed_out = [RaviaImageHandle::default(); 4];
    let mut drained = 0_usize;
    assert_eq!(
        unsafe {
            crate::ffi_m8b::ravia_context_drain_failed_images(
                &raw mut ctx,
                failed_out.as_mut_ptr(),
                failed_out.len(),
                &raw mut drained,
            )
        },
        RaviaStatus::Ok
    );
    assert_eq!(drained, 1);
    assert_eq!(failed_out[0], h_fail);
}

#[test]
fn vector_canvas_literal_gradient_does_not_spuriously_theme_invalidate() {
    let Ok(mut headless) = RaviaHeadless::create(128, 128) else {
        return;
    };
    let mut ctx = RaviaContext::new();
    let pts = build_valid_path_points();
    let literal_grad = [GradientSpec {
        stop0: ColorToken {
            palette_index: 255,
            reserved: 0,
            literal_rgba8: 0xFF00_00FF,
        },
        stop1: ColorToken {
            palette_index: 255,
            reserved: 0,
            literal_rgba8: 0x00FF_00FF,
        },
        stop2: ColorToken {
            palette_index: 255,
            reserved: 0,
            literal_rgba8: 0,
        },
        param0: 1.57,
        param1: 0.0,
        param2: 0.0,
        param3: 0.0,
        kind: GRADIENT_KIND_LINEAR,
        stop_count: 2,
        stop0_pos_u16: 0,
        stop1_pos_u16: 65535,
        stop2_pos_u16: 65535,
    }];
    // Solid `color` has palette_index == 0 (Transparent); literal gradient must NOT mark theme-dependent.
    let cmds = [CanvasCommand {
        op: CANVAS_OP_PATH,
        flags: CANVAS_FLAG_FILL_ACTIVE,
        aux: 1,
        u0: 0,
        u1: pts.len() as u32,
        params: [0.0, 4.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0],
        ..CanvasCommand::default()
    }];
    let exts = [NodeExt {
        canvas_cmd_start: 0,
        canvas_cmd_count: 1,
        ..NodeExt::default()
    }];
    let ext_indices = [1_u16];
    let nodes = [ElementNode {
        kind: ELEMENT_KIND_CANVAS,
        interaction_flags: 0,
        event_slot_id: 0,
        first_child_index: NONE_INDEX,
        next_sibling_index: NONE_INDEX,
        child_count: 0,
        text_utf8_offset: 0,
        text_utf8_length: 0,
        component_id: 1,
        stable_key: 1,
        overlay_anchor_index: NONE_INDEX,
        scroll_offset_x: 0.0,
        scroll_offset_y: 0.0,
        style: Style {
            width: crate::abi::Dimension {
                unit: crate::abi::DimensionUnit::Pixels as u32,
                value: 128.0,
            },
            height: crate::abi::Dimension {
                unit: crate::abi::DimensionUnit::Pixels as u32,
                value: 128.0,
            },
            ..unsafe { std::mem::zeroed::<Style>() }
        },
    }];
    let mut layout_boxes = [LayoutBox::default()];
    let raw_packet = build_test_vector_packet(
        &nodes,
        &mut layout_boxes,
        &ext_indices,
        &exts,
        &literal_grad,
        &cmds,
        &pts,
    );
    let mut validated =
        unsafe { validate_frame_packet(&raw const raw_packet) }.expect("valid literal packet");
    let _ = headless
        .render_rgba8(&mut ctx, &mut validated, None)
        .expect("render literal gradient path");

    let mut alt_theme = ThemePalette::default();
    alt_theme.colors[5] = [0.2, 0.8, 0.9, 1.0];
    assert!(headless
        .set_theme_and_redraw_rgba8(&alt_theme, None)
        .is_ok());
    assert!(!headless.renderer().is_cached_frame_invalidated());
}

#[test]
fn animated_standalone_upload_recycles_staging_vec_capacity() {
    let Ok(mut headless) = RaviaHeadless::create(32, 32) else {
        return;
    };
    let mut ctx = RaviaContext::new();
    let frame0 = vec![255_u8; 8 * 8 * 4];
    let handle = ctx
        .image_store_mut()
        .stage_standalone(crate::image_decode::RaviaDecodedImage {
            natural_width: 8,
            natural_height: 8,
            decoded_width: 8,
            decoded_height: 8,
            rgba8: frame0,
        });
    let orig_ptr = ctx
        .image_store_mut()
        .get_mut(handle.id)
        .unwrap()
        .pending_rgba8
        .as_ref()
        .unwrap()
        .as_ptr();

    let nodes = [ElementNode {
        kind: 0, // ElementKind::Box
        interaction_flags: 0,
        event_slot_id: 0,
        first_child_index: NONE_INDEX,
        next_sibling_index: NONE_INDEX,
        child_count: 0,
        text_utf8_offset: 0,
        text_utf8_length: 0,
        component_id: 1,
        stable_key: 1,
        overlay_anchor_index: NONE_INDEX,
        scroll_offset_x: 0.0,
        scroll_offset_y: 0.0,
        style: unsafe { std::mem::zeroed::<Style>() },
    }];
    let mut layout_boxes = [LayoutBox::default()];
    let raw_packet = build_test_vector_packet(&nodes, &mut layout_boxes, &[], &[], &[], &[], &[]);
    let mut validated = unsafe { validate_frame_packet(&raw const raw_packet) }.unwrap();
    let _ = headless
        .render_rgba8(&mut ctx, &mut validated, None)
        .unwrap();

    // After upload, animated standalone entry retains its Vec capacity and update_rgba8 reuses it!
    let frame1 = vec![128_u8; 8 * 8 * 4];
    ctx.image_store_mut()
        .update_rgba8(handle, &frame1, 8, 8)
        .unwrap();
    let reused_ptr = ctx
        .image_store_mut()
        .get_mut(handle.id)
        .unwrap()
        .pending_rgba8
        .as_ref()
        .unwrap()
        .as_ptr();
    assert_eq!(orig_ptr, reused_ptr);
}
