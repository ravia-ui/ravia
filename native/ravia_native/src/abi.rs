//! Exact `#[repr(C)]` ABI types, compile-time layout assertions, packet validation, and
//! unwind-safe FFI boundary helper shared between C# (`Ravia` / `Ravia.Gpu`) and `ravia_native`.

use std::ffi::c_void;
use std::mem::{align_of, offset_of, size_of};
use std::panic::UnwindSafe;

use crate::abi_m13::{GpuFxDescriptor, InnerShadow, LightOccluder, LightSceneDesc, LightSource};
use crate::abi_m4b::RippleEffect;
use crate::abi_m5a::{NodeExt, RichTextSpan, SelectionHighlight};
use crate::abi_m5a2::{GradientSpec, ImageCrop};
use crate::abi_m5b1::{CanvasCommand, CanvasPoint};
use crate::abi_m6c::{ExtraShadow, NodeEffectExt};
use crate::abi_m7a::{NodeLayoutExt, FRAME_FLAG_DEFAULT_RTL};
pub use crate::abi_validate::validate_frame_packet;
use crate::abi_visual::VisualEffect;

/// Maximum nodes permitted in a single half of `FrameArena`.
pub const MAX_NODES: usize = 4096;

/// Maximum UTF-8 byte capacity in a single half of `FrameArena`.
///
/// Equals `2,097,152 - 1,778,688 = 318,464` bytes after `Nodes`, `LayoutBoxes`, `VisualEffects`,
/// `Ripples`, `NodeExtIndices`, `NodeExts`, `RichTextSpans`, `SelectionHighlights`, `ImageCrops`,
/// `Gradients`, `CanvasCommands`, `CanvasPoints`, `NodeEffectIndices`, `NodeEffects`,
/// `ExtraShadows`, `NodeLayoutExts`, `FxDescriptors`, `InnerShadows`, `LightScenes`,
/// `LightSources`, and `LightOccluders`.
pub const UTF8_CAPACITY_BYTES: usize = 318_464;

/// Sentinel index denoting no child, no sibling, or no root node.
pub const NONE_INDEX: u32 = u32::MAX;

/// Sentinel `ColorToken::palette_index` denoting an inline literal `0xRRGGBBAA` color.
pub const LITERAL_PALETTE_SENTINEL: u16 = 0xFFFF;

/// 7-bit GPU palette tag (`64`, `0x40`) denoting an inline literal `0xRRGGBBAA` color.
///
/// Used in `PrimitiveInstance::packed_colors[0]` and `GpuGradientEntry::packed_stops[0]` so
/// bit 7 of both palette bytes remains free for the 6-bit `rclip_slot`.
pub const GPU_LITERAL_PALETTE_TAG: u32 = 64;

/// Flag bit inside `ColorToken::literal_rgba8` (when `palette_index < 64`) indicating that the low
/// byte (`0..=255`) scales the resolved theme palette color's alpha channel (`a * alpha / 255.0`).
pub const THEME_ALPHA_SCALE_FLAG: u32 = 0x0000_0100;

/// Number of perceptual sRGB `vec4<f32>` color slots in [`ThemePalette`].
pub const THEME_SLOT_COUNT: usize = 64;

/// Bitflag on [`Style::flags`] relaxing `HiDPI` edge snapping during active motion.
pub const STYLE_FLAG_ACTIVE_MOTION_NO_SNAP: u32 = 1 << 0;

/// Bitflag on [`Style::flags`] hoisting this subtree into the viewport overlay layer.
pub const STYLE_FLAG_OVERLAY_PORTAL: u32 = 1 << 1;

/// Bitflag on [`Style::flags`] trapping keyboard `Tab` traversal inside this overlay subtree.
pub const STYLE_FLAG_OVERLAY_FOCUS_TRAP: u32 = 1 << 2;

/// Bitflag on [`Style::flags`] enabling outside-click dismissal on this overlay subtree.
pub const STYLE_FLAG_OVERLAY_DISMISS_OUTSIDE: u32 = 1 << 3;

/// Bitflag on [`Style::flags`] occluding Pass-1 pointer hits underneath this overlay's bounds.
pub const STYLE_FLAG_OVERLAY_OCCLUDES_POINTER: u32 = 1 << 4;

/// Bitflag on [`Style::flags`] disabling text line wrapping (`Wrap::None`, single-line `<TextInput>`).
pub const STYLE_FLAG_TEXT_NO_WRAP: u32 = 1 << 5;

/// Bitflag on [`Style::flags`] truncating overflowing single-line text with an ellipsis (`…`).
pub const STYLE_FLAG_TEXT_ELLIPSIS: u32 = 1 << 12;

/// Bit shift of the 3-bit `ImageFit` discriminant packed inside [`Style::flags`].
pub const STYLE_FLAG_IMAGE_FIT_SHIFT: u32 = 6;

/// Bit mask of the 3-bit `ImageFit` discriminant packed inside [`Style::flags`].
pub const STYLE_FLAG_IMAGE_FIT_MASK: u32 = 0b111 << STYLE_FLAG_IMAGE_FIT_SHIFT;

/// Bit shift of the 3-bit `AspectRatioPreset` discriminant packed inside [`Style::flags`].
pub const STYLE_FLAG_ASPECT_RATIO_SHIFT: u32 = 13;

/// Bit mask of the 3-bit `AspectRatioPreset` discriminant packed inside [`Style::flags`].
pub const STYLE_FLAG_ASPECT_RATIO_MASK: u32 = 0b111 << STYLE_FLAG_ASPECT_RATIO_SHIFT;

/// Bitflag on [`Style::flags`] removing a node and its subtree from layout and rendering (`display: none`).
pub const STYLE_FLAG_DISPLAY_NONE: u32 = 1 << 16;

/// Aspect ratio preset: auto / unconstrained.
pub const ASPECT_RATIO_NONE: u8 = 0;

