// Ported from three.js r186 (src/nodes/lighting/LightsNode.js light collection, src/nodes/accessors/Lights.js
// view-space light vectors, src/nodes/lighting/AmbientLightNode.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

//! Per-frame light packing (plan m10b A4/L5): validates the C# light records, caps them at
//! [`MAX_LIGHTS`] in traversal order, sums ambient lights into one irradiance term and buckets
//! the rest by kind (hemisphere, directional, point, spot) into a view-space uniform array whose
//! ranges the shaders loop over with dynamic counts.

use crate::abi::{
    RaviaThreeLight, FOG_EXP2, FOG_LINEAR, LIGHT_AMBIENT, LIGHT_DIRECTIONAL, LIGHT_HEMISPHERE,
    LIGHT_POINT, LIGHT_SPOT, MAX_LIGHTS,
};
use crate::scene::Mat4;
use crate::shadow_abi::Projection;

/// One light in the shaders' uniform array (WGSL `Light` in `lights.wgsl`), 80 B.
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq, bytemuck::Pod, bytemuck::Zeroable)]
pub struct GpuLight {
    /// Linear rgb × intensity.
    pub color: [f32; 4],
    /// View-space position (point, spot); w = distance.
    pub position: [f32; 4],
    /// View-space direction towards the light (directional, spot), world-space normalised light
    /// position (hemisphere); w = decay.
    pub direction: [f32; 4],
    /// Spot: x = cos(angle), y = cos(angle · (1 − penumbra)).
    pub cone: [f32; 4],
    /// Hemisphere ground colour × intensity.
    pub ground: [f32; 4],
}

/// Frame uniform (WGSL `Frame` in `common.wgsl`), 80 B.
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq, bytemuck::Pod, bytemuck::Zeroable)]
pub struct FrameUniform {
    /// Linear fog colour; w unused.
    pub fog_color: [f32; 4],
    /// x near, y far (linear); z density (exp2); w unused.
    pub fog_params: [f32; 4],
    /// rgb: summed ambient irradiance; w unused.
    pub ambient: [f32; 4],
    /// Exclusive ends of the hemisphere, directional, point and spot ranges in [`LightSet::lights`].
    pub ends: [u32; 4],
    /// x: fog kind (`FOG_*`); yzw unused.
    pub mode: [u32; 4],
}

/// Validated, bucketed lights of the last submit (vectors reused: no steady-state growth).
#[derive(Default)]
pub struct LightSet {
    /// View-space lights, bucketed hemisphere → directional → point → spot.
    pub lights: Vec<GpuLight>,
    /// Fog, ranges and ambient sum.
    pub uniform: FrameUniform,
    pub projections: Vec<Projection>,
    scratch: [Vec<GpuLight>; 4],
}

const fn bucket(kind: u32) -> Option<usize> {
    match kind {
        LIGHT_HEMISPHERE => Some(0),
        LIGHT_DIRECTIONAL => Some(1),
        LIGHT_POINT => Some(2),
        LIGHT_SPOT => Some(3),
        _ => None,
    }
}

fn finite(rec: &RaviaThreeLight) -> bool {
    [rec.color, rec.position, rec.direction, rec.cone, rec.ground]
        .iter()
        .flatten()
        .all(|v| v.is_finite())
}

/// Row `r` of `m · (v, w)` for a column-major 4×4 matrix (fused multiply-adds).
fn row(m: &Mat4, r: usize, v: [f32; 3], w: f32) -> f32 {
    m[r + 8].mul_add(
        v[2],
        m[r + 4].mul_add(v[1], m[r].mul_add(v[0], m[r + 12] * w)),
    )
}

/// `normalize(mat3(view) · d)` (r186 `transformDirection`); `None` for a zero result.
fn transform_direction(view: &Mat4, d: [f32; 3]) -> Option<[f32; 3]> {
    normalize([
        row(view, 0, d, 0.0),
        row(view, 1, d, 0.0),
        row(view, 2, d, 0.0),
    ])
}

fn normalize(v: [f32; 3]) -> Option<[f32; 3]> {
    let len = v[0].mul_add(v[0], v[1].mul_add(v[1], v[2] * v[2])).sqrt();
    (len > 0.0 && len.is_finite()).then(|| [v[0] / len, v[1] / len, v[2] / len])
}

