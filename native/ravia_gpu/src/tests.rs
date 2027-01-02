//! Standalone unit tests for `ravia_gpu`.
//!
//! Covers portable platform surface validation, macOS-private EDR predicate, and headless
//! rendering via [`PreparedRenderFrame`] with zero façade or sibling renderer dependencies.

use std::ffi::c_void;
use std::ptr;

use raw_window_handle::{RawDisplayHandle, RawWindowHandle};

use ravia_frame::abi::{
    ColorToken, Corners, Dimension, Edges, ElementNode, LayoutBox, RaviaStatus, RaviaSurfaceDesc,
    Style, ThemePalette, ValidatedFramePacket, ELEMENT_KIND_CONTAINER, LITERAL_PALETTE_SENTINEL,
    NONE_INDEX,
};
use ravia_frame::abi_surface::{
    SURFACE_KIND_ANDROID_NATIVE_WINDOW, SURFACE_KIND_CORE_ANIMATION_LAYER, SURFACE_KIND_NONE,
    SURFACE_KIND_WAYLAND, SURFACE_KIND_WIN32, SURFACE_KIND_X11,
};
use ravia_frame::abi_viewport::{
    RaviaNativeProducerArgs, PRODUCER_KIND_CLEAR, PRODUCER_KIND_NONE, PRODUCER_KIND_THREE,
};
use ravia_images::image_cache::ImageStagingStore;
use ravia_text::atlas::GlyphAtlas;

use crate::platform::{
    self, is_surface_kind_supported_on_current_target, validate_surface_desc_handles,
    validate_surface_desc_shape, SurfaceValidationError,
};
use crate::viewport_producers::make_producer;
use crate::{PreparedRenderFrame, RaviaHeadless};

fn dummy_ptr(value: usize) -> *mut c_void {
    std::ptr::without_provenance_mut(value)
}

const fn literal(rgba8: u32) -> ColorToken {
    ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: rgba8,
    }
}

