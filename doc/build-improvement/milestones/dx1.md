# DX1 — Modular monorepo and affected validation

| | |
|---|---|
| **Status** | 🟡 DX1.0 · [Main review](../evidence.md#dx10-main-review) · `0c089e3e` |
| **Updated** | 2026-12-27 |
| **Spec** | [Roadmap](../roadmap.md) · [Plan](../dx1.plan.md) · [Review](../dx1.review.md) · [Lane playbook](../lanes/README.md) |

**Done when** a developer can preview and run the checks for a change, isolated changes meet the agreed feedback targets, and the coordinator records one successful full validation per integrated revision, including all applicable additional gates. A missed dependency restores full validation until corrected.

## 0. Before starting

- DX1.0 only is authorized. Later slices remain queued. Follow [AGENTS.md](../../../AGENTS.md) and current validation rules through the activation change itself.
- Confirm the branch, base, dirty files, active worktrees and the owner of the validation machine. Coordinate with [product lanes](../../roadmap/lanes/README.md) before touching shared files.
- Use the [worktree register](../lanes/README.md#2-one-worktree-per-step). Each step, including 4a and 4b separately, requires its own branch, final main review, verified integration record and worktree retirement.
- Keep the existing renderer, compiler, host, ABI, NativeAOT, zero-allocation and idle behavior intact. Maintain the 1,000-line limit for each non-test source file.
- For each slice, agree on scope, review its design, implement only the agreed changes, obtain a fresh review, fix findings and record [evidence](../evidence.md). Follow the repository's commit and integration instructions.

## 1. Slices

| Slice | Owner | Deliverable | Status | Verified revision / evidence |
|---|---|---|---|---|
| DX1.0 | [A](../lanes/lane-a-build.md) + [D](../lanes/lane-d-verification.md) | Baseline | 🟡 CI passed, AOT open | [Working record](../../benchmarks/validation-baseline.md) |
| DX1.1 | [A](../lanes/lane-a-build.md) | Incremental build and cleanup | ⬜ | — |
| DX1.2 | [B](../lanes/lane-b-selection.md) | Read-only planner | ⬜ | — |
| DX1.3 | [B](../lanes/lane-b-selection.md) + A | Execution pilot | ⬜ | — |
| DX1.4 | [C](../lanes/lane-c-tests.md) | SQLite → Maps | ⬜ | — |
| DX1.5 | [C](../lanes/lane-c-tests.md) | Measured integration split | ⬜ | — |
| DX1.6 | [D](../lanes/lane-d-verification.md) | Comparison and failure evidence | ⬜ | — |
| DX1.7 | Coordinator + D | Policy activation | ⬜ | — |

## 2. Steps per slice

### DX1.0 · Establish the baseline

- [x] Fix the exact revision, host, toolchains, workload availability, cache definitions and repeat count. Record sample edits and expected dependencies before measuring.
- [x] Inventory Rust output locations and measure peak, reclaimed and residual bytes. Use disposable isolated roots and remove run-owned files after every baseline run.
- [x] Instrument existing stages without changing their order, flags, exit behavior or scope. Keep time spent inside child builds visible.
- [x] Publish [cold, unchanged and edited measurements](../../benchmarks/validation-baseline.md), slowest cases, full CI attempts, and separate extra-gate applicability.
- [x] Recheck the fixes together in [standard CI](../../benchmarks/validation-baseline.md#direct-ci-recheck).
- [ ] Resolve the separate desktop AOT gate, review warnings and agree on feedback budgets before sign-off.

### DX1.1 · Incremental builds and per-run Rust cleanup

- [ ] Separate incremental development compilation from clean verification. Prove matching build outputs before skipping a restore or build.
- [ ] Implement [Rust cleanup](../rust-cleanup.md) across Make, Cargo, MSBuild and nested tooling. Reuse build products within the run only. Include failure, cancellation, abandoned-root recovery and sibling isolation proofs.
- [ ] Record elapsed cleanup time and require zero residual disposable Rust bytes. Preserve requested deliverables and evidence.
- [ ] Compare two warm runs, a clean run and feature switches. Prove stale artifacts cannot satisfy tests, coverage or publish checks.

### DX1.2 · Select affected checks

- [ ] Define the manifest, dependency audit and selection rules in the [plan](../dx1.plan.md).
- [ ] Cover branch, direct-main, dirty, deleted, moved and untracked inputs. Test missing baselines and unmapped changes.
- [ ] Produce deterministic text and machine-readable plans. Verify preview causes no restore, build, tests or working-tree writes.

### DX1.3 · Run the selected work

- [ ] Start with the dedicated language server suite. Add compiler, portable, Web and Three examples with their actual native modes.
- [ ] Reuse existing Make targets where compatible. Capture per-suite results, expected test counts, unavailable environments and actual subprocess failures.
- [ ] Compare the pilot with full checks. Measure selection overhead, warm time and unintended builds before splitting assemblies.

### DX1.4 · Isolate optional modules

- [ ] **4a, SQLite.** Inventory tests and coverage, then move generator, database and host cases. Preserve row fixtures, analyzer references, native pruning and the combined live-query/render allocation test.
- [ ] Verify old-to-new test identities and coverage contributions. Register the new suites in the complete solution. Measure warm time and remaining dependency paths.
- [ ] **4b, Maps.** Use the SQLite evidence to choose the smallest useful grouping. Separate geography, component, native and Web cases where their build needs differ.
- [ ] Repeat identity and coverage comparison. Keep CLI, packaging, native viewport and web parity checks reachable. Record both checkpoint revisions.

### DX1.5 · Remove the next measured bottleneck

- [ ] Rank remaining work by wall time, nested builds and dependency fan-out. Choose the most expensive separable group.
- [ ] Move only that group and its required fixtures, or record evidence that a split would not help and agree on a smaller improvement.
- [ ] Show the before/after graph and elapsed times. Verify serial isolation for shared state, devices and GC-sensitive checks.

### DX1.6 · Prove selection

- [ ] Complete the [comparison register](../evidence.md) on identical inputs. Recheck any evidence invalidated by routing changes.
- [ ] Demonstrate all eight [blocking scenarios](../dx1.plan.md#6-blocking-scenarios) with negative controls and a restored passing control.
- [ ] Reconcile fresh coverage and test inventories. Resolve all missed failures, missing gates and unexplained skips. Review feedback budgets and fallback frequency.

### DX1.7 · Activate the policy

- [ ] Name the integration owner and the durable location of revision evidence. Rehearse a combined revision, failure, correction and rollback.
- [ ] Update repository instructions, contributor documentation, review skills and handoff rules together. Verify the release entry point invokes every required gate without publishing.
- [ ] Run the final existing gates and fresh-context review. Record the activation revision and only then change the default handoff policy.

## 3. Order and next step

Finish DX1.0 review on local main. The user authorized integration onto `43b2accf`. DX1.1 and DX1.2 may branch from that reviewed baseline. Integrate and review each on main separately before DX1.3. Follow the [worktree register](../lanes/README.md#2-one-worktree-per-step) for subsequent checkpoints.

## 4. Work found during planning and building

| ID | Finding | Source | Target | Status |
|---|---|---|---|---|
| F1 | Comparing local main with itself can omit committed edits. | [Review](../dx1.review.md) | DX1.2 | Planned |
| F2 | IDE bundling, native targets and linked Android files need explicit edges. | [Tests project](../../../tests/Ravia.Tests/Ravia.Tests.csproj) | DX1.2 | Planned |
| F3 | A filtered command can return success without running its intended cases. | [Makefile](../../../Makefile#L239) | DX1.3 | Planned |
| F4 | One SQLite scenario measures both database and frame allocations. | [SQLite tests](../../../tests/Ravia.Tests/LaneDW4cSqliteTests.cs#L142) | DX1.4a | Planned |
| F5 | Merged coverage alone does not establish that each expected report arrived. | [Coverage](../../../Makefile#L281) | DX1.4–6 | Planned |
| F6 | Full validation has no dedicated general workflow in the current repository. | [Workflows](../../../.github/workflows/) | DX1.7 | Open |
| F7 | Solution formatting can launch native iOS simulator builds on a cold machine. | [Measurements](../../benchmarks/validation-baseline.md) | DX1.1–3 | Open |
| F8 | On this host a cold no-software Clippy invocation could not load a misaligned proc macro. | [Make fix](../../benchmarks/validation-baseline.md#worktree-fixes) | DX1.0 follow-up | Passed in worktree |
| F9 | Some macOS test fixtures bypass the private temporary directory and clean their own work on normal return. Check interruption recovery. | [External fixture](../../../tests/Ravia.Host.MacOS.Tests/LaneDM9c2ExternalFixtureTests.cs#L163) | DX1.1 | Open |
| F10 | A single Three allocation test ran for 263 s under coverage. Preserve the assertions and route by ownership. | [Full-load orbit](../../../tests/Ravia.Three.Tests/Interaction/OverlayZeroGcTests.cs#L13) | DX1.2–5 | Open |
| F11 | The starter template failed its Metal smoke thresholds after a NativeAOT publish inside managed coverage. | [Smoke verification](../../benchmarks/validation-baseline.md#first-verification-of-f8-and-f11) | DX1.0 verification | Passed in worktree |
| F12 | The exhaustive color round-trip took 326 s under coverage. Profile separately and preserve exhaustive checks for relevant edits. | [Test](../../../tests/Ravia.Tests/LaneCW3bSplitColorTests.Color.cs#L10) | DX1.2–5 | Open |
| F13 | Worker updates during an appearance flush could exhaust the UI reentrancy guard. | [Deterministic regression](../../benchmarks/validation-baseline.md#f13--appearance-updates-during-a-flush) | DX1.0 follow-up | Portable and macOS suites passed |
| F14 | The post-resize GPU zero-allocation test reported 12,360 B across 15 frames during verification. | [Prior observation](../../benchmarks/m10-lane-f-verification.md) | Verification | [Passed unchanged](../../benchmarks/validation-baseline.md#verification-after-the-appearance-fix) |
| F15 | During a full run the external macOS consumer publish hit its 240 s timeout. | [CI and isolated results](../../benchmarks/validation-baseline.md#verification-after-the-appearance-fix) | Verification | [Passed in CI](../../benchmarks/validation-baseline.md#direct-ci-recheck) |
| F16 | Separate desktop AOT runs exceeded Metal startup limits in M2a, M2c and M3b and the p95 frame limit in M1. | [Sample results](../../benchmarks/validation-baseline.md#desktop-nativeaot-after-the-host-change) | Separate follow-up | [M1 failed again on main](../evidence.md#dx10-main-review), unchanged by request |

Keep IDs stable. Add discoveries as they arise. Once a slice is committed and verified, collapse its checklist to a summary with plan, revision and evidence links.

## 5. Decisions taken in the milestone

| Date | Decision | State |
|---|---|---|
| 2026-12-27 | Modular monorepo first. Defer repository extraction and independent releases. | Accepted |
| 2026-12-27 | Affected checks per development task and full checks once per integrated revision after reliability is demonstrated. | Accepted target |
| 2026-12-27 | Fix cold Clippy, Metal smoke and the appearance race in the DX1.0 worktree before handoff. | Authorized by user |
| 2026-12-27 | Keep the standalone desktop AOT gate unchanged. Record the sample performance failures separately from the starter fixture. | Accepted |
| 2026-12-27 | User confirmed main was safe. DX1.0 merged as `0c089e3e` for final review. | Local only |
| 2026-12-27 | Initial planning-only restriction. | Superseded for DX1.0 |
| 2026-12-27 | Proceed with DX1.0 on its own branch. Ask the user whether it is safe before moving anything to main, where other agents are working. | Accepted |
| 2026-12-27 | Remove Rust build artifacts and temporary files after every run. Supersedes retaining Cargo compilation outputs across runs. | Accepted |
| 2026-12-27 | Separate worktree per step, followed by serial integration and final review on main. | Accepted |
| 2026-12-27 | Python standard library, explicit rules plus dependency discovery, SQLite before Maps, 30 comparisons. | Proposed in [plan](../dx1.plan.md) |

## 6. Done-when check

- [ ] Contributors can explain and run isolated or broad changes without guessing test names.
- [ ] Accepted feedback budgets are met on comparable inputs, with cold and warm numbers published.
- [ ] Moved suites retain their tests, zero-byte assertions and fresh coverage contributions.
- [ ] Full CI retains ≥90% coverage and zero warnings. All applicable AOT, mobile, docs and specialist gates are accounted for.
- [ ] A verified revision has one authoritative integration record. Changes after validation invalidate it.
- [ ] Each step has a main review record and its worktree has been safely retired. No abandoned Rust outputs remain from validation.
- [ ] Missing dependencies, results or tools cannot become a green status. Rollback has been demonstrated.
- [ ] All four trackers, lane handoffs and contributor rules agree on the active policy.
