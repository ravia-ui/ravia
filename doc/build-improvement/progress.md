# Build improvement progress

**31 December 2026 · DX3 W0 is on `main` at `371da5fa`, including fixes for two older packaging failures. The verified ref is at the same commit. W1 is released and has not started.** [Detailed plan](dx3.plan.md) · [Wave assignments](lanes/dx3.md) · [Checklist](milestones/dx3.md) · [Evidence](dx3-evidence.md#gates-on-main) · [W0 ledger](dx3-w0-ledger.md) · [Review](dx3.review.md)

## Current handoff

| Item | State |
|---|---|
| W0 | Committed as `2125506f`, `f29fe881` and `371da5fa`. D finds the reruns sufficient and would have preferred a full run |
| Verified ref | `371da5fa`, moved from `789a11a5` with a [one-time exception](dx3-evidence.md#reruns-after-the-fixes) |
| Gates | [All required checks passed](dx3-evidence.md#reruns-after-the-fixes), each on one of the three commits. `make ci` ran as a whole only on `2125506f` |
| Next | [Planner change before the W1 lanes](lanes/dx3.md#before-the-w1-lanes-start), then W1 |
| Before W1 | [Decisions needed](dx3-w0-ledger.md#decisions-needed), first the module for `assets/fixtures/**`, the native flavor in reports and the pre-DX3 Android feed |
| Validation rule | Lanes no longer run full gates themselves. They run once per wave, on `main`, before the commit. After a fix, only failed and affected checks run again ([AGENTS.md](../../AGENTS.md)) |

DX3 keeps public Video compatibility and allows bounded scheduling defaults only after each group proves faster, safe and equivalent.

## Next-session prompt

```text
Start DX3 W1. Act as integration coordinator. Read AGENTS.md and
doc/build-improvement/{progress.md,dx3.plan.md,lanes/dx3.md,
milestones/dx3.md,dx3-w0-ledger.md,dx3-evidence.md}. Then inspect main,
status, recent history, worktrees and refs/ravia/verified-integration
(expected: 371da5fa). W0 is complete and W1 is released. Do not repeat W0
checks before the first W1 integration.

Step 1, before any lane starts: one small tooling change, as described in
"Before the W1 lanes start" and plan section 7.
- Narrow the planner triggers for tools/Ravia.IosExports.targets and for
  additive edits of modules.json.
- Let edits of C# files under tests/ select the four
  self-tests that read them, as listed in the W0 ledger.
An independent verifier freezes the expected plans first. Check the change
with make baseline-test, make check-boundaries, the verifier's cases and a
review. Show it to me before you commit it.

Step 2: go through the open W1 rows of "Decisions needed" in the W0 ledger.
Follow the recommendations and ask me only if you want to deviate or if one
changes the scope. Then start lanes A, B and C in their own worktrees, with
the verifier independent and one writer per shared file. Beside the lanes,
build the command that records the tree hash, lists which passed results a fix
lets us keep, and runs the rest. In doubt it runs the check. It must be ready
before the first W1 integration.

Validation: worktrees run only quick and affected checks, or the reduced lane
checks from AGENTS.md when the plan is full. Combine the lanes
on main without committing, so I can test there. Then code review and its
changes, my approval, and one full run on main as the last step before the
commit. After a fix, rerun only failed and affected checks and keep the other
results. The first W1 integration needs a full run with all extras and
without kept results.

Do not start W2, change public Video behavior or enable parallel scheduling
defaults. Leave the worktrees Ravia-UI, claude-port and lane-f alone. Ask
before you commit, push, remove a worktree or move the verified ref. Report
F22 and F23 if they occur. Physical devices, DRM, Windows and Linux stay
unverified.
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

- 2026-12-31 · **Fixed both packaging failures in `f29fe881` and a test stand-in in `371da5fa`.** Only the affected checks ran again, and all pass. The verified ref moved to `371da5fa` with a one-time exception by the user. New rules: one full run per wave on `main`, as the last step before the commit, and passed results are kept after a fix.
- 2026-12-31 · **Put DX3 W0 on `main` as `2125506f` and ran the full gates.** `make ci` and 22 of 24 extras pass. The optional pack and the Three package check fail because of older packaging defects, so the verified ref did not move. Full gates now run once per integrated commit instead of also in each lane.
- 2026-12-31 · **Built the DX3 W0 candidate.** Three lanes and an independent verifier recorded the baseline, froze 59 forbidden edges behind the 14 known exceptions, replaced the exemptions by ID with exact guards, and gave all 5,692 cases a source and all but 18 a destination. It also fixed an older race in the opt-in scheduler, which failed the first `make baseline-test`. No product test, product code or scheduler default changed. [Results and limits](dx3-evidence.md#w0-results).
- 2026-12-31 · **Completed and activated DX2 W7 (V1 → V2 → V3) on local `main` at `789a11a5` (tree `aea713fa`).** Lane D froze V1–V3 expectations (`lane-d-freeze.md`), cleared V1 (`ready-for-v2-approval`, alongside fresh-context `ravia-code-review` `clear`: 16-area/80-module reconciliation, Condition 2 Option A, `29/29` paired cold/warm routes incl. runtime-reachable Web map `IsMounted` mutation, `B1`–`B8` + rollback + baseline-conflict drills `9/9`, unified delayed-activation policy diff), and cleared V2 (`ready-to-activate`: two consecutive green 14-gate full runs `9b017c00` & `4954a7e3` on exact clean `789a11a5`, `5,692/5,692` C# at `90.11%`, Rust `520`/`569`/`6`, `508/508` baseline, `57/57` model, `2,172` docs, `0` Run 1 / `3` Run 2 timing-only AOT retries reported, `residual=0`). At V3 atomically seeded `refs/ravia/verified-integration` at `789a11a5` without editing the verified tree, verified post-seed `make affected-plan` + disposable combined-change integration, and recorded activation in this separate follow-up docs commit.
- 2026-12-30 · Integrated W6 (`3.2` `ravia_paint`/`ravia_gpu`/`ravia_software` + portable platform abstractions + `snap.rs`/`direction.rs`, `FE-04`/`FE-05` retired, feature/flavor routing & `w6_acceptance.py`, `3.4` Maps/Web audit + `IsMounted` guards + 11 `ManagedOnly` tests) on local `main` as `294712b7` (tree `e031f37c`) after 3 rounds of `claude-opus-5-6` (`high`) review (`clear`, 1H + 13L resolved, `0` open), full serialized gates (`baseline-test` 496/496, `ci` 5,692/5,692 at `90.11%`, Rust 520/569/6, `aot-check` 15/15 with `0` retries, `aot-check-mobile` 4/4, `pack` 40 `.nupkg`s with real iOS/Android 0 `ravia_software` symbols, `check-software-optout` Run 2 pass, `verify-web` Run 2 pass, `verify-web-parity` 12/12, `docs` 2,172 pages, exact W5 dylib link/export parity, `residual=0`), and Lane D **`ready-to-integrate`**. Released W7 (Activation). No policy change yet.
- 2026-12-30 · Integrated W5 at `97ba6bad` after shared preparation `9c72b478`, six rounds of Neon high review, the [F14 and desktop timing fixes](dx2-evidence.md#w5-allocation-and-desktop-timing-fixes) and final verification. Released W6. No policy change.
- 2026-12-30 · Verified and integrated W4 (`2.3` `ravia_layout`, `2.4` `Ravia.Engine.Tests` + `engine_probe.py`, `1.5` live bounded scheduler + warm-matched trials, `1.6` 6-phase sample pilot + serial publish fallback, F24/F25 fixes, W4 conditions 1–7) on local `main` as `903884c9` (closing Stages 1 & 2). Hardened across 6 rounds of `claude-opus-5-6` (`high`) cross-model review (`clear`, all 34 findings resolved, `0` open). Final gates on exact committed tree `4f7d6c4f`: `make baseline-test` 474/474, `make ci` 5,677/5,677 at `90.10%` (`residual=0`), `make check-software-optout`, `make aot-check` (quiet-host Run 2 pass, 1 timing retry `M2c`), `make aot-check-mobile` (4/4). Retired W4 worktrees and released W5 (Shared preparation first).
- 2026-12-29 · Verified W3 (`2.2` `ravia_frame`, `1.3a`/`1.3b` Integration, Rust and SQLite suites, `1.4` routes, `1.5` prototype) on tree `b2ffb13b` and integrated it as `93de27df` (`bc882c0c` docs). The audit found a private route that skipped its real consumers, and the same mistake in routes from W1 and W2. The first `make ci` failed on a double analyzer build caused by W3. The second full run passed (5,666/5,666, `90.10%`, 0 AOT retries). Prepared W4.
