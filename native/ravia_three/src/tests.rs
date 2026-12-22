//! Headless GPU test helpers plus the F0 clear-only path tests.

use crate::abi::{
    FrameInput, RaviaThreeDrawItem, RaviaThreeFrameDesc, RaviaThreeInfo, RaviaThreeMaterialMaps,
    RaviaThreeMaterialRecord, RaviaThreeRelease, RaviaThreeTexture, RaviaThreeUpload, ABI_VERSION,
    ATTR_INDEX, ATTR_NORMAL, ATTR_POSITION, COLOR_SPACE_SRGB, COMPONENT_F32, COMPONENT_U16,
    DRAW_COUNT_ALL, FRAME_ALPHA, FRAME_AUTO_CLEAR, FRAME_SORT_OBJECTS, ITEM_FRUSTUM_CULLED,
    MAT_DEPTH_TEST, MAT_DEPTH_WRITE, MAT_VISIBLE,
};
use crate::scene::Mat4;
use crate::{RenderFrame, RenderTargets, Renderer, RendererError};

const SIZE: u32 = 8;

pub fn device() -> (wgpu::Device, wgpu::Queue) {
    device_with(None)
}

/// A headless device, optionally with a reduced `max_buffer_size` limit.
pub fn device_with(max_buffer_size: Option<u64>) -> (wgpu::Device, wgpu::Queue) {
    let instance = wgpu::Instance::new(&wgpu::InstanceDescriptor::default());
    let adapter = pollster::block_on(instance.request_adapter(&wgpu::RequestAdapterOptions {
        power_preference: wgpu::PowerPreference::LowPower,
        compatible_surface: None,
        force_fallback_adapter: false,
    }))
    .expect("GPU adapter (ravia_three tests require a GPU, like ravia_native's headless tests)");
    let mut descriptor = wgpu::DeviceDescriptor {
        // The compressed formats the hosts request when available (plan F3a-3 K10).
        required_features: adapter.features() & crate::compressed_features(),
        ..wgpu::DeviceDescriptor::default()
    };
    if let Some(max) = max_buffer_size {
        descriptor.required_limits = wgpu::Limits {
            max_buffer_size: max,
            ..adapter.limits()
        };
    }
    pollster::block_on(adapter.request_device(&descriptor, None)).expect("device")
}

pub fn texture(
    device: &wgpu::Device,
    size: u32,
    samples: u32,
    format: wgpu::TextureFormat,
) -> wgpu::Texture {
    let mut usage = wgpu::TextureUsages::RENDER_ATTACHMENT;
    if samples == 1 && format == wgpu::TextureFormat::Rgba8Unorm {
        usage |= wgpu::TextureUsages::COPY_SRC;
    }
    device.create_texture(&wgpu::TextureDescriptor {
        label: Some("ravia_three_test_target"),
        size: wgpu::Extent3d {
            width: size,
            height: size,
            depth_or_array_layers: 1,
        },
        mip_level_count: 1,
        sample_count: samples,
        dimension: wgpu::TextureDimension::D2,
        format,
        usage,
        view_formats: &[],
    })
}

/// Reads a square `Rgba8Unorm` texture (≤ 64 px wide) as tightly packed RGBA rows.
pub fn read_pixels(device: &wgpu::Device, queue: &wgpu::Queue, tex: &wgpu::Texture) -> Vec<u8> {
    let size = tex.width();
    let buffer = device.create_buffer(&wgpu::BufferDescriptor {
        label: Some("ravia_three_test_readback"),
        size: 256 * u64::from(size),
        usage: wgpu::BufferUsages::COPY_DST | wgpu::BufferUsages::MAP_READ,
        mapped_at_creation: false,
    });
    let mut encoder = device.create_command_encoder(&wgpu::CommandEncoderDescriptor::default());
    encoder.copy_texture_to_buffer(
        tex.as_image_copy(),
        wgpu::TexelCopyBufferInfo {
            buffer: &buffer,
            layout: wgpu::TexelCopyBufferLayout {
                offset: 0,
                bytes_per_row: Some(256),
                rows_per_image: Some(size),
            },
        },
        tex.size(),
    );
    queue.submit(Some(encoder.finish()));
    let slice = buffer.slice(..);
    slice.map_async(wgpu::MapMode::Read, |r| r.expect("map"));
    device.poll(wgpu::Maintain::Wait);
    let data = slice.get_mapped_range();
    let row = size as usize * 4;
    (0..size as usize)
        .flat_map(|y| data[y * 256..y * 256 + row].iter().copied())
        .collect()
}

