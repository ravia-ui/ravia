---
title: "Overview of Ravia UI"
description: "Learn what Ravia UI is, how it achieves ~33 MiB idle RAM and 120 Hz zero-GC rendering, and how it compares to Blazor, MAUI, and Electron."
---

**Ravia UI** (`RAY-vee-ah` — **Ra**zor **via** GPU) is an open-source (Apache 2.0), GPU-accelerated declarative UI framework for **C# 15 / .NET 11+ NativeAOT**.

It combines **Razor's declarative component authoring model** (using Ravia's own **`.ravia`** file extension, with backward-compatible `.razor` support) and **compile-time Tailwind utility styling** with a `gpui`-inspired direct GPU engine (`wgpu` + `Taffy` Flexbox + shared-memory `FrameArena`), delivering native desktop and mobile performance without embedding a web browser (`WebView2` / `WebKit` / Chromium).

## Key Characteristics

| Metric | Ravia UI (`PublishAot=true`, macOS arm64 Retina) | Typical WebView / Electron App |
|---|---|---|
| **Idle Resident Memory (`phys_footprint`)** | **~33 MiB** (`M0`–`M2a` samples) | 180–450+ MiB |
| **Warm Frame Time (1920×1240 Retina)** | **~1.5–1.8 ms** (well under 8.33 ms 120 Hz budget) | 6–16+ ms |
| **Managed GC Allocation / Frame** | **0 bytes** (`GC.GetAllocatedBytesForCurrentThread()` delta = `0`) | Variable (DOM + JS GC) |
| **Idle CPU Utilization** | **0.0%** (demand-driven OS event sleep) | Background timers / compositor |
| **Draw Calls (typical UI screen)** | **1 draw call** (shadows, quads, borders, glyphs, atlas images) | Multi-pass browser compositor |
| **Runtime Reflection** | **None** (100% Roslyn Source Generated at compile time) | Varies |

## Why `.ravia` (Razor-Based, Zero HTML)?

Although Ravia UI is based on Razor syntax (`@namespace`, `@using`, `@if`, `@for`, `@foreach`, `@key`, `@code`, and paired `.ravia.cs` code-behind), it introduces its own **`.ravia`** file extension rather than overloading `.razor`:

- Standard `.razor` files trigger built-in ASP.NET / Blazor HTML analyzers in IDEs (treating `<Col>` as HTML's void `<col>` tag and expecting `ComponentBase`).
- Naming components `App.ravia` + `App.ravia.cs` activates Ravia's Roslyn-backed **Language Server (`Ravia.LanguageServer`)** in JetBrains Rider and VS Code for clean syntax highlighting, Tailwind/C# completion, quick-fixes, and Go-to-Definition.
- Existing `.razor` + `.razor.cs` files remain **100% supported** by `Ravia.Compiler` for backward compatibility and gradual migration.

Inside `.ravia` (or `.razor`), Ravia replaces browser DOM elements (`<div>`, `<span>`, `<table>`, `IJSRuntime`) with **strongly typed, portable GPU primitives**:

- **Containers & Typography:** `<Row>`, `<Col>` (or `<Column>`), `<Box>`, `<Text>`, `<Br />` / `<br />`, and HTML-style bare text with inherited typography.
- **Interactive Controls:** `<Button>`, `<ScrollView>`, `<Virtualize>`, `<TextInput>` (with native macOS `NSTextInputClient` IME and pooled mobile overlays), `<Popover>`, `<Tooltip>`, and `<Image>`.

Because `Ravia.Compiler` validates every tag, attribute, Tailwind token, and event binding **at build time**, invalid HTML tags (`RAV001`), browser JS interop (`RAV002`), and typos in Tailwind utilities (`RAV010`) fail compilation immediately with actionable diagnostics.

:::note
Ravia UI never references `Microsoft.Maui.Controls` or WinUI 3 in its core or default hosts. Desktop and mobile (`net11.0-ios` / `net11.0-android`) share the same `.ravia` components, Flexbox layout engine, and single-pass `wgpu` shaders.
:::

## Next Steps

- [Architecture & Rendering Pipeline](/overview/architecture/) — Understand how `.ravia` compiles to a zero-GC `FrameArena` and single-pass GPU shaders.
- [Set up your computer](/fundamentals/set-up-your-computer/) — Install what you need for Android, iPhone, desktop and web.
- [Build your first Ravia UI app](/tutorials/first-app/) — Create and run a NativeAOT desktop app in 5 minutes.
- [IDE Tooling (`.ravia`, Rider & VS Code)](/fundamentals/ide-tooling/) — Install the Rider plugin or VS Code extension backed by `Ravia.LanguageServer`.
- [What's New & Roadmap](/overview/whats-new/) — See everything shipped through Milestone `M2c` and what comes next.
