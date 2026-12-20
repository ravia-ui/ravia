use super::*;
#[test]
fn authored_scenes_and_fox_have_consistent_sections() {
    for input in [
        include_bytes!("../../../../tests/Ravia.Three.Tests/Loaders/Fixtures/Fox.glb").as_slice(),
        include_bytes!("../../../../tests/Ravia.Three.Tests/Loaders/Fixtures/scene.glb").as_slice(),
        include_bytes!("../../../../tests/Ravia.Three.Tests/Loaders/Fixtures/quantized.glb")
            .as_slice(),
        include_bytes!("../../../../tests/Ravia.Three.Tests/Loaders/Fixtures/bindings.glb")
            .as_slice(),
        include_bytes!("../../../../tests/Ravia.Three.Tests/Loaders/Fixtures/meshopt.glb")
            .as_slice(),
    ] {
        let mut job = Job {
            remaining: 16 << 20,
            grant: 16 << 20,
            max_json: 4 << 20,
            ..Job::default()
        };
        let stop = AtomicBool::new(false);
        job.run(11, 0, input, &mut [], &stop).unwrap();
        job.run(5, 0, &[], &mut [], &stop).unwrap();
        let directory: serde_json::Value = serde_json::from_slice(&job.sections[0]).unwrap();
        assert_eq!(directory["version"], 2);
        assert_eq!(
            directory["sections"].as_array().unwrap().len() + 1,
            job.sections.len()
        );
        assert_eq!(directory["sections"][1]["kind"], "buffer");
        if job.sections.len() == 4 {
            assert_eq!(directory["sections"][2]["kind"], "decoded");
            assert_eq!(&job.sections[3][16..], &[0, 0, 1, 0, 2, 0, 3, 0]);
        }
    }
}

#[test]
fn section_and_directory_limits_include_the_header() {
    let directory = |count: usize, extension_length: usize| {
        let root = Value::Object(vec![(
            "extensionsUsed".to_owned(),
            Value::Array(vec![Value::String("x".repeat(extension_length))]),
        )]);
        let sections = vec![vec![0]; count - 1];
        let slots = (1..count - 2).collect::<Vec<_>>();
        let mut grant = 65536;
        sections::describe(&root, &sections, &slots, &mut grant).map(|v| v.len())
    };
    for count in [259, 260] {
        let overhead = directory(count, 1).unwrap() - 1;
        for size in [65535, 65536] {
            assert_eq!(directory(count, size - overhead), Ok(size));
        }
        assert_eq!(directory(count, 65537 - overhead), Err(Error::LIMIT));
    }
    assert_eq!(directory(261, 1), Err(Error::LIMIT));

    // Match the sorted object layout produced by document::parse.
    let extensions = |required: usize| {
        Value::Object(vec![
            (
                "extensionsRequired".to_owned(),
                Value::Array(vec![Value::String("x".repeat(required))]),
            ),
            (
                "extensionsUsed".to_owned(),
                Value::Array(vec![Value::String("\u{1}\n\"é".to_owned())]),
            ),
        ])
    };
    let root = extensions(1);
    let mut grant = 65536;
    let bytes = sections::describe(&root, &[], &[], &mut grant).unwrap();
    assert_eq!(bytes.len() + grant, 65536);
    assert!(std::str::from_utf8(&bytes)
        .unwrap()
        .contains(r#"\u0001\n\"é"#));
    let root = extensions(grant + 2);
    let mut full = 65536;
    assert_eq!(
        sections::describe(&root, &[], &[], &mut full),
        Err(Error::LIMIT)
    );
    assert_eq!(full, 65536);
}
