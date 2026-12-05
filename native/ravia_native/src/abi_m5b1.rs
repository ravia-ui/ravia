//! Exact `#[repr(C)]` ABI types, constants, compile-time layout assertions, and `O(N)` validators
//! for `M5b.1` (`ELEMENT_KIND_CANVAS`, `CanvasCommand`, `CanvasPoint`, `CursorStyle` flags).

use std::mem::{align_of, offset_of, size_of};

use crate::abi::{ColorToken, ElementNode, FramePacket, RaviaStatus};
use crate::abi_m5a::NodeExt;
use crate::abi_validate::ranges_overlap_or_wrap;

/// Element kind: 2D vector `<Canvas>` container referencing a contiguous [`CanvasCommand`] slice
/// with optional `.ravia` overlay children composited on top.
pub const ELEMENT_KIND_CANVAS: u8 = 8;

/// Maximum [`CanvasCommand`] side-table entries per half-arena (`2048 × 64 B = 131,072 B`).
pub const MAX_CANVAS_COMMANDS: usize = 2048;

/// Maximum [`CanvasPoint`] side-table entries per half-arena (`8192 × 8 B = 65,536 B`).
pub const MAX_CANVAS_POINTS: usize = 8192;

/// Maximum nested clip depth allowed within a single `<Canvas>` command slice.
pub const MAX_CANVAS_CLIP_DEPTH: usize = 16;

/// Canvas draw op: rounded/sharp rectangle (`params = [x, y, w, h, r_tl, r_tr, r_br, r_bl, stroke_w]`).
pub const CANVAS_OP_RECT: u8 = 1;
/// Canvas draw op: oval/ellipse/circle (`params = [x, y, w, h, stroke_w, 0, 0, 0, 0]`).
pub const CANVAS_OP_OVAL: u8 = 2;
/// Canvas draw op: solid line segment (`params = [x0, y0, x1, y1, stroke_w, 0, 0, 0, 0]`).
pub const CANVAS_OP_LINE: u8 = 3;
/// Canvas draw op: dashed line segment (`params = [x0, y0, x1, y1, stroke_w, dash, gap, phase, halo_w]`).
pub const CANVAS_OP_DASHED_LINE: u8 = 4;
/// Canvas draw op: dashed rounded-rect outline (`params = [x, y, w, h, radius, stroke_w, dash, gap, phase]`).
pub const CANVAS_OP_DASHED_RECT: u8 = 5;
/// Canvas draw op: stroked polyline referencing `canvas_points[u0 .. u0 + u1]` (`params = [stroke_w, dash, gap, phase, ...]`).
pub const CANVAS_OP_POLYLINE: u8 = 6;
/// Canvas draw op: sub-rect image blit (`u0 = image_id`, `u1 = image_gen`, `params = [dx, dy, dw, dh, sx, sy, sw, sh, radius]`).
pub const CANVAS_OP_IMAGE_RECT: u8 = 7;
/// Canvas clip op: push local clip rectangle (`params = [x, y, w, h, ...]`).
pub const CANVAS_OP_PUSH_CLIP_RECT: u8 = 8;
/// Canvas clip op: push local rounded clip rectangle (`params = [x, y, w, h, r_tl, r_tr, r_br, r_bl, 0]`).
pub const CANVAS_OP_PUSH_CLIP_ROUNDED_RECT: u8 = 9;
/// Canvas clip op: pop innermost clip rectangle or rounded clip.
pub const CANVAS_OP_POP_CLIP: u8 = 10;

/// [`CanvasCommand::flags`] bit 0: use round caps (and round joins for polylines).
pub const CANVAS_FLAG_ROUND_CAPS_JOINS: u8 = 1 << 0;
/// [`CanvasCommand::flags`] bit 1: close polyline loop from last point back to first point.
pub const CANVAS_FLAG_CLOSED_POLYLINE: u8 = 1 << 1;
/// [`CanvasCommand::flags`] bit 2: draw contrast halo behind dashed line/rect using `stroke_color`.
pub const CANVAS_FLAG_HAS_STROKE_HALO: u8 = 1 << 2;
/// [`CanvasCommand::flags`] bit 3: fill interior using `color` (`Rect`/`Oval`).
pub const CANVAS_FLAG_FILL_ACTIVE: u8 = 1 << 3;
/// [`CanvasCommand::flags`] bit 4: stroke outline using `stroke_color` (`Rect`/`Oval`).
pub const CANVAS_FLAG_STROKE_ACTIVE: u8 = 1 << 4;

/// Blittable 2D logical point stored in `FrameArena`'s `CanvasPoints` slab (`8` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, PartialEq)]
pub struct CanvasPoint {
    /// Logical X coordinate relative to the owning `<Canvas>` top-left (offset `0`).
    pub x: f32,
    /// Logical Y coordinate relative to the owning `<Canvas>` top-left (offset `4`).
    pub y: f32,
}

