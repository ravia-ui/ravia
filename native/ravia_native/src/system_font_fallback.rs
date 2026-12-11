//! Platform-agnostic lazy `0 B` dirty-RAM OS system-font fallback coordinator, `.ttc` single-face
//! extractor, bounded negative-lookup cache, and `GlyphAtlas` missing-glyph recovery helpers.

use std::collections::{BTreeMap, BTreeSet};
use std::path::PathBuf;
use std::sync::Arc;

use cosmic_text::{fontdb, FontSystem, Shaping, Stretch, Style as FontStyle, Weight};

use crate::atlas::GlyphAtlas;
use crate::system_fonts::{load_font_source_safe, LoadedEmojiFont, SharedFontBytes};

/// Maximum entries retained in the negative-lookup cache before deterministic clear-on-cap.
pub const MAX_NEGATIVE_CACHE_ENTRIES: usize = 2048;

/// Maximum distinct OS fallback font files mapped per [`GlyphAtlas`] context.
pub const MAX_MAPPED_FALLBACK_FILES: usize = 64;

/// Maximum OS fallback queries executed within a single shaping pass.
pub const MAX_OS_QUERIES_PER_PASS: usize = 16;

/// Maximum distinct missing scalars collected within a single shaping pass.
pub const MAX_MISSING_SCALARS_PER_PASS: usize = 64;

/// OS fallback query dispatched to the platform backend (order-independent regular `400` base).
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub struct OsFallbackQuery {
    /// Missing Unicode scalar value (`glyph_id == 0`).
    pub ch: char,
    /// `true` only when the active `cosmic-text` `Attrs` shapes with `FontStyle::Italic`.
    pub italic: bool,
}

/// Missing scalar paired with the exact `cosmic-text` `Attrs.style` used during shaping.
#[derive(Copy, Clone, Debug, Eq, PartialEq)]
pub(crate) struct MissingScalarRequest {
    pub ch: char,
    pub shaped_attrs_style: FontStyle,
}

/// Result returned by a platform OS fallback query before `swash` charmap verification.
#[derive(Clone)]
pub(crate) struct OsFallbackMatch {
    pub path: PathBuf,
    pub post_script_name: Option<String>,
    pub collection_index: Option<u32>,
    pub preloaded_backing: Option<(fontdb::Source, SharedFontBytes)>,
}

/// Outcome of inspecting `scratch_buffer` for `glyph_id == 0` clusters and resolving fallbacks.
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub(crate) struct FallbackResolution {
    /// `true` when at least one new `FaceInfo` was inserted into `fontdb::Database`.
    pub loaded_new_face: bool,
    /// `true` when `Shaping::Basic` missed a glyph already covered by a loaded face in `db`.
    pub needs_advanced_reshape: bool,
    /// `true` when unqueried non-negative missing scalars remained after `MAX_OS_QUERIES_PER_PASS`.
    pub hit_query_cap: bool,
}

/// Blittable OS font-fallback telemetry snapshot (`20` bytes, align `4`).
#[repr(C)]
#[derive(Copy, Clone, Debug, Default, Eq, PartialEq)]
pub struct RaviaFontFallbackStats {
    /// Cumulative OS fallback queries issued on this context (`0` on ASCII-only startup).
    pub os_query_count: u32,
    /// Number of OS fallback `FaceInfo` entries currently loaded in `fontdb::Database`.
    pub loaded_face_count: u32,
    /// Number of unmapped scalars currently stored in the bounded negative-lookup cache.
    pub negative_cache_entries: u32,
    /// Number of distinct OS fallback font files currently mapped/buffered.
    pub mapped_file_count: u32,
    /// `1` when lazy OS fallback is enabled, `0` when explicitly disabled.
    pub enabled: u8,
    /// Explicit alignment padding bytes (always `0`).
    pub reserved: [u8; 3],
}

const _: () = assert!(std::mem::size_of::<RaviaFontFallbackStats>() == 20);
const _: () = assert!(std::mem::align_of::<RaviaFontFallbackStats>() == 4);

struct MappedFileEntry {
    path_id: u32,
    source: fontdb::Source,
    backing: SharedFontBytes,
    is_emoji: bool,
}

struct ResolvedBacking {
    path_id: u32,
    source: fontdb::Source,
    backing: SharedFontBytes,
    pending_path: Option<PathBuf>,
}

