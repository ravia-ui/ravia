# DX-C · Test and module isolation

| | |
|---|---|
| **Status** | ⬜ Planned · no assigned worktree or verified revision |
| **Owned paths and work** | Scoped test projects, their fixtures, new solutions and the migration inventory |
| **Coordination** | Reserve edits to existing shared test projects and friend assemblies with the coordinator. B owns routing. Preserve production APIs. |
| **References** | [Wave table](README.md) · [Plan](../dx1.plan.md) · [Checklist](../milestones/dx1.md) · [Evidence](../evidence.md) |

## 1. Wave queue and checklist

- [ ] **DX-W3a · DX1.4a** Inventory [SQLite generator tests](../../../tests/Ravia.Tests/LaneDW4cSqliteGeneratorTests.cs) and [database tests](../../../tests/Ravia.Tests/LaneDW4cSqliteTests.cs). Keep the combined allocation and host test intact. Preserve analyzer loading, generated rows, internals access and native asset selection.
- [ ] **DX-W3b · DX1.4b** Inventory M5c suites and Web map consumers. Separate geography from renderer and browser integration. Verify shared CLI, package and viewport cases remain selected.
- [ ] **DX-W4 · DX1.5** Select the next group by measured cost. Candidates include MSBuild subprocesses, packaging, M6b bindgen, mobile configuration and Three math. Preserve the serialization documented in [Ravia.Tests](../../../tests/Ravia.Tests/AssemblyInfo.cs) and [Three](../../../tests/Ravia.Three.Tests/AssemblyInfo.cs) until isolation is proven.
- [ ] **DX-W5 · DX1.6** Reconcile each moved test and theory case with its new identity, coverage contribution and required native configuration.

## 2. Handoff

| Checkpoint | Source revision | Evidence | Pending work |
|---|---|---|---|
| First assigned wave | — | — | Await authorization and predecessor checks |

## 3. Next lane prompt

```text
Read AGENTS.md, doc/build-improvement/progress.md, the DX1 wave table and this lane's checklist. Confirm the current assignment and authorized scope first.
Start at DX1.4a after the runner pilot. Inventory SQLite consumers and fixtures before moving cases. Explain what will remain in Ravia.Tests and why. Give DX-B the new routing edges and DX-D the before/after discovery inventories and coverage reports.
```
