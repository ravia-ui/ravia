//! M10.0 (F0a) 4× MSAA viewport tests: resolve output, VRAM budget formula, validation, and OOM.

use crate::abi::RaviaStatus;
use crate::abi_viewport::{
    RaviaGpuBufferHandle, RaviaGpuDrawCmd, RaviaGpuPipelineDesc, RaviaGpuPipelineHandle,
    RaviaViewportHandle, RaviaViewportOptions, RaviaViewportPassDesc, BLEND_MODE_REPLACE,
    CULL_MODE_NONE, DEPTH_LOAD_OP_CLEAR, DEPTH_LOAD_OP_LOAD, DEPTH_LOAD_OP_NONE,
    DEPTH_MODE_LESS_WRITE, DEPTH_MODE_NONE, LOAD_OP_CLEAR, LOAD_OP_LOAD, TOPOLOGY_TRIANGLE_LIST,
    VIEWPORT_DEPTH_24_PLUS, VIEWPORT_DEPTH_NONE, VIEWPORT_FLAG_EXTERNAL_BACKING,
};
use crate::gpu::viewport::ViewportAllocFault;
use crate::gpu::viewport_alloc::viewport_backing_bytes;
use crate::gpu::RaviaHeadless;
use crate::layout::RaviaContext;
use crate::tests_viewport::{make_box_style, make_viewport_node, render_single_viewport_scene};

const SIZE: u32 = 32;

/// Lower-left half triangle in opaque red: the diagonal edge pixels are partially covered.
const DIAGONAL_WGSL: &str = r"
    @vertex fn vs_main(@builtin(vertex_index) idx: u32) -> @builtin(position) vec4<f32> {
        var p = array<vec2<f32>, 3>(vec2(-1.0, -1.0), vec2(1.0, -1.0), vec2(-1.0, 1.0));
        return vec4<f32>(p[idx], 0.5, 1.0);
    }
    @fragment fn fs_main() -> @location(0) vec4<f32> {
        return vec4<f32>(1.0, 0.0, 0.0, 1.0);
    }
";

fn pipeline_desc(sample_count: u32, depth_mode: u32) -> RaviaGpuPipelineDesc {
    RaviaGpuPipelineDesc {
        wgsl_utf8: DIAGONAL_WGSL.as_ptr(),
        vertex_entry_utf8: "vs_main".as_ptr(),
        fragment_entry_utf8: "fs_main".as_ptr(),
        vertex_attrs: std::ptr::null(),
        wgsl_len: DIAGONAL_WGSL.len() as u32,
        vertex_entry_len: 7,
        fragment_entry_len: 7,
        vertex_attr_count: 0,
        vertex_stride: 0,
        topology: TOPOLOGY_TRIANGLE_LIST,
        cull_mode: CULL_MODE_NONE,
        blend_mode: BLEND_MODE_REPLACE,
        depth_mode,
        uniform_binding_size: 0,
        sample_count,
        reserved: 0,
    }
}

const fn draw(pipeline: RaviaGpuPipelineHandle) -> RaviaGpuDrawCmd {
    RaviaGpuDrawCmd {
        pipeline,
        vertex_buffer: RaviaGpuBufferHandle::NONE,
        index_buffer: RaviaGpuBufferHandle::NONE,
        uniform_offset: 0,
        uniform_len: 0,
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
    }
}

const fn pass(cmd: &RaviaGpuDrawCmd, load_op: u32, depth_load_op: u32) -> RaviaViewportPassDesc {
    RaviaViewportPassDesc {
        commands: std::ptr::from_ref(cmd),
        inline_uniform_bytes: std::ptr::null(),
        command_count: 1,
        inline_uniform_len: 0,
        clear_r: 0.0,
        clear_g: 0.0,
        clear_b: 0.0,
        clear_a: 1.0,
        clear_depth: 1.0,
        load_op,
        depth_load_op,
        reserved: 0,
    }
}

const fn options(sample_count: u32, depth_format: u32) -> RaviaViewportOptions {
    RaviaViewportOptions {
        depth_format,
        sample_count,
        flags: 0,
        reserved: 0,
    }
}

/// Renders the diagonal triangle into a `sample_count` viewport and returns the number of
/// partially covered (anti-aliased) red values in the composited frame.
fn count_blended_edge_pixels(sample_count: u32) -> usize {
    let mut headless = RaviaHeadless::create(SIZE, SIZE).expect("headless");
    let mut ctx = RaviaContext::new();
    let renderer = headless.renderer_mut();
    let pipe = renderer
        .create_viewport_pipeline(&pipeline_desc(sample_count, DEPTH_MODE_NONE))
        .expect("pipeline");
    let vp = renderer
        .create_viewport(options(sample_count, VIEWPORT_DEPTH_NONE))
        .expect("viewport");
    renderer.resize_viewport(vp, SIZE, SIZE).expect("resize");
    let cmd = draw(pipe);
    renderer
        .execute_viewport_pass(
            vp,
            &pass(&cmd, LOAD_OP_CLEAR, DEPTH_LOAD_OP_NONE),
            &[cmd],
            &[],
        )
        .expect("execute pass");
    let node = make_viewport_node(vp, make_box_style(SIZE as f32, SIZE as f32));
    let rgba = render_single_viewport_scene(&mut headless, &mut ctx, &[node], SIZE, SIZE);
    rgba.chunks_exact(4)
        .filter(|px| px[0] > 30 && px[0] < 225)
        .count()
}