/// Per-context lazy OS font-fallback state machine (`0 B` heap allocated at startup).
pub struct OsFontFallbackCache {
    enabled: bool,
    epoch: u64,
    os_query_count: u32,
    next_path_id: u32,
    mapped_files: BTreeMap<PathBuf, MappedFileEntry>,
    loaded_faces: BTreeMap<(u32, u32, u8), fontdb::ID>,
    loaded_face_ids: Vec<fontdb::ID>,
    native_face_styles: BTreeMap<fontdb::ID, FontStyle>,
    negative_cache: BTreeSet<u32>,
    missing_scratch: Vec<MissingScalarRequest>,
    newly_loaded_scratch: Vec<(SharedFontBytes, u32, FontStyle)>,
}

impl OsFontFallbackCache {
    /// Creates an empty zero-allocation OS font-fallback cache (`enabled = true`).
    #[must_use]
    pub const fn new() -> Self {
        Self {
            enabled: true,
            epoch: 0,
            os_query_count: 0,
            next_path_id: 1,
            mapped_files: BTreeMap::new(),
            loaded_faces: BTreeMap::new(),
            loaded_face_ids: Vec::new(),
            native_face_styles: BTreeMap::new(),
            negative_cache: BTreeSet::new(),
            missing_scratch: Vec::new(),
            newly_loaded_scratch: Vec::new(),
        }
    }

    /// Monotonic epoch incremented whenever OS fallback faces are loaded or purged.
    #[must_use]
    pub const fn epoch(&self) -> u64 {
        self.epoch
    }

    /// Returns `true` when lazy OS font fallback is active.
    #[must_use]
    pub const fn is_enabled(&self) -> bool {
        self.enabled
    }

    /// Returns `true` when `font_id` is a lazily loaded OS fallback face whose native OpenType
    /// `FontStyle` is `FontStyle::Normal` (so italic requests apply `CacheKeyFlags::FAKE_ITALIC`,
    /// while native `Italic`/`Oblique` fallback faces never receive double-shear).
    #[must_use]
    pub fn is_native_normal_face(&self, font_id: fontdb::ID) -> bool {
        self.native_face_styles.get(&font_id) == Some(&FontStyle::Normal)
    }

    /// Returns a blittable telemetry snapshot of lazy OS fallback state.
    #[must_use]
    pub fn stats(&self) -> RaviaFontFallbackStats {
        let non_emoji_mapped = self
            .mapped_files
            .values()
            .filter(|entry| !entry.is_emoji)
            .count();
        RaviaFontFallbackStats {
            os_query_count: self.os_query_count,
            loaded_face_count: self.loaded_face_ids.len() as u32,
            negative_cache_entries: self.negative_cache.len() as u32,
            mapped_file_count: non_emoji_mapped as u32,
            enabled: u8::from(self.enabled),
            reserved: [0; 3],
        }
    }

    /// Records the lazily loaded OS color-emoji file so fallback lookups reuse the same `Mmap`.
    pub(crate) fn register_preloaded_emoji(&mut self, emoji: LoadedEmojiFont) {
        if self.mapped_files.contains_key(&emoji.path) {
            return;
        }
        let path_id = self.next_path_id;
        self.next_path_id = self.next_path_id.wrapping_add(1).max(1);
        self.mapped_files.insert(
            emoji.path,
            MappedFileEntry {
                path_id,
                source: emoji.source,
                backing: emoji.backing,
                is_emoji: true,
            },
        );
    }

    pub(crate) fn record_negative(&mut self, ch: char) {
        if self.negative_cache.len() >= MAX_NEGATIVE_CACHE_ENTRIES {
            self.negative_cache.clear();
        }
        self.negative_cache.insert(ch as u32);
    }

    fn non_emoji_mapped_count(&self) -> usize {
        self.mapped_files.values().filter(|e| !e.is_emoji).count()
    }

    #[cfg(test)]
    pub(crate) fn inject_negative_for_test(&mut self, ch: char) {
        self.record_negative(ch);
    }

    #[cfg(test)]
    pub(crate) fn load_match_for_test(
        &mut self,
        db: &mut fontdb::Database,
        hit: OsFallbackMatch,
        req: MissingScalarRequest,
    ) -> bool {
        self.newly_loaded_scratch.clear();
        self.load_and_verify_fallback_face(db, hit, req)
    }

    #[cfg(test)]
    pub(crate) fn loaded_face_ids_for_test(&self) -> &[fontdb::ID] {
        &self.loaded_face_ids
    }