pub fn pixel(pixels: &[u8], size: u32, x: u32, y: u32) -> [u8; 4] {
    let i = ((y * size + x) * 4) as usize;
    [pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]]
}

pub fn assert_near(actual: [u8; 4], expected: [u8; 4], tolerance: u8, what: &str) {
    for c in 0..4 {
        assert!(
            actual[c].abs_diff(expected[c]) <= tolerance,
            "{what}: got {actual:?}, expected {expected:?} ±{tolerance}"
        );
    }
}

// ---- Scene helpers --------------------------------------------------------------------------

pub const IDENTITY: Mat4 = [
    1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 1.0,
];

pub fn translation(x: f32, y: f32, z: f32) -> Mat4 {
    let mut m = IDENTITY;
    m[12] = x;
    m[13] = y;
    m[14] = z;
    m
}

/// three.js `PerspectiveCamera` projection in the WebGPU coordinate system.
pub fn perspective(fov_deg: f32, aspect: f32, near: f32, far: f32) -> Mat4 {
    let top = near * (fov_deg.to_radians() * 0.5).tan();
    let (x, y) = (near / (top * aspect), near / top);
    let c = -far / (far - near);
    let d = -far * near / (far - near);
    [
        x, 0.0, 0.0, 0.0, 0.0, y, 0.0, 0.0, 0.0, 0.0, c, -1.0, 0.0, 0.0, d, 0.0,
    ]
}

/// A frame looking down -z from `(0, 0, distance)`, sRGB output, auto clear + sort.
pub fn frame_desc(distance: f32, clear: [f32; 4]) -> RaviaThreeFrameDesc {
    RaviaThreeFrameDesc {
        abi_version: ABI_VERSION,
        struct_size: std::mem::size_of::<RaviaThreeFrameDesc>() as u32,
        view: translation(0.0, 0.0, -distance),
        projection: perspective(75.0, 1.0, 0.1, 100.0),
        clear,
        flags: FRAME_AUTO_CLEAR | FRAME_SORT_OBJECTS | FRAME_ALPHA,
        tone_mapping: 0,
        exposure: 1.0,
        output_color_space: COLOR_SPACE_SRGB,
        pixel_ratio: 1.0,
        ..RaviaThreeFrameDesc::default()
    }
}

pub fn material(
    slot: u32,
    kind: u32,
    color: [f32; 4],
    extra_flags: u32,
) -> RaviaThreeMaterialRecord {
    RaviaThreeMaterialRecord {
        slot,
        kind,
        side: 0,
        flags: MAT_VISIBLE | MAT_DEPTH_TEST | MAT_DEPTH_WRITE | extra_flags,
        color,
        version: 1,
        ..RaviaThreeMaterialRecord::default()
    }
}

pub fn item(geometry: u32, material: u32, id: u32, world: Mat4, radius: f32) -> RaviaThreeDrawItem {
    RaviaThreeDrawItem {
        world,
        sphere: [world[12], world[13], world[14], radius],
        geometry,
        material,
        object_id: id,
        flags: ITEM_FRUSTUM_CULLED,
        draw_count: DRAW_COUNT_ALL,
        ..RaviaThreeDrawItem::default()
    }
}

/// CPU geometry (positions, normals, u16 index).
pub struct Mesh {
    pub position: Vec<f32>,
    pub normal: Vec<f32>,
    pub index: Vec<u16>,
}

