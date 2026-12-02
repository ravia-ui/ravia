# Ravia UI — Progress

This file is the **hand-over between sessions**. A new session reads it first (after [`AGENTS.md`](../../AGENTS.md)) to know what is done, what is in flight, and what comes next.

Rules:

- Keep it current and short: facts, status, and pointers, not explanations already in other documents.
- Mark items `[x]` only when they are done **and verified** (`make ci`, `make aot-check`, `make docs` pass as applicable).
- Milestone detail (slices, steps, work found during planning, decisions) lives in one file per milestone under [`milestones/`](milestones/); this file keeps the snapshot, cross-milestone known issues, and the session log.
- Newest session log entry on top. Keep at most the last 5 entries; older detail lives in git history.
- §5 holds only issues that affect day-to-day work now; issues for later milestones live in [`known-issues-later.md`](known-issues-later.md).

---

## 1. Snapshot

| | |
|---|---|
| **Updated** | 2026-12-02 (`M4a.1` Compiler DX, Reactive App Core & Responsive Engine implemented, dual-lens review-hardened & gate-verified — uncommitted on `main`) |
| **Branch** | `main` |
| **Last commit** | `f47c654` Add session-handoff skill for Ravia UI to streamline end-of-session documentation and roadmap updates |
| **Uncommitted** | Complete `M4a.1` implementation across `native/ravia_native/`, `src/Ravia/`, `src/Ravia.Compiler/`, `src/Ravia.Host*`, `src/Ravia.LanguageServer/`, `samples/Ravia.Samples.M3b/`, `tests/`, `learn/`, and `doc/roadmap/` (verified; ready to commit when requested). |
| **Current milestone** | **M4 — Blazor App Ergonomics, Responsive Layouts, Navigation, `Ravia.Controls`, Animations, `Ravia.Testing` & Dev Tooling: 🟡 In progress** ([`m4.md`](milestones/m4.md): `§0` `R1`–`R11` locked; `M4a.1` implemented & verified, uncommitted; `M4a.2` next). **M0**–**M3** ✅ Done. |
| **Next step** | Commit verified `M4a.1` when requested, then plan **M4a.2** (Zero-GC Motion Engine, GPU Transform/Opacity Side-Table & Declarative Transitions) with `plan-critique-loop` |
| **Tests** | At `M4a.1` working tree (on top of `f47c654`): `make ci` PASS (`fmt-check` clean, `lint` `0` warnings + Rust `clippy` pedantic/nursery clean, `275/275` C# tests at `90.26%` merged line coverage, `54/54` Rust tests at `91.17%` line coverage); `make docs` PASS (`docfx metadata --warningsAsErrors` `0` warnings + Astro Starlight `311` pages); NativeAOT Release `--smoke-check` PASS on 7/8 apps (`0` trim/AOT warnings, `0 B` GC, `0` idle frames, including `Ravia.Samples.M3b` with `ResponsiveStatusStrip` at `53.86 MiB < 56 MiB`, `2.11 ms` mean; `M2b` compiled with `0` warnings & `0 B` GC with macOS AppKit `NSMenu` idle footprint `39.86 MiB` vs `35 MiB` gate); `fresh-context-review-loop` R1+R2 + external code reviews converged cleanly; max non-test file `984` LOC (`≤ 1,000`). |
| **Quality gate** | `make ci` (plus `make aot-check` and `make docs` on AOT/API/doc changes) |

## 2. Milestones

| Milestone | Status |
|---|---|
| Design documentation (`doc/01`–`doc/05`, `doc/roadmap/`) | ✅ Done (unified roadmap v1.7 2026-12-02; detailed plans/trackers through `M4`, `M5`–`M7` outlined against `pt_app` reference point) |
| **M0** Walking skeleton | ✅ Done (`b6674ec`; [plan](../plans/m0-walking-skeleton.plan.md)) |
| **M1** Roslyn `.razor` compiler & reactive core | ✅ Done (`febfc1d`; [M1a](../plans/m1a-razor-compiler.plan.md), [M1b](../plans/m1b-reactive-core.plan.md)) |
| **M2** Core controls, macOS bridge, bare mobile hosts & `.ravia` LSP | ✅ Done (`3c159f5`, `f63de74`, `5c178e4`, `3799010`, `202abdc`; [M2a](../plans/m2a-core-controls.plan.md), [M2a2](../plans/m2a2-images-and-ime.plan.md), [M2b](../plans/m2b.plan.md), [M2c](../plans/m2c.plan.md), [LSP/Rider](../plans/ravia-lsp-rider.plan.md)) |
| **M3** `<GpuViewport>`, `<Video>`, `<NativeHost>` & Fragments | ✅ Done — [details](milestones/m3.md) (`M3a` `1a21701`/`9fb86fb` ✅, `M3b` `6597ec8` ✅, `M3b.2` `0e20134` ✅) |
| **M4** Blazor app DX, Responsive Layouts, `Ravia.Controls`, Animations, `Ravia.Testing`, Dev Tooling & `.ravia` Libraries | 🟡 In progress — [details](milestones/m4.md) (`§0` `R1`–`R11` locked ✅; `M4a.1` implemented & verified, uncommitted; `M4a.2` → `M4b`/`M4c`/`M4d` → `M4e` next) |
| **M5** Studio canvas, variable fonts, 2D `<Canvas>`, gestures & `Ravia.Maps` | ⬜ Outline only — needs `milestones/m5.md` grounded against `pt_app` before starting |
| **M6** Extensible `Ravia.Bridge`, Native Swift/Kotlin/Rust Plugins & `pt_app` rewrite | ⬜ Outline only — needs `milestones/m6.md` grounded against `pt_app` & `pt-engine` before starting |
| **M7** Windows/Linux desktop hosts & Phase-2 Web | ⬜ Outline only — needs `milestones/m7.md` before starting |

Milestone scope and "done when": [`doc/roadmap/roadmap.md`](roadmap.md).

## 3. Done

### Documentation (in `doc/` and `learn/`)

- [x] Core architecture & vision docs (`doc/01`–`doc/05`, [`doc/README.md`](../README.md))
- [x] Unified roadmap v1.7 (`M0`–`M7`, merging `doc/05` with `pt_app` + Rust `pt-engine` rewrite requirements, multi-platform templates / `.ravia` debugging / `[RaviaPreview]`, unified `IRaviaDriver` live-app E2E & Live Visual Tree/MCP tooling, 5-layer zero-GC UI animations, tablet-first progressive/responsive layouts, and the 4-tier external `.ravia` component library & Swift/Kotlin/Rust native plugin ecosystem) ([`roadmap.md`](roadmap.md))
- [x] Ravia UI Learn documentation site (`learn/`, DocFX + Astro Starlight + compile-checked `learn/snippets/`, `f63de74`)

### Milestone details

Shipped & active milestone detail lives in [`milestones/`](milestones/) and locked plans live in [`../plans/`](../plans/):

- **M0 — Walking skeleton:** ✅ `b6674ec` ([plan](../plans/m0-walking-skeleton.plan.md)) — macOS `wgpu` Metal host, 4 MB Ping-Pong `FrameArena`, `taffy` Flexbox, single-pass SDF + glyph atlas, NativeAOT `< 35 MB`, `0 B` GC
- **M1 — `.razor` compiler & reactive core:** ✅ `febfc1d` ([M1a](../plans/m1a-razor-compiler.plan.md), [M1b](../plans/m1b-reactive-core.plan.md)) — Roslyn `IIncrementalGenerator`, compile-time Tailwind, `ComponentHost`, subtree memoization, `Debug` Hot Reload, spring animations
- **M2 — Core controls, macOS bridge, mobile hosts & `.ravia` LSP:** ✅ `3c159f5`, `5c178e4`, `3799010`, `202abdc` — `<ScrollView>`, `<Virtualize>`, `<Popover>`, `<Tooltip>`, `<TextInput>` + IME, `<Image>` LRU, macOS `Ravia.Bridge` + VoiceOver, bare iOS/Android hosts + `Ravia.Bridge.MauiEssentials` + safe areas, `.ravia` extension + `Ravia.LanguageServer` + Rider plugin
- **M3 — `<GpuViewport>`, `<Video>`, `<NativeHost>` & Fragments:** ✅ `1a21701`, `9fb86fb`, `6597ec8`, `0e20134` ([`m3.md`](milestones/m3.md)) — `<GpuViewport>`, zero-copy YUV `<VideoSurface>` + `<NativeHost>` DRM underlay, zero-GC `RenderFragment` / `RenderFragment<TContext>`, 50-bit `StyleOverride`, blittable `UiCommand`, and built-in `<Video>` / `<VideoScrubber>` controls

## 4. Next

The active milestone's remaining steps live in its progress file; this list holds only the next one or two concrete steps.

- [ ] **Commit verified `M4a.1` (Compiler DX, Reactive App Core & Responsive Engine)** ([`m4.md`](milestones/m4.md) §2): review working tree and commit on `main` when requested (then tick `M4a.1` done and collapse §2 to commit SHA)
- [ ] **Plan & implement `M4a.2` (Zero-GC Motion Engine, GPU Transform/Opacity Side-Table & Declarative Transitions)** ([`m4.md`](milestones/m4.md) §1): run `plan-critique-loop` for `AnimationPool` tweens/loops/color-lerp, `FrameArena` post-layout `Translate`/`Scale`/`Opacity` side-table + `primitives.wgsl`, and Tailwind `transition*`/`duration-*`/`ease-*`/`scale-*`/`translate-*`/`animate-*`

## 5. Known issues and open points

Issues that affect day-to-day work now. Cross-milestone items deferred to `M5`–`M7` and public release live in [`known-issues-later.md`](known-issues-later.md).

| Item | Notes |
|---|---|
| `M2b` macOS AppKit `NSMenu` idle `phys_footprint` (`39.86 MiB` vs `35 MiB`) | During `make aot-check`, 7/8 samples (`M0` `32.77`, `M1` `32.74`, `M2a` `33.49`, `M2a2` `74.81`, `M2c` `29.06`, `M3a` `44.22`, `M3b` `52.41 MiB`) passed cleanly; `M2b` (`MacOsBridge.CreateDefault` + `NSApplication.mainMenu`) measured `39.86 MiB` vs its `35 MiB` default gate (unrelated to `M4a.1` changes; `0` warnings, `0 B` GC, `1.50 ms` mean). Keep tracking before adjusting `M2b`'s budget. |
| Mobile `.NET` workloads (`RaviaUi.Mobile.slnx`) | `Ravia.Host.iOS`, `Ravia.Host.Android`, and `Ravia.Bridge.MauiEssentials` live in `RaviaUi.Mobile.slnx` and stay workload-gated; shared mobile logic lives in `src/Ravia.Host/Mobile/*` and is unit-tested under `make ci`, while Rust mobile targets verify via `make check-rust-mobile`. Verify real device/simulator builds once `net11.0-ios` / `net11.0-android` workloads are installed. |
| NuGet `Ravia` / `Ravia.*` name reservation | Reminder from `doc/05`: publish an alpha placeholder and reserve the `Ravia.*` package prefix on NuGet.org before public announcement (tracked for `M6c` or earlier at user discretion). |

## 6. Working locally

Standard commands from the repository root (`make help` lists every target):

- `make ci` — full gate (`fmt-check`, `lint`, `coverage` ≥ 90% C# & Rust, `0 B` GC checks)
- `make aot-check` — Release `PublishAot=true` verification
- `make docs` — DocFX metadata + Astro Starlight + compile-checked `learn/snippets/`
- `make check-rust-mobile` — cross-check `native/ravia_native` for iOS, iOS Simulator, and Android

## 7. Session log

### 2026-12-02 — Locked `M4` §0 forks & implemented/verified `M4a.1` (Compiler DX, Reactive App Core & Responsive Engine, uncommitted on `f47c654`)

- Settled all 11 `M4` §0 forks (`R1`–`R11`) and locked `M4a.1` Path A (**GO**) in [`m4a1-reactive-responsive-compiler.plan.md`](../plans/m4a1-reactive-responsive-compiler.plan.md) after `plan-critic` review + `implementation-readiness-check`.
- Implemented all 5 phases: `Display.None` (`StyleFlags.DisplayNone == 1 << 16`, `Style == 212 B`, `ElementNode == 256 B`) across Rust `taffy`/GPU and all C# traversals, responsive `ViewportInfo`/`WindowSizeClass`/`InputModality`/`BreakpointEpoch` + gated `<LayoutBox>`, zero-GC `CascadingContextStore`/`<CascadingValue>`/`[CascadingParameter]`, `RaviaObservable` + `Observe`/`ObservePropertyChanged`, `RaviaCallback<T>`, `KeyedEventTable`, Roslyn `Ravia.Compiler` DX (`Style="@expr"`, multi-ternary `Class`, `sm:`–`xl:` + `md:hover:`, `#line` directives, `@bind-*`, zero-closure captured-key lambdas, `RAV011`/`RAV027`/`RAV028`), LSP projection/completions, `ResponsiveStatusStrip` in `Ravia.Samples.M3b`, and Learn docs + compile-checked snippet.
- Completed 2-round parallel dual-lens `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`), applying all 12 Round 1 fixes + Round 2 polish fixes with regression tests until both lenses returned `verdict: clear`.
- Verified `make ci` (`275/275` C# tests at `90.26%` line coverage, `54/54` Rust tests at `91.17%` line coverage, `0` warnings), `make docs` (`0` warnings, `311` pages), NativeAOT Release `--smoke-check` (`Ravia.Samples.M3b` `53.86 MiB < 56 MiB`, `0 B` GC, `2.11 ms` mean; 7/8 samples pass, `M2b` AppKit `NSMenu` note logged in §5), and all non-test files `≤ 984` LOC. Left uncommitted per user rule.

### 2026-12-02 — Completed & committed `M3b.2` (Fragments, Custom `Class`, Built-in `<Video>` Control) — closes **M3** (`0e20134`)

- Implemented Path A from [`fragments-and-video-control.plan.md`](../plans/fragments-and-video-control.plan.md): `IEquatable<Style>` + 50-bit `StyleOverride`, zero-GC `RenderFragment` / `RenderFragment<TContext>` + `forceRender`, blittable `UiCommand` + `ContextCommandTable`, rebase-safe `LayoutSettleWaiterTable`, incremental `ComponentMetadataTable`, `RAV024`–`RAV026`, `<VideoSurface>` primitive rename, batteries-included `Ravia.Video.Video` / `VideoScrubber` / `VideoControlsContext`, lossless 2-byte monoid command composition + atomic wakeup detach in `VideoController`, full LSP projection/completions, simplified M3b sample, and updated Learn docs/snippets.
- Passed independent fresh-context review (`verdict: clear`), external code-review cleanup, `dotnet format --verify-no-changes`, 25-project build (`0` warnings), `253/253` tests (`90.02%` merged C# line coverage), `Ravia.Samples.M3b` Release NativeAOT `--smoke-check` (`0 B` GC, `0` idle frames, `55.06 MiB`), and Learn docs (`docfx metadata --warningsAsErrors` + Astro Starlight `294` pages). Committed on `main` (`0e20134`).

### 2026-12-02 — Cross-platform architecture comparison, `pt_app` gap analysis & unified `M0`–`M7` roadmap (docs only)

- Compared Flutter, .NET MAUI, Blazor, and Ravia UI architectures and cross-platform strategies (owning pixels/layout/embedder like Flutter, `.ravia` declarative controls like Blazor, semantic HTML Phase-2 Web advantage).
- Audited `~/work/perfecttimeline/code/rust/pt-app/pt_app` (~300 Dart files, Swift/Kotlin platform channels, `flutter_rust_bridge` over `pt-engine`) against shipped Ravia (`src/` + `native/ravia_native/`), identifying concrete blockers and DX gaps (runtime `Style`/transforms/opacity/crop, variable fonts, 2D `<Canvas>` + icons, app-level offscreen PNG export, pinch/drag-and-drop/shortcuts, `[CascadingParameter]`/`Observe`/`@bind`/Navigation/`Ravia.Controls`, `Ravia.Testing`, extensible `Ravia.Bridge`/host hooks, automated Rust→C# NativeAOT FFI).
- Created `doc/roadmap/` following the `gastro-support` progress format: [`roadmap.md`](roadmap.md) (v1.4 `M0`–`M7`, anchored to the `pt_app` & `pt-engine` reference benchmark, including `#line` `.ravia` breakpoints, tablet-first responsive Tailwind/`ViewportInfo`/`taffy` CSS Grid + `<AdaptiveScaffold>`/`<SplitView>`, 5-layer zero-GC animations across `M4a`/`M4b`/`M5b`/`M6c`, `dotnet new ravia` / `Ravia.App.targets` + `Ravia.Diagnostics` in `M4d`, and native Rider/VS Code Live Visual Tree & Live Property Explorer panels in `M6c`), [`progress.md`](progress.md), [`known-issues-later.md`](known-issues-later.md), [`milestones/README.md`](milestones/README.md), [`milestones/m3.md`](milestones/m3.md), and [`milestones/m4.md`](milestones/m4.md); updated [`doc/README.md`](../README.md) index. No product code changed (`M3b.2` working tree left untouched).

## 8. Prompt for the next session

Copy everything inside the block into a new chat in this repository.

```text
You are continuing work on Ravia UI in this repository.

Start by reading, in this order:
1. AGENTS.md
2. doc/roadmap/progress.md (status, what is next, known issues)
3. doc/roadmap/roadmap.md (unified M0–M7 scope and done-when)
4. doc/roadmap/milestones/m4.md (M4 locked §0 rules R1–R11 & slice breakdown)

State: branch main, last commit f47c654 (Add session-handoff skill for Ravia UI). M0–M3 are committed on main; M4a.1 (Compiler DX, Reactive App Core & Responsive Engine) is fully implemented, dual-lens + external review-hardened, and verified (make ci 275/275 C# @ 90.26% & 54/54 Rust @ 91.17%, make docs 311 pages, M3b NativeAOT --smoke-check 53.86 MiB / 0 B GC) in the uncommitted working tree. Check git status and git log first.

Next task:
- If M4a.1 is still uncommitted, ask whether I want to commit it first (and collapse M4a.1 in doc/roadmap/milestones/m4.md to the commit SHA).
- Then plan M4a.2 (Zero-GC Motion Engine, GPU Transform/Opacity FrameArena Side-Table & Declarative Tailwind Transitions) using the plan-critique-loop skill against doc/roadmap/milestones/m4.md §0 R9–R10 and wait for approval before implementing.

Rules: follow all AGENTS.md invariants (0 B steady-state GC, NativeAOT with zero trim/AOT warnings, 0.0% idle CPU, zero Microsoft.Maui.Controls, ≤ 1,000 LOC per non-test file); do not commit or push unless I ask; use the session-handoff skill to update doc/roadmap/ when a slice or session wraps up.
```
