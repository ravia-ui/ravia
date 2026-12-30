//! Comprehensive Rust unit tests for `M14` Wave 7B (`A7b` / `M14a.2`):
//! full 14-op 2D `<Canvas>` CPU renderer, BiDi/RTL + `<RichText>` + `TextOverflow::Fade`,
//! sheared transforms, `InnerShadow` + tap-ripples + `FRAME_FLAG_HIGH_CONTRAST` backdrop,
//! deep/empty `ClipMaskPool`, post-shrink LRU image cache eviction, exhaustive bit-exact
//! `div255_u16` & `UNPREMUL_RECIP`, and Tier 2 conservative damage tracker `0`-delta equivalence.

use std::ptr;

use crate::abi::{
    ColorToken, Corners, Dimension, Edges, ElementNode, FramePacket, LayoutBox,
    RaviaCompressedTextureFormat, RaviaImageHandle, Style, ThemePalette, ELEMENT_KIND_CONTAINER,
    ELEMENT_KIND_IMAGE, ELEMENT_KIND_TEXT, LITERAL_PALETTE_SENTINEL, NONE_INDEX,
    STYLE_FLAG_TEXT_NO_WRAP,
};
use crate::abi_m13::{GpuFxDescriptor, InnerShadow, FX_KIND_LIQUID_GLASS, FX_LAYER_BACKDROP};
use crate::abi_m14::{
    RaviaSoftwareRendererOptions, CPU_PIXEL_FORMAT_BGRA8_PREMUL, CPU_PIXEL_FORMAT_RGBA8_PREMUL,
};
use crate::abi_m4b::RippleEffect;
use crate::abi_m5a::{
    NodeExt, RichTextSpan, ELEMENT_KIND_RICH_TEXT, NODE_EXT_FLAG_HAS_IMAGE_CROP,
    NODE_EXT_FLAG_TEXT_OVERFLOW_SHIFT, RICH_SPAN_FLAG_STRIKETHROUGH_SET,
    RICH_SPAN_FLAG_STRIKETHROUGH_VAL, RICH_SPAN_FLAG_UNDERLINE_SET, RICH_SPAN_FLAG_UNDERLINE_VAL,
    TEXT_OVERFLOW_FADE,
};
use crate::abi_m5a2::{GradientSpec, ImageCrop, GRADIENT_KIND_LINEAR};
use crate::abi_m5b1::{
    CanvasCommand, CanvasPoint, CANVAS_BLEND_MULTIPLY, CANVAS_BLEND_PLUS, CANVAS_BLEND_SCREEN,
    CANVAS_BLEND_SRC_OVER, CANVAS_FLAG_CLOSED_POLYLINE, CANVAS_FLAG_FILL_ACTIVE,
    CANVAS_FLAG_HAS_STROKE_HALO, CANVAS_FLAG_ROUND_CAPS_JOINS, CANVAS_FLAG_STROKE_ACTIVE,
    CANVAS_OP_DASHED_LINE, CANVAS_OP_DASHED_RECT, CANVAS_OP_IMAGE_RECT, CANVAS_OP_LINE,
    CANVAS_OP_OVAL, CANVAS_OP_PATH, CANVAS_OP_POLYLINE, CANVAS_OP_POP_CLIP,
    CANVAS_OP_POP_TRANSFORM, CANVAS_OP_PUSH_CLIP_RECT, CANVAS_OP_PUSH_CLIP_ROUNDED_RECT,
    CANVAS_OP_PUSH_TRANSFORM, CANVAS_OP_RECT, CANVAS_OP_TEXT, CANVAS_PATH_VERB_CLOSE,
    CANVAS_PATH_VERB_CUBIC_TO, CANVAS_PATH_VERB_LINE_TO, CANVAS_PATH_VERB_MOVE_TO,
    ELEMENT_KIND_CANVAS,
};
use crate::abi_m6c::{
    ExtraShadow, NodeEffectExt, FRAME_FLAG_HIGH_CONTRAST, NODE_EFFECT_FLAG_BACKDROP_ACTIVE,
};
use crate::abi_visual::{VisualEffect, STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT};
use crate::gpu::transform::Transform2D;
use crate::image_compressed::DecodedCompressedImage;
use crate::image_decode::RaviaDecodedImage;
use crate::layout::RaviaContext;
use crate::software::blit::{
    convert_premul_rgba_to_bgra, convert_premul_rgba_to_bgra_rect, div255_u16, unpremultiply_rgba8,
    unpremultiply_rgba8_rect,
};
use crate::software::clip_mask::{ClipMaskPool, MaskOutcome};
use crate::software::damage::DamageOutcome;
use crate::software::raster::{draw_box_fill_blended, draw_node_borders_blended};
use crate::software::text::{render_node_text, GlyphAtlasCpuCache};
use crate::software::RaviaSoftware;

const ZERO_EDGES: Edges = Edges {
    top: 0.0,
    right: 0.0,
    bottom: 0.0,
    left: 0.0,
};
const AUTO_DIM: Dimension = Dimension {
    unit: 0,
    value: 0.0,
};

const fn px(v: f32) -> Dimension {
    Dimension { unit: 1, value: v }
}

const fn rgba(hex: u32) -> ColorToken {
    ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: hex,
    }
}

const fn make_node(kind: u8, w: f32, h: f32) -> ElementNode {
    ElementNode {
        kind,
        interaction_flags: 0,
        event_slot_id: 0,
        first_child_index: NONE_INDEX,
        next_sibling_index: NONE_INDEX,
        child_count: 0,
        text_utf8_offset: 0,
        text_utf8_length: 0,
        component_id: 1,
        stable_key: 1,
        scroll_offset_x: 0.0,
        scroll_offset_y: 0.0,
        overlay_anchor_index: NONE_INDEX,
        style: Style {
            direction: 0,
            justify_content: 0,
            align_items: 0,
            flex_wrap: 0,
            position: 0,
            overflow: 0,
            font_weight: 400,
            width: px(w),
            height: px(h),
            min_width: AUTO_DIM,
            min_height: AUTO_DIM,
            max_width: AUTO_DIM,
            max_height: AUTO_DIM,
            padding: ZERO_EDGES,
            margin: ZERO_EDGES,
            inset: Edges {
                top: f32::NAN,
                right: f32::NAN,
                bottom: f32::NAN,
                left: f32::NAN,
            },
            flex_grow: 0.0,
            flex_shrink: 0.0,
            flex_basis: AUTO_DIM,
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
            background: rgba(0),
            border_color: rgba(0),
            text_color: rgba(0xFFFF_FFFF),
            shadow_offset_x: 0.0,
            shadow_offset_y: 0.0,
            shadow_blur: 0.0,
            shadow_spread: 0.0,
            shadow_color: rgba(0),
            overflow_y: 0,
            overlay_placement: 0,
            overlay_offset_px: 0,
        },
    }
}

