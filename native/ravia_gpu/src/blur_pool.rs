//! Lazy-allocated, bounded GPU scratch texture pool for `M6c.1a` Dual-Kawase `BackdropFilter`
//! and Path-B viewport-aligned half-res foreground `blur-*` passes.
//!
//! Allocates `0` textures on blur-free frames, auto-releases after 60 consecutive blur-free frames,
//! and frees immediately on `trim_image_cache(aggressive: true)`, `detach_context`, and `resize`.

/// Number of half-res chained Dual-Kawase pyramid levels (`1/2`, `1/4`, `1/8`, `1/16`).
pub const KAWASE_PYRAMID_LEVELS: usize = 4;

/// Maximum active blur passes executed in a single frame (excess passes degrade safely).
pub const MAX_BLUR_PASSES_PER_FRAME: usize = 16;

/// Consecutive blur-free frames before lazily allocated scratch textures are released automatically.
pub const BLUR_POOL_IDLE_RELEASE_FRAMES: u32 = 60;

/// Resident GPU scratch textures for a specific `(width_px, height_px, format)` target.
pub struct BlurPoolTextures {
    pub width_px: u32,
    pub height_px: u32,
    pub scene_tex: wgpu::Texture,
    pub scene_view: wgpu::TextureView,
    pub scene_bind_group: wgpu::BindGroup,
    pub scene_copy: Option<(wgpu::Texture, wgpu::BindGroup)>,
    pub fg_view: wgpu::TextureView,
    pub fg_bind_group: wgpu::BindGroup,
    pub fg_width: u32,
    pub fg_height: u32,
    pub pyramid_views: [wgpu::TextureView; KAWASE_PYRAMID_LEVELS],
    pub pyramid_bind_groups: [wgpu::BindGroup; KAWASE_PYRAMID_LEVELS],
    pub pyramid_sizes: [(u32, u32); KAWASE_PYRAMID_LEVELS],
    #[cfg(any(test, feature = "test-support"))]
    pub estimated_bytes: u64,
}

/// Lazy-allocated bounded GPU scratch pool owned by [`super::SharedRenderer`].
pub struct BlurScratchPool {
    target_format: wgpu::TextureFormat,
    textures: Option<BlurPoolTextures>,
    blur_free_streak: u32,
}

impl BlurScratchPool {
    #[must_use]
    pub const fn new(target_format: wgpu::TextureFormat) -> Self {
        Self {
            target_format,
            textures: None,
            blur_free_streak: 0,
        }
    }

    /// Target surface/headless pixel format matched by this pool.
    #[must_use]
    pub const fn target_format(&self) -> wgpu::TextureFormat {
        self.target_format
    }

    /// Estimated resident GPU VRAM bytes currently held by this scratch pool (`0` when released).
    #[cfg(any(test, feature = "test-support"))]
    #[must_use]
    pub fn resident_bytes(&self) -> u64 {
        self.textures.as_ref().map_or(0, |t| t.estimated_bytes)
    }

    /// Releases all resident scratch textures immediately (called on resize, detach, and aggressive trim).
    pub fn release(&mut self) {
        self.textures = None;
        self.blur_free_streak = 0;
    }

    /// Records a blur-free frame and auto-releases resident scratch textures after [`BLUR_POOL_IDLE_RELEASE_FRAMES`].
    pub fn record_blur_free_frame(&mut self) {
        if self.textures.is_none() {
            return;
        }
        self.blur_free_streak = self.blur_free_streak.saturating_add(1);
        if self.blur_free_streak >= BLUR_POOL_IDLE_RELEASE_FRAMES {
            self.release();
        }
    }

    /// Returns resident pool textures when allocated.
    #[must_use]
    pub const fn textures(&self) -> Option<&BlurPoolTextures> {
        self.textures.as_ref()
    }

