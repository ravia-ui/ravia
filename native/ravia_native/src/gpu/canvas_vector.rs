//! `tiny-skia` Bezier path + gradient + dashed stroke rasterizer and frame-pinned `16 MiB`
//! FNV-1a LRU GPU texture cache (`VectorCanvasCache`) for `CANVAS_OP_PATH`.
//!
//! Allocates `0 B` of GPU memory until a vector path is actually drawn. Entries used during the
//! active frame (`last_used_frame == current_frame_id`) are never overwritten or evicted mid-frame,
//! preventing multi-Lottie or glyph-atlas-growth re-emit clobbers.

use std::collections::BTreeMap;

use crate::abi::{ColorToken, ThemePalette, THEME_ALPHA_SCALE_FLAG, THEME_SLOT_COUNT};
use crate::abi_m5a2::{GradientSpec, GRADIENT_KIND_LINEAR, GRADIENT_KIND_RADIAL};
use crate::abi_m5b1::{
    CanvasCommand, CanvasPoint, CANVAS_FLAG_FILL_ACTIVE, CANVAS_FLAG_HAS_DASH,
    CANVAS_FLAG_STROKE_ACTIVE, CANVAS_PATH_VERB_CLOSE, CANVAS_PATH_VERB_CUBIC_TO,
    CANVAS_PATH_VERB_LINE_TO, CANVAS_PATH_VERB_MOVE_TO, CANVAS_PATH_VERB_QUAD_TO,
};

use super::transform::Transform2D;

/// Maximum resident GPU byte budget for [`VectorCanvasCache`] (`16 MiB`).
pub const MAX_VECTOR_CACHE_BYTES: u64 = 16 * 1024 * 1024;

/// Maximum single rasterized vector texture dimension in physical pixels.
const MAX_VECTOR_TEXTURE_DIM: u32 = 2048;

/// Resolved GPU quad + texture key for a rasterized [`CanvasCommand`] path.
#[derive(Copy, Clone, Debug)]
pub(super) struct RasterizedVectorLayer {
    pub cache_key: u64,
    pub rect_px: [f32; 4],
}

struct VectorCacheEntry {
    _texture: wgpu::Texture,
    bind_group: wgpu::BindGroup,
    byte_size: u64,
    last_used_frame: u64,
    use_order: u64,
}

/// Frame-pinned `16 MiB` FNV-1a LRU cache of premultiplied `Rgba8Unorm` `tiny-skia` vector layers.
pub(super) struct VectorCanvasCache {
    entries: BTreeMap<u64, VectorCacheEntry>,
    resident_bytes: u64,
    use_counter: u64,
    current_frame_id: u64,
    has_theme_dependent_layer: bool,
    scratch_rgba: Vec<u8>,
    #[cfg(feature = "three")]
    strict: bool,
    #[cfg(feature = "three")]
    overflow: bool,
}

impl VectorCanvasCache {
    #[must_use]
    pub const fn new() -> Self {
        Self {
            entries: BTreeMap::new(),
            resident_bytes: 0,
            use_counter: 0,
            current_frame_id: 0,
            has_theme_dependent_layer: false,
            scratch_rgba: Vec::new(),
            #[cfg(feature = "three")]
            strict: false,
            #[cfg(feature = "three")]
            overflow: false,
        }
    }

    /// Marks the beginning of a frame (preserves frame-pinned entries across glyph-atlas re-emits)
    /// and trims any unpinned excess left over from single-frame spikes above `16 MiB`.
    pub fn begin_frame(&mut self, frame_id: u64) {
        #[cfg(feature = "three")]
        {
            self.overflow = false;
        }
        self.current_frame_id = frame_id;
        self.has_theme_dependent_layer = false;
        if self.resident_bytes > MAX_VECTOR_CACHE_BYTES {
            let _ = self.evict_until(MAX_VECTOR_CACHE_BYTES, frame_id);
        }
    }

    /// True if any rasterized `CANVAS_OP_PATH` in the most recent frame resolved a `ThemePalette` slot.
    #[must_use]
    pub const fn has_theme_dependent_layer(&self) -> bool {
        self.has_theme_dependent_layer
    }

    /// Total GPU texture bytes currently held by rasterized vector layers (`0 B` when unused).
    #[must_use]
    pub const fn resident_bytes(&self) -> u64 {
        self.resident_bytes
    }

