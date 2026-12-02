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
| **Updated** | 2026-12-02 (unified `M0`–`M7` roadmap and `doc/roadmap/` progress tracker created; `M3b.2` Fragments & `<Video>` control in working tree) |
| **Branch** | `main` |
| **Last commit** | `6597ec8` Add support for video playback and native host integration, including new Video and NativeHost components, and enhance aspect ratio handling (`M3b`) |
| **Uncommitted** | `M3b.2` implementation ([`fragments-and-video-control.plan.md`](../plans/fragments-and-video-control.plan.md): `RenderFragment`, `StyleOverride`, `ContextCommandTable`, `Ravia.Video/Controls/`, compiler/LSP/sample/docs/tests) plus this new `doc/roadmap/` folder and `doc/README.md` index update. Check `git status` and `git log`. |
| **Current milestone** | **M3 — `<GpuViewport>`, `<Video>`, `<NativeHost>` & Fragments: 🟡 in progress** ([`m3.md`](milestones/m3.md)): `M3a` (`1a21701`, `9fb86fb`) and `M3b` (`6597ec8`) committed; `M3b.2` (Fragments, custom component `Class`, built-in `<Video>` control) implemented in working tree, pending final verification & commit. **M2** ✅ (`3c159f5`, `f63de74`, `5c178e4`, `3799010`, `202abdc`), **M1** ✅ (`febfc1d`), **M0** ✅ (`b6674ec`). |
| **Next step** | Verify and commit `M3b.2` (`make ci`, `make aot-check`, `make docs`) to close `M3`; then lock `M4` §0 forks in [`m4.md`](milestones/m4.md) and plan **M4a** (Reactive App Core & Compiler DX) with `plan-critique-loop` |
| **Tests** | Baseline at `M3b` (`6597ec8`): `make ci`, `make aot-check`, `make docs` green. `M3b.2` working tree not yet re-verified in this session (docs-only session). |
| **Quality gate** | `make ci` (plus `make aot-check` and `make docs` on AOT/API/doc changes) |

## 2. Milestones

| Milestone | Status |
|---|---|
| Design documentation (`doc/01`–`doc/05`, `doc/roadmap/`) | ✅ Done (unified roadmap v1.4 2026-12-02; detailed plans/trackers through `M4`, `M5`–`M7` outlined against `pt_app` reference point) |
| **M0** Walking skeleton | ✅ Done (`b6674ec`; [plan](../plans/m0-walking-skeleton.plan.md)) |
| **M1** Roslyn `.razor` compiler & reactive core | ✅ Done (`febfc1d`; [M1a](../plans/m1a-razor-compiler.plan.md), [M1b](../plans/m1b-reactive-core.plan.md)) |
| **M2** Core controls, macOS bridge, bare mobile hosts & `.ravia` LSP | ✅ Done (`3c159f5`, `f63de74`, `5c178e4`, `3799010`, `202abdc`; [M2a](../plans/m2a-core-controls.plan.md), [M2a2](../plans/m2a2-images-and-ime.plan.md), [M2b](../plans/m2b.plan.md), [M2c](../plans/m2c.plan.md), [LSP/Rider](../plans/ravia-lsp-rider.plan.md)) |
| **M3** `<GpuViewport>`, `<Video>`, `<NativeHost>` & Fragments | 🟡 In progress — [details](milestones/m3.md) (`M3a` `1a21701`/`9fb86fb` ✅, `M3b` `6597ec8` ✅, `M3b.2` Fragments & `<Video>` control 🟡 in working tree) |
| **M4** Blazor app DX, Responsive Layouts, `Ravia.Controls`, Animations, `Ravia.Testing` & Dev Tooling | ⬜ Ready to plan — [details](milestones/m4.md) (`M4a`–`M4d`: Compiler DX + `#line` breakpoints + responsive Tailwind/`ViewportInfo` + motion engine, animated tablet-adaptive `Ravia.Controls`/Navigation + `taffy` CSS Grid, `Ravia.Testing`, `dotnet new ravia` + `Ravia.Diagnostics`) |
| **M5** Studio canvas, variable fonts, 2D `<Canvas>`, gestures & `Ravia.Maps` | ⬜ Outline only — needs `milestones/m5.md` grounded against `pt_app` before starting |
| **M6** Extensible `Ravia.Bridge`, Rust App FFI & `pt_app` rewrite | ⬜ Outline only — needs `milestones/m6.md` grounded against `pt_app` & `pt-engine` before starting |
| **M7** Windows/Linux desktop hosts & Phase-2 Web | ⬜ Outline only — needs `milestones/m7.md` before starting |

Milestone scope and "done when": [`doc/roadmap/roadmap.md`](roadmap.md).

## 3. Done

### Documentation (in `doc/` and `learn/`)

- [x] Core architecture & vision docs (`doc/01`–`doc/05`, [`doc/README.md`](../README.md))
- [x] Unified roadmap v1.4 (`M0`–`M7`, merging `doc/05` with `pt_app` + Rust `pt-engine` rewrite requirements, multi-platform templates / `.ravia` debugging / Live Visual Tree inspection, 5-layer zero-GC UI animations, and tablet-first progressive/responsive layouts) ([`roadmap.md`](roadmap.md))
- [x] Ravia UI Learn documentation site (`learn/`, DocFX + Astro Starlight + compile-checked `learn/snippets/`, `f63de74`)