impl Mesh {
    /// Whole-geometry uploads (pointers valid while `self` lives).
    pub fn uploads(&self, slot: u32, with_normal: bool) -> Vec<RaviaThreeUpload> {
        let f32_upload = |attribute, data: &[f32]| RaviaThreeUpload {
            geometry: slot,
            attribute,
            component: COMPONENT_F32,
            item_size: 3,
            count: (data.len() / 3) as u32,
            version: 1,
            data: data.as_ptr() as u64,
            byte_len: (data.len() * 4) as u64,
        };
        let mut out = vec![f32_upload(ATTR_POSITION, &self.position)];
        if with_normal {
            out.push(f32_upload(ATTR_NORMAL, &self.normal));
        }
        if !self.index.is_empty() {
            out.push(RaviaThreeUpload {
                geometry: slot,
                attribute: ATTR_INDEX,
                component: COMPONENT_U16,
                item_size: 1,
                count: self.index.len() as u32,
                version: 1,
                data: self.index.as_ptr() as u64,
                byte_len: (self.index.len() * 2) as u64,
            });
        }
        out
    }
}

/// Axis-aligned cube of edge `size` (24 vertices, CCW outside, like `BoxGeometry`).
pub fn box_mesh(size: f32) -> Mesh {
    let h = size * 0.5;
    let faces: [([f32; 3], [f32; 3], [f32; 3]); 6] = [
        ([1.0, 0.0, 0.0], [0.0, 0.0, -1.0], [0.0, 1.0, 0.0]),
        ([-1.0, 0.0, 0.0], [0.0, 0.0, 1.0], [0.0, 1.0, 0.0]),
        ([0.0, 1.0, 0.0], [1.0, 0.0, 0.0], [0.0, 0.0, -1.0]),
        ([0.0, -1.0, 0.0], [1.0, 0.0, 0.0], [0.0, 0.0, 1.0]),
        ([0.0, 0.0, 1.0], [1.0, 0.0, 0.0], [0.0, 1.0, 0.0]),
        ([0.0, 0.0, -1.0], [-1.0, 0.0, 0.0], [0.0, 1.0, 0.0]),
    ];
    let mut mesh = Mesh {
        position: Vec::new(),
        normal: Vec::new(),
        index: Vec::new(),
    };
    for (f, (n, u, v)) in faces.iter().enumerate() {
        for (su, sv) in [(-1.0f32, -1.0f32), (1.0, -1.0), (1.0, 1.0), (-1.0, 1.0)] {
            for k in 0..3 {
                mesh.position
                    .push(sv.mul_add(v[k], su.mul_add(u[k], n[k])) * h);
            }
            mesh.normal.extend_from_slice(n);
        }
        let base = (f * 4) as u16;
        mesh.index
            .extend_from_slice(&[base, base + 1, base + 2, base, base + 2, base + 3]);
    }
    mesh
}

/// UV sphere (three.js `SphereGeometry` vertex/index layout).
pub fn sphere_mesh(radius: f32, width_segments: u16, height_segments: u16) -> Mesh {
    let mut mesh = Mesh {
        position: Vec::new(),
        normal: Vec::new(),
        index: Vec::new(),
    };
    for iy in 0..=height_segments {
        let v = f32::from(iy) / f32::from(height_segments);
        for ix in 0..=width_segments {
            let u = f32::from(ix) / f32::from(width_segments);
            let (su, cu) = (u * std::f32::consts::TAU).sin_cos();
            let (sv, cv) = (v * std::f32::consts::PI).sin_cos();
            let p = [-radius * cu * sv, radius * cv, radius * su * sv];
            mesh.position.extend_from_slice(&p);
            let len = p.iter().map(|c| c * c).sum::<f32>().sqrt().max(1e-6);
            mesh.normal.extend(p.iter().map(|c| c / len));
        }
    }
    let row = width_segments + 1;
    for iy in 0..height_segments {
        for ix in 0..width_segments {
            let a = iy * row + ix + 1;
            let b = iy * row + ix;
            let c = (iy + 1) * row + ix;
            let d = (iy + 1) * row + ix + 1;
            if iy != 0 {
                mesh.index.extend_from_slice(&[a, b, d]);
            }
            if iy != height_segments - 1 {
                mesh.index.extend_from_slice(&[b, c, d]);
            }
        }
    }
    mesh
}

