//! Dual-Kawase blur pipelines, dynamic-offset uniform slab (`0` mid-encoder `queue.write_buffer`
//! races), segmented render-pass encoding, and [`SharedRenderer::render_to_view`].

use std::mem::size_of;

use super::blur_pool::{BlurPoolTextures, KAWASE_PYRAMID_LEVELS};
use super::{BatchKind, SharedRenderer, ViewportUniform};
use crate::abi::RaviaRenderStats;

/// Uniform payload uploaded per blur/composite pass into the dynamic uniform slab (`112 B`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, bytemuck::Pod, bytemuck::Zeroable)]
struct BlurPassParams {
    texel_and_offset: [f32; 4],
    rect_px: [f32; 4],
    radii_px: [f32; 4],
    clip_rect_px: [f32; 4],
    inv_affine: [f32; 4],
    fx_params: [f32; 4],
    vp_and_clip: [f32; 4],
}

const _: () = {
    assert!(size_of::<BlurPassParams>() == 112);
};

/// Maximum dynamic uniform slots per frame (`16` blur passes × `~12` sub-passes + headroom).
const MAX_BLUR_UNIFORM_SLOTS: usize = 256;

/// Descriptor for a `BackdropFilter` blur+saturation composite break in the draw stream.
#[derive(Copy, Clone, Debug)]
pub(super) struct BackdropBlurDesc {
    pub rect_px: [f32; 4],
    pub radii_px: [f32; 4],
    pub clip_rect_px: [f32; 4],
    pub inv_affine: [f32; 4],
    pub blur_px: f32,
    pub saturation: f32,
    pub opacity: f32,
    pub aa_scale: f32,
    pub rclip_slot: u32,
}

/// Ordered render segment recorded during `prepare_frame`.
#[derive(Copy, Clone, Debug)]
pub(super) enum RenderSegment {
    /// Regular instanced draw batches (`self.batches[start..end]`).
    DrawBatches { start: usize, end: usize },
    /// Dual-Kawase backdrop blur + Rec. 709 saturate composite onto `scene_tex`.
    BackdropBlur(BackdropBlurDesc),
    /// Path-B viewport-aligned half-res foreground subtree blur + premultiplied composite onto `scene_tex`.
    ForegroundBlur {
        batch_start: usize,
        batch_end: usize,
        blur_px: f32,
        decal: bool,
        clip_rect_px: [f32; 4],
        rclip_slot: u32,
    },
}

/// Compiled Dual-Kawase & composite GPU pipelines plus dynamic-offset uniform slab.
pub(super) struct BlurPipelineSet {
    pub blur_bind_group_layout: wgpu::BindGroupLayout,
    pub blur_sampler: wgpu::Sampler,
    pub uniform_buffer: wgpu::Buffer,
    pub uniform_stride: u32,
    canvas_clips_bind_group: wgpu::BindGroup,
    downsample_pipeline: wgpu::RenderPipeline,
    upsample_pipeline: wgpu::RenderPipeline,
    backdrop_composite_pipeline: wgpu::RenderPipeline,
    fg_composite_pipeline: wgpu::RenderPipeline,
    scene_blit_pipeline: wgpu::RenderPipeline,
    uniform_scratch: Vec<u8>,
    steps_scratch: Vec<PreparedStep>,
}

