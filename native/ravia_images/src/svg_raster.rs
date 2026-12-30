//! Pure-Rust multi-color SVG rasterizer backed by `resvg` / `usvg` / `tiny-skia`.
//!
//! Rasterizes arbitrary SVG 1.1 / SVG 2 documents at physical `HiDPI` / print-DPI pixel dimensions
//! into straight-alpha `RGBA8` [`RaviaDecodedImage`] buffers (ready for `ImageGpuCache` upload),
//! while preserving logical `viewBox` natural dimensions for `taffy` layout.

use std::collections::BTreeMap;
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::{Arc, Mutex};

use resvg::{tiny_skia, usvg};

use crate::image_decode::{
    validate_image_dimensions, RaviaDecodedImage, DEFAULT_MAX_TARGET_PX, MAX_IMAGE_DIMENSION,
};
use ravia_frame::abi::RaviaStatus;

/// Maximum permitted raw SVG payload size (`8 MiB`) to prevent XML/path `DoS` bombs.
pub const MAX_SVG_INPUT_BYTES: usize = 8 * 1024 * 1024;

type SharedFontData = Arc<dyn AsRef<[u8]> + Sync + Send>;

struct CachedSvgFontDb {
    epoch: u64,
    db: Arc<usvg::fontdb::Database>,
}

static SVG_CUSTOM_FONTS: Mutex<BTreeMap<(u16, usize, u64), SharedFontData>> =
    Mutex::new(BTreeMap::new());
static SVG_FONT_DB: Mutex<Option<CachedSvgFontDb>> = Mutex::new(None);
static SVG_CUSTOM_FONT_EPOCH: AtomicU64 = AtomicU64::new(1);

fn fnv1a_64(bytes: &[u8]) -> u64 {
    let mut hash: u64 = 0xcbf2_9ce4_8422_2325;
    for &b in bytes {
        hash ^= u64::from(b);
        hash = hash.wrapping_mul(0x0100_0000_01b3);
    }
    hash
}

/// Mirrors a registered custom `<RaviaFont>` backing buffer into the lazy `usvg::fontdb` registry.
///
/// Uses zero-copy [`Arc`] sharing deduplicated by `(family_id, len, content_hash)` so creating
/// multiple `RaviaContext` / `RaviaOffscreenRenderer` instances never leaks buffers or triggers
/// redundant system-font scans.
pub fn register_svg_custom_font(family_id: u16, data: SharedFontData) {
    let slice: &[u8] = (*data).as_ref();
    let key = (family_id, slice.len(), fnv1a_64(slice));
    if let Ok(mut fonts) = SVG_CUSTOM_FONTS.lock() {
        if let std::collections::btree_map::Entry::Vacant(slot) = fonts.entry(key) {
            slot.insert(data);
            SVG_CUSTOM_FONT_EPOCH.fetch_add(1, Ordering::AcqRel);
        }
    }
}

/// Clears all mirrored custom `<RaviaFont>` entries from the lazy `usvg::fontdb` cache and drops
/// any cached `fontdb::Database` so unloaded collectible-ALC font buffers release immediately.
pub fn clear_svg_custom_fonts() {
    if let Ok(mut fonts) = SVG_CUSTOM_FONTS.lock() {
        fonts.clear();
    }
    SVG_CUSTOM_FONT_EPOCH.fetch_add(1, Ordering::AcqRel);
    if let Ok(mut cached) = SVG_FONT_DB.lock() {
        *cached = None;
    }
}

/// Current revision of the process-wide font mirror for lifetime tests.
#[cfg(any(test, feature = "test-support"))]
#[must_use]
pub fn svg_custom_font_epoch() -> u64 {
    SVG_CUSTOM_FONT_EPOCH.load(Ordering::Acquire)
}

/// Checks the actual cached SVG faces, ignoring similarly named fonts installed on the host.
#[cfg(feature = "test-support")]
#[must_use]
pub fn cached_svg_face_matches(family: &str, bytes: &[u8]) -> bool {
    SVG_FONT_DB.lock().is_ok_and(|cache| {
        cache.as_ref().is_some_and(|cached| {
            cached.db.faces().any(|face| {
                face.families.iter().any(|(name, _)| name == family)
                    && matches!(&face.source, usvg::fontdb::Source::Binary(data)
                        if data.as_ref().as_ref() == bytes)
            })
        })
    })
}

