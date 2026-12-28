use super::*;

const SPIN: [f32; 8] = [0.0, 0.0, 0.0, 1.0, 0.0, 1.0, 0.0, 0.0];

/// One binding per entry of `sizes`, and everything it needs.
struct Rig {
    tracks: Vec<RaviaThreeAnimTrack>,
    actions: Vec<RaviaThreeAnimAction>,
    bindings: Vec<RaviaThreeAnimBinding>,
    original: Vec<f32>,
    output: Vec<f32>,
    work: Vec<f64>,
    data: Vec<(Vec<f32>, Vec<f32>, Box<u32>)>,
}

impl Rig {
    fn new(mixes: &[(u32, u32)], original: &[f32]) -> Self {
        let mut offset = 0;
        let bindings = mixes
            .iter()
            .map(|&(mix, size)| {
                let binding = RaviaThreeAnimBinding {
                    offset,
                    size,
                    mix,
                    ..Default::default()
                };
                offset += size;
                binding
            })
            .collect();
        Self {
            tracks: vec![],
            actions: vec![],
            bindings,
            original: original.to_vec(),
            output: original.to_vec(),
            work: vec![f64::NAN; original.len() * 3],
            data: vec![],
        }
    }

    fn action(&mut self, time: f64, weight: f64, additive: bool) -> &mut Self {
        self.actions.push(RaviaThreeAnimAction {
            time,
            weight,
            additive: additive.into(),
            ..Default::default()
        });
        self
    }

    fn track(
        &mut self,
        interpolation: u32,
        binding: u32,
        times: &[f32],
        values: &[f32],
    ) -> &mut Self {
        self.data
            .push((times.to_vec(), values.to_vec(), Box::new(0)));
        let (times, values, cursor) = self.data.last_mut().unwrap();
        self.tracks.push(RaviaThreeAnimTrack {
            times: times.as_ptr() as u64,
            values: values.as_ptr() as u64,
            cursor: std::ptr::from_mut::<u32>(cursor) as u64,
            keys: times.len() as u32,
            interpolation,
            action: self.actions.len() as u32 - 1,
            binding,
            base: 0,
            floats: values.len() as u32,
        });
        self
    }

    fn run(&mut self) -> Result<&[f32], InvalidTables> {
        // SAFETY: the addresses belong to `data`, which outlives the call.
        unsafe {
            evaluate(Tables {
                tracks: &self.tracks,
                actions: &self.actions,
                bindings: &mut self.bindings,
                original: &self.original,
                output: &mut self.output,
                work: &mut self.work,
            })?;
        }
        Ok(&self.output)
    }

    fn at(&mut self, time: f64) -> Vec<f32> {
        self.actions[0].time = time;
        self.run().unwrap().to_vec()
    }
}

fn near(actual: &[f32], expected: &[f32]) {
    assert_eq!(actual.len(), expected.len());
    for (a, e) in actual.iter().zip(expected) {
        assert!((a - e).abs() < 1e-5, "{actual:?} is not {expected:?}");
    }
}

fn one(interpolation: u32, times: &[f32], values: &[f32]) -> Rig {
    let mut rig = Rig::new(&[(MIX_NUMBER, 1)], &[9.0]);
    rig.action(0.0, 1.0, false)
        .track(interpolation, 0, times, values);
    rig
}

#[test]
fn samples_before_between_and_after_the_keys_in_any_order() {
    let times: Vec<f32> = (0..50u8).map(f32::from).collect();
    let values: Vec<f32> = times.iter().map(|t| t * 2.0).collect();
    let mut linear = one(LINEAR, &times, &values);
    let mut step = one(STEP, &times, &values);
    for t in [
        -1.0, 0.0, 0.5, 1.5, 2.0, 30.25, 31.0, 3.5, 48.9, 49.0, 60.0, 0.1,
    ] {
        near(&linear.at(t), &[t.clamp(0.0, 49.0) as f32 * 2.0]);
        near(&step.at(t), &[t.clamp(0.0, 49.0).floor() as f32 * 2.0]);
    }
}

