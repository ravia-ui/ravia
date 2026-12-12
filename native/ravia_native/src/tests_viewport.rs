use crate::abi::{
    ColorToken, Corners, Dimension, DimensionUnit, Edges, ElementNode, FramePacket, LayoutBox,
    RaviaStatus, Style, ThemePalette, ELEMENT_KIND_CONTAINER, ELEMENT_KIND_GPU_VIEWPORT,
    LITERAL_PALETTE_SENTINEL, NONE_INDEX,
};
use crate::abi_viewport::{
    RaviaGpuBufferHandle, RaviaGpuDrawCmd, RaviaGpuPipelineDesc, RaviaGpuPipelineHandle,
    RaviaVertexAttrDesc, RaviaViewportHandle, RaviaViewportOptions, RaviaViewportPassDesc,
    RaviaViewportStats, BLEND_MODE_ALPHA, BLEND_MODE_REPLACE, CULL_MODE_NONE, DEPTH_LOAD_OP_CLEAR,
    DEPTH_LOAD_OP_NONE, DEPTH_MODE_ALWAYS_NO_WRITE, DEPTH_MODE_LESS_WRITE, DEPTH_MODE_NONE,
    GPU_BUFFER_USAGE_INDEX, GPU_BUFFER_USAGE_VERTEX, INDEX_FORMAT_UINT16, LOAD_OP_CLEAR,
    TOPOLOGY_TRIANGLE_LIST, VERTEX_FORMAT_FLOAT32X3, VERTEX_FORMAT_FLOAT32X4,
    VIEWPORT_DEPTH_24_PLUS, VIEWPORT_DEPTH_NONE, VIEWPORT_FLAG_FLIP_Y,
    VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
};
use crate::ffi_viewport::{
    ravia_headless_viewport_create, ravia_headless_viewport_create_buffer,
    ravia_headless_viewport_create_pipeline, ravia_headless_viewport_destroy,
    ravia_headless_viewport_destroy_buffer, ravia_headless_viewport_destroy_pipeline,
    ravia_headless_viewport_execute_pass, ravia_headless_viewport_get_stats,
    ravia_headless_viewport_purge, ravia_headless_viewport_resize,
    ravia_headless_viewport_set_budget, ravia_headless_viewport_update_buffer,
    ravia_surface_viewport_create, ravia_surface_viewport_create_buffer,
    ravia_surface_viewport_create_pipeline, ravia_surface_viewport_destroy,
    ravia_surface_viewport_destroy_buffer, ravia_surface_viewport_destroy_pipeline,
    ravia_surface_viewport_execute_pass, ravia_surface_viewport_get_stats,
    ravia_surface_viewport_purge, ravia_surface_viewport_resize, ravia_surface_viewport_set_budget,
    ravia_surface_viewport_update_buffer,
};
use crate::gpu::viewport::{ViewportAllocFault, ViewportProducer};
use crate::gpu::viewport_producers::ViewportProducerFrame;
use crate::gpu::RaviaHeadless;
use crate::layout::RaviaContext;