#[test]
fn msaa_viewport_resolves_anti_aliased_edges_into_composited_texture() {
    let single = count_blended_edge_pixels(1);
    let msaa = count_blended_edge_pixels(4);
    assert_eq!(single, 0, "single-sample edges must be hard");
    assert!(
        msaa >= (SIZE as usize) / 2,
        "4x MSAA must resolve partially covered edge pixels (got {msaa})"
    );
}

#[test]
fn msaa_budget_formula_matches_resident_bytes_and_depth_draws() {
    let mut headless = RaviaHeadless::create(SIZE, SIZE).expect("headless");
    let renderer = headless.renderer_mut();
    let px = u64::from(SIZE * SIZE);

    let color_only = renderer
        .create_viewport(options(4, VIEWPORT_DEPTH_NONE))
        .expect("msaa color");
    renderer
        .resize_viewport(color_only, SIZE, SIZE)
        .expect("resize");
    assert_eq!(renderer.viewport_stats().resident_bytes, px * 4 + px * 16);

    let with_depth = renderer
        .create_viewport(options(4, VIEWPORT_DEPTH_24_PLUS))
        .expect("msaa depth");
    renderer
        .resize_viewport(with_depth, SIZE, SIZE)
        .expect("resize");
    let expected = viewport_backing_bytes(SIZE, SIZE, false, 4).unwrap()
        + viewport_backing_bytes(SIZE, SIZE, true, 4).unwrap();
    assert_eq!(expected, px * 4 + px * 16 + px * 4 + px * 16 + px * 16);
    assert_eq!(renderer.viewport_stats().resident_bytes, expected);
    assert_eq!(viewport_backing_bytes(SIZE, SIZE, true, 1), Some(px * 8));
    assert_eq!(viewport_backing_bytes(u32::MAX, u32::MAX, true, 4), None);

    // A 4× depth pipeline draws into the 4× depth viewport with a cleared depth attachment.
    let pipe = renderer
        .create_viewport_pipeline(&pipeline_desc(4, DEPTH_MODE_LESS_WRITE))
        .expect("depth pipeline");
    let cmd = draw(pipe);
    renderer
        .execute_viewport_pass(
            with_depth,
            &pass(&cmd, LOAD_OP_CLEAR, DEPTH_LOAD_OP_CLEAR),
            &[cmd],
            &[],
        )
        .expect("msaa depth pass");

    // Budget enforcement uses the MSAA-inclusive size.
    renderer.set_viewport_budget(expected);
    assert_eq!(
        renderer.resize_viewport(color_only, SIZE * 2, SIZE),
        Err(RaviaStatus::BudgetExceeded)
    );

    // Shrinking a live 4× viewport keeps it 4× (a 4× pipeline still draws) at the new size.
    renderer
        .resize_viewport(with_depth, SIZE / 2, SIZE / 2)
        .expect("shrink");
    assert_eq!(
        renderer.viewport_stats().resident_bytes,
        viewport_backing_bytes(SIZE, SIZE, false, 4).unwrap()
            + viewport_backing_bytes(SIZE / 2, SIZE / 2, true, 4).unwrap()
    );
    renderer
        .execute_viewport_pass(
            with_depth,
            &pass(&cmd, LOAD_OP_CLEAR, DEPTH_LOAD_OP_CLEAR),
            &[cmd],
            &[],
        )
        .expect("msaa depth pass after resize");

    // Purge frees every attachment (MSAA color and depth included).
    renderer.purge_viewports(true);
    assert_eq!(renderer.viewport_stats().resident_bytes, 0);

    renderer.destroy_viewport(color_only).expect("destroy");
    renderer.destroy_viewport(with_depth).expect("destroy");
    assert_eq!(renderer.viewport_stats().allocated_texture_count, 0);
}

