//! Borrowed extended/rich text layout request shared across frame contracts, layout measurement,
//! typography shaping, hit-testing, and rendering.

use crate::abi::ColorToken;
use crate::abi_m5a::{NodeExt, RichTextSpan};

/// Complete extended/rich text layout request shared across measure, paint, hit-test, and selection.
#[allow(clippy::struct_excessive_bools)]
#[derive(Copy, Clone, Debug)]
pub struct ExtTextRequest<'a> {
    /// Base logical font size in points.
    pub font_size: f32,
    /// Base logical line height (`<= 0` => auto `ceil(eff_size * 1.35)`).
    pub line_height: f32,
    /// Base CSS font weight (`100..=900`).
    pub font_weight: u16,
    /// Base foreground text color token.
    pub text_color: ColorToken,
    /// Disable wrapping (`Wrap::None`).
    pub no_wrap: bool,
    /// Single-line ellipsis truncation (`StyleFlags.TextEllipsis` or `NodeExt.TextOverflow::Ellipsis`).
    pub ellipsis: bool,
    /// Optional extended node descriptor (`None` => defaults).
    pub ext: Option<&'a NodeExt>,
    /// Optional contiguous [`RichTextSpan`] slice for `<RichText>` nodes.
    pub spans: &'a [RichTextSpan],
    /// Optional max logical wrap/clip width.
    pub max_width_logical: Option<f32>,
    /// Per-window DPI scale factor.
    pub dpi_scale: f32,
    /// Sanitized OS accessibility text scale multiplier (`[0.5, 4.0]`).
    pub os_text_scale: f32,
    /// Explicit node `TextDirection` (`0` Inherit, `1` Ltr, `2` Rtl, `3` Auto).
    pub text_direction: u8,
    /// Resolved ambient RTL direction inherited from ancestor containers / root frame.
    pub ambient_rtl: bool,
    /// `true` when `TextAlign::Start`/`End` represent physical Left/Right (`text-left`/`text-right`).
    pub is_text_align_physical: bool,
}
