# Ravia UI — Agent Guide

## Project Purpose

**Ravia UI** (`RAY-vee-ah` — **Ra**zor **via** GPU) is an open-source (Apache 2.0), GPU-accelerated declarative UI framework for **C# 15 / .NET 11+ NativeAOT** targeting **Windows, macOS, Linux, iOS, and Android** (with Phase-2 Web targets).

It combines Blazor's `.razor` component ergonomics and CSS Flexbox/Tailwind-style utility styling with a `gpui`-inspired direct GPU architecture—achieving **~35–45 MB total resident memory**, **120 Hz single-pass rendering**, **< 100 ms cold starts**, and **0 bytes of GC heap allocation per rendered frame**, with zero embedded web browser (`WebView2` / `WebKit`).

## Required Pre-Work Orientation (`doc/`)

Before planning, scaffolding, or implementing any subsystem, read the design documentation under `doc/`:

* `doc/README.md` — Index, naming/package conventions, repository & Apache 2.0 licensing rules
* `doc/01-vision-and-motivation.md` — Problem statement, memory budget (~35–40 MB target), C# 15 + NativeAOT foundation
* `doc/02-architecture-and-rendering.md` — Roslyn `.razor` Source Generator, 4 MB Ping-Pong `FrameArena`, `Taffy` Flexbox layout, `gpui`-style 4-primitive GPU shaders, `<GpuViewport>` (`MapLibre` & zero-copy `<Video>`)
* `doc/03-cross-platform-and-mobile.md` — Desktop & Mobile hosts, hybrid mobile `<TextInput>` overlay, `Ravia.Bridge` + standalone `Maui.Essentials`, and Phase-2 Web guardrails
* `doc/04-background-language-and-compiler-notes.md` — C# vs. Rust memory analysis and C# 15 `union` boxing rules
* `doc/05-roadmap-and-engine-checklist.md` — Day-1 backend decision, `M0`–`M3` build sequence, Hot Reload, HiDPI, `O(1)` theming, and bounded texture caches

## Core Architectural Invariants (Non-Negotiable)

1. **Zero GC Allocations in the Render / Layout / Input Loop:**
   * `Render(ref FrameBuilder)`, Flexbox layout, hit-testing, animations, and GPU command submission must allocate **0 bytes** on the managed GC heap (`GC.GetAllocatedBytesForCurrentThread()` delta must be `0` in steady-state frame tests).
   * Format dynamic text directly into the unmanaged/pinned `FrameArena` as UTF-8 via `[InterpolatedStringHandler]` (`ref struct`), never `string.Format` or heap string concatenation.
   * Bind UI callbacks via `static` lambdas / function pointers paired with `ComponentId`, never per-frame `Action` or closure allocations.
2. **NativeAOT-First & Zero Trim Warnings:**
   * All core and bridge libraries must enable `<IsAotCompatible>true</IsAotCompatible>`, `<Nullable>enable</Nullable>`, and `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`.
   * Zero runtime reflection (`System.Reflection.Emit`, unannotated `Type.GetType`, etc.) and zero `IL2026`/`IL3050` trim/AOT warnings. All `.razor` and style compilation happens at build time via Roslyn Source Generators.
