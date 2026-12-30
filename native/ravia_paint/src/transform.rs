//! Hierarchical 2D affine transform & single-pass opacity/rotation/shear packing shared by
//! `ravia_gpu` and `ravia_software`.
//!
//! Keeps GPU `PrimitiveInstance` at `80` bytes by packing `inv_opacity_u16` (`bits 0..=15`)
//! and either:
//! - `bit 31 == 0`: 15-bit rigid rotation `rot_u15` (`bits 16..=30`, quantized over `32768` so
//!   `0°/45°/90°/180°/270°` remain bit-exact at `0/4096/8192/16384/24576`), OR
//! - `bit 31 == 1`: 1-based affine matrix slot (`1..=255` in `bits 16..=30`) indexing
//!   `FrameExtrasUniform.affines` for arbitrary nested non-uniform scale + rotation shear and
//!   negative-determinant reflection flips.

use std::f32::consts::TAU;

use ravia_frame::abi::{LayoutBox, ValidatedFramePacket};
use ravia_frame::abi_visual::VisualEffect;
use ravia_geometry::snap::{snap_rect, PhysicalRect};

/// Bit 31 inside `PrimitiveInstance.packed_colors[3]` selecting `FrameExtrasUniform.affines[slot - 1]`.
pub const PACKED_FX_AFFINE_FLAG: u32 = 1 << 31;

/// Full 2D affine transform in **physical pixels** (`[a, b, tx; c, d, ty]`) with an axis-aligned
/// fast path (`is_identity`, `is_axis_aligned`).
#[derive(Copy, Clone, Debug, PartialEq)]
pub struct Transform2D {
    /// Linear matrix entry `(0, 0)` (X scale / cosine).
    pub a: f32,
    /// Linear matrix entry `(0, 1)` (X shear / `-sin`).
    pub b: f32,
    /// Linear matrix entry `(1, 0)` (Y shear / `sin`).
    pub c: f32,
    /// Linear matrix entry `(1, 1)` (Y scale / cosine).
    pub d: f32,
    /// Physical X translation.
    pub tx: f32,
    /// Physical Y translation.
    pub ty: f32,
}

impl Transform2D {
    /// Identity 2D affine transform.
    pub const IDENTITY: Self = Self {
        a: 1.0,
        b: 0.0,
        c: 0.0,
        d: 1.0,
        tx: 0.0,
        ty: 0.0,
    };

    /// Returns `true` when this transform is within `1e-6` of [`Self::IDENTITY`].
    #[inline]
    #[must_use]
    pub fn is_identity(self) -> bool {
        (self.a - 1.0).abs() <= 1e-6
            && self.b.abs() <= 1e-6
            && self.c.abs() <= 1e-6
            && (self.d - 1.0).abs() <= 1e-6
            && self.tx.abs() <= 1e-6
            && self.ty.abs() <= 1e-6
    }

    /// Returns `true` when there is no rotation, shear, or negative-scale reflection.
    #[inline]
    #[must_use]
    pub fn is_axis_aligned(self) -> bool {
        self.b.abs() <= 1e-6 && self.c.abs() <= 1e-6 && self.a >= -1e-6 && self.d >= -1e-6
    }

    /// Returns the horizontal column scale magnitude.
    #[inline]
    #[must_use]
    pub fn scale_x(self) -> f32 {
        if self.is_axis_aligned() {
            self.a.abs()
        } else {
            self.a.hypot(self.c)
        }
    }

    /// Returns the vertical column scale magnitude.
    #[inline]
    #[must_use]
    pub fn scale_y(self) -> f32 {
        if self.is_axis_aligned() {
            self.d.abs()
        } else {
            self.b.hypot(self.d)
        }
    }

    /// Returns the smaller of horizontal and vertical scale magnitudes.
    #[inline]
    #[must_use]
    pub fn uniform_scale(self) -> f32 {
        self.scale_x().min(self.scale_y())
    }

