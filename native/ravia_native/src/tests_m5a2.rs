//! Unit, ABI validation, float `AspectRatio`, analytical GPU gradient, focal/zoom `<Image>` crop,
//! shear/reflection transform, `resvg` SVG rasterization, `RaviaHeadless::resize`, and native
//! PNG/JPEG codec tests for `M5a.2`.

use std::mem::{align_of, size_of};
use std::ptr;

use crate::abi::{
    validate_frame_packet, ColorToken, Corners, Dimension, DimensionUnit, Edges, ElementNode,
    FramePacket, LayoutBox, RaviaImageHandle, RaviaStatus, Style, ThemePalette,
    ELEMENT_KIND_CONTAINER, ELEMENT_KIND_IMAGE, IMAGE_FIT_CONTAIN, IMAGE_FIT_COVER, IMAGE_FIT_FILL,
    IMAGE_FIT_NONE, LITERAL_PALETTE_SENTINEL, NONE_INDEX, UTF8_CAPACITY_BYTES,
};
use crate::abi_m5a::{
    NodeExt, NODE_EXT_FLAG_HAS_CUSTOM_ASPECT_RATIO, NODE_EXT_FLAG_HAS_GRADIENT,
    NODE_EXT_FLAG_HAS_IMAGE_CROP,
};
use crate::abi_m5a2::{
    GradientSpec, ImageCrop, GRADIENT_KIND_LINEAR, GRADIENT_KIND_RADIAL, MAX_GRADIENTS,
    MAX_IMAGE_CROPS,
};
use crate::abi_visual::VisualEffect;
use crate::ffi_m5a2::{
    ravia_encode_jpeg, ravia_encode_png, ravia_encoded_bytes_free,
    ravia_headless_create_from_surface, ravia_headless_resize, ravia_image_stage_rgba8,
    ravia_svg_clear_custom_fonts, ravia_svg_rasterize,
};
use crate::gpu::frame_extras::FrameExtrasUniform;
use crate::gpu::{pack_opacity_and_rotation, RaviaHeadless};
use crate::image_decode::{decode_image, RaviaDecodedImage, DECODER_MODE_PURE_RUST};
use crate::image_encode::{encode_jpeg_rgba8, encode_png_rgba8, RaviaEncodedBytes};
use crate::layout::RaviaContext;
use crate::svg_raster::{
    is_svg_payload, rasterize_svg, rasterize_svg_fit, svg_custom_font_count_for_family,
    MAX_SVG_INPUT_BYTES,
};

fn default_style() -> Style {
    Style {
        direction: 0,
        justify_content: 0,
        align_items: 0,
        flex_wrap: 0,
        position: 0,
        overflow: 0,
        font_weight: 400,
        width: Dimension {
            unit: DimensionUnit::Auto as u32,
            value: 0.0,
        },
        height: Dimension {
            unit: DimensionUnit::Auto as u32,
            value: 0.0,
        },
        min_width: Dimension {
            unit: DimensionUnit::Auto as u32,
            value: 0.0,
        },
        min_height: Dimension {
            unit: DimensionUnit::Auto as u32,
            value: 0.0,
        },
        max_width: Dimension {
            unit: DimensionUnit::Auto as u32,
            value: 0.0,
        },
        max_height: Dimension {
            unit: DimensionUnit::Auto as u32,
            value: 0.0,
        },
        padding: Edges {
            top: 0.0,
            right: 0.0,
            bottom: 0.0,
            left: 0.0,
        },
        margin: Edges {
            top: 0.0,
            right: 0.0,
            bottom: 0.0,
            left: 0.0,
        },
        inset: Edges {
            top: f32::NAN,
            right: f32::NAN,
            bottom: f32::NAN,
            left: f32::NAN,
        },
        flex_grow: 0.0,
        flex_shrink: 1.0,
        flex_basis: Dimension {
            unit: DimensionUnit::Auto as u32,
            value: 0.0,
        },
        gap_row: 0.0,
        gap_column: 0.0,
        border_radius: Corners {
            top_left: 0.0,
            top_right: 0.0,
            bottom_right: 0.0,
            bottom_left: 0.0,
        },
        border_width: 0.0,
        font_size: 14.0,
        line_height: 0.0,
        flags: 0,
        background: ColorToken {
            palette_index: 0,
            reserved: 0,
            literal_rgba8: 0,
        },
        border_color: ColorToken {
            palette_index: 0,
            reserved: 0,
            literal_rgba8: 0,
        },
        text_color: ColorToken {
            palette_index: 6,
            reserved: 0,
            literal_rgba8: 0,
        },
        shadow_offset_x: 0.0,
        shadow_offset_y: 0.0,
        shadow_blur: 0.0,
        shadow_spread: 0.0,
        shadow_color: ColorToken {
            palette_index: 0,
            reserved: 0,
            literal_rgba8: 0,
        },
        overflow_y: 0,
        overlay_placement: 0,
        overlay_offset_px: 0,
    }
}

