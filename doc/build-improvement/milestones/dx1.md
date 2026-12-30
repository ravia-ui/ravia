# DX1 · Historical milestones and findings

**Complete and retired. DX1.3 was the last slice.** The [DX2 plan](../dx2.plan.md) replaces the remaining queue. The DX1.3 handoff is in [the entry record](../dx2-evidence.md#1-entry-record). Preserve the findings below for context.

## 1. Slices

| Slice | Owner | Deliverable | Status | Verified revision / evidence |
|---|---|---|---|---|
| DX1.0 | [A](../lanes/lane-a-build.md) + [D](../lanes/lane-d-verification.md) | Baseline | ✅ Signed off | [`0c089e3e` results](../evidence.md#dx10-main-review) · recorded in `17833951` |
| DX1.1 | [A](../lanes/lane-a-build.md) | Incremental build and cleanup | ✅ Signed off | `52cdf27b` · [evidence](../evidence.md#dx-w1-main-review) |
| DX1.2 | [B](../lanes/lane-b-selection.md) | Read-only planner | ✅ Signed off | `16f15bb4` · [evidence](../evidence.md#dx-w1-main-review) |
| DX1.3 | Runner session | Execution pilot | ✅ Complete, accepted without the full comparisons | `5d02e1f6` · [Closing record](../dx1-3.plan.md#12-closing-record) |
| DX1.4–DX1.7 | — | Subsequent work and alternate grouped migration | Superseded | [New checklist](dx2.md) |

## 2. Steps per slice

### DX1.0 · Establish the baseline

[Plan](../dx1.plan.md#4-file-map-and-implementation-sequence) · [Measurements and cleanup](../../benchmarks/validation-baseline.md) · merged `0c089e3e` · [CI and docs passed](../evidence.md#dx10-main-review).

- [x] Complete final review, including the outstanding warnings and separate F16 failure. Keep the standalone desktop gate unchanged.
- [x] Agree on [warm feedback budgets](../roadmap.md#5-proposed-feedback-budgets) before sign-off and DX-W1 release.

### DX1.1 · Incremental builds and per-run Rust cleanup

✅ Done · [Design](../dx1-1.plan.md) · `52cdf27b` · [evidence](../evidence.md#dx-w1-main-review)

### DX1.2 · Select affected checks

✅ Done · [Plan](../dx1.plan.md) · `16f15bb4` · [evidence](../evidence.md#dx-w1-main-review)

### DX1.3 · Run the selected work

[Plan](../dx1-3.plan.md) · [Closing record](../dx1-3.plan.md#12-closing-record). `make quick`, `make affected` and a faster coverage gate. The full comparisons were not run.

## 3. Order and next step

After the session ends, reconcile the actual delivery as DX2.0. See [the handoff](../progress.md).

## 4. Work found during planning and building

| ID | Finding | Source | Target | Status |
|---|---|---|---|---|
| F1 | Comparing local main with itself can omit committed edits. | [Review](../dx1.review.md) | DX1.2 | Done |
| F2 | IDE bundling, native targets and linked Android files need explicit edges. | [Tests project](../../../tests/Ravia.Tests/Ravia.Tests.csproj) | DX1.2 | Done |
| F3 | A filtered command can return success without running its intended cases. | [Makefile](../../../Makefile) | DX1.3 | Fixed for `make quick` and `make affected`. A direct `make test-lane FILTER=…` still has the gap |
| F4 | One SQLite scenario measures both database and frame allocations. | [SQLite tests](../../../tests/Ravia.Tests/LaneDW4cSqliteTests.cs#L142) | DX1.4a | Planned |
| F5 | Merged coverage alone does not establish that each expected report arrived. | [Coverage](../../../tools/validation/coverage.py) | DX1.3 | Fixed. A missing, second or unknown report fails, and so does a test project outside the solution |
| F6 | Full validation has no dedicated general workflow in the current repository. | [Workflows](../../../.github/workflows/) | DX1.7 | Open |
| F7 | Solution formatting can launch native iOS simulator builds on a cold machine. | [Measurements](../../benchmarks/validation-baseline.md) | DX1.1–3 | Open |
| F8 | On this host a cold no-software Clippy invocation could not load a misaligned proc macro. | [Make fix](../../benchmarks/validation-baseline.md#worktree-fixes) | DX1.0 follow-up | Passed in integrated CI |
| F9 | Some macOS test fixtures bypass the private temporary directory and clean their own work on normal return. Check interruption recovery. | [External fixture](../../../tests/Ravia.Integration.Tests/LaneDM9c2ExternalFixtureTests.cs#L164) | DX1.1 | Done |
| F10 | A single Three allocation test ran for 263 s under coverage. Preserve the assertions and route by ownership. | [Full-load orbit](../../../tests/Ravia.Three.Tests/Interaction/OverlayZeroGcTests.cs#L13) | DX2 | Open. 198 s on 2026-12-29 with lines recorded once |
| F11 | The starter template failed its Metal smoke thresholds after a NativeAOT publish inside managed coverage. | [Smoke verification](../../benchmarks/validation-baseline.md#first-verification-of-f8-and-f11) | DX1.0 verification | Passed in integrated CI |
| F12 | The exhaustive color round-trip took 326 s under coverage. Profile separately and preserve exhaustive checks for relevant edits. | [Test](../../../tests/Ravia.Tests/LaneCW3bSplitColorTests.Color.cs#L10) | DX1.3 | Fixed by F20. 10 s in full CI, still exhaustive |
| F13 | Worker updates during an appearance flush could exhaust the UI reentrancy guard. | [Deterministic regression](../../benchmarks/validation-baseline.md#f13--appearance-updates-during-a-flush) | DX1.0 follow-up | Portable and macOS suites passed |
| F14 | The post-resize GPU zero-allocation test reported 12,360 B across 15 frames during verification. | [Prior observation](../../benchmarks/m10-lane-f-verification.md) · [W5 investigation](../dx2-evidence.md#w5-allocation-and-desktop-timing-fixes) | Product lane | **Closed in W5, `97ba6bad`.** It [passed unchanged](../../benchmarks/validation-baseline.md#verification-after-the-appearance-fix) after the first failure. On 2026-12-29 it failed in one full CI run with 24,648 B across 15 frames and passed in the next. Background GC was off in that run. All 60 isolated executions passed. W5 reproduced the subsequent 6,216 B allocation after a collectible assembly unload. Direct built-in host dispatch and a cached localization type check restored 0 B. The first-frame regression and original post-resize case passed in [full CI](../dx2-evidence.md#w5-integration-on-main). |
| F15 | During a full run the external macOS consumer publish hit its 240 s timeout. | [CI and isolated results](../../benchmarks/validation-baseline.md#verification-after-the-appearance-fix) | Verification | [Passed in CI](../../benchmarks/validation-baseline.md#direct-ci-recheck) |
| F16 | Separate desktop AOT runs exceeded Metal startup limits in M2a, M2c and M3b and the p95 frame limit in M1. | [Sample results](../../benchmarks/validation-baseline.md#desktop-nativeaot-after-the-host-change) | Separate follow-up | [M1 failed again on main](../evidence.md#dx10-main-review), unchanged by request. In DX-W1, M2c, M4b and M14 [missed limits under load and passed a rerun](../evidence.md#dx-w1-main-review). Since 2026-12-28 the gate repeats a sample once if it only missed timing |
| F17 | The software renderer's zero-allocation test measured exactly 7,176 B in 2 of 4 full CI runs and passed 41 of 41 repeats outside them. The web-zerogc session traced it to dotnet/runtime#134724: when a background GC ends, the thread's allocation counter also counts unused memory. Its fix turns background GC off in all test projects. A separate probe here did not reproduce the miscount. | [Test](../../../tests/Ravia.Tests/LaneEW7bM14CloseoutTests.cs#L245) | Product lane | Fixed in `100d5f65`. Did not recur in CI runs 5 and 6 |
| F18 | `make check-rust-mobile` did not point Cargo at the Android compiler, which the C++ library `meshopt`, added in `40a6dc66`, needs. It also ignored failures in its M6b checks. `aot-check-mobile` was not affected. | [Makefile](../../../Makefile) | Follow-up | Fixed 2026-12-28. All nine checks pass |
| F19 | No check compiles the `Ravia.Samples.M6b.PtEngineSmoke` sample or the manual `SurfaceTimeoutVerification` projects. The runner reports such edits as incomplete. | [Pilot](../dx1-3.plan.md#10-pilot-results) | DX2 | `SurfaceTimeoutVerification` has six compile checks since DX2 W3. `PtEngineSmoke` stays open, because it needs a private checkout |
| F20 | Coverage counted every hit. That made the color test take 211 s instead of 9 s, with the same covered lines. | [Measurements](../dx1-4.plan.md#2-what-was-measured) | DX1.3 | Fixed. Each line is recorded once |
| F21 | `Ravia.Tests` started only after every other suite, including Three, had finished. | [Measurements](../dx1-4.plan.md#2-what-was-measured) | DX1.3 | Fixed. It runs beside Three. It still waits for the compiler and macOS suites, because all three build repository projects in place |
| F22 | `TextMatrixTests.TextWithoutGpuMemoryWakesWhenAnotherCanvasGoes` fails occasionally in full runs with coverage: the second canvas's text does not return after the first unmounts. 1 of 3 on base, 1 of 2 on the W3 tree, 40 of 40 passed alone on both. | [W3 details](../dx2-evidence.md#w3-details) | Product lane, unassigned | Open. Cause unknown, possibly a product defect |
| F23 | `GltfComponentTests.ManyModelsWaitForAPlaceInsteadOfFailing(inline: True)` failed once on base in a full run with coverage. | [W3 details](../dx2-evidence.md#w3-details) | Product lane, unassigned | Open. Cause unknown |
| F24 | A solution build builds `Ravia.Analyzers` twice into one folder, the second time with `RaviaNativeFlavor=three` through the iOS and Android hosts. With `--no-incremental` it can delete the file while others read it. | [Global targets](../../../Directory.Build.targets) | Coordinator, W4 | Fixed in W4 (`903884c9`): added `RaviaNativeFlavor` to `GlobalPropertiesToRemove` on `Ravia.Analyzers`. Verified once-only build in `artifacts/dx2/w4/f24-proof.txt` |
| F25 | With an empty `native/target`, the cargo step of `Ravia.Host.iOS` can fail with "No such file or directory". Seen once on base and once on a W3 copy. | [W3 details](../dx2-evidence.md#w3-details) | Lane A, W4 | Fixed in W4 (`903884c9`): `tools/ravia-native-stamp.py` now acquires Cargo's `<target_dir>/<profile>/.cargo-lock` via `fcntl.flock(LOCK_EX)` before touching `.fingerprint/` (Windows fallback retained). Live reproducer passed (`ios_cargo_rc=0`, `desktop_stamp_rc=0`) |

Keep IDs stable. Add discoveries as they arise. Once a slice is committed and verified, collapse its checklist to a summary with plan, revision and evidence links.

## 5. Decisions taken in the milestone

| Date | Decision | State |
|---|---|---|
| 2026-12-27 | Modular monorepo first. Defer repository extraction and independent releases. | Accepted |
| 2026-12-27 | Affected checks per development task and full checks once per integrated revision after reliability is demonstrated. | Accepted target |
| 2026-12-27 | Fix cold Clippy, Metal smoke and the appearance race in the DX1.0 worktree before handoff. | Authorized by user |
| 2026-12-27 | Keep the standalone desktop AOT gate unchanged. Record the sample performance failures separately from the starter fixture. | Accepted |
| 2026-12-27 | User confirmed main was safe. DX1.0 merged as `0c089e3e` for final review. | Recorded in `17833951` |
| 2026-12-27 | DX1.0 signed off with F16 separate. Warm budgets accepted as amended. DX1.1 and DX1.2 authorized. | Accepted by user |
| 2026-12-27 | `make build*` keeps its Rust output in `artifacts/rust-kept` until `make clean`. Every gate still removes its own. | Accepted by user |
| 2026-12-27 | DX1.1 and DX1.2 on main together, uncommitted, for final review. `make rust-adopt` run on main. | Requested by user |
| 2026-12-28 | DX1.1 and DX1.2 approved, committed and signed off. Worktrees removed. | Accepted by user |
| 2026-12-28 | `make aot-check` repeats a sample once if it only missed timing limits. A pass then counts, and both results are shown. Limits are unchanged. Supersedes keeping the gate unchanged. | Requested by user |
| 2026-12-28 | Finish DX1.3 without the full comparisons. One passing CI run is enough, without app start and frame time gates. | Requested by user |
| 2026-12-28 | F16: keep the rule that repeats a sample once and stop investigating. Reopen it if one sample keeps needing the repeat. A startup test found 14 of 15 fresh copies of M2a starting in 14 to 37 ms. The slow one, 435 ms, was the first start after the build. | Decided by user |
| 2026-12-27 | Initial planning-only restriction. | Superseded for DX1.0 |
| 2026-12-27 | Proceed with DX1.0 on its own branch. Ask the user whether it is safe before moving anything to main, where other agents are working. | Accepted |
| 2026-12-27 | Remove Rust build artifacts and temporary files after every run. Supersedes retaining Cargo compilation outputs across runs. | Accepted |
| 2026-12-27 | Separate worktree per step, followed by serial integration and final review on main. | Accepted |
| 2026-12-27 | Python standard library, explicit rules plus dependency discovery, SQLite before Maps, 30 comparisons. | Proposed in [plan](../dx1.plan.md) |

## 6. Done-when check

The former DX1 completion criteria have been retired. Check [DX2 acceptance](dx2.md#activation) instead.
