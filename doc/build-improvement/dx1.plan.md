# DX1 implementation plan

> **Historical DX1 record.** The current DX1.3 session is the final handoff. DX1.4–DX1.7 and the original rollout criteria are superseded. Use the [DX2 plan](dx2.plan.md) and [current status](progress.md) for all subsequent work.

**Draft for review · 2026-12-27**

[Roadmap](roadmap.md) · [Decisions and checklist](milestones/dx1.md) · [Critique](dx1.review.md) · [Evidence](evidence.md)

## 1. Scope and examples

The problem is the work a developer must repeat after a small edit. The repository has an existing set of scoped solutions, but [lint](../../Makefile) forces a full managed rebuild and [coverage](../../Makefile) invokes multiple Rust configurations and the complete managed solution. [Desktop AOT](../../Makefile) publishes 15 samples in sequence. It is separate from [CI](../../Makefile), as are [phone publishes](../../tools/aot-check-mobile.sh), Learn and several specialist checks. Measure them separately.

The following commands describe the intended interface after implementation.

```sh
make affected-plan BASE=<verified-commit>
make quick
make affected
make ci
make ci-full
```

For a change confined to [language server project discovery](../../tests/Ravia.LanguageServer.Tests/WorkspaceAndDiscoveryTests.cs), the plan should distinguish editing a test from editing the server itself. A test edit selects its project. A server edit also checks the relevant clients and bundling contracts. Neither requires unrelated native renderer coverage or mobile publishing. A change to the shared compiler broadens the plan to generator consumers.

## 2. Selection contract

### Inputs and baseline

