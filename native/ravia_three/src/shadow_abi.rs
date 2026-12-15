//! ABI v4 shadow requests and validated, owned light projections.
use crate::abi::{RaviaThreeLight, LIGHT_POINT, LIGHT_SPOT};
use crate::resources::MAX_SLOTS;
use crate::scene::Mat4;

/// Projection data for one wire light. All unused faces and reserved words must be zero.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct RaviaThreeShadow {
    /// Original ordinal, including ambient lights.
    pub light_index: u32,
    /// Requested width of one face.
    pub width: u32,
    /// Requested height of one face.
    pub height: u32,
    /// Texture slot, or `u32::MAX`.
    pub map_slot: u32,
    /// Depth bias.
    pub bias: f32,
    /// Offset along receiver normal.
    pub normal_bias: f32,
    /// Filter radius.
    pub radius: f32,
    /// Shadow strength.
    pub intensity: f32,
    /// Light camera near plane.
    pub near: f32,
    /// Light camera far plane.
    pub far: f32,
    /// VSM taps per axis.
    pub blur_samples: u32,
    /// Six for point lights, one otherwise.
    pub face_count: u32,
    /// Must be zero.
    pub reserved: [u32; 4],
    /// World to light clip matrices.
    pub matrices: [Mat4; 6],
}

#[derive(Clone, Copy, Debug)]
pub struct Projection {
    pub shadow: RaviaThreeShadow,
    pub position: [f32; 4],
    pub depth: bool,
}

impl RaviaThreeShadow {
    pub(crate) fn valid(&self, l: &RaviaThreeLight, ordinal: usize, mode: u32) -> bool {
        let point = l.kind == LIGHT_POINT;
        let has_map = l.flags & 2 != 0;
        self.light_index as usize == ordinal
            && self.reserved == [0; 4]
            && (l.flags & 1 == 0 || mode != 0)
            && (if has_map {
                l.kind == LIGHT_SPOT && self.map_slot < MAX_SLOTS
            } else {
                self.map_slot == u32::MAX
            })
            && (1..=16384).contains(&self.width)
            && (1..=16384).contains(&self.height)
            && (!point || self.width == self.height)
            && self.bias.is_finite()
            && self.normal_bias.is_finite()
            && (0.0..=64.0).contains(&self.radius)
            && (0.0..=1.0).contains(&self.intensity)
            && self.near >= 0.0
            && (self.near > 0.0 || l.kind == crate::abi::LIGHT_DIRECTIONAL)
            && self.far.is_finite()
            && self.far > self.near
            && (1..=64).contains(&self.blur_samples)
            && self.face_count == if point { 6 } else { 1 }
            && self.matrices.iter().enumerate().all(|(i, m)| {
                if i < self.face_count as usize {
                    inverse(m).is_some()
                } else {
                    m.iter().all(|x| *x == 0.0)
                }
            })
    }
}

/// Gauss-Jordan with partial pivoting. Elimination acts on columns of the original
/// matrix and the identity together, so both remain column-major.
pub fn inverse(m: &Mat4) -> Option<Mat4> {
    if !m.iter().all(|v| v.is_finite()) {
        return None;
    }
    let mut a = m.map(f64::from);
    let scale = a.iter().fold(0.0_f64, |v, x| v.max(x.abs()));
    let mut b = [0.0; 16];
    for i in 0..4 {
        b[5 * i] = 1.0;
    }
    for i in 0..4 {
        let mut pivot = i;
        for j in i + 1..4 {
            if a[j * 4 + i].abs() > a[pivot * 4 + i].abs() {
                pivot = j;
            }
        }
        let divisor = a[pivot * 4 + i];
        if divisor.abs() <= scale * 16.0 * f64::EPSILON {
            return None;
        }
        for k in 0..4 {
            a.swap(i * 4 + k, pivot * 4 + k);
            b.swap(i * 4 + k, pivot * 4 + k);
            a[i * 4 + k] /= divisor;
            b[i * 4 + k] /= divisor;
        }
        for j in 0..4 {
            if j == i {
                continue;
            }
            let f = a[j * 4 + i];
            for k in 0..4 {
                a[j * 4 + k] -= f * a[i * 4 + k];
                b[j * 4 + k] -= f * b[i * 4 + k];
            }
        }
    }
    let result = b.map(|x| x as f32);
    result.iter().all(|v| v.is_finite()).then_some(result)
}
