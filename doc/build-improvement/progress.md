# Build improvement progress

Read this after [AGENTS.md](../../AGENTS.md). Keep this handoff short. Put task detail in the [milestone](milestones/dx1.md), scheduling in the [lane playbook](lanes/README.md) and results in the [evidence register](evidence.md).

## 1. Snapshot

| | |
|---|---|
| **Updated** | 2026-12-28 · DX-W1 complete |
| **Branch** | `main` · ahead of `origin/main`, not pushed |
| **Last commit** | `16f15bb4` · feat(build): explain which checks a change needs with make affected-plan (DX1.2), then this tracker update |
| **Uncommitted** | No DX1 files. `assets/brand/proposals/` belongs to other work. |
| **Workspaces** | No DX1 worktree. The branches `dx/1-0-baseline`, `dx/1-1-cleanup` and `dx/1-2-selector` are kept. |
| **Current milestone** | 🟡 DX1 · DX-W1 complete · 3/8 slices signed off, 0/30 comparisons and 0/8 blocking scenarios verified |
| **Next step** | Authorize DX1.3. |
| **Tests on the code of `16f15bb4`** | Two consecutive CI passes, 49 min 43 s and 47 min 41 s: 5,335 managed tests, 0 skipped, 90.04% merged lines, 725 Rust executions, 54 model tests. Docs and phone AOT passed. Desktop AOT failed on timing under load, and its three samples passed a rerun (F16). |
| **Policy** | Current gates remain active. Affected checks per task and full checks once per integrated revision are the agreed destination. |

## 2. Milestones

| Milestone | Status | Links |
|---|---|---|
| DX1 · Modular monorepo and affected validation | 🟡 DX1.0 signed off at `0c089e3e`, DX1.1 at `52cdf27b`, DX1.2 at `16f15bb4` | [Roadmap](roadmap.md) · [Steps](milestones/dx1.md) · [Waves](lanes/README.md) |

Use ⬜ for queued work, 🟡 for active or unverified work and ✅ for completed work with evidence and revision. Tick checkboxes only when verified.

## 3. Done

- The [DX1 plan](dx1.plan.md) keeps the monorepo and gives each step an isolated worktree and final review on main.
- DX1.0 added disposable [baseline measurements](../benchmarks/validation-baseline.md), cold Clippy and starter fixture fixes, and bounded appearance updates. The reviewed step tree matches merge `0c089e3e`. Only documentation changed in `17833951`.
- [DX1.1](dx1-1.plan.md) (`52cdf27b`) deletes each gate's Rust output when it ends. DX1.2 (`16f15bb4`) adds `make affected-plan`, which explains the checks a change needs and runs nothing.

## 4. Next

1. When authorized, start DX1.3 in `.worktrees/lane-dx1-3`: run the planned checks, beginning with the language server suite.
2. Record the first matched comparisons with DX1.3.

## 5. Known issues and open points

- **F16** · The desktop AOT gate passed in one run (8 min 24 s, all 15 samples), but only with the new timing retry. Metal startup missed its 50 ms limit in 7 of the 13 samples that measure it, at 79 to 441 ms. All seven repeats took 13 to 29 ms. That points to a slow first start which the shader warm-up does not remove. Not yet investigated. Frame times stayed within the limit.
- Formatter, iOS SDK, Gradle and linker warnings remain in the [review record](evidence.md#dx10-main-review). Coordinate heavy runs with active lanes and remove only [run-owned outputs](rust-cleanup.md).

## 6. Working locally

Use the [current lane instructions](../roadmap/lanes/README.md) for existing work. `make affected-plan` is available and advisory. The proposed `quick`, `affected` and `ci-full` targets are not. A gate that needs the engine compiles it from cold and removes it. After a gate, build an app again before you start it directly. Keep all DX1 tracker updates within this directory.

## 7. Session log

Newest first. Keep five entries at most. Record actual revision and evidence when a slice lands.

### 2026-12-28 · DX-W1 complete

- DX1.0 signed off with the amended budgets. DX1.1 and DX1.2 built, reviewed twice each and committed as `52cdf27b` and `16f15bb4` after the user's review. `make rust-adopt` moved 14 GB of existing Rust output on main and lost no file.
- Six full CI runs: 2 and 4 failed only on F17. Runs 5 and 6 passed back to back with the fix from the web-zerogc session. See the [gate table](evidence.md#dx-w1-main-review).
- The final checks exposed one defect in DX1.1, the cold proc-macro failure in `check-rust-mobile`. Fixed with a test. F17 was fixed by the web-zerogc session (`100d5f65`) and F18, the missing Android compiler in `check-rust-mobile`, in a follow-up.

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

## 8. Prompt for the next session

```text
Continue the Ravia UI build-improvement roadmap in /Users/pawelr/work/RaviaUi. Check git status, git log -5 and git worktree list first. Read AGENTS.md, then doc/build-improvement/{progress.md,roadmap.md,milestones/dx1.md,lanes/README.md,evidence.md,rust-cleanup.md} and doc/benchmarks/validation-baseline.md.

At handoff, main contained DX1.1 (per-run Rust cleanup, 52cdf27b) and DX1.2 (make affected-plan, 16f15bb4), signed off and not pushed. Two consecutive CI runs passed on that code with 5,335 managed tests. make docs passed. make aot-check failed on timing under load, and the three samples passed a rerun (F16, separate).

Only when I authorize it, start DX1.3 in its own worktree: a runner for the planned checks, beginning with the language server suite.

Keep current gates active and the AOT gate's limits unchanged. The target is affected checks per task and full checks once per integrated revision after the selector proves reliable. Ask whether main is safe before any landing. Do not commit or push unless I ask. Use session-handoff for the DX trackers at close-out.
```
