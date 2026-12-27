# Build improvement roadmap

| | |
|---|---|
| **Status** | 🟡 DX1.0 CI passed, desktop AOT open · 0 of 8 slices verified |
| **Updated** | 2026-12-27 |
| **Next** | Review the [worktree verification](../benchmarks/validation-baseline.md#worktree-fixes) and obtain explicit permission before moving to main |
| **Trackers** | [Progress](progress.md) · [Milestone](milestones/dx1.md) · [Waves](lanes/README.md) · [Plan](dx1.plan.md) |

## 1. Outcome

A language server edit should give feedback without publishing desktop apps. A SQLite generator change should exercise generated readers and the integrations that consume them. A shared ABI change should expand to the native and managed consumers that could break. Every selection should explain why.

Keep one repository and the complete [RaviaUi.slnx](../../RaviaUi.slnx). A module owns its build inputs, tests and integration contracts. It can share dependencies with another module without forcing both through every local edit.

**DX1 is done when** a developer can preview and run the checks for a change, isolated changes meet the agreed feedback targets, and the coordinator records one successful full validation per integrated revision, including all applicable additional gates. A missed dependency restores full validation until corrected.

## 2. Milestone sequence

| Wave | Slice | Outcome | Status |
|---|---|---|---|
| DX-W0 | DX1.0 | Separate build, test, coverage and publish costs. Record warm and cold baselines. | 🟡 CI passed, AOT open |
| DX-W1 | DX1.1 | Keep managed builds incremental and remove all run-owned Rust artifacts on exit. | ⬜ After W0 |
| DX-W1 | DX1.2 | Preview changes, dependencies, selected checks and reasons without building. | ⬜ After W0 |
| DX-W2 | DX1.3 | Run quick and affected checks on existing projects. Start with the language server. | ⬜ After both W1 slices |
| DX-W3 | DX1.4 | Isolate SQLite first, then Maps. Prove that tests and coverage survive the moves. | ⬜ After W2 |
| DX-W4 | DX1.5 | Split the most expensive remaining integration workload justified by the measurements. | ⬜ After W3 |
| DX-W5 | DX1.6 | Compare affected and full outcomes on identical inputs. Exercise deliberate failures. | ⬜ After W4 |
| DX-W6 | DX1.7 | Activate the task and integration policy, update agent instructions and rehearse rollback. | ⬜ After W5 evidence |

DX1.4a and DX1.4b are checkpoints within one slice. Collect comparative evidence as early as DX-W2. Recheck cases affected by later changes to the selector, runner or module boundaries before accepting DX-W5.

Use a [separate worktree per step](lanes/README.md#2-one-worktree-per-step) and return each step to main for final review before releasing dependants. Create only the worktrees currently needed. DX1.1 and DX1.2 may overlap, with serial integration.

[Per-run cleanup](rust-cleanup.md) is part of validation. Share Rust build outputs only within the active run. Include cleanup time and disk usage in measurements. Require zero remaining disposable Rust bytes after a completed run.

## 3. What developers will run

| Proposed workflow | Who and when | Evidence |
|---|---|---|
| `make affected-plan` | Anyone before execution | Baseline, inputs, dependent modules, reasons, explicit escalation and exclusions |
| `make quick` | Developer during edits and review fixes | Incremental build, focused formatting and tests, relevant allocation assertions |
| `make affected` | Task owner at handoff | Strict affected builds, complete selected suites, cross-module checks, outstanding integration requirements |
| `make ci` plus required extras | Coordinator for each integrated revision | Existing format, lint, model-tool and coverage results plus applicable AOT, mobile, docs and specialist checks |
| `make ci-full` | Release owner or explicit clean verification | Clean build, complete applicable matrices, packages and consumer checks. Never publishes a release. |

Only `make ci` and the individual existing gates are available today. A quick check is feedback. An affected pass is task evidence. Only a verified integration record closes the revision.

## 4. Module boundaries

Use the [existing platform solutions](../../solutions/) and the [M9 build design](../roadmap/design/m9/builds.md). Add a scoped solution only when it removes unrelated work or gives contributors a useful standalone entry point.

| Group | Typical scope | Reasons to widen |
|---|---|---|
| Runtime, compiler, GPU and layout | Shared contracts across the application graph | Generated code, ABI, trim, allocation and host behavior |
| Controls, navigation and Bridge | Portable tests and affected integrations | Platform implementations, generated views and web parity |
| Hosts and Web | Existing macOS, Windows, Linux, Android, iOS and Web solutions | Shared host contracts, native assets, templates and packaging |
| Language server, CLI and IDE | Existing dedicated suites and CLI scenarios | Compiler contracts, plugin bundling and repository-aware feature installation |
| SQLite | Generator, database and render integration | Sample consumers, native assets, CLI registration and package contents |
| Maps | Geography, components, native MapLibre and web adapter | GPU viewports, shared web nodes, media samples and parity |
| Three and media | Existing specialized projects and relevant native features | Shared renderer, feature combinations, loaders, device and browser adapters |
| Distribution and Learn | Snippets, documentation, templates and packages | Public surfaces, build metadata, consumer apps and release manifests |

## 5. Proposed feedback budgets

The [first full-length cold attempt](../benchmarks/validation-baseline.md) took 47 min 33 s and failed. It included competing activity and a host-specific workaround. The [direct cold recheck](../benchmarks/validation-baseline.md#direct-ci-recheck) passed in 46 min 9 s. Keep the warm targets provisional. Measure wall time from command invocation to the final result, including setup and subprocesses. Use the same host and input set. Report every run and the median separately for warm and cold conditions. Warm runs can reuse managed outputs and downloaded dependencies. They start without Rust compilation outputs from earlier runs.

| Warm scenario | Target |
|---|---:|
| Explain a change | <2 s |
| Quick check for an isolated edit | <30 s |
| Typical affected task | <2 min |
| Larger affected subsystem | <5 min |
| Standard integration CI | <20 min initially |

Record applicable AOT, mobile, docs and packaging costs individually and together with CI. The <20 min target is for standard CI alone. Full release verification has no time cap. Review the proposed budgets after [DX1.0 measurements](evidence.md). Never reach a time budget by silently dropping checks.

## 6. Later decisions

Consider independent repositories, package versioning, distributed builds, remote enforcement, changed-line coverage, and caching passing test results only after DX1. Keep production directories, public APIs and package identities stable during this track.
