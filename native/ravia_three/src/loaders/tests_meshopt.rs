use super::*;
use serde_json::json;

fn stream(mode: &str, stride: usize, filter: &str, input: &[u8]) -> Result<Vec<u8>> {
    let mut budget = 1 << 20;
    let stop = AtomicBool::new(false);
    let doc = json!({"asset":{"version":"2.0"},"extensionsUsed":[meshopt::KEY],
      "bufferViews":[{"buffer":0,"byteLength":3*stride,"extensions":{"EXT_meshopt_compression":{
        "buffer":0,"byteLength":input.len(),"byteStride":stride,"count":3,"mode":mode,"filter":filter}}} ]});
    let root = document::parse(doc.to_string().as_bytes(), &mut budget, &stop)?;
    meshopt::pack(&root, &[input], &mut budget, &stop)
}

#[test]
fn raw_modes_require_exact_streams() {
    let mut vertex = [0; 37];
    vertex[0] = 0xa0;
    vertex[33..].copy_from_slice(&[1, 2, 3, 4]);
    let mut tri = [0; 18];
    tri[..2].copy_from_slice(&[0xe1, 0xf0]);
    let seq = [0xd1, 0, 4, 4, 0, 0, 0, 0];
    for (mode, stride, data, want) in [
        (
            "ATTRIBUTES",
            4,
            &vertex[..],
            &[1, 2, 3, 4, 1, 2, 3, 4, 1, 2, 3, 4][..],
        ),
        ("TRIANGLES", 2, &tri[..], &[0, 0, 1, 0, 2, 0][..]),
        ("INDICES", 2, &seq[..], &[0, 0, 1, 0, 2, 0][..]),
    ] {
        let packed = stream(mode, stride, "NONE", data).unwrap();
        assert_eq!(meshopt::slice(&packed, 0, 0, want.len()).unwrap(), want);
        assert!(stream(mode, stride, "NONE", &data[..data.len() - 1]).is_err());
        let mut extra = data.to_vec();
        extra.push(0);
        assert!(stream(mode, stride, "NONE", &extra).is_err());
        assert!(stream(mode, stride, "UNKNOWN", data).is_err());
    }
}

#[test]
fn attribute_filters_operate_on_initialized_storage() {
    for (filter, last, want) in [
        ("OCTAHEDRAL", &[0, 0, 127, 21][..], &[0, 0, 127, 21][..]),
        (
            "QUATERNION",
            &[0, 0, 0, 0, 0, 0, 255, 127][..],
            &[0, 0, 0, 0, 0, 0, 255, 127][..],
        ),
        ("EXPONENTIAL", &[1, 0, 0, 0][..], &[0, 0, 128, 63][..]),
    ] {
        let mut bytes = vec![0; 33 + last.len()];
        bytes[0] = 0xa0;
        bytes[33..].copy_from_slice(last);
        let packed = stream("ATTRIBUTES", last.len(), filter, &bytes).unwrap();
        assert_eq!(&packed[16..], want.repeat(3));
    }
}

#[test]
fn rejects_illegal_filter_domains_before_ffi() {
    for (filter, last) in [
        ("OCTAHEDRAL", &[0, 0, 0, 0][..]),
        ("OCTAHEDRAL", &[32, 0, 31, 0][..]),
        ("OCTAHEDRAL", &[0, 0, 0, 0, 9, 0, 0, 0][..]),
        ("QUATERNION", &[16, 0, 0, 0, 0, 0, 3, 0][..]),
        ("QUATERNION", &[0, 0, 0, 0, 0, 0, 255, 255][..]),
    ] {
        let mut bytes = vec![0; 33 + last.len()];
        bytes[0] = 0xa0;
        bytes[33..].copy_from_slice(last);
        assert!(stream("ATTRIBUTES", last.len(), filter, &bytes).is_err());
    }
}

#[test]
fn optional_image_fallback_shares_one_distinct_scan_allowance() {
    // ATTRIBUTES v0 with one constant 24-byte record (a PNG dimension header).
    let header = b"\x89PNG\r\n\x1a\n\0\0\0\rIHDR\0\0\0\x01\0\0\0\x01";
    let mut buffer = header.to_vec();
    buffer.push(0xa0);
    buffer.extend([0; 32]);
    buffer.extend(header);
    let source = json!({"asset":{"version":"2.0"},"extensionsUsed":[meshopt::KEY],
      "buffers":[{"uri":"data","byteLength":buffer.len()}],
      "bufferViews":[{"buffer":0,"byteLength":24,"extensions":{"EXT_meshopt_compression":{
        "buffer":0,"byteOffset":24,"byteLength":57,"byteStride":24,"count":1,"mode":"ATTRIBUTES"}}},
        {"buffer":0,"byteLength":24}],
      "images":[{"bufferView":0,"mimeType":"image/png"},{"bufferView":1,"mimeType":"image/png"}]});
    let stop = AtomicBool::new(false);
    let mut grant = 1 << 20;
    let root = document::parse(source.to_string().as_bytes(), &mut grant, &stop).unwrap();
    let sections = [Vec::new(), buffer];
    let validate = |cap| {
        let mut left = grant;
        validate::finish(&root, &sections, &[1], &mut left, cap, &stop)
    };
    // Two distinct extents despite the three references. Both must fit before scanning.
    assert!(validate(48).is_ok());
    assert_eq!(validate(47).unwrap_err().0, 5);
    let mut alias = source;
    alias["images"][0]["bufferView"] = json!(1);
    let tree = document::parse(alias.to_string().as_bytes(), &mut grant, &stop).unwrap();
    assert!(validate::finish(&tree, &sections, &[1], &mut grant, 24, &stop).is_ok());
}

#[test]
fn quaternion_rejects_impossible_triples_but_accepts_rounded_four_bit_input() {
    let mut bytes = vec![0; 41];
    bytes[0] = 0xa0;
    for (values, valid) in [
        ([32767_i16, 32767, 32767, 32767], false),
        ([5, 5, 5, 7], true),
        ([0, 0, 7, 4], true),
        ([0, 0, 0, 3], false),
    ] {
        for (pair, v) in bytes[33..].chunks_exact_mut(2).zip(values) {
            pair.copy_from_slice(&v.to_le_bytes());
        }
        assert_eq!(stream("ATTRIBUTES", 8, "QUATERNION", &bytes).is_ok(), valid);
    }
}

thread_local! {
    static CANCEL_AT: std::cell::Cell<u8> = const { std::cell::Cell::new(0) };
}

pub(super) fn cancel_at(stop: &AtomicBool, point: u8) {
    if CANCEL_AT.get() == point {
        stop.store(true, std::sync::atomic::Ordering::Release);
    }
}

#[test]
fn cancel_after_native_decode_or_filter_before_publication() {
    let mut bytes = [0; 37];
    bytes[0] = 0xa0;
    bytes[33] = 1;
    for point in [1, 2] {
        CANCEL_AT.set(point);
        let result = stream("ATTRIBUTES", 4, "EXPONENTIAL", &bytes);
        CANCEL_AT.set(0);
        assert_eq!(result, Err(Error(6, "/bufferViews", Some(0))));
        assert!(stream("ATTRIBUTES", 4, "EXPONENTIAL", &bytes).is_ok());
    }
}
