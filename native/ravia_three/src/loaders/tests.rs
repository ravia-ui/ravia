use super::*;
use serde_json::{json, Value};

fn header(value: &Value) -> Result<()> {
    let source = value.to_string();
    let mut budget = 128 << 20;
    validate::header(
        &document::parse(source.as_bytes(), &mut budget, &AtomicBool::new(false))?,
        budget,
    )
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
    // KTX2 diagnostics name the failing field (shares the single global worker, so it runs here).
    let ktx2 = create(0, 1 << 20).unwrap();
    let mut bad = super::tests_ktx2::Ktx2::new(157, 8, 8, 1, 0).bytes();
    bad[16..20].copy_from_slice(&2_u32.to_le_bytes());
    let all = super::tests_ktx2::ALL as usize;
    assert_eq!(
        step(ktx2, 10, all, &bad, &mut []),
        Err(Error(3, "/typeSize", None))
    );
    let n = step(ktx2, 12, 0, &[], &mut []).unwrap();
    let mut text = vec![0; n];
    step(ktx2, 12, 0, &[], &mut text).unwrap();
    assert!(std::str::from_utf8(&text).unwrap().contains("/typeSize"));
    step(ktx2, 9, 0, &[], &mut []).unwrap();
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
    let jpg = &[255, 216, 255, 192, 0, 11, 8, 0, 2, 0, 1, 1, 1, 17, 0];
    for length in [2, 7, 10, 12] {
        let mut malformed = *jpg;
        malformed[5] = length;
        assert!(parse(root, &[&malformed]).is_err());
    }
    assert!(parse(root, &[png]).is_ok());
    assert!(parse(root, &[jpg]).is_ok());
    assert!(parse(root, &[b"nope"]).is_err());

    // KHR_texture_basisu (plan F3a-3): the ordinary source is optional, KTX2 bytes skip PNG/JPEG validation.
    let ktx2 = super::tests_ktx2::Ktx2::new(43, 4, 4, 1, 7).bytes();
    let mut optional = json!({"asset":{"version":"2.0"},"extensionsUsed":["KHR_texture_basisu"],
        "extensionsRequired":["KHR_texture_basisu"],
        "images":[{"uri":"img"}],"textures":[{"extensions":{"KHR_texture_basisu":{"source":0}}}]});
    assert!(parse(optional.to_string().as_bytes(), &[&ktx2]).is_ok());
    assert!(parse(optional.to_string().as_bytes(), &[png]).is_ok());
    optional["images"][0]["mimeType"] = json!("image/png");
    assert!(parse(optional.to_string().as_bytes(), &[&ktx2]).is_err());
    optional["images"][0]["mimeType"] = json!("image/ktx2");
    assert!(parse(optional.to_string().as_bytes(), &[png]).is_err());
    optional["textures"][0]["source"] = json!(0);
    assert!(parse(optional.to_string().as_bytes(), &[&ktx2]).is_ok());
    optional["textures"][0]["extensions"]["KHR_texture_basisu"]["source"] = json!(1);
    assert!(parse(optional.to_string().as_bytes(), &[&ktx2]).is_err());
    optional["textures"][0]["extensions"]["KHR_texture_basisu"] = json!({});
    assert!(parse(optional.to_string().as_bytes(), &[&ktx2]).is_err());
    let other = json!({"asset":{"version":"2.0"},"images":[{"uri":"img"}],
        "textures":[{"extensions":{"EXT_texture_webp":{"source":0}}}]});
    assert!(parse(other.to_string().as_bytes(), &[png]).is_err());
}

#[test]
fn material_blocks_require_objects() {
    for bad in [json!(false), json!(null), json!(12)] {
        for material in [
            json!({"extensions":bad}),
            json!({"extensions":{"KHR_materials_unlit":bad}}),
            json!({"extensions":{"KHR_materials_clearcoat":bad}}),
            json!({"pbrMetallicRoughness":bad}),
            json!({"normalTexture":{"index":0,"extensions":{"KHR_texture_transform":bad}}}),
        ] {
            let root = json!({"asset":{"version":"2.0"},"textures":[{"source":0}],
                "images":[{"uri":"img"}],"materials":[material]});
            assert!(header(&root).is_err(), "{root}");
        }
    }
}

