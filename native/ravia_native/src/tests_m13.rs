//! Unit tests for `M13` `abi_m13` and `<GpuViewport>` compute ABI validation.

use std::ptr;

use crate::abi::{
    validate_frame_packet, ColorToken, Corners, Dimension, Edges, ElementNode, FramePacket,
    LayoutBox, RaviaStatus, Style, ELEMENT_KIND_CONTAINER, LITERAL_PALETTE_SENTINEL, NONE_INDEX,
    SURFACE_FLAG_ENABLE_EDR, UTF8_CAPACITY_BYTES,
};
use crate::abi_m13::{
    is_valid_fx_kind, GpuFxDescriptor, InnerShadow, LightOccluder, LightSceneDesc, LightSource,
    FRAME_FLAG_CAPABILITY_MASK_VALID, FRAME_FLAG_LOW_POWER_MODE, FX_FLAG_FRESNEL_RIM,
    FX_FLAG_GRAIN, FX_KIND_LIQUID_GLASS, FX_KIND_NONE, FX_KIND_SHIMMER, FX_KIND_SPARKLES,
    FX_LAYER_BACKDROP, FX_LAYER_OVERLAY, LIGHT_KIND_POINT, LIGHT_SCENE_FLAG_ENABLE_SHADOWS,
    LIGHT_SOURCE_FLAG_CASTS_SHADOWS, MAX_FX_DESCRIPTORS, MAX_INNER_SHADOWS, MAX_LIGHT_OCCLUDERS,
    MAX_LIGHT_SCENES, MAX_LIGHT_SOURCES, RENDER_CAP_ALL_GPU, RENDER_CAP_LIQUID_GLASS,
    RENDER_CAP_STANDARD_GPU,
};
use crate::abi_m6c::NodeEffectExt;
use crate::abi_viewport::{
    RaviaGpuBufferHandle, RaviaGpuComputeDispatchCmd, RaviaGpuComputePipelineDesc,
    RaviaGpuComputePipelineHandle, COMPUTE_READ_ONLY_VALID_MASK, GPU_BUFFER_USAGE_COPY_DST,
    GPU_BUFFER_USAGE_COPY_SRC, GPU_BUFFER_USAGE_INDEX, GPU_BUFFER_USAGE_STORAGE,
    GPU_BUFFER_USAGE_UNIFORM, GPU_BUFFER_USAGE_VALID_MASK, GPU_BUFFER_USAGE_VERTEX,
};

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
const CLEAR_TOKEN: ColorToken = ColorToken {
    palette_index: LITERAL_PALETTE_SENTINEL,
    reserved: 0,
    literal_rgba8: 0,
};

fn default_container() -> ElementNode {
    ElementNode {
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
        style: Style {
            direction: 0,
            justify_content: 0,
            align_items: 0,
            flex_wrap: 0,
            position: 0,
            overflow: 0,
            font_weight: 400,
            width: Dimension {
                unit: 1,
                value: 100.0,
            },
            height: Dimension {
                unit: 1,
                value: 60.0,
            },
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
            flex_shrink: 1.0,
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
            background: CLEAR_TOKEN,
            border_color: CLEAR_TOKEN,
            text_color: ColorToken {
                palette_index: LITERAL_PALETTE_SENTINEL,
                reserved: 0,
                literal_rgba8: 0xFFFF_FFFF,
            },
            shadow_offset_x: 0.0,
            shadow_offset_y: 0.0,
            shadow_blur: 0.0,
            shadow_spread: 0.0,
            shadow_color: CLEAR_TOKEN,
            overflow_y: 0,
            overlay_placement: 0,
            overlay_offset_px: 0,
        },
    }
}

fn single_node_packet(nodes: &[ElementNode], boxes: &mut [LayoutBox]) -> FramePacket {
    FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        node_count: 1,
        root_node_index: 0,
        logical_width: 200.0,
        logical_height: 120.0,
        dpi_scale: 2.0,
        ..FramePacket::empty()
    }
}