    fn resolve_backing_for_hit(&self, hit: &mut OsFallbackMatch) -> Option<ResolvedBacking> {
        if let Some(existing) = self.mapped_files.get(&hit.path) {
            return Some(ResolvedBacking {
                path_id: existing.path_id,
                source: existing.source.clone(),
                backing: Arc::clone(&existing.backing),
                pending_path: None,
            });
        }
        if self.non_emoji_mapped_count() >= MAX_MAPPED_FALLBACK_FILES {
            return None;
        }
        let (source, backing) = hit
            .preloaded_backing
            .take()
            .or_else(|| load_font_source_safe(&hit.path))?;
        Some(ResolvedBacking {
            path_id: self.next_path_id,
            source,
            backing,
            pending_path: Some(hit.path.clone()),
        })
    }

    fn load_and_verify_fallback_face(
        &mut self,
        db: &mut fontdb::Database,
        mut hit: OsFallbackMatch,
        req: MissingScalarRequest,
    ) -> bool {
        let Some(ResolvedBacking {
            path_id,
            source,
            backing,
            pending_path,
        }) = self.resolve_backing_for_hit(&mut hit)
        else {
            return false;
        };

        let mut tmp_db = fontdb::Database::new();
        let tmp_ids = tmp_db.load_font_source(source.clone());
        if tmp_ids.is_empty() {
            return false;
        }

        let Some(mut chosen) = select_exact_face_from_tmp(
            &tmp_db,
            &tmp_ids,
            backing.as_ref().as_ref(),
            req.ch,
            req.shaped_attrs_style,
            hit.post_script_name.as_deref(),
            hit.collection_index,
        ) else {
            return false;
        };

        // Mandatory `swash` charmap + rasterizability verification catches Android
        // `AFontMatcher_match` tofu fonts and Apple `hvgl`-only fonts (e.g. macOS 15+ `PingFangUI.ttc`).
        let maps_and_rasterizable =
            swash::FontRef::from_index(backing.as_ref().as_ref(), chosen.index as usize)
                .is_some_and(|f| f.charmap().map(req.ch) != 0 && font_ref_is_swash_rasterizable(f));
        if !maps_and_rasterizable {
            return false;
        }

        let native_style = chosen.style;
        chosen.weight = Weight::NORMAL;
        chosen.stretch = Stretch::Normal;

        let mut inserted_any = false;
        let target_style = req.shaped_attrs_style;
        let target_key = (path_id, chosen.index, style_tag(target_style));
        if let std::collections::btree_map::Entry::Vacant(vacant) =
            self.loaded_faces.entry(target_key)
        {
            let mut face_for_target = chosen.clone();
            face_for_target.style = target_style;
            if let Some(new_id) = push_face_info_and_get_id(db, face_for_target) {
                vacant.insert(new_id);
                self.loaded_face_ids.push(new_id);
                self.native_face_styles.insert(new_id, native_style);
                self.newly_loaded_scratch
                    .push((Arc::clone(&backing), chosen.index, target_style));
                inserted_any = true;
            }
        }

        // If an upright-only fallback face was requested under Italic, also register its Normal
        // companion so subsequent upright text reuses it with zero extra OS queries.
        if native_style == FontStyle::Normal && target_style == FontStyle::Italic {
            let normal_key = (path_id, chosen.index, style_tag(FontStyle::Normal));
            if let std::collections::btree_map::Entry::Vacant(vacant) =
                self.loaded_faces.entry(normal_key)
            {
                let mut face_for_normal = chosen;
                face_for_normal.style = FontStyle::Normal;
                if let Some(new_id) = push_face_info_and_get_id(db, face_for_normal) {
                    vacant.insert(new_id);
                    self.loaded_face_ids.push(new_id);
                    self.native_face_styles.insert(new_id, FontStyle::Normal);
                    self.newly_loaded_scratch.push((
                        Arc::clone(&backing),
                        face_for_normal_index(db, new_id),
                        FontStyle::Normal,
                    ));
                    inserted_any = true;
                }
            }
        }

        if inserted_any {
            if let Some(path) = pending_path {
                self.next_path_id = path_id.wrapping_add(1).max(1);
                self.mapped_files.insert(
                    path,
                    MappedFileEntry {
                        path_id,
                        source,
                        backing,
                        is_emoji: false,
                    },
                );
            }
            self.epoch = self.epoch.wrapping_add(1);
        }
        inserted_any
    }
}

impl Default for OsFontFallbackCache {
    fn default() -> Self {
        Self::new()
    }
}

