# DX1.0 validation baseline

[Milestone](../build-improvement/milestones/dx1.md) · [Measurement protocol](../build-improvement/evidence.md) · [Per-run cleanup](../build-improvement/rust-cleanup.md)

**Initial measurements, 2026-12-27.** The [full CI retry](#full-ci-with-the-host-repair) failed after **47 min 33 s**. Managed tests with coverage accounted for **31 min 47 s**. A [focused language server edit](#language-server-series) took **22.17 s** at the median. These runs cover different work. Selection correctness, time savings and an integrated revision are still unverified.

**Latest worktree verification.** [Direct CI](#direct-ci-recheck) passed in **46 min 9 s**. The separate [desktop AOT gate](#desktop-nativeaot-after-the-host-change) failed on Metal timings and remains unchanged by request. See the [main review](../build-improvement/evidence.md#dx10-main-review) for the separate integrated results.

## Reproduction

Run from the root of a dedicated worktree on a quiet machine. The baseline driver uses Python 3.11+ on macOS, Git, Make, the repository toolchains and a disposable copy under /tmp. Do not start simultaneous product builds.

```sh
make baseline-test
make baseline BASELINE_GATE=language
make baseline BASELINE_GATE=ci
```

The first command exercises the observer with small offline fixtures. The language series runs the existing language server test project five times. CI runs the existing full Make target once. Each invocation writes a new JSON report to `artifacts/dx1/` and streams normal tool output. Save that output separately if you need the compiler diagnostics and coverage tables. The command also accepts `BASELINE_GATE=aot-check`, `BASELINE_GATE=aot-check-mobile` or `BASELINE_GATE=docs` for a separate, explicitly requested measurement. They are outside standard CI.

The driver takes tracked files plus non-ignored local additions from the current worktree. It omits deleted files and refuses symlink inputs. It does not import previously compiled projects. Provision the optional model tools in the worktree first with the [existing instructions](../../tools/ravia-model/README.md) to include the model suite. If it skips, the baseline driver marks the measurement incomplete even if plain Make succeeds. The driver copies those ignored dependencies separately for CI and reports whether they were present. SDKs, package downloads and machine-level caches are outside the scratch tree.

## Measurement boundaries

- **Stage time** measures a command inside the existing recipe. It includes child processes. A stage that implicitly restores projects includes that restore. Adding a separate restore before the build would change what is being measured.
- **Command time** starts before launching Make. It includes the timing wrappers and TRX logger. The driver sets `MSBUILDDISABLENODEREUSE=1` to limit persistent workers. Compare like-for-like runs with these settings. The current driver reports worker shutdown time separately. Use the command time for comparisons. Do not add overlapping test, child build or suite times to it.
- **Total time** includes setup, instrumentation, baseline restoration between edits, evidence collection and disposal. Report scratch cleanup separately. The source copy is benchmark overhead, outside normal development commands.
- **Test detail** comes from per-project TRX results. The five slowest cases in each suite are candidates for investigation. Concurrent tests and fixture setup can make their durations differ from suite wall time.
- **Nested work** is sampled from the benchmark process group on macOS. Each count is a lower bound. Samples can miss short-lived processes. An active sample indicates one or more matching workers at the same instant.
- **Disk use** is the highest sampled allocated size reported by `du -sk`, including the source copy. Rust target measurements cover the native workspace and M6b fixture. Additional targets inside the private temporary directory count toward total scratch. Fixtures created directly in system temporary storage are outside the sample. An exact whole-machine Rust peak is unavailable. Bytes present before cleanup refer to the full private directory. Deleting that directory does not guarantee an equal change in APFS free space.

## Scenarios agreed for this baseline

| Scenario | Inputs | Expected outcome |
|---|---|---|
| Full CI | One cold project snapshot. Normal local SDK and package caches. | All current CI stages, managed and Rust coverage, and the provisioned model suite. No standalone release gate. Tests may publish their own consumers. |
| Language server cold | Fresh snapshot with no local project outputs. | Build the project graph, execute the entire language server suite, create no Rust targets. |
| Language server unchanged | Same snapshot and outputs. | Same suite and no source edits. |
| Language server edit ×3 | Append the same comment to `src/Ravia.LanguageServer/Program.cs` in the copy. Restore and rebuild the original before trials two and three. | Recompile one changed source without changing behavior. Record all three times and their median. |

The five points form one managed-only experiment. They share managed outputs, never Rust artifacts. Full CI is a separate cold reference. A repeated full CI matrix would measure a different workload from the normal feedback path. The [30 comparisons](../build-improvement/evidence.md) start after the selector exists.

## Environment

2026-12-27, branch `dx/1-0-baseline` based on `8d5cb0f3` plus local instrumentation. Apple M1 Max, 10 CPU cores, 64 GiB RAM, macOS 27.2.1 arm64, .NET SDK 11.0.100 with maui-mobile and wasm-tools, rustc 1.95.0 and cargo-llvm-cov 0.9.0. No active build tools were observed at preflight. Existing product worktrees remained separate. No phone or browser was driven.

### Rust outputs observed and counted

| Location in the private copy | Producer and lifetime |
|---|---|
| `native/target/{debug,aarch64-apple-ios-sim}` | Desktop and simulator builds, including dependencies and incremental objects. |
| `native/target/{no-software,three}` | Isolated Clippy configurations. Three also built simulator outputs. |
| `native/target/llvm-cov-target` and `native/target/three/llvm-cov-target` | Instrumented builds, raw profiles and coverage data. |
| `samples/Ravia.Samples.M6b/rust/target` | Sample artifacts and separate LLVM coverage. [Make](../../Makefile) removes the nested coverage directory after the check. |
| Project `bin`, `obj`, native staging, test fixtures and private temporary directory | Additional generated files and copies of native libraries. Counted in total scratch only. |

Redirecting Cargo alone would miss [wrapper overrides](../../tools/ravia-cargo-build.sh#L195), [MSBuild project paths](../../src/Ravia.App/msbuild/Ravia.Native.SourceBuild.proj#L17) and test fixtures. The baseline uses a disposable source copy for that reason. The normal `make clean-temp` leaves desktop and Three caches warm. Per-run disposal for ordinary development commands belongs to DX1.1.

## First cold CI attempt

Run `85mvf6vs` used input SHA-256 `49e444103af39f38ed5a33f7b875476c11a4384fc792d44e8020af1e761b773c`. The original host configuration stopped at the no-software Clippy check. The Make invocation took **311.22 s** and returned 2. Cleanup removed the entire private copy in 2.11 s. Peak sampled scratch was 2,727,321,600 bytes, including 2,607,988,736 bytes in the two repository Cargo target trees. The driver removed 2,727,321,600 bytes of scratch, leaving zero. Overall driver time was unavailable in this early report. No tests ran.

| Stage | Seconds | Result |
|---|---:|---|
| Rust format, workspace and M6b | 0.72 + 0.08 | Passed |
| M6b sample and test bindings | 17.68 + 3.58 | Passed after the existing wrapper handled Xcode misalignment |
| Compiler preparation | 9.25 | Passed |
| Solution format | 245.85 | Exit 0 with a workspace loading warning |
| Rust workspace Clippy | 22.56 | Passed |
| No-software Clippy | 11.15 | Exit 101 |

While `dotnet format` was active its process tree contained `cargo build` for `ravia_native --target aarch64-apple-ios-sim --features three`. The [iOS target](../../src/Ravia.Host.iOS/Ravia.Host.iOS.csproj#L52) hooks target-path and native-reference queries. A future focused formatting check should verify that those queries avoid unrelated native builds.

### Host-specific Rust issue

A standalone cold Clippy reproduction raised E0463 for `rustversion` and duplicate definition errors in `strum_macros`. The `LC_SYMTAB.stroff` of the generated rustversion library was 447764 (4 modulo 8). Running the [existing repair](../../tools/ravia-cargo-build.sh#L143) against the owned target tree and retrying twice allowed Clippy to finish. A second cold check passed in 35.83 s with the same repair applied immediately after compiling host proc macros. The original Clippy flags and warning level were retained.

The original Make recipes had no proc-macro repair for direct Clippy invocations. See the [follow-up](#worktree-fixes) for the scoped Make change.

### Reproducing the diagnostic retry on this host

These instructions describe the original diagnostic on the pre-fix worktree. For that measurement only, a local Rust compiler wrapper first ran the unchanged compiler command. After successful host proc-macro compilation, it applied the repository's existing Mach-O repair to the newly emitted library inside the private scratch directory. The first cold failure above is the stock result. This retry measures a working configuration on the same host. It does not show that the underlying cold-build issue was fixed.

The following is the temporary wrapper used for the retry. Save it as an executable in the local, ignored `artifacts/dx1/host-rustc` path if reproducing that experiment. Do not set it globally.

```bash
#!/bin/bash
set -eu
"$@"
dir='' crate='' suffix='' kind=''
while [[ $# -ge 2 ]]; do
  case "$1" in
    --out-dir) dir="$2";;
    --crate-name) crate="$2";;
    --crate-type) kind="$2";;
    -C) if [[ "$2" == extra-filename=* ]]; then suffix="${2#extra-filename=}"; fi;;
  esac
  shift
done
if [[ "$kind" == proc-macro && -n "$crate" && -n "$suffix" ]]; then
  file="$dir/lib$crate$suffix.dylib"
  case "$file" in
    /private/tmp/ravia-dx1-*/*|/tmp/ravia-dx1-*/*)
      if [[ -f "$file" ]]; then
        "$DX1_FIX" --fix-macos-dylib "$file"
      fi
      ;;
  esac
fi
```

```sh
DX1_FIX="$PWD/tools/ravia-cargo-build.sh" RUSTC_WRAPPER="$PWD/artifacts/dx1/host-rustc" make baseline BASELINE_GATE=ci
```

## Full CI with the host repair

**47 min 33 s for the command, 48 min 21 s end to end. Failed.** Run `td9yau9u` started at 09:17 UTC. Another workload was visible during formatting. Use this as a diagnostic cold run only. The command included the observer's original worker teardown. Later tooling separates teardown, detects a missing model stage and reports cleanup failures more strictly. The measured gate recipes stayed the same.

| Timed work in order | Seconds | Detail |
|---|---:|---|
| Rust format | 0.82 | Workspace 0.73, M6b 0.09 |
| Binding generation | 16.01 | Sample 12.47, test project 3.54 |
| Compiler preparation | 13.57 | Managed compiler build |
| Solution format | 289.82 | Workspace loading warning, exit 0 |
| Clippy | 87.00 | Workspace 28.03, no-software 27.48, Three 28.46, M6b 3.03 |
| Managed lint | 397.74 | Non-incremental solution build including packaging |
| Model tool | 10.35 | 54 passed |
| Rust coverage | 64.64 | Workspace, 419 passed, 92.34% lines |
| Three coverage | 54.45 | 300 passed, 91.21% lines |
| M6b coverage | 10.40 | 6 passed, 97.60% lines |
| Managed test and coverage | 1,907.27 | 5,139 passed, 1 failed, 0 skipped. Test command exited 1. |
| Managed merge | — | Make stopped before merge and exited 2. |
| **Command** | **2,853.32** | Includes wrapper and Make overhead |
| **Driver total** | **2,901.11** | Includes 6.84 s deleting the scratch directory |

The managed stage consumed **66.8%** of elapsed command time. Formatting and lint together consumed another **28.2%**. The build summary reported two iOS SDK warnings for deprecated Xamarin settings. Gradle also reported deprecations. After test failure a separate diagnostic used the same [merge expression](../../Makefile) against all seven fresh Cobertura reports before disposal. The result was **90.14%** (320,618 / 355,708 lines). The gate remains failed.

### Managed suites

TRX elapsed time spans test-run start to finish, including setup and teardown. Projects overlap. Slowest case names omit namespaces and any parameters.

| Project | Passed / executed | TRX seconds | Slowest case | Seconds |
|---|---:|---:|---|---:|
| Ravia.Tests | 1973 / 1974 | 1529.76 | `RgbaColor_RoundTripAll_RgbHsvAndHex` | 325.76 |
| Ravia.Three.Tests | 2267 / 2267 | 623.55 | `FullLoadOrbitAllocatesNothingAndThenIdles` | 262.80 |
| Ravia.Host.MacOS.Tests | 21 / 21 | 291.21 | `MF1_Through_MF8_HermeticExternalFixturesManifestAuditAndNativeAotConsumer` | 202.56 |
| Ravia.Compiler.Tests | 530 / 530 | 172.39 | `ModelsReplacedOrAddedAfterTheFirstCheckAreAnError` | 22.49 |
| Ravia.LanguageServer.Tests | 86 / 86 | 43.25 | `CompletionHandler_SuggestsAttributeAndOtherDirectives` | 18.03 |
| Ravia.Portable.Tests | 46 / 46 | 18.22 | `A9c_MF1_IndexedImmutableProviderMatchesOracleBitForBitAcrossAllEdgeCasesAndAllocatesZeroBytes` | 1.82 |
| Ravia.Web.Tests | 216 / 216 | 20.93 | `A9c_MF6_WebGpu1000ControlRepeatedSwitchesZeroGcAndZeroIdleCpu` | 0.68 |

The [color round-trip](../../tests/Ravia.Tests/LaneCW3bSplitColorTests.Color.cs#L10) exhaustively checks 16,777,216 colors. The [Three orbit test](../../tests/Ravia.Three.Tests/Interaction/OverlayZeroGcTests.cs#L13) runs 1,024 warm-up cycles and 5,000 measured cycles. Keep these assertions in their relevant modules and full integration. Measure them without coverage before attributing cost to instrumentation.

In `Ravia.Tests`, the [clean-feed consumer](../../tests/Ravia.Integration.Tests/LaneEM9c3CleanConsumerAndRegistrationTests.cs#L22) took 276.75 s. The [starter template](../../tests/Ravia.Integration.Tests/LaneEW4aCngConfigPluginsTests.cs#L563) took 229.15 s and failed at the final Metal smoke assertion after its built-in retry. GPU swapchain initialization measured 473.22 ms (limit 50 ms) and first frame 481.90 ms (limit 100 ms). GC allocation over 120 frames was zero. This failure blocked the initial worktree handoff.

After all benchmarks stopped, the same published executable (SHA-256 `627c2cccfd6d2a6c80ce81e1aa594a686df63612bb73593f6749a65ca0229baa`) ran in a separate disposable directory with `RAVIA_NO_ERROR_DIALOG=1`. Shader warm-up passed in 0.97 s. The first smoke attempt passed in 2.56 s, measuring 12.06 ms, 20.15 ms and 0 B respectively. The directory was removed. The difference warrants a controlled investigation. A different path, load or cache state may matter. This check covered the binary only.

### Nested builds

In 3,202 samples across CI, the observer saw two iOS simulator Cargo builds during solution format and four host Cargo builds during managed lint. The lint log also records five Apple XCFrameworks and three Android AARs. Test hosts launched at least **267 dotnet commands**.

| Child of a test host | Distinct processes observed | Active samples |
|---|---:|---:|
| `cargo build aarch64-apple-ios` | 1 | 12 |
| `cargo build aarch64-apple-ios-sim` | 1 | 11 |
| `cargo build aarch64-linux-android` | 1 | 13 |
| `cargo build host` | 3 | 103 |
| `clang` | 13 | 18 |
| `dotnet build` | 55 | 502 |
| `dotnet msbuild` | 137 | 226 |
| `dotnet pack` | 49 | 473 |
| `dotnet publish` | 4 | 224 |
| `dotnet restore` | 18 | 45 |
| `dotnet run` | 2 | 46 |
| `dotnet test` | 2 | 17 |

The [macOS fixture](../../tests/Ravia.Integration.Tests/LaneDM9c2ExternalFixtureTests.cs#L164) creates an external package feed and publishes a NativeAOT consumer. The starter test also invokes a nested test, phone builds, desktop publish and smoke. These are candidates for a dedicated integration suite. Measure actual changes to the longest path before predicting savings.

The retry sampled **12,895,531,008 bytes** of peak scratch and **8,147,304,448 bytes** in the two repository Cargo target trees. The driver deleted **12,238,118,912 bytes** present at teardown. Residual private scratch was **0 bytes**. A separate observer tracked eight additional temporary paths seen in this process group during part of the managed run. None remained. That sample cannot establish complete external cleanup on interruption.

## Language server series

Run `0bwxgivg` started at 10:05 UTC after CI cleanup. The measured command was `make test-lane PROJECT=tests/Ravia.LanguageServer.Tests/Ravia.LanguageServer.Tests.csproj FILTER=`. Each invocation passed all 86 tests. Each produced a fresh TRX. No repository Rust targets appeared.

| Scenario | Command seconds | Slowest case seconds | Sampled peak bytes |
|---|---:|---:|---:|
| Cold | 36.94 | 15.24 | 170,479,616 |
| Unchanged | 18.74 | 14.47 | 170,459,136 |
| Controlled edit 1 | 22.17 | 15.38 | 172,875,776 |
| Controlled edit 2 | 20.85 | 15.36 | 170,459,136 |
| Controlled edit 3 | 31.06 | 15.16 | 172,875,776 |

The warm edit median was **22.17 s**. The slowest case every time was `CompletionHandler_SuggestsAttributeAndOtherDirectives`. Profile its setup before changing test coverage. The complete series took 174.91 s including snapshot setup, two intervening builds, worker shutdown and 0.48 s deleting 170,459,136 bytes. Zero residual bytes.

## Initial measurement scope and next decisions

The first three snapshots started from `8d5cb0f3d9fe28309a2f596e71b9733b5609d473` plus uncommitted changes. The observer and notes evolved between attempts. These first three runs preceded the host changes below. The input hashes cover the snapshot file paths and contents before controlled edits. Ignored model dependencies and the diagnostic wrapper are outside those hashes.

| Local report under `artifacts/dx1/` | Input SHA-256 |
|---|---|
| `ci.json` | `49e444103af39f38ed5a33f7b875476c11a4384fc792d44e8020af1e761b773c` |
| `retry.json` | `644b37bc60f28161becf0d4c2643d9cd9b02d9198b34809630ddb0b245c1b577` |
| `language-78292.json` | `dd3f085ab3c47172247314659e76a9e9d57636add9c0f720c5bcab731b837985` |

- **Tooling** — 16 offline tests passed. Compared `make -n` expansions against the base with timing disabled for CI, both lane filter modes, desktop AOT, mobile AOT and docs. All matched after whitespace normalization.
- **Initial scope** — standalone desktop and mobile AOT, docs, package, IDE and browser gates were outside the initial tooling measurements. The subsequent host fix required a separate desktop AOT run. Restore, analyzers and compilation share commands. Exact exclusive child durations are unavailable.
- **Budgets** — keep the [proposed targets](../build-improvement/roadmap.md#5-proposed-feedback-budgets) pending approval. Two of three edited runs were under 30 s. The isolated suite does not establish a general affected-task budget. A failed, contended cold CI run cannot establish the warm 20-minute target. No selector comparisons claimed.
- **Priorities** — follow up on the two host failures and unexpected native work during format and lint. Then verify ownership for exhaustive tests and packaging fixtures. Measure the longest path again after routing. Keep all existing gates active until the planned rollout.

## Worktree fixes

### F8 · Cold Clippy on macOS

[Make](../../Makefile) supplies a [compiler wrapper](../../tools/ravia-macos-rustc.sh) for `lint` and `coverage`, including those stages of `ci`. The wrapper waits for successful proc-macro compilation, then passes just the emitted dylib to the existing alignment check before Cargo can load it. It runs other compiler commands directly and propagates failures. Other platforms, raw Cargo and the public runtime are unchanged.

The hook defers to explicit wrapper environment settings, including an empty `RUSTC_WRAPPER`. It also defers on Cargo configuration files mentioning wrappers or includes, and on command-line `CARGO_HOME` or `HOME` overrides. Older macOS Make can see different values during parsing and recipe execution. Configurations that opt out still need a working host linker or their own wrapper.

A fresh no-software Clippy probe with the hook passed in 31.58 s. All 19 offline tooling checks passed, including compiler status propagation, non-proc-macro calls, wrapper preferences and paths containing spaces. The [checks](../../tools/validation/tests/test_macos_rustc.py) use disposable files.

### F11 · Starter app Metal smoke

The [starter fixture](../../tests/Ravia.Integration.Tests/LaneEW4aCngConfigPluginsTests.cs#L563) formerly deleted a shared publish directory under the system temporary path. A second worktree could be using that directory. Each test now publishes under its own unique cleanup root. This removes a race. The original timing spike could not be tied conclusively to that race.

A fresh NativeAOT starter binary passed six runs across three locations, including the original layout. Swapchain initialization ranged from 12.90 to 22.93 ms and first frame from 20.43 to 35.37 ms. The [test harness](../../tests/Ravia.Tests/LaneEW4aCngConfigPluginsTests.Smoke.cs) retains one retry. It only retries a macOS Metal swapchain threshold failure, optionally accompanied by a first-frame threshold failure. It copies the published app to a fresh directory, repeats shader warm-up and runs the same smoke check. A successful retry must report `MetalWindow`. The fixture logs both measurements. A CPU or headless retry, warm-up failure, mixed failure or repeated failure cannot pass. The 50 ms and 100 ms limits and zero-allocation checks are unchanged.

### First verification of F8 and F11

Run `wr5duxu2` (`ci-88682.json`, SHA-256 `99d31e41f2f6fa9b2afdc3eb9896b5d70d516b52579c455caf76c1d05dbc6a48`) exercised the Make hook without manual overrides. All four Clippy invocations passed. The ten starter harness cases passed, as did the real starter with `Mode=MetalWindow` on its first attempt. Swapchain initialization took 21.05 ms, first frame 31.36 ms, and 120 frames allocated 0 B.

This run preceded the appearance fix. CI exited 2 after 3,410.96 s with two failures. The portable appearance burst hit the 32-pass guard. The [previously reported post-resize GPU assertion](m10-lane-f-verification.md) measured 12,360 B over 15 frames. The seven reports merged separately to 90.13% line coverage. Scratch peaked at 12,164,476,928 bytes, all removed in 8.88 s. A repeat with the appearance fix is tracked separately.

### F13 · Appearance updates during a flush

The [coordinator](../../src/Ravia.Host/HostAppearanceCoordinator.Flush.cs) and [per-window flush](../../src/Ravia.Host/WindowAppearanceHandle.cs) counted fresh cross-thread changes as reentrant callbacks. The original MF4 test passed 250 repetitions against an unmodified archive of `8d5cb0f3`. Four [deterministic cases](../../tests/Ravia.Portable.Tests/LaneDM16LiveAppearancePortableTests.cs#L351) instead force a worker mutation during each callback. All four reproduced the convergence exception on the original code. They cover one window, two windows, an inline dispatcher and a worker superseding a UI update.

The fix tracks the origin of pending design-system and color changes independently. The 32-pass guard still rejects nonconvergent UI callbacks. Worker-only updates rearm the pending notification under lock. A dispatcher that runs a UI post immediately gets a deferred post from a worker, with publishing on the UI thread. Desktop and embedded macOS action queues drain one batch at a time to allow frame and event processing.

All 52 portable tests passed with the fix, including the zero-allocation checks, nested dispatch and exception handling. The original MF4 test also passed 250 consecutive calls in a temporary coverage harness. The harness and all copies were deleted. No resize-test assertions, GC thresholds or warm-up counts were changed.

### Verification after the appearance fix

Run `m7cn8clc` (`ci-18237.json`, SHA-256 `e8b0e40f95263d8c8577d93cf8d8af8005839d811964377fac41652f66fe7ed5`) ran the full `make ci` in 3,007.25 s. It exited 2. Formatting, lint, all 54 model checks and 725 Rust test executions passed. No-software Clippy took 24.59 s. Rust line coverage was 92.34% for the workspace, 91.21% for Three and 97.60% for M6b. The iOS SDK still warned about the local Xamarin settings file. Gradle deprecations and a format workspace warning also remain.

Of 5,157 managed tests, 5,156 passed. All 52 portable tests, the macOS next-pump regression, the unchanged post-resize GPU assertion and all 1,984 tests in `Ravia.Tests` passed. The starter used Metal on the first attempt at 19.66 ms for initialization, 29.45 ms for first frame and 0 B across 120 frames. The external macOS consumer's NativeAOT publish exceeded its 240 s timeout during concurrent builds. The standard merge did not run. Applying the same merge to the seven fresh reports before cleanup yielded 90.14% (320,708 / 355,792). The private tree peaked at 13,203,279,872 bytes, including a Cargo peak of 8,147,062,784 bytes. Cleanup removed the tree in 7.12 s.

A fresh isolated rerun of `Ravia.Host.MacOS.Tests` with XPlat coverage passed all 22 tests. The entire external fixture completed in 87.61 s with the original publish timeout. The direct run below repeated the test alongside the other suites.

### Desktop NativeAOT after the host change

The desktop gate covers 15 sample publishes and two additional software renderer checks. These runs used `RUSTC_WRAPPER="$PWD/tools/ravia-macos-rustc.sh" make baseline BASELINE_GATE=aot-check`. The Make hook for lint and coverage does not apply to a standalone publish.

Run `aot-check-45360.json` stopped after 183.71 s. M0 through M2b passed. M2c reported 368.58 ms for swapchain initialization and 390.45 ms for first frame with 0 B allocated. This is a separate executable from the starter fixture. The gate retains its standard warm-up, one smoke attempt and the original limits.

Run `aot-check-48650.json` stopped after 103.68 s. M0 passed. M1 measured 5.002 ms mean, 8.430 ms p95 against the 8.33 ms frame budget and 0 B allocated. Both instrumented runs removed their scratch trees.

A direct `make aot-check` with the same compiler wrapper and no timing instrumentation exited 2 after 116.35 s at M2a. Separate invocations limited to the remaining samples continued from each failure. Across these commands all 15 publishes succeeded, 12 default smoke checks passed and both additional software checks passed. The native linker warned about duplicate libraries and debug map entries. These invocations do not constitute a successful gate.

| Metal sample | Swapchain / first frame (ms) | Isolated copy after another warm-up (ms) |
|---|---:|---:|
| M2a | 391.52 / 408.86 | 15.27 / 25.63 |
| M2c | 120.73 / 142.20 | 12.60 / 32.72 |
| M3b | 115.73 / 146.20 | No retained binary |

The copies used the exact published binaries, in separate paths after the builds ended. Both reported Metal, passed all checks and allocated 0 B over 120 frames. Timing, location and cache state varied together, so the results do not isolate a cause. All temporary outputs and copies were removed.

### Direct CI recheck

On 2026-12-27 at 12:36 UTC, `make ci` exited 0 in **2,768.96 s** without timing instrumentation, TRX overrides or an explicit Rust wrapper. The disposable copy `k02sdfcx` came from `dx/1-0-baseline` on `8d5cb0f3` with local changes (input SHA-256 `7e01df4f1649a5d3c210c02881f754b255769784b040478ce840d9465f41f34d`). It used fresh project outputs, local SDK and package caches, provisioned model dependencies, a private temporary directory and disabled MSBuild node reuse. The elapsed time includes worker teardown and excludes snapshot creation and tree removal. The private tree was removed. Local log at `artifacts/dx1/direct-ci.log`.

| Check | Result |
|---|---|
| Format and lint | Passed, including cold no-software Clippy |
| Model | 54/54 |
| Rust | 725 executions passed. Line coverage 92.34% workspace, 91.21% Three, 97.60% M6b |
| Managed | 5,157 passed, 0 failed, 0 skipped across seven projects |
| Standard managed merge | 90.14% (320,712 / 355,792 lines) |

The macOS host suite passed 22/22 in 1 min 58 s, including the external consumer with its unchanged timeout. The portable suite passed 52/52. Three took 10 min 6 s for 2,267 tests. The main test assembly took 19 min 22 s for 1,984 tests, including the starter and post-resize assertions.

The build still reported two iOS SDK warnings for deprecated local Xamarin settings. The formatter reported workspace loading warnings and Gradle printed deprecation notices. This cold worktree check establishes a passing standard CI run. The separate desktop AOT failures and proposed budgets remain open.