#[test]
fn m13_valid_packet_accessors_and_capability_compat() {
    assert_eq!(UTF8_CAPACITY_BYTES, 318_464);
    assert_eq!(SURFACE_FLAG_ENABLE_EDR, 1);
    assert!(is_valid_fx_kind(FX_KIND_NONE));
    assert!(is_valid_fx_kind(FX_KIND_LIQUID_GLASS));
    assert!(is_valid_fx_kind(FX_KIND_SPARKLES));
    assert!(!is_valid_fx_kind(8));
    assert!(!is_valid_fx_kind(29));
    assert_eq!(RENDER_CAP_ALL_GPU, 0x07FF);
    assert_eq!(RENDER_CAP_STANDARD_GPU, 0x01FF);

    let nodes = [default_container()];
    let mut boxes = [LayoutBox::default()];
    let fx_descriptors = [
        GpuFxDescriptor {
            kind: FX_KIND_LIQUID_GLASS,
            layer_mode: FX_LAYER_BACKDROP,
            flags: FX_FLAG_FRESNEL_RIM | FX_FLAG_GRAIN,
            intensity: 1.0,
            ..GpuFxDescriptor::default()
        },
        GpuFxDescriptor {
            kind: FX_KIND_SHIMMER,
            layer_mode: FX_LAYER_OVERLAY,
            intensity: 0.5,
            ..GpuFxDescriptor::default()
        },
    ];
    let inner_shadows = [InnerShadow {
        offset_y: 2.0,
        blur_px: 6.0,
        color: ColorToken {
            palette_index: LITERAL_PALETTE_SENTINEL,
            reserved: 0,
            literal_rgba8: 0x0000_0080,
        },
        ..InnerShadow::default()
    }];
    let light_sources = [LightSource {
        x: 50.0,
        y: 30.0,
        kind: LIGHT_KIND_POINT,
        flags: LIGHT_SOURCE_FLAG_CASTS_SHADOWS,
        ..LightSource::default()
    }];
    let light_occluders = [LightOccluder {
        target_node_index: 0,
        ..LightOccluder::default()
    }];
    let light_scenes = [LightSceneDesc {
        light_count: 1,
        occluder_count: 1,
        flags: LIGHT_SCENE_FLAG_ENABLE_SHADOWS,
        ..LightSceneDesc::default()
    }];
    let node_effects = [NodeEffectExt {
        inner_shadow_count: 1,
        fx_descriptor_count: 2,
        light_scene_index: 1,
        ..NodeEffectExt::default()
    }];
    let node_effect_indices = [1_u16];

    let mut packet = FramePacket {
        node_effect_indices: node_effect_indices.as_ptr(),
        node_effects: node_effects.as_ptr(),
        node_effect_count: 1,
        fx_descriptors: fx_descriptors.as_ptr(),
        fx_descriptor_count: 2,
        inner_shadows: inner_shadows.as_ptr(),
        inner_shadow_count: 1,
        light_scenes: light_scenes.as_ptr(),
        light_scene_count: 1,
        light_sources: light_sources.as_ptr(),
        light_source_count: 1,
        light_occluders: light_occluders.as_ptr(),
        light_occluder_count: 1,
        ..single_node_packet(&nodes, &mut boxes)
    };

    // Legacy packet (`CapabilityMaskValid == 0`) defaults to ALL_GPU.
    let validated = unsafe { validate_frame_packet(&raw const packet) }.expect("valid M13 packet");
    assert_eq!(validated.effective_capabilities(), RENDER_CAP_ALL_GPU);
    assert!(!validated.is_low_power_mode());
    let fx = validated.node_effect(0).expect("node_effect");
    assert_eq!(validated.fx_descriptors_for(fx).len(), 2);
    assert_eq!(validated.inner_shadows_for(fx).len(), 1);
    let scene = validated.light_scene_for(fx).expect("light_scene");
    assert_eq!(validated.light_sources_for(scene).len(), 1);
    assert_eq!(validated.light_occluders_for(scene).len(), 1);

    packet.frame_flags = FRAME_FLAG_CAPABILITY_MASK_VALID | FRAME_FLAG_LOW_POWER_MODE;
    let disabled = unsafe { validate_frame_packet(&raw const packet) }.expect("disabled caps");
    assert_eq!(disabled.effective_capabilities(), 0);
    assert!(disabled.is_low_power_mode());

    packet.capability_mask = RENDER_CAP_LIQUID_GLASS | 0xFFFF_0000;
    let partial = unsafe { validate_frame_packet(&raw const packet) }.expect("partial caps");
    assert_eq!(partial.effective_capabilities(), RENDER_CAP_LIQUID_GLASS);
}

