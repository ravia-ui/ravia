//! Headless readback tests of the 3D path: clear/output encoding, `MeshBasicMaterial`,
//! `MeshNormalMaterial`, sides,
//! wireframe, uploads, releases, device resync and error counting.

use crate::abi::{
    RaviaThreeMaterialRecord, RaviaThreeRelease, RaviaThreeUpload, ATTR_POSITION, COMPONENT_F32,
    FRAME_ALPHA, FRAME_MULTISAMPLE, INFO_UPLOADS_DEFERRED, ITEM_NEGATIVE_DETERMINANT,
    MATERIAL_BASIC, MATERIAL_DEPTH, MATERIAL_NORMAL, MAT_FLAT_SHADING, MAT_TRANSPARENT,
    MAT_WIREFRAME, RELEASE_GEOMETRY, RELEASE_MATERIAL, SIDE_BACK, SIDE_DOUBLE, SIDE_FRONT,
    TONE_MAPPING_LINEAR,
};
use crate::renderer::used_size;
use crate::resources::fits_buffer;
use crate::tests::{
    assert_near, box_mesh, frame_desc, item, material, pixel, sphere_mesh, translation, Harness,
    Mesh, IDENTITY,
};

const GREEN: [f32; 4] = [0.0, 1.0, 0.0, 1.0];
const TRANSPARENT_BLACK: [f32; 4] = [0.0; 4];

/// Harness with a device already cached (one empty render), so uploads are consumed.
fn warmed(size: u32) -> Harness {
    let mut h = Harness::new(size);
    h.render().expect("warm-up clear");
    h
}

/// A quad in the z = 0 plane facing +z (two CCW triangles, non-indexed), edge 2.
fn plane_mesh() -> Mesh {
    Mesh {
        position: vec![
            -1.0, -1.0, 0.0, 1.0, -1.0, 0.0, 1.0, 1.0, 0.0, -1.0, -1.0, 0.0, 1.0, 1.0, 0.0, -1.0,
            1.0, 0.0,
        ],
        normal: [0.0, 0.0, 1.0].repeat(6),
        index: Vec::new(),
    }
}

#[test]
fn clear_is_encoded_and_premultiplied_by_the_output_pass() {
    let mut h = Harness::new(16);
    // Premultiplied linear 0.2 at alpha 0.5 → sRGB 0.4846 → premultiplied 0.2423.
    let desc = frame_desc(5.0, [0.1, 0.1, 0.1, 0.5]);
    let info = h.submit(&desc, &[], &[], &[], &[]);
    assert_eq!(info.draw_calls, 0);
    assert_eq!(info.calls, 1);
    h.render().expect("render");
    assert_near(h.centre(), [62, 62, 62, 128], 1, "translucent clear");

    // `alpha: false` → opaque output alpha; linear passthrough output space; linear tone mapping.
    let mut opaque = frame_desc(5.0, [0.25, 0.5, 1.0, 1.0]);
    opaque.flags &= !FRAME_ALPHA;
    opaque.output_color_space = 2;
    opaque.tone_mapping = TONE_MAPPING_LINEAR;
    opaque.exposure = 2.0;
    h.submit(&opaque, &[], &[], &[], &[]);
    h.render().expect("render");
    assert_near(
        h.centre(),
        [128, 255, 255, 255],
        1,
        "opaque linear ×2 clamped",
    );
}

#[test]
fn uploads_defer_until_a_device_is_cached_then_draw() {
    let mut h = Harness::new(16);
    let mesh = box_mesh(1.0);
    let uploads = mesh.uploads(3, true);
    let mats = [material(9, MATERIAL_BASIC, GREEN, 0)];
    let items = [item(3, 9, 1, IDENTITY, 0.9)];
    let desc = frame_desc(3.0, TRANSPARENT_BLACK);

    let info = h.submit(&desc, &items, &mats, &uploads, &[]);
    assert_ne!(info.flags & INFO_UPLOADS_DEFERRED, 0);
    assert_eq!(
        (info.geometries, info.materials, info.draw_calls),
        (0, 1, 0)
    );
    h.render().expect("render without resources");
    assert_eq!(h.centre(), [0, 0, 0, 0]);

    let info = h.submit(&desc, &items, &[], &uploads, &[]);
    assert_eq!(info.flags & INFO_UPLOADS_DEFERRED, 0);
    assert_eq!(
        (info.geometries, info.draw_calls, info.triangles),
        (1, 1, 12)
    );
    h.render().expect("render");
    assert_eq!(h.centre(), [0, 255, 0, 255]);
    assert_eq!(pixel(&h.pixels(), 16, 0, 0), [0, 0, 0, 0]);
}