const fn build_packet(
    w: u32,
    h: u32,
    nodes: &[ElementNode],
    utf8: &[u8],
    boxes: &mut [LayoutBox],
) -> FramePacket {
    let mut pkt = FramePacket::empty();
    pkt.logical_width = w as f32;
    pkt.logical_height = h as f32;
    pkt.dpi_scale = 1.0;
    pkt.root_node_index = if nodes.is_empty() { NONE_INDEX } else { 0 };
    pkt.node_count = nodes.len() as u32;
    pkt.nodes = nodes.as_ptr();
    pkt.utf8_bytes = if utf8.is_empty() {
        ptr::null()
    } else {
        utf8.as_ptr()
    };
    pkt.utf8_byte_count = utf8.len() as u32;
    pkt.layout_boxes_out = boxes.as_mut_ptr();
    pkt
}

const fn verb_pt(tag: u32) -> CanvasPoint {
    CanvasPoint {
        x: tag as f32,
        y: 0.0,
    }
}

fn render_straight(
    sw: &mut RaviaSoftware,
    ctx: &mut RaviaContext,
    packet: &mut FramePacket,
) -> Vec<u8> {
    let mut validated =
        unsafe { crate::abi::validate_frame_packet(ptr::from_ref::<FramePacket>(packet)) }
            .expect("packet valid");
    let palette = ThemePalette::default();
    let _stats = sw
        .render_frame(ctx.prepare_render(&mut validated).expect("prepare_render").into_software(), Some(&palette))
        .expect("render ok");
    let mut out = vec![0_u8; (sw.width() * sw.height() * 4) as usize];
    sw.copy_rgba8(Some(&mut out)).expect("copy ok");
    out
}

fn max_channel_delta(a: &[u8], b: &[u8]) -> u8 {
    assert_eq!(a.len(), b.len());
    a.iter()
        .zip(b.iter())
        .map(|(&x, &y)| x.abs_diff(y))
        .max()
        .unwrap_or(0)
}

fn pixel_at(rgba_buf: &[u8], width: u32, x: u32, y: u32) -> [u8; 4] {
    let off = ((y * width + x) * 4) as usize;
    [
        rgba_buf[off],
        rgba_buf[off + 1],
        rgba_buf[off + 2],
        rgba_buf[off + 3],
    ]
}

#[test]
fn w7b_div255_and_unpremul_recip_bit_exact_exhaustive() {
    for x in 0..=u16::MAX {
        let got = div255_u16(x);
        if x <= 255 * 255 {
            // Exact half-up nearest integer rounding: `round(x / 255.0) == (x + 127) / 255`.
            let expected = ((u32::from(x) + 127) / 255) as u8;
            assert_eq!(got, expected, "div255_u16 mismatch at x={x}");
        }
    }

    let mut src = Vec::with_capacity(32_896 * 4);
    for a in 0..=255_u8 {
        for c in 0..=a {
            src.extend_from_slice(&[c, c, c, a]);
        }
    }
    let mut dst = vec![0_u8; src.len()];
    unpremultiply_rgba8(&src, &mut dst);
    for (s, d) in src.chunks_exact(4).zip(dst.chunks_exact(4)) {
        let a = u32::from(s[3]);
        if let Some(q) = (u32::from(s[0]) * 255 + (a >> 1)).checked_div(a) {
            let expected = q.min(255) as u8;
            assert_eq!(d[0], expected, "unpremul mismatch for a={a}, c={}", s[0]);
            assert_eq!(d[3], s[3]);
        } else {
            assert_eq!(d, [0, 0, 0, 0]);
        }
    }

    let w = 16_u32;
    let h = 12_u32;
    let mut premul = vec![0_u8; (w * h * 4) as usize];
    for (i, pixel) in premul.chunks_exact_mut(4).enumerate() {
        let a = ((i * 19) % 256) as u8;
        pixel[0] = ((i * 7) % (usize::from(a) + 1)) as u8;
        pixel[1] = ((i * 13) % (usize::from(a) + 1)) as u8;
        pixel[2] = ((i * 29) % (usize::from(a) + 1)) as u8;
        pixel[3] = a;
    }
    let mut full_bgra = vec![0_u8; premul.len()];
    let mut rect_bgra = vec![0_u8; premul.len()];
    convert_premul_rgba_to_bgra(&premul, &mut full_bgra);
    convert_premul_rgba_to_bgra_rect(&premul, &mut rect_bgra, w, [3, 2, 13, 10]);
    let mut full_str = vec![0_u8; premul.len()];
    let mut rect_str = vec![0_u8; premul.len()];
    unpremultiply_rgba8(&premul, &mut full_str);
    unpremultiply_rgba8_rect(&premul, &mut rect_str, w, [3, 2, 13, 10]);
    for y in 2..10 {
        for x in 3..13 {
            assert_eq!(pixel_at(&rect_bgra, w, x, y), pixel_at(&full_bgra, w, x, y));
            assert_eq!(pixel_at(&rect_str, w, x, y), pixel_at(&full_str, w, x, y));
        }
    }
}

#[test]
fn w7b_clip_mask_pool_deep_nesting_and_empty_clip_no_stale_reads() {
    let mut pool = ClipMaskPool::new();
    pool.begin_frame();
    assert_eq!(pool.current_depth(), 0);
    assert!(!pool.is_empty());

    for i in 0..6 {
        let inset = (i as f32) * 4.0;
        let ok = pool.push_rounded_clip(
            [inset, inset, 120.0 - inset * 2.0, 120.0 - inset * 2.0],
            [8.0; 4],
            Transform2D::IDENTITY,
            [0.0, 0.0, 120.0, 120.0],
            120,
            120,
        );
        assert!(ok, "nested clip {i} should stay non-empty");
    }
    assert_eq!(pool.current_depth(), 6);
    assert!(pool.active_mask().is_some());

    let disjoint = pool.push_rounded_clip(
        [200.0, 200.0, 40.0, 40.0],
        [6.0; 4],
        Transform2D::IDENTITY,
        [0.0, 0.0, 120.0, 120.0],
        120,
        120,
    );
    assert!(!disjoint);
    assert_eq!(pool.current_depth(), 7);
    assert!(pool.is_empty());
    assert!(pool.active_mask().is_none());
    assert!(matches!(
        pool.effective_mask_for([0.0, 0.0, 120.0, 120.0], [0.0, 0.0, 120.0, 120.0], 120, 120),
        MaskOutcome::Empty
    ));

    pool.pop_to_depth(2);
    assert_eq!(pool.current_depth(), 2);
    assert!(!pool.is_empty());
    assert!(pool.active_mask().is_some());

    pool.pop_to_depth(0);
    assert_eq!(pool.current_depth(), 0);
    assert!(pool.active_mask().is_none());
}

