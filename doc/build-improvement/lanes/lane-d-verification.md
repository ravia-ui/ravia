# DX2 D · Independent verification

[Schedule](README.md) · [Implementation](../dx2.plan.md) · [Checklist](../milestones/dx2.md)

**Wave assignments.** Review every wave against the [release conditions](README.md#release-conditions-and-integration-order). Freeze expectations before observing results. Retain the right to block release on incomplete proof. Hand off results to the coordinator for the [wave record](../dx2-evidence.md#wave-record).

Own comparison design, full-gate accounting and the activation recommendation. The coordinator maintains the [DX2 evidence register](../dx2-evidence.md).

1. Freeze [required and forbidden case sets](../dx2.plan.md#independence-acceptance-cases) before observing the selector. Compare planned and executed cases with cold and warm builds. A full fallback cannot prove independence. Pair passing and deliberately broken changes with reference runs on identical inputs.
2. Reject a missing, duplicate, stale or partial suite report. Reconcile all moved cases, affected product lines, enabled Rust packages and applicable tools.
3. Compare 1.5–1.6 with serial runs. Verify overlap timestamps, resource exclusion, cancellation, coverage identity and all sample variants.
4. Track allocations, memory, idle frames, rendering and ABI results. Preserve every first result and the exact timing retry history.
5. Reconcile the complete inventory. Require the eight negative controls, coverage of every reduced route, two complete candidate CI passes, applicable extra gates and a rollback drill. Keep full task checks active until the policy change lands.
6. At activation recompute the combined delta. Treat an unverified base, changed source, open review issue or missing required result as incomplete.

Hand off a recommendation tied to the exact candidate revision. Keep a list of any unresolved differences and the route that restores full validation.
