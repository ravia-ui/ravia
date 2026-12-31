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

The timings came from local `artifacts/dx2/w7/v2-run2/{ci.log,gates.ledger,ci-archive/cases.json}`. These files may be absent in another checkout. Reproduce the baseline instead of treating historical logs as fresh results.

## Measurement protocol

1. Create a per-wave run directory under `artifacts/dx3/w<N>/<run-id>/`. Record SHA, tree, diff hash, verified ref, task base, CPU, OS, memory, SDKs, toolchains, native configuration, cache policy, worker limits and background load. Preserve a small durable summary here. No reliance on ignored files for policy enforcement.
2. At W0 capture `python3 -B tools/validation/inventory.py snapshot --out artifacts/dx3/w0/inventory.json`, clean discovery, full gate reports, case map and line sets. Archive first results before any cleanup. D freezes exact required and forbidden builds, tests, inputs, outputs and resource ceilings per route before inspecting the candidate.
3. For each representative edit measure cold and warm runs with identical prerequisites, fixed toolchains and disposable outputs. Compare actual edit-to-result wall time, task time, critical path, builds, processes, peak aggregate RSS, disk writes and cleanup. Separate integration wall time from summed test durations. Record all individual values and medians. No replacing slow observations with retries.
4. For scheduler promotion use at least three valid paired measurements per cache mode and eligible workload, alternating serial and bounded order. Compare the same real delta with both ordinary serial `make affected` before promotion and scheduler worker 1. Try 2 then 3 within capacity. Apply time thresholds against both controls. Repeat against the forced serial override after wiring defaults. Freeze the group and memory budget before trials. Proposed promotion rule requires **≥10% lower median warm wall time**, no cold median slowdown greater than 5%, actual overlap, zero budget breaches, zero run-induced swapping, no undeclared writers, no stale outputs and no lost cases. Record matched plain and instrumented results separately. Authorize only the tested modes, resources and combinations. Treat noisy or incomplete evidence as inconclusive and keep serial. Do not rerun individual failing tests.
5. For each narrower task require strictly fewer unrelated builds or cases and report actual wall-time change. Investigate any warm regression greater than 5% before release. Budget new suite startup and the cost of registration, formatting and lint. Report wins and regressions independently. Preserve full-workflow cost alongside focused-edit gains.

## Gate matrix

| Scope | Evidence required in addition to focused and affected planning |
|---|---|
| Every integration | Combined delta, fresh-context review, D verdict, clean SHA, `make ci` with boundaries, fmt-check, lint, model-tool-test and coverage. Confirm model prerequisites actually ran. Retain all reports and residual cleanup status |
| Validation tools | `make baseline-test` separately, exact discovery, case and coverage reconciliation, route faults, cancellation and stale-results controls |
| Runtime, compiler, host, FFI or AOT-sensitive paths | `make aot-check`. For phone hosts, phone samples, templates, packaging, workload changes or release also run `make aot-check-mobile`. Include applicable native mode, Rust mobile, Three and software opt-out checks |
| Android and distribution | Preserve independent pre-split host and pre-DX3 adapter feeds. Run `make pack`, optional adapter packs via the managed gate wrapper with `--include-camera --include-audio --include-webview --include-billing --include-push` in a separate feed, `make verify-nuget`, `make check-native-modes`, `make check-android-consumers PREVIOUS_FEED=artifacts/nuget-previous`, individual adapter probes and relevant device tests. Run feed consumers before cleanup |
| Public or hosting behavior, examples, browser | `make docs` for public surface or hosting changes. Run applicable `make verify-web` and `make verify-web-parity` for browser consumers |
| W5 | Repeat all applicable gates for the combined DX3 scope, including `make baseline-test`, `make check-three-flavour`, `make check-software-optout`, `make check-rust-mobile` and applicable package/host checks. Record activation of proven scheduling groups separately from verification of all other work |

Keep [W7 outstanding scopes](dx2-evidence.md#w7-activation-on-main) visible, including Windows/Linux, physical mobile/DRM, private fixtures, Android secure-clock behavior and intermittent F22/F23. Mark unexecuted checks as unverified. Report both attempts for any permitted timing-only AOT retry. No retries for correctness, allocations, memory, idle or crashes.

## Wave record

Coordinator adds a row **before** dispatch with the frozen expectations and named file owners. Append results after verification. Retain the previous base on a failed wave.

| Wave / lane | Task base / verified ref | Owners, paths, devices, expected results | Integrated SHA / reports / timings | Remaining debt, obligations and rollback | D verdict / release |
|---|---|---|---|---|---|
| W0 | Pending | Unassigned | Pending | Refresh entry audit | Pending |
