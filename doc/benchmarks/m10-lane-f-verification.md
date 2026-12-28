# M10 Lane F verification

**20 December 2026 · Local main**

Surface timeout recovery landed in `d31d963`. The glTF scene loader, cloning and resource lifetime changes landed in `40a6dc6`. The latter matched the reviewed 110-path patch exactly. Both changes are integrated. The shipping checks below remain open.

**Commit numbers.** Except for the checks on the rebased branch and the iPhone figures on `be2ee52` and `cb817fe` ([current](#iphone-13-ab-both-builds-miss-on-a-fresh-install-current)), the figures here were measured before the branch was rebased onto main `59752ed` on 2026-12-21, so the hashes in this report, `m10.md` and the Lane F page name the commits that were actually built. The rebase changed no Lane F patch, only the hashes:

| Measured | After the rebase |
|---|---|
| `840d35e` | `d275048` |
| `0caa743` | `f06708f` |
| `513ab5a` | `67cd4ea` |
| `5d592f6` | `5144754` |
| `7ae2b88` | `1a04bbf` |
| `c88fdc8` | `651ce7f` |
| `97ad104` | `cbfe271` |
| `a5f40e3` | `5b7bc83` |

**Checks on the rebased branch (`540a840`):** `Ravia.Three.Tests` 1,646/1,646, `cargo test -p ravia_three` 151/151, and the iOS and Android heads build. The macOS NativeAOT publish has no trim or AOT warnings and `--smoke-check` passed: first frame 45.11 ms, 120 frames at a mean of 1.349 ms, 0 B GC, 0 idle frames, 78.58 MiB idle. The iPhone 13 misses its memory gate in some runs, with and without the review fixes ([A/B](#iphone-13-ab-both-builds-miss-on-a-fresh-install-current)). The Samsung phone has not run the rebased code.

## What the glTF tests established

| Revision or stage | Result |
|---|---|
| Before final review fixes | 1,515 managed tests and 51 focused Rust tests passed. All 74 three.js r186 reference comparisons matched. Line coverage was 96.25% for Three, 92.61% for Addons and 93.55% for the combined native loader and image scope. |
| After the five repairs | 25 Rust loader tests and 54 managed tests passed. The managed tests used the rebuilt native library. |
| Final camera guard | All 20 scene and camera tests passed. These overlap the earlier managed run. The independent reviewer cleared the final changes. |

The [allocation test](../../tests/Ravia.Three.Tests/Loaders/AllocationTests.cs) warmed up 500 scene clones, then exercised input and rendering for 120 frames. It counted 1,000 drawn or culled meshes, zero rendering errors and zero bytes allocated on the measured thread. After disposal, geometry and material counts returned to zero and the frame loop went idle. Process CPU and presentation timing were outside this test.

The final regressions cover [texture recovery and release of deferred uploads](../../tests/Ravia.Three.Tests/Loaders/MaterialTests.cs), [invalid camera projections and duplicate warnings for shared loads](../../tests/Ravia.Three.Tests/Loaders/SceneTests.cs), and [malformed material blocks and clipping planes that collapse at float precision](../../native/ravia_three/src/loaders/tests.rs). The broader scoped checks and device runs predate these repairs. No full post-repair CI or NativeAOT pass is claimed.

## Device observations before the final fixes

The macOS NativeAOT sample, iOS Simulator, Samsung SM-S936B and Android Vulkan emulator exercised scene inspection (31), picking (301) and controls (302). The desktop and phone runs covered both removal orders for the original and clone. The emulator ran a reduced interaction set with the same Release APK as the phone.

### Android memory

One foreground Release diagnostic on the Samsung phone (Android 17, API 37, arm64, .NET 11) ran five warmups followed by twenty groups of ten cycles. Each cycle loaded ten textures, cloned the scene, disposed the asset, evicted and recovered pinned pixels, and released the clone and final reader. Measurements followed garbage collection, finalizer drain, a second collection and a 250 ms pause.

| Cycle | Process PSS (MiB) | Native allocated (MiB) | Native heap capacity (MiB) | Mappings returned, cumulative |
|---:|---:|---:|---:|---:|
| 5 | 85.24 | 14.65 | 21.18 | 65 |
| 55 | 96.62 | 24.46 | 30.82 | 715 |
| 95 | 97.07 | 24.51 | 30.82 | 1,235 |
| 105 | 94.87 | 21.69 | 30.68 | 1,365 |
| 145 | 87.46 | 14.45 | 30.68 | 1,885 |
| 205 | 87.62 | 14.57 | 30.68 | 2,665 |

All 2,665 tracked mappings were returned. Each cycle ended with zero outstanding mapped bytes, handles and tracked memory charges. Native allocations rose and then fell below the warmup reading. Heap capacity remained 9.50 MiB higher and process proportional set size (PSS) ended 2.38 MiB higher. This run showed no sustained native allocation growth. It cannot exclude small leaks or explain the four earlier Android failures, including two controls.

### macOS decoder stack

On arm64, 134 worker calls and seven fault controls reached a maximum observed native write depth of 20,976 bytes. The longest direct path identified in the linked sample reserved 21,664 bytes against a 131,072-byte budget. A separate injected Rust panic returned status 7 and left 1,540,832 bytes of observed headroom. The probe used a dynamic library. The static sample was inspected separately. Managed cleanup, exceptional paths and the separate non-stack allowance still need complete bounds.

## Surface timeout recovery

Window and embedded hosts were exercised on macOS, iPhone 13 and Samsung SM-S936B. After a failed automatic retry, the host stopped posting frames until a wake. On Samsung, the first user-triggered probe also failed and a subsequent probe succeeded. The rebased candidate passed 86 focused Debug tests. An extra macOS blur event also occurred in a control without timeout injection. Its cause remains unknown.

The CI targets passed across retries. The M2a NativeAOT startup retry measured 205.49 ms to swapchain and 216.97 ms to first frame against limits below 50 and 100 ms. Ten later samples were never reached. The accepted exception applies only to `d31d963`.

## Imported clones with interaction

**20 December 2026 · branch `lane/f-m10c-x` on `2817848`**

This check found no defect where imported glTF clones (F3a-2) meet picking and pointer events (F3b-1, F3b-2). No product source changed. One test was added.

| Area | Evidence |
|---|---|
| Exact and accelerated picking | A [new test](../../tests/Ravia.Three.Tests/Interaction/ImportedCloneInteractionTests.cs) places six clones of one model, two of them mirrored and two overlapping in depth. It disposes the original first. At 100 pointer positions, every root, mesh, distance, face and source triangle is identical with and without the native BVH. All clones share one geometry and one acceleration entry. |
| Steady-state allocation | 10,000 pointer moves allocated 0 B on the dispatch thread, both before and after acceleration was ready. Hover enter and exit counts matched after the pointer left. |
| Deep imports and ties | The existing tests still pass: depth-128 import, 1,026 overlapping meshes, late equal-distance tie, mirrored strip face, draw-range changes and an atomic reject of 65 registered ancestors. |
| Lifetime | The existing mounted-component test still passes: capture, a held snapshot build, unmount with one cancel, last-lease release, then a second mount. Renderer geometry and material counts return to zero and the canvas idles. The retained asset ledger returned to its baseline after the last clone in the new test. |
| Scoped suite | All 178 Interaction, Loaders, Inspect glTF and Picking tests passed on macOS with none skipped, including GPU-gated tests. |

### Device runs

| Platform | Result |
|---|---|
| macOS NativeAOT | Release publish produced no trim or AOT warnings. The first smoke check failed only on startup timing: swapchain 242.77 ms and first frame 255.19 ms, with host load around 160. Two retries passed every gate: swapchain 40.60 and 35.53 ms, first frame 54.28 and 42.37 ms. All three runs had zero idle frames, 0 B GC over 120 frames and about 65 MiB idle footprint. The running app used 0.0% CPU over 10 s. Routes could not be clicked in this session, so the macOS route checks rely on the headless route tests. |
| iOS Simulator (iPhone 17 Pro, iOS 26.1) | `make build-ios-three` succeeded. Its only warning concerned a deprecated Xamarin settings file. The first launch stayed blank for about three minutes while Metal shaders compiled, with host load near 400. On route 31, inspection reported one scene, three nodes and no warnings. Both models rendered and either removal order kept the other model visible. The route reloaded after leaving it. Route 301 showed a BVH hit, a miss with layer 0 disabled, then a hit again. On route 302 a tap selected the front cube and a drag orbited the camera, and Reset worked. CPU stayed at 0.0% and process CPU time did not change during 10 s samples after removals and after the orbit. |
| Android Emulator (`Ravia_Fast_API35`, host Vulkan) | `make build-android-three` produced no warnings. The first emulator session was starved and does not count. With host load between 150 and 400 from processes outside this lane, the first frame took 26.6 s and Android reported an input-focus timeout. The system's own dialog then stopped responding and `system_server` restarted. The app's main thread was idle in its event loop throughout. A fresh emulator then ran the same APK at host load near 130. Cold start took 1,885 ms with no ANR; one 967 ms startup frame was logged. Route 31 passed in both removal orders and after reloading. Route 301 showed a BVH hit, a miss and a hit again. On route 302, selection, orbit and Reset worked. The app used no CPU ticks in 10 s windows after removals, after the orbit and after reloading. No fatal, render-failure or buffer-timeout lines were logged. Evidence is in `artifacts/lane-f-android-run1/` and `run2/` in the worktree. |

### Observations

- **Native BVH memory after release.** After the last lease disposes a geometry, its accelerated tree stays charged until garbage collection and the next published frame. A probe showed 7,168 B returned only after collection. The 16-entry cache and the 6/24 MiB resident limit still bound it, and exact picking covers any refused build. No plan contract requires earlier release.
- **No combined route.** No sample route combines imported glTF with pointer input. Route 31 has no handlers, and route 302 uses hand-built cubes. On devices, imported-clone picking is covered only by tests.

## Labels and accessible meshes (F3b-4)

On `main` as `924bd1c`, 2026-12-24. A crash found on phones is fixed (below). Both phones were checked again on the final code from `main` (below); the macOS and iOS Simulator rows are from before the last review fixes, except that `make aot-check` ran the macOS smoke check again and passed.

- **Tests:** all 1,850 tests of `Ravia.Three.Tests` pass, 37 of them from the review rounds on `main`. An earlier run had one failure, `TextureReady_RedrawsADemandCanvasExactlyOnce` (a decoded image left over from another test); its class then passed five times alone and in both later full runs. The cause was not found.
- **Coverage:** 94.5 % of the lines in changed files (2,722 of 2,880), measured on the final code.
- **Gates on `main`:** lint, `make ci`, `make docs` and `make aot-check` pass on the final code, with retries on a busy Mac. Lint failed once on an iOS `obj` folder it could not delete. `make ci` needed three tries because of the Xcode linker bug (E0463); in the second, two core tests also failed under load (`MF8_MapView_Strict1x_Async8EnqueueCap_ZeroGc_And_LaneDShowcasePage`, `ClearProducer_RendersThroughManager_WithZeroSteadyStateAllocations`) and then passed in the full run and five times alone. The third try ended with exit 0 although the Rust crate of M6b had not compiled, because the `coverage` recipe ignores that failure; the crate then passed on its own (6 tests, 97.6 % of lines). The first `make aot-check` stopped at M0; run per sample, all 15 pass, with M1, M2b, M2c and M15 on their second try after missing startup or memory limits. None of those five uses `Ravia.Three`.
- **Allocation:** 0 B over 5,000 orbit cycles with 64 labels, 8 `Occlude` rays and 256 accessible meshes, and over 200 frames with a large mesh that changes every frame. Building an acceleration tree also allocates 0 B on the UI thread once warm: in every one of 16 swings between two sets of large meshes that do not fit together, and in 30 cycles of a mesh that changes during its build.
- **Update time per canvas frame (Debug build, loaded Mac):** 0.59–0.68 ms for 64 labels, 8 rays and 256 meshes (target 0.5 ms, not a gate); about 0.01 ms for the imported pair.
- **Reviews:** the plan audit and the code review are clear after the review fixes. Four outside reviews on `main` then reported 20 findings, all fixed; they and the checks of their fixes covered hidden fields that kept focus, clicks reaching the wrong button, memory allocated by tree builds, a canvas that did not sleep, and buttons placed before the first frame. Three low points are accepted: a build whose mesh has changed keeps its memory and build slot until it ends; after a crowded view a label can flash for about five frames, and with full tree memory and constant rebuilding a new label can stay hidden longer.

| Platform | Result |
|---|---|
| macOS NativeAOT | Published without trim or AOT warnings. The smoke check passed on the fourth run. The first three missed only startup timing, at host load 267–340. 0 idle frames, 0 B over 120 frames, 63 MiB idle footprint, 0.0 % CPU over 10 s. Route 303 was not clicked in the window; its headless route test covers pointer, Tab and Enter. |
| iOS Simulator (iPhone 17 Pro, iOS 26.1) | Route 303: labels follow their panels, a tap and the *Hide* button hide a label, labels hide behind their own panel, Remove and Reload work, 0.0 % CPU over 10 s. Routes 31, 301 and 302 open, and a tap selects a cube. The host creates accessibility elements only while VoiceOver runs, which the simulator lacks, so the screen reader tree is not checked. Two of five builds stopped without an error message; `dotnet` itself crashed during the first. |
| iPhone 13 (Release, device build) | Route 303 opens with both labels in place. About 1 ms of CPU over 8.8 idle seconds (0.0 %). Touch was not checked: the tools can start the app and take a screenshot, but cannot tap. `RAVIA_M10_BENCH=labels` opens the route directly. The first CPU recording was cut off while saving and was repeated. The app was uninstalled afterwards. |
| Samsung SM-S936B (Android 17) | Route 303: both labels show, *Hide* hides one, labels hide when the camera is behind the panels, Remove clears both, Reload brings them back. No CPU ticks over 10 idle seconds. Routes 31, 301 and 302 open. Switching from 303 to 302 crashed; fixed (below). Tab and Enter do nothing: the host does not pass keyboard keys to Ravia. The accessibility tree is empty while TalkBack is off, so it is not checked. The app was uninstalled afterwards. |
| Samsung, final code | Route 303: both labels show, *Hide* hides only the left one, a tap on a panel shows or hides its label (reported as a pointer press), labels hide from behind, Remove and Reload work. The app survived six round trips between 303 and 302, two of them without a pause. A tap on 302 changes the cube's colour, the pair on 31 loads and 301 opens. 0 CPU ticks over 10 idle seconds; right after the page switches one tick, then 0 in three more windows. TalkBack was not checked. Uninstalled afterwards. |
| iPhone 13, final code | Route 303 opens with both labels in place. 2.4 ms of CPU over 9.2 idle seconds (0.0 %). Touch, page switches and VoiceOver were not checked. All text is drawn in a pixel font, as in the earlier build, so the review fixes did not cause it; the cause was not looked for. Uninstalled afterwards. |
| Android Emulator | **Not run:** at host load 190–345 it stopped answering and two installs timed out. The phone replaces it. |

**Fixed: switching between two 3D pages with input crashed on phones.** Going from route 303 to 302 ended the app with `Interaction scratch budget exhausted` on the iOS Simulator and on the Samsung. The new canvas mounts before the old one unmounts, and each interactive canvas reserves 768 KiB. Phones had 1 MiB in total (F3b-2 plan §3), so two never fit; route 303 is the second page with input and made it reachable. The operator chose 2 MiB for phones; desktop stays at 4 MiB. Two new tests with the phone limit failed before the change and pass now. On the Samsung the app survived six round trips, two of them without a pause, and on the simulator both directions; a tap still selects a cube afterwards. On the iPhone the fixed build started, but nobody tapped through the switch. **Accepted limit:** a third interactive canvas at once still throws on phones. The whole phone interaction budget stays 12 MiB; the F3b-5 text plan must settle its 2 MiB share, because all maximums together would then be 13 MiB.

## Editor and mouse capture (F3b-3)

On `main` as `d12e887`, 2026-12-25, with both approvals. `TrackballControls`, `DragControls`, `TransformControls` and `PointerLockControls`, with the *Editor* sample (route 304). Mouse capture works on macOS only.

- **Tests:** all 2,104 tests of `Ravia.Three.Tests` and all 20 of `Ravia.Host.MacOS.Tests` pass. Of the 1,588 tests of `Ravia.Tests`, 1,583 passed in the full run. The other five need the M4b sample, which had not been built in the new worktree; they passed once it was. The 13 cases added to the 3D suite after that run pass on their own.
- **Regression tests checked:** ten fixes from the review were undone together, and the tests written for them failed; with the fixes back they pass. The same was done for the two button fixes in the macOS capture code.
- **Coverage:** 96.9 % of the lines in the changed files that the reports list (2,614 of 2,699), without `DesktopWindowSession.cs`, where this slice adds two lines and the tests reach 23 % of the file. The changed `MacOsWindowBackend` files do not appear in the reports.
- **Allocation:** 0 B while hovering, moving, turning, resizing, dragging, looking around and drawing the handles.
- **Reviews:** the spec audit found all 19 plan decisions met and four gaps in the tests, now closed. Two code reviews found nothing critical or high, 9 medium and 14 low points. A check of the fixes by one of the two reviewers found two more low points. The check of those two fixes found one last low point in the sample (a cube moved before the panel had loaded jumped back), fixed with a test that fails without the fix. `make docs` passes in the worktree with no warnings (2,101 pages).
- **Sample toolbar:** on the operator's request the page buttons of the M10 sample became one dropdown, and the editor's buttons a tool dropdown and an *Options* menu, so the 3D view is larger. The Spotlight page keeps its old bar, because its measurement depends on the size of the view. The device results below are from before this change unless they mention the dropdowns. On the iOS Simulator and the iPhone 13 the dropdowns were checked before the review of this change. The macOS smoke check passed again (0 idle frames, 0 B, 66 and 77 MiB idle footprint in two runs); it opens the seams page and no dropdown. Memory figures of the other pages were measured with the smaller view.
- **Checks of the toolbar:** all 2,118 tests of `Ravia.Three.Tests` passed with the dropdowns. An independent review found nothing critical or high, 1 medium and 5 low points. Fixed: the last pages could not be reached on a phone in landscape, and the space bar opened the menu while the mouse was captured; both have a test that failed before the fix. All 17 pages and the check marks are now tested, and the 72 tests that use the sample pages pass after the fixes. Left as it is: a screen reader does not hear which options are on, because `Menu` in `Ravia.Controls` has no checked state. `make docs` passes with no warnings (2,101 pages).
- **Not covered by a test:** the call that hands macOS mouse events to the capture, and the check whether a window can capture. Only the manual check below reaches them.

| Platform | Result |
|---|---|
| macOS NativeAOT | Published without trim or AOT warnings. The smoke check missed the swapchain startup limit on the first run (55.86 ms, limit 50 ms, host load about 80) and passed on the second: 0 idle frames, 0 B over 120 frames, 77 MiB idle footprint. Route 304: 0.01 s of CPU over 20 s with the mouse almost still, 82 MB footprint. Mouse movement over the window uses CPU, as on route 303. The operator checked mouse capture by hand on 2026-12-25: *Look around* works, and Escape, Command-Tab and closing the window each give the cursor back. |
| iOS Simulator (iPhone 17 Pro, iOS 26.1) | Route 304 by touch: a tap selects a cube, the arrow moves it along one axis, the ring turns it, Drag moves the cube in front of the panel and not the panel, Reset works, *Look around* says that it needs macOS. Two fingers put down together on a cube and beside it move the camera, not the cube. 0.0 % CPU over 30 s. Routes 31, 301, 302 and 303 open. |
| Android Emulator (`Ravia_Fast_API35`, host GPU, Vulkan) | Route 304: select, move, Drag, Reset and *Look around* as on iOS. No CPU ticks over 30 idle seconds. Five switches between 304 and 301, 302 and 303 without a crash. Route 31 opens. |
| Samsung SM-S936B (Release) | Route 304 by touch: select, move, turn, resize, Drag of the cube in front of the panel, and Reset work. No CPU ticks over 20 idle seconds. Seven switches between 304 and 301, 302, 303 and 31 without a crash. Checked again with the final dropdowns: the last page of the list, all four tools (Turn and Drag on a cube), Steps with its check mark, *Look around*, Reset and three page switches work, with no CPU ticks over 15 idle seconds, also with the menu open. The app was uninstalled afterwards. |
| iPhone 13 (Release, device build) | Route 304 opens and draws correctly. 3 ms of CPU over 11 idle seconds (0.0 %). The operator checked touch by hand: Move, Turn and the other tools work, and so do the dropdowns that came later. The app was uninstalled afterwards. |
| Not run | On devices, a second finger during a drag that has already started; tests cover it. |

**Gates on `main` (2026-12-24):** `make ci` passes with 90.14 % C# line coverage and all 2,121 tests of `Ravia.Three.Tests`. In that run the Rust coverage of the M6b sample did not compile (Xcode linker bug, E0463), which `make ci` does not report as a failure; run again on its own it passes with 97.60 %. `make docs` passes (2,108 pages). `make aot-check` had no clean run from start to end: all 15 samples pass one by one, and M2a, M2c, M3b, M10 and M16 needed a second try because of the startup time limits. `make docs` and `make aot-check` ran before the last test files were added to `tests/Ravia.Tests`.

## 3D text (F3b-5)

On `main` as `c7f6948`, 2026-12-25, with both approvals. `<Text>` inside `<ThreeCanvas>` draws text as distance fields, with the *3D text* sample (route 305). Part A is the component `Ravia.Three.Addons.Components.Text` with its native code and letter store; Part B lets the compiler and the language server read plain `<Text>` as that component inside a canvas.

- **Tests:** on the final code all 2,166 tests of `Ravia.Three.Tests` pass, 42 of them for 3D text and 3 for the sample page; so do all 457 of `Ravia.Compiler.Tests` (52 new) and all 84 of `Ravia.LanguageServer.Tests` (17 new). Rust: 166 in `ravia_three`, 300 in `ravia_native` with the `three` feature. Clippy (three variants), both format checks and `make check-rust-mobile` pass; the last one needed repairs for the Xcode linker bug (E0463) and the NDK compiler in the environment.
- **Part B:** the tag is rewritten in the parsed document before any code is generated (`ThreeTextRewriter`), so native and web output, `@ref` and callbacks follow. Code for UI text is identical with and without `Ravia.Three.Addons`. Before the change the language server reported a false error for a correct `OnClick` on 3D text; it no longer does.
- **Part B review:** the spec audit found two missing proofs (a label in its own file, the plan's example), now both tests. The code review found nothing critical or high, 4 medium and 5 low points, then 4 low ones; its last verdict is clear. Fixed: a fragment slot named `Text`, a misleading second error for a missing `@using`, the check of the full name, weak tests, the Learn page. The four points that needed files outside the lane's grants were fixed on `main` with the operator's approval; see below.
- **Coverage:** 96.1 % of the lines of the changed C# files that the report lists (1,008 of 1,049); the new files reach 94.6 to 100 %.
- **Gates on `main`:** format check, lint, all tests (4,750 C# with 90.11 % line coverage, 725 Rust) and `make docs` pass. All 15 AOT samples pass one by one; M2a, M2b, M3a, M3b and M16 needed a second try because GPU startup took 65 to 1,016 ms (limit 50 ms). The cause is not known: M2a took 12 to 14 ms in six repeats. After the last review fixes only M10 ran again (13.6 ms). The Xcode linker bug stopped the first runs; the M6b Rust part needs its repair outside `make coverage`, which deletes that build folder.
- **Regression tests checked:** five review fixes in the letter store were undone together, and exactly the five tests written for them failed.
- **Sample defect found on a phone:** the sample's *Turn* button moved the boxes by one frame and then stopped. The Samsung check found it; the route test had only looked at the button's label. The new test fails on the old sample and passes on the fixed one.
- **Shader change:** 56 existing golden scenes are identical pixel by pixel before and after it.
- **Allocation:** 0 B over 300 warm frames each for an idle text, a changing colour, a changing counter and a changing rotation. No glyph is drawn and no texture is uploaded again in any of them.
- **Time:** a changed counter takes about 43 µs (Debug build, loaded Mac). On the iPhone 13 (Release), a text with some 450 to 490 characters that were never drawn before takes 69 to 84 ms once, on the UI thread. That many also fill the 2 MiB that phones may use for letters.
- **Reviews:** the spec audit found two departures from the plan (now recorded there), missing test evidence and a wrong sentence in Learn. The code review found nothing critical or high, 5 medium and 9 low points over three rounds, all fixed; its last verdict is clear.

| Platform | Result |
|---|---|
| iPhone 13 (Release, device build) | Route 305 opens; Latin, Greek, Cyrillic, Japanese, Hebrew and Arabic draw. 3 ms of CPU over 13 idle seconds (0.0 %). *Turn* and touch were not checked: the tools cannot tap. Uninstalled afterwards. |
| Samsung SM-S936B (Release) | Route 305: a tap on a word selects its box, the counter goes up, *Turn* turns the boxes and stops, words hide behind boxes and show mirrored from behind. The same scripts draw as on the iPhone. 0 CPU ticks over 15 seconds after stopping. 204 MB PSS. Page switches were not checked. Uninstalled afterwards. |
| macOS NativeAOT | Published without trim or AOT warnings, 16.5 MB. The smoke check passed on the first run: 0 idle frames, 0 B over 120 frames, 66 MiB idle footprint. Route 305: no CPU time over 20 idle seconds, 70 MB footprint. The page was not clicked or looked at in the window; the headless route test covers its buttons, and its picture was looked at. |
| iOS Simulator, Android Emulator | Not run: the operator asked for the real phones instead. |

**Final code, checked again on 2026-12-25:** on the Samsung a tap on each word, the counter, *Turn* and stopping work, with 0 CPU ticks over 10 seconds. The page came back correctly after more than 20 switches to other pages. Memory grew from 175 to 227 MiB over 18 round trips, almost all of it in the managed heap. It is not a leak: a headless run of 40 mounts of this page, and of *Interactive cubes*, returned to the same managed size after each collection. On the iPhone 13 the page opens and all scripts draw; touch was not checked there.

**Gaps closed on `main` (2026-12-25), each with a test that failed first:**
- A project whose own namespace has a part named `Ravia` (such as `Acme.Ravia.Viewer`) can use 3D text. The generated type now starts with `global::` for every non-generic component written with its full name. The editor had the same fault but hid the error.
- Completion offers `Value`, `FontSize` and `OnClick` for a `<Text>` in a canvas, also while the tag is half typed, and hovering over the tag describes the 3D component.
- Messages about a short `<Text>` name it as written.
- The `RAV004` row in Learn lists the missing `Value` and words between the tags.

The review of these fixes found that the names in messages were corrected for the editor but not for real builds, and three low points; all are fixed, and the last verdict is clear.

**Fixed after the operator's review (2026-12-25):**
- Small or slanted text no longer gets a faint box in its tint: the edge ramp in `basic.wgsl` is at most 0.5 wide on each side. Tested on macOS only, not on the phones.
- Two texts that both wait for room no longer wake each other every 120 canvas frames.
- A new fallback font gives every text with missing glyphs its full number of retries, and no longer costs an extra frame.
- Emoji pixels with an alpha of 1 or 2 of 255 count as transparent, so their rounding noise does not spread into the border.
- Smaller ones: a full table of font faces is no longer reported as "too long", two compiler messages, and two missing assertions.

**Limits that stay:** a generic component written with its full name still does not compile in such a project; the list of tag names offers one `Text`, described as UI text; the inspector shows the full component name. After an attribute with both a lambda and a generic call, such as `@(() => Find<Pump>())`, the editor offers no attributes on any component; this is older than 3D text.

**Known limits, not caused by this slice:** emoji leave an empty space on both phones, in flat labels too. The Samsung's `NotoColorEmoji.ttf` uses the COLRv1 format, which the engine's rasterizer (`swash` 0.2.10) does not draw; the cause on the iPhone was not looked for. Latin text on the iPhone 13 is drawn in a pixel font, as before.

## Declarative glTF (F3a-4 part 1)

On `main` as `7934a71`, 2026-12-26, with both approvals. `<Gltf Src>` and `UseGltf` load a model inside `<ThreeCanvas>`, show a placeholder while it loads or after it failed, and give everything back when the tag leaves. A wrong literal `Src` is a build error (RAV021). The *Inspect glTF* sample (route 31) has buttons for it, and `RAVIA_M10_BENCH=gltf` opens that page at start. The build-time optimizer and the gallery are not part of this.

- **Tests on `main`:** 5,077 C# tests with 90.18 % line coverage, and 725 Rust tests (92.3, 91.2 and 97.6 % for the three parts). 2,262 of the C# tests are in `Ravia.Three.Tests`, 515 in `Ravia.Compiler.Tests`. New and changed C# lines: 97.6 % (645 of 661).
- **Two retries, one test each:** `M4cZeroGcAndTestIdTests.SteadyStateZeroGc_PassesOnGpuEnabledAndPostResizePaths_AndDetectsAllocations` saw 6,216 B in the first coverage run. It allows no warm-up frame, and its project does not load `Ravia.Three`. It passed in every later run; the cause is not known. `ShadowRecordFlowTests.PendingReplacementDropsOldPixelsAndRetainsOrdinal` failed once in the last run. It expects a full texture budget, but the process-wide budget reclaims a texture that an earlier test left behind; a probe that left one made it fail the same way. The test is older than this slice and was not changed.
- **Test race fixed:** `LabelRig.Settle` checked twice whether the canvas was idle, and a pick tree finished on another thread in between. A pause of 30 ms made the test fail every time; the new version passes with the same pause.
- **Gates on `main`, on the final code:** format check, lint, `make docs`, all 15 AOT samples and `make aot-check-mobile` pass. The parts of `make ci` ran separately: the Xcode linker bug (E0463) had stopped it in lint, and the C# tests ran in parts with their coverage merged. The startup limits were checked one sample at a time. M10 missed the limit for the first frame once (102 ms, limit 100) and M15 the one for GPU startup (77 ms, limit 50); both passed on the second try. Under load any sample can miss them. After the five low fixes only the checks they can affect ran again, and passed: format, lint, all of `Ravia.Three.Tests`, `make docs`, M10 and the phone packages.
- **Reviews:** two rounds with two reviewers and the spec audit, then a check of the last fixes. Two high findings, both about models that share decoding memory: one failed for good with `Limit`, and two visible images kept pushing each other out. Both are fixed with tests. The last verdict is clear.
- **Review by a second model** (Gemini Neon, three rounds, on `main`): 3 high, 2 medium and 5 low findings, all fixed; the last verdict is clear with nothing open. Each high and medium fix has a test that fails without it. A model could stay in the loading state for good after a refused post, three callbacks did not check that they run on the UI thread, and an old timer could drop pixels too early or end the timer that followed it.
- **Tests checked:** every new mechanism was switched off once, and each time a test failed. The wake-up after a failed native release has no test of its own.

| Platform | Result |
|---|---|
| macOS | The loaded, failed and removed states were rendered without a window at 960×540 and 390×844 and looked at. The window itself was not opened. |
| iOS Simulator (iPhone 17 Pro, Debug) | Load, fail, repair, reload and remove work, driven by a temporary script because taps were not possible. 0.00 s of CPU over 10 idle seconds. |
| Android Emulator (host GPU) | The same steps with real taps, and a return from the background. 0 CPU ticks over 10 idle seconds. No crash in the log. |
| iPhone 13 (Release, NativeAOT, 2026-12-26) | Load, fail, repair, reload, return from the background and remove work, driven by a temporary script because the tools cannot tap. 7.4 ms of CPU over 10 idle seconds. Footprint 47.9–55.0 MiB with a peak of 58.0; after the return 60.7 with a peak of 69.2; 54.8 after removing. Uninstalled afterwards. |
| Samsung SM-S936B (Release, NativeAOT, 2026-12-26) | Load, fail, repair and reload work with real taps. 127.4 MiB PSS at the start, 129.6 with the model, 133.0 after a reload. No crash. Removing was not looked at, and CPU was not measured in a healthy idle state. **The return from the background fails sometimes**, see below. Uninstalled afterwards. |

**Found and fixed separately: the app could hang after it returned from the background on the Samsung.** The page was drawn once without the 3D view, and taps did nothing until the app went to the background and came back again. It also happened on the 3D text page (route 305), which has no glTF model, so this slice is not the cause. Samsung's Android skips the frame callbacks of the first frame after a return when it still counts the app as being in the background (its log says `Choreographer: ... stop animation in background states`), and `AndroidChoreographerDriver` waited forever for that callback. With the old driver 4 of 5 returns skipped the frame and exactly those 4 hung. The fixed driver posts a lost callback again: 7 of 7 returns skipped the frame and none hung, and 10 s of idle used no CPU time. The fix landed on `main` as `267ab81` on 2026-12-27.

## Model optimizer (F3a-4 part 2)

On `main` as `9b3d9ab`, 2026-12-27, with both approvals. `<RaviaModel Include="x.glb" Optimize="true" />` compresses a model when the app is built: geometry with `EXT_meshopt_compression` without loss, PNG and JPEG images as Basis Universal (UASTC with Zstandard) through `KHR_texture_basisu`. The tool is `tools/ravia-model`; it needs Node 20 and two pinned libraries, and is not in any package or app.

- **Tool tests:** 54, about 10 to 30 s. Two runs give the same bytes, the decoded geometry equals the source, colour, data and normal levels are checked against small known images, and names, clips, skins, `extras` and unknown extensions stay. 27 mechanisms were switched off one at a time; one survived, got a test, and now all are caught.
- **Build tests:** 15, with a small program in place of Node: first, unchanged, changed, renamed and removed models, two target frameworks, `dotnet clean`, an editor's design-time build that must not start the tool, and each error. The first eight were written before the targets file and failed without it.
- **Native test:** Ravia's reader loads the output for the Fox and for a model with a skin, a clip, morph targets, sparse data and an image with two roles. Warnings, nodes, attributes, indices, skins and clips equal those of the source bit by bit, and a picture of the optimized Fox matches the original.
- **Sizes:** Fox 159.0 KiB to 194.2 KiB with its 1024² texture, 113.1 KiB with geometry only. Its PNG has a few plain colours, so UASTC is larger as a file (26 to 107 KiB) and four times smaller on the GPU. The SciFiHelmet's geometry goes from 3.48 to 2.14 MiB.
- **Time:** one 1024² image takes about 6 s and one 2048² image 22 s on the development Mac. Up to four are encoded side by side. For an unchanged model the tool itself needs about 0.1 s.
- **Size warnings:** the tool estimates what the reader needs while it reads and what it keeps. Checked against the real reader with 15 models (2026-12-27): the estimate for reading is 0.06 to 0.07 MiB below the smallest grant it accepted, with 1 MiB of room in the limit. So is the estimate for unpacking four KTX2 files, one of them with 1 MiB of metadata. For 13 models the estimate for what stays is within 0.02 MiB of what the loader reserved. For the two with converted textures the loader reserved 4 and 5 MiB more, which is the RGBA8 form it makes without a ready device; the estimate assumes one. The memory for decoding many small images follows the loader's formula and was not measured.
- **Reviews:** two reviewers and a spec audit found 4 high, 11 medium and 21 low points, some of them reported twice. The high ones: `-0.0` in a model stopped the build, a 4096×4096 texture did too, and `**/*.glb` found the optimizer's own output on the second build. The second round found 1 high, 3 medium and 5 low points: a build without a runtime identifier deleted the outputs of one with it (caused by a fix of the first round), a second project in the same folder did the same, and two size warnings were wrong. The third round found the build part clear and 2 medium points in the size warning: it left out the memory for decoding PNG and JPEG images, and counted points and lines as triangles. All are fixed; the fixes of the third round have tests but no further review. Each code fix of a high or medium point has a test that failed first, except one about two damaged images, which fails only now and then.
- **Review by another model** (2026-12-27, round 1): 5 high, 14 medium and 8 low points, all fixed. The high ones: two projects of one name could share an output folder, a model that replaced another one late was missed, whole numbers above 2^53 were rounded, an unknown extension that uses glTF's own words was changed, and an encoder thread that did not start could hang the build. Each fix of a high or medium point has a test that fails with the code before it. Round 2 found 2 high, 9 medium and 4 low points, all fixed: a late replacement that differs only in case or in its name in the app was missed, a large number with an exponent stopped the build, and the size warnings left out page sizes, material copies, metadata and the limits of the structure. Round 3 found 1 high, 4 medium and 3 low points, all fixed: a late replacement made from a copy of the item was missed, broken node trees could make the tool run out of memory, and damaged image headers, a name that is twice in one JSON object and half of a surrogate pair were not refused. Round 4 found 2 medium points, both fixed: an empty or wrong list and a default scene that does not exist were not refused. Round 5 was clear, with 2 low points, both fixed. Round 6 was clear with 1 low point, fixed, and round 7 was clear with none. That makes 52 different points.
- **Gates on `main`** (2026-12-27): lint, 5,140 C# tests with 90.13 % line coverage, Rust tests with 92.34, 91.21 and 97.60 % line coverage, `make docs`, 15 of 15 AOT samples and `make aot-check-mobile` pass. The tool's last fix, in one error message, came after they started; its own 54 tests ran after it. Retries: Rust coverage passed on the third try (a compile problem with macro libraries on this Mac). `AllocationTests.ImportedPopulationRendersWithPointerInputThenDrainsToIdle` saw 48 B once, then passed 7 of 7 repeats, two of them with its whole group under coverage; the cause is not known, and these commits do not change the code it renders with. Sample M0 missed its startup limits twice and then passed.
- **Limit that stays:** the pinned encoder takes at most 12.5 million pixels and cannot shrink an image first, so a 4096×4096 image stays PNG or JPEG with a warning.
- **Not checked:** Windows and Linux builds. Part 3 checked an optimized model on both phones ([below](#model-gallery-f3a-4-part-3)).

## Model gallery (F3a-4 part 3)

On `main` as `b6d01a8`, 2026-12-27, with both approvals. Route 34, *Model gallery*, shows SciFiHelmet, FlightHelmet and Fox with `<Gltf>`: load, cancel, a broken source, a texture purge, an independent copy and removal. `RAVIA_M10_BENCH=gallery` opens it at start. FlightHelmet and Fox are committed as `tools/ravia-model` wrote them, with source, licence and hashes beside each file, and listed as `RaviaModel` with `Optimize="false"`, so the build needs neither Node nor a network.

- **Bug found and fixed:** the glTF loader lit every normal map upside down. Ravia derives tangents from the texture coordinates; r186 changes the sign of `normalScale.y` in that case, because v points down in glTF, and Ravia did not. It has been wrong since F3a-2 (`40a6dc6`) and also applied to the clear coat normal map. Nothing had compared a glTF normal map with r186 before.
- **The page against three.js r186** (same files, 512², Chrome 159, limit 0.1 % of the pixels above ΔE 2; two runs of r186 gave the same bytes): FlightHelmet 0.066 %, SciFiHelmet 0.000 %, Fox 0.000 %. `ThePageLooksAsInThreeJs` draws the page's own scene, camera, lights, tone mapping (ACES) and transparent background; the reference repeats them from `views.json`. SciFiHelmet is compared without the tangents of its file (see below).
- **Effect of the fix**, measured before that with each model alone, seen from close by and without tone mapping:

| Model | Before the fix | After | r186 without the tangents of the file |
|---|---|---|---|
| FlightHelmet | 3.528 % | 0.078 % | 0.004 % |
| SciFiHelmet | 11.637 % | 0.759 % | 0.000 % |
| Fox | 0.001 % | 0.001 % | 0.001 % |

- **Limit that stays:** Ravia does not draw the tangents that a file brings. That is all of the 0.759 % for SciFiHelmet, so its committed reference hides them from r186 (`derivedTangents` in `views.json`). The operator accepted this on 2026-12-27 until Ravia draws supplied tangents. FlightHelmet and Fox are compared with the unchanged file. FlightHelmet is close to the limit (0.066 of 0.1 %), so a small change of the shaders or another Mac GPU could fail it. The reference also sets FlightHelmet's transmission to 0 (M10f).
- **Models:** FlightHelmet 48,392,569 B in 17 files to one file of 6,252,732 B with 512² textures, 5,243,280 B on the GPU, no phone warning; 74 s to make, twice the same bytes. Fox 162,852 B to 115,768 B, texture unchanged. No scene with very many meshes is covered.
- **Memory while loading**, the highest reservations of a load, taken at every reservation and release and converted to the shares of a phone (32 MiB for loading, 32 MiB for what is kept): SciFiHelmet 24.9 and 21.4 MiB, FlightHelmet 25.1 and 22.6, Fox 16.3 and 0.9. Each job first takes the whole share and then returns what it does not need; those grants are left out, because their size only follows the platform. The first number therefore leaves out the time before a job returns the rest, and for Fox the decoding of its PNG. The phones loaded it within their peak limits (115 and 250 MiB).
- **These numbers assume a GPU with ASTC, BC7 or ETC2.** Without any of them the fifteen textures of FlightHelmet become RGBA8, 20.0 instead of 5.0 MiB. A desktop loads that (`WithoutAstcOnlySciFiHelmetFails`). By calculation the highest kept value would then be about 37.6 MiB, more than the 32 MiB of a phone. Not measured on a phone. Vulkan requires one of the three, and iPhones have ASTC.
- **Page error found in review and fixed:** a model that arrived between a tap on *Cancel*, *Unmount* or another model and the next render overwrote the new state, and the canvas drew up to 600 frames for nothing. `AResultThatArrivesAfterTheTapIsIgnored` holds the result back until the tap and fails without the fix. *Cancel* was also ignored when *Unmount*, *Load* and *Cancel* came in quick succession; `TheLastOfTwoTapsInOneFrameCounts` covers it.
- **Changed after a second review** (2026-12-27): the page starts with FlightHelmet, whose Basis textures need no ASTC, and says why SciFiHelmet (ASTC only) fails on most desktop GPUs. While textures are missing or over the limit, the status line gives their number and the canvas rests; before, it drew up to 600 frames and then stopped looking. A settled page allocates 0 B when it renders again.
- **Open, not part of this slice:** Ravia's `OrbitControls` turn the camera to their target only with the first input. In three.js the constructor does it. A camera that does not look at the target from the start therefore jumps at the first drag. The gallery avoids it with a camera at the height of its target. Tracked in [#16](https://github.com/ravia-ui/ravia/issues/16).
- **Review by another model** (2026-12-27, 4 rounds): 0 critical, 0 high, 5 medium and 15 low points, all fixed; the last round was clear.
- **Gates on `main`** (2026-12-27, on the reviewed files): `make docs` and `make aot-check-mobile` pass. **`make ci` failed on one test outside this slice**, `LaneBW3WebGpuTests.WebGpu_Layout_Over64Children_FlexGrow_And_CanvasRoundedClip_ZeroGc` in `Ravia.Web.Tests` (6,560 B instead of 0). It passes alone and with its class, and failed in 15 of 18 repeats of its whole project, with and without parallel tests. That project does not use `Ravia.Three`, and none of the code it uses is changed here. The cause is not known; it is a separate task. All other tests pass, 2,290 of them in `Ravia.Three.Tests`. Line coverage is 90.04 % for C# (merged by hand with the Makefile's script, because the failed test stopped that step) and 92.34, 91.21 and 97.60 % for Rust. `make aot-check` stopped at M0 (frame time p95 12.52 ms, load of the Mac about 69); after that all 15 samples passed one by one, M1, M3a, M14 and M15 on the second start.

### On devices (2026-12-27)

NativeAOT Release builds with a temporary script that worked through the page: every model, the broken source and a good one after it, purge, clone, unmount and 10 s without input. All steps gave the expected status and picture with 0 render errors on the iPhone 13, the Samsung SM-S936B, the iOS Simulator and the Android Emulator. The script called the page's own methods, so the buttons were not touched in these runs. The operator then tried that build by hand on the Samsung and accepted it. The changes after the second review (start model, status line, camera 0.4 units lower) were not run on the iPhone again. The operator tried the final build by hand on the Samsung the same day; FlightHelmet and SciFiHelmet loaded there without errors. *Cancel* was not part of it; only `GalleryTests` covers it. Its last fix came after the device runs. On macOS `GalleryTests` works through the real page with the GPU; the window of the sample was not looked at.

| | iPhone 13 (two runs) | Samsung SM-S936B (two runs) |
|---|---|---|
| Peak until FlightHelmet had loaded the first time | 97.1 and 93.2 MiB | 204 and 204 MiB |
| Peak of the whole tour | 111.6 and 108.8 MiB, limit 115 (while Fox loaded, probably its decoded PNG) | 248.4 and 247.8 MiB, interim limit 250 |
| At the moment the page reports a model as loaded, highest | 104.2 and 104.6 MiB (Fox) | not read |
| 3.5 s later, highest | 80.5 and 80.6 MiB, limit 100 | 248 MiB after the last model, 217 after a return |
| 10 s without input | 0 frames, 3 to 4 ms of CPU | 0 frames; 0 ms of CPU in 20 s |
| Background and return | 5 times, same picture | 6 times, same picture |

**The iPhone limit of 100 MiB after loading applies to the settled value** (operator, 2026-12-27), here 80.6 MiB. At the moment a model is ready it can be higher. On a fresh start SciFiHelmet and FlightHelmet read 77.9 to 95.0 MiB when they are ready. After several models in a row Fox reads about 104 and FlightHelmet about 103.5, and 3.5 s later at most 81. The limit was first set from the highest sample after loading; by that measure this tour would miss it.

The iPhone figures are the process footprint, those of the Samsung `TOTAL PSS`. The target on both stays 110 MiB. The Samsung has less than 3 MiB left below its interim limit after all models were loaded one after another.

## Camera controls face their target (issue #16)

On `main` as `517c49f`, 2026-12-28, with both approvals. Orbit, Map and Trackball controls turn the camera to their target when they are created, in `Update` and after `Reset`, as r186 does. Before, that happened with the first input, so the picture could jump. The default camera of `<ThreeCanvas>` faces the origin from the start, as in R3F.

- `ControlAimTests` compares the first frame, resets, disabled controls and a radius of zero with traces of r186 (`controls.json`).
- It was reviewed and checked together with F4-1; see the next section for both.

## Animation (F4-1)

On `main` as `37db440`, 2026-12-28, with both approvals. `AnimationMixer`, `AnimationAction`, clips, tracks and `AnimationObjectGroup` as in r186, clips of glTF files in `GltfAsset.Animations`, `ThreeState.AddMixer`, and `Motion` on 3D elements. Route 35, *Animation*, shows them; `RAVIA_M10_BENCH=animation` opens it at start. The operator tested the page and the camera pages by hand on macOS. **Not run on phones or emulators**; `make aot-check-mobile` only builds for them.

- **Against r186:** 11 recorded runs and a file with every interpolation match within 1e-5 (`MixerTraceTests`). The names that a glTF file gives its objects match traces of `GLTFLoader`.
- **Zero-GC and idle:** 0 B per warm frame with playing clips, blends and `Motion`; a canvas rests when nothing moves.
- **Review:** nine rounds by another model (gpt-6.3-astra, high) over #16 and F4-1 together. All findings were valid and are fixed. The fixes of the four low ones from the last round (two in the documentation, two about steps of more than 2³² rounds) were not reviewed again.

| Check on `main` | Result |
|---|---|
| `make ci` | Passed. 2,547 tests in `Ravia.Three.Tests`; C# merged coverage 90.09 %; 99.6 % of the changed C# lines |
| `make docs` | Failed once, then passed without a change (2,172 pages). The first run did not find the new page `three/animation`; the content cache in `learn/node_modules/.astro` got it only during that run |
| `make aot-check-mobile` | Passed |
| `make aot-check` | **No complete run passed.** M0 to M2a2 passed in both runs, M2b failed in both. M2b then passed alone, and M2c to M16 passed in a separate run, all with the same target. M3a (swapchain 80.91 ms) and M3b (swapchain 75.52 ms, first frame 128.99 ms) needed the allowed second attempt. The operator accepted this |

**M2b memory.** Both failures were idle memory, 45.33 and 45.31 MiB against the limit of 45 MiB. The binary has no 3D code. Started directly, the same code reads about 39 MiB: all of about 60 runs stayed within the limit. `footprint` shows what differs: about 3 MB of unmapped graphics memory that the driver has not freed yet, and about 3 MB that it has not marked as reclaimable yet. In 3 of 38 runs that memory was still there 1.5 s after the start and gone when the check measured. In the second full run, M0 to M2a2 read 5.5 to 8 MiB more than in the first as well. The Mac was busy with other work (one-minute load 23 to 35 around the second run); whether that is the cause is not known. The limit and the measurement are outside Lane F and were not changed.

## Precompressed KTX2 (F3a-3 step 3a)

Branch `lane/f-m10c-x`, 2026-12-20, not landed. Step 3a covers precompressed ASTC 4×4, BC7, ETC2 RGBA8 and RGBA8 KTX2 files, `KTX2Loader`, and glTF `KHR_texture_basisu` through `GLTFLoader.SetKTX2Loader`. Basis Universal (step 3b) is not implemented.

- **Tests** — `cargo test -p ravia_three` passes 130 tests, and the `ffi_three` tests in `ravia_native` pass 35. Clippy pedantic and nursery is clean. `Ravia.Three.Tests` passes 1,566 tests, which include macOS pixel comparisons for all eight vkFormats, recipe purge and re-open, two renderers sharing one recipe, budget refusal, and 0 B over 120 warm frames of 1,000 meshes (half of them clones with cloned compressed textures) during colour-space toggles. Line coverage of the new managed files is 94.5%. Rust line coverage is 95.8% for `ktx2.rs`, 98.9% for `levels.rs` and 97.7% for `textures_compressed.rs`. The Learn docs build has no warnings.
- **macOS NativeAOT** — M10 publish produced no trim or AOT warnings. `--smoke-check` passed on the first try: first frame 22.83 ms, 120 frames at a mean of 1.461 ms, 0 B of GC allocation, a 64.81 MiB footprint. The paused app used 0.0% CPU over 10 s.
- **iOS Simulator** (iPhone 17 Pro, iOS 26.1) — Route 32 showed `Astc4x4 7L · Bc7 7L · Etc2Rgba8 7L · Rgba8 7L · Basis Unsupported` and four mip-coloured strips. They redrew after Purge. Routes 31, 301 and 302 still worked. The app used 0.0% CPU while idle over 10 s.
- **Android Emulator** (`Ravia_Fast_API35`, host GPU, Vulkan) — Route 32 showed the same result and strips. After Purge the strips re-opened from their source. Routes 31 (glTF pair), 301 and 302 still worked. CPU ticks did not change over 10 s idle on route 32 or route 302.
- **Not run** — The Q4 DamagedHelmet-KTX2 fixture, the route-32 helmet toggle and the §11 memory gate are not run, because Q4 is still open. The `learn/` site build and its nav entry are also not done: `learn/astro.config.mjs` is shared, and the integrator must add `three/ktx2-textures`.

## Basis Universal transcoding (F3a-3 step 3b)

Branch `lane/f-m10c-x`, 2026-12-21, not landed. Step 3b adds the unmodified Basis Universal `v2_50` transcoder and its Zstd decoder (`native/ravia_three/third_party/basisu/`, SHA-256 in `MANIFEST.md`) behind the default `basisu` feature of `ravia_three`. It transcodes ETC1S/BasisLZ and UASTC (raw or Zstd) KTX2 files to ASTC 4×4, BC7, ETC2 RGBA8 or RGBA8.

- **K17 allocation bound** — Every transcoder allocation goes to a per-job counting arena capped by a closed-form bound computed from validated header and global-data fields. A refused allocation returns `Limit` and never aborts: a vendored container that cannot grow calls `container_abort`, whose message write the wrapper turns into a `longjmp` back to the transcode entry, and the arena then frees every block the skipped frames owned. A test refuses the allocation sequence at about 100 points per file (UASTC raw and Zstd, ETC1S) and gets `Limit` with no abort each time. The own LDR-only init allocates 0 B. Upstream init would keep about 15.5 MB of HDR/XUASTC tables resident; the LDR-only init gives byte-identical outputs. The seeded mutation corpus ran 60,000 Release rounds on macOS: 17,039 transcoded, 42,961 rejected, 0 aborts, worst peak/cap 0.596. The corpus was not run on iOS or Android.
- **T2** — Stripped Release arm64 `libravia_native.dylib` (`three`) grew by 762,744 B (+0.73 MiB) with `basisu`.
- **Tests** — `cargo test -p ravia_three --lib` passes 141. Clippy pedantic and nursery and rustfmt are clean. Rust line coverage: `basis.rs` 96.9%, `basis_arena.rs` 98.6%, `ktx2.rs` 98.0% (vendored code excluded, G5). The `Ktx2` managed tests pass 50, including Basis transcoding per mask and the pre-ready RGBA8 → device retarget. They also cover purge re-open in the retargeted format, a missing source that keeps RGBA8, standard glTF `KHR_texture_basisu` (pre-ready upgrade, re-open and close from the model's document), a re-transcode after a device change, a retained-partition `Limit`, and 0 B over 120 frames both while an upgrade is in flight (RGBA8 drawing) and after it (resident). The managed format choice is pinned to native's for every mask.
- **macOS NativeAOT** — The M10 publish has no trim or AOT warnings, after adding `-lc++` to the three-flavour static link (the transcoder is C++). `--smoke-check` passed: 120 frames at a mean of 1.496 ms, 0 B GC, a 65.59 MiB idle footprint. The paused app used 0.0% CPU.
- **iOS Simulator** (iPhone 17 Pro, iOS 26.1) — Route 32 showed `… · uastc→Astc4x4 7L · etc1s→Astc4x4 1L`, with the UASTC palette strip and the ETC1S photo (before the review fixes, which removed the ETC1S strip: the ETC1S file is now test-only). They redrew after Purge. Routes 31 (pair), 301 and 302 worked. Idle CPU was 0.0%.
- **Android Emulator** (`Ravia_Fast_API35`, host GPU) — Route 32 showed the same, and the strips redrew after Purge. Routes 31, 301 and 302 worked. CPU ticks did not change over 10 s idle.
- **After the review fixes** — `cargo test -p ravia_three --lib` passes 143 (`basis.rs` 97.4%, `basis_arena.rs` 97.8%). `Ravia.Three.Tests` passes 1,585 (KTX2 files 91.7–100%). The iOS buildTransitive targets now pass `-lc++`; `make build-ios-three` linked. macOS `--smoke-check`: the first run failed on timing only (swapchain 375.8 ms at host load ~125), and the rerun passed (first frame 33.8 ms, 0 B GC over 120 frames, idle 0.0%). iOS Simulator and Android Emulator route 32 showed `Astc4x4 7L · Bc7 7L · Etc2Rgba8 7L · Rgba8 7L · uastc→Astc4x4 7L`, redrew after Purge, idle 0.0%. The first Android run lost its system server under host load ~200; the rerun passed. On the simulator the BC7 strip draws white (the existing fallback, not in scope).
- **Abort path without `longjmp`** (delta review of the fixes, 2026-12-21) — The wrapper translation unit alone now builds with C++ exceptions (`/EHsc` on MSVC): the redirected `container_abort` message write throws a private tag type, the vendored frames unwind and run their destructors, and every `extern "C"` entry catches everything, so nothing reaches Rust. This removes the formally undefined `longjmp` over frames with non-trivial destructors. An abort during the one-time init now returns a failure (`Limit`) instead of terminating. Refusal messages on stderr are dropped. `astc_ldr_t::g_base_ofs_nudges`, the only global vector grown after start-up, is built only by the XUASTC init this wrapper never calls. The K17 sweep refuses every byte of the peak for the two UASTC fixtures and about 400 points for ETC1S: every refusal returns `Limit`, some unwind through code 3, and no block stays live afterwards. T2: `__TEXT` +16 KiB (unwind and exception tables), stripped dylib −37 KB versus the `longjmp` build.

**ETC1S fixture replaced on 2026-12-21.** The Kodak image used until then had no stated licence, so it was removed. `helmet-etc1s.ktx2` is a CC0 crop of the SciFiHelmet normal map at the same size and layout. It has 2,980 endpoints and 7,468 selectors, against 3,867 and 16,086 before, so the codebook memory test covers smaller codebooks. Its expected outputs come from the full upstream initialization, and the shipped LDR-only initialization matches them.

## SciFiHelmet acceptance model (F3a-3, current)

On 2026-12-21 the operator replaced DamagedHelmet with [SciFi Helmet](../../samples/Ravia.Samples.M10.Shared/Assets/SciFiHelmet-astc.md) (CC0-1.0), which can be committed. The four sections that name DamagedHelmet below are **historical**: their numbers stand for that model only, and its local fixture and scripts are gone.

**Result: the iPhone 13 misses the ≤110 MiB gate, and the review fixes are not the cause. In an [A/B with a fresh install before every run](#iphone-13-ab-both-builds-miss-on-a-fresh-install-current), `be2ee52` (before the fixes) missed in 4 runs of 5 and `cb817fe` (with them) in 2 of 5: lifetime peak 111.1–111.8 MiB in the misses and 105.6–106.1 in the others. The earlier three runs of `be2ee52` all passed at 105.8–105.9. Before the rebase it was 105.9–106.5, and 112.0–115.3 before memory fix F3. The Samsung SM-S936B still fails: at least 289.6–290.3 MiB TOTAL PSS, measured before F3.** No quality setting or cap was changed, and the bench protocol is the same. The new model is heavier: 70,074 vertices and 3.48 MiB of geometry, against 0.53 MiB before. It has four textures instead of five and no emissive map.

### Fixture

The committed GLB is 9,240,988 B (SHA-256 `004342d7411b712a1c9a651c3be78619a6eb4bdd99646618ad69ef28f623baeb`): 3,643,848 B of unchanged geometry and four 1024² ASTC 4×4 KTX2 chains of 1,398,128 B. Two generator runs gave identical bytes. Encoder checks prove raw channel values and top-row-first blocks.

| Texture | Role | Levels | PSNR L0 / worst level vs its source level |
|---|---|---|---|
| baseColor | sRGB, linear-light box filter | 11 | 49.4 / 36.7 dB |
| metallicRoughness | linear | 11 | 37.8 / 31.9 dB |
| normal | renormalised | 11 | 35.1 / 32.1 dB |
| occlusion | linear | 11 | 48.3 / 44.2 dB |

Three views rendered from the committed file and from the original PNG model match at 47.8, 47.1 and 43.5 dB; the same views upside down reach only 17–19 dB. This one-off check is not a committed test.

- **Size** — 9.24 MB in the desktop and iOS apps. The APK holds it compressed (5.3 MB) and unpacks 9.24 MB into the app cache on first use. The `Ravia.Three` and `Ravia.Three.Addons` packages do not contain it.
- **Host memory** — GPU textures 5,592,512 B (5.33 MiB), and no texture bytes stay in CPU memory. The asset ledger keeps 7,635,033 B after upload: it charges the geometry twice, once as accessor arrays and once as attributes. A `.gltf` with a geometry-only `.bin` used to keep that file too (11,282,629 B); the loader now frees every section nothing reads again, which leaves 7,638,645 B.
- **Phones refuse the GLB as one file.** The first Samsung run ended with `Load failed · Limit`. `GLTFLoader` reads each file into a buffer of a quarter of its 32 MiB mobile working budget, so any file of 8 MiB or more fails. No document said so; the Learn page now does. The routes open byte ranges of the same GLB as a `.gltf` and two `.bin` files, which stays inside every cap. An app that ships a GLB this large must split it.
- **All phone figures use this split layout.** It costs 2,284 B of retained asset memory against the single GLB (7,637,317 B). The geometry shares its `.bin` with the first image, so the loader already freed that file before F3: the split was not the cause of the iPhone miss.

### iPhone 13 A/B: both builds miss on a fresh install (current)

Clean Release builds of `be2ee52` (A, before the review fixes) and `cb817fe` (B, with them), alternated in the fixed order A B B A A B B A A B. The app was uninstalled and installed again before every run. Same phone, signing, protocol and quality as before; measured 2026-12-21. The managed assemblies carry the named commit, and the native library was rebuilt for each. MiB. All ten runs were valid and none was replaced.

| Run | Build | Lifetime peak (gate) | Graphics at `gltf-loaded` |
|---|---|---|---|
| 1 | `be2ee52` | **111.3 (miss)** | 33.7 |
| 2 | `cb817fe` | **111.1 (miss)** | 33.8 |
| 3 | `cb817fe` | 105.9 | 27.9 |
| 4 | `be2ee52` | 106.1 | 27.9 |
| 5 | `be2ee52` | **111.8 (miss)** | 34.2 |
| 6 | `cb817fe` | **111.2 (miss)** | 33.7 |
| 7 | `cb817fe` | 105.6 | 27.9 |
| 8 | `be2ee52` | **111.6 (miss)** | 34.1 |
| 9 | `be2ee52` | **111.7 (miss)** | 34.2 |
| 10 | `cb817fe` | 106.1 | 27.9 |

- **The review fixes did not introduce the jump:** the build without them shows it too. Five runs per build are too few to say that either build misses less often.
- **There are two outcomes and nothing between them:** about 28 MiB of graphics memory at `gltf-loaded` and a peak near 106, or about 34 MiB and a peak near 111.5. The engine's own counters are the same in both (52.2 MiB device, 7.8 textures, 39.4 targets), so the extra 6 MiB is memory the engine does not count.
- **It appears to belong to the first launch after an install.** All ten runs finished the glTF load at about 10.20 s. So did run 1 of each earlier set of three (`a5f40e3`, `be2ee52`, `cb817fe`), while their runs 2 and 3 finished at about 10.10 s. In that slower group 7 runs of 13 missed; in the faster group 0 of 6 did. The install history of the earlier sets was not logged, so their grouping rests on the timing.
- **The mechanism is not known.** Work the system does only on a first launch, such as compiling shaders without a cache, would fit but was not tested. No fix was attempted.
- The app was uninstalled afterwards.

### iPhone 13 with the review fixes, first three runs

Clean Release build of `cb817fe`, which adds both rounds of [code review fixes](#code-review-fixes) to `be2ee52`; the managed assemblies built into the app carry that commit, and the native iOS library was newer than every native source. Same phone, signing, protocol and quality as before; measured 2026-12-21. MiB, no baseline subtraction. The gate is the kernel's lifetime peak; the phase columns are sample maxima. All three runs were valid and none was replaced.

| Run | Lifetime peak (gate) | Max sampled | Empty canvas | Load | Warm | Orbit | Pause | Purge |
|---|---|---|---|---|---|---|---|---|
| 1 | **111.4 (miss)** | 97.5 | 66.4 | 94.9 | 85.8 | 94.4 | 91.2 | 97.5 |
| 2 | **105.9** | 96.1 | 69.0 | 91.9 | 85.6 | 94.5 | 91.2 | 96.1 |
| 3 | **106.3** | 97.6 | 69.6 | 92.2 | 85.9 | 94.5 | 91.3 | 97.6 |

- **Run 1 misses the gate by 1.4 MiB.** In every run the peak is reached during the cold load, between the `gltf-loaded` sample and the next one; no later phase raised it. At `gltf-loaded` run 1 already held 34.2 MiB of graphics memory, against 28.1 and 28.3 in runs 2 and 3 and 28.4 on `be2ee52`, so its footprint there was 90.7 MiB instead of about 85. Runs 2 and 3 match the earlier `be2ee52` runs. The later [A/B](#iphone-13-ab-both-builds-miss-on-a-fresh-install-current) shows the same jump without the review fixes.
- **Textures come back after the purge** in every run: within one second and 8 frames the renderer reports the same 6 textures and 8,213,952 B as before it, the same figures as on `be2ee52`. Views of one image are now counted once, but SciFiHelmet draws each of its images once, so no count changed.
- The pause drew 0 frames in every run, every run reached the end of the protocol with no load failure, and the app was uninstalled afterwards.

### iPhone 13 on the rebased branch, before the review fixes (superseded)

**These figures belong to `be2ee52`**, which does not contain the code review fixes; the current figures are [above](#iphone-13-ab-both-builds-miss-on-a-fresh-install-current). All three runs passed, but the later A/B shows that this build also misses the gate.

Clean Release build of `be2ee52`, which includes F3 and its [review fixes](#f3-review-fixes); the managed assemblies built into the app carry that commit. Same phone, signing, protocol and quality as before. MiB, no baseline subtraction. The gate is the kernel's lifetime peak; the phase columns are sample maxima. All three runs were valid and none was replaced.

| Run | Lifetime peak (gate) | Max sampled | Empty canvas | Load | Warm | Orbit | Pause | Purge |
|---|---|---|---|---|---|---|---|---|
| 1 | **105.9** | 96.8 | 66.6 | 91.8 | 85.6 | 95.6 | 91.1 | 96.8 |
| 2 | **105.8** | 97.0 | 68.6 | 91.5 | 85.3 | 93.2 | 90.6 | 97.0 |
| 3 | **105.8** | 95.7 | 68.7 | 91.6 | 85.4 | 94.2 | 90.7 | 95.7 |

- The peak is reached during the cold load; no later phase raised it. The margin is 4.1–4.2 MiB.
- **Textures come back after the purge** in every run: within one second and 8 frames the renderer reports the same 6 textures and 8,213,952 B as before it. A purge sets both counters to 0, so equal values mean new uploads; no sample caught the 0 itself. The protocol records no pixels, so it does not show that the picture is the same (host tests do).
- The pause drew 0 frames in every run. The build contains the recovery fix `9b9e300`, but the protocol forces no memory refusal and records none, so that path is covered only by host tests. The app was uninstalled afterwards.

### iPhone 13 after F3, before the rebase (superseded)

**These figures belong to a Release build of `a5f40e3`**, which contains the F3 fix `97ad104` and the split-file fixture, but not the [review fixes](#f3-review-fixes) below. Same phone, signing, protocol and quality as below. MiB, no baseline subtraction. The gate is the kernel's lifetime peak; the phase columns are sample maxima. All three runs were valid and none was replaced.

| Run | Lifetime peak (gate) | Max sampled | Empty canvas | Load | Warm | Orbit | Pause | Purge |
|---|---|---|---|---|---|---|---|---|
| 1 | **105.9** | 95.9 | 66.9 | 91.9 | 85.7 | 94.5 | 91.1 | 95.9 |
| 2 | **106.0** | 95.7 | 68.9 | 91.7 | 85.5 | 94.2 | 90.8 | 95.7 |
| 3 | **106.5** | 97.5 | 69.7 | 92.3 | 86.0 | 94.6 | 91.3 | 97.5 |

- **The peak is now the cold load.** It was reached before the load phase ended, and no later phase raised it. The samples miss its exact moment. The margin is 3.5–4.1 MiB. The load peak itself did not drop (106.0–106.3 before), so the next saving would have to come from there.
- **The purge** peaks at 95.7–97.5 sampled, against 106.3–112.3 before. The kernel counter only shows that it stayed below 106.5.
- The pause drew 0 frames in every run. After the last unmount 45–48 MiB stays, as before. The app was uninstalled afterwards.

**What F3 removed**

| Held in memory | Size | Evidence |
|---|---|---|
| Four uploaded texture chains as unreachable managed arrays, until the next full collection. A purge then allocated four more. | 5.3 MiB | Measured: warm managed heap 14.7 → 9.5 MiB |
| The geometry staging block, rounded up to 4 MiB and kept for the life of the renderer | 4.0 MiB | Measured: named by `malloc_history` on macOS, gone after the fix; warm iPhone malloc 21.6 → 17.6 MiB |
| All four re-opened chains at once during a purge | up to 5.3 MiB, now 1.3 | One at a time is tested on the host; the share on the phone is inferred |

Chains now live in unmanaged memory and are freed at the upload. A renderer re-opens one chain at a time. The staging block is freed after a one-off upload and kept while geometry streams. Tests cover the byte bound over two purges, identical pixels, a failed, hidden, closed, cancelled or limited image on the way, 0 B warm frames and an idle loop afterwards. They also found that a `KTX2Loader` file hitting an admission limit during a purge failed for good; it is now retried like a glTF image.

### F3 review fixes

An independent review of F3 on 2026-12-21 found three faults in the recovery after a purge. They are fixed; none was seen on a device.

- **A static scene could stay without its textures.** When admission refused the memory for a re-open, nothing asked for another frame, so that image and those waiting behind it stayed on the default texture until the next input. A new test failed on the old code. The renderer now schedules one wake-up at the retry time. It polls nothing, has no timer armed when no image waits, and cancels it on dispose, unmount, background, critical memory pressure and device loss.
- **An image that can never fit was retried for ever.** A request larger than a whole memory partition, or a Limit of the file itself, now fails at once (`ReopenFailed`). A shortage caused by other work is still retried without end, after 250 ms at first and then twice as long each time, up to 8 s. An image that backs off does not hold back the others.
- **A finished re-open could leak at shutdown.** If the dispatcher accepted the delivery and never ran it, the bytes and their charge stayed. The end of the loading manager now returns both.
- Fixing the first also showed that a re-open overtaken by a format change woke nobody; it now does.

**Effect on the iPhone figures:** still one payload at a time and no new buffers. The load path, which sets the peak, is unchanged; a re-open adds one small object, and a refusal one timer per renderer. The runs on `be2ee52` confirm it: the peak is 105.8–105.9 MiB.

**Left in place:** the loader keeps the source vertex values (`GltfAttribute.Values`, public) next to the editable render attributes, 3.2 MiB for this model. Sharing one array would let an edit change the source values.

### Code review fixes

A code review of the landed copy on 2026-12-21 found ten faults. They are fixed in `8ea30d0`–`3e96a72`. **These fixes have run on the iPhone 13 only** (route 33 on `cb817fe`, [figures](#iphone-13-with-the-review-fixes-first-three-runs)); the Samsung phone, the simulator and the emulator have not run them.

- **One image, one GPU texture.** Two views or clones of a KTX2 image drawn together used to upload it twice, although the plan (K14) and the Learn page say they share. They now share one texture per renderer, each with its own colour view and sampler, and the bytes count once until the last view goes. The record keeps its size and ABI version 5: a new texture flag (bit 3) makes `data` the slot to share. Tests cover purge, a new device, a format change, both disposal orders, the budget, a lost frame and 0 B warm frames. An RGBA8 file without levels still uploads once per view, as documented.
- **Fallback images** that only KTX2 textures name are no longer decoded. Their pixels held the loader's memory and made the next load fail with `Limit`.
- **Two renderers without a common block format** settle on RGBA8 instead of transcoding against each other.
- **A second transcode refused for memory** is retried like a re-open, with the same delays and single wake-up.
- **A re-open overtaken by a format change** no longer blocks recovery when it fails.
- **Transport errors** of `KTX2Loader` now carry `HttpFailure` or the new code `LoadFailed`.
- **Tools and samples:** the memory run stops its sampler after a failed load, route 32 shows the helmet's GPU memory after its upload, and the Android report runs without GPU data.

**Checks on `3e96a72`:** `Ravia.Three.Tests` 1,670/1,670, `cargo test -p ravia_three` 153/153 and the native `ffi_three` tests 35/35. Clippy and both formatters are clean. The macOS NativeAOT publish has no trim or AOT warnings and its smoke check passed on the first attempt: first frame 25.15 ms, 120 frames at a mean of 1.462 ms, 0 B GC, 0 idle frames, 63.19 MiB idle. The iOS and Android heads build in Release.

**Second review, of these fixes.** It found nothing critical or high. Its findings are fixed in `89d42e1`–`daaf4f5`, each with a test that failed first except the comment. **These fixes have also run on the iPhone 13 only** ([figures](#iphone-13-with-the-review-fixes-first-three-runs)); the Samsung phone, the simulator and the emulator have not run them.

- A view that moves from a shared KTX2 image to an ordinary image of the same size no longer writes into the texture the other views draw, and the bytes stay counted.
- After a format change under a tight budget, a view that had to wait gets one more frame, so a static scene is complete. When the budget is really full the scene still goes idle at 0 frames.
- When the slot that counts a shared texture goes, the next one keeps how recently any view was drawn, so eviction does not take a texture drawn in the last frame.
- A renderer that cannot sample a format no longer frees bytes another renderer asked for (42 reads in 40 turns before, at most 2 now) and no longer hides a failed re-open. The bytes are freed once the other renderer has uploaded them or is disposed. If it stays alive but stops drawing the image, they stay in memory.
- A stream that breaks because the load was cancelled ends as cancelled.

**Known limit:** once renderers without a common block format have settled on RGBA8, that image keeps the common format, even after one of them is gone.

**Checks on `daaf4f5`:** `Ravia.Three.Tests` 1,677/1,677 including the 0 B warm-frame tests, `cargo test -p ravia_three` 154/154 and `ffi_three` 35/35. Clippy (`ravia_three`) and both formatters are clean; every touched C# file has 91.0 % line coverage or more. The macOS NativeAOT smoke check passed on the first attempt: first frame 22.16 ms, 120 frames at a mean of 1.773 ms, 0 B GC, 0 idle frames, 76.36 MiB idle (63.19 in the run above; the gate is 90, and the difference was not investigated). The iOS and Android heads build in Release with 0 errors. Rust coverage and `make docs` were not run.

**Third review (`512fd38..7a4326c`):** no critical or high finding, one medium. The recency rule above also counted the view that was leaving, so a hidden view could keep a texture nobody draws and the new image did not fit. Only the views that stay count now. The test for it showed a second defect: evicting the hidden view's texture also evicted the view that was uploading its replacement in the same frame. Both are fixed; two test cases failed first, and each of the two guards turns one of them green. The shared-texture tests now collect renderers earlier tests dropped before they take their byte baseline, because one of them failed once in a full run for that reason. `Ravia.Three.Tests` 1,679/1,679 (run in two halves), formatter clean.

**Fifth review (`cb817fe`, 2026-12-21).** Six findings, all valid and fixed, each with a test that failed first except the test-only one. **These fixes have not run on a phone, simulator or emulator.**

- An ordinary RGBA8 image that replaces an explicit RGBA8 chain gets a texture of its own. Reusing the chain's texture failed GPU validation as soon as mipmaps were generated, and could keep an sRGB view for linear data.
- A renderer that finds another one's retarget in flight is woken when it ends, also when it fails. Before, a static view could stay on the default.
- An obsolete re-open whose delivery is abandoned no longer fails the newer chain.
- The known limit of the fourth review is gone: after a failed submit in a frame that evicted a shared texture, the view that still holds it counts its bytes. The test measured 368 B on the GPU against 0 B counted before the fix.
- `CompressedTexture.Clone()` works after the source was replaced by an ordinary image.
- A route test returns its memory reservation when an assertion fails.

**Sixth review (of these fixes):** one medium and one low finding, both fixed; the re-check was clear. When two of three views were replaced in one lost frame, one kept a link to the wrong owner, and its bytes could go uncounted (two test cases failed first). The list of renderers to wake is now copied before it is read outside its lock (no test: the window is tiny).

**Seventh review (2026-12-22):** one medium finding, valid and fixed. When the view that counts a shared texture was refused in a lost frame while the other view was getting a new image, and that image was then taken back, the retry counted 0 of 368 bytes. Two of the four test cases failed first.

This was the fifth review round with a bug in this bookkeeping, so a randomized test now covers it: two to four views of two shared images go through random image changes, refusals, disposals (between frames and inside one), evictions, tight budgets and lost frames, and after every frame that native took, both sides must count the same bytes. It found one more bug, also with ordinary images and older than this slice: a texture that was disposed and evicted in the same frame was released twice, so two later textures got the same slot and one was missing.

**Eighth review (2026-12-22):** one medium finding, valid and fixed: the first fix for that double release returned the bytes too early when the texture was disposed inside a canvas callback, because native keeps it until the next submit.

- **A related gap, found while fixing it:** when one of two sharing views was disposed inside the frame and the other was refused, replaced or evicted in that frame, the bytes were not counted for one frame.
- **One rule now covers all of these:** a texture queued for release keeps its bytes until native has confirmed the release. A texture that needs that room therefore waits one frame longer when the old one was idle and disposed just before; the redraw is requested automatically.
- **Evidence:** the new tests failed first. 10,000 random episodes ran clean; the normal suite runs 1,600. Four of the bugs were put back one at a time and the normal random run caught each. Three others are caught only by their own tests: the shared-view eviction, the "leaving" counter and the sixth review's bug (the last not repeated for this version).

**Ninth review (2026-12-22):** one low finding, valid and fixed. When a large group of views sharing one texture was disposed at once, the bytes passed from view to view and each step searched the whole release queue. With 1,500 views that one frame took 5.9 s in a Debug build. Views that leave together no longer take over from each other: the whole test now takes 0.13 s, with the same byte counts. The 10,000 random episodes were repeated on this code and ran clean; putting the earlier bugs back was not.

**Checks on the final code:** `Ravia.Three.Tests` 1,709/1,709 (run in two halves), `cargo test -p ravia_three` 155/155 and `ffi_three` 35/35. Clippy (`ravia_three`) and both formatters are clean.

**Effect on the iPhone figures:** none was expected: SciFiHelmet draws each of its four images once and has no fallback images, so the load that sets the peak does the same work. Measured on `cb817fe`, two runs match `be2ee52` and one misses the gate at 111.4 MiB, with more graphics memory held at the end of the glTF load. The [A/B](#iphone-13-ab-both-builds-miss-on-a-fresh-install-current) shows the same miss on `be2ee52`, so the fixes did not introduce it.

### iPhone 13 before F3 (superseded)

Same phone, signing, protocol and quality as the historical gate runs (iOS 26.6.1, DPR 1.5, 4× MSAA, 585×1107), Release build of `c88fdc8`. MiB, no baseline subtraction. The gate is the lifetime peak; the phase columns are sample maxima.

| Run | Lifetime peak (gate) | Max sampled | Empty canvas | Load | Warm | Orbit | Pause | Purge |
|---|---|---|---|---|---|---|---|---|
| 1 | **115.3** | 106.3 | 69.1 | 99.7 | 93.5 | 102.2 | 98.8 | 106.3 |
| 2 | **112.3** | 109.6 | 69.1 | 99.8 | 93.6 | 102.4 | 98.9 | 109.6 |
| 3 | **112.0** | 109.4 | 69.0 | 99.6 | 93.3 | 102.2 | 98.7 | 109.4 |
| 250 ms sampling | **112.4** | 112.3 | 68.9 | 99.6 | 93.7 | 102.3 | 99.0 | 112.3 |

- **Only the purge goes over.** The kernel counter read 106.0–106.3 when every earlier phase had ended, and passed 110 during the purge phase. In runs 1–3 no sample caught that moment, so placing it at the re-open itself is inferred; the 250 ms run sampled 112.3 there. The miss is 2.0–5.3 MiB.
- **Where the growth is.** At the end of the warm phase the app uses 8.4 MiB more than with DamagedHelmet: 4.5 of managed heap, 3.1 of malloc and 0.5 of graphics memory; the last 0.3 is not attributed. The first explanation, larger geometry, was incomplete. The geometry is only 2.95 MiB larger, but it was held three times: two managed copies (+5.9, less 1.4 of smaller texture chains, matches the heap) and the staging block, 4 MiB instead of 1 (matches malloc). Both matches are arithmetic, not a per-object measurement on the phone.
- The pause drew 0 frames in every run. After the last unmount 45–48 MiB stays, as before. The first of the four launches was stopped by a mistake in the host script and replaced by the third row.

### Samsung SM-S936B (current, 2026-12-25)

Measured again on the F3b-5 branch (`ec4f9ee` plus Part A), after the GPU allocator change `f9c745c`. Same page, model, drawable (576×1087, DPR 1.5, 4× MSAA) and phases as below; about 1,960 dumps per run, at most 0.13 s apart. MiB of TOTAL PSS, the largest dump of each phase.

| Run | Max TOTAL PSS (gate) | Empty canvas | Load | Warm | Orbit | Pause | Purge | No canvas, second unmount |
|---|---|---|---|---|---|---|---|---|
| 1 | **239.2** | 182.7 | 234.7 | 217.2 | 230.1 | 223.5 | 239.2 | 163.8 |
| 2 | **232.0** | 184.7 | 227.5 | 213.3 | 228.4 | 221.7 | 232.0 | 164.9 |
| 3 | **235.0** | 181.2 | 230.7 | 215.5 | 230.1 | 223.3 | 235.0 | 167.4 |

The peak is 50 to 58 MiB lower than before, warm about 47 lower. The 110 MiB gate is still missed and stays the open target.

**Interim limit: 250 MiB** of TOTAL PSS at the largest dump of a run on this page and phone, set by the operator on 2026-12-25. The highest peak is 10.8 MiB below it.

All runs are valid, the pause drew 0 frames and the logs have no fatal or `RenderFailed` lines.

| MiB | TOTAL PSS | GL mtrack | EGL mtrack | Native heap | `.so` | Unknown | Gfx dev | Other |
|---|---|---|---|---|---|---|---|---|
| Plain 2D launch, 30 s (three launches: 132.8, 131.6, 131.7) | 132.8 | 5.7 | 49.2 | 14.3 | 24.2 | 32.4 | 0.4 | 6.6 |
| 3D text page, 30 s (largest 185.3) | 175.4 | 38.2 | 49.2 | 19.6 | 25.2 | 33.1 | 1.0 | 9.1 |
| Helmet, purge peak (run 1) | 239.2 | 67.1 | 49.2 | 43.6 | 25.6 | 40.9 | 2.5 | 10.2 |

#### What the plain page is made of (2026-12-25)

One launch, read 10 s after the start (132.3 MiB), next to an empty .NET for Android app with one `TextView` (58.1 MiB). Both contained the probe; without it the empty app needs 51.4 and the plain page 130.4 MiB. The regions come from `/proc/self/smaps`, read by a temporary probe in the app, and the buffers from `dumpsys gfxinfo`. MiB, rounded.

| Part | Plain page | Empty app | Evidence |
|---|---|---|---|
| Window buffers | 49.2 | 9.8 | Five 1080×2340 images of 10,072 KiB: four in the engine's `SurfaceView` swapchain, one in the activity's own window, which lies in front of it, is see-through there and shows only the 1080×135 strip behind the navigation buttons. The engine asks for a frame latency of 1; why it gets four images is not known. |
| Precompiled .NET code | 36.1 | about 15.2 | Held three times: the compressed store (5.6), the unpacked copy in `libxamarin-app.so`'s `.bss` (17.8), and the loaded image (12.7). The composite ReadyToRun image alone is 12.8 MiB on disk. |
| Native heap | 13.1 | 9.3 | |
| Graphics driver | 9.1 | 7.0 | GL mtrack, `kgsl` and the shader compiler library. |
| .NET runtime | 8.7 | 7.6 | `libcoreclr`, `libclrjit` and the double-mapped code memory. |
| `libravia_native.so` | 6.0 | 0 | The flavour with 3D. |
| Android, Java, ICU, stacks | 10.1 | 9.2 | The remainder. |

Managed objects are not a factor: the last collection left 0.3 MiB. The sample contains the 3D demo code, so an app without 3D should have less code; not measured.

**Tried, does not help:** `AndroidEnableAssemblyCompression=false` raised the page to 144.3 MiB (three launches, 144.3 to 144.4). .NET still copies the code, now to the native heap, and maps the larger store as well.

#### NativeAOT is the Release default on both phones (2026-12-25)

Release builds of the M10 and M2c phone apps are NativeAOT now; the tables above were measured with CoreCLR. Both runtimes were built from the same source (`683565a` plus the NativeAOT change) with clean output and the same engine, and measured on the same day. Three runs or more per value, except the M2c memory.

| Samsung SM-S936B, Android 17 | CoreCLR | NativeAOT |
|---|---|---|
| M10 start (`am start -W`), six cold starts | 411 to 420 ms | 366 to 373 ms |
| M10 plain page after 10 s, TOTAL PSS | 128.9 to 129.2 MiB | 90.5 to 90.7 MiB |
| M10 helmet, warm | 212.6 to 213.2 MiB | 171.7 to 173.6 MiB |
| M10 helmet, highest sampled peak | 234.3, 234.4, 235.9 MiB | 189.8, 190.8, 191.3 MiB |
| M2c start, six cold starts | 435 to 449 ms | 377 to 395 ms |
| M2c first page after about 8 s, one reading | 179.0 MiB | 132.6 MiB |
| APK, M10 / M2c | 21.1 / 20.3 MB | 14.9 / 11.0 MB |

| iPhone 13, signed Release build | CoreCLR | NativeAOT |
|---|---|---|
| M10 process start to `Main`, six launches | 49 to 69 ms | 22 to 40 ms |
| M10 process start to the third display frame | 298 to 311 ms | 304 to 312 ms |
| M10 plain page after 10 s, `phys_footprint` | 29.0 to 29.2 MiB | 24.4 to 24.5 MiB |
| M10 helmet, warm | 85.7 to 86.0 MiB | 79.0 to 79.4 MiB |
| M10 helmet, lifetime peak (gate 110 MiB) | 106.2, 106.5, 106.2 MiB | 102.5, 98.9, 99.6 MiB |
| `.app` (`du`), M10 / M2c | 39.2 / 28.9 MB | 26.6 / 16.2 MB |

- **Samsung:** about 39 MiB less without 3D and 44 MiB less at the helmet peak. The 250 MiB interim limit holds with room; the 110 MiB target is still missed.
- **iPhone:** the helmet gate passes in all three native runs. The first picture does not come sooner, because the GPU setup after `Main` takes most of the time.
- **Pages:** all 18 M10 pages and the M2c pages open on both phones as native code, with video, text input with the on-screen keyboard, going to the background and back, and rotation. Taps covered the WebView bridge, native controls and SQLite on both phones, and also audio and the store list on the Samsung. The M2c camera page shows its preview on the iPhone; on the Samsung it fails with both runtimes (see the known issues). Not tried: photos, recordings, purchases, push messages and biometrics.
- **How:** the iPhone values and page checks come from builds with a temporary test driver (scripted touches, a start-time and footprint log), which is not in the repository.

#### Trial: NativeAOT on Android (2026-12-25, before the change)

At that time the Android sample ran on CoreCLR with precompiled code. With `PublishAot=true` set temporarily in its own project file, `dotnet publish -c Release -r android-arm64` succeeded with .NET SDK 11.0.100 and `Microsoft.Android.Sdk` 37.2.65, without errors or trim and AOT warnings, without admin rights and without downloads. The failure noted in the known issues (`XA0009`/`XAPTP7000`) did not appear. Passing the property on the command line fails (`NETSDK1207`), because it reaches the compiler and analyzer projects. MiB of TOTAL PSS.

| | CoreCLR | NativeAOT |
|---|---|---|
| Plain page, 10 s after the start, three launches each | 130.4 to 130.5 | 89.7 to 90.1 |
| 3D text page, settled | 175.4 | 141.0 |
| Helmet, warm | 213.3 to 217.2 (three runs) | 171.1 (one run) |
| Helmet, highest peak | 232.0 to 239.2 (three runs) | 194.6 (one run, during load) |
| Activity start (`am start -W`), three launches each | 393 to 417 ms | 351 to 372 ms |
| APK | 21.1 MB | 14.9 MB |
| Empty .NET app, three launches each | 51.4 to 51.5 | 29.8 to 29.9 |

On the 3D text page touch, the counter, *Turn*, the page menu and all scripts worked, with 0 CPU ticks over 10 idle seconds. Not tried: the other pages, video, camera, plugins, other phones and the Android emulator. The project file was restored.

### Samsung SM-S936B before `f9c745c` (superseded)

Three valid runs of `c88fdc8` (before F3, not repeated), same protocol as the historical run (Android 17, 576×1087, Release arm64 CoreCLR). MiB of TOTAL PSS, the largest dump of each phase. Each run has 416–417 dumps, one every 0.40 s (longest gap 0.44 s). Android has no lifetime peak for PSS, so 289.6–290.3 is a lower bound: a shorter spike between dumps would not show.

| Run | Max TOTAL PSS (gate) | Empty canvas | Load | Warm | Orbit | Pause | Purge | No canvas, second unmount |
|---|---|---|---|---|---|---|---|---|
| 1 | **289.6** | 223.2 | 269.6 | 261.9 | 273.4 | 266.7 | 289.6 | 186.6 |
| 2 | **289.6** | 214.3 | 271.5 | 263.8 | 274.8 | 267.9 | 289.6 | 185.7 |
| 3 | **290.3** | 214.7 | 271.3 | 261.8 | 274.8 | 267.9 | 290.3 | 186.8 |

The estimate between dumps peaks at 289.9–290.7. The pause drew 0 frames, and the logs have no fatal, `RenderFailed` or `dequeueBuffer` lines. A screenshot shows the helmet drawn correctly. Warm GL memory is about 16 MiB higher than with DamagedHelmet although textures are 1.3 MiB smaller; the larger vertex buffers should explain only a few MiB of that (inferred), and the rest is not attributed.

**What the app costs without 3D.** A fresh launch into a plain 2D page (`--es bench plain`), with no 3D view ever mounted, was measured 30 s after launch, three times: 155.0, 154.9 and 154.7 MiB. The page runs in the same app with the three-flavour engine linked in.

| MiB | TOTAL PSS | GL mtrack | EGL mtrack | Native heap | `.so` | Unknown | Gfx dev | Other |
|---|---|---|---|---|---|---|---|---|
| Plain 2D launch (third) | 154.7 | 19.7 | 49.2 | 25.3 | 22.9 | 30.6 | 0.4 | 6.5 |
| After 3D, second unmount (run 3) | 186.8 | 29.9 | 49.2 | 31.5 | 24.3 | 32.6 | 9.4 | 9.9 |
| Left behind by 3D | 32.1 | 10.2 | 0 | 6.2 | 1.4 | 2.0 | 9.0 | 3.4 |

So about 155 of the 186 MiB is there before any 3D, 45 above the whole limit, and about 32 is what the 3D engine and its driver state leave behind. No 3D change alone can bring Android under 110 MiB.

### Checks

After the review fixes: `Ravia.Three.Tests` 1,646/1,646 with none skipped, including the 0 B warm-frame tests; every touched file has 90.0 % line coverage or more. `make fmt-check` is clean. macOS NativeAOT publishes with no trim or AOT warnings and its smoke check passed on the first attempt (0 B per 120 frames). The iOS and Android heads build in Release. Nothing was run on a phone, simulator or emulator.

After F3: `Ravia.Three.Tests` 1,634/1,634 with none skipped. Line coverage is 96.5 % for both `Ravia.Three` and `Ravia.Three.Addons`; every touched file has 90.6 % or more. `make fmt-check` is clean. Native code is unchanged, so no Rust checks were run. macOS NativeAOT publishes with no trim or AOT warnings, and its smoke check passed on both attempts (0 B per 120 frames), the first since the memoryless targets. The iOS (device) and Android heads build in Release; the Android head only after a fix to its unpacker (`HelmetFile.cs`), which has not run on a device since. Not run: the Samsung phone, the Learn site (unchanged), simulator and emulator.

Before F3: `Ravia.Three.Tests` 1,621/1,621 with none skipped, including an emissive ASTC map generated in code. Native code is unchanged, so no Rust checks were run. The iOS (Simulator) and Android heads build in Release with no code warnings. iOS Simulator (iPhone 17 Pro, iOS 26.1), route 32: the strips and the helmet load, both redraw after Purge, and the app used no CPU time over 10 s idle. The Learn site builds. Not run: coverage, macOS NativeAOT, the Android Emulator, routes other than 32 and 33.

**Repeat it** — Android: build the M10 head with `-p:RuntimeIdentifier=android-arm64`, install it, then run `tools/three-reference/android-memory.sh` and `android-memory.py`. iPhone: launch the signed app with `RAVIA_M10_BENCH=helmet`, `RAVIA_BENCH_RUN` and `RAVIA_BENCH_COMMIT`.

## DamagedHelmet ASTC fixture (F3a-3 K13, historical)

> Historical: replaced by [SciFiHelmet](#scifihelmet-acceptance-model-f3a-3-current) on 2026-12-21. The scripts, the local fixture and its build options were removed.

Operator decision Q4 (2026-12-21): the model is CC-BY-4.0 (ctxwing, glTF conversion) + CC-BY-NC-4.0 (theblueturtle_, original), so neither it nor anything derived from it is committed or packaged. `tools/three-reference/damaged-helmet/fetch.sh` downloads `DamagedHelmet.glb` from Khronos glTF-Sample-Assets commit `6927e3f720516e33929f0361d564a2c075f4b3d2` and checks 3,773,916 B and SHA-256 `a1e3b04de97b11de564ce6e53b95f02954a297f0008183ac63a4f5974f6b32d8`. `make-helmet-ktx2.swift` converts it into the gitignored `out/` folder with macOS ImageIO's built-in ASTC 4×4 encoder (deterministic: two runs give identical files). Before encoding it checks that ImageIO stores raw channel values (solid inputs encode to void-extent blocks with the input values) and that block rows start at the top. ImageIO's `.astc` writer stores rows bottom-up, so the generator flips each level before encoding.

| Texture | Role | Levels | PSNR L0 / worst level vs its source level |
|---|---|---|---|
| baseColor | sRGB, linear-light box filter | 12 | 43.7 / 33.1 dB |
| metallicRoughness | linear | 12 | 38.5 / 27.3 dB |
| emissive | sRGB | 12 | 50.2 / 37.2 dB |
| occlusion | linear | 12 | 53.8 / 45.5 dB |
| normal | renormalised | 12 | 43.5 / 42.2 dB |

Host memory gate (macOS, `Ktx2HelmetTests`, skipped when the fixture is absent):

- **GPU** — five 2048² ASTC chains are resident at exactly 27,962,160 B (26.67 MiB), and the 1024² mobile profile at 6,990,640 B (6.67 MiB), against about 106 MiB for RGBA8 with mips. No texture is over budget and no render error occurs.
- **Retained CPU after upload** — every chain frees its own CPU copy after its upload is committed, and each KHR_texture_basisu image now has a re-open recipe (plan K12): the GLB's BIN byte range or the sidecar `.ktx2` file, read again through the model's transport with the first read's length and hash. After construction the document sections that only held KTX2 payloads are freed, so **0 B of texture data stays in retained CPU memory** (§11). The model as a whole retains 1,551,726 B (GLB) or 2,114,792 B (`.gltf`, which also keeps its geometry `.bin` section) at full size and 1,551,693 B at 1024²: decoded geometry and metadata, down from about 30.07 MB. Data URIs and sections an ordinary PNG/JPEG still reads keep the document (tested); meshopt-compressed views do too by construction (no recipe is made for them), but no test covers that case because the suite has no encoder for a meshopt KTX2 view. A purge re-reads only each image's byte range: a seek for asset packs, a skip for forward-only streams, and an HTTP `Range` request (a server that ignores it streams up to the range; a 206 with another range fails closed). A GLB also reads its two chunk headers once. A sidecar `.ktx2` must keep its exact length. A transient admission `Limit` defers the re-open (retried by the next frame drawn at least 250 ms later, so an idle scene stays idle); a changed length or hash, a missing source or shutdown fails it (`ReopenFailed`). Tests cover each of these, cancellation during a re-open, and a section released twice while the last share is disposed. Disposing the asset returns everything.
- **Route 32** — a "DamagedHelmet (local)" toggle appears on macOS when `out/` exists (or `RAVIA_HELMET_DIR` names it), loads the ASTC GLB from disk and removes it again; a route test covers load, hide, reload and release. Default mobile builds never contain the model; only a local iOS dev build made with `-p:RaviaLocalHelmetDir=…` bundles it (see the physical iPhone run below).
- **Device runs after the re-open recipes** (2026-12-21, covering `840d35e`, `0caa743` and the recipe change):
  - **Tests** — `Ravia.Three.Tests` 1,593/1,593 with coverage; the KTX2/glTF/loader subset 232/232 after adding the sidecar-buffer and data-buffer cases. Touched files: `GltfDocument.cs` 96.0%, `GltfRequest.cs` 95.8%, `GltfTextures.cs` 93.7%, `Ktx2Origins.cs` 100%, `GltfResourceSet.cs` 89.8%, `GltfKtx2Images.cs` 85.2% before the extra cases (its remaining gaps are earlier failure paths). `TextureReady_RedrawsADemandCanvasExactlyOnce` passed in the full run and 5/5 alone.
  - **macOS NativeAOT** — publish has no trim or AOT warnings. Host load was 56–440 during the session. The first `--smoke-check` passed (swapchain 17.57 ms, first frame 23.91 ms, 120 frames at 1.718 ms mean, 0 B GC, 63.64 MiB idle); three later runs failed only the startup-time gates (swapchain 60–318 ms, first frame up to 325 ms). The running app used no CPU time over 10 s.
  - **iOS Simulator** (iPhone 17 Pro, iOS 26.1) — route 32 draws all five strips (`uastc→Astc4x4 7L`; BC7 samples the default on the simulator, as before) and redraws after Purge. Route 31 loads the pair and removes left then right, route 301 reports "Sphere hit · BVH", route 302 selects a cube. No CPU time over 10 s idle.
  - **Android Emulator** (`Ravia_Fast_API35`, host GPU) — cold start 1,385 ms. Route 32 draws all five strips and redraws after Purge; routes 31 ("Both models removed"), 301 ("Sphere hit · BVH") and 302 (selection) work. 0 jiffies over 10 s idle; no FATAL, RenderFailed or dequeueBuffer lines.

## Physical iPhone memory run (plan §8 / F3a-3 §11)

> Historical: measured with DamagedHelmet. See [the current results](#scifihelmet-acceptance-model-f3a-3-current).

**Result: failed the ≤110 MiB gate; [fixed later the same day](#iphone-memory-fix-f3a-3-memory-delta).** On 2026-12-21 an iPhone 13 (iPhone14,5, Apple A15 GPU, iOS 26.6.1, wired) ran route 33 three times. Route 33 is a scripted DamagedHelmet + HDR run, opt-in with `RAVIA_M10_BENCH=helmet` and only present when the local-only fixture is bundled. The build was a Release `ios-arm64` M10 head at `513ab5a` plus the route-33 commit, with the default iOS AOT, signed with a local development profile. It bundled the 1024² mobile-profile ASTC GLB (`max1024/DamagedHelmet-astc.glb`, 7,553,700 B, SHA-256 `a84c4d3121d36152dbdbea889747f68c40a54909e0744149e67b95b365eaf6b2`), and nothing in it is committed. The run used the bundled `studio.hdr` as background and environment. Quality was full portrait default: DPR 1.5, 4× MSAA, drawable 585×1107 (logical 390×738). Phases: empty canvas 10 s, cold load, warm 30 s, a 60 s orbit with the frame loop running, a 10 s Demand pause, purge and recover 15 s, then unmount 10 s. A timer thread sampled `TASK_VM_INFO.phys_footprint` and `ledger_phys_footprint_peak` at 1 Hz into preallocated rows, written as a CSV in the app's Documents. The pause drew **0 frames** in every run. Values are total footprint, with no baseline subtraction.

| Run | Max sampled footprint | Lifetime peak (ledger) | Empty canvas | Loaded, warm | Orbit | After purge | After unmount |
|---|---|---|---|---|---|---|---|
| 1 | 179.4 MiB | 190.4 MiB | 91.5–99.9 | 113.9–119.7 | 113.9–129.5 | 125.0–127.5 | 65.6 |
| 2 | 173.7 MiB | 179.0 MiB | 92.0–100.9 | 114.0–119.9 | 114.0–129.5 | 114.5–125.0 | 61.0 |
| 3 | 173.7 MiB | 177.7 MiB | 92.0–102.8 | 113.9–119.8 | 113.9–129.5 | 114.3–125.0 | 63.1 |

Breakdown, from renderer counters plus footprint deltas:

- **Floor before any model is already about 92 MiB:**
  - The empty canvas holds 39.4 MiB of scene render targets: 585×1107 HDR colour with 4× MSAA, depth and resolve. On unified memory these count in the footprint.
  - After unmount, with no canvas, the app still sits at 61–66 MiB: UI, Metal device and pipelines, drawables, and a 15.8 MB managed heap.
- **Steady with the model:** the model adds about 22–28 MiB to the empty canvas: 9.2 MiB of GPU textures (five 1024² ASTC chains at 6.67 MiB plus the HDR environment), geometry and pipelines, so warm sits at 114–120 MiB. The orbit reaches 129.5 MiB. Steady state alone is over 110.
- **Transient spikes set the maximum:**
  - The cold load reaches about 163.5 MiB, roughly +50 MiB over the loaded steady state: HDR decode and environment filtering, GLB read and upload staging.
  - Purge and recover reaches 173.7–179.4 MiB, with the managed heap rising from 9.0 to 15.8 MB, which points to the HDR being decoded again. The footprint then settles 6–8 MiB higher than before the purge.
- **No caps were changed to pass.** Plan §8 allows degrading MSAA and then DPR, which would shrink the 39.4 MiB of targets. That, and the load and purge transients, are an operator decision.
- **Not done:** `xctrace` corroboration; Android remains postponed.

## iPhone memory fix (F3a-3 memory delta)

> Historical: measured with DamagedHelmet. See [the current results](#scifihelmet-acceptance-model-f3a-3-current).

**Result: passes the ≤110 MiB gate, three runs out of three.** On 2026-12-21 the same iPhone 13, fixture, quality (DPR 1.5, 4× MSAA) and route 33 protocol ran a Release build of `5d592f6`. **The gate value is the kernel's lifetime peak: 105.7, 106.4 and 105.7 MiB, a margin of 3.6 to 4.3 MiB.** It covers everything since app launch, including moments between two samples. The largest 1 Hz samples were 101.7, 102.4 and 101.7. All values are total `phys_footprint` in MiB with no baseline subtraction. The peak was reached during purge in every run. No retry was needed, and the pause drew 0 frames in every run.

| Run | Lifetime peak (gate) | Max sampled | Empty canvas | Load | Warm | Orbit | Pause | Purge |
|---|---|---|---|---|---|---|---|---|
| 1 | **105.7** | 101.7 | 68.7 | 91.3 | 83.9 | 92.6 | 89.3 | 101.7 |
| 2 | **106.4** | 102.4 | 68.7 | 92.0 | 84.6 | 94.0 | 89.9 | 102.4 |
| 3 | **105.7** | 101.7 | 69.3 | 91.4 | 84.1 | 93.4 | 89.4 | 101.7 |
| Plan target | 110 | 110 | 60 | 110 | 85 | 95 | 90 | 110 |

**One phase target is missed:** the empty canvas peaks at 68.7–69.3 in its first second or so and then settles at 58, against a target of 60. The extra is the Metal driver's own pools and a third drawable. Every other phase meets its target in every run; the pause and warm margins are under 1 MiB. The per-phase columns are 1 Hz samples, so a shorter spike inside a phase shows only in the lifetime peak.

The build commit in each CSV header came from an environment variable set by hand, not from the binary. The route now prints `UNKNOWN` when it is missing, and marks a run `invalid` when a reading fails, is 0, or has a peak below its footprint. All 567 readings of these three runs pass that check when it is applied to their CSVs; the check itself was added afterwards and has not run on the phone.

### Where the memory went

Two ledger runs before the fix (`task_info` ledgers, Metal's `currentAllocatedSize`, malloc and managed heap, at 4 and 20 Hz) attribute at least 95 % of every step:

| Step | Added | Main causes |
|---|---|---|
| Empty canvas | 77.6 | scene targets 39.4; app drawables 23.5; host viewport output 10.6 (inferred); CPU 2.1 |
| Cold load spike | 69.5 | **environment (PMREM) bake 46.3, released 1–2 s later**; textures 8.2; managed 8.3; other CPU 6.4 |
| Purge spike | 57.2 | **PMREM bake 46.2**; re-open buffers and other CPU 8.0; third drawable 3.0 |
| Orbit | 15.6 | Metal driver pools 12.7; third drawable 3.0 |

After unmount and a collection, 47–51 MiB stays, and it does not grow over a second mount cycle, so it is retention and not a leak.

### What changed

- **Memoryless MSAA targets.** On Apple GPUs the 4× colour and depth attachments now live only in tile memory. `currentAllocatedSize` fell by 34.3 MiB on the phone (33.8 expected). The Simulator, Intel Macs and other platforms keep ordinary textures. A renderer that draws with `autoClear = false`, or more than 250,000 triangles in a frame, moves to ordinary textures once and stays there for its lifetime, so one heavy frame costs that renderer the saving. The triangle limit is a precaution, because Metal cannot spill a memoryless attachment; it is not a measured limit (a Mac drew 16 million triangles with identical pixels, and the phone was not stressed). `RAVIA_THREE_NO_MEMORYLESS=1` turns the path off.
- **PMREM bake, one level per submission.** The bake recorded 19 passes in one command buffer, and Metal kept separate tiler memory for each. In an isolated Mac test, submitting level by level cut 52–59 MiB to 13 MiB and took about 40 ms instead of 21 ms, once per bake. That time blocks the frame, as the bake did before. It has not been timed on the phone.
- **Accounting unchanged.** The target budget and `TargetBytes` still charge the full 56 bytes per pixel, so the quality ladder behaves as before and `TargetBytes` overstates real use on Apple GPUs.

### Checks

- **Tests** — for `5d592f6`: `cargo test -p ravia_three` 149/149, clippy (pedantic, nursery) and rustfmt clean. Line coverage: `targets_memoryless.rs` 92.2 %, `targets.rs` 96.6 %, `pmrem.rs` 95.3 %. `Ravia.Three.Tests` 1,610/1,610. Memoryless and ordinary targets give identical pixels on the Mac; with the kill switch on, exactly the three tests that expect memoryless targets fail.
- **Phone picture** — a screenshot during the orbit shows the helmet drawn correctly. There was no pixel comparison on the phone.
- **macOS NativeAOT** — no trim or AOT warnings. `--smoke-check` passed on the first try: first frame 91.78 ms at high host load, 120 frames at a mean of 1.561 ms, 0 B GC, 65.53 MiB idle.
- **iOS Simulator** (iPhone 17 Pro, iOS 26.1) — Environments (before and after Purge), KTX2, the glTF pair, Picking and Interactive cubes all draw. Idle CPU 0.0 % over 10 s. Route 33 needs the local fixture, so it was not run there; picking and dragging were not repeated.
- **Which evidence covers memoryless targets** — They are on by default on Apple silicon, so the macOS smoke check (0 B GC, 0 idle frames) and the host tests ran with them on. The Simulator has none, so its 0.0 % idle CPU was measured with them **off**, and so was every result recorded before `5d592f6`. On the phone they were on and the pause drew 0 frames, but neither allocation per frame nor idle CPU was measured there. Route 33 is no 0 B evidence either: its sampler allocates managed memory.
- **Independent review** — Two reviewers found nothing critical or high. Their findings are fixed: a real render past the triangle limit is tested, the Metal formats are checked against wgpu's own, a release build clears instead of loading if a memoryless target ever met a frame that keeps its contents, and the benchmark rejects unusable readings. After the fixes: `cargo test -p ravia_three` 151/151, clippy and rustfmt clean, `Ravia.Three.Tests` 1,616/1,616 with none skipped, and `make build-ios-three` has no errors. The macOS smoke check and the Simulator routes were not repeated.
- **Not done** — `xctrace` corroboration, a phone run past the triangle limit, and a repeat of the phone runs after the review fixes.

## Android memory check (F3a-3, route 33)

> Historical: measured with DamagedHelmet. See [the current results](#scifihelmet-acceptance-model-f3a-3-current).

**Result: misses the ≤110 MiB gate by a wide margin. The largest sampled TOTAL PSS was 268.8 MiB.** One valid run on 2026-12-21, on a physical Samsung SM-S936B (Android 17, Adreno 830). It was a Release arm64 CoreCLR build of `7ae2b88` plus this harness, with the 1024² DamagedHelmet ASTC GLB (SHA-256 `a84c4d31…eaf6b2`), `studio.hdr`, DPR 1.5, 4× MSAA and a 576×1087 drawable. Nothing is subtracted. One run was enough because the operator is replacing the model; the three gate runs follow with the new one.

MiB, from the dump with the largest total in each phase:

| Phase | TOTAL PSS | GL mtrack | EGL mtrack | Native heap | `.so` | Unknown | Gfx dev | Other |
|---|---|---|---|---|---|---|---|---|
| Empty canvas | 221.5 | 75.0 | 49.2 | 27.8 | 23.9 | 30.0 | 0.6 | 15.0 |
| Load | 246.7 | 78.2 | 49.2 | 39.3 | 24.4 | 38.8 | 8.1 | 8.7 |
| Warm | 238.8 | 78.7 | 49.2 | 30.7 | 24.4 | 38.8 | 8.2 | 8.8 |
| Orbit | 250.1 | 81.3 | 49.2 | 38.2 | 24.4 | 38.9 | 8.7 | 9.6 |
| Pause | 243.7 | 81.3 | 49.2 | 31.2 | 24.5 | 39.3 | 8.7 | 9.6 |
| Purge | **268.8** | 82.3 | 49.2 | 47.4 | 24.5 | 46.1 | 9.4 | 9.9 |
| No canvas, second unmount | 185.9 | 29.8 | 49.2 | 31.1 | 24.5 | 32.0 | 9.4 | 9.9 |

- **No GPU bytes are missing or counted twice.** In steady state GL + EGL mtrack equals the driver's own per-process figure (`dumpsys gpu --gpumem`) to 0.1 MiB, and TOTAL PSS equals the app's own PSS (`smaps_rollup`) plus GL + EGL mtrack within 0.9 MiB. TOTAL PSS is therefore the whole figure.
- **Between dumps.** 416 `dumpsys meminfo` samples, about 0.4 s apart. The app's 250 ms PSS plus the driver counter at about 5 Hz peaks at 269.2 MiB, so no larger spike was seen; one shorter than about 0.2 s could still be missed. `VmHWM` was 273.5 MiB, but that is RSS with shared pages and without graphics memory, so it only bounds the CPU side.
- **Behaviour.** The pause drew 0 frames. The log has no fatal, `RenderFailed` or `dequeueBuffer` lines. A screenshot shows the helmet drawn correctly.

**The app is over the limit before any 3D content.** With the canvas unmounted 185.9 MiB remains: 49.2 of window buffers (the size of five full-screen buffers, inferred), 29.8 of other driver memory and about 107 of CPU memory. That is measured after the 3D work, so it includes what the 3D engine keeps; the [later 2D launch](#samsung-sm-s936b-current-2026-12-25) separates the two. The canvas and model add 53 MiB warm and 83 at the purge peak.

Options, estimated and not implemented:

| Option | Estimated saving | Notes |
|---|---|---|
| Lazily allocated MSAA colour and depth | up to 28.7 | 48 of the 56 bytes per pixel in 33.5 MiB of targets. The phone exposes a `DEVICE_LOCAL` + `LAZILY_ALLOCATED` memory type. wgpu 24 has no public option for textures; it would need a raw Vulkan image through wgpu-hal, like the Metal path. Whether Adreno leaves it unbacked is untested. |
| MSAA 1× | about 26 | Lower quality. Overlaps with the row above. |
| DPR 1.25 | about 10 | Lower quality. Less if combined with either row above. |
| Release the re-opened payload after a purge | about 7 at the purge peak | The managed heap grows from 10.5 to 17.3 MiB and returns after a collection. |
| Fewer window buffers | 9.8 each | Shared host and presentation code, outside Lane F. |

Together the Lane F options leave the purge peak above 220 MiB. Reaching 110 needs work on the shared Android host and runtime, or a different Android limit. Both are operator decisions.

This says nothing about the separate physical shadow (§6.1) and transparent underlay (§6.2) tests.

## Remaining qualification

- **M10 performance** — Measure paused CPU (0.0%), total adoption across loading managers (≤1 ms per demand tick), first GPU upload cost and frame cadence separately.
- **Before shipping** — Complete platform memory and decoder qualification, including the unresolved historical Android readings and reporter differences. Preserve the existing budgets.
- **M10c and F6** — The ≤110 MiB SciFiHelmet + HDR workload **misses** on the iPhone 13 in some runs after a fresh install, with and without the review fixes (lifetime peak up to 111.8 MiB, [A/B](#iphone-13-ab-both-builds-miss-on-a-fresh-install-current)); it **misses** on the Samsung SM-S936B: at least 232.0–239.2 MiB TOTAL PSS on 2026-12-25, of which about 132 is there without any 3D ([results](#samsung-sm-s936b-current-2026-12-25)). An interim limit of 250 MiB applies on the Samsung while 110 stays the target. Verify Android shadows and transparent underlay on hardware before F6/M10g sign-off. See the [M10 milestone](../roadmap/milestones/m10.md).
