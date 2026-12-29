//! `O(N)` zero-allocation `FramePacket` and scene-tree validation extracted from [`crate::abi`].

use std::mem::{align_of, size_of};

use crate::abi::{
    ElementNode, FramePacket, LayoutBox, RaviaStatus, ValidatedFramePacket, ELEMENT_KIND_IMAGE,
    ELEMENT_KIND_TEXT, MAX_NODES, NONE_INDEX, STYLE_FLAG_OVERLAY_PORTAL, UTF8_CAPACITY_BYTES,
};
use crate::abi_m13::{
    validate_fx_descriptors, validate_inner_shadows, validate_light_occluders,
    validate_light_occluders_for_nodes, validate_light_scenes, validate_light_sources,
    validate_m13_buffers_disjoint, validate_node_effect_m13_entries, GpuFxDescriptor, InnerShadow,
    LightOccluder, LightSceneDesc, LightSource,
};
use crate::abi_m4b::{
    validate_icon_node, validate_ripples, validate_ripples_for_nodes, RippleEffect,
    ELEMENT_KIND_ICON,
};
use crate::abi_m5a::{
    sanitize_os_text_scale, validate_m5a_buffers_disjoint, validate_node_ext_indices,
    validate_node_exts, validate_rich_text_node, validate_rich_text_spans,
    validate_selection_highlights, validate_selection_highlights_for_nodes, NodeExt, RichTextSpan,
    ELEMENT_KIND_RICH_TEXT,
};
use crate::abi_m5a2::{
    validate_gradients, validate_image_crops, validate_m5a2_buffers_disjoint,
    validate_node_ext_m5a2, GradientSpec, ImageCrop,
};
use crate::abi_m5b1::{
    validate_canvas_commands, validate_canvas_node, validate_canvas_points,
    validate_m5b1_buffers_disjoint, CanvasCommand, CanvasPoint, ELEMENT_KIND_CANVAS,
};
use crate::abi_m6c::{
    validate_extra_shadows, validate_m6c_buffers_disjoint, validate_node_effect_entries,
    validate_node_effect_indices, validate_node_effects, ExtraShadow, NodeEffectExt,
};
use crate::abi_m7a::{validate_m7a_buffers_disjoint, validate_node_layout_exts, NodeLayoutExt};
use crate::abi_visual::validate_visual_effects;

struct ValidatedSideTables<'a> {
    visual_effects: &'a [crate::abi_visual::VisualEffect],
    ripples: &'a [RippleEffect],
    node_exts: &'a [NodeExt],
    rich_text_spans: &'a [RichTextSpan],
    selection_highlights: &'a [crate::abi_m5a::SelectionHighlight],
    node_ext_indices: &'a [u16],
    image_crops: &'a [ImageCrop],
    gradients: &'a [GradientSpec],
    canvas_commands: &'a [CanvasCommand],
    canvas_points: &'a [CanvasPoint],
    node_effect_indices: &'a [u16],
    node_effects: &'a [NodeEffectExt],
    extra_shadows: &'a [ExtraShadow],
    node_layout_exts: &'a [NodeLayoutExt],
    fx_descriptors: &'a [GpuFxDescriptor],
    inner_shadows: &'a [InnerShadow],
    light_scenes: &'a [LightSceneDesc],
    light_sources: &'a [LightSource],
    light_occluders: &'a [LightOccluder],
}

