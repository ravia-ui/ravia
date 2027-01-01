# DX3 parallel lanes and waves

[Plan](../dx3.plan.md) · [Checklist](../milestones/dx3.md) · [Evidence](../dx3-evidence.md) · [Handoff](../progress.md)

**Schedule of record.** W0 is on `main` at `371da5fa`. W1 is complete on `main` at `7b8f3758` (`refs/ravia/verified-integration`; Step 1 at `83728a24`, [W1 results](../dx3-evidence.md#w1-results), Verifier D **`ready-to-commit`**, W1 lane worktrees removed). Pre-W2 Tier 1 + Tier 2 validation speedups (including both W1 hygiene follow-ups) landed on `main` at `43b8e422` (targeted live verification passed; *not fully verified* until W2's full wave run). **W2 is released** with verified ref `7b8f3758` and task base `43b8e422` (or the clean `main` HEAD after the W2-release docs commit). W3–W5 remain pending. A, B and C may work concurrently within one released wave. D verifies independently. The coordinator combines the work. On a smaller team serialize assignments, preserving independent review. Agent concurrency and test-process concurrency are separate decisions.

```text
W0 inventory + guard proof
          ↓
W1 A Three and assets  │ B app tests         │ C Android adapters
          ↓ combined verification
W2 A integration jobs  │ B general tests     │ C Video policy
          ↓ combined verification
W3 A native routes     │ B managed selection │ C app and adapter proofs
          ↓ combined verification
W4 A process isolation │ B scheduler policy  │ C actual workload trials
          ↓ combined verification
W5 combined parity, rollback, review and closeout

D freezes expectations before each trial and reviews the combined result.
```

## Before the W1 lanes start

The coordinator narrows two planner triggers in one small change, because every later wave pays for them. The same change lets an edit of C# files under `tests/` select the [self-tests that read them](../dx3-w0-ledger.md#decisions-needed). D freezes the expected plans first. The change is verified by `make baseline-test`, `make check-boundaries`, D's cases and a review. The other W0 results [listed in the evidence](../dx3-evidence.md#reruns-after-the-fixes) are kept, and the lanes may then start. Details are in [plan §7](../dx3.plan.md#7-dx33--select-affected-behavior).

## Assignments and handoffs

| Wave | A | B | C | D and release condition |
|---|---|---|---|---|
| W0 · DX3.0 | Map Rust assets and subprocess/fixture reads | Implement exact guards and inventory controls in one tooling checkout | Map test cases, all four seek paths, public Video surface and both Android feed histories | Freeze W0 ledger before migration. Reproduce debt and reject added/replaced edges. Coordinator assigns every source, shared path and output |
| W1 · DX3.2, 3.4 | Own Three suite, M10 scenarios and all neutral asset moves, including M3b clip staging if shared | Remove five general test sample references. Own M2a2, M14, M15, M16 and M16.Web scenarios | Change five source adapters and optional packing. Run Core, adapter and old-feed probes | Prove closure and asset invalidation, no FE-06/07, lean graphs and feed parity. Order A → B → C |
| W2 · DX3.1, 3.4, 3.5 | Classify integration tests and isolate nested builds, declare fixture permissions | Migrate remaining general tests, including portable Video cases, friends and registration inputs | Extract compatible playback policy using existing hooks. Own new lifecycle test sources only | Verify case and product-line parity, no FE-01, stable Video ABI and behavior. Apply the documented §6 deferral only for incompatible moves. Order A → B → C |
| W3 · DX3.3 | Native package proof, overlay consumers and negative controls | Classifier, planner, runner status and control consumer selection | App/adapter/Video probes and route-specific expected behavior | Require exact planned and executed scope, broken/restored pairs and mixed edits. Order B infrastructure → A → C → B final routes |
| W4 · DX3.5 | Own job declarations, reservations, process trees, cancellation and write monitoring | Own schedule construction, runner switch and eligibility, initially disabled | Supply realistic group inputs, serial references and run isolated trial harness | D freezes thresholds and observes the combined trials. Order A → B disabled → C trials → B proven groups only. Repeat checks after enabling |
| W5 · DX3.6 | Reconcile feature and artifact evidence | Reconcile all affected routes and report status | Reconcile suite, sample, Android and compatibility records | D performs final comparison and recovery drill. Coordinator runs serial integration gates and records verdict and outstanding work |

**Integration order applies to combining work.** A lane can begin design and fixture work independently. Three within-wave dependencies need an explicit handoff.

- W1 A supplies stable logical asset names and hashes to B before retiring old paths. Move any change affecting both owners in a single combined slot. C secures the previous feed and reserves Android hardware before packaging.
- W2 B freezes destination projects, namespaces and test helpers with C first. C may use a disposable copy of the proposed wiring. Only B migrates existing tests. C supplies new cases against the agreed names. A owns `tests/Ravia.Integration.Tests/`, including any additions proposed by B.
- W3 B supplies the route schema first. A and C supply route records and separate fixture modules. W4 C may prepare serial measurements and synthetic jobs early. No promotion evidence counts until the combined A+B candidate is frozen and rerun.

## Single writers

| Files or resources | Writer |
|---|---|
| Root Makefile, solution and filters, shared MSBuild props/targets, shared friend lists, aggregate pack scripts and handoff documents | Coordinator. Lane owners provide exact additions, removals and validation expectations |
| `modules.json`, exact exception inventory, shared acceptance registry, coverage registration and fixed inventory expectations | B in W0/W3/W4, coordinator in W1/W2/W5 and for the planner change before W1. Delegate separate test files by path before work starts |
| W1 original `Ravia.Tests.csproj` and general cases, W2 residual suite and new feature projects | B. A supplies neutral fixture paths, C supplies Android or playback cases. Shared project changes follow the owner |
| W3–W4 Python modules | A owns native-specific fixtures and W4 process/resource modules. B owns shared routing, scheduling and runner modules. C owns scenario-specific fixtures. Reserve exact paths in the ledger |
| Expectations, resources and verdict | D uses independent evidence in a separate directory. Coordinator alone edits shared status and evidence documents. D cannot approve work D authored |

Every change travels with its registration. Supply a separate patch per lane for shared files. Before lane checks the assigned writer supplies the complete temporary registration patch for that delivery. Apply it in the lane’s isolated validation copy and record its hash with the results. The writer reconciles and verifies the patches in the corresponding slot. Any changed patch invalidates the dependent results and requires fresh affected checks. Do not land a project without its checks or disable a guard between slots. If a patch depends on another unverified slot, hold both until jointly testable.

## Integration contract

1. Inspect `git status --short --branch`, `git log -5 --oneline`, `git worktree list`, `git show-ref refs/ravia/verified-integration` and `make help`. Record the verified ref and exact task base separately. Review every intervening change. Start only from a clean common main revision with verified prerequisites. Preserve other sessions. Never branch off an unmerged sibling.
2. Use one checkout per active implementation lane. Example after W0 release, `make worktree-add LANE=dx3-w1-a BRANCH=dx/3-w1-a`. Confirm each HEAD matches the assigned SHA. Limit concurrent implementation trees to three on the shared Mac and reduce under load. Run D builds in a free slot. Keep one managed gate per tree. No raw builds beside a gate. Reserve devices and the entire machine for performance trials. Use the existing [cleanup contract](../rust-cleanup.md).
3. Each lane submits its base, scope, files, registration patch, dependency diff, focused results, `make affected-plan BASE=<task-base>`, actual affected results or, where the plan is full or Option A applies, the reduced lane checks under [AGENTS.md](../../../AGENTS.md), obligations, rollback and review. For validation tooling run `make baseline-test` separately. Private runtime, shared, uncertain and unowned changes still require full CI. The run on `main` in step 5 provides it, once for all lanes.
4. Coordinator combines slots serially on `main`, without committing, and recomputes the complete delta including conflict resolutions against the live verified ref. Refresh and recheck if main, contract, inputs or baseline moved. Require independent fresh-context review and no open blocking finding.
5. After the review, its changes and the user's approval, run full serial `make ci` and all applicable extras there, under *Full run once per wave* in [AGENTS.md](../../../AGENTS.md). D compares the actual checks and artifacts against the expectations frozen before the results. Then commit, and compare the tree of the commit with the tested one. Use the [gate matrix](../dx3-evidence.md#gate-matrix). Branch results cannot certify a different combined tree. A full result of the identical tree may be reused, and passed results are kept after a fix, both under the conditions in AGENTS.md. Each wave gets one full run without kept results. Record command, exit, duration, log, artifact identities, residual output and review. Only the coordinator may advance the verified ref, after the commit, with the existing atomic compare-and-swap after approval. Replan on disagreement. Never reseed DX2.
6. On failure stop release and baseline advancement. Restore broad checks or serial scheduling for the uncertain path, correct the cause and repeat the failed and invalidated checks, not the whole run, under *Keep passed results* in AGENTS.md. For a missed edge review changes since the last trustworthy baseline. Roll back a migration together with its tests and registration. Keep unaffected same-wave work going on stable contracts. A later wave requires the prior combined exit, evidence, D verdict and coordinator release.
7. Update [checklist](../milestones/dx3.md), [evidence](../dx3-evidence.md) and [handoff](../progress.md). Archive results before `make clean-temp`. Explicit user approval is required for commits, merges, pushes, worktree removal and verified-ref advancement. This schedule authorizes none of them.
