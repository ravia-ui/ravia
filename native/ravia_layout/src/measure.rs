//! Leaf-node measurement helpers bridging `taffy` sizing callbacks to [`TextMetrics`] and
//! intrinsic image aspect ratios.

use ravia_frame::abi::ValidatedFramePacket;
use ravia_frame::abi_m5a::{TEXT_OVERFLOW_ELLIPSIS, TEXT_OVERFLOW_FADE};
use ravia_frame::abi_m7a::TEXT_DIRECTION_INHERIT;
use ravia_frame::ExtTextRequest;
use taffy::prelude::{AvailableSpace, Size};

use crate::metrics::TextMetrics;

/// Per-node text measurement context attached to `taffy` leaf nodes.
#[derive(Copy, Clone, Debug)]
pub(crate) struct NodeTextContext {
    pub node_index: u32,
    pub text_offset: u32,
    pub text_length: u32,
    pub font_size: f32,
    pub line_height: f32,
    pub font_weight: u16,
    pub no_wrap: bool,
    pub ellipsis: bool,
    pub is_rich_text: bool,
}

/// Per-node custom measurement context attached to `taffy` leaf nodes (text or intrinsic image).
#[derive(Copy, Clone, Debug)]
pub(crate) enum NodeMeasureContext {
    Text(NodeTextContext),
    Image {
        natural_width_logical: f32,
        natural_height_logical: f32,
    },
}

/// Measures a `<Text>` or `<RichText>` leaf node via `text_metrics`, applying `no_wrap`,
/// `min-content`, and single-line overflow clamping rules.
pub(crate) fn measure_text_leaf<T: TextMetrics>(
    text_metrics: &mut T,
    node_effective_rtl: &[bool],
    packet: &ValidatedFramePacket<'_>,
    utf8_bytes: &[u8],
    ctx: NodeTextContext,
    known_dims: Size<Option<f32>>,
    avail_space: Size<AvailableSpace>,
) -> Size<f32> {
    let start = ctx.text_offset as usize;
    let end = start.saturating_add(ctx.text_length as usize);
    let text = utf8_bytes
        .get(start..end)
        .and_then(|s| std::str::from_utf8(s).ok())
        .unwrap_or("");

    let is_min_content = !ctx.no_wrap
        && known_dims.width.is_none()
        && matches!(avail_space.width, AvailableSpace::MinContent);
    let constraint_w = if ctx.no_wrap || is_min_content {
        None
    } else {
        known_dims.width.or(match avail_space.width {
            AvailableSpace::Definite(w) => Some(w),
            AvailableSpace::MinContent | AvailableSpace::MaxContent => None,
        })
    };

    let node_idx = ctx.node_index as usize;
    let ext = packet.node_ext(node_idx);
    let layout_ext = packet.node_layout_ext(node_idx);
    let text_direction = layout_ext.map_or(TEXT_DIRECTION_INHERIT, |le| le.text_direction());
    let ambient_rtl = node_effective_rtl.get(node_idx).copied().unwrap_or(false);
    let is_text_align_physical = layout_ext.is_some_and(|le| le.is_text_align_physical());
    let spans = if ctx.is_rich_text {
        ext.map_or(&[][..], |e| packet.rich_spans_for(e))
    } else {
        &[]
    };
    let clamp_overflow = ctx.ellipsis
        || ext.is_some_and(|e| {
            let ov = e.text_overflow();
            ov == TEXT_OVERFLOW_ELLIPSIS || ov == TEXT_OVERFLOW_FADE
        });

    let req = ExtTextRequest {
        font_size: ctx.font_size,
        line_height: ctx.line_height,
        font_weight: ctx.font_weight,
        text_color: packet.nodes[node_idx].style.text_color,
        no_wrap: ctx.no_wrap,
        ellipsis: ctx.ellipsis,
        ext,
        spans,
        max_width_logical: constraint_w,
        dpi_scale: packet.dpi_scale,
        os_text_scale: packet.os_text_scale,
        text_direction,
        ambient_rtl,
        is_text_align_physical,
    };
    let (w, h) = text_metrics.measure(text, req, ctx.is_rich_text, is_min_content);

    let resolved_w = known_dims.width.unwrap_or_else(|| {
        if clamp_overflow && ctx.no_wrap {
            match avail_space.width {
                AvailableSpace::Definite(avail_w) => w.min(avail_w.max(0.0)),
                AvailableSpace::MinContent => 0.0,
                AvailableSpace::MaxContent => w,
            }
        } else {
            w
        }
    });
    Size {
        width: resolved_w,
        height: known_dims.height.unwrap_or(h),
    }
}

/// Measures an intrinsic `<Image>` leaf node preserving natural aspect ratio under definite bounds.
pub(crate) fn measure_intrinsic_image(
    natural_w: f32,
    natural_h: f32,
    known_dims: Size<Option<f32>>,
    avail_space: Size<AvailableSpace>,
) -> Size<f32> {
    if natural_w <= 0.0 || natural_h <= 0.0 {
        return Size {
            width: known_dims.width.unwrap_or(0.0),
            height: known_dims.height.unwrap_or(0.0),
        };
    }

    match (known_dims.width, known_dims.height) {
        (Some(w), Some(h)) => Size {
            width: w,
            height: h,
        },
        (Some(w), None) => Size {
            width: w,
            height: w * (natural_h / natural_w),
        },
        (None, Some(h)) => Size {
            width: h * (natural_w / natural_h),
            height: h,
        },
        (None, None) => {
            let mut w = natural_w;
            let mut h = natural_h;
            if let AvailableSpace::Definite(avail_w) = avail_space.width {
                if avail_w > 0.0 && w > avail_w {
                    let scale = avail_w / w;
                    w = avail_w;
                    h *= scale;
                }
            }
            if let AvailableSpace::Definite(avail_h) = avail_space.height {
                if avail_h > 0.0 && h > avail_h {
                    let scale = avail_h / h;
                    h = avail_h;
                    w *= scale;
                }
            }
            Size {
                width: w,
                height: h,
            }
        }
    }
}
