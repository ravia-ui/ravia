//! Lazy Apple CoreText OS font-fallback resolver for macOS and iOS (`0` startup calls,
//! `CfGuard` RAII `CFRelease` on every path, `.LastResort` & `hvgl`-only font rejection).

#![cfg(target_vendor = "apple")]

use std::ffi::{c_char, c_void, CStr};
use std::path::{Path, PathBuf};
use std::sync::{Arc, OnceLock};

use cosmic_text::fontdb;

use crate::system_font_fallback::{
    font_ref_is_swash_rasterizable, OsFallbackMatch, OsFallbackQuery,
};
use crate::system_fonts::{load_font_source_safe, SharedFontBytes};

type Boolean = u8;
type CFTypeRef = *const c_void;
type CFAllocatorRef = *const c_void;
type CFArrayRef = *const c_void;
type CFStringRef = *const c_void;
type CFURLRef = *const c_void;
type CTFontRef = *const c_void;
type CTFontDescriptorRef = *const c_void;

const K_CT_FONT_UI_FONT_SYSTEM: u32 = 2;
const K_CT_FONT_TRAIT_ITALIC: u32 = 1 << 0;
const K_CF_STRING_ENCODING_UTF8: u32 = 0x0800_0100;

const TAG_GLYF: usize = u32::from_be_bytes(*b"glyf") as usize;
const TAG_CFF: usize = u32::from_be_bytes(*b"CFF ") as usize;
const TAG_CFF2: usize = u32::from_be_bytes(*b"CFF2") as usize;
const TAG_COLR: usize = u32::from_be_bytes(*b"COLR") as usize;
const TAG_SBIX: usize = u32::from_be_bytes(*b"sbix") as usize;
const TAG_CBDT: usize = u32::from_be_bytes(*b"CBDT") as usize;

#[repr(C)]
#[derive(Copy, Clone)]
struct CFRange {
    location: isize,
    length: isize,
}

extern "C" {
    static kCFAllocatorDefault: CFAllocatorRef;
    static kCTFontURLAttribute: CFStringRef;

    fn CFRelease(cf: CFTypeRef);
    fn CFArrayGetCount(the_array: CFArrayRef) -> isize;
    fn CFArrayGetValueAtIndex(the_array: CFArrayRef, idx: isize) -> *const c_void;
    fn CFStringCreateWithCharacters(
        alloc: CFAllocatorRef,
        chars: *const u16,
        num_chars: isize,
    ) -> CFStringRef;
    fn CFStringGetCString(
        the_string: CFStringRef,
        buffer: *mut c_char,
        buffer_size: isize,
        encoding: u32,
    ) -> Boolean;
    fn CFURLGetFileSystemRepresentation(
        url: CFURLRef,
        resolve_against_base: Boolean,
        buffer: *mut u8,
        max_buf_len: isize,
    ) -> Boolean;

    fn CTFontCreateUIFontForLanguage(ui_type: u32, size: f64, language: CFStringRef) -> CTFontRef;
    fn CTFontCreateWithFontDescriptor(
        descriptor: CTFontDescriptorRef,
        size: f64,
        matrix: *const c_void,
    ) -> CTFontRef;
    fn CTFontCreateCopyWithSymbolicTraits(
        font: CTFontRef,
        size: f64,
        matrix: *const c_void,
        sym_trait_value: u32,
        sym_trait_mask: u32,
    ) -> CTFontRef;
    fn CTFontCreateForStringWithLanguage(
        current_font: CTFontRef,
        string: CFStringRef,
        range: CFRange,
        language: CFStringRef,
    ) -> CTFontRef;
    fn CTFontCopyDefaultCascadeListForLanguages(
        font: CTFontRef,
        language_pref_list: CFArrayRef,
    ) -> CFArrayRef;
    fn CTFontGetGlyphsForCharacters(
        font: CTFontRef,
        characters: *const u16,
        glyphs: *mut u16,
        count: isize,
    ) -> bool;
    fn CTFontCopyAvailableTables(font: CTFontRef, options: u32) -> CFArrayRef;
    fn CTFontCopyPostScriptName(font: CTFontRef) -> CFStringRef;
    fn CTFontCopyAttribute(font: CTFontRef, attribute: CFStringRef) -> CFTypeRef;
}