const fn box_style(w: f32, h: f32, bg: ColorToken) -> Style {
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

#[test]
fn portable_platform_surface_validation_and_fake_builders_pass_without_os_sdks() {
    let valid_apple = RaviaSurfaceDesc {
        native_handle_primary: dummy_ptr(0x1000),
        native_handle_secondary: ptr::null_mut(),
        kind: SURFACE_KIND_CORE_ANIMATION_LAYER,
        present_mode: 0,
        physical_width: 320,
        physical_height: 240,
        dpi_scale: 2.0,
        flags: 0,
    };
    assert_eq!(validate_surface_desc_shape(&valid_apple), Ok(()));
    assert_eq!(
        validate_surface_desc_handles(&valid_apple).is_ok(),
        is_surface_kind_supported_on_current_target(SURFACE_KIND_CORE_ANIMATION_LAYER)
    );
    assert_eq!(
        validate_surface_desc_shape(&RaviaSurfaceDesc {
            kind: SURFACE_KIND_NONE,
            ..valid_apple
        }),
        Err(SurfaceValidationError::NoneKind)
    );

    // Apple shared handle builder + macOS-private EDR predicate.
    let layer = platform::apple::surface::build_layer_ptr(dummy_ptr(0x1000), ptr::null_mut())
        .expect("apple layer");
    assert_eq!(layer.as_ptr(), dummy_ptr(0x1000));
    assert!(platform::apple::macos::should_enable_macos_edr(
        SURFACE_KIND_CORE_ANIMATION_LAYER,
        wgpu::TextureFormat::Rgba16Float,
    ));
    assert!(!platform::apple::macos::should_enable_macos_edr(
        SURFACE_KIND_CORE_ANIMATION_LAYER,
        wgpu::TextureFormat::Bgra8Unorm,
    ));
    assert!(!platform::apple::macos::should_enable_macos_edr(
        SURFACE_KIND_ANDROID_NATIVE_WINDOW,
        wgpu::TextureFormat::Rgba16Float,
    ));

    // Sibling OS fake-boundary raw-window-handle builders compile and run portably.
    let (ad, aw) =
        platform::android::surface::build_raw_handles(dummy_ptr(0x2000), ptr::null_mut())
            .expect("android handles");
    assert!(matches!(ad, RawDisplayHandle::Android(_)));
    assert!(matches!(aw, RawWindowHandle::AndroidNdk(_)));

    let (wd, ww) =
        platform::windows::surface::build_raw_handles(dummy_ptr(0x3000), dummy_ptr(0x3008))
            .expect("win32 handles");
    assert!(matches!(wd, RawDisplayHandle::Windows(_)));
    assert!(matches!(ww, RawWindowHandle::Win32(_)));

    let (ld, lw) =
        platform::linux::surface::build_wayland_raw_handles(dummy_ptr(0x4000), dummy_ptr(0x4008))
            .expect("wayland handles");
    assert!(matches!(ld, RawDisplayHandle::Wayland(_)));
    assert!(matches!(lw, RawWindowHandle::Wayland(_)));

    let (xd, xw) =
        platform::linux::surface::build_x11_raw_handles(dummy_ptr(0x0040_0001), dummy_ptr(0x5000))
            .expect("x11 handles");
    assert!(matches!(xd, RawDisplayHandle::Xlib(_)));
    assert!(matches!(xw, RawWindowHandle::Xlib(_)));
    assert_eq!(
        validate_surface_desc_shape(&RaviaSurfaceDesc {
            kind: SURFACE_KIND_WAYLAND,
            native_handle_primary: dummy_ptr(0x4000),
            native_handle_secondary: ptr::null_mut(),
            ..valid_apple
        }),
        Err(SurfaceValidationError::NullSecondaryHandle)
    );
    assert_eq!(
        validate_surface_desc_shape(&RaviaSurfaceDesc {
            kind: SURFACE_KIND_WIN32,
            native_handle_primary: ptr::null_mut(),
            native_handle_secondary: ptr::null_mut(),
            ..valid_apple
        }),
        Err(SurfaceValidationError::NullPrimaryHandle)
    );
    assert_eq!(
        validate_surface_desc_shape(&RaviaSurfaceDesc {
            kind: SURFACE_KIND_X11,
            native_handle_primary: dummy_ptr(0x10),
            native_handle_secondary: dummy_ptr(0x20),
            ..valid_apple
        }),
        Ok(())
    );
}

#[test]
fn headless_renders_prepared_frame_without_facade_or_layout_crate() {
    let mut headless = RaviaHeadless::create(16, 16).expect("headless");
    let palette = ThemePalette::default();
    headless.set_theme(&palette);

    let nodes = [ElementNode {
        kind: ELEMENT_KIND_CONTAINER,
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
        style: box_style(16.0, 16.0, literal(0x00FF_00FF)),
    }];
    let mut boxes = [LayoutBox {
        x: 0.0,
        y: 0.0,
        width: 16.0,
        height: 16.0,
        content_width: 16.0,
        content_height: 16.0,
    }];
    let packet = ValidatedFramePacket {
        nodes: &nodes,
        utf8_bytes: &[],
        layout_boxes_out: &mut boxes,
        root_node_index: 0,
        logical_width: 16.0,
        logical_height: 16.0,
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
    };
    let mut atlas = GlyphAtlas::new();
    let mut images = ImageStagingStore::new();
    let mut rgba = vec![0_u8; 16 * 16 * 4];
    let stats = headless
        .render_rgba8(
            PreparedRenderFrame {
                packet: &packet,
                context_id: 1,
                atlas: &mut atlas,
                images: &mut images,
            },
            Some(&mut rgba),
        )
        .expect("render");
    assert!(stats.instance_count >= 1);
    assert_eq!(&rgba[0..4], &[0, 255, 0, 255]);

    // Verify producer factory directly without façade.
    let ok = RaviaNativeProducerArgs::default();
    assert!(make_producer(PRODUCER_KIND_NONE, &ok)
        .expect("none")
        .is_none());
    assert!(make_producer(PRODUCER_KIND_CLEAR, &ok)
        .expect("clear")
        .is_some());
    assert_eq!(
        make_producer(PRODUCER_KIND_THREE, &ok).err(),
        Some(RaviaStatus::InvalidArgument)
    );
}
