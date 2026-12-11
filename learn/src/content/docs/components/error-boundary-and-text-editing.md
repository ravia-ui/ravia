---
title: "ErrorBoundary & Unicode Text Editing"
description: "Isolate component subtree crashes with ErrorBoundary and edit UTF-8 text with bounded zero-GC Undo/Redo, >2 KB clipboard paste, and UAX #29 grapheme clusters."
---

Ravia UI includes built-in fault isolation via [`ErrorBoundary`](/api/ravia/errorboundary/) and desktop-grade Unicode editing in [`<TextInput>`](/components/controls/text-input/), `<TextArea>`, [`TextInputBuffer`](/api/ravia/textinputbuffer/), and [`Utf8TextSegmentation`](/api/ravia/utf8textsegmentation/)—all operating at **0 bytes of steady-state GC allocation** and **0% idle CPU**.

## Fault Isolation with `<ErrorBoundary>`

Wrap volatile subtrees (live telemetry decoders, dynamic data cards, or plugin widgets) in `<ErrorBoundary>` to prevent synchronous `OnInitialized()`, `OnParametersSet()`, or `Render()` exceptions from aborting the frame loop:

- **In-Frame `FrameArena` & Side-Table Rollback:** When a descendant throws mid-render, `ComponentHost` immediately unmounts any partially mounted/visited children from the failed pass, scrubs all host side-tables (accessibility metadata, animations, scroll/input slots, keyed events), and restores the active `FrameArena` cursor before rendering fallback UI in the **same frame**.
- **Custom or Default Accessible Fallback:** Supply `<ErrorContent Context="ex">` for custom recovery UI, or omit it to use Ravia's built-in accessible, `44×44 pt` touch-compliant `"Retry"` fallback card.
- **Recovery (`Recover()` & `RecoverKey`):** Call `boundary.Recover()` imperatively (or via `[CascadingParameter] ErrorBoundary`), or increment `RecoverKey="@_recoverKey"` declaratively in `.ravia` templates to clear `CurrentException` and re-mount `ChildContent`.
- **Infinite-Loop Guard (`MaximumErrorCount`):** Defaults to `100` consecutive faults before rethrowing if a callback triggers synchronous `OnError -> Recover()` loops.

[!code-csharp[LaneCW1Snippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneCW1Snippets.cs#ProgrammaticErrorBoundaryCard)]

## Bounded Zero-GC Undo/Redo & Large Clipboard Paste

Every `<TextInput>` and `<TextArea>` (`TextInputBuffer`) maintains a lazy, bounded **64-step / 256 KiB** edit-delta ring across reusable `16 KiB` pages (never touching the .NET Large Object Heap):

| Shortcut / API | Action |
|---|---|
| `Cmd+Z` / `Ctrl+Z` / `buffer.Undo()` | Undoes the most recent coalesced typing burst, deletion burst, IME commit, or paste (`0 B` steady-state GC). |
| `Cmd+Shift+Z` / `Ctrl+Shift+Z` / `Ctrl+Y` / `buffer.Redo()` | Re-applies the most recently undone edit. |
| `Cmd+V` / `Ctrl+V` / `buffer.InsertPasteUtf8(...)` | Stages `> 2 KB` UTF-8 clipboard payloads in scoped unmanaged memory up to `MaxLengthBytes` (`1 MiB` default), clamping cleanly on a UAX #29 extended grapheme cluster boundary. |
| `Alt+Left/Right` & `Ctrl+Left/Right` | Jumps by Unicode word boundaries (including Polish/Cyrillic letters, `don't` / `foo_bar` connectors, `U+00A0` NBSP, 1-ideograph-per-word CJK breaks, and ZWJ emoji). |
| `Cmd+Backspace` (`macOS`) | Deletes back to the start of the current logical line in `<TextArea>` (or start of field in `<TextInput>`). |

:::note
On read-only inputs (`IsReadOnly="true"`), `Cmd/Ctrl+Z` and `Ctrl+Y` are not swallowed so an enclosing `<ShortcutScope>` with `allowInTextInput: true` can handle document-level Undo/Redo.
:::

[!code-csharp[LaneCW1Snippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneCW1Snippets.cs#BufferUndoRedoAndGraphemes)]

## Zero-Allocation UAX #29 UTF-8 Segmentation (`Utf8TextSegmentation`)

Use [`Utf8TextSegmentation`](/api/ravia/utf8textsegmentation/) directly when building custom UTF-8 editors or text analyzers that must never split multi-codepoint ZWJ emoji (`👨‍👩‍👧‍👦`, `🏳️‍🌈`), Regional Indicator flag pairs (`🇵🇱`), Indic conjuncts, or combining marks (`e\u0301`):

[!code-csharp[LaneCW1Snippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneCW1Snippets.cs#Utf8SegmentationApi)]
