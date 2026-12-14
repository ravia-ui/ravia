// Ported from three.js r186 (src/renderers/common/Renderer.js `_projectObject`/`_renderObjects`
// order, transparent DoubleSide back/front passes; src/renderers/common/Info.js counters),
// MIT License, Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

//! The native 3D renderer: `submit` (flush ABI → validated, culled, sorted draw list) and
//! `render` (HDR scene pass + output pass into a viewport target).

use std::fmt;

use crate::abi::{
    FrameInput, RaviaThreeDrawItem, RaviaThreeInfo, SubmitError, COLOR_SPACE_SRGB, FRAME_ALPHA,
    FRAME_AUTO_CLEAR, FRAME_MULTISAMPLE, FRAME_SORT_OBJECTS, INFO_DEGRADED, INFO_OVER_BUDGET,
    INFO_UPLOADS_DEFERRED, ITEM_FRUSTUM_CULLED, ITEM_NEGATIVE_DETERMINANT, MATERIAL_BASIC,
    MATERIAL_DEPTH, MATERIAL_NORMAL, SIDE_BACK, SIDE_FRONT, TONE_MAPPING_CUSTOM,
    TONE_MAPPING_NEUTRAL,
};
use crate::budget::BudgetPool;
use crate::lights::LightSet;
use crate::pipelines::{
    CameraUniform, DrawUniform, OutputUniform, PipelineKey, Pipelines, VertexLayout, UNIFORM_SLOT,
};
use crate::resources::{Geometry, Material, Resources, MAX_SLOTS};
use crate::scene::{self, Frustum, SortEntry};
use crate::targets::{EnsuredTargets, TargetRequest, Targets};

/// Viewport attachments for one frame (mirrors `ravia_native`'s viewport targets; this crate
/// knows only `wgpu`).
pub struct RenderTargets<'a> {
    /// Color attachment: a multisampled view when `sample_count > 1`, else the output texture.
    pub color_view: &'a wgpu::TextureView,
    /// Single-sample resolve target; required when `sample_count > 1`, forbidden otherwise.
    pub resolve_view: Option<&'a wgpu::TextureView>,
    /// Optional depth attachment with the same sample count as `color_view`.
    pub depth_view: Option<&'a wgpu::TextureView>,
    /// Sample count of `color_view` and `depth_view` (`1` or `4`).
    pub sample_count: u32,
    /// Format of the single-sample output texture (`Rgba8Unorm` for Ravia viewports).
    pub color_format: wgpu::TextureFormat,
}

/// Everything [`Renderer::render`] needs for one frame.
pub struct RenderFrame<'a> {
    /// Shared GPU device (cloned and cached for uploads in later submits).
    pub device: &'a wgpu::Device,
    /// Shared GPU queue (cloned and cached for uploads in later submits).
    pub queue: &'a wgpu::Queue,
    /// Encoder the caller submits after `render` returns `Ok`.
    pub encoder: &'a mut wgpu::CommandEncoder,
    /// Viewport attachments. The 3D path writes the single-sample output texture
    /// (`resolve_view` when multisampled, else `color_view`).
    pub targets: RenderTargets<'a>,
    /// Output width in physical pixels.
    pub width_px: u32,
    /// Output height in physical pixels.
    pub height_px: u32,
    /// Identity of `device`; a change drops all GPU state and bumps the resync epoch.
    pub device_key: u64,
}

/// Errors returned by [`Renderer::render`].
#[derive(Copy, Clone, Debug, PartialEq, Eq)]
pub enum RendererError {
    /// The targets are inconsistent (missing or unexpected resolve view, unsupported sample count).
    InvalidTargets,
    /// The device cannot run the renderer (`min_uniform_buffer_offset_alignment > 256`).
    Unsupported,
    /// Scene targets or the output pipeline could not be created.
    RenderFailed,
}

impl fmt::Display for RendererError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::InvalidTargets => f.write_str("invalid render targets"),
            Self::Unsupported => f.write_str("device unsupported by the 3D renderer"),
            Self::RenderFailed => f.write_str("3D render failed"),
        }
    }
}

impl std::error::Error for RendererError {}

/// Camera, clear and output state of the last submit.
#[derive(Copy, Clone, Debug)]
struct FrameState {
    camera: CameraUniform,
    clear: [f32; 4],
    flags: u32,
    tone_mapping: u32,
    exposure: f32,
    output_color_space: u32,
    pixel_ratio: f32,
    width: f32,
    height: f32,
}