fn hex_color(rgba8: u32) -> ColorToken {
    ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: rgba8,
    }
}

fn theme_color(slot: u16) -> ColorToken {
    ColorToken {
        palette_index: slot,
        reserved: 0,
        literal_rgba8: 0,
    }
}

fn transparent_color() -> ColorToken {
    ColorToken {
        palette_index: 0,
        reserved: 0,
        literal_rgba8: 0,
    }
}

fn make_node(kind: u8, style: Style) -> ElementNode {
    ElementNode {
        kind,
        interaction_flags: 0,
        event_slot_id: 0,
        first_child_index: NONE_INDEX,
        next_sibling_index: NONE_INDEX,
        child_count: 0,
        component_id: 1,
        stable_key: 1,
        text_utf8_offset: 0,
        text_utf8_length: 0,
        scroll_offset_x: 0.0,
        scroll_offset_y: 0.0,
        overlay_anchor_index: NONE_INDEX,
        style,
    }
}

fn sample_rgba(pixels: &[u8], width: u32, x: u32, y: u32) -> [u8; 4] {
    let idx = ((y * width + x) * 4) as usize;
    [
        pixels[idx],
        pixels[idx + 1],
        pixels[idx + 2],
        pixels[idx + 3],
    ]
}

fn light_palette() -> ThemePalette {
    let mut colors = [[0.0_f32; 4]; 64];
    colors[1] = [1.0, 1.0, 1.0, 1.0]; // AppBackground white
    colors[9] = [0.0, 0.4, 1.0, 1.0]; // Accent blue
    colors[11] = [0.0, 0.8, 0.2, 1.0]; // Success green
    ThemePalette { colors }
}

fn dark_palette() -> ThemePalette {
    let mut colors = [[0.0_f32; 4]; 64];
    colors[1] = [0.05, 0.05, 0.08, 1.0]; // AppBackground near-black
    colors[9] = [1.0, 0.5, 0.0, 1.0]; // Accent orange
    colors[11] = [0.9, 0.1, 0.4, 1.0]; // Success magenta
    ThemePalette { colors }
}

#[test]
fn m5a2_abi_sizes_and_packet_validation() {
    assert_eq!(size_of::<ImageCrop>(), 32);
    assert_eq!(align_of::<ImageCrop>(), 4);
    assert_eq!(size_of::<GradientSpec>(), 48);
    assert_eq!(align_of::<GradientSpec>(), 4);
    assert_eq!(size_of::<FramePacket>(), 152);
    assert_eq!(UTF8_CAPACITY_BYTES, 635_392);
    assert!(size_of::<FrameExtrasUniform>() <= 16_384);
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

#[test]
fn m5a2_custom_float_aspect_ratio_taffy_layout() {
    let mut ctx = RaviaContext::new();
    let mut root_style = default_style();
    root_style.direction = 1; // Column so child doesn't cross-axis stretch vertically
    root_style.align_items = 1; // FlexStart
    root_style.width = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 210.0,
    };
    root_style.height = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 200.0,
    };
    let mut child_style = default_style();
    child_style.width = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 210.0,
    };

    let mut root = make_node(ELEMENT_KIND_CONTAINER, root_style);
    root.first_child_index = 1;
    root.child_count = 1;
    let child = make_node(ELEMENT_KIND_CONTAINER, child_style);

    let nodes = [root, child];
    let mut boxes = [LayoutBox::default(); 2];
    let ext_indices = [0_u16, 1_u16];
    let exts = [NodeExt {
        flags: NODE_EXT_FLAG_HAS_CUSTOM_ASPECT_RATIO,
        custom_aspect_ratio: 21.0 / 9.0,
        ..NodeExt::default()
    }];

    let mut packet = FramePacket::empty();
    packet.nodes = nodes.as_ptr();
    packet.layout_boxes_out = boxes.as_mut_ptr();
    packet.node_count = 2;
    packet.root_node_index = 0;
    packet.logical_width = 210.0;
    packet.logical_height = 200.0;
    packet.dpi_scale = 1.0;
    packet.node_ext_indices = ext_indices.as_ptr();
    packet.node_exts = exts.as_ptr();
    packet.node_ext_count = 1;

    let mut validated = unsafe { validate_frame_packet(&raw const packet) }.expect("valid packet");
    ctx.compute_layout(&mut validated).expect("layout ok");

    // 210 / (21 / 9) == 90.0 exactly.
    assert!((boxes[1].width - 210.0).abs() < 0.01);
    assert!((boxes[1].height - 90.0).abs() < 0.01);
}

