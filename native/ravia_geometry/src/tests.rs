use std::mem::{align_of, offset_of, size_of};

use crate::overlay::{
    place_overlay_box, PLACEMENT_BOTTOM_CENTER, PLACEMENT_BOTTOM_END, PLACEMENT_BOTTOM_START,
    PLACEMENT_LEFT_CENTER, PLACEMENT_NONE, PLACEMENT_RIGHT_CENTER, PLACEMENT_TOP_CENTER,
    PLACEMENT_TOP_END, PLACEMENT_TOP_START, PLACEMENT_VIEWPORT_BOTTOM, PLACEMENT_VIEWPORT_CENTER,
    PLACEMENT_VIEWPORT_POINT,
};
use crate::LayoutBox;

#[test]
fn layout_box_abi_layout_and_defaults() {
    assert_eq!(size_of::<LayoutBox>(), 24);
    assert_eq!(align_of::<LayoutBox>(), 4);
    assert_eq!(offset_of!(LayoutBox, x), 0);
    assert_eq!(offset_of!(LayoutBox, y), 4);
    assert_eq!(offset_of!(LayoutBox, width), 8);
    assert_eq!(offset_of!(LayoutBox, height), 12);
    assert_eq!(offset_of!(LayoutBox, content_width), 16);
    assert_eq!(offset_of!(LayoutBox, content_height), 20);

    let zero = LayoutBox::default();
    assert_eq!(
        zero,
        LayoutBox {
            x: 0.0,
            y: 0.0,
            width: 0.0,
            height: 0.0,
            content_width: 0.0,
            content_height: 0.0,
        }
    );
}

#[test]
fn m2a_overlay_place_box_auto_flips_and_clamps() {
    let bottom_anchor = LayoutBox {
        x: 20.0,
        y: 170.0,
        width: 60.0,
        height: 24.0,
        content_width: 60.0,
        content_height: 24.0,
    };
    let (fx, fy) = place_overlay_box(
        bottom_anchor,
        80.0,
        50.0,
        200.0,
        200.0,
        PLACEMENT_BOTTOM_START,
        6,
        false,
    );
    assert!((fx - 20.0).abs() < 0.01);
    assert!(
        (fy - 114.0).abs() < 0.01,
        "expected flip above anchor: {fy}"
    );

    let (_, ty) = place_overlay_box(
        LayoutBox {
            x: 10.0,
            y: 5.0,
            width: 50.0,
            height: 20.0,
            content_width: 50.0,
            content_height: 20.0,
        },
        60.0,
        40.0,
        200.0,
        200.0,
        PLACEMENT_TOP_START,
        4,
        false,
    );
    assert!((ty - 29.0).abs() < 0.01, "expected flip below anchor: {ty}");

    let (lx, _) = place_overlay_box(
        LayoutBox {
            x: 10.0,
            y: 80.0,
            width: 40.0,
            height: 20.0,
            content_width: 40.0,
            content_height: 20.0,
        },
        60.0,
        20.0,
        200.0,
        200.0,
        PLACEMENT_LEFT_CENTER,
        4,
        false,
    );
    assert!((lx - 54.0).abs() < 0.01, "expected flip right: {lx}");

    let (rx, _) = place_overlay_box(
        LayoutBox {
            x: 150.0,
            y: 80.0,
            width: 40.0,
            height: 20.0,
            content_width: 40.0,
            content_height: 20.0,
        },
        60.0,
        20.0,
        200.0,
        200.0,
        PLACEMENT_RIGHT_CENTER,
        4,
        false,
    );
    assert!((rx - 86.0).abs() < 0.01, "expected flip left: {rx}");

    let (cx, cy) = place_overlay_box(
        LayoutBox::default(),
        60.0,
        40.0,
        200.0,
        100.0,
        PLACEMENT_VIEWPORT_CENTER,
        0,
        false,
    );
    assert!((cx - 70.0).abs() < 0.01 && (cy - 30.0).abs() < 0.01);
}

