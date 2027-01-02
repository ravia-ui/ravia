//! Façade Three viewport adapter lifecycle, pipeline-compile memory reclamation, and 2D
//! lazy-initialization tests.

use std::sync::atomic::Ordering;
use std::sync::Arc;

use ravia_three::abi::{
    RaviaThreeDrawItem, RaviaThreeFrameDesc, RaviaThreeInfo, RaviaThreeMaterialRecord,
    RaviaThreeUpload, ABI_VERSION, ATTR_INDEX, ATTR_POSITION, COLOR_SPACE_SRGB, COMPONENT_F32,
    COMPONENT_U16, DRAW_COUNT_ALL, FRAME_ALPHA, FRAME_AUTO_CLEAR, FRAME_SORT_OBJECTS,
    MATERIAL_BASIC, MAT_DEPTH_TEST, MAT_DEPTH_WRITE, MAT_VISIBLE,
};
use ravia_three::FrameInput;

use crate::abi::{
    ColorToken, Corners, Dimension, Edges, ElementNode, LayoutBox, RaviaStatus, Style,
    ThemePalette, ValidatedFramePacket, ELEMENT_KIND_CONTAINER, ELEMENT_KIND_GPU_VIEWPORT,
    LITERAL_PALETTE_SENTINEL, NONE_INDEX,
};
use crate::abi_m14::{
    is_software_renderer_compiled, RaviaNativeRendererCapabilities,
    NATIVE_RENDERER_CAP_SOFTWARE_COMPILED,
};
use crate::abi_viewport::{
    RaviaNativeProducerArgs, RaviaViewportHandle, RaviaViewportOptions, PRODUCER_KIND_NONE,
    VIEWPORT_DEPTH_NONE,
};
use crate::ffi_software::ravia_renderer_query_capabilities;
use crate::gpu::viewport_producers::{ViewportProducerFrame, ViewportTargets};
use crate::gpu::{PreparedRenderFrame, RaviaHeadless};
use crate::image_cache::ImageStagingStore;
use crate::three_producer::{attach, make, ThreeRendererShared};

const SIZE: u32 = 16;
const QUAD: [f32; 12] = [
    -1.0, -1.0, -2.0, 1.0, -1.0, -2.0, 1.0, 1.0, -2.0, -1.0, 1.0, -2.0,
];
const QUAD_INDEX: [u16; 6] = [0, 1, 2, 0, 2, 3];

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

fn submit_red_quad(shared: &ThreeRendererShared) {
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
}

