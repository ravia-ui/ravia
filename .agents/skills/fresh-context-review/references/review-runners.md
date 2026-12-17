# Review runners

Use the runner whose tools are available in the active session. Use Codex when running in Codex with the collaboration tools, or Antigravity when running in Antigravity with Swarm and board tools. Use one runner throughout a review. If the required runner or a selected reviewer model is unavailable, report the limitation and the missing review. Use any partial findings that are available and label any coordinator review as a self-review.

## Model defaults

| Workflow | Codex | Antigravity |
|---|---|---|
| Single reviewer | `gpt-6.2-sol` at `high` | `gemini-4-neon-high` |
| Loop reviewer A (runtime and engine) | `gpt-6.2-sol` at `high` | `gemini-4-neon-high` |
| Loop reviewer B (compiler, Hot Reload, and NativeAOT) | `gpt-6.3-astra` at `high` | `gemini-4-neon-high` |

Honor user overrides in the active runner's model catalog. Keep the assigned lens when changing a model. Report unavailable choices before substituting a model.

## Codex

1. **Resolve models.** Use `functions.list_agent_models` when exposed to verify the configured IDs and reasoning effort. Common overrides are Sol (`gpt-6.2-sol`) and Astra 6.3 (`gpt-6.3-astra`). Both default to `high` for these skills unless the user asks for a different supported effort.
2. **Start fresh.** Use `collaboration.spawn_agent` with a distinct `task_name`, `fork_turns: "none"`, the selected `model`, and `reasoning_effort: "high"` unless overridden. Put the complete reviewer brief in `message`. Have the reviewer return its full report as its final response to the coordinator. Agents share the checkout, so explicitly give each reviewer the read-only rules in the brief.
3. **Collect reports.** Wait for the full result from each required reviewer using the collaboration mailbox and `collaboration.wait_agent` as needed. For the loop, start both reviewers before waiting for either report. A missing or interrupted report leaves that review incomplete.
4. **Follow up.** Use `collaboration.followup_task` on the original reviewer with a narrow description of the fixes and the scope to recheck. Wait for its delta report. Start new agents only for a new independent round.
5. **Release.** Let finished reviewers stay idle and stop sending them tasks once released. Interrupt a running reviewer when cancellation is required.

## Antigravity

1. **Resolve models and set up Swarm.** Call `swarm(action: "models", all: true)` for the loop or when the user requests a model, and prefer the `-high` variant if the effort is unspecified (default Antigravity reviewer model: `gemini-4-neon-high` for single review and both Loop Lens A and Lens B). Recognize Antigravity model aliases such as `neon`, `argon`, and `hydrogen` via the returned catalog. Read the `swarm_pane` rules, set the Swarm title, and write `<appDataDir>/brain/<conversation-id>/.system_generated/swarm/plan.json` with `goal`, `tasks`, and `threads` after spawning. For the loop, maintain that file as each round starts and finishes.
2. **Start fresh.** Call `swarm(action: "add", ...)` with a distinct `name`, `workspace: "inherit"`, the selected `model` when applicable, and the complete reviewer `brief`. Omit `fork`. Ask each reviewer to post its full report to `@coordinator`.
3. **Collect reports.** For the initial single review, end the turn with the returned `open_board` link and resume when the reviewer posts. For the loop, use `swarm_wait(mentions_only: true, since: <last_seq>)` until both reports are posted. Read the reports with `read_board(since: <last_seq>)` and open saved output files when the board truncates a report.
4. **Follow up.** Keep eligible reviewers in `waiting` while fixing. Send the original reviewer the delta brief via `post_message`, wait with `swarm_wait`, and read the complete delta report.
5. **Release.** Call `swarm(action: "kill", name: <reviewer>)` when the workflow no longer needs that reviewer.
