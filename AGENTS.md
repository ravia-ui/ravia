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

### Reuse measurements and review evidence

- Start performance work with the [saved timings and budgets](doc/build-improvement/performance.md). Capture timing during required validation of changed workflows. A new session, agent, review or wave does not restart benchmarking. Before any separate timing run, state which decision requires it, why saved evidence cannot answer it and the smallest comparison needed. No fixed repeat counts or automatic cold/warm sweeps.
- Reviewers independently check the expected scope, exact cases, artifact identities, inputs and logs. Report missing or conflicting evidence. The owner runs only the necessary checks under the rules below. A review round adds no automatic gate run. After fixes check the changed behavior and apply *Keep passed results* where eligible.
- Keep the measured scenario, command, revision or tree, environment, time and limitations in the register. Historical timings guide priorities. Only the correctness reuse rules below can satisfy a gate. Keep the existing coverage, compatibility, zero-allocation, AOT and release obligations.

### Three-Tier Validation Workflow

DX2 W7 V3 activated the workflow. Check the live verified ref before planning. A missing or unreliable base requires escalation.

1. **Focused / per-edit (local feedback only):** `make quick BASE=<task-base>`, `make test-lane PROJECT=... [FILTER=...]`, and `make test-native-layer CRATE=<crate> [FILTER=...]`. Fast local feedback on the owning layer; never certifies a task or integration.
2. **Affected / per-task (task validation):** `make affected BASE=<task-base>` (preview with `make affected-plan BASE=<task-base>`). Validates task impact on proven reduced routes and records explicit **outstanding integration obligations**; never replaces integration or advances `refs/ravia/verified-integration`. Uncertain, global, contract, or unowned changes—and missing/unreliable baselines—escalate to full validation. **Condition 2 (Option A) exception:** private `src/Ravia/**` edits receive fast `make quick` (`test.runtime`) feedback, while their affected route remains explicitly non-replacing and requires full `make ci` at closeout.
   **One full run per integrated result:** when a plan escalates to full, or Option A applies, a lane or task does not run `make ci` or the integration extras itself. It runs `make quick`, the suites that own the changed code, `make check-boundaries` and, after an edit of `tools/validation/`, `make baseline-test`. It records everything else as an outstanding obligation. The full run on the combined files on `main` settles only the checks that ran and passed in it. All others, such as physical devices, DRM, Windows and Linux, stay open by name. Until that full run has passed, the work is reported as *not fully verified*. Run a full gate earlier only when the user asks for it, or when a failure on `main` would be hard to undo, and record the reason.
3. **Full / per-integrated revision (Coordinator serial integration on `main`):** The Integration Coordinator computes the combined delta against `refs/ravia/verified-integration` (including merge conflict resolutions), runs `make ci` plus all applicable integration extras serially on `main`, and never derives a full pass from a sum of branch passes. Run each required check once per tree. Repeat one only when its environment or an input was wrong, and record the reason and both results. A full result may be reused, without a repeat, only if all of this holds: it ran on files whose Git tree hash equals the tree on `main`, on the same machine with the same SDKs and toolchains; package feeds and prebuilt native libraries were built from that tree (inputs that must come from another commit, such as `artifacts/nuget-previous`, are recorded by hash); every check passed that the plan against `refs/ravia/verified-integration` requires; and its logs and reports are archived. Results from uncommitted files count only on `main` and only under *Full run once per wave* below. Results of a different tree are reused only under *Keep passed results* below. Record the reused commit and tree hash. Do not push `main` before its full run has passed. If that run fails, fix the cause and apply *Keep passed results*. Only the Coordinator seeds or advances `refs/ravia/verified-integration` via atomic CAS (`python3 -B tools/validation/changes.py advance-verified ...`) after the full verification, from a clean checkout of the commit with the verified files; concurrent baseline changes are rejected and require replanning. On any missed-edge or routing failure, freeze baseline advancement, restore full checks for the uncertain scope, repair the edge, and re-verify before re-enabling the reduced route.
   **Full run once per wave, on `main`, before the commit:** worktrees run only the reduced lane checks. The Coordinator combines their work on `main` without committing it, and the user can test it there. The full run is the last step: first the code review and its changes, then the user's approval, then one full run of the combined files without kept results, then the commit. Nobody edits product, test or build files on `main` during the full run, so the user tests before it. Before the run, list the ignored files and explain any that is not build output, a cache or a downloaded tool. Record the Git tree hash of all files, including new ones (commands below), before and after every check. If it changed, the check counts only if none of its inputs changed. If a check fails, fix the cause and apply *Keep passed results*. The approval covers the commit, including records of the run under `doc/build-improvement/`. Show the user any other later change first. After the commit, compare its tree with the tested one. For records alone, the checks that the planner selects are enough. Treat any other difference like a fix. Packages built before the commit name its parent, so never publish them or keep them as a reference feed. The verified ref and the push follow after the commit, each with approval. A change outside a wave gets `make affected` or, where its plan is full, the reduced lane checks. It stays *not fully verified* until the next full run, or until *Keep passed results* completes it. A release needs one full run without kept results on its committed candidate, and its packages are built from that commit.
   Ignored files without the usual output folders, then the tree hash without a change to the staging area. Compare two hashes with `git diff <hash> <hash>`:
   ```bash
   git status --short --ignored | grep '^!!' | grep -vE '/(bin|obj|node_modules|target|build|TestResults|\.gradle|dist)/?$'
   i=$(mktemp -u); GIT_INDEX_FILE=$i git read-tree HEAD; GIT_INDEX_FILE=$i git add -A; GIT_INDEX_FILE=$i git write-tree; rm -f "$i"
   ```
   **Smaller final run without product changes:** if a wave changes no product code, the last step before the commit is `make ci`, `make baseline-test` and the checks whose inputs the change touches, instead of the full run. Comments and `InternalsVisibleTo` lines are no product change. Shared build files, SDKs, toolchains, native code, packaging and templates are, and so is any doubt. The Coordinator names every check that was left out and the reason. Those checks stay open, and the verified ref does not move, until a full run settles them. A release always needs the full run.
   **Keep the checking tools small:** extend `tools/validation/` only if a real test or product problem got through, or to make the checks faster. A review finding about a gap that no current file uses is recorded and does not block.
   **Keep passed results:** after a fix, committed or not, keep the results of the latest full run on `main` and of later reruns for every check that the fix cannot affect. Run the others. Together they must cover every check that the plan against the verified ref requires for the new files. They then count as the full run, also for advancing the verified ref. Record the commit or tree hash of every result.
   * The result belongs to a recorded tree hash and comes from the same machine with the same SDKs and toolchains, and its logs are archived.
   * The complete diff since the files on which the check ran touches none of its inputs. For a check that uses packages or prebuilt libraries, these include the inputs of everything in them, and the feed must have been complete. One reason may cover several checks. Any doubt means a rerun.
   * `make ci` is kept only if the diff changes no C# or Rust product code, shared build file, SDK, toolchain or gate script, and removes or weakens no test. The task checks that the change selects run instead. An edit of the planner or its manifest needs `make baseline-test` and `make check-boundaries`.
   * A failed check counts after a rerun only if the fix removed its known cause, or its environment was wrong. An unexplained failure stays open, even if the rerun passes.
   * An independent verifier confirms the list only when it is shorter than the planner's, and states why the planner's trigger is too broad.

