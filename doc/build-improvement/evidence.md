# DX1 measurement and verification register

[Progress](progress.md) · [Plan](dx1.plan.md) · [Verification lane](lanes/lane-d-verification.md)

**Empty template.** No DX1 benchmark, test execution or comparison has been performed. The 40+ minute figure is a developer report. Enter measured results only after an authorized run.

## 1. Baseline protocol

Record the branch, base and candidate SHAs, dirty-input fingerprint, CPU, RAM, OS, SDKs, workloads, Rust toolchain, native mode, features, RID, available devices and competing jobs. Record the command, elapsed wall time, exit status, executed tests, report locations and peak disk use. Report unavailable measurements explicitly.

Proposed protocol for each selected scenario on one uncontended host:

1. Fix the exact change and expected outcomes before running the selector. Use an isolated disposable checkout. Protect active caches and other agents' worktrees.
2. Measure a cold run with empty project compilation outputs. Document whether packages and SDK downloads are warm. Separate tool provisioning from normal validation.
3. Record an unchanged warm repeat, then three warm runs of the same controlled edit from equivalent starting outputs. Restore the input state between runs. Record raw values and median. An unchanged no-op cannot stand in for an edited build. Warm means managed outputs and package downloads may be present. Rust compilation starts fresh across runs. Use the same cleanup rule for every timing.
4. Compare identical source and environment states. Do not let the first pipeline warm the second unfairly. For accuracy comparisons, verify both source fingerprints again at completion.
5. Report CI alone, each extra gate and the total developer wait. Subprocess and test durations explain stage time and must not be added twice.
6. Measure [cleanup](rust-cleanup.md) inside total wall time. Record run ID, owned roots, peak bytes, bytes removed, time to clean, retained deliverables and residual scratch. Require zero residual disposable bytes on completed runs.

| Stage | Cold | Warm unchanged | Warm edit median | Notes / raw data |
|---|---:|---:|---:|---|
| Change planning | — | — | — | Mark unavailable before DX1.2 |
| Restore, format, analyzer and compiler | — | — | — | Separate rebuilds and generated inputs |
| Managed suites | — | — | — | Per assembly and slowest test cases |
| Rust build, Clippy and tests | — | — | — | Default, no-software, Three and M6b as applicable |
| Coverage | — | — | — | Instrumentation, execution and report processing |
| Complete standard CI | — | — | — | Observed command time |
| AOT and smoke | — | — | — | Per desktop and phone application |
| Docs, packages, IDE, browser | — | — | — | List applicable extras independently |
| Rust cleanup | — | — | — | Include failure and cancellation observations separately |
| End-to-end task and integration | — | — | — | Record both separately |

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
