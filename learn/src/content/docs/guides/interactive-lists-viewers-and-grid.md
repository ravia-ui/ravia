---
title: Interactive Lists, Viewers & Grid
description: Drag-to-reorder virtualized lists, swipe actions and dismiss, resizable SplitView, an HSV ColorPicker, a pan/zoom InteractiveViewer, and DataGrid v2 (sort, resize, reorder, variable row heights, editing) in Ravia UI.
---

Ravia UI (`M8a.2b`) adds the interactive list, viewer and grid controls most apps need. All of them allocate **0 B** of GC heap in steady state, mirror correctly under RTL, and use **0% CPU when idle**: springs stop once they settle, and no timers keep running.

The `/lists-viewers-grid` page in the `Ravia.Samples.M4b` showcase demos every control on this page.

## `<ReorderableList TItem="...">`

A virtualized list (`O(visible)` nodes, even with thousands of variable-height rows) that supports drag-to-reorder:

- **Triggers:** with `Trigger="ReorderTrigger.Auto"` you drag a grip handle on pointer devices and long-press the row on touch. `Handle`, `LongPress` and `Immediate` force a single mode. `HandlePosition` puts the grip at the `Trailing` (default) or `Leading` edge, and it mirrors in RTL.
- **Drag:** the dragged row follows the pointer in an overlay proxy, and the other rows animate aside with springs. The drop target is the row under the pointer, in content space. Near the top or bottom edge (`AutoScrollEdgePt`, default 48 pt) the list scrolls by itself, and the drag survives the source row virtualizing out.
- **You own the data:** the list never changes `Items`. Apply the move in `OnReorder` with `ReorderEvent.ApplyTo(list)`. `OnReorderStart` reports the start of a drag and `OnReorderCancel` a cancel (`Escape`, a cancelled pointer, or `Cancel()`). A drop onto the original slot fires neither `OnReorder` nor `OnReorderCancel`. `CanDrag(item, index)` locks individual rows.
- **Keyboard:** focus a row and press `Space` to grab it. Each `Up` or `Down` press commits a one-step move; with a `KeySelector` focus follows the moved row (without one, focus stays at the same index). `Space` or `Enter` drops it, and `Escape` restores the original position. `Alt+Up` / `Alt+Down` move a row without grabbing it first. Screen readers announce each move (`AnnounceReorder`).

```razor
<ReorderableList TItem="TaskItem"
                 Items="@_tasks"
                 KeySelector="@SelectKey"
                 OnReorder="HandleReorder"
                 AriaLabel="Tasks"
                 Class="h-[320px]">
    <ItemTemplate Context="ctx">
        <Text Class="text-sm text-primary">@ctx.Item.Title</Text>
    </ItemTemplate>
</ReorderableList>

@code {
    private static readonly Func<TaskItem, string> SelectKey = static t => t.Id;
    private readonly List<TaskItem> _tasks = LoadTasks();

    private void HandleReorder(ReorderEvent e) => e.ApplyTo(_tasks);
}
```

## `<SwipeableRow>` and `<Dismissible>`

- **`<SwipeableRow>`** reveals `LeadingActions` / `TrailingActions` trays (`SwipeAction(Id, Label, Icon, Tone)`) when you drag horizontally. Releasing past `OpenThreshold` (50% of the tray) or flicking faster than `FlingVelocity` opens the tray. Dragging toward a side with no actions meets rubber-band resistance. `FullSwipeEdges` turns a full swipe (past `FullSwipeThreshold`, 60% of the row width) into a dismiss: the row slides out on the GPU, collapses its height with a spring, and then `OnDismissed` fires once. Tapping an action fires `OnAction` and closes the row. Tapping the row while a tray is open closes it. Bind `Revealed` to control the row from code, or call `Close()`. From the keyboard, `Alt+Left` / `Alt+Right` reveal a tray, `Escape` closes it, and `Delete` dismisses.
- **`<Dismissible>`** is the Flutter-style dismiss-only wrapper. It has a `Background` slot (plus an optional `SecondaryBackground` for the opposite edge), `Direction` (`StartToEnd`, `EndToStart` or `Horizontal`), `DismissThreshold`, and an optional synchronous `ConfirmDismiss(edge)` veto. The wrapper is focusable: when it has keyboard focus (reached with `Tab`), an unmodified `Delete` dismisses it (toward the end-to-start edge when allowed) and still asks `ConfirmDismiss`. `Backspace`, modified keys and a row that was only clicked never dismiss. Give it an `AriaLabel` that names the action.
- **Gesture arbitration:** a row inside a `TabView` or `PagerView` claims horizontal drags. A `Disabled` row, or one with nothing to reveal in that direction, passes the drag on to the pager. Mostly-vertical drags scroll the parent `<ScrollView>`.

