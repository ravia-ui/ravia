---
title: Pickers, Trees, Chips & Cascading Menus
description: Generic typeahead pickers, virtualized multi-select Select, Chips/TagInput, Accordion, virtualized TreeView<T>, modal NavigationDrawer, and cascading nested Menus in Ravia UI.
---

Ravia UI (`M8a.2a`) ships a production suite of generic pickers, token inputs, disclosure containers, virtualized trees, modal drawers, and cascading submenus—all operating at **0 B steady-state GC** and **0.0% idle CPU** under NativeAOT.

## Generic Pickers & Virtualized Multi-Select `<Select>`

- **`<SearchBar>`**: standalone search input with leading `RaviaIcon.Search`, optional loading `<Spinner>`, trailing clear (`×`) button when non-empty, immediate `OnSearch` on submit/clear, and demand-driven `DebounceMs` cancellation.
- **`<Autocomplete TItem="...">`**: unconstrained generic typeahead supporting synchronous local filtering (`Items`) and asynchronous query providers (`ItemsProvider: Func<string, CancellationToken, ValueTask<IReadOnlyList<TItem>>>`) with automatic supersession cancellation. On desktop/tablet it mounts a virtualized (`BeginSliverVirtualize`) suggestion portal with `trapFocus: false` so the inline `<TextInput>` keeps focus across every keystroke; on Compact viewports it adapts into a bottom sheet.
- **`<ComboBox TItem="...">`**: unconstrained generic single-select picker with zero-boxing `EqualityComparer<TItem>.Default`, explicit `HasValue` + `Clearable` support for non-nullable value types, optional `Searchable` filtering, custom `ItemTemplate`, and virtualized keyboard navigation (`Up`/`Down`/`PageUp`/`PageDown`/`Home`/`End`/`Enter`/`Escape`).
- **`<Select MultiSelect="true">`**: virtualized single- and multi-select picker scaling to 10,000+ options in `O(visible)` nodes, rendering up to `MaxVisibleChips` summary pills plus a `"+N"` overflow badge inside the `ComboBox` trigger, and buffering Compact bottom-sheet toggles behind `"Done"` / `"Clear All"`.

```razor
@using Ravia.Controls

<SearchBar @bind-Value="_query"
           Placeholder="Search cities..."
           DebounceMs="150"
           OnSearch="HandleSearch" />

<Autocomplete TItem="CityItem"
              @bind-Value="_selectedCity"
              Items="@_cities"
              ItemTextSelector="@SelectCityName"
              ItemDescriptionSelector="@SelectCityCountry"
              Clearable="true" />

<ComboBox TItem="CityItem"
          @bind-Value="_homeCity"
          Items="@_cities"
          ItemTextSelector="@SelectCityName"
          Searchable="true"
          Clearable="true" />

<Select Options="@_options"
        MultiSelect="true"
        Searchable="true"
        Clearable="true"
        MaxVisibleChips="3"
        @bind-SelectedValues="_selectedValues" />
```

## Chips, FilterChips & TagInput

- **`<Chip>`** supports `ChipVariant.Filled`, `Outlined`, and `Tonal`, optional leading `Icon`, `Selected`, and an independently focusable `Removable` (`×`) button meeting `MinTouchTargetPt`.
- **`<FilterChip>`** emits `AccessibilityRole.CheckBox` with `AccessibilityStates.Checked | Selected` and switches its leading icon to `RaviaIcon.Check` when active.
- **`<TagInput>`** wraps removable tag chips alongside an inline `<TextInput>`, splitting `Delimiters` (default `","`) inside `UiEventKind.Input` (supporting pasted lists and IME), guarding `Backspace` so deleting the last character of a draft never accidentally pops the previous tag, enforcing `AllowDuplicates` and `MaxTags`, and showing optional `Suggestions` in a `trapFocus: false` anchored popup.

## Disclosure (`<Expander>` & `<Accordion>`)

- **`<Expander>`** renders a collapsible header with a spring-rotated chevron and optional `KeepContentAlive="true"` (`StyleFlags.DisplayNone`).
- **`<Accordion>`** coordinates `<AccordionItem>` sections in single-open (`ExpandedKey`) or multi-open (`AllowMultiple="true"`, `ExpandedKeys`) mode, registering a native `FocusScopeMode.Directional2D | Wrap` scope for memoization-immune `Up`/`Down` header navigation plus `Home`/`End` jumps.

## Virtualized `<TreeView TItem="...">`

`<TreeView TItem="...">` flattens arbitrary hierarchical models iteratively (`MaxTreeDepth = 64` + visited-key cycle guard) into a reusable buffer rendered through `BeginSliverVirtualize` (`O(visible)` nodes for 5,000+ rows):

- Logical `Depth * IndentPx` indentation (`Padding.Left` in LTR, `Padding.Right` in RTL)
- WAI-ARIA RTL-mirrored keyboard navigation (`Up`/`Down`/`Home`/`End`/`PageUp`/`PageDown`, `Right`/`Left` expand/collapse/parent, `Enter`/`Space` select)
- `TreeSelectionMode.None`, `Single` (`SelectedItem`), and key-based `Multi` (`SelectedKeys`)
- Lazy asynchronous child loading via `HasChildrenSelector` + `LoadChildrenAsync` with per-node `<Spinner>` indicators and cancellation on collapse/unmount

## Modal `<NavigationDrawer>` & Cascading `<Menu>` Submenus

- **`<NavigationDrawer>`** slides in via a Pass-2 `OverlayPortal` with an explicit clickable scrim, `Escape`/Back dismissal, RTL-mirrored horizontal swipe-to-dismiss with velocity-preserving spring handoff, `AccessibilityRole.Dialog | Modal`, and optional `AdaptiveDestination` / `ShellNavigationController` integration.
- **`<AdaptiveScaffold CompactNavigationMode="CompactNavigationMode.Drawer">`** switches compact viewports from the default bottom navigation bar to a built-in hamburger button + modal `<NavigationDrawer>`, pads the bottom safe area, and automatically closes the drawer when resizing to `Medium` or `Expanded`.
- **`<Menu>`** supports nested `RaviaMenuItem.SubItems` up to 4 levels deep with pointer-occluding child portals, RTL-mirrored placement/chevrons, gap-tolerant hover latching, single-level `Escape` pop preserving root keyboard focus, and outside-click dismissal of the entire cascade.
