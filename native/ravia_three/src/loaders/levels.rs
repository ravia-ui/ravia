//! Checked level math of precompressed 2D textures (plan F3a-3 K5/K6), shared by the KTX2 worker
//! and the renderer's compressed upload so both derive identical level sizes and chain lengths.

use crate::abi::{TEX_ASTC4X4, TEX_BC7, TEX_ETC2_RGBA8, TEX_RGBA8_CHAIN};

/// Bytes of one 4 × 4 block of ASTC 4×4, BC7 and ETC2 RGBA8.
pub const BLOCK_BYTES: u64 = 16;

/// Whether `format` is one of the block-compressed `TEX_*` IDs (ASTC 4×4, BC7, ETC2 RGBA8).
#[must_use]
pub const fn is_block(format: u32) -> bool {
    matches!(format, TEX_ASTC4X4 | TEX_BC7 | TEX_ETC2_RGBA8)
}

/// Whether `format` is a precompressed-chain `TEX_*` ID (7–10).
#[must_use]
pub const fn is_chain(format: u32) -> bool {
    is_block(format) || format == TEX_RGBA8_CHAIN
}

/// `floor(log2(max(w, h))) + 1`, the full chain length (r186 `getMipLevels`); 0 for an empty edge.
#[must_use]
pub const fn full_levels(width: u32, height: u32) -> u32 {
    let max = if width > height { width } else { height };
    u32::BITS - max.leading_zeros()
}

/// Edge of `level` of a base edge, halving to a minimum of 1.
#[must_use]
pub const fn edge(base: u32, level: u32) -> u32 {
    if level >= u32::BITS {
        return 1;
    }
    let e = base >> level;
    if e == 0 {
        1
    } else {
        e
    }
}

/// Bytes of `level`: `ceil(w/4)·ceil(h/4)·16` for block formats, `4·w·h` for the RGBA8 chain;
/// `None` for another format or on overflow.
#[must_use]
pub const fn level_bytes(format: u32, width: u32, height: u32, level: u32) -> Option<u64> {
    let across = edge(width, level) as u64;
    let down = edge(height, level) as u64;
    let (columns, rows, unit) = if is_block(format) {
        (across.div_ceil(4), down.div_ceil(4), BLOCK_BYTES)
    } else if format == TEX_RGBA8_CHAIN {
        (across, down, 4)
    } else {
        return None;
    };
    match columns.checked_mul(rows) {
        Some(units) => units.checked_mul(unit),
        None => None,
    }
}

/// Sum of the first `levels` level sizes (checked); `None` on overflow or an unknown format.
#[must_use]
pub fn chain_bytes(format: u32, width: u32, height: u32, levels: u32) -> Option<u64> {
    let mut total: u64 = 0;
    for l in 0..levels {
        total = total.checked_add(level_bytes(format, width, height, l)?)?;
    }
    Some(total)
}

/// Resident level count implied by a record's `byte_len` (plan K6): 1 when it equals level 0, the
/// full chain when it equals the full-chain sum, otherwise `None` (rejected before dereference).
#[must_use]
pub fn levels_for(format: u32, width: u32, height: u32, byte_len: u64) -> Option<u32> {
    if width == 0 || height == 0 {
        return None;
    }
    if byte_len == level_bytes(format, width, height, 0)? {
        return Some(1);
    }
    let full = full_levels(width, height);
    (chain_bytes(format, width, height, full)? == byte_len).then_some(full)
}

/// Physical copy extent of `level` (rounded up to whole 4 × 4 blocks for block formats).
#[must_use]
pub const fn physical(format: u32, width: u32, height: u32, level: u32) -> (u32, u32) {
    let w = edge(width, level);
    let h = edge(height, level);
    if is_block(format) {
        (w.next_multiple_of(4), h.next_multiple_of(4))
    } else {
        (w, h)
    }
}

/// `(bytes_per_row, rows_per_image)` of `level` for `write_texture` (block rows for block formats).
#[must_use]
pub const fn layout(format: u32, width: u32, height: u32, level: u32) -> (u32, u32) {
    let w = edge(width, level);
    let h = edge(height, level);
    if is_block(format) {
        (w.div_ceil(4) * BLOCK_BYTES as u32, h.div_ceil(4))
    } else {
        (w * 4, h)
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::abi::TEX_RGBA8;

    #[test]
    fn level_math_matches_the_plan_formulas() {
        assert_eq!(full_levels(1, 1), 1);
        assert_eq!(full_levels(12, 20), 5);
        assert_eq!(full_levels(2048, 1024), 12);
        assert_eq!(full_levels(0, 0), 0);
        assert_eq!(edge(12, 3), 1);
        assert_eq!(edge(12, 40), 1);
        assert_eq!(level_bytes(TEX_BC7, 12, 20, 0), Some(3 * 5 * 16));
        assert_eq!(level_bytes(TEX_BC7, 12, 20, 2), Some(32));
        assert_eq!(level_bytes(TEX_RGBA8_CHAIN, 12, 20, 1), Some(6 * 10 * 4));
        assert_eq!(level_bytes(TEX_RGBA8, 4, 4, 0), None);
        assert!(!is_chain(TEX_RGBA8));
        assert!(is_chain(TEX_RGBA8_CHAIN));
        // 4×4: 16 + 16 + 16 (2×2 and 1×1 tails occupy one block each).
        assert_eq!(chain_bytes(TEX_ASTC4X4, 4, 4, 3), Some(48));
        assert_eq!(chain_bytes(TEX_ASTC4X4, 4, 4, 1), Some(16));
        assert_eq!(chain_bytes(TEX_RGBA8, 4, 4, 1), None);
        assert_eq!(chain_bytes(TEX_ETC2_RGBA8, u32::MAX, u32::MAX, 32), None);
        assert!(chain_bytes(TEX_ETC2_RGBA8, 1 << 16, 1 << 16, 17).is_some());
        assert_eq!(level_bytes(TEX_RGBA8_CHAIN, u32::MAX, u32::MAX, 0), None);
        assert_eq!(levels_for(TEX_ASTC4X4, 4, 4, 16), Some(1));
        assert_eq!(levels_for(TEX_ASTC4X4, 4, 4, 48), Some(3));
        assert_eq!(levels_for(TEX_ASTC4X4, 4, 4, 32), None);
        assert_eq!(levels_for(TEX_ASTC4X4, 0, 4, 16), None);
        assert_eq!(levels_for(TEX_RGBA8, 4, 4, 64), None);
        assert_eq!(physical(TEX_BC7, 12, 20, 3), (4, 4));
        assert_eq!(physical(TEX_RGBA8_CHAIN, 12, 20, 3), (1, 2));
        assert_eq!(layout(TEX_BC7, 12, 20, 0), (48, 5));
        assert_eq!(layout(TEX_RGBA8_CHAIN, 12, 20, 0), (48, 20));
    }
}
