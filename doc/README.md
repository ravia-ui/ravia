# Ravia UI — Project Vision & Architecture Docs

> *"Blazor is **B**rowser + Razor. **Ravia** is **Ra**zor **via** GPU — Blazor's component ergonomics compiled straight to native Metal, Direct3D 12, and Vulkan frames with zero embedded browser."*

**Ravia UI** is a cross-platform, GPU-accelerated declarative UI framework for modern **C# (.NET 11+ / C# 15 NativeAOT)** targeting **Windows, macOS, Linux, iOS, and Android** (with Phase-2 Web targets).

It builds on the productive Razor component model and CSS Flexbox/Tailwind-style layout ergonomics of Blazor—using Ravia's own dedicated **`.ravia`** component extension (`.ravia` + `.ravia.cs`, with backward-compatible `.razor` support) to avoid ASP.NET/HTML IDE analyzer conflicts—paired with the direct-to-GPU architecture and ~35–45 MB memory footprint of Rust's `gpui`, eliminating embedded browsers (`WebView2` / `WebKit`), DOM/CSS engines, and per-frame garbage collection allocations.

---

## Brand, Naming & Repository Conventions

* **Name:** **Ravia** / **Ravia UI**
* **Origin:** **Ra**zor **via** GPU (direct native frame rendering without a web browser).
* **Pronunciation:** **RAY-vee-ah** (`/ˈreɪ.vi.ə/` — matching the *Ra-* in *Razor*, which also cleanly avoids the Spanish *rabia* homophone).
* **Component File Extension:** **`.ravia`** (paired with **`.ravia.cs`** code-behind), based on Razor markup syntax (`@namespace`, `@using`, `@if`, `@for`, `@foreach`, `@key`, `@code`) with dedicated Roslyn-backed IDE tooling (`Ravia.LanguageServer`, Rider plugin, VS Code extension). Existing `.razor` / `.razor.cs` files remain supported by `Ravia.Compiler` for backward compatibility.
* **Ecosystem & CLI Conventions:**
  * Core packages: `Ravia`, `Ravia.UI`, `Ravia.Gpu`, `Ravia.Host`, `Ravia.Bridge`, `Ravia.Compiler`, `Ravia.LanguageServer`
  * Project template: `dotnet new ravia`
  * **Early Name Reservation Reminder:** Reserve the GitHub organization (e.g., `ravia-ui`) early, and **as soon as Milestone 0 (`M0`) works, publish an `0.0.1-alpha` placeholder to claim `Ravia` (and apply for `Ravia.*` ID prefix reservation) on NuGet.org**—clean 5-letter names get claimed quickly!
* **Repository & Open-Source Strategy:**
  * **Canonical Host:** **GitHub** — aligns directly with the .NET (`dotnet/runtime`, `dotnet/roslyn`) and GPU (`wgpu`, `taffy`, `gpui`) communities, enables passwordless NuGet OIDC Trusted Publishing, GitHub Discussions, and provides unlimited free GitHub Actions CI minutes across **Linux, Windows, and Apple Silicon macOS** runners (essential for compiling Metal shaders and iOS NativeAOT builds).
  * **License:** **Apache 2.0** (permissive adoption for commercial desktop, mobile, and iOS App Store NativeAOT binaries, explicit contributor patent grant/protection, and seamless compatibility with Apache-2.0 Rust crates like `wgpu`, `taffy`, and `gpui`).
    * *Alternative if file-level copyleft is ever desired:* **MPL 2.0** (works cleanly with static NativeAOT / iOS App Store linking without infecting commercial app code, while requiring modifications to Ravia's own source files to be shared back).
    * *Avoided licenses:* **GPL** (blocks commercial client app adoption) and **LGPL** (creates static-linking/relinking legal friction with `.NET NativeAOT` and encrypted iOS App Store binaries).

---

## Documentation Index

Start with the [canonical Ravia architecture and independence rules](02-architecture-and-rendering.md#canonical-ravia-architecture). The [DX2 implementation plan](build-improvement/dx2.plan.md) tracks migration and validation.

1. [**01 — Vision, Problem Statement & Motivation**](./01-vision-and-motivation.md)
   Why existing C# desktop and mobile apps bloat to 300–500 MB, where the memory actually goes, how C# 15 + NativeAOT changes the equation, and Ravia's target memory and performance budgets.
2. [**02 — Core Architecture: Razor Compiler, Frame Arena & Direct GPU**](./02-architecture-and-rendering.md)
   How `.razor` components compile via Roslyn Source Generators into zero-allocation `FrameArena` structs, `Taffy`-style flat-array Flexbox layout, `gpui`-style single-pass instanced GPU shaders, extensible `<GpuViewport>` slots (single-codebase `MapLibre` maps & zero-copy hardware `<Video>` playback), and Pure-C# vs. Hybrid C#+Rust build paths.
3. [**03 — Cross-Platform Hosts, Mobile, Web & System Bridge**](./03-cross-platform-and-mobile.md)
   Running across Windows, macOS, Linux, iOS, and Android; solving mobile text input (IME/autocorrect/autofill), scroll physics, and accessibility; thin custom window hosts + standalone `Microsoft.Maui.Essentials`; and Phase-2 Web trade-offs (`Ravia.Web` HTML + `MapLibre GL JS` vs. `Ravia.WebGpu` `<canvas>`, plus JS interop guardrails).
4. [**04 — Background Research: Zero-GC C# & Language Design Notes**](./04-background-language-and-compiler-notes.md)
   Foundational brainstorming on bridging C# developer flexibility with Rust memory efficiency, escaping tracing-GC overhead, C# 15 union memory layout nuances, and zero-GC compiler concepts.
5. [**05 — Execution Roadmap & Engine Design Checklist**](./05-roadmap-and-engine-checklist.md)
   Day-1 backend decision (`Path A` Hybrid Rust vs. `Path B` Pure C#), the original `M0`–`M3` milestone build sequence, `Debug` Hot Reload (`[MetadataUpdateHandler]`), bounded LRU image caches, `O(1)` Light/Dark theme tokens, HiDPI physical pixel snapping, and zero-GC spring animations.
6. [**Roadmap & Live Progress (`doc/roadmap/`)**](./roadmap/progress.md)
   * [**progress.md**](./roadmap/progress.md) — Live session hand-over, milestone snapshot, next steps, known issues, and session log.
   * [**roadmap.md**](./roadmap/roadmap.md) — Unified `M0`–`M7` implementation roadmap combining the core engine plan with `pt_app` (Perfect Timeline) rewrite requirements and Phase-2 Web.
   * [**milestones/**](./roadmap/milestones/README.md) — Per-milestone slice checklists, open forks, work found, and locked decisions (`m3.md`, `m4.md`, …).
   * [**known-issues-later.md**](./roadmap/known-issues-later.md) — Deferred architectural watch-items for `M5`–`M7` and release.