#[test]
fn camera_constraints_survive_float_conversion() {
    for camera in [
        json!({"type":"perspective","perspective":{"znear":1,"zfar":1.000_000_01,"yfov":1}}),
        json!({"type":"perspective","perspective":{"znear":1e-50,"yfov":1}}),
        json!({"type":"orthographic","orthographic":{"znear":1,"zfar":1.000_000_01,"xmag":1,"ymag":1}}),
        json!({"type":"orthographic","orthographic":{"znear":0,"zfar":1,"xmag":1e-50,"ymag":1}}),
    ] {
        let root = json!({"asset":{"version":"2.0"},"cameras":[camera]});
        assert!(header(&root).is_err(), "{root}");
    }
}

#[test]
fn groups_around_shared_parts_count() {
    let model = |count: usize, node: Value, joint: bool| {
        let part = json!({"attributes":{"POSITION":0}});
        let mut root = json!({"asset":{"version":"2.0"},"meshes":[{"primitives":[part, part]}],
            "cameras":[{"type":"perspective","perspective":{"znear":1,"yfov":1}}],
            "extensionsUsed":["KHR_lights_punctual"],
            "extensions":{"KHR_lights_punctual":{"lights":[{"type":"point"}]}},
            "nodes":vec![node; count],"scenes":[{"nodes":(0..count).collect::<Vec<_>>()}]});
        if joint {
            root["skins"] = json!([{"joints":(0..count).collect::<Vec<_>>()}]);
        }
        header(&root)
    };
    let light = json!({"KHR_lights_punctual":{"light":0}});
    // One object for the scene, and 3, 4, 5 or 6 for each node.
    assert!(model(5461, json!({"mesh":0}), false).is_ok());
    assert!(model(4095, json!({"mesh":0}), true).is_ok());
    assert_eq!(model(4096, json!({"mesh":0}), true), Err(Error::LIMIT));
    assert!(model(3276, json!({"mesh":0,"camera":0}), false).is_ok());
    assert_eq!(
        model(3277, json!({"mesh":0,"camera":0}), false),
        Err(Error::LIMIT)
    );
    assert!(model(2730, json!({"mesh":0,"extensions":light}), false).is_ok());
    assert_eq!(
        model(2731, json!({"mesh":0,"extensions":light}), false),
        Err(Error::LIMIT)
    );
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
    let mut boundary = json!({"asset":{"version":"2.0"},"nodes":[{}],
        "scenes":vec![json!({"nodes":[0]});8192]});
    assert!(header(&boundary).is_ok());
    boundary["scenes"].as_array_mut().unwrap().push(json!({}));
    assert_eq!(header(&boundary), Err(Error::LIMIT));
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
    assert!(validate::header(&tree, 128 << 20).is_ok());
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
    let huge = json!({"asset":{"version":"2.0"},"extensionsUsed":["x".repeat(65536)]});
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

#[test]
fn scene_directory_requires_version_two() {
    let rows = parse(br#"{"asset":{"version":"2.0"}}"#, &[]).unwrap();
    let directory: Value = serde_json::from_slice(&rows[0]).unwrap();
    assert_eq!(directory["version"], 2);
}

#[test]
fn supported_compression_and_quantization_extensions() {
    for name in ["EXT_meshopt_compression", "KHR_mesh_quantization"] {
        header(
            &json!({"asset":{"version":"2.0"},"extensionsUsed":[name],"extensionsRequired":[name]}),
        )
        .unwrap();
    }
}

#[test]
fn optional_meshopt_requires_valid_fallback_indices() {
    let mut doc = json!({"asset":{"version":"2.0"},"extensionsUsed":[meshopt::KEY],
      "buffers":[{"uri":"a","byteLength":52}],
      "bufferViews":[{"buffer":0,"byteLength":36},
        {"buffer":0,"byteOffset":36,"byteLength":6,"extensions":{"EXT_meshopt_compression":{
         "buffer":0,"byteOffset":44,"byteLength":8,"byteStride":2,"count":3,"mode":"INDICES"}}}],
      "accessors":[{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3","min":[0,0,0],"max":[0,0,0]},
        {"bufferView":1,"componentType":5123,"count":3,"type":"SCALAR"}],
      "meshes":[{"primitives":[{"attributes":{"POSITION":0},"indices":1}]}]});
    let mut bytes = [0; 52];
    bytes[44..].copy_from_slice(&[0xd1, 0, 4, 4, 0, 0, 0, 0]);
    assert!(parse(doc.to_string().as_bytes(), &[&bytes]).is_ok());
    bytes[36] = 3;
    assert!(parse(doc.to_string().as_bytes(), &[&bytes]).is_err());
    bytes[36] = 0;
    doc["bufferViews"][1]["byteOffset"] = json!(37);
    assert!(parse(doc.to_string().as_bytes(), &[&bytes]).is_err());
}

#[test]
fn skin_indices_respect_every_instance_and_sparse_values() {
    let mut doc = json!({"asset":{"version":"2.0"},
      "buffers":[{"uri":"a","byteLength":56}],
      "bufferViews":[{"buffer":0,"byteLength":36},{"buffer":0,"byteOffset":36,"byteLength":12},
        {"buffer":0,"byteOffset":48,"byteLength":1},{"buffer":0,"byteOffset":52,"byteLength":4}],
      "accessors":[{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3","min":[0,0,0],"max":[0,0,0]},
        {"bufferView":1,"componentType":5121,"count":3,"type":"VEC4","sparse":{"count":1,
        "indices":{"bufferView":2,"componentType":5121},"values":{"bufferView":3}}},
        {"bufferView":1,"componentType":5121,"normalized":true,"count":3,"type":"VEC4"}],
      "meshes":[{"primitives":[{"attributes":{"POSITION":0,"JOINTS_0":1,"WEIGHTS_0":2}}]}],
      "skins":[{"joints":[2,3]},{"joints":[2]}],"nodes":[{"mesh":0,"skin":0},{"mesh":0,"skin":1},{},{}]});
    let mut bytes = [0; 56];
    assert!(parse(doc.to_string().as_bytes(), &[&bytes]).is_ok());
    bytes[55] = 1;
    assert!(parse(doc.to_string().as_bytes(), &[&bytes]).is_err());
    doc["nodes"][1]["skin"] = json!(0);
    assert!(parse(doc.to_string().as_bytes(), &[&bytes]).is_ok());
    let attrs = "/meshes/0/primitives/0/attributes";
    doc.pointer_mut(attrs).unwrap()["NORMAL"] = json!(1);
    assert!(parse(doc.to_string().as_bytes(), &[&bytes]).is_err());
    *doc.pointer_mut(attrs).unwrap() = json!({"POSITION":0,"JOINTS_0":1});
    assert!(parse(doc.to_string().as_bytes(), &[&bytes]).is_err());
}

#[test]
fn node_weights_rotation_and_spot_cones() {
    let mut model = json!({"asset":{"version":"2.0"},"extensionsUsed":["KHR_lights_punctual"],
        "extensions":{"KHR_lights_punctual":{"lights":[{"type":"spot","spot":{"innerConeAngle":0.1,"outerConeAngle":0.5}}]}},
        "nodes":[{"rotation":[0,0,0,1],"extensions":{"KHR_lights_punctual":{"light":0}}}]});
    header(&model).unwrap();
    for light in [
        json!({"type":"area"}),
        json!({"type":"point","spot":{}}),
        json!({"type":"spot","spot":{"innerConeAngle":0.3,"outerConeAngle":0.3}}),
        json!({"type":"spot","spot":{"outerConeAngle":2}}),
    ] {
        let mut invalid = model.clone();
        invalid["extensions"]["KHR_lights_punctual"]["lights"][0] = light;
        assert!(header(&invalid).is_err());
    }
    model["nodes"][0]["extensions"]["KHR_lights_punctual"]["light"] = json!(1);
    assert!(header(&model).is_err());
    model["nodes"][0] = json!({"rotation":[0,0,0,0]});
    assert!(header(&model).is_err());

    let mut weights = json!({"meshes":[{"primitives":[{"targets":[{},{}]}]}],"nodes":[{"mesh":0,"weights":[0.25,0.75]}]});
    let check = |m: &Value| {
        let tree = document::parse(
            m.to_string().as_bytes(),
            &mut (1 << 20),
            &AtomicBool::new(false),
        )
        .unwrap();
        scene::validate(&tree)
    };
    check(&weights).unwrap();
    weights["nodes"][0]["weights"] = json!([1]);
    assert!(check(&weights).is_err());
}