#[test]
fn m5a2_headless_gpu_linear_radial_gradients_premul_source_over_and_theme_swap() {
    let mut ctx = RaviaContext::new();
    let mut headless = RaviaHeadless::create(128, 64).expect("headless init");
    let mut pixels = vec![0_u8; 128 * 64 * 4];

    let mut root_style = default_style();
    root_style.direction = 1; // Column so child doesn't cross-axis stretch vertically
    root_style.align_items = 1; // FlexStart
    root_style.width = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 128.0,
    };
    root_style.height = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 64.0,
    };
    // Red base background behind semi-transparent gradient to verify Porter-Duff source-over.
    root_style.background = hex_color(0xFF00_00FF);

    let nodes = [make_node(ELEMENT_KIND_CONTAINER, root_style)];
    let mut boxes = [LayoutBox::default()];
    let ext_indices = [1_u16];
    let exts = [NodeExt {
        flags: NODE_EXT_FLAG_HAS_GRADIENT,
        visual_ext_index: 1 << 16,
        ..NodeExt::default()
    }];

    // 1. 3-stop horizontal linear gradient: Theme Accent -> Green -> Transparent (revealing red bg on right!)
    let grads = [GradientSpec {
        kind: GRADIENT_KIND_LINEAR,
        stop_count: 3,
        stop0_pos_u16: 0,
        stop1_pos_u16: 32768,
        stop2_pos_u16: 65535,
        stop0: theme_color(9), // Accent: blue in light, orange in dark
        stop1: hex_color(0x00FF_00FF),
        stop2: hex_color(0x0000_0000), // Transparent -> shows red Style.Background!
        param0: std::f32::consts::FRAC_PI_2, // 90 deg = rightward (+x)
        param1: 0.0,
        param2: 0.0,
        param3: 0.0,
    }];

    let mut packet = FramePacket::empty();
    packet.nodes = nodes.as_ptr();
    packet.layout_boxes_out = boxes.as_mut_ptr();
    packet.node_count = 1;
    packet.root_node_index = 0;
    packet.logical_width = 128.0;
    packet.logical_height = 64.0;
    packet.dpi_scale = 1.0;
    packet.node_ext_indices = ext_indices.as_ptr();
    packet.node_exts = exts.as_ptr();
    packet.node_ext_count = 1;
    packet.gradients = grads.as_ptr();
    packet.gradient_count = 1;

    headless.set_theme(&light_palette());
    let mut validated = unsafe { validate_frame_packet(&raw const packet) }.expect("valid packet");
    let stats = headless
        .render_rgba8(&mut ctx, &mut validated, Some(&mut pixels))
        .expect("render ok");
    assert_eq!(stats.draw_calls, 1);

    let left_light = sample_rgba(&pixels, 128, 2, 32);
    let mid_light = sample_rgba(&pixels, 128, 64, 32);
    let right_light = sample_rgba(&pixels, 128, 125, 32);
    // Left: Light Accent (blue dominant)
    assert!(
        left_light[2] > 200 && left_light[0] < 40,
        "left_light={left_light:?}"
    );
    // Middle: pure green stop
    assert!(
        mid_light[1] > 220 && mid_light[0] < 40,
        "mid_light={mid_light:?}"
    );
    // Right: transparent gradient stop composited source-over red Style.Background!
    assert!(
        right_light[0] > 220 && right_light[1] < 40 && right_light[2] < 40,
        "right_light={right_light:?}"
    );

    // O(1) Light -> Dark theme swap updates stop0 from Blue to Orange with 0 relayouts!
    let solves_before = ctx.layout_solve_count();
    headless
        .set_theme_and_redraw_rgba8(&dark_palette(), Some(&mut pixels))
        .expect("theme swap ok");
    assert_eq!(ctx.layout_solve_count(), solves_before);
    let left_dark = sample_rgba(&pixels, 128, 2, 32);
    assert!(
        left_dark[0] > 200 && left_dark[2] < 40,
        "left_dark={left_dark:?}"
    );
}

#[test]
fn m5a2_headless_gpu_radial_gradient() {
    let mut ctx = RaviaContext::new();
    let mut headless = RaviaHeadless::create(128, 64).expect("headless init");
    let mut pixels = vec![0_u8; 128 * 64 * 4];

    let mut root_style = default_style();
    root_style.width = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 128.0,
    };
    root_style.height = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 64.0,
    };
    let nodes = [make_node(ELEMENT_KIND_CONTAINER, root_style)];
    let mut boxes = [LayoutBox::default()];
    let ext_indices = [1_u16];
    let exts = [NodeExt {
        flags: NODE_EXT_FLAG_HAS_GRADIENT,
        visual_ext_index: 1 << 16,
        ..NodeExt::default()
    }];
    let radial_grads = [GradientSpec {
        kind: GRADIENT_KIND_RADIAL,
        stop_count: 2,
        stop0_pos_u16: 0,
        stop1_pos_u16: 65535,
        stop2_pos_u16: 0,
        stop0: hex_color(0xFFFF_FFFF),
        stop1: hex_color(0x0000_FFFF),
        stop2: transparent_color(),
        param0: 0.5,
        param1: 0.5,
        param2: 0.0,
        param3: 0.0,
    }];
    let mut packet = FramePacket::empty();
    packet.nodes = nodes.as_ptr();
    packet.layout_boxes_out = boxes.as_mut_ptr();
    packet.node_count = 1;
    packet.root_node_index = 0;
    packet.logical_width = 128.0;
    packet.logical_height = 64.0;
    packet.dpi_scale = 1.0;
    packet.node_ext_indices = ext_indices.as_ptr();
    packet.node_exts = exts.as_ptr();
    packet.node_ext_count = 1;
    packet.gradients = radial_grads.as_ptr();
    packet.gradient_count = 1;
    headless.set_theme(&light_palette());
    let mut validated_rad =
        unsafe { validate_frame_packet(&raw const packet) }.expect("valid radial");
    headless
        .render_rgba8(&mut ctx, &mut validated_rad, Some(&mut pixels))
        .expect("radial render ok");
    let center = sample_rgba(&pixels, 128, 64, 32);
    let corner = sample_rgba(&pixels, 128, 1, 1);
    assert!(center[0] > 230 && center[1] > 230 && center[2] > 230);
    assert!(corner[2] > 220 && corner[0] < 40);
}