impl BlurPipelineSet {
    #[allow(clippy::too_many_lines)]
    #[must_use]
    pub fn new(
        device: &wgpu::Device,
        target_format: wgpu::TextureFormat,
        canvas_clips_buffer: &wgpu::Buffer,
    ) -> Self {
        let min_align = device.limits().min_uniform_buffer_offset_alignment.max(256);
        let raw_size = size_of::<BlurPassParams>() as u32;
        let uniform_stride = raw_size.div_ceil(min_align) * min_align;

        let blur_bind_group_layout =
            device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
                label: Some("ravia_blur_bgl"),
                entries: &[
                    wgpu::BindGroupLayoutEntry {
                        binding: 0,
                        visibility: wgpu::ShaderStages::FRAGMENT,
                        ty: wgpu::BindingType::Texture {
                            multisampled: false,
                            view_dimension: wgpu::TextureViewDimension::D2,
                            sample_type: wgpu::TextureSampleType::Float { filterable: true },
                        },
                        count: None,
                    },
                    wgpu::BindGroupLayoutEntry {
                        binding: 1,
                        visibility: wgpu::ShaderStages::FRAGMENT,
                        ty: wgpu::BindingType::Sampler(wgpu::SamplerBindingType::Filtering),
                        count: None,
                    },
                    wgpu::BindGroupLayoutEntry {
                        binding: 2,
                        visibility: wgpu::ShaderStages::FRAGMENT,
                        ty: wgpu::BindingType::Buffer {
                            ty: wgpu::BufferBindingType::Uniform,
                            has_dynamic_offset: true,
                            min_binding_size: std::num::NonZeroU64::new(u64::from(raw_size)),
                        },
                        count: None,
                    },
                ],
            });

        let clips_bgl = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("ravia_blur_clips_bgl"),
            entries: &[wgpu::BindGroupLayoutEntry {
                binding: 0,
                visibility: wgpu::ShaderStages::FRAGMENT,
                ty: wgpu::BindingType::Buffer {
                    ty: wgpu::BufferBindingType::Uniform,
                    has_dynamic_offset: false,
                    min_binding_size: None,
                },
                count: None,
            }],
        });

        let canvas_clips_bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("ravia_blur_clips_bg"),
            layout: &clips_bgl,
            entries: &[wgpu::BindGroupEntry {
                binding: 0,
                resource: canvas_clips_buffer.as_entire_binding(),
            }],
        });

        let blur_sampler = device.create_sampler(&wgpu::SamplerDescriptor {
            label: Some("ravia_blur_sampler"),
            address_mode_u: wgpu::AddressMode::ClampToEdge,
            address_mode_v: wgpu::AddressMode::ClampToEdge,
            mag_filter: wgpu::FilterMode::Linear,
            min_filter: wgpu::FilterMode::Linear,
            ..wgpu::SamplerDescriptor::default()
        });

        let slab_bytes = u64::from(uniform_stride) * (MAX_BLUR_UNIFORM_SLOTS as u64);
        let uniform_buffer = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("ravia_blur_uniform_slab"),
            size: slab_bytes,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });

        let shader = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("ravia_blur_kawase_wgsl"),
            source: wgpu::ShaderSource::Wgsl(include_str!("../shaders/blur_kawase.wgsl").into()),
        });

        let pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("ravia_blur_pipeline_layout"),
            bind_group_layouts: &[&blur_bind_group_layout, &clips_bgl],
            push_constant_ranges: &[],
        });

        let make_pipe =
            |label: &'static str, entry: &'static str, blend: Option<wgpu::BlendState>| {
                device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
                    label: Some(label),
                    layout: Some(&pipeline_layout),
                    vertex: wgpu::VertexState {
                        module: &shader,
                        entry_point: Some("vs_fullscreen"),
                        compilation_options: wgpu::PipelineCompilationOptions::default(),
                        buffers: &[],
                    },
                    fragment: Some(wgpu::FragmentState {
                        module: &shader,
                        entry_point: Some(entry),
                        compilation_options: wgpu::PipelineCompilationOptions::default(),
                        targets: &[Some(wgpu::ColorTargetState {
                            format: target_format,
                            blend,
                            write_mask: wgpu::ColorWrites::ALL,
                        })],
                    }),
                    primitive: wgpu::PrimitiveState {
                        topology: wgpu::PrimitiveTopology::TriangleList,
                        ..wgpu::PrimitiveState::default()
                    },
                    depth_stencil: None,
                    multisample: wgpu::MultisampleState::default(),
                    multiview: None,
                    cache: None,
                })
            };

        let downsample_pipeline = make_pipe("ravia_kawase_down", "fs_kawase_downsample", None);
        let upsample_pipeline = make_pipe("ravia_kawase_up", "fs_kawase_upsample", None);
        let backdrop_composite_pipeline = make_pipe(
            "ravia_backdrop_composite",
            "fs_backdrop_composite",
            Some(wgpu::BlendState::PREMULTIPLIED_ALPHA_BLENDING),
        );
        let fg_composite_pipeline = make_pipe(
            "ravia_fg_composite",
            "fs_fg_composite",
            Some(wgpu::BlendState::PREMULTIPLIED_ALPHA_BLENDING),
        );
        let scene_blit_pipeline = make_pipe(
            "ravia_scene_blit",
            "fs_scene_blit",
            Some(wgpu::BlendState::REPLACE),
        );

        Self {
            blur_bind_group_layout,
            blur_sampler,
            uniform_buffer,
            uniform_stride,
            canvas_clips_bind_group,
            downsample_pipeline,
            upsample_pipeline,
            backdrop_composite_pipeline,
            fg_composite_pipeline,
            scene_blit_pipeline,
            uniform_scratch: Vec::with_capacity((uniform_stride as usize) * 32),
            steps_scratch: Vec::with_capacity(32),
        }
    }

    fn clear_uniforms(&mut self) {
        self.uniform_scratch.clear();
    }

    fn push_uniform(&mut self, params: &BlurPassParams) -> u32 {
        let stride = self.uniform_stride as usize;
        let slot_index = self.uniform_scratch.len() / stride;
        if slot_index >= MAX_BLUR_UNIFORM_SLOTS {
            return ((MAX_BLUR_UNIFORM_SLOTS - 1) * stride) as u32;
        }
        let offset = self.uniform_scratch.len();
        self.uniform_scratch.resize(offset + stride, 0);
        let bytes = bytemuck::bytes_of(params);
        self.uniform_scratch[offset..offset + bytes.len()].copy_from_slice(bytes);
        offset as u32
    }

    fn upload_uniforms(&self, queue: &wgpu::Queue) {
        if !self.uniform_scratch.is_empty() {
            queue.write_buffer(&self.uniform_buffer, 0, &self.uniform_scratch);
        }
    }
}

