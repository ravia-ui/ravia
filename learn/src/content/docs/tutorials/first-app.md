---
title: "Build your first Ravia UI app"
description: "Step-by-step tutorial to create, run, and NativeAOT-publish your first GPU-accelerated Ravia UI application."
---

In this tutorial, you create a GPU-accelerated counter application using Razor-based `.ravia` markup (`.razor` is also supported), code-behind, compile-time Tailwind styling, and NativeAOT publishing.

## Prerequisites

- **.NET 11 SDK** (`dotnet --version`)
- **Rust toolchain** (`cargo --version`) when building from the Ravia UI source repository
- **macOS arm64** for interactive Metal windows (headless GPU tests and `--smoke-check` also run offscreen)

## Step 1: Configure the `.csproj`

A Ravia UI application references `Ravia`, `Ravia.Gpu`, `Ravia.Host`, and attaches `Ravia.Compiler` as a Roslyn Source Generator (`OutputItemType="Analyzer"`). Importing `Ravia.Compiler.props` automatically registers both `**/*.ravia` (recommended for first-class Rider/VS Code LSP tooling) and `**/*.razor` files as `AdditionalFiles`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <LangVersion>15.0</LangVersion>
    <Nullable>enable</Nullable>
    <PublishAot Condition="'$(Configuration)' == 'Release'">true</PublishAot>
    <InvariantGlobalization>true</InvariantGlobalization>
    <OptimizationPreference>Size</OptimizationPreference>
  </PropertyGroup>

  <Import Project="../../src/Ravia.Compiler/buildTransitive/Ravia.Compiler.props" />

  <ItemGroup>
    <ProjectReference Include="../../src/Ravia/Ravia.csproj" />
    <ProjectReference Include="../../src/Ravia.Gpu/Ravia.Gpu.csproj" />
    <ProjectReference Include="../../src/Ravia.Host/Ravia.Host.csproj" />
    <ProjectReference Include="../../src/Ravia.Compiler/Ravia.Compiler.csproj"
                      OutputItemType="Analyzer"
                      ReferenceOutputAssembly="false"
                      GlobalPropertiesToRemove="PublishAot;RuntimeIdentifier;SelfContained" />
  </ItemGroup>
</Project>
```

## Step 2: Author the Component (`CounterCard.ravia` + `CounterCard.ravia.cs`)

Create the declarative view using Ravia primitives (`<Col>`, `<Row>`, `<Text>`, `<Br />`, `<Button>`) and compile-time Tailwind classes (the same markup works identically in `.ravia` and `.razor` files):

[!code-razor[CounterCard.razor](../../../../snippets/Ravia.Learn.Snippets/CounterCard.razor)]

Pair it with a partial code-behind file holding state and event handlers. Calling `StateHasChanged()` marks only this component dirty for the next demand-driven frame:

[!code-csharp[CounterCard.razor.cs](../../../../snippets/Ravia.Learn.Snippets/CounterCard.razor.cs)]

:::tip
You can also put C# state directly inside an `@code { ... }` block in the `.ravia` file. Code-behind (`.ravia.cs`) is recommended for larger components and full IDE refactoring support. See [IDE Tooling (`.ravia`, Rider & VS Code)](/fundamentals/ide-tooling/) to install the Rider plugin or VS Code extension.
:::

## Step 3: Wire `Program.cs`

Mount your root component in a [`ComponentScene<TRoot>`](/api/ravia-host/componentscene-troot/) and pass it to [`RaviaApp.Run`](/api/ravia-host/raviaapp/#run-windowoptions-iraviascene):

[!code-csharp[Program.cs](../../../../snippets/Ravia.Learn.Snippets/ProgramSnippets.cs#MinimalProgram)]

## Step 4: Run Interactively & Publish NativeAOT

Run with live Hot Reload during development:

```bash
dotnet watch --project samples/Ravia.Samples.M1
```

Or publish a single self-contained NativeAOT executable (with `libravia_native.a` statically linked—no sidecar `.dylib` or `.NET` runtime required) and verify its `< 35 MiB` telemetry gate:

```bash
dotnet publish samples/Ravia.Samples.M1/Ravia.Samples.M1.csproj -c Release -o out/m1
./out/m1/Ravia.Samples.M1 --warmup-shader-cache
./out/m1/Ravia.Samples.M1 --smoke-check
```

## Next Steps

- [Tutorial: Searchable 5,000-row virtualized list](/tutorials/interactive-list/)
- [Components (`.ravia` & `.ravia.cs`)](/components/)
- [IDE Tooling (`.ravia`, Rider & VS Code)](/fundamentals/ide-tooling/)
- [Tailwind utility reference](/styling/tailwind-tokens/)
