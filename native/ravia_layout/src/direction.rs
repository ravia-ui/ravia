//! Top-down `TextDirection` propagation, RTL Flexbox/CSS Grid style translation, per-side border
//! decoding into `taffy`, and inline RTL `Display::Grid` child reflection.

use ravia_frame::abi::{
    Dimension, DimensionUnit, Edges, Style, ValidatedFramePacket, NONE_INDEX,
    STYLE_FLAG_DISPLAY_NONE, STYLE_FLAG_OVERLAY_PORTAL,
};
use ravia_frame::abi_m4b::GRID_COL_SPAN_FULL;
use ravia_frame::abi_m5a::NodeExt;
use ravia_frame::abi_m7a::{NodeLayoutExt, TEXT_DIRECTION_LTR, TEXT_DIRECTION_RTL};
use taffy::prelude::{
    auto, fr, length, line, minmax, repeat, span, AlignItems, Dimension as TaffyDimension, Display,
    FlexDirection, FlexWrap, GridAutoFlow, GridPlacement, GridTrackRepetition, JustifyContent,
    LengthPercentage, LengthPercentageAuto, Line, Position, Rect, Size, Style as TaffyStyle,
    TrackSizingFunction,
};
use taffy::{Overflow, Point};

/// Resolves a node's effective container RTL boolean from its optional [`NodeLayoutExt`].
///
/// Explicit `Ltr` forces `false`, explicit `Rtl` forces `true`, while `Inherit` and `Auto`
/// preserve `parent_rtl` for container layout.
#[inline]
#[must_use]
pub const fn resolve_node_rtl(layout_ext: Option<&NodeLayoutExt>, parent_rtl: bool) -> bool {
    match layout_ext {
        Some(ext) => match ext.text_direction() {
            TEXT_DIRECTION_LTR => false,
            TEXT_DIRECTION_RTL => true,
            _ => parent_rtl,
        },
        None => parent_rtl,
    }
}

/// Propagates effective RTL state top-down from `packet.root_node_index` into `out_effective_rtl`
/// and marks direct children of RTL `Display::Grid` containers in `out_parent_is_rtl_grid`.
///
/// Reuses caller-owned scratch buffers (`0` steady-state heap allocations) and initializes all
/// slots to `packet.is_default_rtl()` / `false` before DFS so hidden or unreachable nodes stay safe.
pub fn compute_node_effective_rtl(
    packet: &ValidatedFramePacket<'_>,
    out_effective_rtl: &mut Vec<bool>,
    out_parent_is_rtl_grid: &mut Vec<bool>,
    dfs_stack: &mut Vec<(u32, bool)>,
) {
    let default_rtl = packet.is_default_rtl();
    out_effective_rtl.clear();
    out_effective_rtl.resize(packet.nodes.len(), default_rtl);
    out_parent_is_rtl_grid.clear();
    out_parent_is_rtl_grid.resize(packet.nodes.len(), false);
    dfs_stack.clear();

    if packet.nodes.is_empty()
        || packet.root_node_index == NONE_INDEX
        || (!default_rtl && packet.node_layout_exts.is_empty())
    {
        return;
    }

    dfs_stack.push((packet.root_node_index, default_rtl));
    while let Some((node_idx, parent_rtl)) = dfs_stack.pop() {
        let idx = node_idx as usize;
        if idx >= packet.nodes.len() {
            continue;
        }
        let eff_rtl = resolve_node_rtl(packet.node_layout_ext(idx), parent_rtl);
        out_effective_rtl[idx] = eff_rtl;

        let node = &packet.nodes[idx];
        let is_rtl_grid = eff_rtl && node.style.is_grid();
        let mut child = node.first_child_index;
        while child != NONE_INDEX {
            let c_idx = child as usize;
            if c_idx >= packet.nodes.len() {
                break;
            }
            out_parent_is_rtl_grid[c_idx] = is_rtl_grid;
            dfs_stack.push((child, eff_rtl));
            child = packet.nodes[c_idx].next_sibling_index;
        }
    }
}