/// One recorded draw: an item, the side of this pass and its uniform slot.
#[derive(Copy, Clone, Debug)]
struct Draw {
    item: u32,
    side: u32,
    wireframe: bool,
}

/// Cached device + device-bound state.
struct Gpu {
    device: wgpu::Device,
    queue: wgpu::Queue,
    pipelines: Option<Pipelines>,
}

/// Capacities of the renderer-owned per-frame vectors (steady-state no-growth checks).
#[derive(Copy, Clone, Debug, PartialEq, Eq)]
pub struct FrameCapacities {
    /// Draw items.
    pub items: usize,
    /// Opaque sort list.
    pub opaque: usize,
    /// Transparent sort list.
    pub transparent: usize,
    /// Recorded draws.
    pub draws: usize,
    /// Per-draw uniforms.
    pub uniforms: usize,
    /// Cached pipeline keys.
    pub pipelines: usize,
    /// Per-draw uniform ring slots.
    pub uniform_ring: u64,
    /// Light packing vectors.
    pub lights: usize,
}

/// Native 3D renderer instance (one per `WebGPURenderer`).
///
/// GPU resources are keyed on the device they were created on: when [`Renderer::render`] sees a
/// different `device_key` it drops all cached GPU state and bumps the resync epoch.
pub struct Renderer {
    clear: wgpu::Color,
    device_key: Option<u64>,
    gpu: Option<Gpu>,
    resources: Resources,
    targets: Targets,
    frame: Option<FrameState>,
    items: Vec<RaviaThreeDrawItem>,
    opaque: Vec<SortEntry>,
    transparent: Vec<SortEntry>,
    draws: Vec<Draw>,
    uniforms: Vec<DrawUniform>,
    lights: LightSet,
    calls: u32,
    resync_epoch: u32,
    pending_errors: u32,
    tone_mapping_warned: bool,
}

impl Default for Renderer {
    fn default() -> Self {
        Self::new()
    }
}

impl Renderer {
    /// Creates a renderer clearing to opaque black (the F0 clear-only default used until the
    /// first [`Renderer::submit`]).
    #[must_use]
    pub fn new() -> Self {
        Self::with_budget_pool(BudgetPool::process())
    }

    /// Creates a renderer whose scene targets reserve from `pool` instead of the process-wide
    /// budget (tests and embedders with their own accounting).
    #[must_use]
    pub fn with_budget_pool(pool: &'static BudgetPool) -> Self {
        Self {
            clear: wgpu::Color::BLACK,
            device_key: None,
            gpu: None,
            resources: Resources::default(),
            targets: Targets::new(pool),
            frame: None,
            items: Vec::new(),
            opaque: Vec::new(),
            transparent: Vec::new(),
            draws: Vec::new(),
            uniforms: Vec::new(),
            lights: LightSet::default(),
            calls: 0,
            resync_epoch: 0,
            pending_errors: 0,
            tone_mapping_warned: false,
        }
    }

    /// Sets the linear RGBA clear color used while nothing was submitted (F0 clear-only path).
    pub const fn set_clear_color(&mut self, r: f64, g: f64, b: f64, a: f64) {
        self.clear = wgpu::Color { r, g, b, a };
    }

    /// Returns the clear-only color.
    #[must_use]
    pub const fn clear_color(&self) -> wgpu::Color {
        self.clear
    }

    /// Returns the key of the device whose GPU state is currently cached, if any frame rendered.
    #[must_use]
    pub const fn device_key(&self) -> Option<u64> {
        self.device_key
    }

    /// Returns the resync epoch (bumped whenever GPU state is dropped).
    #[must_use]
    pub const fn resync_epoch(&self) -> u32 {
        self.resync_epoch
    }

    /// Returns the capacities of the renderer-owned per-frame vectors.
    #[must_use]
    pub fn frame_capacities(&self) -> FrameCapacities {
        let pipelines = self.gpu.as_ref().and_then(|g| g.pipelines.as_ref());
        FrameCapacities {
            items: self.items.capacity(),
            opaque: self.opaque.capacity(),
            transparent: self.transparent.capacity(),
            draws: self.draws.capacity(),
            uniforms: self.uniforms.capacity(),
            lights: self.lights.capacity(),
            pipelines: pipelines.map_or(0, Pipelines::cached),
            uniform_ring: pipelines.map_or(0, Pipelines::draw_capacity),
        }
    }

