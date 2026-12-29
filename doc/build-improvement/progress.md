# Build improvement progress

**29 December 2026 · ✅ W0 (`debbbcf9`/`012fdbbf`), W1 (`16ca58a7`/`3a77a3e4`), and W2 (`2efcd5c9`) are complete on `main`. W3 (`2.2`, `1.3a`/`1.3b`, finish `1.4` + `1.5` prototype) is prepared for the next session (not started).** [Canonical architecture](../02-architecture-and-rendering.md#canonical-ravia-architecture) · [Target diagrams](dx2-architecture.md) · [Roadmap](roadmap.md) · [Implementation plan](dx2.plan.md) · [Checklist](milestones/dx2.md) · [Ownership](lanes/README.md)

## Current handoff

W0 (`debbbcf9`/`012fdbbf`), W1 (`16ca58a7`/`3a77a3e4`), and W2 (`2efcd5c9`) are integrated on local `main` (unpushed; W0/W1/W2 artifacts preserved in `artifacts/dx2/{w0,w1,w2}/`, all W0/W1/W2 worktrees retired). W2 landed Step `2.1` (`native/ravia_geometry` with 0 deps, `make test-native-layer`, package×feature inventory), Step `1.4` enforcement (`boundaries.py` wired into `ci: check-boundaries`, fail-closed C#/Rust `surface.py`, `results.py` `cargo-package` parser with 5 negative controls & `runner.py` filter-bounds checks), and Step `1.2` (`Ravia.Runtime.Tests` 45 cases & `Ravia.Controls.Tests` 19 cases, `ManagedOnly`, 0-byte GC preserved). All W2 gates passed on Run 1 (`make check-boundaries` 12/12, `make baseline-test` 291/291, `make ci` 5,666/5,666 at `90.10%` with 0 lost lines in migrated assemblies & `+14` in `Ravia.Controls`, Rust `92.37%`/`92.52%`/`97.60%` with `ravia_geometry` `100.00%`, `make check-software-optout`, `make aot-check` `6m 12s` with **0 retries**, `make aot-check-mobile` `11m 15s`, `0` residual Rust bytes), verified by W2 Code & Spec Auditor (`clear`) and Lane D (`ready-to-integrate`). W3 reservations are recorded in [dx2-evidence.md](dx2-evidence.md#wave-record). Current validation policy remains unchanged until W7.

| Work | Evidence or next action |
|---|---|
| DX1.0 baseline | Verified `0c089e3e` in [the original register](evidence.md#dx10-main-review) |
| DX1.1 cleanup and DX1.2 preview | Verified `52cdf27b` and `16f15bb4` in [the review](evidence.md#dx-w1-main-review) |
| DX1.3 | ✅ Complete, `5d02e1f6`. Accepted by the user, see [the DX2 entry record](dx2-evidence.md#1-entry-record). Read its unchecked items during DX2.0. |
| Later DX1 work | Superseded, including the grouped migration draft in the runner worktree |
| DX2 | ✅ W0 (`debbbcf9`/`012fdbbf`), W1 (`16ca58a7`/`3a77a3e4`), and W2 (`2efcd5c9`) integrated on local `main`. W3 (`2.2`, `1.3a`/`1.3b`, finish `1.4` + `1.5` prototype) ready to start in next session. |

When reconciling overlapping documentation, keep the DX2 index, roadmap, checklist and lane order. Preserve DX1.3 measurements and decisions as dated history. Keep pending code under its original owner. Do not replace these files with older copies from a runner branch. Preserve F16 timing history and the [other findings](milestones/dx1.md#4-work-found-during-planning-and-building). Recheck current results before calling any outstanding failure fixed.

## Next-session prompt

```text
Continue DX2 in RaviaUi starting at Wave W3 on the verified W0+W1+W2 main base (2efcd5c9 + W2 closeout docs). Read AGENTS.md, the canonical architecture in doc/02-architecture-and-rendering.md, and doc/build-improvement/{progress.md,lanes/README.md,dx2.plan.md,dx2-architecture.md,dx2.review.md,milestones/dx2.md,dx2-evidence.md}. Follow the W0–W7 schedule strictly.

Check git status, git log -6 --oneline, git worktree list, and make help. Confirm W2 is clean on local main (baseline artifacts are in artifacts/dx2/{w0,w1,w2}/). Preserve unrelated worktrees (Ravia-UI, claude-port, lane-f) and do not resume DX1.4–DX1.7.

Launch Wave W3 on the verified W2 main base across three dedicated worktrees using the prepared W3 shared-file reservations in doc/build-improvement/dx2-evidence.md:
- Lane A (.worktrees/lane-dx2-w3-a, dx/2-w3-a): Step 2.2 — extract unpublished native/ravia_frame over ravia_geometry (mutually referring abi*.rs packet structs, validation helpers, compile-time assertions; keep C exports and RaviaContext tests in ravia_native; verify LayoutBox 24B/align 4 and all ABI parity + symbol sets per platform/flavor; register Rendering Contracts).
- Lane C (.worktrees/lane-dx2-w3-c, dx/2-w3-c): Step 1.3a (isolate subprocess tests and explicit current-configuration M2a/M4b fixtures in Ravia.Integration.Tests, removing stale Debug/Release bin probing) then Step 1.3b (isolate M6b bindgen in Ravia.Rust.Tests with cold fmt regeneration proof, and isolate SQLite generator + database tests while preserving the combined query/render test in Ravia.Tests; record remaining feature split decisions and exact W2->W3 TRX case mapping against artifacts/dx2/w2/w2-trx-cases.json).
- Lane B (.worktrees/lane-dx2-w3-b, dx/2-w3-b): Finish Step 1.4 routes (complete all migrated fixture/packet/SQLite/Rust routes and separable registration patches for A & C so Step 1.4 can close in W3) + Step 1.5 scheduler prototype (tools/validation/scheduler.py + tests exercised ONLY against synthetic fixtures; NO production scheduling switch in W3).
- Lane D (read-only independent verification): Freeze W3 expected ABI/symbol/case/route expectations BEFORE inspecting A/B/C worktrees, then verify the combined candidate pre-CI and post-CI.

Integrate serially in the W3 schedule order A -> C -> B into a combined integration worktree. Obtain an independent Code & Spec Auditor clear verdict and Lane D ready-to-integrate verdict. Provision tools/ravia-model/{node_modules,vendor} in the integration worktree before running serialized live gates (make check-boundaries, make baseline-test, make test-native-layer, make test-lane, make ci with W2->W3 TRX multiset & coverage-lines reconciliation, make check-software-optout, make aot-check reporting both attempts for any timing-only retry, and make aot-check-mobile).

Record evidence, W4 reservations, blockers, and next steps. Keep current validation policy active until W7. Do not commit, merge, or push without my approval.
```

## Session log

- 2026-12-29 · Integrated W2 (`2.1` `ravia_geometry` + `test-native-layer`, `1.4` `boundaries.py` CI gate + `surface.py` + `cargo-package` result parser, `1.2` `Ravia.Runtime.Tests` + `Ravia.Controls.Tests`) on local `main` at `2efcd5c9` with user approval (Auditor `clear`, Lane D `ready-to-integrate`, `make check-boundaries` 12/12, `make baseline-test` 291/291, `make ci` 5,666/5,666 at `90.10%`, `make check-software-optout`, `make aot-check` `6m 12s` with 0 retries, `make aot-check-mobile` `11m 15s`, `residual=0`), preserved W2 artifacts in `artifacts/dx2/w2/`, retired W2 worktrees, and prepared W3 handoff.
- 2026-12-29 · Integrated W1 (`1.4 foundations`, `2.0`, `1.1`) on `main` at `16ca58a7` with user approval (W1 Code & Spec Auditor `clear`, Lane D `ready-to-integrate`, `make baseline-test` 257/257, `make ci` 5,664/5,664 at 90.09% with 0 lost Maps/MapLibre lines, `make aot-check` 6m 31s with 2 timing-only retries `M0`/`M3b`, `make aot-check-mobile` 10m 14s, residual=0) and released W2.

- 2026-12-29 · Integrated W0 (`DX2.0` + `1.0`) on `main` at `debbbcf9` with user approval (`make baseline-test` 228/228, `make ci` Run 2 pass in 31m 04s at 90.10% after Run 1 hit intermittent F14, live B2 proofs, Code & Spec Auditor `clear`, Lane D `ready-to-integrate`) and released W1.
- 2026-12-29 · Completed DX1.3 in `5d02e1f6` and released W0, with a [closing record](dx1-3.plan.md#12-closing-record). Reopened F14, a zero-allocation test that failed in one of two full CI runs.
- 2026-12-29 · Replaced serial stage ordering with [eight waves](lanes/README.md#wave-schedule). Native and managed work begin together in W1. [Wave records](dx2-evidence.md#wave-record) were empty at that point.
- 2026-12-29 · [Readiness audit](dx2.review.md#final-readiness-audit) covered runner evidence, CI enforcement and native dependency direction. The pending DX1.3 work has since landed.
- 2026-12-28 · Adopted the seven-layer architecture and added independence checks to DX2. Implementation remains pending.
- 2026-12-28 · Added target diagrams, area inventory, parallel test and sample stages. Managed subset experiments remain planning evidence.
- 2026-12-28 · The user replaced the remaining DX1 plan and confirmed one native library and the three levels of validation. Planning only.
