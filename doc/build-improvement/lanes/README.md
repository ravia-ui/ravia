# DX2 parallel lanes and waves

**For current planning use [DX3 assignments and integration order](dx3.md).** The DX2 schedule below is the historical delivery record.

[Handoff](../progress.md) · [Plan](../dx2.plan.md) · [Checklist](../milestones/dx2.md) · [Evidence](../dx2-evidence.md) · [Architecture](../dx2-architecture.md)

**Schedule of record.** W0–W7 are complete and activated on local `main`. W7 landed and activated at `789a11a5` (`refs/ravia/verified-integration` seeded at `789a11a5`; [evidence](../dx2-evidence.md#w7-activation-on-main)). Stage numbers group technical work. The wave table sets the order for agents. The [test execution graph](../dx2-architecture.md#execution) controls jobs inside a validation run independently of this schedule.

## Wave schedule

Each row starts from the previous verified combined revision. A, B and C can work concurrently on that base. D independently prepares expected results and checks the combined candidate. The coordinator owns integration and the release decision. A single contributor can carry out the same assignments in series.

| Wave | [A · Native](lane-a-build.md) | [B · Routing](lane-b-selection.md) | [C · Managed](lane-c-tests.md) | [D · Independent verification](lane-d-verification.md) |
|---|---|---|---|---|
| W0 · Entry | Native inputs and build baseline | Existing planner, runner and coverage behavior | Lead 1.0 case and fixture inventory | Freeze expected cases, prove missing and duplicate results fail |
| W1 · Foundations | 2.0 native rebuild tracking | 1.4 ownership, graph and route schema | 1.1 Maps and fake MapLibre projects | Compare discovery, coverage, isolated Maps and stamp invalidation |
| W2 · First extractions | 2.1 geometry and package test command | 1.4 selection, result parsing and CI boundary gate | 1.2 runtime and control-state tests | Verify geometry isolation, cold and warm routes, injected boundary faults |
| W3 · Contracts | 2.2 frame contracts and ABI parity | Finish 1.4 routes, prototype 1.5 scheduler with fixtures | 1.3a subprocess fixtures, then 1.3b bindgen and SQLite | Check ABI, fixture freshness, complete 1.4 routing and scheduler harness |
| W4 · Execution | 2.3 layout, then 2.4 narrow engine consumer | 1.5 live scheduling and resource limits | 1.6 app fixtures, phase separation and two-app pilot | Verify solver, loaded binary, overlap, shared writers, cancellation and exclusive smoke |
| ✅ W5 · Services `97ba6bad` | 3.1a images and SVG | 3.1b typography after tooling handoff | 3.3 Android Core, video adapter and compatibility fixtures | Check service isolation, font lifetime, platform linkage, source and feed consumers |
| ✅ W6 · Rendering `294712b7` | 3.2 paint, GPU and software | 3.2 feature routing, package checks and coverage | 3.4 Maps and Web adapter boundaries | Check parity, optional features, OS paths, browser and device results |
| ✅ W7 · Activation `789a11a5` | Native and platform evidence | Final graph and unified policy diff | Consumer and fixture evidence | V1–V3 combined review, recovery drill and activation record |

### Release conditions and integration order

The order below applies to combining work. It does not sequence independent coding. The coordinator handles shared preparation separately from lane deliveries. Keep a project or crate and its ownership, build and coverage registration together in the same reversible change. Reconcile cross-lane changes in the coordinator's integration checkout before declaring a step complete.

| Wave | Order within the wave | Evidence required to close |
|---|---|---|
| W0 | Coordinator completes DX2.0 first. Then 1.0 in one inventory worktree with A/B inputs and D review. | Record the actual DX1.3 outcome, accepted base, gaps and owners. Reconcile test and asset inventory, cold and warm baseline, coverage and loss controls. No test moves yet. |
| W1 | B → A → C | Graph accepts new owners. A proves edit, deletion and feature invalidation. C demonstrates separate projects with forbidden sources absent. The DX1.3 runner is on main, and its results are advisory. |
| W2 | B → A → C | Ship geometry registration with the package and verified result parser. Prove geometry excludes the engine. Verify routes for all migrated owners. Keep 1.4 open for W3. |
| W3 | A → C → B | Map every moved fixture and packet consumer before closing 1.4. Exercise 1.5 only against synthetic jobs until routing is verified. No production scheduling switch. |
| W4 | A → B → C | C may test isolated app phases immediately. Wait for B's verified scheduler before parallel publishing trials. Recheck 1.5 with C's sample jobs. Require 1.6 isolation or documented serial publishing fallback. Close Stages 1 and 2. |
| W5 | Shared preparation → A → B → C | Before branching, verify the [font registration seam](../dx2.plan.md#31a--images), ownership of OS link directives and common frame/metrics interfaces on a shared base. Then extract the two services independently. Verify fonts across both and Android with and without playback. |
| W6 | A → B → C | B can develop against fixture graphs. Verify real package and feature coverage against A's extraction. C uses existing viewport contracts. Repeat changed Android, texture and browser checks on the combined tree. |
| W7 | Coordinator and D, V1 → V2 → V3 | All routes and mandatory platforms accounted for. Include policy edits before two complete green runs on the exact candidate. Activate only under [§6](../dx2.plan.md#6-prove-the-workflow-before-switching). |

**Registration travels with the change.** Before each integration slot B supplies a separable registration patch for each A or C delivery, including test, coverage, runner and feature entries. In W5 the coordinator supplies these instead. Apply and verify each patch with its owning change in that slot. B's later slot carries only remaining tooling and checks. If registration relies on missing infrastructure, integrate and verify that prerequisite first or hold the delivery. Avoid replaying an already applied patch.

**Hard prerequisites.** Inventory precedes migration. Native extraction requires verified rebuild tracking and package registration, independent of scheduler completion. Geometry precedes frame, frame precedes layout, and layout and borrowed service contracts precede service extraction. Establish the managed engine probe before switching backends. Both services must be verified before renderer extraction. Android uses the existing host hooks. If a new shared hook is needed, settle it on the common base first. If B still owns unfinished tooling or lacks the Rust assignment, defer the split and let A implement typography after images. D remains independent.

## Shared files

Reserve paths in the [wave record](../dx2-evidence.md#wave-record) before work begins. Each shared file has one writer during the wave. Others submit the required entries and verification cases to that writer. A lane can validate an isolated draft with proposed wiring in a disposable copy. Only the assigned writer delivers that wiring. No unregistered project or disabled gate may enter the combined revision.

| File or resource | Writer and handoff |
|---|---|
| Root Makefile, solution files, global MSBuild configuration, aggregate packaging, policy and shared trackers | Coordinator integrates contributions serially. In W7 B proposes the policy changes and the coordinator applies them. C supplies project entries, A native targets, B scheduling and selection, D evidence. |
| Validation manifest, graph, runner, coverage inventory, solution filters and tooling tests | B through W4 and again in W6. Coordinator owns registration in W5 while B extracts typography. Each owner supplies exact job keys and expected cases. |
| Cargo workspace, lockfile, façade manifest, shared exports, native build script, ABI and cross-service glue | Coordinator integrates A's native wiring. In W5 A owns image internals, B owns text internals. Neither edits the other's modules. Coordinate shared font and platform files before branching. |
| Managed production projects, test projects, friend lists and fixture assets | C owns assigned paths. In W4 A owns the new engine consumer and GPU friend entry. Coordinator handles any project file touched by more than one lane. |
| Expected results, device reservations and timings | D freezes expectations before seeing actual selection, reviews evidence and reserves hardware. Coordinator records D's verdict. D never approves its own implementation. |

## Worktrees and capacity

1. Inspect `git status --short --branch`, `git log -5 --oneline`, `git worktree list` and `make help`. Establish a clean verified main base. Preserve other sessions' work. The [helper](../../../Makefile#L298) branches from local main. Confirm each new HEAD equals the recorded base before starting. Never use an unmerged sibling branch as the next base.
2. Use one dedicated checkout per active implementation lane. W0 uses a single inventory checkout. Create only released worktrees. Example commands for separate launch points follow.

```sh
# W0 after the entry review
make worktree-add LANE=dx2-w0 BRANCH=dx/2-w0-inventory

# W1 only after the combined W0 revision is verified on main
make worktree-add LANE=dx2-w1-a BRANCH=dx/2-w1-a
make worktree-add LANE=dx2-w1-b BRANCH=dx/2-w1-b
make worktree-add LANE=dx2-w1-c BRANCH=dx/2-w1-c
```

3. Use the same naming convention for later waves. D can review source and prepare expected results concurrently. On a shared Mac allow up to three active implementation trees, fewer under load. Run D's builds in a free slot or on an isolated executor. Never run four full gates side by side. Keep the per-worktree lock and [managed cleanup](../rust-cleanup.md). No raw builds beside a gate. Reserve the entire host for performance measurements and reserve devices across worktrees.
4. Follow [current contribution gates](../../../AGENTS.md) and [repository integration rules](../../roadmap/lanes/README.md). Local focused feedback does not replace required gates. Serialize heavy checks and integration. Each step retains fresh review and its required proof. Verify the combined tree including conflict resolutions. A passing lane cannot substitute for combined validation. Before each landing obtain the required approval, refresh remaining branches against the new main base and reverify affected work. For W7 run V2 on the actual approved merge revision under the old gates. Follow the [activation sequence](../dx2.plan.md#switch-as-one-reviewed-change).
5. On a failure, keep the wave open. Independent work in the same wave may continue on unchanged contracts. If a shared input or base moves, reassess affected work, refresh its base and repeat invalidated checks. Record the blocker, owner and rollback point. Restore the prior safe route for a selection miss. Release no later wave on incomplete evidence.
6. Only the coordinator records the integrated revision, review, checks, release and next assignments in [progress](../progress.md), [checklist](../milestones/dx2.md) and [evidence](../dx2-evidence.md). Remove only an integrated, clean, finished worktree with `make worktree-remove LANE=<lane>` after verification. No merge, commit, push or branch deletion is authorized by this schedule.
