//! Deterministic same-frame anchor placement, auto-flip, and viewport clamping for
//! [`crate::abi::STYLE_FLAG_OVERLAY_PORTAL`] subtrees (`<Popover>` / `<Tooltip>`).

use crate::abi::LayoutBox;

/// `OverlayPlacement::None` (defaults to `BottomStart`).
pub const PLACEMENT_NONE: u8 = 0;
/// `OverlayPlacement::BottomStart`.
pub const PLACEMENT_BOTTOM_START: u8 = 1;
/// `OverlayPlacement::BottomCenter`.
pub const PLACEMENT_BOTTOM_CENTER: u8 = 2;
/// `OverlayPlacement::BottomEnd`.
pub const PLACEMENT_BOTTOM_END: u8 = 3;
/// `OverlayPlacement::TopStart`.
pub const PLACEMENT_TOP_START: u8 = 4;
/// `OverlayPlacement::TopCenter`.
pub const PLACEMENT_TOP_CENTER: u8 = 5;
/// `OverlayPlacement::TopEnd`.
pub const PLACEMENT_TOP_END: u8 = 6;
/// `OverlayPlacement::LeftCenter`.
pub const PLACEMENT_LEFT_CENTER: u8 = 7;
/// `OverlayPlacement::RightCenter`.
pub const PLACEMENT_RIGHT_CENTER: u8 = 8;
/// `OverlayPlacement::ViewportCenter`.
pub const PLACEMENT_VIEWPORT_CENTER: u8 = 9;
/// `OverlayPlacement::ViewportBottom`.
pub const PLACEMENT_VIEWPORT_BOTTOM: u8 = 10;
/// `OverlayPlacement::ViewportPoint` (anchored to viewport point `(style.inset.left, style.inset.top)` with 2-axis cursor flip).
pub const PLACEMENT_VIEWPORT_POINT: u8 = 11;

#[inline]
fn finite_non_neg(v: f32) -> f32 {
    if v.is_finite() && v > 0.0 {
        v
    } else {
        0.0
    }
}

fn place_viewport_point(
    anchor_x: f32,
    anchor_y: f32,
    ow: f32,
    oh: f32,
    vp_w: f32,
    vp_h: f32,
    offset: f32,
) -> (f32, f32) {
    let px = if anchor_x.is_finite() {
        anchor_x.clamp(0.0, vp_w)
    } else {
        0.0
    };
    let py = if anchor_y.is_finite() {
        anchor_y.clamp(0.0, vp_h)
    } else {
        0.0
    };
    let mut x = px + offset;
    if x + ow > vp_w {
        let flipped_x = px - ow - offset;
        if flipped_x >= 0.0 || flipped_x.abs() < (x + ow - vp_w) {
            x = flipped_x;
        }
    }
    let mut y = py + offset;
    if y + oh > vp_h {
        let flipped_y = py - oh - offset;
        if flipped_y >= 0.0 || flipped_y.abs() < (y + oh - vp_h) {
            y = flipped_y;
        }
    }
    let max_x = (vp_w - ow).max(0.0);
    let max_y = (vp_h - oh).max(0.0);
    (x.clamp(0.0, max_x), y.clamp(0.0, max_y))
}

