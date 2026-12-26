---
title: "Environment Preflight (`ravia doctor`) & macOS Bundling (`ravia package macos`)"
description: "Verify .NET 11, Xcode, Android SDK and JDK, and Rust/UniFFI prerequisites with `ravia doctor`, and assemble signed, notarized macOS `.app`, `.dmg`, and `.pkg` distributions with `ravia package macos`."
---

Ravia UI's unified CLI (`ravia`) ships two production-readiness commands for environment verification and macOS app distribution:

1. **`ravia doctor`** — runs parallel, timeout-bounded environment checks across `.NET 11`, Xcode & iOS Simulators, macOS signing/packaging tools, Android SDK, JDK 21 to 25 and emulator, and optional Rust/`uniffi-bindgen-cs`.
2. **`ravia package macos`** — wraps a NativeAOT (or pre-published) macOS executable into a valid, atomic **`<AppName>.app`** bundle with `AppIcon.icns`, `Contents/Frameworks/` native libraries & `.xcframework` slices, Mach-O rpath/install-name rewriting, inside-out `codesign`, zero-`argv`-secret Apple notarization (`xcrun notarytool` + `stapler`), and optional `.dmg` / non-relocatable `.pkg` archives.

---

## 1. Environment Preflight (`ravia doctor`)

`ravia doctor` only reports. To install what is missing, use [`ravia setup`](/fundamentals/set-up-your-computer/).

Run `ravia doctor` before your first build or inside CI pipelines to catch missing workloads, misconfigured `xcode-select` paths, macOS `/usr/bin/java` stubs, or software-GPU Android AVDs before they fail mid-compile:

```bash
# Full environment report across all toolchains
ravia doctor

# Machine-readable JSON report scoped to Android CI (exits 1 if the workload, SDK, JDK or adb is missing)
ravia doctor --target android --json

# Fail on any warning (ideal for strict CI runners)
ravia doctor --strict --timeout 10
```

### Target Scoping & Exit Codes

| Flag | Behavior |
|---|---|
| `--target all` *(default)* | `.NET 11+` SDK (`dotnet --list-sdks`) is required (`fail` → exit `1`). Mobile workloads, Xcode, Android, and optional Rust checks report `pass`, `warn`, or `skipped` so desktop-only developers stay green. |
| `--target desktop` | Requires `.NET 11+` SDK; missing mobile or Rust tools never fail the command. |
| `--target macos` / `--target ios` | Both require Xcode (`*.app/Contents/Developer`). `macos` also requires the macOS packaging tools. `ios` also requires an iOS Simulator runtime, the `ios`/`maui-mobile` workload, and the Xcode version of that workload, for example 27.2; another version stops the build with `E0191`. On Linux/Windows hosts, explicit `--target ios` or `--target macos` exits `1` (`macOS host required for target '...'`). |
| `--target android` | Promotes the Android SDK (`platform-tools`, `build-tools`, and the platform of the installed workload), a JDK 21 to 25, `adb` and the `android`/`maui-mobile` workload to required. A missing emulator, or one with a software GPU (`swiftshader*`/`software`), is a warning, because a phone works too. The NDK is required only with `--native-mode source`. |
| `--target web` | Promotes the `wasm-tools` workload to required. |
| `--target rust` | Promotes `cargo`/`rustc`, mobile `rustup` targets, and pinned `uniffi-bindgen-cs` (`v0.12.1+v0.32.2`, honoring `RAVIA_UNIFFI_BINDGEN_CS`) to required. |
| `--strict` | Promotes any `warn` check to exit code `1`. |
| `--json` | Emits camelCase JSON (`DoctorReport`) with lowercase string status enums (`"pass"`, `"warn"`, `"fail"`, `"skipped"`). |

---

## 2. macOS `.app`, `.dmg` & `.pkg` Bundling (`ravia package macos`)

Running a bare `dotnet publish -c Release -r osx-arm64` binary leaves `NSBundle.mainBundle.bundleIdentifier == null`, which prevents `UNUserNotificationCenter` (`INotifications.IsSupported == false` / `RequiresAppBundle`), Finder app icons, URL scheme handling, and Gatekeeper notarization. Wrapping the binary with `ravia package macos` resolves all of these out of the box:

```bash
# Local dev / CI: build Release NativeAOT + wrap into ad-hoc signed .app + compressed UDZO .dmg
ravia package macos \
  --project samples/Ravia.Samples.M3a/Ravia.Samples.M3a.csproj \
  --dmg \
  --out artifacts/macos

# Fast re-packaging from a pre-published folder with explicit XCFramework, URL scheme, and privacy strings
ravia package macos \
  --project MyApp/MyApp.csproj \
  --publish-dir MyApp/bin/Release/aot-publish \
  --framework native/RaviaCameraApple.xcframework \
  --url-scheme myapp \
  --usage-description "NSCameraUsageDescription=Scan QR codes and capture photos." \
  --out artifacts/macos \
  --json
```

### Project Metadata (`.csproj`)

`ravia package macos` reads standard Ravia metadata from single-project, `--split` (combining `MyApp.Desktop` and `MyApp.Shared`), and standalone desktop `.csproj` files:

```xml
<PropertyGroup>
  <ApplicationTitle>My Ravia App</ApplicationTitle>
  <ApplicationId>com.example.myraviaapp</ApplicationId>
  <ApplicationDisplayVersion>1.2.0</ApplicationDisplayVersion>
  <ApplicationVersion>42</ApplicationVersion>
  <RaviaMacOsEntitlements>Platforms/Desktop/Entitlements.plist</RaviaMacOsEntitlements>
</PropertyGroup>

<ItemGroup>
  <RaviaIcon Include="Assets/app-icon.svg" Background="#0A0D12" />
  <RaviaMacOsFramework Include="native/MyBridge.xcframework" />
  <RaviaUrlScheme Include="myapp" />
  <RaviaUsageDescription Include="NSCameraUsageDescription" Text="Scan QR codes and capture photos." />
</ItemGroup>
```

