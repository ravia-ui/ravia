//! Flat-array `taffy` Flexbox solver, global-edge `HiDPI` snapping, and `LayoutBox` writeback.

use std::sync::atomic::{AtomicU64, Ordering};

use taffy::prelude::{
    auto, fr, length, line, minmax, repeat, span, AlignItems, AvailableSpace,
    Dimension as TaffyDimension, Display, FlexDirection, FlexWrap, GridAutoFlow, GridPlacement,
    GridTrackRepetition, JustifyContent, LengthPercentage, LengthPercentageAuto, Line, NodeId,
    Position, Rect, Size, Style as TaffyStyle, TaffyTree, TrackSizingFunction,
};
use taffy::{Overflow, Point};

use crate::abi::{
    Dimension, DimensionUnit, Edges, LayoutBox, RaviaStatus, Style, ValidatedFramePacket,
    ELEMENT_KIND_IMAGE, ELEMENT_KIND_TEXT, NONE_INDEX, STYLE_FLAG_DISPLAY_NONE,
    STYLE_FLAG_OVERLAY_PORTAL, STYLE_FLAG_TEXT_ELLIPSIS, STYLE_FLAG_TEXT_NO_WRAP,
};
use crate::abi_m4b::GRID_COL_SPAN_FULL;
use crate::abi_m5a::{NodeExt, ELEMENT_KIND_RICH_TEXT, TEXT_OVERFLOW_ELLIPSIS, TEXT_OVERFLOW_FADE};
use crate::atlas::GlyphAtlas;
use crate::atlas_rich::ExtTextRequest;
use crate::image_cache::ImageStagingStore;
use crate::layout_cache::LayoutCache;
use crate::overlay::{place_overlay_box, PLACEMENT_VIEWPORT_POINT};

/// Per-node text measurement context attached to `taffy` leaf nodes.
#[derive(Copy, Clone, Debug)]
struct NodeTextContext {
    node_index: u32,
    text_offset: u32,
    text_length: u32,
    font_size: f32,
    line_height: f32,
    font_weight: u16,
    no_wrap: bool,
    ellipsis: bool,
    is_rich_text: bool,
}

/// Per-node custom measurement context attached to `taffy` leaf nodes (text or intrinsic image).
#[derive(Copy, Clone, Debug)]
enum NodeMeasureContext {
    Text(NodeTextContext),
    Image {
        natural_width_logical: f32,
        natural_height_logical: f32,
    },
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

static NEXT_CONTEXT_ID: AtomicU64 = AtomicU64::new(1);

/// Persistent native layout, typography, and image staging context reused across frames.
pub struct RaviaContext {
    context_id: u64,
    taffy: TaffyTree<NodeMeasureContext>,
    node_ids: Vec<NodeId>,
    child_scratch: Vec<NodeId>,
    overlay_roots: Vec<u32>,
    atlas: GlyphAtlas,
    image_store: ImageStagingStore,
    layout_cache: LayoutCache,
    layout_solve_count: u64,
}

impl RaviaContext {
    /// Creates a new reusable layout, typography, and image staging context.
    #[must_use]
    pub fn new() -> Self {
        let mut taffy = TaffyTree::with_capacity(256);
        // Disable Taffy's 1.0x logical-point rounding so `snap_rect` performs exact physical-pixel
        // global-edge snapping at arbitrary DPI scales (1.25x, 1.5x, 2.0x) and preserves fractional
        // sub-pixel coordinates when `STYLE_FLAG_ACTIVE_MOTION_NO_SNAP` is set.
        taffy.disable_rounding();
        Self {
            context_id: NEXT_CONTEXT_ID.fetch_add(1, Ordering::Relaxed),
            taffy,
            node_ids: Vec::with_capacity(256),
            child_scratch: Vec::with_capacity(64),
            overlay_roots: Vec::with_capacity(16),
            atlas: GlyphAtlas::new(),
            image_store: ImageStagingStore::new(),
            layout_cache: LayoutCache::new(),
            layout_solve_count: 0,
        }
    }

