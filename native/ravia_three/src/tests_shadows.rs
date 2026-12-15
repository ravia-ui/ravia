//! ABI v4 admission, atlas quality and depth / projector integration.
use crate::abi::{
    FrameInput, RaviaThreeLight, RaviaThreeShadow, LIGHT_DIRECTIONAL, LIGHT_POINT, LIGHT_SPOT,
    MATERIAL_LAMBERT, TEX_RGBA8,
};
use crate::shadow_abi::{inverse, Projection};
use crate::shadow_atlas::Plan;
use crate::tests::{box_mesh, frame_desc, item, material, translation, IDENTITY};
use crate::tests_textures::{texture_record, warmed};
use crate::textures::Textures;

pub fn request(index: u32, kind: u32) -> (RaviaThreeLight, RaviaThreeShadow) {
    let light = RaviaThreeLight {
        kind,
        flags: 1,
        shadow: index.cast_signed(),
        color: [3.0; 4],
        position: [0.0, 0.0, 3.0, 0.0],
        direction: [0.0, 0.0, 1.0, 2.0],
        cone: [0.4, 0.8, 77.0, 0.0],
        ..Default::default()
    };
    let mut shadow = RaviaThreeShadow {
        light_index: index,
        width: 512,
        height: 512,
        map_slot: u32::MAX,
        near: 0.1,
        far: 10.0,
        face_count: if kind == LIGHT_POINT { 6 } else { 1 },
        blur_samples: 8,
        radius: 1.0,
        intensity: 1.0,
        ..Default::default()
    };
    shadow.matrices[..shadow.face_count as usize].fill(IDENTITY);
    (light, shadow)
}

#[test]
fn atlas_scales_then_drops_whole_lights() {
    let mut plan = Plan::default();
    let textures = Textures::default();
    let spot = Projection {
        shadow: request(0, LIGHT_SPOT).1,
        position: [0.0; 4],
        depth: true,
    };
    let cube = Projection {
        shadow: request(1, LIGHT_POINT).1,
        ..spot
    };
    for (blur, bytes) in [(false, 4 << 20), (true, 12 << 20)] {
        plan.build(&[spot; 4], blur, &textures, 2048, 16 << 20);
        // Equal area picks the narrower shelf (§7.1).
        assert_eq!(plan.size.depth, [512, 2048]);
        assert_eq!(plan.size.bytes(), bytes);
        assert!(!plan.budget);
    }
    plan.build(&[cube, spot], true, &textures, 2048, 6 * 64 * 64 * 4);
    assert_eq!(plan.tiles.len(), 6);
    assert!(!plan.size.vsm);
    assert!(plan.budget);
    assert_eq!(plan.size.bytes(), 6 * 64 * 64 * 4);
    plan.build(&[cube], false, &textures, 2048, 6 * 64 * 64 * 4 - 1);
    assert!(plan.tiles.is_empty());
    let mut wide = spot;
    wide.shadow.width = 1024;
    wide.shadow.height = 256;
    plan.build(&[wide, spot], false, &textures, 2048, 16 << 20);
    assert_eq!(plan.tiles[0].index, 6);
    let first = plan.tiles[0].rect;
    plan.build(&[wide, spot], false, &textures, 2048, 16 << 20);
    assert_eq!(first, plan.tiles[0].rect);
}