/// Validates a raw FFI [`FramePacket`] pointer in linear `O(N)` time with zero heap allocations.
///
/// # Safety
/// If `packet` is non-null and its sub-pointers are non-null, the caller must guarantee that the
/// memory spans `[nodes .. nodes + node_count]`, `[layout_boxes_out .. + node_count]`, and all
/// side-table slices remain valid and exclusively writable (`layout_boxes_out`) for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::NullPointer`], [`RaviaStatus::InvalidArgument`],
/// [`RaviaStatus::InvalidPacket`], or [`RaviaStatus::InvalidUtf8`] if validation fails.
#[allow(clippy::too_many_lines)]
pub unsafe fn validate_frame_packet<'a>(
    packet: *const FramePacket,
) -> Result<ValidatedFramePacket<'a>, RaviaStatus> {
    if packet.is_null() || !(packet as usize).is_multiple_of(align_of::<FramePacket>()) {
        return Err(RaviaStatus::NullPointer);
    }

    // SAFETY: Non-null and aligned pointer checked immediately above; caller guarantees lifetime `'a`.
    let raw = unsafe { &*packet };
    let (os_text_scale, node_count, utf8_count, utf8_bytes) =
        unsafe { validate_packet_header(raw)? };

    // Validate all side-tables before the `node_count == 0` early return.
    // SAFETY: Caller upholds lifetime `'a` for all side-table slices.
    let tables = unsafe { validate_side_tables(raw, node_count, utf8_bytes)? };

    if node_count == 0 {
        if !tables.ripples.is_empty()
            || !tables.selection_highlights.is_empty()
            || !tables.light_scenes.is_empty()
            || !tables.light_occluders.is_empty()
        {
            return Err(RaviaStatus::InvalidPacket);
        }
        return Ok(ValidatedFramePacket {
            nodes: &[],
            layout_boxes_out: &mut [],
            utf8_bytes,
            visual_effects: tables.visual_effects,
            ripples: tables.ripples,
            node_ext_indices: tables.node_ext_indices,
            node_exts: tables.node_exts,
            rich_text_spans: tables.rich_text_spans,
            selection_highlights: tables.selection_highlights,
            image_crops: tables.image_crops,
            gradients: tables.gradients,
            canvas_commands: tables.canvas_commands,
            canvas_points: tables.canvas_points,
            node_effect_indices: tables.node_effect_indices,
            node_effects: tables.node_effects,
            extra_shadows: tables.extra_shadows,
            node_layout_exts: tables.node_layout_exts,
            fx_descriptors: tables.fx_descriptors,
            inner_shadows: tables.inner_shadows,
            light_scenes: tables.light_scenes,
            light_sources: tables.light_sources,
            light_occluders: tables.light_occluders,
            root_node_index: NONE_INDEX,
            logical_width: raw.logical_width,
            logical_height: raw.logical_height,
            dpi_scale: raw.dpi_scale,
            frame_flags: raw.frame_flags,
            capability_mask: raw.capability_mask,
            os_text_scale,
        });
    }

    if raw.nodes.is_null()
        || !(raw.nodes as usize).is_multiple_of(align_of::<ElementNode>())
        || raw.layout_boxes_out.is_null()
        || !(raw.layout_boxes_out as usize).is_multiple_of(align_of::<LayoutBox>())
    {
        return Err(RaviaStatus::NullPointer);
    }

    if (raw.root_node_index as usize) >= node_count {
        return Err(RaviaStatus::InvalidPacket);
    }

    // Verify byte-range disjointness before creating `&mut [LayoutBox]` to prevent aliasing UB.
    validate_packet_buffers_disjoint(raw, node_count, utf8_count, &tables)?;

    // SAFETY: Non-null, aligned, disjoint pointers checked above; caller grants exclusive writeback.
    let nodes = unsafe { std::slice::from_raw_parts(raw.nodes, node_count) };
    // SAFETY: Non-null, aligned, disjoint writeback pointer checked above; caller grants exclusive access.
    let layout_boxes_out =
        unsafe { std::slice::from_raw_parts_mut(raw.layout_boxes_out, node_count) };

    validate_scene_tree(nodes, utf8_bytes, &tables, raw.root_node_index)?;
    validate_selection_highlights_for_nodes(tables.selection_highlights, nodes, utf8_bytes)?;
    validate_light_occluders_for_nodes(tables.light_occluders, node_count)?;

    Ok(ValidatedFramePacket {
        nodes,
        layout_boxes_out,
        utf8_bytes,
        visual_effects: tables.visual_effects,
        ripples: tables.ripples,
        node_ext_indices: tables.node_ext_indices,
        node_exts: tables.node_exts,
        rich_text_spans: tables.rich_text_spans,
        selection_highlights: tables.selection_highlights,
        image_crops: tables.image_crops,
        gradients: tables.gradients,
        canvas_commands: tables.canvas_commands,
        canvas_points: tables.canvas_points,
        node_effect_indices: tables.node_effect_indices,
        node_effects: tables.node_effects,
        extra_shadows: tables.extra_shadows,
        node_layout_exts: tables.node_layout_exts,
        fx_descriptors: tables.fx_descriptors,
        inner_shadows: tables.inner_shadows,
        light_scenes: tables.light_scenes,
        light_sources: tables.light_sources,
        light_occluders: tables.light_occluders,
        root_node_index: raw.root_node_index,
        logical_width: raw.logical_width,
        logical_height: raw.logical_height,
        dpi_scale: raw.dpi_scale,
        frame_flags: raw.frame_flags,
        capability_mask: raw.capability_mask,
        os_text_scale,
    })
}

