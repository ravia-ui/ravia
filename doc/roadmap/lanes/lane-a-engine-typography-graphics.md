# Lane A — Native Engine, Global Typography & 2D Vector Graphics

| | |
|---|---|
| **Status** | ⬜ Ready for Wave 1 (after `0.1.0-alpha.3` baseline commit) |
| **Owned Paths (Read/Write)** | `native/ravia_native/`, `src/Ravia.Gpu/`, `src/Ravia/Canvas/`, `tests/Ravia.Gpu.Tests/` (or new `tests/Ravia.Tests/LaneA*.cs`), `learn/snippets/Ravia.Learn.Snippets/LaneA*Snippets.cs`, and this file |
| **Off-Limits (Read-Only)** | `src/Ravia.Compiler/`, `src/Ravia.LanguageServer/`, `src/Ravia.Controls/`, `src/Ravia.Host*/`, `src/Ravia.Bridge*/`, `src/Ravia.Cli/`, `RaviaUi.slnx`, `doc/roadmap/progress.md` |
| **Master Roadmap** | [`../flutter-parity-parallel-roadmap.md`](../flutter-parity-parallel-roadmap.md) |

---

## 1. Wave Queue & Checklist

- [ ] **Wave 1 (`A1` — `M7a.1`): Lazy `0 B` Dirty-RAM OS System-Font Fallback (`macOS`, `iOS`, `Android`)**
  - Keep startup `system_fonts.rs` footprint unchanged (`0 B` dirty RAM—never call `fontdb::load_system_fonts()`).
  - When shaping encounters a missing glyph codepoint (`glyph_id == 0`) across registered `<RaviaFont>` faces and primary Latin/Emoji fonts, lazily query the OS font fallback table for that scalar:
    - **macOS & iOS:** CoreText `CTFontCreateForString` -> `CTFontCopyAttribute(..., kCTFontURLAttribute)` -> read-only `mmap` (`fontdb::Source::SharedFile`) + negative-lookup cache (`HashSet<char>` / script-block cache so missing codepoints never re-query per frame).
    - **Android (API 29+):** NDK `ASystemFontIterator` / `AMatchingFont` (`libandroid.so` `dlsym` with API 28 `/system/fonts/fonts.xml` or curated `NotoSansCJK`/`NotoNaskhArabic`/`NotoSansDevanagari` read-only `mmap` fallback).
  - Verify CJK (Japanese/Chinese/Korean), Arabic, Hebrew, Cyrillic, Devanagari, and Thai render zero-tofu glyphs in `RaviaHeadlessRenderer` with `0 B` steady-state GC.
- [ ] **Wave 2 (`A2` — `M7a.2`): Unicode BiDi (`UAX #9`) & RTL Text Shaping *(depends on `A1`)***
  - Replace the LTR-only line stepper (`x_pen += step`) in `native/ravia_native/src/atlas_rich.rs` (`shape_prewrapped_rich_lines`) with `unicode-bidi` level resolution and visual run reordering across wrapped paragraphs and multi-span `<RichText>`.
  - Support `TextDirection` (`Ltr`, `Rtl`, `Auto` first-strong heuristic), `TextAlign.Start`/`End`, RTL Flexbox row mirroring (`taffy`), and bidirectional hit-testing/selection/caret rects (`atlas_caret.rs`, `atlas_rich_query.rs`).
- [ ] **Wave 3 (`A3` — `M8b`): General 2D `<Canvas>` Bezier Paths, `DrawText`, Animated GIF/WebP & `Ravia.Lottie`**
  - Add zero-GC `CanvasPath` (`MoveTo`, `LineTo`, `QuadTo`, `CubicTo`, `ArcTo`, `Close`, SVG path data) with GPU tessellation, gradient fills/strokes, blend modes, and `DrawText` on `CanvasDrawContext`.
  - Add frame-scheduled Animated GIF / Animated WebP / APNG decoding (`0.0%` idle CPU when offscreen/paused), AVIF/HEIC decode hooks, build-time `ASTC`/`BC7` texture loading, and opt-in `Ravia.Lottie` (`thorvg`/`velato`).

---

## 2. Copy-Paste Agent Prompts

### Wave 1 Prompt (`A1` — Lazy OS System-Font Fallback)