fn build_quadrant_rgba8() -> Vec<u8> {
    let mut quad_img = vec![0_u8; 64 * 64 * 4];
    for y in 0..64 {
        for x in 0..64 {
            let idx = (y * 64 + x) * 4;
            let color: [u8; 4] = match (x < 32, y < 32) {
                (true, true) => [255, 0, 0, 255],
                (false, true) => [0, 255, 0, 255],
                (true, false) => [0, 0, 255, 255],
                (false, false) => [255, 255, 0, 255],
            };
            quad_img[idx..idx + 4].copy_from_slice(&color);
        }
    }
    quad_img
}

#[test]
fn m5a2_headless_gpu_image_focal_zoom_source_rect_zero_relayout() {
    let mut ctx = RaviaContext::new();
    let mut headless = RaviaHeadless::create(64, 64).expect("headless init");
    let mut pixels = vec![0_u8; 64 * 64 * 4];
    let quad_img = build_quadrant_rgba8();
    let handle = ctx
        .image_store_mut()
        .stage_raw_rgba8(&quad_img, 64, 64)
        .expect("stage raw rgba8");

    let px64 = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 64.0,
    };
    let mut style = default_style();
    style.width = px64;
    style.height = px64;
    style.flags = u32::from(IMAGE_FIT_COVER) << 6;

    let mut node = make_node(ELEMENT_KIND_IMAGE, style);
    node.text_utf8_offset = handle.id;
    node.text_utf8_length = handle.generation;
    let mut nodes = [node];
    let mut boxes = [LayoutBox::default()];
    let ext_indices = [1_u16];
    let exts = [NodeExt {
        flags: NODE_EXT_FLAG_HAS_IMAGE_CROP,
        visual_ext_index: 1,
        ..NodeExt::default()
    }];
    let mut crops = [ImageCrop {
        focal_x: 0.0,
        focal_y: 0.0,
        zoom: 2.0,
        ..ImageCrop::default()
    }];

    let mut packet = FramePacket::empty();
    packet.nodes = nodes.as_ptr();
    packet.layout_boxes_out = boxes.as_mut_ptr();
    packet.node_count = 1;
    packet.root_node_index = 0;
    packet.logical_width = 64.0;
    packet.logical_height = 64.0;
    packet.dpi_scale = 1.0;
    packet.node_ext_indices = ext_indices.as_ptr();
    packet.node_exts = exts.as_ptr();
    packet.node_ext_count = 1;
    packet.image_crops = crops.as_ptr();
    packet.image_crop_count = 1;

    headless.set_theme(&light_palette());
    let mut validated =
        unsafe { validate_frame_packet(&raw const packet) }.expect("valid crop packet");
    headless
        .render_rgba8(&mut ctx, &mut validated, Some(&mut pixels))
        .expect("render ok");
    let solves_after_first = ctx.layout_solve_count();
    let tl = sample_rgba(&pixels, 64, 32, 32);
    assert!(tl[0] > 230 && tl[1] < 20 && tl[2] < 20, "TL zoom={tl:?}");

    // Pan focal point to BR (1.0, 1.0) at 2x zoom -> Yellow with ZERO taffy relayouts!
    crops[0].focal_x = 1.0;
    crops[0].focal_y = 1.0;
    packet.image_crops = crops.as_ptr();
    let mut validated2 =
        unsafe { validate_frame_packet(&raw const packet) }.expect("valid pan packet");
    headless
        .render_rgba8(&mut ctx, &mut validated2, Some(&mut pixels))
        .expect("render 2 ok");
    assert_eq!(ctx.layout_solve_count(), solves_after_first);
    let br = sample_rgba(&pixels, 64, 32, 32);
    assert!(br[0] > 230 && br[1] > 230 && br[2] < 20, "BR zoom={br:?}");

    // SourceRect pre-crop on TR quadrant -> Green across all fit modes (Contain, Fill, None).
    crops[0] = ImageCrop {
        focal_x: 0.5,
        focal_y: 0.5,
        zoom: 1.0,
        flags: 1,
        src_x: 0.5,
        src_y: 0.0,
        src_w: 0.5,
        src_h: 0.5,
    };
    for fit in [IMAGE_FIT_CONTAIN, IMAGE_FIT_FILL, IMAGE_FIT_NONE] {
        nodes[0].style.flags = u32::from(fit) << 6;
        packet.nodes = nodes.as_ptr();
        packet.image_crops = crops.as_ptr();
        let mut v = unsafe { validate_frame_packet(&raw const packet) }.expect("valid fit packet");
        headless
            .render_rgba8(&mut ctx, &mut v, Some(&mut pixels))
            .expect("render fit ok");
        let center = sample_rgba(&pixels, 64, 32, 32);
        assert!(
            center[1] > 230 && center[0] < 20 && center[2] < 20,
            "fit={fit} center={center:?}"
        );
    }
}

