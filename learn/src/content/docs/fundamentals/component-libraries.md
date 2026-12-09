---
title: "Portable Component Libraries (ravialib)"
description: "Authoring, packaging, and consuming NativeAOT-ready .ravia component libraries with _Imports.ravia, cross-package asset://{PackageId}/... embedded icons and images, and NuGet XML IntelliSense."
---

Ravia UI supports portable, pure-`net11.0` component libraries that compile `.ravia` markup and embed images/icons ahead of time via `Ravia.Compiler` (`PrivateAssets="all"`), so consuming desktop and mobile NativeAOT apps pay **0 B** runtime reflection cost and never receive leaked analyzer dependencies.

## Scaffolding a Component Library (`dotnet new ravialib`)

```bash
dotnet new install Ravia.Templates::0.1.0-alpha.2
# Or install from a local pack output:
# dotnet new install artifacts/nuget/Ravia.Templates.0.1.0-alpha.2.nupkg

# Standalone library solution with MyDesignSystem + MyDesignSystem.Tests
dotnet new ravialib -n MyDesignSystem --package-id Acme.MyDesignSystem
```

Key properties in the generated `.csproj`:

- **`<TargetFramework>net11.0</TargetFramework>`** — pure managed library consumable by Desktop, iOS, and Android hosts with zero `Microsoft.Maui.Controls`.
- **`<IsAotCompatible>true</IsAotCompatible>`** and **`<GenerateDocumentationFile>true</GenerateDocumentationFile>`** — ships sibling `.xml` documentation comments inside the `.nupkg` so `Ravia.LanguageServer` displays rich hover and completion docs in VS Code and Rider.
- **`PrivateAssets="all"` on `Ravia.Compiler`** — compiles the library's `.ravia` components at library build time without adding a transitive compiler dependency to consumers.

## Folder-Scoped `_Imports.ravia` & `<RaviaUsing>`

Place `_Imports.ravia` (or `_Imports.razor`) at the project root or any subfolder to share `@using` and `@inject` directives with all `.ravia` files in that directory and its descendants (nearest folder overrides outer folders):

```razor
@* _Imports.ravia *@
@using Ravia
@using MyDesignSystem.Theme
@inject ILocalization L
```

You can also declare project-wide implicit imports in MSBuild:

```xml
<ItemGroup>
  <RaviaUsing Include="MyDesignSystem.Components" />
</ItemGroup>
```

Only `@using` and `@inject` directives are allowed inside `_Imports.ravia`; markup or `@code` blocks emit compile-time error **`RAV003`**.

## Cross-Package Embedded Assets (`asset://{PackageId}/...`)

Declare embedded images and monochrome SVG icons with `<RaviaAsset>`:

```xml
<ItemGroup>
  <RaviaAsset Include="assets/**" />
</ItemGroup>
```

At compile time, `Ravia.Compiler` emits `[assembly: RaviaAssetPackage("{PackageId}", typeof(__RaviaAssetAnchor), ...)]`. Both the library itself and any consuming app can reference those resources with compile-time validation (**`RAV021`** with *"did you mean?"* suggestions) and zero reflection:

```razor
<Icon Src="asset://Acme.MyDesignSystem/assets/icons/spark.svg" Class="w-5 h-5 text-accent" />
<Image Src="asset://Acme.MyDesignSystem/assets/badge.png" Class="w-5 h-5 rounded-sm" Alt="Badge" />
```

`<Icon Src="...">` decodes basic monochrome SVG shapes (`<path>`, `<circle>`, `<rect>`, `<line>`, `<polyline>`, `<polygon>`) once into a static `RaviaIconAsset` cache (`<= 8 KiB` UTF-8) and renders with **0 B** steady-state GC.

## Library Theming Rule (Semantic Tokens + Cascading Theme Records)

Because custom GPU palette slots (`24..63`) belong exclusively to the consuming application's root `ravia.theme.json` / `ravia.theme.css`, portable libraries should:

1. Style defaults using built-in semantic Tailwind tokens (`bg-surface`, `bg-accent/15`, `border-subtle`, `text-primary`).
2. Expose an optional `[CascadingParameter]` theme record (such as `MyDesignSystemTheme`) so consuming apps can pass custom `ColorToken` overrides cleanly without slot collisions.

For a complete end-to-end walkthrough (including `StyleOverride`, `RenderFragment`, `ControlMetrics`, and `Ravia.Testing` CI setup), see [Tier-1: Portable `.ravia` Component Libraries](/authoring/tier1-component-libraries/).
