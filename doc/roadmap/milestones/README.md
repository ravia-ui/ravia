# Milestone progress files

One file per active or upcoming milestone (`m3.md`, `m4.md`, …), created when a milestone starts or is ready to plan. [`../progress.md`](../progress.md) keeps the snapshot, cross-milestone known issues, and session log, and points here for detail. Milestone scope and "done when" stay in [`../roadmap.md`](../roadmap.md); detailed implementation plans stay in [`../../plans/`](../../plans/).

## Structure of a milestone file

1. **Header table:** status (⬜ / 🟡 / ✅ with one line of state), updated date, spec links.
2. **"Done when"** quoted from [`../roadmap.md`](../roadmap.md).
3. **§0 Before starting (rules & open forks):** invariants, architectural questions, and user forks to settle before planning slices.
4. **§1 Slices:** one row per slice — contents, plan file, status, commits.
5. **§2 Steps per slice:** checklist per slice covering planning (`plan-critique-loop`), implementation phases, `implement-review-fix`, `make ci` / `make aot-check` / `make docs`, and commit. An unplanned slice has one line until its plan is locked.
6. **§3 Order and next step.**
7. **§4 Work found during planning and building:** items discovered in critiques, reviews, or builds, with source, target slice, and status (`Open` / `Planned` / `Done`). Add rows immediately.
8. **§5 Decisions taken in the milestone:** locked user decisions with date and where they are recorded.
9. **§6 Done-when check:** the roadmap's "done when" split into checkable items.

## Keeping the files short

Every planning and review agent reads the active milestone file, so keep it lean:

- **Collapse a slice's §2 steps once committed:** keep one line per committed slice (title, plan link, commit hash) plus any still-open step.
- **Archive closed §4 rows** to `archive/m<N>-work-found-closed.md` when a milestone grows; keep `F`-numbers reserved.
- **No changelog in the header:** keep the Status row to one line.
- **Tick `[x]` only when done and verified** (gates green or hand check recorded).
