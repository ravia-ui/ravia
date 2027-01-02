# DX3 · Independent feature development and faster validation

**Revised 2 January 2027. W0–W4 verified.** [Schedule](lanes/dx3.md) · [Checklist](milestones/dx3.md) · [Performance](performance.md) · [Evidence](dx3-evidence.md) · [Review](dx3.review.md) · [Handoff](progress.md)

## 1. Outcome and constraints

Use the [seven logical layers](../02-architecture-and-rendering.md#canonical-ravia-architecture) and [DX2 dependency diagrams](dx2-architecture.md). A feature owner delivers production responsibility, tests, build wiring and selection together. Establish the foundation first. Avoid a test-only migration that a later production split would undo.

### Closed decisions

| Decision | Choice | Status | Basis |
|---|---|---|---|
| Distribution | One `ravia_native` with Three and software for every supported native target. Keep independent crates and optional managed Three packages | Accepted | [W5.1](#unified-engine) revises the native packaging contract |
| Earlier size guarantees | [M10's unchanged native binary for 2D](../roadmap/milestones/m10.md) and [SW4's desktop source exclusion and mobile symbol omission](../../learn/src/content/docs/guides/software-rendering-fallback.md) | Superseded in W5.1 | Accept larger native payloads. Retain the managed opt-in, GPU default and runtime budgets |
| Compatibility | Preserve managed APIs and the existing Three-enabled C ABI. Accept legacy flavor inputs, migrate package IDs and enforce software permission at managed startup and creation | Accepted | Both source and prebuilt apps must work. Raw C clients can see compiled capabilities |
| Delivery | One reversible migration per responsibility, with characterization tests before behavior changes | Accepted | Replaces the old test-first W3 and separate production W4 |
| Physical projects | Extract only for a demonstrated dependency or incompatible execution requirement | Accepted | Extra projects add restore and startup costs |
| Playback | Existing hooks and third-party compatibility. Retain runtime work that cannot safely move | Accepted | W2 deferral, §6 |
| Timing and review | Use saved measurements and existing evidence. Record the reason for extra work | Accepted | [AGENTS.md](../../AGENTS.md) |
| Concurrent checks | Promote only proven groups. Preserve serial fallback and exclusive devices | Accepted | DX2 pilot |
| Developer build reuse | W5.2 adds bounded, validated reuse between focused local commands. Always execute selected tests. Keep affected and integration runs isolated | Accepted | [W4 build costs](performance.md#w4-focused-build-costs) and [cleanup transition](rust-cleanup.md#w52-developer-cache) |
| Cost and thresholds | [11–19 engineering days after W4](roadmap.md) and [feedback budgets](performance.md#time-budgets) | Provisional | Includes 2–3 extra engineering days for cache isolation and proof |

**Out of scope.** New public APIs, additional shipped libraries, enabling mobile CPU fallback by default, wholesale framework replacement, new Web backend, duplicated test frameworks, weakened coverage or activation of unproven routes. This plan authorizes no release or Git operation.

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
- [W3](dx3-evidence.md#full-run) verified the foundation and the [Integration coverage runner](dx3-evidence.md#faster-integration-suite) at `28392d39`. Use the [W4 inputs](dx3-evidence.md#input-for-w4) for ownership decisions. Concurrent `make affected` remains subject to W6 proof.
- [W4](dx3-evidence.md#w4-results) isolated Controls/Navigation/RichText (cutting DataGrid affected cases from 2,660 to 153 and Integration from 79 to 3), fixed Video F1–F5 while preserving third-party players, split Maps/MapLibre and Audio/Camera/Billing/WebView/Push modules with lean Android probes, and kept existing engine checks intact for W5.

The earlier W3–W5 sequence is superseded. The [W0 ledger](dx3-w0-ledger.md) and original review describe historical assignments. The [current wave schedule](lanes/dx3.md) controls dispatch.

## 3. Shared migration protocol

1. Record the current owner, unwanted edge, actual readers, stable public surface, task base and intended final build closure. Capture an existing failing case or add a behavioral characterization before moving code. Use archived discovery and prior gate reports as the starting point.
2. Agree on shared types, lifetime rules and implementation direction before parallel editing. Put policy at the narrowest owner. Keep packet and handle identity with the shared contract. Prefer an existing owner over a new assembly.
3. Move implementation and corresponding test cases, fixtures, links, friend declarations and resources in one reversible delivery. Preserve namespaces where possible, theory arguments, collection isolation, compiler generation and required model/native configurations. W5.1 explicitly maps the retired configurations. Split mixed classes by method only when ownership differs. Avoid test-to-test project references.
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
| M10-only scene | Scene checks | M10 scenario and actual loaded engine | General Three suite or unrelated apps |
| Private Three or software rendering algorithm | Respective crate | Relevant producer or rasterization consumers and actual engine when needed | Unrelated renderer suites or all managed applications solely because they share a library |
| Portable Video policy | Video fake-player cases | Actual adapter, frame and playback consumers | Unrelated apps, all-engine coverage by default |
| Each Android adapter private helper | Its linked or platform cases | Matching Core consumer and adapter probe | Video and compatibility build in the lean source probe |
| Maps projection | Maps filter | Maps and MapLibre consumers | GPU, generic host or unrelated feature suites |
| Private geometry overlay | Geometry tests | Placement consumers and relevant native checks | Unrelated managed suites and, after proof, workspace coverage |
| Private runtime HiDPI or retained VideoManager behavior | Runtime cases | Reduced lane checks and outstanding combined CI under Option A | Claiming task completion from affected alone |
| Shared contract, missing owner, stale baseline or mixed edits | Explain widest applicable scope | Union of real consumers, escalate to full on shared contract or uncertainty | Taking a narrower route because another path qualifies |

## 8. W5 · One engine and incremental builds

W4 continues the current gates and adds no new engine variants. W5 has two dependent parts and **one combined product integration**. Use the [saved observations](performance.md#native-build-overlap) and freeze the old checks, ABI, packages and actual consumers before changing their selection.

<a id="unified-engine"></a>

### W5.1 · Unify the shipped engine

This is the target native composition under the [canonical seven layers](../02-architecture-and-rendering.md#canonical-ravia-architecture). Today [Three](../../native/ravia_three/Cargo.toml) already builds without any Ravia crate. [GPU](../../native/ravia_gpu/Cargo.toml) optionally depends on Three. W5.1 removes that direction when the adapter moves, superseding the conditional edges in the [DX2 graph](dx2-architecture.md). The diagram shows selected Cargo dependencies.

```text
         Native apps with or without managed Ravia.Three
                              │
                              ▼
             ravia_native · C ABI and composition
               (owns the Three viewport adapter)
                ┌─────────────┼─────────────┐
                ▼             ▼             ▼
            ravia_gpu     ravia_three   ravia_software
                │             │              │
                └──────┬──────┘              ▼
                       ▼                 tiny-skia
                      wgpu
```

**Runtime sharing.** The 2D renderer owns the surface and viewport targets. The façade adapter translates `ViewportProducerFrame` into [Three’s RenderFrame](../../native/ravia_three/src/renderer.rs). Three records 3D commands into the supplied encoder using the same device, queue and texture views. The caller submits the work. Preserve device identity, attachment formats, dimensions, sample count and reset behavior. Reuse the existing viewport contract without a new shared crate, second device or frame copy. Software uses no `wgpu`. Geometry, frame, layout, paint, text and images retain their existing owners.

**Example.** An M10 app with `RaviaNativeFlavor=three` and a 2D app use the same compatible engine. Only M10 needs `Ravia.Three`. Publishing a desktop app with `-p:RaviaEnableSoftwareRenderer=false` still allows GPU startup. Forced `--renderer=software` must fail with `UnsupportedMode` and automatic selection must never fall back to CPU. Changing the property changes app configuration with no Cargo rebuild.

**A · Native composition.** Make `ravia_native` link both implementations on desktop, iOS and Android. Retire the engine's `three`, `software-renderer` and `mobile-software-renderer` branches. Keep crate-local test support and the Basis transcoder. Move `ThreeRendererShared` and the producer into the façade. Reuse `ViewportProducer` and `set_viewport_producer` for detach, validate, exclusive attach and release. Preserve stale-handle errors, device reset, pipeline memory reclamation and canvas behavior. Move Three-only tests with the adapter. Remove the GPU → Three Cargo edge including test dependencies. Prove a focused GPU build has no Three or software dependency and each renderer still runs its own tests. Never initialize unused renderers, workers or caches on a 2D frame.

Keep generic texture, canvas and video conversion in GPU alongside private `SharedRenderer` and pipeline helpers. In the façade, after Three rendering (including errors), consume `ravia_three::take_pipeline_compiled()` and signal the existing GPU `native_heap::Compiling` guard on a positive result. Verify `release_after_compile` still runs at the correct present boundary with no dependency back to Three.

<a id="renderer-checks"></a>

**Independent renderer checks · W5.1 exit.** The [current Makefile](../../Makefile) excludes `ravia_three` from both `NATIVE_LAYER_CRATES` and its command allowlist. Add it to both. The following are acceptance examples for the supported Unix runner after migration. Choose the owning check per edit. A full crate run already covering the filtered case needs no repeat.

```sh
make test-native-layer CRATE=ravia_three FILTER=tests_scene::sort_matches_r186
make test-native-layer CRATE=ravia_three
make test-native-layer CRATE=ravia_gpu
make test-native-layer CRATE=ravia_software
```

| Change | Focused proof | Integration boundary |
|---|---|---|
| Three scene sorting | Discover and execute [the sorting case](../../native/ravia_three/src/tests_scene.rs) using `assets/fixtures/three-r186/sorting.json`. A missing filter match fails. No device creation for this case | Keep the fixture’s managed consumers when the fixture changes |
| Three rendering | Run the Three crate with its own headless GPU adapter for device cases. No `ravia_gpu`, `ravia_native`, software or managed suite | Exercise real viewport rendering through the façade when affected |
| Private GPU or software implementation | Run the owning crate without sibling renderers or the façade. Software must remain free of `wgpu` and `wgpu-hal` | Keep actual consumers of the changed behavior |
| Adapter or shared resource lifecycle | Use filtered `test-native-consumers` for façade attachment, release, invalid handles, reset and rendering into the provided target | Retain applicable managed Three, M10, video and platform consumers. Reserve the GPU where needed |

Register `test.native.three` for `native-three` in `tools/validation/modules.json` and route a private `native/ravia_three/src/scene.rs` edit to it in `make quick`. Keep `test.three` for the managed suite. Split the old `test.native.gpu.three` responsibilities between native Three and façade consumers. Update the old producer path fixture before deleting it so it cannot silently stop running. Verify selected checks, actual crate compilations, discovered and executed cases, and required affected consumers. Preserve broad checks for shared or uncertain changes.

Replace the rules in `tools/validation/boundaries.py` that require `ravia_gpu/three` forwarding with a positive check for façade composition and B1 rejection of renderer-to-renderer and renderer-to-façade dependencies, including test edges. Update routing and result readers together. A single linked library does not make the three unit suites prerequisites of one another.

**B · Managed permission.** Preserve an unset `RaviaEnableSoftwareRenderer` through props and targets. Pass explicit values via `RuntimeHostConfigurationOption` for `Ravia.EnableSoftwareRenderer` in Source and Prebuilt, including NativeAOT. Read the AppContext switch once in `Ravia.Gpu` at startup or first use. Share it with the host without introducing a reverse dependency. Test each row in separate processes against identical engine bytes for that platform.

| App setting | Desktop automatic fallback and direct creation | Mobile direct creation | Mobile host fallback |
|---|---|---|---|
| Unset | Allowed | Disabled | Off |
| `true` | Allowed | Allowed for explicit use | Off |
| `false` | Disabled, including forced selection | Disabled | Off |

Keep mobile host fallback off pending presentation, battery and performance proof. Explicit false wins even in Three apps. Guard the public constructor and `TryCreate` before native creation (existing exception path and `RaviaStatus.Unsupported` with null result respectively). Keep `QueryNativeCapabilities().IsSoftwareCompiled` truthful. Report policy separately from compiled support in app startup, smoke and testing paths. CLI doctor reports its own capabilities and cannot infer another process’s settings. Raw C calls are outside the managed switch.

**C · Distribution.** Retain `Ravia.Native.{osx-arm64,ios,android-arm64}` as the only payload owners. Change each `Ravia.Three.nuspec` framework group to its matching base package. Keep `Ravia.Three` and `Ravia.Three.Addons` optional. Convert the three legacy `Ravia.Native.Three.*` IDs to dependency-only compatibility packages pinned to the same-version base, without assets, replacement targets or extra builds. Keep existing published versions immutable. Test direct legacy references, aligned upgrades and clean 2D/3D restores. Reject incompatible mixed old payloads with actionable guidance. Normalize empty, `default` and `three` to one producer, reject unknown values and stop emitting the selector in new CLI/template projects.

Normalize the iOS host and Android Core producers, stamps and output roots. Remove flavor-only forwarding and partitions in Android host and adapter references. Prove simultaneous legacy and default consumers cannot race a writer or pick up a stale archive or AAR. Detect an old payload-bearing Three package alongside a unified base before its macOS targets can remove the base dylib.

Carry the Three toolchain and notices to base packages. Verify C++17 and runtime linkage, Apple `-lc++`, iOS device and simulator exports including Three and excluding hidden Basis helpers, Android C++ linkage, SONAME and 16 KiB alignment. Preserve source, prebuilt and managed-only behavior, including no native work for managed-only consumers. Keep existing artifact forms and clean-feed histories. Document the changed size and opt-out semantics before removing old guidance.

**Coordinator and D · Atomic replacement.** D maps each legacy configuration, conditional assertion, coverage line and consumer to retained behavior or an explicitly retired promise. Match crate and test identity, inspect feature-specific branches and reject unexplained losses. Amend the shared manifest, checks, packaging audits, probes and inventory in the same delivery. Replace absence checks with positive ABI and loaded-artifact checks, disabled-policy failures, one payload per target and focused crate isolation. Retire `build-three`, `check-three-flavour`, `check-software-optout` and their obsolete planner entries only with this replacement. Keep Three scenario, managed and package-consumer checks.

Target one workspace lint, test and coverage pass per applicable mode for the unified engine, plus separate M6b checks. Keep ≥90% line coverage for each retained Rust configuration and managed Debug SingleHit. Keep one dev check per engine target (device, simulator, Android) and the three M6b checks. A Release publish alone cannot cover dev. Keep the existing desktop and mobile AOT checks. On failure roll back composition, policy, package mapping and gate changes together and restore the old matrix. No partial cutover or new baseline proves compatibility.

### W5.2 · Reuse compatible outputs

<a id="developer-cache"></a>

#### Reuse between developer commands

**Goal.** After a successful focused run, the next edit to a managed control, Video behavior or app setting can use the unchanged native engine. A repeated native unit test can reuse compatible compilation work. Run the tests on every invocation, including discovery, zero-match detection and fresh reports. Cached test results never count. Use the [W4 observations](performance.md#w4-focused-build-costs) instead of another baseline sweep.

**Example after rollout.** Run each command separately in the same worktree. The first builds the engine if necessary. After editing only `DataGrid.Render.cs`, the second executes the selected tests with the same verified engine and no Rust compilation. A changed filter still selects its own cases.

```sh
RAVIA_DEV_CACHE=1 make test-lane PROJECT=tests/Ravia.Controls.Rendering.Tests/Ravia.Controls.Rendering.Tests.csproj FILTER=DataGridTests
# Edit the managed DataGrid implementation.
RAVIA_DEV_CACHE=1 make test-lane PROJECT=tests/Ravia.Controls.Rendering.Tests/Ravia.Controls.Rendering.Tests.csproj FILTER=DataGridTests
```

**Parallel responsibilities within W5.2.** Agree on command eligibility and artifact identity before dispatch. A, B and C can then proceed together. D defines expected outcomes before reviewing the combined result.

1. **Coordinator · Scope and ownership.** Extend the outer Make/cleanup wrapper to distinguish direct local `quick`, `test-lane` and `test-native-layer` invocations from nested checks. Start with uninstrumented desktop Debug/dev on supported managed runners. The outer command owns eligibility. Default to disposable operation for unknown or mixed goals, CI, `affected`, integration, coverage, benchmarks, publishing, packaging and releases. An environment flag or nested Make cannot override that exclusion. Follow the [storage and rollback contract](rust-cleanup.md#w52-developer-cache).
2. **B · Native identity.** Extend `tools/ravia-native-stamp.py` and `tools/Ravia.NativeInputs.targets`. Key the engine by the native inputs below, including effective Cargo and linker configuration, build scripts, wrappers, toolchain versions, resolved features, generated inputs and content of dirty and new sources. Scope by worktree and schema. Validate output names, sizes and digests. Restore the matching static library, dynamic library and `.ravia-stamps` entry in disposable scratch before `Ravia.Native.SourceBuild.proj` runs its stamp and output checks. Prove an exact hit runs no Cargo build even after a managed edit. Exclude managed-only edits, test filters and the runtime permission from native identity. Never key by Git HEAD or timestamps alone.
3. **B · Rebuild scope.** Cache the complete compatible engine output set for managed rendering tests. Keep crate build state separately per compatible Cargo configuration for focused native work. Seed disposable scratch only from a validated snapshot. Let Cargo validate units, invalidate changed crates and dependents by content even with unchanged timestamps, and relink when needed. Never treat a changed source closure as an engine hit. If relocation, ownership or input completeness is uncertain, rebuild cleanly. Prove a private Three edit leaves GPU and software compilation reusable, and the reverse. Preserve crate-local test selection.
4. **A · Managed work.** Reuse normal incremental MSBuild outputs. Inspect project, generator, analyzer, restore and host startup work for the W4 Audio and Camera cases even when Rust is absent. Prove no-op compilation is skipped and private changes invalidate only required consumers. ManagedOnly must never read or seed the native cache. Share no writable `bin` or `obj` with another worktree.
5. **C · Consumers.** Reuse the validated engine in eligible source-mode developer tests. Respect explicit Prebuilt inputs. Prove the canonical path and digest inside the selected rendering test process using its normal loader. Exercise a conflicting `bin` copy. Reuse path and digest logic from `tests/Ravia.Engine.Tests/EngineProbeLibraryLoader.cs` through shared test source. The separate `engine_probe.py` process only proves its own load. Keep sample staging, static relinking and packaging reuse within their own allowed lifetimes. A cache entry cannot become a package, release input or reference feed.
6. **D · Exit.** Use required checks to demonstrate a miss followed by a hit in **separate processes**, an edited managed consumer, a changed native leaf, a changed toolchain or ABI, and an intentionally wrong entry. Include corrupt, incomplete, interrupted and over-budget entries, simultaneous writers and sibling worktrees. Inject a failing selected test on a hit. It must still fail. Show that a nested integration invocation with a populated cache neither reads nor writes it. Compare executed cases and actual artifact identities with the clean path. Record compile counts, lookup, staging, build, test and total elapsed times, retained bytes and cleanup residuals. Promote engine outputs and native crate snapshots independently, only for proven faster, equivalent routes. Leave other routes disposable and document gaps. The W5.2 cache exit remains open for any unproven required route.

#### Reuse inside a build or validation run

Start from the reviewed combined W5.1 inputs. Use one producer per exact build identity within a permitted output lifetime. Include source closure (including Three, software, C/C++ and vendored inputs), lockfile, toolchains, target triple, profile, instrumentation, ABI, flags and output kind. Invalidate pre-migration stamps. Align the desktop AOT engine invocation in `tools/validation/aot_check.py` with the packaging producer for `-p ravia_native --lib --release`. Preserve any separate workspace obligations. Record actual producer invocations and loaded hashes, including cache misses and restaging. Keep Debug, Release, instrumented builds, different targets and static versus dynamic uses distinct.

Use existing managed incremental builds, Cargo tracking, [cleanup rules](rust-cleanup.md) and `tools/validation/engine_probe.py`. Remove the default input exclusion for `ravia_three` in `tools/Ravia.NativeInputs.targets`. Include build-script environment inputs in the stamp, specifically whether `RAVIA_BASISU_FULL_INIT` is present as read by `native/ravia_three/build.rs`. Prove toggling it reaches Cargo with unchanged source timestamps. Do not bypass worktree isolation or retain disposable gate outputs as app dependencies.

| Lane | Change | Proof |
|---|---|---|
| A · Managed | Trace unnecessary project, generator and analyzer invalidations in `Directory.Build.*`, affected projects and compiler targets. Fix the specific input or output declaration | A no-op skips compilation. A private control edit reuses compatible runtime and native outputs. A generator or contract change rebuilds real consumers |
| B · Native | Use `tools/ravia-cargo-build.sh`, crate checks, stamps and engine probe. Relink and restage as needed | A private Three or software edit invalidates the engine. Dynamic loading preserves compatible managed binaries. Static AOT relinks. Reject wrong targets, profiles, capabilities, ABI, stale or missing inputs |
| C · Apps | Trace shared prerequisites and sample staging in `tools/validation/sample_pilot.py` and affected heads. Deduplicate only identical inputs and preserve publish and smoke separation | M16-only work reuses framework inputs. A shared input invalidates all real consumers. No missing assets or sibling publishes |

For private geometry changes prove package-local checks and actual placement consumers before narrowing an affected route. Retain workspace coverage at integration and wide checks on shared geometry. Record toolchain, configuration, target, features, transitive sources, generated inputs and artifact identity when deciding reuse. Never reuse packages stamped with a precommit parent as a reference feed.

## 9. W6 · Execution and CI

- **A · CI.** Inspect the current `Makefile` coverage sequence, `integration_run.py` and both solution filters. Remove duplicate formatting or lint work only with identical file and diagnostic coverage. Isolate readers of `Ravia.Compiler.dll` from in-place writers before removing the second-group barrier. Evaluate Three separately for safe overlap with Integration. Keep allocation, timing and GPU exclusivity.
- **B · Scheduler.** Use `live_schedule.py`, `jobs.py`, `scheduler.py`, `processes.py` and `reservations.py`. Deduplicate prerequisite builds by exact identity, release ready groups, preserve cancellation and exclusive paths. Merge compatible same-suite filters deterministically with whole-suite dominance. Preserve distinct IDs for incompatible variants. Compare real cases and writers for mixed edits. Promote only under the [measurement protocol](dx3-evidence.md#measurement-protocol). Keep serial fallback before launch. A failed job stays failed.
- **C · Distribution.** Trial a single MSBuild pack traversal using `tools/validation/build-tests.proj` as a pattern. Compare package IDs, framework dependencies, files, native hashes and clean-feed behavior. Trial bounded, isolated `lean()` publishes in `tests/AndroidHostConsumers/verify.py` with private intermediates and shared read-only prerequisites. Apply the same parity, resource and speed rules as B. Preserve both Android feed histories. Retain M2c plugin and M10 3D scenarios on simulator and device. Remove a check only with proof of equivalent target, profile, source/package mode, linking, assets and assertions. Keep serial publishing otherwise.

## 10. W7 · Final acceptance

Compare the final graph, cases, line sets, artifacts and elapsed results with the register and approved migration ledger. Confirm one engine per identity, independent crate selection, compatible upgrades and disabled-policy results. Report actual linked 2D/3D sizes separately from package sizes, cold start, memory, frame time, GC and idle behavior from required validation. Review B1–B8 by evidence. Exercise only uncovered or invalidated behavior. Reconcile missing checks by name, including any earlier smaller runs. Report retained boundaries and performance misses explicitly. Use the normal approved combined verification when applicable. A release always requires the complete unkept committed-candidate run under [AGENTS.md](../../AGENTS.md).

**Controls below describe expected behavior.** Use existing proof where valid. They are not eight benchmark jobs to rerun each wave.

### Must-fail matrix

| ID | Injected fault in a disposable copy | Required result |
|---|---|---|
| B1 | New FE-07 path, same-count reference swap, GPU → Three, Three → GPU or a renderer → façade edge | Inventory and boundary gate reject the exact edge |
| B2 | Lost theory row, duplicate or stale report, or omitted covered branch across assemblies | Reconciliation fails before promotion |
| B3 | Reconnect M10.Shared to general Three or schedule its suite for a private DataGrid edit | Closure or forbidden-selection check fails |
| B4 | Break an affected consumer with a compiling private edit, or remove its filter | Actual test fails or missing-consumer guard rejects the route |
| B5 | Add Video to a lean consumer, leak Core into a package, ship two engines or bypass disabled software policy | Source graph, artifact, clean-feed or runtime check fails |
| B6 | Introduce per-frame allocation, duplicate seek, leaked handle or redraw while paused | Warmed current-thread allocation delta must be **0 bytes** and lifecycle/idle assertions must fail on faults |
| B7 | Overwrite a filter, overlap a writer, leave an orphan, substitute a stale engine, leak a developer entry into integration or publish partial results | Reject unsafe reuse, run selected tests on valid hits, reap children and preserve failures. Block promotion on any isolation failure |
| B8 | Treat private runtime checks as final, omit a mixed edit or use a stale verified ref | Require full validation or reject stale update in a disposable repository |

### Contract and risk checklist

| Risk | Required invariant and evidence |
|---|---|
| Public API, compiler and Hot Reload | Preserve primitive names, diagnostics, generated `Render(ref FrameBuilder)`, static styles and `DispatchEvent(int)`. Compare Debug reload and Release NativeAOT behavior. No reflection, warning suppression or new public API. Document exposed members with XML or Rustdoc |
| Boxing, GC and memory | Keep inline tagged values, arena layout, UTF-8 handlers and static callbacks. Test input, layout, render and video steady state. No per-frame captures or managed decode buffers. Preserve 35–45 MB target, cold start under 100 ms and 120 Hz frame budget |
| ABI, platform and rendering | Preserve existing C symbols, signatures, error codes, handle ownership and C#/Rust layout. Require the previous Three exports in all W5 engines and software availability on mobile. Preserve thin Bridge hosts, zero Maui.Controls, single pass, global-edge snapping, uniform palette, bounded caches and zero idle frames |
| Incomplete isolation | Compare actual MSBuild, Cargo and dynamic reads with the graph. Guard old/new paths and both directions. No implicit cache reuse across incompatible settings |
| Validation load | Reserve the host for timing and devices exclusively. Record first failures, full environment and deviations. Never hide F22/F23 or weaken the coverage floor |

## 11. File tree and reuse map

| Action | Paths | Owner and rule |
|---|---|---|
| M | Production and test paths named in §§4–6, affected `.csproj` and friend declarations | Owning lane moves corresponding behavior, fixtures and tests together |
| M, A/D move | `native/ravia_{native,gpu}/{Cargo.toml,src/}`, `native/Cargo.lock`, `three_producer.rs` from GPU to façade, `viewport_producers.rs`, `viewport_renderer.rs`, `canvas_vector.rs`, `native_heap.rs`, `ffi_{three,software}.rs` and tests | W5.1 A reuses the viewport trait and existing C shims |
| M | `src/Ravia.{Gpu,Host,Host.MacOS,Cli,Testing}/`, `tests/Ravia.{Engine,Rendering,Tools,Integration}.Tests/` | W5.1 B reuses renderer selection, creation and error reporting |
| M / D | `src/Ravia.{App,Three,Native.*}/`, remove replacement assets and targets in legacy native Three projects, update `samples/`, templates and `learn/` | W5.1 C supplies migration and app property wiring to the shared writer |
| M | `src/Ravia.Host.{Android.Core,Android,iOS}/*.csproj`, `src/Ravia.*.Android/*.csproj`, `tests/AndroidHostConsumers/verify.py` | W5.1 C migrates mobile producers and updates existing propagation assertions before W6 scheduling |
| M | `tools/{Ravia.NativeInputs.targets,Ravia.IosExports.targets,ravia-native-stamp.py,pack-nuget.sh,verify-nuget*.sh}`, `tools/validation/{native_flavor,engine_probe,inventory,cleanup,keep_*,aot_check}.py` | Coordinator reconciles W5 stamps, payload audits, report readers and registration. Extend existing tools only for real migration needs |
| M | `Makefile`, `tools/validation/{modules.json,boundaries.py,acceptance.py,w6_acceptance.py}`, `tools/validation/tests/{test_planner,test_w6_routing_and_boundaries,test_dx3_native_flavor}.py` | Coordinator registers focused Three checks, replaces dual-configuration expectations and migrates adapter fixtures with A |
| A / M | `tests/SharedData/NativeLibraryIdentity.cs` (add), `tests/Ravia.Engine.Tests/EngineProbeLibraryLoader.cs`, `tests/Ravia.Controls.Rendering.Tests/`, affected test projects and `src/Ravia.App/msbuild/Ravia.Native.SourceBuild.proj` | C verifies normal consumer loading without replacing its resolver or linking test assemblies |
| A / M | `tools/validation/developer_cache.py`, `tools/validation/tests/test_developer_cache.py` (add), `tools/validation/{cleanup.py,tests/test_cleanup.py,tests/test_native_inputs.py}`, `Makefile`, `AGENTS.md`, `doc/build-improvement/rust-cleanup.md` (modify at rollout) | B owns validated storage. Coordinator reuses worktree locks, cleanup and wrapper dispatch, and updates the active contract only with proof |
| A / D conditional | `tests/Ravia.<Feature>.Tests/` or `tests/Ravia.<Feature>.Rendering.Tests/` and superseded originals | Create only on the §5 criteria. Delete old sources with verified replacement |
| M conditional | `RaviaUi.slnx`, `Makefile`, `Directory.Build.*`, `tools/validation/{modules.json,tests-first.slnf,tests-second.slnf,build-tests.proj}` | Single shared writer reconciles registration before verification |
| M conditional | Existing build and runner files in §§7–9 and `tools/validation/tests/` | Extend existing paths only for demonstrated defects or speedups |
| M | `doc/build-improvement/{performance,progress,dx3-evidence,lanes/dx3,milestones/dx3}.md` | Coordinator records evidence, remaining work and release decisions |

**Final tasks.** Each wave uses fresh-context review, then the [integration contract](lanes/dx3.md#integration-contract) and [applicable gates](dx3-evidence.md#gate-matrix). Maintain ≥90% managed SingleHit and per-configuration Rust coverage. Keep non-test files ≤1,000 lines. No rollout without the required evidence.
