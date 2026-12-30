//! Paint, hit-test, link-ID, and selection-rect queries over [`crate::atlas_rich`] cached layouts.

use cosmic_text::CacheKey;

use crate::atlas::{build_atlas_key, clamp_char_boundary, GlyphAtlas};
use crate::atlas_bidi_query::{collect_bidi_selection_rects_on_line, hit_test_bidi_line};
use crate::atlas_fonts::{
    DecorationQuad, ExtTextHitResult, ExtTextPaintOutcome, ExtTextRequest, PositionedGlyphExt,
};
use ravia_frame::abi::ColorToken;
use ravia_frame::abi_m4b::SelectionRect;

impl GlyphAtlas {
    /// Shapes and rasterizes extended `<Text>` or `<RichText>` (both monochrome `R8Unorm` and
    /// premultiplied `Rgba8Unorm` color emoji glyphs + underline/strikethrough decoration bars).
    #[allow(clippy::too_many_arguments)]
    pub fn shape_and_rasterize_ext(
        &mut self,
        text: &str,
        req: ExtTextRequest<'_>,
        origin_px: [f32; 2],
        box_height_logical: f32,
        out_glyphs: &mut Vec<PositionedGlyphExt>,
        out_decorations: &mut Vec<DecorationQuad>,
    ) -> ExtTextPaintOutcome {
        if text.is_empty() {
            return ExtTextPaintOutcome::default();
        }
        self.ensure_emoji_font_loaded_if_needed(text);
        let entry = self.get_or_build_rich_layout(text, req);

        let scale = if req.dpi_scale.is_finite() && req.dpi_scale > 0.0 {
            req.dpi_scale
        } else {
            1.0
        };
        let box_h_px = if box_height_logical.is_finite() && box_height_logical > 0.0 {
            box_height_logical * scale
        } else {
            f32::INFINITY
        };
        let outcome = ExtTextPaintOutcome {
            overflowed_x: entry.overflowed_x,
            overflowed_left: entry.overflowed_left,
            overflowed_right: entry.overflowed_right,
            overflowed_y: entry.measured_h_px > box_h_px + 0.5,
        };

        let base_underline = req.ext.is_some_and(|e| e.is_underline());
        let base_strike = req.ext.is_some_and(|e| e.is_strikethrough());

        let line_start = entry.line_start as usize;
        let line_end = line_start + entry.line_len as usize;

        self.rich_emit_scratch.clear();
        for l_idx in line_start..line_end {
            let line = self.rich_cache.lines[l_idx];
            let line_x0 = origin_px[0] + line.align_x_px;
            let baseline_y = (origin_px[1] + line.baseline_y_px).round();
            let g_start = line.glyph_start as usize;
            let g_end = g_start + line.glyph_len as usize;

            let mut active_ul: Option<(f32, f32, f32, ColorToken, f32)> = None;
            let mut active_st: Option<(f32, f32, f32, ColorToken, f32)> = None;

            for g_idx in g_start..g_end {
                let g = self.rich_cache.glyphs[g_idx];
                let span = req.spans.get(g.span_index as usize);
                let color = span
                    .filter(|s| s.has_color_override())
                    .map_or(req.text_color, |s| s.color);
                let underline =
                    span.map_or(base_underline, |s| s.resolve_underline(base_underline));
                let strike = span.map_or(base_strike, |s| s.resolve_strikethrough(base_strike));

                let gx = line_x0 + g.x_px;
                let gy = baseline_y + g.y_px;
                let (cache_key, phys_x, phys_y) =
                    CacheKey::new(g.font_id, g.glyph_id, g.font_size_px, (gx, gy), g.flags);
                let atlas_key = build_atlas_key(cache_key, g.font_weight, g.font_size_px);
                self.rich_emit_scratch
                    .push((cache_key, atlas_key, phys_x, phys_y, color));

                let seg_x0 = line_x0 + g.pen_x_px;
                let seg_x1 = seg_x0 + g.w_px.max(0.0);
                let thickness = (g.font_size_px * 0.075).max(1.0).round();
                let is_zero_adv = seg_x1 <= seg_x0;
                if !(is_zero_adv && underline && color.is_visible()) {
                    flush_or_extend_decoration(
                        &mut active_ul,
                        underline && color.is_visible() && !is_zero_adv,
                        seg_x0,
                        seg_x1,
                        color,
                        thickness,
                        baseline_y + (thickness * 1.5).max(2.0),
                        out_decorations,
                    );
                }
                if !(is_zero_adv && strike && color.is_visible()) {
                    flush_or_extend_decoration(
                        &mut active_st,
                        strike && color.is_visible() && !is_zero_adv,
                        seg_x0,
                        seg_x1,
                        color,
                        thickness,
                        g.font_size_px.mul_add(-0.30, baseline_y),
                        out_decorations,
                    );
                }
            }

            finish_line_decorations(active_ul, active_st, out_decorations);
        }

        self.emit_rasterized_rich_scratch(out_glyphs);
        outcome
    }