/// Decodes effective `[top, right, bottom, left]` logical border widths into `taffy::Rect`.
#[must_use]
pub fn resolve_taffy_border(
    style: &Style,
    layout_ext: Option<&NodeLayoutExt>,
) -> Rect<LengthPercentage> {
    let widths = layout_ext.map_or_else(
        || NodeLayoutExt::default().resolved_border_widths(style.border_width),
        |le| le.resolved_border_widths(style.border_width),
    );
    Rect {
        top: LengthPercentage::Length(widths[0]),
        right: LengthPercentage::Length(widths[1]),
        bottom: LengthPercentage::Length(widths[2]),
        left: LengthPercentage::Length(widths[3]),
    }
}

/// Reflects an in-flow direct child's local X coordinate inside an RTL `Display::Grid` container's
/// inner padding box `[border_left + pad_left, width - border_right - pad_right]`.
#[must_use]
pub fn reflect_rtl_grid_child_x(
    container_style: &Style,
    container_layout_ext: Option<&NodeLayoutExt>,
    container_width: f32,
    child_local_x: f32,
    child_width: f32,
) -> f32 {
    let borders = container_layout_ext.map_or_else(
        || NodeLayoutExt::default().resolved_border_widths(container_style.border_width),
        |le| le.resolved_border_widths(container_style.border_width),
    );
    let pad_l = clamp_non_neg(container_style.padding.left);
    let pad_r = clamp_non_neg(container_style.padding.right);
    let inner_left = borders[3] + pad_l;
    let inner_right = (container_width - borders[1] - pad_r).max(inner_left);
    let rel_x = child_local_x - inner_left;
    inner_right - rel_x - child_width
}

