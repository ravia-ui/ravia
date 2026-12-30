# Ravia UI build improvement

**DX2 · Independent layers** replaces the remaining DX1 roadmap. DX1.3 is finished, see its [closing record](dx1-3.plan.md#12-closing-record). W0–W6 are complete on local `main`. [W7 is next](dx2-evidence.md#w7-reservations). Do not start DX1.4–DX1.7 or the alternate grouped test migration.

Start with the **[canonical Ravia architecture](../02-architecture-and-rendering.md#canonical-ravia-architecture)**. Use the [DX2 ownership map and diagrams](dx2-architecture.md) to place code and the [independence acceptance cases](dx2.plan.md#independence-acceptance-cases) to decide which tests must run or stay out.

Use the **[W0–W7 schedule](lanes/README.md#wave-schedule)** to launch implementation lanes. W0–W6 completed all managed, native and platform separations. W7 owns V1–V3 combined verification, recovery and policy activation.

Start with [progress and the next-session prompt](progress.md). The [roadmap](roadmap.md) explains why the work is ordered this way. The [implementation plan](dx2.plan.md) specifies what to change and how to verify it.

| Need | Document |
|---|---|
| Find the next step and its exit conditions | [DX2 checklist](milestones/dx2.md) |
| Coordinate concurrent work and integration | [Ownership and worktrees](lanes/README.md) |
| Reproduce the starting measurements or record new ones | [DX2 evidence](dx2-evidence.md) |
| Check design risks and responses | [Independent review](dx2.review.md) |
| Manage native outputs | [Rust cleanup contract](rust-cleanup.md) |

Keep one native library with independent internal crates. After verification, use focused checks per edit, affected checks per task and full gates on integration. [Current gate requirements](../../AGENTS.md) apply until the policy change lands.

## Historical records

[DX1 results](evidence.md) · [DX1 milestones and findings](milestones/dx1.md) · [Original plan](dx1.plan.md) · [Review](dx1.review.md) · [Cleanup design](dx1-1.plan.md) · [Runner](dx1-3.plan.md) · [Test split measurements](dx1-4.plan.md) · [Baseline](../benchmarks/validation-baseline.md)

These records explain earlier decisions. If another worktree carries a different queue, preserve its verification evidence and use DX2 for scheduling.
