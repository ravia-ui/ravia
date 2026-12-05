//! Read-only `mmap` OS system-font and lazy color-emoji font discovery for macOS, iOS, and Android
//! (`0 B` dirty RAM via `fontdb::Source::SharedFile` + `memmap2::Mmap`).

use std::sync::Arc;

use cosmic_text::fontdb;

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

fn load_first_mmap_font(db: &mut fontdb::Database, candidates: &[&str]) -> Option<String> {
    for candidate in candidates {
        let path = std::path::Path::new(candidate);
        let Ok(file) = std::fs::File::open(path) else {
            continue;
        };

        // SAFETY: Read-only OS system font partitions (`/System/Library/Fonts`, `/system/fonts`)
        // are immutable for the lifetime of the process.
        let Ok(mmap) = (unsafe { memmap2::Mmap::map(&file) }) else {
            continue;
        };

        let shared: Arc<dyn AsRef<[u8]> + Sync + Send> = Arc::new(mmap);
        let ids = db.load_font_source(fontdb::Source::SharedFile(path.to_path_buf(), shared));
        if let Some(first_id) = ids.first().copied() {
            if let Some(face) = db.face(first_id) {
                if let Some((family, _)) = face.families.first() {
                    return Some(family.clone());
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
    let primary = load_first_mmap_font(db, SYSTEM_FONT_CANDIDATES);
    if primary.is_some() {
        let _ = load_first_mmap_font(db, SYSTEM_ITALIC_COMPANION_CANDIDATES);
    }
    primary
}

/// Lazily memory-maps the first available immutable OS color-emoji font into `db`.
#[must_use]
pub fn load_system_emoji_font(db: &mut fontdb::Database) -> Option<String> {
    load_first_mmap_font(db, SYSTEM_EMOJI_CANDIDATES)
}
