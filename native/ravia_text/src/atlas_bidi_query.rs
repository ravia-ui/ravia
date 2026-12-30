//! Shared bidirectional caret placement, pointer hit-testing (with GPOS mark skip & multi-scalar
//! ligature subdivision), and multi-segment disjoint `SelectionRect` geometry primitives reused by
//! [`crate::atlas_rich_query`], [`crate::atlas_caret`], and [`crate::atlas_multiline`].

use unicode_bidi::{bidi_class, BidiClass, Level};

use crate::atlas::clamp_char_boundary;
use crate::atlas_fonts::{CachedRichGlyph, LogicalCluster, UnwrappedGlyph};
use ravia_frame::abi_m4b::SelectionRect;
use ravia_frame::abi_m5a::{TEXT_ALIGN_CENTER, TEXT_ALIGN_END};

/// Minimum advancing cell width (in physical pixels) treated as an interactive base glyph rather
/// than a zero-advance GPOS combining mark.
pub const MIN_INTERACTIVE_CELL_W_PX: f32 = 1e-4;

/// Zero-allocation static view over a single visual-order glyph/cluster cell on a line.
pub trait BidiCell {
    fn byte_start(&self) -> usize;
    fn byte_end(&self) -> usize;
    fn pen_x_start_px(&self) -> f32;
    fn pen_x_end_px(&self) -> f32;
    fn bidi_level(&self) -> u8;
}

impl BidiCell for CachedRichGlyph {
    #[inline]
    fn byte_start(&self) -> usize {
        self.byte_start as usize
    }

    #[inline]
    fn byte_end(&self) -> usize {
        self.byte_end as usize
    }

    #[inline]
    fn pen_x_start_px(&self) -> f32 {
        self.pen_x_px
    }

    #[inline]
    fn pen_x_end_px(&self) -> f32 {
        self.pen_x_px + self.w_px.max(0.0)
    }

    #[inline]
    fn bidi_level(&self) -> u8 {
        self.bidi_level
    }
}

#[inline]
fn is_interactive_cell<C: BidiCell>(c: &C) -> bool {
    c.byte_end() > c.byte_start()
        && (c.pen_x_end_px() - c.pen_x_start_px()) > MIN_INTERACTIVE_CELL_W_PX
}

#[inline]
fn cell_leading_x<C: BidiCell>(c: &C) -> f32 {
    if (c.bidi_level() & 1) != 0 {
        c.pen_x_end_px()
    } else {
        c.pen_x_start_px()
    }
}

#[inline]
fn cell_trailing_x<C: BidiCell>(c: &C) -> f32 {
    if (c.bidi_level() & 1) != 0 {
        c.pen_x_start_px()
    } else {
        c.pen_x_end_px()
    }
}

/// Returns `true` for spacing base scalars inside a cluster, excluding combining marks (`NSM`),
/// boundary-neutral joiners (`BN`, e.g. ZWNJ/ZWJ), and explicit Bidi format controls.
#[inline]
fn is_base_scalar(ch: char) -> bool {
    !crate::atlas_bidi::is_bidi_control_char(ch)
        && !matches!(bidi_class(ch), BidiClass::NSM | BidiClass::BN)
}

/// Counts base scalars inside `text[start..end]` so ligatures like Arabic `"لا"` or Latin `"fi"`
/// subdivide cleanly while base+diacritic (`"بَ"`) and base+ZWNJ/ZWJ (`"ی\u{200C}"`) stay atomic.
fn count_base_scalars(slice: &str) -> usize {
    let mut count = 0_usize;
    for ch in slice.chars() {
        if is_base_scalar(ch) {
            count += 1;
        }
    }
    count.max(1)
}

