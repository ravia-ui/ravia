//! Lit path tests (plan m10b F2a): light packing (cap, validation, buckets, ambient sum), lit
//! pixels, parameter validation, fog/tone mapping and the light-independent pipeline cache (row 6).

use crate::abi::{
    FrameInput, RaviaThreeDrawItem, RaviaThreeFrameDesc, RaviaThreeInfo, RaviaThreeLight,
    RaviaThreeMaterialRecord, FOG_EXP2, FOG_LINEAR, LIGHT_AMBIENT, LIGHT_DIRECTIONAL,
    LIGHT_HEMISPHERE, LIGHT_POINT, LIGHT_SPOT, MATERIAL_LAMBERT, MATERIAL_MATCAP, MATERIAL_PHONG,
    MATERIAL_PHYSICAL, MATERIAL_STANDARD, MATERIAL_TOON, MAT_FOG, MAX_LIGHTS,
};
use crate::lights::LightSet;
use crate::tests::{box_mesh, frame_desc, item, material, translation, Harness, IDENTITY};

const PI: f32 = std::f32::consts::PI;

fn light(kind: u32, color: f32) -> RaviaThreeLight {
    RaviaThreeLight {
        kind,
        shadow: -1,
        color: [color, color, color, 0.0],
        position: [0.0, 0.0, 3.0, 0.0],
        direction: [0.0, 0.0, 1.0, 2.0],
        cone: [0.5, 0.9, 0.0, 0.0],
        ground: [0.1, 0.1, 0.1, 0.0],
        ..RaviaThreeLight::default()
    }
}

fn submit_lit(
    h: &mut Harness,
    desc: &RaviaThreeFrameDesc,
    items: &[RaviaThreeDrawItem],
    materials: &[RaviaThreeMaterialRecord],
    lights: &[RaviaThreeLight],
) -> RaviaThreeInfo {
    // SAFETY: no uploads.
    let input = unsafe { FrameInput::new(desc, items, materials, &[], &[]) }
        .expect("valid frame")
        .with_lights(lights);
    h.renderer.submit(&input).expect("submit")
}

/// A warmed harness with a unit box (with normals) uploaded in geometry slot 1.
fn lit_harness() -> Harness {
    let mut h = Harness::new(32);
    h.render().expect("warm-up");
    let mesh = box_mesh(1.5);
    let uploads = mesh.uploads(1, true);
    let desc = frame_desc(3.0, [0.0, 0.0, 0.0, 1.0]);
    let info = h.submit(&desc, &[], &[], &uploads, &[]);
    assert_eq!(info.errors, 0);
    h
}

fn lambert(slot: u32, grey: f32) -> RaviaThreeMaterialRecord {
    material(slot, MATERIAL_LAMBERT, [grey, grey, grey, 1.0], MAT_FOG)
}

#[test]
fn light_set_caps_validates_and_buckets() {
    let mut set = LightSet::default();
    let view = IDENTITY;
    let mut records = vec![light(LIGHT_AMBIENT, 0.25), light(LIGHT_AMBIENT, 0.5)];
    records.extend((0..=MAX_LIGHTS).map(|_| light(LIGHT_DIRECTIONAL, 1.0)));
    let errors = set.build(&records, &view, 0, [0.0; 4], [0.0; 4]);
    assert_eq!(errors, 1, "overflow counted once");
    assert_eq!(set.lights.len(), MAX_LIGHTS);
    assert_eq!(set.uniform.ambient[..3], [0.75; 3]);

    // Invalid records are skipped and counted one each; ambient lights never take a slot.
    let mut nan = light(LIGHT_POINT, 1.0);
    nan.position[0] = f32::NAN;
    let mut zero_dir = light(LIGHT_SPOT, 1.0);
    zero_dir.direction = [0.0, 0.0, 0.0, 2.0];
    let mut reserved = light(LIGHT_DIRECTIONAL, 1.0);
    reserved.reserved = 1;
    let unknown = light(9, 1.0);
    let mut flagged = light(LIGHT_POINT, 1.0);
    flagged.flags = 1;
    let mut shadowed = light(LIGHT_SPOT, 1.0);
    shadowed.shadow = 0;
    let records = [
        flagged,
        shadowed,
        light(LIGHT_SPOT, 1.0),
        nan,
        light(LIGHT_POINT, 2.0),
        zero_dir,
        light(LIGHT_DIRECTIONAL, 3.0),
        reserved,
        unknown,
        light(LIGHT_HEMISPHERE, 4.0),
        light(LIGHT_AMBIENT, 0.1),
    ];
    let errors = set.build(&records, &view, FOG_LINEAR, [1.0; 4], [1.0, 9.0, 0.0, 0.0]);
    assert_eq!(errors, 6);
    // hemisphere → directional → point → spot
    assert_eq!(set.uniform.ends, [1, 2, 3, 4]);
    let order: Vec<f32> = set.lights.iter().map(|l| l.color[0]).collect();
    assert_eq!(order, [4.0, 3.0, 2.0, 1.0]);
    assert_eq!(set.uniform.mode[0], FOG_LINEAR);
    assert!((set.uniform.fog_params[1] - 9.0).abs() < f32::EPSILON);

    // View space: point positions transform with the view; directions renormalise.
    let view = translation(0.0, 0.0, -5.0);
    let mut dir = light(LIGHT_DIRECTIONAL, 1.0);
    dir.direction = [0.0, 3.0, 0.0, 0.0];
    let errors = set.build(
        &[light(LIGHT_POINT, 1.0), dir],
        &view,
        7,
        [0.0; 4],
        [0.0; 4],
    );
    assert_eq!(errors, 0);
    assert_eq!(set.lights[0].direction[..3], [0.0, 1.0, 0.0]);
    let p = set.lights[1].position;
    assert!(
        p.iter()
            .zip([0.0, 0.0, -2.0, 0.0])
            .all(|(a, b)| (a - b).abs() < 1e-6),
        "{p:?}"
    );
    assert_eq!(set.uniform.mode[0], 0, "unknown fog kinds disable fog");
}

