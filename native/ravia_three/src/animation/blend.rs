//! Weighted sums of what several actions want for one property (r186 `PropertyMixer`).

use super::{RaviaThreeAnimAction, RaviaThreeAnimBinding, MIX_NUMBER, MIX_QUATERNION};

/// r186 `Quaternion.slerpFlat`.
pub fn slerp(from: [f64; 4], mut to: [f64; 4], t: f64) -> [f64; 4] {
    if from.map(f64::to_bits) == to.map(f64::to_bits) {
        return from;
    }
    let mut dot: f64 = from.iter().zip(&to).map(|(a, b)| a * b).sum();
    if dot < 0.0 {
        to = to.map(|v| -v);
        dot = -dot;
    }
    if dot < 0.9995 {
        let theta = dot.acos();
        let sin = theta.sin();
        let (a, b) = (((1.0 - t) * theta).sin() / sin, (t * theta).sin() / sin);
        return std::array::from_fn(|i| from[i].mul_add(a, to[i] * b));
    }
    let mut result: [f64; 4] = std::array::from_fn(|i| from[i].mul_add(1.0 - t, to[i] * t));
    normalize(&mut result);
    result
}

/// A quaternion of length 0 becomes the identity.
pub fn normalize(q: &mut [f64]) {
    let length = q.iter().map(|v| v * v).sum::<f64>().sqrt();
    if length == 0.0 {
        q.copy_from_slice(&[0.0, 0.0, 0.0, 1.0]);
    } else {
        for v in q {
            *v /= length;
        }
    }
}

fn multiply(a: [f64; 4], b: [f64; 4]) -> [f64; 4] {
    let ([ax, ay, az, aw], [bx, by, bz, bw]) = (a, b);
    [
        ax * bw + aw * bx + ay * bz - az * by,
        ay * bw + aw * by + az * bx - ax * bz,
        az * bw + aw * bz + ax * by - ay * bx,
        aw * bw - ax * bx - ay * by - az * bz,
    ]
}

fn four(values: &[f64]) -> [f64; 4] {
    std::array::from_fn(|i| values[i])
}

fn mix(kind: u32, to: &mut [f64], from: &[f64], t: f64) {
    match kind {
        MIX_NUMBER => {
            for (a, b) in to.iter_mut().zip(from) {
                *a = a.mul_add(1.0 - t, b * t);
            }
        }
        MIX_QUATERNION => to.copy_from_slice(&slerp(four(to), four(from), t)),
        _ if t >= 0.5 => to.copy_from_slice(from),
        _ => {}
    }
}

fn mix_additive(kind: u32, to: &mut [f64], from: &[f64], t: f64) {
    match kind {
        MIX_NUMBER => {
            for (a, b) in to.iter_mut().zip(from) {
                *a = b.mul_add(t, *a);
            }
        }
        MIX_QUATERNION => {
            let base = four(to);
            to.copy_from_slice(&slerp(base, multiply(base, four(from)), t));
        }
        _ => mix(kind, to, from, t),
    }
}

/// Adds one sampled track.
pub fn accumulate(
    binding: &mut RaviaThreeAnimBinding,
    action: &RaviaThreeAnimAction,
    source: &[f64],
    sum: &mut [f64],
    added: &mut [f64],
    original: &[f32],
) {
    if action.additive != 0 {
        if binding.additive == 0.0 {
            match binding.mix {
                MIX_NUMBER => added.fill(0.0),
                MIX_QUATERNION => added.copy_from_slice(&[0.0, 0.0, 0.0, 1.0]),
                _ => copy(added, original),
            }
        }
        mix_additive(binding.mix, added, source, action.weight);
        binding.additive += action.weight;
    } else if binding.weight == 0.0 {
        sum.copy_from_slice(source);
        binding.weight = action.weight;
    } else {
        binding.weight += action.weight;
        mix(binding.mix, sum, source, action.weight / binding.weight);
    }
}

/// Fills up with the original value when the weights do not reach 1, then puts the additive part on top.
pub fn finish(binding: &RaviaThreeAnimBinding, sum: &mut [f64], added: &[f64], original: &[f32]) {
    if binding.weight == 0.0 {
        copy(sum, original);
    } else if binding.weight < 1.0 {
        let t = 1.0 - binding.weight;
        match binding.mix {
            MIX_NUMBER => {
                for (a, b) in sum.iter_mut().zip(original) {
                    *a = a.mul_add(1.0 - t, f64::from(*b) * t);
                }
            }
            MIX_QUATERNION => {
                let original = std::array::from_fn(|i| f64::from(original[i]));
                sum.copy_from_slice(&slerp(four(sum), original, t));
            }
            _ if t >= 0.5 => copy(sum, original),
            _ => {}
        }
    }
    if binding.additive > 0.0 {
        mix_additive(binding.mix, sum, added, 1.0);
    }
}

fn copy(to: &mut [f64], from: &[f32]) {
    for (a, b) in to.iter_mut().zip(from) {
        *a = f64::from(*b);
    }
}