    /// Looks up a cached vector layer's standalone texture bind group by its FNV-1a key.
    #[must_use]
    pub fn bind_group(&self, key: u64) -> Option<&wgpu::BindGroup> {
        self.entries.get(&key).map(|e| &e.bind_group)
    }

    /// Releases cached GPU vector textures; when `aggressive == true` drops all entries and shrinks
    /// the reusable CPU `Pixmap` scratch buffer back to `0 B`.
    pub fn trim(&mut self, aggressive: bool) -> bool {
        if aggressive {
            let had_any = !self.entries.is_empty();
            self.entries.clear();
            self.resident_bytes = 0;
            self.scratch_rgba = Vec::new();
            return had_any;
        }
        let target = MAX_VECTOR_CACHE_BYTES / 2;
        self.evict_until(target, self.current_frame_id)
    }

    /// Purges all entries (called on context detach).
    pub fn clear(&mut self) {
        self.entries.clear();
        self.resident_bytes = 0;
        self.has_theme_dependent_layer = false;
    }

    /// Rasterizes (or fetches from the frame-pinned LRU cache) a `CANVAS_OP_PATH` command.
    #[allow(clippy::too_many_arguments, clippy::too_many_lines)]
    pub fn get_or_rasterize(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        standalone_layout: &wgpu::BindGroupLayout,
        cmd: &CanvasCommand,
        points: &[CanvasPoint],
        gradients: &[GradientSpec],
        theme: &ThemePalette,
        origin_x: f32,
        origin_y: f32,
        dpi: f32,
        clip_rect_px: [f32; 4],
        transform: Transform2D,
    ) -> Option<RasterizedVectorLayer> {
        let start = cmd.u0 as usize;
        let count = cmd.u1 as usize;
        let verb_slice = points.get(start..start.checked_add(count)?)?;
        if verb_slice.is_empty() {
            return None;
        }

        let fill_active = (cmd.flags & CANVAS_FLAG_FILL_ACTIVE) != 0;
        let stroke_active = (cmd.flags & CANVAS_FLAG_STROKE_ACTIVE) != 0 && cmd.params[0] > 0.0;
        if !fill_active && !stroke_active {
            return None;
        }

        let fill_grad = resolve_gradient(gradients, cmd.fill_gradient_index());
        let stroke_grad = resolve_gradient(gradients, cmd.path_stroke_gradient_index());
        if (fill_active && token_uses_theme(cmd.color))
            || (stroke_active && token_uses_theme(cmd.stroke_color))
            || fill_grad.is_some_and(gradient_uses_theme)
            || stroke_grad.is_some_and(gradient_uses_theme)
        {
            self.has_theme_dependent_layer = true;
        }

        let path = build_tiny_skia_path(verb_slice)?;
        let bounds = path.bounds();

        // Logical canvas coordinates -> transformed screen physical coordinates.
        let logical_to_screen = transform.concat(Transform2D {
            a: dpi,
            b: 0.0,
            c: 0.0,
            d: dpi,
            tx: origin_x,
            ty: origin_y,
        });
        if logical_to_screen.is_collapsed() {
            return None;
        }

        let stroke_w = cmd.params[0].max(0.0);
        let miter = if cmd.params[1] > 0.0 {
            cmd.params[1]
        } else {
            4.0
        };
        let pad_logical = if stroke_active {
            (stroke_w * miter.clamp(1.0, 4.0)).mul_add(0.5, 2.0 / dpi.max(0.25))
        } else {
            2.0 / dpi.max(0.25)
        };

        let lx0 = bounds.left() - pad_logical;
        let ly0 = bounds.top() - pad_logical;
        let lx1 = bounds.right() + pad_logical;
        let ly1 = bounds.bottom() + pad_logical;

        let p0 = logical_to_screen.transform_point(lx0, ly0);
        let p1 = logical_to_screen.transform_point(lx1, ly0);
        let p2 = logical_to_screen.transform_point(lx0, ly1);
        let p3 = logical_to_screen.transform_point(lx1, ly1);

        let aabb_min_x = p0[0].min(p1[0]).min(p2[0]).min(p3[0]);
        let aabb_min_y = p0[1].min(p1[1]).min(p2[1]).min(p3[1]);
        let aabb_max_x = p0[0].max(p1[0]).max(p2[0]).max(p3[0]);
        let aabb_max_y = p0[1].max(p1[1]).max(p2[1]).max(p3[1]);

        let vis_min_x = aabb_min_x.max(clip_rect_px[0] - 1.0);
        let vis_min_y = aabb_min_y.max(clip_rect_px[1] - 1.0);
        let vis_max_x = aabb_max_x.min(clip_rect_px[2] + 1.0);
        let vis_max_y = aabb_max_y.min(clip_rect_px[3] + 1.0);
        if vis_max_x <= vis_min_x || vis_max_y <= vis_min_y {
            return None;
        }

        let dst_x = vis_min_x.floor();
        let dst_y = vis_min_y.floor();
        let raw_w = (vis_max_x.ceil() - dst_x).max(1.0);
        let raw_h = (vis_max_y.ceil() - dst_y).max(1.0);
        let w_px = (raw_w as u32).clamp(1, MAX_VECTOR_TEXTURE_DIM);
        let h_px = (raw_h as u32).clamp(1, MAX_VECTOR_TEXTURE_DIM);

        let logical_to_pixmap = Transform2D {
            a: 1.0,
            b: 0.0,
            c: 0.0,
            d: 1.0,
            tx: -dst_x,
            ty: -dst_y,
        }
        .concat(logical_to_screen);

        let fill_rgba = resolve_color_rgba8(theme, cmd.color);
        let stroke_rgba = resolve_color_rgba8(theme, cmd.stroke_color);
        let cache_key = compute_vector_cache_key(
            w_px,
            h_px,
            logical_to_pixmap,
            cmd,
            verb_slice,
            fill_rgba,
            stroke_rgba,
            fill_grad,
            stroke_grad,
            theme,
        );

        let frame_id = self.current_frame_id;
        if let Some(existing) = self.entries.get_mut(&cache_key) {
            self.use_counter = self.use_counter.wrapping_add(1);
            existing.last_used_frame = frame_id;
            existing.use_order = self.use_counter;
            return Some(RasterizedVectorLayer {
                cache_key,
                rect_px: [dst_x, dst_y, w_px as f32, h_px as f32],
            });
        }

        let byte_len = (w_px as usize).checked_mul(h_px as usize)?.checked_mul(4)?;
        // The private canvas cannot exceed its separate D10 reservation even if all entries
        // are pinned. A glyph atlas re-emit in the same frame must preserve this failure.
        #[cfg(feature = "three")]
        if self.strict {
            if self.overflow {
                return None;
            }
            self.evict_until(
                MAX_VECTOR_CACHE_BYTES.saturating_sub(byte_len as u64),
                frame_id,
            );
            if self
                .resident_bytes
                .checked_add(byte_len as u64)
                .is_none_or(|v| v > MAX_VECTOR_CACHE_BYTES)
            {
                self.overflow = true;
                return None;
            }
        }
        self.scratch_rgba.clear();
        self.scratch_rgba.resize(byte_len, 0);

        let mut pixmap = tiny_skia::PixmapMut::from_bytes(&mut self.scratch_rgba, w_px, h_px)?;
        let ts_transform = tiny_skia::Transform::from_row(
            logical_to_pixmap.a,
            logical_to_pixmap.c,
            logical_to_pixmap.b,
            logical_to_pixmap.d,
            logical_to_pixmap.tx,
            logical_to_pixmap.ty,
        );

        if fill_active {
            if let Some(paint) = build_paint(fill_rgba, fill_grad, bounds, theme) {
                let fill_rule = if cmd.path_fill_rule_even_odd() {
                    tiny_skia::FillRule::EvenOdd
                } else {
                    tiny_skia::FillRule::Winding
                };
                pixmap.fill_path(&path, &paint, fill_rule, ts_transform, None);
            }
        }

        if stroke_active {
            if let Some(paint) = build_paint(stroke_rgba, stroke_grad, bounds, theme) {
                let (cap_raw, join_raw) = cmd.path_cap_join();
                let line_cap = match cap_raw {
                    1 => tiny_skia::LineCap::Round,
                    2 => tiny_skia::LineCap::Square,
                    _ => tiny_skia::LineCap::Butt,
                };
                let line_join = match join_raw {
                    1 => tiny_skia::LineJoin::Round,
                    2 => tiny_skia::LineJoin::Bevel,
                    _ => tiny_skia::LineJoin::Miter,
                };
                let dash = if (cmd.flags & CANVAS_FLAG_HAS_DASH) != 0
                    && cmd.params[2] > 0.0
                    && cmd.params[3] > 0.0
                {
                    tiny_skia::StrokeDash::new(vec![cmd.params[2], cmd.params[3]], cmd.params[4])
                } else {
                    None
                };
                let stroke = tiny_skia::Stroke {
                    width: stroke_w,
                    miter_limit: miter,
                    line_cap,
                    line_join,
                    dash,
                };
                pixmap.stroke_path(&path, &paint, &stroke, ts_transform, None);
            }
        }

        let byte_size = byte_len as u64;
        // Evict only non-frame-pinned entries (`last_used_frame != frame_id`) to stay within 16 MiB.
        let target = MAX_VECTOR_CACHE_BYTES.saturating_sub(byte_size);
        let _ = self.evict_until(target, frame_id);

        let texture = device.create_texture(&wgpu::TextureDescriptor {
            label: Some("ravia_vector_canvas_layer"),
            size: wgpu::Extent3d {
                width: w_px,
                height: h_px,
                depth_or_array_layers: 1,
            },
            mip_level_count: 1,
            sample_count: 1,
            dimension: wgpu::TextureDimension::D2,
            format: wgpu::TextureFormat::Rgba8Unorm,
            usage: wgpu::TextureUsages::TEXTURE_BINDING | wgpu::TextureUsages::COPY_DST,
            view_formats: &[],
        });
        queue.write_texture(
            wgpu::TexelCopyTextureInfo {
                texture: &texture,
                mip_level: 0,
                origin: wgpu::Origin3d::ZERO,
                aspect: wgpu::TextureAspect::All,
            },
            &self.scratch_rgba,
            wgpu::TexelCopyBufferLayout {
                offset: 0,
                bytes_per_row: Some(w_px * 4),
                rows_per_image: Some(h_px),
            },
            wgpu::Extent3d {
                width: w_px,
                height: h_px,
                depth_or_array_layers: 1,
            },
        );
        let view = texture.create_view(&wgpu::TextureViewDescriptor::default());
        let bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("ravia_vector_canvas_bg"),
            layout: standalone_layout,
            entries: &[wgpu::BindGroupEntry {
                binding: 0,
                resource: wgpu::BindingResource::TextureView(&view),
            }],
        });

        self.use_counter = self.use_counter.wrapping_add(1);
        self.resident_bytes = self.resident_bytes.saturating_add(byte_size);
        self.entries.insert(
            cache_key,
            VectorCacheEntry {
                _texture: texture,
                bind_group,
                byte_size,
                last_used_frame: frame_id,
                use_order: self.use_counter,
            },
        );

        Some(RasterizedVectorLayer {
            cache_key,
            rect_px: [dst_x, dst_y, w_px as f32, h_px as f32],
        })
    }

    fn evict_until(&mut self, max_bytes: u64, pinned_frame_id: u64) -> bool {
        let mut evicted_any = false;
        while self.resident_bytes > max_bytes {
            let victim = self
                .entries
                .iter()
                .filter(|(_, e)| e.last_used_frame != pinned_frame_id)
                .min_by_key(|(_, e)| e.use_order)
                .map(|(k, _)| *k);
            let Some(victim_key) = victim else {
                break;
            };
            if let Some(removed) = self.entries.remove(&victim_key) {
                self.resident_bytes = self.resident_bytes.saturating_sub(removed.byte_size);
                evicted_any = true;
            }
        }
        evicted_any
    }
}

