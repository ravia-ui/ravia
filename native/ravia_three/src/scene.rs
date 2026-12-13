// Ported from three.js r186 (src/renderers/common/RenderList.js, src/math/Frustum.js,
// src/math/Plane.js, src/renderers/common/Renderer.js `_projectObject` z key), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

//! Frustum culling, clip-space sort keys and the r186 painter sorts (plan B4).

use std::cmp::Ordering;

/// Column-major 4×4 matrix (three.js `Matrix4.elements`).
pub type Mat4 = [f32; 16];

/// Returns `a × b` (three.js `Matrix4.multiplyMatrices(a, b)`).
#[must_use]
pub fn mul(a: &Mat4, b: &Mat4) -> Mat4 {
    let mut out = [0.0f32; 16];
    for col in 0..4 {
        for row in 0..4 {
            let mut sum = 0.0f32;
            for k in 0..4 {
                sum = a[k * 4 + row].mul_add(b[col * 4 + k], sum);
            }
            out[col * 4 + row] = sum;
        }
    }
    out
}

/// Returns `m × (x, y, z, 1)` (three.js `Vector4.applyMatrix4` with `w = 1`).
#[must_use]
pub fn transform_point4(m: &Mat4, p: [f32; 3]) -> [f32; 4] {
    let mut out = [0.0f32; 4];
    for (row, o) in out.iter_mut().enumerate() {
        *o = m[row].mul_add(
            p[0],
            m[4 + row].mul_add(p[1], m[8 + row].mul_add(p[2], m[12 + row])),
        );
    }
    out
}

/// Inverse-transpose of the upper 3×3 of `m`, as three padded columns (WGSL `mat3x3<f32>`).
/// A singular matrix yields zeros (three.js `Matrix3.invert` returns the zero matrix).
#[must_use]
#[allow(clippy::many_single_char_names)] // textbook cofactor names a..i
pub fn normal_matrix(m: &Mat4) -> [[f32; 4]; 3] {
    let (a, b, c) = (f64::from(m[0]), f64::from(m[1]), f64::from(m[2]));
    let (d, e, f) = (f64::from(m[4]), f64::from(m[5]), f64::from(m[6]));
    let (g, h, i) = (f64::from(m[8]), f64::from(m[9]), f64::from(m[10]));
    // Columns of the 3×3: c0 = (a, b, c), c1 = (d, e, f), c2 = (g, h, i).
    let co00 = e.mul_add(i, -(f * h));
    let co01 = f.mul_add(g, -(d * i));
    let co02 = d.mul_add(h, -(e * g));
    let det = a.mul_add(co00, b.mul_add(co01, c * co02));
    if det == 0.0 || !det.is_finite() {
        return [[0.0; 4]; 3];
    }
    let inv = 1.0 / det;
    // inverse-transpose = cofactor matrix / det. Column j of the result holds the cofactors of
    // column j of the input.
    let c0 = [co00, co01, co02];
    let c1 = [
        c.mul_add(h, -(b * i)),
        a.mul_add(i, -(c * g)),
        b.mul_add(g, -(a * h)),
    ];
    let c2 = [
        b.mul_add(f, -(c * e)),
        c.mul_add(d, -(a * f)),
        a.mul_add(e, -(b * d)),
    ];
    let col = |v: [f64; 3]| {
        [
            (v[0] * inv) as f32,
            (v[1] * inv) as f32,
            (v[2] * inv) as f32,
            0.0,
        ]
    };
    [col(c0), col(c1), col(c2)]
}

/// Six normalized planes `(nx, ny, nz, constant)` (three.js `Frustum`, WebGPU clip space).
#[derive(Copy, Clone, Debug, Default, PartialEq)]
pub struct Frustum {
    planes: [[f32; 4]; 6],
}

