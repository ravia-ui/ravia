use std::ffi::c_void;
use std::ptr;
#[cfg(target_vendor = "apple")]
use std::sync::atomic::{AtomicUsize, Ordering};

use crate::abi::{
    ColorToken, Corners, Dimension, DimensionUnit, Edges, ElementNode, FramePacket, LayoutBox,
    RaviaStatus, Style, ThemePalette, ELEMENT_KIND_GPU_VIEWPORT, LITERAL_PALETTE_SENTINEL,
    NONE_INDEX,
};
use crate::abi_viewport::{
    RaviaViewportHandle, RaviaViewportOptions, RaviaViewportStats, VIEWPORT_DEPTH_NONE,
    VIEWPORT_FLAG_EXTERNAL_BACKING, VIEWPORT_FLAG_FLIP_Y, VIEWPORT_FLAG_PIXEL_CENTERED,
    VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
};
use crate::ffi_viewport::{
    ravia_headless_viewport_create, ravia_headless_viewport_destroy,
    ravia_headless_viewport_get_stats, ravia_headless_viewport_purge,
    ravia_headless_viewport_resize, ravia_headless_viewport_set_budget,
};
use crate::ffi_viewport_external::{
    ravia_headless_viewport_clear_external_backing, ravia_headless_viewport_import_apple_iosurface,
    ravia_headless_viewport_poll_external, ravia_headless_viewport_upload_rgba8,
    ravia_surface_viewport_clear_external_backing, ravia_surface_viewport_import_apple_iosurface,
    ravia_surface_viewport_poll_external, ravia_surface_viewport_upload_rgba8,
};
use crate::gpu::RaviaHeadless;
use crate::layout::RaviaContext;

#[allow(clippy::too_many_lines)]
fn make_vp_node(w: f32, h: f32, handle: RaviaViewportHandle) -> ElementNode {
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
        style: Style {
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
            line_height: 1.2,
            background: ColorToken {
                palette_index: LITERAL_PALETTE_SENTINEL,
                reserved: 0,
                literal_rgba8: 0,
            },
            border_color: ColorToken {
                palette_index: LITERAL_PALETTE_SENTINEL,
                reserved: 0,
                literal_rgba8: 0,
            },
            text_color: ColorToken {
                palette_index: LITERAL_PALETTE_SENTINEL,
                reserved: 0,
                literal_rgba8: 0xFFFF_FFFF,
            },
            shadow_color: ColorToken {
                palette_index: LITERAL_PALETTE_SENTINEL,
                reserved: 0,
                literal_rgba8: 0,
            },
            shadow_offset_x: 0.0,
            shadow_offset_y: 0.0,
            shadow_blur: 0.0,
            shadow_spread: 0.0,
            flags: 0,
            overflow_y: 0,
            overlay_placement: 0,
            overlay_offset_px: 0,
        },
    }
}

fn render_vp_frame(
    hd: &mut RaviaHeadless,
    ctx: &mut RaviaContext,
    handle: RaviaViewportHandle,
    w: u32,
    h: u32,
) -> Vec<u8> {
    let nodes = [make_vp_node(w as f32, h as f32, handle)];
    let mut boxes = [LayoutBox::default()];
    let mut rgba = vec![0u8; (w * h * 4) as usize];
    let packet = FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        utf8_bytes: ptr::null(),
        visual_effects: ptr::null(),
        node_count: 1,
        utf8_byte_count: 0,
        visual_effect_count: 0,
        root_node_index: 0,
        logical_width: w as f32,
        logical_height: h as f32,
        dpi_scale: 1.0,
        frame_flags: 0,
        ..FramePacket::empty()
    };
    let palette = ThemePalette::default();
    let status = unsafe {
        crate::ravia_headless_render_rgba8(
            ptr::from_mut(hd),
            ptr::from_mut(ctx),
            &raw const packet,
            &raw const palette,
            rgba.as_mut_ptr(),
            rgba.len() as u32,
            ptr::null_mut(),
        )
    };
    assert_eq!(status, RaviaStatus::Ok);
    rgba
}