fn build_tiny_skia_path(points: &[CanvasPoint]) -> Option<tiny_skia::Path> {
    let mut pb = tiny_skia::PathBuilder::new();
    let mut i = 0_usize;
    while i < points.len() {
        let verb = points[i].x as u32;
        match verb {
            CANVAS_PATH_VERB_MOVE_TO => {
                let p = *points.get(i + 1)?;
                pb.move_to(p.x, p.y);
                i += 2;
            }
            CANVAS_PATH_VERB_LINE_TO => {
                let p = *points.get(i + 1)?;
                pb.line_to(p.x, p.y);
                i += 2;
            }
            CANVAS_PATH_VERB_QUAD_TO => {
                let c = *points.get(i + 1)?;
                let p = *points.get(i + 2)?;
                pb.quad_to(c.x, c.y, p.x, p.y);
                i += 3;
            }
            CANVAS_PATH_VERB_CUBIC_TO => {
                let c1 = *points.get(i + 1)?;
                let c2 = *points.get(i + 2)?;
                let p = *points.get(i + 3)?;
                pb.cubic_to(c1.x, c1.y, c2.x, c2.y, p.x, p.y);
                i += 4;
            }
            CANVAS_PATH_VERB_CLOSE => {
                pb.close();
                i += 1;
            }
            _ => return None,
        }
    }
    pb.finish()
}

