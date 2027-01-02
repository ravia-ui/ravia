# Build improvement progress

**2 January 2027 · W0–W4 verified. W5 is not released.** [Roadmap](roadmap.md) · [Plan](dx3.plan.md) · [Schedule](lanes/dx3.md) · [Checklist](milestones/dx3.md) · [Measurements](performance.md)

## Current handoff

- **W4 passed its full combined wave run** on trees `092d0d1d` → `6cfa6ea9` (`22 / 22` + `5` superseded, `keep_results.py` `certifiable=True`, `5,966 / 5,966` cases across `35` suites at `90.11%` C# / `93.37%`/`93.46%`/`97.60%` Rust) after clearing Verifier D (`GO`), Fresh-Context Review (`clear`), Opus (`clear`), and Astra (`clear`, 3 rounds, 11/11 findings resolved). Committed on `main` and `refs/ravia/verified-integration` advanced. [Results, accepted timing reruns and limits](dx3-evidence.md#w4-results).
- Check live Git state before dispatch. Preserve existing unrelated worktrees (`Ravia-UI`, `.worktrees/claude-port`, `.worktrees/lane-f`) and Feeds A/B. Any commit, push, worktree removal, or verified-ref advance requires explicit user approval.
- **Before W5:** the user releases **DX3 W5 (W5.1 + W5.2)**. W5.1 unifies `ravia_native` (Three + software in one native library per target, façade Three viewport adapter, managed `RaviaEnableSoftwareRenderer` switch, one payload per target + legacy compat packages) and W5.2 reuses compatible outputs; both share **one combined W5 integration run**. Start from the [saved overlap evidence](performance.md#native-build-overlap) and split `tools/validation/boundaries.py` (`995` LOC) before adding W5 façade/Three rules.
- **Separate post-W4 issue slices (outside DX3 W5):** User approved `18-A`, `20-A` + `21-A` for standalone post-W4 slices and `19-A` for a post-DX3 mobile feature slice (tracked in `artifacts/dx3/w4/issues-18-21-triage.md`; zero edits in W4).
- Physical devices (incl. Android hardware `MediaPlayer.SeekTo` proof for Video F5), DRM, Windows, Linux, live Billing/FCM credentials, and intermittent F22/F23 remain open. No new baseline campaign.

## Next-session prompt

Sending this prompt releases DX3 W5 (W5.1 + W5.2 sharing one combined integration run). Separate post-W4 slices for issues #18–21 are not authorized unless explicitly added.

```text
Start DX3 W5 (W5.1 + W5.2) as integration coordinator. I release W5.

Read AGENTS.md and doc/build-improvement/{progress.md,dx3.plan.md §8,
lanes/dx3.md,milestones/dx3.md,dx3-evidence.md,performance.md
(“Native build overlap”)}. Check main, git status, worktrees, Feeds A/B,
and the live refs/ravia/verified-integration ref. Reuse saved
measurements — no repeated baseline benchmarks.

W5.1 and W5.2 share one combined product integration on main (no
intervening commit, full run, or verified-ref move between W5.1 and
W5.2). Before dispatching W5.1 lanes, freeze supported targets, C ABI
exports, package consumers, conditional Rust assertions, and expected
producer counts with Verifier D, and split tools/validation/boundaries.py
(995 LOC) so W5 rules stay under the 1,000-line ceiling.

Run W5.1 A–C in parallel in separate worktrees (D verifies combined
inputs):
A — Native composition: link Three and software into one ravia_native,
    move ThreeRendererShared / viewport adapter into the façade, remove
    the ravia_gpu -> ravia_three edge, add make test-native-layer
    CRATE=ravia_three and test.native.three.
B — Managed permission: RaviaEnableSoftwareRenderer switch (unset/true/
    false) in Source and Prebuilt/NativeAOT without native rebuilds;
    keep GPU default and mobile fallback off.
C — Distribution: single payload per target, legacy Ravia.Native.Three.*
    dependency-only compat packages, Android/iOS producer alignment,
    CLI/templates/Learn updates.

Hand the verified combined W5.1 patch/tree to W5.2 (A managed no-op/
invalidation, B native stamps/RAVIA_BASISU_FULL_INIT/AOT producer reuse,
C sample reuse). Keep focused/affected lane checks per AGENTS.md, clear
fresh-context review and D, and wait for my approval before the single
full unkept W5 integration run, commit, verified-ref advance, push, or
worktree cleanup. Stop at W5.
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

- 2027-01-02 · **Verified DX3 W4 on `main`.** Three parallel lanes + Verifier D (`GO`) + Fresh-Context (`clear`) + Opus (`clear`) + Astra (`clear`, 3 rounds, 11/11 resolved). Extracted `Ravia.Navigation.Tests`, `Ravia.RichText.Tests`, and `Ravia.Controls.Rendering.Tests` (cutting DataGrid affected cases `2,660 → 153`, Integration `79 → 3`), fixed Video F1–F5 preserving all 27 public types and third-party players, split Maps/MapLibre and Audio/Camera/Billing/WebView/Push modules with lean Android probes, and fixed the pre-existing M10 `ShadowGallery.Start()` counter-reset bug caught in Run 1. Certified `22/22` checks (+ 5 superseded) on `092d0d1d` → `6cfa6ea9` (`5,966/5,966` across 35 suites, `90.11%` C# / `93.37%`/`93.46%`/`97.60%` Rust, `keep_results.py` `certifiable=True`), triaged issues #18–21 separately (`18-A`, `19-A`, `20-A`, `21-A` approved for post-W4 slices), advanced `refs/ravia/verified-integration`, pushed `main`, and cleaned up W4 lane worktrees. [Results](dx3-evidence.md#w4-results).
- 2027-01-01 · **Verified DX3 W3 on `main`.** Three lanes and an independent verifier. The C#/Rust layout proof runs without hosts and controls, 15 runtime cases left the Portable suite, every dropped Android frame has an exactly-once proof, and a filter without a match fails. No C# product file changed and no project was added. 22 of 22 checks, desktop AOT after an accepted rerun. [Results](dx3-evidence.md#w3-results).
- 2027-01-01 · **Made the Integration suite faster.** Its groups run in the repository and in two copies at the same time. 12.5 min instead of 17 in `make ci`, and about 10 min expected after faster copying. No test lost. The user replaced the full run with one `make ci`. [Results](dx3-evidence.md#faster-integration-suite).
- 2027-01-01 · **Verified DX3 W2 on `main`.** Integration classes are grouped and contained, the general suite is split, FE-01 is 0 and Video has 66 new lifecycle cases. Five review rounds, D ready to commit, 23 of 23 checks. Three more tests cover five lines that the split had lost. [Results](dx3-evidence.md#w2-results).
- 2027-01-01 · **Committed DX3 W1 (`7b8f3758`, tree `555e253e`), advanced `refs/ravia/verified-integration` to `7b8f3758`, landed pre-W2 validation speedups (`43b8e422`), cleaned ~5.0 GB of disposable outputs, and released DX3 W2.** `7b8f3758` combined Lanes A/B/C + `keep_results.py` + `native_flavor.py` after 6 rounds of `gpt-6.3-astra` (`high`) review, 28/28 unkept full-wave gates (`5,698/5,698` managed at `90.09%`, 22/22 `native_flavors`, Rust `520`/`569`/`6`, `637/637` baseline, `boundaries` PASS, `2,172` docs, `residual=0`), and Verifier D **`ready-to-commit`**; W1 lane worktrees `.worktrees/lane-dx3-w1-{a,b,c}` were removed. Before W2, `43b8e422` delivered Tier 1 + Tier 2 speedups + both W1 hygiene follow-ups (`make baseline-test` `648/648` `529.9 -> 104.2 s`, `package.verify-three` `1,203.9 -> 574.8 s`, `android.adapter-consumers` `434.5 -> 205.3 s`, wave `28 -> 23` checks, shared wave Rust session `residual=0`); full verification of `43b8e422` is deferred to W2's full wave run.
- 2026-12-31 · **Fixed both packaging failures in `f29fe881` and a test stand-in in `371da5fa`.** Only the affected checks ran again, and all pass. The verified ref moved to `371da5fa` with a one-time exception by the user. New rules: one full run per wave on `main`, as the last step before the commit, and passed results are kept after a fix.
- 2026-12-31 · **Put DX3 W0 on `main` as `2125506f` and ran the full gates.** `make ci` and 22 of 24 extras pass. The optional pack and the Three package check fail because of older packaging defects, so the verified ref did not move. Full gates now run once per integrated commit instead of also in each lane.
- 2026-12-31 · **Built the DX3 W0 candidate.** Three lanes and an independent verifier recorded the baseline, froze 59 forbidden edges behind the 14 known exceptions, replaced the exemptions by ID with exact guards, and gave all 5,692 cases a source and all but 18 a destination. It also fixed an older race in the opt-in scheduler, which failed the first `make baseline-test`. No product test, product code or scheduler default changed. [Results and limits](dx3-evidence.md#w0-results).
- 2026-12-31 · **Completed and activated DX2 W7 (V1 → V2 → V3) on local `main` at `789a11a5` (tree `aea713fa`).** Lane D froze V1–V3 expectations (`lane-d-freeze.md`), cleared V1 (`ready-for-v2-approval`, alongside fresh-context `ravia-code-review` `clear`: 16-area/80-module reconciliation, Condition 2 Option A, `29/29` paired cold/warm routes incl. runtime-reachable Web map `IsMounted` mutation, `B1`–`B8` + rollback + baseline-conflict drills `9/9`, unified delayed-activation policy diff), and cleared V2 (`ready-to-activate`: two consecutive green 14-gate full runs `9b017c00` & `4954a7e3` on exact clean `789a11a5`, `5,692/5,692` C# at `90.11%`, Rust `520`/`569`/`6`, `508/508` baseline, `57/57` model, `2,172` docs, `0` Run 1 / `3` Run 2 timing-only AOT retries reported, `residual=0`). At V3 atomically seeded `refs/ravia/verified-integration` at `789a11a5` without editing the verified tree, verified post-seed `make affected-plan` + disposable combined-change integration, and recorded activation in this separate follow-up docs commit.
