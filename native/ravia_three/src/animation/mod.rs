//! Keyframe interpolation and blending for `AnimationMixer` (plan m10e §5.2).
//!
//! Ported from three.js r186 (`src/animation/PropertyMixer.js`, `src/math/interpolants`), MIT License,
//! Copyright © 2010-2026 three.js authors. See `src/Ravia.Three/THIRD-PARTY-NOTICES.md`.
//!
//! C# advances clocks, loops and fades and passes tables that it owns; nothing is kept here between calls.

#![allow(clippy::suboptimal_flops)] // the formulas read as in r186

mod blend;
mod interpolate;
#[cfg(test)]
mod tests;

use blend::{accumulate, finish};
use interpolate::{sample, Endings};
use std::mem::offset_of;

/// Version of the four records below.
pub const ANIMATION_VERSION: u32 = 1;

/// Holds the value of the last key.
pub const STEP: u32 = 0;
/// Straight line between two keys.
pub const LINEAR: u32 = 1;
/// Cubic curve through four keys.
pub const SMOOTH: u32 = 2;
/// glTF cubic spline: in-tangent, value and out-tangent per key.
pub const CUBIC_SPLINE: u32 = 3;
/// Shortest turn between two quaternions.
pub const SLERP: u32 = 4;

/// The curve bends to zero curvature at its end.
pub const ZERO_CURVATURE: u32 = 0;
/// The curve is flat at its end.
pub const ZERO_SLOPE: u32 = 1;
/// The curve goes on with the other end of the clip.
pub const WRAP_AROUND: u32 = 2;

/// Values that are added up.
pub const MIX_NUMBER: u32 = 0;
/// One quaternion.
pub const MIX_QUATERNION: u32 = 1;
/// Values of which one wins (booleans and strings).
pub const MIX_SELECT: u32 = 2;

/// One track of a playing action. 48 B.
#[repr(C)]
#[derive(Copy, Clone, Debug, Default)]
pub struct RaviaThreeAnimTrack {
    /// `*const f32`, `keys` ascending times.
    pub times: u64,
    /// `*const f32`, `floats` values.
    pub values: u64,
    /// `*mut u32`, the key found last; only speeds up the search.
    pub cursor: u64,
    /// Number of keys, at least 1.
    pub keys: u32,
    /// `STEP` to `SLERP`.
    pub interpolation: u32,
    /// Index of the action.
    pub action: u32,
    /// Index of the binding.
    pub binding: u32,
    /// Added to the values of a `MIX_SELECT` binding.
    pub base: u32,
    /// Length of `values`: keys × size, times three for a cubic spline.
    pub floats: u32,
}

/// One playing action. 32 B.
#[repr(C)]
#[derive(Copy, Clone, Debug, Default)]
pub struct RaviaThreeAnimAction {
    /// Time in the clip.
    pub time: f64,
    /// Effective weight, above 0.
    pub weight: f64,
    /// 1 when the values are added on top.
    pub additive: u32,
    /// How smooth curves start.
    pub ending_start: u32,
    /// How smooth curves end.
    pub ending_end: u32,
    /// Zero.
    pub reserved: u32,
}

/// One animated property. 32 B.
#[repr(C)]
#[derive(Copy, Clone, Debug, Default)]
pub struct RaviaThreeAnimBinding {
    /// First float in `original` and `output`.
    pub offset: u32,
    /// Number of floats.
    pub size: u32,
    /// `MIX_*`.
    pub mix: u32,
    /// Output: 1 when the value differs from the one before.
    pub changed: u32,
    /// Scratch: sum of the weights.
    pub weight: f64,
    /// Scratch: sum of the additive weights.
    pub additive: f64,
}

/// The tables of one mixer update. 72 B.
#[repr(C)]
#[derive(Copy, Clone, Debug, Default)]
pub struct RaviaThreeAnimFrame {
    /// Size of this record.
    pub struct_size: u32,
    /// `ANIMATION_VERSION`.
    pub version: u32,
    /// `*const RaviaThreeAnimTrack`, grouped by action in playing order.
    pub tracks: u64,
    /// `*const RaviaThreeAnimAction`.
    pub actions: u64,
    /// `*mut RaviaThreeAnimBinding`.
    pub bindings: u64,
    /// `*const f32`, the values before any animation.
    pub original: u64,
    /// `*mut f32`, the values of the last update, then of this one.
    pub output: u64,
    /// `*mut f64`, 3 × `floats`.
    pub work: u64,
    /// Number of tracks.
    pub track_count: u32,
    /// Number of actions.
    pub action_count: u32,
    /// Number of bindings.
    pub binding_count: u32,
    /// Length of `original` and `output`.
    pub floats: u32,
}

