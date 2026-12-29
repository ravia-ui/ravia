//! Pointer, count, alignment and alias guards of [`validate_frame_packet`], applied to every table a
//! packet can carry, plus header and scene-tree rejections.

use std::mem::align_of;
use std::ptr::{null, null_mut};

use crate::abi::{
    validate_frame_packet, ElementNode, FramePacket, LayoutBox, RaviaStatus, ELEMENT_KIND_IMAGE,
    ELEMENT_KIND_TEXT, MAX_NODES, NONE_INDEX, UTF8_CAPACITY_BYTES,
};
use crate::abi_m13::{
    GpuFxDescriptor, InnerShadow, LightOccluder, LightSceneDesc, LightSource, MAX_FX_DESCRIPTORS,
    MAX_INNER_SHADOWS, MAX_LIGHT_OCCLUDERS, MAX_LIGHT_SCENES, MAX_LIGHT_SOURCES,
};
use crate::abi_m4b::{RippleEffect, MAX_RIPPLES};
use crate::abi_m5a::{
    NodeExt, RichTextSpan, SelectionHighlight, ELEMENT_KIND_RICH_TEXT, MAX_NODE_EXTS,
    MAX_RICH_TEXT_SPANS, MAX_SELECTION_HIGHLIGHTS, NODE_EXT_FLAG_HAS_CUSTOM_ASPECT_RATIO,
};
use crate::abi_m5a2::{
    GradientSpec, ImageCrop, GRADIENT_KIND_LINEAR, MAX_GRADIENTS, MAX_IMAGE_CROPS,
};
use crate::abi_m5b1::{
    CanvasCommand, CanvasPoint, CANVAS_OP_RECT, MAX_CANVAS_COMMANDS, MAX_CANVAS_POINTS,
};
use crate::abi_m6c::{ExtraShadow, NodeEffectExt, MAX_EXTRA_SHADOWS, MAX_NODE_EFFECTS};
use crate::abi_m7a::NodeLayoutExt;
use crate::abi_validate::ranges_overlap_or_wrap;
use crate::abi_visual::{VisualEffect, MAX_VISUAL_EFFECTS};
use crate::tests_support::{default_style, literal_color, make_node};

fn status(packet: &FramePacket) -> Option<RaviaStatus> {
    // SAFETY: Every packet in this module points at live test buffers or must be rejected before use.
    unsafe { validate_frame_packet(&raw const *packet) }.err()
}

fn packet(nodes: &[ElementNode], boxes: &mut [LayoutBox]) -> FramePacket {
    FramePacket {
        nodes: nodes.as_ptr(),
        layout_boxes_out: boxes.as_mut_ptr(),
        node_count: nodes.len() as u32,
        root_node_index: 0,
        logical_width: 100.0,
        logical_height: 80.0,
        ..FramePacket::empty()
    }
}

/// Runs the four pointer guards for one counted table. `$bind` stores a pointer and a count.
macro_rules! assert_table_guards {
    ($ty:ty, $max:expr, $valid:expr, $bind:expr) => {{
        let name = stringify!($ty);
        let bind: fn(&mut FramePacket, *const $ty, u32) = $bind;
        let nodes = [make_node(0, default_style())];
        let mut boxes = [LayoutBox::default()];
        // One extra entry leaves room to shift the pointer by a byte.
        let entries: [$ty; 2] = [$valid; 2];

        let mut pkt = packet(&nodes, &mut boxes);
        bind(&mut pkt, entries.as_ptr(), 1);
        assert_eq!(status(&pkt), None, "{name}: valid table");

        bind(&mut pkt, null(), 1);
        assert_eq!(status(&pkt), Some(RaviaStatus::NullPointer), "{name}: null");

        assert!(align_of::<$ty>() > 1);
        bind(&mut pkt, entries.as_ptr().wrapping_byte_add(1), 1);
        assert_eq!(
            status(&pkt),
            Some(RaviaStatus::NullPointer),
            "{name}: misaligned"
        );

        bind(&mut pkt, entries.as_ptr(), $max as u32 + 1);
        assert_eq!(
            status(&pkt),
            Some(RaviaStatus::InvalidPacket),
            "{name}: over capacity"
        );

        // The table content stays valid here, so only the alias guard can reject the packet.
        let mut shared: [$ty; 4] = [$valid; 4];
        let shared_ptr = shared.as_mut_ptr();
        bind(&mut pkt, shared_ptr.cast_const(), 1);
        pkt.layout_boxes_out = shared_ptr.cast::<LayoutBox>();
        assert_eq!(
            status(&pkt),
            Some(RaviaStatus::InvalidPacket),
            "{name}: aliases the layout writeback"
        );
    }};
}