```razor
<SwipeableRow TrailingActions="@MailActions"
              FullSwipeEdges="SwipeDismissEdges.Trailing"
              OnAction="HandleAction"
              OnDismissed="HandleDismissed"
              AriaLabel="Message from Ada">
    <Text Class="text-sm text-primary">Ada Lovelace</Text>
</SwipeableRow>

<Dismissible Direction="DismissDirection.Horizontal" OnDismissed="HandleDismissed">
    <Background>
        <Row Class="w-full h-full items-center px-4 bg-danger">
            <Text Class="text-sm text-white">Remove</Text>
        </Row>
    </Background>
    <ChildContent>
        <Text Class="text-sm text-primary">Swipe me away</Text>
    </ChildContent>
</Dismissible>
```

## Resizable `<SplitView>` (horizontal and vertical)

`SplitView` keeps its existing adaptive master/detail behavior. When `Resizable` is `false` (the default) the layout is exactly the same as before. Set `Resizable="true"` to get a draggable divider:

- **`Orientation`:** `Horizontal` (side by side, the divider uses `ResizeEw`) or `Vertical` (stacked, the divider uses `ResizeNs`). `MasterWidth` is the size of the master pane along the split axis, so it is the top pane's height when vertical.
- **Clamping:** the size stays within `MinMasterWidth`..`MaxMasterWidth` and always leaves `MinDetailWidth` for the detail pane. If the limits conflict, the minimum wins.
- **Collapse:** with `Collapsible="true"`, releasing the divider below half of `MinMasterWidth` collapses the master pane (`IsMasterCollapsed`). Two-way bind `MasterWidth` and `IsMasterCollapsed` to persist both.
- **Input:** the hit area is 8 pt on pointer devices and 44 pt on touch. Double-clicking resets the size. The divider is a focusable `Slider`: the arrow keys move it ±16 pt (`Shift` for ±64), `Home` / `End` jump to the limits, and `Enter` toggles the collapse. `Left` / `Right` mirror under RTL only in the horizontal orientation.
- **Folds:** while `AvoidDisplayFold` splits a horizontal layout across a vertical hinge, the panes stay pinned to the fold and the divider is hidden. The 280 pt master cap on `Medium` windows applies to non-resizable splits only; a resizable divider is bounded by its min/max parameters instead.

```razor
<SplitView Resizable="true"
           Orientation="SplitOrientation.Horizontal"
           Collapsible="true"
           HasDetail="true"
           @bind-MasterWidth="_masterWidth"
           @bind-IsMasterCollapsed="_collapsed"
           MinMasterWidth="160"
           MinDetailWidth="240">
    <Master>...</Master>
    <Detail>...</Detail>
</SplitView>
```

## `<ColorPicker>` and `RgbaColor`

- **`RgbaColor`** is a byte-exact RGBA record struct. `FromHsv` / `ToHsv` round-trip every 24-bit RGB value exactly. `FormatHex(Span<byte>, includeAlpha)` writes UTF-8 without allocating, and `TryParseHex` accepts 3, 4, 6 or 8 hex digits, with or without `#`. `ToColorToken()` converts the color for styles.
- **`<ColorPicker>`** shows a saturation/brightness square, a hue strip, an optional checkerboard alpha strip (`ShowAlpha`), hex and RGB inputs (`ShowHexInput`, `ShowRgbInputs`), and optional `Swatches`. `ValueChanged` fires while you drag. `OnValueCommitted` fires on release or on Enter. The picker keeps hue and saturation internally, so dragging into greys or black doesn't lose the hue. The surfaces always map physically: `Right` moves a thumb right, even under RTL.
- **`Variant="ColorPickerVariant.Compact"`** renders a swatch button that opens the picker in an anchored popover. `Escape` or an outside click closes it.