// C# checks the same numbers in `LifetimeTests`.
const _: () = {
    assert!(std::mem::size_of::<RaviaThreeAnimTrack>() == 48);
    assert!(std::mem::size_of::<RaviaThreeAnimAction>() == 32);
    assert!(std::mem::size_of::<RaviaThreeAnimBinding>() == 32);
    assert!(std::mem::size_of::<RaviaThreeAnimFrame>() == 72);
    assert!(std::mem::align_of::<RaviaThreeAnimTrack>() == 8);
    assert!(std::mem::align_of::<RaviaThreeAnimAction>() == 8);
    assert!(std::mem::align_of::<RaviaThreeAnimBinding>() == 8);
    assert!(std::mem::align_of::<RaviaThreeAnimFrame>() == 8);
    assert!(offset_of!(RaviaThreeAnimTrack, times) == 0);
    assert!(offset_of!(RaviaThreeAnimTrack, values) == 8);
    assert!(offset_of!(RaviaThreeAnimTrack, cursor) == 16);
    assert!(offset_of!(RaviaThreeAnimTrack, keys) == 24);
    assert!(offset_of!(RaviaThreeAnimTrack, interpolation) == 28);
    assert!(offset_of!(RaviaThreeAnimTrack, action) == 32);
    assert!(offset_of!(RaviaThreeAnimTrack, binding) == 36);
    assert!(offset_of!(RaviaThreeAnimTrack, base) == 40);
    assert!(offset_of!(RaviaThreeAnimTrack, floats) == 44);
    assert!(offset_of!(RaviaThreeAnimAction, time) == 0);
    assert!(offset_of!(RaviaThreeAnimAction, weight) == 8);
    assert!(offset_of!(RaviaThreeAnimAction, additive) == 16);
    assert!(offset_of!(RaviaThreeAnimAction, ending_start) == 20);
    assert!(offset_of!(RaviaThreeAnimAction, ending_end) == 24);
    assert!(offset_of!(RaviaThreeAnimAction, reserved) == 28);
    assert!(offset_of!(RaviaThreeAnimBinding, offset) == 0);
    assert!(offset_of!(RaviaThreeAnimBinding, size) == 4);
    assert!(offset_of!(RaviaThreeAnimBinding, mix) == 8);
    assert!(offset_of!(RaviaThreeAnimBinding, changed) == 12);
    assert!(offset_of!(RaviaThreeAnimBinding, weight) == 16);
    assert!(offset_of!(RaviaThreeAnimBinding, additive) == 24);
    assert!(offset_of!(RaviaThreeAnimFrame, struct_size) == 0);
    assert!(offset_of!(RaviaThreeAnimFrame, version) == 4);
    assert!(offset_of!(RaviaThreeAnimFrame, tracks) == 8);
    assert!(offset_of!(RaviaThreeAnimFrame, actions) == 16);
    assert!(offset_of!(RaviaThreeAnimFrame, bindings) == 24);
    assert!(offset_of!(RaviaThreeAnimFrame, original) == 32);
    assert!(offset_of!(RaviaThreeAnimFrame, output) == 40);
    assert!(offset_of!(RaviaThreeAnimFrame, work) == 48);
    assert!(offset_of!(RaviaThreeAnimFrame, track_count) == 56);
    assert!(offset_of!(RaviaThreeAnimFrame, action_count) == 60);
    assert!(offset_of!(RaviaThreeAnimFrame, binding_count) == 64);
    assert!(offset_of!(RaviaThreeAnimFrame, floats) == 68);
};

/// The tables of one update as slices.
pub struct Tables<'a> {
    /// Playing tracks.
    pub tracks: &'a [RaviaThreeAnimTrack],
    /// Playing actions.
    pub actions: &'a [RaviaThreeAnimAction],
    /// Animated properties.
    pub bindings: &'a mut [RaviaThreeAnimBinding],
    /// Values before any animation.
    pub original: &'a [f32],
    /// Values of the last update, replaced by the new ones.
    pub output: &'a mut [f32],
    /// Three times as long as `original`.
    pub work: &'a mut [f64],
}

