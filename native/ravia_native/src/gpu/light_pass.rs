//! Lazy scoped 2.5D SDF `<LightScene>` GPU pipelines (`light_sdf.wgsl`), dynamic-offset UBO slab
//! (`4,736 B` per scene, device-aligned stride, max `16` scenes), and post-layout explicit +
//! `Transform2D`-composing descendant occluder collection (`0 B` VRAM when unused).

use std::mem::{align_of, offset_of, size_of};
use std::num::NonZeroU64;

use crate::abi::{
    ValidatedFramePacket, ELEMENT_KIND_TEXT, LITERAL_PALETTE_SENTINEL, NONE_INDEX,
    STYLE_FLAG_ACTIVE_MOTION_NO_SNAP, STYLE_FLAG_DISPLAY_NONE, STYLE_FLAG_OVERLAY_PORTAL,
    THEME_ALPHA_SCALE_FLAG,
};
use crate::abi_m13::{
    LightSceneDesc, DEFAULT_LIGHT_TRACE_STEPS, FX_LAYER_BACKDROP, FX_LAYER_FILL,
    LIGHT_SCENE_FLAG_AUTO_COLLECT_OCCLUDERS, LIGHT_SCENE_FLAG_CLIP_TO_SCENE_BOUNDS,
    LIGHT_SOURCE_FLAG_SCENE_LOCAL_COORDS, MAX_LIGHTS_PER_SCENE, MAX_LIGHT_SCENES,
    MAX_LIGHT_TRACE_STEPS, MAX_OCCLUDERS_PER_SCENE,
};
use crate::layout::PhysicalRect;

use super::emit_m6c::is_node_hero_overlay;
use super::finite_non_neg;
use super::transform::{map_layout_box_for_gpu, node_visual_effect, Transform2D};

/// Maximum sphere-trace steps when `FRAME_FLAG_LOW_POWER_MODE` is active.
const LOW_POWER_MAX_LIGHT_STEPS: u16 = 8;

/// GPU-packed 2.5D light source (`64 B`, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, bytemuck::Pod, bytemuck::Zeroable)]
pub(super) struct GpuLightSource {
    /// `[x_px, y_px, z_px, radius_px]`.
    pub pos_xyz_radius: [f32; 4],
    /// `[dir_x, dir_y, cone_cos_outer, falloff]`.
    pub dir_xy_cone_falloff: [f32; 4],
    /// `[pal_tag, literal_rgba8, kind, flags]`.
    pub color_meta: [u32; 4],
    /// `[intensity, 0, 0, 0]`.
    pub intensity_pad: [f32; 4],
}

/// GPU-packed 2.5D rounded-box SDF occluder (`32 B`, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, bytemuck::Pod, bytemuck::Zeroable)]
pub(super) struct GpuLightOccluder {
    /// `[center_x_px, center_y_px, half_w_px, half_h_px]`.
    pub center_half_px: [f32; 4],
    /// `[corner_radius_px, elevation_px, opacity, 0]`.
    pub radius_elev_opacity: [f32; 4],
}

/// Complete `@group(1) @binding(0)` uniform payload for one `<LightScene>` (`4,736 B <= 16,384 B`).
#[repr(C)]
#[derive(Copy, Clone, Debug, bytemuck::Pod, bytemuck::Zeroable)]
pub(super) struct LightSceneUniform {
    pub scene_rect_px: [f32; 4],
    pub radii_px: [f32; 4],
    pub clip_rect_px: [f32; 4],
    pub inv_affine: [f32; 4],
    pub ambient_meta: [u32; 4],
    pub params: [f32; 4],
    pub extra: [f32; 4],
    pub quad_bounds_px: [f32; 4],
    pub lights: [GpuLightSource; MAX_LIGHTS_PER_SCENE as usize],
    pub occluders: [GpuLightOccluder; MAX_OCCLUDERS_PER_SCENE as usize],
}