const fn ripple() -> RippleEffect {
    RippleEffect {
        target_node_index: 0,
        origin_u: 0.5,
        origin_v: 0.5,
        radius_pt: 4.0,
        softness_pt: 1.0,
        alpha: 0.5,
        color: literal_color(0xFFFF_FFFF),
    }
}

fn gradient() -> GradientSpec {
    GradientSpec {
        kind: GRADIENT_KIND_LINEAR,
        stop_count: 2,
        ..GradientSpec::default()
    }
}

#[test]
fn every_counted_table_rejects_null_misaligned_oversized_and_aliased_pointers() {
    assert_table_guards!(
        VisualEffect,
        MAX_VISUAL_EFFECTS,
        VisualEffect::default(),
        |p, t, n| {
            p.visual_effects = t;
            p.visual_effect_count = n;
        }
    );
    assert_table_guards!(RippleEffect, MAX_RIPPLES, ripple(), |p, t, n| {
        p.ripples = t;
        p.ripple_count = n;
    });
    assert_table_guards!(
        RichTextSpan,
        MAX_RICH_TEXT_SPANS,
        RichTextSpan::default(),
        |p, t, n| {
            p.rich_text_spans = t;
            p.rich_text_span_count = n;
        }
    );
    assert_table_guards!(
        ImageCrop,
        MAX_IMAGE_CROPS,
        ImageCrop::default(),
        |p, t, n| {
            p.image_crops = t;
            p.image_crop_count = n;
        }
    );
    assert_table_guards!(GradientSpec, MAX_GRADIENTS, gradient(), |p, t, n| {
        p.gradients = t;
        p.gradient_count = n;
    });
    assert_table_guards!(
        CanvasPoint,
        MAX_CANVAS_POINTS,
        CanvasPoint::default(),
        |p, t, n| {
            p.canvas_points = t;
            p.canvas_point_count = n;
        }
    );
    assert_table_guards!(
        CanvasCommand,
        MAX_CANVAS_COMMANDS,
        CanvasCommand {
            op: CANVAS_OP_RECT,
            ..CanvasCommand::default()
        },
        |p, t, n| {
            p.canvas_commands = t;
            p.canvas_command_count = n;
        }
    );
    assert_table_guards!(
        ExtraShadow,
        MAX_EXTRA_SHADOWS,
        ExtraShadow::default(),
        |p, t, n| {
            p.extra_shadows = t;
            p.extra_shadow_count = n;
        }
    );
}

#[test]
fn every_m13_table_rejects_null_misaligned_oversized_and_aliased_pointers() {
    assert_table_guards!(
        GpuFxDescriptor,
        MAX_FX_DESCRIPTORS,
        GpuFxDescriptor::default(),
        |p, t, n| {
            p.fx_descriptors = t;
            p.fx_descriptor_count = n;
        }
    );
    assert_table_guards!(
        InnerShadow,
        MAX_INNER_SHADOWS,
        InnerShadow::default(),
        |p, t, n| {
            p.inner_shadows = t;
            p.inner_shadow_count = n;
        }
    );
    assert_table_guards!(
        LightSceneDesc,
        MAX_LIGHT_SCENES,
        LightSceneDesc::default(),
        |p, t, n| {
            p.light_scenes = t;
            p.light_scene_count = n;
        }
    );
    assert_table_guards!(
        LightSource,
        MAX_LIGHT_SOURCES,
        LightSource::default(),
        |p, t, n| {
            p.light_sources = t;
            p.light_source_count = n;
        }
    );
    assert_table_guards!(
        LightOccluder,
        MAX_LIGHT_OCCLUDERS,
        LightOccluder::default(),
        |p, t, n| {
            p.light_occluders = t;
            p.light_occluder_count = n;
        }
    );
}

