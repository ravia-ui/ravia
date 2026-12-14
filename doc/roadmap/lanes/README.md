# Ravia UI — Multi-Agent Parallel Swimlanes Playbook (Single-Mac Workflow)

This directory coordinates **2–3 concurrent AI agents working simultaneously on one Apple Silicon Mac** toward Flutter-equivalent cross-platform production parity ([`../flutter-parity-parallel-roadmap.md`](../flutter-parity-parallel-roadmap.md)).

---

## 1. Before Launching Any Parallel Wave

1. **Ensure `main` is clean and committed** (including `0.1.0-alpha.3` and `.worktrees/` in `.gitignore`), and ensure GitHub HTTPS credential helper is active (`gh auth setup-git`).
2. **Pre-Wave Sync Check (5–15 min on `main` only when needed):**
   - If a wave needs a new `ElementNode` / `Style` C-ABI field or a brand-new `src/Ravia.<Package>/Ravia.<Package>.csproj` project entry in `RaviaUi.slnx`, land that empty header/project stub on `main` *before* branching worktrees so parallel branches never conflict on `RaviaUi.slnx` or C-ABI struct layouts.
3. **Pick 2–3 Lanes (`Lanes A–E`) for Concurrent Execution:**
   - **Recommended hardware cap on 1 Mac:** **2 to 3 simultaneous coding agents across `Lanes A–E`** (e.g., `Lane C` + `Lane D` + `Lane E` for `Wave 1` `M6d` stabilization, followed by `Lane A` + `Lane B` for `Wave 1` `M7` start). Running 4–5 full Roslyn + Cargo build trees simultaneously contends for RAM and SSD I/O.
   - **Lane F (`M10` `Ravia.Three`) is a non-blocker:** Lane F is isolated inside its own `Ravia.Three*` / `native/ravia_three/` directories and driven independently by a different model track—**do not take Lane F into account or treat it as a blocker when planning parallel implementation waves across `Lanes A–E`.**

---

## 1.4 Live Parallel Wave Roadmap (`Lanes A–E`)

*(Track and execute waves in this order; independent `Lane F` is excluded.)*