/// Renderer + device + a square `Rgba8Unorm` output, rendering through [`Renderer::render`].
pub struct Harness {
    pub device: wgpu::Device,
    pub queue: wgpu::Queue,
    pub output: wgpu::Texture,
    pub renderer: Renderer,
    pub size: u32,
    pub key: u64,
}

impl Harness {
    pub fn new(size: u32) -> Self {
        Self::with_max_buffer_size(size, None)
    }

    pub fn with_max_buffer_size(size: u32, max_buffer_size: Option<u64>) -> Self {
        let (device, queue) = device_with(max_buffer_size);
        let output = texture(&device, size, 1, wgpu::TextureFormat::Rgba8Unorm);
        Self {
            device,
            queue,
            output,
            renderer: Renderer::new(),
            size,
            key: 1,
        }
    }

    pub fn submit(
        &mut self,
        desc: &RaviaThreeFrameDesc,
        items: &[RaviaThreeDrawItem],
        materials: &[RaviaThreeMaterialRecord],
        uploads: &[RaviaThreeUpload],
        releases: &[RaviaThreeRelease],
    ) -> RaviaThreeInfo {
        // SAFETY: Upload pointers reference live test buffers for the duration of the call.
        let input = unsafe { FrameInput::new(desc, items, materials, uploads, releases) }
            .expect("valid frame");
        self.renderer.submit(&input).expect("submit")
    }

    /// [`Harness::submit`] with texture and material-maps records (ABI v3).
    #[allow(clippy::too_many_arguments)]
    pub fn submit_textured(
        &mut self,
        desc: &RaviaThreeFrameDesc,
        items: &[RaviaThreeDrawItem],
        materials: &[RaviaThreeMaterialRecord],
        uploads: &[RaviaThreeUpload],
        releases: &[RaviaThreeRelease],
        textures: &[RaviaThreeTexture],
        maps: &[RaviaThreeMaterialMaps],
    ) -> RaviaThreeInfo {
        // SAFETY: Upload and texture pointers reference live test buffers for the call.
        let input = unsafe {
            FrameInput::new(desc, items, materials, uploads, releases)
                .expect("valid frame")
                .with_textures(textures, maps)
        };
        self.renderer.submit(&input).expect("submit")
    }

    pub fn render(&mut self) -> Result<(), RendererError> {
        let view = self
            .output
            .create_view(&wgpu::TextureViewDescriptor::default());
        let mut encoder = self
            .device
            .create_command_encoder(&wgpu::CommandEncoderDescriptor::default());
        self.device.push_error_scope(wgpu::ErrorFilter::Validation);
        let result = self.renderer.render(RenderFrame {
            device: &self.device,
            queue: &self.queue,
            encoder: &mut encoder,
            targets: RenderTargets {
                color_view: &view,
                resolve_view: None,
                depth_view: None,
                sample_count: 1,
                color_format: wgpu::TextureFormat::Rgba8Unorm,
            },
            width_px: self.size,
            height_px: self.size,
            device_key: self.key,
        });
        if result.is_ok() {
            self.queue.submit(Some(encoder.finish()));
        }
        let error = pollster::block_on(self.device.pop_error_scope());
        assert!(error.is_none(), "wgpu validation error: {error:?}");
        result
    }

    pub fn pixels(&self) -> Vec<u8> {
        read_pixels(&self.device, &self.queue, &self.output)
    }

    pub fn centre(&self) -> [u8; 4] {
        pixel(&self.pixels(), self.size, self.size / 2, self.size / 2)
    }
}

// ---- F0 clear-only path ---------------------------------------------------------------------

fn render_clear(
    renderer: &mut Renderer,
    device: &wgpu::Device,
    queue: &wgpu::Queue,
    targets: RenderTargets<'_>,
    key: u64,
) -> Result<(), RendererError> {
    let mut encoder = device.create_command_encoder(&wgpu::CommandEncoderDescriptor::default());
    let result = renderer.render(RenderFrame {
        device,
        queue,
        encoder: &mut encoder,
        targets,
        width_px: SIZE,
        height_px: SIZE,
        device_key: key,
    });
    queue.submit(Some(encoder.finish()));
    result
}

