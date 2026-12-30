//! Per-frame GPU rounded-clip uniform side-table (`@group(0) @binding(8)`).
//!
//! Fits inside the `16 KiB` downlevel UBO limit (`63 × 64 B = 4,032 B`), supporting exact
//! rotated/sheared nested `PushClipRoundedRect` clips (up to 4-deep parent chain) with `0 B` GPU
//! buffer upload on frames without rounded canvas clips.

use std::mem::{align_of, offset_of, size_of};

use super::transform::Transform2D;

/// Maximum active rounded-clip slots per frame (`1..=63`; `0` = none).
pub const MAX_GPU_ROUNDED_CLIPS: usize = 63;

/// WGSL-aligned (`align(16)`, `size(64)`) rotated/sheared rounded-clip uniform entry (`4 × vec4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq, bytemuck::Pod, bytemuck::Zeroable)]
pub struct GpuRoundedClip {
    /// Physical `[center_x_px, center_y_px, half_w_px, half_h_px]` (offset `0`).
    pub center_half: [f32; 4],
    /// Physical corner radii `[r_tl, r_tr, r_br, r_bl]` (offset `16`).
    pub radii_px: [f32; 4],
    /// Inverse 2×2 linear matrix `[inv_a, inv_b, inv_c, inv_d]` mapping screen delta to clip-local px (offset `32`).
    pub inv_affine: [f32; 4],
    /// `[parent_slot (0..=63), 0, 0, 0]` (offset `48`).
    pub meta: [u32; 4],
}

impl GpuRoundedClip {
    /// Builds a [`Self`] from local physical rect `[x, y, w, h]`, corner radii, owning `Transform2D`,
    /// and optional 1-based `parent_slot` (`0..=63`).
    #[must_use]
    pub(super) fn from_local_rect(
        local_rect_px: [f32; 4],
        radii_px: [f32; 4],
        transform: Transform2D,
        parent_slot: u32,
    ) -> Option<Self> {
        let half_w = local_rect_px[2] * 0.5;
        let half_h = local_rect_px[3] * 0.5;
        if half_w <= 0.0 || half_h <= 0.0 {
            return None;
        }
        let cx = local_rect_px[0] + half_w;
        let cy = local_rect_px[1] + half_h;
        let [tcx, tcy] = transform.transform_point(cx, cy);

        // Invert linear 2×2 matrix `[a, b; c, d]` so `fs_main` maps `pos_px - center` back into
        // unrotated local pixel space where `half_w`, `half_h`, and `radii_px` are exact.
        let det = transform
            .a
            .mul_add(transform.d, -(transform.b * transform.c));
        if !det.is_finite() || det.abs() <= 1e-8 {
            return None;
        }
        let inv_det = 1.0 / det;
        let inv_affine = [
            transform.d * inv_det,
            -transform.b * inv_det,
            -transform.c * inv_det,
            transform.a * inv_det,
        ];

        Some(Self {
            center_half: [tcx, tcy, half_w, half_h],
            radii_px,
            inv_affine,
            meta: [parent_slot.min(MAX_GPU_ROUNDED_CLIPS as u32), 0, 0, 0],
        })
    }

    #[inline]
    fn bit_eq(&self, other: &Self) -> bool {
        self.meta == other.meta
            && self.center_half[0].to_bits() == other.center_half[0].to_bits()
            && self.center_half[1].to_bits() == other.center_half[1].to_bits()
            && self.center_half[2].to_bits() == other.center_half[2].to_bits()
            && self.center_half[3].to_bits() == other.center_half[3].to_bits()
            && self.radii_px[0].to_bits() == other.radii_px[0].to_bits()
            && self.radii_px[1].to_bits() == other.radii_px[1].to_bits()
            && self.radii_px[2].to_bits() == other.radii_px[2].to_bits()
            && self.radii_px[3].to_bits() == other.radii_px[3].to_bits()
            && self.inv_affine[0].to_bits() == other.inv_affine[0].to_bits()
            && self.inv_affine[1].to_bits() == other.inv_affine[1].to_bits()
            && self.inv_affine[2].to_bits() == other.inv_affine[2].to_bits()
            && self.inv_affine[3].to_bits() == other.inv_affine[3].to_bits()
    }
}

/// Complete `@group(0) @binding(8)` uniform buffer layout (`4,032 B <= 16,384 B` downlevel UBO limit).
#[repr(C)]
#[derive(Copy, Clone, Debug, bytemuck::Pod, bytemuck::Zeroable)]
pub struct CanvasClipUniform {
    pub clips: [GpuRoundedClip; MAX_GPU_ROUNDED_CLIPS],
}

const _: () = {
    assert!(size_of::<GpuRoundedClip>() == 64);
    assert!(align_of::<GpuRoundedClip>() == 4);
    assert!(offset_of!(GpuRoundedClip, center_half) == 0);
    assert!(offset_of!(GpuRoundedClip, radii_px) == 16);
    assert!(offset_of!(GpuRoundedClip, inv_affine) == 32);
    assert!(offset_of!(GpuRoundedClip, meta) == 48);
    assert!(size_of::<CanvasClipUniform>() == 4_032);
    assert!(size_of::<CanvasClipUniform>() <= 16_384);
};