fn build_paint(
    solid_rgba8: [u8; 4],
    gradient: Option<&GradientSpec>,
    bounds: tiny_skia::Rect,
    theme: &ThemePalette,
) -> Option<tiny_skia::Paint<'static>> {
    let shader = if let Some(spec) = gradient {
        build_gradient_shader(spec, bounds, theme)?
    } else {
        if solid_rgba8[3] == 0 {
            return None;
        }
        tiny_skia::Shader::SolidColor(tiny_skia::Color::from_rgba8(
            solid_rgba8[0],
            solid_rgba8[1],
            solid_rgba8[2],
            solid_rgba8[3],
        ))
    };
    Some(tiny_skia::Paint {
        shader,
        blend_mode: tiny_skia::BlendMode::SourceOver,
        anti_alias: true,
        force_hq_pipeline: false,
        colorspace: tiny_skia::ColorSpace::Linear,
    })
}

fn build_gradient_shader(
    spec: &GradientSpec,
    bounds: tiny_skia::Rect,
    theme: &ThemePalette,
) -> Option<tiny_skia::Shader<'static>> {
    let c0 = resolve_color_rgba8(theme, spec.stop0);
    let c1 = resolve_color_rgba8(theme, spec.stop1);
    let c2 = resolve_color_rgba8(theme, spec.stop2);
    let [p0, p1, p2] = spec.stop_positions();
    let mut stops = Vec::with_capacity(usize::from(spec.stop_count));
    stops.push(tiny_skia::GradientStop::new(
        p0,
        tiny_skia::Color::from_rgba8(c0[0], c0[1], c0[2], c0[3]),
    ));
    stops.push(tiny_skia::GradientStop::new(
        p1,
        tiny_skia::Color::from_rgba8(c1[0], c1[1], c1[2], c1[3]),
    ));
    if spec.stop_count >= 3 {
        stops.push(tiny_skia::GradientStop::new(
            p2,
            tiny_skia::Color::from_rgba8(c2[0], c2[1], c2[2], c2[3]),
        ));
    }

    let w = bounds.width().max(1e-3);
    let h = bounds.height().max(1e-3);
    let cx = bounds.left() + w * 0.5;
    let cy = bounds.top() + h * 0.5;

    if spec.kind == GRADIENT_KIND_LINEAR {
        // CSS angle convention: 0 rad = to-top (0, -1), pi/2 = to-right (1, 0).
        let (sin_a, cos_a) = spec.param0.sin_cos();
        let dx = sin_a;
        let dy = -cos_a;
        let half_extent = dx.abs().mul_add(w, dy.abs() * h) * 0.5;
        let start =
            tiny_skia::Point::from_xy(dx.mul_add(-half_extent, cx), dy.mul_add(-half_extent, cy));
        let end =
            tiny_skia::Point::from_xy(dx.mul_add(half_extent, cx), dy.mul_add(half_extent, cy));
        return tiny_skia::LinearGradient::new(
            start,
            end,
            stops,
            tiny_skia::SpreadMode::Pad,
            tiny_skia::Transform::identity(),
        );
    }

    if spec.kind == GRADIENT_KIND_RADIAL {
        let rcx = spec.param0.mul_add(w, bounds.left());
        let rcy = spec.param1.mul_add(h, bounds.top());
        let mut rx = if spec.param2 > 0.0 {
            spec.param2 * w
        } else {
            let fx = (rcx - bounds.left()).max(bounds.right() - rcx);
            let fy = (rcy - bounds.top()).max(bounds.bottom() - rcy);
            fx.hypot(fy)
        };
        let mut ry = if spec.param3 > 0.0 {
            spec.param3 * h
        } else {
            rx
        };
        rx = rx.max(1e-3);
        ry = ry.max(1e-3);
        let origin = tiny_skia::Point::from_xy(0.0, 0.0);
        let xform = tiny_skia::Transform::from_row(rx, 0.0, 0.0, ry, rcx, rcy);
        return tiny_skia::RadialGradient::new(
            origin,
            0.0,
            origin,
            1.0,
            stops,
            tiny_skia::SpreadMode::Pad,
            xform,
        );
    }
    None
}