#[test]
fn msaa_validation_rejects_invalid_combinations() {
    let mut headless = RaviaHeadless::create(SIZE, SIZE).expect("headless");
    let renderer = headless.renderer_mut();

    for bad in [2, 3, 8] {
        assert_eq!(
            renderer.create_viewport(options(bad, VIEWPORT_DEPTH_NONE)),
            Err(RaviaStatus::InvalidArgument)
        );
    }
    let external_msaa = RaviaViewportOptions {
        flags: VIEWPORT_FLAG_EXTERNAL_BACKING,
        ..options(4, VIEWPORT_DEPTH_NONE)
    };
    assert_eq!(
        renderer.create_viewport(external_msaa),
        Err(RaviaStatus::InvalidArgument)
    );
    let normalized = renderer
        .create_viewport(options(0, VIEWPORT_DEPTH_NONE))
        .expect("0 => single-sample");

    for (samples, reserved) in [(2, 0), (8, 0), (4, 1)] {
        let desc = RaviaGpuPipelineDesc {
            reserved,
            ..pipeline_desc(samples, DEPTH_MODE_NONE)
        };
        assert_eq!(
            renderer.create_viewport_pipeline(&desc),
            Err(RaviaStatus::InvalidArgument)
        );
    }

    let msaa = renderer
        .create_viewport(options(4, VIEWPORT_DEPTH_24_PLUS))
        .expect("msaa");
    renderer.resize_viewport(msaa, SIZE, SIZE).expect("resize");
    renderer
        .resize_viewport(normalized, SIZE, SIZE)
        .expect("resize");

    // A 4× viewport cannot take an external (uploaded/imported) backing; its MSAA
    // attachments and resident bytes stay intact.
    let bytes_before = renderer.viewport_stats().resident_bytes;
    let pixels = vec![0u8; (SIZE * SIZE * 4) as usize];
    assert_eq!(
        renderer.upload_viewport_rgba8(msaa, &pixels, SIZE, SIZE, 0, 0),
        Err(RaviaStatus::InvalidArgument)
    );
    assert_eq!(renderer.viewport_stats().resident_bytes, bytes_before);
    let single_pipe = renderer
        .create_viewport_pipeline(&pipeline_desc(1, DEPTH_MODE_LESS_WRITE))
        .expect("single pipe");
    let msaa_pipe = renderer
        .create_viewport_pipeline(&pipeline_desc(4, DEPTH_MODE_LESS_WRITE))
        .expect("msaa pipe");
    let msaa_flat_pipe = renderer
        .create_viewport_pipeline(&pipeline_desc(4, DEPTH_MODE_NONE))
        .expect("msaa flat pipe");

    // Sample-count mismatch in either direction.
    let single_cmd = draw(single_pipe);
    let clear = pass(&single_cmd, LOAD_OP_CLEAR, DEPTH_LOAD_OP_CLEAR);
    assert_eq!(
        renderer.execute_viewport_pass(msaa, &clear, &[single_cmd], &[]),
        Err(RaviaStatus::InvalidArgument)
    );
    let flat_cmd = draw(msaa_flat_pipe);
    let flat = pass(&flat_cmd, LOAD_OP_CLEAR, DEPTH_LOAD_OP_NONE);
    assert_eq!(
        renderer.execute_viewport_pass(normalized, &flat, &[flat_cmd], &[]),
        Err(RaviaStatus::InvalidArgument)
    );

    // MSAA attachments are discarded after resolve, so loads are rejected.
    let msaa_cmd = draw(msaa_pipe);
    for (load, depth_load) in [
        (LOAD_OP_LOAD, DEPTH_LOAD_OP_CLEAR),
        (LOAD_OP_CLEAR, DEPTH_LOAD_OP_LOAD),
    ] {
        assert_eq!(
            renderer.execute_viewport_pass(
                msaa,
                &pass(&msaa_cmd, load, depth_load),
                &[msaa_cmd],
                &[]
            ),
            Err(RaviaStatus::InvalidArgument)
        );
    }
    renderer
        .execute_viewport_pass(
            msaa,
            &pass(&msaa_cmd, LOAD_OP_CLEAR, DEPTH_LOAD_OP_CLEAR),
            &[msaa_cmd],
            &[],
        )
        .expect("valid msaa pass");

    // Adapters without 4× support report Unsupported instead of failing later.
    renderer.override_viewport_msaa4_support(false);
    assert_eq!(
        renderer.create_viewport(options(4, VIEWPORT_DEPTH_NONE)),
        Err(RaviaStatus::Unsupported)
    );
    renderer
        .create_viewport(options(1, VIEWPORT_DEPTH_NONE))
        .expect("single-sample still allowed");
}

#[test]
fn msaa_attachment_oom_rolls_back_and_recovers() {
    let mut headless = RaviaHeadless::create(SIZE, SIZE).expect("headless");
    let renderer = headless.renderer_mut();
    let vp: RaviaViewportHandle = renderer
        .create_viewport(options(4, VIEWPORT_DEPTH_24_PLUS))
        .expect("msaa");

    for fault in [
        ViewportAllocFault::FailNextMsaaColor,
        ViewportAllocFault::FailNextMsaaColorView,
        ViewportAllocFault::FailNextDepth,
    ] {
        renderer.inject_viewport_alloc_fault(fault);
        assert_eq!(
            renderer.resize_viewport(vp, SIZE, SIZE),
            Err(RaviaStatus::OutOfMemory)
        );
        let stats = renderer.viewport_stats();
        assert_eq!(stats.resident_bytes, 0);
        assert_eq!(stats.allocated_texture_count, 0);
    }

    renderer
        .resize_viewport(vp, SIZE, SIZE)
        .expect("retry succeeds");
    assert_eq!(
        renderer.viewport_stats().resident_bytes,
        viewport_backing_bytes(SIZE, SIZE, true, 4).unwrap()
    );
    renderer.purge_viewports(true);
    assert_eq!(renderer.viewport_stats().resident_bytes, 0);
}