pub fn make_box_style(w: f32, h: f32) -> Style {
    Style {
        direction: 1,
        justify_content: 0,
        align_items: 0,
        flex_wrap: 0,
        position: 0,
        overflow: 0,
        font_weight: 400,
        width: Dimension {
            unit: DimensionUnit::Pixels as u32,
            value: w,
        },
        height: Dimension {
            unit: DimensionUnit::Pixels as u32,
            value: h,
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
        font_size: 16.0,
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

pub fn make_viewport_node(handle: RaviaViewportHandle, style: Style) -> ElementNode {
    ElementNode {
        kind: ELEMENT_KIND_GPU_VIEWPORT,
        interaction_flags: 0,
        event_slot_id: 0,
        first_child_index: NONE_INDEX,
        next_sibling_index: NONE_INDEX,
        child_count: 0,
        text_utf8_offset: handle.id,
        text_utf8_length: handle.generation,
        component_id: 1,
        stable_key: 1,
        scroll_offset_x: 0.0,
        scroll_offset_y: 0.0,
        overlay_anchor_index: NONE_INDEX,
        style,
    }
}

pub fn render_single_viewport_scene(
    headless: &mut RaviaHeadless,
    ctx: &mut RaviaContext,
    nodes: &[ElementNode],
    width: u32,
    height: u32,
) -> Vec<u8> {
    let mut boxes = vec![LayoutBox::default(); nodes.len()];
    let mut rgba = vec![0_u8; (width * height * 4) as usize];
    let packet = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: std::ptr::null(),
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
    let palette = ThemePalette::default();
    let status = unsafe {
        crate::ravia_headless_render_rgba8(
            std::ptr::from_mut(headless),
            std::ptr::from_mut(ctx),
            &raw const packet,
            &raw const palette,
            rgba.as_mut_ptr(),
            rgba.len() as u32,
            std::ptr::null_mut(),
        )
    };
    assert_eq!(status, RaviaStatus::Ok);
    rgba
}

#[repr(C)]
#[derive(Copy, Clone, bytemuck::Pod, bytemuck::Zeroable)]
struct TestMeshVertex {
    pos: [f32; 3],
    col: [f32; 4],
}

#[test]
#[allow(clippy::too_many_lines)]
fn viewport_wgsl_shader_flipy_premul_and_overlay_composite() {
    let mut headless = RaviaHeadless::create(64, 64).expect("headless create");
    let mut ctx = RaviaContext::new();

    // WGSL gradient: top half red (y < 0.5 in NDC => top in wgpu UV v=0), bottom half blue.
    let wgsl = r"
        struct U { color_top: vec4<f32>, color_bot: vec4<f32> };
        @group(0) @binding(0) var<uniform> u: U;
        struct VsOut { @builtin(position) pos: vec4<f32>, @location(0) uv: vec2<f32> };
        @vertex fn vs_main(@builtin(vertex_index) idx: u32) -> VsOut {
            var p = array<vec2<f32>, 3>(vec2(-1.0, -3.0), vec2(3.0, 1.0), vec2(-1.0, 1.0));
            var out: VsOut;
            out.pos = vec4<f32>(p[idx], 0.0, 1.0);
            out.uv = vec2<f32>(out.pos.x * 0.5 + 0.5, 0.5 - out.pos.y * 0.5);
            return out;
        }
        @fragment fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
            return select(u.color_bot, u.color_top, in.uv.y < 0.5);
        }
    ";
    let desc = RaviaGpuPipelineDesc {
        wgsl_utf8: wgsl.as_ptr(),
        vertex_entry_utf8: "vs_main".as_ptr(),
        fragment_entry_utf8: "fs_main".as_ptr(),
        vertex_attrs: std::ptr::null(),
        wgsl_len: wgsl.len() as u32,
        vertex_entry_len: 7,
        fragment_entry_len: 7,
        vertex_attr_count: 0,
        vertex_stride: 0,
        topology: TOPOLOGY_TRIANGLE_LIST,
        cull_mode: CULL_MODE_NONE,
        blend_mode: BLEND_MODE_REPLACE,
        depth_mode: DEPTH_MODE_NONE,
        uniform_binding_size: 32,
        sample_count: 0,
        reserved: 0,
    };
    let pipe = headless
        .renderer_mut()
        .create_viewport_pipeline(&desc)
        .expect("pipeline compile");

    // 1. FlipY + PremultipliedAlpha viewport.
    let opts = RaviaViewportOptions {
        depth_format: VIEWPORT_DEPTH_NONE,
        sample_count: 1,
        flags: VIEWPORT_FLAG_FLIP_Y | VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
        reserved: 0,
    };
    let vp = headless
        .renderer_mut()
        .create_viewport(opts)
        .expect("create viewport");
    headless
        .renderer_mut()
        .resize_viewport(vp, 64, 64)
        .expect("resize viewport");

    // Top = premultiplied 50% red (0.5, 0, 0, 0.5), Bottom = opaque green (0, 1, 0, 1).
    let uniforms: [f32; 8] = [0.5, 0.0, 0.0, 0.5, 0.0, 1.0, 0.0, 1.0];
    let uniform_bytes = bytemuck::cast_slice(&uniforms);
    let cmd = RaviaGpuDrawCmd {
        pipeline: pipe,
        vertex_buffer: RaviaGpuBufferHandle::NONE,
        index_buffer: RaviaGpuBufferHandle::NONE,
        uniform_offset: 0,
        uniform_len: 32,
        vertex_or_index_count: 3,
        instance_count: 1,
        first_vertex_or_index: 0,
        first_instance: 0,
        base_vertex: 0,
        index_format: 0,
        scissor_x: 0,
        scissor_y: 0,
        scissor_w: 0,
        scissor_h: 0,
    };
    let pass_desc = RaviaViewportPassDesc {
        commands: &raw const cmd,
        inline_uniform_bytes: uniform_bytes.as_ptr(),
        command_count: 1,
        inline_uniform_len: uniform_bytes.len() as u32,
        clear_r: 0.0,
        clear_g: 0.0,
        clear_b: 0.0,
        clear_a: 0.0,
        clear_depth: 1.0,
        load_op: LOAD_OP_CLEAR,
        depth_load_op: DEPTH_LOAD_OP_NONE,
        reserved: 0,
    };
    headless
        .renderer_mut()
        .execute_viewport_pass(vp, &pass_desc, &[cmd], uniform_bytes)
        .expect("execute pass");

    // Viewport container with a solid white child overlay in top-left 16x16.
    let mut vp_node = make_viewport_node(vp, make_box_style(64.0, 64.0));
    vp_node.style.background = ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: 0x0000_00FF, // Black background to verify premultiplied blend
    };
    vp_node.first_child_index = 1;
    vp_node.child_count = 1;

    let mut overlay_style = make_box_style(16.0, 16.0);
    overlay_style.background = ColorToken {
        palette_index: LITERAL_PALETTE_SENTINEL,
        reserved: 0,
        literal_rgba8: 0xFFFF_FFFF,
    };
    let overlay_node = ElementNode {
        kind: ELEMENT_KIND_CONTAINER,
        interaction_flags: 0,
        event_slot_id: 0,
        first_child_index: NONE_INDEX,
        next_sibling_index: NONE_INDEX,
        child_count: 0,
        text_utf8_offset: 0,
        text_utf8_length: 0,
        component_id: 1,
        stable_key: 2,
        scroll_offset_x: 0.0,
        scroll_offset_y: 0.0,
        overlay_anchor_index: NONE_INDEX,
        style: overlay_style,
    };

    let rgba =
        render_single_viewport_scene(&mut headless, &mut ctx, &[vp_node, overlay_node], 64, 64);

    // Top-left (8, 8) is covered by the white `.ravia` child overlay.
    let ov_px = ((8 * 64 + 8) * 4) as usize;
    assert_eq!(&rgba[ov_px..ov_px + 4], &[255, 255, 255, 255]);

    // Because FlipY is enabled:
    // - Top-right (48, 8) samples the bottom of the texture (opaque green: 0, 255, 0, 255).
    // - Bottom-right (48, 56) samples the top of the texture (premultiplied 50% red over black => ~128, 0, 0).
    let top_px = ((8 * 64 + 48) * 4) as usize;
    assert!(
        rgba[top_px + 1] > 240 && rgba[top_px] < 10,
        "FlipY top pixel should be green, got {:?}",
        &rgba[top_px..top_px + 4]
    );

    let bot_px = ((56 * 64 + 48) * 4) as usize;
    assert!(
        rgba[bot_px] >= 120 && rgba[bot_px] <= 136 && rgba[bot_px + 1] < 10,
        "Premultiplied 50% red over black should be ~128 without double-darkening, got {:?}",
        &rgba[bot_px..bot_px + 4]
    );

    headless
        .renderer_mut()
        .destroy_viewport_pipeline(pipe)
        .expect("destroy pipeline");
    headless
        .renderer_mut()
        .destroy_viewport(vp)
        .expect("destroy viewport");
}

#[test]
#[allow(clippy::too_many_lines)]
fn viewport_mesh_depth24plus_always_no_write_and_validation_guards() {
    let mut headless = RaviaHeadless::create(64, 64).expect("headless create");
    let mut ctx = RaviaContext::new();

    // Invalid WGSL must return ShaderCompileFailed (never panic).
    let bad_wgsl = "this is not valid wgsl @@@";
    let bad_desc = RaviaGpuPipelineDesc {
        wgsl_utf8: bad_wgsl.as_ptr(),
        vertex_entry_utf8: "vs".as_ptr(),
        fragment_entry_utf8: "fs".as_ptr(),
        vertex_attrs: std::ptr::null(),
        wgsl_len: bad_wgsl.len() as u32,
        vertex_entry_len: 2,
        fragment_entry_len: 2,
        vertex_attr_count: 0,
        vertex_stride: 0,
        topology: TOPOLOGY_TRIANGLE_LIST,
        cull_mode: CULL_MODE_NONE,
        blend_mode: BLEND_MODE_REPLACE,
        depth_mode: DEPTH_MODE_NONE,
        uniform_binding_size: 0,
        sample_count: 0,
        reserved: 0,
    };
    assert_eq!(
        headless.renderer_mut().create_viewport_pipeline(&bad_desc),
        Err(RaviaStatus::ShaderCompileFailed)
    );

    // Depth-enabled viewport.
    let vp = headless
        .renderer_mut()
        .create_viewport(RaviaViewportOptions {
            depth_format: VIEWPORT_DEPTH_24_PLUS,
            sample_count: 1,
            flags: 0,
            reserved: 0,
        })
        .expect("create depth viewport");
    headless
        .renderer_mut()
        .resize_viewport(vp, 64, 64)
        .expect("resize depth viewport");

    // Fullscreen background pipeline with DEPTH_MODE_ALWAYS_NO_WRITE.
    let bg_wgsl = r"
        @vertex fn vs_main(@builtin(vertex_index) idx: u32) -> @builtin(position) vec4<f32> {
            var p = array<vec2<f32>, 3>(vec2(-1.0, -3.0), vec2(3.0, 1.0), vec2(-1.0, 1.0));
            return vec4<f32>(p[idx], 0.99, 1.0);
        }
        @fragment fn fs_main() -> @location(0) vec4<f32> {
            return vec4<f32>(0.0, 0.0, 1.0, 1.0);
        }
    ";
    let bg_pipe = headless
        .renderer_mut()
        .create_viewport_pipeline(&RaviaGpuPipelineDesc {
            wgsl_utf8: bg_wgsl.as_ptr(),
            vertex_entry_utf8: "vs_main".as_ptr(),
            fragment_entry_utf8: "fs_main".as_ptr(),
            vertex_attrs: std::ptr::null(),
            wgsl_len: bg_wgsl.len() as u32,
            vertex_entry_len: 7,
            fragment_entry_len: 7,
            vertex_attr_count: 0,
            vertex_stride: 0,
            topology: TOPOLOGY_TRIANGLE_LIST,
            cull_mode: CULL_MODE_NONE,
            blend_mode: BLEND_MODE_REPLACE,
            depth_mode: DEPTH_MODE_ALWAYS_NO_WRITE,
            uniform_binding_size: 0,
            sample_count: 0,
            reserved: 0,
        })
        .expect("bg depth always-no-write pipeline");

    // Color-only pipeline must be rejected on a Depth24Plus viewport.
    let no_depth_pipe = headless
        .renderer_mut()
        .create_viewport_pipeline(&RaviaGpuPipelineDesc {
            wgsl_utf8: bg_wgsl.as_ptr(),
            vertex_entry_utf8: "vs_main".as_ptr(),
            fragment_entry_utf8: "fs_main".as_ptr(),
            vertex_attrs: std::ptr::null(),
            wgsl_len: bg_wgsl.len() as u32,
            vertex_entry_len: 7,
            fragment_entry_len: 7,
            vertex_attr_count: 0,
            vertex_stride: 0,
            topology: TOPOLOGY_TRIANGLE_LIST,
            cull_mode: CULL_MODE_NONE,
            blend_mode: BLEND_MODE_ALPHA,
            depth_mode: DEPTH_MODE_NONE,
            uniform_binding_size: 0,
            sample_count: 0,
            reserved: 0,
        })
        .expect("color-only pipeline");

    // Indexed mesh pipeline with DEPTH_MODE_LESS_WRITE.
    let mesh_wgsl = r"
        struct VsIn { @location(0) pos: vec3<f32>, @location(1) col: vec4<f32> };
        struct VsOut { @builtin(position) pos: vec4<f32>, @location(0) col: vec4<f32> };
        @vertex fn vs_main(v: VsIn) -> VsOut {
            var o: VsOut;
            o.pos = vec4<f32>(v.pos, 1.0);
            o.col = v.col;
            return o;
        }
        @fragment fn fs_main(in: VsOut) -> @location(0) vec4<f32> { return in.col; }
    ";
    let attrs = [
        RaviaVertexAttrDesc {
            format: VERTEX_FORMAT_FLOAT32X3,
            offset: 0,
            shader_location: 0,
            reserved: 0,
        },
        RaviaVertexAttrDesc {
            format: VERTEX_FORMAT_FLOAT32X4,
            offset: 12,
            shader_location: 1,
            reserved: 0,
        },
    ];
    let mesh_pipe = headless
        .renderer_mut()
        .create_viewport_pipeline(&RaviaGpuPipelineDesc {
            wgsl_utf8: mesh_wgsl.as_ptr(),
            vertex_entry_utf8: "vs_main".as_ptr(),
            fragment_entry_utf8: "fs_main".as_ptr(),
            vertex_attrs: attrs.as_ptr(),
            wgsl_len: mesh_wgsl.len() as u32,
            vertex_entry_len: 7,
            fragment_entry_len: 7,
            vertex_attr_count: 2,
            vertex_stride: 28,
            topology: TOPOLOGY_TRIANGLE_LIST,
            cull_mode: CULL_MODE_NONE,
            blend_mode: BLEND_MODE_REPLACE,
            depth_mode: DEPTH_MODE_LESS_WRITE,
            uniform_binding_size: 0,
            sample_count: 0,
            reserved: 0,
        })
        .expect("mesh depth pipeline");

    // Near green quad (z=0.2) drawn BEFORE far red quad (z=0.8) — depth test must keep green on top!
    let verts = [
        // Near green triangle covering center
        TestMeshVertex {
            pos: [-0.8, -0.8, 0.2],
            col: [0.0, 1.0, 0.0, 1.0],
        },
        TestMeshVertex {
            pos: [0.8, -0.8, 0.2],
            col: [0.0, 1.0, 0.0, 1.0],
        },
        TestMeshVertex {
            pos: [0.0, 0.8, 0.2],
            col: [0.0, 1.0, 0.0, 1.0],
        },
        // Far red triangle covering center (drawn second!)
        TestMeshVertex {
            pos: [-0.8, -0.8, 0.8],
            col: [1.0, 0.0, 0.0, 1.0],
        },
        TestMeshVertex {
            pos: [0.8, -0.8, 0.8],
            col: [1.0, 0.0, 0.0, 1.0],
        },
        TestMeshVertex {
            pos: [0.0, 0.8, 0.8],
            col: [1.0, 0.0, 0.0, 1.0],
        },
    ];
    let indices: [u16; 6] = [0, 1, 2, 3, 4, 5];
    let vb_bytes = bytemuck::cast_slice(&verts);
    let ib_bytes = bytemuck::cast_slice(&indices);

    let vb = headless
        .renderer_mut()
        .create_viewport_buffer(
            GPU_BUFFER_USAGE_VERTEX,
            vb_bytes.len() as u32,
            Some(vb_bytes),
        )
        .expect("create vb");
    let ib = headless
        .renderer_mut()
        .create_viewport_buffer(
            GPU_BUFFER_USAGE_INDEX,
            ib_bytes.len() as u32,
            Some(ib_bytes),
        )
        .expect("create ib");
    // Unaligned update must fail cleanly.
    assert_eq!(
        headless
            .renderer()
            .update_viewport_buffer(vb, 2, &[0, 0, 0, 0]),
        Err(RaviaStatus::InvalidArgument)
    );
    assert_eq!(
        headless.renderer().update_viewport_buffer(vb, 0, vb_bytes),
        Ok(())
    );

    // Depth mismatch must fail with InvalidArgument.
    let bad_cmd = RaviaGpuDrawCmd {
        pipeline: no_depth_pipe,
        vertex_or_index_count: 3,
        instance_count: 1,
        ..RaviaGpuDrawCmd::default()
    };
    let bad_pass = RaviaViewportPassDesc {
        commands: &raw const bad_cmd,
        inline_uniform_bytes: std::ptr::null(),
        command_count: 1,
        inline_uniform_len: 0,
        clear_r: 0.0,
        clear_g: 0.0,
        clear_b: 0.0,
        clear_a: 1.0,
        clear_depth: 1.0,
        load_op: LOAD_OP_CLEAR,
        depth_load_op: DEPTH_LOAD_OP_CLEAR,
        reserved: 0,
    };
    assert_eq!(
        headless
            .renderer_mut()
            .execute_viewport_pass(vp, &bad_pass, &[bad_cmd], &[]),
        Err(RaviaStatus::InvalidArgument)
    );

    // Valid pass: blue background (AlwaysNoWrite) + near green & far red triangles (LessWrite).
    let cmds = [
        RaviaGpuDrawCmd {
            pipeline: bg_pipe,
            vertex_or_index_count: 3,
            instance_count: 1,
            ..RaviaGpuDrawCmd::default()
        },
        RaviaGpuDrawCmd {
            pipeline: mesh_pipe,
            vertex_buffer: vb,
            index_buffer: ib,
            vertex_or_index_count: 6,
            instance_count: 1,
            index_format: INDEX_FORMAT_UINT16,
            ..RaviaGpuDrawCmd::default()
        },
    ];
    let pass = RaviaViewportPassDesc {
        commands: cmds.as_ptr(),
        inline_uniform_bytes: std::ptr::null(),
        command_count: 2,
        inline_uniform_len: 0,
        clear_r: 0.0,
        clear_g: 0.0,
        clear_b: 0.0,
        clear_a: 1.0,
        clear_depth: 1.0,
        load_op: LOAD_OP_CLEAR,
        depth_load_op: DEPTH_LOAD_OP_CLEAR,
        reserved: 0,
    };
    headless
        .renderer_mut()
        .execute_viewport_pass(vp, &pass, &cmds, &[])
        .expect("execute depth pass");

    let vp_node = make_viewport_node(vp, make_box_style(64.0, 64.0));
    let rgba = render_single_viewport_scene(&mut headless, &mut ctx, &[vp_node], 64, 64);

    // Corner (2, 2) => blue background from AlwaysNoWrite.
    let corner_px = ((2 * 64 + 2) * 4) as usize;
    assert!(rgba[corner_px + 2] > 240 && rgba[corner_px] < 10);

    // Center (32, 32) => green near triangle won depth test over far red triangle!
    let center_px = ((32 * 64 + 32) * 4) as usize;
    assert!(
        rgba[center_px + 1] > 240 && rgba[center_px] < 10,
        "Near green triangle should occlude far red triangle, got {:?}",
        &rgba[center_px..center_px + 4]
    );

    headless
        .renderer_mut()
        .destroy_viewport_buffer(vb)
        .expect("destroy vb");
    headless
        .renderer_mut()
        .destroy_viewport_buffer(ib)
        .expect("destroy ib");
    headless
        .renderer_mut()
        .destroy_viewport_pipeline(bg_pipe)
        .expect("destroy bg");
    headless
        .renderer_mut()
        .destroy_viewport_pipeline(no_depth_pipe)
        .expect("destroy nd");
    headless
        .renderer_mut()
        .destroy_viewport_pipeline(mesh_pipe)
        .expect("destroy mesh");
    headless
        .renderer_mut()
        .destroy_viewport(vp)
        .expect("destroy vp");
}

struct SolidColorProducer {
    purged_count: u32,
}

impl ViewportProducer for SolidColorProducer {
    fn render(&mut self, frame: &mut ViewportProducerFrame<'_>) -> Result<(), RaviaStatus> {
        let _pass = frame
            .encoder
            .begin_render_pass(&wgpu::RenderPassDescriptor {
                label: Some("test_producer_pass"),
                color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                    view: frame.targets.color_view,
                    resolve_target: None,
                    ops: wgpu::Operations {
                        load: wgpu::LoadOp::Clear(wgpu::Color {
                            r: 1.0,
                            g: 0.5,
                            b: 0.0,
                            a: 1.0,
                        }),
                        store: wgpu::StoreOp::Store,
                    },
                })],
                depth_stencil_attachment: None,
                timestamp_writes: None,
                occlusion_query_set: None,
            });
        Ok(())
    }

    fn on_surface_purged(&mut self) {
        self.purged_count += 1;
    }
}

