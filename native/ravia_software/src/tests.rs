//! Standalone CPU-only unit tests for `ravia_software` (zero `wgpu`, `ravia_gpu`, `ravia_layout`,
//! or `ravia_native` compilation required).

use ravia_frame::abi::{
    ColorToken, Corners, Dimension, Edges, ElementNode, LayoutBox, RaviaStatus, Style,
    ThemePalette, ValidatedFramePacket, ELEMENT_KIND_CONTAINER, ELEMENT_KIND_IMAGE,
    ELEMENT_KIND_TEXT, LITERAL_PALETTE_SENTINEL, NONE_INDEX,
};
use ravia_frame::abi_m14::{
    RaviaSoftwareRendererOptions, CPU_DEFAULT_IMAGE_CACHE_BYTES, CPU_PIXEL_FORMAT_BGRA8_PREMUL,
    CPU_PIXEL_FORMAT_RGBA8_PREMUL, CPU_PIXEL_FORMAT_RGBA8_STRAIGHT,
};
use ravia_images::image_cache::ImageStagingStore;
use ravia_images::image_decode::RaviaDecodedImage;
use ravia_text::atlas::GlyphAtlas;

use crate::blit::{convert_premul_rgba_to_bgra, div255_u16, unpremultiply_rgba8};
use crate::clip_mask::ClipMaskPool;
use crate::damage::DamageOutcome;
use crate::{PreparedRenderFrame, RaviaSoftware};

const fn literal(rgba8: u32) -> ColorToken {
    ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: rgba8,
    }
}

const fn make_style(w: f32, h: f32, bg: ColorToken) -> Style {
    Style {
        direction: 0,
        justify_content: 0,
        align_items: 0,
        flex_wrap: 0,
        position: 0,
        overflow: 0,
        font_weight: 400,
        width: Dimension { unit: 1, value: w },
        height: Dimension { unit: 1, value: h },
        min_width: Dimension {
            unit: 0,
            value: 0.0,
        },
        min_height: Dimension {
            unit: 0,
            value: 0.0,
        },
        max_width: Dimension {
            unit: 0,
            value: 0.0,
        },
        max_height: Dimension {
            unit: 0,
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
            unit: 0,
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
        background: bg,
        border_color: literal(0),
        text_color: literal(0xFFFF_FFFF),
        shadow_offset_x: 0.0,
        shadow_offset_y: 0.0,
        shadow_blur: 0.0,
        shadow_spread: 0.0,
        shadow_color: literal(0),
        overflow_y: 0,
        overlay_placement: 0,
        overlay_offset_px: 0,
    }
}

const fn make_node(kind: u8, style: Style) -> ElementNode {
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
        style,
    }
}

const fn make_packet<'a>(
    nodes: &'a [ElementNode],
    utf8: &'a [u8],
    boxes: &'a mut [LayoutBox],
    vw: f32,
    vh: f32,
) -> ValidatedFramePacket<'a> {
    ValidatedFramePacket {
        nodes,
        utf8_bytes: utf8,
        layout_boxes_out: boxes,
        root_node_index: 0,
        logical_width: vw,
        logical_height: vh,
        dpi_scale: 1.0,
        os_text_scale: 1.0,
        frame_flags: 0,
        capability_mask: 0,
        visual_effects: &[],
        ripples: &[],
        node_exts: &[],
        node_ext_indices: &[],
        rich_text_spans: &[],
        gradients: &[],
        image_crops: &[],
        canvas_commands: &[],
        canvas_points: &[],
        node_effects: &[],
        node_effect_indices: &[],
        extra_shadows: &[],
        node_layout_exts: &[],
        selection_highlights: &[],
        fx_descriptors: &[],
        inner_shadows: &[],
        light_scenes: &[],
        light_sources: &[],
        light_occluders: &[],
    }
}

const fn opts(width: u32, height: u32, fmt: u32) -> RaviaSoftwareRendererOptions {
    RaviaSoftwareRendererOptions {
        width,
        height,
        preferred_format: fmt,
        flags: 0,
        max_image_cache_bytes: CPU_DEFAULT_IMAGE_CACHE_BYTES,
    }
}