/// Computes normalized logical progress `[0.0, 1.0]` of `target_byte` within `text[start..end]`.
fn logical_cluster_fraction(text: &str, start: usize, end: usize, target_byte: usize) -> f32 {
    if target_byte <= start {
        return 0.0;
    }
    if target_byte >= end {
        return 1.0;
    }
    let Some(slice) = text.get(start..end) else {
        let span = (end - start).max(1) as f32;
        return ((target_byte - start) as f32 / span).clamp(0.0, 1.0);
    };
    let total = count_base_scalars(slice);
    if total <= 1 {
        let span = (end - start).max(1) as f32;
        return ((target_byte - start) as f32 / span).clamp(0.0, 1.0);
    }
    let rel_target = target_byte - start;
    let mut passed = 0_usize;
    for (ci, ch) in slice.char_indices() {
        if ci >= rel_target {
            break;
        }
        if is_base_scalar(ch) {
            passed += 1;
        }
    }
    (passed as f32 / total as f32).clamp(0.0, 1.0)
}

/// Maps normalized logical fraction `frac` (`0.0` = logical start, `1.0` = logical end) inside a
/// cell `[start..end)` to the nearest base-scalar UTF-8 boundary (subdividing multi-scalar
/// ligatures like `"لا"` while keeping base+GPOS mark/ZWNJ clusters atomic).
fn pick_ligature_boundary(text: &str, start: usize, end: usize, frac: f32) -> usize {
    let Some(slice) = text.get(start..end) else {
        return if frac < 0.5 { start } else { end };
    };
    let total = count_base_scalars(slice);
    let step = (frac.clamp(0.0, 1.0) * (total as f32)).round() as usize;
    if step == 0 {
        return start;
    }
    if step >= total {
        return end;
    }
    let mut seen = 0_usize;
    for (ci, ch) in slice.char_indices() {
        if is_base_scalar(ch) {
            if seen == step {
                return start + ci;
            }
            seen += 1;
        }
    }
    end
}

/// Measures the line-local physical caret X coordinate (before adding `align_x_px`) for UTF-8
/// `byte_index` on a single visual line using locked Option 2A (downstream next-cluster leading
/// edge at `BiDi` run boundaries, falling back to logically-previous cluster's trailing edge).
#[must_use]
pub fn measure_bidi_caret_x_on_line<C: BidiCell>(
    text: &str,
    cells: &[C],
    _line_byte_start: usize,
    _line_byte_end: usize,
    line_w_px: f32,
    para_is_rtl: bool,
    byte_index: usize,
) -> f32 {
    let clamped = clamp_char_boundary(text, byte_index);
    let mut has_any = false;
    let mut next_cell: Option<&C> = None;
    let mut prev_cell: Option<&C> = None;

    for c in cells {
        if !is_interactive_cell(c) {
            continue;
        }
        has_any = true;
        let cs = c.byte_start();
        let ce = c.byte_end();

        if clamped >= cs && clamped < ce {
            if clamped == cs {
                return cell_leading_x(c);
            }
            let frac = logical_cluster_fraction(text, cs, ce, clamped);
            let x0 = c.pen_x_start_px();
            let x1 = c.pen_x_end_px();
            return if (c.bidi_level() & 1) != 0 {
                (x0 - x1).mul_add(frac, x1)
            } else {
                (x1 - x0).mul_add(frac, x0)
            };
        }

        if cs >= clamped && next_cell.is_none_or(|best| cs < best.byte_start()) {
            next_cell = Some(c);
        }
        if ce <= clamped && prev_cell.is_none_or(|best| ce > best.byte_end()) {
            prev_cell = Some(c);
        }
    }

    if !has_any {
        return 0.0;
    }
    if let Some(c) = next_cell {
        return cell_leading_x(c);
    }
    if let Some(c) = prev_cell {
        return cell_trailing_x(c);
    }
    if para_is_rtl {
        0.0
    } else {
        line_w_px
    }
}

