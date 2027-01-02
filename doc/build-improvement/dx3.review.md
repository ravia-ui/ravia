# DX3 independent plan review

[Revised plan](dx3.plan.md) · [Wave assignments](lanes/dx3.md) · [Exit checklist](milestones/dx3.md)

The first review and its section references describe the original W0 plan. See the [W3–W7 revision](#revision-review), [W5 engine review](#w5-engine-review), [W5.2 reuse review](#developer-cache-review) and [current schedule](lanes/dx3.md).

## Verdict

Sound with fixes to the Video exit, migration evidence and scheduler proof.

## Findings

1. **[Major] Mandatory extraction conflicts with compatibility.** §6 requires a policy move even if no compatible hook exists. `VideoSlotTable` consumes seeks directly during reconciliation. `VideoManager` consumes them through `SeekSuppressed` in two submission paths with different DRM handling. `IVideoPlayerFactory.CreatePlayer` receives only source and DRM mode. Freeze `IVideoController` and `VideoProps` too. Require a W0 feasibility trace through all three paths. If no move preserves third-party behavior, retain runtime ownership, document the blocker and mark extraction deferred without blocking independent waves.
2. **[Major] Multiple filters can collide.** `live_schedule.plan_to_jobs` keys filters by check ID and `build_suite_dag` uses that ID for test jobs. W2 creates multiple groups within one assembly. Give each group a unique identity through selection, execution, results and reservations, or combine filters deterministically. Test a mixed edit selecting two groups in one suite and compare exact case multiplicities.
3. **[Major] Coverage reconciliation needs a migration rule.** `inventory.reconcile_coverage_sets` remaps paths within each assembly and preserves line numbers. Moving production logic between Ravia and Video changes both. Freeze unchanged lines separately and require reviewed old-to-new assembly and executable-line mapping for changed code, with an omitted covered branch as a negative control.
4. **[Major] W1/W2 lane verification depends on shared wiring.** Separate registration patches can leave a lane’s actual validation running against an incomplete graph. Have the designated writer supply a complete temporary registration patch before lane checks. Record its hash and repeat affected checks after reconciliation if it changes.
5. **[Minor] Promotion needs a production control.** Compare bounded trials with ordinary serial `make affected` on the same real delta as well as worker 1. A faster scheduler can still regress the existing command.

## Missed or underexplored

- Add Android Core and compatibility host source paths to §10 if hook changes become necessary. Preserve separate pre-split and pre-DX3 feed identities.

## Path options

### A — Compatibility-first proof (recommended)

- Keep existing hooks, permit documented deferral and promote only measured groups. Some runtime validation may remain broad.

### B — Require extraction before release

- Guarantees a feature-owned example but may stall unrelated improvements pending a separate public contract decision.

## Questions for you

- None if the compatibility-first decision governs the W2 exit.

---

## Disposition after review

The user's compatibility decision selects A. The user also requires per-group speed, safety and exact parity before promotion. These are planning decisions. Implementation evidence is still pending.

| Finding | Resolution in the revised plan |
|---|---|
| 1 | W0 traces all four current seek sites including ticks. §6 freezes controller and props contracts. Require compatible moves where available, record incompatible ones as deferred and keep the runtime fallback broad |
| 2 | §8 combines same-suite filters deterministically, unions resource reservations and checks mixed selections under B7 |
| 3 | §3 distinguishes unchanged line parity from reviewed assembly/line migration and adds a loss control to B2 |
| 4 | The single-writer rules require a complete temporary registration patch and recorded digest before lane validation. Changes invalidate those results |
| 5 | The measurement protocol uses ordinary serial affected execution and scheduler worker 1 as controls |
| Additional scope | §10 includes conditional Core and compatibility edits. Android verification preserves both previous feed baselines separately |

**Planning review complete.** The next scope is W0 when implementation is requested. No wave result is implied.

## Revision review

Independent review of the W3–W7 revision, 1 January 2027. Original response follows.

## Verdict
Sound with fixes. The revised sequence keeps implementations, tests, build wiring and selection together, and preserves the integration gates.

## Findings
1. **Major — The Android gate matrix contradicts the active planner.** `dx3-evidence.md` prescribes separate packs and overlapping verification. `tools/validation/modules.json:197–203` specifies a single optional superset including Three, shared source probes and distinct legacy consumers. The listed Make command alone skips Feed B. Refer to the planner’s selected checks, supersession rules and both historical feed identities.
2. **Minor — The W3 zero-match fix needs a standalone proof.** `Makefile:43,313` normally emits no TRX without `TEST_RESULTS` or timings. Require the no-match check to fail in an ordinary invocation and with an existing report directory. Preserve the runner’s reports and original failure code.

## Missed or underexplored
- Explicitly classify W3’s combined delta. `28392d39` changed the root Makefile after verified `e8b5ae3f`. The shared build change rules out the smaller run even if the foundation review requires no product edits.

## Path options
### A — Reference existing planner checks (recommended)
- Preserves both feeds and removes duplicate work without changing tooling.

### B — Document the exact equivalent commands
- Easier to execute manually, but prone to drift as the planner changes.

## Questions for you
- None.

## Revision disposition

Adopted A in the [gate matrix](dx3-evidence.md#gate-matrix). The [plan](dx3.plan.md#4-w3--foundation) includes standalone and stale-report tests. The [handoff](progress.md) and [schedule](lanes/dx3.md) account for the intervening Makefile change. W3 remains unreleased.

## W5 engine review

Independent review of the proposed W5 change, 1 January 2027. Earlier wave status statements above are historical.

## Verdict
Sound with fixes before W5 implementation.

## Findings
1. **[Major] GPU privacy blocks a wholesale adapter move.** `three_producer/canvas.rs` accesses private `SharedRenderer` fields and `video.rs` uses `pub(super) create_video_bind_group_layout`. Keep generic conversion helpers inside GPU. Move the exclusive producer and ownership to the façade. Specify how Three compilation signals reach `native_heap::release_after_compile` after removing the dependency.
2. **[Major] Mobile producers are missing from §11.** `Ravia.Host.Android.Core.csproj` and `Ravia.Host.iOS.csproj` select separate roots, features and stamps. Android plugins partition outputs and `tests/AndroidHostConsumers/verify.py` asserts propagation. Include these files at W5 cutover. Test mixed legacy/default heads for duplicate writers and stale AAR or archive selection before W6 overlap.
3. **[Major] Mobile permission remains ambiguous.** `Ravia.App.Native.props` defaults the property to true. Specify whether unset mobile apps can directly create software renderers independently of host fallback. Test unset, true and false. `DoctorProbes.cs` can report compiled availability, but its own process cannot infer another app’s switch.
4. **[Major] Build-script environment can escape stamp invalidation.** `ravia_three/build.rs` consumes `RAVIA_BASISU_FULL_INIT`. The current stamp misses it. Include presence in producer identity and demonstrate a changed setting reaches Cargo even when source timestamps match.

## Missed or underexplored
- Exercise an old Three package with a new base on macOS. Its imported target actively removes the base dylib. Reject the combination before asset filtering.

## Path options
### A — Keep GPU conversion helpers local (recommended)
- Preserves encapsulation and avoids exposing renderer internals. Requires neutral helper names and tests.
### B — Move conversion code too
- Centralizes adaptation but needs narrow cross-crate GPU operations and renewed coverage.

## Questions for you
- None if unset mobile creation preserves the previous `Unsupported` result.

## W5 disposition

Adopted A in [§8](dx3.plan.md#unified-engine). The plan keeps conversion helpers inside GPU and forwards the compilation signal from the façade. It includes mobile producer ownership, mixed-package detection, an explicit managed permission table and environment-sensitive stamps. The [delivery checklist](milestones/dx3.md) tracks implementation and proof. This review covers the plan only.

## Developer cache review

Independent W5.2 plan review, 2 January 2027.

## Verdict
Sound with fixes before rollout.

## Findings
1. **Major** — `engine_probe.py` runs a dedicated `Ravia.Engine.Tests` process with an explicit loader. Its success cannot prove which library `DataGridTests` loaded. Verify the resolved path and digest inside the selected test host. Include a conflicting `bin` copy in the failure case.
2. **Major** — `Ravia.Native.SourceBuild.proj` checks both libraries and `.ravia-stamps` under the disposable target. `sync_stamp()` can invalidate restored outputs when the stamp is absent. Restore the matching stamp with both libraries before MSBuild evaluates the target. Prove zero Cargo builds on the second invocation.
3. **Major** — `cleanup.py` recognizes exactly two owned roots. `finish()` deletes both before publication. Register separate unpublished staging before copying, retain its recovery record through atomic publication and test interruption between cleanup and publication.

## Missed or underexplored
- Show `RAVIA_DEV_CACHE=1` in the opt-in example. Specify how lowering the cap to zero affects existing entries.

## Path options
### A — Promote independently (recommended)
- Enable engine reuse once proven. Keep crate snapshots disposable until relocation and preserved-timestamp tests pass.

### B — Promote together
- Simpler rollout, but Cargo relocation can delay managed feedback gains.

## Questions for you
- None. Use saved W4 measurements.

## Developer cache disposition

Adopted A in [W5.2](dx3.plan.md#developer-cache). The plan requires in-process evidence, matching stamps and libraries before MSBuild, and separate proof for each route. The [cleanup transition](rust-cleanup.md#w52-developer-cache) covers staging, crash recovery and a zero limit. Implementation and rollout remain pending.