#[test]
fn m5a2_headless_gpu_shear_and_negative_scale_reflection_flip() {
    let mut ctx = RaviaContext::new();
    let mut headless = RaviaHeadless::create(64, 64).expect("headless init");
    let mut pixels = vec![0_u8; 64 * 64 * 4];

    // 2-half image: Left=Red, Right=Blue.
    let mut split_img = vec![0_u8; 64 * 64 * 4];
    for y in 0..64 {
        for x in 0..64 {
            let idx = (y * 64 + x) * 4;
            let color: [u8; 4] = if x < 32 {
                [255, 0, 0, 255]
            } else {
                [0, 0, 255, 255]
            };
            split_img[idx..idx + 4].copy_from_slice(&color);
        }
    }
    let handle = ctx
        .image_store_mut()
        .stage_raw_rgba8(&split_img, 64, 64)
        .expect("stage split img");

    // 1. Negative scale-x reflection flip (`scale_x = -1.0`): Left becomes Blue, Right becomes Red!
    let mut style = default_style();
    style.width = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 64.0,
    };
    style.height = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 64.0,
    };
    style.flags = (u32::from(IMAGE_FIT_FILL) << 6) | (1_u32 << 20); // visual_effect_index = 1

    let mut node = make_node(ELEMENT_KIND_IMAGE, style);
    node.text_utf8_offset = handle.id;
    node.text_utf8_length = handle.generation;
    let nodes = [node];
    let mut boxes = [LayoutBox::default()];
    let effects = [VisualEffect {
        translate_x: 0.0,
        translate_y: 0.0,
        scale_x: -1.0,
        scale_y: 1.0,
        opacity: 1.0,
        rotation_radians: 0.0,
        origin_x: 0.5,
        origin_y: 0.5,
    }];

    let mut packet = FramePacket::empty();
    packet.nodes = nodes.as_ptr();
    packet.layout_boxes_out = boxes.as_mut_ptr();
    packet.node_count = 1;
    packet.root_node_index = 0;
    packet.logical_width = 64.0;
    packet.logical_height = 64.0;
    packet.dpi_scale = 1.0;
    packet.visual_effects = effects.as_ptr();
    packet.visual_effect_count = 1;

    headless.set_theme(&light_palette());
    let mut validated =
        unsafe { validate_frame_packet(&raw const packet) }.expect("valid flip packet");
    headless
        .render_rgba8(&mut ctx, &mut validated, Some(&mut pixels))
        .expect("render flip ok");
    let left = sample_rgba(&pixels, 64, 10, 32);
    let right = sample_rgba(&pixels, 64, 54, 32);
    assert!(
        left[2] > 230 && left[0] < 20,
        "mirrored left should be Blue, got {left:?}"
    );
    assert!(
        right[0] > 230 && right[2] < 20,
        "mirrored right should be Red, got {right:?}"
    );
}

