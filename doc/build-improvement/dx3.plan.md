# DX3 · Independent feature development and faster validation

**Implementation plan · 31 December 2026 · Planning only.** [Wave schedule](lanes/dx3.md) · [Exit checklist](milestones/dx3.md) · [Evidence](dx3-evidence.md) · [Critique](dx3.review.md) · [Handoff](progress.md)

## 1. Outcome and constraints

Keep the [canonical seven layers](../02-architecture-and-rendering.md#canonical-ravia-architecture) and the [DX2 project and crate design](dx2-architecture.md). Finish separating test dependencies, sample composition and playback policy. An edit should be cheap because the selected behavior has a small, proven dependency graph. A test filter alone cannot shrink the graph required to compile its assembly.

**Start from [W7 activation](dx2-evidence.md#w7-activation-on-main).** DX2 completed at `789a11a5`, followed by documentation at `8de8c328`. Check the live base before work. The [entry audit](dx3-evidence.md) records the remaining coupling. DX3 changes neither the definition of a verified integration nor the [current validation policy](../../AGENTS.md). Stages group technical work. [W0–W5](lanes/dx3.md) determine when it may start.

### Target ownership

```text
An arrow points to a compile or fixture dependency.

M16 tests ───────────────► M16 app ──────────────► Controls ───► Ravia
M10 scenario tests ──────► M10.Shared ───────────► Three, Video, Controls
Three unit tests ────────► Three + required rendering services
Video policy tests ──────► Video ──────────────────────────────► Ravia
Camera source probe ─────► Camera.Android ───────► Android.Core + Camera
Compatibility consumer ──► Host.Android ─────────► Core + Video + Video.Android

Rust and managed fixture readers ──► shared data with no project dependencies
```

A private control change can reach a scenario using the control. It must not reach every test of a different component just because that scenario combines them. An unchanged prerequisite may need building. Its unit suite needs an independent impact reason. Any unproven path retains broader validation.

### Example usage

From the repository root, save the task base **before** editing. Run each target separately in the same checkout.

```sh
task_base=$(git rev-parse HEAD)
# Change the private corner radius in src/Ravia.Controls/DataGrid/DataGrid.Render.cs.
make quick BASE="$task_base"
make affected-plan BASE="$task_base"
make affected BASE="$task_base"
# A separate local experiment with the existing placement crate.
make test-native-layer CRATE=ravia_geometry
```

Today the DataGrid task selects seven suites and five explicit builds. After W3, expect focused DataGrid state/render checks, relevant visual and sample consumers and any required builds. Expect no general Three suite, unrelated template publishes or lower-layer unit suites. A changed shared metric, packet or unknown dependency must still widen validation. Run a faulty edit in a disposable copy to prove the selected case actually fails.

### Decisions and scope

**Locked decisions.** Preserve existing Video callers and use existing hooks for compatible moves. Enable bounded affected checks only for groups that prove speed, safety and exact parity. The thresholds in the [measurement protocol](dx3-evidence.md#measurement-protocol) are working budgets to freeze before W0 trials.

| Decision | Choice | Status | Reason |
|---|---|---|---|
| Architecture and distribution | Keep one native library, existing internal crates, public compatibility and Android feed dependencies | Accepted | DX2 contract |
| Validation | Focused edit, affected task, serial full integration. Preserve private runtime Option A | Accepted | Active W7 policy |
| Test ownership | Split by required dependencies and process isolation. Extend a matching suite first | Provisional | Project count alone measures little |
| Video | Preserve public runtime types and move compatible private playback policy behind existing hooks | Accepted | Existing host and external callers construct runtime types directly |
| Scheduling | Require speedup, resource safety and exact parity per group before adopting a bounded task default. Preserve a serial override | Accepted | Unproven writers and contested machines remain serial |
| Cost | 24–40 engineering days across stages, including verification, excluding platform queues and unrelated repairs | Provisional | Re-estimate with W0 inventories and again after W2 |

**Out of scope.** No new graphics backend, Phase-2 Web work, public package split, compiler vocabulary change, generalized plugin framework, relaxation of coverage or integration, mandatory parallel publishing, or resumption of DX1.4–1.7. Existing Web and mobile consumers remain in verification. No permission to implement or perform Git operations is implied.

## 2. DX3.0 · Freeze the baseline and prevent new coupling

**W0 · 1–2 days.** Before restructuring, reproduce the [audit](dx3-evidence.md) on the recorded start SHA.

1. Enumerate projects, all target frameworks and conditional references, Cargo features, source links, friends, generated inputs, project and file readers, fixture writers, subprocesses, test cases and theories. Reconcile the evaluated graph with `tools/validation/modules.json`, both solution filters, actual test builds and the standalone consumers. Include all 16 DX2 areas. List opaque inputs and retain full checks for them.
2. D freezes a case and cost ledger per owning behavior, including prerequisite builds, native mode, test process, global state, device, timing, peak RSS and exclusive paths. Record class and method, theory arguments, assembly and multiplicity. Map every case that may move, including cross-project helpers and collections. Capture product line sets per assembly and Rust configuration. Review all additions and deletions separately.
3. Replace category-only exemptions in `inventory_audit.py` and `boundaries.py` with a checked-in, reviewed exact inventory. FE-01 must enumerate the **actual normalized references** with edge kind and owner, including tooling. FE-06/07 track normalized reader, target and input kind. Retain origin and configuration for diagnostics. Reject substitutions even at equal counts, extra references, missing or ambiguous targets, duplicate exemptions and stale entries. Make inventory and boundary reports use the same comparison. Exercise real temporary source files as well as injected graph records.
4. Freeze W0 entries before any moves. Every removal shrinks the list in the same change. A new suite must declare allowed direct and transitive dependencies, data and build triggers. Cover every suite with a budget and forbidden closures so a second giant assembly cannot inherit FE-01. Map fixture paths through both source-relative and crate-relative resolution and explicitly declare dynamic directory reads.
5. Freeze the [route matrix](#7-dx33--select-affected-behavior) and baseline timings before observing candidate results. Add failing controls for an extra Three fixture include and a same-count replacement reference. Preserve DX2 fixtures and keep `make check-boundaries` in CI.

**Exit.** D reproduces the original exceptions, rejects both mutations, verifies no additions are silently grandfathered, and approves a case-by-case migration map. W0 moves no tests. C also supplies the playback feasibility trace and identifies both Android feed baselines in §6.

## 3. Shared migration protocol

Applies to DX3.1, 3.2 and 3.5. Each independently reversible move includes its complete wiring.

1. Group cases by real prerequisites. Separate pure state, renderer, host, adapter, sample and nested-build work. Split mixed test classes at method boundaries, including partial classes. Preserve theory data, fixtures, baselines, assembly metadata, static registries, cleanup, timeouts and allocation isolation. Avoid shared test assemblies that pull all projects back in.
2. Prefer an existing matching project. For a new portable suite copy the [Controls test settings](../../tests/Ravia.Controls.Tests/Ravia.Controls.Tests.csproj), including ManagedOnly and native exclusions. For a rendering suite use the required engine mode and verify actual loaded path, hash and flavor. Preserve Three mode and model generation only where needed. Place shared pure helpers in narrowly linked files with declared owners. No production reference to tests, no test-to-test project references.
3. Move and remove original sources atomically. Carry only necessary packages, generators, linked assets, resource names and friend entries. Recheck `.ravia` generation, namespace-sensitive filters, output paths and source scanners. Rebuild with the old output removed in disposable checkouts. Prove an isolated suite runs when forbidden samples or engines are absent.
4. Register the project in `RaviaUi.slnx`, exactly one coverage filter, manifest modules, checks, fixtures, private consumer groups, quick picks and scheduling capabilities. Update both path forms of Make’s `MANAGED_ONLY_TEST_PROJECTS`, source-linked coverage exclusions and path-sensitive `hidden_work.py` records. Verify discovery by `build-tests.proj`, `make test-lane`, report parsing, coverage merge and any hardcoded suite lists or counts. Update tests for the new expected names and exact membership. Never replace cardinality checks with loose lower bounds.
5. Run before/after discovery and execution. Reconcile old and new identities via `inventory.py reconcile` and an explicit rename map. Require exact old case multiplicities, outcomes, no unapproved skips and no unexplained lost product lines. Record genuinely new tests separately. Verify a missing row, duplicate report, stale run ID and wrong flavor each fail. Rerun affected DX2 independence cases against the new owners.
6. For test-only moves require exact unchanged product line sets. For production moves the current `inventory.reconcile_coverage_sets` only remaps paths within an assembly. Extend it to consume a reviewed mapping of old to new (assembly, path, executable line) identities, preserving multiplicity where code splits. Separate retired behavior, moved code and additions. Compare untouched lines exactly. Require mapped coverage plus behavior tests for every affected branch. Deliberately omit a previously covered branch to prove B2 catches the loss. No blanket file or assembly exclusions.

## 4. DX3.1 · Decompose the general test assembly

**W1–W2 · 5–8 days.** Remove the five sample references under DX3.2 first. Work from the W0 dependency ledger for the remaining [Ravia.Tests](../../tests/Ravia.Tests/Ravia.Tests.csproj) cases.

| Partition | Starting files or behavior | Destination and forbidden dependencies |
|---|---|---|
| Control state and runtime | `DataGridTests.cs`, `LaneCW3bDataGridV2*Tests.cs`, TreeView, focus, portable accessibility | Existing Controls or Runtime suites for pure methods. Keep actual layout, renderer and host cases separate |
| Video | `VideoZeroGcTests.cs`, `VideoSubmissionErrorTests.cs`, `FragmentsAndVideoControlTests.cs`, Android linked rule cases | `Ravia.Video.Tests` for fakes and portable policy. Keep GPU behavior in a renderer consumer and registration in an adapter fixture |
| Device features | `LaneDW3a{Audio,CameraCapture,WebView}Tests.cs`, `LaneDW3b{Billing,Push}Tests.cs` and partial boundary tests | Per-feature `Ravia.<Feature>.Tests` for portable behavior. No sibling SDK, app or native engine. Dedicated adapter cases for platform work |
| Rendering and tools | ABI, software parity, scene/headless, CLI, generator and diagnostic checks | Extend matching suites or create `Ravia.Rendering.Tests` for shared renderer cases. Keep Engine.Tests a narrow loader probe. Builds belong to DX3.5 |
| Remaining cross-feature behaviors | Inspect A2UI, RichText, styles, diagnostics, bridge and Web consumers by actual referenced symbols | Reuse the narrowest owner. Split explicit adapter suites where required. Keep a documented, bounded residual cross-feature suite |

**Exit.** Remove dependencies as the last consumer moves. `Ravia.Tests` has no sample project reference and at most 20 direct graph references under the original FE-01 counting rule, or is removed after its last case migrates. Eliminate FE-01. No threshold change, umbrella helper or transitive replacement. If the budget is missed, keep W2 open and partition the remaining groups. Record actual project count and startup overhead.

## 5. DX3.2 · Separate samples and fixtures

**W1 · 3–5 days.** Split the following independent work between A and B.

- **M10 and Three.** Inspect [Three tests](../../tests/Ravia.Three.Tests/Ravia.Three.Tests.csproj), including `Samples/`, `PickingSampleTests`, gallery, loader, dynamic textures and headless cases outside that directory. Move M10-dependent scenarios into `Ravia.Samples.M10.Tests`. Separate real Three × Video behavior into `Ravia.Three.Video.Tests` when needed. Remove M10.Shared, sample assets and Video references from general Three tests. Preserve device, Three-flavor, resource, GPU and zero-GC checks. Verify the evaluated closure excludes the sample and Controls.
- **Other apps.** Trace M2a2, M14, M15, M16 and M16.Web references, the M3b clip and all indirect reads. Move app-specific cases into `Ravia.Samples.<App>.Tests` with one app dependency each. Move reusable view data to an existing narrow owner where appropriate. Keep actual startup, live browser, subprocess and publish cases with their integration owners. Register an app-only build and a focused startup check for M16. Prove a broken startup or argument path is detected.
- **Shared assets.** Put jointly consumed test data under `assets/fixtures/` by domain with provenance, licenses and hashes. Migrate the M4b font and Three loader assets read by `tests_m5a2.rs`, `ffi_three/assets/`, `ravia_three/src/loaders/tests_scene.rs` and `ravia_three/src/tests_scene.rs`. Preserve original application asset names and paths in built artifacts via explicit links or staging. Check source-based tool expectations before deleting old files. Track directory members as well as literals. Verify every reader sees identical bytes and a change, rename or deletion invalidates the correct consumers. Register neutral inputs explicitly so moving files cannot evade the audit.

**Exit.** Zero FE-06/07, no sample or managed test directory required by native unit fixture readers, no unrelated app activation, exact artifact and case parity. Update the inventory tests that currently require legacy IDs to remain present.

## 6. DX3.4 · Android adapters and Video ownership

**W1 Android, W2 playback · 5–8 days total.** Keep the two changes independently reversible.

### Android source graph

1. Audit Audio, Billing, Camera, PushNotifications and WebView Android adapters for calls to [Core hooks](../../src/Ravia.Host.Android.Core/IAndroidHostHooks.cs), forwarded types and compatibility extensions. Switch source references to `Ravia.Host.Android.Core`. Move only indispensable generic hooks into Core, delegating old compatibility methods. No duplicate extension methods, registrations, bindings, AARs or engine libraries.
2. Keep the compatibility host and existing package dependency on Video. Preserve optional adapter package dependencies on the published host through explicit packing metadata or a pack-only reference, verified for both direct packing and `tools/pack-nuget.sh`. Never emit an unrestorable Core package dependency. Check public symbols, namespaces, resolved dependencies, build properties, target framework, native flavor propagation and precompiled consumers against approved previous feeds. Keep two separately hashed, version-matched fixtures with independent restore caches. Use the original pre-Android-split host feed for the existing compatibility probe and a pre-DX3 optional-plugin feed for the five adapter comparisons. Record source SHAs and retain both across cleanup.
3. Extend [AndroidHostConsumers](../../tests/AndroidHostConsumers/README.md) with five individually restored Core + one adapter probes. Verify evaluated references, assets, compile inputs, registration, signed APK/AAB contents and one engine. Exclude host compatibility, Video and Video.Android projects and assets from each lean variant. Repeat Core alone, explicit playback and legacy source/feed cases. Test device lifecycle and permissions on applicable hardware. Record unavailable service credentials or device proof as outstanding.

### Playback policy

1. In W0 freeze public constructors, members, serialized shapes and callbacks across `IVideoController`, `VideoProps`, `VideoManager`, `VideoSlotTable`, `IVideoPlayerFactory`, `IVideoPlayer`, `IVideoSurfaceBackend`, `IVideoInvalidationHost`, `ComponentHost` and `IRaviaScene`. Include hosts which instantiate the manager with a null backend, null factory, or third-party factory. Trace each pending seek in `VideoSlotTable.AcquireForRender`, `TickAll` and both `VideoManager` submission paths. Compare synchronous wakeup suppression, DRM branching and dirty flags. Record what each hook can observe. The factory only receives source and DRM mode at creation.
2. Trace mount → props → player creation → seek → frame submission → teardown. Keep stable slot identity, node/event binding, borrowed surface handles, invalidation and retirement in the runtime. Isolate portable playback decisions such as seek handling and state transitions inside `src/Ravia.Video/` through the registered player/factory path wherever observable behavior is preserved. Keep decoder-specific behavior in adapters. Do not duplicate decisions in a fallback or introduce a reverse reference from Ravia. If a candidate needs a new public contract, keep it in place, record the specific blocker and request a separate design decision before counting it as extracted.
3. For each compatible move demonstrate before/after behavioral parity and prove that a private change reaches only the feature and its actual consumers. Pair fake players with synthetic YUV, hardware, DRM underlay transitions, source replacement, delayed factory, background/resume, seek reentrancy, error, detach, destruction and idle tests. Retain full CI closeout for edits under `src/Ravia/**`. Keep the old manager route broad for residual runtime behavior.

**Exit.** Five independent lean adapter graphs, compatibility package proofs, no reverse core imports, zero steady-state allocations and unchanged player semantics. A compatible move requires execution evidence. Where no existing hook preserves third-party behavior, D must verify the incompatibility and record the affected behavior as deferred, with runtime ownership, full closeout and a separate follow-up. This documented deferral permits unrelated waves to proceed. It cannot count as completed extraction or excuse a missing compatibility check.

## 7. DX3.3 · Select affected behavior

**W3 · 4–6 days.** Consume the final W2 project graph. Reconcile all owner and consumer names after each move. Keep broad checks until a reduced route passes the following proof.

**Two triggers first, before the W1 lanes start.** Both forced a full plan for a small packaging fix in W0. Every other full trigger stays.

- **`tools/Ravia.IosExports.targets`.** The planner treats it as imported by every project, because it ignores import conditions. List its importers in the manifest: the two iOS native packages and all iOS executables. `make check-boundaries` fails if an import or its condition changes, or if an iOS executable is missing. No general evaluation of conditions.
- **Edits of `modules.json`.** Only new entries in `checks`, `integration` or `consumers` count as additive, and only in a module that already has a check or integration check and has no `private_inputs`. They select the added checks, the checks of an added consumer, `make baseline-test` and `make check-boundaries`. Every other difference from the manifest of the base commit keeps the full plan.

The must-select case is the W0 fix `f29fe881`. In a simulation its plan drops from `make ci` and 24 extras to 12 task checks and 11 extras, among them both package checks that failed and both iOS builds. `make check-boundaries` becomes a check in the manifest, which adds one task check. D freezes the names of the required checks, not only their number. Add must-stay-full cases for changed inputs, removals and unlisted keys. A missed consumer restores the full trigger.

1. Extend `surface.py`, `modules.json`, `planner.py` and `choice.py` at existing seams. Distinguish shared inputs, public signatures, source-linked and generated files, private implementation and application composition. Review partial types, cross-file helpers, internals visible to friends, resource paths, conditional compilation and platform-specific consumers. A signature comparison alone cannot establish independence.
2. Start with DataGrid and TreeView, then the five device features, portable Video, M10/M16 and other app hosts. Give each proven behavior a focused check and explicit consumer groups. Narrow control ownership within the current Controls/Navigation/RichText/Fx/Lottie grouping. Preserve genuine cross-feature use. Remove obsolete sample triggers only after the actual paths disappear.
3. For geometry placement and other measured private native paths, compare package-local tests and lint plus filtered consumers with the existing workspace route. Defer workspace coverage to integration **only** on proven private paths with complete consumers, feature variants and explicit outstanding obligations. Keep full configuration thresholds. Handle shared snap, public frame and build inputs broadly. Respect unsupported platform fallbacks.
4. Distinguish feedback, completed task, full CI required and unresolved integration obligations in both runner output and the machine-readable report. Enforce Option A explicitly for any runtime edit, including mixed changes. A successful focused run cannot imply task completion. Preserve stale-input rejection, full escalation, combined-change planning and baseline handling. A missing, unusable or untrusted base cannot certify a reduced route.
5. For each new or changed route D freezes expected checks, case sets, build closure and forbidden work before selection. Compare clean and warm runs with equivalent broad reference checks using passing, deliberately broken and restored code. The broken change must compile and exercise a real assertion. Include a consumer-only fault. Compare actual processes and loaded artifacts with the plan. Detect zero matches, excessive filters and hidden builds. Retain the old route on any mismatch.

### Independence acceptance cases

| Change | Focused edit | Required at task scope | Forbidden on the proven private route |
|---|---|---|---|
| DataGrid corner radius or TreeView private rendering | Affected control render check | Owner plus real visual, accessibility and app consumers | General Three, compiler, lower unit suites, template builds |
| RadioButton helper | Existing state tests | Reassigned consumer cases including actual showcase use | Maps, unrelated controls or native unit suites |
| M16 startup local rename | M16 build or focused startup | M16 startup and actual consumers of the entry point | General Ravia.Tests, sibling samples, framework unit suites |
| M10-only scene | Scene checks | M10 scenario and applicable flavor checks | General Three suite or unrelated apps |
| Portable Video policy | Video fake-player cases | Actual adapter, frame and playback consumers | Unrelated apps, all-engine coverage by default |
| Each Android adapter private helper | Its linked or platform cases | Matching Core consumer and adapter probe | Video and compatibility build in the lean source probe |
| Maps projection | Maps filter | Maps and MapLibre consumers | GPU, generic host or unrelated feature suites |
| Private geometry overlay | Geometry tests | Placement consumers and relevant native checks | Unrelated managed suites and, after proof, workspace coverage |
| Private runtime HiDPI or retained VideoManager behavior | Runtime cases | Explicit full CI at closeout under Option A | Claiming task completion from affected alone |
| Shared contract, missing owner, stale baseline or mixed edits | Explain widest applicable scope | Union of real consumers, escalate to full on shared contract or uncertainty | Taking a narrower route because another path qualifies |

**Exit.** All retained DX2 and new cases pass at both planning and execution layers. Preserve a reason for every extra build, tested consumer and deferred obligation. Compare the measured cost against W0. A fallback is safe behavior and does not prove a reduction.

## 8. DX3.5 · Expensive integration work and bounded scheduling

**W2 prepares isolation, W4 measures and rolls out · 4–7 days total.**

### Partition integration work

Classify [Integration.Tests](../../tests/Ravia.Integration.Tests/AssemblyInfo.cs) by process and write set. Begin with `LaneEW4aCngConfigPluginsTests`, `LaneEM9c3CleanConsumerAndRegistrationTests`, `LaneDM9c2ExternalFixtureTests`, `ModelBuildTests` and `MobileNativeAotDefaultsTests`. Split into independently addressable groups for templates/CNG, feed consumers, build/model checks and live host tests. Use explicit class filters within the existing assembly for identical build requirements. Separate projects only for distinct closures or incompatible setup.

Replace the singleton building-suite assumption in `hidden_work.py` with declared per-group subprocess, fixture, working directory and output permissions. Resolve actual child commands and retain undeclared-writer detection. Keep in-place builds, global installs, allocation-sensitive Three tests, GPU timing, devices and live smoke exclusive. Do not remove assembly serialization globally. Split ordinary Three behavior from `OverlayZeroGcTests` and similar heavy cases in the selector, retaining their mandatory integration coverage.

**Mixed edits in one assembly.** `live_schedule.plan_to_jobs` currently keys filters by check ID. Before constructing the DAG, merge same-suite selections with identical build and execution identities into one stable, deduplicated OR filter. A whole-suite request dominates. Union dependencies and reservations, applying the most restrictive isolation. For incompatible variants keep distinct qualified job IDs through planning, results and reservations and serialize conflicting writes. Test a mixed edit selecting overlapping and disjoint groups in one assembly. Compare exact theory multiplicities with the serial union, including jobs with no filter. Reject overwritten filters, skipped cases and double counting.

### Execution and promotion

1. Reuse `jobs.py`, `live_schedule.py`, `scheduler.py`, `processes.py` and `reservations.py`. Build shared prerequisites once per matching input identity, TFM, configuration, RID, native flavor, compiler and feature set. Release dependent tests as soon as artifacts are ready. Avoid waiting for prerequisite tests. Keep distinct result roots and immutable fixture hashes. Provision private workspaces for writes. Repeated builds whose behavior is the subject of a test must still run.
2. Keep the existing scheduler opt-in during trials. Start with Maps + MapLibre + Runtime + Controls. Measure portable, SQLite, compiler, language-server and Web candidates separately, then new pure feature suites. Test the exact combinations allowed to overlap. Never infer safety of a larger mix from pairs. Unsupported combinations serialize. Maintain the worktree lock, process-tree cancellation and machine-wide reservations across sessions.
3. Use the [measurement protocol](dx3-evidence.md#measurement-protocol) on identical inputs. Reconcile per-project TRX, theory multiplicities, outcomes, product line sets, build count, actual overlap, peak RSS, processing time, output writes and cleanup. Exercise contention, low-memory fallback, cancellation, timeout, stale source, crashed child and wrong report. Fail on missing evidence or job failure. Never retry a failed test through a serial fallback.
4. **Promote only a proven group.** Bind the reviewed allowlist to job kinds, exact group, host/resource envelope, modes and worker cap. Wire `make affected` to choose that bounded schedule automatically, with proposed `SCHEDULE=serial` override. Default to serial before launch when proof or capacity is absent. Record the decision and reason. Invalidate proof when relevant jobs, toolchains or write sets change. Preserve focused fast feedback and the serial integration coordinator. Keep mobile and sample publishing serial.

```text
select checks → deduplicate build prerequisites → release ready processes
                                          ├── proven isolated groups (bounded)
                                          ├── blocked writers (wait for reservation)
                                          └── exclusive smoke / allocation jobs
                          successful reports → verify identities and completeness
```

**Exit.** Every candidate has a promotion or documented serial decision. At least one real affected task demonstrates safe overlap and measurable speedup before claiming adoption. A failed trial cannot justify a default change. Preserve current serial behavior if no candidate qualifies and report the unmet acceleration goal.

## 9. DX3.6 · Verify and close

**W5 · 2–4 days.** Reconcile all waves and repeat the complete final comparison using a clean integrated candidate, including conflict resolutions. Reconcile against W0, approved new tests and any intervening unrelated work. Verify zero grandfathered FE-01/06/07 debt, no replacement dependency, all new selectors, retained DX2 proofs, default and forced serial parity, platform evidence, a stale-baseline rejection and rollback to conservative checks. Keep unresolved targets explicitly open.

### Must-fail matrix

| ID | Injected fault in a disposable copy | Required result |
|---|---|---|
| B1 | New FE-07 path or same-count reference swap | Inventory and boundary gate reject the exact edge |
| B2 | Lost theory row, duplicate or stale report, or omitted covered branch across assemblies | Reconciliation fails before promotion |
| B3 | Reconnect M10.Shared to general Three or schedule its suite for a private DataGrid edit | Closure or forbidden-selection check fails |
| B4 | Break an affected consumer with a compiling private edit, or remove its filter | Actual test fails or missing-consumer guard rejects the route |
| B5 | Add Video to an Android lean consumer or leak unpublished Core into a package | Source graph, artifact or clean-feed compatibility check fails |
| B6 | Introduce per-frame allocation, duplicate seek, leaked handle or redraw while paused | Warmed current-thread allocation delta must be **0 bytes** and lifecycle/idle assertions must fail on faults |
| B7 | Overwrite one of two filters, overlap a shared writer, leave an orphan, substitute a wrong engine or publish partial results | Scheduler blocks or rejects, reaps children, reports failure and suppresses promotion |
| B8 | Treat private runtime checks as final, omit a mixed edit or use a stale verified ref | Require full validation or reject stale update in a disposable repository |

### Contract and risk checklist

| Risk | Required invariant and evidence |
|---|---|
| Public API, compiler and Hot Reload | Preserve primitive names, diagnostics, generated `Render(ref FrameBuilder)`, static styles and `DispatchEvent(int)`. Compare Debug reload and Release NativeAOT behavior. No reflection, warning suppression or new public API. Document exposed members with XML or Rustdoc |
| Boxing, GC and memory | Keep inline tagged values, arena layout, UTF-8 handlers and static callbacks. Test input, layout, render and video steady state. No per-frame captures or managed decode buffers. Preserve 35–45 MB target, cold start under 100 ms and 120 Hz frame budget |
| ABI, platform and rendering | Unchanged C exports, error codes, handle ownership and C#/Rust layout. Preserve thin Bridge hosts, zero Maui.Controls, single pass, global-edge snapping, uniform palette, bounded caches and zero idle frames |
| Incomplete isolation | Compare actual MSBuild, Cargo and dynamic reads with the graph. Guard old/new paths and both directions. No implicit cache reuse across incompatible settings |
| Validation load | Reserve the host for timing and devices exclusively. Record first failures, full environment and deviations. Never hide F22/F23 or weaken the coverage floor |

**Required closeout.** Follow the [wave integration contract](lanes/dx3.md#integration-contract). Run `make baseline-test` for validation tools, full `make ci` including boundaries, formatting, lint, model-tool tests and coverage, plus all applicable extras. Require ≥90% managed Debug SingleHit and ≥90% in each applicable Rust configuration. Run `fresh-context-review` or its review loop, resolve findings, recheck changed evidence and record D's independent verdict before release. Finish with `make clean-temp` after retaining evidence. No individual test retries. Only the documented timing-only AOT retry is allowed, with both results reported.

**Readiness.** The [planning critique](dx3.review.md) is resolved for W0. Begin only when requested. Later waves remain conditional on their measured prerequisites.

**Optional later work.** Further platform-specific paired benchmarks, an interactive cost report and parallel publish research can follow independently. No performance claim for unmeasured hosts.

## 10. File tree and reuse map

Paths are repo-relative. Braces denote planned groups. Conditional additions require the W0 dependency ledger. Keep non-test source files at most 1,000 lines. Split large tooling changes into focused modules.

| Action | Paths | Reuse or change |
|---|---|---|
| A | `tools/validation/{legacy_edges.json,dx3_acceptance.py}`, `tools/validation/tests/test_dx3_*.py` | Exact exceptions, independent expected routes and adversarial tests. Delete the temporary edge list once empty, retaining zero-debt enforcement |
| M | `tools/validation/{inventory,inventory_audit,boundaries,graph,hidden_work,manifest_schema,surface,planner,choice,runner,coverage,results}.py`, `modules.json` in that directory, `tools/validation/tests/` | Extend existing inventory, ownership, filters and evidence checks. Keep focused checks distinct from certification |
| M | `RaviaUi.slnx`, `Makefile`, `tools/validation/tests-{first,second}.slnf`, `tools/validation/build-tests.proj` if needed | Existing test discovery, build lock, coverage groups and commands |
| M | `tests/Ravia.{Tests,Controls.Tests,Runtime.Tests,Integration.Tests,Three.Tests}`, existing matching suites, affected `src/Ravia*/` friend declarations | Migrate using §3 and remove unused wiring |
| A | `tests/Ravia.{Video,Audio,Camera,WebView,Billing,PushNotifications,Rendering,Three.Video}.Tests/`, `tests/Ravia.Samples.{M2a2,M10,M14,M15,M16,M16.Web}.Tests/` as required | One same-named project and its migrated sources per distinct closure. Avoid empty projects |
| A / M / D | `assets/fixtures/`, `samples/Ravia.Samples.{M4b,M3b,M10.Shared}/`, `tests/Ravia.Three.Tests/{Fixtures,Loaders}/`, `native/{ravia_native,ravia_three}/src/` | Add neutral data and manifest, update links/readers, remove superseded copies only after parity |
| D | Migrated originals under `tests/Ravia.{Tests,Three.Tests}/`, obsolete friend entries and project references | Remove with corresponding additions. Preserve all behavior and history in case map |
| M / A | `src/Ravia/Video/{VideoManager,VideoSlotTable}.cs`, `src/Ravia.Video/` including private playback helpers, `src/Ravia.{Audio,Billing,Camera,PushNotifications,WebView}.Android/*.csproj` and applicable adapter sources | Extend existing players and Android Core hooks, preserve host contracts |
| M | `src/Ravia.Host.Android.Core/{IAndroidHostHooks,AndroidBridgeAdapters}.cs`, `src/Ravia.Host.Android/{AndroidAppBuilderExtensions,TypeForwarders}.cs` only if a generic hook is required | Preserve existing signatures and compatibility delegation. Stop for review if a public addition is necessary |
| M / A | `tests/AndroidHostConsumers/{verify.py,README.md,Lean/}`, new `tests/AndroidHostConsumers/Adapters/`, `tools/{pack-nuget,verify-nuget-feed}.sh` | Extend lean/legacy probes and optional pack checks |
| M | `tools/validation/{jobs,live_helpers,live_schedule,scheduler,processes,reservations}.py` | Existing proof list, reservations and execution machinery. Keep `sample_pilot.py` serial publishing default |
| M | `doc/build-improvement/{progress,dx3-evidence,milestones/dx3,lanes/dx3}.md`, `doc/02-architecture-and-rendering.md` | Record decisions and measured results. Correct the stale graphics dispatch link to `native/ravia_gpu/src/platform/mod.rs` during implementation |
