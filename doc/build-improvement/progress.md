# Build improvement progress

**1 January 2027 · DX3 W2 is verified on `main`. Next: a faster Integration suite. The rest of W3 is not released.** [Detailed plan](dx3.plan.md) · [Wave assignments](lanes/dx3.md) · [Checklist](milestones/dx3.md) · [Evidence](dx3-evidence.md#w2-results) · [W0 ledger](dx3-w0-ledger.md) · [Review](dx3.review.md)

## Current handoff

| Item | State |
|---|---|
| W2 | **Verified.** FE-01 is 0, 32 suites, 5,764 cases in the full run and three more after it. 23 of 23 checks passed, then the 12 affected ones after three new tests ([results](dx3-evidence.md#w2-results)) |
| Verified ref | `7b8f3758`. To move to the W2 commit with the user's approval |
| Open scopes | Physical devices, DRM, Windows, Linux, live Play Billing and FCM credentials, F22 and F23 |
| Follow-ups | Video problems F1 to F5 (F1 and F3 first). `make test-lane` exits 0 if its filter matches nothing. The lane worktrees `.worktrees/lane-dx3-w2-{a,b,c}` can be removed with the user's approval |
| Next | Make the Integration suite faster and time it. Then decide the rest of W3 with the user |

**Decided by the user on 1 January 2027.** (1) The next wave starts with a faster Integration suite: its groups run at the same time in separate copies of the repository. It is not built yet. (2) A wave without product changes gets a smaller final run. (3) The checking tools grow only for a real problem. Points 2 and 3 are rules in [AGENTS.md](../../AGENTS.md). Timing belongs to the next wave, not to W2.

**Open.** The scope and release of the rest of W3. Proposal: next, a filter that runs only the Integration classes that use DataGrid for DataGrid edits. Continue only if the measured time drops.

DX3 keeps public Video compatibility and allows bounded `make affected` scheduling defaults only after each group proves faster, safe and equivalent (W4).

## Next-session prompt

```text
Continue DX3 after W2. Read AGENTS.md and doc/build-improvement/{progress.md,
dx3-evidence.md}. Inspect main, status, recent history, worktrees and
refs/ravia/verified-integration.

First task, approved: make Ravia.Integration.Tests faster. It takes about 17 of the
38 minutes of make ci. Run its five groups (tools/validation/integration_groups.json)
at the same time in separate copies of the repository, because their builds write to
the same bin and obj folders. Keep every test and its coverage. Start with a small
trial of two groups and stop if it does not save clear time. Measure on a quiet
machine: the suite alone before and after, then make ci once as part of the final run.
Also time make affected for the DataGrid radius edit of W0
(artifacts/dx3/w0/scripts/route-edits.json) once, in a disposable clone.

Then ask me about the rest of W3. Proposal: a filter that runs only the Integration
classes that use DataGrid. Do not start it before I agree. Follow the rules in
AGENTS.md for a smaller final run and for small checking tools.

Leave the worktrees Ravia-UI, claude-port and lane-f alone. Ask before you commit,
push, remove a worktree, release W3 or move refs/ravia/verified-integration.
Physical devices, DRM, Windows and Linux stay unverified.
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

- 2027-01-01 · **Verified DX3 W2 on `main`.** Integration classes are grouped and contained, the general suite is split, FE-01 is 0 and Video has 66 new lifecycle cases. Five review rounds, D ready to commit, 23 of 23 checks. Three more tests cover five lines that the split had lost. [Results](dx3-evidence.md#w2-results).
- 2027-01-01 · **Committed DX3 W1 (`7b8f3758`, tree `555e253e`), advanced `refs/ravia/verified-integration` to `7b8f3758`, landed pre-W2 validation speedups (`43b8e422`), cleaned ~5.0 GB of disposable outputs, and released DX3 W2.** `7b8f3758` combined Lanes A/B/C + `keep_results.py` + `native_flavor.py` after 6 rounds of `gpt-6.3-astra` (`high`) review, 28/28 unkept full-wave gates (`5,698/5,698` managed at `90.09%`, 22/22 `native_flavors`, Rust `520`/`569`/`6`, `637/637` baseline, `boundaries` PASS, `2,172` docs, `residual=0`), and Verifier D **`ready-to-commit`**; W1 lane worktrees `.worktrees/lane-dx3-w1-{a,b,c}` were removed. Before W2, `43b8e422` delivered Tier 1 + Tier 2 speedups + both W1 hygiene follow-ups (`make baseline-test` `648/648` `529.9 -> 104.2 s`, `package.verify-three` `1,203.9 -> 574.8 s`, `android.adapter-consumers` `434.5 -> 205.3 s`, wave `28 -> 23` checks, shared wave Rust session `residual=0`); full verification of `43b8e422` is deferred to W2's full wave run.
- 2026-12-31 · **Fixed both packaging failures in `f29fe881` and a test stand-in in `371da5fa`.** Only the affected checks ran again, and all pass. The verified ref moved to `371da5fa` with a one-time exception by the user. New rules: one full run per wave on `main`, as the last step before the commit, and passed results are kept after a fix.
- 2026-12-31 · **Put DX3 W0 on `main` as `2125506f` and ran the full gates.** `make ci` and 22 of 24 extras pass. The optional pack and the Three package check fail because of older packaging defects, so the verified ref did not move. Full gates now run once per integrated commit instead of also in each lane.
- 2026-12-31 · **Built the DX3 W0 candidate.** Three lanes and an independent verifier recorded the baseline, froze 59 forbidden edges behind the 14 known exceptions, replaced the exemptions by ID with exact guards, and gave all 5,692 cases a source and all but 18 a destination. It also fixed an older race in the opt-in scheduler, which failed the first `make baseline-test`. No product test, product code or scheduler default changed. [Results and limits](dx3-evidence.md#w0-results).
- 2026-12-31 · **Completed and activated DX2 W7 (V1 → V2 → V3) on local `main` at `789a11a5` (tree `aea713fa`).** Lane D froze V1–V3 expectations (`lane-d-freeze.md`), cleared V1 (`ready-for-v2-approval`, alongside fresh-context `ravia-code-review` `clear`: 16-area/80-module reconciliation, Condition 2 Option A, `29/29` paired cold/warm routes incl. runtime-reachable Web map `IsMounted` mutation, `B1`–`B8` + rollback + baseline-conflict drills `9/9`, unified delayed-activation policy diff), and cleared V2 (`ready-to-activate`: two consecutive green 14-gate full runs `9b017c00` & `4954a7e3` on exact clean `789a11a5`, `5,692/5,692` C# at `90.11%`, Rust `520`/`569`/`6`, `508/508` baseline, `57/57` model, `2,172` docs, `0` Run 1 / `3` Run 2 timing-only AOT retries reported, `residual=0`). At V3 atomically seeded `refs/ravia/verified-integration` at `789a11a5` without editing the verified tree, verified post-seed `make affected-plan` + disposable combined-change integration, and recorded activation in this separate follow-up docs commit.
