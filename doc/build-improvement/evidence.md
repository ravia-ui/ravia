# DX1 measurement and verification register

[Progress](progress.md) · [Plan](dx1.plan.md) · [Verification lane](lanes/lane-d-verification.md)

**DX1.0 in progress.** See the [baseline record](../benchmarks/validation-baseline.md). The [latest standard CI run](../benchmarks/validation-baseline.md#direct-ci-recheck) passed in 46 min 9 s. Standalone desktop AOT failed separately. Baseline trials do not count as selector comparisons.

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
| Change planning | — | — | — | Unavailable before DX1.2 |
| Format and preparation | 320.22 | — | — | Includes implicit restore, bindings and compiler |
| Lint | 484.74 | — | — | Managed build 397.74, Clippy 87.00 |
| Model tool | 10.35 | — | — | 54 passed |
| Rust coverage | 129.49 | — | — | Workspace, Three and M6b all passed |
| Managed test and coverage | 1,907.27 | — | — | 5,139 of 5,140 passed. Separate diagnostic merge 90.14% |
| Standard CI attempt | 2,853.32 | — | — | Exit 2. First stock attempt failed earlier in Clippy at 311.22 s |
| Focused language server | 36.94 | 18.74 | 22.17 | 86 passed each. Edits 22.17, 20.85, 31.06 |
| AOT, smoke, docs, packages, IDE, browser | — | — | — | Initial tooling scope only. Nested publish, packaging and smoke in managed tests |
| CI scratch cleanup | 6.84 | — | — | 0 residual bytes inside the private root. First failed run 2.11 s |
| End-to-end CI benchmark | 2,901.11 | — | — | Includes setup and cleanup. No integrated revision yet |

### DX1.0 follow-up checks

The [appearance change](../benchmarks/validation-baseline.md#verification-after-the-appearance-fix) expanded the initial scope to include the [desktop AOT gate](../benchmarks/validation-baseline.md#desktop-nativeaot-after-the-host-change). Keep this evidence separate from the original timing series.

- All 19 tooling tests and 52 portable tests passed. Four deterministic worker interleavings exposed the original convergence exception.
- Full CI reached 5,156/5,157 managed passes in 3,007.25 s. The external macOS consumer publish timed out. A separate merge measured 90.14%. All 22 macOS tests passed on an isolated rerun with the original timeout.
- The clean direct recheck passed in 2,768.96 s with 5,157/5,157 managed tests and 90.14% standard merged line coverage. Local tooling warnings remain.
- Standalone desktop AOT failed. All 15 samples published across the main attempt and diagnostics. Metal startup exceeded limits in three samples and one other run exceeded the frame time limit. The user requested that this gate remain unchanged.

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