#[test]
fn overlay_place_box_rtl_mirrors_logical_edges_and_preserves_physical_sides() {
    let anchor = LayoutBox {
        x: 100.0,
        y: 50.0,
        width: 80.0,
        height: 24.0,
        content_width: 80.0,
        content_height: 24.0,
    };
    let place = |placement, is_rtl| {
        place_overlay_box(anchor, 40.0, 20.0, 400.0, 300.0, placement, 4, is_rtl)
    };

    let (ltr_x, _) = place(PLACEMENT_BOTTOM_START, false);
    let (rtl_x, _) = place(PLACEMENT_BOTTOM_START, true);
    assert!((ltr_x - 100.0).abs() < 0.1);
    assert!(
        (rtl_x - 140.0).abs() < 0.1,
        "RTL BottomStart must align right edge (100+80-40=140), got {rtl_x}"
    );

    let (rtl_end_x, _) = place(PLACEMENT_BOTTOM_END, true);
    assert!((rtl_end_x - 100.0).abs() < 0.1);

    let (rtl_top_start_x, rtl_top_start_y) = place(PLACEMENT_TOP_START, true);
    assert!((rtl_top_start_x - 140.0).abs() < 0.1);
    assert!((rtl_top_start_y - 26.0).abs() < 0.1);

    let (rtl_top_end_x, rtl_top_end_y) = place(PLACEMENT_TOP_END, true);
    assert!((rtl_top_end_x - 100.0).abs() < 0.1);
    assert!((rtl_top_end_y - 26.0).abs() < 0.1);

    // Physical LeftCenter/RightCenter never flip in RTL.
    let (lc_ltr, _) = place(PLACEMENT_LEFT_CENTER, false);
    let (lc_rtl, _) = place(PLACEMENT_LEFT_CENTER, true);
    assert!((lc_ltr - lc_rtl).abs() < 0.1);

    let (rc_ltr, _) = place(PLACEMENT_RIGHT_CENTER, false);
    let (rc_rtl, _) = place(PLACEMENT_RIGHT_CENTER, true);
    assert!((rc_ltr - rc_rtl).abs() < 0.1);
}

#[test]
fn overlay_place_box_centered_default_and_non_finite_inputs() {
    let anchor = LayoutBox {
        x: 100.0,
        y: 80.0,
        width: 80.0,
        height: 24.0,
        ..LayoutBox::default()
    };

    // PLACEMENT_NONE defaults to BottomStart (and mirrors to BottomEnd in RTL).
    let (none_ltr_x, none_ltr_y) =
        place_overlay_box(anchor, 40.0, 20.0, 400.0, 300.0, PLACEMENT_NONE, 4, false);
    assert!((none_ltr_x - 100.0).abs() < 0.01);
    assert!((none_ltr_y - 108.0).abs() < 0.01);

    let (none_rtl_x, _) =
        place_overlay_box(anchor, 40.0, 20.0, 400.0, 300.0, PLACEMENT_NONE, 4, true);
    assert!((none_rtl_x - 140.0).abs() < 0.01);

    let (bottom_center_x, bottom_center_y) = place_overlay_box(
        anchor,
        40.0,
        20.0,
        400.0,
        300.0,
        PLACEMENT_BOTTOM_CENTER,
        6,
        false,
    );
    assert!((bottom_center_x - 120.0).abs() < 0.01);
    assert!((bottom_center_y - 110.0).abs() < 0.01);

    let (top_center_x, top_center_y) = place_overlay_box(
        anchor,
        40.0,
        20.0,
        400.0,
        300.0,
        PLACEMENT_TOP_CENTER,
        6,
        false,
    );
    assert!((top_center_x - 120.0).abs() < 0.01);
    assert!((top_center_y - 54.0).abs() < 0.01);

    let (top_end_x, top_end_y) = place_overlay_box(
        anchor,
        40.0,
        20.0,
        400.0,
        300.0,
        PLACEMENT_TOP_END,
        6,
        false,
    );
    assert!((top_end_x - 140.0).abs() < 0.01);
    assert!((top_end_y - 54.0).abs() < 0.01);

    // Non-finite anchor and negative/NaN sizes sanitize cleanly to 0 without NaN propagation.
    let bad_anchor = LayoutBox {
        x: f32::NAN,
        y: f32::INFINITY,
        width: -10.0,
        height: f32::NEG_INFINITY,
        ..LayoutBox::default()
    };
    let (sx, sy) = place_overlay_box(
        bad_anchor,
        f32::NAN,
        -5.0,
        200.0,
        100.0,
        PLACEMENT_BOTTOM_START,
        0,
        false,
    );
    assert!(sx.is_finite() && sy.is_finite());
    assert!((sx - 0.0).abs() < 0.01 && (sy - 0.0).abs() < 0.01);
}