#[test]
fn basic_box_renders_with_msaa_and_background_premultiplied() {
    let mut h = warmed(32);
    let mesh = box_mesh(1.0);
    let mut desc = frame_desc(3.0, [0.0, 0.0, 0.5, 0.5]);
    desc.flags |= FRAME_MULTISAMPLE;
    let info = h.submit(
        &desc,
        &[item(1, 1, 1, IDENTITY, 0.9)],
        &[material(1, MATERIAL_BASIC, GREEN, 0)],
        &mesh.uploads(1, false),
        &[],
    );
    assert_eq!(info.sample_count, 4, "requested until targets exist");
    h.render().expect("render");
    let pixels = h.pixels();
    assert_eq!(pixel(&pixels, 32, 16, 16), [0, 255, 0, 255]);
    // Linear blue 1.0 at alpha 0.5 → sRGB 1.0 → premultiplied 0.5.
    assert_near(pixel(&pixels, 32, 0, 0), [0, 0, 128, 128], 1, "background");
    let info = h.submit(&desc, &[item(1, 1, 1, IDENTITY, 0.9)], &[], &[], &[]);
    assert_eq!(info.sample_count, 4);
    assert_eq!(info.target_bytes, 64 * 64 * (4 * 12 + 8));
}

/// Rounded average of the four pixels around the centre of an even-sized output.
fn centre4(h: &Harness) -> [u8; 4] {
    let pixels = h.pixels();
    let (a, b) = (h.size / 2 - 1, h.size / 2);
    let samples = [(a, a), (b, a), (a, b), (b, b)].map(|(x, y)| pixel(&pixels, h.size, x, y));
    std::array::from_fn(|c| {
        let sum: u32 = samples.iter().map(|p| u32::from(p[c])).sum();
        ((sum + 2) / 4) as u8
    })
}

#[test]
fn normal_sphere_centre_faces_the_camera() {
    let mut h = warmed(32);
    let mesh = sphere_mesh(1.0, 32, 16);
    let desc = frame_desc(3.0, TRANSPARENT_BLACK);
    let mats = [material(2, MATERIAL_NORMAL, [1.0; 4], 0)];
    let items = [item(5, 2, 7, IDENTITY, 1.0)];
    h.submit(&desc, &items, &mats, &mesh.uploads(5, true), &[]);
    h.render().expect("render");
    // Average of the four centre pixels (symmetric around the view axis).
    // View normal (0, 0, 1) → packed (0.5, 0.5, 1) → sRGB→linear → output sRGB round trip.
    assert_near(centre4(&h), [128, 128, 255, 255], 2, "smooth normal");

    // Flat shading: the centre facet still faces the camera within a few degrees.
    let flat = [material(2, MATERIAL_NORMAL, [1.0; 4], MAT_FLAT_SHADING)];
    h.submit(&desc, &items, &flat, &[], &[]);
    h.render().expect("render");
    assert_near(centre4(&h), [128, 128, 255, 255], 16, "flat normal");

    // Missing normal attribute: r186 uses normalLocal = (0, 1, 0) → packed (0.5, 1, 0.5).
    let mut no_normal = h.submit(
        &desc,
        &[],
        &[],
        &[],
        &[RaviaThreeRelease {
            kind: RELEASE_GEOMETRY,
            slot: 5,
        }],
    );
    assert_eq!(no_normal.geometries, 0);
    no_normal = h.submit(&desc, &items, &mats, &mesh.uploads(5, false), &[]);
    assert_eq!(no_normal.draw_calls, 1);
    h.render().expect("render");
    assert_near(centre4(&h), [128, 255, 128, 255], 2, "default normal");
}

