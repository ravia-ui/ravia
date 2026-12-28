# DX2 independent planning review

28 December 2026 · The plan critic reviewed the draft before revision. The following report is preserved verbatim. See [responses](#resolution) for dispositions.

## Verdict
Sound with fixes, provided that the first extractions preserve the existing coverage checks and that validation policy remains unchanged until the comparison succeeds.

## Findings
1. **[Major] Three coverage can silently shrink.** `Makefile` runs the second `cargo llvm-cov` pass with `-p ravia_native --features three`. After moving `gpu/three_producer` to `ravia_gpu`, a green façade report could omit the feature-specific implementation. Specify each affected package and feature for Three coverage and lint, verify actual included source paths, and require a broken Three-only branch to fail.
2. **[Major] Standalone Apple service tests need their own linkage.** `native/ravia_native/build.rs` currently links ImageIO, CoreGraphics and CoreText. A test binary for `ravia_images` or `ravia_text` cannot inherit link directives from its downstream façade. Move framework declarations with their implementation or inject OS services from the façade. Include standalone Apple links and a final static iOS link in the acceptance checks.
3. **[Major] The proposed software renderer still depends on GPU code.** `paint_common.rs` and numerous `software/` modules import `gpu::transform`. Both backends use layout snapping and direction helpers. Move the shared transforms into `ravia_paint`, assign snapping and direction explicitly, and test that the software package’s compilation graph excludes `wgpu` and `ravia_gpu`. Preserve the compile-triggered memory release in `native_heap.rs` when moving GPU code.
4. **[Major] Android package isolation needs a precise definition.** `Ravia.App.nuspec` references `Ravia.Host.Android`, which currently depends on `Ravia.Video`. Bundling additional assemblies in that package does not remove its unconditional NuGet dependency. Distinguish a lean project-reference build from a lean restored package. Verify the selected guarantee in `project.assets.json`, resolved assemblies and packaged output. Extend the hard-coded host path checks in `LaneDW3cRaviaViewAndZeroGcTests` and `LaneDW4bNativeViewAdapterTests` to all new owners.
5. **[Minor] The Web step overstates the remaining domain logic.** `WebTreeBuilder.MapView` already accepts a caller-supplied hash. `WebTreeDiffer` uses the same hash and payload comparison as Canvas. Identify concrete residual policy before introducing another comparison hook.

## Missed or underexplored
- `Makefile` excludes Windows from the disposable Rust wrapper. Define either a tested Windows isolation path or an explicit unsupported result for the new native command.
- Make the first coverage inventory require a fresh report per expected suite. The current merge accepts any nonempty collection if DX1.3 leaves it unchanged.

## Path options
### A — Preserve package compatibility and prove source isolation first (recommended)
- Keep the Android compatibility package intact. Measure independent source builds immediately and track any remaining package dependency explicitly.

### B — Offer independently restorable Android components
- Separate package identities can isolate restore graphs, but require a packaging decision beyond the current compatibility scope.

## Questions for you
- Does the Android success criterion require a playback-free NuGet restore, or is an independent Core project build sufficient for this stage?

## Resolution

The user chose A, a playback-free Android source build with the existing NuGet compatibility graph. The revised [plan](dx2.plan.md) records these changes. Their implementation and validation remain pending.

| Finding | Required follow-through |
|---|---|
| 1 | 2.1 and 3.2 enumerate feature-enabled packages and compare actual coverage source paths. Inject a Three-only failure. |
| 2 | 3.1 assigns platform linkage to the consuming crate and checks standalone macOS and final iOS linking. |
| 3 | 3.2 moves shared transforms, assigns snapping and direction, checks the software compile graph and retains post-compile memory release. |
| 4 | 3.3 separates source and feed fixtures, verifies both graphs and updates path-based tests. |
| 5 | 3.4 starts with an audit and keeps the existing comparison unless a concrete leak is identified. |
| Additional | 1.0 rejects missing suite reports. 2.1 rejects unsupported Windows execution explicitly until equivalent isolation is tested. |

## Architecture and scheduling review

The following follow-up report is preserved verbatim from the independent planning review.

### Verdict

Sound with fixes. The inventory covers all 59 module IDs, but the overlap proof can still pass with a three-worker ceiling.

### Findings

1. **[Major] Prove simultaneous execution beyond three.** In §1.5, starting a fourth project while one slow job runs requires only two workers. Add a deterministic four-slot test with four independent jobs waiting at a common barrier. Verify that a fifth waits for capacity and a dependent waits for its prerequisite. Keep production concurrency bounded by measured resources.
2. **[Major] Coordinate shared hardware across worktrees.** `tools/validation/cleanup.py` locks each checkout separately. Draining one scheduler cannot guarantee quiet measurements or exclusive device access in §§1.5–1.6. Require machine-wide reservations across participating runs or an isolated executor. Test contention from two checkouts.
3. **[Major] Correct the execution diagram’s compiler edges.** `Ravia.Compiler.Tests.csproj` also requires Ravia, Navigation, A2Ui and its generator. Building compiler tools alone cannot release that suite. Show the test build joining those prerequisites. Distinguish the repository analyzer used by Ravia from the compiler generator required by Controls, Maps and MapLibre.
4. **[Minor] Scope projection-only filtering to quick feedback.** `Gpx/PolylineSimplifier.cs` calls projection methods directly. Explicitly retain dense stress for affected projection changes and full integration.

### Follow-up resolution

[Step 1.5](dx2.plan.md#15--schedule-independent-checks) now requires a four-process barrier, queued fifth job and cross-checkout contention proof. The [execution diagram](dx2-architecture.md#execution) distinguishes analyzer and generator prerequisites and joins the compiler suite inputs. Step 1.1 keeps dense stress for affected projection changes. Implementation evidence remains pending.

## Canonical architecture review

The following follow-up report is preserved verbatim.

### Verdict

Sound with two fixes. The seven layers match the platform defaults, and §1.4 correctly separates affected tests from build prerequisites.

### Findings

1. **[Major] Geometry routing misses renderer consumers.** §§2.1 and 6 name layout and engine parity. After §3.2, `snap_rect` and `snap_hairline` also serve `paint_common.rs`, GPU transforms and software rendering. Distinguish overlay placement from snapping. Require a snapping fault to select affected paint and renderer checks.
2. **[Major] Private-edit fixtures need concrete diffs.** `RadioButton.cs` and `WebMercatorProjection.cs` contain both implementation and public contracts. Define an implementation-only edit and a public signature or constant change in each file. Verify narrow selection for the former and consumer expansion for the latter. File-level classification alone risks excessive retests or missed consumers.

### Resolution in the plan

The [independence acceptance cases](dx2.plan.md#independence-acceptance-cases) now distinguish placement from shared snapping and define paired private and public edits for both files. The [evidence register](dx2-evidence.md#4-selection-verification) requires separate results before activation.

## Final readiness audit

29 December 2026 · Independent review of the revised architecture and plan. The report below is verbatim.

### Verdict

Sound for Stage 1. Resolve three native dependency decisions before treating Stage 3 as implementation-ready.

### Findings

1. **[Major] Custom font registration crosses the proposed service boundary.** `native/ravia_native/src/atlas_fonts.rs:155,194` registers memory and mapped fonts directly with `svg_raster.rs`. Moving SVG to Images leaves Typography dependent on its sibling. Have the façade pass successful registrations to Images using the same shared bytes. Preserve process-wide deduplication, epoch invalidation and explicit clearing. Retain `tests_m5a2.rs:1041` as a cross-service test and prove Typography builds without Images.

2. **[Major] The Three producer calls back into its façade.** `gpu/three_producer.rs:106` calls `ffi_three::shared_from_handle`, while `ffi_three.rs:15` imports the producer’s shared renderer. Resolve the opaque handle inside the façade and pass an owned `Arc<ThreeRendererShared>` into GPU attachment. Preserve exclusive attachment, failed-attach cleanup and renderer destruction while attached. Test `ravia_gpu/three` without compiling `ravia_native`.

3. **[Major] The native diagram omits renderer service dependencies.** `software/text.rs`, `software/image_cache.rs`, `gpu/emit_m5a.rs` and `gpu/image_atlas.rs` use concrete glyph and image types. Borrowing those types still requires their defining crates. Explicitly allow both renderers to depend on Text and Images, or define the service contracts they consume and provide façade adapters. Align the dependency checks and affected-test routing with that choice.

### Disposition and entry decision

The [native diagram](dx2-architecture.md#native-architecture) and [Stage 3](dx2.plan.md#5-stage-3--separate-services-and-platform-plugins) now put font mirroring and raw handle resolution in the façade. The two backends consume the concrete Text and Images services. The services remain independent of the backends and each other. Validate these decisions during extraction.

The readiness pass also found assumptions in the current toolchain.

| Risk | Required proof in the revised plan |
|---|---|
| A project can be built but left out of fixed coverage groups. Quick mode can choose a broad suite through a build reference. | 1.0–1.5 reconcile discovered cases, actual suite registration and each executed case, including theory multiplicities. |
| Formatting names the old bindgen owner. A managed-only mode in a test project may not reach its references. | 1.1 and 1.3b verify evaluated properties, filtered commands and generation on a clean tree. |
| The current CI recipe omits the validation tooling tests. | 1.4 adds a permanent boundary gate and keeps the separate full tooling suite. |
| Native commands may yield only an exit code. Cargo feature forwarding and same-time edits can escape static checks. | 2.0–2.1 compare real compilation, executed cases and variant coverage, including deliberately stale or missing results. |
| Existing opt-out checks inspect pre-extraction module symbols. | 3.2 checks compiled package inclusion and staging with both positive and negative controls. |
| Activated policy could differ from the verified revision. | V1–V3 account for every area, include policy edits in both verification runs and check the previous baseline before advancement. |

**Entry verdict · not ready to start implementation.** The current DX1.3 handoff is pending. The next action is [DX2.0](dx2.plan.md#dx20--handoff) after that session ends. No implementation gate, performance target or policy switch has been verified by this review.

**Update, 29 December 2026.** DX1.3 is complete (`5d02e1f6`), so its handoff no longer blocks the start. The next action is still DX2.0.

### Independent recheck

All three findings are resolved in the revised plan and architecture. The façade coordinates SVG font registration and resolves Three handles. Both renderers explicitly depend on Text and Images. The plan includes isolation and lifecycle checks for each decision. Implementation remains unverified.

## Parallel wave review

29 December 2026 · Independent review of the W0–W7 schedule. The report below is verbatim.

### Verdict

Sound with fixes. The extraction sequence works if registration travels with each delivery and activation verifies the actual integration revision.

### Findings

1. **[Major] W7 can invalidate its own proof.** The linked integration playbook uses `git merge --no-ff`, creating a different revision after V2. Section 6 invalidates both runs on any revision change. Prepare the final merge commit before V2, then advance main to that exact verified commit after approval. Keep evidence updates outside the candidate until activation.
2. **[Major] W3, W4 and W6 integrate A before B delivers shared registration.** B owns manifest, runner and coverage changes required in each extraction diff. Require B to supply separable registration patches for the coordinator to integrate atomically with A’s and C’s changes. Reserve B’s later slot for remaining tooling and verification.
3. **[Minor] W7 assigns policy edits twice.** The wave table gives B policy edits while the shared-file table assigns them to the coordinator. Specify that B proposes the diff and the coordinator applies it before V2.

### Resolution

[W7](dx2.plan.md#switch-as-one-reviewed-change) follows the repository's approved serial merge sequence and verifies the actual merged revision twice before activation. Live evidence stays outside that candidate. B proposes the policy changes and the coordinator applies them. [Every integration slot](lanes/README.md#release-conditions-and-integration-order) includes the registrations needed for that change even if the remaining tooling lands later.