/// Aspect ratio preset: square (`1:1`, `aspect-square`).
pub const ASPECT_RATIO_SQUARE: u8 = 1;

/// Aspect ratio preset: widescreen video (`16:9`, `aspect-video`).
pub const ASPECT_RATIO_VIDEO: u8 = 2;

/// Aspect ratio preset: photo (`4:3`).
pub const ASPECT_RATIO_PHOTO: u8 = 3;

/// Aspect ratio preset: vertical portrait (`9:16`).
pub const ASPECT_RATIO_PORTRAIT: u8 = 4;

/// Image fit mode: stretch to fill the box (CSS `object-fit: fill` default).
pub const IMAGE_FIT_FILL: u8 = 0;

/// Image fit mode: scale uniformly to cover the box, cropping overflow.
pub const IMAGE_FIT_COVER: u8 = 1;

/// Image fit mode: scale uniformly to fit inside the box without cropping.
pub const IMAGE_FIT_CONTAIN: u8 = 2;

/// Image fit mode: render at natural pixel size centered in the box.
pub const IMAGE_FIT_NONE: u8 = 3;

/// Element kind: container or visual box.
pub const ELEMENT_KIND_CONTAINER: u8 = 0;

/// Element kind: leaf UTF-8 text.
pub const ELEMENT_KIND_TEXT: u8 = 1;

/// Element kind: leaf raster image referencing a native [`RaviaImageHandle`].
pub const ELEMENT_KIND_IMAGE: u8 = 2;

/// Element kind: container hosting an offscreen `wgpu` viewport texture ([`crate::abi_viewport::RaviaViewportHandle`])
/// with optional `.ravia` overlay children composited on top.
pub const ELEMENT_KIND_GPU_VIEWPORT: u8 = 3;

/// Element kind: container hosting a single-pass YUV video surface ([`crate::abi_video::RaviaVideoHandle`])
/// with optional `.ravia` overlay children composited on top.
pub const ELEMENT_KIND_VIDEO: u8 = 4;

/// Element kind: container punching an anti-aliased transparent hole (`alpha = 0`) for an OS-managed
/// underlay surface (e.g., hardware DRM video) with optional `.ravia` overlay children composited on top.
pub const ELEMENT_KIND_NATIVE_HOST: u8 = 5;

/// Native surface kind: Apple macOS / iOS `CAMetalLayer*`.
pub const SURFACE_KIND_CORE_ANIMATION_LAYER: u32 = 1;

/// Native surface kind: Android `ANativeWindow*` acquired from `SurfaceView`.
pub const SURFACE_KIND_ANDROID_NATIVE_WINDOW: u32 = 2;

/// Surface creation flag: request opt-in Extended Dynamic Range (`Rgba16Float` / Apple EDR).
pub const SURFACE_FLAG_ENABLE_EDR: u32 = 1 << 0;

/// Structured status codes returned by every `extern "C"` entrypoint.
#[repr(u32)]
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub enum RaviaStatus {
    /// Operation completed successfully.
    Ok = 0,
    /// Invalid scalar argument (e.g., zero dimensions or unknown enum value).
    InvalidArgument = 1,
    /// Required pointer argument was null or misaligned.
    NullPointer = 2,
    /// `FramePacket` failed structural validation (bounds, cycle, or root index).
    InvalidPacket = 3,
    /// Allocation or output buffer capacity check failed.
    OutOfMemory = 4,
    /// GPU adapter/device/pipeline initialization failed.
    GpuInitFailed = 5,
    /// Swapchain surface was lost or outdated.
    SurfaceLost = 6,
    /// Frame encoding or submission failed.
    RenderFailed = 7,
    /// A text node referenced invalid UTF-8 bytes.
    InvalidUtf8 = 8,
    /// Compressed image bytes were malformed or used an unsupported codec/pixel layout.
    ImageDecodeFailed = 9,
    /// Image dimensions or decoded byte size exceeded safety limits.
    ImageTooLarge = 10,
    /// Cached GPU frame instances/batches were invalidated (e.g., aggressive image cache trim); caller must run a full render.
    CacheInvalidated = 11,
    /// Custom WGSL shader compilation or render-pipeline validation failed.
    ShaderCompileFailed = 12,
    /// A viewport, pipeline, or GPU buffer handle was unknown or stale.
    InvalidHandle = 13,
    /// An offscreen viewport or video texture allocation would exceed the configured VRAM byte budget.
    BudgetExceeded = 14,
    /// Requested pixel format, hardware buffer import, or swapchain alpha mode is unsupported on this device.
    UnsupportedFormat = 15,
    /// The operation is not supported by this native build (for example a `three`-only producer
    /// kind without `--features three`) or by the active GPU adapter (for example 4× MSAA).
    Unsupported = 16,
    /// Surface texture acquisition timed out before presentation.
    SurfaceTimeout = 17,
    /// An unexpected Rust panic was caught at the FFI boundary.
    InternalPanic = 255,
}

/// Dimension unit discriminant matching C# `Ravia.DimensionUnit`.
#[repr(u32)]
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub enum DimensionUnit {
    /// Automatic Flexbox sizing.
    Auto = 0,
    /// Logical pixels.
    Pixels = 1,
    /// Percentage (`0..100`).
    Percent = 2,
}

/// Inline non-boxing tagged union for Flexbox dimensions (`8` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug)]
pub struct Dimension {
    /// Discriminant (`0` = Auto, `1` = Pixels, `2` = Percent).
    pub unit: u32,
    /// Numeric magnitude.
    pub value: f32,
}

/// Four-sided logical-pixel spacing or inset rect (`16` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug)]
pub struct Edges {
    /// Top side (or `NaN` for auto inset).
    pub top: f32,
    /// Right side (or `NaN` for auto inset).
    pub right: f32,
    /// Bottom side (or `NaN` for auto inset).
    pub bottom: f32,
    /// Left side (or `NaN` for auto inset).
    pub left: f32,
}

