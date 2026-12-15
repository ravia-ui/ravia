//! ABI, frame validation, culling, r186 sort parity, pipeline state mapping, wireframe layout
//! and steady-state no-growth tests (must-fail #1, #5, #7 Rust halves).

use std::collections::BTreeMap;

use crate::abi::{
    FrameInput, RaviaThreeAbiSizes, RaviaThreeDrawItem, RaviaThreeFrameDesc, ABI_VERSION,
    MATERIAL_BASIC, MATERIAL_NORMAL, MAT_TRANSPARENT, SIDE_BACK, SIDE_DOUBLE, SIDE_FRONT,
};
use crate::pipelines::{PipelineKey, VertexLayout};
use crate::scene::{painter_sort_stable, reverse_painter_sort_stable, SortEntry};
use crate::tests::{box_mesh, frame_desc, item, material, translation, Harness, IDENTITY};
use crate::{wireframe_count, wireframe_indices, SubmitError};
use wgpu::{Face, FrontFace};

#[test]
fn abi_sizes_match_the_plan_tables() {
    let sizes = RaviaThreeAbiSizes::CURRENT;
    assert_eq!(
        [
            sizes.draw_item,
            sizes.material_record,
            sizes.upload,
            sizes.release,
            sizes.info,
            sizes.frame_desc,
            sizes.light,
            sizes.texture,
            sizes.material_maps
        ],
        [112, 192, 40, 8, 72, 360, 96, 64, 704]
    );
    assert_eq!(std::mem::size_of::<RaviaThreeAbiSizes>(), 36);
}

#[test]
fn frame_input_rejects_bad_headers_and_pointers() {
    let good = frame_desc(5.0, [0.0; 4]);
    // SAFETY: All array pointers are null with zero counts.
    assert!(unsafe { FrameInput::from_raw(&good) }.is_ok());
    let mut cases = Vec::new();
    cases.push(RaviaThreeFrameDesc {
        abi_version: ABI_VERSION + 1,
        ..good
    });
    cases.push(RaviaThreeFrameDesc {
        struct_size: 232,
        ..good
    });
    cases.push(RaviaThreeFrameDesc {
        reserved: 1,
        ..good
    });
    let mut nan_view = good;
    nan_view.view[3] = f32::NAN;
    cases.push(nan_view);
    // A v2 descriptor (304 B, previous version) is rejected (plan F2b D1), as are non-zero
    // invalid shadow modes and null texture / material-maps arrays with counts.
    cases.extend([
        RaviaThreeFrameDesc {
            abi_version: 3,
            ..good
        },
        RaviaThreeFrameDesc {
            abi_version: 2,
            struct_size: 304,
            ..good
        },
        RaviaThreeFrameDesc {
            shadow_mode: 4,
            ..good
        },
        RaviaThreeFrameDesc {
            texture_count: 1,
            ..good
        },
        RaviaThreeFrameDesc {
            material_map_count: 1,
            ..good
        },
    ]);
    cases.push(RaviaThreeFrameDesc {
        item_count: 1,
        ..good
    }); // null items
    let item = RaviaThreeDrawItem::default();
    let misaligned = std::ptr::from_ref(&item) as u64 + 1;
    cases.push(RaviaThreeFrameDesc {
        items: misaligned,
        item_count: 1,
        ..good
    });
    cases.push(RaviaThreeFrameDesc {
        items: misaligned - 1,
        item_count: u32::MAX,
        ..good
    });
    for (i, desc) in cases.iter().enumerate() {
        // SAFETY: Invalid descriptors are rejected before any array is read.
        let result = unsafe { FrameInput::from_raw(desc) };
        assert_eq!(result.err(), Some(SubmitError::InvalidArgument), "case {i}");
    }
    let one = [item];
    let valid = RaviaThreeFrameDesc {
        items: one.as_ptr() as u64,
        item_count: 1,
        ..good
    };
    // SAFETY: `items` references one live item.
    assert_eq!(
        unsafe { FrameInput::from_raw(&valid) }.map(|f| f.items.len()),
        Ok(1)
    );
    assert_eq!(
        SubmitError::InvalidArgument.to_string(),
        "invalid frame description"
    );
}

// ---- r186 sort fixture ----------------------------------------------------------------------

/// Minimal JSON value (test-only parser for the r186 fixture).
#[derive(Debug, Clone)]
enum Json {
    Null,
    Bool(bool),
    Num(f64),
    Str(String),
    Arr(Vec<Self>),
    Obj(BTreeMap<String, Self>),
}