    fn emit_rasterized_rich_scratch(&mut self, out_glyphs: &mut Vec<PositionedGlyphExt>) {
        for idx in 0..self.rich_emit_scratch.len() {
            let (cache_key, atlas_key, x_int, y_int, color) = self.rich_emit_scratch[idx];
            if !color.is_visible() {
                continue;
            }
            let Some((sprite, is_color)) = self.get_or_rasterize_glyph_any(cache_key, atlas_key)
            else {
                continue;
            };
            if sprite.width == 0 || sprite.height == 0 {
                continue;
            }
            let quad_x = (x_int + sprite.placement_left) as f32;
            let quad_y = (y_int - sprite.placement_top) as f32;
            out_glyphs.push(PositionedGlyphExt {
                rect_px: [quad_x, quad_y, sprite.width as f32, sprite.height as f32],
                uv: sprite.uv,
                color,
                is_color,
            });
        }
    }

    /// Hit-tests logical `(logical_x, logical_y)` inside extended `<Text>` or `<RichText>`, returning
    /// the nearest UTF-8 byte boundary plus exact `(span_index, link_id)` if landing directly on a span.
    pub fn hit_test_ext(
        &mut self,
        text: &str,
        req: ExtTextRequest<'_>,
        logical_x: f32,
        logical_y: f32,
    ) -> ExtTextHitResult {
        if text.is_empty() {
            return ExtTextHitResult {
                byte_index: 0,
                span_index: u32::MAX,
                link_id: 0,
            };
        }
        self.ensure_emoji_font_loaded_if_needed(text);
        let entry = self.get_or_build_rich_layout(text, req);
        let scale = if req.dpi_scale.is_finite() && req.dpi_scale > 0.0 {
            req.dpi_scale
        } else {
            1.0
        };
        let px_x = if logical_x.is_finite() {
            logical_x * scale
        } else {
            0.0
        };
        let px_y = if logical_y.is_finite() {
            logical_y * scale
        } else {
            0.0
        };

        let line_start = entry.line_start as usize;
        let line_end = line_start + entry.line_len as usize;
        if line_start >= line_end {
            return ExtTextHitResult {
                byte_index: 0,
                span_index: u32::MAX,
                link_id: 0,
            };
        }

        let mut chosen_line = self.rich_cache.lines[line_start];
        let mut exact_y_hit = false;
        for l_idx in line_start..line_end {
            let line = self.rich_cache.lines[l_idx];
            if px_y >= line.line_top_px && px_y < line.line_top_px + line.line_h_px {
                chosen_line = line;
                exact_y_hit = true;
                break;
            }
            if px_y >= line.line_top_px {
                chosen_line = line;
            }
        }

        let g_start = chosen_line.glyph_start as usize;
        let g_end = g_start + chosen_line.glyph_len as usize;
        let rel_x = px_x - chosen_line.align_x_px;
        let line_glyphs = &self.rich_cache.glyphs[g_start..g_end];
        let (byte_pos, hit_cell_idx) = hit_test_bidi_line(
            text,
            line_glyphs,
            chosen_line.byte_start as usize,
            chosen_line.byte_end as usize,
            chosen_line.line_w_px,
            chosen_line.para_is_rtl,
            rel_x,
        );

        let (span_index, link_id) = if exact_y_hit {
            hit_cell_idx.map_or((u32::MAX, 0), |rel_idx| {
                let g = line_glyphs[rel_idx];
                let link = req
                    .spans
                    .get(g.span_index as usize)
                    .map_or(0, |s| s.link_id);
                (g.span_index, link)
            })
        } else {
            (u32::MAX, 0)
        };

        ExtTextHitResult {
            byte_index: clamp_char_boundary(text, byte_pos) as u32,
            span_index,
            link_id,
        }
    }

