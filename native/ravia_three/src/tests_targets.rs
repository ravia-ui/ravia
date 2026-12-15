//! Must-fail #6 (plan F1b B11): the F3 target ladder, 64-px bucketing with shrink hysteresis,
//! drop-before-allocate and first-come-first-served sharing of a budget pool. Each test uses its
//! own leaked [`BudgetPool`], so parallel tests never see each other's reservations.

use crate::abi::{
    RaviaThreeFrameDesc, RaviaThreeInfo, FRAME_MULTISAMPLE, INFO_DEGRADED, INFO_OVER_BUDGET,
    MATERIAL_BASIC,
};
use crate::budget::BudgetPool;
use crate::targets::{bucket, target_bytes, SHRINK_FRAMES};
use crate::tests::{box_mesh, frame_desc, item, material, Harness, IDENTITY};
use crate::Renderer;

const GREEN: [f32; 4] = [0.0, 1.0, 0.0, 1.0];

fn pool(budget: u64) -> &'static BudgetPool {
    Box::leak(Box::new(BudgetPool::new(budget)))
}

/// A warmed harness of `host` px whose renderer reserves from `pool`, with one box uploaded.
fn harness(host: u32, pool: &'static BudgetPool) -> Harness {
    let mut h = Harness::new(host);
    h.renderer = Renderer::with_budget_pool(pool);
    h.render().expect("warm-up clear");
    let mesh = box_mesh(1.0);
    let desc = sized(host as f32, true);
    h.submit(
        &desc,
        &[item(1, 1, 1, IDENTITY, 0.9)],
        &[material(1, MATERIAL_BASIC, GREEN, 0)],
        &mesh.uploads(1, false),
        &[],
    );
    h
}

fn sized(logical: f32, multisample: bool) -> RaviaThreeFrameDesc {
    let mut desc = frame_desc(3.0, [0.0; 4]);
    desc.width = logical;
    desc.height = logical;
    desc.pixel_ratio = 1.0;
    if multisample {
        desc.flags |= FRAME_MULTISAMPLE;
    }
    desc
}

/// Submits `desc` (keeping the uploaded box), renders, and returns the post-render state.
fn frame(h: &mut Harness, desc: &RaviaThreeFrameDesc) -> RaviaThreeInfo {
    h.submit(desc, &[item(1, 1, 1, IDENTITY, 0.9)], &[], &[], &[]);
    h.render().expect("render");
    h.renderer.query_info()
}

fn square(px: u32, samples: u32) -> u64 {
    target_bytes(bucket(px), bucket(px), samples)
}

#[test]
fn targets_ladder_steps_samples_then_pixel_ratio_down_to_the_floor() {
    let pool = pool(u64::MAX);
    let mut h = harness(512, pool);
    let desc = sized(512.0, true);
    // (cap, samples, effective ratio, degraded, over budget, bytes)
    let cases: [(Option<u64>, u32, f32, bool, bool, u64); 6] = [
        (None, 4, 1.0, false, false, square(512, 4)),
        (Some(3_200_000), 1, 1.0, true, false, square(512, 1)),
        (Some(1_800_000), 1, 0.75, true, false, square(384, 1)),
        (Some(1_300_000), 1, 0.5625, true, false, square(288, 1)),
        (Some(800_000), 1, 0.5, true, false, square(256, 1)),
        (Some(100_000), 1, 0.5, true, true, square(256, 1)),
    ];
    for (cap, samples, ratio, degraded, over, bytes) in cases {
        h.renderer.set_max_target_bytes(cap);
        let info = frame(&mut h, &desc);
        let what = format!("cap {cap:?}");
        assert_eq!(info.sample_count, samples, "{what}");
        assert!((info.pixel_ratio - ratio).abs() < 1e-6, "{what}: {info:?}");
        assert_eq!(info.flags & INFO_DEGRADED != 0, degraded, "{what}");
        assert_eq!(info.flags & INFO_OVER_BUDGET != 0, over, "{what}");
        assert_eq!(info.target_bytes, bytes, "{what}");
        assert_eq!(
            pool.reserved(),
            bytes,
            "{what}: the pool holds exactly this set"
        );
        // The submit after the render reports the same state (C# `Info.Render`).
        let submitted = h.submit(&desc, &[item(1, 1, 1, IDENTITY, 0.9)], &[], &[], &[]);
        assert_eq!(submitted.target_bytes, bytes, "{what}");
        assert_eq!(submitted.sample_count, samples, "{what}");
    }
    // Removing the cap re-runs the ladder back to full quality.
    h.renderer.set_max_target_bytes(None);
    let info = frame(&mut h, &desc);
    assert_eq!(
        (info.sample_count, info.flags),
        (4, crate::abi::INFO_DEVICE_READY)
    );
}

