# Build improvement progress

**29 December 2026 · DX2 is planned. Implementation waits for the current DX1.3 session to finish.** [Canonical architecture](../02-architecture-and-rendering.md#canonical-ravia-architecture) · [Target diagrams](dx2-architecture.md) · [Roadmap](roadmap.md) · [Implementation plan](dx2.plan.md) · [Checklist](milestones/dx2.md) · [Ownership](lanes/README.md)

## Current handoff

The initial planning snapshot was `a2a17475`. At review, main was `4249e576` and the DX1.3 session in `.worktrees/lane-dx1-3` on `dx/1-3-runner` was at `5f4fa187` with local build and coverage changes. Its tip, status and files can change. No DX1.3 result has been counted here. No DX2 implementation worktree has been created.

| Work | Evidence or next action |
|---|---|
| DX1.0 baseline | Verified `0c089e3e` in [the original register](evidence.md#dx10-main-review) |
| DX1.1 cleanup and DX1.2 preview | Verified `52cdf27b` and `16f15bb4` in [the review](evidence.md#dx-w1-main-review) |
| DX1.3 | Finish existing session. Record landed changes, incomplete checks, measured costs and outstanding failures in [the DX2 entry record](dx2-evidence.md#1-entry-record). |
| Later DX1 work | Superseded, including the grouped migration draft in the runner worktree |
| DX2 | No wave released. [W0](lanes/README.md#wave-schedule) starts with DX2.0 and 1.0. Release W1 only on their verified combined revision. |

When reconciling overlapping documentation, keep the DX2 index, roadmap, checklist and lane order. Preserve DX1.3 measurements and decisions as dated history. Keep pending code under its original owner. Do not replace these files with older copies from a runner branch. Preserve F16 timing history and the [other findings](milestones/dx1.md#4-work-found-during-planning-and-building). Recheck current results before calling any outstanding failure fixed.

## Next-session prompt

```text
Coordinate DX2 in RaviaUi after DX1.3. Read AGENTS.md, the canonical architecture in doc/02-architecture-and-rendering.md and doc/build-improvement/{progress.md,lanes/README.md,dx2.plan.md,dx2-architecture.md,dx2.review.md,milestones/dx2.md,dx2-evidence.md}. Follow the W0–W7 schedule.

Check git status, git log -5, git worktree list and make help. Confirm DX1.3 ended. If still active, leave it untouched and report the blocker. Preserve unrelated work. Do not resume DX1.4–DX1.7.

Start W0 on the verified main base in a dedicated worktree. Complete DX2.0 by recording what landed, runner and coverage behavior, failures and owners. Then implement 1.0, inventory cases, fixtures, hidden builds, timings and coverage, and prove missing or duplicate results fail. Obtain independent review and run the current gates.

Prepare W1 assignments and reserve shared files. Only after W0 is verified and integrated on main, launch A for native rebuild tracking, B for routing foundations and C for Maps and fake MapLibre isolation in separate worktrees. D verifies independently. Serialize integration and performance measurements.

Record evidence, blockers and next steps. Keep current validation policy until W7. Do not commit, merge or push without my approval.
```

## Session log

- 2026-12-29 · Replaced serial stage ordering with [eight waves](lanes/README.md#wave-schedule). Native and managed work begin together in W1. [Wave records](dx2-evidence.md#wave-record) are empty pending DX1.3 closure.
- 2026-12-29 · [Readiness audit](dx2.review.md#final-readiness-audit) covered runner evidence, CI enforcement and native dependency direction. Reconcile pending DX1.3 work before starting DX2.
- 2026-12-28 · Adopted the seven-layer architecture and added independence checks to DX2. Implementation remains pending.
- 2026-12-28 · Added target diagrams, area inventory, parallel test and sample stages. Managed subset experiments remain planning evidence.
- 2026-12-28 · The user replaced the remaining DX1 plan and confirmed one native library and the three levels of validation. Planning only.
