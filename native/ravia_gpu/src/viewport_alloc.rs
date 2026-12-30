//! OOM-scoped offscreen viewport texture allocation and the shared VRAM byte formula.
//!
//! A slot owns the composited single-sample `Rgba8Unorm` texture, an optional 4× MSAA color
//! attachment, and an optional `Depth24Plus` attachment matching the viewport sample count.

use ravia_frame::abi::RaviaStatus;

#[cfg(any(test, feature = "test-support"))]
use super::viewport::ViewportAllocFault;

/// MSAA sample count supported by `<GpuViewport>` besides `1`.
pub const VIEWPORT_MSAA_SAMPLES: u32 = 4;

/// Bytes per pixel for both `Rgba8Unorm` and `Depth24Plus` budget accounting.
const BYTES_PER_PIXEL: u64 = 4;

/// Freshly allocated GPU backing for one viewport slot.
pub(super) struct AllocatedBacking {
    pub(super) color_texture: wgpu::Texture,
    pub(super) color_view: wgpu::TextureView,
    pub(super) bind_group: wgpu::BindGroup,
    pub(super) msaa_color_texture: Option<wgpu::Texture>,
    pub(super) msaa_color_view: Option<wgpu::TextureView>,
    pub(super) depth_texture: Option<wgpu::Texture>,
    pub(super) depth_view: Option<wgpu::TextureView>,
}

impl AllocatedBacking {
    fn destroy(self) {
        self.color_texture.destroy();
        if let Some(t) = self.msaa_color_texture {
            t.destroy();
        }
        if let Some(t) = self.depth_texture {
            t.destroy();
        }
    }
}

/// Returns the resident VRAM bytes of one internally backed viewport:
/// `w*h*4` (resolve) `+ (s == 4 ? w*h*16 : 0)` (MSAA color) `+ (depth ? w*h*4*s : 0)`.
///
/// Must stay identical to the managed `GpuViewportManager.EstimateSlotBytes`.
/// Returns `None` on arithmetic overflow.
#[must_use]
pub const fn viewport_backing_bytes(
    width: u32,
    height: u32,
    has_depth: bool,
    sample_count: u32,
) -> Option<u64> {
    let Some(pixels) = (width as u64).checked_mul(height as u64) else {
        return None;
    };
    let Some(color) = pixels.checked_mul(BYTES_PER_PIXEL) else {
        return None;
    };
    let samples = sample_count as u64;
    let msaa = if sample_count > 1 {
        match color.checked_mul(samples) {
            Some(v) => v,
            None => return None,
        }
    } else {
        0
    };
    let depth = if has_depth {
        match color.checked_mul(samples) {
            Some(v) => v,
            None => return None,
        }
    } else {
        0
    };
    match color.checked_add(msaa) {
        Some(v) => v.checked_add(depth),
        None => None,
    }
}

/// Runs `op` inside a `wgpu::ErrorFilter::OutOfMemory` scope and reports whether it OOM'd.
pub(super) fn run_oom_scoped<T>(
    device: &wgpu::Device,
    op: impl FnOnce() -> T,
    #[cfg(any(test, feature = "test-support"))] inject_oom: bool,
) -> (T, bool) {
    device.push_error_scope(wgpu::ErrorFilter::OutOfMemory);
    let val = op();
    let oom = pollster::block_on(device.pop_error_scope()).is_some();
    #[cfg(any(test, feature = "test-support"))]
    let oom = oom || inject_oom;
    (val, oom)
}

/// Shape of one viewport attachment texture.
struct AttachmentDesc {
    label: &'static str,
    width: u32,
    height: u32,
    sample_count: u32,
    format: wgpu::TextureFormat,
    usage: wgpu::TextureUsages,
}

fn create_attachment(
    device: &wgpu::Device,
    desc: &AttachmentDesc,
    #[cfg(any(test, feature = "test-support"))] fail_texture: bool,
    #[cfg(any(test, feature = "test-support"))] fail_view: bool,
) -> Result<(wgpu::Texture, wgpu::TextureView), RaviaStatus> {
    let (texture, oom) = run_oom_scoped(
        device,
        || {
            device.create_texture(&wgpu::TextureDescriptor {
                label: Some(desc.label),
                size: wgpu::Extent3d {
                    width: desc.width,
                    height: desc.height,
                    depth_or_array_layers: 1,
                },
                mip_level_count: 1,
                sample_count: desc.sample_count,
                dimension: wgpu::TextureDimension::D2,
                format: desc.format,
                usage: desc.usage,
                view_formats: &[],
            })
        },
        #[cfg(any(test, feature = "test-support"))]
        fail_texture,
    );
    if oom {
        texture.destroy();
        return Err(RaviaStatus::OutOfMemory);
    }
    let (view, view_oom) = run_oom_scoped(
        device,
        || texture.create_view(&wgpu::TextureViewDescriptor::default()),
        #[cfg(any(test, feature = "test-support"))]
        fail_view,
    );
    if view_oom {
        texture.destroy();
        return Err(RaviaStatus::OutOfMemory);
    }
    Ok((texture, view))
}