#[test]
fn sides_and_negative_determinant_select_visible_faces() {
    let mut h = warmed(16);
    let mesh = plane_mesh();
    let uploads = mesh.uploads(1, true);
    let desc = frame_desc(3.0, TRANSPARENT_BLACK);
    let mut mirrored = item(1, 1, 1, IDENTITY, 1.5);
    mirrored.flags |= ITEM_NEGATIVE_DETERMINANT;
    let cases = [
        (SIDE_FRONT, false, true),
        (SIDE_BACK, false, false),
        (SIDE_DOUBLE, false, true),
        (SIDE_FRONT, true, false),
        (SIDE_BACK, true, true),
    ];
    for (i, (side, negative, visible)) in cases.into_iter().enumerate() {
        let mut mat = material(1, MATERIAL_BASIC, GREEN, 0);
        mat.side = side;
        let it = if negative {
            mirrored
        } else {
            item(1, 1, 1, IDENTITY, 1.5)
        };
        let ups: &[RaviaThreeUpload] = if i == 0 { &uploads } else { &[] };
        h.submit(&desc, &[it], &[mat], ups, &[]);
        h.render().expect("render");
        let expected = if visible {
            [0, 255, 0, 255]
        } else {
            [0, 0, 0, 0]
        };
        assert_eq!(h.centre(), expected, "side {side} negative {negative}");
    }
}

#[test]
fn transparent_planes_blend_back_to_front_and_double_side_draws_twice() {
    let mut h = warmed(16);
    let mesh = plane_mesh();
    let desc = frame_desc(3.0, TRANSPARENT_BLACK);
    let red = material(1, MATERIAL_BASIC, [1.0, 0.0, 0.0, 0.5], MAT_TRANSPARENT);
    let mut blue = material(2, MATERIAL_BASIC, [0.0, 0.0, 1.0, 0.5], MAT_TRANSPARENT);
    blue.side = SIDE_DOUBLE;
    // Red is nearer (z = 1); pushed first, so only the reverse painter sort draws it last.
    let items = [
        item(1, 1, 1, translation(0.0, 0.0, 1.0), 1.5),
        item(1, 2, 2, IDENTITY, 1.5),
    ];
    let info = h.submit(&desc, &items, &[red, blue], &mesh.uploads(1, false), &[]);
    assert_eq!(info.draw_calls, 3, "blue DoubleSide = back + front pass");
    h.render().expect("render");
    // The back pass culls this camera-facing plane, the front pass blends blue at 0.5, then red
    // at 0.5 over it: premultiplied (0.5, 0, 0.25, 0.75).
    let c = h.centre();
    assert!(c[0] > c[2] && c[2] > 0 && c[1] == 0, "red over blue: {c:?}");
    assert_near([0, 0, 0, c[3]], [0, 0, 0, 191], 1, "alpha 0.5 over 0.5");
}

#[test]
fn wireframe_counts_r186_triangles_and_draws_only_edges() {
    let mut h = warmed(32);
    let mesh = box_mesh(1.5);
    let desc = frame_desc(3.0, TRANSPARENT_BLACK);
    let info = h.submit(
        &desc,
        &[item(1, 1, 1, IDENTITY, 1.3)],
        &[material(1, MATERIAL_BASIC, GREEN, MAT_WIREFRAME)],
        &mesh.uploads(1, false),
        &[],
    );
    // r186 `Info.update` counts a wireframe Mesh as `triangles += count / 3` over the wireframe
    // index count (12 triangles → 72 line indices → 24), never as lines.
    assert_eq!((info.lines, info.triangles, info.draw_calls), (0, 24, 1));
    h.render().expect("render");
    let pixels = h.pixels();
    let green = pixels.chunks_exact(4).filter(|p| p[1] > 128).count();
    assert!(
        green > 0 && green < 32 * 32 / 3,
        "edges only: {green} green pixels"
    );
}