/// Hit-tests line-local physical `rel_x` (after subtracting `align_x_px`) against visual-order
/// `cells`, returning `(byte_index, hit_cell_index)` where `hit_cell_index` is `Some(i)` only when
/// `rel_x` landed directly inside interactive cell `cells[i]`.
#[must_use]
pub fn hit_test_bidi_line<C: BidiCell>(
    text: &str,
    cells: &[C],
    line_byte_start: usize,
    line_byte_end: usize,
    line_w_px: f32,
    para_is_rtl: bool,
    rel_x: f32,
) -> (usize, Option<usize>) {
    let has_any = cells.iter().any(is_interactive_cell);
    if !has_any {
        return (clamp_char_boundary(text, line_byte_start), None);
    }

    if rel_x <= 0.0 {
        let edge = if para_is_rtl {
            line_byte_end
        } else {
            line_byte_start
        };
        return (clamp_char_boundary(text, edge), None);
    }

    if rel_x >= line_w_px {
        let edge = if para_is_rtl {
            line_byte_start
        } else {
            line_byte_end
        };
        return (clamp_char_boundary(text, edge), None);
    }

    for (idx, c) in cells.iter().enumerate() {
        let x0 = c.pen_x_start_px();
        let x1 = c.pen_x_end_px();
        let w = x1 - x0;
        if w <= MIN_INTERACTIVE_CELL_W_PX {
            continue;
        }
        if rel_x < x1 {
            if c.byte_end() <= c.byte_start() {
                return (clamp_char_boundary(text, c.byte_start()), None);
            }
            let raw_frac = ((rel_x - x0) / w).clamp(0.0, 1.0);
            let logical_frac = if (c.bidi_level() & 1) != 0 {
                1.0 - raw_frac
            } else {
                raw_frac
            };
            let chosen = pick_ligature_boundary(text, c.byte_start(), c.byte_end(), logical_frac);
            let direct_hit = if rel_x >= x0 { Some(idx) } else { None };
            return (clamp_char_boundary(text, chosen), direct_hit);
        }
    }

    let edge = if para_is_rtl {
        line_byte_start
    } else {
        line_byte_end
    };
    (clamp_char_boundary(text, edge), None)
}

/// Collects 1 or more disjoint logical [`SelectionRect`] segments for `[s_byte, e_byte)` on a
/// single visual line, merging adjacent selected intervals (`gap <= 1.0 px`) and preserving
/// distinct visual boxes whenever an unselected `BiDi` run sits in between.
#[allow(clippy::too_many_arguments)]
pub fn collect_bidi_selection_rects_on_line<C: BidiCell>(
    text: &str,
    cells: &[C],
    s_byte: usize,
    e_byte: usize,
    align_x_px: f32,
    line_top_px: f32,
    line_h_px: f32,
    inv_scale: f32,
    out_rects: &mut [SelectionRect],
) -> usize {
    if out_rects.is_empty() || s_byte >= e_byte {
        return 0;
    }

    let mut written = 0_usize;
    let mut active: Option<(f32, f32)> = None;

    for c in cells {
        if !is_interactive_cell(c) {
            continue;
        }
        let cs = c.byte_start();
        let ce = c.byte_end();
        if ce <= s_byte || cs >= e_byte {
            continue;
        }

        let x0 = c.pen_x_start_px();
        let x1 = c.pen_x_end_px();
        let (seg_x0, seg_x1) = if s_byte <= cs && e_byte >= ce {
            (x0, x1)
        } else {
            let f0 = logical_cluster_fraction(text, cs, ce, s_byte.max(cs));
            let f1 = logical_cluster_fraction(text, cs, ce, e_byte.min(ce));
            let w = x1 - x0;
            if (c.bidi_level() & 1) != 0 {
                (f1.mul_add(-w, x1), f0.mul_add(-w, x1))
            } else {
                (f0.mul_add(w, x0), f1.mul_add(w, x0))
            }
        };

        let abs_x0 = align_x_px + seg_x0.min(seg_x1);
        let abs_x1 = align_x_px + seg_x0.max(seg_x1);

        match active {
            Some((cur_x0, cur_x1)) if abs_x0 <= cur_x1 + 1.0 && abs_x1 >= cur_x0 - 1.0 => {
                active = Some((cur_x0.min(abs_x0), cur_x1.max(abs_x1)));
            }
            Some((cur_x0, cur_x1)) => {
                if written < out_rects.len() {
                    out_rects[written] = SelectionRect {
                        x: cur_x0 * inv_scale,
                        y: line_top_px * inv_scale,
                        width: (cur_x1 - cur_x0).max(1.0) * inv_scale,
                        height: line_h_px * inv_scale,
                    };
                    written += 1;
                }
                if written >= out_rects.len() {
                    return written;
                }
                active = Some((abs_x0, abs_x1));
            }
            None => active = Some((abs_x0, abs_x1)),
        }
    }

    if let Some((cur_x0, cur_x1)) = active {
        if written < out_rects.len() {
            out_rects[written] = SelectionRect {
                x: cur_x0 * inv_scale,
                y: line_top_px * inv_scale,
                width: (cur_x1 - cur_x0).max(1.0) * inv_scale,
                height: line_h_px * inv_scale,
            };
            written += 1;
        }
    }

    written
}