    /// Drops every GPU object and the cached device, and bumps the resync epoch (device change,
    /// recovered poisoned lock). The next render re-caches the device; C# re-sends all uploads.
    pub fn reset_gpu_state(&mut self) {
        self.gpu = None;
        self.resources.drop_gpu();
        self.targets.drop_gpu();
        self.resync_epoch = self.resync_epoch.wrapping_add(1);
    }

    /// [`Renderer::reset_gpu_state`] plus forgetting the cached device key (device lost, FFI reset
    /// hook): the next render caches whatever device it gets without a second reset, so the resync
    /// epoch moves exactly once.
    pub fn forget_device(&mut self) {
        self.reset_gpu_state();
        self.device_key = None;
    }

    /// Applies one flush: material records, releases, uploads (only when a device is cached —
    /// otherwise `INFO_UPLOADS_DEFERRED` and nothing is consumed), then validates, culls and sorts
    /// the items into the draw list rendered by the next [`Renderer::render`]. No pointer from
    /// `input` is kept.
    ///
    /// # Errors
    /// None today beyond those of [`FrameInput`] construction; invalid records are skipped and
    /// counted in [`RaviaThreeInfo::errors`].
    #[allow(clippy::too_many_lines)] // one linear flush; helpers would only move state around
    pub fn submit(&mut self, input: &FrameInput<'_>) -> Result<RaviaThreeInfo, SubmitError> {
        let desc = input.desc;
        let mut info = RaviaThreeInfo::default();
        let mut errors = std::mem::take(&mut self.pending_errors);
        self.calls = self.calls.wrapping_add(1);

        for record in input.materials {
            errors += u32::from(!self.resources.apply_material(record));
        }
        for release in input.releases {
            errors += u32::from(!self.resources.apply_release(*release));
        }
        if let Some(gpu) = &self.gpu {
            for upload in input.uploads {
                let data = input.upload_bytes(upload);
                errors += u32::from(!self.resources.upload(&gpu.device, &gpu.queue, upload, data));
            }
        } else if !input.uploads.is_empty() {
            info.flags |= INFO_UPLOADS_DEFERRED;
        }

        let proj_view = scene::mul(&desc.projection, &desc.view);
        let frustum = Frustum::from_projection(&proj_view);
        let sort = desc.flags & FRAME_SORT_OBJECTS != 0;
        self.items.clear();
        self.opaque.clear();
        self.transparent.clear();
        for (seq, item) in input.items.iter().enumerate() {
            let finite = item.world.iter().chain(&item.sphere).all(|v| v.is_finite());
            if item.geometry >= MAX_SLOTS || item.material >= MAX_SLOTS || !finite {
                errors += 1;
                continue;
            }
            let Some(material) = self.resources.material(item.material) else {
                continue;
            };
            if !material.drawable() {
                continue;
            }
            if item.flags & ITEM_FRUSTUM_CULLED != 0 && !frustum.intersects_sphere(item.sphere) {
                info.culled += 1;
                continue;
            }
            let Some(geometry) = self.resources.geometry(item.geometry) else {
                continue;
            };
            if !geometry.drawable() {
                continue;
            }
            if geometry
                .draw_range(item.draw_start, item.draw_count, material.wireframe())
                .is_none()
            {
                errors += 1;
                continue;
            }
            let entry = SortEntry {
                group_order: item.group_order,
                render_order: item.render_order,
                z: if sort {
                    scene::clip_z(&proj_view, [item.sphere[0], item.sphere[1], item.sphere[2]])
                } else {
                    0.0
                },
                id: item.object_id,
                seq: seq as u32,
                item: self.items.len() as u32,
            };
            self.items.push(*item);
            if material.transparent() {
                self.transparent.push(entry);
            } else {
                self.opaque.push(entry);
            }
        }
        if sort {
            scene::painter_sort_stable(&mut self.opaque);
            scene::reverse_painter_sort_stable(&mut self.transparent);
        }
        self.record_draws(&desc.view, &mut info);

        errors += self.lights.build(
            input.lights,
            &desc.view,
            desc.fog_kind,
            desc.fog_color,
            desc.fog_params,
        );
        if (desc.tone_mapping == TONE_MAPPING_CUSTOM || desc.tone_mapping > TONE_MAPPING_NEUTRAL)
            && !self.tone_mapping_warned
        {
            // `CustomToneMapping` (and unknown values) render as `NoToneMapping`; counted once.
            self.tone_mapping_warned = true;
            errors += 1;
        }
        self.frame = Some(FrameState {
            camera: CameraUniform {
                view: desc.view,
                projection: desc.projection,
            },
            clear: desc.clear,
            flags: desc.flags,
            tone_mapping: desc.tone_mapping,
            exposure: desc.exposure,
            output_color_space: desc.output_color_space,
            pixel_ratio: desc.pixel_ratio,
            width: desc.width,
            height: desc.height,
        });

        info.calls = self.calls;
        info.errors = errors;
        self.fill_state(&mut info, requested_samples(desc.flags), desc.pixel_ratio);
        Ok(info)
    }

