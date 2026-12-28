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
| DX2 | No verified steps. Next is DX2.0, then 1.0 and 1.1. |

When reconciling overlapping documentation, keep the DX2 index, roadmap, checklist and lane order. Preserve DX1.3 measurements and decisions as dated history. Keep pending code under its original owner. Do not replace these files with older copies from a runner branch. Preserve F16 timing history and the [other findings](milestones/dx1.md#4-work-found-during-planning-and-building). Recheck current results before calling any outstanding failure fixed.

## Next-session prompt

```text
Start DX2 in RaviaUi after DX1.3. Read AGENTS.md, the canonical architecture in doc/02-architecture-and-rendering.md, and doc/build-improvement/{README.md,progress.md,dx2.plan.md,dx2-architecture.md,dx2.review.md,milestones/dx2.md,lanes/README.md,dx2-evidence.md}.

Check git status, git log -5, git worktree list and make help. Confirm DX1.3 has ended. If still active, leave it untouched and report the blocker. Otherwise complete DX2.0. Record what actually landed on main, runner and coverage behavior, outstanding checks and owners. Preserve pending work. Do not resume DX1.4–DX1.7.

Then implement DX2.1.0 in a dedicated worktree. Inventory test cases, fixtures, hidden builds, dependencies, timings and coverage. Prove missing or duplicate results fail. Verify the step before moving to DX2.1.1, the separate Maps and fake MapLibre suites.

Keep current gates active. Building a prerequisite must not trigger its unit tests. Preserve one shipped native library and Android NuGet compatibility. Update the DX2 checklist, evidence and handoff. Do not commit or push unless I ask.
```

## Session log

- 2026-12-29 · [Readiness audit](dx2.review.md#final-readiness-audit) covered runner evidence, CI enforcement and native dependency direction. Reconcile pending DX1.3 work before starting DX2.
- 2026-12-28 · Adopted the seven-layer architecture and added independence checks to DX2. Implementation remains pending.
- 2026-12-28 · Added target diagrams, area inventory, parallel test and sample stages. Managed subset experiments remain planning evidence.
- 2026-12-28 · The user replaced the remaining DX1 plan and confirmed one native library and the three levels of validation. Planning only.
- 2026-12-28 · DX1.1 and DX1.2 had two consecutive passing CI runs with 5,335 managed tests and 90.04% merged coverage. Desktop timing was tracked separately.
