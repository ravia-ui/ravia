# Build improvement progress

**1 January 2027 · W0–W2 verified. Revised W3 awaits explicit release.** [Roadmap](roadmap.md) · [Plan](dx3.plan.md) · [Schedule](lanes/dx3.md) · [Checklist](milestones/dx3.md) · [Measurements](performance.md)

## Current handoff

- W2 is verified at `e8b5ae3f`. Check the live ref and intervening changes each session. [W2 verification](dx3-evidence.md#w2-results) covered 32 suites. The retained playback responsibilities move to W4 review.
- `28392d39` introduced concurrent Integration coverage. Only the earlier tree passed CI. The later copy change has limited proof. [Carry remaining checks](dx3-evidence.md#faster-integration-suite) into the next applicable run. While the verified ref is still `e8b5ae3f`, the intervening root Makefile change requires the full combined run even if W3 itself only changes tests.
- W3 starts with foundational contracts and the known zero-match filter issue. W4 owns DataGrid and other features together with tests and selection. W5 addresses incremental builds, W6 execution costs and W7 final acceptance.
- Physical devices, DRM, Windows, Linux, live Billing/FCM, F22/F23 and Video F1–F5 remain open. No new baseline campaign. Preserve unrelated worktrees.

## Next-session prompt

```text
I authorize starting DX3 W3 only. Act as integration coordinator and begin
implementation. Read AGENTS.md, doc/02-architecture-and-rendering.md and
doc/build-improvement/{progress.md,performance.md,dx3.plan.md,lanes/dx3.md,
milestones/dx3.md,dx3-evidence.md}.

Check main, status, worktrees and refs/ravia/verified-integration. Record the
task base, intervening changes, W3 release and file owners. Preserve unrelated
work. Use saved measurements. Do not repeat baseline benchmarks.

Agree on shared types, lifetimes and dependencies. Run parallel lanes where
capacity allows. A owns rendering contracts, B runtime, C platform adapters
and D independent verification. The coordinator owns shared wiring and the
make test-lane zero-match fix, including plain and stale-report cases.
Move each responsibility with its tests, build wiring and selection. Split
projects only for proven dependency benefits. Leave feature work for W4.

Use focused and affected or reduced lane checks. Review existing evidence
before requesting more runs. Carry forward the Makefile change in 28392d39
if still above the verified ref. It requires full combined verification.
Complete review and fixes, update evidence and handoff, then obtain approval
before the final run and commit. No W4 release, merge, push, worktree removal
or verified-ref advancement without explicit approval.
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

- 2027-01-01 · **Made the Integration suite faster.** Its groups run in the repository and in two copies at the same time. 12.5 min instead of 17 in `make ci`, and about 10 min expected after faster copying. No test lost. The user replaced the full run with one `make ci`. [Results](dx3-evidence.md#faster-integration-suite).
- 2027-01-01 · **Verified DX3 W2 on `main`.** Integration classes are grouped and contained, the general suite is split, FE-01 is 0 and Video has 66 new lifecycle cases. Five review rounds, D ready to commit, 23 of 23 checks. Three more tests cover five lines that the split had lost. [Results](dx3-evidence.md#w2-results).
- 2027-01-01 · **Committed DX3 W1 (`7b8f3758`, tree `555e253e`), advanced `refs/ravia/verified-integration` to `7b8f3758`, landed pre-W2 validation speedups (`43b8e422`), cleaned ~5.0 GB of disposable outputs, and released DX3 W2.** `7b8f3758` combined Lanes A/B/C + `keep_results.py` + `native_flavor.py` after 6 rounds of `gpt-6.3-astra` (`high`) review, 28/28 unkept full-wave gates (`5,698/5,698` managed at `90.09%`, 22/22 `native_flavors`, Rust `520`/`569`/`6`, `637/637` baseline, `boundaries` PASS, `2,172` docs, `residual=0`), and Verifier D **`ready-to-commit`**; W1 lane worktrees `.worktrees/lane-dx3-w1-{a,b,c}` were removed. Before W2, `43b8e422` delivered Tier 1 + Tier 2 speedups + both W1 hygiene follow-ups (`make baseline-test` `648/648` `529.9 -> 104.2 s`, `package.verify-three` `1,203.9 -> 574.8 s`, `android.adapter-consumers` `434.5 -> 205.3 s`, wave `28 -> 23` checks, shared wave Rust session `residual=0`); full verification of `43b8e422` is deferred to W2's full wave run.
- 2026-12-31 · **Fixed both packaging failures in `f29fe881` and a test stand-in in `371da5fa`.** Only the affected checks ran again, and all pass. The verified ref moved to `371da5fa` with a one-time exception by the user. New rules: one full run per wave on `main`, as the last step before the commit, and passed results are kept after a fix.
- 2026-12-31 · **Put DX3 W0 on `main` as `2125506f` and ran the full gates.** `make ci` and 22 of 24 extras pass. The optional pack and the Three package check fail because of older packaging defects, so the verified ref did not move. Full gates now run once per integrated commit instead of also in each lane.
- 2026-12-31 · **Built the DX3 W0 candidate.** Three lanes and an independent verifier recorded the baseline, froze 59 forbidden edges behind the 14 known exceptions, replaced the exemptions by ID with exact guards, and gave all 5,692 cases a source and all but 18 a destination. It also fixed an older race in the opt-in scheduler, which failed the first `make baseline-test`. No product test, product code or scheduler default changed. [Results and limits](dx3-evidence.md#w0-results).
- 2026-12-31 · **Completed and activated DX2 W7 (V1 → V2 → V3) on local `main` at `789a11a5` (tree `aea713fa`).** Lane D froze V1–V3 expectations (`lane-d-freeze.md`), cleared V1 (`ready-for-v2-approval`, alongside fresh-context `ravia-code-review` `clear`: 16-area/80-module reconciliation, Condition 2 Option A, `29/29` paired cold/warm routes incl. runtime-reachable Web map `IsMounted` mutation, `B1`–`B8` + rollback + baseline-conflict drills `9/9`, unified delayed-activation policy diff), and cleared V2 (`ready-to-activate`: two consecutive green 14-gate full runs `9b017c00` & `4954a7e3` on exact clean `789a11a5`, `5,692/5,692` C# at `90.11%`, Rust `520`/`569`/`6`, `508/508` baseline, `57/57` model, `2,172` docs, `0` Run 1 / `3` Run 2 timing-only AOT retries reported, `residual=0`). At V3 atomically seeded `refs/ravia/verified-integration` at `789a11a5` without editing the verified tree, verified post-seed `make affected-plan` + disposable combined-change integration, and recorded activation in this separate follow-up docs commit.