/// Blittable 2D `<Canvas>` draw/clip command stored in `FrameArena` (`64` bytes, align `4`,
/// exact 1 cache line).
#[repr(C)]
#[derive(Copy, Clone, Debug, PartialEq)]
pub struct CanvasCommand {
    /// Operation discriminant ([`CANVAS_OP_RECT`]..=[`CANVAS_OP_POP_CLIP`], offset `0`).
    pub op: u8,
    /// Feature bitflags ([`CANVAS_FLAG_ROUND_CAPS_JOINS`], etc., offset `1`).
    pub flags: u8,
    /// Auxiliary 16-bit field (`ImageRect`: inverted opacity `0 == 1.0`, `65535 == 0.0`, offset `2`).
    pub aux: u16,
    /// Primary fill, line, or polyline color token (offset `4`, `8` bytes).
    pub color: ColorToken,
    /// Secondary stroke or contrast-halo color token (offset `12`, `8` bytes).
    pub stroke_color: ColorToken,
    /// Auxiliary `u32` #0 (`Polyline`: `point_start`; `ImageRect`: `image_id`, offset `20`).
    pub u0: u32,
    /// Auxiliary `u32` #1 (`Polyline`: `point_count`; `ImageRect`: `image_generation`, offset `24`).
    pub u1: u32,
    /// Per-op logical geometry parameters (offset `28`, `36` bytes; total `64` bytes).
    pub params: [f32; 9],
}

impl Default for CanvasCommand {
    fn default() -> Self {
        Self {
            op: 0,
            flags: 0,
            aux: 0,
            color: ColorToken {
                palette_index: 0,
                reserved: 0,
                literal_rgba8: 0,
            },
            stroke_color: ColorToken {
                palette_index: 0,
                reserved: 0,
                literal_rgba8: 0,
            },
            u0: 0,
            u1: 0,
            params: [0.0; 9],
        }
    }
}

impl CanvasCommand {
    /// Decodes inverted 16-bit opacity stored in [`Self::aux`] (`0 -> 1.0`, `65535 -> 0.0`).
    #[must_use]
    pub fn image_opacity(self) -> f32 {
        (1.0 - f32::from(self.aux) / 65535.0).clamp(0.0, 1.0)
    }
}

const _: () = {
    assert!(size_of::<CanvasPoint>() == 8);
    assert!(align_of::<CanvasPoint>() == 4);
    assert!(offset_of!(CanvasPoint, x) == 0);
    assert!(offset_of!(CanvasPoint, y) == 4);

    assert!(size_of::<CanvasCommand>() == 64);
    assert!(align_of::<CanvasCommand>() == 4);
    assert!(offset_of!(CanvasCommand, op) == 0);
    assert!(offset_of!(CanvasCommand, flags) == 1);
    assert!(offset_of!(CanvasCommand, aux) == 2);
    assert!(offset_of!(CanvasCommand, color) == 4);
    assert!(offset_of!(CanvasCommand, stroke_color) == 12);
    assert!(offset_of!(CanvasCommand, u0) == 20);
    assert!(offset_of!(CanvasCommand, u1) == 24);
    assert!(offset_of!(CanvasCommand, params) == 28);
};

