# DX2 B · Routing and enforcement

[Schedule](README.md) · [Implementation](../dx2.plan.md) · [Checklist](../milestones/dx2.md)

Own change detection, graph, manifest and runner. Preserve DX1.3 work that was actually integrated. Never infer that a command exists from a planning draft.

1. For each new owner define focused checks, complete affected suites, integration dependencies, fixtures and reasons to escalate. Register every project in the solution and check for hidden edges.
2. Test that a helper cannot introduce a renderer or bindgen into managed tests. Use evaluated project data, Cargo metadata and actual command traces. Verify all configurations.
3. Check mixed changes, renamed/deleted files, linked sources, new packages, unknown feature combinations and missing baselines. When uncertain, require full validation.
4. Trace each selected check to a changed input through impact edges. Resolve build-only prerequisites separately. Reject extra prerequisite and sibling unit tests even when all tests pass. Reject mismatched filters, stale sources, partial results and inherited flags that narrow checks. Wire the boundary checks into standard CI. Require actual test results for each native package. Preserve fresh evidence.
5. In 1.5 implement the [execution graph](../dx2-architecture.md#execution) under one coordinator. Measure bounded workers, cancellation, nested jobs and reserved resources. In 1.6 schedule sample phases with A.

Hand off predicted and actual checks, exclusions, source identity and all unexplained differences to [verification](lane-d-verification.md).