#[test]
fn releases_and_device_change_drop_resources_and_bump_the_epoch() {
    let mut h = warmed(16);
    let mesh = box_mesh(1.0);
    let desc = frame_desc(3.0, TRANSPARENT_BLACK);
    let mats = [
        material(1, MATERIAL_BASIC, GREEN, 0),
        material(2, MATERIAL_DEPTH, GREEN, 0),
    ];
    let items = [item(1, 1, 1, IDENTITY, 0.9)];
    let info = h.submit(&desc, &items, &mats, &mesh.uploads(1, false), &[]);
    assert_eq!(
        (info.geometries, info.materials, info.resync_epoch),
        (1, 2, 0)
    );

    // A MeshDepthMaterial record without BasicDepthPacking (3200) is accepted but not drawn.
    let info = h.submit(&desc, &[item(1, 2, 1, IDENTITY, 0.9)], &[], &[], &[]);
    assert_eq!((info.draw_calls, info.errors), (0, 0));

    h.key = 2;
    h.render().expect("render on the new device key");
    let info = h.submit(&desc, &items, &[], &[], &[]);
    assert_eq!(
        (info.geometries, info.materials, info.resync_epoch),
        (0, 2, 1)
    );
    assert_eq!(
        info.draw_calls, 0,
        "geometry must be re-sent after a resync"
    );

    let info = h.submit(&desc, &items, &[], &mesh.uploads(1, false), &[]);
    assert_eq!((info.geometries, info.draw_calls), (1, 1));
    h.render().expect("render");
    assert_eq!(h.centre(), [0, 255, 0, 255]);

    let releases = [
        RaviaThreeRelease {
            kind: RELEASE_GEOMETRY,
            slot: 1,
        },
        RaviaThreeRelease {
            kind: RELEASE_MATERIAL,
            slot: 2,
        },
        RaviaThreeRelease {
            kind: RELEASE_MATERIAL,
            slot: 77,
        },
    ];
    let info = h.submit(&desc, &items, &[], &[], &releases);
    assert_eq!(
        (
            info.geometries,
            info.materials,
            info.draw_calls,
            info.errors
        ),
        (0, 1, 0, 0)
    );

    h.renderer.reset_gpu_state();
    assert_eq!(h.renderer.resync_epoch(), 2);
}

#[test]
fn invalid_records_are_skipped_and_counted() {
    let mut h = warmed(16);
    let mesh = box_mesh(1.0);
    let desc = frame_desc(3.0, TRANSPARENT_BLACK);
    let mut uploads = mesh.uploads(1, false);
    let mut bad_len = uploads[0];
    bad_len.byte_len -= 4;
    let mut bad_layout = uploads[0];
    bad_layout.item_size = 2;
    let mut null_data = uploads[0];
    null_data.data = 0;
    let mut bad_slot = uploads[0];
    bad_slot.geometry = u32::MAX;
    let foreign = RaviaThreeUpload {
        geometry: 2,
        attribute: ATTR_POSITION,
        component: COMPONENT_F32,
        item_size: 3,
        count: 0,
        ..RaviaThreeUpload::default()
    };
    uploads.extend([bad_len, bad_layout, null_data, bad_slot, foreign]);
    let mut bad_kind = material(3, 9, GREEN, 0);
    bad_kind.kind = 9;
    let mats = [
        material(1, MATERIAL_BASIC, GREEN, 0),
        bad_kind,
        RaviaThreeMaterialRecord {
            color: [f32::NAN; 4],
            ..material(4, MATERIAL_BASIC, GREEN, 0)
        },
    ];
    let mut bad_range = item(1, 1, 2, IDENTITY, 0.9);
    bad_range.draw_start = 1000;
    let mut nan_world = item(1, 1, 3, IDENTITY, 0.9);
    nan_world.world[0] = f32::NAN;
    let items = [
        item(1, 1, 1, IDENTITY, 0.9),
        item(u32::MAX, 1, 4, IDENTITY, 0.9),
        bad_range,
        nan_world,
        item(1, 123, 5, IDENTITY, 0.9), // unknown material: skipped, not an error
    ];
    let releases = [
        RaviaThreeRelease { kind: 7, slot: 1 },
        RaviaThreeRelease {
            kind: 0,
            slot: u32::MAX,
        },
    ];
    let info = h.submit(&desc, &items, &mats, &uploads, &releases);
    // 4 uploads + 2 materials + 2 releases + 3 items (slot, range, NaN); the empty upload is valid.
    assert_eq!(info.errors, 11);
    assert_eq!(info.draw_calls, 1);
    h.render().expect("render");
    assert_eq!(h.centre(), [0, 255, 0, 255]);

    // Every r186 operator renders; Custom (5) renders as None and is counted once.
    let mut aces = desc;
    aces.tone_mapping = 4;
    assert_eq!(h.submit(&aces, &[], &[], &[], &[]).errors, 0);
    let mut custom = desc;
    custom.tone_mapping = 5;
    assert_eq!(h.submit(&custom, &[], &[], &[], &[]).errors, 1);
    assert_eq!(h.submit(&custom, &[], &[], &[], &[]).errors, 0);
}