/// Translates a Ravia [`Style`] + optional [`NodeExt`] / [`NodeLayoutExt`] into a [`TaffyStyle`].
///
/// Applies locked Option 3A RTL Flexbox mirroring, per-side border insets, and RTL `Display::Grid`
/// child horizontal margin pre-swapping.
#[allow(clippy::too_many_lines)]
#[must_use]
pub fn to_taffy_style(
    s: &Style,
    ext: Option<&NodeExt>,
    layout_ext: Option<&NodeLayoutExt>,
    effective_rtl: bool,
    parent_is_rtl_grid: bool,
) -> TaffyStyle {
    let mut flex_direction = match s.direction {
        1 => FlexDirection::Column,
        2 => FlexDirection::RowReverse,
        3 => FlexDirection::ColumnReverse,
        _ => FlexDirection::Row,
    };

    let justify_content = match s.justify_content {
        1 => Some(JustifyContent::FlexEnd),
        2 => Some(JustifyContent::Center),
        3 => Some(JustifyContent::SpaceBetween),
        4 => Some(JustifyContent::SpaceAround),
        5 => Some(JustifyContent::SpaceEvenly),
        _ => Some(JustifyContent::FlexStart),
    };

    let mut align_items = match s.align_items {
        1 => Some(AlignItems::FlexStart),
        2 => Some(AlignItems::FlexEnd),
        3 => Some(AlignItems::Center),
        _ => Some(AlignItems::Stretch),
    };

    let mut flex_wrap = match s.flex_wrap {
        1 => FlexWrap::Wrap,
        2 => FlexWrap::WrapReverse,
        _ => FlexWrap::NoWrap,
    };

    let position = match s.position {
        1 => Position::Absolute,
        _ => Position::Relative,
    };

    let overflow_x = to_taffy_overflow(s.effective_overflow_x());
    let overflow_y = to_taffy_overflow(s.effective_overflow_y());

    let (display, grid_template_columns, grid_column, grid_row, flex_basis) =
        build_grid_style_fields(s);

    // Locked D5 (Option 3A): RTL Flexbox mirroring ONLY on `Display::Flex` (never flip vertical
    // `AlignItems` on `Display::Grid`, and never double-flip wrapped columns).
    if effective_rtl && display == Display::Flex {
        match flex_direction {
            FlexDirection::Row => flex_direction = FlexDirection::RowReverse,
            FlexDirection::RowReverse => flex_direction = FlexDirection::Row,
            FlexDirection::Column | FlexDirection::ColumnReverse => match flex_wrap {
                FlexWrap::NoWrap => {
                    align_items = match align_items {
                        Some(AlignItems::FlexStart) => Some(AlignItems::FlexEnd),
                        Some(AlignItems::FlexEnd) => Some(AlignItems::FlexStart),
                        other => other,
                    };
                }
                FlexWrap::Wrap => flex_wrap = FlexWrap::WrapReverse,
                FlexWrap::WrapReverse => flex_wrap = FlexWrap::Wrap,
            },
        }
    }

    let mut margin = to_taffy_edges_lpa(s.margin);
    // Locked D5: pre-swap horizontal margins on in-flow direct children of an RTL `Display::Grid`
    // container so inline X reflection places `Style.margin.left` on physical left and `right` on right.
    if parent_is_rtl_grid
        && position != Position::Absolute
        && (s.flags & STYLE_FLAG_OVERLAY_PORTAL) == 0
    {
        std::mem::swap(&mut margin.left, &mut margin.right);
    }

    TaffyStyle {
        display,
        overflow: Point {
            x: overflow_x,
            y: overflow_y,
        },
        position,
        inset: to_taffy_edges_lpa(s.inset),
        size: Size {
            width: to_taffy_dimension(s.width),
            height: to_taffy_dimension(s.height),
        },
        min_size: Size {
            width: to_taffy_dimension(s.min_width),
            height: to_taffy_dimension(s.min_height),
        },
        max_size: Size {
            width: to_taffy_dimension(s.max_width),
            height: to_taffy_dimension(s.max_height),
        },
        aspect_ratio: ext
            .and_then(|e| e.custom_aspect_ratio())
            .or_else(|| s.aspect_ratio()),
        padding: to_taffy_edges_lp(s.padding),
        margin,
        border: resolve_taffy_border(s, layout_ext),
        flex_direction,
        flex_wrap,
        flex_grow: if s.flex_grow.is_finite() && s.flex_grow > 0.0 {
            s.flex_grow
        } else {
            0.0
        },
        flex_shrink: if s.flex_shrink.is_finite() && s.flex_shrink >= 0.0 {
            s.flex_shrink
        } else {
            1.0
        },
        flex_basis,
        grid_template_columns,
        grid_auto_flow: GridAutoFlow::Row,
        grid_column,
        grid_row,
        justify_content,
        align_items,
        gap: Size {
            width: LengthPercentage::Length(clamp_non_neg(s.gap_column)),
            height: LengthPercentage::Length(clamp_non_neg(s.gap_row)),
        },
        ..TaffyStyle::DEFAULT
    }
}

/// Translates an `OverlayPortal` root's style into a viewport-clamped [`TaffyStyle`].
#[must_use]
pub fn to_taffy_overlay_style(
    s: &Style,
    ext: Option<&NodeExt>,
    layout_ext: Option<&NodeLayoutExt>,
    effective_rtl: bool,
    viewport_w: f32,
    viewport_h: f32,
) -> TaffyStyle {
    let mut style = to_taffy_style(s, ext, layout_ext, effective_rtl, false);
    // Overlay roots are positioned explicitly by `place_overlay_box`; keep them relative at (0,0)
    // and cap `max_size` to the viewport so long tooltips wrap cleanly inside viewport bounds.
    style.position = Position::Relative;
    style.inset = Rect::auto();
    style.max_size = Size {
        width: clamp_overlay_max_dim(s.max_width, viewport_w),
        height: clamp_overlay_max_dim(s.max_height, viewport_h),
    };
    style
}

const fn clamp_non_neg(v: f32) -> f32 {
    if v.is_finite() && v > 0.0 {
        v
    } else {
        0.0
    }
}

