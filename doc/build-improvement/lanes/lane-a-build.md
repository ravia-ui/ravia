# DX-A · Build and cache lifetime

| | |
|---|---|
| **Status** | 🟡 DX1.0 active in `.worktrees/lane-dx1-0` · no verified revision |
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
| DX-W0 | Worktree changes on `8d5cb0f3` | [CI passed](../../benchmarks/validation-baseline.md#direct-ci-recheck) · [AOT open](../../benchmarks/validation-baseline.md#desktop-nativeaot-after-the-host-change) | Confirm main is safe with the user before landing. Final review and integration evidence pending. |

## 3. Next lane prompt

```text
Read AGENTS.md, doc/build-improvement/progress.md, the DX1 wave table and this lane's checklist. Confirm the current assignment and authorized scope first.
Resume DX1.0 in its assigned worktree. Review the host fixes and latest CI and AOT evidence with DX-D. Keep current gate semantics intact. Remove owned Rust scratch after every run.
```
