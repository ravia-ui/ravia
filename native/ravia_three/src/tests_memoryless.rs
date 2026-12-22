//! Memoryless scene attachments (plan m10c F3a-3 iPhone memory delta, must-fail 1–4): same pixels as
//! ordinary targets, real savings, and the one-way switch to ordinary textures.

use crate::abi::{
    RaviaThreeFrameDesc, FRAME_AUTO_CLEAR, FRAME_MULTISAMPLE, INFO_DEVICE_READY, MATERIAL_BASIC,
};
use crate::budget::BudgetPool;
use crate::device_memory::device_allocated_bytes;
use crate::targets::target_bytes;
use crate::targets_memoryless::{Backing, MAX_TRIANGLES};
use crate::tests::{box_mesh, frame_desc, item, material, translation, Harness};
use crate::Renderer;

const RED: [f32; 4] = [1.0, 0.0, 0.0, 1.0];
const GREEN: [f32; 4] = [0.0, 1.0, 0.0, 1.0];

/// Whether this machine's GPU gets memoryless targets (Apple silicon Metal).
fn supported(h: &Harness) -> bool {
    #[cfg(target_vendor = "apple")]
    {
        // SAFETY: the callback only reads a GPU family of the lent hal device.
        unsafe {
            h.device.as_hal::<wgpu::hal::api::Metal, _, _>(|hal| {
                hal.is_some_and(|d| {
                    d.raw_device()
                        .lock()
                        .supports_family(metal::MTLGPUFamily::Apple4)
                })
            })
        }
    }
    #[cfg(not(target_vendor = "apple"))]
    {
        let _ = h;
        false
    }
}

fn desc(size: u32) -> RaviaThreeFrameDesc {
    let mut desc = frame_desc(3.0, [0.1, 0.2, 0.3, 1.0]);
    desc.width = size as f32;
    desc.height = size as f32;
    desc.flags |= FRAME_MULTISAMPLE;
    desc
}

/// Two overlapping boxes, so both colour coverage and depth testing show in the pixels.
fn scene(size: u32, backing: Backing) -> Harness {
    let mut h = Harness::new(size);
    h.renderer = Renderer::with_budget_pool(Box::leak(Box::new(BudgetPool::new(u64::MAX))));
    h.renderer.targets_mut().set_backing(backing);
    h.render().expect("warm-up clear");
    let mesh = box_mesh(1.0);
    let info = h.submit(
        &desc(size),
        &boxes(),
        &[
            material(1, MATERIAL_BASIC, RED, 0),
            material(2, MATERIAL_BASIC, GREEN, 0),
        ],
        &mesh.uploads(1, false),
        &[],
    );
    assert_eq!(info.errors, 0);
    h
}

fn boxes() -> [crate::abi::RaviaThreeDrawItem; 2] {
    [
        item(1, 1, 1, translation(-0.3, 0.1, 0.0), 0.9),
        item(1, 2, 2, translation(0.3, -0.1, -0.7), 0.9),
    ]
}

fn frame(h: &mut Harness, desc: &RaviaThreeFrameDesc) {
    let info = h.submit(desc, &boxes(), &[], &[], &[]);
    assert_eq!(info.errors, 0);
    h.render().expect("render");
}

fn memoryless(h: &mut Harness) -> bool {
    h.renderer
        .targets_mut()
        .current()
        .expect("targets")
        .memoryless
}