#[test]
fn bad_projections_do_not_poison_next_frame() {
    let (light, shadow) = request(0, LIGHT_DIRECTIONAL);
    let mut desc = frame_desc(3.0, [0.0; 4]);
    desc.shadow_mode = 2;
    let mut renderer = crate::Renderer::new();
    let lights = [light];
    // SAFETY: Empty uploads, only borrowed records.
    let empty = unsafe { FrameInput::new(&desc, &[], &[], &[], &[]) }.unwrap();
    assert!(renderer.submit(&empty.with_shadows(&[shadow])).is_err());
    let mut singular = shadow;
    singular.matrices[0] = [0.0; 16];
    let mut dependent = shadow;
    dependent.matrices[0] = [
        7., 29., 0., 0., 14., 58., 0., 0., 0., 0., 1., 0., 0., 0., 0., 1.,
    ];
    assert!(inverse(&dependent.matrices[0]).is_none());
    let mut unused = shadow;
    unused.matrices[5] = IDENTITY;
    let mut tiny = shadow;
    tiny.matrices[0][0] = 1e-16;
    for invalid in [
        unused,
        tiny,
        dependent,
        singular,
        RaviaThreeShadow {
            near: 10.0,
            ..shadow
        },
        RaviaThreeShadow {
            reserved: [1; 4],
            ..shadow
        },
        RaviaThreeShadow {
            light_index: 1,
            ..shadow
        },
        RaviaThreeShadow {
            bias: f32::NAN,
            ..shadow
        },
        RaviaThreeShadow {
            face_count: 6,
            ..shadow
        },
        RaviaThreeShadow {
            map_slot: 0,
            ..shadow
        },
        RaviaThreeShadow {
            blur_samples: 65,
            ..shadow
        },
    ] {
        // SAFETY: No nested data pointers.
        let input = unsafe { FrameInput::new(&desc, &[], &[], &[], &[]) }
            .unwrap()
            .with_lights(&lights);
        let info = renderer.submit(&input.with_shadows(&[invalid])).unwrap();
        assert_eq!(info.errors, 1);
    }
    // SAFETY: All records are owned by this test and uploads are empty.
    let input = unsafe { FrameInput::new(&desc, &[], &[], &[], &[]) }
        .unwrap()
        .with_lights(&lights);
    assert_eq!(
        renderer
            .submit(&input.with_shadows(&[shadow]))
            .unwrap()
            .errors,
        0
    );
    assert_eq!(
        inverse(&translation(1.0, 2.0, 3.0)),
        Some(translation(-1.0, -2.0, -3.0))
    );
    let raw = crate::abi::RaviaThreeFrameDesc {
        lights: lights.as_ptr() as u64,
        light_count: 1,
        shadow_count: 1,
        shadows: u64::MAX - 3,
        ..desc
    };
    // SAFETY: The range overflows, and is rejected before constructing a slice.
    assert!(unsafe { FrameInput::from_raw(&raw) }.is_err());
}

#[test]
fn depth_modes_offscreen_caster_and_purge() {
    let mut h = warmed(64);
    let mesh = box_mesh(1.0);
    let uploads = mesh.uploads(0, true);
    let mut visible = item(0, 0, 0, IDENTITY, 1.0);
    visible.flags |= 8;
    let mut hidden = item(0, 0, 1, translation(30.0, 0.0, 0.0), 1.0);
    hidden.flags |= 4;
    let items = [visible, hidden];
    let materials = [material(0, MATERIAL_LAMBERT, [1.0; 4], 0)];
    let (mut spot, mut shadow) = request(0, LIGHT_SPOT);
    let (point, cube) = request(1, LIGHT_POINT);
    spot.flags = 3;
    shadow.map_slot = 0;
    let lights = [spot, point];
    let shadows = [shadow, cube];
    let tex = [texture_record(0, 1, 1, TEX_RGBA8, &[255, 0, 0, 255])];
    let mut desc = frame_desc(3.0, [0.0; 4]);
    let mut scene_bytes = 0;
    for mode in [1, 2, 3, 2] {
        desc.shadow_mode = mode;
        // SAFETY: The mesh and static texels outlive submit.
        let input = unsafe {
            FrameInput::new(&desc, &items, &materials, &uploads, &[])
                .unwrap()
                .with_textures(&tex, &[])
        }
        .with_lights(&lights)
        .with_shadows(&shadows);
        let info = h.renderer.submit(&input).unwrap();
        assert_eq!((info.errors, info.culled, info.draw_calls), (0, 1, 1));
        assert_eq!(h.renderer.casters.len(), if mode == 3 { 2 } else { 1 });
        h.render().unwrap();
        let state = h.renderer.query_info();
        assert_eq!(state.flags >> 8 & 255, 2);
        assert_eq!(state.flags & 0x70, 0);
        scene_bytes = state.target_bytes - h.renderer.shadows.bytes();
    }
    h.renderer.purge_textures();
    let state = h.renderer.query_info();
    assert_eq!(state.target_bytes, scene_bytes);
    assert_eq!(state.flags >> 8 & 255, 0);
    h.renderer.reset_gpu_state();
    assert_eq!(h.renderer.query_info().target_bytes, 0);
}

