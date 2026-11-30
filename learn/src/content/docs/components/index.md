---
title: "Components (.ravia & .ravia.cs)"
description: "Author declarative Ravia UI components using Razor-based .ravia markup, .ravia.cs code-behind, @code blocks, control flow, and child components (with backward-compatible .razor support)."
---

Ravia UI's component markup is **based on Razor syntax**, using Ravia's own dedicated **`.ravia`** file extension (paired with **`.ravia.cs`** code-behind). Every `.ravia` (or backward-compatible `.razor`) file in a Ravia UI project is compiled at build time by `Ravia.Compiler` into a `partial class` deriving from [`RaviaComponent`](/api/ravia/raviacomponent/).

:::tip[Why `.ravia`?]
Using `.ravia` + `.ravia.cs` keeps standard ASP.NET / Blazor HTML analyzers out of your way and activates full Ravia IntelliSense via `Ravia.LanguageServer` in JetBrains Rider and VS Code. Existing `.razor` + `.razor.cs` files continue to compile identically. See [IDE Tooling (`.ravia`, Rider & VS Code)](/fundamentals/ide-tooling/).
:::

## Directives

| Directive | Purpose | Example |
|---|---|---|
| `@namespace` | Sets the generated C# namespace | `@namespace MyApp.Views` |
| `@using` | Imports C# namespaces into the generated partial | `@using Ravia` |
| `@code { ... }` | Inline C# fields, properties, lifecycle overrides, and handlers | `@code { private int _count; }` |
| `@* ... *@` | Razor comments (stripped at compile time) | `@* GPU card *@` |

## Code-Behind (`.ravia.cs` / `.razor.cs`) vs `@code`

Both inline `@code` blocks and code-behind files are supported. Code-behind pairs `CounterCard.ravia` with `CounterCard.ravia.cs` (or `CounterCard.razor` with `CounterCard.razor.cs`) in the same namespace:

[!code-razor[CounterCard.razor](../../../../snippets/Ravia.Learn.Snippets/CounterCard.razor)]

[!code-csharp[CounterCard.razor.cs](../../../../snippets/Ravia.Learn.Snippets/CounterCard.razor.cs)]

:::note
The generated partial class always emits `: global::Ravia.RaviaComponent`, so your `.ravia.cs` / `.razor.cs` file can declare either `public partial class CounterCard` or `public sealed partial class CounterCard : RaviaComponent`.
:::

## Control Flow & Expressions

Ravia `.ravia` / `.razor` markup supports standard C# control flow compiled straight into `Render(scoped ref FrameBuilder b, ComponentId selfId)`:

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
