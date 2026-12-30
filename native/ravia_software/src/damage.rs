//! Tier 2 benchmark-gated conservative hierarchical dirty-rect damage tracker for
//! [`super::RaviaSoftware`] (`M14` `SW3`, Closed Decision `A7b-3`).
//!
//! Walks the laid-out tree in exact Pass-1 + Pass-2 overlay order using reusable `Vec` storage
//! (`0` steady-state heap allocations), hashing every dereferenced side-table slice (`node_ext`,
//! `rich_spans`, `image_crop`, `node_effect`, `extra_shadows`, `inner_shadows`, `fx_descriptors`,
//! `gradients`, `visual_effect`, `node_text`, `selection_highlights`, `ripples`, and `<Canvas>`
//! commands/points/text/gradients) so damage-tracked partial redraws remain bit-exact (`0` max
//! channel delta) against forced full redraws.

use ravia_frame::abi::{
    ThemePalette, ValidatedFramePacket, ELEMENT_KIND_CONTAINER, ELEMENT_KIND_TEXT, NONE_INDEX,
    STYLE_FLAG_ACTIVE_MOTION_NO_SNAP, STYLE_FLAG_DISPLAY_NONE, STYLE_FLAG_OVERLAY_PORTAL,
    STYLE_FLAG_TEXT_ELLIPSIS, STYLE_FLAG_TEXT_NO_WRAP,
};
use ravia_frame::abi_m4b::ELEMENT_KIND_ICON;
use ravia_frame::abi_m5a::ELEMENT_KIND_RICH_TEXT;
use ravia_frame::abi_m5b1::ELEMENT_KIND_CANVAS;
use ravia_frame::direction::resolve_node_rtl;
use ravia_geometry::snap::{snap_rect, PhysicalRect};
use ravia_paint::paint_common::{
    compute_content_clip, compute_inner_radii_per_side, finite_non_neg, is_node_hero_overlay,
    resolve_node_borders_px,
};
use ravia_paint::transform::{node_visual_effect, Transform2D};

use super::damage_hash::{hash_node_state, hash_theme};
use super::raster::{radii_are_zero, resolve_color_rgba8, transformed_rect_aabb};

/// Maximum viewport area percentage (`35%`) allowed for partial redraw before upgrading to `Full`.
const MAX_PARTIAL_DAMAGE_PERCENT: u64 = 35;

/// Damage classification computed for the active frame.
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub enum DamageOutcome {
    /// Identical frame state and node fingerprints — skip clear, paint, and present-buffer swizzle.
    Unchanged,
    /// Conservative integer pixel dirty rectangle `[x0, y0, x1, y1]` to clear, clip, paint, and swizzle.
    Partial([u32; 4]),
    /// Full viewport redraw required (first frame, resize, global key mismatch, structural change,
    /// unclipped `<Canvas>` mutation, or dirty area `> 35%`).
    Full,
}

#[derive(Copy, Clone, Debug, Eq, PartialEq)]
struct GlobalFrameKey {
    context_id: u64,
    width: u32,
    height: u32,
    dpi_scale_bits: u32,
    os_text_scale_bits: u32,
    default_rtl: bool,
    theme_hash: u64,
    frame_flags: u32,
    atlas_epoch: u64,
    color_atlas_epoch: u64,
    image_mutation_epoch: u64,
    root_node_index: u32,
    node_count: usize,
}

#[derive(Copy, Clone, Debug, Eq, PartialEq)]
struct NodeDamageEntry {
    node_index: u32,
    overlay_pass: bool,
    is_unclipped_canvas: bool,
    clip_invariant: bool,
    safe_opaque_interior_px: [u32; 4],
    bounds_px: [u32; 4],
    fingerprint: u64,
}

/// Reusable conservative hierarchical damage tracker (`0` steady-state heap allocations).
pub struct DamageTracker {
    valid: bool,
    prev_global: Option<GlobalFrameKey>,
    prev_entries: Vec<NodeDamageEntry>,
    curr_entries: Vec<NodeDamageEntry>,
    overlay_scratch: Vec<(u32, bool)>,
}

