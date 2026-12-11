//! Lazy Android OS font-fallback resolver:
//! - API 29+: runtime `dlopen("libandroid.so")` + `dlsym` (`AFontMatcher_*` / `AFont_*`, `OnceLock`)
//! - API 28: lazy-cached read-only `mmap` probe across curated AOSP `/system/fonts/` files.

#![cfg(target_os = "android")]

use std::ffi::{c_char, c_int, c_void, CStr};
use std::path::{Path, PathBuf};
use std::sync::{Arc, OnceLock};

use cosmic_text::fontdb;

use crate::system_font_fallback::{
    font_ref_is_swash_rasterizable, OsFallbackMatch, OsFallbackQuery,
};
use crate::system_fonts::{load_font_source_safe, SharedFontBytes};

#[cfg(target_pointer_width = "64")]
const RTLD_NOW: c_int = 0x0002;
#[cfg(target_pointer_width = "32")]
const RTLD_NOW: c_int = 0x0000;
const RTLD_LOCAL: c_int = 0x0000;

#[repr(C)]
struct AFontMatcher {
    _opaque: [u8; 0],
}

#[repr(C)]
struct AFont {
    _opaque: [u8; 0],
}

#[link(name = "dl")]
extern "C" {
    fn dlopen(filename: *const c_char, flags: c_int) -> *mut c_void;
    fn dlsym(handle: *mut c_void, symbol: *const c_char) -> *mut c_void;
}

struct AndroidFontApi {
    matcher_create: unsafe extern "C" fn() -> *mut AFontMatcher,
    matcher_destroy: unsafe extern "C" fn(*mut AFontMatcher),
    matcher_set_style: unsafe extern "C" fn(*mut AFontMatcher, u16, bool),
    matcher_match: unsafe extern "C" fn(
        *const AFontMatcher,
        *const c_char,
        *const u16,
        u32,
        *mut u32,
    ) -> *mut AFont,
    font_get_file_path: unsafe extern "C" fn(*const AFont) -> *const c_char,
    font_get_collection_index: unsafe extern "C" fn(*const AFont) -> usize,
    font_close: unsafe extern "C" fn(*mut AFont),
}

// SAFETY: Function pointers resolved from process-global `libandroid.so` are immutable and thread-safe.
unsafe impl Send for AndroidFontApi {}
// SAFETY: Function pointers resolved from process-global `libandroid.so` are immutable and thread-safe.
unsafe impl Sync for AndroidFontApi {}

static ANDROID_FONT_API: OnceLock<Option<AndroidFontApi>> = OnceLock::new();

struct AFontMatcherGuard<'a> {
    api: &'a AndroidFontApi,
    ptr: *mut AFontMatcher,
}

impl Drop for AFontMatcherGuard<'_> {
    fn drop(&mut self) {
        if !self.ptr.is_null() {
            // SAFETY: `self.ptr` was created by `AFontMatcher_create` and has not been destroyed.
            unsafe {
                (self.api.matcher_destroy)(self.ptr);
            }
        }
    }
}

struct AFontGuard<'a> {
    api: &'a AndroidFontApi,
    ptr: *mut AFont,
}

impl Drop for AFontGuard<'_> {
    fn drop(&mut self) {
        if !self.ptr.is_null() {
            // SAFETY: `self.ptr` was returned by `AFontMatcher_match` and has not been closed.
            unsafe {
                (self.api.font_close)(self.ptr);
            }
        }
    }
}

fn load_symbol(handle: *mut c_void, name: &CStr) -> Option<*mut c_void> {
    // SAFETY: `handle` is a live `dlopen` handle for `libandroid.so` and `name` is NUL-terminated.
    let ptr = unsafe { dlsym(handle, name.as_ptr()) };
    if ptr.is_null() {
        None
    } else {
        Some(ptr)
    }
}