#[inline]
fn resolve_gradient(gradients: &[GradientSpec], one_based: usize) -> Option<&GradientSpec> {
    if one_based == 0 {
        None
    } else {
        gradients.get(one_based - 1)
    }
}

#[inline]
const fn token_uses_theme(token: ColorToken) -> bool {
    token.palette_index != 0 && (token.palette_index as usize) < THEME_SLOT_COUNT
}

#[inline]
const fn gradient_uses_theme(spec: &GradientSpec) -> bool {
    token_uses_theme(spec.stop0)
        || token_uses_theme(spec.stop1)
        || (spec.stop_count >= 3 && token_uses_theme(spec.stop2))
}

fn resolve_color_rgba8(theme: &ThemePalette, token: ColorToken) -> [u8; 4] {
    let pal = token.palette_index as usize;
    if pal < THEME_SLOT_COUNT {
        let rgba = theme.colors[pal];
        let mut a = rgba[3];
        if (token.literal_rgba8 & THEME_ALPHA_SCALE_FLAG) != 0 {
            a *= f32::from((token.literal_rgba8 & 0xFF) as u8) / 255.0;
        }
        [
            (rgba[0].clamp(0.0, 1.0) * 255.0).round() as u8,
            (rgba[1].clamp(0.0, 1.0) * 255.0).round() as u8,
            (rgba[2].clamp(0.0, 1.0) * 255.0).round() as u8,
            (a.clamp(0.0, 1.0) * 255.0).round() as u8,
        ]
    } else {
        [
            ((token.literal_rgba8 >> 24) & 0xFF) as u8,
            ((token.literal_rgba8 >> 16) & 0xFF) as u8,
            ((token.literal_rgba8 >> 8) & 0xFF) as u8,
            (token.literal_rgba8 & 0xFF) as u8,
        ]
    }
}