#[test]
fn lit_materials_render_only_emissive_without_lights() {
    let mut h = lit_harness();
    let desc = frame_desc(3.0, [0.0, 0.0, 0.0, 1.0]);
    let items = [item(1, 1, 1, IDENTITY, 2.0)];
    let mut mat = lambert(1, 1.0);
    mat.params[0] = [0.0, 0.25, 0.0, 0.0]; // emissive
    let info = submit_lit(&mut h, &desc, &items, &[mat], &[]);
    assert_eq!((info.errors, info.draw_calls), (0, 1));
    h.render().expect("render");
    let c = h.centre();
    assert_eq!((c[0], c[2]), (0, 0));
    assert!(c[1] > 100, "emissive green, got {c:?}");
}

#[test]
fn lit_discard_is_specialized_only_when_crossing_zero() {
    let mut h = lit_harness();
    let desc = frame_desc(3.0, [0.0, 0.0, 0.0, 1.0]);
    let items = [item(1, 1, 1, IDENTITY, 2.0)];
    let mut mat = lambert(1, 1.0);
    mat.color[3] = 0.5;
    mat.params[0][1] = 1.0;
    let base = h.renderer.frame_capacities().pipelines;
    for (threshold, visible, variants) in [
        (0.0, true, 1),
        (0.6, false, 2),
        (0.25, true, 2),
        (0.0, true, 2),
    ] {
        mat.version += 1;
        mat.alpha_test = threshold;
        assert_eq!(submit_lit(&mut h, &desc, &items, &[mat], &[]).errors, 0);
        h.render().expect("render");
        assert_eq!(h.centre()[1] > 100, visible);
        assert_eq!(h.renderer.frame_capacities().pipelines, base + variants);
    }
}

#[test]
fn ambient_light_scales_lambert_by_reciprocal_pi() {
    let mut h = lit_harness();
    let desc = frame_desc(3.0, [0.0, 0.0, 0.0, 1.0]);
    let items = [item(1, 1, 1, IDENTITY, 2.0)];
    // diffuse 0.5 × ambient π / π = 0.5 linear → sRGB 188.
    let info = submit_lit(
        &mut h,
        &desc,
        &items,
        &[lambert(1, 0.5)],
        &[light(LIGHT_AMBIENT, PI)],
    );
    assert_eq!(info.errors, 0);
    h.render().expect("render");
    let c = h.centre();
    for channel in &c[..3] {
        assert!((187..=189).contains(channel), "got {c:?}");
    }
}

