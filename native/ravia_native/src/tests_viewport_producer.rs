//! M10.0 (F0a) native viewport producer seam tests: lifecycle, FFI status codes, and the
//! `three` feature's exclusive, device-keyed renderer adapter.

use std::sync::atomic::{AtomicU32, Ordering};
use std::sync::Arc;

use crate::abi::RaviaStatus;
use crate::abi_viewport::{
    RaviaNativeProducerArgs, RaviaViewportHandle, RaviaViewportOptions, PRODUCER_KIND_CLEAR,
    PRODUCER_KIND_NONE, PRODUCER_KIND_THREE, VIEWPORT_DEPTH_24_PLUS, VIEWPORT_DEPTH_NONE,
};
use crate::ffi_viewport_producer::{
    ravia_headless_viewport_attach_producer, ravia_headless_viewport_render_producer,
    ravia_surface_viewport_attach_producer, ravia_surface_viewport_render_producer,
};
use crate::gpu::viewport::ViewportProducer;
use crate::gpu::viewport_producers::{make_producer, ViewportProducerFrame};
use crate::gpu::RaviaHeadless;
use crate::layout::RaviaContext;
use crate::tests_viewport::{make_box_style, make_viewport_node, render_single_viewport_scene};

const SIZE: u32 = 16;

#[derive(Default)]
struct Counters {
    renders: AtomicU32,
    purges: AtomicU32,
    detaches: AtomicU32,
}

struct CountingProducer(Arc<Counters>);

impl ViewportProducer for CountingProducer {
    fn render(&mut self, frame: &mut ViewportProducerFrame<'_>) -> Result<(), RaviaStatus> {
        assert!(frame.device_key > 0);
        assert_eq!((frame.width_px, frame.height_px), (SIZE, SIZE));
        self.0.renders.fetch_add(1, Ordering::Relaxed);
        Ok(())
    }

    fn on_surface_purged(&mut self) {
        self.0.purges.fetch_add(1, Ordering::Relaxed);
    }

    fn on_detached(&mut self) {
        self.0.detaches.fetch_add(1, Ordering::Relaxed);
    }
}

struct FailingProducer;

impl ViewportProducer for FailingProducer {
    fn render(&mut self, _frame: &mut ViewportProducerFrame<'_>) -> Result<(), RaviaStatus> {
        Err(RaviaStatus::RenderFailed)
    }
}

struct PanickingProducer;

impl ViewportProducer for PanickingProducer {
    fn render(&mut self, _frame: &mut ViewportProducerFrame<'_>) -> Result<(), RaviaStatus> {
        panic!("producer panic");
    }
}

fn counting() -> (Arc<Counters>, Option<Box<dyn ViewportProducer>>) {
    let counters = Arc::new(Counters::default());
    let producer: Box<dyn ViewportProducer> = Box::new(CountingProducer(Arc::clone(&counters)));
    (counters, Some(producer))
}

const fn options(sample_count: u32, depth_format: u32) -> RaviaViewportOptions {
    RaviaViewportOptions {
        depth_format,
        sample_count,
        flags: 0,
        reserved: 0,
    }
}

const fn clear_args(clear: [f32; 4]) -> RaviaNativeProducerArgs {
    RaviaNativeProducerArgs {
        clear,
        handle: 0,
        flags: 0,
        reserved: 0,
    }
}

fn first_pixel(headless: &mut RaviaHeadless, vp: RaviaViewportHandle) -> [u8; 4] {
    let mut ctx = RaviaContext::new();
    let node = make_viewport_node(vp, make_box_style(SIZE as f32, SIZE as f32));
    let rgba = render_single_viewport_scene(headless, &mut ctx, &[node], SIZE, SIZE);
    [rgba[0], rgba[1], rgba[2], rgba[3]]
}