#[test]
fn m13_validation_rejects_bad_fx_and_inner_shadow_ranges() {
    let nodes = [default_container()];
    let mut boxes = [LayoutBox::default()];
    let mut base = single_node_packet(&nodes, &mut boxes);

    for bad in [
        GpuFxDescriptor {
            kind: 99,
            ..GpuFxDescriptor::default()
        },
        GpuFxDescriptor {
            layer_mode: 3,
            ..GpuFxDescriptor::default()
        },
        GpuFxDescriptor {
            flags: 0x0040,
            ..GpuFxDescriptor::default()
        },
    ] {
        let arr = [bad];
        base.fx_descriptors = arr.as_ptr();
        base.fx_descriptor_count = 1;
        assert_eq!(
            unsafe { validate_frame_packet(&raw const base) }.err(),
            Some(RaviaStatus::InvalidPacket)
        );
    }

    base.fx_descriptors = ptr::null();
    base.fx_descriptor_count = 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const base) }.err(),
        Some(RaviaStatus::NullPointer)
    );
    base.fx_descriptor_count = (MAX_FX_DESCRIPTORS as u32) + 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const base) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
    base.fx_descriptor_count = 0;

    base.inner_shadows = ptr::null();
    base.inner_shadow_count = 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const base) }.err(),
        Some(RaviaStatus::NullPointer)
    );
    base.inner_shadow_count = (MAX_INNER_SHADOWS as u32) + 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const base) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
    base.inner_shadow_count = 0;

    let idx = [1_u16];
    base.node_effect_indices = idx.as_ptr();
    base.node_effect_count = 1;
    for bad_fx in [
        NodeEffectExt {
            fx_descriptor_count: 5,
            ..NodeEffectExt::default()
        },
        NodeEffectExt {
            fx_descriptor_start: 1,
            fx_descriptor_count: 1,
            ..NodeEffectExt::default()
        },
        NodeEffectExt {
            inner_shadow_count: 4,
            ..NodeEffectExt::default()
        },
        NodeEffectExt {
            inner_shadow_start: 1,
            inner_shadow_count: 1,
            ..NodeEffectExt::default()
        },
        NodeEffectExt {
            light_scene_index: 1,
            ..NodeEffectExt::default()
        },
    ] {
        let arr = [bad_fx];
        base.node_effects = arr.as_ptr();
        assert_eq!(
            unsafe { validate_frame_packet(&raw const base) }.err(),
            Some(RaviaStatus::InvalidPacket)
        );
    }
}

