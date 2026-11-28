# 01 — Vision, Problem Statement & Motivation

## 1. The Desktop & Mobile Memory Problem in .NET

Modern C# is one of the most expressive, productive general-purpose languages ever designed—especially with **C# 15 (.NET 11)** adding native `union` types and exhaustive `switch` expressions alongside `record`s, strict nullability (`<Nullable>enable</Nullable>`), `Span<T>`, LINQ, and `async`/`await`.

However, on **desktop and mobile devices**—where users keep 15–30 apps open simultaneously and mobile OSes aggressively terminate background memory hogs—traditional .NET UI stacks frequently consume **300–500 MB of RAM** even when the application's actual domain data is under **15 MB**.

That 300–500 MB footprint comes from four stacked multipliers:

1. **Embedded Browser Bloat (Blazor Hybrid / WebView / Electron / Tauri WebView):**
   Blazor's programming model is a joy to write, but `BlazorWebView` embeds an entire browser engine (`WebView2` / Chromium on Windows, `WebKit` on macOS/iOS, `Android WebView`). Maintaining a live HTML DOM, CSS cascade engine, JavaScript VM, and tile compositor adds **150–350 MB** of baseline overhead before complex app state even begins.
2. **Retained OOP Widget Tree Explosion (WPF, WinUI, MAUI, Avalonia):**
   Traditional XAML UI frameworks allocate persistent heap `class` instances for every visual primitive (`Grid`, `Border`, `TextBlock`, `Style` setters, `BindingExpression`s, `PropertyChanged` delegates, and dependency-property dictionaries). A single complex list row can quietly allocate 40+ heap objects; 200 visible rows can generate hundreds of thousands of long-lived GC objects.
3. **"Lazy by Default" Tracing GC Heap Headroom:**
   By default, CoreCLR optimizes for server throughput rather than client footprint. When the runtime detects 16–32 GB of host RAM, it avoids compacting Gen1/Gen2 segments to save CPU cycles—allowing committed heap slack to balloon to hundreds of megabytes unless explicitly constrained (`System.GC.ConserveMemory`).
4. **JIT Compiler & Runtime Reflection Metadata:**
   Standard JIT deployment loads IL assemblies, reflection metadata tables, and dynamic codegen pages into memory (**~40–80 MB** baseline tax) before the first frame is drawn.

---

## 2. Why C# 15 + NativeAOT Changes What Is Possible

Two developments make a Rust-lean UI stack practical directly in C# without giving up C#'s developer ergonomics:

* **NativeAOT (`PublishAot=true`) + Full Trimming:** Compiles C# directly to native machine code ahead-of-time, stripping out the JIT compiler and unreferenced BCL metadata—dropping minimal runtime footprint to **~8–12 MB** and cold start to **< 100 ms**.
* **Modern Zero-Allocation C# Primitives:**
  * `Span<T>` / `ReadOnlySpan<byte>` (`"..."u8` UTF-8 literals)
  * `ref struct` builders and `[InterpolatedStringHandler]` (formatting dynamic values into unmanaged/arena UTF-8 buffers without allocating `System.String` on the GC heap)
  * `static` lambdas and function pointers (passing UI callbacks with zero `Action`/`Delegate` closure allocations)
  * C# 15 `union` types + `record`s for expressive, compiler-checked state modeling *(noting that C# 15's default `union` boxes value types into `object?`, so hot-path internal engine unions should use `[Union]` custom non-boxing structs or `record struct`s)*.
  * Roslyn **Source Generators**, allowing `.razor`-style declarative component files to compile directly into zero-allocation native struct calls at build time.

---

## 3. Ravia UI's Core Goals & Memory Budget

Ravia UI targets the sweet spot that previously required dropping down to pure Rust (`gpui`, `iced`, `slint`):

1. **Blazor-Like Developer Experience:** Declarative `.razor` components, `@code` state, CSS Flexbox/Grid + Tailwind-style utility classes, C# 15 domain modeling, and `async`/`await`.
2. **Zero Browser, Zero DOM, Zero Runtime CSS Parsing:** Compile components and styles ahead-of-time into flat GPU-ready primitives.
3. **Zero GC Allocations Per Rendered Frame:** Scrolling at 120 Hz or animating transitions allocates **0 bytes** on the managed GC heap—meaning the .NET GC stays completely asleep during UI interaction.
4. **0% Idle CPU:** Purely reactive/invalidated frame rendering—frames are computed and submitted *only* on input events, active animation ticks, or component state mutations.

### Target Memory Comparison (Typical Multi-View Desktop/Mobile App)

| Layer | Blazor Hybrid (`WebView`) | Ravia UI (`NativeAOT + GPU`) |
| :--- | :--- | :--- |
| .NET Runtime + Code | ~50 MB (CoreCLR + JIT + Metadata) | **~10 MB** (`PublishAot=true`, trimmed) |
| Browser / DOM / CSS Engine | ~200–350 MB (`WebView2` / `WebKit`) | **0 MB** |
| Per-Frame Element & Layout Tree | ~40 MB (`RenderTree` + JS interop) | **4 MB** (fixed unmanaged Ping-Pong Arena) |
| GPU Swapchain + Glyph/Icon Atlas | *(inside browser GPU process)* | **~15 MB** (`wgpu` / Metal / D3D12 / Vulkan) |
| App Domain State (C# Heap) | ~15 MB (+ lazy GC slack) | **~8 MB** (`GCConserveMemory=9`) |
| **Total Resident RAM** | **~300–450 MB** | **~35–40 MB** |