    /// Returns the rigid rotation angle in radians (`0.0` when axis-aligned).
    #[inline]
    #[must_use]
    pub fn rotation_radians(self) -> f32 {
        if self.is_axis_aligned() {
            0.0
        } else {
            self.c.atan2(self.a)
        }
    }

    /// Returns `true` when either axis or determinant has collapsed to near zero.
    #[inline]
    #[must_use]
    pub fn is_collapsed(self) -> bool {
        let det = self.a.mul_add(self.d, -(self.b * self.c));
        self.scale_x() <= 1e-5 || self.scale_y() <= 1e-5 || det.abs() <= 1e-8
    }

    /// Returns `true` when the linear 2×2 matrix has non-orthogonal shear (`a*b + c*d != 0`)
    /// or negative-scale reflection (`det < 0`, `a < 0`, or `d < 0` when axis-aligned).
    #[inline]
    #[must_use]
    pub fn is_sheared_or_flipped(self) -> bool {
        if self.is_axis_aligned() {
            return false;
        }
        let det = self.a.mul_add(self.d, -(self.b * self.c));
        if det < 0.0 {
            return true;
        }
        let dot = self.a.mul_add(self.b, self.c * self.d);
        let scale_prod = self.scale_x() * self.scale_y();
        dot.abs() > 1e-4 * scale_prod.max(1e-6)
    }

    /// Returns the raw linear 2×2 matrix `[a, b, c, d]` for GPU affine uniform storage.
    #[inline]
    #[must_use]
    pub const fn linear_matrix(self) -> [f32; 4] {
        [self.a, self.b, self.c, self.d]
    }

    /// Returns the inverse linear 2×2 matrix `[inv_a, inv_b, inv_c, inv_d]` (identity if singular).
    #[inline]
    #[must_use]
    pub fn inverse_linear_matrix(self) -> [f32; 4] {
        let det = self.a.mul_add(self.d, -(self.b * self.c));
        if det.abs() < 1e-6 || !det.is_finite() {
            return [1.0, 0.0, 0.0, 1.0];
        }
        let inv = 1.0 / det;
        [self.d * inv, -self.b * inv, -self.c * inv, self.a * inv]
    }

    /// Returns the smaller column scale magnitude of the 2×2 linear transform.
    #[inline]
    #[must_use]
    pub fn min_axis_scale(self) -> f32 {
        self.scale_x().min(self.scale_y())
    }

    /// Maps physical point `(x, y)` through this affine transform.
    #[inline]
    #[must_use]
    pub const fn transform_point(self, x: f32, y: f32) -> [f32; 2] {
        [
            self.a.mul_add(x, self.b.mul_add(y, self.tx)),
            self.c.mul_add(x, self.d.mul_add(y, self.ty)),
        ]
    }

    /// Composes `self * other` (`other` applied first, then `self`).
    #[inline]
    #[must_use]
    pub const fn concat(self, other: Self) -> Self {
        Self {
            a: self.a.mul_add(other.a, self.b * other.c),
            b: self.a.mul_add(other.b, self.b * other.d),
            c: self.c.mul_add(other.a, self.d * other.c),
            d: self.c.mul_add(other.b, self.d * other.d),
            tx: self.a.mul_add(other.tx, self.b.mul_add(other.ty, self.tx)),
            ty: self.c.mul_add(other.tx, self.d.mul_add(other.ty, self.ty)),
        }
    }

