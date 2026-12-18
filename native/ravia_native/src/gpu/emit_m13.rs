//! `M13` / `M14` GPU visual-FX state, capability gating, `ReducedMotion` / `LowPowerMode` time
//! freezing, analytic `InnerShadow`, instanced `FxCore` / `FxProcedural` emission, scoped 2.5D
//! SDF `<LightScene>` emission, and translucent `ELEMENT_KIND_NATIVE_HOST` tint compositing.

use crate::abi::{ColorToken, ValidatedFramePacket, GPU_LITERAL_PALETTE_TAG};
use crate::abi_m13::{
    GpuFxDescriptor, FX_FLAG_DITHER, FX_FLAG_GRAIN, FX_FLAG_THEME_AWARE_FALLBACK,
    FX_FLAG_TIME_ANIMATED, FX_KIND_BORDER_BEAM, FX_KIND_DITHER_GRAIN, FX_KIND_FLUTED_GLASS,
    FX_KIND_HALFTONE, FX_KIND_LIQUID_GLASS, FX_KIND_LIQUID_METAL, FX_KIND_MESH_GRADIENT,
    FX_KIND_PLASTIC, FX_KIND_RING_GLOW, FX_KIND_SHIMMER, FX_KIND_SPARKLES, FX_LAYER_BACKDROP,
    FX_LAYER_FILL, LIGHT_SCENE_FLAG_ENABLE_SPECULAR, MAX_LIGHT_SCENES, RENDER_CAP_DITHER_AND_GRAIN,
    RENDER_CAP_EXTENDED_DYNAMIC_RANGE, RENDER_CAP_INNER_SHADOW, RENDER_CAP_LIQUID_GLASS,
    RENDER_CAP_MESH_GRADIENT, RENDER_CAP_PROCEDURAL_FX, RENDER_CAP_SDF_LIGHTING,
    RENDER_CAP_SHIMMER_AND_BEAM,
};
use crate::abi_m6c::{NodeEffectExt, FRAME_FLAG_REDUCED_MOTION};
use crate::layout::PhysicalRect;

use super::emit_borders::compute_inner_radii_per_side;
use super::fx_glass::BackdropGlassDesc;
use super::fx_pass::{FxInstance, FxPipelineSet};
use super::light_pass::{build_light_scene_uniform, LightPipelineSet, LightSceneUniform};
use super::transform::Transform2D;
use super::{
    finite_non_neg, BatchKind, DrawBatch, PrimitiveInstance, SharedRenderer, KIND_INNER_SHADOW,
    KIND_QUAD,
};

/// Theme palette index of `ThemeColorId.Surface` (`2`) for `O(1)` live capability-disabled fallbacks.
pub(super) const THEME_COLOR_ID_SURFACE: u16 = 2;

/// Theme-indexed `ThemeColorId::Surface` fallback [`ColorToken`].
pub(super) const SURFACE_FALLBACK_TOKEN: ColorToken = ColorToken {
    palette_index: THEME_COLOR_ID_SURFACE,
    reserved: 0,
    literal_rgba8: 0,
};

/// Compact container for all lazy M13 GPU state owned by [`SharedRenderer`].
#[allow(clippy::struct_excessive_bools)]
pub(super) struct M13RendererState {
    pub fx_pipelines: Option<FxPipelineSet>,
    pub light_pipelines: Option<LightPipelineSet>,
    pub fx_instances: Vec<FxInstance>,
    pub light_scenes: Vec<LightSceneUniform>,
    pub used_fx_core: bool,
    pub used_fx_procedural: bool,
    pub light_draw_count: u32,
    pub target_format: wgpu::TextureFormat,
    pub is_edr_surface: bool,
    pub is_edr_frame: bool,
}

impl M13RendererState {
    #[must_use]
    pub fn new(target_format: wgpu::TextureFormat) -> Self {
        Self {
            fx_pipelines: None,
            light_pipelines: None,
            fx_instances: Vec::new(),
            light_scenes: Vec::new(),
            used_fx_core: false,
            used_fx_procedural: false,
            light_draw_count: 0,
            target_format,
            is_edr_surface: target_format == wgpu::TextureFormat::Rgba16Float,
            is_edr_frame: false,
        }
    }