#[test]
#[allow(clippy::too_many_lines)]
fn w7b_canvas_all_14_ops_inset_oval_and_dual_path_opacity() {
    let w = 240_u32;
    let h = 160_u32;
    let mut ctx = RaviaContext::new();
    let opts = RaviaSoftwareRendererOptions {
        width: w,
        height: h,
        preferred_format: CPU_PIXEL_FORMAT_RGBA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 4 * 1024 * 1024,
    };
    let mut sw = RaviaSoftware::create(&opts).expect("sw create");

    let img_handle = ctx.image_store_mut().stage_standalone(RaviaDecodedImage {
        natural_width: 8,
        natural_height: 8,
        decoded_width: 8,
        decoded_height: 8,
        rgba8: [0x20, 0xD0, 0x40, 0xFF].repeat(64),
    });
    let bc7_handle = ctx
        .image_store_mut()
        .stage_compressed(DecodedCompressedImage {
            natural_width: 16,
            natural_height: 16,
            physical_width: 16,
            physical_height: 16,
            format: RaviaCompressedTextureFormat::Bc7,
            block_bytes: vec![0_u8; 256],
        });

    let mut nodes = vec![make_node(ELEMENT_KIND_CANVAS, w as f32, h as f32)];
    nodes[0].style.overflow = 1;
    nodes[0].style.overflow_y = 1;
    nodes[0].style.background = rgba(0x1018_28FF);

    let utf8 = b"CanvasCPU".to_vec();
    let gradients = [GradientSpec {
        stop0: rgba(0x2563_EBFF),
        stop1: rgba(0x9333_EAFF),
        stop2: rgba(0),
        param0: std::f32::consts::FRAC_PI_2,
        param1: 0.0,
        param2: 0.0,
        param3: 0.0,
        kind: GRADIENT_KIND_LINEAR,
        stop_count: 2,
        stop0_pos_u16: 0,
        stop1_pos_u16: 65535,
        stop2_pos_u16: 65535,
    }];

    let mut points = vec![
        CanvasPoint { x: 10.0, y: 120.0 },
        CanvasPoint { x: 40.0, y: 100.0 },
        CanvasPoint { x: 70.0, y: 125.0 },
    ];
    let path_start = points.len() as u32;
    points.extend_from_slice(&[
        verb_pt(CANVAS_PATH_VERB_MOVE_TO),
        CanvasPoint { x: 150.0, y: 20.0 },
        verb_pt(CANVAS_PATH_VERB_CUBIC_TO),
        CanvasPoint { x: 185.0, y: 5.0 },
        CanvasPoint { x: 205.0, y: 45.0 },
        CanvasPoint { x: 225.0, y: 35.0 },
        verb_pt(CANVAS_PATH_VERB_LINE_TO),
        CanvasPoint { x: 225.0, y: 75.0 },
        verb_pt(CANVAS_PATH_VERB_LINE_TO),
        CanvasPoint { x: 150.0, y: 75.0 },
        verb_pt(CANVAS_PATH_VERB_CLOSE),
    ]);
    let path_count = (points.len() as u32) - path_start;

    let cmds = vec![
        CanvasCommand {
            op: CANVAS_OP_PUSH_CLIP_RECT,
            params: [2.0, 2.0, 236.0, 156.0, 0.0, 0.0, 0.0, 0.0, 0.0],
            ..CanvasCommand::default()
        },
        CanvasCommand {
            op: CANVAS_OP_PUSH_CLIP_ROUNDED_RECT,
            params: [4.0, 4.0, 232.0, 152.0, 8.0, 8.0, 8.0, 8.0, 0.0],
            ..CanvasCommand::default()
        },
        CanvasCommand {
            op: CANVAS_OP_RECT,
            flags: CANVAS_FLAG_FILL_ACTIVE | CANVAS_FLAG_STROKE_ACTIVE,
            aux: 1 | (u16::from(CANVAS_BLEND_SRC_OVER) << 10),
            color: rgba(0x2563_EBFF),
            stroke_color: rgba(0xFFFF_FFFF),
            u0: 0,
            u1: 0,
            params: [10.0, 10.0, 50.0, 30.0, 6.0, 6.0, 6.0, 6.0, 2.0],
        },
        // OVAL with inset stroke: stroke must remain strictly inside [70..130, 10..70].
        CanvasCommand {
            op: CANVAS_OP_OVAL,
            flags: CANVAS_FLAG_FILL_ACTIVE | CANVAS_FLAG_STROKE_ACTIVE,
            aux: u16::from(CANVAS_BLEND_SRC_OVER) << 10,
            color: rgba(0xEF44_44FF),
            stroke_color: rgba(0xFFFF_00FF),
            u0: 0,
            u1: 0,
            params: [70.0, 10.0, 60.0, 60.0, 8.0, 0.0, 0.0, 0.0, 0.0],
        },
        CanvasCommand {
            op: CANVAS_OP_LINE,
            flags: CANVAS_FLAG_ROUND_CAPS_JOINS,
            aux: 0,
            color: rgba(0x38BD_F8FF),
            stroke_color: rgba(0),
            u0: 0,
            u1: 0,
            params: [10.0, 52.0, 60.0, 52.0, 3.0, 0.0, 0.0, 0.0, 0.0],
        },
        CanvasCommand {
            op: CANVAS_OP_DASHED_LINE,
            flags: CANVAS_FLAG_HAS_STROKE_HALO | CANVAS_FLAG_ROUND_CAPS_JOINS,
            aux: 0,
            color: rgba(0x22C5_5EFF),
            stroke_color: rgba(0x0000_00CC),
            u0: 0,
            u1: 0,
            params: [10.0, 66.0, 60.0, 66.0, 3.0, 8.0, 4.0, 0.0, 1.5],
        },
        CanvasCommand {
            op: CANVAS_OP_DASHED_RECT,
            flags: CANVAS_FLAG_HAS_STROKE_HALO,
            aux: 0,
            color: rgba(0xFACC_15FF),
            stroke_color: rgba(0x0000_00AA),
            u0: 0,
            u1: 0,
            params: [10.0, 78.0, 54.0, 22.0, 4.0, 2.0, 6.0, 3.0, 0.0],
        },
        CanvasCommand {
            op: CANVAS_OP_POLYLINE,
            flags: CANVAS_FLAG_CLOSED_POLYLINE | CANVAS_FLAG_ROUND_CAPS_JOINS,
            aux: 0,
            color: rgba(0xF472_B6FF),
            stroke_color: rgba(0),
            u0: 0,
            u1: 3,
            params: [2.5, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0],
        },
        // Dual fill + stroke path with opacity = 0.5 & Screen blend mode (exercises tight scratch).
        CanvasCommand {
            op: CANVAS_OP_PATH,
            flags: CANVAS_FLAG_FILL_ACTIVE | CANVAS_FLAG_STROKE_ACTIVE,
            aux: (1 << 12) | (u16::from(CANVAS_BLEND_SCREEN) << 10),
            color: rgba(0x22D3_EEFF),
            stroke_color: rgba(0xFFFF_FFFF),
            u0: path_start,
            u1: path_count,
            params: [4.0, 4.0, 0.0, 0.0, 0.0, 0.5, 0.0, 0.0, 0.0],
        },
        CanvasCommand {
            op: CANVAS_OP_IMAGE_RECT,
            flags: CANVAS_BLEND_MULTIPLY << 1,
            aux: 0,
            color: rgba(0),
            stroke_color: rgba(0),
            u0: img_handle.id,
            u1: img_handle.generation,
            params: [84.0, 88.0, 28.0, 28.0, 0.0, 0.0, 1.0, 1.0, 4.0],
        },
        CanvasCommand {
            op: CANVAS_OP_IMAGE_RECT,
            flags: CANVAS_BLEND_SRC_OVER << 1,
            aux: 0,
            color: rgba(0),
            stroke_color: rgba(0),
            u0: bc7_handle.id,
            u1: bc7_handle.generation,
            params: [118.0, 88.0, 28.0, 28.0, 0.0, 0.0, 1.0, 1.0, 4.0],
        },
        CanvasCommand {
            op: CANVAS_OP_PUSH_TRANSFORM,
            params: [1.0, 0.05, 0.0, 1.0, 154.0, 92.0, 0.0, 0.0, 0.0],
            ..CanvasCommand::default()
        },
        CanvasCommand {
            op: CANVAS_OP_TEXT,
            flags: CANVAS_BLEND_PLUS << 1,
            aux: 3 << 8, // font_weight = 400
            color: rgba(0xF8FA_FCFF),
            stroke_color: rgba(0),
            u0: 0,
            u1: utf8.len() as u32,
            params: [0.0, 0.0, 80.0, 14.0, 0.0, 0.0, 1.0, 0.0, 0.0],
        },
        CanvasCommand {
            op: CANVAS_OP_POP_TRANSFORM,
            ..CanvasCommand::default()
        },
        CanvasCommand {
            op: CANVAS_OP_POP_CLIP,
            ..CanvasCommand::default()
        },
        CanvasCommand {
            op: CANVAS_OP_POP_CLIP,
            ..CanvasCommand::default()
        },
    ];

    let node_exts = [NodeExt {
        canvas_cmd_start: 0,
        canvas_cmd_count: cmds.len() as u32,
        ..NodeExt::default()
    }];
    let node_ext_indices = [1_u16];

    let mut boxes = vec![LayoutBox::default(); nodes.len()];
    let mut pkt = build_packet(w, h, &nodes, &utf8, &mut boxes);
    pkt.node_exts = node_exts.as_ptr();
    pkt.node_ext_count = node_exts.len() as u32;
    pkt.node_ext_indices = node_ext_indices.as_ptr();
    pkt.gradients = gradients.as_ptr();
    pkt.gradient_count = gradients.len() as u32;
    pkt.canvas_commands = cmds.as_ptr();
    pkt.canvas_command_count = cmds.len() as u32;
    pkt.canvas_points = points.as_ptr();
    pkt.canvas_point_count = points.len() as u32;

    let rgba_out = render_straight(&mut sw, &mut ctx, &mut pkt);

    let center = pixel_at(&rgba_out, w, 100, 40);
    assert!(
        center[0] > 200 && center[1] < 90,
        "oval fill expected red, got {center:?}"
    );
    let inset_ring = pixel_at(&rgba_out, w, 74, 40);
    assert!(
        inset_ring[0] > 200 && inset_ring[1] > 200,
        "oval inset stroke expected yellow, got {inset_ring:?}"
    );
    let outside = pixel_at(&rgba_out, w, 68, 40);
    assert!(
        outside[0] < 30 && outside[1] < 40,
        "oval stroke leaked outside bounds: {outside:?}"
    );
    let path_px = pixel_at(&rgba_out, w, 185, 50);
    assert!(
        path_px[1] > 80 && path_px[2] > 100,
        "dual path interior expected bright cyan tint, got {path_px:?}"
    );

    // BC7 compressed substitute card in `[118..146, 88..116]` must paint visibly and NEVER fail.
    let mut bc7_non_bg = 0_u32;
    for y in 90..114 {
        for x in 120..144 {
            let p = pixel_at(&rgba_out, w, x, y);
            if p[0] > 40 || p[1] > 50 || p[2] > 70 {
                bc7_non_bg += 1;
            }
        }
    }
    assert!(
        bc7_non_bg > 100,
        "BC7 CANVAS_OP_IMAGE_RECT substitute card expected > 100 non-bg pixels, got {bc7_non_bg}"
    );
    let mut failed = [RaviaImageHandle::NONE; 4];
    assert_eq!(ctx.image_store_mut().drain_failed(&mut failed), 0);

    // Transformed `CANVAS_OP_TEXT` in `[154..234, 90..120]` must render visible bright glyphs.
    let mut text_non_bg = 0_u32;
    for y in 90..120 {
        for x in 154..234 {
            let p = pixel_at(&rgba_out, w, x, y);
            if p[0] > 100 && p[1] > 100 && p[2] > 100 {
                text_non_bg += 1;
            }
        }
    }
    assert!(
        text_non_bg > 20,
        "transformed CANVAS_OP_TEXT expected > 20 bright glyph pixels, got {text_non_bg}"
    );
}

