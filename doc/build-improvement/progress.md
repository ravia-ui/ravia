# Build improvement progress

**30 December 2026 · W0–W5 complete on local `main`. W6 is released for the next session.** [Canonical architecture](../02-architecture-and-rendering.md#canonical-ravia-architecture) · [Target diagrams](dx2-architecture.md) · [Roadmap](roadmap.md) · [Implementation plan](dx2.plan.md) · [Checklist](milestones/dx2.md) · [Ownership](lanes/README.md)

## Current handoff

| Item | State |
|---|---|
| Verified base | W4 `903884c9` + `b4dd3674` → W5 preparation `9c72b478` → W5 integration `97ba6bad` (tree `25aab8d2`). Use the docs closeout immediately above that commit as the W6 branch point. No push. |
| W5 | Images, Text and Android Core/Video are integrated. Neon high cleared all findings. Lane D returned **ready-to-integrate** on the exact committed tree. [Final verification](dx2-evidence.md#w5-integration-on-main) |
| Baseline | `artifacts/dx2/w5/` holds `ci-fix2/`, `logs/*-fix2.log`, `static-fix2/`, `fix2-feed/` and device evidence. Baseline 481/481, managed CI 5,681/5,681 at 90.10%, Rust 505/553/6, model 57. Software opt-out, desktop AOT without retries, mobile AOT and Android consumers passed. |
| Open findings | [F22 and F23](milestones/dx1.md#4-work-found-during-planning-and-building) passed in W5 and remain intermittent. F14 closed in W5. F24/F25 closed in W4. Keep the Debug host diagnostic separate from Release AOT. |
| Worktrees | Main has no pending implementation changes. The W5 lane and combined checkouts retain uncommitted earlier snapshots. Preserve them and the unrelated Ravia-UI, claude-port and lane-f worktrees. No W6 checkout has been created. |
| Policy | Keep the current mandatory gates and advisory runner until W7. Preserve the [DX1.3 record](dx2-evidence.md#1-entry-record). DX1.4–DX1.7 and the alternate grouped migration remain superseded. |

## Next steps

1. Confirm the clean docs closeout and record its SHA in the [W6 reservations](dx2-evidence.md#w6-reservations). Have D freeze expected cases and exclusions before examining lane results.
2. Launch 3.2 and 3.4 in the reserved worktrees. Start with the reverse-dependency inventory and Web map ownership audit. Follow the [release conditions](lanes/README.md#release-conditions-and-integration-order).

## Next-session prompt

```text
Continue DX2 in RaviaUi at W6. Check git status, git log -6 --oneline, git worktree list and make help. Confirm clean main at the W5 docs closeout above 97ba6bad. Read AGENTS.md, doc/02-architecture-and-rendering.md and doc/build-improvement/{progress.md,lanes/README.md,dx2.plan.md,dx2-architecture.md,milestones/dx2.md,dx2-evidence.md}.

Follow the W6 reservations in dx2-evidence.md. Freeze Lane D expectations before inspecting results. Branch A, B and C from the same verified main HEAD. A owns 3.2 Paint, GPU and software. B owns feature routing, package checks and coverage. C audits 3.4 Maps and Web. Integrate A → B → C with registration alongside each change. Compare against artifacts/dx2/w5/ and serialize gates. Keep F22/F23 open, record every run and never retry one case.

Preserve existing worktrees. Keep current validation policy until W7. Do not resume DX1.4–DX1.7 or commit, merge or push without approval.
```

## Session log

- 2026-12-30 · Integrated W5 at `97ba6bad` after shared preparation `9c72b478`, six rounds of Neon high review, the [F14 and desktop timing fixes](dx2-evidence.md#w5-allocation-and-desktop-timing-fixes) and final verification. Released W6. No policy change.
- 2026-12-30 · Verified and integrated W4 (`2.3` `ravia_layout`, `2.4` `Ravia.Engine.Tests` + `engine_probe.py`, `1.5` live bounded scheduler + warm-matched trials, `1.6` 6-phase sample pilot + serial publish fallback, F24/F25 fixes, W4 conditions 1–7) on local `main` as `903884c9` (closing Stages 1 & 2). Hardened across 6 rounds of `claude-opus-5-6` (`high`) cross-model review (`clear`, all 34 findings resolved, `0` open). Final gates on exact committed tree `4f7d6c4f`: `make baseline-test` 474/474, `make ci` 5,677/5,677 at `90.10%` (`residual=0`), `make check-software-optout`, `make aot-check` (quiet-host Run 2 pass, 1 timing retry `M2c`), `make aot-check-mobile` (4/4). Retired W4 worktrees and released W5 (Shared preparation first).
- 2026-12-29 · Verified W3 (`2.2` `ravia_frame`, `1.3a`/`1.3b` Integration, Rust and SQLite suites, `1.4` routes, `1.5` prototype) on tree `b2ffb13b` and integrated it as `93de27df` (`bc882c0c` docs). The audit found a private route that skipped its real consumers, and the same mistake in routes from W1 and W2. The first `make ci` failed on a double analyzer build caused by W3. The second full run passed (5,666/5,666, `90.10%`, 0 AOT retries). Prepared W4.
- 2026-12-29 · Integrated W2 (`2.1` `ravia_geometry` + `test-native-layer`, `1.4` `boundaries.py` CI gate + `surface.py` + `cargo-package` result parser, `1.2` `Ravia.Runtime.Tests` + `Ravia.Controls.Tests`) on local `main` at `2efcd5c9` with user approval (Auditor `clear`, Lane D `ready-to-integrate`, `make check-boundaries` 12/12, `make baseline-test` 291/291, `make ci` 5,666/5,666 at `90.10%`, `make check-software-optout`, `make aot-check` `6m 12s` with 0 retries, `make aot-check-mobile` `11m 15s`, `residual=0`), preserved W2 artifacts in `artifacts/dx2/w2/`, retired W2 worktrees, and prepared W3 handoff.
- 2026-12-29 · Integrated W1 (`1.4 foundations`, `2.0`, `1.1`) on `main` at `16ca58a7` with user approval (W1 Code & Spec Auditor `clear`, Lane D `ready-to-integrate`, `make baseline-test` 257/257, `make ci` 5,664/5,664 at 90.09% with 0 lost Maps/MapLibre lines, `make aot-check` 6m 31s with 2 timing-only retries `M0`/`M3b`, `make aot-check-mobile` 10m 14s, residual=0) and released W2.
