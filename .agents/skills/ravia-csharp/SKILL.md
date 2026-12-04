---
name: ravia-csharp
description: >-
  C# 15 / .NET 11+ NativeAOT, zero-GC hot-path, Roslyn Source Generator, Hot
  Reload, FFI, and testing conventions for Ravia UI (src/, tests/, samples/).
  Use whenever planning, implementing, or reviewing C# code in RaviaUi.
---

# `RaviaUi` C# 15 / NativeAOT Conventions

Applies to all C# projects under `src/`, `tests/`, and `samples/` (`Ravia`, `Ravia.UI`, `Ravia.Gpu`, `Ravia.Host`, `Ravia.Bridge`, `Ravia.Compiler`).

## Core rules

1. **Zero GC allocations on the render / layout / input / animation hot path:**
   - `Render(ref FrameBuilder)`, Flexbox layout, hit-testing, pointer/keyboard dispatch, spring animations, and GPU instance submission must allocate **0 bytes** on the managed GC heap (`GC.GetAllocatedBytesForCurrentThread()` delta == `0` in steady-state frame tests).
   - Format dynamic text straight into the unmanaged/pinned `FrameArena` as UTF-8 via `[InterpolatedStringHandler]` (`ref struct` + `IUtf8SpanFormattable` / `ISpanFormattable`) and `"..."u8` literals — never `string.Format`, heap string concatenation, or per-frame `Encoding.UTF8.GetBytes`.
   - Pass UI event handlers via `static` lambdas, function pointers (`delegate*`), or `DispatchEvent(int slotId)` paired with `ComponentId` — never per-frame `Action`, `EventCallback`, or capturing closures.
   - Never allocate managed `byte[]` buffers (especially ≥ 85 KB LOH buffers) for image/video decoding; use reusable unmanaged `NativeMemory` staging slabs.
   - Prefer `Span<T>`, `ReadOnlySpan<T>`, `ref struct`, and `in`/`ref readonly` parameters to avoid copying large structs or heap-allocating iterators/collections.

2. **NativeAOT-first & zero trim warnings:**
   - Every core, host, and bridge `.csproj` enables:
     - `<IsAotCompatible>true</IsAotCompatible>`
     - `<EnableAotAnalyzer>true</EnableAotAnalyzer>`
     - `<EnableTrimAnalyzer>true</EnableTrimAnalyzer>`
     - `<Nullable>enable</Nullable>`
     - `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`
   - Zero runtime reflection (`System.Reflection.Emit`, unannotated `Type.GetType`, dynamic `Activator.CreateInstance`) and zero `IL2026`/`IL3050` suppressions (`UnconditionalSuppressMessage`) without an explicit `Accepted` plan decision.
   - Use `[LibraryImport]` (source-generated P/Invoke) — never legacy `[DllImport]` with runtime marshaling. Keep all FFI structs blittable (`[StructLayout(LayoutKind.Sequential)]`, fixed primitive types, no `bool` without `[MarshalAs(UnmanagedType.U1)]` or `byte` fields).

3. **Zero unintended boxing & C# 15 `union` rules:**
   - Never box value types to `object` or non-generic interfaces in engine, arena, layout, style, or shader code. Use constrained generics (`where T : struct, I...`) or concrete structs.
   - **C# 15 `union` nuance:** Shorthand `public union Foo(...)` backs cases with `object?` and **boxes value types**. Use shorthand `union` only for coarse app-level reference results (e.g. `record` results), never for per-node engine/layout/style types (`Dimension`, `Style`, `ElementNode`). Use explicit inline `readonly struct` tagged unions (or custom non-boxing `[Union]` structs) on hot paths.

4. **Roslyn `.razor` Source Generator (`Ravia.Compiler`) & `Debug` Hot Reload hygiene:**
   - Implement `IIncrementalGenerator` with value-equatable pipeline models (`IEquatable<T>`) so edits regenerate only the touched `.razor.g.cs` file.
   - **Emit `static` style methods, never `static readonly` style fields:** `private static Style Style_Row_01() => new(...);` hot-reloads cleanly in `Debug` and constant-folds in `Release` NativeAOT.
   - **Emit explicit `DispatchEvent(int slotId)` switches, never anonymous closures:** Prevents `<>c__DisplayClass` renumbering ("Rude Edit: Restart Required") during Hot Reload and keeps dispatch zero-allocation.
   - Wire `[assembly: MetadataUpdateHandler(typeof(RaviaHotReloadHandler))]` in `Debug` to invalidate only updated component types without restarting the GPU swapchain.
   - Validate Tailwind utility tokens at compile time and emit clear compiler diagnostics for unknown tokens, raw HTML tags (`<div>`, `<table>`), or `IJSRuntime` usage in shared `.razor` views.

5. **0% idle CPU, HiDPI, theming & host boundaries:**
   - **Demand-driven frame loop:** Never spin a game loop or use `System.Threading.Timer` / `Task.Delay` for UI animations. Step flat pre-allocated `AnimationSlot[]` tables strictly on vsync `deltaTime`, and stop requesting frames the instant active springs settle.
   - **HiDPI fractional scaling:** Snap global edges (`physLeft = MathF.Round(x * scale)`, `physRight = MathF.Round((x + w) * scale)`, `physWidth = physRight - physLeft`), clamp hairlines via `MathF.Max(1f, MathF.Round(border * scale))` (temporarily relaxing snapping during active translate/scale motion), and store `DpiScale` per `Window` (never static global).
   - **`O(1)` theming:** Store compact `ThemeColorId` indices in `ElementNode`/`Style` and swap the GPU uniform palette buffer on Light/Dark toggle without relayout.
   - **Thin hosts:** Never reference `Microsoft.Maui.Controls` or WinUI 3 / Windows App SDK in core or default hosts. Keep mobile device APIs (`<UseMauiEssentials>true</UseMauiEssentials>`) strictly behind `Ravia.Bridge` interfaces.

6. **Hygiene, modularity, docs & testing:**
   - **Max 1,000 lines per non-test file:** Never produce a non-test source file exceeding **1,000 lines** (excluding test files under `tests/`). A file over 1,000 lines is an indicator of poor cohesion / monolithic design — split responsibilities into smaller, focused files.
   - Zero compiler/analyzer warnings (`TreatWarningsAsErrors=true`); zero dead code or `#pragma warning disable` workarounds.
   - **No `out` discards (`_`) on `[MaybeNullWhen]` non-nullable reference parameters (`RVIA1001`):** Never pass `out _`, `out var _`, or `out T? _` to a `[MaybeNullWhen]` / `[MaybeNull]` `out` parameter instantiated with a non-nullable reference type (Rider/ReSharper emits `CS8601` on all `out` discards in that position). Use `((IDictionary<K, V>)dict).Remove(key)` / `Dictionary<K, V>.Remove(key)` or a named `out V? local` variable instead (enforced as a build error by `tools/Ravia.Analyzers`).
   - Public types and methods carry XML `///` doc comments (including `<summary>` and remarks on allocation/thread-safety invariants where relevant).
   - Write real behavioral unit/integration tests plus dedicated `0`-byte GC allocation regression tests for hot loops (`GC.GetAllocatedBytesForCurrentThread()`), aiming for **≥ 90% line coverage** without assertion-free padding.
   - Verify `PublishAot=true` builds cleanly on AOT-targeted hosts/samples whenever touching compiler, FFI, or core runtime boundaries.