/// RAII wrapper guaranteeing deterministic `CFRelease` on every return path.
struct CfGuard(CFTypeRef);

impl CfGuard {
    const fn new(ptr: CFTypeRef) -> Option<Self> {
        if ptr.is_null() {
            None
        } else {
            Some(Self(ptr))
        }
    }

    const fn as_ptr(&self) -> CFTypeRef {
        self.0
    }
}

impl Drop for CfGuard {
    fn drop(&mut self) {
        if !self.0.is_null() {
            // SAFETY: `self.0` is an owned non-null CoreFoundation object from a Create/Copy call.
            unsafe {
                CFRelease(self.0);
            }
        }
    }
}

fn cf_string_to_rust(cf_str: CFStringRef) -> Option<String> {
    if cf_str.is_null() {
        return None;
    }
    let mut buf = [0_i8; 256];
    // SAFETY: `cf_str` is a valid non-null `CFStringRef` and `buf` has capacity 256 bytes.
    let ok = unsafe {
        CFStringGetCString(
            cf_str,
            buf.as_mut_ptr().cast::<c_char>(),
            buf.len().cast_signed(),
            K_CF_STRING_ENCODING_UTF8,
        )
    };
    if ok == 0 {
        return None;
    }
    // SAFETY: `CFStringGetCString` NUL-terminates `buf` whenever it returns non-zero.
    let cstr = unsafe { CStr::from_ptr(buf.as_ptr().cast::<c_char>()) };
    cstr.to_str().ok().map(str::to_owned)
}

fn cf_url_to_path(cf_url: CFURLRef) -> Option<PathBuf> {
    if cf_url.is_null() {
        return None;
    }
    let mut buf = [0_u8; 4096];
    // SAFETY: `cf_url` is a valid non-null `CFURLRef` and `buf` has capacity 4096 bytes.
    let ok = unsafe {
        CFURLGetFileSystemRepresentation(cf_url, 1, buf.as_mut_ptr(), buf.len().cast_signed())
    };
    if ok == 0 {
        return None;
    }
    let nul_pos = buf.iter().position(|&b| b == 0)?;
    if nul_pos == 0 {
        return None;
    }
    let path_str = std::str::from_utf8(&buf[..nul_pos]).ok()?;
    Some(PathBuf::from(path_str))
}

fn is_last_resort_font(ps_name: Option<&str>, path: &Path) -> bool {
    if ps_name.is_some_and(|name| name.contains("LastResort")) {
        return true;
    }
    path.file_name()
        .and_then(|n| n.to_str())
        .is_some_and(|name| {
            name.eq_ignore_ascii_case("LastResort.otf")
                || name.eq_ignore_ascii_case("LastResort.ttf")
        })
}

/// Checks via `CTFontCopyAvailableTables` whether `ct_font` exposes a `swash`-rasterizable
/// OpenType outline or color table (rejecting Apple `hvgl`-only fonts such as macOS 15+
/// `PingFangUI.ttc` without `mmap`ing them).
fn ct_font_is_swash_rasterizable(ct_font: CTFontRef) -> bool {
    // SAFETY: `ct_font` is a valid retained `CTFontRef`.
    let Some(tables) = CfGuard::new(unsafe { CTFontCopyAvailableTables(ct_font, 0) }) else {
        return false;
    };
    // SAFETY: `tables` is a valid `CFArrayRef` of `CTFontTableTag` values encoded as pointer-sized integers.
    let count = unsafe { CFArrayGetCount(tables.as_ptr()) };
    for idx in 0..count {
        // SAFETY: `0 <= idx < count`.
        let tag = unsafe { CFArrayGetValueAtIndex(tables.as_ptr(), idx) } as usize;
        if matches!(
            tag,
            TAG_GLYF | TAG_CFF | TAG_CFF2 | TAG_COLR | TAG_SBIX | TAG_CBDT
        ) {
            return true;
        }
    }
    false
}