#[test]
fn refusal_retries_and_late_errors_are_accounted_once() {
    let mut h = warmed(64);
    let mut desc = frame_desc(3.0, [0.0; 4]);
    desc.shadow_mode = 2;
    let (light, shadow) = request(0, LIGHT_DIRECTIONAL);
    let lights = [light];
    let records = [shadow];
    // SAFETY: All data are in the test scope, no nested pointers.
    let input = unsafe { FrameInput::new(&desc, &[], &[], &[], &[]) }
        .unwrap()
        .with_lights(&lights)
        .with_shadows(&records);
    h.renderer.shadows.refuse_above = Some(65536);
    h.renderer.submit(&input).unwrap();
    h.render().unwrap();
    let tries = h.renderer.shadows.allocations;
    assert_eq!(tries, 3);
    assert_eq!(h.renderer.query_info().flags & 0x30, 16);
    assert_eq!(h.renderer.submit(&input).unwrap().errors, 1);
    h.render().unwrap();
    assert_eq!(h.renderer.shadows.allocations, tries);
    h.renderer.shadows.fail_output = true;
    assert_eq!(h.renderer.submit(&input).unwrap().errors, 1);
    assert!(h.render().is_err());
    h.renderer.shadows.fail_output = false;
    assert_eq!(h.renderer.submit(&input).unwrap().errors, 1);
    assert_eq!(h.renderer.submit(&input).unwrap().errors, 0);
}

#[test]
fn projector_retry_and_steady_state_reordering() {
    let mut h = warmed(64);
    let mut desc = frame_desc(3.0, [0.0; 4]);
    let tex = [
        texture_record(0, 1, 1, TEX_RGBA8, &[255, 0, 0, 255]),
        texture_record(1, 1, 1, TEX_RGBA8, &[0, 0, 255, 255]),
    ];
    let mut lights = [RaviaThreeLight::default(); 4];
    let mut shadows = [RaviaThreeShadow::default(); 4];
    for i in 0..4 {
        (lights[i], shadows[i]) = request(
            i as u32,
            [LIGHT_DIRECTIONAL, LIGHT_POINT, LIGHT_SPOT, LIGHT_SPOT][i],
        );
        shadows[i].width = 32;
        shadows[i].height = 32;
        if i >= 2 {
            lights[i].flags = 3;
            shadows[i].map_slot = i as u32 - 2;
        }
    }
    let mesh = box_mesh(0.5);
    let uploads = mesh.uploads(0, true);
    let materials = [material(0, MATERIAL_LAMBERT, [1.0; 4], 0)];
    let mut materials = materials;
    materials[0].alpha_test = 0.3;
    let maps = [crate::tests_maps::maps_record(
        0,
        &[(crate::abi::MAP_MAP, 0)],
    )];
    let items: [_; 100] = std::array::from_fn(|i| {
        let mut draw = item(
            0,
            0,
            i as u32,
            translation((i as f32).mul_add(0.02, -1.0), 0.0, 0.0),
            0.5,
        );
        draw.flags |= 0b1100;
        draw
    });
    h.submit_textured(&desc, &items, &materials, &uploads, &[], &tex, &maps);
    h.renderer.shadows.filters.fail_blit = true;
    for mode in [2, 3] {
        desc.shadow_mode = mode;
        let mut warm = None;
        for i in 0..124 {
            for (light, shadow) in lights.iter_mut().zip(&mut shadows) {
                light.position[0] = (i as f32 * 0.1).sin();
                for m in &mut shadow.matrices[..shadow.face_count as usize] {
                    m[12] = -light.position[0];
                }
            }
            shadows[2].map_slot = i % 2;
            shadows[3].map_slot = 1 - i % 2;
            // SAFETY: The live slices are borrowed only during submit.
            let input = unsafe { FrameInput::new(&desc, &items, &[], &[], &[]) }
                .unwrap()
                .with_lights(&lights)
                .with_shadows(&shadows);
            let info = h.renderer.submit(&input).unwrap();
            assert_eq!(info.errors, if mode == 2 && i == 1 { 2 } else { 0 });
            h.render().unwrap();
            assert_eq!(h.renderer.query_info().flags >> 8 & 255, 4);
            h.renderer.shadows.filters.fail_blit = false;
            if i == 3 {
                warm = Some(h.renderer.frame_capacities());
            }
            if i > 3 {
                assert_eq!(warm, Some(h.renderer.frame_capacities()));
            }
        }
    }
}