impl Json {
    fn parse(text: &str) -> Self {
        let mut p = Parser {
            s: text.as_bytes(),
            i: 0,
        };
        p.value()
    }
    fn get(&self, key: &str) -> &Self {
        match self {
            Self::Obj(m) => &m[key],
            _ => panic!("not an object"),
        }
    }
    fn arr(&self) -> &[Self] {
        match self {
            Self::Arr(a) => a,
            _ => panic!("not an array"),
        }
    }
    fn num(&self) -> f64 {
        match self {
            Self::Num(n) => *n,
            _ => panic!("not a number"),
        }
    }
    fn boolean(&self) -> bool {
        matches!(self, Self::Bool(true))
    }
    fn str(&self) -> &str {
        match self {
            Self::Str(s) => s,
            _ => panic!("not a string"),
        }
    }
}

struct Parser<'a> {
    s: &'a [u8],
    i: usize,
}

impl Parser<'_> {
    fn ws(&mut self) {
        while self.s[self.i].is_ascii_whitespace() {
            self.i += 1;
        }
    }
    fn value(&mut self) -> Json {
        self.ws();
        match self.s[self.i] {
            b'{' => {
                self.i += 1;
                let mut map = BTreeMap::new();
                loop {
                    self.ws();
                    if self.s[self.i] == b'}' {
                        self.i += 1;
                        return Json::Obj(map);
                    }
                    let Json::Str(key) = self.value() else {
                        panic!("key")
                    };
                    self.ws();
                    assert_eq!(self.s[self.i], b':');
                    self.i += 1;
                    map.insert(key, self.value());
                    self.ws();
                    if self.s[self.i] == b',' {
                        self.i += 1;
                    }
                }
            }
            b'[' => {
                self.i += 1;
                let mut items = Vec::new();
                loop {
                    self.ws();
                    if self.s[self.i] == b']' {
                        self.i += 1;
                        return Json::Arr(items);
                    }
                    items.push(self.value());
                    self.ws();
                    if self.s[self.i] == b',' {
                        self.i += 1;
                    }
                }
            }
            b'"' => {
                let start = self.i + 1;
                self.i = start;
                while self.s[self.i] != b'"' {
                    self.i += 1;
                }
                self.i += 1;
                Json::Str(String::from_utf8(self.s[start..self.i - 1].to_vec()).expect("utf8"))
            }
            b't' => {
                self.i += 4;
                Json::Bool(true)
            }
            b'f' => {
                self.i += 5;
                Json::Bool(false)
            }
            b'n' => {
                self.i += 4;
                Json::Null
            }
            _ => {
                let start = self.i;
                while matches!(
                    self.s[self.i],
                    b'-' | b'+' | b'.' | b'e' | b'E' | b'0'..=b'9'
                ) {
                    self.i += 1;
                }
                let text = std::str::from_utf8(&self.s[start..self.i]).expect("ascii");
                Json::Num(text.parse().expect("number"))
            }
        }
    }
}

#[test]
fn sort_matches_r186() {
    let path = concat!(
        env!("CARGO_MANIFEST_DIR"),
        "/../../tests/Ravia.Three.Tests/Fixtures/three-r186/sorting.json"
    );
    let fixture = Json::parse(&std::fs::read_to_string(path).expect("sorting.json"));
    assert_eq!(fixture.get("three").str(), "186");
    let cases = fixture.get("cases").arr();
    assert!(cases.len() >= 6);
    for case in cases {
        let name = case.get("name").str();
        let (mut opaque, mut transparent) = (Vec::new(), Vec::new());
        for (seq, it) in case.get("items").arr().iter().enumerate() {
            let f = it.arr();
            let entry = SortEntry {
                id: f[0].num() as u32,
                group_order: f[1].num() as i32,
                render_order: f[2].num() as i32,
                z: f[3].num() as f32,
                seq: seq as u32,
                item: seq as u32,
            };
            if f[4].boolean() {
                transparent.push(entry);
            } else {
                opaque.push(entry);
            }
        }
        painter_sort_stable(&mut opaque);
        reverse_painter_sort_stable(&mut transparent);
        let ids = |list: &[SortEntry]| list.iter().map(|e| f64::from(e.id)).collect::<Vec<_>>();
        let expected = |key: &str| {
            case.get(key)
                .arr()
                .iter()
                .map(Json::num)
                .collect::<Vec<_>>()
        };
        assert_eq!(ids(&opaque), expected("opaque"), "{name} opaque");
        assert_eq!(
            ids(&transparent),
            expected("transparent"),
            "{name} transparent"
        );
    }
    assert!(matches!(Json::parse("null"), Json::Null));
}

// ---- Culling, pipeline state, wireframe -----------------------------------------------------

