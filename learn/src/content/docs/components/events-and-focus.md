---
title: "Events, Focus & Keyboard Navigation"
description: "Bind zero-allocation UI events in .ravia / .razor, inspect UiEvent payloads, and work with keyboard focus rings and Tab/Escape traversal."
---

Ravia UI routes all pointer, keyboard, focus, scroll, text input, overlay, and image lifecycle events through [`InteractionController`](/api/ravia/interactioncontroller/) and [`ComponentHost.DispatchEvent`](/api/ravia/componenthost/#dispatchevent-componentid-int-in-uievent) with **0 bytes of GC allocation**.

## Binding Event Handlers in `.ravia` / `.razor`

Bind any supported event attribute to a **named method** in your `.ravia.cs` / `.razor.cs` or `@code` block:

- **Parameterless handler:** `OnClick="Increment"` or `OnClick="@Increment"` → calls `Increment()`.
- **Handler with `in UiEvent e`:** `OnInput="HandleSearchInput(e)"` → calls `HandleSearchInput(in e)`.

:::caution[Important]
Anonymous lambdas such as `OnClick="() => _count++"` are intentionally disallowed (**`RAV020`**) because closures allocate on the GC heap and trigger .NET Hot Reload rude edits. Always bind a named method.
:::

## Supported Event Attributes

| `.ravia` / `.razor` Attribute | `UiEventKind` | Typical Controls |
|---|---|---|
| `OnClick` | `Click` | `<Button>`, `<Row>`, `<Box>`, `<Image>`, `<GpuViewport>` |
| `OnContextMenu` | `ContextMenu` | Any element (secondary mouse click or macOS `Ctrl+LeftClick`; bubbles strictly through `AcceptsContextMenu` ancestors without setting `InteractionFlags.Clickable`, respecting `InteractionSuppressionScope` and `OverlayFocusTrap` confinement) |
| `OnPointerEnter` / `OnPointerLeave` | `PointerEnter` / `PointerLeave` | Any element |
| `OnPointerDown` / `OnPointerMove` / `OnPointerUp` | `PointerDown` / `PointerMove` / `PointerUp` | Any element (binding `OnPointerMove` sets `InteractionFlags.PointerMove \| InteractionFlags.PointerCapture` for continuous drag tracking—including outside element bounds—and bypasses mobile 8 pt touch-to-scroll cancellation on `<GpuViewport>`) |
| `OnFocus` / `OnBlur` | `Focus` / `Blur` | `<Button>`, `<TextInput>`, focusable elements |
| `OnKeyDown` | `KeyDown` | Focused elements |
| `OnScroll` | `Scroll` | `<ScrollView>` |
| `OnInput` | `Input` | `<TextInput>` (fires on committed text & IME commit) |
| `OnChange` | `Change` | `<TextInput>` (fires on blur / submit when modified) |
| `OnSubmit` | `Submit` | `<TextInput>` (Enter key) |
| `OnClose` | `Close` | `<Popover>` (outside click or Escape) |
| `OnLoad` / `OnError` | `ImageLoad` / `ImageError` | `<Image>` |

## Focus Traversal & Keyboard Activation

- **`Tab` / `Shift+Tab`:** Cycles keyboard focus across focusable elements (`<Button>`, `<TextInput>`) in tree order. When a `<Popover TrapFocus="true">` is open, `Tab` wraps strictly inside the popover subtree and restores focus to the trigger when closed.
- **Focus Ring & Global `FocusRingMode`:** By default (`FocusRingMode.Always`), `<Button>`, `<TextInput>`, `<TextArea>`, and built-in `Ravia.Controls` automatically render a `ThemeColorId.FocusRing` indicator when focused unless overridden by a `focus:*` class (e.g., `focus:ring-1`, `focus:ring-2`, `focus:ring-0`). To control focus rings globally, set `WindowOptions.FocusRingMode` or `ComponentHost.FocusRingMode`:
  - `FocusRingMode.Always` *(default)* — automatic default focus rings on all focused controls unless overridden by `focus:*`.
  - `FocusRingMode.KeyboardOnly` — hides default focus rings on mouse/touch clicks and renders them only for keyboard (`Tab`/`Shift+Tab`) or accessibility focus (`:focus-visible` style).
  - `FocusRingMode.ExplicitOnly` — disables automatic default focus rings globally across primitives and `Ravia.Controls`; focus rings appear **only** where explicitly styled via Tailwind classes such as `ring-1`, `ring-2`, `focus:ring-1`, or `focus:ring-2`.
- **`Enter` / `Space`:** Activates a focused `<Button>` (`OnClick`); `Enter` inside `<TextInput>` dispatches `OnSubmit`.
- **`Escape`:** Cancels active IME preedit first → closes an open `<Popover>` → blurs focus → or closes the window if unhandled.

## Simple Handwritten Dispatch (`OnEvent` & `SimpleEventSlot`)

Handwritten `RaviaComponent` controls that emit targets via `b.Button(...)`, `b.Canvas(..., InteractionMode.Click)` / `InteractionMode.Drag`, or `ElementNode.SimpleEventSlot` (`65535`) receive events directly in `protected override void OnEvent(in UiEvent e)` without declaring explicit slot constants. `Ravia.Compiler` reserves slot `65535` by capping generated event slots at `ElementNode.MaxGeneratedEventSlot` (`65534`, emitting `RAV003` on overflow) and automatically forwards `SimpleEventSlot` to `base.DispatchEvent` so `.ravia` and handwritten helpers compose cleanly on the same component. See [Custom Controls & 1-Arg `Render` Migration](/components/custom-controls-and-migration/).

## Next Steps

- [Button](/components/controls/button/)
- [TextInput & macOS IME](/components/controls/text-input/)
- [Popover & Tooltip](/components/controls/overlays/)
