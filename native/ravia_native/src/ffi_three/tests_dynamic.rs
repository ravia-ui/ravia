use super::dynamic::*;
use crate::abi::RaviaStatus;

#[test]
fn dynamic_rejects_bad_handles_and_lengths() {
    assert_eq!(ravia_three_dynamic_clear(0), RaviaStatus::Ok);
    assert_eq!(
        ravia_three_dynamic_clear(usize::MAX),
        RaviaStatus::InvalidHandle
    );
    assert_eq!(
        ravia_three_dynamic_destroy(usize::MAX),
        RaviaStatus::InvalidHandle
    );
    let mut request = Request {
        slot: 1,
        serial: 1,
        width: 1,
        height: 1,
        ..Request::default()
    };
    let meta = crate::abi_video::RaviaVideoFrameMeta::default();
    let data = [0u8; 2];
    // SAFETY: Overflow lengths reject before slicing. Other pointers are live local storage.
    unsafe {
        assert_eq!(
            ravia_three_dynamic_planes(
                0,
                &raw mut request,
                &raw const meta,
                data.as_ptr(),
                u64::MAX,
                1,
                data.as_ptr(),
                2,
                2
            ),
            RaviaStatus::InvalidArgument
        );
        assert_eq!(
            ravia_three_dynamic_planes(
                0,
                &raw mut request,
                &raw const meta,
                data.as_ptr(),
                1,
                1,
                data.as_ptr(),
                2,
                2
            ),
            RaviaStatus::InvalidHandle
        );
        assert_eq!(
            ravia_three_dynamic_create(std::ptr::null_mut(), std::ptr::null_mut()),
            RaviaStatus::NullPointer
        );
    }
}

fn attach() -> (crate::gpu::RaviaHeadless, *mut std::ffi::c_void, usize, u32) {
    use crate::abi_viewport::{
        RaviaNativeProducerArgs, RaviaViewportOptions, PRODUCER_KIND_THREE, VIEWPORT_DEPTH_NONE,
    };
    use crate::gpu::RaviaHeadless;
    let mut renderer = std::ptr::null_mut();
    let mut token = 0_usize;
    // SAFETY: Pointers refer to initialized local outputs.
    unsafe {
        assert_eq!(
            super::ravia_three_renderer_create(&raw mut renderer),
            RaviaStatus::Ok
        );
        assert_eq!(
            ravia_three_dynamic_create(renderer, &raw mut token),
            RaviaStatus::InvalidHandle
        );
    }
    let mut headless = RaviaHeadless::create(16, 16).expect("headless");
    let r = headless.renderer_mut();
    let vp = r
        .create_viewport(RaviaViewportOptions {
            depth_format: VIEWPORT_DEPTH_NONE,
            sample_count: 1,
            flags: 0,
            reserved: 0,
        })
        .expect("viewport");
    r.resize_viewport(vp, 16, 16).expect("size");
    let args = RaviaNativeProducerArgs {
        clear: [0.0; 4],
        handle: renderer as u64,
        flags: 0,
        reserved: 0,
    };
    crate::ffi_viewport_producer::attach_viewport_producer_raw(r, vp, PRODUCER_KIND_THREE, &args)
        .expect("attach");
    r.render_viewport_producer(vp, 1.0).expect("cache device");

    let epoch = super::shared_from_handle(renderer as u64)
        .expect("renderer")
        .with_renderer(|rd| rd.resync_epoch());
    // SAFETY: Live handle and writable output.
    unsafe {
        assert_eq!(
            ravia_three_dynamic_create(renderer, &raw mut token),
            RaviaStatus::Ok
        );
    }
    (headless, renderer, token, epoch)
}

