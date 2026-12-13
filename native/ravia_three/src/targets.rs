//! Renderer-owned HDR scene targets (plan B1): `Rgba16Float` colour (4× MSAA when requested),
//! `Depth24Plus` with the same sample count, and a single-sample `Rgba16Float` resolve texture
//! the output pass samples. Sizes are bucketed up to 64-px steps; the scene renders into the
//! used sub-rectangle.

/// Bucket granularity of target sizes in physical pixels.
pub const BUCKET: u32 = 64;

/// HDR colour format of the scene targets (r186 `HalfFloatType` output target).
pub const HDR_FORMAT: wgpu::TextureFormat = wgpu::TextureFormat::Rgba16Float;
/// Depth format (r186 `depth24plus`).
pub const DEPTH_FORMAT: wgpu::TextureFormat = wgpu::TextureFormat::Depth24Plus;

/// Rounds `px` up to the next multiple of [`BUCKET`] (at least one bucket).
#[must_use]
pub const fn bucket(px: u32) -> u32 {
    if px == 0 {
        BUCKET
    } else {
        px.div_ceil(BUCKET).saturating_mul(BUCKET)
    }
}

/// Bytes of a target set (plan B11 cost formula): `w×h×(samples×(8+4) + (samples>1 ? 8 : 0))`.
#[must_use]
pub fn target_bytes(width: u32, height: u32, samples: u32) -> u64 {
    let per_px = u64::from(samples) * 12 + if samples > 1 { 8 } else { 0 };
    u64::from(width) * u64::from(height) * per_px
}

/// One allocated target set.
pub struct SceneTargets {
    /// Allocated (bucketed) width.
    pub width: u32,
    /// Allocated (bucketed) height.
    pub height: u32,
    /// Sample count (`1` or `4`).
    pub samples: u32,
    /// Multisampled colour view (`samples > 1` only).
    pub msaa_view: Option<wgpu::TextureView>,
    /// Single-sample HDR colour (the MSAA resolve target, or the colour attachment at 1×).
    pub resolve_view: wgpu::TextureView,
    /// Depth view with `samples` samples.
    pub depth_view: wgpu::TextureView,
    /// [`target_bytes`] of this set.
    pub bytes: u64,
    /// Generation of this set (output bind groups key on it).
    pub generation: u64,
}

fn texture(
    device: &wgpu::Device,
    label: &str,
    width: u32,
    height: u32,
    samples: u32,
    format: wgpu::TextureFormat,
    usage: wgpu::TextureUsages,
) -> wgpu::TextureView {
    device
        .create_texture(&wgpu::TextureDescriptor {
            label: Some(label),
            size: wgpu::Extent3d {
                width,
                height,
                depth_or_array_layers: 1,
            },
            mip_level_count: 1,
            sample_count: samples,
            dimension: wgpu::TextureDimension::D2,
            format,
            usage,
            view_formats: &[],
        })
        .create_view(&wgpu::TextureViewDescriptor::default())
}

impl SceneTargets {
    /// Allocates a target set inside out-of-memory + validation error scopes.
    ///
    /// Returns `None` when allocation failed.
    #[must_use]
    pub fn allocate(device: &wgpu::Device, width: u32, height: u32, samples: u32) -> Option<Self> {
        device.push_error_scope(wgpu::ErrorFilter::OutOfMemory);
        device.push_error_scope(wgpu::ErrorFilter::Validation);
        let attach = wgpu::TextureUsages::RENDER_ATTACHMENT;
        let msaa_view = (samples > 1).then(|| {
            texture(
                device,
                "ravia_three_msaa",
                width,
                height,
                samples,
                HDR_FORMAT,
                attach,
            )
        });
        let resolve_view = texture(
            device,
            "ravia_three_hdr",
            width,
            height,
            1,
            HDR_FORMAT,
            attach | wgpu::TextureUsages::TEXTURE_BINDING,
        );
        let depth_view = texture(
            device,
            "ravia_three_depth",
            width,
            height,
            samples,
            DEPTH_FORMAT,
            attach,
        );
        let validation = crate::pipelines::pop_error_scope(device);
        let oom = crate::pipelines::pop_error_scope(device);
        if validation || oom {
            return None;
        }
        Some(Self {
            width,
            height,
            samples,
            msaa_view,
            resolve_view,
            depth_view,
            bytes: target_bytes(width, height, samples),
            generation: 0,
        })
    }
}

/// Target cache: recreated only when the bucketed size or sample count changes.
#[derive(Default)]
pub struct Targets {
    current: Option<SceneTargets>,
    /// `true` when the last allocation fell back from 4× to 1×.
    pub degraded: bool,
    /// Incremented whenever the target set is replaced.
    generation: u64,
}

impl Targets {
    /// Returns targets covering `used_w × used_h` at `samples`, (re)allocating when the bucket
    /// changed. A failed 4× allocation retries at 1× (`degraded`). Old targets are dropped before
    /// new ones are allocated. Returns `None` when even 1× fails.
    pub fn ensure(
        &mut self,
        device: &wgpu::Device,
        used_w: u32,
        used_h: u32,
        samples: u32,
    ) -> Option<&SceneTargets> {
        let max = device.limits().max_texture_dimension_2d;
        let width = bucket(used_w).min(max);
        let height = bucket(used_h).min(max);
        let fits = self.current.as_ref().is_some_and(|t| {
            t.width == width
                && t.height == height
                && (t.samples == samples || (self.degraded && t.samples == 1))
        });
        if !fits {
            self.current = None;
            self.generation += 1;
            self.degraded = false;
            let mut allocated = SceneTargets::allocate(device, width, height, samples);
            if allocated.is_none() && samples > 1 {
                allocated = SceneTargets::allocate(device, width, height, 1);
                self.degraded = allocated.is_some();
            }
            if let Some(t) = allocated.as_mut() {
                t.generation = self.generation;
            }
            self.current = allocated;
        }
        self.current.as_ref()
    }

    /// Current targets, if any.
    pub const fn current(&self) -> Option<&SceneTargets> {
        self.current.as_ref()
    }

    /// Drops the targets (device change / reset).
    pub fn drop_gpu(&mut self) {
        self.current = None;
        self.degraded = false;
        self.generation += 1;
    }
}
