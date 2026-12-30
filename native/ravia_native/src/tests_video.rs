//! Unit and deterministic headless GPU tests for `M3b` `<Video>` (`NV12`/`P010`),
//! Apple `CVMetalTextureCache` zero-copy import, `<NativeHost>` hole-punching, and `aspect-video`.

use std::ptr;

use crate::abi::{
    ColorToken, Corners, Dimension, DimensionUnit, Edges, ElementNode, FramePacket, LayoutBox,
    RaviaStatus, Style, ThemePalette, ASPECT_RATIO_SQUARE, ASPECT_RATIO_VIDEO,
    ELEMENT_KIND_CONTAINER, ELEMENT_KIND_NATIVE_HOST, ELEMENT_KIND_VIDEO, IMAGE_FIT_CONTAIN,
    IMAGE_FIT_COVER, LITERAL_PALETTE_SENTINEL, NONE_INDEX, STYLE_FLAG_ASPECT_RATIO_SHIFT,
    STYLE_FLAG_IMAGE_FIT_SHIFT,
};
use crate::abi_video::{
    RaviaVideoFrameMeta, RaviaVideoHandle, RaviaVideoStats, RaviaVideoYuvPlanesDesc,
    VIDEO_COLOR_RANGE_FULL, VIDEO_COLOR_RANGE_LIMITED, VIDEO_COLOR_SPACE_AUTO,
    VIDEO_COLOR_SPACE_BT2020, VIDEO_COLOR_SPACE_BT601, VIDEO_COLOR_SPACE_BT709,
    VIDEO_FRAME_FLAG_FLIP_Y, VIDEO_PIXEL_FORMAT_NV12, VIDEO_PIXEL_FORMAT_P010, VIDEO_TRANSFER_AUTO,
    VIDEO_TRANSFER_HLG, VIDEO_TRANSFER_PQ_HDR10, VIDEO_TRANSFER_SDR,
};
use crate::ffi_video::{
    ravia_headless_video_create, ravia_headless_video_destroy, ravia_headless_video_get_stats,
    ravia_headless_video_import_android_hardware_buffer,
    ravia_headless_video_import_apple_pixel_buffer, ravia_headless_video_purge,
    ravia_headless_video_set_budget, ravia_headless_video_submit_yuv_planes,
    ravia_surface_set_transparent_swapchain,
};
use crate::gpu::RaviaHeadless;
use crate::layout::RaviaContext;

fn dim_px(v: f32) -> Dimension {
    Dimension {
        unit: DimensionUnit::Pixels as u32,
        value: v,
    }
}

fn dim_auto() -> Dimension {
    Dimension {
        unit: DimensionUnit::Auto as u32,
        value: 0.0,
    }
}

fn literal_color(rgba8: u32) -> ColorToken {
    ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: rgba8,
    }
}

