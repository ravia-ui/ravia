# M19 — Professional workspaces and developer tools

**Detailed designs** · [Docking, floating panels and durable restoration](design/m19/docking.md) · [Workspace commands, diagnostics and deterministic replay](design/m19/commands-and-diagnostics.md) · [Timeline reference application and editable source template](design/m19/timeline-reference.md)

[Milestone checklist](milestones/m19.md) · [Independent critique](m19-professional-workspaces.review.md) · [Wave 12](lanes/README.md)

**Scheduled design, 2026-12-20.** Rearrange and restore a keyboard-accessible workspace, recover a floating panel after its window closes, inspect and replay an interaction, then build an editable Timeline template without a framework timeline dependency. Examples describe the target API. No implementation or measurements are implied.

## Example usage

```razor
<DockSpace Layout="@Workspace">
    <DockPanel Id="scene" Title="Scene"><SceneTree /></DockPanel>
    <DockPanel Id="viewport" Title="Canvas"><DrawingSurface Document="@Document" /></DockPanel>
    <DockPanel Id="properties" Title="Properties"><PropertyInspector Target="@Selected" /></DockPanel>
    <DockPanel Id="timeline" Title="Timeline"><Timeline Document="@Project" /></DockPanel>
</DockSpace>
```

Timeline and SceneTree are app-owned. Drag Properties to the left, detach it when supported, close that window and restart. Restore a single reachable panel with the same bound model. Use the keyboard to repeat the operation.

**Window ownership in the example (D12a, C12b, T2).** Inline child content alone supports same-window docking. For the detach demonstration register a static destination factory for `properties` against the stable panel ID and pass the app model through the destination session. Render a fresh inspector under the destination's appearance provider. Disable detach for a panel without a factory and reject the equivalent keyboard command before releasing capture. Test a failed destination mount and a successful return to a differently styled source window.

## Decisions and implementation contract

### Docking and persistence, M19a

- Optional Ravia.Docking consumes Controls, public M15 fragments and M16 styles. Keep platform services behind [IWindowManager](../../src/Ravia.Bridge/IWindowManager.cs) and [restoration](../../src/Ravia.Bridge/IRestorationState.cs) adapters. No dependency on Three, Drawing, Inspector or the timeline template. App composition owns optional panels.
- DockSpace registers stable panel IDs and optional static destination factories. Model an ordered tree of Split(axis, ratio, children) and Tabs(panelIds, activeId) roots per window. Maintain one location per registered open panel. Drag previews work on a bounded candidate, commit once after validating containment, uniqueness, finite ratios and minimum sizes. Collapse empty nodes and flatten redundant groups. Reject impossible drops. On constrained screens collapse to a reachable tab group. Support reorder, horizontal and vertical docking, dividers, maximize/restore, focus navigation, keyboard move actions and Escape.
- Session state belongs to a durable app model keyed by panel ID. ComponentId is host-local. Keep existing instances only when parent identity genuinely survives. Otherwise capture documented state, release pointer capture, settle IME, remount via a destination factory and restore focus by logical target after layout. Never move a fragment bound to another host. Reserve destination before transfer, keep the source authoritative until success and roll back on failure. Serialize transfers. Reattach to the main window on secondary close. Unsupported hosts use local docking.
- Persist only version, tagged node types, axes, child counts, stable IDs, ordering, active tab, split ratios and logical window bounds using a bounded typed codec. No delegates, generational IDs or document content. Validate depth, counts and sizes before mutation. Reject corrupt or incompatible versions, prune unknown panels, attach new ones to a default group and clamp to available displays. Debounce saves after commits. Keep a last-good layout. Round-trip nested mixed-axis splits. Studio opts into `RestorationOptions.PersistAcrossDesktopLaunches` on [macOS](../../src/Ravia.Host/MacOS/Bridge/MacOsRestorationHostSource.cs). Register a participant, use the host’s FlushSnapshot after committed workspace changes and at orderly shutdown outside the frame loop, and relaunch with the same app identifier. A captured byte array alone proves no durability. Validate workspace inclusion under entry and total quotas before replacement. Keep the prior valid snapshot on failure. Require a macOS restart test and fake-host failure tests. Windows/Linux restart checks follow M9 availability. Report transient-only support elsewhere. Test DPI changes, stale monitor IDs and missing platform services.

