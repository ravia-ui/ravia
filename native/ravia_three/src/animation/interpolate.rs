//! Values of one track at one time.

use super::blend::slerp;
use super::{CUBIC_SPLINE, LINEAR, SLERP, SMOOTH, WRAP_AROUND, ZERO_SLOPE};

/// How a smooth curve goes on before its first and after its last key.
pub struct Endings {
    pub start: u32,
    pub end: u32,
}

/// The first key after `t`: 0 before the first one, `times.len()` from the last one on.
fn find(times: &[f32], t: f64, cursor: &mut u32) -> usize {
    let after = |i: usize| t < f64::from(times[i]);
    let fits = |i: usize| (i == 0 || !after(i - 1)) && (i == times.len() || after(i));
    let hint = (*cursor as usize).min(times.len());
    let found = if fits(hint) {
        hint
    } else if hint < times.len() && fits(hint + 1) {
        hint + 1
    } else {
        times.partition_point(|&key| t >= f64::from(key))
    };
    *cursor = found as u32;
    found
}

/// Writes the value at `t` to `result`.
pub fn sample(
    interpolation: u32,
    times: &[f32],
    values: &[f32],
    t: f64,
    endings: &Endings,
    cursor: &mut u32,
    result: &mut [f64],
) {
    let size = result.len();
    let next = find(times, t, cursor);
    let spline = interpolation == CUBIC_SPLINE;
    if next == 0 || next == times.len() || !matches!(interpolation, LINEAR..=SLERP) {
        let key = next.saturating_sub(1);
        let start = if spline {
            key * size * 3 + size
        } else {
            key * size
        };
        for (r, v) in result.iter_mut().zip(&values[start..]) {
            *r = f64::from(*v);
        }
        return;
    }
    let (t0, t1) = (f64::from(times[next - 1]), f64::from(times[next]));
    let p = (t - t0) / (t1 - t0);
    match interpolation {
        SMOOTH => smooth(times, values, next, p, endings, result),
        CUBIC_SPLINE => cubic_spline(values, next, p, t1 - t0, result),
        SLERP => {
            let key = |k: usize| std::array::from_fn(|i| f64::from(values[k * 4 + i]));
            result.copy_from_slice(&slerp(key(next - 1), key(next), p));
        }
        _ => {
            let (a, b) = (&values[(next - 1) * size..], &values[next * size..]);
            for ((r, a), b) in result.iter_mut().zip(a).zip(b) {
                *r = f64::from(*a).mul_add(1.0 - p, f64::from(*b) * p);
            }
        }
    }
}

/// r186 `CubicInterpolant`.
fn smooth(
    times: &[f32],
    values: &[f32],
    next: usize,
    p: f64,
    endings: &Endings,
    result: &mut [f64],
) {
    let size = result.len();
    let at = |i: usize| f64::from(times[i]);
    let (t0, t1, last) = (at(next - 1), at(next), times.len() - 1);
    let (before, t_before) = if next >= 2 {
        (next - 2, at(next - 2))
    } else {
        match endings.start {
            ZERO_SLOPE => (next, 2.0f64.mul_add(t0, -t1)),
            WRAP_AROUND => (last - 1, t0 + at(last - 1) - at(last)),
            _ => (next, t1),
        }
    };
    let (after, t_after) = if next < last {
        (next + 1, at(next + 1))
    } else {
        match endings.end {
            ZERO_SLOPE => (next, 2.0f64.mul_add(t1, -t0)),
            WRAP_AROUND => (1, t1 + at(1) - at(0)),
            _ => (next - 1, t0),
        }
    };
    let half = (t1 - t0) * 0.5;
    let (w_before, w_after) = (half / (t0 - t_before), half / (t_after - t1));
    let (pp, ppp) = (p * p, p * p * p);
    let weights = [
        (before, w_before * (2.0f64.mul_add(pp, -ppp) - p)),
        (
            next - 1,
            (1.0 + w_before) * ppp
                + 2.0f64.mul_add(-w_before, -1.5) * pp
                + (w_before - 0.5) * p
                + 1.0,
        ),
        (
            next,
            0.5f64.mul_add(p, (-1.0 - w_after).mul_add(ppp, (1.5 + w_after) * pp)),
        ),
        (after, w_after * (ppp - pp)),
    ];
    for (i, r) in result.iter_mut().enumerate() {
        *r = weights
            .iter()
            .map(|&(key, w)| w * f64::from(values[key * size + i]))
            .sum();
    }
}

/// glTF `CUBICSPLINE`.
fn cubic_spline(values: &[f32], next: usize, p: f64, duration: f64, result: &mut [f64]) {
    let size = result.len();
    let (first, second) = ((next - 1) * size * 3, next * size * 3);
    let (pp, ppp) = (p * p, p * p * p);
    let s2 = 3.0f64.mul_add(pp, -2.0 * ppp);
    let s3 = ppp - pp;
    let (s0, s1) = (1.0 - s2, s3 - pp + p);
    let at = |i: usize| f64::from(values[i]);
    for (i, r) in result.iter_mut().enumerate() {
        let (start, leaving) = (at(first + size + i), at(first + size * 2 + i) * duration);
        let (end, arriving) = (at(second + size + i), at(second + i) * duration);
        *r = s0 * start + s1 * leaving + s2 * end + s3 * arriving;
    }
}