#[test]
fn equal_times_jump_and_one_key_is_constant() {
    let mut rig = one(LINEAR, &[0.0, 1.0, 1.0, 2.0], &[0.0, 1.0, 5.0, 6.0]);
    near(&rig.at(1.0), &[5.0]);
    near(&rig.at(0.5), &[0.5]);
    for interpolation in [STEP, LINEAR, SMOOTH] {
        near(&one(interpolation, &[1.0], &[4.0]).at(7.0), &[4.0]);
    }
}

#[test]
fn smooth_curves_follow_their_endings() {
    let mut rig = one(SMOOTH, &[0.0, 1.0, 2.0, 3.0], &[0.0, 1.0, 0.0, 3.0]);
    near(&rig.at(1.0), &[1.0]);
    near(&rig.at(1.5), &[0.375]);
    for (ending, start, end) in [
        (ZERO_CURVATURE, 0.625, 1.25),
        (ZERO_SLOPE, 0.5, 1.4375),
        (WRAP_AROUND, 0.5625, 1.5625),
    ] {
        rig.actions[0].ending_start = ending;
        rig.actions[0].ending_end = ending;
        near(&rig.at(0.5), &[start]);
        near(&rig.at(2.5), &[end]);
    }
}

#[test]
fn cubic_splines_use_tangents_and_turn_with_length_one() {
    let mut rig = one(CUBIC_SPLINE, &[0.0, 2.0], &[0.0, 1.0, 1.0, 0.0, 3.0, 0.0]);
    near(&rig.at(-1.0), &[1.0]);
    near(&rig.at(1.0), &[2.25]);
    near(&rig.at(2.0), &[3.0]);
    let mut turn = Rig::new(&[(MIX_QUATERNION, 4)], &[0.0, 0.0, 0.0, 1.0]);
    let mut values = [0.0; 24];
    values[4..8].copy_from_slice(&SPIN[..4]);
    values[16..20].copy_from_slice(&SPIN[4..]);
    turn.action(0.5, 1.0, false)
        .track(CUBIC_SPLINE, 0, &[0.0, 1.0], &values);
    let half = std::f32::consts::FRAC_1_SQRT_2;
    near(turn.run().unwrap(), &[0.0, half, 0.0, half]);
}

#[test]
fn turns_take_the_short_way() {
    let mut rig = Rig::new(&[(MIX_QUATERNION, 4)], &[0.0, 0.0, 0.0, 1.0]);
    let (s, c) = (0.1f32.sin(), 0.1f32.cos());
    rig.action(0.5, 1.0, false).track(
        SLERP,
        0,
        &[0.0, 1.0],
        &[0.0, 0.0, 0.0, 1.0, 0.0, -s, 0.0, -c],
    );
    near(
        rig.run().unwrap(),
        &[0.0, 0.05f32.sin(), 0.0, 0.05f32.cos()],
    );
    // Almost the same turn is mixed on a straight line and gets length 1 again.
    let (s, c) = (0.001f32.sin(), 0.001f32.cos());
    rig.data[0].1[4..].copy_from_slice(&[0.0, s, 0.0, c]);
    near(
        rig.run().unwrap(),
        &[0.0, 0.0005f32.sin(), 0.0, 0.0005f32.cos()],
    );
}

