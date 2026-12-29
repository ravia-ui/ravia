# DX2 measurement and verification register

[Plan](dx2.plan.md) · [Checklist](milestones/dx2.md) · [Historical measurements](evidence.md) · [Cleanup](rust-cleanup.md)

## 1. Entry record

| Required handoff | Recorded state |
|---|---|
| DX1.3 session closure and owner | Work finished on 29 December 2026 in the runner session. Accepted by the user and committed on main the same day. |
| Reviewed base, final main revision, pending diff and conflicts | CI base `8e20e28d`, then updated to `d2dcaf50`, which changed only documents. No conflicts. The final main revision is `5d02e1f6`, see [the closing record](dx1-3.plan.md#12-closing-record). |
| Runner and coverage changes actually present | `make quick`, `make affected` and the faster `make coverage`, listed in [the closing record](dx1-3.plan.md#12-closing-record). All results of the first two are advisory. |
| CI, coverage, AOT, other checks, failures and follow-up owners | DX1.3 full CI passed on the second run (90.10%), after one [F14](milestones/dx1.md#4-work-found-during-planning-and-building) failure; AOT and docs were not run. Owners assigned at DX2.0: **F10** → Lane C (routing/isolation in Stage 1, 1.3b/1.5), **F14** → Product/Engine lane (intermittent post-resize GPU allocation; reproduced in W0 Run 1 at 6,216 B across 15 frames, passed in Run 2; tracked separately without blocking W0), **F16** → Separate follow-up / Coordinator (timing-only retry rule retained per DX1 decision), **F19** → Lane C + B (decide build/check wiring for `Ravia.Samples.M6b.PtEngineSmoke` and `SurfaceTimeoutVerification` during Stage 1, 1.3b/1.4), **F6** → Coordinator (W7 CI workflow), **F7** → Lane A/B (solution format simulator trigger). |
| DX2.0 verification and inventory base | Verified on clean `main` base `455f443f` (DX1.3 landed at `5d02e1f6`, doc handoff at `455f443f`; unrelated worktrees preserved) and integrated W0 at `debbbcf9`. Reconciled `Makefile`, `AGENTS.md`, `tools/validation/{modules.json,graph.py,planner.py,choice.py,results.py,runner.py,coverage.py,build-tests.proj,tests-first.slnf,tests-second.slnf,textcheck.sh}` (`SingleHit=true` counting mode, two fixed test groups, `make quick`/`make affected` advisory, `results.kind()` still returns `"exit code"` for `cargo test` and future `make test-native-layer` until W2 Step 2.1). `make affected-plan BASE=HEAD` returned `mode=none`, `0` unresolved graph edges across `59` modules, `65` checks, `106` graph nodes (`97` solution projects, `60` production `.csproj` with `46` transitively referencing `Ravia`, `47` direct refs on `Ravia.Tests`). Repeated pre-handoff simulations on `455f443f`: `RadioButton.cs` (`27` affected nodes, `5` unfiltered task suites, quick: `fmt.managed` + `test.portable`), `WebMercatorProjection.cs` (`11` affected nodes, `2` unfiltered task suites `test.ravia` + `test.web`, quick: 12-class Maps filter), `M0/Program.cs` (`1` affected node, `0` task suites, quick: `fmt.managed` + `build.strict`), `native/ravia_native/src/layout.rs` (`49` affected nodes, `4` unfiltered task suites including `test.portable`), `FrameBuilder.cs` (`84` affected nodes, all `7` suites). |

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
| W0 | Base `455f443f` (`main`, clean) → integrated `debbbcf9`. Worktree `.worktrees/lane-dx2-w0` (`dx/2-w0-inventory`, retired after integration). Files touched: `Makefile` (`coverage` target), `tools/validation/{results.py,coverage.py,runner.py,inventory.py,inventory_audit.py}`, `tools/validation/tests/{test_inventory.py,test_coverage.py,test_runner.py}`, `doc/build-improvement/{dx2-evidence.md,progress.md,milestones/dx2.md}`. No product or test moves. | Code & Spec Auditor: **`clear`** (6 initial findings fixed and re-verified). Lane D: **`ready-to-integrate`** (all unblock findings fixed and independently re-verified: `4,257` C# methods + `481` Rust tests statically indexed, `5,663/5,663` live TRX source join, `TypeError` & B2 guards, live gates + W1 reservations). | ✅ Closed and integrated on `main` at `debbbcf9` (user approved). `make baseline-test` `228/228` pass (`64.6s`); `make ci` Run 1 hit F14 (`6,216 B` in `Ravia.Tests`, `5,662/5,663`, diagnostic coverage `90.09%`), Run 2 **PASS** in `31m 04s` (`5,663/5,663` C#, `90.10%` `333,836/370,528` lines, Rust `92.38%`/`91.23%`/`97.60%`, `57` model tests, `0` residual Rust bytes). W1 released. |
| W1 | **Released on integrated W0 base.** Worktrees: `.worktrees/lane-dx2-w1-a` (`dx/2-w1-a`), `.worktrees/lane-dx2-w1-b` (`dx/2-w1-b`), `.worktrees/lane-dx2-w1-c` (`dx/2-w1-c`). Integration order: **B → A → C** with **D** verifying independently. Shared-file reservations (single writer per file): **Coordinator** (`Makefile` both `test-lane` branches + 2.0 native target wiring, `RaviaUi.slnx`, `doc/build-improvement/{dx2-evidence.md,progress.md,milestones/dx2.md}`); **Lane B** (`tools/validation/{modules.json,graph.py,planner.py,choice.py,runner.py,tests-first.slnf,tests-second.slnf}`, `tools/validation/tests/test_*.py`, plus separable registration patches for A and C including adding `Ravia.Maps.Tests` + `Ravia.MapLibre.Tests` to `tests-first.slnf`); **Lane A** (`tools/Ravia.NativeInputs.targets`, stamp helper, `src/Ravia.App/msbuild/Ravia.Native.SourceBuild.proj`, `src/Ravia.Three/Ravia.Three.csproj`, `src/Ravia.Host.iOS/Ravia.Host.iOS.csproj`, `src/Ravia.Host.Android/Ravia.Host.Android.csproj`); **Lane C** (`tests/Ravia.Maps.Tests/**`, `tests/Ravia.MapLibre.Tests/**`, `tests/Ravia.Tests/{M5c1MapsProjectionGpxTests.cs,M5c3aMapLibreTier1NativeTests.cs,M5c3bMapLibreTier2NativeTests.cs,M5c3cMapLibreTier3NativeTests.cs}`, `src/Ravia.Maps/Ravia.Maps.csproj` & `src/Ravia.MapLibre/Ravia.MapLibre.csproj` `InternalsVisibleTo`). Hardware/host slot: serialize heavy gates and performance measurements across worktrees (max 3 active implementation worktrees). Frozen W1 Step 1.1 baseline: **27 moved cases** (`15` Maps in `M5c1MapsProjectionGpxTests`: `10` facts + `5` theory rows; `12` fake MapLibre in `M5c3a`=5, `M5c3b`=3, `M5c3c`=4; live loader audit CLEAN) + **1 retained mixed case** in `Ravia.Tests` (`DiskAndMemoryTileCaches_HttpRetinaTemplates_MagicGuard_AndProceduralNativeDecode`). | In progress (A, B, C launched; D verifying independently) | Released, in progress |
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
| DX2.0 + 1.0 (W0) | Base `455f443f` → integrated `debbbcf9` on `main`. Host: macOS `27.2.1` (Apple M1 Max, 10 cores, 64 GB RAM), .NET `11.0.100`, `rustc 1.95.0`, `cargo-llvm-cov 0.9.0`, Node `v24.8.0`, Python `3.13.7`, `ravia-model` provisioned. | `.worktrees/lane-dx2-w0`, Coordinator + A/B/C inputs; Code & Spec Auditor **`clear`**; Lane D **`ready-to-integrate`**. | Added `tools/validation/{inventory.py,inventory_audit.py,tests/test_inventory.py}`, hardened `results.py`, `coverage.py`, `runner.py`, and `Makefile` `coverage:` (`--since`, `--configuration Debug`, `--run-id`, `--lines-report artifacts/coverage-lines.json`). **Inventory:** `59` modules across `16` canonical areas (`0` unclassified, `0` unresolved), `106` graph nodes, longest build DAG chain `9` hops (`Ravia.Tests → M14 → Diagnostics → Testing → Host → Gpu → Ravia → Bridge → Analyzers`), `25` sample projects (`15` desktop AOT), `5` standalone fixture roots, `10` xUnit collection locks (`80` files on `GlobalRegistryAndZeroGc`, `38` on `WebZeroGc`), `26` test files spawning child processes, `13` cross-crate Rust asset reads, `21` tracked existing forbidden edges (`FE-01`..`FE-10`, `0` new), `4,257` C# test methods (`334` theories, `1,378` static inline rows) + `481` Rust tests indexed statically; live Run 2 TRX captured `5,663` C# case executions (`5,659` unique `(project, case_identity)` keys, `4` real truncated-name duplicates preserved as multiset, `5,663/5,663` = `100.00%` source-joined) across all `7` suites (`Compiler` 547, `MacOS` 25, `LanguageServer` 148, `Portable` 65, `Ravia.Tests` 2,098, `Three` 2,547, `Web` 233). **B2 proofs:** unit tests + live disposable copy of real Run 1 reports rejected missing suite coverage, duplicate coverage, duplicate TRX, attachment mirrors (both `TestResults/` and private `--results-directory`), stale reports, zero-hit/empty reports, unregistered `<IsTestProject>true</IsTestProject>` suites, asymmetric/empty CLI reconcile inputs, and equal-total-count theory-row swap (`WebMercator_RoundTripAccuracy_AcrossZoom0To20`). **Gates:** `make baseline-test` `228/228` pass (`64.6s`); `make ci` Run 1 failed on intermittent **F14** (`PostResizeGpu allocated 6216 B across 15 frames`, `5,662/5,663` C#, `90.09%` diagnostic merge, `33m 16s`); `make ci` Run 2 **PASSED** in `31m 04s` (`fmt.managed 220.4s`, `lint.managed 265.8s`, `lint.rust+nosw+three+m6b 80.9s`, `model.test 10.8s` [57 pass], `coverage.rust 60.8s` [92.38%], `coverage.three 59.2s` [91.23%], `coverage.m6b 9.6s` [97.60%], `coverage.restore+build 20.5s`, `coverage.managed` groups `191.7s` + `925.8s`, `coverage.merge 8.3s` [`90.10%`, `333,836/370,528` lines across `54` assemblies: `Ravia` 52,485, `Ravia.Maps` 2,611, `Ravia.MapLibre` 11,970, `Ravia.Controls` 26,455, `Ravia.Gpu` 3,269, `Ravia.Host` 11,494, `Ravia.Web` 10,753, `Ravia.Three` 22,276]). `inventory.py check-reports` on Run 2 returned `ok: True`, `0` problems. Slowest live cases: `OverlayZeroGcTests.FullLoadOrbitAllocatesNothingAndThenIdles` (`199.8s`, F10), `ZeroPlatformsStarterTemplate_BuildsDesktopNativeAotSmokeCheck` (`120.6s`), `MF1_Through_MF8_HermeticExternalFixturesManifest` (`119.0s`). Current validation policy unchanged. Not run: `aot-check`, `aot-check-mobile`, `docs`, Web E2E (no product, host, or Learn files changed). | Run 1 `0f4191b0`: `peak=8.41GB`, `rust=8.17GB`, `cleanup=4.89s`, `residual=0`. Run 2 `8979c250`: `peak=8.19GB`, `rust=8.17GB`, `cleanup=4.54s`, `residual=0`. Rollback: `455f443f` (`git checkout` / remove `.worktrees/lane-dx2-w0`). |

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
