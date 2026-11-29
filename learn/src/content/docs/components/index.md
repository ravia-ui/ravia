---
title: "Razor Components (.razor & .razor.cs)"
description: "Author declarative Ravia UI components using .razor markup, .razor.cs code-behind, @code blocks, control flow, and child components."
---

Every `.razor` file in a Ravia UI project is compiled at build time by `Ravia.Compiler` into a `partial class` deriving from [`RaviaComponent`](/api/ravia/raviacomponent/).

## Directives

| Directive | Purpose | Example |
|---|---|---|
| `@namespace` | Sets the generated C# namespace | `@namespace MyApp.Views` |
| `@using` | Imports C# namespaces into the generated partial | `@using Ravia` |
| `@code { ... }` | Inline C# fields, properties, lifecycle overrides, and handlers | `@code { private int _count; }` |
| `@* ... *@` | Razor comments (stripped at compile time) | `@* GPU card *@` |

## Code-Behind (`.razor.cs`) vs `@code`

Both inline `@code` blocks and `.razor.cs` code-behind files are supported. Code-behind pairs `CounterCard.razor` with `CounterCard.razor.cs` in the same namespace:

[!code-razor[CounterCard.razor](../../../../snippets/Ravia.Learn.Snippets/CounterCard.razor)]

[!code-csharp[CounterCard.razor.cs](../../../../snippets/Ravia.Learn.Snippets/CounterCard.razor.cs)]

:::note
The generated partial class always emits `: global::Ravia.RaviaComponent`, so your `.razor.cs` file can declare either `public partial class CounterCard` or `public sealed partial class CounterCard : RaviaComponent`.
:::

## Control Flow & Expressions

Ravia `.razor` supports standard C# control flow compiled straight into `Render(scoped ref FrameBuilder b, ComponentId selfId)`:

- **Conditionals:** `@if (...) { ... } else if (...) { ... } else { ... }`
- **Loops:** `@for (...) { ... }` and `@foreach (var item in items) { ... }` (add `@key="item.Id"` so component/control state follows items across reorders)
- **Zero-GC text interpolation:** `@_count`, `@item.Title`, and `@($"Row #{row.Id:D4}")` write UTF-8 directly into the unmanaged `FrameArena`.

## Child Components & Parameters

Reference any other Ravia component by PascalCase tag name and pass `[Parameter]` properties as attributes:

```razor
<BadgeCard @key="item.Id" Title="@item.Title" Count="@item.Count" />
```

```csharp
public partial class BadgeCard : RaviaComponent
{
    [Parameter] public string Title { get; set; } = string.Empty;
    [Parameter] public int Count { get; set; }
}
```

When a parent renders a child component, [`ComponentHost`](/api/ravia/componenthost/) reconciles it by `(callSiteId, @key)`, reuses the existing instance across frames, updates changed parameters, calls `OnParametersSet()`, and automatically unmounts children that are no longer rendered.

## Next Steps

- [Lifecycle, state & `@key` memoization](/components/lifecycle-and-state/)
- [Events, focus & keyboard navigation](/components/events-and-focus/)
- [Built-in Controls: Layout, Text & Bare Markup](/components/controls/layout-primitives/)