/// Four-corner logical border radii (`16` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug)]
pub struct Corners {
    /// Top-left corner radius.
    pub top_left: f32,
    /// Top-right corner radius.
    pub top_right: f32,
    /// Bottom-right corner radius.
    pub bottom_right: f32,
    /// Bottom-left corner radius.
    pub bottom_left: f32,
}

/// Blittable color token referencing a [`ThemePalette`] slot (`0..63`) or inline literal `0xRRGGBBAA` (`8` bytes).
#[repr(C)]
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub struct ColorToken {
    /// Palette index (`0..63`) or [`LITERAL_PALETTE_SENTINEL`] (`0xFFFF`).
    pub palette_index: u16,
    /// Reserved alignment padding.
    pub reserved: u16,
    /// Packed `0xRRGGBBAA` literal color.
    pub literal_rgba8: u32,
}

impl ColorToken {
    /// Returns `true` when this token definitely resolves to an opaque or translucent non-transparent color.
    #[must_use]
    pub const fn is_visible(self) -> bool {
        if self.palette_index == LITERAL_PALETTE_SENTINEL {
            (self.literal_rgba8 & 0xFF) != 0
        } else {
            self.palette_index != 0
                && (self.palette_index as usize) < THEME_SLOT_COUNT
                && ((self.literal_rgba8 & THEME_ALPHA_SCALE_FLAG) == 0
                    || (self.literal_rgba8 & 0xFF) != 0)
        }
    }

    /// Encodes the palette index into a 7-bit GPU uniform tag (`0..63` or [`GPU_LITERAL_PALETTE_TAG`] `64` for literal).
    #[must_use]
    pub const fn gpu_palette_tag(self) -> u32 {
        if (self.palette_index as usize) < THEME_SLOT_COUNT {
            self.palette_index as u32
        } else {
            GPU_LITERAL_PALETTE_TAG
        }
    }
}

/// Perceptual sRGB GPU theme palette (`1,024` bytes, align `4`, `64 × vec4<f32>`).
#[repr(C)]
#[derive(Copy, Clone, Debug, bytemuck::Pod, bytemuck::Zeroable)]
pub struct ThemePalette {
    /// Sixty-four perceptual sRGB `[r, g, b, a]` slots (`Slot 0` = Transparent).
    pub colors: [[f32; 4]; THEME_SLOT_COUNT],
}

impl Default for ThemePalette {
    fn default() -> Self {
        let mut colors = [[0.0_f32; 4]; THEME_SLOT_COUNT];
        // Default readable white text in slot 6 if caller has not pushed a theme yet.
        colors[6] = [1.0, 1.0, 1.0, 1.0];
        Self { colors }
    }
}

/// Blittable Flexbox, typography, border, and shadow style descriptor (`212` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug)]
pub struct Style {
    /// `FlexDirection` (`0` Row, `1` Column, `2` `RowReverse`, `3` `ColumnReverse`).
    pub direction: u8,
    /// `JustifyContent` (`0..=5`).
    pub justify_content: u8,
    /// `AlignItems` (`0..=3`).
    pub align_items: u8,
    /// `FlexWrap` (`0..=2`).
    pub flex_wrap: u8,
    /// `PositionMode` (`0` Relative, `1` Absolute).
    pub position: u8,
    /// `OverflowMode` (`0` Visible, `1` Clip, `2` Scroll).
    pub overflow: u8,
    /// CSS font weight (`400`, `600`, `700`, etc.).
    pub font_weight: u16,
    /// Preferred width.
    pub width: Dimension,
    /// Preferred height.
    pub height: Dimension,
    /// Minimum width.
    pub min_width: Dimension,
    /// Minimum height.
    pub min_height: Dimension,
    /// Maximum width.
    pub max_width: Dimension,
    /// Maximum height.
    pub max_height: Dimension,
    /// Inner padding.
    pub padding: Edges,
    /// Outer margin.
    pub margin: Edges,
    /// Inset (`NaN` = `Auto`).
    pub inset: Edges,
    /// Flex grow factor.
    pub flex_grow: f32,
    /// Flex shrink factor.
    pub flex_shrink: f32,
    /// Flex basis.
    pub flex_basis: Dimension,
    /// Vertical gap between rows.
    pub gap_row: f32,
    /// Horizontal gap between columns.
    pub gap_column: f32,
    /// Per-corner border radii.
    pub border_radius: Corners,
    /// Uniform border thickness in logical pixels.
    pub border_width: f32,
    /// Font size in logical pixels.
    pub font_size: f32,
    /// Line height in logical pixels (`<= 0` => auto `1.35 * font_size`).
    pub line_height: f32,
    /// Bitflags ([`STYLE_FLAG_ACTIVE_MOTION_NO_SNAP`]).
    pub flags: u32,
    /// Background fill token.
    pub background: ColorToken,
    /// Border stroke token.
    pub border_color: ColorToken,
    /// Text foreground token.
    pub text_color: ColorToken,
    /// Shadow horizontal offset.
    pub shadow_offset_x: f32,
    /// Shadow vertical offset.
    pub shadow_offset_y: f32,
    /// Shadow Gaussian blur radius.
    pub shadow_blur: f32,
    /// Shadow spread radius.
    pub shadow_spread: f32,
    /// Shadow color token.
    pub shadow_color: ColorToken,
    /// Per-axis Y overflow (`0` Inherit `overflow`, `1` Visible, `2` Clip, `3` Scroll).
    pub overflow_y: u8,
    /// `OverlayPlacement` (`0..=9`).
    pub overlay_placement: u8,
    /// Signed logical pixel offset between overlay and its anchor box.
    pub overlay_offset_px: i16,
}