#[test]
#[allow(clippy::too_many_lines)]
fn w7b_sheared_transforms_inner_shadow_ripples_and_high_contrast_backdrop() {
    let w = 160_u32;
    let h = 120_u32;
    let mut ctx = RaviaContext::new();
    let opts = RaviaSoftwareRendererOptions {
        width: w,
        height: h,
        preferred_format: CPU_PIXEL_FORMAT_RGBA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 4 * 1024 * 1024,
    };
    let mut sw = RaviaSoftware::create(&opts).expect("sw create");

    let mut root = make_node(ELEMENT_KIND_CONTAINER, w as f32, h as f32);
    root.first_child_index = 1;
    root.child_count = 2;
    root.style.background = rgba(0x1010_18FF);

    let mut card = make_node(ELEMENT_KIND_CONTAINER, 70.0, 50.0);
    card.next_sibling_index = 2;
    card.style.background = rgba(0);
    card.style.border_radius = Corners {
        top_left: 8.0,
        top_right: 8.0,
        bottom_right: 8.0,
        bottom_left: 8.0,
    };
    card.style.flags |= 1_u32 << STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT;

    let mut img_node = make_node(ELEMENT_KIND_IMAGE, 48.0, 48.0);
    let img_h = ctx.image_store_mut().stage_standalone(RaviaDecodedImage {
        natural_width: 8,
        natural_height: 8,
        decoded_width: 8,
        decoded_height: 8,
        rgba8: [0xFF, 0x80, 0x00, 0xFF].repeat(64),
    });
    img_node.text_utf8_offset = img_h.id;
    img_node.text_utf8_length = img_h.generation;
    img_node.style.flags |= 2_u32 << STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT;

    let nodes = [root, card, img_node];
    let visual_effects = [
        VisualEffect {
            opacity: 1.0,
            translate_x: 12.0,
            translate_y: 12.0,
            scale_x: 1.15,
            scale_y: 0.9,
            rotation_radians: 0.12,
            origin_x: 0.5,
            origin_y: 0.5,
        },
        VisualEffect {
            opacity: 0.85,
            translate_x: 10.0,
            translate_y: 10.0,
            scale_x: -1.0,
            scale_y: 1.0,
            rotation_radians: 0.15,
            origin_x: 0.5,
            origin_y: 0.5,
        },
    ];
    let inner_shadows = [InnerShadow {
        offset_x: 0.0,
        offset_y: 3.0,
        blur_px: 4.0,
        spread_px: 1.0,
        color: rgba(0x0000_00AA),
    }];
    let fx_descs = [GpuFxDescriptor {
        kind: FX_KIND_LIQUID_GLASS,
        layer_mode: FX_LAYER_BACKDROP,
        flags: 0,
        intensity: 1.0,
        color0: rgba(0x3050_8080),
        color1: rgba(0),
        color2: rgba(0),
        color3: rgba(0),
        param0: 0.0,
        param1: 0.0,
        param2: 0.0,
        param3: 0.0,
        time_seconds: 0.0,
        seed: 0.0,
    }];
    let node_effects = [NodeEffectExt {
        flags: NODE_EFFECT_FLAG_BACKDROP_ACTIVE,
        backdrop_blur_px: 12.0,
        backdrop_saturation: 1.2,
        backdrop_fallback_color: rgba(0x3050_8080),
        inner_shadow_start: 0,
        inner_shadow_count: 1,
        fx_descriptor_start: 0,
        fx_descriptor_count: 1,
        ..NodeEffectExt::default()
    }];
    let node_effect_indices = [0_u16, 1, 0];
    let ripples = [RippleEffect {
        target_node_index: 1,
        origin_u: 0.5,
        origin_v: 0.5,
        radius_pt: 24.0,
        softness_pt: 4.0,
        alpha: 0.5,
        color: rgba(0xFFFF_FFFF),
    }];

    let mut boxes = vec![LayoutBox::default(); nodes.len()];
    let mut pkt = build_packet(w, h, &nodes, &[], &mut boxes);
    pkt.visual_effects = visual_effects.as_ptr();
    pkt.visual_effect_count = visual_effects.len() as u32;
    pkt.node_effects = node_effects.as_ptr();
    pkt.node_effect_count = node_effects.len() as u32;
    pkt.node_effect_indices = node_effect_indices.as_ptr();
    pkt.inner_shadows = inner_shadows.as_ptr();
    pkt.inner_shadow_count = inner_shadows.len() as u32;
    pkt.fx_descriptors = fx_descs.as_ptr();
    pkt.fx_descriptor_count = fx_descs.len() as u32;
    pkt.ripples = ripples.as_ptr();
    pkt.ripple_count = ripples.len() as u32;

    let normal_px = render_straight(&mut sw, &mut ctx, &mut pkt);
    pkt.frame_flags = FRAME_FLAG_HIGH_CONTRAST;
    let hc_px = render_straight(&mut sw, &mut ctx, &mut pkt);
    assert!(
        max_channel_delta(&normal_px, &hc_px) > 10,
        "FRAME_FLAG_HIGH_CONTRAST should change degraded backdrop card output"
    );
}

