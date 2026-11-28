//! Flat-array `taffy` Flexbox solver, global-edge `HiDPI` snapping, and `LayoutBox` writeback.

use taffy::prelude::{
    AlignItems, AvailableSpace, Dimension as TaffyDimension, Display, FlexDirection, FlexWrap,
    JustifyContent, LengthPercentage, LengthPercentageAuto, NodeId, Position, Rect, Size,
    Style as TaffyStyle, TaffyTree,
};
use taffy::{Overflow, Point};

use crate::abi::{
    Dimension, DimensionUnit, Edges, LayoutBox, RaviaStatus, Style, ValidatedFramePacket,
    NONE_INDEX,
};
use crate::atlas::GlyphAtlas;

/// Per-node text measurement context attached to `taffy` leaf nodes.
#[derive(Copy, Clone, Debug)]
struct NodeTextContext {
    text_offset: u32,
    text_length: u32,
    font_size: f32,
    line_height: f32,
    font_weight: u16,
}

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

/// Persistent native layout & typography context reused across frames with zero steady-state heap allocations.
pub struct RaviaContext {
    taffy: TaffyTree<NodeTextContext>,
    node_ids: Vec<NodeId>,
    child_scratch: Vec<NodeId>,
    atlas: GlyphAtlas,
}

impl RaviaContext {
    /// Creates a new reusable layout and typography context.
    #[must_use]
    pub fn new() -> Self {
        let mut taffy = TaffyTree::with_capacity(256);
        // Disable Taffy's 1.0x logical-point rounding so `snap_rect` performs exact physical-pixel
        // global-edge snapping at arbitrary DPI scales (1.25x, 1.5x, 2.0x) and preserves fractional
        // sub-pixel coordinates when `STYLE_FLAG_ACTIVE_MOTION_NO_SNAP` is set.
        taffy.disable_rounding();
        Self {
            taffy,
            node_ids: Vec::with_capacity(256),
            child_scratch: Vec::with_capacity(64),
            atlas: GlyphAtlas::new(),
        }
    }

    /// Mutable access to the shared glyph atlas and text shaper.
    pub const fn atlas_mut(&mut self) -> &mut GlyphAtlas {
        &mut self.atlas
    }

    /// Immutable access to the shared glyph atlas.
    #[must_use]
    pub const fn atlas(&self) -> &GlyphAtlas {
        &self.atlas
    }

    /// Computes Flexbox layout for `packet` and writes global logical [`LayoutBox`] bounds directly
    /// into `packet.layout_boxes_out`.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidPacket`] if the scene graph cannot be solved by `taffy`.
    pub fn compute_layout(
        &mut self,
        packet: &mut ValidatedFramePacket<'_>,
    ) -> Result<(), RaviaStatus> {
        if packet.nodes.is_empty() || packet.root_node_index == NONE_INDEX {
            return Ok(());
        }

        self.taffy.clear();
        self.node_ids.clear();

        for node in packet.nodes {
            let taffy_style = to_taffy_style(&node.style);
            let id = if node.kind == 1 {
                let ctx = NodeTextContext {
                    text_offset: node.text_utf8_offset,
                    text_length: node.text_utf8_length,
                    font_size: node.style.font_size,
                    line_height: node.style.line_height,
                    font_weight: node.style.font_weight,
                };
                self.taffy
                    .new_leaf_with_context(taffy_style, ctx)
                    .map_err(|_| RaviaStatus::InvalidPacket)?
            } else {
                self.taffy
                    .new_leaf(taffy_style)
                    .map_err(|_| RaviaStatus::InvalidPacket)?
            };
            self.node_ids.push(id);
        }

        for (idx, node) in packet.nodes.iter().enumerate() {
            if node.first_child_index == NONE_INDEX {
                continue;
            }
            self.child_scratch.clear();
            let mut child = node.first_child_index;
            while child != NONE_INDEX {
                self.child_scratch.push(self.node_ids[child as usize]);
                child = packet.nodes[child as usize].next_sibling_index;
            }
            self.taffy
                .set_children(self.node_ids[idx], &self.child_scratch)
                .map_err(|_| RaviaStatus::InvalidPacket)?;
        }

        let root_id = self.node_ids[packet.root_node_index as usize];
        let available = Size {
            width: AvailableSpace::Definite(packet.logical_width),
            height: AvailableSpace::Definite(packet.logical_height),
        };

        let utf8_bytes = packet.utf8_bytes;
        let atlas = &mut self.atlas;

        self.taffy
            .compute_layout_with_measure(
                root_id,
                available,
                |known_dims, avail_space, _node_id, node_context, _style| {
                    let Some(ctx) = node_context else {
                        return Size::ZERO;
                    };
                    let start = ctx.text_offset as usize;
                    let end = start + ctx.text_length as usize;
                    let text = utf8_bytes
                        .get(start..end)
                        .and_then(|s| std::str::from_utf8(s).ok())
                        .unwrap_or("");

                    let constraint_w = known_dims.width.or(match avail_space.width {
                        AvailableSpace::Definite(w) => Some(w),
                        AvailableSpace::MinContent => Some(0.0),
                        AvailableSpace::MaxContent => None,
                    });

                    let (w, h) = atlas.measure_text(
                        text,
                        ctx.font_size,
                        ctx.line_height,
                        ctx.font_weight,
                        constraint_w,
                    );
                    Size {
                        width: known_dims.width.unwrap_or(w),
                        height: known_dims.height.unwrap_or(h),
                    }
                },
            )
            .map_err(|_| RaviaStatus::InvalidPacket)?;

        // Write global logical coordinates back to `FrameArena` in a single pre-order pass.
        packet.layout_boxes_out.fill(LayoutBox::default());
        self.write_global_boxes(
            packet.nodes,
            packet.layout_boxes_out,
            packet.root_node_index,
            0.0,
            0.0,
        )?;
        Ok(())
    }