3. **Zero Unintended Boxing (C# 15 `union` Rule):**
   * Never box value types to `object` in engine, layout, or style paths.
   * C# 15's shorthand `public union Foo(...)` backs cases with `object?` and boxes value types; use shorthand `union` only for coarse app-level reference results, and use explicit inline `readonly struct` tagged unions (or custom non-boxing `[Union]` structs) for per-node engine types (`Dimension`, `Style`, `ElementNode`).
4. **0% Idle CPU (Demand-Driven Frame Loop):**
   * Never run an unconditional game loop when idle. Compute layout and submit GPU frames *only* on OS input/resize events, active animation ticks, async video/viewport frame notifications, or dirty `ComponentId` state invalidation.
5. **Thin Hosts, Zero `Microsoft.Maui.Controls` in Core:**
   * Never reference `Microsoft.Maui.Controls` (or WinUI 3 / Windows App SDK) in Ravia's core or default hosts.
   * Desktop uses thin SDL3 or raw Win32/Cocoa/Wayland hosts; mobile uses bare `net11.0-ios` (`CAMetalLayer`) and `net11.0-android` (`SurfaceView`) hosts, delegating mobile OS device capabilities behind `Ravia.Bridge` interfaces to standalone `<UseMauiEssentials>true</UseMauiEssentials>`.
6. **Clean Portable `.razor` Primitive Vocabulary:**
   * Shared `.razor` views must use Ravia's typed primitives (`<Row>`, `<Col>`, `<Box>`, `<Text>`, `<Button>`, `<TextInput>`, `<ScrollView>`, `<Video>`, `<MapView>`) and compile-time validated Tailwind tokens—never raw browser HTML tags (`<div>`, `<table>`) or `IJSRuntime`.
7. **Milestone Scope Discipline:**
   * Deliver Desktop + Mobile (`Ravia.Gpu`, Milestones `M0`–`M2`) before building Phase-2 Web adapters (`Ravia.Web` / `Ravia.WebGpu`).

## Agent Workflow, Roles & Skills (`.agents/`)

This repository uses the structured planning and fresh-context review workflow under `.agents/`:

* **Planning & Orientation:**
  * `analyze-as-built` — read-only orientation grounded strictly in shipped code (`src/`, `native/`, `tests/`)
  * `plan-critique-loop` — full planning ritual (`doc/plans/<name>.plan.md` + adversarial `plan-critic` → `doc/plans/<name>.review.md` → lock decisions → consistency pass → `GO`)
  * `plan-delta` — narrow follow-up plan against an existing locked plan
  * `implementation-readiness-check` — pre-code `GO` audit for guesswork or invariant blockers
* **Implementation & Fresh-Context Review:**
  * `ravia-csharp` — C# 15 / .NET 11+ NativeAOT, zero-GC, Roslyn generator, Hot Reload, and FFI rules
  * `ravia-rust` + on-demand `rust-skills` — Rust rules for the optional Path-A `native/ravia_native` (`wgpu` + `taffy` + glyph atlas) backend
  * `implement-review-fix` — post-implementation close-out (`ravia-code-review` + `spec-auditor` + `make ci`)
  * `fresh-context-review` / `fresh-context-review-loop` — independent read-only swarm review(s) with delta re-verification until `verdict: clear`
  * `cross-model-review` — once finished work is uncommitted on `main`: a reviewer model you name (`reviewer: opus | neon | astra`) reviews it in its own Orca session, this session fixes, and both repeat until no critical, high or medium finding is open
  * `session-handoff` — end-of-session roadmap close-out: verify live git state, tick verified checkboxes/waves in `doc/roadmap/progress.md`, `roadmap.md`, `lanes/README.md`, and `milestones/m<N>.md`, trim the session log, and output a copy-pasteable next-session prompt
  * `process-reflection` — proposal-only workflow retrospective
* **Roles (`.agents/roles/`):** `plan-creator`, `plan-critic`, `ravia-code-review`, `spec-auditor`

## Validation & Quality Gates

> **Delayed Activation Status (DX2 W7):** **Current mandatory full gates (`make ci` + all applicable extras) remain active until W7 V3 confirms activation and seeds `refs/ravia/verified-integration`.** Once `refs/ravia/verified-integration` is seeded at V3, the three-tier validation workflow below governs edit, task, and integration scopes without weakening any engineering invariant.

### Three-Tier Validation Workflow (Active Once V3 Seeds `refs/ravia/verified-integration`)

1. **Focused / per-edit (local feedback only):** `make quick BASE=<task-base>`, `make test-lane PROJECT=... [FILTER=...]`, and `make test-native-layer CRATE=<crate> [FILTER=...]`. Fast local feedback on the owning layer; never certifies a task or integration.
2. **Affected / per-task (task validation):** `make affected BASE=<task-base>` (preview with `make affected-plan BASE=<task-base>`). Validates task impact on proven reduced routes and records explicit **outstanding integration obligations**; never replaces integration or advances `refs/ravia/verified-integration`. Uncertain, global, contract, or unowned changes—and missing/unreliable baselines—escalate to full validation. **Condition 2 (Option A) exception:** private `src/Ravia/**` edits receive fast `make quick` (`test.runtime`) feedback, while their affected route remains explicitly non-replacing and requires full `make ci` at closeout.
   **One full run per integrated result:** when a plan escalates to full, or Option A applies, a lane or task does not run `make ci` or the integration extras itself. It runs `make quick`, the suites that own the changed code, `make check-boundaries` and, after an edit of `tools/validation/`, `make baseline-test`. It records everything else as an outstanding obligation. The full run on the combined commit settles only the checks that ran and passed in it. All others, such as physical devices, DRM, Windows and Linux, stay open by name. Until that full run has passed, the work is reported as *not fully verified*. Run a full gate earlier only when the user asks for it, or when a failure on `main` would be hard to undo, and record the reason.
3. **Full / per-integrated revision (Coordinator serial integration on `main`):** The Integration Coordinator computes the combined delta against `refs/ravia/verified-integration` (including merge conflict resolutions), runs `make ci` plus all applicable integration extras serially on `main`, and never derives a full pass from a sum of branch passes. Run each required check once per tree. Repeat one only when its environment or an input was wrong, and record the reason and both results. A full result may be reused, without a repeat, only if all of this holds: it ran in a clean checkout of a commit whose Git tree hash equals the tree on `main`, on the same machine with the same SDKs and toolchains; package feeds and prebuilt native libraries were built from that tree (inputs that must come from another commit, such as `artifacts/nuget-previous`, are recorded by hash); every check passed that the plan against `refs/ravia/verified-integration` requires; and its logs and reports are archived. Partial results, results from uncommitted files and results of a different tree are never reused. Record the reused commit and tree hash. Do not push `main` before its full run has passed. If that run fails, fix the cause in a follow-up commit and repeat the checks that the fix affects, and the full run on the new commit. Only the Coordinator seeds or advances `refs/ravia/verified-integration` via atomic CAS (`python3 -B tools/validation/changes.py advance-verified ...`) after clean-SHA full verification; concurrent baseline changes are rejected and require replanning. On any missed-edge or routing failure, freeze baseline advancement, restore full checks for the uncertain scope, repair the edge, and re-verify before re-enabling the reduced route.

### Mandatory Quality Gates & Non-Negotiable Rules

Integrated work on `main` (and all feature work prior to V3 activation) is **not done** until all applicable quality gates pass cleanly from the repository root:

1. `make check-boundaries` — permanent `ci:` prerequisite enforcing DX2 manifest ownership, forbidden dependency closures (B1), private consumer coverage, and independence fixtures (B8)
2. `make fmt-check` — cleanly formatted (`dotnet format` and `rustfmt` when Rust crates are present)
3. `make lint` — zero compiler/analyzer/trim/AOT warnings (`TreatWarningsAsErrors=true`, plus `clippy` `pedantic` + `nursery` for Rust)
4. `make coverage` — all tests pass (including `0`-byte GC allocation assertions on render/layout/input paths) with **≥90% line coverage** (C# Debug SingleHit and each Rust configuration; never retry an individual failing test case; known intermittent **F22** and **F23** remain open and must be reported honestly)
5. `make aot-check` — Release `PublishAot=true` succeeds cleanly when touching AOT-sensitive runtime, compiler, host, or FFI paths. A sample that misses only timing limits runs once more, and a pass then counts. Report every sample listed as needing a second attempt, with both results. Allocations, memory, idle frames, rendering errors and crashes are never retried. Also run `make aot-check-mobile` (phone samples are NativeAOT, without CoreCLR or `.dll` files) when touching phone hosts, phone samples, templates, packaging or the .NET workloads, and before a release
6. `make docs` — Ravia UI Learn documentation (`learn/`, separate from internal design notes in `doc/`) builds cleanly via `dotnet docfx metadata` + Astro Starlight with zero warnings or broken snippets whenever public APIs, primitives, Tailwind tokens, diagnostics, or hosting options change (keep `learn/snippets/Ravia.Learn.Snippets/` compile-checked!)
7. **Modular File Size (`≤ 1,000` lines per non-test file):** Non-test source files must never exceed **1,000 lines** (excluding test files/modules); treat > 1,000-line files as a monolithic design smell and split them into smaller, cohesive files.

Run the standard full CI gate via:

```bash
make ci
```

Other common targets: `make help`, `make build`, `make build-release`, `make rust-adopt`, `make affected-plan` (explain which checks a change needs), `make quick` (focused per-edit feedback; advisory until W7 V3 confirms activation), `make affected` (affected task checks with explicit outstanding integration work; advisory until W7 V3 confirms activation and never a substitute for Coordinator integration), `make check-boundaries` (DX2 ownership, B1, and B8 gate, included in `make ci`), `make baseline-test` (run it after editing `tools/validation/`, because `make ci` does not), `make test`, `make test-lane`, `make test-native-layer`, `make android-emu`, `make android-emu-create`, `make docs`, `make docs-serve`, `make bench`, `make clean-temp`, `make disk-usage`, `make clean`. Skip code gates only when the user explicitly scopes a task as docs-only. Never commit, merge, push, remove worktrees, or advance `refs/ravia/verified-integration` without explicit user approval.

**Build Hygiene:** `native/target` is a link that `tools/validation/cleanup.py` manages. Gates (`make ci`, `lint`, `test-lane`, `aot-check`, …) build Rust in a disposable root and delete it when they end. `make build*` keeps its output in `artifacts/rust-kept`. Prefer these targets to raw `cargo` or `dotnet`, and never start raw builds in a worktree while a gate runs there. Only one of these targets runs per worktree at a time, and others wait. A gate also removes the engine library from `bin`, so build an app again before starting it directly. If a gate stops because `native/target` is a real directory, run `make rust-adopt`, which moves it and deletes nothing. Run `make clean-temp` at session handoff to reclaim AOT, docs, and packaging outputs. Always clean script/test temp directories (`/tmp/ravia-*`) with `trap`/`finally`, and remove finished git worktrees promptly (`make worktree-remove`).

## Android Emulator Convention

Ravia's Android host renders through Vulkan (`wgpu::Backends::VULKAN`). Never launch Android emulators with software GPU flags (`-gpu swiftshader*`, `-gpu software`) or `-no-snapshot` on local dev machines unless explicitly debugging software rendering:

1. Check `adb devices` first and reuse any already-running emulator.
2. Otherwise start an emulator via `make android-emu` (`tools/android-emu.sh`), which enforces `-gpu host`, Vulkan/`GLDirectMem`/`HostComposition`, `-no-snapshot-save`, and auto-selects the leanest Play-Store-free host-arch AVD (preferring `Ravia_Fast_API35` created via `make android-emu-create`). Use `ANDROID_EMU_AUDIO=1 make android-emu` when testing `<Video>` audio or `ANDROID_EMU_HEADLESS=1 make android-emu` for headless runs.
