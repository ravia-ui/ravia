//! Unit tests for `M13` `abi_m13` and `<GpuViewport>` compute ABI validation.

use std::ptr;

use crate::abi::RaviaStatus;
use crate::abi_viewport::{
    RaviaGpuBufferHandle, GPU_BUFFER_USAGE_COPY_DST, GPU_BUFFER_USAGE_COPY_SRC,
    GPU_BUFFER_USAGE_INDEX, GPU_BUFFER_USAGE_STORAGE, GPU_BUFFER_USAGE_VERTEX,
};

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
