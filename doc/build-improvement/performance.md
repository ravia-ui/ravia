# Ravia performance register

**Last reviewed 1 January 2027.** Start here before planning a timing run. The records below are sufficient to prioritize work. [Evidence](dx3-evidence.md) preserves methodology and qualifications. [AGENTS.md](../../AGENTS.md) governs whether a correctness result can be kept.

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
| DX3 W2 CI | `68efe736` | 37m46s | 5,764 cases in 32 suites |
| Parallel Integration inside CI | `b3e65c17` | 35m19s | [5,767 cases](dx3-evidence.md#faster-integration-suite). Later copy changes in `28392d39` had a short check only. No final CI duration for that version |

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
