# DX2 · Delivery checklist

[Canonical architecture](../../02-architecture-and-rendering.md#canonical-ravia-architecture) · [Plan](../dx2.plan.md) · [Diagrams](../dx2-architecture.md) · [Evidence](../dx2-evidence.md) · [Owners](../lanes/README.md) · [Handoff](../progress.md)

**W0–W7 complete & activated on local `main`. `refs/ravia/verified-integration` seeded at `789a11a5`.** Step numbers are local to DX2. Check a box only with an integrated revision, review verdict and linked evidence. A proof in a disposable copy is a starting point.

## Wave release tracker

Update the wave and its technical steps together. Follow the [lane schedule](../lanes/README.md#wave-schedule). A partial step stays open until its last required proof. No lane pass alone releases a wave.

- [x] **W0** DX2.0 → 1.0. Record the verified starting revision and W1 reservations. *(Integrated `debbbcf9`; [evidence](../dx2-evidence.md#wave-record).)*
- [x] **W1** 2.0, 1.4 foundations and 1.1. Prove native invalidation and independent Maps discovery. *(Integrated `16ca58a7`; [evidence](../dx2-evidence.md#wave-record).)*
- [x] **W2** 2.1, 1.4 enforcement and 1.2. Verify package evidence and migrated routes. *(Integrated `2efcd5c9`; [evidence](../dx2-evidence.md#wave-record). Step `1.4` stays open for W3 per schedule.)*
- [x] **W3** 2.2, 1.3a, 1.3b, completion of 1.4 and 1.5 prototype. Verify ABI and fixture isolation. *(Integrated `93de27df`/`bc882c0c`; [evidence](../dx2-evidence.md#w3-details).)*
- [x] **W4** 2.3 → 2.4 and live 1.5 → 1.6. Verify both workstreams on one combined revision. *(Integrated `903884c9`; [evidence](../dx2-evidence.md#w4-details). Closes Stages 1 and 2.)*
- [x] **W5** Shared preparation `9c72b478` → 3.1a → 3.1b → 3.3. [Integrated `97ba6bad`](../dx2-evidence.md#w5-integration-on-main).
- [x] **W6** 3.2 with native routing and 3.4. [Integrated `294712b7`](../dx2-evidence.md#w6-integration-on-main).
- [x] **W7** V1 → V2 → V3 complete and activated at `789a11a5` (`refs/ravia/verified-integration` seeded at `789a11a5`; [evidence](../dx2-evidence.md#w7-activation-on-main)).

## Entry

- [x] **DX2.0** Confirm DX1.3 session closure. Record the final source state and pilot results. Identify accepted runner and coverage changes, gaps, owners and conflicting edits. Verify actual commands, inherited coverage groups, report parsing and counting mode. Keep retired work out of the queue. *(Integrated `debbbcf9`; [entry record](../dx2-evidence.md#1-entry-record).)*

## Stage 1 · Managed isolation

- [x] **1.0** Assign each input and case a layer, owner and role. Record shared contracts and allowed sibling edges. Inventory cases, theory rows, fixtures, hidden subprocesses, coverage and cold/warm timings. Demonstrate rejection of a lost test or missing report. *(Integrated `debbbcf9`; [per-step record](../dx2-evidence.md#3-per-step-record).)*
- [x] **1.1** Land Maps and fake MapLibre in separate suites from a clean snapshot and full tree. Prove Maps runs without MapLibre. Split slow polyline stress after case equivalence. Verify filtered and unfiltered commands propagate ManagedOnly. Prove a projection fault fails. Preserve all native render and Web consumers. *(Integrated `16ca58a7`; [per-step record](../dx2-evidence.md#3-per-step-record).)*
- [x] **1.2** Isolate runtime and managed control-state tests. Verify 0-byte and HiDPI cases in the owning test projects and unchanged integration behavior. *(Integrated `2efcd5c9`; [per-step record](../dx2-evidence.md#3-per-step-record).)*
- [x] **1.3a** Isolate subprocess tests and current-configuration sample fixtures, including M2a and M4b. Demonstrate that stale Debug or Release output cannot satisfy the test. *(Integrated `93de27df`; [evidence](../dx2-evidence.md#w3-details).)*
- [x] **1.3b** Isolate Rust bindgen and SQLite prerequisites. Verify clean formatting and fixture-specific preparation. Verify analyzer loading, generated rows, database native assets and combined query/render behavior. Record remaining feature split decisions. *(Integrated `93de27df`; [evidence](../dx2-evidence.md#w3-details).)*
- [x] **1.4** Prove quick and affected routes against [required and forbidden cases](../dx2.plan.md#independence-acceptance-cases). Compare actual cold and warm runs. Distinguish private edits from public changes in the same file. Inject a forbidden dependency, an extra lower-layer suite, an unrelated sibling, a missed consumer and an edit during a run. Prove the standard CI gate detects new boundary violations even when product tests pass. Re-estimate. *(Integrated `93de27df`; [evidence](../dx2-evidence.md#w3-details).)*
- [x] **1.5** Compare serial and bounded execution across areas. Prove overlapping ready jobs, four simultaneous jobs in the harness, a queued fifth, cross-checkout device exclusion, blocked dependencies, exclusive writes, cancellation, cleanup, exact cases and matching coverage. *(Integrated `903884c9`; [evidence](../dx2-evidence.md#w4-details). Opt-in until W7.)*
- [x] **1.6** Expand sample phases by app and target. Verify isolated desktop publishing or record a serial fallback. Keep timed smoke exclusive, retain retries and prove complete sample selection. *(Integrated `903884c9`; [evidence](../dx2-evidence.md#w4-details). Serial publishing retained as documented default fallback.)*

## Stage 2 · Build boundaries

- [x] **2.0** Validate all native dependency inputs, additions, deletions and feature identities in desktop, Three, iOS and Android builds. *(Integrated `16ca58a7`; [per-step record](../dx2-evidence.md#3-per-step-record).)*
- [x] **2.1** Geometry compiles without application or renderer dependencies. The runner must reject zero, incomplete or wrong-package results. The parent still exports compatible behavior and real RTL scenes pass. *(Integrated `2efcd5c9`; [per-step record](../dx2-evidence.md#3-per-step-record).)*
- [x] **2.2** Identify Rendering Contracts independently of implementation files. Verify contract impact reaches producers and consumers. Frame types have one definition. ABI layout and invalid-packet checks pass in both languages. Publish symbol comparisons for relevant configurations. *(Integrated `93de27df`; [evidence](../dx2-evidence.md#w3-details).)*
- [x] **2.3** Layout with fake metrics works without text, images or GPU. Compare real metrics, box results, cache decisions and steady-state allocations. *(Integrated `903884c9`; [evidence](../dx2-evidence.md#w4-details).)*
- [x] **2.4** Dedicated consumer loads the exact new desktop engine and rejects stale artifacts. Rebuild on contract changes. Static consumers relink. *(Integrated `903884c9`; [evidence](../dx2-evidence.md#w4-details).)*

## Stage 3 · Implementation separation

- [x] **3.1a** Independent image decoding, staging, cancellation, purge and façade SVG font mirroring. [Verified `97ba6bad`](../dx2-evidence.md#w5-integration-on-main).
- [x] **3.1b** Independent shaping, atlas and fallback with two-context SVG font lifetime checks. [Verified `97ba6bad`](../dx2-evidence.md#w5-integration-on-main).
- [x] **3.2** Paint, GPU, software and platform abstractions extracted with independent composition, snapping/RTL contracts, Three attachment without reverse façade dependency, opt-out/mobile software variants, restaging and unchanged shipped artifacts. [Verified `294712b7`](../dx2-evidence.md#w6-integration-on-main).
- [x] **3.3** Lean Android Core, opt-in video, compatibility façade, clean-feed consumers, AOT and device checks. [Verified `97ba6bad`](../dx2-evidence.md#w5-integration-on-main).
- [x] **3.4** Web map policy audited in `Ravia.MapLibre.Web` with preserved wire constants, stale-event lifecycle guards, no-registration/parity boundary tests and live browser/parity checks. [Verified `294712b7`](../dx2-evidence.md#w6-integration-on-main).

## Activation

- [x] **V1** Reconcile all current owners, fixtures, platforms and variants. Complete paired comparisons for each route, all eight fault controls and a rollback drill. Resolve every selection miss and every unexplained extra test on reduced routes. *(Verified on tree `aea713fa` → `789a11a5`; `16` areas / `80` modules reconciled, Condition 2 Option A settled, `29/29` paired routes incl. runtime-reachable Web map fault, `B1`–`B8` + rollback + baseline-conflict drills `9/9`, `ravia-code-review` `clear`, Lane D `ready-for-v2-approval`; [evidence](../dx2-evidence.md#w7-activation-on-main).)*
- [x] **V2** Include the policy diff with delayed activation. Verify two consecutive green full runs on the approved final merge SHA plus applicable extras. Keep live evidence outside the candidate. Review policy, instructions, skill changes and baseline ownership together. *(Verified on exact clean `789a11a5`: two consecutive 14-gate full runs `9b017c00` & `4954a7e3`, `5,692/5,692` C# at `90.11%`, Rust `520`/`569`/`6`, `508/508` baseline, `57/57` model, `2,172` docs, `residual=0`, Lane D `ready-to-activate`; [evidence](../dx2-evidence.md#w7-activation-on-main).)*
- [x] **V3** Activate focused/edit, affected/task and full/integration only after verification. Prove combined-change validation and update the baseline only on successful integration. Record the first real integration and its recovery path. *(Seeded `refs/ravia/verified-integration` atomically at `789a11a5` without editing the verified tree; post-seed `make affected-plan` and disposable combined-change integration proof passed; activation recorded in follow-up docs commit; [evidence](../dx2-evidence.md#w7-activation-on-main).)*

If a step fails, keep dependent steps open, record the exact reproduction and restore the previous safe route. Retain the old solution as a full verification path.
