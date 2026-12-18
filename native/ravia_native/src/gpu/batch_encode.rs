//! Extracted painter's-order batch encoding (`SharedRenderer::encode_batch_range`) supporting
//! `PrimitiveInstance` (`80 B`), `FxInstance` (`112 B`), and vertexless `<LightScene>` draws
//! inside a single `wgpu::RenderPass` without clobbering vertex buffer slot 0 or dropping
//! FX/Light-only frames.

use super::{BatchKind, SharedRenderer};

const VBUF_NONE: u8 = 0;
const VBUF_PRIMITIVE: u8 = 1;
const VBUF_FX: u8 = 2;

const PIPE_PRIMARY: u8 = 0;
const PIPE_VIDEO: u8 = 1;
const PIPE_HOLE_PUNCH: u8 = 2;
const PIPE_FX_CORE: u8 = 3;
const PIPE_FX_PROCEDURAL: u8 = 4;
const PIPE_LIGHT_FLOOR: u8 = 5;
const PIPE_LIGHT_SPECULAR: u8 = 6;

impl SharedRenderer {
    /// Encodes `self.batches[batch_start..batch_end]` into an active `wgpu::RenderPass`.
    ///
    /// Gates strictly on `self.batches.is_empty()` (never `self.instances.is_empty()`) so
    /// FX-only or `<LightScene>`-only frames render cleanly, and tracks `active_vertex_buf`
    /// alongside `active_pipeline` so `80 B` `PrimitiveInstance` and `112 B` `FxInstance`
    /// batches never alias slot 0.
    #[allow(clippy::too_many_lines)]
    pub(super) fn encode_batch_range<'a>(
        &'a self,
        pass: &mut wgpu::RenderPass<'a>,
        batch_start: usize,
        batch_end: usize,
    ) {
        if self.batches.is_empty() || batch_start >= batch_end || batch_end > self.batches.len() {
            return;
        }
        let mut active_pipeline: u8 = u8::MAX;
        let mut active_vbuf: u8 = VBUF_NONE;
        pass.set_bind_group(0, self.glyph_atlases.active_bind_group(), &[]);

        for batch in &self.batches[batch_start..batch_end] {
            match batch.kind {
                BatchKind::Primary => {
                    if active_pipeline != PIPE_PRIMARY {
                        pass.set_pipeline(&self.pipeline);
                        active_pipeline = PIPE_PRIMARY;
                    }
                    if active_vbuf != VBUF_PRIMITIVE {
                        pass.set_vertex_buffer(0, self.instance_buffer.slice(..));
                        active_vbuf = VBUF_PRIMITIVE;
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
                    if active_vbuf != VBUF_PRIMITIVE {
                        pass.set_vertex_buffer(0, self.instance_buffer.slice(..));
                        active_vbuf = VBUF_PRIMITIVE;
                    }
                    pass.set_bind_group(1, self.image_cache.dummy_standalone_bind_group(), &[]);
                    pass.draw(0..6, batch.start..batch.start + batch.count);
                }
                BatchKind::StandaloneImage(handle) => {
                    if active_pipeline != PIPE_PRIMARY {
                        pass.set_pipeline(&self.pipeline);
                        active_pipeline = PIPE_PRIMARY;
                    }
                    if active_vbuf != VBUF_PRIMITIVE {
                        pass.set_vertex_buffer(0, self.instance_buffer.slice(..));
                        active_vbuf = VBUF_PRIMITIVE;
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
                    if active_vbuf != VBUF_PRIMITIVE {
                        pass.set_vertex_buffer(0, self.instance_buffer.slice(..));
                        active_vbuf = VBUF_PRIMITIVE;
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
                    if active_vbuf != VBUF_PRIMITIVE {
                        pass.set_vertex_buffer(0, self.instance_buffer.slice(..));
                        active_vbuf = VBUF_PRIMITIVE;
                    }
                    let group1 = self
                        .vector_cache
                        .bind_group(key)
                        .unwrap_or_else(|| self.image_cache.dummy_standalone_bind_group());
                    pass.set_bind_group(1, group1, &[]);
                    pass.draw(0..6, batch.start..batch.start + batch.count);
                }
                BatchKind::Viewport(handle) => {
                    if active_pipeline != PIPE_PRIMARY {
                        pass.set_pipeline(&self.pipeline);
                        active_pipeline = PIPE_PRIMARY;
                    }
                    if active_vbuf != VBUF_PRIMITIVE {
                        pass.set_vertex_buffer(0, self.instance_buffer.slice(..));
                        active_vbuf = VBUF_PRIMITIVE;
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
                        if active_pipeline != PIPE_VIDEO {
                            pass.set_pipeline(&self.video_pipeline);
                            active_pipeline = PIPE_VIDEO;
                        }
                        if active_vbuf != VBUF_PRIMITIVE {
                            pass.set_vertex_buffer(0, self.instance_buffer.slice(..));
                            active_vbuf = VBUF_PRIMITIVE;
                        }
                        pass.set_bind_group(1, group1, &[]);
                        pass.draw(0..6, batch.start..batch.start + batch.count);
                    }
                }
                BatchKind::NativeHolePunch => {
                    if active_pipeline != PIPE_HOLE_PUNCH {
                        pass.set_pipeline(&self.hole_punch_pipeline);
                        active_pipeline = PIPE_HOLE_PUNCH;
                    }
                    if active_vbuf != VBUF_PRIMITIVE {
                        pass.set_vertex_buffer(0, self.instance_buffer.slice(..));
                        active_vbuf = VBUF_PRIMITIVE;
                    }
                    pass.draw(0..6, batch.start..batch.start + batch.count);
                }
                BatchKind::FxCore => {
                    if let Some(fx_set) = self.m13.fx_pipelines.as_ref() {
                        if let Some(pipe) = fx_set.core_pipeline() {
                            if active_pipeline != PIPE_FX_CORE {
                                pass.set_pipeline(pipe);
                                active_pipeline = PIPE_FX_CORE;
                            }
                            if active_vbuf != VBUF_FX {
                                pass.set_vertex_buffer(0, fx_set.instance_buffer().slice(..));
                                active_vbuf = VBUF_FX;
                            }
                            pass.draw(0..6, batch.start..batch.start + batch.count);
                        }
                    }
                }
                BatchKind::FxProcedural => {
                    if let Some(fx_set) = self.m13.fx_pipelines.as_ref() {
                        if let Some(pipe) = fx_set.procedural_pipeline() {
                            if active_pipeline != PIPE_FX_PROCEDURAL {
                                pass.set_pipeline(pipe);
                                active_pipeline = PIPE_FX_PROCEDURAL;
                            }
                            if active_vbuf != VBUF_FX {
                                pass.set_vertex_buffer(0, fx_set.instance_buffer().slice(..));
                                active_vbuf = VBUF_FX;
                            }
                            pass.draw(0..6, batch.start..batch.start + batch.count);
                        }
                    }
                }
                BatchKind::LightSceneFloor(scene_slot) => {
                    if let Some(light_set) = self.m13.light_pipelines.as_ref() {
                        if active_pipeline != PIPE_LIGHT_FLOOR {
                            pass.set_pipeline(light_set.floor_pipeline());
                            active_pipeline = PIPE_LIGHT_FLOOR;
                        }
                        let off = light_set.dynamic_offset(scene_slot);
                        pass.set_bind_group(1, light_set.bind_group(), &[off]);
                        pass.draw(0..6, 0..1);
                    }
                }
                BatchKind::LightSceneSpecular(scene_slot) => {
                    if let Some(light_set) = self.m13.light_pipelines.as_ref() {
                        if active_pipeline != PIPE_LIGHT_SPECULAR {
                            pass.set_pipeline(light_set.specular_pipeline());
                            active_pipeline = PIPE_LIGHT_SPECULAR;
                        }
                        let off = light_set.dynamic_offset(scene_slot);
                        pass.set_bind_group(1, light_set.bind_group(), &[off]);
                        pass.draw(0..6, 0..1);
                    }
                }
            }
        }
    }
}