#[test]
fn overlay_place_box_viewport_bottom_and_viewport_point() {
    let anchor = LayoutBox {
        x: 10.0,
        y: 20.0,
        width: 40.0,
        height: 20.0,
        ..LayoutBox::default()
    };

    // Full-width sheet docked flush to viewport bottom.
    let (bx, by) = place_overlay_box(
        anchor,
        400.0,
        300.0,
        400.0,
        800.0,
        PLACEMENT_VIEWPORT_BOTTOM,
        0,
        false,
    );
    assert!((bx - 0.0).abs() < 0.01);
    assert!((by - 500.0).abs() < 0.01);

    // Centered snackbar shifted up by offset_px = 24; oversized offset clamps to 0.
    let (sx, sy) = place_overlay_box(
        anchor,
        240.0,
        48.0,
        400.0,
        800.0,
        PLACEMENT_VIEWPORT_BOTTOM,
        24,
        false,
    );
    assert!((sx - 80.0).abs() < 0.01);
    assert!((sy - 728.0).abs() < 0.01);

    let (_, cy) = place_overlay_box(
        anchor,
        240.0,
        48.0,
        400.0,
        200.0,
        PLACEMENT_VIEWPORT_BOTTOM,
        500,
        false,
    );
    assert!((cy - 0.0).abs() < 0.01);

    let make_point = |x: f32, y: f32| LayoutBox {
        x,
        y,
        ..LayoutBox::default()
    };

    // ViewportPoint: interior, right-edge flip, bottom-right 2-axis flip, and NaN/oversized clamp.
    let (px, py) = place_overlay_box(
        make_point(100.0, 80.0),
        180.0,
        120.0,
        800.0,
        600.0,
        PLACEMENT_VIEWPORT_POINT,
        2,
        false,
    );
    assert!((px - 102.0).abs() < 0.01 && (py - 82.0).abs() < 0.01);

    let (rx, ry) = place_overlay_box(
        make_point(750.0, 100.0),
        180.0,
        120.0,
        800.0,
        600.0,
        PLACEMENT_VIEWPORT_POINT,
        2,
        false,
    );
    assert!((rx - 568.0).abs() < 0.01 && (ry - 102.0).abs() < 0.01);

    let (brx, bry) = place_overlay_box(
        make_point(760.0, 560.0),
        180.0,
        120.0,
        800.0,
        600.0,
        PLACEMENT_VIEWPORT_POINT,
        2,
        false,
    );
    assert!((brx - 578.0).abs() < 0.01 && (bry - 438.0).abs() < 0.01);

    let (nx, ny) = place_overlay_box(
        make_point(f32::NAN, f32::NAN),
        900.0,
        700.0,
        800.0,
        600.0,
        PLACEMENT_VIEWPORT_POINT,
        2,
        false,
    );
    assert!((nx - 0.0).abs() < 0.01 && (ny - 0.0).abs() < 0.01);
}

#[test]
fn overlay_place_box_flip_keeps_primary_when_opposite_overflows_more() {
    // Tight viewport where bottom overflows by 10px, while flipping above overflows by 60px -> stays bottom (clamped).
    let anchor = LayoutBox {
        x: 10.0,
        y: 30.0,
        width: 20.0,
        height: 20.0,
        ..LayoutBox::default()
    };
    let (_, by) = place_overlay_box(
        anchor,
        20.0,
        80.0,
        200.0,
        120.0,
        PLACEMENT_BOTTOM_START,
        0,
        false,
    );
    assert!(
        (by - 40.0).abs() < 0.01,
        "expected clamped bottom y=40: {by}"
    );

    // Top overflows by 10px above 0, while flipping below overflows by 60px -> stays top (clamped to 0).
    let top_anchor = LayoutBox {
        x: 10.0,
        y: 70.0,
        width: 20.0,
        height: 20.0,
        ..LayoutBox::default()
    };
    let (_, ty) = place_overlay_box(
        top_anchor,
        20.0,
        80.0,
        200.0,
        120.0,
        PLACEMENT_TOP_START,
        0,
        false,
    );
    assert!((ty - 0.0).abs() < 0.01, "expected clamped top y=0: {ty}");

    // Left overflows by 10px, flipping right overflows by 60px -> stays left (clamped to 0).
    let left_anchor = LayoutBox {
        x: 70.0,
        y: 10.0,
        width: 20.0,
        height: 20.0,
        ..LayoutBox::default()
    };
    let (lx, _) = place_overlay_box(
        left_anchor,
        80.0,
        20.0,
        120.0,
        200.0,
        PLACEMENT_LEFT_CENTER,
        0,
        false,
    );
    assert!((lx - 0.0).abs() < 0.01, "expected clamped left x=0: {lx}");

    // Right overflows by 10px, flipping left overflows by 60px -> stays right (clamped to 40).
    let right_anchor = LayoutBox {
        x: 30.0,
        y: 10.0,
        width: 20.0,
        height: 20.0,
        ..LayoutBox::default()
    };
    let (rx, _) = place_overlay_box(
        right_anchor,
        80.0,
        20.0,
        120.0,
        200.0,
        PLACEMENT_RIGHT_CENTER,
        0,
        false,
    );
    assert!(
        (rx - 40.0).abs() < 0.01,
        "expected clamped right x=40: {rx}"
    );

    // ViewportPoint where primary overflows less than flipped on both axes -> stays clamped at max.
    let (vx, vy) = place_overlay_box(
        LayoutBox {
            x: 40.0,
            y: 40.0,
            ..LayoutBox::default()
        },
        90.0,
        90.0,
        120.0,
        120.0,
        PLACEMENT_VIEWPORT_POINT,
        0,
        false,
    );
    assert!((vx - 30.0).abs() < 0.01 && (vy - 30.0).abs() < 0.01);
}
