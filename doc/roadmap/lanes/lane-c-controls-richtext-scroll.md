# Lane C — Controls v2, Text Editing, Error Boundaries & Sliver Scroll UX

| | |
|---|---|
| **Status** | ⬜ Ready for Wave 1 (after `0.1.0-alpha.3` baseline commit) |
| **Owned Paths (Read/Write)** | `src/Ravia.Controls/`, `src/Ravia.RichText/` (core editing model; coordinate mobile IME hook seam cleanly with Lane D), `src/Ravia.Navigation/`, `src/Ravia/Controls/`, `src/Ravia/Interaction/`, `src/Ravia/Components/ErrorBoundary.cs` (new), `tests/Ravia.Tests/LaneC*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneC*Snippets.cs`, and this file |
| **Off-Limits (Read-Only)** | `native/ravia_native/`, `src/Ravia.Compiler/`, `src/Ravia.LanguageServer/`, `src/Ravia.Host*/`, `src/Ravia.Bridge*/`, `src/Ravia.Cli/`, `RaviaUi.slnx`, `doc/roadmap/progress.md` |
| **Master Roadmap** | [`../flutter-parity-parallel-roadmap.md`](../flutter-parity-parallel-roadmap.md) |

---

## 1. Wave Queue & Checklist

- [ ] **Wave 1 (`C1` — `M6d.1`): `<TextInput>` / `<TextArea>` Undo/Redo, Large Clipboard Paste, UAX #29 Grapheme Clusters & `<ErrorBoundary>`**
  - Add a bounded, zero-steady-state-GC **Undo/Redo history ring** (`Cmd/Ctrl+Z`, `Cmd/Ctrl+Shift+Z`, `Ctrl+Y`, coalesced typing bursts) to `TextInputBuffer` for both `<TextInput>` and `<TextArea>`.
  - Remove the hardcoded `stackalloc byte[2048]` paste limit in `InteractionController.TextInput.cs` so pasting large UTF-8 documents (> 2 KB up to configurable buffer cap) works without truncation or LOH thrashing.
  - Upgrade cursor left/right movement, `Backspace`/`Delete`, and `Alt/Ctrl+Left/Right` word jumps from single `Rune` / ASCII whitespace checks to **UAX #29 Extended Grapheme Clusters** (`StringInfo` / zero-alloc UTF-8 grapheme segmentation so ZWJ emoji like `👨‍👩‍👧‍👦` and combining marks never split mid-glyph) and Unicode word boundaries.
  - Ship `<ErrorBoundary>` (`ChildContent`, `ErrorContent` `RenderFragment<Exception>`, `Recover()`, optional `OnError` hook) catching subtree exceptions cleanly without crashing the frame loop.
- [ ] **Wave 2 (`C2` — `M8a.1`): Sliver-Style Multi-Section Virtualized Scroll & Core Form/Navigation Controls**
  - Build a unified multi-section virtualized scroll composition model (`<CustomScrollView>` + collapsing/stretching header + sticky section headers + mixed 1D list & 2D `<VirtualizeGrid>` sections sharing one `ScrollStateTable` physics instance at `0 B` steady-state GC).
  - Ship `Tabs` / `TabBar` + swipeable `TabView`, `RadioGroup` / `RadioButton`, `RangeSlider` (dual-thumb GPU-translated fill/thumbs), and `TimePicker` / `DateTimePicker` / `DateRangePicker` in `Ravia.Controls`.
- [ ] **Wave 3 (`C3` — `M8a.2`): Advanced Generic `.ravia` Controls v2 *(depends on Lane B `B2` `@typeparam`)***
  - Author/upgrade generic & composite controls: `Autocomplete<T>` / `ComboBox<T>` / `SearchBar` (async typeahead + virtualized dropdown), multi-select `<Virtualize>`-backed `<Select>`, `Chip` / `FilterChip` / `TagInput`, `ColorPicker`, `Accordion` / `Expander`, virtualized `TreeView<T>`, modal `NavigationDrawer`, cascading nested `<Menu>` submenus, user-draggable `<SplitView>` dividers, `ReorderableList<T>`, `SwipeableRow` (`Dismissible`), `<InteractiveViewer>`, and `<DataGrid>` interactive column resize/reorder, sorting, variable row heights, and inline cell editing.

---

## 2. Copy-Paste Agent Prompts

### Wave 1 Prompt (`C1` — Text Editing Polish & `<ErrorBoundary>`)