fn resolve_android_font_api() -> Option<&'static AndroidFontApi> {
    ANDROID_FONT_API
        .get_or_init(|| {
            // SAFETY: Loads system `libandroid.so` with Bionic architecture-accurate `RTLD_NOW | RTLD_LOCAL`.
            let handle = unsafe { dlopen(c"libandroid.so".as_ptr(), RTLD_NOW | RTLD_LOCAL) };
            if handle.is_null() {
                return None;
            }

            let matcher_create = load_symbol(handle, c"AFontMatcher_create")?;
            let matcher_destroy = load_symbol(handle, c"AFontMatcher_destroy")?;
            let matcher_set_style = load_symbol(handle, c"AFontMatcher_setStyle")?;
            let matcher_match = load_symbol(handle, c"AFontMatcher_match")?;
            let font_get_file_path = load_symbol(handle, c"AFont_getFontFilePath")?;
            let font_get_collection_index = load_symbol(handle, c"AFont_getCollectionIndex")?;
            let font_close = load_symbol(handle, c"AFont_close")?;

            // SAFETY: All 7 symbol signatures match the frozen Android NDK API 29+ headers
            // (`<android/font_matcher.h>` and `<android/font.h>`).
            unsafe {
                Some(AndroidFontApi {
                    matcher_create: std::mem::transmute::<
                        *mut c_void,
                        unsafe extern "C" fn() -> *mut AFontMatcher,
                    >(matcher_create),
                    matcher_destroy: std::mem::transmute::<
                        *mut c_void,
                        unsafe extern "C" fn(*mut AFontMatcher),
                    >(matcher_destroy),
                    matcher_set_style: std::mem::transmute::<
                        *mut c_void,
                        unsafe extern "C" fn(*mut AFontMatcher, u16, bool),
                    >(matcher_set_style),
                    matcher_match: std::mem::transmute::<
                        *mut c_void,
                        unsafe extern "C" fn(
                            *const AFontMatcher,
                            *const c_char,
                            *const u16,
                            u32,
                            *mut u32,
                        ) -> *mut AFont,
                    >(matcher_match),
                    font_get_file_path: std::mem::transmute::<
                        *mut c_void,
                        unsafe extern "C" fn(*const AFont) -> *const c_char,
                    >(font_get_file_path),
                    font_get_collection_index: std::mem::transmute::<
                        *mut c_void,
                        unsafe extern "C" fn(*const AFont) -> usize,
                    >(font_get_collection_index),
                    font_close: std::mem::transmute::<
                        *mut c_void,
                        unsafe extern "C" fn(*mut AFont),
                    >(font_close),
                })
            }
        })
        .as_ref()
}

fn query_android_ndk_matcher(
    api: &AndroidFontApi,
    query: OsFallbackQuery,
) -> Option<OsFallbackMatch> {
    // SAFETY: Creates an owned `AFontMatcher` released by `AFontMatcherGuard`.
    let matcher_ptr = unsafe { (api.matcher_create)() };
    if matcher_ptr.is_null() {
        return None;
    }
    let matcher = AFontMatcherGuard {
        api,
        ptr: matcher_ptr,
    };

    // SAFETY: `matcher.ptr` is non-null; regular base weight `400` with requested italic flag.
    unsafe {
        (api.matcher_set_style)(matcher.ptr, 400, query.italic);
    }

    let mut utf16 = [0_u16; 2];
    let slice = query.ch.encode_utf16(&mut utf16);
    let mut run_len: u32 = 0;

    // SAFETY: `matcher.ptr` is valid, `"sans-serif"` is NUL-terminated, `slice` has exact encoded
    // UTF-16 length (`1` for BMP, `2` for supplementary planes), and `run_len` is writable.
    let font_ptr = unsafe {
        (api.matcher_match)(
            matcher.ptr.cast_const(),
            c"sans-serif".as_ptr(),
            slice.as_ptr(),
            slice.len() as u32,
            &raw mut run_len,
        )
    };
    if font_ptr.is_null() {
        return None;
    }
    let font = AFontGuard { api, ptr: font_ptr };

    // SAFETY: `font.ptr` is non-null; pointer remains valid until `AFontGuard` drops.
    let path_ptr = unsafe { (api.font_get_file_path)(font.ptr.cast_const()) };
    if path_ptr.is_null() {
        return None;
    }
    // SAFETY: Verified `path_ptr` is non-null and NUL-terminated per NDK contract.
    let path_str = unsafe { CStr::from_ptr(path_ptr) }.to_str().ok()?;
    if path_str.is_empty() {
        return None;
    }

    // SAFETY: `font.ptr` is non-null.
    let collection_index =
        u32::try_from(unsafe { (api.font_get_collection_index)(font.ptr.cast_const()) }).ok()?;

    Some(OsFallbackMatch {
        path: PathBuf::from(path_str),
        post_script_name: None,
        collection_index: Some(collection_index),
        preloaded_backing: None,
    })
}

