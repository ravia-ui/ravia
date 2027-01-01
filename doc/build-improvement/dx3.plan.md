# DX3 · Independent feature development and faster validation

**Revised 1 January 2027. W0–W2 verified. W3 awaits release.** [Schedule](lanes/dx3.md) · [Checklist](milestones/dx3.md) · [Performance](performance.md) · [Evidence](dx3-evidence.md) · [Review](dx3.review.md) · [Handoff](progress.md)

## 1. Outcome and constraints

Use the [seven logical layers](../02-architecture-and-rendering.md#canonical-ravia-architecture) and [DX2 dependency diagrams](dx2-architecture.md). A feature owner delivers production responsibility, tests, build wiring and selection together. Establish the foundation first. Avoid a test-only migration that a later production split would undo.

### Closed decisions

| Decision | Choice | Status | Basis |
|---|---|---|---|
| Distribution | One shipped native engine, internal crates, compatible public API and NuGet dependencies | Accepted | DX2 |
| Delivery | One reversible migration per responsibility, with characterization tests before behavior changes | Accepted | Replaces the old test-first W3 and separate production W4 |
| Physical projects | Extract only for a demonstrated dependency or incompatible execution requirement | Accepted | Extra projects add restore and startup costs |
| Playback | Existing hooks and third-party compatibility. Retain runtime work that cannot safely move | Accepted | W2 deferral, §6 |
| Timing and review | Use saved measurements and existing evidence. Record the reason for extra work | Accepted | [AGENTS.md](../../AGENTS.md) |
| Concurrent checks | Promote only proven groups. Preserve serial fallback and exclusive devices | Accepted | DX2 pilot |
| Cost and thresholds | [16–30 engineering days](roadmap.md) and [feedback budgets](performance.md#time-budgets) | Provisional | Reforecast from actual deliveries |

**Out of scope.** New public APIs, a new native distribution, wholesale framework replacement, new Web backend, duplicated test frameworks, weakened coverage or activation of unproven routes. This plan authorizes no release or Git operation.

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
# Only for a proven reduced task route (otherwise follow AGENTS.md).
make affected BASE="$task_base"
# A separate local experiment with the existing placement crate.
make test-native-layer CRATE=ravia_geometry
```

The [saved case projections](performance.md#development-feedback) explain why DataGrid is a priority. After W4 the task should run relevant state, rendering, accessibility and scenario checks. The independent geometry command illustrates a different local edit.

## 2. Completed work and starting point

- [W0](dx3-evidence.md#w0-results) captured dependencies and timing and froze the 59 edges behind 14 exceptions. Keep the existing guard and migration ledger.
- [W1](dx3-evidence.md#w1-results) separated M10, Three and application consumers, moved shared assets, isolated five Android source adapters and preserved the two feed histories.
- [W2](dx3-evidence.md#w2-results) reduced the residual general suite to 28 cases, grouped Integration and added 66 playback cases. All tracked FE-01/06/07 debt reached zero. Playback policy remained in the runtime.
- The [Integration optimization](dx3-evidence.md#faster-integration-suite) at `28392d39` improves coverage execution. Its last copy change received a short check only. Carry the remaining obligations into the next applicable integration. This work does not enable concurrent `make affected`.

The earlier W3–W5 sequence is superseded. The [W0 ledger](dx3-w0-ledger.md) and original review describe historical assignments. The [current wave schedule](lanes/dx3.md) controls dispatch.

## 3. Shared migration protocol

1. Record the current owner, unwanted edge, actual readers, stable public surface, task base and intended final build closure. Capture an existing failing case or add a behavioral characterization before moving code. Use archived discovery and prior gate reports as the starting point.
2. Agree on shared types, lifetime rules and implementation direction before parallel editing. Put policy at the narrowest owner. Keep packet and handle identity with the shared contract. Prefer an existing owner over a new assembly.
3. Move implementation and corresponding test cases, fixtures, links, friend declarations and resources in one reversible delivery. Preserve namespaces where possible, theory arguments, collection isolation, compiler generation and model/native flavor. Split mixed classes by method only when ownership differs. Avoid test-to-test project references.
4. Register the final graph in `RaviaUi.slnx`, the appropriate solution filter, `tools/validation/modules.json`, consumer groups, focused selectors and build tooling in the same slot. For ManagedOnly suites use [existing settings](../../tests/Ravia.Controls.Tests/Ravia.Controls.Tests.csproj) and both Make path forms. Check `build-tests.proj`, linked files, `hidden_work.py` and report identity when relevant. Never leave a move awaiting registration in another wave.
5. Verify the changed boundary using the normal task checks. Compare planned and actual cases and loaded artifacts with the prior evidence. For a new isolation claim demonstrate the prohibited dependency is absent. Exercise a targeted failing consumer if the existing proof cannot distinguish a missed edge. A filter must match real cases. Retain broader checks on doubt.
6. Reconcile moved cases using the existing inventory and explicit rename map. Preserve multiplicities and outcomes, account for new tests and explain changed product lines. For a real cross-assembly move map old to new executable lines and behavior in the delivery record. Compare untouched lines and reject unexplained losses. Do not build generic mapping infrastructure for a hypothetical move.
7. Record the build and case reduction, observed elapsed time if available, remaining obligations and rollback. Roll back the complete delivery together if required. D verifies this evidence independently. Follow the [integration contract](lanes/dx3.md#integration-contract).

## 4. W3 · Foundation

**First shared handoff.** Agree on owners of packet layouts, player and input callbacks, platform handles, error codes, lifetime and disposal. Freeze the permitted dependency directions, representative positive and negative checks and shared file writers. The existing public types remain in place until an alternative proves compatible. Begin with the first concrete unwanted dependency in each lane. If there is none, document the current proof and close that slice without moving files.

| Lane | Production boundary and paired checks | Exit |
|---|---|---|
| A · Rendering contracts | Trace `src/Ravia/Arena/{FramePacket,ElementNode}.cs`, viewport/texture handles, `src/Ravia.Gpu/`, `native/ravia_{geometry,frame,layout}/` and ABI parity tests. Isolate portable definitions from implementation imports. Verify metric fakes, struct layouts, exports and borrowed lifetimes | Contracts compile without a concrete feature or host. A shared definition reaches all producers and consumers |
| B · UI runtime | Trace `src/Ravia/{Components,Controls,Interaction,Styling,Arena}/` and `Ravia.Runtime.Tests`. Preserve shared input primitives, stable IDs, allocation and invalidation. Identify the exact policies that belong to W4. Move only foundational code and its tests now | Runtime tests require no concrete control library, provider, GPU or sample. Private runtime edits keep Option A |
| C · Platform | Trace `src/Ravia.Bridge/`, host hooks, `native/ravia_gpu/src/platform/` and platform-specific adapters. Keep OS handles, linking and device calls local. Pair portable capability tests with owner-specific checks | No concrete OS import in a portable contract. Preserve Core-only Android consumers, target dispatch and compatibility feeds |

**Concrete defect.** Coordinator owns the [reported zero-match issue](progress.md) in `make test-lane`. Reuse the runner’s result parsing to fail a requested filter with no executed cases. Test a matching filter, a no-match filter and a real failed test. Cover plain invocation without TEST_RESULTS or timing instrumentation and a results directory containing stale TRX. Count only the current invocation. Preserve failure codes, runner reports and coverage behavior.

**Physical split decision.** A separate managed rendering-contract project is conditional. First prove that it removes an actual compile edge without a cycle, type-identity change, new public package or extra duplicated definitions. Otherwise keep logical ownership inside the current assembly and document the limitation. No speculative project creation.

## 5. W4 · Complete feature migrations

Use §3 separately for each feature against W3 contracts. Do not create interim test destinations. Retain a required consumer even when it is slow.

- **A · Controls.** Start with `src/Ravia.Controls/DataGrid/DataGrid.Render.cs`. Trace actual uses in Controls, Rendering, Tools, Integration, M10 and M16, including linked scenes, generation and indirect calls. Inspect `LaneCW3bZeroGcAndLintTests` and M4b use before narrowing. Confirm a private corner change exercises the correct renderer. Preserve a wide route for shared metrics. Continue with TreeView, Navigation and RichText. Keep the control state and visual checks with their final owners.
- **B · Media.** Resolve §6 issues in order, then Audio and Camera. Separate portable player policy, Android/Apple behavior and renderer consumers. Use `Ravia.Video.Tests`, `Ravia.Audio.Tests` and `Ravia.Camera.Tests` first. Preserve existing source and package consumers.
- **C · Maps and plugins.** Keep Maps independent of MapLibre. Trace provider registration and viewport use, then Billing, WebView and PushNotifications. Verify each feature with its own prerequisites and separately verify each explicit integration. Reuse Android Core and the existing feed probes.

Candidate projects include Controls.Rendering, Maps.Rendering, Video.Rendering, Navigation and RichText test suites. For each, demonstrate the unrelated project, generator, SDK or process it excludes. If the build closure is already narrow, use a filter. Reject a replacement umbrella suite.

## 6. DX3.4 · Android adapters and Video ownership

**W1 Android adapters are complete.** Preserve Core + one adapter lean builds, explicit playback and legacy package compatibility. Use existing [consumer probes](../../tests/AndroidHostConsumers/README.md) when applicable. Retain separate pre-split host and pre-DX3 plugin feeds.

**W2 characterized playback. W4 owns the remaining work.** [Four seek sites](dx3-w0-ledger.md#playback-feasibility) span reconciliation, ticking and two submission paths. Existing third-party players expect the runtime to call `IVideoPlayer.Seek`. Keep public constructors, controllers, props, slot identity, wakeup suppression and handle retirement compatible. Move only decisions reachable through existing hooks. Record any retained responsibility and the exact missing capability. Do not call a deferred extraction complete.

| Order | W2 finding | W4 regression proof |
|---|---|---|
| F1 | Controller loses its wakeup on remount or handoff | A paused seek reaches the final owner once. Detaching the old owner cannot remove it |
| F3 | Rejected frame can spin a paused loop | Rejection settles to idle and subsequent real input can resume |
| F2 | Late factory misses memoized content | Attach the factory after first render and establish playback for the mounted owner |
| F4 | Missing backend can keep a factory-driven loop dirty | No repeated idle work, correct recovery when a backend becomes available |
| F5 | Android seek before preparation is lost | Preserve the intended seek until preparation, discard it on source replacement and verify the adapter path |

Use the W2 cases and reproductions in `artifacts/dx3/w2/lane-c/product-findings/` where available. Characterize with fake players first. Preserve third-party factories, synthetic YUV, DRM underlay transitions, errors, detach, device loss, zero allocation and demand-driven rendering. Distinguish fake coverage from actual hardware proof.

## 7. DX3.3 · Select affected behavior

**Apply with the owning change in W3–W6.** Keep the W1 planner fixes at `83728a24`. Use existing module and consumer registrations. Examine partial types, source links, friends, generated inputs and configuration before declaring a route private. For mixed edits take the union and the widest applicable escalation. A prerequisite can need compilation without selecting its tests. Retain the conservative path when the evidence is insufficient.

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
| Private runtime HiDPI or retained VideoManager behavior | Runtime cases | Reduced lane checks and outstanding combined CI under Option A | Claiming task completion from affected alone |
| Shared contract, missing owner, stale baseline or mixed edits | Explain widest applicable scope | Union of real consumers, escalate to full on shared contract or uncertainty | Taking a narrower route because another path qualifies |

## 8. W5 · Incremental builds and compatible reuse

Use existing managed incremental builds, Cargo tracking, [cleanup rules](rust-cleanup.md) and `tools/validation/engine_probe.py`. Do not bypass worktree isolation or retain disposable gate outputs as app dependencies.

| Lane | Change | Proof |
|---|---|---|
| A · Managed | Trace unnecessary project, generator and analyzer invalidations in `Directory.Build.*`, affected projects and compiler targets. Fix the specific input or output declaration | A no-op skips compilation. A private control edit reuses compatible runtime and native outputs. A generator or contract change rebuilds real consumers |
| B · Native | Use `tools/ravia-cargo-build.sh`, crate checks, engine probe and flavor verification. Relink and restage the existing library when required | A private implementation edit loads the rebuilt engine with unchanged managed binary hashes. Wrong RID, profile, software/Three feature, ABI, stale file or missing input triggers rebuild or rejection |
| C · Apps | Trace shared prerequisites and sample staging in `tools/validation/sample_pilot.py` and affected heads. Deduplicate only identical inputs and preserve publish and smoke separation | M16-only work reuses framework inputs. A shared input invalidates all real consumers. No missing assets or sibling publishes |

For private geometry changes prove package-local checks and actual placement consumers before narrowing an affected route. Retain workspace coverage at integration and wide checks on shared geometry. Record toolchain, configuration, target, features, transitive sources, generated inputs and artifact identity when deciding reuse. Never reuse packages stamped with a precommit parent as a reference feed.

## 9. W6 · Execution and CI

- **A · CI.** Inspect the current `Makefile` coverage sequence, `integration_run.py` and both solution filters. Remove duplicate formatting or lint work only with identical file and diagnostic coverage. Isolate readers of `Ravia.Compiler.dll` from in-place writers before removing the second-group barrier. Evaluate Three separately for safe overlap with Integration. Keep allocation, timing and GPU exclusivity.
- **B · Scheduler.** Use `live_schedule.py`, `jobs.py`, `scheduler.py`, `processes.py` and `reservations.py`. Deduplicate prerequisite builds by exact identity, release ready groups, preserve cancellation and exclusive paths. Merge compatible same-suite filters deterministically with whole-suite dominance. Preserve distinct IDs for incompatible variants. Compare real cases and writers for mixed edits. Promote only under the [measurement protocol](dx3-evidence.md#measurement-protocol). Keep serial fallback before launch. A failed job stays failed.
- **C · Distribution.** Inspect actual package producers, optional feed supersets, mobile and desktop AOT consumers. Remove only demonstrated duplicate work. Preserve complete feed contents, source provenance and clean-feed tests. Keep sample publishing serial unless separately proven safe and faster.

## 10. W7 · Final acceptance

Compare the final graph, cases, line sets, artifacts and elapsed results with the register and approved migration ledger. Review B1–B8 by evidence. Exercise only uncovered or invalidated behavior. Reconcile missing checks by name, including any earlier smaller runs. Report retained boundaries and performance misses explicitly. Use the normal approved combined verification when applicable. A release always requires the complete unkept committed-candidate run under [AGENTS.md](../../AGENTS.md).

**Controls below describe expected behavior.** Use existing proof where valid. They are not eight benchmark jobs to rerun each wave.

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

## 11. File tree and reuse map

| Action | Paths | Owner and rule |
|---|---|---|
| M | Production and test paths named in §§4–6, affected `.csproj` and friend declarations | Owning lane moves corresponding behavior, fixtures and tests together |
| A / D conditional | `tests/Ravia.<Feature>.Tests/` or `tests/Ravia.<Feature>.Rendering.Tests/` and superseded originals | Create only on the §5 criteria. Delete old sources with verified replacement |
| M conditional | `RaviaUi.slnx`, `Makefile`, `Directory.Build.*`, `tools/validation/{modules.json,tests-first.slnf,tests-second.slnf,build-tests.proj}` | Single shared writer reconciles registration before verification |
| M conditional | Existing build and runner files in §§7–9 and `tools/validation/tests/` | Extend existing paths only for demonstrated defects or speedups |
| M | `doc/build-improvement/{performance,progress,dx3-evidence,lanes/dx3,milestones/dx3}.md` | Coordinator records evidence, remaining work and release decisions |

**Final tasks.** Each wave uses fresh-context review, then the [integration contract](lanes/dx3.md#integration-contract) and [applicable gates](dx3-evidence.md#gate-matrix). Maintain ≥90% managed SingleHit and per-configuration Rust coverage. Keep non-test files ≤1,000 lines. No rollout without the required evidence.