/// Computes Dual-Kawase pyramid depth (`1..=4`) and tap radius offset for a physical blur sigma.
#[inline]
fn kawase_levels_and_offset(sigma_px: f32) -> (usize, f32) {
    let s = sigma_px.max(0.0);
    if s <= 0.01 {
        return (0, 0.0);
    }
    let levels = if s <= 4.0 {
        1
    } else if s <= 12.0 {
        2
    } else if s <= 32.0 {
        3
    } else {
        KAWASE_PYRAMID_LEVELS
    };
    let denom = f32::from(1u16 << levels);
    let offset = (s / denom).clamp(0.5, 4.0);
    (levels, offset)
}

#[derive(Copy, Clone)]
enum PreparedStep {
    DrawBatches {
        start: usize,
        end: usize,
        clear_scene: bool,
    },
    Backdrop {
        levels: usize,
        down_offsets: [u32; KAWASE_PYRAMID_LEVELS],
        up_offsets: [u32; KAWASE_PYRAMID_LEVELS],
        composite_offset: u32,
        clear_scene_first: bool,
    },
    Foreground {
        batch_start: usize,
        batch_end: usize,
        levels: usize,
        down_offsets: [u32; KAWASE_PYRAMID_LEVELS],
        up_offsets: [u32; KAWASE_PYRAMID_LEVELS],
        composite_offset: u32,
        clear_scene_first: bool,
    },
}

impl SharedRenderer {
    /// Encodes and submits the frame into `target_view`:
    /// - Fast path (zero blur segments): exact single-pass direct-to-target rendering (`0 B` extra VRAM).
    /// - Blur path: segmented `scene_tex` + Dual-Kawase passes + `REPLACE` blit to `target_view`.
    #[must_use]
    pub fn render_to_view(
        &mut self,
        target_view: &wgpu::TextureView,
        width_px: u32,
        height_px: u32,
    ) -> RaviaRenderStats {
        let (atlas_width, atlas_height) = self.glyph_atlases.active_dimensions();
        let uniform = ViewportUniform {
            viewport_px: [width_px.max(1) as f32, height_px.max(1) as f32],
            atlas_size_px: [atlas_width as f32, atlas_height as f32],
        };
        self.queue
            .write_buffer(&self.viewport_buffer, 0, bytemuck::bytes_of(&uniform));

        if self.blur_pass_count == 0 {
            self.blur_pool.record_blur_free_frame();
            return self.render_single_pass_direct(target_view);
        }

        self.render_segmented_with_blur(target_view, width_px.max(1), height_px.max(1))
    }