    /// Number of full `taffy` layout solves executed on this context (stays constant on visual-only frames).
    #[must_use]
    pub const fn layout_solve_count(&self) -> u64 {
        self.layout_solve_count
    }

    /// Unique monotonic identifier for this context (used to namespace shared GPU atlas/image caches).
    #[must_use]
    pub const fn id(&self) -> u64 {
        self.context_id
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

    /// Mutable access to the UI-thread image staging and eviction store.
    pub const fn image_store_mut(&mut self) -> &mut ImageStagingStore {
        &mut self.image_store
    }

    /// Immutable access to the UI-thread image staging and eviction store.
    #[must_use]
    pub const fn image_store(&self) -> &ImageStagingStore {
        &self.image_store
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
            self.layout_cache.invalidate();
            return Ok(());
        }

        // Exact zero-`taffy`-relayout fast path: skips TaffyTree rebuild & solve completely when
        // only post-layout visual/transform/opacity/color fields changed.
        if self.layout_cache.try_reuse(packet, &self.image_store) {
            return Ok(());
        }

        // Invalidate before mutating so any mid-solve error never leaves a stale cache active.
        self.layout_cache.invalidate();
        self.taffy.clear();
        self.node_ids.clear();
        self.overlay_roots.clear();

        for (node_idx, node) in packet.nodes.iter().enumerate() {
            let ext = packet.node_ext(node_idx);
            let is_overlay = (node.style.flags & STYLE_FLAG_OVERLAY_PORTAL) != 0;
            let taffy_style = if is_overlay {
                to_taffy_overlay_style(
                    &node.style,
                    ext,
                    packet.logical_width,
                    packet.logical_height,
                )
            } else {
                to_taffy_style(&node.style, ext)
            };
            let id = if node.kind == ELEMENT_KIND_TEXT || node.kind == ELEMENT_KIND_RICH_TEXT {
                let ctx = NodeMeasureContext::Text(NodeTextContext {
                    node_index: node_idx as u32,
                    text_offset: node.text_utf8_offset,
                    text_length: node.text_utf8_length,
                    font_size: node.style.font_size,
                    line_height: node.style.line_height,
                    font_weight: node.style.font_weight,
                    no_wrap: (node.style.flags & STYLE_FLAG_TEXT_NO_WRAP) != 0,
                    ellipsis: (node.style.flags & STYLE_FLAG_TEXT_ELLIPSIS) != 0,
                    is_rich_text: node.kind == ELEMENT_KIND_RICH_TEXT,
                });
                self.taffy
                    .new_leaf_with_context(taffy_style, ctx)
                    .map_err(|_| RaviaStatus::InvalidPacket)?
            } else if node.kind == ELEMENT_KIND_IMAGE {
                if let Some((nat_w, nat_h)) =
                    self.image_store.natural_dimensions(node.image_handle())
                {
                    let ctx = NodeMeasureContext::Image {
                        natural_width_logical: nat_w as f32,
                        natural_height_logical: nat_h as f32,
                    };
                    self.taffy
                        .new_leaf_with_context(taffy_style, ctx)
                        .map_err(|_| RaviaStatus::InvalidPacket)?
                } else {
                    self.taffy
                        .new_leaf(taffy_style)
                        .map_err(|_| RaviaStatus::InvalidPacket)?
                }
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
                let child_node = &packet.nodes[child as usize];
                // Exclude `OverlayPortal` nodes from their parent's Flexbox flow; they are laid out
                // against the viewport in Pass 2 after their anchor's `LayoutBox` is finalized.
                if (child_node.style.flags & STYLE_FLAG_OVERLAY_PORTAL) == 0 {
                    self.child_scratch.push(self.node_ids[child as usize]);
                }
                child = child_node.next_sibling_index;
            }
            if !self.child_scratch.is_empty() {
                self.taffy
                    .set_children(self.node_ids[idx], &self.child_scratch)
                    .map_err(|_| RaviaStatus::InvalidPacket)?;
            }
        }

        let root_id = self.node_ids[packet.root_node_index as usize];
        let available = Size {
            width: AvailableSpace::Definite(packet.logical_width),
            height: AvailableSpace::Definite(packet.logical_height),
        };

        let atlas = &mut self.atlas;

        Self::compute_subtree_layout(&mut self.taffy, atlas, packet, root_id, available)?;

        // Pass 1: Write global logical coordinates (applying scroll translation) and collect
        // `OverlayPortal` roots in exact DFS order.
        packet.layout_boxes_out.fill(LayoutBox::default());
        self.write_global_boxes(
            packet.nodes,
            packet.layout_boxes_out,
            packet.root_node_index,
            0.0,
            0.0,
        )?;

        // Pass 2: Drain collected overlay roots in DFS order (including nested overlays).
        self.layout_and_place_overlays(packet, available)?;
        self.layout_solve_count = self.layout_solve_count.wrapping_add(1);
        self.layout_cache.store(packet, &self.image_store);
        Ok(())
    }

