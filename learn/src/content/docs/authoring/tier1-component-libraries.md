---
title: "Tier-1: Portable .ravia Component Libraries"
description: "End-to-end guide to authoring, theming, testing, and publishing pure net11.0 .ravia component libraries following Ravia.Controls conventions."
---

Tier-1 libraries are pure `net11.0` managed NuGet packages containing reusable `.ravia` components, C# controls, embedded SVG icons, images, and bundled variable fonts. They work identically on Desktop, iOS, and Android—and stay ready for Phase-2 `Ravia.Web`—with **`0 B` steady-state GC** and **zero runtime reflection**.

## 1. Scaffold & Project Setup

Start with `dotnet new ravialib`:

```bash
dotnet new ravialib -n Acme.DesignSystem --package-id Acme.DesignSystem
```

Verify three mandatory settings in your library `.csproj`:

- `<TargetFramework>net11.0</TargetFramework>` — never multi-target mobile TFMs for pure UI components.
- `<PackageReference Include="Ravia.Compiler" Version="0.1.0-alpha.3" PrivateAssets="all" />` — compiles `.ravia` files at library build time without leaking analyzer assets downstream.
- `<GenerateDocumentationFile>true</GenerateDocumentationFile>` — packs sibling `.xml` comments read by `Ravia.LanguageServer` for Rider and VS Code hover/completion tooltips.

Use `_Imports.ravia` (or MSBuild `<RaviaUsing Include="..." />`) for shared `@using` and `@inject` directives across your component folders.

## 2. Composable Zero-GC Component Contracts

Follow the exact patterns established in `Ravia.Controls`:

- **Lossless `Class` overrides via `StyleOverride`:** Accept `public StyleOverride Class { get; set; }` and merge via `Class.ApplyTo(ref style)` so callers can override padding, flex, borders, or colors without clobbering defaults or allocating closures.
- **Zero-GC child slots via `RenderFragment` / `RenderFragment<TContext>`:** Accept structured slots instead of `Func<object>` delegates.
- **Touch/Pointer ergonomics via `ControlMetrics`:** Read cascaded `ViewportInfo` (`[CascadingParameter]` or `b.TryReadCascadingValue(null, out ViewportInfo viewport)`) and call `ControlMetrics.ResolveMinHeight(viewport.InputModality, ...)` so interactive rows automatically meet `44 pt` / `48 dp` minimums on touch screens while remaining compact on desktop pointer devices.
- **Semantic tokens + `[CascadingParameter]` theme extensions:** Style defaults with built-in semantic `ThemeColorId` tokens (`Surface`, `Accent`, `BorderSubtle`, `TextPrimary`) and accept an optional `[CascadingParameter]` theme record for brand customization—never hardcode app-reserved custom palette slots (`24..63`).

[!code-csharp[Tier1MetricCard](../../../../snippets/Ravia.Learn.Snippets/M6c2aAuthoringSnippets.cs#Tier1ComponentContract)]

## 3. Cross-Package Embedded Assets & Fonts

Declare images, monochrome SVG icons, and variable fonts in your library `.csproj`:

```xml
<ItemGroup>
  <RaviaAsset Include="assets/icons/*.svg" />
  <RaviaAsset Include="assets/images/*.png" />
  <RaviaFont Include="assets/fonts/Inter-Variable.ttf" Family="Inter" />
</ItemGroup>
```

`Ravia.Compiler` emits compile-time `[assembly: RaviaAssetPackage(...)]` and `[assembly: RaviaFontPackage(...)]` anchors. Consumers reference assets with compile-time `RAV021` typo validation:

```razor
<Icon Src="asset://Acme.DesignSystem/assets/icons/spark.svg" Class="w-5 h-5 text-accent" />
<Image Src="asset://Acme.DesignSystem/assets/images/hero.png" Class="w-40 h-24 rounded-md" Alt="Hero" />
```

## 4. Automated `0 B` GC & `VisualLinter` CI Harness

Reference `Ravia.Testing` in your `MyLib.Tests.csproj` (which automatically pulls `Ravia.Native.osx-arm64` on desktop `net11.0`) and gate every public control on both `ZeroGcAssert` and `VisualLinter`:

[!code-csharp[Tier1LibraryTestExample](../../../../snippets/Ravia.Learn.Snippets/M6c2aAuthoringSnippets.cs#Tier1ZeroGcTest)]

```bash
dotnet test
dotnet pack Acme.DesignSystem/Acme.DesignSystem.csproj -c Release -o ./artifacts
```

## Related Guides

- [Portable Component Libraries (`ravialib`) reference](/fundamentals/component-libraries/)
- [Custom `@theme`, Constructor DI & `ILocalization`](/fundamentals/theming-di-localization/)
- [UI Testing (`Ravia.Testing`)](/fundamentals/testing/)
