use super::*;

#[test]
fn rejects_bad_input() {
    for (xyz, ids) in [
        (&[0.0; 3][..], &[][..]),
        (&[0.0; 2], &[0; 3]),
        (&[0.0; 3], &[0; 2]),
        (&[0.0; 3], &[1; 3]),
        (&[f32::INFINITY; 3], &[0; 3]),
    ] {
        assert!(Bvh::build(xyz, ids).is_none());
    }
}

#[test]
fn balanced_ordered_conservative() {
    for axis in 0..3 {
        let mut positions = Vec::new();
        for i in (0..257).rev() {
            for delta in [0.0, 0.5, 1.0] {
                let mut v = [0.0; 3];
                v[axis] = i as f32 + delta;
                positions.extend(v);
            }
        }
        let tree = Bvh::build(&positions, &(0..771).collect::<Vec<_>>()).unwrap();
        let mut dst = [99; 257];
        assert_eq!(tree.query(&[0.0; 6], &mut dst), None);
        assert_eq!(tree.query(&[f32::NAN; 6], &mut dst), None);
        let mut ray = [0.0; 6];
        ray[3 + axis] = 1.0;
        assert_eq!(tree.query(&ray, &mut dst[..2]), Some(257));
        assert_eq!(dst, [99; 257]);
        assert_eq!(tree.query(&ray, &mut dst), Some(257));
        for (i, &item) in dst.iter().enumerate() {
            assert_eq!(item, 3 * i as u32);
        }
        ray[3 + axis] = 0.0;
        let other = (axis + 1) % 3;
        ray[other] = 2.0;
        ray[3 + other] = -1.0;
        for k in 1..257 {
            ray[axis] = k as f32;
            let n = tree.query(&ray, &mut dst).unwrap();
            assert!(
                n < 20
                    && dst[..n].contains(&(3 * (256 - k)))
                    && dst[..n].contains(&(3 * (257 - k)))
            );
        }
        ray[axis] = -1.0;
        assert_eq!(tree.query(&ray, &mut dst), Some(0));
        ray[axis] = 0.0;
        ray[3 + other] = 1.0;
        assert_eq!(tree.query(&ray, &mut dst), Some(0));
    }
}