/// Applies `UAX #9` Rule L1 (trailing whitespace reset to `para_level`) + Rule L2 (level-run
/// reversal from `max_level` down to `min_odd_level`) in place on `visual_order` and `levels`.
pub fn apply_l1_l2_reorder(
    visual_order: &mut [usize],
    levels: &mut [u8],
    clusters: &[LogicalCluster],
    para_level: u8,
) {
    debug_assert_eq!(visual_order.len(), levels.len());
    if visual_order.len() <= 1 {
        return;
    }

    // Rule L1: reset trailing whitespace clusters at the logical end of the line (excluding a
    // trailing synthetic ellipsis cluster) to `para_level`.
    let mut tail = visual_order.len();
    if tail > 0 && clusters[visual_order[tail - 1]].is_ellipsis {
        tail -= 1;
    }
    while tail > 0 && clusters[visual_order[tail - 1]].is_whitespace {
        tail -= 1;
        levels[tail] = para_level;
    }

    // Rule L2: reverse contiguous sequences at level >= lvl from max_level down to min_odd_level.
    let mut max_level = 0_u8;
    let mut min_odd_level = u8::MAX;
    for &lvl in levels.iter() {
        if lvl > max_level {
            max_level = lvl;
        }
        if (lvl & 1) != 0 && lvl < min_odd_level {
            min_odd_level = lvl;
        }
    }
    if min_odd_level > max_level {
        return;
    }

    for target_lvl in (min_odd_level..=max_level).rev() {
        let mut i = 0_usize;
        while i < levels.len() {
            if levels[i] >= target_lvl {
                let start = i;
                while i < levels.len() && levels[i] >= target_lvl {
                    i += 1;
                }
                visual_order[start..i].reverse();
                levels[start..i].reverse();
            } else {
                i += 1;
            }
        }
    }
}

/// Computes horizontal line alignment offset `align_x_px`, honoring physical vs logical `TextAlign`
/// and unclamped RTL overflow anchoring (so overflowing RTL text stays anchored on visual right).
#[must_use]
pub fn compute_line_align_x(
    text_align: u8,
    is_text_align_physical: bool,
    para_is_rtl: bool,
    align_box_w: f32,
    line_w_px: f32,
) -> f32 {
    if text_align == TEXT_ALIGN_CENTER {
        return ((align_box_w - line_w_px) * 0.5).max(0.0);
    }
    let align_right = (!is_text_align_physical && para_is_rtl && text_align == 0)
        || (text_align == TEXT_ALIGN_END && (is_text_align_physical || !para_is_rtl));
    if align_right {
        if para_is_rtl {
            align_box_w - line_w_px
        } else {
            (align_box_w - line_w_px).max(0.0)
        }
    } else {
        0.0
    }
}