#[test]
fn clear_producer_renders_through_ffi_for_single_and_msaa_viewports() {
    let mut headless = RaviaHeadless::create(SIZE, SIZE).expect("headless");
    let h_ptr = std::ptr::from_mut(&mut headless);
    for (samples, depth) in [(1, VIEWPORT_DEPTH_NONE), (4, VIEWPORT_DEPTH_24_PLUS)] {
        // SAFETY: `h_ptr` points to the live `headless` above for the whole loop body.
        let renderer = unsafe { &mut *h_ptr }.renderer_mut();
        let vp = renderer
            .create_viewport(options(samples, depth))
            .expect("vp");
        renderer.resize_viewport(vp, SIZE, SIZE).expect("resize");
        let args = clear_args([0.0, 1.0, 0.0, 1.0]);
        // SAFETY: Live headless pointer and valid aligned args.
        let status = unsafe {
            ravia_headless_viewport_attach_producer(h_ptr, vp, PRODUCER_KIND_CLEAR, &raw const args)
        };
        assert_eq!(status, RaviaStatus::Ok);
        // SAFETY: Live headless pointer.
        let status = unsafe { ravia_headless_viewport_render_producer(h_ptr, vp, 2.0) };
        assert_eq!(status, RaviaStatus::Ok);
        // SAFETY: Live headless pointer.
        let px = first_pixel(unsafe { &mut *h_ptr }, vp);
        assert_eq!(px, [0, 255, 0, 255], "samples={samples}");
    }
}

#[test]
#[allow(clippy::too_many_lines)]
fn producer_lifecycle_calls_on_detached_exactly_once_per_producer() {
    let mut headless = RaviaHeadless::create(SIZE, SIZE).expect("headless");
    let renderer = headless.renderer_mut();
    let vp = renderer
        .create_viewport(options(1, VIEWPORT_DEPTH_NONE))
        .expect("vp");
    renderer.resize_viewport(vp, SIZE, SIZE).expect("resize");

    // Replace A with B: A detached once.
    let (a, prod_a) = counting();
    renderer
        .set_viewport_producer(vp, prod_a)
        .expect("attach A");
    renderer
        .render_viewport_producer(vp, 1.0)
        .expect("render A");
    assert!(renderer.is_cached_frame_invalidated());
    let (b, prod_b) = counting();
    renderer
        .set_viewport_producer(vp, prod_b)
        .expect("attach B");
    assert_eq!(a.detaches.load(Ordering::Relaxed), 1);
    assert_eq!(a.renders.load(Ordering::Relaxed), 1);

    // Resize keeps the producer; purge notifies it.
    renderer
        .resize_viewport(vp, SIZE, SIZE)
        .expect("same-size resize");
    renderer
        .render_viewport_producer(vp, 1.0)
        .expect("render B");
    renderer.purge_viewports(true);
    assert_eq!(b.purges.load(Ordering::Relaxed), 1);
    assert_eq!(
        renderer.render_viewport_producer(vp, 1.0),
        Err(RaviaStatus::InvalidArgument),
        "purged backing cannot be rendered until resized"
    );
    renderer
        .resize_viewport(vp, SIZE, SIZE)
        .expect("re-allocate");
    renderer
        .render_viewport_producer(vp, 1.0)
        .expect("render after purge");
    assert_eq!(b.renders.load(Ordering::Relaxed), 2);

    // Destroy detaches B once; slot reuse must not detach it again.
    renderer.destroy_viewport(vp).expect("destroy");
    assert_eq!(b.detaches.load(Ordering::Relaxed), 1);
    assert_eq!(
        renderer.render_viewport_producer(vp, 1.0),
        Err(RaviaStatus::InvalidHandle)
    );
    let reused = renderer
        .create_viewport(options(1, VIEWPORT_DEPTH_NONE))
        .expect("reuse slot");
    assert_eq!(reused.id, vp.id);
    assert_eq!(b.detaches.load(Ordering::Relaxed), 1);
    assert_eq!(
        renderer.render_viewport_producer(reused, 1.0),
        Err(RaviaStatus::InvalidHandle),
        "no producer attached"
    );

    // Explicit detach (None), failing producer, then registry drop detaches C once.
    let (c, prod_c) = counting();
    renderer
        .set_viewport_producer(reused, prod_c)
        .expect("attach C");
    renderer
        .set_viewport_producer(reused, None)
        .expect("detach C");
    assert_eq!(c.detaches.load(Ordering::Relaxed), 1);
    renderer
        .resize_viewport(reused, SIZE, SIZE)
        .expect("resize");
    renderer
        .set_viewport_producer(reused, Some(Box::new(FailingProducer)))
        .expect("attach failing");
    assert_eq!(
        renderer.render_viewport_producer(reused, 1.0),
        Err(RaviaStatus::RenderFailed)
    );
    // A panicking producer unwinds to the caller (FFI turns it into a status) without
    // leaving the device's error scope pushed: the next producer still renders cleanly.
    renderer
        .set_viewport_producer(reused, Some(Box::new(PanickingProducer)))
        .expect("attach panicking");
    let unwound = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
        renderer.render_viewport_producer(reused, 1.0)
    }));
    assert!(unwound.is_err());
    let (fifth, prod_e) = counting();
    renderer
        .set_viewport_producer(reused, prod_e)
        .expect("attach E");
    assert!(renderer.render_viewport_producer(reused, 1.0).is_ok());
    assert_eq!(fifth.renders.load(Ordering::Relaxed), 1);
    for bad_dpi in [0.0, -1.0, f32::NAN, f32::INFINITY] {
        assert_eq!(
            renderer.render_viewport_producer(reused, bad_dpi),
            Err(RaviaStatus::InvalidArgument)
        );
    }
    let (d, prod_d) = counting();
    renderer
        .set_viewport_producer(reused, prod_d)
        .expect("attach D");
    drop(headless);
    assert_eq!(d.detaches.load(Ordering::Relaxed), 1);
    assert_eq!(c.detaches.load(Ordering::Relaxed), 1);
}