    /// Writes the resident counts, target state (effective samples/pixel ratio, reserved bytes,
    /// `degraded`/`over_budget`) and resync epoch into `info`. Before the first target allocation
    /// the requested samples and pixel ratio are reported.
    fn fill_state(&self, info: &mut RaviaThreeInfo, requested_samples: u32, requested_ratio: f32) {
        info.geometries = self.resources.geometry_count();
        info.materials = self.resources.material_count();
        info.sample_count = self
            .targets
            .current()
            .map_or(requested_samples, |t| t.samples);
        info.pixel_ratio = self.targets.effective_ratio().unwrap_or(requested_ratio);
        if self.targets.degraded {
            info.flags |= INFO_DEGRADED;
        }
        if self.targets.over_budget {
            info.flags |= INFO_OVER_BUDGET;
        }
        info.resync_epoch = self.resync_epoch;
        info.target_bytes = self.targets.current().map_or(0, |t| t.bytes);
    }

    /// State snapshot without a submit (`ravia_three_renderer_query_info`): resident counts,
    /// target state of the last render and the resync epoch; the per-call counters are zero.
    #[must_use]
    pub fn query_info(&self) -> RaviaThreeInfo {
        let mut info = RaviaThreeInfo {
            calls: self.calls,
            ..RaviaThreeInfo::default()
        };
        let (samples, ratio) = self
            .frame
            .map_or((1, 1.0), |f| (requested_samples(f.flags), f.pixel_ratio));
        self.fill_state(&mut info, samples, ratio);
        info
    }

    /// Sets this renderer's own scene-target cap in bytes (`None` = only the process budget).
    pub const fn set_max_target_bytes(&mut self, bytes: Option<u64>) {
        self.targets.set_cap(bytes);
    }

    /// The scene-target cache (tests: failure hook, failure counters).
    #[cfg(test)]
    pub(crate) const fn targets_mut(&mut self) -> &mut Targets {
        &mut self.targets
    }

    /// Number of scene-target allocations so far (bucketing tests).
    #[must_use]
    pub const fn target_allocations(&self) -> u64 {
        self.targets.allocations()
    }

    /// Turns the sorted lists into draws (opaque, then transparent; transparent `DoubleSide` =
    /// back pass then front pass) with their uniforms, and counts draws/triangles (r186 `Info`).
    fn record_draws(&mut self, view: &scene::Mat4, info: &mut RaviaThreeInfo) {
        self.draws.clear();
        self.uniforms.clear();
        let Self {
            opaque,
            transparent,
            items,
            resources,
            draws,
            uniforms,
            ..
        } = self;
        for entry in opaque.iter().chain(transparent.iter()) {
            let item = &items[entry.item as usize];
            let (Some(material), Some(geometry)) = (
                resources.material(item.material),
                resources.geometry(item.geometry),
            ) else {
                continue;
            };
            let model_view = scene::mul(view, &item.world);
            let normal_matrix = scene::normal_matrix(&model_view);
            let passes: &[u32] = if material.double_pass() {
                &[SIDE_BACK, SIDE_FRONT]
            } else {
                std::slice::from_ref(&material.side)
            };
            let wireframe = material.wireframe();
            let range = geometry.draw_range(item.draw_start, item.draw_count, wireframe);
            let count = range.map_or(0, |r| r.count);
            for &side in passes {
                uniforms.push(DrawUniform {
                    model_view,
                    normal_matrix,
                    color: material.color,
                    params: [
                        material.alpha_test,
                        side as f32,
                        if material.transparent() { 0.0 } else { 1.0 },
                        f32::from(u8::from(material.fog())),
                    ],
                    pad: material.params,
                });
                draws.push(Draw {
                    item: entry.item,
                    side,
                    wireframe,
                });
                info.draw_calls += 1;
                // r186 `Info.update`: a Mesh counts `count / 3` triangles over the drawn index
                // count, also when that count is the wireframe line-list index.
                info.triangles += count / 3;
            }
        }
    }

