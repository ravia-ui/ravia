---
title: "Programmatic FrameBuilder & Fluent API"
description: "Build components directly in C# using FrameBuilder, FluentFrameBuilder, and RAII FrameContainerScope blocks with zero GC allocation."
---

While `.ravia` (or `.razor`) files are the recommended way to build views, every Ravia component ultimately compiles down to `Render(scoped ref FrameBuilder b)`. You can author pure-C# components directly using [`FrameBuilder`](/api/ravia/framebuilder/) or the ergonomic [`FluentFrameBuilder`](/api/ravia/fluentframebuilder/) (`b.Fluent(b.OwnerId)`).

## Example: Scoped Containers & Spring Animation

`b.Fluent(b.OwnerId)` returns a `ref struct` builder (`0 B` GC) that carries `b.OwnerId` automatically and provides `using`-scoped container helpers (`ScopeCol`, `ScopeRow`, `ScopeBox`, `ScopeButton`) backed by [`FrameContainerScope`](/api/ravia/framecontainerscope/) so containers can never be left unclosed:

[!code-csharp[FluentCard.cs](../../../../snippets/Ravia.Learn.Snippets/FluentCard.cs#SpringAndFluent)]

## Fluent vs Raw `FrameBuilder`

| Pattern | When to use |
|---|---|
| **`.ravia` + `.ravia.cs`** (or `.razor`) | Default for application UI—compile-time Tailwind validation, Rider/VS Code LSP tooling, Hot Reload, minimal boilerplate. |
| **`b.Fluent(b.OwnerId)` (`FluentFrameBuilder`)** | Custom procedural/reusable C# primitives, dynamic data-driven visualizations, or unit tests where RAII `using (ui.ScopeCol(...))` eliminates mismatched `Close*()` calls. |
| **Raw `FrameBuilder`** | Low-level generated code or control primitives needing explicit `Open*`/`Close*` control. |

:::tip
Just like `.ravia` / `.razor`, `FluentFrameBuilder.Text(in style, $"Count: {count}")` accepts interpolated strings via [`ArenaInterpolatedStringHandler`](/api/ravia/arenainterpolatedstringhandler/) and encodes UTF-8 directly into the unmanaged `FrameArena` with **0 B GC**.
:::

## Next Steps

- [Custom Controls & 1-Arg `Render` Migration (`OwnerId`, `OnEvent`, `CanvasScope`)](/components/custom-controls-and-migration/)
- [Spring animations (`UseSpring`)](/styling/animations/)
- [Zero-GC authoring guide](/fundamentals/zero-gc-guide/)
- [`FluentFrameBuilder`](/api/ravia/fluentframebuilder/) API Reference