- **`AppName` vs. `CFBundleExecutable`:** `AppName` (`<AppName>.app` & `CFBundleName`) resolves `--app-name` → `<ApplicationTitle>` → `<AssemblyName>`, while `CFBundleExecutable` (`Contents/MacOS/<Executable>`) resolves `--executable` → Desktop head `<AssemblyName>` → `.csproj` stem.
- **Zero-GPU Icon Reuse:** If `Platforms/Desktop/AppIcon.icns` or `AppIcon.icns` already exists (generated via `ravia assets generate`), `ravia package macos` validates and copies it at zero GPU cost; otherwise it rasterizes `<RaviaIcon>` or `--icon <file.svg>` on demand.
- **Native Frameworks & Mach-O Normalization:** Auto-discovers `*.dylib`, `runtimes/<rid>/native/*.dylib`, and `*.framework`, extracts dynamic `macos` + architecture slices from `.xcframework`s (rejecting iOS/Mac Catalyst slices and skipping link-time static `.a` archives with an actionable warning), preserves safe relative versioned `.framework` symlinks, synthesizes missing `FMWK` `Info.plist` files, adds `@executable_path/../Frameworks` rpath, rewrites `@executable_path/`, `@loader_path/`, and non-system absolute dylib references to `@rpath/...`, aligns `LC_SYMTAB.stroff` to an 8-byte boundary for macOS 27 `dyld`, and signs strictly inside-out (`*.dylib` → `*.framework` → outer `.app`).
- **Debug / Hardened Runtime Note:** Passing `--hardened-runtime` or a Developer ID `--sign` identity against a non-AOT CoreCLR (`-c Debug`) publish emits a pre-flight warning unless `--entitlements` includes `<key>com.apple.security.cs.allow-jit</key><true/>`. Production apps should publish with `-c Release` (`PublishAot=true`).

---

## 3. Secure Path B Notarization & Gatekeeper Assessment

To guarantee that **no Apple credentials ever appear on subprocess `argv` (`ps`) or error logs**, `ravia package macos` strictly supports **Keychain profiles** and **App Store Connect `.p8` JWT API keys** (legacy `--password`, `--password-env`, and `--apple-id` flags are rejected with exit code `2`):

### Option A — macOS Keychain Profile (Developer Machines & Persistent Runners)

```bash
# One-time setup: store credentials securely in the login Keychain
xcrun notarytool store-credentials "AC_NOTARY_PROFILE" \
  --apple-id "release@example.com" \
  --team-id "TEAMID1234" \
  --password "<app-specific-password>"

# Sign, notarize & staple .app -> pack & notarize/staple UDZO .dmg and non-relocatable signed .pkg
ravia package macos \
  --project MyApp/MyApp.csproj \
  --out artifacts/release \
  --sign "Developer ID Application: Acme Corp (TEAMID1234)" \
  --installer-sign "Developer ID Installer: Acme Corp (TEAMID1234)" \
  --entitlements Platforms/Desktop/Entitlements.plist \
  --notarize \
  --notary-profile "AC_NOTARY_PROFILE" \
  --dmg \
  --pkg
```

### Option B — App Store Connect `.p8` API Key (Headless CI)

```bash
ravia package macos \
  --project MyApp/MyApp.csproj \
  --out artifacts/release \
  --sign "Developer ID Application: Acme Corp (TEAMID1234)" \
  --notarize \
  --notary-key /run/secrets/AuthKey_ABC123DEF4.p8 \
  --notary-key-id ABC123DEF4 \
  --notary-issuer 00000000-0000-0000-0000-000000000000 \
  --dmg \
  --json
```

`ravia package macos` always notarizes and staples `<AppName>.app` **before** building the read-only `.dmg` or non-relocatable (`BundleIsRelocatable=false`) `.pkg`, and then submits and staples each produced container so offline Gatekeeper checks succeed on both the archive and the installed app.

### Local Ad-Hoc vs. Gatekeeper Verification

- **Local Ad-Hoc (`--sign -`, default):** Unlocks `NSBundle.mainBundle.bundleIdentifier` (enabling `UNUserNotificationCenter`) and passes `codesign --verify --deep --strict --verbose=2 "<AppName>.app"` locally.
- **Public Distribution (Developer ID + `--notarize`):** Verify Gatekeeper acceptance before shipping:

```bash
codesign --verify --deep --strict --verbose=2 "artifacts/release/My Ravia App.app"
spctl --assess --type execute -vv "artifacts/release/My Ravia App.app"
xcrun stapler validate "artifacts/release/My Ravia App.dmg"
```

### Runtime Bundle Check & Native Loader Note

Check bundle notification readiness in C# via `MacOsBridge` and `INotifications`:

[!code-csharp[LaneEW2Snippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneEW2Snippets.cs)]

> **Note on `MapLibreNativeLoader` Search Order:** When distributing apps that bundle `libmaplibre-native-c.dylib` in `Contents/Frameworks/`, end-user Macs and Developer ID Hardened Runtime builds load the signed copy inside `Contents/Frameworks/`. On local developer machines running ad-hoc `--sign -` builds where `~/.cache/ravia/maplibre` is pre-populated, `MapLibreNativeLoader` may probe the user cache directory before `../Frameworks` (a follow-up loader order tweak is tracked separately outside the CLI bundler).
