---
name: cross-model-review
description: >-
  Review finished, uncommitted work (usually a slice that landed on main) with a
  second model in its own Orca session, fix the findings in this session, and
  repeat with the same reviewer until no critical, high or medium finding is open.
  Use when the user asks for cross-model-review or names a reviewer model.
---

# Cross-model review (`RaviaUi`)

This session is the **implementer**: it fixes findings and runs the gates. The **reviewer** is a separate Orca session on the model the user names. It works in Claude Code, Antigravity and Codex; use only plain shell commands and Orca.

```text
Use cross-model-review, reviewer: neon
Use cross-model-review, reviewer: opus, effort: high, include: low, scope: src/Ravia.Compiler
```

| Option | Default |
|---|---|
| `reviewer` | This session's own harness and model, in a fresh session. Ask if you cannot tell which model you are |
| `effort` | The harness default (pass `--effort` only when the user gives one) |
| `include: low` | Off. Low findings are listed, and the user decides at the end |
| `scope` | All uncommitted changes in this checkout |

| Reviewer | `--agent` | `--model` |
|---|---|---|
| `opus` | `claude` | `claude-opus-5-6` |
| `neon` | `antigravity` | `gemini-4-neon` |
| `astra` | `codex` | `gpt-6.3-astra` |

Look up any other name with `orca agent models`. If several harnesses offer it, ask which one to use. Never substitute a different model silently.

## Rules

- **Never commit, push, stage, stash or reset.** The user tests and approves the result.
- **One side works at a time.** While a review runs, do not edit, build or test. Tell the user not to edit this checkout either.
- **The reviewer is read-only.** Orca cannot enforce this, so compare tree IDs (below) around every review.
- **The reviewer never runs whole suites.** It may run affected tests only, when reading cannot settle a finding or a fix. The implementer runs the full gates once, at the end.
- **Findings are claims to verify, not orders.** Check each against the source, `AGENTS.md` and the active plan's Closed decisions.

## Tree ID

This prints an ID for the exact state of all tracked and untracked files. It does not touch the real index, the files or the history.

```bash
tmp=$(mktemp)
cp "$(git rev-parse --git-path index)" "$tmp"
GIT_INDEX_FILE="$tmp" git add -A && GIT_INDEX_FILE="$tmp" git write-tree
rm -f "$tmp"
```

- Same ID before and after a review: no project file changed.
- `git diff <old-id> <new-id>`: exactly what changed between two rounds, new files included.

## Procedure

### 1. Prepare

1. Load Orca's guide with `orca skills get orchestration` and follow it for every Orca command, including which executable to use. If Orca is unavailable, say so and stop.
2. Resolve the reviewer and options. Confirm the scope is not empty with `git status --short`.
3. Check that no other session is editing this checkout (`orca worktree ps`). If one is working there, ask the user before starting.
4. Create `.local/reviews/<yyyy-mm-dd>-<slug>/` (git ignores it). Keep the briefs, the reports and a `ledger.md` there: tree IDs, the reviewer's dispatch ID, and each finding's ID, severity, status and evidence. Read the ledger again if your context was compacted.

### 2. First review

1. Write `brief-r1.md` from the template below and record the tree ID.
2. Start the reviewer, then **end your turn**. Orca wakes you when the report is ready; do not poll.
   Pass the checkout path as shown: `--worktree current` means the workspace this chat was opened in, which can be a different checkout.

```bash
orca orchestration worker-start --environment local --worktree "path:$(git rev-parse --show-toplevel)" --keep-open \
  --agent <agent> --model <model> --task-title 'Cross-model review' --spec-file <brief-r1.md>
```

### 3. Read the report

1. Compute the tree ID again. If it changed, stop: show the user `git diff --stat <before> <after>` and ask how to continue. Do not revert anything, because the edit may be the user's or another session's.
2. Save the full report as `report-r<N>.md` and update the ledger.
3. If in-scope files are listed as not covered, send the reviewer back for them. A review with unread files is never clear.

### 4. Fix or reject

- **Valid critical, high or medium** (and low with `include: low`): make the smallest fix, with a regression test for every bug.
- **Invalid:** reject with `path:line` evidence and change nothing.
- **Contradicts a locked decision:** leave it for the user.
- Run focused checks while iterating (`make quick BASE=<task-base>`, `make test-lane PROJECT=... FILTER=...`, or `make test-native-layer CRATE=... [FILTER=...]`, plus `make fmt && make lint` when needed). Do not run the full suite between review rounds.

