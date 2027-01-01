# DX3 W0 migration ledger

[Plan](dx3.plan.md) · [Schedule](lanes/dx3.md) · [Checklist](milestones/dx3.md) · [Evidence](dx3-evidence.md) · [Handoff](progress.md)

**Frozen at `8a29ffac`, 31 December 2026. W0 moved nothing.** This is the durable summary. Method-level records are in `artifacts/dx3/w0/lane-{a,c,d}/`, which Git ignores. If they are lost, regenerate them from the base revision before a wave relies on them.

## Forbidden edges

The base has 14 exceptions, which stand for 59 exact edges. [legacy_edges.json](../../tools/validation/legacy_edges.json) lists each one with its owner and removal wave.

| ID | Exact edges | Content | Removal |
|---|---|---|---|
| FE-01 | 46 | Direct references of `Ravia.Tests`: 42 references and 4 analyzers. One analyzer comes from `Directory.Build.targets` | W1 B removes 5 samples, W2 B the rest |
| FE-06 | 1 | `tests_m5a2.rs` reads the M4b font `RaviaDisplay.ttf` | W1 A |
| FE-07 | 12 | Five native test files read 10 distinct files of `Ravia.Three.Tests`: 11 file entries, and one folder entry with four named members | W1 A |

These reads have no FE entry and stay visible in the inventory:

- `tests_m5a.rs` reads `src/Ravia.Testing/Assets/RaviaGoldenSans-Regular.ttf`. It is declared with a reason. Any other native read below `src/` is rejected.
- Four native tests read the fallback font of the sibling crate `ravia_text`. Reads between native crates are allowed.
- `M10.Shared` embeds `studio.hdr` from the Three test folder, and managed tests read native crate files (`Ktx2Fixtures.cs`, `M5a1TypographyRichTextSelectionTests.cs`). The planner graph sees them, but no rule forbids them.

## Case destinations

5,692 executed cases, 5,688 distinct, in 15 suites. Every case has a source method. All but 18 have one destination.

| From | Destination | Wave | Methods | Cases |
|---|---|---|---|---|
| Three | `Ravia.Samples.M10.Tests` | W1 A | 75 | 117 |
| Three | `Ravia.Three.Video.Tests` | W1 A | 9 | 9 |
| Three | stays | | 1,627 | 2,421 |
| Tests | `Ravia.Samples.{M14,M15,M16,M16.Web,M2a2}.Tests` | W1 B | 37, 14, 33, 14, 7 | 37, 14, 33, 44, 7 |
| Tests | `Ravia.Rendering.Tests` | W2 B | 374 | 411 |
| Tests | `Ravia.{Runtime,Portable,Host.MacOS}.Tests` | W2 B | 104, 83, 58 | 125, 86, 75 |
| Tests | `Ravia.{Audio,Camera,WebView,Billing,PushNotifications}.Tests` | W2 B | 31, 14, 19, 8, 6 | 32, 14, 39, 8, 6 |
| Tests | `Ravia.Video.Tests` | W2 B | 14 | 36 |
| Tests | `Ravia.{Controls,MapLibre,Web,Compiler}.Tests` | W2 B | 16, 16, 6, 2 | 16, 16, 6, 2 |
| Tests | `Ravia.Integration.Tests` | W2 A | 1 | 1 |
| Tests | stays | | 702 | 899 |
| Tests | undecided | before W2 | 18 | 18 |
| Integration | classified in place | W2 A | 62 | 78 |

Dependencies come from compiled code. Most destinations follow rules derived from plan §4 and §5, and only 16 were decided by reading the test. Confirm a destination when its class moves. 120 classes split across destinations, so moving whole files is the exception.

Three theories repeat a display name, because xUnit cuts long arguments: `ThreeTextRewriterTests.MessagesNameTheTagAsItIsWritten` (3), `Loaders.DocumentTests.RefusesInvalidDataBeforePublication` (2) and `Loaders.SceneTests.InvalidCameraProjectionFailsBeforePublication` (2). Compare multiplicities, not sets.

## Asset destinations (W1 A)