#[test]
fn targets_bucketing_skips_small_drags_and_shrinks_after_thirty_frames() {
    let pool = pool(u64::MAX);
    let mut h = harness(512, pool);
    let allocations = |h: &Harness| h.renderer.target_allocations();
    frame(&mut h, &sized(200.0, true));
    assert_eq!(allocations(&h), 1);
    assert_eq!(pool.reserved(), square(256, 4));

    // A 10-px drag (and more) inside the 256-px bucket never reallocates.
    for logical in [210.0, 220.0, 250.0, 256.0] {
        frame(&mut h, &sized(logical, true));
        assert_eq!(allocations(&h), 1, "logical {logical}");
    }
    // Leaving the bucket upward reallocates immediately.
    frame(&mut h, &sized(260.0, true));
    assert_eq!(allocations(&h), 2);
    assert_eq!(pool.reserved(), square(320, 4));

    // Fitting a smaller bucket shrinks only on the 30th consecutive rendered frame.
    let small = sized(200.0, true);
    for _ in 1..SHRINK_FRAMES {
        frame(&mut h, &small);
    }
    assert_eq!(allocations(&h), 2);
    frame(&mut h, &small);
    assert_eq!(allocations(&h), 3);
    assert_eq!(pool.reserved(), square(256, 4));

    // A frame back in the large bucket resets the shrink counter.
    for _ in 1..SHRINK_FRAMES {
        frame(&mut h, &sized(100.0, true));
    }
    frame(&mut h, &small);
    frame(&mut h, &sized(100.0, true));
    assert_eq!(allocations(&h), 3);
}

#[test]
fn targets_drop_old_set_before_allocating_the_new_one() {
    let pool = pool(u64::MAX);
    let mut h = harness(512, pool);
    frame(&mut h, &sized(200.0, true));
    let old = pool.reserved();
    assert_eq!(old, square(256, 4));

    pool.reset_peak();
    frame(&mut h, &sized(400.0, true));
    let new = pool.reserved();
    assert_eq!(new, square(448, 4));
    assert!(
        pool.peak() <= old.max(new),
        "peak {} > max({old}, {new})",
        pool.peak()
    );

    pool.reset_peak();
    for _ in 0..SHRINK_FRAMES {
        frame(&mut h, &sized(200.0, true));
    }
    assert_eq!(pool.reserved(), old);
    assert!(pool.peak() <= old.max(new));

    // Device reset and renderer drop release the reservation.
    h.renderer.reset_gpu_state();
    assert_eq!(pool.reserved(), 0);
    frame(&mut h, &sized(200.0, true));
    assert_eq!(pool.reserved(), old);
    drop(h);
    assert_eq!(pool.reserved(), 0);
}

#[test]
fn targets_two_renderers_share_the_pool_first_come_first_served() {
    let first_bytes = square(256, 4);
    let pool = pool(first_bytes + 330_000);
    let mut a = harness(512, pool);
    let mut b = harness(512, pool);

    let info_a = frame(&mut a, &sized(256.0, true));
    assert_eq!(
        (info_a.sample_count, info_a.flags),
        (4, crate::abi::INFO_DEVICE_READY)
    );

    // The second renderer walks its own ladder (1× 786 KB, 0.75 → 192 px 442 KB, 0.5625 → 192-px
    // bucket, floor 0.5 → 128 px 196 KB fits) and never evicts the first.
    let info_b = frame(&mut b, &sized(256.0, true));
    assert_eq!(info_b.sample_count, 1);
    assert!((info_b.pixel_ratio - 0.5).abs() < 1e-6);
    assert_eq!(info_b.flags, INFO_DEGRADED | crate::abi::INFO_DEVICE_READY);
    assert_eq!(info_b.target_bytes, square(128, 1));
    let info_a = frame(&mut a, &sized(256.0, true));
    assert_eq!(
        (info_a.sample_count, info_a.flags),
        (4, crate::abi::INFO_DEVICE_READY)
    );
    assert_eq!(pool.reserved(), first_bytes + square(128, 1));

    // Dropping a renderer releases its bytes.
    drop(a);
    assert_eq!(pool.reserved(), square(128, 1));
    drop(b);
    assert_eq!(pool.reserved(), 0);
}

#[test]
fn process_pool_budget_can_be_read_and_forced_reservations_report_over_budget() {
    let pool = pool(1000);
    assert_eq!(pool.budget(), 1000);
    let r = pool.try_reserve(600).expect("fits");
    assert!(pool.try_reserve(600).is_none());
    assert_eq!(pool.available(), 400);
    let forced = pool.reserve_forced(600);
    assert_eq!((pool.reserved(), forced.bytes()), (1200, 600));
    assert_eq!(pool.available(), 0);
    drop((r, forced));
    assert_eq!(pool.reserved(), 0);
    pool.set_budget(2000);
    assert_eq!(pool.available(), 2000);
    assert!(BudgetPool::process().budget() > 0);
}

