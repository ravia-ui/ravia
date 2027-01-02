//! Panic-safe C ABI for `ravia_three` renderer instances.
//!
//! A renderer handle is a `Box<Arc<ThreeRendererShared>>` turned into a raw pointer. Attaching it
//! to a viewport (`PRODUCER_KIND_THREE`) clones the `Arc`, so destroying the handle while attached
//! keeps the renderer alive until the producer detaches.

use std::ffi::c_void;
use std::panic::AssertUnwindSafe;
use std::sync::Arc;

use ravia_three::abi::{RaviaThreeAbiSizes, RaviaThreeFrameDesc, RaviaThreeInfo};
use ravia_three::FrameInput;

use crate::abi::{ffi_catch, RaviaStatus};
use crate::image_decode::RaviaDecodedImage;
use crate::three_producer::ThreeRendererShared;

mod animation;
mod assets;
mod caps;
mod dynamic;
mod picking;
#[cfg(test)]
mod tests_dynamic;
#[cfg(test)]
mod tests_text;
mod text;

#[cfg(test)]
pub use dynamic::thread_bridge_count as dynamic_bridge_count;

type RendererBox = Arc<ThreeRendererShared>;

/// Resolves a renderer handle (as carried in `RaviaNativeProducerArgs::handle`) to a new `Arc`.
///
/// # Errors
/// [`RaviaStatus::InvalidArgument`] when `handle` is null or misaligned.
pub fn shared_from_handle(handle: u64) -> Result<Arc<ThreeRendererShared>, RaviaStatus> {
    let ptr =
        usize::try_from(handle).map_err(|_| RaviaStatus::InvalidArgument)? as *const RendererBox;
    if ptr.is_null() || !ptr.is_aligned() {
        return Err(RaviaStatus::InvalidArgument);
    }
    // SAFETY: Non-null aligned pointer produced by `ravia_three_renderer_create` and not yet passed
    // to `ravia_three_renderer_destroy` (caller contract); only a shared borrow is taken.
    Ok(Arc::clone(unsafe { &*ptr }))
}

/// Creates a native 3D renderer and writes its opaque handle to `out_renderer`.
///
/// # Safety
/// `out_renderer` must be a valid, aligned, writable pointer.
#[no_mangle]
pub unsafe extern "C" fn ravia_three_renderer_create(
    out_renderer: *mut *mut c_void,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if out_renderer.is_null() || !out_renderer.is_aligned() {
            return Err(RaviaStatus::NullPointer);
        }
        let raw = Box::into_raw(Box::new(Arc::new(ThreeRendererShared::new())));
        // SAFETY: Non-null aligned output pointer checked above.
        unsafe {
            *out_renderer = raw.cast::<c_void>();
        }
        Ok(())
    }))
}

/// Destroys a renderer handle. A viewport it is attached to keeps rendering it until detached.
///
/// # Safety
/// `renderer` must be a handle from [`ravia_three_renderer_create`] not yet destroyed; it must not
/// be used afterwards.
#[no_mangle]
pub unsafe extern "C" fn ravia_three_renderer_destroy(renderer: *mut c_void) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        let ptr = renderer.cast::<RendererBox>();
        if ptr.is_null() || !ptr.is_aligned() {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Pointer produced by `Box::into_raw` in `ravia_three_renderer_create` (contract).
        drop(unsafe { Box::from_raw(ptr) });
        Ok(())
    }))
}

/// Sets the renderer's linear RGBA clear color (three.js `renderer.setClearColor`). Thread-safe.
///
/// # Safety
/// `renderer` must be a live handle from [`ravia_three_renderer_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_three_renderer_set_clear_color(
    renderer: *mut c_void,
    r: f32,
    g: f32,
    b: f32,
    a: f32,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if ![r, g, b, a].iter().all(|c| c.is_finite()) {
            return Err(RaviaStatus::InvalidArgument);
        }
        let shared = shared_from_handle(renderer as u64).map_err(|_| RaviaStatus::NullPointer)?;
        shared.with_renderer(|rd| {
            rd.set_clear_color(f64::from(r), f64::from(g), f64::from(b), f64::from(a));
        });
        Ok(())
    }))
}