    fn render_single_pass_direct(&self, target_view: &wgpu::TextureView) -> RaviaRenderStats {
        let mut encoder = self
            .device
            .create_command_encoder(&wgpu::CommandEncoderDescriptor {
                label: Some("ravia_frame_encoder"),
            });

        {
            let mut pass = encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
                label: Some("ravia_single_pass"),
                color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                    view: target_view,
                    resolve_target: None,
                    ops: wgpu::Operations {
                        load: wgpu::LoadOp::Clear(wgpu::Color::TRANSPARENT),
                        store: wgpu::StoreOp::Store,
                    },
                })],
                depth_stencil_attachment: None,
                timestamp_writes: None,
                occlusion_query_set: None,
            });
            self.encode_batch_range(&mut pass, 0, self.batches.len());
        }

        self.queue.submit(std::iter::once(encoder.finish()));
        self.device.poll(wgpu::Maintain::Poll);
        self.last_stats
    }

    #[allow(clippy::too_many_lines)]
    fn render_segmented_with_blur(
        &mut self,
        target_view: &wgpu::TextureView,
        width_px: u32,
        height_px: u32,
    ) -> RaviaRenderStats {
        let blur_pipelines = self.blur_pipelines.get_or_insert_with(|| {
            BlurPipelineSet::new(
                &self.device,
                self.blur_pool.target_format(),
                self.canvas_clips.buffer(),
            )
        });
        let stride = u64::from(blur_pipelines.uniform_stride);
        // Ensure scratch textures exist and capture dimensions before filling dynamic uniform slab.
        self.blur_pool.ensure(
            &self.device,
            &blur_pipelines.blur_bind_group_layout,
            &blur_pipelines.blur_sampler,
            &blur_pipelines.uniform_buffer,
            stride,
            width_px,
            height_px,
        );
        let Some(pool) = self.blur_pool.textures() else {
            return self.last_stats;
        };
        let (fg_size, pyramid_sizes) = ((pool.fg_width, pool.fg_height), pool.pyramid_sizes);

        blur_pipelines.clear_uniforms();
        let mut steps = std::mem::take(&mut blur_pipelines.steps_scratch);
        steps.clear();
        let mut scene_cleared = false;
        let mut needs_scene_copy = false;

        for seg in &self.render_segments {
            match *seg {
                RenderSegment::DrawBatches { start, end } => {
                    let clear_scene = !scene_cleared;
                    scene_cleared = true;
                    steps.push(PreparedStep::DrawBatches {
                        start,
                        end,
                        clear_scene,
                    });
                }
                RenderSegment::BackdropBlur(desc) => {
                    let clear_scene_first = !scene_cleared;
                    scene_cleared = true;
                    let (levels, offset) = kawase_levels_and_offset(desc.blur_px);
                    if levels == 0 {
                        needs_scene_copy = true;
                    }
                    let mut down_offsets = [0u32; KAWASE_PYRAMID_LEVELS];
                    let mut up_offsets = [0u32; KAWASE_PYRAMID_LEVELS];

                    // Downsample: scene_tex -> mip0 -> mip1 -> ... -> mip[levels-1].
                    for lvl in 0..levels {
                        let (sw, sh) = if lvl == 0 {
                            (width_px, height_px)
                        } else {
                            pyramid_sizes[lvl - 1]
                        };
                        let p = BlurPassParams {
                            texel_and_offset: [1.0 / (sw as f32), 1.0 / (sh as f32), offset, 0.0],
                            ..BlurPassParams::default()
                        };
                        down_offsets[lvl] = blur_pipelines.push_uniform(&p);
                    }
                    // Upsample: mip[levels-1] -> ... -> mip0.
                    for lvl in (1..levels).rev() {
                        let (sw, sh) = pyramid_sizes[lvl];
                        let p = BlurPassParams {
                            texel_and_offset: [1.0 / (sw as f32), 1.0 / (sh as f32), offset, 0.0],
                            ..BlurPassParams::default()
                        };
                        up_offsets[lvl] = blur_pipelines.push_uniform(&p);
                    }

                    let comp = BlurPassParams {
                        texel_and_offset: [0.0; 4],
                        rect_px: desc.rect_px,
                        radii_px: desc.radii_px,
                        clip_rect_px: desc.clip_rect_px,
                        inv_affine: desc.inv_affine,
                        fx_params: [
                            desc.saturation,
                            desc.opacity,
                            desc.aa_scale,
                            width_px as f32,
                        ],
                        vp_and_clip: [height_px as f32, desc.rclip_slot as f32, 0.0, 0.0],
                    };
                    let composite_offset = blur_pipelines.push_uniform(&comp);
                    steps.push(PreparedStep::Backdrop {
                        levels,
                        down_offsets,
                        up_offsets,
                        composite_offset,
                        clear_scene_first,
                    });
                }
                RenderSegment::ForegroundBlur {
                    batch_start,
                    batch_end,
                    blur_px,
                    decal,
                    clip_rect_px,
                    rclip_slot,
                } => {
                    let clear_scene_first = !scene_cleared;
                    scene_cleared = true;
                    let (raw_levels, offset) = kawase_levels_and_offset(blur_px);
                    let levels = raw_levels.clamp(1, KAWASE_PYRAMID_LEVELS);
                    let decal_f = if decal { 1.0 } else { 0.0 };
                    let mut down_offsets = [0u32; KAWASE_PYRAMID_LEVELS];
                    let mut up_offsets = [0u32; KAWASE_PYRAMID_LEVELS];

                    // fg_tex is already half-res (matching mip0 = 1/2). Downsample fg_tex -> mip1 (1/4)
                    // -> ... -> mip[max_mip] so the deepest mip matches BackdropBlur's 1/(2^levels) octave.
                    let max_mip = levels.saturating_sub(1).clamp(1, KAWASE_PYRAMID_LEVELS - 1);
                    for mip in 1..=max_mip {
                        let (sw, sh) = if mip == 1 {
                            fg_size
                        } else {
                            pyramid_sizes[mip - 1]
                        };
                        let p = BlurPassParams {
                            texel_and_offset: [
                                1.0 / (sw as f32),
                                1.0 / (sh as f32),
                                offset,
                                decal_f,
                            ],
                            ..BlurPassParams::default()
                        };
                        down_offsets[mip] = blur_pipelines.push_uniform(&p);
                    }
                    for mip in (1..=max_mip).rev() {
                        let (sw, sh) = pyramid_sizes[mip];
                        let p = BlurPassParams {
                            texel_and_offset: [
                                1.0 / (sw as f32),
                                1.0 / (sh as f32),
                                offset,
                                decal_f,
                            ],
                            ..BlurPassParams::default()
                        };
                        up_offsets[mip] = blur_pipelines.push_uniform(&p);
                    }

                    let comp = BlurPassParams {
                        texel_and_offset: [0.0; 4],
                        rect_px: [0.0; 4],
                        radii_px: [0.0; 4],
                        clip_rect_px,
                        inv_affine: [1.0, 0.0, 0.0, 1.0],
                        fx_params: [1.0, 1.0, 1.0, width_px as f32],
                        vp_and_clip: [height_px as f32, rclip_slot as f32, 0.0, 0.0],
                    };
                    let composite_offset = blur_pipelines.push_uniform(&comp);
                    steps.push(PreparedStep::Foreground {
                        batch_start,
                        batch_end,
                        levels: max_mip,
                        down_offsets,
                        up_offsets,
                        composite_offset,
                        clear_scene_first,
                    });
                }
            }
        }

        let blit_offset = blur_pipelines.push_uniform(&BlurPassParams::default());
        blur_pipelines.upload_uniforms(&self.queue);
        if needs_scene_copy {
            self.blur_pool.ensure_scene_copy(
                &self.device,
                &blur_pipelines.blur_bind_group_layout,
                &blur_pipelines.blur_sampler,
                &blur_pipelines.uniform_buffer,
                stride,
            );
        }

        let Some(blur_pipelines) = self.blur_pipelines.as_ref() else {
            return self.last_stats;
        };
        let Some(pool) = self.blur_pool.textures() else {
            return self.last_stats;
        };

        let mut encoder = self
            .device
            .create_command_encoder(&wgpu::CommandEncoderDescriptor {
                label: Some("ravia_blur_frame_encoder"),
            });

        for step in &steps {
            match *step {
                PreparedStep::DrawBatches {
                    start,
                    end,
                    clear_scene,
                } => {
                    let load = if clear_scene {
                        wgpu::LoadOp::Clear(wgpu::Color::TRANSPARENT)
                    } else {
                        wgpu::LoadOp::Load
                    };
                    let mut pass = encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
                        label: Some("ravia_scene_segment"),
                        color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                            view: &pool.scene_view,
                            resolve_target: None,
                            ops: wgpu::Operations {
                                load,
                                store: wgpu::StoreOp::Store,
                            },
                        })],
                        depth_stencil_attachment: None,
                        timestamp_writes: None,
                        occlusion_query_set: None,
                    });
                    self.encode_batch_range(&mut pass, start, end);
                }
                PreparedStep::Backdrop {
                    levels,
                    down_offsets,
                    up_offsets,
                    composite_offset,
                    clear_scene_first,
                } => {
                    if clear_scene_first {
                        clear_view(&mut encoder, &pool.scene_view, "ravia_scene_init_clear");
                    }
                    let src_bg = if levels == 0 {
                        let Some((copy_tex, copy_bg)) = pool.scene_copy.as_ref() else {
                            continue;
                        };
                        encoder.copy_texture_to_texture(
                            wgpu::TexelCopyTextureInfo {
                                texture: &pool.scene_tex,
                                mip_level: 0,
                                origin: wgpu::Origin3d::ZERO,
                                aspect: wgpu::TextureAspect::All,
                            },
                            wgpu::TexelCopyTextureInfo {
                                texture: copy_tex,
                                mip_level: 0,
                                origin: wgpu::Origin3d::ZERO,
                                aspect: wgpu::TextureAspect::All,
                            },
                            wgpu::Extent3d {
                                width: pool.width_px.max(1),
                                height: pool.height_px.max(1),
                                depth_or_array_layers: 1,
                            },
                        );
                        copy_bg
                    } else {
                        for (lvl, &down_off) in down_offsets.iter().enumerate().take(levels) {
                            let src = if lvl == 0 {
                                &pool.scene_bind_group
                            } else {
                                &pool.pyramid_bind_groups[lvl - 1]
                            };
                            encode_fullscreen_blur(
                                &mut encoder,
                                &pool.pyramid_views[lvl],
                                wgpu::LoadOp::Clear(wgpu::Color::TRANSPARENT),
                                &blur_pipelines.downsample_pipeline,
                                src,
                                down_off,
                                &blur_pipelines.canvas_clips_bind_group,
                                "ravia_kawase_down",
                            );
                        }
                        for lvl in (1..levels).rev() {
                            encode_fullscreen_blur(
                                &mut encoder,
                                &pool.pyramid_views[lvl - 1],
                                wgpu::LoadOp::Clear(wgpu::Color::TRANSPARENT),
                                &blur_pipelines.upsample_pipeline,
                                &pool.pyramid_bind_groups[lvl],
                                up_offsets[lvl],
                                &blur_pipelines.canvas_clips_bind_group,
                                "ravia_kawase_up",
                            );
                        }
                        &pool.pyramid_bind_groups[0]
                    };

                    encode_fullscreen_blur(
                        &mut encoder,
                        &pool.scene_view,
                        wgpu::LoadOp::Load,
                        &blur_pipelines.backdrop_composite_pipeline,
                        src_bg,
                        composite_offset,
                        &blur_pipelines.canvas_clips_bind_group,
                        "ravia_backdrop_composite",
                    );
                }
                PreparedStep::Foreground {
                    batch_start,
                    batch_end,
                    levels,
                    down_offsets,
                    up_offsets,
                    composite_offset,
                    clear_scene_first,
                } => {
                    if clear_scene_first {
                        clear_view(&mut encoder, &pool.scene_view, "ravia_scene_init_clear");
                    }
                    // Render blurred subtree directly into viewport-aligned half-res fg_tex
                    // reusing ViewportUniform & CanvasClipUniform 1:1.
                    {
                        let mut pass = encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
                            label: Some("ravia_fg_blur_subtree"),
                            color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                                view: &pool.fg_view,
                                resolve_target: None,
                                ops: wgpu::Operations {
                                    load: wgpu::LoadOp::Clear(wgpu::Color::TRANSPARENT),
                                    store: wgpu::StoreOp::Store,
                                },
                            })],
                            depth_stencil_attachment: None,
                            timestamp_writes: None,
                            occlusion_query_set: None,
                        });
                        self.encode_batch_range(&mut pass, batch_start, batch_end);
                    }

                    for (mip, &down_off) in down_offsets.iter().enumerate().take(levels + 1).skip(1)
                    {
                        let src = if mip == 1 {
                            &pool.fg_bind_group
                        } else {
                            &pool.pyramid_bind_groups[mip - 1]
                        };
                        encode_fullscreen_blur(
                            &mut encoder,
                            &pool.pyramid_views[mip],
                            wgpu::LoadOp::Clear(wgpu::Color::TRANSPARENT),
                            &blur_pipelines.downsample_pipeline,
                            src,
                            down_off,
                            &blur_pipelines.canvas_clips_bind_group,
                            "ravia_fg_kawase_down",
                        );
                    }
                    for mip in (1..=levels).rev() {
                        encode_fullscreen_blur(
                            &mut encoder,
                            &pool.pyramid_views[mip - 1],
                            wgpu::LoadOp::Clear(wgpu::Color::TRANSPARENT),
                            &blur_pipelines.upsample_pipeline,
                            &pool.pyramid_bind_groups[mip],
                            up_offsets[mip],
                            &blur_pipelines.canvas_clips_bind_group,
                            "ravia_fg_kawase_up",
                        );
                    }

                    encode_fullscreen_blur(
                        &mut encoder,
                        &pool.scene_view,
                        wgpu::LoadOp::Load,
                        &blur_pipelines.fg_composite_pipeline,
                        &pool.pyramid_bind_groups[0],
                        composite_offset,
                        &blur_pipelines.canvas_clips_bind_group,
                        "ravia_fg_composite",
                    );
                }
            }
        }

        if !scene_cleared {
            clear_view(&mut encoder, &pool.scene_view, "ravia_scene_empty_clear");
        }

        // Final REPLACE blit from scene_tex to swapchain / headless target.
        encode_scene_blit(
            &mut encoder,
            target_view,
            &blur_pipelines.scene_blit_pipeline,
            pool,
            blit_offset,
            &blur_pipelines.canvas_clips_bind_group,
        );

        self.queue.submit(std::iter::once(encoder.finish()));
        self.device.poll(wgpu::Maintain::Poll);
        steps.clear();
        if let Some(bp) = self.blur_pipelines.as_mut() {
            bp.steps_scratch = steps;
        }
        self.last_stats
    }

    fn encode_batch_range<'a>(
        &'a self,
        pass: &mut wgpu::RenderPass<'a>,
        batch_start: usize,
        batch_end: usize,
    ) {
        if self.instances.is_empty() || batch_start >= batch_end || batch_end > self.batches.len() {
            return;
        }
        let mut active_pipeline: u8 = u8::MAX;
        pass.set_bind_group(0, self.glyph_atlases.active_bind_group(), &[]);
        pass.set_vertex_buffer(0, self.instance_buffer.slice(..));
        for batch in &self.batches[batch_start..batch_end] {
            match batch.kind {
                BatchKind::Primary => {
                    if active_pipeline != 0 {
                        pass.set_pipeline(&self.pipeline);
                        active_pipeline = 0;
                    }
                    pass.set_bind_group(1, self.image_cache.dummy_standalone_bind_group(), &[]);
                    pass.draw(0..6, batch.start..batch.start + batch.count);
                }
                BatchKind::PrimaryBlended(blend) => {
                    let slot = blend.pipeline_slot();
                    if active_pipeline != slot {
                        pass.set_pipeline(self.blend_pipelines.get(blend));
                        active_pipeline = slot;
                    }
                    pass.set_bind_group(1, self.image_cache.dummy_standalone_bind_group(), &[]);
                    pass.draw(0..6, batch.start..batch.start + batch.count);
                }
                BatchKind::StandaloneImage(handle) => {
                    if active_pipeline != 0 {
                        pass.set_pipeline(&self.pipeline);
                        active_pipeline = 0;
                    }
                    pass.set_bind_group(1, self.image_cache.standalone_bind_group(handle), &[]);
                    pass.draw(0..6, batch.start..batch.start + batch.count);
                }
                BatchKind::StandaloneImageBlended(handle, blend) => {
                    let slot = blend.pipeline_slot();
                    if active_pipeline != slot {
                        pass.set_pipeline(self.blend_pipelines.get(blend));
                        active_pipeline = slot;
                    }
                    pass.set_bind_group(1, self.image_cache.standalone_bind_group(handle), &[]);
                    pass.draw(0..6, batch.start..batch.start + batch.count);
                }
                BatchKind::VectorCanvas(key, blend) => {
                    let slot = blend.pipeline_slot();
                    if active_pipeline != slot {
                        pass.set_pipeline(self.blend_pipelines.get(blend));
                        active_pipeline = slot;
                    }
                    let group1 = self
                        .vector_cache
                        .bind_group(key)
                        .unwrap_or_else(|| self.image_cache.dummy_standalone_bind_group());
                    pass.set_bind_group(1, group1, &[]);
                    pass.draw(0..6, batch.start..batch.start + batch.count);
                }
                BatchKind::Viewport(handle) => {
                    if active_pipeline != 0 {
                        pass.set_pipeline(&self.pipeline);
                        active_pipeline = 0;
                    }
                    let group1 = self
                        .viewports
                        .bind_group(handle)
                        .unwrap_or_else(|| self.image_cache.dummy_standalone_bind_group());
                    pass.set_bind_group(1, group1, &[]);
                    pass.draw(0..6, batch.start..batch.start + batch.count);
                }
                BatchKind::VideoYuv(handle) => {
                    if let Some(group1) = self.videos.bind_group(handle) {
                        if active_pipeline != 1 {
                            pass.set_pipeline(&self.video_pipeline);
                            active_pipeline = 1;
                        }
                        pass.set_bind_group(1, group1, &[]);
                        pass.draw(0..6, batch.start..batch.start + batch.count);
                    }
                }
                BatchKind::NativeHolePunch => {
                    if active_pipeline != 2 {
                        pass.set_pipeline(&self.hole_punch_pipeline);
                        active_pipeline = 2;
                    }
                    pass.draw(0..6, batch.start..batch.start + batch.count);
                }
            }
        }
    }
}