#[test]
fn indexed_tables_reject_null_misaligned_oversized_and_aliased_pointers() {
    static ZERO_INDICES: [u16; 1] = [0];
    assert_table_guards!(NodeExt, MAX_NODE_EXTS, NodeExt::default(), |p, t, n| {
        p.node_ext_indices = ZERO_INDICES.as_ptr();
        p.node_exts = t;
        p.node_ext_count = n;
    });
    assert_table_guards!(
        NodeEffectExt,
        MAX_NODE_EFFECTS,
        NodeEffectExt::default(),
        |p, t, n| {
            p.node_effect_indices = ZERO_INDICES.as_ptr();
            p.node_effects = t;
            p.node_effect_count = n;
        }
    );

    // Index arrays carry no count of their own: one entry per node, required once the table has entries.
    let nodes = [make_node(0, default_style())];
    let mut boxes = [LayoutBox::default()];
    let indices = [0_u16; 2];
    let exts = [NodeExt::default()];
    let effects = [NodeEffectExt::default()];
    let misaligned = indices.as_ptr().wrapping_byte_add(1);

    let mut pkt = packet(&nodes, &mut boxes);
    pkt.node_exts = exts.as_ptr();
    pkt.node_ext_count = 1;
    assert_eq!(status(&pkt), Some(RaviaStatus::NullPointer));
    pkt.node_ext_indices = misaligned;
    assert_eq!(status(&pkt), Some(RaviaStatus::NullPointer));
    pkt.node_ext_indices = indices.as_ptr();
    assert_eq!(status(&pkt), None);

    pkt.node_effects = effects.as_ptr();
    pkt.node_effect_count = 1;
    assert_eq!(status(&pkt), Some(RaviaStatus::NullPointer));
    pkt.node_effect_indices = misaligned;
    assert_eq!(status(&pkt), Some(RaviaStatus::NullPointer));
    pkt.node_effect_indices = indices.as_ptr();
    assert_eq!(status(&pkt), None);

    // Indices that point past their table are rejected.
    let past_end = [2_u16];
    pkt.node_ext_indices = past_end.as_ptr();
    assert_eq!(status(&pkt), Some(RaviaStatus::InvalidPacket));
    pkt.node_ext_indices = indices.as_ptr();
    pkt.node_effect_indices = past_end.as_ptr();
    assert_eq!(status(&pkt), Some(RaviaStatus::InvalidPacket));

    // An index array inside the writeback buffer is rejected for each of the three per-node arrays.
    for table in 0..3 {
        let layout = boxes.as_mut_ptr();
        let mut aliased = packet(&nodes, &mut boxes);
        match table {
            0 => aliased.node_ext_indices = layout.cast::<u16>().cast_const(),
            1 => aliased.node_effect_indices = layout.cast::<u16>().cast_const(),
            _ => aliased.node_layout_exts = layout.cast::<NodeLayoutExt>().cast_const(),
        }
        assert_eq!(
            status(&aliased),
            Some(RaviaStatus::InvalidPacket),
            "per-node array {table}"
        );
    }
}

