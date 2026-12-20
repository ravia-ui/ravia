---
title: "NativeAOT & Memory Budget"
description: "Publish self-contained, single-binary NativeAOT Ravia UI apps with statically linked libravia_native.a and ~33 MiB idle RAM."
---

Ravia UI is **NativeAOT-first**: every core library (`Ravia`, `Ravia.Gpu`, `Ravia.Host`) sets `<IsAotCompatible>true</IsAotCompatible>`, `<EnableAotAnalyzer>true</EnableAotAnalyzer>`, and `<EnableTrimAnalyzer>true</EnableTrimAnalyzer>` with `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`.

## Publishing a Single Native Binary

```bash
dotnet publish samples/Ravia.Samples.M2a/Ravia.Samples.M2a.csproj -c Release -o out/m2a
```

During Release `PublishAot=true`, `Directory.Build.targets` automatically:
1. Builds `ravia_native` in `--release` mode.
2. Statically links `libravia_native.a` (or `ravia_native.lib` on Windows) via `<DirectPInvoke Include="ravia_native" />` and removes any sidecar dynamic library from the publish folder.
3. Links required platform GPU frameworks (`Metal`, `QuartzCore`, `AppKit`, `CoreGraphics`, `CoreText`, `CoreFoundation`, `ImageIO`, `IOSurface`, `Foundation`).

The output directory contains **one native executable** with zero `.dll` files and zero sidecar `.dylib` files.

## Recommended `.csproj` Size & Memory Settings

All Ravia sample apps enable the following Release NativeAOT properties:

```xml
<PropertyGroup>
  <PublishAot Condition="'$(Configuration)' == 'Release'">true</PublishAot>
  <InvariantGlobalization>true</InvariantGlobalization>
  <OptimizationPreference>Size</OptimizationPreference>
  <EventSourceSupport>false</EventSourceSupport>
  <HttpActivityPropagationSupport>false</HttpActivityPropagationSupport>
  <MetricsSupport>false</MetricsSupport>
</PropertyGroup>

<ItemGroup>
  <RuntimeHostConfigurationOption Include="System.GC.ConserveMemory" Value="9" />
</ItemGroup>
```

## Memory budgets (macOS arm64 Retina)

The approximate readings below are historical examples. The limits in parentheses apply to each sample’s NativeAOT smoke check. The idle reading follows 1.2 seconds without rendering. The active reading follows a cached theme redraw.

| Sample | Idle `phys_footprint` | Active Retina `phys_footprint` | Notes |
|---|---|---|---|
| `Ravia.Samples.M0` | **~33.3 MiB** (`< 45 MiB`) | **~36.1 MiB** (`< 45 MiB`) | Base engine + 2×4 MB `FrameArena` + glyph atlas |
| `Ravia.Samples.M1` | **~33.6 MiB** (`< 45 MiB`) | **~36.4 MiB** (`< 45 MiB`) | `.ravia` / `.razor` components + springs + Hot Reload hooks |
| `Ravia.Samples.M2a` | **~33.4 MiB** (`< 50 MiB`) | **~36.3 MiB** (`< 60 MiB`) | 5,000-row `<Virtualize>` + `<TextInput>` + `<Popover>` |
| `Ravia.Samples.M2a2` | **~75.6 MiB** (`< 86 MiB`) | **~75.0 MiB** (`< 91 MiB`) | `2240×1520` Retina + `16.5 MiB` resident GPU textures + `HttpImageFetcher` |

M2a targets 45 MiB idle and allows extra headroom for interactive controls. Its smoke check still requires one draw call. The default limits for minimal applications remain unchanged.

`make aot-check` warms the shader cache before starting a fresh process for the smoke check. GPU initialization must take less than 50 ms and the engine’s first frame less than 100 ms. Measure first use with an unprimed cache separately.

:::tip
**Lazy GPU atlas & opt-in HTTP:** Apps that do not render `<Image>` elements keep the GPU image atlas at a `1×1` (`4 B`) placeholder (`atlas_allocated == 0`), and apps that do not set `WindowOptions.ImageFetcherFactory` never link `HttpImageFetcher`.
:::

## Next Steps

- [Zero-GC authoring guide](/fundamentals/zero-gc-guide/)
- [Smoke-check telemetry gates](/reference/smoke-check/)
