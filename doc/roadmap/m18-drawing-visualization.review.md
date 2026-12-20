## Verdict
Sound with fixes before M18.0 freezes public contracts.

## Findings
1. **Major** — `ComponentHost.Memoization.cs` can skip unchanged children. Clearing series registrations each render can silently drop cached series. Specify how each child receives the plot context and ensure registration survives replay, reorder and removal. M15 fragment ownership alone does not guarantee this.
2. **Major** — B11d verifies Web parity concurrently with A11d and C11d capacity changes. Require a merged-base rerun covering dense plots and exhausted Canvas budgets before sign-off.
3. **Major** — T4 requires preserving every gap and extremum in bounded output. Alternating valid and invalid samples can exceed available packets within one pixel. Define an explicit degraded representation and test it.
4. **Minor** — `CanvasPath.TryParseSvg` accepts broader syntax than M18. Require command validation before normalization and parse into scratch storage.

## Missed or underexplored
- Test two plots sharing a frame after earlier siblings consume command, point, gradient and UTF-8 capacity.

## Path options
### A — Persistent keyed descriptors (recommended)
- Retain stable descriptors, reconcile membership and order explicitly. Prove removal under cache hits.

### B — Forced registration
- Force all descriptor children through a public render path. Simpler lifetime, higher per-frame cost. Demonstrate ordinary Razor lowering supports it.

## Questions for you
- Can M18.0 compile a two-series external fixture and replay one unchanged child before freezing syntax?
