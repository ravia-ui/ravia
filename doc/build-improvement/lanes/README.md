# DX1 lane playbook

[Progress](../progress.md) · [Roadmap](../roadmap.md) · [Slice checklist](../milestones/dx1.md) · [Implementation plan](../dx1.plan.md)

**Status** · ✅ DX-W1 complete at `16f15bb4` · [evidence](../evidence.md#dx-w1-main-review) · DX-W2 is ready and awaits authorization.

## 1. Before launching a wave

The coordinator checks the live Git state, reads the [product lane schedule](../../roadmap/lanes/README.md) and identifies conflicts on shared files. Agree on a base SHA, checkpoint, owners and expected evidence. Select only lanes needed for that wave. One developer may complete them sequentially.

These lane IDs are specific to DX1. They do not reserve product lanes A–H, their worktrees, devices or build servers.

### 1.1 Ownership

| Lane | Owns | Handoff |
|---|---|---|
| [DX-A · Build](lane-a-build.md) | Stage timings, reusable outputs, cleanup and native configuration isolation | Comparable measurements and build flags for B and D |
| [DX-B · Selection](lane-b-selection.md) | Change collection, graph, manifest and runner | Explainable plan, check inventory and runner results |
| [DX-C · Tests](lane-c-tests.md) | Scoped solutions, test boundaries, fixture migration and dependency removal | Old-to-new case inventory and routing changes for B and D |
| [DX-D · Verification](lane-d-verification.md) | Independent comparison cases, report completeness, activation and rollback evidence | Recommendation with unresolved risks for the coordinator |
| Coordinator | Shared integration edits, gate scheduling, policy, revision evidence and tracker updates | A verified revision or an explicit blocker |

### 1.2 Shared paths

The coordinator owns `Makefile`, `RaviaUi.slnx`, root build files, policy documents and the shared DX1 trackers. Delegate one file to one named owner in a serial window or integrate lane proposals centrally. DX-B alone edits the module manifest. DX-C submits dependency changes and DX-D checks the result independently. Lane owners update only their own status pages during parallel work.

### 1.3 Release conditions

A wave can start after its predecessors have recorded evidence and the requested work is authorized. A lane can hand off a reviewed change while the wave remains open. Tick a wave only after the joined revision, required gates and evidence are recorded. Keep partial or uncommitted work 🟡. An empty cell marked — means no lane assignment.

## 1.4 Live parallel wave roadmap

| Wave | Status | DX-A | DX-B | DX-C | DX-D | Serial checkpoint |
|---|---|---|---|---|---|---|
| DX-W0 | ✅ `0c089e3e` | [Baseline recorded](../../benchmarks/validation-baseline.md) | — | — | [CI and docs passed](../evidence.md#dx10-main-review), F16 separate | Signed off, budgets accepted |
| DX-W1 | ✅ `16f15bb4` | DX1.1 per-run cleanup | DX1.2 preview | — | [Reviews and gates](../evidence.md#dx-w1-main-review) | Approved and committed |
| DX-W2 | ⬜ Ready, not authorized | Runner settings | DX1.3 pilot | — | Start comparisons | Demonstrate a scoped language server edit |
| DX-W3a | ⬜ Waiting | — | SQLite edges | DX1.4a SQLite | Inventory and coverage | Verify preserved cases and savings |
| DX-W3b | ⬜ Waiting | — | Maps edges | DX1.4b Maps | Inventory and coverage | Verify native and Web consumers |
| DX-W4 | ⬜ Waiting | Profile bottleneck | Update edges | DX1.5 split | Check isolation | Accept measured improvement |
| DX-W5 | ⬜ Waiting | — | Repair routing if needed | Verify migrated cases | DX1.6 comparisons | Accept evidence or reopen failed slice |
| DX-W6 | ⬜ Waiting | — | — | — | DX1.7 rollout audit | Coordinator activates policy once verified |

## 2. One worktree per step

Use **nine short-lived worktrees for eight slices**. SQLite and Maps each get their own branch, integration and final review. A lane is an area of responsibility. The worktree belongs to the step, with one writer at a time. Create it when the step is ready. Remove it after verified integration.

| Step | Make `LANE` | Branch | Start from reviewed main containing | Worktree / main review |
|---|---|---|---|---|
| DX1.0 | `dx1-0` | `dx/1-0-baseline` | Roadmap commit `8d5cb0f3` | ✅ Worktree removed, branch kept · `6f8fd25a` merged onto `43b2accf` as `0c089e3e` · signed off, F16 separate |
| DX1.1 | `dx1-1` | `dx/1-1-cleanup` | DX1.0 | ✅ Worktree removed, branch kept · reviewed on main, committed as `52cdf27b` |
| DX1.2 | `dx1-2` | `dx/1-2-selector` | DX1.0 | ✅ Worktree removed, branch kept · reviewed on main, committed as `16f15bb4` |
| DX1.3 | `dx1-3` | `dx/1-3-runner` | DX1.1 and DX1.2 | ⬜ / — |
| DX1.4a | `dx1-4a` | `dx/1-4a-sqlite` | DX1.3 | ⬜ / — |
| DX1.4b | `dx1-4b` | `dx/1-4b-maps` | DX1.4a | ⬜ / — |
| DX1.5 | `dx1-5` | `dx/1-5-isolation` | DX1.4b | ⬜ / — |
| DX1.6 | `dx1-6` | `dx/1-6-verification` | DX1.5 | ⬜ / — |
| DX1.7 | `dx1-7` | `dx/1-7-policy` | DX1.6 | ⬜ / — |

The [existing helpers](../../../Makefile) create `.worktrees/lane-<LANE>` from local `main`. Supply the branch explicitly. Use the same ID at retirement. Record the base, step tip, final main SHA, review result and removal in the row or linked evidence. Do not copy uncommitted changes from the root into the worktree.

### Example lifecycle for DX1.0

These are future operator commands. Run each stage separately when its preconditions hold.

1. **Start.** Confirm the plan is committed on main, verify the approved base SHA and check worktree and branch names are free. If the step already exists, locate its owner and resume it.

   ```sh
   make worktree-list
   make worktree-add LANE=dx1-0 BRANCH=dx/1-0-baseline
   ```

2. **Develop.** Work inside `.worktrees/lane-dx1-0`. Use the recorded base for impact selection, follow current validation rules and [clean run-owned Rust artifacts](../rust-cleanup.md). Hand off the reviewed step commit and evidence. Keep the worktree available for fixes.
3. **Land one step.** Follow the [product lane operator gate](../../roadmap/lanes/README.md#4-serial-merge-gate-run-one-completed-lane-at-a-time-on-main). Ask the user whether it is safe to proceed and wait for confirmation. Verify the root is on main and free of unrelated pending edits. If main advanced, incorporate the reviewed main changes in the step branch, resolve conflicts and recheck the revised scope before landing. With the required landing approval, the coordinator runs `git merge --no-ff dx/1-0-baseline` from main.
4. **Final review on main.** Review the actual integrated diff against the pre-merge main SHA, including conflict resolutions. Fix findings, repeat review of changed areas and verify the final revision under §3. If review or gates fail, leave the step open and block dependent steps. Record evidence before retirement.
5. **Retire.** Verify the step tip is merged, all workers have stopped, no local work remains and cleanup is complete. From the root run `make worktree-remove LANE=dx1-0`. Delete the merged branch with `git branch -d dx/1-0-baseline` only when authorized. Never force removal.

### Independent work

- Only DX1.1 and DX1.2 are initially eligible to overlap. Start them from the same reviewed DX1.0 base if working in parallel. Land them one at a time, with a separate final review on main for each. The second must reconcile the first before landing. Do not batch both into one merge. **Exception, 2026-12-27:** the user asked for both slices on main together, uncommitted, for one final review.
- Share the measurement machine serially. Record competing workload if a timing is affected. Do not mix those results with uncontended samples.
- Keep reviewers read-only. Report the exact source state, changed paths, tests, skips, pending gates, unresolved findings and required shared edits at handoff.
- Preserve the existing repository's integration approval process. Do not merge, push or remove worktrees owned by others.

## 3. Serial integration and handoff

Through DX1.7, apply all current gates. After the verified switch, validate each task with affected checks and recompute the full integrated scope at the coordinator's revision. Run full CI once plus applicable additional gates. Rerun failures and invalidate stale results. A missing required check keeps the revision pending.

Record the revision, commands and evidence in the [milestone](../milestones/dx1.md). Update this table, the [roadmap](../roadmap.md), [progress](../progress.md) and relevant lane pages together. Keep the five newest session summaries. Preserve historical decisions and finding IDs.

**Baseline of the selection preview.** On a branch, `make affected-plan` compares with the merge base. On main it needs `BASE=<commit>` or a recorded verified revision, and otherwise asks for full validation. After a revision passes, the coordinator can record it with `git update-ref refs/ravia/verified-integration <sha>`. DX1.7 decides when that becomes routine.
