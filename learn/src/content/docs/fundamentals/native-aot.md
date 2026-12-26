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

## Phone apps (Android & iPhone)

Release builds of phone apps are NativeAOT too: the app contains machine code only, with no CoreCLR, no JIT and no `.dll` files. `Debug` stays on CoreCLR, so Hot Reload keeps working. New apps from `dotnet new ravia` need no setting:

```bash
dotnet publish FieldNotes/FieldNotes.csproj -f net11.0-android -c Release
dotnet publish FieldNotes/FieldNotes.csproj -f net11.0-ios -c Release -r ios-arm64
```

| | Android | iPhone |
|---|---|---|
| Uses NativeAOT | Release `dotnet build` and `dotnet publish` | Release `dotnet publish` only |
| Stays on CoreCLR | `Debug` | `Debug`, every `dotnet build`, and the Simulator |
| Crash symbols | `bin/Release/net11.0-android/android-arm64/native/lib<App>.dbg.so` | `bin/Release/net11.0-ios/ios-arm64/<App>.app.dSYM` |

**Opt out** with `<PublishAot>false</PublishAot>` in the project file, or with `-p:PublishAot=false`.

**Set it in the project file.** The phone SDKs choose the runtime early, so `PublishAot` in a `.targets` file comes too late. Ravia stops such a build with `RAVIA_PHONE_AOT` instead of letting it ship CoreCLR.

**Package an iPhone app with the `dotnet publish` command** or with `ravia package ios`. `dotnet build` with `-t:Publish`, `-p:ArchiveOnBuild=true` or `-p:BuildIpa=true` would package CoreCLR, so Ravia stops it with `RAVIA_PHONE_AOT` too.

**Do not pass `-p:PublishAot=true` on the command line.** It reaches every target and every referenced project, and can fail with `NETSDK1203` or `NETSDK1207`.

**Android builds `arm64` only** in Release, because the Ravia engine exists for `arm64` only. To choose the ABIs yourself, set `<RuntimeIdentifiers>` in the project file or pass one with `-r`. Do not pass a list with `-p:RuntimeIdentifiers=` on the command line: it reaches every referenced project and the build fails.

**The first Release build downloads a runtime pack** of about 28 MB per phone platform from NuGet, for example `Microsoft.NETCore.App.Runtime.NativeAOT.ios-arm64`. If you use a private feed, mirror these packs and the compiler, `Microsoft.DotNet.ILCompiler` and `runtime.<your computer>.Microsoft.DotNet.ILCompiler`. To download them earlier, together with everything else you need, run [`ravia setup`](/fundamentals/set-up-your-computer/). NativeAOT needs no Android NDK.

:::caution
When you switch an app between CoreCLR and NativeAOT, delete its `bin/Release` and `obj/Release` folders first. A mix of both can crash at startup.
:::

### Add it to an existing app

Apps created before `0.1.0-alpha.6` keep CoreCLR on phones.

**First, update the Ravia packages** to `0.1.0-alpha.6` or later: set `RaviaVersion` in every project file that has it. The macOS window code is a package of its own since `0.1.0-alpha.6`, so also add this to the single project, or to the `.Desktop` project of a `--split` workspace. Without it the app builds, but on a Mac it stops at startup with `No desktop host provider is registered`:

```xml
<PackageReference Include="Ravia.Host.MacOS" Version="$(RaviaVersion)" Condition="'$(TargetFramework)' == 'net11.0' and $([MSBuild]::IsOSPlatform('OSX'))" />
```

From that version on, a Release phone build that still uses CoreCLR prints a message with a link to this section.

**Then change the project files.** In a `--split` workspace, add this to the first `<PropertyGroup>` of the `.Android` and `.iOS` projects:

```xml
<PublishAot Condition="'$(PublishAot)' == '' and '$(Configuration)' == 'Release'">true</PublishAot>
<!-- .Android project only -->
<RuntimeIdentifiers Condition="'$(RuntimeIdentifiers)' == '' and '$(RuntimeIdentifier)' == '' and '$(Configuration)' == 'Release'">android-arm64</RuntimeIdentifiers>
```