/// Returns the number of deduplicated custom font entries mirrored for `family_id`
/// (diagnostic / test visibility; immune to parallel tests registering other family IDs).
#[cfg(any(test, feature = "test-support"))]
#[must_use]
pub fn svg_custom_font_count_for_family(family_id: u16) -> usize {
    SVG_CUSTOM_FONTS.lock().map_or(0, |f| {
        f.keys().filter(|(id, _, _)| *id == family_id).count()
    })
}

/// Returns `true` when `bytes` begins with an SVG document (`<svg`, `<?xml`, `<!DOCTYPE`, or
/// leading XML comments followed by `<svg` within the first `1024` bytes).
#[must_use]
pub fn is_svg_payload(bytes: &[u8]) -> bool {
    let trimmed = strip_utf8_bom_and_ws(bytes);
    if trimmed.is_empty() || trimmed[0] != b'<' {
        return false;
    }
    if starts_with_svg_open_tag(trimmed) {
        return true;
    }
    let prefix = &trimmed[..trimmed.len().min(1024)];
    prefix.windows(4).enumerate().any(|(idx, window)| {
        window.eq_ignore_ascii_case(b"<svg")
            && prefix
                .get(idx + 4)
                .is_none_or(|&b| b.is_ascii_whitespace() || b == b'>' || b == b'/')
    })
}

/// Rasterizes an SVG document into a straight-alpha `RGBA8` [`RaviaDecodedImage`].
///
/// Unlike raster decoders, SVGs upscale cleanly so the longest output edge matches
/// `max_target_px` (clamped to `MAX_IMAGE_DIMENSION`), while `natural_width` / `natural_height`
/// record the SVG's logical `viewBox` size for intrinsic `taffy` sizing.
///
/// # Errors
/// Returns [`RaviaStatus::ImageTooLarge`], [`RaviaStatus::ImageDecodeFailed`], or
/// [`RaviaStatus::OutOfMemory`].
pub fn rasterize_svg(
    svg_bytes: &[u8],
    max_target_px: u32,
) -> Result<RaviaDecodedImage, RaviaStatus> {
    let cap = if max_target_px == 0 {
        DEFAULT_MAX_TARGET_PX
    } else {
        max_target_px.min(MAX_IMAGE_DIMENSION)
    };
    rasterize_svg_fit(svg_bytes, cap, cap)
}

/// Rasterizes an SVG document fitted inside asymmetric `(target_w, target_h)` physical pixel bounds
/// while preserving the SVG's `viewBox` aspect ratio and blocking all external filesystem `href`s.
///
/// # Errors
/// Returns [`RaviaStatus::InvalidArgument`], [`RaviaStatus::ImageTooLarge`],
/// [`RaviaStatus::ImageDecodeFailed`], or [`RaviaStatus::OutOfMemory`].
pub fn rasterize_svg_fit(
    svg_bytes: &[u8],
    target_w: u32,
    target_h: u32,
) -> Result<RaviaDecodedImage, RaviaStatus> {
    if svg_bytes.is_empty() {
        return Err(RaviaStatus::ImageDecodeFailed);
    }
    if svg_bytes.len() > MAX_SVG_INPUT_BYTES {
        return Err(RaviaStatus::ImageTooLarge);
    }
    if target_w == 0 || target_h == 0 {
        return Err(RaviaStatus::InvalidArgument);
    }

    let fontdb = if svg_contains_text_element(svg_bytes) {
        get_or_init_svg_fontdb()
    } else {
        Arc::new(usvg::fontdb::Database::new())
    };

    // Security guardrail (D7): disable all external string `href` loads (`resolve_string => None`)
    // so untrusted SVGs can never read arbitrary local filesystem files, while keeping inline
    // `data:` raster URIs working via `default_data_resolver()`.
    let options = usvg::Options {
        resources_dir: None,
        fontdb,
        image_href_resolver: usvg::ImageHrefResolver {
            resolve_data: usvg::ImageHrefResolver::default_data_resolver(),
            resolve_string: Box::new(|_, _| None),
        },
        ..usvg::Options::default()
    };

    let tree =
        usvg::Tree::from_data(svg_bytes, &options).map_err(|_| RaviaStatus::ImageDecodeFailed)?;
    let size = tree.size();
    let w = size.width();
    let h = size.height();
    if !w.is_finite() || !h.is_finite() || w <= 0.0 || h <= 0.0 {
        return Err(RaviaStatus::ImageDecodeFailed);
    }

    let max_dim_f = MAX_IMAGE_DIMENSION as f32;
    let natural_w = w.round().clamp(1.0, max_dim_f) as u32;
    let natural_h = h.round().clamp(1.0, max_dim_f) as u32;

    let cap_w = target_w.min(MAX_IMAGE_DIMENSION);
    let cap_h = target_h.min(MAX_IMAGE_DIMENSION);
    let scale = ((cap_w as f32) / w).min((cap_h as f32) / h);
    let dst_w = ((w * scale).round() as u32).clamp(1, cap_w);
    let dst_h = ((h * scale).round() as u32).clamp(1, cap_h);
    let expected_bytes = validate_image_dimensions(dst_w, dst_h)?;

    let mut pixmap = tiny_skia::Pixmap::new(dst_w, dst_h).ok_or(RaviaStatus::OutOfMemory)?;
    let transform = tiny_skia::Transform::from_scale(dst_w as f32 / w, dst_h as f32 / h);
    resvg::render(&tree, transform, &mut pixmap.as_mut());

    let rgba8 = unpremultiply_rgba8(pixmap.data(), expected_bytes);
    Ok(RaviaDecodedImage {
        natural_width: natural_w,
        natural_height: natural_h,
        decoded_width: dst_w,
        decoded_height: dst_h,
        rgba8,
    })
}