#[test]
#[allow(clippy::too_many_lines)]
fn software_standalone_renders_boxes_damage_leases_and_pixel_formats_without_gpu() {
    let mut sw = RaviaSoftware::create(&opts(32, 32, CPU_PIXEL_FORMAT_RGBA8_PREMUL))
        .expect("create software renderer");
    let mut atlas = GlyphAtlas::new();
    let mut images = ImageStagingStore::new();
    let palette = ThemePalette::default();

    let mut root = make_node(
        ELEMENT_KIND_CONTAINER,
        make_style(32.0, 32.0, literal(0x2040_60FF)),
    );
    root.first_child_index = 1;
    root.child_count = 1;
    let mut child = make_node(
        ELEMENT_KIND_CONTAINER,
        make_style(12.0, 12.0, literal(0xFF00_00FF)),
    );
    child.stable_key = 2;
    let mut nodes = [root, child];
    let mut boxes = [
        LayoutBox {
            x: 0.0,
            y: 0.0,
            width: 32.0,
            height: 32.0,
            content_width: 32.0,
            content_height: 32.0,
        },
        LayoutBox {
            x: 4.0,
            y: 4.0,
            width: 12.0,
            height: 12.0,
            content_width: 12.0,
            content_height: 12.0,
        },
    ];

    let packet = make_packet(&nodes, &[], &mut boxes, 32.0, 32.0);
    let stats1 = sw
        .render_frame(
            PreparedRenderFrame {
                packet: &packet,
                context_id: 1,
                atlas: &mut atlas,
                images: &mut images,
            },
            Some(&palette),
        )
        .expect("render frame 1");
    assert_eq!(sw.last_damage_outcome(), DamageOutcome::Full);
    assert!(stats1.instance_count >= 2);

    // Identical frame hits Unchanged fast path.
    let stats2 = sw
        .render_frame(
            PreparedRenderFrame {
                packet: &packet,
                context_id: 1,
                atlas: &mut atlas,
                images: &mut images,
            },
            Some(&palette),
        )
        .expect("render frame 2");
    assert_eq!(sw.last_damage_outcome(), DamageOutcome::Unchanged);
    assert_eq!(stats2.instance_count, stats1.instance_count);

    // Mutate only child background -> Partial damage.
    nodes[1].style.background = literal(0x00FF_00FF);
    let packet2 = make_packet(&nodes, &[], &mut boxes, 32.0, 32.0);
    let _ = sw
        .render_frame(
            PreparedRenderFrame {
                packet: &packet2,
                context_id: 1,
                atlas: &mut atlas,
                images: &mut images,
            },
            Some(&palette),
        )
        .expect("render frame 3");
    assert!(matches!(
        sw.last_damage_outcome(),
        DamageOutcome::Partial(_)
    ));

    let mut rgba = vec![0_u8; 32 * 32 * 4];
    sw.copy_rgba8(Some(&mut rgba)).expect("copy rgba8");
    let px = |x: usize, y: usize| {
        let i = (y * 32 + x) * 4;
        [rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]]
    };
    assert_eq!(px(0, 0), [0x20, 0x40, 0x60, 0xFF]);
    assert_eq!(px(8, 8), [0x00, 0xFF, 0x00, 0xFF]);

    // Lease rules: acquire blocks render and destroy until released.
    let view = sw.acquire_pixels().expect("acquire");
    assert_eq!((view.width, view.height), (32, 32));
    assert!(sw.is_leased());
    assert_eq!(
        sw.render_frame(
            PreparedRenderFrame {
                packet: &packet2,
                context_id: 1,
                atlas: &mut atlas,
                images: &mut images,
            },
            Some(&palette),
        ),
        Err(RaviaStatus::RenderFailed)
    );
    assert_eq!(sw.can_destroy(), Err(RaviaStatus::RenderFailed));
    sw.release_pixels();
    assert!(!sw.is_leased());
    assert_eq!(sw.can_destroy(), Ok(()));

    // Resize + BGRA/Straight pixel format conversion helpers.
    sw.resize(16, 16).expect("resize");
    assert_eq!((sw.width(), sw.height()), (16, 16));
    let mut sw_bgra =
        RaviaSoftware::create(&opts(8, 8, CPU_PIXEL_FORMAT_BGRA8_PREMUL)).expect("bgra");
    let mut sw_straight =
        RaviaSoftware::create(&opts(8, 8, CPU_PIXEL_FORMAT_RGBA8_STRAIGHT)).expect("straight");
    let mut b8 = [LayoutBox {
        x: 0.0,
        y: 0.0,
        width: 8.0,
        height: 8.0,
        content_width: 8.0,
        content_height: 8.0,
    }];
    let n8 = [make_node(
        ELEMENT_KIND_CONTAINER,
        make_style(8.0, 8.0, literal(0x8040_2080)),
    )];
    let p8 = make_packet(&n8, &[], &mut b8, 8.0, 8.0);
    sw_bgra
        .render_frame(
            PreparedRenderFrame {
                packet: &p8,
                context_id: 2,
                atlas: &mut atlas,
                images: &mut images,
            },
            Some(&palette),
        )
        .expect("bgra render");
    let bgra_view = sw_bgra.acquire_pixels().expect("acquire bgra");
    assert_eq!(bgra_view.pixel_format, CPU_PIXEL_FORMAT_BGRA8_PREMUL);
    assert_eq!(bgra_view.data_ptr, sw_bgra.present_buf.as_ptr());
    // Straight #80402080 -> premul RGBA ~(0x40, 0x20, 0x10, 0x80) -> BGRA ~(0x10, 0x20, 0x40, 0x80).
    let bgra_px = &sw_bgra.present_buf[..4];
    assert!(
        bgra_px[3] == 0x80 && bgra_px[2] > bgra_px[1] && bgra_px[1] > bgra_px[0],
        "expected premul BGRA ordering (R > G > B), got {bgra_px:?}"
    );
    sw_bgra.release_pixels();

    sw_straight
        .render_frame(
            PreparedRenderFrame {
                packet: &p8,
                context_id: 2,
                atlas: &mut atlas,
                images: &mut images,
            },
            Some(&palette),
        )
        .expect("straight render");
    let straight_view = sw_straight.acquire_pixels().expect("acquire straight");
    assert_eq!(straight_view.pixel_format, CPU_PIXEL_FORMAT_RGBA8_STRAIGHT);
    assert_eq!(straight_view.data_ptr, sw_straight.present_buf.as_ptr());
    // Unpremultiplied straight RGBA restores near (0x80, 0x40, 0x20, 0x80).
    let straight_px = &sw_straight.present_buf[..4];
    assert!(
        straight_px[3] == 0x80
            && (i16::from(straight_px[0]) - 0x80).abs() <= 2
            && (i16::from(straight_px[1]) - 0x40).abs() <= 2
            && (i16::from(straight_px[2]) - 0x20).abs() <= 2,
        "expected straight RGBA near [0x80, 0x40, 0x20, 0x80], got {straight_px:?}"
    );
    sw_straight.release_pixels();
}