/// Flushes one `renderer.render(scene, camera)` frame (plan `m10a` F1b §6.1): material records,
/// releases, uploads (consumed only once a device is cached; otherwise
/// `RaviaThreeInfo::flags |= INFO_UPLOADS_DEFERRED`), then the culled, sorted draw list the next
/// producer render draws. Writes statistics to `desc.info_out` when non-null. No pointer is kept.
/// Thread-safe (locks the renderer).
///
/// # Safety
/// `renderer` must be a live handle from [`ravia_three_renderer_create`]; `desc` must be null or
/// point to a readable pair of u32s and, for a matching header, a full `RaviaThreeFrameDesc` whose non-null array pointers reference `count`
/// records and whose uploads' `data` reference `byte_len` bytes, all valid for the call;
/// `info_out` must be null or a writable, aligned `RaviaThreeInfo`.
#[no_mangle]
pub unsafe extern "C" fn ravia_three_renderer_submit(
    renderer: *mut c_void,
    desc: *const RaviaThreeFrameDesc,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if desc.is_null() || !desc.is_aligned() {
            return Err(RaviaStatus::NullPointer);
        }
        let shared = shared_from_handle(renderer as u64).map_err(|_| RaviaStatus::NullPointer)?;
        // SAFETY: Only the common two-word header is required until the version and size agree.
        let [version, size] = unsafe { desc.cast::<[u32; 2]>().read() };
        if version != ravia_three::abi::ABI_VERSION
            || size as usize != std::mem::size_of::<RaviaThreeFrameDesc>()
        {
            return Err(RaviaStatus::InvalidArgument);
        }
        // SAFETY: Non-null aligned descriptor readable for the call (caller contract).
        let desc = unsafe { &*desc };
        let info_out = usize::try_from(desc.info_out).map_err(|_| RaviaStatus::InvalidArgument)?
            as *mut RaviaThreeInfo;
        if !info_out.is_null() && !info_out.is_aligned() {
            return Err(RaviaStatus::InvalidArgument);
        }
        // SAFETY: Array and upload pointers are valid for the call (caller contract).
        let input =
            unsafe { FrameInput::from_raw(desc) }.map_err(|_| RaviaStatus::InvalidArgument)?;
        let info = shared
            .with_renderer(|r| r.submit(&input))
            .map_err(|_| RaviaStatus::InvalidArgument)?;
        if !info_out.is_null() {
            // SAFETY: Non-null aligned writable pointer (checked above, caller contract).
            unsafe { info_out.write(info) };
        }
        Ok(())
    }))
}

/// Sets the process-wide scene-target budget in bytes shared first come, first served by every
/// renderer in the process (plan F1b B11; default 256 MiB, C# pushes 80 MiB on iOS/Android).
/// Existing reservations are kept; renderers re-run their quality ladder at their next render.
/// Returns `InvalidArgument` for `0`.
#[no_mangle]
pub extern "C" fn ravia_three_set_target_budget(bytes: u64) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if bytes == 0 {
            return Err(RaviaStatus::InvalidArgument);
        }
        ravia_three::BudgetPool::process().set_budget(bytes);
        Ok(())
    }))
}

/// Sets this renderer's own scene-target cap in bytes (`0` = no per-renderer cap; the process
/// budget still applies). Takes effect at the next producer render. Thread-safe.
///
/// # Safety
/// `renderer` must be a live handle from [`ravia_three_renderer_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_three_renderer_set_max_target_bytes(
    renderer: *mut c_void,
    bytes: u64,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        let shared = shared_from_handle(renderer as u64).map_err(|_| RaviaStatus::NullPointer)?;
        shared.with_renderer(|r| r.set_max_target_bytes((bytes != 0).then_some(bytes)));
        Ok(())
    }))
}

/// Writes a state snapshot without submitting: resident geometry/material counts, the target
/// state of the last producer render (effective samples and pixel ratio, reserved bytes,
/// `degraded`/`over_budget` flags), the total submit count and the resync epoch; the per-frame
/// counters are zero. C# polls it to detect device resyncs. Thread-safe.
///
/// # Safety
/// `renderer` must be a live handle from [`ravia_three_renderer_create`]; `out` must be null or a
/// writable, aligned `RaviaThreeInfo`.
#[no_mangle]
pub unsafe extern "C" fn ravia_three_renderer_query_info(
    renderer: *mut c_void,
    out: *mut RaviaThreeInfo,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if out.is_null() || !out.is_aligned() {
            return Err(RaviaStatus::NullPointer);
        }
        let shared = shared_from_handle(renderer as u64).map_err(|_| RaviaStatus::NullPointer)?;
        let info = shared.with_renderer(|r| r.query_info());
        // SAFETY: Non-null aligned writable pointer (checked above, caller contract).
        unsafe { out.write(info) };
        Ok(())
    }))
}