/// Packs `PrimitiveInstance::packed_colors[0]` fields and rounded-clip slot index.
///
/// Preserves 4-bit `kind` (`0..=15`), 7-bit `primary_pal` (`0..=64`), 7-bit `secondary_pal`
/// (`0..=64`), 8-bit `aux`, and 6-bit `rclip_slot` (`0..=63` across bits `4..=7`, `15`, and `23`).
#[inline]
#[must_use]
pub const fn pack_instance_tag(
    kind: u32,
    primary_pal: u32,
    secondary_pal: u32,
    aux: u32,
    rclip_slot: u32,
) -> u32 {
    let k = kind & 0x0F;
    let p = primary_pal & 0x7F;
    let s = secondary_pal & 0x7F;
    let a = aux & 0xFF;
    let rc = rclip_slot & 0x3F;
    let rc_lo = (rc & 0x0F) << 4;
    let rc_b4 = ((rc >> 4) & 1) << 15;
    let rc_b5 = ((rc >> 5) & 1) << 23;
    k | rc_lo | (p << 8) | rc_b4 | (s << 16) | rc_b5 | (a << 24)
}

/// Extracts the 6-bit `rclip_slot` (`0..=63`) from `PrimitiveInstance::packed_colors[0]`.
#[inline]
#[must_use]
pub const fn extract_rclip_slot(tag: u32) -> u32 {
    ((tag >> 4) & 0x0F) | (((tag >> 15) & 1) << 4) | (((tag >> 23) & 1) << 5)
}

/// Stamps `rclip_slot` (`1..=63`) into `tag` when `tag` does not already carry a non-zero slot.
#[inline]
#[must_use]
pub const fn stamp_rclip_slot_if_empty(tag: u32, rclip_slot: u32) -> u32 {
    if rclip_slot == 0 || extract_rclip_slot(tag) != 0 {
        return tag;
    }
    let rc = rclip_slot & 0x3F;
    let rc_lo = (rc & 0x0F) << 4;
    let rc_b4 = ((rc >> 4) & 1) << 15;
    let rc_b5 = ((rc >> 5) & 1) << 23;
    tag | rc_lo | rc_b4 | rc_b5
}

/// Reusable per-frame deduplicating CPU+GPU table for `<Canvas>` rounded clips (`@binding(8)`).
pub(super) struct CanvasClipTable {
    buffer: wgpu::Buffer,
    clips: Vec<GpuRoundedClip>,
}

impl CanvasClipTable {
    #[must_use]
    pub fn new(device: &wgpu::Device) -> Self {
        let buffer = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("ravia_canvas_clips_ubo"),
            size: size_of::<CanvasClipUniform>() as wgpu::BufferAddress,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        Self {
            buffer,
            clips: Vec::with_capacity(8),
        }
    }

    #[must_use]
    pub const fn buffer(&self) -> &wgpu::Buffer {
        &self.buffer
    }

    /// Resets per-frame deduplication list in `O(1)` without freeing heap capacity.
    pub fn clear(&mut self) {
        self.clips.clear();
    }

    /// Deduplicates `entry` and returns a 1-based slot (`1..=63`), or `0` if full.
    pub fn push_clip(&mut self, entry: GpuRoundedClip) -> u32 {
        for (i, existing) in self.clips.iter().enumerate() {
            if existing.bit_eq(&entry) {
                return (i as u32) + 1;
            }
        }
        if self.clips.len() >= MAX_GPU_ROUNDED_CLIPS {
            return 0;
        }
        self.clips.push(entry);
        self.clips.len() as u32
    }

    /// Pushes an inner rounded-rect clip for a DOM node with both-axis clipping
    /// (`OverflowMode::Clip` or `Scroll`) or forced asymmetric-border clipping and positive inner
    /// border radius, chaining onto `parent_slot` (`0..=63`). Returns `parent_slot` unchanged when
    /// no rounded clip applies or the 63-slot table is full.
    #[allow(clippy::too_many_arguments)]
    pub fn push_node_content_clip(
        &mut self,
        style: &ravia_frame::abi::Style,
        phys: super::PhysicalRect,
        radii_px: [f32; 4],
        borders_px: [f32; 4],
        transform: Transform2D,
        use_affine: bool,
        force_clip: bool,
        parent_slot: u32,
    ) -> u32 {
        if !force_clip && (style.effective_overflow_x() == 0 || style.effective_overflow_y() == 0) {
            return parent_slot;
        }
        let bt = borders_px[0].max(0.0);
        let br = borders_px[1].max(0.0);
        let bb = borders_px[2].max(0.0);
        let bl = borders_px[3].max(0.0);
        let inner_radii = super::emit_borders::compute_inner_radii_per_side(radii_px, borders_px);
        if inner_radii[0] <= 0.25
            && inner_radii[1] <= 0.25
            && inner_radii[2] <= 0.25
            && inner_radii[3] <= 0.25
        {
            return parent_slot;
        }
        let inner_w = (phys.width - bl - br).max(0.0);
        let inner_h = (phys.height - bt - bb).max(0.0);
        if inner_w <= 0.0 || inner_h <= 0.0 {
            return parent_slot;
        }
        let clip_transform = if use_affine {
            transform
        } else {
            Transform2D::IDENTITY
        };
        let Some(entry) = GpuRoundedClip::from_local_rect(
            [phys.x + bl, phys.y + bt, inner_w, inner_h],
            inner_radii,
            clip_transform,
            parent_slot,
        ) else {
            return parent_slot;
        };
        let slot = self.push_clip(entry);
        if slot == 0 {
            parent_slot
        } else {
            slot
        }
    }

    /// Uploads only the active non-empty rounded-clip prefix (`0 B` when unused).
    pub fn upload(&self, queue: &wgpu::Queue) {
        if !self.clips.is_empty() {
            queue.write_buffer(&self.buffer, 0, bytemuck::cast_slice(&self.clips));
        }
    }
}