fn clear_view(encoder: &mut wgpu::CommandEncoder, view: &wgpu::TextureView, label: &'static str) {
    let _pass = encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
        label: Some(label),
        color_attachments: &[Some(wgpu::RenderPassColorAttachment {
            view,
            resolve_target: None,
            ops: wgpu::Operations {
                load: wgpu::LoadOp::Clear(wgpu::Color::TRANSPARENT),
                store: wgpu::StoreOp::Store,
            },
        })],
        depth_stencil_attachment: None,
        timestamp_writes: None,
        occlusion_query_set: None,
    });
}

#[allow(clippy::too_many_arguments)]
fn encode_fullscreen_blur<'a>(
    encoder: &mut wgpu::CommandEncoder,
    target_view: &'a wgpu::TextureView,
    load: wgpu::LoadOp<wgpu::Color>,
    pipeline: &'a wgpu::RenderPipeline,
    src_bind_group: &'a wgpu::BindGroup,
    uniform_offset: u32,
    clips_bind_group: &'a wgpu::BindGroup,
    label: &'static str,
) {
    let mut pass = encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
        label: Some(label),
        color_attachments: &[Some(wgpu::RenderPassColorAttachment {
            view: target_view,
            resolve_target: None,
            ops: wgpu::Operations {
                load,
                store: wgpu::StoreOp::Store,
            },
        })],
        depth_stencil_attachment: None,
        timestamp_writes: None,
        occlusion_query_set: None,
    });
    pass.set_pipeline(pipeline);
    pass.set_bind_group(0, src_bind_group, &[uniform_offset]);
    pass.set_bind_group(1, clips_bind_group, &[]);
    pass.draw(0..3, 0..1);
}

fn encode_scene_blit<'a>(
    encoder: &mut wgpu::CommandEncoder,
    target_view: &'a wgpu::TextureView,
    pipeline: &'a wgpu::RenderPipeline,
    pool: &'a BlurPoolTextures,
    uniform_offset: u32,
    clips_bind_group: &'a wgpu::BindGroup,
) {
    encode_fullscreen_blur(
        encoder,
        target_view,
        wgpu::LoadOp::Clear(wgpu::Color::TRANSPARENT),
        pipeline,
        &pool.scene_bind_group,
        uniform_offset,
        clips_bind_group,
        "ravia_scene_blit",
    );
}