    /// Clears per-frame scratch buffers without releasing heap capacity.
    pub fn clear_frame(&mut self) {
        self.fx_instances.clear();
        self.light_scenes.clear();
        self.used_fx_core = false;
        self.used_fx_procedural = false;
        self.light_draw_count = 0;
    }

    /// Releases lazy FX and `<LightScene>` GPU pipelines/buffers on aggressive trim or context detach.
    /// Returns `true` when at least one GPU pipeline/buffer set was resident and released.
    pub fn release_gpu_resources(&mut self) -> bool {
        let had_fx = self.fx_pipelines.take().is_some();
        let had_light = self.light_pipelines.take().is_some();
        had_fx || had_light
    }

    /// Returns the active per-frame maximum RGB output (`16.0` on active EDR frames, `1.0` otherwise).
    #[must_use]
    pub const fn max_rgb(&self) -> f32 {
        if self.is_edr_frame {
            16.0
        } else {
            1.0
        }
    }
}

/// Returns `true` when `kind` is an intrinsically time-varying visual effect (frozen at `t = 0.0`
/// under `FRAME_FLAG_REDUCED_MOTION` or `FRAME_FLAG_LOW_POWER_MODE`).
#[inline]
#[must_use]
pub(super) const fn is_time_varying_fx_kind(kind: u8) -> bool {
    matches!(kind, FX_KIND_SHIMMER | FX_KIND_BORDER_BEAM)
        || (kind >= FX_KIND_LIQUID_METAL
            && kind <= FX_KIND_SPARKLES
            && kind != FX_KIND_HALFTONE
            && kind != FX_KIND_PLASTIC)
}

/// Returns the required `RENDER_CAP_*` bit for a non-backdrop [`GpuFxDescriptor::kind`].
#[inline]
#[must_use]
const fn required_capability_for_fx_kind(kind: u8) -> u32 {
    match kind {
        FX_KIND_LIQUID_GLASS | FX_KIND_FLUTED_GLASS => RENDER_CAP_LIQUID_GLASS,
        FX_KIND_MESH_GRADIENT => RENDER_CAP_MESH_GRADIENT,
        FX_KIND_DITHER_GRAIN => RENDER_CAP_DITHER_AND_GRAIN,
        FX_KIND_SHIMMER | FX_KIND_BORDER_BEAM | FX_KIND_RING_GLOW => RENDER_CAP_SHIMMER_AND_BEAM,
        FX_KIND_LIQUID_METAL..=FX_KIND_SPARKLES => RENDER_CAP_PROCEDURAL_FX,
        _ => 0,
    }
}

/// Extracts an active Liquid or Fluted Glass [`BackdropGlassDesc`] from `fx` when
/// `RENDER_CAP_LIQUID_GLASS` is enabled.
#[must_use]
pub(super) fn resolve_backdrop_glass_desc(
    packet: &ValidatedFramePacket<'_>,
    fx: &NodeEffectExt,
    effect_scale: f32,
) -> Option<BackdropGlassDesc> {
    let caps = packet.effective_capabilities();
    if (caps & RENDER_CAP_LIQUID_GLASS) == 0 {
        return None;
    }
    let dither_cap = (caps & RENDER_CAP_DITHER_AND_GRAIN) != 0;
    for desc in packet.fx_descriptors_for(fx) {
        if desc.layer_mode != FX_LAYER_BACKDROP
            || (desc.kind != FX_KIND_LIQUID_GLASS && desc.kind != FX_KIND_FLUTED_GLASS)
        {
            continue;
        }
        let intensity = if desc.intensity.is_finite() {
            desc.intensity.clamp(0.0, 4.0)
        } else {
            0.0
        };
        if intensity <= 1e-4 {
            continue;
        }
        let mut flags = desc.flags;
        if !dither_cap {
            flags &= !(FX_FLAG_DITHER | FX_FLAG_GRAIN);
        }
        let p0 = if desc.kind == FX_KIND_LIQUID_GLASS {
            finite_non_neg(desc.param0) * effect_scale
        } else {
            finite_non_neg(desc.param0).max(1.0)
        };
        let p1 = if desc.param1.is_finite() {
            desc.param1.clamp(0.0, 2.0)
        } else {
            0.0
        };
        let p2 = if desc.param2.is_finite() {
            desc.param2
        } else {
            0.0
        };
        let p3 = if desc.param3.is_finite() {
            desc.param3.clamp(0.0, 2.0)
        } else {
            0.0
        };
        let grain_strength = if (flags & FX_FLAG_GRAIN) != 0 && desc.seed.is_finite() {
            desc.seed.clamp(0.0, 1.0)
        } else {
            0.0
        };
        return Some(BackdropGlassDesc {
            kind: desc.kind,
            flags,
            intensity,
            params: [p0, p1, p2, p3],
            grain_strength,
            seed: if desc.seed.is_finite() {
                desc.seed
            } else {
                0.0
            },
            dpi_scale: effect_scale.max(0.5),
            dither_enabled: (flags & FX_FLAG_DITHER) != 0,
            rim_color: desc.color0,
        });
    }
    None
}

