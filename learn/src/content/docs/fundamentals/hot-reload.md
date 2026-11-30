---
title: "Live Hot Reload"
description: "Edit .ravia (or .razor) markup, Tailwind Class tokens, and .ravia.cs code-behind live without restarting your Ravia UI window."
---

Ravia UI supports live .NET Hot Reload (`dotnet watch`) for both `.ravia` / `.razor` markup and `.ravia.cs` / `.razor.cs` code-behind while preserving live component state, focus, and scroll offsets.

## Running with Hot Reload

```bash
dotnet watch --project samples/Ravia.Samples.M2a2
```

When you save a `.ravia` / `.razor` or code-behind (`.ravia.cs` / `.razor.cs`) file:

1. Roslyn incrementally re-runs `Ravia.Compiler` and regenerates the component's `.ravia.g.cs` file.
2. .NET applies the EnC (Edit-and-Continue) metadata delta and invokes Ravia's `[MetadataUpdateHandler(typeof(RaviaHotReload))]` hook.
3. [`ComponentHost`](/api/ravia/componenthost/) invalidates memoized subtrees for the updated component type(s), wakes the demand-driven OS event loop, and renders a fresh frame with your changes—while keeping existing component instances and fields intact.

## Why Ravia Generated Code Is Hot Reload Safe

Certain C# patterns cause .NET Edit-and-Continue "rude edits" that force an app restart. `Ravia.Compiler` is engineered specifically to avoid them:

- **Static style factory methods (no `static readonly Style` fields):** Editing a Tailwind `Class="..."` string only changes the body of a `private static Style Style_N0_Base()` method—which EnC updates cleanly without field layout changes.
- **Zero anonymous closures in `DispatchEvent`:** All event handlers bind directly to named methods (`OnClick="Increment"` or `OnInput="HandleInput(e)"`) via a `switch (slotId)` statement. Passing an anonymous lambda (`() => ...`) is rejected at compile time with diagnostic **`RAV020`** specifically to prevent Hot Reload display-class rude edits and per-frame closure allocations.
- **Live `EventSlotId` tracking:** Controls such as `<Image>` and `<TextInput>` update their `EventSlotId` in-place during `Render` so renumbering handlers during Hot Reload never dispatches events to the wrong slot.

:::caution[Important]
Hot Reload is a development-time JIT workflow (`Debug` configuration). Release builds with `PublishAot=true` compile ahead-of-time into a standalone native binary with zero metadata overhead.
:::

## Next Steps

- [Events, focus & keyboard navigation](/components/events-and-focus/)
- [Compiler diagnostics (RAV001–RAV020)](/reference/compiler-diagnostics/)