#[test]
fn selection_highlights_reject_bad_pointers_targets_and_ranges() {
    let text = *b"abcd\xff";
    let mut node = make_node(ELEMENT_KIND_TEXT, default_style());
    node.text_utf8_length = 4;
    let nodes = [node];
    let mut boxes = [LayoutBox::default()];
    let highlight = |target_node_index, start_byte, end_byte| SelectionHighlight {
        target_node_index,
        start_byte,
        end_byte,
        color: literal_color(0xFFFF_FFFF),
        reserved: 0,
    };
    let base = FramePacket {
        utf8_bytes: text.as_ptr(),
        utf8_byte_count: text.len() as u32,
        ..packet(&nodes, &mut boxes)
    };
    let check = |table: &[SelectionHighlight], count: usize| {
        status(&FramePacket {
            selection_highlights: table.as_ptr(),
            selection_highlight_count: count as u32,
            ..base
        })
    };

    assert_eq!(check(&[highlight(0, 1, 3)], 1), None);
    for (bad, expected) in [
        (highlight(1, 0, 1), RaviaStatus::InvalidPacket),
        (highlight(0, 3, 1), RaviaStatus::InvalidPacket),
        (highlight(0, 0, 5), RaviaStatus::InvalidPacket),
    ] {
        assert_eq!(check(&[bad], 1), Some(expected), "{bad:?}");
    }
    assert_eq!(
        check(&[highlight(0, 0, 1)], MAX_SELECTION_HIGHLIGHTS + 1),
        Some(RaviaStatus::InvalidPacket)
    );
    let table = [highlight(0, 0, 1); 2];
    for bad in [null(), table.as_ptr().wrapping_byte_add(1)] {
        let pkt = FramePacket {
            selection_highlights: bad,
            selection_highlight_count: 1,
            ..base
        };
        assert_eq!(status(&pkt), Some(RaviaStatus::NullPointer));
    }

    // A container's text range is not checked by the tree walk, so the highlight must check it.
    let mut container = make_node(0, default_style());
    container.text_utf8_offset = 3;
    container.text_utf8_length = 2;
    let containers = [container];
    let mut pkt = FramePacket {
        nodes: containers.as_ptr(),
        selection_highlights: table.as_ptr(),
        selection_highlight_count: 1,
        ..base
    };
    assert_eq!(status(&pkt), Some(RaviaStatus::InvalidUtf8));
    pkt.utf8_byte_count = 4;
    assert_eq!(status(&pkt), Some(RaviaStatus::InvalidPacket));

    let mut shared = [highlight(0, 0, 1); 4];
    let shared_ptr = shared.as_mut_ptr();
    pkt = FramePacket {
        selection_highlights: shared_ptr.cast_const(),
        selection_highlight_count: 1,
        layout_boxes_out: shared_ptr.cast::<LayoutBox>(),
        ..base
    };
    assert_eq!(status(&pkt), Some(RaviaStatus::InvalidPacket));
}

#[test]
fn header_rejects_bad_dimensions_counts_and_required_pointers() {
    let nodes = [make_node(0, default_style()); 2];
    let mut boxes = [LayoutBox::default(); 2];
    let mut good = packet(&nodes, &mut boxes);
    good.node_count = 1;
    assert_eq!(status(&good), None);

    let bad_scalars: [fn(&mut FramePacket); 6] = [
        |p| p.logical_width = f32::NAN,
        |p| p.logical_width = -1.0,
        |p| p.logical_height = f32::INFINITY,
        |p| p.logical_height = -1.0,
        |p| p.dpi_scale = 0.0,
        |p| p.os_text_scale = f32::NAN,
    ];
    for (index, spoil) in bad_scalars.into_iter().enumerate() {
        let mut pkt = good;
        spoil(&mut pkt);
        assert_eq!(status(&pkt), Some(RaviaStatus::InvalidArgument), "{index}");
    }

    let bad_ranges: [fn(&mut FramePacket); 3] = [
        |p| p.node_count = MAX_NODES as u32 + 1,
        |p| p.utf8_byte_count = UTF8_CAPACITY_BYTES as u32 + 1,
        |p| p.root_node_index = 1,
    ];
    for (index, spoil) in bad_ranges.into_iter().enumerate() {
        let mut pkt = good;
        spoil(&mut pkt);
        assert_eq!(status(&pkt), Some(RaviaStatus::InvalidPacket), "{index}");
    }

    let bad_pointers: [fn(&mut FramePacket); 5] = [
        |p| p.nodes = null(),
        |p| p.nodes = p.nodes.wrapping_byte_add(1),
        |p| p.layout_boxes_out = null_mut(),
        |p| p.layout_boxes_out = p.layout_boxes_out.wrapping_byte_add(1),
        |p| p.utf8_byte_count = 4,
    ];
    for (index, spoil) in bad_pointers.into_iter().enumerate() {
        let mut pkt = good;
        spoil(&mut pkt);
        assert_eq!(status(&pkt), Some(RaviaStatus::NullPointer), "{index}");
    }
    assert_eq!(
        // SAFETY: A misaligned packet pointer is rejected before it is read.
        unsafe { validate_frame_packet((&raw const good).wrapping_byte_add(1)) }.err(),
        Some(RaviaStatus::NullPointer)
    );

    // UTF-8 bytes inside the writeback buffer.
    let mut aliased = good;
    aliased.utf8_bytes = aliased.layout_boxes_out.cast::<u8>().cast_const();
    aliased.utf8_byte_count = 4;
    assert_eq!(status(&aliased), Some(RaviaStatus::InvalidPacket));
}

