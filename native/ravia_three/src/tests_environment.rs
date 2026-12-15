//! ABI v5 transactions exercised on the headless device.
use crate::abi::{FrameInput, MATERIAL_STANDARD, TEX_RGBA8};
use crate::environment_abi::Record;
use crate::tests::{box_mesh, frame_desc, item, material, read_pixels, translation};
use crate::tests_textures::{texture_record, warmed};

fn job(slot: u32, source: u32, flags: u32, result: &mut u32) -> Record {
    Record {
        kind: 4,
        slot,
        source,
        flags,
        a: 16,
        result: std::ptr::from_mut(result) as u64,
        ..Record::default()
    }
}

fn sky(slot: u32, source: u32) -> Record {
    let mut r = Record {
        kind: 1,
        slot,
        source,
        ..Record::default()
    };
    r.p[3] = 1.;
    r.p[4] = 1.;
    r
}

#[test]
fn rejects_aliases_malformed_jobs_and_duplicate_overrides() {
    let desc = frame_desc(3., [0.; 4]);
    let mut result = 75;
    let valid = job(3, 2, 1, &mut result);
    let s = sky(3, 306);
    for rows in [
        [valid, Record { slot: 4, ..valid }],
        [s, s],
        [
            s,
            Record {
                result: std::ptr::from_ref(&desc) as u64,
                ..valid
            },
        ],
        [s, Record { a: 17, ..valid }],
        [s, Record { source: 3, ..valid }],
        [s, Record { kind: 6, ..valid }],
        [s, Record { kind: 3, ..valid }],
        [s, Record { kind: 5, ..valid }],
        [
            s,
            Record {
                reserved: 2,
                ..valid
            },
        ],
    ] {
        // SAFETY: all pointers are live, invalid result aliases are checked before use.
        let frame = unsafe {
            FrameInput::new(&desc, &[], &[], &[], &[])
                .expect("frame")
                .with_environment(&rows)
        };
        assert!(frame.is_err());
    }
    assert_eq!(result, 75);
}

#[test]
fn cube_and_panorama_bake_then_capture_with_a_material_override() {
    let mut h = warmed(16);
    let desc = frame_desc(3., [0.; 4]);
    let data = [255; 16 * 16 * 4];
    let mut textures = [texture_record(1, 16, 16, TEX_RGBA8, &data); 7];
    textures[6].slot = 2;
    let mut upload = 0;
    let mut filtered_cube = 0;
    let mut panorama = 0;
    let mut captured = 0;
    let cube = Record {
        kind: 3,
        slot: 1,
        b: 1,
        result: std::ptr::from_mut(&mut upload) as u64,
        ..Record::default()
    };
    let mut capture = Record {
        kind: 5,
        slot: 1,
        a: 1,
        b: 1,
        ..Record::default()
    };
    capture.p[3] = 0.1;
    capture.p[4] = 10.;
    capture.p[5] = 0.05;
    let rows = [
        cube,
        sky(1, 301),
        Record {
            kind: 2,
            slot: 0,
            source: 3,
            flags: 306,
            ..sky(1, 301)
        },
        capture,
        Record {
            a: 1,
            ..sky(2, 303)
        },
        job(3, 1, 2, &mut filtered_cube),
        job(4, 2, 1, &mut panorama),
        Record {
            c: 1,
            ..job(5, u32::MAX, 3, &mut captured)
        },
    ];
    let mesh = box_mesh(1.);
    let uploads = mesh.uploads(0, true);
    let materials = [material(0, MATERIAL_STANDARD, [1.; 4], 0)];
    let items = [
        item(0, 0, 0, translation(0., 0., 0.), 1.),
        item(0, 0, 1, translation(0., 0., -2.), 1.),
    ];
    // SAFETY: live mesh, pixels and distinct result cells for the synchronous submit.
    let input = unsafe {
        FrameInput::new(&desc, &items, &materials, &uploads, &[])
            .expect("frame")
            .with_textures(&textures, &[])
            .with_environment(&rows)
            .expect("records")
    };
    assert_eq!(h.renderer.submit(&input).expect("submit").errors, 0);
    assert_eq!((upload, filtered_cube, panorama, captured), (1, 1, 1, 1));
    h.render().expect("render");
    assert!(read_pixels(&h.device, &h.queue, &h.output)[0] > 230);
    assert!(h.renderer.textures.get(1).is_none());
    assert!(h.renderer.textures.get(5).expect("live capture").generated);
    let mut state = textures[0];
    state.data = 0;
    state.byte_len = 0;
    let rows = [Record { flags: 1, ..cube }, sky(5, 306)];
    let textures = [state];
    // SAFETY: no pixel payload and the result cell is live.
    let input = unsafe {
        FrameInput::new(&desc, &[], &[], &[], &[])
            .expect("frame")
            .with_textures(&textures, &[])
            .with_environment(&rows)
            .expect("records")
    };
    assert_eq!(h.renderer.submit(&input).expect("submit").errors, 0);
    h.render().expect("capture sky");
}