#[test]
fn memoryless_targets_draw_the_same_pixels_and_save_the_multisampled_bytes() {
    let mut pixels = Vec::new();
    let mut added = Vec::new();
    for backing in [Backing::Transient, Backing::Ordinary] {
        let mut h = scene(64, backing);
        assert_eq!(h.renderer.targets_mut().allocations(), 0);
        for _ in 0..3 {
            frame(&mut h, &desc(64));
        }
        assert_eq!(
            memoryless(&mut h),
            backing == Backing::Transient && supported(&h)
        );
        // The admission charge does not depend on the backing.
        assert_eq!(
            h.renderer.query_info().target_bytes,
            target_bytes(64, 64, 4)
        );
        pixels.push(h.pixels());

        let before = device_allocated_bytes(&h.device);
        let set = crate::targets::SceneTargets::allocate(&h.device, 1024, 1024, 4, backing)
            .expect("targets");
        added.push(device_allocated_bytes(&h.device) - before);
        drop(set);
    }
    assert_eq!(pixels[0], pixels[1]);
    let probe = Harness::new(8);
    if supported(&probe) {
        // 48 of 56 B/px disappear (stop condition b asks for at least 90 % of them).
        let saved = added[1] - added[0];
        assert!(saved * 10 >= 48 * 1024 * 1024 * 9, "{added:?}");
    } else {
        assert_eq!(added[0], added[1]);
    }
}

#[test]
fn keeping_the_attachments_moves_to_ordinary_targets_once_and_for_good() {
    let mut h = scene(64, Backing::Transient);
    frame(&mut h, &desc(64));
    let first = h.renderer.targets_mut().allocations();
    let switched = first + u64::from(memoryless(&mut h));

    let mut keep = desc(64);
    keep.flags &= !FRAME_AUTO_CLEAR;
    for _ in 0..3 {
        frame(&mut h, &keep);
        assert!(!memoryless(&mut h));
        assert_eq!(h.renderer.targets_mut().allocations(), switched);
    }
    // Clearing again keeps the ordinary set, also across a resize.
    frame(&mut h, &desc(64));
    assert_eq!(h.renderer.targets_mut().allocations(), switched);
    frame(&mut h, &desc(128));
    assert!(!memoryless(&mut h));
    assert_eq!(h.renderer.query_info().flags, INFO_DEVICE_READY);
}

/// A heavy frame through the real renderer: ordinary targets before the pass is recorded, the same
/// pixels, one reallocation, and no way back.
#[test]
fn a_frame_over_the_triangle_limit_draws_on_ordinary_targets_for_good() {
    let mut h = scene(64, Backing::Transient);
    frame(&mut h, &desc(64));
    let light = h.pixels();
    let switched = h.renderer.targets_mut().allocations() + u64::from(memoryless(&mut h));

    // The same boxes with every face repeated, so both draws together pass the limit.
    let mut heavy = box_mesh(1.0);
    let repeats = (MAX_TRIANGLES / 2) as usize / (heavy.index.len() / 3) + 1;
    heavy.index = heavy.index.repeat(repeats);
    let mut uploads = heavy.uploads(1, false);
    for upload in &mut uploads {
        upload.version = 2;
    }
    let info = h.submit(&desc(64), &boxes(), &[], &uploads, &[]);
    assert_eq!(info.errors, 0);
    assert!(
        u64::from(info.triangles) > MAX_TRIANGLES,
        "{}",
        info.triangles
    );
    h.render().expect("heavy frame");
    assert!(!memoryless(&mut h));
    assert_eq!(h.renderer.targets_mut().allocations(), switched);
    assert_eq!(h.pixels(), light);

    for _ in 0..3 {
        frame(&mut h, &desc(64));
        assert_eq!(h.renderer.targets_mut().allocations(), switched);
    }
    // A light scene again: the switch is sticky.
    let mut one = boxes()[0];
    one.geometry = 3;
    let light_mesh = box_mesh(1.0);
    let info = h.submit(&desc(64), &[one], &[], &light_mesh.uploads(3, false), &[]);
    assert_eq!(info.triangles, 12);
    h.render().expect("light frame");
    assert!(!memoryless(&mut h));
    assert_eq!(h.renderer.targets_mut().allocations(), switched);
}