#[test]
fn frustum_culls_items_outside_the_camera() {
    let mut h = Harness::new(16);
    h.render().expect("cache the device");
    let mesh = box_mesh(1.0);
    let desc = frame_desc(5.0, [0.0; 4]);
    let mut not_culled = item(1, 1, 4, translation(0.0, 0.0, 20.0), 0.9);
    not_culled.flags = 0; // frustumCulled = false: drawn even behind the camera
    let items = [
        item(1, 1, 1, IDENTITY, 0.9),
        item(1, 1, 2, translation(0.0, 0.0, 20.0), 0.9), // behind the camera
        item(1, 1, 3, translation(50.0, 0.0, 0.0), 0.9), // far right
        item(1, 1, 5, translation(4.5, 0.0, 0.0), 1.0),  // straddles the right plane
        not_culled,
    ];
    let info = h.submit(
        &desc,
        &items,
        &[material(1, MATERIAL_BASIC, [1.0; 4], 0)],
        &mesh.uploads(1, false),
        &[],
    );
    assert_eq!((info.culled, info.draw_calls), (2, 3));
}

#[test]
fn side_maps_to_cull_mode_and_front_face_like_r186() {
    let key = |side, negative_determinant| PipelineKey {
        environment: 0,
        kind: MATERIAL_NORMAL,
        side,
        negative_determinant,
        blend: false,
        alpha_test: false,
        depth_test: true,
        depth_write: true,
        wireframe: false,
        flat: false,
        layout: VertexLayout(VertexLayout::NORMAL),
        samples: 1,
        maps: 0,
    };
    let expected = [
        (SIDE_FRONT, false, Some(Face::Back), FrontFace::Ccw),
        (SIDE_BACK, false, Some(Face::Back), FrontFace::Cw),
        (SIDE_DOUBLE, false, None, FrontFace::Ccw),
        (SIDE_FRONT, true, Some(Face::Back), FrontFace::Cw),
        (SIDE_BACK, true, Some(Face::Back), FrontFace::Ccw),
        (SIDE_DOUBLE, true, None, FrontFace::Cw),
    ];
    for (side, negative, cull, front) in expected {
        assert_eq!(
            key(side, negative).primitive(),
            (cull, front),
            "side {side} neg {negative}"
        );
    }
}

#[test]
fn wireframe_index_follows_the_r186_layout() {
    assert_eq!(
        wireframe_indices(Some(&[0, 1, 2, 2, 3, 0]), 4),
        [0, 1, 1, 2, 2, 0, 2, 3, 3, 0, 0, 2]
    );
    assert_eq!(
        wireframe_indices(None, 6),
        [0, 1, 1, 2, 2, 0, 3, 4, 4, 5, 5, 3]
    );
    // r186 `for (i = 0; i < count - 1; i += 3)` and `array[i + n]` past the end → 0.
    assert_eq!(wireframe_indices(None, 5).len(), 12);
    assert_eq!(
        wireframe_indices(Some(&[4, 5, 6, 7]), 8),
        [4, 5, 5, 6, 6, 4, 7, 0, 0, 0, 0, 7]
    );
    assert!(wireframe_indices(None, 1).is_empty());
    for (index, count) in [
        (Some(36), 24),
        (None, 36),
        (None, 5),
        (None, 0),
        (Some(4), 8),
    ] {
        let built = wireframe_indices(index.map(|n| vec![0; n as usize]).as_deref(), count);
        assert_eq!(built.len() as u32, wireframe_count(index, count));
    }
}

#[test]
fn steady_state_no_growth() {
    let mut h = Harness::new(32);
    h.render().expect("cache the device");
    let mesh = box_mesh(0.4);
    let mut desc = frame_desc(6.0, [0.0, 0.0, 0.0, 1.0]);
    desc.flags |= crate::abi::FRAME_MULTISAMPLE;
    let mats = [
        material(1, MATERIAL_NORMAL, [1.0; 4], 0),
        material(2, MATERIAL_BASIC, [1.0, 0.0, 0.0, 0.5], MAT_TRANSPARENT),
        {
            let mut m = material(3, MATERIAL_BASIC, [0.0, 0.0, 1.0, 0.5], MAT_TRANSPARENT);
            m.side = SIDE_DOUBLE;
            m
        },
    ];
    let mut items: Vec<RaviaThreeDrawItem> = (0..60u32)
        .map(|i| {
            let x = (i % 10) as f32 - 4.5;
            let y = (i / 10) as f32 - 2.5;
            item(1, 1 + i % 3, i, translation(x, y, 0.0), 0.35)
        })
        .collect();
    h.submit(&desc, &items, &mats, &mesh.uploads(1, true), &[]);
    h.render().expect("render");
    let warm = h.renderer.frame_capacities();
    for frame in 0..250u32 {
        for (i, it) in items.iter_mut().enumerate() {
            let z = ((frame + i as u32) % 7) as f32 * 0.1;
            it.world[14] = z;
            it.sphere[2] = z;
        }
        let info = h.submit(&desc, &items, &[], &[], &[]);
        assert_eq!(info.errors, 0);
        h.render().expect("render");
    }
    assert_eq!(h.renderer.frame_capacities(), warm);
    assert!(warm.items >= 60 && warm.draws >= 80 && warm.pipelines >= 3);
}