#[test]
fn rejected_cube_does_not_publish_a_filter_from_old_pixels() {
    let mut h = warmed(8);
    let desc = frame_desc(3., [0.; 4]);
    let data = [255; 64];
    let mut published = 0;
    let mut baked = 0;
    let rows = [
        Record {
            kind: 3,
            slot: 2,
            b: 1,
            result: std::ptr::from_mut(&mut published) as u64,
            ..Record::default()
        },
        job(3, 2, 2, &mut baked),
    ];
    for (length, fail) in [(64, false), (63, false), (64, true)] {
        h.renderer.textures.fail_replacement = fail;
        let old = h.renderer.textures.get_any(2).map(|s| s.id);
        let faces = [texture_record(2, 4, 4, TEX_RGBA8, &data[..length]); 6];
        // SAFETY: data and both result cells live until submit returns.
        let input = unsafe {
            FrameInput::new(&desc, &[], &[], &[], &[])
                .expect("frame")
                .with_textures(&faces, &[])
                .with_environment(&rows)
                .expect("records")
        };
        let info = h.renderer.submit(&input).expect("submit");
        if length == 64 && !fail {
            assert_eq!(info.errors, 0);
            assert_eq!((published, baked), (1, 1));
        } else {
            assert_eq!(info.errors, 2);
            assert_eq!((published, baked), (2, 2));
            assert_eq!(h.renderer.textures.get_any(2).map(|s| s.id), old);
        }
    }
}