#[test]
fn w7b_post_shrink_image_cache_evicts_without_new_uploads() {
    let w = 64_u32;
    let h = 64_u32;
    let mut ctx = RaviaContext::new();
    let opts = RaviaSoftwareRendererOptions {
        width: w,
        height: h,
        preferred_format: CPU_PIXEL_FORMAT_RGBA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 4 * 1024 * 1024,
    };
    let mut sw = RaviaSoftware::create(&opts).expect("sw create");

    // Two 512x512 RGBA8 images (1 MiB each = 2 MiB total; `MIN_CPU_IMAGE_CACHE_BYTES = 1 MiB`).
    let h1 = ctx.image_store_mut().stage_standalone(RaviaDecodedImage {
        natural_width: 512,
        natural_height: 512,
        decoded_width: 512,
        decoded_height: 512,
        rgba8: vec![0xAA; 512 * 512 * 4],
    });
    let h2 = ctx.image_store_mut().stage_standalone(RaviaDecodedImage {
        natural_width: 512,
        natural_height: 512,
        decoded_width: 512,
        decoded_height: 512,
        rgba8: vec![0x55; 512 * 512 * 4],
    });

    let mut root = make_node(ELEMENT_KIND_CONTAINER, 64.0, 64.0);
    root.first_child_index = 1;
    root.child_count = 2;
    let mut n1 = make_node(ELEMENT_KIND_IMAGE, 32.0, 32.0);
    n1.text_utf8_offset = h1.id;
    n1.text_utf8_length = h1.generation;
    n1.next_sibling_index = 2;
    let mut n2 = make_node(ELEMENT_KIND_IMAGE, 32.0, 32.0);
    n2.text_utf8_offset = h2.id;
    n2.text_utf8_length = h2.generation;

    let nodes = [root, n1, n2];
    let mut boxes = vec![LayoutBox::default(); 3];
    let mut pkt = build_packet(w, h, &nodes, &[], &mut boxes);
    let _ = render_straight(&mut sw, &mut ctx, &mut pkt);
    assert!(sw.image_cache_stats().resident_bytes >= 2 * 1024 * 1024);

    // Shrink budget to 1 MiB and render a container-only frame (0 new uploads, both images unpinned).
    sw.set_image_cache_budget(1024 * 1024);
    let empty_nodes = [make_node(ELEMENT_KIND_CONTAINER, 64.0, 64.0)];
    let mut empty_boxes = vec![LayoutBox::default(); 1];
    let mut pkt2 = build_packet(w, h, &empty_nodes, &[], &mut empty_boxes);
    let _ = render_straight(&mut sw, &mut ctx, &mut pkt2);

    let stats = sw.image_cache_stats();
    assert!(
        stats.resident_bytes <= 1024 * 1024,
        "post-shrink resident_bytes={} must be <= budget 1048576",
        stats.resident_bytes
    );
    assert!(
        stats.standalone_image_count <= 1,
        "expected at least one standalone image evicted, got {}",
        stats.standalone_image_count
    );
}