/// Measures the visual advance width of a logical cluster slice, omitting trailing `letter_spacing`.
#[must_use]
pub fn measure_cluster_slice_width(slice: &[LogicalCluster]) -> f32 {
    let mut w = 0.0_f32;
    for (i, c) in slice.iter().enumerate() {
        let ls = if i + 1 < slice.len() {
            c.letter_spacing_px
        } else {
            0.0
        };
        w += (c.advance_px + ls).max(0.0);
    }
    w
}

/// Groups shaped glyphs of one uniform-level run into logical-order [`LogicalCluster`]s and
/// coalesces zero-advance GPOS mark byte ranges onto their logically preceding base glyph.
pub fn build_logical_clusters_for_run(
    raw_glyphs: &mut [UnwrappedGlyph],
    out_clusters: &mut Vec<LogicalCluster>,
    run_raw_start: usize,
    run_raw_end: usize,
    run_level: Level,
) {
    let run_cluster_start = out_clusters.len();
    let mut i = run_raw_start;
    while i < run_raw_end {
        let first = raw_glyphs[i];
        let g_start = i;
        let mut adv = first.advance_px.max(0.0);
        let mut ls = first.letter_spacing_px;
        let mut is_ws = first.is_whitespace;
        i += 1;
        while i < run_raw_end
            && raw_glyphs[i].byte_start == first.byte_start
            && raw_glyphs[i].byte_end == first.byte_end
        {
            adv += raw_glyphs[i].advance_px.max(0.0);
            ls = raw_glyphs[i].letter_spacing_px;
            is_ws &= raw_glyphs[i].is_whitespace;
            i += 1;
        }
        out_clusters.push(LogicalCluster {
            glyph_start: g_start as u32,
            glyph_len: (i - g_start) as u32,
            byte_start: first.byte_start,
            byte_end: first.byte_end,
            advance_px: adv,
            letter_spacing_px: ls,
            bidi_level: run_level.number(),
            is_whitespace: is_ws,
            is_ellipsis: false,
        });
    }

    // Ensure clusters for this run are in ascending logical `byte_start` order before wrapping
    // (preserving intra-cluster glyph visual order produced by `cosmic-text` / `rustybuzz`).
    if !out_clusters[run_cluster_start..].is_sorted_by_key(|c| c.byte_start) {
        out_clusters[run_cluster_start..].sort_by_key(|c| c.byte_start);
    }

    // Coalesce zero-advance GPOS combining marks onto their logically preceding base cluster.
    let mut write_idx = run_cluster_start;
    for read_idx in run_cluster_start..out_clusters.len() {
        let cur = out_clusters[read_idx];
        if write_idx > run_cluster_start && cur.advance_px <= 1e-4 && !cur.is_whitespace {
            let prev = &mut out_clusters[write_idx - 1];
            if prev.advance_px > 1e-4 && prev.bidi_level == cur.bidi_level {
                let new_b_start = prev.byte_start.min(cur.byte_start);
                let new_b_end = prev.byte_end.max(cur.byte_end);
                prev.byte_start = new_b_start;
                prev.byte_end = new_b_end;
                let p_s = prev.glyph_start as usize;
                let p_e = p_s + prev.glyph_len as usize;
                for g in &mut raw_glyphs[p_s..p_e] {
                    if g.advance_px > 1e-4 {
                        g.byte_start = new_b_start;
                        g.byte_end = new_b_end;
                    }
                }
                let c_s = cur.glyph_start as usize;
                let c_e = c_s + cur.glyph_len as usize;
                if c_s == p_e || c_e == p_s {
                    prev.glyph_start = p_s.min(c_s) as u32;
                    prev.glyph_len = (p_e.max(c_e) - p_s.min(c_s)) as u32;
                    continue;
                }
            }
        }
        out_clusters[write_idx] = cur;
        write_idx += 1;
    }
    out_clusters.truncate(write_idx);
}
