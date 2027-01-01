# Build improvement progress

**1 January 2027 · DX3 W1 Step 1 is committed at `83728a24`, and combined W1 passed all 28 full-wave gates on uncommitted tree `ad584d68` (Verifier D `ready-to-commit`). Commit, verified-ref advancement, W1 worktree cleanup, and W2 release await explicit user approval.** [Detailed plan](dx3.plan.md) · [Wave assignments](lanes/dx3.md) · [Checklist](milestones/dx3.md) · [Evidence](dx3-evidence.md#w1-results) · [W0 ledger](dx3-w0-ledger.md) · [Review](dx3.review.md)

## Current handoff

| Item | State |
|---|---|
| W1 | Step 1 committed as `83728a24`; combined W1 (Lanes A/B/C + `keep_results.py` + `native_flavor.py`) verified on uncommitted tree `ad584d68` ([W1 results](dx3-evidence.md#w1-results)). D Pass 3 verdict: **`ready-to-commit`** |
| Verified ref | `371da5fa` (advancement to W1 commit awaits explicit user approval after commit) |
| Gates | **28/28 passed** on tree `ad584d68` (`keep=28, run=0, certifiable=true`, `residual=0`; 27/28 on Attempt 1, `package.verify-three` passed Attempt 2 via `keep_results.py` after documented timing-only `StyledConsumerApp` spike; `aot.desktop` had 2 permitted timing-only retries `M2a`/`M3a`). Managed `5,698/5,698` (`90.09%`, 22/22 `native_flavors`), Rust `520`/`569`/`6` (`93.37%`/`93.46%`/`97.60%`), `baseline-test` `637/637`, `boundaries` PASS (`41` FE-01, `0` FE-06/07), `docs` `2,172` pages |
| Open scopes | Physical Android `R5CY744Z59A` untouched, physical iOS, live Play Billing/FCM credentials, DRM, Windows, Linux, F22/F23 (did not occur, remain open), deferred `L1` |
| Next | Commit W1 on `main`, compare commit tree via `keep_results.py compare-commit`, advance `refs/ravia/verified-integration`, remove `.worktrees/lane-dx3-w1-{a,b,c}`, and decide W2 release (each with explicit user approval) |
| Before W2 | Review W2 rows in [Decisions needed](dx3-w0-ledger.md#decisions-needed) (tools/diagnostics suite to reach 20 refs in `Ravia.Tests`, Apple adapters per feature suite, M7d.Web app suite, 18 undecided cases) plus W1 follow-ups (always emit `--logger trx` in `coverage:`, wrap `verify-nuget-m16-styles.sh:311` with `smoke.py`) |
| Validation rule | Lanes run focused/affected or reduced lane checks; one full run runs once per wave on `main` before the commit; after a fix, `tools/validation/keep_results.py` keeps unaffected passed results and reruns only failed/affected checks ([AGENTS.md](../../AGENTS.md)) |

DX3 keeps public Video compatibility and allows bounded scheduling defaults only after each group proves faster, safe and equivalent.

## Next-session prompt

```text
Start DX3 W2 (only after confirming W1 is committed on main, refs/ravia/verified-integration
points to the W1 commit, and W2 is explicitly released). Act as integration coordinator.
Read AGENTS.md and doc/build-improvement/{progress.md,dx3.plan.md,lanes/dx3.md,
milestones/dx3.md,dx3-w0-ledger.md,dx3-evidence.md}. Inspect main, status, recent history,
worktrees and refs/ravia/verified-integration.

Before dispatching W2 lanes:
- Resolve the open W2 rows of "Decisions needed" in doc/build-improvement/dx3-w0-ledger.md
  (tools/diagnostics suite sizing, Apple adapter refs per feature suite, M7d.Web suite
  ownership, and the 18 undecided cases).
- Include the two small W1 evidence follow-ups: always emit --logger trx in Makefile's
  coverage: target and wrap tools/verify-nuget-m16-styles.sh:311 with smoke.py.
- Have independent Verifier D freeze W2 expectations before implementation.

Dispatch W2 lanes A (integration workload partitioning & nested-build isolation),
B (migrate remaining general tests and retire FE-01 without shifting broad deps), and
C (compatible playback policy / lifecycle tests per §6 deferral) in their own worktrees
with one writer per shared file. Use tools/validation/keep_results.py for tree-hash
recording and selective reruns after fixes; run one full wave verification on main after
review and user approval before commit.

Do not start W3, change public Video behavior, or enable parallel scheduling defaults.
Leave the worktrees Ravia-UI, claude-port and lane-f alone. Ask before you commit, push,
remove a worktree, release W3, or move refs/ravia/verified-integration. Report F22 and F23
if they occur. Physical devices (including R5CY744Z59A), DRM, Windows and Linux stay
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

- 2027-01-01 · **Completed DX3 W1 verification on uncommitted tree `ad584d68` above Step 1 commit `83728a24`.** Combined Lanes A (`Ravia.Samples.M10.Tests`, `Ravia.Three.Video.Tests`, 17 neutral assets in `assets/fixtures/`, `FE-06`/`FE-07` -> `0`), B (5 isolated sample suites, `tests/SharedData/`, 0 sample refs in `Ravia.Tests`, `FE-01` `46 -> 41`, M16 startup + negative hidden `_ravia_` + deterministic HotReload/ImageCache tests), C (5 Android adapters on `Ravia.Host.Android.Core`, Feed A + Feed B parity probes), and Coordinator (`keep_results.py`, `native_flavor.py`). Cleared 6 rounds of `gpt-6.3-astra` (`high`) cross-model review (`H1–H27`/`M1–M25` fixed, `L1` deferred) and Verifier D Pass 2 (`GO`). Unkept 28-check full wave run passed 27/28 on Attempt 1 and 28/28 after keeping 27 checks and rerunning only `package.verify-three` following a timing-only `StyledConsumerApp` spike (`5,698/5,698` managed at `90.09%`, 22/22 `native_flavors`, Rust `520`/`569`/`6`, `baseline-test` `637/637`, `boundaries` PASS, `docs` `2,172` pages, `residual=0`; 2 timing-only retries in `aot.desktop` reported). Verifier D Pass 3 issued **`ready-to-commit`**. Awaiting user approval for commit, verified-ref advancement, W1 worktree cleanup, and W2 release.
- 2026-12-31 · **Fixed both packaging failures in `f29fe881` and a test stand-in in `371da5fa`.** Only the affected checks ran again, and all pass. The verified ref moved to `371da5fa` with a one-time exception by the user. New rules: one full run per wave on `main`, as the last step before the commit, and passed results are kept after a fix.
- 2026-12-31 · **Put DX3 W0 on `main` as `2125506f` and ran the full gates.** `make ci` and 22 of 24 extras pass. The optional pack and the Three package check fail because of older packaging defects, so the verified ref did not move. Full gates now run once per integrated commit instead of also in each lane.
- 2026-12-31 · **Built the DX3 W0 candidate.** Three lanes and an independent verifier recorded the baseline, froze 59 forbidden edges behind the 14 known exceptions, replaced the exemptions by ID with exact guards, and gave all 5,692 cases a source and all but 18 a destination. It also fixed an older race in the opt-in scheduler, which failed the first `make baseline-test`. No product test, product code or scheduler default changed. [Results and limits](dx3-evidence.md#w0-results).
- 2026-12-31 · **Completed and activated DX2 W7 (V1 → V2 → V3) on local `main` at `789a11a5` (tree `aea713fa`).** Lane D froze V1–V3 expectations (`lane-d-freeze.md`), cleared V1 (`ready-for-v2-approval`, alongside fresh-context `ravia-code-review` `clear`: 16-area/80-module reconciliation, Condition 2 Option A, `29/29` paired cold/warm routes incl. runtime-reachable Web map `IsMounted` mutation, `B1`–`B8` + rollback + baseline-conflict drills `9/9`, unified delayed-activation policy diff), and cleared V2 (`ready-to-activate`: two consecutive green 14-gate full runs `9b017c00` & `4954a7e3` on exact clean `789a11a5`, `5,692/5,692` C# at `90.11%`, Rust `520`/`569`/`6`, `508/508` baseline, `57/57` model, `2,172` docs, `0` Run 1 / `3` Run 2 timing-only AOT retries reported, `residual=0`). At V3 atomically seeded `refs/ravia/verified-integration` at `789a11a5` without editing the verified tree, verified post-seed `make affected-plan` + disposable combined-change integration, and recorded activation in this separate follow-up docs commit.
- 2026-12-30 · Integrated W6 (`3.2` `ravia_paint`/`ravia_gpu`/`ravia_software` + portable platform abstractions + `snap.rs`/`direction.rs`, `FE-04`/`FE-05` retired, feature/flavor routing & `w6_acceptance.py`, `3.4` Maps/Web audit + `IsMounted` guards + 11 `ManagedOnly` tests) on local `main` as `294712b7` (tree `e031f37c`) after 3 rounds of `claude-opus-5-6` (`high`) review (`clear`, 1H + 13L resolved, `0` open), full serialized gates (`baseline-test` 496/496, `ci` 5,692/5,692 at `90.11%`, Rust 520/569/6, `aot-check` 15/15 with `0` retries, `aot-check-mobile` 4/4, `pack` 40 `.nupkg`s with real iOS/Android 0 `ravia_software` symbols, `check-software-optout` Run 2 pass, `verify-web` Run 2 pass, `verify-web-parity` 12/12, `docs` 2,172 pages, exact W5 dylib link/export parity, `residual=0`), and Lane D **`ready-to-integrate`**. Released W7 (Activation). No policy change yet.
- 2026-12-30 · Integrated W5 at `97ba6bad` after shared preparation `9c72b478`, six rounds of Neon high review, the [F14 and desktop timing fixes](dx2-evidence.md#w5-allocation-and-desktop-timing-fixes) and final verification. Released W6. No policy change.
- 2026-12-30 · Verified and integrated W4 (`2.3` `ravia_layout`, `2.4` `Ravia.Engine.Tests` + `engine_probe.py`, `1.5` live bounded scheduler + warm-matched trials, `1.6` 6-phase sample pilot + serial publish fallback, F24/F25 fixes, W4 conditions 1–7) on local `main` as `903884c9` (closing Stages 1 & 2). Hardened across 6 rounds of `claude-opus-5-6` (`high`) cross-model review (`clear`, all 34 findings resolved, `0` open). Final gates on exact committed tree `4f7d6c4f`: `make baseline-test` 474/474, `make ci` 5,677/5,677 at `90.10%` (`residual=0`), `make check-software-optout`, `make aot-check` (quiet-host Run 2 pass, 1 timing retry `M2c`), `make aot-check-mobile` (4/4). Retired W4 worktrees and released W5 (Shared preparation first).
- 2026-12-29 · Verified W3 (`2.2` `ravia_frame`, `1.3a`/`1.3b` Integration, Rust and SQLite suites, `1.4` routes, `1.5` prototype) on tree `b2ffb13b` and integrated it as `93de27df` (`bc882c0c` docs). The audit found a private route that skipped its real consumers, and the same mistake in routes from W1 and W2. The first `make ci` failed on a double analyzer build caused by W3. The second full run passed (5,666/5,666, `90.10%`, 0 AOT retries). Prepared W4.
