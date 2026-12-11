---
title: "App Icons, Launch Splash & Deterministic Golden Font"
description: "Generating iOS, Android, and macOS app icons and native launch splash screens from a single SVG with ravia assets, and rendering cross-platform deterministic golden PNGs with RaviaGoldenFont in Ravia.Testing."
---

Ravia UI includes a single-SVG multi-platform icon and native launch splash generator (`ravia assets`) built directly on Ravia's `resvg` offscreen rasterizer, alongside a bundled Apache-2.0 proportional test font (`RaviaGoldenFont` / `"RaviaGoldenSans"`) in `Ravia.Testing` for byte-identical golden PNG baselines across macOS, Linux, and Windows CI.

## Declarative `<RaviaIcon>` & `<RaviaSplashScreen>` Metadata

Declare your brand SVG icon and optional launch splash SVG inside your `.csproj` (single-project `MyApp.csproj`, `--split` `MyApp.Shared.csproj`, or standalone desktop `.csproj`):

```xml
<ItemGroup>
  <RaviaAsset Include="Assets/app-icon.svg" />
  <RaviaIcon Include="Assets/app-icon.svg" Background="#0A0D12" Padding="0.08" />
  <RaviaSplashScreen Include="Assets/app-icon.svg" Background="#0A0D12" Scale="0.66" />
</ItemGroup>
```

Run `ravia assets` to rasterize your SVG into native platform assets and verify them in CI without requiring a GPU:

```bash
# Generate iOS, Android, and macOS icon + launch splash assets from <RaviaIcon> / <RaviaSplashScreen>
ravia assets generate --project MyApp.csproj

# CPU-only CI drift & header check (validates dimensions, RGB24 iOS AppIcon, .icns chunks, and XML/storyboard)
ravia assets --check --project MyApp.csproj --json
```

### Generated Platform Outputs

| Target | Generated Assets | Platform Compliance |
|---|---|---|
| **iOS** (`Platforms/iOS/` or `MyApp.iOS/`) | `Assets.xcassets/AppIcon.appiconset/{AppIcon-1024.png,Contents.json}`, `Splash.imageset/{splash.png,splash@2x.png,splash@3x.png,Contents.json}`, `Resources/LaunchScreen.storyboard`, `Info.plist` (`XSAppIconAssets`) | `AppIcon-1024.png` is encoded as 24-bit opaque `RGB8` (`IHDR` `colorType = 2`, zero alpha channel) for App Store Connect compliance; `LaunchScreen.storyboard` centers `Splash` on the exact sRGB splash background. |
| **Android** (`Platforms/Android/` or `MyApp.Android/`) | `Resources/mipmap-{mdpi..xxxhdpi}/ic_launcher{,_round,_foreground}.png`, `mipmap-anydpi-v26/ic_launcher{,_round}.xml`, `drawable-{mdpi..xxxhdpi}/ravia_splash_icon.png`, `drawable/ravia_splash_legacy.xml`, `values/ic_launcher_background.xml`, `values/styles.xml`, `values-v31/styles.xml`, `AndroidManifest.xml` | Zero `AppCompat` dependency: uses `@android:style/Theme.DeviceDefault.NoActionBar`, `66/108 dp` adaptive foreground safe zone, Android 12+ (`API 31+`) `windowSplashScreenAnimatedIcon` (`192/288 dp` safe zone), and solid `@color/ravia_splash_background` `windowBackground`. |
| **macOS** (`Platforms/Desktop/` or desktop project root) | `AppIcon.icns` (and optional `AppIcon.iconset/*.png` via `--emit-iconset`) | Pure-C# big-endian `.icns` container packing all 10 Retina + non-Retina PNG chunks (`icp4..ic10`, `16×16` to `1024×1024`) inside an Apple HIG `824/1024` continuous rounded squircle—works cross-platform without `iconutil`. |

## Cross-OS Deterministic Golden Font (`RaviaGoldenFont`)

System sans-serif fonts differ across developer machines and CI runners (`SF Pro` on macOS, `Roboto` on Android, `Segoe UI` on Windows, and fallback monospace on minimal Linux containers). To prevent golden PNG drift without bloating production apps:

- `Ravia.Testing` embeds **`RaviaGoldenSans-Regular.ttf`** (`400`) and **`RaviaGoldenSans-Bold.ttf`** (`700`)—adding **`0 B` to production `Ravia` / `Ravia.App` NativeAOT binaries** because only test projects reference `Ravia.Testing`.
- `RaviaTestHostOptions.UseDeterministicTestFont` and `PreviewRunOptions.UseDeterministicTestFont` default to `true`, automatically applying `"RaviaGoldenSans"` to text nodes without an explicit custom font family while preserving explicit `<RaviaFont>` families, `font-sans` (`0xFFFF`) system overrides, `ComponentHost` subtree memoization, and **`0 B` steady-state GC**.

[!code-csharp[LaneEW1Snippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneEW1Snippets.cs)]
