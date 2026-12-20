# M10 Lane F verification

**20 December 2026 · Local main**

Surface timeout recovery landed in `d31d963`. The glTF scene loader, cloning and resource lifetime changes landed in `40a6dc6`. The latter matched the reviewed 110-path patch exactly. Both changes are integrated. The shipping checks below remain open.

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

## Remaining qualification

- **M10 performance** — Measure paused CPU (0.0%), total adoption across loading managers (≤1 ms per demand tick), first GPU upload cost and frame cadence separately.
- **Before shipping** — Complete platform memory and decoder qualification, including the unresolved historical Android readings and reporter differences. Preserve the existing budgets.
- **M10c and F6** — Run the ≤110 MiB DamagedHelmet + HDR workload on physical iOS and Android. Verify Android shadows and transparent underlay on hardware before F6/M10g sign-off. See the [M10 milestone](../roadmap/milestones/m10.md).