    /// Records one frame into `frame.encoder`.
    ///
    /// Before the first submit this is the F0 clear-only pass on the viewport targets. Afterwards
    /// it draws the last submitted scene into the HDR targets and runs the output pass into the
    /// single-sample viewport texture. Draws whose geometry/material/pipeline is unavailable are
    /// skipped.
    ///
    /// # Errors
    /// [`RendererError::InvalidTargets`] for inconsistent targets, [`RendererError::Unsupported`]
    /// when the device's uniform offset alignment exceeds 256 B, [`RendererError::RenderFailed`]
    /// when scene targets or the output pipeline cannot be created.
    pub fn render(&mut self, mut frame: RenderFrame<'_>) -> Result<(), RendererError> {
        let multisampled = match frame.targets.sample_count {
            1 => false,
            4 => true,
            _ => return Err(RendererError::InvalidTargets),
        };
        if multisampled != frame.targets.resolve_view.is_some() {
            return Err(RendererError::InvalidTargets);
        }
        if self.device_key != Some(frame.device_key) {
            if self.device_key.is_some() {
                self.reset_gpu_state();
            }
            self.gpu = None;
            self.device_key = Some(frame.device_key);
        }
        if self.gpu.is_none() {
            self.gpu = Some(Gpu {
                device: frame.device.clone(),
                queue: frame.queue.clone(),
                pipelines: None,
            });
        }
        let Some(state) = self.frame else {
            self.clear_only(frame.encoder, &frame.targets);
            return Ok(());
        };
        self.render_scene(&mut frame, &state)
    }

