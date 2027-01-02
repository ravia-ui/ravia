# Ravia UI build improvement

**DX3 · W0–W4 verified.** [W4 feature isolation](dx3-evidence.md#w4-results) is complete. W5 is not released. Keep the [canonical architecture](../02-architecture-and-rendering.md#canonical-ravia-architecture) and [validation policy](../../AGENTS.md).

| Need | Start here |
|---|---|
| Reuse saved measurements before timing work | [Performance register](performance.md) |
| Current state and next-session prompt | [Progress](progress.md) |
| Understand DX3 scope, decisions and implementation | [Roadmap](roadmap.md) · [Detailed plan](dx3.plan.md) |
| Plan one native engine with independent crates | [W5 composition, migration and reuse](dx3.plan.md#unified-engine) · [Saved build overlap](performance.md#native-build-overlap) |
| Skip unchanged compilation between local edits | [W5.2 developer cache](dx3.plan.md#developer-cache) · [Storage and cleanup](rust-cleanup.md#w52-developer-cache) · [W4 costs](performance.md#w4-focused-build-costs) |
| Assign owners and combine concurrent changes | [DX3 waves and lanes](lanes/dx3.md) |
| Find frozen edges, case and asset destinations, open decisions | [W0 ledger](dx3-w0-ledger.md) |
| Track delivery and verify each exit | [Checklist](milestones/dx3.md) · [Evidence and measurements](dx3-evidence.md) |
| Review risks and decisions | [Independent critique](dx3.review.md) |
| Manage native outputs | [Rust cleanup contract](rust-cleanup.md) |

## DX2 · Completed

[Architecture and project diagrams](dx2-architecture.md) · [Plan](dx2.plan.md) · [Schedule](lanes/README.md) · [Checklist](milestones/dx2.md) · [Review](dx2.review.md) · [Evidence](dx2-evidence.md)

Keep one shipped native library with independent crates. Use focused checks per edit, affected checks per task and full serial integration. Preserve private runtime Option A. DX1.4–DX1.7 remain superseded.

## Historical records

[DX1 results](evidence.md) · [DX1 milestones and findings](milestones/dx1.md) · [Original plan](dx1.plan.md) · [Review](dx1.review.md) · [Cleanup design](dx1-1.plan.md) · [Runner](dx1-3.plan.md) · [Test split measurements](dx1-4.plan.md) · [Baseline](../benchmarks/validation-baseline.md)
