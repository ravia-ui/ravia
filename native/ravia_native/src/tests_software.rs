//! Comprehensive CPU-only Rust unit tests for `M14` `A7a` (`crate::software::RaviaSoftware`
//! and `ravia_software_*` C-ABI entrypoints) with zero `wgpu` initialization.

use std::ffi::c_void;
use std::ptr;

use crate::abi::{
    ColorToken, Corners, Dimension, Edges, ElementNode, FramePacket, LayoutBox,
    RaviaCompressedTextureFormat, RaviaImageCacheStats, RaviaImageHandle, RaviaRenderStats,
    RaviaStatus, Style, ThemePalette, ELEMENT_KIND_CONTAINER, ELEMENT_KIND_IMAGE,
    ELEMENT_KIND_TEXT, LITERAL_PALETTE_SENTINEL, NONE_INDEX, STYLE_FLAG_OVERLAY_PORTAL,
    STYLE_FLAG_TEXT_ELLIPSIS, STYLE_FLAG_TEXT_NO_WRAP,
};
use crate::abi_m13::{
    GpuFxDescriptor, FRAME_FLAG_CAPABILITY_MASK_VALID, FX_FLAG_THEME_AWARE_FALLBACK,
    FX_KIND_LIQUID_GLASS, FX_KIND_MESH_GRADIENT, FX_LAYER_BACKDROP, FX_LAYER_FILL,
    RENDER_CAP_ALL_GPU,
};
use crate::abi_m14::{
    RaviaCpuPixelBufferView, RaviaSoftwareRendererOptions, CPU_COLOR_SPACE_SRGB,
    CPU_DEFAULT_IMAGE_CACHE_BYTES, CPU_PIXEL_FORMAT_BGRA8_PREMUL, CPU_PIXEL_FORMAT_RGBA8_PREMUL,
    CPU_PIXEL_FORMAT_RGBA8_STRAIGHT,
};
use crate::abi_m4b::ELEMENT_KIND_ICON;
use crate::abi_m5a::{NodeExt, SelectionHighlight, NODE_EXT_FLAG_HAS_GRADIENT};
use crate::abi_m5a2::{GradientSpec, GRADIENT_KIND_LINEAR, GRADIENT_KIND_RADIAL};
use crate::abi_m6c::{NodeEffectExt, NODE_EFFECT_FLAG_BACKDROP_ACTIVE};
use crate::abi_m7a::{NodeLayoutExt, NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS};
use crate::abi_visual::{VisualEffect, STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT};
use crate::ffi_software::{
    ravia_software_acquire_pixels, ravia_software_copy_rgba8, ravia_software_create,
    ravia_software_destroy, ravia_software_detach_context, ravia_software_get_image_cache_stats,
    ravia_software_release_pixels, ravia_software_render_frame, ravia_software_resize,
    ravia_software_set_image_cache_budget, ravia_software_set_theme,
    ravia_software_trim_image_cache,
};
use crate::image_compressed::DecodedCompressedImage;
use crate::image_decode::RaviaDecodedImage;
use crate::layout::RaviaContext;
use crate::software::raster::{convert_premul_rgba_to_bgra, unpremultiply_rgba8};
use crate::{ravia_context_create, ravia_context_destroy};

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
    nodes: &[ElementNode],
    boxes: &mut [LayoutBox],
    utf8: &[u8],
    vw: f32,
    vh: f32,
    dpi: f32,
) -> FramePacket {
    let mut pkt = FramePacket::empty();
    pkt.logical_width = vw;
    pkt.logical_height = vh;
    pkt.dpi_scale = dpi;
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

#[test]
#[allow(clippy::too_many_lines)]
fn software_lifecycle_formats_bounds_alignment_and_unpremul_math() {
    // 1. Direct math checks for unpremultiplication and BGRA channel swap.
    let premul = [0_u8, 0, 0, 0, 128, 64, 32, 128, 200, 100, 50, 255];
    let mut straight = [0_u8; 12];
    unpremultiply_rgba8(&premul, &mut straight);
    assert_eq!(&straight[0..4], &[0, 0, 0, 0]);
    assert_eq!(&straight[4..8], &[255, 128, 64, 128]);
    assert_eq!(&straight[8..12], &[200, 100, 50, 255]);

    let mut bgra = [0_u8; 12];
    convert_premul_rgba_to_bgra(&premul, &mut bgra);
    assert_eq!(&bgra[4..8], &[32, 64, 128, 128]);
    assert_eq!(&bgra[8..12], &[50, 100, 200, 255]);

    // 2. Misaligned renderer pointers rejected BEFORE dereference on every entrypoint.
    let misaligned: *mut c_void = ptr::without_provenance_mut(1);
    let mut ctx = ptr::null_mut();
    assert_eq!(
        unsafe { ravia_context_create(&raw mut ctx) },
        RaviaStatus::Ok
    );
    let pal = ThemePalette::default();
    let pkt = FramePacket::empty();
    let mut view = RaviaCpuPixelBufferView {
        data_ptr: ptr::null(),
        byte_length: 0,
        width: 0,
        height: 0,
        stride_bytes: 0,
        pixel_format: 0,
        color_space: 0,
        generation: 0,
    };
    let mut cache_stats = RaviaImageCacheStats::default();
    assert_eq!(
        unsafe { ravia_software_resize(misaligned, 32, 32) },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe { ravia_software_set_theme(misaligned, &raw const pal) },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe {
            ravia_software_render_frame(
                misaligned,
                ctx,
                &raw const pkt,
                &raw const pal,
                ptr::null_mut(),
            )
        },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe { ravia_software_acquire_pixels(misaligned, &raw mut view) },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe { ravia_software_release_pixels(misaligned) },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe {
            ravia_software_copy_rgba8(
                misaligned,
                ptr::null_mut(),
                0,
                ptr::null_mut(),
                ptr::null_mut(),
            )
        },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe { ravia_software_set_image_cache_budget(misaligned, 4096) },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe { ravia_software_trim_image_cache(misaligned, ctx, 1) },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe { ravia_software_get_image_cache_stats(misaligned, &raw mut cache_stats) },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe { ravia_software_detach_context(misaligned, ctx) },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe { ravia_software_destroy(misaligned) },
        RaviaStatus::NullPointer
    );

    // 3. Create for all 3 formats + test empty packet, non-null len==0 copy_rgba8, resize, and BGRA/straight outputs.
    for fmt in [
        CPU_PIXEL_FORMAT_RGBA8_PREMUL,
        CPU_PIXEL_FORMAT_BGRA8_PREMUL,
        CPU_PIXEL_FORMAT_RGBA8_STRAIGHT,
    ] {
        let mut sw: *mut c_void = ptr::null_mut();
        let opts = RaviaSoftwareRendererOptions {
            width: 32,
            height: 24,
            preferred_format: fmt,
            flags: 0,
            max_image_cache_bytes: 0,
        };
        assert_eq!(
            unsafe { ravia_software_create(&raw const opts, &raw mut sw) },
            RaviaStatus::Ok
        );
        assert!(!sw.is_null());

        // Default cache budget 0 -> 48 MiB.
        assert_eq!(
            unsafe { ravia_software_get_image_cache_stats(sw, &raw mut cache_stats) },
            RaviaStatus::Ok
        );
        assert_eq!(cache_stats.budget_bytes, CPU_DEFAULT_IMAGE_CACHE_BYTES);

        // Before Frame 1 -> CacheInvalidated (and copy_rgba8 still populates dimensions).
        assert_eq!(
            unsafe { ravia_software_acquire_pixels(sw, &raw mut view) },
            RaviaStatus::CacheInvalidated
        );
        let mut qw = 0_u32;
        let mut qh = 0_u32;
        assert_eq!(
            unsafe { ravia_software_copy_rgba8(sw, ptr::null_mut(), 0, &raw mut qw, &raw mut qh) },
            RaviaStatus::CacheInvalidated
        );
        assert_eq!((qw, qh), (32, 24));

        // Empty packet succeeds, sets generation = 1, 0 draw calls.
        let mut stats = RaviaRenderStats::default();
        assert_eq!(
            unsafe {
                ravia_software_render_frame(sw, ctx, &raw const pkt, &raw const pal, &raw mut stats)
            },
            RaviaStatus::Ok
        );
        assert_eq!(stats.draw_calls, 0);
        assert_eq!(stats.instance_count, 0);

        // Non-null out_rgba with len == 0 MUST return OutOfMemory (never Ok).
        let mut dummy_byte = 0_u8;
        assert_eq!(
            unsafe {
                ravia_software_copy_rgba8(sw, &raw mut dummy_byte, 0, &raw mut qw, &raw mut qh)
            },
            RaviaStatus::OutOfMemory
        );
        // Null out_rgba with len == 0 is the dimension query -> Ok.
        assert_eq!(
            unsafe { ravia_software_copy_rgba8(sw, ptr::null_mut(), 0, &raw mut qw, &raw mut qh) },
            RaviaStatus::Ok
        );
        assert_eq!((qw, qh), (32, 24));

        // Render translucent box (R=200, G=100, B=50, A=128) and verify format-specific bytes.
        let mut node = make_node(ELEMENT_KIND_CONTAINER, 32.0, 24.0);
        node.style.background = rgba(0xC864_3280);
        let nodes = [node];
        let mut boxes = [LayoutBox::default()];
        let box_pkt = build_packet(&nodes, &mut boxes, &[], 32.0, 24.0, 1.0);
        assert_eq!(
            unsafe {
                ravia_software_render_frame(
                    sw,
                    ctx,
                    &raw const box_pkt,
                    &raw const pal,
                    &raw mut stats,
                )
            },
            RaviaStatus::Ok
        );
        assert!(stats.draw_calls >= 1);

        assert_eq!(
            unsafe { ravia_software_acquire_pixels(sw, &raw mut view) },
            RaviaStatus::Ok
        );
        assert_eq!(view.width, 32);
        assert_eq!(view.height, 24);
        assert_eq!(view.stride_bytes, 32 * 4);
        assert_eq!(view.byte_length, 32 * 24 * 4);
        assert_eq!(view.pixel_format, fmt);
        assert_eq!(view.color_space, CPU_COLOR_SPACE_SRGB);
        assert_eq!(view.generation, 2);

        let leased_slice = unsafe { std::slice::from_raw_parts(view.data_ptr, view.byte_length) };
        let px0 = &leased_slice[0..4];
        match fmt {
            CPU_PIXEL_FORMAT_RGBA8_PREMUL => {
                assert!((i32::from(px0[0]) - 100).abs() <= 1);
                assert!((i32::from(px0[1]) - 50).abs() <= 1);
                assert!((i32::from(px0[2]) - 25).abs() <= 1);
                assert_eq!(px0[3], 128);
            }
            CPU_PIXEL_FORMAT_BGRA8_PREMUL => {
                assert!((i32::from(px0[0]) - 25).abs() <= 1);
                assert!((i32::from(px0[1]) - 50).abs() <= 1);
                assert!((i32::from(px0[2]) - 100).abs() <= 1);
                assert_eq!(px0[3], 128);
            }
            CPU_PIXEL_FORMAT_RGBA8_STRAIGHT => {
                assert!((i32::from(px0[0]) - 200).abs() <= 2);
                assert!((i32::from(px0[1]) - 100).abs() <= 2);
                assert!((i32::from(px0[2]) - 50).abs() <= 2);
                assert_eq!(px0[3], 128);
            }
            _ => unreachable!(),
        }

        // Lease conflict guards: Render, Resize, Acquire, Destroy all return RenderFailed while leased.
        assert_eq!(
            unsafe { ravia_software_acquire_pixels(sw, &raw mut view) },
            RaviaStatus::RenderFailed
        );
        assert_eq!(
            unsafe { ravia_software_resize(sw, 16, 16) },
            RaviaStatus::RenderFailed
        );
        assert_eq!(
            unsafe {
                ravia_software_render_frame(
                    sw,
                    ctx,
                    &raw const box_pkt,
                    ptr::null(),
                    ptr::null_mut(),
                )
            },
            RaviaStatus::RenderFailed
        );
        assert_eq!(
            unsafe { ravia_software_destroy(sw) },
            RaviaStatus::RenderFailed
        );

        // Release is idempotent.
        assert_eq!(
            unsafe { ravia_software_release_pixels(sw) },
            RaviaStatus::Ok
        );
        assert_eq!(
            unsafe { ravia_software_release_pixels(sw) },
            RaviaStatus::Ok
        );

        // CopyRgba8Straight produces straight sRGB regardless of preferred_format.
        let mut out = vec![0_u8; 32 * 24 * 4];
        assert_eq!(
            unsafe {
                ravia_software_copy_rgba8(
                    sw,
                    out.as_mut_ptr(),
                    out.len() as u32,
                    &raw mut qw,
                    &raw mut qh,
                )
            },
            RaviaStatus::Ok
        );
        assert!((i32::from(out[0]) - 200).abs() <= 2);
        assert!((i32::from(out[1]) - 100).abs() <= 2);
        assert!((i32::from(out[2]) - 50).abs() <= 2);
        assert_eq!(out[3], 128);

        // Same-size resize is a no-op (keeps has_rendered = true).
        assert_eq!(
            unsafe { ravia_software_resize(sw, 32, 24) },
            RaviaStatus::Ok
        );
        assert_eq!(
            unsafe { ravia_software_acquire_pixels(sw, &raw mut view) },
            RaviaStatus::Ok
        );
        assert_eq!(view.generation, 2);
        assert_eq!(
            unsafe { ravia_software_release_pixels(sw) },
            RaviaStatus::Ok
        );

        // Invalid / over-budget resize preserves old buffer.
        assert_eq!(
            unsafe { ravia_software_resize(sw, 0, 24) },
            RaviaStatus::InvalidArgument
        );
        assert_eq!(
            unsafe { ravia_software_resize(sw, 16_384, 16_384) },
            RaviaStatus::BudgetExceeded
        );
        assert_eq!(
            unsafe { ravia_software_acquire_pixels(sw, &raw mut view) },
            RaviaStatus::Ok
        );
        assert_eq!((view.width, view.height), (32, 24));
        assert_eq!(
            unsafe { ravia_software_release_pixels(sw) },
            RaviaStatus::Ok
        );

        // Dimension-changing resize invalidates cache and preserves monotonic generation.
        assert_eq!(
            unsafe { ravia_software_resize(sw, 40, 30) },
            RaviaStatus::Ok
        );
        assert_eq!(
            unsafe { ravia_software_acquire_pixels(sw, &raw mut view) },
            RaviaStatus::CacheInvalidated
        );
        assert_eq!(
            unsafe {
                ravia_software_render_frame(sw, ctx, &raw const pkt, ptr::null(), ptr::null_mut())
            },
            RaviaStatus::Ok
        );
        assert_eq!(
            unsafe { ravia_software_acquire_pixels(sw, &raw mut view) },
            RaviaStatus::Ok
        );
        assert_eq!(view.generation, 3);
        assert_eq!(
            unsafe { ravia_software_release_pixels(sw) },
            RaviaStatus::Ok
        );
        assert_eq!(unsafe { ravia_software_destroy(sw) }, RaviaStatus::Ok);
    }
    assert_eq!(unsafe { ravia_context_destroy(ctx) }, RaviaStatus::Ok);
}

#[test]
#[allow(clippy::too_many_lines)]
fn software_gradients_asymmetric_borders_and_fractional_dpi_zero_phantom_hairline() {
    let mut ctx = RaviaContext::new();
    let opts = RaviaSoftwareRendererOptions {
        width: 150,
        height: 150,
        preferred_format: CPU_PIXEL_FORMAT_RGBA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 0,
    };
    let mut sw = crate::software::RaviaSoftware::create(&opts).expect("create");
    let pal = ThemePalette::default();

    // 1. Linear & radial gradient composited over solid background.
    let mut root = make_node(ELEMENT_KIND_CONTAINER, 120.0, 120.0);
    root.style.background = rgba(0x1020_30FF);
    root.style.border_radius = Corners {
        top_left: 12.0,
        top_right: 12.0,
        bottom_right: 12.0,
        bottom_left: 12.0,
    };
    let grad = GradientSpec {
        stop0: rgba(0xFF00_00FF),
        stop1: rgba(0x0000_FFFF),
        stop2: rgba(0),
        param0: std::f32::consts::FRAC_PI_2, // to-right
        param1: 0.0,
        param2: 0.0,
        param3: 0.0,
        kind: GRADIENT_KIND_LINEAR,
        stop_count: 2,
        stop0_pos_u16: 0,
        stop1_pos_u16: 65535,
        stop2_pos_u16: 65535,
    };
    let ext = NodeExt {
        flags: NODE_EXT_FLAG_HAS_GRADIENT,
        visual_ext_index: 1 << 16,
        ..NodeExt::default()
    };
    let ext_indices = [1_u16];
    let exts = [ext];
    let grads = [grad];
    let nodes = [root];
    let mut boxes = [LayoutBox::default()];
    let mut pkt = build_packet(&nodes, &mut boxes, &[], 120.0, 120.0, 1.25);
    pkt.node_ext_indices = ext_indices.as_ptr();
    pkt.node_exts = exts.as_ptr();
    pkt.node_ext_count = 1;
    pkt.gradients = grads.as_ptr();
    pkt.gradient_count = 1;

    let mut validated =
        unsafe { crate::abi::validate_frame_packet(&raw const pkt) }.expect("valid");
    let stats = sw
        .render_frame(ctx.prepare_render(&mut validated).expect("prepare_render").into_software(), Some(&pal))
        .expect("render");
    assert!(stats.draw_calls >= 1 && stats.instance_count >= 1);
    let mut out = vec![0_u8; 150 * 150 * 4];
    sw.copy_rgba8(Some(&mut out)).expect("copy");
    let left_px = &out[(75 * 150 + 15) * 4..][..4];
    let right_px = &out[(75 * 150 + 135) * 4..][..4];
    assert!(
        left_px[0] > 200 && left_px[2] < 60,
        "left should be red: {left_px:?}"
    );
    assert!(
        right_px[2] > 200 && right_px[0] < 60,
        "right should be blue: {right_px:?}"
    );

    // Radial gradient check.
    let rad = GradientSpec {
        kind: GRADIENT_KIND_RADIAL,
        param0: 0.5,
        param1: 0.5,
        param2: 0.5,
        param3: 0.5,
        ..grad
    };
    let grads_r = [rad];
    pkt.gradients = grads_r.as_ptr();
    let mut validated_r =
        unsafe { crate::abi::validate_frame_packet(&raw const pkt) }.expect("valid");
    sw.render_frame(ctx.prepare_render(&mut validated_r).expect("prepare_render").into_software(), Some(&pal))
        .expect("render radial");
    sw.copy_rgba8(Some(&mut out)).expect("copy");
    let center_px = &out[(75 * 150 + 75) * 4..][..4];
    assert!(
        center_px[0] > 220,
        "radial center should be red: {center_px:?}"
    );

    // 2. Fractional DPI (1.25x) asymmetric rounded border (left-only 4pt): zero phantom hairline on right edge!
    let mut asym = make_node(ELEMENT_KIND_CONTAINER, 80.0, 60.0);
    asym.style.background = rgba(0xFFFF_FFFF);
    asym.style.border_color = rgba(0xFF00_00FF);
    asym.style.border_radius = Corners {
        top_left: 10.0,
        top_right: 10.0,
        bottom_right: 10.0,
        bottom_left: 10.0,
    };
    let layout_ext = NodeLayoutExt {
        flags: NODE_LAYOUT_FLAG_HAS_PER_SIDE_BORDERS,
        border_top_px16: 0,
        border_right_px16: 0,
        border_bottom_px16: 0,
        border_left_px16: 4 * 16,
    };
    let l_exts = [layout_ext];
    let asym_nodes = [asym];
    let mut asym_boxes = [LayoutBox::default()];
    let mut asym_pkt = build_packet(&asym_nodes, &mut asym_boxes, &[], 120.0, 120.0, 1.25);
    asym_pkt.node_layout_exts = l_exts.as_ptr();
    let mut val_asym =
        unsafe { crate::abi::validate_frame_packet(&raw const asym_pkt) }.expect("valid");
    sw.render_frame(ctx.prepare_render(&mut val_asym).expect("prepare_render").into_software(), Some(&pal))
        .expect("render asym");
    sw.copy_rgba8(Some(&mut out)).expect("copy");
    // Left border (x=2, y=37) should be red.
    let left_b = &out[(37 * 150 + 2) * 4..][..4];
    assert!(
        left_b[0] > 230 && left_b[1] < 20,
        "left border red: {left_b:?}"
    );
    // Right edge (x=99, y=37) where border_right == 0 MUST remain pure white (zero phantom red hairline).
    let right_b = &out[(37 * 150 + 99) * 4..][..4];
    assert!(
        right_b[0] > 245 && right_b[1] > 245 && right_b[2] > 245,
        "right edge white: {right_b:?}"
    );

    // 3. Collapsed inner rect (border wider than half box) fills outer rect cleanly with border color.
    let mut collapsed = make_node(ELEMENT_KIND_CONTAINER, 12.0, 12.0);
    collapsed.style.background = rgba(0x00FF_00FF);
    collapsed.style.border_color = rgba(0xFF00_00FF);
    collapsed.style.border_width = 10.0;
    collapsed.style.border_radius = Corners {
        top_left: 4.0,
        top_right: 4.0,
        bottom_right: 4.0,
        bottom_left: 4.0,
    };
    let c_nodes = [collapsed];
    let mut c_boxes = [LayoutBox::default()];
    let c_pkt = build_packet(&c_nodes, &mut c_boxes, &[], 120.0, 120.0, 1.0);
    let mut val_c = unsafe { crate::abi::validate_frame_packet(&raw const c_pkt) }.expect("valid");
    sw.render_frame(ctx.prepare_render(&mut val_c).expect("prepare_render").into_software(), Some(&pal))
        .expect("render collapsed");
    sw.copy_rgba8(Some(&mut out)).expect("copy");
    let mid_c = &out[(6 * 150 + 6) * 4..][..4];
    assert_eq!(mid_c, &[255, 0, 0, 255]);
}

#[test]
fn software_nested_rounded_clips_straddling_scroll_rows_and_depth_gt_4() {
    let mut ctx = RaviaContext::new();
    let opts = RaviaSoftwareRendererOptions {
        width: 120,
        height: 120,
        preferred_format: CPU_PIXEL_FORMAT_RGBA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 0,
    };
    let mut sw = crate::software::RaviaSoftware::create(&opts).expect("create");
    let pal = ThemePalette::default();

    // 6 nested overflow-hidden rounded boxes (depth > 4) + bright red child extending outside scroll bounds.
    let mut nodes = Vec::new();
    for depth in 0..6_usize {
        let mut n = make_node(ELEMENT_KIND_CONTAINER, 80.0, 80.0);
        n.style.overflow = 1;
        n.style.overflow_y = 1;
        n.style.border_radius = Corners {
            top_left: 16.0,
            top_right: 16.0,
            bottom_right: 16.0,
            bottom_left: 16.0,
        };
        if depth == 0 {
            n.style.background = rgba(0x2020_20FF);
        }
        n.first_child_index = (depth + 1) as u32;
        n.child_count = 1;
        nodes.push(n);
    }
    // Straddling inner rounded row taller than outer 80px box.
    let mut child = make_node(ELEMENT_KIND_CONTAINER, 110.0, 110.0);
    child.style.background = rgba(0xFF00_00FF);
    child.style.border_radius = Corners {
        top_left: 8.0,
        top_right: 8.0,
        bottom_right: 8.0,
        bottom_left: 8.0,
    };
    nodes.push(child);

    let mut boxes = vec![LayoutBox::default(); nodes.len()];
    let pkt = build_packet(&nodes, &mut boxes, &[], 120.0, 120.0, 1.0);
    let mut val = unsafe { crate::abi::validate_frame_packet(&raw const pkt) }.expect("valid");
    sw.render_frame(ctx.prepare_render(&mut val).expect("prepare_render").into_software(), Some(&pal))
        .expect("render");
    let mut out = vec![0_u8; 120 * 120 * 4];
    sw.copy_rgba8(Some(&mut out)).expect("copy");

    // Outside outer 80x80 clip at (95, 95) MUST remain transparent (zero bleed!).
    assert_eq!(&out[(95 * 120 + 95) * 4..][..4], &[0, 0, 0, 0]);
    // Outer rounded corner cutout at (1, 1) MUST remain transparent (rounded clip active!).
    assert_eq!(&out[(120 + 1) * 4..][..4], &[0, 0, 0, 0]);
    // Inside at (40, 40) MUST be red!
    assert_eq!(&out[(40 * 120 + 40) * 4..][..4], &[255, 0, 0, 255]);
}

#[test]
fn software_text_selection_transformed_glyphs_and_icon_rendering() {
    let mut ctx = RaviaContext::new();
    let opts = RaviaSoftwareRendererOptions {
        width: 240,
        height: 120,
        preferred_format: CPU_PIXEL_FORMAT_RGBA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 0,
    };
    let mut sw = crate::software::RaviaSoftware::create(&opts).expect("create");
    let pal = ThemePalette::default();

    let utf8 = b"Hello Ravia CPU ellipsis text";
    let mut root = make_node(ELEMENT_KIND_CONTAINER, 240.0, 120.0);
    root.style.background = rgba(0x1010_18FF);
    root.first_child_index = 1;
    root.child_count = 3;

    let mut text_node = make_node(ELEMENT_KIND_TEXT, 140.0, 32.0);
    text_node.text_utf8_offset = 0;
    text_node.text_utf8_length = utf8.len() as u32;
    text_node.style.flags = STYLE_FLAG_TEXT_NO_WRAP | STYLE_FLAG_TEXT_ELLIPSIS;
    text_node.style.text_color = rgba(0xFFFF_FFFF);
    text_node.next_sibling_index = 2;

    let mut scaled_text = make_node(ELEMENT_KIND_TEXT, 120.0, 32.0);
    scaled_text.text_utf8_offset = 0;
    scaled_text.text_utf8_length = 5;
    scaled_text.style.flags = 1 << crate::abi_visual::STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT;
    scaled_text.style.text_color = rgba(0x00FF_88FF);
    scaled_text.next_sibling_index = 3;

    let mut icon_node = make_node(ELEMENT_KIND_ICON, 24.0, 24.0);
    icon_node.text_utf8_offset = 1; // builtin icon ID 1
    icon_node.style.text_color = rgba(0xFFCC_00FF);

    let nodes = [root, text_node, scaled_text, icon_node];
    let mut boxes = vec![LayoutBox::default(); nodes.len()];
    let effects = [VisualEffect {
        opacity: 0.9,
        scale_x: 0.95,
        scale_y: 0.95,
        translate_x: 4.0,
        translate_y: 2.0,
        rotation_radians: 0.15,
        origin_x: 0.5,
        origin_y: 0.5,
    }];
    let highlights = [SelectionHighlight {
        target_node_index: 1,
        start_byte: 0,
        end_byte: 5,
        color: rgba(0x2563_EBAA),
        reserved: 0,
    }];
    let mut pkt = build_packet(&nodes, &mut boxes, utf8, 240.0, 120.0, 1.0);
    pkt.visual_effects = effects.as_ptr();
    pkt.visual_effect_count = 1;
    pkt.selection_highlights = highlights.as_ptr();
    pkt.selection_highlight_count = 1;

    let mut val = unsafe { crate::abi::validate_frame_packet(&raw const pkt) }.expect("valid");
    let stats = sw
        .render_frame(ctx.prepare_render(&mut val).expect("prepare_render").into_software(), Some(&pal))
        .expect("render");
    assert!(stats.glyph_count >= 5, "expected glyphs + icon: {stats:?}");
    assert!(stats.atlas_used_bytes > 0);
}

#[test]
fn software_image_cache_animated_reuse_lru_trim_detach_and_bc7_substitute() {
    let mut ctx = RaviaContext::new();
    let opts = RaviaSoftwareRendererOptions {
        width: 128,
        height: 128,
        preferred_format: CPU_PIXEL_FORMAT_RGBA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 2 * 1024 * 1024, // 2 MiB budget
    };
    let mut sw = crate::software::RaviaSoftware::create(&opts).expect("create");
    let pal = ThemePalette::default();

    // 1. Stage an animated standalone image (512x512 = 1 MiB) and verify pending_rgba8 Vec reuse.
    let anim_rgba = vec![200_u8; 512 * 512 * 4];
    let anim_handle = ctx.image_store_mut().stage_standalone(RaviaDecodedImage {
        natural_width: 512,
        natural_height: 512,
        decoded_width: 512,
        decoded_height: 512,
        rgba8: anim_rgba,
    });
    let mut img_node = make_node(ELEMENT_KIND_IMAGE, 64.0, 64.0);
    img_node.text_utf8_offset = anim_handle.id;
    img_node.text_utf8_length = anim_handle.generation;
    img_node.style.border_radius = Corners {
        top_left: 8.0,
        top_right: 8.0,
        bottom_right: 8.0,
        bottom_left: 8.0,
    };
    let nodes = [img_node];
    let mut boxes = [LayoutBox::default()];
    let pkt = build_packet(&nodes, &mut boxes, &[], 128.0, 128.0, 1.0);
    let mut val = unsafe { crate::abi::validate_frame_packet(&raw const pkt) }.expect("valid");
    sw.render_frame(ctx.prepare_render(&mut val).expect("prepare_render").into_software(), Some(&pal))
        .expect("render anim");
    assert_eq!(sw.image_cache_stats().resident_bytes, 512 * 512 * 4);
    // Animated standalone entry retains its staging Vec capacity for 0-alloc ticks.
    assert!(ctx
        .image_store_mut()
        .get_mut(anim_handle.id)
        .is_some_and(|e| e.pending_rgba8.is_some()));

    // 2. Stage a BC7 compressed image (0 B pixel cache, visible substitute, NEVER record_failed).
    let bc7_handle = ctx
        .image_store_mut()
        .stage_compressed(DecodedCompressedImage {
            natural_width: 64,
            natural_height: 64,
            physical_width: 64,
            physical_height: 64,
            format: RaviaCompressedTextureFormat::Bc7,
            block_bytes: vec![0_u8; 64 * 64],
        });
    let mut bc7_node = make_node(ELEMENT_KIND_IMAGE, 64.0, 64.0);
    bc7_node.text_utf8_offset = bc7_handle.id;
    bc7_node.text_utf8_length = bc7_handle.generation;
    let bc7_nodes = [bc7_node];
    let mut bc7_boxes = [LayoutBox::default()];
    let bc7_pkt = build_packet(&bc7_nodes, &mut bc7_boxes, &[], 128.0, 128.0, 1.0);
    let mut val_bc7 =
        unsafe { crate::abi::validate_frame_packet(&raw const bc7_pkt) }.expect("valid");
    sw.render_frame(ctx.prepare_render(&mut val_bc7).expect("prepare_render").into_software(), Some(&pal))
        .expect("render bc7");
    let mut failed = [RaviaImageHandle::NONE; 4];
    assert_eq!(ctx.image_store_mut().drain_failed(&mut failed), 0);
    let mut out = vec![0_u8; 128 * 128 * 4];
    sw.copy_rgba8(Some(&mut out)).expect("copy bc7");
    let mid = &out[(32 * 128 + 32) * 4..][..4];
    assert!(
        mid[3] > 200,
        "BC7 substitute should render visibly: {mid:?}"
    );

    // 3. Lower budget to 1 MiB and stage another 1 MiB static image -> triggers LRU eviction of unpinned anim_handle.
    sw.set_image_cache_budget(1024 * 1024);
    let static_handle = ctx.image_store_mut().stage(RaviaDecodedImage {
        natural_width: 512,
        natural_height: 512,
        decoded_width: 512,
        decoded_height: 512,
        rgba8: vec![120_u8; 512 * 512 * 4],
    });
    let mut st_node = make_node(ELEMENT_KIND_IMAGE, 64.0, 64.0);
    st_node.text_utf8_offset = static_handle.id;
    st_node.text_utf8_length = static_handle.generation;
    let st_nodes = [st_node];
    let mut st_boxes = [LayoutBox::default()];
    let st_pkt = build_packet(&st_nodes, &mut st_boxes, &[], 128.0, 128.0, 1.0);
    let mut val_st =
        unsafe { crate::abi::validate_frame_packet(&raw const st_pkt) }.expect("valid");
    sw.render_frame(ctx.prepare_render(&mut val_st).expect("prepare_render").into_software(), Some(&pal))
        .expect("render static");
    let mut evicted = [RaviaImageHandle::NONE; 4];
    let ev_count = ctx.image_store_mut().drain_evicted(&mut evicted);
    assert!(ev_count >= 1 && evicted[..ev_count].contains(&anim_handle));
    assert_eq!(sw.image_cache_stats().resident_bytes, 1024 * 1024);

    // 4. Aggressive trim + detach_context free all bytes cleanly.
    sw.trim_image_cache(ctx.id(), ctx.image_store_mut(), true);
    assert_eq!(sw.image_cache_stats().resident_bytes, 0);
    sw.detach_context(ctx.id(), ctx.image_store_mut());
}

#[test]
fn software_unconditional_m13_fx_degradation_even_when_packet_claims_all_gpu() {
    let mut ctx = RaviaContext::new();
    let opts = RaviaSoftwareRendererOptions {
        width: 160,
        height: 80,
        preferred_format: CPU_PIXEL_FORMAT_RGBA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 0,
    };
    let mut sw = crate::software::RaviaSoftware::create(&opts).expect("create");
    let pal = ThemePalette::default();

    let mut root = make_node(ELEMENT_KIND_CONTAINER, 160.0, 80.0);
    root.first_child_index = 1;
    root.child_count = 2;

    // Child 1: LiquidGlass card with translucent base background -> must degrade to opaque fallback.
    let mut glass = make_node(ELEMENT_KIND_CONTAINER, 80.0, 80.0);
    glass.style.background = rgba(0x3040_5020);
    glass.next_sibling_index = 2;

    // Child 2: MeshGradient FX_LAYER_FILL card with transparent base -> must paint fallback fill.
    let mesh = make_node(ELEMENT_KIND_CONTAINER, 80.0, 80.0);

    let nodes = [root, glass, mesh];
    let mut boxes = vec![LayoutBox::default(); 3];
    let fx_descs = [
        GpuFxDescriptor {
            kind: FX_KIND_LIQUID_GLASS,
            layer_mode: FX_LAYER_BACKDROP,
            flags: FX_FLAG_THEME_AWARE_FALLBACK,
            intensity: 1.0,
            color0: rgba(0x4488_CCFF),
            ..GpuFxDescriptor::default()
        },
        GpuFxDescriptor {
            kind: FX_KIND_MESH_GRADIENT,
            layer_mode: FX_LAYER_FILL,
            flags: FX_FLAG_THEME_AWARE_FALLBACK,
            intensity: 1.0,
            color0: rgba(0x22AA_66FF),
            ..GpuFxDescriptor::default()
        },
    ];
    let effects = [
        NodeEffectExt {
            flags: NODE_EFFECT_FLAG_BACKDROP_ACTIVE,
            backdrop_blur_px: 12.0,
            backdrop_saturation: 1.2,
            fx_descriptor_start: 0,
            fx_descriptor_count: 1,
            ..NodeEffectExt::default()
        },
        NodeEffectExt {
            fx_descriptor_start: 1,
            fx_descriptor_count: 1,
            ..NodeEffectExt::default()
        },
    ];
    let effect_indices = [0_u16, 1, 2];

    let mut pkt = build_packet(&nodes, &mut boxes, &[], 160.0, 80.0, 1.0);
    // Deliberately claim AllGpu capabilities to verify software renderer degrades unconditionally!
    pkt.frame_flags = FRAME_FLAG_CAPABILITY_MASK_VALID;
    pkt.capability_mask = RENDER_CAP_ALL_GPU;
    pkt.node_effect_indices = effect_indices.as_ptr();
    pkt.node_effects = effects.as_ptr();
    pkt.node_effect_count = 2;
    pkt.fx_descriptors = fx_descs.as_ptr();
    pkt.fx_descriptor_count = 2;

    let mut val = unsafe { crate::abi::validate_frame_packet(&raw const pkt) }.expect("valid");
    let stats = sw
        .render_frame(ctx.prepare_render(&mut val).expect("prepare_render").into_software(), Some(&pal))
        .expect("render m13 degraded");
    assert!(stats.draw_calls >= 1 && stats.instance_count >= 1);
    let mut out = vec![0_u8; 160 * 80 * 4];
    sw.copy_rgba8(Some(&mut out)).expect("copy");

    let glass_px = &out[(40 * 160 + 40) * 4..][..4];
    assert!(
        glass_px[3] >= 240,
        "LiquidGlass must degrade to opaque-like fallback: {glass_px:?}"
    );
    let mesh_px = &out[(40 * 160 + 120) * 4..][..4];
    assert_eq!(mesh_px, &[0x22, 0xAA, 0x66, 0xFF]);
}

#[test]
fn software_fractional_translation_antialiases_instead_of_hard_snapping() {
    let mut ctx = RaviaContext::new();
    let opts = RaviaSoftwareRendererOptions {
        width: 48,
        height: 48,
        preferred_format: CPU_PIXEL_FORMAT_RGBA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 0,
    };
    let mut sw = crate::software::RaviaSoftware::create(&opts).expect("create");
    let pal = ThemePalette::default();

    let mut root = make_node(ELEMENT_KIND_CONTAINER, 48.0, 48.0);
    root.first_child_index = 1;
    root.child_count = 1;

    let mut box_node = make_node(ELEMENT_KIND_CONTAINER, 20.0, 20.0);
    box_node.style.background = rgba(0xFFFF_FFFF);
    box_node.style.flags |= 1 << STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT;

    let nodes = [root, box_node];
    let mut boxes = vec![LayoutBox::default(); 2];
    let effects = [VisualEffect {
        translate_x: 10.5,
        translate_y: 10.0,
        ..VisualEffect::IDENTITY
    }];
    let mut pkt = build_packet(&nodes, &mut boxes, &[], 48.0, 48.0, 1.0);
    pkt.visual_effects = effects.as_ptr();
    pkt.visual_effect_count = 1;

    let mut val = unsafe { crate::abi::validate_frame_packet(&raw const pkt) }.expect("valid");
    sw.render_frame(ctx.prepare_render(&mut val).expect("prepare_render").into_software(), Some(&pal))
        .expect("render fractional translate");

    let mut out = vec![0_u8; 48 * 48 * 4];
    sw.copy_rgba8(Some(&mut out)).expect("copy");

    // Left edge at x = 10.5 must have partial AA coverage at column x = 10 (0 < a < 255),
    // full interior opacity at x = 12, and partial AA coverage at right edge x = 30.
    let left_edge = out[(15 * 48 + 10) * 4 + 3];
    let interior = out[(15 * 48 + 12) * 4 + 3];
    let right_edge = out[(15 * 48 + 30) * 4 + 3];
    assert!(
        left_edge > 0 && left_edge < 255,
        "expected AA left edge at x=10.5, got alpha={left_edge}"
    );
    assert_eq!(interior, 255);
    assert!(
        right_edge > 0 && right_edge < 255,
        "expected AA right edge at x=30.5, got alpha={right_edge}"
    );
}

#[test]
fn software_opaque_gradient_with_opacity_does_not_double_accumulate_background() {
    let mut ctx = RaviaContext::new();
    let opts = RaviaSoftwareRendererOptions {
        width: 48,
        height: 48,
        preferred_format: CPU_PIXEL_FORMAT_RGBA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 0,
    };
    let mut sw = crate::software::RaviaSoftware::create(&opts).expect("create");
    let pal = ThemePalette::default();

    let mut root = make_node(ELEMENT_KIND_CONTAINER, 48.0, 48.0);
    root.style.background = rgba(0xFF00_00FF);
    root.style.flags |= 1 << STYLE_FLAG_VISUAL_EFFECT_INDEX_SHIFT;

    let nodes = [root];
    let mut boxes = [LayoutBox::default()];
    let effects = [VisualEffect {
        opacity: 0.5,
        ..VisualEffect::IDENTITY
    }];
    let grads = [GradientSpec {
        stop0: rgba(0x00FF_00FF),
        stop1: rgba(0x00FF_00FF),
        stop2: rgba(0),
        param0: 0.0,
        param1: 0.0,
        param2: 0.0,
        param3: 0.0,
        kind: GRADIENT_KIND_LINEAR,
        stop_count: 2,
        stop0_pos_u16: 0,
        stop1_pos_u16: 65535,
        stop2_pos_u16: 65535,
    }];
    let node_exts = [NodeExt {
        flags: NODE_EXT_FLAG_HAS_GRADIENT,
        visual_ext_index: 1 << 16,
        ..NodeExt::default()
    }];
    let ext_indices = [1_u16];
    let mut pkt = build_packet(&nodes, &mut boxes, &[], 48.0, 48.0, 1.0);
    pkt.visual_effects = effects.as_ptr();
    pkt.visual_effect_count = 1;
    pkt.gradients = grads.as_ptr();
    pkt.gradient_count = 1;
    pkt.node_ext_indices = ext_indices.as_ptr();
    pkt.node_exts = node_exts.as_ptr();
    pkt.node_ext_count = 1;

    let mut val = unsafe { crate::abi::validate_frame_packet(&raw const pkt) }.expect("valid");
    sw.render_frame(ctx.prepare_render(&mut val).expect("prepare_render").into_software(), Some(&pal))
        .expect("render opaque gradient");

    let mut out = vec![0_u8; 48 * 48 * 4];
    sw.copy_rgba8(Some(&mut out)).expect("copy");
    let px = &out[(24 * 48 + 24) * 4..][..4];
    assert!(
        (i32::from(px[3]) - 128).abs() <= 2,
        "opaque gradient at 0.5 opacity should not double-accumulate bg alpha: {px:?}"
    );
    assert!(
        px[0] <= 2 && px[1] >= 250,
        "underlying red bg must be skipped under opaque green gradient: {px:?}"
    );
}

#[test]
fn software_overlay_portal_inside_empty_clip_container_renders_in_pass2() {
    let mut ctx = RaviaContext::new();
    let opts = RaviaSoftwareRendererOptions {
        width: 80,
        height: 80,
        preferred_format: CPU_PIXEL_FORMAT_RGBA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 0,
    };
    let mut sw = crate::software::RaviaSoftware::create(&opts).expect("create");
    let pal = ThemePalette::default();

    let mut root = make_node(ELEMENT_KIND_CONTAINER, 80.0, 80.0);
    root.first_child_index = 1;
    root.child_count = 1;

    // Zero-size overflow:hidden parent -> empty content_clip.
    let mut zero_clip = make_node(ELEMENT_KIND_CONTAINER, 0.0, 0.0);
    zero_clip.style.overflow = 1; // Hidden
    zero_clip.first_child_index = 2;
    zero_clip.child_count = 1;

    // Intermediate normal wrapper under empty clip.
    let mut wrapper = make_node(ELEMENT_KIND_CONTAINER, 0.0, 0.0);
    wrapper.first_child_index = 3;
    wrapper.child_count = 1;

    // Overlay portal descendant that MUST still be collected for Pass 2 and rendered.
    let mut portal = make_node(ELEMENT_KIND_CONTAINER, 40.0, 40.0);
    portal.style.flags = STYLE_FLAG_OVERLAY_PORTAL;
    portal.style.overlay_placement = 9; // ViewportCenter -> (20..60, 20..60)
    portal.style.background = rgba(0x22CC_44FF);

    let nodes = [root, zero_clip, wrapper, portal];
    let mut boxes = vec![LayoutBox::default(); 4];
    let pkt = build_packet(&nodes, &mut boxes, &[], 80.0, 80.0, 1.0);
    let mut val = unsafe { crate::abi::validate_frame_packet(&raw const pkt) }.expect("valid");
    sw.render_frame(ctx.prepare_render(&mut val).expect("prepare_render").into_software(), Some(&pal))
        .expect("render overlay portal");

    let mut out = vec![0_u8; 80 * 80 * 4];
    sw.copy_rgba8(Some(&mut out)).expect("copy");
    let px = &out[(40 * 80 + 40) * 4..][..4];
    assert_eq!(
        px,
        &[0x22, 0xCC, 0x44, 0xFF],
        "overlay portal nested under empty-clip container must still render in Pass 2"
    );
}

#[test]
fn software_mid_frame_glyph_atlas_epoch_bump_retries_cleanly() {
    let mut ctx = RaviaContext::new();
    let opts = RaviaSoftwareRendererOptions {
        width: 240,
        height: 160,
        preferred_format: CPU_PIXEL_FORMAT_RGBA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 0,
    };
    let mut sw = crate::software::RaviaSoftware::create(&opts).expect("create");
    let pal = ThemePalette::default();

    // Create multiple large-font text nodes with distinct glyph sets to overflow the initial
    // 512x512 monochrome glyph atlas mid-frame and trigger the epoch-bump retry path.
    let sample = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789!@#$%^&*()";
    let text_bytes = sample.as_bytes();
    let mut nodes = Vec::new();
    let mut root = make_node(ELEMENT_KIND_CONTAINER, 240.0, 160.0);
    root.style.direction = 1; // Column
    root.style.background = rgba(0x1118_27FF);
    let sizes = [28.0_f32, 34.0, 40.0, 46.0, 52.0, 58.0, 64.0, 72.0];
    root.first_child_index = 1;
    root.child_count = sizes.len() as u32;
    nodes.push(root);

    for (i, &font_size) in sizes.iter().enumerate() {
        let mut t = make_node(ELEMENT_KIND_TEXT, 240.0, 20.0);
        t.style.font_size = font_size;
        t.style.text_color = rgba(0xF8FA_FCFF);
        t.style.flags = STYLE_FLAG_TEXT_NO_WRAP;
        t.text_utf8_offset = 0;
        t.text_utf8_length = text_bytes.len() as u32;
        if i + 1 < sizes.len() {
            t.next_sibling_index = (i + 2) as u32;
        }
        nodes.push(t);
    }

    let mut boxes = vec![LayoutBox::default(); nodes.len()];
    let pkt = build_packet(&nodes, &mut boxes, text_bytes, 240.0, 160.0, 1.0);
    let mut val = unsafe { crate::abi::validate_frame_packet(&raw const pkt) }.expect("valid");
    let stats = sw
        .render_frame(ctx.prepare_render(&mut val).expect("prepare_render").into_software(), Some(&pal))
        .expect("render with mid-frame atlas growth");
    assert!(
        ctx.atlas().epoch() >= 1,
        "expected glyph atlas to grow at least once (epoch={})",
        ctx.atlas().epoch()
    );
    assert!(stats.glyph_count > 0);
    assert!(stats.atlas_used_bytes > 0);

    let mut out = vec![0_u8; 240 * 160 * 4];
    sw.copy_rgba8(Some(&mut out)).expect("copy");
    let lit_glyph_pixels = out
        .chunks_exact(4)
        .filter(|px| px[0] > 180 && px[1] > 180 && px[2] > 180)
        .count();
    assert!(
        lit_glyph_pixels > 100,
        "expected visible glyphs after epoch-bump retry, got {lit_glyph_pixels}"
    );
}

#[test]
fn software_image_cache_growing_unpinned_entry_never_self_evicts_or_overshoots_budget() {
    let mut ctx = RaviaContext::new();
    let opts = RaviaSoftwareRendererOptions {
        width: 64,
        height: 64,
        preferred_format: CPU_PIXEL_FORMAT_RGBA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 1024 * 1024, // 1 MiB ceiling
    };
    let mut sw = crate::software::RaviaSoftware::create(&opts).expect("create");
    let pal = ThemePalette::default();

    // Frame 1: stage & pin handle_a (256 KiB, standalone) so its last_used_frame = 1.
    let handle_a = ctx.image_store_mut().stage_standalone(RaviaDecodedImage {
        natural_width: 256,
        natural_height: 256,
        decoded_width: 256,
        decoded_height: 256,
        rgba8: vec![180_u8; 256 * 256 * 4],
    });
    let mut node_a = make_node(ELEMENT_KIND_IMAGE, 32.0, 32.0);
    node_a.text_utf8_offset = handle_a.id;
    node_a.text_utf8_length = handle_a.generation;
    let first_nodes = [node_a];
    let mut boxes_a = [LayoutBox::default()];
    let pkt_a = build_packet(&first_nodes, &mut boxes_a, &[], 64.0, 64.0, 1.0);
    let mut val_a = unsafe { crate::abi::validate_frame_packet(&raw const pkt_a) }.expect("valid");
    sw.render_frame(ctx.prepare_render(&mut val_a).expect("prepare_render").into_software(), Some(&pal))
        .expect("frame 1");

    // Frame 2: stage & pin handle_b (768 KiB) so total = 1 MiB and handle_a is strictly older.
    let handle_b = ctx.image_store_mut().stage(RaviaDecodedImage {
        natural_width: 512,
        natural_height: 384,
        decoded_width: 512,
        decoded_height: 384,
        rgba8: vec![90_u8; 512 * 384 * 4],
    });
    let mut node_b = make_node(ELEMENT_KIND_IMAGE, 32.0, 32.0);
    node_b.text_utf8_offset = handle_b.id;
    node_b.text_utf8_length = handle_b.generation;
    let second_nodes = [node_b];
    let mut boxes_b = [LayoutBox::default()];
    let pkt_b = build_packet(&second_nodes, &mut boxes_b, &[], 64.0, 64.0, 1.0);
    let mut val_b = unsafe { crate::abi::validate_frame_packet(&raw const pkt_b) }.expect("valid");
    sw.render_frame(ctx.prepare_render(&mut val_b).expect("prepare_render").into_software(), Some(&pal))
        .expect("frame 2");
    assert_eq!(sw.image_cache_stats().resident_bytes, 1024 * 1024);

    // Frame 3: grow the older UNPINNED handle_a from 256 KiB -> 512 KiB while rendering pkt_b
    // (which pins handle_b at 768 KiB). Without `exclude_key`, handle_a would self-evict and
    // overshoot the 1 MiB budget to 1280 KiB; with `exclude_key`, handle_a fails budget cleanly,
    // drops its stale entry, records eviction once, and keeps resident_bytes == 768 KiB <= 1 MiB.
    ctx.image_store_mut()
        .update_rgba8(handle_a, &vec![220_u8; 512 * 256 * 4], 512, 256)
        .expect("update_rgba8");
    let mut val_b2 = unsafe { crate::abi::validate_frame_packet(&raw const pkt_b) }.expect("valid");
    sw.render_frame(ctx.prepare_render(&mut val_b2).expect("prepare_render").into_software(), Some(&pal))
        .expect("frame 3");

    let stats = sw.image_cache_stats();
    assert!(
        stats.resident_bytes <= stats.budget_bytes,
        "resident_bytes {} exceeded budget_bytes {}",
        stats.resident_bytes,
        stats.budget_bytes
    );
    assert_eq!(stats.resident_bytes, 768 * 256 * 4);

    let mut evicted = [RaviaImageHandle::NONE; 4];
    let ev_count = ctx.image_store_mut().drain_evicted(&mut evicted);
    assert!(
        ev_count == 1 && evicted[0] == handle_a,
        "expected only unpinned handle_a evicted, got {:?}",
        &evicted[..ev_count]
    );
}

#[test]
fn software_leased_ffi_render_fails_before_solving_layout() {
    use crate::ffi_software::{
        ravia_software_acquire_pixels, ravia_software_create, ravia_software_destroy,
        ravia_software_release_pixels, ravia_software_render_frame,
    };

    let mut ctx = RaviaContext::new();
    let opts = RaviaSoftwareRendererOptions {
        width: 32,
        height: 32,
        preferred_format: CPU_PIXEL_FORMAT_RGBA8_PREMUL,
        flags: 0,
        max_image_cache_bytes: 0,
    };
    let mut sw_ptr: *mut std::ffi::c_void = std::ptr::null_mut();
    assert_eq!(
        unsafe { ravia_software_create(&raw const opts, &raw mut sw_ptr) },
        RaviaStatus::Ok
    );

    // Render frame 1 so the framebuffer has a valid generation to lease.
    let root = make_node(ELEMENT_KIND_CONTAINER, 32.0, 32.0);
    let nodes = [root];
    let mut boxes = [LayoutBox::default()];
    let pkt = build_packet(&nodes, &mut boxes, &[], 32.0, 32.0, 1.0);
    let pal = ThemePalette::default();
    let mut render_stats = crate::abi::RaviaRenderStats::default();
    assert_eq!(
        unsafe {
            ravia_software_render_frame(
                sw_ptr,
                &raw mut ctx,
                &raw const pkt,
                &raw const pal,
                &raw mut render_stats,
            )
        },
        RaviaStatus::Ok
    );

    let mut view = ravia_frame::abi_m14::RaviaCpuPixelBufferView {
        data_ptr: std::ptr::null(),
        byte_length: 0,
        width: 0,
        height: 0,
        stride_bytes: 0,
        pixel_format: 0,
        color_space: 0,
        generation: 0,
    };
    assert_eq!(
        unsafe { ravia_software_acquire_pixels(sw_ptr, &raw mut view) },
        RaviaStatus::Ok
    );

    // Mutate geometry on frame 2 so layout would re-solve if prepare_render ran while leased.
    let root2 = make_node(ELEMENT_KIND_CONTAINER, 24.0, 24.0);
    let nodes2 = [root2];
    let mut boxes2 = [LayoutBox::default()];
    let pkt2 = build_packet(&nodes2, &mut boxes2, &[], 32.0, 32.0, 1.0);

    let solves_before = ctx.layout_solve_count();
    let rc = unsafe {
        ravia_software_render_frame(
            sw_ptr,
            &raw mut ctx,
            &raw const pkt2,
            &raw const pal,
            &raw mut render_stats,
        )
    };
    assert_eq!(rc, RaviaStatus::RenderFailed);
    assert_eq!(
        ctx.layout_solve_count(),
        solves_before,
        "leased software render must fail before solving layout"
    );
    assert_eq!(boxes2[0], LayoutBox::default());

    assert_eq!(
        unsafe { ravia_software_release_pixels(sw_ptr) },
        RaviaStatus::Ok
    );
    assert_eq!(unsafe { ravia_software_destroy(sw_ptr) }, RaviaStatus::Ok);
}