impl SharedRenderer {
    /// Updates per-frame EDR state from `packet.effective_capabilities()`.
    #[inline]
    pub(super) const fn sync_m13_frame_flags(&mut self, packet: &ValidatedFramePacket<'_>) {
        let caps = packet.effective_capabilities();
        self.m13.is_edr_frame =
            self.m13.is_edr_surface && (caps & RENDER_CAP_EXTENDED_DYNAMIC_RANGE) != 0;
    }

    /// Returns `true` when lazy FX pipelines (`fx_core` / `fx_procedural`) have been instantiated.
    #[cfg(test)]
    #[must_use]
    pub const fn has_m13_fx_pipelines(&self) -> bool {
        self.m13.fx_pipelines.is_some()
    }

    /// Returns `true` when lazy `<LightScene>` pipelines have been instantiated.
    #[cfg(test)]
    #[must_use]
    pub const fn has_m13_light_pipelines(&self) -> bool {
        self.m13.light_pipelines.is_some()
    }

    /// Returns the effective trace step budget of the first emitted `<LightScene>` (if any).
    #[cfg(test)]
    #[must_use]
    pub fn first_light_scene_max_steps(&self) -> Option<u32> {
        self.m13
            .light_scenes
            .first()
            .map(|u| u.params[2].round() as u32)
    }

    /// Lazily initializes and uploads FX and `<LightScene>` GPU resources (`0 B` when unused).
    pub(super) fn upload_m13_resources(&mut self) {
        if !self.m13.fx_instances.is_empty() {
            let target_format = self.m13.target_format;
            let fx_set = self.m13.fx_pipelines.get_or_insert_with(|| {
                FxPipelineSet::new(&self.device, &self.bind_group_layout, target_format)
            });
            if self.m13.used_fx_core {
                fx_set.ensure_core(&self.device);
            }
            if self.m13.used_fx_procedural {
                fx_set.ensure_procedural(&self.device);
            }
            fx_set.upload(&self.device, &self.queue, &self.m13.fx_instances);
        }
        if !self.m13.light_scenes.is_empty() {
            let target_format = self.m13.target_format;
            let light_set = self.m13.light_pipelines.get_or_insert_with(|| {
                LightPipelineSet::new(&self.device, &self.bind_group_layout, target_format)
            });
            light_set.upload(&self.queue, &self.m13.light_scenes);
        }
    }