impl Style {
    /// Effective horizontal overflow mode (`0` Visible, `1` Clip, `2` Scroll).
    #[must_use]
    pub const fn effective_overflow_x(&self) -> u8 {
        match self.overflow {
            1 => 1,
            2 => 2,
            _ => 0,
        }
    }

    /// Effective vertical overflow mode (`0` Visible, `1` Clip, `2` Scroll).
    #[must_use]
    pub const fn effective_overflow_y(&self) -> u8 {
        match self.overflow_y {
            1 => 0,
            2 => 1,
            3 => 2,
            _ => self.effective_overflow_x(),
        }
    }

    /// Extracts the `ImageFit` discriminant from [`Style::flags`] bits `6..=8`
    /// (`0` = Fill, `1` = Cover, `2` = Contain, `3` = None).
    #[must_use]
    pub const fn image_fit(&self) -> u8 {
        let raw = ((self.flags & STYLE_FLAG_IMAGE_FIT_MASK) >> STYLE_FLAG_IMAGE_FIT_SHIFT) as u8;
        if raw <= IMAGE_FIT_NONE {
            raw
        } else {
            IMAGE_FIT_FILL
        }
    }

    /// Extracts the optional aspect ratio (`width / height`) from [`Style::flags`] bits `13..=15`.
    #[must_use]
    pub const fn aspect_ratio(&self) -> Option<f32> {
        let raw =
            ((self.flags & STYLE_FLAG_ASPECT_RATIO_MASK) >> STYLE_FLAG_ASPECT_RATIO_SHIFT) as u8;
        match raw {
            ASPECT_RATIO_SQUARE => Some(1.0),
            ASPECT_RATIO_VIDEO => Some(16.0 / 9.0),
            ASPECT_RATIO_PHOTO => Some(4.0 / 3.0),
            ASPECT_RATIO_PORTRAIT => Some(9.0 / 16.0),
            _ => None,
        }
    }
}

/// Generation-tagged native image handle (`8` bytes, align `4`) packed into
/// [`ElementNode::text_utf8_offset`] (`id`) and [`ElementNode::text_utf8_length`] (`generation`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq, Hash, Ord, PartialOrd)]
pub struct RaviaImageHandle {
    /// Non-zero slot identifier (`0` = none / placeholder).
    pub id: u32,
    /// Monotonic generation tag preventing stale-handle aliasing across evictions.
    pub generation: u32,
}

impl RaviaImageHandle {
    /// Sentinel empty handle denoting no uploaded image (render placeholder only).
    pub const NONE: Self = Self {
        id: 0,
        generation: 0,
    };

    /// Returns `true` when this handle refers to a non-zero slot and generation.
    #[must_use]
    pub const fn is_valid(self) -> bool {
        self.id != 0 && self.generation != 0
    }
}

pub use crate::abi_m5b1::{
    RaviaAnimatedFrameInfo, RaviaAnimatedImageInfo, RaviaCompressedImageInfo,
    RaviaCompressedTextureFormat,
};

/// Metadata returned by stateless [`crate::ravia_image_decode`] (`16` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub struct RaviaDecodedImageInfo {
    /// Original EXIF-oriented natural width in pixels.
    pub natural_width: u32,
    /// Original EXIF-oriented natural height in pixels.
    pub natural_height: u32,
    /// Decoded (possibly subsampled) width in pixels ready for GPU upload.
    pub decoded_width: u32,
    /// Decoded (possibly subsampled) height in pixels ready for GPU upload.
    pub decoded_height: u32,
}

/// Telemetry returned by GPU image cache queries (`32` bytes, align `8`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub struct RaviaImageCacheStats {
    /// Total resident GPU bytes (lazy shelf atlas when allocated + standalone textures).
    pub resident_bytes: u64,
    /// Configured byte budget (`MaxImageCacheBytes`).
    pub budget_bytes: u64,
    /// Number of tiles currently resident in the `2048×2048` shelf atlas.
    pub atlas_image_count: u32,
    /// Number of standalone `> 256px` textures currently resident.
    pub standalone_image_count: u32,
    /// `1` if the lazy `2048×2048` shelf atlas is currently allocated on the GPU, `0` if `1×1` placeholder.
    pub atlas_allocated: u32,
    /// Reserved alignment padding.
    pub reserved: u32,
}

/// Flat-array scene graph node (`256` bytes, align `4` — exact `4 × 64B` cache-line multiple).
#[repr(C)]
#[derive(Copy, Clone, Debug)]
pub struct ElementNode {
    /// Element kind (`0` = Container, `1` = Text).
    pub kind: u8,
    /// Hit-testing and focus interaction bitflags (`InteractionFlags`).
    pub interaction_flags: u8,
    /// Component-local 1-based event handler slot (`0` = none).
    pub event_slot_id: u16,
    /// First child index or [`NONE_INDEX`].
    pub first_child_index: u32,
    /// Next sibling index or [`NONE_INDEX`].
    pub next_sibling_index: u32,
    /// Direct child count.
    pub child_count: u32,
    /// Byte offset into UTF-8 slab.
    pub text_utf8_offset: u32,
    /// Byte length into UTF-8 slab.
    pub text_utf8_length: u32,
    /// Owning component identifier.
    pub component_id: u32,
    /// Stable reconciliation key.
    pub stable_key: u32,
    /// Horizontal scroll translation subtracted from descendant coordinates (logical points).
    pub scroll_offset_x: f32,
    /// Vertical scroll translation subtracted from descendant coordinates (logical points).
    pub scroll_offset_y: f32,
    /// Anchor node index for [`STYLE_FLAG_OVERLAY_PORTAL`] nodes, or [`NONE_INDEX`].
    pub overlay_anchor_index: u32,
    /// Inline visual and Flexbox style (`212` bytes).
    pub style: Style,
}