impl Default for DamageTracker {
    fn default() -> Self {
        Self::new()
    }
}

impl DamageTracker {
    /// Creates an empty invalidated damage tracker.
    #[must_use]
    pub const fn new() -> Self {
        Self {
            valid: false,
            prev_global: None,
            prev_entries: Vec::new(),
            curr_entries: Vec::new(),
            overlay_scratch: Vec::new(),
        }
    }

    /// Forces the next rendered frame to perform a full redraw (called on resize, context detach,
    /// or forced-full test comparisons).
    pub const fn invalidate(&mut self) {
        self.valid = false;
    }

    /// Updates cached atlas/image epochs after a mid-frame `EpochBumped` full retry so the next
    /// steady-state frame can resume incremental damage tracking cleanly.
    pub const fn update_post_render_epochs(
        &mut self,
        atlas_epoch: u64,
        color_atlas_epoch: u64,
        image_mutation_epoch: u64,
    ) {
        if let Some(ref mut key) = self.prev_global {
            key.atlas_epoch = atlas_epoch;
            key.color_atlas_epoch = color_atlas_epoch;
            key.image_mutation_epoch = image_mutation_epoch;
        }
    }

    /// Computes conservative damage for `packet` against the previous completed frame and rotates
    /// current node snapshots into `prev_entries` with zero steady-state allocations.
    #[allow(clippy::too_many_arguments)]
    pub fn compute_damage(
        &mut self,
        context_id: u64,
        width: u32,
        height: u32,
        theme: &ThemePalette,
        atlas_epoch: u64,
        color_atlas_epoch: u64,
        image_mutation_epoch: u64,
        packet: &ValidatedFramePacket<'_>,
    ) -> DamageOutcome {
        let global = GlobalFrameKey {
            context_id,
            width,
            height,
            dpi_scale_bits: packet.dpi_scale.to_bits(),
            os_text_scale_bits: packet.os_text_scale.to_bits(),
            default_rtl: packet.is_default_rtl(),
            theme_hash: hash_theme(theme),
            frame_flags: packet.frame_flags,
            atlas_epoch,
            color_atlas_epoch,
            image_mutation_epoch,
            root_node_index: packet.root_node_index,
            node_count: packet.nodes.len(),
        };

        self.curr_entries.clear();
        self.overlay_scratch.clear();
        if !packet.nodes.is_empty() && packet.root_node_index != NONE_INDEX {
            let root_clip = [0.0, 0.0, width as f32, height as f32];
            self.collect_subtree(
                packet,
                theme,
                packet.root_node_index,
                root_clip,
                Transform2D::IDENTITY,
                1.0,
                false,
                false,
                packet.is_default_rtl(),
                width,
                height,
            );
            let mut q = 0_usize;
            while q < self.overlay_scratch.len() {
                let (overlay_idx, overlay_parent_rtl) = self.overlay_scratch[q];
                q += 1;
                self.collect_subtree(
                    packet,
                    theme,
                    overlay_idx,
                    root_clip,
                    Transform2D::IDENTITY,
                    1.0,
                    true,
                    false,
                    overlay_parent_rtl,
                    width,
                    height,
                );
            }
        }

        let outcome = if !self.valid
            || self.prev_global != Some(global)
            || self.prev_entries.len() != self.curr_entries.len()
        {
            DamageOutcome::Full
        } else {
            self.diff_entries(width, height)
        };

        std::mem::swap(&mut self.prev_entries, &mut self.curr_entries);
        self.prev_global = Some(global);
        self.valid = true;
        outcome
    }

