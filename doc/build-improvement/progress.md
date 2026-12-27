# Build improvement progress

Read this after [AGENTS.md](../../AGENTS.md). Keep this handoff short. Put task detail in the [milestone](milestones/dx1.md), scheduling in the [lane playbook](lanes/README.md) and results in the [evidence register](evidence.md).

## 1. Snapshot

| | |
|---|---|
| **Updated** | 2026-12-27 · Initial DX1 plan and lane trackers |
| **Branch at planning** | `main` |
| **Last commit observed** | `e91e923c` · docs(roadmap) record M10c F3a-4 part 2 and the Android fix |
| **DX1.0 workspace** | `.worktrees/lane-dx1-0` on `dx/1-0-baseline` from the roadmap commit on main. Other agents have work in progress in the root checkout. |
| **Current milestone** | ⬜ DX1 · 0/8 slices verified · no implementation started |
| **Next step** | DX-W0 · agree on timing and disk measurement in the DX1.0 worktree. |
| **Tests and timings** | None run for DX1. Baseline pending. 0/30 proposed comparisons and 0/8 blocking scenarios verified. |
| **Policy** | Current gates remain active. Affected checks per task and full checks once per integrated revision are the agreed destination. |

## 2. Milestones

| Milestone | Status | Links |
|---|---|---|
| DX1 · Modular monorepo and affected validation | ⬜ Planned | [Roadmap](roadmap.md) · [Steps](milestones/dx1.md) · [Waves](lanes/README.md) |

Use ⬜ for queued work, 🟡 for active or unverified work and ✅ for completed work with evidence and revision. Tick checkboxes only when verified.

## 3. Done

- The team chose to keep one repository and change validation ownership after the selector proves reliable.
- Each step uses its own [worktree](lanes/README.md#2-one-worktree-per-step) and receives final review on main. [Rust cleanup](rust-cleanup.md) is required after every validation run.
- The [draft plan](dx1.plan.md) incorporates the [planning critique](dx1.review.md). No code, gates or agent instructions changed.

## 4. Next

1. Review the [baseline protocol](evidence.md) and choose an uncontended measurement window with the coordinator.
2. Once authorized, measure time, peak disk use and residual artifacts in the DX1.0 worktree. Clean run-owned outputs after every measurement.

## 5. Known issues and open points

- The reported 40+ minute wait has no controlled stage breakdown yet.
- Active product lanes share build machinery. Prevent cleanup and heavy validation from colliding with them.
- No general integration workflow currently enforces the future policy. Select the integration owner and evidence location before DX1.7.

## 6. Working locally

Use the [current lane instructions](../roadmap/lanes/README.md) for existing work. The proposed `affected-plan`, `quick`, `affected` and `ci-full` targets are unavailable. Keep all DX1 tracker updates within this directory.

## 7. Session log

Newest first. Keep five entries at most. Record actual revision and evidence when a slice lands.

### 2026-12-27 · Planning handoff

- Inspected `main` at `e91e923c`. Documented DX-W0 through DX-W6, including the SQLite and Maps checkpoints.
- Recorded the target policy and open verification work. No implementation or performance results.
- Added mandatory per-run Rust cleanup and nine step worktrees with individual main reviews. Only DX1.0 is assigned for initial setup.

## 8. Prompt for the next session

```text
Continue Ravia UI DX1.0 in .worktrees/lane-dx1-0 on dx/1-0-baseline. Check live Git state first. Read AGENTS.md and doc/build-improvement/{progress.md,roadmap.md,milestones/dx1.md,lanes/README.md,rust-cleanup.md,evidence.md}. Start with the timing and disk protocol. Keep current gates in force. Do not implement, run checks, clean, commit or push without a new request.
```