#[test]
#[allow(clippy::too_many_lines)]
fn three_producer_attaches_exclusively_renders_and_releases() {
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
    // Stale viewport handle is rejected without claiming `shared`.
    let stale = RaviaViewportHandle {
        id: vp_a.id,
        generation: vp_a.generation + 1,
    };
    assert_eq!(
        attach(r, stale, &args, Arc::clone(&shared)),
        Err(RaviaStatus::InvalidHandle)
    );
    assert!(!shared.attached.load(Ordering::Acquire));

    attach(r, vp_a, &args, Arc::clone(&shared)).expect("attach a");
    assert!(shared.attached.load(Ordering::Acquire));
    assert_eq!(
        attach(r, vp_b, &args, Arc::clone(&shared)),
        Err(RaviaStatus::InvalidArgument),
        "exclusive claim must reject second viewport"
    );
    // Re-attaching the same renderer to the same viewport succeeds cleanly.
    attach(r, vp_a, &args, Arc::clone(&shared)).expect("idempotent reattach");
    r.render_viewport_producer(vp_a, 1.0).expect("cache device");

    // Submit a red quad directly through `ThreeRendererShared`.
    submit_red_quad(&shared);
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
    let mut atlas = crate::atlas::GlyphAtlas::new();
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

fn create_headless_device() -> (RaviaHeadless, wgpu::Device, wgpu::Queue) {
    let mut headless = RaviaHeadless::create(SIZE, SIZE).expect("headless");
    let shared = Arc::new(ThreeRendererShared::new());
    let r = headless.renderer_mut();
    let vp = r
        .create_viewport(RaviaViewportOptions {
            depth_format: VIEWPORT_DEPTH_NONE,
            sample_count: 1,
            flags: 0,
            reserved: 0,
        })
        .expect("vp");
    r.resize_viewport(vp, SIZE, SIZE).expect("resize");
    attach(r, vp, &RaviaNativeProducerArgs::default(), Arc::clone(&shared)).expect("attach");
    r.render_viewport_producer(vp, 1.0).expect("cache device");
    let (device, queue) = shared
        .with_renderer(|rd| rd.dynamic_device(rd.resync_epoch()))
        .expect("cached device");
    r.destroy_viewport(vp).expect("destroy helper vp");
    (headless, device, queue)
}

/// One test owns `native_heap::release_after_compile()` clearing in `ravia_native` so parallel
/// GPU/Three tests (which only set the flag) cannot cause races.
#[test]
#[allow(clippy::too_many_lines)]
fn three_pipeline_compile_propagates_to_native_heap_on_ok_err_and_unwind() {
    let (_headless, device, queue) = create_headless_device();
    let color = device.create_texture(&wgpu::TextureDescriptor {
        label: Some("ravia_three_reclaim_test_color"),
        size: wgpu::Extent3d {
            width: SIZE,
            height: SIZE,
            depth_or_array_layers: 1,
        },
        mip_level_count: 1,
        sample_count: 1,
        dimension: wgpu::TextureDimension::D2,
        format: wgpu::TextureFormat::Rgba8Unorm,
        usage: wgpu::TextureUsages::RENDER_ATTACHMENT,
        view_formats: &[],
    });
    let color_view = color.create_view(&wgpu::TextureViewDescriptor::default());

    let render_once = |producer: &mut dyn crate::gpu::viewport_producers::ViewportProducer,
                       color_format: wgpu::TextureFormat,
                       device_key: u64|
     -> Result<(), RaviaStatus> {
        let mut encoder = device.create_command_encoder(&wgpu::CommandEncoderDescriptor {
            label: Some("ravia_three_reclaim_test_encoder"),
        });
        let mut frame = ViewportProducerFrame {
            device: &device,
            queue: &queue,
            encoder: &mut encoder,
            targets: ViewportTargets {
                color_view: &color_view,
                resolve_view: None,
                depth_view: None,
                sample_count: 1,
                color_format,
                depth_format: None,
            },
            width_px: SIZE,
            height_px: SIZE,
            dpi_scale: 1.0,
            device_key,
        };
        let result = producer.render(&mut frame);
        if result.is_ok() {
            queue.submit(std::iter::once(encoder.finish()));
        }
        result
    };

    // 1. `Ok` render path compiles Three pipelines and forwards to `native_heap`.
    let shared_ok = Arc::new(ThreeRendererShared::new());
    let mut producer_ok = make(Arc::clone(&shared_ok)).expect("make ok");
    render_once(&mut *producer_ok, wgpu::TextureFormat::Rgba8Unorm, 101).expect("cache device");
    submit_red_quad(&shared_ok);
    let _ = ravia_three::take_pipeline_compiled();
    let _ = crate::gpu::native_heap::release_after_compile();
    assert_eq!(
        render_once(&mut *producer_ok, wgpu::TextureFormat::Rgba8Unorm, 101),
        Ok(())
    );
    assert!(
        crate::gpu::native_heap::release_after_compile(),
        "Ok Three render compile must signal native_heap::release_after_compile"
    );

    // 2. `Err` render path: `Depth24Plus` is invalid as a color output format, so Three compiles
    // the mesh pipeline (and fails output pipeline creation inside an error scope) before returning
    // `Err(RendererError::RenderFailed)` -> `Err(RaviaStatus::RenderFailed)`. The façade's Drop
    // guard MUST still forward the compile signal to `native_heap`.
    let shared_err = Arc::new(ThreeRendererShared::new());
    let mut producer_err = make(Arc::clone(&shared_err)).expect("make err");
    render_once(&mut *producer_err, wgpu::TextureFormat::Rgba8Unorm, 102).expect("cache device");
    submit_red_quad(&shared_err);
    let _ = ravia_three::take_pipeline_compiled();
    let _ = crate::gpu::native_heap::release_after_compile();
    assert_eq!(
        render_once(&mut *producer_err, wgpu::TextureFormat::Depth24Plus, 102),
        Err(RaviaStatus::RenderFailed)
    );
    assert!(
        crate::gpu::native_heap::release_after_compile(),
        "Err Three render compile must signal native_heap::release_after_compile"
    );

    // 3. Unwind path: a panic inside `with_renderer` after a pipeline compile still drops the
    // guard and forwards the compile signal to `native_heap`, then poison recovery resets GPU state.
    let shared_panic = Arc::new(ThreeRendererShared::new());
    let mut producer_panic = make(Arc::clone(&shared_panic)).expect("make panic");
    render_once(&mut *producer_panic, wgpu::TextureFormat::Rgba8Unorm, 103).expect("cache device");
    submit_red_quad(&shared_panic);
    let _ = ravia_three::take_pipeline_compiled();
    let _ = crate::gpu::native_heap::release_after_compile();
    let unwound = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
        shared_panic.with_renderer(|r| {
            let mut encoder = device.create_command_encoder(&wgpu::CommandEncoderDescriptor {
                label: Some("ravia_three_reclaim_unwind"),
            });
            let _ = r.render(ravia_three::RenderFrame {
                device: &device,
                queue: &queue,
                encoder: &mut encoder,
                targets: ravia_three::RenderTargets {
                    color_view: &color_view,
                    resolve_view: None,
                    depth_view: None,
                    sample_count: 1,
                    color_format: wgpu::TextureFormat::Rgba8Unorm,
                },
                width_px: SIZE,
                height_px: SIZE,
                device_key: 103,
            });
            panic!("simulated unwind after pipeline compile");
        });
    }));
    assert!(unwound.is_err());
    assert!(shared_panic.renderer.is_poisoned());
    assert!(
        crate::gpu::native_heap::release_after_compile(),
        "unwinding Three call after compile must still signal native_heap::release_after_compile"
    );
    // Recover poisoned mutex cleanly.
    let epoch = shared_panic.with_renderer(|r| r.resync_epoch());
    assert!(epoch >= 1);
    assert!(!shared_panic.renderer.is_poisoned());
}