impl Default for LightSceneUniform {
    fn default() -> Self {
        Self {
            scene_rect_px: [0.0; 4],
            radii_px: [0.0; 4],
            clip_rect_px: [0.0; 4],
            inv_affine: [1.0, 0.0, 0.0, 1.0],
            ambient_meta: [0; 4],
            params: [0.0; 4],
            extra: [0.0; 4],
            quad_bounds_px: [0.0; 4],
            lights: [GpuLightSource::default(); MAX_LIGHTS_PER_SCENE as usize],
            occluders: [GpuLightOccluder::default(); MAX_OCCLUDERS_PER_SCENE as usize],
        }
    }
}

const _: () = {
    assert!(size_of::<GpuLightSource>() == 64);
    assert!(size_of::<GpuLightOccluder>() == 32);
    assert!(size_of::<LightSceneUniform>() == 4_736);
    assert!(size_of::<LightSceneUniform>() <= 16_384);
    assert!(align_of::<LightSceneUniform>() == 4);
    assert!(offset_of!(LightSceneUniform, lights) == 128);
    assert!(offset_of!(LightSceneUniform, occluders) == 640);
};

/// Lazy alpha-preserving dual-layer `<LightScene>` pipelines + dynamic-offset UBO slab.
pub(super) struct LightPipelineSet {
    floor_pipeline: wgpu::RenderPipeline,
    specular_pipeline: wgpu::RenderPipeline,
    uniform_buffer: wgpu::Buffer,
    uniform_bind_group: wgpu::BindGroup,
    uniform_stride: u32,
    upload_scratch: Vec<u8>,
}