    fn diff_entries(&self, width: u32, height: u32) -> DamageOutcome {
        let mut dirty: Option<[u32; 4]> = None;
        for (prev, curr) in self.prev_entries.iter().zip(self.curr_entries.iter()) {
            if prev.node_index != curr.node_index || prev.overlay_pass != curr.overlay_pass {
                return DamageOutcome::Full;
            }
            if prev.fingerprint == curr.fingerprint && prev.bounds_px == curr.bounds_px {
                continue;
            }
            if prev.is_unclipped_canvas || curr.is_unclipped_canvas {
                return DamageOutcome::Full;
            }
            dirty = union_bounds(dirty, prev.bounds_px);
            dirty = union_bounds(dirty, curr.bounds_px);
        }

        let Some(mut rect) = dirty else {
            return DamageOutcome::Unchanged;
        };
        if rect[2] <= rect[0] || rect[3] <= rect[1] {
            return DamageOutcome::Unchanged;
        }
        let total_area = u64::from(width) * u64::from(height);
        if total_area == 0 {
            return DamageOutcome::Full;
        }
        let initial_area = u64::from(rect[2] - rect[0]) * u64::from(rect[3] - rect[1]);
        if initial_area.saturating_mul(100) > total_area.saturating_mul(MAX_PARTIAL_DAMAGE_PERCENT)
        {
            return DamageOutcome::Full;
        }

        // Fixed-point closure over straddling non-clip-invariant nodes: if a partial dirty rect
        // cuts through a rounded/shadowed/textured node, `tiny-skia` would switch from its unmasked
        // fast solid blitter (`Full`) to its masked `RasterPipeline` (`straddle_slot`), introducing
        // 1-ULP AA rounding drift. Absorbing straddling nodes guarantees strict 0-delta parity.
        let mut converged = false;
        for _ in 0..4 {
            let mut expanded = false;
            for entry in &self.curr_entries {
                if entry.clip_invariant {
                    continue;
                }
                let b = entry.bounds_px;
                if b[2] <= b[0] || b[3] <= b[1] {
                    continue;
                }
                if b[2] <= rect[0] || b[0] >= rect[2] || b[3] <= rect[1] || b[1] >= rect[3] {
                    continue;
                }
                if b[0] >= rect[0] && b[1] >= rect[1] && b[2] <= rect[2] && b[3] <= rect[3] {
                    continue;
                }
                let safe = entry.safe_opaque_interior_px;
                if safe[2] > safe[0]
                    && safe[3] > safe[1]
                    && rect[0] >= safe[0]
                    && rect[1] >= safe[1]
                    && rect[2] <= safe[2]
                    && rect[3] <= safe[3]
                {
                    continue;
                }
                rect = [
                    rect[0].min(b[0]),
                    rect[1].min(b[1]),
                    rect[2].max(b[2]),
                    rect[3].max(b[3]),
                ];
                expanded = true;
            }
            if !expanded {
                converged = true;
                break;
            }
            let damage_area = u64::from(rect[2] - rect[0]) * u64::from(rect[3] - rect[1]);
            if damage_area.saturating_mul(100)
                > total_area.saturating_mul(MAX_PARTIAL_DAMAGE_PERCENT)
            {
                return DamageOutcome::Full;
            }
        }

        if converged {
            DamageOutcome::Partial(rect)
        } else {
            DamageOutcome::Full
        }
    }