fn extract_rasterizable_match(
    ct_font: CTFontRef,
    ps_name: Option<String>,
) -> Option<OsFallbackMatch> {
    if !ct_font_is_swash_rasterizable(ct_font) {
        return None;
    }
    if ps_name.as_deref().is_some_and(|n| n.contains("LastResort")) {
        return None;
    }

    // SAFETY: `ct_font` and `kCTFontURLAttribute` are valid non-null CF references.
    let url_cf = CfGuard::new(unsafe { CTFontCopyAttribute(ct_font, kCTFontURLAttribute) })?;
    let path = cf_url_to_path(url_cf.as_ptr())?;
    if is_last_resort_font(ps_name.as_deref(), &path) {
        return None;
    }

    Some(OsFallbackMatch {
        path,
        post_script_name: ps_name,
        collection_index: None,
        preloaded_backing: None,
    })
}

fn search_cascade_list_rasterizable(
    active_base: CTFontRef,
    utf16: &[u16],
) -> Option<OsFallbackMatch> {
    // SAFETY: `active_base` is a valid `CTFontRef`; null language list uses system defaults.
    let list = CfGuard::new(unsafe {
        CTFontCopyDefaultCascadeListForLanguages(active_base, std::ptr::null())
    })?;
    // SAFETY: `list` is a valid `CFArrayRef` of `CTFontDescriptorRef`.
    let count = unsafe { CFArrayGetCount(list.as_ptr()) };

    for idx in 0..count {
        // SAFETY: `0 <= idx < count`; borrowed element from `list`.
        let desc = unsafe { CFArrayGetValueAtIndex(list.as_ptr(), idx) };
        if desc.is_null() {
            continue;
        }
        // SAFETY: `desc` is a valid `CTFontDescriptorRef`.
        let Some(cand) =
            CfGuard::new(unsafe { CTFontCreateWithFontDescriptor(desc, 16.0, std::ptr::null()) })
        else {
            continue;
        };
        let mut glyphs = [0_u16; 2];
        // SAFETY: `cand` is valid; `utf16` and `glyphs` both have at least `utf16.len()` elements.
        let has_glyph = unsafe {
            CTFontGetGlyphsForCharacters(
                cand.as_ptr(),
                utf16.as_ptr(),
                glyphs.as_mut_ptr(),
                utf16.len().cast_signed(),
            )
        };
        if has_glyph && glyphs[0] != 0 {
            // SAFETY: `cand` is a valid retained `CTFontRef`.
            let cand_ps = CfGuard::new(unsafe { CTFontCopyPostScriptName(cand.as_ptr()) })
                .and_then(|g| cf_string_to_rust(g.as_ptr()));
            if let Some(hit) = extract_rasterizable_match(cand.as_ptr(), cand_ps) {
                return Some(hit);
            }
        }
    }
    None
}

#[cfg(target_os = "macos")]
const APPLE_RASTERIZABLE_CJK_FALLBACKS: &[&str] = &[
    "/System/Library/Fonts/Hiragino Sans GB.ttc",
    "/System/Library/Fonts/STHeiti Light.ttc",
    "/System/Library/Fonts/STHeiti Medium.ttc",
    "/System/Library/Fonts/Supplemental/Songti.ttc",
];

#[cfg(target_os = "ios")]
const APPLE_RASTERIZABLE_CJK_FALLBACKS: &[&str] = &[
    "/System/Library/Fonts/Core/HiraginoSansGB.ttc",
    "/System/Library/Fonts/LanguageSupport/STHeiti-Light.ttc",
    "/System/Library/Fonts/LanguageSupport/STHeiti-Medium.ttc",
];

#[cfg(not(any(target_os = "macos", target_os = "ios")))]
const APPLE_RASTERIZABLE_CJK_FALLBACKS: &[&str] = &[];

struct CachedRasterFallback {
    path: PathBuf,
    source: fontdb::Source,
    backing: SharedFontBytes,
}

static APPLE_CJK_RASTER_CACHE: OnceLock<Vec<CachedRasterFallback>> = OnceLock::new();

