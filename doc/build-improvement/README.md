# Ravia UI build improvement

**DX1 · Modular monorepo and affected validation**

Planning snapshot, 2026-12-27. Implementation has not started.

Start with [progress](progress.md) for the next action. The [roadmap](roadmap.md) defines the outcome. The [milestone checklist](milestones/dx1.md) tracks the work needed to get there.

| If you are… | Open |
|---|---|
| Picking up a session | [Snapshot and handoff prompt](progress.md) |
| Coordinating work | [Wave order, ownership and integration](lanes/README.md) |
| Starting or retiring a step | [Worktree register and main review](lanes/README.md#2-one-worktree-per-step) |
| Managing Rust outputs | [Per-run cleanup contract](rust-cleanup.md) |
| Designing a slice | [Implementation plan](dx1.plan.md) and [review findings](dx1.review.md) |
| Working on a lane | [Build](lanes/lane-a-build.md) · [Selection](lanes/lane-b-selection.md) · [Test isolation](lanes/lane-c-tests.md) · [Verification](lanes/lane-d-verification.md) |
| Recording results | [Evidence template](evidence.md) and [slice tracker](milestones/dx1.md) |

The agreed destination is affected checks for each task and one complete validation per integrated revision. [Current repository rules](../../AGENTS.md) remain in effect until DX1.7. The proposed commands in these documents are design examples.

This track follows the [product roadmap](../roadmap/roadmap.md) conventions. Its wave IDs and lane assignments are local to DX1. Keep build-improvement status here so product teams can continue updating [their own trackers](../roadmap/progress.md) independently.
