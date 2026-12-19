//! Bounded lazy clip-mask pool (`ClipMaskPool`) for `tiny-skia` software rendering.
//!
//! Allocates `0 B` on unclipped frames; supports up to `4` nested rounded-clip masks (matching
//! `primitives.wgsl::eval_rounded_clip`) plus `1` straddle/shape-clip scratch mask (`1 B/px`),
//! tracking `±1 px` clamped dirty bounds so steady-state frames incur zero heap allocations.

use crate::gpu::transform::Transform2D;

use super::raster::{
    build_rounded_rect_path, clamp_clip_bounds, to_skia_transform, transformed_rect_aabb,
};

/// Maximum nested rounded-clip depth matching `primitives.wgsl::eval_rounded_clip` (`4`).
pub const MAX_ROUNDED_CLIP_DEPTH: usize = 4;

/// Outcome of resolving an effective clip mask for a primitive against `clip_rect_px` and
/// any active nested rounded clips.
#[derive(Debug, Clone, Copy)]
pub enum MaskOutcome<'a> {
    /// No clip mask is needed (primitive is strictly inside `clip_rect_px` with no active rounded
    /// clip).
    None,
    /// Clip drawing with the returned mask.
    Mask(&'a tiny_skia::Mask),
    /// Clip intersection is empty or the clip mask failed to allocate — caller MUST skip drawing.
    Empty,
}

struct ClipMaskSlot {
    mask: tiny_skia::Mask,
    dirty_bounds: [u32; 4],
}

impl ClipMaskSlot {
    fn new(width: u32, height: u32) -> Option<Self> {
        Some(Self {
            mask: tiny_skia::Mask::new(width, height)?,
            dirty_bounds: [0, 0, 0, 0],
        })
    }

    fn clear_dirty(&mut self) {
        let [x0, y0, x1, y1] = self.dirty_bounds;
        if x1 <= x0 || y1 <= y0 {
            return;
        }
        let w = self.mask.width() as usize;
        let data = self.mask.data_mut();
        for y in (y0 as usize)..(y1 as usize) {
            let row = y * w;
            data[row + (x0 as usize)..row + (x1 as usize)].fill(0);
        }
        self.dirty_bounds = [0, 0, 0, 0];
    }
}

/// Bounded lazy clip-mask pool (`0 B` on unclipped frames; up to `4` nested rounded-clip masks +
/// `1` straddle/asymmetric-border scratch mask, `1 B/px`).
pub struct ClipMaskPool {
    rounded_slots: Vec<ClipMaskSlot>,
    straddle_slot: Option<ClipMaskSlot>,
    depth: usize,
}

impl Default for ClipMaskPool {
    fn default() -> Self {
        Self::new()
    }
}

impl ClipMaskPool {
    /// Creates an empty pool with `0 B` heap allocation until a rounded/straddling clip is pushed.
    #[must_use]
    pub const fn new() -> Self {
        Self {
            rounded_slots: Vec::new(),
            straddle_slot: None,
            depth: 0,
        }
    }

    /// Resets active nesting depth at the start of a frame while preserving warm mask capacity.
    pub const fn begin_frame(&mut self) {
        self.depth = 0;
    }

    /// Releases all lazily allocated clip masks (called on resize and aggressive cache trim).
    pub fn release(&mut self) {
        self.rounded_slots.clear();
        self.rounded_slots.shrink_to_fit();
        self.straddle_slot = None;
        self.depth = 0;
    }

    /// Returns the currently active rounded-clip mask (if nesting depth `>= 1`).
    #[must_use]
    pub fn active_mask(&self) -> Option<&tiny_skia::Mask> {
        if self.depth == 0 || self.rounded_slots.is_empty() {
            return None;
        }
        let idx = (self.depth - 1).min(self.rounded_slots.len() - 1);
        Some(&self.rounded_slots[idx].mask)
    }

