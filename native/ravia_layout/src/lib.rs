//! Independent flat-array `taffy` Flexbox/CSS Grid layout solver, RTL/grid rules, and
//! zero-relayout [`LayoutCache`] for Ravia UI.
//!
//! Decoupled from glyph rasterization, image codecs, `wgpu`, software rendering, and OS APIs via
//! the borrowed [`TextMetrics`] and [`ImageMetrics`] traits.

#![forbid(unsafe_code)]

pub mod cache;
pub mod direction;
pub mod measure;
pub mod metrics;

#[cfg(test)]
mod tests;

use ravia_frame::abi::{
    ElementNode, LayoutBox, RaviaStatus, ValidatedFramePacket, ELEMENT_KIND_IMAGE,
    ELEMENT_KIND_TEXT, NONE_INDEX, STYLE_FLAG_DISPLAY_NONE, STYLE_FLAG_OVERLAY_PORTAL,
    STYLE_FLAG_TEXT_ELLIPSIS, STYLE_FLAG_TEXT_NO_WRAP,
};
use ravia_frame::abi_m5a::ELEMENT_KIND_RICH_TEXT;
use ravia_frame::abi_m7a::NodeLayoutExt;
use ravia_geometry::overlay::{place_overlay_box, PLACEMENT_VIEWPORT_POINT};
use taffy::prelude::{AvailableSpace, NodeId, Size, TaffyTree};

pub use cache::{CacheScratchCapacities, LayoutCache};
pub use metrics::{ImageMetrics, TextMetrics};
pub use ravia_geometry::snap::{snap_edge, snap_hairline, snap_rect, PhysicalRect};

use direction::{
    compute_node_effective_rtl, reflect_rtl_grid_child_x, to_taffy_overlay_style, to_taffy_style,
};
use measure::{measure_intrinsic_image, measure_text_leaf, NodeMeasureContext, NodeTextContext};

/// Snapshot of [`LayoutState`] scratch-buffer capacities for steady-state zero-growth tests.
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub struct LayoutScratchCapacities {
    /// Capacity of per-frame `taffy::NodeId` mapping table.
    pub node_ids: usize,
    /// Capacity of per-parent child list scratch buffer.
    pub child_scratch: usize,
    /// Capacity of deferred `OverlayPortal` DFS root queue.
    pub overlay_roots: usize,
    /// Capacity of per-node effective RTL flags.
    pub node_effective_rtl: usize,
    /// Capacity of per-node RTL-grid-parent flags.
    pub node_parent_is_rtl_grid: usize,
    /// Capacity of iterative RTL DFS stack.
    pub rtl_dfs_scratch: usize,
    /// Capacities of the embedded [`LayoutCache`].
    pub cache: CacheScratchCapacities,
}

/// Reusable `taffy` layout solver, scratch buffers, and zero-relayout cache.
///
/// Own one `LayoutState` per UI context and reuse across frames to avoid steady-state heap
/// allocations while keeping typography and image services decoupled behind [`TextMetrics`] and
/// [`ImageMetrics`].
pub struct LayoutState {
    taffy: TaffyTree<NodeMeasureContext>,
    node_ids: Vec<NodeId>,
    child_scratch: Vec<NodeId>,
    overlay_roots: Vec<u32>,
    node_effective_rtl: Vec<bool>,
    node_parent_is_rtl_grid: Vec<bool>,
    rtl_dfs_scratch: Vec<(u32, bool)>,
    layout_cache: LayoutCache,
    layout_solve_count: u64,
}

impl LayoutState {
    /// Creates a new reusable layout state with preallocated scratch buffers and Taffy rounding
    /// disabled so physical-pixel snapping remains exact at arbitrary DPI scales.
    #[must_use]
    pub fn new() -> Self {
        let mut taffy = TaffyTree::with_capacity(256);
        // Disable Taffy's 1.0x logical-point rounding so downstream `snap_rect` performs exact
        // physical-pixel global-edge snapping at arbitrary DPI scales (1.25x, 1.5x, 2.0x) and
        // preserves fractional sub-pixel coordinates when `STYLE_FLAG_ACTIVE_MOTION_NO_SNAP` is set.
        taffy.disable_rounding();
        Self {
            taffy,
            node_ids: Vec::with_capacity(256),
            child_scratch: Vec::with_capacity(64),
            overlay_roots: Vec::with_capacity(16),
            node_effective_rtl: Vec::new(),
            node_parent_is_rtl_grid: Vec::new(),
            rtl_dfs_scratch: Vec::new(),
            layout_cache: LayoutCache::new(),
            layout_solve_count: 0,
        }
    }

    /// Number of full `taffy` layout solves executed on this state (stays constant on visual-only
    /// frames that hit [`LayoutCache`]).
    #[must_use]
    pub const fn layout_solve_count(&self) -> u64 {
        self.layout_solve_count
    }

    /// Invalidates cached layout solutions (for example after registering or clearing custom fonts).
    pub const fn invalidate_cache(&mut self) {
        self.layout_cache.invalidate();
    }