#[test]
fn dynamic_replacement_failure_preserves_the_previous_image_and_mips() {
    let mut h = warmed(8);
    let epoch = h.renderer.resync_epoch();
    assert!(h.renderer.dynamic_device(epoch).is_some());
    assert!(h.renderer.dynamic_device(epoch.wrapping_add(1)).is_none());
    let mut rec = texture_record(1, 8, 8, TEX_RGBA8, &[]);
    rec.data = 0;
    rec.flags = crate::abi::TEXF_GENERATE_MIPMAPS;
    let mut previous = None;
    for serial in 1..=3 {
        let fail = serial == 3;
        let size = if fail { 16 } else { 8 };
        rec.width = size;
        rec.height = size;
        rec.version = serial;
        let stage = h.device.create_texture(&wgpu::TextureDescriptor {
            label: None,
            size: wgpu::Extent3d {
                width: size,
                height: size,
                depth_or_array_layers: 1,
            },
            mip_level_count: 1,
            sample_count: 1,
            dimension: wgpu::TextureDimension::D2,
            format: wgpu::TextureFormat::Rgba8Unorm,
            usage: wgpu::TextureUsages::COPY_SRC,
            view_formats: &[],
        });
        let ticket = h
            .renderer
            .stage_dynamic(epoch, 1, serial, 1, stage)
            .expect("ticket");
        assert!(!h.renderer.can_stage_dynamic(epoch, 1));
        h.renderer.textures.fail_replacement = fail;
        let mut result = 0;
        let records = [Record {
            kind: 6,
            slot: 1,
            flags: 1,
            a: size,
            b: size,
            c: serial,
            d: ticket,
            data: std::ptr::from_ref(&rec) as u64,
            length: 64,
            result: std::ptr::from_mut(&mut result) as u64,
            ..Record::default()
        }];
        let desc = frame_desc(3., [0.; 4]);
        // SAFETY: rec and the separate result cell are live for this transaction.
        let input = unsafe {
            FrameInput::new(&desc, &[], &[], &[], &[])
                .expect("frame")
                .with_environment(&records)
                .expect("rows")
        };
        let malformed = [Record {
            c: serial + 1,
            ..records[0]
        }];
        // SAFETY: separate sequential validation with the same live descriptor.
        assert!(unsafe {
            FrameInput::new(&desc, &[], &[], &[], &[])
                .expect("frame")
                .with_environment(&malformed)
        }
        .is_err());
        let wrong = [Record {
            flags: 2,
            ..records[0]
        }];
        // SAFETY: borrows the same descriptor for a separate, sequential validation.
        let invalid = unsafe {
            FrameInput::new(&desc, &[], &[], &[], &[])
                .expect("frame")
                .with_environment(&wrong)
                .expect("row")
        };
        assert!(h.renderer.submit(&invalid).is_err());
        assert_eq!(result, 0);
        let info = h.renderer.submit(&input).expect("submit");
        assert!(h.renderer.submit(&input).is_err());
        assert_eq!(info.errors, u32::from(fail));
        assert_eq!(result, if fail { 2 } else { 1 });
        let resident = h.renderer.textures.get(1).expect("image");
        assert_eq!(resident.width, 8);
        let bindings = resident.mip_views.get().expect("mips");
        assert_eq!(bindings.len(), 3);
        let key = (resident.id, bindings.as_ptr());
        assert_eq!(*previous.get_or_insert(key), key);
        h.renderer.clear_dynamic();
    }
}

#[test]
fn deferred_job_overwrites_a_nonzero_result() {
    let mut h = crate::tests::Harness::new(8);
    let mut result = 55;
    let desc = frame_desc(3., [0.; 4]);
    let rows = [job(2, 1, 1, &mut result)];
    // SAFETY: the distinct writable cell lives through submit.
    let input = unsafe {
        FrameInput::new(&desc, &[], &[], &[], &[])
            .expect("frame")
            .with_environment(&rows)
            .expect("row")
    };
    let info = h.renderer.submit(&input).expect("submit");
    assert_ne!(info.flags & crate::abi::INFO_UPLOADS_DEFERRED, 0);
    assert_eq!(result, 0);
}

#[test]
fn missing_capture_sky_defers_despite_resident_device() {
    let mut h = warmed(8);
    let mut result = 55;
    let desc = frame_desc(3., [0.; 4]);
    let mut capture = Record {
        kind: 5,
        slot: 1,
        ..Record::default()
    };
    capture.p[3] = 0.1;
    capture.p[4] = 10.;
    let rows = [
        capture,
        Record {
            a: 1,
            ..sky(1, 303)
        },
        Record {
            c: 1,
            ..job(2, u32::MAX, 3, &mut result)
        },
    ];
    // SAFETY: the distinct writable cell lives through submit.
    let input = unsafe {
        FrameInput::new(&desc, &[], &[], &[], &[])
            .expect("frame")
            .with_environment(&rows)
            .expect("records")
    };
    let info = h.renderer.submit(&input).expect("submit");
    assert_eq!(info.errors, 0);
    assert_eq!(result, 0);
    assert!(h.renderer.textures.get(2).is_none());
}