#[test]
fn reduced_pixel_ratio_upscales_through_the_bilinear_path() {
    let mut h = warmed(32);
    let mesh = box_mesh(1.0);
    let mut desc = frame_desc(3.0, TRANSPARENT_BLACK);
    desc.width = 32.0;
    desc.height = 32.0;
    desc.pixel_ratio = 0.5;
    let info = h.submit(
        &desc,
        &[item(1, 1, 1, IDENTITY, 0.9)],
        &[material(1, MATERIAL_BASIC, GREEN, 0)],
        &mesh.uploads(1, false),
        &[],
    );
    assert!((info.pixel_ratio - 0.5).abs() < f32::EPSILON);
    h.render().expect("render");
    let pixels = h.pixels();
    assert_eq!(pixel(&pixels, 32, 16, 16), [0, 255, 0, 255]);
    assert_eq!(pixel(&pixels, 32, 1, 1), [0, 0, 0, 0]);
}

#[test]
fn fits_buffer_pads_and_compares_against_the_limit() {
    assert!(fits_buffer(0, 4));
    assert!(fits_buffer(4096, 4096));
    assert!(!fits_buffer(4093, 4092));
    assert!(!fits_buffer(4097, 4096));
    assert!(!fits_buffer(u64::MAX, u64::MAX - 8));
}

#[test]
fn oversized_upload_is_rejected_counted_and_other_items_still_draw() {
    const MAX: u64 = 32 * 1024;
    let mut h = Harness::with_max_buffer_size(32, Some(MAX));
    h.render().expect("warm-up clear");
    // A red full-view quad repeated past the limit (over 32 KiB of positions), behind a green box.
    let quad = plane_mesh();
    let big = Mesh {
        position: quad.position.repeat(500),
        normal: Vec::new(),
        index: Vec::new(),
    };
    assert!(big.position.len() as u64 * 4 > MAX);
    let small = box_mesh(1.0);
    let mut uploads = small.uploads(1, false);
    uploads.extend(big.uploads(2, false));
    let desc = frame_desc(3.0, TRANSPARENT_BLACK);
    let mut backdrop = translation(0.0, 0.0, -1.0);
    backdrop[0] = 10.0;
    backdrop[5] = 10.0;
    let items = [
        item(1, 1, 1, IDENTITY, 0.9),
        item(2, 2, 2, backdrop, 1000.0),
    ];
    let materials = [
        material(1, MATERIAL_BASIC, GREEN, 0),
        material(2, MATERIAL_BASIC, [1.0, 0.0, 0.0, 1.0], 0),
    ];
    let info = h.submit(&desc, &items, &materials, &uploads, &[]);
    assert_eq!(info.errors, 1);
    assert_eq!(info.draw_calls, 1);
    h.render()
        .expect("render without a validation error or panic");
    let pixels = h.pixels();
    assert_eq!(pixel(&pixels, 32, 16, 16), [0, 255, 0, 255]);
    assert_eq!(pixel(&pixels, 32, 1, 1), [0, 0, 0, 0]);

    // Not retried while the C# side keeps its committed version; a later frame still draws.
    let info = h.submit(&desc, &items, &materials, &[], &[]);
    assert_eq!(info.errors, 0);
    assert_eq!(info.draw_calls, 1);

    // A smaller re-upload of the rejected attribute makes the geometry drawable again.
    let info = h.submit(&desc, &items, &materials, &quad.uploads(2, false), &[]);
    assert_eq!(info.errors, 0);
    assert_eq!(info.draw_calls, 2);
    h.render().expect("render");
    assert_eq!(pixel(&h.pixels(), 32, 1, 1), [255, 0, 0, 255]);
}

#[test]
fn oversized_wireframe_index_is_skipped_and_counted_once() {
    // A 24 KB u16 index fits a 32 KiB limit; its 48 KB wireframe index does not.
    const MAX: u64 = 32 * 1024;
    let mut h = Harness::with_max_buffer_size(32, Some(MAX));
    h.render().expect("warm-up clear");
    let mesh = Mesh {
        position: vec![-1.0, -1.0, 0.0, 1.0, -1.0, 0.0, 0.0, 1.0, 0.0],
        normal: Vec::new(),
        index: [0u16, 1, 2].repeat(4000),
    };
    assert!(u64::from(crate::wireframe_count(Some(12_000), 3)) * 2 > MAX);
    let desc = frame_desc(3.0, TRANSPARENT_BLACK);
    let items = [item(1, 1, 1, IDENTITY, 2.0)];
    let materials = [material(1, MATERIAL_BASIC, GREEN, MAT_WIREFRAME)];
    let info = h.submit(&desc, &items, &materials, &mesh.uploads(1, false), &[]);
    assert_eq!(info.errors, 0);
    h.render()
        .expect("render without a validation error or panic");
    assert_eq!(h.submit(&desc, &items, &materials, &[], &[]).errors, 1);
    h.render().expect("render");
    assert_eq!(h.submit(&desc, &items, &materials, &[], &[]).errors, 0);
    assert_eq!(h.centre(), [0, 0, 0, 0]);
}