    /// Emits up to `3` analytic Gaussian [`crate::abi_m13::InnerShadow`] instances clipped inside
    /// the border-inset rounded box (`KIND_INNER_SHADOW = 8`, gated on `RENDER_CAP_INNER_SHADOW`).
    #[allow(clippy::too_many_arguments)]
    pub(super) fn emit_node_inner_shadows(
        &mut self,
        packet: &ValidatedFramePacket<'_>,
        node_index: usize,
        phys: PhysicalRect,
        radii_px: [f32; 4],
        borders_px: [f32; 4],
        effect_scale: f32,
        clip_rect_px: [f32; 4],
        intersects_clip: bool,
        packed_fx: u32,
    ) {
        if !intersects_clip || (packet.effective_capabilities() & RENDER_CAP_INNER_SHADOW) == 0 {
            return;
        }
        let Some(fx) = packet.node_effect(node_index) else {
            return;
        };
        let inners = packet.inner_shadows_for(fx);
        if inners.is_empty() {
            return;
        }
        let bt = borders_px[0].max(0.0);
        let br = borders_px[1].max(0.0);
        let bb = borders_px[2].max(0.0);
        let bl = borders_px[3].max(0.0);
        let inset_w = phys.width - bl - br;
        let inset_h = phys.height - bt - bb;
        if inset_w <= 0.5 || inset_h <= 0.5 {
            return;
        }
        let inset_rect = [phys.x + bl, phys.y + bt, inset_w, inset_h];
        let inset_radii = compute_inner_radii_per_side(radii_px, borders_px);

        for sh in inners {
            let ox = if sh.offset_x.is_finite() {
                sh.offset_x
            } else {
                0.0
            };
            let oy = if sh.offset_y.is_finite() {
                sh.offset_y
            } else {
                0.0
            };
            let blur = finite_non_neg(sh.blur_px);
            let spread = if sh.spread_px.is_finite() {
                sh.spread_px
            } else {
                0.0
            };
            let has_geom = blur > 0.0 || spread.abs() > 0.0 || ox.abs() > 0.0 || oy.abs() > 0.0;
            if !has_geom || !sh.color.is_visible() {
                continue;
            }
            let tag = KIND_INNER_SHADOW
                | (sh.color.gpu_palette_tag() << 8)
                | (GPU_LITERAL_PALETTE_TAG << 16);
            self.push_instance(
                PrimitiveInstance {
                    rect_px: inset_rect,
                    radii_or_uv: inset_radii,
                    clip_rect_px,
                    params: [
                        ox * effect_scale,
                        oy * effect_scale,
                        blur * effect_scale,
                        spread * effect_scale,
                    ],
                    packed_colors: [tag, sh.color.literal_rgba8, 0, packed_fx],
                },
                BatchKind::Primary,
            );
        }
    }

