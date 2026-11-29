---
title: "Button"
description: "Interactive GPU button primitive with hover, active, and focus state styling, keyboard activation, and nested overlays."
---

`<Button>` is a focusable, clickable Flexbox container that automatically participates in pointer hover/active tracking, keyboard `Tab` navigation, `Enter`/`Space` activation, and `hover:` / `active:` / `focus:` Tailwind state variants.

## Example

[!code-razor[CounterCard.razor](../../../../../snippets/Ravia.Learn.Snippets/CounterCard.razor)]

## Supported Attributes & Events

| Attribute | Type | Description |
|---|---|---|
| `Class` | `string` (compile-time literal) | Tailwind utilities including `hover:*`, `active:*`, and `focus:*` (e.g., `hover:bg-accent-hover active:bg-accent-pressed focus:ring-2`). |
| `@key` | `int` / `uint` / `string` | Optional stable identity key inside loops or conditional branches. |
| `OnClick` | Method name (`Handler` or `Handler(e)`) | Invoked on primary pointer click or `Enter` / `Space` while focused. |
| `OnPointerEnter` / `OnPointerLeave` / `OnPointerDown` / `OnPointerUp` | Method name | Fine-grained pointer lifecycle events. |
| `OnFocus` / `OnBlur` / `OnKeyDown` | Method name | Focus and keyboard events. |

## Composing Buttons with `<Tooltip>` and `<Popover>`

Because `<Button>` is a container, you can place `<Tooltip>` and `<Popover>` directly inside it so they anchor automatically to the button's laid-out bounds:

[!code-razor[OverlaysExample.razor](../../../../../snippets/Ravia.Learn.Snippets/OverlaysExample.razor)]

## Next Steps

- [Events, focus & keyboard navigation](/components/events-and-focus/)
- [Popover & Tooltip](/components/controls/overlays/)
