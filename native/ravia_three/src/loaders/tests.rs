use super::*;
use serde_json::{json, Value};

fn header(value: &Value) -> Result<()> {
    let source = value.to_string();
    let mut budget = 128 << 20;
    validate::header(&document::parse(
        source.as_bytes(),
        &mut budget,
        &AtomicBool::new(false),
    )?)
}

fn parse(input: &[u8], dependencies: &[&[u8]]) -> Result<Vec<Vec<u8>>> {
    let mut job = Job {
        remaining: 16 << 20,
        grant: 16 << 20,
        max_json: 4 << 20,
        ..Job::default()
    };
    let stop = AtomicBool::new(false);
    job.run(11, 0, input, &mut [], &stop)?;
    for (i, d) in dependencies.iter().enumerate() {
        job.run(4, i, d, &mut [], &stop)?;
    }
    job.run(5, 0, &[], &mut [], &stop)?;
    job.run(13, 0, &[], &mut [], &stop)?;
    Ok(job.sections)
}
fn glb(json: &str, bin: &[u8]) -> Vec<u8> {
    let mut out = b"glTF\x02\0\0\0\0\0\0\0".to_vec();
    for (bytes, kind, pad) in [(json.as_bytes(), b"JSON", b' '), (bin, b"BIN\0", 0)] {
        let n = bytes.len().next_multiple_of(4);
        out.extend((n as u32).to_le_bytes());
        out.extend(kind);
        out.extend(bytes);
        out.resize(out.len().next_multiple_of(4), pad);
    }
    let size = out.len() as u32;
    out[8..12].copy_from_slice(&size.to_le_bytes());
    out
}

#[test]
fn protocol_and_stale_generation() {
    assert!(create(2, 1).is_err());
    let h = create(0, 1 << 20).unwrap();
    assert!(create(0, 1 << 20).is_err());
    let call = |op, bytes: &[u8]| step(h, op, 0, bytes, &mut []);
    let src = br#"{"asset":{"version":"2.0"},"buffers":[{"uri":"a","byteLength":3}]}"#;
    call(11, src).unwrap();
    assert_eq!(call(2, &[]), Ok(1));
    assert_eq!(call(3, &[]), Ok(8));
    let mut output = [0; 8];
    step(h, 3, 0, &[], &mut output).unwrap();
    assert_eq!(&output, b"buffer\na");
    call(4, b"abc").unwrap();
    call(5, &[]).unwrap();
    assert!(call(13, &[]).unwrap() > 65536);
    assert_eq!(call(6, &[]), Ok(3));
    assert!(call(7, &[]).unwrap() > 0);
    assert_eq!(step(h, 7, 0, &[], &mut output), Err(Error::INVALID));
    assert!(call(12, &[]).unwrap() > 0);
    call(9, &[]).unwrap();
    assert!(call(9, &[]).is_err());
    let other = create(1, 1 << 20).unwrap();
    assert_ne!(h, other);
    assert!(call(8, &[]).is_err());
    step(other, 8, 0, &[], &mut []).unwrap();
    assert_eq!(step(other, 11, 0, src, &mut []), Err(Error::CANCEL));
    step(other, 9, 0, &[], &mut []).unwrap();
}

#[test]
fn envelope_and_graph() {
    let good = glb(
        r#"{"asset":{"version":"2.0"},"buffers":[{"byteLength":3}]}"#,
        b"abc",
    );
    assert_eq!(parse(&good, &[]).unwrap()[2], b"abc");
    for i in [4, 8, 12, 16, good.len() - 1] {
        let mut bad = good.clone();
        bad[i] ^= 1;
        assert!(parse(&bad, &[]).is_err());
    }
    let nodes: Vec<_> = (0..16384)
        .map(|i| {
            if i == 16383 {
                json!({})
            } else {
                json!({"children":[i+1]})
            }
        })
        .collect();
    let graph = json!({"asset":{"version":"2.0"},"nodes":nodes});
    assert_eq!(header(&graph), Err(Error::LIMIT));
    let mut g =
        json!({"asset":{"version":"2.0"},"nodes":[{"children":[1]},{}],"scenes":[{"nodes":[0]}]});
    assert!(header(&g).is_ok());
    g["nodes"][1] = json!({"children":[0]});
    assert!(header(&g).is_err());
    g["nodes"][1] = json!({});
    g["scenes"][0] = json!({"nodes":[1]});
    assert!(header(&g).is_err());
    for bad in [
        r#"{"asset":{"version":"2.0","version":"2.0"}}"#,
        r#"{"asset":{"version":"2.0"},"extensionsRequired":["X"]}"#,
        r#"{"asset":{"version":"2.0"},"extras":1e9999}"#,
    ] {
        assert!(parse(bad.as_bytes(), &[]).is_err());
    }
}