#[test]
fn m5a2_headless_gpu_nested_non_uniform_scale_and_rotation_shear() {
    let mut ctx = RaviaContext::new();
    let mut headless = RaviaHeadless::create(64, 64).expect("headless init");
    let mut pixels = vec![0_u8; 64 * 64 * 4];
    headless.set_theme(&light_palette());
    let mut packet = FramePacket::empty();
    packet.root_node_index = 0;
    packet.logical_width = 64.0;
    packet.logical_height = 64.0;
    packet.dpi_scale = 1.0;

    // Nested non-uniform scale (2.0, 0.5) on parent + 45deg rotation on child => true affine shear!
    let mut p_style = default_style();
    p_style.width = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 64.0,
    };
    p_style.height = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 64.0,
    };
    p_style.flags = 1_u32 << 20; // fx 1
    let mut c_style = default_style();
    c_style.width = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 24.0,
    };
    c_style.height = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 24.0,
    };
    c_style.margin = Edges {
        top: 20.0,
        right: 0.0,
        bottom: 0.0,
        left: 20.0,
    };
    c_style.background = hex_color(0x00FF_00FF);
    c_style.flags = 2_u32 << 20; // fx 2

    let mut parent = make_node(ELEMENT_KIND_CONTAINER, p_style);
    parent.first_child_index = 1;
    parent.child_count = 1;
    let child = make_node(ELEMENT_KIND_CONTAINER, c_style);
    let shear_nodes = [parent, child];
    let mut shear_boxes = [LayoutBox::default(); 2];
    let shear_effects = [
        VisualEffect {
            translate_x: 0.0,
            translate_y: 0.0,
            scale_x: 2.0,
            scale_y: 0.5,
            opacity: 1.0,
            rotation_radians: 0.0,
            origin_x: 0.5,
            origin_y: 0.5,
        },
        VisualEffect {
            translate_x: 0.0,
            translate_y: 0.0,
            scale_x: 1.0,
            scale_y: 1.0,
            opacity: 1.0,
            rotation_radians: std::f32::consts::FRAC_PI_6,
            origin_x: 0.5,
            origin_y: 0.5,
        },
    ];
    packet.nodes = shear_nodes.as_ptr();
    packet.layout_boxes_out = shear_boxes.as_mut_ptr();
    packet.node_count = 2;
    packet.visual_effects = shear_effects.as_ptr();
    packet.visual_effect_count = 2;
    let mut v_shear =
        unsafe { validate_frame_packet(&raw const packet) }.expect("valid shear packet");
    headless
        .render_rgba8(&mut ctx, &mut v_shear, Some(&mut pixels))
        .expect("render shear ok");
    let center = sample_rgba(&pixels, 64, 32, 32);
    let inside_ne = sample_rgba(&pixels, 64, 58, 30);
    let outside_se = sample_rgba(&pixels, 64, 58, 34);
    let inside_sw = sample_rgba(&pixels, 64, 6, 34);
    let outside_nw = sample_rgba(&pixels, 64, 6, 30);
    assert!(
        center[1] > 230 && center[0] < 20,
        "sheared center should be Green, got {center:?}"
    );
    assert!(
        inside_ne[1] > 230 && inside_ne[0] < 20,
        "sheared NE corner (58,30) should be Green, got {inside_ne:?}"
    );
    assert!(
        outside_se[1] < 20 && outside_se[3] == 0,
        "sheared SE exterior (58,34) should be transparent exterior, got {outside_se:?}"
    );
    assert!(
        inside_sw[1] > 230 && inside_sw[0] < 20,
        "sheared SW corner (6,34) should be Green, got {inside_sw:?}"
    );
    assert!(
        outside_nw[1] < 20 && outside_nw[3] == 0,
        "sheared NW exterior (6,30) should be transparent exterior, got {outside_nw:?}"
    );
}

#[test]
fn m5a2_svg_resvg_rasterize_hidpi_upscale_bomb_guardrails_and_transparent_decode() {
    let svg = br##"<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 16 16">
        <rect x="0" y="0" width="8" height="16" fill="#FF0000"/>
        <rect x="8" y="0" width="8" height="16" fill="#0000FF"/>
    </svg>"##;

    assert!(is_svg_payload(svg));
    assert!(is_svg_payload(
        b"\xEF\xBB\xBF  <?xml version=\"1.0\"?><svg/>"
    ));
    assert!(!is_svg_payload(b"\x89PNG\r\n\x1a\n"));

    // Upscaling 16x16 logical viewBox to 128x128 physical raster preserves logical natural size.
    let raster = rasterize_svg(svg, 128).expect("svg rasterize ok");
    assert_eq!(raster.natural_width, 16);
    assert_eq!(raster.natural_height, 16);
    assert_eq!(raster.decoded_width, 128);
    assert_eq!(raster.decoded_height, 128);
    let left = sample_rgba(&raster.rgba8, 128, 16, 64);
    let right = sample_rgba(&raster.rgba8, 128, 112, 64);
    assert_eq!(left, [255, 0, 0, 255]);
    assert_eq!(right, [0, 0, 255, 255]);

    // Transparent SVG decode via standard `decode_image`.
    let via_decode = decode_image(svg, 64, DECODER_MODE_PURE_RUST).expect("decode_image svg ok");
    assert_eq!(via_decode.decoded_width, 64);
    assert_eq!(via_decode.natural_width, 16);

    // SVG with <text> triggers lazy fontdb cleanly without crashing.
    let text_svg = br##"<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 32">
        <rect width="64" height="32" fill="#FFFFFF"/>
        <text x="4" y="24" font-size="16" fill="#000000">Hi</text>
    </svg>"##;
    let text_raster = rasterize_svg(text_svg, 64).expect("text svg ok");
    assert_eq!(text_raster.decoded_width, 64);

    // Guardrails: empty, malformed, oversized > 8 MiB.
    assert_eq!(
        rasterize_svg(b"", 64).unwrap_err(),
        RaviaStatus::ImageDecodeFailed
    );
    assert_eq!(
        rasterize_svg(b"<svg><broken", 64).unwrap_err(),
        RaviaStatus::ImageDecodeFailed
    );
    let huge = vec![b' '; MAX_SVG_INPUT_BYTES + 1];
    assert_eq!(
        rasterize_svg(&huge, 64).unwrap_err(),
        RaviaStatus::ImageTooLarge
    );
}

