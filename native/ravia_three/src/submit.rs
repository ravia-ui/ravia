// Ported from three.js r186 (src/renderers/common/Renderer.js `_projectObject` order,
// src/renderers/common/Info.js counters), MIT License, Copyright © 2010-2026 three.js authors.
// See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

//! [`Renderer::submit`]: applies one flush in the ABI v3 order — materials → material maps →
//! releases → textures → geometry uploads (plan F2b §6.1) — then validates, culls and sorts the
//! items into the draw list of the next render.

use crate::abi::{
    FrameInput, RaviaThreeInfo, SubmitError, FRAME_SORT_OBJECTS, INFO_UPLOADS_DEFERRED,
    ITEM_FRUSTUM_CULLED, RELEASE_MATERIAL, RELEASE_TEXTURE, TONE_MAPPING_CUSTOM,
    TONE_MAPPING_NEUTRAL,
};
use crate::pipelines::CameraUniform;
use crate::renderer::{requested_samples, FrameState, Renderer};
use crate::resources::MAX_SLOTS;
use crate::scene::{self, Frustum, SortEntry};

impl Renderer {
    /// Applies one flush: material records, material-maps records, releases (geometry, material
    /// and texture), then textures and geometry uploads — consumed only when a device is cached;
    /// otherwise `INFO_UPLOADS_DEFERRED` is set and neither is consumed — then validates, culls and
    /// sorts the items into the draw list rendered by the next [`Renderer::render`]. Mipmaps of
    /// the uploaded textures are generated in one native command submission. No pointer from
    /// `input` is kept.
    ///
    /// # Errors
    /// None today beyond those of [`FrameInput`] construction; invalid records are skipped and
    /// counted in [`RaviaThreeInfo::errors`] (rejected texture records also in
    /// [`RaviaThreeInfo::textures_rejected`]); maps a material does not bind (D12) are counted once
    /// per submit per drawn material.
    #[allow(clippy::too_many_lines)] // one linear flush; helpers would only move state around
    pub fn submit(&mut self, input: &FrameInput<'_>) -> Result<RaviaThreeInfo, SubmitError> {
        input.validate_environment()?;
        if input
            .environment
            .iter()
            .any(|r| r.kind == 6 && !self.valid_stage(r))
        {
            return Err(SubmitError::InvalidArgument);
        }
        if input.environment.iter().any(|r| r.kind == 5) {
            input.validate_dependencies(Some(&self.maps))?;
        }
        let desc = input.desc;
        let main = input.environment.iter().find(|r| r.kind == 5);
        let lights = &input.lights[..main.map_or(input.lights.len(), |r| r.c as usize)];
        let items = &input.items[..main.map_or(input.items.len(), |r| r.a as usize)];
        if input.shadows.len() > lights.len() || input.shadows.len() > 1 << 24 {
            return Err(SubmitError::InvalidArgument);
        }
        self.environment.failed_inputs.clear();
        self.environment.pending_inputs.clear();
        let mut info = RaviaThreeInfo::default();
        let mut errors = std::mem::take(&mut self.pending_errors);
        self.calls = self.calls.wrapping_add(1);

        for record in input.materials {
            errors += u32::from(!self.resources.apply_material(record));
        }
        for record in input.material_maps {
            errors += self.maps.apply(record);
        }
        for release in input.releases {
            let ok = match release.kind {
                RELEASE_TEXTURE => {
                    self.environment.background.invalidate();
                    self.shadows.forget_environments();
                    self.shadows.filters.forget(release.slot);
                    let applied = self.textures.release(release.slot);
                    if applied.gpu_changed {
                        self.maps.forget_texture(release.slot);
                    }
                    applied.ok
                }
                kind => {
                    let ok = self.resources.apply_release(*release);
                    if ok && kind == RELEASE_MATERIAL {
                        self.maps.release_material(release.slot);
                    }
                    ok
                }
            };
            errors += u32::from(!ok);
        }
        if let Some(gpu) = &self.gpu {
            for (index, texture) in input.textures.iter().enumerate() {
                if input
                    .environment
                    .iter()
                    .any(|r| r.kind == 3 && (r.a as usize..r.cube_end()).contains(&index))
                {
                    continue;
                }
                self.environment.background.invalidate();
                self.shadows.forget_environments();
                self.shadows.filters.forget(texture.slot);
                let data = input.texture_bytes(texture);
                let applied = self.textures.apply(&gpu.device, &gpu.queue, texture, data);
                if applied.gpu_changed {
                    self.maps.forget_texture(texture.slot);
                }
                if !applied.ok {
                    self.environment.failed_inputs.push(texture.slot);
                    info.textures_rejected += 1;
                    errors += 1;
                }
            }

            for upload in input.uploads {
                let data = input.upload_bytes(upload);
                errors += u32::from(!self.resources.upload(&gpu.device, &gpu.queue, upload, data));
            }
            for row in input.environment {
                let previous = self.textures.get_any(row.slot).map(|t| (t.id, t.sampler));
                let success = match row.kind {
                    3 => self.gpu.as_ref().is_some_and(|g| {
                        self.textures.upload_cube(&g.device, &g.queue, input, row)
                    }),
                    6 => input
                        .dynamic_descriptor(row)
                        .is_some_and(|rec| self.publish_dynamic(row.slot, row.c, row.d, rec)),
                    _ => continue,
                };
                if success {
                    if previous != self.textures.get_any(row.slot).map(|t| (t.id, t.sampler)) {
                        self.shadows.filters.forget(row.slot);
                        self.shadows.forget_environments();
                        self.environment.background.invalidate();
                        self.maps.forget_texture(row.slot);
                    }
                } else {
                    self.environment.failed_inputs.push(row.slot);
                    errors += 1;
                }
                input.write_result(row, if success { 1 } else { 2 });
            }
            if let Some(gpu) = &self.gpu {
                self.textures.finish(&gpu.device, &gpu.queue);
            }
            for row in input.environment.iter().filter(|r| r.kind == 4) {
                // Do not publish a new filter generation based on stale or incomplete inputs.
                let failed = |id| self.environment.failed_inputs.contains(&id);
                let missing = |id| {
                    self.textures.get_any(id).is_none()
                        || self.environment.pending_inputs.contains(&id)
                };
                let (rejected, waiting) = if row.flags == 3 {
                    (
                        self.capture_inputs_match(input, row.c, failed),
                        self.capture_inputs_match(input, row.c, missing),
                    )
                } else {
                    (failed(row.source), missing(row.source))
                };
                if waiting && !rejected {
                    input.write_result(row, 0);
                    self.environment.pending_inputs.push(row.slot);
                    continue;
                }
                let success = !rejected && self.bake(input, row);
                if !success {
                    self.environment.failed_inputs.push(row.slot);
                }
                input.write_result(row, if success { 1 } else { 2 });
                errors += u32::from(!success);
            }
        } else if !input.uploads.is_empty()
            || !input.textures.is_empty()
            || input
                .environment
                .iter()
                .any(|r| matches!(r.kind, 3 | 4 | 6))
        {
            for row in input
                .environment
                .iter()
                .filter(|r| matches!(r.kind, 3 | 4 | 6))
            {
                input.write_result(row, 0);
            }
            info.flags |= INFO_UPLOADS_DEFERRED;
        }

        self.environment.load(input.environment, 0);
        errors += self.lights.collect(
            lights,
            &desc.view,
            desc.fog_kind,
            desc.fog_color,
            desc.fog_params,
            (input.shadows, desc.shadow_mode),
        );
        self.casters.clear();
        let caster_bits = if desc.shadow_mode == 3 { 12 } else { 4 };
        let depth = self.lights.projections.iter().any(|p| p.depth);
        let proj_view = scene::mul(&desc.projection, &desc.view);
        let frustum = Frustum::from_projection(&proj_view);
        let sort = desc.flags & FRAME_SORT_OBJECTS != 0;
        self.items.clear();
        self.opaque.clear();
        self.transparent.clear();
        for (seq, item) in items.iter().enumerate() {
            let finite = item.world.iter().chain(&item.sphere).all(|v| v.is_finite());
            if item.flags & !15 != 0
                || item.geometry >= MAX_SLOTS
                || item.material >= MAX_SLOTS
                || !finite
            {
                errors += 1;
                continue;
            }
            let Some(material) = self.resources.material(item.material) else {
                continue;
            };
            if !material.drawable() {
                continue;
            }
            if depth && item.flags & caster_bits != 0 {
                if let Some(geo) = self
                    .resources
                    .geometry(item.geometry)
                    .filter(|g| g.drawable())
                {
                    if geo
                        .draw_range(item.draw_start, item.draw_count, false)
                        .is_some()
                    {
                        self.casters.push(*item);
                        errors += self
                            .maps
                            .count_drops(item.material, material.kind, self.calls);
                    } else {
                        errors += 1;
                        continue;
                    }
                }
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
            // Maps the material cannot bind (D12 budget, kind) count once per submit.
            errors += self
                .maps
                .count_drops(item.material, material.kind, self.calls);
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
            triangles: info.triangles,
        });

        info.calls = self.calls;
        info.errors = errors;
        self.fill_state(&mut info, requested_samples(desc.flags), desc.pixel_ratio);
        Ok(info)
    }

    /// Drops every GPU texture, texture-bearing bind group and sampler of this renderer and
    /// returns their bytes (`ravia_three_renderer_purge_textures`, plan F2b D9/D10). C# marks its
    /// textures non-resident and re-uploads them lazily.
    pub fn purge_textures(&mut self) {
        self.dynamic.clear();
        self.environment.background = crate::background::Sky::default();
        self.shadows.discard();
        self.textures.purge();
        self.maps.purge();
    }
}
