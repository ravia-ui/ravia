# Build improvement progress

**31 December 2026 · DX3 planned. W0 has not started.** [Detailed plan](dx3.plan.md) · [Wave assignments](lanes/dx3.md) · [Checklist](milestones/dx3.md) · [Evidence](dx3-evidence.md) · [Review](dx3.review.md)

## Current handoff

The last implementation milestone was [DX2 W7](dx2-evidence.md#w7-activation-on-main). Preserve the active validation workflow and inspect the live verified ref before starting. DX3 keeps public Video compatibility and allows bounded scheduling defaults only after each group proves faster, safe and equivalent. The first implementation session covers W0 only.

## Next-session prompt

```text
Start implementing DX3 W0 only. Act as integration coordinator. Read AGENTS.md,
the canonical architecture in doc/02-architecture-and-rendering.md and
doc/build-improvement/{dx3.plan.md,lanes/dx3.md,milestones/dx3.md,dx3-evidence.md,dx3.review.md}.

Inspect main, status, recent history and worktrees. Record the task base and
live refs/ravia/verified-integration separately. Review the intervening diff
and preserve unrelated work. Reserve files and outputs before dispatch.

Run independent lanes in parallel where capacity allows. Use one tooling
checkout and keep D independent of implementation.
A — Inventory native assets, fixture readers, subprocesses and shared writers.
B — Capture the existing dependency graph, then replace FE-01/06/07 category
    exemptions with exact edge checks after the baseline is frozen.
C — Map test cases, theory rows, all four Video seek sites, public contracts
    and the two Android feed histories.
D — Freeze expected cases, coverage, timings and forbidden edges before seeing
    candidate results. Verify B1 and B2 independently.

Reproduce the 14 historical exceptions or explain any drift. Prove that new,
substituted and stale edges fail. Run make check-boundaries, make baseline-test
and all applicable AGENTS.md gates. Record evidence, review findings and
remaining obligations in the W0 checklist, evidence register and handoff.

Stop after W0. Leave test moves, playback changes and scheduler defaults for
later waves. Do not mark W0 integrated or release W1 without the required
combined verification. Obtain explicit approval before committing, merging,
pushing, removing worktrees or advancing the verified ref.
```

## DX2 closing record

| Item | State |
|---|---|
| Verified baseline (`refs/ravia/verified-integration`) | **Seeded at `789a11a5ef8ca6b2d218642073e7ba7420bd20eb`** (tree `aea713fa436f836256eaa0a93070928bb51d0479`, above W6 docs closeout `0c4047a5` / W6 integration `294712b7`). Seeded atomically via `changes.py advance-verified --seed` without editing the verified tree; activation recorded in this separate follow-up docs commit. No push. |
| W7 (V1 → V2 → V3) | **Complete & activated.** V1 reconciled all 16 areas / 80 modules / 129 graph nodes / 143 `.csproj` / 13 `Cargo.toml` / 10 fixtures / 21 samples, settled Condition 2 (`src/Ravia/**`) as Option A, proved `29/29` fresh paired cold/warm passing/broken/restored routes (including clean runtime-reachable Web map `IsMounted` mutation, `cs0162=False`), proved `B1`–`B8` + rollback + baseline-conflict drills (`9/9`), and aligned the unified policy diff (`ravia-code-review` **`clear`**, Lane D **`ready-for-v2-approval`**). V2 passed two consecutive 14-gate full runs on clean `789a11a5` (Lane D **`ready-to-activate`**). V3 seeded `refs/ravia/verified-integration` at `789a11a5` and verified post-seed `make affected-plan` + disposable combined-change integration. [Final verification](dx2-evidence.md#w7-activation-on-main) |
| Baseline (`artifacts/dx2/w7/`) | Run 1 (`9b017c00`) & Run 2 (`4954a7e3`) on exact `789a11a5`: `baseline-test` `508/508`, `check-boundaries` `46/46` fixtures & `69/69` consumers (`0` problems), managed CI `5,692/5,692` (`5,688` distinct, `0` lost/added vs W6 `24cb4c23`) at `90.11%` (`333,918` / `333,920` of `370,559`), Rust `520/569/6` (`93.37%`/`93.46%`/`97.60%`), model `57/57`, `docs` `2,172` pages (`0` warnings), desktop AOT (`0` Run 1 retries; `3` Run 2 timing-only retries `M2c`/`M3a`/`M3b` with both attempts logged), mobile AOT (`4/4`), software opt-out, Three flavour, `check-rust-mobile` (`11/11`), `pack` (`40` `.nupkg`s), `verify-nuget`, `check-native-modes`, `verify-web`, `verify-web-parity` (`12/12`), `whitespace`, and `clean-temp` — all **`residual=0`**. |
| Open findings & limits | [F22 and F23](milestones/dx1.md#4-work-found-during-planning-and-building) remain explicitly open (did not recur in W7 V2). Unproven scopes remain documented in [dx2-evidence.md](dx2-evidence.md#w7-activation-on-main) (Windows/Linux hosts, interactive physical iOS UI/video, licensed DRM, private `M6b.PtEngineSmoke`, live device `SurfaceTimeoutVerification`, opt-in `--schedule` & `publish_mode=serial` defaults). |
| Worktrees | `main` is clean after the W7 activation docs commit. Existing unrelated worktrees (`Ravia-UI`, `claude-port`, `lane-f`) remain preserved untouched until explicitly retired. |
| Policy | **Active three-tier validation workflow** (focused/edit `make quick` / `make test-lane` / `make test-native-layer` → affected/task `make affected BASE=<task-base>` → full serial Coordinator integration `make ci` + applicable extras on `main` advancing `refs/ravia/verified-integration` via atomic CAS). Condition 2 Option A (`src/Ravia/**` affected route non-replacing) and all core invariants remain enforced. DX1.4–DX1.7 remain permanently superseded. |

## Session log

- 2026-12-31 · **Completed and activated DX2 W7 (V1 → V2 → V3) on local `main` at `789a11a5` (tree `aea713fa`).** Lane D froze V1–V3 expectations (`lane-d-freeze.md`), cleared V1 (`ready-for-v2-approval`, alongside fresh-context `ravia-code-review` `clear`: 16-area/80-module reconciliation, Condition 2 Option A, `29/29` paired cold/warm routes incl. runtime-reachable Web map `IsMounted` mutation, `B1`–`B8` + rollback + baseline-conflict drills `9/9`, unified delayed-activation policy diff), and cleared V2 (`ready-to-activate`: two consecutive green 14-gate full runs `9b017c00` & `4954a7e3` on exact clean `789a11a5`, `5,692/5,692` C# at `90.11%`, Rust `520`/`569`/`6`, `508/508` baseline, `57/57` model, `2,172` docs, `0` Run 1 / `3` Run 2 timing-only AOT retries reported, `residual=0`). At V3 atomically seeded `refs/ravia/verified-integration` at `789a11a5` without editing the verified tree, verified post-seed `make affected-plan` + disposable combined-change integration, and recorded activation in this separate follow-up docs commit.
- 2026-12-30 · Integrated W6 (`3.2` `ravia_paint`/`ravia_gpu`/`ravia_software` + portable platform abstractions + `snap.rs`/`direction.rs`, `FE-04`/`FE-05` retired, feature/flavor routing & `w6_acceptance.py`, `3.4` Maps/Web audit + `IsMounted` guards + 11 `ManagedOnly` tests) on local `main` as `294712b7` (tree `e031f37c`) after 3 rounds of `claude-opus-5-6` (`high`) review (`clear`, 1H + 13L resolved, `0` open), full serialized gates (`baseline-test` 496/496, `ci` 5,692/5,692 at `90.11%`, Rust 520/569/6, `aot-check` 15/15 with `0` retries, `aot-check-mobile` 4/4, `pack` 40 `.nupkg`s with real iOS/Android 0 `ravia_software` symbols, `check-software-optout` Run 2 pass, `verify-web` Run 2 pass, `verify-web-parity` 12/12, `docs` 2,172 pages, exact W5 dylib link/export parity, `residual=0`), and Lane D **`ready-to-integrate`**. Released W7 (Activation). No policy change yet.
- 2026-12-30 · Integrated W5 at `97ba6bad` after shared preparation `9c72b478`, six rounds of Neon high review, the [F14 and desktop timing fixes](dx2-evidence.md#w5-allocation-and-desktop-timing-fixes) and final verification. Released W6. No policy change.
- 2026-12-30 · Verified and integrated W4 (`2.3` `ravia_layout`, `2.4` `Ravia.Engine.Tests` + `engine_probe.py`, `1.5` live bounded scheduler + warm-matched trials, `1.6` 6-phase sample pilot + serial publish fallback, F24/F25 fixes, W4 conditions 1–7) on local `main` as `903884c9` (closing Stages 1 & 2). Hardened across 6 rounds of `claude-opus-5-6` (`high`) cross-model review (`clear`, all 34 findings resolved, `0` open). Final gates on exact committed tree `4f7d6c4f`: `make baseline-test` 474/474, `make ci` 5,677/5,677 at `90.10%` (`residual=0`), `make check-software-optout`, `make aot-check` (quiet-host Run 2 pass, 1 timing retry `M2c`), `make aot-check-mobile` (4/4). Retired W4 worktrees and released W5 (Shared preparation first).
- 2026-12-29 · Verified W3 (`2.2` `ravia_frame`, `1.3a`/`1.3b` Integration, Rust and SQLite suites, `1.4` routes, `1.5` prototype) on tree `b2ffb13b` and integrated it as `93de27df` (`bc882c0c` docs). The audit found a private route that skipped its real consumers, and the same mistake in routes from W1 and W2. The first `make ci` failed on a double analyzer build caused by W3. The second full run passed (5,666/5,666, `90.10%`, 0 AOT retries). Prepared W4.