impl Frustum {
    /// three.js `Frustum.setFromProjectionMatrix(m, WebGPUCoordinateSystem, false)`.
    #[must_use]
    pub fn from_projection(m: &Mat4) -> Self {
        let row = |r: usize| [m[r], m[4 + r], m[8 + r], m[12 + r]];
        let (r0, r1, r2, r3) = (row(0), row(1), row(2), row(3));
        let sub = |a: [f32; 4], b: [f32; 4]| [a[0] - b[0], a[1] - b[1], a[2] - b[2], a[3] - b[3]];
        let add = |a: [f32; 4], b: [f32; 4]| [a[0] + b[0], a[1] + b[1], a[2] + b[2], a[3] + b[3]];
        let planes = [
            sub(r3, r0),
            add(r3, r0),
            add(r3, r1),
            sub(r3, r1),
            sub(r3, r2), // far
            r2,          // near (WebGPU: z in [0, 1])
        ]
        .map(normalize_plane);
        Self { planes }
    }

    /// three.js `Frustum.intersectsSphere`.
    #[must_use]
    pub fn intersects_sphere(&self, sphere: [f32; 4]) -> bool {
        let negative_radius = -sphere[3];
        self.planes.iter().all(|p| {
            let distance =
                p[0].mul_add(sphere[0], p[1].mul_add(sphere[1], p[2] * sphere[2])) + p[3];
            distance >= negative_radius
        })
    }
}

/// three.js `Plane.normalize` (normal and constant divided by the normal's length).
fn normalize_plane(p: [f32; 4]) -> [f32; 4] {
    let len = p[2].mul_add(p[2], p[0].mul_add(p[0], p[1] * p[1])).sqrt();
    if len == 0.0 {
        return p;
    }
    let inv = 1.0 / len;
    [p[0] * inv, p[1] * inv, p[2] * inv, p[3] * inv]
}

/// One render-list entry (three.js render item fields that drive sorting).
#[derive(Copy, Clone, Debug, Default, PartialEq)]
pub struct SortEntry {
    /// `groupOrder`.
    pub group_order: i32,
    /// `object.renderOrder`.
    pub render_order: i32,
    /// Clip-space z of the bounding-sphere centre (no perspective divide).
    pub z: f32,
    /// `object.id`.
    pub id: u32,
    /// Push order; makes `sort_unstable_by` behave like JavaScript's stable sort.
    pub seq: u32,
    /// Index of the draw item this entry refers to.
    pub item: u32,
}

/// Clip-space sort key: `(proj × view × (centre, 1)).z` (r186 `Renderer._projectObject`), with
/// non-finite results mapped to `0` so the sort order stays total.
#[must_use]
pub fn clip_z(proj_view: &Mat4, centre: [f32; 3]) -> f32 {
    let z = transform_point4(proj_view, centre)[2];
    if z.is_nan() {
        0.0
    } else {
        z
    }
}

/// JavaScript `a.z !== b.z` semantics (`-0 == +0`) on a total order.
#[allow(clippy::float_cmp)] // exact JavaScript `!==` semantics
fn cmp_z(a: f32, b: f32) -> Ordering {
    if a == b {
        Ordering::Equal
    } else {
        a.total_cmp(&b)
    }
}

fn prefix(a: &SortEntry, b: &SortEntry) -> Ordering {
    a.group_order
        .cmp(&b.group_order)
        .then(a.render_order.cmp(&b.render_order))
}

/// r186 `painterSortStable`: groupOrder, renderOrder, z ascending, id (stable).
pub fn painter_sort_stable(list: &mut [SortEntry]) {
    list.sort_unstable_by(|a, b| {
        prefix(a, b)
            .then(cmp_z(a.z, b.z))
            .then(a.id.cmp(&b.id))
            .then(a.seq.cmp(&b.seq))
    });
}

/// r186 `reversePainterSortStable`: groupOrder, renderOrder, z descending, id (stable).
pub fn reverse_painter_sort_stable(list: &mut [SortEntry]) {
    list.sort_unstable_by(|a, b| {
        prefix(a, b)
            .then(cmp_z(b.z, a.z))
            .then(a.id.cmp(&b.id))
            .then(a.seq.cmp(&b.seq))
    });
}