const API28_SYSTEM_FONT_CANDIDATES: &[&str] = &[
    "/system/fonts/NotoSansCJK-Regular.ttc",
    "/system/fonts/NotoNaskhArabic-Regular.ttf",
    "/system/fonts/NotoNaskhArabicUI-Regular.ttf",
    "/system/fonts/NotoSansArabic-Regular.ttf",
    "/system/fonts/NotoSansHebrew-Regular.ttf",
    "/system/fonts/NotoSansDevanagari-Regular.ttf",
    "/system/fonts/NotoSansDevanagariUI-Regular.ttf",
    "/system/fonts/NotoSansThai-Regular.ttf",
    "/system/fonts/NotoSansThaiUI-Regular.ttf",
    "/system/fonts/NotoSansBengali-Regular.ttf",
    "/system/fonts/NotoSansTamil-Regular.ttf",
    "/system/fonts/NotoSansSymbols-Regular-Subsetted.ttf",
    "/system/fonts/DroidSansFallback.ttf",
];

struct CachedApi28Font {
    path: PathBuf,
    source: fontdb::Source,
    backing: SharedFontBytes,
}

static API28_PROBED_FONTS: OnceLock<Vec<CachedApi28Font>> = OnceLock::new();

fn query_android_api28_fallback(query: OsFallbackQuery) -> Option<OsFallbackMatch> {
    let candidates = API28_PROBED_FONTS.get_or_init(|| {
        let mut loaded = Vec::new();
        for candidate in API28_SYSTEM_FONT_CANDIDATES {
            let path = Path::new(candidate);
            if let Some((source, backing)) = load_font_source_safe(path) {
                loaded.push(CachedApi28Font {
                    path: path.to_path_buf(),
                    source,
                    backing,
                });
            }
        }
        loaded
    });

    for entry in candidates {
        let bytes = entry.backing.as_ref().as_ref();
        let mut idx = 0_u32;
        while let Some(font_ref) = swash::FontRef::from_index(bytes, idx as usize) {
            if font_ref.charmap().map(query.ch) != 0 && font_ref_is_swash_rasterizable(font_ref) {
                return Some(OsFallbackMatch {
                    path: entry.path.clone(),
                    post_script_name: None,
                    collection_index: Some(idx),
                    preloaded_backing: Some((entry.source.clone(), Arc::clone(&entry.backing))),
                });
            }
            idx = idx.saturating_add(1);
            if idx >= 64 {
                break;
            }
        }
    }

    None
}

/// Queries Android's OS font fallback for `query.ch` (API 29+ `AFontMatcher`, or lazy-cached
/// API 28 `/system/fonts/` read-only `mmap` probe).
#[must_use]
pub fn query_os_font_fallback(query: OsFallbackQuery) -> Option<OsFallbackMatch> {
    resolve_android_font_api().map_or_else(
        || query_android_api28_fallback(query),
        |api| query_android_ndk_matcher(api, query),
    )
}