```razor
<ColorPicker @bind-Value="_brand"
             Swatches="@Presets"
             ShowRgbInputs="true"
             AriaLabel="Brand color" />

<ColorPicker Variant="ColorPickerVariant.Compact"
             @bind-Value="_accent"
             AriaLabel="Accent color" />
```

## `<InteractiveViewer>`

A pan and zoom surface for content larger than its viewport (floor plans, diagrams, images):

- **Gestures:** drag to pan (with inertia, `InertiaEnabled`), pinch or `Ctrl`/`Cmd`+wheel to zoom about the focal point, and double-tap to zoom to `DoubleTapScale` (double-tap again to reset). Double-taps that land on a clickable child (a button inside the content) are left to that child.
- **Bounds:** `MinScale` / `MaxScale` clamp the zoom. With `Constrained="true"` (default) the content's natural size is the viewport. With `Constrained="false"` give `ContentWidth` / `ContentHeight`, and `BoundaryMargin` lets the content travel that far past each edge.
- **Controller:** `InteractiveViewerController` reads `Current` (a `ViewerTransform`) and queues `Reset()`, `ZoomTo(scale, focalX, focalY)` and `PanBy(dx, dy)`, each optionally animated. `OnInteractionEnd` reports the settled transform.
- **Keyboard:** focus the viewer and use the arrows to pan, `+` / `-` to zoom and `0` to reset.
- **Reduced motion:** when the system prefers reduced motion, animated zooms and pans and release inertia jump straight to their end state.

The viewer renders its content once and moves it with a GPU transform, so panning and zooming never re-lay out the content.

```razor
<InteractiveViewer MinScale="0.5" MaxScale="4" DoubleTapScale="2"
                   Constrained="false" ContentWidth="1600" ContentHeight="1200"
                   BoundaryMargin="24"
                   Controller="@_viewer"
                   AriaLabel="Floor plan"
                   Class="w-full h-[280px]">
    <FloorPlan />
</InteractiveViewer>

@code {
    private readonly InteractiveViewerController _viewer = new();

    private void ZoomIn() => _viewer.ZoomTo(2f);
}
```

## `<DataGrid>` v2: sort, resize, reorder, row heights and editing

DataGrid v2 adds these features to the virtualized `<DataGrid>`. Every one of them is opt-in, so existing grids behave exactly as before.

| Feature | Parameters |
| --- | --- |
| Sorting | `SortMode` (`None`, `Single`, `Multiple`), `MaxSortColumns`, `@bind-SortDescriptors`, `RowComparer`, `SortVersion`, `IsColumnSortable` |
| Column resize | `CanResizeColumns`, `MinColumnWidth`, `MaxColumnWidth`, `OnColumnResize`, `AutoFitColumn(dataColumn)` |
| Column reorder | `CanReorderColumns`, `@bind-ColumnOrder`, `OnColumnReorder` |
| Row heights | `RowHeightMode` (`Fixed`, `Provided`, `Measured`), `RowHeightProvider`, `EstimatedRowHeight`, `RowHeightVersion`, `MaxRowMeasurementsPerFrame` |
| Editing | `EditTriggers`, `IsCellEditable`, `ValidateCellEdit`, `OnCellEdit`, `EditorTemplate`, `CommitOnClickOutside` |