#[test]
fn every_lit_kind_draws_and_responds_to_a_light() {
    for kind in [
        MATERIAL_LAMBERT,
        MATERIAL_PHONG,
        MATERIAL_STANDARD,
        MATERIAL_PHYSICAL,
        MATERIAL_TOON,
        MATERIAL_MATCAP,
    ] {
        let mut h = lit_harness();
        let desc = frame_desc(3.0, [0.0, 0.0, 0.0, 1.0]);
        let items = [item(1, 1, 1, IDENTITY, 2.0)];
        let mut mat = material(1, kind, [0.8, 0.8, 0.8, 1.0], 0);
        mat.params[1] = [0.07, 0.07, 0.07, 30.0]; // Phong specular / shininess
        mat.params[2] = [0.5, 0.0, 0.0, 0.0]; // roughness, metalness
        mat.params[5] = [1.0, 1.0, 1.0, 1.0]; // specularIntensity, specularColor
        mat.params[6] = [1.5, 0.0, 0.0, 0.0]; // ior
        let info = submit_lit(&mut h, &desc, &items, &[mat], &[]);
        assert_eq!((info.errors, info.draw_calls), (0, 1), "kind {kind}");
        h.render().expect("render");
        let dark = h.centre();
        let info = submit_lit(&mut h, &desc, &items, &[], &[light(LIGHT_DIRECTIONAL, 2.0)]);
        assert_eq!(info.errors, 0);
        h.render().expect("render");
        let lit = h.centre();
        if kind == MATERIAL_MATCAP {
            // Unlit: identical with or without lights, and not black.
            assert_eq!(dark, lit);
            assert!(lit[0] > 0);
        } else {
            assert_eq!(dark[..3], [0, 0, 0], "kind {kind}");
            assert!(lit[0] > 50, "kind {kind}: {lit:?}");
        }
    }
}

#[test]
fn non_finite_params_clear_the_slot_until_a_valid_record() {
    let mut h = lit_harness();
    let desc = frame_desc(3.0, [0.0, 0.0, 0.0, 1.0]);
    let items = [item(1, 1, 1, IDENTITY, 2.0)];
    let lights = [light(LIGHT_AMBIENT, PI)];
    assert_eq!(
        submit_lit(&mut h, &desc, &items, &[lambert(1, 0.5)], &lights).draw_calls,
        1
    );
    let mut bad = lambert(1, 0.5);
    bad.params[2][0] = f32::INFINITY;
    let info = submit_lit(&mut h, &desc, &items, &[bad], &lights);
    assert_eq!((info.errors, info.draw_calls, info.materials), (1, 0, 0));
    let mut unused = lambert(1, 0.5);
    unused.params[8][3] = 1.0; // floats 25–35 must be 0
    assert_eq!(
        submit_lit(&mut h, &desc, &items, &[unused], &lights).errors,
        1
    );
    let mut reserved = lambert(1, 0.5);
    reserved.params[6][1] = 1.0; // float 25: first reserved float (§6.2)
    assert_eq!(
        submit_lit(&mut h, &desc, &items, &[reserved], &lights).errors,
        1
    );
    let info = submit_lit(&mut h, &desc, &items, &[lambert(1, 0.5)], &lights);
    assert_eq!((info.errors, info.draw_calls), (0, 1));
}

#[test]
fn fog_applies_only_to_fogged_materials() {
    let mut h = lit_harness();
    let mut desc = frame_desc(3.0, [0.0, 0.0, 0.0, 1.0]);
    desc.fog_kind = FOG_EXP2;
    desc.fog_color = [0.0, 0.0, 1.0, 1.0];
    desc.fog_params = [0.0, 0.0, 10.0, 0.0]; // dense: fully fogged at view z ≈ 2.25
    let items = [item(1, 1, 1, IDENTITY, 2.0)];
    let lights = [light(LIGHT_AMBIENT, PI)];
    submit_lit(&mut h, &desc, &items, &[lambert(1, 0.5)], &lights);
    h.render().expect("render");
    assert_eq!(h.centre(), [0, 0, 255, 255]);
    let mut unfogged = lambert(1, 0.5);
    unfogged.flags &= !MAT_FOG;
    submit_lit(&mut h, &desc, &items, &[unfogged], &lights);
    h.render().expect("render");
    assert!(h.centre()[0] > 150);
}

#[test]
fn lights_pipeline_cache() {
    let mut h = lit_harness();
    let items = [
        item(1, 1, 1, translation(-0.8, 0.0, 0.0), 2.0),
        item(1, 2, 2, translation(0.8, 0.0, 0.0), 2.0),
    ];
    let mut standard = material(2, MATERIAL_STANDARD, [0.8, 0.4, 0.2, 1.0], MAT_FOG);
    standard.params[2] = [0.5, 0.2, 0.0, 0.0];
    let mats = [lambert(1, 0.6), standard];
    let mixed = |n: usize| -> Vec<RaviaThreeLight> {
        let kinds = [
            LIGHT_DIRECTIONAL,
            LIGHT_POINT,
            LIGHT_SPOT,
            LIGHT_HEMISPHERE,
            LIGHT_AMBIENT,
        ];
        (0..n).map(|i| light(kinds[i % kinds.len()], 1.0)).collect()
    };
    let sequence = |h: &mut Harness, first: bool| {
        for (step, n) in [1_usize, 8, 0, 3].into_iter().enumerate() {
            let mut desc = frame_desc(3.0, [0.0, 0.0, 0.0, 1.0]);
            desc.fog_kind = if step % 2 == 0 { FOG_LINEAR } else { 0 };
            desc.fog_params = [1.0, 10.0, 0.0, 0.0];
            desc.tone_mapping = [0, 4, 6, 7][step];
            let materials: &[RaviaThreeMaterialRecord] =
                if first && step == 0 { &mats } else { &[] };
            let info = submit_lit(h, &desc, &items, materials, &mixed(n));
            assert_eq!((info.errors, info.draw_calls), (0, 2));
            h.render().expect("render");
        }
    };
    sequence(&mut h, true);
    let warm = h.renderer.frame_capacities();
    for _ in 0..3 {
        sequence(&mut h, false);
    }
    let after = h.renderer.frame_capacities();
    assert_eq!(
        after.pipelines, warm.pipelines,
        "light count, fog and tone mapping are not keys"
    );
    assert_eq!(after.lights, warm.lights);
    assert_eq!(after, warm);
}