    /// Composes a node's optional [`VisualEffect`] anchored at `layout_box` (converted to physical px
    /// by `dpi_scale`) onto `self`, returning `(next_transform, next_opacity)`.
    #[inline]
    #[must_use]
    pub fn compose_visual_effect(
        self,
        parent_opacity: f32,
        effect: &VisualEffect,
        layout_box: &LayoutBox,
        dpi_scale: f32,
    ) -> (Self, f32) {
        let sx = sanitize_scale(effect.scale_x);
        let sy = sanitize_scale(effect.scale_y);
        let shift_x = sanitize_finite(effect.translate_x) * dpi_scale;
        let shift_y = sanitize_finite(effect.translate_y) * dpi_scale;
        let opacity = sanitize_opacity(effect.opacity);
        let rot = sanitize_finite(effect.rotation_radians);
        let ox = sanitize_origin(effect.origin_x);
        let oy = sanitize_origin(effect.origin_y);

        let next_opacity = parent_opacity * opacity;

        let is_local_geom_identity = (sx - 1.0).abs() <= 1e-6
            && (sy - 1.0).abs() <= 1e-6
            && shift_x.abs() <= 1e-6
            && shift_y.abs() <= 1e-6
            && rot.abs() <= 1e-6;
        if is_local_geom_identity {
            return (self, next_opacity);
        }

        let px = ox.mul_add(layout_box.width, layout_box.x) * dpi_scale;
        let py = oy.mul_add(layout_box.height, layout_box.y) * dpi_scale;

        let local = if rot.abs() <= 1e-6 {
            // Fast axis-aligned local transform: T(pivot + translate) * S(sx, sy) * T(-pivot)
            Self {
                a: sx,
                b: 0.0,
                c: 0.0,
                d: sy,
                tx: px.mul_add(1.0 - sx, shift_x),
                ty: py.mul_add(1.0 - sy, shift_y),
            }
        } else {
            // T(pivot + translate) * R(rot) * S(sx, sy) * T(-pivot)
            let (sin_r, cos_r) = rot.sin_cos();
            let a = cos_r * sx;
            let b = -sin_r * sy;
            let c = sin_r * sx;
            let d = cos_r * sy;
            Self {
                a,
                b,
                c,
                d,
                tx: px + shift_x - a.mul_add(px, b * py),
                ty: py + shift_y - c.mul_add(px, d * py),
            }
        };

        (self.concat(local), next_opacity)
    }

    /// Maps an untransformed physical rect (`x, y, w, h`) into a transformed instance rect
    /// (`[x, y, w, h]` centered at the transformed center with scaled width/height) and its
    /// conservative screen-space AABB (`[min_x, min_y, max_x, max_y]`).
    #[inline]
    #[must_use]
    pub fn map_physical_rect(self, phys: PhysicalRect) -> (PhysicalRect, [f32; 4]) {
        if self.is_identity() {
            return (
                phys,
                [phys.x, phys.y, phys.x + phys.width, phys.y + phys.height],
            );
        }

        if self.is_axis_aligned() {
            let x = self.a.mul_add(phys.x, self.tx);
            let y = self.d.mul_add(phys.y, self.ty);
            let w = (phys.width * self.a).abs();
            let h = (phys.height * self.d).abs();
            let mapped = PhysicalRect {
                x,
                y,
                width: w,
                height: h,
            };
            return (mapped, [x, y, x + w, y + h]);
        }

        // Transform the center and all 4 corners for conservative AABB culling, while preserving
        // the unrotated scaled rect dimensions around the transformed center for vertex rotation.
        let cx = phys.width.mul_add(0.5, phys.x);
        let cy = phys.height.mul_add(0.5, phys.y);
        let [tcx, tcy] = self.transform_point(cx, cy);
        let sw = phys.width * self.scale_x();
        let sh = phys.height * self.scale_y();
        let mapped = PhysicalRect {
            x: sw.mul_add(-0.5, tcx),
            y: sh.mul_add(-0.5, tcy),
            width: sw,
            height: sh,
        };

        let p0 = self.transform_point(phys.x, phys.y);
        let p1 = self.transform_point(phys.x + phys.width, phys.y);
        let p2 = self.transform_point(phys.x, phys.y + phys.height);
        let p3 = self.transform_point(phys.x + phys.width, phys.y + phys.height);
        let min_x = p0[0].min(p1[0]).min(p2[0]).min(p3[0]);
        let min_y = p0[1].min(p1[1]).min(p2[1]).min(p3[1]);
        let max_x = p0[0].max(p1[0]).max(p2[0]).max(p3[0]);
        let max_y = p0[1].max(p1[1]).max(p2[1]).max(p3[1]);

        (mapped, [min_x, min_y, max_x, max_y])
    }