#[test]
fn producer_ffi_status_codes() {
    let mut headless = RaviaHeadless::create(SIZE, SIZE).expect("headless");
    let vp = headless
        .renderer_mut()
        .create_viewport(options(1, VIEWPORT_DEPTH_NONE))
        .expect("vp");
    headless
        .renderer_mut()
        .resize_viewport(vp, SIZE, SIZE)
        .expect("resize");
    let h_ptr = std::ptr::from_mut(&mut headless);
    let attach = |kind: u32, args: Option<RaviaNativeProducerArgs>| {
        let ptr = args.as_ref().map_or(std::ptr::null(), std::ptr::from_ref);
        // SAFETY: Live headless pointer; `ptr` is null or points to the local `args`.
        unsafe { ravia_headless_viewport_attach_producer(h_ptr, vp, kind, ptr) }
    };
    let ok = clear_args([0.0; 4]);

    assert_eq!(attach(PRODUCER_KIND_CLEAR, None), RaviaStatus::NullPointer);
    assert_eq!(attach(PRODUCER_KIND_NONE, None), RaviaStatus::Ok);
    assert_eq!(attach(9, Some(ok)), RaviaStatus::InvalidArgument);
    for bad in [
        RaviaNativeProducerArgs { flags: 1, ..ok },
        RaviaNativeProducerArgs { reserved: 1, ..ok },
        RaviaNativeProducerArgs { handle: 8, ..ok },
        clear_args([f32::NAN, 0.0, 0.0, 1.0]),
    ] {
        assert_eq!(
            attach(PRODUCER_KIND_CLEAR, Some(bad)),
            RaviaStatus::InvalidArgument
        );
    }
    #[cfg(not(feature = "three"))]
    assert_eq!(
        attach(PRODUCER_KIND_THREE, Some(ok)),
        RaviaStatus::Unsupported
    );
    #[cfg(feature = "three")]
    assert_eq!(
        attach(PRODUCER_KIND_THREE, Some(ok)),
        RaviaStatus::InvalidArgument,
        "null renderer handle"
    );
    assert!(make_producer(PRODUCER_KIND_NONE, &ok)
        .expect("none")
        .is_none());

    // SAFETY: Live headless pointer; rendering with nothing attached is a handled error.
    let status = unsafe { ravia_headless_viewport_render_producer(h_ptr, vp, 1.0) };
    assert_eq!(status, RaviaStatus::InvalidHandle);
    let stale = RaviaViewportHandle {
        id: vp.id,
        generation: vp.generation + 1,
    };
    // SAFETY: Live headless pointer and valid args.
    let status = unsafe {
        ravia_headless_viewport_attach_producer(h_ptr, stale, PRODUCER_KIND_CLEAR, &raw const ok)
    };
    assert_eq!(status, RaviaStatus::InvalidHandle);

    // Null renderer pointers on every entrypoint.
    // SAFETY: Null pointers are rejected before any dereference.
    unsafe {
        assert_eq!(
            ravia_headless_viewport_attach_producer(std::ptr::null_mut(), vp, 1, &raw const ok),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_headless_viewport_render_producer(std::ptr::null_mut(), vp, 1.0),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_viewport_attach_producer(std::ptr::null_mut(), vp, 1, &raw const ok),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_viewport_render_producer(std::ptr::null_mut(), vp, 1.0),
            RaviaStatus::NullPointer
        );
    }
}

