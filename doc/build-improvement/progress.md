# Build improvement progress

Read this after [AGENTS.md](../../AGENTS.md). Keep this handoff short. Put task detail in the [milestone](milestones/dx1.md), scheduling in the [lane playbook](lanes/README.md) and results in the [evidence register](evidence.md).

## 1. Snapshot

| | |
|---|---|
| **Updated** | 2026-12-27 · DX1.0 CI passed, desktop AOT open |
| **Branch at planning** | `main` |
| **Step base** | `8d5cb0f3` · DX1 roadmap |
| **DX1.0 workspace** | `.worktrees/lane-dx1-0` on `dx/1-0-baseline` from the roadmap commit on main. Other agents have work in progress in the root checkout. |
| **Current milestone** | 🟡 DX1.0 · 0/8 slices verified on main |
| **Next step** | DX-W0 · review [F16 and the CI results](../benchmarks/validation-baseline.md#desktop-nativeaot-after-the-host-change) and the feedback budgets. |
| **Tests and timings** | [Cold CI](../benchmarks/validation-baseline.md#direct-ci-recheck) passed in 46 min 9 s with 90.14% managed coverage. Focused edits had a 22.17 s median. 0/30 proposed comparisons and 0/8 blocking scenarios verified. |
| **Policy** | Current gates remain active. Affected checks per task and full checks once per integrated revision are the agreed destination. |

## 2. Milestones

| Milestone | Status | Links |
|---|---|---|
| DX1 · Modular monorepo and affected validation | 🟡 CI passed, AOT open | [Roadmap](roadmap.md) · [Steps](milestones/dx1.md) · [Waves](lanes/README.md) |

Use ⬜ for queued work, 🟡 for active or unverified work and ✅ for completed work with evidence and revision. Tick checkboxes only when verified.

## 3. Done

- The team chose to keep one repository and change validation ownership after the selector proves reliable.
- Each step uses its own [worktree](lanes/README.md#2-one-worktree-per-step) and receives final review on main. [Rust cleanup](rust-cleanup.md) is required after every validation run.
- The [draft plan](dx1.plan.md) incorporates the [planning critique](dx1.review.md). The existing gate policy remains in effect.

## 4. Next

1. Check the latest CI and AOT evidence, outstanding warnings and budget approval. Keep integration pending.
2. **Ask the user whether main is safe before moving any changes to it.** Other agents are working there. Wait for explicit approval.

## 5. Known issues and open points

- The [worktree changes](../benchmarks/validation-baseline.md#worktree-fixes) address cold Clippy, starter Metal smoke and an appearance flush race. The original cause of the one Metal latency spike remains uncertain.
- The [standalone desktop AOT gate](../benchmarks/validation-baseline.md#desktop-nativeaot-after-the-host-change) failed on Metal sample timings. Leave it unchanged at the user’s request and track F16 separately.
- Active product lanes share build machinery. Prevent cleanup and heavy validation from colliding with them.
- No general integration workflow currently enforces the future policy. Select the integration owner and evidence location before DX1.7.

## 6. Working locally

Use the [current lane instructions](../roadmap/lanes/README.md) for existing work. The proposed `affected-plan`, `quick`, `affected` and `ci-full` targets are unavailable. Keep all DX1 tracker updates within this directory.

## 7. Session log

Newest first. Keep five entries at most. Record actual revision and evidence when a slice lands.

### 2026-12-27 · DX1.0 verification follow-up

- In the same worktree, addressed the cold Clippy and Metal smoke issues. Both checks passed. The starter used Metal on its first attempt, with 0 B allocated across 120 frames.
- Extended scope with the user's approval to fix the appearance race. Four controlled interleavings failed on the old host and passed on the updated host. All 52 portable tests passed.
- The macOS host suite passed 22/22 in isolation after the external consumer timed out under full load. Desktop publishes succeeded for all 15 samples across multiple commands. The separate AOT gate remains red.
- Direct `make ci` passed all 5,157 managed tests, 725 Rust executions and 54 model checks. Scratch removed. Local SDK, formatter and Gradle warnings remain.
- Uncommitted on `dx/1-0-baseline`. Current gate policy remains in effect.

### 2026-12-27 · DX1.0 worktree

- Added opt-in instrumentation and a disposable benchmark driver on `8d5cb0f3`. All 16 observer tests passed. Changes remain uncommitted.
- Recorded [CI and language timings](../benchmarks/validation-baseline.md), nested builds and zero remaining private scratch. One of 5,140 managed tests failed. No policy change.
- No landing authorized. Confirm main is safe with the user before moving anything.

### 2026-12-27 · Planning handoff

- Inspected `main` at `e91e923c`. Documented DX-W0 through DX-W6, including the SQLite and Maps checkpoints.
- Recorded the target policy and open verification work. No implementation or performance results.
- Added mandatory per-run Rust cleanup and nine step worktrees with individual main reviews. Only DX1.0 is assigned for initial setup.

## 8. Prompt for the next session

```text
Continue Ravia UI DX1.0 in .worktrees/lane-dx1-0 on dx/1-0-baseline. Check live Git state first. Read AGENTS.md and doc/build-improvement/{progress.md,roadmap.md,milestones/dx1.md,lanes/README.md,rust-cleanup.md,evidence.md}. Review the baseline evidence and open DX1.0 steps. Keep current gates in force. Ask the user whether main is safe before any landing. Do not commit or push without authorization.
```
