---
name: session-handoff
description: >-
  Close out a Ravia UI work session by syncing doc/roadmap/progress.md,
  doc/roadmap/roadmap.md, doc/roadmap/lanes/README.md, and the active
  doc/roadmap/milestones/m<N>.md file against live git state, checking off
  verified steps/slices/waves, trimming the session log, and generating a
  ready-to-paste prompt for the next session. Use at the end of a milestone,
  slice, or work session before starting a fresh chat.
---

# Session Handoff (`RaviaUi`)

Use this skill at the end of a slice, milestone, or work session to keep `doc/roadmap/` 100% accurate and hand off cleanly to a fresh session without losing context. **Docs-only** — never edit product code or run `git commit` unless the user explicitly asks.

## Checklist

```text
Session handoff:
- [ ] 1. Inspect live git state (`git branch --show-current`, `git log -n 5 --oneline`, `git status --short`)
- [ ] 2. Read `doc/roadmap/progress.md`, `doc/roadmap/roadmap.md`, `doc/roadmap/lanes/README.md`, `doc/roadmap/milestones/README.md`, and the active `doc/roadmap/milestones/m<N>.md`
- [ ] 3. Verify what is truly complete & gate-verified vs. still in flight / uncommitted
- [ ] 4. Update `doc/roadmap/milestones/m<N>.md`, `doc/roadmap/roadmap.md`, `doc/roadmap/lanes/README.md` (§1.4 Live Parallel Wave Roadmap), and `doc/roadmap/progress.md` (plus `known-issues-later.md` if needed)
- [ ] 5. Run `make clean-temp` to reclaim disposable coverage/AOT/mobile/docs/packaging caches (gates already delete their own Rust output, and `artifacts/rust-kept` keeps `make build*` output; never touch active sibling-lane worktrees or `/tmp/ravia-lane-f-*`)
- [ ] 6. Print a concise summary of changes and the copy-pasteable next-session prompt directly in chat
```

## Rules

1. **Ground everything in live git state:** Never guess commit hashes, branch names, or clean/dirty working-tree status. Always run `git log -n 5 --oneline` and `git status --short` first.
2. **Tick `[x]` strictly when verified:** Only check off a step, slice, or done-when item when it is complete **and** verified at integration (`make ci` + applicable `make aot-check`, `make docs`, and other extras green on `main`; current mandatory full gates remain active until DX2 W7 V3 confirms activation and seeds `refs/ravia/verified-integration`). After W7 V3 activation, a `make affected` task pass records explicit outstanding integration obligations and stays `🟡` until Coordinator serial integration on `main` passes full gates and (with user approval) advances `refs/ravia/verified-integration`. Never commit, push, remove worktrees, or advance `refs/ravia/verified-integration` unless explicitly approved.
3. **Follow [`doc/roadmap/milestones/README.md`](../../../doc/roadmap/milestones/README.md) lean-file rules:**
   - Collapse a slice's `§2` steps to a **single summary line** (`title`, `plan link`, `commit hash`) once committed; keep open/uncommitted steps expanded as checkboxes.
   - Keep the header `Status` row to **one line** (no multi-line changelog in the header).
   - Record newly discovered work in `§4` (with `F<N>` IDs) and locked decisions in `§5`; archive closed `§4` rows when the table grows long while keeping `F`-numbers reserved.
4. **Keep [`doc/roadmap/progress.md`](../../../doc/roadmap/progress.md) crisp:**
   - **§1 Snapshot:** Update `Updated` (today's date + 1-line summary), `Branch`, `Last commit` (short SHA + subject), `Uncommitted` (exact summary or `None`), `Current milestone`, `Next step`, and `Tests` (exact recorded gate metrics — never fabricate unrun checks).
   - **§2 Milestones & §3 Done:** Sync milestone statuses (`⬜` / `🟡` / `✅`) and commit hashes.
   - **§4 Next:** Keep only the next **1–2 concrete steps**.
   - **§5 Known issues and open points:** Keep only active day-to-day issues; move cross-milestone/future items to [`doc/roadmap/known-issues-later.md`](../../../doc/roadmap/known-issues-later.md) and remove resolved rows.
   - **§7 Session log:** Prepend the newest session entry on top (2–4 concise bullets with commit SHA and verified metrics). Keep **at most the last 5 entries**; drop older ones.
   - **§8 Prompt for the next session:** Regenerate a self-contained copy-paste prompt (see template below).
5. **Sync [`doc/roadmap/roadmap.md`](../../../doc/roadmap/roadmap.md) and [`doc/roadmap/lanes/README.md`](../../../doc/roadmap/lanes/README.md):**
   - Update the affected milestone's `*Status: ...*` line in `roadmap.md` whenever its status or commit hashes change (`⬜` → `🟡` → `✅`). If moving into a milestone that only has an outline (`M5`–`M7`), note in `Next step` and the handoff prompt that its `milestones/m<N>.md` file should be created first against the `pt_app` reference benchmark.
   - **Always update `doc/roadmap/lanes/README.md` §1.4 Live Parallel Wave Roadmap** (and the Separate-Machine / Independent Tracks table when relevant): flip completed wave/window rows from `⬜` to `✅ Done` with their verified commit SHA and lane cell checkmarks, and mark the newly released next wave clearly so the wave table never drifts behind `progress.md`.
6. **Keep builds lean on handoff:** Run `make clean-temp` before closing out a session after heavy gates (`make ci`, `make aot-check`, `make build-mobile`, `make docs`, `make pack`, `make verify-nuget`) so disposable `TestResults`, NativeAOT `osx-arm64` intermediates, `learn/_site`, and packages do not accumulate. Gates remove their own Rust output. Never remove another active lane's worktree, its `artifacts/rust-kept`, or active `/tmp/ravia-lane-*` directories.

## Next-Session Prompt Template (`progress.md` §8 & Chat Output)

Always write the prompt into `doc/roadmap/progress.md` §8 **and** print the identical block in your chat reply so the user can copy-paste it immediately into a new chat:

````markdown
```text
You are continuing work on Ravia UI in this repository.

Start by reading, in this order:
1. AGENTS.md
2. doc/roadmap/progress.md (status, what is next, known issues)
3. doc/roadmap/roadmap.md (unified M0–M7 scope and done-when)
4. <active or next milestone file(s), e.g. doc/roadmap/milestones/m4.md>

State: branch <branch>, last commit <sha> (<short subject>). <1-2 sentence summary of completed milestones/slices and whether the working tree is clean or has uncommitted work>. Check git status and git log first.

Next task:
- <Concrete step 1 — e.g., settle §0 open forks in doc/roadmap/milestones/m4.md, plan M4a with plan-critique-loop, or resume uncommitted slice>
- <Optional concrete step 2 if conditional>

Rules: follow all AGENTS.md invariants (0 B steady-state GC, NativeAOT with zero trim/AOT warnings, 0.0% idle CPU, zero Microsoft.Maui.Controls, ≤ 1,000 LOC per non-test file); do not commit or push unless I ask; use the session-handoff skill to update doc/roadmap/{progress.md,roadmap.md,lanes/README.md,milestones/m<N>.md} when a slice, wave, or session wraps up.
```
````

## Output Format

Close with:
1. **Updated Files:** Bulleted list with clickable `file://` links summarizing what boxes/statuses were updated.
2. **Next-Session Prompt:** The exact copy-pasteable `text` code block.
3. **Git Note:** Remind the user that doc edits are ready to commit (do not commit automatically unless requested).
