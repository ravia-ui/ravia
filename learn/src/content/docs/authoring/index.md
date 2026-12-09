---
title: "Authoring Libraries & Plugins"
description: "End-to-end guide to Ravia UI's 3-tier ecosystem: portable .ravia component libraries (Tier 1), custom GPU/Canvas/NativeHost controls (Tier 2), and federated C#/Swift/Kotlin/Rust platform plugins (Tier 3)."
---

Ravia UI separates reusable UI components, custom GPU primitives, and OS-native integrations into three clean authoring tiers—all preserving **`0 B` steady-state GC**, **NativeAOT zero-trim-warning compilation**, **`0.0%` idle CPU**, and **zero `Microsoft.Maui.Controls`**.

## Choosing the Right Tier

| Tier | Package Shape | Target Frameworks | Reference Implementations | Starter Template |
|---|---|---|---|---|
| **Tier 1 — Portable `.ravia` Component Libraries** | Pure C# + `.ravia` markup + embedded `asset://` icons/fonts | `net11.0` | `Ravia.Controls`, `Ravia.RichText`, `Ravia.A2Ui` | `dotnet new ravialib` |
| **Tier 2 — Custom GPU, `<Canvas>`, `<GpuViewport>` & `<NativeHost>` Controls** | `net11.0` draw-list / WGSL / external-texture controls + optional headless test doubles | `net11.0` (+ optional platform adapters) | `Ravia.Maps`, `Ravia.MapLibre`, `Ravia.Video` | `dotnet new ravialib` |
| **Tier 3 — Federated Native Platform Plugins** | `Abstractions` (`net11.0`) + Apple Swift `.xcframework` (`net11.0;net11.0-ios`) + Android Kotlin `.aar` (`net11.0-android`) + optional Rust `<RaviaRustCrate>` | Multi-project federated packages | `Ravia.Camera`, `Ravia.Bridge.MauiEssentials`, `Ravia.Rust` | `dotnet new raviaplugin` |

## Consuming `0.1.0-alpha.1` Packages via NuGet

External applications and libraries consume Ravia UI directly through NuGet without checking out the `RaviaUi` repository:

```bash
# Install templates and unified CLI
dotnet new install Ravia.Templates::0.1.0-alpha.1
dotnet tool install -g Ravia.Cli --version 0.1.0-alpha.1

# Scaffold a single-project multi-targeted app (Desktop + iOS + Android)
dotnet new ravia -n MyApp

# Or scaffold a portable component library / federated native plugin
dotnet new ravialib -n MyDesignSystem --package-id Acme.MyDesignSystem
dotnet new raviaplugin -n MyScanner --package-id Acme.MyScanner
```

`Ravia.App` is a **TFM-grouped metapackage** that wires `Ravia`, `Ravia.Bridge`, `Ravia.Navigation`, `Ravia.Controls`, `Ravia.Compiler` (analyzers + build props), `Ravia.Gpu`, `Ravia.Host`, `Ravia.Diagnostics` (trimmed to `0 B` in Release), and the platform-matched native runtime package:

- **`net11.0` (macOS Apple Silicon):** `Ravia.Native.osx-arm64` (dynamic `.dylib` for Debug/tests; static `.a` + Apple linker flags for Release `PublishAot=true`, stripping sidecar `.dylib`)
- **`net11.0-ios`:** `Ravia.Host.iOS` → `Ravia.Native.ios` (dual-slice static `ravia_native.xcframework` for `ios-arm64` and `iossimulator-arm64`)
- **`net11.0-android`:** `Ravia.Host.Android` → `Ravia.Native.android-arm64` (`arm64-v8a/libravia_native.so` with `SONAME` and `>= 16 KB` ELF alignment)

Mobile restores (`net11.0-ios` / `net11.0-android`) never download `Ravia.Native.osx-arm64`—even transitively through `Ravia.Diagnostics` → `Ravia.Testing`—because `Ravia.Testing` scopes `Ravia.Native.osx-arm64` strictly to `net11.0`.

## Pre-Publish Ecosystem Checklist

Before publishing any Tier-1, Tier-2, or Tier-3 NuGet package, verify every item below:

1. **NativeAOT & Trim Compatibility:** Enable `<IsAotCompatible>true</IsAotCompatible>`, `<EnableAotAnalyzer>true</EnableAotAnalyzer>`, `<EnableTrimAnalyzer>true</EnableTrimAnalyzer>`, `<Nullable>enable</Nullable>`, and `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` with zero `IL2026`/`IL3050` warnings.
2. **Zero-GC Steady-State Gate:** Include a `Ravia.Testing` suite asserting `ZeroGcAssert.AssertZeroAllocations(...)` (`0 B` managed heap delta per frame) and `VisualLinter.Run(...)` (`0` overflow/contrast/touch-target errors).
3. **Private Compiler Dependencies:** Libraries referencing `Ravia.Compiler` must set `PrivateAssets="all"` so consumers never receive duplicate or conflicting analyzer versions.
4. **Rich IntelliSense:** Enable `<GenerateDocumentationFile>true</GenerateDocumentationFile>` so `Ravia.LanguageServer` surfaces XML docs in Rider and VS Code.
5. **Zero `Microsoft.Maui.Controls`:** Never reference `Microsoft.Maui.Controls`, `AppCompatActivity`, or `WebView`—use `IAppleHostHooks`, `IAndroidHostHooks`, and standalone `Ravia.Bridge` services instead.

## Next Steps

- [Tier-1: Portable `.ravia` Component Libraries](/authoring/tier1-component-libraries/)
- [Tier-2: Custom GPU, `<Canvas>`, `<GpuViewport>` & `<NativeHost>` Controls](/authoring/tier2-gpu-canvas-controls/)
- [Tier-3: Federated C#, Swift, Kotlin & Rust Native Plugins](/authoring/tier3-native-plugins/)