#[cfg(feature = "three")]
mod three {
    use std::ffi::c_void;

    use super::{clear_args, first_pixel, options, SIZE};
    use crate::abi::RaviaStatus;
    use crate::abi_viewport::{
        RaviaNativeProducerArgs, RaviaViewportHandle, PRODUCER_KIND_NONE, PRODUCER_KIND_THREE,
        VIEWPORT_DEPTH_24_PLUS, VIEWPORT_DEPTH_NONE,
    };
    use crate::ffi_three::{
        ravia_three_renderer_create, ravia_three_renderer_destroy,
        ravia_three_renderer_set_clear_color, shared_from_handle,
    };
    use crate::gpu::RaviaHeadless;

    fn create_renderer() -> *mut c_void {
        let mut out = std::ptr::null_mut();
        // SAFETY: Valid aligned output pointer.
        assert_eq!(
            unsafe { ravia_three_renderer_create(&raw mut out) },
            RaviaStatus::Ok
        );
        out
    }

    fn three_args(renderer: *mut c_void) -> RaviaNativeProducerArgs {
        RaviaNativeProducerArgs {
            handle: renderer as u64,
            ..clear_args([0.0; 4])
        }
    }

    fn viewport(headless: &mut RaviaHeadless, samples: u32, depth: u32) -> RaviaViewportHandle {
        let renderer = headless.renderer_mut();
        let vp = renderer
            .create_viewport(options(samples, depth))
            .expect("vp");
        renderer.resize_viewport(vp, SIZE, SIZE).expect("resize");
        vp
    }