#[test]
#[allow(clippy::too_many_lines)]
fn software_standalone_renders_text_and_images_and_respects_cache_trim_and_detach() {
    let mut sw = RaviaSoftware::create(&opts(64, 32, CPU_PIXEL_FORMAT_RGBA8_PREMUL))
        .expect("create software renderer");
    let mut atlas = GlyphAtlas::new();
    let mut images = ImageStagingStore::new();
    let palette = ThemePalette::default();

    // Stage a solid blue 4x4 image.
    let decoded = RaviaDecodedImage {
        natural_width: 4,
        natural_height: 4,
        decoded_width: 4,
        decoded_height: 4,
        rgba8: [0_u8, 0, 255, 255].repeat(16),
    };
    let handle = images.stage(decoded);

    let text_bytes = b"Hi";
    let mut root = make_node(
        ELEMENT_KIND_CONTAINER,
        make_style(64.0, 32.0, literal(0x0000_00FF)),
    );
    root.first_child_index = 1;
    root.child_count = 2;

    let mut img_node = make_node(ELEMENT_KIND_IMAGE, make_style(16.0, 16.0, literal(0)));
    img_node.stable_key = 2;
    img_node.next_sibling_index = 2;
    img_node.text_utf8_offset = handle.id;
    img_node.text_utf8_length = handle.generation;

    let mut txt_node = make_node(ELEMENT_KIND_TEXT, make_style(40.0, 24.0, literal(0)));
    txt_node.stable_key = 3;
    txt_node.text_utf8_offset = 0;
    txt_node.text_utf8_length = text_bytes.len() as u32;

    let nodes = [root, img_node, txt_node];
    let mut boxes = [
        LayoutBox {
            x: 0.0,
            y: 0.0,
            width: 64.0,
            height: 32.0,
            content_width: 64.0,
            content_height: 32.0,
        },
        LayoutBox {
            x: 0.0,
            y: 0.0,
            width: 16.0,
            height: 16.0,
            content_width: 16.0,
            content_height: 16.0,
        },
        LayoutBox {
            x: 20.0,
            y: 4.0,
            width: 40.0,
            height: 24.0,
            content_width: 40.0,
            content_height: 24.0,
        },
    ];

    let packet = make_packet(&nodes, text_bytes, &mut boxes, 64.0, 32.0);
    let stats = sw
        .render_frame(
            PreparedRenderFrame {
                packet: &packet,
                context_id: 42,
                atlas: &mut atlas,
                images: &mut images,
            },
            Some(&palette),
        )
        .expect("render image + text");
    assert!(stats.glyph_count > 0);
    let img_stats = sw.image_cache_stats();
    assert!(img_stats.atlas_image_count + img_stats.standalone_image_count >= 1);

    let mut rgba = vec![0_u8; 64 * 32 * 4];
    sw.copy_rgba8(Some(&mut rgba)).expect("copy");
    let img_px = &rgba[(4 * 64 + 4) * 4..(4 * 64 + 4) * 4 + 4];
    assert_eq!(img_px, &[0, 0, 255, 255]);

    sw.trim_image_cache(42, &mut images, true);
    let trimmed = sw.image_cache_stats();
    assert_eq!(
        trimmed.atlas_image_count + trimmed.standalone_image_count,
        0
    );

    // Stage a fresh image, render a frame to populate the cache, then assert detach_context clears it.
    let handle2 = images.stage(RaviaDecodedImage {
        natural_width: 4,
        natural_height: 4,
        decoded_width: 4,
        decoded_height: 4,
        rgba8: [255_u8, 0, 0, 255].repeat(16),
    });
    let mut nodes2 = nodes;
    nodes2[1].text_utf8_offset = handle2.id;
    nodes2[1].text_utf8_length = handle2.generation;
    let packet2 = make_packet(&nodes2, text_bytes, &mut boxes, 64.0, 32.0);
    let _ = sw
        .render_frame(
            PreparedRenderFrame {
                packet: &packet2,
                context_id: 42,
                atlas: &mut atlas,
                images: &mut images,
            },
            Some(&palette),
        )
        .expect("re-render before detach");
    let before_detach = sw.image_cache_stats();
    assert!(before_detach.atlas_image_count + before_detach.standalone_image_count >= 1);
    sw.detach_context(42, &mut images);
    let after_detach = sw.image_cache_stats();
    assert_eq!(
        after_detach.atlas_image_count + after_detach.standalone_image_count,
        0
    );
    assert_eq!(after_detach.resident_bytes, 0);

    // Pure blit & clip-mask unit assertions.
    assert_eq!(div255_u16(255 * 255), 255);
    assert_eq!(div255_u16(0), 0);
    let mut bgra = [0_u8; 4];
    convert_premul_rgba_to_bgra(&[10, 20, 30, 255], &mut bgra);
    assert_eq!(bgra, [30, 20, 10, 255]);
    let mut straight = [0_u8; 4];
    unpremultiply_rgba8(&[128, 64, 32, 128], &mut straight);
    assert_eq!(straight, [255, 128, 64, 128]);
    let mut pool = ClipMaskPool::new();
    pool.begin_frame();
    assert_eq!(pool.current_depth(), 0);
    assert!(pool.push_rounded_clip(
        [0.0, 0.0, 16.0, 16.0],
        [4.0; 4],
        ravia_paint::Transform2D::IDENTITY,
        [0.0, 0.0, 16.0, 16.0],
        16,
        16,
    ));
    assert_eq!(pool.current_depth(), 1);
    pool.pop_rounded_clip();
    assert_eq!(pool.current_depth(), 0);
}