/// Drops every GPU object of the renderer, forgets its device key and bumps its resync epoch once,
/// as a device change does (C# calls it on `OnGpuDeviceLost`; tests use it to force a resync).
/// The next producer render caches the device without a second reset; C# re-sends all uploads.
/// Thread-safe.
///
/// # Safety
/// `renderer` must be a live handle from [`ravia_three_renderer_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_three_renderer_reset_gpu_state(
    renderer: *mut c_void,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        let shared = shared_from_handle(renderer as u64).map_err(|_| RaviaStatus::NullPointer)?;
        shared.with_renderer(ravia_three::Renderer::forget_device);
        Ok(())
    }))
}

/// Writes a read-only view of a decoded image's straight-alpha RGBA8 pixels (plan F2b D9): the
/// pointer to its first byte in `out_ptr` and its byte length (`decoded_width × decoded_height × 4`)
/// in `out_len`, for a `RaviaThreeTexture` record. Ownership is not transferred: the view is valid
/// only while `decoded` lives (until [`crate::ravia_decoded_image_free`]); C# holds a reference on
/// the image's handle until the `submit` that reads the view returns.
///
/// # Errors
/// [`RaviaStatus::NullPointer`] when any pointer is null or misaligned.
///
/// # Safety
/// `decoded` must be null or a live image from `ravia_image_decode_fit` or `ravia_image_decode`
/// (not freed, not staged); `out_ptr` and `out_len` must be null or writable, aligned `u64`s.
#[no_mangle]
pub unsafe extern "C" fn ravia_three_decoded_image_pixels(
    decoded: *const RaviaDecodedImage,
    out_ptr: *mut u64,
    out_len: *mut u64,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if decoded.is_null()
            || !decoded.is_aligned()
            || out_ptr.is_null()
            || !out_ptr.is_aligned()
            || out_len.is_null()
            || !out_len.is_aligned()
        {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned pointer to a live decoded image (caller contract); only a
        // shared borrow is taken and no pointer into it is retained.
        let image = unsafe { &*decoded };
        // SAFETY: Non-null aligned writable outputs (checked above, caller contract).
        unsafe {
            out_ptr.write(image.rgba8.as_ptr() as u64);
            out_len.write(image.rgba8.len() as u64);
        }
        Ok(())
    }))
}

/// Drops every GPU texture, texture-bearing bind group and sampler of the renderer and returns
/// their bytes (plan F2b D9/D10: C# calls it when the app is backgrounded or memory is critical,
/// then marks its textures non-resident and re-uploads them lazily). Thread-safe (locks the
/// renderer); call it while no frame of this renderer is being produced.
///
/// # Errors
/// [`RaviaStatus::NullPointer`] when `renderer` is null or misaligned.
///
/// # Safety
/// `renderer` must be a live handle from [`ravia_three_renderer_create`].
#[no_mangle]
pub unsafe extern "C" fn ravia_three_renderer_purge_textures(renderer: *mut c_void) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        let shared = shared_from_handle(renderer as u64).map_err(|_| RaviaStatus::NullPointer)?;
        shared.with_renderer(ravia_three::Renderer::purge_textures);
        Ok(())
    }))
}

/// Writes the byte sizes of the flush structs (C# parity check against its mirrors).
///
/// # Safety
/// `out` must be null or a writable, aligned `RaviaThreeAbiSizes`.
#[no_mangle]
pub unsafe extern "C" fn ravia_three_abi_sizes(out: *mut RaviaThreeAbiSizes) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        if out.is_null() || !out.is_aligned() {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null aligned writable pointer (checked above, caller contract).
        unsafe { out.write(RaviaThreeAbiSizes::CURRENT) };
        Ok(())
    }))
}

#[cfg(test)]
mod tests {
    use std::ffi::c_void;