    /// Pushes a nested rounded-rect clip intersected with BOTH the active parent rounded mask (if
    /// any) AND the current axis-aligned `clip_rect_px`.
    ///
    /// Returns `false` when the clip intersection is empty so the caller can short-circuit the
    /// entire subtree. When depth exceeds [`MAX_ROUNDED_CLIP_DEPTH`], preserves slot 3 and
    /// `clip_rect_px` without overwriting slot 3.
    #[allow(clippy::too_many_arguments)]
    pub fn push_rounded_clip(
        &mut self,
        rect: [f32; 4],
        radii: [f32; 4],
        transform: Transform2D,
        clip_rect_px: [f32; 4],
        width: u32,
        height: u32,
    ) -> bool {
        self.depth += 1;
        let Some([cx0, cy0, cx1, cy1]) = clamp_clip_bounds(clip_rect_px, width, height) else {
            return false;
        };
        if self.depth > MAX_ROUNDED_CLIP_DEPTH {
            return true;
        }
        let slot_idx = self.depth - 1;
        if self.rounded_slots.len() <= slot_idx {
            let Some(slot) = ClipMaskSlot::new(width, height) else {
                return false;
            };
            self.rounded_slots.push(slot);
        }

        let Some(path) = build_rounded_rect_path(rect, radii) else {
            return false;
        };
        let skia_xform = to_skia_transform(transform);
        let path_aabb = transformed_rect_aabb(rect, transform);
        let dirty = pad_aabb_clamped(path_aabb, width, height);

        let (parent_slice, slot) = if slot_idx > 0 {
            let (left, right) = self.rounded_slots.split_at_mut(slot_idx);
            (Some(left[slot_idx - 1].mask.data()), &mut right[0])
        } else {
            (None, &mut self.rounded_slots[0])
        };

        slot.clear_dirty();
        if dirty[2] <= dirty[0] || dirty[3] <= dirty[1] {
            return false;
        }
        slot.mask
            .fill_path(&path, tiny_skia::FillRule::Winding, true, skia_xform);
        slot.dirty_bounds = dirty;

        let w = width as usize;
        let data = slot.mask.data_mut();
        let mut any_nonzero = false;

        for y in (dirty[1] as usize)..(dirty[3] as usize) {
            let row = y * w;
            let in_y = (y as u32) >= cy0 && (y as u32) < cy1;
            if !in_y {
                data[row + (dirty[0] as usize)..row + (dirty[2] as usize)].fill(0);
                continue;
            }
            for x in (dirty[0] as usize)..(dirty[2] as usize) {
                let idx = row + x;
                let a = data[idx];
                if a == 0 {
                    continue;
                }
                if (x as u32) < cx0 || (x as u32) >= cx1 {
                    data[idx] = 0;
                    continue;
                }
                let combined = parent_slice.map_or(a, |parent| {
                    ((u16::from(a) * u16::from(parent[idx]) + 127) / 255) as u8
                });
                data[idx] = combined;
                if combined != 0 {
                    any_nonzero = true;
                }
            }
        }

        any_nonzero
    }

    /// Pops the most recently pushed rounded-clip level.
    pub const fn pop_rounded_clip(&mut self) {
        self.depth = self.depth.saturating_sub(1);
    }

    /// Returns the effective clip mask outcome for a primitive with screen-space `prim_aabb`:
    /// - When `prim_aabb` lies completely inside `clip_rect_px`, returns `active_mask()` directly
    ///   with `0 B` straddle allocation (`MaskOutcome::None` or `MaskOutcome::Mask`).
    /// - When `prim_aabb` straddles `clip_rect_px`, lazily populates the single `straddle_slot`
    ///   intersecting `clip_rect_px` with `active_mask()` strictly inside `prim_aabb ± 1 px`.
    /// - Returns `MaskOutcome::Empty` when the clip intersection is empty OR the straddle mask
    ///   cannot be allocated, ensuring callers skip drawing instead of dropping clipping.
    pub fn effective_mask_for(
        &mut self,
        clip_rect_px: [f32; 4],
        prim_aabb: [f32; 4],
        width: u32,
        height: u32,
    ) -> MaskOutcome<'_> {
        let inside_clip = prim_aabb[0] >= clip_rect_px[0] - 0.01
            && prim_aabb[1] >= clip_rect_px[1] - 0.01
            && prim_aabb[2] <= clip_rect_px[2] + 0.01
            && prim_aabb[3] <= clip_rect_px[3] + 0.01;
        if inside_clip {
            return self
                .active_mask()
                .map_or(MaskOutcome::None, MaskOutcome::Mask);
        }

        if self.straddle_slot.is_none() {
            self.straddle_slot = ClipMaskSlot::new(width, height);
        }
        let active_idx = if self.depth > 0 && !self.rounded_slots.is_empty() {
            Some((self.depth - 1).min(self.rounded_slots.len() - 1))
        } else {
            None
        };
        let parent_data = active_idx.map(|i| self.rounded_slots[i].mask.data());
        let Some(slot) = self.straddle_slot.as_mut() else {
            return MaskOutcome::Empty;
        };
        slot.clear_dirty();

