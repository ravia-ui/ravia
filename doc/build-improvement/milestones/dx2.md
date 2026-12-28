# DX2 · Delivery checklist

[Canonical architecture](../../02-architecture-and-rendering.md#canonical-ravia-architecture) · [Plan](../dx2.plan.md) · [Diagrams](../dx2-architecture.md) · [Evidence](../dx2-evidence.md) · [Owners](../lanes/README.md) · [Handoff](../progress.md)

**Planned · no implementation verified.** Step numbers are local to DX2. Check a box only with an integrated revision, review verdict and linked evidence. A proof in a disposable copy is a starting point.

## Entry

- [ ] **DX2.0** Confirm DX1.3 session closure. Record the final source state and pilot results. Identify accepted runner and coverage changes, gaps, owners and conflicting edits. Verify actual commands, inherited coverage groups, report parsing and counting mode. Keep retired work out of the queue.

## Stage 1 · Managed isolation

- [ ] **1.0** Assign each input and case a layer, owner and role. Record shared contracts and allowed sibling edges. Inventory cases, theory rows, fixtures, hidden subprocesses, coverage and cold/warm timings. Demonstrate rejection of a lost test or missing report.
- [ ] **1.1** Land Maps and fake MapLibre in separate suites from a clean snapshot and full tree. Prove Maps runs without MapLibre. Split slow polyline stress after case equivalence. Verify filtered and unfiltered commands propagate ManagedOnly. Prove a projection fault fails. Preserve all native render and Web consumers.
- [ ] **1.2** Isolate runtime and managed control-state tests. Verify 0-byte and HiDPI cases in the owning test projects and unchanged integration behavior.
- [ ] **1.3a** Isolate subprocess tests and current-configuration sample fixtures, including M2a and M4b. Demonstrate that stale Debug or Release output cannot satisfy the test.
- [ ] **1.3b** Isolate Rust bindgen and SQLite prerequisites. Verify clean formatting and fixture-specific preparation. Verify analyzer loading, generated rows, database native assets and combined query/render behavior. Record remaining feature split decisions.
- [ ] **1.4** Prove quick and affected routes against [required and forbidden cases](../dx2.plan.md#independence-acceptance-cases). Compare actual cold and warm runs. Distinguish private edits from public changes in the same file. Inject a forbidden dependency, an extra lower-layer suite, an unrelated sibling, a missed consumer and an edit during a run. Prove the standard CI gate detects new boundary violations even when product tests pass. Re-estimate.
- [ ] **1.5** Compare serial and bounded execution across areas. Prove overlapping ready jobs, four simultaneous jobs in the harness, a queued fifth, cross-checkout device exclusion, blocked dependencies, exclusive writes, cancellation, cleanup, exact cases and matching coverage.
- [ ] **1.6** Expand sample phases by app and target. Verify isolated desktop publishing or record a serial fallback. Keep timed smoke exclusive, retain retries and prove complete sample selection.

## Stage 2 · Build boundaries

- [ ] **2.0** Validate all native dependency inputs, additions, deletions and feature identities in desktop, Three, iOS and Android builds.
- [ ] **2.1** Geometry compiles without application or renderer dependencies. The runner must reject zero, incomplete or wrong-package results. The parent still exports compatible behavior and real RTL scenes pass.
- [ ] **2.2** Identify Rendering Contracts independently of implementation files. Verify contract impact reaches producers and consumers. Frame types have one definition. ABI layout and invalid-packet checks pass in both languages. Publish symbol comparisons for relevant configurations.
- [ ] **2.3** Layout with fake metrics works without text, images or GPU. Compare real metrics, box results, cache decisions and steady-state allocations.
- [ ] **2.4** Dedicated consumer loads the exact new desktop engine and rejects stale artifacts. Rebuild on contract changes. Static consumers relink.

## Stage 3 · Implementation separation

- [ ] **3.1a** Image decoding, staging, cancellation or error handling and purge run independently of graphics. Route custom font mirroring through the façade.
- [ ] **3.1b** Text shaping, atlas and fallback have deterministic standalone coverage plus real platform compatibility. Test two-context SVG deduplication and separate Text and Images builds.
- [ ] **3.2** Verify Platform Abstractions with fakes and OS adapters on real targets. Prove private and shared OS edits have different scopes. Verify a shared snapping fault selects paint and both renderers. GPU and software composition build independently. Test Three attachment without a reverse façade dependency and verify enabled → disabled → enabled renderer staging. Verify optional feature combinations, device loss, idle behavior, memory, pixel parity and unchanged shipped artifacts.
- [ ] **3.3** Lean Android consumer omits playback. Old public entry points and opt-in playback pass clean-feed, AOT and device tests.
- [ ] **3.4** Web map policy lives in the adapter. Verify existing serialized patches, browser parity, absence of the plugin and texture lifetime.

## Activation

- [ ] **V1** Reconcile all current owners, fixtures, platforms and variants. Complete paired comparisons for each route, all eight fault controls and a rollback drill. Resolve every selection miss and every unexplained extra test on reduced routes.
- [ ] **V2** Include the policy diff in the final candidate. Verify two consecutive green full runs on the same revision plus applicable extras. Review policy, instructions, skill changes and baseline ownership together.
- [ ] **V3** Activate focused/edit, affected/task and full/integration only after verification. Prove combined-change validation and update the baseline only on successful integration. Record the first real integration and its recovery path.

If a step fails, keep dependent steps open, record the exact reproduction and restore the previous safe route. Retain the old solution as a full verification path.