    use ravia_three::abi::{
        RaviaThreeAbiSizes, RaviaThreeDrawItem, RaviaThreeFrameDesc, RaviaThreeInfo,
        RaviaThreeMaterialRecord, RaviaThreeUpload, ABI_VERSION, ATTR_INDEX, ATTR_POSITION,
        COLOR_SPACE_SRGB, COMPONENT_F32, COMPONENT_U16, DRAW_COUNT_ALL, FRAME_ALPHA,
        FRAME_AUTO_CLEAR, FRAME_MULTISAMPLE, FRAME_SORT_OBJECTS, INFO_DEGRADED, INFO_OVER_BUDGET,
        INFO_UPLOADS_DEFERRED, MATERIAL_BASIC, MAT_DEPTH_TEST, MAT_DEPTH_WRITE, MAT_VISIBLE,
    };

    use super::{
        ravia_three_abi_sizes, ravia_three_decoded_image_pixels, ravia_three_renderer_create,
        ravia_three_renderer_destroy, ravia_three_renderer_purge_textures,
        ravia_three_renderer_query_info, ravia_three_renderer_reset_gpu_state,
        ravia_three_renderer_set_max_target_bytes, ravia_three_renderer_submit,
        ravia_three_set_target_budget,
    };
    use crate::abi::RaviaStatus;
    use crate::abi_viewport::{
        RaviaNativeProducerArgs, RaviaViewportOptions, PRODUCER_KIND_THREE, VIEWPORT_DEPTH_NONE,
    };
    use crate::gpu::RaviaHeadless;
    use crate::image_decode::RaviaDecodedImage;
    use crate::layout::RaviaContext;
    use crate::tests_viewport::{make_box_style, make_viewport_node, render_single_viewport_scene};

    const SIZE: u32 = 16;

    /// A quad covering the viewport centre (camera at the origin looking down -z).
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

    /// WebGPU perspective, fov 90°, aspect 1, near 0.1, far 10.
    fn projection() -> [f32; 16] {
        let (near, far) = (0.1f32, 10.0f32);
        let mut m = [0.0; 16];
        m[0] = 1.0;
        m[5] = 1.0;
        m[10] = -far / (far - near);
        m[11] = -1.0;
        m[14] = -far * near / (far - near);
        m
    }

    struct Frame {
        items: [RaviaThreeDrawItem; 1],
        materials: [RaviaThreeMaterialRecord; 1],
        uploads: [RaviaThreeUpload; 2],
        info: RaviaThreeInfo,
    }

    impl Frame {
        fn new() -> Self {
            let item = RaviaThreeDrawItem {
                world: identity(),
                sphere: [0.0, 0.0, -2.0, 1.5],
                geometry: 1,
                material: 1,
                object_id: 1,
                flags: 1,
                draw_count: DRAW_COUNT_ALL,
                ..RaviaThreeDrawItem::default()
            };
            let material = RaviaThreeMaterialRecord {
                slot: 1,
                kind: MATERIAL_BASIC,
                flags: MAT_VISIBLE | MAT_DEPTH_TEST | MAT_DEPTH_WRITE,
                color: [1.0, 0.0, 0.0, 1.0],
                version: 1,
                ..RaviaThreeMaterialRecord::default()
            };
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
            Self {
                items: [item],
                materials: [material],
                uploads,
                info: RaviaThreeInfo::default(),
            }
        }

        fn desc(&mut self) -> RaviaThreeFrameDesc {
            RaviaThreeFrameDesc {
                abi_version: ABI_VERSION,
                struct_size: std::mem::size_of::<RaviaThreeFrameDesc>() as u32,
                view: identity(),
                projection: projection(),
                clear: [0.0, 0.0, 0.0, 1.0],
                flags: FRAME_AUTO_CLEAR | FRAME_SORT_OBJECTS | FRAME_ALPHA,
                exposure: 1.0,
                output_color_space: COLOR_SPACE_SRGB,
                pixel_ratio: 1.0,
                items: self.items.as_ptr() as u64,
                item_count: 1,
                material_count: 1,
                materials: self.materials.as_ptr() as u64,
                uploads: self.uploads.as_ptr() as u64,
                upload_count: 2,
                info_out: std::ptr::from_mut(&mut self.info) as u64,
                ..RaviaThreeFrameDesc::default()
            }
        }
    }

    fn submit(renderer: *mut c_void, desc: &RaviaThreeFrameDesc) -> RaviaStatus {
        // SAFETY: Live handle; `desc` references live arrays owned by the caller's `Frame`.
        unsafe { ravia_three_renderer_submit(renderer, desc) }
    }