        let region = pad_aabb_clamped(prim_aabb, width, height);
        if region[2] <= region[0] || region[3] <= region[1] {
            return MaskOutcome::Empty;
        }
        let Some([cx0, cy0, cx1, cy1]) = clamp_clip_bounds(clip_rect_px, width, height) else {
            return MaskOutcome::Empty;
        };

        let ix0 = region[0].max(cx0);
        let iy0 = region[1].max(cy0);
        let ix1 = region[2].min(cx1);
        let iy1 = region[3].min(cy1);
        if ix1 <= ix0 || iy1 <= iy0 {
            return MaskOutcome::Empty;
        }

        let w = width as usize;
        let data = slot.mask.data_mut();
        for y in (iy0 as usize)..(iy1 as usize) {
            let row = y * w;
            if let Some(parent) = parent_data {
                let s = row + (ix0 as usize);
                let e = row + (ix1 as usize);
                data[s..e].copy_from_slice(&parent[s..e]);
            } else {
                data[row + (ix0 as usize)..row + (ix1 as usize)].fill(255);
            }
        }
        slot.dirty_bounds = [ix0, iy0, ix1, iy1];
        MaskOutcome::Mask(&slot.mask)
    }

    /// Populates `straddle_slot` with `outer_path ∩ clip_rect_px ∩ active_mask()` for rounded
    /// asymmetric border clipping and rounded image inner-radii clipping.
    #[allow(clippy::too_many_arguments)]
    pub fn build_shape_clip_mask(
        &mut self,
        path: &tiny_skia::Path,
        transform: Transform2D,
        prim_aabb: [f32; 4],
        clip_rect_px: [f32; 4],
        width: u32,
        height: u32,
    ) -> Option<&tiny_skia::Mask> {
        if self.straddle_slot.is_none() {
            self.straddle_slot = ClipMaskSlot::new(width, height);
        }
        let active_idx = if self.depth > 0 && !self.rounded_slots.is_empty() {
            Some((self.depth - 1).min(self.rounded_slots.len() - 1))
        } else {
            None
        };
        let parent_data = active_idx.map(|i| self.rounded_slots[i].mask.data());
        let slot = self.straddle_slot.as_mut()?;
        slot.clear_dirty();

        let dirty = pad_aabb_clamped(prim_aabb, width, height);
        if dirty[2] <= dirty[0] || dirty[3] <= dirty[1] {
            return None;
        }
        let [cx0, cy0, cx1, cy1] = clamp_clip_bounds(clip_rect_px, width, height)?;

        slot.mask.fill_path(
            path,
            tiny_skia::FillRule::Winding,
            true,
            to_skia_transform(transform),
        );
        slot.dirty_bounds = dirty;

        let w = width as usize;
        let data = slot.mask.data_mut();
        for y in (dirty[1] as usize)..(dirty[3] as usize) {
            let row = y * w;
            if (y as u32) < cy0 || (y as u32) >= cy1 {
                data[row + (dirty[0] as usize)..row + (dirty[2] as usize)].fill(0);
                continue;
            }
            for x in (dirty[0] as usize)..(dirty[2] as usize) {
                let idx = row + x;
                let a = data[idx];
                if a == 0 {
                    continue;
                }
                if (x as u32) < cx0 || (x as u32) >= cx1 {
                    data[idx] = 0;
                    continue;
                }
                if let Some(parent) = parent_data {
                    data[idx] = ((u16::from(a) * u16::from(parent[idx]) + 127) / 255) as u8;
                }
            }
        }
        Some(&slot.mask)
    }
}

#[inline]
fn pad_aabb_clamped(aabb: [f32; 4], width: u32, height: u32) -> [u32; 4] {
    let x0 = ((aabb[0].floor() - 1.0).max(0.0) as u32).min(width);
    let y0 = ((aabb[1].floor() - 1.0).max(0.0) as u32).min(height);
    let x1 = ((aabb[2].ceil() + 1.0).max(0.0) as u32).min(width);
    let y1 = ((aabb[3].ceil() + 1.0).max(0.0) as u32).min(height);
    [x0, y0, x1, y1]
}