fn transform_point(view: &Mat4, p: [f32; 3]) -> [f32; 3] {
    [
        row(view, 0, p, 1.0),
        row(view, 1, p, 1.0),
        row(view, 2, p, 1.0),
    ]
}

const fn xyz(v: [f32; 4]) -> [f32; 3] {
    [v[0], v[1], v[2]]
}

impl LightSet {
    /// Rebuilds the set from one frame's records. Returns the number of errors: one per invalid
    /// record (non-finite, unknown kind, non-zero `reserved`, zero direction) plus one when more
    /// than [`MAX_LIGHTS`] non-ambient lights were sent (the excess, in traversal order, is dropped).
    #[cfg(test)]
    pub fn build(
        &mut self,
        records: &[RaviaThreeLight],
        view: &Mat4,
        fog_kind: u32,
        fog_color: [f32; 4],
        fog_params: [f32; 4],
    ) -> u32 {
        self.collect(records, view, fog_kind, fog_color, fog_params, (&[], 0))
    }

    pub fn collect(
        &mut self,
        records: &[RaviaThreeLight],
        view: &Mat4,
        fog_kind: u32,
        fog_color: [f32; 4],
        fog_params: [f32; 4],
        (shadows, mode): (&[crate::abi::RaviaThreeShadow], u32),
    ) -> u32 {
        self.projections.clear();
        let mut errors = 0;
        let mut ambient = [0.0_f32; 3];
        let mut accepted = 0_usize;
        let mut overflow = false;
        for b in &mut self.scratch {
            b.clear();
        }
        for (ordinal, rec) in records.iter().enumerate() {
            if !finite(rec)
                || rec.reserved != 0
                || rec.flags & !3 != 0
                || (rec.flags == 0 && rec.shadow != -1)
                || (rec.flags != 0 && (rec.shadow < 0 || rec.kind < LIGHT_DIRECTIONAL))
            {
                errors += 1;
                continue;
            }
            if rec.kind == LIGHT_AMBIENT {
                for (a, c) in ambient.iter_mut().zip(rec.color) {
                    *a += c;
                }
                continue;
            }
            let Some(b) = bucket(rec.kind) else {
                errors += 1;
                continue;
            };
            if accepted == MAX_LIGHTS {
                overflow = true;
                continue;
            }
            let mut light = GpuLight {
                color: rec.color,
                cone: rec.cone,
                ground: rec.ground,
                ..GpuLight::default()
            };
            let direction = match rec.kind {
                LIGHT_HEMISPHERE => normalize(xyz(rec.direction)),
                LIGHT_DIRECTIONAL | LIGHT_SPOT => transform_direction(view, xyz(rec.direction)),
                _ => Some([0.0; 3]),
            };
            let Some(direction) = direction else {
                errors += 1;
                continue;
            };
            light.cone[2] = 0.0;
            if rec.flags != 0 {
                let Some(shadow) = shadows
                    .get(rec.shadow as usize)
                    .filter(|s| s.valid(rec, ordinal, mode))
                else {
                    errors += 1;
                    continue;
                };
                self.projections.push(Projection {
                    shadow: *shadow,
                    position: rec.position,
                    depth: rec.flags & 1 != 0,
                });
                light.cone[2] = self.projections.len() as f32;
            }
            light.direction = [direction[0], direction[1], direction[2], rec.direction[3]];
            if matches!(rec.kind, LIGHT_POINT | LIGHT_SPOT) {
                let p = transform_point(view, xyz(rec.position));
                light.position = [p[0], p[1], p[2], rec.position[3]];
            }
            self.scratch[b].push(light);
            accepted += 1;
        }
        errors += u32::from(overflow);
        self.lights.clear();
        let mut ends = [0_u32; 4];
        for (end, b) in ends.iter_mut().zip(&self.scratch) {
            self.lights.extend_from_slice(b);
            *end = self.lights.len() as u32;
        }
        let kind = if fog_kind == FOG_LINEAR || fog_kind == FOG_EXP2 {
            fog_kind
        } else {
            0
        };
        self.uniform = FrameUniform {
            fog_color,
            fog_params,
            ambient: [ambient[0], ambient[1], ambient[2], 0.0],
            ends,
            mode: [kind, mode, 0, 0],
        };
        errors
    }

    /// Capacity of the reused vectors (steady-state no-growth checks).
    pub fn capacity(&self) -> usize {
        self.lights.capacity()
            + self.projections.capacity()
            + self.scratch.iter().map(Vec::capacity).sum::<usize>()
    }
}
