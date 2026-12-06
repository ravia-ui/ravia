---
title: "DataGrid (2D Virtualized Sticky-Header Grid)"
description: "Render large 2D matrices and schedules with simultaneous horizontal and vertical virtualization, sticky row/column headers, range selection, TSV copy, edge auto-scroll, and context menus at 0 B steady-state GC."
---

[`DataGrid`](/api/ravia.controls/datagrid/) (`Ravia.Controls`) renders large 2D data tables and schedule matrices (`50 × 14`, `10,000 × 200+`) using strictly **`O(visible rows × visible cols)`** arena nodes (well under `FrameArena.MaxNodes = 4096`) with **0 bytes of steady-state GC** and **0.0% idle CPU**.

## Architecture & Sticky Quadrants

`<DataGrid>` composes four synchronized quadrants over Ravia's native 2D `<ScrollView Direction="ScrollDirection.Both">`:

1. **Corner (`CornerTemplate`)** — fixed top-left cell above the row-header gutter (`RowHeaderWidth > 0` and `ShowColumnHeaders="true"`).
2. **Sticky Column Headers (`ColumnHeaderTemplate`)** — pinned top strip scrolling horizontally with the body (`0..ColumnCount-1`).
3. **Sticky Row Headers (`RowHeaderTemplate`)** — optional pinned left gutter (`RowHeaderWidth > 0`, outside `0..ColumnCount-1`) scrolling vertically with the body (`0..RowCount-1`).
4. **2D Virtualized Body (`CellTemplate`)** — `<ScrollView Direction="ScrollDirection.Both">` rendering only visible cells plus configurable overscan (`OverscanRows`, `OverscanColumns`), with scrollbars confined strictly to the body quadrant.

## Example Usage (`.ravia`)

```razor
@using Ravia.Controls
@implements IDataGridCellTextProvider

<DataGrid RowCount="@_staff.Count"
          ColumnCount="@_days.Count"
          RowHeaderWidth="140"
          HeaderHeight="36"
          RowHeight="36"
          DefaultColumnWidth="116"
          ColumnWidths="@_colWidths"
          Selection="@_selection"
          SelectionChanged="OnSelectionChanged"
          CellTextProvider="@this"
          OnCellClick="OnCellClicked"
          OnCellDoubleClick="OnCellDoubleClicked"
          OnContextMenu="OnGridContextMenu"
          OnCopy="OnGridCopied"
          Class="flex-1 rounded-lg border border-subtle bg-surface"
          AriaLabel="Weekly staff shift schedule"
          TestId="schedule-grid">
    <CornerTemplate Context="ctx">
        <Text Class="text-xs font-semibold text-secondary px-2">Staff</Text>
    </CornerTemplate>
    <ColumnHeaderTemplate Context="ctx">
        <Text Class="text-xs font-semibold text-primary px-2 truncate">@_days[ctx.ColumnIndex]</Text>
    </ColumnHeaderTemplate>
    <RowHeaderTemplate Context="ctx">
        <Text Class="text-xs font-medium text-primary px-2 truncate">@_staff[ctx.RowIndex].Name</Text>
    </RowHeaderTemplate>
    <CellTemplate Context="ctx">
        <Text Class="text-xs text-primary px-2 truncate">@GetShiftLabel(ctx.RowIndex, ctx.ColumnIndex)</Text>
    </CellTemplate>
</DataGrid>
```

:::tip
Implement [`IDataGridCellTextProvider`](/api/ravia.controls/idatagridcelltextprovider/) on your page or view model and pass `CellTextProvider="@this"` so `Cmd/Ctrl+C` TSV clipboard export stays **0 B GC** on every parent re-render. Bind `RaviaCallback<T>` event handlers without `@` (`SelectionChanged="OnSelectionChanged"`).
:::

## Selection, Keyboard, Edge Auto-Scroll & Context Menu

- **Pointer range selection:** Left-drag across body cells sweeps rectangular selection; `Shift+Click` extends from the anchor cell; holding the drag pointer inside the `32 pt` edge zone smoothly auto-scrolls the 2D `<ScrollView>` and disarms immediately at scroll bounds, pointer release, blur, or unmount (`0.0%` idle CPU).
- **Touch modality:** On `InputModality.Touch`, finger drag pans the 2D `<ScrollView>` natively while single tap selects a cell and double-tap fires `OnCellDoubleClick`.
- **Header clicks (`SelectionMode.CellRange`):** Left-clicking a row header selects that entire row (`Shift+Click` extends row range); left-clicking a column header selects that entire column; left-clicking the corner selects all cells.
- **Keyboard navigation:** Focused `<DataGrid>` supports `Arrow*`, `Shift+Arrow*`, `Home`/`End`, `Primary+Home`/`End`, `PageUp`/`PageDown` (+ `Shift`) with automatic scroll-into-view, and `Enter`/`Space` cell activation.
- **Shortcuts (`Cmd/Ctrl+A` & `Cmd/Ctrl+C`):** Focused `<DataGrid>` registers an [`IShortcutHandler`](/api/ravia/ishortcuthandler/) (`HasMatchingShortcut` + `TryHandleShortcut`) so `Cmd+A` (Select All) and `Cmd+C` (TSV clipboard copy via synchronous `Bridge.Clipboard.SetText`) take precedence over macOS `mainMenu` and outer `<SelectionArea>`.
- **Right-click `OnContextMenu`:** Right-clicking a cell outside the active selection collapses to that cell first; right-clicking inside a multi-cell range preserves the full range and reports exact viewport `(PointerX, PointerY)` coordinates for `OverlayController.ShowContextMenuAsync`.

## Compile-Checked Helpers

[!code-csharp[M5b2DataGridFlipSnippets.cs](../../../../../snippets/Ravia.Learn.Snippets/M5b2DataGridFlipSnippets.cs)]

## Next Steps

- [Animations & FLIP `transition-layout`](/styling/animations/)
- [Virtualize (1D variable-height lists)](/components/controls/virtualize/)
- [ScrollView](/components/controls/scroll-view/)
