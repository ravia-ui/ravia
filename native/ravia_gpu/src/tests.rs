//! Standalone unit tests for `ravia_gpu`: portable platform surface validation, macOS-private
//! EDR predicate, headless rendering via [`PreparedRenderFrame`], and (under `--features three`)
//! standalone [`crate::three_producer`] ownership/attachment/rendering with zero façade compilation.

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
    #[cfg(not(feature = "three"))]
    assert_eq!(
        make_producer(PRODUCER_KIND_THREE, &ok).err(),
        Some(RaviaStatus::Unsupported)
    );
    #[cfg(feature = "three")]
    assert_eq!(
        make_producer(PRODUCER_KIND_THREE, &ok).err(),
        Some(RaviaStatus::InvalidArgument)
    );
}

#[cfg(feature = "three")]
mod three_standalone {
    use std::sync::atomic::Ordering;
    use std::sync::Arc;

    use ravia_frame::abi::{
        ElementNode, LayoutBox, RaviaStatus, ThemePalette, ValidatedFramePacket,
        ELEMENT_KIND_GPU_VIEWPORT, NONE_INDEX,
    };
    use ravia_frame::abi_viewport::{
        RaviaNativeProducerArgs, RaviaViewportOptions, PRODUCER_KIND_NONE, VIEWPORT_DEPTH_NONE,
    };
    use ravia_images::image_cache::ImageStagingStore;
    use ravia_text::atlas::GlyphAtlas;
    use ravia_three::abi::{
        RaviaThreeDrawItem, RaviaThreeFrameDesc, RaviaThreeInfo, RaviaThreeMaterialRecord,
        RaviaThreeUpload, ABI_VERSION, ATTR_INDEX, ATTR_POSITION, COLOR_SPACE_SRGB, COMPONENT_F32,
        COMPONENT_U16, DRAW_COUNT_ALL, FRAME_ALPHA, FRAME_AUTO_CLEAR, FRAME_SORT_OBJECTS,
        MATERIAL_BASIC, MAT_DEPTH_TEST, MAT_DEPTH_WRITE, MAT_VISIBLE,
    };
    use ravia_three::FrameInput;

    use super::{box_style, literal};
    use crate::three_producer::ThreeRendererShared;
    use crate::{PreparedRenderFrame, RaviaHeadless};

    const SIZE: u32 = 16;
    const QUAD: [f32; 12] = [
        -1.0, -1.0, -2.0, 1.0, -1.0, -2.0, 1.0, 1.0, -2.0, -1.0, 1.0, -2.0,
    ];
    const QUAD_INDEX: [u16; 6] = [0, 1, 2, 0, 2, 3];

    fn identity() -> [f32; 16] {
        let mut m = [0.0; 16];
        m[0] = 1.0;
        m[5] = 1.0;
        m[10] = 1.0;
        m[15] = 1.0;
        m
    }

    fn projection() -> [f32; 16] {
        let (near, far) = (0.1_f32, 10.0_f32);
        let mut m = [0.0; 16];
        m[0] = 1.0;
        m[5] = 1.0;
        m[10] = -far / (far - near);
        m[11] = -1.0;
        m[14] = -far * near / (far - near);
        m
    }

