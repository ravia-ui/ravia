# DX-A · Build and cache lifetime

| | |
|---|---|
| **Status** | 🟡 DX1.0 under review on local main |
| **Owned paths and work** | `tools/validation/reporting.py`, cleanup helpers, reporting tests and baseline measurements |
| **Coordination** | Coordinate Make recipes and cleanup instructions with the coordinator. Keep the graph and test migrations with B and C. |
| **References** | [Wave table](README.md) · [Plan](../dx1.plan.md) · [Checklist](../milestones/dx1.md) · [Evidence](../evidence.md) |

## 1. Wave queue and checklist

- [x] **DX-W0 · DX1.0** Record agreed inputs, stage times, child builds, and unavailable splits in the [baseline](../../benchmarks/validation-baseline.md). Restore and analyzers share build commands. Standalone publish, smoke and docs timings remain unmeasured.
- [ ] **DX-W1 · DX1.1** Compare incremental managed compilation and clean verification. Own the [Rust cleanup contract](../rust-cleanup.md) across nested commands. Verify zero retained scratch, interruption recovery, safe path checks and sibling protection.
- [ ] **DX-W2 · DX1.3** Supply B with exact build, native mode and reuse conditions. Prove a feature switch, a missing generated binding and a clean checkout each rebuild what is required.
- [ ] **DX-W4 · DX1.5** Profile nested compilation with C. Compare the chosen split against the same edited input and cache state.

## 2. Handoff

| Checkpoint | Source revision | Evidence | Pending work |
|---|---|---|---|
| DX-W0 | `43b2accf` → `0c089e3e` | [Main review](../evidence.md#dx10-main-review) | Review gate results and budgets. Keep the worktree until sign-off. |

## 3. Next lane prompt

```text
Read AGENTS.md, doc/build-improvement/progress.md, the DX1 wave table and this lane's checklist. Confirm the current assignment and authorized scope first.
Review the DX1.0 integration on main at 0c089e3e. Review the host fixes and latest CI and AOT evidence with DX-D. Keep current gate semantics intact. Remove owned Rust scratch after every run.
```