#[test]
fn weights_blend_and_fill_up_with_the_original() {
    let mut rig = Rig::new(&[(MIX_NUMBER, 2), (MIX_NUMBER, 1)], &[10.0, 20.0, 7.0]);
    rig.action(0.0, 0.25, false)
        .track(STEP, 0, &[0.0], &[0.0, 0.0])
        .action(0.0, 0.25, false)
        .track(STEP, 0, &[0.0], &[4.0, 8.0]);
    near(rig.run().unwrap(), &[6.0, 12.0, 7.0]);
    assert_eq!([rig.bindings[0].changed, rig.bindings[1].changed], [1, 0]);
    let _ = rig.run();
    assert_eq!(rig.bindings[0].changed, 0);
    // No track at all: back to the original.
    rig.tracks.clear();
    near(rig.run().unwrap(), &[10.0, 20.0, 7.0]);
    assert_eq!(rig.bindings[0].changed, 1);
}

#[test]
fn quaternions_and_choices_blend_with_the_original_too() {
    let mut rig = Rig::new(
        &[(MIX_QUATERNION, 4), (MIX_SELECT, 1)],
        &[0.0, 0.0, 0.0, 1.0, 1.0],
    );
    rig.action(0.0, 0.5, false)
        .track(STEP, 0, &[0.0], &SPIN[4..])
        .track(STEP, 1, &[0.0], &[3.0]);
    let half = std::f32::consts::FRAC_1_SQRT_2;
    near(rig.run().unwrap(), &[0.0, half, 0.0, half, 1.0]);
    rig.actions[0].weight = 0.75;
    rig.tracks[1].base = 40;
    assert!((rig.run().unwrap()[4] - 43.0).abs() < f32::EPSILON);
    rig.action(0.0, 0.25, false)
        .track(STEP, 0, &[0.0], &SPIN[4..])
        .track(STEP, 1, &[0.0], &[2.0]);
    near(&rig.run().unwrap()[4..], &[43.0]);
}

#[test]
fn additive_actions_go_on_top() {
    let mut rig = Rig::new(
        &[(MIX_NUMBER, 1), (MIX_QUATERNION, 4), (MIX_SELECT, 1)],
        &[10.0, 0.0, 0.0, 0.0, 1.0, 1.0],
    );
    let (s, c) = (0.2f32.sin(), 0.2f32.cos());
    for _ in 0..2 {
        rig.action(0.0, 0.5, true)
            .track(STEP, 0, &[0.0], &[4.0])
            .track(STEP, 1, &[0.0], &[0.0, s, 0.0, c])
            .track(STEP, 2, &[0.0], &[6.0]);
    }
    near(
        rig.run().unwrap(),
        &[14.0, 0.0, 0.2f32.sin(), 0.0, 0.2f32.cos(), 6.0],
    );
}

#[test]
fn a_quaternion_of_length_zero_becomes_the_identity() {
    let mut q = [0.0; 4];
    blend::normalize(&mut q);
    assert_eq!(q.map(f64::to_bits), [0.0, 0.0, 0.0, 1.0].map(f64::to_bits));
}

#[test]
fn tables_that_do_not_fit_change_nothing() {
    type Break = fn(&mut Rig);
    let breaks: [Break; 15] = [
        |r| r.tracks[0].binding = 1,
        |r| r.tracks[0].action = 1,
        |r| r.tracks[0].keys = 0,
        |r| r.tracks[0].floats = 3,
        |r| r.tracks[0].interpolation = 5,
        |r| r.tracks[0].interpolation = SLERP,
        |r| r.tracks[0].times = 0,
        |r| r.tracks[0].values += 2,
        |r| r.tracks[0].cursor = 0,
        |r| r.actions[0].ending_end = 3,
        |r| r.bindings[0].size = 0,
        |r| r.bindings[0].offset = u32::MAX,
        |r| r.bindings[0].mix = MIX_QUATERNION,
        |r| r.bindings[0].mix = 3,
        |r| r.work.truncate(2),
    ];
    for (i, break_it) in breaks.into_iter().enumerate() {
        let mut rig = one(LINEAR, &[0.0, 1.0], &[1.0, 2.0]);
        break_it(&mut rig);
        assert_eq!(rig.run(), Err(InvalidTables), "{i}");
        near(&rig.output, &[9.0]);
    }
}