#[test]
fn sparse_strided_mesh_and_finite_values() {
    let mut g = json!({"asset":{"version":"2.0"},"buffers":[{"byteLength":76,"uri":"a"}],
      "bufferViews":[{"buffer":0,"byteLength":48,"byteStride":16},{"buffer":0,"byteLength":3,"byteOffset":48},{"buffer":0,"byteLength":12,"byteOffset":52},{"buffer":0,"byteOffset":64,"byteLength":12}],
      "accessors":[{"type":"VEC3","count":3,"componentType":5126,"bufferView":0,"byteOffset":0,"min":[0,0,0],"max":[0,0,0],
        "sparse":{"count":1,"indices":{"componentType":5121,"bufferView":1},"values":{"bufferView":2}}},
        {"count":3,"type":"SCALAR","componentType":5121,"bufferView":1},
        {"count":3,"type":"SCALAR","componentType":5126,"bufferView":3,"min":[0],"max":[2]}],
      "meshes":[{"primitives":[{"attributes":{"POSITION":0},"indices":1}]}],
      "nodes":[{"mesh":0,"translation":[0,1,2]}],"scenes":[{"nodes":[0]}],"scene":0,
      "animations":[{"samplers":[{"input":2,"output":0}],"channels":[{"target":{"node":0,"path":"translation"},"sampler":0}]}],
      "skins":[{"joints":[0]}]});
    let mut bytes = [0u8; 76];
    bytes[68..72].copy_from_slice(&1f32.to_le_bytes());
    bytes[72..76].copy_from_slice(&2f32.to_le_bytes());
    bytes[48..51].copy_from_slice(&[0, 1, 2]);
    let valid = |doc: &Value, b: &[u8]| parse(doc.to_string().as_bytes(), &[b]).is_ok();
    assert!(valid(&g, &bytes));
    bytes[50] = 3;
    assert!(!valid(&g, &bytes));
    bytes[50] = 2;
    bytes[52..56].copy_from_slice(&f32::NAN.to_le_bytes());
    assert!(!valid(&g, &bytes));
    bytes[52..56].fill(0);
    bytes[52..56].copy_from_slice(&1f32.to_le_bytes());
    assert!(!valid(&g, &bytes));
    bytes[52..56].fill(0);
    for (path, v) in [
        ("/accessors/0/count", json!(0)),
        ("/accessors/0/min", json!([2, 0, 0])),
        ("/bufferViews/0/byteStride", json!(9)),
        ("/accessors/0/byteOffset", json!(u64::MAX)),
        ("/accessors/0/sparse/count", json!(2)),
        ("/meshes/0/primitives/0/indices", json!(2)),
        ("/animations/0/channels/0/sampler", json!(1)),
        ("/skins/0/joints", json!([2])),
        ("/skins/0/joints", json!([0, 0])),
        ("/animations/0/samplers/0/input", json!(1)),
    ] {
        let mut bad = g.clone();
        *bad.pointer_mut(path).unwrap() = v;
        assert!(!valid(&bad, &bytes), "{path}");
    }
    g["accessors"][0]["sparse"] = json!({"count":1,"indices":{"componentType":5121,"bufferView":1},"values":{"bufferView":2}});
    g["meshes"][0]["primitives"][0]["targets"] = json!([{"POSITION":1}]);
    assert!(!valid(&g, &bytes));
    g["meshes"][0]["primitives"][0]["targets"] = json!([{"POSITION":0}]);
    assert!(valid(&g, &bytes));
    bytes[48] = 3;
    assert!(!valid(&g, &bytes));
}

#[test]
fn images_and_textures() {
    let root=br#"{"asset":{"version":"2.0"},"images":[{"uri":"img"}],"textures":[{"source":0}],"materials":[{"normalTexture":{"index":0}}]}"#;
    let png = b"\x89PNG\r\n\x1a\n\0\0\0\rIHDR\0\0\0\x01\0\0\0\x01";
    let jpg = &[255, 216, 255, 192, 0, 7, 8, 0, 2, 0, 1];
    assert!(parse(root, &[png]).is_ok());
    assert!(parse(root, &[jpg]).is_ok());
    assert!(parse(root, &[b"nope"]).is_err());
}