| Asset today | Destination |
|---|---|
| `samples/…M4b/assets/fonts/RaviaDisplay.ttf` | No move. It is byte-identical to `native/ravia_text/assets/RaviaFallback-Regular.ttf`, which the native test can read |
| `Ravia.Three.Tests/Loaders/Fixtures/` models, `expected.json`, `optimized/` | `assets/fixtures/models/gltf/` |
| `Ravia.Three.Tests/Loaders/Fixtures/` PNG and JPEG files | `assets/fixtures/images/` |
| `Ravia.Three.Tests/Fixtures/three-r186/sorting.json` | `assets/fixtures/three-r186/` |
| `Ravia.Three.Tests/Goldens/three-r186/textures/studio.hdr` | `assets/fixtures/environments/` |
| `samples/…M3b/Assets/sample-clip.mp4` | `assets/fixtures/video/`, together with its [origin](#origin-of-sample-clipmp4) |

Names in built output stay unchanged through links. `Fox.glb` and its derivatives are CC BY 4.0, so the attribution moves with them.

### Origin of `sample-clip.mp4`

The clip is FFmpeg's built-in test pattern `testsrc2`. It contains no third-party footage. This command gives the same file, byte for byte (SHA-256 `47184a3d68ae721438477d0533db20165c41bafb0c503f940399f1306bc305a5`), with FFmpeg 9.0.2 and libx264 core 165. Other versions may give other bytes.

```bash
ffmpeg -f lavfi -i "testsrc2=size=320x180:rate=24:duration=2,format=yuv420p" \
  -c:v libx264 -profile:v baseline -level 3.0 -crf 26 \
  -colorspace bt709 -color_range tv -movflags +faststart sample-clip.mp4
```

## Playback feasibility

| Site | Location | Wakeup | DRM | Seek body covered |
|---|---|---|---|---|
| Render | `VideoSlotTable.AcquireForRender`, `VideoSlotTable.cs:249` | passes through | no branch | **no** |
| Tick | `VideoSlotTable.TickAll`, `:288` | passes through | no branch | yes |
| Prepare | `VideoManager.PrepareVideos`, `VideoManager.cs:194` | suppressed | DRM slots skipped before | **no** |
| Cached redraw | `VideoManager.SubmitDirtyVideosOnly`, `:250` | suppressed | consumes the seek, no dirty frame | yes, clear video |

**Seek handling stays in the runtime under the [§6 deferral](dx3.plan.md#6-dx34--android-adapters-and-video-ownership), subject to D's check in W2.** The public `VideoManager` constructor and `SetPlayerFactory` accept third-party players that rely on the runtime to call `IVideoPlayer.Seek`. No existing hook runs at the four sites or shows the wakeup suppression and the dirty flag. The same applies to player replacement, telemetry and the limit of four time updates per second. Only duplicated clamp and restart code inside the players can move without a new contract. W2 C therefore adds lifecycle tests, first for the two uncovered sites and for a third-party factory. The Web adapter consumes seeks itself (`WebVideoAdapterRegistry.cs:241`, `:310`).

## Android feeds

All five optional adapters compile only against `Ravia.Host.Android.Core`. No hook has to move. The work is the project reference and packing metadata, because Core is not published.

| Feed | Purpose | State |
|---|---|---|
| A · before the Android split | Existing compatibility probe | `artifacts/nuget-previous`, 40 packages from `9c72b478`. Package hashes and 1,972 source checksums match. It contains no optional Android adapter |
| B · before DX3 | Comparison of the five adapters | **Does not exist.** Build it from a clean `8a29ffac` before W1 C edits an adapter. The command is in `lane-c/android-feeds.md` |

Both feeds and every DX3 candidate use version `0.1.0-alpha.6`, so each needs its own package cache.

## Integration workloads (W2 A)

27 classes with 62 methods: templates and CNG 5 / 11, feed consumers 4 / 7, build and model checks 6 / 31, live host 5 / 6, and 7 / 7 that load M2a or M4b in process and fit no planned group. Eleven classes from four groups build `src/*` in place, so these groups cannot overlap in one checkout. `hidden_work.py` skips this suite and does not know two nested builds elsewhere: `RustMsBuildPipelineTests.cs:56` and `M6a2SwiftPluginPipelineAndTemplateTests.cs:146`.

## Decisions needed

| Before | Question | Recommendation |
|---|---|---|
| W1 | The optional Apple packages cannot be packed ([cause](dx3-evidence.md#gates-on-main)). The command for feed B uses the same pack | Done in `f29fe881`. The check passes |
| W1 | The iOS export list names hidden Three functions, so `package.verify-three` fails | Done in `f29fe881`. The check passes |
| W1 | Module `mobile-tools` owns `Ravia.IosExports.targets` but does not list `package.verify-three` | Done in `f29fe881` |
| W1 | An edit of a C# file under `tests/` selects no tooling self-test, although four read these files: `test_hidden_work.py`, `test_coverage.py` (`RepositoryTests.test_each_suite_runs_once_and_builders_stay_apart`), `test_runner.py` (`QuickTests.test_every_test_file_names_its_classes`) and `test_inventory.py` (`RealRepositoryInventoryTests`) | Let the planner select these four. If the edit also changes a path to a repository file or starts a process, select all of `make baseline-test`. Until then run them by hand |
| W1 | The list of kept results is made by hand | Add a command that records the tree hash, lists what a fix lets us keep and runs the rest. In doubt it runs the check. Needed before the first W1 integration, not before the lanes |
| W1 | No test proves that the pack audit rejects an unexpected hidden `_ravia_` symbol | Add a negative case to the synthetic feed test |
| W1 | Two planner triggers are too broad and forced a full plan for a small fix | Narrow them [before the lanes start](dx3.plan.md#7-dx33--select-affected-behavior) |
| W1 A | `assets/**` belongs to `package-metadata`, so an edit under `assets/fixtures/` would select no test | Give `assets/fixtures/**` its own module with explicit consumers before the first move |
| W1 A | The guard misses a search below `tests/` in `ravia_three` | Check by hand in review. The other nine native crates are covered |
| W1 B | 30 of the 44 M14 and M2a2 methods use those apps only for shared data | Move `M14SharedFormScene` and `ProceduralMediaFixtures` to a neutral test source first |
| W1 B | The retained fixture `m2a2-distinct-from-m2a` requires `test.ravia` | Reassign it in the change that removes the M2a2 reference |
| W1 | Reports do not show the native flavor | Add this control before the Three suites split |
| W1 | `ImageCacheManager.cs` 931–933 and `RaviaHotReloadHandler.cs` 197–199 are covered only in some runs | Add a test for each, or list them as varying lines |
| W1 C | Feed B is missing | Build it as the first W1 step |
| W2 B | The planned moves leave about 31 references in `Ravia.Tests`, not 20 | **Decided 1 January 2027.** Add `Ravia.Tools.Tests` (CLI, diagnostics, app tasks: about 295 methods, 449 cases) and `Ravia.A2Ui.Tests` (26 methods), which leaves about 22. Place the small Fx, WebGpu, Maps engine, Host.MacOS, Sqlite and Rust groups with existing owners. Limit 20, working target 18. Each new suite has the same limit |
| W2 B | The 18 undecided cases: 15 need an Apple adapter and 3 use several features | **Decided 1 January 2027.** Each feature suite references its own `.Apple` project and no sibling. `AppleAvFoundation_HardwareMp4…` needs the engine and goes to `Ravia.Rendering.Tests`. The 3 stay in the residual suite |
| W2 A | `Ravia.Web.Tests` has 22 direct references and builds two Web apps. The plan names no owner | **Decided 1 January 2027.** Lane A moves the M7d.Web cases to `Ravia.Samples.M7d.Web.Tests` and removes all three temporary entries of `Ravia.Web.Tests`. B adds only its own new files there and supplies project changes as a patch |
| W3 | §7 sends a changed shared contract to full validation. DX2 selects every consumer in mode `affected` | Keep the DX2 behavior, which D accepts, and correct the sentence |
| W3 | A fixture edit still selects all checks of the crate that includes it | Add a test-only input kind to the planner |
| W4 | The scheduler can still miss a subfolder that appears while it records folder stats | In `dir_signatures`, take the stats of each folder before listing it. A patch with a test is in `artifacts/dx3/w0/lane-b/scheduler-race-optional.patch` |
| W4 | `scheduler.end()` hashes outputs before it captures them again. A foreign write in between is not reported. Found by reading, not reproduced | Reproduce and fix it before any W4 trial counts as evidence |
| W4 | `test_m11_plan_to_jobs_native_and_strict_build_pass_default_watch_checks` needs a leftover `samples/Ravia.Samples.M6b/rust/target` and fails in a fresh clone | Let the test create its own folder |