#[test]
fn byte_ranges_that_touch_are_disjoint_and_wrapping_ranges_overlap() {
    assert!(!ranges_overlap_or_wrap(0, 16, 16, 16));
    assert!(!ranges_overlap_or_wrap(16, 16, 0, 16));
    assert!(ranges_overlap_or_wrap(0, 17, 16, 16));
    assert!(ranges_overlap_or_wrap(16, 1, 0, 64));
    assert!(ranges_overlap_or_wrap(usize::MAX - 7, 16, 0, 1));
    assert!(ranges_overlap_or_wrap(0, 1, usize::MAX - 7, 16));
}

#[test]
fn empty_packets_pass_unless_a_node_bound_table_has_entries() {
    let empty = FramePacket::empty();
    // SAFETY: An empty packet carries no pointers.
    let view = unsafe { validate_frame_packet(&raw const empty) }.expect("empty packet");
    assert!(view.nodes.is_empty() && view.layout_boxes_out.is_empty());
    assert_eq!(view.root_node_index, NONE_INDEX);
    assert!((view.dpi_scale - 1.0).abs() < f32::EPSILON);

    // `root_node_index` is ignored without nodes.
    let rootless = FramePacket {
        root_node_index: 7,
        ..FramePacket::empty()
    };
    assert_eq!(status(&rootless), None);

    let ripples = [ripple()];
    let pkt = FramePacket {
        ripples: ripples.as_ptr(),
        ripple_count: 1,
        ..FramePacket::empty()
    };
    assert_eq!(status(&pkt), Some(RaviaStatus::InvalidPacket));
}

#[test]
fn scene_tree_rejects_wrong_child_links_and_leaf_children() {
    let link = |root_kind, first_child, child_count| {
        let mut root = make_node(root_kind, default_style());
        root.first_child_index = first_child;
        root.child_count = child_count;
        let nodes = [root, make_node(0, default_style())];
        let mut boxes = [LayoutBox::default(); 2];
        status(&packet(&nodes, &mut boxes))
    };
    assert_eq!(link(0, 1, 1), None);
    // Child count disagrees with the sibling chain, child index is out of range, node is unreachable.
    for (first_child, child_count) in [(1, 0), (1, 2), (2, 1), (NONE_INDEX, 0)] {
        assert_eq!(
            link(0, first_child, child_count),
            Some(RaviaStatus::InvalidPacket),
            "{first_child} {child_count}"
        );
    }
    for leaf in [
        ELEMENT_KIND_TEXT,
        ELEMENT_KIND_IMAGE,
        ELEMENT_KIND_RICH_TEXT,
        255,
    ] {
        assert_eq!(link(leaf, 1, 1), Some(RaviaStatus::InvalidPacket), "{leaf}");
    }
}