1. Resolve an explicit `BASE` to a commit when provided. Otherwise use the agreed merge base with the integration branch for a topic branch. On direct `main` work use the last verified integration SHA or a known, verified upstream baseline. Check ancestry and record both SHAs. A shallow clone, invalid baseline, missing history or ambiguous branch selects broad validation with a reason.
2. Collect the union of committed changes since the baseline, the staged delta, the unstaged delta and non-ignored untracked files. Use NUL-separated paths. Include both sides of copies and renames. Resolve deletions against the prior inventory. A missing former owner widens the result.
3. Record the source state, including content of dirty and untracked inputs. Detect edits during planning and execution. If inputs changed, mark the run stale and replan. A verified empty range may report no changes. It provides no new integration evidence.
4. Use [one worktree per step](lanes/README.md#2-one-worktree-per-step) as the unit of local validation. Record the base commit and review each integrated step on main. A handpicked file list can guide `quick` but cannot certify a task.

### Build graph and module manifest

Use a small Python standard-library coordinator. Give each module a stable ID, owned inputs, projects, conditional consumers, test groups, integration checks and escalation rules. Keep one catalog of named checks with their command, working directory, required tools, configuration, framework, RID where applicable, native mode, features, expected outputs and dependencies.

Discover ordinary project and analyzer references, linked sources, direct imports, solution entries and Cargo relationships. A text scan alone cannot evaluate MSBuild. Include the union of supported conditional edges, model generated or dynamically introduced edges explicitly and compare to evaluated build inventories during verification. Keep preview read-only. Missing or stale information for an affected scope forces broader checks.

Traverse **consumers** from each changed project to find potentially broken code. Resolve **prerequisites** separately when building it. Building a shared dependency does not make all its other consumers affected. Preserve the union of all applicable rules for mixed changes. Deduplicate only checks with identical inputs and execution settings.

| Changed input | Required relationship to model |
|---|---|
| `src/Ravia.LanguageServer/**` | [Server tests](../../tests/Ravia.LanguageServer.Tests/Ravia.LanguageServer.Tests.csproj), [Rider bundling](../../tools/rider-plugin/build.gradle.kts), [VS Code server resolution](../../tools/vscode-extension/src/extension.ts) |
| `src/Ravia.Compiler/**`, markup, styles | Analyzers, additional files, generated-code consumers, language server, diagnostics, Hot Reload and applicable AOT samples |
| Android frame rules linked into desktop tests | [Explicit linked sources](../../tests/Ravia.Tests/Ravia.Tests.csproj#L34), matching managed cases and phone-host obligations |
| SQLite generator, runtime or targets | Generated rows, [native pruning](../../src/Ravia.Sqlite/buildTransitive/Ravia.Sqlite.targets), M2c family, M8c2a, CLI, Learn and package assertions |
| Maps and MapLibre | M5c2, map-using samples, Web adapters, [web tree behavior](../../src/Ravia.Web/Rendering/WebTreeBuilder.cs), parity and native assets |
| `native/ravia_three/**` | Rust crate, `ravia_native --features three`, managed Three, M10 consumers and relevant device targets |
| Shared engine, ABI or shader inputs | Managed and Rust contracts, affected renderer flavours, allocation, GPU and software checks, AOT and host boundaries |
| SDKs, global props/targets, validation rules or unmapped production inputs | Full validation and all applicable extras. Run coordinator self-tests when its rules change. |

A selected project can have requirements outside its own folder, including [repository-wide analyzers](../../Directory.Build.targets), [native source builds](../../src/Ravia.App/buildTransitive/Ravia.App.Native.targets) and the [M6b bindgen pipeline](../../src/Ravia.Rust/buildTransitive/Ravia.Rust.targets). Preserve these dependencies until a measured split removes them.

### Output

Emit a deterministic plan to stdout in human-readable or JSON form. Include schema version, baseline, source fingerprint, sorted changed paths, module ownership, dependency paths, checks, reasons, excluded groups, required integration extras and unresolved requirements. Keep scheduling and durations in the execution record so the plan itself remains reproducible.

## 3. Execution contract

| Mode | Work | Condition for success |
|---|---|---|
| Preview | Plan only, with no tool restoration, test discovery, build or artifacts | A consistent plan or an explicit escalation |
| Quick | Incremental build, focused formatting and direct tests including relevant allocation cases | Required focused cases executed successfully. Result is advisory. |
| Affected | Strict builds, scoped formatting, analyzers, selected complete suites and integration contracts, relevant Cargo configurations | Every required task check is present and passing. Show remaining integration obligations separately. |
| Integration | Coordinator runs existing CI plus applicable AOT, mobile, docs, IDE, package, native mode and browser checks for the combined revision | Fresh complete reports tied to that revision and environment |
| Release | Clean verification of applicable platforms, full publish matrices, consumer packages and release smoke checks | All required environments accounted for. No uploads or publication. |

During rollout continue following [current close-out rules](../../AGENTS.md). At activation, the coordinator evaluates the combined diff against the last verified integration baseline, including merge resolutions. Never rely solely on the union of lane reports. Unknown or foundational changes escalate to the full required gates. Missing tools or unavailable devices leave mandatory checks pending and prevent a passing handoff.

Reuse one successful full validation of the identical revision and configuration for that integration. Record failures and retries. Revalidate changed inputs. Never transfer a successful record from a lane to a different merge revision.

### Runner safeguards

- Prefer existing Make targets when they preserve requested settings. [Test-lane](../../Makefile) currently forwards only project and optional filter. Extend the runner to pass native mode, fresh result paths and configuration explicitly. Preserve `-nr:false`. Avoid starting overlapping builds in one working tree.
- Keep compiler, trim, AOT and Clippy strictness. Reuse build output only when the exact configuration was built successfully and all required native/generated assets are current. Keep clean verification available.
- Require fresh, per-suite execution evidence. Reject missing reports, absent required cases, zero executed tests, unexpected skips, failed subprocesses and incomplete pipelines. A task may explicitly require only a build or document check if no tests apply. An unknown code change cannot take that path.
- Follow the [Rust cleanup contract](rust-cleanup.md) for all repository validation entry points. Keep flavours isolated, reuse compatible Rust outputs within a run and delete run-owned Rust builds, coverage files and scratch on exit. Treat failed cleanup as a failed check.
- Preserve the existing ≥90% merged C# threshold and the existing per-invocation Rust thresholds. Verify the complete expected report set before merging. Never present an affected report as repository-wide coverage.

## 4. File map and implementation sequence

These are **future** changes. A means add and M means modify. Moves require preserving all original cases and auditing any remaining consumers before removing references. No production module moves are planned.

| Slice | Files | Reuse and result |
|---|---|---|
| DX1.0 | A `tools/validation/reporting.py`, `tools/validation/tests/test_reporting.py`, `doc/benchmarks/validation-baseline.md`. M `Makefile` | Time current recipes, capture real exit status, record nested time without double counting. |
| DX1.1 | M `Makefile` and the test fixtures with fixed temporary paths. The [design](dx1-1.plan.md) uses links, so the Cargo wrapper and MSBuild files stay unchanged. M `AGENTS.md` and handoff instructions for cleanup only. A `tools/validation/cleanup.py` and tests. | Enforce per-run ownership and cleanup across nested processes. Preserve native staging and stale-output safeguards. |
| DX1.2 | A `tools/validation/{modules.json,changes.py,graph.py,planner.py}` and matching tests. M `Makefile` | Reuse the root solution and existing scoped solutions. Audit explicit edges. |
| DX1.3 | A `tools/validation/runner.py` and `tests/test_runner.py` beneath that directory. M reporting, manifest and `Makefile` | Wrap existing scoped test and Cargo commands. Pilot on the language server before broadening. |
| DX1.4a | A `solutions/Ravia.Sqlite.slnx` and `tests/Ravia.Sqlite{,.Generators,.Integration}.Tests/`. M `RaviaUi.slnx`, test projects, affected friend assemblies, manifest, coverage checks. Move `tests/Ravia.Tests/LaneDW4cSqlite*Tests.cs` cases. | Preserve source generator references, database fixtures, host and package tests. |
| DX1.4b | A `solutions/Ravia.Maps.slnx` and scoped suites under `tests/Ravia.{Maps,MapLibre,MapLibre.Web}.Tests/` where justified. M root solution, map and Web test dependencies, friend assemblies and routing. | Inventory `M5c*` and web cases. Keep cross-module tests with their actual consumers. |
| DX1.5 | M measured test projects, root solution, manifest and inventory. A smallest justified test project. | Select the exact paths after profiling, before moving code. |
| DX1.6 | A comparison cases under `tools/validation/tests/` and measured evidence under `doc/benchmarks/`. M reporting and coverage completeness checks. | Use the [evidence register](evidence.md) and existing full gates as the reference. |
| DX1.7 | M `Makefile`, `AGENTS.md`, `README.md`, `CONTRIBUTING.md`, `doc/roadmap/lanes/README.md` and [workflow instructions](#5-policy-transition) | Align developer, agent, review and release instructions in one change. |

Each slice follows the [milestone checklist](milestones/dx1.md). Keep new non-test files under 1,000 lines. No runtime, public API, package ID, compiler output or FFI changes are planned.

## 5. Policy transition

Before activation audit the instructions under `.agents/skills/` for `implement-review-fix`, `fresh-context-review`, `fresh-context-review-loop`, `cross-model-review`, `session-handoff`, `implementation-readiness-check`, `plan-critique-loop` and `plan-delta`. Include role templates that prescribe gates. Reviewers remain read-only. A task owner reruns affected checks for review fixes. The coordinator owns all integrated gates and records the validated revision.

If the selector misses a required dependency, disable affected-only close-out, revalidate the suspect range using full checks, add a reproducer and repeat invalidated comparisons. The original `make ci` and standalone gates must stay callable independently of the selector.

## 6. Blocking scenarios

| ID | Deliberate failure or edge case | Required result |
|---|---|---|
| B1 | Introduce an unmapped file, unsupported import or missing baseline. | Explicit full escalation. Never an empty successful selection. |
| B2 | Commit directly on main, then add staged, unstaged and untracked inputs. | Detect all changes against the verified base. Detect an edit during a run as stale. |
| B3 | Rename or delete a linked source, generator input or dependency. | Include prior and current consumers or fall back broadly. |
| B4 | Break the generated SQLite reader in a disposable fixture. | A generated consumer catches it. Preserve the relevant sample and package checks. |
| B5 | Break a native ABI or feature contract, including an in-run feature switch. | Required managed, native and AOT checks are selected. Stale binaries cannot pass. |
| B6 | Introduce an allocation in a measured frame fixture. | The relevant steady-state assertion detects a nonzero delta. |
| B7 | Apply a nonmatching filter or make a required suite unavailable. | No green result for zero execution, silent skip or missing tools. |
| B8 | Omit a moved suite or substitute an old coverage report. | Inventory or report completeness fails before threshold calculation. |

Run these only during authorized implementation in disposable fixtures or isolated worktrees. Record the positive control for each. Never inject failures into another agent's active checkout.

## 7. Acceptance

Review the [recorded critique](dx1.review.md), meet the [milestone exit checklist](milestones/dx1.md#6-done-when-check) and attach the comparison evidence before changing the default policy. Defer cross-repository extraction, caching pass results, blanket parallelism and distributed execution.
