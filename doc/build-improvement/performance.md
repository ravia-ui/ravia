# Ravia performance register

**Last reviewed 2 January 2027.** Start here before planning a timing run. The records below are sufficient to prioritize work. [Evidence](dx3-evidence.md) preserves methodology and qualifications. [AGENTS.md](../../AGENTS.md) governs whether a correctness result can be kept.

## Saved timings

These are observed wall times. Do not combine overlapping tasks, compare CI with an entire wave, or infer elapsed time from case counts. No standalone solution build duration is established by these figures.

| Scope | Revision or tested tree | Elapsed | Evidence and limitations |
|---|---|---:|---|
| DX1 integrated `make ci` | `0c089e3e` | 47m12s | [Passing archive run](evidence.md#dx10-main-review), separate from the failed 47m33s attempt |
| DX2 W7 CI | `789a11a5` | ~39m35s | [Run 2 ledger interval](dx3-evidence.md#entry-audit) |
| DX3 W0 CI | `8a29ffac` | 41m04s | [Baseline](dx3-evidence.md#baseline), 15 suites |
| DX3 W1 wave | `ad584d68` | 2h35m | [28 checks](dx3-evidence.md#w1-results), includes a failed attempt |
| DX3 W2 wave | `68efe736` | 1h29m | [23 checks](dx3-evidence.md#w2-results), includes CI. Subsequent targeted checks on `42fbba9c` are separate |
| DX3 W3 wave | `a18eb6e4` | 1h31m | [22 checks](dx3-evidence.md#full-run), includes CI and a failed desktop AOT. Its rerun took 5m45s |
| DX3 W3 CI | `a18eb6e4` | 39m22s | 5,922 cases in 32 suites |
| DX3 W5 wave | `cfc16a92` + `56436c4e` | 1h13m49s + 39m46s | [21 checks](dx3-evidence.md#w5-full-run) (+5 superseded; retired `rust.software-optout` & `native.three-flavour`). Run 2 (`cfc16a92`, 19/21) caught 2 stale synthetic fixture tests in `Ravia.Tools.Tests` and an unrelated pre-existing `web.e2e` boot-settle race (passed in Run 1 `99d7097c`, kept open). Run 3 (`56436c4e`) passed `ci.full` + `validation.selftest` + `text.whitespace`; Verifier D confirmed 17 kept Run 2 checks (`20/21` + 5 superseded, `web.e2e` open) |
| DX3 W5 CI | `56436c4e` | 36m27s | 5,989 executed / 5,984 distinct cases in 35 suites (`2,186.6 s`; unified single Rust workspace `571` tests `93.51%` + M6b `6` `97.60%`; `Ravia.Three.Tests` 8m18s, `Ravia.Tools.Tests` 1m42s, `Ravia.Rendering.Tests` 1m32s) |
| DX3 W4 wave | `092d0d1d` → `6cfa6ea9` | 1h22m + 54m | [22 checks](dx3-evidence.md#w4-full-run) (+5 superseded). Run 1 (`092d0d1d`, 20/22) caught a pre-existing M10 `ShadowGallery` bug and a `rust.software-optout` timing miss; 8-check kept-results rerun on `6cfa6ea9` passed (14 kept, 0 remaining) |
| DX3 W4 CI | `6cfa6ea9` | 35m59s | 5,966 cases in 35 suites (`2,158.6 s`; `Ravia.Three.Tests` 8m14s, `Ravia.Tools.Tests` 1m38s, `Ravia.Rendering.Tests` 1m26s) |
| DX3 W2 CI | `68efe736` | 37m46s | 5,764 cases in 32 suites |
| Parallel Integration inside CI | `b3e65c17` | 35m19s | [5,767 cases](dx3-evidence.md#faster-integration-suite). [W3](dx3-evidence.md#full-run) verified the later copy changes in `28392d39` together with the foundation changes |

### Native build overlap

Use these observations to prioritize [W5](dx3.plan.md#unified-engine). On 1 January 2027 the W3 integration ledger recorded tree `a18eb6e43507c9c8707031e393b3a474372f0eb3` on macOS arm64, .NET 11.0.100 and rustc 1.95.0. See `artifacts/dx3/w3/{wave-ledger.json,wave-logs/}`. The run shared outputs and overlapping jobs. These individual observations include warm outputs. See [W3 results](dx3-evidence.md#full-run) for the accepted desktop AOT rerun.

| Workflow | Observed | What W5 should change |
|---|---:|---|
| `make ci` | 39m22s | Rust default passed 520 cases. Three passed 569 including all 520 crate/test names. Check conditional assertions before retiring duplicated execution. Keep M6b separate |
| `make build-three` | 160s | Retire the separate target directory and default-engine absence check. Retain the required Debug and Release outputs |
| `make check-software-optout` | 94s | Replace the extra source engine and symbol exclusion test with managed permission tests and real app smoke proof |
| `make check-rust-mobile` | 250s | Eight engine checks become three, plus the same three fixture checks |
| `tools/pack-nuget.sh` with all six optional switches including `--include-three` | 468s | The two native sets each target macOS, both iOS slices and Android. Reuse one set. Keep managed packages and all consumer scenarios |
| `make aot-check` | 38.43s Rust step | A workspace rebuild followed packing. The enclosing check failed M0 timing. Match producer inputs before attributing the rebuild or claiming savings |

**Size trade-off.** In the local `0.1.0-alpha.6` NuGet files the uncompressed macOS dynamic library grows from 9.19 to 10.65 MiB and the Android library from 11.40 to 13.26 MiB with Three. The [M14 linked desktop sample](../benchmarks/m14-sw3-report.md) grew by 113 KiB with software. These comparisons cannot predict final mobile app size or runtime cost. Record the combined impact from normal W5 validation.

**Observed W5 unified-engine outcomes (`cfc16a92` / `56436c4e`, 2 January 2027, macOS arm64, .NET 11.0.100, rustc 1.95.0, `artifacts/dx3/w5/`):**
- **Wave gate timings:** `rust.mobile` dropped `250 s` (W3) / `168.5 s` (W4) → **`75.4 s`** (3 unified engine + 3 M6b targets); `package.pack-optional` dropped `468 s` (W3) / `428.9 s` (W4) → **`360.3 s`** (55 `.nupkg`, single unified native payload set + 3 dependency-only `Ravia.Native.Three.*` compat shims); `aot.desktop` dropped `296.4 s` (W4) → **`238.2 s`** (single Release `ravia_native` archive reused across samples + M14 `RaviaEnableSoftwareRenderer=false` smoke); `aot.mobile-android` / `aot.mobile-ios` dropped `295.4 s` / `305.4 s` (W4) → **`168.9 s`** / **`210.4 s`**; `validation.selftest` dropped `170.4 s` (W4, 724 tests) → **`116.3 s`** (`768` tests); `rust.software-optout` (`72.3 s`) and `native.three-flavour` (`164.7 s`) retired.
- **Measured unified payload sizes (`artifacts/nuget` vs Feed A `artifacts/nuget-previous`):** `Ravia.Native.osx-arm64` `libravia_native.dylib` `9.13 → 10.62 MiB` (`+1.49 MiB`, `4.88 MiB` compressed), `libravia_native.a` `19.14 → 21.65 MiB` (`+2.51 MiB`), `Ravia.Native.ios` `ios-arm64/libravia_native.a` `19.26 → 21.90 MiB` (`+2.64 MiB`), `Ravia.Native.android-arm64` `libravia_native.so` `11.31 → 13.37 MiB` (`+2.06 MiB`, `5.69 MiB` compressed).

The preliminary 4–8 minute wave saving is an estimate only. Do not add concurrent durations, equate a retired check with saved wall time or repeat the W3 baseline. Compare like workloads and actual producer counts at the next required integration.

### DX3 W3 lane checks

Single observations of 1 January 2027 during required checks, on the baseline host with other lanes running. Indicative only.

| Check | Elapsed | Cases and load |
|---|---:|---|
| `make test-lane` Runtime, combined files | 24 s | 221 cases |
| `make test-lane` Engine / Rendering, lane A | 51 s, 64 s after review fixes / 176 s | 131 / 694 cases. The layout checks needed the Rendering suite before |
| `make test-lane` Engine, combined files | 59 s and 62 s | 131 cases, then 137 with the 6 cases added in review |
| `make test-lane` Portable, lane B | 13 s | 136 cases |
| `make quick` for a private styling edit | no time claim | 19 cases instead of 2 |
| `make check-boundaries` | 20 s | combined files |
| `make baseline-test` | 405 s, 163 s and 141 s in lanes | 724 tests combined, 723 in lanes. The 405 s ran beside `fmt-check` at load 107 |
| `make fmt-check` | 384 s, 229 s in lane A | ran beside `baseline-test` at load 110 |

**Do not start `baseline-test` and `fmt-check` together.** Each uses most cores, so both became slower than alone.

DX3 baseline host was an Apple M1 Max, 10 cores, 64 GB, .NET SDK 11.0.100 and Rust 1.95.0. See the [W0 environment](dx3-evidence.md#baseline) and [W1 inputs](dx3-evidence.md#host-and-inputs). Different revisions and environments limit precise speedup claims.

### Development feedback

[W0 serial observations](dx3-evidence.md#focused-and-affected-runs-on-the-base) at `8a29ffac`, seconds. One cold and one warm observation under concurrent host load. The final column is a [W2 planner projection](dx3-evidence.md#w2-results), with no new elapsed-time claim.

| Edit | Quick cold / warm | Affected cold / warm | W0 → W2 affected managed cases |
|---|---:|---:|---|
| Geometry overlay | 8.82 / 6.00 | 286.37 / 197.43 | 2 → 2 plus Rust checks |
| M16 startup local | 316.74 / 236.06 | 314.37 / 239.87 | 1,925 → 36 |
| DataGrid radius | 45.46 / 26.81 | 1,919.67 / 1,813.32 | 5,407 → 2,680 |

The later planner simulation against the 5,767-case archive estimated 2,683 cases across 15 suites for DataGrid. That includes all 79 Integration cases. The new Integration runner affects coverage, while ordinary affected selection still needs W4 work. [DX2 scheduler trials](dx2-evidence.md) established overlap for four isolated suites. Preserve the serial sample publish decision unless contrary evidence is demonstrated.

[W4](dx3-evidence.md#w4-results) planner simulations against the 5,922-case W3 archive cut DataGrid radius affected cases from **2,660** (15 suites, 79 Integration) to **153** (9 suites, 3 Integration, −94.2%), TreeView private rendering from **2,660** to **62** (−97.7%), NavLink private edits from **2,660** to **120** (−95.5%), and RichText codec/editor edits from **1,199** to **99** (−91.7%), while preserving wide routing for `ControlMetrics.cs` (2,645 cases). No new cold/warm elapsed timing sweep was run.

### W4 focused build costs

These are individual `make test-lane` observations from parallel W4 worktrees on 1 January 2027, based on `0d0e01a2` with lane edits. Sources are `artifacts/dx3/w4/lane-{a,b}/summary.md` and their `logs/` directories. The local Mac ran concurrent work. Exact load, cache state and per-command SDK details were not recorded. These observations guide W5.2 priorities and cannot establish speedup.

| Project and scope | Lane log | Elapsed | Test execution | Rust compilation |
|---|---|---:|---:|---:|
| `Ravia.Controls.Rendering.Tests`, 68 cases | A · `test-controls-rendering.log` | about 80 s | 11 s | 64 s |
| `Ravia.Tests`, 7 Audio/Camera cases | B · `test-ravia-audio-camera.log` | 81 s | 956 ms | 47.76 s |
| `Ravia.Audio.Tests`, 35 cases | B · `test-audio.log` | 47 s | 154 ms | None |
| `Ravia.Camera.Tests`, 16 cases | B · `test-camera.log` | 47 s | 232 ms | None |

### W5.2 focused feedback & developer cache observations

Verified independently by Verifier D on 2 January 2027 (`artifacts/dx3/w5/lane-d/w5-2-verify.md`, trees `4726b1d9` / `abd8fd41`, default macOS arm64 shell with `MACOSX_DEPLOYMENT_TARGET` unset, `RAVIA_DEV_CACHE=1` opted-in, separate processes, `residual=0`). All affected and full integration gates (`make affected`, `make ci`, `make coverage`, `make pack`, `make verify-nuget*`, `make aot-check*`, `ManagedOnly`, `none`, `Prebuilt`, `Release`, nested commands) unconditionally bypass `artifacts/rust-developer/` (`0` reads/writes).

| Focused workflow | Cold / miss | Warm / hit | Compiles & verification notes |
|---|---:|---:|---|
| `make test-lane` `Ravia.Controls.Rendering.Tests` (`DataGridTests`, 6 cases) after private `DataGrid.Render.cs` edit | 55.31 s (`published`, `252.6 MB` retained) | **14.13 s** (`-74.5%`) | **`0` Rust compiles**, `Ravia.dll`/`Ravia.Gpu.dll` SHA-256 unchanged, `6/6` freshly executed; `[native-identity]` SHA-256 matched cached engine (`12.06 s`); live injected failure exited `2` (`9.97 s`, `0` Rust compiles) |
| `make test-native-layer CRATE=ravia_three FILTER=tests_scene::sort_matches_r186` | 39.65 s (`published`, `251.2 MB` retained) | **6.89 s** (`-82.6%`) | **`0` Rust compiles**, `1/1` freshly executed; unchanged-mtime failing edit triggered `partial_hit` (`21.33 s`) and exited `2`; private `ravia_three` edit left `ravia_gpu` (`8.72 s`) and `ravia_software` (`6.62 s`) at `0` compiles |
| `make test-lane` `Ravia.Audio.Tests` (`36` cases, `ManagedOnly`) | 10.52 s (vs W4 ~47 s) | 1.90 s–2.64 s no-op (`0` `CoreCompile`) | Eliminated `31.8 s` unconditional Swift `.xcframework` build & 3× multi-TFM eval; `0` Rust, `0` dev-cache touches (`124 ms` test execution) |
| `make test-lane` `Ravia.Camera.Tests` (`17` cases, `ManagedOnly`) | 10.54 s (vs W4 ~47 s) | 3.72 s no-op (`0` `CoreCompile`) | Eliminated `12.3 s` unconditional Swift `.xcframework` build & 3× multi-TFM eval; `0` Rust, `0` dev-cache touches (`129 ms` test execution) |

Use required [W5.2 checks](dx3.plan.md#developer-cache) to distinguish time spent on restore, managed compilation, generators, native compilation, staging and test startup. Collect elapsed times, hits and misses by reason, actual compiler invocations, selected and executed case identities, loaded hashes, retained bytes and cleanup. Compare like commands across separate processes. A fast cache lookup alone cannot establish faster feedback. Follow the reuse rules below for any missing comparison.

## Time budgets

| Scope | Working target |
|---|---:|
| Explain a change / focused native leaf | <2 s / <5 s |
| Focused managed edit | <30 s |
| Ordinary affected task / sample-only task | <2 min each |
| Larger affected task | <5 min |
| Lane completion checks / independent evidence review | <10 min each |
| Standard CI / complete applicable verification | <20 min / <60 min |

These are investigation thresholds. Missing a budget never excuses a skipped check. Record the bottleneck and decide whether the change helped.

## Reuse and updates

1. Use the existing row for prioritization. A new session, checkout, review, wave or missing local copy of an ignored log is never by itself a reason to benchmark again. Use the tracked summaries even in a fresh worktree.
2. Collect timing from the next required check that exercises a changed workflow. Update only its row or append a new result. Record workflow and edit, command, SHA/tree, date, machine and toolchain differences, cache/load, elapsed time, case/build counts, verdict and evidence path. Preserve previous results, including failures.
3. Before any extra performance run record the decision it will change, why existing data is insufficient and the smallest comparison needed. Use matched inputs for a quantified speedup. If conditions differ, label the result indicative. No default trial count or cold/warm sweep. For concurrency follow the [promotion rules](dx3-evidence.md#measurement-protocol).
4. Store raw logs locally under `artifacts/dx3/`. Known paths include `w0/routes/runs.jsonl`, `w0/baseline/ci-timings.jsonl`, `w1/wave-ledger.json`, `w2/wave-ledger.json` and `w3-int/ci.log`. Summarize evidence in Git before cleanup. If a correctness decision requires missing original proof, leave the obligation open until the required check supplies it. Historical speed data never certifies another tree.