#[test]
fn memoryless_targets_survive_resizes_and_a_device_change() {
    let mut h = scene(64, Backing::Transient);
    let expected = supported(&h);
    for size in [64, 128, 192, 64] {
        frame(&mut h, &desc(size));
        assert_eq!(memoryless(&mut h), expected, "size {size}");
    }
    // A new device key drops everything; the next scene frame allocates on the new device.
    let (device, queue) = crate::tests::device();
    let old = std::mem::replace(&mut h.device, device);
    h.queue = queue;
    h.output = crate::tests::texture(&h.device, 64, 1, wgpu::TextureFormat::Rgba8Unorm);
    h.key = 2;
    h.render().expect("device change");
    drop(old);
    let mesh = box_mesh(1.0);
    h.submit(&desc(64), &boxes(), &[], &mesh.uploads(1, false), &[]);
    h.render().expect("render on the new device");
    assert_eq!(memoryless(&mut h), expected);
}

#[test]
fn only_light_clearing_frames_stay_transient() {
    let start = Backing::Transient;
    assert_eq!(start.after(true, MAX_TRIANGLES), Backing::Transient);
    assert_eq!(start.after(true, MAX_TRIANGLES + 1), Backing::Ordinary);
    assert_eq!(start.after(false, 0), Backing::Ordinary);
    assert_eq!(Backing::Ordinary.after(true, 0), Backing::Ordinary);
}

/// Metal rejects what a memoryless attachment cannot do, and the guard refuses other textures.
#[test]
fn only_multisampled_attachments_become_memoryless() {
    let h = Harness::new(8);
    let desc = |samples, format, usage| wgpu::TextureDescriptor {
        label: None,
        size: wgpu::Extent3d {
            width: 64,
            height: 64,
            depth_or_array_layers: 1,
        },
        mip_level_count: 1,
        sample_count: samples,
        dimension: wgpu::TextureDimension::D2,
        format,
        usage,
        view_formats: &[],
    };
    let attach = wgpu::TextureUsages::RENDER_ATTACHMENT;
    let sampled = attach | wgpu::TextureUsages::TEXTURE_BINDING;
    let make = |d| crate::targets_memoryless::attachment(&h.device, &d).is_some();
    assert_eq!(
        make(desc(4, wgpu::TextureFormat::Rgba16Float, attach)),
        supported(&h)
    );
    assert!(!make(desc(1, wgpu::TextureFormat::Rgba16Float, attach)));
    assert!(!make(desc(4, wgpu::TextureFormat::Rgba16Float, sampled)));
    assert!(!make(desc(4, wgpu::TextureFormat::Rgba8Unorm, attach)));
}

/// The hard-coded Metal formats must stay the ones wgpu-hal picks, or the pipelines would not match.
#[cfg(target_vendor = "apple")]
#[test]
fn memoryless_attachments_use_the_pixel_formats_wgpu_picks() {
    let h = Harness::new(8);
    if !supported(&h) {
        return;
    }
    let raw_format = |texture: &wgpu::Texture| {
        // SAFETY: the callback only reads the pixel format of the lent hal texture.
        unsafe {
            texture.as_hal::<wgpu::hal::api::Metal, _, _>(|raw| {
                raw.expect("a Metal texture").raw_handle().pixel_format()
            })
        }
    };
    for format in [
        wgpu::TextureFormat::Rgba16Float,
        wgpu::TextureFormat::Depth24Plus,
    ] {
        let desc = wgpu::TextureDescriptor {
            label: None,
            size: wgpu::Extent3d {
                width: 64,
                height: 64,
                depth_or_array_layers: 1,
            },
            mip_level_count: 1,
            sample_count: 4,
            dimension: wgpu::TextureDimension::D2,
            format,
            usage: wgpu::TextureUsages::RENDER_ATTACHMENT,
            view_formats: &[],
        };
        let ours = crate::targets_memoryless::attachment(&h.device, &desc).expect("memoryless");
        let theirs = h.device.create_texture(&desc);
        assert_eq!(raw_format(&ours), raw_format(&theirs), "{format:?}");
    }
}