fn draw_frame(
    h: &mut crate::tests::Harness,
    mode: u32,
    items: &[crate::abi::RaviaThreeDrawItem],
    lights: &[RaviaThreeLight],
    projections: &[RaviaThreeShadow],
) -> crate::abi::RaviaThreeInfo {
    let mut desc = frame_desc(3.0, [0.0; 4]);
    desc.width = 64.0;
    desc.height = 64.0;
    desc.shadow_mode = mode;
    // SAFETY: Borrowed records, no upload pointers.
    let input = unsafe { FrameInput::new(&desc, items, &[], &[], &[]) }
        .unwrap()
        .with_lights(lights)
        .with_shadows(projections);
    let info = h.renderer.submit(&input).unwrap();
    h.render().unwrap();
    info
}

#[test]
fn shared_pool_preserves_scene_floor_and_upgrades_after_release() {
    use crate::{budget::BudgetPool, tests::Harness, Renderer};
    let pool = Box::leak(Box::new(BudgetPool::new(1_500_000)));
    let make = || {
        let mut h = Harness::new(64);
        h.renderer = Renderer::with_budget_pool(pool);
        h.render().unwrap();
        h
    };
    let (light, shadow) = request(0, LIGHT_DIRECTIONAL);
    let draw = |h: &mut Harness| {
        draw_frame(h, 2, &[], &[light], &[shadow]);
        h.renderer.shadows.bytes()
    };
    let mut a = make();
    let mut b = make();
    let full = draw(&mut a);
    assert_eq!(full, 1 << 20);
    let reduced = draw(&mut b);
    assert!(reduced < full && reduced > 0);
    let before = b.renderer.frame_capacities();
    assert_eq!(draw(&mut b), reduced);
    assert_eq!(before, b.renderer.frame_capacities());
    drop(a);
    assert_eq!(draw(&mut b), full);
    let scene = b.renderer.query_info().target_bytes - full;
    b.renderer.set_max_target_bytes(Some(scene + 65536));
    assert_eq!(draw(&mut b), 65536);
    b.renderer.set_max_target_bytes(None);
    pool.set_budget(1);
    assert_eq!(draw(&mut b), 0);
    assert!(b.renderer.query_info().target_bytes > 0);
    assert_ne!(b.renderer.query_info().flags & 32, 0);
    pool.set_budget(1_500_000);
    assert_eq!(draw(&mut b), full);
    drop(b);
    assert_eq!(pool.reserved(), 0);
}