/// Computes the top-left logical `(x, y)` viewport origin for an anchored overlay.
///
/// Applies RTL logical Start/End mirroring (`BottomStart ↔ BottomEnd`, `TopStart ↔ TopEnd`,
/// keeping physical `LeftCenter`/`RightCenter` unchanged), primary-axis auto-flip when overflowing
/// `(viewport_w, viewport_h)`, and clamps the final rectangle inside viewport bounds.
#[allow(clippy::too_many_arguments)]
#[must_use]
pub fn place_overlay_box(
    anchor: LayoutBox,
    overlay_w: f32,
    overlay_h: f32,
    viewport_w: f32,
    viewport_h: f32,
    placement: u8,
    offset_px: i16,
    is_rtl: bool,
) -> (f32, f32) {
    let vp_w = finite_non_neg(viewport_w);
    let vp_h = finite_non_neg(viewport_h);
    let ow = finite_non_neg(overlay_w);
    let oh = finite_non_neg(overlay_h);
    let offset = f32::from(offset_px.clamp(-4096, 4096));

    let base_placement = if placement == PLACEMENT_NONE {
        PLACEMENT_BOTTOM_START
    } else {
        placement
    };
    let effective_placement = if is_rtl {
        match base_placement {
            PLACEMENT_BOTTOM_START => PLACEMENT_BOTTOM_END,
            PLACEMENT_BOTTOM_END => PLACEMENT_BOTTOM_START,
            PLACEMENT_TOP_START => PLACEMENT_TOP_END,
            PLACEMENT_TOP_END => PLACEMENT_TOP_START,
            other => other,
        }
    } else {
        base_placement
    };

    if effective_placement == PLACEMENT_VIEWPORT_CENTER {
        let cx = ((vp_w - ow) * 0.5).max(0.0);
        let cy = ((vp_h - oh) * 0.5).max(0.0);
        return (cx, cy);
    }

    if effective_placement == PLACEMENT_VIEWPORT_BOTTOM {
        let cx = ((vp_w - ow) * 0.5).max(0.0);
        let max_y = (vp_h - oh).max(0.0);
        let cy = (vp_h - oh - offset).clamp(0.0, max_y);
        return (cx, cy);
    }

    if effective_placement == PLACEMENT_VIEWPORT_POINT {
        return place_viewport_point(anchor.x, anchor.y, ow, oh, vp_w, vp_h, offset);
    }

    let anchor_x = if anchor.x.is_finite() { anchor.x } else { 0.0 };
    let anchor_y = if anchor.y.is_finite() { anchor.y } else { 0.0 };
    let anchor_w = finite_non_neg(anchor.width);
    let anchor_h = finite_non_neg(anchor.height);

    let (mut x, mut y) = match effective_placement {
        PLACEMENT_BOTTOM_CENTER => (
            (anchor_w - ow).mul_add(0.5, anchor_x),
            anchor_y + anchor_h + offset,
        ),
        PLACEMENT_BOTTOM_END => (anchor_x + anchor_w - ow, anchor_y + anchor_h + offset),
        PLACEMENT_TOP_START => (anchor_x, anchor_y - oh - offset),
        PLACEMENT_TOP_CENTER => (
            (anchor_w - ow).mul_add(0.5, anchor_x),
            anchor_y - oh - offset,
        ),
        PLACEMENT_TOP_END => (anchor_x + anchor_w - ow, anchor_y - oh - offset),
        PLACEMENT_LEFT_CENTER => (
            anchor_x - ow - offset,
            (anchor_h - oh).mul_add(0.5, anchor_y),
        ),
        PLACEMENT_RIGHT_CENTER => (
            anchor_x + anchor_w + offset,
            (anchor_h - oh).mul_add(0.5, anchor_y),
        ),
        _ => (anchor_x, anchor_y + anchor_h + offset),
    };

    // Primary-axis flip when overflowing viewport edge while opposite side has more room.
    match effective_placement {
        PLACEMENT_BOTTOM_START | PLACEMENT_BOTTOM_CENTER | PLACEMENT_BOTTOM_END
            if y + oh > vp_h =>
        {
            let flipped_y = anchor_y - oh - offset;
            if flipped_y >= 0.0 || flipped_y.abs() < (y + oh - vp_h) {
                y = flipped_y;
            }
        }
        PLACEMENT_TOP_START | PLACEMENT_TOP_CENTER | PLACEMENT_TOP_END if y < 0.0 => {
            let flipped_y = anchor_y + anchor_h + offset;
            if flipped_y + oh <= vp_h || (flipped_y + oh - vp_h) < (-y) {
                y = flipped_y;
            }
        }
        PLACEMENT_LEFT_CENTER if x < 0.0 => {
            let flipped_x = anchor_x + anchor_w + offset;
            if flipped_x + ow <= vp_w || (flipped_x + ow - vp_w) < (-x) {
                x = flipped_x;
            }
        }
        PLACEMENT_RIGHT_CENTER if x + ow > vp_w => {
            let flipped_x = anchor_x - ow - offset;
            if flipped_x >= 0.0 || flipped_x.abs() < (x + ow - vp_w) {
                x = flipped_x;
            }
        }
        _ => {}
    }

    let max_x = (vp_w - ow).max(0.0);
    let max_y = (vp_h - oh).max(0.0);
    (x.clamp(0.0, max_x), y.clamp(0.0, max_y))
}