    /// Maps an untransformed physical rect (`x, y, w, h`) into a GPU instance rect and its
    /// conservative screen-space AABB (`[min_x, min_y, max_x, max_y]`).
    ///
    /// When `use_affine == true` (sheared or negative-scale flipped), the returned instance rect
    /// preserves **unscaled local** physical dimensions `(w, h)` centered at the transformed center
    /// `[tcx, tcy]` so `vs_main` applies the full 2×2 linear matrix `[a, b; c, d]` once without
    /// double-scaling.
    #[inline]
    #[must_use]
    pub fn map_physical_rect_for_gpu(
        self,
        phys: PhysicalRect,
        use_affine: bool,
    ) -> (PhysicalRect, [f32; 4]) {
        if !use_affine {
            return self.map_physical_rect(phys);
        }

        let cx = phys.width.mul_add(0.5, phys.x);
        let cy = phys.height.mul_add(0.5, phys.y);
        let [tcx, tcy] = self.transform_point(cx, cy);
        let mapped = PhysicalRect {
            x: phys.width.mul_add(-0.5, tcx),
            y: phys.height.mul_add(-0.5, tcy),
            width: phys.width,
            height: phys.height,
        };

        let p0 = self.transform_point(phys.x, phys.y);
        let p1 = self.transform_point(phys.x + phys.width, phys.y);
        let p2 = self.transform_point(phys.x, phys.y + phys.height);
        let p3 = self.transform_point(phys.x + phys.width, phys.y + phys.height);
        let min_x = p0[0].min(p1[0]).min(p2[0]).min(p3[0]);
        let min_y = p0[1].min(p1[1]).min(p2[1]).min(p3[1]);
        let max_x = p0[0].max(p1[0]).max(p2[0]).max(p3[0]);
        let max_y = p0[1].max(p1[1]).max(p2[1]).max(p3[1]);

        (mapped, [min_x, min_y, max_x, max_y])
    }

    /// Maps an untransformed `[x, y, w, h]` physical rect into instance `[x, y, w, h]` coordinates,
    /// honoring the `use_affine` unscaled-local convention when `bit 31` is active.
    #[inline]
    #[must_use]
    pub fn map_rect_array_for_gpu(self, rect: [f32; 4], use_affine: bool) -> [f32; 4] {
        let (mapped, _) = self.map_physical_rect_for_gpu(
            PhysicalRect {
                x: rect[0],
                y: rect[1],
                width: rect[2],
                height: rect[3],
            },
            use_affine,
        );
        [mapped.x, mapped.y, mapped.width, mapped.height]
    }
}

/// Resolves the optional [`VisualEffect`] attached to `node_index` inside `packet`.
#[inline]
#[must_use]
pub fn node_visual_effect<'a>(
    packet: &'a ValidatedFramePacket<'a>,
    node_index: usize,
) -> Option<&'a VisualEffect> {
    let idx = packet.nodes[node_index].style.visual_effect_index() as usize;
    if idx == 0 {
        None
    } else {
        packet.visual_effects.get(idx - 1)
    }
}

/// Computes physical snapped (or un-snapped during motion) rect for `layout_box` and maps it
/// through `transform`, honoring the `use_affine` unscaled-local convention.
#[inline]
#[must_use]
pub fn map_layout_box_for_gpu(
    layout_box: &LayoutBox,
    dpi_scale: f32,
    no_snap: bool,
    transform: Transform2D,
    use_affine: bool,
) -> (PhysicalRect, [f32; 4]) {
    let effective_no_snap = no_snap || !transform.is_identity();
    let local_phys = snap_rect(layout_box, dpi_scale, effective_no_snap);
    transform.map_physical_rect_for_gpu(local_phys, use_affine)
}