#[test]
fn used_size_floors_and_snaps_to_the_host_size() {
    // Logical 100.3 × dpr 2 = 200.6: r186 floors to 200 = host → exact textureLoad path.
    assert_eq!(used_size(100.3, 100.3, 2.0, 200, 200), (200, 200));
    // 99.9 × 2 = 199.8 → 199, within a pixel of the host's rounded 200 → 200.
    assert_eq!(used_size(99.9, 99.9, 2.0, 200, 200), (200, 200));
    // Reduced pixel ratio: far from the host size, floored.
    assert_eq!(used_size(32.0, 32.0, 0.5, 32, 32), (16, 16));
    assert_eq!(used_size(33.0, 33.0, 0.5, 32, 32), (16, 16));
    // No logical size: the host size.
    assert_eq!(used_size(0.0, 0.0, 2.0, 64, 48), (64, 48));
}

#[test]
fn fractional_logical_size_takes_the_exact_output_path() {
    let mut h = warmed(32);
    let mesh = box_mesh(1.0);
    let mut desc = frame_desc(3.0, TRANSPARENT_BLACK);
    desc.width = 16.3;
    desc.height = 16.3;
    desc.pixel_ratio = 2.0;
    h.submit(
        &desc,
        &[item(1, 1, 1, IDENTITY, 0.9)],
        &[material(1, MATERIAL_BASIC, GREEN, 0)],
        &mesh.uploads(1, false),
        &[],
    );
    h.render().expect("render");
    let pixels = h.pixels();
    // Exact path: every pixel is either the box or the clear (no bilinear blending at edges).
    for px in pixels.chunks_exact(4) {
        assert!(
            px == [0, 255, 0, 255] || px == [0, 0, 0, 0],
            "blended pixel {px:?}"
        );
    }
}

#[test]
fn uniform_ring_is_clamped_to_max_buffer_size_and_extra_draws_are_skipped() {
    // 32 KiB / 256 B = 128 ring slots; 130 draws → 2 skipped, one error per frame.
    const MAX: u64 = 32 * 1024;
    let mut h = Harness::with_max_buffer_size(32, Some(MAX));
    h.render().expect("warm-up clear");
    let mesh = box_mesh(1.0);
    let desc = frame_desc(3.0, TRANSPARENT_BLACK);
    let items: Vec<_> = (1..=130).map(|id| item(1, 1, id, IDENTITY, 0.9)).collect();
    let materials = [material(1, MATERIAL_BASIC, GREEN, 0)];
    let info = h.submit(&desc, &items, &materials, &mesh.uploads(1, false), &[]);
    assert_eq!(info.draw_calls, 130);
    assert_eq!(info.errors, 0);
    h.render()
        .expect("render without a validation error or panic");
    assert_eq!(h.renderer.frame_capacities().uniform_ring, 128);
    assert_eq!(h.centre(), [0, 255, 0, 255]);
    assert_eq!(h.submit(&desc, &items, &materials, &[], &[]).errors, 1);
    h.render().expect("render");
    assert_eq!(h.renderer.frame_capacities().uniform_ring, 128);

    // Back under the cap: nothing skipped this frame; `errors == 1` is the previous frame's skip, reported one frame late.
    assert_eq!(
        h.submit(&desc, &items[..100], &materials, &[], &[]).errors,
        1
    );
    h.render().expect("render");
    assert_eq!(
        h.submit(&desc, &items[..100], &materials, &[], &[]).errors,
        0
    );
}

#[test]
fn forget_device_then_a_new_device_bumps_the_epoch_once() {
    let mut h = warmed(16);
    let epoch = h.renderer.resync_epoch();
    h.renderer.forget_device();
    assert_eq!(h.renderer.device_key(), None);
    assert_eq!(h.renderer.resync_epoch(), epoch.wrapping_add(1));
    // The replacement device arrives with a new key: cached without a second reset.
    h.key += 1;
    h.render().expect("render on the new device");
    assert_eq!(h.renderer.resync_epoch(), epoch.wrapping_add(1));
    assert_eq!(h.renderer.device_key(), Some(h.key));
}