    fn write_global_boxes(
        &self,
        nodes: &[crate::abi::ElementNode],
        out_boxes: &mut [LayoutBox],
        node_index: u32,
        parent_x: f32,
        parent_y: f32,
    ) -> Result<(), RaviaStatus> {
        let idx = node_index as usize;
        let layout = self
            .taffy
            .layout(self.node_ids[idx])
            .map_err(|_| RaviaStatus::InvalidPacket)?;
        let global_x = parent_x + layout.location.x;
        let global_y = parent_y + layout.location.y;

        out_boxes[idx] = LayoutBox {
            x: global_x,
            y: global_y,
            width: layout.size.width,
            height: layout.size.height,
            content_width: layout.content_size.width,
            content_height: layout.content_size.height,
        };

        let mut child = nodes[idx].first_child_index;
        while child != NONE_INDEX {
            self.write_global_boxes(nodes, out_boxes, child, global_x, global_y)?;
            child = nodes[child as usize].next_sibling_index;
        }
        Ok(())
    }
}

impl Default for RaviaContext {
    fn default() -> Self {
        Self::new()
    }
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
    const fn clamp_non_neg(v: f32) -> f32 {
        if v.is_finite() && v > 0.0 {
            v
        } else {
            0.0
        }
    }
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

fn to_taffy_style(s: &Style) -> TaffyStyle {
    let flex_direction = match s.direction {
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

    let align_items = match s.align_items {
        1 => Some(AlignItems::FlexStart),
        2 => Some(AlignItems::FlexEnd),
        3 => Some(AlignItems::Center),
        _ => Some(AlignItems::Stretch),
    };

    let flex_wrap = match s.flex_wrap {
        1 => FlexWrap::Wrap,
        2 => FlexWrap::WrapReverse,
        _ => FlexWrap::NoWrap,
    };

    let position = match s.position {
        1 => Position::Absolute,
        _ => Position::Relative,
    };

    let overflow_axis = if s.overflow == 1 {
        Overflow::Hidden
    } else {
        Overflow::Visible
    };

    let border_px = if s.border_width.is_finite() && s.border_width > 0.0 {
        s.border_width
    } else {
        0.0
    };

    TaffyStyle {
        display: Display::Flex,
        overflow: Point {
            x: overflow_axis,
            y: overflow_axis,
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
        padding: to_taffy_edges_lp(s.padding),
        margin: to_taffy_edges_lpa(s.margin),
        border: Rect::length(border_px),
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
        flex_basis: to_taffy_dimension(s.flex_basis),
        justify_content,
        align_items,
        gap: Size {
            width: LengthPercentage::Length(if s.gap_column.is_finite() && s.gap_column > 0.0 {
                s.gap_column
            } else {
                0.0
            }),
            height: LengthPercentage::Length(if s.gap_row.is_finite() && s.gap_row > 0.0 {
                s.gap_row
            } else {
                0.0
            }),
        },
        ..TaffyStyle::DEFAULT
    }
}