/// Validates and slices `canvas_points[..count]` checking alignment, bounds, and finite coordinates.
///
/// # Safety
/// When `count > 0`, `ptr` must point to `count` readable [`CanvasPoint`] entries for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] or [`RaviaStatus::NullPointer`].
pub unsafe fn validate_canvas_points<'a>(
    ptr: *const CanvasPoint,
    count: u32,
) -> Result<&'a [CanvasPoint], RaviaStatus> {
    let len = count as usize;
    if len > MAX_CANVAS_POINTS {
        return Err(RaviaStatus::InvalidPacket);
    }
    if len == 0 {
        return Ok(&[]);
    }
    if ptr.is_null() || !(ptr as usize).is_multiple_of(align_of::<CanvasPoint>()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned `ptr` with `len <= MAX_CANVAS_POINTS` verified above.
    let slice = unsafe { std::slice::from_raw_parts(ptr, len) };
    for pt in slice {
        if !pt.x.is_finite() || !pt.y.is_finite() {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    Ok(slice)
}

/// Validates and slices `canvas_commands[..count]` checking op range, finite parameters, and point/image bounds.
///
/// # Safety
/// When `count > 0`, `ptr` must point to `count` readable [`CanvasCommand`] entries for `'a`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] or [`RaviaStatus::NullPointer`].
pub unsafe fn validate_canvas_commands<'a>(
    ptr: *const CanvasCommand,
    count: u32,
    point_count: usize,
) -> Result<&'a [CanvasCommand], RaviaStatus> {
    let len = count as usize;
    if len > MAX_CANVAS_COMMANDS {
        return Err(RaviaStatus::InvalidPacket);
    }
    if len == 0 {
        return Ok(&[]);
    }
    if ptr.is_null() || !(ptr as usize).is_multiple_of(align_of::<CanvasCommand>()) {
        return Err(RaviaStatus::NullPointer);
    }
    // SAFETY: Non-null, aligned `ptr` with `len <= MAX_CANVAS_COMMANDS` verified above.
    let slice = unsafe { std::slice::from_raw_parts(ptr, len) };
    for cmd in slice {
        if cmd.op < CANVAS_OP_RECT || cmd.op > CANVAS_OP_POP_CLIP {
            return Err(RaviaStatus::InvalidPacket);
        }
        if !cmd.params.iter().all(|v| v.is_finite()) {
            return Err(RaviaStatus::InvalidPacket);
        }
        if cmd.op == CANVAS_OP_POLYLINE {
            let start = cmd.u0 as usize;
            let count = cmd.u1 as usize;
            let end = start.checked_add(count).ok_or(RaviaStatus::InvalidPacket)?;
            if end > point_count {
                return Err(RaviaStatus::InvalidPacket);
            }
        } else if cmd.op == CANVAS_OP_IMAGE_RECT {
            let sx = cmd.params[4];
            let sy = cmd.params[5];
            let sw = cmd.params[6];
            let sh = cmd.params[7];
            if sx < 0.0
                || sy < 0.0
                || sw <= 0.0
                || sh <= 0.0
                || sx + sw > 1.0 + 1e-5
                || sy + sh > 1.0 + 1e-5
            {
                return Err(RaviaStatus::InvalidPacket);
            }
        }
    }
    Ok(slice)
}

/// Validates a single [`ELEMENT_KIND_CANVAS`] node's command slice bounds and per-node clip-stack balance.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if the command range overflows or clips are unbalanced.
pub fn validate_canvas_node(
    _node: &ElementNode,
    ext: Option<&NodeExt>,
    canvas_commands: &[CanvasCommand],
) -> Result<(), RaviaStatus> {
    let Some(ext_ref) = ext else {
        return Ok(());
    };
    let count = ext_ref.canvas_cmd_count as usize;
    if count == 0 {
        return Ok(());
    }
    let start = ext_ref.canvas_cmd_start as usize;
    let end = start.checked_add(count).ok_or(RaviaStatus::InvalidPacket)?;
    if end > canvas_commands.len() {
        return Err(RaviaStatus::InvalidPacket);
    }

    let mut clip_depth: usize = 0;
    for cmd in &canvas_commands[start..end] {
        match cmd.op {
            CANVAS_OP_PUSH_CLIP_RECT | CANVAS_OP_PUSH_CLIP_ROUNDED_RECT => {
                if clip_depth >= MAX_CANVAS_CLIP_DEPTH {
                    return Err(RaviaStatus::InvalidPacket);
                }
                clip_depth += 1;
            }
            CANVAS_OP_POP_CLIP => {
                if clip_depth == 0 {
                    return Err(RaviaStatus::InvalidPacket);
                }
                clip_depth -= 1;
            }
            _ => {}
        }
    }
    if clip_depth != 0 {
        return Err(RaviaStatus::InvalidPacket);
    }
    Ok(())
}

/// Verifies `M5b.1` side-table buffers (`canvas_commands`, `canvas_points`) do not overlap `layout_boxes_out`.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidPacket`] if any byte range overlaps or wraps.
pub fn validate_m5b1_buffers_disjoint(
    raw: &FramePacket,
    layout_addr: usize,
    layout_bytes: usize,
    canvas_command_count: usize,
    canvas_point_count: usize,
) -> Result<(), RaviaStatus> {
    if canvas_command_count > 0 {
        let cmd_bytes = canvas_command_count
            .checked_mul(size_of::<CanvasCommand>())
            .ok_or(RaviaStatus::InvalidPacket)?;
        if ranges_overlap_or_wrap(
            layout_addr,
            layout_bytes,
            raw.canvas_commands as usize,
            cmd_bytes,
        ) {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    if canvas_point_count > 0 {
        let pt_bytes = canvas_point_count
            .checked_mul(size_of::<CanvasPoint>())
            .ok_or(RaviaStatus::InvalidPacket)?;
        if ranges_overlap_or_wrap(
            layout_addr,
            layout_bytes,
            raw.canvas_points as usize,
            pt_bytes,
        ) {
            return Err(RaviaStatus::InvalidPacket);
        }
    }
    Ok(())
}
