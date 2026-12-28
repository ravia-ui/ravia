# DX1 planning review

> **Historical DX1 record.** The current DX1.3 session is the final handoff. DX1.4–DX1.7 and the original rollout criteria are superseded. Use the [DX2 plan](dx2.plan.md) and [current status](progress.md) for all subsequent work.

[Implementation plan](dx1.plan.md) · [Milestone findings](milestones/dx1.md#4-work-found-during-planning-and-building)

**2026-12-27 · Planning review only.** The following independent critique covered the draft before the policy choice. The team selected affected task checks and full checks once per integrated revision. The design incorporates the findings. Verification remains open.

## Verdict

Sound with fixes. Pilot the selector on existing projects before splitting test assemblies or changing gate ownership.

## Findings

1. **[Major]** A local `main` compared with itself hides committed work. Require a known integration SHA or upstream baseline. Distinguish an explicitly requested working-tree-only check from a verified clean range. Fall back broadly on unavailable or ambiguous history.
2. **[Major]** Project references miss consumers. `Makefile` bundles the published language server into Rider and VS Code. SQLite’s targets are imported directly by M2c and M8c2a. MapLibre and Web consume Maps. Encode these edges and test the expected commands for each. `make ci` alone omits IDE, AOT, mobile and docs checks.
3. **[Major]** `make test-lane` forwards only project and filter. Extend it or use a shared runner to preserve `ManagedOnly` where required, produce fresh per-project test results and reject zero executed tests per selected suite. Never infer successful execution from aggregate counts.
4. **[Major]** SQLite’s MF1 combines native `RaviaTestHost` rendering and zero-allocation database checks. Preserve that entire test, generated row fixtures, analyzer and assembly references, native asset pruning and necessary internal access. While `Ravia.Tests` retains this dependency, SQLite changes still select it. Measure the actual benefit before splitting Maps.
5. **[Major]** The coverage recipe accepts any Cobertura file. Require every moved suite in `RaviaUi.slnx`, compare discovered test identities before and after each move and verify fresh coverage contributions. Compare shadow runs against an unchanged tree including local edits.

## Missed or underexplored

- `.github/workflows` has no general full-validation workflow. Identify the integration owner and evidence required before relaxing local completion rules.

## Path options

### A — Existing projects first (recommended)

- Pilot language-server selection and measure time spent in downstream checks. Split SQLite only where profiling supports it.

### B — Split both domains immediately

- Provides earlier isolation but increases fixture migration and coverage risk before savings are known.

## Questions for you

- The remaining policy decision is who owns full validation and how completion is enforced.

## Disposition

Path A is reflected in the [wave order](lanes/README.md). The integration coordinator owns full verification in the proposed workflow. DX1.7 must identify the actual owner and where revision evidence is kept before switching defaults. Findings F1–F6 remain tracked until demonstrated.