    #[allow(clippy::too_many_arguments, clippy::too_many_lines)]
    fn collect_subtree(
        &mut self,
        packet: &ValidatedFramePacket<'_>,
        theme: &ThemePalette,
        node_index: u32,
        clip_rect_px: [f32; 4],
        parent_transform: Transform2D,
        parent_opacity: f32,
        overlay_pass: bool,
        has_rounded_clip: bool,
        parent_rtl: bool,
        width: u32,
        height: u32,
    ) {
        let idx = node_index as usize;
        let node = &packet.nodes[idx];
        let style = &node.style;
        if (style.flags & STYLE_FLAG_DISPLAY_NONE) != 0 {
            return;
        }
        if !overlay_pass
            && ((style.flags & STYLE_FLAG_OVERLAY_PORTAL) != 0 || is_node_hero_overlay(packet, idx))
        {
            self.overlay_scratch.push((node_index, parent_rtl));
            return;
        }

        let layout_ext = packet.node_layout_ext(idx);
        let effective_rtl = resolve_node_rtl(layout_ext, parent_rtl);
        let layout_box = &packet.layout_boxes_out[idx];
        let scale = packet.dpi_scale;
        let (transform, effective_opacity) =
            node_visual_effect(packet, idx).map_or((parent_transform, parent_opacity), |effect| {
                parent_transform.compose_visual_effect(parent_opacity, effect, layout_box, scale)
            });
        if effective_opacity <= 0.001 || transform.is_collapsed() {
            return;
        }

        if clip_rect_px[2] <= clip_rect_px[0] || clip_rect_px[3] <= clip_rect_px[1] {
            let mut child = node.first_child_index;
            while child != NONE_INDEX {
                self.collect_subtree(
                    packet,
                    theme,
                    child,
                    [0.0; 4],
                    transform,
                    effective_opacity,
                    false,
                    has_rounded_clip,
                    effective_rtl,
                    width,
                    height,
                );
                child = packet.nodes[child as usize].next_sibling_index;
            }
            return;
        }

        let no_snap =
            (style.flags & STYLE_FLAG_ACTIVE_MOTION_NO_SNAP) != 0 || !transform.is_identity();
        let local_phys = snap_rect(layout_box, scale, no_snap);
        let (_, aabb) = transform.map_physical_rect(local_phys);
        let (local_borders_px, screen_borders_px) = resolve_node_borders_px(
            style,
            layout_ext,
            scale,
            transform.uniform_scale(),
            no_snap,
            true,
        );

        let bounds_px = compute_conservative_node_bounds(
            packet,
            idx,
            local_phys,
            aabb,
            clip_rect_px,
            transform,
            scale,
            width,
            height,
        );
        let fingerprint = hash_node_state(
            packet,
            idx,
            node,
            layout_box,
            local_phys,
            clip_rect_px,
            transform,
            effective_opacity,
            effective_rtl,
            overlay_pass,
        );
        let is_unclipped_canvas = node.kind == ELEMENT_KIND_CANVAS
            && (style.effective_overflow_x() == 0 || style.effective_overflow_y() == 0);
        let local_radii = [
            finite_non_neg(style.border_radius.top_left) * scale,
            finite_non_neg(style.border_radius.top_right) * scale,
            finite_non_neg(style.border_radius.bottom_right) * scale,
            finite_non_neg(style.border_radius.bottom_left) * scale,
        ];
        let (clip_invariant, safe_opaque_interior_px) = classify_clip_invariance(
            packet,
            theme,
            idx,
            node_index,
            local_phys,
            local_radii,
            local_borders_px,
            clip_rect_px,
            transform,
            effective_opacity,
            has_rounded_clip,
            width,
            height,
        );

        self.curr_entries.push(NodeDamageEntry {
            node_index,
            overlay_pass,
            is_unclipped_canvas,
            clip_invariant,
            safe_opaque_interior_px,
            bounds_px,
            fingerprint,
        });

        let clip_box = PhysicalRect {
            x: aabb[0],
            y: aabb[1],
            width: (aabb[2] - aabb[0]).max(0.0),
            height: (aabb[3] - aabb[1]).max(0.0),
        };
        let content_clip = compute_content_clip(style, clip_box, screen_borders_px, clip_rect_px);
        let pushes_rounded = (style.effective_overflow_x() != 0
            || style.effective_overflow_y() != 0)
            && (!radii_are_zero(local_radii) || !transform.is_axis_aligned());
        let child_has_rounded = has_rounded_clip || pushes_rounded;

        let mut child = node.first_child_index;
        while child != NONE_INDEX {
            self.collect_subtree(
                packet,
                theme,
                child,
                content_clip,
                transform,
                effective_opacity,
                false,
                child_has_rounded,
                effective_rtl,
                width,
                height,
            );
            child = packet.nodes[child as usize].next_sibling_index;
        }
    }
}