fn face_for_normal_index(db: &fontdb::Database, id: fontdb::ID) -> u32 {
    db.face(id).map_or(0, |f| f.index)
}

const fn style_tag(style: FontStyle) -> u8 {
    match style {
        FontStyle::Normal => 0,
        FontStyle::Italic => 1,
        FontStyle::Oblique => 2,
    }
}

/// Returns `true` for control, whitespace, Unicode default-ignorable (`Cf`), joiner, `BiDi`,
/// variation-selector, tag, and noncharacter scalars that should never trigger OS fallback queries.
#[must_use]
pub(crate) fn is_ignorable_for_font_fallback(ch: char) -> bool {
    let u = ch as u32;
    if ch.is_control() || ch.is_whitespace() || (u & 0xFFFE) == 0xFFFE {
        return true;
    }
    matches!(
        u,
        0x00AD
            | 0x034F
            | 0x061C
            | 0x115F..=0x1160
            | 0x17B4..=0x17B5
            | 0x180B..=0x180F
            | 0x200B..=0x200F
            | 0x202A..=0x202E
            | 0x2060..=0x206F
            | 0x3164
            | 0xFDD0..=0xFDEF
            | 0xFE00..=0xFE0F
            | 0xFEFF
            | 0xFFA0
            | 0xFFF0..=0xFFF8
            | 0xE0000..=0xE0FFF
    )
}

const fn is_private_use(ch: char) -> bool {
    matches!(
        ch as u32,
        0xE000..=0xF8FF | 0xF0000..=0xFFFFD | 0x10_0000..=0x10_FFFD
    )
}

fn push_face_info_and_get_id(
    db: &mut fontdb::Database,
    face_info: fontdb::FaceInfo,
) -> Option<fontdb::ID> {
    let before: BTreeSet<fontdb::ID> = db.faces().map(|f| f.id).collect();
    db.push_face_info(face_info);
    db.faces().find(|f| !before.contains(&f.id)).map(|f| f.id)
}

/// Returns `true` when `font_ref` contains at least one OpenType outline or color-bitmap table
/// rasterizable by `swash` (`glyf`, `CFF `, `CFF2`, `COLR`, `sbix`, `CBDT`), rejecting Apple
/// proprietary `hvgl`-only fonts such as macOS 15+ `PingFangUI.ttc`.
#[must_use]
pub(crate) fn font_ref_is_swash_rasterizable(font_ref: swash::FontRef<'_>) -> bool {
    use swash::TableProvider;
    const RASTER_TAGS: [&[u8; 4]; 6] = [b"glyf", b"CFF ", b"CFF2", b"COLR", b"sbix", b"CBDT"];
    RASTER_TAGS
        .iter()
        .any(|tag| font_ref.table_by_tag(swash::tag_from_bytes(tag)).is_some())
}

fn select_exact_face_from_tmp(
    tmp_db: &fontdb::Database,
    tmp_ids: &[fontdb::ID],
    bytes: &[u8],
    ch: char,
    desired_style: FontStyle,
    post_script_name: Option<&str>,
    collection_index: Option<u32>,
) -> Option<fontdb::FaceInfo> {
    if let Some(target_ps) = post_script_name {
        for &id in tmp_ids {
            if let Some(face) = tmp_db.face(id) {
                if face.post_script_name == target_ps {
                    return Some(face.clone());
                }
            }
        }
    }

    if let Some(target_idx) = collection_index {
        for &id in tmp_ids {
            if let Some(face) = tmp_db.face(id) {
                if face.index == target_idx {
                    return Some(face.clone());
                }
            }
        }
    }

    // Fallback selection: first face in the collection that maps `ch`, ranked by style & weight 400.
    let mut best: Option<(fontdb::FaceInfo, (u8, u16))> = None;
    for &id in tmp_ids {
        let Some(face) = tmp_db.face(id) else {
            continue;
        };
        let maps = swash::FontRef::from_index(bytes, face.index as usize)
            .is_some_and(|f| f.charmap().map(ch) != 0 && font_ref_is_swash_rasterizable(f));
        if !maps {
            continue;
        }
        let style_rank = u8::from(face.style != desired_style);
        let weight_diff = face.weight.0.abs_diff(400);
        let score = (style_rank, weight_diff);
        if best
            .as_ref()
            .is_none_or(|(_, best_score)| score < *best_score)
        {
            best = Some((face.clone(), score));
        }
    }
    best.map(|(face, _)| face)
}

