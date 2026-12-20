use super::image_tests::step;
const GRAY: &[u8] =
    include_bytes!("../../../../../tests/Ravia.Three.Tests/Loaders/Fixtures/gray.jpg");
const PROG: &[u8] =
    include_bytes!("../../../../../tests/Ravia.Three.Tests/Loaders/Fixtures/progressive.jpg");
#[test]
fn incomplete_entropy_and_illegal_tables() {
    let mut bad = GRAY.to_vec();
    let n = bad.len();
    bad.remove(n - 3);
    assert_eq!(step(15, 1 << 20, &bad), (3, 0));
    for (pos, value) in [(7, 0), (n - 3, 0x3e), (n - 4, 1), (n - 8, 0)] {
        let mut b = GRAY.to_vec();
        b[pos] = value;
        assert_eq!(step(15, 1 << 20, &b), (3, 0), "{pos}");
    }
    let mut b = PROG.to_vec();
    let n = b.len();
    b[n - 4] = 0x10;
    assert_eq!(step(15, 1 << 20, &b), (3, 0));
    let mut b = PROG.to_vec();
    b[n - 6] = 0;
    assert_eq!(step(15, 1 << 20, &b), (3, 0));
}

#[test]
fn oversized_progressive_refinements() {
    // First DC at Al=11, then a single correction bit at Al=10.
    let mut dc = PROG.to_vec();
    dc[133] = 11;
    dc.splice(135..135, [255, 218, 0, 8, 1, 1, 0, 0, 0, 0xba, 255, 0]);
    assert_eq!(step(15, 1 << 20, &dc), (3, 0));

    // First AC band is all zero. Replace the AC table with a single
    // run=0,size=1 code to introduce a signed coefficient at Al=10.
    for sign in [0x3f, 0x7f] {
        let mut ac = PROG[..PROG.len() - 2].to_vec();
        ac[144] = 11;
        ac.extend_from_slice(&[255, 196, 0, 20, 16, 1]);
        ac.extend_from_slice(&[0; 15]);
        ac.extend_from_slice(&[1, 255, 218, 0, 8, 1, 1, 0, 1, 1, 0xba, sign, 255, 217]);
        assert_eq!(step(15, 1 << 20, &ac), (3, 0));
    }
}

#[test]
fn incomplete_or_impossible_scan_scripts() {
    for (offset, value, status) in [(82, 0x21, 4), (82, 0, 3), (75, 12, 4), (72, 0xc3, 4)] {
        let mut jpeg = GRAY.to_vec();
        jpeg[offset] = value;
        assert_eq!(step(15, 1 << 20, &jpeg), (status, 0));
    }
    let mut full = GRAY.to_vec();
    full[87] += 1;
    full[89] = 2;
    full.insert(106, 1);
    assert_eq!(step(15, 1 << 20, &full), (3, 0));

    let mut missing = PROG.to_vec();
    missing.drain(124..135);
    let mut duplicate = PROG.to_vec();
    duplicate.splice(135..135, PROG[124..135].iter().copied());
    let mut skipped = PROG.to_vec();
    skipped[133] = 2;
    skipped.splice(135..135, [255, 218, 0, 8, 1, 1, 0, 0, 0, 0x10, 0x7f]);
    let mut early = PROG[..134].to_vec();
    early.extend([255, 217]);
    for jpeg in [missing, duplicate, skipped, early] {
        assert_eq!(step(15, 1 << 20, &jpeg), (3, 0));
    }
}

#[test]
fn application_markers_and_segment_boundaries() {
    let jfif = b"JFIF\0\x01\x02\0\0\x01\0\x01\0\0";
    let adobe = b"Adobe\0\x64\0\0\0\0\0";
    for (kind, body) in [(224, jfif.as_slice()), (238, adobe.as_slice())] {
        let segment = [vec![255, 255, kind, 0, body.len() as u8 + 2], body.to_vec()].concat();
        let mut jpeg = GRAY.to_vec();
        jpeg.splice(2..2, segment.iter().copied());
        assert_eq!(step(14, 0, &jpeg).0, 0);
        // Declare a 1x1 thumbnail without its three RGB bytes, or set
        // an Adobe color transform invalid for a single component.
        if kind == 224 {
            jpeg[segment.len()] = 1;
        }
        jpeg[1 + segment.len()] = 1;
        assert_eq!(step(14, 0, &jpeg), (if kind == 224 { 3 } else { 4 }, 0));
        jpeg[segment.len()..=1 + segment.len()].fill(0);
        jpeg.splice(2..2, segment);
        assert_eq!(step(14, 0, &jpeg), (3, 0));
    }
    for segment in [
        &[255, 254, 0, 1][..],
        &[255, 1],
        &[255, 221, 0, 3, 1],
        &[255, 219, 0, 2],
        &[255, 219, 0, 3, 4],
        &[255, 196, 0, 3, 32],
        &GRAY[71..84],
    ] {
        let mut jpeg = GRAY.to_vec();
        jpeg.splice(2..2, segment.iter().copied());
        assert_eq!(step(14, 0, &jpeg), (3, 0));
    }
    for (offset, value) in [(80, 0), (82, 0x15), (83, 4), (105, 12), (123, 11), (128, 0)] {
        let mut jpeg = GRAY.to_vec();
        jpeg[offset] = value;
        assert_eq!(step(14, 0, &jpeg), (3, 0), "{offset}");
    }
    let mut trailing = GRAY.to_vec();
    trailing.push(0);
    assert_eq!(step(14, 0, &trailing), (3, 0));
}
