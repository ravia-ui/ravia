//! Read-only `mmap` OS system-font and lazy color-emoji font discovery for macOS, iOS, and Android
//! (`0 B` dirty RAM via `fontdb::Source::SharedFile` + `memmap2::Mmap`).

use std::io::Read;
use std::path::{Path, PathBuf};
use std::sync::Arc;

use cosmic_text::fontdb;

/// Shared immutable byte backing for a memory-mapped or heap-buffered font file.
pub type SharedFontBytes = Arc<dyn AsRef<[u8]> + Sync + Send>;

/// Maximum size (`32 MiB`) for `SIGBUS`-proof `std::fs::read` loading of mutable user-installed fonts
/// residing outside immutable OS system partitions.
pub const MAX_MUTABLE_FONT_BYTES: u64 = 32 * 1024 * 1024;

/// Backing metadata returned when lazily loading the OS color-emoji font so the fallback cache
/// can deduplicate its `PathBuf` without a second `mmap`.
pub struct LoadedEmojiFont {
    pub path: PathBuf,
    pub source: fontdb::Source,
    pub backing: SharedFontBytes,
}

/// Candidate immutable OS system sans-serif font paths ordered by preference per target platform.
#[cfg(target_os = "macos")]
const SYSTEM_FONT_CANDIDATES: &[&str] = &[
    "/System/Library/Fonts/SFNS.ttf",
    "/System/Library/Fonts/Helvetica.ttc",
];

/// Optional companion italic system sans-serif font paths (read-only `mmap`, `0 B` dirty RAM).
#[cfg(target_os = "macos")]
const SYSTEM_ITALIC_COMPANION_CANDIDATES: &[&str] = &["/System/Library/Fonts/SFNSItalic.ttf"];

/// Platforms without a separate italic system companion font file.
#[cfg(not(target_os = "macos"))]
const SYSTEM_ITALIC_COMPANION_CANDIDATES: &[&str] = &[];

/// Candidate immutable OS system sans-serif font paths for iOS and iOS Simulator.
#[cfg(target_os = "ios")]
const SYSTEM_FONT_CANDIDATES: &[&str] = &[
    "/System/Library/Fonts/CoreUI/SFUI.ttf",
    "/System/Library/Fonts/Core/SFNS.ttf",
    "/System/Library/Fonts/CoreAddition/Helvetica.ttc",
];

/// Candidate immutable OS system sans-serif font paths for Android.
#[cfg(target_os = "android")]
const SYSTEM_FONT_CANDIDATES: &[&str] = &[
    "/system/fonts/Roboto-Regular.ttf",
    "/system/fonts/DroidSans.ttf",
];

/// Platforms without curated read-only system-font paths fall back cleanly to the bundled font.
#[cfg(not(any(target_os = "macos", target_os = "ios", target_os = "android")))]
const SYSTEM_FONT_CANDIDATES: &[&str] = &[];

/// Candidate immutable OS color-emoji font paths (loaded lazily only when potential emoji appear).
#[cfg(target_os = "macos")]
const SYSTEM_EMOJI_CANDIDATES: &[&str] = &["/System/Library/Fonts/Apple Color Emoji.ttc"];

/// Candidate immutable OS color-emoji font paths for iOS and iOS Simulator.
#[cfg(target_os = "ios")]
const SYSTEM_EMOJI_CANDIDATES: &[&str] = &[
    "/System/Library/Fonts/Core/AppleColorEmoji@2x.ttc",
    "/System/Library/Fonts/CoreAddition/AppleColorEmoji-160px.ttc",
    "/System/Library/Fonts/Core/AppleColorEmoji.ttc",
];

/// Candidate immutable OS color-emoji font paths for Android.
#[cfg(target_os = "android")]
const SYSTEM_EMOJI_CANDIDATES: &[&str] = &["/system/fonts/NotoColorEmoji.ttf"];

/// Platforms without curated OS color-emoji paths rely on bundled fonts.
#[cfg(not(any(target_os = "macos", target_os = "ios", target_os = "android")))]
const SYSTEM_EMOJI_CANDIDATES: &[&str] = &[];