#[allow(clippy::too_many_arguments, clippy::too_many_lines)]
fn compute_conservative_node_bounds(
    packet: &ValidatedFramePacket<'_>,
    idx: usize,
    local_phys: PhysicalRect,
    aabb: [f32; 4],
    clip_rect_px: [f32; 4],
    transform: Transform2D,
    scale: f32,
    width: u32,
    height: u32,
) -> [u32; 4] {
    let node = &packet.nodes[idx];
    let style = &node.style;
    let mut min_x = aabb[0];
    let mut min_y = aabb[1];
    let mut max_x = aabb[2];
    let mut max_y = aabb[3];

    let local_rect = [
        local_phys.x,
        local_phys.y,
        local_phys.width,
        local_phys.height,
    ];

    // Expand for inline outer shadow.
    if style.shadow_color.is_visible() {
        let ox = finite_or_zero(style.shadow_offset_x) * scale;
        let oy = finite_or_zero(style.shadow_offset_y) * scale;
        let expand = finite_non_neg(style.shadow_blur)
            .mul_add(0.35, finite_or_zero(style.shadow_spread))
            * scale;
        if ox.abs() > 0.0 || oy.abs() > 0.0 || expand.abs() > 0.0 {
            let s_rect = [
                local_rect[0] + ox - expand,
                local_rect[1] + oy - expand,
                (local_rect[2] + expand * 2.0).max(0.0),
                (local_rect[3] + expand * 2.0).max(0.0),
            ];
            let sa = transformed_rect_aabb(s_rect, transform);
            min_x = min_x.min(sa[0]);
            min_y = min_y.min(sa[1]);
            max_x = max_x.max(sa[2]);
            max_y = max_y.max(sa[3]);
        }
    }

    // Expand for `ExtraShadows`.
    if let Some(fx) = packet.node_effect(idx) {
        for sh in packet.extra_shadows_for(fx) {
            if !sh.color.is_visible() {
                continue;
            }
            let ox = finite_or_zero(sh.offset_x) * scale;
            let oy = finite_or_zero(sh.offset_y) * scale;
            let expand =
                finite_non_neg(sh.blur_px).mul_add(0.35, finite_or_zero(sh.spread_px)) * scale;
            let s_rect = [
                local_rect[0] + ox - expand,
                local_rect[1] + oy - expand,
                (local_rect[2] + expand * 2.0).max(0.0),
                (local_rect[3] + expand * 2.0).max(0.0),
            ];
            let sa = transformed_rect_aabb(s_rect, transform);
            min_x = min_x.min(sa[0]);
            min_y = min_y.min(sa[1]);
            max_x = max_x.max(sa[2]);
            max_y = max_y.max(sa[3]);
        }
    }

    // Pad conservatively for glyph overhangs / italics / underlines on text/icon nodes, plus ±2 px AA.
    let is_text = matches!(node.kind, ELEMENT_KIND_TEXT | ELEMENT_KIND_RICH_TEXT);
    let extra_pad = if is_text || node.kind == ELEMENT_KIND_ICON {
        let mut max_font_size = finite_non_neg(style.font_size);
        let ext = packet.node_ext(idx);
        if node.kind == ELEMENT_KIND_RICH_TEXT {
            if let Some(e) = ext {
                for sp in packet.rich_spans_for(e) {
                    if sp.font_size.is_finite() && sp.font_size > max_font_size {
                        max_font_size = sp.font_size;
                    }
                }
            }
        }
        let eff_os_scale = if ext.is_some_and(|e| e.ignore_text_scale()) {
            1.0
        } else {
            packet.os_text_scale
        };
        let font_px = max_font_size
            * eff_os_scale
            * scale
            * transform.scale_x().max(transform.scale_y()).max(1.0);
        (font_px * 0.5).max(4.0) + 2.0
    } else {
        2.0
    };
    min_x -= extra_pad;
    min_y -= extra_pad;
    max_x += extra_pad;
    max_y += extra_pad;
    if is_text {
        let layout_box = &packet.layout_boxes_out[idx];
        let no_wrap = (style.flags & STYLE_FLAG_TEXT_NO_WRAP) != 0;
        let ellipsis = (style.flags & STYLE_FLAG_TEXT_ELLIPSIS) != 0;
        let unclipped_x = style.effective_overflow_x() == 0 && no_wrap && !ellipsis;
        let height_constrained = style.height.unit != 0
            || style.max_height.unit != 0
            || layout_box.content_height > layout_box.height + 0.5;
        let unclipped_y = style.effective_overflow_y() == 0 && height_constrained;
        if !transform.is_axis_aligned() && (unclipped_x || unclipped_y) {
            min_x = min_x.min(clip_rect_px[0]);
            max_x = max_x.max(clip_rect_px[2]);
            min_y = min_y.min(clip_rect_px[1]);
            max_y = max_y.max(clip_rect_px[3]);
        } else {
            if unclipped_x {
                min_x = min_x.min(clip_rect_px[0]);
                max_x = max_x.max(clip_rect_px[2]);
            }
            if unclipped_y {
                min_y = min_y.min(clip_rect_px[1]);
                max_y = max_y.max(clip_rect_px[3]);
            }
        }
    }
    min_x = min_x.max(clip_rect_px[0] - 1.0);
    min_y = min_y.max(clip_rect_px[1] - 1.0);
    max_x = max_x.min(clip_rect_px[2] + 1.0);
    max_y = max_y.min(clip_rect_px[3] + 1.0);

    let x0 = (min_x.floor().max(0.0) as u32).min(width);
    let y0 = (min_y.floor().max(0.0) as u32).min(height);
    let x1 = (max_x.ceil().max(0.0) as u32).min(width);
    let y1 = (max_y.ceil().max(0.0) as u32).min(height);
    if x1 <= x0 || y1 <= y0 {
        [0, 0, 0, 0]
    } else {
        [x0, y0, x1, y1]
    }
}