fn stage_canvas(token: usize, request: &mut Request) {
    use crate::abi::{FramePacket, LayoutBox, ThemePalette};
    use crate::abi_m5b1::ELEMENT_KIND_CANVAS;
    use crate::tests_viewport::{make_box_style, make_viewport_node};
    let mut node = make_viewport_node(
        crate::abi_viewport::RaviaViewportHandle::default(),
        make_box_style(16., 16.),
    );
    node.kind = ELEMENT_KIND_CANVAS;
    node.text_utf8_offset = 0;
    node.text_utf8_length = 0;
    let mut layout = LayoutBox::default();
    let packet = FramePacket {
        nodes: &raw const node,
        node_count: 1,
        root_node_index: 0,
        layout_boxes_out: &raw mut layout,
        logical_width: 16.,
        logical_height: 16.,
        dpi_scale: 1.,
        os_text_scale: 1.,
        ..FramePacket::default()
    };
    let palette = ThemePalette::default();
    // SAFETY: Packet references local node, palette and dedicated mutable output.
    unsafe {
        request.flags |= 16;
        assert_eq!(
            ravia_three_dynamic_canvas(
                token,
                std::ptr::from_mut(request),
                &raw const packet,
                &raw const palette
            ),
            RaviaStatus::InvalidArgument
        );
        request.flags &= !16;
        assert_eq!(
            ravia_three_dynamic_canvas(
                token,
                std::ptr::from_mut(request),
                &raw const packet,
                &raw const palette
            ),
            RaviaStatus::Ok
        );
    }
}

#[test]
fn dynamic_stages_are_renderer_scoped_and_single_use() {
    use crate::abi_video::RaviaVideoFrameMeta;
    let (_headless, renderer, token, epoch) = attach();
    let mut request = Request {
        slot: 17,
        epoch,
        serial: 3,
        width: 16,
        height: 16,
        ..Request::default()
    };
    let meta = RaviaVideoFrameMeta {
        width: 16,
        height: 16,
        ..RaviaVideoFrameMeta::default()
    };
    let planes = |req: &mut Request, meta: &RaviaVideoFrameMeta, stride: u32| {
        let y = [127u8; 512];
        let uv = [128u8; 256];
        // SAFETY: All inputs and outputs are local and disjoint.
        unsafe {
            ravia_three_dynamic_planes(
                token,
                req,
                meta,
                y.as_ptr(),
                512,
                stride,
                uv.as_ptr(),
                256,
                stride,
            )
        }
    };
    assert_eq!(planes(&mut request, &meta, 1), RaviaStatus::InvalidArgument);
    assert_eq!(planes(&mut request, &meta, 16), RaviaStatus::Ok);
    assert_ne!(request.ordinal, 0);
    request.ordinal = 0;
    assert_eq!(
        planes(&mut request, &meta, 16),
        RaviaStatus::InvalidArgument
    );
    assert_eq!(ravia_three_dynamic_clear(token), RaviaStatus::Ok);
    let ten_bit = RaviaVideoFrameMeta {
        pixel_format: 1,
        transfer_fn: 2,
        ..meta
    };
    let allowed = super::shared_from_handle(renderer as u64)
        .expect("renderer")
        .with_renderer(|rd| {
            rd.dynamic_device(epoch)
                .expect("device")
                .0
                .features()
                .contains(wgpu::Features::TEXTURE_FORMAT_16BIT_NORM)
        });
    assert_eq!(
        planes(&mut request, &ten_bit, 32),
        if allowed {
            RaviaStatus::Ok
        } else {
            RaviaStatus::UnsupportedFormat
        }
    );
    assert_eq!(ravia_three_dynamic_clear(token), RaviaStatus::Ok);
    request.ordinal = 0;

    // Switching the same slot from a linear to an sRGB stage must replace its
    // storage and select a compatible pipeline for both producers.
    request.flags = 2;
    assert_eq!(planes(&mut request, &meta, 16), RaviaStatus::Ok);
    assert_eq!(ravia_three_dynamic_clear(token), RaviaStatus::Ok);
    request.ordinal = 0;
    stage_canvas(token, &mut request);
    // SAFETY: The renderer is live and not concurrently accessed.
    unsafe {
        assert_eq!(
            super::ravia_three_renderer_reset_gpu_state(renderer),
            RaviaStatus::Ok
        );
    }
    request.ordinal = 0;
    assert_eq!(
        planes(&mut request, &meta, 16),
        RaviaStatus::InvalidArgument
    );
    let worker = std::thread::spawn(move || ravia_three_dynamic_destroy(token));
    assert_eq!(worker.join().expect("finalizer"), RaviaStatus::Ok);
    assert_eq!(ravia_three_dynamic_clear(0), RaviaStatus::Ok);
    assert_eq!(ravia_three_dynamic_clear(token), RaviaStatus::InvalidHandle);
    // SAFETY: Last use of this renderer handle.
    unsafe {
        assert_eq!(
            super::ravia_three_renderer_destroy(renderer),
            RaviaStatus::Ok
        );
    }
}
