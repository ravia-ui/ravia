# DX2 measurement and verification register

[Plan](dx2.plan.md) · [Checklist](milestones/dx2.md) · [Historical measurements](evidence.md) · [Cleanup](rust-cleanup.md)

## 1. Entry record

| Required handoff | Recorded state |
|---|---|
| DX1.3 session closure and owner | Work finished on 29 December 2026 in the runner session. Accepted by the user and committed on main the same day. |
| Reviewed base, final main revision, pending diff and conflicts | CI base `8e20e28d`, then updated to `d2dcaf50`, which changed only documents. No conflicts. The final main revision is `5d02e1f6`, see [the closing record](dx1-3.plan.md#12-closing-record). |
| Runner and coverage changes actually present | `make quick`, `make affected` and the faster `make coverage`, listed in [the closing record](dx1-3.plan.md#12-closing-record). All results of the first two are advisory. |
| CI, coverage, AOT, other checks, failures and follow-up owners | Full CI passed on the second run, after one failure of [F14](milestones/dx1.md#4-work-found-during-planning-and-building). Coverage 90.10%. AOT and docs were not run. F10, F14, F16 and F19 need owners. |
| DX2.0 verification and inventory base | Pending |

### Pre-handoff observations on 29 December 2026

Main was `4249e576`. The DX1.3 worktree was at `5f4fa187` with additional local Make, policy, build grouping and coverage changes. These observations are provisional. No handoff or gate result is inferred.

In the DX1.3 checkout, simulate separate file changes using `RealRepository.plan` in `tools/validation/tests/test_planner.py` followed by `choice.quick`. RadioButton selected Portable for quick feedback and five unfiltered task suites. Projection selected a broad Maps filter and two unfiltered task suites. M0 selected formatting and a strict build for quick feedback. Both the proposed Make package command and direct Cargo test command returned `exit code` from `results.kind`. Repeat at entry. Require actual package evidence before 2.1 passes.

## 2. Research baseline

At the planning snapshot, 46 of 60 production projects transitively referenced Ravia by explicit project edges. The large test project had 44 direct references at the commit and 45 with pending M16 Web work. Graph traversal counts include conditional and analyzer entries. The working selector reported 11 affected projects for a projection edit, 49 for Rust layout and 84 for core styled FrameBuilder. They measure potential impact, not actual compilation. The [earlier integrated CI](evidence.md#dx10-main-review) took 47m12s. Recompute on the actual handoff revision.

These experiments used disposable source subsets of `a2a17475` on a busy Mac, with normal SDK and package caches. No performance guarantee follows from one observation.

| Experiment | Passed | Command wall time |
|---|---:|---:|
| Maps, fresh managed outputs | 15 | 64.07 s |
| Maps, unchanged repeat | 15 | 9.49 s |
| Maps, comment edit in projection | 15 | 15.14 s |
| Maps and fake MapLibre APIs, separate fresh run | 27 | 91.95 s |
| Rust geometry and RTL assertions, compile and run | 2 | 3.47 s |

An earlier low-priority run was interrupted before testing at 126 s. The successful managed probes used two logical processors, one MSBuild node, shared compilation off and global ManagedOnly. No GPU, host, full testing harness, sample applications or Rust source tree was supplied. No native engine or MapLibre binary was staged. The mixed native decode case stayed outside the experiment. No production migration or full CI result is implied.

To reproduce the starting point, take a private copy of the root build metadata, analyzer, compiler, Bridge, Ravia, Maps and App build imports. Use Portable's package references and allow the new friend in the copied owner projects. Include the projection class without the mixed case or GPU using. For the larger run add MapLibre, the three tier fake API classes, and the original collection settings. For native math, compile the existing overlay module, exact LayoutBox declaration, flip/clamp test and isolated RTL assertions from `tests_m7a2.rs` with `rustc --test` inside a disposable directory. This is a research procedure. Production must keep one canonical implementation.

### Parallel execution probe

At `8e20e28d` a disposable source copy used three separate managed projects with the original collection serialization, two logical processors per process, private results directories and no host, GPU, sample or Rust sources. Use the preceding copy procedure with 15 Maps cases, 12 fake MapLibre cases and five runtime cases from FrameArenaAndUtf8Tests and HiDpiSnapAndStyleTests. Build them together once, then run each project with `dotnet test --no-build --no-restore -p:RaviaNativeMode=ManagedOnly --logger trx`. Schedule one or three processes. Compare project and case name multiplicities and TRX start/finish times.

| Test-only seconds | Serial | Concurrent |
|---|---|---|
| Plain, build took 75.36 s | 32.34, 38.66, 12.20 | 8.57, 11.33, 8.52 |
| Default XPlat coverage, separate build took 61.32 s | 139.08 | 70.72 |

The six plain trials ran serial, concurrent, concurrent, serial, serial, concurrent. The coverage pair ran concurrent then serial. All 32 cases passed in each comparison. Intervals overlapped and covered line sets matched by assembly and path for the instrumented pair. The initial coverage attempt failed a file-count assertion because recursive discovery counted the TRX attachment copy. Compare canonical collector outputs only. The dense polyline case took 6–8 s plain and about 40 s with coverage. Competing builds affected the timings. No repository-wide speedup, sample concurrency, or DX1.3 coverage mode is established.

## Wave record

The coordinator maintains one record per [wave](lanes/README.md#wave-schedule). Before launch record the verified main SHA, shared preparation, assigned people or agents, worktree paths, reserved files, hardware slots and frozen expected results. At close record delivered revisions in integration order, review results, exact combined revision, gate and cleanup evidence, blockers and next release. Preserve per-step records separately. W5 also needs the verified preparation SHA before service worktrees are created.

| Wave | Base and reservations | Lane deliveries and D verdict | Combined proof and release |
|---|---|---|---|
| W0 | Base `5d02e1f6` or later main. No reservations yet | — | Released, not started |
| W1 | Pending W0 | — | Not released |
| W2 | Pending W1 | — | Not released |
| W3 | Pending W2 | — | Not released |
| W4 | Pending W3 | — | Not released |
| W5 | Pending W4 and shared preparation | — | Not released |
| W6 | Pending W5 | — | Not released |
| W7 | Pending W6 | — | Not released |

## 3. Per-step record

Append one dated entry for each integrated step. Keep summaries here with durable references. Never depend on a deleted worktree for evidence.

| Step | Base → final revision, source/rules fingerprint | Worktree, owner, review | Scope, commands, results, unresolved work | Cleanup and rollback |
|---|---|---|---|---|
| — | — | — | No DX2 implementation verified | — |

- Record host, RID, SDK, compiler, native mode/features, competing load and model tool provisioning. Use matched before/after inputs, one clean run, one unchanged run and three identical small edits restored between trials. Keep all measurements and the warm median. Record queue, restore, compiler, bindgen, native build, test, coverage, cleanup, total wall time and peak disk independently. Mark unavailable splits.
- Compare forward references, actual compiler invocations, nested build processes and produced artifacts. Test the absence of forbidden dependencies. Record each removed edge and changed critical path.
- Store discovered and executed case identities, theory row mapping, skips, expected and actual fresh reports, per-product line sets and merged coverage. Reconcile renamed files and changed lines. A percentage alone cannot prove equivalence. Retain allocation, memory, idle, rendering, ABI, warnings and first/retry timings individually.
- Record the fresh review and fixes, full CI and all applicable extras under current policy, plus reasons for exclusions. Record every failure. Remove disposable outputs and retain only agreed evidence.

### Scheduler and sample evidence required at 1.5 and 1.6

Record serial and bounded runs against matching fingerprints, with worker counts, nested concurrency, peak memory, blocked time by resource, wall time, job intervals and longest dependency chain. Compare plain and instrumented runs separately. Retain case multiplicities, canonical output identities and covered line sets. Record four simultaneous barrier arrivals, a waiting fifth job, cross-checkout device contention, blocked child, shared writer, timeout, cancellation, edit and cleanup. For each sample retain prerequisites, publish and verification times, measured host exclusivity, retry results, variants and any serial fallback. Repeat for new job classes in Stages 2 and 3.

## 4. Selection verification

**Starting point.** On main at `4249e576`, simulated single-file edits through [RealRepository.plan](../../tools/validation/tests/test_planner.py) selected five unfiltered suites for `RadioButton.cs` (Compiler, Portable, Ravia, Three, Web), two for `WebMercatorProjection.cs` (Ravia, Web) and none for M0's `Program.cs`. These are advisory planner results. No tests were executed in this simulation.

**Independence evidence.** For each [acceptance case](dx2.plan.md#independence-acceptance-cases), store the changed owner and role, required and forbidden test identities, declared impact paths, build-only inputs, actual cold and warm executions, missing and extra cases and any full fallback reason. Keep separate results for focused and affected scope. Require matching cold and warm case sets within each scope. Verify full integration independently.

Before running a case, write its expected quick, affected and full scope. Use the same input fingerprint and environment for both sides. A full command stopping before the intended fault is inconclusive. Record a restored positive control. Re-run comparisons affected by later changes.

| Route | Passing pair | Broken pair | Expected vs actual selection, exclusions, gates and evidence |
|---|---|---|---|
| Maps including stress | Pending | Pending | — |
| Fake provider | Pending | Pending | — |
| M0 app only | Pending | Pending | — |
| Runtime | Pending | Pending | — |
| Controls including RadioButton | Pending | Pending | — |
| SQLite and generator | Pending | Pending | — |
| Shared packet and capability contracts | Pending | Pending | — |
| Private macOS surface vs shared Apple code | Pending | Pending | — |
| Same-file private vs public edits in RadioButton and projection | Pending | Pending | — |
| Overlay placement vs shared pixel snapping | Pending | Pending | — |
| Layout | Pending | Pending | — |
| Text and image services | Pending | Pending | — |
| GPU and software | Pending | Pending | — |
| Native result parser, including empty and wrong-package output | Pending | Pending | — |
| Font registration and independent Text and Images | Pending | Pending | — |
| Renderer services and software exclusion | Pending | Pending | — |
| Three producer and façade lifetime | Pending | Pending | — |
| Android video | Pending | Pending | — |
| Web map | Pending | Pending | — |
| Individual sample, shared fixture and full app selection | Pending | Pending | — |
| Shared/global, mixed, renamed and deleted inputs | Pending | Pending | — |

Add one row per additional reduced route, including retained compiler, tooling, host, template and packaging routes. Verify each distinct route within a grouped row. Record [B1–B8](dx2.plan.md#7-must-fail-matrix) separately with fault, expected failure, observed failure, restoration and evidence. All are pending.

## 5. Activation and recovery

Attach a [complete inventory reconciliation](dx2.plan.md#coverage-of-the-complete-inventory) to V1. For each owner and configuration retain the supported route or reason for full validation, mandatory tests and fixtures, proof of excluded work, evidence path, and outstanding blockers. Record the CI boundary failure injection, the policy diff included in both candidate runs and the baseline conflict rehearsal.

Record the fallback drill, two full candidate runs, applicable extras and precise verification revision. After activation record the prior verified SHA, final integrated SHA, combined change plan, machine and tool identities, all gate outcomes, outstanding work, reviewer and baseline advancement. Never advance on stale evidence, a missing gate or an unreviewed tree. A routing miss or unjustified expansion blocks activation of the affected route. A routing miss restores full checks while the affected comparisons are repaired.
