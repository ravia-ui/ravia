# Build improvement progress

**29 December 2026 · ✅ W0 (`debbbcf9`/`012fdbbf`) and W1 (`16ca58a7`) are complete on `main`. W2 (`2.1`, `1.4` enforcement, `1.2`) is released and active.** [Canonical architecture](../02-architecture-and-rendering.md#canonical-ravia-architecture) · [Target diagrams](dx2-architecture.md) · [Roadmap](roadmap.md) · [Implementation plan](dx2.plan.md) · [Checklist](milestones/dx2.md) · [Ownership](lanes/README.md)

## Current handoff

W1 (`A`: 2.0 native rebuild tracking, `B`: 1.4 ownership/graph/route foundations, `C`: 1.1 Maps & fake MapLibre isolation) is integrated on `main` at `16ca58a7` (user approved): W1 Code & Spec Auditor **`clear`**, Lane D **`ready-to-integrate`**, `make test-lane` (`Ravia.Maps.Tests` 16/16 + `Ravia.MapLibre.Tests` 12/12 with `0.00 GB` Rust), `make baseline-test` (`257/257`), `make ci` Run 1 (`5,664/5,664` C# across `9` suites, `90.09%`, `0` lost Maps/MapLibre lines, `0` TRX reconciliation problems, `0` residual Rust bytes), `make aot-check` (`6m 31s`, all 15 desktop samples + M14/M16 software; 2 timing-only retries: `M0` & `M3b`), and `make aot-check-mobile` (`10m 14s`, all 4 phone heads). W2 (`A`: 2.1 `ravia_geometry` + `test-native-layer`, `B`: 1.4 `boundaries.py` CI gate + native result parser + selection proofs, `C`: 1.2 `Ravia.Runtime.Tests` + managed control-state tests, `D`: independent verification) is released on the verified W1 base with reservations in [dx2-evidence.md](dx2-evidence.md#wave-record). Current validation policy remains unchanged until W7.

| Work | Evidence or next action |
|---|---|
| DX1.0 baseline | Verified `0c089e3e` in [the original register](evidence.md#dx10-main-review) |
| DX1.1 cleanup and DX1.2 preview | Verified `52cdf27b` and `16f15bb4` in [the review](evidence.md#dx-w1-main-review) |
| DX1.3 | ✅ Complete, `5d02e1f6`. Accepted by the user, see [the DX2 entry record](dx2-evidence.md#1-entry-record). Read its unchecked items during DX2.0. |
| Later DX1 work | Superseded, including the grouped migration draft in the runner worktree |
| DX2 | ✅ W0 (`debbbcf9`/`012fdbbf`) and W1 (`16ca58a7`) integrated on `main`. W2 (`2.1`, `1.4` enforcement, `1.2`) released and active. |

When reconciling overlapping documentation, keep the DX2 index, roadmap, checklist and lane order. Preserve DX1.3 measurements and decisions as dated history. Keep pending code under its original owner. Do not replace these files with older copies from a runner branch. Preserve F16 timing history and the [other findings](milestones/dx1.md#4-work-found-during-planning-and-building). Recheck current results before calling any outstanding failure fixed.

## Next-session prompt

```text
Continue DX2 in RaviaUi on the W0+W1 main base (16ca58a7). Read AGENTS.md, the canonical architecture in doc/02-architecture-and-rendering.md and doc/build-improvement/{progress.md,lanes/README.md,dx2.plan.md,dx2-architecture.md,dx2.review.md,milestones/dx2.md,dx2-evidence.md}. Follow the W0–W7 schedule.

Check git status, git log -5, git worktree list and make help. W0 (debbbcf9/012fdbbf) and W1 (16ca58a7) are complete on main. Preserve unrelated worktrees. Do not resume DX1.4–DX1.7.

Complete W2 (A: 2.1 ravia_geometry + test-native-layer + package×feature inventory; B: 1.4 boundaries.py CI gate + native result parser + cold/warm selection proofs + separable registration patches; C: 1.2 Ravia.Runtime.Tests + managed control-state tests; D: independent verification) in separate worktrees using integration order B → A → C. Serialize integration, heavy gates, and performance measurements.

Record evidence, blockers and next steps. Keep current validation policy until W7. Do not commit, merge or push without my approval.
```

## Session log

- 2026-12-29 · Integrated W1 (`1.4 foundations`, `2.0`, `1.1`) on `main` at `16ca58a7` with user approval (W1 Code & Spec Auditor `clear`, Lane D `ready-to-integrate`, `make baseline-test` 257/257, `make ci` 5,664/5,664 at 90.09% with 0 lost Maps/MapLibre lines, `make aot-check` 6m 31s with 2 timing-only retries `M0`/`M3b`, `make aot-check-mobile` 10m 14s, residual=0) and released W2.

- 2026-12-29 · Integrated W0 (`DX2.0` + `1.0`) on `main` at `debbbcf9` with user approval (`make baseline-test` 228/228, `make ci` Run 2 pass in 31m 04s at 90.10% after Run 1 hit intermittent F14, live B2 proofs, Code & Spec Auditor `clear`, Lane D `ready-to-integrate`) and released W1.
- 2026-12-29 · Completed DX1.3 in `5d02e1f6` and released W0, with a [closing record](dx1-3.plan.md#12-closing-record). Reopened F14, a zero-allocation test that failed in one of two full CI runs.
- 2026-12-29 · Replaced serial stage ordering with [eight waves](lanes/README.md#wave-schedule). Native and managed work begin together in W1. [Wave records](dx2-evidence.md#wave-record) were empty at that point.
- 2026-12-29 · [Readiness audit](dx2.review.md#final-readiness-audit) covered runner evidence, CI enforcement and native dependency direction. The pending DX1.3 work has since landed.
- 2026-12-28 · Adopted the seven-layer architecture and added independence checks to DX2. Implementation remains pending.
- 2026-12-28 · Added target diagrams, area inventory, parallel test and sample stages. Managed subset experiments remain planning evidence.
- 2026-12-28 · The user replaced the remaining DX1 plan and confirmed one native library and the three levels of validation. Planning only.