    #[test]
    #[allow(clippy::too_many_lines)]
    fn three_producer_attaches_exclusively_renders_and_releases_without_facade() {
        let shared = Arc::new(ThreeRendererShared::new());
        let mut headless = RaviaHeadless::create(SIZE, SIZE).expect("headless");
        let r = headless.renderer_mut();
        let vp_a = r
            .create_viewport(RaviaViewportOptions {
                depth_format: VIEWPORT_DEPTH_NONE,
                sample_count: 1,
                flags: 0,
                reserved: 0,
            })
            .expect("vp_a");
        let vp_b = r
            .create_viewport(RaviaViewportOptions {
                depth_format: VIEWPORT_DEPTH_NONE,
                sample_count: 1,
                flags: 0,
                reserved: 0,
            })
            .expect("vp_b");
        r.resize_viewport(vp_a, SIZE, SIZE).expect("resize a");
        r.resize_viewport(vp_b, SIZE, SIZE).expect("resize b");

        let args = RaviaNativeProducerArgs::default();
        r.attach_three_viewport_producer(vp_a, &args, Arc::clone(&shared))
            .expect("attach a");
        assert!(shared.attached.load(Ordering::Acquire));
        assert_eq!(
            r.attach_three_viewport_producer(vp_b, &args, Arc::clone(&shared)),
            Err(RaviaStatus::InvalidArgument),
            "exclusive claim must reject second viewport"
        );
        // Re-attaching the same renderer to the same viewport succeeds cleanly.
        r.attach_three_viewport_producer(vp_a, &args, Arc::clone(&shared))
            .expect("idempotent reattach");
        r.render_viewport_producer(vp_a, 1.0).expect("cache device");

        // Submit a red quad directly through `ThreeRendererShared`.
        let items = [RaviaThreeDrawItem {
            world: identity(),
            sphere: [0.0, 0.0, -2.0, 1.5],
            geometry: 1,
            material: 1,
            object_id: 1,
            flags: 1,
            draw_count: DRAW_COUNT_ALL,
            ..RaviaThreeDrawItem::default()
        }];
        let materials = [RaviaThreeMaterialRecord {
            slot: 1,
            kind: MATERIAL_BASIC,
            flags: MAT_VISIBLE | MAT_DEPTH_TEST | MAT_DEPTH_WRITE,
            color: [1.0, 0.0, 0.0, 1.0],
            version: 1,
            ..RaviaThreeMaterialRecord::default()
        }];
        let uploads = [
            RaviaThreeUpload {
                geometry: 1,
                attribute: ATTR_POSITION,
                component: COMPONENT_F32,
                item_size: 3,
                count: 4,
                version: 1,
                data: QUAD.as_ptr() as u64,
                byte_len: 48,
            },
            RaviaThreeUpload {
                geometry: 1,
                attribute: ATTR_INDEX,
                component: COMPONENT_U16,
                item_size: 1,
                count: 6,
                version: 1,
                data: QUAD_INDEX.as_ptr() as u64,
                byte_len: 12,
            },
        ];
        let mut info = RaviaThreeInfo::default();
        let desc = RaviaThreeFrameDesc {
            abi_version: ABI_VERSION,
            struct_size: std::mem::size_of::<RaviaThreeFrameDesc>() as u32,
            view: identity(),
            projection: projection(),
            clear: [0.0, 0.0, 0.0, 1.0],
            flags: FRAME_AUTO_CLEAR | FRAME_SORT_OBJECTS | FRAME_ALPHA,
            exposure: 1.0,
            output_color_space: COLOR_SPACE_SRGB,
            pixel_ratio: 1.0,
            items: items.as_ptr() as u64,
            item_count: 1,
            material_count: 1,
            materials: materials.as_ptr() as u64,
            uploads: uploads.as_ptr() as u64,
            upload_count: 2,
            info_out: std::ptr::from_mut(&mut info) as u64,
            ..RaviaThreeFrameDesc::default()
        };
        // SAFETY: All arrays in `desc` live on the stack for this call.
        let input = unsafe { FrameInput::from_raw(&desc) }.expect("frame input");
        shared
            .with_renderer(|rd| rd.submit(&input))
            .expect("submit");
        headless
            .renderer_mut()
            .render_viewport_producer(vp_a, 1.0)
            .expect("render three scene");

        // Drop our local `Arc` while attached: the producer must keep rendering via its owned `Arc`.
        let weak = Arc::downgrade(&shared);
        drop(shared);
        assert_eq!(weak.strong_count(), 1);
        headless
            .renderer_mut()
            .render_viewport_producer(vp_a, 1.0)
            .expect("render after caller handle drop");

        // Composite the viewport in `RaviaHeadless` and verify red center pixel.
        let vp_node = ElementNode {
            kind: ELEMENT_KIND_GPU_VIEWPORT,
            interaction_flags: 0,
            event_slot_id: 0,
            first_child_index: NONE_INDEX,
            next_sibling_index: NONE_INDEX,
            child_count: 0,
            text_utf8_offset: vp_a.id,
            text_utf8_length: vp_a.generation,
            component_id: 1,
            stable_key: 1,
            scroll_offset_x: 0.0,
            scroll_offset_y: 0.0,
            overlay_anchor_index: NONE_INDEX,
            style: box_style(SIZE as f32, SIZE as f32, literal(0)),
        };
        let nodes = [vp_node];
        let mut boxes = [LayoutBox {
            x: 0.0,
            y: 0.0,
            width: SIZE as f32,
            height: SIZE as f32,
            content_width: SIZE as f32,
            content_height: SIZE as f32,
        }];
        let packet = ValidatedFramePacket {
            nodes: &nodes,
            utf8_bytes: &[],
            layout_boxes_out: &mut boxes,
            root_node_index: 0,
            logical_width: SIZE as f32,
            logical_height: SIZE as f32,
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
        headless.set_theme(&ThemePalette::default());
        let mut atlas = GlyphAtlas::new();
        let mut images = ImageStagingStore::new();
        let mut rgba = vec![0_u8; (SIZE * SIZE * 4) as usize];
        headless
            .render_rgba8(
                PreparedRenderFrame {
                    packet: &packet,
                    context_id: 1,
                    atlas: &mut atlas,
                    images: &mut images,
                },
                Some(&mut rgba),
            )
            .expect("composite");
        let c = ((SIZE / 2 * SIZE + SIZE / 2) * 4) as usize;
        assert_eq!(&rgba[c..c + 4], &[255, 0, 0, 255]);

        // Detach releases the final `Arc`.
        headless
            .renderer_mut()
            .attach_viewport_producer(vp_a, PRODUCER_KIND_NONE, &args)
            .expect("detach");
        assert_eq!(weak.strong_count(), 0);
    }
}