```text
You are working as the **Lane C (Controls, Text Editing & UX)** agent in an isolated git worktree of Ravia UI. Other agents are working concurrently in other worktrees on this same Mac.

Start by reading, in order:
1. AGENTS.md (and load the `ravia-csharp` skill)
2. doc/roadmap/flutter-parity-parallel-roadmap.md
3. doc/roadmap/lanes/README.md
4. doc/roadmap/lanes/lane-c-controls-richtext-scroll.md
5. src/Ravia/Controls/TextInputBuffer.cs, TextInputBuffer.Multiline.cs, src/Ravia/Interaction/InteractionController.TextInput.cs, src/Ravia/Components/ComponentHost.cs

Strict Multi-Agent Lane Boundaries:
- You may ONLY edit files under `src/Ravia/Controls/`, `src/Ravia/Interaction/`, `src/Ravia/Components/` (strictly for `<ErrorBoundary>` subtree try/catch & arena rollback), `src/Ravia.Controls/`, new `tests/Ravia.Tests/LaneCW1TextAndErrorBoundaryTests.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneCW1Snippets.cs`, a dedicated Learn doc page, and `doc/roadmap/lanes/lane-c-controls-richtext-scroll.md`.
- Do NOT edit `native/ravia_native/`, `src/Ravia.Compiler/`, `src/Ravia.Host*/` (Lane D owns `IosTextInputOverlay`/`AndroidTextInputOverlay`!), `src/Ravia.Bridge*/`, `src/Ravia.Cli/`, `RaviaUi.slnx`, or `doc/roadmap/progress.md`.
- Run fast scoped tests ONLY (`dotnet test tests/Ravia.Tests/Ravia.Tests.csproj --filter LaneCW1`). Do NOT run full `make ci` or `make aot-check` concurrently.

Your Task (Wave 1 — Slice C1: `<TextInput>`/`<TextArea>` Undo/Redo, >2 KB Paste, UAX #29 Graphemes & `<ErrorBoundary>`):
1. Run `plan-critique-loop` to write and lock `doc/plans/lane-c-w1-text-editing-error-boundary.plan.md` covering bounded zero-GC Undo/Redo snapshots/deltas with typing-burst coalescing, >2 KB UTF-8 clipboard paste without LOH allocations, zero-alloc UAX #29 extended grapheme cluster & Unicode word-boundary navigation (ZWJ emoji + combining accents), and `<ErrorBoundary>` arena-checkpoint rollback so a throwing child renders `ErrorContent` cleanly without corrupting `FrameArena`.
2. Implement `C1` (`0 B` steady-state GC, `IsAotCompatible=true`, `<= 1,000` LOC per non-test file), verify with `RaviaTestHost` + `ZeroGcAssert`, run `implement-review-fix` (scoped to Lane C tests), tick `C1` in `lane-c-controls-richtext-scroll.md`, and stop for coordinator serial merge.
```

### Wave 2 Prompt (`C2` — Sliver Multi-Section Scroll & Core Pickers/Tabs/Radio/RangeSlider)

```text
You are working as the **Lane C (Controls & Scroll UX)** agent in an isolated git worktree of Ravia UI (`C1` is merged on `main`).

Read `AGENTS.md` (`ravia-csharp`), `doc/roadmap/flutter-parity-parallel-roadmap.md`, `doc/roadmap/lanes/README.md`, and `doc/roadmap/lanes/lane-c-controls-richtext-scroll.md`. Respect Lane C's directory boundaries and scoped-test rules.

Your Task (Wave 2 — Slice C2: Unified Multi-Section Virtualized Scroll & Core Form/Tab Controls):
1. Run `plan-critique-loop` for `doc/plans/lane-c-w2-slivers-and-core-controls.plan.md` covering a Flutter-Sliver-equivalent multi-section `<CustomScrollView>` (collapsing headers + sticky section headers + virtualized list & `<VirtualizeGrid>` sections over one scroll physics state at `0 B` GC) plus `Tabs`/`TabView`, `RadioGroup`/`RadioButton`, `RangeSlider`, and `TimePicker`/`DateTimePicker`/`DateRangePicker` (passing `VisualLinter` across Compact/Medium/Expanded viewports).
2. Implement, verify `0 B` steady-state GC + `0` `VisualLinter` violations in `RaviaTestHost`, update `lane-c-controls-richtext-scroll.md`, and stop for coordinator serial merge.
```

### Wave 3 Prompt (`C3` — Generic `.ravia` Controls v2 & `<DataGrid>` v2)

```text
You are working as the **Lane C (Controls v2)** agent in an isolated git worktree of Ravia UI (Lane B's `B2` `@typeparam` generics and `C2` are merged on `main`).

Read `AGENTS.md` (`ravia-csharp`), `doc/roadmap/flutter-parity-parallel-roadmap.md`, `doc/roadmap/lanes/README.md`, and `doc/roadmap/lanes/lane-c-controls-richtext-scroll.md`.

Your Task (Wave 3 — Slice C3: Generic `.ravia` Controls v2, Interactive Lists & `<DataGrid>` Extensions):
1. Run `plan-critique-loop` for `doc/plans/lane-c-w3-controls-v2.plan.md` covering `Autocomplete<T>`/`ComboBox<T>`, multi-select virtualized `<Select>`, `Chip`/`TagInput`, `ColorPicker`, `Accordion`, virtualized `TreeView<T>`, modal `NavigationDrawer`, nested `<Menu>` submenus, draggable `<SplitView>` splitters, `ReorderableList<T>`, `SwipeableRow`, `<InteractiveViewer>`, and `<DataGrid>` column resize/sort/inline-edit.
2. Implement using `0 B` steady-state GC and `VisualLinter` verification, update `lane-c-controls-richtext-scroll.md`, and stop for coordinator serial merge.
```