- **Bounded commits (C12a, T1, T7).** Reserve candidate storage before the drag. Validate the candidate and swap preallocated buffers on acceptance. Exhaustion keeps the active tree unchanged. Measure the drop and rollback as well as pointer movement. Copy into a reserved save buffer before asynchronous persistence, coalesce later requests and never serialize from a live mutable tree or inside input dispatch.

### Commands and diagnostics, M19b–c

- Reuse [shortcuts](../../src/Ravia/Interaction/InteractionController.Shortcuts.cs) and focus trapping. Typed command IDs support execute, availability, searchable labels and shortcut presentation. Resolve active modal before focused editor before workspace. Preserve IME and text undo priority, detect ambiguous bindings at registration, and guarantee one execution per accepted gesture. Use the M16 compact scope for toolbar, palette, context menu, status, breadcrumbs and property panels.
- Keep producer costs bounded with preallocated numeric event records, dropped-record counts and explicit start/stop. Capture rendering phases, invalidation causes, active capture, gesture conflict decisions, layout and style origins. Feed an optional sample visualizer through a snapshot adapter. Exclude diagnostic surfaces from their own sampling. Disable background work on closure.
- Replay logical targets, modifier changes, timestamps relative to a controlled clock, viewport and appearance identifiers via [IRaviaDriver](../../src/Ravia.Testing/Driver/IRaviaDriver.cs). E12b supplies a test-host adapter for clock advancement and independent modifier transitions absent from IRaviaDriver. Preflight capabilities before dispatching any event. Stop on identity mismatch or unsupported native interaction. Default to synthetic input, redact typed text and credentials, exclude user content and native surfaces from exports. Record test-only visual checkpoints and optional failed-test frame sequences with explicit capture opt-in. No production input recording by default.

### Application source templates, M19d

```sh
ravia add component timeline --dry-run
ravia add component timeline
```

- Delegate to a new AddCommand.Component.cs partial and extend the existing add command with a bundled, versioned template manifest. Validate known names, target project, package compatibility, namespace and path containment, including symlinks. Preview all files and required references before writing. Fail atomically on collisions. Repeating an unchanged install is a no-op. Never replace edited application code. Keep package installation explicit.
- Emit Components/Timeline/{Timeline.cs,Timeline.Rendering.cs,Timeline.Interaction.cs,TimelineDocument.cs,TimelineClip.cs} and compile in a clean sample. Model integer frames, half-open clips, stable IDs and per-track order. Normalize view time through the M18 time scale. Reuse M17 capture, snap and history for moving and trimming. Drag the playhead, zoom at pointer, pan, toggle visibility and edit Bézier easing. Cap visible work, preserve at least one frame and group each drag into one edit. Use deterministic synthetic preview assets. One thousand clips is a benchmark workload, never a promise of throughput.
- No Ravia.Timeline package, codec, playback engine or project format in core. Evaluate further templates (nodes, waveforms, diagrams, photo editing) only after multiple real consumers expose stable shared behavior.

## File tree and reuse map

- **A** src/Ravia.Docking/{Model,Views,Hosting,Restoration}/. Reuse [SplitView](../../src/Ravia.Controls/Adaptive/SplitView.cs), [TabView](../../src/Ravia.Controls/Tabs/TabView.cs), [drag sessions](../../src/Ravia/Interaction/DragSessionManager.cs) and M15 owner rules.
- **A** src/Ravia.Cli/Commands/AddCommand.Component.cs, src/Ravia.Controls/{Commands,Workspace}/, src/Ravia.Cli/Templates/Timeline/, src/Ravia.Testing/Driver/InteractionReplay.cs. **M** [AddCommand](../../src/Ravia.Cli/Commands/AddCommand.cs), CLI resource registration, [profiling](../../src/Ravia.Diagnostics/Profiler/DiagnosticsProfilerCollector.cs) and platform adapters if tests expose gaps. Reuse M18 plots in the sample only.

**Out of scope** — A general IDE, universal timeline control, app media semantics, permanent telemetry collection, additional native window backends or new CSS features.

### Closed decisions

| Decision | Choice | Status | Reason |
|---|---|---|---|
| Scope | Professional workspaces and developer tools | Accepted | User-approved sequence after M15 |
| New packages | Ravia.Docking | Provisional | Verify isolated dependency graph at sync |
| API spellings and budgets | Examples and bounds above | Provisional | Compile fixtures and baseline before parallel work |
| Execution | C12a ∥ D12a ∥ E12a → B12a ∥ C12b ∥ E12b → C12c ∥ D12b ∥ E12c → E12d | Provisional | Each parallel row works against the previous merged base |

