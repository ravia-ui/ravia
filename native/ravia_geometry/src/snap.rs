//! Global-edge `HiDPI` physical pixel snapping primitives shared by layout, paint, GPU, and
//! software backends.

use crate::LayoutBox;

/// Physical pixel rectangle produced by global-edge `HiDPI` snapping.
#[derive(Copy, Clone, Debug, PartialEq)]
pub struct PhysicalRect {
    /// Physical left edge.
    pub x: f32,
    /// Physical top edge.
    pub y: f32,
    /// Physical width (`right - left`).
    pub width: f32,
    /// Physical height (`bottom - top`).
    pub height: f32,
}

/// Snaps a single logical coordinate to the nearest physical pixel edge (`away-from-zero`).
#[must_use]
pub fn snap_edge(logical_coord: f32, dpi_scale: f32) -> f32 {
    (logical_coord * dpi_scale).round()
}

/// Converts a logical [`LayoutBox`] into physical pixels using global-edge snapping so adjacent
/// Flexbox siblings share exact physical borders with zero 1px seams across fractional DPI scales.
#[must_use]
pub fn snap_rect(
    box_logical: &LayoutBox,
    dpi_scale: f32,
    active_motion_no_snap: bool,
) -> PhysicalRect {
    if active_motion_no_snap {
        return PhysicalRect {
            x: box_logical.x * dpi_scale,
            y: box_logical.y * dpi_scale,
            width: (box_logical.width * dpi_scale).max(0.0),
            height: (box_logical.height * dpi_scale).max(0.0),
        };
    }

    let left = snap_edge(box_logical.x, dpi_scale);
    let top = snap_edge(box_logical.y, dpi_scale);
    let right = snap_edge(box_logical.x + box_logical.width, dpi_scale);
    let bottom = snap_edge(box_logical.y + box_logical.height, dpi_scale);
    PhysicalRect {
        x: left,
        y: top,
        width: (right - left).max(0.0),
        height: (bottom - top).max(0.0),
    }
}

/// Clamps non-zero border thickness to at least 1 physical pixel unless motion snapping is relaxed.
#[must_use]
pub fn snap_hairline(logical_border: f32, dpi_scale: f32, active_motion_no_snap: bool) -> f32 {
    if !logical_border.is_finite() || logical_border <= 0.0 {
        return 0.0;
    }
    if active_motion_no_snap {
        return logical_border * dpi_scale;
    }
    snap_edge(logical_border, dpi_scale).max(1.0)
}