fn strip_utf8_bom_and_ws(mut bytes: &[u8]) -> &[u8] {
    if bytes.starts_with(&[0xEF, 0xBB, 0xBF]) {
        bytes = &bytes[3..];
    }
    while let Some(&first) = bytes.first() {
        if first.is_ascii_whitespace() {
            bytes = &bytes[1..];
        } else {
            break;
        }
    }
    bytes
}

fn starts_with_svg_open_tag(bytes: &[u8]) -> bool {
    bytes.len() >= 4
        && bytes[..4].eq_ignore_ascii_case(b"<svg")
        && bytes
            .get(4)
            .is_none_or(|&b| b.is_ascii_whitespace() || b == b'>' || b == b'/')
}

fn svg_contains_text_element(bytes: &[u8]) -> bool {
    bytes.windows(5).any(|w| w.eq_ignore_ascii_case(b"<text"))
        || bytes.windows(6).any(|w| w.eq_ignore_ascii_case(b"<tspan"))
}

fn get_or_init_svg_fontdb() -> Arc<usvg::fontdb::Database> {
    let epoch = SVG_CUSTOM_FONT_EPOCH.load(Ordering::Acquire);
    if let Ok(guard) = SVG_FONT_DB.lock() {
        if let Some(cached) = guard.as_ref() {
            if cached.epoch == epoch {
                return Arc::clone(&cached.db);
            }
        }
    }

    let mut db = usvg::fontdb::Database::new();
    db.load_system_fonts();
    if let Ok(fonts) = SVG_CUSTOM_FONTS.lock() {
        for font_data in fonts.values() {
            db.load_font_source(usvg::fontdb::Source::Binary(Arc::clone(font_data)));
        }
    }
    let db = Arc::new(db);
    if let Ok(mut guard) = SVG_FONT_DB.lock() {
        // Re-verify epoch inside the lock so a concurrent `clear_svg_custom_fonts()` is never
        // overwritten with a stale database pinning unloaded collectible-ALC font buffers.
        if SVG_CUSTOM_FONT_EPOCH.load(Ordering::Acquire) == epoch {
            *guard = Some(CachedSvgFontDb {
                epoch,
                db: Arc::clone(&db),
            });
        }
    }
    db
}

fn unpremultiply_rgba8(premul: &[u8], expected_bytes: usize) -> Vec<u8> {
    let mut out = vec![0_u8; expected_bytes];
    for (src, dst) in premul.chunks_exact(4).zip(out.chunks_exact_mut(4)) {
        let a = src[3];
        if a == 0 {
            continue;
        }
        if a == 255 {
            dst.copy_from_slice(src);
        } else {
            let a_u32 = u32::from(a);
            let half = a_u32 / 2;
            dst[0] = ((u32::from(src[0]) * 255 + half) / a_u32).min(255) as u8;
            dst[1] = ((u32::from(src[1]) * 255 + half) / a_u32).min(255) as u8;
            dst[2] = ((u32::from(src[2]) * 255 + half) / a_u32).min(255) as u8;
            dst[3] = a;
        }
    }
    out
}