/// Returns `true` when `path` resides inside a read-only OS system font partition where `mmap`
/// cannot be truncated concurrently by user processes (zero `SIGBUS` risk, `0 B` dirty RAM).
#[must_use]
pub fn is_immutable_system_font_path(path: &Path) -> bool {
    #[cfg(target_vendor = "apple")]
    {
        path.starts_with("/System/Library/")
    }
    #[cfg(target_os = "android")]
    {
        path.starts_with("/system/")
            || path.starts_with("/product/")
            || path.starts_with("/apex/")
            || path.starts_with("/vendor/")
    }
    #[cfg(not(any(target_vendor = "apple", target_os = "android")))]
    {
        let _ = path;
        false
    }
}

/// Safely loads a font file backing: uses read-only `memmap2::Mmap` (`Source::SharedFile`, `0 B`
/// dirty RAM) on immutable OS system partitions and size-capped (`<= 32 MiB`) `std::fs::read`
/// (`Source::Binary`, `SIGBUS`-proof) for mutable user-installed font paths.
#[must_use]
pub fn load_font_source_safe(path: &Path) -> Option<(fontdb::Source, SharedFontBytes)> {
    let file = std::fs::File::open(path).ok()?;
    let meta = file.metadata().ok()?;
    if !meta.is_file() || meta.len() == 0 {
        return None;
    }

    if is_immutable_system_font_path(path) {
        // SAFETY: Verified above that `path` resides on an immutable OS system font partition
        // (`/System/Library/` on Apple, `/system/`/`/product/`/`/apex/`/`/vendor/` on Android).
        let mmap = unsafe { memmap2::Mmap::map(&file) }.ok()?;
        let shared: SharedFontBytes = Arc::new(mmap);
        let source = fontdb::Source::SharedFile(path.to_path_buf(), Arc::clone(&shared));
        return Some((source, shared));
    }

    if meta.len() > MAX_MUTABLE_FONT_BYTES {
        return None;
    }
    let mut bytes = Vec::new();
    file.take(MAX_MUTABLE_FONT_BYTES + 1)
        .read_to_end(&mut bytes)
        .ok()?;
    if bytes.is_empty() || (bytes.len() as u64) > MAX_MUTABLE_FONT_BYTES {
        return None;
    }
    let shared: SharedFontBytes = Arc::new(bytes);
    let source = fontdb::Source::Binary(Arc::clone(&shared));
    Some((source, shared))
}

fn load_first_mmap_font(
    db: &mut fontdb::Database,
    candidates: &[&str],
) -> Option<(String, LoadedEmojiFont)> {
    for candidate in candidates {
        let path = Path::new(candidate);
        let Some((source, backing)) = load_font_source_safe(path) else {
            continue;
        };

        let ids = db.load_font_source(source.clone());
        if let Some(first_id) = ids.first().copied() {
            if let Some(face) = db.face(first_id) {
                if let Some((family, _)) = face.families.first() {
                    return Some((
                        family.clone(),
                        LoadedEmojiFont {
                            path: path.to_path_buf(),
                            source,
                            backing,
                        },
                    ));
                }
            }
        }
    }

    None
}

/// Memory-maps the first available immutable OS system font (plus optional italic companion face)
/// into `db` and returns its family name.
#[must_use]
pub fn load_primary_system_font(db: &mut fontdb::Database) -> Option<String> {
    let primary = load_first_mmap_font(db, SYSTEM_FONT_CANDIDATES).map(|(fam, _)| fam);
    if primary.is_some() {
        let _ = load_first_mmap_font(db, SYSTEM_ITALIC_COMPANION_CANDIDATES);
    }
    primary
}

/// Lazily memory-maps the first available immutable OS color-emoji font into `db`, returning its
/// path and shared backing so the fallback cache deduplicates it without a second `mmap`.
#[must_use]
pub fn load_system_emoji_font(db: &mut fontdb::Database) -> Option<LoadedEmojiFont> {
    load_first_mmap_font(db, SYSTEM_EMOJI_CANDIDATES).map(|(_, loaded)| loaded)
}
