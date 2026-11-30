---
title: "Zero-GC Authoring Guide"
description: "Practical patterns for keeping your Ravia UI components at 0 bytes of managed GC heap allocation per frame."
---

Ravia UI's engine (`Render`, Flexbox layout, hit-testing, scrolling, `<Virtualize>`, `<TextInput>` editing/IME, `<Image>` cache hits, and GPU command submission) allocates **0 bytes** on the managed GC heap during steady-state frames. Follow these five patterns so your application code preserves that guarantee.

## 1. Use Value-Type Models for Large Lists

In `<Virtualize>` feeds, store rows as `readonly record struct` (or pre-allocated collections) rather than creating per-frame view-model classes or formatting temporary `string` fields:

```csharp
public readonly record struct FeedEntry(int Id, bool HasSubtitle);
```

When filtering inside `MatchesFilter`, format into `stackalloc char[...]` instead of `string.Format`:

```csharp
Span<char> buf = stackalloc char[48];
if (buf.TryWrite($"Item #{Id:D4}", out int written))
{
    return buf[..written].Contains(filter.AsSpan(), StringComparison.OrdinalIgnoreCase);
}
```

## 2. Rely on `ArenaInterpolatedStringHandler` for Dynamic Text

Inside `.ravia` (or `.razor`), interpolated expressions such as `@($"Row #{row.Id:D4}")` and mixed text runs like `Count: @_count` are compiled by `Ravia.Compiler` into [`FrameBuilder.Text`](/api/ravia/framebuilder/#text-in-style-scoped-arenainterpolatedstringhandler-uint-uint-interactionflags-ushort) using a `ref struct` interpolated string handler that encodes UTF-8 straight into the unmanaged `FrameArena` (**0 B GC**).

:::danger[Warning]
Avoid `string.Format(...)`, `$"..."` stored into a local `string` variable during `Render`, or LINQ queries (`.Where().ToList()`) inside `Render`—those allocate on the managed heap every frame.
:::

## 3. Bind Named Methods, Never Lambdas

Always bind event handlers by method name (`OnClick="Increment"`, `OnInput="HandleInput(e)"`). Anonymous lambdas capture `this` or loop variables into heap closure objects and are rejected at build time with **`RAV020`**.

## 4. Read `<TextInput>` Directly as UTF-8 When Filtering

When reading `<TextInput>` content on high-frequency events, prefer `TryGetInputUtf8(in e, out ReadOnlySpan<byte> utf8)` over `GetInputText(in e)` whenever you don't need a managed `string`:

```csharp
if (TryGetInputUtf8(in e, out ReadOnlySpan<byte> utf8))
{
    // Inspect utf8 with 0 B GC!
}
```

## 5. Pre-Create `ImageSource` Descriptors Outside `Render`

Create [`ImageSource`](/api/ravia/imagesource/) values once (in your constructor or data loader) with a stable string cache key (`ImageSource.FromBytes("app://avatar/1", pngBytes)`), or use compile-time string literals (`Src="assets/logo.png"`). Never call `$"ravia://avatar/{i}"` inside `Render` on every frame.

## 6. Avoid C# 15 Shorthand `union` for Hot Per-Node Value Types

C# 15 shorthand `public union Result(...)` boxes value types to `object?`. Reserve shorthand `union` for coarse app-level reference results and use `readonly struct` tagged unions for hot-path state.

## Verifying Zero-GC in Unit Tests

Assert `0` managed bytes in xUnit tests using `GC.GetAllocatedBytesForCurrentThread()` (keep `Assert.Equal` calls *outside* the measured loop, since xUnit's `AssertEqualityComparer<T>` allocates):

```csharp
long gcBefore = GC.GetAllocatedBytesForCurrentThread();
for (int i = 0; i < 60; i++)
{
    controller.MarkDirty();
    _ = controller.StepIfDirty();
}
long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
Assert.Equal(0L, gcDelta);
```

## Next Steps

- [Architecture & Rendering Pipeline](/overview/architecture/)
- [Virtualize](/components/controls/virtualize/)
- [Image & GPU Texture Cache](/components/controls/image/)
