# DX-D · Evidence and rollout

| | |
|---|---|
| **Status** | 🟡 DX1.0 controls · shared measurement record with DX-A |
| **Owned paths and work** | Independent scenario inventory, comparison records, coverage completeness checks and rollout recommendations |
| **Coordination** | Do not change the selector to fit a comparison. Send failures to B, fixture gaps to C and cache issues to A. The coordinator owns policy changes. |
| **References** | [Wave table](README.md) · [Plan](../dx1.plan.md) · [Checklist](../milestones/dx1.md) · [Evidence](../evidence.md) |

## 1. Wave queue and checklist

- [x] **DX-W0 · DX1.0** Agree on scenario inputs, controls and repeat counts with A. Identify the existing gates for each case independently of the proposed manifest.
- [ ] **DX-W1/2 · DX1.1–3** Review fallback rules and start matched comparisons. Verify fresh reports, correct native modes and nonzero executed cases. Check [cleanup outcomes](../rust-cleanup.md) for failure and interruption, including a live sibling worktree.
- [ ] **DX-W3/4 · DX1.4–5** Reconcile moved tests, assertions, coverage and expected reports. Reject missing suites even when the merged percentage is green.
- [ ] **DX-W5 · DX1.6** Complete the comparison register and all eight negative controls. Publish unexplained misses, timing deltas, fallback frequency and a readiness recommendation.
- [ ] **DX-W6 · DX1.7** Witness rollback and the coordinator's integration run. Check task and integration rules agree across all workflow instructions. Reconcile all step branches with their main review records and worktree retirement status.

## 2. Handoff

| Checkpoint | Source revision | Evidence | Pending work |
|---|---|---|---|
| DX-W0 | Worktree changes on `8d5cb0f3` | [CI passed](../../benchmarks/validation-baseline.md#direct-ci-recheck) · [AOT open](../../benchmarks/validation-baseline.md#desktop-nativeaot-after-the-host-change) | Confirm main is safe with the user before landing. Final review and integration evidence pending. |

## 3. Next lane prompt

```text
Read AGENTS.md, doc/build-improvement/progress.md, the DX1 wave table and this lane's checklist. Confirm the current assignment and authorized scope first.
Start with the evidence template. Define expected checks independently of the selector. Compare matching source states and distinguish routing misses from environment failures. Keep policy activation pending until all blocking cases and gate reports are accounted for.
```