    /// Computes per-visual-line logical [`SelectionRect`]s for `[start_byte, end_byte)` matching
    /// exact extended/rich shaping, alignment, letter spacing, `tnum`, and `os_text_scale`.
    pub fn measure_selection_ext(
        &mut self,
        text: &str,
        req: ExtTextRequest<'_>,
        start_byte: usize,
        end_byte: usize,
        out_rects: &mut [SelectionRect],
    ) -> usize {
        if text.is_empty() || out_rects.is_empty() {
            return 0;
        }
        let s_byte = clamp_char_boundary(text, start_byte.min(end_byte));
        let e_byte = clamp_char_boundary(text, start_byte.max(end_byte));
        if s_byte >= e_byte {
            return 0;
        }
        self.ensure_emoji_font_loaded_if_needed(text);
        let entry = self.get_or_build_rich_layout(text, req);
        let scale = if req.dpi_scale.is_finite() && req.dpi_scale > 0.0 {
            req.dpi_scale
        } else {
            1.0
        };
        let inv_scale = 1.0 / scale;

        let line_start = entry.line_start as usize;
        let line_end = line_start + entry.line_len as usize;
        let mut written = 0_usize;

        for l_idx in line_start..line_end {
            if written >= out_rects.len() {
                break;
            }
            let line = self.rich_cache.lines[l_idx];
            let ls = line.byte_start as usize;
            let le = line.byte_end as usize;
            if e_byte <= ls || s_byte >= le {
                continue;
            }

            let g_start = line.glyph_start as usize;
            let g_end = g_start + line.glyph_len as usize;
            let line_glyphs = &self.rich_cache.glyphs[g_start..g_end];
            let line_written = collect_bidi_selection_rects_on_line(
                text,
                line_glyphs,
                s_byte,
                e_byte,
                line.align_x_px,
                line.line_top_px,
                line.line_h_px,
                inv_scale,
                &mut out_rects[written..],
            );
            if line_written > 0 {
                written += line_written;
            } else if line.glyph_len == 0 && written < out_rects.len() {
                let width_px = 4.0 * scale;
                let min_x = if line.para_is_rtl {
                    (line.align_x_px - width_px).max(0.0)
                } else {
                    line.align_x_px
                };
                out_rects[written] = SelectionRect {
                    x: min_x * inv_scale,
                    y: line.line_top_px * inv_scale,
                    width: width_px.max(1.0) * inv_scale,
                    height: line.line_h_px * inv_scale,
                };
                written += 1;
            }
        }

        written
    }
}

#[allow(clippy::too_many_arguments)]
fn flush_or_extend_decoration(
    active: &mut Option<(f32, f32, f32, ColorToken, f32)>,
    enabled: bool,
    seg_x0: f32,
    seg_x1: f32,
    color: ColorToken,
    thickness: f32,
    bar_y: f32,
    out: &mut Vec<DecorationQuad>,
) {
    if enabled {
        match *active {
            Some((start_x, end_x, prev_y, prev_color, prev_th))
                if prev_color == color
                    && (seg_x0 - end_x).abs() <= 2.0
                    && (bar_y - prev_y).abs() <= 0.5 =>
            {
                *active = Some((
                    start_x,
                    seg_x1.max(end_x),
                    prev_y,
                    prev_color,
                    prev_th.max(thickness),
                ));
            }
            Some((start_x, end_x, prev_y, prev_color, prev_th)) => {
                out.push(DecorationQuad {
                    rect_px: [
                        start_x.round(),
                        prev_y.round(),
                        (end_x - start_x).max(1.0).round(),
                        prev_th,
                    ],
                    color: prev_color,
                });
                *active = Some((seg_x0, seg_x1, bar_y, color, thickness));
            }
            None => *active = Some((seg_x0, seg_x1, bar_y, color, thickness)),
        }
    } else if let Some((start_x, end_x, prev_y, prev_color, prev_th)) = active.take() {
        out.push(DecorationQuad {
            rect_px: [
                start_x.round(),
                prev_y.round(),
                (end_x - start_x).max(1.0).round(),
                prev_th,
            ],
            color: prev_color,
        });
    }
}

fn finish_line_decorations(
    active_ul: Option<(f32, f32, f32, ColorToken, f32)>,
    active_st: Option<(f32, f32, f32, ColorToken, f32)>,
    out_decorations: &mut Vec<DecorationQuad>,
) {
    if let Some((start_x, end_x, bar_y, prev_color, prev_th)) = active_ul {
        out_decorations.push(DecorationQuad {
            rect_px: [
                start_x.round(),
                bar_y.round(),
                (end_x - start_x).max(1.0).round(),
                prev_th,
            ],
            color: prev_color,
        });
    }
    if let Some((start_x, end_x, bar_y, prev_color, prev_th)) = active_st {
        out_decorations.push(DecorationQuad {
            rect_px: [
                start_x.round(),
                bar_y.round(),
                (end_x - start_x).max(1.0).round(),
                prev_th,
            ],
            color: prev_color,
        });
    }
}