#[test]
fn clears_single_sample_target_with_depth() {
    let (device, queue) = device();
    let color = texture(&device, SIZE, 1, wgpu::TextureFormat::Rgba8Unorm);
    let depth = texture(&device, SIZE, 1, wgpu::TextureFormat::Depth24Plus);
    let color_view = color.create_view(&wgpu::TextureViewDescriptor::default());
    let depth_view = depth.create_view(&wgpu::TextureViewDescriptor::default());
    let mut renderer = Renderer::default();
    renderer.set_clear_color(1.0, 0.0, 0.0, 1.0);
    assert_eq!(renderer.device_key(), None);
    let targets = RenderTargets {
        color_view: &color_view,
        resolve_view: None,
        depth_view: Some(&depth_view),
        sample_count: 1,
        color_format: wgpu::TextureFormat::Rgba8Unorm,
    };
    render_clear(&mut renderer, &device, &queue, targets, 7).expect("render");
    assert_eq!(
        pixel(&read_pixels(&device, &queue, &color), SIZE, 0, 0),
        [255, 0, 0, 255]
    );
    assert_eq!(renderer.device_key(), Some(7));
}

#[test]
fn resolves_msaa_clear_and_tracks_device_key_changes() {
    let (device, queue) = device();
    let msaa = texture(&device, SIZE, 4, wgpu::TextureFormat::Rgba8Unorm);
    let resolve = texture(&device, SIZE, 1, wgpu::TextureFormat::Rgba8Unorm);
    let depth = texture(&device, SIZE, 4, wgpu::TextureFormat::Depth24Plus);
    let msaa_view = msaa.create_view(&wgpu::TextureViewDescriptor::default());
    let resolve_view = resolve.create_view(&wgpu::TextureViewDescriptor::default());
    let depth_view = depth.create_view(&wgpu::TextureViewDescriptor::default());
    let mut renderer = Renderer::new();
    renderer.set_clear_color(0.0, 0.0, 1.0, 1.0);
    assert_eq!(renderer.clear_color(), wgpu::Color::BLUE);

    for (key, epoch) in [(1, 0), (1, 0), (2, 1)] {
        let targets = RenderTargets {
            color_view: &msaa_view,
            resolve_view: Some(&resolve_view),
            depth_view: Some(&depth_view),
            sample_count: 4,
            color_format: wgpu::TextureFormat::Rgba8Unorm,
        };
        render_clear(&mut renderer, &device, &queue, targets, key).expect("render");
        assert_eq!(renderer.device_key(), Some(key));
        assert_eq!(renderer.resync_epoch(), epoch);
    }
    assert_eq!(
        pixel(&read_pixels(&device, &queue, &resolve), SIZE, 0, 0),
        [0, 0, 255, 255]
    );
}

#[test]
fn rejects_inconsistent_targets() {
    let (device, queue) = device();
    let color = texture(&device, SIZE, 1, wgpu::TextureFormat::Rgba8Unorm);
    let view = color.create_view(&wgpu::TextureViewDescriptor::default());
    let mut renderer = Renderer::new();
    let cases = [
        (4, None),        // multisampled without resolve
        (1, Some(&view)), // resolve on a single-sample target
        (2, None),        // unsupported sample count
    ];
    for (sample_count, resolve_view) in cases {
        let targets = RenderTargets {
            color_view: &view,
            resolve_view,
            depth_view: None,
            sample_count,
            color_format: wgpu::TextureFormat::Rgba8Unorm,
        };
        assert_eq!(
            render_clear(&mut renderer, &device, &queue, targets, 1),
            Err(RendererError::InvalidTargets)
        );
    }
    assert_eq!(renderer.device_key(), None);
    assert_eq!(
        RendererError::InvalidTargets.to_string(),
        "invalid render targets"
    );
    assert_eq!(
        RendererError::Unsupported.to_string(),
        "device unsupported by the 3D renderer"
    );
    assert_eq!(RendererError::RenderFailed.to_string(), "3D render failed");
}
