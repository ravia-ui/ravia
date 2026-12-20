# Docking, floating panels and durable restoration

[Design status and shared gates](../README.md) · [M19 checklist](../../milestones/m19.md) · [Contract and blocking tests](../../m19-professional-workspaces.plan.md#must-fail-matrix)

**Scheduled design.** API examples are proposals. Apply the M19 plan and its serial proofs before relying on them.

## Compose a workspace

**Proposed API.** The app registers stable panel IDs and supplies content. Ravia.Docking uses Controls, public fragments, styles and bridge abstractions. Keep the packages used inside these panels optional.

```razor
<DockSpace Layout="@Workspace">
    <DockPanel Id="scene" Title="Scene"><SceneTree /></DockPanel>
    <DockPanel Id="viewport" Title="Canvas"><DrawingSurface Document="@Scene" /></DockPanel>
    <DockPanel Id="properties" Title="Properties"><PropertyInspector Target="@Selected" /></DockPanel>
    <DockPanel Id="timeline" Title="Timeline"><Timeline Document="@Project" /></DockPanel>
</DockSpace>
```

SceneTree and [Timeline](timeline-reference.md) belong to the app. Before the CLI template exists use sample panels. Inline fragments work locally. For Properties to float, register an additional static destination factory for its ID. Give it the destination host and the session's current selection model. Keep the original fragment bound to its author.

## Docking reference

**Implementation choice for Studio.** This is the initial arrangement of the tree below. Scene occupies the full left column. Only the right subtree is split vertically. The menu and status bar belong to the app outside the movable tree.

```text
┌───────────────────────────────────────────────────────────────────────────────┐
│ Studio    File   Edit   View                Commands     Move panel           │
├───────────────┬─────────────────────────────────────────┬─────────────────────┤
│ Scene         │ Canvas  [active]                        │ Properties          │
│ ▾ Poster      │                                         │ Material 07         │
│   Curve A     │         Drawing surface                 │ Visible    [x]      │
│   Photo       │                                         │ Roughness  .75      │
├───────────────┼─────────────────────────────────────────┴─────────────────────┤
│               │ Timeline     0s       2s       4s       6s                    │
│               │ Video 1      [ Intro  ]        [ Main            ]            │
├───────────────┴───────────────────────────────────────────────────────────────┤
│ Ready     /     Canvas focused                          Zoom 200%             │
└───────────────────────────────────────────────────────────────────────────────┘
```

| User action | Preview and committed result |
|---|---|
| Drag Properties over the center of Canvas | Highlight the tab strip. Commit creates Tabs(viewport, properties) with Properties active. Timeline keeps its height. |
| Drag the active Properties tab to the left edge of Canvas | Highlight just the proposed left region. Commit creates a horizontal split inside the upper-right subtree. Scene and Timeline stay in place. |
| Press Escape before dropping | Remove the overlay. Restore the exact previous tab order, ratios, active tab and focus. |
| Choose Move panel with the keyboard | Announce the same valid destinations and disabled reasons. Confirm uses the same candidate and returns focus to the moved panel. |
| Float Properties, then close the secondary window | Preserve selection and material edits. Restore one reachable Properties panel in the main window. |

Test each drop from a recorded layout so both a correct tree and a plausible-looking but wrongly nested tree can be distinguished. Shrink the window until the four regions cannot satisfy their minima. Keep Scene, Canvas, Properties and Timeline available by tab, with the focused panel active. Expand again and test the saved layout separately from the constrained presentation. On a host without floating support, verify every local move still works.

## Layout and drop transaction

**Locked.** Each window owns an ordered split/tab tree. Each open panel occurs once across the workspace. Separate the panel registry, durable app session and host-local mounted components. For the sample, start with this logical tree.

```text
Split(horizontal, .20)
  Tabs(scene)
  Split(vertical, .72)
    Split(horizontal, .75)
      Tabs(viewport)
      Tabs(properties)
    Tabs(timeline)
```

1. Reuse SplitView, TabView and drag sessions. A tab-center drop reorders or joins tabs. An edge creates a split on that axis. Use the same candidate builder for keyboard moves and pointer previews. Show permitted destinations, retain a focus return target and support Escape.
2. Reserve bounded candidate storage. Remove the moving ID in the candidate only. Collapse empty and redundant nodes. Resolve the destination by stable ID after collapse. Reject cycles, duplicates, unknown targets, nonfinite ratios and minimum-size violations before swapping buffers.
3. For 600 logical points after divider subtraction and minima 160 and 200, the first extent must lie in [160,400]. An available 340 cannot contain this split. Reject that drop. For a resized existing window provide a reachable tab fallback. Preserve restore state during maximize.
4. Commit once by swapping validated buffers. Escape, invalid destinations or capacity failure preserve the original tree and focus. Measure preview, rollback and drop independently.

## Moving a panel to another host

| Stage | Responsibility | Failure handling |
|---|---|---|
| Preflight | Check IWindowManager capability, factory and available bounds | Keep local docking and disable detach across all input paths |
| Reserve | Serialize transfers, reserve destination and stage layout | Source remains authoritative |
| Prepare | Settle IME, release capture, save logical focus and app-owned state | Cancel pending transfer on close |
| Adopt | Mount a fresh component from the app model under destination appearance | Dispose provisional mount, restore source and focus |
| Publish | Transfer active ownership once, retire source instance, focus after layout | Never expose two interactive owners |
| Return | On secondary close reattach to main using the same model | Use a reachable default tab if original location vanished |

Test a failed opening, close during adoption and a return between differently styled windows. Do not copy a ComponentId or fragment between hosts. On constrained/mobile and unsupported browser hosts exercise local navigation.

## Persistence and acceptance

Persist version, node tags, axes, child counts, ratios, panel IDs, tab order, active IDs and logical window bounds only. Copy into a reserved save buffer, debounce and serialize off the input path. Validate byte limits, depth, counts and restoration quotas before replacing the last good snapshot. Reject corrupt versions. Prune unknown IDs, attach new panels, clamp missing displays and reconcile changed DPI.

T1–T3/T7/T8. Use a fake host for codec and failure tests. On macOS opt into RestorationOptions.PersistAcrossDesktopLaunches, register a participant, FlushSnapshot after committed changes and at orderly shutdown outside Render. Relaunch under the same app identifier and compare the mixed-axis tree. A memory round trip alone cannot prove restart. Record transient-only support elsewhere and follow M9 availability for Windows/Linux.

## Implementation mapping

C12a (M19a.1), D12a (M19a.2), B12a (M19a.3), C12b (M19a.4), C12c (M19b.2), D12b (M19a.5), E12d (M19e). Follow the [slice order and ownership](../../milestones/m19.md#2-steps-per-slice). Record the applicable example, failure case and result under the existing test IDs.
