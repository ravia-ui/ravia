//! Façade [`RaviaContext`] delegating Flexbox/CSS Grid layout to [`ravia_layout::LayoutState`]
//! via borrowed metrics adapters, plus global-edge `HiDPI` physical pixel snapping.

use std::sync::atomic::{AtomicU64, Ordering};

use ravia_frame::ExtTextRequest;
#[cfg(test)]
use ravia_layout::LayoutScratchCapacities;
use ravia_layout::{ImageMetrics, LayoutState, TextMetrics};

use crate::abi::{LayoutBox, RaviaImageHandle, RaviaStatus, ValidatedFramePacket};
use crate::atlas::GlyphAtlas;
use crate::image_cache::ImageStagingStore;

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

/// Borrowed façade adapter connecting [`GlyphAtlas`] to [`ravia_layout::TextMetrics`] via static
/// dispatch without introducing a crate dependency from typography onto layout.
struct AtlasTextMetrics<'a>(&'a mut GlyphAtlas);

impl TextMetrics for AtlasTextMetrics<'_> {
    #[inline]
    fn measure(
        &mut self,
        text: &str,
        request: ExtTextRequest<'_>,
        rich: bool,
        min_content: bool,
    ) -> (f32, f32) {
        if rich
            || GlyphAtlas::needs_ext_pipeline(
                text,
                request.ext,
                request.spans,
                request.os_text_scale,
                request.font_weight,
                request.text_direction,
                request.ambient_rtl,
            )
        {
            if min_content {
                self.0.measure_text_ext_min_content(text, request)
            } else {
                self.0.measure_text_ext(text, request)
            }
        } else if min_content {
            self.0.measure_text_min_content(
                text,
                request.font_size,
                request.line_height,
                request.font_weight,
            )
        } else {
            self.0.measure_text(
                text,
                request.font_size,
                request.line_height,
                request.font_weight,
                request.max_width_logical,
            )
        }
    }
}

/// Borrowed façade adapter connecting [`ImageStagingStore`] to [`ravia_layout::ImageMetrics`].
struct ImageStoreMetrics<'a>(&'a ImageStagingStore);

impl ImageMetrics for ImageStoreMetrics<'_> {
    #[inline]
    fn natural_dimensions(&self, handle: RaviaImageHandle) -> Option<(u32, u32)> {
        self.0.natural_dimensions(handle)
    }
}

/// Short-lived renderer inputs. The packet (including solved boxes) is read-only after layout.
/// Cache identity comes from the context ID, live atlas epochs and generation-checked handles.
/// Keep service borrows independent of the packet borrow so staging can end before emission.
pub(crate) struct RenderInputs<'services, 'frame, 'arena> {
    pub packet: &'frame ValidatedFramePacket<'arena>,
    pub context_id: u64,
    pub atlas: &'services mut GlyphAtlas,
    pub images: &'services mut ImageStagingStore,
}

/// Persistent native layout, typography, and image staging context reused across frames.
pub struct RaviaContext {
    context_id: u64,
    layout: LayoutState,
    atlas: GlyphAtlas,
    image_store: ImageStagingStore,
}

impl RaviaContext {
    /// Creates a new reusable layout, typography, and image staging context.
    #[must_use]
    pub fn new() -> Self {
        Self {
            context_id: NEXT_CONTEXT_ID.fetch_add(1, Ordering::Relaxed),
            layout: LayoutState::new(),
            atlas: GlyphAtlas::new(),
            image_store: ImageStagingStore::new(),
        }
    }

    /// Number of full `taffy` layout solves executed on this context (stays constant on visual-only frames).
    #[must_use]
    pub const fn layout_solve_count(&self) -> u64 {
        self.layout.layout_solve_count()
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

    /// Computes Flexbox/CSS Grid layout for `packet` and writes global logical [`LayoutBox`]
    /// bounds directly into `packet.layout_boxes_out`.
    ///
    /// # Errors
    /// Returns [`RaviaStatus::InvalidPacket`] if the scene graph cannot be solved by `taffy`.
    pub fn compute_layout(
        &mut self,
        packet: &mut ValidatedFramePacket<'_>,
    ) -> Result<(), RaviaStatus> {
        let mut text = AtlasTextMetrics(&mut self.atlas);
        let images = ImageStoreMetrics(&self.image_store);
        self.layout.solve(packet, &mut text, &images)
    }

    /// Borrow the live services only after a successful solve or cache hit.
    pub(crate) fn prepare_render<'services, 'frame, 'arena>(
        &'services mut self,
        packet: &'frame mut ValidatedFramePacket<'arena>,
    ) -> Result<RenderInputs<'services, 'frame, 'arena>, RaviaStatus> {
        self.compute_layout(packet)?;
        Ok(RenderInputs {
            packet,
            context_id: self.context_id,
            atlas: &mut self.atlas,
            images: &mut self.image_store,
        })
    }

    /// Invalidates cached layout solutions (called after registering or clearing custom fonts).
    pub const fn invalidate_layout_cache(&mut self) {
        self.layout.invalidate_cache();
    }

    /// Snapshot of underlying [`LayoutState`] scratch capacities for steady-state zero-growth tests.
    #[cfg(test)]
    #[must_use]
    pub(crate) const fn layout_scratch_capacities(&self) -> LayoutScratchCapacities {
        self.layout.scratch_capacities()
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
