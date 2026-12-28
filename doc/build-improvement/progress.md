# Build improvement progress

**29 December 2026 · ✅ DX1.3 is complete (`5d02e1f6`). W0 of DX2 can start now.** [Canonical architecture](../02-architecture-and-rendering.md#canonical-ravia-architecture) · [Target diagrams](dx2-architecture.md) · [Roadmap](roadmap.md) · [Implementation plan](dx2.plan.md) · [Checklist](milestones/dx2.md) · [Ownership](lanes/README.md)

## Current handoff

DX1.3 delivers `make quick`, `make affected` and a faster `make coverage`. Full CI passed in 34 min 20 s on `8e20e28d` with this change, after a first run with one failed test. Read the [closing record](dx1-3.plan.md#12-closing-record) for what was and was not checked. The runner worktree and its branch are removed. No DX2 implementation worktree has been created.

| Work | Evidence or next action |
|---|---|
| DX1.0 baseline | Verified `0c089e3e` in [the original register](evidence.md#dx10-main-review) |
| DX1.1 cleanup and DX1.2 preview | Verified `52cdf27b` and `16f15bb4` in [the review](evidence.md#dx-w1-main-review) |
| DX1.3 | ✅ Complete, `5d02e1f6`. Accepted by the user, see [the DX2 entry record](dx2-evidence.md#1-entry-record). Read its unchecked items during DX2.0. |
| Later DX1 work | Superseded, including the grouped migration draft in the runner worktree |
| DX2 | [W0](lanes/README.md#wave-schedule) is released and not started. It begins with DX2.0 and 1.0. Release W1 only on their verified combined revision. |

When reconciling overlapping documentation, keep the DX2 index, roadmap, checklist and lane order. Preserve DX1.3 measurements and decisions as dated history. Keep pending code under its original owner. Do not replace these files with older copies from a runner branch. Preserve F16 timing history and the [other findings](milestones/dx1.md#4-work-found-during-planning-and-building). Recheck current results before calling any outstanding failure fixed.

## Next-session prompt

```text
Coordinate DX2 in RaviaUi after DX1.3. Read AGENTS.md, the canonical architecture in doc/02-architecture-and-rendering.md and doc/build-improvement/{progress.md,lanes/README.md,dx2.plan.md,dx2-architecture.md,dx2.review.md,milestones/dx2.md,dx2-evidence.md}. Follow the W0–W7 schedule.

Check git status, git log -5, git worktree list and make help. DX1.3 is complete on main at 5d02e1f6 and blocks nothing. Read section 12 of doc/build-improvement/dx1-3.plan.md. Preserve unrelated work. Do not resume DX1.4–DX1.7.

Start W0 on the verified main base in a dedicated worktree. Complete DX2.0 by recording what landed, runner and coverage behavior, failures and owners. Then implement 1.0, inventory cases, fixtures, hidden builds, timings and coverage, and prove missing or duplicate results fail. Obtain independent review and run the current gates.

Prepare W1 assignments and reserve shared files. Only after W0 is verified and integrated on main, launch A for native rebuild tracking, B for routing foundations and C for Maps and fake MapLibre isolation in separate worktrees. D verifies independently. Serialize integration and performance measurements.

Record evidence, blockers and next steps. Keep current validation policy until W7. Do not commit, merge or push without my approval.
```

## Session log

- 2026-12-29 · Completed DX1.3 in `5d02e1f6` and released W0, with a [closing record](dx1-3.plan.md#12-closing-record). Reopened F14, a zero-allocation test that failed in one of two full CI runs.
- 2026-12-29 · Replaced serial stage ordering with [eight waves](lanes/README.md#wave-schedule). Native and managed work begin together in W1. [Wave records](dx2-evidence.md#wave-record) were empty at that point.
- 2026-12-29 · [Readiness audit](dx2.review.md#final-readiness-audit) covered runner evidence, CI enforcement and native dependency direction. The pending DX1.3 work has since landed.
- 2026-12-28 · Adopted the seven-layer architecture and added independence checks to DX2. Implementation remains pending.
- 2026-12-28 · Added target diagrams, area inventory, parallel test and sample stages. Managed subset experiments remain planning evidence.
- 2026-12-28 · The user replaced the remaining DX1 plan and confirmed one native library and the three levels of validation. Planning only.