#[test]
fn targets_degraded_renderer_upgrades_once_the_pool_frees_bytes() {
    let first_bytes = square(256, 4);
    let shared = pool(first_bytes + 330_000);
    let mut a = harness(512, shared);
    let mut b = harness(512, shared);
    frame(&mut a, &sized(256.0, true));
    let info_b = frame(&mut b, &sized(256.0, true));
    assert_eq!(info_b.flags, INFO_DEGRADED | crate::abi::INFO_DEVICE_READY);

    // Unrelated churn that frees nothing useful does not reallocate.
    let allocations = b.renderer.target_allocations();
    frame(&mut b, &sized(256.0, true));
    assert_eq!(b.renderer.target_allocations(), allocations);

    // The route switch completes: the first renderer drops, the second upgrades on its next render.
    drop(a);
    let info_b = frame(&mut b, &sized(256.0, true));
    assert_eq!(
        (info_b.sample_count, info_b.flags),
        (4, crate::abi::INFO_DEVICE_READY)
    );
    assert!((info_b.pixel_ratio - 1.0).abs() < 1e-6);
    assert_eq!(shared.reserved(), first_bytes);

    // A floor allocation that was over budget recovers the same way.
    let tight = pool(first_bytes);
    let mut c = harness(512, tight);
    let mut d = harness(512, tight);
    frame(&mut c, &sized(256.0, true));
    let info_d = frame(&mut d, &sized(256.0, true));
    assert_ne!(info_d.flags & INFO_OVER_BUDGET, 0);
    drop(c);
    let info_d = frame(&mut d, &sized(256.0, true));
    assert_eq!(
        (info_d.sample_count, info_d.flags),
        (4, crate::abi::INFO_DEVICE_READY)
    );
}

#[test]
fn targets_over_budget_floors_do_not_reallocate_each_other_after_a_release() {
    // Every renderer lands on the forced floor (128 px at 1×), so `reserved` exceeds the budget.
    let tight = pool(square(128, 1) + 1000);
    let mut a = harness(512, tight);
    let mut b = harness(512, tight);
    let mut c = harness(512, tight);
    let desc = sized(256.0, true);
    for h in [&mut a, &mut b, &mut c] {
        frame(h, &desc);
    }
    drop(a);
    let mut a2 = harness(512, tight);
    frame(&mut a2, &desc);
    let (before_b, before_c) = (
        b.renderer.target_allocations(),
        c.renderer.target_allocations(),
    );
    for _ in 0..10 {
        frame(&mut b, &desc);
        frame(&mut c, &desc);
    }
    assert_eq!(
        (
            b.renderer.target_allocations() - before_b,
            c.renderer.target_allocations() - before_c
        ),
        (0, 0)
    );
    assert_ne!(b.renderer.query_info().flags & INFO_OVER_BUDGET, 0);
}

#[test]
fn targets_forced_floor_clears_over_budget_once_the_floor_fits() {
    // Room for exactly one floor set: the second renderer is forced over budget.
    let tight = pool(square(128, 1) + 1000);
    let mut a = harness(512, tight);
    let mut b = harness(512, tight);
    let desc = sized(256.0, true);
    frame(&mut a, &desc);
    assert_eq!(
        a.renderer.query_info().flags,
        INFO_DEGRADED | crate::abi::INFO_DEVICE_READY
    );
    assert_ne!(frame(&mut b, &desc).flags & INFO_OVER_BUDGET, 0);
    drop(a);
    // Only the floor fits now: re-reserved through the budget, `over_budget` clears.
    let info = frame(&mut b, &desc);
    assert_eq!(info.flags, INFO_DEGRADED | crate::abi::INFO_DEVICE_READY);
    assert_eq!(tight.reserved(), square(128, 1));
    let allocations = b.renderer.target_allocations();
    for _ in 0..5 {
        frame(&mut b, &desc);
    }
    assert_eq!(b.renderer.target_allocations(), allocations);
}

#[test]
fn targets_device_refused_rung_is_not_retried_until_the_device_changes() {
    let free = pool(u64::MAX);
    let mut h = harness(512, free);
    h.renderer.targets_mut().fail_samples_above = Some(1);
    let desc = sized(256.0, true);
    let info = frame(&mut h, &desc);
    assert_eq!(
        (info.sample_count, info.flags),
        (1, INFO_DEGRADED | crate::abi::INFO_DEVICE_READY)
    );
    assert_eq!(h.renderer.targets_mut().failed_allocations(), 1);
    assert!(h.renderer.targets_mut().remembers_failed_rung());
    let allocations = h.renderer.target_allocations();

    // Other renderers releasing bytes must not make it retry the refused 4× rung every frame.
    for _ in 0..10 {
        drop(free.try_reserve(1));
        frame(&mut h, &desc);
    }
    assert_eq!(h.renderer.target_allocations(), allocations);
    assert_eq!(h.renderer.targets_mut().failed_allocations(), 1);

    // A cap change re-runs the ladder but still skips the refused rung.
    h.renderer.set_max_target_bytes(Some(u64::MAX / 2));
    frame(&mut h, &desc);
    assert_eq!(h.renderer.targets_mut().failed_allocations(), 1);

    // A device change forgets it: the new device gets one 4× attempt.
    h.key += 1;
    frame(&mut h, &desc);
    assert_eq!(h.renderer.targets_mut().failed_allocations(), 2);
    h.renderer.targets_mut().fail_samples_above = None;
    h.key += 1;
    let info = frame(&mut h, &desc);
    assert_eq!(
        (info.sample_count, info.flags),
        (4, crate::abi::INFO_DEVICE_READY)
    );
    assert!(!h.renderer.targets_mut().remembers_failed_rung());
}