## Phased steps and file ownership

**M19.0** follows M18 isolated package and Studio checks. Register Docking and the Studio workspace sample. Freeze panel IDs, session ownership, schema limits, command contracts, host adapter fakes and replay fixtures. Inventory existing controls, tools, shortcuts and CLI destinations.

**A** samples/Ravia.Samples.M19/{Program.cs,Lane*/}, tests/Ravia.Tests/Lane?M19*Tests.cs and corresponding Web/compiler fixtures, learn/snippets/Ravia.Learn.Snippets/M19Snippets.cs and doc/benchmarks/m19.md. **M** RaviaUi.slnx and relevant build, package and Learn indexes in serial integration. **A** project files under src/<package>/<package>.csproj for the new packages above. **D** none. Paths below narrow the work for each slice. Create cohesive partials and keep non-test files ≤1,000 lines.

| Wave | Owner | Implementation surface | Verification |
|---|---|---|---|
| 12A | C12a · Docking model | `src/Ravia.Docking/Model/` | T1, T2 |
| 12A | D12a · Window integration | `src/Ravia.Docking/Hosting/, src/Ravia.Host/` | T2, T3 |
| 12A | E12a · Command infrastructure | `src/Ravia.Controls/Commands/` | T4, T7 |
| 12B | B12a · Browser workspace parity | `tests/Ravia.Web.Tests/, src/Ravia.Web/Rendering/` | T1, T3 |
| 12B | C12b · Dock interactions | `src/Ravia.Docking/Views/` | T1, T2 |
| 12B | E12b · Profiler and replay | `src/Ravia.Diagnostics/, src/Ravia.Testing/` | T5, T7 |
| 12C | C12c · Workspace controls | `src/Ravia.Controls/Commands/, src/Ravia.Controls/Workspace/` | T4, T7 |
| 12C | D12b · Restore workspace | `src/Ravia.Docking/Restoration/` | T1, T3 |
| 12C | E12c · Editable component templates | `src/Ravia.Cli/Commands/, src/Ravia.Cli/Templates/, src/Ravia.Cli/Ravia.Cli.csproj` | T6, T7 |
| Close | E12d · Workspace validation | `tools/pack-nuget.sh, learn/` | T1–T8 |

## Must-fail matrix

| ID | Block if |
|---|---|
| T1 | Invalid IDs, cycles, impossible minima, corrupt restore or cancelled drops partially mutate layout |
| T2 | Panel transfer loses its model, duplicates its owner, leaks capture or fails to restore focus |
| T3 | Unavailable floating windows or missing displays strand panels or discard a valid saved session |
| T4 | Shortcut conflicts swallow text edits, dispatch twice or leave a keyboard-inaccessible operation |
| T5 | Replay diverges without an explicit unsupported marker, records secrets or recursively profiles itself |
| T6 | Scaffolding overwrites files, escapes the project, silently adds dependencies or generates a broken app |
| T7 | Drag previews, drops, rollback, command dispatch or timeline scrubbing allocate after warmup, exceed bounds or poll while idle |
| T8 | Clean package or template smoke, restore, accessibility, Web, AOT or docs gates fail |

## Edge cases and architecture risks

| Risk | Required evidence |
|---|---|
| Hidden allocations | Warm independently. Assert zero GC.GetAllocatedBytesForCurrentThread delta over representative repeated render, layout and input loops including failure boundaries within capacity. No boxing, capturing closures or per-frame strings. |
| AOT and reload | Use direct typed calls and generated static callbacks. Test Debug reload and clean Release NativeAOT. XML docs on public members. No reflection or warning suppressions. |
| Rendering and memory | Preserve arena lifetime, native ABI, HiDPI snapping, theme palette, bounded storage, thin hosts and demand-driven rendering. Check GPU, software and Web fallbacks explicitly. Compare RSS, cold start and frame time to the preceding milestone and 35–45 MB, <100 ms and 120 Hz targets. |

## Success criteria

Run the [Studio Workspace checklist](milestones/m19.md) and all eight blockers. Each slice must pass its own planning and readiness review before coding. Run fresh-context-review-loop to clear, then serial make ci (format, lint, ≥90% lines), make aot-check, make docs and make verify-web-parity. Report device gaps explicitly. Extra visual themes and larger stress fixtures are nonblocking.