    /// Emits all attached [`GpuFxDescriptor`] entries matching `target_layer` (`FX_LAYER_FILL` or
    /// `FX_LAYER_OVERLAY`), enforcing `packet.effective_capabilities()`, `ReducedMotion` /
    /// `LowPowerMode` time freezing, and legible theme-indexed fallback fills when disabled.
    #[allow(clippy::too_many_arguments, clippy::too_many_lines)]
    pub(super) fn emit_node_fx_layer(
        &mut self,
        packet: &ValidatedFramePacket<'_>,
        node_index: usize,
        target_layer: u8,
        phys: PhysicalRect,
        radii_px: [f32; 4],
        effect_scale: f32,
        clip_rect_px: [f32; 4],
        intersects_clip: bool,
        packed_fx: u32,
    ) {
        if phys.width <= 0.0 || phys.height <= 0.0 {
            return;
        }
        let Some(fx) = packet.node_effect(node_index) else {
            return;
        };
        let descriptors = packet.fx_descriptors_for(fx);
        if descriptors.is_empty() {
            return;
        }
        let caps = packet.effective_capabilities();
        let freeze_time =
            (packet.frame_flags & FRAME_FLAG_REDUCED_MOTION) != 0 || packet.is_low_power_mode();
        let dither_cap = (caps & RENDER_CAP_DITHER_AND_GRAIN) != 0;
        let node_has_base_bg = packet.nodes[node_index].style.background.is_visible();

        for desc in descriptors {
            if desc.layer_mode != target_layer
                || desc.kind == FX_KIND_LIQUID_GLASS
                || desc.kind == FX_KIND_FLUTED_GLASS
            {
                continue;
            }
            let req_cap = required_capability_for_fx_kind(desc.kind);
            if req_cap == 0 {
                continue;
            }
            if (caps & req_cap) == 0 {
                // M14 capability-disabled fallback for FX_LAYER_FILL when node has no visible base fill.
                if target_layer == FX_LAYER_FILL
                    && (desc.flags & FX_FLAG_THEME_AWARE_FALLBACK) != 0
                    && !node_has_base_bg
                    && intersects_clip
                {
                    let fallback = if desc.color0.is_visible() {
                        desc.color0
                    } else {
                        SURFACE_FALLBACK_TOKEN
                    };
                    let tag = KIND_QUAD
                        | (fallback.gpu_palette_tag() << 8)
                        | (GPU_LITERAL_PALETTE_TAG << 16);
                    self.push_instance(
                        PrimitiveInstance {
                            rect_px: [phys.x, phys.y, phys.width, phys.height],
                            radii_or_uv: radii_px,
                            clip_rect_px,
                            params: [0.0; 4],
                            packed_colors: [tag, fallback.literal_rgba8, 0, packed_fx],
                        },
                        BatchKind::Primary,
                    );
                }
                continue;
            }

            // RingGlow & BorderBeam expand outward past the node's own rect.
            let is_outer_fx = desc.kind == FX_KIND_RING_GLOW || desc.kind == FX_KIND_BORDER_BEAM;
            if !intersects_clip && !is_outer_fx {
                continue;
            }

            let intensity = if desc.intensity.is_finite() {
                desc.intensity.clamp(0.0, 4.0)
            } else {
                0.0
            };
            if intensity <= 1e-4 {
                continue;
            }

            let mut flags = desc.flags;
            if !dither_cap {
                flags &= !(FX_FLAG_DITHER | FX_FLAG_GRAIN);
            }
            let raw_time = if desc.time_seconds.is_finite() {
                desc.time_seconds
            } else {
                0.0
            };
            let effective_time = if freeze_time
                && ((flags & FX_FLAG_TIME_ANIMATED) != 0 || is_time_varying_fx_kind(desc.kind))
            {
                0.0
            } else {
                raw_time
            };
            let seed = if desc.seed.is_finite() {
                desc.seed
            } else {
                0.0
            };

            let params = scale_fx_params(desc, effect_scale);
            let pal_tags = (desc.color0.gpu_palette_tag() & 0x7F)
                | ((desc.color1.gpu_palette_tag() & 0x7F) << 8)
                | ((desc.color2.gpu_palette_tag() & 0x7F) << 16)
                | ((desc.color3.gpu_palette_tag() & 0x7F) << 24);
            let meta0 =
                u32::from(desc.kind) | (u32::from(desc.layer_mode) << 8) | (u32::from(flags) << 16);

            let fx_inst = FxInstance {
                rect_px: [phys.x, phys.y, phys.width, phys.height],
                radii_px,
                clip_rect_px,
                fx_tsis: [effective_time, seed, intensity, effect_scale],
                fx_params: params,
                meta: [meta0, packed_fx, self.active_rclip_slot, pal_tags],
                color_lits: [
                    desc.color0.literal_rgba8,
                    desc.color1.literal_rgba8,
                    desc.color2.literal_rgba8,
                    desc.color3.literal_rgba8,
                ],
            };
            let batch_kind = if desc.kind >= FX_KIND_LIQUID_METAL {
                self.m13.used_fx_procedural = true;
                BatchKind::FxProcedural
            } else {
                self.m13.used_fx_core = true;
                BatchKind::FxCore
            };
            self.push_fx_instance(fx_inst, batch_kind);
        }
    }

    fn push_fx_instance(&mut self, inst: FxInstance, kind: BatchKind) {
        let idx = self.m13.fx_instances.len() as u32;
        self.m13.fx_instances.push(inst);
        if self.batches.len() > self.segment_batch_cursor {
            if let Some(last) = self.batches.last_mut() {
                if last.kind == kind {
                    last.count += 1;
                    return;
                }
            }
        }
        self.batches.push(DrawBatch {
            start: idx,
            count: 1,
            kind,
        });
    }

