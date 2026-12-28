# DX2 roadmap · Build and test one layer at a time

**29 December 2026 · Planned.** [Next action](progress.md) · [Target diagrams](dx2-architecture.md) · [Detailed steps](dx2.plan.md) · [Status](milestones/dx2.md) · [Evidence](dx2-evidence.md)

## 1. Outcome

A change to projection math should compile and test with no graphics engine on disk. A native placement edit should exercise the changed Rust code without .NET. A private renderer edit should be testable with a small, compatible consumer. Shared contract changes must reach every affected client.

Follow the [canonical Ravia architecture](../02-architecture-and-rendering.md#canonical-ravia-architecture). Build a module with its **dependencies** for local feedback. A build prerequisite alone cannot select its own tests. Use its **consumers** to test compatibility at the appropriate wider scope. Never assume that stable signatures prove stable behavior.

## 2. Transition from DX1

Preserve the measured baseline, per-run cleanup and affected-plan graph. Reconcile whatever the current DX1.3 session delivers, including runner and coverage changes if they land. Neither the old SQLite-first sequence nor the alternate eleven-project split sets the new order. DX1.4 through DX1.7 are superseded. No retired exit counter or pending approval transfers to DX2.

The new organizing rule is the minimum set of dependencies needed to execute a test. Separate Maps from fake MapLibre API tests so projection never requires a provider build. Keep screenshot and real-layout cases with rendering. Select behavior by case, compile by dependency and schedule ready work by resource availability across [all areas](dx2-architecture.md#areas). A project named after a feature can still pull in the entire engine.

## 3. Sequence and estimates

| Order | Output | Dependency | Effort for one experienced engineer |
|---|---|---|---|
| DX2.0 | Reconciled DX1.3 handoff, final base and open failures | Current session has ended | Included in Stage 1 |
| Stage 1 · 1.0–1.4 | Managed test projects, explicit fixtures, focused and affected routing with required and forbidden case sets | DX2.0 | 3–6 person-weeks, including 2–4 days for Maps |
| Stage 1 · 1.5–1.6 | Bounded parallel checks, isolated sample production and exclusive measured smoke | Verified 1.4 selection and fixtures | Additional 2–4 person-weeks |
| Stage 2 · 2.0–2.1 | Rebuild tracking and first independent native package | Verified Stage 1 | 1–2 person-weeks |
| Stage 2 · 2.2–2.4 and Stage 3 · 3.1–3.2 | Independent frame, layout, text, image and graphics builds. Compatible engine smoke consumer | Geometry and build input checks | 4–8 person-weeks combined |
| Stage 3 · 3.3–3.4 | Android video and Web map boundaries, compatibility fixtures | Renderer contracts stable | 3–6 person-weeks |
| Activation | Verified selection, integration and rollback | All applicable rows and negative controls | Evidence gathered throughout, included above |

**Working estimate of 13–26 person-weeks.** The added range assumes one coordinator and a two-app pilot using existing tools. It includes a serial fallback for publishers that cannot safely overlap. This estimate assumes the existing runner and validation tools can be extended. Re-estimate at the handoff if those inputs are missing and again after Maps, the scheduler pilot and geometry from actual migration, coverage and review costs. Platform SDK failures, worktree queues, public API breaks and release coordination can extend the schedule. Stop expanding a split that removes no dependency and yields no useful improvement. Record the remaining limitation and agree a revised scope before claiming completion.

## 4. Development and integration

| When | Desired behavior once activated |
|---|---|
| Edit | Run the owner’s focused checks. Report what remains. Reuse normal managed outputs. |
| Task handoff | Recompute affected inputs since the task base. Run complete selected suites plus cross-boundary checks. Flag every deferred gate. |
| Integration | Recompute from the last verified integration revision. Run full CI and all applicable extras on the exact combined tree. |
| Uncertain impact | Widen to full validation. Do not advance the verified baseline on incomplete or stale results. |

Require [cold and warm selection checks](dx2.plan.md#independence-acceptance-cases) before activating each reduced route. Retain existing safety rules throughout implementation. The [activation criteria](dx2.plan.md#6-prove-the-workflow-before-switching) are a separate deliverable.

## 5. Proposed feedback budgets

| Measured scenario | Goal |
|---|---:|
| Explain a change | Under 2 s |
| Geometry package compilation and tests in a disposable root | 1–5 s |
| Managed focused check after an edit | Under 30 s |
| Managed affected task | Under 2 min |
| Larger affected task | Under 5 min |
| Standard integration CI | Under 20 min |

Measure total time including setup, waiting, execution and cleanup, and break it down by stage. Keep device, package, docs and AOT times separate. The [starting measurements](dx2-evidence.md) are feasibility evidence. These budgets remain targets. A missed budget requires analysis and a recorded decision. It never justifies omitting checks.
