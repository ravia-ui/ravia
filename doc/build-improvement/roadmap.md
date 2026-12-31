# DX3 roadmap · Independent development and faster validation

[Plan](dx3.plan.md) · [Status](progress.md) · [Schedule](lanes/dx3.md) · [Checklist](milestones/dx3.md) · [Evidence](dx3-evidence.md)

DX2 established the seven logical layers and activated tiered validation. DX3 addresses the remaining dependencies between feature tests, samples and expensive integration workloads. Keep the existing public Video API, Android feed compatibility and full integration guarantees.

| Wave | Deliverable | Stages |
|---|---|---|
| W0 | Baseline case ledger, exact edge guards, measurements | 3.0 |
| W1 | Independent Three and application suites, neutral assets, lean Android adapters | 3.2 and 3.4 |
| W2 | Smaller feature suites, isolated integration groups, compatible playback separation | 3.1, 3.4 and 3.5 |
| W3 | Proven private change selection with complete consumer coverage | 3.3 |
| W4 | Bounded task defaults for groups with measured speedup, resource safety and exact parity | 3.5 |
| W5 | Combined proof, recovery drill and independent closeout | 3.6 |

Budget **24–40 engineering days** across seven workstreams. Reforecast from W0 and W2. W0 keeps this range, because it moved nothing and so measured no migration rate. It did find work that the plan does not name: a tools and diagnostics suite and an owner for the M7d.Web cases ([decisions](dx3-w0-ledger.md#decisions-needed)). Reforecast after W1 with real moves. Parallel work can reduce elapsed time, while integration, hardware access and quiet-host trials remain serialized. [Lane assignments](lanes/dx3.md) govern dispatch.

---

# DX2 roadmap · Build and test one layer at a time

**31 December 2026 · W0–W7 complete & activated at `789a11a5`.** [Next action](progress.md) · [Target diagrams](dx2-architecture.md) · [Detailed steps](dx2.plan.md) · [Status](milestones/dx2.md) · [Evidence](dx2-evidence.md)

## 1. Outcome

A change to projection math should compile and test with no graphics engine on disk. A native placement edit should exercise the changed Rust code without .NET. A private renderer edit should be testable with a small, compatible consumer. Shared contract changes must reach every affected client.

Follow the [canonical Ravia architecture](../02-architecture-and-rendering.md#canonical-ravia-architecture). Build a module with its **dependencies** for local feedback. A build prerequisite alone cannot select its own tests. Use its **consumers** to test compatibility at the appropriate wider scope. Never assume that stable signatures prove stable behavior.

## 2. Transition from DX1

Preserve the measured baseline, per-run cleanup and affected-plan graph. DX1.3 is complete (`5d02e1f6`). It added the runner and the coverage changes. Reconcile them in DX2.0. Neither the old SQLite-first sequence nor the alternate eleven-project split sets the new order. DX1.4 through DX1.7 are superseded. No retired exit counter or pending approval transfers to DX2.

The new organizing rule is the minimum set of dependencies needed to execute a test. Separate Maps from fake MapLibre API tests so projection never requires a provider build. Keep screenshot and real-layout cases with rendering. Select behavior by case, compile by dependency and schedule ready work by resource availability across [all areas](dx2-architecture.md#areas). A project named after a feature can still pull in the entire engine.

## 3. Parallel delivery and estimates

Follow the [wave schedule and release conditions](lanes/README.md#wave-schedule). Stages group technical work and cost. Waves determine when work starts. Up to three implementers can run in parallel. D independently verifies the combined changes. The coordinator serializes integration.

| Wave | Deliverable |
|---|---|
| W0 | Close the DX1.3 handoff, then establish one verified inventory and baseline. |
| W1 | Native rebuild tracking, routing foundations and Maps isolation in parallel. |
| W2 | Geometry, selection enforcement, runtime and control-state tests. |
| W3 | Frame ABI, expensive fixture isolation, final routing proof and scheduler prototype. |
| W4 | Independent layout and engine probe, live scheduling and isolated sample phases. |
| W5 | ✅ [Integrated](dx2-evidence.md#w5-integration-on-main) at `97ba6bad` after `9c72b478`. Images, typography, Android video and F14. |
| W6 | ✅ [Integrated](dx2-evidence.md#w6-integration-on-main) at `294712b7`. Paint, GPU and software crates, feature routing and Maps/Web boundaries. |
| W7 | ✅ [Activated](dx2-evidence.md#w7-activation-on-main) at `789a11a5` (`refs/ravia/verified-integration` seeded at `789a11a5`). V1–V3 combined verification, recovery drill and policy activation complete. |

### Effort by workstream

| Workstream | Output | Dependency | Effort for one experienced engineer |
|---|---|---|---|
| DX2.0 | Reconciled DX1.3 handoff, final base and open failures | ✅ DX1.3 complete | Included in Stage 1 |
| Stage 1 · 1.0–1.4 | Managed test projects, explicit fixtures, focused and affected routing with required and forbidden case sets | DX2.0 | 3–6 person-weeks, including 2–4 days for Maps |
| Stage 1 · 1.5–1.6 | Bounded parallel checks, isolated sample production and exclusive measured smoke | Prototype during W3. Live runs require verified 1.4 and fixtures | Additional 2–4 person-weeks |
| Stage 2 · 2.0–2.1 | Rebuild tracking and first independent native package | W0 for tracking, verified 2.0 for extraction | 1–2 person-weeks |
| Stage 2 · 2.2–2.4 and Stage 3 · 3.1–3.2 | Independent frame, layout, text, image and graphics builds. Compatible engine smoke consumer | Geometry and build input checks | 4–8 person-weeks combined |
| Stage 3 · 3.3–3.4 | Android video and Web map boundaries, compatibility fixtures | Stable platform hooks and viewport contracts | 3–6 person-weeks |
| Activation | Verified selection, integration and rollback | All applicable rows and negative controls | Evidence gathered throughout, included above |

**Working estimate of 13–26 person-weeks.** A preliminary calendar range of 5–11 weeks assumes three available implementers, independent verification and enough build capacity. Reforecast from actual lane durations, shared preparation, review and serial integration after W2. The added range assumes one coordinator and a two-app pilot using existing tools. It includes a serial fallback for publishers that cannot safely overlap. This estimate assumes the existing runner and validation tools can be extended. Re-estimate at the handoff if those inputs are missing and again after Maps, the scheduler pilot and geometry from actual migration, coverage and review costs. Platform SDK failures, worktree queues, public API breaks and release coordination can extend the schedule. Stop expanding a split that removes no dependency and yields no useful improvement. Record the remaining limitation and agree a revised scope before claiming completion.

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