    /// Returns `true` when the embedded [`LayoutCache`] currently holds a valid solved snapshot.
    #[must_use]
    pub const fn is_cache_valid(&self) -> bool {
        self.layout_cache.is_valid()
    }

    /// Returns current capacities of all reusable scratch vectors for steady-state growth checks.
    #[must_use]
    pub const fn scratch_capacities(&self) -> LayoutScratchCapacities {
        LayoutScratchCapacities {
            node_ids: self.node_ids.capacity(),
            child_scratch: self.child_scratch.capacity(),
            overlay_roots: self.overlay_roots.capacity(),
            node_effective_rtl: self.node_effective_rtl.capacity(),
            node_parent_is_rtl_grid: self.node_parent_is_rtl_grid.capacity(),
            rtl_dfs_scratch: self.rtl_dfs_scratch.capacity(),
            cache: self.layout_cache.scratch_capacities(),
        }
    }

    /// Computes Flexbox/CSS Grid layout for `packet` using borrowed `text` and `images` metrics
    /// and writes global logical [`LayoutBox`] bounds directly into `packet.layout_boxes_out`.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidPacket`] if the scene graph cannot be solved by `taffy` or
    /// references out-of-range node indices. Any failed solve leaves [`LayoutCache`] invalidated.
    #[allow(clippy::too_many_lines)]
    pub fn solve<T: TextMetrics, I: ImageMetrics>(
        &mut self,
        packet: &mut ValidatedFramePacket<'_>,
        text: &mut T,
        images: &I,
    ) -> Result<(), RaviaStatus> {
        if packet.nodes.is_empty() || packet.root_node_index == NONE_INDEX {
            self.layout_cache.invalidate();
            return Ok(());
        }

        // Exact zero-`taffy`-relayout fast path: skips TaffyTree rebuild & solve completely when
        // only post-layout visual/transform/opacity/color fields changed.
        if self.layout_cache.try_reuse(packet, images) {
            return Ok(());
        }

        // Invalidate before mutating so any mid-solve error never leaves a stale cache active.
        self.layout_cache.invalidate();
        if packet.layout_boxes_out.len() < packet.nodes.len()
            || (packet.root_node_index as usize) >= packet.nodes.len()
        {
            return Err(RaviaStatus::InvalidPacket);
        }

        self.taffy.clear();
        self.node_ids.clear();
        self.overlay_roots.clear();

        compute_node_effective_rtl(
            packet,
            &mut self.node_effective_rtl,
            &mut self.node_parent_is_rtl_grid,
            &mut self.rtl_dfs_scratch,
        );

        for (node_idx, node) in packet.nodes.iter().enumerate() {
            let ext = packet.node_ext(node_idx);
            let layout_ext = packet.node_layout_ext(node_idx);
            let effective_rtl = self
                .node_effective_rtl
                .get(node_idx)
                .copied()
                .unwrap_or(false);
            let parent_is_rtl_grid = self
                .node_parent_is_rtl_grid
                .get(node_idx)
                .copied()
                .unwrap_or(false);
            let is_overlay = (node.style.flags & STYLE_FLAG_OVERLAY_PORTAL) != 0;
            let taffy_style = if is_overlay {
                to_taffy_overlay_style(
                    &node.style,
                    ext,
                    layout_ext,
                    effective_rtl,
                    packet.logical_width,
                    packet.logical_height,
                )
            } else {
                to_taffy_style(
                    &node.style,
                    ext,
                    layout_ext,
                    effective_rtl,
                    parent_is_rtl_grid,
                )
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
                if let Some((nat_w, nat_h)) = images.natural_dimensions(node.image_handle()) {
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
            let mut visited = 0_usize;
            while child != NONE_INDEX {
                visited += 1;
                if visited > packet.nodes.len() {
                    return Err(RaviaStatus::InvalidPacket);
                }
                let child_node = packet
                    .nodes
                    .get(child as usize)
                    .ok_or(RaviaStatus::InvalidPacket)?;
                // Exclude `OverlayPortal` nodes from their parent's Flexbox flow; they are laid out
                // against the viewport in Pass 2 after their anchor's `LayoutBox` is finalized.
                if (child_node.style.flags & STYLE_FLAG_OVERLAY_PORTAL) == 0 {
                    let child_id = *self
                        .node_ids
                        .get(child as usize)
                        .ok_or(RaviaStatus::InvalidPacket)?;
                    self.child_scratch.push(child_id);
                }
                child = child_node.next_sibling_index;
            }
            if !self.child_scratch.is_empty() {
                self.taffy
                    .set_children(self.node_ids[idx], &self.child_scratch)
                    .map_err(|_| RaviaStatus::InvalidPacket)?;
            }
        }

        let root_id = *self
            .node_ids
            .get(packet.root_node_index as usize)
            .ok_or(RaviaStatus::InvalidPacket)?;
        let available = Size {
            width: AvailableSpace::Definite(packet.logical_width),
            height: AvailableSpace::Definite(packet.logical_height),
        };

        Self::compute_subtree_layout(
            &mut self.taffy,
            text,
            &self.node_effective_rtl,
            packet,
            root_id,
            available,
        )?;

        // Pass 1: Write global logical coordinates (applying scroll translation & RTL Grid
        // inline mirroring) and collect `OverlayPortal` roots in exact DFS order.
        packet.layout_boxes_out.fill(LayoutBox::default());
        self.write_global_boxes(
            packet.nodes,
            packet.node_layout_exts,
            packet.layout_boxes_out,
            packet.root_node_index,
            0.0,
            0.0,
        )?;

        // Pass 2: Drain collected overlay roots in DFS order (including nested overlays).
        self.layout_and_place_overlays(packet, text, available)?;
        self.layout_solve_count = self.layout_solve_count.wrapping_add(1);
        self.layout_cache.store(packet, images);
        Ok(())
    }

    fn layout_and_place_overlays<T: TextMetrics>(
        &mut self,
        packet: &mut ValidatedFramePacket<'_>,
        text: &mut T,
        available: Size<AvailableSpace>,
    ) -> Result<(), RaviaStatus> {
        let mut q = 0_usize;
        while q < self.overlay_roots.len() {
            let overlay_idx = self.overlay_roots[q];
            q += 1;

            let overlay_id = *self
                .node_ids
                .get(overlay_idx as usize)
                .ok_or(RaviaStatus::InvalidPacket)?;
            Self::compute_subtree_layout(
                &mut self.taffy,
                text,
                &self.node_effective_rtl,
                packet,
                overlay_id,
                available,
            )?;

            let overlay_layout = self
                .taffy
                .layout(overlay_id)
                .map_err(|_| RaviaStatus::InvalidPacket)?;
            let overlay_node = packet
                .nodes
                .get(overlay_idx as usize)
                .ok_or(RaviaStatus::InvalidPacket)?;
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

            let overlay_rtl = self
                .node_effective_rtl
                .get(overlay_idx as usize)
                .copied()
                .unwrap_or(false);
            let (ox, oy) = place_overlay_box(
                anchor_box,
                overlay_layout.size.width,
                overlay_layout.size.height,
                packet.logical_width,
                packet.logical_height,
                overlay_node.style.overlay_placement,
                overlay_node.style.overlay_offset_px,
                overlay_rtl,
            );

            self.write_global_boxes(
                packet.nodes,
                packet.node_layout_exts,
                packet.layout_boxes_out,
                overlay_idx,
                ox - overlay_layout.location.x,
                oy - overlay_layout.location.y,
            )?;
        }
        Ok(())
    }

    fn compute_subtree_layout<T: TextMetrics>(
        taffy: &mut TaffyTree<NodeMeasureContext>,
        text_metrics: &mut T,
        node_effective_rtl: &[bool],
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
                            text_metrics,
                            node_effective_rtl,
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

    #[allow(clippy::too_many_arguments)]
    fn write_global_boxes(
        &mut self,
        nodes: &[ElementNode],
        node_layout_exts: &[NodeLayoutExt],
        out_boxes: &mut [LayoutBox],
        node_index: u32,
        parent_x: f32,
        parent_y: f32,
    ) -> Result<(), RaviaStatus> {
        let idx = node_index as usize;
        let node = nodes.get(idx).ok_or(RaviaStatus::InvalidPacket)?;
        if (node.style.flags & STYLE_FLAG_DISPLAY_NONE) != 0 {
            return Ok(());
        }
        let layout = *self
            .taffy
            .layout(*self.node_ids.get(idx).ok_or(RaviaStatus::InvalidPacket)?)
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
        let is_rtl_grid =
            node.style.is_grid() && self.node_effective_rtl.get(idx).copied().unwrap_or(false);
        let container_layout_ext = node_layout_exts.get(idx);

        let mut child = node.first_child_index;
        while child != NONE_INDEX {
            let c_idx = child as usize;
            let child_node = nodes.get(c_idx).ok_or(RaviaStatus::InvalidPacket)?;
            if (child_node.style.flags & STYLE_FLAG_DISPLAY_NONE) != 0 {
                // Skip hidden subtrees and any overlays nested inside them.
            } else if (child_node.style.flags & STYLE_FLAG_OVERLAY_PORTAL) != 0 {
                self.overlay_roots.push(child);
            } else {
                let effective_child_parent_x = if is_rtl_grid && child_node.style.position != 1 {
                    let child_layout = self
                        .taffy
                        .layout(*self.node_ids.get(c_idx).ok_or(RaviaStatus::InvalidPacket)?)
                        .map_err(|_| RaviaStatus::InvalidPacket)?;
                    let reflected_x = reflect_rtl_grid_child_x(
                        &node.style,
                        container_layout_ext,
                        layout.size.width,
                        child_layout.location.x,
                        child_layout.size.width,
                    );
                    child_origin_x + (reflected_x - child_layout.location.x)
                } else {
                    child_origin_x
                };
                self.write_global_boxes(
                    nodes,
                    node_layout_exts,
                    out_boxes,
                    child,
                    effective_child_parent_x,
                    child_origin_y,
                )?;
            }
            child = child_node.next_sibling_index;
        }
        Ok(())
    }
}

impl Default for LayoutState {
    fn default() -> Self {
        Self::new()
    }
}