#[test]
fn text_nodes_reject_ranges_outside_the_utf8_slab() {
    let slab = b"abc";
    for kind in [ELEMENT_KIND_TEXT, ELEMENT_KIND_RICH_TEXT] {
        for (offset, length, expected) in [
            (0, 3, None),
            (0, 0, None),
            (1, 3, Some(RaviaStatus::InvalidPacket)),
            (4, 1, Some(RaviaStatus::InvalidPacket)),
        ] {
            let mut node = make_node(kind, default_style());
            node.text_utf8_offset = offset;
            node.text_utf8_length = length;
            let nodes = [node];
            let mut boxes = [LayoutBox::default()];
            let pkt = FramePacket {
                utf8_bytes: slab.as_ptr(),
                utf8_byte_count: slab.len() as u32,
                ..packet(&nodes, &mut boxes)
            };
            assert_eq!(status(&pkt), expected, "kind {kind} {offset}+{length}");
        }
    }
}

#[test]
fn rich_text_spans_must_be_ordered_and_inside_their_table() {
    let slab = b"abcdef";
    let mut node = make_node(ELEMENT_KIND_RICH_TEXT, default_style());
    node.text_utf8_length = slab.len() as u32;
    let nodes = [node];
    let mut boxes = [LayoutBox::default()];
    let indices = [1_u16];
    let span = |byte_start, byte_length| RichTextSpan {
        byte_start,
        byte_length,
        ..RichTextSpan::default()
    };
    let base = packet(&nodes, &mut boxes);
    let check = |spans: [RichTextSpan; 2], rich_span_start, rich_span_count| {
        let exts = [NodeExt {
            rich_span_start,
            rich_span_count,
            ..NodeExt::default()
        }];
        status(&FramePacket {
            utf8_bytes: slab.as_ptr(),
            utf8_byte_count: slab.len() as u32,
            node_ext_indices: indices.as_ptr(),
            node_exts: exts.as_ptr(),
            node_ext_count: 1,
            rich_text_spans: spans.as_ptr(),
            rich_text_span_count: 2,
            ..base
        })
    };
    assert_eq!(check([span(0, 2), span(2, 4)], 0, 2), None);
    let rejected = Some(RaviaStatus::InvalidPacket);
    assert_eq!(check([span(2, 2), span(0, 2)], 0, 2), rejected);
    assert_eq!(check([span(0, 7), span(7, 0)], 0, 1), rejected);
    assert_eq!(check([span(0, 2), span(2, 4)], 1, 2), rejected);
}

#[test]
fn node_ext_aspect_ratio_and_image_crop_values_are_checked() {
    let nodes = [make_node(ELEMENT_KIND_IMAGE, default_style())];
    let mut boxes = [LayoutBox::default()];
    let indices = [1_u16];
    let base = packet(&nodes, &mut boxes);
    let with_ext = |ext: NodeExt| {
        let exts = [ext];
        status(&FramePacket {
            node_ext_indices: indices.as_ptr(),
            node_exts: exts.as_ptr(),
            node_ext_count: 1,
            ..base
        })
    };
    let ratio = |custom_aspect_ratio| NodeExt {
        flags: NODE_EXT_FLAG_HAS_CUSTOM_ASPECT_RATIO,
        custom_aspect_ratio,
        ..NodeExt::default()
    };
    assert_eq!(with_ext(ratio(1.5)), None);
    for bad in [0.0, -1.0, f32::NAN] {
        assert_eq!(with_ext(ratio(bad)), Some(RaviaStatus::InvalidPacket));
    }
    // A crop or gradient index without its flag.
    for visual_ext_index in [1, 1 << 16] {
        let ext = NodeExt {
            visual_ext_index,
            ..NodeExt::default()
        };
        assert_eq!(with_ext(ext), Some(RaviaStatus::InvalidPacket));
    }

    let crops = [ImageCrop {
        zoom: 0.0,
        ..ImageCrop::default()
    }];
    let pkt = FramePacket {
        image_crops: crops.as_ptr(),
        image_crop_count: 1,
        ..base
    };
    assert_eq!(status(&pkt), Some(RaviaStatus::InvalidPacket));
}