impl ElementNode {
    /// Returns the packed [`RaviaImageHandle`] for [`ELEMENT_KIND_IMAGE`] nodes.
    #[must_use]
    pub const fn image_handle(&self) -> RaviaImageHandle {
        RaviaImageHandle {
            id: self.text_utf8_offset,
            generation: self.text_utf8_length,
        }
    }

    /// Returns the packed [`crate::abi_viewport::RaviaViewportHandle`] for [`ELEMENT_KIND_GPU_VIEWPORT`] nodes.
    #[must_use]
    pub const fn viewport_handle(&self) -> crate::abi_viewport::RaviaViewportHandle {
        crate::abi_viewport::RaviaViewportHandle {
            id: self.text_utf8_offset,
            generation: self.text_utf8_length,
        }
    }

    /// Returns the packed [`crate::abi_video::RaviaVideoHandle`] for [`ELEMENT_KIND_VIDEO`] nodes.
    #[must_use]
    pub const fn video_handle(&self) -> crate::abi_video::RaviaVideoHandle {
        crate::abi_video::RaviaVideoHandle {
            id: self.text_utf8_offset,
            generation: self.text_utf8_length,
        }
    }

    /// Returns the packed native underlay host slot ID for [`ELEMENT_KIND_NATIVE_HOST`] nodes.
    #[must_use]
    pub const fn native_host_id(&self) -> u32 {
        self.text_utf8_offset
    }
}

/// Computed global logical bounding box written back into `FrameArena` (`24` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq)]
pub struct LayoutBox {
    /// Global logical X coordinate.
    pub x: f32,
    /// Global logical Y coordinate.
    pub y: f32,
    /// Computed logical width.
    pub width: f32,
    /// Computed logical height.
    pub height: f32,
    /// Measured content width.
    pub content_width: f32,
    /// Measured content height.
    pub content_height: f32,
}

/// Zero-copy FFI descriptor pointing into the active half of `FrameArena` (`280` bytes, align `8`).
#[repr(C)]
#[derive(Copy, Clone, Debug)]
pub struct FramePacket {
    /// Pointer to `ElementNode[node_count]` (offset `0`).
    pub nodes: *const ElementNode,
    /// Pointer to `LayoutBox[node_count]` writeback buffer (offset `8`).
    pub layout_boxes_out: *mut LayoutBox,
    /// Pointer to contiguous UTF-8 text slab (offset `16`).
    pub utf8_bytes: *const u8,
    /// Pointer to `VisualEffect[visual_effect_count]` side-table (offset `24`).
    pub visual_effects: *const VisualEffect,
    /// Active node count (`<= 4096`, offset `32`).
    pub node_count: u32,
    /// Active UTF-8 byte count (`<= 352,768`, offset `36`).
    pub utf8_byte_count: u32,
    /// Active [`VisualEffect`] side-table entry count (`<= 4095`, offset `40`).
    pub visual_effect_count: u32,
    /// Root node index (or [`NONE_INDEX`] when empty, offset `44`).
    pub root_node_index: u32,
    /// Logical viewport width (offset `48`).
    pub logical_width: f32,
    /// Logical viewport height (offset `52`).
    pub logical_height: f32,
    /// Per-window DPI scale factor (offset `56`).
    pub dpi_scale: f32,
    /// Per-frame accessibility/rendering bitflags (`FRAME_FLAG_*`, offset `60`).
    pub frame_flags: u32,
    /// Pointer to `RippleEffect[ripple_count]` side-table (offset `64`).
    pub ripples: *const RippleEffect,
    /// Active [`RippleEffect`] side-table entry count (`<= 64`, offset `72`).
    pub ripple_count: u32,
    /// Reserved alignment padding (offset `76`).
    pub reserved2: u32,
    /// Pointer to 1-based `u16[node_count]` [`NodeExt`] lookup indices (`0` = none, offset `80`).
    pub node_ext_indices: *const u16,
    /// Pointer to `NodeExt[node_ext_count]` side-table (offset `88`).
    pub node_exts: *const NodeExt,
    /// Pointer to `RichTextSpan[rich_text_span_count]` side-table (offset `96`).
    pub rich_text_spans: *const RichTextSpan,
    /// Pointer to `SelectionHighlight[selection_highlight_count]` side-table (offset `104`).
    pub selection_highlights: *const SelectionHighlight,
    /// Active [`NodeExt`] side-table entry count (`<= 2048`, offset `112`).
    pub node_ext_count: u32,
    /// Active [`RichTextSpan`] side-table entry count (`<= 2048`, offset `116`).
    pub rich_text_span_count: u32,
    /// Active [`SelectionHighlight`] side-table entry count (`<= 64`, offset `120`).
    pub selection_highlight_count: u32,
    /// OS accessibility text scale multiplier (`0.0` sanitized to `1.0`, clamped `[0.5, 4.0]`, offset `124`).
    pub os_text_scale: f32,
    /// Pointer to `ImageCrop[image_crop_count]` side-table (offset `128`).
    pub image_crops: *const ImageCrop,
    /// Pointer to `GradientSpec[gradient_count]` side-table (offset `136`).
    pub gradients: *const GradientSpec,
    /// Active [`ImageCrop`] side-table entry count (`<= 512`, offset `144`).
    pub image_crop_count: u32,
    /// Active [`GradientSpec`] side-table entry count (`<= 512`, offset `148`).
    pub gradient_count: u32,
    /// Pointer to `CanvasCommand[canvas_command_count]` side-table (offset `152`).
    pub canvas_commands: *const CanvasCommand,
    /// Pointer to `CanvasPoint[canvas_point_count]` side-table (offset `160`).
    pub canvas_points: *const CanvasPoint,
    /// Active [`CanvasCommand`] side-table entry count (`<= 2048`, offset `168`).
    pub canvas_command_count: u32,
    /// Active [`CanvasPoint`] side-table entry count (`<= 8192`, offset `172`).
    pub canvas_point_count: u32,
    /// Pointer to 1-based `u16[node_count]` [`NodeEffectExt`] lookup indices (`0` = none, offset `176`).
    pub node_effect_indices: *const u16,
    /// Pointer to `NodeEffectExt[node_effect_count]` side-table (offset `184`).
    pub node_effects: *const NodeEffectExt,
    /// Pointer to `ExtraShadow[extra_shadow_count]` side-table (offset `192`).
    pub extra_shadows: *const ExtraShadow,
    /// Active [`NodeEffectExt`] side-table entry count (`<= 512`, offset `200`).
    pub node_effect_count: u32,
    /// Active [`ExtraShadow`] side-table entry count (`<= 512`, offset `204`).
    pub extra_shadow_count: u32,
    /// Optional pointer to flat `NodeLayoutExt[node_count]` slab (`null` = defaults, offset `208`).
    pub node_layout_exts: *const NodeLayoutExt,
    /// Pointer to `GpuFxDescriptor[fx_descriptor_count]` side-table (offset `216`).
    pub fx_descriptors: *const GpuFxDescriptor,
    /// Pointer to `InnerShadow[inner_shadow_count]` side-table (offset `224`).
    pub inner_shadows: *const InnerShadow,
    /// Pointer to `LightSceneDesc[light_scene_count]` side-table (offset `232`).
    pub light_scenes: *const LightSceneDesc,
    /// Pointer to `LightSource[light_source_count]` side-table (offset `240`).
    pub light_sources: *const LightSource,
    /// Pointer to `LightOccluder[light_occluder_count]` side-table (offset `248`).
    pub light_occluders: *const LightOccluder,
    /// Active [`GpuFxDescriptor`] side-table entry count (`<= 256`, offset `256`).
    pub fx_descriptor_count: u32,
    /// Active [`InnerShadow`] side-table entry count (`<= 256`, offset `260`).
    pub inner_shadow_count: u32,
    /// Active [`LightSceneDesc`] side-table entry count (`<= 16`, offset `264`).
    pub light_scene_count: u32,
    /// Active [`LightSource`] side-table entry count (`<= 64`, offset `268`).
    pub light_source_count: u32,
    /// Active [`LightOccluder`] side-table entry count (`<= 256`, offset `272`).
    pub light_occluder_count: u32,
    /// Active `RENDER_CAP_*` bitmask (effective when `FRAME_FLAG_CAPABILITY_MASK_VALID` is set, offset `276`).
    pub capability_mask: u32,
}

