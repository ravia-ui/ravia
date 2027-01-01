# Build improvement progress

**1 January 2027 · DX3 W1 is complete and verified on `main` at `7b8f3758` (`refs/ravia/verified-integration`). Pre-W2 Tier 1 + Tier 2 validation speedups landed at `43b8e422` (targeted live checks passed; full wave deferred to W2). W2 is released and ready to start.** [Detailed plan](dx3.plan.md) · [Wave assignments](lanes/dx3.md) · [Checklist](milestones/dx3.md) · [Evidence](dx3-evidence.md#w1-results) · [W0 ledger](dx3-w0-ledger.md) · [Review](dx3.review.md)

## Current handoff

| Item | State |
|---|---|
| W1 | **Complete.** Step 1 `83728a24`; combined W1 committed and pushed as **`7b8f3758`** (tree `555e253e`, `keep_results.py compare-commit` `certifiable=true`, `kept=28`, `rerun=0`, Verifier D Pass 3 **`ready-to-commit`**). W1 lane worktrees `.worktrees/lane-dx3-w1-{a,b,c}` and branches `dx/3-w1-{a,b,c}` removed ([W1 results](dx3-evidence.md#w1-results)) |
| Verified ref | **`7b8f375822cf0524716f6cc0d4fb99f4b1c115b4`** (atomically advanced from `371da5fa` with user approval) |
| Pre-W2 speedups | Committed and pushed as **`43b8e422`** (tree `0063721c`, `HEAD` on `main`). Ships Tier 1 + Tier 2 wave speedups (`supersedes` `28 -> 23` checks, shared wave Rust session, parallel `baseline-test` `5.1×`, parallel `verify-nuget-feed.sh` & `adapters-legacy` `2.1×`, `aot_check.py`, bounded `keep_parallel.py` DAG) **and both W1 hygiene follow-ups** (`--logger trx` unconditional in `coverage:`, `smoke.py` in `verify-nuget-m16-styles.sh` & `verify-nuget-m15-external.sh`). Targeted live checks passed (`residual=0`); ***not fully verified*** until W2's full wave run on `main` ([details](dx3-evidence.md#pre-w2-validation-speedups-43b8e422)) |
| W1 baseline gates | **28/28 passed** on `7b8f3758` (`ad584d68` + docs-only records delta, `residual=0`): managed `5,698/5,698` (`90.09%`, 22/22 `native_flavors`), Rust `520`/`569`/`6` (`93.37%`/`93.46%`/`97.60%`), `baseline-test` `637/637` (`648/648` on `43b8e422` in `104.2 s`), `boundaries` PASS (`41` FE-01, `0` FE-06/07), `docs` `2,172` pages |
| Open scopes | Physical Android `R5CY744Z59A` untouched, physical iOS, live Play Billing/FCM credentials, DRM, Windows, Linux, F22/F23 (did not occur, remain open), deferred `L1`, and the unrun full-wave checks for `43b8e422` (settled by W2's full wave run) |
| Next | **Start DX3 W2** (released by user on 1 January 2027) from clean `main` HEAD (above `43b8e422`) against verified ref `7b8f3758` |
| Before W2 lanes | Resolve open W2 rows in [Decisions needed](dx3-w0-ledger.md#decisions-needed) (tools/diagnostics suite to reach 20 refs in `Ravia.Tests`, Apple adapters per feature suite, `M7d.Web` app suite ownership, 18 undecided cases) and have Verifier D freeze W2 expectations before implementation. (Optional small hygiene: extend `Makefile` `clean-temp` to remove `samples/*/{bin,obj}/Release/net11.0-{ios,android}*`) |
| Validation rule | Lanes run focused/affected or reduced lane checks; one full run runs once per wave on `main` before the commit via `tools/validation/keep_results.py run --no-keep` (23 deduplicated checks, shared wave Rust session, `--workers 2` default / `--serial` fallback); after a fix, `keep_results.py` keeps unaffected passed results and reruns only failed/affected checks ([AGENTS.md](../../AGENTS.md)) |

DX3 keeps public Video compatibility and allows bounded `make affected` scheduling defaults only after each group proves faster, safe and equivalent (W4).

## Next-session prompt

```text
Start DX3 W2. Act as integration coordinator. Read AGENTS.md and
doc/build-improvement/{progress.md,dx3.plan.md,lanes/dx3.md,milestones/dx3.md,
dx3-w0-ledger.md,dx3-evidence.md}. Then inspect main, status, recent history,
worktrees and refs/ravia/verified-integration (expected: 7b8f3758).

State: DX3 W1 is complete and verified on main at 7b8f3758 (refs/ravia/verified-integration),
W1 lane worktrees are removed, and W2 is explicitly released. Commit 43b8e422 on main
already shipped both W1 hygiene follow-ups (unconditional --logger trx in Makefile
coverage: and smoke.py in verify-nuget-m16-styles.sh / verify-nuget-m15-external.sh)
plus Tier 1 + Tier 2 wave validation speedups (supersedes 28 -> 23 checks, shared wave
Rust session, parallel make baseline-test / verify-nuget-feed.sh / adapters-legacy,
aot_check.py, and bounded keep_parallel.py DAG). Commit 43b8e422 passed targeted live
checks and is not fully verified yet; W2's full unkept wave run on main will verify
both 43b8e422 and W2 together.

Before dispatching W2 lanes:
- Resolve the open W2 rows of "Decisions needed" in doc/build-improvement/dx3-w0-ledger.md
  (tools/diagnostics suite sizing to hit <= 20 refs in Ravia.Tests, Apple adapter refs per
  feature suite, M7d.Web app suite ownership, and the 18 undecided cases). Follow the
  recommendations and ask me only if you want to deviate or if one changes the scope.
- Optionally include the tiny clean-temp hygiene fix for mobile Release outputs
  (samples/*/{bin,obj}/Release/net11.0-{ios,android}*).
- Have independent Verifier D freeze W2 expectations and add the W2 row to
  doc/build-improvement/dx3-evidence.md before implementation starts.

Dispatch W2 lanes A (partition integration workloads & isolate nested builds),
B (migrate remaining general tests, retire FE-01 to 0 without shifting broad deps, and
freeze destination projects/namespaces/helpers with C first), and C (compatible playback
policy / lifecycle tests per §6 deferral, owning new lifecycle test sources only; D
confirms any deferral with evidence) in their own worktrees off the clean main task base,
with Verifier D independent and one writer per shared file.

Validation: worktrees run only quick and affected checks, or the reduced lane checks from
AGENTS.md when the plan is full. Combine lanes in order A -> B -> C on main without
committing, so I can test there. Then run cross-model review and its changes, get my
approval, and run one full unkept wave verification on main via
tools/validation/keep_results.py run --no-keep as the last step before the commit.
After a fix, rerun only failed and affected checks and keep the other passed results.

Do not start W3, change public Video behavior, or enable make affected parallel scheduling
defaults (reserved for W4). Leave the worktrees Ravia-UI, claude-port and lane-f alone.
Ask before you commit, push, remove a worktree, release W3, or move
refs/ravia/verified-integration. Report F22 and F23 if they occur. Physical devices
(including R5CY744Z59A), DRM, Windows and Linux stay unverified.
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

- 2027-01-01 · **Committed DX3 W1 (`7b8f3758`, tree `555e253e`), advanced `refs/ravia/verified-integration` to `7b8f3758`, landed pre-W2 validation speedups (`43b8e422`), cleaned ~5.0 GB of disposable outputs, and released DX3 W2.** `7b8f3758` combined Lanes A/B/C + `keep_results.py` + `native_flavor.py` after 6 rounds of `gpt-6.3-astra` (`high`) review, 28/28 unkept full-wave gates (`5,698/5,698` managed at `90.09%`, 22/22 `native_flavors`, Rust `520`/`569`/`6`, `637/637` baseline, `boundaries` PASS, `2,172` docs, `residual=0`), and Verifier D **`ready-to-commit`**; W1 lane worktrees `.worktrees/lane-dx3-w1-{a,b,c}` were removed. Before W2, `43b8e422` delivered Tier 1 + Tier 2 speedups + both W1 hygiene follow-ups (`make baseline-test` `648/648` `529.9 -> 104.2 s`, `package.verify-three` `1,203.9 -> 574.8 s`, `android.adapter-consumers` `434.5 -> 205.3 s`, wave `28 -> 23` checks, shared wave Rust session `residual=0`); full verification of `43b8e422` is deferred to W2's full wave run.
- 2026-12-31 · **Fixed both packaging failures in `f29fe881` and a test stand-in in `371da5fa`.** Only the affected checks ran again, and all pass. The verified ref moved to `371da5fa` with a one-time exception by the user. New rules: one full run per wave on `main`, as the last step before the commit, and passed results are kept after a fix.
- 2026-12-31 · **Put DX3 W0 on `main` as `2125506f` and ran the full gates.** `make ci` and 22 of 24 extras pass. The optional pack and the Three package check fail because of older packaging defects, so the verified ref did not move. Full gates now run once per integrated commit instead of also in each lane.
- 2026-12-31 · **Built the DX3 W0 candidate.** Three lanes and an independent verifier recorded the baseline, froze 59 forbidden edges behind the 14 known exceptions, replaced the exemptions by ID with exact guards, and gave all 5,692 cases a source and all but 18 a destination. It also fixed an older race in the opt-in scheduler, which failed the first `make baseline-test`. No product test, product code or scheduler default changed. [Results and limits](dx3-evidence.md#w0-results).
- 2026-12-31 · **Completed and activated DX2 W7 (V1 → V2 → V3) on local `main` at `789a11a5` (tree `aea713fa`).** Lane D froze V1–V3 expectations (`lane-d-freeze.md`), cleared V1 (`ready-for-v2-approval`, alongside fresh-context `ravia-code-review` `clear`: 16-area/80-module reconciliation, Condition 2 Option A, `29/29` paired cold/warm routes incl. runtime-reachable Web map `IsMounted` mutation, `B1`–`B8` + rollback + baseline-conflict drills `9/9`, unified delayed-activation policy diff), and cleared V2 (`ready-to-activate`: two consecutive green 14-gate full runs `9b017c00` & `4954a7e3` on exact clean `789a11a5`, `5,692/5,692` C# at `90.11%`, Rust `520`/`569`/`6`, `508/508` baseline, `57/57` model, `2,172` docs, `0` Run 1 / `3` Run 2 timing-only AOT retries reported, `residual=0`). At V3 atomically seeded `refs/ravia/verified-integration` at `789a11a5` without editing the verified tree, verified post-seed `make affected-plan` + disposable combined-change integration, and recorded activation in this separate follow-up docs commit.
