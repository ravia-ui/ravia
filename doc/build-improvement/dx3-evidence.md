# DX3 evidence and measurement protocol

[Plan](dx3.plan.md) · [Schedule](lanes/dx3.md) · [Checklist](milestones/dx3.md)

## Entry audit

**Historical context, 31 December 2026.** The inspected HEAD was `8de8c328`, with documentation only above [verified W7](dx2-evidence.md#w7-activation-on-main) at `789a11a5`. Refresh all values at W0. No DX3 implementation run has been recorded.

| Observation | Evidence and meaning |
|---|---|
| 46/46 independence fixtures, 69/69 consumer checks, 14 exceptions | `make check-boundaries` passed. One FE-01 aggregate (46 direct graph edges), one FE-06 font read and 12 FE-07 fixture reads. An injected FE-07 record was accepted as a fifteenth exception by the old checker |
| Seven managed suites + five explicit builds for a DataGrid radius edit | In-memory planner simulation. Controls → M10.Shared → Three.Tests. M16 startup rename selected all Ravia.Tests |
| VideoManager private buffer edit | Simulated 14 managed suites, 11 explicit builds and default/Three Rust coverage. Private runtime Option A remains binding |
| W7 recorded 5,692 managed cases in 15 suites | 5,688 distinct identities. Managed Debug SingleHit 90.11%. Rust default/Three/M6b 93.37% / 93.46% / 97.60%. Preserve multiplicities and review line changes |
| W7 V2 run 2 wall times under coverage | Integration 78 cases / 16m01s, Three 2,547 / 8m48s, Ravia.Tests 1,925 / 3m23s. Suite durations overlap. The run ledger interval for CI was about 39m35s |
| DX2 scheduler pilot | [Four-suite trial](dx2-evidence.md) recorded plain 30.87 → 21.11 s and instrumented 100.33 → 43.96 s at three workers. RSS increased. Publishing slowed with concurrent jobs |

The original logs came from `artifacts/dx2/w7/v2-run2/`. Use the [tracked performance register](performance.md) across worktrees. Missing historical logs alone do not trigger a repeat.

## Measurement protocol

1. Read the register first. Capture elapsed time, workload, cache state, builds, cases and limitations from the required checks for the changed path. Store raw results under `artifacts/dx3/` and retain the useful summary in Git. Report noisy results as indicative. Separate elapsed time from summed overlapping jobs.
2. D evaluates existing reports against expected behavior and artifact identities. Additional proof needs a stated gap. Do not prescribe timing sweeps, a fixed number of repetitions or a separate benchmark for every migrated project.
3. For a scheduling default require comparable ordinary serial and bounded evidence for that exact workload and host envelope. Verify actual overlap, equal cases and coverage for the applicable mode, immutable inputs, private outputs, memory headroom, cleanup and cancellation. The proposed promotion budget is ≥10% lower matched warm time and ≤5% cold slowdown. Use available comparable observations. If inconclusive, retain serial or justify the smallest additional comparison. Preserve a forced serial path. Never retry a failed test via fallback.

## Gate matrix

The [integration contract](lanes/dx3.md#integration-contract) determines who runs each check and whether a wave qualifies for a smaller run. [AGENTS.md](../../AGENTS.md) governs tree identity, approvals, retries and reuse. Keep omissions open by name. These are scope triggers, not a per-agent checklist.

| Scope | Evidence required in addition to focused and affected planning |
|---|---|
| Combined wave | Combined delta, fresh-context review, D verdict, recorded tree hash, compared with the tree of the commit, `make ci` with boundaries, fmt-check, lint, model-tool-test and coverage. Confirm model prerequisites actually ran. Retain all reports and residual cleanup status |
| Validation tools | `make baseline-test` separately. Check discovery, routes, coverage, cancellation or stale results where affected |
| Runtime, compiler, host, FFI or AOT-sensitive paths | `make aot-check`. For phone hosts, phone samples, templates, packaging, workload changes or release also run `make aot-check-mobile`. Include native mode, Rust mobile and Three scenarios. Keep flavor and software-exclusion gates until the W5 replacement lands |
| [W5.1 and W5.2](dx3.plan.md#unified-engine) | One full combined product run. Reconcile legacy gates with the new planner, ABI, renderer permission tests, independent crate checks and clean-feed upgrades. Confirm dev and Release, real loaded or linked inputs, producer counts, 2D and 3D app costs and ≥90% coverage per retained configuration. Preserve consumer obligations if check names change |
| [W5.2 developer reuse](dx3.plan.md#developer-cache) | Use [saved lane costs](performance.md#w4-focused-build-costs) for prioritization. Check fresh results across separate commands, compiler counts, hit and miss reasons, loaded identities, bounded storage, clean bypass and excluded gates. Use disposable fixtures for failure paths. Add no extra full run. Cache hits confer no verification credit |
| Android and distribution | Use the [selected checks and supersession rules](../../tools/validation/modules.json) once. When selected, `package.pack-optional` includes Three and replaces plain pack. `package.verify-three` covers plain verification and native modes. Share `android.source-and-pack`. Preserve both distinct legacy checks, `android.consumers` with Feed A and `android.adapter-consumers` with Feed B. Check the [recorded feed identities](#host-and-inputs) and hashes. Run device checks as applicable and feed consumers before cleanup |
| Public or hosting behavior, examples, browser | `make docs` for public surface or hosting changes. Run applicable `make verify-web` and `make verify-web-parity` for browser consumers |
| W7 | Reconcile existing results, pending obligations and the current combined plan. No benchmark replay. A release always needs the committed-candidate run |

Keep [W7 outstanding scopes](dx2-evidence.md#w7-activation-on-main) visible, including Windows/Linux, physical mobile/DRM, private fixtures, Android secure-clock behavior and intermittent F22/F23. Mark unexecuted checks as unverified. Report both attempts for any permitted timing-only AOT retry. No retries for correctness, allocations, memory, idle or crashes.

## Wave record

Coordinator adds a row **before** dispatch with the frozen expectations and named file owners. Append results after verification. Retain the previous base on a failed wave.

| Wave / lane | Task base / verified ref | Owners, paths, devices, expected results | Integrated SHA / reports / timings | Remaining debt, obligations and rollback | D verdict / release |
|---|---|---|---|---|---|
| W0 | `8a29ffac` / `789a11a5`. The two commits between them change only `doc/build-improvement/` | One tooling worktree `dx/3-w0-b` (B), read-only inventories (A, C), independent freeze (D). Expected: exactly 59 frozen edges, no route, case or product line changes. No device used | `2125506f`, `f29fe881`, `371da5fa`. [Results](#w0-results), [gates on main](#gates-on-main), [reruns](#reruns-after-the-fixes) | [Decisions before each wave](dx3-w0-ledger.md#decisions-needed). Rollback: revert the tooling change as one commit, no data or product code depends on it | D finds the reruns on `371da5fa` sufficient, prefers a full run and considers a one-time exception defensible. Verified ref moved there with a one-time exception by the user. W1 released by a separate decision on the same day |
| W1 | Step 1 `83728a24` above `371da5fa` (verified ref) | Coordinator (Step 1 planner narrowing, `keep_results.py`, `native_flavor.py`, shared registration), A (`dx/3-w1-a`: Three split + `assets/fixtures/`), B (`dx/3-w1-b`: 5 sample suites + `tests/SharedData/`), C (`dx/3-w1-c`: 5 Android source adapters + Feed A/B probes), D (independent freeze + Pass 1–3). Expected: 22 suites, 88 modules, 41 FE-01 / 0 FE-06 / 0 FE-07, 5,698 managed cases, 0 lost product lines. No physical device used (`R5CY744Z59A` untouched) | Step 1 `83728a24`; combined W1 committed as `7b8f3758` (tree `555e253e`; `compare-commit` `certifiable=true`, `kept=28`, `rerun=0`). [W1 results](#w1-results): 28/28 full-wave checks passed (`residual=0`) | Physical devices (`R5CY744Z59A`, iOS), live Play Billing/FCM credentials, DRM, Windows, Linux, intermittent F22/F23 (non-occurring), deferred `L1`. Both W1 hygiene follow-ups (`--logger trx` in `coverage:`, `smoke.py` in `verify-nuget-m16-styles.sh`) shipped in `43b8e422`. Rollback: revert `7b8f3758` (and `83728a24`) to `371da5fa` | D Pass 2 **`GO`**, Pass 3 **`ready-to-commit`** (`artifacts/dx3/w1/lane-d/post-wave-verify.md`). Committed at `7b8f3758`, `refs/ravia/verified-integration` advanced to `7b8f3758`, W1 lane worktrees removed. W2 released by user on 1 January 2027 |
| W2 | `faacf79c` / `7b8f3758` (`43b8e422` is above it and not fully verified) | A (`dx/3-w2-a`: five Integration groups, nested builds, M7d.Web suite), B (`dx/3-w2-b`: remaining `Ravia.Tests` cases, FE-01), C (`dx/3-w2-c`: Video lifecycle tests), Coordinator (shared registration, combination A -> B -> C), D (freeze, verification). Expected: 32 suites, 98 modules, 0 FE-01, 5,698 managed cases plus new cases listed by name, 0 lost product lines, 13 public Video types unchanged, seek extraction deferred. No device used | [W2 results](#w2-results): 23 of 23 on tree `68efe736`, then 12 affected checks on `42fbba9c` | Full run of 28 planned checks (23 executed), no kept results, also settles `43b8e422`. Open: devices, DRM, Windows, Linux, F22/F23. Rollback: drop the uncommitted combination, or revert the one W2 commit. Verified ref subsequently advanced to `e8b5ae3f` | D: ready to commit. W3 is not released |
| W3 | `10d665a4` / `e8b5ae3f` (`28392d39` and `10d665a4` are above it and not fully verified) | A (`dx/3-w3-a`: packet, texture and metrics contracts, ABI tests), B (`dx/3-w3-b`: runtime cases, W4 list), C (`dx/3-w3-c`: platform capabilities, fence, OS imports), Coordinator (zero-match fix, shared registration, combination A -> B -> C), D (freeze, verification). Expected: 32 suites, 98 modules, 5,767 cases plus new cases listed by name, 0 lost product lines, no ABI or public API change, no new project. No device used | [W3 results](#w3-results). [Full run](#full-run) passed on tree `a18eb6e4`, desktop AOT after a rerun | None of the 27 planned checks (22 executed). `28392d39` and `10d665a4` are settled too. Open: devices, DRM, Windows, Linux, F22/F23, Video F1–F5 and the [product findings](#product-findings-without-an-owner). Rollback: drop the uncommitted combination, or revert the one W3 commit | D: ready to commit. W4 released on 1 January 2027 |
| W4 | `0d0e01a2` / `2c277e48` (`0d0e01a2` changes only 10 docs under `doc/build-improvement/`) | A (`lane-dx3-w4-a`: DataGrid first, then TreeView, Navigation, RichText, C2 slivers), B (`lane-dx3-w4-b`: Video F1/F3 then F2/F4/F5, Audio, Camera, 9 Video lifecycle cases), C (`lane-dx3-w4-c`: Maps/MapLibre isolation, Billing, WebView, Push, `MapLibreNativeCallbacks` import, P1–P5), Coordinator (shared registration, combination `A -> B -> C`, M10 `ShadowGallery` fix, separate triage of issues #18–21), D (blind freeze from `0d0e01a2` + Phase 2 verification). Full dispatch record: `artifacts/dx3/w4/dispatch.md`. Expected: 5,922 baseline cases reconciled (86 moved, 44 added, 0 removed = 5,966 across 35 suites, 114 modules), 0 unexplained lost product lines, public APIs & third-party Video players preserved, Maps independent of MapLibre, lean Android graphs & Feed A/B preserved, current engine checks kept until W5. No device used | [W4 results](#w4-results). Certified on tree `6cfa6ea9` (`Keep: 22 \| Run: 0 \| Superseded: 5`, `certifiable=True`): Run 1 `092d0d1d` (20/22, 1h22m) + 8-check rerun `6cfa6ea9` (8/8, 54m); CI `35m59s`, `5,966/5,966` cases, `90.11%` C# / `93.37%`/`93.46%`/`97.60%` Rust | None of the 27 planned checks (22 executed, 5 superseded). Open: physical devices (incl. Android `MediaPlayer.SeekTo` hardware proof for F5), DRM, Windows, Linux, live Billing/FCM credentials, F22/F23. Separate issues #18–21 triaged (`18-A`, `19-A`, `20-A`, `21-A` approved for standalone post-W4 slices; 0 W4 edits). Split `boundaries.py` (995 LOC) before adding W5 rules. Rollback: revert the one W4 commit to `0d0e01a2` / `2c277e48` | D **`GO`** (`artifacts/dx3/w4/lane-d/w4-verify.md`), Fresh-Context **`clear`**, Opus **`clear`**, Astra **`clear`** (3 rounds, 11/11 resolved). Committed & verified on `main`; W5 not released |
| W5 (W5.1 + W5.2) | `f1cec6f0` / `d9dc4ade` (`f1cec6f0` changes only 10 docs under `doc/build-improvement/`) | Released as one combined wave (W5.1 → internal handoff → W5.2 → one combined full run; issues #18–21 kept separate). Coordinator splits `boundaries.py` (995 LOC) before rules and owns shared registrations, Make allowlists, planner/boundary/flavor/cleanup/policy updates, and combination `A -> B -> C`. W5.1: A (`lane-dx3-w5-a`: unify `ravia_native` across desktop/iOS/Android, move Three adapter to façade, independent `ravia_three`/`ravia_gpu`/`ravia_software` tests), B (`lane-dx3-w5-b`: managed `Ravia.EnableSoftwareRenderer` switch, GPU default, mobile fallback off, truthful `IsSoftwareCompiled`), C (`lane-dx3-w5-c`: consolidate `Ravia.Native.*` payloads, dependency-only `Ravia.Native.Three.*` compat packages, mixed-old-package guard, `-lc++`/notices/exports/alignment, CLI/templates/Learn). W5.2 (on exact combined W5.1 tree): A (managed invalidation, Audio/Camera startup), B (bounded validated `artifacts/rust-developer/` reuse, stamps incl. `RAVIA_BASISU_FULL_INIT`, AOT producer alignment), C (staging, sample & package isolation, in-process loaded library identity). D (sealed blind freeze `w5-freeze.sha256` 3/3 OK: 176 `ravia_native` + 4 basisu arena exports, 3 hidden Basis symbols, 5,966 baseline managed cases / 569 Rust Three cases, 55 NuGet pkgs; then W5.1 & W5.2 independent verification). Dispatch record: `artifacts/dx3/w5/dispatch.md`. No device used | Pending W5.1 + W5.2 implementation, review, and approved combined full run | Open before run: full combined W5 run on `main` after fresh-context review and approval; physical devices, DRM, Windows, Linux, live Billing/FCM credentials, F22/F23, and separate issues #18–21. Rollback: drop W5.2 cache/reuse first (`rust-cleanup.md#w52-developer-cache` stays inactive), or drop combined W5.1+W5.2 uncommitted tree back to `f1cec6f0` / `d9dc4ade` | D Phase 1 blind freeze sealed (`36dbe75a4653` / `172652a9231c`). W5.1 + W5.2 released as one wave; stop after W5 |

## W0 results

**31 December 2026, base `8a29ffac`, committed as `2125506f`.** The frozen inventory is in the [W0 ledger](dx3-w0-ledger.md). Full records are in `artifacts/dx3/w0/`, which Git ignores.

### Baseline

Apple M1 Max, 10 cores, 64 GB, macOS 27.2.1, .NET SDK 11.0.100, rustc 1.95.0. Clean main at `8a29ffac`.

| Run | Result |
|---|---|
| `make baseline-test` | Pass, 276.6 s |
| `make ci` | Pass on the first attempt, 2,464 s, peak 9.3 GB RSS, `residual=0`, no swap growth |
| Managed cases | 5,692 executed, 5,688 distinct, 15 suites, the same multiset as W7 |
| Managed coverage | 333,926 of 370,559 lines, 90.11%. No line lost against W7 |
| Rust coverage | 93.37% default, 93.46% Three, 97.60% M6b |
| Longest suites under coverage | Integration 17m08s, Three 8m43s, Ravia.Tests 4m14s |

F22 and F23 did not occur. They stay open.

### Focused and affected runs on the base

One cold and one warm run each, in disposable clones, serial. **Other lanes used the machine at the same time (load 8 to 30), so these numbers are indicative.** Use these as historical context. A precise speedup claim requires comparable conditions.

| Edit | `make quick` cold / warm | `make affected` cold / warm | What runs in the affected route |
|---|---|---|---|
| Geometry overlay | 9 s / 6 s | 286 s / 197 s | Geometry tests, Rust lint and coverage, 2 cases of Ravia.Tests |
| M16 startup local | 317 s / 236 s | 314 s / 240 s | All 1,925 cases of Ravia.Tests |
| DataGrid radius | 45 s / 27 s | 1,920 s / 1,813 s | 7 suites with 5,407 of 5,692 cases, and 5 builds |

A warm DataGrid run saves only 106 s, because tests and not builds dominate: Integration takes 1,054 s and Three 370 s. A filter for the DataGrid consumers in these two suites is therefore the largest saving that W1 to W3 can make for this edit.

### Guards

| Before | Now |
|---|---|
| Every edge with a known ID was accepted, so a fifteenth exception or an equal-count swap passed | One comparison for both commands. Every edge must match one entry by ID, source, target and kind |
| Removed edges left no trace | Stale, duplicate and malformed entries fail |
| The list could grow together with the edge | Each entry also needs its fingerprint in `legacy_edges.py`. A removal deletes both |
| Only `Ravia.Tests` had a limit, and `Ravia.Web.Tests` exceeded it with 22 references | All 15 suites declare direct references, indirect projects, data, build triggers and temporary sample dependencies by identity |
| Reports with a wrong run ID, wrong configuration or no start time were accepted | Rejected |
| Code that moves between assemblies looked like lost coverage | A reviewed line mapping separates moved, retired and lost lines |

D ran its 52 frozen cases in disposable copies of the real tree with the real commands. All 41 *must reject*, the one gate-only case and all 10 *must accept* cases gave the expected result in both commands. B1 and B2 are covered by these cases and by the tooling self-tests.

**Known limits of the text scan:** paths from environment variables or `.cargo/config.toml`, files included with another extension, escaped letters, names made of pieces such as `concat!("Ravia.", "A")`, and most searches below a whole top folder. **One of these is an open medium item:** a search below `tests/` passes in `ravia_three`, because that crate has its own `tests/` folder and also contains FE-07 readers. Check for such searches by hand in W1 A. A budget can grow by an edit of `modules.json` alone, so review changes of `suite_budget` like a new dependency. Reports do not show the native flavor. That control is a W1 entry condition.

### Review and candidate gates

| Run | Tree | Result |
|---|---|---|
| `make ci` | `6e9a63ac` | Pass on the first attempt, 2,472 s (baseline 2,464 s), `residual=0`. 5,692 cases, 5,688 distinct, the same multiset. Managed 333,911 of 370,559 lines, 90.11% |
| `make baseline-test`, first run | `6e9a63ac` | **Failed, 561 of 562.** `test_scheduler`: *input folder that also holds an output stays watched*, "The scheduler did not end" |
| `make baseline-test`, after the fix | `c785e7cc` | Pass, 564 of 564, 326 s |
| `make check-boundaries`, after the fix | `c785e7cc` | Pass, 14 groups, 59 exact edges |

`make ci` was not repeated after the fix. It loads the scheduler only with the opt-in `--schedule`. Documentation changed after these runs.

**Cause of the failure.** The scheduler listed files before it recorded folder stats, so its polls missed a file created in between. The code is from DX2 W4. The race is reproduced, and that it caused this particular failure is inferred from the same message, case and path. In two reproduced cases the old order let a run with changed input pass: the file is removed again before the job ends, or a second writer of a shared output makes the scheduler capture it again. The stats are now recorded first, with one test for each place. Scheduler defaults did not change.

**Coverage differences.** Ten lines of the baseline were not covered in this run: `GltfDocument.cs` 110–113, `RaviaHotReloadHandler.cs` 197–199 and `ImageCacheManager.cs` 931–933. One line was gained. No product or product test file differs from the base. [DX2](dx2-evidence.md) names the `ImageCacheManager` lines and shows that they vary on unchanged code. For the hot reload lines it says only "three", so normal variation is very likely but not proven. They depend on garbage collection, and no test forces them. D accepts the run and keeps its comparison script unchanged, so the script still exits 1.

**Independent code review.** The findings included an equal-count swap that passed the suite budgets and a crash on `exclude = ["tests"]` in a `Cargo.toml`. All were accepted, and each was fixed or recorded as an open item. The final verdict is `clear`.

### Gates on main

Commit `2125506f`, tree `54d29ddc`. It differs from the reviewed candidate only in documentation. The checks ran one after another, each once, with three exceptions. Native modes and Android consumers ran twice, because their first run used an incomplete package feed. Both runs passed. `package.verify-three` first stopped after 2 s, because the failed optional pack had not built `Ravia.Three` yet. The table shows its second run.

| Check | Result |
|---|---|
| `make ci` | Pass, 2,272 s, `residual=0`. 5,692 cases, managed 333,922 of 370,559 lines, 90.11% |
| `make baseline-test` | Pass, 564 of 564, 291 s |
| Docs, desktop AOT, software opt-out, Three build, Rust for phones | Pass. The desktop AOT log names no sample that needed a second attempt |
| Phone AOT and phone builds, default and Three | Pass |
| Pack of the default and Three packages, `make verify-nuget`, native modes, Android consumers | Pass |
| Web, web parity, VS Code, Rider, IDE tests, whitespace | Pass |
| **`package.pack-optional`** | **Fail**, NU5123 in `Ravia.Camera.Apple` |
| **`package.verify-three`** | **Fail** in the iOS simulator step. Its later Android step never ran |

**Both failures are older than DX3.** Nothing outside `doc/` and `tools/validation/` changed since `789a11a5`. The records of that commit show only the plain pack and `verify-nuget`.

- **Optional pack.** `PackagePath` ends in a file name. For files without extension, NuGet takes it as a folder and adds the path again. Do not suppress the warning, because the framework binary would land in the wrong folder. `Ravia.Audio.Apple` and `Ravia.WebView.Apple` use the same pattern. `Ravia.Billing.Apple` and `Ravia.PushNotifications.Apple` show a form that avoids it.
- **Three on iOS.** `tools/Ravia.IosExports.targets` lists `ravia_basisu_init`, `_state_bytes` and `_transcode`, which are compiled as hidden and cannot be exported.

**Fixes, in `f29fe881`.** Camera, Audio and WebView now pack like Billing. The export list leaves out hidden symbols, which removes exactly these three names from both Three libraries and nothing from the default ones. The pack audit compares the path, number and content of every framework file, and rejects any other hidden `_ravia_` symbol. `LaneDW3bBoundaryAbiAndZeroGcTests` covers all five Apple adapters. `mobile-tools` now owes `package.verify-three`. Results are [below](#reruns-after-the-fixes).

**Hot reload lines.** `RaviaHotReloadHandler.cs` 197–199 were missed again. A temporary test forced a garbage collection between two registrations and hit exactly these lines. Without the collection it missed exactly these lines. D accepts them as varying.

### Reruns after the fixes

At the user's request, `f29fe881` and `371da5fa` got only the checks that they can affect. The other results are kept from `2125506f`. **`make ci` did not run as a whole on either commit.** Each check ran on a clean commit, on the same machine with the same SDKs. Logs are in `artifacts/dx3/w0/main/`, `main2/` and `main3/`.

| Commit | Results that count |
|---|---|
| `2125506f` | `make ci` for coverage, model test and all suites except `Ravia.Tests`. Docs, desktop AOT, software opt-out, Three build, Rust for phones, Android AOT, both Android builds, web, web parity, VS Code, Rider, IDE tests |
| `f29fe881` | `package.pack-optional` (615 s, 55 packages) and `package.verify-three` (1,160 s), which cover the plain pack and `verify-nuget`. Native modes, Android consumers, iOS AOT, both iOS builds, shell syntax, full `fmt-check` and `lint` |
| `371da5fa`, tree `1eab05d4` | Whitespace, `check-boundaries`, format of the changed file, `Ravia.Tests` (1,925 of 1,925), `scan.render-signature` (4 of 4), `make baseline-test` (328 s) |

**One test failed on `f29fe881`:** `PackNuGetScript_EmbeddedPythonAudit_ExecutesCleanlyAgainstSyntheticFeed`, 1,924 of 1,925 passed. The audit now reads `nm -gmU`, but the stand-in for `xcrun` in this test still printed the format of `nm -gjU`. The packages were correct. `371da5fa` changes that one line. The failure was avoidable: only 10 selected cases of `Ravia.Tests` ran before the commit, not the whole suite.

**The planner missed one check.** Its plan for `371da5fa` did not list `make baseline-test`, although `test_hidden_work.py` and three other self-tests read the C# files under `tests/`. D found this. It is a [W1 item](dx3-w0-ledger.md#decisions-needed).

**D's verdict.** The three commits together cover every check that the plan requires, and D found no later change that reaches a kept check. Under the rules in `371da5fa`, the verified ref may move only with a written one-time exception by the user. Against it: the rule was one commit old, the selection was corrected twice in review, and later reduced plans would not repeat a kept check. D prefers a full run if about two hours are acceptable. With an exception, D asks for a full run with all extras at the first W1 integration.

**One-time exception, 31 December 2026.** The user chose it in these words: "use the exception." On this basis the verified ref moved from `789a11a5` to `371da5fa` after `make baseline-test` had passed. It sets aside the full run on the new commit and the ban on reusing results of another tree, applies once, and does not cover the release of W1 or a push. The user approved both separately afterwards. **The first W1 integration needs a full run with all extras and without kept results.** The full record is in `artifacts/dx3/w0/main3/exception.md`.

## W1 results

**1 January 2027, Step 1 committed as `83728a24` above verified ref `371da5fa`; combined W1 verified on tree `ad584d68` and committed as `7b8f3758` (tree `555e253e`, `refs/ravia/verified-integration`).** Full records are in `artifacts/dx3/w1/{wave-ledger.json,wave-logs/,ci-archive/,lane-d/}`, which Git ignores.

### Host and inputs

Apple M1 Max (`arm64`), 10 cores, 64 GB, macOS Darwin 27.2.0, .NET SDK `11.0.100` (`maui-mobile 11.0.0/11.0.100`, `wasm-tools 11.0.101/11.0.100`), `rustc 1.95.0`, `cargo-llvm-cov 0.9.0`, `clippy 0.1.95`, `rustfmt 1.9.0-stable`, Xcode `27.2` (`27B52`), OpenJDK `25.0.5.1`, Android NDK `28.2.13676358`, Node `v24.8.0`, pnpm `12.21.0`.

- **Step 1 (`83728a24`):** Narrowed planner triggers for `tools/Ravia.IosExports.targets` and additive `modules.json` edits, and routed C# edits under `tests/` to the four self-tests that read them. Verified by `make baseline-test`, `make check-boundaries`, D's frozen Step 1 cases (`artifacts/dx3/w1/lane-d/step1-verdict.md`), and review before commit.
- **Lanes & tooling combined on `main` (`ad584d68`):** Lane A (`Ravia.Samples.M10.Tests`, `Ravia.Three.Video.Tests`, 17 neutral assets moved to `assets/fixtures/`, `FE-06` and `FE-07` retired to `0`), Lane B (`Ravia.Samples.{M2a2,M14,M15,M16,M16.Web}.Tests`, `tests/SharedData/`, 5 sample project references removed from `Ravia.Tests`, `FE-01` `46 -> 41`, M16 startup test, negative hidden `_ravia_` audit test, deterministic `ImageCacheManager` and `RaviaHotReloadHandler` tests), Lane C (5 Android adapters referencing `Ravia.Host.Android.Core`, `tools/Ravia.AndroidAdapterPack.targets`, `tests/AndroidHostConsumers/` lean/pack/Feed A/Feed B probes), Coordinator (`tools/validation/keep_results.py` + helper modules for tree-hash recording and *Keep passed results*, `tools/validation/native_flavor.py` native-flavor enforcement across all 22 suites and workspace checks).
- **Reference feeds:** Feed A `artifacts/nuget-previous` (`9c72b478`, 40 `.nupkg`, `build-manifest.json` 40/40 OK); Feed B `artifacts/nuget-pre-dx3` (`371da5fa`, 50 `.nupkg`, `build-manifest.json` 50/50 OK and `artifacts/dx3/w1/nuget-pre-dx3.sha256` 93/93 OK; user-approved deviation from `8a29ffac` to include the `f29fe881` Apple pack fix with zero Android diff).
- **Code review and pre-run gate:** Six rounds of independent cross-model review (`gpt-6.3-astra`, `high` effort; `.local/reviews/2026-12-31-dx3-w1/`) resolved 52 high/medium findings (`H1–H27`, `M1–M25`, with `H25` and `H27` fixed locally with regression tests per user choice and `L1` deferred per user decision). Verifier D Pass 2 issued **`GO`** on tree `ad584d68` (`artifacts/dx3/w1/lane-d/pre-full-run-verify.md`; all 50 touched non-test files `<= 1,000` LOC, max `native_flavor.py` 969 LOC). User completed manual testing and approved the full wave run.
- **Non-output ignored paths:** 22 pre-run paths (3 IDE/agent, 8 tool/NuGet caches & `ravia-model/vendor`, 7 VS Code extension staged artifacts, `.worktrees/`, `artifacts/`, `doc/plans/`, `.local/`) plus 4 Learn/DocFX outputs created during `docs.build` (`learn/.astro/`, `learn/_site/`, `learn/api/`, `learn/src/content/docs/api/`).

### Full unkept wave run on tree `ad584d68`

Run 1 executed via `keep_results.py run --no-keep` (0 kept results, all 28 checks planned against `371da5fa`; wall time `2h35m`, summed check time `150.1m`). **27/28 passed on Attempt 1**; `package.verify-three` failed solely on timing on `StyledConsumerApp`. After annotating the documented timing-only cause, `keep_results.py run` kept all 27 passing checks (against matching live `artifacts/nuget` feed `feed(55):c191324aa455`) and reran **only** `package.verify-three`, which passed in `1,203.9s`. Every run recorded `tree_before == tree_after == ad584d68` and `residual=0`.

| Check | Status | Duration | Key evidence (`artifacts/dx3/w1/wave-logs/`) |
|---|---|---:|---|
| `text.whitespace` | Pass | 0.6 s | Clean diff against `371da5fa` |
| `validation.selftest` | Pass | 529.9 s | `make baseline-test`: `637/637` OK |
| `ci.full` | Pass | 2,609.8 s | `make ci` (`run_id=e2ff7f7a`, peak 10.59 GB): boundaries PASS (`41` FE-01, `0` FE-06/07, `46/46` fixtures, `69/69` consumers), fmt/lint 0 warnings, `ravia-model` `57/57`, Rust `520`/`569`/`6` (`93.37%`/`93.46%`/`97.60%` lines), managed `5,698/5,698` (`90.09%`, `333,849/370,567`, 22/22 `native_flavors` clean) |
| `package.pack` | Pass | 314.6 s | `PACK_NUGET_AUDIT_PASS` (40 `.nupkg`, SW4 native symbols verified) |
| `package.pack-optional` | Pass | 625.2 s | `PACK_NUGET_AUDIT_PASS` (55 `.nupkg`, `feed(55):c191324aa455`) |
| `android.source-and-pack` | Pass | 356.5 s | Lean Core + 5 adapters + direct pack + Three propagation verified |
| `aot.desktop` | Pass | 384.2 s | 15/15 desktop samples passed (**2 timing-only second attempts** reported below) |
| `aot.mobile-android` | Pass | 311.3 s | M10 & M2c `.apk`/`.aab` NativeAOT + `MainActivity.cs` crash symbols |
| `aot.mobile-ios` | Pass | 352.8 s | M10 & M2c `ios-arm64` `.app` NativeAOT + `AppDelegate.cs` crash symbols |
| `build.android` / `build.android-three` | Pass | 82.9 s / 152.2 s | Clean Android default & Three builds |
| `build.ios` / `build.ios-three` | Pass | 181.3 s / 187.2 s | Clean iOS default & Three builds |
| `docs.build` | Pass | 99.5 s | DocFX `0 warning(s), 0 error(s)`; Starlight `2,172` pages built |
| `ide.rider-bundle` / `ide.tests` / `ide.vscode-bundle` | Pass | 33.0 s / 23.6 s / 10.2 s | `13/13` IDE tests passed; both IDE bundles clean |
| `native.three-flavour` | Pass | 43.6 s | `RAVIA_FLAVOR` fail-fast + 0 `ravia_three_*` symbols in default engine |
| `rust.mobile` | Pass | 209.5 s | All Android & iOS Rust targets clean |
| `rust.software-optout` | Pass | 137.9 s | SW4 opt-out: `0` `software::` symbols, GPU smoke 120f mean `1.873 ms`, 0 B GC |
| `text.shell-syntax` | Pass | 0.1 s | `bash -n` clean on `pack-nuget.sh` & `verify-web-parity.sh` |
| `web.e2e` / `web.parity` | Pass | 107.6 s / 104.6 s | Suite A `9/9`, Suite B `46` assets, `12/12` parity scenarios, 0 B GC |
| `android.adapter-consumers` | Pass | 434.5 s | Feed B (`371da5fa`, `93/93` SHA-256) strict ApiCompat + drop-in + clean-feed `.apk`/`.aab` NativeAOT for all 5 adapters |
| `android.consumers` | Pass | 84.9 s | Feed A (`9c72b478`) compatibility + Legacy `.apk`/`.aab` NativeAOT |
| `native.modes` | Pass | 80.8 s | `VERIFY_NUGET_M9_MODES_PASS` |
| `package.verify` | Pass | 911.2 s | `VERIFY_NUGET_M9_MODES_PASS` + `VERIFY_NUGET_FEED_PASS` |
| `package.verify-three` | Pass (Attempt 2) | 634.2 s (Att. 1) / 1,203.9 s (Att. 2) | **1 timing-only second attempt** on `StyledConsumerApp` (both attempts reported below); `VERIFY_NUGET_M16_STYLES_PASS`, `VERIFY_NUGET_M9_MODES_PASS`, `VERIFY_NUGET_FEED_PASS` |

### Permitted timing-only second attempts (both attempts reported)

1. **`aot.desktop` — `Ravia.Samples.M2a`:** Attempt 1 missed only `GPU swapchain init 86.06 ms >= 50.00 ms` (first frame `96.92 ms`, idle `0`, ThemeSwap `PASS`, `39.59 MiB`, 120f mean `1.780 ms`). Attempt 2 **PASS** (`45.95 ms` swapchain / `57.01 ms` first frame).
2. **`aot.desktop` — `Ravia.Samples.M3a`:** Attempt 1 missed only `GPU swapchain init 954.75 ms >= 50.00 ms` and `engine first frame 962.08 ms >= 100.00 ms` (idle `0`, ThemeSwap `PASS`, `49.30 MiB`, 120f mean `1.946 ms`). Attempt 2 **PASS** (`13.44 ms` swapchain / `20.03 ms` first frame).
3. **`package.verify-three` — `StyledConsumerApp` (`tools/verify-nuget-m16-styles.sh:311` omits `smoke.py`):** Attempt 1 (`20270101T030213Z-52f9cca9`) passed CPU smoke and missed only GPU `swapchain init 182.77 ms >= 50.00 ms` and `engine first frame 186.14 ms >= 100.00 ms` while `PackagedStyling=PASS`, idle `0`, `35.13 MiB`, ThemeSwap `PASS`, 120f mean `0.943 ms`, and `0 B` GC all passed. Attempt 2 (`20270101T031523Z-3b5ac18c`, run via `keep_results.py` keeping all 27 other checks) **PASS** cleanly (`swapchain init 12.99 ms`, `first frame 16.89 ms`, idle `0`, `34.80 MiB`, ThemeSwap `PASS`, 120f mean `0.877 ms`, `0 B` GC).

### Case, flavor and coverage reconciliation

- **Managed cases:** `5,698 / 5,698` passed (`0` failed, `0` skipped) across all 22 suites, matching W0 (`5,692`) + `artifacts/dx3/w1/combined-case-map.json` (`231` mapped moves + `6` documented new cases) with `0` mismatch in every suite (`Ravia.Three.Tests` `2,421` in `7m44s`, `Ravia.Tests` `1,821` in `3m31s`, `Ravia.Integration.Tests` `78` in `17m38s`, `Ravia.Samples.M10.Tests` `117` in `52s`, `Ravia.Samples.M16.Web.Tests` `44`, `Ravia.Samples.M16.Tests` `36`, `Ravia.Samples.M15.Tests` `14`, `Ravia.Samples.M14.Tests` `12`, `Ravia.Three.Video.Tests` `9`, `Ravia.Samples.M2a2.Tests` `2`, `Ravia.Runtime.Tests` `49`). Quiet-host watch item `LabelReviewTests.SwingingBetweenMoreLargeMeshesThanTreesAllocatesNothing(wait: False)` passed on Attempt 1 at `0 B`.
- **Native flavors & reports:** `inventory.py check-reports --no-trx --since 1798764427.0 --run-id e2ff7f7a` passed (`ok: true`, `problems: []`) with all 22 suites verified (`3` `three` `597f1ab1...`, `9` `default` `4ce1749a...`, `8` `ManagedOnly` `absent+stamp`, `2` `none` `absent`). Note: stock `make ci` did not set `RAVIA_TIMINGS`, so VSTest emitted Cobertura XMLs and console totals without `.trx` files; D accepted this for W1 given 22/22 suite count parity + static case-map verification and recommends always emitting `--logger trx` in `coverage:` starting in W2.
- **Product coverage lines (`W0 baseline` -> `W1`):** `90.09%` (`333,849 / 370,567`). Both W0 GC-varying regions (`ImageCacheManager.cs:931-933` and `RaviaHotReloadHandler.cs:197-199`) are now deterministically covered. All 7 assembly deltas were audited and accepted by D: `Ravia.Samples.M14` (`-46/+46` pure move to `tests/SharedData/M14SharedFormScene.ravia`), `Ravia.Samples.M2a2` (`-350/+207`, `-143` strictly `CreateTwoFrameApng` and `CreateDdsBc7` helpers moved to `tests/SharedData/ProceduralMediaFixtures.cs` and still executed by `Ravia.Tests`), `Ravia.Samples.M16` (`-73/+116`, `+43` net from `RunStartup` refactor), `Ravia.Host` (`+26` from `M16StartupTests`), `Ravia.Three` (`+3/-1`, `PickingCache.cs:107` background-worker timing guard), `Ravia.LanguageServer` (`-2`, `RaviaLspServer.cs:603-604` already in W0 18 varying lines and false in W0 `main` `371da5fa`), and `Ravia.Controls` (`-3`, `PagerView.cs:174-176` already false in W0 candidate and W0 `main` `371da5fa`, untouched in W1).
- **Open scopes & follow-ups:** Physical Android device `R5CY744Z59A` (0 `adb` runs), physical iOS devices, live Play Billing / Firebase FCM credentials, DRM, Windows, and Linux remain unverified. Known intermittent `F22` and `F23` did not occur and remain open. Low finding `L1` (`SpringAnimationAndHotReloadTests.cs` pre-notify pruning observation) remains deferred per user decision. Recommended W2 follow-ups: emit `--logger trx` unconditionally in `Makefile` `coverage:`, wrap `tools/verify-nuget-m16-styles.sh:311` with `smoke.py`, and use the recorded W1 check timings (`ci.full` 43.5m, repeated cold per-gate Rust builds ~55m, `package.verify*` ~26m, single-process `validation.selftest` 8.8m) to guide full-wave speedups alongside DX3's focused/affected-route work.
- **Verifier D Pass 3 verdict & closeout:** **`ready-to-commit`** on tree `ad584d68` (`artifacts/dx3/w1/lane-d/post-wave-verify.md`). With explicit user approval, W1 was committed on `main` as `7b8f375822cf0524716f6cc0d4fb99f4b1c115b4` (tree `555e253e`), `keep_results.py compare-commit` verified the commit tree (`certifiable=true`, `kept_count=28`, `rerun_count=0`, only `doc/build-improvement/` records added above `ad584d68`), W1 lane worktrees `.worktrees/lane-dx3-w1-{a,b,c}` and branches `dx/3-w1-{a,b,c}` were removed, and `refs/ravia/verified-integration` was advanced atomically from `371da5fa` to `7b8f3758`.

### Pre-W2 validation speedups (`43b8e422`)

**1 January 2027, committed on `main` as `43b8e422` (tree `0063721c`, 20 files, pushed to `origin/main`) before releasing W2.** Implemented Tier 1 + Tier 2 build/validation speedups and both W1 hygiene follow-ups without changing `planner.py` routes, public Video behavior, or `make affected` serial defaults:

- **Execution-level superset deduplication (`supersedes`):** `tools/validation/{manifest_schema.py,modules.json,keep_policy.py,keep_cli.py,keep_ci_rules.py,tree_ledger.py}` collapse 5 strictly redundant checks during full-wave runs (`28 -> 23`: `package.pack` -> `package.pack-optional`, `package.verify` & `native.modes` -> `package.verify-three`, `build.android` & `build.android-three` -> `aot.mobile-android`) while leaving standalone `planner.py` and affected routes untouched.
- **Wave-scoped shared disposable Rust session:** `tools/validation/{cleanup.py,keep_results.py,runner.py,baseline.py}` reuse one disposable `CARGO_TARGET_DIR` across a wave run (`cleanup.py gate --shared` / `shared_gate_session`) and delete it cleanly at wave end (`residual=0`).
- **Both W1 hygiene follow-ups:** `Makefile` `coverage:` now emits `--logger trx` unconditionally; `tools/verify-nuget-m15-external.sh` and `tools/verify-nuget-m16-styles.sh` wrap GPU smoke runs with `smoke.py` and support `--defer-gpu-smoke` / `--gpu-smoke-only`.
- **Parallelized verification & bounded wave DAG:** `tools/validation/run_selftests.py` (`setUpClass`-aware LPT `ProcessPoolExecutor` for `make baseline-test`), `tools/validation/aot_check.py` (two-phase build/smoke with default `RAVIA_AOT_WORKERS=1` honoring DX2 W4 10-core `ilc` saturation; `sample_pilot.py` updated for `SOFTWARE_SMOKE_SAMPLES`), bounded 3-phase tracks + quiet-GPU Phase C in `tools/verify-nuget-feed.sh`, 3-worker `adapters_legacy` in `tests/AndroidHostConsumers/verify.py`, and bounded DAG runner in `tools/validation/keep_parallel.py` (`--workers 2` default / `--serial`, `dotnet-release-src` & `native-cargo-write` conflict groups, isolated env for `validation.selftest`). Covered by 11 new unit tests in `tools/validation/tests/test_dx3_speedups.py`; all 20 touched files `<= 1,000` LOC.

**Targeted live verification on `43b8e422` (all modified paths, zero retries, `residual=0`):**

| Check | W1 baseline | `43b8e422` | Result / speedup |
|---|---:|---:|---|
| `make check-boundaries` | Pass | Pass | 0 problems (`46/46` fixtures, `69/69` consumers) |
| `make baseline-test` (`run_selftests.py`) | 529.9 s (`637/637`) | 104.2 s (`648/648`) | **5.1× faster** (bounded by 103.5 s single test) |
| `package.pack-optional` (in shared Rust session) | 625.2 s | 659.1 s | Pass (`55` `.nupkg`, `PACK_NUGET_AUDIT_PASS`) |
| `aot_check.py` (M14 GPU + CPU smoke) | — | 76.4 s | Pass, `0` retries |
| `package.verify-three` (parallel tracks + quiet GPU) | 1,203.9 s (`2,195.9 s` w/ superseded) | 574.8 s | **2.1× faster** (**3.8×** incl. superseded `package.verify` + `native.modes`), `0` retries |
| `android.adapter-consumers` (3-worker `adapters_legacy`) | 434.5 s | 205.3 s | **2.1× faster**, Feed B `93/93` SHA-256 OK |

**Verification status & handoff note:** `43b8e422` is ***not fully verified*** — `refs/ravia/verified-integration` remains at **`7b8f3758`** until DX3 W2's full unkept wave run on `main` verifies `43b8e422` and W2 together (`make ci`, full 15-sample `aot.desktop`, `aot.mobile-*`, `docs.build`, `web.*`, `ide.*`, `android.consumers`, `rust.mobile`, `rust.software-optout`, `native.three-flavour` remain open obligations for `43b8e422`). Note for W2 hygiene: `Makefile`'s `clean-temp` currently deletes macOS Release sample intermediates (`samples/*/{bin,obj}/Release/net11.0/osx-arm64`) but omits mobile Release outputs (`net11.0-ios` / `net11.0-android`; ~5.0 GB cleaned manually at W1 closeout).

## W2 results

**1 January 2027, on top of `faacf79c`, in the commit that adds this section.** Full records are in `artifacts/dx3/w2/`, which Git ignores: `wave-ledger.json`, `wave-logs/`, `ci-archive/`, `containment-{2,3,4,5}/`, `coordinator/`, `lane-{a,b,c,d}/`. The review is in `.local/reviews/2027-01-01-dx3-w2/`.

### What changed

- **A:** the 27 classes of `Ravia.Integration.Tests` are in five groups (`integration_groups.json`) with declared child processes, fixtures and output places. `containment.py` runs each class alone and compares what it starts and writes with that list: 79 tests, nothing unexplained. `Ravia.Samples.M7d.Web.Tests` is new.
- **B:** `Ravia.Tests` went from 1,821 to 28 cases. New suites: Rendering, Tools, A2Ui, Audio, Billing, Camera, PushNotifications, Video and WebView. **FE-01 went from 41 to 0.**
- **C:** 66 new cases for Video lifecycle, seeking, late resources, DRM state and idle behavior. No public Video type and no Video product code changed. D confirmed the deferral of the seek extraction. Five older product problems, F1 to F5, are described in `lane-c/product-findings/README.md` and not fixed.
- **Product files:** comments in two files, and `InternalsVisibleTo` for the new suites.

### Review and verification

- **Code review** by `gpt-6.3-astra` (high effort), five rounds, last verdict `clear`. All high and medium findings are fixed, except one part of H2, which was rejected with evidence that the reviewer accepted.
- **Verifier D:** GO before the full run and **ready to commit** after it (`lane-d/w2-verify-delta.md`, `w2-post-wave.md`). D corrected its first GO: it had compared selected checks and not selected cases, and so missed two gaps that the review found. In 7,245 simulated edits the corrected routes lose no case.
- **User decisions:** accept the wider routes for Sqlite, Compiler, RichText and Controls edits. Leave the namespace `Ravia.Tests` in 86 shared helper files. Fix later: `make test-lane` with a filter that matches nothing exits 0 (`Makefile:313`).

### Full run without kept results on tree `68efe736`

23 of 23 checks passed on the first run of each check, in 1 h 29 min (W1: 28 checks, 2 h 35 min). It also settles the open checks of `43b8e422`. The tree was the same before and after every check, `residual=0`.

| Check | Time | Check | Time |
|---|---:|---|---:|
| `ci.full` | 2,266 s | `android.adapter-consumers` | 238 s |
| `package.verify-three` | 559 s | `native.three-flavour` | 172 s |
| `android.source-and-pack` | 451 s | `rust.mobile` | 161 s |
| `aot.mobile-android` | 308 s | `build.ios`, `build.ios-three` | 145 s, 106 s |
| `package.pack-optional` | 303 s | `validation.selftest` | 143 s |
| `aot.mobile-ios` | 293 s | `docs.build` | 143 s |
| `aot.desktop` | 283 s | The other 9 checks | 1 to 85 s each |

- **Second attempts, timing only, in `aot.desktop`:** `Ravia.Samples.M14`, swapchain init 57.99 ms (limit 50 ms). `Ravia.Samples.M16`, swapchain init 131.19 ms (limit 50 ms) and first frame 140.34 ms (limit 100 ms). Both passed the second attempt.
- **Cases:** 5,764 in 32 suites, 0 failed, 0 skipped. All 5,698 of W1 are there by name, arguments and number. The 66 others are the new Video cases.
- **Coverage:** managed 333,882 of 370,567 lines, 90.10%. Rust 93.37% default, 93.46% Three, 97.60% M6b.
- **Ignored files:** the same 22 paths as in W1 before the run, and the four Learn outputs after it.

### Lines that the split had lost

16 lines of W1 were not covered. **11 vary:** `RaviaApp.SmokeCheck.Provider.cs` 746–749 and 752–755 and `AssetPump.cs` 52–54 were not covered in the W0 baseline either, with the same code. **5 were lost,** because they needed tests of different suites in one process: `MapLibreNativeLoader.cs` 249–250, `RustNativeLibraryResolver.cs` 207 and `RaviaTestHost.cs` 254–255.

Three direct tests cover them again (`coordinator/lines-recheck.txt`): `MapLibreNativeLoaderTests`, `RustFallbackResolverTests` and `RaviaTestHost_RefusesMainThreadActionsAfterDispose`. On tree `42fbba9c`, `keep_results.py` kept 21 results, including `ci.full`, and ran the 12 affected checks. All passed. The coverage numbers above belong to tree `68efe736`.

### Open

Physical devices (`R5CY744Z59A` was not used), DRM, Windows, Linux, and live Play Billing and FCM credentials. F22 and F23 did not occur and stay open. Video problems F1 to F5 need an owner. F1 and F3 first: a paused video can miss a seek, and a rejected frame can keep the loop busy.

**Time.** `make ci` takes 38 min (41 min in W0), because Integration (17 min) and then Three (8 min) set its length. The split alone does not shorten it.

**Everyday edits.** No run was timed again. The planner lists these cases for the three W0 edits (`make affected`):

| Edit | Cases at W0 | Cases now | W0 time, warm |
|---|---:|---:|---:|
| Geometry overlay | 2 and Rust checks | 2 and Rust checks | 197 s |
| M16 startup local | 1,925 | 36 | 240 s |
| DataGrid radius | 5,407 | 2,680 | 1,813 s |

The DataGrid edit still selects all 79 Integration cases, about 17 min. A filter for the classes that use DataGrid would avoid most of that, as W0 already noted. The user decided to make the Integration suite itself faster first, and to measure in the next wave.

## Faster Integration suite

**1 January 2027, on top of `e8b5ae3f`.** Records are in `artifacts/dx3/w3-int/`. `make coverage` starts `tools/validation/integration_run.py`, which runs `templates-cng` in the repository, `feed-consumers` in one copy and the other three groups in a second copy, and joins the reports. `templates-cng` stays in the repository, because its tests compare the app tasks with the build of the suite, and a nested build in a copy changes them. `make affected` is unchanged.

| | W2 | Now |
|---|---:|---:|
| `make ci` | 2,266 s | 2,119 s |
| Integration, with the copies | about 1,035 s | about 750 s, of which about 160 s for the copies |
| Copies, after a later change of the script | | 9 s in a short try |

- **One `make ci`** on tree `b3e65c17`, the same before and after, `residual=0`, no swap growth. 5,767 cases in 32 suites, none failed or skipped. All 5,764 of W2 are there, and the three others are the tests added after that run. Coverage 333,879 of 370,567 lines, 90.10%.
- **Lines:** 13 of W2 were not covered, and 10 others were. 12 of the 13 were not covered in W0 and W1 either. The last one, `EventHandlerSignatureTable.cs:220`, is in a method that Integration does not run.
- **After that run** only the copying in `integration_run.py` changed: file clones instead of `tar`, and only the engine library instead of the whole Cargo folder. Checked with 15 tests in all three places, 64 self-tests and `make check-boundaries`. `make ci` did not run again, so a new total is not measured. About 33 min is expected.
- **User decision:** no separate runs of the suite before and after, no DataGrid timing, and one `make ci` instead of the full run, although the Makefile changed. All other checks of the full run stay open, and the verified ref stays at `e8b5ae3f`.
- F22 and F23 did not occur. Physical devices, DRM, Windows and Linux stay unverified.

## W3 results

**1 January 2027, on top of `10d665a4`, in the commit that adds this section.** Full records are in `artifacts/dx3/w3/`, which Git ignores: `dispatch.md`, `coordinator/`, `lane-{a,b,c,d}/` and `review/`.

### What changed

No C# product file changed. The only change in product source is 25 more compile-time offset checks in Rust.

| Slice | Delivered | Closed without a move, and why |
|---|---|---|
| Coordinator | `make test-lane` fails if a filter matches no test, through `RunConfiguration.TreatNoTestsAsError`. It counts only its own run, so an old report cannot matter | A filter that matches only skipped cases still passes and prints `Skipped!`. The plan asked for a failure. That needs a new gate script, no case is skipped today, and the runner rejects 0 executed cases |
| A · Contracts | The layout proof left `Ravia.Rendering.Tests`, which has 16 direct project references. Types of `Ravia` are checked in `Ravia.Runtime.Tests`, types of `Ravia.Gpu` in `Ravia.Engine.Tests`. New cases compare C# with the Rust sources: structs, enums, flags, capacities and exports | **No separate contracts project.** The contract files need 236 of the 270 files of `Ravia`. A split would remove no compile edge and change type identities |
| B · Runtime | 15 cases moved from Portable to Runtime.Tests, so they build without Controls, Host, Gpu, Compiler and Navigation. 6 new cases record how a style target is named. `make quick` for a styling edit runs 19 cases instead of 2 | `src/Ravia` references only Bridge, so no product split is needed. `"Ravia.Controls/"` in `ComponentHost.Diagnostics.cs` stays, because every neutral rule changes a name for some component |
| C · Platform | Each of the 18 ways to drop an Android frame closes its fence and releases its buffer exactly once. A test allows exactly one OS import in `Ravia` and none in `Ravia.Bridge` | `libc close` stays: an app can use `ExternalTextureHost` without Android Core, and its dropped fences would leak. The Mach calls in `ProcessMetrics` stay: headless Mac processes would report a different value |

**Selection.** In 1,170 simulated edits 25 plans differ. 5 follow a moved class, 20 add native checks for `FrameArena*.cs`. The simulation covers edits in `native/`, `Ravia`, `Ravia.Gpu` and `Ravia.Bridge`. **Accepted loss:** 86 private files of `src/Ravia` no longer select the moved layout cases, because they do not declare a layout. D agrees.

### Review and verification

- **Verifier D** froze its expectations before it saw a result and gives **GO for the full run** on tree `c56cda17`, before the review fixes. Those changed two test files of the Engine suite and no product or selection file. D corrected three points of the freeze: 9 more Portable cases could move, one struct does have a C# twin, and one test collection does exist in Portable.
- **Code review** in a fresh context, round 1: 1 medium and 3 low findings. The medium one: two combined capability flags could not be read from Rust and counted as equal. Fixed, with two of the low ones. The third, repeated assertions, was rejected, because they are older than W3 and a moved case keeps every assertion. Round 2 on tree `1ab2258e`: **clear**, with 2 low findings. Both are settled: pointers and nested structs are now compared by type, which two injected faults confirm, and this section names the missing limits.
- **Cross-model review** (`neon`, high effort), round 1 on tree `39cc4779`: 2 medium and 5 low findings. Both medium ones are fixed. The Rust reader now fails on a declaration that it cannot read, and C# flag names without a Rust constant are compared by value. 6 new cases for the reader, which are not in D's list of expected cases. Four injected faults failed exactly the four flag cases. Round 2 on tree `9361c3d7`: **clear**. Of the 5 low findings, the one about the performance register is fixed. The user left the other 4 open. They are listed in `.local/reviews/2027-01-01-dx3-w3/ledger.md`.
- **Checks on the combined files:** Runtime 221 passed and `make baseline-test` 724 passed on `c56cda17`. Engine 137 passed after the last test change. `make check-boundaries` and the format check pass. Rendering (694), Portable (136) and the native frame, layout and text tests (54, 10, 32) passed in their lanes, on the same files. The [full run](#full-run) repeated all of them.

### Full run

Tree `a18eb6e4`, without kept results, 1 h 31 min. 21 of 22 checks passed on their first run. The tree was the same before and after each of them.

- **Cases:** 5,922 in 32 suites, 0 failed, 0 skipped. These are the 5,916 that D expected and the 6 that the review added.
- **Coverage:** managed 333,907 of 370,567 lines, 90.11%. Rust 93.37% default, 93.46% Three, 97.60% M6b.
- **Desktop AOT failed first.** `Ravia.Samples.M0` missed only the frame time limit of 8.33 ms, in both attempts: p95 9.203 ms and 15.260 ms. Load from other programs is the likely cause, but it is not proven. Product code differs from the verified `e8b5ae3f` only in compile-time asserts and comments. The user allowed one rerun with another project paused and agreed to count a pass. It passed for all samples, M0 at the first attempt with p95 2.714 ms. Only documents changed during the rerun.
- **Second attempt in that rerun, timing only:** `Ravia.Samples.M2c`, swapchain init 356.56 ms (limit 50 ms) and first frame 377.70 ms (limit 100 ms). Then 12.25 ms and 31.10 ms.
- **Six product lines lost their coverage** against the run before, and 34 gained it. `MapLibreNativeCallbacks.cs` 528-529 are known to vary. **Open:** `DecodeScheduler.cs` 613-616 in `Ravia.Three` were covered in all four runs since W0. They ask the renderers to draw again when a texture is disposed while its image loads and a copy waits for it. Code and tests did not change. 37 related tests of `Ravia.Three.Tests` did not reach them either. From reading the code only the M10 sample tests can, depending on whether the image decodes before a page closes. No run proves it.
- **D:** Ready to commit. Desktop AOT counts only through the decision of the user, because the cause is not proven. D accepts the six lines as an open record.

### Input for W4

"Stays" must not leave the runtime. Public types keep their assembly, name and signature, so W4 can move only private policy unless the user decides otherwise.

| ID | W4 lane and responsibility | Files in `src/Ravia` | Stays in the runtime |
|---|---|---|---|
| C1 | A · name of a control target | `Components/ComponentHost.Diagnostics.cs:244-268` | lookup of the component. Needs a decision about an API first |
| C2 | A · slivers, used only by `Ravia.Controls` | `Controls/Sliver*.cs`, `ScrollStateTable.Sliver.cs`, `VirtualizeGrid.State.cs`, `Arena/FrameBuilder*.M8a1.cs` | scroll slots, sticky nodes, `VirtualizeStateTable` |
| C3–C6 | A · list windows, handler hooks, control lifetime, selection | `VirtualizeStateTable.cs`, `OverlayTabHandler.cs`, `ComponentHost.Controls.cs`, `SelectionAreaStateTable*.cs` | all of it. Shared by several features |
| M1 | B · playback policy, with F1–F5. F5 is in `Ravia.Video.Android` | `Video/{VideoManager,VideoSlotTable,IVideoSurfaceBackend}.cs`, `Arena/FrameBuilderState.Video.cs` | handle lifetime, submit order, dirty and idle state |
| M2 | B · player contract | `Video/VideoTypes.cs`, `IVideoPlayer`, `IVideoController` | all of it |
| P1 | C · native views | `NativeHost/*`, `OpenNativeHost` | slots and placement |
| P2 | C · viewport producers | `Viewports/GpuViewportManager.NativeProducer.cs` | slots, frame order, enum values shared with Rust |
| P3–P5 | C · system material, custom renderer, image loader hook | `ISystemMaterialProvider.cs`, `ComponentHost.Web.cs`, `ImageCacheManager.Custom.cs` | all of it. They name no feature |
| - | C · OS import in a feature | `malloc_zone_pressure_relief`, `Ravia.MapLibre/Native/MapLibreNativeCallbacks.cs:713` | not in the runtime |

Nine lifecycle cases in `Ravia.Video.Tests` need only `Ravia`. Decide their owner together with M1.

### Product findings without an owner

All are older than W3. A fix changes behavior, so each needs a decision. Each has a GitHub issue since 1 January 2027.

1. **Shortcut key** ([#18](https://github.com/ravia-ui/ravia/issues/18)). `InteractionController` uses Command only on macOS, `ShortcutChord` documents it for iOS too. By reading the code, Command shortcuts fail for WebGPU in a browser on a Mac. Not run.
2. **Hardware keys on iOS and Android** ([#19](https://github.com/ravia-ui/ravia/issues/19)). The shipped hosts pass no key press to components, so shortcuts do not work there.
3. **Fence in the default method** ([#20](https://github.com/ravia-ui/ravia/issues/20)). `IExternalTextureHost.PublishAndroidHardwareBuffer` releases the buffer but never closes the fence, against its documentation.
4. **Closer that throws** ([#21](https://github.com/ravia-ui/ravia/issues/21)). A custom `closeFenceFd` that throws skips the release callback.

### Limits

- Exports are compared by name, not by parameters. The target type of a pointer, `f32` and `f64` constants, and enums without a Rust constant are not compared.
- The import test sees P/Invokes in `Ravia` and `Ravia.Bridge` only.
- A private runtime edit still rebuilds the contracts, because they share an assembly.
- The built-in fence close on Android needs a device. 32-bit layouts were not run.

## W4 results

**2 January 2027, on top of `0d0e01a2` (verified W3 ref `2c277e48`), in the commit that adds this section.** Full records are in `artifacts/dx3/w4/`, which Git ignores: `dispatch.md`, `issues-18-21-triage.md`, `wave-ledger.json`, `wave-logs/`, `ci-archive/`, `coordinator/`, `lane-{a,b,c,d}/`, and `review/`. Cross-model review ledgers are in `.local/reviews/2027-01-02-dx3-w4/` (Opus) and `.local/reviews/2027-01-02-dx3-w4-astra/` (Astra).

### What changed

| Slice | Delivered | Retained / closed without moving, and why |
|---|---|---|
| A · Controls, Navigation & RichText | Extracted 3 narrowed test suites (86 cases moved, 0 lost) under [§5 criteria](dx3.plan.md#5-w4--complete-feature-migrations): `Ravia.Navigation.Tests` (ManagedOnly, 3 direct refs, 15 moved + 3 added = 18), `Ravia.RichText.Tests` (ManagedOnly, 3 direct refs, 3 moved), and `Ravia.Controls.Rendering.Tests` (Source, 5 direct refs, 68 moved + 4 goldens, in `tests-first.slnf`). Split `navigation` and `richtext` out of `controls` in `modules.json`. Shared `tests/SharedData/ZeroGcTestHelper.cs` across Controls and Navigation ManagedOnly suites. Cut DataGrid affected cases from **2,660 → 153** (Integration **79 → 3**), TreeView **2,660 → 62**, NavLink **2,660 → 120**, RichText **1,199 → 99**, while keeping `ControlMetrics.cs` wide (2,645 cases) and retaining `ParityDifferentialTrees` / M4b / M16 / M7d.Web consumers | **C2 slivers** closed without moving: `SliverScrollCoordinator`, `SliverTypes`, and `FrameBuilder.M8a1` are public in `Ravia` and tightly coupled to unsafe `FrameBuilderState` / `ScrollStateTable` / `VirtualizeStateTable`. **C1** stays (`ResolveComponentStyleTargetDisplayName` fallback changes display names without an API decision). **C3–C6** verified as shared cross-feature runtime hooks. `Link.cs` stays wide due to short-identifier scan collision |
| B · Media (Video F1–F5, Audio, Camera) | Fixed Video **F1** (remount/handoff seek wakeup retention + `WebVideoAdapterRegistry` Web parity), **F3** (`SubmissionRejected` prevents paused-loop spin), **F2** (late `SetPlayerFactory` & `AttachVideoManager` dirty memoized owners), **F4** (`null` backend settles cleanly and `RebindBackend` suppresses duplicate wakeups while preserving paused DRM callback telemetry and hostless event history), and **F5** (extracted zero-GC `AndroidPendingSeekState` for pre-prepare seeks, verified via unit tests and `android.lean-playback` NativeAOT `.apk`/`.aab`). Split `OpenNativeHost` into `FrameBuilderState.NativeHost.cs`. Extracted `audio`, `audio-android`, `camera`, `camera-android` from `device-features` with strict B1 isolation, transitive `test.web` / `test.samples.m7d.web` / `test.ravia` / `test.integration` consumer routes, and `android.lean-{audio,camera}` probes | **M1** runtime seek dispatch across all 4 seek sites and **M2** public contracts stay in `src/Ravia/Video/` under Option A to preserve all 27 public Video types and third-party `IVideoPlayer`/`IVideoController` compatibility (moving would require new public hooks, out of DX3 scope). Kept all 9 runtime-only Video lifecycle methods (18 cases) in `ManagedOnly` `Ravia.Video.Tests` to avoid fragmenting 5 cohesive classes. Residual Audio/Camera cross-feature and GPU tests stay in `Ravia.Tests` (`7` cases) to preserve `ManagedOnly` isolation |
| C · Maps, MapLibre & Plugins | Split `maps` and `maplibre` into B1-enforced modules (`Maps` cannot depend on `MapLibre`). Closed missed `ManagedOnly` `test.web` edges on `WebMercatorProjection.cs` and `HttpMapTileSource.cs`, plus `MapController` / `PolylineSimplifier` / `MapLibreView` consumers. Extracted `billing`, `billing-android`, `webview`, `webview-android`, `push`, `push-android` from `device-features` with focused quick suites and `android.lean-{billing,webview,push}` probes. Added PE-metadata boundary tests (`MapsIsolationBoundaryTests.cs`, `MapLibreOsImportGuardTests.cs`). Verified 10/10 B1 negative dependency probes and 6/6 positive fault proofs. Zero edits to `src/Ravia` | **`malloc_zone_pressure_relief`** stays in `Ravia.MapLibre/Native/MapLibreNativeCallbacks.cs:713` (sole OS import outside `maplibre-native-c`, strictly guarded by `IsMacOS() || IsIOS()` and locked by `PEReader` guard test). **P1–P5** verified as generic feature-agnostic runtime contracts in `src/Ravia`. No new `Maps.Rendering.Tests` / `WebView.Rendering.Tests` projects created (all residual GPU cases belong with `Ravia.Rendering.Tests` / `Ravia.Tests`) |
| Coordinator · Registration & M10 fix | Combined `A -> B -> C` across 114 modules, 103 checks, 35 suites, 78 B8 fixtures, and 238 private consumer checks; kept all 9 existing W5 engine checks intact; fixed pre-existing `samples/Ravia.Samples.M10.Shared/ShadowGallery.ravia.cs` (`Renderer.Info.Reset()` in `Start()` when `_perf` is true) caught during Wave Run 1 + added deterministic regression test `BenchmarkStartResetsStaleRenderCountersBeforeAccumulating` | All touched non-test files are `<= 1,000` LOC (max `tools/validation/boundaries.py` = `995` LOC; split before adding W5 rules) |

### Review and verification

- **Verifier D (Phase 1 blind freeze + Phase 2 verification):** Froze 5,922 baseline cases and 14 §7 acceptance scenarios from `0d0e01a2` (`w4-freeze.sha256` `3/3 OK`). Pass 1 issued `HOLD` for 2 registration blockers (10 missed transitive `test.web` edges across Audio/Camera/Maps and leaving Audio/Camera in unconstrained `device-features`). After resolving both blockers and Review Round 1 fixes, Pass 2 on tree `f93cac9e` issued **`GO`** (`0` missed transitive Web edges, `10/10` B1 negative probes rejected, `android.lean-{audio,camera}` wired, Feed B `93/93 OK`, `0` W5 or #18–21 drift).
- **Fresh-Context `ravia-code-review` (2 rounds):** Round 1 found 1 medium (`VideoManager.RebindBackend(null)` duplicate wakeup) and 2 low (`ComponentHost.AttachVideoManager`, `MapLibreOsImportGuardTests` PE reader). All 3 fixed with 3 regression tests; Round 2 on tree `f93cac9e` returned **`clear`**.
- **Cross-Model Review — Opus (`claude-opus-5-6`, 2 rounds):** Found 1 medium (`src/Ravia.Video.Web/WebVideoAdapterRegistry.cs` F1 parity on remount/handoff). Fixed with 3 new Web F1 cases in `LaneDW5bVideoAndCameraTests.cs`; Round 2 returned **`clear`**.
- **Cross-Model Review — Astra (`gpt-6.3-astra`, `high` effort, 3 rounds):** Found 2 high (`H1` cross-feature Audio/Camera consumers, `H2` M7d.Web zero-GC gate for Audio/Camera/MapLibreView), 8 medium (`M1` `MapController` Web host sync, `M2` `PolylineSimplifier` rendering consumer, `M3`/`M7` `NavLink`/`NavHost`/`ShellNavHost` ManagedOnly behavior + render-execution verification, `M4` deferred paused DRM callback telemetry, `M5` private Video factory external consumer, `M6` `AndroidPendingSeekState` F5 route filter, `M8` hostless telemetry refresh event preservation), and 1 low (`L1` duplicate `ZeroGcTestHelper`). All **11 / 11** findings were fixed with 7 new regression tests and frozen B8 fixtures (`0/78` fixtures, `0/238` consumers); Round 3 on tree `092d0d1d` returned **`clear`**.

<a id="w4-full-run"></a>

### Full run and kept-results rerun

- **Run 1 (`092d0d1d`, `--no-keep`, `1h22m04s` wall):** **20 / 22** checks (+ 5 superseded) passed on the first attempt (`tree_before == tree_after == 092d0d1d`, `residual=0`). Two checks failed:
  1. `ci.full` (`1,950.7 s`): 1 of 5,965 cases failed — `Ravia.Samples.M10.Tests.Components.ShadowElementsTests.GalleryAnimatesAndPauses(spotlight: True)` (`Expected: 17, Actual: 14`). Root cause proven pre-existing in `samples/Ravia.Samples.M10.Shared/ShadowGallery.ravia.cs:83`: async `uv_grid.png` decode triggered `RenderLastSafely` (`FrameCalls=1, DrawCalls=2`) before `Start()` disabled `AutoReset` without calling `Renderer.Info.Reset()`, producing `(2 + 6×17) / 7 = 14`. Fixed with `Renderer.Info.Reset();` in `Start()` + deterministic regression test `BenchmarkStartResetsStaleRenderCountersBeforeAccumulating`.
  2. `rust.software-optout` (`76.1 s`): missed only `GPU swapchain init 72.34 ms >= 50.00 ms` on single attempt (`0 B` GC, `0` idle frames, 120f mean `2.445 ms` / p95 `4.080 ms`). User authorized a timing-only rerun.
- **Run 2 (`6cfa6ea9`, `keep_results.py run`, `54m07s` wall):** After annotating both causes in `wave-ledger.json`, `keep_results.py` kept the **14** unaffected passing checks from `092d0d1d` and ran the **8** affected/failed checks on exact tree `6cfa6ea9`: **8 / 8 PASSED** (`tree_before == tree_after == 6cfa6ea9`, `residual=0`). `keep_results.py plan` reports **`Mode: integration | certifiable=True | planner=full | Keep: 22 | Run: 0 | Superseded: 5`** (`build.android`, `build.android-three`, `native.modes`, `package.pack`, `package.verify`).

| Check | Certified tree | Time | Key evidence (`artifacts/dx3/w4/wave-logs/`) |
|---|---|---:|---|
| `ci.full` | `6cfa6ea9` | 2,158.6 s | `make ci` (`run_id=8f90f785`): boundaries PASS (`0/78` fixtures, `0/238` consumers, `0` legacy debt), fmt/lint 0 warnings, `ravia-model` `57/57`, Rust `520`/`569`/`6` (`93.37%`/`93.46%`/`97.60%`), managed **`5,966 / 5,966`** across **35 suites** (`90.11%`, `334,059 / 370,710`, 35/35 `native_flavors` clean) |
| `package.verify-three` | `092d0d1d` | 548.2 s | Supersedes `package.verify` + `native.modes`; `0` retries |
| `android.source-and-pack` | `092d0d1d` | 482.4 s | Core + all 5 adapters + direct pack + Three propagation |
| `package.pack-optional` | `092d0d1d` | 428.9 s | Supersedes `package.pack`; 55 `.nupkg`, `PACK_NUGET_AUDIT_PASS` |
| `aot.mobile-ios` / `aot.mobile-android` | `6cfa6ea9` | 305.4 s / 295.4 s | Supersedes `build.android` + `build.android-three`; NativeAOT `.app` / `.apk`+`.aab` |
| `aot.desktop` | `6cfa6ea9` | 296.4 s | 15/15 desktop samples passed (**2 timing-only second attempts** reported below) |
| `android.adapter-consumers` / `android.consumers` | `092d0d1d` | 256.0 s / 63.8 s | Feed B (`371da5fa`, `93/93` SHA-256) & Feed A (`9c72b478`) NativeAOT `.apk`/`.aab` |
| `validation.selftest` | `6cfa6ea9` | 170.4 s | `make baseline-test`: `724 / 724` OK |
| `rust.mobile` / `native.three-flavour` / `docs.build` | `092d0d1d` | 168.5 s / 164.7 s / 151.0 s | Mobile Rust targets, `RAVIA_FLAVOR` fail-fast, DocFX 0 warnings + Starlight |
| `build.ios` / `build.ios-three` | `092d0d1d` / `6cfa6ea9` | 93.7 s / 84.5 s | Clean iOS default & Three builds |
| `rust.software-optout` | `6cfa6ea9` | 72.3 s | Attempt 2 PASS: swapchain `19.17 ms`, first frame `28.56 ms`, `0` idle frames, `0 B` GC, p95 `3.224 ms`, `0` `software::` symbols (Attempt 1 on `092d0d1d` missed only swapchain `72.34 ms >= 50 ms`) |
| `web.e2e` / `web.parity` / `ide.*` / `text.whitespace` | `092d0d1d` (`whitespace` `6cfa6ea9`) | 0.4 s – 72.7 s | All 6 passed on Attempt 1 |

- **Permitted timing-only second attempts in `aot.desktop` (`6cfa6ea9`, both attempts reported):**
  1. `Ravia.Samples.M1`: Attempt 1 missed only `GPU swapchain init 175.07 ms >= 50.00 ms` and `engine first frame 183.46 ms >= 100.00 ms` (`ThemeSwap PASS`, `51.09 MiB`). Attempt 2 **PASS** (`12.34 ms` / `19.21 ms`, `41.38 MiB`).
  2. `Ravia.Samples.M2b`: Attempt 1 missed only `GPU swapchain init 405.76 ms >= 50.00 ms` and `engine first frame 432.44 ms >= 100.00 ms` (`ThemeSwap PASS`, `42.53 MiB`). Attempt 2 **PASS** (`14.83 ms` / `36.58 ms`, `42.55 MiB`).
- **Case & coverage reconciliation (`artifacts/dx3/w4/ci-archive/`):** `5,966 / 5,966` passed across 35 archived `.trx` files (`0` failed, `0` skipped = `5,922` W3 + `44` added, `86` moved, `0` removed; matches `combined-case-map.json`). Managed Debug SingleHit coverage is **`90.11%`** (`334,059 / 370,710`, `+152` net covered lines vs W3 `333,907 / 370,567`; `Ravia` `+123/+122`, `Ravia.Video.Web` `+20/+20`, `Ravia.Samples.M10.Shared` `+1/+1`, `Ravia.Three` `+5/+0`, `Ravia.Diagnostics` `+5/+0`; only 2 unchanged lines lost coverage: `src/Ravia.LanguageServer/Handlers/RaviaLspServer.cs:603-604` async cancellation timing, previously documented as varying in W0/W1). Rust coverage unchanged at `93.37%` / `93.46%` / `97.60%`.
- **Ignored non-output paths:** 26 paths verified before and after runs (same 22 pre-run paths as W1–W3 + 4 Learn/DocFX build outputs; zero unexplained files).

### Separate issues #18–21 and open obligations

- **Issues #18–21 (`artifacts/dx3/w4/issues-18-21-triage.md`, tracked separately; zero code changes in W4):** The user approved all four coordinator recommendations on 1 January 2027:
  - **#18 (`18-A`):** Unify `InteractionController._platformPrimaryModifier` with `ShortcutChord.DefaultPlatformPrimaryModifier` + detect Apple platforms in `Ravia.WebGpu` JS/host — queued as a standalone post-W4 slice.
  - **#19 (`19-A`):** Hardware keyboard dispatch on iOS/Android — queued as a dedicated post-DX3 mobile feature slice after #18's iOS default alignment.
  - **#20 (`20-A`) & #21 (`21-A`):** Fix default `IExternalTextureHost.PublishAndroidHardwareBuffer` fence close on Android + centralized `try/finally` release & redraw exception safety together in a small standalone post-W4 runtime slice.
- **Open scopes (unverified):** Physical Android/iOS devices (including live Android hardware `MediaPlayer.SeekTo` proof for Video F5), FairPlay/Widevine/PlayReady DRM, Windows, Linux, live Play Billing and FCM credentials, and known intermittent `F22`/`F23` (did not occur).
- **W5 carry-forward:** `tools/validation/boundaries.py` stands at `995` LOC (5 lines under the 1,000-line ceiling) — split cleanly before adding W5 façade/Three boundary rules.

## W5 results

**2 January 2027, combined uncommitted candidate on `main` above `f1cec6f0` (verified W4 ref `d9dc4ade`; intervening diff `d9dc4ade..f1cec6f0` was 10 doc files only).** Full records are in `artifacts/dx3/w5/` (Git-ignored): `wave-ledger.json`, `wave-logs/`, `ci-archive/` (`coverage.json`, `coverage-lines.json`, 35 `.trx`), `lane-{a,b,c,d}/`, and `w5-code-review.md`. Opus 5.6 cross-model review ledger is in `.local/reviews/2027-01-02-dx3-w5-opus/`.

### What changed

| Slice | Delivered | Invariants & scope boundary |
|---|---|---|
| Coordinator · Pre-W5 split & shared registration | Split `tools/validation/boundaries.py` (`995` LOC) into `boundaries.py`, `boundaries_native.py`, and `boundaries_consumers.py` before adding W5 rules. Wired `Makefile` (`--dev-cache-scope`, `clean-dev-cache`, `clean`, `clean-temp`, `disk-usage`, `worktree-remove`, Darwin `MACOSX_DEPLOYMENT_TARGET ?= 13.0` parity), `cleanup.py`, `runner.py` (deferred `scope=quick` cache lookup + multi-check scratch isolation), `keep_ci_rules.py`, `engine_probe.py`, `modules.json` (`test.native.three`, retired `rust.software-optout` & `native.three-flavour`), `AGENTS.md`, and `rust-cleanup.md` | Every modified non-test source file `<= 1,000` LOC (max `sample_pilot.py` `993`, `ravia-native-stamp.py` `989`, `verify-nuget-feed.sh` `987`, `native/ravia_gpu/src/lib.rs` `985`, `cleanup.py` `972`) |
| W5.1 A · Unified native engine & façade Three adapter | Unified `ravia_native` unconditionally across desktop, iOS, and Android (`176` C ABI exports + `4` `basisu` arena hooks + `3` hidden Basis symbols; `0` legacy `#[cfg(feature = "...")]` native flavor gates). Moved `three_producer.rs` and its tests to `ravia_native` with RAII `Drop` forwarding pipeline-compile reclamation to `ravia_gpu::native_heap`, renamed generic conversion helpers to `ravia_gpu::dynamic_convert`, and severed `ravia_gpu -> ravia_three` (`cargo tree` mutual isolation proven). Enabled independent `make test-native-layer CRATE=ravia_three` (`177/177`, `sort_matches_r186` `1/1`, zero-match exit `2`) | `ravia_pt_engine` (M6b) stays separate (`6/6`, `97.60%` coverage). Mutual renderer isolation locked by `boundaries_native.py` (`0/80` fixtures) |
| W5.1 B · Managed software renderer permission | Implemented internal process-cached `Ravia.EnableSoftwareRenderer` (`RuntimeHostConfigurationOption`) policy in `Ravia.Gpu` (`RaviaSoftwareRendererPolicy.cs`): desktop unset/`true` allowed (GPU still default), `false` disabled; mobile unset/`false` disabled, `true` direct-only; mobile host fallback unconditionally off. Guarded `RaviaSoftwareRenderer` ctor/`TryCreate` (`0 B` GC on rejection) and `RaviaOffscreenRenderer` before native calls. Wired separate policy-vs-compiled reporting across `Ravia.Host`, `Ravia.Host.MacOS`, `Ravia.Testing`, `DoctorProbes`, and M14 showcases with `3x3` matrix + identical-dylib SHA-256 separate-process tests | **0 new public C# APIs.** NativeAOT M14 smoke verified `libravia_native.a` unchanged (`44dcd261...`) under `RaviaEnableSoftwareRenderer=false` (`--renderer=software` exit `1` `UnsupportedMode`, GPU smoke PASS) |
| W5.1 C · Consolidated native payloads & compatibility | Consolidated `Ravia.Native.{osx-arm64,ios,android-arm64}` as sole payload owners carrying `THIRD-PARTY-NOTICES.md`, `-lc++` (macOS/iOS), `LinkStandardCPlusPlusLibrary=true` (Linux Source NativeAOT), and `RAVIA_NATIVE_PACKAGE` mixed-package guards. Converted `Ravia.Native.Three.{osx-arm64,ios,android-arm64}` into dependency-only compatibility shims (zero payloads/targets, exact `[0.1.0-alpha.6]` pin). Updated `pack-nuget.sh`, `verify-nuget-feed.sh`, `verify-nuget-m9-modes.sh`, CLI, templates, M10 samples, and `learn/` docs | Feeds A (`40/40`) and B (`50/50`, `93/93` SHA-256) untouched and passing consumer upgrade checks; issues `#18–21` untouched |
| W5.2 A · Managed invalidation & Audio/Camera startup | Eliminated unconditional 3-slice Swift `.xcframework` builds (`31.8 s` Audio / `12.3 s` Camera) and cross-TFM `net11.0-ios` evaluations in `ManagedOnly` runs (`Directory.Build.{props,targets}` universal `ManagedOnly` Apple/Android adapter skip, Debug SourceLink suppression, `Ravia.Analyzers` `GlobalPropertiesToRemove`). Fixed two Roslyn incremental-generator caching defects in `RaviaRazorGenerator.cs` and `ModelResolverEmitter.cs` | Audio/Camera `ManagedOnly` wall cut `47 s` → `10.52 s` / `10.54 s` (`0` Swift builds, `0` `CoreCompile` on no-op, `0` dev-cache touches) |
| W5.2 B · Stamp v2, bounded developer cache & AOT reuse | Implemented Stamp v2 (`tools/ravia-native-stamp.py`: full Cargo/compiler env coverage, crate `tests/` fixture inputs, ancestor `.cargo/config` walk, `.started` sibling marker for edit-during-build+undo safety). Implemented bounded, content-validated, worktree-local developer cache (`developer_cache.py` + `developer_cache_io.py`, `4 GiB` default cap, APFS CoW clones, atomic two-phase publish with rollback on failed swap, crash recovery, per-crate unchanged-mtime invalidation, `CI` bypass, complete bypass on `affected`/`ci`/`coverage`/`pack`/`aot-check`/`ManagedOnly`/`none`/`Prebuilt`/`Release`). Aligned `aot_check.py` desktop producer to `-p ravia_native --lib --release` | `DataGridTests` focused loop `55.31 s` → `14.13 s` (`-74.5%`, `0` Rust compiles); `ravia_three` `39.65 s` → `6.89 s` (`-82.6%`, `0` Rust compiles); `residual=0` across all runs |
| W5.2 C · Normal-loader identity, staging guard & isolation | Added shared normal-loader `tests/SharedData/NativeLibraryIdentity.cs` (zero custom `DllImportResolver` in rendering suites), fixed W5.1 export probe typo (`ravia_three_renderer_create`), added `W52-GAP-03` future-mtime conflicting-`bin` SHA-256 staging guard in `Ravia.App.Native.targets`, added `_RaviaEnsureRestoredNativeOutputsFresh` in `Ravia.Native.SourceBuild.proj`, hardened `sample_pilot.py` against dev-cache leakage, and updated `M6c2aPackagingAndHotReloadTests.cs` synthetic fixtures | Conflicting future-mtime `bin` dylib replaced under both hit (`10.86 s`, `0` Rust compiles) and bypass (`53.34 s`); `Prebuilt` `0` Cargo (`1.53 s`) |

### Reviews and independent verification

- **Verifier D — Phase 1 blind freeze (`artifacts/dx3/w5/lane-d/w5-freeze.md`):** Froze `f1cec6f0` above `d9dc4ade`, Feeds A/B, W4 CI counts, `176 + 4 + 3` native symbols, 16 legacy native `cfg` files, 55 packages, and 6 dispatch gaps (all resolved before lane dispatch).
- **Verifier D — W5.1 combined verification (`artifacts/dx3/w5/lane-d/w5-1-verify.md`, tree `21c88537`):** **`W5.1 VERDICT: GO`** (`176/176` C ABI + `4` basisu + `3` hidden symbols, `0` legacy `cfg`, `0` new public C# APIs, mutual `cargo tree` isolation, `check-boundaries` PASS `0/80` & `0/238`, isolated `ravia_three`/`ravia_gpu`/`ravia_software` passes, `SoftwareRendererPolicyHostTests` `4/4`, `MF5_NativeFlavorTargets` `1/1`, `verify_three_references` PASS). Froze W5.2 blind matrix (`w5-2-expected.md`) and 5 W5.2 gaps (all closed).
- **Verifier D — W5.2 combined verification (`artifacts/dx3/w5/lane-d/w5-2-verify.md`):** Round 1 (`4726b1d9`) issued `NO-GO` for `BLOCKER-01` (`MACOSX_DEPLOYMENT_TARGET` inner/outer mismatch on default macOS shells) and `MINOR-01` while passing `C1–C3`, `M1–M4`, `L1–L4`, `S1–S5`, `R1–R9`, `P1–P4`. After hoisting `MACOSX_DEPLOYMENT_TARGET ?= 13.0` in `Makefile` + Darwin default in `cleanup.py` + regression tests (`test_cleanup.py` `47/47`), Round 2 (`abd8fd41`, default shell with `MACOSX_DEPLOYMENT_TARGET` unset) passed `E1–E4`, `L2`, and key parity and issued **`W5.2 VERDICT: GO`**.
- **Antigravity Fresh-Context `ravia-code-review` (`artifacts/dx3/w5/w5-code-review.md`, 2 rounds):** Round 1 found 1 high (`cleanup.py` uncaught `OSError` skipping `finish()`), 2 medium (`runner.py` multi-check `quick` scratch cross-contamination; `ravia-native-stamp.py` missing `<crate>/tests/` fixtures), and 2 low (`Ravia.Native.*.targets` invalid software-policy validation; `collect_cargo_config` parent walk). All 5 resolved with regression tests; Round 2 (`b41519a7`) returned **`verdict: clear`**.
- **Cross-Model Review — Opus (`claude-opus-5-6`, `.local/reviews/2027-01-02-dx3-w5-opus/ledger.md`, 3 rounds):**
  - Round 1 (`b41519a7`): `0C / 0H / 4M (M1–M4) / 13L (L1–L13)`. All 17 fixed with regression tests (`M1`/`L2` non-`UnsafeStoreError` exception handling preserving `finish()` and command exit code; `M2` Linux C++ link; `M3` expanded Cargo/compiler env tracking; `M4` `--post-build` edit+undo stamp invalidation; `L1` failed-swap rollback; `L3–L13`).
  - Round 2 (`bcf0b22a`): 15/17 resolved; `1M` (`M2` replaced Linux static `-lstdc++` with `LinkStandardCPlusPlusLibrary=true` + open Linux obligation) + `5L` (`L12`, `N1` clear partial scratch on prepare error, `N2` drop overly broad `HOST_`/`TARGET_` prefixes, `N3` `.started` marker avoiding spurious rebuild on touched unchanged source, `N4` remaining flavor strings). All 6 fixed with regression tests.
  - Round 3 (`19e1df11`): **`verdict: clear`** (`0C / 0H / 0M`; 1 comment-only low `N5` in `ThreeRenderer.cs:35-36` and `WebGPURenderer.cs:530` applied right after releasing reviewer).
- **Verifier D — Keep-Passed-Results Confirmation (`artifacts/dx3/w5/lane-d/w5-keep-list-confirmation.md`):** Independently verified `git diff cfc16a92be09 56436c4e97ed` (only `M6c2aPackagingAndHotReloadTests.cs` + deleted stray `tools/validation/__pycache__/developer_cache_io.cpython-313.pyc`), confirmed why `tools/validation/**` escalation is too broad (`28/28` `Makefile` Python calls pass `-B`; counterfactual planner on the test edit alone affects `0/17` kept checks), verified all `17/17` Run 2 log SHA-256 hashes and identical environment fingerprints plus all `3/3` Run 3 passes and `ci-archive`, and issued **`VERDICT: CONFIRMED`** (`Keep: 20 | Run/Open: 1 (web.e2e) | Superseded: 5`).

<a id="w5-full-run"></a>

### Full combined wave run, kept-results confirmation, and open `web.e2e`

- **Run 1 (`99d7097c`, `--no-keep`, `33m21s` wall, `peak=5.35 GB`, `residual=0`):** `11 / 18` executed checks passed (including `web.e2e` `89.0 s`, `web.parity` `125.8 s`, `android.source-and-pack` `464.8 s`, `docs.build` `139.7 s`, `rust.mobile` `77.3 s`, `build.ios` `91.3 s`, `validation.selftest` `167.9 s`). `7` failed (and 3 feed consumers skipped) from 3 one-line polish typos introduced after Opus Round 3 — all 3 fixed and annotated in `wave-ledger.json`: trailing EOF blank line in `developer_cache_io.py:428` (`text.whitespace`), missing `/// # Errors` on `#[cfg(test)] pub fn attach` in `three_producer.rs:170` (`ci.full`), and ambiguous `CS0419` `<see cref="ThreeRenderer.TryCreate"/>` in `ThreeNative.cs:44` (`package.pack-optional`, `aot.desktop`, `aot.mobile-android`, `aot.mobile-ios`, `build.ios-three`).
- **Run 2 (`cfc16a92`, `1h13m49s` wall, `peak=6.91 GB`, `residual=0`):** **`19 / 21`** active checks (+ `5` superseded) passed on `cfc16a92` (`tree_before == tree_after == cfc16a92`). Two checks failed:
  1. `ci.full` (`1,841.0 s`): Rust coverage (`93.51%` / `97.60%`) and `34/35` managed suites passed (`0` F22/F23); only 2 synthetic in-memory `.nupkg` fixture tests in `tests/Ravia.Tools.Tests/M6c2aPackagingAndHotReloadTests.cs` failed because their stubs pre-dated W5.1 unification (`THIRD-PARTY-NOTICES.md`, `-lc++`, `RAVIA_NATIVE_PACKAGE`, `ravia_three_renderer_create`, `ravia_software::`, 3 hidden Basis symbols). Fixed, verified, and annotated (`20270102T140018Z-10c4f1a9`).
  2. `web.e2e` (`65.6 s`, `20270102T145234Z-903550dc`): Suite B packaged passed (`46` assets, `crossOriginIsolated=true`, `colors=25`), while Suite A failed immediately post-boot at `drainAndAssertIdleRaf(page, 350)` (`tools/web-e2e/run-web-e2e.mjs:157`) with `Idle CPU violation: observed 1 requestAnimationFrame callback(s) during 350ms idle window (htmlNeedsFrame=false, webGpuNeedsFrame=false)`. W5 changed zero Web/`tools/web-e2e` files and Run 1 passed `web.e2e` (`89.0 s`). Per user direction to keep W5 strictly scoped and `AGENTS.md` honesty rules, `web.e2e` was NOT edited or falsely annotated and remains **explicitly OPEN** as a pre-existing Web E2E post-boot settle flake (separate from W5, alongside `F22`/`F23`).
- **Run 3 (`56436c4e`, `keep_results.py run --only text.whitespace --only validation.selftest --only ci.full`, `39m46s` wall, `peak=5.19 GB`, `residual=0`):** After updating `M6c2aPackagingAndHotReloadTests.cs` and removing the stray `tools/validation/__pycache__/developer_cache_io.cpython-313.pyc` left by an earlier `py_compile`, all `3 / 3` checks passed cleanly on `56436c4e`, and Verifier D confirmed keeping the `17` unaffected passing Run 2 checks from `cfc16a92` (`VERDICT: CONFIRMED` — **20/21 passing + 5 superseded, 1 pre-existing `web.e2e` open**).

| Check | Verified tree | Time | Key evidence (`artifacts/dx3/w5/wave-logs/`) |
|---|---|---:|---|
| `ci.full` | `56436c4e` | 2,186.6 s | `make ci` (`run_id=216e7dd7`): boundaries PASS (`0/80` fixtures, `0/238` consumers, `0` legacy debt), fmt/lint 0 warnings, `ravia-model` `57/57`, unified Rust workspace `571` tests (`93.51%`, `68,266 / 73,001`) + M6b `6` (`97.60%`, `489 / 501`), managed **`5,989` executed / `5,984` distinct across `35` suites** (`90.10%`, `334,368 / 371,099`; `35/35` `native_flavors`: `16` unified `default` sharing dylib SHA-256 `29229902...`, `17` `ManagedOnly`, `2` `none`, `0` retired `three`) |
| `package.verify-three` | `cfc16a92` (D-kept) | 616.3 s | Supersedes `package.verify` + `native.modes`; `VERIFY_NUGET_FEED_PASS` (**1 timing-only second attempt** on `StyledConsumerApp` reported below) |
| `android.source-and-pack` | `cfc16a92` (D-kept) | 418.7 s | Core + all 5 adapters + direct pack + unified native propagation |
| `package.pack-optional` | `cfc16a92` (D-kept) | 360.3 s | Supersedes `package.pack`; 55 `.nupkg` (`3` dependency-only `Ravia.Native.Three.*` compat shims), `PACK_NUGET_AUDIT_PASS` |
| `aot.desktop` | `cfc16a92` (D-kept) | 238.2 s | All desktop samples + M14 `RaviaEnableSoftwareRenderer=false` identical `libravia_native.a` (`44dcd261...`) smoke (**1 timing-only second attempt** on `M2b` reported below) |
| `android.adapter-consumers` / `android.consumers` | `cfc16a92` (D-kept) | 236.1 s / 103.0 s | Feed B (`371da5fa`, `93/93` SHA-256) & Feed A (`9c72b478`, `40/40`) NativeAOT `.apk`/`.aab` |
| `aot.mobile-ios` / `aot.mobile-android` | `cfc16a92` (D-kept) | 210.4 s / 168.9 s | Supersedes `build.android` + `build.android-three`; NativeAOT `.app` / `.apk`+`.aab` |
| `docs.build` | `cfc16a92` (D-kept) | 150.8 s | DocFX 0 warnings + Astro Starlight + compile-checked Learn snippets |
| `validation.selftest` | `56436c4e` | 116.3 s | `make baseline-test`: **`768 / 768` OK** (`+44` tests vs W4 `724`) |
| `build.ios` / `build.ios-three` | `cfc16a92` (D-kept) | 92.5 s / 76.6 s | Clean unified iOS default & Three builds |
| `rust.mobile` | `cfc16a92` (D-kept) | 75.4 s | Unified 3 engine + 3 M6b mobile targets (`-55%` vs W4 `168.5 s`) |
| `web.parity` / `ide.*` / `text.shell-syntax` / `text.whitespace` | `cfc16a92` (`whitespace` `56436c4e`) | 0.1 s – 63.8 s | All 6 passed on Attempt 1 |
| `web.e2e` | **OPEN** (Run 1 `99d7097c` PASS `89.0 s`; Run 2 `cfc16a92` FAIL `65.6 s`) | 65.6 s | Suite B PASS; Suite A failed post-boot idle RAF (`1` RAF, `htmlNeedsFrame=false, webGpuNeedsFrame=false`). Pre-existing Web E2E boot-settle race; zero W5 Web edits; kept openly un-overridden |

- **Permitted timing-only second attempts (both attempts reported honestly):**
  1. `aot.desktop` (`cfc16a92`): `Ravia.Samples.M2b` — Attempt 1 missed only `engine first frame 136.19 ms >= 100.00 ms`. Attempt 2 **PASS** (`0 B` GC, `0` idle frames, `ThemeSwap PASS`).
  2. `package.verify-three` (`cfc16a92`): `StyledConsumerApp` — Attempt 1 missed only `GPU swapchain init 54.06 ms >= 50.00 ms` (`0 B` GC, `0` idle frames, `38.22 MiB`, `p95=0.925 ms`). Attempt 2 **PASS** (`GPU swapchain init 12.78 ms`, `first frame 15.66 ms`, `0 B` GC, `0` idle frames, `38.39 MiB`, `p95=0.977 ms`).
- **Combined native payload size impact (`artifacts/nuget` W5 unified vs Feed A `artifacts/nuget-previous`):**
  - `Ravia.Native.osx-arm64` `libravia_native.dylib`: `9.13 MiB` → **`10.62 MiB`** (`+1.49 MiB` uncompressed; `4.13` → `4.88 MiB` compressed).
  - `Ravia.Native.osx-arm64` `libravia_native.a`: `19.14 MiB` → **`21.65 MiB`** (`+2.51 MiB` uncompressed; `6.59` → `7.77 MiB` compressed).
  - `Ravia.Native.ios` `ios-arm64/libravia_native.a`: `19.26 MiB` → **`21.90 MiB`** (`+2.64 MiB` uncompressed; `6.62` → `7.85 MiB` compressed).
  - `Ravia.Native.android-arm64` `libravia_native.so`: `11.31 MiB` → **`13.37 MiB`** (`+2.06 MiB` uncompressed; `4.70` → `5.69 MiB` compressed).
- **Case & coverage reconciliation (`artifacts/dx3/w5/ci-archive/`):** `5,989` executed / `5,984` distinct passed across `35` archived `.trx` files (`+23` executed vs W4 `5,966`, `0` failed, `0` skipped, `0` F22/F23 occurrences). Managed Debug SingleHit coverage is **`90.10%`** (`334,368 / 371,099`). Rust workspace coverage is **`93.51%`** (`68,266 / 73,001`, unified `571` tests); M6b `ravia_pt_engine` is **`97.60%`** (`489 / 501`, `6` tests).
- **Ignored non-output paths:** 26 pre-existing paths verified identical before and after every check; `artifacts/rust-developer/` clean (`0` retained bytes after `make clean-dev-cache`).

### Open obligations and separate work

- **Open pre-existing failure (un-overridden in `wave-ledger.json`):** `web.e2e` Run 2 (`20270102T145234Z-903550dc`, Suite A post-boot 1-RAF settle race; zero W5 Web edits; passed in Run 1 on identical Web code). Keep open until addressed in a dedicated Web E2E fix; note `refs/ravia/verified-integration` remains at W4 `d9dc4ade` unless the user explicitly directs otherwise.
- **Platform & external scopes open by name on macOS arm64:** Linux Source NativeAOT link of the unified engine (`LinkStandardCPlusPlusLibrary=true` in `Ravia.App.Native.targets`), Linux and Windows builds/tests, physical Android/iOS devices (including live Android hardware `MediaPlayer.SeekTo` proof for Video F5), FairPlay/Widevine/PlayReady DRM, live Play Billing and FCM credentials, and known intermittent `F22`/`F23` (did not occur).
- **Separate issues `#18–21`:** Untouched and tracked separately (`artifacts/dx3/w4/issues-18-21-triage.md`).