In a single project, replace the `PublishAot` line with the first three lines below. If the project has `_RaviaDesktopRid` lines, replace the first of them with the last line below; otherwise leave that line out. The old lines also stop `dotnet publish -r ios-arm64` with `NETSDK1203`:

```xml
<PublishAot Condition="'$(PublishAot)' == '' and '$(Configuration)' == 'Release' and '$(TargetFramework)' == 'net11.0' and '$(RaviaNativeMode)' != 'ManagedOnly' and !$(RuntimeIdentifier.StartsWith('ios')) and !$(RuntimeIdentifier.StartsWith('android'))">true</PublishAot>
<PublishAot Condition="'$(PublishAot)' == '' and '$(Configuration)' == 'Release' and ('$(TargetFramework)' == 'net11.0-ios' or '$(TargetFramework)' == 'net11.0-android')">true</PublishAot>
<RuntimeIdentifiers Condition="'$(RuntimeIdentifiers)' == '' and '$(RuntimeIdentifier)' == '' and '$(Configuration)' == 'Release' and '$(TargetFramework)' == 'net11.0-android'">android-arm64</RuntimeIdentifiers>

<_RaviaDesktopRid Condition="'$(TargetFramework)' == 'net11.0' and '$(RuntimeIdentifier)' != '' and !$(RuntimeIdentifier.StartsWith('ios')) and !$(RuntimeIdentifier.StartsWith('android'))">$([System.String]::Copy('$(RuntimeIdentifier)').ToLowerInvariant())</_RaviaDesktopRid>
```

In the Ravia repository, `make aot-check-mobile` publishes the phone samples and fails if a package contains CoreCLR, a `.dll`, or an ABI without the engine, if the build reports a trim or AOT warning, or if the crash symbols do not match or have no source lines for the app's own code.

## Memory budgets (macOS arm64 Retina)

The approximate readings below are historical examples. The limits in parentheses apply to each sample’s NativeAOT smoke check. The idle reading follows 2 seconds without rendering. The active reading follows a cached theme redraw. The historical active readings of M0, M1 and M2a do not include the second window image that a visible window keeps while it draws, which adds about 9 MiB at 1920×1240.

| Sample | Idle `phys_footprint` | Active Retina `phys_footprint` | Notes |
|---|---|---|---|
| `Ravia.Samples.M0` | **~33.3 MiB** (`< 45 MiB`) | **~36.1 MiB** (`< 55 MiB`) | Base engine + 2×4 MB `FrameArena` + glyph atlas |
| `Ravia.Samples.M1` | **~33.6 MiB** (`< 45 MiB`) | **~36.4 MiB** (`< 55 MiB`) | `.ravia` / `.razor` components + springs + Hot Reload hooks |
| `Ravia.Samples.M2a` | **~33.4 MiB** (`< 50 MiB`) | **~36.3 MiB** (`< 60 MiB`) | 5,000-row `<Virtualize>` + `<TextInput>` + `<Popover>` |
| `Ravia.Samples.M2a2` | **~75.6 MiB** (`< 86 MiB`) | **~75.0 MiB** (`< 91 MiB`) | `2240×1520` Retina + `16.5 MiB` resident GPU textures + `HttpImageFetcher` |

M2a targets 45 MiB idle and allows extra headroom for interactive controls. Its smoke check still requires one draw call. Minimal applications use the default limits: 45 MiB idle and 55 MiB active.

`make aot-check` warms the shader cache before starting a fresh process for the smoke check. GPU initialization must take less than 50 ms and the engine’s first frame less than 100 ms. Measure first use with an unprimed cache separately.

:::tip
**Lazy GPU atlas & opt-in HTTP:** Apps that do not render `<Image>` elements keep the GPU image atlas at a `1×1` (`4 B`) placeholder (`atlas_allocated == 0`), and apps that do not set `WindowOptions.ImageFetcherFactory` never link `HttpImageFetcher`.
:::

## Next Steps

- [Zero-GC authoring guide](/fundamentals/zero-gc-guide/)
- [Smoke-check telemetry gates](/reference/smoke-check/)
