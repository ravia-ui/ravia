# Ravia UI — Progress

This file is the **hand-over between sessions**. A new session reads it first (after [`AGENTS.md`](../../AGENTS.md)) to know what is done, what is in flight, and what comes next.

Rules:

- Keep it current and short: facts, status, and pointers, not explanations already in other documents.
- Mark items `[x]` only when they are done **and verified** (`make ci`, `make aot-check`, `make docs` pass as applicable).
- Milestone detail (slices, steps, work found during planning, decisions) lives in one file per milestone under [`milestones/`](milestones/); this file keeps the snapshot, cross-milestone known issues, and the session log.
- Newest session log entry on top. Keep at most the last 5 entries; older detail lives in git history.
- §5 holds only issues that affect day-to-day work now; issues for later milestones live in [`known-issues-later.md`](known-issues-later.md).

---

## 1. Snapshot

| | |
|---|---|
| **Updated** | 2026-12-05 (`M5` §0 forks `R1`–`R10` locked in `milestones/m5.md`, **`M5a.1`** Extended Node Side-Table ABI, Custom Variable Fonts, Typography, Color Emoji, `<RichText>` & `<SelectionArea>` implemented, review-converged & gate-verified — uncommitted on `main`) |
| **Branch** | `main` |
| **Last commit** | `c6019f1` Finalize and commit M4e (Portable .ravia Component Libraries, Custom @theme + /opacity, Compile-Time Constructor DI & [RaviaScoped], Reactive ILocalization, NuGet .xml LSP Docs & dotnet new ravialib) with all phases implemented and verified |
| **Uncommitted** | Complete `M5a.1` implementation + regression tests + Learn docs/snippets + `doc/roadmap/` updates (plus pre-existing `AGENTS.md`/`Makefile`/`tools/android-emu.sh` Android emulator convention updates). Ready to commit when requested. |
| **Current milestone** | **M5 🟡 In progress** ([`m5.md`](milestones/m5.md): §0 forks `R1`–`R10` locked; `M5a.1` implemented & gate-verified, uncommitted; `M5a.2`–`M5d` not started). |
| **Next step** | Commit verified **`M5a.1`** changes on `main` (when requested), then plan **`M5a.2`** (Float `AspectRatio`, `<Image>` Focal/Zoom Crop, `rotate-*`/Shear, GPU Gradients, `<SvgImage>` & `RaviaOffscreenRenderer`) — or independent parallel **`M5d`** (`Ravia.A2Ui`) — with `plan-critique-loop` |
| **Tests** | At `M5a.1` (uncommitted over `c6019f1`): `make ci` PASS (`fmt-check` clean, `lint` `0` warnings across all C#/iOS/Android projects + Rust `clippy` pedantic/nursery clean, `534/534` C# tests [`330` `Ravia.Tests`, `160` `Ravia.Compiler.Tests`, `44` `Ravia.LanguageServer.Tests`] at `90.03%` merged line coverage [`66,755/74,147`], `86/86` Rust tests at `92.12%` line coverage [`16,600/18,020`]); `make check-rust-mobile` PASS (`aarch64-apple-ios`, `aarch64-apple-ios-sim`, `aarch64-linux-android` `0` warnings); `make docs` PASS (`docfx metadata --warningsAsErrors` `0` warnings, `472` API pages across `12` namespaces, `514` Starlight pages built); Release NativeAOT `Ravia.Samples.M4b --smoke-check` PASS (`0` trim/AOT warnings, `18.79 ms` swapchain init, `27.95 ms` first frame, `draw_calls=1`, `36.95 MiB` idle / `39.78 MiB` active Retina `phys_footprint`, `1.449 ms` mean Retina frame time, `0 B` GC / 120f, `0` live idle frames); `ravia-code-review` (`verdict: clear`), `spec-auditor` (`Verdict: met (pass)`), and external code review (`ravia_font_clear_custom` native collectible-ALC purge, font-sync failure observability + missing-file check, and Unicode `Rune` word selection) converged cleanly; `ElementNode == 256 B`, `Style == 212 B`, `PrimitiveInstance == 80 B`, `FramePacket == 128 B`; max non-test file `984` LOC (`≤ 1,000`). |
| **Quality gate** | `make ci` (plus `make aot-check` and `make docs` on AOT/API/doc changes) |

## 2. Milestones

| Milestone | Status |
|---|---|
| Design documentation (`doc/01`–`doc/05`, `doc/roadmap/`) | ✅ Done (unified roadmap v1.10 2026-12-03; detailed plans/trackers through `M4`, `M5`–`M7` outlined against `pt_app`, `Spotgide-Blazor` & `gastro-support` reference benchmarks) |
| **M0** Walking skeleton | ✅ Done (`b6674ec`; [plan](../plans/m0-walking-skeleton.plan.md)) |
| **M1** Roslyn `.razor` compiler & reactive core | ✅ Done (`febfc1d`; [M1a](../plans/m1a-razor-compiler.plan.md), [M1b](../plans/m1b-reactive-core.plan.md)) |
| **M2** Core controls, macOS bridge, bare mobile hosts & `.ravia` LSP | ✅ Done (`3c159f5`, `f63de74`, `5c178e4`, `3799010`, `202abdc`; [M2a](../plans/m2a-core-controls.plan.md), [M2a2](../plans/m2a2-images-and-ime.plan.md), [M2b](../plans/m2b.plan.md), [M2c](../plans/m2c.plan.md), [LSP/Rider](../plans/ravia-lsp-rider.plan.md)) |
| **M3** `<GpuViewport>`, `<Video>`, `<NativeHost>` & Fragments | ✅ Done — [details](milestones/m3.md) (`M3a` `1a21701`/`9fb86fb` ✅, `M3b` `6597ec8` ✅, `M3b.2` `0e20134` ✅) |
| **M4** Blazor app DX, Responsive Layouts, `Ravia.Controls`, Animations, `Ravia.Testing`, Dev Tooling & `.ravia` Libraries | ✅ Done — [details](milestones/m4.md) (`c562a8a`, `314a474`, `847c48e`, `e501168`, `de4d8f4`, `2a861d7`, `751d045`, `83d5b2b`, `5eaad46`, `65034ba`) |
| **M5** Studio canvas, variable fonts, 2D `<Canvas>`, gestures, `Ravia.Maps` & `Ravia.A2Ui` | 🟡 In progress — [details](milestones/m5.md) (`§0` locked `R1`–`R10`; `M5a.1` implemented & verified, uncommitted; `M5a.2`–`M5d` not started) |
| **M6** Extensible `Ravia.Bridge`, Native Swift/Kotlin/Rust Plugins & `pt_app` rewrite | ⬜ Outline only — needs `milestones/m6.md` grounded against `pt_app` & `pt-engine` before starting |
| **M7** Windows/Linux desktop hosts & Phase-2 Web | ⬜ Outline only — needs `milestones/m7.md` before starting |

Milestone scope and "done when": [`doc/roadmap/roadmap.md`](roadmap.md).

## 3. Done

### Documentation (in `doc/` and `learn/`)

- [x] Core architecture & vision docs (`doc/01`–`doc/05`, [`doc/README.md`](../README.md))
- [x] Unified roadmap v1.10 (`M0`–`M7`, anchored to three real-world benchmarks — `pt_app` Flutter+Rust, `Spotgide-Blazor` Blazor+MAUI+Web, and `gastro-support` Flutter+ASP.NET Core .NET 11 — covering multi-platform templates / `.ravia` debugging / `[RaviaPreview]`, unified `IRaviaDriver` live-app E2E & Live Visual Tree/MCP tooling, 5-layer zero-GC UI animations, tablet-first progressive/responsive layouts, 4-tier external `.ravia` component library & Swift/Kotlin/Rust native plugin ecosystem, `Ravia.MapLibre`, `<DataGrid>`, `<SelectionArea>`, `<SvgImage>`, color emoji / `<RichText>` / gradients, `IWebAuthenticator` / deep links / `IPrintService`, and `M5d` `Ravia.A2Ui` v1.0 generative UI renderer) ([`roadmap.md`](roadmap.md))
- [x] Ravia UI Learn documentation site (`learn/`, DocFX + Astro Starlight + compile-checked `learn/snippets/`, `f63de74`)

### Milestone details

Shipped & active milestone detail lives in [`milestones/`](milestones/) and locked plans live in [`../plans/`](../plans/):

- **M0 — Walking skeleton:** ✅ `b6674ec` ([plan](../plans/m0-walking-skeleton.plan.md)) — macOS `wgpu` Metal host, 4 MB Ping-Pong `FrameArena`, `taffy` Flexbox, single-pass SDF + glyph atlas, NativeAOT `< 35 MB`, `0 B` GC
- **M1 — `.razor` compiler & reactive core:** ✅ `febfc1d` ([M1a](../plans/m1a-razor-compiler.plan.md), [M1b](../plans/m1b-reactive-core.plan.md)) — Roslyn `IIncrementalGenerator`, compile-time Tailwind, `ComponentHost`, subtree memoization, `Debug` Hot Reload, spring animations
- **M2 — Core controls, macOS bridge, mobile hosts & `.ravia` LSP:** ✅ `3c159f5`, `5c178e4`, `3799010`, `202abdc` — `<ScrollView>`, `<Virtualize>`, `<Popover>`, `<Tooltip>`, `<TextInput>` + IME, `<Image>` LRU, macOS `Ravia.Bridge` + VoiceOver, bare iOS/Android hosts + `Ravia.Bridge.MauiEssentials` + safe areas, `.ravia` extension + `Ravia.LanguageServer` + Rider plugin
- **M3 — `<GpuViewport>`, `<Video>`, `<NativeHost>` & Fragments:** ✅ `1a21701`, `9fb86fb`, `6597ec8`, `0e20134` ([`m3.md`](milestones/m3.md)) — `<GpuViewport>`, zero-copy YUV `<VideoSurface>` + `<NativeHost>` DRM underlay, zero-GC `RenderFragment` / `RenderFragment<TContext>`, 50-bit `StyleOverride`, blittable `UiCommand`, and built-in `<Video>` / `<VideoScrubber>` controls
- **M4 — Blazor App DX, Responsive Layouts, `Ravia.Controls`, Animations, `Ravia.Testing`, Dev Tooling & `.ravia` Libraries:** ✅ `c562a8a`..`65034ba` ([`m4.md`](milestones/m4.md)) — dynamic `Style`, `#line` `.ravia` breakpoints, `[CascadingParameter]`, responsive `sm:`–`xl:` + `ViewportInfo`/`BreakpointEpoch`, `Observe(...)`, `@bind`, post-layout GPU `VisualEffect` transitions, CSS Grid, `<Icon>`, SDF tap-ripple, `<AnimatedPresence>`, `<TextArea>`, `Ravia.Navigation` + leave guards + nested shells, 16 `Ravia.Controls` + `<Form>`, `Ravia.Testing` (`IRaviaDriver`, `RaviaTestHost`, `VisualLinter`), `Ravia.Diagnostics` + MCP + `RaviaRemoteDriver`, `Ravia.App` + `Ravia.Templates` (`dotnet new ravia` & `ravialib`) + `[RaviaPreview]` + `src/Ravia.Cli`, `_Imports.ravia`, `[assembly: RaviaAssetPackage]`, custom `@theme` + GPU `/opacity`, compile-time Constructor DI & `[RaviaScoped]`, reactive `ILocalization`, and NuGet `.xml` LSP docs

## 4. Next

The active milestone's remaining steps live in its progress file; this list holds only the next one or two concrete steps.

- [ ] **Commit verified `M5a.1` (`Extended Node ABI, Custom Variable Fonts, Typography, Color Emoji, <RichText> & <SelectionArea>`)** ([`m5.md`](milestones/m5.md) §1): all phases implemented, reviewed (`ravia-code-review` `clear`, `spec-auditor` `met`, external code review applied), and gate-verified (`534/534` C# @ `90.03%`, `86/86` Rust @ `92.12%`, `make check-rust-mobile`, `make docs` `514` pages, Release NativeAOT `--smoke-check` PASS `0` warnings / `0 B` GC / `27.95 ms`) — ready to commit on `main` when requested
- [ ] **Plan `M5a.2` (Float `AspectRatio`, `<Image>` Focal/Zoom Crop, `rotate-*`/Shear, GPU Gradients, `<SvgImage>` & `RaviaOffscreenRenderer`)** — or independent parallel **`M5d` (`Ravia.A2Ui`)** — using `plan-critique-loop` ([`m5.md`](milestones/m5.md) §1)

## 5. Known issues and open points

Issues that affect day-to-day work now. Cross-milestone items deferred to `M5`–`M7` and public release live in [`known-issues-later.md`](known-issues-later.md).

| Item | Notes |
|---|---|
| `M0` & `M2b` NativeAOT idle `phys_footprint` on macOS (`make aot-check`) | `Ravia.Samples.M0` fluctuates around `33.13–35.31 MiB` vs its `35.00 MiB` gate depending on macOS WindowServer/Metal state (while passing `0` warnings, `0 B` GC, `0` idle frames, `1.55 ms` mean Retina frame time; `M3b` improved to `49.74–51.44 MiB < 56 MiB`). `M2b` (`MacOsBridge.CreateDefault` + `NSApplication.mainMenu`) previously measured `39.86 MiB` vs `35 MiB`. Profile `M0` with `vmmap -summary` before adjusting gates or trimming baseline allocations. |
| Mobile `.NET` SDK paths in JetBrains Rider (`RaviaUi.slnx`) | `Ravia.Host.iOS`, `Ravia.Host.Android`, `Ravia.Bridge.MauiEssentials`, and `Ravia.Samples.M2c.{iOS,Android}` build directly in `RaviaUi.slnx` (`net11.0-ios` Xcode `27.2`, `net11.0-android` API `37.0`). In Rider, ensure *Settings → Build, Execution, Deployment → Android* points to `~/Library/Android/sdk` and *Apple Platforms* points to `/Applications/Xcode-27.2.0.app`. |
| NuGet `Ravia` / `Ravia.*` name reservation | Reminder from `doc/05`: publish an alpha placeholder and reserve the `Ravia.*` package prefix on NuGet.org before public announcement (tracked for `M6c` or earlier at user discretion). |

## 6. Working locally

Standard commands from the repository root (`make help` lists every target):

- `make ci` — full gate (`fmt-check`, `lint`, `coverage` ≥ 90% C# & Rust, `0 B` GC checks)
- `make aot-check` — Release `PublishAot=true` verification
- `make docs` — DocFX metadata + Astro Starlight + compile-checked `learn/snippets/`
- `make check-rust-mobile` — cross-check `native/ravia_native` for iOS, iOS Simulator, and Android

## 7. Session log

### 2026-12-05 — Locked `M5` §0 (`R1`–`R10`) & implemented + verified `M5a.1` (Extended Node ABI, Custom Variable Fonts, Typography, Color Emoji, `<RichText>` & `<SelectionArea>`, uncommitted over `c6019f1`)

- Created [`doc/roadmap/milestones/m5.md`](milestones/m5.md) grounded against `pt_app`, `Spotgide-Blazor`, and `gastro-support`, locked `M5` §0 forks (`R1`–`R10`), and locked `M5a.1` **Path A** (`D1`–`D12`, **GO**) in [`m5a1-extended-abi-fonts-emoji-richtext-selection.plan.md`](../plans/m5a1-extended-abi-fonts-emoji-richtext-selection.plan.md) after `plan-critic` + `implementation-readiness-check`.
- Implemented all `M5a.1` phases across Rust (`abi_m5a.rs`, `abi_validate.rs`, `atlas_fonts.rs`, `atlas_rich.rs`, `atlas_rich_query.rs`, `atlas_color.rs`, `ffi_m5a.rs`, `gpu/emit_m5a.rs`, `primitives.wgsl` dual-sampled `@binding(6)` premultiplied `Rgba8Unorm` color-emoji atlas with lazy `1×1` placeholder & `16 MiB` LRU budget, preserving `ElementNode == 256 B` / `Style == 212 B` / `PrimitiveInstance == 80 B`), Core C# (`NodeExt`, `FrameArena.M5a.cs`, `FrameBuilder.M5a.cs`, `RaviaFontRegistry` ALC-safe bootstrap & all-renderer sync, `SelectionAreaStateTable*.cs`, `InteractionController.Selection.cs` with clip/overlay-aware hit-testing & behind-text selection quads), Compiler + LSP (`<RaviaFont>` MSBuild props + `[assembly: RaviaFontPackage]`, typography tokens + container inheritance, `<RichText>`/`<Span>` boundary whitespace preservation & `@foreach` keyed `OnClick`, `<SelectionArea>`/`<SelectionOptOut>`/`Selectable="false"`, `RAV035`–`RAV037`, `Ravia.LanguageServer` primitive projection & `<RaviaFont>` completions), Diagnostics/Testing/CLI, `Ravia.Samples.M4b` Typography tab (`M5a1TypographyPage.ravia`), and Learn guide + compile-checked snippets.
- Converged `ravia-code-review` (`verdict: clear`, fixing area-compaction entry remapping, clip/overlay/border hit-testing, transformed `TextOverflow::Fade`, lossless `NodeExt` diagnostics overrides, monotonic non-overlapping span & FFI bounds validation, variable `wght` routing, strikethrough Y parity, stale color-texture reset on color-free slot reuse, bare-text `NodeExt` inheritance, 0-GC unnormalized font family lookup, and inline `<Span>` line-height growth) and `spec-auditor` (`Verdict: met (pass)`, fixing `<Span>` whitespace preservation, `Ravia.LanguageServer` projection + `<RaviaFont>` completions, `RichTextSpan.Inherit` default overloads, Frame-1 emoji font preloading, and full Must-Fail test coverage).
- Verified `make ci` (`534/534` C# tests @ `90.03%`, `86/86` Rust tests @ `92.12%`, `0` warnings), `make check-rust-mobile` PASS (`aarch64-apple-ios`, `aarch64-apple-ios-sim`, `aarch64-linux-android`), `make docs` PASS (`0` DocFX warnings, `472` API pages, `514` Starlight pages), Release NativeAOT `Ravia.Samples.M4b --smoke-check` PASS (`0` trim/AOT warnings, `27.95 ms` first frame, `36.95 MiB` idle, `1.449 ms` mean Retina frame time, `0 B` GC / 120f, `0` idle frames), and all non-test files `≤ 984` LOC (`≤ 1,000`). External code review fixes applied (`ravia_font_clear_custom` native collectible-ALC purge, `RaviaGpuContext` font-sync failure observability + missing-file rejection, Unicode `Rune` double-click word selection). Left uncommitted on `main` per user rule.

### 2026-12-04 — Shipped & committed `M4e` (Portable `.ravia` Component Libraries, Custom `@theme` + `/opacity`, Compile-Time DI & `[RaviaScoped]`, Reactive `ILocalization`, NuGet `.xml` LSP Docs & `dotnet new ravialib`, `65034ba`) — **Closes `M4` ✅**

- Planned and locked `M4e` Path A (`D1`–`D12`, **GO**) in [`m4e-component-libraries-compiler-dx.plan.md`](../plans/m4e-component-libraries-compiler-dx.plan.md) after `plan-critic` review + 2-pass `implementation-readiness-check` (`0` ABI struct size changes).
- Implemented folder-scoped `_Imports.ravia` / `_Imports.razor` & `<RaviaUsing>` (pipe-delimited `_RaviaAssetManifest`/`_RaviaGlobalUsings` in `Ravia.Compiler.props` avoiding `.editorconfig` `;` comments); compile-time `[assembly: RaviaAssetPackage]` + `asset://{PackageId}/...` (`RAV021`) & lazy cached monochrome SVG `RaviaIconAsset` (`<Icon Src="asset://..." />`); project-root `ravia.theme.json`/`ravia.theme.css` (GPU slots `24..63`, `RaviaThemeTokens.g.cs`, `RAV034`) + GPU `/0`–`/100` theme opacity (`THEME_ALPHA_SCALE_FLAG` in `abi.rs`/`primitives.wgsl`/`Geometry.cs`/`ThemePalette.cs`/`TailwindStylePatchParser.Tokens.cs`); zero-NuGet-dep DI core (`IServiceProvider`, `RaviaServiceScopeHandle.From`, `GetOptionalValue<T>`, flat active-service stack, `[RaviaScoped]` unmount/ctor-throw disposal, `Ravia.Navigation` DI, `ComponentScene.initialDarkTheme`) + compile-time Constructor DI (`[RaviaActivator]`, `RAV031`/`RAV032`) & `protected` `@inject` / inherited `[Inject]` (`RAV033`); copy-on-write lock-free `RaviaLocalization` (`InvariantGlobalization`-safe BCP-47 fallback, `ComponentHost._cultureEpoch`, `FrameBuilder.LocalizeUtf8`); mtime-validated `XmlDocumentationResolver` + `XmlDocFormatter` + `LogicalName`/`Link` asset discovery in `Ravia.LanguageServer`; `dotnet new ravialib` in `Ravia.Templates` dogfooded in `Ravia.Controls` (`PrivateAssets="all"`); interactive **DI & L10n** tab in `Ravia.Samples.M4b` using `Microsoft.Extensions.DependencyInjection` `11.0.0`; and Learn guides + compile-checked `M4eEcosystemSnippets.cs`.
- Converged `ravia-code-review` (`verdict: clear`, fixing `RaviaLocalization` copy-on-write race, nullable value-type DI `GetOptionalValue<T>`, peer `.ravia` `@code`/code-behind `[Inject]` inheritance, `protected` `@inject` + `_Imports` `#line` mapping, `XmlDocumentationResolver` mtime cache, `ComponentScene.initialDarkTheme`, and CSS duplicate-color `RAV034`), `spec-auditor` (`Verdict: met`), and external code review (`ProjectDiscovery.cs` `LogicalName` → `Link` → relative-path asset discovery parity with `Ravia.Compiler.props`).
- Verified `make ci` (`506/506` C# tests @ `90.06%`, `80/80` Rust tests @ `92.36%`, `0` warnings), `make pack` PASS (`Ravia.Controls.nupkg` verified zero `Ravia.Compiler` dependency), live `dotnet new ravialib` E2E PASS (`2/2` tests, `0 B` GC, `0` visual issues), `make check-rust-mobile` PASS, `make docs` (`0` DocFX warnings, `457` API pages, `498` Starlight pages), `Ravia.Samples.M4b` Release NativeAOT `--smoke-check` PASS w/ `Microsoft.Extensions.DependencyInjection` (`38.75 MiB` idle, `22.56 ms` first frame, `0 B` GC / 120f, `0` idle frames) and `-p:EnableRaviaDiagnostics=true` (`38.59 MiB` idle, `0` trim/AOT warnings), and all non-test files `≤ 998` LOC. Committed & pushed on `main` (`65034ba`).

### 2026-12-04 — Shipped & committed `M4d.2` (`Ravia.App`, `Ravia.Templates` `dotnet new ravia` / `--split`, `[RaviaPreview]` & Unified `src/Ravia.Cli`, `5eaad46`)

- Planned and locked `M4d.2` Path A (`D1`–`D12`, **GO**) in [`m4d2-templates-preview-cli.plan.md`](../plans/m4d2-templates-preview-cli.plan.md) after `plan-critic` review + `implementation-readiness-check` (`0` Rust / `0` ABI changes).
- Implemented `[RaviaPreview]` (`RaviaPreviewAttribute`, `IRaviaPreviewProvider`, `RaviaPreviewRegistry`) and `@attribute [...]` directive parsing/emission across `Ravia.Compiler` + `Ravia.LanguageServer` (reflection-free `#if DEBUG || RAVIA_PREVIEW` `RaviaPreviewRegistry.g.cs` with `RAV030` validation for invalid targets, cross-partial constructors, accessibility, signatures, and span-keyed duplicates); NativeAOT `RaviaPreviewRunner`, `PreviewViewportSpec`, pure-C# `PreviewRedlineRenderer`, and `src/Ravia.Testing/buildTransitive/Ravia.Testing.targets`; packable `src/Ravia.App` (`Ravia.App.props`/`targets`, MAUI-style single-project `Platforms/{Desktop,iOS,Android}` scoping, iOS `DirectPInvoke`, `RaviaRepoRoot` local dev mode, zero `Microsoft.Maui.Controls`) and `templates/Ravia.Templates` (`dotnet new ravia` single-project + `--split` + `--desktop-only` + `--ravia-repo` + `--app-id`, multi-screen zero-GC starter app + `AppWidgetTests`); unified CoreCLR `src/Ravia.Cli` (`PackAsTool=true`, `ravia preview` collectible ALC discovery across Exe/Library targets, `ravia schema` single-source-of-truth Tailwind/component dump, `ravia mcp`, `ravia devices` over extended `MobileDiagnosticsHelper`); `Ravia.Samples.M4b` dogfooding; and Learn docs + compile-checked `M4d2PreviewSnippets.cs`.
- Converged `spec-auditor` (`Verdict: met`), `ravia-code-review` (`verdict: clear`, fixing collectible ALC `RaviaPreviewRegistry.UnregisterAssembly` teardown, starter template `NotesPage.ravia` zero-GC `List<NoteItem>` + cached `RowTestId`, duplicate `[RaviaPreview]` span dedup & cross-partial ctor analysis, CLI hardening, linear wildcard matching, and `Ravia.Templates.csproj` `PackagePath="content"`), and external code review + delta pass (process-tree kill/reap on cancellation in `MobileDiagnosticsHelper.SystemProcessCommandRunner` and `ReparsePoint` symlink-cycle skipping in `SchemaExporter`).
- Verified `make ci` (`485/485` C# tests @ `90.13%`, `78/78` Rust tests @ `92.36%`, `0` warnings across all 34 C#/iOS/Android/Rust projects), `make pack` PASS, `make check-rust-mobile` PASS, `make docs` (`0` DocFX warnings, `449` API pages, `488` Starlight pages), `Ravia.Samples.M4b` Release NativeAOT `--smoke-check` PASS stripped (`35.50 MiB`) & `-p:EnableRaviaDiagnostics=true` (`36.27 MiB`, `0` trim/AOT warnings, `0 B` GC, `0` idle frames), E2E `dotnet new ravia` single-project/`--split`/`--desktop-only` + `ravia preview` on `Ravia.Samples.M4b` (`6` artifacts, `0` errors), and all non-test files `≤ 929` LOC. Committed & pushed on `main` (`5eaad46`).

### 2026-12-04 — Shipped & committed `M4d.1` (`Ravia.Diagnostics`, Live Surface Capture, GPU Box-Model/Pick Overlay, `RaviaRemoteDriver`, Mobile CI Helpers, MCP Bridge & `Ravia.Analyzers`, `83d5b2b`)

- Split `M4d` into `M4d.1` + `M4d.2` and locked `M4d.1` Path A (`D1`–`D10`, **GO**) in [`m4d1-diagnostics-remote-driver-mcp.plan.md`](../plans/m4d1-diagnostics-remote-driver-mcp.plan.md) after `plan-critic` review + `implementation-readiness-check` (`0` ABI struct size changes).
- Implemented lazy `ravia_surface_capture_rgba8` live surface readback in Rust/`Ravia.Gpu` (`0 B` idle VRAM, temporary mobile focused `<TextInput>` GPU glyph unsuppression during capture); `#if DEBUG || RAVIA_DIAGNOSTICS` compile-time `SourceMap` (`.ravia` primitives, `@foreach` base-key tracking, parent `0x8000_0000u | callSiteId` fallback for C# `Ravia.Controls`) + reflection-free secret-masked `InspectState()`; `ArenaOverlayCheckpoint` snapshot/restore GPU Box-Model / Safe-Area / Memoization-Flash / HUD & Tap-to-Pick overlay (`HitTester.HitTestAnyVisibleNode`, `KeyCode.F12`, `0 B` steady-state GC); `.targets`-wired loopback `ws://127.0.0.1:5921` multi-client JSON-RPC 2.0 agent (port-busy ephemeral fallback, CSWSH `Origin` `403` guard, bearer auth, cached `[FeatureSwitchDefinition]` `RaviaDiagnosticsRegistry.IsSupported` stripped in standard Release NativeAOT); `RaviaRemoteDriver : IRaviaDriver`, `ArgumentList`-hardened `MobileDiagnosticsHelper`, BOM-free `RaviaDiagnosticsMcpServer` (`export_e2e_test`), plus repo-wide `tools/Ravia.Analyzers` (`RVIA1001` banning `out` discards on `[MaybeNullWhen]`/`[MaybeNull]`/`[CanBeNull]` non-nullable reference `out` parameters).
- Converged `ravia-code-review` (`verdict: clear`, fixing per-frame `UiTreeProjector` allocation via zero-GC `RefreshInspectedNodeIndexZeroGc`, explicit-interface `InspectState` guard, MCP `sendKey` schema/fallback, Retina/mobile `SetViewport`, and iOS/Android `RequestFrame()` wakeups), `spec-auditor` (`Verdict: met`), and external code review (bounded `MaxGestureDurationSeconds = 60.0` / `MaxDragSteps = 1,000`, WebSocket `rpc.cancel` + disconnect propagation, and uncanceled `finally` `HandlePointerCancel`/`TouchEventKind.Cancel` cleanup).
- Verified `make ci` (`462/462` C# tests @ `90.13%`, `78/78` Rust tests @ `92.36%`, `0` warnings across all 31 C#/iOS/Android/Rust projects), `make check-rust-mobile` PASS, `make docs` (`0` DocFX warnings, `434` API pages across `12` namespaces, `472` Starlight pages), `Ravia.Samples.M4b` Release NativeAOT `--smoke-check` PASS both stripped and `-p:EnableRaviaDiagnostics=true` (`0` trim/AOT warnings, `0 B` GC, `0` idle frames), and all non-test files `≤ 998` LOC. Committed & pushed on `main` (`83d5b2b`).

### 2026-12-03 — Shipped & committed `M4c` (`Ravia.Testing` UI Testing Harness & Zero-GC `TestId`, `751d045`)

- Planned and locked `M4c` Path A (`D1`–`D14`, **GO**) in [`m4c-ravia-testing.plan.md`](../plans/m4c-ravia-testing.plan.md) after `plan-critic` review + `implementation-readiness-check` (`0` Rust / `0` ABI changes).
- Implemented zero-GC `TestId` plumbing across core (`AccessibilityMetadataTable`, `TextInputStateTable`, `FrameBuilder.SetTestId`), `Ravia.Compiler` + `Ravia.LanguageServer` (extracting `EmitTooltip` into `RazorCodeEmitter.Overlays.cs` to keep `Controls.cs` at 883 LOC), and all 16 `Ravia.Controls`; built test-framework-agnostic `src/Ravia.Testing` (zero third-party NuGet deps): shared wire-safe `IRaviaDriver`, in-process `RaviaTestHost` + lazy/resizable `TestFrameRenderer` (`NativeMemory` readback slab + dynamic `TrimImageCache`) + synchronous `0 B` GC harness (`ZeroGcAssert`), `UiTreeProjector` + NativeAOT `[JsonSerializable]` `LayoutGeometryJson` (password `\u2022` masking), pure-C# multi-bit-depth (`1/2/4/8/16`-bit) `PngCodec` + golden/mockup heatmap `ImageDiffer`, 5-rule `VisualLinter` (WCAG 2.1 SC 1.4.3 defaults), 6 test suites, and Learn docs + compile-checked `M4cTestingExample.ravia`.
- Converged `ravia-code-review` (`verdict: clear`, fixing 10 findings including closure-free `StepFrame`/`Pump`/`AdvanceTime`/`SetTheme`, outer `<ScrollView>` inner-offset projection + `precise: true` wheel steps, unified `>` tie-breaker, bounded `PumpAndSettle` with `CancellationToken`, unconditional `SetTestId` clear, half-open `IgnoreRegions`, and zlib Adler-32 EOF verification), `spec-auditor` (`Verdict: met`), and external code review (strict `(ComponentId, StableKey)` stale-target rejection, `ImageDiffer` `long`/`Array.MaxLength` overflow guard, plus a zero-GC `RaviaGpuContext._primaryRenderer.SetTarget` weak-handle reuse fix after renderer resize).
- Verified `make ci` (`446/446` C# tests @ `90.14%`, `76/76` Rust tests @ `92.20%`, `0` warnings across all C#/iOS/Android/Rust targets), `Ravia.Testing` Release AOT-analyzer build (`0` warnings), Learn docs (`0` DocFX warnings, `403` API pages, `440` Starlight pages), `Ravia.Samples.M4b` Release NativeAOT `--smoke-check` (`37.83 MiB` idle / `40.72 MiB` active Retina, `13.76 ms` first frame, `1.322 ms` mean Retina frame time, `0 B` GC, `0` idle frames), and all non-test files `≤ 998` LOC. Committed & pushed on `main` (`751d045`).

## 8. Prompt for the next session

Copy everything inside the block into a new chat in this repository.

```text
You are continuing work on Ravia UI in this repository.

Start by reading, in this order:
1. AGENTS.md
2. doc/roadmap/progress.md (status, what is next, known issues)
3. doc/roadmap/roadmap.md (unified M0–M7 scope and done-when, especially §M5)
4. doc/roadmap/milestones/m5.md (locked M5 §0 forks R1–R10 and M5a.1–M5d slice breakdown)

State: branch main, last commit c6019f1 (M4e finalized; M0–M4 100% complete). `M5a.1` (Extended Node Side-Table ABI, Custom Variable Fonts, Typography, Color Emoji, `<RichText>` & `<SelectionArea>`) is fully implemented, review-converged (`ravia-code-review`: `clear`, `spec-auditor`: `met`, external code review applied), and gate-verified (`make ci`: 534/534 C# @ 90.03%, 86/86 Rust @ 92.12%, 0 warnings; `make check-rust-mobile` PASS; `make docs` 514 pages / 0 warnings; Release NativeAOT `Ravia.Samples.M4b --smoke-check` PASS 0 warnings / 27.95 ms first frame / 0 B GC / 0 idle frames / 36.95 MiB idle; max non-test file 984 LOC), currently uncommitted on `main`. Check `git status` and `git log` first.

Next task:
- If `M5a.1` is still uncommitted, ask me whether to commit it on `main` first.
- Then plan **`M5a.2`** (Float `AspectRatio`, `<Image>` Focal/Zoom Crop, `rotate-*`/Shear, GPU Gradients, `<SvgImage>` via `resvg`/`usvg` & `RaviaOffscreenRenderer`) — or confirm whether to plan independent parallel **`M5d`** (`Ravia.A2Ui`) next — using `plan-critique-loop` against `doc/roadmap/milestones/m5.md` (`R1`–`R10`).

Rules: follow all AGENTS.md invariants (0 B steady-state GC, NativeAOT with zero trim/AOT warnings, 0.0% idle CPU, zero Microsoft.Maui.Controls, ≤ 1,000 LOC per non-test file, and RVIA1001 no `out` discards on [MaybeNullWhen] non-nullable reference parameters); do not commit or push unless I ask; use the session-handoff skill to update doc/roadmap/ when a slice or session wraps up.
```
