# DX3 delivery checklist

[Plan](../dx3.plan.md) · [Parallel assignments](../lanes/dx3.md) · [Proof and gates](../dx3-evidence.md) · [Handoff](../progress.md)

**W0 is complete at `371da5fa`. W1 is complete at `7b8f3758` (`refs/ravia/verified-integration`). W2 is verified on `main`, together with the speedups of `43b8e422` ([results](../dx3-evidence.md#w2-results)). W3 is not released.** Only the coordinator checks items after recording evidence on the combined revision. Each exit also requires the [integration contract](../lanes/dx3.md#integration-contract). Keep incomplete items open with owner, reason and safe fallback.

## W0 · Establish the baseline

- [x] Record clean main, task base, verified ref, intervening changes, machine, artifact paths, devices and per-file owners. Trace four Video seek sites and identify both previous feeds.
- [x] Reconcile all areas, graph edges, tests, theory rows, linked inputs, output writers, coverage and timings. Freeze the migration ledger and D's independent expectations.
- [x] Replace category exemptions with exact edges. Reject extra, swapped and stale entries. Record negative controls B1 and B2.
- [x] Verify combined W0, archive evidence and release W1.

**31 December 2026.** Items 1–3 are verified on `2125506f` ([gates](../dx3-evidence.md#gates-on-main)). Item 4: `package.pack-optional` and `package.verify-three` failed there because of packaging defects that are older than DX3. Both pass since `f29fe881`, and [all required checks have passed](../dx3-evidence.md#reruns-after-the-fixes) on one of the three commits up to `371da5fa`. The verified ref moved to `371da5fa` with a [one-time exception](../dx3-evidence.md#reruns-after-the-fixes). The user released W1 on the same day. Its first integration needs a full run without kept results. Route timings were taken under load and need a repeat on a quiet host before any comparison.

## W1 · Remove sample dependencies and isolate Android source adapters

- [x] Before the lanes start: the coordinator narrows the planner triggers for `Ravia.IosExports.targets` and additive `modules.json` edits, and lets C# edits under `tests/` select the self-tests that read them. D confirms the must-select and must-stay-full cases.
- [x] A separates M10 scenarios and genuine Three × Video cases. General Three has no M10, Controls or playback dependency.
- [x] A moves shared assets and proves hashes, registration, licensing and invalidation. FE-06 and FE-07 reach zero.
- [x] B isolates M2a2, M14, M15, M16 and M16.Web behavior and removes all sample project references from the general suite.
- [x] C proves Core alone, each of five adapters alone with Core, playback present, optional packs and compatibility consumers. No unpublished package dependency.
- [x] Reconcile cases, product lines, output identities and B3/B5 closure checks. Verify combined W1 and release W2.

**1 January 2027.** Item 1 is committed at `83728a24`. Items 2–6 passed the full unkept 28-check wave run on tree `ad584d68` ([W1 results](../dx3-evidence.md#w1-results); D Pass 3 verdict **`ready-to-commit`** in `artifacts/dx3/w1/lane-d/post-wave-verify.md`), committed and pushed on `main` as `7b8f3758` (tree `555e253e`; `keep_results.py compare-commit` verified `certifiable=true`, `kept=28`, `rerun=0`), W1 lane worktrees `.worktrees/lane-dx3-w1-{a,b,c}` and branches `dx/3-w1-{a,b,c}` were removed, and `refs/ravia/verified-integration` advanced atomically from `371da5fa` to `7b8f3758`. Pre-W2 Tier 1 + Tier 2 validation speedups (including both W1 hygiene follow-ups) then landed on `main` as `43b8e422` ([details](../dx3-evidence.md#pre-w2-validation-speedups-43b8e422); targeted live checks passed, full verification deferred to W2). The user released W2 on 1 January 2027.

## W2 · Separate remaining behavior

- [x] A partitions integration workloads by child process, fixture and writer. Prove builds and global state remain contained.
- [x] B moves control, accessibility, Video, device, renderer and tooling cases with their registrations. Remove FE-01 without shifting the broad dependency to another assembly.
- [x] C verifies compatible playback moves. D confirms any compatibility deferral with evidence and records residual runtime coverage. Validate old callers, lifecycle, zero allocation and idle behavior under B6.
- [ ] Reconcile all old and new cases, flavors, filters and coverage. Verify combined W2, re-estimate and release W3.

**1 January 2027.** Items 1 to 3 are verified ([W2 results](../dx3-evidence.md#w2-results)). Item 4: cases, coverage and the combined verification are done. The new estimate and the release of W3 are open. The user approved one first step for it: run the Integration groups at the same time in separate copies of the repository, and time it.

## W3 · Prove affected routes

- [ ] A proves geometry and native consumer scope, including wider shared inputs and full integration obligations.
- [ ] B proves control routing, retained DX2 routes and explicit runtime closeout status. C proves sample, feature and adapter cases.
- [ ] D compares every [acceptance case](../dx3.plan.md#independence-acceptance-cases) to actual execution on clean and warm inputs. Include missed, extra, broken, restored and mixed controls B3/B4/B8.
- [ ] Verify combined W3 and release W4.

## W4 · Promote measured parallel groups

- [ ] A passes write, resource, cancellation and orphan controls B7. B proves serial override and conservative fallback.
- [ ] C and D measure matched workloads and compare all executed identities, coverage, timings, RSS, overlap and cleanup.
- [ ] Record each group's decision and limits. Promote only qualifying groups, rerun with actual defaults and verify unchanged serial publishing.
- [ ] Verify combined W4 and release W5. Record an unmet speedup goal if no group qualifies.

## W5 · Final verification

- [ ] Reconcile W0 to final graph, cases, coverage lines, costs, exceptions, platform scopes and approved differences. Exercise B1–B8 and rollback on a disposable copy.
- [ ] Resolve fresh-context review findings. Coordinator completes full gates and applicable extras on the exact integrated files, before the commit. Preserve every first result and open scope.
- [ ] Record D verdict, coordinator decision, approved baseline action, evidence, cleanup and remaining work. Close only verified outcomes.