#[test]
fn normal_2d_frame_does_not_initialize_three_software_or_unused_caches() {
    // Unified engine truthfully reports software renderer compiled on every target.
    assert!(is_software_renderer_compiled());
    let mut caps = RaviaNativeRendererCapabilities {
        abi_version: 0,
        flags: 0,
        max_cpu_width: 0,
        max_cpu_height: 0,
        max_cpu_buffer_mib: 0,
        default_cpu_image_cache_mib: 0,
    };
    // SAFETY: Valid aligned writable output pointer.
    assert_eq!(
        unsafe { ravia_renderer_query_capabilities(&raw mut caps) },
        RaviaStatus::Ok
    );
    assert_ne!(caps.flags & NATIVE_RENDERER_CAP_SOFTWARE_COMPILED, 0);

    // Run a normal 2D frame on a clean thread: zero Three bridges, zero viewports/videos, zero
    // blur/image/vector caches, and zero software renderer initialization.
    let mut headless = RaviaHeadless::create(SIZE, SIZE).expect("headless");
    headless.set_theme(&ThemePalette::default());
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
        style: box_style(SIZE as f32, SIZE as f32, literal(0x1122_33FF)),
    }];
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
    let mut atlas = crate::atlas::GlyphAtlas::new();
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
        .expect("2d render");
    assert_eq!(&rgba[0..4], &[0x11, 0x22, 0x33, 0xFF]);

    let r = headless.renderer();
    let vp_stats = r.viewport_stats();
    assert_eq!(vp_stats.active_viewport_count, 0);
    assert_eq!(vp_stats.resident_bytes, 0);
    let vid_stats = r.video_stats();
    assert_eq!(vid_stats.active_video_count, 0);
    assert_eq!(vid_stats.resident_bytes, 0);
    let img_stats = r.image_cache_stats();
    assert_eq!(img_stats.resident_bytes, 0);
    assert_eq!(img_stats.atlas_allocated, 0);
    assert_eq!(img_stats.standalone_image_count, 0);
    assert_eq!(r.blur_pool_resident_bytes(), 0);
    assert_eq!(crate::ffi_three::dynamic_bridge_count(), 0);
}