| Wave | Status | Lane A (`ravia_native`/Images) | Lane B (`Compiler`/`LSP`/`Web`) | Lane C (`Controls`/`Navigation`) | Lane D (`Hosts`/`Bridges`/Plugins) | Lane E (`Cli`/`Diagnostics`/Templates) |
| :--- | :---: | :--- | :--- | :--- | :--- | :--- |
| **Wave 1 (`M6d` + `M7`)** | ✅ Done | **`A1`** OS Font Fallback (`716f3a7`) | **`B1`** CLDR `l10n` Codegen (`ddf6a41`) | **`C1`** Undo/Redo, UAX #29 & `<ErrorBoundary>` (`a2f7fcb`) | **`D1`** Mobile Multiline IME & Android Notifications (`a2f7fcb`) | **`E1`** `<RaviaIcon>`/Splash SVG & Golden Font (`a2f7fcb`) |
| **Wave 2 (`M7` + `M8`)** | ✅ Done | **`A2`** Unicode BiDi/RTL & Per-Side Borders (`0d57232`) | **`B2`** `@typeparam` Generics & RTL Tokens (`0d57232`) | **`C2`** Slivers, Tabs, Radio, RangeSlider & TimePicker (`f8df7ea`) | **`D2`** Core Bridges, `IBiometrics`, Multi-Window & A11y v2 (`f8df7ea`) | **`E2`** `ravia doctor` & `ravia package macos` (`f8df7ea`) |
| **Wave 3A (`M7d` + `M8b`)** | ✅ Done | **`A3a`+`A3b`** Vector `<Canvas>`, Animated Images & `Ravia.Lottie` (`7a4ac5b`) | **`B3a`+`B3b`** `Ravia.Web` HTML & `Ravia.WebGpu` (`7a4ac5b`) | — | — | — |
| **Wave 3B.1 (`M8a`/`M8d`)** | ✅ Done | — | — | **`C3a`** Generic Pickers, Trees, Chips, Accordion & Menus (`a7289eb`) | — | **`E3a`** `ravia run --watch` Unified Hot-Reload CLI (`a7289eb`) |
| **Wave 3B.2 (`M8a`/`M8c`)** | ✅ Done | — | — | **`C3b`** Interactive Lists, `<InteractiveViewer>` & `<DataGrid>` v2 (`a7f9c4b`) | **`D3a`** `Ravia.Audio`, `Ravia.Camera` Capture & `Ravia.WebView` (`a7f9c4b`) | — |
| **Wave 3B.3 (`M8` Billing/Push/Profilers + `M11a.1`)** | ✅ Done | — | **`B4` (`M11a.1`)** `@page` Typed Router, `Routes.*` & `RAV061` (`fbe8df2`) ✅ | — | **`D3b`** `Ravia.Billing` + `Push` + Android `.aar` Auto-Build (`fbe8df2`) ✅ | **`E3b`** IDE Profilers, On-Device `#if DEBUG` Dev Menu / `0 B GC` Perf Pill, `learn/llms.txt`, `analyze-size` & OS Dialog E2E (`fbe8df2`) ✅ |
| **Wave 4A (`M8` Close `D3c` + `M11` Expo DX — Part 1)** | ✅ Done | **`A4` (`M11d`)** Zero-GC `<Image ThumbHash BlurHash TransitionMs>` (`e4d1340`) ✅ | — | — | **`D3c`** `IRestorationState`, `IBackgroundTasks`, `RaviaView`, Android `MediaSession`, Sentry hook (`e4d1340`, closes `M8`) ✅ | **`E4a` (`M11b`)** Zero-`Platforms/` CNG & `<RaviaPermission>` / `<RaviaDeepLink>` (`RAV060`) (`e4d1340`) ✅ |
| **Wave 4B (`M11` Expo DX — Part 2)** | ✅ Done | — | **`B5` (`M11e.1`)** `[RaviaNativeModule]` Swift/Kotlin Marshal & Stub Codegen (`23cd3cb`) ✅ | **`C4` (`M11a.2`)** `<Link>`/`<NavLink>` & `UseUniversalLinks()` (`23cd3cb`) ✅ | **`D4a` (`M11c`)** `Ravia.WebView` v1.1 (`ravia-asset://`, 1-shot occlusion snapshot & `JsonTypeInfo<T>` RPC, `23cd3cb`) ✅ | — |
| **Wave 4C (`M11` Expo DX — Part 3)** | ✅ Done | — | — | — | **`D4b` (`M11e.2`)** SwiftUI/Compose `NativeViewAdapter<TProps>` (`c38e345`) ✅ | **`E4b` (`M11f`)** `ravia add`, `ravia package ios\|android`, `.well-known`, `ravia plugin codegen` & LAN Wi-Fi QR Pairing (`c38e345`) ✅ |
| **Wave 4D (`M11` Close-Out)** | ✅ Done | — | — | — | **`D4c` (`M11g`)** Opt-in NativeAOT `Ravia.Sqlite` (`[RaviaSqlRow]` + `IRaviaObservable`) & `IAppDirectories.GetSharedContainerPath` (`c722866`, closes `M11`) ✅ | — |
| **Wave 5 (`M9`, Hardware-Gated)** | ⬜ Deferred | DirectWrite & Fontconfig Fallback Hooks | Visual Studio 2022/2026 `.ravia` Extension | — | **`M9a`** Win32+D3D12 & **`M9b`** Linux Wayland/Vulkan Hosts | `.msix`/Velopack & `AppImage`/Flatpak `ravia package` Targets |

---

## 2. Worktree Lifecycle Commands (Run from Repo Root `/Users/pawelr/work/RaviaUi`)

Create isolated worktrees inside `.worktrees/` (gitignored, sharing `.git` with `0 B` repo duplication and keeping all files inside this workspace):

```bash
# All Lanes A–E Waves 1–4D (M6d, M7, M8, M11) are complete!
# Example when launching future waves (e.g., Wave 5 M9 Windows/Linux hosts once hardware is ready):
make worktree-add LANE=d BRANCH=lane/d-w5
```

Open a separate Antigravity session in each `.worktrees/lane-<x>` folder (or run `/teamwork` assigning one worker per lane) and paste the corresponding **Wave Prompt** from that lane's markdown file:

- [`lane-a-engine-typography-graphics.md`](lane-a-engine-typography-graphics.md) — `native/ravia_native/`, `Ravia.Gpu`, `Canvas`, `<Image>` `ThumbHash`/transitions (`A4`)
- [`lane-b-compiler-l10n-web.md`](lane-b-compiler-l10n-web.md) — `Ravia.Compiler`, `Ravia.LanguageServer`, `l10n`, `Ravia.Web*`, `@page` Typed Router (`B4`), `[RaviaNativeModule]` codegen (`B5`)
- [`lane-c-controls-richtext-scroll.md`](lane-c-controls-richtext-scroll.md) — `Ravia.Controls`, `Ravia.RichText`, `Ravia.Navigation`, `<Link>`/`<NavLink>` & `UseUniversalLinks()` (`C4`)
- [`lane-d-hosts-bridges-plugins.md`](lane-d-hosts-bridges-plugins.md) — `Ravia.Host*`, `Ravia.Bridge*`, `Audio`, `Camera`, `Billing`/`Push` (`D3b`), `Restoration`/`RaviaView` (`D3c`), `<WebView>` `ravia-asset://` (`D4a`), SwiftUI/Compose `NativeViewAdapter` (`D4b`), `Ravia.Sqlite` (`D4c`)
- [`lane-e-cli-packaging-devtools.md`](lane-e-cli-packaging-devtools.md) — `Ravia.Cli`, `Ravia.Diagnostics` + On-Device Dev Menu & `llms.txt` (`E3b`), `Ravia.Testing`, `templates/`, Zero-`Platforms/` CNG & Config Plugins (`E4a`), `ravia add` & mobile `package` (`E4b`)
- [`lane-f-3d-three.md`](lane-f-3d-three.md) — `M10` `Ravia.Three` 3D *(independent track driven by a separate model; treat as a non-blocker and exclude when planning `Lanes A–E` parallel waves)*: `native/ravia_three/`, `src/Ravia.Three*/`, `tests/Ravia.Three.Tests/`, `samples/Ravia.Samples.M10*/` (the step agent creates, names, and removes its own worktree: `.worktrees/lane-f` / `lane/f-<slice>`, plus `lane-f2` for the parallel `F3b`; slices land on `main` uncommitted for operator testing before commit)