/// Packs `opacity` (`[0, 1]`) and 15-bit rigid `rotation_radians` (`[0, 2π)`) into
/// `PrimitiveInstance.packed_colors[3]` (`bit 31 == 0`).
///
/// - Bits `0..=15`: `inv_opacity_u16 = round((1 - opacity) * 65535)` so `0` = `opacity 1.0`.
/// - Bits `16..=30`: `rot_u15 = round((angle_mod_2pi / 2π) * 32768) & 0x7FFF` so `0` = `0°`,
///   `4096` = `45°`, `8192` = `90°`, `16384` = `180°`, `24576` = `270°` (all bit-exact).
#[inline]
#[must_use]
pub fn pack_opacity_and_rotation(opacity: f32, rotation_radians: f32) -> u32 {
    let clamped_op = sanitize_opacity(opacity);
    let inv_op_u16 = ((1.0 - clamped_op) * 65535.0).round().clamp(0.0, 65535.0) as u32;
    let rot_u15 = if rotation_radians.is_finite() && rotation_radians.abs() > 1e-6 {
        let wrapped = rotation_radians.rem_euclid(TAU);
        (((wrapped / TAU) * 32768.0).round() as u32) & 0x7FFF
    } else {
        0
    };
    inv_op_u16 | (rot_u15 << 16)
}

/// Packs `opacity` (`[0, 1]`) and a 1-based `FrameExtrasUniform.affines` slot (`1..=255`) with
/// `bit 31 == 1` into `PrimitiveInstance.packed_colors[3]`.
#[inline]
#[must_use]
pub fn pack_opacity_and_affine_slot(opacity: f32, affine_slot_one_based: u32) -> u32 {
    let clamped_op = sanitize_opacity(opacity);
    let inv_op_u16 = ((1.0 - clamped_op) * 65535.0).round().clamp(0.0, 65535.0) as u32;
    inv_op_u16 | ((affine_slot_one_based & 0x7FFF) << 16) | PACKED_FX_AFFINE_FLAG
}

/// Replaces the opacity low 16 bits of an existing `packed_fx` word while preserving its rotation
/// (`bit 31 == 0`) or affine slot (`bit 31 == 1`).
#[inline]
#[must_use]
pub fn pack_opacity_with_transform_bits(opacity: f32, packed_transform_bits: u32) -> u32 {
    let clamped_op = sanitize_opacity(opacity);
    let inv_op_u16 = ((1.0 - clamped_op) * 65535.0).round().clamp(0.0, 65535.0) as u32;
    inv_op_u16 | (packed_transform_bits & 0xFFFF_0000)
}

/// Checks whether an axis-aligned bounding box `[min_x, min_y, max_x, max_y]` intersects `clip`.
#[inline]
#[must_use]
pub fn aabb_intersects_clip(aabb: [f32; 4], clip: [f32; 4]) -> bool {
    aabb[0] < clip[2] && aabb[2] > clip[0] && aabb[1] < clip[3] && aabb[3] > clip[1]
}

#[inline]
const fn sanitize_finite(v: f32) -> f32 {
    if v.is_finite() {
        v
    } else {
        0.0
    }
}

#[inline]
const fn sanitize_scale(v: f32) -> f32 {
    if v.is_finite() {
        v
    } else {
        1.0
    }
}

#[inline]
const fn sanitize_opacity(v: f32) -> f32 {
    if v.is_finite() {
        v.clamp(0.0, 1.0)
    } else {
        1.0
    }
}

#[inline]
const fn sanitize_origin(v: f32) -> f32 {
    if v.is_finite() {
        v
    } else {
        0.5
    }
}