/// A table does not fit the others. Nothing was written.
#[derive(Copy, Clone, Debug, PartialEq, Eq)]
pub struct InvalidTables;

const fn aligned(address: u64, size: u64) -> bool {
    address != 0 && address.is_multiple_of(size)
}

fn valid(tables: &Tables<'_>) -> bool {
    let floats = tables.original.len();
    let lengths = tables.output.len() == floats && tables.work.len() == floats * 3;
    let bindings = tables.bindings.iter().all(|b| {
        let end = u64::from(b.offset) + u64::from(b.size);
        b.size > 0
            && end <= floats as u64
            && b.mix <= MIX_SELECT
            && (b.mix != MIX_QUATERNION || b.size == 4)
    });
    let actions = tables
        .actions
        .iter()
        .all(|a| a.ending_start <= WRAP_AROUND && a.ending_end <= WRAP_AROUND);
    lengths
        && bindings
        && actions
        && tables.tracks.iter().all(|t| {
            let Some(binding) = tables.bindings.get(t.binding as usize) else {
                return false;
            };
            let per_key = if t.interpolation == CUBIC_SPLINE {
                3
            } else {
                1
            };
            (t.action as usize) < tables.actions.len()
                && t.keys > 0
                && t.interpolation <= SLERP
                && (t.interpolation != SLERP || binding.size == 4)
                && u64::from(t.keys) * u64::from(binding.size) * per_key == u64::from(t.floats)
                && aligned(t.times, 4)
                && aligned(t.values, 4)
                && aligned(t.cursor, 4)
        })
}

/// Samples every track, blends per property and writes the result to `output`.
///
/// # Errors
/// [`InvalidTables`] when a count, an index or an address does not fit. Nothing is written then.
///
/// # Safety
/// `times` and `values` of each track are readable for `keys` and `floats` floats, and `cursor` is one writable
/// `u32`. None of them overlaps a slice of `tables`.
pub unsafe fn evaluate(tables: Tables<'_>) -> Result<(), InvalidTables> {
    if !valid(&tables) {
        return Err(InvalidTables);
    }
    let Tables {
        tracks,
        actions,
        bindings,
        original,
        output,
        work,
    } = tables;
    let (sum, rest) = work.split_at_mut(original.len());
    let (added, incoming) = rest.split_at_mut(original.len());
    for binding in bindings.iter_mut() {
        binding.weight = 0.0;
        binding.additive = 0.0;
    }
    for track in tracks {
        let action = &actions[track.action as usize];
        let binding = &mut bindings[track.binding as usize];
        let range = binding.offset as usize..(binding.offset + binding.size) as usize;
        // SAFETY: aligned and not null (`valid`); readable for these lengths by contract.
        let (times, values) = unsafe {
            (
                std::slice::from_raw_parts(track.times as *const f32, track.keys as usize),
                std::slice::from_raw_parts(track.values as *const f32, track.floats as usize),
            )
        };
        // SAFETY: one aligned, writable u32 by contract.
        let cursor = unsafe { &mut *(track.cursor as *mut u32) };
        let source = &mut incoming[range.clone()];
        let endings = Endings {
            start: action.ending_start,
            end: action.ending_end,
        };
        sample(
            track.interpolation,
            times,
            values,
            action.time,
            &endings,
            cursor,
            source,
        );
        if binding.mix == MIX_SELECT {
            for value in source.iter_mut() {
                *value += f64::from(track.base);
            }
        } else if binding.mix == MIX_QUATERNION && track.interpolation == CUBIC_SPLINE {
            blend::normalize(source);
        }
        let original = &original[range.clone()];
        accumulate(
            binding,
            action,
            source,
            &mut sum[range.clone()],
            &mut added[range],
            original,
        );
    }
    for binding in bindings.iter_mut() {
        let range = binding.offset as usize..(binding.offset + binding.size) as usize;
        let sum = &mut sum[range.clone()];
        finish(
            binding,
            sum,
            &added[range.clone()],
            &original[range.clone()],
        );
        let mut changed = false;
        for (out, value) in output[range].iter_mut().zip(sum.iter()) {
            let value = *value as f32;
            changed |= out.to_bits() != value.to_bits();
            *out = value;
        }
        binding.changed = u32::from(changed);
    }
    Ok(())
}
