//! Observe hidden global allocation without changing allocation semantics.
use super::image_tests::step;
use std::alloc::{GlobalAlloc, Layout, System};
use std::cell::Cell;
#[derive(Clone, Copy, Default)]
struct Meter {
    enabled: bool,
    calls: usize,
    live: usize,
    peak: usize,
}
thread_local! {static METER:Cell<Meter>=const{Cell::new(Meter{enabled:false,calls:0,live:0,peak:0})};}
struct Observer;
#[global_allocator]
static ALLOC: Observer = Observer;
// SAFETY: all requests delegate to System with the original layout. Only const TLS is observed.
unsafe impl GlobalAlloc for Observer {
    unsafe fn alloc(&self, l: Layout) -> *mut u8 {
        // SAFETY: same nonempty layout.
        let ptr = unsafe { System.alloc(l) };
        if !ptr.is_null() {
            let _ = METER.try_with(|m| {
                let mut v = m.get();
                if v.enabled {
                    v.calls = v.calls.saturating_add(1);
                    v.live = v.live.saturating_add(l.size());
                    v.peak = v.peak.max(v.live);
                    m.set(v);
                }
            });
        }
        ptr
    }
    unsafe fn dealloc(&self, p: *mut u8, l: Layout) {
        let _ = METER.try_with(|m| {
            let mut v = m.get();
            if v.enabled {
                v.live = v.live.saturating_sub(l.size());
                m.set(v);
            }
        });
        // SAFETY: paired with the same System allocation.
        unsafe {
            System.dealloc(p, l);
        }
    }
}
fn verify_metered(bytes: &[u8], expected: i32, expected_sizes: Option<(usize, usize)>) {
    METER.set(Meter {
        enabled: true,
        ..Meter::default()
    });
    let (code, q) = step(14, 0, bytes);
    let inspect = METER.replace(Meter::default());
    assert_eq!(
        (code, inspect.calls, inspect.live, inspect.peak),
        (0, 0, 0, 0)
    );
    let p = 4 * usize::from(q as u16) * usize::from((q >> 16) as u16);
    let k = (q >> 32) as usize;
    if let Some(sizes) = expected_sizes {
        assert_eq!((p, k), sizes);
    }
    let mut output = vec![0xa5; p];
    let mut work = vec![u32::MAX; k.div_ceil(4)];
    let desc = [
        output.as_mut_ptr() as u64,
        p as u64,
        work.as_mut_ptr() as u64,
        k as u64,
        q,
    ];
    let mut result = u64::MAX;
    METER.set(Meter {
        enabled: true,
        ..Meter::default()
    });
    // SAFETY: exclusive live initialized spans, disjoint result and descriptor.
    let status = unsafe {
        super::ravia_three_asset_step(
            2,
            15,
            desc.as_ptr() as u64,
            (p + k + 262_144) as u32,
            bytes.as_ptr() as u64,
            bytes.len() as u64,
            &raw mut result,
        )
    };
    let m = METER.replace(Meter::default());
    assert_eq!((status, m.calls, m.live, m.peak), (expected, 0, 0, 0));
    assert_eq!(result, if expected == 0 { p as u64 } else { 0 });
}
#[test]
fn no_hidden_heap() {
    for bytes in [
        include_bytes!("../../../../../tests/Ravia.Three.Tests/Loaders/Fixtures/transparent.png")
            .as_slice(),
        include_bytes!("../../../../../tests/Ravia.Three.Tests/Loaders/Fixtures/progressive.jpg")
            .as_slice(),
    ] {
        verify_metered(bytes, 0, None);
    }
}
#[test]
fn dynamic_png_and_bad_adler_peak() {
    // 2048 x 8 grayscale, filter zero. zlib level 9 on 8 * 2049 zero bytes.
    // One dynamic Huffman block. The independent stream is 39 bytes long.
    let mut png: [u8; 96] = [
        137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82, 0, 0, 8, 0, 0, 0, 0, 8, 8, 0,
        0, 0, 0, 72, 112, 64, 230, 0, 0, 0, 39, 73, 68, 65, 84, 120, 218, 237, 193, 49, 1, 0, 0, 0,
        194, 160, 245, 79, 109, 13, 15, 160, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 128, 23,
        3, 64, 8, 0, 1, 1, 85, 43, 174, 0, 0, 0, 0, 73, 69, 78, 68, 174, 66, 96, 130,
    ];
    assert_eq!((png[43] >> 1) & 3, 2);
    let pixels = 2048 * 8 * 4;
    let sizes = Some((pixels, 39 + 8 * 2049 + 1));
    verify_metered(&png, 0, sizes);
    // Change Adler's low byte and replace IDAT CRC so failure is after inflation.
    png[79..84].copy_from_slice(&[0, 0x76, 0x52, 0x1b, 0x38]);
    verify_metered(&png, 3, sizes);
}

#[test]
fn malformed_jpeg_drops_coefficients_after_entropy_failure() {
    let mut jpeg =
        *include_bytes!("../../../../../tests/Ravia.Three.Tests/Loaders/Fixtures/gray.jpg");
    let entropy = jpeg.len() - 3;
    jpeg[entropy] = 0x3e; // Invalid fill bits after the one-block EOB, before EOI.
    let pixels = 5 * 3 * 4;
    verify_metered(&jpeg, 3, Some((pixels, 64 * 5)));
}
