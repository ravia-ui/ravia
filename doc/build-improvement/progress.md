# Build improvement progress

**29 December 2026 · ✅ W0 (`debbbcf9`/`012fdbbf`), W1 (`16ca58a7`/`3a77a3e4`), W2 (`2efcd5c9`/`7417d0b8`), and W3 (`93de27df`) are complete on `main`. W4 is released.** [Canonical architecture](../02-architecture-and-rendering.md#canonical-ravia-architecture) · [Target diagrams](dx2-architecture.md) · [Roadmap](roadmap.md) · [Implementation plan](dx2.plan.md) · [Checklist](milestones/dx2.md) · [Ownership](lanes/README.md)

## Current handoff

W3 is integrated on local `main` as `93de27df` (base `7417d0b8`, candidate tree `b2ffb13b`, documents added afterwards). It adds `native/ravia_frame`, `Ravia.Integration.Tests` (77 cases), `Ravia.Rust.Tests` (19), `Ravia.Sqlite.Tests` (11), routes for every migrated owner and the scheduler prototype. The first `make ci` failed on a W3 defect in the fixture build. After the fix all gates passed in one run: `make ci` 5,666/5,666 at `90.10%`, `make baseline-test` 419/419, `make check-software-optout`, `make aot-check` with 0 retries and `make aot-check-mobile`. Auditor `clear`, Lane D `ready-to-integrate`. The W3 worktrees and branches are removed; patches are in `artifacts/dx2/w3/`. **Blocker:** none. **Next:** W4 under [its conditions](dx2-evidence.md#w4-conditions). W2 and W3 are on local `main`, unpushed. Artifacts are in `artifacts/dx2/{w0,w1,w2,w3}/`. Current validation policy remains unchanged until W7.

| Work | Evidence or next action |
|---|---|
| DX1.0 baseline | Verified `0c089e3e` in [the original register](evidence.md#dx10-main-review) |
| DX1.1 cleanup and DX1.2 preview | Verified `52cdf27b` and `16f15bb4` in [the review](evidence.md#dx-w1-main-review) |
| DX1.3 | ✅ Complete, `5d02e1f6`. Accepted by the user, see [the DX2 entry record](dx2-evidence.md#1-entry-record). Read its unchecked items during DX2.0. |
| Later DX1 work | Superseded, including the grouped migration draft in the runner worktree |
| DX2 | ✅ W0–W3 on local `main`. W4 [reserved](dx2-evidence.md#wave-record) and released, not started. |

When reconciling overlapping documentation, keep the DX2 index, roadmap, checklist and lane order. Preserve DX1.3 measurements and decisions as dated history. Keep pending code under its original owner. Do not replace these files with older copies from a runner branch. Preserve F16 timing history and the [other findings](milestones/dx1.md#4-work-found-during-planning-and-building). Recheck current results before calling any outstanding failure fixed.

## Next-session prompt

```text
Continue DX2 in RaviaUi at Wave W4 on the verified main base (W3 code 93de27df plus its docs closeout). Read AGENTS.md, the canonical architecture in doc/02-architecture-and-rendering.md, and doc/build-improvement/{progress.md,lanes/README.md,dx2.plan.md,dx2-architecture.md,milestones/dx2.md,dx2-evidence.md}. Follow the W0–W7 schedule strictly.

Check git status, git log -6 --oneline, git worktree list and make help. Confirm main is clean. Baseline artifacts are in artifacts/dx2/{w0,w1,w2,w3}/. Preserve unrelated worktrees (Ravia-UI, claude-port, lane-f) and do not resume DX1.4–DX1.7.

Launch W4 on the W3 main base with the reservations and the seven W4 conditions in dx2-evidence.md:
- Lane A (.worktrees/lane-dx2-w4-a, dx/2-w4-a): Step 2.3 — ravia_layout with fake metrics and no text, image or GPU dependency. Then Step 2.4 — a dedicated consumer that loads the exact new engine and refuses stale artifacts. Investigate F25.
- Lane B (.worktrees/lane-dx2-w4-b, dx/2-w4-b): Step 1.5 — live scheduling with resource limits, serial against bounded runs on matching inputs. Registration patches for A and C.
- Lane C (.worktrees/lane-dx2-w4-c, dx/2-w4-c): Step 1.6 — app fixtures, phase separation and the two-app pilot. No parallel publishing before B's scheduler is verified. Also the missing tests in conditions 1 and 6.
- Lane D (read-only): freeze W4 expectations before inspecting A, B or C, then verify the combined candidate before and after CI.

Before launch the coordinator prepares and checks the F24 fix (Directory.Build.targets), then applies the same patch in every W4 worktree. Known intermittent failures are F14, F22, F23 and F25: record every run, and never retry a single case. Run timing trials with nothing else heavy running. Integrate serially A -> B -> C into a combined worktree. Obtain an independent auditor clear verdict and Lane D ready-to-integrate. Provision tools/ravia-model/{node_modules,vendor}, then run the serialized gates (make check-boundaries, make baseline-test, make test-native-layer, make test-lane, make ci with W3->W4 case and coverage-line reconciliation, make check-software-optout, make aot-check reporting both attempts of any timing-only retry, make aot-check-mobile).

Record evidence, W5 reservations, blockers and next steps. Keep current validation policy active until W7. Do not commit, merge or push without my approval.
```

## Session log

- 2026-12-29 · Verified W3 (`2.2` `ravia_frame`, `1.3a`/`1.3b` Integration, Rust and SQLite suites, `1.4` routes, `1.5` prototype) on tree `b2ffb13b` and integrated it as `93de27df`. The audit found a private route that skipped its real consumers, and the same mistake in routes from W1 and W2. The first `make ci` failed on a double analyzer build caused by W3. The second full run passed (5,666/5,666, `90.10%`, 0 AOT retries). Prepared W4.
- 2026-12-29 · Integrated W2 (`2.1` `ravia_geometry` + `test-native-layer`, `1.4` `boundaries.py` CI gate + `surface.py` + `cargo-package` result parser, `1.2` `Ravia.Runtime.Tests` + `Ravia.Controls.Tests`) on local `main` at `2efcd5c9` with user approval (Auditor `clear`, Lane D `ready-to-integrate`, `make check-boundaries` 12/12, `make baseline-test` 291/291, `make ci` 5,666/5,666 at `90.10%`, `make check-software-optout`, `make aot-check` `6m 12s` with 0 retries, `make aot-check-mobile` `11m 15s`, `residual=0`), preserved W2 artifacts in `artifacts/dx2/w2/`, retired W2 worktrees, and prepared W3 handoff.
- 2026-12-29 · Integrated W1 (`1.4 foundations`, `2.0`, `1.1`) on `main` at `16ca58a7` with user approval (W1 Code & Spec Auditor `clear`, Lane D `ready-to-integrate`, `make baseline-test` 257/257, `make ci` 5,664/5,664 at 90.09% with 0 lost Maps/MapLibre lines, `make aot-check` 6m 31s with 2 timing-only retries `M0`/`M3b`, `make aot-check-mobile` 10m 14s, residual=0) and released W2.

- 2026-12-29 · Integrated W0 (`DX2.0` + `1.0`) on `main` at `debbbcf9` with user approval (`make baseline-test` 228/228, `make ci` Run 2 pass in 31m 04s at 90.10% after Run 1 hit intermittent F14, live B2 proofs, Code & Spec Auditor `clear`, Lane D `ready-to-integrate`) and released W1.
- 2026-12-29 · Completed DX1.3 in `5d02e1f6` and released W0, with a [closing record](dx1-3.plan.md#12-closing-record). Reopened F14, a zero-allocation test that failed in one of two full CI runs.
- 2026-12-29 · Replaced serial stage ordering with [eight waves](lanes/README.md#wave-schedule). Native and managed work begin together in W1. [Wave records](dx2-evidence.md#wave-record) were empty at that point.
- 2026-12-29 · [Readiness audit](dx2.review.md#final-readiness-audit) covered runner evidence, CI enforcement and native dependency direction. The pending DX1.3 work has since landed.
- 2026-12-28 · Adopted the seven-layer architecture and added independence checks to DX2. Implementation remains pending.
- 2026-12-28 · Added target diagrams, area inventory, parallel test and sample stages. Managed subset experiments remain planning evidence.
- 2026-12-28 · The user replaced the remaining DX1 plan and confirmed one native library and the three levels of validation. Planning only.