    fn layout_and_place_overlays(
        &mut self,
        packet: &mut ValidatedFramePacket<'_>,
        available: Size<AvailableSpace>,
    ) -> Result<(), RaviaStatus> {
        let mut q = 0_usize;
        while q < self.overlay_roots.len() {
            let overlay_idx = self.overlay_roots[q];
            q += 1;

            let overlay_id = self.node_ids[overlay_idx as usize];
            Self::compute_subtree_layout(
                &mut self.taffy,
                &mut self.atlas,
                packet,
                overlay_id,
                available,
            )?;

            let overlay_layout = self
                .taffy
                .layout(overlay_id)
                .map_err(|_| RaviaStatus::InvalidPacket)?;
            let overlay_node = &packet.nodes[overlay_idx as usize];
            let anchor_box = if overlay_node.style.overlay_placement == PLACEMENT_VIEWPORT_POINT {
                let px = if overlay_node.style.inset.left.is_finite() {
                    overlay_node.style.inset.left
                } else {
                    0.0
                };
                let py = if overlay_node.style.inset.top.is_finite() {
                    overlay_node.style.inset.top
                } else {
                    0.0
                };
                LayoutBox {
                    x: px,
                    y: py,
                    width: 0.0,
                    height: 0.0,
                    content_width: 0.0,
                    content_height: 0.0,
                }
            } else if overlay_node.overlay_anchor_index != NONE_INDEX
                && (overlay_node.overlay_anchor_index as usize) < packet.nodes.len()
            {
                packet.layout_boxes_out[overlay_node.overlay_anchor_index as usize]
            } else {
                LayoutBox {
                    x: 0.0,
                    y: 0.0,
                    width: packet.logical_width,
                    height: packet.logical_height,
                    content_width: packet.logical_width,
                    content_height: packet.logical_height,
                }
            };

            let (ox, oy) = place_overlay_box(
                anchor_box,
                overlay_layout.size.width,
                overlay_layout.size.height,
                packet.logical_width,
                packet.logical_height,
                overlay_node.style.overlay_placement,
                overlay_node.style.overlay_offset_px,
            );

            self.write_global_boxes(
                packet.nodes,
                packet.layout_boxes_out,
                overlay_idx,
                ox - overlay_layout.location.x,
                oy - overlay_layout.location.y,
            )?;
        }
        Ok(())
    }

    /// Invalidates cached layout solutions (called after registering new custom fonts).
    pub const fn invalidate_layout_cache(&mut self) {
        self.layout_cache.invalidate();
    }

