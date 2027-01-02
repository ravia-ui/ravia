# DX3 parallel lanes and waves

[Handoff](../progress.md) · [Plan](../dx3.plan.md) · [Checklist](../milestones/dx3.md) · [Measurements](../performance.md) · [Evidence](../dx3-evidence.md)

**Schedule of record, 2 January 2027.** W0–W4 verified; W5 (W5.1 + W5.2) combined on `main` (20/21 + 5 superseded confirmed, pre-existing `web.e2e` Run 2 flake open; commit/ref decisions pending). W6 awaits explicit release. The prior Integration optimization is recorded under W6. A, B and C can work concurrently within a released wave. D independently evaluates the combined result. A smaller team can serialize the assignments.

| Wave | A | B | C | D checks | Coordinator combination order |
|---|---|---|---|---|---|
| W3 · Foundation | Packet, metrics and rendering contracts | Runtime state, input and ownership | Platform capabilities and host adapters | ABI parity, allocation, forbidden dependencies and matching test results | Shared contract decisions and zero-match fix → A → B → C |
| W4 · Features | DataGrid first, then TreeView, Navigation, RichText | Video F1/F3 first, then F2/F4/F5, Audio and Camera | Maps, MapLibre, Billing, WebView and Push | Actual cases, omitted consumers, lean graphs, compatibility and idle behavior | Shared fixture assignments → A → B → C |
| W5.1 · One engine | Rust composition and independent GPU producer contract | Managed software policy, host, CLI and direct creation | Source, Prebuilt, packages, migration and linking | Old-to-new assertions, Cargo graph, ABI, loaded bytes and compatibility | Freeze contract → A + B + C with shared registrations → D checks combined inputs |
| W5.2 · Incremental | Managed no-op, generators, Audio and Camera startup | Developer cache, stamps, crate rebuilds and desktop AOT reuse | App staging, sample assets, static relink and package isolation | Separate commands, actual compiles, executed cases, corruption, cleanup and gate isolation | Agree on identities → A + B + C → D → one W5 integration |
| W6 · Execution | CI file isolation, lint, formatting and barriers | Bounded groups, reservations, fallback | Pack traversal, Android probes, AOT and feeds | Exact results, safe writes, memory, overlap and speed | A and C isolation → B opt-in → qualifying groups only |
| W7 · Acceptance | Architecture and native evidence | Routes and performance | Application and platform evidence | Independent gap and recovery assessment | Coordinator reconciles combined obligations and records verdict |

Combination order applies to shared changes. Independent work may start after the wave handoff. No lane waits for another lane’s test suite just because its product depends on that lane’s project.

## W5 handoff

1. W4 leaves the current matrix active. Freeze the [W5 contract](../dx3.plan.md#unified-engine) and the [existing evidence](../performance.md#native-build-overlap). D records retained consumers, retired assertions and expected producers independently.
2. W5.1 A, B and C work in parallel. C owns the property wiring and NuGet migration. B owns managed switch consumption. A owns the Three adapter, crate tests and shared-device lifecycle tests. The coordinator owns both Make allowlists, planner and boundary changes alongside packaging. D checks the [isolated renderer routes](../dx3.plan.md#renderer-checks), actual Cargo dependencies and façade consumers. Keep existing gates active until replacement proof is in place.
3. Give W5.2 lanes the same combined W5.1 patch and tree identity, including new files. Confirm the graph, behavior and artifact contract with D first. Freeze [cache scope, invalidation and storage](../dx3.plan.md#developer-cache) using the [W4 build costs](../performance.md#w4-focused-build-costs). The coordinator owns Make, cleanup entry points and policy changes. B owns storage and stamps. A and C can work concurrently against that contract. D checks both miss and hit paths independently, including bypass from nested validation commands. Reconcile shared outputs before relying on lane proof.
4. W5.1 is an internal handoff. No intervening full run, commit or baseline advance. After W5.2, review the combined candidate, obtain approval and run the full product contract once. Roll back dependent reuse before reversing the migration if needed.

## One owner per change

- Before dispatch, record base SHA, live verified ref, intervening changes, responsibility, affected contracts, source and fixture paths, proposed checks, shared writers, devices and rollback in the [wave record](../dx3-evidence.md#wave-record). D records expected outcomes before seeing new results. Classify the full intervening diff. W3 verified `28392d39`. Determine the applicable run from the live combined delta.
- The coordinator owns solution and filter files, root build files, shared project files and friends, manifest, common coverage and selection registrations, packaging entry points and trackers. Reserve individual implementation paths explicitly. W3 A owns packet definitions and B owns state. W4 B owns playback paths across runtime and adapters. Assign each mixed test file to one lane. W6 B owns scheduler internals.
- Each owner supplies complete production, tests and registration together. The shared writer supplies a temporary combined registration patch for lane checks where needed. Record its hash. If integration changes it, reassess dependent evidence. No unregistered project, duplicate migration or disabled guard between slots.
- Use one checkout per active implementation lane from the common main revision. Preserve unrelated worktrees. Limit concurrent implementation trees to three on the shared Mac and reduce under load. One managed gate per tree, no raw builds beside it. Reserve devices and quiet-host work exclusively. Use [managed cleanup](../rust-cleanup.md).

## Integration contract

[AGENTS.md](../../../AGENTS.md) governs. This table assigns ownership of checks. It adds no benchmark or extra verification pass.

| When | Who and what |
|---|---|
| Edit | Owner uses `make quick BASE=<task-base>` or the focused project/crate. Confirm the intended cases executed |
| Task or lane | Inspect `make affected-plan BASE=<task-base>`. Use `make affected` on proven reduced routes. For full escalation or runtime Option A use quick, owner suites, boundaries and validation self-tests when tooling changed. Run `make check-boundaries` at lane completion and `make baseline-test` after validation tooling edits, counting checks already satisfied on those inputs. Record outstanding obligations. No lane full run except the documented AGENTS.md exceptions |
| Review | D checks scope, exact cases, dependencies, hashes, environment and logs. A missing assertion, changed input or inconsistent result can justify targeted proof by the owner. Review adds no automatic rebuild or rerun. Finish fresh-context review and fixes before seeking approval |
| Combined candidate | Coordinator combines on main without committing, includes conflict resolutions and pending changes since the live verified ref, checks ignored files and records all-file tree hashes before and after each gate. Obtain approval before the final run and commit. Freeze files during the run |
| Product wave or doubt | One full unkept combined run with `make ci` and applicable extras before commit. Review time and prior lane results never substitute for this run |
| Eligible wave with no product change | One smaller run of `make ci`, `make baseline-test` and checks whose inputs changed. Name each omission and reason. Keep outstanding checks open and the verified ref unchanged. Carry obligations forward explicitly |
| Fix | Follow *Keep passed results*. Record affected inputs, trees, first failures and fixes. Rerun only failed or invalidated checks. D confirms any list shorter than the planner’s with reasons. An unexplained failure stays open |
| Handoff | Compare the approved commit with tested files. Check records-only differences as selected. Report partial verification explicitly. Archive logs before cleanup. Advance the ref only after complete verification, approval and atomic comparison. A release always requires the full unkept run on the committed candidate |

Hold an affected route on missed edges, restore broad checks or serial scheduling and reverify the repair. Release later work only with documented prior outcomes, named residual obligations, D's verdict and coordinator authorization. A smaller run cannot certify omitted checks. Never infer approval to commit, merge, push, remove worktrees or advance the ref.
