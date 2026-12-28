# DX1 measurement and verification register

> **Historical DX1 record.** The current DX1.3 session is the final handoff. DX1.4–DX1.7 and the original rollout criteria are superseded. Use the [DX2 plan](dx2.plan.md) and [current status](progress.md) for all subsequent work.

[Progress](progress.md) · [Plan](dx1.plan.md) · [Verification lane](lanes/lane-d-verification.md)

**DX1.0 signed off 2026-12-27.** See the [baseline record](../benchmarks/validation-baseline.md). The [integrated CI run](#dx10-main-review) passed in 47 min 12 s. Standalone desktop AOT failed separately. Baseline trials do not count as selector comparisons.

## 1. Baseline protocol

Record the branch, base and candidate SHAs, dirty-input fingerprint, CPU, RAM, OS, SDKs, workloads, Rust toolchain, native mode, features, RID, available devices and competing jobs. Record the command, elapsed wall time, exit status, executed tests, report locations and peak disk use. Report unavailable measurements explicitly.

Use the following protocol for each selected scenario on one uncontended host.

1. Fix the exact change and expected outcomes before running the selector. Use an isolated disposable checkout. Protect active caches and other agents' worktrees.
2. Measure a cold run with empty project compilation outputs. Document whether packages and SDK downloads are warm. Separate tool provisioning from normal validation.
3. Record an unchanged warm repeat, then three warm runs of the same controlled edit from equivalent starting outputs. Restore the input state between runs. Record raw values and median. An unchanged no-op cannot stand in for an edited build. Warm means managed outputs and package downloads may be present. Rust compilation starts fresh across runs. Use the same cleanup rule for every timing.
4. Compare identical source and environment states. Do not let the first pipeline warm the second unfairly. For accuracy comparisons, verify both source fingerprints again at completion.
5. Report CI alone, each extra gate and the total developer wait. Subprocess and test durations explain stage time and must not be added twice.
6. Measure [cleanup](rust-cleanup.md) inside total wall time. Record run ID, owned roots, peak bytes, bytes removed, time to clean, retained deliverables and residual scratch. Require zero residual disposable bytes on completed runs.

The cold CI column uses the diagnostic retry on a shared host. The language server row uses a separate isolated series. Times are seconds. A dash means no independent measurement. See [attempts and limitations](../benchmarks/validation-baseline.md) for fingerprints, slowest cases, warnings and scratch sizes.

| Stage | Cold | Warm unchanged | Warm edit median | Notes / raw data |
|---|---:|---:|---:|---|
| Change planning | 6.16 | 1.7 | — | DX1.2 on main, 33 changed files. CPU 1.5 s. 7 to 38 s while other builds load the disk |
| Format and preparation | 320.22 | — | — | Includes implicit restore, bindings and compiler |
| Lint | 484.74 | — | — | Managed build 397.74, Clippy 87.00 |
| Model tool | 10.35 | — | — | 54 passed |
| Rust coverage | 129.49 | — | — | Workspace, Three and M6b all passed |
| Managed test and coverage | 1,907.27 | — | — | 5,139 of 5,140 passed. Separate diagnostic merge 90.14% |
| Standard CI attempt | 2,853.32 | — | — | Exit 2. First stock attempt failed earlier in Clippy at 311.22 s |
| Focused language server | 36.94 | 18.74 | 22.17 | 86 passed each. Edits 22.17, 20.85, 31.06 |
| Language server after Wave 9E | 60.18 | 34.90 | 37.49 | 148 passed each. Edits 37.31, 38.24, 37.49. No competing builds. Tests alone take 31 to 32 s when warm |
| AOT, smoke, docs, packages, IDE, browser | — | — | — | Initial tooling scope only. Nested publish, packaging and smoke in managed tests |
| CI scratch cleanup | 6.84 | — | — | 0 residual bytes inside the private root. First failed run 2.11 s |
| End-to-end CI benchmark | 2,901.11 | — | — | Includes setup and cleanup. No integrated revision yet |

### DX1.0 follow-up checks

The [appearance change](../benchmarks/validation-baseline.md#verification-after-the-appearance-fix) expanded the initial scope to include the [desktop AOT gate](../benchmarks/validation-baseline.md#desktop-nativeaot-after-the-host-change). Keep this evidence separate from the original timing series.

- All 19 tooling tests and 52 portable tests passed. Four deterministic worker interleavings exposed the original convergence exception.
- Full CI reached 5,156/5,157 managed passes in 3,007.25 s. The external macOS consumer publish timed out. A separate merge measured 90.14%. All 22 macOS tests passed on an isolated rerun with the original timeout.
- The clean direct recheck passed in 2,768.96 s with 5,157/5,157 managed tests and 90.14% standard merged line coverage. Local tooling warnings remain.
- Standalone desktop AOT failed. All 15 samples published across the main attempt and diagnostics. Metal startup exceeded limits in three samples and one other run exceeded the frame time limit. The user requested that this gate remain unchanged.

### DX1.0 main review

On 2026-12-27 the user confirmed it was safe to bring DX1.0 to local main. Step base `8d5cb0f3`, implementation `3f2bd96e`, pre-merge main `43b2accf`, reconciled branch tip `6f8fd25a`, merge `0c089e3e`. Review the 26 files with `git diff 43b2accf 0c089e3e`. The integrated tree matches the reviewed step tip. No push or worktree retirement.

Wave 9E introduced provider replacement under an unchanged design-system ID. The coordinator merge retained the reload subscription and worker continuation. The [regression](../../tests/Ravia.Portable.Tests/LaneDM16LiveAppearancePortableTests.cs#L322) initially failed because a reentrant UI reload bypassed the convergence guard. Tracking the origin of provider changes separately restored the 32-pass guard. The code and spec reviews cleared the integration delta. The combined portable suite passed 65/65 and tooling passed 19/19.

Each gate ran serially on a separate disposable archive of `0c089e3e` with local SDK and package caches and MSBuild node reuse disabled. CI included the provisioned model tool. The desktop AOT process used the same explicit macOS Rust wrapper as the worktree measurement. Timing excludes archive setup and deletion. Local logs are under `artifacts/dx1/0c089e3e-*.log`. The private trees were removed.

| Integrated gate | Result |
|---|---|
| `make ci` | Passed in 2,832.12 s. All 5,308 managed tests passed, zero skipped. The standard merge measured 90.03% (330,825 / 367,461 lines). |
| Rust and model checks within CI | 725 Rust executions, 54 model tests. Rust line coverage was 92.34% for the workspace, 91.21% for Three and 97.60% for M6b. |
| `make aot-check` | Failed after 102.30 s. M0 passed. M1 published, initialized Metal in 22.19 ms and drew the first frame in 30.12 ms. Over 120 frames it allocated 0 B and measured 5.449 ms mean, 9.608 ms p95 against the 8.33 ms gate. The remaining samples did not run. |
| `make docs` | Passed in 139.92 s. DocFX reported zero warnings and Astro built 2,153 pages. |

The formatter reported workspace warnings, the iOS SDK reported two local Xamarin settings warnings, Gradle reported deprecations and the native linker warned about duplicates. Keep F16 separate and the desktop gate unchanged. The final review of `43b2accf..0c089e3e` found no defects. The user signed off and accepted the [amended budgets](roadmap.md#5-proposed-feedback-budgets). The worktree was removed after copying its 26 local logs to `artifacts/dx1/` on main.

Two points carry forward. The 90.03% result leaves room for about 122 more uncovered lines before the gate fails. M1 measured 5.910, 8.430, 8.193 and 9.608 ms p95 across four runs and failed twice, with no run on a revision before DX1.0 to compare. Start F16 with a control on `43b2accf`.

### DX-W1 main review

The user reviewed DX1.1 and DX1.2 together on main and approved the commits: `52cdf27b` and `16f15bb4`, on top of the web-zerogc fixes `100d5f65` and `b1d8ea11`. CI runs 5 and 6 used the same code, before it was committed, in `.worktrees/lane-dx1-1`. Each commit passes its tooling tests in a clean clone. Both worktrees are removed. Local logs and run reports are in `artifacts/dx1/` on main. Nothing was pushed.

**Reviews.** Independent code reviews found 8 medium and 11 low findings in DX1.1, and 5 major and 4 minor in DX1.2. All are fixed except the limits in the [design](dx1-1.plan.md#6-limits) and one accepted trade-off: repository-wide scans stay integration extras. Both re-reviews and the spec audit ended without open blockers.

**Selection inventory.** MSBuild evaluated the projects 105 times and reported 4,792 links between projects and files. The planner's graph had all but 8, which are packed files that the package checks cover. The comparison exposed one real gap, the Rust binding scripts, now fixed. All 117 tooling tests pass, 98 of them new.

| Gate | Result |
|---|---|
| `make ci`, run 1 | Passed in 3,330 s before the audit fixes. The 54 model tests were skipped, because the worktree lacked their tools. |
| `make ci`, run 2 | Failed in 2,884 s. One of 5,331 managed tests measured 7,176 B instead of 0 (F17). |
| `make ci`, run 3 | Passed in 3,367 s with other builds running. 5,331 managed tests, 0 skipped, 90.04% (331,000 / 367,632 lines). 725 Rust executions, 54 model tests. |
| `make ci`, run 4 | Failed in 3,352 s with other builds running. The F17 test measured exactly 7,176 B again. The other 5,330 managed tests, Rust and model checks passed. |
| `make ci`, run 5 | Passed in 2,983 s with the F17 fix and the glTF loader fix from the web-zerogc session. 5,335 managed tests, 0 skipped, 90.03% (330,994 / 367,633 lines). |
| `make ci`, run 6 | Passed in 2,861 s on the same source. 5,335 managed tests, 0 skipped, 90.04% (331,002 / 367,633 lines). **Second consecutive pass.** |
| `make docs` | Passed in 230 s. 2,153 pages, zero warnings. |
| `make aot-check` | **Failed** at M2c. All 15 samples published and allocated 0 B where measured. With another project building, three missed timing limits: M2c Metal startup 59.43 ms (limit 50), M4b first frame 130.47 ms (limit 100), M14 startup 467.38 ms, first frame 476.26 ms and 8.920 ms p95 (limit 8.33). The samples behind each stop ran separately and passed. The three passed one rerun: startup 13.7 to 17.0 ms, first frame 23 to 56 ms, p95 2.7 to 4.0 ms. No single run covered all samples (F16). |
| `make aot-check-mobile` | Passed in 849 s. Four phone samples are NativeAOT. |
| `make check-software-optout`, `build-three`, `test-portable` | Passed in 101, 175 and 8 s |
| `make check-rust-mobile` | Failed from cold on proc macros, now fixed in the runner. Then failed on a missing Android C++ compiler (F18). Passed in 247 s with the compiler supplied. |

**Desktop AOT with the timing retry, 2026-12-28.** `make aot-check` passed in 504 s while other builds ran. All 15 samples published. Seven needed a second attempt, in every case for Metal startup and first frame.

| Sample | Metal startup, first attempt (limit 50 ms) | Second attempt |
|---|---:|---:|
| M1 | 164.51 | 15.63 |
| M2a | 413.84 | 14.56 |
| M2b | 78.87 | 12.92 |
| M3a | 440.88 | 16.52 |
| M3b | 110.38 | 29.11 |
| M15 | 152.61 | 14.37 |
| M16 | 169.66 | 13.84 |

Frame time p95 was at most 7.260 ms against 8.33 ms. Load alone would be expected to slow some of the second attempts too.

**Cleanup.** Every run left 0 disposable bytes, including the failed ones. A full run peaked at 8.7 to 9.3 GB, 8.11 GB of it Rust, and cleanup took 6 to 9 s. The worktree did not grow between runs. In a stale-file control, a fake engine library was placed in a test's `bin` and in the kept build. The gate built a fresh one, passed 12 of 12 tests, removed the copy in `bin` and left the kept build alone.

Not run for this review: IDE, package and browser gates. Neither slice changes a product, package or Learn file. The glTF loader fix is `b1d8ea11`.

## 2. Matched comparisons

**Proposed threshold** · 0 of 30 comparisons recorded. No decision on readiness yet.

| Scenario family | Proposed cases | Recorded | Required examples |
|---|---:|---:|---|
| Tooling | 3 | 0 | LSP test, LSP implementation, plugin consumption |
| SQLite | 4 | 0 | Generator, database, host integration, package targets |
| Maps and Web | 4 | 0 | Projection, native adapter, Web adapter, shared Web nodes |
| Core and compiler | 5 | 0 | Frame arena, markup, styles, compiler output, allocation |
| Rust and Three | 4 | 0 | Crate-only edit, feature switch, ABI, shader |
| Hosts and mobile | 3 | 0 | Linked Android file, iOS head, shared host |
| Build and distribution | 4 | 0 | Global props, toolchain, template, packaging |
| Git and mixed changes | 3 | 0 | Direct main, rename/delete, mixed dirty inputs |
| **Total** | **30** | **0** | All families represented |

For each case, store a durable reference to the commands and results. Write the expected checks before inspecting the selection. Compare the candidate with the existing full gates **and** the applicable extra checks. For an intentional failure, ensure the reference check reaches that specific fault. A generic earlier failure is inconclusive.

| Case ID | Input fingerprint / rules version | Expected vs selected | Affected / reference outcome | Time | Evidence / resolution |
|---|---|---|---|---|---|
| — | — | — | — | — | No runs yet |

Report counts for missed required checks, false passes, unnecessary broad runs, missing tools and invalid pairs. Do not count invalid pairs. Re-run affected cases after a selector change. Track [B1–B8](dx1.plan.md#6-blocking-scenarios) separately, with the fault, observed failure and restored control for each. **0 of 8 verified.**

## 3. Integration record

For each candidate, record:

- Step, worktree path, base SHA, reviewed branch tip, pre-merge main SHA, final merged SHA and final review verdict. Record worktree removal after verification.
- Owner, exact clean integrated SHA, prior verified SHA, input fingerprint and environment.
- Task evidence, combined change plan including merge resolutions, required gates and reasons for exclusions.
- Full CI exit status, warning counts, fresh per-suite test and coverage inventories, merged C# coverage and separate Rust thresholds.
- Additional gate results, skipped or unavailable checks, retry history, review findings and resolution.
- Final verdict, evidence location and next verified baseline. Advance that baseline only on complete success.

Use [progress](progress.md) for a short summary and link to durable evidence. Avoid machine-specific paths, bulky build outputs and reports that disappear during cleanup.
