# Build improvement progress

**30 December 2026 · ✅ W0 (`debbbcf9`/`012fdbbf`), W1 (`16ca58a7`/`3a77a3e4`), W2 (`2efcd5c9`/`7417d0b8`), W3 (`93de27df`/`bc882c0c`), and W4 (`903884c9`) are complete on `main` (Stages 1 & 2 closed). W5 is released (Shared preparation first).** [Canonical architecture](../02-architecture-and-rendering.md#canonical-ravia-architecture) · [Target diagrams](dx2-architecture.md) · [Roadmap](roadmap.md) · [Implementation plan](dx2.plan.md) · [Checklist](milestones/dx2.md) · [Ownership](lanes/README.md)

## Current handoff

W4 is integrated on local `main` as `903884c9` (base `bc882c0c`, verified tree `4f7d6c4f0a9f69e166d0d21e907b4678408e3a80`, closing Stages 1 and 2). It fixes F24 (`Directory.Build.targets`) and F25 (`ravia-native-stamp.py` `.cargo-lock`), extracts `native/ravia_layout` (`2.3`, `10/10` tests, `95.23%` coverage) with golden parity tests and solver consumer routes, adds `Ravia.Engine.Tests` + `engine_probe.py` (`2.4`), lands live bounded scheduling (`1.5`, opt-in until W7; warm-matched trials `plain` `30.87 s → 23.44 s → 21.11 s` and `instrumented` `100.33 s → 60.69 s → 43.96 s`), lands the 6-phase sample pilot (`1.6`, 21-entry catalog, unified `sample.shared.build`, serial publish default fallback), and completes all 7 W4 conditions. Hardened through 6 rounds of independent cross-model review (`claude-opus-5-6`, `high`: **`clear`**, all 34 findings resolved, `0` open). Final gates on exact committed tree: `make baseline-test` `474/474`, `make ci` `5,677/5,677` at `90.10%` (`residual=0`), `make check-software-optout`, `make aot-check` (quiet-host Run 2 pass with 1 timing-only retry `M2c` after Run 1 M0 p95 miss), `make aot-check-mobile` (`4/4` heads). W4 worktrees and branches are removed; artifacts are in `artifacts/dx2/w4/`. **Blocker:** none. **Next:** W5 Shared Preparation on `main` FIRST, then W5 lanes (`3.1a`, `3.1b`, `3.3`, `D`). W2–W4 are on local `main`, unpushed. Current validation policy remains unchanged until W7.

| Work | Evidence or next action |
|---|---|
| DX1.0 baseline | Verified `0c089e3e` in [the original register](evidence.md#dx10-main-review) |
| DX1.1 cleanup and DX1.2 preview | Verified `52cdf27b` and `16f15bb4` in [the review](evidence.md#dx-w1-main-review) |
| DX1.3 | ✅ Complete, `5d02e1f6`. Accepted by the user, see [the DX2 entry record](dx2-evidence.md#1-entry-record). Read its unchecked items during DX2.0. |
| Later DX1 work | Superseded, including the grouped migration draft in the runner worktree |
| DX2 | ✅ W0–W4 on local `main` (Stages 1 & 2 closed). W5 [reserved](dx2-evidence.md#wave-record) and released (Shared preparation first), not started. |

When reconciling overlapping documentation, keep the DX2 index, roadmap, checklist and lane order. Preserve DX1.3 measurements and decisions as dated history. Keep pending code under its original owner. Do not replace these files with older copies from a runner branch. Preserve F16 timing history and the [other findings](milestones/dx1.md#4-work-found-during-planning-and-building). Recheck current results before calling any outstanding failure fixed.

## Next-session prompt

```text
Continue DX2 in RaviaUi at Wave W5 on the verified main base (W4 code 903884c9 plus its docs closeout). Read AGENTS.md, the canonical architecture in doc/02-architecture-and-rendering.md, and doc/build-improvement/{progress.md,lanes/README.md,dx2.plan.md,dx2-architecture.md,milestones/dx2.md,dx2-evidence.md}. Follow the W0–W7 schedule strictly.

Check git status, git log -6 --oneline, git worktree list and make help. Confirm main is clean. Baseline artifacts are in artifacts/dx2/{w0,w1,w2,w3,w4}/. Preserve unrelated worktrees (Ravia-UI, claude-port, lane-f) and do not resume DX1.4–DX1.7.

W5 MUST start with Coordinator Shared Preparation on main BEFORE branching W5 lane worktrees (per lanes/README.md and dx2.plan.md §5):
1. Isolate shared custom-font registration callbacks (native/ravia_native/src/atlas_fonts.rs -> svg_raster.rs) behind a facade registration helper routing both in-memory and file paths from ffi_m5a.rs, preserving deduplication across contexts, epoch invalidation, explicit global clearing, and the two-context test (tests_m5a2.rs:1041).
2. Audit native/ravia_native/build.rs and assign target-gated OS framework link directives (ImageIO, CoreGraphics, CoreText, CoreFoundation, CoreVideo, IOSurface, objc) to their exact owning service crates with zero duplicate or missing linkage.
3. Freeze borrowed service contracts (ravia_frame / metrics / render input seams), verify the Shared Preparation base with focused Rust/macOS/iOS checks, and record the verified Prep SHA before creating W5 lane worktrees.

After the verified Prep SHA, launch W5 with the reservations in dx2-evidence.md (integration order: Shared prep -> A -> B -> C; Coordinator owns tools/validation/** registration in W5 while B extracts typography):
- Lane A (.worktrees/lane-dx2-w5-a, dx/2-w5-a): Step 3.1a — native/ravia_images (image decoding, SVG, CPU staging, cancellation/purge) with zero dependency on ravia_text or renderers.
- Lane B (.worktrees/lane-dx2-w5-b, dx/2-w5-b): Step 3.1b — native/ravia_text (shaping, atlas, icons, fonts) with zero dependency on ravia_images or renderers. (Fallback per lanes/README.md: if B lacks Rust assignment, A implements 3.1b sequentially after 3.1a.)
- Lane C (.worktrees/lane-dx2-w5-c, dx/2-w5-c): Step 3.3 — src/Ravia.Host.Android.Core + src/Ravia.Video.Android + compatibility facade in src/Ravia.Host.Android, Ravia.App packaging, Android linked/M10 tests, lean source consumer (omitting playback), and legacy clean-feed consumer fixtures.
- Lane D (read-only): freeze W5 expectations before inspecting A, B, or C, then verify service isolation (ravia_images and ravia_text never import each other), two-context SVG font lifetime, macOS & iOS static AOT framework linkage, and Android lean + legacy consumers before and after CI.

Known open intermittent issues are F14, F22 and F23 (F24 and F25 are closed in W4): record every run honestly, and never retry a single case. Integrate serially Shared prep -> A -> B -> C into a combined worktree. Obtain an independent auditor clear verdict and Lane D ready-to-integrate. Ensure tools/ravia-model/{node_modules,vendor} is provisioned, then run the serialized gates (make check-boundaries, make baseline-test, make test-native-layer, make test-lane, make ci with W4->W5 case and coverage-line reconciliation, make check-software-optout, make aot-check reporting both attempts of any timing-only retry, make aot-check-mobile).

Record evidence, W6 reservations, blockers and next steps. Keep current validation policy active until W7. Do not commit, merge or push without my approval.
```

## Session log

- 2026-12-30 · Verified and integrated W4 (`2.3` `ravia_layout`, `2.4` `Ravia.Engine.Tests` + `engine_probe.py`, `1.5` live bounded scheduler + warm-matched trials, `1.6` 6-phase sample pilot + serial publish fallback, F24/F25 fixes, W4 conditions 1–7) on local `main` as `903884c9` (closing Stages 1 & 2). Hardened across 6 rounds of `claude-opus-5-6` (`high`) cross-model review (`clear`, all 34 findings resolved, `0` open). Final gates on exact committed tree `4f7d6c4f`: `make baseline-test` 474/474, `make ci` 5,677/5,677 at `90.10%` (`residual=0`), `make check-software-optout`, `make aot-check` (quiet-host Run 2 pass, 1 timing retry `M2c`), `make aot-check-mobile` (4/4). Retired W4 worktrees and released W5 (Shared preparation first).
- 2026-12-29 · Verified W3 (`2.2` `ravia_frame`, `1.3a`/`1.3b` Integration, Rust and SQLite suites, `1.4` routes, `1.5` prototype) on tree `b2ffb13b` and integrated it as `93de27df` (`bc882c0c` docs). The audit found a private route that skipped its real consumers, and the same mistake in routes from W1 and W2. The first `make ci` failed on a double analyzer build caused by W3. The second full run passed (5,666/5,666, `90.10%`, 0 AOT retries). Prepared W4.
- 2026-12-29 · Integrated W2 (`2.1` `ravia_geometry` + `test-native-layer`, `1.4` `boundaries.py` CI gate + `surface.py` + `cargo-package` result parser, `1.2` `Ravia.Runtime.Tests` + `Ravia.Controls.Tests`) on local `main` at `2efcd5c9` with user approval (Auditor `clear`, Lane D `ready-to-integrate`, `make check-boundaries` 12/12, `make baseline-test` 291/291, `make ci` 5,666/5,666 at `90.10%`, `make check-software-optout`, `make aot-check` `6m 12s` with 0 retries, `make aot-check-mobile` `11m 15s`, `residual=0`), preserved W2 artifacts in `artifacts/dx2/w2/`, retired W2 worktrees, and prepared W3 handoff.
- 2026-12-29 · Integrated W1 (`1.4 foundations`, `2.0`, `1.1`) on `main` at `16ca58a7` with user approval (W1 Code & Spec Auditor `clear`, Lane D `ready-to-integrate`, `make baseline-test` 257/257, `make ci` 5,664/5,664 at 90.09% with 0 lost Maps/MapLibre lines, `make aot-check` 6m 31s with 2 timing-only retries `M0`/`M3b`, `make aot-check-mobile` 10m 14s, residual=0) and released W2.
- 2026-12-29 · Integrated W0 (`DX2.0` + `1.0`) on `main` at `debbbcf9` with user approval (`make baseline-test` 228/228, `make ci` Run 2 pass in 31m 04s at 90.10% after Run 1 hit intermittent F14, live B2 proofs, Code & Spec Auditor `clear`, Lane D `ready-to-integrate`) and released W1.
