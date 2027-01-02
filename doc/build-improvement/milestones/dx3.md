# DX3 delivery checklist

[Plan](../dx3.plan.md) · [Parallel assignments](../lanes/dx3.md) · [Proof and gates](../dx3-evidence.md) · [Handoff](../progress.md)

**W0–W4 verified; W5 combined on `main` (20/21 + 5 superseded confirmed; `web.e2e` Run 2 pre-existing flake open; commit awaiting approval).** Record only demonstrated outcomes. Keep deferred product work and pending verification separate. [Performance register](../performance.md)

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

**1 January 2027.** All 22 checks of the full run have passed. Desktop AOT needed a [rerun](../dx3-evidence.md#full-run) that the user accepted. W3 is committed and verified at `2c277e48`. W4 awaits release. [W3 results](../dx3-evidence.md#w3-results).

## W4 · Features

- [x] A migrates Controls, Navigation and RichText, starting with DataGrid and its genuine rendering and Integration consumers.
- [x] B resolves Video F1/F3 then F2/F4/F5, preserving external players. Record residual runtime responsibilities. Verify Audio and Camera.
- [x] C verifies Maps, MapLibre and remaining Android plugins, retaining source isolation and legacy packages.
- [x] Each change includes tests, fixtures, graph and selection. D checks [acceptance cases](../dx3.plan.md#independence-acceptance-cases), case parity and observed costs. Record combined exit.

**2 January 2027.** All 22 checks of the full combined wave run (+ 5 superseded checks) passed and are certified on tree `6cfa6ea9` ([W4 results](../dx3-evidence.md#w4-results); 5,966 managed cases across 35 suites at 90.11% Debug SingleHit, Rust 93.37% / 93.46% / 97.60%, `keep_results.py` `certifiable=True`, `Keep: 22 | Run: 0`). Run 1 on `092d0d1d` caught a pre-existing M10 `ShadowGallery.Start()` counter-reset bug and a `rust.software-optout` timing miss; after fixing `ShadowGallery` with a deterministic regression test and annotating both failures, the 8-check kept-results rerun on `6cfa6ea9` passed cleanly. Separate issues #18–21 were triaged (`18-A`, `19-A`, `20-A`, `21-A` approved by the user for standalone post-W4 slices; zero edits in W4). W4 is committed and verified on `main`; W5 awaits explicit release.

## W5 · One integration for both parts

### W5.1 · Unify the engine

- [x] Before edits, freeze supported targets, existing exports, package consumers and feature-dependent assertions using [saved evidence](../performance.md#native-build-overlap). Record owners and rollback.
- [x] A moves the Three adapter and its tests to the façade. Verify the shared device, queue, encoder and viewport targets, exclusive attachment, release, reset and idle behavior. Keep GPU conversion helpers local.
- [x] Coordinator enables `make test-native-layer CRATE=ravia_three` and registers `test.native.three`. D checks [independent renderer execution](../dx3.plan.md#renderer-checks), scene sorting, zero-match rejection, GPU resource reservations and the replacement façade fixture. Reject dependencies in both directions between renderers. Confirm a private Three edit selects no sibling suite for focused feedback.
- [x] B verifies unset, true and false for desktop fallback, forced selection, direct creation, capability reporting, GPU startup and mobile policy with Source and Prebuilt apps. No native recompilation for the switch.
- [x] C verifies one payload per supported target, clean 2D and Three restores, legacy IDs and selectors, mixed-version diagnostics, C++ linkage, notices, iOS exports and Android alignment. Update CLI, templates and Learn.
- [x] Coordinator replaces obsolete gates and output directories with the [new matrix](../dx3.plan.md#unified-engine). D reconciles conditional cases, coverage, actual library identity, M6b and application consumers. Share the combined inputs with W5.2.

### W5.2 · Incremental builds

- [x] A verifies managed no-op behavior, private edits and generator invalidation. Account for Audio and Camera startup costs separately from Rust.
- [x] B and the coordinator implement [bounded developer reuse](../dx3.plan.md#developer-cache). A repeated focused rendering command after a managed edit performs zero Rust compilation. An unchanged native crate test reuses compatible builds and executes fresh tests.
- [x] D verifies invalidation, wrong and incomplete entries, concurrent writers, interruption between cleanup and publication, eviction, zero limit, purge, clean bypass and worktree isolation. A failing test on a cache hit must fail. Confirm affected and integration checks never consume or populate the developer cache.
- [x] B verifies crate-local changes, Three, software and `RAVIA_BASISU_FULL_INIT` invalidation, packaging/AOT producer reuse, dynamic restaging and static relinking. Reject stale, incomplete and incompatible artifacts.
- [x] C verifies sample-only and shared-input behavior, staging and package isolation. Prove the selected rendering host loads the correct bytes despite a conflicting local copy. D confirms identities, producer counts, actual elapsed gains and retained storage. Document unproven routes. Complete fresh-context review and one approved full W5 integration with all applicable extras.

**2 January 2027.** W5.1 and W5.2 cleared Verifier D (`W5.1 GO`, `W5.2 Round 2 GO`), Antigravity Fresh-Context Review (`clear`), and Opus 5.6 Cross-Model Review (`3 rounds, clear`). On the combined wave run (`cfc16a92` + Run 3 `56436c4e`, Verifier D keep-list **`CONFIRMED`**), **20 / 21** active checks (+ `5` superseded) passed (`ci.full` `5,989` executed / `5,984` distinct managed cases across 35 suites at `90.10%` C# / `93.51%` & `97.60%` Rust, `768/768` `validation.selftest`, `57/57` `ravia-model`, `0/80` fixtures & `0/238` consumers, `residual=0`; 2 permitted timing-only second attempts on `M2b` and `StyledConsumerApp` reported honestly). One pre-existing check (`web.e2e`, Run 2 Suite A post-boot 1-RAF settle race; passed in Run 1 `99d7097c`, zero W5 Web edits) remains explicitly **OPEN** per user scope decision alongside Linux Source NativeAOT link / platform obligations and `F22`/`F23`. Separate issues `#18–21` untouched; commit, verified-ref decision, push, and worktree removal await separate user approvals. [W5 results](../dx3-evidence.md#w5-results).

## W6 · Execution and CI

- [x] Initial parallel Integration coverage runner landed in `28392d39`. [Scope and limitations](../dx3-evidence.md#faster-integration-suite).
- [ ] A reduces demonstrated duplicate work and evaluates the second-group barrier. [W3](../dx3-evidence.md#full-run) verified the earlier copy change.
- [ ] B demonstrates speed, resource safety and exact parity for each promoted group. Keep other combinations serial.
- [ ] C compares pack traversal and isolated Android probes. Preserve both feed histories, M2c and M10, device/simulator and dev/Release obligations. D confirms package parity, coverage, observed timing, safe fallback and combined exit.

## W7 · Acceptance

- [ ] Reconcile architecture, independent edit routes, unified engine identities and B1–B8. Report linked app and package sizes, cold start, memory, frame time, allocation and idle behavior. Verify only missing or invalidated proof. Separate actual gains, estimates and gaps.
- [ ] Review accumulated obligations and record applicable combined verification, D verdict, coordinator decision and named unverified targets.
- [ ] Update user-facing commands, guidance, performance register and handoff. No automatic release, push or verified-ref update.