    /// Emits the `<LightScene>` floor pass (before children) and returns `Some(scene_slot)` when a
    /// post-children specular pass (`LIGHT_SCENE_FLAG_ENABLE_SPECULAR`) must also be emitted.
    #[allow(clippy::too_many_arguments)]
    pub(super) fn maybe_emit_light_scene_floor(
        &mut self,
        packet: &ValidatedFramePacket<'_>,
        node_index: usize,
        phys: PhysicalRect,
        aabb: [f32; 4],
        radii_px: [f32; 4],
        clip_rect_px: [f32; 4],
        transform: Transform2D,
        use_affine: bool,
        effective_opacity: f32,
    ) -> Option<u16> {
        if (packet.effective_capabilities() & RENDER_CAP_SDF_LIGHTING) == 0 {
            return None;
        }
        if self.m13.light_scenes.len() >= MAX_LIGHT_SCENES {
            return None;
        }
        let fx = packet.node_effect(node_index)?;
        let scene = packet.light_scene_for(fx)?;
        if scene.light_count == 0 && scene.ambient_intensity <= 1e-4 {
            return None;
        }
        if clip_rect_px[2] <= clip_rect_px[0] || clip_rect_px[3] <= clip_rect_px[1] {
            return None;
        }

        let uniform = build_light_scene_uniform(
            packet,
            node_index,
            scene,
            phys,
            aabb,
            radii_px,
            clip_rect_px,
            transform,
            use_affine,
            effective_opacity,
            self.active_rclip_slot,
            packet.is_low_power_mode(),
        );
        if uniform.quad_bounds_px[2] <= uniform.quad_bounds_px[0]
            || uniform.quad_bounds_px[3] <= uniform.quad_bounds_px[1]
        {
            return None;
        }
        let slot = self.m13.light_scenes.len() as u16;
        self.m13.light_scenes.push(uniform);
        self.batches.push(DrawBatch {
            start: 0,
            count: 1,
            kind: BatchKind::LightSceneFloor(slot),
        });
        self.m13.light_draw_count = self.m13.light_draw_count.saturating_add(1);
        ((scene.flags & LIGHT_SCENE_FLAG_ENABLE_SPECULAR) != 0).then_some(slot)
    }

    /// Emits the post-children additive `<LightScene>` specular rim pass for `scene_slot`.
    pub(super) fn emit_light_scene_specular(&mut self, scene_slot: u16) {
        self.batches.push(DrawBatch {
            start: 0,
            count: 1,
            kind: BatchKind::LightSceneSpecular(scene_slot),
        });
        self.m13.light_draw_count = self.m13.light_draw_count.saturating_add(1);
    }

    /// Composites an optional translucent background/gradient tint 1:1 over `content_phys` right
    /// after `BatchKind::NativeHolePunch` (Pre-Wave-6 review #5). Emits `0` instances when transparent.
    #[allow(clippy::too_many_arguments)]
    pub(super) fn emit_native_host_tint(
        &mut self,
        packet: &ValidatedFramePacket<'_>,
        node_index: usize,
        content_phys: PhysicalRect,
        inner_radii: [f32; 4],
        host_clip: [f32; 4],
        unrotated_packed_fx: u32,
    ) {
        let bg = packet.nodes[node_index].style.background;
        let gradient_slot = self.resolve_node_gradient_slot(packet, node_index);
        if !bg.is_visible() && gradient_slot == 0 {
            return;
        }
        let tag = KIND_QUAD
            | (bg.gpu_palette_tag() << 8)
            | (GPU_LITERAL_PALETTE_TAG << 16)
            | ((gradient_slot & 0xFF) << 24);
        self.push_instance(
            PrimitiveInstance {
                rect_px: [
                    content_phys.x,
                    content_phys.y,
                    content_phys.width,
                    content_phys.height,
                ],
                radii_or_uv: inner_radii,
                clip_rect_px: host_clip,
                params: [0.0; 4],
                packed_colors: [tag, bg.literal_rgba8, 0, unrotated_packed_fx],
            },
            BatchKind::Primary,
        );
    }
}

/// Scales logical-point parameters (`*Px`) by `effect_scale` per the locked §3.6 parameter table.
fn scale_fx_params(desc: &GpuFxDescriptor, effect_scale: f32) -> [f32; 4] {
    let f = |v: f32| if v.is_finite() { v } else { 0.0 };
    let mut p = [
        f(desc.param0),
        f(desc.param1),
        f(desc.param2),
        f(desc.param3),
    ];
    match desc.kind {
        FX_KIND_DITHER_GRAIN | crate::abi_m13::FX_KIND_NEON_HEAT_GLOW if p[1] > 0.0 => {
            p[1] *= effect_scale;
        }
        FX_KIND_BORDER_BEAM => {
            if p[0] > 0.0 {
                p[0] *= effect_scale;
            }
            if p[3] > 0.0 {
                p[3] *= effect_scale;
            }
        }
        FX_KIND_RING_GLOW | FX_KIND_HALFTONE | FX_KIND_PLASTIC if p[0] > 0.0 => {
            p[0] *= effect_scale;
        }
        _ => {}
    }
    p
}