unsafe fn validate_packet_header<'a>(
    raw: &FramePacket,
) -> Result<(f32, usize, usize, &'a [u8]), RaviaStatus> {
    if !raw.logical_width.is_finite()
        || raw.logical_width < 0.0
        || !raw.logical_height.is_finite()
        || raw.logical_height < 0.0
        || !raw.dpi_scale.is_finite()
        || raw.dpi_scale <= 0.0
    {
        return Err(RaviaStatus::InvalidArgument);
    }

    let os_text_scale = sanitize_os_text_scale(raw.os_text_scale)?;
    let node_count = raw.node_count as usize;
    let utf8_count = raw.utf8_byte_count as usize;
    if node_count > MAX_NODES || utf8_count > UTF8_CAPACITY_BYTES {
        return Err(RaviaStatus::InvalidPacket);
    }

    let utf8_bytes = if utf8_count == 0 {
        &[]
    } else {
        if raw.utf8_bytes.is_null() {
            return Err(RaviaStatus::NullPointer);
        }
        // SAFETY: Non-null pointer and caller guarantees `utf8_count` readable bytes for `'a`.
        unsafe { std::slice::from_raw_parts(raw.utf8_bytes, utf8_count) }
    };

    Ok((os_text_scale, node_count, utf8_count, utf8_bytes))
}

