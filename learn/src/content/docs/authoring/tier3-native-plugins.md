---
title: "Tier-3: Federated C#, Swift, Kotlin & Rust Native Plugins"
description: "End-to-end guide to building NativeAOT-safe federated platform plugins across C#, Apple Swift (.xcframework), bare-Activity Android Kotlin (.aar), and Rust (Ravia.Rust)."
---

Tier-3 plugins expose OS-native SDKs, hardware sensors, or native Rust domain engines to Ravia apps without forking `Ravia.Host.*`, without `Microsoft.Maui.Controls`, and without Objective-C Sharpie binding projects.

## 1. Federated 4-Project Layout (`dotnet new raviaplugin`)

Scaffold a complete federated plugin solution:

```bash
dotnet new raviaplugin -n Acme.Biometrics --package-id Acme.Biometrics
```

This creates four projects matching `Ravia.Camera`:

1. **`Acme.Biometrics.Abstractions` (`net11.0`)** — portable service interfaces, `IRaviaPlugin`, `UseBiometrics()` extension on `RaviaAppBuilder`, and an `InMemory` test double.
2. **`Acme.Biometrics.Apple` (`net11.0;net11.0-ios`)** — Swift Package exposing a thin `@_cdecl` C-ABI shim compiled into a multi-slice dynamic `.xcframework` (`macos-arm64`, `ios-arm64`, `ios-arm64-simulator`) via `tools/build-apple-xcframework.sh` and linked via `buildTransitive/*.targets` (`<NativeReference Kind="Framework">`).
3. **`Acme.Biometrics.Android` (`net11.0-android`)** — bare-`Activity` Kotlin `@JvmStatic` facade (zero `AppCompatActivity` / `AndroidX` requirement) compiled into a release `.aar` via `tools/build-android-aar.sh` and packed via `<AndroidLibrary>` + optional `<AndroidMavenLibrary>`.
4. **`Acme.Biometrics.Tests` (`net11.0`)** — headless `Ravia.Testing` test project validating registration, fake swapping, and `0 B` steady-state GC.

## 2. Trim-Safe Registration & `O(1)` E2E Fake Swapping

Register every service through `IRaviaPlugin` and `RaviaBridgeServices.RegisterOrUpdateDefault<T>(...)` so unused plugins trim to **`0 B`** under NativeAOT, while E2E test builds can swap hardware/OS services deterministically via `ReplaceBridgeService<T>(...)`:

[!code-csharp[Tier3FederatedPlugin](../../../../snippets/Ravia.Learn.Snippets/M6c2aAuthoringSnippets.cs#Tier3FederatedPlugin)]

Use typed host hooks from `context.HostContext.TryGetHostExtension<...>()` when your plugin needs OS lifecycle callbacks:

- **Apple:** `IAppleHostHooks` (`RegisterOpenUrlHandler`, `RegisterContinueUserActivityHandler`, APNs token/push delegates, background URL session events, security-scoped bookmarks) and `IIosHostHooks` (`UIApplication`, `UIWindow`).
- **Android:** `IAndroidHostHooks` (`CurrentActivity`, monotonic request-code `LaunchActivityForResultAsync` & `RequestPermissionsAsync` on bare `Activity`, `OnCreate`/`OnNewIntent`/lifecycle hooks, foldable `DisplayFeatures`).

## 3. Zero-GC Native Callbacks (Swift `@_cdecl` & Rust `Ravia.Rust`)

For streaming progress callbacks or raw pixel/byte buffers, never marshal managed delegates per tick or allocate LOH `byte[]` copies—use `[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]` paired with `RustCallbackRegistry<T>` and `RustSliceLease` / `RustOwnedBuffer`:

[!code-csharp[Tier3NativeCallbackAndRust](../../../../snippets/Ravia.Learn.Snippets/M6c2aAuthoringSnippets.cs#Tier3NativeCallbackAndRust)]

### Rust Domain Engines in NuGet-Mode Apps (`Ravia.Rust`)

For Rust domain crates (e.g., `pt-engine`), add the `Ravia.Rust` NuGet package directly to your consuming app project:

```xml
<ItemGroup>
  <PackageReference Include="Ravia.Rust" Version="0.1.0-alpha.2" />
</ItemGroup>

<ItemGroup>
  <RaviaRustCrate Include="rust/Cargo.toml"
                  Package="my_engine_ffi"
                  LibName="my_engine_ffi"
                  Namespace="MyApp.Engine" />
</ItemGroup>
```

:::note[NuGet vs. `RaviaRepoRoot` Mode]
Use `<PackageReference Include="Ravia.Rust" Version="0.1.0-alpha.2" />` in NuGet-mode apps. The `<EnableRaviaRust>true</EnableRaviaRust>` MSBuild switch in `Ravia.App.targets` applies to local `RaviaRepoRoot` monorepo builds only.
:::

## 4. Packaging Native Assets (`buildTransitive/*.targets`)

Pack both `buildTransitive/` and `build/` `.targets` files, preserve `.xcframework` directory trees explicitly via `%(RecursiveDir)%(Filename)%(Extension)`, and fail fast `BeforeTargets="GenerateNuspec"` if native build artifacts are missing:

```xml
<ItemGroup>
  <None Include="buildTransitive/Acme.Biometrics.Apple.targets" Pack="true" PackagePath="buildTransitive/Acme.Biometrics.Apple.targets" />
  <None Include="buildTransitive/Acme.Biometrics.Apple.targets" Pack="true" PackagePath="build/Acme.Biometrics.Apple.targets" />
  <None Include="native/build/AcmeBiometricsApple.xcframework/**/*"
        Pack="true"
        PackagePath="native/build/AcmeBiometricsApple.xcframework/%(RecursiveDir)%(Filename)%(Extension)" />
</ItemGroup>
```

## 5. Android Maven Dependencies, Central Package Management (CPM) & `XAJDV7004`

When a Kotlin `.aar` depends on third-party Maven libraries (such as ML Kit or Camera2 extensions), `.NET for Android`'s Java Dependency Verification (`XAJDV7004`) validates every transitive Maven dependency in the `.aar`'s POM:

1. **Avoid `<AndroidMavenLibrary>` version-range friction with CPM:** If your solution uses `Directory.Packages.props` (Central Package Management) or Maven artifacts whose POMs declare version ranges, export the resolved runtime `.jar`/`.aar` dependencies in Gradle (for example via a Gradle `exportRuntimeLibs` task copying `configurations.releaseRuntimeClasspath` into your plugin's `native/build/runtime-libs/`) and reference them via `<AndroidLibrary Include="..." Bind="false" />`, or pin exact transitive coordinates with `<AndroidMavenLibrary Include="group:artifact" Version="x.y.z" Bind="false" />`.
2. **Transitive `<ProjectReference>` packaging:** `Ravia.Rust` (`0.1.0-alpha.2+`) automatically emits `<EmbeddedNativeLibrary>` when `<RaviaRustCrate>` lives in an Android class library (`AndroidApplication != 'true'`), and `Ravia.App` / `Ravia.Compiler` / `raviaplugin` Apple targets propagate iOS `.xcframework` `<NativeReference>` items recursively across `<ProjectReference>` chains.

## Related Guides

- [Plugins, `RaviaAppBuilder` & Host Hooks](/fundamentals/plugins-and-app-builder/)
- [Federated Native Plugins, `Ravia.Camera` & `Ravia.RichText`](/fundamentals/federated-native-plugins/)
- [Rust FFI & MSBuild–Cargo (`Ravia.Rust`)](/fundamentals/rust-ffi/)