impl Default for FramePacket {
    fn default() -> Self {
        Self::empty()
    }
}

/// Native window surface descriptor (`40` bytes, align `8`).
#[repr(C)]
#[derive(Copy, Clone, Debug)]
pub struct RaviaSurfaceDesc {
    /// Primary OS surface handle (e.g., `CAMetalLayer*` on macOS).
    pub native_handle_primary: *mut c_void,
    /// Secondary OS handle (unused on macOS, reserved for Wayland/X11/Win32).
    pub native_handle_secondary: *mut c_void,
    /// Surface kind (`1` = `CoreAnimationLayer`).
    pub kind: u32,
    /// Present mode (`0` = `FifoVsync`, `1` = `Immediate`).
    pub present_mode: u32,
    /// Initial physical surface width in pixels.
    pub physical_width: u32,
    /// Initial physical surface height in pixels.
    pub physical_height: u32,
    /// Initial DPI scale factor.
    pub dpi_scale: f32,
    /// Surface creation flags (`SURFACE_FLAG_*`, e.g., [`SURFACE_FLAG_ENABLE_EDR`]).
    pub flags: u32,
}

/// Telemetry returned by GPU render calls (`16` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub struct RaviaRenderStats {
    /// Number of instanced GPU draw calls executed in the frame.
    pub draw_calls: u32,
    /// Total primitive instances submitted (shadows + quads + glyphs).
    pub instance_count: u32,
    /// Number of glyph sprite instances submitted.
    pub glyph_count: u32,
    /// Approximate occupied bytes in the glyph atlas.
    pub atlas_used_bytes: u32,
}