/// Allocates a complete viewport backing. On any failure every texture created so far is
/// destroyed before returning [`RaviaStatus::OutOfMemory`].
///
/// # Errors
/// Returns [`RaviaStatus::OutOfMemory`] when any GPU allocation fails.
pub(super) fn allocate_backing(
    device: &wgpu::Device,
    standalone_layout: &wgpu::BindGroupLayout,
    physical_width: u32,
    physical_height: u32,
    has_depth: bool,
    sample_count: u32,
    #[cfg(any(test, feature = "test-support"))] fault: ViewportAllocFault,
) -> Result<AllocatedBacking, RaviaStatus> {
    // Scope and verify every fallible GPU resource allocation before passing its result
    // downstream, preventing uncaptured OOM or secondary validation panics.
    let (color_texture, color_view) = create_attachment(
        device,
        &AttachmentDesc {
            label: "ravia_viewport_color",
            width: physical_width,
            height: physical_height,
            sample_count: 1,
            format: wgpu::TextureFormat::Rgba8Unorm,
            usage: wgpu::TextureUsages::RENDER_ATTACHMENT
                | wgpu::TextureUsages::TEXTURE_BINDING
                | wgpu::TextureUsages::COPY_DST,
        },
        #[cfg(any(test, feature = "test-support"))]
        (fault == ViewportAllocFault::FailNextColor),
        #[cfg(any(test, feature = "test-support"))]
        (fault == ViewportAllocFault::FailNextColorView),
    )?;

    let (bind_group, bg_oom) = run_oom_scoped(
        device,
        || {
            device.create_bind_group(&wgpu::BindGroupDescriptor {
                label: Some("ravia_viewport_bind_group"),
                layout: standalone_layout,
                entries: &[wgpu::BindGroupEntry {
                    binding: 0,
                    resource: wgpu::BindingResource::TextureView(&color_view),
                }],
            })
        },
        #[cfg(any(test, feature = "test-support"))]
        (fault == ViewportAllocFault::FailNextBindGroup),
    );
    if bg_oom {
        color_texture.destroy();
        return Err(RaviaStatus::OutOfMemory);
    }

    let mut backing = AllocatedBacking {
        color_texture,
        color_view,
        bind_group,
        msaa_color_texture: None,
        msaa_color_view: None,
        depth_texture: None,
        depth_view: None,
    };

    if sample_count > 1 {
        match create_attachment(
            device,
            &AttachmentDesc {
                label: "ravia_viewport_msaa_color",
                width: physical_width,
                height: physical_height,
                sample_count,
                format: wgpu::TextureFormat::Rgba8Unorm,
                usage: wgpu::TextureUsages::RENDER_ATTACHMENT,
            },
            #[cfg(any(test, feature = "test-support"))]
            (fault == ViewportAllocFault::FailNextMsaaColor),
            #[cfg(any(test, feature = "test-support"))]
            (fault == ViewportAllocFault::FailNextMsaaColorView),
        ) {
            Ok((texture, view)) => {
                backing.msaa_color_texture = Some(texture);
                backing.msaa_color_view = Some(view);
            }
            Err(status) => {
                backing.destroy();
                return Err(status);
            }
        }
    }

    if has_depth {
        match create_attachment(
            device,
            &AttachmentDesc {
                label: "ravia_viewport_depth",
                width: physical_width,
                height: physical_height,
                sample_count,
                format: wgpu::TextureFormat::Depth24Plus,
                usage: wgpu::TextureUsages::RENDER_ATTACHMENT,
            },
            #[cfg(any(test, feature = "test-support"))]
            (fault == ViewportAllocFault::FailNextDepth),
            #[cfg(any(test, feature = "test-support"))]
            (fault == ViewportAllocFault::FailNextDepthView),
        ) {
            Ok((texture, view)) => {
                backing.depth_texture = Some(texture);
                backing.depth_view = Some(view);
            }
            Err(status) => {
                backing.destroy();
                return Err(status);
            }
        }
    }

    Ok(backing)
}

/// Probes whether `adapter` supports 4× MSAA render attachments for both viewport formats.
#[must_use]
pub fn probe_msaa4_support(adapter: &wgpu::Adapter) -> bool {
    [
        wgpu::TextureFormat::Rgba8Unorm,
        wgpu::TextureFormat::Depth24Plus,
    ]
    .iter()
    .all(|&format| {
        adapter
            .get_texture_format_features(format)
            .flags
            .sample_count_supported(VIEWPORT_MSAA_SAMPLES)
    })
}
