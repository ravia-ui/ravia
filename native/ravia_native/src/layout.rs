//! Flat-array `taffy` Flexbox solver, global-edge `HiDPI` snapping, and `LayoutBox` writeback.

use std::sync::atomic::{AtomicU64, Ordering};

use taffy::prelude::{AvailableSpace, NodeId, Size, TaffyTree};

use crate::abi::{
    LayoutBox, RaviaStatus, ValidatedFramePacket, ELEMENT_KIND_IMAGE, ELEMENT_KIND_TEXT,
    NONE_INDEX, STYLE_FLAG_DISPLAY_NONE, STYLE_FLAG_OVERLAY_PORTAL, STYLE_FLAG_TEXT_ELLIPSIS,
    STYLE_FLAG_TEXT_NO_WRAP,
};
use crate::abi_m5a::{ELEMENT_KIND_RICH_TEXT, TEXT_OVERFLOW_ELLIPSIS, TEXT_OVERFLOW_FADE};
use crate::abi_m7a::TEXT_DIRECTION_INHERIT;
use crate::atlas::GlyphAtlas;
use crate::atlas_rich::ExtTextRequest;
use crate::image_cache::ImageStagingStore;
use crate::layout_cache::LayoutCache;
use crate::layout_direction::{
    compute_node_effective_rtl, reflect_rtl_grid_child_x, to_taffy_overlay_style, to_taffy_style,
};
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
    node_effective_rtl: Vec<bool>,
    node_parent_is_rtl_grid: Vec<bool>,
    rtl_dfs_scratch: Vec<(u32, bool)>,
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
            node_effective_rtl: Vec::new(),
            node_parent_is_rtl_grid: Vec::new(),
            rtl_dfs_scratch: Vec::new(),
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
    #[allow(clippy::too_many_lines)]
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

        Self::compute_subtree_layout(
            &mut self.taffy,
            &mut self.atlas,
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
                &self.node_effective_rtl,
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

    /// Invalidates cached layout solutions (called after registering new custom fonts).
    pub const fn invalidate_layout_cache(&mut self) {
        self.layout_cache.invalidate();
    }

    fn compute_subtree_layout(
        taffy: &mut TaffyTree<NodeMeasureContext>,
        atlas: &mut GlyphAtlas,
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
                            atlas,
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
        nodes: &[crate::abi::ElementNode],
        node_layout_exts: &[crate::abi_m7a::NodeLayoutExt],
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
        let layout = *self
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
        let is_rtl_grid =
            node.style.is_grid() && self.node_effective_rtl.get(idx).copied().unwrap_or(false);
        let container_layout_ext = node_layout_exts.get(idx);

        let mut child = node.first_child_index;
        while child != NONE_INDEX {
            let c_idx = child as usize;
            let child_node = &nodes[c_idx];
            if (child_node.style.flags & STYLE_FLAG_DISPLAY_NONE) != 0 {
                // Skip hidden subtrees and any overlays nested inside them.
            } else if (child_node.style.flags & STYLE_FLAG_OVERLAY_PORTAL) != 0 {
                self.overlay_roots.push(child);
            } else {
                let effective_child_parent_x = if is_rtl_grid && child_node.style.position != 1 {
                    let child_layout = self
                        .taffy
                        .layout(self.node_ids[c_idx])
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

impl Default for RaviaContext {
    fn default() -> Self {
        Self::new()
    }
}

fn measure_text_leaf(
    atlas: &mut GlyphAtlas,
    node_effective_rtl: &[bool],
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

    let node_idx = ctx.node_index as usize;
    let ext = packet.node_ext(node_idx);
    let layout_ext = packet.node_layout_ext(node_idx);
    let text_direction = layout_ext.map_or(TEXT_DIRECTION_INHERIT, |le| le.text_direction());
    let ambient_rtl = node_effective_rtl.get(node_idx).copied().unwrap_or(false);
    let is_text_align_physical = layout_ext.is_some_and(|le| le.is_text_align_physical());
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
        || GlyphAtlas::needs_ext_pipeline(
            text,
            ext,
            spans,
            packet.os_text_scale,
            ctx.font_weight,
            text_direction,
            ambient_rtl,
        ) {
        let req = ExtTextRequest {
            font_size: ctx.font_size,
            line_height: ctx.line_height,
            font_weight: ctx.font_weight,
            text_color: packet.nodes[node_idx].style.text_color,
            no_wrap: ctx.no_wrap,
            ellipsis: ctx.ellipsis,
            ext,
            spans,
            max_width_logical: constraint_w,
            dpi_scale: packet.dpi_scale,
            os_text_scale: packet.os_text_scale,
            text_direction,
            ambient_rtl,
            is_text_align_physical,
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