fn db_has_face_mapping_scalar(
    db: &fontdb::Database,
    ch: char,
    shaped_attrs_style: FontStyle,
) -> bool {
    for face in db.faces() {
        if face.style != shaped_attrs_style || face.stretch != Stretch::Normal {
            continue;
        }
        let found = db
            .with_face_data(face.id, |data, idx| {
                swash::FontRef::from_index(data, idx as usize)
                    .is_some_and(|f| f.charmap().map(ch) != 0)
            })
            .unwrap_or(false);
        if found {
            return true;
        }
    }
    false
}

#[cfg(target_vendor = "apple")]
fn platform_query_os_font_fallback(query: OsFallbackQuery) -> Option<OsFallbackMatch> {
    crate::system_font_fallback_apple::query_os_font_fallback(query)
}

#[cfg(target_os = "android")]
fn platform_query_os_font_fallback(query: OsFallbackQuery) -> Option<OsFallbackMatch> {
    crate::system_font_fallback_android::query_os_font_fallback(query)
}

#[cfg(not(any(target_vendor = "apple", target_os = "android")))]
const fn platform_query_os_font_fallback(_query: OsFallbackQuery) -> Option<OsFallbackMatch> {
    None
}

impl GlyphAtlas {
    /// Returns the combined monotonic font epoch across custom fonts and lazy OS fallback faces.
    #[must_use]
    pub(crate) const fn combined_font_epoch(&self) -> u64 {
        self.font_registry.epoch() ^ self.os_fallback.epoch().rotate_left(17)
    }

    /// Returns a blittable telemetry snapshot of lazy OS font fallback activity on this context.
    #[must_use]
    pub fn font_fallback_stats(&self) -> RaviaFontFallbackStats {
        self.os_fallback.stats()
    }

    /// Enables or disables lazy OS system-font fallback on this context.
    ///
    /// Toggling from `true` to `false` removes all previously loaded OS fallback faces from
    /// `fontdb::Database`, rebuilds `FontSystem` over the surviving database so cached `Arc<Font>`
    /// handles drop immediately, and invalidates all 5 shaping caches. Returns `true` if the state
    /// changed so callers can also invalidate `RaviaContext::layout_cache`.
    pub fn set_os_fallback_enabled(&mut self, enabled: bool) -> bool {
        if self.os_fallback.enabled == enabled {
            return false;
        }
        self.os_fallback.enabled = enabled;
        if !enabled {
            if !self.os_fallback.loaded_face_ids.is_empty() {
                let db = self.font_system.db_mut();
                for &id in &self.os_fallback.loaded_face_ids {
                    db.remove_face(id);
                }
                let surviving_db =
                    std::mem::replace(self.font_system.db_mut(), fontdb::Database::new());
                self.font_system =
                    FontSystem::new_with_locale_and_db("en-US".to_string(), surviving_db);
                self.os_fallback.loaded_faces.clear();
                self.os_fallback.loaded_face_ids.clear();
                self.os_fallback.native_face_styles.clear();
            }
            self.os_fallback
                .mapped_files
                .retain(|_, entry| entry.is_emoji);
        }
        self.os_fallback.epoch = self.os_fallback.epoch.wrapping_add(1);
        self.invalidate_shaping_caches();
        true
    }

    /// Inspects `self.scratch_buffer` for missing (`glyph_id == 0`) glyphs after plain-text shaping
    /// and lazily resolves OS fallback fonts when needed.
    pub(crate) fn resolve_os_fallback_after_shape(
        &mut self,
        used_shaping: Shaping,
        shaped_attrs_style: FontStyle,
    ) -> FallbackResolution {
        let mut budget = MAX_OS_QUERIES_PER_PASS;
        self.resolve_os_fallback_with_style_resolver(used_shaping, &mut budget, |_| {
            shaped_attrs_style
        })
    }

    /// Inspects `self.scratch_buffer` for missing (`glyph_id == 0`) glyphs after rich-text shaping
    /// (resolving each glyph's owning span's shaped `FontStyle`) and lazily loads OS fallback fonts,
    /// sharing `remaining_queries` across multiple directional runs of a single text layout pass.
    pub(crate) fn resolve_os_fallback_after_rich_shape_budgeted(
        &mut self,
        used_shaping: Shaping,
        span_styles: &[FontStyle],
        default_style: FontStyle,
        remaining_queries: &mut usize,
    ) -> FallbackResolution {
        self.resolve_os_fallback_with_style_resolver(used_shaping, remaining_queries, |metadata| {
            span_styles.get(metadata).copied().unwrap_or(default_style)
        })
    }