---

## 3. Rules Every Lane Agent Must Obey While Parallel Peers Are Active

1. **Stay strictly inside your lane's Owned Directories.** Treat all other `src/` and `native/` folders, `RaviaUi.slnx`, `tools/pack-nuget.sh`, and `doc/roadmap/progress.md` as **read-only**.
2. **Track progress in your own lane file** (`doc/roadmap/lanes/lane-<x>-*.md`), stage your locked `.plan.md` + `.review.md` under `doc/plans/`, and put Learn compile-checked snippets in a dedicated file `learn/snippets/Ravia.Learn.Snippets/Lane<X>W<N>Snippets.cs`.
3. **Mandatory Runnable `samples/` Showcase (Definition of Done):**
   - Every feature slice across Lanes A–E MUST include an interactive, runnable showcase page/route (plus `[RaviaPreview]` where applicable) in an isolated `samples/` project assigned to that slice (e.g., `Ravia.Samples.M4b`, `Ravia.Samples.M2c*`, `Ravia.Samples.M3a`) so the user can launch and visually review every implemented feature immediately after merge.
4. **Mandatory Multi-Model Planning & Review (`plan-critique-loop` + `fresh-context-review-loop`):**
   - **Before writing product code:** Run `.agents/skills/plan-critique-loop/SKILL.md`, spawning the fresh-context read-only `plan-critic` on a **different model** than your session (e.g. `gemini-4-neon-high` when planning on `gemini-4-carbon-high`, or vice versa), lock `Closed decisions` with the user, and pass `.agents/skills/implementation-readiness-check/SKILL.md` (**GO**).
   - **After implementing:** Run `.agents/skills/fresh-context-review-loop/SKILL.md` spawning **parallel dual-model fresh-context reviewers** (`gemini-4-neon-high` Lens A runtime/0 B GC/0% idle CPU/ABI + `gemini-4-carbon-high` Lens B compiler/Hot Reload/NativeAOT/`<= 1,000` LOC modularity) plus `spec-auditor` conformance verification! *(Note: in Coordinator-led single-window sessions, the top-level Coordinator owns `swarm` reviewers pinned to `gemini-4-neon-high` and `gemini-4-carbon-high` against `.worktrees/lane-<x>`.)*
5. **Run fast lane-scoped tests (`-nr:false`) while coding & reviewing—NOT full `make ci` or `make aot-check` concurrently:**
   - Rust (`Lane A`): `cargo test --manifest-path native/Cargo.toml` and `cargo clippy --manifest-path native/Cargo.toml --all-targets -- -D warnings`
   - C# (`Lanes B–E`): `make test-lane PROJECT=tests/<SpecificProject>.csproj FILTER=<Filter>` (passes `-nr:false` to avoid lingering `PPID=1` MSBuild worker nodes; uses headless `RaviaTestHost` for UI & `0 B` GC verification)
   - Never drive the shared iOS Simulator or Android Emulator concurrently from two lanes at the exact same moment.

---

## 4. Serial Merge Gate (Run One Completed Lane at a Time on `main`)

When a lane finishes its slice and commits on its `lane/<x>-w<N>` branch:

```bash
# 1. From root /Users/pawelr/work/RaviaUi (main branch, with no other heavy builds running):
git merge --no-ff lane/c-w1

# 2. Run the full uncontended Ravia quality gates serially and shut down build servers:
make ci
make aot-check
make docs
dotnet build-server shutdown

# 3. Update doc/roadmap/progress.md snapshot if desired, push to GitHub, and remove/advance worktrees:
git push origin main
git worktree remove .worktrees/lane-c
git branch -d lane/c-w1
```
*(Rebase any still-running sibling worktrees onto the updated `main` before merging them next.)*