#[test]
#[allow(clippy::too_many_lines)]
fn w7b_damage_tracker_bit_exact_zero_delta_across_mutations_and_dual_context() {
    let w = 320_u32;
    let h = 240_u32;
    let mut ctx1 = RaviaContext::new();
    let mut ctx1_full = RaviaContext::new();
    let mut ctx2 = RaviaContext::new();
    let mut ctx2_full = RaviaContext::new();

    let opts = RaviaSoftwareRendererOptions {
        width: w,
        height: h,
        preferred_format: CPU_PIXEL_FORMAT_BGRA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 4 * 1024 * 1024,
    };
    let mut sw_inc = RaviaSoftware::create(&opts).expect("sw inc");
    let mut sw_full = RaviaSoftware::create(&opts).expect("sw full");

    let img_bytes: Vec<u8> = (0..16 * 16)
        .flat_map(|i| [(i % 255) as u8, 128, 220, 255])
        .collect();
    let img_h = ctx1.image_store_mut().stage_standalone(RaviaDecodedImage {
        natural_width: 16,
        natural_height: 16,
        decoded_width: 16,
        decoded_height: 16,
        rgba8: img_bytes.clone(),
    });
    let img_h_full = ctx1_full
        .image_store_mut()
        .stage_standalone(RaviaDecodedImage {
            natural_width: 16,
            natural_height: 16,
            decoded_width: 16,
            decoded_height: 16,
            rgba8: img_bytes,
        });
    assert_eq!(img_h, img_h_full);

    let render_and_compare = |sw_inc: &mut RaviaSoftware,
                              sw_full: &mut RaviaSoftware,
                              ctx_inc: &mut RaviaContext,
                              ctx_full: &mut RaviaContext,
                              pkt: &mut FramePacket,
                              label: &str| {
        let inc = render_straight(sw_inc, ctx_inc, pkt);
        sw_full.invalidate_damage();
        let full = render_straight(sw_full, ctx_full, pkt);
        let delta = max_channel_delta(&inc, &full);
        if delta != 0 {
            let mut first = None;
            let mut count = 0_usize;
            for y in 0..h {
                for x in 0..w {
                    let i = ((y * w + x) * 4) as usize;
                    if inc[i..i + 4] != full[i..i + 4] {
                        count += 1;
                        if first.is_none() {
                            first = Some((x, y, &inc[i..i + 4], &full[i..i + 4]));
                        }
                    }
                }
            }
            panic!(
                "damage mismatch ({label}, outcome={:?}): max_channel_delta={delta}, diff_px={count}, first={first:?}",
                sw_inc.last_damage_outcome()
            );
        }
    };

    // Steps mutate ONE side-table at a time so each step explicitly exercises `DamageOutcome::Partial`:
    // 0: baseline (Full), 1: RichTextSpan only (Partial), 2: ExtraShadow only (Partial),
    // 3: ImageCrop only (Partial), 4: identical frame (Unchanged).
    let utf8 = b"AlphaBeta".to_vec();
    for step in 0..5_u32 {
        let mut root = make_node(ELEMENT_KIND_CONTAINER, w as f32, h as f32);
        root.first_child_index = 1;
        root.child_count = 3;
        root.style.direction = 1;
        root.style.background = rgba(0x1E29_3BFF);

        let mut txt = make_node(ELEMENT_KIND_RICH_TEXT, 140.0, 28.0);
        txt.next_sibling_index = 2;
        txt.text_utf8_offset = 0;
        txt.text_utf8_length = utf8.len() as u32;
        txt.style.overflow = 1;
        txt.style.overflow_y = 2; // explicit Clip (`1` is Visible in `effective_overflow_y`)
        txt.style.text_color = rgba(0xF8FA_FCFF);

        let mut card = make_node(ELEMENT_KIND_CONTAINER, 72.0, 32.0);
        card.next_sibling_index = 3;
        card.style.background = rgba(0x2563_EBFF);
        card.style.border_radius = Corners {
            top_left: 6.0,
            top_right: 6.0,
            bottom_right: 6.0,
            bottom_left: 6.0,
        };

        let mut img = make_node(ELEMENT_KIND_IMAGE, 40.0, 40.0);
        img.text_utf8_offset = img_h.id;
        img.text_utf8_length = img_h.generation;

        let nodes = [root, txt, card, img];
        let crops = [ImageCrop {
            focal_x: if step >= 3 { 0.75 } else { 0.25 },
            focal_y: 0.5,
            zoom: if step >= 3 { 1.6 } else { 1.1 },
            flags: 0,
            src_x: 0.0,
            src_y: 0.0,
            src_w: 1.0,
            src_h: 1.0,
        }];
        let extra_shadows = [ExtraShadow {
            offset_x: if step >= 2 { 6.0 } else { 2.0 },
            offset_y: 3.0,
            blur_px: 4.0,
            spread_px: 0.0,
            color: rgba(0x0000_0088),
        }];
        let node_effects = [NodeEffectExt {
            extra_shadow_start: 0,
            extra_shadow_count: 1,
            ..NodeEffectExt::default()
        }];
        let node_effect_indices = [0_u16, 0, 1, 0];
        let spans = [RichTextSpan {
            byte_start: 0,
            byte_length: utf8.len() as u32,
            color: if step >= 1 {
                rgba(0x38BD_F8FF)
            } else {
                rgba(0xF8FA_FCFF)
            },
            font_size: 14.0,
            font_weight: 600,
            font_family_id: 0,
            flags: if step >= 1 {
                RICH_SPAN_FLAG_UNDERLINE_SET | RICH_SPAN_FLAG_UNDERLINE_VAL
            } else {
                RICH_SPAN_FLAG_STRIKETHROUGH_SET | RICH_SPAN_FLAG_STRIKETHROUGH_VAL
            },
            letter_spacing_px: 0.0,
            link_id: 0,
        }];
        let node_exts = [
            NodeExt {
                flags: u16::from(TEXT_OVERFLOW_FADE) << NODE_EXT_FLAG_TEXT_OVERFLOW_SHIFT,
                rich_span_start: 0,
                rich_span_count: 1,
                ..NodeExt::default()
            },
            NodeExt {
                flags: NODE_EXT_FLAG_HAS_IMAGE_CROP,
                visual_ext_index: 1,
                ..NodeExt::default()
            },
        ];
        let node_ext_indices = [0_u16, 1, 0, 2];

        let mut boxes = vec![LayoutBox::default(); nodes.len()];
        let mut pkt = build_packet(w, h, &nodes, &utf8, &mut boxes);
        pkt.node_exts = node_exts.as_ptr();
        pkt.node_ext_count = node_exts.len() as u32;
        pkt.node_ext_indices = node_ext_indices.as_ptr();
        pkt.rich_text_spans = spans.as_ptr();
        pkt.rich_text_span_count = spans.len() as u32;
        pkt.image_crops = crops.as_ptr();
        pkt.image_crop_count = crops.len() as u32;
        pkt.node_effects = node_effects.as_ptr();
        pkt.node_effect_count = node_effects.len() as u32;
        pkt.node_effect_indices = node_effect_indices.as_ptr();
        pkt.extra_shadows = extra_shadows.as_ptr();
        pkt.extra_shadow_count = extra_shadows.len() as u32;

        render_and_compare(
            &mut sw_inc,
            &mut sw_full,
            &mut ctx1,
            &mut ctx1_full,
            &mut pkt,
            &format!("side_table_step_{step}"),
        );
        match step {
            0 => assert_eq!(sw_inc.last_damage_outcome(), DamageOutcome::Full),
            1..=3 => assert!(
                matches!(sw_inc.last_damage_outcome(), DamageOutcome::Partial(_)),
                "step {step} expected Partial damage, got {:?}",
                sw_inc.last_damage_outcome()
            ),
            4 => assert_eq!(sw_inc.last_damage_outcome(), DamageOutcome::Unchanged),
            _ => unreachable!(),
        }
    }

    // Dual-context switch to `ctx2` with different background must invalidate cleanly.
    let mut alt_root = make_node(ELEMENT_KIND_CONTAINER, w as f32, h as f32);
    alt_root.style.background = rgba(0x064E_3BFF);
    let alt_nodes = [alt_root];
    let mut alt_boxes = vec![LayoutBox::default(); 1];
    let mut alt_pkt = build_packet(w, h, &alt_nodes, &[], &mut alt_boxes);
    render_and_compare(
        &mut sw_inc,
        &mut sw_full,
        &mut ctx2,
        &mut ctx2_full,
        &mut alt_pkt,
        "ctx2_switch",
    );
    assert_eq!(sw_inc.last_damage_outcome(), DamageOutcome::Full);
}