/// Secondary probe used ONLY when CoreText returns an `hvgl`-only font (such as macOS 15+
/// `PingFangUI.ttc`) and its cascade list yields no `swash`-rasterizable outline table.
fn probe_apple_rasterizable_cjk_fallback(ch: char) -> Option<OsFallbackMatch> {
    let entries = APPLE_CJK_RASTER_CACHE.get_or_init(|| {
        let mut loaded = Vec::new();
        for candidate in APPLE_RASTERIZABLE_CJK_FALLBACKS {
            let path = Path::new(candidate);
            if let Some((source, backing)) = load_font_source_safe(path) {
                loaded.push(CachedRasterFallback {
                    path: path.to_path_buf(),
                    source,
                    backing,
                });
            }
        }
        loaded
    });

    for entry in entries {
        let bytes = entry.backing.as_ref().as_ref();
        let mut idx = 0_u32;
        while let Some(font_ref) = swash::FontRef::from_index(bytes, idx as usize) {
            if font_ref.charmap().map(ch) != 0 && font_ref_is_swash_rasterizable(font_ref) {
                return Some(OsFallbackMatch {
                    path: entry.path.clone(),
                    post_script_name: None,
                    collection_index: Some(idx),
                    preloaded_backing: Some((entry.source.clone(), Arc::clone(&entry.backing))),
                });
            }
            idx = idx.saturating_add(1);
            if idx >= 32 {
                break;
            }
        }
    }
    None
}

/// Queries CoreText for the system fallback font covering `query.ch` (regular base weight `400`,
/// with optional italic symbolic trait preserving `.SFNS`/`.SFUI` cascade lists).
#[must_use]
pub fn query_os_font_fallback(query: OsFallbackQuery) -> Option<OsFallbackMatch> {
    // SAFETY: Creates the standard system UI font via CoreText (`macos(10.5), ios(3.2)`).
    let base_font = CfGuard::new(unsafe {
        CTFontCreateUIFontForLanguage(K_CT_FONT_UI_FONT_SYSTEM, 16.0, std::ptr::null())
    })?;

    // Derive italic copy via symbolic traits so CoreText preserves the system cascade list.
    let italic_font = if query.italic {
        // SAFETY: `base_font` is a valid retained `CTFontRef`; null return falls back to `base_font`.
        CfGuard::new(unsafe {
            CTFontCreateCopyWithSymbolicTraits(
                base_font.as_ptr(),
                0.0,
                std::ptr::null(),
                K_CT_FONT_TRAIT_ITALIC,
                K_CT_FONT_TRAIT_ITALIC,
            )
        })
    } else {
        None
    };
    let active_base = italic_font.as_ref().unwrap_or(&base_font);

    let mut utf16 = [0_u16; 2];
    let slice = query.ch.encode_utf16(&mut utf16);
    // SAFETY: `slice` is a valid UTF-16 buffer of `slice.len()` units copied by CoreFoundation.
    let cf_string = CfGuard::new(unsafe {
        CFStringCreateWithCharacters(
            kCFAllocatorDefault,
            slice.as_ptr(),
            slice.len().cast_signed(),
        )
    })?;

    let range = CFRange {
        location: 0,
        length: slice.len().cast_signed(),
    };
    // SAFETY: `active_base` and `cf_string` are valid retained CF objects; `range` is within bounds.
    // `CTFontCreateForStringWithLanguage` (`macos(10.9), ios(7.0)`) permits returning `currentFont`.
    let matched = CfGuard::new(unsafe {
        CTFontCreateForStringWithLanguage(
            active_base.as_ptr(),
            cf_string.as_ptr(),
            range,
            std::ptr::null(),
        )
    })?;

    // Early reject `.LastResort` so unmapped PUA/unassigned scalars go straight to the negative
    // cache without scanning cascade lists or probing CJK fallback files.
    // SAFETY: `matched` is a valid retained `CTFontRef`.
    let matched_ps = CfGuard::new(unsafe { CTFontCopyPostScriptName(matched.as_ptr()) })
        .and_then(|g| cf_string_to_rust(g.as_ptr()));
    if matched_ps
        .as_deref()
        .is_some_and(|name| name.contains("LastResort"))
    {
        return None;
    }

    if let Some(hit) = extract_rasterizable_match(matched.as_ptr(), matched_ps) {
        return Some(hit);
    }

    // If CoreText returned an `hvgl`-only font (e.g., macOS 15+ `PingFangUI.ttc`), walk its
    // cascade list and immutable rasterizable CJK fallbacks rather than accepting invisible glyphs.
    if let Some(hit) = search_cascade_list_rasterizable(active_base.as_ptr(), slice) {
        return Some(hit);
    }

    probe_apple_rasterizable_cjk_fallback(query.ch)
}
