---
title: "Templates, [RaviaPreview] & ravia CLI"
description: "Scaffolding cross-platform Ravia apps with dotnet new ravia (MAUI-style single-project and --split layouts via Ravia.App.targets), authoring reflection-free [RaviaPreview] components, and using the unified ravia CLI (preview, schema, mcp, devices)."
---

Ravia UI ships a thin MSBuild target package (`Ravia.App`), a `dotnet new` template pack (`Ravia.Templates`), reflection-free compile-time `[RaviaPreview]` rendering, and a unified `ravia` CLI tool (`Ravia.Cli`) so both developers and AI agents can scaffold, preview, inspect, and validate cross-platform apps with zero `Microsoft.Maui.Controls` and `0 B` steady-state GC.

## Scaffolding a Cross-Platform App (`dotnet new ravia`)

Install the template pack from NuGet (or locally after running `make pack`):

```bash
dotnet new install Ravia.Templates::0.1.0-alpha.6
dotnet tool install -g Ravia.Cli --version 0.1.0-alpha.6

# Install what is missing to build for Android, iPhone, desktop or web (asks first)
ravia setup

# Default MAUI-style single multi-targeted project (net11.0;net11.0-ios;net11.0-android + Platforms/)
dotnet new ravia -n FieldNotes

# Split layout (FieldNotes.Shared + FieldNotes.Desktop / iOS / Android heads)
dotnet new ravia -n FieldNotes --split

# Desktop-only layout (omits net11.0-ios / net11.0-android when mobile workloads are not installed)
dotnet new ravia -n FieldNotes --desktop-only

# Standalone design-system styled app (ravia.theme.css + Default/Glass/Compact Systems + tests)
dotnet new raviastyled -n StyledNotes
dotnet new raviastyled -n StyledNotes --desktop-only

# Optional: dogfood directly against a local RaviaUi repo checkout via --ravia-repo /path/to/RaviaUi
```

`Ravia.App.targets` handles platform scoping automatically without `Microsoft.Maui.Controls`:

- **`Platforms/Desktop/`**, **`Platforms/iOS/`** (`Info.plist` mapped via `Link="Info.plist"`), and **`Platforms/Android/`** (`AndroidManifest.xml`) are scoped automatically by `RaviaTargetPlatform`.
- **Release NativeAOT defaults:** Desktop, Android and iPhone `Release` builds enable `PublishAot=true` (on iPhone with `dotnet publish`; see [Phone apps](/fundamentals/native-aot/#phone-apps-android--iphone)). Desktop builds also enable `System.GC.ConserveMemory=9`, `DirectPInvoke` (`ravia_native`), and Apple framework linker arguments while stripping `Ravia.Diagnostics` and `RaviaPreviewRegistry.g.cs` to `0 B`.
- **Starter quality gate:** Every scaffolded solution includes a paired `MyApp.Tests` project verifying multi-screen navigation, `<Form>` editing, `VisualLinter`, and `ZeroGcAssert` (`0 B` steady-state GC).

## Reflection-Free `[RaviaPreview]` & `@attribute`

Annotate any parameterless `.ravia` component (`@attribute [RaviaPreview(...)]`), C# `RaviaComponent` / `.ravia.cs` partial class, or `static` parameterless method returning `RaviaComponent` (for injecting ViewModels or parameters):

[!code-csharp[M4d2PreviewSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/M4d2PreviewSnippets.cs)]

`Ravia.Compiler` validates targets at build time (reporting **`RAV030`** on invalid targets, missing accessible parameterless constructors, non-`static` or parameterized methods, or duplicate preview names) and emits `RaviaPreviewRegistry.g.cs` guarded by `#if DEBUG || RAVIA_PREVIEW` with both `[assembly: RaviaPreviewProviderAttribute]` (`IRaviaPreviewProvider`) and a `[ModuleInitializer]`—incurring **`0 B`** in standard `Release` NativeAOT builds.

## Unified `ravia` CLI (`Ravia.Cli`)

Install `Ravia.Cli` as a .NET tool (`PackAsTool=true`, command `ravia`) or run directly via `dotnet run --project src/Ravia.Cli`:

| Command | Purpose |
|---|---|
| `ravia setup [--target android\|ios\|desktop\|web]` | Installs the workloads, Android SDK, JDK and NativeAOT packages that are missing, after asking. See [Set up your computer](/fundamentals/set-up-your-computer/). |
| `ravia preview --project <csproj>` | Builds with `-p:EnableRaviaPreview=true`, loads target + referenced local assemblies in a collectible `PreviewAssemblyLoadContext` (works for single-project `Exe`, `--split` `Exe` heads, and `Library` projects), auto-discovers project-generated `RaviaThemeTokens` (overridable via `--theme-type <FullTypeName>`), and renders `<slug>.png`, annotated `<slug>.redline.png`, `<slug>.layout.json`, `<slug>.lint.json`, and `index.json` across `phone`/`tablet`/`desktop` or custom `WxH[@scale][:touch|pointer]` viewports and `light`/`dark` themes (`--fail-on-lint` for CI). |
| `ravia schema [--format json\|markdown] [--project <path>]` | Dumps the single-source-of-truth Tailwind utility tokens, scales, semantic colors, breakpoints, M16 stylesheet properties (`styleProperties`), built-in primitives, `Ravia.Controls` / `Ravia.Navigation` / `Ravia.Video` components, and optional `--project` custom components, `@theme` tokens, and `Styles/*.ravia.css` design systems for AI agents. |
| `ravia styles init [--project <path>] [--systems default,glass,compact] [--dry-run] [--force] [--no-wire] [--json]` | Scaffolds `ravia.theme.css`, primitive-only `Styles/*.ravia.css` example design systems, and `App.cs` appearance wiring into an existing Ravia app with zero extra NuGet packages. See [Global Styling & Design Systems](/styling/global-styling-and-design-systems/). |
| `ravia mcp [--url ws://127.0.0.1:5921/] [--token <bearer>]` | Starts the BOM-free stdio MCP server (`RaviaDiagnosticsMcpServer`) bridged to a live `Ravia.Diagnostics` endpoint. |
| `ravia devices [list [--json] \| forward [--remove] \| grant-android \| grant-ios]` | Lists desktop host, iOS Simulators (`xcrun simctl`), and Android devices/emulators (`adb`) with graceful missing-tool reporting, and manages `adb forward` + CI permission pre-grants. |