// Compile-time ABI layout parity assertions against C# `[StructLayout(LayoutKind.Sequential)]`.
const _: () = {
    assert!(size_of::<Dimension>() == 8);
    assert!(align_of::<Dimension>() == 4);
    assert!(size_of::<Edges>() == 16);
    assert!(align_of::<Edges>() == 4);
    assert!(size_of::<Corners>() == 16);
    assert!(align_of::<Corners>() == 4);
    assert!(size_of::<ColorToken>() == 8);
    assert!(align_of::<ColorToken>() == 4);
    assert!(size_of::<ThemePalette>() == 1024);
    assert!(align_of::<ThemePalette>() == 4);
    assert!(size_of::<Style>() == 212);
    assert!(align_of::<Style>() == 4);
    assert!(offset_of!(Style, width) == 8);
    assert!(offset_of!(Style, padding) == 56);
    assert!(offset_of!(Style, inset) == 88);
    assert!(offset_of!(Style, flex_grow) == 104);
    assert!(offset_of!(Style, border_radius) == 128);
    assert!(offset_of!(Style, background) == 160);
    assert!(offset_of!(Style, shadow_offset_x) == 184);
    assert!(offset_of!(Style, shadow_color) == 200);
    assert!(offset_of!(Style, overflow_y) == 208);
    assert!(offset_of!(Style, overlay_placement) == 209);
    assert!(offset_of!(Style, overlay_offset_px) == 210);
    assert!(size_of::<ElementNode>() == 256);
    assert!(align_of::<ElementNode>() == 4);
    assert!(offset_of!(ElementNode, interaction_flags) == 1);
    assert!(offset_of!(ElementNode, event_slot_id) == 2);
    assert!(offset_of!(ElementNode, first_child_index) == 4);
    assert!(offset_of!(ElementNode, scroll_offset_x) == 32);
    assert!(offset_of!(ElementNode, scroll_offset_y) == 36);
    assert!(offset_of!(ElementNode, overlay_anchor_index) == 40);
    assert!(offset_of!(ElementNode, style) == 44);
    assert!(size_of::<LayoutBox>() == 24);
    assert!(align_of::<LayoutBox>() == 4);
    assert!(size_of::<FramePacket>() == 280);
    assert!(align_of::<FramePacket>() == 8);
    assert!(offset_of!(FramePacket, visual_effects) == 24);
    assert!(offset_of!(FramePacket, node_count) == 32);
    assert!(offset_of!(FramePacket, visual_effect_count) == 40);
    assert!(offset_of!(FramePacket, dpi_scale) == 56);
    assert!(offset_of!(FramePacket, frame_flags) == 60);
    assert!(offset_of!(FramePacket, ripples) == 64);
    assert!(offset_of!(FramePacket, ripple_count) == 72);
    assert!(offset_of!(FramePacket, node_ext_indices) == 80);
    assert!(offset_of!(FramePacket, node_exts) == 88);
    assert!(offset_of!(FramePacket, rich_text_spans) == 96);
    assert!(offset_of!(FramePacket, selection_highlights) == 104);
    assert!(offset_of!(FramePacket, node_ext_count) == 112);
    assert!(offset_of!(FramePacket, rich_text_span_count) == 116);
    assert!(offset_of!(FramePacket, selection_highlight_count) == 120);
    assert!(offset_of!(FramePacket, os_text_scale) == 124);
    assert!(offset_of!(FramePacket, image_crops) == 128);
    assert!(offset_of!(FramePacket, gradients) == 136);
    assert!(offset_of!(FramePacket, image_crop_count) == 144);
    assert!(offset_of!(FramePacket, gradient_count) == 148);
    assert!(offset_of!(FramePacket, canvas_commands) == 152);
    assert!(offset_of!(FramePacket, canvas_points) == 160);
    assert!(offset_of!(FramePacket, canvas_command_count) == 168);
    assert!(offset_of!(FramePacket, canvas_point_count) == 172);
    assert!(offset_of!(FramePacket, node_effect_indices) == 176);
    assert!(offset_of!(FramePacket, node_effects) == 184);
    assert!(offset_of!(FramePacket, extra_shadows) == 192);
    assert!(offset_of!(FramePacket, node_effect_count) == 200);
    assert!(offset_of!(FramePacket, extra_shadow_count) == 204);
    assert!(offset_of!(FramePacket, node_layout_exts) == 208);
    assert!(size_of::<RaviaSurfaceDesc>() == 40);
    assert!(align_of::<RaviaSurfaceDesc>() == 8);
    assert!(offset_of!(RaviaSurfaceDesc, kind) == 16);
    assert!(offset_of!(RaviaSurfaceDesc, dpi_scale) == 32);
    assert!(offset_of!(RaviaSurfaceDesc, flags) == 36);
    assert!(size_of::<RaviaRenderStats>() == 16);
    assert!(align_of::<RaviaRenderStats>() == 4);
    assert!(size_of::<RaviaImageHandle>() == 8);
    assert!(align_of::<RaviaImageHandle>() == 4);
    assert!(size_of::<RaviaDecodedImageInfo>() == 16);
    assert!(align_of::<RaviaDecodedImageInfo>() == 4);
    assert!(size_of::<RaviaImageCacheStats>() == 32);
    assert!(align_of::<RaviaImageCacheStats>() == 8);
};

/// Validated, safe Rust view over a caller-provided [`FramePacket`].
pub struct ValidatedFramePacket<'a> {
    /// Validated flat slice of scene nodes.
    pub nodes: &'a [ElementNode],
    /// Mutable slice where global logical [`LayoutBox`] bounds are written back.
    pub layout_boxes_out: &'a mut [LayoutBox],
    /// Validated UTF-8 slab bytes.
    pub utf8_bytes: &'a [u8],
    /// Validated [`VisualEffect`] side-table entries.
    pub visual_effects: &'a [VisualEffect],
    /// Validated [`RippleEffect`] side-table entries.
    pub ripples: &'a [RippleEffect],
    /// Validated 1-based [`NodeExt`] indices parallel to `nodes` (empty when unused).
    pub node_ext_indices: &'a [u16],
    /// Validated [`NodeExt`] side-table entries.
    pub node_exts: &'a [NodeExt],
    /// Validated [`RichTextSpan`] side-table entries.
    pub rich_text_spans: &'a [RichTextSpan],
    /// Validated [`SelectionHighlight`] side-table entries.
    pub selection_highlights: &'a [SelectionHighlight],
    /// Validated [`ImageCrop`] side-table entries.
    pub image_crops: &'a [ImageCrop],
    /// Validated [`GradientSpec`] side-table entries.
    pub gradients: &'a [GradientSpec],
    /// Validated [`CanvasCommand`] side-table entries.
    pub canvas_commands: &'a [CanvasCommand],
    /// Validated [`CanvasPoint`] side-table entries.
    pub canvas_points: &'a [CanvasPoint],
    /// Validated 1-based [`NodeEffectExt`] indices parallel to `nodes` (empty when unused).
    pub node_effect_indices: &'a [u16],
    /// Validated [`NodeEffectExt`] side-table entries.
    pub node_effects: &'a [NodeEffectExt],
    /// Validated [`ExtraShadow`] side-table entries.
    pub extra_shadows: &'a [ExtraShadow],
    /// Validated flat [`NodeLayoutExt`] slice parallel to `nodes` (empty when unused).
    pub node_layout_exts: &'a [NodeLayoutExt],
    /// Validated [`GpuFxDescriptor`] side-table entries.
    pub fx_descriptors: &'a [GpuFxDescriptor],
    /// Validated [`InnerShadow`] side-table entries.
    pub inner_shadows: &'a [InnerShadow],
    /// Validated [`LightSceneDesc`] side-table entries.
    pub light_scenes: &'a [LightSceneDesc],
    /// Validated [`LightSource`] side-table entries.
    pub light_sources: &'a [LightSource],
    /// Validated [`LightOccluder`] side-table entries.
    pub light_occluders: &'a [LightOccluder],
    /// Validated root node index (or [`NONE_INDEX`] when `nodes` is empty).
    pub root_node_index: u32,
    /// Viewport logical width.
    pub logical_width: f32,
    /// Viewport logical height.
    pub logical_height: f32,
    /// Per-window DPI scale factor.
    pub dpi_scale: f32,
    /// Per-frame accessibility/rendering bitflags (`FRAME_FLAG_*`).
    pub frame_flags: u32,
    /// Raw capability bitmask (`RENDER_CAP_*`; read via [`Self::effective_capabilities`]).
    pub capability_mask: u32,
    /// Sanitized OS accessibility text scale multiplier (`[0.5, 4.0]`).
    pub os_text_scale: f32,
}