#[test]
fn w7b_damage_tracks_overflow_y_toggle_bit_exact() {
    let w = 240_u32;
    let h = 160_u32;
    let mut ctx_inc = RaviaContext::new();
    let mut ctx_full = RaviaContext::new();
    let opts = RaviaSoftwareRendererOptions {
        width: w,
        height: h,
        preferred_format: CPU_PIXEL_FORMAT_RGBA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 2 * 1024 * 1024,
    };
    let mut sw_inc = RaviaSoftware::create(&opts).expect("sw inc");
    let mut sw_full = RaviaSoftware::create(&opts).expect("sw full");

    for overflow_y in [0_u8, 1_u8, 0_u8] {
        let mut root = make_node(ELEMENT_KIND_CONTAINER, w as f32, h as f32);
        root.first_child_index = 1;
        root.child_count = 1;
        root.style.background = rgba(0x1118_27FF);

        let mut clip_box = make_node(ELEMENT_KIND_CONTAINER, 48.0, 48.0);
        clip_box.first_child_index = 2;
        clip_box.child_count = 1;
        clip_box.style.overflow = 1;
        clip_box.style.overflow_y = overflow_y;
        clip_box.style.border_radius = Corners {
            top_left: 20.0,
            top_right: 20.0,
            bottom_right: 20.0,
            bottom_left: 20.0,
        };
        clip_box.style.background = rgba(0x1E29_3BFF);

        let mut child = make_node(ELEMENT_KIND_CONTAINER, 48.0, 48.0);
        child.style.background = rgba(0xFACC_15FF);

        let nodes = [root, clip_box, child];
        let mut boxes = vec![LayoutBox::default(); nodes.len()];
        let mut pkt = build_packet(w, h, &nodes, &[], &mut boxes);
        let inc = render_straight(&mut sw_inc, &mut ctx_inc, &mut pkt);
        sw_full.invalidate_damage();
        let full = render_straight(&mut sw_full, &mut ctx_full, &mut pkt);
        assert_eq!(
            max_channel_delta(&inc, &full),
            0,
            "overflow_y={overflow_y} toggle must match full redraw bit-for-bit"
        );
    }
}

#[test]
fn w7b_unclipped_nowrap_text_overhang_damage_bit_exact() {
    let w = 240_u32;
    let h = 120_u32;
    let mut ctx_inc = RaviaContext::new();
    let mut ctx_full = RaviaContext::new();
    let opts = RaviaSoftwareRendererOptions {
        width: w,
        height: h,
        preferred_format: CPU_PIXEL_FORMAT_RGBA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 2 * 1024 * 1024,
    };
    let mut sw_inc = RaviaSoftware::create(&opts).expect("sw inc");
    let mut sw_full = RaviaSoftware::create(&opts).expect("sw full");

    // Step 0: unclipped `no_wrap` text overflowing a narrow 24px box onto its right sibling.
    // Step 1: mutate the right sibling -> overhanging glyphs MUST be repainted cleanly (`0` delta).
    // Step 2: mutate the unclipped text itself -> old overhanging glyphs MUST be cleared (`0` delta).
    for step in 0..3_u32 {
        let text = if step == 2 {
            b"Short".as_slice()
        } else {
            b"VeryWideOverhangingHeadline".as_slice()
        };
        let mut root = make_node(ELEMENT_KIND_CONTAINER, w as f32, h as f32);
        root.first_child_index = 1;
        root.child_count = 2;
        root.style.direction = 0; // row
        root.style.background = rgba(0x0F17_2AFF);

        let mut label_node = make_node(ELEMENT_KIND_TEXT, 24.0, 24.0);
        label_node.next_sibling_index = 2;
        label_node.text_utf8_offset = 0;
        label_node.text_utf8_length = text.len() as u32;
        label_node.style.flags = STYLE_FLAG_TEXT_NO_WRAP;
        label_node.style.overflow = 0;
        label_node.style.overflow_y = 0;
        label_node.style.text_color = rgba(0xF8FA_FCFF);

        let mut neighbor = make_node(ELEMENT_KIND_CONTAINER, 180.0, 28.0);
        neighbor.style.background = if step == 1 {
            rgba(0x1D4E_D8FF)
        } else {
            rgba(0x1E29_3BFF)
        };

        let nodes = [root, label_node, neighbor];
        let mut boxes = vec![LayoutBox::default(); nodes.len()];
        let mut pkt = build_packet(w, h, &nodes, text, &mut boxes);
        let inc = render_straight(&mut sw_inc, &mut ctx_inc, &mut pkt);
        sw_full.invalidate_damage();
        let full = render_straight(&mut sw_full, &mut ctx_full, &mut pkt);
        assert_eq!(
            max_channel_delta(&inc, &full),
            0,
            "unclipped no_wrap overhang step {step} must match full redraw bit-for-bit"
        );
    }
}

#[test]
fn w7b_empty_clip_mask_blocks_box_border_and_text_draws() {
    let mut pixmap = tiny_skia::Pixmap::new(64, 64).expect("pixmap");
    let mut clips = ClipMaskPool::new();
    clips.begin_frame();
    // Push an empty-intersection clip mask.
    assert!(!clips.push_rounded_clip(
        [100.0, 100.0, 20.0, 20.0],
        [6.0; 4],
        Transform2D::IDENTITY,
        [0.0, 0.0, 64.0, 64.0],
        64,
        64,
    ));
    assert!(clips.is_empty());

    let palette = ThemePalette::default();
    let fill_drawn = draw_box_fill_blended(
        &mut pixmap,
        &mut clips,
        [0.0, 0.0, 64.0, 64.0],
        [0.0; 4],
        [255, 0, 0, 255],
        None,
        &palette,
        1.0,
        [0.0, 0.0, 64.0, 64.0],
        Transform2D::IDENTITY,
        tiny_skia::BlendMode::SourceOver,
    );
    let border_drawn = draw_node_borders_blended(
        &mut pixmap,
        &mut clips,
        [0.0, 0.0, 64.0, 64.0],
        [0.0; 4],
        [4.0; 4],
        [0, 255, 0, 255],
        [0.0, 0.0, 64.0, 64.0],
        Transform2D::IDENTITY,
        tiny_skia::BlendMode::SourceOver,
    );
    assert_eq!(fill_drawn, 0);
    assert_eq!(border_drawn, 0);

    // Direct `render_node_text` with empty `ClipMaskPool` must also early-return with 0 draws.
    let mut ctx = RaviaContext::new();
    let utf8 = b"Hello";
    let mut txt = make_node(ELEMENT_KIND_TEXT, 64.0, 24.0);
    txt.text_utf8_offset = 0;
    txt.text_utf8_length = utf8.len() as u32;
    txt.style.text_color = rgba(0xFFFF_FFFF);
    let nodes = [txt];
    let mut boxes = vec![LayoutBox::default(); 1];
    let pkt = build_packet(64, 64, &nodes, utf8, &mut boxes);
    let mut validated =
        unsafe { crate::abi::validate_frame_packet(ptr::from_ref::<FramePacket>(&pkt)) }
            .expect("validate text pkt");
    ctx.compute_layout(&mut validated).expect("layout text");
    let mut glyph_cache = GlyphAtlasCpuCache::new();
    let mut g_scratch = Vec::new();
    let mut g_ext_scratch = Vec::new();
    let mut dec_scratch = Vec::new();
    let start_epoch = ctx.atlas().epoch();
    let start_color_epoch = ctx.atlas().color_epoch();
    let text_counts = render_node_text(
        &mut pixmap,
        &mut clips,
        &mut glyph_cache,
        &mut g_scratch,
        &mut g_ext_scratch,
        &mut dec_scratch,
        ctx.id(),
        ctx.atlas_mut(),
        &validated,
        0,
        &palette,
        [0.0, 0.0, 64.0, 64.0],
        Transform2D::IDENTITY,
        1.0,
        false,
        1,
        start_epoch,
        start_color_epoch,
    )
    .expect("render_node_text under empty clip");
    assert_eq!(text_counts.glyph_count, 0);
    assert_eq!(text_counts.extra_primitives, 0);
    assert!(pixmap.data().iter().all(|&b| b == 0));
}