### Milestone details

Shipped & active milestone detail lives in [`milestones/`](milestones/) and locked plans live in [`../plans/`](../plans/):

- **M0 — Walking skeleton:** ✅ `b6674ec` ([plan](../plans/m0-walking-skeleton.plan.md)) — macOS `wgpu` Metal host, 4 MB Ping-Pong `FrameArena`, `taffy` Flexbox, single-pass SDF + glyph atlas, NativeAOT `< 35 MB`, `0 B` GC
- **M1 — `.razor` compiler & reactive core:** ✅ `febfc1d` ([M1a](../plans/m1a-razor-compiler.plan.md), [M1b](../plans/m1b-reactive-core.plan.md)) — Roslyn `IIncrementalGenerator`, compile-time Tailwind, `ComponentHost`, subtree memoization, `Debug` Hot Reload, spring animations
- **M2 — Core controls, macOS bridge, mobile hosts & `.ravia` LSP:** ✅ `3c159f5`, `5c178e4`, `3799010`, `202abdc` — `<ScrollView>`, `<Virtualize>`, `<Popover>`, `<Tooltip>`, `<TextInput>` + IME, `<Image>` LRU, macOS `Ravia.Bridge` + VoiceOver, bare iOS/Android hosts + `Ravia.Bridge.MauiEssentials` + safe areas, `.ravia` extension + `Ravia.LanguageServer` + Rider plugin
- **M3 — `<GpuViewport>`, `<Video>`, `<NativeHost>` & Fragments:** 🟡 ([`m3.md`](milestones/m3.md)) — `M3a` (`1a21701`, `9fb86fb`), `M3b` (`6597ec8`), `M3b.2` Fragments & `<Video>` control in working tree

## 4. Next

The active milestone's remaining steps live in its progress file; this list holds only the next one or two concrete steps.

- [ ] **Finish & commit `M3b.2` (Fragments, custom component `Class`, built-in `<Video>` control)** ([`m3.md`](milestones/m3.md) §2): run `implement-review-fix`, `make ci`, `make aot-check`, and `make docs`, then commit to close `M3`
- [ ] **Lock `M4` §0 decisions & plan `M4a` (Reactive App Core & Compiler DX)** ([`m4.md`](milestones/m4.md) §0, §1): settle open forks (`Style="@expr"`, `[CascadingParameter]`, `Observe(ViewModel)`, `@bind-Value`, captured-key lambda lowering, `<LayoutBox>`) and run `plan-critique-loop`

## 5. Known issues and open points

Issues that affect day-to-day work now. Cross-milestone items deferred to `M5`–`M7` and public release live in [`known-issues-later.md`](known-issues-later.md).

| Item | Notes |
|---|---|
| `M3b.2` working tree uncommitted | `fragments-and-video-control` code, tests, samples, and Learn docs are modified/untracked in the working tree on `main`. Run `make ci`, `make aot-check`, and `make docs` before starting `M4a`. |
| Mobile `.NET` workloads (`RaviaUi.Mobile.slnx`) | `Ravia.Host.iOS`, `Ravia.Host.Android`, and `Ravia.Bridge.MauiEssentials` live in `RaviaUi.Mobile.slnx` and stay workload-gated; shared mobile logic lives in `src/Ravia.Host/Mobile/*` and is unit-tested under `make ci`, while Rust mobile targets verify via `make check-rust-mobile`. Verify real device/simulator builds once `net11.0-ios` / `net11.0-android` workloads are installed. |
| NuGet `Ravia` / `Ravia.*` name reservation | Reminder from `doc/05`: publish an alpha placeholder and reserve the `Ravia.*` package prefix on NuGet.org before public announcement (tracked for `M6c` or earlier at user discretion). |

## 6. Working locally

Standard commands from the repository root (`make help` lists every target):

- `make ci` — full gate (`fmt-check`, `lint`, `coverage` ≥ 90% C# & Rust, `0 B` GC checks)
- `make aot-check` — Release `PublishAot=true` verification
- `make docs` — DocFX metadata + Astro Starlight + compile-checked `learn/snippets/`
- `make check-rust-mobile` — cross-check `native/ravia_native` for iOS, iOS Simulator, and Android

## 7. Session log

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
4. doc/roadmap/milestones/m3.md (current milestone) and doc/roadmap/milestones/m4.md (next milestone §0 forks)

State: branch main, last commit 6597ec8 (M3b Video + NativeHost). M0–M2 and M3a–M3b are committed; M3b.2 (fragments-and-video-control) plus the new doc/roadmap/ tracker are uncommitted in the working tree. Check git status and git log first.

Next task:
- If M3b.2 is still uncommitted: finish review/verification (make ci, make aot-check, make docs) and prepare it to commit, closing M3.
- Once M3 is closed: settle the M4 §0 forks in doc/roadmap/milestones/m4.md with me, then plan M4a (Reactive App Core & Compiler DX) using the plan-critique-loop skill and wait for approval before implementing.

Rules: follow all AGENTS.md invariants (0 B steady-state GC, NativeAOT with zero trim/AOT warnings, 0.0% idle CPU, zero Microsoft.Maui.Controls, ≤ 1,000 LOC per non-test file); do not commit or push unless I ask; update doc/roadmap/progress.md and the active milestone file when a slice completes.
```