    fn clear_only(&self, encoder: &mut wgpu::CommandEncoder, targets: &RenderTargets<'_>) {
        let store = if targets.sample_count > 1 {
            wgpu::StoreOp::Discard
        } else {
            wgpu::StoreOp::Store
        };
        let _pass = encoder.begin_render_pass(&wgpu::RenderPassDescriptor {
            label: Some("ravia_three_clear_pass"),
            color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                view: targets.color_view,
                resolve_target: targets.resolve_view,
                ops: wgpu::Operations {
                    load: wgpu::LoadOp::Clear(self.clear),
                    store,
                },
            })],
            depth_stencil_attachment: targets.depth_view.map(|view| {
                wgpu::RenderPassDepthStencilAttachment {
                    view,
                    depth_ops: Some(wgpu::Operations {
                        load: wgpu::LoadOp::Clear(1.0),
                        store,
                    }),
                    stencil_ops: None,
                }
            }),
            timestamp_writes: None,
            occlusion_query_set: None,
        });
    }

    // One linear pass recording (attachments, opaque, transparent with the DoubleSide two-pass, per-draw
    // uniforms); splitting it would spread the borrowed pass state across helpers.
    #[allow(clippy::too_many_lines)]
    fn render_scene(
        &mut self,
        frame: &mut RenderFrame<'_>,
        state: &FrameState,
    ) -> Result<(), RendererError> {
        let Self {
            gpu,
            resources,
            targets,
            items,
            draws,
            uniforms,
            pending_errors,
            lights,
            ..
        } = self;
        let Some(gpu) = gpu.as_mut() else {
            return Err(RendererError::RenderFailed);
        };
        if gpu.pipelines.is_none() {
            gpu.pipelines =
                Some(Pipelines::new(&gpu.device, &gpu.queue).ok_or(RendererError::Unsupported)?);
        }
        let Some(pipelines) = gpu.pipelines.as_mut() else {
            return Err(RendererError::Unsupported);
        };
        let device = &gpu.device;
        let queue = &gpu.queue;

        let request = TargetRequest {
            width: state.width,
            height: state.height,
            pixel_ratio: state.pixel_ratio,
            samples: requested_samples(state.flags),
            host_width: frame.width_px,
            host_height: frame.height_px,
        };
        let Some(EnsuredTargets {
            targets: scene_targets,
            used_width: used_w,
            used_height: used_h,
        }) = targets.ensure(device, &request)
        else {
            return Err(RendererError::RenderFailed);
        };

        for draw in draws.iter().filter(|d| d.wireframe) {
            let geometry = items[draw.item as usize].geometry;
            *pending_errors += resources.ensure_wire(device, queue, geometry);
        }
        let usable_slots = pipelines.write_uniforms(
            device,
            queue,
            (&state.camera, &lights.uniform, &lights.lights),
            uniforms,
        );
        if (uniforms.len() as u64) > usable_slots {
            // The per-draw ring is clamped to `max_buffer_size`: draws past it are skipped.
            *pending_errors += 1;
        }

        let auto_clear = state.flags & FRAME_AUTO_CLEAR != 0;
        let (load, depth_load, store) = if auto_clear {
            let c = state.clear;
            (
                wgpu::LoadOp::Clear(wgpu::Color {
                    r: f64::from(c[0]),
                    g: f64::from(c[1]),
                    b: f64::from(c[2]),
                    a: f64::from(c[3]),
                }),
                wgpu::LoadOp::Clear(1.0),
                wgpu::StoreOp::Discard,
            )
        } else {
            (wgpu::LoadOp::Load, wgpu::LoadOp::Load, wgpu::StoreOp::Store)
        };
        let (color_view, resolve_target, color_store) = scene_targets.msaa_view.as_ref().map_or(
            (&scene_targets.resolve_view, None, wgpu::StoreOp::Store),
            |msaa| (msaa, Some(&scene_targets.resolve_view), store),
        );
        let target_samples = scene_targets.samples;
        {
            let mut pass = frame
                .encoder
                .begin_render_pass(&wgpu::RenderPassDescriptor {
                    label: Some("ravia_three_scene_pass"),
                    color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                        view: color_view,
                        resolve_target,
                        ops: wgpu::Operations {
                            load,
                            store: color_store,
                        },
                    })],
                    depth_stencil_attachment: Some(wgpu::RenderPassDepthStencilAttachment {
                        view: &scene_targets.depth_view,
                        depth_ops: Some(wgpu::Operations {
                            load: depth_load,
                            store,
                        }),
                        stencil_ops: None,
                    }),
                    timestamp_writes: None,
                    occlusion_query_set: None,
                });
            pass.set_viewport(0.0, 0.0, used_w as f32, used_h as f32, 0.0, 1.0);
            pass.set_scissor_rect(0, 0, used_w, used_h);
            pass.set_bind_group(0, &pipelines.frame.group, &[]);
            for (slot, draw) in draws.iter().enumerate() {
                if slot as u64 >= usable_slots {
                    break;
                }
                let item = &items[draw.item as usize];
                let (Some(material), Some(geometry)) = (
                    resources.material(item.material),
                    resources.geometry(item.geometry),
                ) else {
                    continue;
                };
                let Some(position) = geometry.position.as_ref() else {
                    continue;
                };
                let Some(range) =
                    geometry.draw_range(item.draw_start, item.draw_count, draw.wireframe)
                else {
                    continue;
                };
                let key = pipeline_key(material, geometry, item, draw, target_samples);
                match pipelines.get(device, &key) {
                    (Some(pipeline), _) => pass.set_pipeline(pipeline),
                    (None, created) => {
                        *pending_errors += u32::from(created);
                        continue;
                    }
                }
                pass.set_bind_group(
                    1,
                    &pipelines.draw_group,
                    &[(slot as u64 * UNIFORM_SLOT) as u32],
                );
                pass.set_vertex_buffer(0, position.buffer.slice(..));
                let mut slot_index = 1;
                if key.layout.normal() {
                    if let Some(attr) = geometry.normal.as_ref() {
                        pass.set_vertex_buffer(slot_index, attr.buffer.slice(..));
                    }
                    slot_index += 1;
                }
                if key.layout.color() != 0 {
                    if let Some(attr) = geometry.color.as_ref() {
                        pass.set_vertex_buffer(slot_index, attr.buffer.slice(..));
                    }
                }
                let span = range.first..range.first + range.count;
                if draw.wireframe {
                    let Some(wire) = geometry.wire.as_ref() else {
                        continue;
                    };
                    pass.set_index_buffer(wire.buffer.slice(..), wire.format);
                    pass.draw_indexed(span, 0, 0..1);
                } else if let Some(index) = geometry.index.as_ref() {
                    pass.set_index_buffer(index.buffer.slice(..), index.format);
                    pass.draw_indexed(span, 0, 0..1);
                } else {
                    pass.draw(span, 0..1);
                }
            }
        }

        let exact = used_w == frame.width_px && used_h == frame.height_px;
        let uniform = OutputUniform {
            scale_size: [
                used_w as f32 / scene_targets.width as f32,
                used_h as f32 / scene_targets.height as f32,
                frame.width_px.max(1) as f32,
                frame.height_px.max(1) as f32,
            ],
            mode: [
                u32::from(exact),
                if state.tone_mapping == TONE_MAPPING_CUSTOM {
                    0
                } else {
                    state.tone_mapping
                },
                u32::from(state.output_color_space == COLOR_SPACE_SRGB),
                u32::from(state.flags & FRAME_ALPHA == 0),
            ],
            params: [state.exposure, 0.0, 0.0, 0.0],
        };
        let output_view = frame
            .targets
            .resolve_view
            .unwrap_or(frame.targets.color_view);
        let Some((pipeline, group)) = pipelines.output(
            device,
            queue,
            frame.targets.color_format,
            &scene_targets.resolve_view,
            scene_targets.generation,
            &uniform,
        ) else {
            return Err(RendererError::RenderFailed);
        };
        let mut pass = frame
            .encoder
            .begin_render_pass(&wgpu::RenderPassDescriptor {
                label: Some("ravia_three_output_pass"),
                color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                    view: output_view,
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
        pass.set_pipeline(pipeline);
        pass.set_bind_group(0, group, &[]);
        pass.draw(0..3, 0..1);
        Ok(())
    }
}