#[test]
fn m5a2_headless_resize_png_jpeg_encode_and_ffi_guards() {
    let mut headless = RaviaHeadless::create(32, 32).expect("headless create");
    assert_eq!(
        headless.resize(0, 32).unwrap_err(),
        RaviaStatus::InvalidArgument
    );
    headless.resize(48, 24).expect("headless resize ok");
    // No-op same size succeeds.
    headless.resize(48, 24).expect("headless resize noop ok");

    // 4x2 straight-alpha RGBA8 buffer with opaque & transparent pixels.
    let mut rgba = vec![0_u8; 4 * 2 * 4];
    for p in 0..8 {
        let base = p * 4;
        if p < 4 {
            rgba[base..base + 4].copy_from_slice(&[20, 120, 240, 255]);
        } else {
            rgba[base..base + 4].copy_from_slice(&[255, 0, 0, 0]); // transparent -> white in JPEG
        }
    }

    // PNG round-trip is lossless.
    let png_bytes = encode_png_rgba8(&rgba, 4, 2).expect("encode png ok");
    assert!(png_bytes.starts_with(b"\x89PNG\r\n\x1a\n"));
    let decoded_png = decode_image(&png_bytes, 64, DECODER_MODE_PURE_RUST).expect("decode png");
    assert_eq!(decoded_png.rgba8, rgba);

    // JPEG encoding succeeds, composites alpha over white, and validates quality bounds.
    assert_eq!(
        encode_jpeg_rgba8(&rgba, 4, 2, 0).unwrap_err(),
        RaviaStatus::InvalidArgument
    );
    assert_eq!(
        encode_jpeg_rgba8(&rgba, 4, 2, 101).unwrap_err(),
        RaviaStatus::InvalidArgument
    );
    let jpg_bytes = encode_jpeg_rgba8(&rgba, 4, 2, 95).expect("encode jpeg ok");
    assert!(
        jpg_bytes.len() > 16
            && jpg_bytes[0] == 0xFF
            && jpg_bytes[1] == 0xD8
            && jpg_bytes[2] == 0xFF
    );
    let decoded_jpg = decode_image(&jpg_bytes, 64, DECODER_MODE_PURE_RUST).expect("decode jpg");
    let bottom_px = sample_rgba(&decoded_jpg.rgba8, 4, 2, 1);
    assert!(
        bottom_px[0] > 235 && bottom_px[1] > 235 && bottom_px[2] > 235,
        "transparent row should composite over white, got {bottom_px:?}"
    );

    // FFI safety null/error guards.
    let mut out_headless: *mut RaviaHeadless = ptr::null_mut();
    assert_eq!(
        unsafe { ravia_headless_create_from_surface(ptr::null(), 32, 32, &raw mut out_headless) },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe { ravia_headless_resize(ptr::null_mut(), 32, 32) },
        RaviaStatus::NullPointer
    );
    let mut handle = RaviaImageHandle::default();
    assert_eq!(
        unsafe {
            ravia_image_stage_rgba8(
                ptr::null_mut(),
                rgba.as_ptr(),
                rgba.len(),
                4,
                2,
                &raw mut handle,
            )
        },
        RaviaStatus::NullPointer
    );
    let mut decoded_ptr: *mut RaviaDecodedImage = ptr::null_mut();
    assert_eq!(
        unsafe { ravia_svg_rasterize(ptr::null(), 0, 64, &raw mut decoded_ptr, ptr::null_mut()) },
        RaviaStatus::NullPointer
    );
    assert_eq!(ravia_svg_clear_custom_fonts(), RaviaStatus::Ok);

    let mut enc = RaviaEncodedBytes {
        ptr: ptr::null_mut(),
        len: 0,
        capacity: 0,
    };
    assert_eq!(
        unsafe { ravia_encode_png(rgba.as_ptr(), rgba.len(), 4, 2, &raw mut enc) },
        RaviaStatus::Ok
    );
    assert!(!enc.ptr.is_null() && enc.len > 8);
    assert_eq!(unsafe { ravia_encoded_bytes_free(enc) }, RaviaStatus::Ok);

    assert_eq!(
        unsafe { ravia_encode_jpeg(rgba.as_ptr(), rgba.len(), 4, 2, 90, &raw mut enc) },
        RaviaStatus::Ok
    );
    assert!(!enc.ptr.is_null() && enc.len > 8);
    assert_eq!(unsafe { ravia_encoded_bytes_free(enc) }, RaviaStatus::Ok);
}

#[test]
fn m5a2_rot_u15_cardinal_quantization_bit_exact() {
    use std::f32::consts::{FRAC_PI_2, FRAC_PI_4, PI, TAU};
    let cases = [
        (0.0_f32, 0_u32),
        (FRAC_PI_4, 4096_u32),
        (FRAC_PI_2, 8192_u32),
        (PI, 16384_u32),
        (3.0 * FRAC_PI_2, 24576_u32),
    ];
    for (rad, expected_slot) in cases {
        let packed = pack_opacity_and_rotation(1.0, rad);
        assert_eq!(packed & (1 << 31), 0);
        let rot_u15 = (packed >> 16) & 0x7FFF;
        assert_eq!(rot_u15, expected_slot);
        #[allow(clippy::cast_precision_loss)]
        let unpacked = (rot_u15 as f32) * (TAU / 32768.0);
        assert!(
            (unpacked - rad).abs() < 1e-5,
            "rad={rad} unpacked={unpacked}"
        );
    }
}