    #[test]
    #[allow(clippy::too_many_lines)]
    fn three_renderer_is_exclusive_device_keyed_and_outlives_its_handle() {
        let rd = create_renderer();
        // SAFETY: Live renderer handle.
        unsafe {
            assert_eq!(
                ravia_three_renderer_set_clear_color(rd, 0.0, 0.0, 1.0, 1.0),
                RaviaStatus::Ok
            );
            assert_eq!(
                ravia_three_renderer_set_clear_color(rd, f32::NAN, 0.0, 0.0, 1.0),
                RaviaStatus::InvalidArgument
            );
        }
        let args = three_args(rd);

        let mut first = RaviaHeadless::create(SIZE, SIZE).expect("headless 1");
        let vp_a = viewport(&mut first, 4, VIEWPORT_DEPTH_24_PLUS);
        let vp_b = viewport(&mut first, 1, VIEWPORT_DEPTH_NONE);
        let r1 = first.renderer_mut();
        crate::ffi_viewport_producer::attach_viewport_producer_raw(
            r1,
            vp_a,
            PRODUCER_KIND_THREE,
            &args,
        )
        .expect("attach A");
        assert_eq!(
            crate::ffi_viewport_producer::attach_viewport_producer_raw(
                r1,
                vp_b,
                PRODUCER_KIND_THREE,
                &args,
            ),
            Err(RaviaStatus::InvalidArgument),
            "a renderer drives one viewport at a time"
        );
        r1.render_viewport_producer(vp_a, 1.0).expect("render A");
        crate::ffi_viewport_producer::attach_viewport_producer_raw(
            r1,
            vp_a,
            PRODUCER_KIND_THREE,
            &args,
        )
        .expect("re-attaching to the same viewport is idempotent");
        assert_eq!(first_pixel(&mut first, vp_a), [0, 0, 255, 255]);
        let key_first = first.renderer().device_key();
        let shared = shared_from_handle(rd as u64).expect("shared");
        assert_eq!(shared.with_renderer(|r| r.device_key()), Some(key_first));

        // Detaching releases the claim; attach to B now succeeds.
        let r1 = first.renderer_mut();
        crate::ffi_viewport_producer::attach_viewport_producer_raw(
            r1,
            vp_a,
            PRODUCER_KIND_NONE,
            &args,
        )
        .expect("detach A");
        crate::ffi_viewport_producer::attach_viewport_producer_raw(
            r1,
            vp_b,
            PRODUCER_KIND_THREE,
            &args,
        )
        .expect("attach B");
        r1.render_viewport_producer(vp_b, 1.0).expect("render B");

        // Destroying the viewport releases the claim; a new device gets a new key.
        r1.destroy_viewport(vp_b).expect("destroy B");
        let mut second = RaviaHeadless::create(SIZE, SIZE).expect("headless 2");
        let key_second = second.renderer().device_key();
        assert_ne!(key_first, key_second);
        let vp_c = viewport(&mut second, 1, VIEWPORT_DEPTH_NONE);
        crate::ffi_viewport_producer::attach_viewport_producer_raw(
            second.renderer_mut(),
            vp_c,
            PRODUCER_KIND_THREE,
            &args,
        )
        .expect("attach C");

        // Destroying the C# handle keeps the renderer alive for its attached viewport.
        // SAFETY: Live handle, not used afterwards except through the producer's `Arc`.
        assert_eq!(unsafe { ravia_three_renderer_destroy(rd) }, RaviaStatus::Ok);
        second
            .renderer_mut()
            .render_viewport_producer(vp_c, 1.0)
            .expect("render C");
        assert_eq!(shared.with_renderer(|r| r.device_key()), Some(key_second));
        assert_eq!(first_pixel(&mut second, vp_c), [0, 0, 255, 255]);

        // A poisoned renderer lock is recovered on the next render.
        let poisoner = std::sync::Arc::clone(&shared);
        let _ = std::thread::spawn(move || {
            poisoner.with_renderer(|_| panic!("poison the renderer lock"));
        })
        .join();
        assert!(shared.renderer.is_poisoned());
        second
            .renderer_mut()
            .render_viewport_producer(vp_c, 1.0)
            .expect("render after poison");
        drop(second);
        assert!(!shared.attached.load(std::sync::atomic::Ordering::Acquire));
        drop(first);
    }

    #[test]
    fn three_ffi_rejects_null_handles() {
        // SAFETY: Null pointers are rejected before any dereference.
        unsafe {
            assert_eq!(
                ravia_three_renderer_create(std::ptr::null_mut()),
                RaviaStatus::NullPointer
            );
            assert_eq!(
                ravia_three_renderer_destroy(std::ptr::null_mut()),
                RaviaStatus::NullPointer
            );
            assert_eq!(
                ravia_three_renderer_set_clear_color(std::ptr::null_mut(), 0.0, 0.0, 0.0, 1.0),
                RaviaStatus::NullPointer
            );
        }
        assert_eq!(
            shared_from_handle(3).err(),
            Some(RaviaStatus::InvalidArgument),
            "misaligned"
        );
    }
}
