# DX-A · Build and cache lifetime

| | |
|---|---|
| **Status** | ✅ DX1.0 and DX1.1 complete · next is DX1.3 support |
| **Owned paths and work** | `tools/validation/{reporting,cleanup}.py`, reporting tests and baseline measurements |
| **Coordination** | Coordinate Make recipes and cleanup instructions with the coordinator. Keep the graph and test migrations with B and C. |
| **References** | [Wave table](README.md) · [Plan](../dx1.plan.md) · [Checklist](../milestones/dx1.md) · [Evidence](../evidence.md) |

## 1. Wave queue and checklist

- [x] **DX-W0 · DX1.0** Record agreed inputs, stage times, child builds, and unavailable splits in the [baseline](../../benchmarks/validation-baseline.md). Restore and analyzers share build commands. Standalone publish, smoke and docs timings remain unmeasured.
- [x] **DX-W1 · DX1.1** Compare incremental managed compilation and clean verification. Own the [Rust cleanup contract](../rust-cleanup.md) across nested commands. Verify zero retained scratch, interruption recovery, safe path checks and sibling protection.
- [ ] **DX-W2 · DX1.3** Supply B with exact build, native mode and reuse conditions. Prove a feature switch, a missing generated binding and a clean checkout each rebuild what is required.
- [ ] **DX-W4 · DX1.5** Profile nested compilation with C. Compare the chosen split against the same edited input and cache state.

## 2. Handoff

| Checkpoint | Source revision | Evidence | Pending work |
|---|---|---|---|
| DX-W0 | `43b2accf` → `0c089e3e` | [Main review](../evidence.md#dx10-main-review) | Signed off |
| DX-W1 · DX1.1 | `52cdf27b` | [Design](../dx1-1.plan.md) · [Reviews and gates](../evidence.md#dx-w1-main-review) | Signed off |

## 3. Next lane prompt

```text
Read AGENTS.md, doc/build-improvement/progress.md, the DX1 wave table and this lane's checklist. Confirm the current assignment and authorized scope first.
DX1.1 is complete. When DX1.3 is authorized, supply DX-B with the build, native mode and reuse conditions for each suite. Every gate compiles the engine from cold and removes it. make build* keeps its output in artifacts/rust-kept.
```
