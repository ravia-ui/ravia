# Build improvement progress

**30 December 2026 · ✅ W0 (`debbbcf9`/`012fdbbf`), W1 (`16ca58a7`/`3a77a3e4`), W2 (`2efcd5c9`/`7417d0b8`), W3 (`93de27df`/`bc882c0c`), and W4 (`903884c9`) are complete on `main` (Stages 1 & 2 closed). W5 passed verification on tree `c803ed45` above shared preparation `9c72b478`. W5 is now on local `main`, uncommitted for manual review.** [Canonical architecture](../02-architecture-and-rendering.md#canonical-ravia-architecture) · [Target diagrams](dx2-architecture.md) · [Roadmap](roadmap.md) · [Implementation plan](dx2.plan.md) · [Checklist](milestones/dx2.md) · [Ownership](lanes/README.md)

## Current handoff

W4 code `903884c9` and documentation `b4dd3674` precede the approved W5 preparation commit `9c72b478`. The user approved applying the [combined candidate](dx2-evidence.md#w5-combined-candidate) to local `main` for manual review. [Review fixes](dx2-evidence.md#w5-main-review) live on `main`. The A, B, C and combined worktrees preserve earlier snapshots. Keep W6 reserved and current validation policy active until W7.

| Work | Evidence or next action |
|---|---|
| DX1.0 baseline | Verified `0c089e3e` in [the original register](evidence.md#dx10-main-review) |
| DX1.1 cleanup and DX1.2 preview | Verified `52cdf27b` and `16f15bb4` in [the review](evidence.md#dx-w1-main-review) |
| DX1.3 | ✅ Complete, `5d02e1f6`. Accepted by the user, see [the DX2 entry record](dx2-evidence.md#1-entry-record). Read its unchecked items during DX2.0. |
| Later DX1 work | Superseded, including the grouped migration draft in the runner worktree |
| DX2 | ✅ W0–W4 on local `main` (Stages 1 & 2 closed). W5 [on main for manual review](dx2-evidence.md#w5-main-review). |

When reconciling overlapping documentation, keep the DX2 index, roadmap, checklist and lane order. Preserve DX1.3 measurements and decisions as dated history. Keep pending code under its original owner. Do not replace these files with older copies from a runner branch. Preserve F16 timing history and the [other findings](milestones/dx1.md#4-work-found-during-planning-and-building). Recheck current results before calling any outstanding failure fixed.

## Next-session prompt

Continue DX2 W5 on local `main`. Confirm the working tree and preparation SHA before editing. Read AGENTS.md, the canonical architecture, the DX2 plan, checklist, lanes, progress and [evidence](dx2-evidence.md#w5-main-review). Preserve unrelated worktrees. Leave the changes unstaged for manual review. Obtain approval before any further commit, merge or push.

Reconcile the current diff against the review ledger and the gate results under `artifacts/dx2/w5/`. The auditor cleared tree `c803ed45` and Lane D returned ready-to-integrate before the changes on main. The earlier `combined-FINAL.patch` predates the review fixes. Recheck any further changes and record an integrated SHA only after approval. Keep F14, F22 and F23 open, report every run, and never retry one case. F24 and F25 closed in W4. Keep DX1.4–DX1.7 superseded. Do not start W6 before verified W5 integration.

## Session log

- 2026-12-30 · W5 shared preparation verified and committed on local main. A → B → C verified in a separate worktree. CI passed 5,679 managed executions and all Rust and model suites. Desktop and mobile AOT, hardware playback, consumers, package and Learn checks passed. [Evidence, retries and limitations](dx2-evidence.md#w5-combined-candidate).

- 2026-12-30 · Verified and integrated W4 (`2.3` `ravia_layout`, `2.4` `Ravia.Engine.Tests` + `engine_probe.py`, `1.5` live bounded scheduler + warm-matched trials, `1.6` 6-phase sample pilot + serial publish fallback, F24/F25 fixes, W4 conditions 1–7) on local `main` as `903884c9` (closing Stages 1 & 2). Hardened across 6 rounds of `claude-opus-5-6` (`high`) cross-model review (`clear`, all 34 findings resolved, `0` open). Final gates on exact committed tree `4f7d6c4f`: `make baseline-test` 474/474, `make ci` 5,677/5,677 at `90.10%` (`residual=0`), `make check-software-optout`, `make aot-check` (quiet-host Run 2 pass, 1 timing retry `M2c`), `make aot-check-mobile` (4/4). Retired W4 worktrees and released W5 (Shared preparation first).
- 2026-12-29 · Verified W3 (`2.2` `ravia_frame`, `1.3a`/`1.3b` Integration, Rust and SQLite suites, `1.4` routes, `1.5` prototype) on tree `b2ffb13b` and integrated it as `93de27df` (`bc882c0c` docs). The audit found a private route that skipped its real consumers, and the same mistake in routes from W1 and W2. The first `make ci` failed on a double analyzer build caused by W3. The second full run passed (5,666/5,666, `90.10%`, 0 AOT retries). Prepared W4.
- 2026-12-29 · Integrated W2 (`2.1` `ravia_geometry` + `test-native-layer`, `1.4` `boundaries.py` CI gate + `surface.py` + `cargo-package` result parser, `1.2` `Ravia.Runtime.Tests` + `Ravia.Controls.Tests`) on local `main` at `2efcd5c9` with user approval (Auditor `clear`, Lane D `ready-to-integrate`, `make check-boundaries` 12/12, `make baseline-test` 291/291, `make ci` 5,666/5,666 at `90.10%`, `make check-software-optout`, `make aot-check` `6m 12s` with 0 retries, `make aot-check-mobile` `11m 15s`, `residual=0`), preserved W2 artifacts in `artifacts/dx2/w2/`, retired W2 worktrees, and prepared W3 handoff.
- 2026-12-29 · Integrated W1 (`1.4 foundations`, `2.0`, `1.1`) on `main` at `16ca58a7` with user approval (W1 Code & Spec Auditor `clear`, Lane D `ready-to-integrate`, `make baseline-test` 257/257, `make ci` 5,664/5,664 at 90.09% with 0 lost Maps/MapLibre lines, `make aot-check` 6m 31s with 2 timing-only retries `M0`/`M3b`, `make aot-check-mobile` 10m 14s, residual=0) and released W2.
- 2026-12-29 · Integrated W0 (`DX2.0` + `1.0`) on `main` at `debbbcf9` with user approval (`make baseline-test` 228/228, `make ci` Run 2 pass in 31m 04s at 90.10% after Run 1 hit intermittent F14, live B2 proofs, Code & Spec Auditor `clear`, Lane D `ready-to-integrate`) and released W1.