/// Decodes an IEEE half float (the LUT's texel format).
fn half_to_f32(bits: u16) -> f32 {
    let sign = if bits & 0x8000 == 0 { 1.0 } else { -1.0 };
    let exponent = i32::from((bits >> 10) & 0x1f);
    let mantissa = f32::from(bits & 0x3ff);
    match exponent {
        0 => sign * mantissa * 2f32.powi(-24),
        31 => f32::NAN,
        _ => sign * (1.0 + mantissa / 1024.0) * 2f32.powi(exponent - 15),
    }
}

#[test]
fn dfg_lut_matches_r186_data_and_decodes() {
    use crate::dfg_lut::{DFG_LUT, DFG_LUT_SIZE};
    // Checksums of r186 `src/nodes/functions/BSDF/DFGLUT.js` DATA (512 halfs): plain sum and a
    // position-weighted sum mod 2^61 − 1, so a reordered or edited table fails.
    assert_eq!(DFG_LUT.len(), (DFG_LUT_SIZE * DFG_LUT_SIZE * 2) as usize);
    let sum: u64 = DFG_LUT.iter().map(|&v| u64::from(v)).sum();
    let weighted = DFG_LUT.iter().enumerate().fold(0u64, |acc, (i, &v)| {
        (acc + (i as u64 + 1) * u64::from(v)) % ((1u64 << 61) - 1)
    });
    assert_eq!(sum, 5_927_208);
    assert_eq!(weighted, 1_389_478_096);
    // First texel (roughness 0, dotNV 0) as r186 stores it; every texel is a finite (scale, bias)
    // pair with scale + bias ≤ 1 (energy conservation, within half precision).
    assert!((half_to_f32(DFG_LUT[0]) - 0.147_094_73).abs() < 1e-6);
    assert!((half_to_f32(DFG_LUT[1]) - 0.852_050_8).abs() < 1e-6);
    for texel in DFG_LUT.chunks_exact(2) {
        let (scale, bias) = (half_to_f32(texel[0]), half_to_f32(texel[1]));
        assert!(scale.is_finite() && bias.is_finite() && scale >= 0.0 && bias >= 0.0);
        assert!(scale + bias <= 1.0005, "{scale} + {bias}");
    }
}

#[test]
fn zero_sheen_roughness_is_clamped_like_r186() {
    // r186 clamps sheenRoughness to [0.0001, 1]; without the clamp 0 gives NaN pixels.
    let render = |sheen_roughness: f32| {
        let mut h = lit_harness();
        let desc = frame_desc(3.0, [0.0, 0.0, 0.0, 1.0]);
        let items = [item(1, 1, 1, IDENTITY, 2.0)];
        let mut mat = material(1, MATERIAL_PHYSICAL, [0.8, 0.8, 0.8, 1.0], 0);
        mat.params[2] = [0.5, 0.0, 0.0, 0.0]; // roughness, metalness
        mat.params[3] = [0.0, 0.0, 1.0, sheen_roughness]; // clearcoat, ccRoughness, sheen, sheenRoughness
        mat.params[4] = [1.0, 1.0, 1.0, 0.0]; // sheenColor
        mat.params[5] = [1.0, 1.0, 1.0, 1.0]; // specularIntensity, specularColor
        mat.params[6] = [1.5, 0.0, 0.0, 0.0]; // ior
        let info = submit_lit(
            &mut h,
            &desc,
            &items,
            &[mat],
            &[light(LIGHT_DIRECTIONAL, 2.0)],
        );
        assert_eq!((info.errors, info.draw_calls), (0, 1));
        h.render().expect("render");
        h.centre()
    };
    let zero = render(0.0);
    assert_eq!(zero, render(0.0001));
    assert!(zero[0] > 50, "{zero:?}");
    assert_eq!(render(1.0), render(2.0), "clamped to 1");
}