#[test]
#[allow(clippy::too_many_lines)]
fn viewport_budget_purge_producer_and_ffi_null_guards() {
    let mut headless = RaviaHeadless::create(32, 32).expect("headless create");
    let mut ctx = RaviaContext::new();

    // Budget cap enforcement.
    headless.renderer_mut().set_viewport_budget(4096);
    let vp = headless
        .renderer_mut()
        .create_viewport(RaviaViewportOptions::default())
        .expect("create vp");
    assert_eq!(
        headless.renderer_mut().resize_viewport(vp, 64, 64),
        Err(RaviaStatus::BudgetExceeded)
    );
    headless.renderer_mut().set_viewport_budget(1024 * 1024);
    headless
        .renderer_mut()
        .resize_viewport(vp, 32, 32)
        .expect("resize within budget");

    // Rust ViewportProducer hook (M3b/M3c seam).
    headless
        .renderer_mut()
        .set_viewport_producer(vp, Some(Box::new(SolidColorProducer { purged_count: 0 })))
        .expect("attach producer");
    headless
        .renderer_mut()
        .render_viewport_producer(vp, 1.0)
        .expect("execute producer");

    let vp_node = make_viewport_node(vp, make_box_style(32.0, 32.0));
    let rgba = render_single_viewport_scene(&mut headless, &mut ctx, &[vp_node], 32, 32);
    assert!(rgba[0] > 240 && rgba[1] > 115 && rgba[1] < 140 && rgba[2] < 10);

    // Purge releases VRAM to 0 and invalidates cached redraw.
    headless.renderer_mut().purge_viewports(true);
    let stats = headless.renderer().viewport_stats();
    assert_eq!(stats.resident_bytes, 0);
    assert_eq!(stats.allocated_texture_count, 0);
    assert_eq!(stats.active_viewport_count, 1);
    assert!(headless.renderer().is_cached_frame_invalidated());

    // FFI null pointer guards (surface + headless entrypoints).
    let opts = RaviaViewportOptions::default();
    let mut out_vp = RaviaViewportHandle::NONE;
    let mut out_pipe = RaviaGpuPipelineHandle::NONE;
    let mut out_buf = RaviaGpuBufferHandle::NONE;
    let mut out_stats = RaviaViewportStats::default();
    let h_ptr = std::ptr::from_mut(&mut headless);

    unsafe {
        assert_eq!(
            ravia_surface_viewport_create(std::ptr::null_mut(), &raw const opts, &raw mut out_vp),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_viewport_resize(std::ptr::null_mut(), vp, 16, 16),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_viewport_destroy(std::ptr::null_mut(), vp),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_viewport_create_pipeline(
                std::ptr::null_mut(),
                std::ptr::null(),
                &raw mut out_pipe
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_viewport_destroy_pipeline(std::ptr::null_mut(), out_pipe),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_viewport_create_buffer(
                std::ptr::null_mut(),
                GPU_BUFFER_USAGE_VERTEX,
                16,
                std::ptr::null(),
                0,
                &raw mut out_buf
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_viewport_update_buffer(
                std::ptr::null_mut(),
                out_buf,
                0,
                std::ptr::null(),
                0
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_viewport_destroy_buffer(std::ptr::null_mut(), out_buf),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_viewport_execute_pass(std::ptr::null_mut(), vp, std::ptr::null()),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_viewport_set_budget(std::ptr::null_mut(), 4096),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_viewport_purge(std::ptr::null_mut(), 1),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_viewport_get_stats(std::ptr::null_mut(), &raw mut out_stats),
            RaviaStatus::NullPointer
        );

        // Headless FFI happy path + null guards.
        assert_eq!(
            ravia_headless_viewport_create(std::ptr::null_mut(), &raw const opts, &raw mut out_vp),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_headless_viewport_set_budget(h_ptr, 2 * 1024 * 1024),
            RaviaStatus::Ok
        );
        assert_eq!(
            ravia_headless_viewport_create(h_ptr, &raw const opts, &raw mut out_vp),
            RaviaStatus::Ok
        );
        assert_eq!(
            ravia_headless_viewport_resize(h_ptr, out_vp, 16, 16),
            RaviaStatus::Ok
        );
        assert_eq!(
            ravia_headless_viewport_get_stats(h_ptr, &raw mut out_stats),
            RaviaStatus::Ok
        );
        assert_eq!(out_stats.resident_bytes, 16 * 16 * 4);
        assert_eq!(
            ravia_headless_viewport_create_buffer(
                h_ptr,
                GPU_BUFFER_USAGE_VERTEX,
                16,
                std::ptr::null(),
                0,
                &raw mut out_buf
            ),
            RaviaStatus::Ok
        );
        let data = [1_u8; 16];
        assert_eq!(
            ravia_headless_viewport_update_buffer(h_ptr, out_buf, 0, data.as_ptr(), 16),
            RaviaStatus::Ok
        );
        assert_eq!(
            ravia_headless_viewport_destroy_buffer(h_ptr, out_buf),
            RaviaStatus::Ok
        );
        assert_eq!(
            ravia_headless_viewport_create_pipeline(h_ptr, std::ptr::null(), &raw mut out_pipe),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_headless_viewport_destroy_pipeline(h_ptr, RaviaGpuPipelineHandle::NONE),
            RaviaStatus::InvalidHandle
        );
        let clear_pass = RaviaViewportPassDesc {
            commands: std::ptr::null(),
            inline_uniform_bytes: std::ptr::null(),
            command_count: 0,
            inline_uniform_len: 0,
            clear_r: 0.2,
            clear_g: 0.4,
            clear_b: 0.6,
            clear_a: 1.0,
            clear_depth: 1.0,
            load_op: LOAD_OP_CLEAR,
            depth_load_op: DEPTH_LOAD_OP_NONE,
            reserved: 0,
        };
        assert_eq!(
            ravia_headless_viewport_execute_pass(h_ptr, out_vp, &raw const clear_pass),
            RaviaStatus::Ok
        );
        assert_eq!(ravia_headless_viewport_purge(h_ptr, 1), RaviaStatus::Ok);
        assert_eq!(
            ravia_headless_viewport_destroy(h_ptr, out_vp),
            RaviaStatus::Ok
        );
    }
}

#[test]
fn viewport_draw_range_overflow_and_half_zero_scissor_return_invalid_argument() {
    let mut headless = RaviaHeadless::create(32, 32).expect("headless create");
    let vp = headless
        .renderer_mut()
        .create_viewport(RaviaViewportOptions::default())
        .expect("create viewport");
    headless
        .renderer_mut()
        .resize_viewport(vp, 32, 32)
        .expect("resize");

    let wgsl =
        "@vertex fn vs_main(@builtin(vertex_index) idx: u32) -> @builtin(position) vec4<f32> { \
        var p = array<vec2<f32>, 3>(vec2(-1.0, -3.0), vec2(3.0, 1.0), vec2(-1.0, 1.0)); \
        return vec4<f32>(p[idx], 0.0, 1.0); \
    } @fragment fn fs_main() -> @location(0) vec4<f32> { return vec4<f32>(0.0, 1.0, 0.0, 1.0); }";
    let desc = RaviaGpuPipelineDesc {
        wgsl_utf8: wgsl.as_ptr(),
        vertex_entry_utf8: "vs_main".as_ptr(),
        fragment_entry_utf8: "fs_main".as_ptr(),
        vertex_attrs: std::ptr::null(),
        wgsl_len: wgsl.len() as u32,
        vertex_entry_len: 7,
        fragment_entry_len: 7,
        vertex_attr_count: 0,
        vertex_stride: 0,
        topology: TOPOLOGY_TRIANGLE_LIST,
        cull_mode: CULL_MODE_NONE,
        blend_mode: BLEND_MODE_REPLACE,
        depth_mode: DEPTH_MODE_NONE,
        uniform_binding_size: 0,
        sample_count: 0,
        reserved: 0,
    };
    let pipe = headless
        .renderer_mut()
        .create_viewport_pipeline(&desc)
        .expect("pipeline");

    let base_cmd = RaviaGpuDrawCmd {
        pipeline: pipe,
        vertex_or_index_count: 3,
        instance_count: 1,
        ..RaviaGpuDrawCmd::default()
    };
    let bad_cmds = [
        RaviaGpuDrawCmd {
            first_instance: u32::MAX,
            ..base_cmd
        },
        RaviaGpuDrawCmd {
            first_vertex_or_index: u32::MAX,
            ..base_cmd
        },
        RaviaGpuDrawCmd {
            scissor_w: 16,
            scissor_h: 0,
            ..base_cmd
        },
        RaviaGpuDrawCmd {
            scissor_w: 0,
            scissor_h: 16,
            ..base_cmd
        },
    ];
    let make_pass = |cmds: &[RaviaGpuDrawCmd]| RaviaViewportPassDesc {
        commands: cmds.as_ptr(),
        inline_uniform_bytes: std::ptr::null(),
        command_count: cmds.len() as u32,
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

    for bad in bad_cmds {
        let cmds = [bad];
        let pass = make_pass(&cmds);
        assert_eq!(
            headless
                .renderer_mut()
                .execute_viewport_pass(vp, &pass, &cmds, &[]),
            Err(RaviaStatus::InvalidArgument)
        );
    }

    // Confirm subsequent valid pass succeeds cleanly (no leaked wgpu error scope).
    let ok_cmds = [base_cmd];
    let ok_pass = make_pass(&ok_cmds);
    headless
        .renderer_mut()
        .execute_viewport_pass(vp, &ok_pass, &ok_cmds, &[])
        .expect("valid pass after rejected commands");
}

#[test]
fn viewport_multiple_shrinking_backings_recover_after_budget_reduction() {
    let mut headless = RaviaHeadless::create(64, 64).expect("headless create");
    headless.renderer_mut().set_viewport_budget(64 * 1024);

    let vp_a = headless
        .renderer_mut()
        .create_viewport(RaviaViewportOptions::default())
        .expect("create A");
    let vp_b = headless
        .renderer_mut()
        .create_viewport(RaviaViewportOptions::default())
        .expect("create B");

    // Two 64x64 viewports consume 32 KiB total.
    headless
        .renderer_mut()
        .resize_viewport(vp_a, 64, 64)
        .expect("resize A 64x64");
    headless
        .renderer_mut()
        .resize_viewport(vp_b, 64, 64)
        .expect("resize B 64x64");
    assert_eq!(
        headless.renderer_mut().viewport_stats().resident_bytes,
        32 * 1024
    );

    // Lower budget to 16 KiB; shrinking A alone to 32x64 (8 KiB) projects 24 KiB > 16 KiB,
    // yet must be permitted because it strictly reduces residency toward the budget.
    headless.renderer_mut().set_viewport_budget(16 * 1024);
    headless
        .renderer_mut()
        .resize_viewport(vp_a, 32, 64)
        .expect("shrink A toward lowered budget");
    assert_eq!(
        headless.renderer_mut().viewport_stats().resident_bytes,
        24 * 1024
    );

    // Growth while still over budget must still be rejected.
    assert_eq!(
        headless.renderer_mut().resize_viewport(vp_a, 64, 64),
        Err(RaviaStatus::BudgetExceeded)
    );

    // Shrinking B to 32x64 (8 KiB) brings combined residency right into the 16 KiB budget.
    headless
        .renderer_mut()
        .resize_viewport(vp_b, 32, 64)
        .expect("shrink B into lowered budget");
    assert_eq!(
        headless.renderer_mut().viewport_stats().resident_bytes,
        16 * 1024
    );
}

#[test]
fn viewport_alloc_fault_color_and_depth_invalidate_cache_and_recover_on_retry() {
    let mut headless = RaviaHeadless::create(64, 64).expect("headless create");
    let mut ctx = RaviaContext::new();
    let vp = headless
        .renderer_mut()
        .create_viewport(RaviaViewportOptions {
            depth_format: VIEWPORT_DEPTH_24_PLUS,
            sample_count: 1,
            flags: 0,
            reserved: 0,
        })
        .expect("create depth viewport");

    // 64x64 RGBA8 + Depth24Plus = 32 KiB.
    headless
        .renderer_mut()
        .resize_viewport(vp, 64, 64)
        .expect("initial resize");

    // Render a full frame so cached redraw is valid.
    let nodes = [make_viewport_node(vp, make_box_style(64.0, 64.0))];
    let palette = ThemePalette::default();
    let _ = render_single_viewport_scene(&mut headless, &mut ctx, &nodes, 64, 64);
    let _ = headless
        .set_theme_and_redraw_rgba8(&palette, None)
        .expect("cached redraw valid before fault");

    // 1. Over-budget destructive shrink with injected COLOR OOM:
    //    must drop old backing, invalidate cached frames even on Err(OutOfMemory), and recover on retry.
    headless.renderer_mut().set_viewport_budget(16 * 1024);
    headless
        .renderer_mut()
        .inject_viewport_alloc_fault(ViewportAllocFault::FailNextColor);
    assert_eq!(
        headless.renderer_mut().resize_viewport(vp, 32, 32),
        Err(RaviaStatus::OutOfMemory)
    );
    let stats = headless.renderer_mut().viewport_stats();
    assert_eq!(stats.resident_bytes, 0);
    assert_eq!(stats.allocated_texture_count, 0);
    assert_eq!(
        headless.set_theme_and_redraw_rgba8(&palette, None),
        Err(RaviaStatus::CacheInvalidated)
    );

    // Retry succeeds cleanly (32x32 color+depth = 8 KiB <= 16 KiB).
    headless
        .renderer_mut()
        .resize_viewport(vp, 32, 32)
        .expect("retry after color OOM");
    assert_eq!(
        headless.renderer_mut().viewport_stats().resident_bytes,
        8 * 1024
    );
    let _ = render_single_viewport_scene(&mut headless, &mut ctx, &nodes, 64, 64);

    // 2. Over-budget destructive shrink with injected DEPTH OOM:
    //    must clean up newly created color texture, invalidate cached frames, and recover on retry.
    headless.renderer_mut().set_viewport_budget(4 * 1024);
    headless
        .renderer_mut()
        .inject_viewport_alloc_fault(ViewportAllocFault::FailNextDepth);
    assert_eq!(
        headless.renderer_mut().resize_viewport(vp, 16, 16),
        Err(RaviaStatus::OutOfMemory)
    );
    let stats2 = headless.renderer_mut().viewport_stats();
    assert_eq!(stats2.resident_bytes, 0);
    assert_eq!(stats2.allocated_texture_count, 0);
    assert_eq!(
        headless.set_theme_and_redraw_rgba8(&palette, None),
        Err(RaviaStatus::CacheInvalidated)
    );

    // Retry succeeds cleanly (16x16 color+depth = 2 KiB <= 4 KiB).
    headless
        .renderer_mut()
        .resize_viewport(vp, 16, 16)
        .expect("retry after depth OOM");
    assert_eq!(
        headless.renderer_mut().viewport_stats().resident_bytes,
        2 * 1024
    );
}

#[test]
fn viewport_alloc_fault_view_bindgroup_boundary_shrink_and_non_destructive_oom() {
    let mut headless = RaviaHeadless::create(64, 64).expect("headless create");
    let mut ctx = RaviaContext::new();
    let vp = headless
        .renderer_mut()
        .create_viewport(RaviaViewportOptions {
            depth_format: VIEWPORT_DEPTH_24_PLUS,
            sample_count: 1,
            flags: 0,
            reserved: 0,
        })
        .expect("create depth viewport");
    let nodes = [make_viewport_node(vp, make_box_style(64.0, 64.0))];
    let palette = ThemePalette::default();

    // 1. Exact budget-boundary shrink (resident == budget == 32 KiB; shrinking to 8 KiB has
    //    transient peak 40 KiB > 32 KiB so old backing is released before replacement):
    //    test color-view, bind-group, and depth-view OOM faults + CacheInvalidated + retry.
    for fault in [
        ViewportAllocFault::FailNextColorView,
        ViewportAllocFault::FailNextBindGroup,
        ViewportAllocFault::FailNextDepthView,
    ] {
        headless.renderer_mut().set_viewport_budget(32 * 1024);
        headless
            .renderer_mut()
            .resize_viewport(vp, 64, 64)
            .expect("allocate at exact 32 KiB budget");
        let _ = render_single_viewport_scene(&mut headless, &mut ctx, &nodes, 64, 64);

        headless.renderer_mut().inject_viewport_alloc_fault(fault);
        assert_eq!(
            headless.renderer_mut().resize_viewport(vp, 32, 32),
            Err(RaviaStatus::OutOfMemory)
        );
        let stats = headless.renderer_mut().viewport_stats();
        assert_eq!(stats.resident_bytes, 0);
        assert_eq!(stats.allocated_texture_count, 0);
        assert_eq!(
            headless.set_theme_and_redraw_rgba8(&palette, None),
            Err(RaviaStatus::CacheInvalidated)
        );

        headless
            .renderer_mut()
            .resize_viewport(vp, 32, 32)
            .expect("retry after boundary shrink OOM");
        assert_eq!(
            headless.renderer_mut().viewport_stats().resident_bytes,
            8 * 1024
        );
    }

    // 2. Non-destructive growth OOM (peak 8 + 32 = 40 KiB <= 64 KiB budget):
    //    must explicitly discard surviving old backing & invalidate cache so accounting agrees.
    headless.renderer_mut().set_viewport_budget(64 * 1024);
    let _ = render_single_viewport_scene(&mut headless, &mut ctx, &nodes, 64, 64);
    headless
        .renderer_mut()
        .inject_viewport_alloc_fault(ViewportAllocFault::FailNextBindGroup);
    assert_eq!(
        headless.renderer_mut().resize_viewport(vp, 64, 64),
        Err(RaviaStatus::OutOfMemory)
    );
    let stats_after_growth_oom = headless.renderer_mut().viewport_stats();
    assert_eq!(stats_after_growth_oom.resident_bytes, 0);
    assert_eq!(stats_after_growth_oom.allocated_texture_count, 0);
    assert_eq!(
        headless.set_theme_and_redraw_rgba8(&palette, None),
        Err(RaviaStatus::CacheInvalidated)
    );

    // Retrying under an exact 32 KiB budget succeeds cleanly because old 8 KiB was discarded.
    headless.renderer_mut().set_viewport_budget(32 * 1024);
    headless
        .renderer_mut()
        .resize_viewport(vp, 64, 64)
        .expect("retry at exact 32 KiB budget after non-destructive OOM");
    assert_eq!(
        headless.renderer_mut().viewport_stats().resident_bytes,
        32 * 1024
    );
}

#[test]
fn viewport_pending_retirement_waits_after_destroy_and_purge() {
    let mut headless = RaviaHeadless::create(64, 64).expect("headless create");
    let mut ctx = RaviaContext::new();
    let opts = RaviaViewportOptions {
        depth_format: VIEWPORT_DEPTH_24_PLUS,
        sample_count: 1,
        flags: 0,
        reserved: 0,
    };

    // 1. Destroy -> allocate on a new handle at the 32 KiB budget boundary waits for retirement.
    headless.renderer_mut().set_viewport_budget(32 * 1024);
    let vp1 = headless
        .renderer_mut()
        .create_viewport(opts)
        .expect("create vp1");
    headless
        .renderer_mut()
        .resize_viewport(vp1, 64, 64)
        .expect("alloc vp1 32 KiB");
    let nodes1 = [make_viewport_node(vp1, make_box_style(64.0, 64.0))];
    let _ = render_single_viewport_scene(&mut headless, &mut ctx, &nodes1, 64, 64);

    headless
        .renderer_mut()
        .destroy_viewport(vp1)
        .expect("destroy vp1");
    assert_eq!(headless.renderer_mut().viewport_stats().resident_bytes, 0);
    assert_eq!(
        headless.renderer_mut().viewport_pending_retirement_bytes(),
        32 * 1024
    );
    assert_eq!(headless.renderer_mut().viewport_retire_wait_count(), 0);

    let vp2 = headless
        .renderer_mut()
        .create_viewport(opts)
        .expect("create vp2");
    headless
        .renderer_mut()
        .resize_viewport(vp2, 64, 64)
        .expect("alloc vp2 32 KiB after retiring vp1");
    assert_eq!(headless.renderer_mut().viewport_retire_wait_count(), 1);
    assert_eq!(
        headless.renderer_mut().viewport_pending_retirement_bytes(),
        0
    );
    assert_eq!(
        headless.renderer_mut().viewport_stats().resident_bytes,
        32 * 1024
    );

    // 2. Non-aggressive purge defers retirement until subsequent allocation needs capacity.
    let nodes2 = [make_viewport_node(vp2, make_box_style(64.0, 64.0))];
    let _ = render_single_viewport_scene(&mut headless, &mut ctx, &nodes2, 64, 64);
    headless.renderer_mut().purge_viewports(false);
    assert_eq!(headless.renderer_mut().viewport_stats().resident_bytes, 0);
    assert_eq!(
        headless.renderer_mut().viewport_pending_retirement_bytes(),
        32 * 1024
    );
    assert_eq!(headless.renderer_mut().viewport_retire_wait_count(), 1);

    headless
        .renderer_mut()
        .resize_viewport(vp2, 32, 32)
        .expect("alloc vp2 8 KiB after retiring purged 32 KiB");
    assert_eq!(headless.renderer_mut().viewport_retire_wait_count(), 2);
    assert_eq!(
        headless.renderer_mut().viewport_pending_retirement_bytes(),
        0
    );

    // 3. Aggressive purge retires immediately, including after an earlier non-aggressive purge
    //    when no active backing remains to purge.
    headless.renderer_mut().purge_viewports(false);
    assert_eq!(
        headless.renderer_mut().viewport_pending_retirement_bytes(),
        8 * 1024
    );
    assert_eq!(headless.renderer_mut().viewport_retire_wait_count(), 2);
    headless.renderer_mut().purge_viewports(true);
    assert_eq!(headless.renderer_mut().viewport_retire_wait_count(), 3);
    assert_eq!(
        headless.renderer_mut().viewport_pending_retirement_bytes(),
        0
    );
    headless
        .renderer_mut()
        .resize_viewport(vp2, 32, 32)
        .expect("alloc vp2 8 KiB after aggressive purge");
    assert_eq!(headless.renderer_mut().viewport_retire_wait_count(), 3);
}

#[test]
fn viewport_pending_retirement_tracks_non_destructive_replacement() {
    let mut headless = RaviaHeadless::create(64, 64).expect("headless create");
    let opts = RaviaViewportOptions {
        depth_format: VIEWPORT_DEPTH_24_PLUS,
        sample_count: 1,
        flags: 0,
        reserved: 0,
    };
    headless.renderer_mut().set_viewport_budget(64 * 1024);

    let vp1 = headless
        .renderer_mut()
        .create_viewport(opts)
        .expect("create vp1");
    headless
        .renderer_mut()
        .resize_viewport(vp1, 32, 32)
        .expect("alloc vp1 8 KiB");

    // Non-destructive growth (8 + 32 = 40 KiB <= 64 KiB) avoids stalling and tracks old 8 KiB.
    headless
        .renderer_mut()
        .resize_viewport(vp1, 64, 64)
        .expect("grow vp1 8 KiB -> 32 KiB under 64 KiB budget");
    assert_eq!(headless.renderer_mut().viewport_retire_wait_count(), 0);
    assert_eq!(
        headless.renderer_mut().viewport_pending_retirement_bytes(),
        8 * 1024
    );

    // Subsequent sibling allocation (32 + 8 + 32 = 72 KiB > 64 KiB) retires old 8 KiB first.
    let vp2 = headless
        .renderer_mut()
        .create_viewport(opts)
        .expect("create vp2");
    headless
        .renderer_mut()
        .resize_viewport(vp2, 64, 64)
        .expect("alloc vp2 32 KiB after retiring vp1 old backing");
    assert_eq!(headless.renderer_mut().viewport_retire_wait_count(), 1);
    assert_eq!(
        headless.renderer_mut().viewport_pending_retirement_bytes(),
        0
    );
    assert_eq!(
        headless.renderer_mut().viewport_stats().resident_bytes,
        64 * 1024
    );
}