#[test]
fn m13_validation_rejects_bad_lights_empty_nodes_and_overlap() {
    let nodes = [default_container()];
    let mut boxes = [LayoutBox::default()];
    let mut base = single_node_packet(&nodes, &mut boxes);

    let bad_light = [LightSource {
        kind: 3,
        ..LightSource::default()
    }];
    base.light_sources = bad_light.as_ptr();
    base.light_source_count = 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const base) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
    base.light_sources = ptr::null();
    base.light_source_count = (MAX_LIGHT_SOURCES as u32) + 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const base) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
    base.light_source_count = 0;

    for bad_scene in [
        LightSceneDesc {
            light_count: 1,
            ..LightSceneDesc::default()
        },
        LightSceneDesc {
            occluder_start: 1,
            occluder_count: 1,
            ..LightSceneDesc::default()
        },
    ] {
        let arr = [bad_scene];
        base.light_scenes = arr.as_ptr();
        base.light_scene_count = 1;
        assert_eq!(
            unsafe { validate_frame_packet(&raw const base) }.err(),
            Some(RaviaStatus::InvalidPacket)
        );
    }
    base.light_scene_count = (MAX_LIGHT_SCENES as u32) + 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const base) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
    base.light_scenes = ptr::null();
    base.light_scene_count = 0;

    let bad_occ = [LightOccluder {
        target_node_index: 1,
        ..LightOccluder::default()
    }];
    base.light_occluders = bad_occ.as_ptr();
    base.light_occluder_count = 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const base) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
    base.light_occluder_count = (MAX_LIGHT_OCCLUDERS as u32) + 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const base) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
    base.light_occluders = ptr::null();
    base.light_occluder_count = 0;

    let ok_scene = [LightSceneDesc::default()];
    let empty_with_scene = FramePacket {
        light_scenes: ok_scene.as_ptr(),
        light_scene_count: 1,
        ..FramePacket::empty()
    };
    assert_eq!(
        unsafe { validate_frame_packet(&raw const empty_with_scene) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    let ok_occ = [LightOccluder::default()];
    let empty_with_occ = FramePacket {
        light_occluders: ok_occ.as_ptr(),
        light_occluder_count: 1,
        ..FramePacket::empty()
    };
    assert_eq!(
        unsafe { validate_frame_packet(&raw const empty_with_occ) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );

    let mut overlap_pkt = base;
    overlap_pkt.inner_shadows = boxes.as_ptr().cast::<InnerShadow>();
    overlap_pkt.inner_shadow_count = 1;
    assert_eq!(
        unsafe { validate_frame_packet(&raw const overlap_pkt) }.err(),
        Some(RaviaStatus::InvalidPacket)
    );
}

#[test]
fn compute_abi_constants_and_handles_work() {
    assert_eq!(
        GPU_BUFFER_USAGE_VERTEX
            | GPU_BUFFER_USAGE_INDEX
            | GPU_BUFFER_USAGE_STORAGE
            | GPU_BUFFER_USAGE_UNIFORM
            | GPU_BUFFER_USAGE_COPY_SRC
            | GPU_BUFFER_USAGE_COPY_DST,
        GPU_BUFFER_USAGE_VALID_MASK
    );
    assert_eq!(COMPUTE_READ_ONLY_VALID_MASK, 0x0F);
    assert!(!RaviaGpuComputePipelineHandle::NONE.is_valid());
    let pipe = RaviaGpuComputePipelineHandle {
        id: 1,
        generation: 1,
    };
    assert!(pipe.is_valid());
    let desc = RaviaGpuComputePipelineDesc {
        wgsl_utf8: ptr::null(),
        entry_utf8: ptr::null(),
        wgsl_len: 0,
        entry_len: 0,
        storage_buffer_count: 2,
        storage_buffer_read_only_mask: 0b01,
        uniform_binding_size: 64,
        reserved: 0,
    };
    assert_eq!(desc.storage_buffer_count, 2);
    let cmd = RaviaGpuComputeDispatchCmd {
        pipeline: pipe,
        storage_buffer0: RaviaGpuBufferHandle {
            id: 2,
            generation: 1,
        },
        storage_buffer_count: 1,
        workgroups_x: 4,
        workgroups_y: 1,
        workgroups_z: 1,
        ..RaviaGpuComputeDispatchCmd::default()
    };
    assert_eq!(cmd.workgroups_x, 4);
}

unsafe fn create_m13_test_vertex_pipeline(
    headless: *mut crate::RaviaHeadless,
) -> crate::abi_viewport::RaviaGpuPipelineHandle {
    use crate::abi_viewport::{
        RaviaGpuPipelineDesc, RaviaGpuPipelineHandle, RaviaVertexAttrDesc, BLEND_MODE_REPLACE,
        CULL_MODE_NONE, DEPTH_MODE_NONE, TOPOLOGY_TRIANGLE_LIST, VERTEX_FORMAT_FLOAT32X2,
    };
    use crate::ffi_viewport::ravia_headless_viewport_create_pipeline;

    let wgsl = b"@vertex fn vs_main(@location(0) p: vec2<f32>) -> @builtin(position) vec4<f32> { return vec4<f32>(p, 0.0, 1.0); }\n@fragment fn fs_main() -> @location(0) vec4<f32> { return vec4<f32>(1.0); }";
    let (vs, fs) = (b"vs_main", b"fs_main");
    let attr = RaviaVertexAttrDesc {
        format: VERTEX_FORMAT_FLOAT32X2,
        offset: 0,
        shader_location: 0,
        reserved: 0,
    };
    let pipe_desc = RaviaGpuPipelineDesc {
        wgsl_utf8: wgsl.as_ptr(),
        vertex_entry_utf8: vs.as_ptr(),
        fragment_entry_utf8: fs.as_ptr(),
        vertex_attrs: &raw const attr,
        wgsl_len: wgsl.len() as u32,
        vertex_entry_len: vs.len() as u32,
        fragment_entry_len: fs.len() as u32,
        vertex_attr_count: 1,
        vertex_stride: 8,
        uniform_binding_size: 0,
        topology: TOPOLOGY_TRIANGLE_LIST,
        cull_mode: CULL_MODE_NONE,
        blend_mode: BLEND_MODE_REPLACE,
        depth_mode: DEPTH_MODE_NONE,
        sample_count: 1,
        reserved: 0,
    };
    let mut pipe = RaviaGpuPipelineHandle::NONE;
    assert_eq!(
        unsafe {
            ravia_headless_viewport_create_pipeline(headless, &raw const pipe_desc, &raw mut pipe)
        },
        RaviaStatus::Ok
    );
    pipe
}

#[test]
fn viewport_create_buffer_accepts_bitflag_combinations_and_validates_bind_roles() {
    use crate::abi_viewport::{
        RaviaGpuDrawCmd, RaviaViewportHandle, RaviaViewportOptions, RaviaViewportPassDesc,
        DEPTH_LOAD_OP_NONE, INDEX_FORMAT_UINT16, LOAD_OP_CLEAR,
    };
    use crate::ffi_viewport::{
        ravia_headless_viewport_create, ravia_headless_viewport_create_buffer,
        ravia_headless_viewport_destroy, ravia_headless_viewport_destroy_buffer,
        ravia_headless_viewport_destroy_pipeline, ravia_headless_viewport_execute_pass,
        ravia_headless_viewport_resize,
    };
    use crate::{ravia_headless_create, ravia_headless_destroy, RaviaHeadless};

    let mut headless: *mut RaviaHeadless = ptr::null_mut();
    if unsafe { ravia_headless_create(64, 64, &raw mut headless) } != RaviaStatus::Ok
        || headless.is_null()
    {
        return;
    }

    let make = |usage: u32, size: u32| {
        let mut out = RaviaGpuBufferHandle::NONE;
        let st = unsafe {
            ravia_headless_viewport_create_buffer(
                headless,
                usage,
                size,
                ptr::null(),
                0,
                &raw mut out,
            )
        };
        (st, out)
    };
    assert_eq!(make(0, 16).0, RaviaStatus::InvalidArgument);
    assert_eq!(make(1 << 10, 16).0, RaviaStatus::InvalidArgument);
    let (status_vertex, storage_vertex_buf) = make(
        GPU_BUFFER_USAGE_STORAGE | GPU_BUFFER_USAGE_VERTEX | GPU_BUFFER_USAGE_COPY_DST,
        32,
    );
    let (status_storage, storage_only_buf) =
        make(GPU_BUFFER_USAGE_STORAGE | GPU_BUFFER_USAGE_COPY_SRC, 32);
    let (status_index, index_combo_buf) =
        make(GPU_BUFFER_USAGE_INDEX | GPU_BUFFER_USAGE_COPY_DST, 16);
    assert_eq!(
        (status_vertex, status_storage, status_index),
        (RaviaStatus::Ok, RaviaStatus::Ok, RaviaStatus::Ok)
    );

    let pipe = unsafe { create_m13_test_vertex_pipeline(headless) };
    let (mut vp, vp_opts) = (RaviaViewportHandle::NONE, RaviaViewportOptions::default());
    assert_eq!(
        unsafe { ravia_headless_viewport_create(headless, &raw const vp_opts, &raw mut vp) },
        RaviaStatus::Ok
    );
    assert_eq!(
        unsafe { ravia_headless_viewport_resize(headless, vp, 16, 16) },
        RaviaStatus::Ok
    );

    let ok_cmd = RaviaGpuDrawCmd {
        pipeline: pipe,
        vertex_buffer: storage_vertex_buf,
        index_buffer: index_combo_buf,
        vertex_or_index_count: 3,
        instance_count: 1,
        index_format: INDEX_FORMAT_UINT16,
        ..RaviaGpuDrawCmd::default()
    };
    let run_pass = |cmd: &RaviaGpuDrawCmd| {
        let pass = RaviaViewportPassDesc {
            commands: cmd,
            inline_uniform_bytes: ptr::null(),
            command_count: 1,
            inline_uniform_len: 0,
            clear_r: 0.0,
            clear_g: 0.0,
            clear_b: 0.0,
            clear_a: 1.0,
            clear_depth: 1.0,
            load_op: LOAD_OP_CLEAR,
            depth_load_op: DEPTH_LOAD_OP_NONE,
            reserved: 0,
        };
        unsafe { ravia_headless_viewport_execute_pass(headless, vp, &raw const pass) }
    };
    assert_eq!(run_pass(&ok_cmd), RaviaStatus::Ok);
    assert_eq!(
        run_pass(&RaviaGpuDrawCmd {
            vertex_buffer: storage_only_buf,
            ..ok_cmd
        }),
        RaviaStatus::InvalidArgument
    );

    unsafe {
        let _ = ravia_headless_viewport_destroy_pipeline(headless, pipe);
        for buf in [storage_vertex_buf, storage_only_buf, index_combo_buf] {
            let _ = ravia_headless_viewport_destroy_buffer(headless, buf);
        }
        let _ = ravia_headless_viewport_destroy(headless, vp);
        ravia_headless_destroy(headless);
    }
}
