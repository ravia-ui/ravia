# DX-B · Change selection and execution

| | |
|---|---|
| **Status** | ⬜ Planned · no assigned worktree or verified revision |
| **Owned paths and work** | `tools/validation/{modules.json,changes.py,graph.py,planner.py,runner.py}` and associated tests |
| **Coordination** | A owns reporting. C owns test project changes. Request Make targets through the coordinator. |
| **References** | [Wave table](README.md) · [Plan](../dx1.plan.md) · [Checklist](../milestones/dx1.md) · [Evidence](../evidence.md) |

## 1. Wave queue and checklist

- [ ] **DX-W1 · DX1.2** Build the change inventory and downstream graph. Exercise direct main, renames, deleted owners, conditional imports, linked Android sources and unknown files. Preview must be read-only.
- [ ] **DX-W2 · DX1.3** Demonstrate LSP, compiler, portable, Web and Three routing. Capture per-suite outcomes. Show the difference between selecting consumers and merely building prerequisites.
- [ ] **DX-W3a/b · DX1.4** Add SQLite and Maps edges from C's inventories. Until each move is verified, select every remaining owner, including the original large suites.
- [ ] **DX-W4/5 · DX1.5–6** Update measured routes. Convert every discovered miss into a regression case and identify prior comparisons that must be repeated.

## 2. Handoff

| Checkpoint | Source revision | Evidence | Pending work |
|---|---|---|---|
| First assigned wave | — | — | Await authorization and predecessor checks |

## 3. Next lane prompt

```text
Read AGENTS.md, doc/build-improvement/progress.md, the DX1 wave table and this lane's checklist. Confirm the current assignment and authorized scope first.
Start with DX1.2 after the baseline. Draft the manifest and expected selections for an LSP test edit, an LSP product edit, a linked Android source and an unknown change. Show the reasons for required downstream checks and conservative fallback before enabling execution.
```