fn default_style() -> Style {
    Style {
        direction: 1,
        justify_content: 0,
        align_items: 0,
        flex_wrap: 0,
        position: 0,
        overflow: 0,
        font_weight: 400,
        width: dim_auto(),
        height: dim_auto(),
        min_width: dim_auto(),
        min_height: dim_auto(),
        max_width: dim_auto(),
        max_height: dim_auto(),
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
        flex_basis: dim_auto(),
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
            palette_index: 0,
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

fn make_node(kind: u8, style: Style) -> ElementNode {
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

fn render_nodes_rgba(
    headless: &mut RaviaHeadless,
    ctx: &mut RaviaContext,
    nodes: &[ElementNode],
    width: u32,
    height: u32,
) -> Vec<u8> {
    let mut boxes = vec![LayoutBox::default(); nodes.len()];
    let raw_packet = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: nodes.len() as u32,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: width as f32,
        logical_height: height as f32,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let mut packet =
        unsafe { crate::abi::validate_frame_packet(&raw const raw_packet).expect("valid") };
    let mut rgba = vec![0_u8; (width * height * 4) as usize];
    headless
        .render_rgba8(ctx.prepare_render(&mut packet).expect("prepare_render").into_gpu(), Some(&mut rgba))
        .expect("render ok");
    rgba
}

fn pixel_at(rgba: &[u8], width: u32, x: u32, y: u32) -> [u8; 4] {
    let i = ((y * width + x) * 4) as usize;
    [rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]]
}

fn make_solid_nv12(w: u32, h: u32, y_val: u8, u_val: u8, v_val: u8) -> (Vec<u8>, Vec<u8>) {
    let y_plane = vec![y_val; (w * h) as usize];
    let uv_w = w.div_ceil(2);
    let uv_h = h.div_ceil(2);
    let mut uv_plane = vec![0_u8; (uv_w * uv_h * 2) as usize];
    for pair in uv_plane.chunks_exact_mut(2) {
        pair[0] = u_val;
        pair[1] = v_val;
    }
    (y_plane, uv_plane)
}

fn make_solid_p010(w: u32, h: u32, y10: u16, u10: u16, v10: u16) -> (Vec<u8>, Vec<u8>) {
    let luma_le = (y10 << 6).to_le_bytes();
    let chroma_blue = (u10 << 6).to_le_bytes();
    let chroma_red = (v10 << 6).to_le_bytes();
    let mut y_plane = vec![0_u8; (w * h * 2) as usize];
    for px in y_plane.chunks_exact_mut(2) {
        px.copy_from_slice(&luma_le);
    }
    let uv_w = w.div_ceil(2);
    let uv_h = h.div_ceil(2);
    let mut uv_plane = vec![0_u8; (uv_w * uv_h * 4) as usize];
    for pair in uv_plane.chunks_exact_mut(4) {
        pair[0..2].copy_from_slice(&chroma_blue);
        pair[2..4].copy_from_slice(&chroma_red);
    }
    (y_plane, uv_plane)
}

#[test]
fn aspect_video_and_square_layout_ratios() {
    let mut ctx = RaviaContext::new();
    let mut root_style = default_style();
    root_style.width = dim_px(320.0);
    root_style.height = dim_px(400.0);

    let mut vid_style = default_style();
    vid_style.width = dim_px(320.0);
    vid_style.flags = u32::from(ASPECT_RATIO_VIDEO) << STYLE_FLAG_ASPECT_RATIO_SHIFT;

    let mut sq_style = default_style();
    sq_style.width = dim_px(100.0);
    sq_style.flags = u32::from(ASPECT_RATIO_SQUARE) << STYLE_FLAG_ASPECT_RATIO_SHIFT;

    let mut root = make_node(ELEMENT_KIND_CONTAINER, root_style);
    root.first_child_index = 1;
    root.child_count = 2;

    let mut vid = make_node(ELEMENT_KIND_VIDEO, vid_style);
    vid.next_sibling_index = 2;
    let sq = make_node(ELEMENT_KIND_NATIVE_HOST, sq_style);

    let nodes = [root, vid, sq];
    let mut boxes = vec![LayoutBox::default(); nodes.len()];
    let raw_packet = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: ptr::null(),
        visual_effects: std::ptr::null(),
        node_count: nodes.len() as u32,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: 320.0,
        logical_height: 400.0,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let mut packet =
        unsafe { crate::abi::validate_frame_packet(&raw const raw_packet).expect("valid") };
    ctx.compute_layout(&mut packet).expect("layout ok");

    assert!((boxes[1].width - 320.0).abs() < 0.01);
    assert!((boxes[1].height - 180.0).abs() < 0.05);
    assert!((boxes[2].width - 100.0).abs() < 0.01);
    assert!((boxes[2].height - 100.0).abs() < 0.01);
}

#[test]
fn nv12_bt709_bt601_full_range_and_rounded_border_pixels() {
    let mut headless = RaviaHeadless::create(64, 64).expect("headless ok");
    let mut ctx = RaviaContext::new();
    let handle = headless
        .renderer_mut()
        .create_video()
        .expect("create video");

    // Limited-range BT.709 pure red: Y = 16 + 0.2126 * 219 = 63, Cb = 128 - 0.1146 * 224 = 102, Cr = 128 + 0.5 * 224 = 240.
    let (y_plane, uv_plane) = make_solid_nv12(32, 32, 63, 102, 240);
    let meta = RaviaVideoFrameMeta {
        width: 32,
        height: 32,
        pixel_format: VIDEO_PIXEL_FORMAT_NV12,
        color_space: VIDEO_COLOR_SPACE_BT709,
        color_range: VIDEO_COLOR_RANGE_LIMITED,
        transfer_fn: VIDEO_TRANSFER_SDR,
        flags: 0,
        reserved: 0,
    };
    headless
        .renderer_mut()
        .submit_video_yuv_planes(handle, meta, &y_plane, &uv_plane, 32, 32)
        .expect("submit nv12");

    let mut style = default_style();
    style.width = dim_px(64.0);
    style.height = dim_px(64.0);
    style.border_width = 2.0;
    style.border_color = literal_color(0x00FF_00FF); // Bright green deferred border
    style.border_radius = Corners {
        top_left: 12.0,
        top_right: 12.0,
        bottom_right: 12.0,
        bottom_left: 12.0,
    };
    let mut node = make_node(ELEMENT_KIND_VIDEO, style);
    node.text_utf8_offset = handle.id;
    node.text_utf8_length = handle.generation;

    let rgba = render_nodes_rgba(&mut headless, &mut ctx, &[node], 64, 64);
    let center = pixel_at(&rgba, 64, 32, 32);
    assert!(
        center[0] >= 245 && center[1] <= 10 && center[2] <= 10 && center[3] == 255,
        "red got {center:?}"
    );
    // Top-left corner outside radius=12 must be transparent.
    assert_eq!(pixel_at(&rgba, 64, 0, 0)[3], 0);
    // Top-middle deferred border at y=0, x=32 must be green.
    let border_px = pixel_at(&rgba, 64, 32, 0);
    assert!(
        border_px[1] >= 240 && border_px[0] <= 15,
        "border got {border_px:?}"
    );

    // Full-range BT.601 pure green: Y = 150, Cb = 44, Cr = 21.
    let (y_g, uv_g) = make_solid_nv12(32, 32, 150, 44, 21);
    let meta_g = RaviaVideoFrameMeta {
        width: 32,
        height: 32,
        pixel_format: VIDEO_PIXEL_FORMAT_NV12,
        color_space: VIDEO_COLOR_SPACE_BT601,
        color_range: VIDEO_COLOR_RANGE_FULL,
        transfer_fn: VIDEO_TRANSFER_SDR,
        flags: VIDEO_FRAME_FLAG_FLIP_Y,
        reserved: 0,
    };
    headless
        .renderer_mut()
        .submit_video_yuv_planes(handle, meta_g, &y_g, &uv_g, 32, 32)
        .expect("submit bt601");
    let rgba_g = render_nodes_rgba(&mut headless, &mut ctx, &[node], 64, 64);
    let cg = pixel_at(&rgba_g, 64, 32, 32);
    assert!(
        cg[1] >= 245 && cg[0] <= 10 && cg[2] <= 10,
        "green got {cg:?}"
    );
}

#[test]
fn p010_sdr_pq_hdr10_and_hlg_render_cleanly() {
    let mut headless = RaviaHeadless::create(32, 32).expect("headless ok");
    let mut ctx = RaviaContext::new();
    let handle = headless
        .renderer_mut()
        .create_video()
        .expect("create video");

    // Mid-gray 10-bit limited range (Y=512, U=512, V=512) under PQ HDR10 & HLG + BT.2020.
    let (y_plane, uv_plane) = make_solid_p010(16, 16, 512, 512, 512);
    for transfer in [
        VIDEO_TRANSFER_SDR,
        VIDEO_TRANSFER_PQ_HDR10,
        VIDEO_TRANSFER_HLG,
    ] {
        let meta = RaviaVideoFrameMeta {
            width: 16,
            height: 16,
            pixel_format: VIDEO_PIXEL_FORMAT_P010,
            color_space: VIDEO_COLOR_SPACE_BT2020,
            color_range: VIDEO_COLOR_RANGE_LIMITED,
            transfer_fn: transfer,
            flags: 0,
            reserved: 0,
        };
        headless
            .renderer_mut()
            .submit_video_yuv_planes(handle, meta, &y_plane, &uv_plane, 32, 32)
            .expect("submit p010");

        let mut style = default_style();
        style.width = dim_px(32.0);
        style.height = dim_px(32.0);
        let mut node = make_node(ELEMENT_KIND_VIDEO, style);
        node.text_utf8_offset = handle.id;
        node.text_utf8_length = handle.generation;

        let rgba = render_nodes_rgba(&mut headless, &mut ctx, &[node], 32, 32);
        let px = pixel_at(&rgba, 32, 16, 16);
        assert_eq!(px[3], 255);
        assert!(
            px[0] > 40 && px[1] > 40 && px[2] > 40,
            "transfer {transfer} got {px:?}"
        );
        assert!((i32::from(px[0]) - i32::from(px[1])).abs() <= 4);
    }
}

#[test]
fn native_host_punches_transparent_hole_and_composites_overlay_on_top() {
    let mut headless = RaviaHeadless::create(64, 64).expect("headless ok");
    let mut ctx = RaviaContext::new();

    // Opaque dark-blue root background (64x64)
    let mut root_style = default_style();
    root_style.width = dim_px(64.0);
    root_style.height = dim_px(64.0);
    root_style.background = literal_color(0x1020_40FF);
    let mut root = make_node(ELEMENT_KIND_CONTAINER, root_style);
    root.first_child_index = 1;
    root.child_count = 1;

    // Centered NativeHost (40x40 at 12,12) punching an alpha=0 hole with a 2px white border
    let mut host_style = default_style();
    host_style.position = 1; // Absolute
    host_style.inset = Edges {
        top: 12.0,
        left: 12.0,
        right: f32::NAN,
        bottom: f32::NAN,
    };
    host_style.width = dim_px(40.0);
    host_style.height = dim_px(40.0);
    host_style.border_width = 2.0;
    host_style.border_color = literal_color(0xFFFF_FFFF);
    let mut host = make_node(ELEMENT_KIND_NATIVE_HOST, host_style);
    host.text_utf8_offset = 1;
    host.first_child_index = 2;
    host.child_count = 1;

    // Semi-transparent red .ravia HUD overlay child (10x10 at top-left inside NativeHost)
    let mut hud_style = default_style();
    hud_style.width = dim_px(10.0);
    hud_style.height = dim_px(10.0);
    hud_style.background = literal_color(0xFF00_0080); // 50% red
    let hud = make_node(ELEMENT_KIND_CONTAINER, hud_style);

    let rgba = render_nodes_rgba(&mut headless, &mut ctx, &[root, host, hud], 64, 64);

    // Exterior root pixel stays opaque dark blue.
    assert_eq!(pixel_at(&rgba, 64, 2, 2), [0x10, 0x20, 0x40, 0xFF]);
    // Punched interior pixel (not covered by HUD) must be completely transparent `(0,0,0,0)`.
    assert_eq!(pixel_at(&rgba, 64, 40, 40), [0, 0, 0, 0]);
    // Deferred white border at top edge of NativeHost (x=32, y=12) must remain visible.
    let b = pixel_at(&rgba, 64, 32, 12);
    assert!(
        b[0] >= 250 && b[1] >= 250 && b[2] >= 250 && b[3] == 255,
        "border got {b:?}"
    );
    // Semi-transparent red HUD child at (16, 16) over punched hole outputs premultiplied red (~128, 0, 0, 128).
    let h = pixel_at(&rgba, 64, 16, 16);
    assert!(
        h[0] >= 120 && h[0] <= 136 && h[1] == 0 && h[2] == 0 && h[3] >= 124 && h[3] <= 132,
        "hud got {h:?}"
    );
}

#[test]
#[allow(clippy::too_many_lines)]
fn video_budget_purge_invalidation_and_ffi_guards() {
    let mut headless = RaviaHeadless::create(32, 32).expect("headless ok");
    let mut ctx = RaviaContext::new();
    let hd_ptr: *mut RaviaHeadless = &raw mut headless;

    // Null pointer FFI guards
    assert_eq!(
        unsafe { ravia_surface_set_transparent_swapchain(ptr::null_mut(), 1) },
        RaviaStatus::NullPointer
    );
    assert_eq!(
        unsafe { ravia_headless_video_create(ptr::null_mut(), ptr::null_mut()) },
        RaviaStatus::NullPointer
    );

    let mut handle = RaviaVideoHandle::NONE;
    assert_eq!(
        unsafe { ravia_headless_video_create(hd_ptr, &raw mut handle) },
        RaviaStatus::Ok
    );
    assert!(handle.is_valid());

    // Android AHB stub validates handle & null and returns UnsupportedFormat
    assert_eq!(
        unsafe { ravia_headless_video_import_android_hardware_buffer(hd_ptr, handle, ptr::null()) },
        RaviaStatus::NullPointer
    );
    let dummy = 1_u8;
    assert_eq!(
        unsafe {
            ravia_headless_video_import_android_hardware_buffer(
                hd_ptr,
                handle,
                (&raw const dummy).cast(),
            )
        },
        RaviaStatus::UnsupportedFormat
    );

    // Budget enforcement: set 4 KiB cap, try to submit 128x128 NV12 (~24 KiB) -> BudgetExceeded
    assert_eq!(
        unsafe { ravia_headless_video_set_budget(hd_ptr, 4096) },
        RaviaStatus::Ok
    );
    let (big_y, big_uv) = make_solid_nv12(128, 128, 128, 128, 128);
    let big_desc = RaviaVideoYuvPlanesDesc {
        meta: RaviaVideoFrameMeta {
            width: 128,
            height: 128,
            pixel_format: VIDEO_PIXEL_FORMAT_NV12,
            color_space: VIDEO_COLOR_SPACE_AUTO,
            color_range: VIDEO_COLOR_RANGE_LIMITED,
            transfer_fn: VIDEO_TRANSFER_AUTO,
            flags: 0,
            reserved: 0,
        },
        y_ptr: big_y.as_ptr(),
        uv_ptr: big_uv.as_ptr(),
        y_stride_bytes: 128,
        uv_stride_bytes: 128,
        y_byte_len: big_y.len() as u32,
        uv_byte_len: big_uv.len() as u32,
    };
    assert_eq!(
        unsafe { ravia_headless_video_submit_yuv_planes(hd_ptr, handle, &raw const big_desc) },
        RaviaStatus::BudgetExceeded
    );

    // Raise budget, submit, verify stats & cached invalidation on empty -> populated and purge
    assert_eq!(
        unsafe { ravia_headless_video_set_budget(hd_ptr, 1024 * 1024) },
        RaviaStatus::Ok
    );
    let mut style = default_style();
    style.width = dim_px(32.0);
    style.height = dim_px(32.0);
    style.flags = u32::from(IMAGE_FIT_COVER) << STYLE_FLAG_IMAGE_FIT_SHIFT;
    let mut node = make_node(ELEMENT_KIND_VIDEO, style);
    node.text_utf8_offset = handle.id;
    node.text_utf8_length = handle.generation;
    let _ = render_nodes_rgba(&mut headless, &mut ctx, &[node], 32, 32);

    assert_eq!(
        unsafe { ravia_headless_video_submit_yuv_planes(hd_ptr, handle, &raw const big_desc) },
        RaviaStatus::Ok
    );
    // Empty -> populated must invalidate cached frame so next redraw re-emits video batch.
    assert_eq!(
        headless.set_theme_and_redraw_rgba8(&ThemePalette::default(), None),
        Err(RaviaStatus::CacheInvalidated)
    );
    let _ = render_nodes_rgba(&mut headless, &mut ctx, &[node], 32, 32);
    // Steady-state same-size frame submission keeps cached frame valid!
    assert_eq!(
        unsafe { ravia_headless_video_submit_yuv_planes(hd_ptr, handle, &raw const big_desc) },
        RaviaStatus::Ok
    );
    assert!(headless
        .set_theme_and_redraw_rgba8(&ThemePalette::default(), None)
        .is_ok());

    // Stats check
    let mut stats = RaviaVideoStats::default();
    assert_eq!(
        unsafe { ravia_headless_video_get_stats(hd_ptr, &raw mut stats) },
        RaviaStatus::Ok
    );
    assert_eq!(stats.active_video_count, 1);
    assert_eq!(stats.resident_frame_count, 1);
    assert!(stats.resident_bytes > 0);

    // Purge frees GPU memory while preserving logical handle
    assert_eq!(
        unsafe { ravia_headless_video_purge(hd_ptr, 1) },
        RaviaStatus::Ok
    );
    assert_eq!(
        unsafe { ravia_headless_video_get_stats(hd_ptr, &raw mut stats) },
        RaviaStatus::Ok
    );
    assert_eq!(stats.active_video_count, 1);
    assert_eq!(stats.resident_frame_count, 0);
    assert_eq!(stats.resident_bytes, 0);

    // Destroy & stale handle check
    assert_eq!(
        unsafe { ravia_headless_video_destroy(hd_ptr, handle) },
        RaviaStatus::Ok
    );
    assert_eq!(
        unsafe { ravia_headless_video_destroy(hd_ptr, handle) },
        RaviaStatus::InvalidHandle
    );

    // Non-null check for apple import with invalid handle
    assert_eq!(
        unsafe {
            ravia_headless_video_import_apple_pixel_buffer(hd_ptr, handle, ptr::null(), ptr::null())
        },
        RaviaStatus::InvalidHandle
    );
}

#[test]
fn select_swapchain_alpha_mode_matches_platform_contract() {
    use crate::gpu::select_swapchain_alpha_mode;

    assert_eq!(
        select_swapchain_alpha_mode(
            &[
                wgpu::CompositeAlphaMode::Opaque,
                wgpu::CompositeAlphaMode::PostMultiplied
            ],
            false
        ),
        Ok(wgpu::CompositeAlphaMode::Opaque)
    );

    #[cfg(target_vendor = "apple")]
    {
        assert_eq!(
            select_swapchain_alpha_mode(
                &[
                    wgpu::CompositeAlphaMode::Opaque,
                    wgpu::CompositeAlphaMode::PostMultiplied
                ],
                true
            ),
            Ok(wgpu::CompositeAlphaMode::PostMultiplied)
        );
        assert_eq!(
            select_swapchain_alpha_mode(&[wgpu::CompositeAlphaMode::Opaque], true),
            Err(RaviaStatus::UnsupportedFormat)
        );
    }

    #[cfg(not(target_vendor = "apple"))]
    {
        assert_eq!(
            select_swapchain_alpha_mode(
                &[
                    wgpu::CompositeAlphaMode::Opaque,
                    wgpu::CompositeAlphaMode::PreMultiplied
                ],
                true
            ),
            Ok(wgpu::CompositeAlphaMode::PreMultiplied)
        );
        assert_eq!(
            select_swapchain_alpha_mode(&[wgpu::CompositeAlphaMode::Opaque], true),
            Err(RaviaStatus::UnsupportedFormat)
        );
    }
}

#[test]
fn video_object_contain_letterboxes_inside_square_box() {
    let mut headless = RaviaHeadless::create(64, 64).expect("headless ok");
    let mut ctx = RaviaContext::new();
    let handle = headless
        .renderer_mut()
        .create_video()
        .expect("create video");

    // 32x16 wide video fitted with `object-contain` inside 64x64 box -> occupies y=[16..48], top/bottom stay black bg.
    let (y_plane, uv_plane) = make_solid_nv12(32, 16, 235, 128, 128); // White
    let meta = RaviaVideoFrameMeta {
        width: 32,
        height: 16,
        pixel_format: VIDEO_PIXEL_FORMAT_NV12,
        color_space: VIDEO_COLOR_SPACE_BT709,
        color_range: VIDEO_COLOR_RANGE_LIMITED,
        transfer_fn: VIDEO_TRANSFER_SDR,
        flags: 0,
        reserved: 0,
    };
    headless
        .renderer_mut()
        .submit_video_yuv_planes(handle, meta, &y_plane, &uv_plane, 32, 32)
        .expect("submit");

    let mut style = default_style();
    style.width = dim_px(64.0);
    style.height = dim_px(64.0);
    style.background = literal_color(0x0000_00FF);
    style.flags = u32::from(IMAGE_FIT_CONTAIN) << STYLE_FLAG_IMAGE_FIT_SHIFT;
    let mut node = make_node(ELEMENT_KIND_VIDEO, style);
    node.text_utf8_offset = handle.id;
    node.text_utf8_length = handle.generation;

    let rgba = render_nodes_rgba(&mut headless, &mut ctx, &[node], 64, 64);
    assert_eq!(pixel_at(&rgba, 64, 32, 4), [0, 0, 0, 255]); // Top letterbox bar
    assert!(pixel_at(&rgba, 64, 32, 32)[0] >= 250); // Center white video
}

#[cfg(target_vendor = "apple")]
mod apple_cvpixelbuffer_tests {
    use super::*;
    use std::ffi::c_void;

    use crate::gpu::video_metal::{
        K_CV_PIXEL_FORMAT_420F, K_CV_PIXEL_FORMAT_420V, K_CV_PIXEL_FORMAT_X420,
    };

    type CFAllocatorRef = *const c_void;
    type CFDictionaryRef = *const c_void;
    type CFStringRef = *const c_void;
    type CFTypeRef = *const c_void;
    type CVPixelBufferRef = *mut c_void;

    const K_CV_ATTACHMENT_MODE_SHOULD_PROPAGATE: u32 = 1;
    const K_CV_PIXEL_FORMAT_32BGRA: u32 = 0x4247_5241;

    extern "C" {
        static kCFAllocatorDefault: CFAllocatorRef;
        static kCFBooleanTrue: CFTypeRef;
        static kCFTypeDictionaryKeyCallBacks: c_void;
        static kCFTypeDictionaryValueCallBacks: c_void;
        static kCVPixelBufferMetalCompatibilityKey: CFStringRef;
        static kCVPixelBufferIOSurfacePropertiesKey: CFStringRef;
        static kCVImageBufferYCbCrMatrixKey: CFStringRef;
        static kCVImageBufferYCbCrMatrix_ITU_R_709_2: CFStringRef;
        static kCVImageBufferYCbCrMatrix_ITU_R_2020: CFStringRef;
        static kCVImageBufferTransferFunctionKey: CFStringRef;
        static kCVImageBufferTransferFunction_SMPTE_ST_2084_PQ: CFStringRef;

        fn CFDictionaryCreate(
            allocator: CFAllocatorRef,
            keys: *const *const c_void,
            values: *const *const c_void,
            num_values: isize,
            key_callbacks: *const c_void,
            value_callbacks: *const c_void,
        ) -> CFDictionaryRef;
        fn CFRelease(cf: CFTypeRef);

        fn CVPixelBufferCreate(
            allocator: CFAllocatorRef,
            width: usize,
            height: usize,
            pixel_format_type: u32,
            pixel_buffer_attributes: CFDictionaryRef,
            pixel_buffer_out: *mut CVPixelBufferRef,
        ) -> i32;
        fn CVPixelBufferLockBaseAddress(pb: CVPixelBufferRef, lock_flags: u64) -> i32;
        fn CVPixelBufferUnlockBaseAddress(pb: CVPixelBufferRef, unlock_flags: u64) -> i32;
        fn CVPixelBufferGetBaseAddressOfPlane(pb: CVPixelBufferRef, plane_idx: usize) -> *mut u8;
        fn CVPixelBufferGetBytesPerRowOfPlane(pb: CVPixelBufferRef, plane_idx: usize) -> usize;
        fn CVBufferSetAttachment(
            buffer: CVPixelBufferRef,
            key: CFStringRef,
            value: CFTypeRef,
            attachment_mode: u32,
        );
        fn CVBufferRelease(buffer: *const c_void);
    }

    fn create_iosurface_pixel_buffer(width: usize, height: usize, fourcc: u32) -> CVPixelBufferRef {
        unsafe {
            let empty_dict = CFDictionaryCreate(
                kCFAllocatorDefault,
                ptr::null(),
                ptr::null(),
                0,
                &raw const kCFTypeDictionaryKeyCallBacks,
                &raw const kCFTypeDictionaryValueCallBacks,
            );
            let keys = [
                kCVPixelBufferMetalCompatibilityKey,
                kCVPixelBufferIOSurfacePropertiesKey,
            ];
            let vals = [kCFBooleanTrue, empty_dict];
            let attrs = CFDictionaryCreate(
                kCFAllocatorDefault,
                keys.as_ptr(),
                vals.as_ptr(),
                2,
                &raw const kCFTypeDictionaryKeyCallBacks,
                &raw const kCFTypeDictionaryValueCallBacks,
            );
            let mut pb: CVPixelBufferRef = ptr::null_mut();
            let rc = CVPixelBufferCreate(
                kCFAllocatorDefault,
                width,
                height,
                fourcc,
                attrs,
                &raw mut pb,
            );
            CFRelease(attrs);
            CFRelease(empty_dict);
            assert_eq!(rc, 0, "CVPixelBufferCreate failed for fourcc={fourcc:#x}");
            assert!(!pb.is_null());
            pb
        }
    }

    #[test]
    #[allow(clippy::too_many_lines)]
    fn apple_zero_copy_cvpixelbuffer_nv12_and_p010_import_and_autodetect() {
        let mut headless = RaviaHeadless::create(32, 32).expect("headless ok");
        let mut ctx = RaviaContext::new();
        let handle = headless
            .renderer_mut()
            .create_video()
            .expect("create video");

        // 1. NV12 '420v' pure blue with explicit BT.709 attachment (auto-detected).
        let pb_nv12 = create_iosurface_pixel_buffer(32, 32, K_CV_PIXEL_FORMAT_420V);
        unsafe {
            CVBufferSetAttachment(
                pb_nv12,
                kCVImageBufferYCbCrMatrixKey,
                kCVImageBufferYCbCrMatrix_ITU_R_709_2,
                K_CV_ATTACHMENT_MODE_SHOULD_PROPAGATE,
            );
            assert_eq!(CVPixelBufferLockBaseAddress(pb_nv12, 0), 0);
            // Limited BT.709 pure blue: Y = 16 + 0.0722 * 219 = 32, Cb = 240, Cr = 118
            let y_ptr = CVPixelBufferGetBaseAddressOfPlane(pb_nv12, 0);
            let y_stride = CVPixelBufferGetBytesPerRowOfPlane(pb_nv12, 0);
            for row in 0..32 {
                ptr::write_bytes(y_ptr.add(row * y_stride), 32, 32);
            }
            let uv_ptr = CVPixelBufferGetBaseAddressOfPlane(pb_nv12, 1);
            let uv_stride = CVPixelBufferGetBytesPerRowOfPlane(pb_nv12, 1);
            for row in 0..16 {
                let r = uv_ptr.add(row * uv_stride);
                for col in 0..16 {
                    *r.add(col * 2) = 240;
                    *r.add(col * 2 + 1) = 118;
                }
            }
            assert_eq!(CVPixelBufferUnlockBaseAddress(pb_nv12, 0), 0);

            headless
                .renderer_mut()
                .import_apple_pixel_buffer(handle, pb_nv12.cast_const(), None)
                .expect("zero-copy NV12 import ok");
            // Release caller ref immediately — Rust must have retained its own ref safely.
            CVBufferRelease(pb_nv12.cast_const());
        }

        let mut style = default_style();
        style.width = dim_px(32.0);
        style.height = dim_px(32.0);
        let mut node = make_node(ELEMENT_KIND_VIDEO, style);
        node.text_utf8_offset = handle.id;
        node.text_utf8_length = handle.generation;

        let rgba = render_nodes_rgba(&mut headless, &mut ctx, &[node], 32, 32);
        let px = pixel_at(&rgba, 32, 16, 16);
        assert!(
            px[2] >= 245 && px[0] <= 12 && px[1] <= 12 && px[3] == 255,
            "blue got {px:?}"
        );
        assert_eq!(headless.renderer().video_stats().zero_copy_import_count, 1);

        // 2. Full-range NV12 '420f' replacement exercises retirement queue.
        let pb_full = create_iosurface_pixel_buffer(32, 32, K_CV_PIXEL_FORMAT_420F);
        unsafe {
            assert_eq!(CVPixelBufferLockBaseAddress(pb_full, 0), 0);
            let y_ptr = CVPixelBufferGetBaseAddressOfPlane(pb_full, 0);
            let y_stride = CVPixelBufferGetBytesPerRowOfPlane(pb_full, 0);
            for row in 0..32 {
                ptr::write_bytes(y_ptr.add(row * y_stride), 255, 32);
            }
            let uv_ptr = CVPixelBufferGetBaseAddressOfPlane(pb_full, 1);
            let uv_stride = CVPixelBufferGetBytesPerRowOfPlane(pb_full, 1);
            for row in 0..16 {
                ptr::write_bytes(uv_ptr.add(row * uv_stride), 128, 32);
            }
            assert_eq!(CVPixelBufferUnlockBaseAddress(pb_full, 0), 0);
            headless
                .renderer_mut()
                .import_apple_pixel_buffer(handle, pb_full.cast_const(), None)
                .expect("zero-copy 420f import ok");
            CVBufferRelease(pb_full.cast_const());
        }
        let rgba_w = render_nodes_rgba(&mut headless, &mut ctx, &[node], 32, 32);
        let pw = pixel_at(&rgba_w, 32, 16, 16);
        assert!(
            pw[0] >= 250 && pw[1] >= 250 && pw[2] >= 250,
            "white got {pw:?}"
        );

        // 3. 10-bit P010 'x420' with BT.2020 + PQ HDR10 attachments (auto-detected).
        let pb_p010 = create_iosurface_pixel_buffer(32, 32, K_CV_PIXEL_FORMAT_X420);
        unsafe {
            CVBufferSetAttachment(
                pb_p010,
                kCVImageBufferYCbCrMatrixKey,
                kCVImageBufferYCbCrMatrix_ITU_R_2020,
                K_CV_ATTACHMENT_MODE_SHOULD_PROPAGATE,
            );
            CVBufferSetAttachment(
                pb_p010,
                kCVImageBufferTransferFunctionKey,
                kCVImageBufferTransferFunction_SMPTE_ST_2084_PQ,
                K_CV_ATTACHMENT_MODE_SHOULD_PROPAGATE,
            );
            assert_eq!(CVPixelBufferLockBaseAddress(pb_p010, 0), 0);
            let y_ptr = CVPixelBufferGetBaseAddressOfPlane(pb_p010, 0);
            let y_stride = CVPixelBufferGetBytesPerRowOfPlane(pb_p010, 0);
            let y16 = (512_u16 << 6).to_le_bytes();
            for row in 0..32 {
                let r = y_ptr.add(row * y_stride);
                for col in 0..32 {
                    *r.add(col * 2) = y16[0];
                    *r.add(col * 2 + 1) = y16[1];
                }
            }
            let uv_ptr = CVPixelBufferGetBaseAddressOfPlane(pb_p010, 1);
            let uv_stride = CVPixelBufferGetBytesPerRowOfPlane(pb_p010, 1);
            for row in 0..16 {
                let r = uv_ptr.add(row * uv_stride);
                for col in 0..32 {
                    *r.add(col * 2) = y16[0];
                    *r.add(col * 2 + 1) = y16[1];
                }
            }
            assert_eq!(CVPixelBufferUnlockBaseAddress(pb_p010, 0), 0);
            headless
                .renderer_mut()
                .import_apple_pixel_buffer(handle, pb_p010.cast_const(), None)
                .expect("zero-copy P010 import ok");
            CVBufferRelease(pb_p010.cast_const());
        }
        let rgba_hdr = render_nodes_rgba(&mut headless, &mut ctx, &[node], 32, 32);
        let ph = pixel_at(&rgba_hdr, 32, 16, 16);
        assert!(
            ph[0] > 40 && ph[1] > 40 && ph[2] > 40 && ph[3] == 255,
            "hdr got {ph:?}"
        );
        assert_eq!(headless.renderer().video_stats().zero_copy_import_count, 3);

        // 4. Unsupported BGRA format cleanly rejected without crashing.
        let pb_bgra = create_iosurface_pixel_buffer(16, 16, K_CV_PIXEL_FORMAT_32BGRA);
        let res = unsafe {
            headless
                .renderer_mut()
                .import_apple_pixel_buffer(handle, pb_bgra.cast_const(), None)
        };
        unsafe { CVBufferRelease(pb_bgra.cast_const()) };
        assert_eq!(res, Err(RaviaStatus::UnsupportedFormat));

        // 5. Purge & destroy drain retired frames cleanly.
        headless.renderer_mut().purge_videos(true);
        headless
            .renderer_mut()
            .destroy_video(handle)
            .expect("destroy ok");
    }
}