#[test]
fn projector_pixels_follow_assignment_and_recover() {
    use crate::abi::{RaviaThreeRelease, RELEASE_TEXTURE};
    let mut h = warmed(64);
    let quad = crate::tests_maps::Quad::new(1.0);
    let desc = frame_desc(3.0, [0.0; 4]);
    let tex = [
        texture_record(0, 1, 1, TEX_RGBA8, &[255, 0, 0, 255]),
        texture_record(1, 1, 1, TEX_RGBA8, &[0, 0, 255, 255]),
    ];
    let items = [item(0, 0, 1, IDENTITY, 1.0)];
    h.submit_textured(
        &desc,
        &items,
        &[material(0, MATERIAL_LAMBERT, [1.0; 4], 0)],
        &quad.uploads(0, true, false),
        &[],
        &tex,
        &[],
    );
    let (mut lamp, mut projection) = request(0, LIGHT_SPOT);
    lamp.flags = 2;
    projection.matrices[0][14] = 0.5;
    let mut second = lamp;
    second.color = [0.0; 4];
    second.shadow = 1;
    let draw = |h: &mut crate::tests::Harness, slot| {
        let mut a = projection;
        a.map_slot = slot;
        let mut b = a;
        b.map_slot = 1 - slot;
        b.light_index = 1;
        draw_frame(h, 0, &items, &[lamp, second], &[a, b]);
        h.centre()
    };
    h.renderer.shadows.filters.fail_blit = true;
    let white = draw(&mut h, 0);
    assert!(white[0] > 15 && white[0] == white[2], "{white:?}");
    h.renderer.shadows.filters.fail_blit = false;
    let red = draw(&mut h, 0);
    assert!(red[0] > 15 && red[2] == 0, "{red:?}");
    let steady = h.renderer.frame_capacities();
    let blue = draw(&mut h, 1);
    assert!(blue[2] > 15 && blue[0] == 0, "{blue:?}");
    assert_eq!(steady, h.renderer.frame_capacities());
    h.submit(
        &desc,
        &[],
        &[],
        &[],
        &[RaviaThreeRelease {
            kind: RELEASE_TEXTURE,
            slot: 1,
        }],
    );
    assert_eq!(draw(&mut h, 1), white);
    h.submit_textured(&desc, &[], &[], &[], &[], &tex[1..], &[]);
    assert_eq!(draw(&mut h, 1), blue);
    let recovered = h.renderer.frame_capacities();
    assert_eq!(recovered.shadow_creations, steady.shadow_creations + 1);
    assert_eq!(recovered.scene_creations, steady.scene_creations);
    assert_eq!(draw(&mut h, 1), blue);
    assert_eq!(recovered, h.renderer.frame_capacities());
}

#[test]
fn off_camera_caster_pixels_follow_winding_range_and_displacement() {
    use crate::abi::{ITEM_NEGATIVE_DETERMINANT, MAP_DISPLACEMENT, SIDE_DOUBLE};
    let mut h = warmed(64);
    let quad = crate::tests_maps::Quad::new(1.0);
    let desc = frame_desc(3.0, [0.0; 4]);
    let mut receiver = item(0, 0, 0, IDENTITY, 1.0);
    receiver.flags |= 8;
    let mut caster = item(0, 1, 1, translation(6.0, 0.0, 1.0), 1.0);
    caster.flags |= 4;
    let mut mat = material(1, MATERIAL_LAMBERT, [1.0; 4], 0);
    mat.side = SIDE_DOUBLE;
    h.submit(
        &desc,
        &[],
        &[material(0, MATERIAL_LAMBERT, [1.0; 4], 0), mat],
        &quad.uploads(0, true, false),
        &[],
    );
    let (lamp, mut shadow) = request(0, LIGHT_DIRECTIONAL);
    // Project the off-camera caster at (6,0,1) onto the receiver at the origin.
    shadow.matrices[0][8] = -6.0;
    shadow.matrices[0][10] = -0.5;
    shadow.matrices[0][14] = 0.75;
    let draw = |h: &mut crate::tests::Harness, obj| {
        let info = draw_frame(h, 1, &[receiver, obj], &[lamp], &[shadow]);
        assert_eq!((info.errors, info.culled), (0, 1));
        h.centre()[0]
    };
    let dark = draw(&mut h, caster);
    caster.draw_count = 0;
    let lit = draw(&mut h, caster);
    assert!(lit > 50 && dark < 10, "{dark} {lit}");
    caster.draw_count = 6;
    mat.side = 1;
    h.submit(&desc, &[], &[mat], &[], &[]);
    assert_eq!(draw(&mut h, caster), dark);
    caster.world[0] = -1.0;
    caster.flags |= ITEM_NEGATIVE_DETERMINANT;
    assert_eq!(draw(&mut h, caster), dark);
    let maps = [crate::tests_maps::maps_record(1, &[(MAP_DISPLACEMENT, 0)])];
    let tex = [texture_record(0, 1, 1, TEX_RGBA8, &[128, 0, 0, 255])];
    h.submit_textured(&desc, &[], &[], &[], &[], &tex, &maps);
    assert_eq!(draw(&mut h, caster), lit);
    caster.flags |= 16;
    assert_eq!(
        draw_frame(&mut h, 1, &[caster], &[lamp], &[shadow]).errors,
        1
    );
}

