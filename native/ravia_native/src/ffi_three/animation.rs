//! One call per `AnimationMixer.Update`: C# owns every table and block.
use super::{ffi_catch, RaviaStatus};
use ravia_three::animation::{evaluate, RaviaThreeAnimFrame, Tables, ANIMATION_VERSION};
use std::panic::AssertUnwindSafe;

fn check<T>(address: u64, count: usize) -> Result<*mut T, RaviaStatus> {
    if count == 0 {
        return Ok(std::ptr::dangling_mut());
    }
    let pointer = address as *mut T;
    if pointer.is_null() {
        return Err(RaviaStatus::NullPointer);
    }
    if !pointer.is_aligned() || count > isize::MAX as usize / std::mem::size_of::<T>() {
        return Err(RaviaStatus::InvalidArgument);
    }
    Ok(pointer)
}

/// Samples all tracks, blends them and writes the values and the `changed` flags.
///
/// # Safety
/// `frame` is readable. Its blocks have the lengths it names, do not overlap and are not used by another thread
/// during the call. The addresses in the tracks follow the contract of [`evaluate`].
#[no_mangle]
pub unsafe extern "C" fn ravia_three_animation_evaluate(
    frame: *const RaviaThreeAnimFrame,
) -> RaviaStatus {
    ffi_catch(AssertUnwindSafe(|| {
        let frame = check::<RaviaThreeAnimFrame>(frame as u64, 1)?;
        // SAFETY: not null, aligned, readable by contract.
        let frame = unsafe { *frame };
        if frame.struct_size as usize != std::mem::size_of::<RaviaThreeAnimFrame>()
            || frame.version != ANIMATION_VERSION
        {
            return Err(RaviaStatus::InvalidArgument);
        }
        let floats = frame.floats as usize;
        let (tracks, actions) = (frame.track_count as usize, frame.action_count as usize);
        let bindings = frame.binding_count as usize;
        let tables = (
            check(frame.tracks, tracks)?,
            check(frame.actions, actions)?,
            check(frame.bindings, bindings)?,
            check::<f32>(frame.original, floats)?,
            check::<f32>(frame.output, floats)?,
            check::<f64>(frame.work, floats * 3)?,
        );
        // SAFETY: checked above; lengths and disjointness are the caller's contract.
        unsafe {
            evaluate(Tables {
                tracks: std::slice::from_raw_parts(tables.0, tracks),
                actions: std::slice::from_raw_parts(tables.1, actions),
                bindings: std::slice::from_raw_parts_mut(tables.2, bindings),
                original: std::slice::from_raw_parts(tables.3, floats),
                output: std::slice::from_raw_parts_mut(tables.4, floats),
                work: std::slice::from_raw_parts_mut(tables.5, floats * 3),
            })
        }
        .map_err(|_| RaviaStatus::InvalidArgument)
    }))
}

#[cfg(test)]
mod tests {
    use super::*;
    use ravia_three::animation::{
        RaviaThreeAnimAction, RaviaThreeAnimBinding, RaviaThreeAnimTrack,
    };

    #[test]
    fn evaluates_and_rejects_bad_frames() {
        let (times, values, mut cursor) = ([0.0f32, 1.0], [2.0f32, 4.0], 0u32);
        let tracks = [RaviaThreeAnimTrack {
            times: times.as_ptr() as u64,
            values: values.as_ptr() as u64,
            cursor: &raw mut cursor as u64,
            keys: 2,
            interpolation: 1,
            floats: 2,
            ..Default::default()
        }];
        let actions = [RaviaThreeAnimAction {
            time: 0.5,
            weight: 1.0,
            ..Default::default()
        }];
        let mut bindings = [RaviaThreeAnimBinding {
            size: 1,
            ..Default::default()
        }];
        let (original, mut output, mut work) = ([1.0f32], [1.0f32], [0.0f64; 3]);
        let good = RaviaThreeAnimFrame {
            struct_size: 72,
            version: ANIMATION_VERSION,
            tracks: tracks.as_ptr() as u64,
            actions: actions.as_ptr() as u64,
            bindings: bindings.as_mut_ptr() as u64,
            original: original.as_ptr() as u64,
            output: output.as_mut_ptr() as u64,
            work: work.as_mut_ptr() as u64,
            track_count: 1,
            action_count: 1,
            binding_count: 1,
            floats: 1,
        };
        // SAFETY: every block lives in this function; bad frames are refused before they are read.
        let run = |frame: &RaviaThreeAnimFrame| unsafe { ravia_three_animation_evaluate(frame) };
        assert_eq!(run(&good), RaviaStatus::Ok);
        let mut empty = good;
        (empty.track_count, empty.action_count) = (0, 0);
        (empty.binding_count, empty.floats) = (0, 0);
        assert_eq!(run(&empty), RaviaStatus::Ok);
        let mut bad = good;
        bad.version = 0;
        assert_eq!(run(&bad), RaviaStatus::InvalidArgument);
        bad = good;
        bad.output = 0;
        assert_eq!(run(&bad), RaviaStatus::NullPointer);
        bad = good;
        bad.work += 4;
        assert_eq!(run(&bad), RaviaStatus::InvalidArgument);
        bad = good;
        bad.action_count = 0;
        assert_eq!(run(&bad), RaviaStatus::InvalidArgument);
        // SAFETY: null is refused.
        assert_eq!(
            unsafe { ravia_three_animation_evaluate(std::ptr::null()) },
            RaviaStatus::NullPointer
        );
        assert_eq!((output[0].to_bits(), cursor), (3.0f32.to_bits(), 1));
    }
}
