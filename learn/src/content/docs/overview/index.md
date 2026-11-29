---
title: "Overview of Ravia UI"
description: "Learn what Ravia UI is, how it achieves ~33 MiB idle RAM and 120 Hz zero-GC rendering, and how it compares to Blazor, MAUI, and Electron."
---

**Ravia UI** (`RAY-vee-ah` — **Ra**zor **via** GPU) is an open-source (Apache 2.0), GPU-accelerated declarative UI framework for **C# 15 / .NET 11+ NativeAOT**.

It combines **Blazor's `.razor` component authoring model** and **compile-time Tailwind utility styling** with a `gpui`-inspired direct GPU engine (`wgpu` + `Taffy` Flexbox + shared-memory `FrameArena`), delivering native desktop performance without embedding a web browser (`WebView2` / `WebKit` / Chromium).

## Key Characteristics

| Metric | Ravia UI (`PublishAot=true`, macOS arm64 Retina) | Typical WebView / Electron App |
|---|---|---|
| **Idle Resident Memory (`phys_footprint`)** | **~33 MiB** (`M0`–`M2a` samples) | 180–450+ MiB |
| **Warm Frame Time (1920×1240 Retina)** | **~1.5–1.8 ms** (well under 8.33 ms 120 Hz budget) | 6–16+ ms |
| **Managed GC Allocation / Frame** | **0 bytes** (`GC.GetAllocatedBytesForCurrentThread()` delta = `0`) | Variable (DOM + JS GC) |
| **Idle CPU Utilization** | **0.0%** (demand-driven OS event sleep) | Background timers / compositor |
| **Draw Calls (typical UI screen)** | **1 draw call** (shadows, quads, borders, glyphs, atlas images) | Multi-pass browser compositor |
| **Runtime Reflection** | **None** (100% Roslyn Source Generated at compile time) | Varies |

## Why `.razor` Without HTML?

Ravia UI reuses `.razor` syntax (`@namespace`, `@using`, `@if`, `@for`, `@foreach`, `@key`, `@code`, `.razor.cs` code-behind) while replacing browser DOM elements (`<div>`, `<span>`, `<table>`, `IJSRuntime`) with **strongly typed, portable GPU primitives**:

- **Containers & Typography:** `<Row>`, `<Col>` (or `<Column>`), `<Box>`, `<Text>`, `<Br />` / `<br />`, and HTML-style bare text with inherited typography.
- **Interactive Controls:** `<Button>`, `<ScrollView>`, `<Virtualize>`, `<TextInput>` (with native macOS `NSTextInputClient` IME), `<Popover>`, `<Tooltip>`, and `<Image>`.

Because `Ravia.Compiler` validates every tag, attribute, Tailwind token, and event binding **at build time**, invalid HTML tags (`RAV001`), browser JS interop (`RAV002`), and typos in Tailwind utilities (`RAV010`) fail compilation immediately with actionable diagnostics.

:::note
Ravia UI never references `Microsoft.Maui.Controls` or WinUI 3 in its core or default hosts. Core rendering is 100% direct GPU; upcoming mobile milestones (`M2b`) will bind thin native `CAMetalLayer` / `SurfaceView` hosts directly to the same `Ravia.Gpu` engine.
:::

## Next Steps

- [Architecture & Rendering Pipeline](/overview/architecture/) — Understand how `.razor` compiles to a zero-GC `FrameArena` and single-pass GPU shaders.
- [Build your first Ravia UI app](/tutorials/first-app/) — Create and run a NativeAOT desktop app in 5 minutes.
- [What's New & Roadmap](/overview/whats-new/) — See everything shipped through Milestone `M2a.2` and what comes next.