impl<'a> ValidatedFramePacket<'a> {
    /// Returns the validated UTF-8 text slice for `node`.
    #[must_use]
    pub fn node_text(&self, node: &ElementNode) -> &str {
        if node.text_utf8_length == 0 {
            return "";
        }
        let start = node.text_utf8_offset as usize;
        let end = start + node.text_utf8_length as usize;
        self.utf8_bytes
            .get(start..end)
            .and_then(|bytes| std::str::from_utf8(bytes).ok())
            .unwrap_or("")
    }

    /// Returns the optional [`NodeExt`] attached to `node_index` (`O(1)` lookup).
    #[must_use]
    pub fn node_ext(&self, node_index: usize) -> Option<&'a NodeExt> {
        let one_based = usize::from(*self.node_ext_indices.get(node_index)?);
        if one_based == 0 {
            return None;
        }
        self.node_exts.get(one_based - 1)
    }

    /// Returns the contiguous [`RichTextSpan`] slice owned by `ext`.
    #[must_use]
    pub fn rich_spans_for(&self, ext: &NodeExt) -> &'a [RichTextSpan] {
        let count = ext.rich_span_count as usize;
        if count == 0 {
            return &[];
        }
        let start = ext.rich_span_start as usize;
        let Some(end) = start.checked_add(count) else {
            return &[];
        };
        self.rich_text_spans.get(start..end).unwrap_or(&[])
    }

    /// Returns the optional [`ImageCrop`] attached to `node_index` (`O(1)` lookup).
    #[must_use]
    pub fn node_image_crop(&self, node_index: usize) -> Option<&'a ImageCrop> {
        let ext = self.node_ext(node_index)?;
        let one_based = usize::from(ext.image_crop_index());
        if one_based == 0 {
            return None;
        }
        self.image_crops.get(one_based - 1)
    }

    /// Returns the optional [`GradientSpec`] attached to `node_index` (`O(1)` lookup).
    #[must_use]
    pub fn node_gradient(&self, node_index: usize) -> Option<&'a GradientSpec> {
        let ext = self.node_ext(node_index)?;
        let one_based = usize::from(ext.gradient_index());
        if one_based == 0 {
            return None;
        }
        self.gradients.get(one_based - 1)
    }

    /// Returns the contiguous [`CanvasCommand`] slice owned by `node_index` (`O(1)` lookup).
    #[must_use]
    pub fn node_canvas_commands(&self, node_index: usize) -> &'a [CanvasCommand] {
        let Some(ext) = self.node_ext(node_index) else {
            return &[];
        };
        let count = ext.canvas_cmd_count as usize;
        if count == 0 {
            return &[];
        }
        let start = ext.canvas_cmd_start as usize;
        let Some(end) = start.checked_add(count) else {
            return &[];
        };
        self.canvas_commands.get(start..end).unwrap_or(&[])
    }

    /// Returns the optional [`NodeEffectExt`] attached to `node_index` (`O(1)` lookup).
    #[must_use]
    pub fn node_effect(&self, node_index: usize) -> Option<&'a NodeEffectExt> {
        let one_based = usize::from(*self.node_effect_indices.get(node_index)?);
        if one_based == 0 {
            return None;
        }
        self.node_effects.get(one_based - 1)
    }

    /// Returns the contiguous [`ExtraShadow`] slice owned by `fx`.
    #[must_use]
    pub fn extra_shadows_for(&self, fx: &NodeEffectExt) -> &'a [ExtraShadow] {
        let count = usize::from(fx.extra_shadow_count);
        if count == 0 {
            return &[];
        }
        let start = usize::from(fx.extra_shadow_start);
        let Some(end) = start.checked_add(count) else {
            return &[];
        };
        self.extra_shadows.get(start..end).unwrap_or(&[])
    }

    /// Returns the optional [`NodeLayoutExt`] attached to `node_index` (`O(1)` lookup).
    #[must_use]
    pub fn node_layout_ext(&self, node_index: usize) -> Option<&'a NodeLayoutExt> {
        self.node_layout_exts.get(node_index)
    }

    /// Returns `true` when [`FRAME_FLAG_DEFAULT_RTL`] is active on this frame.
    #[must_use]
    pub const fn is_default_rtl(&self) -> bool {
        (self.frame_flags & FRAME_FLAG_DEFAULT_RTL) != 0
    }
}

/// Shared unwind-safe FFI barrier trapping panics and converting them to [`RaviaStatus::InternalPanic`].
pub fn ffi_catch<F>(f: F) -> RaviaStatus
where
    F: FnOnce() -> Result<(), RaviaStatus> + UnwindSafe,
{
    match std::panic::catch_unwind(f) {
        Ok(Ok(())) => RaviaStatus::Ok,
        Ok(Err(status)) => status,
        Err(_) => RaviaStatus::InternalPanic,
    }
}
