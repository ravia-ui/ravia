# DX-A · Build and cache lifetime

| | |
|---|---|
| **Status** | ⬜ DX1.0 assigned to `.worktrees/lane-dx1-0` · no verified revision |
| **Owned paths and work** | `tools/validation/reporting.py`, cleanup helpers, reporting tests and baseline measurements |
| **Coordination** | Coordinate Make recipes and cleanup instructions with the coordinator. Keep the graph and test migrations with B and C. |
| **References** | [Wave table](README.md) · [Plan](../dx1.plan.md) · [Checklist](../milestones/dx1.md) · [Evidence](../evidence.md) |

## 1. Wave queue and checklist

- [ ] **DX-W0 · DX1.0** Agree with D on the benchmark inputs. Separate restore, format, analyzer, managed, Rust, coverage, per-sample publish, smoke and docs time. Identify child builds inside tests.
- [ ] **DX-W1 · DX1.1** Compare incremental managed compilation and clean verification. Own the [Rust cleanup contract](../rust-cleanup.md) across nested commands. Verify zero retained scratch, interruption recovery, safe path checks and sibling protection.
- [ ] **DX-W2 · DX1.3** Supply B with exact build, native mode and reuse conditions. Prove a feature switch, a missing generated binding and a clean checkout each rebuild what is required.
- [ ] **DX-W4 · DX1.5** Profile nested compilation with C. Compare the chosen split against the same edited input and cache state.

## 2. Handoff

| Checkpoint | Source revision | Evidence | Pending work |
|---|---|---|---|
| First assigned wave | — | — | Await authorization and predecessor checks |

## 3. Next lane prompt

```text
Read AGENTS.md, doc/build-improvement/progress.md, the DX1 wave table and this lane's checklist. Confirm the current assignment and authorized scope first.
Start with DX1.0 in its assigned worktree. Agree on the host and baseline with DX-D. Measure stage totals, nested builds, disk use and cleanup cost. Keep current gate semantics intact. Remove owned Rust scratch after every run.
```