    /// Ensures scratch textures exist matching `(width_px, height_px)`.
    #[allow(clippy::too_many_arguments)]
    pub fn ensure(
        &mut self,
        device: &wgpu::Device,
        blur_bind_group_layout: &wgpu::BindGroupLayout,
        sampler: &wgpu::Sampler,
        uniform_buffer: &wgpu::Buffer,
        uniform_stride: wgpu::BufferAddress,
        width_px: u32,
        height_px: u32,
    ) {
        self.blur_free_streak = 0;
        let w = width_px.max(1);
        let h = height_px.max(1);
        let needs_alloc = self
            .textures
            .as_ref()
            .is_none_or(|t| t.width_px != w || t.height_px != h);
        if needs_alloc {
            self.textures = Some(Self::allocate(
                device,
                self.target_format,
                blur_bind_group_layout,
                sampler,
                uniform_buffer,
                uniform_stride,
                w,
                h,
            ));
        }
    }

    /// Lazily allocates a full-resolution `scene_copy` texture (`COPY_DST | TEXTURE_BINDING`)
    /// only when a saturation-only (`blur_px <= 0.01`, `levels == 0`) `BackdropFilter` executes,
    /// preventing `wgpu` read+write texture aliasing on `scene_tex` at 0 VRAM cost for normal blurs.
    #[allow(clippy::too_many_arguments)]
    pub fn ensure_scene_copy(
        &mut self,
        device: &wgpu::Device,
        layout: &wgpu::BindGroupLayout,
        sampler: &wgpu::Sampler,
        uniform_buffer: &wgpu::Buffer,
        uniform_stride: wgpu::BufferAddress,
    ) {
        let Some(pool) = self.textures.as_mut() else {
            return;
        };
        if pool.scene_copy.is_some() {
            return;
        }
        let tex = device.create_texture(&wgpu::TextureDescriptor {
            label: Some("ravia_blur_scene_copy_tex"),
            size: wgpu::Extent3d {
                width: pool.width_px.max(1),
                height: pool.height_px.max(1),
                depth_or_array_layers: 1,
            },
            mip_level_count: 1,
            sample_count: 1,
            dimension: wgpu::TextureDimension::D2,
            format: self.target_format,
            usage: wgpu::TextureUsages::COPY_DST | wgpu::TextureUsages::TEXTURE_BINDING,
            view_formats: &[],
        });
        let view = tex.create_view(&wgpu::TextureViewDescriptor::default());
        let bg = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("ravia_blur_scene_copy_bg"),
            layout,
            entries: &[
                wgpu::BindGroupEntry {
                    binding: 0,
                    resource: wgpu::BindingResource::TextureView(&view),
                },
                wgpu::BindGroupEntry {
                    binding: 1,
                    resource: wgpu::BindingResource::Sampler(sampler),
                },
                wgpu::BindGroupEntry {
                    binding: 2,
                    resource: wgpu::BindingResource::Buffer(wgpu::BufferBinding {
                        buffer: uniform_buffer,
                        offset: 0,
                        size: std::num::NonZeroU64::new(uniform_stride),
                    }),
                },
            ],
        });
        pool.scene_copy = Some((tex, bg));
        #[cfg(any(test, feature = "test-support"))]
        {
            pool.estimated_bytes += u64::from(pool.width_px.max(1))
                * u64::from(pool.height_px.max(1))
                * format_bytes_per_pixel(self.target_format);
        }
    }

    #[allow(clippy::too_many_arguments, clippy::too_many_lines)]
    fn allocate(
        device: &wgpu::Device,
        format: wgpu::TextureFormat,
        layout: &wgpu::BindGroupLayout,
        sampler: &wgpu::Sampler,
        uniform_buffer: &wgpu::Buffer,
        uniform_stride: wgpu::BufferAddress,
        width_px: u32,
        height_px: u32,
    ) -> BlurPoolTextures {
        let make_tex = |label: &'static str, w: u32, h: u32, extra_usage: wgpu::TextureUsages| {
            let tex = device.create_texture(&wgpu::TextureDescriptor {
                label: Some(label),
                size: wgpu::Extent3d {
                    width: w.max(1),
                    height: h.max(1),
                    depth_or_array_layers: 1,
                },
                mip_level_count: 1,
                sample_count: 1,
                dimension: wgpu::TextureDimension::D2,
                format,
                usage: wgpu::TextureUsages::RENDER_ATTACHMENT
                    | wgpu::TextureUsages::TEXTURE_BINDING
                    | extra_usage,
                view_formats: &[],
            });
            let view = tex.create_view(&wgpu::TextureViewDescriptor::default());
            let bg = device.create_bind_group(&wgpu::BindGroupDescriptor {
                label: Some(label),
                layout,
                entries: &[
                    wgpu::BindGroupEntry {
                        binding: 0,
                        resource: wgpu::BindingResource::TextureView(&view),
                    },
                    wgpu::BindGroupEntry {
                        binding: 1,
                        resource: wgpu::BindingResource::Sampler(sampler),
                    },
                    wgpu::BindGroupEntry {
                        binding: 2,
                        resource: wgpu::BindingResource::Buffer(wgpu::BufferBinding {
                            buffer: uniform_buffer,
                            offset: 0,
                            size: std::num::NonZeroU64::new(uniform_stride),
                        }),
                    },
                ],
            });
            let bytes = u64::from(w.max(1)) * u64::from(h.max(1)) * format_bytes_per_pixel(format);
            (tex, view, bg, bytes)
        };

        let (scene_tex, scene_view, scene_bind_group, scene_bytes) = make_tex(
            "ravia_blur_scene_tex",
            width_px,
            height_px,
            wgpu::TextureUsages::COPY_SRC,
        );

        let fg_width = width_px.div_ceil(2).max(1);
        let fg_height = height_px.div_ceil(2).max(1);
        let (_, fg_view, fg_bind_group, fg_bytes) = make_tex(
            "ravia_blur_fg_tex",
            fg_width,
            fg_height,
            wgpu::TextureUsages::empty(),
        );

        let mut pw = width_px;
        let mut ph = height_px;
        let mut pyramid_sizes = [(1u32, 1u32); KAWASE_PYRAMID_LEVELS];
        for size in &mut pyramid_sizes {
            pw = pw.div_ceil(2).max(1);
            ph = ph.div_ceil(2).max(1);
            *size = (pw, ph);
        }

        let (_, p0_v, p0_b, p0_bytes) = make_tex(
            "ravia_kawase_mip0",
            pyramid_sizes[0].0,
            pyramid_sizes[0].1,
            wgpu::TextureUsages::empty(),
        );
        let (_, p1_v, p1_b, p1_bytes) = make_tex(
            "ravia_kawase_mip1",
            pyramid_sizes[1].0,
            pyramid_sizes[1].1,
            wgpu::TextureUsages::empty(),
        );
        let (_, p2_v, p2_b, p2_bytes) = make_tex(
            "ravia_kawase_mip2",
            pyramid_sizes[2].0,
            pyramid_sizes[2].1,
            wgpu::TextureUsages::empty(),
        );
        let (_, p3_v, p3_b, p3_bytes) = make_tex(
            "ravia_kawase_mip3",
            pyramid_sizes[3].0,
            pyramid_sizes[3].1,
            wgpu::TextureUsages::empty(),
        );

        #[cfg(any(test, feature = "test-support"))]
        let estimated_bytes = scene_bytes + fg_bytes + p0_bytes + p1_bytes + p2_bytes + p3_bytes;
        #[cfg(not(any(test, feature = "test-support")))]
        let _ = (
            scene_bytes,
            fg_bytes,
            p0_bytes,
            p1_bytes,
            p2_bytes,
            p3_bytes,
        );

        BlurPoolTextures {
            width_px,
            height_px,
            scene_tex,
            scene_view,
            scene_bind_group,
            scene_copy: None,
            fg_view,
            fg_bind_group,
            fg_width,
            fg_height,
            pyramid_views: [p0_v, p1_v, p2_v, p3_v],
            pyramid_bind_groups: [p0_b, p1_b, p2_b, p3_b],
            pyramid_sizes,
            #[cfg(any(test, feature = "test-support"))]
            estimated_bytes,
        }
    }
}

#[inline]
const fn format_bytes_per_pixel(format: wgpu::TextureFormat) -> u64 {
    match format {
        wgpu::TextureFormat::Rgba16Float => 8,
        _ => 4,
    }
}
