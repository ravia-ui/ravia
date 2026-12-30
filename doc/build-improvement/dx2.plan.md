# DX2 implementation plan · Independent layers

**Reviewed 29 December 2026 · DX1.3 is complete (`5d02e1f6`). Implementation can start with W0.** [Roadmap](roadmap.md) · [Checklist](milestones/dx2.md) · [Evidence](dx2-evidence.md) · [Review](dx2.review.md)

**[Canonical Ravia architecture](../02-architecture-and-rendering.md#canonical-ravia-architecture)** · **[Target architecture, execution diagrams and area inventory](dx2-architecture.md)** · Use this reference for every extraction.

**[Implementation schedule · W0–W7](lanes/README.md#wave-schedule)** · Use the waves for launch order and the stages below for technical requirements. W0 verifies the handoff and inventory. W1 starts native rebuild tracking, routing foundations and managed Maps isolation together. W2 can extract geometry once native rebuild tracking is verified, while managed isolation continues. Scheduling and sample proofs remain mandatory before Stage 1 closes in W4.

[Stage 1 · Managed tests](#3-stage-1--make-managed-changes-independently-testable) · [Stage 2 · Native boundaries](#4-stage-2--enforce-the-layer-boundaries) · [Stage 3 · Services and plugins](#5-stage-3--separate-services-and-platform-plugins) · [Activation](#6-prove-the-workflow-before-switching)

## 1. Decisions and scope

| Decision | Choice | Status | Why |
|---|---|---|---|
| Starting point | Close the current DX1.3 session, inventory the actual integrated results and start a fresh DX2 queue. Retire both DX1.4 variants and all later DX1 scheduling. | Accepted | The user replaced the remaining plan. No transfer of unchecked tasks or implied approvals. |
| Layer independence | Apply the [five independence rules](../02-architecture-and-rendering.md#independence-rules) to product boundaries and validation. | Accepted | Using a prerequisite alone cannot select its unit tests. |
| Native shipping | Independent internal Cargo crates behind the existing native library, with existing RID and feature variants | Accepted | Each package can test locally while the app still loads or links the same engine. |
| Validation destination | Focused per edit, affected per task, full gates per integrated revision | Accepted | Only activate after §6. Current contribution rules apply until then. |
| Android | Prove lean source isolation. Preserve the existing NuGet dependency graph and API. | Accepted | Playback-free package restore is outside DX2. |
| Repository | One monorepo, existing package IDs, solutions and compiler syntax. Use test projects grouped by required dependencies. | Provisional | A test project per package would still mix unrelated execution requirements. |
| Compatibility | Preserve the managed API, generator behavior, symbols, target RIDs, feature defaults and static/dynamic linking. | Provisional | No flag day for app owners. |
| Scheduling | One coordinator schedules ready checks from declared prerequisites and resources. Prove overlap on independent projects. Preserve serial execution for unsafe work. | Provisional | Eliminate fixed groups and artificial test ordering. |
| Delivery | Three parallel implementation lanes, independent verification and serial integration under the [wave schedule](lanes/README.md#wave-schedule). | Accepted | Replaces the requirement to finish Stage 1 before native work. Retain the technical prerequisites and full gates. |

Accepted rows record the agreed scope. Provisional rows specify the working implementation and apply unless a reviewed change supersedes them. The [engineering constraints](#8-engineering-constraints-and-review) apply at every step. No public API or ABI changes are authorized.

**Out of scope.** Publishing new native packages, separate repositories, a renderer rewrite, a second public graphics API, remote caches, reuse of gate outputs across runs, new Web functionality, changing allocation limits or lowering coverage. Optimize coverage instrumentation only as a separate measured change if the DX1.3 handoff actually includes it. A future release owns any source-breaking removal of compatibility wrappers.

### Target dependency direction

Start with the [canonical stack](../02-architecture-and-rendering.md#canonical-ravia-architecture) and its [ownership map](dx2-architecture.md#layer-ownership). Follow the [managed](dx2-architecture.md#managed-architecture), [native](dx2-architecture.md#native-architecture) and [plugin](dx2-architecture.md#plugin-boundaries) diagrams. Treat their arrows as dependency directions. Use the separate [execution graph](dx2-architecture.md#execution) for scheduling.

The [managed bindings](../../src/Ravia.Gpu/NativeMethods.cs) consume [arena types](../../src/Ravia/Arena/FramePacket.cs). Keep this direction. OS surfaces and device adapters implement lower-level capabilities. The host that connects them to an app is a composition point. Avoid making a portable component import the OS host or a concrete GPU. A library may use stable upstream types. Running its own tests must never require building its downstream clients.

### Rule for new features

Start with portable domain behavior and tests. Put native access behind a capability owned by the feature or an existing shared contract. Register the platform implementation at the app boundary. A GPU producer may submit a borrowed frame or texture through the existing viewport contract. Lifetime, synchronization, invalidation and error behavior must be explicit. The engine cannot depend on the producer’s domain types. Require a portable fake, an adapter contract test, a real platform smoke test and a consumer that omits the feature.

For example, a camera or map plugin owns stream or tile policy. The graphics backend owns handle validation, import, retirement and composition. Changing a tile source cannot add code to the GPU or require an OS host in the portable suite. Add a shared primitive only when two existing consumers need the same semantics and the ABI review covers its cost.

## 2. Entry and example usage

### Wave coordination

The [lane guide](lanes/README.md) defines owners, shared file reservations, integration order and release evidence. No current gate is relaxed by concurrent development. Keep the validation scheduler in §3 separate from the human and agent work schedule. An integrated wave is the prerequisite for the next launch. Record progress by both step and wave.

- **W0** completes DX2.0, then 1.0. All file moves wait for verified case and coverage accounting.
- **W1–W3** split 1.4 across graph and ownership, runner and boundary enforcement, then verification against the final fixture moves. Apply registration and negative checks to every new owner as it lands. B may prototype 1.5 against synthetic jobs in W3.
- **W1–W4** advance 2.0 → 2.1 → 2.2 → 2.3 → 2.4 alongside the managed work. W4 joins live 1.5 and 1.6 after 1.4 is verified. Record each step separately.
- **W5–W6** split 3.1a and 3.1b across A and B after common preparation. C works on 3.3 and 3.4 against stable hooks. A and B combine 3.2 and its routing after both services pass.
- **W7** applies §6 only after combined verification of all prerequisite waves.

### DX2.0 · Handoff

Confirm the session ended. Capture branch tip, base, integrated revision or exact pending diff, review, gate results, unresolved items and owners. Check the actual Makefile, AGENTS, validation manifest and runner sources. Preserve work in the other checkout. A branch-only command, partial coverage experiment or draft test move has no effect on main. Keep verified functionality, including any independently accepted coverage improvement. Carry failed work as an issue with evidence. Never import the superseded queue when reconciling trackers.

```sh
git status --short --branch
git worktree list
git log -5 --oneline
make help
make affected-plan BASE=HEAD
```

On main the final command previews uncommitted inputs against HEAD only. Record the review base separately. If the DX1.3 runner did not land, use explicit project checks for Stage 1. Implement or reconcile the missing runner behavior in 1.4 using the existing planner. No activation without §6.

**Reconcile the runner explicitly.** Inspect the integrated versions of `tools/validation/{choice,results,runner,coverage}.py`, `build-tests.proj`, both test solution filters and Make recipes. Record whether each is present and which coverage counting mode was verified. Check the actual command, assembly list and outputs for each route. If fixed groups remain, add every moved suite to exactly one group before its first coverage run. A test project built by a wildcard can still be absent from execution. Test that omission deliberately. If these files never land, implement the same checks against the existing solution path.

### Example commands after the named steps land

```sh
# 1.1 — from a clean worktree, selects only the managed Maps test project
make test-lane PROJECT=tests/Ravia.Maps.Tests/Ravia.Maps.Tests.csproj

# 2.1 — the wrapper runs the geometry library tests in a disposable Cargo root
make test-native-layer CRATE=ravia_geometry

# 1.4 onward — use the recorded base of this task
make quick BASE="$TASK_BASE"
make affected BASE="$TASK_BASE"
```

Editing projection must exercise the antimeridian and zoom round trips without an engine build. Editing overlay placement must exercise RTL and auto-flip without building wgpu. An ABI change must instead widen the plan. These examples do not grant permission to skip today's gates.

## 3. Stage 1 · Make managed changes independently testable

W0–W4. The Stage 1 exit applies to the managed and scheduling workstream. Native work proceeds on its own verified prerequisites.

### 1.0 · Inventory and harness

Generate a fresh discovery list per suite and configuration. Store project, namespace, class, method, stable theory row or case identity, source file, required tools/assets and owner. Preserve duplicates as a multiset and record an explicit old-to-new mapping. VSTest IDs can change with assembly names. Compare row data and multiplicities rather than trusting IDs or method counts alone. Record a clean build trace including imported targets, analyzer references, generated source, linked files, native staging, subprocesses, SDKs and outputs. Record wall time as in [the evidence protocol](dx2-evidence.md).

Assign each product input and test case a logical layer, owner, role and configuration. Separate private behavior, shared contracts, platform implementations and composition code even when they share an assembly. Record existing forbidden edges with an owner and removal step. Reject new ones. A route with an unresolved edge cannot claim isolation.

For every [area](dx2-architecture.md#areas), inventory read/write paths, process-global mutations, devices, nested tools, timeouts, cold startup, case durations and CPU/memory demand. Break down samples by app, target, variant and phase. Include standalone fixtures outside the solution. Record data dependencies too. For example, [SVG tests](../../native/ravia_native/src/tests_m5a2.rs#L936) read an M4b font and [Three](../../native/ravia_three/src/loaders/tests_scene.rs) embeds managed fixture files. Declare those inputs and route asset changes to the corresponding tests. Give shared fixtures a single neutral data owner where a package test needs them. Preserve licenses and checksums. Prove a unit run needs no sample build or managed test project. Count the longest dependency chain and time spent waiting for resources.

Before the first move, enumerate expected suites from both the solution and the test tree. Fail on unregistered test projects, missing, duplicate, unexpected, stale or empty reports. Key results by configuration and run ID. Require one fresh reconciled result for each expected suite/configuration, with one canonical coverage report per declared contributing job under 1.5. Compare the union of covered lines per product assembly, normalized by source path and line, alongside the ≥90% gate. Reuse the coverage tool if landed. Otherwise add these checks to the coverage path before migrating anything. Do not silently adopt a different counting mode.

### 1.1 · Maps proof in the real solution

1. Create `tests/Ravia.Maps.Tests/Ravia.Maps.Tests.csproj` and `tests/Ravia.MapLibre.Tests/Ravia.MapLibre.Tests.csproj` from the package setup of [Portable](../../tests/Ravia.Portable.Tests/Ravia.Portable.Tests.csproj). Set `IsTestProject=true`, `RaviaNativeMode=ManagedOnly` and propagate that mode globally from the runner. Reference only Maps in the first project. Reference MapLibre and Maps in the second. Run the first with the MapLibre tree also absent. Allow their portable dependencies, compiler and repo analyzer. Update both branches of `make test-lane` and direct runner invocations to pass `-p:RaviaNativeMode=ManagedOnly` globally for these registered suites, including filtered runs. Preserve Source and Three settings for engine tests. Verify evaluated properties through each project reference. Keep collection serialization and the repository's test GC settings.
2. Move the portable portion of [M5c1MapsProjectionGpxTests](../../tests/Ravia.Tests/M5c1MapsProjectionGpxTests.cs) into Maps.Tests and the three `M5c3*MapLibreTier*NativeTests.cs` classes using fake APIs into MapLibre.Tests. Retain the mixed `DiskAndMemoryTileCaches_HttpRetinaTemplates_MagicGuard_AndProceduralNativeDecode` case, including required helpers, in the engine suite. Keep cases requiring real layout in [M5c2NativeEngineUnitTests](../../tests/Ravia.Tests/M5c2NativeEngineUnitTests.cs) there too. Keep rendering, external frame lifetime, live SDK and Web parity checks. Do not copy test methods. Preserve class and method filters where possible.
3. Add friend access only where necessary. Preserve original friends while integration cases use them. Register both new projects in the full solution, coverage inventory, planner, runner and focus rules. Keep explicit integration edges from Maps to the remaining engine, browser and sample tests. Check the three fake classes for accidental live loader calls.
4. Prove a clean run in a minimal source snapshot with no GPU, host, Testing, native or sample tree, then repeat in the full tree. Compare original discovery and covered line sets. The reference subset had 27 cases at `a2a17475` (15 Maps and 12 fake provider). Recount at handoff. Break longitude wrapping temporarily in the disposable snapshot and prove the expected test turns red.
5. After proving migration equivalence, separate the 12,000-point regression from gap and closed-path assertions in a second diff. Map each old assertion to a new case and verify each with a fault. Select projection alone for focused feedback on a private projection edit. Keep dense stress for simplification edits, affected Maps checks including projection changes, and full integration.

### 1.2 · Runtime and component logic

Create `Ravia.Runtime.Tests` referencing Ravia and Bridge only, with normal analyzers. Start with [arena/UTF-8](../../tests/Ravia.Runtime.Tests/FrameArenaAndUtf8Tests.cs) and [HiDPI](../../tests/Ravia.Runtime.Tests/HiDpiSnapAndStyleTests.cs). Separate any actual GPU calls. Keep the existing Portable suite for host-aware tests. For Controls and Navigation use a managed state suite for pure transitions. Extract recording fakes or assertions into test-only shared source only after a second consumer needs them. Never reference `Ravia.Testing` from the pure suites. Retain end-to-end render tests and exact steady-state zero-byte assertions.

### 1.3a · Isolate expensive prerequisites

First move tests that invoke restore, pack, publish or real apps into `Ravia.Integration.Tests`. Give independently runnable groups separate selectors and fixture requirements. Avoid unconditional references to every app from this project. Declare [M2a](../../tests/Ravia.Tests/LaneAW2BidiRtlBordersTests.cs#L427) and M4b as built fixtures with explicit target paths and matching configurations. Remove the M2a fallback and on-demand build. Audit direct sample references, content and nested build commands in every suite. Remove Debug/Release probing in [the showcase tests](../../tests/Ravia.Tests/LaneCW3aTreeDrawerMenuTests.cs). Avoid guessing from existing bin files.

### 1.3b · Isolate binding generation and database tests

Move M6b bindgen to `Ravia.Rust.Tests`, including crate metadata, generation and formatting prerequisites. Move the generated-file checks in [fmt and fmt-check](../../Makefile#L215), `prep.bindings-tests`, `fmt.managed.depends_for` and the test suite’s tool requirements together. Leave the sample generation path intact. Remove Rust imports from the large assembly only when its last consumer moves. Prove a cold formatting run regenerates bindings for the new owner with old outputs absent. Prove a non-Rust test no longer builds the fixture.

For SQLite, isolate generator tests and database tests with their actual native database dependency. Preserve [the combined query/render test](../../tests/Ravia.Tests/LaneDW4cSqliteTests.cs) in the engine suite. Classify CLI, diagnostics, media, services, A2UI, Fx and Three by observed build requirements. Split each independently only when a trial removes a dependency or shortens the critical path. Keep the original aggregate solution. Keep allocation-sensitive and global-state classes serial. Keep CPU-heavy exhaustive cases selectable independently and account for nested parallel loops in 1.5.

### 1.4 · Routing and enforcement

Extend [modules.json](../../tools/validation/modules.json), [graph.py](../../tools/validation/graph.py) and [planner.py](../../tools/validation/planner.py). Model owner, allowed dependencies, quick suite, task checks, integration consumers, native mode and fixtures. Compare against evaluated references and observed commands in integration. Reject forbidden transitive dependencies even through a helper or an imported target. Add fixtures for analyzer-only edges, linked Android sources, conditional RID/feature dependencies, generated code, deleted inputs, renames and untracked files.

#### Separate impact from build prerequisites

1. **Declare the relationships.** Extend the existing manifest and graph with the owning layer, private and shared inputs, allowed dependencies, explicit sibling edges, producer and consumer relationships, case owners and applicable target variants. Include generated and linked inputs, test readers, package assets, subprocesses and feature flags. Record the owner of each cross-layer check and the behavior it protects. Keep build dependencies separate from reasons to run tests.
2. **Select tests first.** For a proven private edit, select the owner's focused cases. For an affected task follow actual impact from changed inputs to consumers, including relevant adapter and compatibility checks. A shared assembly reference alone cannot select every case in it. Expand a changed contract to its producers, implementations and consumers. Take the union for mixed edits. A shared prerequisite alone never connects sibling suites.
3. **Resolve builds second.** Walk from selected jobs to their required inputs. Reuse verified compatible artifacts where permitted by 1.5 or build missing ones. Never feed this prerequisite closure back into the affected set. In particular, do not convert an unchanged prerequisite into a changed input because it compiled. Keep native gate artifacts private to the run.
4. **Explain each check.** Report the changed input, owner, impact path, selected case or suite, configuration and reason separately from build-only inputs and deferred integration checks. A render test owned by Controls may exercise the GPU. Its use of GPU cannot justify GPU unit tests. A sample or shared test assembly must not silently expand a narrow selection through an unfiltered invocation.
5. **Enforce both bounds.** Before running the planner, define required and forbidden case sets in independent fixtures. Compare the plan and actual executed identities, including children, against those sets. Reject both a missing test and an unjustified extra test. If evidence is insufficient, report the reason and require wider validation. An explicit full fallback cannot pass an independence fixture. Never discard an unexpected test to make the comparison pass.

#### Permanent boundary check

Add `make check-boundaries` to [the CI prerequisites](../../Makefile#L486) in 1.4. Run the boundary checker and fast planner fixtures, including an independent expected selection for a known private edit. Use the existing gate's workspace and evaluated build evidence where needed. Never recurse into another gate. In the integration run reconcile actual builds, imports, subprocesses and test reports against the manifest before success. Keep `make baseline-test` for the whole validation tooling suite. Prove a forbidden transitive edge or unjustified test makes the standard gate fail even if every product test passes. An integration run itself still executes full validation.

Keep [existing manifest coverage checks](../../tools/validation/tests/test_planner.py) for exact file ownership and unresolved inputs. Register each new project and crate in the same diff as its creation. Replace any closest-suite heuristic that infers test ownership from what a command builds. For a combined product and test edit, take the union of both obligations. A changed test cannot substitute for the product's required cases.

#### Runner integration

Reuse DX1.3's runner if present. Otherwise add `tools/validation/runner.py` and the Make wrappers. Plan once against an explicit base, fingerprint inputs before and after, sanitize check-narrowing environment variables, execute prerequisites in dependency order, capture logs and fresh per-suite results, require every filter term to match, and report omitted checks. An interrupted, incomplete, stale, skipped, empty or unknown result cannot count as success. On no changes report that nothing was checked. On unresolvable inputs name full CI and all applicable extras. Keep full validation active.

### 1.5 · Schedule independent checks

1. Under the existing worktree lock, translate 1.4's selected checks into build, fixture, test and reporting jobs. Preserve full scope at integration. For every job require an ID, exact inputs and dependencies, configuration, expected evidence, output paths, resource requirements, timeout and cleanup owner. Detect cycles, missing prerequisites and undeclared writers before execution. A module or source file is never a worker limit.
2. Build each compatible prerequisite once per run. Key it by source and toolchain fingerprints, project, configuration, target framework, RID, features, native mode and build properties. Differentiate instrumented, ordinary and published outputs. Use project-specific builds when a whole solution would reintroduce unrelated dependencies. Run selected managed tests with `--no-build --no-restore` against their own outputs. Detect forbidden nested builds. A job becomes ready when its actual inputs are verified. No global barrier between build and test or between unrelated suites.
3. Start with one worker as reference, then two workers. Compare three under the same conditions. Bound total cores, memory and nested build workers. Prioritize quick feedback for edits and the longest remaining dependency chain for larger runs. Keep unknown jobs exclusive. Reserve conflicting paths, devices and shared writers before launching work. Use private temp, logs, result roots, writable assemblies, ports and fixture trees. Keep process-wide state and allocation-sensitive classes serialized within isolated processes. A worktree lock covers only its checkout. For shared hardware, require a machine-wide device reservation across participating checkouts or an isolated executor. Participating heavy jobs must yield to exclusive host reservations for measured performance. Use an isolated executor when other load cannot be controlled. Never run competing top-level Make gates in one checkout.
4. Maintain disjoint case inventories including theory rows. Start with whole projects. Use a filtered subset for local feedback. If a later split runs multiple parts of one suite concurrently, require private instrumented copies, one fresh canonical report per expected part and exact union reconciliation before producing the suite result. Exclude TRX attachment mirrors. Missing, stale, unexpected or duplicate results fail. Keep the existing line-count mode, coverage thresholds and separate Rust configurations. Preserve the suite, fully qualified method, row identity and multiplicity through reporting. A set of method names loses theory rows. Test two distinct rows sharing one method and a duplicate replacing a missing row with the same total count.
5. On prerequisite failure block dependents. On timeout, cancellation or changed inputs stop dispatch, terminate and reap child processes, drain workers before cleanup, and invalidate incomplete evidence. Fall back to the sequential reference on unproven scheduling paths. A failed check remains a failure.
6. Prove real overlap across Maps, fake providers and runtime first. Then demonstrate a fourth independent project can start while a slow job runs, a real dependent waits and two jobs with a shared writer never overlap.
7. Configure four slots for a deterministic harness. Hold four independent test processes at a barrier with a timeout. Verify all four reached it concurrently, a fifth waits for capacity, and a dependent starts only after its producer succeeds. Release a slot and verify immediate admission. Repeat contention from two checkouts against the same device and host reservation. Treat four as a test setting only.
8. Include mixed compiler, control, packaging and sample jobs as available. Register each later native and platform extraction under the same contract. Compare equivalent serial and concurrent inputs, complete case multisets, per-product lines, exit status, peak resources, wait time and wall time. Require repeated improvement before enabling overlap for a job class.

### 1.6 · Separate sample builds and measurement

1. Expand [the existing sample selectors](../../tools/validation/modules.json) by app, target, configuration and variant. Trace shared libraries, generated code, assets, bindgen, native outputs and child tools. Distinguish M2a from M2a2. Resolve a fixture by its exact build key and digest. A missing or mismatched fixture must block its consumer.
2. Pilot two independent desktop apps. Build shared compatible inputs once where the toolchain permits. Separate restore, build, publish/link, artifact verification, warm-up and measured execution. Keep AOT linking per app. Prove all intermediate paths, including shared projects and native staging, are isolated or exclusively reserved before overlapping publishers. Cap the pilot at two publishers and record peak memory. Retain sequential publishing where isolation or benefit is unproven.
3. Use a quiet host for warm-up and timed smoke together. Drain competing jobs first, preserve the existing timing-only retry and record both attempts per sample. Keep M14 and M16 software variants, in-app verification and package checks. Preserve all desktop apps and applicable mobile, Web and real device checks at integration. Audit mobile Release-directory cleanup before permitting concurrent publishing. Never share a mutable retry log or a device.
4. Demonstrate a one-sample selection, shared fixture invalidation across consumers, a wrong-configuration failure and safe shutdown during publish. Compare full serial and scheduled app inventories, checks, timing attempts and outputs. No sample may disappear because its test helper moved.

### Stage 1 file tree and reuse

A = add if absent, M = modify, D = remove only the named obsolete input after migration. Each step is its own reversible diff.

| Step | A | M | D |
|---|---|---|---|
| 1.0 | `tools/validation/inventory.py`, `tests/test_inventory.py` under that tool | Existing reporting and coverage collector if present | — |
| 1.1–1.3 | Named test directories under `tests/` with same-name csproj, moved cases and collection policy | `RaviaUi.slnx`, remaining test projects, affected friend lists, `Makefile`, manifest and suite discovery | Original copies of moved cases, obsolete fixture hooks after proof |
| 1.4 | `tools/validation/boundaries.py`, `tools/validation/tests/test_boundaries.py`, missing runner files | Planner, graph, manifest, Make targets, `tools/validation/tests/test_planner.py`, case inventory | Redundant routing rules only after comparison |
| 1.5 | `tools/validation/scheduler.py`, `tools/validation/tests/test_scheduler.py` | Reuse runner, manifest, process tracking, cleanup, coverage, Make targets and tooling tests. Update any inherited `choice.py`, `results.py`, `build-tests.proj` and `tests-*.slnf` | Fixed grouping only after equivalence |
| 1.6 | `tools/validation/tests/test_samples.py` | Sample selectors, fixture tests, runner, `Makefile`, `tools/validation/smoke.py`, `tools/aot-check-mobile.sh` where necessary | Implicit builds and stale fixture probes |

**Exit.** The [selection fixtures](#independence-acceptance-cases) for migrated areas reject forbidden retests on cold and warm runs. Independent jobs overlap in recorded timestamps. Conflicting jobs serialize. All sample and test results reconcile with serial runs. Clean managed tests work without unrelated outputs. A known bad change fails its owning suite. Per-project coverage, case mapping and selection evidence are reconciled. A second checkout can reproduce the result with normal SDK/package caches.

## 4. Stage 2 · Enforce the layer boundaries

W1–W4. Start 2.0 on the verified W0 base. Before 2.1 require 2.0 and the W1 owner schema. Integrate the native test command with B’s W2 result parser, including the empty-run control. No scheduler dependency is needed for these single-package checks.

### 2.0 · Protect rebuilds before moving files

Introduce a shared in-repo Rust input list for desktop, Three, Android and iOS. The [desktop source target](../../src/Ravia.App/msbuild/Ravia.Native.SourceBuild.proj) and [Three](../../src/Ravia.Three/Ravia.Three.csproj) enumerate specific crate paths. Missing a new directory can silently leave an old library.

Use workspace members, manifests, lockfile, build scripts, shader/asset inputs and declared vendored patches. Include new untracked source inputs inside owned roots. Compare the resolved per-target Cargo dependency graph and compiler invocations with [the planning graph](../../tools/validation/graph.py#L476). Cover optional dependency forwarding such as `ravia_gpu/three`, default and disabled features, build dependencies and target-specific entries. A new forwarded edge missing from impact selection must fail the graph fixture. Exclude target trees. Include additions and deletions via a stable content stamp that changes only with tracked inputs, including relative names. Keep separate configuration, target and feature identities.

Verify every affected consumer invalidates on an edit confined to a new crate. Test a preserved-mtime content edit and deletion through both MSBuild and Cargo. Require changed compiled behavior in a probe, since invoking Cargo alone can still leave a stale binary. On stamp mismatch invalidate the affected Cargo build units or choose a fresh target root within the managed run. A no-op keeps the stamp and eligible outputs stable. Preserve NuGet mode where repo inputs are absent.

### 2.1 · Geometry

In [the workspace](../../native/Cargo.toml) add unpublished `ravia_geometry` with no normal dependencies. Move [LayoutBox](../../native/ravia_geometry/src/lib.rs#L16) and [overlay.rs](../../native/ravia_geometry/src/overlay.rs) once. Re-export through `ravia_native::abi` and `ravia_native::overlay`. Repair Rustdoc links and private module visibility. Keep placement constants and the function below. Copy no definitions. Retain the full RTL/portal scene in the façade's tests.

```rust
pub fn place_overlay_box(anchor: LayoutBox, overlay_w: f32, overlay_h: f32,
    viewport_w: f32, viewport_h: f32, placement: u8, offset_px: i16,
    is_rtl: bool) -> (f32, f32)
```

Add the `test-native-layer` Make target to the managed gate wrapper. Validate CRATE against the workspace's approved library names. Run `cargo test --locked --manifest-path native/Cargo.toml -p <crate> --lib` inside that run. Require nonzero cases and no ignored failures. Verify actual compiler inputs. A package test can resolve workspace metadata, but must not build the parent engine. Add the new crates to coverage, lint and impact selection. The existing managed cleanup wrapper excludes Windows. Initially return a clear unsupported result and require the existing full validation path on Windows for this new command until isolation, locking and cleanup are tested there. Never report that as a package pass.

Register `make test-native-layer` and its Cargo invocation as test-producing commands in the runner’s result parser. Require package, feature set, target, executed test identities and a matching test-binary summary from the same run. Compare with discovery for that configuration. Test zero cases, a truncated log, a wrong crate with passing tests, skipped cases and a successful command that produced no test evidence. None can count as a package pass.

Maintain an explicit package × feature inventory. Run workspace coverage and lint for default, and enumerate all enabled production crates in each variant. In particular use `ravia_native/three`, `ravia_gpu/three` once extracted, and `ravia_three` plus the enabled shared packages in the Three pass. Update Make recipes and manifests together.

Compare actual instrumented source paths and enabled features against the inventory, including the moved Three producer. Test a deliberately broken Three-only branch. Retain the no-software build and lint, and independent ≥90% coverage thresholds for the existing Rust coverage configurations. For overlay placement select geometry locally, then affected layout and engine consumers. When snapping moves in 3.2, register its distinct paint and renderer consumers before retiring the old edges. Unknown new crates widen to full validation.

### 2.2 · Frame data

**Rendering Contracts, 2.1–2.4.** Register geometry, packet layouts and validation, texture and viewport handles, ownership and synchronization rules, and the 2.3 metrics interfaces as contract inputs. Pair each with its managed and native producers, consumers and parity tests. Distinguish the metric interface from the solver implementation and a texture handle from the GPU resource behind it. Reject imports of concrete renderers, OS APIs or feature policy into portable definitions. Test a private solver edit and a contract edit separately.

Introduce unpublished `ravia_frame` over geometry. Move the mutually referring `abi*.rs` packet declarations, validation helpers and matching compile-time assertions together where necessary. Keep C exports and opaque context ownership in the outer crate. Audit `pub(crate)`, tests and inline methods in every moved file. Move tests that construct `RaviaContext` in `abi_m5a.rs` and `abi_m7a.rs` back to the façade. Never add a development dependency from frame to engine. Re-export previous Rust module paths. Preserve the authoritative validation path for raw pointers, slice counts, alignment, ranges and aliases before handing out a borrowed packet.

Pin `#[repr(C)] LayoutBox` at 24 bytes, alignment 4, six f32 values at offsets 0, 4, 8, 12, 16, 20. Compare every moved type, handle, flag and enum against [managed ABI tests](../../tests/Ravia.Tests/AbiLayoutParityTests.cs), plus the symbol set for each platform and flavor. Keep the existing binding and exported entry point unchanged.

```text
C#   internal static partial RaviaStatus LayoutCompute(nint context, FramePacket* packet)
Rust pub unsafe extern "C" fn ravia_layout_compute(
         ctx: *mut RaviaContext, packet: *const FramePacket) -> RaviaStatus
```

### 2.3 · Independent layout

First change the dependencies within [layout.rs](../../native/ravia_native/src/layout.rs) and [layout_cache.rs](../../native/ravia_native/src/layout_cache.rs). Then move the solver, RTL/grid rules, node measurement and cache to `ravia_layout` over Taffy, frame and geometry. Keep a reusable `LayoutState` separate from `GlyphAtlas` and `ImageStagingStore`. The façade retains `RaviaContext::compute_layout(&mut self, packet: &mut ValidatedFramePacket<'_>) -> Result<(), RaviaStatus>`, the context identity, solve counter and accessors. Use disjoint field borrows, generic static dispatch and preallocated storage.

Proposed internal Rust contracts follow. Move the existing borrowed `ExtTextRequest` data shape into frame and re-export it. Preserve all fields. The provider chooses the original simple or extended path, including the rich-text override.

```rust
pub trait ImageMetrics {
    fn natural_dimensions(&self, handle: RaviaImageHandle) -> Option<(u32, u32)>;
}
pub trait TextMetrics {
    fn measure(&mut self, text: &str, request: ExtTextRequest<'_>,
               rich: bool, min_content: bool) -> (f32, f32);
}
// LayoutState
pub fn solve<T: TextMetrics, I: ImageMetrics>(&mut self,
    packet: &mut ValidatedFramePacket<'_>, text: &mut T, images: &I)
    -> Result<(), RaviaStatus>
```

Use façade-owned borrowed adapters so neither concrete service imports the solver. Request retains spans, wrapping, scale, direction, alignment, available width and typography. Route both cache lookup and storage through the same image metadata interface. Preserve image generation invalidation, text/font invalidation, failed-solve invalidation and visual-only reuse. Test with deterministic metrics first, then compare the same packet corpus using real fonts, rich text, RTL, zoom, fractional DPI, overlays, stale handles and empty frames. Require identical boxes and cache decisions. Instrument native scratch growth after warmup and managed zero-byte deltas.

### 2.4 · Narrow engine validation

Add a small managed ABI/engine consumer project referencing only Ravia and GPU plus required test tooling. Start with packet and headless tests, keep real OS cases separate. Use the existing Source mode by default.

For a compatible desktop dynamic engine test, build that consumer once in a private run, stage its exact matching native output in a fresh directory, start a new process and verify the loaded path and artifact digest. A second private Rust edit can rebuild, restage and re-run the same managed binary inside the run.

Record OS, architecture, toolchain, ABI, features, configuration, consumer input digest and native source revision. Reject stale or mismatched identities. Rebuild consumers when contracts or bindings change. No library swaps inside a live process, no cross-gate reuse, and always relink static AOT. Treat this as a test optimization only.

### Stage 2 file tree and reuse

| Step | A | M | D |
|---|---|---|---|
| 2.0 | `tools/Ravia.NativeInputs.targets`, stamp helper and validation tests | Desktop source project, Three, iOS and Android host csproj, manifest, Make and graph | Duplicated input lists after parity |
| 2.1 | `native/ravia_geometry/{Cargo.toml,src/{lib,overlay,tests}.rs}` | Workspace manifest/lock, native manifest, ABI, lib, `tests.rs`, `tests_m7a2.rs`, validation catalog, Make, result parser and runner tests | Old overlay implementation |
| 2.2 | `native/ravia_frame/{Cargo.toml,src/lib.rs,src/abi*.rs}` | Native exports, parity tests and 2.0 registrations | Moved declarations at original sites |
| 2.3 | `native/ravia_layout/{Cargo.toml,src/{lib,metrics,cache,direction,measure,tests}.rs}` | Native context, atlas request definition, façade measurement adapters, 2.0 registrations | Old private solver/cache modules once migrated |
| 2.4 | `tests/Ravia.Engine.Tests/`, `tools/validation/engine_probe.py` and tests | Solution, GPU friend list, checks, coverage and stage wrapper | Duplicate test copies |

**Exit.** Geometry compiles alone. Frame has no layout or renderer dependency. Solver tests build without glyph rasterization, image codecs, wgpu, .NET or a platform host. Real consumer tests exercise the rebuilt engine with the same ABI. A change to a new Rust file reaches every relevant native build configuration.

## 5. Stage 3 · Separate services and platform plugins

W5–W6. In the serial W5 preparation, freeze borrowed interfaces, isolate the custom font registration path below using the existing implementation, assign framework links and verify the common revision. Only then branch A and B for the service moves. The coordinator supplies shared manifest, registration and façade changes. C can work on Android independently against those stable contracts. Repeat cross-service tests after combining the branches.

### 3.1a · Images

Extract unpublished `ravia_images` over frame. Move decode, encode, compressed and animated image processing, SVG and CPU image staging. Keep GPU residency in the renderer. Pass OS decode capability into the image service or move its leaf implementation alongside that service if it has no renderer imports. Preserve subsampling, errors, generation checks, memory caps and purge. Test against pure fixtures before exercising native OS paths.

**Shared custom fonts.** Before moving SVG in 3.1a, replace both [font registration callbacks](../../native/ravia_native/src/ffi_m5a.rs#L23) into [SVG rasterization](../../native/ravia_images/src/svg_raster.rs#L47). Return the successful family ID and a shared reference to the same immutable bytes or mapping to a façade registration helper. Route the in-memory and file paths from [the font FFI](../../native/ravia_native/src/ffi_m5a.rs) through it. The façade mirrors successful registrations to Images. Failed loads must leave the mirror untouched. Preserve deduplication across contexts, epoch invalidation and explicit global clearing. Clearing one atlas must leave other contexts usable. Run [the two-context test](../../native/ravia_native/src/tests_m5a2.rs#L933) through the helper, with both registration paths. Verify Images independently in 3.1a. Once Text exists in 3.1b require both packages to build without either importing the other.

### 3.1b · Typography

Extract `ravia_text` over frame. Move atlas, shaping, icon and font code together where inherent Rust impls require it. Keep system-font access isolated from deterministic test fonts. Replace cross-crate field access with narrowly documented methods. Retain existing shaping and min-content behavior, font fallback, caret selection, bounded caches and physical subpixel bins. Run each package's tests with no GPU crate. Test context destruction, font replacement and background purge through the façade.

**Platform linkage for 3.1a and 3.1b.** Use the [W5 preparation audit](dx2-evidence.md#w5-shared-preparation) of the former `native/ravia_native/build.rs` before either service moves. Put target-gated link declarations in the crate that uses each symbol, including ImageIO/CoreGraphics for image decoding, CoreText for fonts, CoreFoundation where used and CoreVideo, IOSurface and objc at their actual owners. Avoid duplicate linkage. A standalone test cannot rely on its downstream façade to provide frameworks. Require separate macOS package test links, the final iOS static AOT link and checks for unexpected or missing libraries.

### 3.2 · Graphics and OS implementations

**Platform Abstractions, 3.1–3.3.** Classify the existing [platform dispatch](../../native/ravia_native/src/platform/mod.rs) and managed Bridge and host hooks by capability. Separate portable descriptors and requests from OS handle access, surface creation, font lookup and image decoding. Keep GPU-specific types inside renderer-owned adapters. Preserve target-gated implementations and static dispatch on hot paths. Verify portable capability tests with fakes and no OS SDK imports in the portable definitions. Pair them with real per-target tests. Select both Apple targets for shared Apple code, and only the applicable target for a proven private implementation. Audit imports, compile inputs and link directives, including sibling OS paths.

Inventory every reverse reference from `gpu/`, `software/` and `platform/` to the context and FFI. First introduce borrowed render inputs containing the validated packet, prepared boxes, atlas and image access and cache generation. Keep layout orchestration, context lifetimes and error translation outside the backends.

Move `paint_common.rs` and the shared `gpu/transform.rs` operations into `ravia_paint` over frame and geometry. Move `PhysicalRect`, `snap_edge`, `snap_rect` and `snap_hairline` into geometry and `resolve_node_rtl` into frame, preserving re-exports. Keep the Taffy-dependent direction propagation with layout. Replace every `software/` import of GPU transforms or the concrete context. Enforce that software test compilation excludes both `wgpu` and `ravia_gpu`. Separate `ravia_gpu` from `ravia_software`. Keep Metal/Vulkan-specific handle operations and unsafe HAL calls behind target-gated modules in the GPU crate. Preserve Three as an opt-in dependency with no cycle.

**Renderer dependencies.** Both renderers may depend on Text and Images for concrete borrowed glyph, shaping and staging types, as well as Paint and Frame. See [GPU text](../../native/ravia_native/src/gpu/emit_m5a.rs) and [software caching](../../native/ravia_native/src/software/image_cache.rs). Use narrow borrowed inputs without cloning caches. Neither service may depend on either renderer. Keep Paint free of both services and both renderers. Test the service-to-renderer impact paths in each enabled configuration.

**Three attachment.** [The producer](../../native/ravia_native/src/gpu/three_producer.rs#L106) currently resolves the raw handle through [the façade](../../native/ravia_native/src/ffi_three.rs#L34). Keep validation and handle resolution in the façade. Pass an owned `Arc<ThreeRendererShared>` into GPU producer creation. Keep the shared renderer type and exclusive claim in GPU. Preserve invalid-handle errors, disabled-feature behavior, failed-attachment cleanup, duplicate rejection, detach and rendering after C handle destruction. Test the GPU package with Three enabled and no façade compilation. Retain the façade's direct optional Three dependency for existing exports.

**Software exclusion.** Update [the opt-out gate](../../Makefile#L395) and [the staging test](../../tests/Ravia.Integration.Tests/LaneEM9IsolatedBuildsAndNativeModesTests.cs#L1157) in the extraction diff. Their legacy symbol patterns only recognize the old module. Check the new package's presence in enabled builds and absence in disabled builds using the actual target graph and compiled artifacts. Keep the exported unsupported-mode stubs. Check enabled → disabled → enabled restaging in one output directory and reject a deliberately leaked implementation. Include the desktop default and opt-out, mobile default and explicit mobile software variant.

Keep [native_heap.rs](../../native/ravia_native/src/native_heap.rs) and its single post-compile signal with the GPU code. Ensure default and Three compilation still trigger one release after compilation and preserve the Android pressure path. The façade forwards existing features. Apply the package and feature coverage inventory from 2.1 to the moved modules.

Test software without a GPU, then headless submission, external surface retirement, device loss, swapchain recovery and real supported platform hosts. Compare outputs and resource bounds for default, Three, software opt-out and mobile. No mandatory CPU pixel readbacks.

### 3.3 · Android video

Preserve [AndroidAppBuilderExtensions.UseAndroidVideo](../../src/Ravia.Host.Android/AndroidAppBuilderExtensions.cs#L45), `AndroidRaviaVideo.CreateDefaultFactory(Context)`, existing namespaces and generated startup. First inventory public type ownership, [host surface interfaces](../../src/Ravia.Host.Android.Core/AndroidNativeHostBackend.cs), the secure underlay, frame-converter helpers and linked Android test files.

Split a minimal host implementation into `Ravia.Host.Android.Core` and the player, conversion and registration into `Ravia.Video.Android` over Core and Video. Avoid a dependency from Core back to either Video or the compatibility assembly. Leave the existing host assembly as the compatibility entry point over both, with type forwarding and delegating methods where needed.

Keep the original static extension class in one assembly to avoid ambiguity. Put generic hooks and non-video logic in Core under distinct internal helpers.

Use existing factory injection and generated registration. Maintain one owner of native imports and AAR staging. Include the support assemblies as private build projects with explicit compile/runtime assets in the existing package, and preserve its dependency on Video. Keep [Ravia.App.nuspec](../../src/Ravia.App/Ravia.App.nuspec) pointing at the compatibility host. Do not publish independent support packages. Update path and dependency checks in `LaneDW3cRaviaViewAndZeroGcTests` and `LaneDW4bNativeViewAdapterTests` to cover all new owners. Audit source-linked tests, friend assemblies, CLI and CNG paths.

Verify two distinct consumers. First, a minimal source fixture explicitly referencing Core alone must exclude Video, Video.Android and the compatibility host from its resolved project graph, `project.assets.json` and packaged output. Second, restore the original host and App from a clean feed, compare dependency metadata and public symbols with the previous package, run a precompiled consumer against the new assemblies, then publish the updated source consumer. Check synthetic YUV, hardware playback, lifecycle and secure underlay on device. The legacy package is expected to restore Video. If forwarding or static extension ownership cannot preserve compatibility, stop this extraction and retain the working façade.

### 3.4 · Maps and Web

Keep [IGpuViewport integration](../../src/Ravia.MapLibre/MapLibreViewportBridge.cs) and platform texture imports generic. Preserve the Maps domain and [Web adapter registration](../../src/Ravia.MapLibre.Web/RaviaMapLibreWebExtensions.cs). Audit the existing builder, differ and adapter ownership first. `WebTreeBuilder.MapView` already receives a caller-supplied hash and the differ compares hash and payload like Canvas. Keep those comparisons. Only move a concrete instance of camera, marker or provider policy found outside the registered adapter. If none exists, deliver boundary tests and document the remaining wire types. Avoid a new comparison hook.

Preserve the public MapView style identity, `WebNodeKind.MapView = 14`, `WebDomPatchOp.SyncMap = 8` and existing payload compatibility. Keep legacy decoding and forwarding in Web. Test an app with no map registration, then marker updates, disposal, stale events, stationary redraw and Web/native parity with the adapter. Keep live provider tests separate from fakes. No new JS interop in portable views.

### Stage 3 file tree and reuse

| Step | A | M | D |
|---|---|---|---|
| 3.1–3.2 | `native/ravia_{images,text,paint,gpu,software}/`, each with Cargo.toml, src/lib.rs, focused modules and tests | Workspace, façade Cargo features, context, FFI files, font and SVG registration, viewport producers, Make opt-out check, staging tests, input lists, catalog and native coverage | Moved implementations after compatibility re-exports |
| 3.3 | `src/Ravia.Host.Android.Core/`, `src/Ravia.Video.Android/`, lean and legacy fixtures | Host project and adapters, App build targets and nuspec, Android solution, sample M10 Android, linked tests, package verification and Learn | Old implementation bodies only |
| 3.4 | Adapter comparison tests and no-registration consumer fixture | Web and parity tests, builder/differ/registries only for a proven leak | Only verified duplicate policy |

**Reversal.** Keep one rollback point per image, text, backend, Android and Web change. Restore old module paths, original package assets and previous routing together if any old consumer fails. Keep the failing consumer as a regression test.

**Exit.** Independent package tests pass with their forbidden dependencies absent. Applications with and without plugins, previous public consumers and full device/renderer checks pass. No extra shipped native library, breaking public move or runtime reflection.

## 6. Prove the workflow before switching

Compare the new workflow with existing gates on matched inputs as soon as the first slice lands. Re-run affected comparisons after routing, runner, build inputs or case ownership changes. Preserve [Rust cleanup](rust-cleanup.md). Focused feedback may use existing managed outputs. Gates must own their native outputs and clear them on every exit. Never share coverage hits.

| Event | First feedback | Affected task | Integration |
|---|---|---|---|
| Projection or plugin logic | Managed feature tests | Complete feature suite and directly impacted adapter/contract checks | Render, browser and relevant sample checks |
| Private overlay placement | Geometry | Geometry, affected layout and real engine parity | All relevant native configurations and apps |
| Shared pixel snapping after 3.2 | Geometry edge and hairline cases | Affected layout, paint, GPU and software checks | Real platform pixel parity and relevant apps |
| Private backend change | Backend unit or headless tests | Backend, actual renderer consumer, surface contracts and applicable platform | GPU/software comparison and AOT |
| Public or uncertain contract, package inputs, generator or global build rules | Show scope immediately | Widen to all possible consumers or require full validation | Full solution and all applicable extras |

Keep a conservative classification. A project path alone cannot prove that a change is private. For each reduced route declare explicit allowed implementation files, contract inputs and corresponding integration cases. A mixed change uses the union. Unclassified files, missing baseline, tool failure, stale results or incomplete coverage of inputs prevent a reduced pass.

### Independence acceptance cases

Run these as planner fixtures at 1.4 and as execution checks when each owner lands. For every private case compare a cold run needing prerequisites with a warm run using eligible artifacts. Hold source and rules constant. The same test cases must run in both. The exclusions below apply to focused and affected routes for that specific edit. They never remove full integration checks.

| Isolated edit | First feedback | Additional affected checks | Forbidden solely because of dependency use |
|---|---|---|---|
| M0 app-only behavior | M0 check | Its declared consumers and applicable app verification | Framework unit suites and unrelated samples |
| RadioButton state | Control-state cases | Affected control consumers and interaction checks | Runtime, GPU, OS, Maps, Three and Video unit suites |
| Map projection | Projection cases | Maps including dense stress and affected adapters | Runtime, GPU, platform and sibling feature unit suites |
| Android video adapter | Adapter behavior | Relevant host registration and playback checks | Unrelated device plugins, core unit suite and Apple playback |
| Private runtime state | Owning runtime cases | Affected components and frame consumers | Independent native layout and backend unit suites |
| Typography implementation | Shaping or atlas cases | Metrics and rendering consumers | Unrelated image, device and plugin unit suites |
| Private macOS surface handling | macOS surface cases | Applicable Metal and host integration | iOS-only, DX12 and Vulkan unit suites |
| Shared packet or platform capability contract | Contract checks | All applicable producers, implementations and consumers, or full fallback | No private shortcut based only on file location |

**Paired changes in the same file.** In disposable copies of [RadioButton.cs](../../src/Ravia.Controls/Inputs/RadioButton.cs), first extract the existing disabled-state expression in `OnParametersSet` into a private helper without changing its value. Separately rename the public `Disabled` parameter and require generated markup and consumer compatibility checks. In [WebMercatorProjection.cs](../../src/Ravia.Maps/WebMercatorProjection.cs), first rename the local `wrapped` in `NormalizeLongitude`. Separately change the public `DefaultTileSize` constant from 256 to 512 and require recompilation of consumers that inline it. Use independent base copies for each edit. The private pair must stay scoped. The public pair must expand to consumers or require full validation. Compare changed declarations, attributes, constants and default arguments alongside the reviewed private scope. An unchanged signature alone cannot establish unchanged behavior.

**Shared geometry.** Inject incorrect fractional rounding in `snap_rect` after 3.2. Require the planner to reach [paint](../../native/ravia_native/src/paint_common.rs), [GPU transforms](../../native/ravia_native/src/gpu/transform.rs) and [software damage](../../native/ravia_native/src/software/damage.rs) at their new owners. Require a failing pixel comparison and a green restored run. An overlay-only change must not select these suites solely because snapping shares its crate.

For the first three rows freeze expected cases before evaluating the planner. Deliberately attach runtime unit tests to the M0 build, select the whole engine suite for a projection edit, introduce a sibling feature through a helper and drop an affected consumer. Each must fail the corresponding boundary or routing check. A filter that silently runs an entire assembly must also fail the execution comparison.

### Coverage of the complete inventory

Before V1 reconcile the current manifest with source discovery, the solution, Cargo variants, compiler tools, standalone fixtures, apps and platform checks. For each row of [the area inventory](dx2-architecture.md#areas), enumerate the real owners and their private routes, integration-only responsibilities or justified full-only scope. A row is complete only with evidence for every applicable variant. A serial job can still be independently selectable. A full fallback cannot establish independence for a promised private route. Record unproven platforms as outstanding. An unclassified owner, missing mandatory route or unexplained fallback blocks activation.

### Verification before activation

Use at least one passing and one deliberately broken change per covered route in a disposable copy. Pair selected and full results on identical inputs. Cover Maps, runtime, control, SQLite/generator, geometry, layout, text/image, GPU/software, Three, Android video, Web map and global change.

Record mismatches, including broader-only failures. A failure classified as integration-only must be explicitly outstanding before validation, with proof the integration gate catches it.

Require zero unexplained misses, zero unjustified extra tests on reduced routes, no stale passes, complete fresh reports, reproducible cleanup and two consecutive green full runs on the final candidate. Rehearse restoring full checks after a missed edge. Report timing targets separately from correctness.

### Switch as one reviewed change

In W7 B proposes the policy diff. The coordinator applies it to `AGENTS.md`, `CONTRIBUTING.md`, root README, product lane instructions, Make help and every conflicting review/handoff skill together. State in those edits that existing gates apply until V3 confirms activation. Follow the [serial integration rules](../roadmap/lanes/README.md#4-serial-merge-gate-run-one-completed-lane-at-a-time-on-main) with approval. Run V2 twice on the actual final merge revision on main, including all policy changes. Branch runs cannot stand in for these runs.

Keep live results outside tracked files during V2. Any further change to source, rules or candidate revision before activation invalidates both runs. At V3 confirm the same clean SHA and previous baseline, then record activation without editing the verified tree. Update tracked evidence afterward as a separate documentation change referencing that exact SHA. On failure retain current gates and leave activation pending.

After activation a focused pass is local feedback. An affected pass records a task result with explicit outstanding integration work. The coordinator computes the combined delta against the last verified integration revision, including merge resolutions, runs full gates on the final tree, and records the exact verified revision only on success.

Use the existing `refs/ravia/verified-integration` record in [changes.py](../../tools/validation/changes.py). The integration coordinator alone advances it after checking the exact clean candidate, required extras and previous verified revision. Reject a concurrent baseline change and replan. On first use require a fully verified seed. A task base supplied for local selection never establishes an integration baseline.

Never derive a full pass from a sum of branch passes. A change during verification invalidates the record. On failure freeze baseline advancement, restore full task checks for uncertain scope, fix the edge and repeat the comparison before reactivation.

## 7. Must-fail matrix

| ID | Deliberate fault in disposable inputs | Required result |
|---|---|---|
| B1 | Add GPU through a shared helper, or trigger M6b bindgen in managed Maps | Boundary or process audit fails, naming the dependency path |
| B2 | Drop or duplicate a theory row, skip a case, count an attachment twice, reuse a report or omit a suite | Inventory or coverage check rejects the move |
| B3 | Break longitude wrapping or RTL placement while leaving the consumer unchanged | Owning suite runs and fails without downstream builds |
| B4 | Change a new crate only, then try a stale or wrong-flavor library | All relevant native consumers invalidate and the probe refuses the mismatch |
| B5 | Drift an ABI offset or mishandle null/invalid packets | Parity or validation fails safely, with no unwind across C |
| B6 | Change cached text or image metrics, fractional edge rounding or plugin retirement | Corresponding fixture fails even with unchanged API. Snapping selects both renderers |
| B7 | Add a steady-state allocation, extra idle frame or unbounded cache entry | Exact 0-byte, idle and memory tests catch it without retries |
| B8 | Miss an affected case, add an unjustified prerequisite or sibling suite, race a writer, cancel a job, change inputs mid-run or start without a reliable base | No green task or integration record. Full validation or a fresh run is required |

**Nonblocking improvements.** Per-module timing history, visualization of reverse dependencies and additional solution views. Do not create a new solution unless a measured workflow needs it.

## 8. Engineering constraints and review

| Risk | Required mitigation |
|---|---|
| Hosts and isolation | Keep hosts thin, platform APIs behind their contracts, and MAUI Controls and WinUI dependencies out of core and default hosts. No boxing of hot value types through shorthand unions. |
| Allocation, boxing and style reload | Preserve `Render(scoped ref FrameBuilder)`, arena UTF-8 handlers, value structs, static style methods, `DispatchEvent(int)` and demand-driven rendering. No closures or boxing in hot paths. Verify 0 B after warmup and Debug Hot Reload. |
| AOT and public surface | Keep nullable, warnings-as-errors and trim/AOT checks, trim-safe generated plugin registration, existing markup/diagnostics and no runtime reflection. Document public APIs with XML or Rustdoc. No warning suppression. |
| ABI, graphics and resources | Preserve checked lifetimes, C error mapping, physical global edge snapping, per-window DPI, single-pass composition, bounded caches and palette-only updates. Retain the 120 Hz, memory and cold-start budgets and current per-sample thresholds. No new unconditional loop. |
| Module growth and feature drift | Keep non-test source files at most 1,000 lines. Verify disabled features stay absent, including Three. Keep raw unsafe code limited to validated FFI and required platform operations. Follow the [architecture](../02-architecture-and-rendering.md) and [host](../03-cross-platform-and-mobile.md) constraints. |

Every implementation step needs its own file-level diff, evidence, rollback point and fresh-context review. Run `make baseline-test` for validation tools, `make ci` with provisioned model tooling, ≥90% coverage, and applicable `make aot-check`, `make aot-check-mobile`, `make docs`, native modes, Three, software opt-out, package and Web checks per [AGENTS.md](../../AGENTS.md). Report both results for every eligible timing retry. Never retry allocation, memory, idle, rendering or crash failures. Revert one extraction at a time with its routing changes and preserve the tests. Do not retire a previous verification path until the replacement catches its negative controls.