#[allow(clippy::too_many_arguments)]
fn compute_vector_cache_key(
    w_px: u32,
    h_px: u32,
    xform: Transform2D,
    cmd: &CanvasCommand,
    points: &[CanvasPoint],
    fill_rgba: [u8; 4],
    stroke_rgba: [u8; 4],
    fill_grad: Option<&GradientSpec>,
    stroke_grad: Option<&GradientSpec>,
    theme: &ThemePalette,
) -> u64 {
    let mut h: u64 = 0xcbf2_9ce4_8422_2325;
    let mix = |h: &mut u64, bytes: &[u8]| {
        for &b in bytes {
            *h ^= u64::from(b);
            *h = h.wrapping_mul(0x0100_0000_01b3);
        }
    };
    mix(&mut h, &w_px.to_le_bytes());
    mix(&mut h, &h_px.to_le_bytes());
    // Quantize transform components slightly so fractional subpixel positions match deterministically.
    for v in [xform.a, xform.b, xform.c, xform.d, xform.tx, xform.ty] {
        let q = (v * 256.0).round() as i32;
        mix(&mut h, &q.to_le_bytes());
    }
    mix(
        &mut h,
        &[cmd.flags, u8::from(cmd.path_fill_rule_even_odd())],
    );
    mix(&mut h, &fill_rgba);
    mix(&mut h, &stroke_rgba);
    for p in &cmd.params[0..=4] {
        mix(&mut h, &p.to_bits().to_le_bytes());
    }
    mix(&mut h, &cmd.params[6].to_bits().to_le_bytes());
    for g in [fill_grad, stroke_grad] {
        if let Some(spec) = g {
            mix(&mut h, &[1, spec.kind, spec.stop_count]);
            mix(&mut h, &resolve_color_rgba8(theme, spec.stop0));
            mix(&mut h, &resolve_color_rgba8(theme, spec.stop1));
            mix(&mut h, &resolve_color_rgba8(theme, spec.stop2));
            for p in [spec.param0, spec.param1, spec.param2, spec.param3] {
                mix(&mut h, &p.to_bits().to_le_bytes());
            }
            mix(&mut h, &spec.stop0_pos_u16.to_le_bytes());
            mix(&mut h, &spec.stop1_pos_u16.to_le_bytes());
            mix(&mut h, &spec.stop2_pos_u16.to_le_bytes());
        } else {
            mix(&mut h, &[0]);
        }
    }
    for pt in points {
        mix(&mut h, &pt.x.to_bits().to_le_bytes());
        mix(&mut h, &pt.y.to_bits().to_le_bytes());
    }
    h
}

#[cfg(feature = "three")]
impl VectorCanvasCache {
    pub(super) const fn enforce_private_limit(&mut self) {
        self.strict = true;
    }
    pub(super) const fn over_private_limit(&self) -> bool {
        self.overflow
    }
}
