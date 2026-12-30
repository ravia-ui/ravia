use crate::snap::{snap_edge, snap_hairline, snap_rect, PhysicalRect};
use crate::LayoutBox;

#[test]
fn snap_edge_rounds_to_nearest_physical_pixel() {
    assert!((snap_edge(0.0, 1.5) - 0.0).abs() < f32::EPSILON);
    assert!((snap_edge(1.0, 1.5) - 2.0).abs() < f32::EPSILON);
    assert!((snap_edge(10.2, 1.25) - 13.0).abs() < f32::EPSILON);
    assert!((snap_edge(-1.0, 1.5) - -2.0).abs() < f32::EPSILON);
}

#[test]
fn snap_rect_eliminates_seams_across_fractional_dpi_scales() {
    for scale in [1.0_f32, 1.25, 1.5, 1.75, 2.0, 2.625] {
        let left = LayoutBox {
            x: 10.33,
            y: 4.2,
            width: 33.33,
            height: 20.4,
            content_width: 33.33,
            content_height: 20.4,
        };
        let right = LayoutBox {
            x: left.x + left.width,
            y: left.y,
            width: 41.7,
            height: left.height,
            content_width: 41.7,
            content_height: left.height,
        };
        let pl = snap_rect(&left, scale, false);
        let pr = snap_rect(&right, scale, false);
        assert!(
            ((pl.x + pl.width) - pr.x).abs() < f32::EPSILON,
            "1px seam at scale={scale}: left_end={} right_start={}",
            pl.x + pl.width,
            pr.x
        );
        assert!((pl.y - pr.y).abs() < f32::EPSILON);
        assert!((pl.height - pr.height).abs() < f32::EPSILON);
    }
}

#[test]
fn snap_rect_preserves_subpixel_coords_when_motion_snapping_disabled_and_clamps_negative_size() {
    let b = LayoutBox {
        x: 10.5,
        y: 3.25,
        width: 20.5,
        height: 12.25,
        content_width: 0.0,
        content_height: 0.0,
    };
    let relaxed = snap_rect(&b, 1.5, true);
    assert_eq!(
        relaxed,
        PhysicalRect {
            x: 15.75,
            y: 4.875,
            width: 30.75,
            height: 18.375,
        }
    );

    let neg = LayoutBox {
        x: 5.0,
        y: 5.0,
        width: -4.0,
        height: -2.0,
        content_width: 0.0,
        content_height: 0.0,
    };
    assert!((snap_rect(&neg, 2.0, false).width).abs() < f32::EPSILON);
    assert!((snap_rect(&neg, 2.0, false).height).abs() < f32::EPSILON);
    assert!((snap_rect(&neg, 2.0, true).width).abs() < f32::EPSILON);
    assert!((snap_rect(&neg, 2.0, true).height).abs() < f32::EPSILON);
}

#[test]
fn snap_hairline_handles_non_positive_non_finite_subpixel_and_motion_cases() {
    assert!((snap_hairline(0.0, 2.0, false)).abs() < f32::EPSILON);
    assert!((snap_hairline(-1.0, 2.0, false)).abs() < f32::EPSILON);
    assert!((snap_hairline(f32::NAN, 2.0, false)).abs() < f32::EPSILON);
    assert!((snap_hairline(f32::INFINITY, 2.0, false)).abs() < f32::EPSILON);
    assert!((snap_hairline(f32::NEG_INFINITY, 2.0, false)).abs() < f32::EPSILON);

    // Non-zero sub-pixel borders clamp up to at least 1 physical pixel when snapped.
    assert!((snap_hairline(0.25, 1.25, false) - 1.0).abs() < f32::EPSILON);
    assert!((snap_hairline(1.0, 1.5, false) - 2.0).abs() < f32::EPSILON);
    // Motion relaxation preserves fractional scale directly.
    assert!((snap_hairline(1.0, 1.5, true) - 1.5).abs() < f32::EPSILON);
    assert!((snap_hairline(0.25, 1.0, true) - 0.25).abs() < f32::EPSILON);
}
