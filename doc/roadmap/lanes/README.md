# Ravia UI — Multi-Agent Parallel Swimlanes Playbook (Single-Mac Workflow)

This directory coordinates **2–3 concurrent AI agents working simultaneously on one Apple Silicon Mac** toward Flutter-equivalent cross-platform production parity ([`../flutter-parity-parallel-roadmap.md`](../flutter-parity-parallel-roadmap.md)).

---

## 1. Before Launching Any Parallel Wave

1. **Ensure `main` is clean and committed** (including `0.1.0-alpha.3` and `.worktrees/` in `.gitignore`), and ensure GitHub HTTPS credential helper is active (`gh auth setup-git`).
2. **Pre-Wave Sync Check (5–15 min on `main` only when needed):**
   - If a wave needs a new `ElementNode` / `Style` C-ABI field or a brand-new `src/Ravia.<Package>/Ravia.<Package>.csproj` project entry in `RaviaUi.slnx`, land that empty header/project stub on `main` *before* branching worktrees so parallel branches never conflict on `RaviaUi.slnx` or C-ABI struct layouts.
3. **Pick 2–3 Lanes for Concurrent Execution:**
   - **Recommended hardware cap on 1 Mac:** **2 to 3 simultaneous coding agents** (e.g., `Lane C` + `Lane D` + `Lane E` for `Wave 1` `M6d` stabilization, followed by `Lane A` + `Lane B` for `Wave 1` `M7` start). Running 4–5 full Roslyn + Cargo build trees simultaneously contends for RAM and SSD I/O.

---

## 2. Worktree Lifecycle Commands (Run from Repo Root `/Users/pawelr/work/RaviaUi`)

Create isolated worktrees inside `.worktrees/` (gitignored, sharing `.git` with `0 B` repo duplication and keeping all files inside this workspace):

```bash
# Example: Spin up Wave 1 Batch 1A (Lanes C, D, and E) via Makefile helper or git directly:
make worktree-add LANE=c BRANCH=lane/c-w1
make worktree-add LANE=d BRANCH=lane/d-w1
make worktree-add LANE=e BRANCH=lane/e-w1
```

Open a separate Antigravity session in each `.worktrees/lane-<x>` folder (or run `/teamwork` assigning one worker per lane) and paste the corresponding **Wave Prompt** from that lane's markdown file:

- [`lane-a-engine-typography-graphics.md`](lane-a-engine-typography-graphics.md) — `native/ravia_native/`, `Ravia.Gpu`, `Canvas`
- [`lane-b-compiler-l10n-web.md`](lane-b-compiler-l10n-web.md) — `Ravia.Compiler`, `Ravia.LanguageServer`, `l10n` Source Generator, `Ravia.Web*`
- [`lane-c-controls-richtext-scroll.md`](lane-c-controls-richtext-scroll.md) — `Ravia.Controls`, `Ravia.RichText`, `Ravia.Navigation`, core text/interaction
- [`lane-d-hosts-bridges-plugins.md`](lane-d-hosts-bridges-plugins.md) — `Ravia.Host*`, `Ravia.Bridge*`, `Audio`, `Camera`, `Billing`, `Push`, `<WebView>`
- [`lane-e-cli-packaging-devtools.md`](lane-e-cli-packaging-devtools.md) — `Ravia.Cli`, `Ravia.Diagnostics`, `Ravia.Testing`, `templates/`, IDE plugins
- [`lane-f-3d-three.md`](lane-f-3d-three.md) — `M10` `Ravia.Three` 3D: `native/ravia_three/`, `src/Ravia.Three*/`, `tests/Ravia.Three.Tests/`, `samples/Ravia.Samples.M10*/` (the step agent creates, names, and removes its own worktree: `.worktrees/lane-f` / `lane/f-<slice>`, plus `lane-f2` for the parallel `F3b`; slices land on `main` uncommitted for operator testing before commit)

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