impl LightPipelineSet {
    #[must_use]
    #[allow(clippy::too_many_lines)]
    pub fn new(
        device: &wgpu::Device,
        primary_bind_group_layout: &wgpu::BindGroupLayout,
        target_format: wgpu::TextureFormat,
    ) -> Self {
        let raw_size = size_of::<LightSceneUniform>() as u32;
        let min_align = device.limits().min_uniform_buffer_offset_alignment.max(256);
        let uniform_stride = raw_size.div_ceil(min_align) * min_align;
        let slab_bytes = u64::from(uniform_stride) * (MAX_LIGHT_SCENES as u64);

        let uniform_buffer = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("ravia_light_scene_ubo_slab"),
            size: slab_bytes,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });

        let scene_bgl = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("ravia_light_scene_bgl"),
            entries: &[wgpu::BindGroupLayoutEntry {
                binding: 0,
                visibility: wgpu::ShaderStages::VERTEX_FRAGMENT,
                ty: wgpu::BindingType::Buffer {
                    ty: wgpu::BufferBindingType::Uniform,
                    has_dynamic_offset: true,
                    min_binding_size: NonZeroU64::new(u64::from(raw_size)),
                },
                count: None,
            }],
        });

        let uniform_bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("ravia_light_scene_bg"),
            layout: &scene_bgl,
            entries: &[wgpu::BindGroupEntry {
                binding: 0,
                resource: wgpu::BindingResource::Buffer(wgpu::BufferBinding {
                    buffer: &uniform_buffer,
                    offset: 0,
                    size: NonZeroU64::new(u64::from(raw_size)),
                }),
            }],
        });

        let shader = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("ravia_light_sdf_wgsl"),
            source: wgpu::ShaderSource::Wgsl(include_str!("../shaders/light_sdf.wgsl").into()),
        });

        let pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("ravia_light_pipeline_layout"),
            bind_group_layouts: &[primary_bind_group_layout, &scene_bgl],
            push_constant_ranges: &[],
        });

        // Alpha-preserving floor blend: out.rgb = light_rgb * dst.a + dst.rgb * (1 - shadow_a), out.a = dst.a.
        let floor_blend = wgpu::BlendState {
            color: wgpu::BlendComponent {
                src_factor: wgpu::BlendFactor::DstAlpha,
                dst_factor: wgpu::BlendFactor::OneMinusSrcAlpha,
                operation: wgpu::BlendOperation::Add,
            },
            alpha: wgpu::BlendComponent {
                src_factor: wgpu::BlendFactor::Zero,
                dst_factor: wgpu::BlendFactor::One,
                operation: wgpu::BlendOperation::Add,
            },
        };

        // Alpha-preserving additive specular blend: out.rgb = spec_rgb * dst.a + dst.rgb, out.a = dst.a.
        let specular_blend = wgpu::BlendState {
            color: wgpu::BlendComponent {
                src_factor: wgpu::BlendFactor::DstAlpha,
                dst_factor: wgpu::BlendFactor::One,
                operation: wgpu::BlendOperation::Add,
            },
            alpha: wgpu::BlendComponent {
                src_factor: wgpu::BlendFactor::Zero,
                dst_factor: wgpu::BlendFactor::One,
                operation: wgpu::BlendOperation::Add,
            },
        };

        let make = |label: &'static str, entry: &'static str, blend: wgpu::BlendState| {
            let _compiling = crate::native_heap::Compiling;
            device.create_render_pipeline(&wgpu::RenderPipelineDescriptor {
                label: Some(label),
                layout: Some(&pipeline_layout),
                vertex: wgpu::VertexState {
                    module: &shader,
                    entry_point: Some("vs_main"),
                    compilation_options: wgpu::PipelineCompilationOptions::default(),
                    buffers: &[],
                },
                fragment: Some(wgpu::FragmentState {
                    module: &shader,
                    entry_point: Some(entry),
                    compilation_options: wgpu::PipelineCompilationOptions::default(),
                    targets: &[Some(wgpu::ColorTargetState {
                        format: target_format,
                        blend: Some(blend),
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

        let floor_pipeline = make("ravia_light_floor_pipeline", "fs_light_floor", floor_blend);
        let specular_pipeline = make(
            "ravia_light_specular_pipeline",
            "fs_light_specular",
            specular_blend,
        );

        Self {
            floor_pipeline,
            specular_pipeline,
            uniform_buffer,
            uniform_bind_group,
            uniform_stride,
            upload_scratch: Vec::with_capacity((uniform_stride as usize) * 2),
        }
    }

    /// Uploads all active `<LightSceneUniform>` payloads into the dynamic-offset UBO slab.
    pub fn upload(&mut self, queue: &wgpu::Queue, scenes: &[LightSceneUniform]) {
        if scenes.is_empty() {
            return;
        }
        let stride = self.uniform_stride as usize;
        let count = scenes.len().min(MAX_LIGHT_SCENES);
        self.upload_scratch.clear();
        self.upload_scratch.resize(count * stride, 0);
        for (i, scene) in scenes.iter().take(count).enumerate() {
            let bytes = bytemuck::bytes_of(scene);
            let off = i * stride;
            self.upload_scratch[off..off + bytes.len()].copy_from_slice(bytes);
        }
        queue.write_buffer(&self.uniform_buffer, 0, &self.upload_scratch);
    }

    #[must_use]
    pub const fn floor_pipeline(&self) -> &wgpu::RenderPipeline {
        &self.floor_pipeline
    }

    #[must_use]
    pub const fn specular_pipeline(&self) -> &wgpu::RenderPipeline {
        &self.specular_pipeline
    }

    #[must_use]
    pub const fn bind_group(&self) -> &wgpu::BindGroup {
        &self.uniform_bind_group
    }

    #[must_use]
    pub const fn dynamic_offset(&self, scene_slot: u16) -> u32 {
        (scene_slot as u32) * self.uniform_stride
    }
}

/// Packs a [`LightSceneDesc`] into a GPU-ready [`LightSceneUniform`], resolving explicit
/// `target_node_index` occluders, `Transform2D`-composing auto-collected descendant occluders,
/// `LIGHT_SOURCE_FLAG_SCENE_LOCAL_COORDS`, `LIGHT_SCENE_FLAG_CLIP_TO_SCENE_BOUNDS`, and
/// `FRAME_FLAG_LOW_POWER_MODE` step clamping.
#[allow(clippy::too_many_arguments, clippy::too_many_lines)]
#[must_use]
pub(super) fn build_light_scene_uniform(
    packet: &ValidatedFramePacket<'_>,
    node_index: usize,
    scene: &LightSceneDesc,
    phys: PhysicalRect,
    aabb: [f32; 4],
    radii_px: [f32; 4],
    clip_rect_px: [f32; 4],
    transform: Transform2D,
    use_affine: bool,
    effective_opacity: f32,
    rclip_slot: u32,
    low_power: bool,
) -> LightSceneUniform {
    let scale = packet.dpi_scale;
    let uniform_scale = transform.uniform_scale();
    let effect_scale = if use_affine {
        scale
    } else {
        scale * uniform_scale
    };
    let scene_box = &packet.layout_boxes_out[node_index];
    let inv_affine = if use_affine {
        transform.inverse_linear_matrix()
    } else {
        let (s, c) = transform.rotation_radians().sin_cos();
        [c, s, -s, c]
    };
    let aa_scale = if use_affine {
        transform.min_axis_scale().max(1e-3)
    } else {
        1.0
    };

    let raw_steps = if scene.max_steps == 0 {
        DEFAULT_LIGHT_TRACE_STEPS
    } else {
        scene.max_steps.min(MAX_LIGHT_TRACE_STEPS)
    };
    let eff_steps = if low_power {
        raw_steps.min(LOW_POWER_MAX_LIGHT_STEPS)
    } else {
        raw_steps
    };

    let quad_bounds_px = if (scene.flags & LIGHT_SCENE_FLAG_CLIP_TO_SCENE_BOUNDS) != 0 {
        [
            clip_rect_px[0].max(aabb[0] - 1.0),
            clip_rect_px[1].max(aabb[1] - 1.0),
            clip_rect_px[2].min(aabb[2] + 1.0),
            clip_rect_px[3].min(aabb[3] + 1.0),
        ]
    } else {
        clip_rect_px
    };

    let mut out = LightSceneUniform {
        scene_rect_px: [phys.x, phys.y, phys.width, phys.height],
        radii_px,
        clip_rect_px,
        inv_affine,
        ambient_meta: [
            scene.ambient_color.gpu_palette_tag(),
            scene.ambient_color.literal_rgba8,
            0,
            0,
        ],
        params: [
            if scene.ambient_intensity.is_finite() {
                scene.ambient_intensity.clamp(0.0, 2.0)
            } else {
                0.0
            },
            if scene.shadow_softness.is_finite() && scene.shadow_softness > 0.0 {
                scene.shadow_softness
            } else {
                8.0
            },
            f32::from(eff_steps),
            f32::from(scene.flags),
        ],
        extra: [
            if scene.elevation_scale.is_finite() && scene.elevation_scale >= 0.0 {
                scene.elevation_scale
            } else {
                1.0
            },
            effective_opacity.clamp(0.0, 1.0),
            rclip_slot as f32,
            aa_scale,
        ],
        quad_bounds_px,
        ..LightSceneUniform::default()
    };

    // Pack up to 8 lights.
    let src_lights = packet.light_sources_for(scene);
    let mut light_count = 0usize;
    for light in src_lights.iter().take(MAX_LIGHTS_PER_SCENE as usize) {
        let lx = if light.x.is_finite() { light.x } else { 0.0 };
        let ly = if light.y.is_finite() { light.y } else { 0.0 };
        let [px, py] = if (light.flags & LIGHT_SOURCE_FLAG_SCENE_LOCAL_COORDS) != 0 {
            transform.transform_point((scene_box.x + lx) * scale, (scene_box.y + ly) * scale)
        } else {
            [lx * scale, ly * scale]
        };
        let z_px = finite_non_neg(light.z).max(1.0) * effect_scale;
        let radius_px = finite_non_neg(light.radius).max(1.0) * effect_scale;
        let dx = if light.dir_x.is_finite() {
            light.dir_x
        } else {
            0.0
        };
        let dy = if light.dir_y.is_finite() {
            light.dir_y
        } else {
            0.0
        };
        let [tdx, tdy] = if (light.flags & LIGHT_SOURCE_FLAG_SCENE_LOCAL_COORDS) != 0 {
            [
                transform.a.mul_add(dx, transform.b * dy),
                transform.c.mul_add(dx, transform.d * dy),
            ]
        } else {
            [dx, dy]
        };
        out.lights[light_count] = GpuLightSource {
            pos_xyz_radius: [px, py, z_px, radius_px],
            dir_xy_cone_falloff: [
                tdx,
                tdy,
                if light.cone_cos_outer.is_finite() {
                    light.cone_cos_outer.clamp(-1.0, 0.998)
                } else {
                    -1.0
                },
                if light.falloff.is_finite() && light.falloff > 0.0 {
                    light.falloff
                } else {
                    2.0
                },
            ],
            color_meta: [
                light.color.gpu_palette_tag(),
                light.color.literal_rgba8,
                u32::from(light.kind),
                u32::from(light.flags),
            ],
            intensity_pad: [
                if light.intensity.is_finite() {
                    light.intensity.clamp(0.0, 16.0)
                } else {
                    0.0
                },
                0.0,
                0.0,
                0.0,
            ],
        };
        light_count += 1;
    }
    out.ambient_meta[2] = light_count as u32;

    // Pack explicit occluders (both explicit rects and `target_node_index != NONE_INDEX`).
    let mut occ_count = 0usize;
    let max_occ = MAX_OCCLUDERS_PER_SCENE as usize;
    let elev_scale = out.extra[0];
    for occ in packet.light_occluders_for(scene) {
        if occ_count >= max_occ {
            break;
        }
        let op = if occ.opacity.is_finite() {
            occ.opacity.clamp(0.0, 1.0)
        } else {
            1.0
        };
        if op <= 0.001 {
            continue;
        }
        let elev_px = finite_non_neg(occ.elevation) * elev_scale * effect_scale;
        if occ.target_node_index == NONE_INDEX {
            let w_logical = finite_non_neg(occ.width);
            let h_logical = finite_non_neg(occ.height);
            if w_logical > 0.0 && h_logical > 0.0 {
                let ox = if occ.x.is_finite() { occ.x } else { 0.0 };
                let oy = if occ.y.is_finite() { occ.y } else { 0.0 };
                let [cx, cy] = transform.transform_point(
                    w_logical.mul_add(0.5, scene_box.x + ox) * scale,
                    h_logical.mul_add(0.5, scene_box.y + oy) * scale,
                );
                let hw = w_logical * 0.5 * scale * transform.scale_x();
                let hh = h_logical * 0.5 * scale * transform.scale_y();
                let r_px = finite_non_neg(occ.corner_radius) * effect_scale;
                out.occluders[occ_count] = GpuLightOccluder {
                    center_half_px: [cx, cy, hw, hh],
                    radius_elev_opacity: [r_px, elev_px, op, 0.0],
                };
                occ_count += 1;
            }
        } else {
            let tidx = occ.target_node_index as usize;
            if let Some(target_node) = packet.nodes.get(tidx) {
                if (target_node.style.flags & STYLE_FLAG_DISPLAY_NONE) == 0 {
                    let t_eff = resolve_node_world_transform(packet, tidx, scale);
                    let t_box = &packet.layout_boxes_out[tidx];
                    let no_snap = (target_node.style.flags & STYLE_FLAG_ACTIVE_MOTION_NO_SNAP) != 0
                        || !t_eff.is_identity();
                    let (_, aabb) = map_layout_box_for_gpu(t_box, scale, no_snap, t_eff, false);
                    let w = (aabb[2] - aabb[0]).max(0.0);
                    let h = (aabb[3] - aabb[1]).max(0.0);
                    if w > 0.5 && h > 0.5 {
                        let r = avg_corner_radius(target_node.style.border_radius)
                            * scale
                            * t_eff.uniform_scale();
                        out.occluders[occ_count] = GpuLightOccluder {
                            center_half_px: [
                                aabb[0] + w * 0.5,
                                aabb[1] + h * 0.5,
                                w * 0.5,
                                h * 0.5,
                            ],
                            radius_elev_opacity: [r, elev_px, op, 0.0],
                        };
                        occ_count += 1;
                    }
                }
            }
        }
    }

    // Auto-collect descendant occluders composing each descendant's `Transform2D`.
    if (scene.flags & LIGHT_SCENE_FLAG_AUTO_COLLECT_OCCLUDERS) != 0 && occ_count < max_occ {
        collect_descendant_occluders(
            packet,
            node_index,
            transform,
            scale,
            8.0 * elev_scale * effect_scale,
            &mut out.occluders,
            &mut occ_count,
            max_occ,
        );
    }

    out.ambient_meta[3] = occ_count as u32;
    out
}

#[allow(clippy::too_many_arguments)]
fn collect_descendant_occluders(
    packet: &ValidatedFramePacket<'_>,
    parent_idx: usize,
    parent_transform: Transform2D,
    scale: f32,
    default_elev_px: f32,
    out: &mut [GpuLightOccluder; MAX_OCCLUDERS_PER_SCENE as usize],
    occ_count: &mut usize,
    max_occ: usize,
) {
    let mut child = packet.nodes[parent_idx].first_child_index;
    while child != NONE_INDEX && *occ_count < max_occ {
        let cidx = child as usize;
        let node = &packet.nodes[cidx];
        child = node.next_sibling_index;

        if (node.style.flags & (STYLE_FLAG_DISPLAY_NONE | STYLE_FLAG_OVERLAY_PORTAL)) != 0
            || is_node_hero_overlay(packet, cidx)
        {
            continue;
        }
        let lbox = &packet.layout_boxes_out[cidx];
        let (child_transform, child_opacity) = node_visual_effect(packet, cidx)
            .map_or((parent_transform, 1.0), |eff| {
                parent_transform.compose_visual_effect(1.0, eff, lbox, scale)
            });
        if child_opacity <= 0.001 || child_transform.is_collapsed() {
            continue;
        }

        let is_visible_box = node.kind != ELEMENT_KIND_TEXT
            && (node.style.background.is_visible()
                || (node.style.border_width > 0.0 && node.style.border_color.is_visible())
                || packet.node_gradient(cidx).is_some());
        if is_visible_box {
            let no_snap = (node.style.flags & STYLE_FLAG_ACTIVE_MOTION_NO_SNAP) != 0
                || !child_transform.is_identity();
            let (_, aabb) = map_layout_box_for_gpu(lbox, scale, no_snap, child_transform, false);
            let w = (aabb[2] - aabb[0]).max(0.0);
            let h = (aabb[3] - aabb[1]).max(0.0);
            if w > 0.5 && h > 0.5 {
                let r = avg_corner_radius(node.style.border_radius)
                    * scale
                    * child_transform.uniform_scale();
                let occ_opacity = compute_auto_occluder_opacity(packet, cidx, node, child_opacity);
                out[*occ_count] = GpuLightOccluder {
                    center_half_px: [aabb[0] + w * 0.5, aabb[1] + h * 0.5, w * 0.5, h * 0.5],
                    radius_elev_opacity: [r, default_elev_px, occ_opacity, 0.0],
                };
                *occ_count += 1;
            }
        }

        if node.first_child_index != NONE_INDEX && *occ_count < max_occ {
            collect_descendant_occluders(
                packet,
                cidx,
                child_transform,
                scale,
                default_elev_px,
                out,
                occ_count,
                max_occ,
            );
        }
    }
}

/// Computes physical light-occlusion opacity for an auto-collected descendant box:
/// opaque fills cast full shadows (`1.0`), whereas translucent backdrop/Liquid Glass surfaces
/// transmit light through the glass while casting a softer translucent shadow.
fn compute_auto_occluder_opacity(
    packet: &ValidatedFramePacket<'_>,
    node_idx: usize,
    node: &crate::abi::ElementNode,
    child_opacity: f32,
) -> f32 {
    let base = child_opacity.clamp(0.0, 1.0);
    let has_gradient = packet.node_gradient(node_idx).is_some();
    let (has_backdrop_glass, has_fill_fx) =
        packet.node_effect(node_idx).map_or((false, false), |fx| {
            let mut backdrop = fx.safe_backdrop_blur_px() > 0.0;
            let mut fill = false;
            for desc in packet.fx_descriptors_for(fx) {
                if desc.layer_mode == FX_LAYER_BACKDROP {
                    backdrop = true;
                } else if desc.layer_mode == FX_LAYER_FILL {
                    fill = true;
                }
            }
            (backdrop, fill)
        });
    if has_gradient || has_fill_fx {
        return base;
    }

    let bg = node.style.background;
    let bg_alpha = if !bg.is_visible() {
        0.0
    } else if bg.palette_index == LITERAL_PALETTE_SENTINEL
        || (bg.literal_rgba8 & THEME_ALPHA_SCALE_FLAG) != 0
    {
        f32::from((bg.literal_rgba8 & 0xFF) as u8) / 255.0
    } else {
        1.0
    };

    if has_backdrop_glass {
        // Glass panels transmit most behind-the-glass illumination into their backdrop blur/refraction
        // pass while still casting a realistic soft translucent shadow.
        return (base * (0.24 + bg_alpha * 0.45)).clamp(0.20, 0.55);
    }
    if bg_alpha < 0.99 {
        return (base * bg_alpha.max(0.20)).clamp(0.0, 1.0);
    }
    base
}

/// Composes the full root-to-node `Transform2D` for an explicit `target_node_index` occluder.
fn resolve_node_world_transform(
    packet: &ValidatedFramePacket<'_>,
    target_idx: usize,
    scale: f32,
) -> Transform2D {
    let root_idx = packet.root_node_index as usize;
    if root_idx >= packet.nodes.len() || target_idx >= packet.nodes.len() {
        return Transform2D::IDENTITY;
    }
    find_node_world_transform_dfs(packet, root_idx, target_idx, Transform2D::IDENTITY, scale)
        .unwrap_or(Transform2D::IDENTITY)
}

fn find_node_world_transform_dfs(
    packet: &ValidatedFramePacket<'_>,
    cur_idx: usize,
    target_idx: usize,
    parent_transform: Transform2D,
    scale: f32,
) -> Option<Transform2D> {
    let node_transform = node_visual_effect(packet, cur_idx).map_or(parent_transform, |eff| {
        let (next, _) = parent_transform.compose_visual_effect(
            1.0,
            eff,
            &packet.layout_boxes_out[cur_idx],
            scale,
        );
        next
    });
    if cur_idx == target_idx {
        return Some(node_transform);
    }
    let mut child = packet.nodes[cur_idx].first_child_index;
    while child != NONE_INDEX {
        let cidx = child as usize;
        if cidx >= packet.nodes.len() {
            break;
        }
        if let Some(found) =
            find_node_world_transform_dfs(packet, cidx, target_idx, node_transform, scale)
        {
            return Some(found);
        }
        child = packet.nodes[cidx].next_sibling_index;
    }
    None
}

#[inline]
const fn avg_corner_radius(c: crate::abi::Corners) -> f32 {
    let tl = finite_non_neg(c.top_left);
    let tr = finite_non_neg(c.top_right);
    let br = finite_non_neg(c.bottom_right);
    let bl = finite_non_neg(c.bottom_left);
    (tl + tr + br + bl) * 0.25
}