fn validate_packet_buffers_disjoint(
    raw: &FramePacket,
    node_count: usize,
    utf8_count: usize,
    tables: &ValidatedSideTables<'_>,
) -> Result<(), RaviaStatus> {
    let nodes_bytes = node_count
        .checked_mul(size_of::<ElementNode>())
        .ok_or(RaviaStatus::InvalidPacket)?;
    let layout_bytes = node_count
        .checked_mul(size_of::<LayoutBox>())
        .ok_or(RaviaStatus::InvalidPacket)?;
    let layout_addr = raw.layout_boxes_out as usize;
    if ranges_overlap_or_wrap(layout_addr, layout_bytes, raw.nodes as usize, nodes_bytes) {
        return Err(RaviaStatus::InvalidPacket);
    }
    if utf8_count > 0
        && ranges_overlap_or_wrap(
            layout_addr,
            layout_bytes,
            raw.utf8_bytes as usize,
            utf8_count,
        )
    {
        return Err(RaviaStatus::InvalidPacket);
    }
    if !tables.visual_effects.is_empty() {
        let fx_bytes = tables
            .visual_effects
            .len()
            .checked_mul(size_of::<crate::abi_visual::VisualEffect>())
            .ok_or(RaviaStatus::InvalidPacket)?;
        if ranges_overlap_or_wrap(
            layout_addr,
            layout_bytes,
            raw.visual_effects as usize,
            fx_bytes,
        ) {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    validate_ripples_for_nodes(
        tables.ripples,
        raw.ripples,
        layout_addr,
        layout_bytes,
        node_count,
    )?;
    validate_m5a_buffers_disjoint(
        raw,
        layout_addr,
        layout_bytes,
        tables.node_ext_indices.len(),
        tables.node_exts.len(),
        tables.rich_text_spans.len(),
        tables.selection_highlights.len(),
    )?;
    validate_m5a2_buffers_disjoint(
        raw,
        layout_addr,
        layout_bytes,
        tables.image_crops.len(),
        tables.gradients.len(),
    )?;
    validate_m5b1_buffers_disjoint(
        raw,
        layout_addr,
        layout_bytes,
        tables.canvas_commands.len(),
        tables.canvas_points.len(),
    )?;
    validate_m6c_buffers_disjoint(
        raw,
        layout_addr,
        layout_bytes,
        tables.node_effect_indices.len(),
        tables.node_effects.len(),
        tables.extra_shadows.len(),
    )?;
    validate_m7a_buffers_disjoint(
        raw,
        layout_addr,
        layout_bytes,
        tables.node_layout_exts.len(),
    )?;
    validate_m13_buffers_disjoint(
        raw,
        layout_addr,
        layout_bytes,
        [
            tables.fx_descriptors.len(),
            tables.inner_shadows.len(),
            tables.light_scenes.len(),
            tables.light_sources.len(),
            tables.light_occluders.len(),
        ],
    )
}

pub const fn ranges_overlap_or_wrap(
    a_start: usize,
    a_len: usize,
    b_start: usize,
    b_len: usize,
) -> bool {
    let (Some(a_end), Some(b_end)) = (a_start.checked_add(a_len), b_start.checked_add(b_len))
    else {
        return true;
    };
    a_start < b_end && b_start < a_end
}

#[allow(clippy::too_many_lines)]
fn validate_scene_tree(
    nodes: &[ElementNode],
    utf8_bytes: &[u8],
    tables: &ValidatedSideTables<'_>,
    root_node_index: u32,
) -> Result<(), RaviaStatus> {
    const MAX_TREE_DEPTH: u16 = 128;
    let visual_effect_count = tables.visual_effects.len();
    let node_ext_indices = tables.node_ext_indices;
    let node_exts = tables.node_exts;
    let rich_text_spans = tables.rich_text_spans;
    let image_crop_count = tables.image_crops.len();
    let gradient_count = tables.gradients.len();
    let canvas_commands = tables.canvas_commands;
    let node_effect_indices = tables.node_effect_indices;
    let node_effect_count = tables.node_effects.len();

    let node_count = nodes.len();
    let utf8_count = utf8_bytes.len();
    let mut visited = [0_u64; MAX_NODES / 64];
    let mut visited_count: usize = 0;
    // Pack `(depth << 16) | node_index` into `u32` (`MAX_NODES == 4096`, `MAX_TREE_DEPTH == 128`)
    // so the iterative validation stack stays <= 16 KiB with zero heap allocation.
    let mut stack = [0_u32; MAX_NODES];
    let mut sp: usize = 0;

    if (nodes[root_node_index as usize].style.flags & STYLE_FLAG_OVERLAY_PORTAL) != 0 {
        return Err(RaviaStatus::InvalidPacket);
    }

    stack[sp] = root_node_index & 0xFFFF;
    sp += 1;

    while sp > 0 {
        sp -= 1;
        let packed = stack[sp];
        let idx = (packed & 0xFFFF) as usize;
        let depth = (packed >> 16) as u16;
        if idx >= node_count || depth > MAX_TREE_DEPTH {
            return Err(RaviaStatus::InvalidPacket);
        }
        let word = idx / 64;
        let bit = 1_u64 << (idx % 64);
        if (visited[word] & bit) != 0 {
            return Err(RaviaStatus::InvalidPacket);
        }
        visited[word] |= bit;
        visited_count += 1;

        let node = &nodes[idx];
        let ext_one_based = usize::from(node_ext_indices.get(idx).copied().unwrap_or(0));
        if ext_one_based > node_exts.len() {
            return Err(RaviaStatus::InvalidPacket);
        }
        let fx_one_based = usize::from(node_effect_indices.get(idx).copied().unwrap_or(0));
        if fx_one_based > node_effect_count {
            return Err(RaviaStatus::InvalidPacket);
        }
        let ext = if ext_one_based > 0 {
            let ext_ref = &node_exts[ext_one_based - 1];
            validate_node_ext_m5a2(ext_ref, image_crop_count, gradient_count)?;
            Some(ext_ref)
        } else {
            None
        };

        if node.kind > ELEMENT_KIND_CANVAS
            || node.style.overflow > 2
            || node.style.overflow_y > 3
            || node.style.overlay_placement > 11
            || (node.style.visual_effect_index() as usize) > visual_effect_count
        {
            return Err(RaviaStatus::InvalidPacket);
        }
        if node.overlay_anchor_index != NONE_INDEX
            && ((node.overlay_anchor_index as usize) >= node_count
                || node.overlay_anchor_index as usize == idx)
        {
            return Err(RaviaStatus::InvalidPacket);
        }
        if node.kind == ELEMENT_KIND_TEXT {
            if node.first_child_index != NONE_INDEX {
                return Err(RaviaStatus::InvalidPacket);
            }
            if node.text_utf8_length > 0 {
                let start = node.text_utf8_offset as usize;
                let len = node.text_utf8_length as usize;
                let end = start.checked_add(len).ok_or(RaviaStatus::InvalidPacket)?;
                if end > utf8_count {
                    return Err(RaviaStatus::InvalidPacket);
                }
                if std::str::from_utf8(&utf8_bytes[start..end]).is_err() {
                    return Err(RaviaStatus::InvalidUtf8);
                }
            }
        } else if node.kind == ELEMENT_KIND_RICH_TEXT {
            validate_rich_text_node(node, utf8_bytes, ext, rich_text_spans)?;
        } else if node.kind == ELEMENT_KIND_ICON {
            validate_icon_node(node, utf8_bytes)?;
        } else if node.kind == ELEMENT_KIND_CANVAS {
            validate_canvas_node(node, ext, canvas_commands)?;
        } else if node.kind == ELEMENT_KIND_IMAGE && node.first_child_index != NONE_INDEX {
            return Err(RaviaStatus::InvalidPacket);
        }

        let mut child = node.first_child_index;
        let mut seen_children = 0_usize;
        let next_depth = depth.saturating_add(1);
        while child != NONE_INDEX {
            if (child as usize) >= node_count
                || seen_children >= node_count
                || sp >= MAX_NODES
                || next_depth > MAX_TREE_DEPTH
            {
                return Err(RaviaStatus::InvalidPacket);
            }
            stack[sp] = (u32::from(next_depth) << 16) | (child & 0xFFFF);
            sp += 1;
            seen_children += 1;
            child = nodes[child as usize].next_sibling_index;
        }
        if seen_children != node.child_count as usize {
            return Err(RaviaStatus::InvalidPacket);
        }
    }

    // Reject disconnected/orphan subgraphs so `layout.rs` never sees unvalidated sibling cycles.
    if visited_count != node_count {
        return Err(RaviaStatus::InvalidPacket);
    }

    Ok(())
}

unsafe fn validate_side_tables<'a>(
    raw: &FramePacket,
    node_count: usize,
    utf8_bytes: &[u8],
) -> Result<ValidatedSideTables<'a>, RaviaStatus> {
    // SAFETY: Caller guarantees every non-null side-table pointer remains valid for `'a`.
    let visual_effects =
        unsafe { validate_visual_effects(raw.visual_effects, raw.visual_effect_count)? };
    let ripples = unsafe { validate_ripples(raw.ripples, raw.ripple_count)? };
    let node_exts = unsafe { validate_node_exts(raw.node_exts, raw.node_ext_count)? };
    let rich_text_spans =
        unsafe { validate_rich_text_spans(raw.rich_text_spans, raw.rich_text_span_count)? };
    let selection_highlights = unsafe {
        validate_selection_highlights(raw.selection_highlights, raw.selection_highlight_count)?
    };
    let node_ext_indices =
        unsafe { validate_node_ext_indices(raw.node_ext_indices, node_count, node_exts.len())? };
    let image_crops = unsafe { validate_image_crops(raw.image_crops, raw.image_crop_count)? };
    let gradients = unsafe { validate_gradients(raw.gradients, raw.gradient_count)? };
    let canvas_points =
        unsafe { validate_canvas_points(raw.canvas_points, raw.canvas_point_count)? };
    let canvas_commands = unsafe {
        validate_canvas_commands(
            raw.canvas_commands,
            raw.canvas_command_count,
            canvas_points,
            utf8_bytes,
            gradients.len(),
        )?
    };
    let node_effects = unsafe { validate_node_effects(raw.node_effects, raw.node_effect_count)? };
    let extra_shadows =
        unsafe { validate_extra_shadows(raw.extra_shadows, raw.extra_shadow_count)? };
    validate_node_effect_entries(node_effects, extra_shadows.len())?;
    let node_effect_indices = unsafe {
        validate_node_effect_indices(raw.node_effect_indices, node_count, node_effects.len())?
    };
    let node_layout_exts = unsafe { validate_node_layout_exts(raw.node_layout_exts, node_count)? };
    let fx_descriptors =
        unsafe { validate_fx_descriptors(raw.fx_descriptors, raw.fx_descriptor_count)? };
    let inner_shadows =
        unsafe { validate_inner_shadows(raw.inner_shadows, raw.inner_shadow_count)? };
    let light_sources =
        unsafe { validate_light_sources(raw.light_sources, raw.light_source_count)? };
    let light_occluders =
        unsafe { validate_light_occluders(raw.light_occluders, raw.light_occluder_count)? };
    let light_scenes = unsafe {
        validate_light_scenes(
            raw.light_scenes,
            raw.light_scene_count,
            light_sources.len(),
            light_occluders.len(),
        )?
    };
    validate_node_effect_m13_entries(
        node_effects,
        fx_descriptors.len(),
        inner_shadows.len(),
        light_scenes.len(),
    )?;
    Ok(ValidatedSideTables {
        visual_effects,
        ripples,
        node_exts,
        rich_text_spans,
        selection_highlights,
        node_ext_indices,
        image_crops,
        gradients,
        canvas_commands,
        canvas_points,
        node_effect_indices,
        node_effects,
        extra_shadows,
        node_layout_exts,
        fx_descriptors,
        inner_shadows,
        light_scenes,
        light_sources,
        light_occluders,
    })
}