- **Sorting:** click a header to cycle ascending → descending → unsorted. In `Multiple` mode, `Shift`+click adds or cycles a secondary level. A plain click replaces the sort. The grid sorts a row *permutation* with your `IDataGridRowComparer`, so your data is never moved or copied. Headers show an arrow and, for multi-column sorts, a priority number. From the keyboard, `Alt+S` cycles the sort of the active cell's column. In `Multiple` mode, `Alt+Shift+S` adds it as another level (in `Single` mode it acts like `Alt+S`). Both need an active cell, and screen readers announce the new direction.
- **Resize:** drag a header's trailing edge, or press `Alt+Shift+Left` / `Alt+Shift+Right` on the focused grid. Double-click the edge to auto-fit the column to its header and visible cells.
- **Reorder:** drag a header, or press `Ctrl+Alt+Left` / `Ctrl+Alt+Right` (`Cmd+Alt` on macOS) to move the active column. The grid edge-scrolls while you drag, and screen readers announce each move.
- **Row heights:** with `Provided`, an `IDataGridRowHeightProvider` returns each data row's height. With `Measured`, each row lays out at its natural height (for example, wrapping notes) and the grid caches it. At most `MaxRowMeasurementsPerFrame` rows are measured per frame, and the row at the top of the viewport stays put as heights arrive. The grid re-measures by itself after a committed edit (that row), a column resize or reorder (all rows), and horizontal scrolling that brings other columns into view (rows can only grow). Call `InvalidateRowHeight(dataRow)` when one row's content changes elsewhere (it also re-queries a `Provided` height). Measured heights are cached per **data** row, so bump `RowHeightVersion` after inserting or deleting rows.
- **Editing:** double-click, `F2` or `Enter` opens an editor over the cell (`EditTriggers`). `Enter` / `Shift+Enter` commit and move down or up, and `Tab` / `Shift+Tab` commit and move right or left. `Escape` cancels. An outside click commits (`CommitOnClickOutside`). `ValidateCellEdit` returns an error message to keep the editor open. The message shows under the editor as a status region that screen readers read out. A programmatic commit (a re-sort, column reorder, `SortVersion` change or scrolling the cell out of view) that fails validation discards the edit and closes the editor.
- **Custom editors:** an `EditorTemplate` commits with `ctx.Grid.CommitEdit(text)`. Call `ctx.Grid.SetEditText(text)` as the user types so an outside click or a programmatic commit saves the live text (otherwise they save the initial text). Inside a template, `Tab` moves focus between the template's own fields instead of committing.

### Data indices vs. display indices

Once you sort or reorder, the row and column you see are no longer the row and column of your data. Ravia keeps the two apart:

| API | Index space |
| --- | --- |
| `DataGridCellContext.RowIndex` / `ColumnIndex`, `OnCellClick`, `OnCellEdit`, `CellTextProvider`, `IDataGridRowComparer`, `IDataGridRowHeightProvider` | **Data** (your model) |
| `DataGridCellContext.DisplayRowIndex` / `DisplayColumnIndex`, the same properties on cell events | **Display** (on screen) |
| `GetDataRowIndex(display)`, `GetDisplayRowIndex(data)`, `GetDataColumnIndex`, `GetDisplayColumnIndex` | Convert between the two |
| `ScrollCellIntoView`, `BeginEdit` | **Data** |

Selection follows the data: after a re-sort, the same records stay selected and active. `DataGridCellRange` stores data corners, so read `Min`/`Max`/`Contains` only when the grid has no sort or reorder.

### The `SortVersion` contract

The grid re-sorts only when the descriptors, `RowCount`, the comparer instance or `SortVersion` change. **Bump `SortVersion` whenever you change data that a sorted column depends on** (for example, in `OnCellEdit`). Otherwise the order goes stale. While an editor is open, a re-sort commits it first.

### Copy if you retain

`SortDescriptorsChanged` and `ColumnOrderChanged` pass **grid-owned, reused views** (0 B per interaction). Binding them back with `@bind-` is fine. If you keep them anywhere else, **copy them**: their contents change on the next interaction.

```razor
<DataGrid RowCount="@_people.Count" ColumnCount="8"
          CellTextProvider="@_people"
          SortMode="DataGridSortMode.Multiple"
          RowComparer="@_people"
          SortVersion="@_sortVersion"
          @bind-SortDescriptors="_sort"
          CanResizeColumns="true"
          CanReorderColumns="true"
          @bind-ColumnOrder="_columnOrder"
          RowHeightMode="DataGridRowHeightMode.Measured"
          EditTriggers="DataGridEditTrigger.Standard"
          ValidateCellEdit="@Validate"
          OnCellEdit="HandleCellEdit"
          Class="w-full h-[360px]">
    <CellTemplate Context="ctx">
        <Text Class="text-xs text-primary px-2">@_people.Text(ctx.RowIndex, ctx.ColumnIndex)</Text>
    </CellTemplate>
</DataGrid>

@code {
    private IReadOnlyList<DataGridSortDescriptor>? _sort;
    private IReadOnlyList<int>? _columnOrder;
    private int _sortVersion;

    private void HandleCellEdit(DataGridCellEditEvent e)
    {
        if (_people.Apply(e.RowIndex, e.ColumnIndex, e.NewText)) // data indices
        {
            _sortVersion++; // re-evaluate the active sort
        }
    }
}
```