/// Used scene size in physical pixels: `floor(logical × pixel_ratio)` (r186
/// `getDrawingBufferSize`, C# `GetDrawingBufferSize`), snapped to the host output size when within
/// one pixel of it (the host rounds its edges, so the exact `textureLoad` output path is taken),
/// or the output size when no logical size was set.
pub fn used_size(
    width: f32,
    height: f32,
    pixel_ratio: f32,
    width_px: u32,
    height_px: u32,
) -> (u32, u32) {
    let ratio = if pixel_ratio > 0.0 { pixel_ratio } else { 1.0 };
    if width > 0.0 && height > 0.0 {
        let snap = |logical: f32, host: u32| {
            let floored = (logical * ratio).floor().max(1.0) as u32;
            if floored.abs_diff(host) <= 1 {
                host.max(1)
            } else {
                floored
            }
        };
        (snap(width, width_px), snap(height, height_px))
    } else {
        (width_px.max(1), height_px.max(1))
    }
}

/// Requested scene sample count of a frame (`FRAME_MULTISAMPLE` → 4×).
const fn requested_samples(flags: u32) -> u32 {
    if flags & FRAME_MULTISAMPLE != 0 {
        4
    } else {
        1
    }
}

/// Builds the pipeline key of one draw (plan B6).
const fn pipeline_key(
    material: &Material,
    geometry: &Geometry,
    item: &RaviaThreeDrawItem,
    draw: &Draw,
    samples: u32,
) -> PipelineKey {
    let color = match geometry.color.as_ref() {
        Some(c) if material.vertex_colors() && c.item_size == 4 => VertexLayout::COLOR4,
        Some(_) if material.vertex_colors() => VertexLayout::COLOR3,
        _ => 0,
    };
    let normal = if geometry.normal.is_some() {
        VertexLayout::NORMAL
    } else {
        0
    };
    let layout = match material.kind {
        MATERIAL_BASIC => VertexLayout(color),
        MATERIAL_DEPTH => VertexLayout::POSITION,
        // MeshNormalMaterial ignores vertex colours; flat shading derives its normals.
        MATERIAL_NORMAL if material.flat_shading() => VertexLayout::POSITION,
        MATERIAL_NORMAL => VertexLayout(normal),
        // Lit kinds keep the normal attribute under flat shading: r186 getGeometryRoughness
        // still tests for it, and the matcap/lit stages read it when not flat.
        _ => VertexLayout(normal | color),
    };
    PipelineKey {
        kind: material.kind,
        side: draw.side,
        negative_determinant: item.flags & ITEM_NEGATIVE_DETERMINANT != 0,
        blend: material.transparent(),
        depth_test: material.depth_test(),
        depth_write: material.depth_write(),
        wireframe: draw.wireframe,
        flat: material.kind != MATERIAL_BASIC
            && material.kind != MATERIAL_DEPTH
            && material.flat_shading(),
        layout,
        samples,
    }
}