### 5. Re-check with the same reviewer

Write `brief-r<N>.md` with the old and new tree IDs, each finding's fix or rejection evidence, and the test commands with their results. Record the tree ID, send, and end your turn:

```bash
orca orchestration send --environment local --to dispatch:<dispatch_id> \
  --subject 'Re-check fixes, round <N>' --body-file <brief-r<N>.md>
```

Use the latest dispatch ID the receipts give. If a receipt says `started_fresh`, the reviewer lost its context: send it the previous reports too, and mention this in the summary.

Return to step 3. The loop ends when no critical, high or medium finding is open. **Stop and ask the user** when:

- the reviewer still upholds a finding after seeing your rejection evidence once, or
- critical, high or medium findings are still open after 5 rounds.

### 6. Final gates

Current mandatory full gates (`make ci` + applicable extras) remain active until DX2 W7 V3 confirms activation and seeds `refs/ravia/verified-integration`. Because `cross-model-review` normally reviews an integration candidate on `main`, follow "One full run per integrated result" in `AGENTS.md`: run the reduced lane checks during the review. For the combined work of a wave, when the review is clear and the user has approved the result, run `make ci` plus all extras of the plan against `refs/ravia/verified-integration` once on the uncommitted files on `main`, and record their tree hash (*Full run once per wave* in `AGENTS.md`). If code changes after the full run, send that diff to the reviewer (step 5) and apply *Keep passed results*. Until all required checks have passed, report the work as *not fully verified*. Then commit. Show the user any change made after the approval first. Finish with `dotnet build-server shutdown`. Never advance `refs/ravia/verified-integration` without explicit user approval.

### 7. Summary

```text
Review: <model> · <N> rounds · CLEAR | NOT CLEAR (open: <n> critical, <n> high, <n> medium)
Fixed: ...            Rejected, reviewer agreed: ...
Needs your decision: ...
Open low: L1 path:line ..., L2 ...
Gates: make ci ..., make aot-check ...
```

List every open item with its ID, `path:line` and one-line consequence. If nothing is open, say that everything is OK. Say plainly if a gate failed or was skipped.

If low findings are open, ask: fix **all**, **some** (which IDs) or **none**? If the user picks any, continue at step 4 with the same reviewer. Otherwise run `orca orchestration worker-release` for the reviewer.

## Reviewer brief, first round

```text
You are a read-only code reviewer in <absolute checkout path>. Another session wrote this code and will fix what you find.

Read first: AGENTS.md, .agents/roles/ravia-code-review.md, .agents/skills/ravia-csharp/SKILL.md
(and ravia-rust/SKILL.md if native/ changed), and the active plan: <path or none>.

Scope: <all uncommitted changes | paths>
  git status --short
  git diff HEAD
  git ls-files --others --exclude-standard   (read these files in full)
For a large diff, go project by project until every file in scope is covered.

Do not edit, format, stage, commit or stash anything. Do not start other agents.
Tests: read first. Run only the affected tests, and only when reading cannot settle a finding:
  make test-lane PROJECT=<test project> FILTER=<filter>
  make test-native-layer CRATE=<approved crate> [FILTER=<filter>]
Never run make ci, test, coverage, lint, aot-check, docs or an unfiltered test project.
The implementer runs those. The quality gates in AGENTS.md are not your job.

Report every critical, high and medium finding, with no limit on their number, then the lows.
Use the role's format, and also give:
- an ID per finding that stays the same in later rounds (C1, H1, M1, L1)
- files covered, and in-scope files not covered
- every build or test command you ran, or "none"
- a last line: "verdict: clear" (no open critical, high or medium, all files covered) or "verdict: changes needed"
Put the full report in your worker_done message. Finding bugs is a succeeded outcome.
```

## Reviewer brief, later rounds

```text
Round <N>. Same rules: read-only, affected tests only.
Changes since your last review:  git diff <old-id> <new-id>
<finding ID: fixed, how, regression test | rejected, path:line evidence>
Tests already run: <commands and results>. Do not repeat them without a reason.

For each earlier finding answer: resolved, still open (why), or rejection accepted.
Then review the changes and their direct callers for new problems, using new IDs.
Finish with the commands you ran and the same verdict line.
```
