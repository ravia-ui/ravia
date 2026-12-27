# Build improvement progress

Read this after [AGENTS.md](../../AGENTS.md). Keep this handoff short. Put task detail in the [milestone](milestones/dx1.md), scheduling in the [lane playbook](lanes/README.md) and results in the [evidence register](evidence.md).

## 1. Snapshot

| | |
|---|---|
| **Updated** | 2026-12-27 · DX1.0 signed off, DX-W1 started |
| **Branch** | `main` · local `origin/main` also at `17833951` when checked |
| **Last commit** | `17833951` · docs(build): record DX1.0 main review and integrated gate results |
| **Uncommitted** | DX1 owns only the trackers in `doc/build-improvement/`. Other uncommitted files on main belong to product lanes — `progress.md`, `roadmap.md`, `evidence.md`, `lanes/README.md`, `milestones/dx1.md` |
| **Workspaces** | `.worktrees/lane-dx1-1` · `dx/1-1-cleanup` and `.worktrees/lane-dx1-2` · `dx/1-2-selector`, both from `17833951`. DX1.0 worktree removed, branch kept. |
| **Current milestone** | 🟡 DX1 · DX-W1 · 1/8 slices signed off, 0/30 comparisons and 0/8 blocking scenarios verified |
| **Next step** | Build DX1.1 and DX1.2 in their worktrees. Record the pending language server measurement. |
| **Tests at `0c089e3e`** | CI passed in 47 min 12 s. 5,308 managed passes, 0 skipped, 90.03% merged lines, 725 Rust executions, 54 model tests. Docs passed with 2,153 pages. Desktop AOT stopped at M1 (F16). |
| **Policy** | Current gates remain active. Affected checks per task and full checks once per integrated revision are the agreed destination. |

## 2. Milestones

| Milestone | Status | Links |
|---|---|---|
| DX1 · Modular monorepo and affected validation | 🟡 DX1.0 signed off at `0c089e3e`, DX1.1 and DX1.2 active | [Roadmap](roadmap.md) · [Steps](milestones/dx1.md) · [Waves](lanes/README.md) |

Use ⬜ for queued work, 🟡 for active or unverified work and ✅ for completed work with evidence and revision. Tick checkboxes only when verified.

## 3. Done

- The [DX1 plan](dx1.plan.md) keeps the monorepo and gives each step an isolated worktree and final review on main.
- DX1.0 added disposable [baseline measurements](../benchmarks/validation-baseline.md), cold Clippy and starter fixture fixes, and bounded appearance updates. The reviewed step tree matches merge `0c089e3e`. Only documentation changed in `17833951`.

## 4. Next

1. Build DX1.1 cleanup and DX1.2 selection preview in their [worktrees](lanes/README.md#2-one-worktree-per-step). Take turns with product lanes for heavy runs. Land one at a time after fresh safety confirmation.
2. Record the language server re-measurement for 148 tests. The 22.17 s median covered 86.

## 5. Known issues and open points

- **F16** · M1 measured 9.608 ms p95 against 8.33 ms, with 0 B allocated. Later desktop samples did not run on the integrated revision. Keep the standalone gate unchanged per user instruction.
- Formatter, iOS SDK, Gradle and linker warnings remain in the [review record](evidence.md#dx10-main-review). Coordinate heavy runs with active lanes and remove only [run-owned outputs](rust-cleanup.md).

## 6. Working locally

Use the [current lane instructions](../roadmap/lanes/README.md) for existing work. The proposed `affected-plan`, `quick`, `affected` and `ci-full` targets are unavailable. Keep all DX1 tracker updates within this directory.

## 7. Session log

Newest first. Keep five entries at most. Record actual revision and evidence when a slice lands.

### 2026-12-27 · DX1.0 handoff

- Verified `17833951` records results for `0c089e3e`. Integrated CI passed in 2,832.12 s with 90.03% coverage. Docs passed. Desktop AOT failed at M1 after 102.30 s.
- Confirmed the branch tip is merged, ran `make clean-temp` on main and the DX1.0 worktree, and retained the logs. No new gate runs during handoff.
- DX-W0 remains open. DX-W1 has not been released.

### 2026-12-27 · DX1.0 main review

- The user confirmed that main was safe. Committed DX1.0 as `3f2bd96e`, reconciled Wave 9E in `6f8fd25a` and merged into local main as `0c089e3e`. See [integration evidence](evidence.md#dx10-main-review).
- Both reviewers cleared the merge delta. The new same-ID provider reload regression failed before the integration fix. All 65 portable and 19 tooling tests passed with the fix. Final sign-off remains open.

### 2026-12-27 · DX1.0 verification follow-up

- In the same worktree, addressed the cold Clippy and Metal smoke issues. Both checks passed. The starter used Metal on its first attempt, with 0 B allocated across 120 frames.
- Extended scope with the user's approval to fix the appearance race. Four controlled interleavings failed on the old host and passed on the updated host. All 52 portable tests passed.
- The macOS host suite passed 22/22 in isolation after the external consumer timed out under full load. Desktop publishes succeeded for all 15 samples across multiple commands. The separate AOT gate remains red.
- Direct `make ci` passed all 5,157 managed tests, 725 Rust executions and 54 model checks. Scratch removed. Local SDK, formatter and Gradle warnings remain.

### 2026-12-27 · DX1.0 worktree

- Added opt-in instrumentation and a disposable benchmark driver on `8d5cb0f3`. All 16 initial observer tests passed.
- Recorded [CI and language timings](../benchmarks/validation-baseline.md), nested builds and zero remaining private scratch. One of 5,140 managed tests failed. No policy change.

### 2026-12-27 · Planning handoff

- Inspected `main` at `e91e923c`. Documented DX-W0 through DX-W6, including the SQLite and Maps checkpoints.
- Recorded the target policy and open verification work. No implementation or performance results.
- Added mandatory per-run Rust cleanup and nine step worktrees with individual main reviews. Only DX1.0 is assigned for initial setup.

## 8. Prompt for the next session

```text
Continue the Ravia UI build-improvement roadmap in /Users/pawelr/work/RaviaUi. Check git status, git log -5 and git worktree list first. Read AGENTS.md, then doc/build-improvement/{progress.md,roadmap.md,milestones/dx1.md,lanes/README.md,evidence.md,rust-cleanup.md} and doc/benchmarks/validation-baseline.md.

At handoff, main was at 17833951 (DX1.0 review evidence) with four uncommitted handoff docs. Review git diff 43b2accf 0c089e3e. CI passed in 47m12s with 5,308 managed tests and 90.03% coverage. Docs passed. Desktop AOT failed at M1 with 9.608 ms p95 against 8.33 ms.

Finish DX1.0 review and discuss the proposed warm budgets in roadmap.md §5. Keep F16 separate and the standalone gate unchanged. Retain .worktrees/lane-dx1-0 until sign-off. Only after DX-W0 clears and I authorize it, start DX1.1 cleanup and DX1.2 selection preview in separate worktrees.

Keep current gates active. The target is affected checks per task and full checks once per integrated revision after the selector proves reliable. Clean run-owned Rust outputs after every run. Ask whether main is safe before any landing. Do not commit or push unless I ask. Use session-handoff for the DX trackers at close-out.
```
