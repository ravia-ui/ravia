# DX3 delivery checklist

[Plan](../dx3.plan.md) · [Parallel assignments](../lanes/dx3.md) · [Proof and gates](../dx3-evidence.md) · [Handoff](../progress.md)

**W0–W3 verified.** Record only demonstrated outcomes. Keep deferred product work and pending verification separate. [Performance register](../performance.md)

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
- [x] Reconcile cases, coverage and combined verification at `e8b5ae3f`. [W2 results](../dx3-evidence.md#w2-results). W4 carries the playback deferral.

## W3 · Foundation

- [x] Coordinator records scope, writers and stable contracts. Detect a zero-match test filter without hiding actual failures.
- [x] A proves packet and metrics ownership, managed/native parity and the rendering-project decision.
- [x] B isolates runtime responsibilities and paired tests. No interim feature suite migrations.
- [x] C verifies thin hosts, portable platform capabilities and target-specific adapters.
- [x] D verifies closure and actual execution. Record approved combined results and remaining obligations.

**1 January 2027.** All 22 checks of the full run have passed. Desktop AOT needed a [rerun](../dx3-evidence.md#full-run) that the user accepted. D: ready to commit. W4 is not released. [W3 results](../dx3-evidence.md#w3-results).

## W4 · Features

- [ ] A migrates Controls, Navigation and RichText, starting with DataGrid and its genuine rendering and Integration consumers.
- [ ] B resolves Video F1/F3 then F2/F4/F5, preserving external players. Record residual runtime responsibilities. Verify Audio and Camera.
- [ ] C verifies Maps, MapLibre and remaining Android plugins, retaining source isolation and legacy packages.
- [ ] Each change includes tests, fixtures, graph and selection. D checks [acceptance cases](../dx3.plan.md#independence-acceptance-cases), case parity and observed costs. Record combined exit.

## W5 · Incremental builds

- [ ] A verifies managed no-op behavior, private edits and generator invalidation.
- [ ] B verifies package-local changes and compatible engine restaging with stale and wrong-flavor rejection.
- [ ] C verifies sample-only and shared-input behavior. D confirms identities, build counts and combined exit.

## W6 · Execution and CI

- [x] Initial parallel Integration coverage runner landed in `28392d39`. [Scope and limitations](../dx3-evidence.md#faster-integration-suite).
- [ ] A settles the final copy change in the next applicable run, reduces demonstrated duplicated work and evaluates the second-group barrier.
- [ ] B demonstrates speed, resource safety and exact parity for each promoted group. Keep other combinations serial.
- [ ] C verifies package and AOT deduplication. D confirms coverage, observed timing, safe fallback and combined exit.

## W7 · Acceptance

- [ ] Reconcile architecture, delivery evidence and B1–B8. Verify only missing or invalidated proof. Report actual gains, estimates and gaps separately.
- [ ] Review accumulated obligations and record applicable combined verification, D verdict, coordinator decision and named unverified targets.
- [ ] Update user-facing commands, guidance, performance register and handoff. No automatic release, push or verified-ref update.
