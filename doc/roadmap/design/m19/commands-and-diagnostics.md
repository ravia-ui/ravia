# Workspace commands, diagnostics and deterministic replay

[Design status and shared gates](../README.md) · [M19 checklist](../../milestones/m19.md) · [Contract and blocking tests](../../m19-professional-workspaces.plan.md#must-fail-matrix)

**Scheduled design.** API examples are proposals. Apply the M19 plan and its serial proofs before relying on them.

## One command across several controls

**Proposed API.** Register a typed command ID, label, search terms, shortcut, availability query and static execution handler at setup. A control references the ID and displays the current binding. The session owns the document and selection. Avoid capturing them in render-time lambdas.

| Surface | Example of the same workspace operation |
|---|---|
| Toolbar | Show Move panel for the active tab |
| Context menu | Resolve the tab under the menu when opened |
| Command palette | Search “move panel”, announce availability and current shortcut |
| Keyboard | Enter the same destination picker, navigate by arrow and confirm |
| Status and breadcrumbs | Show the active workspace, panel and pending operation |

Use compact M16 scope styling, semantic labels, focus trapping and focus return. Preserve the originating visual scope on deferred menus. A third party registers typed commands without adding control-specific shortcut listeners.

## Routing

**Locked.** Use the existing shortcut controller. Resolve the active modal first, then the focused editor, then the workspace. Keep IME and text composition authoritative. Detect ambiguous bindings within a context at registration. Availability and execution must refer to the same target. Revalidate before dispatch if focus or selection changed.

1. With text composition active, exercise the platform undo chord. The workspace document history must remain unchanged.
2. Close composition, focus an editable timeline and repeat. The focused editor claims undo once. A toolbar command executes the same handler for that target.
3. Open a modal destination picker. Escape closes the picker and restores tab focus. It must not also cancel an unrelated editor.
4. Remove a target while its menu is open. Disable stale execution. A panel lacking a destination factory cannot float through any command path.

## Diagnostics data flow

**Implementation choice.** Allocate a numeric event ring at session setup. A record can carry a sequence, relative timestamp, frame ID, cause, logical target ID, phase, duration and bounded payload index. Preserve dropped counts. Resolve human labels on demand outside producers. Do not allocate an event object or serialize on the render path.

Collect invalidation → component render → layout → submission alongside capture owner, gesture arbitration and style origin. Selecting a slow frame should reveal which component was invalidated, which property changed and whether it forced layout. A sample adapter can feed [Visualization](../m18/visualization.md) from completed snapshots. Exclude diagnostic surfaces from their own sampling. Closing the profiler detaches subscriptions and stops wakeups. Diagnostics stays independent of the visualization package.

## Replay experiment

Use test-only synthetic data. E12b adds controlled clock and independent modifier transitions around IRaviaDriver. Preflight viewport, appearance, target identity, input capability and required adapters before sending events. Stop with the unsupported reason if native interaction cannot be represented.

| Relative time | Input | Checkpoint |
|---|---|---|
| 0 ms | Focus the test clip and press | Correct logical target |
| 16 ms | Move past threshold | Exactly one capture |
| 32 ms | Press bypass modifier and move | Guide disappears |
| 48 ms | Release modifier and move within snap radius | Guide returns |
| 64 ms | Release pointer | One history entry, capture cleared |
| 80 ms | Undo | Original bounds and selection |

Advance the test clock explicitly. Compare model and focus snapshots before optional visual comparisons. Fail on identity mismatch or incomplete required trace. Redact typed text and credentials. Exclude document content and native surfaces from exports. Visual checkpoints and failed-test sequences require explicit test opt-in. **Deferred** production recording.

## Acceptance

T4/T5/T7/T8. Compare command invocation counts, menu availability and focus across pointer and keyboard paths. Inject an unsupported adapter, dropped records, a stale ID and sensitive input. Confirm no partial replay on failed preflight, no sensitive export, bounded producer cost, zero warmed allocation and idle silence.

## Implementation mapping

E12a (M19b.1), B12a (M19a.3), C12b (M19a.4), E12b (M19c), C12c (M19b.2), D12b (M19a.5), E12d (M19e). Follow the [slice order and ownership](../../milestones/m19.md#2-steps-per-slice). Record the applicable example, failure case and result under the existing test IDs.