### Mandatory Quality Gates & Non-Negotiable Rules

Full integration requires all applicable gates below from the repository root. The smaller final run above leaves omitted checks open.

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

Other common targets: `make help`, `make build`, `make build-release`, `make rust-adopt`, `make affected-plan` (explain which checks a change needs), `make quick` (focused per-edit feedback), `make affected` (affected task checks with explicit outstanding integration work; never a substitute for Coordinator integration), `make check-boundaries` (DX2 ownership, B1, and B8 gate, included in `make ci`), `make baseline-test` (run it after editing `tools/validation/`, because `make ci` does not), `make test`, `make test-lane`, `make test-native-layer`, `make android-emu`, `make android-emu-create`, `make docs`, `make docs-serve`, `make bench`, `make clean-dev-cache`, `make clean-temp`, `make disk-usage`, `make clean`. Skip code gates only when the user explicitly scopes a task as docs-only. Never commit, merge, push, remove worktrees, or advance `refs/ravia/verified-integration` without explicit user approval.

**Build Hygiene:** `native/target` is a link that `tools/validation/cleanup.py` manages. Gates (`make ci`, `lint`, `test-lane`, `aot-check`, …) build Rust in a disposable root and delete it when they end. `make build*` keeps its output in `artifacts/rust-kept`. Focused Unix desktop runs (`make test-lane`, `make test-native-layer`, and eligible checks inside `make quick`) optionally support a bounded, content-validated, worktree-local developer cache under `artifacts/rust-developer/` (`RAVIA_DEV_CACHE=1`; default `4 GiB` cap via `RAVIA_DEV_CACHE_MAX_BYTES`, `0` purges & bypasses; `RAVIA_DEV_CACHE=0` bypasses; `make affected`, `make ci`, `make coverage`, `make pack`, `make verify-nuget*`, `make aot-check*`, `ManagedOnly`, `none`, `Prebuilt`, `Release`, and nested commands always bypass it with zero reads/writes). Retained developer-cache bytes are reported separately from the required `0` disposable residual via `make disk-usage`; `make clean-temp` preserves valid cache entries while `make clean-dev-cache`, `make clean`, and `make worktree-remove` purge only that worktree's developer cache under the lock. Prefer these targets to raw `cargo` or `dotnet`, and never start raw builds in a worktree while a gate runs there. Only one of these targets runs per worktree at a time, and others wait. A gate also removes the engine library from `bin`, so build an app again before starting it directly. If a gate stops because `native/target` is a real directory, run `make rust-adopt`, which moves it and deletes nothing. Run `make clean-temp` at session handoff to reclaim AOT, docs, and packaging outputs. Always clean script/test temp directories (`/tmp/ravia-*`) with `trap`/`finally`, and remove finished git worktrees promptly (`make worktree-remove`).

## Android Emulator Convention

Ravia's Android host renders through Vulkan (`wgpu::Backends::VULKAN`). Never launch Android emulators with software GPU flags (`-gpu swiftshader*`, `-gpu software`) or `-no-snapshot` on local dev machines unless explicitly debugging software rendering:

1. Check `adb devices` first and reuse any already-running emulator.
2. Otherwise start an emulator via `make android-emu` (`tools/android-emu.sh`), which enforces `-gpu host`, Vulkan/`GLDirectMem`/`HostComposition`, `-no-snapshot-save`, and auto-selects the leanest Play-Store-free host-arch AVD (preferring `Ravia_Fast_API35` created via `make android-emu-create`). Use `ANDROID_EMU_AUDIO=1 make android-emu` when testing `<Video>` audio or `ANDROID_EMU_HEADLESS=1 make android-emu` for headless runs.