#[test]
fn metadata_camera_and_expansion() {
    let mut root = json!({"asset":{"version":"2.0"},"cameras":[{"type":"perspective","perspective":{"znear":0.1,"yfov":0.9}},{"type":"orthographic","orthographic":{"znear":0,"zfar":1,"xmag":1,"ymag":1}}],"nodes":[{"camera":0}],"scenes":[{"nodes":[0]}]});
    let src = root.to_string();
    let tables = parse(src.as_bytes(), &[]).unwrap();
    let directory: Value = serde_json::from_slice(&tables[0]).unwrap();
    assert_eq!(directory["nodes"], 1);
    assert_eq!(directory["sections"][0]["length"], tables[1].len());
    root["cameras"][0] = json!({});
    assert!(header(&root).is_err());
    let expanded =
        json!({"asset":{"version":"2.0"},"nodes":[{}],"scenes":vec![json!({"nodes":[0]});16385]});
    assert_eq!(header(&expanded), Err(Error::LIMIT));
}

#[test]
fn json_and_glb_sections_agree() {
    let source = r#"{"asset":{"version":"2.0"},"buffers":[{"byteLength":3,"uri":"a"}],"extensionsUsed":["X"]}"#;
    let packed = glb(
        r#"{"asset":{"version":"2.0"},"buffers":[{"byteLength":3}],"extensionsUsed":["X"]}"#,
        b"abc",
    );
    let a = parse(source.as_bytes(), &[b"abc"]).unwrap();
    let b = parse(&packed, &[]).unwrap();
    assert_eq!(a[2], b[2]);
    let directory = |bytes: &[u8]| {
        let mut v: Value = serde_json::from_slice(bytes).unwrap();
        v["sections"][0]["length"] = Value::Null;
        v
    };
    assert_eq!(directory(&a[0]), directory(&b[0]));
}

#[test]
fn escaped_keys_and_values() {
    let source = br#"{"\u0061sset":{"version":"2.0"},"extras":"\uD83C\uDF10\n\r\t\b\f\/\\\""}"#;
    let tree = document::parse(source, &mut (1_usize << 20), &AtomicBool::new(false)).unwrap();
    assert_eq!(tree["extras"].as_str(), Some("🌐\n\r\t\x08\x0c/\\\""));
    assert!(validate::header(&tree).is_ok());
    for bad in [
        r#"{"a":1,"\u0061":2}"#,
        r#""\uD800""#,
        r#""\uDC00""#,
        r#""\x00""#,
    ] {
        assert!(parse(bad.as_bytes(), &[]).is_err());
    }
}

#[test]
fn grammar_rejects_bad_tokens_and_preserves_signed_integers() {
    for bad in [
        "00",
        "1.",
        "-e3",
        "1e",
        "[1,]",
        "{,}",
        "true false",
        "nan",
        "[0 1]",
        "1e+999",
    ] {
        let mut budget = 1 << 20;
        assert!(document::parse(bad.as_bytes(), &mut budget, &AtomicBool::new(false)).is_err());
    }
    let source =
        br#"{"asset":{"version":"2.0"},"extras":[-9007199254740993,true,null,false,-1.2e+2]}"#;
    let bytes = parse(source, &[]).unwrap();
    assert!(bytes[1]
        .windows(8)
        .any(|w| w == (-9_007_199_254_740_993_i64).to_le_bytes()));
    let mut budget = 8;
    assert_eq!(
        document::parse(source, &mut budget, &AtomicBool::new(false)).unwrap_err(),
        Error::LIMIT
    );
}

#[test]
fn extension_payloads_have_preflighted_limits() {
    let big =
        br#"{"asset":{"version":"2.0"},"nodes":[{"translation":[20000000000000000000,0,0]}],"extras":[18446744073709551616,-9223372036854775809]}"#;
    let sections = parse(big, &[]).unwrap();
    assert!(sections[1]
        .windows(20)
        .any(|s| s == b"18446744073709551616"));
    let huge = json!({"asset":{"version":"2.0"},"extensionsUsed":["x".repeat(12000)]});
    assert_eq!(parse(huge.to_string().as_bytes(), &[]), Err(Error::LIMIT));
}

#[test]
fn rejects_broken_resource_and_rig_links() {
    for mut scene in [
        json!({"materials":[{"normalTexture":{"index":0}}]}),
        json!({"textures":[{"source":0}]}),
        json!({"textures":[{"sampler":0}]}),
        json!({"meshes":[{"primitives":[]}]}),
        json!({"meshes":[{"primitives":[{}],"weights":[0]}]}),
        json!({"nodes":[{}],"skins":[{"joints":[0,0]}]}),
        json!({"nodes":[{}],"skins":[{"joints":[0],"skeleton":1}]}),
        json!({"skins":[{"joints":[]}]}),
        json!({"animations":[{"channels":[],"samplers":[]}]}),
    ] {
        scene["asset"] = json!({"version":"2.0"});
        assert!(parse(scene.to_string().as_bytes(), &[]).is_err(), "{scene}");
    }
}