#[test]
fn cube_faces_use_their_own_depth_and_cross_the_shared_edge() {
    use crate::{abi::SIDE_DOUBLE, scene::mul, tests_maps::Quad};
    let mut h = warmed(64);
    let quad = Quad::new(1.0);
    let mut desc = frame_desc(0.0, [0.0; 4]);
    desc.shadow_mode = 2;
    let mut mat = material(0, MATERIAL_LAMBERT, [1.0; 4], 0);
    mat.side = SIDE_DOUBLE;
    h.submit(&desc, &[], &[mat], &quad.uploads(0, true, false), &[]);
    let (mut lamp, mut shadow) = request(0, LIGHT_POINT);
    lamp.position = [0.0; 4];
    shadow.width = 32;
    shadow.height = 32;
    shadow.radius = 0.0;
    // A depth marker fills exactly one face. The other five matrices miss the marker.
    let mut caster = item(0, 0, 1, translation(8.0, 0.0, 0.0), 1.0);
    caster.flags = 4;
    let diagonal = std::f32::consts::FRAC_1_SQRT_2;
    let mut sample = |axis: [f32; 3], marker: usize| {
        let [x, y, z] = axis;
        let mut world = if y == 0.0 {
            [
                -z, 0., x, 0., 0., 1., 0., 0., -x, 0., -z, 0., 0., 0., 0., 1.,
            ]
        } else {
            [
                1., 0., 0., 0., 0., 0., y, 0., 0., -y, 0., 0., 0., 0., 0., 1.,
            ]
        };
        desc.view = inverse(&world).unwrap();
        world = mul(&world, &translation(0.0, 0.0, -2.0));
        let mut receiver = item(0, 0, 2, world, 1.0);
        receiver.flags = 8;
        shadow.matrices.fill(IDENTITY);
        shadow.matrices[marker] = translation(-8.0, 0.0, 0.5);
        let items = [receiver, caster];
        // SAFETY: Live borrowed slices without uploads.
        let input = unsafe { FrameInput::new(&desc, &items, &[], &[], &[]) }.unwrap();
        assert_eq!(
            h.renderer
                .submit(&input.with_lights(&[lamp]).with_shadows(&[shadow]))
                .unwrap()
                .errors,
            0
        );
        h.render().unwrap();
        h.centre()[0]
    };
    let axes = [
        [1., 0., 0.],
        [-1., 0., 0.],
        [0., -1., 0.],
        [0., 1., 0.],
        [0., 0., 1.],
        [0., 0., -1.],
    ];
    for (i, axis) in axes.into_iter().enumerate() {
        let dark = sample(axis, i);
        let lit = sample(axis, (i + 1) % 6);
        assert!(dark < 10 && lit > 50, "face {i}: {dark} {lit}");
    }
    let direction = [diagonal, 0., -diagonal];
    let x = sample(direction, 0);
    let z = sample(direction, 5);
    let lit = sample(direction, 3);
    assert!(x > 0 && z > 0 && x < lit && z < lit, "edge {x} {z} {lit}");
}