    fn compute_subtree_layout(
        taffy: &mut TaffyTree<NodeMeasureContext>,
        atlas: &mut GlyphAtlas,
        packet: &ValidatedFramePacket<'_>,
        root_id: NodeId,
        available: Size<AvailableSpace>,
    ) -> Result<(), RaviaStatus> {
        let utf8_bytes = packet.utf8_bytes;
        taffy
            .compute_layout_with_measure(
                root_id,
                available,
                |known_dims, avail_space, _node_id, node_context, _style| {
                    let Some(measure_ctx) = node_context else {
                        return Size::ZERO;
                    };
                    match *measure_ctx {
                        NodeMeasureContext::Text(ctx) => measure_text_leaf(
                            atlas,
                            packet,
                            utf8_bytes,
                            ctx,
                            known_dims,
                            avail_space,
                        ),
                        NodeMeasureContext::Image {
                            natural_width_logical,
                            natural_height_logical,
                        } => measure_intrinsic_image(
                            natural_width_logical,
                            natural_height_logical,
                            known_dims,
                            avail_space,
                        ),
                    }
                },
            )
            .map_err(|_| RaviaStatus::InvalidPacket)
    }

    fn write_global_boxes(
        &mut self,
        nodes: &[crate::abi::ElementNode],
        out_boxes: &mut [LayoutBox],
        node_index: u32,
        parent_x: f32,
        parent_y: f32,
    ) -> Result<(), RaviaStatus> {
        let idx = node_index as usize;
        let node = &nodes[idx];
        if (node.style.flags & STYLE_FLAG_DISPLAY_NONE) != 0 {
            return Ok(());
        }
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

        let scroll_x = if node.scroll_offset_x.is_finite() {
            node.scroll_offset_x
        } else {
            0.0
        };
        let scroll_y = if node.scroll_offset_y.is_finite() {
            node.scroll_offset_y
        } else {
            0.0
        };
        let child_origin_x = global_x - scroll_x;
        let child_origin_y = global_y - scroll_y;

        let mut child = node.first_child_index;
        while child != NONE_INDEX {
            let child_node = &nodes[child as usize];
            if (child_node.style.flags & STYLE_FLAG_DISPLAY_NONE) != 0 {
                // Skip hidden subtrees and any overlays nested inside them.
            } else if (child_node.style.flags & STYLE_FLAG_OVERLAY_PORTAL) != 0 {
                self.overlay_roots.push(child);
            } else {
                self.write_global_boxes(nodes, out_boxes, child, child_origin_x, child_origin_y)?;
            }
            child = child_node.next_sibling_index;
        }
        Ok(())
    }
}

impl Default for RaviaContext {
    fn default() -> Self {
        Self::new()
    }
}

fn measure_text_leaf(
    atlas: &mut GlyphAtlas,
    packet: &ValidatedFramePacket<'_>,
    utf8_bytes: &[u8],
    ctx: NodeTextContext,
    known_dims: Size<Option<f32>>,
    avail_space: Size<AvailableSpace>,
) -> Size<f32> {
    let start = ctx.text_offset as usize;
    let end = start + ctx.text_length as usize;
    let text = utf8_bytes
        .get(start..end)
        .and_then(|s| std::str::from_utf8(s).ok())
        .unwrap_or("");

    let is_min_content = !ctx.no_wrap
        && known_dims.width.is_none()
        && matches!(avail_space.width, AvailableSpace::MinContent);
    let constraint_w = if ctx.no_wrap || is_min_content {
        None
    } else {
        known_dims.width.or(match avail_space.width {
            AvailableSpace::Definite(w) => Some(w),
            AvailableSpace::MinContent | AvailableSpace::MaxContent => None,
        })
    };

    let ext = packet.node_ext(ctx.node_index as usize);
    let spans = if ctx.is_rich_text {
        ext.map_or(&[][..], |e| packet.rich_spans_for(e))
    } else {
        &[]
    };
    let clamp_overflow = ctx.ellipsis
        || ext.is_some_and(|e| {
            let ov = e.text_overflow();
            ov == TEXT_OVERFLOW_ELLIPSIS || ov == TEXT_OVERFLOW_FADE
        });

    let (w, h) = if ctx.is_rich_text
        || GlyphAtlas::needs_ext_pipeline(ext, spans, packet.os_text_scale, ctx.font_weight)
    {
        let req = ExtTextRequest {
            font_size: ctx.font_size,
            line_height: ctx.line_height,
            font_weight: ctx.font_weight,
            text_color: packet.nodes[ctx.node_index as usize].style.text_color,
            no_wrap: ctx.no_wrap,
            ellipsis: ctx.ellipsis,
            ext,
            spans,
            max_width_logical: constraint_w,
            dpi_scale: packet.dpi_scale,
            os_text_scale: packet.os_text_scale,
        };
        if is_min_content {
            atlas.measure_text_ext_min_content(text, req)
        } else {
            atlas.measure_text_ext(text, req)
        }
    } else if is_min_content {
        atlas.measure_text_min_content(text, ctx.font_size, ctx.line_height, ctx.font_weight)
    } else {
        atlas.measure_text(
            text,
            ctx.font_size,
            ctx.line_height,
            ctx.font_weight,
            constraint_w,
        )
    };
    let resolved_w = known_dims.width.unwrap_or_else(|| {
        if clamp_overflow && ctx.no_wrap {
            match avail_space.width {
                AvailableSpace::Definite(avail_w) => w.min(avail_w.max(0.0)),
                AvailableSpace::MinContent => 0.0,
                AvailableSpace::MaxContent => w,
            }
        } else {
            w
        }
    });
    Size {
        width: resolved_w,
        height: known_dims.height.unwrap_or(h),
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

fn to_taffy_style(s: &Style, ext: Option<&NodeExt>) -> TaffyStyle {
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

    let overflow_x = to_taffy_overflow(s.effective_overflow_x());
    let overflow_y = to_taffy_overflow(s.effective_overflow_y());

    let border_px = if s.border_width.is_finite() && s.border_width > 0.0 {
        s.border_width
    } else {
        0.0
    };

    let (display, grid_template_columns, grid_column, grid_row, flex_basis) =
        build_grid_style_fields(s);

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
        flex_basis,
        grid_template_columns,
        grid_auto_flow: GridAutoFlow::Row,
        grid_column,
        grid_row,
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
    let vp = if viewport_limit.is_finite() && viewport_limit > 0.0 {
        viewport_limit
    } else {
        0.0
    };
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

fn to_taffy_overlay_style(
    s: &Style,
    ext: Option<&NodeExt>,
    viewport_w: f32,
    viewport_h: f32,
) -> TaffyStyle {
    let mut style = to_taffy_style(s, ext);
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

fn measure_intrinsic_image(
    natural_w: f32,
    natural_h: f32,
    known_dims: Size<Option<f32>>,
    avail_space: Size<AvailableSpace>,
) -> Size<f32> {
    if natural_w <= 0.0 || natural_h <= 0.0 {
        return Size {
            width: known_dims.width.unwrap_or(0.0),
            height: known_dims.height.unwrap_or(0.0),
        };
    }

    match (known_dims.width, known_dims.height) {
        (Some(w), Some(h)) => Size {
            width: w,
            height: h,
        },
        (Some(w), None) => Size {
            width: w,
            height: w * (natural_h / natural_w),
        },
        (None, Some(h)) => Size {
            width: h * (natural_w / natural_h),
            height: h,
        },
        (None, None) => {
            let mut w = natural_w;
            let mut h = natural_h;
            if let AvailableSpace::Definite(avail_w) = avail_space.width {
                if avail_w > 0.0 && w > avail_w {
                    let scale = avail_w / w;
                    w = avail_w;
                    h *= scale;
                }
            }
            if let AvailableSpace::Definite(avail_h) = avail_space.height {
                if avail_h > 0.0 && h > avail_h {
                    let scale = avail_h / h;
                    h = avail_h;
                    w *= scale;
                }
            }
            Size {
                width: w,
                height: h,
            }
        }
    }
}