#[inline]
fn union_bounds(acc: Option<[u32; 4]>, b: [u32; 4]) -> Option<[u32; 4]> {
    if b[2] <= b[0] || b[3] <= b[1] {
        return acc;
    }
    Some(acc.map_or(b, |a| {
        [
            a[0].min(b[0]),
            a[1].min(b[1]),
            a[2].max(b[2]),
            a[3].max(b[3]),
        ]
    }))
}

#[allow(clippy::too_many_arguments, clippy::too_many_lines)]
fn classify_clip_invariance(
    packet: &ValidatedFramePacket<'_>,
    theme: &ThemePalette,
    idx: usize,
    node_index: u32,
    local_phys: PhysicalRect,
    local_radii: [f32; 4],
    local_borders_px: [f32; 4],
    clip_rect_px: [f32; 4],
    transform: Transform2D,
    effective_opacity: f32,
    has_rounded_clip: bool,
    width: u32,
    height: u32,
) -> (bool, [u32; 4]) {
    let node = &packet.nodes[idx];
    if node.kind != ELEMENT_KIND_CONTAINER {
        return (false, [0; 4]);
    }
    let style = &node.style;
    let fx = packet.node_effect(idx);
    let has_fx_overlay = fx.is_some_and(|f| {
        f.is_backdrop_active()
            || f.backdrop_blur_px > 0.0
            || !packet.inner_shadows_for(f).is_empty()
            || !packet.fx_descriptors_for(f).is_empty()
    });
    let has_outer_shadow = style.shadow_color.is_visible()
        || fx.is_some_and(|f| !packet.extra_shadows_for(f).is_empty());
    let has_sel_or_ripple = packet
        .selection_highlights
        .iter()
        .any(|hl| hl.target_node_index == node_index)
        || packet
            .ripples
            .iter()
            .any(|r| r.target_node_index == node_index);
    if has_fx_overlay || has_sel_or_ripple || packet.node_gradient(idx).is_some() {
        return (false, [0; 4]);
    }
    let has_border = style.border_color.is_visible()
        && (local_borders_px[0] > 0.0
            || local_borders_px[1] > 0.0
            || local_borders_px[2] > 0.0
            || local_borders_px[3] > 0.0);
    let bg_rgba = resolve_color_rgba8(style.background, theme, effective_opacity);

    // If this container itself pushes a rounded clip for descendants/content, never classify it as
    // clip-invariant or expose a safe interior: `Partial` could otherwise skip `push_rounded_clip`
    // via `clip_covered_by_flat_interior` while `Full` pushes `active_mask()`, causing 1-ULP
    // blitter drift on translucent/rounded descendants.
    let pushes_rounded_clip = style.effective_overflow_x() != 0
        && style.effective_overflow_y() != 0
        && (node.first_child_index != NONE_INDEX
            || matches!(
                node.kind,
                ELEMENT_KIND_TEXT | ELEMENT_KIND_RICH_TEXT | ELEMENT_KIND_CANVAS
            ))
        && {
            let ir = compute_inner_radii_per_side(local_radii, local_borders_px);
            ir[0] > 0.25 || ir[1] > 0.25 || ir[2] > 0.25 || ir[3] > 0.25
        };
    if pushes_rounded_clip {
        return (false, [0; 4]);
    }

    if bg_rgba[3] == 0 && !has_border && !has_outer_shadow {
        return (true, [0; 4]);
    }
    if has_rounded_clip || !transform.is_axis_aligned() || transform.a < 0.0 || transform.d < 0.0 {
        return (false, [0; 4]);
    }

    let mapped = if transform.is_identity() {
        [
            local_phys.x,
            local_phys.y,
            local_phys.width,
            local_phys.height,
        ]
    } else {
        [
            transform.a.mul_add(local_phys.x, transform.tx),
            transform.d.mul_add(local_phys.y, transform.ty),
            (local_phys.width * transform.a).abs(),
            (local_phys.height * transform.d).abs(),
        ]
    };

    let clip_is_int = is_near_int(clip_rect_px[0])
        && is_near_int(clip_rect_px[1])
        && is_near_int(clip_rect_px[2])
        && is_near_int(clip_rect_px[3]);
    if !clip_is_int {
        return (false, [0; 4]);
    }

    if !has_border
        && !has_outer_shadow
        && radii_are_zero(local_radii)
        && is_near_int(mapped[0])
        && is_near_int(mapped[1])
        && is_near_int(mapped[2])
        && is_near_int(mapped[3])
    {
        return (true, [0; 4]);
    }

    if bg_rgba[3] == 255 {
        let sx = transform.a.abs();
        let sy = transform.d.abs();
        let mapped_radii = if transform.is_identity() {
            local_radii
        } else {
            let s = sx.max(sy);
            [
                local_radii[0] * s,
                local_radii[1] * s,
                local_radii[2] * s,
                local_radii[3] * s,
            ]
        };
        let max_r = (mapped[2] * 0.5).min(mapped[3] * 0.5).max(0.0);
        let tl = mapped_radii[0].clamp(0.0, max_r);
        let tr = mapped_radii[1].clamp(0.0, max_r);
        let br = mapped_radii[2].clamp(0.0, max_r);
        let bl = mapped_radii[3].clamp(0.0, max_r);
        let inset_l = (local_borders_px[3] * sx).max(tl.max(bl)) + 2.0;
        let inset_t = (local_borders_px[0] * sy).max(tl.max(tr)) + 2.0;
        let inset_r = (local_borders_px[1] * sx).max(tr.max(br)) + 2.0;
        let inset_b = (local_borders_px[2] * sy).max(bl.max(br)) + 2.0;
        let sx0 = (mapped[0] + inset_l).max(clip_rect_px[0]);
        let sy0 = (mapped[1] + inset_t).max(clip_rect_px[1]);
        let sx1 = (mapped[0] + mapped[2] - inset_r).min(clip_rect_px[2]);
        let sy1 = (mapped[1] + mapped[3] - inset_b).min(clip_rect_px[3]);
        if sx1 > sx0 + 1.0 && sy1 > sy0 + 1.0 {
            let ix0 = (sx0.ceil().max(0.0) as u32).min(width);
            let iy0 = (sy0.ceil().max(0.0) as u32).min(height);
            let ix1 = (sx1.floor().max(0.0) as u32).min(width);
            let iy1 = (sy1.floor().max(0.0) as u32).min(height);
            if ix1 > ix0 && iy1 > iy0 {
                return (false, [ix0, iy0, ix1, iy1]);
            }
        }
    }

    (false, [0; 4])
}

#[inline]
fn is_near_int(v: f32) -> bool {
    (v - v.round()).abs() <= 1e-3
}

#[inline]
const fn finite_or_zero(v: f32) -> f32 {
    if v.is_finite() {
        v
    } else {
        0.0
    }
}
