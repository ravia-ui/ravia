# DX2 ownership and integration

[Next step](../progress.md) · [Target diagrams](../dx2-architecture.md) · [Detailed plan](../dx2.plan.md) · [Checklist](../milestones/dx2.md) · [Evidence](../dx2-evidence.md)

## 1. Who owns each step

These are responsibilities. One contributor can perform them sequentially. There is no active DX2 worktree. Do not start implementation before the DX1.3 session ends.

| Step | Lead | Review and shared edits | Release condition |
|---|---|---|---|
| DX2.0 | Coordinator | Reconcile with DX1.3 owner | Accepted inputs and outstanding work recorded |
| 1.0–1.3 | [C · Test ownership](lane-c-tests.md) | [B · Routing](lane-b-selection.md) registers suites, [D · Verification](lane-d-verification.md) compares coverage | Each group works independently, with all cases accounted for |
| 1.4 | B | [A · Build](lane-a-build.md) checks native modes and fixtures | Required checks run and unjustified prerequisite or sibling tests fail the selection audit |
| 1.5 | B | A verifies resource isolation, C supplies cases, D compares serial and concurrent reports | Overlap, exclusion and failure handling proven |
| 1.6 | A | B schedules app phases, C owns fixtures, D checks full sample coverage and timing | Publish isolation or serial fallback, exclusive smoke |
| 2.0–2.4 | A | B covers new Cargo edges, C owns consumer tests, D checks ABI | Standalone libraries, rebuilt engine, real consumers |
| 3.1–3.2 | A | D checks features, graphics and resource budgets | Independent services and unchanged native distribution |
| 3.3–3.4 | C with platform owners | A verifies packaging, B covers conditional paths | Source-only Android isolation, existing consumer compatibility and Web parity |
| Activation | D and coordinator | All owners validate rules and fallback | [Activation evidence](../dx2-evidence.md#5-activation-and-recovery) complete |

A single owner edits shared Make recipes, manifest, solution and cross-project references per step. Sequence moves that touch the same assemblies. Prepare independent inventories and comparison inputs in parallel if useful. Serialize integration and performance measurements. Do not queue later DX1 work.

## 2. One worktree per step

Inspect branches, uncommitted changes and existing worktrees first. Use the reviewed main base and the [repository helpers](../../../Makefile). Create only the next step when ready. Example for the inventory after entry reconciliation and implementation authorization:

```sh
make worktree-list
make worktree-add LANE=dx2-1-0 BRANCH=dx/2-1-0-inventory
```

Record the base, owner and scope. If main lacks agreed inputs, reconcile those first. Never copy other agents' pending work. Reserve shared files before edits. Keep the existing per-worktree lock and [output cleanup](../rust-cleanup.md). Do not run raw builds beside a gate. Keep comparison inputs disposable and independent.

## 3. Integration and handoff

Follow [current contribution rules](../../../AGENTS.md) and [the integration process](../../roadmap/lanes/README.md). Validate the final combined change, including conflict resolutions. Obtain fresh review and record the precise revision and gate results. No deployment, commit, push or branch deletion is authorized by this plan.

Keep a failed step open. Restore full checks on any missed edge. When integration and cleanup are verified, remove only the finished step's worktree using `make worktree-remove LANE=<step>`. Update [progress](../progress.md), [checklist](../milestones/dx2.md) and [evidence](../dx2-evidence.md) together. The old DX1 queue has no further assignments.