#[test]
fn w7b_inner_shadow_and_ripple_produce_visible_deltas() {
    let w = 120_u32;
    let h = 80_u32;
    let mut ctx = RaviaContext::new();
    let opts = RaviaSoftwareRendererOptions {
        width: w,
        height: h,
        preferred_format: CPU_PIXEL_FORMAT_RGBA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 2 * 1024 * 1024,
    };
    let mut sw = RaviaSoftware::create(&opts).expect("sw create");

    let mut card = make_node(ELEMENT_KIND_CONTAINER, 100.0, 60.0);
    card.style.background = rgba(0x3341_55FF);
    card.style.border_radius = Corners {
        top_left: 8.0,
        top_right: 8.0,
        bottom_right: 8.0,
        bottom_left: 8.0,
    };
    let nodes = [card];
    let mut boxes = vec![LayoutBox::default(); 1];

    // 1. Baseline plain card.
    let mut base_pkt = build_packet(w, h, &nodes, &[], &mut boxes);
    let base_px = render_straight(&mut sw, &mut ctx, &mut base_pkt);

    // 2. With InnerShadow -> must produce visible delta over baseline.
    let inner_shadows = [InnerShadow {
        offset_x: 0.0,
        offset_y: 4.0,
        blur_px: 4.0,
        spread_px: 2.0,
        color: rgba(0x0000_00CC),
    }];
    let node_effects = [NodeEffectExt {
        inner_shadow_start: 0,
        inner_shadow_count: 1,
        ..NodeEffectExt::default()
    }];
    let fx_indices = [1_u16];
    let mut is_pkt = build_packet(w, h, &nodes, &[], &mut boxes);
    is_pkt.node_effects = node_effects.as_ptr();
    is_pkt.node_effect_count = 1;
    is_pkt.node_effect_indices = fx_indices.as_ptr();
    is_pkt.inner_shadows = inner_shadows.as_ptr();
    is_pkt.inner_shadow_count = 1;
    let is_px = render_straight(&mut sw, &mut ctx, &mut is_pkt);
    assert!(
        max_channel_delta(&base_px, &is_px) > 12,
        "InnerShadow must visibly modify card pixels"
    );

    // 3. With RippleEffect -> must produce visible delta over baseline.
    let ripples = [RippleEffect {
        target_node_index: 0,
        origin_u: 0.5,
        origin_v: 0.5,
        radius_pt: 28.0,
        softness_pt: 4.0,
        alpha: 0.6,
        color: rgba(0xFFFF_FFFF),
    }];
    let mut rip_pkt = build_packet(w, h, &nodes, &[], &mut boxes);
    rip_pkt.ripples = ripples.as_ptr();
    rip_pkt.ripple_count = 1;
    let rip_px = render_straight(&mut sw, &mut ctx, &mut rip_pkt);
    assert!(
        max_channel_delta(&base_px, &rip_px) > 20,
        "RippleEffect must visibly modify card pixels"
    );
}

#[test]
fn w7b_rounded_clip_translucent_child_partial_damage_bit_exact() {
    let w = 240_u32;
    let h = 180_u32;
    let mut ctx_inc = RaviaContext::new();
    let mut ctx_full = RaviaContext::new();
    let opts = RaviaSoftwareRendererOptions {
        width: w,
        height: h,
        preferred_format: CPU_PIXEL_FORMAT_RGBA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 2 * 1024 * 1024,
    };
    let mut sw_inc = RaviaSoftware::create(&opts).expect("sw inc");
    let mut sw_full = RaviaSoftware::create(&opts).expect("sw full");

    // Large rounded-clip container (`border_radius = 12`, `overflow = Clip` on both axes) whose
    // interior holds a small translucent rounded child. Mutating the child must stay bit-exact
    // (`0` delta) vs forced full redraw even though `Partial` clips inside the container's flat
    // interior (`classify_clip_invariance` must NOT skip `push_rounded_clip` mismatch).
    for step in 0..2_u32 {
        let mut root = make_node(ELEMENT_KIND_CONTAINER, w as f32, h as f32);
        root.first_child_index = 1;
        root.child_count = 1;
        root.style.background = rgba(0x0F17_2AFF);
        root.style.padding = Edges {
            top: 8.0,
            right: 8.0,
            bottom: 8.0,
            left: 8.0,
        };

        let mut clip_panel = make_node(ELEMENT_KIND_CONTAINER, 200.0, 140.0);
        clip_panel.first_child_index = 2;
        clip_panel.child_count = 1;
        clip_panel.style.background = rgba(0x1E29_3BFF);
        clip_panel.style.overflow = 1;
        clip_panel.style.overflow_y = 2;
        clip_panel.style.border_radius = Corners {
            top_left: 12.0,
            top_right: 12.0,
            bottom_right: 12.0,
            bottom_left: 12.0,
        };
        clip_panel.style.padding = Edges {
            top: 40.0,
            right: 40.0,
            bottom: 40.0,
            left: 40.0,
        };

        let mut badge = make_node(ELEMENT_KIND_CONTAINER, 48.0, 28.0);
        badge.style.background = if step == 0 {
            rgba(0x38BD_F899)
        } else {
            rgba(0xF472_B699)
        };
        badge.style.border_radius = Corners {
            top_left: 6.0,
            top_right: 6.0,
            bottom_right: 6.0,
            bottom_left: 6.0,
        };

        let nodes = [root, clip_panel, badge];
        let mut boxes = vec![LayoutBox::default(); nodes.len()];
        let mut pkt = build_packet(w, h, &nodes, &[], &mut boxes);
        let inc = render_straight(&mut sw_inc, &mut ctx_inc, &mut pkt);
        sw_full.invalidate_damage();
        let full = render_straight(&mut sw_full, &mut ctx_full, &mut pkt);
        assert_eq!(
            max_channel_delta(&inc, &full),
            0,
            "rounded-clip translucent child step {step} must match full redraw bit-for-bit"
        );
    }
}
