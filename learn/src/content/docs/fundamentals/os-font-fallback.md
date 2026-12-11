---
title: "Lazy OS System-Font Fallback"
description: "Rendering global non-Latin scripts (CJK, Arabic, Hebrew, Cyrillic, Devanagari, Thai) across macOS, iOS, and Android with 0 B startup dirty RAM and 0 B steady-state GC."
---

Ravia UI keeps cold start under 100 ms and resident memory under 35–45 MB by **never** calling `fontdb::load_system_fonts()` at startup. Instead, `ravia_native` maps only the primary OS sans-serif face on startup and resolves global scripts (Japanese, Simplified/Traditional Chinese, Korean, Arabic, Hebrew, Cyrillic, Devanagari, Thai, and other OS-installed scripts) **lazily on the first missing glyph (`glyph_id == 0`)**.

## How Lazy `0 B` Dirty-RAM Fallback Works

1. **Startup (`0` OS Queries, `0 B` Extra Dirty RAM):**
   - Only the platform's primary sans-serif font (`SFNS.ttf` on macOS, `SFUI.ttf` on iOS, `Roboto-Regular.ttf` on Android) and the tiny embedded Apache-2.0 ASCII fallback (`RaviaFallback-Regular.ttf`) are registered at context creation.
   - Pure Latin/ASCII screens perform **`0`** CoreText or Android NDK fallback queries.
2. **On-Demand Resolution on `glyph_id == 0`:**
   - **macOS & iOS:** Queries Apple CoreText (`CTFontCreateUIFontForLanguage` -> `CTFontCreateForStringWithLanguage` -> `kCTFontURLAttribute` + `CTFontCopyPostScriptName`), rejects `.LastResort`, and extracts only the exact single face inside `.ttc` font collections (such as `PingFang.ttc`, `AppleSDGothicNeo.ttc`, `Hiragino Sans GB.ttc`, `Kohinoor.ttc`, `Thonburi.ttc`) sharing one read-only `memmap2::Mmap` (`fontdb::Source::SharedFile`) per immutable `/System/Library/` file.
   - **Android (API 29+):** Dynamically resolves `libandroid.so` `AFontMatcher_*` and `AFont_*` via `dlopen`/`dlsym` on first miss, using `AFont_getCollectionIndex` for exact `.ttc` face selection and `swash` charmap verification (`charmap.map(ch) != 0`) to detect tofu-drawing responses. Older Android API 28 devices fall back to a lazy-cached read-only `mmap` probe across `/system/fonts/`.
   - **Mutable User Fonts (`SIGBUS`-Safe):** `memmap2::Mmap` is restricted exclusively to immutable OS partitions (`/System/Library/` on Apple; `/system/`, `/product/`, `/apex/`, `/vendor/` on Android). User-installed fonts outside those roots use size-capped (`<= 32 MiB`) `std::fs::read` (`Source::Binary`) so external file truncation can never trigger `SIGBUS`.
3. **Bounded Negative-Lookup Cache & `0 B` Steady-State GC:**
   - Unmapped scalars (such as Private Use Area `U+E000` or unassigned codepoints) are recorded in a bounded negative-lookup cache (`2,048` entries) so subsequent frames issue **`0`** OS re-queries and allocate **`0 B`** on the managed GC heap.
   - Unicode default-ignorable scalars (control chars, whitespace, ZWJ/ZWNJ, BiDi marks, variation selectors) are filtered before querying the OS.
4. **Order-Independent Bold & Italic Styling:**
   - Fallback faces are queried at regular `400` base weight and paired with Ravia's `swash` variable `wght` axis / `faux_bold` emboldening so `Regular -> Bold` and `Bold -> Regular` render identically without hijacking Latin `SFNS` glyphs.
   - When an upright-only non-Latin fallback font is rendered inside `<Text Class="italic">`, Ravia registers a style-matched face alias and applies `14°` `FAKE_ITALIC` skew while leaving native `Italic` / `Oblique` faces unskewed (zero double-shear).

## Interaction with `RaviaGoldenFont` & `RaviaOffscreenRenderer`

- **`RaviaTestHostOptions.UseDeterministicTestFont = true` (`RaviaGoldenSans`):** Latin/ASCII golden tests are fully covered by `RaviaGoldenSans` (`0` OS fallback queries, 100% bit-identical cross-OS golden PNGs). Non-Latin scalars absent from `RaviaGoldenSans` lazily resolve via OS fallback unless explicitly disabled via `RaviaGpuContext.SetOsFontFallbackEnabled(false)`.
- **`RaviaOffscreenRenderer`:** Automatically inherits lazy OS fallback (`enabled = true`) on its isolated `RaviaGpuContext` for zero-tofu PNG/JPEG export.
- **Mixed-Locale Han Unification:** `GlyphAtlas` initializes `cosmic-text` with the `"en-US"` locale; when both Japanese and Simplified Chinese fallback faces are loaded into the same context, shared Han ideographs follow `cosmic-text`'s `"en-US"` script preference while rendering crisp zero-tofu glyphs.

## Telemetry & Opt-Out API

[!code-csharp[LaneAW1Snippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneAW1Snippets.cs)]