#[test]
fn external_viewport_null_surface_and_headless_guards() {
    let invalid = RaviaViewportHandle::NONE;
    let px = [255u8; 16];
    unsafe {
        assert_eq!(
            ravia_surface_viewport_import_apple_iosurface(
                ptr::null_mut(),
                invalid,
                ptr::null(),
                0,
                0,
                0,
                None,
                ptr::null_mut(),
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_viewport_upload_rgba8(
                ptr::null_mut(),
                invalid,
                px.as_ptr(),
                16,
                2,
                2,
                8,
                0
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_viewport_clear_external_backing(ptr::null_mut(), invalid),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_surface_viewport_poll_external(ptr::null()),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_headless_viewport_import_apple_iosurface(
                ptr::null_mut(),
                invalid,
                ptr::null(),
                0,
                0,
                0,
                None,
                ptr::null_mut(),
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_headless_viewport_upload_rgba8(
                ptr::null_mut(),
                invalid,
                px.as_ptr(),
                16,
                2,
                2,
                8,
                0
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_headless_viewport_clear_external_backing(ptr::null_mut(), invalid),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_headless_viewport_poll_external(ptr::null()),
            RaviaStatus::NullPointer
        );
    }
}

#[test]
#[allow(clippy::too_many_lines)]
fn external_backing_resize_zero_prealloc_upload_rgba8_strided_budget_and_cached_redraw() {
    let mut hd = RaviaHeadless::create(8, 8).expect("headless");
    let mut ctx = RaviaContext::new();
    let opts = RaviaViewportOptions {
        depth_format: VIEWPORT_DEPTH_NONE,
        sample_count: 1,
        flags: VIEWPORT_FLAG_EXTERNAL_BACKING | VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
        reserved: 0,
    };
    let mut handle = RaviaViewportHandle::NONE;
    unsafe {
        assert_eq!(
            ravia_headless_viewport_create(&raw mut hd, &raw const opts, &raw mut handle),
            RaviaStatus::Ok
        );
        assert!(handle.is_valid());

        // ExternalBacking resize allocates 0 GPU bytes up front.
        assert_eq!(
            ravia_headless_viewport_resize(&raw mut hd, handle, 8, 8),
            RaviaStatus::Ok
        );
        let mut stats = RaviaViewportStats::default();
        assert_eq!(
            ravia_headless_viewport_get_stats(&raw mut hd, &raw mut stats),
            RaviaStatus::Ok
        );
        assert_eq!(stats.resident_bytes, 0);
        assert_eq!(stats.allocated_texture_count, 0);

        // Strided 2x2 upload: top row red, bottom row blue, stride = 12 bytes (4 extra padding bytes/row).
        let strided: [u8; 24] = [
            255, 0, 0, 255, 255, 0, 0, 255, 99, 99, 99, 99, // row 0 + padding
            0, 0, 255, 255, 0, 0, 255, 255, 77, 77, 77, 77, // row 1 + padding
        ];
        assert_eq!(
            ravia_headless_viewport_upload_rgba8(
                &raw mut hd,
                handle,
                strided.as_ptr(),
                strided.len() as u32,
                2,
                2,
                12,
                VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
            ),
            RaviaStatus::Ok
        );
    }

    let first_rgba = render_vp_frame(&mut hd, &mut ctx, handle, 8, 8);
    // Top-left pixel should be red; bottom-left pixel should be blue.
    assert!(first_rgba[0] > 240 && first_rgba[2] < 15);
    let bottom_row_idx = 7 * 8 * 4;
    assert!(first_rgba[bottom_row_idx + 2] > 240 && first_rgba[bottom_row_idx] < 15);

    // Second upload with same flags MUST NOT invalidate cached redraws (`redraw_cached` succeeds!).
    let green_2x2: [u8; 16] = [
        0, 255, 0, 255, 0, 255, 0, 255, 0, 255, 0, 255, 0, 255, 0, 255,
    ];
    unsafe {
        assert_eq!(
            ravia_headless_viewport_upload_rgba8(
                &raw mut hd,
                handle,
                green_2x2.as_ptr(),
                16,
                2,
                2,
                0,
                VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
            ),
            RaviaStatus::Ok
        );
    }
    let mut cached_rgba = vec![0u8; 8 * 8 * 4];
    hd.set_theme_and_redraw_rgba8(&ThemePalette::default(), Some(&mut cached_rgba))
        .expect("steady-state upload_rgba8 must preserve CachedViewportRedraw");
    assert!(cached_rgba[1] > 240 && cached_rgba[0] < 15);

    // FlipY transition DOES invalidate cached redraws and flips vertical order.
    unsafe {
        assert_eq!(
            ravia_headless_viewport_upload_rgba8(
                &raw mut hd,
                handle,
                green_2x2.as_ptr(),
                16,
                2,
                2,
                8,
                VIEWPORT_FLAG_PREMULTIPLIED_ALPHA | VIEWPORT_FLAG_FLIP_Y,
            ),
            RaviaStatus::Ok
        );
    }
    assert_eq!(
        hd.set_theme_and_redraw_rgba8(&ThemePalette::default(), Some(&mut cached_rgba))
            .unwrap_err(),
        RaviaStatus::CacheInvalidated
    );

    // Over-budget upload returns BudgetExceeded while keeping existing backing intact.
    unsafe {
        assert_eq!(
            ravia_headless_viewport_set_budget(&raw mut hd, 4096),
            RaviaStatus::Ok
        );
        let big = vec![255u8; 64 * 64 * 4];
        assert_eq!(
            ravia_headless_viewport_upload_rgba8(
                &raw mut hd,
                handle,
                big.as_ptr(),
                big.len() as u32,
                64,
                64,
                64 * 4,
                0,
            ),
            RaviaStatus::BudgetExceeded
        );
        assert_eq!(
            ravia_headless_viewport_upload_rgba8(&raw mut hd, handle, ptr::null(), 0, 2, 2, 8, 0),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_headless_viewport_upload_rgba8(
                &raw mut hd,
                handle,
                green_2x2.as_ptr(),
                16,
                2,
                2,
                4, // stride < width * 4
                0,
            ),
            RaviaStatus::InvalidArgument
        );
        assert_eq!(
            ravia_headless_viewport_upload_rgba8(
                &raw mut hd,
                handle,
                green_2x2.as_ptr(),
                16,
                2,
                2,
                8,
                1 << 30, // invalid flag
            ),
            RaviaStatus::InvalidArgument
        );
        assert_eq!(
            ravia_headless_viewport_poll_external(&raw const hd),
            RaviaStatus::Ok
        );
        assert_eq!(
            ravia_headless_viewport_clear_external_backing(&raw mut hd, handle),
            RaviaStatus::Ok
        );
        assert_eq!(
            ravia_headless_viewport_purge(&raw mut hd, 1),
            RaviaStatus::Ok
        );
        assert_eq!(
            ravia_headless_viewport_destroy(&raw mut hd, handle),
            RaviaStatus::Ok
        );
        assert_eq!(
            ravia_headless_viewport_clear_external_backing(&raw mut hd, handle),
            RaviaStatus::InvalidHandle
        );
    }
}

#[cfg(target_vendor = "apple")]
mod apple_iosurface_tests {
    use super::*;
    use crate::gpu::viewport_metal::{IOSURFACE_PIXEL_FORMAT_BGRA, IOSURFACE_PIXEL_FORMAT_RGBA};

    type CFAllocatorRef = *const c_void;
    type CFDictionaryRef = *const c_void;
    type CFNumberRef = *const c_void;
    type CFTypeRef = *const c_void;
    type IOSurfaceRef = *const c_void;

    const K_CF_NUMBER_SINT32_TYPE: isize = 3;

    extern "C" {
        static kCFAllocatorDefault: CFAllocatorRef;
        static kCFTypeDictionaryKeyCallBacks: c_void;
        static kCFTypeDictionaryValueCallBacks: c_void;
        static kIOSurfaceWidth: CFTypeRef;
        static kIOSurfaceHeight: CFTypeRef;
        static kIOSurfaceBytesPerElement: CFTypeRef;
        static kIOSurfaceBytesPerRow: CFTypeRef;
        static kIOSurfaceAllocSize: CFTypeRef;
        static kIOSurfacePixelFormat: CFTypeRef;

        fn CFNumberCreate(
            allocator: CFAllocatorRef,
            the_type: isize,
            value_ptr: *const c_void,
        ) -> CFNumberRef;
        fn CFDictionaryCreate(
            allocator: CFAllocatorRef,
            keys: *const CFTypeRef,
            values: *const CFTypeRef,
            num_values: isize,
            key_callbacks: *const c_void,
            value_callbacks: *const c_void,
        ) -> CFDictionaryRef;
        fn CFRelease(cf: CFTypeRef);

        fn IOSurfaceCreate(properties: CFDictionaryRef) -> IOSurfaceRef;
        fn IOSurfaceLock(buffer: IOSurfaceRef, options: u32, seed: *mut u32) -> i32;
        fn IOSurfaceUnlock(buffer: IOSurfaceRef, options: u32, seed: *mut u32) -> i32;
        fn IOSurfaceGetBaseAddress(buffer: IOSurfaceRef) -> *mut u8;
        fn IOSurfaceGetBytesPerRow(buffer: IOSurfaceRef) -> usize;
    }

    struct OwnedTestIoSurface(IOSurfaceRef);

    impl Drop for OwnedTestIoSurface {
        fn drop(&mut self) {
            if !self.0.is_null() {
                unsafe { CFRelease(self.0) };
            }
        }
    }

    fn create_test_iosurface(w: i32, h: i32, fourcc: u32, pixel: [u8; 4]) -> OwnedTestIoSurface {
        let bpe: i32 = 4;
        let bpr: i32 = w * bpe;
        let alloc_size: i32 = bpr * h;
        let fmt: i32 = fourcc.cast_signed();
        unsafe {
            let n_w = CFNumberCreate(
                kCFAllocatorDefault,
                K_CF_NUMBER_SINT32_TYPE,
                (&raw const w).cast(),
            );
            let n_h = CFNumberCreate(
                kCFAllocatorDefault,
                K_CF_NUMBER_SINT32_TYPE,
                (&raw const h).cast(),
            );
            let num_elem_bytes = CFNumberCreate(
                kCFAllocatorDefault,
                K_CF_NUMBER_SINT32_TYPE,
                (&raw const bpe).cast(),
            );
            let num_row_bytes = CFNumberCreate(
                kCFAllocatorDefault,
                K_CF_NUMBER_SINT32_TYPE,
                (&raw const bpr).cast(),
            );
            let n_size = CFNumberCreate(
                kCFAllocatorDefault,
                K_CF_NUMBER_SINT32_TYPE,
                (&raw const alloc_size).cast(),
            );
            let n_fmt = CFNumberCreate(
                kCFAllocatorDefault,
                K_CF_NUMBER_SINT32_TYPE,
                (&raw const fmt).cast(),
            );

            let keys = [
                kIOSurfaceWidth,
                kIOSurfaceHeight,
                kIOSurfaceBytesPerElement,
                kIOSurfaceBytesPerRow,
                kIOSurfaceAllocSize,
                kIOSurfacePixelFormat,
            ];
            let vals = [n_w, n_h, num_elem_bytes, num_row_bytes, n_size, n_fmt];
            let dict = CFDictionaryCreate(
                kCFAllocatorDefault,
                keys.as_ptr(),
                vals.as_ptr(),
                keys.len().cast_signed(),
                &raw const kCFTypeDictionaryKeyCallBacks,
                &raw const kCFTypeDictionaryValueCallBacks,
            );
            let surf = IOSurfaceCreate(dict);
            CFRelease(dict);
            for v in vals {
                CFRelease(v);
            }
            assert!(!surf.is_null(), "IOSurfaceCreate failed");

            assert_eq!(IOSurfaceLock(surf, 0, ptr::null_mut()), 0);
            let base = IOSurfaceGetBaseAddress(surf);
            let stride = IOSurfaceGetBytesPerRow(surf);
            for y in 0..(h as usize) {
                for x in 0..(w as usize) {
                    let dst = base.add(y * stride + x * 4);
                    ptr::copy_nonoverlapping(pixel.as_ptr(), dst, 4);
                }
            }
            assert_eq!(IOSurfaceUnlock(surf, 0, ptr::null_mut()), 0);
            OwnedTestIoSurface(surf)
        }
    }

    unsafe extern "C" fn count_release(ctx: *mut c_void) {
        let counter = unsafe { &*(ctx.cast::<AtomicUsize>()) };
        counter.fetch_add(1, Ordering::SeqCst);
    }

    #[test]
    #[allow(clippy::too_many_lines)]
    fn apple_iosurface_import_exact_pixels_release_cb_and_cached_redraw_non_invalidation() {
        let mut hd = RaviaHeadless::create(8, 8).expect("headless");
        let mut ctx = RaviaContext::new();
        let opts = RaviaViewportOptions {
            depth_format: VIEWPORT_DEPTH_NONE,
            sample_count: 1,
            flags: VIEWPORT_FLAG_EXTERNAL_BACKING | VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
            reserved: 0,
        };
        let mut handle = RaviaViewportHandle::NONE;
        unsafe {
            assert_eq!(
                ravia_headless_viewport_create(&raw mut hd, &raw const opts, &raw mut handle),
                RaviaStatus::Ok
            );
        }

        // BGRA pixel: B=30, G=160, R=230, A=255 -> sampled as RGBA (230, 160, 30, 255).
        let surf1 = create_test_iosurface(4, 4, IOSURFACE_PIXEL_FORMAT_BGRA, [30, 160, 230, 255]);
        // RGBA pixel: R=40, G=210, B=90, A=255.
        let surf2 = create_test_iosurface(4, 4, IOSURFACE_PIXEL_FORMAT_RGBA, [40, 210, 90, 255]);
        let bad_fmt = create_test_iosurface(4, 4, 0x3432_3076, [0, 0, 0, 0]);

        let releases = AtomicUsize::new(0);
        let ctx_ptr = (&raw const releases).cast_mut().cast::<c_void>();

        // Error paths MUST NOT invoke release_cb.
        unsafe {
            assert_eq!(
                ravia_headless_viewport_import_apple_iosurface(
                    &raw mut hd,
                    handle,
                    ptr::null(),
                    4,
                    4,
                    VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
                    Some(count_release),
                    ctx_ptr,
                ),
                RaviaStatus::NullPointer
            );
            assert_eq!(
                ravia_headless_viewport_import_apple_iosurface(
                    &raw mut hd,
                    handle,
                    bad_fmt.0,
                    4,
                    4,
                    VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
                    Some(count_release),
                    ctx_ptr,
                ),
                RaviaStatus::UnsupportedFormat
            );
            assert_eq!(
                ravia_headless_viewport_import_apple_iosurface(
                    &raw mut hd,
                    handle,
                    surf1.0,
                    99,
                    4,
                    VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
                    Some(count_release),
                    ctx_ptr,
                ),
                RaviaStatus::InvalidArgument
            );
        }
        assert_eq!(releases.load(Ordering::SeqCst), 0);

        // First valid BGRA import renders exact RGBA pixels.
        unsafe {
            assert_eq!(
                ravia_headless_viewport_import_apple_iosurface(
                    &raw mut hd,
                    handle,
                    surf1.0,
                    4,
                    4,
                    VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
                    Some(count_release),
                    ctx_ptr,
                ),
                RaviaStatus::Ok
            );
        }
        let rgba1 = render_vp_frame(&mut hd, &mut ctx, handle, 8, 8);
        assert!((i32::from(rgba1[0]) - 230).abs() <= 2, "R={}", rgba1[0]);
        assert!((i32::from(rgba1[1]) - 160).abs() <= 2, "G={}", rgba1[1]);
        assert!((i32::from(rgba1[2]) - 30).abs() <= 2, "B={}", rgba1[2]);
        assert_eq!(rgba1[3], 255);
        assert_eq!(releases.load(Ordering::SeqCst), 0);

        // Second valid import (RGBA) MUST preserve CachedViewportRedraw and retire surf1.
        unsafe {
            assert_eq!(
                ravia_headless_viewport_import_apple_iosurface(
                    &raw mut hd,
                    handle,
                    surf2.0,
                    4,
                    4,
                    VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
                    Some(count_release),
                    ctx_ptr,
                ),
                RaviaStatus::Ok
            );
        }
        let mut rgba2 = vec![0u8; 8 * 8 * 4];
        hd.set_theme_and_redraw_rgba8(&ThemePalette::default(), Some(&mut rgba2))
            .expect("2nd steady-state IOSurface import must not trigger CacheInvalidated");
        assert!((i32::from(rgba2[0]) - 40).abs() <= 2, "R={}", rgba2[0]);
        assert!((i32::from(rgba2[1]) - 210).abs() <= 2, "G={}", rgba2[1]);
        assert!((i32::from(rgba2[2]) - 90).abs() <= 2, "B={}", rgba2[2]);

        // Polling after replacement MUST retire surf1 (releases == 1) while surf2 stays live.
        for _ in 0..64 {
            unsafe {
                assert_eq!(
                    ravia_headless_viewport_poll_external(&raw const hd),
                    RaviaStatus::Ok
                );
            }
            if releases.load(Ordering::SeqCst) >= 1 {
                break;
            }
            std::thread::sleep(std::time::Duration::from_millis(2));
        }
        assert_eq!(
            releases.load(Ordering::SeqCst),
            1,
            "replacing surf1 with surf2 must retire surf1 after poll_external without dropping surf2"
        );

        // Sync clear retires surf2 cleanly (exact total count == 2).
        unsafe {
            assert_eq!(
                ravia_headless_viewport_clear_external_backing(&raw mut hd, handle),
                RaviaStatus::Ok
            );
        }
        assert_eq!(releases.load(Ordering::SeqCst), 2);

        // Regression: replacing IOSurface with upload_rgba8 leaves a pending retirement even though
        // slot.external_metal_backing is now None; clear_external_backing must still flush it.
        unsafe {
            assert_eq!(
                ravia_headless_viewport_import_apple_iosurface(
                    &raw mut hd,
                    handle,
                    surf1.0,
                    4,
                    4,
                    VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
                    Some(count_release),
                    ctx_ptr,
                ),
                RaviaStatus::Ok
            );
            let px = [10u8, 20, 30, 255].repeat(16);
            assert_eq!(
                ravia_headless_viewport_upload_rgba8(
                    &raw mut hd,
                    handle,
                    px.as_ptr(),
                    u32::try_from(px.len()).expect("len"),
                    4,
                    4,
                    16,
                    VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
                ),
                RaviaStatus::Ok
            );
            assert_eq!(
                ravia_headless_viewport_clear_external_backing(&raw mut hd, handle),
                RaviaStatus::Ok
            );
        }
        assert_eq!(
            releases.load(Ordering::SeqCst),
            3,
            "clear_external_backing must flush pending IOSurface retirements even after upload_rgba8 replacement"
        );

        // Re-import surf1 and verify destroy_viewport synchronously flushes its release_cb too.
        unsafe {
            assert_eq!(
                ravia_headless_viewport_import_apple_iosurface(
                    &raw mut hd,
                    handle,
                    surf1.0,
                    4,
                    4,
                    VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
                    Some(count_release),
                    ctx_ptr,
                ),
                RaviaStatus::Ok
            );
            assert_eq!(
                ravia_headless_viewport_destroy(&raw mut hd, handle),
                RaviaStatus::Ok
            );
        }
        assert_eq!(releases.load(Ordering::SeqCst), 4);

        // Regression: resize_viewport on an externally-backed slot (even created without
        // VIEWPORT_FLAG_EXTERNAL_BACKING) must not call .destroy() on the external Metal texture.
        let mut h_no_flag = RaviaViewportHandle::default();
        let opts_no_flag = RaviaViewportOptions {
            flags: VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
            ..RaviaViewportOptions::default()
        };
        unsafe {
            assert_eq!(
                ravia_headless_viewport_create(
                    &raw mut hd,
                    &raw const opts_no_flag,
                    &raw mut h_no_flag
                ),
                RaviaStatus::Ok
            );
            assert_eq!(
                ravia_headless_viewport_import_apple_iosurface(
                    &raw mut hd,
                    h_no_flag,
                    surf1.0,
                    4,
                    4,
                    VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
                    Some(count_release),
                    ctx_ptr,
                ),
                RaviaStatus::Ok
            );
            assert_eq!(
                ravia_headless_viewport_resize(&raw mut hd, h_no_flag, 16, 16),
                RaviaStatus::Ok
            );
            assert_eq!(
                ravia_headless_viewport_destroy(&raw mut hd, h_no_flag),
                RaviaStatus::Ok
            );
        }
        assert_eq!(releases.load(Ordering::SeqCst), 5);
    }
}

#[test]
fn pixel_centered_external_viewport_crops_on_shrink_and_centers_on_grow() {
    let mut hd = RaviaHeadless::create(16, 16).expect("headless");
    let mut ctx = RaviaContext::new();
    let opts = RaviaViewportOptions {
        depth_format: VIEWPORT_DEPTH_NONE,
        sample_count: 1,
        flags: VIEWPORT_FLAG_EXTERNAL_BACKING
            | VIEWPORT_FLAG_PREMULTIPLIED_ALPHA
            | VIEWPORT_FLAG_PIXEL_CENTERED,
        reserved: 0,
    };
    let mut handle = RaviaViewportHandle::NONE;
    unsafe {
        assert_eq!(
            ravia_headless_viewport_create(&raw mut hd, &raw const opts, &raw mut handle),
            RaviaStatus::Ok
        );
    }

    // 8x8 texture: outer border (2px) is red, inner 4x4 center is green.
    let mut tex = vec![0u8; 8 * 8 * 4];
    for y in 0..8usize {
        for x in 0..8usize {
            let idx = (y * 8 + x) * 4;
            if (2..6).contains(&x) && (2..6).contains(&y) {
                tex[idx] = 0;
                tex[idx + 1] = 255;
            } else {
                tex[idx] = 255;
                tex[idx + 1] = 0;
            }
            tex[idx + 2] = 0;
            tex[idx + 3] = 255;
        }
    }
    unsafe {
        assert_eq!(
            ravia_headless_viewport_upload_rgba8(
                &raw mut hd,
                handle,
                tex.as_ptr(),
                tex.len() as u32,
                8,
                8,
                32,
                VIEWPORT_FLAG_PREMULTIPLIED_ALPHA | VIEWPORT_FLAG_PIXEL_CENTERED,
            ),
            RaviaStatus::Ok
        );
    }

    // Shrinking viewport to 4x4 MUST crop the center 4x4 (all green, zero red squeezed in).
    hd.resize(4, 4).expect("resize 4x4");
    let shrunk = render_vp_frame(&mut hd, &mut ctx, handle, 4, 4);
    assert!(
        shrunk[1] > 240 && shrunk[0] < 15,
        "shrunk corner pixel should be cropped green center, got {:?}",
        &shrunk[0..4]
    );

    // Growing viewport to 16x16 MUST center the 8x8 texture at (4..12, 4..12) without stretching.
    hd.resize(16, 16).expect("resize 16x16");
    let grown = render_vp_frame(&mut hd, &mut ctx, handle, 16, 16);
    // Outer corner (0, 0) lies outside the centered 8x8 texture (alpha 0 / clear background).
    assert!(
        grown[0] < 15 && grown[1] < 15,
        "grown outer corner should stay unstretched clear, got {:?}",
        &grown[0..4]
    );
    // Pixel (4, 4) is the top-left of the centered 8x8 texture (red border).
    let border_idx = (4 * 16 + 4) * 4;
    assert!(
        grown[border_idx] > 240 && grown[border_idx + 1] < 15,
        "grown pixel (4,4) should be red border, got {:?}",
        &grown[border_idx..border_idx + 4]
    );
    // Pixel (8, 8) is the green center.
    let center_idx = (8 * 16 + 8) * 4;
    assert!(
        grown[center_idx + 1] > 240 && grown[center_idx] < 15,
        "grown pixel (8,8) should be green center, got {:?}",
        &grown[center_idx..center_idx + 4]
    );
}

#[test]
fn android_ahb_rules_validate_formats_extensions_and_memory_bits() {
    use crate::gpu::viewport_vulkan_rules::{
        has_external_semaphore_fd, has_transfer_src_feature, select_memory_type_index,
        supports_android_ahb_extensions, validate_ahb_dimensions_and_format,
        AHARDWAREBUFFER_FORMAT_R8G8B8A8_UNORM, AHARDWAREBUFFER_FORMAT_R8G8B8X8_UNORM,
        EXT_ANDROID_AHB, EXT_EXTERNAL_SEMAPHORE_FD, EXT_QUEUE_FAMILY_FOREIGN,
        VK_API_VERSION_1_1_PACKED, VK_FORMAT_FEATURE_TRANSFER_SRC_BIT_MASK,
    };

    assert_eq!(
        validate_ahb_dimensions_and_format(
            128,
            64,
            AHARDWAREBUFFER_FORMAT_R8G8B8A8_UNORM,
            128,
            64,
            8192
        ),
        Ok((128, 64, 128 * 64 * 4))
    );
    assert_eq!(
        validate_ahb_dimensions_and_format(
            64,
            64,
            AHARDWAREBUFFER_FORMAT_R8G8B8X8_UNORM,
            0,
            0,
            8192
        ),
        Ok((64, 64, 64 * 64 * 4))
    );
    assert_eq!(
        validate_ahb_dimensions_and_format(64, 64, 99, 0, 0, 8192),
        Err(RaviaStatus::UnsupportedFormat)
    );
    assert_eq!(
        validate_ahb_dimensions_and_format(
            0,
            64,
            AHARDWAREBUFFER_FORMAT_R8G8B8A8_UNORM,
            0,
            0,
            8192
        ),
        Err(RaviaStatus::InvalidArgument)
    );
    assert_eq!(
        validate_ahb_dimensions_and_format(
            64,
            64,
            AHARDWAREBUFFER_FORMAT_R8G8B8A8_UNORM,
            32,
            64,
            8192
        ),
        Err(RaviaStatus::InvalidArgument)
    );
    assert_eq!(
        validate_ahb_dimensions_and_format(
            9000,
            64,
            AHARDWAREBUFFER_FORMAT_R8G8B8A8_UNORM,
            0,
            0,
            8192
        ),
        Err(RaviaStatus::InvalidArgument)
    );

    assert!(!supports_android_ahb_extensions(
        VK_API_VERSION_1_1_PACKED - 1,
        &[EXT_ANDROID_AHB, EXT_QUEUE_FAMILY_FOREIGN]
    ));
    assert!(!supports_android_ahb_extensions(
        VK_API_VERSION_1_1_PACKED,
        &[EXT_ANDROID_AHB]
    ));
    assert!(!supports_android_ahb_extensions(
        VK_API_VERSION_1_1_PACKED,
        &[EXT_QUEUE_FAMILY_FOREIGN]
    ));
    assert!(supports_android_ahb_extensions(
        VK_API_VERSION_1_1_PACKED,
        &[EXT_ANDROID_AHB, EXT_QUEUE_FAMILY_FOREIGN]
    ));
    assert!(has_external_semaphore_fd(&[EXT_EXTERNAL_SEMAPHORE_FD]));
    assert!(!has_external_semaphore_fd(&[EXT_ANDROID_AHB]));

    assert_eq!(select_memory_type_index(0), None);
    assert_eq!(select_memory_type_index(0b1000), Some(3));
    assert_eq!(select_memory_type_index(0b1010), Some(1));

    assert!(has_transfer_src_feature(
        VK_FORMAT_FEATURE_TRANSFER_SRC_BIT_MASK
    ));
    assert!(!has_transfer_src_feature(0));
}

#[test]
#[allow(clippy::too_many_lines)]
fn android_ahb_ffi_validates_inputs_and_never_invokes_release_on_error() {
    use std::sync::atomic::{AtomicUsize, Ordering};

    use crate::ffi_viewport_external::{
        ravia_headless_viewport_import_android_hardware_buffer,
        ravia_surface_viewport_import_android_hardware_buffer,
    };

    unsafe extern "C" fn count_release(ctx: *mut std::ffi::c_void) {
        if !ctx.is_null() {
            // SAFETY: Test passes pointer to stack `AtomicUsize`.
            let counter = unsafe { &*(ctx.cast::<AtomicUsize>()) };
            counter.fetch_add(1, Ordering::SeqCst);
        }
    }

    let releases = AtomicUsize::new(0);
    let ctx_ptr = (&raw const releases).cast_mut().cast::<std::ffi::c_void>();
    let dummy_ahb = std::ptr::dangling::<std::ffi::c_void>();

    unsafe {
        assert_eq!(
            ravia_surface_viewport_import_android_hardware_buffer(
                std::ptr::null_mut(),
                RaviaViewportHandle::NONE,
                dummy_ahb,
                -1,
                8,
                8,
                VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
                Some(count_release),
                ctx_ptr,
            ),
            RaviaStatus::NullPointer
        );
        assert_eq!(
            ravia_headless_viewport_import_android_hardware_buffer(
                std::ptr::null_mut(),
                RaviaViewportHandle::NONE,
                dummy_ahb,
                -1,
                8,
                8,
                VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
                Some(count_release),
                ctx_ptr,
            ),
            RaviaStatus::NullPointer
        );
    }

    let mut hd = RaviaHeadless::create(16, 16).expect("headless");
    let opts = RaviaViewportOptions {
        depth_format: VIEWPORT_DEPTH_NONE,
        sample_count: 1,
        flags: VIEWPORT_FLAG_EXTERNAL_BACKING | VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
        reserved: 0,
    };
    let mut handle = RaviaViewportHandle::NONE;
    unsafe {
        assert_eq!(
            ravia_headless_viewport_create(&raw mut hd, &raw const opts, &raw mut handle),
            RaviaStatus::Ok
        );
        // Invalid flags rejected first.
        assert_eq!(
            ravia_headless_viewport_import_android_hardware_buffer(
                &raw mut hd,
                handle,
                dummy_ahb,
                -1,
                8,
                8,
                1 << 20,
                Some(count_release),
                ctx_ptr,
            ),
            RaviaStatus::InvalidArgument
        );
        // Stale/invalid handle rejected.
        assert_eq!(
            ravia_headless_viewport_import_android_hardware_buffer(
                &raw mut hd,
                RaviaViewportHandle {
                    id: 99,
                    generation: 1,
                },
                dummy_ahb,
                -1,
                8,
                8,
                VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
                Some(count_release),
                ctx_ptr,
            ),
            RaviaStatus::InvalidHandle
        );
        // Null AHB pointer rejected.
        assert_eq!(
            ravia_headless_viewport_import_android_hardware_buffer(
                &raw mut hd,
                handle,
                std::ptr::null(),
                -1,
                8,
                8,
                VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
                Some(count_release),
                ctx_ptr,
            ),
            RaviaStatus::NullPointer
        );
        // Valid arguments on non-Android return UnsupportedFormat without invoking release_cb.
        assert_eq!(
            ravia_headless_viewport_import_android_hardware_buffer(
                &raw mut hd,
                handle,
                dummy_ahb,
                -1,
                8,
                8,
                VIEWPORT_FLAG_PREMULTIPLIED_ALPHA,
                Some(count_release),
                ctx_ptr,
            ),
            RaviaStatus::UnsupportedFormat
        );
    }

    assert_eq!(releases.load(Ordering::SeqCst), 0);
}

#[test]
fn android_ahb_foreign_queue_ownership_acquire_and_release_are_symmetric() {
    use crate::gpu::viewport_vulkan_rules::{
        ahb_foreign_acquire_transfer, ahb_foreign_release_transfer,
        VK_QUEUE_FAMILY_FOREIGN_EXT_INDEX,
    };

    const GRAPHICS_FAMILY: u32 = 2;
    let acquire = ahb_foreign_acquire_transfer(GRAPHICS_FAMILY);
    let release = ahb_foreign_release_transfer(GRAPHICS_FAMILY);

    assert_eq!(acquire.src_queue_family, VK_QUEUE_FAMILY_FOREIGN_EXT_INDEX);
    assert_eq!(acquire.dst_queue_family, GRAPHICS_FAMILY);
    assert_eq!(release.src_queue_family, GRAPHICS_FAMILY);
    assert_eq!(release.dst_queue_family, VK_QUEUE_FAMILY_FOREIGN_EXT_INDEX);
    assert_eq!(acquire.src_queue_family, release.dst_queue_family);
    assert_eq!(acquire.dst_queue_family, release.src_queue_family);
}