#[test]
fn m5a2_svg_blocks_external_local_file_href() {
    let mut red_4x4 = vec![0_u8; 4 * 4 * 4];
    for px in red_4x4.chunks_exact_mut(4) {
        px.copy_from_slice(&[255, 0, 0, 255]);
    }
    let png = encode_png_rgba8(&red_4x4, 4, 4).expect("encode temp png");
    let tmp_path =
        std::env::temp_dir().join(format!("ravia_m5a2_href_sec_{}.png", std::process::id()));
    std::fs::write(&tmp_path, &png).expect("write temp png");

    let svg = format!(
        "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 16 16\">\
         <image href=\"{}\" width=\"16\" height=\"16\"/>\
         </svg>",
        tmp_path.display()
    );
    let raster = rasterize_svg(svg.as_bytes(), 16).expect("svg parses cleanly");
    let _ = std::fs::remove_file(&tmp_path);

    // Every pixel must remain transparent — external local file href MUST NOT be read!
    assert!(
        raster.rgba8.chunks_exact(4).all(|px| px[3] == 0),
        "external local file href leaked into SVG output!"
    );
}

#[test]
fn m5a2_svg_custom_font_dedup_disposal_and_asymmetric_fit() {
    const TEST_FAMILY_ID: u16 = 777;
    let font_path = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../samples/Ravia.Samples.M4b/assets/fonts/RaviaDisplay.ttf");
    let font_bytes = std::fs::read(&font_path).expect("read RaviaDisplay.ttf");

    let mut ctx1 = RaviaContext::new();
    let mut ctx2 = RaviaContext::new();
    assert!(ctx1
        .atlas_mut()
        .register_font_memory(TEST_FAMILY_ID, font_bytes.clone()));
    assert_eq!(svg_custom_font_count_for_family(TEST_FAMILY_ID), 1);

    // Registering identical font bytes on a second context deduplicates cleanly (zero leak).
    assert!(ctx2
        .atlas_mut()
        .register_font_memory(TEST_FAMILY_ID, font_bytes));
    assert_eq!(svg_custom_font_count_for_family(TEST_FAMILY_ID), 1);

    // Dropping/clearing one context leaves shared SVG font mirror intact for remaining contexts.
    assert!(ctx1.atlas_mut().clear_custom_fonts());
    drop(ctx1);
    assert_eq!(svg_custom_font_count_for_family(TEST_FAMILY_ID), 1);

    // Asymmetric fit inside (200, 50) for a 100x50 SVG -> 100x50 (exact aspect preservation).
    let wide_svg = br##"<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 50">
        <rect width="100" height="50" fill="#10B981"/>
        <text x="10" y="34" font-size="24" fill="#FFFFFF">RV</text>
    </svg>"##;
    let fitted = rasterize_svg_fit(wide_svg, 200, 50).expect("asymmetric svg fit ok");
    assert_eq!(fitted.decoded_width, 100);
    assert_eq!(fitted.decoded_height, 50);
    assert_eq!(fitted.natural_width, 100);
    assert_eq!(fitted.natural_height, 50);
}

#[test]
fn m5a2_headless_create_shared_survives_source_drop() {
    let source = RaviaHeadless::create(16, 16).expect("source headless");
    let (device, queue) = source.clone_device_and_queue();
    let mut shared = RaviaHeadless::create_shared(device, queue, 32, 32).expect("shared headless");
    drop(source);

    let mut ctx = RaviaContext::new();
    let mut style = default_style();
    style.width = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 32.0,
    };
    style.height = Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: 32.0,
    };
    style.background = hex_color(0x00FF_00FF);
    let nodes = [make_node(ELEMENT_KIND_CONTAINER, style)];
    let mut boxes = [LayoutBox::default()];
    let mut packet = FramePacket::empty();
    packet.nodes = nodes.as_ptr();
    packet.layout_boxes_out = boxes.as_mut_ptr();
    packet.node_count = 1;
    packet.root_node_index = 0;
    packet.logical_width = 32.0;
    packet.logical_height = 32.0;
    packet.dpi_scale = 1.0;

    let mut pixels = vec![0_u8; 32 * 32 * 4];
    shared.set_theme(&light_palette());
    let mut validated = unsafe { validate_frame_packet(&raw const packet) }.expect("valid packet");
    shared
        .render_rgba8(&mut ctx, &mut validated, Some(&mut pixels))
        .expect("shared render after source drop ok");
    let px = sample_rgba(&pixels, 32, 16, 16);
    assert!(px[1] > 230 && px[0] < 20 && px[2] < 20, "px={px:?}");
}