```text
You are working as the **Lane A (Native Engine & Global Typography)** agent in an isolated git worktree of Ravia UI. Other agents are working concurrently in other worktrees on this same Mac.

Start by reading, in order:
1. AGENTS.md (and load the `ravia-rust` + `ravia-csharp` skills)
2. doc/roadmap/flutter-parity-parallel-roadmap.md
3. doc/roadmap/lanes/README.md
4. doc/roadmap/lanes/lane-a-engine-typography-graphics.md
5. native/ravia_native/src/system_fonts.rs, atlas_fonts.rs, atlas.rs, atlas_rich.rs

Strict Multi-Agent Lane Boundaries:
- You may ONLY edit files under `native/ravia_native/`, `src/Ravia.Gpu/` (only if an FFI diagnostic/test helper is strictly needed; prefer 0 C-ABI struct changes!), new `tests/Ravia.Tests/LaneAW1FontFallbackTests.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneAW1Snippets.cs`, a dedicated Learn doc page if appropriate, and `doc/roadmap/lanes/lane-a-engine-typography-graphics.md`.
- Do NOT edit `ElementNode`/`Style` C-ABI sizes, `src/Ravia.Compiler/`, `src/Ravia.Controls/`, `src/Ravia.Host*/`, `RaviaUi.slnx`, or `doc/roadmap/progress.md`.
- While working, run fast scoped tests ONLY (`cargo fmt --manifest-path native/Cargo.toml --all -- --check`, `cargo clippy --manifest-path native/Cargo.toml --all-targets -- -D warnings`, `cargo test --manifest-path native/Cargo.toml`, `make check-rust-mobile`, and `dotnet test tests/Ravia.Tests/Ravia.Tests.csproj --filter LaneAW1`). Do NOT run full `make ci` or `make aot-check` concurrently while sibling worktrees are active.

Your Task (Wave 1 — Slice A1: Lazy 0-Dirty-RAM OS System-Font Fallback):
1. Run `plan-critique-loop` first to write and lock `doc/plans/lane-a-w1-os-font-fallback.plan.md` (and `.review.md`) covering macOS/iOS CoreText (`CTFontCreateForString`) + Android NDK (`ASystemFontIterator` via `dlsym` with API 28 `/system/fonts/` read-only `mmap` fallback), negative-lookup caching so unmapped scalars never re-probe per frame, thread/FFI safety, and `0 B` startup dirty-RAM regression proof.
2. Once decisions are locked (GO), implement `A1`, add Rust + C# headless pixel/glyph tests for CJK, Arabic, Hebrew, Cyrillic, Devanagari, and Thai (`0 B` steady-state GC, `<= 1,000` LOC per non-test file), run `implement-review-fix` (scoped to your lane tests + `check-rust-mobile`), tick `A1` in `doc/roadmap/lanes/lane-a-engine-typography-graphics.md`, and stop for coordinator serial merge.
```

### Wave 2 Prompt (`A2` — Unicode BiDi & RTL Shaping)

```text
You are working as the **Lane A (Native Engine & Global Typography)** agent in an isolated git worktree of Ravia UI (`A1` OS font fallback is merged on `main`).

Read `AGENTS.md` (`ravia-rust` + `ravia-csharp`), `doc/roadmap/flutter-parity-parallel-roadmap.md`, `doc/roadmap/lanes/README.md`, and `doc/roadmap/lanes/lane-a-engine-typography-graphics.md`. Respect Lane A's strict directory boundaries and scoped-test rules (coordinate any tiny C-ABI `Direction` flag check before editing `Style.cs`/`ElementNode.cs`).

Your Task (Wave 2 — Slice A2: Unicode BiDi UAX #9 & RTL Text Shaping):
1. Run `plan-critique-loop` for `doc/plans/lane-a-w2-bidi-rtl.plan.md` replacing `atlas_rich.rs`'s LTR-only `shape_prewrapped_rich_lines` pen advance with full UAX #9 bidirectional paragraph/span reordering (`unicode-bidi`), `Ltr`/`Rtl`/`Auto` first-strong directionality, `TextAlign.Start`/`End`, mixed LTR+RTL selection & caret geometry (`atlas_caret.rs`, `atlas_rich_query.rs`), and RTL Flexbox mirroring.
2. Implement with `0 B` steady-state GC, verify Arabic/Hebrew + mixed English/number paragraphs headlessly, run scoped Rust + C# tests & `make check-rust-mobile`, update `lane-a-engine-typography-graphics.md`, and stop for coordinator serial merge.
```

### Wave 3 Prompt (`A3` — Vector `<Canvas>` Bezier Paths, `DrawText`, Animated Images & Lottie)

```text
You are working as the **Lane A (Native Engine & 2D Graphics)** agent in an isolated git worktree of Ravia UI.

Read `AGENTS.md` (`ravia-rust` + `ravia-csharp`), `doc/roadmap/flutter-parity-parallel-roadmap.md`, `doc/roadmap/lanes/README.md`, and `doc/roadmap/lanes/lane-a-engine-typography-graphics.md`. Respect Lane A's directory boundaries and scoped-test rules.

Your Task (Wave 3 — Slice A3: Bezier `CanvasPath`, `DrawText`, Animated GIF/WebP & Lottie):
1. Run `plan-critique-loop` for `doc/plans/lane-a-w3-canvas-paths-animated-media.plan.md` covering zero-GC `CanvasPath` (`MoveTo`/`LineTo`/`QuadTo`/`CubicTo`/`ArcTo`/SVG path tessellation), gradient brushes & `DrawText` in `CanvasDrawContext`, demand-driven Animated GIF/WebP decoding (`0.0%` idle CPU when paused/offscreen), and opt-in Lottie vector animation rendering.
2. Implement, verify with headless pixel + `0 B` GC tests, update `lane-a-engine-typography-graphics.md`, and stop for coordinator serial merge.
```