fn to_taffy_dimension(dim: Dimension) -> TaffyDimension {
    if !dim.value.is_finite() || dim.value < 0.0 {
        return TaffyDimension::Auto;
    }
    match dim.unit {
        x if x == DimensionUnit::Pixels as u32 => TaffyDimension::Length(dim.value),
        x if x == DimensionUnit::Percent as u32 => TaffyDimension::Percent(dim.value / 100.0),
        _ => TaffyDimension::Auto,
    }
}

const fn to_taffy_edges_lp(edges: Edges) -> Rect<LengthPercentage> {
    Rect {
        top: LengthPercentage::Length(clamp_non_neg(edges.top)),
        right: LengthPercentage::Length(clamp_non_neg(edges.right)),
        bottom: LengthPercentage::Length(clamp_non_neg(edges.bottom)),
        left: LengthPercentage::Length(clamp_non_neg(edges.left)),
    }
}

fn to_taffy_edges_lpa(edges: Edges) -> Rect<LengthPercentageAuto> {
    let conv = |v: f32| {
        if v.is_finite() {
            LengthPercentageAuto::Length(v)
        } else {
            LengthPercentageAuto::Auto
        }
    };
    Rect {
        top: conv(edges.top),
        right: conv(edges.right),
        bottom: conv(edges.bottom),
        left: conv(edges.left),
    }
}

const fn to_taffy_overflow(mode: u8) -> Overflow {
    match mode {
        1 => Overflow::Hidden,
        2 => Overflow::Scroll,
        _ => Overflow::Visible,
    }
}

fn build_grid_style_fields(
    s: &Style,
) -> (
    Display,
    Vec<TrackSizingFunction>,
    Line<GridPlacement>,
    Line<GridPlacement>,
    TaffyDimension,
) {
    let is_grid = s.is_grid();
    let display = if (s.flags & STYLE_FLAG_DISPLAY_NONE) != 0 {
        Display::None
    } else if is_grid {
        Display::Grid
    } else {
        Display::Flex
    };

    let grid_template_columns: Vec<TrackSizingFunction> = if is_grid {
        if s.is_grid_auto_fit() {
            let min_px = f32::from(s.grid_auto_fit_min_px());
            vec![repeat(
                GridTrackRepetition::AutoFit,
                vec![minmax(length(min_px), fr(1.0))],
            )]
        } else {
            let cols = s.grid_columns();
            vec![repeat(
                GridTrackRepetition::Count(cols),
                vec![minmax(length(0.0), fr(1.0))],
            )]
        }
    } else {
        Vec::new()
    };

    let (grid_column, grid_row, flex_basis) = if s.has_grid_item_span() {
        let col_span = s.grid_col_span();
        let row_span = s.grid_row_span();
        let col_line: Line<GridPlacement> = if col_span == GRID_COL_SPAN_FULL {
            Line {
                start: line(1),
                end: line(-1),
            }
        } else if col_span > 0 {
            Line {
                start: auto(),
                end: span(u16::from(col_span.min(24))),
            }
        } else {
            Line::auto()
        };
        let row_line: Line<GridPlacement> = if row_span > 0 {
            Line {
                start: auto(),
                end: span(u16::from(row_span.min(24))),
            }
        } else {
            Line::auto()
        };
        (col_line, row_line, TaffyDimension::Auto)
    } else {
        (Line::auto(), Line::auto(), to_taffy_dimension(s.flex_basis))
    };

    (
        display,
        grid_template_columns,
        grid_column,
        grid_row,
        flex_basis,
    )
}

fn clamp_overlay_max_dim(dim: Dimension, viewport_limit: f32) -> TaffyDimension {
    let vp = clamp_non_neg(viewport_limit);
    if !dim.value.is_finite() || dim.value < 0.0 {
        return TaffyDimension::Length(vp);
    }
    match dim.unit {
        x if x == DimensionUnit::Pixels as u32 => TaffyDimension::Length(dim.value.min(vp)),
        x if x == DimensionUnit::Percent as u32 => {
            TaffyDimension::Length((vp * (dim.value / 100.0)).min(vp))
        }
        _ => TaffyDimension::Length(vp),
    }
}