    fn centre(
        headless: &mut RaviaHeadless,
        vp: crate::abi_viewport::RaviaViewportHandle,
    ) -> [u8; 4] {
        let mut ctx = RaviaContext::new();
        let node = make_viewport_node(vp, make_box_style(SIZE as f32, SIZE as f32));
        let rgba = render_single_viewport_scene(headless, &mut ctx, &[node], SIZE, SIZE);
        let i = ((SIZE / 2 * SIZE + SIZE / 2) * 4) as usize;
        [rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]]
    }

    #[test]
    fn abi_sizes_export_matches_the_rust_structs() {
        let mut sizes = RaviaThreeAbiSizes::default();
        // SAFETY: Valid output pointer; null is rejected.
        unsafe {
            assert_eq!(ravia_three_abi_sizes(&raw mut sizes), RaviaStatus::Ok);
            assert_eq!(
                ravia_three_abi_sizes(std::ptr::null_mut()),
                RaviaStatus::NullPointer
            );
        }
        assert_eq!(sizes, RaviaThreeAbiSizes::CURRENT);
        assert_eq!(
            sizes.frame_desc as usize,
            std::mem::size_of::<RaviaThreeFrameDesc>()
        );
        // ABI v5 (plan F2d §5): 360-byte descriptor, 72-byte info, 64-byte texture record and
        // 704-byte material-maps record.
        assert_eq!(ABI_VERSION, 5);
        assert_eq!(
            [
                sizes.frame_desc,
                sizes.info,
                sizes.texture,
                sizes.material_maps
            ],
            [360, 72, 64, 704]
        );
    }

    #[test]
    fn decoded_image_pixels_exposes_a_borrowed_view() {
        let image = RaviaDecodedImage {
            natural_width: 2,
            natural_height: 1,
            decoded_width: 2,
            decoded_height: 1,
            rgba8: vec![1, 2, 3, 4, 5, 6, 7, 8],
        };
        let (mut ptr, mut len) = (0u64, 0u64);
        // SAFETY: Live image and writable outputs; null and misaligned pointers are rejected
        // before any access.
        unsafe {
            assert_eq!(
                ravia_three_decoded_image_pixels(&raw const image, &raw mut ptr, &raw mut len),
                RaviaStatus::Ok
            );
            assert_eq!(
                ravia_three_decoded_image_pixels(std::ptr::null(), &raw mut ptr, &raw mut len),
                RaviaStatus::NullPointer
            );
            assert_eq!(
                ravia_three_decoded_image_pixels(
                    &raw const image,
                    std::ptr::null_mut(),
                    &raw mut len
                ),
                RaviaStatus::NullPointer
            );
            assert_eq!(
                ravia_three_decoded_image_pixels(
                    &raw const image,
                    &raw mut ptr,
                    std::ptr::null_mut()
                ),
                RaviaStatus::NullPointer
            );
            let misaligned = std::ptr::without_provenance_mut::<u64>(1);
            assert_eq!(
                ravia_three_decoded_image_pixels(&raw const image, misaligned, &raw mut len),
                RaviaStatus::NullPointer
            );
            assert_eq!(
                ravia_three_decoded_image_pixels(&raw const image, &raw mut ptr, misaligned),
                RaviaStatus::NullPointer
            );
            let misaligned_image = std::ptr::without_provenance::<RaviaDecodedImage>(1);
            assert_eq!(
                ravia_three_decoded_image_pixels(misaligned_image, &raw mut ptr, &raw mut len),
                RaviaStatus::NullPointer
            );
        }
        assert_eq!(ptr, image.rgba8.as_ptr() as u64);
        assert_eq!(len, 8);
    }

    #[test]
    fn purge_textures_export_checks_the_handle() {
        let mut renderer = std::ptr::null_mut();
        // SAFETY: Valid output pointer; live handle afterwards; null and misaligned handles are
        // rejected before any access.
        unsafe {
            assert_eq!(
                ravia_three_renderer_create(&raw mut renderer),
                RaviaStatus::Ok
            );
            assert_eq!(
                ravia_three_renderer_purge_textures(std::ptr::null_mut()),
                RaviaStatus::NullPointer
            );
            assert_eq!(
                ravia_three_renderer_purge_textures(std::ptr::without_provenance_mut(1)),
                RaviaStatus::NullPointer
            );
            assert_eq!(
                ravia_three_renderer_purge_textures(renderer),
                RaviaStatus::Ok
            );
            let mut info = RaviaThreeInfo::default();
            assert_eq!(
                ravia_three_renderer_query_info(renderer, &raw mut info),
                RaviaStatus::Ok
            );
            assert_eq!((info.textures, info.texture_bytes), (0, 0));
            assert_eq!(ravia_three_renderer_destroy(renderer), RaviaStatus::Ok);
        }
    }

    #[test]
    fn submit_validates_and_draws_through_the_three_producer() {
        let mut renderer = std::ptr::null_mut();
        // SAFETY: Valid output pointer.
        assert_eq!(
            unsafe { ravia_three_renderer_create(&raw mut renderer) },
            RaviaStatus::Ok
        );
        let mut frame = Frame::new();

        let bad_version = RaviaThreeFrameDesc {
            abi_version: ABI_VERSION + 1,
            ..frame.desc()
        };
        assert_eq!(submit(renderer, &bad_version), RaviaStatus::InvalidArgument);
        let bad_size = RaviaThreeFrameDesc {
            struct_size: 8,
            ..frame.desc()
        };
        assert_eq!(submit(renderer, &bad_size), RaviaStatus::InvalidArgument);
        let null_items = RaviaThreeFrameDesc {
            items: 0,
            ..frame.desc()
        };
        assert_eq!(submit(renderer, &null_items), RaviaStatus::InvalidArgument);
        let misaligned_info = RaviaThreeFrameDesc {
            info_out: frame.desc().info_out + 1,
            ..frame.desc()
        };
        assert_eq!(
            submit(renderer, &misaligned_info),
            RaviaStatus::InvalidArgument
        );
        // SAFETY: Null descriptor / null renderer are rejected before any dereference.
        unsafe {
            assert_eq!(
                ravia_three_renderer_submit(renderer, std::ptr::null()),
                RaviaStatus::NullPointer
            );
            assert_eq!(
                ravia_three_renderer_submit(std::ptr::null_mut(), &frame.desc()),
                RaviaStatus::NullPointer
            );
        }

        // Before any producer render no device is cached: uploads are deferred.
        let desc = frame.desc();
        assert_eq!(submit(renderer, &desc), RaviaStatus::Ok);
        assert_ne!(frame.info.flags & INFO_UPLOADS_DEFERRED, 0);
        assert_eq!((frame.info.calls, frame.info.draw_calls), (1, 0));

        let mut headless = RaviaHeadless::create(SIZE, SIZE).expect("headless");
        let r = headless.renderer_mut();
        let vp = r
            .create_viewport(RaviaViewportOptions {
                depth_format: VIEWPORT_DEPTH_NONE,
                sample_count: 1,
                flags: 0,
                reserved: 0,
            })
            .expect("viewport");
        r.resize_viewport(vp, SIZE, SIZE).expect("resize");
        let args = RaviaNativeProducerArgs {
            clear: [0.0; 4],
            handle: renderer as u64,
            flags: 0,
            reserved: 0,
        };
        crate::ffi_viewport_producer::attach_viewport_producer_raw(
            r,
            vp,
            PRODUCER_KIND_THREE,
            &args,
        )
        .expect("attach");
        r.render_viewport_producer(vp, 1.0)
            .expect("render (caches the device)");

        let desc = frame.desc();
        assert_eq!(submit(renderer, &desc), RaviaStatus::Ok);
        assert_eq!(frame.info.flags & INFO_UPLOADS_DEFERRED, 0);
        assert_eq!(
            (
                frame.info.calls,
                frame.info.draw_calls,
                frame.info.triangles,
                frame.info.geometries
            ),
            (2, 1, 2, 1)
        );
        headless
            .renderer_mut()
            .render_viewport_producer(vp, 1.0)
            .expect("render the scene");
        assert_eq!(centre(&mut headless, vp), [255, 0, 0, 255]);

        // SAFETY: Live handle, not used afterwards.
        assert_eq!(
            unsafe { ravia_three_renderer_destroy(renderer) },
            RaviaStatus::Ok
        );
        // The attached producer keeps rendering the last frame after the handle is destroyed.
        headless
            .renderer_mut()
            .render_viewport_producer(vp, 1.0)
            .expect("render after destroy");
        assert_eq!(centre(&mut headless, vp), [255, 0, 0, 255]);
    }

    #[test]
    #[allow(clippy::too_many_lines)]
    fn budget_cap_query_and_reset_exports() {
        // Re-setting the current process budget is harmless for parallel tests; 0 is rejected.
        let budget = ravia_three::BudgetPool::process().budget();
        assert_eq!(ravia_three_set_target_budget(budget), RaviaStatus::Ok);
        assert_eq!(
            ravia_three_set_target_budget(0),
            RaviaStatus::InvalidArgument
        );
        assert_eq!(ravia_three::BudgetPool::process().budget(), budget);

        let mut renderer = std::ptr::null_mut();
        // SAFETY: Valid output pointer.
        assert_eq!(
            unsafe { ravia_three_renderer_create(&raw mut renderer) },
            RaviaStatus::Ok
        );
        let mut info = RaviaThreeInfo::default();
        // SAFETY: Live handle and valid pointers; null handles/outputs are rejected.
        unsafe {
            assert_eq!(
                ravia_three_renderer_set_max_target_bytes(renderer, 1),
                RaviaStatus::Ok
            );
            assert_eq!(
                ravia_three_renderer_set_max_target_bytes(std::ptr::null_mut(), 1),
                RaviaStatus::NullPointer
            );
            assert_eq!(
                ravia_three_renderer_query_info(renderer, std::ptr::null_mut()),
                RaviaStatus::NullPointer
            );
            assert_eq!(
                ravia_three_renderer_query_info(std::ptr::null_mut(), &raw mut info),
                RaviaStatus::NullPointer
            );
            assert_eq!(
                ravia_three_renderer_reset_gpu_state(std::ptr::null_mut()),
                RaviaStatus::NullPointer
            );
        }

        let mut frame = Frame::new();
        let mut headless = RaviaHeadless::create(SIZE, SIZE).expect("headless");
        let r = headless.renderer_mut();
        let vp = r
            .create_viewport(RaviaViewportOptions {
                depth_format: VIEWPORT_DEPTH_NONE,
                sample_count: 1,
                flags: 0,
                reserved: 0,
            })
            .expect("viewport");
        r.resize_viewport(vp, SIZE, SIZE).expect("resize");
        let args = RaviaNativeProducerArgs {
            clear: [0.0; 4],
            handle: renderer as u64,
            flags: 0,
            reserved: 0,
        };
        crate::ffi_viewport_producer::attach_viewport_producer_raw(
            r,
            vp,
            PRODUCER_KIND_THREE,
            &args,
        )
        .expect("attach");
        r.render_viewport_producer(vp, 1.0).expect("cache device");
        let desc = RaviaThreeFrameDesc {
            flags: frame.desc().flags | FRAME_MULTISAMPLE,
            ..frame.desc()
        };
        assert_eq!(submit(renderer, &desc), RaviaStatus::Ok);
        headless
            .renderer_mut()
            .render_viewport_producer(vp, 1.0)
            .expect("render at the ladder floor");
        assert_eq!(centre(&mut headless, vp), [255, 0, 0, 255]);

        // SAFETY: Live handle, valid output pointer.
        unsafe {
            assert_eq!(
                ravia_three_renderer_query_info(renderer, &raw mut info),
                RaviaStatus::Ok
            );
        }
        assert_eq!(info.sample_count, 1);
        assert_eq!(
            info.flags & (INFO_DEGRADED | INFO_OVER_BUDGET),
            INFO_DEGRADED | INFO_OVER_BUDGET
        );
        assert_eq!((info.geometries, info.materials, info.calls), (1, 1, 1));
        let epoch = info.resync_epoch;

        // SAFETY: Live handle, valid output pointer.
        unsafe {
            assert_eq!(
                ravia_three_renderer_set_max_target_bytes(renderer, 0),
                RaviaStatus::Ok
            );
            assert_eq!(
                ravia_three_renderer_reset_gpu_state(renderer),
                RaviaStatus::Ok
            );
            assert_eq!(
                ravia_three_renderer_query_info(renderer, &raw mut info),
                RaviaStatus::Ok
            );
        }
        assert_eq!(info.resync_epoch, epoch.wrapping_add(1));
        assert_eq!((info.geometries, info.target_bytes), (0, 0));

        // SAFETY: Live handle, not used afterwards.
        assert_eq!(
            unsafe { ravia_three_renderer_destroy(renderer) },
            RaviaStatus::Ok
        );
    }
}
