//! `MeshDepthMaterial` (plan delta Q3): r186 `WebGLRenderer` `BasicDepthPacking` output through the
//! sRGB output pass, and other packings skipped.

use crate::abi::{DEPTH_PACKING_BASIC, MATERIAL_DEPTH};
use crate::tests::{
    assert_near, box_mesh, frame_desc, item, material, perspective, Harness, IDENTITY,
};

fn warmed(size: u32) -> Harness {
    let mut h = Harness::new(size);
    h.render().expect("warm-up clear");
    h
}

#[test]
fn depth_material_writes_one_minus_webgl_frag_coord_z_unencoded() {
    let mut h = warmed(16);
    let mesh = box_mesh(1.0);
    let mut desc = frame_desc(3.0, [0.0; 4]);
    let (near, far) = (1.0f32, 10.0f32);
    desc.projection = perspective(75.0, 1.0, near, far);
    let mut mat = material(4, MATERIAL_DEPTH, [1.0; 4], 0);
    mat.depth_packing = DEPTH_PACKING_BASIC;
    let info = h.submit(
        &desc,
        &[item(1, 4, 1, IDENTITY, 0.9)],
        &[mat],
        &mesh.uploads(1, false),
        &[],
    );
    assert_eq!((info.draw_calls, info.errors), (1, 0));
    h.render().expect("render");

    // Front face at z = +0.5, eye distance d = 2.5: WebGL fragCoordZ = f/(f−n)·(1 − n/d).
    let d = 2.5f32;
    let frag_coord_z = far / (far - near) * (1.0 - near / d);
    let expected = ((1.0 - frag_coord_z) * 255.0).round() as u8;
    assert_near(
        h.centre(),
        [expected, expected, expected, 255],
        1,
        "depth grey",
    );
}

#[test]
fn depth_material_with_another_packing_is_skipped() {
    let mut h = warmed(16);
    let mesh = box_mesh(1.0);
    let desc = frame_desc(3.0, [0.0; 4]);
    let mut mat = material(4, MATERIAL_DEPTH, [1.0; 4], 0);
    mat.depth_packing = 3201; // RGBADepthPacking
    let info = h.submit(
        &desc,
        &[item(1, 4, 1, IDENTITY, 0.9)],
        &[mat],
        &mesh.uploads(1, false),
        &[],
    );
    assert_eq!((info.draw_calls, info.errors, info.materials), (0, 0, 1));
    h.render().expect("render");
    assert_eq!(h.centre(), [0, 0, 0, 0]);
}

#[test]
fn depth_material_writes_opacity_even_when_not_transparent() {
    let mut h = warmed(16);
    let mesh = box_mesh(1.0);
    let desc = frame_desc(3.0, [0.0; 4]);
    let mut mat = material(4, MATERIAL_DEPTH, [1.0, 1.0, 1.0, 0.5], 0);
    mat.depth_packing = DEPTH_PACKING_BASIC;
    h.submit(
        &desc,
        &[item(1, 4, 1, IDENTITY, 0.9)],
        &[mat],
        &mesh.uploads(1, false),
        &[],
    );
    h.render().expect("render");
    // r186 depth.glsl.js: gl_FragColor.a = opacity, no blending for an opaque material.
    assert_eq!(h.centre()[3], 128);
}