    fn collect_missing_scalars_from_scratch<F>(&mut self, resolve_style: F) -> (bool, bool)
    where
        F: Fn(usize) -> FontStyle,
    {
        let mut has_missing = false;
        'scan: for run in self.scratch_buffer.layout_runs() {
            for glyph in run.glyphs {
                if glyph.glyph_id == 0 {
                    has_missing = true;
                    break 'scan;
                }
            }
        }
        if !has_missing {
            return (false, false);
        }

        self.os_fallback.missing_scratch.clear();
        let mut overflowed_collect = false;
        'collect: for run in self.scratch_buffer.layout_runs() {
            for glyph in run.glyphs {
                if glyph.glyph_id != 0 {
                    continue;
                }
                let Some(slice) = run.text.get(glyph.start..glyph.end) else {
                    continue;
                };
                let style = resolve_style(glyph.metadata);
                for ch in slice.chars() {
                    if is_ignorable_for_font_fallback(ch)
                        || self.os_fallback.negative_cache.contains(&(ch as u32))
                    {
                        continue;
                    }
                    let req = MissingScalarRequest {
                        ch,
                        shaped_attrs_style: style,
                    };
                    if self.os_fallback.missing_scratch.contains(&req) {
                        continue;
                    }
                    if self.os_fallback.missing_scratch.len() >= MAX_MISSING_SCALARS_PER_PASS {
                        overflowed_collect = true;
                        break 'collect;
                    }
                    self.os_fallback.missing_scratch.push(req);
                }
            }
        }
        (
            !self.os_fallback.missing_scratch.is_empty(),
            overflowed_collect,
        )
    }

    fn resolve_os_fallback_with_style_resolver<F>(
        &mut self,
        used_shaping: Shaping,
        remaining_queries: &mut usize,
        resolve_style: F,
    ) -> FallbackResolution
    where
        F: Fn(usize) -> FontStyle,
    {
        if !self.os_fallback.enabled {
            return FallbackResolution::default();
        }
        let (has_work, overflowed_collect) =
            self.collect_missing_scalars_from_scratch(resolve_style);
        if !has_work {
            return FallbackResolution::default();
        }

        // Stable partition in-place: prioritize real scripts (non-PUA) strictly ahead of PUA so
        // unmapped PUA symbols never starve real scripts behind `MAX_OS_QUERIES_PER_PASS`.
        self.os_fallback
            .missing_scratch
            .sort_by_key(|req| u8::from(is_private_use(req.ch)));

        self.os_fallback.newly_loaded_scratch.clear();
        let mut outcome = FallbackResolution {
            loaded_new_face: false,
            needs_advanced_reshape: false,
            hit_query_cap: overflowed_collect,
        };

        for idx in 0..self.os_fallback.missing_scratch.len() {
            let req = self.os_fallback.missing_scratch[idx];
            if self.os_fallback.negative_cache.contains(&(req.ch as u32)) {
                continue;
            }
            if self
                .os_fallback
                .newly_loaded_scratch
                .iter()
                .any(|(backing, face_idx, reg_style)| {
                    *reg_style == req.shaped_attrs_style
                        && swash::FontRef::from_index(backing.as_ref().as_ref(), *face_idx as usize)
                            .is_some_and(|f| f.charmap().map(req.ch) != 0)
                })
            {
                continue;
            }
            if used_shaping == Shaping::Basic
                && db_has_face_mapping_scalar(self.font_system.db(), req.ch, req.shaped_attrs_style)
            {
                outcome.needs_advanced_reshape = true;
                continue;
            }
            if *remaining_queries == 0 {
                outcome.hit_query_cap = true;
                break;
            }

            *remaining_queries -= 1;
            self.os_fallback.os_query_count = self.os_fallback.os_query_count.saturating_add(1);
            let query = OsFallbackQuery {
                ch: req.ch,
                italic: req.shaped_attrs_style == FontStyle::Italic,
            };

            let loaded = platform_query_os_font_fallback(query).is_some_and(|hit| {
                self.os_fallback
                    .load_and_verify_fallback_face(self.font_system.db_mut(), hit, req)
            });

            if loaded {
                outcome.loaded_new_face = true;
                outcome.needs_advanced_reshape = true;
            } else {
                self.os_fallback.record_negative(req.ch);
            }
        }

        if outcome.loaded_new_face {
            self.invalidate_shaping_caches();
        }
        outcome
    }
}
